

using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // v55.1 (КП1.2 быстрые): Level-PID читает уровень ПОДКЛЮЧЁННОЙ ёмкости (ревью GPT-5.5 п.4,
    // реестр пп.36+53). Эталон Level_PID_Reads_TankLevel — сокращённая версия без ПИД: PV-чтение.
    public class IntegrationProbeV551Tests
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
        public void ReadSensorPv_Level_TankNeighbor()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iWater = IdxOf("Вода");
            var kt1 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Вода", X = 0, Y = 0, Pressure = 2.0, Temperature = 25.0 };
            kt1.Composition[iWater] = 1.0; kt1.EnsureDefaultNozzles();
            var tank = new SceneObject { Kind = ObjectKind.Tank, Name = "Емкость-Т", X = 400, Y = 0, VesselDiameter = 1.5, LiquidLevel = 0.7 };
            tank.Composition[iWater] = 1.0; // v58.3 (Д-Ф-2): Tank с уровнем обязан иметь состав — иначе расчёт заблокирован
            // Tank не получает штюцеров из EnsureDefaultNozzles — в реальной сцене их добавляет оператор
            tank.Nozzles.Add(new Nozzle("in", NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.5 });
            tank.Nozzles.Add(new Nozzle("out", NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.5 });
            var kt2 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Сток", X = 800, Y = 0, Pressure = 1.0, Temperature = 25.0 };
            kt2.Composition[iWater] = 1.0; kt2.EnsureDefaultNozzles();
            var inline = new SceneObject { Kind = ObjectKind.Sensor, Name = "ДУровень", X = 200, Y = 0, SensorType = SensorType.Pressure };
            inline.Nozzles.Add(new Nozzle("in", NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.5 });
            inline.Nozzles.Add(new Nozzle("out", NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.5 });
            var cTo = new SceneConnection { FromId = kt1.Id, ToId = inline.Id, FromPort = "main", ToPort = "in", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var cT = new SceneConnection { FromId = inline.Id, ToId = tank.Id, FromPort = "out", ToPort = "in", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var cF = new SceneConnection { FromId = tank.Id, ToId = kt2.Id, FromPort = "out", ToPort = "main", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var objs = new List<SceneObject> { kt1, tank, kt2, inline };
            var conns = new List<SceneConnection> { cTo, cT, cF };
            var state = new SimulationState();
            HydraulicResult rLast = null;
            for (int t = 1; t <= 5; t++)
            {
                rLast = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
                Assert.True(rLast.Errors.Count == 0, "ошибки: " + string.Join("; ", rLast.Errors.Take(3)));
            }
            double pv = ControllerEngine.ReadSensorPv(ControllerMode.Level, inline, rLast, objs);
            Assert.True(Math.Abs(pv - tank.LiquidLevel) < 1e-6, $"PV уровня = {pv}, ожидается уровень ёмкости {tank.LiquidLevel}");
            double pvOld = ControllerEngine.ReadSensorPv(ControllerMode.Level, inline, rLast);
            Assert.True(Math.Abs(pvOld - inline.LiquidLevel) < 1e-12, $"без objects PV должно совпадать с полем датчика, получено {pvOld}");
        }
    }
}



