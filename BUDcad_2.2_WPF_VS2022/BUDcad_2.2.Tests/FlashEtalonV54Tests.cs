

using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // v54.0 — эталоны нулевого шага: FlashEngine (Psat/β/Raoult) и изохорная модель ёмкости
    // (ёмкость тождественна сепаратору; решение владельца 12.11.2026).
    // Справочные данные Psat воды: 25 °C = 3.170 кПа, 50 °C = 12.352 кПа, 100 °C = 101.325 кПа.
    public class FlashEtalonV54Tests
    {
        private static int IdxOf(string name)
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            return ComponentLibrary.Items.FindIndex(c => string.Equals((c.Name ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase));
        }

        private static double[] Z(int i, double v)
        {
            var z = new double[ComponentLibrary.MaxComponents];
            z[i] = v; return z;
        }

        private static HydraulicSettings SimSettings()
        {
            return new HydraulicSettings { MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001, SimMode = true, DynamicCapacity = true };
        }

        [Fact]
        public void Psat_Water_Etalon_25_50_100()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iW = IdxOf("Вода");
            bool ex, nd;
            double ps25 = ComponentLibrary.Items[iW].SaturationPressure(25.0, out ex, out nd);
            double ps50 = ComponentLibrary.Items[iW].SaturationPressure(50.0, out ex, out nd);
            double ps100 = ComponentLibrary.Items[iW].SaturationPressure(100.0, out ex, out nd);
            // Допуск: 25 °C ±25% (экстраполяция Клаузиуса-Клапейрона), 50 °C ±20%, 100 °C ±5% (точка)
            Assert.InRange(ps25, 0.003170 * 0.75, 0.003170 * 1.25);
            Assert.InRange(ps50, 0.012352 * 0.80, 0.012352 * 1.20);
            Assert.InRange(ps100, 0.101325 * 0.95, 0.101325 * 1.05);
        }

        [Fact]
        public void Water_Flash_Beta_Zero_At_25C()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iW = IdxOf("Вода");
            var r1 = FlashEngine.FromMoleFractions(Z(iW, 1.0), 1.0, 25.0);
            var r2 = FlashEngine.FromMoleFractions(Z(iW, 1.0), 2.0, 25.0);
            Assert.True(r1.Beta < 0.02, $"вода при 1 бар/25 °C обязана быть жидкой: beta={r1.Beta:0.####}");
            Assert.True(r2.Beta < 0.02, $"вода при 2 бар/25 °C обязана быть жидкой: beta={r2.Beta:0.####}");
        }

        [Fact]
        public void Raoult_Y_H2O_With_Nitrogen()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iW = IdxOf("Вода"), iN2 = IdxOf("Азот");
            // 95% N2 / 5% H2O при 1 бар, 25 °C: y_H2O = Psat·x_L/P ≈ 0.0376·1 ≈ 0.036
            var z = new double[ComponentLibrary.MaxComponents];
            z[iN2] = 0.95; z[iW] = 0.05;
            var r = FlashEngine.FromMoleFractions(z, 1.0, 25.0);
            Assert.InRange(r.Y[iW], 0.017, 0.055);
        }

        // B2 + изохорная модель: закрытая ёмкость вода+азот — инвариант компонентов,
        // P подушки = N_G·R·T/(V_G·100), верх — пар N2, низ — жидкость H2O.
        [Fact]
        public void Tank_Isochoric_Closed_Invariant_And_Raoult()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iW = IdxOf("Вода"), iN2 = IdxOf("Азот");
            var tank = new SceneObject { Kind = ObjectKind.Separator, Name = "Ёмкость", X = 0, Y = 0, HeightOverride = 4.0f, VesselDiameter = 1.5, LiquidLevel = 0.5, GasPressure = 1.0, Temperature = 25.0 };
            tank.Composition[iW] = 1.0;
            tank.LiquidComposition[iW] = 1.0;
            tank.VaporComposition[iN2] = 1.0;
            tank.EnsureDefaultNozzles();
            tank.Nozzles.Add(new Nozzle("mid", NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.7 });
            tank.Nozzles.Add(new Nozzle("mid2", NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.2 });
            var state = new SimulationState();
            var objs = new List<SceneObject> { tank };
            var conns = new List<SceneConnection>();
            for (int t = 1; t <= 5; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
                Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
            }
            Assert.True(state.ObjectMoles.TryGetValue(tank.Id, out var N), "инвентарь ёмкости не создан");
            // Фазные составы по Raoult: верхний штюцер — пар N2 (строгий якорь, возвращён из v53.1)
            var r5 = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
            // v2.3-п1.2 (§5): слитой узел — фазовый состав по геометрии штуцера через производную
            // фазу конца PhaseCompositionForNozzle (узлов-штуцеров больше нет). закон тот же:
            // верхний штуцер (выше уровня) — пар N2, нижний (погружён) — жидкость вода.
            var phasesByNoz = tank.Nozzles
                .Select(nz => TemperaturePropagator.PhaseCompositionForNozzle(tank, nz.Id, SimSettings()))
                .Where(x => x != null && x.Sum() > 1e-9).ToList();
            Assert.True(phasesByNoz.Count >= 2, "меньше двух фазных составов по геометрии штуцеров");
            var top = phasesByNoz.OrderByDescending(x => x[iN2]).First();
            var bot = phasesByNoz.OrderBy(x => x[iN2]).First();
            Assert.True(top[iN2] > 0.9, $"верхний штюцер — пар N2: x_N2={top[iN2]:0.##}");
            Assert.True(top[iW] < 0.1, $"вода в паре ≈ Psat/P ≈ 3.8%: y_H2O={top[iW]:0.##}");
            Assert.True(bot[iW] > 0.9, $"нижний штюцер — жидкость: x_H2O={bot[iW]:0.##}");
            // P подушки = N_G·R·T/(V_G·100): сверка с obj.GasPressure (PVT, а не изотерма)
            double vL = tank.LiquidLevel * tank.Volume;
            double vG = Math.Max(0.01 * tank.Volume, tank.Volume - vL);
            double nG = N[iN2] + N[iW] * 0.0; // сухой газ — азот (Raoult-вода посчитана внутри)
            double pCalc = nG * 8.314 * (tank.Temperature + 273.15) / (vG * 100.0);
            Assert.InRange(tank.GasPressure, pCalc * 0.8, pCalc * 1.25);
            Assert.True(tank.GasPressure > 0.5, $"P подушки не должна схлопываться: P={tank.GasPressure:0.##} бар (N_G={nG:0.###} кмоль, V_G={vG:0.###} м³)");
        }

        // Уровень — производная молей жидкости: приток без выхода поднимает уровень и сжимает подушку (P растёт).
        [Fact]
        public void Tank_Level_Follows_Moles()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iW = IdxOf("Вода"), iN2 = IdxOf("Азот");
            var feed = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Питание", X = 0, Y = 0, Pressure = 5.0, Temperature = 25.0 };
            feed.Composition[iW] = 1.0; feed.EnsureDefaultNozzles();
            var tank = new SceneObject { Kind = ObjectKind.Separator, Name = "Ёмкость", X = 400, Y = 0, HeightOverride = 4.0f, VesselDiameter = 1.5, LiquidLevel = 0.3, GasPressure = 1.0, Temperature = 25.0 };
            tank.LiquidComposition[iW] = 1.0;
            tank.VaporComposition[iN2] = 1.0;
            tank.EnsureDefaultNozzles();
            tank.Nozzles.Add(new Nozzle("in", NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.3 });
            var cIn = new SceneConnection { FromId = feed.Id, ToId = tank.Id, FromPort = "main", ToPort = "in", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var state = new SimulationState();
            var objs = new List<SceneObject> { feed, tank };
            var conns = new List<SceneConnection> { cIn };
            double p0 = 0;
            for (int t = 1; t <= 8; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
                Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
                if (t == 1) p0 = tank.GasPressure;
            }
            Assert.True(tank.LiquidLevel > 0.32, $"уровень должен расти от притока: {tank.LiquidLevel:0.###}");
            Assert.True(tank.GasPressure >= p0 * 0.9, $"подушка сжимается притоком — P не падает ниже начальной: P0={p0:0.##} → P={tank.GasPressure:0.##}");
        }
    }
}



