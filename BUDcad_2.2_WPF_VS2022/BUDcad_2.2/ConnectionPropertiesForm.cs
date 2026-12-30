

// ============================================================================
// BUDcad 2.2 — ConnectionPropertiesForm.cs
// Окно свойств связи: диаметр, длина/трасса, теплопотери, обратный клапан,
// двухфазный поток, арматура.
// Доставка 27.12 (замечание владельца: «окно свойств — также у арматур и линий,
// эскизы доработать, панель — как DeepSeek»): КАРДИНАЛЬНЫЙ редизайн —
// слева 3D-эскиз ТРУБЫ «в поле» (тени/цилиндр/фланцы + арматура на ней),
// справа панель свойств ModernUi v2 (секции-минимумы, поля-«хром», ActionsBar).
// Логика pending-полей (применение при закрытии v37/v38/v45) — 1:1, не менялась.
// ============================================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace TechScheme
{
    public class ConnectionPropertiesForm : Form
    {
        /// <summary>v45: принудительный коммит набранного текста NumericUpDown в Value
        /// (ValidateEditText — protected, вызывается отражением). Исправляет «вбил и закрыл —
        /// не применилось» (замечание «по оформлению» п.1).</summary>
        private static void CommitNumeric(Control c)
        {
            if (c is NumericUpDown nud)
                try { typeof(NumericUpDown).GetMethod("ValidateEditText", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.Invoke(nud, null); }
                catch { /* страховка v55.18: вспомогательный UI-фикс: сбой не влияет на расчёт */ }
        }
        private readonly SceneConnection _conn;
        private readonly CanvasControl _canvas;
        // Доставка 26.12: TabControl → сегментный переключатель ModernUi; 27.12: панель
        // свойств — ModernUi v2 (строки «подпись → поле-хром», секции-минимумы, ActionsBar).
        private readonly FlowLayoutPanel _calcPanel;
        private readonly Panel _mainPanel;
        private readonly Panel _drawPanel;          // 27.12: 3D-эскиз трубы слева
        private Label _lblFittingsInfo;
        private Label _lblCheckValveInfo;
        private readonly Button _btnApplyClose;    // v45: принять и закрыть (ActionsBar)
        private Action<int> _segSelect;
        private readonly ToolTip _tooltip = new ToolTip();

        // v37 (ревью 4): изменения применяются ПРИ ЗАКРЫТИИ формы — раньше каждое нажатие
        // клавиши/крутка NumericUpDown меняли модель и звали NotifySceneChanged → InvalidateCalc,
        // то есть просто открытые свойства стирали расчёт (и по «Отмене» тоже).
        private string _pendName;
        private double _pendDia = double.NaN, _pendLen = double.NaN, _pendAddRes = double.NaN;
        private double _pendHlc65 = double.NaN; // ПАКЕТ 65 Блок 3.1: теплопотери трубы (0 = выкл)
        private bool? _pendCheck, _pendDir;  // v38 (ревью 3): поля обратного клапана — тоже буферизуются
        private double? _pendLeak;           // v38
        private string _pendCvType;          // v45: тип обратного клапана
        private int? _pendTwoPhaseMode = null;     // v75 (КП2.1-С1): режим с ребра
        private double? _pendTwoPhaseC = null;     // v75 (КП2.1-С1): C с ребра (0 = по режиму)

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            // v45 (замечание «по оформлению» п.1): NumericUpDown коммитит набранный текст в Value
            // на потере фокуса/Enter; при закрытии окна крестиком последняя правка могла не
            // попасть в Value и «не применялась». Принудительно коммитим активный контрол
            // ДО чтения pending — теперь «вбил и закрыл» работает всегда.
            CommitNumeric(ActiveControl);
            base.OnFormClosed(e);
            bool changed = false;
            if (_pendName != null && _pendName != _conn.Name) { _conn.Name = _pendName; changed = true; }
            if (!double.IsNaN(_pendDia) && _pendDia != _conn.Diameter) { _conn.Diameter = _pendDia; changed = true; }
            if (!double.IsNaN(_pendLen) && _pendLen != _conn.Length) { _conn.Length = _pendLen; changed = true; }
            if (!double.IsNaN(_pendHlc65) && _pendHlc65 != _conn.HeatLossCoeff) { _conn.HeatLossCoeff = _pendHlc65; changed = true; } // ПАКЕТ 65 Блок 3.1: теплопотери трубы
            if (!double.IsNaN(_pendAddRes) && _pendAddRes != _conn.AdditionalResistance) { _conn.AdditionalResistance = _pendAddRes; changed = true; }
            // v47: длина по трассе (опора запоминается на текущую трассу)
            if (_pendTrace.HasValue && _pendTrace.Value != _conn.TrackByTrace)
            {
                _conn.TrackByTrace = _pendTrace.Value;
                if (_conn.TrackByTrace)
                {
                    var fromObj47 = _canvas?.Objects?.FirstOrDefault(o => o != null && o.Id == _conn.FromId);
                    var toObj47 = _canvas?.Objects?.FirstOrDefault(o => o != null && o.Id == _conn.ToId);
                    if (fromObj47 != null && toObj47 != null)
                        _conn.TraceRefPixels = SceneConnection.TracePathPixels(fromObj47, toObj47, _conn);
                }
                changed = true;
            }
            // v47: ручной ввод длины при активном трекинге — перебитая цифра становится новой опорой
            if (_conn.TrackByTrace && !double.IsNaN(_pendLen) && _pendLen != _conn.Length)
            {
                _conn.Length = _pendLen;
                var fromObj47 = _canvas?.Objects?.FirstOrDefault(o => o != null && o.Id == _conn.FromId);
                var toObj47 = _canvas?.Objects?.FirstOrDefault(o => o != null && o.Id == _conn.ToId);
                if (fromObj47 != null && toObj47 != null)
                {
                    double px47 = SceneConnection.TracePathPixels(fromObj47, toObj47, _conn);
                    if (px47 > 1e-6) _conn.TraceRefPixels = px47;
                }
                changed = true;
            }
            if (_pendCheck.HasValue && _pendCheck.Value != _conn.IsCheckValve) { _conn.IsCheckValve = _pendCheck.Value; changed = true; } // v38
            if (_pendDir.HasValue && _pendDir.Value != _conn.CheckValveReversed) { _conn.CheckValveReversed = _pendDir.Value; changed = true; } // v38
            if (_pendLeak.HasValue && _pendLeak.Value != _conn.CheckValveLeakageRatio) { _conn.CheckValveLeakageRatio = _pendLeak.Value; changed = true; } // v38
            if (!string.IsNullOrEmpty(_pendCvType) && _pendCvType != _conn.CheckValveType) { _conn.CheckValveType = _pendCvType; changed = true; } // v45
            // v75 (КП2.1-С1): двухфазный поток на ребре
            if (_pendTwoPhaseMode.HasValue && _pendTwoPhaseMode.Value != _conn.TwoPhaseMode) { _conn.TwoPhaseMode = _pendTwoPhaseMode.Value; changed = true; }
            if (_pendTwoPhaseC.HasValue && _pendTwoPhaseC.Value != _conn.TwoPhaseC) { _conn.TwoPhaseC = _pendTwoPhaseC.Value <= 0 ? double.NaN : _pendTwoPhaseC.Value; changed = true; }
            if (changed) _canvas.NotifySceneChanged();
        }

        private bool? _pendTrace = null; // v47: длина по трассе
        public ConnectionPropertiesForm(SceneConnection conn, CanvasControl canvas)
        {
            _conn = conn;
            _canvas = canvas;

            // Доставка 27.12: КАРДИНАЛЬНЫЙ редизайн — как окно свойств объекта: шапка,
            // сегменты, СЛЕВА 3D-эскиз трубы «в поле» (с фланцами и арматурой), СПРАВА —
            // панель свойств ModernUi v2. Логика pending-полей (применение при закрытии) — 1:1.
            var pal = ThemeManager.GetPalette(ThemeManager.CurrentDark);
            Text = "BUDcad 2.2 — Свойства связи: " + conn.Name;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(900, 660);
            MinimumSize = new Size(760, 540);
            Font = new Font("Segoe UI", 10f);
            BackColor = pal.FormBg;
            ForeColor = pal.FormFg;
            this.DoubleBuffered = true;

            // --- эскиз слева: та же «сцена»-градиент + сетка-пол + контактная тень
            _drawPanel = new Panel { Dock = DockStyle.Fill, BackColor = pal.CanvasBgSolid };
            _drawPanel.Paint += OnDrawPanelPaint;
            typeof(Panel).InvokeMember("DoubleBuffered", System.Reflection.BindingFlags.SetProperty | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, null, _drawPanel, new object[] { true });

            // --- панель свойств справа (ModernUi v2): строки + секции + ActionsBar
            _mainPanel = new Panel { Dock = DockStyle.Fill, BackColor = pal.PanelBg, AutoScroll = true, Padding = new Padding(14, 12, 12, 12) };
            var propsHost = new Panel { Dock = DockStyle.Right, Width = 384, BackColor = pal.PanelBg };
            propsHost.Controls.Add(_mainPanel);

            // --- вкладка «Расчёт» (поток значений)
            _calcPanel = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(18, 14, 14, 14), BackColor = pal.FormBg };
            _calcPanel.Visible = false;
            var host = new Panel { Dock = DockStyle.Fill, BackColor = pal.FormBg };
            host.Controls.Add(_drawPanel);
            host.Controls.Add(propsHost);
            var calcHost = new Panel { Dock = DockStyle.Fill, BackColor = pal.FormBg, Visible = false };
            calcHost.Controls.Add(_calcPanel);
            // --- сегментный переключатель «Свойства | Расчёт»
            var seg = ModernUi.Segmented(new[] { "Свойства", "Расчёт" }, i =>
            {
                host.Visible = i == 0;
                calcHost.Visible = i == 1;
                if (i == 1) { _calcPanel.SuspendLayout(); BuildCalcTab(); _calcPanel.ResumeLayout(); }
            }, out _segSelect);

            // --- шапка: глиф связи + имя + тип (превью-рендера у связи нет — глиф-квадрат)
            var header = ModernUi.Header(this, null, conn.Name, "Связь · трубопровод",
                "Id " + conn.Id + "  •  " + MainForm.AppVersionStamp);

            // v45 (замечание «по оформлению» п.1): явное подтверждение правок — кнопка
            // коммитит активный контрол и закрывает окно (pending применяется в OnFormClosed).
            _btnApplyClose = ModernUi.Button("Принять и закрыть", 0, 0, 200, 36, null, primary: true);
            _btnApplyClose.DialogResult = DialogResult.OK;
            _btnApplyClose.Click += (s, e) =>
            {
                CommitNumeric(ActiveControl);
                Close();
            };
            propsHost.Controls.Add(ModernUi.ActionsBar(_btnApplyClose));

            Controls.Add(host);
            Controls.Add(calcHost);
            Controls.Add(seg);
            Controls.Add(header);

            BuildEditPanel();
            BuildCalcTab();
        }

        private void BuildEditPanel()
        {
            _mainPanel.SuspendLayout();
            for (int i = _mainPanel.Controls.Count - 1; i >= 0; i--) _mainPanel.Controls[i].Dispose();
            _mainPanel.Controls.Clear();
            int y = 6;

            void Section(string title)
            {
                int w = _mainPanel.ClientSize.Width - _mainPanel.Padding.Horizontal;
                _mainPanel.Controls.Add(ModernUi.SectionBar(title, w, true, null));
                y += 38;
            }

            // === СВЯЗЬ ===
            Section("Общие");
            _mainPanel.Controls.Add(ModernUi.PropLabel("Имя связи:", y));
            var txtName = new TextBox { Text = _conn.Name, Location = new Point(ModernUi.FieldX, y + 4), Width = ModernUi.FieldW, BackColor = ThemeManager.GetPalette(ThemeManager.CurrentDark).InputBg, ForeColor = ThemeManager.GetPalette(ThemeManager.CurrentDark).InputFg };
            txtName.TextChanged += (s, e) => { _pendName = txtName.Text; }; // v37: применение при закрытии
            _mainPanel.Controls.Add(txtName);
            y += ModernUi.RowStep;

            _mainPanel.Controls.Add(ModernUi.PropLabel("Диаметр, м:", y));
            var numDia = new NumericUpDown { Minimum = 0.01m, Maximum = 5, DecimalPlaces = 3, Value = (decimal)_conn.Diameter, Location = new Point(ModernUi.FieldX, y), Width = ModernUi.FieldW, BackColor = ThemeManager.GetPalette(ThemeManager.CurrentDark).InputBg, ForeColor = ThemeManager.GetPalette(ThemeManager.CurrentDark).InputFg };
            numDia.ValueChanged += (s, e) => { _pendDia = (double)numDia.Value; }; // v37
            _mainPanel.Controls.Add(numDia);
            y += ModernUi.RowStep;

            _mainPanel.Controls.Add(ModernUi.PropLabel("Длина, м:", y));
            var numLen = new NumericUpDown { Minimum = 0, Maximum = 1000, DecimalPlaces = 2, Value = (decimal)_conn.Length, Location = new Point(ModernUi.FieldX, y), Width = ModernUi.FieldW, BackColor = ThemeManager.GetPalette(ThemeManager.CurrentDark).InputBg, ForeColor = ThemeManager.GetPalette(ThemeManager.CurrentDark).InputFg };
            _tooltip.SetToolTip(numLen, "Длина трубы, м.\n0 = автоматически по геометрии схемы (сопротивление считается по фактической длине трассы, минимум 0.5 м).\nНулевая «физическая» длина не используется — вместо неё берётся геометрическая.");
            numLen.ValueChanged += (s, e) => { _pendLen = (double)numLen.Value; }; // v37
            _mainPanel.Controls.Add(numLen);
            y += ModernUi.RowStep;

            // ПАКЕТ 65, Блок 3.1: коэффициент теплопотерь ТРУБЫ (UA-модель связи)
            _mainPanel.Controls.Add(ModernUi.PropLabel("Теплопотери, Вт/(м²·К):", y));
            var numHlc65 = new NumericUpDown { Minimum = 0, Maximum = 100, DecimalPlaces = 2, Value = (decimal)_conn.HeatLossCoeff, Location = new Point(ModernUi.FieldX, y), Width = ModernUi.FieldW, BackColor = ThemeManager.GetPalette(ThemeManager.CurrentDark).InputBg, ForeColor = ThemeManager.GetPalette(ThemeManager.CurrentDark).InputFg };
            _tooltip.SetToolTip(numHlc65, "Коэффициент теплопотерь трубы (UA-модель).\n0 — остывание ВЫКЛЮЧЕНО (по умолчанию; существующие сцены не меняются).\nЗАКОН: T(L) = T_окр + (T_вх − T_окр)·exp(−HLC·π·d·L/(ṁ·cp)) — профиль остывания по длине трубы.");
            numHlc65.ValueChanged += (s, e) => { _pendHlc65 = (double)numHlc65.Value; };
            _mainPanel.Controls.Add(numHlc65);
            y += ModernUi.RowStep;

            // v47 (замечание «оформление» п.1): длина по трассе с опорным масштабом
            var chkTrace = new CheckBox { Text = "Длина по трассе (при растяжении — пропорционально)", Checked = _conn.TrackByTrace, AutoSize = false, Width = 356, Height = 34, ForeColor = ThemeManager.GetPalette(ThemeManager.CurrentDark).FormFg, Location = new Point(2, y) };
            _tooltip.SetToolTip(chkTrace, "Включите, чтобы при растяжении/перемещении трассы заданная длина пересчитывалась пропорционально пиксельной длине трассы.\nОпора запоминается при включении; ручной ввод длины в поле «Длина, м» становится новой опорой.");
            chkTrace.CheckedChanged += (s, e) => { _pendTrace = chkTrace.Checked; };
            _mainPanel.Controls.Add(chkTrace);
            y += 44;

            // === Доп. сопротивление ===
            _mainPanel.Controls.Add(ModernUi.PropLabel("Доп. местное сопр. (ζ):", y));
            var numAddRes = new NumericUpDown { Minimum = 0, Maximum = 5000, DecimalPlaces = 1, Value = (decimal)_conn.AdditionalResistance, Location = new Point(ModernUi.FieldX, y), Width = ModernUi.FieldW, BackColor = ThemeManager.GetPalette(ThemeManager.CurrentDark).InputBg, ForeColor = ThemeManager.GetPalette(ThemeManager.CurrentDark).InputFg };
            _tooltip.SetToolTip(numAddRes, "Дополнительное сопротивление (ζ) для учета неучтенных деталей или шероховатости.\nВНИМАНИЕ: Значения выше 1000 могут полностью заблокировать поток (потеря давления станет бесконечной).");
            numAddRes.ValueChanged += (s, e) => { _pendAddRes = (double)numAddRes.Value; }; // v37
            _mainPanel.Controls.Add(numAddRes);
            y += ModernUi.RowStep;

            // === АРМАТУРА ===
            Section("Арматура");
            _lblFittingsInfo = new Label { Text = "", AutoSize = false, Width = 356, Height = 20, ForeColor = ThemeManager.GetPalette(ThemeManager.CurrentDark).FormFg, Location = new Point(2, y) };
            UpdateFittingsInfo();
            _mainPanel.Controls.Add(_lblFittingsInfo);
            y += 26;

            var btnArm = ModernUi.Button("Настроить арматуру…", 0, y, 356, 36, null, primary: true);
            btnArm.Click += (s, e) =>
            {
                // v43 (аудит 2.10): под симуляцией структурная правка арматуры блокируется
                if (_canvas != null && _canvas.EditingLocked)
                {
                    Toast.Show(this, "Симуляция запущена — изменение арматуры (структуры) заблокировано. Остановите симуляцию.");
                    return;
                }
                using (var f = new ArmatureEditorForm(_conn))
                {
                    ThemeManager.ShowDialogFade(f, this);
                    _canvas.NotifySceneChanged();
                    UpdateFittingsInfo();
                    UpdateCheckValveInfo();
                    _drawPanel.Invalidate(); // на эскизе могла измениться арматура
                }
            };
            _mainPanel.Controls.Add(btnArm);
            y += 48;

            // === ОБРАТНЫЙ КЛАПАН ===
            Section("Обратный клапан");
            var chkCheck = new CheckBox
            {
                Text = "Обратный клапан на трубе (вкл/выкл)",
                Checked = _conn.IsCheckValve,
                AutoSize = false,
                Width = 356,
                Height = 34,
                ForeColor = ThemeManager.GetPalette(ThemeManager.CurrentDark).FormFg,
                Location = new Point(2, y)
            };
            chkCheck.CheckedChanged += (s, e) =>
            {
                _pendCheck = chkCheck.Checked; // v38: применение при закрытии (как остальные поля)
                UpdateCheckValveInfo();
                _drawPanel.Invalidate(); // эскиз: клапан появляется/исчезает на трубе
            };
            _mainPanel.Controls.Add(chkCheck);
            // ПАКЕТ 76-И: +4 px — центрированная подпись следующей строки поднимается на 5 px
            y += 44;

            // ComboBox направления (ревью v16 У1.5): явная формулировка направления.
            _mainPanel.Controls.Add(ModernUi.PropLabel("Направление:", y));
            var cmbDir = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = ThemeManager.GetPalette(ThemeManager.CurrentDark).InputBg,
                ForeColor = ThemeManager.GetPalette(ThemeManager.CurrentDark).InputFg,
                FlatStyle = FlatStyle.Flat,
                Location = new Point(ModernUi.FieldX, y),
                Width = ModernUi.FieldW
            };
            cmbDir.Items.Add("Поток: А → Б (от «А»)");
            cmbDir.Items.Add("Поток: Б → А (от «Б»)");
            cmbDir.SelectedIndex = _conn.CheckValveReversed ? 1 : 0;
            cmbDir.SelectedIndexChanged += (s, e) =>
            {
                _pendDir = cmbDir.SelectedIndex == 1; // v38: применение при закрытии
                UpdateCheckValveInfo();
            };
            _mainPanel.Controls.Add(cmbDir);
            y += ModernUi.RowStep;

            // v45 (замечание технолога п.6): тип обратного клапана — ζ зависит от конструкции.
            _mainPanel.Controls.Add(ModernUi.PropLabel("Тип клапана:", y));
            var cmbCvType = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, BackColor = ThemeManager.GetPalette(ThemeManager.CurrentDark).InputBg, ForeColor = ThemeManager.GetPalette(ThemeManager.CurrentDark).InputFg, FlatStyle = FlatStyle.Flat, Location = new Point(ModernUi.FieldX, y), Width = ModernUi.FieldW };
            foreach (var tCv in new[] { "Шаровый", "Поворотный", "Тарельчатый" }) cmbCvType.Items.Add(tCv);
            cmbCvType.SelectedItem = string.IsNullOrEmpty(_conn.CheckValveType) ? "Шаровый" : _conn.CheckValveType;
            if (cmbCvType.SelectedIndex < 0) cmbCvType.SelectedIndex = 0;
            cmbCvType.SelectedIndexChanged += (s, e) => { _pendCvType = (string)cmbCvType.SelectedItem; UpdateCheckValveInfo(); };
            _mainPanel.Controls.Add(cmbCvType);
            y += ModernUi.RowStep;

            _mainPanel.Controls.Add(ModernUi.PropLabel("Утечка обратно (0.001..0.5):", y));
            var numLeak = new NumericUpDown
            {
                Minimum = 0.001m,
                Maximum = 0.5m,
                DecimalPlaces = 3,
                Increment = 0.001m,
                Value = (decimal)Math.Max(0.001, Math.Min(0.5, _conn.CheckValveLeakageRatio)),
                Location = new Point(ModernUi.FieldX, y),
                Width = ModernUi.FieldW,
                BackColor = ThemeManager.GetPalette(ThemeManager.CurrentDark).InputBg,
                ForeColor = ThemeManager.GetPalette(ThemeManager.CurrentDark).InputFg
            };
            numLeak.ValueChanged += (s, e) =>
            {
                _pendLeak = (double)numLeak.Value; // v38: применение при закрытии
                UpdateCheckValveInfo();
            };
            _mainPanel.Controls.Add(numLeak);
            y += ModernUi.RowStep;

            _lblCheckValveInfo = new Label
            {
                Text = "",
                AutoSize = false,
                Width = 356,
                Height = 52,
                ForeColor = Color.FromArgb(150, 200, 220),
                Font = new Font("Segoe UI", 8.5f, FontStyle.Italic),
                Location = new Point(2, y)
            };
            _mainPanel.Controls.Add(_lblCheckValveInfo);
            UpdateCheckValveInfo();
            y += 56;

            // === ДВУХФАЗНЫЙ ПОТОК (v75 КП2.1-С1) ===
            Section("Двухфазный поток (L-M)");
            _mainPanel.Controls.Add(ModernUi.PropLabel("Режим этой трубы:", y));
            var cmb2pMode = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, BackColor = ThemeManager.GetPalette(ThemeManager.CurrentDark).InputBg, ForeColor = ThemeManager.GetPalette(ThemeManager.CurrentDark).InputFg, FlatStyle = FlatStyle.Flat, Location = new Point(ModernUi.FieldX, y), Width = ModernUi.FieldW };
            cmb2pMode.Items.Add("По настройке сцены");
            cmb2pMode.Items.Add("Выкл (однофазная)");
            cmb2pMode.Items.Add("Расслоенный");
            cmb2pMode.Items.Add("Пробковый");
            cmb2pMode.SelectedIndex = _conn.TwoPhaseMode < 0 ? 0 : Math.Min(3, _conn.TwoPhaseMode + 1);
            cmb2pMode.SelectedIndexChanged += (s, e) => { _pendTwoPhaseMode = cmb2pMode.SelectedIndex - 1; };
            _mainPanel.Controls.Add(cmb2pMode);
            y += ModernUi.RowStep;

            _mainPanel.Controls.Add(ModernUi.PropLabel("C (0 = по режиму из настроек):", y));
            var num2pC = new NumericUpDown
            {
                Minimum = 0m,
                Maximum = 1000m,
                DecimalPlaces = 2,
                Increment = 0.5m,
                Value = double.IsNaN(_conn.TwoPhaseC) ? 0m : Math.Min(1000m, Math.Max(0m, (decimal)_conn.TwoPhaseC)),
                BackColor = ThemeManager.GetPalette(ThemeManager.CurrentDark).InputBg,
                ForeColor = ThemeManager.GetPalette(ThemeManager.CurrentDark).InputFg,
                Location = new Point(ModernUi.FieldX, y),
                Width = ModernUi.FieldW
            };
            num2pC.ValueChanged += (s, e) => { _pendTwoPhaseC = (double)num2pC.Value; };
            _mainPanel.Controls.Add(num2pC);
            y += ModernUi.RowStep;

            var lbl2pHint = new Label
            {
                Text = "Приближение Lockhart-Martinelli (Chisholm-образец): множитель к трению трубы.\r\nТочные константы зависят от наклона/диаметра/σ — настройка на трубу даёт подгонку.",
                AutoSize = false,
                Width = 356,
                Height = 40,
                ForeColor = Color.FromArgb(150, 150, 160),
                Location = new Point(2, y)
            };
            _mainPanel.Controls.Add(lbl2pHint);

            // ПАКЕТ 76-И: центровка подписей по фактическому центру полей (см. SyncRowLabels).
            SyncRowLabels();

            // Доставка 27.12: финальный проход — хром полей
            ModernUi.Chrome(_mainPanel);
            _mainPanel.ResumeLayout();
        }

        /// <summary>ПАКЕТ 76-И: центровка подписей (LabelTag) по фактическому центру своих полей.
        /// Хендлы полей создаются до замера (иначе Height дефолтный, а не фактический), поэтому
        /// метод вызывается и после постройки панели, и в OnShown — когда хендлы уже есть.
        /// Ход прокрутки (AutoScrollMinSize) ставится по фактическому низу содержимого.</summary>
        private void SyncRowLabels()
        {
            var fields = new List<Control>();
            var labels = new List<Label>();
            foreach (Control c in _mainPanel.Controls)
            {
                if (c is TextBox || c is NumericUpDown || c is ComboBox) fields.Add(c);
                else if (c is Label l && (l.Tag as string) == ModernUi.LabelTag) labels.Add(l);
            }
            var used = new HashSet<Label>();
            foreach (var f in fields)
            {
                // реализация хендла до замера: без неё Height — дефолтный, а не фактический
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
                // центрированная подпись не должна залезать в контрол предыдущей строки
                int prevBottom = int.MinValue;
                foreach (Control c in _mainPanel.Controls)
                {
                    if (c == f || c == best) continue;
                    if (c.Bottom <= f.Top && c.Bottom > prevBottom) prevBottom = c.Bottom;
                }
                if (prevBottom != int.MinValue && top < prevBottom + 2) top = prevBottom + 2;
                best.Top = top;
                used.Add(best);
            }
            // AutoScroll-панель держит координаты детей в клиентских единицах (с учётом прокрутки).
            int scrollY = _mainPanel.AutoScrollPosition.Y;
            int maxBottom = 0;
            foreach (Control c in _mainPanel.Controls)
            {
                int bottom = c.Bottom - scrollY;
                if (bottom > maxBottom) maxBottom = bottom;
            }
            _mainPanel.AutoScrollMinSize = new Size(0, maxBottom + 5);
        }

        /// <summary>ПАКЕТ 76-И: после создания хендлов высоты полей окончательные — центруем повторно.</summary>
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            SyncRowLabels();
        }

        private void OnDrawPanelPaint(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var pal = ThemeManager.GetPalette(ThemeManager.CurrentDark);
            int W = Math.Max(1, _drawPanel.ClientSize.Width);
            int H = Math.Max(1, _drawPanel.ClientSize.Height);

            // «Сцена»-градиент + сетка-пол (тот же приём, что у эскиза объекта)
            using (var lg = new LinearGradientBrush(new Rectangle(0, 0, W, H), pal.CanvasBgTop, pal.CanvasBgBottom, LinearGradientMode.Vertical))
                g.FillRectangle(lg, 0, 0, W, H);
            using (var penG = new Pen(pal.IsDark ? Color.FromArgb(26, 255, 255, 255) : Color.FromArgb(26, 60, 70, 90), 1f))
            {
                float step = 44f;
                for (float x = 0; x < W; x += step) g.DrawLine(penG, x, 0, x, H);
                for (float yy = 0; yy < H; yy += step) g.DrawLine(penG, 0, yy, W, yy);
            }

            // === 3D-эскиз ТРУБЫ «в поле» (доставка 27.12): цилиндр с бликом/тенями,
            // фланцы-торцы, арматура-клапаны на теле, контактная тень под трубой.
            float pipeLen = Math.Min(W * 0.62f, 520f);
            float pipeR = Math.Max(20f, Math.Min(46f, H * 0.10f));
            float cx = W / 2f, cy = H * 0.44f;
            float x1 = cx - pipeLen / 2, x2 = cx + pipeLen / 2;

            // контактная тень на «полу»
            using (var path = new GraphicsPath())
            {
                float shR = pipeLen / 2 + pipeR;
                path.AddEllipse(cx - shR, cy + pipeR * 0.9f - pipeR * 0.30f, shR * 2, pipeR * 0.72f);
                int aSh = pal.IsDark ? 110 : 70;
                using (var pgb = new PathGradientBrush(path))
                {
                    pgb.CenterColor = Color.FromArgb(aSh, pal.ShadowColor);
                    pgb.SurroundColors = new[] { Color.FromArgb(0, pal.ShadowColor) };
                    g.FillPath(pgb, path);
                }
            }

            // корпус трубы: «цилиндрический» градиент (блик сверху, затемнение снизу)
            var bodyRect = new RectangleF(x1, cy - pipeR, pipeLen, pipeR * 2);
            Color pipeTop = pal.IsDark ? Color.FromArgb(216, 226, 238) : Color.FromArgb(236, 244, 252);
            Color pipeMid = pal.IsDark ? Color.FromArgb(150, 168, 190) : Color.FromArgb(196, 212, 232);
            Color pipeBot = pal.IsDark ? Color.FromArgb(92, 108, 130) : Color.FromArgb(150, 168, 192);
            using (var lb = new LinearGradientBrush(new RectangleF(x1, cy - pipeR, pipeLen, pipeR * 2),
                pipeTop, pipeBot, LinearGradientMode.Vertical))
            {
                var blend = new ColorBlend(4);
                blend.Colors = new[] { pipeTop, pipeMid, pipeBot, pipeBot };
                blend.Positions = new[] { 0f, 0.35f, 0.85f, 1f };
                lb.InterpolationColors = blend;
                using (var penEdge = new Pen(pal.IsDark ? Color.FromArgb(70, 84, 104) : Color.FromArgb(70, 92, 120), 1.6f))
                {
                    g.FillRectangle(lb, bodyRect.X, bodyRect.Y, bodyRect.Width, bodyRect.Height);
                    g.DrawRectangle(penEdge, bodyRect.X, bodyRect.Y, bodyRect.Width, bodyRect.Height);
                }
            }

            // фланцы-торцы: эллипсы + короткие «юбки» за краями
            foreach (var fx in new[] { x1, x2 })
            {
                bool left = fx == x1;
                float skirtW = pipeR * 0.38f;
                var skirt = new RectangleF(left ? fx - skirtW : fx, cy - pipeR * 1.18f, skirtW, pipeR * 2.36f);
                using (var sb = new LinearGradientBrush(skirt, pipeMid, pipeBot, LinearGradientMode.Vertical))
                    g.FillRectangle(sb, skirt.X, skirt.Y, skirt.Width, skirt.Height);
                g.FillEllipse(Brushes.Silver, fx - pipeR * 0.28f, cy - pipeR * 1.18f, pipeR * 0.56f, pipeR * 2.36f);
                using (var penF = new Pen(pal.IsDark ? Color.FromArgb(70, 84, 104) : Color.FromArgb(70, 92, 120), 1.4f))
                    g.DrawEllipse(penF, fx - pipeR * 0.28f, cy - pipeR * 1.18f, pipeR * 0.56f, pipeR * 2.36f);
            }

            // арматура на теле: клапаны-«бабочки» по ветвям (занятое место — с телом крана)
            var fittingsOnPipe = new List<ArmatureFitting>();
            foreach (var br in _conn.Branches ?? new List<ArmatureBranch>())
                foreach (var f in br?.Fittings ?? new List<ArmatureFitting>())
                    if (f != null) fittingsOnPipe.Add(f);
            int n = fittingsOnPipe.Count;
            if (n > 0)
            {
                for (int k = 0; k < Math.Min(n, 6); k++)
                {
                    var fit = fittingsOnPipe[k];
                    float t = (k + 1) / (float)(Math.Min(n, 6) + 1);
                    float fx = x1 + pipeLen * t;
                    DrawFittingOnPipe(g, fx, cy - pipeR, fit.Name, fit.Open, pal);
                }
                if (n > 6)
                {
                    using (var f = new Font("Segoe UI", 8.25f))
                    using (var br2 = new SolidBrush(pal.FormFg))
                        g.DrawString($"… ещё {n - 6} арматур — «Настроить арматуру…»", f, br2, cx - 90, cy + pipeR + 14);
                }
            }

            // обратный клапан: жёлтая шайба на трубе (как семантика на канве)
            if (_pendCheck ?? _conn.IsCheckValve)
            {
                float cvx = x1 + pipeLen * 0.80f;
                using (var br = new SolidBrush(Color.FromArgb(255, 205, 80)))
                    g.FillEllipse(br, cvx - pipeR * 0.34f, cy - pipeR * 0.9f, pipeR * 0.68f, pipeR * 1.8f);
                using (var pen = new Pen(Color.FromArgb(120, 90, 20), 1.4f))
                    g.DrawEllipse(pen, cvx - pipeR * 0.34f, cy - pipeR * 0.9f, pipeR * 0.68f, pipeR * 1.8f);
            }

            // терминалы «А»/«Б» — мягкие кольца-пьедесталы с подписями
            DrawTerminal(g, x1 - pipeR * 0.9f, cy, "А (начало)", Color.FromArgb(200, 60, 50), pal);
            DrawTerminal(g, x2 + pipeR * 0.9f, cy, "Б (конец)", Color.FromArgb(40, 150, 90), pal);

            // сводка-«чип» под трубой: диаметр/длина
            using (var f = new Font("Segoe UI Semibold", 9f))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center })
            {
                string info = $"⌀ {_conn.Diameter:0.###} м   ·   L = {_conn.Length:0.##} м{(_conn.TrackByTrace ? " (по трассе)" : "")}";
                var sz = g.MeasureString(info, f);
                var rect = new RectangleF(cx - sz.Width / 2 - 8, cy + pipeR + 26, sz.Width + 16, sz.Height + 6);
                using (var path = ModernUi.RoundedRect(Rectangle.Round(rect), 6))
                {
                    using (var bg = new SolidBrush(pal.LabelPlate)) g.FillPath(bg, path);
                    using (var pen = new Pen(pal.InputBorder)) g.DrawPath(pen, path);
                }
                using (var fg = new SolidBrush(pal.LabelFg))
                    g.DrawString(info, f, fg, rect, sf);
            }
        }

        private void DrawTerminal(Graphics g, float x, float y, string text, Color color, ThemePalette pal)
        {
            using (var f = new Font("Segoe UI", 8.5f, FontStyle.Bold))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center })
            {
                using (var br = new SolidBrush(pal.IsDark ? Color.FromArgb(50, 58, 72) : Color.White))
                    g.FillEllipse(br, x - 13, y - 13, 26, 26);
                using (var pen = new Pen(color, 2.2f))
                    g.DrawEllipse(pen, x - 13, y - 13, 26, 26);
                using (var br = new SolidBrush(color))
                    g.DrawString(text, f, br, x, y - 34, sf);
            }
        }

        /// <summary>Кран-«бабочка» на трубе: корпус над телом трубы + шток, подпись
        /// имя/открытие (цвет — по физике открытия, как на канве).</summary>
        private void DrawFittingOnPipe(Graphics g, float x, float pipeTop, string name, double open, ThemePalette pal)
        {
            bool closed = open <= 0.01;
            Color typeCol = closed ? Color.FromArgb(150, 150, 155) : Color.FromArgb(0, 170, 150);
            float bw = 26f, bh = 15f;
            // шток
            using (var pen = new Pen(pal.IsDark ? Color.FromArgb(70, 84, 104) : Color.FromArgb(70, 92, 120), 1.4f))
                g.DrawLine(pen, x, pipeTop, x, pipeTop - 14);
            // корпус-«бабочка»
            var body = new RectangleF(x - bw / 2, pipeTop - 14 - bh, bw, bh);
            using (var br = new SolidBrush(Color.FromArgb(230, typeCol)))
                g.FillRectangle(br, body);
            using (var pen = new Pen(pal.IsDark ? Color.FromArgb(70, 84, 104) : Color.FromArgb(70, 92, 120), 1.3f))
                g.DrawRectangle(pen, body.X, body.Y, body.Width, body.Height);
            using (var f = new Font("Segoe UI", 7.5f))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center })
            using (var br = new SolidBrush(pal.FormFg))
                g.DrawString($"{name} · {open * 100:0}%", f, br, x, body.Y - 13, sf);
        }

        private void UpdateFittingsInfo()
        {
            if (_conn.HasFittings)
                _lblFittingsInfo.Text = $"Арматура: {_conn.FittingsCount} шт.";
            else
                _lblFittingsInfo.Text = "Арматура не задана.";
        }

        private void UpdateCheckValveInfo()
        {
            bool chkNow = _pendCheck ?? _conn.IsCheckValve; // v39 (ревью 4): модель обновится при закрытии — показываем pending
            if (!chkNow)
            {
                _lblCheckValveInfo.Text = "Клапан отсутствует — труба работает в обе стороны.";
                _lblCheckValveInfo.ForeColor = Color.FromArgb(150, 150, 160);
                return;
            }
            string dir = (_pendDir ?? _conn.CheckValveReversed) ? "от «Б» к «А»" : "от «А» к «Б»"; // v39
            double l = Math.Max(0.001, Math.Min(0.5, _pendLeak ?? _conn.CheckValveLeakageRatio)); // v39
            double ratio = l * l;
            _lblCheckValveInfo.Text =
                $"Клапан установлен, разрешённое направление: {dir}.\r\n" +
                $"Обратный поток ≈ {l:P1} от прямого при том же перепаде.\r\n" +
                $"Сопротивление в обратном направлении × {(1.0 / ratio):0} к прямому.";
            _lblCheckValveInfo.ForeColor = Color.FromArgb(150, 200, 220);
        }

        private void BuildCalcTab()
        {
            // v45 (замечание «по оформлению» п.2/3): расчётная длина по трассе (элевации) —
            // оператору видно, что реально учитывается в сопротивлении (L = max(заданная, по трассе)).
            // v49 (разбор п.5): строки собирались до Clear() и терялись — теперь добавляются ПОСЛЕ.
            string traceInfo49 = null, zetaInfo49 = null;
            try
            {
                var fObj = _canvas.Objects.FirstOrDefault(o => o.Id == _conn.FromId);
                var tObj = _canvas.Objects.FirstOrDefault(o => o.Id == _conn.ToId);
                if (fObj != null && tObj != null)
                {
                    var fnz = fObj.Nozzles.FirstOrDefault(n => n.Id == _conn.FromNozzleId) ?? fObj.FindNozzleByName(_conn.FromPort);
                    var tnz = tObj.Nozzles.FirstOrDefault(n => n.Id == _conn.ToNozzleId) ?? tObj.FindNozzleByName(_conn.ToPort);
                    if (fnz != null && tnz != null)
                    {
                        var fp = fnz.GetWorldPosition(fObj);
                        var tp = tnz.GetWorldPosition(tObj);
                        double lTrace = HydraulicEngine.PipePolylineLength(fp.Item1, fp.Item2, fp.Item3, _conn, tp.Item1, tp.Item2, tp.Item3);
                        double zTr = HydraulicEngine.BendZetaTotal(fp, tp, _conn);
                        traceInfo49 = $"Визуальная длина (заданная): {_conn.Length:0.##} м; Расчётная (по трассе): {lTrace:0.##} м; в расчёте L = max(заданная, по трассе)"; // v55.2 (Дима З1, п.75)
                        zetaInfo49 = $"ζ отводов по углам: {zTr:0.###}" + (_conn.IsCheckValve ? $"; ζ ОК ({(string.IsNullOrEmpty(_conn.CheckValveType) ? "Шаровый" : _conn.CheckValveType)}): {HydraulicEngine.CheckValveZeta(_conn.CheckValveType):0.##}" : "");
                    }
                }
            }
            catch { /* страховка v55.18: вспомогательный UI-фикс: сбой не влияет на расчёт */ }
            _calcPanel.Controls.Clear();
            // v49 (разбор п.5): строки трассы/ζ добавляются ПОСЛЕ Clear — оператор их видит
            if (traceInfo49 != null) _calcPanel.Controls.Add(MakeLabel(traceInfo49));
            if (zetaInfo49 != null) _calcPanel.Controls.Add(MakeLabel(zetaInfo49));
            var res = _canvas.HydraulicResult;
            if (res == null) { _calcPanel.Controls.Add(MakeLabel("Выполните гидравлический расчёт.", Color.Orange)); return; }

            var edge = res.FindEdge(_conn.Id);
            if (edge == null) { _calcPanel.Controls.Add(MakeLabel("Нет данных для этой связи.", Color.Gray)); return; }

            _calcPanel.Controls.Add(MakeLabel("Гидравлика", Color.White, true));
            _calcPanel.Controls.Add(MakeLabel($"Q = {Math.Abs(edge.Q * 3600.0):0.###} м³/ч"));
            _calcPanel.Controls.Add(MakeLabel($"ΔP = {edge.Dp:0.###} бар"));
            _calcPanel.Controls.Add(MakeLabel($"Режим = {edge.Mode}"));
            _calcPanel.Controls.Add(MakeLabel($"Отводов: {_conn.BendPoints?.Count ?? 0}"));

            if (_conn.IsCheckValve)
            {
                _calcPanel.Controls.Add(MakeLabel("Обратный клапан", Color.White, true, 12f));
                bool open = _conn.CheckValveReversed ? edge.Q <= 0 : edge.Q >= 0;
                string state = (_conn.CheckValveReversed ? "B→A" : "A→B") + ": " + (open ? "открыт" : "закрыт (утечка)");
                _calcPanel.Controls.Add(MakeLabel($"Состояние: {state}"));
                _calcPanel.Controls.Add(MakeLabel($"Leakage = {_conn.CheckValveLeakageRatio:P2}"));
            }

            if (!double.IsNaN(edge.TIn))
            {
                _calcPanel.Controls.Add(MakeLabel("Термодинамика", Color.White, true, 12f));
                _calcPanel.Controls.Add(MakeLabel($"T входа = {edge.TIn:0.#} °C"));
                _calcPanel.Controls.Add(MakeLabel($"T выхода = {edge.TOut:0.#} °C"));

                if (edge.MoleFractions != null)
                {
                    var flash = FlashEngine.FlashFor(edge.MoleFractions, (edge.NodeAKey != null ? res.FindNode(edge.NodeAKey)?.Pressure ?? 1 : 1), edge.TIn);
                    _calcPanel.Controls.Add(MakeLabel($"Доля отгона (β) = {flash.Beta:0.####}"));
                    _calcPanel.Controls.Add(MakeLabel($"Ср. мол. масса пара = {flash.Mvap:0.#} г/моль"));
                    _calcPanel.Controls.Add(MakeLabel($"Ср. мол. масса жидкости = {flash.Mliq:0.#} г/моль"));

                    // Плотность смеси (гомогенная модель)
                    double rho = HydraulicEngine.CalculateDensity(edge.MoleFractions, edge.TIn, 1.0);
                    _calcPanel.Controls.Add(MakeLabel($"Плотность смеси = {rho:0.#} кг/м³"));

                    bool isGas = flash.Beta > 0.5;
                    double visc = HydraulicEngine.CalculateViscosity(edge.MoleFractions, edge.TIn, 1.0);
                    _calcPanel.Controls.Add(MakeLabel($"Вязкость смеси = {visc:E2} Па·с"));

                    // v55.1 (Дима З9 / реестр п.79): полный состав во вкладке «Расчёт»
                    string compText = null;
                    try
                    {
                        var comps = ComponentLibrary.Items;
                        if (comps != null && comps.Count > 0)
                        {
                            var parts = new List<string>();
                            for (int i = 0; i < edge.MoleFractions.Length && i < comps.Count; i++)
                                if (edge.MoleFractions[i] > 0.001)
                                    parts.Add($"{comps[i].Name} {(edge.MoleFractions[i] * 100):0.##}%");
                            if (parts.Count > 0) compText = string.Join(", ", parts);
                        }
                    }
                    catch { /* страховка v55.18: вспомогательный UI-фикс: сбой не влияет на расчёт */ }
                    _calcPanel.Controls.Add(MakeLabel(compText == null
                        ? "Полный состав: симуляция не запущена"
                        : "Полный состав (мол. %): " + compText, null, true));
                }
            }
        }

        private Label MakeLabel(string text, Color? color = null, bool bold = false, float size = 10f)
        {
            return new Label
            {
                Text = text,
                AutoSize = true,
                ForeColor = color ?? ThemeManager.GetPalette(ThemeManager.CurrentDark).FormFg,
                Font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular),
                Margin = new Padding(0, 5, 0, 5)
            };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _tooltip?.Dispose();
            base.Dispose(disposing);
        }
    }
}
