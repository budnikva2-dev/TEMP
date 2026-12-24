

using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // Эталоны BUDcad 2.3 w8: статусбар — чип состояния (чистая логика).
    public class V23W8_StatusTests
    {
        [Fact]
        public void StatusChip_Errors_Red()
        {
            var c = ThemeManager.StatusChip(true, false, false);
            Assert.Equal("ОШИБКА", c.Text);
            Assert.Equal(255, c.Bg.A);
            Assert.Equal(178, c.Bg.R);
            Assert.Equal(255, c.Fg.A);
        }

        [Fact]
        public void StatusChip_NotConverged_BlinksByParity()
        {
            var even = ThemeManager.StatusChip(false, false, true);
            var odd = ThemeManager.StatusChip(false, false, false);
            Assert.Equal("НЕ СОШЛОСЬ", even.Text);
            Assert.Equal(even.Bg.R, odd.Bg.R);
            Assert.Equal(even.Bg.G, odd.Bg.G);
            Assert.True(even.Bg.A > odd.Bg.A, "чётный тик — ярче (мигание)");
        }

        [Fact]
        public void StatusChip_Converged_Green()
        {
            var c = ThemeManager.StatusChip(false, true, false);
            Assert.Equal("СОШЛОСЬ", c.Text);
            Assert.Equal(24, c.Bg.R);
            Assert.Equal(132, c.Bg.G);
            Assert.Equal(96, c.Bg.B);
        }
    }
}



