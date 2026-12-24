

﻿// ==============================================================================
// BUDcad 2.2.Tests — IntegrationProbeV47Tests.cs (v47)
// Эталоны по «новой партии» технолога (КП1.2 11.11.2026):
//  (1) ПОЛНАЯ динамика ёмкости: уровень НАКАПЛИВАЕТСЯ при притоке (закрытая ёмкость —
//      газ над уровнем сжимается, P растёт) и СПАДАЕТ при дренаже;
//  (2) длина по трассе с опорным масштабом: TrackByTrace — растяжение трассы пересчитывает
//      заданную длину пропорционально пиксельной длине;
//  (3) выноска уровня: тенденция (LevelTrend) выставляется расчётом.
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class IntegrationProbeV47Tests
    {
        private static HydraulicSettings SettingsSim() => new HydraulicSettings
        { MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001,
          SimMode = true, DynamicCapacity = true, TimeStepSeconds = 1.0 };

        private static HydraulicSettings SettingsStatic() => new HydraulicSettings
        { MaxIterations = 500, Tolerance = 1e-10, RelaxationFactor = 1.0, MinPressureBar = 0.001, DynamicCapacity = false }; // v55.16 (п.107): прежняя семантика

        private static int IdxOf(string name)
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int i = ComponentLibrary.Items.FindIndex(c => string.Equals((c.Name ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase));
            Assert.True(i >= 0, $"компонент «{name}» не найден в библиотеке");
            return i;
        }

        private static (List<SceneObject> objs, List<SceneConnection> conns, SceneObject tank) BuildTankScene(
            double level0, bool feedSide, double ktPressure)
        {
            int iWater = IdxOf("Вода");
            int iN2 = IdxOf("Азот");
            var tank = new SceneObject { Kind = ObjectKind.Tank, Name = "Т1", VesselDiameter = 1.5, HeightOverride = 3.75f, VesselShape = VesselShape.Vertical, LiquidLevel = level0, GasPressure = 1.0, Temperature = 25.0 };
            tank.Composition[iN2] = 1.0;              // газовая подушка — азот
            tank.LiquidComposition[iWater] = 1.0;     // жидкая фаза — вода
            tank.Nozzles.Add(new Nozzle("in", NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 180, HeightFrac = 0.3 });
            tank.Nozzles.Add(new Nozzle("top", NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 180, HeightFrac = 0.95 });

            var kt = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Вода", Pressure = ktPressure, Temperature = 25.0 };
            kt.Composition[iWater] = 1.0;
            kt.EnsureDefaultNozzles();
            var c1 = feedSide
                ? new SceneConnection { FromId = kt.Id, ToId = tank.Id, FromPort = "main", ToPort = "in", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() }
                : new SceneConnection { FromId = tank.Id, ToId = kt.Id, FromPort = "in", ToPort = "main", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            return (new List<SceneObject> { kt, tank }, new List<SceneConnection> { c1 }, tank);
        }

        [Fact]
        public void TankFill_FillsLevel_RaisesGasPressure()
        {
            var (objs, conns, tank) = BuildTankScene(level0: 0.0, feedSide: true, ktPressure: 2.0);
            var state = new SimulationState();
            double lvl1 = double.NaN, lvl30 = double.NaN, p1 = double.NaN, p30 = double.NaN, trend15 = 0.0;
            for (int t = 1; t <= 30; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, SettingsSim(), state, 1.0);
                Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
                if (t == 1) { lvl1 = tank.LiquidLevel; p1 = tank.GasPressure; }
                if (t == 15) trend15 = tank.LevelTrend; // v55.3 (п.59): тренд при АКТИВНОМ притоке
                if (t == 30) { lvl30 = tank.LiquidLevel; p30 = tank.GasPressure; }
            }
            Assert.True(!double.IsNaN(lvl30) && lvl30 > 0.15, $"уровень не накопился: L30={lvl30:0.###} (ожидалось > 0.15)");
            Assert.True(lvl30 > lvl1, $"уровень не растёт: L1={lvl1:0.###}, L30={lvl30:0.###}");
            Assert.True(!double.IsNaN(p30) && p30 > 1.05, $"газ не сжался: P30={p30:0.####} бар (ожидалось > 1.05)");
            // выноска: тенденция «набор» — при активном притоке (v55.3 п.59: ζ пологой трубы снят,
            // tank наполняется быстрее и к 30-му тику упирается в равновесие — тренд может «дыхать»)
            Assert.True(trend15 > 0.5, $"тенденция не выставлена при активном притоке: {trend15:0.#}");
        }

        [Fact]
        public void TankDrain_DrainsLevel()
        {
            var (objs, conns, tank) = BuildTankScene(level0: 0.5, feedSide: false, ktPressure: 0.2);
            var state = new SimulationState();
            double lvl1 = double.NaN, lvl20 = double.NaN, trend5 = 0.0;
            for (int t = 1; t <= 20; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, SettingsSim(), state, 1.0);
                Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
                if (t == 1) lvl1 = tank.LiquidLevel;
                if (t == 5) trend5 = tank.LevelTrend; // в середине дренажа отток ещё идёт
                if (t == 20) lvl20 = tank.LiquidLevel;
            }
            Assert.True(!double.IsNaN(lvl20) && lvl20 < 0.45, $"уровень не спадает при дренаже: L1={lvl1:0.###}, L20={lvl20:0.###}");
            Assert.True(trend5 < -0.5, $"тенденция спада не выставлена в середине дренажа: {trend5:0.#}");
        }

        [Fact]
        public void TracePathPixels_SumsXYSegments()
        {
            var from = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "A", X = 0, Y = 0 };
            var to = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "B", X = 0, Y = 300 };
            from.EnsureDefaultNozzles(); to.EnsureDefaultNozzles();
            var c = new SceneConnection { FromId = from.Id, ToId = to.Id, FromPort = "main", ToPort = "main" };
            double l0 = SceneConnection.TracePathPixels(from, to, c);
            Assert.InRange(l0, 299.0, 301.0);
            c.BendPoints.Add(new PipeBendPoint { X = 150, Y = 50, Elevation = 0, Order = 1 });
            double l1 = SceneConnection.TracePathPixels(from, to, c);
            // 0,0→150,50 ≈ 158.1; 150,50→0,300 ≈ 291.5; итого ≈ 449.6
            Assert.InRange(l1, 448.0, 451.0);
        }

        [Fact]
        public void TrackByTrace_LengthScalesWithStretch()
        {
            var kt1 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "A", Pressure = 2.0, X = 0, Y = 0 };
            var kt2 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "B", Pressure = 1.0, X = 0, Y = 400 };
            kt1.EnsureDefaultNozzles(); kt2.EnsureDefaultNozzles();
            var c = new SceneConnection { FromId = kt1.Id, ToId = kt2.Id, FromPort = "main", ToPort = "main", Diameter = 0.1, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            c.Length = 10.0; c.TrackByTrace = true; c.TraceRefPixels = 200.0; // трасса растянута вдвое против опоры
            var res = HydraulicEngine.Calculate(new List<SceneObject> { kt1, kt2 }, new List<SceneConnection> { c }, SettingsStatic());
            Assert.True(res.Errors.Count == 0, "ошибки: " + string.Join("; ", res.Errors.Take(3)));
            var edgeTr = res.Edges.First(e => e.ConnId == c.Id);
            // контрольная сцена: та же трасса без трекинга (длина = заданная 10 м)
            var c0 = new SceneConnection { FromId = kt1.Id, ToId = kt2.Id, FromPort = "main", ToPort = "main", Diameter = 0.1, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            c0.Length = 10.0;
            var res0 = HydraulicEngine.Calculate(new List<SceneObject> { kt1, kt2 }, new List<SceneConnection> { c0 }, SettingsStatic());
            var edge0 = res0.Edges.First(e => e.ConnId == c0.Id);
            // v47: R пропорционален длине (FrictionToR ~ L): L=20 против L=10 → R вдвое больше
            double ratio = edgeTr.R / Math.Max(1e-9, edge0.R);
            Assert.InRange(ratio, 1.85, 2.15);
        }
    }
}



