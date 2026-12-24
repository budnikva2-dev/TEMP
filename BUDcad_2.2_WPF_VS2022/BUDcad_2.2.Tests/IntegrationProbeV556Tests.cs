

using System;
using System.Drawing;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // v55.6 (КП1.2 СЛОЖНАЯ партия №1): п.43 «вид сверху» — согласованность проекций
    public class IntegrationProbeV556Tests
    {
        // ---- п.43: Unproject(Project(x,y)) == (x,y) в ОБЕИХ проекциях (изометрия/топ-вид) ----
        [Fact]
        public void TopView_Roundtrip()
        {
            var c = new CanvasControl();
            Assert.False(c.TopView, "по умолчанию — изометрия");
            bool wasIso = c.TopView;
            // Изометрия: точка на плоскости (z=0) обратима
            var pIso = c.Project(12.5f, -7.25f, 0f);
            var wIso = c.Unproject(pIso, 0f);
            Assert.True(Math.Abs(wIso.X - 12.5f) < 1e-3 && Math.Abs(wIso.Y - (-7.25f)) < 1e-3,
                $"изометрия: roundtrip расходится ({wIso.X:0.###}, {wIso.Y:0.###})");
            // Топ-вид: ВКЛ — roundtrip точен, ВЫСОТА не влияет на позицию
            c.TopView = true;
            Assert.True(c.TopView);
            var pTopA = c.Project(12.5f, -7.25f, 0f);
            var pTopB = c.Project(12.5f, -7.25f, 6.0f);
            Assert.True(Math.Abs(pTopA.X - pTopB.X) < 1e-4 && Math.Abs(pTopA.Y - pTopB.Y) < 1e-4,
                "в топ-виде высота должна игнорироваться в позиции");
            var wTop = c.Unproject(pTopA);
            Assert.True(Math.Abs(wTop.X - 12.5f) < 1e-4 && Math.Abs(wTop.Y - (-7.25f)) < 1e-4,
                $"топ-вид: roundtrip расходится ({wTop.X:0.###}, {wTop.Y:0.###})");
            // Направление «север» (−Y) — вверх на экране (экранный Y меньше)
            var north = c.Project(0f, -10f, 0f);
            var origin = c.Project(0f, 0f, 0f);
            Assert.True(north.Y < origin.Y, "в топ-виде −Y (север) должен идти вверх по экрану");
            c.TopView = wasIso;
        }
    }
}



