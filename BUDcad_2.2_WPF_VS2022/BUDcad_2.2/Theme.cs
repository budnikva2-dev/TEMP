

// Цветовая тема приложения (акценты, фон канвы, цвета аппаратов).
// ============================================================================
using System;
using System.Drawing;

namespace TechScheme
{
    public static class Theme
    {
        public enum Mode { Light, Dark, System }

        private static Mode _mode = Mode.System;
        /// <summary>Текущий режим темы. Запись вызывает ThemeChanged.</summary>
        public static Mode CurrentMode
        {
            get => _mode;
            set
            {
                if (_mode == value) return;
                _mode = value;
                ThemeChanged?.Invoke();
            }
        }

        /// <summary>Палитра, применимая сейчас (System → по настройкам Windows).</summary>
        public static bool IsDark
        {
            get
            {
                if (_mode == Mode.Dark) return true;
                if (_mode == Mode.Light) return false;
                try
                {
                    // Реестр AppsUseLightTheme (Win10+); при недоступности — светлая
                    using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                        @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                    {
                        if (key?.GetValue("AppsUseLightTheme") is int v) return v == 0;
                    }
                }
                catch { /* страховка v55.18: оформление: сбой не влияет на расчёт */ }
                return false;
            }
        }

        // === Цвета интерфейса ==============================================================
        public static Color Sidebar       => Pick(FromHex(0xF3F5F7), FromHex(0x1B222B));
        public static Color SidebarActive => Pick(FromHex(0xE0F2F1), FromHex(0x24404A));
        public static Color Panel         => Pick(FromHex(0xFFFFFF), FromHex(0x232B36));
        public static Color Field         => Pick(FromHex(0xFAFBFC), FromHex(0x2A3441));
        public static Color Border        => Pick(FromHex(0xD8DEE4), FromHex(0x3A4654));
        public static Color Text          => Pick(FromHex(0x1E2632), FromHex(0xE6EBF0));
        public static Color TextDim       => Pick(FromHex(0x6B7684), FromHex(0x8D99A6));

        public static Color Accent       => FromHex(0x00787B); 
        public static Color AccentHover  => FromHex(0x009094);
        public static Color Success      => FromHex(0x2E7D32);
        public static Color Warning      => FromHex(0xE65100);
        public static Color Error        => FromHex(0xC62828);
        public static Color Info         => FromHex(0x1565C0);

        // Схема: горячие/холодные потоки для визуализации на схеме
        public static Color FlowCold => FromHex(0x1565C0);
        public static Color FlowHot  => FromHex(0xE65100);
        // === Шрифты ========================================================================
        public const string FontFamily = "Segoe UI";
        public const float FontSizeBody = 9f;
        public const float FontSizeSmall = 8f;
        public const float FontSizeHeader = 11f;

        // === Событие перерисовки ===========================================================
        /// <summary>Формы подписываются и перерисовываются при смене темы.</summary>
        public static event Action ThemeChanged;

        // === Хелперы =======================================================================
        private static Color Pick(Color light, Color dark) => IsDark ? dark : light;
        private static Color FromHex(int rgb) => Color.FromArgb((rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);

        /// <summary>Применить тему к типовой форме (фон, текст, кнопки) — быстрый переход для новых форм.</summary>
        public static void Apply(System.Windows.Forms.Control root)
        {
            if (root == null) return;
            root.BackColor = Panel;
            root.ForeColor = Text;
            ApplyDeep(root);
        }

        private static void ApplyDeep(System.Windows.Forms.Control c)
        {
            foreach (System.Windows.Forms.Control child in c.Controls)
            {
                if (child is System.Windows.Forms.Button)
                {
                    var b = (System.Windows.Forms.Button)child;
                    b.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
                    b.FlatAppearance.BorderColor = Border;
                    b.BackColor = Field;
                    b.ForeColor = Text;
                }
                else if (child is System.Windows.Forms.TextBox tb)
                {
                    tb.BackColor = Field; tb.ForeColor = Text; tb.BorderStyle = System.Windows.Forms.BorderStyle.FixedSingle;
                }
                else if (child is System.Windows.Forms.Label)
                {
                    child.ForeColor = Text;
                }
                else if (child is System.Windows.Forms.Panel || child is System.Windows.Forms.GroupBox)
                {
                    child.BackColor = Panel; child.ForeColor = Text;
                }
                ApplyDeep(child);
            }
        }
    }
}
// ==============================================================================



