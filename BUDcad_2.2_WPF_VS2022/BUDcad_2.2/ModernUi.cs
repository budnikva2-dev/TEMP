

// ============================================================================
// ModernUi v2 (доставка 27.12, замечание владельца к окну свойств): визуальный
// язык «как панель свойств DeepSeek» — секции-минимумы (приглушённые капс-заго-
// ловки + волосяная линия, БЕЗ тяжёлых плашек), поля ввода — «хром»: скруглён-
// ная подложка под контролом (заливка InputBg + тонкая граница, фокус — акцент),
// вводы сами БЕЗ системных рамок (BorderStyle.None). Кнопки — скруглённые (Region).
// ЦВЕТА — только из palette.json (Ж14) через ThemePalette/ThemePaletteSource;
// фолбэк — прежние литералы. Логика окон НЕ меняется — только визуальный слой.
// ============================================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.CompilerServices;
using System.Windows.Forms;

namespace TechScheme
{
    /// <summary>Современный плоский стиль окон-редакторов (доставка 26.12 + v2 от 27.12).</summary>
    public static class ModernUi
    {
        // === токены (читаются ПРИ КАЖДОМ построении окна — тема на момент постройки;
        // Ж14 — палитра из palette.json, фолбэк — прежние литералы) =====================
        private static ThemePalette Pal => ThemeManager.GetPalette(ThemeManager.CurrentDark);
        public static Color Accent => ThemePaletteSource.GetColor(Color.FromArgb(0, 150, 136), "forms", "accents", "accent");
        public static Color AccentHover => ThemePaletteSource.GetColor(Color.FromArgb(0, 170, 155), "forms", "accents", "accentHover");
        private static Color FieldBg => Pal.InputBg;
        private static Color FieldFg => Pal.InputFg;
        private static Color FieldBorder => Pal.InputBorder;
        private static Color PanelBg => Pal.PanelBg;
        private static Color TextMain => Pal.FormFg;
        // v2: подписи полей — ПРИГЛУШЁННЫЕ (паттерн панели свойств DeepSeek: подпись
        // вторична, значение — главное). Тема учитывается: тёмная — светлее фона,
        // светлая — темнее фона.
        private static Color TextDim => Pal.IsDark ? Color.FromArgb(172, 181, 194) : Color.FromArgb(88, 96, 108);
        private static Color TextFaint => Pal.IsDark ? Color.FromArgb(128, 137, 152) : Color.FromArgb(112, 122, 136);
        private static Color Hairline => Pal.InputBorder;

        /// <summary>Шаг строки панели свойств (v2: «воздух» между полями — DeepSeek-ритм).</summary>
        public const int RowStep = 42;
        /// <summary>Колонка вводов (подписи слева, поле — справа, как до v2).</summary>
        public const int FieldX = 184;
        /// <summary>Ширина полного поля ввода (до правого края панели 384 − отступы).</summary>
        public const int FieldW = 168;

        public static Color DialogBg(ThemePalette pal) => pal.FormBg;

        /// <summary>Плоская «карточка»-контейнер: панель на тонкой границе.</summary>
        public static Panel Card()
        {
            return new Panel { BackColor = PanelBg, Padding = new Padding(0) };
        }

        // === v2: ХРОМ ПОЛЕЙ =================================================================
        // Панель-хост рисует подложки-«хром» ПОД каждым вводом (скруглённый прямоуголь-
        // ник), контрол сам без рамки и с BackColor == заливке хрома — визуально поле
        // «плавает» в скруглённой плашке. Реестр — ConditionalWeakTable (форма закрыта —
        // запись ушла, подписка host.Paint умерла вместе с панелью).
        private static readonly ConditionalWeakTable<Control, object> _chromeHosts = new ConditionalWeakTable<Control, object>();
        /// <summary>Tag-маркер ввода «в хроме»: ThemeManager.ApplyRecursive видит его и НЕ
        /// возвращает системную рамку FixedSingle (перекраска живого окна не ломает стиль).</summary>
        public const string FieldTag = "modern-field";
        /// <summary>Маркеры-меток: ThemeManager перекрашивает метки с ними в ПРИГЛУШЁННЫЙ/
        /// акцентный цвет (не в FormFg — ритм DeepSeek «подпись вторична» сохраняется
        /// и после первого ApplyFormTheme).</summary>
        public const string LabelTag = "modern-label";
        public const string LabelDimTag = "modern-label-dim";
        public const string LabelAccentTag = "modern-label-accent";

