

// Окно настроек отображения: чекбоксы подписей, цвет поля.
// ============================================================================
using System;
using System.Drawing;
using System.Windows.Forms;

namespace TechScheme
{
    public class DisplaySettingsForm : Form
    {
        public DisplaySettings Settings { get; private set; }

        public DisplaySettingsForm(DisplaySettings current)
        {
            Settings = new DisplaySettings
            {
                PipeName = current.PipeName,
                PipePressure = current.PipePressure,
                PipePressureDrop = current.PipePressureDrop,
                PipeTemperature = current.PipeTemperature,
                PipeFlow = current.PipeFlow,
                PipeResistance = current.PipeResistance,
                PipeDiameter = current.PipeDiameter,
                PipeLength = current.PipeLength,
                PipeElevation = current.PipeElevation,
                PipeComposition = current.PipeComposition,
                AppName = current.AppName,
                AppPressure = current.AppPressure,
                AppTemperature = current.AppTemperature,
                AppVolume = current.AppVolume,
                AppLevel = current.AppLevel,
                SensorName = current.SensorName,
                SensorValue = current.SensorValue,
                PumpFlow = current.PumpFlow,
                PumpHead = current.PumpHead,
                PumpPower = current.PumpPower,
                // v26: новые поля (Арматуры / Канва)
                FittingCount = current.FittingCount,
                FittingOpen = current.FittingOpen,
                FittingOpenGauge = current.FittingOpenGauge,
                BranchCount = current.BranchCount,
                ShowGrid = current.ShowGrid,
                ShowAxes = current.ShowAxes,
                ShowShadows = current.ShowShadows,
                ThemeDark = current.ThemeDark,
                FlowAnimation = current.FlowAnimation,
                HeatMap = current.HeatMap,
                CalloutDetail = current.CalloutDetail, // v2.3-w16 (п.131): режим выносок
                FlowAnimReverse = current.FlowAnimReverse, // v58.9.80 (П3): без этой строки флаг сбрасывался бы в false при каждом ОК
                FlowUnit = current.FlowUnit,
                PressureUnit = current.PressureUnit,
                TemperatureUnit = current.TemperatureUnit,
                LevelUnit = current.LevelUnit,
                VolumeUnit = current.VolumeUnit,
                GlowSelection = current.GlowSelection,
                MiniMap = current.MiniMap
            };

            Text = "Настройки отображения данных";
            Size = new Size(420, 580);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false;
            Font = new Font("Segoe UI", 9.75f);
            BackColor = Color.FromArgb(245, 248, 252);

            var tabs = new TabControl { Dock = DockStyle.Fill, Padding = new Point(12, 6) };

            tabs.TabPages.Add(CreateTab("Трубы",
                ("Имя", nameof(Settings.PipeName)),
                ("Давление (P)", nameof(Settings.PipePressure)),
                ("Перепад (ΔP)", nameof(Settings.PipePressureDrop)),
                ("Температура", nameof(Settings.PipeTemperature)),
                ("Расход", nameof(Settings.PipeFlow)),
                ("Сопротивление", nameof(Settings.PipeResistance)),
                ("Диаметр", nameof(Settings.PipeDiameter)),
                ("Длина", nameof(Settings.PipeLength)),
                ("Макс/Мин высота", nameof(Settings.PipeElevation)),
                ("Состав потока", nameof(Settings.PipeComposition))));

            tabs.TabPages.Add(CreateTab("Аппараты",
                ("Имя", nameof(Settings.AppName)),
                ("Давление", nameof(Settings.AppPressure)),
                ("Температура", nameof(Settings.AppTemperature)),
                ("Объем", nameof(Settings.AppVolume)),
                ("Уровень", nameof(Settings.AppLevel))));

            tabs.TabPages.Add(CreateTab("Датчики",
                ("Имя", nameof(Settings.SensorName)),
                ("Значение", nameof(Settings.SensorValue))));

            tabs.TabPages.Add(CreateTab("Насосы",
                ("Расход", nameof(Settings.PumpFlow)),
                ("Напор", nameof(Settings.PumpHead)),
                ("Мощность", nameof(Settings.PumpPower))));
            // v26: вкладка «Арматуры» — опциональная сводка возле значков арматуры (по умолчанию только цвет)
            tabs.TabPages.Add(CreateTab("Арматуры",
                ("Число арматур на связи", nameof(Settings.FittingCount)),
                ("Общая степень открытия, %", nameof(Settings.FittingOpen)),
                ("Число ветвей", nameof(Settings.BranchCount)),
                ("Шкала открытия под значком", nameof(Settings.FittingOpenGauge))));
            // v26: вкладка «Канва» — настройка отображения канвы
            tabs.TabPages.Add(CreateTab("Канва",
                ("Сетка", nameof(Settings.ShowGrid)),
                ("Осевые линии", nameof(Settings.ShowAxes)),
                ("Тени объектов", nameof(Settings.ShowShadows)),
                ("Тёмная тема", nameof(Settings.ThemeDark)),
                ("Анимация потока", nameof(Settings.FlowAnimation)),
                ("Теплокарта температур", nameof(Settings.HeatMap)),
                ("Glow-выделение", nameof(Settings.GlowSelection)),
                ("Мини-карта", nameof(Settings.MiniMap))));

            // v2.3-w16 (п.131): вкладка «Выноски» — режим детализации (нет/минимум/полные)
            var wTab = new TabPage("Выноски") { BackColor = Color.White };
            var wFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, Padding = new Padding(20), AutoScroll = true };
            foreach (var it in new (string Label, int Val)[] {
                ("Полные выноски (как раньше)", 2),
                ("Минимум: имя + расход/уровень", 1),
                ("Только имена", 0) })
            {
                var rb = new RadioButton { Text = it.Label, AutoSize = true, Margin = new Padding(0, 5, 0, 5), Checked = Settings.CalloutDetail == it.Val, Font = new Font("Segoe UI", 9.75f) };
                rb.CheckedChanged += (s, e) => { if (rb.Checked) Settings.CalloutDetail = it.Val; };
                wFlow.Controls.Add(rb);
            }
            wTab.Controls.Add(wFlow);
            tabs.TabPages.Add(wTab);
            // v58.9.77 (решение владельца Г3): выбор единиц отображения по величинам.
            // Применение мгновенное — как у CheckBox/RadioButton в этом окне.
            var uTab = new TabPage("Единицы") { BackColor = Color.White };
            var uFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, Padding = new Padding(20), AutoScroll = true };
            Action<string, string[], Func<string>, Action<string>> addUnitRow = (label, opts, get, set) =>
            {
                var row = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, AutoSize = true, Margin = new Padding(0, 4, 0, 4) };
                row.Controls.Add(new Label { Text = label, AutoSize = true, Margin = new Padding(0, 6, 8, 0) });
                var cb = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 120 };
                cb.Items.AddRange(opts);
                int idx = Array.IndexOf(opts, get());
                cb.SelectedIndex = idx >= 0 ? idx : 0;
                cb.SelectedIndexChanged += (s, e) => { if (cb.SelectedIndex >= 0) set(opts[cb.SelectedIndex]); };
                row.Controls.Add(cb);
                uFlow.Controls.Add(row);
            };
            addUnitRow("Расход", new[] { "м³/ч", "м³/с", "л/с", "нм³/ч" }, () => Settings.FlowUnit, v => Settings.FlowUnit = v);
            addUnitRow("Давление", new[] { "бар", "кПа", "МПа", "кгс/см²" }, () => Settings.PressureUnit, v => Settings.PressureUnit = v);
            addUnitRow("Температура", new[] { "°C", "K", "°F" }, () => Settings.TemperatureUnit, v => Settings.TemperatureUnit = v);
            addUnitRow("Уровень", new[] { "м", "см", "мм" }, () => Settings.LevelUnit, v => Settings.LevelUnit = v);
            addUnitRow("Объём", new[] { "м³", "л" }, () => Settings.VolumeUnit, v => Settings.VolumeUnit = v);
            // v58.9.80 (П3): бинарный выбор направления штриховки, сохраняется со схемой.
            var chkAnim = new CheckBox { Text = "Обратное направление бегущей штриховки", AutoSize = true, Margin = new Padding(0, 12, 0, 5) };
            chkAnim.DataBindings.Add("Checked", Settings, nameof(Settings.FlowAnimReverse), false, DataSourceUpdateMode.OnPropertyChanged);
            uFlow.Controls.Add(chkAnim);
            uTab.Text = "Отображение";
            uTab.Controls.Add(uFlow);
            tabs.TabPages.Add(uTab);

            Controls.Add(tabs);

            var btnPanel = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 50, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(10) };
            // P2 UI-ревизии: кнопки — фабрики FormKit
            var btnOk = FormKit.PrimaryButton("ОК", 0, 0);
            btnOk.DialogResult = DialogResult.OK;
            var btnCancel = FormKit.NeutralButton("Отмена", 0, 0);
            btnCancel.DialogResult = DialogResult.Cancel;
            btnPanel.Controls.Add(btnOk);
            btnPanel.Controls.Add(btnCancel);
            Controls.Add(btnPanel);

            AcceptButton = btnOk;
            CancelButton = btnCancel;
        }

        private TabPage CreateTab(string title, params (string Label, string Prop)[] items)
        {
            var page = new TabPage(title) { BackColor = Color.White };
            var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, Padding = new Padding(20), AutoScroll = true };

            foreach (var item in items)
            {
                var chk = new CheckBox { Text = item.Label, AutoSize = true, Margin = new Padding(0, 5, 0, 5) };
                chk.DataBindings.Add("Checked", Settings, item.Prop, false, DataSourceUpdateMode.OnPropertyChanged);
                flow.Controls.Add(chk);
            }
            page.Controls.Add(flow);
            return page;
        }
    }
}



