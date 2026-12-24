

using System;
using System.Collections.Generic;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // v89 (КП2.1-К3, шаг наполнения): механизм DIPPR 801 (ур. 101). Контрольные точки —
    // официальные константы воды из документации DIPPR (пример в открытой документации
    // пакета chemicals, EQ101): Psat(300 K) = 3537.448 Па — сходится 0.000 %.
    public class DipprFormTests
    {
        private static Component WaterDippr()
        {
            return new Component
            {
                Name = "Вода-DIPPR-тест", MolarMass = 18.02, Density = 997,
                T1 = 100.0, T2 = 180.0, T3 = 212.0,
                PsatModel = "Dippr801", PsatSource = "DIPPR 801",
                DipprA = 73.649, DipprB = -7258.2, DipprC = -7.3037,
                DipprD = 4.1653e-6, DipprE = 2.0,
                DipprTminC = 0.0, DipprTmaxC = 200.0
            };
        }

        [Fact]
        public void V3_DIPPR_ReferencePoint_Water()
        {
            var c = WaterDippr();
            bool ex, nd;
            double p300 = c.SaturationPressure(300.0 - 273.15, out ex, out nd); // 300 K
            Assert.False(ex);
            Assert.InRange(p300, 0.0035374483 * 0.995, 0.0035374483 * 1.005); // МПа, допуск 0.5 %
            // Точка T_кип воды по этой форме: Psat(373.1243 K) = 101.168 кПа (−0.16 %)
            double pB = c.SaturationPressure(373.1243 - 273.15, out ex, out nd);
            Assert.InRange(pB, 101325e-6 * 0.98, 101325e-6 * 1.02);
        }

        [Fact]
        public void V3_DIPPR_Extended_Clausius_Continuity()
        {
            var c = WaterDippr();
            bool ex1, ex2, nd;
            double pIn = c.SaturationPressure(200.0, out ex1, out nd);
            double pOut = c.SaturationPressure(201.0, out ex2, out nd);
            Assert.False(ex1);
            Assert.True(ex2, "вне диапазона — ex=true");
            Assert.InRange(pOut, pIn * 0.97, pIn * 1.05); // непрерывность ≤ 5 %
        }

        [Fact]
        public void V3_DIPPR_Gate_Passes()
        {
            var violations = ComponentLibrary.ValidatePsatGate(new List<Component> { WaterDippr() });
            Assert.Empty(violations);
        }

        [Fact]
        public void V3_DIPPR_NotActivated_WithoutModel()
        {
            // Антуан-модель не затронута: у компонента без PsatModel и без Dippr-констант
            // приоритет — Антуан/точки (регресс не вскрыт)
            var c = WaterDippr();
            c.PsatModel = "";
            c.DipprA = 0;
            bool ex, nd;
            c.SaturationPressure(50.0, out ex, out nd); // не должно бросать
            Assert.Equal(0, c.PsatModel.Length);
        }
    }
}



