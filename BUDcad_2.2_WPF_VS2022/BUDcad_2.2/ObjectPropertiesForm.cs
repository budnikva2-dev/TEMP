

// Окно свойств объекта: параметры всех 12 типов аппаратов, ПИД-блок, список арматуры
// (RebuildFittingCombo + _fitItems — неизменяемое действие Apply, ревью v17/v18).
// ============================================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace TechScheme
{
    public partial class ObjectPropertiesForm : Form
    {
        private readonly SceneObject _obj;
        private readonly CanvasControl _canvas;
        private readonly HydraulicsData _hyd;
        private readonly Action _stopSimulation;
        // Доставка 26.12: TabControl УБРАН (системная полоса вкладок на тёмном фоне —
        // «недоработанная бетта-версия WinForm», замечание владельца): вместо него
        // сегментный переключатель ModernUi.Segmented; логика вкладок 1:1.
        private Panel _connHost, _calcHost;
        private bool _showCalc;
        private Action<int> _segSelect;
        private readonly Panel _drawPanel;
        private readonly Panel _editPanel;
        // Field width that fits the properties panel together with its vertical scrollbar:
        // panel 400 - 17 (scrollbar) - 14 - 12 (padding) - 184 (field x) = 173; 150 keeps the
        // widest row (the 168 px duty slider at x = 184) inside the visible area.
        private const int PropFieldW = 150;

        /// <summary>Panel with WS_CLIPCHILDREN: the chrome plates painted by ModernUi.Chrome must not
        /// draw over the native child inputs, otherwise the panel's paint leaves empty plates instead
        /// of fields (the «ghost windows» the owner reported).</summary>
        private sealed class ClipPanel : Panel
        {
            private const int WS_CLIPCHILDREN = 0x02000000;
            protected override CreateParams CreateParams
            {
                get
                {
                    var cp = base.CreateParams;
                    cp.Style |= WS_CLIPCHILDREN;
                    return cp;
                }
            }
        }
        private Panel _propsHost; // доставка 27.12: контейнер правой колонки (панель + ActionsBar)
        private Button _applyBtn;  // доставка 27.12: кнопка «Применить изменения» (ActionsBar)
        private readonly FlowLayoutPanel _calcPanel;
        private readonly Dictionary<Control, Action> _applyActions = new Dictionary<Control, Action>();
        // v24: сим-режим — в крайней точке разрешены только давление/температура/состав
        private readonly HashSet<Control> _simEditable = new HashSet<Control>();
        // P2 UI-ревизии (PSR XLIX): состояние свёртывания секций панели свойств
        private readonly Dictionary<string, bool> _sectionsOpen = new Dictionary<string, bool>();
        private bool SectionOpen(string name) => !_sectionsOpen.TryGetValue(name, out var v) || v;
        private void ToggleSection(string name)
        {
            ApplyPending(); // свёртывание фиксирует введённые значения (философия v42)
            int sy = -_editPanel.AutoScrollPosition.Y;
            _sectionsOpen[name] = !SectionOpen(name);
            BuildEditProps();
            try { _editPanel.AutoScrollPosition = new Point(0, sy); } catch { }
            // ПАКЕТ 71-И: rebuilt controls have no handles yet, so SyncRowLabels68 inside BuildEditProps
            // centred the labels on the default height 24 instead of the real ones (18/21). Re-centre
            // after the handles exist; the tolerance and the row invariant are unchanged.
            SyncRowLabels68();
        }

        // v43 (аудит 2.6): снимок значений контролов при показе окна — закрытие применяет поля
        // только при фактических изменениях, иначе пустое открытие/закрытие сбрасывало расчёт.
        private readonly Dictionary<Control, object> _originalSnapshot = new Dictionary<Control, object>();
        private static object ControlValue(Control c)
        {
            var num = c as NumericUpDown; if (num != null) return num.Value;
            var cb = c as CheckBox; if (cb != null) return cb.Checked;
            var tb = c as TrackBar; if (tb != null) return tb.Value;
            var cm = c as ComboBox; if (cm != null) return cm.SelectedIndex;
            var tx = c as TextBox; if (tx != null) return tx.Text;
            // v49 (разбор п.7): кнопки-переключатели (цвет заливки, пускатель) — снимок по цвету
            var btn49 = c as Button; if (btn49 != null) return btn49.BackColor;
            return null;
        }
        private void SnapshotControls()
        {
            _originalSnapshot.Clear();
            foreach (var c in _applyActions.Keys) _originalSnapshot[c] = ControlValue(c);
        }
        private bool SameAsSnapshot()
        {
            foreach (var kv in _originalSnapshot)
            {
                if (kv.Key == null || kv.Key.IsDisposed) continue;
                if (!Equals(ControlValue(kv.Key), kv.Value)) return false;
            }
            return true;
        }

        protected override void OnShown(EventArgs e) // v43: снимок после постройки панели
        {
            base.OnShown(e);
            // ПАКЕТ 68-И: после создания хендлов высоты полей становятся окончательными (TextBox 18,
            // NumericUpDown 21 вместо дефолтных 24) — подписи и ход прокрутки считаем заново по ним.
            SyncRowLabels68();
            SnapshotControls();
        }

        /// <summary>v42: немедленное применение управляющего поля ПРИ симуляции (EditingLocked):
        /// мощность/нагрузка ВХ — управление оператора на ходу (замечание технолога п.3);
        /// NotifySceneChanged не поднимаем — тик пересоберёт сеть сам. Вне симуляции — по Apply.</summary>
        private void ApplySimLive(Action apply)
        {
            if (_obj == null || !_canvas.EditingLocked) return; // только под симуляцией
            apply();
            _drawPanel.Invalidate();
            RefreshData();
        }

        /// <summary>v42: применение введённых полей — из кнопки «Принять и закрыть»
        /// и из закрытия окна (OnFormClosed). Под симуляцией — только разрешённые поля.</summary>
        private void ApplyPending()
        {
            if (_obj == null) return;
            if (_canvas.EditingLocked && !SimRestricted) return; // при закрытии не применяем без окна
            foreach (var kv in _applyActions)
            {
                if (_canvas.EditingLocked && !_simEditable.Contains(kv.Key)) continue;
                kv.Value();
            }
            _canvas.NotifySceneChanged();
            _canvas.InvalidatePreviewCache(_obj.Kind); // v2.3-w6: превью-плитки могут устареть
            _drawPanel.Invalidate();
            RefreshData();
        }
        private bool SimRestricted => _canvas != null && _canvas.EditingLocked && _obj != null && _obj.Kind == ObjectKind.TerminalPoint;

        // v2.3-w6: иконка свотча 14×14 (в обработчике меню — аллокации вне кадра рендера)
        private static Bitmap MakeSwatchIcon(Color c)
        {
            var bmp = new Bitmap(14, 14);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                using (var br = new SolidBrush(c)) g.FillRectangle(br, 0, 0, 13, 13);
                using (var pen = new Pen(Color.FromArgb(80, 0, 0, 0))) g.DrawRectangle(pen, 0, 0, 13, 13);
            }
            return bmp;
        }

        private Label _lblPidCurrent;
        private Label _lblPidTarget;
        private ComboBox _cmbFit;
        private List<(int globalIdx, string label)> _fitItems = new List<(int globalIdx, string label)>();

        // Доставка 26.12: цвета окна — из ЕДИНОЙ палитры (Ж14: palette.json → ThemePalette),
        // как у всех форм ThemeManager.ApplyFormTheme; фолбэк — прежние литералы.
        // Экземплярные — читаются при каждом построении окна (тема актуальна).
        private readonly Color BgColor = ThemeManager.GetPalette(ThemeManager.CurrentDark).FormBg;
        private readonly Color PanelColor = ThemeManager.GetPalette(ThemeManager.CurrentDark).PanelBg;
        private readonly Color TextColor = ThemeManager.GetPalette(ThemeManager.CurrentDark).FormFg;

        /// <summary>Русское имя типа для пилюли в шапке (та же номенклатура, что в меню «Объекты»/палитре).</summary>
        private static string KindRu(ObjectKind k)
        {
            switch (k)
            {
                case ObjectKind.Tank: return "Емкость";
                case ObjectKind.Separator: return "Сепаратор";
                case ObjectKind.Reactor: return "Реактор";
                case ObjectKind.Pump: return "Насос";
                case ObjectKind.Compressor: return "Компрессор";
                case ObjectKind.Ejector: return "Эжектор";
                case ObjectKind.Column: return "Колонна";
                case ObjectKind.CalcTerminal: return "Расч. терминал";
                case ObjectKind.HeatExchanger: return "Теплообменник";
                case ObjectKind.Cooler: return "Охладитель";
                case ObjectKind.Heater: return "Нагреватель";
                case ObjectKind.Node: return "Узел";
                case ObjectKind.TerminalPoint: return "Крайняя точка";
                case ObjectKind.Furnace: return "Печь";
                case ObjectKind.Sensor: return "Датчик";
                case ObjectKind.Controller: return "Регулятор";
                default: return k.ToString();
            }
        }

        public ObjectPropertiesForm(SceneObject obj, CanvasControl canvas, Action stopSimulation = null, HydraulicsData hyd = null)
        {
            _obj = obj;
            _canvas = canvas;
            _stopSimulation = stopSimulation;
            _hyd = hyd;

            // Доставка 26.12 (замечание владельца к скриншоту меню насоса): КАРДИНАЛЬНЫЙ
            // редизайн окна — ModernUi (INDUSTRIAL-DARK): шапка с превью объекта и пилюлей
            // типа, сегментный переключатель вместо TabControl, панель свойств шире и с
            // АВТО-шириной подписей. Логика (поля/_applyActions/снапшоты/sim-ограничения)
            // — 1:1, не менялась.
            var pal = ThemeManager.GetPalette(ThemeManager.CurrentDark);
            Text = $"BUDcad 2.2 — Свойства: {obj.Name}";
            StartPosition = FormStartPosition.Manual;
            Size = new Size(880, 660);
            Font = new Font("Segoe UI", 9.75f);
            FormBorderStyle = FormBorderStyle.Sizable;
            MinimumSize = new Size(740, 520);
            BackColor = pal.FormBg;
            ForeColor = pal.FormFg;

            this.DoubleBuffered = true;
            this.SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);

            // --- вкладка «Соединения»: чертёж слева + панель свойств справа.
            // Доставка 27.12 (замечание владельца): РАМКА ВОКРУГ ЭСКИЗА УБРАНА — эскиз
            // «в поле» рисуется сам (градиент-сцена + сетка-пол + тень), рамка-системный
            // BorderStyle не нужна. Правая панель — в контейнере с нижней панелью действий
            // (DeepSeek-паттерн: «Применить/Закрыть» — всегда внизу справа, не уезжают прокруткой).
            _connHost = new Panel { Dock = DockStyle.Fill, BackColor = pal.FormBg };
            _drawPanel = new Panel { Dock = DockStyle.Fill, BackColor = pal.CanvasBgSolid };
            _drawPanel.Paint += OnDrawPanelPaint;
            typeof(Panel).InvokeMember("DoubleBuffered", System.Reflection.BindingFlags.SetProperty | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, null, _drawPanel, new object[] { true });

            // ClipPanel (WS_CLIPCHILDREN): the panel paints chrome plates for its inputs in Paint; without
            // the clip style that paint overwrote the native child windows, leaving empty plates (ghosts).
            _editPanel = new ClipPanel { Dock = DockStyle.Fill, BackColor = pal.PanelBg, AutoScroll = true, Padding = new Padding(14, 12, 12, 12) };

            // --- вкладка «Расчёт»: поток значений (FlowLayoutPanel, как раньше)
            _calcHost = new Panel { Dock = DockStyle.Fill, BackColor = pal.FormBg, Visible = false };
            _calcPanel = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(18, 14, 14, 14), BackColor = pal.FormBg };
            typeof(FlowLayoutPanel).InvokeMember("DoubleBuffered", System.Reflection.BindingFlags.SetProperty | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, null, _calcPanel, new object[] { true });
            _calcHost.Controls.Add(_calcPanel);

            // --- сегментный переключатель «Соединения | Расчёт» (вместо TabControl)
            var seg = ModernUi.Segmented(new[] { "Соединения", "Расчёт" }, i =>
            {
                _showCalc = i == 1;
                _connHost.Visible = !_showCalc;
                _calcHost.Visible = _showCalc;
                if (_showCalc) { _calcPanel.SuspendLayout(); BuildCalcTab(); _calcPanel.ResumeLayout(); }
            }, out _segSelect);

            // --- шапка: превью объекта (тот же рендер, что в плитках сайдбара), имя, тип
            Image headPreview = null;
            try { headPreview = _canvas != null ? _canvas.GetObjectPreview(obj.Kind, ThemeManager.CurrentDark) : null; }
            catch { /* превью недоступно — шапка рисует глиф-квадрат */ }
            var header = ModernUi.Header(this, headPreview, obj.Name, KindRu(obj.Kind),
                "Id " + obj.Id + "  •  " + MainForm.AppVersionStamp);

            // порядок добавления: Fill первым, затем полосы Top (док применяется с конца)
            Controls.Add(_connHost);
            Controls.Add(_calcHost);
            Controls.Add(seg);
            Controls.Add(header);

            // Доставка 27.12: правая колонка — панель свойств в контейнере с ActionsBar
            // (кнопки прижаты к низу, не прокручиваются вместе с секциями — как у DeepSeek).
            // v42 (замечание п.1): закрытие ПРИМЕНЯЕТ поля; плюс явные кнопки внизу справа.
            var propsHost = new Panel { Dock = DockStyle.Right, Width = 400, BackColor = pal.PanelBg };
            propsHost.Controls.Add(_editPanel);
            _applyBtn = ModernUi.Button("Применить изменения", 0, 0, 170, 36, null, primary: true);
            _applyBtn.Click += (s, e) =>
            {
                if (_canvas.EditingLocked && !SimRestricted)
                {
                    Toast.Show(this, "Симуляция или расчёт запущены — изменение параметров заблокировано. Остановите симуляцию.");
                    return;
                }
                SessionLog.ApplyChanges(_obj, _canvas.EditingLocked); // v42: журнал сеанса
                Toast.Show(this, "Изменения применены"); // v2.3-w6
                ApplyPending();
            };
            var acceptCloseBtn = ModernUi.Button("Принять и закрыть", 0, 0, 164, 36);
            acceptCloseBtn.Click += (s, e) => { ApplyPending(); Close(); };
            propsHost.Controls.Add(ModernUi.ActionsBar(_applyBtn, acceptCloseBtn));
            _connHost.Controls.Add(_drawPanel);
            _connHost.Controls.Add(propsHost);
            _propsHost = propsHost;

            BuildEditProps();
            RefreshData();
        }

        public void RefreshData()
        {
            _drawPanel.Invalidate();

            if (_showCalc)
            {
                BuildCalcTab();
            }
            UpdatePidLiveLabels();
        }

        private void UpdatePidLiveLabels()
        {
            if (_obj.Kind != ObjectKind.Controller) return;
            if (_lblPidCurrent == null || _lblPidTarget == null) return;

            var res = _canvas.HydraulicResult;
            double pv = 0;
            if (res != null)
            {
                var sensor = _canvas.Objects.FirstOrDefault(o => o.Id == _obj.PidSensorObjId);
                if (sensor != null)
                {
                    // v49 (разбор п.3): единая точка чтения PV (узел или труба)
                    pv = ControllerEngine.ReadSensorPv(_obj.PidMode, sensor, res);
                }
                else if (_obj.PidMode == ControllerMode.Flow && _obj.PidTargetConnId > 0)
                {
                    var edge = res.FindEdge(_obj.PidTargetConnId);
                    if (edge != null) pv = Math.Abs(edge.Q * 3600.0);
                }
            }

            _lblPidCurrent.Text =
                $"PV = {pv:0.###}\r\n" +
                $"SP = {_obj.PidSetpoint:0.###}\r\n" +
                $"MV = {_obj.PidOutput * 100:0.0}%   e = {_obj.PidSetpoint - pv:+0.###;-0.###;0}\r\n" +
                $"IAE = {_obj.PidIae:0.###}";

            var conn = _canvas.Connections.FirstOrDefault(c => c.Id == _obj.PidTargetConnId);
            if (conn == null)
            {
                _lblPidTarget.Text = "Целевая труба не задана";
                _lblPidTarget.ForeColor = Color.Orange;
                return;
            }
            string fittingInfo = _obj.PidTargetFittingIndex < 0 ? "не выбрана" : "нет арматуры"; // v23: явное «не выбрана»
            int gi = 0;
            foreach (var br in conn.Branches ?? new List<ArmatureBranch>())
            {
                if (br?.Fittings == null) continue;
                foreach (var f in br.Fittings)
                {
                    if (gi == _obj.PidTargetFittingIndex) fittingInfo = $"{f.Name}: {f.Open * 100:0.#}%";
                    gi++;
                }
            }
            _lblPidTarget.Text = $"Труба: {conn.Name}\r\nАрматура: {fittingInfo}";
            _lblPidTarget.ForeColor = Color.FromArgb(150, 200, 220);
        }

        private void BuildEditProps()
        {
            _editPanel.SuspendLayout();
            // The same rule as in BuildCalcTab: Controls.Clear() does not release the window handles of
            // the removed controls, so a rebuild (section toggle, method load) would pile up leaked HWNDs.
            var oldEditCtrls = new List<Control>(_editPanel.Controls.Cast<Control>());
            foreach (var c in oldEditCtrls) { try { c.Dispose(); } catch { /* already disposed */ } }
            _editPanel.Controls.Clear();
            _applyActions.Clear();
            _simEditable.Clear(); // v24
            _lblPidCurrent = null;
            _lblPidTarget = null;

            // Доставка 26.12: заголовок объекта перенесён В ШАПКУ окна (ModernUi.Header,
            // превью+имя+тип). В панели больше нет заголовка, прижатого к верхней
            // границе — именно он «съедал буквы сверху» (замечание владельца к скриншоту).
            // y начинается с отступа 6 — контент больше не липнет к рамке.
            int y = 6;
            // P1 UI-ревизии (PSR XLIX): секции-группы по смыслу (паттерн PropertyManager);
            // свёртывание — в следующем спринте (перенос панели на TableLayoutPanel)
            void Section(string title, bool collapsible = true)
            {
                int w = _editPanel.ClientSize.Width - _editPanel.Padding.Horizontal;
                _editPanel.Controls.Add(collapsible
                    ? ModernUi.SectionBar(title, w, SectionOpen(title), () => ToggleSection(title))
                    : ModernUi.SectionBar(title, w, true, null));
                y += 44;
            }

            Section("Общие", collapsible: false);
            _editPanel.Controls.Add(ModernUi.PropLabel("Подпись:", y));
            var tb = new TextBox { Text = _obj.Label, Location = new Point(184, y), Width = PropFieldW, BackColor = BgColor, ForeColor = TextColor };
            _applyActions[tb] = () => _obj.Label = tb.Text;
            _editPanel.Controls.Add(tb);
            y += ModernUi.RowStep;

            if (_obj.Kind != ObjectKind.Sensor)
            {
                _editPanel.Controls.Add(ModernUi.PropLabel("Отметка, м:", y));
                var numElev = new NumericUpDown { Minimum = 0, Maximum = 20, DecimalPlaces = 2, Increment = 0.1m, Value = (decimal)_obj.Elevation, Location = new Point(184, y), Width = PropFieldW, BackColor = BgColor, ForeColor = TextColor };
                _applyActions[numElev] = () => _obj.Elevation = (float)numElev.Value;
                _editPanel.Controls.Add(numElev);
                y += ModernUi.RowStep;
            }

            _editPanel.Controls.Add(ModernUi.PropLabel("Заливка:", y));
            var fillBtn = new Button { BackColor = _obj.FillColor, Size = new Size(30, 24), Location = new Point(184, y), FlatStyle = FlatStyle.Flat };
            fillBtn.FlatAppearance.BorderSize = 0;
            // v2.3-w6: палитра-свотчей (13 технологичных цветов) + «Другой…» (ColorDialog)
            fillBtn.Click += (s, e) =>
            {
                var menu = new ContextMenuStrip { ShowImageMargin = false };
                foreach (var sw in ThemeManager.SwatchPalette())
                {
                    var col = sw.Color;
                    var item = new ToolStripMenuItem(sw.Name, MakeSwatchIcon(col)) { DisplayStyle = ToolStripItemDisplayStyle.ImageAndText };
                    item.Click += (s2, e2) => fillBtn.BackColor = col;
                    menu.Items.Add(item);
                }
                menu.Items.Add(new ToolStripSeparator());
                var other = menu.Items.Add("Другой…");
                other.Click += (s2, e2) =>
                {
                    using (var dlg = new ColorDialog { FullOpen = true, Color = fillBtn.BackColor })
                        if (dlg.ShowDialog(this) == DialogResult.OK) fillBtn.BackColor = dlg.Color;
                };
                menu.Show(fillBtn, new Point(0, fillBtn.Height));
            };
            _applyActions[fillBtn] = () => _obj.FillColor = fillBtn.BackColor;
            ModernUi.RoundButton(fillBtn, 6); // скруглённый свотч цвета заливки
            _editPanel.Controls.Add(fillBtn);
            y += 46;

            if (_obj.Kind == ObjectKind.Sensor)
            {
                // v48 (оформление п.4): «Отметка, м» — датчику, как и остальным объектам
                _editPanel.Controls.Add(ModernUi.PropLabel("Отметка, м:", y));
                var numElev48 = new NumericUpDown { Minimum = 0, Maximum = 20, DecimalPlaces = 2, Increment = 0.1m, Value = (decimal)_obj.Elevation, Location = new Point(184, y), Width = PropFieldW, BackColor = BgColor, ForeColor = TextColor };
                _applyActions[numElev48] = () => _obj.Elevation = (float)numElev48.Value;
                _editPanel.Controls.Add(numElev48);
                y += ModernUi.RowStep;

                _editPanel.Controls.Add(ModernUi.PropLabel("Тип датчика:", y));
                var cmbType = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(184, y), Width = PropFieldW, BackColor = BgColor, ForeColor = TextColor, FlatStyle = FlatStyle.Flat };
                cmbType.Items.AddRange(new[] { "Расход", "Давление", "Температура", "Плотность", "Теплоемкость", "Доля отгона" });
                cmbType.SelectedIndex = (int)_obj.SensorType;
                _applyActions[cmbType] = () =>
                {
                    _obj.SensorType = (SensorType)cmbType.SelectedIndex;
                    _obj.SensorHistory.Clear();
                };
                _editPanel.Controls.Add(cmbType);
                y += ModernUi.RowStep;

                // v58.9.131 (ПРАВКА 93, З154 B2): поле постоянной времени датчика —
                // параметр сериализуется, но ввода не было; технолог не мог выставить τ.
                _editPanel.Controls.Add(ModernUi.PropLabel("Постоянная времени датчика τ, с:", y));
                var numTau131 = new NumericUpDown { Minimum = 0m, Maximum = 3600m, DecimalPlaces = 2, Increment = 0.5m, Value = (decimal)_obj.SensorTauSeconds, Location = new Point(184, y), Width = PropFieldW, BackColor = BgColor, ForeColor = TextColor };
                _applyActions[numTau131] = () => _obj.SensorTauSeconds = (double)numTau131.Value;
                new ToolTip().SetToolTip(numTau131, "Инерция показания прибора. 0 — показание мгновенное. 5.5 с — стандартное демпфирование преобразователя. Время задаётся в секундах и не зависит от шага расчёта.");
                _editPanel.Controls.Add(numTau131);
                y += ModernUi.RowStep;

                Section("Алармы");
                if (SectionOpen("Алармы"))
                {
                // === v25: алармы датчика (НН/ВН) =================================
                // v47 (замечание «оформление» п.4): НН и ВН — ДВУМЯ строками (раньше обе границы
                // в одном FlowLayoutPanel — поле ВН уезжало за пределы окна меню).
                _editPanel.Controls.Add(ModernUi.PropLabel("Алармы НН:", y));
                var rowLow47 = new FlowLayoutPanel { Location = new Point(184, y), Width = 172, Height = 26, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = new Padding(0) };
                var chkLow = new CheckBox { Text = "НН", AutoSize = true, Checked = !double.IsNaN(_obj.AlarmLow), ForeColor = TextColor, Margin = new Padding(0, 4, 2, 0) };
                var numLow = new NumericUpDown { Minimum = -1000, Maximum = 100000, DecimalPlaces = 2, Width = 62, Value = double.IsNaN(_obj.AlarmLow) ? 0m : (decimal)Math.Max(-1000.0, Math.Min(100000.0, _obj.AlarmLow)), BackColor = BgColor, ForeColor = TextColor, Margin = new Padding(0, 1, 4, 0) };
                rowLow47.Controls.Add(chkLow); rowLow47.Controls.Add(numLow);
                _editPanel.Controls.Add(rowLow47);
                _applyActions[chkLow] = () => _obj.AlarmLow = chkLow.Checked ? (double)numLow.Value : double.NaN;
                _applyActions[numLow] = () => { if (chkLow.Checked) _obj.AlarmLow = (double)numLow.Value; }; // v49 (разбор п.7): порог — тоже контрол снимка (правка числа без галочки применяется при закрытии)
                y += 38;
                _editPanel.Controls.Add(ModernUi.PropLabel("Алармы ВН:", y));
                var rowHigh47 = new FlowLayoutPanel { Location = new Point(184, y), Width = 172, Height = 26, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = new Padding(0) };
                var chkHigh = new CheckBox { Text = "ВН", AutoSize = true, Checked = !double.IsNaN(_obj.AlarmHigh), ForeColor = TextColor, Margin = new Padding(0, 4, 2, 0) };
                var numHigh = new NumericUpDown { Minimum = -1000, Maximum = 100000, DecimalPlaces = 2, Width = 62, Value = double.IsNaN(_obj.AlarmHigh) ? 100m : (decimal)Math.Max(-1000.0, Math.Min(100000.0, _obj.AlarmHigh)), BackColor = BgColor, ForeColor = TextColor, Margin = new Padding(0, 1, 0, 0) };
                rowHigh47.Controls.Add(chkHigh); rowHigh47.Controls.Add(numHigh);
                _editPanel.Controls.Add(rowHigh47);
                _applyActions[chkHigh] = () => _obj.AlarmHigh = chkHigh.Checked ? (double)numHigh.Value : double.NaN;
                _applyActions[numHigh] = () => { if (chkHigh.Checked) _obj.AlarmHigh = (double)numHigh.Value; }; // v49
                var alarmHint = new Label { Text = "НН — значение НИЖЕ нижней границы → авария (красное кольцо, запись в лог); ВН — выше верхней. Снимите галочку, чтобы отключить границу.", AutoSize = false, Width = 300, Height = 40, ForeColor = Color.FromArgb(110, 120, 135), Location = new Point(0, y + 28) };
                _editPanel.Controls.Add(alarmHint);
                y += 74;

                }
                Section("Подключение к трубе");
                if (SectionOpen("Подключение к трубе"))
                {
                // === v48 (оформление п.4): привязка датчика к трубопроводу ==========
                var tetherLbl48 = new Label
                {
                    AutoSize = false,
                    Width = 300,
                    ForeColor = Color.FromArgb(110, 120, 135),
                    Location = new Point(0, y)
                };
                _editPanel.Controls.Add(tetherLbl48);
                Button btnDetachPipe48 = null;
                void UpdateTetherInfo48()
                {
                    var conn48 = _canvas?.Connections?.FirstOrDefault(c => c != null && c.Id == _obj.SensorPipeConnId);
                    if (_obj.SensorOnPipe)
                    {
                        tetherLbl48.Text = conn48 != null
                            ? $"На трубе: «{conn48.Name}», позиция {_obj.SensorPipeT * 100:0}% вдоль трассы."
                            : "На трубе (связь не найдена — отвяжите).";
                        tetherLbl48.Height = 20;
                        if (btnDetachPipe48 != null) btnDetachPipe48.Visible = true;
                    }
                    else
                    {
                        tetherLbl48.Text = "Свободный датчик. Перетащите его на трубопровод, чтобы посадить на трубу (показания — из точки трассы, без врезки).";
                        tetherLbl48.Height = 34;
                        if (btnDetachPipe48 != null) btnDetachPipe48.Visible = false;
                    }
                }
                UpdateTetherInfo48();
                y += 40;
                btnDetachPipe48 = ModernUi.Button("Отвязать от трубы", 0, y, 200, 32, Color.FromArgb(90, 60, 40));
                btnDetachPipe48.ForeColor = Color.FromArgb(255, 220, 200);
                btnDetachPipe48.Visible = _obj.SensorOnPipe;
                btnDetachPipe48.Click += (s, e) =>
                {
                    if (_canvas.EditingLocked) { Toast.Show(this, "Симуляция запущена — изменение привязки датчика заблокировано. Остановите симуляцию."); return; }
                    _obj.SensorOnPipe = false;
                    _obj.SensorPipeConnId = 0;
                    SessionLog.UserAction($"Датчик «{_obj.Name}» отвязан от трубопровода.");
                    ApplyPending();
                    UpdateTetherInfo48();
                };
                _editPanel.Controls.Add(btnDetachPipe48);
                y += 44;
                }
            }
            else if (_obj.Kind == ObjectKind.TerminalPoint)
            {
                Section("Условия");
                if (SectionOpen("Условия"))
                {
                _editPanel.Controls.Add(ModernUi.PropLabel("Давление, бар:", y));
                decimal pVal = double.IsNaN(_obj.Pressure) ? 1.0m : (decimal)Math.Max(0.0, Math.Min(1000.0, _obj.Pressure));
                var numP = new NumericUpDown { Minimum = 0, Maximum = 1000, DecimalPlaces = 2, Increment = 0.1m, Value = pVal, Location = new Point(184, y), Width = PropFieldW, BackColor = BgColor, ForeColor = TextColor };
                _applyActions[numP] = () => _obj.Pressure = (double)numP.Value;
                _simEditable.Add(numP); // v24: разрешено при симуляции
                _editPanel.Controls.Add(numP);
                y += ModernUi.RowStep;

                _editPanel.Controls.Add(ModernUi.PropLabel("Температура, °C:", y));
                decimal tVal = double.IsNaN(_obj.Temperature) ? 20.0m : (decimal)Math.Max(-200.0, Math.Min(600.0, _obj.Temperature));
                var numT = new NumericUpDown { Minimum = -200, Maximum = 600, DecimalPlaces = 1, Increment = 1m, Value = tVal, Location = new Point(184, y), Width = PropFieldW, BackColor = BgColor, ForeColor = TextColor };
                _applyActions[numT] = () => _obj.Temperature = (double)numT.Value;
                _simEditable.Add(numT); // v24: разрешено при симуляции
                _editPanel.Controls.Add(numT);
                y += ModernUi.RowStep;

                }
                Section("Состав потока");
                if (SectionOpen("Состав потока"))
                {
                var compBtn = ModernUi.Button("Состав потока…", 0, y, 356, 34);
                _simEditable.Add(compBtn); // v27: кнопка состава гасилась при SimRestricted — исправлено
                compBtn.Click += (s, e) =>
                {
                    // Состав читается воркером (MoleFromComposition в BuildNetwork). v24: для КРАЙНЕЙ ТОЧКИ
                    // правка состава разрешена и под симуляцией (явно разрешённая операция);
                    // для остальных объектов — по-прежнему запрещена.
                    if (_canvas.EditingLocked && _obj.Kind != ObjectKind.TerminalPoint)
                    { Toast.Show(this, "Симуляция или расчёт запущены — изменение состава заблокировано. Остановите симуляцию."); return; }
                    using (var f = new CompositionForm(_obj.Name, _obj.Composition, _obj.CompBasis)) { if (ThemeManager.ShowDialogFade(f, this) == DialogResult.OK) { _obj.Composition = f.GetValues().ToList(); _obj.CompBasis = f.GetBasis(); _canvas.NotifySceneChanged(); RefreshData(); } }
                };
                _editPanel.Controls.Add(compBtn);
                y += 46;
                }
            }
            else if (_obj.IsPhaseSeparator)
            {
                Section("Геометрия");
                if (SectionOpen("Геометрия"))
                {
                _editPanel.Controls.Add(ModernUi.PropLabel("Форма:", y));
                var cbShape = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(184, y), Width = PropFieldW, BackColor = BgColor, ForeColor = TextColor, FlatStyle = FlatStyle.Flat };
                cbShape.Items.AddRange(new[] { "Вертикальная", "Горизонтальная", "Шаровая" });
                cbShape.SelectedIndex = (int)_obj.VesselShape;
                _applyActions[cbShape] = () => _obj.VesselShape = (VesselShape)cbShape.SelectedIndex;
                _editPanel.Controls.Add(cbShape);
                y += ModernUi.RowStep;

                _editPanel.Controls.Add(ModernUi.PropLabel("Диаметр, м:", y));
                var numDia = new NumericUpDown { Minimum = 0.1m, Maximum = 10, DecimalPlaces = 2, Increment = 0.1m, Value = (decimal)_obj.VesselDiameter, Location = new Point(184, y), Width = PropFieldW, BackColor = BgColor, ForeColor = TextColor };
                _applyActions[numDia] = () => { var vol108 = _editPanel.Controls.Find("numVolOv108", true).FirstOrDefault() as NumericUpDown; if (vol108 != null) try { vol108.Value = Math.Max(0m, Math.Min(vol108.Maximum, (decimal)_obj.Volume)); } catch { /* страховка v55.19: некритичное обновление отображения объёма */ } _obj.VesselDiameter = (double)numDia.Value; };
                _editPanel.Controls.Add(numDia);
                y += ModernUi.RowStep;

                if (_obj.VesselShape == VesselShape.Horizontal)
                {
                    _editPanel.Controls.Add(ModernUi.PropLabel("Длина, м:", y));
                    var numLen = new NumericUpDown { Minimum = 0.5m, Maximum = 20, DecimalPlaces = 2, Increment = 0.1m, Value = (decimal)_obj.VesselLength, Location = new Point(184, y), Width = PropFieldW, BackColor = BgColor, ForeColor = TextColor };
                    _applyActions[numLen] = () => { var vol108 = _editPanel.Controls.Find("numVolOv108", true).FirstOrDefault() as NumericUpDown; if (vol108 != null) try { vol108.Value = Math.Max(0m, Math.Min(vol108.Maximum, (decimal)_obj.Volume)); } catch { /* страховка v55.19: некритичное обновление отображения объёма */ } _obj.VesselLength = (double)numLen.Value; };
                    _editPanel.Controls.Add(numLen);
                    y += ModernUi.RowStep;
                }
                else if (_obj.VesselShape == VesselShape.Vertical)
                {
                    _editPanel.Controls.Add(ModernUi.PropLabel("Высота, м:", y));
                    var numHgt = new NumericUpDown { Minimum = 0.5m, Maximum = 20, DecimalPlaces = 2, Increment = 0.1m, Value = (decimal)_obj.Height, Location = new Point(184, y), Width = PropFieldW, BackColor = BgColor, ForeColor = TextColor };
                    // v47 (замечание «оформление» п.6): блокировка соотношения диаметр/высота —
                    // при H < 0.4·D аппарат «бесформенный». Значение тихо поджимается до минимума.
                    _applyActions[numHgt] = () =>
                    {
                        double hNew = (double)numHgt.Value;
                        double hMin = 0.4 * Math.Max(0.1, _obj.VesselDiameter);
                        if (hNew < hMin)
                        {
                            hNew = hMin;
                            numHgt.Value = (decimal)hMin;
                        }
                        _obj.HeightOverride = (float)hNew; var vol108 = _editPanel.Controls.Find("numVolOv108", true).FirstOrDefault() as NumericUpDown; if (vol108 != null) try { vol108.Value = Math.Max(0m, Math.Min(vol108.Maximum, (decimal)_obj.Volume)); } catch { /* страховка v55.19: некритичное обновление отображения объёма */ } 
                    };
                    _editPanel.Controls.Add(numHgt);
                    y += ModernUi.RowStep;
                }

                _editPanel.Controls.Add(ModernUi.PropLabel("Уровень, %:", y));
                var numLvl = new NumericUpDown { Minimum = 0, Maximum = 100, Value = (decimal)(_obj.LiquidLevel * 100), Location = new Point(184, y), Width = PropFieldW, BackColor = BgColor, ForeColor = TextColor };
                _applyActions[numLvl] = () => _obj.LiquidLevel = (double)numLvl.Value / 100.0;
                if (_obj.Kind == ObjectKind.Separator)
                {
                    // v51: 3-фазный режим — вода собирается в нижнем слое, из нижнего штуцера
                    // выводится вода (выше уровня — углеводороды, выше жидкости — газ)
                    var chk3ph51 = new CheckBox { Text = "Три фазы (вода снизу)", Checked = _obj.ThreePhase, AutoSize = true, ForeColor = TextColor };
                    _applyActions[chk3ph51] = () => _obj.ThreePhase = chk3ph51.Checked;
                    chk3ph51.CheckedChanged += (s, e) =>
                    {
                        if (chk3ph51.Checked && (_obj.WaterComposition == null || _obj.WaterComposition.Count == 0))
                        {
                            var w51 = new List<double>(new double[ComponentLibrary.MaxComponents]);
                            int iw51 = ComponentLibrary.Items.FindIndex(c => (c.Name ?? "").Trim().Equals("Вода", StringComparison.OrdinalIgnoreCase));
                            if (iw51 >= 0) w51[iw51] = 1.0;
                            _obj.WaterComposition = w51;
                        }
                    };
                    _editPanel.Controls.Add(chk3ph51);
                    y += 30;
                }
                _editPanel.Controls.Add(numLvl);
                y += ModernUi.RowStep;

                // v55.0: ручной объём аппарата (0 = по геометрии) — решение владельца
                _editPanel.Controls.Add(ModernUi.PropLabel("Объём (расч.), м³:", y));
                var numVolOv = new NumericUpDown { Minimum = 0, Maximum = 10000, DecimalPlaces = 2, Increment = 0.5m, Value = (decimal)Math.Max(0.0, _obj.Volume), ReadOnly = true, Name = "numVolOv108", Location = new Point(184, y), Width = PropFieldW, BackColor = BgColor, ForeColor = TextColor };
                new ToolTip().SetToolTip(numVolOv, "Рассчитывается из диаметра/высоты/длины (v55.19, реестр п.108 — решение владельца: объём не вводится вручную).");
                // v55.19 (реестр п.108): поле «Объём» — расчётное (только чтение); ручной ввод объёма убран.
                _editPanel.Controls.Add(numVolOv);
                y += ModernUi.RowStep;
                // v55.15 (реестр п.107): подсказка обнаружимости — Дима не нашёл, где включать динамику
                // Layout fix: the hint had no Location and therefore sat at (0,0) on top of the
                // «Общие» section and its fields; it is now placed at the y cursor and the
                // row reserve is taken from its real height after auto-sizing.
                var capHint107 = new Label { Text = "Ёмкостная динамика (набор/слив уровня) — галочка «Ёмкостная динамика» в настройках расчёта (дефолт ВКЛ с v55.16 — решение владельца; выключить: настройки расчёта → галочка «Ёмкостная динамика», реестр п.107).", AutoSize = true, MaximumSize = new Size(250, 0), Font = new Font("Segoe UI", 7.25f), ForeColor = Color.FromArgb(125, 135, 150), Location = new Point(0, y) };
                _editPanel.Controls.Add(capHint107);
                y += capHint107.Height + 6;
                y = AddHeatLossField90(y); // v58.9.127 (Блок 6): теплопередача к среде — с полем ноль достижим
                // v58.9.136 (замечание технолога): состав среды ёмкости был достижим
                // только через «Задать составы фаз вручную...» — технолог его не находил
                // и ставил уровень 0, чтобы обойти требование. Явная кнопка на месте.
                var compBtnTank136 = ModernUi.Button("Состав среды в ёмкости…", 0, y, 356, 34);
                _simEditable.Add(compBtnTank136);
                compBtnTank136.Click += (s, e) =>
                {
                    // Same guard as btnEditPhases: phases are written by the worker, editing while simulating is forbidden.
                    if (_canvas.EditingLocked) { Toast.Show(this, "Симуляция или расчёт запущены — изменение составов фаз заблокировано. Остановите симуляцию."); return; }
                    using (var f = new PhaseCompositionForm(_obj))
                    {
                        if (ThemeManager.ShowDialogFade(f, this) == DialogResult.OK)
                        {
                            _canvas.NotifySceneChanged();
                            RefreshData();
                        }
                    }
                };
                _editPanel.Controls.Add(compBtnTank136);
                y += ModernUi.RowStep;
                }
            }
            else if (_obj.Kind == ObjectKind.Pump || _obj.Kind == ObjectKind.Compressor)
            {
                // v42 (замечание технолога 1.3): «Max Q» читалось как «потенциал» — уточняем смысл.
                // v45 (замечание технолога п.1): длинные названия перекрывали поля ввода —
                // короткие подписи + подсказки.
                Section("Рабочая точка");
                if (SectionOpen("Рабочая точка"))
                {
                _editPanel.Controls.Add(ModernUi.PropLabel("Расход Q0, м³/ч:", y));
                var numQ = new NumericUpDown { Minimum = 1, Maximum = 10000, Value = (decimal)_obj.PumpMaxFlow, Location = new Point(184, y), Width = PropFieldW, BackColor = BgColor, ForeColor = TextColor };
                _applyActions[numQ] = () => _obj.PumpMaxFlow = (double)numQ.Value;
                new ToolTip().SetToolTip(numQ, "Расход при нулевом напоре (максимальная подача насоса).");
                _editPanel.Controls.Add(numQ);
                y += ModernUi.RowStep;

                _editPanel.Controls.Add(ModernUi.PropLabel("Напор H0, бар:", y));
                var numDp = new NumericUpDown { Minimum = 0.1m, Maximum = 100, Value = (decimal)_obj.PumpMaxDp, Location = new Point(184, y), Width = PropFieldW, BackColor = BgColor, ForeColor = TextColor };
                _applyActions[numDp] = () => _obj.PumpMaxDp = (double)numDp.Value;
                new ToolTip().SetToolTip(numDp, "Напор при нулевом расходе. При поджатии задвижкой расход падает, P нагнетания растёт к P всаса + H0.");
                _editPanel.Controls.Add(numDp);
                y += ModernUi.RowStep;

                // v26 (запрос технолога, ТС-35): температура потока и задание давления на выходе
                _editPanel.Controls.Add(ModernUi.PropLabel("Т потока (нач. усл.), °C:", y));
                var numPT = new NumericUpDown { Minimum = -20m, Maximum = 400m, DecimalPlaces = 1, Value = (decimal)_obj.Temperature, Location = new Point(184, y), Width = PropFieldW, BackColor = BgColor, ForeColor = TextColor };
                _applyActions[numPT] = () => _obj.Temperature = (double)numPT.Value;
                _editPanel.Controls.Add(numPT);
                y += ModernUi.RowStep;

                // v45 (замечание технолога п.1): «P вых» — РАСЧЁТНАЯ величина (P всаса + H(Q)):
                // вводить её отдельно нельзя, давление на выхлопе достигает потенциала при
                // поджатии задвижкой. Фактическое P вых — на выноске объекта и в Log_miss.
                var lblPOut45 = new Label { Text = "P вых = P всаса + H(Q) (расчёт).", Location = new Point(0, y), AutoSize = false, Width = 250, Height = 36, ForeColor = Color.FromArgb(150, 200, 220) };
                new ToolTip().SetToolTip(lblPOut45, "Давление на выхлопе — расчётное: P всаса + напор по характеристике H(Q). На свободном выходе оно близко к P всаса, при поджатии — растёт к P всаса + H0.");
                _editPanel.Controls.Add(lblPOut45);
                y += 40;

                // v34: пускатель насоса (зелёная/красная кнопка на канве — тот же флаг)
                var runBtn = new Button
                {
                    Text = _obj.PumpRunning ? "Пускатель: ВКЛ" : "Пускатель: ВЫКЛ",
                    BackColor = _obj.PumpRunning ? Color.FromArgb(70, 190, 90) : Color.FromArgb(215, 70, 60),
                    ForeColor = Color.White,
                    FlatStyle = FlatStyle.Flat,
                    Font = new Font("Segoe UI Semibold", 9.75f),
                    Cursor = Cursors.Hand,
                    Location = new Point(0, y),
                    Width = 356,
                    Height = 34
                };
                runBtn.FlatAppearance.BorderSize = 0;
                ModernUi.RoundButton(runBtn, 8); // доставка 27.12: скруглённая кнопка-пускатель
                bool runningPending = _obj.PumpRunning;
                _applyActions[runBtn] = () => _obj.PumpRunning = runningPending;
                runBtn.Click += (s, e) =>
                {
                    runningPending = !runningPending;
                    runBtn.Text = runningPending ? "Пускатель: ВКЛ" : "Пускатель: ВЫКЛ";
                    runBtn.BackColor = runningPending ? Color.FromArgb(70, 190, 90) : Color.FromArgb(215, 70, 60);
                    // v43 (аудит 2.18): пускатель — управление оператора, применяется на ходу
                    // (как мощность охладителя); вне симуляции ждёт «Применить»/закрытие.
                    // v45: переход ВКЛ→ВЫКЛ — гидравлический перезапуск в ближайший тик
                    bool wasRunning45 = _obj.PumpRunning;
                    ApplySimLive(() => { _obj.PumpRunning = runningPending; if (wasRunning45 && !runningPending) _obj.PumpColdResetPending = true; });
                    if (_canvas.EditingLocked) SessionLog.UserAction($"Пускатель насоса «{_obj.Name}»: {(!runningPending ? "ВКЛ" : "ВЫКЛ")} → {(runningPending ? "ВКЛ" : "ВЫКЛ")}");
                };
                _editPanel.Controls.Add(runBtn);
                y += 38;

                // v51: ЧРП — частотное регулирование (напор и подача масштабируются % частоты)
                }
                Section("Привод (ЧРП)");
                if (SectionOpen("Привод (ЧРП)"))
                {
                _editPanel.Controls.Add(ModernUi.PropLabel("ЧРП, %:", y));
                var numDuty51 = new NumericUpDown { Minimum = 0m, Maximum = 100m, DecimalPlaces = 0, Increment = 5m, Value = (decimal)Math.Max(0, Math.Min(100, _obj.PumpDutyPercent)), Location = new Point(184, y), Width = 96, BackColor = BgColor, ForeColor = TextColor };
                _editPanel.Controls.Add(numDuty51);
                y += ModernUi.RowStep;
                // v55.1 (Дима З6): слайдер ЧРП 0–100%. Доставка 26.12: слайдер раньше
                // уезжал за край панели (244+130 при ширине 340), а поля «ЧРП» и
                // «Кривая ЧРП» лежали в ОДНОЙ строке и перекрывали друг друга
                // («ЧРГ %: Линейная» на скриншоте владельца) — теперь СВОЯ строка
                // на всю ширину под числовым полем.
                var dutyBar = new TrackBar { Minimum = 0, Maximum = 100, TickFrequency = 10, SmallChange = 5, LargeChange = 10, Value = Math.Max(0, Math.Min(100, (int)_obj.PumpDutyPercent)), Location = new Point(184, y - 2), Width = 168, Height = 26 };
                // v55.15 (реестр п.109): ЧРП применяется НА ХОДУ (ApplySimLive — как пускатель):
                // Дима — «нельзя воспользоваться в режиме симуляции».
                dutyBar.ValueChanged += (s, e) => { if ((double)dutyBar.Value != _obj.PumpDutyPercent) { numDuty51.Value = dutyBar.Value; ApplySimLive(() => _obj.PumpDutyPercent = (double)dutyBar.Value); } };
                _applyActions[numDuty51] = () => { double v109 = (double)numDuty51.Value; _obj.PumpDutyPercent = v109; dutyBar.Value = (int)Math.Max(0, Math.Min(100, numDuty51.Value)); ApplySimLive(() => _obj.PumpDutyPercent = v109); };
                _editPanel.Controls.Add(dutyBar);
                // TrackBar auto-sizes (≈45 px with ticks): row step reserves it plus the label
                // raised by SyncRowLabels68 (bottom y+43, next caption y+51, gap 8 px).
                y += 56;

                // v55.17 (реестр п.110): выбор кривой ЧРП (замечание Димы про нелинейность)
                _editPanel.Controls.Add(ModernUi.PropLabel("Кривая ЧРП:", y));
                var cboDutyCurve110 = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, Location = new Point(184, y), Width = 150, BackColor = BgColor, ForeColor = TextColor };
                cboDutyCurve110.Items.Add("Линейная"); cboDutyCurve110.Items.Add("Реалистичная");
                cboDutyCurve110.SelectedIndex = string.Equals((_obj.PumpDutyCurve ?? "").Trim(), "Реалистичная", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
                cboDutyCurve110.SelectedIndexChanged += (s110, e110) =>
                {
                    string sel110 = (string)cboDutyCurve110.SelectedItem;
                    ApplySimLive(() => _obj.PumpDutyCurve = sel110);
                    SessionLog.UserAction($"Насос «{_obj.Name}»: кривая ЧРП — {sel110}.");
                };
                new ToolTip().SetToolTip(cboDutyCurve110, "Линейная: производительность пропорциональна уставке. Реалистичная: 0–20 % почти мёртвая зона, 20–40 % мягкий старт, 40–100 % рабочий диапазон.");
                _editPanel.Controls.Add(cboDutyCurve110);
                y += ModernUi.RowStep;

                // v34: минимально допустимое давление на всасе (разрыв струи / кавитационный кламп)
                }
                Section("Ограничения");
                if (SectionOpen("Ограничения"))
                {
                _editPanel.Controls.Add(ModernUi.PropLabel("Мин. P всаса, бар:", y));
                var numCav = new NumericUpDown { Minimum = 0m, Maximum = 5m, DecimalPlaces = 2, Increment = 0.1m, Value = (decimal)_obj.PumpCavPressureBar, Location = new Point(184, y), Width = PropFieldW, BackColor = BgColor, ForeColor = TextColor };
                _applyActions[numCav] = () => _obj.PumpCavPressureBar = (double)numCav.Value;
                _editPanel.Controls.Add(numCav);
                y += ModernUi.RowStep;

                // v35: нижний предел напора при перегрузке (правится вручную)
                var lblMH = ModernUi.PropLabel("Мин. напор при перегрузке, % (не используется):", y);
                _editPanel.Controls.Add(lblMH);
                var numMH = new NumericUpDown { Minimum = 0m, Maximum = 100m, DecimalPlaces = 0, Value = (decimal)_obj.PumpMinHeadPct, Location = new Point(184, y), Width = PropFieldW, BackColor = BgColor, ForeColor = TextColor };
                _applyActions[numMH] = () => _obj.PumpMinHeadPct = (double)numMH.Value;
                _editPanel.Controls.Add(numMH);
                // A three-line caption is taller than RowStep: advance by the real caption height so the
                // hint below it never overlaps the text.
                y += Math.Max(ModernUi.RowStep, lblMH.Height + 6);
                var mhHint = new Label
                {
                    Text = "С v58.9.134 поле НЕ участвует в расчёте: ограничение проротации снято, насос следует своей характеристике, а за её пределами поглощает перепад — это показывает индикатор в выноске. Поле сохранено для совместимости с ранее сохранёнными схемами.",
                    AutoSize = true, MaximumSize = new Size(250, 0),
                    Font = new Font("Segoe UI", 7.25f),
                    ForeColor = Color.FromArgb(125, 135, 150),
                    Location = new Point(0, y)
                };
                _editPanel.Controls.Add(mhHint);
                y += mhHint.Height + 6;
                // v55.7 (реестр п.23): NPSH — опция кривой требуемого подпора (кавитация на всасе)
                var chkNp23 = new CheckBox { Text = "NPSH-кривая (кавитация на всасе)", Checked = _obj.PumpNpshtEnabled, Location = new Point(0, y), AutoSize = true, ForeColor = TextColor };
                _applyActions[chkNp23] = () => _obj.PumpNpshtEnabled = chkNp23.Checked;
                _editPanel.Controls.Add(chkNp23);
                // 30 instead of 26: the label below rises 5 px (30 px caption over a 21 px field)
                // and would touch the checkbox bottom otherwise.
                y += 30;
                _editPanel.Controls.Add(ModernUi.PropLabel("NPSHr базовый, м:", y));
                var numNpB23 = new NumericUpDown { Minimum = 0m, Maximum = 50m, DecimalPlaces = 2, Increment = 0.5m, Value = (decimal)_obj.PumpNpshtBaseM, Location = new Point(184, y), Width = PropFieldW, BackColor = BgColor, ForeColor = TextColor };
                _applyActions[numNpB23] = () => _obj.PumpNpshtBaseM = (double)numNpB23.Value;
                _editPanel.Controls.Add(numNpB23);
                y += ModernUi.RowStep;
                _editPanel.Controls.Add(ModernUi.PropLabel("NPSHr крутизна, м/(м³/ч)²:", y));
                var numNpK23 = new NumericUpDown { Minimum = 0m, Maximum = 1m, DecimalPlaces = 4, Increment = 0.01m, Value = (decimal)_obj.PumpNpshtCurveK, Location = new Point(184, y), Width = PropFieldW, BackColor = BgColor, ForeColor = TextColor };
                _applyActions[numNpK23] = () => _obj.PumpNpshtCurveK = (double)numNpK23.Value;
                _editPanel.Controls.Add(numNpK23);
                y += ModernUi.RowStep;
                var npHint23 = new Label
                {
                    Text = "Кривая требуемого подпора: NPSHr(Q) = базовый + крутизна·Q² (Q — подача, м³/ч). Доступный подпор — от давления всаса и Psat жидкости. Если подпора меньше требуемого — подача ограничивается корнем кривой; ниже базового — срыв подачи (кавитация; событие в журнале, одноразово за сеанс).",
                    AutoSize = true, MaximumSize = new Size(250, 0),
                    Font = new Font("Segoe UI", 7.25f),
                    ForeColor = Color.FromArgb(125, 135, 150),
                    Location = new Point(0, y)
                };
                _editPanel.Controls.Add(npHint23);
                y += npHint23.Height + 6;
                }
            }
            else if (_obj.Kind == ObjectKind.Column)
            {
                // v56 (реестр п.1): колонна-абсорбер — параметры и подключения потоков (HYSYS-стиль)
                Section("Колонна");
                if (SectionOpen("Колонна"))
                {
                _editPanel.Controls.Add(ModernUi.PropLabel("Тип колонны:", y));
                var cmbType = new ComboBox { Text = _obj.ColumnType, Location = new Point(184, y), Width = 150, FlatStyle = FlatStyle.Flat, BackColor = BgColor, ForeColor = TextColor };
                cmbType.Items.AddRange(new object[] { "Distillation", "Absorber", "Refluxed Absorber", "Reboiled Absorber", "Three Phase Distillation", "Vacuum Resid Tower" });
                _applyActions[cmbType] = () => _obj.ColumnType = cmbType.Text;
                _editPanel.Controls.Add(cmbType); y += ModernUi.RowStep;

                _editPanel.Controls.Add(ModernUi.PropLabel("Число тарелок:", y));
                var numTrays = new NumericUpDown { Minimum = 1, Maximum = 200, Value = Math.Max(1, _obj.ColumnTrays), Location = new Point(184, y), Width = PropFieldW, BackColor = BgColor, ForeColor = TextColor };
                _applyActions[numTrays] = () => { _obj.ColumnTrays = (int)numTrays.Value; ColumnEngine.EnsureStates(_obj); ColumnEngine.ResetWave(_obj); }; // v56: изменение тарелок — перезапуск волны
                new ToolTip().SetToolTip(numTrays, "Число теоретических тарелок (= числу сепараторов-ячеек).");
                _editPanel.Controls.Add(numTrays); y += ModernUi.RowStep;

                _editPanel.Controls.Add(ModernUi.PropLabel("Высота, м:", y));
                var numH = new NumericUpDown { Minimum = 0.5m, Maximum = 100m, DecimalPlaces = 2, Increment = 0.5m, Value = (decimal)Math.Max(0.5, _obj.ColumnHeightM), Location = new Point(184, y), Width = PropFieldW, BackColor = BgColor, ForeColor = TextColor };
                _applyActions[numH] = () => _obj.ColumnHeightM = (double)numH.Value;
                new ToolTip().SetToolTip(numH, "Высота колонны; шаг тарелок выводится из H и N.");
                _editPanel.Controls.Add(numH); y += ModernUi.RowStep;

                _editPanel.Controls.Add(ModernUi.PropLabel("Диаметр, м:", y));
                var numD = new NumericUpDown { Minimum = 0.05m, Maximum = 10m, DecimalPlaces = 2, Increment = 0.1m, Value = (decimal)Math.Max(0.05, _obj.ColumnDiameterM), Location = new Point(184, y), Width = PropFieldW, BackColor = BgColor, ForeColor = TextColor };
                _applyActions[numD] = () => _obj.ColumnDiameterM = (double)numD.Value;
                _editPanel.Controls.Add(numD); y += ModernUi.RowStep;

                _editPanel.Controls.Add(ModernUi.PropLabel("Релаксация, 0–1:", y));
                var numR = new NumericUpDown { Minimum = 0.05m, Maximum = 1m, DecimalPlaces = 2, Increment = 0.05m, Value = (decimal)Math.Max(0.05, _obj.ColumnRelaxFactor), Location = new Point(184, y), Width = PropFieldW, BackColor = BgColor, ForeColor = TextColor };
                _applyActions[numR] = () => _obj.ColumnRelaxFactor = (double)numR.Value;
                new ToolTip().SetToolTip(numR, "Чем меньше — тем плавнее переход режима (иллюзия динамики).");
                _editPanel.Controls.Add(numR); y += ModernUi.RowStep;

                _editPanel.Controls.Add(ModernUi.PropLabel("Бюджет тарелок/тик:", y));
                var numB = new NumericUpDown { Minimum = 1, Maximum = 64, Value = Math.Max(1, _obj.ColumnTickBudget), Location = new Point(184, y), Width = PropFieldW, BackColor = BgColor, ForeColor = TextColor };
                _applyActions[numB] = () => _obj.ColumnTickBudget = (int)numB.Value;
                new ToolTip().SetToolTip(numB, "Сколько тарелок пересчитывает волна за один тик с каждой стороны (жидкость сверху, пар снизу).");
                _editPanel.Controls.Add(numB); y += ModernUi.RowStep;

                _editPanel.Controls.Add(ModernUi.PropLabel("ΔP тарелки, бар:", y));
                var numDp = new NumericUpDown { Minimum = 0m, Maximum = 0.5m, DecimalPlaces = 4, Increment = 0.001m, Value = (decimal)Math.Max(0, _obj.ColumnTrayDpBar), Location = new Point(184, y), Width = PropFieldW, BackColor = BgColor, ForeColor = TextColor };
                _applyActions[numDp] = () => _obj.ColumnTrayDpBar = (double)numDp.Value;
                new ToolTip().SetToolTip(numDp, "Давление по высоте линейно: P(t) = P_верх − ΔP·t.");
                _editPanel.Controls.Add(numDp); y += ModernUi.RowStep;

                var stLab = new Label { Text = _obj.ColumnConverged ? "Сходимость: СОШЛАСЬ (ε=" + _obj.ColumnResidual.ToString("0.0E+00") + ")" : "Сходимость: идёт расчёт (ε=" + _obj.ColumnResidual.ToString("0.0E+00") + ")", AutoSize = true, ForeColor = _obj.ColumnConverged ? Color.FromArgb(0, 170, 155) : Color.FromArgb(125, 135, 150), Location = new Point(0, y + 4) };
                _editPanel.Controls.Add(stLab); y += 44;

                }
                Section("Потоки");
                if (SectionOpen("Потоки"))
                {
                _editPanel.Controls.Add(new Label { Text = "Подключения потоков:", AutoSize = true, ForeColor = TextColor, Location = new Point(0, y) });
                y += 26;
                var lstFlows = new ListBox { Location = new Point(0, y), Width = 290, Height = 90, BackColor = BgColor, ForeColor = TextColor, IntegralHeight = false };
                Action refreshFlows = () =>
                {
                    lstFlows.Items.Clear();
                    foreach (var f in _obj.ColumnFlows)
                    {
                        var nz2 = _obj.Nozzles?.FirstOrDefault(x => x != null && x.Id == f.NozzleId);
                        lstFlows.Items.Add(f.Role + " → тарелка " + (f.StageIndex + 1) + " • штюцер «" + (nz2?.Name ?? "?") + "»");
                    }
                };
                refreshFlows();
                _editPanel.Controls.Add(lstFlows); y += 96;

                var cmbRole = new ComboBox { Text = "Feed", Location = new Point(0, y), Width = 90, FlatStyle = FlatStyle.Flat, BackColor = BgColor, ForeColor = TextColor };
                cmbRole.Items.AddRange(new object[] { "Feed", "Reflux", "Distillate", "Bottom", "OverheadVapor" });
                _editPanel.Controls.Add(cmbRole);
                var numStage = new NumericUpDown { Minimum = 1, Maximum = Math.Max(1, _obj.ColumnTrays), Location = new Point(96, y), Width = 60, BackColor = BgColor, ForeColor = TextColor };
                _editPanel.Controls.Add(numStage);
                var cmbNz = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(162, y), Width = 80, FlatStyle = FlatStyle.Flat, BackColor = BgColor, ForeColor = TextColor };
                foreach (var nz2 in _obj.Nozzles ?? new List<Nozzle>()) if (nz2 != null) cmbNz.Items.Add(nz2.Name);
                if (cmbNz.Items.Count > 0) cmbNz.SelectedIndex = 0;
                _editPanel.Controls.Add(cmbNz); y += ModernUi.RowStep;

                var btnAdd = ModernUi.Button("+ Добавить", 0, y, 100, 30);
                var btnDel = ModernUi.Button("− Удалить", 108, y, 100, 30);
                btnAdd.Click += (s, e) =>
                {
                    var nz2 = (_obj.Nozzles != null && cmbNz.SelectedIndex >= 0 && cmbNz.SelectedIndex < _obj.Nozzles.Count) ? _obj.Nozzles[cmbNz.SelectedIndex] : null;
                    if (nz2 == null) return;
                    _obj.ColumnFlows.Add(new ColumnFlowSpec { Role = cmbRole.Text, StageIndex = (int)numStage.Value - 1, NozzleId = nz2.Id, Name = nz2.Name });
                    refreshFlows();
                };
                btnDel.Click += (s, e) =>
                {
                    if (lstFlows.SelectedIndex >= 0 && lstFlows.SelectedIndex < _obj.ColumnFlows.Count) { _obj.ColumnFlows.RemoveAt(lstFlows.SelectedIndex); refreshFlows(); }
                };
                _editPanel.Controls.Add(btnAdd); _editPanel.Controls.Add(btnDel); y += 44;

                var btnMonitor = ModernUi.Button("Монитор колонны…", 216, y, 140, 30);
                btnMonitor.Click += (s, e) => { new ColumnMonitorWindow(_obj).Show(this); };
                _editPanel.Controls.Add(btnMonitor); // v67 (п.1, фаза 2.2): Specs/Monitor колонны

                var colHint = new Label
                {
                    Text = "Обязательные потоки: отбор СВЕРХУ (Distillate), подача ОРОШЕНИЯ сверху (Reflux), отбор СНИЗУ (Bottom) — замыкают рецикл-петлю. Подачи сырья (Feed) — произвольные тарелки. Волна расчёта: за тик обрабатывается ограниченное число тарелок от крайних точек.",
                    AutoSize = true, MaximumSize = new Size(290, 0), Font = new Font("Segoe UI", 7.25f), ForeColor = Color.FromArgb(125, 135, 150)
                };
                _editPanel.Controls.Add(colHint); y += 92;
                }
            }
            else if (_obj.Kind == ObjectKind.Ejector)
            {
                // v55.14 (реестр п.42): панель эжектора — ΔP всаса (п.24), коэффициент эжекции и сопло (п.42)
                Section("Эжекция");
                if (SectionOpen("Эжекция"))
                {
                _editPanel.Controls.Add(ModernUi.PropLabel("Расход эжекции Q0, м³/ч:", y));
                var numQ42 = new NumericUpDown { Minimum = 1, Maximum = 10000, Value = (decimal)_obj.PumpMaxFlow, Location = new Point(184, y), Width = PropFieldW, BackColor = BgColor, ForeColor = TextColor };
                _applyActions[numQ42] = () => _obj.PumpMaxFlow = (double)numQ42.Value;
                new ToolTip().SetToolTip(numQ42, "Номинальный расход эжекции (максимальный активный поток): фактор эжекции f = (q_акт/q_ном)².");
                _editPanel.Controls.Add(numQ42);
                y += ModernUi.RowStep;

                _editPanel.Controls.Add(ModernUi.PropLabel("ΔP всаса, бар:", y));
                var numDp42 = new NumericUpDown { Minimum = 0m, Maximum = 20m, DecimalPlaces = 2, Increment = 0.1m, Value = (decimal)_obj.EjectorSuctionDpBar, Location = new Point(184, y), Width = PropFieldW, BackColor = BgColor, ForeColor = TextColor };
                _applyActions[numDp42] = () => _obj.EjectorSuctionDpBar = (double)numDp42.Value;
                new ToolTip().SetToolTip(numDp42, "Подъём давления пассивной ветви при номинальной струе (умножается на f = (q_акт/q_ном)²).");
                _editPanel.Controls.Add(numDp42);
                y += ModernUi.RowStep;

                _editPanel.Controls.Add(ModernUi.PropLabel("К эжекции (паспорт):", y));
                var numK42 = new NumericUpDown { Minimum = 0.1m, Maximum = 10m, DecimalPlaces = 2, Increment = 0.1m, Value = (decimal)_obj.EjectorEntrainmentRatio, Location = new Point(184, y), Width = PropFieldW, BackColor = BgColor, ForeColor = TextColor };
                _applyActions[numK42] = () => _obj.EjectorEntrainmentRatio = (double)numK42.Value;
                new ToolTip().SetToolTip(numK42, "Коэффициент эжекции K = q_пас/q_акт (паспортная величина; реальные эжекторы 0.2–1.5). Эжектор не может эжектировать больше K·q_акт.");
                _editPanel.Controls.Add(numK42);
                y += ModernUi.RowStep;

                _editPanel.Controls.Add(ModernUi.PropLabel("Диаметр сопла, м:", y));
                var numD42 = new NumericUpDown { Minimum = 0.01m, Maximum = 2m, DecimalPlaces = 3, Increment = 0.01m, Value = (decimal)_obj.EjectorJetNozzleD, Location = new Point(184, y), Width = PropFieldW, BackColor = BgColor, ForeColor = TextColor };
                _editPanel.Controls.Add(new Label { Text = "Площадь сопла (расчёт):", Location = new Point(0, y + 36), Width = 165, AutoSize = false, ForeColor = Color.FromArgb(150, 160, 175) }); // ПРАВКА 90 (П8в п.5): read-only от диаметра — второй источник геометрии запрещён
                var lblArea90 = new Label { Text = "", Location = new Point(184, y + 36), Width = 120, AutoSize = false, ForeColor = TextColor };
                _editPanel.Controls.Add(lblArea90);
                Action refreshArea90 = () => lblArea90.Text = $"{Math.PI / 4.0 * _obj.EjectorJetNozzleD * _obj.EjectorJetNozzleD:0.#####} м²";
                refreshArea90();
                _applyActions[numD42] = () => { _obj.EjectorJetNozzleD = (double)numD42.Value; refreshArea90(); };
                new ToolTip().SetToolTip(numD42, "Диаметр сопла активной струи: скорость v = q/A (A = π/4·D²), ΔP сопла = ρ·v²/(2·0.98²) — в отчёт. Площадь — расчётная, отдельно не задаётся.");
                _editPanel.Controls.Add(numD42);
                y += 64;
                // ─── ПРАВКА 90 (П8в, решение владельца): пускатель, предельное противодавление, ───
                // ─── фазовый запрет и заделы под полную модель срыва (п.6-9 в расчёт не введены).  ───
                var chkRun90 = new CheckBox { Text = "Эжектор включён (пускатель)", Location = new Point(0, y), Width = 240, Height = 22, ForeColor = TextColor, Checked = _obj.EjectorRunning, AutoSize = false };
                _applyActions[chkRun90] = () => _obj.EjectorRunning = chkRun90.Checked;
                chkRun90.CheckedChanged += (s, e) => ApplySimLive(() => _obj.EjectorRunning = chkRun90.Checked);
                _simEditable.Add(chkRun90);
                new ToolTip().SetToolTip(chkRun90, "Пускатель эжектора (п.11): ВЫКЛ — ребро всаса пассивно, эжектор не сосёт. Есть и кнопка на канве (тот же флаг).");
                _editPanel.Controls.Add(chkRun90);
                // 30 instead of 26: reserve for the centred label of the next row (see SyncRowLabels68).
                y += 30;
                _editPanel.Controls.Add(ModernUi.PropLabel("Пред. противодавление, бар:", y));
                var numBp90 = new NumericUpDown { Minimum = 0m, Maximum = 100m, DecimalPlaces = 2, Increment = 0.1m, Value = (decimal)Math.Min(100.0, Math.Max(0.0, _obj.EjectorMaxBackpressureBar)), Location = new Point(184, y), Width = PropFieldW, BackColor = BgColor, ForeColor = TextColor };
                _applyActions[numBp90] = () => _obj.EjectorMaxBackpressureBar = (double)numBp90.Value;
                numBp90.ValueChanged += (s, e) => ApplySimLive(() => _obj.EjectorMaxBackpressureBar = (double)numBp90.Value);
                _simEditable.Add(numBp90);
                new ToolTip().SetToolTip(numBp90, "П.10: абсолютное давление на выходе эжектора выше лимита — всас не тянет (срыв). 0 = не задано: срыв только по ΔP всаса (п.24).");
                _editPanel.Controls.Add(numBp90);
                y += ModernUi.RowStep;
                var chkLiq90 = new CheckBox { Text = "Фазовый запрет: жидкость на всасе", Location = new Point(0, y), Width = 240, Height = 22, ForeColor = TextColor, Checked = _obj.EjectorForbidLiquid, AutoSize = false };
                _applyActions[chkLiq90] = () => _obj.EjectorForbidLiquid = chkLiq90.Checked;
                chkLiq90.CheckedChanged += (s, e) => ApplySimLive(() => _obj.EjectorForbidLiquid = chkLiq90.Checked);
                _simEditable.Add(chkLiq90);
                new ToolTip().SetToolTip(chkLiq90, "П.12: эжектор не качает жидкость — при доле пара β<0.5 на всасе (штатный flash) всас блокируется. Снять — только для моделей, где это осознанно.");
                _editPanel.Controls.Add(chkLiq90);
                // 30 instead of 26: reserve for the centred label of the next row (see SyncRowLabels68).
                y += 30;
                _editPanel.Controls.Add(ModernUi.PropLabel("Площадь горловины, м²:", y));
                var numTh90 = new NumericUpDown { Minimum = 0m, Maximum = 10m, DecimalPlaces = 4, Increment = 0.001m, Value = (decimal)Math.Min(10.0, Math.Max(0.0, _obj.EjectorThroatAreaM2)), Location = new Point(184, y), Width = PropFieldW, BackColor = BgColor, ForeColor = TextColor };
                _applyActions[numTh90] = () => _obj.EjectorThroatAreaM2 = (double)numTh90.Value;
                new ToolTip().SetToolTip(numTh90, "П.6: ЗАДЕЛ ПОД ПОЛНУЮ МОДЕЛЬ СРЫВА — в расчёте пока не участвует (решение владельца).");
                _editPanel.Controls.Add(numTh90);
                y += ModernUi.RowStep;
                _editPanel.Controls.Add(ModernUi.PropLabel("КПД сопла:", y));
                var numNe90 = new NumericUpDown { Minimum = 0m, Maximum = 1m, DecimalPlaces = 2, Increment = 0.01m, Value = (decimal)Math.Min(1.0, Math.Max(0.0, _obj.EjectorNozzleEff)), Location = new Point(184, y), Width = PropFieldW, BackColor = BgColor, ForeColor = TextColor };
                _applyActions[numNe90] = () => _obj.EjectorNozzleEff = (double)numNe90.Value;
                new ToolTip().SetToolTip(numNe90, "П.7: ЗАДЕЛ ПОД ПОЛНУЮ МОДЕЛЬ СРЫВА — в расчёте пока не участвует (решение владельца). Типовое 0.95.");
                _editPanel.Controls.Add(numNe90);
                y += ModernUi.RowStep;
                _editPanel.Controls.Add(ModernUi.PropLabel("КПД диффузора:", y));
                var numDe90 = new NumericUpDown { Minimum = 0m, Maximum = 1m, DecimalPlaces = 2, Increment = 0.01m, Value = (decimal)Math.Min(1.0, Math.Max(0.0, _obj.EjectorDiffuserEff)), Location = new Point(184, y), Width = PropFieldW, BackColor = BgColor, ForeColor = TextColor };
                _applyActions[numDe90] = () => _obj.EjectorDiffuserEff = (double)numDe90.Value;
                new ToolTip().SetToolTip(numDe90, "П.8: ЗАДЕЛ ПОД ПОЛНУЮ МОДЕЛЬ СРЫВА — в расчёте пока не участвует (решение владельца). Типовое 0.85.");
                _editPanel.Controls.Add(numDe90);
                y += ModernUi.RowStep;
                _editPanel.Controls.Add(ModernUi.PropLabel("Макс. коэффициент инжекции:", y));
                var numKm90 = new NumericUpDown { Minimum = 0m, Maximum = 10m, DecimalPlaces = 2, Increment = 0.1m, Value = (decimal)Math.Min(10.0, Math.Max(0.0, _obj.EjectorMaxEntrainmentRatio)), Location = new Point(184, y), Width = PropFieldW, BackColor = BgColor, ForeColor = TextColor };
                _applyActions[numKm90] = () => _obj.EjectorMaxEntrainmentRatio = (double)numKm90.Value;
                new ToolTip().SetToolTip(numKm90, "П.9: ЗАДЕЛ ПОД ПОЛНУЮ МОДЕЛЬ СРЫВА — в расчёте пока не участвует (решение владельца). 0 = не задано.");
                _editPanel.Controls.Add(numKm90);
                y += ModernUi.RowStep;
                var lblKrt90 = new Label
                {
                    // ПРАВКА 90 (П8в п.1-3, предостережение А): давления act/suc/out — граничные
                    // условия КРТ, НЕ поля эжектора (второй источник истины для P запрещён).
                    Text = EjectorKrtSummary90(),
                    AutoSize = true, MaximumSize = new Size(260, 0),
                    Font = new Font("Segoe UI", 7.25f),
                    ForeColor = Color.FromArgb(150, 160, 175),
                    Location = new Point(0, y)
                };
                _editPanel.Controls.Add(lblKrt90);
                y += lblKrt90.Height + 6;
                var ejHint42 = new Label
                {
                    // v58.3.4 (Д-2, Дима 8b): порты эжектора — act/suc/out (легенда узла)
                    Text = "Физика эжектора (п.42): эжектор эжектирует не больше K·q_акт (энергия струи конечна). Эжекция работает только при активной струе (f > 5 %); без струи подъём пропадает; при противодавлении выше ΔP всаса — срыв эжекции. ΔP сопла и фактический K печатаются в журнал. Порты: act — активная среда (сопло), suc — подсос (пассивная ветвь), out — выход (акт + подсос).",
                    AutoSize = true, MaximumSize = new Size(250, 0),
                    Font = new Font("Segoe UI", 7.25f),
                    ForeColor = Color.FromArgb(125, 135, 150),
                    Location = new Point(0, y)
                };
                _editPanel.Controls.Add(ejHint42);
                y += ejHint42.Height + 6; // v58.3.4 (Д-2): справка по портам — высота по факту
                }
            }
            else if (_obj.Kind == ObjectKind.Cooler || _obj.Kind == ObjectKind.Heater)
            {
                // v34 (замечание технолога): два режима задания тепла
                // v42 (замечание п.3): мощность/нагрузка меняемы НА ХОДУ симуляции — управляющие
                // сигналы (как задвижка/пускатель): при EditingLocked применяются немедленно.
                Section("Тепловой режим");
                if (SectionOpen("Тепловой режим"))
                {
                var chkPower = new CheckBox { Text = "Задавать мощностью, кВт", Location = new Point(0, y), Width = 240, Height = 22, ForeColor = TextColor, Checked = _obj.UsePowerMode, AutoSize = false };
                _applyActions[chkPower] = () => _obj.UsePowerMode = chkPower.Checked;
                chkPower.CheckedChanged += (s, e) => ApplySimLive(() => _obj.UsePowerMode = chkPower.Checked);
                _simEditable.Add(chkPower); // v42
                _editPanel.Controls.Add(chkPower);
                // 30 instead of 26: reserve for the centred label of the next row (see SyncRowLabels68).
                y += 30;

                _editPanel.Controls.Add(ModernUi.PropLabel("Мощность Q, кВт:", y));
                var numQw = new NumericUpDown { Minimum = 0, Maximum = 50000, DecimalPlaces = 1, Increment = 5m, Value = (decimal)_obj.PowerKw, Location = new Point(184, y), Width = PropFieldW, BackColor = BgColor, ForeColor = TextColor };
                _applyActions[numQw] = () => _obj.PowerKw = (double)numQw.Value;
                numQw.ValueChanged += (s, e) => ApplySimLive(() => _obj.PowerKw = (double)numQw.Value);
                _simEditable.Add(numQw); // v42
                _editPanel.Controls.Add(numQw);
                y += ModernUi.RowStep;

                if (_obj.Kind == ObjectKind.Cooler)
                {
                    // v34 (замечание технолога п.3): нагрузка АВО по теплосъёму — «вентилятор/шибера»
                    // v42 (п.3 оформления): Label перекрывал TrackBar (наложение активных областей) —
                    // подпись вынесена на свою строку выше трекбара.
                    _editPanel.Controls.Add(ModernUi.PropLabel("Нагрузка охладителя, %:", y));
                    y += 22;
                    var trkLoad = new TrackBar { Minimum = 0, Maximum = 100, TickFrequency = 10, Value = (int)Math.Round(Math.Max(0, Math.Min(100, _obj.LoadPercent))), Location = new Point(0, y), Width = 280, Height = 34 };
                    var labLoad = new Label { Text = trkLoad.Value + " %", Location = new Point(288, y + 8), AutoSize = true, ForeColor = TextColor };
                    _applyActions[trkLoad] = () => _obj.LoadPercent = trkLoad.Value;
                    trkLoad.ValueChanged += (s, e) => { labLoad.Text = trkLoad.Value + " %"; ApplySimLive(() => _obj.LoadPercent = trkLoad.Value); };
                    _simEditable.Add(trkLoad); // v42: нагрузка АВО на ходу
                    _editPanel.Controls.Add(trkLoad);
                    _editPanel.Controls.Add(labLoad);
                    // TrackBar auto-sizes (≈45 px): bottom y+45, next caption y+49, gap 4 px.
                    y += 54;
                }

                _editPanel.Controls.Add(ModernUi.PropLabel("ΔT, °C (ручной режим):", y));
                var numDt = new NumericUpDown { Minimum = -200, Maximum = 200, Value = (decimal)_obj.DeltaT, Location = new Point(184, y), Width = PropFieldW, BackColor = BgColor, ForeColor = TextColor };
                _applyActions[numDt] = () => _obj.DeltaT = (double)numDt.Value;
                numDt.ValueChanged += (s, e) => ApplySimLive(() => _obj.DeltaT = (double)numDt.Value);
                _simEditable.Add(numDt); // v42: ΔT на ходу (ручной режим ВХ)
                _editPanel.Controls.Add(numDt);
                y += ModernUi.RowStep;
                }
            }
            else if (_obj.Kind == ObjectKind.Controller)
            {
                Section("ПИД-регулятор");
                if (SectionOpen("ПИД-регулятор"))
                {
                _editPanel.Controls.Add(ModernUi.PropLabel("Режим PV (измерение):", y));
                var cmbMode = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(184, y), Width = PropFieldW, BackColor = BgColor, ForeColor = TextColor, FlatStyle = FlatStyle.Flat };
                cmbMode.Items.AddRange(new[] { "Расход", "Давление", "Температура", "Уровень" });
                cmbMode.SelectedIndex = (int)_obj.PidMode;
                _applyActions[cmbMode] = () => _obj.PidMode = (ControllerMode)Math.Max(0, Math.Min(3, cmbMode.SelectedIndex));
                _editPanel.Controls.Add(cmbMode);
                y += ModernUi.RowStep;
                // v55.2 (ревью п.4/53): ПИД «Уровень» без подключённой ёмкости — PV всегда 0
                // (датчик не хранит уровень). Явное предупреждение оператору.
                if (_obj.PidMode == ControllerMode.Level && !_canvas.Objects.Any(o53 => o53 != null && o53.Id != _obj.Id && (o53.Kind == ObjectKind.Tank || o53.Kind == ObjectKind.Separator || o53.Kind == ObjectKind.Reactor)))
                {
                    _editPanel.Controls.Add(new Label { Text = "Регулятор уровня: не найдена подключённая ёмкость — PV уровня = 0", ForeColor = Color.FromArgb(230, 120, 90), AutoSize = false, Width = 356, Height = 36, Location = new Point(0, y) });
                    // 44 instead of 40: the caption of the next row rises 5 px (see SyncRowLabels68).
                    y += 44;
                }

                _editPanel.Controls.Add(ModernUi.PropLabel("Kp:", y));
                var numKp = new NumericUpDown { Minimum = 0m, Maximum = 100m, DecimalPlaces = 4, Increment = 0.01m, Value = (decimal)Math.Max(0, Math.Min(100, _obj.PidKp)), Location = new Point(184, y), Width = PropFieldW, BackColor = BgColor, ForeColor = TextColor };
                _applyActions[numKp] = () => _obj.PidKp = (double)numKp.Value;
                _editPanel.Controls.Add(numKp);
                y += ModernUi.RowStep;

                _editPanel.Controls.Add(ModernUi.PropLabel("Ti, с (0=выкл):", y));
                var numTi = new NumericUpDown { Minimum = 0m, Maximum = 10000m, DecimalPlaces = 2, Increment = 0.5m, Value = (decimal)Math.Max(0, Math.Min(10000, _obj.PidTi)), Location = new Point(184, y), Width = PropFieldW, BackColor = BgColor, ForeColor = TextColor };
                _applyActions[numTi] = () => _obj.PidTi = (double)numTi.Value;
                _editPanel.Controls.Add(numTi);
                y += ModernUi.RowStep;

                _editPanel.Controls.Add(ModernUi.PropLabel("Td, с (0=выкл):", y));
                var numTd = new NumericUpDown { Minimum = 0m, Maximum = 1000m, DecimalPlaces = 3, Increment = 0.05m, Value = (decimal)Math.Max(0, Math.Min(1000, _obj.PidTd)), Location = new Point(184, y), Width = PropFieldW, BackColor = BgColor, ForeColor = TextColor };
                _applyActions[numTd] = () => _obj.PidTd = (double)numTd.Value;
                _editPanel.Controls.Add(numTd);
                y += ModernUi.RowStep;

                _editPanel.Controls.Add(ModernUi.PropLabel("Уставка SP:", y));
                var numSp = new NumericUpDown { Minimum = -1000m, Maximum = 100000m, DecimalPlaces = 3, Increment = 0.1m, Value = (decimal)Math.Max(-1000, Math.Min(100000, _obj.PidSetpoint)), Location = new Point(184, y), Width = PropFieldW, BackColor = BgColor, ForeColor = TextColor };
                _applyActions[numSp] = () => _obj.PidSetpoint = (double)numSp.Value;
                _editPanel.Controls.Add(numSp);
                y += ModernUi.RowStep;

                _editPanel.Controls.Add(ModernUi.PropLabel("Измерение (PV):", y));
                var cmbSensor = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(184, y), Width = 180, BackColor = BgColor, ForeColor = TextColor, FlatStyle = FlatStyle.Flat };
                cmbSensor.Items.Add("(не задан — расход с трубы)");
                var sensors = _canvas.Objects.Where(o => o.Kind == ObjectKind.Sensor).ToList();
                foreach (var s in sensors) cmbSensor.Items.Add($"{s.Name} [{s.SensorType}]");
                int selSensorIdx = 0;
                for (int i = 0; i < sensors.Count; i++) if (sensors[i].Id == _obj.PidSensorObjId) { selSensorIdx = i + 1; break; }
                if (cmbSensor.Items.Count > 0) cmbSensor.SelectedIndex = selSensorIdx;
                _applyActions[cmbSensor] = () =>
                {
                    int idx = cmbSensor.SelectedIndex - 1;
                    _obj.PidSensorObjId = (idx >= 0 && idx < sensors.Count) ? sensors[idx].Id : 0;
                };
                _editPanel.Controls.Add(cmbSensor);
                y += ModernUi.RowStep;

                _editPanel.Controls.Add(ModernUi.PropLabel("Труба (арматура):", y));
                var cmbConn = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(184, y), Width = 180, BackColor = BgColor, ForeColor = TextColor, FlatStyle = FlatStyle.Flat };
                cmbConn.Items.Add("(не задана)");
                var conns = _canvas.Connections.ToList();
                foreach (var c in conns) cmbConn.Items.Add(c.Name);
                int selConnIdx = 0;
                for (int i = 0; i < conns.Count; i++) if (conns[i].Id == _obj.PidTargetConnId) { selConnIdx = i + 1; break; }
                if (cmbConn.Items.Count > 0) cmbConn.SelectedIndex = selConnIdx;
                // Живой список (ревью v17 У1.1): при смене целевой трубы список арматур перестраивается
                // немедленно. Модель по-прежнему обновляется только по Apply: перестройку НЕ делаем внутри
                // apply-действия — цикл foreach по _applyActions не должен мутировать словарь.
                cmbConn.SelectedIndexChanged += (s, e) =>
                {
                    int idx = cmbConn.SelectedIndex - 1;
                    int connId = (idx >= 0 && idx < conns.Count) ? conns[idx].Id : 0;
                    RebuildFittingCombo(connId);
                };
                _applyActions[cmbConn] = () =>
                {
                    int idx = cmbConn.SelectedIndex - 1;
                    _obj.PidTargetConnId = (idx >= 0 && idx < conns.Count) ? conns[idx].Id : 0;
                    // Защита (ревью v16 У1.2): у новой трубы может не быть арматур — индекс сбрасываем,
                    // иначе контроллер искал несуществующую арматуру и «молча» не двигал клапан.
                    var tConn = _canvas.Connections.FirstOrDefault(c => c.Id == _obj.PidTargetConnId);
                    int total = 0;
                    if (tConn?.Branches != null) foreach (var br in tConn.Branches) total += br?.Fittings?.Count ?? 0;
                    if (total == 0 || _obj.PidTargetFittingIndex >= total) _obj.PidTargetFittingIndex = 0;
                };
                _editPanel.Controls.Add(cmbConn);
                y += ModernUi.RowStep;

                _editPanel.Controls.Add(ModernUi.PropLabel("Арматура трубы:", y));
                // ComboBox вместо числового индекса (ревью v16 У1.2): оператор ставил «1», а первая арматура —
                // индекс 0; теперь выбор по имени, «нет арматуры» видно сразу. Построение списка вынесено
                // в RebuildFittingCombo (ревью v17 У1.1): тот же код срабатывает при смене целевой трубы.
                _cmbFit = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(184, y), Width = 180, BackColor = BgColor, ForeColor = TextColor, FlatStyle = FlatStyle.Flat };
                // Действие Apply создаётся ОДИН раз и читает актуальный список из поля _fitItems
                // (ревью v18 У1.1): RebuildFittingCombo больше не трогает _applyActions — событие
                // SelectedIndexChanged не мутирует словарь, «пропажа» действия невозможна.
                _applyActions[_cmbFit] = () =>
                {
                    int sel = _cmbFit.SelectedIndex;
                    if (_fitItems.Count == 0) { _obj.PidTargetFittingIndex = 0; return; }
                    // v23: sel 0 = «(не выбрано)» → PidTargetFittingIndex = -1 (контроллер не двигает арматуру)
                    _obj.PidTargetFittingIndex = (sel >= 1 && sel - 1 < _fitItems.Count) ? _fitItems[sel - 1].globalIdx : -1;
                };
                RebuildFittingCombo();
                _editPanel.Controls.Add(_cmbFit);
                y += ModernUi.RowStep;

                var chkObserve = new CheckBox
                {
                    Text = "Только наблюдение (не писать MV в арматуру)",
                    Checked = _obj.PidObserveOnly,
                    Location = new Point(0, y),
                    AutoSize = true,
                    ForeColor = Color.LightGray,
                    MaximumSize = new Size(300, 0)
                };
                _applyActions[chkObserve] = () => _obj.PidObserveOnly = chkObserve.Checked;
                _editPanel.Controls.Add(chkObserve);
                y += 30;

                _lblPidCurrent = new Label
                {
                    Location = new Point(0, y),
                    AutoSize = false,
                    Width = 356,
                    Height = 90,
                    ForeColor = Color.FromArgb(180, 220, 240),
                    BackColor = BgColor,
                    Font = new Font("Consolas", 9f),
                    Padding = new Padding(6),
                    Text = "Запустите симуляцию"
                };
                _editPanel.Controls.Add(_lblPidCurrent);
                y += 96;

                _lblPidTarget = new Label
                {
                    Location = new Point(0, y),
                    AutoSize = false,
                    Width = 356,
                    Height = 44,
                    ForeColor = Color.FromArgb(150, 200, 220),
                    Font = new Font("Segoe UI", 8.5f, FontStyle.Italic),
                    Text = ""
                };
                _editPanel.Controls.Add(_lblPidTarget);
                y += 52;

                var btnReset = ModernUi.Button("Сбросить ПИД-состояние", 0, y, 356, 32, Color.FromArgb(80, 60, 110));
                btnReset.ForeColor = Color.White;
                btnReset.Click += (s, e) => { ControllerEngine.Reset(_obj); RefreshData(); };
                _editPanel.Controls.Add(btnReset);
                y += 44;

                var btnTune = ModernUi.Button("Автонастройка ПИД… (Nelder–Mead)", 0, y, 356, 32, Color.FromArgb(0, 130, 180));
                btnTune.ForeColor = Color.White;
                btnTune.Click += (s, e) =>
                {
                    _stopSimulation?.Invoke();
                    using (var f = new PidTunerForm(_obj, _canvas.Objects, _canvas.Connections, _canvas, _hyd))
                    {
                        var res = ThemeManager.ShowDialogFade(f, this);
                        _canvas.Invalidate();
                        _drawPanel.Invalidate();
                        RefreshData();
                        if (res == DialogResult.OK)
                            Toast.Show(this, "Параметры ПИД применены. Запустите симуляцию для проверки.");
                    }
                };
                _editPanel.Controls.Add(btnTune);
                y += 40;
                }
            }

            if (_obj.HasPorts)
            {
                _editPanel.Controls.Add(ModernUi.PropLabel("KF, Вт/К:", y));
                var tbKf = new TextBox { Text = _obj.HxKF.ToString("0.##"), Location = new Point(184, y), Width = PropFieldW, BackColor = BgColor, ForeColor = TextColor };
                _applyActions[tbKf] = () => { if (double.TryParse(tbKf.Text, out double v)) _obj.HxKF = v; };
                _editPanel.Controls.Add(tbKf);
                y += ModernUi.RowStep;
                // v58.9.64 (Дима П6г): выбор схемы теплообмена — авто/прямоток/противоток
                var cbFlow = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(184, y), Width = 180, BackColor = BgColor, ForeColor = TextColor };
                cbFlow.Items.AddRange(new object[] { "Авто (по потоку)", "Прямоток", "Противоток" });
                cbFlow.SelectedIndex = _obj.HxCounterFlowOverride == null ? 0 : (_obj.HxCounterFlowOverride.Value ? 2 : 1);
                _editPanel.Controls.Add(ModernUi.PropLabel("Схема ТО:", y));
                _editPanel.Controls.Add(cbFlow);
                _applyActions[cbFlow] = () => { _obj.HxCounterFlowOverride = cbFlow.SelectedIndex == 0 ? (bool?)null : (cbFlow.SelectedIndex == 2); };
                y += ModernUi.RowStep;
                if (_obj.Kind == ObjectKind.HeatExchanger)
                {
                    // ПРАВКА 90 (П6б, решение владельца): объёмы пространств ТО — физическая инерция
                    // наполнения/опорожнения; привязка горячего к трубному/межтрубному — явная.
                    _editPanel.Controls.Add(ModernUi.PropLabel("Объём трубного простр., м³:", y));
                    var numTv90 = new NumericUpDown { Minimum = 0.01m, Maximum = 1000m, DecimalPlaces = 2, Increment = 0.1m, Value = (decimal)Math.Min(1000.0, Math.Max(0.01, _obj.HxTubeVolume)), Location = new Point(184, y), Width = PropFieldW, BackColor = BgColor, ForeColor = TextColor };
                    _applyActions[numTv90] = () => _obj.HxTubeVolume = (double)numTv90.Value;
                    new ToolTip().SetToolTip(numTv90, "П6б: объём трубного пространства — из него считается физическая инерция наполнения (1→5 бар за секунды, не мгновенно). Ёмкость стороны = V/P.");
                    _editPanel.Controls.Add(numTv90);
                    y += ModernUi.RowStep;
                    _editPanel.Controls.Add(ModernUi.PropLabel("Объём межтрубн. простр., м³:", y));
                    var numSv90 = new NumericUpDown { Minimum = 0.01m, Maximum = 1000m, DecimalPlaces = 2, Increment = 0.1m, Value = (decimal)Math.Min(1000.0, Math.Max(0.01, _obj.HxShellVolume)), Location = new Point(180, y), Width = PropFieldW, BackColor = BgColor, ForeColor = TextColor };
                    _applyActions[numSv90] = () => _obj.HxShellVolume = (double)numSv90.Value;
                    new ToolTip().SetToolTip(numSv90, "П6б: объём межтрубного пространства (та же физическая инерция для своей стороны).");
                    _editPanel.Controls.Add(numSv90);
                    y += ModernUi.RowStep;
                    var chkTh90 = new CheckBox { Text = "Горячее — в трубах", Location = new Point(0, y), Width = 240, Height = 22, ForeColor = TextColor, Checked = _obj.HxTubeSideIsHot, AutoSize = false };
                    _applyActions[chkTh90] = () => _obj.HxTubeSideIsHot = chkTh90.Checked;
                    new ToolTip().SetToolTip(chkTh90, "П6б: конструктивно бывает и «горячее в трубах», и «горячее в межтрубном». Включено — горячая сторона = трубное пространство (объём выше); выключено (дефолт) — холодная в трубах.");
                    _editPanel.Controls.Add(chkTh90);
                    y += 38;
                }
            }

            if (_obj.Kind == ObjectKind.Reactor)
            {
                y = AddHeatLossField90(y); // v58.9.127 (Блок 6): теплопередача к среде для реактора
                Section("Реакции");
                if (SectionOpen("Реакции"))
                {
                var btnReact = ModernUi.Button("Настроить реакции…", 0, y, 356, 32);
                btnReact.FlatAppearance.BorderSize = 0;
                btnReact.Click += (s, e) =>
                {
                    // Воркер перебирает Reactions в ApplyReactionsToMoles — правка под симуляцией запрещена (ревью v11-2)
                    if (_canvas.EditingLocked) { Toast.Show(this, "Симуляция или расчёт запущены — изменение реакций заблокировано. Остановите симуляцию."); return; }
                    using (var f = new ReactorForm(_obj))
                    {
                        ThemeManager.ShowDialogFade(f, this);
                        // v50 (этап 2, замечание технолога): «настройки реакции не сохранились» —
                        // фиксируем в журнале фактическое состояние реакций объекта
                        int rxCount = _obj.Reactions?.Count ?? 0;
                        SessionLog.UserAction(rxCount > 0
                            ? $"Реактор «{_obj.Name}»: reactions сохранены ({rxCount} шт.), конверсия считается в симуляции (не зависит от «ёмкостной динамики»)."
                            : $"Реактор «{_obj.Name}»: реакции НЕ заданы — конверсии не будет. Проверьте нажатие «Сохранить» в окне реакций.");
                        _canvas.NotifySceneChanged(); _drawPanel.Invalidate(); RefreshData();
                    }
                };
                _editPanel.Controls.Add(btnReact);
                y += 46;
                // v55.15 (реестр п.111): кнопка ПОЛНОГО сброса таблицы реакций — Дима:
                // «прошлые компоненты не удалились или остались где-то в памяти», кнопки сброса нет.
                var btnClearRx = ModernUi.Button("Очистить таблицу реакций", 0, y, 356, 32, Color.FromArgb(150, 70, 60));
                btnClearRx.ForeColor = Color.White;
                btnClearRx.FlatAppearance.BorderSize = 0;
                btnClearRx.Click += (s, e) =>
                {
                    if (_canvas.EditingLocked) { MessageBox.Show(this, "Симуляция или расчёт запущены — изменение реакций заблокировано. Остановите симуляцию.", "BUDcad 2.1", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
                    _obj.Reactions = new List<ReactorReaction>();
                    SessionLog.UserAction($"Реактор «{_obj.Name}»: таблица реакций ОЧИЩЕНА (полный сброс по кнопке оператора).");
                    _canvas.NotifySceneChanged(); _drawPanel.Invalidate(); RefreshData();
                };
                _editPanel.Controls.Add(btnClearRx);
                y += 46;
                }
            }

            if (_obj.Kind == ObjectKind.Furnace)
            {
                Section("Печь");
                if (SectionOpen("Печь"))
                {
                var btnFurnace = ModernUi.Button("Настроить печь…", 0, y, 356, 32);
                btnFurnace.FlatAppearance.BorderSize = 0;
                btnFurnace.Click += (s, e) =>
                {
                    // FurnaceConfig читается воркером каждый тик — правка под симуляцией запрещена (ревью v11-2)
                    if (_canvas.EditingLocked) { Toast.Show(this, "Симуляция или расчёт запущены — изменение конфигурации печи заблокировано. Остановите симуляцию."); return; }
                    using (var f = new FurnaceEditorForm(_obj))
                    {
                        ThemeManager.ShowDialogFade(f, this);
                        // RefreshFurnaceNozzles мог удалить штуцера (пустые Flows) — чистим связи на них (ревью v13 п.14)
                        _canvas.Connections.RemoveAll(c =>
                            (c.FromId == _obj.Id && c.FromNozzleId > 0 && _obj.FindNozzle(c.FromNozzleId) == null) ||
                            (c.ToId == _obj.Id && c.ToNozzleId > 0 && _obj.FindNozzle(c.ToNozzleId) == null));
                        _canvas.NotifySceneChanged(); _drawPanel.Invalidate(); RefreshData();
                    }
                };
                _editPanel.Controls.Add(btnFurnace);
                y += 46;
                }
            }

            if (_obj.HasEditableNozzles)
            {
                Section("Штюцеры");
                if (SectionOpen("Штюцеры"))
                {
                var btnNoz = ModernUi.Button("Управление штуцерами…", 0, y, 356, 32);
                btnNoz.FlatAppearance.BorderSize = 0;
                btnNoz.Click += (s, e) =>
                {
                    // Штуцера — часть сети (BuildNetwork читает каждый тик) — правка под симуляцией запрещена (ревью v11-2)
                    if (_canvas.EditingLocked) { Toast.Show(this, "Симуляция или расчёт запущены — управление штуцерами заблокировано. Остановите симуляцию."); return; }
                    using (var f = new NozzleListForm(_obj, _canvas.Connections))
                    {
                        ThemeManager.ShowDialogFade(f, this);
                        int removed = _canvas.Connections.RemoveAll(c =>
                            (c.FromId == _obj.Id && c.FromNozzleId > 0 && _obj.FindNozzle(c.FromNozzleId) == null) ||
                            (c.ToId == _obj.Id && c.ToNozzleId > 0 && _obj.FindNozzle(c.ToNozzleId) == null));
                        if (removed > 0) MessageBox.Show("Удалено связей, потерявших штуцер: " + removed);
                        _canvas.NotifySceneChanged(); _drawPanel.Invalidate(); RefreshData();
                    }
                };
                _editPanel.Controls.Add(btnNoz);
                y += 46;
                }
            }

            // v48 (оформление п.4): «отвязка объектов» — объект убирается из схемы, а его
            // связи ОСТАЮТСЯ с замороженными свободными концами: свойства связи, отводы,
            // краны и ОК сохраняются; концы можно перетащить на новый объект.
            if (_obj.Kind != ObjectKind.TerminalPoint)
            {
                var btnDetachObj48 = ModernUi.Button("Отвязать от трубопроводов", 0, y, 356, 32, Color.FromArgb(90, 60, 40));
                btnDetachObj48.ForeColor = Color.FromArgb(255, 220, 200);
                btnDetachObj48.Click += (s, e) => { if (_canvas.EditingLocked) { Toast.Show(this, "Симуляция запущена — отвязка объектов заблокирована. Остановите симуляцию."); return; } ApplyPending(); DetachObjectKeepConnections48(); Close(); };
                _editPanel.Controls.Add(btnDetachObj48);
                y += 44;
            }

            // v24: при симуляции в крайней точке блокируем визуально всё, кроме разрешённых полей.
            // v29 (замечание оператора): надписи (Label) больше НЕ гасятся — отключённый Label
            // на тёмной панели рисует текст почти чёрным («чёрное на чёрном»). Гасим только поля ввода.
            // P0 UI-ревизии: гашение РЕКУРСИВНОЕ — элементы внутри контейнеров тоже гасятся
            // (кроме _applyBtn — кнопка живёт в ActionsBar); поведение для прямых детей сохранено.
            if (SimRestricted)
            {
                void DisableNonEditable(Control root)
                {
                    foreach (Control c in root.Controls)
                    {
                        if (c is Label) continue;
                        if (ReferenceEquals(c, _applyBtn)) continue;
                        if (!_simEditable.Contains(c)) c.Enabled = false;
                        DisableNonEditable(c);
                    }
                }
                DisableNonEditable(_editPanel);
            }

            // v58 (реестр п.120, Т2/Т4/Т5): расчётный терминал — подгрузка метода из стороннего
            // файла и окно просмотра. Редактирование метода из BUDcad НЕ делается — только
            // утилита BUDcadMethodEditor + новая подгрузка (решение владельца 15.11).
            if (_obj.Kind == ObjectKind.CalcTerminal)
            {
                Section("Метод расчёта");
                if (SectionOpen("Метод расчёта"))
                {
                // Доставка 27.12: раскладка секции «Метод расчёта» — в общий ритм панели
                // (элементы без координат складывались в (0,0) — «наложение шрифтов»);
                // кнопки — ModernUi.Button полной ширины, свеђённые.
                _editPanel.Controls.Add(new Label { Text = "Метод: " + (string.IsNullOrEmpty(_obj.TerminalMethodName) ? "не загружен" : _obj.TerminalMethodName), AutoSize = false, Width = 356, Height = 18, Location = new Point(2, y), ForeColor = Color.FromArgb(172, 181, 194), Font = new Font("Segoe UI", 8.25f) });
                y += 24;
                _editPanel.Controls.Add(new Label { Text = "Статус: " + (_obj.TerminalMethodStatus ?? "—"), AutoSize = false, Width = 356, Height = 18, Location = new Point(2, y), ForeColor = Color.FromArgb(172, 181, 194), Font = new Font("Segoe UI", 8.25f) });
                y += 24;
                _editPanel.Controls.Add(new Label { Text = "hash: " + (string.IsNullOrEmpty(_obj.TerminalMethodHash) ? "—" : _obj.TerminalMethodHash.Substring(0, Math.Min(12, _obj.TerminalMethodHash.Length))) + "…", AutoSize = false, Width = 356, Height = 18, Location = new Point(2, y), ForeColor = Color.FromArgb(128, 137, 152), Font = new Font("Consolas", 8.25f) });
                y += 28;
                var loadBtn = ModernUi.Button("Загрузить метод (.bmethod)…", 0, y, 356, 32);
                loadBtn.Click += (s, e) =>
                {
                    if (TerminalApply.PickAndLoad(this, _obj, out var notes))
                    {
                        Toast.Show(this, string.Join("\n", notes));
                        BuildEditProps();
                        BuildCalcTab();
                    }
                    else BuildEditProps();
                };
                _editPanel.Controls.Add(loadBtn);
                y += 44;
                var viewBtn = ModernUi.Button("Метод: просмотр (порты/математика)…", 0, y, 356, 32);
                viewBtn.Click += (s, e) => { new TerminalMethodWindow(_obj).Show(this); };
                _editPanel.Controls.Add(viewBtn);
                y += 44;
                // v62 (R3): переопределение значений параметров экземпляра (метод не правится)
                var paramsBtn = ModernUi.Button("Параметры метода (экземпляр)…", 0, y, 356, 32);
                paramsBtn.Click += (s, e) =>
                {
                    if (string.IsNullOrEmpty(_obj.TerminalMethodHash)) { Toast.Show(this, "Метод не загружен — переопределять нечего."); return; }
                    new TerminalParamsWindow(_obj).ShowDialog(this);
                    _canvas.NotifySceneChanged(); _drawPanel.Invalidate(); RefreshData();
                };
                _editPanel.Controls.Add(paramsBtn);
                y += 44;
                var dirBtn = ModernUi.Button("Открыть каталог методов (BUDcad_Methods)", 0, y, 356, 32);
                dirBtn.Click += (s, e) => TerminalApply.OpenMethodsFolder();
                _editPanel.Controls.Add(dirBtn);
                y += 44;
                }
            }

            // ПАКЕТ 68-И (лечение рассинхрона): подписи центрируются по фактическим высотам полей,
            // AutoScrollMinSize — по фактическому низу содержимого (единая геометрия строк).
            SyncRowLabels68();

            // Доставка 27.12: финальный проход панели — ModernUi.Chrome: поля получают
            // скруглённые подложки-«хром» (рисует панель ПОД вводами), вводы — без
            // системных рамок, из палитры; перекраска ThemeManager маркер уважает.
            ModernUi.Chrome(_editPanel);

            _editPanel.ResumeLayout(true);
        }

        /// <summary>ПАКЕТ 68-И: единая геометрия строк панели свойств. Подписи (PropLabel) центрируются
        /// по фактическому центру своих полей (высоты полей различаются по типу контрола), а
        /// AutoScrollMinSize ставится по фактическому низу содержимого — ход ползунка равен ходу
        /// содержимого.</summary>
        private void SyncRowLabels68()
        {
            var fields = new List<Control>();
            var labels = new List<Label>();
            foreach (Control c in _editPanel.Controls)
            {
                if (c is TextBox || c is NumericUpDown || c is ComboBox) fields.Add(c);
                else if (c is Label l && (l.Tag as string) == ModernUi.LabelTag) labels.Add(l);
            }
            var used = new HashSet<Label>();
            foreach (var f in fields)
            {
                // ПАКЕТ 71-И: force handle creation so Height is the real one (18/21), not the default 24.
                f.CreateControl();
                int fc = f.Top + f.Height / 2;
                Label best = null;
                int bestD = int.MaxValue;
                foreach (var l in labels)
                {
                    if (used.Contains(l) || l.Left >= f.Left) continue;
                    int d = Math.Abs(l.Top + l.Height / 2 - fc);
                    if (d < bestD && d <= 30) { bestD = d; best = l; }
                }
                if (best == null) continue;
                int top = f.Top + f.Height / 2 - best.Height / 2;
                // Clamp: the centred label must not rise into the control of the previous row
                // (a 30 px label over a 21 px field rises 5 px and overlapped checkboxes by 1 px).
                int prevBottom = int.MinValue;
                foreach (Control c in _editPanel.Controls)
                {
                    if (c == f || c == best) continue;
                    if (c.Bottom <= f.Top && c.Bottom > prevBottom) prevBottom = c.Bottom;
                }
                if (prevBottom != int.MinValue && top < prevBottom + 2) top = prevBottom + 2;
                best.Top = top;
                used.Add(best);
            }
            // AutoScroll-панель держит координаты детей в клиентских (уже сдвинутых прокруткой) единицах,
            // поэтому виртуальный низ содержимого = Bottom − AutoScrollPosition.Y (отрицателен при прокрутке).
            int scrollY = _editPanel.AutoScrollPosition.Y;
            int maxBottom = 0;
            foreach (Control c in _editPanel.Controls)
            {
                int bottom = c.Bottom - scrollY;
                if (bottom > maxBottom) maxBottom = bottom;
            }
            _editPanel.AutoScrollMinSize = new Size(0, maxBottom + 5);
        }

        private string GetCompString(double[] moleFracs)
        {
            if (moleFracs == null) return "—";
            var parts = new List<string>();
            for (int i = 0; i < moleFracs.Length; i++)
            {
                if (moleFracs[i] > 0.001)
                {
                    parts.Add($"{ComponentLibrary.NameAt(i)}: {moleFracs[i] * 100:0.#}%");
                }
            }
            return parts.Count > 0 ? string.Join("; ", parts) : "—";
        }

        /// <summary>Перестроить ComboBox арматуры под целевую трубу ПИД (ревью v17 У1.1).
        /// connId — явный Id трубы (из живого выбора cmbConn); без параметра — модель _obj.PidTargetConnId.
        /// v18 У1.1: метод НЕ трогает _applyActions — действие Apply создано один раз и читает
        /// актуальный список из _fitItems; здесь обновляются только Items и SelectedIndex.</summary>
        private void RebuildFittingCombo(int? connId = null)
        {
            var cmbFit = _cmbFit;
            if (cmbFit == null || _obj == null) return;
            int target = connId ?? _obj.PidTargetConnId;
            var targetConn = _canvas.Connections.FirstOrDefault(c => c.Id == target);
            _fitItems = SceneConnection.CollectFittings(targetConn);
            cmbFit.Items.Clear();
            if (_fitItems.Count == 0)
            {
                cmbFit.Items.Add("(нет арматуры на трубе)");
                cmbFit.SelectedIndex = 0;
                cmbFit.Enabled = false;
            }
            else
            {
                // v23: первая строка — явное «(не выбрано)» (PidTargetFittingIndex = -1).
                // Унаследованное неявное «первый элемент» убрано: оператор выбирает цель сам.
                // Старые проекты со значением 0 (глобальный индекс первой арматуры) остаются
                // валидными и по-прежнему указывают на свою арматуру.
                cmbFit.Items.Add("(не выбрано)");
                foreach (var it in _fitItems) cmbFit.Items.Add(it.label);
                int cur = _fitItems.FindIndex(f => f.globalIdx == _obj.PidTargetFittingIndex);
                cmbFit.SelectedIndex = cur >= 0 ? cur + 1 : 0;
                cmbFit.Enabled = true;
            }
        }

        private void BuildCalcTab()
        {
            _calcPanel.SuspendLayout();
            // v29: Controls.Clear() НЕ освобождает дескрипторы окон снятых контролов — при
            // симуляции вкладка «Расчёт» перестраивается на каждом тике, и за минуты работы
            // копится очередь финализации → «Ошибка при создании дескриптора окна». Освобождаем явно.
            var oldCtrls = new List<Control>(_calcPanel.Controls.Cast<Control>());
            foreach (var c in oldCtrls) { try { c.Dispose(); } catch { /* контрол уже освобождён */ } }
            _calcPanel.Controls.Clear();

            // Блок «Действия» (ревью v16 У1.1, У2.2): раньше вкладка показывала только посчитанное —
            // FlashForm существовал, но был недоступен из UI; оператор не мог выполнить Задачу 3.
            var flashBtn = ModernUi.Button("Однократное испарение…", 0, 0, 240, 34, Color.FromArgb(0, 120, 100));
            flashBtn.ForeColor = Color.White;
            flashBtn.Cursor = Cursors.Hand;
            flashBtn.Click += (s, e) =>
            {
                using (var ff = new FlashForm(_obj, _canvas.HydraulicResult))
                {
                    if (ff.ShowDialog(FindForm()) == DialogResult.OK && ff.Result != null)
                        _canvas.NotifyFlashComputed(_obj.Id, ff.Result);
                }
            };
            // Отступ кнопки — через Margin (ревью v17 У2.1): FlowLayoutPanel сам управляет расположением,
            // ручная правка Top у соседних контролов не работала и убрана.
            flashBtn.Margin = new Padding(0, 0, 0, 8);
            _calcPanel.Controls.Add(flashBtn);

            if (_obj.Kind == ObjectKind.Sensor)
            {
                var chartPanel = new Panel { Width = _calcPanel.Width - 40, Height = 400, BackColor = Color.FromArgb(30, 33, 40) };
                chartPanel.Paint += (s, e) => DrawSensorGraph(e.Graphics, chartPanel.Width, chartPanel.Height);
                _calcPanel.Controls.Add(chartPanel);
                _calcPanel.ResumeLayout();
                return;
            }

            if (_obj.Kind == ObjectKind.Controller)
            {
                var res = _canvas.HydraulicResult;
                _calcPanel.Controls.Add(MakeCalcLabel("ПИД-регулятор", TextColor, true, 11f));
                _calcPanel.Controls.Add(MakeCalcRow("Режим", _obj.PidMode.ToString()));
                _calcPanel.Controls.Add(MakeCalcRow("Kp / Ti / Td", $"{_obj.PidKp:0.####} / {_obj.PidTi:0.##} / {_obj.PidTd:0.###}"));
                _calcPanel.Controls.Add(MakeCalcRow("Уставка SP (задание)", _obj.PidSetpoint.ToString("0.###")));
                _calcPanel.Controls.Add(MakeCalcRow("Текущее MV (положение клапана)", $"{_obj.PidOutput * 100:0.0}%"));
                _calcPanel.Controls.Add(MakeCalcRow("IAE (∫|e|dt)", _obj.PidIae.ToString("0.###")));
                string satState = (_obj.PidOutput <= 0.0 || _obj.PidOutput >= 1.0) ? "НАСЫЩЕН (клапан в упоре)" : "в рабочем диапазоне";
                _calcPanel.Controls.Add(MakeCalcRow("Состояние", satState));
                _calcPanel.Controls.Add(MakeCalcRow("Арматура на трубе", (ControllerEngine.TargetFittingCountFor(_obj.Id) > 0 ? ControllerEngine.TargetFittingCountFor(_obj.Id).ToString() : "не задана") + (_obj.PidTargetFittingIndex < 0 ? "" : $" (индекс {_obj.PidTargetFittingIndex})")));

                if (res != null)
                {
                    _calcPanel.Controls.Add(MakeCalcLabel("Текущее состояние", TextColor, true, 11f));
                    var sensor = _canvas.Objects.FirstOrDefault(o => o.Id == _obj.PidSensorObjId);
                    if (sensor != null)
                    {
                        var node = res.Nodes.FirstOrDefault(n => n.ObjId == sensor.Id && (n.NozzleId > 0 || n.IsVesselPad)); // v2.3-п1.2
                        if (node != null)
                        {
                            _calcPanel.Controls.Add(MakeCalcRow("Датчик", sensor.Name));
                            _calcPanel.Controls.Add(MakeCalcRow("P", node.Pressure.ToString("0.###") + " бар"));
                            _calcPanel.Controls.Add(MakeCalcRow("T", (double.IsNaN(node.Temperature) ? "—" : node.Temperature.ToString("0.#")) + " °C"));
                            double q = HydraulicEngine.ComputeFeedQ(res, node.Key);
                            _calcPanel.Controls.Add(MakeCalcRow("Q (feed)", q.ToString("0.###") + " м³/ч"));
                        }
                    }
                    else
                    {
                        _calcPanel.Controls.Add(MakeCalcLabel("Датчик не задан", Color.Orange, false, 9f));
                    }

                    var conn = _canvas.Connections.FirstOrDefault(c => c.Id == _obj.PidTargetConnId);
                    if (conn != null)
                    {
                        _calcPanel.Controls.Add(MakeCalcRow("Труба", conn.Name));
                        var edge = res.FindEdge(conn.Id);
                        if (edge != null)
                        {
                            _calcPanel.Controls.Add(MakeCalcRow("Q на трубе", Math.Abs(edge.Q * 3600.0).ToString("0.###") + " м³/ч"));
                            _calcPanel.Controls.Add(MakeCalcRow("ΔP", edge.Dp.ToString("0.###") + " бар"));
                        }
                    }
                    else
                    {
                        _calcPanel.Controls.Add(MakeCalcLabel("Труба не задана", Color.Orange, false, 9f));
                    }
                }
                else
                {
                    _calcPanel.Controls.Add(MakeCalcLabel("Нет данных. Выполните гидравлический расчёт.", Color.DarkOrange, true, 11f));
                }
                _calcPanel.ResumeLayout();
                return;
            }

            var res2 = _canvas.HydraulicResult;
            if (res2 == null)
            {
                _calcPanel.Controls.Add(MakeCalcLabel("Нет данных. Выполните гидравлический расчёт.", Color.DarkOrange, true, 12f));
                _calcPanel.ResumeLayout();
                return;
            }

            var node2 = res2.Nodes.FirstOrDefault(n => n.ObjId == _obj.Id && (n.NozzleId > 0 || n.IsVesselPad)); // v2.3-п1.2

            _calcPanel.Controls.Add(MakeCalcLabel("Общие показатели", TextColor, true, 11f));
            _calcPanel.Controls.Add(MakeCalcRow("Давление, бар", node2?.Pressure.ToString("0.###") ?? "—"));
            _calcPanel.Controls.Add(MakeCalcRow("Температура, °C", node2 != null && !double.IsNaN(node2.Temperature) ? node2.Temperature.ToString("0.#") : "—"));

            double inFlow = 0;
            foreach (var c in _canvas.Connections)
            {
                var edge = res2.FindEdge(c.Id);
                if (edge != null)
                {
                    if (edge.NodeBKey == node2?.Key && edge.Q > 0) inFlow += edge.Q;
                    else if (edge.NodeAKey == node2?.Key && edge.Q < 0) inFlow += -edge.Q;
                }
            }
            _calcPanel.Controls.Add(MakeCalcRow("Суммарный вход, м³/ч", (inFlow * 3600.0).ToString("0.###")));

            if (node2?.MoleFractions != null)
            {
                _calcPanel.Controls.Add(MakeCalcLabel("Термодинамика", TextColor, true, 11f));
                double rhoMix = HydraulicEngine.CalculateDensity(node2.MoleFractions, node2.Temperature, node2.Pressure);
                double visc = HydraulicEngine.CalculateViscosity(node2.MoleFractions, node2.Temperature, node2.Pressure);
                var massFracs = TemperaturePropagator.MassFromMole(node2.MoleFractions);
                double cp = 0;
                if (massFracs != null)
                {
                    for (int i = 0; i < massFracs.Length; i++) if (massFracs[i] > 0) cp += massFracs[i] * ComponentLibrary.Items[i].HeatCapacityMass(node2.Temperature);
                }
                var flash = FlashEngine.FlashFor(node2.MoleFractions, node2.Pressure, node2.Temperature);

                _calcPanel.Controls.Add(MakeCalcRow("Плотность, кг/м³", rhoMix.ToString("0.#")));
                _calcPanel.Controls.Add(MakeCalcRow("Вязкость, Па·с", visc.ToString("E2")));
                _calcPanel.Controls.Add(MakeCalcRow("Теплоемкость Cp", cp.ToString("0.###") + " кДж/(кг·К)"));
                _calcPanel.Controls.Add(MakeCalcRow("Доля отгона (β)", flash.Beta.ToString("0.####")));
                _calcPanel.Controls.Add(MakeCalcRow("Состав (мол. %)", GetCompString(node2.MoleFractions)));
            }

            _calcPanel.Controls.Add(new Panel { Height = 10 });

            switch (_obj.Kind)
            {
                case ObjectKind.Tank:
                case ObjectKind.Separator:
                    _calcPanel.Controls.Add(MakeCalcLabel("Фазовое состояние в аппарате", TextColor, true, 11f));
                    if (node2?.MoleFractions != null)
                        _calcPanel.Controls.Add(MakeCalcRow("Состав входа (мол. %)", GetCompString(node2.MoleFractions)));

                    string vaporStr = GetCompString(_obj.VaporComposition.ToArray());
                    string liquidStr = GetCompString(_obj.LiquidComposition.ToArray());
                    _calcPanel.Controls.Add(MakeCalcRow("Газовая фаза (мол. %)", vaporStr));
                    _calcPanel.Controls.Add(MakeCalcRow("Масса газа, кг", _obj.VaporMass.ToString("0.##")));
                    _calcPanel.Controls.Add(MakeCalcRow("Жидкая фаза (мол. %)", liquidStr));
                    _calcPanel.Controls.Add(MakeCalcRow("Масса жидкости, кг", _obj.LiquidMass.ToString("0.##")));
                    _calcPanel.Controls.Add(MakeCalcRow("Масса воды, кг", _obj.WaterMass.ToString("0.##")));
                    _calcPanel.Controls.Add(MakeCalcRow("Уровень жидкости", $"{(_obj.LiquidLevel * 100):0.#} %"));
                    _calcPanel.Controls.Add(MakeCalcRow("Уровень воды", $"{(_obj.WaterLevel * 100):0.#} %"));

                    var btnEditPhases = ModernUi.Button("Задать составы фаз вручную…", 0, 0, 356, 32);
                    btnEditPhases.Click += (s, e) => {
                        // Фазы (Vapor/LiquidComposition) пишутся воркером — правка под симуляцией запрещена (ревью v11-2)
                        if (_canvas.EditingLocked) { Toast.Show(this, "Симуляция или расчёт запущены — изменение составов фаз заблокировано. Остановите симуляцию."); return; }
                        using (var f = new PhaseCompositionForm(_obj))
                        {
                            if (ThemeManager.ShowDialogFade(f, this) == DialogResult.OK)
                            {
                                _canvas.NotifySceneChanged();
                                RefreshData();
                            }
                        }
                    };
                    _calcPanel.Controls.Add(btnEditPhases);
                    break;

                case ObjectKind.Pump:
                    _calcPanel.Controls.Add(MakeCalcLabel("Насос", TextColor, true, 11f));
                    double qPump = inFlow * 3600.0;
                    double dpPump = 0;
                    var pIn = res2.FindNode(_obj.Id + ":n" + _obj.Nozzles.FirstOrDefault(n => n.Role == NozzleRole.PumpIn)?.Id);
                    var pOut = res2.FindNode(_obj.Id + ":n" + _obj.Nozzles.FirstOrDefault(n => n.Role == NozzleRole.PumpOut)?.Id);
                    if (pIn != null && pOut != null) dpPump = pOut.Pressure - pIn.Pressure;
                    _calcPanel.Controls.Add(MakeCalcRow("Расход, м³/ч", qPump.ToString("0.##")));
                    _calcPanel.Controls.Add(MakeCalcRow("Напор (ΔP), бар", dpPump.ToString("0.###")));
                    double powerKw = (qPump / 3600.0) * (dpPump * 1e5) / 1000.0 / 0.7;
                    _calcPanel.Controls.Add(MakeCalcRow("Мощность, кВт", powerKw.ToString("0.##")));
                    break;

                case ObjectKind.Heater:
                case ObjectKind.Cooler:
                    _calcPanel.Controls.Add(MakeCalcLabel("Теплообмен", TextColor, true, 11f));
                    var inNoz = _obj.Nozzles.FirstOrDefault(n => n.Role == NozzleRole.HeaterIn || n.Role == NozzleRole.CoolerIn);
                    var outNoz = _obj.Nozzles.FirstOrDefault(n => n.Role == NozzleRole.HeaterOut || n.Role == NozzleRole.CoolerOut);
                    var inN = inNoz != null ? res2.FindNode($"{_obj.Id}:n{inNoz.Id}") : null;
                    var outN = outNoz != null ? res2.FindNode($"{_obj.Id}:n{outNoz.Id}") : null;
                    double qHeater = inFlow * 3600.0;
                    if (inN != null && outN != null)
                    {
                        _calcPanel.Controls.Add(MakeCalcRow("T входа, °C", inN.Temperature.ToString("0.#")));
                        _calcPanel.Controls.Add(MakeCalcRow("T выхода, °C", outN.Temperature.ToString("0.#")));
                        _calcPanel.Controls.Add(MakeCalcRow("Расход, м³/ч", qHeater.ToString("0.##")));
                        double duty = Math.Abs(_obj.DeltaT) * qHeater / 3600.0 * 850 * 2.0;
                        if (_obj.UsePowerMode && _obj.PowerKw > 0)
                            duty = _obj.PowerKw * Math.Max(0, Math.Min(100, _obj.LoadPercent)) / 100.0;
                        _calcPanel.Controls.Add(MakeCalcRow("Тепловая нагрузка, кВт", duty.ToString("0.#")));
                    }
                    break;

                case ObjectKind.HeatExchanger:
                    _calcPanel.Controls.Add(MakeCalcLabel("Теплообменник", TextColor, true, 11f));
                    if (res2.HxResults.TryGetValue(_obj.Id, out var hx))
                    {
                        _calcPanel.Controls.Add(MakeCalcRow("Тепловая нагрузка, кВт", (hx.DutyW / 1000.0).ToString("0.###")));
                        _calcPanel.Controls.Add(MakeCalcRow("Горячий: T вх → вых, °C", $"{hx.THotIn:0.#} → {hx.THotOut:0.#}"));
                        _calcPanel.Controls.Add(MakeCalcRow("Горячий: расход, м³/ч", hx.QHot.ToString("0.##")));
                        _calcPanel.Controls.Add(MakeCalcRow("Холодный: T вх → вых, °C", $"{hx.TColdIn:0.#} → {hx.TColdOut:0.#}"));
                        _calcPanel.Controls.Add(MakeCalcRow("Холодный: расход, м³/ч", hx.QCold.ToString("0.##")));
                    }
                    else
                    {
                        _calcPanel.Controls.Add(MakeCalcLabel("Теплообменник не рассчитан (нет данных).", Color.Gray, false, 9f));
                    }
                    break;

                case ObjectKind.Furnace:
                    _calcPanel.Controls.Add(MakeCalcLabel("Печь", TextColor, true, 11f));
                    if (res2.FurnaceResults.TryGetValue(_obj.Id, out var fr))
                    {
                        _calcPanel.Controls.Add(MakeCalcRow("Топливо (LHV), МДж/м³", fr.FuelLHV.ToString("0.##")));
                        _calcPanel.Controls.Add(MakeCalcRow("Тепловыделение, кВт", (fr.QTotalW / 1000.0).ToString("0.###")));
                        _calcPanel.Controls.Add(MakeCalcRow("Температура дымовых газов, °C", fr.FlueGasTempC.ToString("0.#")));
                        _calcPanel.Controls.Add(MakeCalcRow("Температура пустых трубок, °C", fr.EmptyTubeTempC.ToString("0.#")));

                        _calcPanel.Controls.Add(new Panel { Height = 15 });
                        _calcPanel.Controls.Add(MakeCalcLabel("Нагрев потоков", TextColor, true, 10f));
                        for (int i = 0; i < _obj.FurnaceConfig.Flows.Count; i++)
                        {
                            var flow = _obj.FurnaceConfig.Flows[i];
                            double q = i < fr.PerFlowHeatW.Length ? fr.PerFlowHeatW[i] : 0;
                            double t = i < fr.PerFlowOutletTempC.Length ? fr.PerFlowOutletTempC[i] : 0;
                            _calcPanel.Controls.Add(MakeCalcRow(flow.Name + " Q, кВт", (q / 1000.0).ToString("0.###")));
                            _calcPanel.Controls.Add(MakeCalcRow(flow.Name + " T вых, °C", t.ToString("0.#")));
                        }
                    }
                    else
                    {
                        _calcPanel.Controls.Add(MakeCalcLabel("Печь не рассчитана (нет данных).", Color.Gray, false, 9f));
                    }
                    break;

                case ObjectKind.Reactor:
                    _calcPanel.Controls.Add(MakeCalcLabel("Реактор", TextColor, true, 11f));
                    _calcPanel.Controls.Add(MakeCalcRow("Расход, м³/ч", (inFlow * 3600.0).ToString("0.###")));
                    if (node2?.MoleFractions != null && !double.IsNaN(node2.Temperature))
                    {
                        var flash = FlashEngine.FlashFor(node2.MoleFractions, node2.Pressure, node2.Temperature);
                        _calcPanel.Controls.Add(MakeCalcRow("Доля отгона (β)", flash.Beta.ToString("0.####")));
                    }
                    break;
            }

            _calcPanel.ResumeLayout();
        }

        private void DrawSensorGraph(Graphics g, int w, int h)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BgColor); // доставка 26.12: подложка графика — из темы

            var hist = _obj.SensorHistory;
            if (hist == null || hist.Count == 0)
            {
                g.DrawString("Нет данных для графика. Запустите симуляцию.", new Font("Segoe UI", 10), new SolidBrush(TextColor), 20, 20);
                return;
            }

            float marginLeft = 60, marginRight = 20, marginTop = 30, marginBottom = 40;
            float plotW = w - marginLeft - marginRight;
            float plotH = h - marginTop - marginBottom;

            double minVal = hist.Min();
            double maxVal = hist.Max();
            // v29 (замечание оператора): минимальный размах шкалы — 5% от абсолютного уровня,
            // иначе шум датчика выглядит «пилой» на всю высоту. Возле нуля шкалой остаётся
            // сам разброс данных.
            double span0 = maxVal - minVal;
            double level0 = Math.Max(Math.Abs(minVal), Math.Abs(maxVal));
            double minSpan0 = level0 > 1e-9 ? 0.05 * level0 : 0.0;
            if (minSpan0 > span0)
            {
                double mid0 = (minVal + maxVal) / 2.0;
                minVal = mid0 - minSpan0 / 2.0;
                maxVal = mid0 + minSpan0 / 2.0;
            }
            if (Math.Abs(maxVal - minVal) < 1e-9) { maxVal = minVal + 1; minVal -= 1; }

            using (var pen = new Pen(PanelColor))
            {
                for (int i = 0; i <= 4; i++)
                {
                    float y = marginTop + plotH * i / 4f;
                    g.DrawLine(pen, marginLeft, y, marginLeft + plotW, y);
                    double val = maxVal - (maxVal - minVal) * i / 4.0;
                    using (var lb = new SolidBrush(TextColor)) g.DrawString(val.ToString("0.##"), new Font("Consolas", 8), lb, 5, y - 8);
                }
            }

            using (var tb = new SolidBrush(TextColor)) g.DrawString(GetSensorTitle(), new Font("Segoe UI", 9, FontStyle.Bold), tb, 5, 5);

            using (var pen = new Pen(Color.FromArgb(0, 170, 150), 2.5f))
            {
                var points = new PointF[hist.Count];
                for (int i = 0; i < hist.Count; i++)
                {
                    float x = marginLeft + plotW * i / Math.Max(1, hist.Count - 1);
                    float y = marginTop + plotH - (float)((hist[i] - minVal) / (maxVal - minVal) * plotH);
                    points[i] = new PointF(x, y);
                }
                if (points.Length > 1) g.DrawLines(pen, points);
            }

            if (hist.Count > 1)
            {
                using (var font = new Font("Consolas", 8))
                {
                    float yPos = marginTop + plotH + 6;
                    int steps = 4;
                    for (int i = 0; i <= steps; i++)
                    {
                        float t = i / (float)steps;
                        float x = marginLeft + plotW * t;
                        int secVal = (int)Math.Round((hist.Count - 1) * t);
                        var sz = g.MeasureString(secVal.ToString(), font);
                        g.DrawString(secVal.ToString(), font, new SolidBrush(TextColor), x - sz.Width / 2, yPos);
                    }
                }
            }
            else
            {
                g.DrawString("0", new Font("Consolas", 8), new SolidBrush(TextColor), marginLeft - 4, marginTop + plotH + 6);
            }
        }

        private string GetSensorTitle()
        {
            switch (_obj.SensorType)
            {
                case SensorType.Temperature: return "Температура, °C";
                case SensorType.Pressure: return "Давление, бар";
                case SensorType.Flow: return "Расход, м³/ч";
                case SensorType.Density: return "Плотность, кг/м³";
                case SensorType.HeatCapacity: return "Теплоемкость, кДж/(кг·К)";
                case SensorType.PhaseFraction: return "Доля отгона (β)";
                default: return "Значение";
            }
        }

        private Control MakeCalcRow(string name, string value)
        {
            // Доставка 26.12: строки вкладки «Расчёт» — сетка «имя → значение» (имя
            // приглушено слева, значение Semibold прижато вправо) — как сводка AutoCAD
            // Properties; было «Имя: Значение» в одну строку на АвтоСайзе.
            var pal = ThemeManager.GetPalette(ThemeManager.CurrentDark);
            int w = Math.Max(280, _calcPanel.ClientSize.Width - 40);
            var row = new Panel { Width = w, Height = 24, Margin = new Padding(0, 2, 0, 2), BackColor = pal.FormBg };
            var nameL = new Label
            {
                Text = name,
                AutoSize = false,
                Dock = DockStyle.Left,
                Width = w * 58 / 100 - 8,
                ForeColor = Color.FromArgb(140, 150, 165),
                Font = new Font("Segoe UI", 9f),
                TextAlign = ContentAlignment.MiddleLeft,
            };
            var valL = new Label
            {
                Text = value,
                AutoSize = false,
                Dock = DockStyle.Fill,
                ForeColor = pal.FormFg,
                Font = new Font("Segoe UI Semibold", 9.5f),
                TextAlign = ContentAlignment.MiddleRight,
            };
            row.Controls.Add(valL);
            row.Controls.Add(nameL);
            return row;
        }

        private Label MakeCalcLabel(string text, Color color, bool bold, float size)
        {
            // Доставка 27.12 (ModernUi v2): заголовок блока расчёта — секция-минимум
            // (приглушённые КАПС + волосяная линия) — тот же язык, что у панели свойств.
            var pal2 = ThemeManager.GetPalette(ThemeManager.CurrentDark);
            var l = new Label
            {
                Text = text.ToUpperInvariant(),
                AutoSize = false,
                Width = Math.Max(280, _calcPanel.ClientSize.Width - 40),
                Height = 32,
                Margin = new Padding(0, 14, 0, 4),
                Font = new Font("Segoe UI Semibold", 8.75f),
                ForeColor = color == TextColor ? (pal2.IsDark ? Color.FromArgb(128, 137, 152) : Color.FromArgb(112, 122, 136)) : color,
                TextAlign = ContentAlignment.MiddleLeft,
                Tag = ModernUi.LabelDimTag,
            };
            l.Paint += (s, e) =>
            {
                using (var pen = new Pen(pal2.InputBorder))
                    e.Graphics.DrawLine(pen, 0, l.Height - 1, l.Width, l.Height - 1);
            };
            return l;
        }

        private void OnDrawPanelPaint(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(PanelColor);
            if (_obj == null) return;

            // Доставка 27.12 (замечание владельца: «эскиз — просто линия, нужна имитация
            // 3D и игра теней, объект стоит на поле; рамку вокруг убрать»): эскиз рисует
            // RenderObjectSketch канвы — НАСТОЯЩИЙ 3D-рендер схемы (грани/блики/штрих),
            // сцена-градиент, изометрическая сетка-пол, контактная тень под объектом и
            // штуцеры-кубики с подписями портов («pump_in → Объект-2»). РАМКИ вокруг
            // эскиза больше нет (BorderStyle убран с панели).
            int w = Math.Max(1, _drawPanel.ClientSize.Width);
            int h = Math.Max(1, _drawPanel.ClientSize.Height);
            Bitmap sketch = null;
            try { sketch = _canvas != null ? _canvas.RenderObjectSketch(_obj, w, h, ThemeManager.CurrentDark) : null; }
            catch { /* эскиз не критичен — окно свойств работает и без превью */ }
            if (sketch != null)
            {
                g.DrawImage(sketch, new Rectangle(0, 0, w, h));
                sketch.Dispose();
                return;
            }
            // фолбэк: канвы нет (например, окно из теста) — аккуратная подпись по центру
            using (var f = new Font("Segoe UI", 9f))
            using (var br = new SolidBrush(TextColor))
            {
                var sz = g.MeasureString("Эскиз недоступен", f);
                g.DrawString("Эскиз недоступен", f, br, (w - sz.Width) / 2, (h - sz.Height) / 2);
            }
        }

        /// <summary>v42 (замечание технолога п.1 оформления): закрытие окна применяет введённые
        /// поля — как в меню связи с v37. Под симуляцией — только разрешённые поля.</summary>
        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            // v43 (аудит 2.6): применяем ТОЛЬКО при фактических изменениях — пустое открытие/
            // закрытие больше не сбрасывает гидравлический расчёт.
            if (_applyActions.Count > 0 && !SameAsSnapshot())
            {
                SessionLog.ChangesOnClose(_obj, _canvas.EditingLocked); // v42: журнал сеанса
                ApplyPending();
            }
        }
        /// <summary>v58.9.127 (ПРАВКА 90, Блок 6, решение владельца): поле «Теплопередача к среде».
        /// ОБЯЗАТЕЛЬНО: без поля ввода технолог физически не может выставить ноль (идеальную
        /// изоляцию), а сохранение всегда ставит HeatLossCoeffSet=true — признак был бы мёртвым
        /// грузом. Minimum=0; дефолт 10 (голая сталь на воздухе).</summary>
        private int AddHeatLossField90(int y)
        {
            _editPanel.Controls.Add(ModernUi.PropLabel("Потери в среду, Вт/(м²·К):", y));
            var numHL90 = new NumericUpDown { Minimum = 0m, Maximum = 10000m, DecimalPlaces = 2, Increment = 1m, Value = (decimal)Math.Min(10000.0, Math.Max(0.0, _obj.HeatLossCoeff)), Location = new Point(184, y), Width = PropFieldW, BackColor = BgColor, ForeColor = TextColor };
            _applyActions[numHL90] = () => _obj.HeatLossCoeff = (double)numHL90.Value;
            new ToolTip().SetToolTip(numHL90, "10 — голая сталь на воздухе. 0 — идеальная изоляция (потерь нет). Ёмкость 1 м³ воды при 10: постоянная времени ≈ 24 ч.");
            _editPanel.Controls.Add(numHL90);
            return y + ModernUi.RowStep;
        }

        /// <summary>ПРАВКА 90 (П8в, предостережение А): ЧИТАЕМАЯ сводка давлений подключённых КРТ
        /// для портов эжектора act/suc/out. Давления — граничные условия сети (терминалы), НЕ поля
        /// эжектора: второй источник истины для P запрещён (класс дефекта «два механизма пишут P»).
        /// Только чтение, без записи в объект.</summary>
        private string EjectorKrtSummary90()
        {
            var parts = new List<string>();
            var res = _canvas != null ? _canvas.HydraulicResult : null;
            foreach (var portName in new[] { "act", "suc", "out" })
            {
                var nz = _obj.Nozzles != null ? _obj.Nozzles.FirstOrDefault(n => n != null && n.Name == portName) : null;
                string desc = "не подключён";
                var c = nz == null || _canvas == null ? null : _canvas.Connections.FirstOrDefault(cc => cc != null &&
                    ((cc.ToId == _obj.Id) && (cc.ToNozzleId == nz.Id || cc.ToPort == nz.Name)) ||
                    ((cc.FromId == _obj.Id) && (cc.FromNozzleId == nz.Id || cc.FromPort == nz.Name)));
                if (c != null && _canvas != null)
                {
                    int otherId = c.FromId == _obj.Id ? c.ToId : c.FromId;
                    var other = _canvas.Objects.FirstOrDefault(x => x != null && x.Id == otherId);
                    if (other != null)
                    {
                        double p = double.NaN;
                        var nd = res != null ? res.Nodes.FirstOrDefault(n => n.ObjId == other.Id && !double.IsNaN(n.Pressure)) : null;
                        if (nd != null) p = nd.Pressure;
                        else if (!double.IsNaN(other.Pressure)) p = other.Pressure;
                        else if (!double.IsNaN(other.GasPressure)) p = other.GasPressure;
                        desc = $"{other.Name}{(!double.IsNaN(p) ? " — " + p.ToString("0.##") + " бар" : " — нет данных")}";
                    }
                }
                parts.Add($"{portName}: {desc}");
            }
            return "Давления подключённых КРТ (справка, не поле эжектора): " + string.Join("; ", parts);
        }

        // === v48 (оформление п.4): «отвязка объекта» от трубопроводов ===================
        private void DetachObjectKeepConnections48()
        {
            if (_obj == null || _canvas == null) return;
            // v49 (разбор п.10/11/13): под симуляцией структурная правка запрещена;
            // undo-снимок и уведомление сцены обязательны (dirty, инвалидация расчёта).
            if (_canvas.EditingLocked)
            {
                Toast.Show(this, "Симуляция запущена — отвязка объектов заблокирована. Остановите симуляцию.");
                return;
            }
            _canvas.PushUndoState();
            var o = _obj;
            foreach (var c in _canvas.Connections.ToList())
            {
                if (c.FromId == o.Id && c.ToId == o.Id) { _canvas.Connections.Remove(c); continue; }
                if (c.FromId == o.Id)
                {
                    var nz = o.Nozzles.FirstOrDefault(n => n.Id == c.FromNozzleId);
                    var wp = nz != null ? nz.GetWorldPosition(o) : Tuple.Create(o.X, o.Y, o.Elevation);
                    c.FrozenFromX = wp.Item1; c.FrozenFromY = wp.Item2;
                }
                if (c.ToId == o.Id)
                {
                    var nz = o.Nozzles.FirstOrDefault(n => n.Id == c.ToNozzleId);
                    var wp = nz != null ? nz.GetWorldPosition(o) : Tuple.Create(o.X, o.Y, o.Elevation);
                    c.FrozenToX = wp.Item1; c.FrozenToY = wp.Item2;
                }
            }
            _canvas.Objects.Remove(o);
            _canvas.NotifySceneChanged();
            _canvas.Invalidate();
            SessionLog.UserAction($"Объект «{o.Name}» отвязан от трубопроводов (связи сохранены с замороженными концами).");
        }

    }
}
// ==============================================================================

// ==============================================================================

// ==============================================================================



