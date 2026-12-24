

// ============================================================================
// BUDcad 2.3 — W-0 приёмка в числах (Ж15): palette.json — единый источник (Ж14).
// Эталоны проверяют ЗАКОН (Ж3): бит-в-бит совпадение JSON-палитры с литералами
// (замер W-0 3.6 «цвет канвы до/после подключения JSON не меняется») и WCAG AA
// для пар текст/фон в ОБЕИХ темах (требование владельца: смена темы меняет и
// цвет шрифта; нет светлого на светлом / тёмного на тёмном).
// ============================================================================
using System;
using System.Drawing;
using System.IO;
using System.Text.RegularExpressions;
using TechScheme;
using Xunit;

namespace TechScheme.Wpf.Tests
{
    public class W0_PaletteJsonTests
    {
        // ============ W-0 3.6: бит-в-бит (литералы = значения до подключения JSON) ========

        [Fact]
        public void PaletteJson_FoundAndLoaded()
        {
            Assert.True(ThemePaletteSource.Loaded, "palette.json не найден/не разобран: " + (ThemePaletteSource.SourcePath ?? "(не найден)"));
            Assert.NotNull(ThemePaletteSource.SourcePath);
        }

        [Fact]
        public void Palette_Dark_BitIdentity()
        {
            var p = ThemePalette.Dark;
            Assert.True(p.IsDark);
            Assert.Equal(Color.FromArgb(28, 30, 36), p.CanvasBgTop);
            Assert.Equal(Color.FromArgb(38, 41, 48), p.CanvasBgBottom);
            Assert.Equal(Color.FromArgb(30, 32, 38), p.CanvasBgSolid);
            Assert.Equal(Color.FromArgb(38, 225, 230, 240), p.GridMinor);
            Assert.Equal(Color.FromArgb(85, 225, 230, 240), p.GridMajor);
            Assert.Equal(Color.FromArgb(235, 224, 235, 245), p.LabelFg);
            Assert.Equal(Color.FromArgb(200, 38, 42, 52), p.LabelPlate);
            Assert.Equal(Color.FromArgb(225, 214, 224, 238), p.ObjectTextPrimary);
            Assert.Equal(Color.FromArgb(18, 20, 24), p.FormBg);
            Assert.Equal(Color.FromArgb(24, 27, 32), p.MenuBg);
            Assert.Equal(Color.FromArgb(86, 156, 255), p.LinkFg);
        }

        [Fact]
        public void Palette_Light_BitIdentity()
        {
            var p = ThemePalette.Light;
            Assert.False(p.IsDark);
            Assert.Equal(Color.FromArgb(246, 250, 253), p.CanvasBgTop);
            Assert.Equal(Color.FromArgb(214, 232, 194), p.CanvasBgSolid);
            Assert.Equal(Color.FromArgb(55, 150, 90, 100), p.GridMinor);
            Assert.Equal(Color.FromArgb(40, 55, 75), p.LabelFg);
            Assert.Equal(Color.FromArgb(185, 252, 253, 255), p.LabelPlate);
            Assert.Equal(Color.DimGray, p.ScaleBarText);
            Assert.Equal(Color.White, p.InputBg);
            Assert.Equal(Color.FromArgb(240, 243, 247), p.FormBg);
            Assert.Equal(Color.FromArgb(0, 102, 204), p.LinkFg);
        }

        [Fact]
        public void MenuPalette_BitIdentity()
        {
            Assert.Equal(Color.FromArgb(30, 33, 40), ThemeMenuPalette.MenuBg);
            Assert.Equal(Color.FromArgb(230, 235, 240), ThemeMenuPalette.MenuFg);
            Assert.Equal(Color.FromArgb(50, 55, 65), ThemeMenuPalette.MenuItemHover);
            Assert.Equal(Color.FromArgb(60, 65, 75), ThemeMenuPalette.MenuBorder);
            Assert.Equal(Color.FromArgb(80, 200, 120), ThemeMenuPalette.StatusOk);
            Assert.Equal(Color.FromArgb(240, 180, 60), ThemeMenuPalette.StatusWarn);
            Assert.Equal(Color.FromArgb(220, 80, 80), ThemeMenuPalette.StatusError);
            Assert.Equal(Color.FromArgb(130, 145, 165), ThemeMenuPalette.StatusNeutral);
        }

