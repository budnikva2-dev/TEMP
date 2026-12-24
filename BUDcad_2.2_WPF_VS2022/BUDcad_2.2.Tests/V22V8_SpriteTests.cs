

using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // Эталоны BUDcad 2.2 v8: спрайты-иконки — чистая логика (цвет состояния, лимит).
    public class V22V8_SpriteTests
    {
        [Fact]
        public void FittingStateColor_Endpoints()
        {
            Assert.Equal(System.Drawing.Color.FromArgb(255, 255, 0, 0), ThemeManager.FittingStateColor(0));   // закрыта — красный
            Assert.Equal(System.Drawing.Color.FromArgb(255, 255, 0, 0), ThemeManager.FittingStateColor(0));
            Assert.Equal(System.Drawing.Color.FromArgb(255, 0, 255, 0), ThemeManager.FittingStateColor(10));   // открыта — зелёный
        }

        [Fact]
        public void FittingStateColor_Midpoint()
        {
            var c = ThemeManager.FittingStateColor(5);
            Assert.Equal(255, c.A);
            Assert.InRange(c.R, 126, 129); // 255*(1-0.5)
            Assert.InRange(c.G, 126, 129);
            Assert.Equal(0, c.B);
        }

        [Fact]
        public void FittingStateColor_Clamp()
        {
            Assert.Equal(ThemeManager.FittingStateColor(0), ThemeManager.FittingStateColor(-5));
            Assert.Equal(ThemeManager.FittingStateColor(10), ThemeManager.FittingStateColor(15));
        }

        [Fact]
        public void SpriteCount_NonNegative()
        {
            Assert.True(ThemeManager.SpriteCount >= 0); // без создания Bitmap на Linux
        }
    }
}



