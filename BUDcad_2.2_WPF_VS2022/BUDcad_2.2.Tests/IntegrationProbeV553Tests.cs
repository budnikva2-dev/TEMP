

using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // v55.3 (КП1.2 средняя партия): эталоны пп.59/65/74/83/70/85
    public class IntegrationProbeV553Tests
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

        // ---- п.59: «колено» 90° только при наклоне >= 45° (пологая труба — без колен) ----
        [Fact]
        public void BendZeta_SlopedPipe()
        {
            var conn = new SceneConnection { Name = "Трасса" };
            conn.BendPoints = new List<PipeBendPoint> { new PipeBendPoint { X = 10, Y = 0, Elevation = 0.0, Order = 0 } };
            double zSlope = HydraulicEngine.BendZetaTotal(0, 0, 0, 20, 0, 2, conn);
            Assert.True(zSlope < 0.05, $"пологий подъём 11°: ζ={zSlope:0.###} — не должен давать колёна (старое ≈1.97)");
            double zVert = HydraulicEngine.BendZetaTotal(0, 0, 0, 10, 0, 10, conn);
            Assert.InRange(zVert, 0.95, 1.03);
            var conn2 = new SceneConnection { Name = "Прямая" };
            conn2.BendPoints = new List<PipeBendPoint>();
            double zVertNoBend = HydraulicEngine.BendZetaTotal(0, 0, 0, 10, 0, 10, conn2);
            Assert.InRange(zVertNoBend, 0.95, 1.03);
            var conn3 = new SceneConnection { Name = "Поворот" };
            conn3.BendPoints = new List<PipeBendPoint> { new PipeBendPoint { X = 10, Y = 0, Elevation = 0.0, Order = 0 } };
            double zTurn = HydraulicEngine.BendZetaTotal(0, 0, 0, 10, 10, 0, conn3);
            Assert.InRange(zTurn, 0.95, 1.03);
        }

        // ---- п.65: MergePass сливает только прямоток, противоток НЕ сливается (семантика v55.x) ----
        [Fact]
        public void MergePass_Counterflow_NotMerged()
        {
            var d = new PinchDesign { Valid = true };
            d.Exchangers.Add(new PinchExchanger { HotName = "H1", ColdName = "C1", AbovePinch = true, ThIn = 200, ThOut = 180, TcIn = 50, TcOut = 70, DutyKW = 100 });
            d.Exchangers.Add(new PinchExchanger { HotName = "H1", ColdName = "C1", AbovePinch = true, ThIn = 180, ThOut = 160, TcIn = 70, TcOut = 90, DutyKW = 100 });
            d.Exchangers.Add(new PinchExchanger { HotName = "H2", ColdName = "C2", AbovePinch = true, ThIn = 200, ThOut = 180, TcIn = 70, TcOut = 50, DutyKW = 100 });
            d.Exchangers.Add(new PinchExchanger { HotName = "H2", ColdName = "C2", AbovePinch = true, ThIn = 180, ThOut = 160, TcIn = 90, TcOut = 70, DutyKW = 100 });
            var r = PinchEngine.MergePass(d);
            int coCount = r.Exchangers.Count(e => e.HotName == "H1");
            int cfCount = r.Exchangers.Count(e => e.HotName == "H2");
            Assert.Equal(1, coCount);
            Assert.Equal(2, cfCount);
            Assert.Equal(200.0, r.Exchangers.First(e => e.HotName == "H1").DutyKW, 6);
        }

        // ---- п.74: состав на выходе ёмкости = состав ЯЧЕЙКИ (после обновления) ----
        [Fact]
        public void Tank_Outflow_Composition_AfterCell()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iC3 = IdxOf("Пропан"), iMeth = IdxOf("Метанол");
            var feed = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Приток(C3)", X = 0, Y = 0, Pressure = 3.0, Temperature = 25.0 };
            feed.Composition[iC3] = 1.0; feed.EnsureDefaultNozzles(); // КТ P=3.0 → ПОМЕНЯТЬ на 10.0 (жидкость)
            feed.Pressure = 15.0; // v55.3-эталон: приток ЖИДКИЙ (β входа по P объекта: K=Psat(C3)=9.46/P_ tank < 1)
            var sink = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Сток", X = 900, Y = 0, Pressure = 1.0, Temperature = 25.0 };
            sink.Composition[iMeth] = 1.0; sink.EnsureDefaultNozzles();
            var tank = new SceneObject { Kind = ObjectKind.Separator, Name = "Сеп-Яч", X = 450, Y = 0, HeightOverride = 4.0f, VesselDiameter = 1.5, LiquidLevel = 0.5, WaterLevel = 0.0, GasPressure = 12.0, Temperature = 25.0 }; // β(C3 при 12 бар)=0.79<1 — жидкость
            tank.LiquidComposition[iMeth] = 1.0;
            tank.Nozzles.Add(Nz("in", 0.3));
            tank.Nozzles.Add(Nz("out", 0.1));
            var cIn = new SceneConnection { Name = "Приток", FromId = feed.Id, ToId = tank.Id, FromPort = "main", ToPort = "in", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var cOut = new SceneConnection { Name = "Отток", FromId = tank.Id, ToId = sink.Id, FromPort = "out", ToPort = "main", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var objs = new List<SceneObject> { feed, sink, tank };
            var conns = new List<SceneConnection> { cIn, cOut };
            var state = new SimulationState();
            HydraulicResult r = null;
            for (int t = 1; t <= 3; t++)
            {
                r = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
                Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
            }
            Assert.True(state.PipeInventories.ContainsKey(cOut.Id), "нет инвентаря выходной трубы");
            var inv = state.PipeInventories[cOut.Id];
            double c3InPipe = inv.X.Sum(cell => cell[iC3]);
            double c3InCell = Math.Max(0.0, tank.LiquidComposition[iC3]);
            Assert.True(c3InPipe > 0.005, $"состав притока не доходит до выходной трубы (ΣC3={c3InPipe:0.###}, ячейка C3={c3InCell:0.###})");
            Assert.True(c3InCell > 0.005, $"приток не смешался в ячейке (C3={c3InCell:0.###})");
            Assert.True(Math.Abs(inv.X[0][iC3] - c3InCell) < 0.2,
                $"X[0] трубы C3={inv.X[0][iC3]:0.###} ≠ ячейке {c3InCell:0.###} — старый состав в трубе (п.74)");
            // v58.8.7: запись /tmp удалена (захардкоженный путь)
        }

        // v73 (реестр п.15): поштюцерная фазная адвекция — опция; штюцер в водном слое
        [Fact]
        public void PhaseAdvectOut_WaterNozzle()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iMeth = IdxOf("Метанол"), iWater = IdxOf("Вода");
            double Run(bool on)
            {
                // СЦЕНА КАЖДЫЙ РАЗ С НУЛЯ (эталоны с мутацией библиотеки/объектов — изолированно)
                var feed = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Приток(Ме)", X = 0, Y = 0, Pressure = 15.0, Temperature = 25.0 };
                feed.Composition[iMeth] = 1.0; feed.EnsureDefaultNozzles();
                var sink = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Сток", X = 900, Y = 0, Pressure = 1.0, Temperature = 25.0 };
                sink.Composition[iMeth] = 1.0; sink.EnsureDefaultNozzles();
                var tank = new SceneObject { Kind = ObjectKind.Separator, Name = "Сеп-Вода", X = 450, Y = 0, HeightOverride = 4.0f, VesselDiameter = 1.5, LiquidLevel = 0.5, WaterLevel = 0.25, GasPressure = 12.0, Temperature = 25.0 };
                tank.LiquidComposition[iMeth] = 1.0;
                if (iWater >= 0)
                {
                    if (tank.WaterComposition == null || tank.WaterComposition.Count < ComponentLibrary.MaxComponents)
                        tank.WaterComposition = new List<double>(new double[ComponentLibrary.MaxComponents]);
                    tank.WaterComposition[iWater] = 1.0;
                }
                tank.Nozzles.Add(Nz("in", 0.3));
                tank.Nozzles.Add(Nz("out", 0.1));
                var cIn = new SceneConnection { Name = "Приток", FromId = feed.Id, ToId = tank.Id, FromPort = "main", ToPort = "in", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
                var cOut = new SceneConnection { Name = "Отток", FromId = tank.Id, ToId = sink.Id, FromPort = "out", ToPort = "main", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
                var objs = new List<SceneObject> { feed, sink, tank };
                var conns = new List<SceneConnection> { cIn, cOut };
                var st = new SimulationState();
                var set = SimSettings(); set.PhaseAdvectOut = on;
                HydraulicResult r = null;
                // v73: ОДИН тик — за 3 тика вода уходит ниже штюцера (молевый учёт фазный),
                // и фазный состав штюцера деградирует к смесевому — проверка теряет смысл
                r = HydraulicEngine.SimulateTick(objs, conns, set, st, 1.0);
                Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
                Assert.True(st.PipeInventories.ContainsKey(cOut.Id), "нет инвентаря выходной трубы");
                // v58.8.7: запись /tmp удалена (захардкоженный путь)
                return st.PipeInventories[cOut.Id].X[0][iWater];
            }
            double waterOff = Run(false);
            double waterOn = Run(true);
            Assert.True(waterOn > waterOff + 0.15, $"фазная адвекция не выдаёт воду из водного штюцера (ON={waterOn:0.###} vs OFF={waterOff:0.###})");
        }

        // w51 (спринт 2, решение владельца 23:5x 19.11): дефолт фазной адвекции — ВКЛ
        // (фазный расход при нефазной адвекции не сохранял виды на границе ячейка→труба).
        [Fact]
        public void PhaseAdvectOut_On_Default()
        {
            var st = new HydraulicSettings();
            Assert.True(st.PhaseAdvectOut);
        }

        // ---- п.83: кривые открытия крана + порог «закрыто» по Q-фракции ----
        [Fact]
        public void ValveCurve_Zeta()
        {
            var f = new ArmatureFitting { Zeta = 4.0, Open = 0.05, ActualOpen = 0.05 };
            Assert.Equal(4.0 * 400.0, ArmatureFitting.ZetaEffOf(f), 6);
            ArmatureFitting.ValveCurve = ArmatureFitting.ValveCurveMode.Linear;
            Assert.Equal(80.0, ArmatureFitting.ZetaEffOf(f), 6);
            ArmatureFitting.ValveCurve = ArmatureFitting.ValveCurveMode.EqualPercent;
            double zEq = 4.0 * Math.Pow(50.0, 2.0 * (1.0 - 0.05));
            Assert.InRange(ArmatureFitting.ZetaEffOf(f), zEq * 0.99, zEq * 1.01);
            ArmatureFitting.ValveCurve = ArmatureFitting.ValveCurveMode.Square;
            Assert.False(ArmatureFitting.IsEffectivelyClosed(new ArmatureFitting { Zeta = 4.0, ActualOpen = 0.05 }));
            Assert.True(ArmatureFitting.IsEffectivelyClosed(new ArmatureFitting { Zeta = 4.0, ActualOpen = 0.01 }));
            Assert.Equal(1600.0, ArmatureFitting.ZetaEffOf(f), 6);
        }

        // ---- п.70: истинное V↔h для горизонтального цилиндра и шара ----
        [Fact]
        public void LevelLocalZ_Vh()
        {
            var cyl = new SceneObject { Kind = ObjectKind.Tank, Name = "Гориз", VesselShape = VesselShape.Horizontal, VesselDiameter = 2.0, VesselLength = 6.0 };
            var sph = new SceneObject { Kind = ObjectKind.Tank, Name = "Шар", VesselShape = VesselShape.Spherical, VesselDiameter = 2.0 };
            Assert.Equal(0.0, Nozzle.LevelLocalZ(cyl, 0.0), 9);
            Assert.Equal(1.0, Nozzle.LevelLocalZ(cyl, 0.5), 6);
            Assert.Equal(2.0, Nozzle.LevelLocalZ(cyl, 1.0), 6);
            double h25 = Nozzle.LevelLocalZ(cyl, 0.25);
            Assert.InRange(h25, 0.57, 0.62);
            double h10 = Nozzle.LevelLocalZ(cyl, 0.10);
            Assert.InRange(h10, 0.30, 0.33);
            Assert.Equal(1.0, Nozzle.LevelLocalZ(sph, 0.5), 6);
            Assert.InRange(Nozzle.LevelLocalZ(sph, 0.25), 0.63, 0.69);
        }

        // ---- п.85: кейс сценария 18 — несходимость при закрытых кранах (ζ=1e12) ----
        [Fact]
        public void Convergence_Zeta1e12()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iEthan = IdxOf("Этан"), iMeth = IdxOf("Метанол");
            var fuel = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Топливо", X = 0, Y = -300, Pressure = 5.0, Temperature = 20.0 };
            fuel.Composition[iEthan] = 1.0; fuel.EnsureDefaultNozzles();
            var feed = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Сырьё", X = 0, Y = 300, Pressure = 5.0, Temperature = 20.0 };
            feed.Composition[iMeth] = 1.0; feed.EnsureDefaultNozzles();
            var sink = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Выход", X = 900, Y = 0, Pressure = 1.0, Temperature = 20.0 };
            sink.Composition[iMeth] = 1.0; sink.EnsureDefaultNozzles();
            var furnace = new SceneObject { Kind = ObjectKind.Furnace, Name = "Печь-К", X = 300, Y = 0, Temperature = 20.0 };
            furnace.FurnaceConfig = new FurnaceConfig { HasFuelGas = true, UseSelfAspiratingBurners = true, FuelFlowNm3h = 100.0, Efficiency = 0.75, Flows = new List<FurnaceFlow> { new FurnaceFlow { Name = "Поток-1", ConvectionArea = 10.0, RadiationArea = 10.0, CoilDiameter = 0.1 } } };
            furnace.Nozzles.Add(new Nozzle("fuel", NozzleRole.FurnaceFuel, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.5 });
            furnace.Nozzles.Add(new Nozzle("in", NozzleRole.FurnaceIn, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.5 });
            furnace.Nozzles.Add(new Nozzle("out", NozzleRole.FurnaceOut, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.5 });
            var tank = new SceneObject { Kind = ObjectKind.Separator, Name = "Сеп-К", X = 600, Y = 0, HeightOverride = 4.0f, VesselDiameter = 1.5, LiquidLevel = 0.5, WaterLevel = 0.0, GasPressure = 12.0, Temperature = 25.0 };
            tank.LiquidComposition[iMeth] = 1.0;
            tank.Nozzles.Add(Nz("in", 0.85));
            tank.Nozzles.Add(Nz("out", 0.1));
            var cIn = new SceneConnection { Name = "Сырьё→печь", FromId = feed.Id, ToId = furnace.Id, FromPort = "main", ToPort = "in", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var cFuel = new SceneConnection { Name = "Топливо→печь", FromId = fuel.Id, ToId = furnace.Id, FromPort = "main", ToPort = "fuel", Diameter = 0.05, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var cOut = new SceneConnection { Name = "Печь→сеп (закрыт)", FromId = furnace.Id, ToId = tank.Id, FromPort = "out", ToPort = "in", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02,
                Branches = new List<ArmatureBranch> { new ArmatureBranch { Fittings = new List<ArmatureFitting> { new ArmatureFitting { Name = "К1", Open = 0.0, ActualOpen = 0.0 } } } } };
            var cTank = new SceneConnection { Name = "Сеп→сток (закрыт)", FromId = tank.Id, ToId = sink.Id, FromPort = "out", ToPort = "main", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02,
                Branches = new List<ArmatureBranch> { new ArmatureBranch { Fittings = new List<ArmatureFitting> { new ArmatureFitting { Name = "К2", Open = 0.0, ActualOpen = 0.0 } } } } };
            var objs = new List<SceneObject> { fuel, feed, sink, furnace, tank };
            var conns = new List<SceneConnection> { cIn, cFuel, cOut, cTank };
            var state = new SimulationState();
            int notConv = 0, conv = 0;
            for (int t = 1; t <= 50; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
                Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
                if (r.Converged) conv++; else notConv++;
            }
            // v58.8.7: запись /tmp удалена (захардкоженный путь)
            Assert.Equal(50, conv);
            Assert.Equal(0, notConv);
        }
    }
}



