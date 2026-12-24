

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace TechScheme
{
    // ========================================================================
    // BUDcad 2.2 — v1 (19:1x 16.11.2026): ThemeManager — единый кэш GDI-объектов
    // и палитра темы. Решение владельца (мысли 18:5x 16.11): в горячем OnPaint
    // НЕТ new Pen / new SolidBrush / new Font — только кэш.
    // Кэш живёт до конца процесса (осознанное решение: GDI-ручки не текут,
    // объекты переиспользуются; контроль — ThemeManager.CacheCount, виден в FPS).
    // ПРАВИЛО: у кэшированного пера/кисти НЕЛЬЗЯ менять Color (объект общий);
    // динамический цвет вычисляется как Color (struct — дёшево), перо берётся из кэша.
    // ========================================================================
    // ========================================================================
    // R45-1 (SP0-TAIL-1): ThemePalette — централизованная палитра тёмной темы.
    // Значения зеркалят существующие константы тёмной темы (BgColor/TextColor/
    // GridColor PinchStudio) — новых значений нет. Потребители мигрируют поэтапно;
    // в R45 подключено только меню MainForm. ThemeManager — кэш GDI-объектов.
    // ========================================================================
    public static class ThemeMenuPalette
    {
        // Ж14 (W-0): источник — palette.json (секция menu), сгенерированный из этих же
        // литералов. Фолбэк на литералы — бит-в-бит прежние значения (сбой чтения не
        // ломает UI и не влияет на расчёт).
        public static readonly Color MenuBg;
        public static readonly Color MenuFg;
        public static readonly Color MenuItemHover;
        public static readonly Color MenuBorder;
        public static readonly Color StatusOk;
        public static readonly Color StatusWarn;
        public static readonly Color StatusError;
        public static readonly Color StatusNeutral;

        static ThemeMenuPalette()
        {
            MenuBg = ThemePaletteSource.GetColor(Color.FromArgb(30, 33, 40), "menu", "bg");
            MenuFg = ThemePaletteSource.GetColor(Color.FromArgb(230, 235, 240), "menu", "fg");
            MenuItemHover = ThemePaletteSource.GetColor(Color.FromArgb(50, 55, 65), "menu", "itemHover");
            MenuBorder = ThemePaletteSource.GetColor(Color.FromArgb(60, 65, 75), "menu", "border");
            StatusOk = ThemePaletteSource.GetColor(Color.FromArgb(80, 200, 120), "menu", "statusOk");
            StatusWarn = ThemePaletteSource.GetColor(Color.FromArgb(240, 180, 60), "menu", "statusWarn");
            StatusError = ThemePaletteSource.GetColor(Color.FromArgb(220, 80, 80), "menu", "statusError");
            StatusNeutral = ThemePaletteSource.GetColor(Color.FromArgb(130, 145, 165), "menu", "statusNeutral");
        }

        /// <summary>Тёмная тема меню: фон, текст, ховеры и разделители (R45--1).
        /// З149: пунктам и всем вложенным DropDownItems проставляется светлый ForeColor —
        /// без этого системный тёмный текст ложится на тёмный фон DarkColorTable.</summary>
        public static void ApplyDarkMenu(System.Windows.Forms.MenuStrip menu)
        {
            menu.BackColor = MenuBg;
            menu.ForeColor = MenuFg;
            menu.Renderer = new DarkMenuRenderer();
            ApplyItemForeColor(menu.Items);
        }

        /// <summary>З149: рекурсивно выставить светлый ForeColor всем пунктам меню
        /// (выпадающие списки не входят в дерево Controls формы и ApplyRecursive их не красит).</summary>
        private static void ApplyItemForeColor(System.Windows.Forms.ToolStripItemCollection items)
        {
            foreach (System.Windows.Forms.ToolStripItem item in items)
            {
                item.ForeColor = MenuFg;
                var drop = item as System.Windows.Forms.ToolStripMenuItem;
                if (drop != null && drop.HasDropDownItems) ApplyItemForeColor(drop.DropDownItems);
            }
        }
    }

    /// <summary>Рендерер тёмного меню: фон/ховер пунктов, разделители (R45-1).
    /// З149: OnRenderItemText — светлый текст на тёмном фоне (пункты читались тёмным по тёмному).</summary>
    internal class DarkMenuRenderer : System.Windows.Forms.ToolStripProfessionalRenderer
    {
        protected override void OnRenderMenuItemBackground(System.Windows.Forms.ToolStripItemRenderEventArgs e)
        {
            var rc = new Rectangle(2, 0, e.Item.Width - 4, e.Item.Height);
            using (var brush = new SolidBrush(e.Item.Selected ? ThemeMenuPalette.MenuItemHover : ThemeMenuPalette.MenuBg))
                e.Graphics.FillRectangle(brush, rc);
        }

        protected override void OnRenderSeparator(System.Windows.Forms.ToolStripSeparatorRenderEventArgs e)
        {
            using (var pen = new Pen(ThemeMenuPalette.MenuBorder))
                e.Graphics.DrawLine(pen, 30, e.Item.Height / 2, e.Item.Width - 4, e.Item.Height / 2);
        }

        protected override void OnRenderItemText(System.Windows.Forms.ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = ThemeMenuPalette.MenuFg; // З149: светлый текст на тёмном фоне
            base.OnRenderItemText(e);
        }
    }

    public static class ThemeManager
    {
        private static readonly object _sync = new object();
        private static readonly Dictionary<string, object> _cache = new Dictionary<string, object>();

        /// <summary>Кэш по строковому ключу: фабрика вызывается один раз на ключ. Потокобезопасно.</summary>
        public static T GetOrCreate<T>(string key, Func<T> factory) where T : class
        {
            lock (_sync)
            {
                object found;
                if (_cache.TryGetValue(key, out found)) return (T)found;
                var created = factory();
                _cache[key] = created;
                return created;
            }
        }

        /// <summary>Кэшированное перо: ключ = ширина + ARGB.</summary>
        public static Pen Pen(Color color, float width)
        {
            return GetOrCreate("pen:" + width.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + color.ToArgb(), () => new Pen(color, width));
        }

        /// <summary>Кэшированная сплошная кисть: ключ = ARGB.</summary>
        public static SolidBrush Brush(Color color)
        {
            return GetOrCreate("brush:" + color.ToArgb(), () => new SolidBrush(color));
        }

        /// <summary>Кэшированный шрифт без стиля (Regular).</summary>
        public static Font Font(string family, float size)
        {
            return Font(family, size, FontStyle.Regular);
        }

        /// <summary>Кэшированный шрифт: ключ = семейство/размер/стиль.</summary>
        public static Font Font(string family, float size, FontStyle style)
        {
            return GetOrCreate("font:" + family + ":" + size.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + (int)style, () => new Font(family, size, style));
        }

        /// <summary>Число кэшированных объектов (диагностика; показывается в FPS-счётчике).</summary>
        public static int CacheCount
        {
            get { lock (_sync) return _cache.Count; }
        }

        // v2.2-v3 (решение владельца PSR I.7, 12:34 17.11): тёмная тема канвы — ПЕРЕКЛЮЧАЕМАЯ.
        public static ThemePalette GetPalette(bool dark)
        {
            return dark ? ThemePalette.Dark : ThemePalette.Light;
        }

        // v58.8.8: кэша градиентов НЕТ — кисть создаётся на каждый вызов.
        // Поля _grad/_gradPending/GradLimit оставлены для совместимости Count/Dispose.
        private static readonly Dictionary<string, object> _grad = new Dictionary<string, object>();
        private static readonly List<object> _gradPending = new List<object>();
        private const int GradLimit = 2048;

        /// <summary>v58.8.8: квантование вверх кратно 64, но нижний кламп 16 (не 64).</summary>
        public static int Quant64(float v)
        {
            return Math.Max(16, ((int)Math.Ceiling(v / 64f)) * 64);
        }

        /// <summary>Число кэшированных градиентных кистей (диагностика).</summary>
        public static int GradientCount
        {
            get { lock (_sync) return _grad.Count; }
        }

        /// <summary>Кэшированный линейный градиент: ключ = ARGB1:ARGB2:QW:QH:направление.
        /// Матрица кисти всегда перенесена в координаты rect — использовать сразу после выдачи.</summary>
        public static LinearGradientBrush Gradient(Color c1, Color c2, RectangleF rect, bool horizontal)
        {
            // w30: кэш градиентов УБРАН (возврат к семантике 2.1) — новая кисть на каждый
            // вызов, сразу на фактический rect: нет WrapMode-сеттера, нет переноса матрицы,
            // нет переполнения и pending-диспоза. Исключение «set_WrapMode: Parameter is
            // not valid» у владельца не может больше возникнуть — общих нативных объектов
            // между кадрами нет. Когда сцена вырастет — кэш вернём на проверенной механике.
            return new LinearGradientBrush(rect, c1, c2,
                horizontal ? LinearGradientMode.Horizontal : LinearGradientMode.Vertical);
        }

        // === v2.2-v6: цвет теплокарты (чистая логика, тестируется на Linux) ============
        // 0 → холод (60,130,245), 0.5 → тёплый (245,190,60), 1 → горячий (235,60,50); вне [0,1] — clamp.
        public static Color HeatColor(double t01)
        {
            double t = Math.Max(0.0, Math.Min(1.0, t01));
            if (t < 0.5)
            {
                double k = t / 0.5;
                return Color.FromArgb((int)(60 + (245 - 60) * k), (int)(130 + (190 - 130) * k), (int)(245 + (60 - 245) * k));
            }
            double k2 = (t - 0.5) / 0.5;
            return Color.FromArgb((int)(245 + (235 - 245) * k2), (int)(190 + (60 - 190) * k2), (int)(60 + (50 - 60) * k2));
        }

        // === v2.2-v8: кэш спрайтов-иконок (render-to-texture один раз по ключу) ============
        // «Дешёвое решение» владельца: плоские иконки рендерятся в bitmap один раз по ключу
        // (тип × состояние × выделение), в кадре — ОДИН DrawImage вместо ~12 примитивов.
        // Бейков под углы НЕТ: иконки не ориентированы по трубе. Хранилище object —
        // инициализация типа без System.Drawing.Common (эталоны на Linux).
        private static readonly Dictionary<string, object> _sprites = new Dictionary<string, object>();
        private const int SpriteLimit = 256;

        /// <summary>Число кэшированных спрайтов (диагностика).</summary>
        public static int SpriteCount { get { lock (_sync) return _sprites.Count; } }

        /// <summary>Спрайт: рендер один раз на ключ; лимит 256 — при переполнении полное
        /// пересоздание (спрайт используется сразу после выдачи в том же кадре — безопасно).</summary>
        public static Bitmap GetSprite(string key, int w, int h, Action<Graphics> draw)
        {
            lock (_sync)
            {
                object found;
                if (_sprites.TryGetValue(key, out found)) return (Bitmap)found;
                if (_sprites.Count >= SpriteLimit)
                {
                    foreach (var ob in _sprites.Values) { try { ((Bitmap)ob).Dispose(); } catch { } }
                    _sprites.Clear();
                }
                var bmp = new Bitmap(w, h);
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    draw(g);
                }
                _sprites[key] = bmp;
                return bmp;
            }
        }

        // === v2.3-w1: тёмная тема ФОРМ (WinForms-only код — не тестируется на Linux) =========
        // Ключ — существующий DisplaySettings.ThemeDark. Светлая тема = системные цвета (дефолт).
        public static bool CurrentDark { get; private set; }

        private static object _darkRenderer; // ToolStripProfessionalRenderer (WinForms-тип)

        /// <summary>Установить тёмную тему И перекрасить все открытые формы.</summary>
        public static void SetDark(bool dark)
        {
            if (CurrentDark == dark) return;
            CurrentDark = dark;
            _themeMarker = new object(); // новая «эталонная» перекраска для всех форм
            ApplyToOpenForms();
        }

        public static void ApplyToOpenForms()
        {
            try
            {
                foreach (System.Windows.Forms.Form f in System.Windows.Forms.Application.OpenForms)
                    ApplyFormTheme(f);
            }
            catch (Exception exTheme5832) { SessionLog.Write("ТЕМА: перекраска открытых форм не завершена — " + exTheme5832.Message); } // v58.3.2 (С2): было catch {} — UI не роняется, сбой виден в журнале
        }

        private static object _themeMarker;          // маркер «эталонной» перекраски
        private static readonly Dictionary<object, object> _themed = new Dictionary<object, object>();
        private static bool _idleInstalled;

        /// <summary>Ленивая установка idle-хука: покраска вновь открытых форм, когда очередь
        /// сообщений опустеет. Единая точка — правки 32 конструкторов не требуются.</summary>
        public static void InstallIdleHook()
        {
            if (_idleInstalled) return;
            _idleInstalled = true;
            System.Windows.Forms.Application.Idle += (s, e) => ApplyToOpenForms();
        }

        /// <summary>Применить тему к форме (перекраска не чаще одного маркера).</summary>
        public static void ApplyFormTheme(System.Windows.Forms.Form form)
        {
            if (form == null || form.IsDisposed) return;
            if (CurrentDark)
            {
                object mk;
                if (!(_themed.TryGetValue(form, out mk) && ReferenceEquals(mk, _themeMarker)))
                {
                    ApplyToControls(form);
                    if (_themed.Count > 64)
                    {
                        var keys = new List<object>(_themed.Keys);
                        foreach (var k in keys) if (((System.Windows.Forms.Form)k).IsDisposed) _themed.Remove(k);
                    }
                    _themed[form] = _themeMarker;
                }
            }
            else if (_themed.Count > 0) { _themed.Clear(); }
            TryDarkTitleBar(form, CurrentDark);
            // v2.3-w2: единый шрифтовой ритм — Segoe UI 9pt для форм с системным дефолтом (8.25pt)
            if (form.Font == null || form.Font.Size <= 8.4f) form.Font = Font("Segoe UI", 9f);
        }

        private static void TryDarkTitleBar(System.Windows.Forms.Form form, bool on)
        {
            try
            {
                if (!form.IsHandleCreated) form.HandleCreated += (s, e) => TryDarkTitleBar(form, on);
                if (!form.IsHandleCreated) return;
                int attr = 20; // DWMWA_USE_IMMERSIVE_DARK_MODE
                bool val = on;
                try { DwmSetWindowAttribute(form.Handle, attr, ref val, 4); }
                catch { DwmSetWindowAttribute(form.Handle, 19, ref val, 4); } // атрибут 19 — прежний ID той же функции (Win10 pre-2004)
            }
            catch (Exception exDwm5832) { SessionLog.Write("ТЕМА: тёмный заголовок не применён — " + exDwm5832.Message); } // v58.3.2 (С2): было catch {} — старые Windows/отсутствие dwmapi, молча, но с записью
        }

        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(System.IntPtr hwnd, int attr, ref bool value, int size);

        /// <summary>Рекурсивная перекраска дерева контролов по палитре.</summary>
        public static void ApplyToControls(System.Windows.Forms.Control root)
        {
            ThemePalette pal = GetPalette(true);
            ApplyRecursive(root, pal);
        }

        private static void ApplyRecursive(System.Windows.Forms.Control c, ThemePalette pal)
        {
            if (c is System.Windows.Forms.Form)
            {
                c.BackColor = pal.FormBg; c.ForeColor = pal.FormFg;
            }
            else if (c is System.Windows.Forms.MenuStrip || c is System.Windows.Forms.ToolStrip ||
                     c is System.Windows.Forms.StatusStrip || c is System.Windows.Forms.ContextMenuStrip)
            {
                var ts = (System.Windows.Forms.ToolStrip)c;
                ts.BackColor = pal.MenuBg; ts.ForeColor = pal.MenuFg;
                if (_darkRenderer == null) _darkRenderer = new DarkToolStripRenderer();
                ts.Renderer = (System.Windows.Forms.ToolStripRenderer)_darkRenderer;
            }
            else if (c is System.Windows.Forms.TabControl)
            {
                // v58.9.177 (доставка 25.12, читаемость форм — ТЗ W-3 6.3 «нет светлых
                // окон»): полоса вкладок TabControl оставалась системно-светлой в тёмной
                // теме (DisplaySettingsForm/ObjectPropertiesForm/ConnectionPropertiesForm
                // — 6 использований). Красим как панель.
                c.BackColor = pal.PanelBg; c.ForeColor = pal.FormFg;
            }
            else if (c is System.Windows.Forms.Panel || c is System.Windows.Forms.GroupBox ||
                     c is System.Windows.Forms.SplitContainer || c is System.Windows.Forms.TabPage)
            {
                c.BackColor = pal.PanelBg; c.ForeColor = pal.FormFg;
            }
            else if (c is System.Windows.Forms.Label || c is System.Windows.Forms.LinkLabel)
            {
                var tag11 = c.Tag as string; // v2.3-w11: фирменные метки сайдбара — не перекрашивать
                if (tag11 == "section") c.ForeColor = SidebarSectionColor(true);
                else if (tag11 == "sidebar-header") c.ForeColor = Color.White;
                // Доставка 27.12 (ModernUi v2): приглушённые подписи/заголовки секций панели
                // свойств НЕ перекрашиваются в FormFg (иначе DeepSeek-ритм «подпись вторична»
                // пропадает при первом ApplyFormTheme); акцентные (пилюли типа, активные
                // пункты меню) — цвет акцента.
                else if (tag11 == ModernUi.LabelTag) c.ForeColor = pal.IsDark ? Color.FromArgb(172, 181, 194) : Color.FromArgb(88, 96, 108);
                else if (tag11 == ModernUi.LabelDimTag) c.ForeColor = pal.IsDark ? Color.FromArgb(128, 137, 152) : Color.FromArgb(112, 122, 136);
                else if (tag11 == ModernUi.LabelAccentTag) c.ForeColor = ThemePaletteSource.GetColor(Color.FromArgb(0, 150, 136), "forms", "accents", "accent");
                else c.ForeColor = pal.FormFg;
            }
            else if (c is System.Windows.Forms.Button)
            {
                var b = (System.Windows.Forms.Button)c;
                b.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
                b.FlatAppearance.BorderColor = pal.InputBorder;
                b.FlatAppearance.MouseOverBackColor = pal.MenuHover;
                b.BackColor = pal.ButtonBg; b.ForeColor = pal.ButtonFg;
            }
            else if (c is System.Windows.Forms.TextBox || c is System.Windows.Forms.NumericUpDown ||
                     c is System.Windows.Forms.DateTimePicker || c is System.Windows.Forms.MaskedTextBox)
            {
                c.BackColor = pal.InputBg; c.ForeColor = pal.InputFg;
                // Доставка 27.12 (ModernUi v2): поля «в хроме» — БЕЗ системной рамки
                // (подложку-плашку рисует ModernUi.Chrome на панели-хосте); маркер — Tag.
                if (c.Tag as string == ModernUi.FieldTag)
                {
                    if (c is System.Windows.Forms.NumericUpDown nudF) nudF.BorderStyle = System.Windows.Forms.BorderStyle.None;
                }
                else if (c is System.Windows.Forms.TextBoxBase tb) tb.BorderStyle = System.Windows.Forms.BorderStyle.FixedSingle;
            }
            else if (c is System.Windows.Forms.ComboBox)
            {
                var cb = (System.Windows.Forms.ComboBox)c;
                cb.BackColor = pal.InputBg; cb.ForeColor = pal.InputFg;
                cb.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            }
            else if (c is System.Windows.Forms.CheckBox || c is System.Windows.Forms.RadioButton)
            {
                c.ForeColor = pal.FormFg;
            }
            else if (c is System.Windows.Forms.ListBox lbx)
            {
                lbx.BackColor = pal.InputBg; lbx.ForeColor = pal.InputFg;
                lbx.BorderStyle = System.Windows.Forms.BorderStyle.FixedSingle;
            }
            else if (c is System.Windows.Forms.DataGridView dg)
            {
                dg.BackgroundColor = pal.GridBg;
                dg.GridColor = pal.InputBorder;
                dg.EnableHeadersVisualStyles = false;
                dg.DefaultCellStyle.BackColor = pal.InputBg;
                dg.DefaultCellStyle.ForeColor = pal.InputFg;
                dg.DefaultCellStyle.SelectionBackColor = Color.FromArgb(40, 60, 90);
                dg.ColumnHeadersDefaultCellStyle.BackColor = pal.GridHeader;
                dg.ColumnHeadersDefaultCellStyle.ForeColor = pal.FormFg;
                dg.RowHeadersDefaultCellStyle.BackColor = pal.GridHeader;
                dg.RowHeadersDefaultCellStyle.ForeColor = pal.FormFg;
                dg.BorderStyle = System.Windows.Forms.BorderStyle.FixedSingle;
            }
            else if (c is System.Windows.Forms.ListView lv)
            {
                lv.BackColor = pal.InputBg; lv.ForeColor = pal.InputFg;
            }
            else if (c is System.Windows.Forms.TreeView tv)
            {
                tv.BackColor = pal.PanelBg; tv.ForeColor = pal.FormFg;
            }
            foreach (System.Windows.Forms.Control child in c.Controls) ApplyRecursive(child, pal);
        }

        /// <summary>Цвет состояния арматуры по уровню открытия ×10 (чистая логика, clamp 0..10).</summary>
        public static Color FittingStateColor(int level10)
        {
            int lv = Math.Max(0, Math.Min(10, level10));
            return Color.FromArgb(255, (int)(255 * (1 - lv / 10.0)), (int)(255 * lv / 10.0), 0);
        }

        // === v2.3-w2: тосты — чистая логика (эталоны на Linux) ================================
        /// <summary>Прозрачность тоста по времени: fade-in 150 мс → hold 2200 мс → fade-out 250 мс.</summary>
        public static double ToastAlpha(double ms, double fadeIn = 150, double hold = 2200, double fadeOut = 250)
        {
            if (ms <= 0) return 0;
            if (ms < fadeIn) return ms / fadeIn;
            if (ms < fadeIn + hold) return 1;
            double d = ms - (fadeIn + hold);
            if (d >= fadeOut) return 0;
            return 1 - d / fadeOut;
        }

        // === v2.3-w3: glow-пульс и появление объектов — чистая логика ========================
        /// <summary>Фаза пульса 0..1 (косинусный цикл; период по умолчанию 1600 мс).</summary>
        public static double GlowPhase(double tMs, double periodMs = 1600)
        {
            return 0.5 * (1 + Math.Cos(2 * Math.PI * tMs / periodMs));
        }

        /// <summary>Яркость glow по фазе: base + amp·phase (0..1, clamp).</summary>
        public static double GlowAlpha(double phase, double baseA = 0.15, double amp = 0.45)
        {
            double a = baseA + amp * phase;
            if (a < 0) a = 0;
            if (a > 1) a = 1;
            return a;
        }

        /// <summary>Прогресс появления 0..1 (ease-out кубический; dur=150 мс).</summary>
        public static double AppearanceProgress(double ms, double dur = 150)
        {
            if (ms <= 0) return 0;
            double k = ms / dur;
            if (k >= 1) return 1;
            return 1 - Math.Pow(1 - k, 3);
        }

        // === v2.3-w4: мини-карта — чистая логика ==============================================
        /// <summary>Результат вписывания мировой области в мини-карту (чистая структура).</summary>
        public struct MiniMapFit
        {
            public double Scale; public double OffX; public double OffY;
        }

        /// <summary>Равномерное вписывание bbox сцены в прямоугольник мини-карты с отступом;
        /// Y на мини-карте направлен ПРОТИВ мирового Y (север сверху): miniY = OffY - y·Scale.</summary>
        public static MiniMapFit ComputeMiniMapFit(double bbX, double bbY, double bbW, double bbH, double miniW, double miniH, double pad)
        {
            double w = Math.Max(1e-6, bbW), h = Math.Max(1e-6, bbH);
            double k = Math.Min((miniW - 2 * pad) / w, (miniH - 2 * pad) / h);
            double ox = (miniW - w * k) / 2 - bbX * k;
            // w38: центрирование по Y УЧИТЫВАЕТ минимальную Y bbox: miniY = OffY − y·k при
            // y=bbY даёт низ поля (MiniH−pad), при y=bbY+bbH — верх (pad). Раньше OffY не
            // включал bbY·k: схема в положительных координатах (minY>0) уезжала вверх поля —
            // объекты с большой Y срезались битмапом («карта не содержит всех элементов»).
            double oy = (miniH + h * k) / 2 + bbY * k;
            return new MiniMapFit { Scale = k, OffX = ox, OffY = oy };
        }

        // === v2.3-w5: плитки элементов — чистая логика ========================================
        /// <summary>Масштаб превью-рендера: пикселей на 1 м мира, чтобы объект занимал
        /// fillFrac стороны плитки (fillFrac зажимается в 0.1..1.0; radius ≤ 0 → 1).</summary>
        public static double PreviewScale(double worldRadius, int size, double fillFrac = 0.82)
        {
            if (worldRadius <= 0) return 1;
            if (fillFrac < 0.1) fillFrac = 0.1;
            if (fillFrac > 1.0) fillFrac = 1.0;
            return size * fillFrac / (2 * worldRadius);
        }

        // === v2.3-w6: свотчи цвета объекта ====================================================
        /// <summary>Технологичная палитра свотчей (имя → цвет; литералы, НЕ SystemColors —
        /// урок w1: SystemColors в статических данных ломает эталоны на Linux).</summary>
        public static (string Name, Color Color)[] SwatchPalette()
        {
            return new (string, Color)[]
            {
                ("Сталь", Color.FromArgb(150, 160, 170)),
                ("Тёмная сталь", Color.FromArgb(70, 75, 85)),
                ("Вода", Color.FromArgb(70, 140, 190)),
                ("Пар", Color.FromArgb(170, 180, 195)),
                ("Бирюза", Color.FromArgb(0, 170, 155)),
                ("Зелёная", Color.FromArgb(90, 180, 70)),
                ("Оранжевая", Color.FromArgb(230, 120, 0)),
                ("Красная", Color.FromArgb(200, 60, 50)),
                ("Жёлтая", Color.FromArgb(230, 200, 60)),
                ("Фиолетовая", Color.FromArgb(150, 60, 140)),
                ("Синяя", Color.FromArgb(60, 110, 220)),
                ("Светлая", Color.FromArgb(240, 244, 248)),
                ("Чёрная", Color.FromArgb(30, 33, 40))
            };
        }

        // === v2.3-w8: статусбар — чип состояния (чистая) ======================================
        /// <summary>Чип состояния расчёта/симуляции: (текст, фон, текст-цвет).
        /// Ошибка → красный; несходимость → янтарный с миганием по parity; сходимость → зелёный.</summary>
        public static (string Text, Color Bg, Color Fg) StatusChip(bool hasErrors, bool converged, bool parity)
        {
            if (hasErrors) return ("ОШИБКА", Color.FromArgb(255, 178, 44, 36), Color.White);
            if (!converged)
                return ("НЕ СОШЛОСЬ",
                    parity ? Color.FromArgb(235, 220, 150, 10) : Color.FromArgb(120, 220, 150, 10),
                    Color.White);
            return ("СОШЛОСЬ", Color.FromArgb(255, 24, 132, 96), Color.White);
        }

        // === v2.3-w11: главное окно — полировка сайдбара (чистая) =============================
        /// <summary>Цвет заголовков секций/версии сайдбара. Сайдбар ВСЕГДА тёмный (литерал),
        /// но при включённой тёмной теме форм метки перекрашивались в FormFg — теперь
        /// Tag-метки «section»/«sidebar-header» сохраняют фирменный приглушённый стиль.</summary>
        public static Color SidebarSectionColor(bool dark)
        {
            return dark ? Color.FromArgb(130, 145, 165) : Color.FromArgb(96, 108, 124);
        }

        // === v2.3-w9: экспорт PNG 2× — чистая логика ==========================================
        /// <summary>Санитизация имени файла: недопустимые символы → '_', пустое/whitespace → "scheme".</summary>
        private static readonly char[] _invalidFileChars = { '<', '>', ':', '"', '/', '\\', '|', '?', '*' }; // платформонезависимо

        public static string SanitizeFileName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "scheme";
            foreach (var ch in _invalidFileChars)
                if (name.IndexOf(ch) >= 0) name = name.Replace(ch, '_');
            var trimmed = name.Trim();
            return trimmed.Length == 0 ? "scheme" : trimmed;
        }

        /// <summary>Позиция тоста: правый-нижний угол рабочей области с отступом (чистая логика).</summary>
        public static Point ToastLocation(int waX, int waY, int waW, int waH, int toastW, int toastH, int margin)
        {
            return new Point(waX + waW - toastW - margin, waY + waH - toastH - margin);
        }

        // === v2.3-w2: fade-появление модальных форм (Opacity 0→1 за 120 мс) ==================
        public static System.Windows.Forms.DialogResult ShowDialogFade(System.Windows.Forms.Form form, System.Windows.Forms.IWin32Window owner)
        {
            if (form == null) return System.Windows.Forms.DialogResult.None;
            // v58.9.177: тема — ДО показа из ЕДИНОГО места: каждый модальный диалог
            // (в т.ч. вложенные: редакторы штуцеров/связей/составов, открываемые из других
            // форм через ShowDialogFade) открывается уже тёмным в тёмной теме — и в WinForms-
            // оболочке, и в WPF (Idle-хук WPF-цикла не срабатывает, watchdog может опоздать).
            ApplyFormTheme(form);
            form.Opacity = 0d;
            var t = new System.Windows.Forms.Timer { Interval = 16 };
            long start = -1;
            t.Tick += (s, e) =>
            {
                if (start < 0) start = Environment.TickCount64;
                double k = Math.Min(1.0, (Environment.TickCount64 - start) / 120.0);
                form.Opacity = k;
                if (k >= 1.0) t.Stop();
            };
            t.Start();
            var result = form.ShowDialog(owner);
            t.Stop(); t.Dispose();
            return result;
        }

        /// <summary>Диалоги файлов (FileDialog) — без fade, прямой вызов.</summary>
        public static System.Windows.Forms.DialogResult ShowDialogFade(System.Windows.Forms.CommonDialog dlg, System.Windows.Forms.IWin32Window owner)
        {
            return dlg.ShowDialog(owner);
        }

        /// <summary>Анимация зума завершена: относительная разница ≤ 0.5% (чистая логика).</summary>
        public static bool ZoomFinished(double cur, double target)
        {
            return Math.Abs(target - cur) <= Math.Abs(target) * 0.005;
        }

        /// <summary>Экспоненциальное сглаживание уровня — чистая логика (эталоны на Linux).</summary>
        public static double LevelLerp(double cur, double target, double dtMs, double tauMs)
        {
            if (dtMs <= 0) return target;
            double a = 1.0 - Math.Exp(-dtMs / Math.Max(1.0, tauMs));
            return target + (cur - target) * (1.0 - a);
        }

        /// <summary>Точки спарклайна: нормировка последних count значений в прямоугольник w×h
        /// (y инвертирован: максимум сверху). Чистая логика (эталоны на Linux).</summary>
        public static System.Drawing.PointF[] SparklinePoints(IList<double> hist, int count, float w, float h)
        {
            int n = Math.Min(count, hist.Count);
            if (n < 2) return new System.Drawing.PointF[0];
            double mn = double.MaxValue, mx = double.MinValue;
            for (int i = hist.Count - n; i < hist.Count; i++) { mn = Math.Min(mn, hist[i]); mx = Math.Max(mx, hist[i]); }
            if (mx - mn < 1e-9) { mn -= 1; mx += 1; }
            var pts = new System.Drawing.PointF[n];
            for (int i = 0; i < n; i++)
            {
                double v = hist[hist.Count - n + i];
                float fx = w * i / (float)(n - 1);
                float fy = h * (1f - (float)((v - mn) / (mx - mn)));
                pts[i] = new System.Drawing.PointF(fx, fy);
            }
            return pts;
        }

        /// <summary>v58.8.8: кэша градиентов НЕТ — кисть создаётся на каждый вызов.
        /// Поля _grad/_gradPending/GradLimit оставлены для совместимости Count/Dispose.
        /// Вызывается из CanvasControl.OnPaint.</summary>
        public static void OnFrameStart()
        {
            lock (_sync)
            {
                if (_gradPending.Count > 0)
                {
                    foreach (var ob in _gradPending) { try { ((LinearGradientBrush)ob).Dispose(); } catch { } }
                    _gradPending.Clear();
                }
            }
        }
        /// <summary>Фаза штрихов потока — чистая логика (тестируется на Linux).
        /// Период узора 9px (5+4); фаза нормируется в [0, 18).</summary>
        public static float ComputeFlowPhase(double nowMs, float speedPxPerMs, int dir, float totalLen)
        {
            // v58.8.5: фаза РАСТЁТ при dir>=0. Направление задаёт потребитель:
            // CanvasControl_Add ставит DashOffset = 18 − phase (рост DashOffset сдвигает
            // узор К НАЧАЛУ трассы, GDI+). Знак здесь и инверсия там — ОДНА схема,
            // менять по отдельности нельзя. Эталоны V22V5 проверяют рост фазы.
            double phase = (nowMs * (double)speedPxPerMs + totalLen) * (dir >= 0 ? 1.0 : -1.0);
            const double patternLen = 9.0;
            phase %= patternLen * 2.0;
            if (phase < 0) phase += patternLen * 2.0;
            return (float)phase;
        }



        // ---- Палитра BUDcad 2.2 (решение владельца; применяется начиная с v2) ----
        // Фон канвы: тёмный графит (30,32,36)
        public static readonly Color CanvasBg = Color.FromArgb(30, 32, 36);
        // Сетка: тонкая, приглушённая (#3A3D42 = 58,61,66); major-линии чуть светлее
        public static readonly Color GridMinor = Color.FromArgb(58, 61, 66);
        public static readonly Color GridMajor = Color.FromArgb(74, 78, 84);
        // Фазы: вода #3498db, газ #e0f7fa
        public static readonly Color PhaseWater = Color.FromArgb(52, 152, 219);
        public static readonly Color PhaseGas = Color.FromArgb(224, 247, 250);
        // Металл (реакторы/ёмкости): блик/тень — заготовка градиентов v2
        public static readonly Color MetalLight = Color.FromArgb(226, 230, 235);
        public static readonly Color MetalDark = Color.FromArgb(96, 102, 110);
    }

    // === v2.2-v1: кэш GraphicsPath сетки по сигнатуре камеры (см. CanvasControl.DrawGrid) ===
    // Сигнатура охватывает ВСЁ, от чего зависит геометрия сетки на экране: масштаб, пан,
    // поворот yaw и размер контрола. Пока сигнатура не меняется — путь переиспользуется
    // (рисуется одним DrawPath), перестройка только при смене камеры.
    // === v2.2-v3: переключаемая палитра канвы (Light/Dark) =========================
    // Чистые Color-поля — без GDI-объектов (эталоны гоняются на Linux; перья/кисти берутся
    // из ThemeManager-кэша по цветам палитры). Light-значения — прежние литералы канвы.
    public class ThemePalette
    {
        public readonly bool IsDark;
        // фон канвы (тёмная ветка; светлая — BackgroundColor канвы, как раньше)
        public readonly Color CanvasBgTop, CanvasBgBottom, CanvasBgSolid;
        // сетка / оси / линейка масштаба
        public readonly Color GridMinor, GridMajor, AxisX, AxisY, ScaleBar, ScaleBarText;
        // подписи труб: светлая плашка + тёмный текст (Light); тёмная плашка + светлый текст (Dark)
        public readonly Color LabelPlate, LabelPlateSel, LabelFg, LabelFgSel;
        // значки изгибов труб и сводка арматуры (фоновые плашки)
        public readonly Color BendPlate, BendFg, InfoPlate, InfoFg;
        // тексты объектов
        public readonly Color ObjectTextPrimary, ObjectTextSecondary, ObjectTextInfo;
        // тень под объектом (Light: холодная тень; Dark: нейтральная, чуть сильнее — иначе невидима на тёмном фоне)
        public readonly Color ShadowColor;
        // штрихи анимации потока: Light — тёмные поверх ярких труб; Dark — светлые поверх тёмных
        public readonly Color FlowColor;
        // v2.3-w1: цвета ФОРМ (тёмная тема интерфейса; Light = системные по умолчанию)
        public readonly Color FormBg, FormFg, PanelBg, ButtonBg, ButtonFg, InputBg, InputFg, InputBorder;
        public readonly Color GridBg, GridAlt, GridHeader, MenuBg, MenuFg, MenuHover, LinkFg;

        public ThemePalette(bool dark,
            Color bgTop, Color bgBottom, Color bgSolid,
            Color gridMinor, Color gridMajor, Color axisX, Color axisY, Color scaleBar, Color scaleBarText,
            Color labelPlate, Color labelPlateSel, Color labelFg, Color labelFgSel,
            Color bendPlate, Color bendFg, Color infoPlate, Color infoFg,
            Color objTextPrimary, Color objTextSecondary, Color objTextInfo, Color shadowColor, Color flowColor,
            Color formBg, Color formFg, Color panelBg, Color buttonBg, Color buttonFg,
            Color inputBg, Color inputFg, Color inputBorder, Color gridBg, Color gridAlt,
            Color gridHeader, Color menuBg, Color menuFg, Color menuHover, Color linkFg)
        {
            IsDark = dark;
            CanvasBgTop = bgTop; CanvasBgBottom = bgBottom; CanvasBgSolid = bgSolid;
            GridMinor = gridMinor; GridMajor = gridMajor; AxisX = axisX; AxisY = axisY;
            ScaleBar = scaleBar; ScaleBarText = scaleBarText;
            LabelPlate = labelPlate; LabelPlateSel = labelPlateSel; LabelFg = labelFg; LabelFgSel = labelFgSel;
            BendPlate = bendPlate; BendFg = bendFg; InfoPlate = infoPlate; InfoFg = infoFg;
            ObjectTextPrimary = objTextPrimary; ObjectTextSecondary = objTextSecondary; ObjectTextInfo = objTextInfo;
            ShadowColor = shadowColor; FlowColor = flowColor;
            FormBg = formBg; FormFg = formFg; PanelBg = panelBg; ButtonBg = buttonBg; ButtonFg = buttonFg;
            InputBg = inputBg; InputFg = inputFg; InputBorder = inputBorder;
            GridBg = gridBg; GridAlt = gridAlt; GridHeader = gridHeader;
            MenuBg = menuBg; MenuFg = menuFg; MenuHover = menuHover; LinkFg = linkFg;
        }

        // Ж14 (W-0): значения читаются из palette.json (canvas.light / canvas.dark) —
        // файл сгенерирован из этих же литералов, совпадение бит-в-бит (замер W-0 3.6:
        // цвет канвы до/после подключения JSON не меняется; эталон W0_PaletteJsonTests).
        // Фолбэк на литералы — прежние значения палитры 2.2/2.3.
        public static readonly ThemePalette Light;
        public static readonly ThemePalette Dark;

        static ThemePalette()
        {
            Light = ThemePaletteSource.BuildThemePalette(false)
                ?? new ThemePalette(false,
            Color.FromArgb(246, 250, 253), Color.FromArgb(214, 232, 194), Color.FromArgb(214, 232, 194),
            Color.FromArgb(55, 150, 90, 100), Color.FromArgb(72, 70, 85, 105), // w32: сетка Light приглушена (запрос владельца — «линии менее яркие»; компромисс между «невидимой» w26 и «яркой» w26-fix)
            // w26: сетка Light стала заметной (alpha 45 на светлом фоне — практически невидима)
            Color.FromArgb(190, Color.IndianRed), Color.FromArgb(190, Color.MediumSeaGreen),
            Color.FromArgb(160, 40, 50, 60), Color.DimGray,
            Color.FromArgb(185, 252, 253, 255), Color.FromArgb(225, 255, 235, 205),
            Color.FromArgb(40, 55, 75), Color.FromArgb(150, 60, 0),
            Color.FromArgb(175, 255, 255, 255), Color.FromArgb(55, 70, 90),
            Color.FromArgb(140, Color.White), Color.FromArgb(60, 70, 85),
            // R2 (фикс дефекта базы до W-1, 24.12.2026): светлый objTextSecondary был
            // DimGray(105) — контраст на светлом фоне канвы 4.23:1 < WCAG AA 4.5:1
            // («светлый шрифт на светлом фоне»). Затемнён до 98 — контраст 4.70:1.
            // Тёмная тема не тронута; физика не затронута (только цвет текста канвы).
            Color.FromArgb(55, 70, 90), Color.FromArgb(98, 98, 98), Color.FromArgb(60, 70, 85),
            Color.FromArgb(22, 30, 45, 65),
            Color.FromArgb(140, 40, 55, 75),
            Color.FromArgb(240, 243, 247), Color.FromArgb(30, 36, 44), Color.FromArgb(240, 243, 247),
            Color.FromArgb(240, 243, 247), Color.FromArgb(30, 36, 44),
            Color.White, Color.FromArgb(30, 36, 44), Color.FromArgb(160, 164, 172),
            Color.White, Color.FromArgb(246, 248, 251), Color.FromArgb(228, 232, 238),
            Color.FromArgb(240, 243, 247), Color.FromArgb(30, 36, 44), Color.FromArgb(220, 224, 232),
            Color.FromArgb(0, 102, 204));

            Dark = ThemePaletteSource.BuildThemePalette(true)
                ?? new ThemePalette(true,
            Color.FromArgb(28, 30, 36), Color.FromArgb(38, 41, 48), Color.FromArgb(30, 32, 38),
            Color.FromArgb(38, 225, 230, 240), Color.FromArgb(85, 225, 230, 240),
            Color.FromArgb(200, 255, 110, 110), Color.FromArgb(200, 110, 235, 160),
            Color.FromArgb(160, 205, 212, 225), Color.FromArgb(195, 195, 205),
            Color.FromArgb(200, 38, 42, 52), Color.FromArgb(235, 95, 72, 24),
            Color.FromArgb(235, 224, 235, 245), Color.FromArgb(255, 255, 214, 120),
            Color.FromArgb(190, 40, 44, 54), Color.FromArgb(235, 224, 235, 245),
            Color.FromArgb(150, 34, 38, 48), Color.FromArgb(215, 210, 220, 235),
            Color.FromArgb(225, 214, 224, 238), Color.FromArgb(170, 175, 190), Color.FromArgb(215, 210, 220, 235),
            Color.FromArgb(36, 0, 0, 0),
            Color.FromArgb(170, 235, 240, 250),
            Color.FromArgb(18, 20, 24), Color.FromArgb(225, 228, 235), Color.FromArgb(24, 27, 32),
            Color.FromArgb(38, 42, 50), Color.FromArgb(228, 231, 238),
            Color.FromArgb(14, 16, 20), Color.FromArgb(228, 231, 238), Color.FromArgb(72, 78, 90),
            Color.FromArgb(20, 22, 27), Color.FromArgb(27, 30, 36), Color.FromArgb(38, 42, 50),
            Color.FromArgb(24, 27, 32), Color.FromArgb(228, 231, 238), Color.FromArgb(46, 50, 60),
            Color.FromArgb(86, 156, 255));
        }
    }

    public sealed class CachedGrid
    {
        public string Signature;
        public GraphicsPath PathMinor;
        public GraphicsPath PathMajor;

        public static string MakeSignature(float scale, PointF pan, double yaw, int w, int h)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            return scale.ToString("R", inv) + "|" + pan.X.ToString("R", inv) + "|" + pan.Y.ToString("R", inv)
                 + "|" + yaw.ToString("R", inv) + "|" + w.ToString(inv) + "|" + h.ToString(inv);
        }
    }

    // v2.3-w1: тёмная цветовая таблица MenuStrip/ToolStrip (WinForms-only)
    internal class DarkColorTable : System.Windows.Forms.ProfessionalColorTable
    {
        private static readonly System.Drawing.Color Bg = System.Drawing.Color.FromArgb(24, 27, 32);
        private static readonly System.Drawing.Color Hover = System.Drawing.Color.FromArgb(46, 50, 60);
        private static readonly System.Drawing.Color Press = System.Drawing.Color.FromArgb(30, 33, 40);
        private static readonly System.Drawing.Color Border = System.Drawing.Color.FromArgb(70, 76, 88);
        private static readonly System.Drawing.Color Sel = System.Drawing.Color.FromArgb(38, 42, 50);
        public override System.Drawing.Color MenuItemSelected { get { return Sel; } }
        public override System.Drawing.Color MenuItemSelectedGradientBegin { get { return Sel; } }
        public override System.Drawing.Color MenuItemSelectedGradientEnd { get { return Sel; } }
        public override System.Drawing.Color MenuItemBorder { get { return Border; } }
        public override System.Drawing.Color MenuBorder { get { return Border; } }
        public override System.Drawing.Color MenuStripGradientBegin { get { return Bg; } }
        public override System.Drawing.Color MenuStripGradientEnd { get { return Bg; } }
        public override System.Drawing.Color ToolStripDropDownBackground { get { return Bg; } }
        public override System.Drawing.Color ToolStripBorder { get { return Bg; } }
        public override System.Drawing.Color ToolStripGradientBegin { get { return Bg; } }
        public override System.Drawing.Color ToolStripGradientMiddle { get { return Bg; } }
        public override System.Drawing.Color ToolStripGradientEnd { get { return Bg; } }
        public override System.Drawing.Color ToolStripContentPanelGradientBegin { get { return Bg; } }
        public override System.Drawing.Color ToolStripContentPanelGradientEnd { get { return Bg; } }
        public override System.Drawing.Color ToolStripPanelGradientBegin { get { return Bg; } }
        public override System.Drawing.Color ToolStripPanelGradientEnd { get { return Bg; } }
        public override System.Drawing.Color ImageMarginGradientBegin { get { return Bg; } }
        public override System.Drawing.Color ImageMarginGradientMiddle { get { return Bg; } }
        public override System.Drawing.Color ImageMarginGradientEnd { get { return Bg; } }
        public override System.Drawing.Color ButtonSelectedGradientBegin { get { return Hover; } }
        public override System.Drawing.Color ButtonSelectedGradientEnd { get { return Hover; } }
        public override System.Drawing.Color ButtonSelectedBorder { get { return Border; } }
        public override System.Drawing.Color ButtonPressedGradientBegin { get { return Press; } }
        public override System.Drawing.Color ButtonPressedGradientEnd { get { return Press; } }
        public override System.Drawing.Color ButtonPressedBorder { get { return Border; } }
        public override System.Drawing.Color CheckBackground { get { return Sel; } }
        public override System.Drawing.Color CheckSelectedBackground { get { return Sel; } }
        public override System.Drawing.Color CheckPressedBackground { get { return Press; } }
    }

    internal class DarkToolStripRenderer : System.Windows.Forms.ToolStripProfessionalRenderer
    {
        public DarkToolStripRenderer() : base(new DarkColorTable()) { }

        protected override void OnRenderItemText(System.Windows.Forms.ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = ThemeMenuPalette.MenuFg; // З149: светлый текст на тёмном фоне (как в DarkMenuRenderer)
            base.OnRenderItemText(e);
        }
    }
}



