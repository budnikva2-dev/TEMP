

using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // Эталоны BUDcad 2.3 w5: плитки элементов — чистая логика масштаба превью.
    public class V23W5_TileTests
    {
        [Theory]
        [InlineData(1.6, 64, 0.8, 16.0)]
        [InlineData(1.6, 64, 0.82, 16.4)]
        [InlineData(2.0, 64, 1.0, 16.0)]
        public void PreviewScale_Typical(double radius, int size, double fill, double expected)
        {
            Assert.Equal(expected, ThemeManager.PreviewScale(radius, size, fill), 9);
        }

        [Fact]
        public void PreviewScale_ZeroRadius_Fallback()
        {
            Assert.Equal(1.0, ThemeManager.PreviewScale(0, 64, 0.82), 9);
            Assert.Equal(1.0, ThemeManager.PreviewScale(-1.5, 64, 0.82), 9);
        }

        [Fact]
        public void PreviewScale_FillClamped()
        {
            Assert.Equal(20.0, ThemeManager.PreviewScale(1.6, 64, 5.0), 9);  // fill → 1.0
            Assert.Equal(2.0, ThemeManager.PreviewScale(1.6, 64, 0.01), 9);  // fill → 0.1
        }
    }
}



