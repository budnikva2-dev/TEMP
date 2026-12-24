

// Окно однократного испарения: P/T, состав, результаты (модели: идеальная / PR).
// ============================================================================
using System;
using System.Collections.Generic;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace TechScheme
{
    public class FlashForm : Form
    {
        private readonly SceneObject _obj; private readonly HydraulicResult _hyd;
        private readonly NumericUpDown _pNum, _tNum;
        private readonly ComboBox _modelCombo;
        private readonly DataGridView _grid; private readonly DataTable _table;
        private readonly Label _summary, _warnings; private Button _saveBtnRef;

        public FlashResult Result { get; private set; }
        private static readonly Color Accent = Color.FromArgb(0, 150, 136);

        public FlashForm(SceneObject obj, HydraulicResult hyd)
        {
            _obj = obj; _hyd = hyd;
            Text = "BUDcad 2.2 — Однократное испарение: " + obj.Name;
            StartPosition = FormStartPosition.CenterParent; Size = new Size(760, 660); MinimumSize = new Size(640, 500); Font = new Font("Segoe UI", 9.75f);

            var top = new Panel { Dock = DockStyle.Top, Height = 160 };
            var note = FormKit.Hint("Модель K: идеальная (P_нас/P_сист) или Peng-Robinson (1976). PR точнее при P > 20 бар.", 12, 8, 730, 22, dark: false);

            var hydNode = _hyd?.Nodes.FirstOrDefault(n => n.ObjId == _obj.Id && (n.NozzleId > 0 || n.IsVesselPad)); // v2.3-п1.2
            double defP = hydNode != null && !double.IsNaN(hydNode.Pressure) ? hydNode.Pressure : (_obj.Kind == ObjectKind.TerminalPoint ? _obj.Pressure : 1.0);
            double defT = hydNode != null && !double.IsNaN(hydNode.Temperature) ? hydNode.Temperature : (_obj.Kind == ObjectKind.TerminalPoint ? _obj.Temperature : 20.0);

            var labP = FormKit.Label("P, бар:", 12, 40, dark: false);
            _pNum = new NumericUpDown { Location = new Point(80, 37), Width = 110, DecimalPlaces = 3, Increment = 0.1m, Minimum = 0.001m, Maximum = 500m, Value = (decimal)Math.Max(0.001, defP) };
            var labT = FormKit.Label("T, °C:", 210, 40, dark: false);
            _tNum = new NumericUpDown { Location = new Point(262, 37), Width = 110, DecimalPlaces = 1, Increment = 1m, Minimum = -270m, Maximum = 800m, Value = (decimal)defT };

            var labModel = FormKit.Label("Модель K:", 400, 40, dark: false);
            _modelCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(475, 37), Width = 180 };
            _modelCombo.Items.AddRange(new[] { "Идеальная (P_sat/P)", "Peng-Robinson (1976)" });
            _modelCombo.SelectedIndex = 0;
            _modelCombo.SelectedIndexChanged += (s, e) => UpdateSourceNote();

            string srcNote = (hydNode != null && hydNode.MoleFractions != null) ? "Состав — смешанный поток из гидравлического расчёта (мольные доли)." : (hydNode != null && hydNode.IsBoundary) ? "Состав — заданный состав крайней точки (база: " + BasisTitle(_obj.CompBasis) + ")." : "Состав — из свойств объекта (база: " + BasisTitle(_obj.CompBasis) + ").";
            var srcLab = FormKit.Hint(srcNote, 12, 70, 730, 22, dark: false);
            srcLab.Name = "srcLab";

            var calcBtn = FormKit.PrimaryButton("Рассчитать", 12, 100);
            calcBtn.Cursor = Cursors.Hand; calcBtn.Click += (s, e) => Run();

            var saveBtn = FormKit.NeutralButton("Сохранить для отчёта", 142, 100);
            saveBtn.Cursor = Cursors.Hand; saveBtn.Enabled = false;
            saveBtn.Click += (s, e) => { if (Result != null) DialogResult = DialogResult.OK; }; _saveBtnRef = saveBtn;

            top.Controls.AddRange(new Control[] { note, labP, _pNum, labT, _tNum, labModel, _modelCombo, srcLab, calcBtn, saveBtn });

            _table = new DataTable();
            _table.Columns.Add("Компонент", typeof(string)); _table.Columns.Add("z, мольн. %", typeof(double));
            _table.Columns.Add("K", typeof(double)); _table.Columns.Add("x (жидк), %", typeof(double)); _table.Columns.Add("y (пар), %", typeof(double));

            _grid = new DataGridView { Dock = DockStyle.Fill, DataSource = _table, AllowUserToAddRows = false, ReadOnly = true, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, RowHeadersWidth = 30, BackgroundColor = Color.White, BorderStyle = BorderStyle.None, GridColor = Color.FromArgb(225, 230, 236) };

            var bottom = new Panel { Dock = DockStyle.Bottom, Height = 96 };
            _summary = new Label { Text = "Выберите модель и нажмите «Рассчитать».", Dock = DockStyle.Top, Height = 44, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(10, 4, 4, 0), Font = new Font("Segoe UI Semibold", 9.75f), ForeColor = Color.FromArgb(40, 50, 65) };
            _warnings = new Label { Text = "", Dock = DockStyle.Fill, TextAlign = ContentAlignment.TopLeft, Padding = new Padding(10, 0, 4, 0), ForeColor = Color.FromArgb(190, 95, 30) };
            bottom.Controls.Add(_warnings); bottom.Controls.Add(_summary);

            Controls.Add(_grid); Controls.Add(top); Controls.Add(bottom);
        }

        private void UpdateSourceNote()
        {
            var lab = Controls.Find("srcLab", true).FirstOrDefault() as Label;
            if (lab == null) return;
            if (_modelCombo.SelectedIndex == 1)
                lab.Text = "Peng-Robinson: для компонентов без Tc/Pc/ω будет автоматический fallback на идеальную модель.";
        }

        private static string BasisTitle(CompositionBasis b) => b == CompositionBasis.MassPercent ? "масс. %" : "мольн. %";

        private void Run()
        {
            double p = (double)_pNum.Value; double t = (double)_tNum.Value;
            bool usePR = _modelCombo.SelectedIndex == 1;

            FlashResult fr = null;
            var hydNode = _hyd?.Nodes.FirstOrDefault(n => n.ObjId == _obj.Id && (n.NozzleId > 0 || n.IsVesselPad)); // v2.3-п1.2

            if (usePR)
            {
                double[] frac = new double[ComponentLibrary.MaxComponents];
                if (_obj.Kind != ObjectKind.TerminalPoint && hydNode != null && hydNode.MoleFractions != null)
                {
                    for (int i = 0; i < frac.Length && i < hydNode.MoleFractions.Length; i++) frac[i] = hydNode.MoleFractions[i] * 100.0;
                    fr = FlashEngine.CalculatePR(frac, CompositionBasis.MolePercent, p, t, 1e-9, 100, _obj.Name);
                }
                else
                {
                    for (int i = 0; i < frac.Length && i < _obj.Composition.Count; i++) frac[i] = _obj.Composition[i];
                    fr = FlashEngine.CalculatePR(frac, _obj.CompBasis, p, t, 1e-9, 100, _obj.Name);
                }

                if (fr == null)
                {
                    _summary.Text = "PR EOS невозможен — нет критических параметров у одного или нескольких компонентов. Использована идеальная модель.";
                    _warnings.Text = "Установите Tc/Pc/ω в библиотеке компонентов или выберите «Идеальная».";
                    _saveBtnRef.Enabled = false;
                }
            }
            else
            {
                if (_obj.Kind != ObjectKind.TerminalPoint && hydNode != null && hydNode.MoleFractions != null)
                    fr = FlashEngine.FromMoleFractions(hydNode.MoleFractions, p, t, 1e-9, 100, _obj.Name);
                else
                    fr = FlashEngine.Calculate(_obj, p, t);
                fr.SourceName = _obj.Name;
            }

            if (fr == null || fr.Zmole == null) { Result = null; _summary.Text = "Расчёт невозможен — " + string.Join("; ", fr?.Warnings ?? new List<string>()); _warnings.Text = ""; _saveBtnRef.Enabled = false; return; }
            Result = fr; _table.Rows.Clear();

            if (hydNode != null && !hydNode.IsBoundary && !hydNode.Isolated)
            {
                double qIn = HydraulicEngine.ComputeFeedQ(_hyd, hydNode.Key);
                if (qIn > 1e-9) fr.FeedQ = qIn;
            }

            for (int i = 0; i < fr.Zmole.Length; i++)
            {
                if (fr.Zmole[i] <= 0 && (fr.X[i] <= 0 && fr.Y[i] <= 0)) continue;
                _table.Rows.Add(ComponentLibrary.NameAt(i), Math.Round(fr.Zmole[i] * 100, 3), Math.Round(fr.K[i], 4), Math.Round(fr.X[i] * 100, 3), Math.Round(fr.Y[i] * 100, 3));
            }

            string modelTag = fr.Model == "PR" ? " [Peng-Robinson]" : " [Идеальная]";
            _summary.Text = $"β (доля пара) = {fr.Beta:0.####}   ·   M_пар = {fr.Mvap:0.#} г/моль   ·   M_жидк = {fr.Mliq:0.#} г/моль{modelTag}" + (fr.PhaseNote != "" ? "   ·   " + fr.PhaseNote : "");
            bool anyExtr = fr.Warnings.Any(w => w.Contains("экстраполировано") || w.Contains("нет валидных точек"));
            _warnings.Text = string.Join("; ", fr.Warnings.Take(3));
            _warnings.Font = new Font(_warnings.Font, anyExtr ? FontStyle.Bold : FontStyle.Regular);
            if (anyExtr) _warnings.Text = "⚠ РАСЧЁТ ПО ЭКСТРАПОЛИРОВАННЫМ P_sat — результаты оценочные.\n" + _warnings.Text;
            _saveBtnRef.Enabled = true;
        }
    }
}
// ==============================================================================

// ==============================================================================

// ==============================================================================



