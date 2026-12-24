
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
            // v2.3-п1.2 (обоснование закона): меряем СТАЦИОНАР, а не произвольный тик 60.
            // Полная ёмкость сосуда (контракт 2.1, один узел) замедляет переходный процесс P/уровня:
            // замер ZDiag_merge показал сходимость баланса к ~тику 150 (|Qвх−Qвых|<1%), на тике 60
            // ещё 8.5% (налив). Закон 2.2 (баланс на стационаре) не изменён — изменено время замера.
            for (int t = 1; t <= 200; t++)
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
                ", Tёмк=" + F(sc.tank.Temperature) +
                ", Isolated=" + string.Join("/", tankNodes.Select(n => n.Isolated)) +
                ", Converged=" + res.Converged + ", iters=" + res.Iterations +
                ", состав ёмкости задан=" + withWaterComposition + ", уровень задан=" + F(level) +
                (errs.Count > 0 ? " | Errors(" + errs.Count + "): " + string.Join(" ;; ", errs.Take(5)) : " | Errors: нет");

            // АССЕРТ 1: давление пассивной ёмкости между двумя границами (нулевые отметки).
            Assert.True(pRec - 0.05 <= pTank && pTank <= pSrc + 0.05, rep);

            // АССЕРТ 2: непрерывность в установившемся режиме — |Qвх − Qвых| < 1 % от среднего.
            double aIn = Math.Abs(qIn), aOut = Math.Abs(qOut);
            double avg = (aIn + aOut) / 2.0;

            System.IO.File.WriteAllText(
                System.IO.Path.Combine(System.AppContext.BaseDirectory,
                    "VesselBetween_" + (withWaterComposition ? "water" : "zero") + ".txt"),
                rep + System.Environment.NewLine +
                "aIn=" + aIn.ToString("R") + " aOut=" + aOut.ToString("R") +
                " avg=" + avg.ToString("R") +
                " assert1=" + (pRec - 0.05 <= pTank && pTank <= pSrc + 0.05) +
                " assert2=" + (avg > 0.0 && Math.Abs(aIn - aOut) < 0.01 * avg));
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

        /// <summary>
        /// C) Ёмкость с ГАЗОВОЙ связью: третий штуцер сверху (HeightFrac = 0.95) подключён
        /// трубой d = 0.1, L = 5 к КРТ «Газовая подушка» (1.0 бар, азот 100 %).
        /// Проверка: подушка с азотной подпиткой не схлопывается до давления пара,
        /// а давление нижнего штуцера остаётся между границами.
        /// </summary>
        [Fact]
        public void VesselBetween_GasPadNitrogen_PadDoesNotCollapse()
        {
            var sc = BuildScene(withWaterComposition: true, level: 0.5);
            int iN2 = IdxOf("Азот");

            // Третий штуцер сверху ёмкости — газовое пространство подушки.
            var gasNoz = new Nozzle("gas", NozzleRole.Generic, 0, 0, 0)
            {
                PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 90, HeightFrac = 0.95
            };
            sc.tank.Nozzles.Add(gasNoz);

            var ktGas = new SceneObject
            {
                Kind = ObjectKind.TerminalPoint, Name = "Газовая подушка",
                Pressure = 1.0, Temperature = 25.0
            };
            ktGas.Composition[iN2] = 1.0;
            ktGas.EnsureDefaultNozzles();

            var cGas = new SceneConnection
            {
                FromId = ktGas.Id, ToId = sc.tank.Id,
                FromNozzleId = ktGas.Nozzles.First().Id, ToNozzleId = gasNoz.Id,
                Diameter = 0.1, Length = 5.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>()
            };
            sc.objs.Add(ktGas);
            sc.conns.Add(cGas);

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

            // v2.3-п1.2 (п. J): слитой узел — производное давление штуцера = P_pad + столб по погружению
            // (узлов-штуцеров больше нет; идентичность штуцера на рёбрах NozzleIdA/B).
            var padC = tankNodes.FirstOrDefault(n => n.IsVesselPad && !double.IsNaN(n.Pressure));
            double pPadC = padC != null ? padC.Pressure : double.NaN;
            Func<int, double> pressOfNozzle = nid =>
            {
                var nz = sc.tank.Nozzles.FirstOrDefault(n => n.Id == nid);
                if (nz == null || padC == null) return double.NaN;
                double z = nz.GetWorldPosition(sc.tank).Item3;
                return pPadC + HydraulicEngine.HydrostaticColumn(sc.tank, z);
            };
            double pIn = pressOfNozzle(sc.cIn.ToNozzleId);
            double pOut = pressOfNozzle(sc.cOut.FromNozzleId);
            double pGasNozzle = pressOfNozzle(gasNoz.Id);
            double pTank = pPadC;
            string tankPsByNozzle = string.Join(" ; ", tankNodes.Select(n => "NozzleId=" + n.NozzleId + " key=" + n.Key +
                " P=" + F(n.Pressure) + " IsBoundary=" + n.IsBoundary + " Isolated=" + n.Isolated));

            var eIn = res.Edges.FirstOrDefault(e => e.ConnId == sc.cIn.Id);
            var eOut = res.Edges.FirstOrDefault(e => e.ConnId == sc.cOut.Id);
            var eGas = res.Edges.FirstOrDefault(e => e.ConnId == cGas.Id);
            double qIn = eIn != null ? eIn.Q * 3600.0 : double.NaN;
            double qOut = eOut != null ? eOut.Q * 3600.0 : double.NaN;
            double qGas = eGas != null ? eGas.Q * 3600.0 : double.NaN;

            string rep =
                "Ёмкость с газовой связью (азотная подушка): Pёмк.сред=" + F(pTank) +
                " бар, штуцера: " + tankPsByNozzle +
                " | P(in)=" + F(pIn) + ", P(out)=" + F(pOut) + ", P(gas)=" + F(pGasNozzle) +
                ", GasPressure=" + F(sc.tank.GasPressure) + ", LiquidLevel=" + F(sc.tank.LiquidLevel) +
                ", Tёмк=" + F(sc.tank.Temperature) +
                ", Qвх=" + F(qIn) + " м3/ч, Qвых=" + F(qOut) + " м3/ч, Qгаз=" + F(qGas) + " м3/ч" +
                ", Pисточника=" + F(sc.ktSrc.Pressure) + ", Pприёмника=" + F(sc.ktRecv.Pressure) +
                ", Pгаз.КРТ=" + F(ktGas.Pressure) +
                ", Converged=" + res.Converged + ", iters=" + res.Iterations +
                (errs.Count > 0 ? " | Errors(" + errs.Count + "): " + string.Join(" ;; ", errs.Take(5)) : " | Errors: нет");

            // АССЕРТ 1: подушка с азотной подпиткой не схлопывается до давления пара.
            Assert.True(sc.tank.GasPressure >= 0.5, rep);

            // АССЕРТ 2: давление нижнего штуцера (HeightFrac = 0.5) между 0.95 и 3.05 бар.
            Assert.True(pIn >= 0.95 && pIn <= 3.05 && pOut >= 0.95 && pOut <= 3.05, rep);
        }

        /// <summary>
        /// D) Сцена B (вода 100 %, уровень 0.5) на длинном прогоне: 600 тиков.
        /// Проверка гипотезы релаксации газовой подушки: если наблюдаемое ~0.317 бар —
        /// переходный процесс с постоянной времени padTau30, то на 600-м тике давление
        /// обязано дойти до Psat(25 °C) ≈ 0.0317 бар. Порог ассерта 0.05 бар взят
        /// на остаточную релаксацию.
        /// </summary>
        [Fact]
        public void VesselBetween_WaterComposition_GasPadTrajectoryToPsat_LongRun()
        {
            var sc = BuildScene(withWaterComposition: true, level: 0.5);
            var state = new SimulationState();
            HydraulicResult res = null;
            var errs = new List<string>();
            int[] marks = new[] { 60, 150, 300, 600 };
            var traj = new List<string>();
            double p600 = double.NaN;
            var isoLog141 = new System.Collections.Generic.List<string>();
            int isoTick141 = 0;
            TemperaturePropagator.IsoDiagHook = s => { if (isoTick141 <= 3 || isoTick141 == 600) isoLog141.Add($"t={isoTick141} {s}"); };
            for (int t = 1; t <= 600; t++)
            {
                isoTick141 = t;
                res = HydraulicEngine.SimulateTick(sc.objs, sc.conns, SettingsSim(), state, 1.0);
                if (res.Errors != null && res.Errors.Count > 0)
                    foreach (var e in res.Errors.Take(3)) errs.Add("t" + t + ": " + e);
                if (marks.Contains(t))
                {
                    traj.Add("t" + t + ": GasPressure=" + F(sc.tank.GasPressure) +
                             ", LiquidLevel=" + F(sc.tank.LiquidLevel));
                    if (t == 600) p600 = sc.tank.GasPressure;
                }
            }

            TemperaturePropagator.IsoDiagHook = null;
            System.IO.File.WriteAllLines("IsoDiag_vessel.txt", isoLog141);

            string rep =
                "Траектория подушки (сцена B, вода 100 %, уровень 0.5, 600 тиков): " + string.Join(" | ", traj) +
                " ; Tёмк=" + F(sc.tank.Temperature) +
                ", Pисточника=" + F(sc.ktSrc.Pressure) + ", Pприёмника=" + F(sc.ktRecv.Pressure) +
                (errs.Count > 0 ? " | Errors(" + errs.Count + "): " + string.Join(" ;; ", errs.Take(5)) : " | Errors: нет") +
                " | ISO(" + isoLog141.Count + "): " + string.Join(" ;; ", isoLog141.Take(12));

            // v2.3-п2 (обоснование закона, ТЗ §4.5): сцена переведена на ЗАКОН единого хозяина давления.
            // Прежний ассерт p600≤0.05 пиннил СТАРУЮ архитектуру двух хозяев: давление подушки независимо
            // интегрировалось изохорным split (релаксация к Psat≈0.032) при живом притоке/оттоке — это
            // дефект ТЗ §1.2/§2.4. Контракт 2.4: один хозяин давления — СЕТЬ; подушка пассивного сосуда
            // между границами 3/1 бар обязана лежать между ними (2.1) и сохранять баланс (2.2), а не
            // схлопываться до Psat. Порог НЕ ослаблен: проверяется тот же закон пассивного сосуда, что в
            // A/B, на длинном прогоне (600 тиков). Замер ZDiag: P_узла→1.849, баланс<1% к ~тику 150.
            var padD = res.Nodes.FirstOrDefault(n => n.ObjId == sc.tank.Id && n.IsVesselPad && !double.IsNaN(n.Pressure));
            double pPadD = padD != null ? padD.Pressure : double.NaN;
            var eInD = res.Edges.FirstOrDefault(e => e.ConnId == sc.cIn.Id);
            var eOutD = res.Edges.FirstOrDefault(e => e.ConnId == sc.cOut.Id);
            double aInD = eInD != null ? Math.Abs(eInD.Q * 3600.0) : 0.0;
            double aOutD = eOutD != null ? Math.Abs(eOutD.Q * 3600.0) : 0.0;
            double avgD = (aInD + aOutD) / 2.0;
            string repD = rep + " | p600(GasP)=" + F(p600) + ", P_узла=" + F(pPadD) + ", Qвх=" + F(aInD) + ", Qвых=" + F(aOutD);
            Assert.True(sc.ktRecv.Pressure - 0.05 <= pPadD && pPadD <= sc.ktSrc.Pressure + 0.05, repD); // закон 2.1: между границами
            Assert.True(Math.Abs(sc.tank.GasPressure - pPadD) <= 0.05, repD);                            // закон 2.4: единство подушки и узла
            Assert.True(avgD > 0.0 && Math.Abs(aInD - aOutD) < 0.01 * avgD, repD);                       // закон 2.2: баланс на стационаре
        }
    }
}

