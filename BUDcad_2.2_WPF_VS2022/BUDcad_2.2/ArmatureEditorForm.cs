

// Редактор арматуры на связи: тип, положение, утечка обратного клапана.
// Доставка 27.12 (замечание владельца: «окна свойств — также у арматур; чтобы нигде
// не осталось аналога WinForms-2000»): КАРДИНАЛЬНЫЙ редизайн — тёмная/светлая ТЕМА
// для всей схемы ветвей (фон-«пол», сетка, акцентное выделение, мягкие тени под
// ветвями), тулбар и нижние кнопки — ModernUi (скруглённые), диалоги свойств
// арматуры/переименования — ModernUi v2 (строки + хром-поля). Логика 1:1.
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
        private const float LeftRail = 90f, RightRail = 90f, TopMargin = 62f, BottomMargin = 52f;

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

            var pal = ThemeManager.GetPalette(ThemeManager.CurrentDark);
            Text = "BUDcad 2.2 — Арматура: " + conn.Name;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(880, 580);
            MinimumSize = new Size(720, 480);
            Font = new Font("Segoe UI", 9.75f);
            BackColor = pal.FormBg;
            ForeColor = pal.FormFg;
            this.DoubleBuffered = true;

            // --- шапка: имя связи + тип (как у окон свойств — единый язык) ---
            var header = ModernUi.Header(this, null, "Арматура: " + conn.Name, "Связь · редактор ветвей",
                "Id " + conn.Id + "  •  ветвей " + _working.Count + "  •  " + MainForm.AppVersionStamp);

            // --- тулбар: ModernUi-кнопки (скруглённые, из палитры) ---
            var tools = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 50, FlowDirection = FlowDirection.LeftToRight, Padding = new Padding(12, 8, 12, 8), BackColor = pal.FormBg };
            tools.Controls.Add(ToolButton("Добавить арматуру", AddFitting));
            tools.Controls.Add(ToolButton("Свойства", EditFitting));
            tools.Controls.Add(ToolButton("Переименовать", RenameSelected));
            tools.Controls.Add(ToolButton("Удалить", DeleteSelected));
            tools.Controls.Add(ToolButton("Добавить ветвь", AddBranch));

            var hint = new Label
            {
                Text = "Все ветви параллельны. Клик — выбрать ветвь/арматуру; двойной клик — свойства/переименовать.",
                Dock = DockStyle.Bottom,
                Height = 30,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(12, 0, 0, 0),
                ForeColor = pal.IsDark ? Color.FromArgb(128, 137, 152) : Color.FromArgb(112, 122, 136),
                BackColor = pal.FormBg
            };

            // --- нижняя панель: ОК (акцент) + Отмена, справа (DeepSeek-паттерн) ---
            var ok = ModernUi.Button("ОК", 0, 0, 130, 36, null, primary: true);
            ok.DialogResult = DialogResult.OK;
            var cancel = ModernUi.Button("Отмена", 0, 0, 110, 36);
            cancel.DialogResult = DialogResult.Cancel;
            var bottom = ModernUi.ActionsBar(ok, cancel);
            bottom.Height = 58;

            _canvas = new EditorCanvas { BackColor = pal.CanvasBgSolid };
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
            Controls.Add(header);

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
            // Доставка 27.12: фабрика ModernUi — единый стиль кнопок тулбара
            var b = ModernUi.Button(text, 0, 0, 158, 34);
            b.Margin = new Padding(0, 0, 8, 0);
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
            var pal = ThemeManager.GetPalette(ThemeManager.CurrentDark);
            int W = Math.Max(1, _canvas.ClientSize.Width), H = Math.Max(1, _canvas.ClientSize.Height);
            ComputeLayout();

            // Доставка 27.12: фон-«пол» — тема + сетка (как эскизы окон свойств):
            // редактор ветвей больше НЕ светло-серая болванка WinForms-2000.
            using (var lg = new LinearGradientBrush(new Rectangle(0, 0, W, H), pal.CanvasBgTop, pal.CanvasBgBottom, LinearGradientMode.Vertical))
                g.FillRectangle(lg, 0, 0, W, H);
            using (var penG = new Pen(pal.IsDark ? Color.FromArgb(24, 255, 255, 255) : Color.FromArgb(24, 60, 70, 90), 1f))
            {
                for (float x = 0; x < W; x += 44f) g.DrawLine(penG, x, 0, x, H);
                for (float yy = 0; yy < H; yy += 44f) g.DrawLine(penG, 0, yy, W, yy);
            }

            DrawTerminalPoint(g, new PointF(48f, _ay), "А (начало)", Color.FromArgb(200, 60, 50), pal);
            DrawTerminalPoint(g, new PointF(_canvas.ClientSize.Width - 48f, _by), "Б (конец)", Color.FromArgb(40, 150, 90), pal);

            if (_lineY.Count > 0)
            {
                float yFirst = _lineY[0], yLast = _lineY[_lineY.Count - 1];
                // мягкие тени под коллекторами (игра теней — «объект на поле»)
                using (var shPen = new Pen(Color.FromArgb(60, pal.ShadowColor), 5f))
                {
                    shPen.StartCap = LineCap.Round; shPen.EndCap = LineCap.Round;
                    g.DrawLine(shPen, _railX + 2, _ay + 3, _railX + 2, yFirst + 3);
                    g.DrawLine(shPen, _railX + 2, _ay + 3, _railX + 2, yLast + 3);
                    g.DrawLine(shPen, _railEndX + 2, _by + 3, _railEndX + 2, yFirst + 3);
                    g.DrawLine(shPen, _railEndX + 2, _by + 3, _railEndX + 2, yLast + 3);
                }
                using (var pen = new Pen(Color.FromArgb(150, 100, 110, 125), 3.5f))
                {
                    pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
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
                // ветвь: «труба» с продольным бликом — тень + тело + тонкая светлая полоса
                using (var shPen = new Pen(Color.FromArgb(60, pal.ShadowColor), 7f))
                {
                    shPen.StartCap = LineCap.Round; shPen.EndCap = LineCap.Round;
                    g.DrawLine(shPen, _railX, y + 3, _railEndX, y + 3);
                }
                using (var pen = new Pen(sel ? ModernUi.Accent : (pal.IsDark ? Color.FromArgb(148, 163, 188) : Color.FromArgb(96, 112, 140)), sel ? 5f : 4f))
                {
                    pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
                    g.DrawLine(pen, _railX, y, _railEndX, y);
                }
                using (var hlPen = new Pen(Color.FromArgb(90, pal.IsDark ? Color.FromArgb(226, 234, 246) : Color.White), 1.3f))
                    g.DrawLine(hlPen, _railX + 6, y - 1.2f, _railEndX - 6, y - 1.2f);

                int n = b.Fittings.Count;
                for (int k = 0; k < n; k++)
                {
                    float t = (k + 1) / (float)(n + 1);
                    var p = new PointF(_railX + (_railEndX - _railX) * t, y);
                    bool fSel = (b.Fittings[k] == _selFitting);
                    // v80 (ревью Р.7): цвет крана — по физике закрытия (IsEffectivelyClosed),
                    // уставка Open остаётся цифрой в подписи
                    DrawFitting(g, p, fSel, b.Fittings[k].Open, b.Fittings[k].Type, ArmatureFitting.IsEffectivelyClosed(b.Fittings[k]), pal);

                    string label = $"{b.Fittings[k].Name} [{ArmatureFitting.TypeTitle(b.Fittings[k].Type)}] ({(b.Fittings[k].Open * 100):0}%)";
                    using (var f = new Font("Segoe UI", 7.5f))
                    using (var sf = new StringFormat { Alignment = StringAlignment.Center })
                    using (var br = new SolidBrush(pal.FormFg))
                        g.DrawString(label, f, br, p.X, p.Y + 11, sf);
                }
            }
        }

        private void DrawTerminalPoint(Graphics g, PointF p, string text, Color color, ThemePalette pal)
        {
            // пьедестал-тень + кольцо терминала (в стиле эскизов окон свойств)
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(p.X - 15, p.Y + 6, 30, 9);
                using (var pgb = new PathGradientBrush(path))
                {
                    pgb.CenterColor = Color.FromArgb(90, pal.ShadowColor);
                    pgb.SurroundColors = new[] { Color.FromArgb(0, pal.ShadowColor) };
                    g.FillPath(pgb, path);
                }
            }
            using (var br = new SolidBrush(pal.IsDark ? Color.FromArgb(50, 58, 72) : Color.White))
                g.FillEllipse(br, p.X - 11, p.Y - 11, 22, 22);
            using (var pen = new Pen(color, 2.4f))
                g.DrawEllipse(pen, p.X - 11, p.Y - 11, 22, 22);
            using (var f = new Font("Segoe UI", 8.5f, FontStyle.Bold))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center })
            using (var br = new SolidBrush(color))
                g.DrawString(text, f, br, p.X, p.Y - 34, sf);
        }

        private void DrawFitting(Graphics g, PointF p, bool selected, double open, ArmatureType type, bool closed, ThemePalette pal)
        {
            // v80 (ревью Р.7): closed — физика закрытия (IsEffectivelyClosed), не уставка
            float r = 10f;
            Color typeCol = ArmatureFitting.GetTypeColor(type);
            Color bgCol = closed ? Color.FromArgb(pal.IsDark ? 70 : 235, pal.IsDark ? 74 : 235, pal.IsDark ? 84 : 235) : (pal.IsDark ? Color.FromArgb(52, 60, 74) : Color.White);
            Color borderCol = selected ? ModernUi.Accent : (closed ? Color.FromArgb(140, 140, 145) : typeCol);

            // мягкая тень под краном
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(p.X - r - 3, p.Y + r * 0.7f, (r + 3) * 2, r * 0.9f);
                using (var pgb = new PathGradientBrush(path))
                {
                    pgb.CenterColor = Color.FromArgb(90, pal.ShadowColor);
                    pgb.SurroundColors = new[] { Color.FromArgb(0, pal.ShadowColor) };
                    g.FillPath(pgb, path);
                }
            }
            using (var bg = new SolidBrush(bgCol)) g.FillEllipse(bg, p.X - r, p.Y - r, r * 2, r * 2);
            using (var pen = new Pen(borderCol, selected ? 2.2f : 1.6f)) g.DrawEllipse(pen, p.X - r, p.Y - r, r * 2, r * 2);

            using (var br = new SolidBrush(closed ? Color.FromArgb(140, 140, 145) : typeCol)) // v83 (ревью-2 Н.11): единый критерий closed (критерий Р.2)
            {
                g.FillPolygon(br, new[] { new PointF(p.X - 5f, p.Y - 4f), new PointF(p.X - 5f, p.Y + 4f), new PointF(p.X, p.Y) });
                g.FillPolygon(br, new[] { new PointF(p.X + 5f, p.Y - 4f), new PointF(p.X + 5f, p.Y + 4f), new PointF(p.X, p.Y) });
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
            var pal = ThemeManager.GetPalette(ThemeManager.CurrentDark);
            using (var f = new Form { Text = "Свойства арматуры", Width = 440, Height = 300, StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, Font = new Font("Segoe UI", 9.75f), BackColor = pal.FormBg, ForeColor = pal.FormFg })
            {
                var panel = new Panel { Dock = DockStyle.Fill, BackColor = pal.PanelBg, AutoScroll = true, Padding = new Padding(16, 12, 12, 12) };
                int y = 8;

                panel.Controls.Add(ModernUi.PropLabel("Тип арматуры:", y));
                var cmbType = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(ModernUi.FieldX, y), Width = ModernUi.FieldW };
                cmbType.Items.AddRange(new object[] { "Задвижка", "Вентиль", "Затвор", "Шаровой", "Игла" });
                // v83 (ревью-2 Н.3): Type вне 0..4 из повреждённого JSON ронял редактор (ArgumentOutOfRangeException)
                int typeIdx83 = (int)_selFitting.Type; if (typeIdx83 < 0 || typeIdx83 > 4) typeIdx83 = 0;
                cmbType.SelectedIndex = typeIdx83;
                panel.Controls.Add(cmbType);
                y += ModernUi.RowStep;

                panel.Controls.Add(ModernUi.PropLabel("ζ (при 100%):", y));
                // v91 (ревью 17:3x, Н.2): NaN в Zeta/Open из повреждённого JSON проходил Math.Max/Min
                // (сравнения с NaN — false) и ронял (decimal)NaN — OverflowException ДО показа формы.
                // NormalizeBranches NaN не санирует (гвард даёт «закрыто» + предупреждение при расчёте),
                // поэтому EditFitting падал на РЕАЛЬНЫХ сценах с повреждённым фитингом.
                // Санация до создания NumericUpDown; Infinity трактуется как повреждение → дефолт типа.
                double zetaSafe = double.IsNaN(_selFitting.Zeta) || double.IsInfinity(_selFitting.Zeta)
                    ? ArmatureFitting.DefaultZetaFor(_selFitting.Type)
                    : Math.Min(100.0, Math.Max(0.01, _selFitting.Zeta));
                var numZeta = new NumericUpDown { Minimum = 0.01m, Maximum = 100, DecimalPlaces = 3, Value = (decimal)zetaSafe, Location = new Point(ModernUi.FieldX, y), Width = ModernUi.FieldW };
                panel.Controls.Add(numZeta);
                y += ModernUi.RowStep;

                panel.Controls.Add(ModernUi.PropLabel("Открытие (0..1):", y));
                double openSafe = double.IsNaN(_selFitting.Open) || double.IsInfinity(_selFitting.Open)
                    ? 0.0
                    : Math.Min(1.0, Math.Max(0.0, _selFitting.Open));
                var numOpen = new NumericUpDown { Minimum = 0, Maximum = 1, DecimalPlaces = 2, Increment = 0.1m, Value = (decimal)openSafe, Location = new Point(ModernUi.FieldX, y), Width = ModernUi.FieldW };
                panel.Controls.Add(numOpen);

                cmbType.SelectedIndexChanged += (s, e) =>
                {
                    var t = (ArmatureType)cmbType.SelectedIndex;
                    numZeta.Value = (decimal)ArmatureFitting.DefaultZetaFor(t);
                };

                var ok = ModernUi.Button("ОК", 0, 0, 130, 36, null, primary: true);
                ok.DialogResult = DialogResult.OK;
                var cancel = ModernUi.Button("Отмена", 0, 0, 110, 36);
                cancel.DialogResult = DialogResult.Cancel;
                f.Controls.Add(panel);
                f.Controls.Add(ModernUi.ActionsBar(ok, cancel));
                f.AcceptButton = ok;
                f.CancelButton = cancel;
                // ПАКЕТ 79-И: центровка подписей по фактическому центру полей (образец —
                // ConnectionPropertiesForm.SyncRowLabels); повторно — в Shown, когда хендлы есть.
                SyncRowLabels(panel);
                f.Shown += (s, e) => SyncRowLabels(panel);
                // v91 (ревью 17:3x, Н.11): предупреждение показывается при попытке СОХРАНИТЬ (OK),
                // а не при КАЖДОМ открытии диалога — просмотр с «Отмена» больше не раздражает.
                // NaN/Inf добавлены в условие (старые сравнения их не ловили — двойной дефект Н.2).
                bool damaged91 = double.IsNaN(_selFitting.Zeta) || double.IsInfinity(_selFitting.Zeta) ||
                                 double.IsNaN(_selFitting.Open) || double.IsInfinity(_selFitting.Open) ||
                                 _selFitting.Zeta < 0.01 || _selFitting.Zeta > 100.0 ||
                                 _selFitting.Open < 0.0 || _selFitting.Open > 1.0;
                if (damaged91)
                    ok.Click += (s, e) =>
                        MessageBox.Show(f,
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

        /// <summary>ПАКЕТ 79-И: центровка подписей (LabelTag) по фактическому центру своих полей
        /// (образец — ConnectionPropertiesForm.SyncRowLabels). Хендлы полей создаются до замера
        /// (иначе Height дефолтный, а не фактический), поэтому метод вызывается и после сборки
        /// панели, и в Shown диалога — когда хендлы уже есть. AutoScrollMinSize — по фактическому низу.</summary>
        private static void SyncRowLabels(Panel panel)
        {
            if (panel == null) return;
            var fields = new List<Control>();
            var labels = new List<Label>();
            foreach (Control c in panel.Controls)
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
                foreach (Control c in panel.Controls)
                {
                    if (c == f || c == best) continue;
                    if (c.Bottom <= f.Top && c.Bottom > prevBottom) prevBottom = c.Bottom;
                }
                if (prevBottom != int.MinValue && top < prevBottom + 2) top = prevBottom + 2;
                best.Top = top;
                used.Add(best);
            }
            // AutoScroll-панель держит координаты детей в клиентских единицах (с учётом прокрутки).
            int scrollY = panel.AutoScrollPosition.Y;
            int maxBottom = 0;
            foreach (Control c in panel.Controls)
            {
                int bottom = c.Bottom - scrollY;
                if (bottom > maxBottom) maxBottom = bottom;
            }
            panel.AutoScrollMinSize = new Size(0, maxBottom + 5);
        }

        private string Prompt(string title, string initial)
        {
            var pal = ThemeManager.GetPalette(ThemeManager.CurrentDark);
            using (var f = new Form { Text = title, Width = 420, Height = 210, FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, Font = new Font("Segoe UI", 9.75f), BackColor = pal.FormBg, ForeColor = pal.FormFg })
            {
                var panel = new Panel { Dock = DockStyle.Fill, BackColor = pal.PanelBg, Padding = new Padding(16, 18, 12, 12) };
                panel.Controls.Add(ModernUi.PropLabel("Новое имя:", 8));
                var tb = new TextBox { Text = initial, Location = new Point(ModernUi.FieldX, 12), Width = ModernUi.FieldW };
                panel.Controls.Add(tb);
                var ok = ModernUi.Button("ОК", 0, 0, 130, 36, null, primary: true);
                ok.DialogResult = DialogResult.OK;
                var cancel = ModernUi.Button("Отмена", 0, 0, 110, 36);
                cancel.DialogResult = DialogResult.Cancel;
                f.Controls.Add(panel);
                f.Controls.Add(ModernUi.ActionsBar(ok, cancel));
                f.AcceptButton = ok; f.CancelButton = cancel;
                // ПАКЕТ 79-И: центровка подписи «Новое имя» по фактическому центру TextBox
                SyncRowLabels(panel);
                f.Shown += (s, e) => SyncRowLabels(panel);
                return ThemeManager.ShowDialogFade(f, this) == DialogResult.OK ? tb.Text : null;
            }
        }

        private static float Dist(Point a, PointF b) { float dx = a.X - b.X, dy = a.Y - b.Y; return (float)Math.Sqrt(dx * dx + dy * dy); }
        private class EditorCanvas : Panel { public EditorCanvas() { Dock = DockStyle.Fill; DoubleBuffered = true; } }
    }
}
