

﻿
// ============================================================================
// BUDcad 2.2 — ConnectionPropertiesForm.cs
// Окно свойств связи: диаметр, шероховатость, местные сопротивления, обратный клапан, отводы.
// ============================================================================
using System;
using System.Collections.Generic;
using System.Drawing;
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
        private readonly TabControl _tabs;
        private readonly FlowLayoutPanel _calcPanel;
        private readonly FlowLayoutPanel _mainPanel;
        private readonly Label _lblFittingsInfo;
        private readonly Label _lblCheckValveInfo;
        private readonly ToolTip _tooltip = new ToolTip();

        // v37 (ревью 4): изменения применяются ПРИ ЗАКРЫТИИ формы — раньше каждое нажатие
        // клавиши/крутка NumericUpдown меняли модель и звали NotifySceneChanged → InvalidateCalc,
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

            Text = "BUDcad 2.2 — Свойства связи: " + conn.Name;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(540, 780);
            Font = new Font("Segoe UI", 10f);
            BackColor = Color.FromArgb(30, 33, 40);
            ForeColor = Color.White;

            _tabs = new TabControl { Dock = DockStyle.Fill, Font = new Font("Segoe UI", 10f) };

            var tabMain = new TabPage("Свойства");
            tabMain.BackColor = Color.FromArgb(40, 44, 52);

            _mainPanel = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(15) };

            var lblName = new Label { Text = "Имя связи:", AutoSize = true, ForeColor = Color.LightGray };
            var txtName = new TextBox { Text = conn.Name, Width = 300, BackColor = Color.FromArgb(60, 65, 75), ForeColor = Color.White, BorderStyle = BorderStyle.FixedSingle };
            txtName.TextChanged += (s, e) => { _pendName = txtName.Text; }; // v37: применение при закрытии
            _mainPanel.Controls.Add(lblName); _mainPanel.Controls.Add(txtName);

            var lblDia = new Label { Text = "Диаметр, м:", AutoSize = true, ForeColor = Color.LightGray, Margin = new Padding(0, 10, 0, 0) };
            var numDia = new NumericUpDown { Minimum = 0.01m, Maximum = 5, DecimalPlaces = 3, Value = (decimal)conn.Diameter, Width = 100, BackColor = Color.FromArgb(60, 65, 75), ForeColor = Color.White, BorderStyle = BorderStyle.FixedSingle };
            numDia.ValueChanged += (s, e) => { _pendDia = (double)numDia.Value; }; // v37
            _mainPanel.Controls.Add(lblDia); _mainPanel.Controls.Add(numDia);

            var lblLen = new Label { Text = "Длина, м:", AutoSize = true, ForeColor = Color.LightGray, Margin = new Padding(0, 10, 0, 0) };
            var numLen = new NumericUpDown { Minimum = 0, Maximum = 1000, DecimalPlaces = 2, Value = (decimal)conn.Length, Width = 100, BackColor = Color.FromArgb(60, 65, 75), ForeColor = Color.White, BorderStyle = BorderStyle.FixedSingle };
            _tooltip.SetToolTip(numLen, "Длина трубы, м.\n0 = автоматически по геометрии схемы (сопротивление считается по фактической длине трассы, минимум 0.5 м).\nНулевая «физическая» длина не используется — вместо неё берётся геометрическая.");
            numLen.ValueChanged += (s, e) => { _pendLen = (double)numLen.Value; }; // v37
            _mainPanel.Controls.Add(lblLen); _mainPanel.Controls.Add(numLen);

            // ПАКЕТ 65, Блок 3.1: коэффициент теплопотерь ТРУБЫ (UA-модель связи)
            var lblHlc65 = new Label { Text = "Теплопотери, Вт/(м²·К):", AutoSize = true, ForeColor = Color.LightGray, Margin = new Padding(0, 10, 0, 0) };
            var numHlc65 = new NumericUpDown { Minimum = 0, Maximum = 100, DecimalPlaces = 2, Value = (decimal)conn.HeatLossCoeff, Width = 100, BackColor = Color.FromArgb(60, 65, 75), ForeColor = Color.White, BorderStyle = BorderStyle.FixedSingle };
            _tooltip.SetToolTip(numHlc65, "Коэффициент теплопотерь трубы (UA-модель).\n0 — остывание ВЫКЛЮЧЕНО (по умолчанию; существующие сцены не меняются).\nЗАКОН: T(L) = T_окр + (T_вх − T_окр)·exp(−HLC·π·d·L/(ṁ·cp)) — профиль остывания по длине трубы.");
            numHlc65.ValueChanged += (s, e) => { _pendHlc65 = (double)numHlc65.Value; };
            _mainPanel.Controls.Add(lblHlc65); _mainPanel.Controls.Add(numHlc65);

            // v47 (замечание «оформление» п.1): длина по трассе с опорным масштабом
            var chkTrace = new CheckBox { Text = "Длина по трассе (при растяжении — пропорционально)", AutoSize = true, Checked = conn.TrackByTrace, ForeColor = Color.White, Margin = new Padding(0, 4, 0, 0) };
            _tooltip.SetToolTip(chkTrace, "Включите, чтобы при растяжении/перемещении трассы заданная длина пересчитывалась пропорционально пиксельной длине трассы.\nОпора запоминается при включении; ручной ввод длины в поле «Длина, м» становится новой опорой.");
            chkTrace.CheckedChanged += (s, e) => { _pendTrace = chkTrace.Checked; };
            _mainPanel.Controls.Add(chkTrace);

            // === Дополнительное сопротивление ===
            var lblAddRes = new Label { Text = "Доп. местное сопр. (ζ):", AutoSize = true, ForeColor = Color.LightGray, Margin = new Padding(0, 10, 0, 0) };
            var numAddRes = new NumericUpDown { Minimum = 0, Maximum = 5000, DecimalPlaces = 1, Value = (decimal)conn.AdditionalResistance, Width = 100, BackColor = Color.FromArgb(60, 65, 75), ForeColor = Color.White, BorderStyle = BorderStyle.FixedSingle };
            _tooltip.SetToolTip(numAddRes, "Дополнительное сопротивление (ζ) для учета неучтенных деталей или шероховатости.\nВНИМАНИЕ: Значения выше 1000 могут полностью заблокировать поток (потеря давления станет бесконечной).");
            numAddRes.ValueChanged += (s, e) => { _pendAddRes = (double)numAddRes.Value; }; // v37
            _mainPanel.Controls.Add(lblAddRes); _mainPanel.Controls.Add(numAddRes);

            _lblFittingsInfo = new Label { Text = "", AutoSize = true, ForeColor = Color.LightGray, Margin = new Padding(0, 15, 0, 5) };
            UpdateFittingsInfo();

            var btnArm = new Button
            {
                Text = "Настроить арматуру…",
                Width = 240,
                Height = 32,
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(0, 150, 136),
                ForeColor = Color.White,
                Cursor = Cursors.Hand
            };
            btnArm.FlatAppearance.BorderSize = 0;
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
                }
            };
            _mainPanel.Controls.Add(_lblFittingsInfo);
            _mainPanel.Controls.Add(btnArm);

            var sepPanel = new Panel { Height = 20, Width = 300 };
            _mainPanel.Controls.Add(sepPanel);

            var lblCheckValveHeader = new Label
            {
                Text = "Обратный клапан",
                AutoSize = true,
                ForeColor = Color.FromArgb(230, 235, 240),
                Font = new Font("Segoe UI Semibold", 10.5f),
                Margin = new Padding(0, 10, 0, 5)
            };
            _mainPanel.Controls.Add(lblCheckValveHeader);

            var chkCheck = new CheckBox
            {
                Text = "Обратный клапан на трубе (вкл/выкл)",
                Checked = conn.IsCheckValve,
                ForeColor = Color.LightGray,
                AutoSize = true,
                Margin = new Padding(0, 2, 0, 6)
            };
            chkCheck.CheckedChanged += (s, e) =>
            {
                _pendCheck = chkCheck.Checked; // v38: применение при закрытии (как остальные поля)
                UpdateCheckValveInfo();
            };
            _mainPanel.Controls.Add(chkCheck);

            // ComboBox направления (ревью v16 У1.5): галочка «Реверс» не читалась оператором —
            // «надо выбрать направление пропускания среды». Формулировка явная.
            var cmbDir = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                ForeColor = Color.LightGray,
                FlatStyle = FlatStyle.Flat,
                Margin = new Padding(20, 2, 0, 6),
                Width = 320
            };
            cmbDir.Items.Add("Разрешён поток: А → Б (клапан открывается от А)");
            cmbDir.Items.Add("Разрешён поток: Б → А (клапан открывается от Б)");
            cmbDir.SelectedIndex = conn.CheckValveReversed ? 1 : 0;
            cmbDir.SelectedIndexChanged += (s, e) =>
            {
                _pendDir = cmbDir.SelectedIndex == 1; // v38: применение при закрытии
                UpdateCheckValveInfo();
            };
            _mainPanel.Controls.Add(cmbDir);

            // v45 (замечание технолога п.6): тип обратного клапана — ζ зависит от конструкции.
            var lblCvType = new Label { Text = "Тип обратного клапана:", AutoSize = true, ForeColor = Color.LightGray, Margin = new Padding(0, 5, 0, 0) };
            var cmbCvType = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, ForeColor = Color.LightGray, FlatStyle = FlatStyle.Flat, Margin = new Padding(20, 2, 0, 6), Width = 320 };
            foreach (var tCv in new[] { "Шаровый", "Поворотный", "Тарельчатый" }) cmbCvType.Items.Add(tCv);
            cmbCvType.SelectedItem = string.IsNullOrEmpty(conn.CheckValveType) ? "Шаровый" : conn.CheckValveType;
            if (cmbCvType.SelectedIndex < 0) cmbCvType.SelectedIndex = 0;
            cmbCvType.SelectedIndexChanged += (s, e) => { _pendCvType = (string)cmbCvType.SelectedItem; UpdateCheckValveInfo(); };
            _mainPanel.Controls.Add(lblCvType);
            _mainPanel.Controls.Add(cmbCvType);

            var lblLeak = new Label
            {
                Text = "Утечка обратно (0.001..0.5):",
                AutoSize = true,
                ForeColor = Color.LightGray,
                Margin = new Padding(0, 5, 0, 0)
            };
            var numLeak = new NumericUpDown
            {
                Minimum = 0.001m,
                Maximum = 0.5m,
                DecimalPlaces = 3,
                Increment = 0.001m,
                Value = (decimal)Math.Max(0.001, Math.Min(0.5, conn.CheckValveLeakageRatio)),
                Width = 100,
                BackColor = Color.FromArgb(60, 65, 75),
                ForeColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle
            };
            numLeak.ValueChanged += (s, e) =>
            {
                _pendLeak = (double)numLeak.Value; // v38: применение при закрытии
                UpdateCheckValveInfo();
            };
            _mainPanel.Controls.Add(lblLeak);
            _mainPanel.Controls.Add(numLeak);

            // v75 (КП2.1-С1): двухфазный поток НА РЕБРЕ — режим и константа C (приближение L-M)
            var lbl2pHeader = new Label
            {
                Text = "Двухфазный поток (приближение L-M)",
                AutoSize = true,
                ForeColor = Color.FromArgb(230, 235, 240),
                Font = new Font("Segoe UI Semibold", 10.5f),
                Margin = new Padding(0, 10, 0, 5)
            };
            _mainPanel.Controls.Add(lbl2pHeader);

            var lbl2pMode = new Label { Text = "Режим этой трубы:", AutoSize = true, ForeColor = Color.LightGray, Margin = new Padding(0, 5, 0, 0) };
            var cmb2pMode = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, ForeColor = Color.LightGray, FlatStyle = FlatStyle.Flat, Margin = new Padding(20, 2, 0, 6), Width = 320 };
            cmb2pMode.Items.Add("По настройке сцены");
            cmb2pMode.Items.Add("Выкл (однофазная)");
            cmb2pMode.Items.Add("Расслоенный");
            cmb2pMode.Items.Add("Пробковый");
            cmb2pMode.SelectedIndex = conn.TwoPhaseMode < 0 ? 0 : Math.Min(3, conn.TwoPhaseMode + 1);
            cmb2pMode.SelectedIndexChanged += (s, e) => { _pendTwoPhaseMode = cmb2pMode.SelectedIndex - 1; };
            _mainPanel.Controls.Add(lbl2pMode);
            _mainPanel.Controls.Add(cmb2pMode);

            var lbl2pC = new Label { Text = "C (0 = по режиму из настроек):", AutoSize = true, ForeColor = Color.LightGray, Margin = new Padding(0, 5, 0, 0) };
            var num2pC = new NumericUpDown
            {
                Minimum = 0m,
                Maximum = 1000m,
                DecimalPlaces = 2,
                Increment = 0.5m,
                Value = double.IsNaN(conn.TwoPhaseC) ? 0m : Math.Min(1000m, Math.Max(0m, (decimal)conn.TwoPhaseC)),
                ForeColor = Color.LightGray,
                Margin = new Padding(20, 2, 0, 6)
            };
            num2pC.ValueChanged += (s, e) => { _pendTwoPhaseC = (double)num2pC.Value; };
            _mainPanel.Controls.Add(lbl2pC);
            _mainPanel.Controls.Add(num2pC);

            var lbl2pHint = new Label
            {
                Text = "Приближение Lockhart-Martinelli (Chisholm-образец): множитель к трению трубы.\r\nТочные константы зависят от наклона/диаметра/σ — настройка на трубу даёт подгонку.",
                AutoSize = true,
                ForeColor = Color.FromArgb(150, 150, 150),
                Margin = new Padding(0, 2, 0, 6)
            };
            _mainPanel.Controls.Add(lbl2pHint);

            _lblCheckValveInfo = new Label
            {
                Text = "",
                AutoSize = true,
                ForeColor = Color.FromArgb(150, 200, 220),
                Font = new Font("Segoe UI", 8.5f, FontStyle.Italic),
                Margin = new Padding(0, 5, 0, 5),
                MaximumSize = new Size(460, 0)
            };
            _mainPanel.Controls.Add(_lblCheckValveInfo);
            UpdateCheckValveInfo();

            tabMain.Controls.Add(_mainPanel);
            _tabs.TabPages.Add(tabMain);

            var tabCalc = new TabPage("Расчёт");
            tabCalc.BackColor = Color.FromArgb(40, 44, 52);
            _calcPanel = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(15) };
            tabCalc.Controls.Add(_calcPanel);
            _tabs.TabPages.Add(tabCalc);

            Controls.Add(_tabs);
            // v45 (замечание «по оформлению» п.1): явное подтверждение правок — оператору не нужно
            // угадывать про Enter; кнопка коммитит активный контрол и закрывает окно (pending
            // применяется в OnFormClosed).
            // P2 UI-ревизии: кнопка — фабрика FormKit (акцент продукта)
            var btnApplyClose = FormKit.PrimaryButton("Принять и закрыть", 0, 0);
            btnApplyClose.Dock = DockStyle.Bottom;
            btnApplyClose.Height = 34;
            btnApplyClose.DialogResult = DialogResult.OK;
            btnApplyClose.FlatAppearance.BorderSize = 0;
            btnApplyClose.Click += (s, e) =>
            {
                CommitNumeric(ActiveControl);
                Close();
            };
            Controls.Add(btnApplyClose);
            btnApplyClose.BringToFront();
            BuildCalcTab();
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
                _lblCheckValveInfo.ForeColor = Color.FromArgb(150, 150, 150);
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
                ForeColor = color ?? Color.LightGray,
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



