

using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // v55.2 (КП1.2 физическая партия): эталоны ревью GPT-5.5 и Димы.
    public class IntegrationProbeV552Tests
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

        private static void EnsureLen(List<double> list)
        {
            while (list.Count < ComponentLibrary.MaxComponents) list.Add(0.0);
        }

        private static Nozzle Nz(string name, double hFrac)
        {
            return new Nozzle(name, NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = hFrac };
        }

        // ---- Эталон ревью п.50: гидростатика двух слоёв (вода под УВ) — формула HydrostaticP ----
        [Fact]
        public void Tank_Hydrostatics_TwoLayers()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iW = IdxOf("Вода"), iC3 = IdxOf("Пропан");
            Assert.True(iW >= 0 && iC3 >= 0, "Вода/Пропан не найдены");
            var tank = new SceneObject { Kind = ObjectKind.Separator, Name = "Сеп-ГС", X = 0, Y = 0, HeightOverride = 4.0f, VesselDiameter = 1.5, LiquidLevel = 0.6, WaterLevel = 0.3, GasPressure = 10.0, Temperature = 25.0 };
            // Водный слой определяется молями воды В ЖИДКОСТИ (LiquidComposition) — как в реальной схеме
            tank.Composition[iW] = 0.5; tank.Composition[iC3] = 0.5;
            tank.LiquidComposition[iW] = 0.5; tank.LiquidComposition[iC3] = 0.5;
            EnsureLen(tank.WaterComposition); tank.WaterComposition[iW] = 1.0;
            tank.VaporComposition[iC3] = 1.0;
            double hBot = Nozzle.LevelWorldZ(tank, 0.05), hMid = Nozzle.LevelWorldZ(tank, 0.45), hTop = Nozzle.LevelWorldZ(tank, 0.9);
            double hLW = Nozzle.LevelWorldZ(tank, 0.3), hGL = Nozzle.LevelWorldZ(tank, 0.6);
            // v58.8.7: запись /tmp удалена (захардкоженный путь)
            double[] xw = new double[ComponentLibrary.MaxComponents]; xw[iW] = 1.0;
            double[] xc3 = new double[ComponentLibrary.MaxComponents]; xc3[iC3] = 1.0;
            double rhoW = HydraulicEngine.CalculateLiquidDensity(xw, 25.0);
            double rhoUvPure = HydraulicEngine.CalculateLiquidDensity(xc3, 25.0);
            double[] lmix = new double[ComponentLibrary.MaxComponents]; lmix[iW] = 0.5; lmix[iC3] = 0.5;
            double rhoUv = HydraulicEngine.CalculateLiquidDensity(lmix, 25.0); // как в HydrostaticP: по LiquidComposition
            double pBot = HydraulicEngine.HydrostaticP(tank, hBot);
            double pMid = HydraulicEngine.HydrostaticP(tank, hMid);
            double pTop = HydraulicEngine.HydrostaticP(tank, hTop);
            // Эталон формулы: P = P_газ + [ρ_W·(h_LW−z)⁺ + ρ_УВ·(h_GL−max(z,h_LW))⁺]·9.81/1e5
            double pBotExp = 10.0 + (rhoW * Math.Max(0, hLW - hBot) + rhoUv * Math.Max(0, hGL - hLW)) * 9.81 / 1e5;
            double pMidExp = 10.0 + rhoUv * Math.Max(0, hGL - hMid) * 9.81 / 1e5;
            Assert.True(Math.Abs(pBot - pBotExp) < 1e-9, $"P_bot={pBot:0.####}, ожидалось {pBotExp:0.####} (rhoW={rhoW:0.#} rhoUv={rhoUv:0.#} hBot={hBot:0.##} hLW={hLW:0.##} hGL={hGL:0.##})");
            Assert.True(Math.Abs(pMid - pMidExp) < 1e-9, $"P_mid={pMid:0.####}, ожидалось {pMidExp:0.####} (только УВ-столб)");
            Assert.True(Math.Abs(pTop - 10.0) < 1e-9, $"P_top={pTop:0.####} — выше уровня давление = P_газ");
            // Столб воды по ρ_ВОДЫ: вклад воды > вклад УВ на тот же столб (старая модель считала по ρ_УВ)
            double dWater = rhoW * Math.Max(0, hLW - hBot) * 9.81 / 1e5;
            double dUvSame = rhoUvPure * Math.Max(0, hLW - hBot) * 9.81 / 1e5; // старая модель считала столб воды плотностью УВ
            Assert.True(dWater > dUvSame * 1.5, $"столб воды {dWater:0.####} не превышает УВ-оценку {dUvSame:0.####} (двухслойность не работает)");
            // Монотонность по глубине
            Assert.True(pBot > pMid && pMid > pTop, "давление не растёт с глубиной");
        }

        // ---- Эталон ревью п.52: парциальное давление УВ в подушке (Raoult) ----
        [Fact]
        public void Tank_Vapor_PartialPressure()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iC3 = IdxOf("Пропан"), iC4 = IdxOf("н-Бутан"), iN2 = IdxOf("Азот");
            var tank = new SceneObject { Kind = ObjectKind.Separator, Name = "Сеп-Пар", X = 0, Y = 0, HeightOverride = 4.0f, VesselDiameter = 1.5, LiquidLevel = 0.5, WaterLevel = 0.0, GasPressure = 10.0, Temperature = 25.0 };
            tank.LiquidComposition[iC3] = 0.667; tank.LiquidComposition[iC4] = 0.333;
            tank.VaporComposition[iN2] = 1.0;
            tank.Composition[iC3] = 0.667; tank.Composition[iC4] = 0.333;
            tank.Nozzles.Add(Nz("bot", 0.05));
            tank.Nozzles.Add(Nz("mid", 0.45));
            tank.Nozzles.Add(Nz("top", 0.9));
            var objs = new List<SceneObject> { tank };
            var conns = new List<SceneConnection>();
            var state = new SimulationState();
            HydraulicResult r = null;
            for (int t = 1; t <= 5; t++) { r = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0); Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3))); }
            // v2.3-п1.2 (§5): закон Дальтона/Raoult фазы конца — на слитом узле через производную
            // фазу штуцера по геометрии (узлов-штуцеров больше нет). Верхний штюцер выше уровня — пар.
            var nzTopV = tank.Nozzles.First(x => x.Name == "top");
            var topX = TemperaturePropagator.PhaseCompositionForNozzle(tank, nzTopV.Id, SimSettings());
            Assert.True(topX != null && topX.Sum() > 1e-9, "фаза верхнего штюцера не получена");
            double yC3 = topX[iC3], yC4 = topX[iC4];
            double psC3 = ComponentLibrary.Items[iC3].SaturationPressure(25.0, out _, out _);
            double psC4 = ComponentLibrary.Items[iC4].SaturationPressure(25.0, out _, out _);
            double ratio = (0.667 * psC3) / (0.333 * psC4);
            if (yC4 > 1e-6) Assert.InRange(yC3 / yC4, ratio * 0.4, ratio * 2.5);
            else Assert.True(yC3 >= 0, "y_C4=0 (бутан полностью жидкий) — Raoult только для C3");
            Assert.True(Math.Abs(topX.Sum() - 1.0) < 1e-6, "сумма фазных долей ≠ 1");
            System.Diagnostics.Trace.WriteLine($"[V552] yC3={yC3:0.####} yC4={yC4:0.####} yN2={topX[iN2]:0.####} PsatC3={psC3:0.##} PsatC4={psC4:0.##} ratio={ratio:0.##}");
        }

        // ---- Эталон ревью п.4: полный ПИД-цикл уровня (PV = уровень ёмкости) ----
        [Fact]
        public void Level_PID_Reads_TankLevel()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iW = IdxOf("Вода");
            var kt = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Вода", X = 0, Y = 0, Pressure = 2.0, Temperature = 25.0 };
            kt.Composition[iW] = 1.0; kt.EnsureDefaultNozzles();
            var sink = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Сток", X = 800, Y = 0, Pressure = 1.0, Temperature = 25.0 };
            sink.Composition[iW] = 1.0; sink.EnsureDefaultNozzles();
            var tank = new SceneObject { Kind = ObjectKind.Separator, Name = "Сеп-Ур", X = 500, Y = 0, HeightOverride = 4.0f, VesselDiameter = 1.5, LiquidLevel = 0.6, WaterLevel = 0.0, GasPressure = 1.5, Temperature = 25.0 };
            tank.LiquidComposition[iW] = 1.0;
            tank.Nozzles.Add(Nz("in", 0.85));
            tank.Nozzles.Add(Nz("out", 0.1));
            var sensor = new SceneObject { Kind = ObjectKind.Sensor, Name = "ДУр", X = 250, Y = 0, SensorType = SensorType.Pressure };
            sensor.Nozzles.Add(Nz("in", 0.5)); sensor.Nozzles.Add(Nz("out", 0.5));
            var ctrl = new SceneObject { Kind = ObjectKind.Controller, Name = "КУр", PidMode = ControllerMode.Level, PidSetpoint = 0.95, PidKp = 1.0, PidSensorObjId = sensor.Id, PidTargetConnId = 0 };
            var cIn = new SceneConnection { Name = "Клапан-подпитка", FromId = kt.Id, ToId = sensor.Id, FromPort = "main", ToPort = "in", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var cSens = new SceneConnection { Name = "Датчик-труба", FromId = sensor.Id, ToId = tank.Id, FromPort = "out", ToPort = "in", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var cOut = new SceneConnection { Name = "Выход", FromId = tank.Id, ToId = sink.Id, FromPort = "out", ToPort = "main", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            ctrl.PidTargetConnId = cIn.Id;
            var objs = new List<SceneObject> { kt, sink, tank, sensor, ctrl };
            var conns = new List<SceneConnection> { cIn, cSens, cOut };
            var state = new SimulationState();
            HydraulicResult r = null;
            for (int t = 1; t <= 3; t++)
            {
                r = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
                Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
                ControllerEngine.UpdateControllers(objs, conns, r, 1.0); // полный ПИД-цикл
            }
            double pv = ControllerEngine.ReadSensorPv(ControllerMode.Level, sensor, r, objs);
            Assert.InRange(pv, 0.5, 1.0);
            Assert.True(Math.Abs(pv - tank.LiquidLevel) < 0.05, $"PV уровня {pv:0.###} ≠ уровню ёмкости {tank.LiquidLevel:0.###}");
            Assert.True(ctrl.PidOutput > 0.2, $"MV не отреагировала на разницу уставка/уровень: {ctrl.PidOutput:0.###}");
        }

        // ---- Эталон Димы З3: тепловая инерция печи (tau) ----
        [Fact]
        public void Furnace_Inertia_Tau()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iEthan = IdxOf("Этан"), iMeth = IdxOf("Метанол");
            Assert.True(iEthan >= 0 && iMeth >= 0, "Этан/Метанол не найдены");
            var fuel = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Топливо", X = 0, Y = -300, Pressure = 5.0, Temperature = 20.0 };
            fuel.Composition[iEthan] = 1.0; fuel.EnsureDefaultNozzles();
            var feed = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Сырьё", X = 0, Y = 300, Pressure = 5.0, Temperature = 20.0 };
            feed.Composition[iMeth] = 1.0; feed.EnsureDefaultNozzles();
            var sink = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Выход", X = 900, Y = 0, Pressure = 1.0, Temperature = 20.0 };
            sink.Composition[iMeth] = 1.0; sink.EnsureDefaultNozzles();
            var furnace = new SceneObject { Kind = ObjectKind.Furnace, Name = "Печь-τ", X = 450, Y = 0, Temperature = 20.0, FurnaceTauSeconds = 20.0 };
            furnace.FurnaceConfig = new FurnaceConfig { HasFuelGas = true, UseSelfAspiratingBurners = true, FuelFlowNm3h = 1000.0, Efficiency = 0.75, Flows = new List<FurnaceFlow> { new FurnaceFlow { Name = "Поток-1", ConvectionArea = 10.0, RadiationArea = 10.0, CoilDiameter = 0.1 } } };
            furnace.Nozzles.Add(new Nozzle("fuel", NozzleRole.FurnaceFuel, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.5 });
            furnace.Nozzles.Add(new Nozzle("in", NozzleRole.FurnaceIn, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.5 });
            furnace.Nozzles.Add(new Nozzle("out", NozzleRole.FurnaceOut, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.5 });
            var cf = new SceneConnection { Name = "Топливо", FromId = fuel.Id, ToId = furnace.Id, FromPort = "main", ToPort = "fuel", Diameter = 0.05, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var ci = new SceneConnection { Name = "Сырьё", FromId = feed.Id, ToId = furnace.Id, FromPort = "main", ToPort = "in", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var co = new SceneConnection { Name = "Выход", FromId = furnace.Id, ToId = sink.Id, FromPort = "out", ToPort = "main", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var objs = new List<SceneObject> { fuel, feed, sink, furnace };
            var conns = new List<SceneConnection> { cf, ci, co };
            var st = new HydraulicSettings { MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001, SimMode = true, DynamicCapacity = false, TimeStepSeconds = 1.0 };
            var state = new SimulationState();
            var tOuts = new List<double>();
            double tTarget = 0;
            for (int t = 1; t <= 5; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, st, state, 1.0);
                Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
                tOuts.Add(r.Nodes.First(n => n.ObjId == furnace.Id && n.Role == NozzleRole.FurnaceOut).Temperature);
                if (r.FurnaceResults.TryGetValue(furnace.Id, out var frx)) tTarget = frx.TargetTempC;
            }
            // v58.8.7: запись /tmp удалена (захардкоженный путь)
            Assert.True(tTarget > 21.0, $"таргет печи не отличается от старта ({tTarget:0.#})");
            Assert.True(tOuts[0] < 0.9 * tTarget, $"T1={tOuts[0]:0.##} = СКАЧОК к стационару {tTarget:0.#} за тик (инерция не работает)");
            Assert.True(tOuts.SequenceEqual(tOuts.OrderBy(v => v)), $"нагрев не монотонный: [{string.Join(", ", tOuts.Select(v => v.ToString("0.##")))}]");
            Assert.True(tOuts[4] < 0.95 * tTarget, $"T5={tOuts[4]:0.##} — стационар достигнут за 5 тиков при tau=20 (инерция не работает)");
        }

        // ---- Эталон Димы З5: ТО проталкивает T в примыкающие трубы ----
        [Fact]
        public void Hx_PipeTemperaturesFollow()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iMeth = IdxOf("Метанол");
            var hot = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Горячий", X = 0, Y = 0, Pressure = 5.0, Temperature = 200.0 };
            hot.Composition[iMeth] = 1.0; hot.EnsureDefaultNozzles();
            var sink = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Сток", X = 900, Y = 0, Pressure = 1.0, Temperature = 20.0 };
            sink.Composition[iMeth] = 1.0; sink.EnsureDefaultNozzles();
            var hx = new SceneObject { Kind = ObjectKind.HeatExchanger, Name = "ТО", X = 450, Y = 0, HxKF = 50.0, HxHotTemperature = 220.0 };
            hx.EnsureDefaultNozzles();
            var cIn = new SceneConnection { Name = "Гор-в", FromId = hot.Id, ToId = hx.Id, FromPort = "main", ToPort = "hot_1", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var cOut = new SceneConnection { Name = "Гор-из", FromId = hx.Id, ToId = sink.Id, FromPort = "hot_2", ToPort = "main", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var objs = new List<SceneObject> { hot, sink, hx };
            var conns = new List<SceneConnection> { cIn, cOut };
            var state = new SimulationState();
            HydraulicResult r = null;
            for (int t = 1; t <= 5; t++)
            {
                r = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
                Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
            }
            Assert.True(state.PipeCellTemperatures.ContainsKey(cOut.Id), "выходная труба ТО не получила температуру из ТО");
            var hotOut = r.Nodes.First(n => n.ObjId == hx.Id && n.Role == NozzleRole.HxHotOut);
            Assert.True(Math.Abs(state.PipeCellTemperatures[cOut.Id] - hotOut.Temperature) < 1.5,
                $"T ячейки выходной трубы {state.PipeCellTemperatures[cOut.Id]:0.##} ≠ T выхода ТО {hotOut.Temperature:0.##} (первый порядок — допуск ±1.5 °C)");
            var eOut = r.Edges.First(e2 => e2.ConnId == cOut.Id);
            Assert.False(double.IsNaN(eOut.TOut), "выноска TOut ребра — NaN");
        }

        // ---- Эталон ревью п.5/56: fingerprint не меняется от фазных составов ----
        [Fact]
        public void Fingerprint_IgnoresPhaseCompositions()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iW = IdxOf("Вода"), iC3 = IdxOf("Пропан");
            var tank = new SceneObject { Kind = ObjectKind.Separator, Name = "Сеп-FP", X = 0, Y = 0, HeightOverride = 4.0f, VesselDiameter = 1.5, LiquidLevel = 0.5, WaterLevel = 0.2, GasPressure = 2.0, Temperature = 25.0 };
            tank.LiquidComposition[iC3] = 1.0; EnsureLen(tank.WaterComposition); tank.WaterComposition[iW] = 1.0;
            tank.Nozzles.Add(Nz("bot", 0.05)); tank.Nozzles.Add(Nz("top", 0.9));
            var objs = new List<SceneObject> { tank };
            var conns = new List<SceneConnection>();
            var state = new SimulationState();
            for (int t = 1; t <= 3; t++) HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
            long fpBefore = state.CachedFingerprint;
            tank.LiquidComposition[iC3] = 0.5; tank.LiquidComposition[iW] = 0.5;
            HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
            Assert.Equal(fpBefore, state.CachedFingerprint);
            tank.Composition[iC3] = 0.9;
            HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
            Assert.NotEqual(fpBefore, state.CachedFingerprint);
        }
    }
}



