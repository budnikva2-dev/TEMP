

// Окно настроек отображения: чекбоксы подписей, цвет поля, единицы.
// Доставка 27.12 (замечание владельца: «колхоза аналога WinForms-2000 не должно быть
// нигде и в настройках тоже»): TabControl с системной лентой вкладок (7 вкладок)
// ЗАМЕНЁН левым меню-разделов — как у панели настроек DeepSeek (скринshot №2):
// слева узкий столбец разделов, справа — содержимое; секции ModernUi v2
// (подписи слева-приглушённые, поля-«хром», нижняя панель ОК/Отмена). Логика
// Settings (DataBindings, применение) — 1:1.
// ============================================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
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

            // Доставка 26.12: цвета — из палитры при постройке (в тёмной теме окно больше
            // не «мигает» светлым до перекраски watchdog-ом)
            var pal = ThemeManager.GetPalette(ThemeManager.CurrentDark);
            Text = "Настройки отображения данных";
            Size = new Size(640, 560);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = false; MinimizeBox = false;
            Font = new Font("Segoe UI", 9.75f);
            BackColor = pal.FormBg;
            ForeColor = pal.FormFg;
            this.DoubleBuffered = true;

            // --- содержимое разделов (как раньше, по вкладкам) ---
            var pages = new Control[]
            {
                CreateChecksPage("Трубы",
                    ("Имя", nameof(Settings.PipeName)),
                    ("Давление (P)", nameof(Settings.PipePressure)),
                    ("Перепад (ΔP)", nameof(Settings.PipePressureDrop)),
                    ("Температура", nameof(Settings.PipeTemperature)),
                    ("Расход", nameof(Settings.PipeFlow)),
                    ("Сопротивление", nameof(Settings.PipeResistance)),
                    ("Диаметр", nameof(Settings.PipeDiameter)),
                    ("Длина", nameof(Settings.PipeLength)),
                    ("Макс/Мин высота", nameof(Settings.PipeElevation)),
                    ("Состав потока", nameof(Settings.PipeComposition))),
                CreateChecksPage("Аппараты",
                    ("Имя", nameof(Settings.AppName)),
                    ("Давление", nameof(Settings.AppPressure)),
                    ("Температура", nameof(Settings.AppTemperature)),
                    ("Объем", nameof(Settings.AppVolume)),
                    ("Уровень", nameof(Settings.AppLevel))),
                CreateChecksPage("Датчики",
                    ("Имя", nameof(Settings.SensorName)),
                    ("Значение", nameof(Settings.SensorValue))),
                CreateChecksPage("Насосы",
                    ("Расход", nameof(Settings.PumpFlow)),
                    ("Напор", nameof(Settings.PumpHead)),
                    ("Мощность", nameof(Settings.PumpPower))),
                // v26: «Арматуры» — опциональная сводка возле значков арматуры
                CreateChecksPage("Арматуры",
                    ("Число арматур на связи", nameof(Settings.FittingCount)),
                    ("Общая степень открытия, %", nameof(Settings.FittingOpen)),
                    ("Число ветвей", nameof(Settings.BranchCount)),
                    ("Шкала открытия под значком", nameof(Settings.FittingOpenGauge))),
                CreateChecksPage("Канва",
                    ("Сетка", nameof(Settings.ShowGrid)),
                    ("Осевые линии", nameof(Settings.ShowAxes)),
                    ("Тени объектов", nameof(Settings.ShowShadows)),
                    ("Тёмная тема", nameof(Settings.ThemeDark)),
                    ("Анимация потока", nameof(Settings.FlowAnimation)),
                    ("Теплокарта температур", nameof(Settings.HeatMap)),
                    ("Glow-выделение", nameof(Settings.GlowSelection)),
                    ("Мини-карта", nameof(Settings.MiniMap))),
                CreateCalloutsPage(), // v2.3-w16 (п.131): режим детализации
                CreateUnitsPage()    // v58.9.77 (Г3): единицы отображения
            };

            // --- левое меню-разделов (DeepSeek-паттерн) + контент справа ---
            var content = new Panel { Dock = DockStyle.Fill, BackColor = pal.FormBg, Padding = new Padding(18, 14, 14, 10) };
            for (int i = 0; i < pages.Length; i++)
            {
                pages[i].Dock = DockStyle.Fill;
                pages[i].Visible = i == 0;
                content.Controls.Add(pages[i]);
            }
            Action<int> show = i =>
            {
                for (int k = 0; k < pages.Length; k++) pages[k].Visible = k == i;
            };
            var nav = ModernUi.NavList(new[] { "Трубы", "Аппараты", "Датчики", "Насосы", "Арматуры", "Канва", "Выноски", "Единицы" }, show, out _navSelect);

            // --- нижняя панель: ОК / Отмена (ActionsBar, вправо) ---
            var btnOk = ModernUi.Button("ОК", 0, 0, 130, 36, null, primary: true);
            btnOk.DialogResult = DialogResult.OK;
            var btnCancel = ModernUi.Button("Отмена", 0, 0, 110, 36);
            btnCancel.DialogResult = DialogResult.Cancel;

            Controls.Add(content);
            Controls.Add(nav);
            Controls.Add(ModernUi.ActionsBar(btnOk, btnCancel));

            AcceptButton = btnOk;
            CancelButton = btnCancel;
        }

        private Action<int> _navSelect; // программный выбор раздела (подсветка)
        private Panel _unitsPanel; // ПАКЕТ 79-И: страница «Единицы» — цель SyncRowLabels (и в OnShown)

        /// <summary>Страница-чекбоксов раздела (как раньше — с DataBindings).</summary>
        private Control CreateChecksPage(string title, params (string Label, string Prop)[] items)
        {
            var pal = ThemeManager.GetPalette(ThemeManager.CurrentDark);
            var page = new Panel { BackColor = pal.FormBg, AutoScroll = true };
            int y = 6;
            page.Controls.Add(MakeSectionTitle(title, pal));
            y += 40;
            foreach (var item in items)
            {
                var chk = new CheckBox { Text = item.Label, AutoSize = false, Width = 420, Height = 30, Location = new Point(2, y), ForeColor = pal.FormFg };
                chk.DataBindings.Add("Checked", Settings, item.Prop, false, DataSourceUpdateMode.OnPropertyChanged);
                page.Controls.Add(chk);
                y += 36;
            }
            return page;
        }

        /// <summary>v2.3-w16 (п.131): «Выноски» — режим детализации (нет/минимум/полные).</summary>
        private Control CreateCalloutsPage()
        {
            var pal = ThemeManager.GetPalette(ThemeManager.CurrentDark);
            var page = new Panel { BackColor = pal.FormBg, AutoScroll = true };
            int y = 6;
            page.Controls.Add(MakeSectionTitle("Выноски", pal));
            y += 40;
            foreach (var it in new (string Label, int Val)[] {
                ("Полные выноски (как раньше)", 2),
                ("Минимум: имя + расход/уровень", 1),
                ("Только имена", 0) })
            {
                var rb = new RadioButton { Text = it.Label, AutoSize = false, Width = 420, Height = 30, Location = new Point(2, y), Checked = Settings.CalloutDetail == it.Val, Font = new Font("Segoe UI", 9.75f), ForeColor = pal.FormFg };
                rb.CheckedChanged += (s, e) => { if (rb.Checked) Settings.CalloutDetail = it.Val; };
                page.Controls.Add(rb);
                y += 36;
            }
            return page;
        }

        /// <summary>v58.9.77 (решение владельца Г3): единицы отображения по величинам.
        /// Применение мгновенное — как у CheckBox/RadioButton. v58.9.80 (П3): флаг
        /// направления штриховки. Строки — ModernUi v2 («подпись → поле-хром»).</summary>
        private Control CreateUnitsPage()
        {
            var pal = ThemeManager.GetPalette(ThemeManager.CurrentDark);
            var page = new Panel { BackColor = pal.FormBg, AutoScroll = true, Padding = new Padding(0, 6, 0, 10) };
            _unitsPanel = page; // ПАКЕТ 79-И: страницу центруем и в OnShown, когда хендлы уже есть
            int y = 6;
            page.Controls.Add(MakeSectionTitle("Единицы величин", pal));
            y += 40;
            void addUnitRow(string label, string[] opts, Func<string> get, Action<string> set)
            {
                page.Controls.Add(ModernUi.PropLabel(label + ":", y));
                var cb = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = ModernUi.FieldW, FlatStyle = FlatStyle.Flat, BackColor = pal.InputBg, ForeColor = pal.InputFg, Location = new Point(ModernUi.FieldX, y + 2) };
                cb.Items.AddRange(opts);
                int idx = Array.IndexOf(opts, get());
                cb.SelectedIndex = idx >= 0 ? idx : 0;
                cb.SelectedIndexChanged += (s, e) => { if (cb.SelectedIndex >= 0) set(opts[cb.SelectedIndex]); };
                page.Controls.Add(cb);
                y += ModernUi.RowStep;
            }
            addUnitRow("Расход", new[] { "м³/ч", "м³/с", "л/с", "нм³/ч" }, () => Settings.FlowUnit, v => Settings.FlowUnit = v);
            addUnitRow("Давление", new[] { "бар", "кПа", "МПа", "кгс/см²" }, () => Settings.PressureUnit, v => Settings.PressureUnit = v);
            addUnitRow("Температура", new[] { "°C", "K", "°F" }, () => Settings.TemperatureUnit, v => Settings.TemperatureUnit = v);
            addUnitRow("Уровень", new[] { "м", "см", "мм" }, () => Settings.LevelUnit, v => Settings.LevelUnit = v);
            addUnitRow("Объём", new[] { "м³", "л" }, () => Settings.VolumeUnit, v => Settings.VolumeUnit = v);

            // v58.9.80 (П3): бинарный выбор направления штриховки, сохраняется со схемой.
            var chkAnim = new CheckBox { Text = "Обратное направление бегущей штриховки", AutoSize = false, Width = 420, Height = 34, Location = new Point(2, y), ForeColor = pal.FormFg };
            chkAnim.DataBindings.Add("Checked", Settings, nameof(Settings.FlowAnimReverse), false, DataSourceUpdateMode.OnPropertyChanged);
            page.Controls.Add(chkAnim);
            y += 44;

            // ПАКЕТ 79-И: центровка подписей по фактическому центру полей (образец —
            // ConnectionPropertiesForm.SyncRowLabels) — ДО финального хрома полей.
            SyncRowLabels();

            // Доставка 27.12: финальный проход — хром полей-комбобоксов страницы
            ModernUi.Chrome(page);
            return page;
        }

        /// <summary>ПАКЕТ 79-И: центровка подписей (LabelTag) по фактическому центру своих полей
        /// (образец — ConnectionPropertiesForm.SyncRowLabels). Хендлы полей создаются до замера
        /// (иначе Height дефолтный, а не фактический), поэтому метод вызывается и после постройки
        /// страницы, и в OnShown — когда хендлы уже есть. AutoScrollMinSize — по фактическому низу.</summary>
        private void SyncRowLabels()
        {
            if (_unitsPanel == null) return;
            var fields = new List<Control>();
            var labels = new List<Label>();
            foreach (Control c in _unitsPanel.Controls)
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
                foreach (Control c in _unitsPanel.Controls)
                {
                    if (c == f || c == best) continue;
                    if (c.Bottom <= f.Top && c.Bottom > prevBottom) prevBottom = c.Bottom;
                }
                if (prevBottom != int.MinValue && top < prevBottom + 2) top = prevBottom + 2;
                best.Top = top;
                used.Add(best);
            }
            // AutoScroll-панель держит координаты детей в клиентских единицах (с учётом прокрутки).
            int scrollY = _unitsPanel.AutoScrollPosition.Y;
            int maxBottom = 0;
            foreach (Control c in _unitsPanel.Controls)
            {
                int bottom = c.Bottom - scrollY;
                if (bottom > maxBottom) maxBottom = bottom;
            }
            _unitsPanel.AutoScrollMinSize = new Size(0, maxBottom + 5);
        }

        /// <summary>ПАКЕТ 79-И: после создания хендлов высоты полей окончательные — центруем повторно.</summary>
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            SyncRowLabels();
        }

        /// <summary>Заголовок раздела-страницы (тот же минималистичный язык секций).</summary>
        private static Label MakeSectionTitle(string title, ThemePalette pal)
        {
            var l = new Label
            {
                Text = title.ToUpperInvariant(),
                AutoSize = false,
                Width = 420,
                Height = 24,
                Font = new Font("Segoe UI Semibold", 8.75f),
                ForeColor = pal.IsDark ? Color.FromArgb(128, 137, 152) : Color.FromArgb(112, 122, 136),
                Location = new Point(2, 6),
                TextAlign = ContentAlignment.MiddleLeft,
                Tag = ModernUi.LabelDimTag,
            };
            l.Paint += (s, e) =>
            {
                using (var pen = new Pen(pal.InputBorder)) e.Graphics.DrawLine(pen, 0, l.Height - 1, l.Width, l.Height - 1);
            };
            return l;
        }
    }
}
