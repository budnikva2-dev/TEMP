

// Редактор штуцера: имя, угол, высота, роль.
// ============================================================================
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace TechScheme
{
    public class NozzleEditorForm : Form
    {
        private readonly SceneObject _owner;
        private readonly Nozzle _existing;
        private Nozzle _result;
        private readonly TrackBar _heightBar, _angleBar;
        private readonly NumericUpDown _diaNum;
        private readonly TextBox _nameTb;
        private readonly Label _heightLbl, _angleLbl;
        private readonly Panel _previewSide, _previewTop;

        public Nozzle Result => _result;

        public NozzleEditorForm(SceneObject owner, Nozzle existing = null)
        {
            _owner = owner;
            _existing = existing;

            Text = "BUDcad 2.2 — Штуцер: " + owner.Name + (existing == null ? " (создание)" : " (редактирование)");
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(460, 700); // P2 UI-ревизии: +20 px под две секции
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false;
            Font = new Font("Segoe UI", 9.75f);

            int y = 12;

            var pal = ThemeManager.GetPalette(ThemeManager.CurrentDark);

            // Превью сбоку (слева) — Доставка 27.12: БЕЗ рамки, фон — «сцена» из темы
            _previewSide = new Panel { Location = new Point(12, y), Size = new Size(210, 160), BackColor = pal.CanvasBgSolid };
            _previewSide.Paint += OnPreviewSidePaint;
            typeof(Panel).InvokeMember("DoubleBuffered", System.Reflection.BindingFlags.SetProperty | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, null, _previewSide, new object[] { true });
            Controls.Add(_previewSide);

            // Превью сверху (справа) — БЕЗ рамки, фон — из темы
            _previewTop = new Panel { Location = new Point(232, y), Size = new Size(200, 160), BackColor = pal.CanvasBgSolid };
            _previewTop.Paint += OnPreviewTopPaint;
            typeof(Panel).InvokeMember("DoubleBuffered", System.Reflection.BindingFlags.SetProperty | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, null, _previewTop, new object[] { true });
            Controls.Add(_previewTop);

            y += 172;

            // P2 UI-ревизии (PSR XLIX): секции и фабрики FormKit
            Controls.Add(FormKit.SectionHeader("Имя и диаметр", 420, true, null, dark: false));
            y += 34;
            Controls.Add(FormKit.Label("Имя:", 12, y, 110, dark: false));
            _nameTb = new TextBox { Location = new Point(130, y), Width = 200, Text = existing?.Name ?? NextNozzleName() };
            Controls.Add(_nameTb);
            y += 32;

            Controls.Add(FormKit.Label("Диаметр, м:", 12, y, 110, dark: false));
            _diaNum = new NumericUpDown { Location = new Point(130, y), Width = 100, DecimalPlaces = 3, Minimum = 0.01m, Maximum = 2, Increment = 0.01m, Value = (decimal)(existing?.Diameter ?? 0.1) };
            Controls.Add(_diaNum);
            y += 32;

            Controls.Add(FormKit.SectionHeader("Позиция на ёмкости", 420, true, null, dark: false));
            y += 34;
            _heightLbl = new Label { Text = "Высота: 50%", Location = new Point(12, y), AutoSize = true, ForeColor = Color.FromArgb(60, 70, 85) };
            Controls.Add(_heightLbl);
            y += 22;
            _heightBar = new TrackBar { Location = new Point(12, y), Width = 420, Minimum = 0, Maximum = 1000, TickFrequency = 100, Value = (int)((existing?.HeightFrac ?? 0.5) * 1000) };
            _heightBar.ValueChanged += (s, e) => { _heightLbl.Text = $"Высота: {_heightBar.Value / 10.0:0.#}%"; _previewSide.Invalidate(); _previewTop.Invalidate(); };
            Controls.Add(_heightBar);
            y += 50;

            _angleLbl = new Label { Text = "Угол: 0°", Location = new Point(12, y), AutoSize = true, ForeColor = Color.FromArgb(60, 70, 85) };
            Controls.Add(_angleLbl);
            y += 22;
            _angleBar = new TrackBar { Location = new Point(12, y), Width = 420, Minimum = 0, Maximum = 360, TickFrequency = 30, Value = (int)(existing?.AngleDeg ?? 0) };
            _angleBar.ValueChanged += (s, e) => { _angleLbl.Text = $"Угол: {_angleBar.Value}°"; _previewSide.Invalidate(); _previewTop.Invalidate(); };
            Controls.Add(_angleBar);
            y += 50;

            // P2 UI-ревизии: кнопки — фабрики FormKit (ширина по тексту)
            var ok = FormKit.PrimaryButton("ОК", 200, y);
            ok.DialogResult = DialogResult.OK;
            ok.Click += (s, e) => OnOk();
            var cancel = FormKit.NeutralButton("Отмена", 320, y);
            cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(ok); Controls.Add(cancel);
            AcceptButton = ok; CancelButton = cancel;

            _heightLbl.Text = $"Высота: {_heightBar.Value / 10.0:0.#}%";
            _angleLbl.Text = $"Угол: {_angleBar.Value}°";
        }

        private string NextNozzleName()
        {
            int n = 1;
            foreach (var nz in _owner.Nozzles)
            {
                const string pref = "N-";
                if (nz.Name.StartsWith(pref) && int.TryParse(nz.Name.Substring(pref.Length), out int v) && v >= n) n = v + 1;
            }
            return "N-" + n;
        }

        private void OnOk()
        {
            var nz = _existing != null ? _existing.Clone() : new Nozzle();
            string newName = string.IsNullOrWhiteSpace(_nameTb.Text) ? NextNozzleName() : _nameTb.Text.Trim();
            // Дубли имён запрещены: PasteSelected/ApplyProjectData матчат штуцера по имени (ревью п.2.23)
            if (_owner.Nozzles.Any(x => x != _existing && string.Equals((x.Name ?? "").Trim(), newName, StringComparison.OrdinalIgnoreCase)))
            {
                MessageBox.Show(this, $"Штуцер с именем «{newName}» уже есть у объекта «{_owner.Name}». Задайте уникальное имя.", "BUDcad 2.2", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            nz.Name = newName;
            nz.PositionMode = NozzlePositionMode.UserOnVessel;
            nz.AngleDeg = _angleBar.Value;
            nz.HeightFrac = _heightBar.Value / 1000.0;
            nz.Diameter = (double)_diaNum.Value;
            nz.MaxConnections = 1;
            nz.Role = NozzleRole.Generic;
            _result = nz;
        }

        private void OnPreviewSidePaint(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var pal = ThemeManager.GetPalette(ThemeManager.CurrentDark);
            g.Clear(((Panel)sender).BackColor); // тема: тёмная — тёмная «сцена», светлая — светлая

            float W = _previewSide.ClientSize.Width, H = _previewSide.ClientSize.Height;

            using (var bodyBrush = new SolidBrush(pal.IsDark ? Color.FromArgb(92, 104, 122) : Color.FromArgb(178, 186, 198)))
            using (var bodyPen = new Pen(Color.FromArgb(52, 64, 84), 1.5f))
            {
                if (_owner.VesselShape == VesselShape.Horizontal)
                {
                    float rw = W * 0.7f, rh = H * 0.4f; float x0 = (W - rw) / 2, y0 = (H - rh) / 2;
                    g.FillRectangle(bodyBrush, x0, y0, rw, rh); g.DrawRectangle(bodyPen, x0, y0, rw, rh);
                    float hFrac = _heightBar.Value / 1000f; float nx = x0 + hFrac * rw;
                    using (var mk = new SolidBrush(Color.FromArgb(0, 150, 136))) g.FillEllipse(mk, nx - 6, y0 + rh / 2f - 6, 12, 12);
                }
                else if (_owner.VesselShape == VesselShape.Spherical)
                {
                    float r = Math.Min(W * 0.25f, H * 0.4f);
                    g.FillEllipse(bodyBrush, W / 2f - r, H / 2f - r, r * 2, r * 2); g.DrawEllipse(bodyPen, W / 2f - r, H / 2f - r, r * 2, r * 2);
                    float hFrac = _heightBar.Value / 1000f; double polar = Math.PI * (1 - hFrac);
                    float ny = H / 2f - r * (float)Math.Cos(polar);
                    using (var mk = new SolidBrush(Color.FromArgb(0, 150, 136))) g.FillEllipse(mk, W / 2f - 6, ny - 6, 12, 12);
                }
                else
                {
                    float rw = W * 0.4f, rh = H * 0.8f; float x0 = (W - rw) / 2, y0 = (H - rh) / 2;
                    g.FillRectangle(bodyBrush, x0, y0, rw, rh); g.DrawRectangle(bodyPen, x0, y0, rw, rh);
                    float hFrac = _heightBar.Value / 1000f; float ny = y0 + rh - hFrac * rh;
                    using (var mk = new SolidBrush(Color.FromArgb(0, 150, 136))) g.FillEllipse(mk, W / 2f - 6, ny - 6, 12, 12);
                }
            }
            using (var cap = new SolidBrush(pal.IsDark ? Color.FromArgb(128, 137, 152) : Color.FromArgb(96, 104, 118)))
                g.DrawString("Вид сбоку", new Font("Segoe UI", 8f), cap, 8, 8);
        }

        private void OnPreviewTopPaint(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var pal = ThemeManager.GetPalette(ThemeManager.CurrentDark);
            g.Clear(((Panel)sender).BackColor);

            float W = _previewTop.ClientSize.Width, H = _previewTop.ClientSize.Height;
            float cx = W / 2f, cy = H / 2f;
            float R = Math.Min(W, H) * 0.35f;

            using (var bodyBrush = new SolidBrush(pal.IsDark ? Color.FromArgb(92, 104, 122) : Color.FromArgb(178, 186, 198)))
            using (var bodyPen = new Pen(Color.FromArgb(52, 64, 84), 1.5f))
            {
                if (_owner.VesselShape == VesselShape.Horizontal)
                {
                    float rw = W * 0.7f, rh = H * 0.4f;
                    g.FillRectangle(bodyBrush, cx - rw / 2, cy - rh / 2, rw, rh); g.DrawRectangle(bodyPen, cx - rw / 2, cy - rh / 2, rw, rh);
                    // Для горизонтального вид сверху - это просто вид на боковую поверхность
                    float a = _angleBar.Value * (float)Math.PI / 180f;
                    float nx = cx + R * (float)Math.Cos(a);
                    float ny = cy;
                    using (var mk = new SolidBrush(Color.FromArgb(0, 150, 136))) g.FillEllipse(mk, nx - 6, ny - 6, 12, 12);
                }
                else if (_owner.VesselShape == VesselShape.Spherical)
                {
                    g.FillEllipse(bodyBrush, cx - R, cy - R, R * 2, R * 2); g.DrawEllipse(bodyPen, cx - R, cy - R, R * 2, R * 2);
                    float a = _angleBar.Value * (float)Math.PI / 180f;
                    float nx = cx + R * (float)Math.Cos(a);
                    float ny = cy + R * (float)Math.Sin(a);
                    using (var mk = new SolidBrush(Color.FromArgb(0, 150, 136))) g.FillEllipse(mk, nx - 6, ny - 6, 12, 12);
                }
                else
                {
                    g.FillEllipse(bodyBrush, cx - R, cy - R, R * 2, R * 2); g.DrawEllipse(bodyPen, cx - R, cy - R, R * 2, R * 2);
                    // Отрисовка текущего угла
                    float a = _angleBar.Value * (float)Math.PI / 180f;
                    float nx = cx + R * (float)Math.Cos(a);
                    float ny = cy + R * (float)Math.Sin(a);
                    using (var penRad = new Pen(Color.FromArgb(150, 100, 100, 100), 1.2f) { DashStyle = DashStyle.Dash }) g.DrawLine(penRad, cx, cy, nx, ny);
                    using (var mk = new SolidBrush(Color.FromArgb(0, 150, 136))) g.FillEllipse(mk, nx - 6, ny - 6, 12, 12);
                }
            }
            using (var cap = new SolidBrush(pal.IsDark ? Color.FromArgb(128, 137, 152) : Color.FromArgb(96, 104, 118)))
                g.DrawString("Вид сверху (Угол)", new Font("Segoe UI", 8f), cap, 8, 8);
        }
    }
}
// ==============================================================================

// ==============================================================================

// ==============================================================================