        /// <summary>Применить к панели-хосту: всем вводам — плоский стиль, панели —
        /// отрисовка скруглённых подложек. Вызывать ПОСЛЕ заполнения панели (перестройка
        /// секций — снова). Вложенные контейнеры (FlowLayoutPanel) — только перекраска.</summary>
        public static void Chrome(Panel host)
        {
            if (host == null || host.IsDisposed) return;
            if (!_chromeHosts.TryGetValue(host, out _))
            {
                _chromeHosts.Add(host, null);
                host.Paint += DrawChromeUnderInputs;
            }
            ChromeStyleInputs(host, host);
            host.Invalidate();
        }

        private static void ChromeStyleInputs(Panel host, Control root)
        {
            foreach (Control c in root.Controls)
            {
                if (IsChromeInput(c))
                {
                    StyleOne(c);
                    // фокус поля — акцентная рамка хрома: перерисовываем подложку
                    c.GotFocus += (s, e) => { try { host.Invalidate(); } catch { } };
                    c.LostFocus += (s, e) => { try { host.Invalidate(); } catch { } };
                }
                else if (c.HasChildren) ChromeStyleInputs(host, c); // вложенные строки-контейнеры
            }
        }

        private static bool IsChromeInput(Control c) => c is TextBox || c is NumericUpDown || c is ComboBox;

        private static void StyleOne(Control c)
        {
            c.Tag = FieldTag;
            try
            {
                c.BackColor = FieldBg;
                c.ForeColor = FieldFg;
                if (c is TextBoxBase tb) tb.BorderStyle = BorderStyle.None;
                if (c is NumericUpDown nud) nud.BorderStyle = BorderStyle.None;
                if (c is ComboBox cb) cb.FlatStyle = FlatStyle.Flat;
            }
            catch { /* перекраска стиля — не влияет на логику */ }
        }

        /// <summary>Чистая геометрия подложки строки — тот же прямоугольник, что рисует Chrome под вводом.
        /// Поле с клиентскими координатами (left, top, width, height) и прокрутка панели
        /// (scrollX/scrollY = host.AutoScrollPosition, при прокрутке вниз отрицательные).
        /// Выделена отдельно, чтобы самотест 68-И сверял рисовку с Bounds полей без Graphics.</summary>
        public static Rectangle RowPlateRect(int left, int top, int width, int height, int scrollX, int scrollY)
        {
            // ПАКЕТ 68-И: дети AutoScroll-панели УЖЕ сдвинуты прокруткой (WinForms двигает их Bounds),
            // поэтому scrollX/scrollY в координаты подложки НЕ добавляются: прежнее двойное смещение
            // и уводило подложку на дельту прокрутки. Параметры оставлены для сигнатуры самотеста.
            return new Rectangle(left - 8, top - 5, width + 16, height + 10);
        }

        private static void DrawChromeUnderInputs(object sender, PaintEventArgs e)
        {
            var host = sender as Panel;
            if (host == null || host.IsDisposed) return;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            // v68-И: геометрия подложки — единая чистая функция RowPlateRect (с учётом прокрутки);
            // рисование больше не пользуется TranslateTransform.
            var sp = host.AutoScrollPosition;
            var pal = ThemeManager.GetPalette(ThemeManager.CurrentDark);
            foreach (Control c in host.Controls)
            {
                if (!IsChromeInput(c)) continue;
                try
                {
                    if (!c.Visible || c.Width <= 0 || c.Height <= 0) continue;
                    var r = RowPlateRect(c.Left, c.Top, c.Width, c.Height, sp.X, sp.Y);
                    DrawInputChrome(g, c, r.X, r.Y, r.Width, r.Height, pal);
                }
                catch { /* пропущенный ввод не рушит панель */ }
            }
        }

        /// <summary>Одна подложка-«хром»: заливка + скругление 7 + граница (фокус — акцент).
        /// Публичная: ObjectProperties рисует те же плашки для вводов вне панели-хоста.</summary>
        public static void DrawInputChrome(Graphics g, Control c, int x, int y, int w, int h, ThemePalette pal)
        {
            bool focused = false;
            try { focused = c.Focused; } catch { }
            var rect = new Rectangle(x, y, w, h);
            using (var path = RoundedRect(rect, 7))
            {
                using (var br = new SolidBrush(pal.InputBg)) g.FillPath(br, path);
                using (var pen = new Pen(focused ? Accent : pal.InputBorder, focused ? 1.6f : 1f))
                    g.DrawPath(pen, path);
            }
        }

