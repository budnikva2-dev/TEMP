

using System;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // v87 (КП2.1-К3): кривая Psat воды — IAPWS-IF97 (регион 4). Опорные точки IAPWS R7-97;
    // сверка с открытой реализацией iapws/R (if97.c coef_r4): отклонение ≤ 0.015 %.
    // ДО В87 (протокол): вода — NIST Антуан 0–100 °C + Клаузиус вне диапазона.
    public class WaterIapwsSaturationTests
    {
        [Fact]
        public void V3_IAPWS_ReferencePoints()
        {
            (double tC, double refMPa, double tolPct, string name)[] cases =
            {
                (0.0,        0.000611657, 0.5,   "тройная точка"),
                (25.0,       0.0031698,   0.2,   "25 °C"),
                (50.0,       0.0123513,   0.2,   "50 °C"),
                (99.9743,    0.101325,    0.02,  "нормальная точка кипения"),
                (100.0,      0.101418,    0.05,  "100 °C"),
                (200.0,      1.5549,      0.05,  "200 °C"),
                (300.0,      8.5881,      0.05,  "300 °C"),
                (350.0,      16.529,      0.05,  "350 °C"),
                (373.946,    22.064,      0.05,  "критическая точка")
            };
            foreach (var (tC, refMPa, tolPct, name) in cases)
            {
                bool ex, nd;
                double p = WaterSaturation.PressureMPa(tC, out ex, out nd);
                Assert.False(ex, name + ": внутри диапазона IF97 — без экстраполяции");
                Assert.False(nd, name + ": без noData");
                Assert.InRange(p, refMPa * (1.0 - tolPct / 100.0), refMPa * (1.0 + tolPct / 100.0));
            }
        }

        [Fact]
        public void V3_Monotonic_FullRange()
        {
            double prev = -1.0;
            for (double t = WaterSaturation.TminC; t <= WaterSaturation.TmaxC + 1e-9; t += 1.0)
            {
                bool ex, nd;
                double p = WaterSaturation.PressureMPa(t, out ex, out nd);
                Assert.False(double.IsNaN(p) || double.IsInfinity(p) || p <= 0, $"t={t}: Psat вне физического диапазона");
                Assert.True(p > prev - 1e-15, $"t={t}: Psat немонотонна");
                prev = p;
            }
        }

        [Fact]
        public void V3_LatentHeat_ConsistentWithSlope()
        {
            // К3: ΔH_eff = R·T²·d(lnP)/dT — при 100 °C ≈ 40.7 кДж/моль (литература), допуск ±5 %
            double dh = 8.314462618 * WaterSaturation.DeltaHOverR(100.0) / 1000.0; // кДж/моль
            Assert.InRange(dh, 40.7 * 0.95, 40.7 * 1.05);
        }

        [Fact]
        public void V3_Water_PsatModel_activated()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            var w = ComponentLibrary.Items.FirstOrDefault(c => c != null && c.Name == "Вода");
            Assert.NotNull(w);
            Assert.Equal("IapwsWater", w.PsatModel);
            Assert.Equal("IAPWS-IF97", w.PsatSource);
            bool ex, nd;
            double p200 = w.SaturationPressure(200.0, out ex, out nd);
            Assert.False(ex);
            Assert.InRange(p200, 1.5549 * 0.99, 1.5549 * 1.01); // Антуан-Клаузиус дал бы ~2.00 — теперь IF97
        }
    }
}



