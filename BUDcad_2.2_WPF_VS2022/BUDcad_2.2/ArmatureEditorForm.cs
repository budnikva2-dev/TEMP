

// Редактор арматуры на связи: тип, положение, утечка обратного клапана.
// ============================================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace TechScheme
{
    public class ArmatureEditorForm : Form
    {
        private readonly SceneConnection _conn;
        private readonly List<ArmatureBranch> _working;
        private readonly EditorCanvas _canvas;

        private ArmatureBranch _selBranch;
        private ArmatureFitting _selFitting;

        private readonly List<float> _lineY = new List<float>();
        private float _railX, _railEndX, _ay, _by;
        private const float LeftRail = 80f, RightRail = 80f, TopMargin = 55f, BottomMargin = 45f;

        private static readonly Color Accent = Color.FromArgb(0, 150, 136);

        public ArmatureEditorForm(SceneConnection conn)
        {
            _conn = conn;
            var normalized = SceneConnection.NormalizeBranches(conn.Branches);
            _working = normalized
                .Select(b => new ArmatureBranch
                {
                    Id = b.Id,
                    FromNode = b.FromNode,
                    ToNode = b.ToNode,
                    // v80 (ревью Р.10): JSON «fittings": null больше не роняет редактор/сохранение (NRE)
                    Fittings = (b.Fittings ?? new List<ArmatureFitting>()).Select(f => new ArmatureFitting { Name = f.Name, Type = f.Type, Zeta = f.Zeta, Open = f.Open, ActualOpen = f.ActualOpen }).ToList()
                }).ToList();
            if (_working.Count == 0)
                _working.Add(new ArmatureBranch { Id = 1, FromNode = 0, ToNode = 1 });

            Text = "BUDcad 2.2 — Арматура: " + conn.Name;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(860, 560);
            MinimumSize = new Size(700, 460);
            Font = new Font("Segoe UI", 9.75f);

            var tools = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 46, FlowDirection = FlowDirection.LeftToRight, Padding = new Padding(8, 6, 8, 6) };
            tools.Controls.Add(ToolButton("Добавить арматуру", AddFitting));
            tools.Controls.Add(ToolButton("Свойства", EditFitting));
            tools.Controls.Add(ToolButton("Переименовать", RenameSelected));
            tools.Controls.Add(ToolButton("Удалить", DeleteSelected));
            tools.Controls.Add(ToolButton("Добавить ветвь", AddBranch));

            var hint = new Label
            {
                Text = "Все ветви параллельны. Клик — выбрать ветвь/арматуру; двойной клик — свойства/переименовать.",
                Dock = DockStyle.Bottom,
                Height = 28,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(10, 0, 0, 0),
                ForeColor = Color.FromArgb(110, 120, 135)
            };

            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 46, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(8) };
            // P2 UI-ревизии: фабрики FormKit
            var ok = FormKit.PrimaryButton("ОК", 0, 0);
            ok.DialogResult = DialogResult.OK;
            var cancel = FormKit.NeutralButton("Отмена", 0, 0);
            cancel.DialogResult = DialogResult.Cancel;
            bottom.Controls.Add(ok);
            bottom.Controls.Add(cancel);

            _canvas = new EditorCanvas();
            _canvas.Paint += OnCanvasPaint;
            _canvas.MouseDown += OnCanvasMouseDown;
            _canvas.MouseDoubleClick += (s, e) =>
            {
                if (_selFitting != null) EditFitting();
                else RenameSelected();
            };

            Controls.Add(_canvas);
            ThemeManager.InstallIdleHook(); // v2.3-w1: покраска вновь открытых форм в idle
            Controls.Add(tools);
            Controls.Add(hint);
            Controls.Add(bottom);

            AcceptButton = ok;
            CancelButton = cancel;
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            if (DialogResult == DialogResult.OK)
            {
                _conn.Branches = _working.Select(b => new ArmatureBranch
                {
                    Id = b.Id,
                    FromNode = b.FromNode,
                    ToNode = b.ToNode,
                    // v80 (ревью Р.10): JSON «fittings": null больше не роняет редактор/сохранение (NRE)
                    Fittings = (b.Fittings ?? new List<ArmatureFitting>()).Select(f => new ArmatureFitting { Name = f.Name, Type = f.Type, Zeta = f.Zeta, Open = f.Open, ActualOpen = f.ActualOpen }).ToList()
                }).ToList();
            }
        }

        private static Button ToolButton(string text, Action onClick)
        {
            var b = new Button { Text = text, Width = 150, Height = 32, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand };
            b.FlatAppearance.BorderColor = Color.FromArgb(180, 190, 200);
            b.Click += (s, e) => onClick();
            return b;
        }

        private void ComputeLayout()
        {
            _lineY.Clear();
            float h = _canvas.ClientSize.Height;
            float w = _canvas.ClientSize.Width;
            _railX = LeftRail; _railEndX = w - RightRail;
            _ay = h / 2f; _by = h / 2f;
            int n = Math.Max(1, _working.Count);
            float step = (h - TopMargin - BottomMargin) / n;
            for (int i = 0; i < n; i++) _lineY.Add(TopMargin + step * (i + 0.5f));
        }

        private void OnCanvasPaint(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.FromArgb(248, 250, 252));
            ComputeLayout();

            DrawTerminalPoint(g, new PointF(38f, _ay), "А (начало)", Color.FromArgb(200, 60, 50));
            DrawTerminalPoint(g, new PointF(_canvas.ClientSize.Width - 38f, _by), "Б (конец)", Color.FromArgb(40, 150, 90));

            if (_lineY.Count > 0)
            {
                float yFirst = _lineY[0], yLast = _lineY[_lineY.Count - 1];
                using (var pen = new Pen(Color.FromArgb(150, 100, 110, 125), 2.5f))
                {
                    g.DrawLine(pen, _railX, _ay, _railX, yFirst);
                    g.DrawLine(pen, _railX, yLast, _railX, _ay);
                    g.DrawLine(pen, _railEndX, _by, _railEndX, yFirst);
                    g.DrawLine(pen, _railEndX, yLast, _railEndX, _by);
                }
            }

            for (int i = 0; i < _working.Count; i++)
            {
                var b = _working[i];
                float y = _lineY[i];
                bool sel = (b == _selBranch);
                using (var pen = new Pen(sel ? Accent : Color.FromArgb(140, 150, 165), sel ? 4f : 3f))
                    g.DrawLine(pen, _railX, y, _railEndX, y);

                int n = b.Fittings.Count;
                for (int k = 0; k < n; k++)
                {
                    float t = (k + 1) / (float)(n + 1);
                    var p = new PointF(_railX + (_railEndX - _railX) * t, y);
                    bool fSel = (b.Fittings[k] == _selFitting);
                    // v80 (ревью Р.7): цвет крана — по физике закрытия (IsEffectivelyClosed),
                    // уставка Open остаётся цифрой в подписи (раньше «серый» при Open ≤ 1 % не
                    // согласовывался с кривой крана — EqualPercent при 1 % уже почти закрыт,
                    // Square при 1 % открыт)
                    DrawFitting(g, p, fSel, b.Fittings[k].Open, b.Fittings[k].Type, ArmatureFitting.IsEffectivelyClosed(b.Fittings[k]));

                    string label = $"{b.Fittings[k].Name} [{ArmatureFitting.TypeTitle(b.Fittings[k].Type)}] ({(b.Fittings[k].Open * 100):0}%)";
                    using (var f = new Font("Segoe UI", 7.5f))
                    using (var sf = new StringFormat { Alignment = StringAlignment.Center })
                        g.DrawString(label, f, Brushes.DimGray, p.X, p.Y + 11, sf);
                }
            }
        }

        private void DrawTerminalPoint(Graphics g, PointF p, string text, Color color)
        {
            using (var br = new SolidBrush(Color.White)) g.FillEllipse(br, p.X - 9, p.Y - 9, 18, 18);
            using (var pen = new Pen(color, 2.4f)) g.DrawEllipse(pen, p.X - 9, p.Y - 9, 18, 18);
            using (var f = new Font("Segoe UI", 8.5f, FontStyle.Bold))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center })
                g.DrawString(text, f, new SolidBrush(color), p.X, p.Y - 30, sf);
        }

        private void DrawFitting(Graphics g, PointF p, bool selected, double open, ArmatureType type, bool closed)
        {
            // v80 (ревью Р.7): closed — физика закрытия (IsEffectivelyClosed), не уставка
            float r = 9f;
            Color typeCol = ArmatureFitting.GetTypeColor(type);
            Color bgCol = closed ? Color.FromArgb(240, 240, 240) : Color.White;
            Color borderCol = selected ? Color.FromArgb(230, 120, 0) : (closed ? Color.Gray : typeCol);

            using (var bg = new SolidBrush(bgCol)) g.FillEllipse(bg, p.X - r, p.Y - r, r * 2, r * 2);
            using (var pen = new Pen(borderCol, 1.6f)) g.DrawEllipse(pen, p.X - r, p.Y - r, r * 2, r * 2);

            using (var br = new SolidBrush(closed ? Color.Gray : typeCol)) // v83 (ревью-2 Н.11): единый критерий closed (критерий Р.2)
            {
                g.FillPolygon(br, new[] { new PointF(p.X - 4.5f, p.Y - 3.5f), new PointF(p.X - 4.5f, p.Y + 3.5f), new PointF(p.X, p.Y) });
                g.FillPolygon(br, new[] { new PointF(p.X + 4.5f, p.Y - 3.5f), new PointF(p.X + 4.5f, p.Y + 3.5f), new PointF(p.X, p.Y) });
            }
        }

        private void OnCanvasMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            for (int i = 0; i < _working.Count; i++)
            {
                if (i >= _lineY.Count) break; // v80 (ревью Р.15): гвард от IndexOutOfRange между Paint и MouseDown
                var b = _working[i];
                int n = b.Fittings.Count;
                for (int k = 0; k < n; k++)
                {
                    float t = (k + 1) / (float)(n + 1);
                    var p = new PointF(_railX + (_railEndX - _railX) * t, _lineY[i]);
                    if (Dist(e.Location, p) < 13) { _selFitting = b.Fittings[k]; _selBranch = b; _canvas.Invalidate(); return; }
                }
            }
            for (int i = 0; i < _working.Count; i++)
            {
                if (i >= _lineY.Count) break; // v80 (ревью Р.15): гвард от IndexOutOfRange между Paint и MouseDown
                if (e.Location.Y > _lineY[i] - 9 && e.Location.Y < _lineY[i] + 9 && e.Location.X > _railX - 6 && e.Location.X < _railEndX + 6)
                { _selBranch = _working[i]; _selFitting = null; _canvas.Invalidate(); return; }
            }
            _selBranch = null; _selFitting = null; _canvas.Invalidate();
        }

        private void EditFitting()
        {
            if (_selFitting == null) { MessageBox.Show("Выберите арматуру."); return; }
            using (var f = new Form { Text = "Свойства арматуры", Width = 340, Height = 260, StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false })
            {
                var lblType = FormKit.Label("Тип:", 10, 20, 120, dark: false); // P2 UI-ревизии
                var cmbType = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(150, 18), Width = 160 };
                cmbType.Items.AddRange(new object[] { "Задвижка", "Вентиль", "Затвор", "Шаровой", "Игла" });
                // v83 (ревью-2 Н.3): Type вне 0..4 из повреждённого JSON ронял редактор (ArgumentOutOfRangeException)
                int typeIdx83 = (int)_selFitting.Type; if (typeIdx83 < 0 || typeIdx83 > 4) typeIdx83 = 0;
                cmbType.SelectedIndex = typeIdx83;

                var lblZeta = FormKit.Label("ζ (при 100%):", 10, 60, 120, dark: false);
                // v91 (ревью 17:3x, Н.2): NaN в Zeta/Open из повреждённого JSON проходил Math.Max/Min
                // (сравнения с NaN — false) и ронял (decimal)NaN — OverflowException ДО показа формы.
                // NormalizeBranches NaN не санирует (гвард даёт «закрыто» + предупреждение при расчёте),
                // поэтому EditFitting падал на РЕАЛЬНЫХ сценах с повреждённым фитингом.
                // Санация до создания NumericUpDown; Infinity трактуется как повреждение → дефолт типа.
                double zetaSafe = double.IsNaN(_selFitting.Zeta) || double.IsInfinity(_selFitting.Zeta)
                    ? ArmatureFitting.DefaultZetaFor(_selFitting.Type)
                    : Math.Min(100.0, Math.Max(0.01, _selFitting.Zeta));
                double openSafe = double.IsNaN(_selFitting.Open) || double.IsInfinity(_selFitting.Open)
                    ? 0.0
                    : Math.Min(1.0, Math.Max(0.0, _selFitting.Open));
                var numZeta = new NumericUpDown { Minimum = 0.01m, Maximum = 100, DecimalPlaces = 3, Value = (decimal)zetaSafe, Location = new Point(150, 58), Width = 100 };

                var lblOpen = FormKit.Label("Открытие (0..1):", 10, 100, 120, dark: false);
                var numOpen = new NumericUpDown { Minimum = 0, Maximum = 1, DecimalPlaces = 2, Increment = 0.1m, Value = (decimal)openSafe, Location = new Point(150, 98), Width = 100 };

                cmbType.SelectedIndexChanged += (s, e) =>
                {
                    var t = (ArmatureType)cmbType.SelectedIndex;
                    numZeta.Value = (decimal)ArmatureFitting.DefaultZetaFor(t);
                };

                var ok = FormKit.PrimaryButton("OK", 100, 150); // P2 UI-ревизии
                ok.DialogResult = DialogResult.OK;
                var cancel = FormKit.NeutralButton("Отмена", 190, 150);
                cancel.DialogResult = DialogResult.Cancel;
                f.Controls.AddRange(new Control[] { lblType, cmbType, lblZeta, numZeta, lblOpen, numOpen, ok, cancel });
                f.AcceptButton = ok;
                f.CancelButton = cancel;
                // v91 (ревью 17:3x, Н.11): предупреждение показывается при попытке СОХРАНИТЬ (OK),
                // а не при КАЖДОМ открытии диалога — просмотр с «Отмена» больше не раздражает.
                // NaN/Inf добавлены в условие (старые сравнения их не ловили — двойной дефект Н.2).
                bool damaged91 = double.IsNaN(_selFitting.Zeta) || double.IsInfinity(_selFitting.Zeta) ||
                                 double.IsNaN(_selFitting.Open) || double.IsInfinity(_selFitting.Open) ||
                                 _selFitting.Zeta < 0.01 || _selFitting.Zeta > 100.0 ||
                                 _selFitting.Open < 0.0 || _selFitting.Open > 1.0;
                if (damaged91)
                    ok.Click += (s, e) =>
                        MessageBox.Show(this,
                            "Значения из повреждённого JSON вне допустимого диапазона (в диалоге показаны ближайшие допустимые; при OK поле перезаписывается):" + "\n" +
                            (double.IsNaN(_selFitting.Zeta) || double.IsInfinity(_selFitting.Zeta) || _selFitting.Zeta < 0.01 || _selFitting.Zeta > 100.0
                                ? "ζ = " + _selFitting.Zeta.ToString("0.###") + " (допустимо 0.01…100)" + "\n" : "") +
                            (double.IsNaN(_selFitting.Open) || double.IsInfinity(_selFitting.Open) || _selFitting.Open < 0.0 || _selFitting.Open > 1.0
                                ? "Открытие = " + _selFitting.Open.ToString("0.###") + " (допустимо 0…1)" + "\n" : ""),
                            "Арматура: значения вне диапазона", MessageBoxButtons.OK, MessageBoxIcon.Warning);

                if (ThemeManager.ShowDialogFade(f, this) == DialogResult.OK)
                {
                    _selFitting.Type = (ArmatureType)cmbType.SelectedIndex;
                    _selFitting.Zeta = (double)numZeta.Value;
                    _selFitting.Open = (double)numOpen.Value;
                    _selFitting.ActualOpen = _selFitting.Open;
                    _canvas.Invalidate();
                }
            }
        }

        private void AddFitting()
        {
            if (_selBranch == null) _selBranch = _working[0];
            if (_selBranch.Fittings.Count >= ArmatureBranch.MaxFittingsPerBranch) { MessageBox.Show("Не более 8 арматур."); return; }
            var f = new ArmatureFitting { Name = ArmatureFitting.NextName(), Type = ArmatureType.Gate, Zeta = ArmatureFitting.DefaultZetaFor(ArmatureType.Gate), Open = 0.0, ActualOpen = 0.0 }; // v58.9.70 (Дима Оформление-1): новая арматура закрыта
            _selBranch.Fittings.Add(f); _selFitting = f; _canvas.Invalidate();
        }

        private void AddBranch()
        {
            if (_working.Count >= ArmatureBranch.MaxBranchesTotal) { MessageBox.Show("Максимум ветвей."); return; }
            if (ArmatureTree.OutgoingCount(_working, 0) >= ArmatureBranch.MaxBranchesPerNode) { MessageBox.Show("Максимум ветвей из узла."); return; }
            var b = new ArmatureBranch { Id = _working.Max(x => x.Id) + 1, FromNode = 0, ToNode = 1 };
            _working.Add(b); _selBranch = b; _selFitting = null; _canvas.Invalidate();
        }

        private void RenameSelected()
        {
            if (_selFitting == null) { MessageBox.Show("Выберите арматуру."); return; }
            string newName = Prompt("Переименовать", _selFitting.Name);
            if (!string.IsNullOrWhiteSpace(newName)) { _selFitting.Name = newName.Trim(); _canvas.Invalidate(); }
        }

        private void DeleteSelected()
        {
            if (_selFitting != null) { _selBranch.Fittings.Remove(_selFitting); _selFitting = null; _canvas.Invalidate(); return; }
            if (_selBranch != null)
            {
                // v79 (ревью Р.8): защита по КОЛИЧЕСТВУ ветвей (Id импорта из JSON может быть любым)
                if (!ArmatureTree.CanDeleteBranch(_working)) { MessageBox.Show("Последнюю ветвь удалить нельзя."); return; }
                _working.Remove(_selBranch); _selBranch = null; _canvas.Invalidate();
            }
        }

        private string Prompt(string title, string initial)
        {
            using (var f = new Form { Text = title, Width = 380, Height = 150, FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent })
            {
                var tb = new TextBox { Left = 20, Top = 20, Width = 320, Text = initial };
                var ok = FormKit.PrimaryButton("ОК", 160, 60); // P2 UI-ревизии
                ok.DialogResult = DialogResult.OK;
                var cancel = FormKit.NeutralButton("Отмена", 250, 60);
                cancel.DialogResult = DialogResult.Cancel;
                f.Controls.Add(tb); f.Controls.Add(ok); f.Controls.Add(cancel);
                f.AcceptButton = ok; f.CancelButton = cancel;
                return ThemeManager.ShowDialogFade(f, this) == DialogResult.OK ? tb.Text : null;
            }
        }

        private static float Dist(Point a, PointF b) { float dx = a.X - b.X, dy = a.Y - b.Y; return (float)Math.Sqrt(dx * dx + dy * dy); }
        private class EditorCanvas : Panel { public EditorCanvas() { Dock = DockStyle.Fill; DoubleBuffered = true; } }
    }
}
// ==============================================================================

// ==============================================================================

// ==============================================================================



