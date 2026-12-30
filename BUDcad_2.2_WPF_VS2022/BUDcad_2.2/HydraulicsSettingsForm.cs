

// Настройки гидравлики: итерации, допуск, релаксация, PR, DynamicCapacity
// (PropertyCache.Clear() при применении — ревью v17 У2.3).
// Доставка 27.12 (замечание владельца: «колхоза аналога WinForms-2000 не должно
// быть нигде и в настройках»): ре-стилизация под ModernUi v2 — строки «подпись →
// поле-хром», секции-минимумы, нижняя панель ОК/Отмена (ActionsBar). Логика
// чтения/применения полей — 1:1 (OnFormClosed по DialogResult.OK).
// ============================================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace TechScheme
{
    public class HydraulicsSettingsForm : Form
    {
        private readonly HydraulicsData _data;
        private readonly NumericUpDown _iters, _tol, _ambient, _relax, _reffMax, _actRate, _luThr, _phaseSubsteps;
        private readonly ComboBox _twoPhase74; // v74 (реестр п.14)
        private CheckBox _nzInv;
        private NumericUpDown _numScale37; // v77 (реестр п.37): масштаб канвы
        private readonly CheckBox _local;
        private readonly CheckBox _usePR;
        private readonly CheckBox _dynCap;
        private readonly CheckBox _pipeInv; // v27
        private NumericUpDown _step139;   // v58.9.139: шаг тика
        private CheckBox _noise139;       // v58.9.139: шум
        private readonly Panel _rows;

        public HydraulicsSettingsForm(HydraulicsData data)
        {
            _data = data;
            var pal = ThemeManager.GetPalette(ThemeManager.CurrentDark);
            Text = "BUDcad 2.2 — Настройки гидравлического расчёта";
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(480, 640);
            MinimumSize = new Size(440, 560);
            Font = new Font("Segoe UI", 9.75f);
            BackColor = pal.FormBg;
            ForeColor = pal.FormFg;
            this.DoubleBuffered = true;

            _rows = new Panel { Dock = DockStyle.Fill, BackColor = pal.FormBg, AutoScroll = true, Padding = new Padding(16, 10, 12, 10) };
            int y = 6;
            void Section(string title)
            {
                int w = _rows.ClientSize.Width - _rows.Padding.Horizontal;
                _rows.Controls.Add(ModernUi.SectionBar(title, w, true, null));
                y += 38;
            }
            void Row(string label, NumericUpDown num)
            {
                _rows.Controls.Add(ModernUi.PropLabel(label, y));
                num.Location = new Point(ModernUi.FieldX, y);
                num.Width = ModernUi.FieldW;
                _rows.Controls.Add(num);
                y += ModernUi.RowStep;
            }
            void Hint(string text)
            {
                var l = new Label { Text = text, AutoSize = false, Width = 356, Height = 34, ForeColor = pal.IsDark ? Color.FromArgb(128, 137, 152) : Color.FromArgb(112, 122, 136), Location = new Point(2, y), Font = new Font("Segoe UI", 8f) };
                _rows.Controls.Add(l);
                // ПАКЕТ 76-И: +6 px — центрированная подпись следующей строки поднимается на 5 px
                y += 44;
            }
            void Check(string text, CheckBox chk)
            {
                chk.Text = text;
                chk.AutoSize = false; chk.Width = 356; chk.Height = 34; chk.Location = new Point(2, y); chk.ForeColor = pal.FormFg;
                _rows.Controls.Add(chk);
                // ПАКЕТ 76-И: +6 px — та же причина (центровка подписи следующей строки)
                y += 44;
            }

            Section("Решатель");
            Row("Макс. итераций Ньютона:", _iters = Num(1, 2000, data.MaxNewtonIterations, 0));
            // v43 (аудит 2.12): фактический лимит тика — до 150 итераций (SimTickProfile.MaxIterationsPerTick)
            Hint("в симуляции до 150 итераций на тик (лимит решателя тика) — это значение действует только для «Расчёт гидравлики»");
            Row("Допуск сходимости:", _tol = Num(0.0000001m, 0.01m, (decimal)data.ConvergenceTolerance, 7));
            Row("T окружающей среды, °C:", _ambient = Num(-50, 200, (decimal)data.AmbientTemperature, 1));
            Row("Релаксация (0.05–1.0):", _relax = Num(0.05m, 1.0m, (decimal)Math.Max(0.05, Math.Min(1.0, data.RelaxationFactor)), 2));
            Hint("1.0 — расчёт целиком; в симуляции по тикам автоматически не выше 0.2, старт симуляции — 0.1");

            // v35 (ревью 1.11): диапазон расширен до 1e14 — NumericUpDown с потолком 1e7 молча занижал
            // сохранённый ReffMax = 1e12 при простом открытии настроек.
            Row("Кламп R_eff (1e4…1e14):", _reffMax = Num(10000m, 100000000000000m, (decimal)data.ReffMax, 0));
            // v55.17 (реестр п.105): максимум 512 — dense-матрица 512² ≈ 2 МБ; 5000² давал 200+200 МБ
            // (OOM на 32-бит), BiCGSTAB справляется и с большими графами.
            Row("Порог плотного LU:", _luThr = Num(40, 512, (decimal)Math.Max(40, Math.Min(512, SparseSolver.DenseLUThreshold)), 0));
            Hint("Верхний предел эффективного сопротивления в якобиане GGA. Больше — точнее приоткрытые клапаны, но выше риск сингулярности. Дефолт 1e12 (с v27).");

            Section("Арматура и фазы");
            Row("Скорость арматуры, 1/с:", _actRate = Num(0.01m, 1.0m, (decimal)Math.Max(0.01, Math.Min(1.0, ArmatureFitting.ActuatorRatePerSec)), 2)); // v55.1 п.69
            // v55.3 (реестр п.83): кривая открытия крана (решение владельца — выбор характеристики)
            _rows.Controls.Add(ModernUi.PropLabel("Кривая крана:", y));
            var cmbValve = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = ModernUi.FieldW, DropDownWidth = 230, FlatStyle = FlatStyle.Flat, BackColor = pal.InputBg, ForeColor = pal.InputFg, Location = new Point(ModernUi.FieldX, y) };
            cmbValve.Items.AddRange(new object[] { "Квадратная (Q ∝ k)", "Линейная (Q ∝ √k)", "Равнопроцентная (R=50)" });
            cmbValve.SelectedIndex = (int)ArmatureFitting.ValveCurve;
            cmbValve.SelectedIndexChanged += (s, e) => ArmatureFitting.ValveCurve = (ArmatureFitting.ValveCurveMode)cmbValve.SelectedIndex;
            _rows.Controls.Add(cmbValve);
            y += ModernUi.RowStep;
            // v55.8 (реестр п.2): подшаги фазной модели за тик (карта Э7: 5–7 с фикс. расходами сети)
            Row("Подшаги фазной модели (1–10):", _phaseSubsteps = Num(1, 10, (decimal)Math.Max(1, Math.Min(10, data.PhaseSubsteps)), 0));
            // v74 (реестр п.14): двухфазный поток труб — выбор режима
            _rows.Controls.Add(ModernUi.PropLabel("Двухфазный поток труб:", y));
            var cmb2p74 = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = ModernUi.FieldW, DropDownWidth = 230, FlatStyle = FlatStyle.Flat, BackColor = pal.InputBg, ForeColor = pal.InputFg, Location = new Point(ModernUi.FieldX, y) };
            cmb2p74.Items.AddRange(new object[] { "Выкл (однофазная)", "Расслоенный (L-M, C=20)", "Пробковый (L-M, C=10)" });
            cmb2p74.SelectedIndex = Math.Max(0, Math.Min(2, data.TwoPhasePipe));
            _twoPhase74 = cmb2p74;
            _rows.Controls.Add(cmb2p74);
            y += ModernUi.RowStep;

            Section("Симуляция");
            // v58.9.139 (замечание технолога): шаг расчёта и шум были недоступны —
            // шаг зашит Interval=1000, шум const AddNoise=true. Технолог не мог
            // ни изменить шаг, ни выключить шум для воспроизводимого замера.
            Row("Шаг расчёта (тик симуляции), с:", _step139 = Num(0.1m, 10m, (decimal)Math.Max(0.1, Math.Min(10.0, data.TimeStepSeconds)), 2));
            _noise139 = new CheckBox();
            Check("Случайные отклонения показаний (шум)", _noise139);
            _noise139.Checked = data.AddNoise;
            Hint("Шум имитирует дрожание показаний приборов. Для приёмочного замера выключите — иначе числа не воспроизводятся между прогонами.");

            Section("Модель");
            _local = new CheckBox();
            Check("Учитывать местные сопротивления (ζ арматуры и узлов)", _local);
            _local.Checked = data.UseLocalResistance;
            _usePR = new CheckBox();
            Check("Использовать PR EOS для фазового равновесия", _usePR);
            _usePR.Checked = data.UsePR;
            Hint("Peng-Robinson точнее при P > 20 бар, но требует Tc/Pc/ω у компонентов. Без данных — автоматический fallback на идеальную модель.");
            _dynCap = new CheckBox();
            Check("Ёмкостная динамика C·dP/dt (экспериментальная)", _dynCap);
            _dynCap.Checked = data.DynamicCapacity;
            // v55.9 (реестр п.3, карта Э3): мини-инвентарь штюцера — «штуцер как труба»
            _nzInv = new CheckBox();
            Check("Мини-инвентарь штюцера (сглаживает переключение фаз)", _nzInv);
            _nzInv.Checked = data.NozzleMiniInventory;
            Hint("Добавляет узловую ёмкость в GGA — плавные разгоны давлений в симуляции. Включайте после проверки. В ёмкостях состав меняется по типу идеального смешения всегда.");
            _pipeInv = new CheckBox();
            Check("Вытеснение составов в трубопроводах (трассировка)", _pipeInv);
            _pipeInv.Checked = data.PipeInventory;
            Hint("Труба делится на ячейки; смена состава на границе движется по трубе фронтом (время прохождения ~ объём трубы / расход). Состав потока на ярлыке трубы: Вид - Настройка отображения - Состав потока.");

            // v77 (реестр п.37): метрический масштаб сцены — м на пиксель канвы (0 = не откалибровано)
            Row("Масштаб канвы, м/пиксель (0 = нет):", _numScale37 = Num(0m, 1000m, (decimal)Math.Max(0.0, data.ScaleMetersPerPixel ?? 0.0), 6));
            Hint("Задан — расчётная длина труб с «длиной по трассе» = пиксели × масштаб (глобально согласован между трубами). 0 = прежняя семантика с индивидуальными опорами связей. Ручной ввод длины трубы калибрует масштаб — цифра становится опорой сцены.");
            Hint("Вязкость, плотность, теплоёмкость и доля отгона рассчитываются автоматически по составу и фазе. Единицы: P — бар, Q — м³/ч, D — м.");

            var ok = ModernUi.Button("ОК", 0, 0, 130, 36, null, primary: true);
            ok.DialogResult = DialogResult.OK;
            var cancel = ModernUi.Button("Отмена", 0, 0, 110, 36);
            cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(_rows);
            Controls.Add(ModernUi.ActionsBar(ok, cancel));
            AcceptButton = ok;
            CancelButton = cancel;

            // ПАКЕТ 76-И: центровка подписей по фактическому центру полей (см. SyncRowLabels).
            SyncRowLabels();

            // Доставка 27.12: финальный проход — хром полей
            ModernUi.Chrome(_rows);
        }

        /// <summary>ПАКЕТ 76-И: центровка подписей (LabelTag) по фактическому центру своих полей.
        /// Хендлы полей создаются до замера (иначе Height дефолтный, а не фактический), поэтому
        /// метод вызывается и после постройки панели, и в OnShown — когда хендлы уже есть.
        /// Ход прокрутки (AutoScrollMinSize) ставится по фактическому низу содержимого.</summary>
        private void SyncRowLabels()
        {
            var fields = new List<Control>();
            var labels = new List<Label>();
            foreach (Control c in _rows.Controls)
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
                foreach (Control c in _rows.Controls)
                {
                    if (c == f || c == best) continue;
                    if (c.Bottom <= f.Top && c.Bottom > prevBottom) prevBottom = c.Bottom;
                }
                if (prevBottom != int.MinValue && top < prevBottom + 2) top = prevBottom + 2;
                best.Top = top;
                used.Add(best);
            }
            // AutoScroll-панель держит координаты детей в клиентских единицах (с учётом прокрутки).
            int scrollY = _rows.AutoScrollPosition.Y;
            int maxBottom = 0;
            foreach (Control c in _rows.Controls)
            {
                int bottom = c.Bottom - scrollY;
                if (bottom > maxBottom) maxBottom = bottom;
            }
            _rows.AutoScrollMinSize = new Size(0, maxBottom + 5);
        }

        /// <summary>ПАКЕТ 76-И: после создания хендлов высоты полей окончательные — центруем повторно.</summary>
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            SyncRowLabels();
        }

        private static NumericUpDown Num(decimal min, decimal max, decimal val, int decimals)
        {
            return new NumericUpDown { Minimum = min, Maximum = max, Value = Math.Min(max, Math.Max(min, val)), DecimalPlaces = decimals, Width = ModernUi.FieldW };
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            if (DialogResult == DialogResult.OK)
            {
                _data.MaxNewtonIterations = (int)_iters.Value;
                _data.ConvergenceTolerance = (double)_tol.Value;
                _data.AmbientTemperature = (double)_ambient.Value;
                _data.RelaxationFactor = (double)_relax.Value;
                _data.ReffMax = (double)_reffMax.Value; // v23
                ArmatureFitting.ActuatorRatePerSec = (double)_actRate.Value; // v55.1 п.69
                SparseSolver.DenseLUThreshold = Math.Min(512, (int)_luThr.Value); // v55.4 (реестр п.20); v55.17 (п.105): жёсткий кламп 512
                _data.PhaseSubsteps = (int)_phaseSubsteps.Value; // v55.8 (реестр п.2)
                _data.NozzleMiniInventory = _nzInv.Checked; // v55.9 (реестр п.3)
                _data.UseLocalResistance = _local.Checked;
                _data.UsePR = _usePR.Checked;
                _data.DynamicCapacity = _dynCap.Checked;
                _data.PipeInventory = _pipeInv.Checked; // v27
                _data.ScaleMetersPerPixel = (double)_numScale37.Value > 0 ? (double?)_numScale37.Value : null; // v77 (п.37)
                _data.TimeStepSeconds = (double)_step139.Value;   // v58.9.139
                _data.AddNoise = _noise139.Checked;               // v58.9.139
                // v58.9.139: комбобокс двухфазного потока создавался, но его выбор
                // НИКОГДА не записывался в _data — настройка молча не применялась.
                _data.TwoPhasePipe = _twoPhase74.SelectedIndex;
            }
        }
    }
}