        /// <summary>Шапка окна-редактора: превью объекта/связи (тот же рендер, что в
        /// палитре сайдбара), имя (Semibold 13), пилюля-тип, служебная строка и ✕.
        /// Высота 68; Dock = Top. preview может быть null — рисуется глиф-квадрат.</summary>
        public static Panel Header(Form owner, Image preview, string title, string kindText, string meta)
        {
            var pal = ThemeManager.GetPalette(ThemeManager.CurrentDark);
            var head = new Panel { Height = 68, Dock = DockStyle.Top, BackColor = pal.FormBg };
            head.Paint += (s, e) =>
            {
                using (var pen = new Pen(Hairline))
                    e.Graphics.DrawLine(pen, 0, head.Height - 1, head.Width, head.Height - 1);
                using (var br = new SolidBrush(Accent))
                    e.Graphics.FillRectangle(br, 0, 0, 3, head.Height - 1);
            };

            var pic = new PictureBox
            {
                Image = preview,
                SizeMode = PictureBoxSizeMode.Zoom,
                Bounds = new Rectangle(16, 10, 48, 48),
                BackColor = Color.Transparent,
            };
            if (preview == null)
            {
                pic.Paint += (s, e) =>
                {
                    e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    using (var pen = new Pen(FieldFg, 1.6f))
                        e.Graphics.DrawRectangle(pen, 6, 6, pic.Width - 12, pic.Height - 12);
                };
            }
            head.Controls.Add(pic);

            var lblTitle = new Label
            {
                Text = title,
                Font = new Font("Segoe UI Semibold", 13f),
                ForeColor = TextMain,
                AutoSize = false,
                Bounds = new Rectangle(76, 8, 420, 26),
                TextAlign = ContentAlignment.MiddleLeft,
            };
            head.Controls.Add(lblTitle);

            var badge = new Label
            {
                Text = KindTitle(kindText),
                Font = new Font("Segoe UI Semibold", 8.25f),
                ForeColor = Accent,
                AutoSize = false,
                Bounds = new Rectangle(76, 36, 260, 18),
                TextAlign = ContentAlignment.MiddleLeft,
                Tag = LabelAccentTag,
            };
            head.Controls.Add(badge);

            var lblMeta = new Label
            {
                Text = meta ?? "",
                Font = new Font("Consolas", 8f),
                ForeColor = TextFaint,
                AutoSize = false,
                Bounds = new Rectangle(76, 54, 420, 14),
                TextAlign = ContentAlignment.MiddleLeft,
                Visible = !string.IsNullOrEmpty(meta),
                Tag = LabelDimTag,
            };
            head.Controls.Add(lblMeta);

            var close = new Button
            {
                Text = "✕",
                Font = new Font("Segoe UI", 10f),
                FlatStyle = FlatStyle.Flat,
                ForeColor = TextFaint,
                BackColor = pal.FormBg,
                Size = new Size(34, 34),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
            };
            close.FlatAppearance.BorderSize = 0;
            close.MouseEnter += (s, e) => { close.ForeColor = Color.FromArgb(235, 90, 80); };
            close.MouseLeave += (s, e) => { close.ForeColor = TextFaint; };
            close.Click += (s, e) => owner.Close();
            close.Location = new Point(Math.Max(60, head.Width - close.Width - 10), 10);
            head.Controls.Add(close);
            head.Resize += (s, e) => close.Location = new Point(head.Width - close.Width - 10, 10);
            return head;
        }

