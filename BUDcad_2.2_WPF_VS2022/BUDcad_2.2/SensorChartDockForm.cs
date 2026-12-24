

// Доковое окно графиков датчиков: история по тикам, до 4 кривых.
// ============================================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace TechScheme
{
    public class SensorChartDockForm : Form
    {
        private readonly CanvasControl _canvas;
        private readonly FlowLayoutPanel _flowPanel;
        private readonly List<ChartEntry> _entries = new List<ChartEntry>();

        private sealed class ChartEntry
        {
            public Panel Panel;
            public ScottPlot.WinForms.FormsPlot Plot;
            public ComboBox Combo;
        }

        public SensorChartDockForm(CanvasControl canvas)
        {
            _canvas = canvas;
            Text = "Графики датчиков (ScottPlot)";
            FormBorderStyle = FormBorderStyle.SizableToolWindow;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.FromArgb(25, 28, 35);
            ForeColor = Color.White;
            MinimumSize = new Size(420, 420);
            Width = 460;

            // P3 UI-ревизии: фабрика FormKit (кнопки-иконки «PNG»/«✕» — элементы панели, не тронуты)
            var btnAdd = FormKit.PrimaryButton("+ Добавить график", 0, 0);
            btnAdd.Dock = DockStyle.Top;
            btnAdd.Height = 40;
            btnAdd.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
            btnAdd.Cursor = Cursors.Hand;
            btnAdd.Click += (s, e) => AddNewChart();

            // v26 (запрос технолога, ТС-31): явная кнопка закрытия окна графиков
            var btnCloseAll = FormKit.DangerButton("Закрыть окно", 0, 0);
            btnCloseAll.Dock = DockStyle.Top;
            btnCloseAll.Height = 34;
            btnCloseAll.Font = new Font("Segoe UI", 9.75f);
            btnCloseAll.Cursor = Cursors.Hand;
            btnCloseAll.Click += (s, e) => Close();

            _flowPanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoScroll = true,
                Padding = new Padding(5)
            };

            Controls.Add(_flowPanel);
            Controls.Add(btnCloseAll);
            Controls.Add(btnAdd);
        }

        private void AddNewChart()
        {
            var sensors = _canvas.Objects.Where(o => o.Kind == ObjectKind.Sensor).ToList();
            if (sensors.Count == 0) { MessageBox.Show("На схеме нет датчиков."); return; }

            var chartPanel = new Panel
            {
                Width = _flowPanel.ClientSize.Width - 15,
                Height = 300,
                BackColor = Color.FromArgb(35, 38, 45),
                Margin = new Padding(0, 0, 0, 10),
                BorderStyle = BorderStyle.FixedSingle
            };

            var cmbSensor = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Location = new Point(5, 5),
                Width = chartPanel.Width - 40,
                BackColor = Color.FromArgb(50, 55, 65),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            foreach (var s in sensors) cmbSensor.Items.Add(s.Name);
            if (cmbSensor.Items.Count > 0) cmbSensor.SelectedIndex = 0;
            cmbSensor.SelectedIndexChanged += (s, e) => RedrawEntry(chartPanel);

            // v25: кнопка экспорта текущего графика в PNG
            var btnPng = new Button
            {
                Text = "PNG",
                Location = new Point(chartPanel.Width - 64, 3),
                Width = 32,
                Height = 24,
                FlatStyle = FlatStyle.Flat,
                ForeColor = Color.LightGray,
                BackColor = Color.Transparent
            };
            var tipPng = new ToolTip();
            tipPng.SetToolTip(btnPng, "Сохранить текущий график в PNG-файл (кнопка «PNG» в правом верхнем углу каждой панели графика)");
            btnPng.FlatAppearance.BorderSize = 0;
            btnPng.Click += (s, e) =>
            {
                var entry = _entries.FirstOrDefault(x => x.Panel == chartPanel);
                if (entry?.Plot == null || entry.Plot.IsDisposed) return;
                using (var dlg = new SaveFileDialog { Filter = "PNG (*.png)|*.png", FileName = (entry.Combo.SelectedItem?.ToString() ?? "график") + ".png" })
                {
                    if (ThemeManager.ShowDialogFade(dlg, this) != DialogResult.OK) return;
                    try
                    {
                        entry.Plot.Plot.SavePng(dlg.FileName, Math.Max(600, chartPanel.Width), Math.Max(400, chartPanel.Height));
                        MessageBox.Show("График сохранён:\n" + dlg.FileName, "BUDcad 2.2", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show("Не удалось сохранить PNG:\n" + ex.Message, "BUDcad 2.2", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                }
            };

            var btnClose = new Button
            {
                Text = "✕",
                Location = new Point(chartPanel.Width - 30, 3),
                Width = 24,
                Height = 24,
                FlatStyle = FlatStyle.Flat,
                ForeColor = Color.LightGray,
                BackColor = Color.Transparent
            };
            btnClose.FlatAppearance.BorderSize = 0;
            btnClose.Click += (s, e) =>
            {
                var entry = _entries.FirstOrDefault(x => x.Panel == chartPanel);
                if (entry != null) _entries.Remove(entry);
                _flowPanel.Controls.Remove(chartPanel);
                chartPanel.Dispose();
            };

            var plotPanel = new Panel
            {
                Location = new Point(5, 35),
                Width = chartPanel.Width - 10,
                Height = chartPanel.Height - 40,
                BackColor = Color.FromArgb(25, 28, 35)
            };

            chartPanel.Controls.Add(cmbSensor);
            chartPanel.Controls.Add(btnPng);
            chartPanel.Controls.Add(btnClose);
            chartPanel.Controls.Add(plotPanel);

            _flowPanel.Controls.Add(chartPanel);

            // ScottPlot: строим график после добавления панели (нужны размеры)
            var entry2 = new ChartEntry { Panel = chartPanel, Combo = cmbSensor };
            _entries.Add(entry2);
            RedrawEntry(chartPanel);
        }

        private void RedrawEntry(Panel chartPanel)
        {
            var entry = _entries.FirstOrDefault(x => x.Panel == chartPanel);
            if (entry == null) return;
            var holder = entry.Panel.Controls.OfType<Panel>().FirstOrDefault();
            if (holder == null) return;
            string sensorName = entry.Combo.SelectedItem?.ToString();
            if (string.IsNullOrEmpty(sensorName)) return;
            var sensor = _canvas.Objects.FirstOrDefault(o => o.Name == sensorName);

            var old = holder.Controls.OfType<ScottPlot.WinForms.FormsPlot>().FirstOrDefault();
            old?.Dispose();
            holder.Controls.Clear();

            var fp = new ScottPlot.WinForms.FormsPlot { Dock = DockStyle.Fill, BackColor = Color.FromArgb(25, 28, 35) };
            ApplyDarkTheme(fp);

            if (sensor?.SensorHistory == null || sensor.SensorHistory.Count == 0)
            {
                fp.Plot.Title(sensorName + " — нет данных");
                holder.Controls.Add(fp);
                entry.Plot = fp; 
                fp.Refresh();
                return;
            }

            double[] ys = sensor.SensorHistory.ToArray();
            // v24: сглаживание отображения — сырой ряд тонкой приглушённой линией,
            // EMA (α = 0.15) жирной. Изменения читаются, высокочастотные «волны» стационара
            // не выпячиваются; сырые данные в истории не изменяются.
            var ema = Smoothed(ys);
            var rawSig = fp.Plot.Add.Signal(ys, 1.0);
            rawSig.Color = new ScottPlot.Color(70, 135, 128);
            rawSig.LineWidth = 1;
            var sig = fp.Plot.Add.Signal(ema, 1.0);
            sig.Color = new ScottPlot.Color(0, 170, 150);
            sig.LineWidth = 2;
            fp.Plot.Axes.SetLimitsX(0, Math.Max(10, ys.Length));
            SetSmartYLimits(fp, ema);
            fp.Plot.Title(sensorName);
            fp.Plot.XLabel("время, с");
            fp.Plot.YLabel(sensor.SensorType.ToString());
            holder.Controls.Add(fp);
            entry.Plot = fp; 
            fp.Refresh();
        }

        /// <summary>
        /// v24: экспоненциальное скользящее среднее (α = 0.15) — «дыхание» стационара
        /// сглаживается, тренд и переходные процессы остаются читаемыми.
        /// </summary>
        private static double[] Smoothed(double[] ys)
        {
            if (ys == null || ys.Length == 0) return Array.Empty<double>();
            var ema = new double[ys.Length];
            const double alpha = 0.15;
            ema[0] = ys[0];
            for (int i = 1; i < ys.Length; i++)
                ema[i] = ema[i - 1] + alpha * (ys[i] - ema[i - 1]);
            return ema;
        }

        /// <summary>
        /// v24: умная шкала OY. Диапазон — по перцентилям [2%..98%] сглаженного ряда
        /// с подушкой 15%: редкие пики больше не растягивают шкалу, а рабочая «волна»
        /// остаётся заметной. Вырожденный случай (постоянное значение) — окно ±1.
        /// </summary>
        private static void SetSmartYLimits(ScottPlot.WinForms.FormsPlot fp, double[] ema)
        {
            if (ema == null || ema.Length == 0) { fp.Plot.Axes.AutoScale(); return; }
            var sorted = ema.OrderBy(x => x).ToArray();
            double lo = sorted[Math.Max(0, (int)(sorted.Length * 0.02))];
            double hi = sorted[Math.Min(sorted.Length - 1, (int)(sorted.Length * 0.98))];
            // v29 (замечание оператора): минимальный размах шкалы — 5% от абсолютного уровня,
            // иначе шум датчика выглядит «пилой» на всю высоту. Возле нуля шкалой остаётся
            // сам разброс данных.
            double span0 = hi - lo;
            double level0 = Math.Max(Math.Abs(lo), Math.Abs(hi));
            double minSpan0 = level0 > 1e-9 ? 0.05 * level0 : 0.0;
            if (minSpan0 > span0)
            {
                double mid0 = (lo + hi) / 2.0;
                lo = mid0 - minSpan0 / 2.0;
                hi = mid0 + minSpan0 / 2.0;
            }
            if (hi - lo < 1e-12) { lo -= 1.0; hi += 1.0; }
            double pad = (hi - lo) * 0.15;
            fp.Plot.Axes.SetLimitsY(lo - pad, hi + pad);
        }

        private static void ApplyDarkTheme(ScottPlot.WinForms.FormsPlot fp)
        {
            fp.Plot.FigureBackground.Color = new ScottPlot.Color(25, 28, 35);
            fp.Plot.DataBackground.Color = new ScottPlot.Color(30, 34, 42);
            fp.Plot.Axes.Color(new ScottPlot.Color(200, 210, 220));
            fp.Plot.Grid.MajorLineColor = new ScottPlot.Color(60, 70, 80);
        }

        public void RefreshCharts()
        {
            foreach (var entry in _entries)
            {
                if (entry.Plot == null || entry.Plot.IsDisposed) RedrawEntry(entry.Panel);
                else
                {
                    // Быстрый путь: обновить данные без пересоздания контрола
                    string sensorName = entry.Combo.SelectedItem?.ToString();
                    var sensor = _canvas.Objects.FirstOrDefault(o => o.Name == sensorName);
                    if (sensor?.SensorHistory == null || sensor.SensorHistory.Count == 0) continue;
                    entry.Plot.Plot.Clear();
                    double[] ys = sensor.SensorHistory.ToArray();
                    // v24: как в RedrawEntry — сырой ряд + EMA, умная шкала OY
                    var ema = Smoothed(ys);
                    var rawSig = entry.Plot.Plot.Add.Signal(ys, 1.0);
                    rawSig.Color = new ScottPlot.Color(70, 135, 128);
                    rawSig.LineWidth = 1;
                    var sig = entry.Plot.Plot.Add.Signal(ema, 1.0);
                    sig.Color = new ScottPlot.Color(0, 170, 150);
                    sig.LineWidth = 2;
                    entry.Plot.Plot.Axes.SetLimitsX(0, Math.Max(10, ys.Length));
                    SetSmartYLimits(entry.Plot, ema);
                    entry.Plot.Refresh();
                }
            }
        }
    }
}
// ==============================================================================



