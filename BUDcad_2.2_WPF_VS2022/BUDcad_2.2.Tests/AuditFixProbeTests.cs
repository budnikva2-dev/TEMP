

// (1) anti-windup ПИД: насыщение сверху + ошибка «в насыщение» — интеграл НЕ растёт;
// (2) anti-windup ПИД: ошибка «внутрь» при насыщении — интегратор РАБОТАЕТ (раскручивание);
// (3) ёмкость с закрытой арматурой: уровень/молярное состояние не ползут;
// (4) составы по умолчанию — полная длина MaxComponents.
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class AuditFixProbeTests
    {
        [Fact]
        public void PidAntiWindup_SaturatedHigh_DoesNotWindUp()
        {
            var ctrl = new SceneObject { Kind = ObjectKind.Controller, Name = "К1" };
            var sensor = new SceneObject { Kind = ObjectKind.Sensor, Name = "Т1", SensorType = SensorType.Temperature };
            sensor.Nozzles.Add(new Nozzle { Name = "n1", Id = 1 });
            ctrl.PidSensorObjId = sensor.Id;
            ctrl.PidMode = ControllerMode.Temperature;
            ctrl.PidSetpoint = 100.0;   // SP >> PV: ошибка > 0
            ctrl.PidKp = 1.0; ctrl.PidTi = 1.0; ctrl.PidTd = 0.0;
            ctrl.PidOutput = 1.0;        // уже насыщен сверху
            ctrl.PidIntegral = 0.0;
            var res = new HydraulicResult();
            res.Nodes.Add(new HydraulicNode { ObjId = sensor.Id, NozzleId = 1, Temperature = 10.0, Pressure = 1.0 });
            var objs = new List<SceneObject> { ctrl, sensor };
            for (int i = 0; i < 5; i++)
                ControllerEngine.UpdateControllers(objs, new List<SceneConnection>(), res, 1.0);
            Assert.True(Math.Abs(ctrl.PidIntegral) < 1e-6,
                $"интегратор накопился при насыщении: {ctrl.PidIntegral:0.####} (windup)");
        }

        [Fact]
        public void PidAntiWindup_SaturatedHigh_IntegratesOnUnsat()
        {
            // Ошибка «внутрь» (PV > SP) при насыщенном ВВЕРХУ выходе (большой накопленный I):
            // интегратор ДОЛЖЕН продолжать работать (уменьшаться), выводя выход из насыщения.
            var ctrl = new SceneObject { Kind = ObjectKind.Controller, Name = "К2" };
            var sensor = new SceneObject { Kind = ObjectKind.Sensor, Name = "Т2", SensorType = SensorType.Temperature };
            sensor.Nozzles.Add(new Nozzle { Name = "n1", Id = 1 });
            ctrl.PidSensorObjId = sensor.Id;
            ctrl.PidMode = ControllerMode.Temperature;
            ctrl.PidSetpoint = 10.0;    // PV=10.5 > SP: ошибка < 0 (раскручивание)
            ctrl.PidKp = 1.0; ctrl.PidTi = 1.0; ctrl.PidTd = 0.0;
            ctrl.PidOutput = 1.0;
            ctrl.PidIntegral = 100.0;    // накопленный интеграл держит выход наверху
            var res = new HydraulicResult();
            res.Nodes.Add(new HydraulicNode { ObjId = sensor.Id, NozzleId = 1, Temperature = 10.5, Pressure = 1.0 });
            var objs = new List<SceneObject> { ctrl, sensor };
            ControllerEngine.UpdateControllers(objs, new List<SceneConnection>(), res, 1.0);
            Assert.True(ctrl.PidIntegral < 99.9 && ctrl.PidIntegral > 98.0,
                $"интегратор не уменьшился при раскручивании: {ctrl.PidIntegral:0.####}");
        }

        [Fact]
        public void CapacityClosedArmature_LevelStaysPut()
        {
            var sep = new SceneObject { Kind = ObjectKind.Separator, Name = "С1", LiquidLevel = 0.4, GasPressure = 1.0, Temperature = 20.0 };
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            sep.Composition[ComponentLibrary.Items.FindIndex(c => string.Equals((c.Name ?? "").Trim(), "Вода", StringComparison.OrdinalIgnoreCase))] = 1.0; // v58.3 (Д-Ф-2): состав обязателен при уровне >0
            // У Tank/Separator штюцеры создаются вручную (EnsureDefaultNozzles их не задаёт)
            sep.Nozzles.Add(new Nozzle { Name = "in", Id = 101, Role = NozzleRole.Generic });
            sep.Nozzles.Add(new Nozzle { Name = "out", Id = 102, Role = NozzleRole.Generic });
            var inNoz = sep.Nozzles[0];
            var outNoz = sep.Nozzles[1];
            var kt1 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Вход", Pressure = 1.0, Temperature = 20.0 };
            kt1.EnsureDefaultNozzles();
            var kt2 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Выход", Pressure = 1.0, Temperature = 20.0 };
            kt2.EnsureDefaultNozzles();
            var c1 = new SceneConnection { FromId = kt1.Id, ToId = sep.Id, FromNozzleId = kt1.Nozzles.First().Id, ToNozzleId = inNoz.Id, Diameter = 0.1, Length = 5.0, Branches = new List<ArmatureBranch>() };
            c1.Branches.Add(new ArmatureBranch { Fittings = new List<ArmatureFitting> { new ArmatureFitting { Name = "К1", Zeta = 0.2, Open = 0.0, ActualOpen = 0.0 } } });
            var c2 = new SceneConnection { FromId = sep.Id, ToId = kt2.Id, FromNozzleId = outNoz.Id, ToNozzleId = kt2.Nozzles.First().Id, Diameter = 0.1, Length = 5.0, Branches = new List<ArmatureBranch>() };
            c2.Branches.Add(new ArmatureBranch { Fittings = new List<ArmatureFitting> { new ArmatureFitting { Name = "К2", Zeta = 0.2, Open = 0.0, ActualOpen = 0.0 } } });
            var objs = new List<SceneObject> { sep, kt1, kt2 };
            var conns = new List<SceneConnection> { c1, c2 };
            var settings = new HydraulicSettings { MaxIterations = 500, Tolerance = 1e-10, RelaxationFactor = 1.0, MinPressureBar = 0.001, SimMode = true, DynamicCapacity = false }; // v55.16 (п.107): прежняя семантика — статичная гидравлика
            var state = new SimulationState();
            var res = HydraulicEngine.SimulateTick(objs, conns, settings, state, 1.0);
            for (int i = 0; i < 3; i++) res = HydraulicEngine.SimulateTick(objs, conns, settings, state, 1.0);
            double lvlAfter = sep.LiquidLevel;
            Assert.True(Math.Abs(lvlAfter - 0.4) < 1e-9, $"уровень ползёт при закрытой арматуре: {lvlAfter}");
            if (state.ObjectMoles.TryGetValue(sep.Id, out var N))
            {
                Assert.True(N.Sum() < 1e9, "аномальный рост молей ячейки");
            }
        }

        [Fact]
        public void DefaultComposition_FullLength()
        {
            var o = new SceneObject { Kind = ObjectKind.Tank, Name = "Емкость" };
            Assert.True(o.Composition.Count >= ComponentLibrary.MaxComponents,
                $"состав по умолчанию {o.Composition.Count} < MaxComponents {ComponentLibrary.MaxComponents}");
            Assert.True(o.LiquidComposition.Count >= ComponentLibrary.MaxComponents);
            Assert.True(o.VaporComposition.Count >= ComponentLibrary.MaxComponents);
        }
    }
}



