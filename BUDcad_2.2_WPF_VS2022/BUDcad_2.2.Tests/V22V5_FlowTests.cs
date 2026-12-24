

using System;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // Эталоны BUDcad 2.2 v5: DashOffset-анимация потока (чистая логика фазы, без GDI).
    public class V22V5_FlowTests
    {
        [Fact]
        public void ComputeFlowPhase_Forward_DeltaMatchesSpeed()
        {
            float p1 = ThemeManager.ComputeFlowPhase(100000.0, 0.018f, 1, 0f);
            float p2 = ThemeManager.ComputeFlowPhase(100900.0, 0.018f, 1, 0f);
            double delta = p2 - p1;
            if (delta < 0) delta += 18.0;
            Assert.InRange(delta, 16.19, 16.21); // 900 мс × 0.018 px/мс = 16.2 px (mod 18)
        }

        [Fact]
        public void ComputeFlowPhase_Backward_DeltaMatchesSpeed()
        {
            float p1 = ThemeManager.ComputeFlowPhase(100000.0, 0.018f, -1, 0f);
            float p2 = ThemeManager.ComputeFlowPhase(100900.0, 0.018f, -1, 0f);
            double delta = p1 - p2;
            if (delta < 0) delta += 18.0;
            Assert.InRange(delta, 16.19, 16.21);
        }

        [Fact]
        public void ComputeFlowPhase_AlwaysInPatternRange()
        {
            for (int i = 0; i < 200; i++)
            {
                float p = ThemeManager.ComputeFlowPhase(i * 137.5, 0.018f, (i % 3) - 1, i * 7.3f);
                Assert.InRange(p, 0f, 18f);
            }
        }

        [Fact]
        public void DisplaySettings_FlowAnimation_DefaultTrue()
        {
            var ds = new DisplaySettings();
            Assert.True(ds.FlowAnimation);
        }

        [Fact]
        public void ThemePalette_FlowColor_Values()
        {
            Assert.Equal(System.Drawing.Color.FromArgb(140, 40, 55, 75), ThemePalette.Light.FlowColor);
            Assert.Equal(System.Drawing.Color.FromArgb(170, 235, 240, 250), ThemePalette.Dark.FlowColor);
        }
    }
}



