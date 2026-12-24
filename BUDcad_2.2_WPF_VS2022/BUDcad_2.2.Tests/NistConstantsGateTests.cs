

using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // v86 (КП2.1-В8-НАПОЛНЕНИЕ): самопроверка внесённых NIST-констант — Psat(T_кип) ≈ 0.1013 МПа
    // для всех 8 веществ с Антуаном (нормальная точка кипения = T1 библиотеки, если она в диапазоне).
    // ДО В86 (протокол пере-эталонирования): Psat этих веществ — точки-заглушки (интерполяция/кламп).
    public class NistConstantsGateTests
    {
        [Fact]
        public void V8_NIST_Psat_BoilingPoints()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            var cases = new (string name, double tBoil, double tmin, double tmax)[]
            {
                ("Вода", 100.0, 0.0, 100.0),
                ("Метанол", 64.7, -14.0, 65.0),
                ("Этанол", 78.4, -3.0, 96.0),
                ("Этан", -88.6, -143.0, -32.0),
                ("Пропан", -42.1, -145.0, -32.0),
                ("н-Бутан", -0.5, -78.0, 19.0),
                ("Бензол", 80.1, 8.0, 80.5),
                ("Толуол", 110.6, 6.0, 111.0)
            };
            foreach (var (name, tBoil, tmin, tmax) in cases)
            {
                var c = ComponentLibrary.Items.FirstOrDefault(x => x != null && x.Name == name);
                Assert.NotNull(c);
                if (name == "Вода")
                    Assert.Equal("IAPWS-IF97", c.PsatSource); // v87 (К3): вода перешла на IF97
                else
                    Assert.Equal("NIST WebBook", c.PsatSource);
                Assert.False(c.LowConfidence);
                // T_кип обязана быть в диапазоне Антуана (иначе самопроверка не имеет смысла)
                Assert.InRange(tBoil, tmin, tmax);
                Assert.True(tBoil >= c.AntoineTmin && tBoil <= c.AntoineTmax,
                    $"{name}: T_кип {tBoil} вне фактического диапазона Антуана [{c.AntoineTmin};{c.AntoineTmax}]");
                bool ex, nd;
                double ps = c.SaturationPressure(tBoil, out ex, out nd);
                Assert.False(ex, $"{name}: T_кип {tBoil} должна быть внутри [{tmin};{tmax}], ex={ex}, Psat={ps:0.######}");
                Assert.InRange(ps, 0.1013 * 0.98, 0.1013 * 1.02); // допуск ±2 %
            }
        }

        [Fact]
        public void V8_Gate_AllLibrary_Pass()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            Assert.Empty(ComponentLibrary.PsatGateViolations); // все 8 констант прошли гейт
        }

        [Fact]
        public void V8_LowConfidence_Count_Declines()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int low = ComponentLibrary.Items.Count(c => c != null && c.LowConfidence);
            int nist = ComponentLibrary.Items.Count(c => c != null && c.PsatSource == "NIST WebBook"); // v87: вода → IAPWS-IF97, NIST = 7
            Assert.Equal(7, nist); // v87 (К3): вода теперь IAPWS-IF97
            Assert.Equal(ComponentLibrary.Items.Count - 8, low);
        }
    }
}



