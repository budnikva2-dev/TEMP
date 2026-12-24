

using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // v49 (КП1.2): интеграция «датчика на трубе» с ПИД (единая точка чтения PV),
    // валидация «висячих» (замороженных) связей, отпускаемая как отдельный статический метод.
    public class IntegrationProbeV49Tests
    {
        private static int IdxOf(string name)
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            return ComponentLibrary.Items.FindIndex(c => string.Equals((c.Name ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase));
        }

        private static HydraulicSettings SimSettings()
        {
            return new HydraulicSettings { MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001, SimMode = true, DynamicCapacity = false };
        }

        [Fact]
        public void ValidateConnections_DanglingFrozen_OK_BrokenWithoutFrozen_ERR()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            var kt1 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Вода", X = 0, Y = 0, Pressure = 2.0 };
            kt1.Composition[IdxOf("Вода")] = 1.0; kt1.EnsureDefaultNozzles();
            var kt2 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Сток", X = 600, Y = 0, Pressure = 1.0 };
            kt2.Composition[IdxOf("Вода")] = 1.0; kt2.EnsureDefaultNozzles();
            var objs = new List<SceneObject> { kt1, kt2 };
            var c1 = new SceneConnection { Name = "OK-LIVE", FromId = kt1.Id, ToId = kt2.Id, FromPort = "main", ToPort = "main" };
            // «отвязанная» связь: конец Б ссылается на убранный объект, но заморожен — не ошибка
            var c2 = new SceneConnection { Name = "OK-FROZEN", FromId = kt2.Id, ToId = 999, FromPort = "main", ToPort = "in", FrozenToX = 123.5f, FrozenToY = 40.25f };
            // битая связь (объект удалён без заморозки) — ошибка
            var c3 = new SceneConnection { Name = "BROKEN-777", FromId = kt1.Id, ToId = 777, FromPort = "main", ToPort = "in" };
            var errs = HydraulicEngine.ValidateConnections(objs, new List<SceneConnection> { c1, c2, c3 });
            Assert.True(errs.Count == 1, "ожидалась одна ошибка (ссылка без заморозки), получено: " + string.Join("; ", errs));
            Assert.Contains("BROKEN-777", errs[0]);
        }

        [Fact]
        public void ReadSensorPv_PipeSensor_MatchesOnPipeReading()
        {
            // Единая точка чтения PV: датчик-на-трубе — интерполяция по связи, врезанный — узел.
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iWater = IdxOf("Вода");
            var kt1 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Вода", X = 0, Y = 0, Pressure = 2.0, Temperature = 25.0 };
            kt1.Composition[iWater] = 1.0; kt1.EnsureDefaultNozzles();
            var kt2 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Сток", X = 600, Y = 0, Pressure = 1.0, Temperature = 25.0 };
            kt2.Composition[iWater] = 1.0; kt2.EnsureDefaultNozzles();
            var c1 = new SceneConnection { FromId = kt1.Id, ToId = kt2.Id, FromPort = "main", ToPort = "main", Diameter = 0.1, Length = 100.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var sensor = new SceneObject { Kind = ObjectKind.Sensor, Name = "Д1", X = 300, Y = -40, SensorType = SensorType.Pressure, SensorOnPipe = true, SensorPipeConnId = c1.Id, SensorPipeT = 0.5 };
            var objs = new List<SceneObject> { kt1, kt2, sensor };
            var conns = new List<SceneConnection> { c1 };
            var state = new SimulationState();
            HydraulicResult rLast = null;
            for (int t = 1; t <= 5; t++)
            {
                rLast = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
                Assert.True(rLast.Errors.Count == 0, "ошибки: " + string.Join("; ", rLast.Errors.Take(3)));
            }
            double pvP = ControllerEngine.ReadSensorPv(ControllerMode.Pressure, sensor, rLast);
            var direct = HydraulicEngine.SensorOnPipeReading(rLast, sensor);
            Assert.True(direct.ok);
            Assert.True(Math.Abs(pvP - direct.p) < 1e-9, $"PV по трубе ≠ прямому чтению: {pvP} vs {direct.p}");
            double pvQ = ControllerEngine.ReadSensorPv(ControllerMode.Flow, sensor, rLast);
            Assert.True(Math.Abs(pvQ - direct.q * 3600.0) < 1e-9, "PV расхода по трубе ≠ модулю Q связи");
        }

        [Fact]
        public void ReadSensorPv_InlineSensor_StillNodeBased()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iWater = IdxOf("Вода");
            var kt1 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Вода", X = 0, Y = 0, Pressure = 2.0, Temperature = 25.0 };
            kt1.Composition[iWater] = 1.0; kt1.EnsureDefaultNozzles();
            var kt2 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Сток", X = 600, Y = 0, Pressure = 1.0, Temperature = 25.0 };
            kt2.Composition[iWater] = 1.0; kt2.EnsureDefaultNozzles();
            var inline = new SceneObject { Kind = ObjectKind.Sensor, Name = "Д2", X = 300, Y = 0, SensorType = SensorType.Pressure };
            inline.Nozzles.Add(new Nozzle("in", NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.5 });
            inline.Nozzles.Add(new Nozzle("out", NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.5 });
            var cTo = new SceneConnection { FromId = kt1.Id, ToId = inline.Id, FromPort = "main", ToPort = "in", Diameter = 0.1, Length = 50.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var cFrom = new SceneConnection { FromId = inline.Id, ToId = kt2.Id, FromPort = "out", ToPort = "main", Diameter = 0.1, Length = 50.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var objs = new List<SceneObject> { kt1, kt2, inline };
            var conns = new List<SceneConnection> { cTo, cFrom };
            var state = new SimulationState();
            HydraulicResult rLast = null;
            for (int t = 1; t <= 5; t++)
            {
                rLast = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
                Assert.True(rLast.Errors.Count == 0, "ошибки: " + string.Join("; ", rLast.Errors.Take(3)));
            }
            var node = rLast.Nodes.FirstOrDefault(n => n.ObjId == inline.Id && n.NozzleId > 0);
            Assert.NotNull(node);
            double pv = ControllerEngine.ReadSensorPv(ControllerMode.Pressure, inline, rLast);
            Assert.True(Math.Abs(pv - node.Pressure) < 1e-9, "PV врезанного датчика ≠ давлению узла");
        }
    }
}



