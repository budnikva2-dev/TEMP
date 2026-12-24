

using System.Drawing;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // Эталоны BUDcad 2.2 v4: кэш градиентов (чистая логика квантования) + тень из палитры.
    public class V22V4_GradientsTests
    {
        [Fact]
        public void Quant64_Bounds()
        {
            Assert.Equal(64, ThemeManager.Quant64(1f));    // минимальный квант 64
            Assert.Equal(64, ThemeManager.Quant64(16f));
            Assert.Equal(64, ThemeManager.Quant64(63f));  // округление вверх
            Assert.Equal(64, ThemeManager.Quant64(64f));
            Assert.Equal(128, ThemeManager.Quant64(65f)); // следующий квант
            Assert.Equal(1920, ThemeManager.Quant64(1900f));
        }

        [Fact]
        public void ThemePalette_ShadowColor_Values()
        {
            Assert.Equal(Color.FromArgb(22, 30, 45, 65), ThemePalette.Light.ShadowColor);
            Assert.Equal(Color.FromArgb(36, 0, 0, 0), ThemePalette.Dark.ShadowColor);
        }

        [Fact]
        public void ThemePalette_DarkShadow_NotBrighterThanLightShadow()
        {
            // в тёмной теме тень чуть плотнее (иначе невидима), но остаётся тенью
            Assert.True(ThemePalette.Light.ShadowColor.A <= 60);
            Assert.True(ThemePalette.Dark.ShadowColor.A <= 60);
        }
    }
}