        /// <summary>Сегментный переключатель вместо TabControl: плоские кнопки с
        /// акцентной подсветкой активной вкладки. Возвращает панель (Dock=Top, 44px);
        /// select(i) — программный выбор вкладки (подсветка + колбэк).</summary>
        public static Panel Segmented(string[] captions, Action<int> onSelect, out Action<int> select)
        {
            var pal = ThemeManager.GetPalette(ThemeManager.CurrentDark);
            var bar = new Panel { Height = 44, Dock = DockStyle.Top, BackColor = pal.FormBg };
            var buttons = new Button[captions.Length];
            Action<int> apply = idx =>
            {
                for (int i = 0; i < buttons.Length; i++)
                {
                    bool active = i == idx;
                    var b = buttons[i];
                    b.ForeColor = active ? Accent : TextDim;
                    b.Font = new Font(active ? "Segoe UI Semibold" : "Segoe UI", 10f);
                    b.BackColor = pal.FormBg;
                    b.Tag = active ? (object)1 : null;
                    b.Invalidate();
                }
            };
            Action<int> selectImpl = i => { apply(i); onSelect(i); };
            int x = 14;
            for (int i = 0; i < captions.Length; i++)
            {
                int idx = i;
                var b = new Button
                {
                    Text = captions[i],
                    FlatStyle = FlatStyle.Flat,
                    AutoSize = false,
                    Size = new Size(Math.Max(96, TextRenderer.MeasureText(captions[i], new Font("Segoe UI Semibold", 10f)).Width + 34), 36),
                    Location = new Point(x, 4),
                    BackColor = pal.FormBg,
                    ForeColor = TextDim,
                    Cursor = Cursors.Hand,
                };
                b.FlatAppearance.BorderSize = 0;
                b.FlatAppearance.MouseOverBackColor = pal.MenuHover;
                // активная вкладка: акцентная нижняя полоса 2px (индикатор — перерисовка кнопки)
                b.Paint += (s, e) =>
                {
                    if (b.Tag != null)
                        using (var br = new SolidBrush(Accent))
                            e.Graphics.FillRectangle(br, 4, b.Height - 3, b.Width - 8, 2);
                };
                b.Click += (s, e) => selectImpl(idx);
                buttons[i] = b;
                bar.Controls.Add(b);
                x += b.Width + 6;
            }
            apply(0);
            select = selectImpl;
            return bar;
        }

        /// <summary>v2: секция-минимум в стиле панели DeepSeek — приглушённый капс-
        /// заголовок + волосяная линия; стрелка свёртывания справа. БЕЗ акцентной
        /// плашки и заливки — «воздушные» группы. Геометрия ряда — высота 28.</summary>
        public static Panel SectionBar(string title, int width, bool open, Action onToggle)
        {
            var p = new Panel { Width = Math.Max(140, width), Height = 28, BackColor = Color.Transparent, Margin = new Padding(0, 10, 0, 6) };
            p.Paint += (s, e) =>
            {
                using (var pen = new Pen(Hairline)) e.Graphics.DrawLine(pen, 0, p.Height - 1, p.Width, p.Height - 1);
            };
            var t = new Label
            {
                Text = title.ToUpperInvariant(),
                AutoSize = false,
                Width = Math.Max(110, p.Width - 40),
                Height = 18,
                Font = new Font("Segoe UI Semibold", 8.75f),
                ForeColor = TextFaint,
                Location = new Point(2, 4),
                TextAlign = ContentAlignment.MiddleLeft,
                Tag = LabelDimTag,
            };
            p.Controls.Add(t);
            if (onToggle != null)
            {
                var arrow = new Label
                {
                    Text = open ? "▾" : "▸",
                    AutoSize = false,
                    Size = new Size(18, 18),
                    Font = new Font("Segoe UI", 9.5f),
                    ForeColor = TextFaint,
                    Location = new Point(p.Width - 22, 3),
                    TextAlign = ContentAlignment.MiddleLeft,
                };
                arrow.Click += (s, e) => onToggle();
                t.Click += (s, e) => onToggle();
                p.Click += (s, e) => onToggle();
                arrow.Cursor = Cursors.Hand; t.Cursor = Cursors.Hand; p.Cursor = Cursors.Hand;
                p.Controls.Add(arrow);
            }
            // клик по пустому месту полосы тоже сворачивает (секция — вся интерактивна)
            return p;
        }

