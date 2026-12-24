

using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // v85 (КП2.1-В8, решение коллегии): источники констант + ГЕЙТ непрерывности Psat.
    // «Тест непрерывности Psat на границах Антуана — гейт приёмки, а не пожелание»:
    // константы, не прошедшие гейт, не принимаются. Extended Antoine вне диапазона —
    // Клаузиус от границы с ΔH_eff из наклона Антуана (проверено на воде против литературы).
    // Вещества без источника — low confidence, в приёмочные сцены не допускаются.
    public class PsatGateTests
    {
        private const double Ln10 = 2.302585092994046;

        // Antoine воды: NIST WebBook (mmHg-форма → МПа): A' = A_mmHg + log10(133.322e-6)
        private static Component WaterAntoine(double b = 1730.63, double c = 233.426) => new Component
        {
            Name = "Вода-В8", PsatSource = "NIST WebBook",
            AntoineA = 4.196, AntoineB = b, AntoineC = c,
            AntoineTmin = 0.0, AntoineTmax = 100.0
        };

        [Fact]
        public void V8_Gate_CorrectAntoine_Pass()
        {
            var items = new List<Component> { WaterAntoine() };
            var bad = ComponentLibrary.ValidatePsatGate(items);
            Assert.Empty(bad);
            Assert.False(items[0].LowConfidence);
            bool ex, nd;
            double p100 = items[0].SaturationPressure(100.0, out ex, out nd);
            Assert.InRange(p100, 0.1013 * 0.99, 0.1013 * 1.01); // Psat в МПа: 0.10133 МПа = 1.013 бар
            Assert.False(ex);
        }

        [Fact]
        public void V8_Gate_BrokenAntoine_Rejected()
        {
            // (а) инвертированный знак B — немонотонность; (б) C ведёт в деление на ноль — NaN.
            var bad1 = ComponentLibrary.ValidatePsatGate(new List<Component> { WaterAntoine(b: -1730.63) });
            Assert.Contains(bad1, s => s.Contains("немонотонна"));
            var bad2 = ComponentLibrary.ValidatePsatGate(new List<Component> { WaterAntoine(c: -100.0) });
            Assert.Contains(bad2, s => s.Contains("NaN") || s.Contains("диапазона"));
            // расширенный шаг вне диапазона не спасает от немонотонности
            var bad3 = ComponentLibrary.ValidatePsatGate(new List<Component> { WaterAntoine(b: 1730.63 * -1) });
            Assert.NotEmpty(bad3);
        }

        [Fact]
        public void V8_ExtendedAntoine_Water_AboveAndBelow()
        {
            var c = WaterAntoine();
            bool ex, nd;
            double p120 = c.SaturationPressure(120.0, out ex, out nd);
            Assert.True(ex, "120 °C — вне диапазона: обязана быть экстраполяция");
            Assert.InRange(p120, 0.185, 0.215); // МПа: литература 0.1985, допуск ~±8 % (Клаузиус)
            double pMinus20 = c.SaturationPressure(-20.0, out ex, out nd);
            Assert.True(ex);
            Assert.InRange(pMinus20, 0.00008, 0.0004); // МПа: переохлаждённая жидкость ~0.000125
            // непрерывность на границе 100 °C: сравнение с линейной экстраполяцией соседних точек
            double pBelow = c.SaturationPressure(99.5, out ex, out nd);
            double pIn = c.SaturationPressure(100.0, out ex, out nd);
            double pAbove = c.SaturationPressure(100.5, out ex, out nd);
            double lin = pIn + (pIn - pBelow);
            Assert.True(Math.Abs(pAbove - lin) <= 0.02 * Math.Max(pIn, 1e-12),
                $"разрыв на границе: {pBelow:0.####} → {pAbove:0.####} (лин. {lin:0.####} МПа)");
            // монотонность через границу и дальше
            Assert.True(pAbove > pIn);
            Assert.True(p120 > pAbove);
        }

        [Fact]
        public void V8_LowConfidence_Defaults_NotMarked()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iW = -1, iM = -1;
            for (int i = 0; i < ComponentLibrary.Items.Count; i++)
            {
                if (ComponentLibrary.Items[i].Name == "Вода") iW = i;
                if (ComponentLibrary.Items[i].Name == "Метанол") iM = i;
            }
            Assert.True(iW >= 0 && iM >= 0);
            // v86 (В8-наполнение): вода и метанол получили NIST-константы → больше НЕ low confidence.
            // ДО В86 (протокол): оба были low confidence (точки-заглушки).
            Assert.False(ComponentLibrary.Items[iW].LowConfidence);
            Assert.False(ComponentLibrary.Items[iM].LowConfidence);
            Assert.Equal("IAPWS-IF97", ComponentLibrary.Items[iW].PsatSource); // v87 (К3): вода — IAPWS-IF97
            // Фракции без данных — честно остаются low confidence.
            var frac = ComponentLibrary.Items.FirstOrDefault(c => c != null && c.Name.StartsWith("Фракция"));
            Assert.NotNull(frac);
            Assert.True(frac.LowConfidence);
        }

        [Fact]
        public void V8_Calculate_PsatConfidenceNote()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iM = -1;
            for (int i = 0; i < ComponentLibrary.Items.Count; i++)
                if (ComponentLibrary.Items[i].Name != null && ComponentLibrary.Items[i].Name.StartsWith("Фракция")) { iM = i; break; }
            // v86 (В8-наполнение): метанол больше не low confidence — сцена с фракцией (без данных).
            // ДО В86 (протокол): сцена была с метанолом (заглушка → note).
            var kt1 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Вход", Pressure = 1.0, Temperature = 20.0 };
            var pump = new SceneObject { Kind = ObjectKind.Pump, Name = "Н1", PumpMaxFlow = 100.0, PumpMaxDp = 5.0,
                PumpRunning = true, PumpMinHeadPct = 1.0, PumpCavPressureBar = 0.0 };
            var kt2 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Выход", Pressure = 1.0, Temperature = 20.0 };
            kt1.EnsureDefaultNozzles(); pump.EnsureDefaultNozzles(); kt2.EnsureDefaultNozzles();
            kt1.Composition[iM] = 1.0; kt2.Composition[iM] = 1.0; // метанол — в дефолтной библиотеке low confidence
            var inNoz = pump.Nozzles.First(n => n.Role == NozzleRole.PumpIn);
            var outNoz = pump.Nozzles.First(n => n.Role == NozzleRole.PumpOut);
            var conns = new List<SceneConnection>
            {
                new SceneConnection { FromId = kt1.Id, ToId = pump.Id, FromNozzleId = kt1.Nozzles.First().Id, ToNozzleId = inNoz.Id,
                    Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() },
                new SceneConnection { FromId = pump.Id, ToId = kt2.Id, FromNozzleId = outNoz.Id, ToNozzleId = kt2.Nozzles.First().Id,
                    Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() }
            };
            var settings = new HydraulicSettings { MaxIterations = 500, Tolerance = 1e-10, RelaxationFactor = 1.0, MinPressureBar = 0.001, DynamicCapacity = false };
            var res = HydraulicEngine.Calculate(new List<SceneObject> { kt1, pump, kt2 }, conns, settings);
            Assert.NotNull(res.PsatConfidenceNote);
            Assert.True(res.PsatConfidenceNote.Contains("Фракция"), "note=" + res.PsatConfidenceNote);
            Assert.Contains("low confidence", res.PsatConfidenceNote);
            // Чистая сцена без составов — пометки нет
            var kt1b = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Вход", Pressure = 1.0, Temperature = 20.0 };
            var kt2b = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Выход", Pressure = 1.0, Temperature = 20.0 };
            kt1b.EnsureDefaultNozzles(); kt2b.EnsureDefaultNozzles();
            var res2 = HydraulicEngine.Calculate(new List<SceneObject> { kt1b, kt2b },
                new List<SceneConnection> { new SceneConnection { FromId = kt1b.Id, ToId = kt2b.Id, FromNozzleId = kt1b.Nozzles.First().Id, ToNozzleId = kt2b.Nozzles.First().Id, Diameter = 0.1, Length = 10.0, Branches = new List<ArmatureBranch>() } },
                settings);
            Assert.Null(res2.PsatConfidenceNote);
        }
    }
}



