

using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // v50 (ЭТАП 2): печь «самоподсасывающие горелки» — топливо тянется из подключённой
    // линии (узел FurnaceFuel — граничный с давлением топки ~1 бар); эталон-воспроизведение
    // замечания технолога п.1: насос ВЫКЛ при равных потенциалах — расход должен быть ~0.
    public class IntegrationProbeV50Tests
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
        public void PumpOff_EqualPotentials_NoSuctionFlow()
        {
            // П.1 технолога: КТ(P=2) → Труба → НАСОС ВЫКЛ → Труба → КТ(P=2) — расход ~0 везде.
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iWater = IdxOf("Вода");
            var kt1 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Вход", X = 0, Y = 0, Pressure = 2.0, Temperature = 25.0 };
            kt1.Composition[iWater] = 1.0; kt1.EnsureDefaultNozzles();
            var kt2 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Выход", X = 900, Y = 0, Pressure = 2.0, Temperature = 25.0 };
            kt2.Composition[iWater] = 1.0; kt2.EnsureDefaultNozzles();
            var pump = new SceneObject { Kind = ObjectKind.Pump, Name = "Насос-1", X = 450, Y = 0, PumpRunning = false, PumpMaxFlow = 100, PumpMaxDp = 3.0 };
            pump.Nozzles.Add(new Nozzle("in", NozzleRole.PumpIn, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.5 });
            pump.Nozzles.Add(new Nozzle("out", NozzleRole.PumpOut, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.5 });
            var c1 = new SceneConnection { Name = "Всас", FromId = kt1.Id, ToId = pump.Id, FromPort = "main", ToPort = "in", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var c2 = new SceneConnection { Name = "Нагнетание", FromId = pump.Id, ToId = kt2.Id, FromPort = "out", ToPort = "main", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var objs = new List<SceneObject> { kt1, kt2, pump };
            var conns = new List<SceneConnection> { c1, c2 };
            var state = new SimulationState();
            HydraulicResult rLast = null;
            for (int t = 1; t <= 5; t++)
            {
                rLast = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
                Assert.True(rLast.Errors.Count == 0, "ошибки: " + string.Join("; ", rLast.Errors.Take(3)));
            }
            var qSuction = Math.Abs(rLast.Edges.First(e => e.ConnId == c1.Id).Q) * 3600.0;
            Assert.True(qSuction < 1.0, $"при равных потенциалах и выключенном насосе во всасе Q={qSuction:0.###} м³/ч (ожидается < 1)");
        }

        [Fact]
        public void Furnace_PullsFuelFromLine_AndHeatsFeed()
        {
            // «Самоподсасывающие горелки»: КТ(этан, 5 бар) → Труба → печь(FurnaceFuel) — расход > 0;
            // сырьё: КТ → Труба → печь(FurnaceIn) → печь(FurnaceOut) → Труба → КТ — температура растёт.
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iEthan = IdxOf("Этан");
            int iMeth = IdxOf("Метанол");
            Assert.True(iEthan >= 0 && iMeth >= 0, "компоненты Этан/Метанол не найдены в библиотеке");
            var fuel = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Топливо(этан)", X = 0, Y = -300, Pressure = 5.0, Temperature = 20.0 };
            fuel.Composition[iEthan] = 1.0; fuel.EnsureDefaultNozzles();
            var feed = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Сырьё", X = 0, Y = 300, Pressure = 5.0, Temperature = 20.0 };
            feed.Composition[iMeth] = 1.0; feed.EnsureDefaultNozzles();
            var sink = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Выход", X = 900, Y = 0, Pressure = 1.0, Temperature = 20.0 };
            sink.Composition[iMeth] = 1.0; sink.EnsureDefaultNozzles();

            var furnace = new SceneObject { Kind = ObjectKind.Furnace, Name = "Печь-1", X = 450, Y = 0, Temperature = 20.0 };
            furnace.FurnaceConfig = new FurnaceConfig { HasFuelGas = true, UseSelfAspiratingBurners = true, FuelFlowNm3h = 0.0, Efficiency = 0.75, Flows = new List<FurnaceFlow> { new FurnaceFlow { Name = "Поток-1", ConvectionArea = 10.0, RadiationArea = 10.0, CoilDiameter = 0.1 } } };
            EnsureNozzle(furnace, "fuel", NozzleRole.FurnaceFuel);
            EnsureNozzle(furnace, "in", NozzleRole.FurnaceIn);
            EnsureNozzle(furnace, "out", NozzleRole.FurnaceOut);

            var cf = new SceneConnection { Name = "Топливная", FromId = fuel.Id, ToId = furnace.Id, FromPort = "main", ToPort = "fuel", Diameter = 0.05, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var ci = new SceneConnection { Name = "Сырьё-в", FromId = feed.Id, ToId = furnace.Id, FromPort = "main", ToPort = "in", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var co = new SceneConnection { Name = "Сырьё-из", FromId = furnace.Id, ToId = sink.Id, FromPort = "out", ToPort = "main", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var objs = new List<SceneObject> { fuel, feed, sink, furnace };
            var conns = new List<SceneConnection> { cf, ci, co };
            var state = new SimulationState();
            HydraulicResult rLast = null;
            for (int t = 1; t <= 5; t++)
            {
                rLast = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
                Assert.True(rLast.Errors.Count == 0, "ошибки: " + string.Join("; ", rLast.Errors.Take(3)));
            }
            double qFuel = Math.Abs(rLast.Edges.First(e => e.ConnId == cf.Id).Q) * 3600.0;
            Assert.True(qFuel > 0.5, $"топливный газ не берётся печью: Q={qFuel:0.###} м³/ч");
            Assert.True(rLast.FurnaceResults.ContainsKey(furnace.Id), "результат расчёта печи отсутствует");
            var fr = rLast.FurnaceResults[furnace.Id];
            Assert.True(fr.HasCombustion, "печь не горит (HasCombustion=false)");
            double tIn = rLast.Nodes.First(n => n.ObjId == furnace.Id && n.Role == NozzleRole.FurnaceIn).Temperature;
            double tOut = rLast.Nodes.First(n => n.ObjId == furnace.Id && n.Role == NozzleRole.FurnaceOut).Temperature;
            Assert.True(!double.IsNaN(tOut) && tOut > tIn + 1.0, $"печь не нагревает поток: T_in={tIn:0.##}, T_out={tOut:0.##}");
        }

        private static void EnsureNozzle(SceneObject o, string name, NozzleRole role)
        {
            o.Nozzles.Add(new Nozzle(name, role, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.5 });
        }
    }
}



