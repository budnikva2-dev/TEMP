

using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // Эталоны BUDcad 2.2 v7: плавный зум — чистая логика завершения и сходимости.
    public class V22V7_ZoomTests
    {
        [Theory]
        [InlineData(0.996, 1.0, true)]    // разница 0.4% ≤ порога 0.5% — завершена
        [InlineData(1.006, 1.0, false)]   // разница 0.6% > порога — ещё идёт
        [InlineData(0.994, 1.0, false)]   // разница 0.6% > порога — ещё идёт
        [InlineData(10.0, 10.0, true)]    // на месте — завершена
        [InlineData(0.0, 10.0, false)]    // стартовая точка — не завершена
        public void ZoomFinished_Threshold(double cur, double target, bool expected)
        {
            Assert.Equal(expected, ThemeManager.ZoomFinished(cur, target));
        }

        [Fact]
        public void ZoomAnim_CompletesWithin8Tau()
        {
            // шаг анимации зума: τ=80 мс; за 8·τ (640 мс) разница уходит ниже 0.5%
            double s = 10.0; const double target = 120.0;
            for (int i = 0; i < 8 && s != target; i++)
            {
                if (ThemeManager.ZoomFinished(s, target)) break;
                s = ThemeManager.LevelLerp(s, target, 80.0, 80.0);
            }
            Assert.True(ThemeManager.ZoomFinished(s, target), "не сошлось за 8·τ");
        }

        [Fact]
        public void LevelLerp_Tau80_MidpointCheck()
        {
            // за один шаг τ=80 мс уровень проходит ~63.2% пути
            double v = ThemeManager.LevelLerp(10.0, 120.0, 80.0, 80.0);
            Assert.InRange(v, 10.0 + (120.0 - 10.0) * 0.630, 10.0 + (120.0 - 10.0) * 0.634);
        }
    }
}



