// ==============================================================================
// BUDcad 2.2.Tests — VesselBetweenBoundariesTests.cs
// ЗАДАЧА: ёмкость как сток («чёрная дыра»). Проверка гипотезы синтетикой.
// Сцена: КРТ-источник 3 бар → труба (d=0.1, L=10, λ=0.02) → ЁМКОСТЬ →
//        труба (d=0.1, L=10, λ=0.02) → КРТ-приёмник 1 бар. Вода.
// Все объекты на ОДНОЙ отметке, штуцеры ёмкости на одной высоте, уровень 0 —
// гидростатический столб исключён, поэтому давление пассивной ёмкости ОБЯЗАНО
// лежать между границами. Уровень 0 — как у технолога; состав НЕ задан
// (нулевой) — это отдельный факт, который должен быть виден в замере.
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class VesselBetweenBoundariesTests
    {
        private static HydraulicSettings SettingsSim() => new HydraulicSettings
        {
            MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001,
            SimMode = true, DynamicCapacity = true, TimeStepSeconds = 1.0, AddNoise = false
        };

        private static int IdxOf(string name)
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int i = ComponentLibrary.Items.FindIndex(c => string.Equals((c.Name ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase));
            Assert.True(i >= 0, $"компонент «{name}» не найден в библиотеке");
            return i;
        }

        /// <summary>Синтетическая сцена «источник → труба → ёмкость → труба → приёмник».</summary>
        private static (List<SceneObject> objs, List<SceneConnection> conns, SceneObject tank,
                        SceneConnection cIn, SceneConnection cOut, SceneObject ktSrc, SceneObject ktRecv)
            BuildScene(bool withWaterComposition, double level)
        {
            int iWater = IdxOf("Вода");
            var tank = new SceneObject
            {
                Kind = ObjectKind.Tank, Name = "Ёмкость", Elevation = 0f,
                LiquidLevel = level, GasPressure = 1.0, Temperature = 25.0,
                VesselDiameter = 1.5, HeightOverride = 3.75f, VesselShape = VesselShape.Vertical
            };
            if (withWaterComposition)
            {
                tank.Composition[iWater] = 1.0;
                tank.LiquidComposition[iWater] = 1.0;
            }
            // Штуцеры на ОДНОЙ отметке (HeightFrac = 0.5) — гидростатический столб одинаков.
            tank.Nozzles.Add(new Nozzle("in", NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 180, HeightFrac = 0.5 });
            tank.Nozzles.Add(new Nozzle("out", NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.5 });
            var inNoz = tank.Nozzles[0];
            var outNoz = tank.Nozzles[1];

            var ktSrc = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Источник", Pressure = 3.0, Temperature = 25.0 };
            ktSrc.Composition[iWater] = 1.0;
            ktSrc.EnsureDefaultNozzles();
            var ktRecv = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Приёмник", Pressure = 1.0, Temperature = 25.0 };
            ktRecv.Composition[iWater] = 1.0;
            ktRecv.EnsureDefaultNozzles();

            var cIn = new SceneConnection
            {
                FromId = ktSrc.Id, ToId = tank.Id,
                FromNozzleId = ktSrc.Nozzles.First().Id, ToNozzleId = inNoz.Id,
                Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>()
            };
            var cOut = new SceneConnection
            {
                FromId = tank.Id, ToId = ktRecv.Id,
                FromNozzleId = outNoz.Id, ToNozzleId = ktRecv.Nozzles.First().Id,
                Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>()
            };
            return (new List<SceneObject> { ktSrc, tank, ktRecv }, new List<SceneConnection> { cIn, cOut },
                    tank, cIn, cOut, ktSrc, ktRecv);
        }

        private static string F(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);

        /// <summary>Прогон 60 тиков и два инварианта: границы давления и непрерывность расхода.</summary>
        private static void RunScenario(bool withWaterComposition, double level)
        {
            var sc = BuildScene(withWaterComposition, level);
            var state = new SimulationState();
            HydraulicResult res = null;
            var errs = new List<string>();
            for (int t = 1; t <= 60; t++)
            {
                res = HydraulicEngine.SimulateTick(sc.objs, sc.conns, SettingsSim(), state, 1.0);
                if (res.Errors != null && res.Errors.Count > 0)
                    foreach (var e in res.Errors.Take(3)) errs.Add("t" + t + ": " + e);
            }

            var tankNodes = res.Nodes.Where(n => n.ObjId == sc.tank.Id).ToList();
            Assert.True(tankNodes.Count > 0, "у ёмкости нет ни одного узла в результате расчёта");
            string tankPs = string.Join(",", tankNodes.Select(n => F(n.Pressure)));
            bool tankIsBoundary = tankNodes.Any(n => n.IsBoundary);
            double pTank = tankNodes.Average(n => n.Pressure);
            var srcNode = res.Nodes.FirstOrDefault(n => n.ObjId == sc.ktSrc.Id);
            var recNode = res.Nodes.FirstOrDefault(n => n.ObjId == sc.ktRecv.Id);
            double pSrc = (srcNode != null && !double.IsNaN(srcNode.Pressure)) ? srcNode.Pressure : sc.ktSrc.Pressure;
            double pRec = (recNode != null && !double.IsNaN(recNode.Pressure)) ? recNode.Pressure : sc.ktRecv.Pressure;
            var eIn = res.Edges.FirstOrDefault(e => e.ConnId == sc.cIn.Id);
            var eOut = res.Edges.FirstOrDefault(e => e.ConnId == sc.cOut.Id);
            double qIn = eIn != null ? eIn.Q * 3600.0 : double.NaN;
            double qOut = eOut != null ? eOut.Q * 3600.0 : double.NaN;

            string rep =
                "Ёмкость между границами: Pёмк=" + F(pTank) + " бар (узлы: " + tankPs + ", IsBoundary=" + tankIsBoundary + ")" +
                ", Pисточника=" + F(pSrc) + ", Pприёмника=" + F(pRec) +
                ", Qвх=" + F(qIn) + " м3/ч, Qвых=" + F(qOut) + " м3/ч" +
                ", уровень=" + F(sc.tank.LiquidLevel) + ", GasPressure=" + F(sc.tank.GasPressure) +
                ", Isolated=" + string.Join("/", tankNodes.Select(n => n.Isolated)) +
                ", Converged=" + res.Converged + ", iters=" + res.Iterations +
                ", состав ёмкости задан=" + withWaterComposition + ", уровень задан=" + F(level) +
                (errs.Count > 0 ? " | Errors(" + errs.Count + "): " + string.Join(" ;; ", errs.Take(5)) : " | Errors: нет");

            // АССЕРТ 1: давление пассивной ёмкости между двумя границами (нулевые отметки).
            Assert.True(pRec - 0.05 <= pTank && pTank <= pSrc + 0.05, rep);

            // АССЕРТ 2: непрерывность в установившемся режиме — |Qвх − Qвых| < 1 % от среднего.
            double aIn = Math.Abs(qIn), aOut = Math.Abs(qOut);
            double avg = (aIn + aOut) / 2.0;
            Assert.True(avg > 0.0 && Math.Abs(aIn - aOut) < 0.01 * avg, rep);
        }

        [Fact]
        public void VesselBetween_ZeroComposition_PressureStaysBetweenBoundaries()
        {
            // A) как у технолога: состав НЕ задан (нулевой), уровень 0.
            RunScenario(withWaterComposition: false, level: 0.0);
        }

        [Fact]
        public void VesselBetween_WaterComposition_PressureStaysBetweenBoundaries()
        {
            // B) состав воды задан, уровень 50 %.
            RunScenario(withWaterComposition: true, level: 0.5);
        }
    }
}
