

// Настройки гидравлики: итерации, допуск, релаксация, PR, DynamicCapacity
// (PropertyCache.Clear() при применении — ревью v17 У2.3).
// ============================================================================
using System;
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

        public HydraulicsSettingsForm(HydraulicsData data)
        {
            _data = data;
            Text = "BUDcad 2.2 — Настройки гидравлического расчёта";
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(430, 425); // v27: место под новый чекбокс
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false; Font = new Font("Segoe UI", 9.75f);

            var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(14, 12, 14, 8) };

            flow.Controls.Add(Row("Макс. итераций Ньютона:", _iters = Num(1, 2000, data.MaxNewtonIterations, 0)));
            // v43 (аудит 2.12): фактический лимит тика — до 150 итераций (SimTickProfile.MaxIterationsPerTick)
            var iterHint = new Label { Text = "в симуляции до 150 итераций на тик (лимит решателя тика) — это значение действует только для «Расчёт гидравлики»", AutoSize = true, ForeColor = Color.FromArgb(110, 120, 135), Margin = new Padding(3, 0, 3, 4) };
            flow.Controls.Add(iterHint);
            flow.Controls.Add(Row("Допуск сходимости:", _tol = Num(0.0000001m, 0.01m, (decimal)data.ConvergenceTolerance, 7)));
            flow.Controls.Add(Row("T окружающей среды, °C:", _ambient = Num(-50, 200, (decimal)data.AmbientTemperature, 1)));
            flow.Controls.Add(Row("Релаксация (0.05–1.0):", _relax = Num(0.05m, 1.0m, (decimal)Math.Max(0.05, Math.Min(1.0, data.RelaxationFactor)), 2)));
            var relaxHint = new Label { Text = "1.0 — расчёт целиком; в симуляции по тикам автоматически не выше 0.2, старт симуляции — 0.1", AutoSize = true, ForeColor = Color.FromArgb(110, 120, 135), Margin = new Padding(3, 0, 3, 4) };
            flow.Controls.Add(relaxHint);

            // v35 (ревью 1.11): диапазон расширен до 1e14 —NumericUpDown с потолком 1e7 молча занижал
            // сохранённый ReffMax = 1e12 при простом открытии настроек.
            flow.Controls.Add(Row("Кламп R_eff (1e4…1e14):", _reffMax = Num(10000m, 100000000000000m, (decimal)data.ReffMax, 0)));
            flow.Controls.Add(Row("Скорость арматуры, 1/с:", _actRate = Num(0.01m, 1.0m, (decimal)Math.Max(0.01, Math.Min(1.0, ArmatureFitting.ActuatorRatePerSec)), 2))); // v55.1 п.69
            // v55.3 (реестр п.83): кривая открытия крана (решение владельца — выбор характеристики)
            var lblValve = new Label { Text = "Кривая крана:", AutoSize = true, ForeColor = Color.FromArgb(110, 120, 135), Margin = new Padding(3, 6, 3, 0) };
            var cmbValve = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 190, DropDownWidth = 230, Margin = new Padding(3, 0, 3, 0) };
            cmbValve.Items.AddRange(new object[] { "Квадратная (Q ∝ k)", "Линейная (Q ∝ √k)", "Равнопроцентная (R=50)" });
            cmbValve.SelectedIndex = (int)ArmatureFitting.ValveCurve;
            cmbValve.SelectedIndexChanged += (s, e) => ArmatureFitting.ValveCurve = (ArmatureFitting.ValveCurveMode)cmbValve.SelectedIndex;
            flow.Controls.Add(lblValve);
            flow.Controls.Add(cmbValve);
            // v55.4 (реестр п.20): порог перехода с плотного LU на итерационный решатель
            // v55.17 (реестр п.105): максимум 512 — dense-матрица 512² ≈ 2 МБ; 5000² давал 200+200 МБ
            // (OOM на 32-бит), BiCGSTAB справляется и с большими графами.
            flow.Controls.Add(Row("Порог плотного LU:", _luThr = Num(40, 512, (decimal)Math.Max(40, Math.Min(512, SparseSolver.DenseLUThreshold)), 0)));
            // v55.8 (реестр п.2): подшаги фазной модели за тик (карта Э7: 5–7 с фикс. расходами сети)
            flow.Controls.Add(Row("Подшаги фазной модели (1–10):", _phaseSubsteps = Num(1, 10, (decimal)Math.Max(1, Math.Min(10, data.PhaseSubsteps)), 0)));
            // v74 (реестр п.14): двухфазный поток труб — выбор режима
            var lbl2p74 = new Label { Text = "Двухфазный поток труб:", AutoSize = false, Width = 210, Height = 24, TextAlign = ContentAlignment.MiddleLeft, Margin = new Padding(3, 6, 3, 0) };
            var cmb2p74 = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 190, DropDownWidth = 230, Margin = new Padding(3, 0, 3, 0) };
            cmb2p74.Items.AddRange(new object[] { "Выкл (однофазная)", "Расслоенный (L-M, C=20)", "Пробковый (L-M, C=10)" });
            cmb2p74.SelectedIndex = Math.Max(0, Math.Min(2, data.TwoPhasePipe));
            _twoPhase74 = cmb2p74;
            flow.Controls.Add(lbl2p74); flow.Controls.Add(cmb2p74);
            var reffHint = new Label { Text = "Верхний предел эффективного сопротивления в якобиане GGA. Больше — точнее приоткрытые клапаны, но выше риск сингулярности. Дефолт 1e12 (с v27).", AutoSize = true, ForeColor = Color.FromArgb(110, 120, 135), Margin = new Padding(3, 0, 3, 4) };
            flow.Controls.Add(reffHint);

            // v58.9.139 (замечание технолога): шаг расчёта и шум были недоступны —
            // шаг зашит Interval=1000, шум const AddNoise=true. Технолог не мог
            // ни изменить шаг, ни выключить шум для воспроизводимого замера.
            flow.Controls.Add(Row("Шаг расчёта (тик симуляции), с:", _step139 = Num(0.1m, 10m, (decimal)Math.Max(0.1, Math.Min(10.0, data.TimeStepSeconds)), 2)));
            _noise139 = new CheckBox { Text = "Случайные отклонения показаний (шум)", AutoSize = true, Checked = data.AddNoise, Margin = new Padding(3, 8, 3, 4) };
            flow.Controls.Add(_noise139);
            var noiseHint139 = new Label
            {
                Text = "Шум имитирует дрожание показаний приборов. Для приёмочного замера выключите — иначе числа не воспроизводятся между прогонами.",
                AutoSize = true,
                ForeColor = Color.FromArgb(110, 120, 135),
                Margin = new Padding(3, 0, 3, 4)
            };
            flow.Controls.Add(noiseHint139);

            _local = new CheckBox { Text = "Учитывать местные сопротивления (ζ арматуры и узлов)", AutoSize = true, Checked = data.UseLocalResistance, Margin = new Padding(3, 8, 3, 4) };
            flow.Controls.Add(_local);

            _usePR = new CheckBox { Text = "Использовать PR EOS для фазового равновесия", AutoSize = true, Checked = data.UsePR, Margin = new Padding(3, 2, 3, 4) };
            flow.Controls.Add(_usePR);
            var prHint = new Label
            {
                Text = "Peng-Robinson точнее при P > 20 бар, но требует Tc/Pc/ω у компонентов. Без данных — автоматический fallback на идеальную модель.",
                AutoSize = true,
                ForeColor = Color.FromArgb(110, 120, 135),
                Margin = new Padding(3, 0, 3, 4)
            };
            flow.Controls.Add(prHint);

            _dynCap = new CheckBox { Text = "Ёмкостная динамика C·dP/dt (экспериментальная)", AutoSize = true, Checked = data.DynamicCapacity, Margin = new Padding(3, 2, 3, 4) };
            flow.Controls.Add(_dynCap);
            // v55.9 (реестр п.3, карта Э3): мини-инвентарь штюцера — «штуцер как труба»
            _nzInv = new CheckBox { Text = "Мини-инвентарь штюцера (сглаживает переключение фаз)", AutoSize = true, Checked = data.NozzleMiniInventory, Margin = new Padding(3, 2, 3, 4) };
            flow.Controls.Add(_nzInv);
            var capHint = new Label
            {
                Text = "Добавляет узловую ёмкость в GGA — плавные разгоны давлений в симуляции. Включайте после проверки. В ёмкостях состав меняется по типу идеального смешения всегда.",
                AutoSize = true,
                ForeColor = Color.FromArgb(110, 120, 135),
                Margin = new Padding(3, 0, 3, 4)
            };
            flow.Controls.Add(capHint);

            _pipeInv = new CheckBox { Text = "Вытеснение составов в трубопроводах (трассировка)", AutoSize = true, Checked = data.PipeInventory, Margin = new Padding(3, 8, 3, 4) };
            flow.Controls.Add(_pipeInv);
            var pipeInvHint = new Label
            {
                Text = "Труба делится на ячейки; смена состава на границе движется по трубе фронтом (время прохождения ~ объём трубы / расход). Состав потока на ярлыке трубы: Вид - Настройка отображения - Состав потока.",
                AutoSize = true,
                ForeColor = Color.FromArgb(110, 120, 135),
                Margin = new Padding(3, 0, 3, 4)
            };
            flow.Controls.Add(pipeInvHint);

            // v77 (реестр п.37): метрический масштаб сцены — м на пиксель канвы (0 = не откалибровано)
            var lblScale37 = new Label { Text = "Масштаб канвы, м/пиксель (0 = не откалибровано):", AutoSize = true, ForeColor = Color.FromArgb(110, 120, 135), Margin = new Padding(3, 8, 3, 0) };
            flow.Controls.Add(lblScale37);
            _numScale37 = new NumericUpDown { Minimum = 0m, Maximum = 1000m, DecimalPlaces = 6, Increment = 0.01m, Value = (decimal)Math.Max(0.0, data.ScaleMetersPerPixel ?? 0.0), Margin = new Padding(3, 0, 3, 4) };
            flow.Controls.Add(_numScale37);
            var scaleHint37 = new Label
            {
                Text = "Задан — расчётная длина труб с «длиной по трассе» = пиксели × масштаб (глобально согласован между трубами). 0 = прежняя семантика с индивидуальными опорами связей. Ручной ввод длины трубы калибрует масштаб — цифра становится опорой сцены.",
                AutoSize = true,
                ForeColor = Color.FromArgb(110, 120, 135),
                Margin = new Padding(3, 0, 3, 4)
            };
            flow.Controls.Add(scaleHint37);

            var hint = new Label
            {
                Text = "Вязкость, плотность, теплоёмкость и доля отгона рассчитываются автоматически по составу и фазе. Единицы: P — бар, Q — м³/ч, D — м.",
                AutoSize = true,
                ForeColor = Color.FromArgb(110, 120, 135),
                Margin = new Padding(3, 8, 3, 8)
            };
            flow.Controls.Add(hint);

            var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 46, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(8) };
            // P3 UI-ревизии: фабрики FormKit
            var ok = FormKit.PrimaryButton("ОК", 0, 0);
            ok.DialogResult = DialogResult.OK;
            var cancel = FormKit.NeutralButton("Отмена", 0, 0);
            cancel.DialogResult = DialogResult.Cancel;
            buttons.Controls.Add(ok); buttons.Controls.Add(cancel);

            Controls.Add(flow); Controls.Add(buttons); AcceptButton = ok; CancelButton = cancel;
        }

        private static NumericUpDown Num(decimal min, decimal max, decimal val, int decimals)
        {
            return new NumericUpDown { Minimum = min, Maximum = max, Value = Math.Min(max, Math.Max(min, val)), DecimalPlaces = decimals, Width = 120 };
        }

        private static Panel Row(string text, NumericUpDown num)
        {
            var p = new Panel { Height = 32, Width = 390 };
            // P3 UI-ревизии: метка строки — фабрика FormKit (шаг и ширина сохранены)
            var lab = FormKit.Label(text, 0, 6, 240, dark: false);
            num.Location = new Point(245, 4);
            p.Controls.Add(lab); p.Controls.Add(num); return p;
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
// ==============================================================================

// ==============================================================================

// ==============================================================================



