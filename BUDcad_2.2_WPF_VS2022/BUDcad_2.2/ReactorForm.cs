

// Редактор реактора: CSTR/PFR, константы Аррениуса, стехиометрия.
// ============================================================================
using System;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;

namespace TechScheme
{
    public class ReactorForm : Form
    {
        private readonly SceneObject _reactor;
        private readonly DataGridView _grid;
        private ComboBox _modelCombo;
        private NumericUpDown _stepsNum;

        public ReactorForm(SceneObject reactor)
        {
            _reactor = reactor;
            Text = "BUDcad 2.2 — Настройка реактора: " + reactor.Name;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(1150, 520);
            MinimumSize = new Size(900, 420);
            Font = new Font("Segoe UI", 9.5f);

            int maxC = ComponentLibrary.MaxComponents;
            var compNames = Enumerable.Range(0, Math.Min(maxC, ComponentLibrary.Items.Count))
                .Select(i => ComponentLibrary.NameAt(i)).ToArray();

            _grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                AllowUserToAddRows = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                RowHeadersWidth = 30,
                BackgroundColor = Color.White,
                BorderStyle = BorderStyle.None,
                Font = new Font("Consolas", 9f)
            };

            var fromCombo = new DataGridViewComboBoxColumn { HeaderText = "Исх. компонент (A)", Name = "FromCombo", DataSource = compNames, FlatStyle = FlatStyle.Flat };
            var toCombo = new DataGridViewComboBoxColumn { HeaderText = "Продукт (B)", Name = "ToCombo", DataSource = compNames, FlatStyle = FlatStyle.Flat };
            var eqCol = new DataGridViewTextBoxColumn { HeaderText = "X (уравнение)", Name = "Eq" };
            var xMaxCol = new DataGridViewTextBoxColumn { HeaderText = "X max", Name = "XMax" };
            var nuFromCol = new DataGridViewTextBoxColumn { HeaderText = "ν A", Name = "NuFrom" };
            var nuToCol = new DataGridViewTextBoxColumn { HeaderText = "ν B", Name = "NuTo" };
            var rateCol = new DataGridViewTextBoxColumn { HeaderText = "k, 1/ч", Name = "RatePerHour" }; // v58.9.90 (П4)
            var arrCol = new DataGridViewTextBoxColumn { HeaderText = "k₀, 1/с", Name = "ArrA" };
            var eaCol = new DataGridViewTextBoxColumn { HeaderText = "Ea, кДж/моль", Name = "Ea" };
            var orderCol = new DataGridViewTextBoxColumn { HeaderText = "порядок n", Name = "Order" };
            var dhCol = new DataGridViewTextBoxColumn { HeaderText = "ΔHr, кДж/кмоль", Name = "DHr" };

            _grid.Columns.AddRange(new DataGridViewColumn[] { fromCombo, toCombo, eqCol, xMaxCol, rateCol, nuFromCol, nuToCol, arrCol, eaCol, orderCol, dhCol }); // v58.9.90: rateCol после xMaxCol

            for (int i = 0; i < 8; i++)
            {
                if (i < reactor.Reactions.Count)
                {
                    var r = reactor.Reactions[i];
                    _grid.Rows.Add(
                        CompName(compNames, r.FromIndex), CompName(compNames, r.ToIndex),
                        r.Equation, r.XMax, r.RatePerHour,
                        r.NuFrom, r.NuTo, r.ArrA, r.Ea, r.Order, r.DHr);
                }
                else
                {
                    // Пустая строка: уравнение пустое — строка не сохраняется как реакция без ввода (ревью п.2.7)
                    // w12 (f1, разбор Димы п.4): пустые строки НЕ подставляют дефолтные компоненты
                    // (пропан/пентан) — раньше после «Очистить таблицу реакций» оператор принимал их
                    // за остатки старой таблицы. Поведение сохранения прежнее: строка с X-уравнением
                    // и невыбранными A/B сохраняется с компонентами 0→1 + предупреждение в журнал.
                    _grid.Rows.Add(null, null, null, 1.0, 0.0, 1.0, 1.0, 0.0, 0.0, 1.0, 0.0); // v58.9.90: RatePerHour=0.0 после XMax=1.0
                }
            }

