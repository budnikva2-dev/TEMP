

using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // СЕМАНТИКА СТАТУСОВ (пере-эталонирование по добру владельца 03:3x 18.11 — спринт w12):
    // К1-семантика (решения коллегии 17:59 16.11): «дин. равновесие» = NB=true && SE=false —
    // сеть сошлась честно, дисбаланс поглощён аккумулятором масс (валидный рабочий режим).
    // NB=false → всегда «НЕ СОШЛОСЬ». Converged = NodeBalanceOk (без SE).
    // ДО (реализация В2, v84): «дин. равновесие» = NB=false && SE=true (обратная комбинация),
    // Converged = NB && SE; наполняющаяся ёмкость репортила «НЕ СОШЛОСЬ» +
    // note «state equilibrium not reached». Эталоны В2 переписаны ниже с пометками ДО/ПОСЛЕ.
    public class ConvergenceSemanticsTests
    {
        private static HydraulicSettings SettingsStatic() => new HydraulicSettings
        { MaxIterations = 500, Tolerance = 1e-10, RelaxationFactor = 1.0, MinPressureBar = 0.001, DynamicCapacity = false };

        private static HydraulicSettings SettingsSim() => new HydraulicSettings
        { MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001,
          SimMode = true, DynamicCapacity = true, PipeInventory = true, TimeStepSeconds = 1.0 };

        private static (List<SceneObject> objs, List<SceneConnection> conns) BuildPumpScene()
        {
            var kt1 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Вход", Pressure = 1.0, Temperature = 20.0 };
            var pump = new SceneObject { Kind = ObjectKind.Pump, Name = "Н1", PumpMaxFlow = 100.0, PumpMaxDp = 5.0,
                PumpRunning = true, PumpMinHeadPct = 1.0, PumpCavPressureBar = 0.0 };
            var kt2 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Выход", Pressure = 1.0, Temperature = 20.0 };
            kt1.EnsureDefaultNozzles(); pump.EnsureDefaultNozzles(); kt2.EnsureDefaultNozzles();
            var inNoz = pump.Nozzles.First(n => n.Role == NozzleRole.PumpIn);
            var outNoz = pump.Nozzles.First(n => n.Role == NozzleRole.PumpOut);
            var c1 = new SceneConnection { FromId = kt1.Id, ToId = pump.Id, FromNozzleId = kt1.Nozzles.First().Id, ToNozzleId = inNoz.Id,
                Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var c2 = new SceneConnection { FromId = pump.Id, ToId = kt2.Id, FromNozzleId = outNoz.Id, ToNozzleId = kt2.Nozzles.First().Id,
                Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            return (new List<SceneObject> { kt1, pump, kt2 }, new List<SceneConnection> { c1, c2 });
        }

        private static int IdxOf(string name)
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            return ComponentLibrary.Items.FindIndex(c => string.Equals((c.Name ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase));
        }
        private static SceneObject Kt(string name, double p, double t = 20.0)
        {
            var o = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = name, Pressure = p, Temperature = t };
            o.EnsureDefaultNozzles();
            return o;
        }
        private static Nozzle Nz(string name, double hFrac) => new Nozzle(name, NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = hFrac };

        [Fact]
        public void W12_K1_StatusLabel_Combinations()
        {
            // ПОСЛЕ К1 (добро владельца 03:3x 18.11): «дин. равновесие» = NB=true && SE=false.
            // ДО (В2): равновесие ассоциировалось с NB=false && SE=true — противоречие К1 устранено.
            Assert.Equal("—", HydraulicEngine.ConvergenceStatusLabel(null));
            Assert.Equal("сошлось", HydraulicEngine.ConvergenceStatusLabel(new HydraulicResult { Converged = true, NodeBalanceOk = true, StateEquilibrium = true }));
            Assert.Equal("дин. равновесие (за счёт ёмкости)",
                HydraulicEngine.ConvergenceStatusLabel(new HydraulicResult { Converged = true, NodeBalanceOk = true, StateEquilibrium = false }));
            Assert.Equal("НЕ сошлось", HydraulicEngine.ConvergenceStatusLabel(new HydraulicResult { Converged = false, NodeBalanceOk = false, StateEquilibrium = false }));
            // ДО (В2) эта комбинация печаталась «дин. равновесие» — ПО К1 всегда «НЕ сошлось»
            Assert.Equal("НЕ сошлось", HydraulicEngine.ConvergenceStatusLabel(new HydraulicResult { Converged = false, NodeBalanceOk = false, StateEquilibrium = true }));
        }

        [Fact]
        public void V2_Static_NodeBalanceOk_EquatesConverged()
        {
            var (objs, conns) = BuildPumpScene();
            var res = HydraulicEngine.Calculate(objs, conns, SettingsStatic());
            Assert.True(res.Errors.Count == 0, "ошибки валидации: " + string.Join("; ", res.Errors.Take(3)));
            Assert.True(res.Converged, "не сошлось: " + string.Join("; ", res.Warnings.Take(3)));
            Assert.True(res.NodeBalanceOk, "NodeBalanceOk должен равняться статической сходимости");
            Assert.True(res.StateEquilibrium, "в статике StateEquilibrium=true (критерий не применим)");
            Assert.Null(res.ConvergenceNote);
            Assert.True(res.MaxImbalanceRel < 1e-9, $"относительный дисбаланс на сошедшейся сцене: {res.MaxImbalanceRel:0.##E+00}");
        }

        [Fact]
        public void V2_Dynamic_FillingTank_NotConverged()
        {
            // КТ(2 бар) → Tank (наполнение) → КТ через закрытый кран: масса Tank растёт,
            // StateEquilibrium=false → Converged=false (ДО В2 здесь репортилось «сошлось»
            // при поглощении дисбаланса аккумулятором — решение коллегии отменяет это).
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iM = IdxOf("Метанол");
            var a = Kt("Вход-ТК", 2.0);
            a.Composition[iM] = 1.0; // R31 (В.5): в эталонах состав источника всегда явный
            var tank = new SceneObject { Kind = ObjectKind.Tank, Name = "Е1", X = 300, Y = 0, HeightOverride = 4.0f, VesselDiameter = 1.5, LiquidLevel = 0.3, Temperature = 20.0 };
            // v2.3-п2 (обоснование сцены, §4.1): у ёмкости был неявный GasPressure=1.0 бар.
            // Для метанола при 20 °C Psat≈0.13 бар, поэтому 1.0 бар — ИНЕРТНАЯ подушка;
            // закон §4.3 не даёт источнику 2.0 бар наполнять жидкость (сцена перестала быть
            // «наполнением» и уходила в равновесие). Задаём давление ниже насыщения —
            // паровая подушка без инерта, сцена снова проверяет наполнение/SE=false.
            tank.GasPressure = 0.05;
            tank.LiquidComposition[iM] = 1.0;
            tank.Nozzles.Add(Nz("in", 0.9));
            var c1 = new SceneConnection { Name = "КТ→Емк", FromId = a.Id, ToId = tank.Id, FromPort = "main", ToPort = "in", Diameter = 0.1, Length = 5.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var objs = new List<SceneObject> { a, tank };
            var conns = new List<SceneConnection> { c1 };
            var state = new SimulationState();
            HydraulicEngine.SimulateTick(objs, conns, SettingsSim(), state, 1.0); // тик 1: инициализация масс — вне критерия
            var r2 = HydraulicEngine.SimulateTick(objs, conns, SettingsSim(), state, 1.0);
            Assert.True(r2.Errors.Count == 0, "ошибки тика 2: " + string.Join("; ", r2.Errors.Take(3)));
            Assert.False(r2.StateEquilibrium, $"ёмкость наполняется — равновесия нет (maxRel={r2.StateEquilibriumMax:0.####})");
            // ПОСЛЕ К1 (добро владельца 03:3x 18.11): наполнение = «дин. равновесие» (NB=true,
            // SE=false) — валидный режим, Converged=true (без SE). ДО (В2): Converged=false,
            // note «state equilibrium not reached» — протокол К1(в) и решение владельца отменяют.
            Assert.True(r2.NodeBalanceOk, "сеть сошлась при наполнении");
            Assert.True(r2.Converged, "по К1 наполнение — дин. равновесие (NB=true), Converged=true");
            Assert.Contains("dynamic equilibrium reached", r2.ConvergenceNote ?? "");
            Assert.Equal("дин. равновесие (за счёт ёмкости)", HydraulicEngine.ConvergenceStatusLabel(r2));
        }

        [Fact]
        public void V2_Dynamic_ClosedInlet_TrueConvergence()
        {
            // Вход закрыт (кран 0 %): Q=0, массы не меняются за тик → StateEquilibrium=true;
            // вместе с NodeBalanceOk=true это ИСТИННАЯ сходимость — Converged=true.
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iM = IdxOf("Метанол");
            var a = Kt("Вход-ТК", 2.0);
            a.Composition[iM] = 1.0; // R31 (В.5): в эталонах состав источника всегда явный
            var tank = new SceneObject { Kind = ObjectKind.Tank, Name = "Е1", X = 300, Y = 0, HeightOverride = 4.0f, VesselDiameter = 1.5, LiquidLevel = 0.3, Temperature = 20.0 };
            tank.LiquidComposition[iM] = 1.0;
            tank.Nozzles.Add(Nz("in", 0.9));
            var c1 = new SceneConnection { Name = "КТ→Емк", FromId = a.Id, ToId = tank.Id, FromPort = "main", ToPort = "in", Diameter = 0.1, Length = 5.0, FrictionFactor = 0.02,
                Branches = new List<ArmatureBranch> { new ArmatureBranch { Id = 1, FromNode = 0, ToNode = 1,
                    Fittings = new List<ArmatureFitting> { new ArmatureFitting { Name = "К1", Open = 0.0, ActualOpen = 0.0, Zeta = 5.0 } } } } };
            var objs = new List<SceneObject> { a, tank };
            var conns = new List<SceneConnection> { c1 };
            var state = new SimulationState();
            var r1 = HydraulicEngine.SimulateTick(objs, conns, SettingsSim(), state, 1.0);
            Assert.True(r1.Errors.Count == 0, "ошибки тика 1: " + string.Join("; ", r1.Errors.Take(3)));
            Assert.True(r1.StateEquilibrium, $"массы заморожены — равновесие (maxRel={r1.StateEquilibriumMax:0.####})");
            Assert.True(r1.Converged, "истинная сходимость: оба флага (note=" + r1.ConvergenceNote + ")");
            Assert.Null(r1.ConvergenceNote);
        }

        [Fact]
        public void V2_DynamicEps_DefaultAndConfigurable()
        {
            // Порог динамического равновесия: дефолт 1e-3 (цель на добро владельца), поле читается движком.
            Assert.Equal(1e-3, new HydraulicSettings().StateEquilibriumEps);
            var s = SettingsSim(); s.StateEquilibriumEps = 0.5;
            Assert.Equal(0.5, s.StateEquilibriumEps);
        }
    }
}


