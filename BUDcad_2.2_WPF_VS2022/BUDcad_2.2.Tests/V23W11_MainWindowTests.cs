

using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // Эталоны BUDcad 2.3 w11: полировка главного окна — чистая логика сайдбара.
    public class V23W11_MainWindowTests
    {
        [Fact]
        public void SidebarSectionColor_Values()
        {
            var dark = ThemeManager.SidebarSectionColor(true);
            Assert.Equal(130, dark.R);
            Assert.Equal(145, dark.G);
            Assert.Equal(165, dark.B);
            Assert.Equal(255, dark.A);

            var light = ThemeManager.SidebarSectionColor(false);
            Assert.Equal(96, light.R);
            Assert.Equal(108, light.G);
            Assert.Equal(124, light.B);
        }

        [Fact]
        public void SidebarSectionColor_ModesDistinct()
        {
            Assert.NotEqual(ThemeManager.SidebarSectionColor(true), ThemeManager.SidebarSectionColor(false));
        }
    }
}



