

using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // Эталоны BUDcad 2.3 w2: тосты — чистая логика (тайминги, позиция).
    public class V23W2_UiPolishTests
    {
        [Theory]
        [InlineData(0, 0.0)]
        [InlineData(75, 0.5)]
        [InlineData(150, 1.0)]
        [InlineData(1500, 1.0)]
        [InlineData(2400, 0.8)]
        [InlineData(2600, 0.0)]
        [InlineData(5000, 0.0)]
        public void ToastAlpha_Timeline(double ms, double expected)
        {
            Assert.InRange(ThemeManager.ToastAlpha(ms), expected - 0.001, expected + 0.001);
        }

        [Fact]
        public void ToastLocation_BottomRight()
        {
            var p = ThemeManager.ToastLocation(0, 0, 1920, 1040, 300, 80, 16);
            Assert.Equal(1920 - 300 - 16, p.X);
            Assert.Equal(1040 - 80 - 16, p.Y);
            var q = ThemeManager.ToastLocation(100, 50, 1920, 1040, 300, 80, 16);
            Assert.Equal(100 + 1920 - 300 - 16, q.X);
            Assert.Equal(50 + 1040 - 80 - 16, q.Y);
        }
    }
}



