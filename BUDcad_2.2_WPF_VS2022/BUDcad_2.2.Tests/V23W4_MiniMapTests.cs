

using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // Эталоны BUDcad 2.3 w4: мини-карта — чистая логика вписывания.
    public class V23W4_MiniMapTests
    {
        [Fact]
        public void MiniMapFit_ConstrainedByHeight()
        {
            // bbox 100×50 в окно 200×100 с pad 10: k = min(180/100, 80/50) = 1.6
            var f = ThemeManager.ComputeMiniMapFit(0, 0, 100, 50, 200, 100, 10);
            Assert.Equal(1.6, f.Scale, 9);
            Assert.Equal(20.0, f.OffX, 9);
            Assert.Equal(90.0, f.OffY, 9); // (100 + 50*1.6)/2 = 90 (Y инвертирован)
        }

        [Fact]
        public void MiniMapFit_ConstrainedByWidth()
        {
            // bbox 50×100 в окно 200×100 с pad 10: k = min(180/50=3.6, 80/100=0.8) = 0.8
            var f = ThemeManager.ComputeMiniMapFit(0, 0, 50, 100, 200, 100, 10);
            Assert.Equal(0.8, f.Scale, 9);
            Assert.Equal(80.0, f.OffX, 9); // (200 - 50*0.8)/2
            Assert.Equal(90.0, f.OffY, 9); // (100 + 100*0.8)/2 — Y инвертирован
        }

        [Fact]
        public void MiniMapFit_MapsPointsInside()
        {
            var f = ThemeManager.ComputeMiniMapFit(0, 0, 100, 50, 200, 100, 10);
            Assert.InRange(f.OffX + 0 * f.Scale, 10, 190);
            Assert.InRange(f.OffX + 100 * f.Scale, 10, 190);
            Assert.InRange(f.OffY - 0 * f.Scale, 10, 90);
            Assert.InRange(f.OffY - 50 * f.Scale, 10, 90);
        }

        [Fact]
        public void MiniMapFit_CentersShiftedY()
        {
            // w38: bbox со сдвинутым minY (схема в положительных координатах) центрируется:
            // y=minY → низ поля, y=maxY → верх поля; OffY включает bbY·k
            var f = ThemeManager.ComputeMiniMapFit(0, 30, 100, 50, 200, 100, 10);
            Assert.Equal(1.6, f.Scale, 9);
            Assert.Equal(138.0, f.OffY, 9); // (100 + 50*1.6)/2 + 30*1.6 = 90 + 48
            Assert.InRange(f.OffY - 30 * f.Scale, 89.0, 91.0);  // minY → низ поля
            Assert.InRange(f.OffY - 80 * f.Scale, 9.0, 11.0);   // maxY → верх поля
        }

        [Fact]
        public void MiniMapFit_EmptySceneSafe()
        {
            var f = ThemeManager.ComputeMiniMapFit(0, 0, 0, 0, 200, 100, 10);
            Assert.True(f.Scale > 0);
            Assert.InRange(f.OffX + 0, 0, 200);
            Assert.InRange(f.OffY - 0, 0, 100);
        }
    }
}



