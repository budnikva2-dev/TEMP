

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // v48 (КП1.2, отдельный спринт): «датчик на трубопроводе» (без врезки), отвязка
    // объектов от трубопроводов (замороженные концы связей), пунктир выделения под
    // объектами. Сеть проверяется эталонами на ядре; пунктир — только сборка (UI).
    public class IntegrationProbeV48Tests
    {
        private static readonly JsonSerializerOptions J48 = new JsonSerializerOptions { NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals };

        private static int IdxOf(string name)
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            return ComponentLibrary.Items.FindIndex(c => string.Equals((c.Name ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase));
        }

        private static HydraulicSettings SimSettings()
        {
            return new HydraulicSettings { MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001, SimMode = true, DynamicCapacity = false };
        }

        /// <summary>Сцена: КТ1(2 бар) → КТ2(1 бар), труба 100 м, d=0.1, λ=0.02.</summary>
        private static (List<SceneObject> objs, List<SceneConnection> conns, SceneObject kt1, SceneObject kt2, SceneConnection c1) BuildLineScene()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iWater = IdxOf("Вода");
            var kt1 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Вода", X = 0, Y = 0, Pressure = 2.0, Temperature = 25.0 };
            kt1.Composition[iWater] = 1.0; kt1.EnsureDefaultNozzles();
            var kt2 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Сток", X = 600, Y = 0, Pressure = 1.0, Temperature = 25.0 };
            kt2.Composition[iWater] = 1.0; kt2.EnsureDefaultNozzles();
            var c1 = new SceneConnection { FromId = kt1.Id, ToId = kt2.Id, FromPort = "main", ToPort = "main", Diameter = 0.1, Length = 100.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            return (new List<SceneObject> { kt1, kt2 }, new List<SceneConnection> { c1 }, kt1, kt2, c1);
        }

        [Fact]
        public void SensorOnPipe_ReadingInterpolatesPressure()
        {
            var (objs, conns, kt1, kt2, c1) = BuildLineScene();
            var sensor = new SceneObject { Kind = ObjectKind.Sensor, Name = "Д1", X = 300, Y = -40, SensorType = SensorType.Pressure, SensorOnPipe = true, SensorPipeConnId = c1.Id, SensorPipeT = 0.5 };
            objs.Add(sensor);
            var state = new SimulationState();
            HydraulicResult rLast = null;
            for (int t = 1; t <= 5; t++)
            {
                rLast = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
                Assert.True(rLast.Errors.Count == 0, "ошибки: " + string.Join("; ", rLast.Errors.Take(3)));
            }
            var pr = HydraulicEngine.SensorOnPipeReading(rLast, sensor);
            Assert.True(pr.ok, "датчик на трубе не читается");
            var e = rLast.Edges.First(x => x.ConnId == c1.Id);
            var pa = rLast.Nodes.First(n => n.Key == e.NodeAKey).Pressure;
            var pb = rLast.Nodes.First(n => n.Key == e.NodeBKey).Pressure;
            Assert.True(Math.Abs(pr.p - (pa + pb) / 2.0) < 0.01, $"интерполяция P: {pr.p:0.####} vs {(pa + pb) / 2.0:0.####}");
            Assert.True(Math.Abs(pr.q - Math.Abs(e.Q)) < 1e-9, "расход датчика на трубе ≠ расходу связи");
            // датчик должен быть в границе между концами (не вылетать за 2/1)
            Assert.True(pr.p <= 2.05 && pr.p >= 0.95, "P датчика вне диапазона связи");
        }

        [Fact]
        public void SensorOnPipe_NotInNetwork_AndInlineStillWorks()
        {
            // Датчик «на трубе» не создаёт узлов и не рвёт связь; «врезанный» — как раньше.
            var (objs, conns, kt1, kt2, c1) = BuildLineScene();
            var sensorOnPipe = new SceneObject { Kind = ObjectKind.Sensor, Name = "Д1", X = 300, Y = -40, SensorType = SensorType.Pressure, SensorOnPipe = true, SensorPipeConnId = c1.Id, SensorPipeT = 0.5 };
            objs.Add(sensorOnPipe);
            var state = new SimulationState();
            var r = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
            Assert.True(r.Errors.Count == 0, "ошибки при датчике-на-трубе: " + string.Join("; ", r.Errors.Take(3)));
            Assert.True(!r.Nodes.Any(n => n.ObjId == sensorOnPipe.Id), "датчик-на-трубе не должен создавать узлов в сети");
            Assert.True(r.Edges.Any(e => e.ConnId == c1.Id), "связь с датчиком-на-трубе не должна исчезать из сети");

            // «врезанный» датчик (OnPipe=false) — узлы есть, как в v47
            objs.Remove(sensorOnPipe);
            var inline = new SceneObject { Kind = ObjectKind.Sensor, Name = "Д2", X = 300, Y = 0, SensorType = SensorType.Pressure };
            inline.Nozzles.Add(new Nozzle("in", NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.5 });
            inline.Nozzles.Add(new Nozzle("out", NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.5 });
            objs.Add(inline);
            conns.Remove(c1);
            var cTo = new SceneConnection { FromId = kt1.Id, ToId = inline.Id, FromPort = "main", ToPort = "in", Diameter = 0.1, Length = 50.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var cFrom = new SceneConnection { FromId = inline.Id, ToId = kt2.Id, FromPort = "out", ToPort = "main", Diameter = 0.1, Length = 50.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            conns.Add(cTo); conns.Add(cFrom);
            var state2 = new SimulationState();
            var r2 = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state2, 1.0);
            Assert.True(r2.Errors.Count == 0, "ошибки при врезанном датчике: " + string.Join("; ", r2.Errors.Take(3)));
            Assert.True(r2.Nodes.Any(n => n.ObjId == inline.Id), "врезанный датчик должен иметь узлы в сети");
        }

        [Fact]
        public void SensorOnPipe_AndDanglingEnds_SaveLoadRoundTrip()
        {
            // Новые поля сериализуются (сохранение/загрузка сцены не теряет привязку датчика
            // и замороженные концы отвязанных объектов).
            var sensor = new SceneObject { Kind = ObjectKind.Sensor, Name = "Д1", SensorOnPipe = true, SensorPipeConnId = 5, SensorPipeT = 0.3 };
            string js = JsonSerializer.Serialize(sensor, J48);
            var back = JsonSerializer.Deserialize<SceneObject>(js, J48);
            Assert.NotNull(back);
            Assert.True(back.SensorOnPipe, "SensorOnPipe не сохраняется");
            Assert.Equal(5, back.SensorPipeConnId);
            Assert.True(Math.Abs(back.SensorPipeT - 0.3) < 1e-9, "SensorPipeT не сохраняется");

            var conn = new SceneConnection { FromId = 1, ToId = 2, FrozenFromX = 1.5f, FrozenFromY = -2.25f, FrozenToX = 3.0f, FrozenToY = 4.5f };
            string js2 = JsonSerializer.Serialize(conn, J48);
            var back2 = JsonSerializer.Deserialize<SceneConnection>(js2, J48);
            Assert.NotNull(back2);
            Assert.True(Math.Abs(back2.FrozenFromX - 1.5f) < 1e-5 && Math.Abs(back2.FrozenFromY + 2.25f) < 1e-5, "FrozenFrom не сохраняется");
            Assert.True(Math.Abs(back2.FrozenToX - 3.0f) < 1e-5 && Math.Abs(back2.FrozenToY - 4.5f) < 1e-5, "FrozenTo не сохраняется");

            // Дефолты 0 — старые сцены без «отвязки» не рисуют хвосты и не ломают JSON
            var fresh = JsonSerializer.Deserialize<SceneConnection>("{}");
            Assert.NotNull(fresh);
            Assert.True(fresh.FrozenFromX == 0f && fresh.FrozenToY == 0f, "дефолты Frozen* должны быть 0");
        }

        [Fact]
        public void DanglingConnection_IsSkippedByNetwork_ButKeepsData()
        {
            // Отвязка: объект удалён, связь осталась с замороженным концом —
            // BuildNetwork не падает и не включает «оборванную» связь в сеть.
            var (objs, conns, kt1, kt2, c1) = BuildLineScene();
            var tank = new SceneObject { Kind = ObjectKind.Tank, Name = "Т1", X = 600, Y = 0, VesselDiameter = 1.5, HeightOverride = 3.75f, VesselShape = VesselShape.Vertical, LiquidLevel = 0.0, GasPressure = 1.0, Temperature = 25.0 };
            tank.Composition[IdxOf("Азот")] = 1.0;
            tank.Nozzles.Add(new Nozzle("in", NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 180, HeightFrac = 0.3 });
            objs.Add(tank);
            conns.Remove(c1);
            var cTo = new SceneConnection { FromId = kt1.Id, ToId = tank.Id, FromPort = "main", ToPort = "in", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            conns.Add(cTo);
            // «отвязка»:Tank удаляем, связь замораживаем (логика DetachObjectKeepConnections48)
            var nz = tank.Nozzles.First();
            cTo.FrozenToX = tank.X; cTo.FrozenToY = tank.Y;
            objs.Remove(tank);
            var state = new SimulationState();
            var r = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
            Assert.True(r.Errors.Count == 0, "ошибки с оборванной связью: " + string.Join("; ", r.Errors.Take(3)));
            Assert.True(!r.Edges.Any(e => e.ConnId == cTo.Id), "оборванная связь не должна участвовать в сети");
        }
    }
}



