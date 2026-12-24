

using System.Drawing;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // Эталоны BUDcad 2.3 w6: свотчи цвета объекта — чистая палитра.
    public class V23W6_SwatchTests
    {
        [Fact]
        public void SwatchPalette_HasEnoughColors()
        {
            var sw = ThemeManager.SwatchPalette();
            Assert.True(sw.Length >= 12, "ожидалось >= 12 свотчей");
        }

        [Fact]
        public void SwatchPalette_NamesUnique()
        {
            var sw = ThemeManager.SwatchPalette();
            var names = new System.Collections.Generic.HashSet<string>(System.Linq.Enumerable.Select(sw, x => x.Name));
            Assert.Equal(sw.Length, names.Count);
        }

        [Fact]
        public void SwatchPalette_ColorsDistinct()
        {
            var sw = ThemeManager.SwatchPalette();
            var colors = new System.Collections.Generic.HashSet<Color>(System.Linq.Enumerable.Select(sw, x => x.Color));
            Assert.Equal(sw.Length, colors.Count);
        }
    }
}



