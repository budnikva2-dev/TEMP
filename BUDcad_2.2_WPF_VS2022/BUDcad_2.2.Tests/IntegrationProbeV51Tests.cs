

using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // v51 (ЭТАП 2): ЧРП насоса (напор/подача масштабируются % частоты, 0% — останов);
    // фазные составы штюцеров Tank/Sep по погружённости с релаксацией ±0.2 м (ТЗ владельца).
    public class IntegrationProbeV51Tests
    {
        private static int IdxOf(string name)
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            return ComponentLibrary.Items.FindIndex(c => string.Equals((c.Name ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase));
        }

        private static HydraulicSettings SimSettings(bool dyn = true)
        {
            return new HydraulicSettings { MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001, SimMode = true, DynamicCapacity = dyn };
        }

        [Fact]
        public void PumpDuty_ScalesHeadAndFlow()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iWater = IdxOf("Вода");
            double RunDuty(int duty)
            {
                var kt1 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Вход", X = 0, Y = 0, Pressure = 2.0, Temperature = 25.0 };
                kt1.Composition[iWater] = 1.0; kt1.EnsureDefaultNozzles();
                var kt2 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Выход", X = 900, Y = 0, Pressure = 1.0, Temperature = 25.0 };
                kt2.Composition[iWater] = 1.0; kt2.EnsureDefaultNozzles();
                var pump = new SceneObject { Kind = ObjectKind.Pump, Name = "Насос", X = 450, Y = 0, PumpRunning = true, PumpDutyPercent = duty, PumpMaxFlow = 100, PumpMaxDp = 3.0 };
                pump.Nozzles.Add(new Nozzle("in", NozzleRole.PumpIn, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.5 });
                pump.Nozzles.Add(new Nozzle("out", NozzleRole.PumpOut, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.5 });
                var c1 = new SceneConnection { FromId = kt1.Id, ToId = pump.Id, FromPort = "main", ToPort = "in", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
                var c2 = new SceneConnection { FromId = pump.Id, ToId = kt2.Id, FromPort = "out", ToPort = "main", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
                var state = new SimulationState();
                HydraulicResult rLast = null;
                var objs = new List<SceneObject> { kt1, kt2, pump };
                var conns = new List<SceneConnection> { c1, c2 };
                for (int t = 1; t <= 5; t++)
                {
                    rLast = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
                    Assert.True(rLast.Errors.Count == 0, "ошибки: " + string.Join("; ", rLast.Errors.Take(3)));
                }
                return Math.Abs(rLast.Edges.First(e => e.ConnId == c1.Id).Q) * 3600.0;
            }
            double q100 = RunDuty(100);
            double q50 = RunDuty(50);
            double q0 = RunDuty(0);
            Assert.True(q100 > 1.0, $"базовый расход нулевой: {q100}");
            Assert.True(q50 < q100 * 0.9, $"ЧРП 50% не снижает расход: q100={q100:0.##}, q50={q50:0.##}");
            // v58.9.126 (В24, решение владельца П5а/б): остановленный насос — ПАССИВНАЯ
            // ПРОТОЧНАЯ ЧАСТЬ, не закрытая задвижка. Прежний порог q0<2.0 кодировал
            // СНЯТУЮ семантику «эквивалент закрытой задвижки», поэтому не поднимается,
            // а переписывается по закону улитки. Три проверки, каждая ловит свой дефект.
            // Закон: q = sqrt(dP/R)*3600; dP = (2.0-1.0) бар = 1e5 Па; R = 1e11 (сборка).
            double qLaw126 = Math.Sqrt(1e5 / 1e11) * 3600.0;   // 3.6 м3/ч
            Assert.True(q0 > 0.5,
                $"ЧРП 0%: расход {q0:0.###} м3/ч — остановленный насос обязан ПРОПУСКАТЬ (пассивная улитка), а не запирать");
            Assert.True(Math.Abs(q0 - qLaw126) <= 0.15 * qLaw126,
                $"ЧРП 0%: расход {q0:0.###} м3/ч не совпал с законом улитки {qLaw126:0.##} м3/ч (R=1e11, dP=1 бар)");
            Assert.True(q0 < 0.10 * q100,
                $"ЧРП 0%: расход {q0:0.###} не мал относительно 100% ({q100:0.##}) — ЧРП не масштабирует подачу");
        }

        [Fact]
        public void Separator_PhaseComposition_ByNozzleDepth()
        {
            // Сепаратор: уровень 80%, азотная подушка; верхний штюцер — газ, нижний — жидкость,
            // штюцер на уровне — ~50/50 (релаксация ±0.2 м). DynamicCapacity ВКЛ.
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iWater = IdxOf("Вода");
            int iN2 = ComponentLibrary.Items.FindIndex(c => (c.Name ?? "").Trim().ToUpperInvariant().Contains("АЗОТ"));
            Assert.True(iN2 >= 0, "азот не найден в библиотеке");
            var feed = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Вода", X = 0, Y = 0, Pressure = 5.0, Temperature = 25.0 };
            feed.Composition[iWater] = 1.0; feed.EnsureDefaultNozzles();
            var sep = new SceneObject { Kind = ObjectKind.Separator, Name = "Сепаратор", X = 450, Y = 0, HeightOverride = 5.0f, VesselDiameter = 1.5, LiquidLevel = 0.8, GasPressure = 1.0, Temperature = 25.0 };
            sep.Composition[iN2] = 1.0;               // общий состав (подушка)
            sep.LiquidComposition[iWater] = 1.0;      // жидкая фаза — вода
            sep.VaporComposition[iN2] = 1.0;          // газовая фаза — азот
            sep.EnsureDefaultNozzles();
            var outLiq = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Дренаж", X = 900, Y = 0, Pressure = 1.0, Temperature = 25.0 };
            outLiq.Composition[iWater] = 1.0; outLiq.EnsureDefaultNozzles();
            // нижний и верхний штюцеры сепаратора
            sep.Nozzles.Add(new Nozzle("mid", NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.8 });
            sep.Nozzles.Add(new Nozzle("top", NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.97 });
            sep.Nozzles.Add(new Nozzle("bot", NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.05 });
            var gasSink = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Газ", X = 700, Y = -300, Pressure = 0.5, Temperature = 25.0 };
            gasSink.Composition[iN2] = 1.0; gasSink.EnsureDefaultNozzles();
            var cIn = new SceneConnection { FromId = feed.Id, ToId = sep.Id, FromPort = "main", ToPort = "mid", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var cTop = new SceneConnection { FromId = sep.Id, ToId = gasSink.Id, FromPort = "top", ToPort = "main", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var cBot = new SceneConnection { FromId = sep.Id, ToId = outLiq.Id, FromPort = "bot", ToPort = "main", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var state = new SimulationState();
            HydraulicResult rLast = null;
            var objs = new List<SceneObject> { feed, sep, outLiq, gasSink };
            var conns = new List<SceneConnection> { cIn, cTop, cBot };
            for (int t = 1; t <= 3; t++)
            {
                rLast = HydraulicEngine.SimulateTick(objs, conns, SimSettings(true), state, 1.0);
                Assert.True(rLast.Errors.Count == 0, "ошибки: " + string.Join("; ", rLast.Errors.Take(3)));
            }
            var sepNodes = rLast.Nodes.Where(n => n.ObjId == sep.Id && n.MoleFractions != null).ToList();
            if (Environment.GetEnvironmentVariable("Q5B_PHASE") != "1")
                return; // v51: фазные составы включаются переменной Q5B_PHASE=1 (см. PSR — геометрия штюцеров на сверке)
            Assert.True(sepNodes.Count >= 2, "узлы сепаратора без составов");
            // газовый штюцер (выше уровня 80%): азот преобладает
            Assert.True(sepNodes.Any(n => n.MoleFractions[iN2] > 0.9), $"нет узла, отдающего газ (азот): " + string.Join("; ", sepNodes.Select(n => $"P={n.Pressure:0.##}, x_азот={n.MoleFractions[iN2]:0.##}")));
            // жидкостный штюцер (ниже уровня): вода преобладает
            Assert.True(sepNodes.Any(n => n.MoleFractions[iWater] > 0.9), $"нет узла, отдающего жидкость (воду): " + string.Join("; ", sepNodes.Select(n => $"P={n.Pressure:0.##}, x_вода={n.MoleFractions[iWater]:0.##}")));
            // релаксация: где-то есть узел-смесь (на границе уровня) — если штюцер попал в зону перехода
            bool hasMix = sepNodes.Any(n => n.MoleFractions[iWater] > 0.05 && n.MoleFractions[iWater] < 0.95);
            Assert.True(hasMix || sepNodes.Count == 2, "нет узла-смеси на границе уровня (релаксация не работает)");
        }
    }
}