            // === Спринт 7: селектор модели реактора (CSTR / PFR) =================
            _modelCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 250, FlatStyle = FlatStyle.Flat };
            _modelCombo.Items.AddRange(new object[] { "CSTR — ячейка полного смешения", "PFR — plug-flow (подшаги)" });
            _modelCombo.SelectedIndex = string.Equals(_reactor.ReactorModel, "PFR", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            _stepsNum = new NumericUpDown { Minimum = 1, Maximum = 500, Value = Math.Max(1, Math.Min(500, _reactor.ReactorSteps)), Width = 70 };
            var topPanel = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 40, Padding = new Padding(10, 8, 5, 2) };
            topPanel.Controls.Add(new Label { Text = "Модель реактора:", AutoSize = true, Margin = new Padding(3, 9, 3, 3) });
            topPanel.Controls.Add(_modelCombo);
            topPanel.Controls.Add(new Label { Text = "Подшаги PFR:", AutoSize = true, Margin = new Padding(14, 9, 4, 3) });
            topPanel.Controls.Add(_stepsNum);
            topPanel.Controls.Add(new Label { Text = "(n→∞ сходится к 1−exp(−k·Δt) для 1-го порядка)", AutoSize = true, ForeColor = Color.FromArgb(110, 120, 135), Margin = new Padding(8, 10, 3, 3) });

            var hint = new Label
            {
                Text = "Режим 1 (старый): уравнение X = f(F,P,T,C1..C40) возвращает долю конверсии 0..1, действует при k₀ = 0 и ν = 1:1.\n" +
                       "Режим 2 (Аррениус): задайте k₀ и Ea — extent ξ = k₀·exp(−Ea/(R·T))·C_A^n·V·Δt; ν A/ν B — стехиометрия.\n" +
                       "ΔHr > 0 — экзотермия (нагрев ячейки в симуляции). Оператор ^ — настоящая степень.",
                Dock = DockStyle.Bottom, Height = 52, ForeColor = Color.FromArgb(110, 120, 135), Padding = new Padding(10, 5, 5, 5)
            };

