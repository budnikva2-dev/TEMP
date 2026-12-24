

using System.Drawing;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // Эталоны BUDcad 2.2 v3: переключаемая тёмная палитра канвы (чистые Color-поля, без GDI).
    public class V22V3_ThemeTests
    {
        [Fact]
        public void ThemePalette_Light_KeyValues()
        {
            var p = ThemePalette.Light;
            Assert.False(p.IsDark);
            Assert.Equal(Color.FromArgb(246, 250, 253), p.CanvasBgTop);
            Assert.Equal(Color.FromArgb(55, 150, 90, 100), p.GridMinor); // w32: сетка Light приглушена (альфа 55)
            Assert.Equal(Color.FromArgb(72, 70, 85, 105), p.GridMajor); // w32: сетка Light приглушена (альфа 72)
            Assert.Equal(Color.FromArgb(40, 55, 75), p.LabelFg);
            Assert.Equal(Color.FromArgb(185, 252, 253, 255), p.LabelPlate);
            Assert.Equal(Color.DimGray, p.ScaleBarText);
        }

        [Fact]
        public void ThemePalette_Dark_KeyValues()
        {
            var p = ThemePalette.Dark;
            Assert.True(p.IsDark);
            Assert.Equal(Color.FromArgb(28, 30, 36), p.CanvasBgTop);
            Assert.Equal(Color.FromArgb(38, 41, 48), p.CanvasBgBottom);
            Assert.Equal(Color.FromArgb(235, 224, 235, 245), p.LabelFg);
            Assert.Equal(Color.FromArgb(200, 38, 42, 52), p.LabelPlate);
        }

        [Fact]
        public void GetPalette_FalseLight_TrueDark()
        {
            Assert.True(ReferenceEquals(ThemeManager.GetPalette(false), ThemePalette.Light));
            Assert.True(ReferenceEquals(ThemeManager.GetPalette(true), ThemePalette.Dark));
            Assert.NotSame(ThemePalette.Light, ThemePalette.Dark);
        }

        [Fact]
        public void DisplaySettings_ThemeDark_DefaultFalse()
        {
            var ds = new DisplaySettings();
            Assert.False(ds.ThemeDark);
            ds.ThemeDark = true;
            Assert.True(ds.ThemeDark);
        }

        [Fact]
        public void ThemePalette_DarkBackground_DarkerThanLabelFg()
        {
            var d = ThemePalette.Dark;
            // фон тёмный, текст подписи светлый — читаемость тёмной темы
            Assert.True(d.CanvasBgTop.GetBrightness() < d.LabelFg.GetBrightness());
            var l = ThemePalette.Light;
            // светлая: фон светлее текста подписи
            Assert.True(l.CanvasBgTop.GetBrightness() > l.LabelFg.GetBrightness());
        }
    }
}



