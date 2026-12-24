

// Редактор печи: топливо, КПД, потоки (снапшот + откат при «Отмене», ревью v17).
// ============================================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace TechScheme
{
    public class FurnaceEditorForm : Form
    {
        private readonly SceneObject _furnace;
        private readonly Panel _canvas;
        private readonly ListBox _flowList;
        private readonly Panel _propPanel;
        private readonly CheckBox _chkFuelGas, _chkSelfAspirating;
        private readonly NumericUpDown _numEfficiency, _numTau80;
        private readonly NumericUpDown _numFuelFlow;
        private readonly NumericUpDown _numFuelZeta18; // v2.3-w18 (127а): ζ горелки
        private ToolTip _fuelTip;

        private FurnaceFlow _selectedFlow;
        private NumericUpDown _numConvArea, _numRadArea, _numDia;
        private CheckBox _chkConv, _chkRad;

        private static readonly Color BgColor = Color.FromArgb(30, 33, 40);
        private static readonly Color PanelColor = Color.FromArgb(40, 44, 52);
        private static readonly Color TextColor = Color.FromArgb(230, 235, 240);
        private static readonly Color AccentColor = Color.FromArgb(0, 170, 150);

        private FurnaceConfig _backupConfig;
        private List<Nozzle> _backupNozzles;
        private bool _nozzlesWereNull;
        private bool _applied;

        public FurnaceEditorForm(SceneObject furnace)
        {
            _furnace = furnace;
            // Работа с копией (ревью v17 У1.4): снимок делаем ДО любых правок; закрытие без
            // «Сохранить» восстанавливает и конфигурацию, и штуцера (OnFormClosed).
            _furnace.FurnaceConfig = _furnace.FurnaceConfig ?? new FurnaceConfig();
            _backupConfig = _furnace.FurnaceConfig.Clone();
            _nozzlesWereNull = _furnace.Nozzles == null;
            // v23 (согласованный микро-патч): элементы-«null» в повреждённом списке не попадают в снимок —
            // откат не восстанавливает их как null.
            _backupNozzles = _furnace.Nozzles?.Where(n => n != null).Select(n => n.Clone()).ToList();
            _furnace.EnsureDefaultNozzles();

            Text = $"BUDcad 2.2 — Конструктор печи: {furnace.Name}";
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(1050, 700);
            Font = new Font("Segoe UI", 9.75f);
            BackColor = BgColor;
            ForeColor = TextColor;

            var topPanel = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 44, Padding = new Padding(8), BackColor = PanelColor };
            _chkFuelGas = new CheckBox { Text = "Подавать топливный газ", Checked = _furnace.FurnaceConfig.HasFuelGas, AutoSize = true, ForeColor = TextColor, Margin = new Padding(8, 8, 20, 0) };
            _chkSelfAspirating = new CheckBox { Text = "Самоподсасывающие горелки", Checked = _furnace.FurnaceConfig.UseSelfAspiratingBurners, AutoSize = true, ForeColor = TextColor, Margin = new Padding(8, 8, 20, 0) };
            var lblEff = new Label { Text = "КПД печи, %:", AutoSize = true, ForeColor = TextColor, Margin = new Padding(20, 10, 4, 0) };
            _numEfficiency = new NumericUpDown { Width = 70, Minimum = 30, Maximum = 99, Value = (decimal)(_furnace.FurnaceConfig.Efficiency * 100), Margin = new Padding(0, 6, 0, 0), BackColor = BgColor, ForeColor = TextColor, BorderStyle = BorderStyle.FixedSingle };
            var lblFuelFlow = new Label { Text = "Топливо внутр., нм³/ч (0 = внешняя линия):", AutoSize = true, ForeColor = TextColor, Margin = new Padding(16, 10, 4, 0) };
            _numFuelFlow = new NumericUpDown { Width = 90, Minimum = 0, Maximum = 100000, DecimalPlaces = 1, Value = (decimal)Math.Max(0, _furnace.FurnaceConfig.FuelFlowNm3h), Margin = new Padding(0, 6, 0, 0), BackColor = BgColor, ForeColor = TextColor, BorderStyle = BorderStyle.FixedSingle };
            var lblZeta18 = new Label { Text = "ζ горелки (0 = как раньше):", AutoSize = true, ForeColor = TextColor, Margin = new Padding(16, 10, 4, 0) }; // v2.3-w18 (127а)
            _numFuelZeta18 = new NumericUpDown { Width = 80, Minimum = 0, Maximum = 100000, DecimalPlaces = 0, Value = (decimal)Math.Max(0, _furnace.FurnaceConfig.FuelNozzleZeta), Margin = new Padding(0, 6, 0, 0), BackColor = BgColor, ForeColor = TextColor, BorderStyle = BorderStyle.FixedSingle };
            var lblTau80 = new Label { Text = "Инерция змеевика τ, с:", AutoSize = true, ForeColor = TextColor, Margin = new Padding(16, 10, 4, 0) };
            _numTau80 = new NumericUpDown { Width = 70, Minimum = 1, Maximum = 120, DecimalPlaces = 1, Value = (decimal)Math.Max(1, Math.Min(120, _furnace.FurnaceTauSeconds)), Margin = new Padding(0, 6, 0, 0), BackColor = BgColor, ForeColor = TextColor, BorderStyle = BorderStyle.FixedSingle };
            topPanel.Controls.AddRange(new Control[] { _chkFuelGas, _chkSelfAspirating, lblEff, _numEfficiency, lblFuelFlow, _numFuelFlow, lblZeta18, _numFuelZeta18, lblTau80, _numTau80 });
            // Пользователю должно быть видно, когда печь горит (ревью 4.1)
            _fuelTip = new ToolTip();
            _fuelTip.SetToolTip(_chkFuelGas, "Печь горит, если: (1) к топливному штуцеру подключена линия с горючим составом, ИЛИ (2) включена галочка и задан внутренний расход > 0. Иначе HasCombustion = false и зоны NTU не греют.");
            _fuelTip.SetToolTip(lblFuelFlow, "Внутренняя подача работает только с галочкой «Подавать топливный газ». Без линии и без галочки печь не горит.");

            var leftPanel = new Panel { Dock = DockStyle.Left, Width = 220, Padding = new Padding(8), BackColor = PanelColor };
            var lblFlows = FormKit.SectionHeader("Технологические потоки", 220, true, null, dark: true); // P2 UI-ревизии
            _flowList = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, Font = new Font("Consolas", 9.75f), BackColor = BgColor, ForeColor = TextColor, BorderStyle = BorderStyle.FixedSingle };
            _flowList.SelectedIndexChanged += (s, e) => SelectFlow();

            var flowBtns = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 70, FlowDirection = FlowDirection.TopDown, Padding = new Padding(0, 4, 0, 0) };
            // P2 UI-ревизии: фабрики FormKit (primary/danger)
            var btnAddFlow = FormKit.PrimaryButton("Добавить поток", 0, 0);
            btnAddFlow.Click += (s, e) => AddFlow();
            var btnDelFlow = FormKit.DangerButton("Удалить поток", 0, 0);
            btnDelFlow.Click += (s, e) => DeleteFlow();
            flowBtns.Controls.Add(btnAddFlow); flowBtns.Controls.Add(btnDelFlow);

            leftPanel.Controls.Add(_flowList);
            leftPanel.Controls.Add(flowBtns);
            leftPanel.Controls.Add(lblFlows);

            _propPanel = new Panel { Dock = DockStyle.Right, Width = 280, Padding = new Padding(12), BackColor = PanelColor };

            _canvas = new Panel { Dock = DockStyle.Fill, BackColor = BgColor };
            _canvas.Paint += OnCanvasPaint;

            var bottomPanel = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 46, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(8), BackColor = PanelColor };
            // «Сохранить» = применить и закрыть: DialogResult.OK на кнопке закрывает модальную форму,
            // поэтому сценарий «сохранил и закрыл крестиком, ожидая отмены» невозможен (ревью v18 У1.2).
            var ok = FormKit.PrimaryButton("Сохранить", 0, 0);
            ok.DialogResult = DialogResult.OK;
            ok.Click += (s, e) => Save();
            var cancel = FormKit.NeutralButton("Отмена", 0, 0);
            cancel.DialogResult = DialogResult.Cancel;
            bottomPanel.Controls.Add(ok); bottomPanel.Controls.Add(cancel);

            Controls.Add(_canvas);
            Controls.Add(leftPanel);
            Controls.Add(_propPanel);
            Controls.Add(topPanel);
            Controls.Add(bottomPanel);

            AcceptButton = ok; CancelButton = cancel;

            RefreshFlowList();
        }

        private void RefreshFlowList()
        {
            _flowList.Items.Clear();
            foreach (var flow in _furnace.FurnaceConfig.Flows)
                _flowList.Items.Add(flow.Name);
            if (_flowList.Items.Count > 0) _flowList.SelectedIndex = 0;
            else _selectedFlow = null;
            _propPanel.Controls.Clear();
            _canvas.Invalidate();
        }

        private void SelectFlow()
        {
            if (_flowList.SelectedIndex < 0 || _flowList.SelectedIndex >= _furnace.FurnaceConfig.Flows.Count) { _selectedFlow = null; _propPanel.Controls.Clear(); return; }
            _selectedFlow = _furnace.FurnaceConfig.Flows[_flowList.SelectedIndex];
            BuildPropPanel();
            _canvas.Invalidate();
        }

        private void BuildPropPanel()
        {
            _propPanel.Controls.Clear();
            if (_selectedFlow == null) return;

            int y = 12;
            _propPanel.Controls.Add(new Label { Text = _selectedFlow.Name, Font = new Font("Segoe UI Semibold", 11f), ForeColor = TextColor, Location = new Point(12, y), AutoSize = true });
            y += 30;

            _chkConv = new CheckBox { Text = "Через конвекцию", Checked = _selectedFlow.ThroughConvection, Location = new Point(12, y), AutoSize = true, ForeColor = TextColor };
            _propPanel.Controls.Add(_chkConv); y += 26;

            _chkRad = new CheckBox { Text = "Через радиацию", Checked = _selectedFlow.ThroughRadiation, Location = new Point(12, y), AutoSize = true, ForeColor = TextColor };
            _propPanel.Controls.Add(_chkRad); y += 30;

            _propPanel.Controls.Add(FormKit.Label("Площадь конвекции, м²:", 12, y, 170)); // P2 UI-ревизии
            y += 20;
            _numConvArea = new NumericUpDown { Location = new Point(12, y), Width = 220, DecimalPlaces = 1, Minimum = 0, Maximum = 5000, Value = (decimal)_selectedFlow.ConvectionArea, BackColor = BgColor, ForeColor = TextColor, BorderStyle = BorderStyle.FixedSingle };
            _propPanel.Controls.Add(_numConvArea); y += 30;

            _propPanel.Controls.Add(FormKit.Label("Площадь радиации, м²:", 12, y, 170)); // P2 UI-ревизии
            y += 20;
            _numRadArea = new NumericUpDown { Location = new Point(12, y), Width = 220, DecimalPlaces = 1, Minimum = 0, Maximum = 5000, Value = (decimal)_selectedFlow.RadiationArea, BackColor = BgColor, ForeColor = TextColor, BorderStyle = BorderStyle.FixedSingle };
            _propPanel.Controls.Add(_numRadArea); y += 30;

            _propPanel.Controls.Add(FormKit.Label("Диаметр трубы, м:", 12, y, 170)); // P2 UI-ревизии
            y += 20;
            _numDia = new NumericUpDown { Location = new Point(12, y), Width = 220, DecimalPlaces = 3, Minimum = 0.01m, Maximum = 1, Increment = 0.01m, Value = (decimal)_selectedFlow.CoilDiameter, BackColor = BgColor, ForeColor = TextColor, BorderStyle = BorderStyle.FixedSingle };
            _propPanel.Controls.Add(_numDia); y += 40;

            var btnApply = FormKit.PrimaryButton("Применить", 12, y); // P2 UI-ревизии
            btnApply.Click += (s, e) => {
                _selectedFlow.ThroughConvection = _chkConv.Checked;
                _selectedFlow.ThroughRadiation = _chkRad.Checked;
                _selectedFlow.ConvectionArea = (double)_numConvArea.Value;
                _selectedFlow.RadiationArea = (double)_numRadArea.Value;
                _selectedFlow.CoilDiameter = (double)_numDia.Value;
                _canvas.Invalidate();
            };
            _propPanel.Controls.Add(btnApply);
        }

        private void AddFlow()
        {
            if (_furnace.FurnaceConfig.Flows.Count >= FurnaceConfig.MaxFlows)
            {
                Toast.Show(this, $"Максимум {FurnaceConfig.MaxFlows} потоков.");
                return;
            }
            int n = _furnace.FurnaceConfig.Flows.Count + 1;
            _furnace.FurnaceConfig.Flows.Add(new FurnaceFlow { Name = "Поток-" + n });
            RefreshFlowList();
            _flowList.SelectedIndex = _flowList.Items.Count - 1;
        }

        private void DeleteFlow()
        {
            if (_selectedFlow == null) return;
            if (MessageBox.Show(this, "Удалить поток " + _selectedFlow.Name + "?", "BUDcad 2.2", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            {
                _furnace.FurnaceConfig.Flows.Remove(_selectedFlow);
                _selectedFlow = null;
                RefreshFlowList();
            }
        }

        private Color GetFlowColor(int idx)
        {
            Color[] palette = {
                Color.FromArgb(220, 60, 60), Color.FromArgb(50, 120, 220), Color.FromArgb(60, 170, 80),
                Color.FromArgb(200, 130, 30), Color.FromArgb(150, 60, 180), Color.FromArgb(0, 160, 160),
                Color.FromArgb(180, 90, 120), Color.FromArgb(100, 100, 100),
            };
            return palette[idx % palette.Length];
        }

        private void OnCanvasPaint(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BgColor);

            int w = _canvas.ClientSize.Width, h = _canvas.ClientSize.Height;
            int marginX = 90, marginY = 40;
            int fw = w - 2 * marginX, fh = h - 2 * marginY;

            int transferH = 40;
            int convH = (fh - transferH) / 2;
            int radH = fh - transferH - convH;

            var convRect = new Rectangle(marginX, marginY, fw, convH);
            var transferRect = new Rectangle(marginX, marginY + convH, fw, transferH);
            var radRect = new Rectangle(marginX, marginY + convH + transferH, fw, radH);

            using (var b = new LinearGradientBrush(convRect, Color.FromArgb(45, 50, 60), Color.FromArgb(35, 40, 48), LinearGradientMode.Vertical))
                g.FillRectangle(b, convRect);
            using (var pen = new Pen(Color.FromArgb(80, 90, 100), 2f))
                g.DrawRectangle(pen, convRect);
            g.DrawString("КОНВЕКЦИЯ (~400°C)", new Font("Segoe UI", 10, FontStyle.Bold), Brushes.LightSlateGray, convRect.X + 10, convRect.Y + 8);

            using (var b = new LinearGradientBrush(radRect, Color.FromArgb(60, 40, 35), Color.FromArgb(45, 30, 25), LinearGradientMode.Vertical))
                g.FillRectangle(b, radRect);
            using (var pen = new Pen(Color.FromArgb(120, 80, 60), 2f))
                g.DrawRectangle(pen, radRect);
            g.DrawString("РАДИАЦИЯ (~900°C)", new Font("Segoe UI", 10, FontStyle.Bold), Brushes.DarkOrange, radRect.X + 10, radRect.Y + 8);

            using (var pen = new Pen(Color.FromArgb(150, 150, 150), 1.5f) { DashStyle = DashStyle.Dash })
                g.DrawRectangle(pen, transferRect);
            g.DrawString("ЗОНА ПЕРЕВАЛА", new Font("Segoe UI", 8, FontStyle.Bold), Brushes.Gray, transferRect.X + 10, transferRect.Y + 5);

            for (int i = 0; i < 4; i++)
            {
                int fx = radRect.X + radRect.Width / 5 * (i + 1);
                int fy = radRect.Bottom - 12;
                g.FillEllipse(new SolidBrush(Color.FromArgb(255, 100, 40)), fx - 6, fy - 6, 12, 12);
            }

            var flows = _furnace.FurnaceConfig?.Flows ?? new List<FurnaceFlow>();
            int count = flows.Count;
            g.DrawString($"Потоков: {count} / {FurnaceConfig.MaxFlows}", new Font("Segoe UI", 11, FontStyle.Bold), Brushes.White, 15, 12);

            if (count == 0) return;

            for (int i = 0; i < count; i++)
            {
                var flow = flows[i];
                var color = GetFlowColor(i);
                float penWidth = (flow == _selectedFlow) ? 4.5f : 3f;

                float yIn = convRect.Y + 20 + i * 15f;
                float yOut = radRect.Bottom - 20 - i * 15f;

                float yConv = convRect.Y + 50 + i * 15f;
                float yRad = radRect.Y + 50 + i * 15f;
                float yTransfer = transferRect.Y + transferRect.Height / 2;

                var pts = new List<PointF>();
                pts.Add(new PointF(marginX - 40, yIn));
                pts.Add(new PointF(marginX + 20, yIn));

                if (flow.ThroughConvection)
                {
                    pts.Add(new PointF(marginX + 20, yConv));
                    pts.Add(new PointF(convRect.Right - 20, yConv));
                }
                else
                {
                    pts.Add(new PointF(marginX + 20, yTransfer));
                }

                if (flow.ThroughRadiation)
                {
                    if (flow.ThroughConvection)
                    {
                        pts.Add(new PointF(convRect.Right - 20, yTransfer));
                    }

                    pts.Add(new PointF(radRect.Right - 20, yTransfer));
                    pts.Add(new PointF(radRect.Right - 20, yRad));
                    pts.Add(new PointF(radRect.Left + 20, yRad));
                    pts.Add(new PointF(radRect.Left + 20, yOut));
                    pts.Add(new PointF(marginX + fw + 40, yOut));
                }
                else
                {
                    pts.Add(new PointF(convRect.Right - 20, yTransfer));
                    pts.Add(new PointF(radRect.Right - 20, yTransfer));
                    pts.Add(new PointF(radRect.Right - 20, yOut));
                    pts.Add(new PointF(marginX + fw + 40, yOut));
                }

                using (var pen = new Pen(color, penWidth))
                    g.DrawLines(pen, pts.ToArray());

                using (var brush = new SolidBrush(color))
                    g.FillPolygon(brush, new[] { new PointF(marginX + fw + 40, yOut), new PointF(marginX + fw + 30, yOut - 6), new PointF(marginX + fw + 30, yOut + 6) });

                g.DrawString(flow.Name, new Font("Segoe UI", 8, FontStyle.Bold), new SolidBrush(color), marginX + 5, yTransfer - 15);
            }
        }

        private void Save()
        {
            _furnace.FurnaceConfig.HasFuelGas = _chkFuelGas.Checked;
            _furnace.FurnaceConfig.UseSelfAspiratingBurners = _chkSelfAspirating.Checked;
            _furnace.FurnaceConfig.Efficiency = Math.Max(0.1, Math.Min(0.99, (double)_numEfficiency.Value / 100.0));
            _furnace.FurnaceConfig.FuelFlowNm3h = Math.Max(0.0, (double)_numFuelFlow.Value);
            _furnace.FurnaceConfig.FuelNozzleZeta = Math.Max(0.0, (double)_numFuelZeta18.Value); // v2.3-w18 (127а)
            _furnace.FurnaceTauSeconds = Math.Max(1.0, (double)_numTau80.Value); // v55.2 (п.80)

            // Принудительно обновляем штуцера
            _furnace.RefreshFurnaceNozzles();
            _applied = true;
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            _fuelTip?.Dispose();
            if (!_applied)
            {
                _furnace.FurnaceConfig = _backupConfig ?? new FurnaceConfig();
                if (_nozzlesWereNull) _furnace.Nozzles = null;
                else if (_backupNozzles != null) _furnace.Nozzles = _backupNozzles;
            }
        }
    }
}
// ==============================================================================

// ==============================================================================

// ==============================================================================