        [Fact]
        public void GetPalette_ReturnsJsonLoaded_BitIdentity()
        {
            // один и тот же объект: GetPalette читает через ThemePaletteSource (Ж14)
            Assert.Same(ThemePalette.Dark, ThemeManager.GetPalette(true));
            Assert.Same(ThemePalette.Light, ThemeManager.GetPalette(false));
        }

        // ============ Требование владельца: контраст в ОБЕИХ темах (WCAG) =================

        private static double Composite(double c1, double a1, double c0)
        {
            return c1 * a1 + c0 * (1 - a1); // альфа-композит цвета поверх фона
        }

        private static double Lin(double v)
        {
            v = v / 255.0;
            return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }

        private static double Lum(Color c)
        {
            return 0.2126 * Lin(c.R) + 0.7152 * Lin(c.G) + 0.0722 * Lin(c.B);
        }

        /// <summary>Композит полупрозрачного цвета поверх фона, затем WCAG-отношение.</summary>
        private static double ContrastOver(Color fg, Color bg, Color backdrop)
        {
            var f = Color.FromArgb((int)Composite(fg.R, fg.A / 255.0, backdrop.R),
                (int)Composite(fg.G, fg.A / 255.0, backdrop.G),
                (int)Composite(fg.B, fg.A / 255.0, backdrop.B));
            var b = Color.FromArgb((int)Composite(bg.R, bg.A / 255.0, backdrop.R),
                (int)Composite(bg.G, bg.A / 255.0, backdrop.G),
                (int)Composite(bg.B, bg.A / 255.0, backdrop.B));
            double l1 = Lum(f), l2 = Lum(b);
            return (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05);
        }

