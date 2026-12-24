

using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // Эталоны BUDcad 2.3 w1: тёмная тема форм — палитра форм-цветов (чистая логика).
    public class V23W1_FormThemeTests
    {
        [Fact]
        public void FormPalette_Light_SystemDefaults()
        {
            Assert.Equal(System.Drawing.Color.FromArgb(240, 243, 247), ThemePalette.Light.FormBg);
            Assert.Equal(System.Drawing.Color.FromArgb(30, 36, 44), ThemePalette.Light.FormFg);
            Assert.Equal(System.Drawing.Color.White, ThemePalette.Light.InputBg);
        }

        [Fact]
        public void FormPalette_Dark_Values()
        {
            Assert.Equal(System.Drawing.Color.FromArgb(18, 20, 24), ThemePalette.Dark.FormBg);
            Assert.Equal(System.Drawing.Color.FromArgb(225, 228, 235), ThemePalette.Dark.FormFg);
            Assert.Equal(System.Drawing.Color.FromArgb(24, 27, 32), ThemePalette.Dark.PanelBg);
            Assert.Equal(System.Drawing.Color.FromArgb(38, 42, 50), ThemePalette.Dark.ButtonBg);
            Assert.Equal(System.Drawing.Color.FromArgb(14, 16, 20), ThemePalette.Dark.InputBg);
            Assert.Equal(System.Drawing.Color.FromArgb(72, 78, 90), ThemePalette.Dark.InputBorder);
            Assert.Equal(System.Drawing.Color.FromArgb(20, 22, 27), ThemePalette.Dark.GridBg);
            Assert.Equal(System.Drawing.Color.FromArgb(86, 156, 255), ThemePalette.Dark.LinkFg);
        }

        [Fact]
        public void CurrentDark_DefaultFalse()
        {
            Assert.False(ThemeManager.CurrentDark);
        }
    }
}



