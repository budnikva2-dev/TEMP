

// Сетчатая диаграмма сети теплообменников в ОТДЕЛЬНОМ окне:
//   • зум колесом мыши (якорь под курсором) и кнопками, пан перетаскиванием;
//   • «Во весь экран» (F11), Esc;
//   • сохранение в PDF (CadExporter.SavePdfBitmap, рендер 2×) и в PNG;
//   • подписи рисуются поверх линий ПОСЛЕ всей сцены, с плашками и измерением
//     ширины — надписи не налетают на значки аппаратов и линии.
// ==============================================================================
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TechScheme
{
    public class PinchGridWindow : Form
    {
        private readonly PinchDesign _design;
        private readonly PinchResult _result;

        private float _zoom = 1.0f;
        private int _panX, _panY;
        private Point _panStart;
        private bool _panning;
        private bool _full;

        private Panel _panel;
        private Label _lblZoom;

        // Сп1 (TASK_6): константы полос/полей, подписи и шрифты окна переехали в
        // HenLayout/HenViewOptions/HenTextMetrics — окно держит только кэш модели сетчатой.
        private readonly HenLayoutModel _layout;

        public PinchGridWindow(PinchDesign design, PinchResult result)
        {
            _design = design; _result = result;
            _layout = HenLayoutBuilder.Build(design, result);   // Сп1: модель — один раз, не в Paint
            Text = "BUDcad 2.2 — Сетчатая диаграмма сети теплообменников";
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(1180, 720);
            MinimumSize = new Size(760, 520);
            BackColor = Color.FromArgb(24, 27, 34);
            KeyPreview = true;
            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.F11) ToggleFull();
                else if (e.KeyCode == Keys.Escape && _full) { _full = false; WindowState = FormWindowState.Normal; }
                else if (e.KeyCode == Keys.Escape) Close();
                else if (e.KeyCode == Keys.Oemplus || e.KeyCode == Keys.Add) SetZoom(_zoom * 1.2f, Width / 2f, Height / 2f);
                else if (e.KeyCode == Keys.OemMinus || e.KeyCode == Keys.Subtract) SetZoom(_zoom / 1.2f, Width / 2f, Height / 2f);
            };

            var top = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.LeftToRight,
                Padding = new Padding(8, 6, 8, 2), BackColor = Color.FromArgb(40, 44, 52)
            };
            top.Controls.Add(Btn("−", () => SetZoom(_zoom / 1.2f, Width / 2f, Height / 2f), 30));
            top.Controls.Add(Btn("+", () => SetZoom(_zoom * 1.2f, Width / 2f, Height / 2f), 30));
            _lblZoom = new Label { Text = " 100%", AutoSize = true, ForeColor = Color.FromArgb(230, 235, 240), Margin = new Padding(2, 10, 8, 0), Font = new Font("Consolas", 10f) };
            top.Controls.Add(_lblZoom);
            top.Controls.Add(Btn("100%", () => SetZoom(1.0f, Width / 2f, Height / 2f), 52));
            top.Controls.Add(Btn("Во весь экран (F11)", ToggleFull, 150));
            top.Controls.Add(Btn("Сохранить PDF…", () => SaveImage(true), 140));
            top.Controls.Add(Btn("Сохранить PNG…", () => SaveImage(false), 140));
            top.Controls.Add(new Label
            {
                Text = "Колесо — зум, перетаскивание — пан",
                AutoSize = true, ForeColor = Color.FromArgb(150, 160, 175), Margin = new Padding(10, 12, 4, 0)
            });

            _panel = new Panel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(24, 27, 34) };
            _panel.Paint += OnPaint;
            _panel.Resize += (s, e) => _panel.Invalidate();
            _panel.MouseWheel += (s, e) => SetZoom(_zoom * (e.Delta > 0 ? 1.15f : 1 / 1.15f), e.X, e.Y);
            _panel.MouseDown += (s, e) => { if (e.Button == MouseButtons.Left) { _panning = true; _panStart = e.Location; } };
            _panel.MouseMove += (s, e) =>
            {
                if (!_panning) return;
                _panX -= e.X - _panStart.X; _panY -= e.Y - _panStart.Y;
                _panStart = e.Location; _panel.Invalidate();
            };
            _panel.MouseUp += (s, e) => _panning = false;
            _panel.Cursor = Cursors.SizeAll;

            Controls.Add(_panel);
            Controls.Add(top);
        }

        private Button Btn(string text, Action onClick, int width)
        {
            var b = new Button
            {
                Text = text, Width = width, Height = 30, FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(0, 150, 136), ForeColor = Color.White,
                Margin = new Padding(2, 4, 4, 0)
            };
            b.FlatAppearance.BorderSize = 0;
            b.Click += (s, e) => onClick();
            return b;
        }

        private void ToggleFull()
        {
            _full = !_full;
            WindowState = _full ? FormWindowState.Maximized : FormWindowState.Normal;
        }

        // Сп1: зум с якорем под курсором — через единую трансформу (HenTransforms).
        // Формулы перенесены из r42 1:1: якорь — мировая точка под курсором,
        // диапазон 0,3–3,5, округление пана, подпись процентов, инвалидация панели.
        private void SetZoom(float z, float cx, float cy)
        {
            var rect = _panel.ClientRectangle;
            var o = HenViewOptions.Default;
            var t = HenTransforms.Window(_layout, rect, o, _zoom, _panX, _panY);
            double wx = t.WorldXFromScreen(cx), wy = t.WorldYFromScreen(cy);
            _zoom = Math.Max(0.3f, Math.Min(3.5f, z));
            var fit = HenTransforms.Fit(_layout, rect, o);
            float ccx = rect.Left + rect.Width / 2f, ccy = rect.Top + rect.Height / 2f;
            _panX = (int)Math.Round(cx - ccx - (fit.ToScreenX(wx) - ccx) * _zoom);
            _panY = (int)Math.Round(cy - ccy - (fit.ToScreenY(wy) - ccy) * _zoom);
            _lblZoom.Text = " " + Math.Round(_zoom * 100) + "%";
            _panel.Invalidate();
        }

        // Сп1: ContentWidth/ContentHeight/LaneY/SpanH/BuildLabels удалены — геометрия
        // сцены и подписей вычисляется один раз в HenLayoutBuilder.Build (HenLayout.cs),
        // единственный масштаб — HenTransforms, детерминированные метрики — HenTextMetrics.

        // ----------------------------- Отрисовка -----------------------------
        // Сп1: OnPaint — только подготовка Graphics + трансформа + единый рендерер;
        // подписи и их коллизии уже решены в модели (HenLayoutBuilder), масштаб — только
        // в HenTransforms; RenderForReport заменён HenGridRenderer.RenderBitmap.
        private void OnPaint(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            g.Clear(HenPalette.Back(true));
            if (_layout == null || !_layout.Valid)
            {
                using (var f = new Font("Segoe UI", 11f))
                    g.DrawString("Синтезируйте сеть: сначала таргетинг, затем «Синтезировать сеть».", f, Brushes.Gray, 20, 20);
                return;
            }
            var t = HenTransforms.Window(_layout, _panel.ClientRectangle, HenViewOptions.Default, _zoom, _panX, _panY);
            var scene = HenGridRenderer.BuildScene(_layout, t, HenViewOptions.Default, true);
            HenGridRenderer.Draw(g, scene);
        }

        // ----------------------------- Сохранение -----------------------------

        private void SaveImage(bool pdf)
        {
            if (_design == null || !_design.Valid) { MessageBox.Show(this, "Сеть не построена.", "Сетчатая диаграмма", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            try
            {
                // Сп1: прямой вызов единого рендерера вместо удалённого RenderForReport
                // (тот же светлый растровый экспорт: фикс. канва 1600×1000, поле 24 px).
                using (var bmp = HenGridRenderer.RenderBitmap(_layout, 1600, 1000, false))
                {
                    if (pdf)
                    {
                        using (var sfd = new SaveFileDialog { Filter = "PDF|*.pdf", FileName = "pinch_grid.pdf" })
                            if (ThemeManager.ShowDialogFade(sfd, this) == DialogResult.OK) CadExporter.SavePdfBitmap(bmp, sfd.FileName);
                    }
                    else
                    {
                        using (var sfd = new SaveFileDialog { Filter = "PNG|*.png", FileName = "pinch_grid.png" })
                            if (ThemeManager.ShowDialogFade(sfd, this) == DialogResult.OK) bmp.Save(sfd.FileName, System.Drawing.Imaging.ImageFormat.Png);
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Не удалось сохранить изображение:\n" + ex.Message, "Сетчатая диаграмма", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.S)) { SaveImage(true); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }
    }
}
// ==============================================================================



