

using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // v55.5 (средние остатки): эталоны пп.5/17+18/21/22/26 (п.25 — отложен: нужен Antoine)
    public class IntegrationProbeV555Tests
    {
        private static int IdxOf(string name)
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            return ComponentLibrary.Items.FindIndex(c => string.Equals((c.Name ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase));
        }

        private static HydraulicSettings SimSettings()
        {
            return new HydraulicSettings { MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001, SimMode = true, DynamicCapacity = true, PipeInventory = true, TimeStepSeconds = 1.0 };
        }

        private static Nozzle Nz(string name, double hFrac)
        {
            return new Nozzle(name, NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = hFrac };
        }

        // ---- п.5: уровень меняется не более 5 % высоты за тик ----
        [Fact]
        public void LevelSpeed_Clamp()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iW = IdxOf("Вода");
            var kt = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Вода", X = 0, Y = 0, Pressure = 8.0, Temperature = 25.0 };
            kt.Composition[iW] = 1.0; kt.EnsureDefaultNozzles();
            var tank = new SceneObject { Kind = ObjectKind.Separator, Name = "Сеп-Скор", X = 450, Y = 0, HeightOverride = 4.0f, VesselDiameter = 1.5, LiquidLevel = 0.0, WaterLevel = 0.0, GasPressure = 1.0, Temperature = 25.0 };
            tank.LiquidComposition[iW] = 1.0;
            tank.Nozzles.Add(Nz("in", 0.3));
            tank.Nozzles.Add(Nz("out", 0.9));
            var c1 = new SceneConnection { Name = "Приток", FromId = kt.Id, ToId = tank.Id, FromPort = "main", ToPort = "in", Diameter = 0.2, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var c2 = new SceneConnection { Name = "Дренаж", FromId = tank.Id, ToId = kt.Id, FromPort = "out", ToPort = "main", Diameter = 0.05, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var objs = new List<SceneObject> { kt, tank };
            var conns = new List<SceneConnection> { c1, c2 };
            var state = new SimulationState();
            double maxDelta = 0.0; double prev = tank.LiquidLevel;
            for (int t = 1; t <= 20; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
                Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
                double d = Math.Abs(tank.LiquidLevel - prev);
                maxDelta = Math.Max(maxDelta, d);
                prev = tank.LiquidLevel;
            }
            Assert.True(tank.LiquidLevel > 0.05, $"уровень должен накапливаться: L={tank.LiquidLevel:0.###}");
            Assert.True(maxDelta <= 0.0501, $"скорость уровня {maxDelta:0.###} > 5 % высоты за тик");
        }

        // ---- пп.17+18: якорь кэша — дрейф P/T/уровня не пересобирает сеть; смена Elevation — пересобирает ----
        [Fact]
        public void B4bis_CacheAnchors()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iW = IdxOf("Вода");
            var kt = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Вода", X = 0, Y = 0, Pressure = 3.0, Temperature = 25.0 };
            kt.Composition[iW] = 1.0; kt.EnsureDefaultNozzles();
            var tank = new SceneObject { Kind = ObjectKind.Separator, Name = "Сеп-Кэш", X = 450, Y = 0, HeightOverride = 4.0f, VesselDiameter = 1.5, LiquidLevel = 0.3, WaterLevel = 0.0, GasPressure = 2.0, Temperature = 25.0 };
            tank.LiquidComposition[iW] = 1.0;
            tank.Nozzles.Add(Nz("in", 0.3));
            tank.Nozzles.Add(Nz("out", 0.1));
            var c1 = new SceneConnection { Name = "Линия", FromId = kt.Id, ToId = tank.Id, FromPort = "main", ToPort = "in", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var c2 = new SceneConnection { Name = "Отток", FromId = tank.Id, ToId = kt.Id, FromPort = "out", ToPort = "main", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var objs = new List<SceneObject> { kt, tank };
            var conns = new List<SceneConnection> { c1, c2 };
            var state = new SimulationState();
            // TASK_18 (В-1): прежний якорь считал ГЛОБАЛЬНЫЙ статический счётчик NetworkBuilds —
            // параллельные коллекции xunit завышают его чужими тиками (гонка, нестабильно красный).
            // Якорь заменён на идентичность кэша ЭТОЙ сцены: спека обязана остаться тем же
            // экземпляром с тем же fingerprint при дрейфе P/T/уровня — сильнее и детерминированно.
            for (int t = 1; t <= 10; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
                Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
            }
            var specCached = state.CachedSpec;
            long fpCached = state.CachedFingerprint;
            Assert.True(specCached != null, "сеть не закэширована после первого тика");
            // дрейф тикающих величин (уровень/подушка/состояние) — вне fingerprint (v53 B4-аудит);
            // якорь обязан держать ту же спеку тем же fingerprint
            for (int t = 1; t <= 3; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
                Assert.True(r.Errors.Count == 0, "ошибки (дрейф): " + string.Join("; ", r.Errors.Take(3)));
            }
            Assert.True(state.CachedSpec == specCached, "дрейф P/T/уровня пересобирает сеть (спека пересоздана)");
            Assert.True(state.CachedFingerprint == fpCached, "fingerprint сцены дрейфует от тика к тику");
            HydraulicEngine.ResetBuildStats();
            tank.Elevation += 2f; // Elevation — float: смена геометрии обязана пересобрать сеть
            var r2 = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
            Assert.True(r2.Errors.Count == 0, "ошибки после смены элевации");
            Assert.True(state.CachedSpec != specCached, "смена Elevation НЕ пересобрала сеть (геометрия вне fingerprint)");
        }

        // ---- п.21: нагрев печи доходит до выхода В ТОМ ЖЕ тике ----
        [Fact]
        public void Furnace_Heats_SameTick()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iEthan = IdxOf("Этан"), iMeth = IdxOf("Метанол");
            var fuel = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Топливо", X = 0, Y = -300, Pressure = 5.0, Temperature = 20.0 };
            fuel.Composition[iEthan] = 1.0; fuel.EnsureDefaultNozzles();
            var feed = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Сырьё", X = 0, Y = 300, Pressure = 5.0, Temperature = 20.0 };
            feed.Composition[iMeth] = 1.0; feed.EnsureDefaultNozzles();
            var sink = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Выход", X = 900, Y = 0, Pressure = 1.0, Temperature = 20.0 };
            sink.Composition[iMeth] = 1.0; sink.EnsureDefaultNozzles();
            var furnace = new SceneObject { Kind = ObjectKind.Furnace, Name = "Печь-Т", X = 300, Y = 0, Temperature = 20.0, FurnaceTauSeconds = 5.0 };
            furnace.FurnaceConfig = new FurnaceConfig { HasFuelGas = true, UseSelfAspiratingBurners = true, FuelFlowNm3h = 100.0, Efficiency = 0.75, Flows = new List<FurnaceFlow> { new FurnaceFlow { Name = "Поток-1", ConvectionArea = 10.0, RadiationArea = 10.0, CoilDiameter = 0.1 } } };
            furnace.Nozzles.Add(new Nozzle("fuel", NozzleRole.FurnaceFuel, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.5 });
            furnace.Nozzles.Add(new Nozzle("in", NozzleRole.FurnaceIn, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.5 });
            furnace.Nozzles.Add(new Nozzle("out", NozzleRole.FurnaceOut, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.5 });
            var tank = new SceneObject { Kind = ObjectKind.Separator, Name = "Сеп-Т", X = 600, Y = 0, HeightOverride = 4.0f, VesselDiameter = 1.5, LiquidLevel = 0.3, WaterLevel = 0.0, GasPressure = 12.0, Temperature = 20.0 };
            tank.LiquidComposition[iMeth] = 1.0;
            tank.Nozzles.Add(Nz("in", 0.3));
            tank.Nozzles.Add(Nz("out", 0.1));
            var cIn = new SceneConnection { Name = "Сырьё→печь", FromId = feed.Id, ToId = furnace.Id, FromPort = "main", ToPort = "in", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var cFuel = new SceneConnection { Name = "Топливо→печь", FromId = fuel.Id, ToId = furnace.Id, FromPort = "main", ToPort = "fuel", Diameter = 0.05, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var cOut = new SceneConnection { Name = "Печь→сеп", FromId = furnace.Id, ToId = tank.Id, FromPort = "out", ToPort = "in", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var cTank = new SceneConnection { Name = "Сеп→сток", FromId = tank.Id, ToId = sink.Id, FromPort = "out", ToPort = "main", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var objs = new List<SceneObject> { fuel, feed, sink, furnace, tank };
            var conns = new List<SceneConnection> { cIn, cFuel, cOut, cTank };
            var state = new SimulationState();
            var r1 = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
            Assert.True(r1.Errors.Count == 0, "ошибки: " + string.Join("; ", r1.Errors.Take(3)));
            double tOut1 = r1.Nodes.First(n => n.ObjId == furnace.Id && n.Role == NozzleRole.FurnaceOut).Temperature;
            Assert.True(tOut1 > 20.5, $"нагрев печи не дошёл до выхода за 1 тик: T_out={tOut1:0.##} °C");
            // v58.8.7: запись /tmp удалена (захардкоженный путь)
        }

        // ---- п.22: rate limit MV ПИД ----
        [Fact]
        public void PID_MV_RateLimit()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iW = IdxOf("Вода");
            var kt = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Вода", X = 0, Y = 0, Pressure = 5.0, Temperature = 25.0 };
            kt.Composition[iW] = 1.0; kt.EnsureDefaultNozzles();
            var tank = new SceneObject { Kind = ObjectKind.Separator, Name = "Сеп-ПИД", X = 450, Y = 0, HeightOverride = 4.0f, VesselDiameter = 1.5, LiquidLevel = 0.5, WaterLevel = 0.0, GasPressure = 2.0, Temperature = 25.0 };
            tank.LiquidComposition[iW] = 1.0;
            tank.Nozzles.Add(Nz("in", 0.3));
            tank.Nozzles.Add(Nz("out", 0.1));
            var valve = new ArmatureFitting { Name = "Клапан", Zeta = 5.0, Open = 1.0, ActualOpen = 0.0 };
            var c1 = new SceneConnection { Name = "Приток", FromId = kt.Id, ToId = tank.Id, FromPort = "main", ToPort = "in", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02,
                Branches = new List<ArmatureBranch> { new ArmatureBranch { Fittings = new List<ArmatureFitting> { valve } } } };
            var c2 = new SceneConnection { Name = "Отток", FromId = tank.Id, ToId = kt.Id, FromPort = "out", ToPort = "main", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var ctrl = new SceneObject { Kind = ObjectKind.Controller, Name = "LC-1", X = 450, Y = 300, PidMode = ControllerMode.Level, PidSetpoint = 0.5, PidKp = 2.0, PidTi = 10.0, PidTd = 0.0, PidTargetConnId = c1.Id };
            ctrl.SensorOnPipe = false; // PV уровня читается по PidMode=Level (реестр пп.36/53)
            var objs = new List<SceneObject> { kt, tank, ctrl };
            var conns = new List<SceneConnection> { c1, c2 };
            var state = new SimulationState();
            double prevMv = ctrl.PidOutput;
            double maxJump = 0.0;
            for (int t = 1; t <= 5; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
                Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
                double jump = Math.Abs(ctrl.PidOutput - prevMv);
                maxJump = Math.Max(maxJump, jump);
                prevMv = ctrl.PidOutput;
            }
            Assert.True(maxJump <= 0.201, $"MV скачет на {maxJump:0.###} за тик — rate limit не работает");
        }

        // ---- п.26: авто-подбор substeps PFR — снимает завышение Эйлера при грубых подшагах ----
        [Fact]
        public void PFR_AutoSteps()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iMet = IdxOf("Метан"), iProd = (iMet + 1) % ComponentLibrary.MaxComponents;
            Func<bool, List<SceneObject>> build = (auto) =>
            {
                var kt1 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Вход", Pressure = 2.0, Temperature = 25.0 };
                kt1.Composition[iMet] = 1.0;
                var reactor = new SceneObject { Kind = ObjectKind.Reactor, Name = auto ? "Р-АВТО" : "Р-РУЧН", VesselDiameter = 1.15, HeightOverride = 1.0f, LiquidLevel = 0.0, GasPressure = 1.0, Temperature = 25.0, ReactorModel = "PFR", ReactorSteps = 5, ReactorAutoSteps = auto };
                reactor.Composition[iMet] = 1.0;
                // k·Δt ≈ 0.5 за тик (ArrA подобран: k(25 °C) ≈ 0.51) — грубый Эйлер завышает extent;
                // экзотермия — по тепловому следу (DHr как в v46-эталоне)
                reactor.Reactions.Add(new ReactorReaction { FromIndex = iMet, ToIndex = iProd, ArrA = 3e8, Ea = 50.0, Order = 1.0, DHr = 80000.0, XMax = 1.0 });
                var kt2 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Выход", Pressure = 1.0, Temperature = 25.0 };
                kt1.EnsureDefaultNozzles(); reactor.EnsureDefaultNozzles(); kt2.EnsureDefaultNozzles();
                var c1 = new SceneConnection { FromId = kt1.Id, ToId = reactor.Id, FromPort = "main", ToPort = "in", Diameter = 0.1, Length = 300.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
                var c2 = new SceneConnection { FromId = reactor.Id, ToId = kt2.Id, FromPort = "out", ToPort = "main", Diameter = 0.1, Length = 300.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
                return new List<SceneObject> { kt1, reactor, kt2 };
            };
            // Прогон 1: без авто (5 подшагов, Эйлер завышает extent при k·Δt_sub > 0.1)
            var objs1 = build(false);
            var conns1 = new List<SceneConnection> { new SceneConnection { FromId = objs1[0].Id, ToId = objs1[1].Id, FromPort = "main", ToPort = "in", Diameter = 0.1, Length = 300.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() }, new SceneConnection { FromId = objs1[1].Id, ToId = objs1[2].Id, FromPort = "out", ToPort = "main", Diameter = 0.1, Length = 300.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() } };
            var state1 = new SimulationState();
            double tManual = 0.0, tAuto = 0.0; HydraulicResult rLast = null;
            for (int t = 1; t <= 3; t++)
            {
                rLast = HydraulicEngine.SimulateTick(objs1, conns1, SimSettings(), state1, 1.0);
                Assert.True(rLast.Errors.Count == 0, "ошибки (без авто): " + string.Join("; ", rLast.Errors.Take(3)));
            }
            // T реактора — по УЗЛУ (v46-паттерн: ReactorPort-узлы)
            tManual = rLast.Nodes.Where(n => n.ObjId == objs1[1].Id).Select(n => n.Temperature).DefaultIfEmpty(25.0).Max();
            // Прогон 2: с авто-подбором (подшагов больше, Эйлер не завышает)
            var objs2 = build(true);
            var conns2 = new List<SceneConnection> { new SceneConnection { FromId = objs2[0].Id, ToId = objs2[1].Id, FromPort = "main", ToPort = "in", Diameter = 0.1, Length = 300.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() }, new SceneConnection { FromId = objs2[1].Id, ToId = objs2[2].Id, FromPort = "out", ToPort = "main", Diameter = 0.1, Length = 300.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() } };
            var state2 = new SimulationState();
            for (int t = 1; t <= 3; t++)
            {
                rLast = HydraulicEngine.SimulateTick(objs2, conns2, SimSettings(), state2, 1.0);
                Assert.True(rLast.Errors.Count == 0, "ошибки (с авто): " + string.Join("; ", rLast.Errors.Take(3)));
            }
            tAuto = rLast.Nodes.Where(n => n.ObjId == objs2[1].Id).Select(n => n.Temperature).DefaultIfEmpty(25.0).Max();
            // Авто-подбор НЕ завышает температуру относительно ручного Эйлера (и не охлаждает реакцию)
            Assert.True(tAuto > 25.5, $"реакция не идёт с авто: T={tAuto:0.##}");
            Assert.True(tAuto <= tManual + 0.5, $"авто-подбор не снял завышение Эйлера: T_auto={tAuto:0.##} > T_manual={tManual:0.##}");
            // v58.8.7: запись /tmp удалена (захардкоженный путь)
        }
    }
}



