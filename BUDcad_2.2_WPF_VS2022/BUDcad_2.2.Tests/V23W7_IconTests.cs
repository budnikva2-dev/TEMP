

using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // Эталоны BUDcad 2.3 w7: SidebarIcons — чистая нормализация размера (рендер на Linux
// в эталонах недоступен: System.Drawing.Common — урок w7; кэш по (id, size) — приёмка).
public class V23W7_IconTests
    {
        [Theory]
        [InlineData("calc_play", 0, 32)]
        [InlineData("calc_play", 40, 40)]
        [InlineData("obj_Tank", 0, 64)]
        [InlineData("obj_Tank", 40, 40)]
        public void NormalizedSize_Rules(string id, int size, int expected)
        {
            Assert.Equal(expected, SidebarIcons.NormalizedSize(id, size));
        }

        [Fact]
        public void NormalizedSize_NullId()
        {
            Assert.Equal(32, SidebarIcons.NormalizedSize(null, 0));
        }
    }
}