        /// <summary>Подпись поля (v2): слева, приглушённая (значение — главное),
        /// АВТО-ШИРИНА до maxW, длинные подписи переносятся на 2 строки и НЕ обреза-
        /// ются. Высота выровнена под строку с хром-полем (RowStep).</summary>
        public static Label PropLabel(string text, int y, int maxW = 172)
        {
            var f = new Font("Segoe UI", 9f); // живёт дольше метода (владелец — Label)
            // Count the real number of wrapped lines: the old width-only heuristic supported two lines at
            // most and cut longer captions mid-word («Мин. напор при перегрузке, % (не использует…»).
            int lineH = Math.Max(1, TextRenderer.MeasureText("Ag", f).Height);
            var measured = TextRenderer.MeasureText(text, f, new Size(maxW - 8, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl);
            int lines = Math.Max(1, (measured.Height + lineH / 2) / lineH);
            // 1 line keeps the old 30 px, 2 lines 34 px; every further line adds one text row.
            int height = lines == 1 ? 30 : 34 + (lines - 2) * 14;
            return new Label
            {
                Text = text,
                AutoSize = false,
                Width = maxW,
                Height = height,
                Location = new Point(2, lines > 1 ? y + 4 : y + 6),
                TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = TextDim,
                Font = f,
                Tag = LabelTag,
            };
        }

        /// <summary>Стиль поля ввода: плоский Inputs + подсветка фокуса (Enter/Leave).</summary>
        public static void ApplyInput(Control c)
        {
            c.BackColor = FieldBg;
            c.ForeColor = FieldFg;
            if (c is TextBoxBase tb) tb.BorderStyle = BorderStyle.None;
            c.Enter += (s, e) => { try { c.BackColor = ThemeManager.GetPalette(ThemeManager.CurrentDark).MenuHover; } catch { } };
            c.Leave += (s, e) => { try { c.BackColor = FieldBg; } catch { } };
        }

        /// <summary>Плоская скруглённая кнопка с ховером (v2: Region-скругление,
        /// плоская заливка; primary — акцент).</summary>
        public static Button Button(string text, int x, int y, int w, int h, Color? back = null, bool primary = false)
        {
            var pal = ThemeManager.GetPalette(ThemeManager.CurrentDark);
            var b = new Button
            {
                Text = text,
                Location = new Point(x, y),
                Size = new Size(w, h),
                FlatStyle = FlatStyle.Flat,
                BackColor = back ?? (primary ? Accent : pal.ButtonBg),
                ForeColor = primary ? Color.White : pal.ButtonFg,
                Cursor = Cursors.Hand,
                Font = new Font(primary ? "Segoe UI Semibold" : "Segoe UI", 9.5f),
            };
            b.FlatAppearance.BorderSize = 0;
            var baseColor = b.BackColor;
            var hoverColor = primary ? AccentHover : pal.MenuHover;
            b.FlatAppearance.MouseOverBackColor = hoverColor;
            b.FlatAppearance.MouseDownBackColor = hoverColor;
            RoundButton(b, 8);
            return b;
        }

        /// <summary>Скруглить кнопку через Region (пересоздаётся при Resize).</summary>
        public static void RoundButton(Button b, int radius)
        {
            try
            {
                int r = Math.Max(2, Math.Min(radius, Math.Min(b.Width, b.Height) / 2));
                using (var path = RoundedRect(new Rectangle(0, 0, b.Width - 1, b.Height - 1), r))
                    b.Region = new Region(path);
                b.Resize += (s, e) =>
                {
                    try
                    {
                        int r2 = Math.Max(2, Math.Min(radius, Math.Min(b.Width, b.Height) / 2));
                        using (var p2 = RoundedRect(new Rectangle(0, 0, b.Width - 1, b.Height - 1), r2))
                            b.Region = new Region(p2);
                    }
                    catch { }
                };
            }
            catch { /* Region на нулевом размере — кнопка просто прямоугольная */ }
        }

        /// <summary>Строка-«плашка» действия внизу панели свойств: контейнер высотой
        /// 58 с волосяной линией сверху и кнопками, выровненными вправо (Dock=Bottom).</summary>
        public static Panel ActionsBar(params Button[] buttons)
        {
            var pal = ThemeManager.GetPalette(ThemeManager.CurrentDark);
            var bar = new Panel { Dock = DockStyle.Bottom, Height = 60, BackColor = pal.PanelBg, Padding = new Padding(12, 12, 12, 12) };
            bar.Paint += (s, e) =>
            {
                using (var pen = new Pen(Hairline)) e.Graphics.DrawLine(pen, 0, 0, bar.Width, 0);
            };
            int x = bar.Padding.Right;
            for (int i = buttons.Length - 1; i >= 0; i--)
            {
                var b = buttons[i];
                b.Anchor = AnchorStyles.Top | AnchorStyles.Right;
                x += 0;
                b.Location = new Point(bar.Width - x - b.Width, (bar.Height - b.Height) / 2);
                bar.Controls.Add(b);
                x += b.Width + 8;
            }
            bar.Resize += (s, e) =>
            {
                int xx = bar.Padding.Right;
                for (int i = buttons.Length - 1; i >= 0; i--)
                {
                    var b = buttons[i];
                    b.Location = new Point(bar.Width - xx - b.Width, (bar.Height - b.Height) / 2);
                    xx += b.Width + 8;
                }
            };
            return bar;
        }

        /// <summary>v2 (настройки): левое меню-разделов «как у DeepSeek» — узкий столбец
        /// плоских пунктов; активный — текст акцентом. Замена ленты TabControl.</summary>
        public static Panel NavList(string[] captions, Action<int> onSelect, out Action<int> select)
        {
            var pal = ThemeManager.GetPalette(ThemeManager.CurrentDark);
            var nav = new Panel { Dock = DockStyle.Left, Width = 168, BackColor = pal.FormBg, Padding = new Padding(8, 10, 6, 10) };
            nav.Paint += (s, e) =>
            {
                using (var pen = new Pen(Hairline)) e.Graphics.DrawLine(pen, nav.Width - 1, 0, nav.Width - 1, nav.Height);
            };
            var items = new Label[captions.Length];
            int[] active = { -1 };
            Action<int> apply = idx =>
            {
                active[0] = idx;
                for (int i = 0; i < items.Length; i++)
                {
                    bool on = i == idx;
                    var it = items[i];
                    if (it == null) continue;
                    it.ForeColor = on ? Accent : TextDim;
                    it.Font = new Font(on ? "Segoe UI Semibold" : "Segoe UI", 9.5f);
                    it.BackColor = on ? pal.MenuHover : pal.FormBg;
                    it.Tag = on ? (object)LabelAccentTag : (object)LabelTag; // защита от перекраски темой
                    it.Invalidate();
                }
                nav.Invalidate(); // маркер активного пункта
            };
            Action<int> selectImpl = i => { apply(i); onSelect(i); };
            int yy = nav.Padding.Top;
            for (int i = 0; i < captions.Length; i++)
            {
                int idx = i;
                var it = new Label
                {
                    Text = captions[i],
                    AutoSize = false,
                    Width = nav.Width - nav.Padding.Horizontal,
                    Height = 32,
                    Location = new Point(nav.Padding.Left, yy),
                    TextAlign = ContentAlignment.MiddleLeft,
                    ForeColor = TextDim,
                    BackColor = pal.FormBg,
                    Cursor = Cursors.Hand,
                    Padding = new Padding(8, 0, 0, 0),
                };
                it.Click += (s, e) => selectImpl(idx);
                items[i] = it;
                nav.Controls.Add(it);
                yy += 34;
            }
            // маркер активного пункта: акцентная полоса слева (фирменный приём)
            nav.Paint += (s, e) =>
            {
                int a = active[0];
                if (a >= 0 && a < items.Length && items[a] != null)
                    using (var br = new SolidBrush(Accent))
                        e.Graphics.FillRectangle(br, items[a].Left - 2, items[a].Top + 6, 3, 20);
            };
            apply(0);
            select = selectImpl;
            return nav;
        }

        /// <summary>Подсказка-«коллаут» под полем: закруглённая плашка с i и текстом.</summary>
        public static Panel HintBox(string text, int width, int height)
        {
            var p = new Panel { Width = width, Height = height, BackColor = Color.Transparent, Margin = new Padding(0, 6, 0, 6) };
            p.Paint += (s, e) =>
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (var path = RoundedRect(new Rectangle(0, 0, p.Width - 1, p.Height - 1), 6))
                using (var pen = new Pen(Hairline))
                    e.Graphics.DrawPath(pen, path);
                // маркер «i» слева
                using (var f = new Font("Segoe UI Semibold", 8.5f))
                using (var br = new SolidBrush(Accent))
                    e.Graphics.DrawString("i", f, br, 6, (p.Height - 14) / 2);
            };
            var lbl = new Label
            {
                Text = text,
                AutoSize = false,
                Bounds = new Rectangle(20, 2, width - 28, height - 6),
                Font = new Font("Segoe UI", 7.75f),
                ForeColor = TextFaint,
            };
            p.Controls.Add(lbl);
            return p;
        }

        internal static GraphicsPath RoundedRect(Rectangle r, int radius)
        {
            var path = new GraphicsPath();
            int d = radius * 2;
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseAllFigures();
            return path;
        }

        /// <summary>Заголовок типа в пилюле: «Насос» → «Насос» (первые буквы капсом).</summary>
        public static string KindTitle(string kind)
        {
            string k = (kind ?? "").Trim();
            if (k.Length == 0) return "";
            return char.ToUpperInvariant(k[0]) + k.Substring(1);
        }
    }
}