        private static double Contrast(Color fg, Color bg)
        {
            double l1 = Lum(fg), l2 = Lum(bg);
            return (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Canvas_LabelContrast_AA(bool dark)
        {
            // подписи труб: текст на плашке (плашка — полупрозрачная поверх фона канвы)
            var p = ThemeManager.GetPalette(dark);
            double r = ContrastOver(p.LabelFg, p.LabelPlate, p.CanvasBgSolid);
            Assert.True(r >= 4.5, $"LabelFg/LabelPlate {p.LabelFg} на {p.LabelPlate} (dark={dark}): {r:0.00}:1 < 4.5:1");
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Canvas_ObjectTextContrast_AA(bool dark)
        {
            var p = ThemeManager.GetPalette(dark);
            Assert.True(Contrast(p.ObjectTextPrimary, p.CanvasBgSolid) >= 4.5,
                $"ObjectTextPrimary/CanvasBg (dark={dark}): {Contrast(p.ObjectTextPrimary, p.CanvasBgSolid):0.00}:1");
            Assert.True(Contrast(p.ObjectTextSecondary, p.CanvasBgSolid) >= 4.5,
                $"ObjectTextSecondary/CanvasBg (dark={dark}): {Contrast(p.ObjectTextSecondary, p.CanvasBgSolid):0.00}:1");
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Canvas_BendAndInfoContrast_AA(bool dark)
        {
            var p = ThemeManager.GetPalette(dark);
            Assert.True(ContrastOver(p.BendFg, p.BendPlate, p.CanvasBgSolid) >= 4.5,
                $"BendFg/BendPlate (dark={dark}) < 4.5:1");
            Assert.True(ContrastOver(p.InfoFg, p.InfoPlate, p.CanvasBgSolid) >= 4.5,
                $"InfoFg/InfoPlate (dark={dark}) < 4.5:1");
        }

        // ============ Chrome (WPF-обрамление, INDUSTRIAL-DARK): контраст из JSON =========

        private static string PalettePath()
        {
            string baseDir = AppContext.BaseDirectory;
            for (int i = 0; i < 6; i++)
            {
                var p = Path.Combine(baseDir, "palette.json");
                if (File.Exists(p)) return p;
                baseDir = Path.GetFullPath(Path.Combine(baseDir, ".."));
            }
            return null;
        }

        private static Color Chrome(string theme, string key)
        {
            var json = File.ReadAllText(PalettePath());
            var m = Regex.Match(json, "\"" + theme + "\":\\s*\\{[^}]*\"" + key + "\":\\s*\"([^\"]+)\"");
            Assert.True(m.Success, "нет ключа chrome." + theme + "." + key);
            return ColorTranslator.FromHtml(m.Groups[1].Value);
        }

        [Theory]
        [InlineData("dark", "textPrimary", "bgBase")]
        [InlineData("dark", "textPrimary", "bgRaised")]
        [InlineData("dark", "textPrimary", "panelL1")]
        [InlineData("dark", "textPrimary", "panelL2")]
        [InlineData("dark", "textSecondary", "bgBase")]
        [InlineData("dark", "textSecondary", "panelL2")]
        [InlineData("dark", "textMuted", "bgBase")]
        [InlineData("dark", "textMuted", "panelL1")]
        [InlineData("light", "textPrimary", "bgBase")]
        [InlineData("light", "textPrimary", "bgRaised")]
        [InlineData("light", "textPrimary", "panelL1")]
        [InlineData("light", "textPrimary", "panelL2")]
        [InlineData("light", "textSecondary", "bgBase")]
        [InlineData("light", "textSecondary", "panelL2")]
        [InlineData("light", "textMuted", "bgBase")]
        [InlineData("light", "textMuted", "panelL1")]
        public void Chrome_TextContrast_AA(string theme, string textKey, string bgKey)
        {
            double r = Contrast(Chrome(theme, textKey), Chrome(theme, bgKey));
            Assert.True(r >= 4.5, $"chrome.{theme}: {textKey} на {bgKey}: {r:0.00}:1 < 4.5:1 (светлый на светлом/тёмный на тёмном)");
        }

        [Theory]
        [InlineData("dark", "dataCold")]
        [InlineData("dark", "dataHot")]
        [InlineData("dark", "dataOk")]
        [InlineData("dark", "dataAlarm")]
        [InlineData("light", "dataCold")]
        [InlineData("light", "dataHot")]
        [InlineData("light", "dataOk")]
        [InlineData("light", "dataAlarm")]
        public void Chrome_DataAccents_Visible(string theme, string key)
        {
            // акценты данных (выноски/телеметрия): ≥ 3:1 на панелях (WCAG 1.4.11 non-text)
            double r1 = Contrast(Chrome(theme, key), Chrome(theme, "panelL2"));
            double r2 = Contrast(Chrome(theme, key), Chrome(theme, "bgBase"));
            Assert.True(Math.Min(r1, r2) >= 3.0, $"chrome.{theme}.{key}: {r1:0.00}/{r2:0.00}:1 < 3:1");
        }

        // ============ Темы меняют ЦВЕТ ШРИФТА (не только фон) ============================

        [Fact]
        public void Themes_Change_TextColors_DarkVsLight()
        {
            // у каждой пары текст/фон ОБЕИХ тем контраст AA — и пары различаются:
            // смена темы меняет цвет шрифта (нет ситуации «один цвет на оба фона»)
            Assert.NotEqual(ThemePalette.Light.LabelFg, ThemePalette.Dark.LabelFg);
            Assert.NotEqual(ThemePalette.Light.ObjectTextPrimary, ThemePalette.Dark.ObjectTextPrimary);
            Assert.NotEqual(ThemePalette.Light.FormFg, ThemePalette.Dark.FormFg);
            Assert.NotEqual(ThemePalette.Light.FormBg, ThemePalette.Dark.FormBg);
        }
    }
}
