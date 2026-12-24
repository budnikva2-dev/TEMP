

using System;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // Эталоны BUDcad 2.2 v6: сглаживание уровней, спарклайны, теплокарта (чистая логика).
    public class V22V6_AnalyticsTests
    {
        [Fact]
        public void LevelLerp_ConvergesToTarget()
        {
            // при dt = tau уровень проходит ~63.2% пути (экспоненциальное сглаживание)
            double v = ThemeManager.LevelLerp(0.0, 1.0, 350.0, 350.0);
            Assert.InRange(v, 0.630, 0.634);
            Assert.Equal(1.0, ThemeManager.LevelLerp(0.3, 1.0, 0.0, 350.0));          // dt=0 — мгновенно
            Assert.InRange(ThemeManager.LevelLerp(0.0, 1.0, 5000.0, 350.0), 0.99999, 1.0); // dt >> tau — почти на месте
        }

        [Fact]
        public void SparklinePoints_NormalizesBounds()
        {
            var hist = new double[] { 0, 2, 4, 6, 8, 10 };
            var pts = ThemeManager.SparklinePoints(hist, 60, 100f, 50f);
            Assert.Equal(6, pts.Length);
            Assert.InRange(pts[0].Y, 49.9, 50.1);   // минимум — снизу (y инвертирован)
            Assert.InRange(pts[5].Y, -0.1, 0.1);    // максимум — сверху
            Assert.InRange(pts[0].X, -0.1, 0.1);
            Assert.InRange(pts[5].X, 99.9, 100.1);
        }

        [Fact]
        public void SparklinePoints_TruncatesAndHandlesFlat()
        {
            var flat = new double[] { 5, 5, 5, 5 };
            var pts = ThemeManager.SparklinePoints(flat, 60, 100f, 50f);
            Assert.Equal(4, pts.Length);
            foreach (var p in pts) Assert.InRange(p.Y, 24.9, 25.1); // плоская — посередине

            var big = new double[100];
            for (int i = 0; i < 100; i++) big[i] = i;
            var truncated = ThemeManager.SparklinePoints(big, 10, 100f, 50f);
            Assert.Equal(10, truncated.Length);
            Assert.InRange(truncated[0].Y, 49.9, 50.1);  // последняя десятка: начинается с 90 — это минимум
        }

        [Fact]
        public void HeatColor_EndpointsAndClamp()
        {
            Assert.Equal(System.Drawing.Color.FromArgb(60, 130, 245), ThemeManager.HeatColor(0.0));
            Assert.Equal(System.Drawing.Color.FromArgb(245, 190, 60), ThemeManager.HeatColor(0.5));
            Assert.Equal(System.Drawing.Color.FromArgb(235, 60, 50), ThemeManager.HeatColor(1.0));
            var below = ThemeManager.HeatColor(-5.0);   // clamp вниз
            var above = ThemeManager.HeatColor(5.0);    // clamp вверх
            Assert.Equal(ThemeManager.HeatColor(0.0), below);
            Assert.Equal(ThemeManager.HeatColor(1.0), above);
        }

        [Fact]
        public void DisplaySettings_HeatMap_DefaultFalse()
        {
            Assert.False(new DisplaySettings().HeatMap);
        }
    }
}



