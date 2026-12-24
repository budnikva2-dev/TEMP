

using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // Эталоны BUDcad 2.3 w3: glow-пульс и анимация появления — чистая логика.
    public class V23W3_GlowTests
    {
        [Fact]
        public void GlowPhase_Periodic()
        {
            Assert.Equal(ThemeManager.GlowPhase(1234.0), ThemeManager.GlowPhase(1234.0 + 1600.0), 12);
            Assert.Equal(ThemeManager.GlowPhase(1234.0), ThemeManager.GlowPhase(1234.0 - 1600.0), 12);
        }

        [Fact]
        public void GlowPhase_Range()
        {
            for (double t = 0; t < 1600; t += 40)
            {
                double p = ThemeManager.GlowPhase(t);
                Assert.InRange(p, 0.0, 1.0);
            }
        }

        [Fact]
        public void GlowAlpha_EndpointsAndClamp()
        {
            Assert.Equal(0.15, ThemeManager.GlowAlpha(0.0), 9);
            Assert.Equal(0.60, ThemeManager.GlowAlpha(1.0), 9);
            Assert.Equal(1.0, ThemeManager.GlowAlpha(5.0), 9);   // clamp сверху
            Assert.Equal(0.0, ThemeManager.GlowAlpha(-5.0), 9);  // clamp снизу
        }

        [Fact]
        public void AppearanceProgress_EaseOutCubic()
        {
            Assert.Equal(0.0, ThemeManager.AppearanceProgress(0), 9);
            Assert.Equal(0.875, ThemeManager.AppearanceProgress(75), 9);
            Assert.Equal(1.0, ThemeManager.AppearanceProgress(150), 9);
            Assert.Equal(1.0, ThemeManager.AppearanceProgress(10000), 9);
        }
    }
}