            var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 46, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(8) };
            var ok = FormKit.PrimaryButton("Сохранить", 0, 0); // P3 UI-ревизии
            ok.DialogResult = DialogResult.OK;
            ok.Click += (s, e) => Save();
            var cancel = FormKit.NeutralButton("Отмена", 0, 0);
            cancel.DialogResult = DialogResult.Cancel;
            buttons.Controls.Add(ok); buttons.Controls.Add(cancel);

            Controls.Add(_grid); Controls.Add(buttons); Controls.Add(hint); Controls.Add(topPanel); AcceptButton = ok; CancelButton = cancel;
        }

        private static string CompName(string[] names, int idx)
            => (idx >= 0 && idx < names.Length) ? names[idx] : (names.Length > 0 ? names[0] : "");

        // w12 (f1, разбор Димы п.4): локаль десятичного разделителя — нормализация в NumberParsing
        // (сетка показывает double в CurrentCulture (ru → «5,3»), ParseD был строго InvariantCulture →
        // «5,3» не парсился и поле молча сбрасывалось в дефолт: K0 → 0, XMax → 1).
        private static double ParseD(object v, double def) => NumberParsing.Parse(v, def);

        private void Save()
        {
            _grid.EndEdit();
            _reactor.ReactorModel = _modelCombo.SelectedIndex == 1 ? "PFR" : "CSTR";
            _reactor.ReactorSteps = (int)_stepsNum.Value;
            _reactor.Reactions.Clear();
            int maxC = ComponentLibrary.MaxComponents;
            var compNames = Enumerable.Range(0, Math.Min(maxC, ComponentLibrary.Items.Count))
                .Select(i => ComponentLibrary.NameAt(i)).ToArray();

            for (int i = 0; i < 8; i++)
            {
                string from = _grid.Rows[i].Cells["FromCombo"].Value?.ToString();
                string to = _grid.Rows[i].Cells["ToCombo"].Value?.ToString();
                string eq = _grid.Rows[i].Cells["Eq"].Value?.ToString() ?? "0";
                // v2.3-w17 (п.122 остаток, скрины Димы 18.11): нормализация десятичной запятой в
                // X-уравнении — «0,05» сохраняется как 0.05 (без вызовов функций; в вызовах запятая —
                // разделитель аргументов, их не трогаем).
                if (!string.IsNullOrWhiteSpace(eq) && !eq.Contains("("))
                    eq = eq.Trim().Replace(',', '.');
                double xMax = ParseD(_grid.Rows[i].Cells["XMax"].Value, 1.0);
                double nuFrom = ParseD(_grid.Rows[i].Cells["NuFrom"].Value, 1.0);
                double nuTo = ParseD(_grid.Rows[i].Cells["NuTo"].Value, 1.0);
                double arrA = ParseD(_grid.Rows[i].Cells["ArrA"].Value, 0.0);
                double ea = ParseD(_grid.Rows[i].Cells["Ea"].Value, 0.0);
                double order = ParseD(_grid.Rows[i].Cells["Order"].Value, 1.0);
                double dh = ParseD(_grid.Rows[i].Cells["DHr"].Value, 0.0);
                double ratePerHour = ParseD(_grid.Rows[i].Cells["RatePerHour"].Value, 0.0); // v58.9.90

                bool isArrenius = arrA > 0 && ea > 0;
                bool isEq = !string.IsNullOrWhiteSpace(eq);
                bool isRate90 = ratePerHour > 0; // v58.9.90
                if (!isArrenius && !isEq && !isRate90) continue;

                int fIdx = Array.IndexOf(compNames, from);
                int tIdx = Array.IndexOf(compNames, to);
                if (fIdx < 0 && isEq) fIdx = 0; // w12 (f1): строка с X без выбранных A/B — прежний дефолт 0→1
                if (tIdx < 0 && isEq) tIdx = Math.Min(1, compNames.Length - 1);
                if (fIdx < 0 || tIdx < 0 || (fIdx == tIdx && !isArrenius)) continue;
                if (string.IsNullOrWhiteSpace(from) || string.IsNullOrWhiteSpace(to))
                    SessionLog.Write($"Реактор «{_reactor.Name}»: строка {i + 1} сохранена с компонентами по умолчанию (0→1) — «Исх. компонент (A)»/«Продукт (B)» не выбраны.");

                _reactor.Reactions.Add(new ReactorReaction
                {
                    FromIndex = fIdx,
                    ToIndex = tIdx,
                    Equation = eq,
                    XMax = Math.Max(0, Math.Min(1, xMax)),
                    RatePerHour = Math.Max(0.0, ratePerHour), // v58.9.90
                    NuFrom = Math.Max(0.0, nuFrom),
                    NuTo = Math.Max(0.0, nuTo),
                    ArrA = Math.Max(0.0, arrA),
                    Ea = Math.Max(0.0, ea),
                    Order = (order <= 0 ? 1.0 : Math.Min(3.0, order)),
                    DHr = dh
                });
            }

            // v53.1 (замечание технолога): «Сохранить» обязано оставить след в журнале —
            // и в LOG_miss.txt, и в панели журнала программы (через GuiSink из MainForm).
            int savedRx = _reactor.Reactions.Count;
            SessionLog.UserAction($"Реактор «{_reactor.Name}»: нажато «Сохранить» — валидных реакций {savedRx}" +
                (savedRx == 0 ? "; реакции не заполнены — конверсии не будет." : "."));
            if (savedRx == 0)
            {
                MessageBox.Show(this,
                    "Реакции не заданы: заполните строки сетки — «Исх. компонент (A)» → «Продукт (B)» и " +
                    "либо уравнение X, либо k₀ и Ea (режим Аррениуса).\n" +
                    "Состав исходного продукта и продуктовый состав вводятся в окне «Состав» — " +
                    "конверсию они не задают: без строк реакций реактор пропускает поток без превращения.",
                    "BUDcad 2.2 — Реактор", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }
    }
}
// ==============================================================================



