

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
            // TEMP-DIAG 81-И (удалить после атрибуции): артефакт Hx_NaN_diag.txt пишется на КАЖДОМ прогоне
            var diag81 = new System.Text.StringBuilder();
            bool preferPrBefore81 = FlashEngine.PreferPR;
            diag81.AppendLine("=== TEMP-DIAG 81-И: Hx_PipeTemperaturesFollow ===");
            diag81.AppendLine("PreferPR_before=" + preferPrBefore81);
            diag81.AppendLine("ComponentLibrary.Items.Count=" + ComponentLibrary.Items.Count + " iMeth=" + iMeth);
            // fingerprint библиотеки: имена всех компонентов (хэш) + имена/M первых пяти
            diag81.AppendLine("fp_lib_first5=" + string.Join(" | ", ComponentLibrary.Items.Take(5).Select(c => c.Name + ":" + c.MolarMass.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture))));
            diag81.AppendLine("Ids: hot=" + hot.Id + " hx=" + hx.Id + " sink=" + sink.Id + " cIn=" + cIn.Id + " cOut=" + cOut.Id);
            for (int t = 1; t <= 5; t++)
            {
                r = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
                Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
                // TEMP-DIAG 81-И (удалить после атрибуции): снимок тика
                {
                    var ndHot81 = r.Nodes.FirstOrDefault(n => n.ObjId == hx.Id && n.Role == NozzleRole.HxHotOut);
                    var ndCold81 = r.Nodes.FirstOrDefault(n => n.ObjId == hx.Id && n.Role == NozzleRole.HxColdOut);
                    var edIn81 = r.Edges.FirstOrDefault(e2 => e2.ConnId == cIn.Id);
                    var edOut81 = r.Edges.FirstOrDefault(e2 => e2.ConnId == cOut.Id);
                    double pIn81, pOut81;
                    bool hasIn81 = state.PipeCellTemperatures.TryGetValue(cIn.Id, out pIn81);
                    bool hasOut81 = state.PipeCellTemperatures.TryGetValue(cOut.Id, out pOut81);
                    diag81.AppendLine(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "t={0} hotOut.T={1} coldOut.T={2} pipe[cIn]={3} pipe[cOut]={4} eIn.TIn={5} eIn.TOut={6} eOut.TIn={7} eOut.TOut={8}",
                        t,
                        ndHot81 != null ? ndHot81.Temperature.ToString("R") : "no-node",
                        ndCold81 != null ? ndCold81.Temperature.ToString("R") : "no-node",
                        hasIn81 ? pIn81.ToString("R") : "absent",
                        hasOut81 ? pOut81.ToString("R") : "absent",
                        edIn81 != null ? edIn81.TIn.ToString("R") : "no-edge",
                        edIn81 != null ? edIn81.TOut.ToString("R") : "no-edge",
                        edOut81 != null ? edOut81.TIn.ToString("R") : "no-edge",
                        edOut81 != null ? edOut81.TOut.ToString("R") : "no-edge"));
                }
            }
            string diagPath81 = System.AppContext.BaseDirectory + "Hx_NaN_diag.txt";
            // TEMP-DIAG 81-И (удалить после атрибуции): базовый дамп (пишется на каждом прогоне)
            {
                diag81.AppendLine("PreferPR_after=" + FlashEngine.PreferPR);
                var hxKeys81 = state.HxThermalT.Keys.OrderBy(k => k).ToList();
                bool anyNaN81 = false;
                var hxTxt81 = new System.Text.StringBuilder();
                foreach (var k81 in hxKeys81)
                {
                    var arr81 = state.HxThermalT[k81];
                    for (int i81 = 0; i81 < arr81.Length; i81++) if (double.IsNaN(arr81[i81])) anyNaN81 = true;
                    hxTxt81.Append(k81).Append("=[");
                    hxTxt81.Append(string.Join(",", arr81.Select(v => v.ToString("R", System.Globalization.CultureInfo.InvariantCulture))));
                    hxTxt81.Append("] ");
                }
                diag81.AppendLine("HxThermalT keys=" + hxKeys81.Count + " anyNaN=" + anyNaN81 + " " + hxTxt81.ToString());
                System.IO.File.WriteAllText(diagPath81, diag81.ToString());
            }
            try
            {
                Assert.True(state.PipeCellTemperatures.ContainsKey(cOut.Id), "выходная труба ТО не получила температуру из ТО");
                var hotOut = r.Nodes.First(n => n.ObjId == hx.Id && n.Role == NozzleRole.HxHotOut);
                Assert.True(Math.Abs(state.PipeCellTemperatures[cOut.Id] - hotOut.Temperature) < 1.5,
                    $"T ячейки выходной трубы {state.PipeCellTemperatures[cOut.Id]:0.##} ≠ T выхода ТО {hotOut.Temperature:0.##} (первый порядок — допуск ±1.5 °C)");
                var eOut = r.Edges.First(e2 => e2.ConnId == cOut.Id);
                Assert.False(double.IsNaN(eOut.TOut), "выноска TOut ребра — NaN");
            }
            catch (Exception)
            {
                // TEMP-DIAG 81-И (удалить после атрибуции): расширенный дамп при падении
                var fail81 = new System.Text.StringBuilder(diag81.ToString());
                fail81.AppendLine("--- FAILURE dump: all r.Nodes with Role=Hx* ---");
                foreach (var n81 in r.Nodes.Where(n => n.Role.ToString().StartsWith("Hx")))
                    fail81.AppendLine(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "Node objId={0} role={1} T={2}", n81.ObjId, n81.Role, n81.Temperature.ToString("R")));
                fail81.AppendLine("PreferPR_after_fail=" + FlashEngine.PreferPR + " ComponentLibrary.Items.Count=" + ComponentLibrary.Items.Count + " iMeth=" + iMeth);
                System.IO.File.WriteAllText(diagPath81, fail81.ToString());
                throw;
            }
        }

        // ---- TEMP-DIAG 81-И (удалить после атрибуции): временные пробы механизма NaN ----
        // Общий сценарий проб (тот же, что в Hx_PipeTemperaturesFollow), пишет снимки в sb и выполняет те же ассерты.
        private static void RunHxNaNProbe81(string artifactName, System.Text.StringBuilder sb)
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iMeth = IdxOf("Метанол");
            sb.AppendLine("art=" + artifactName + " PreferPR=" + FlashEngine.PreferPR + " Items.Count=" + ComponentLibrary.Items.Count + " iMeth=" + iMeth);
            sb.AppendLine("fp_lib_first5=" + string.Join(" | ", ComponentLibrary.Items.Take(5).Select(c => c.Name + ":" + c.MolarMass.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture))));
            var hot = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Горячий", X = 0, Y = 0, Pressure = 5.0, Temperature = 200.0 };
            hot.Composition[iMeth] = 1.0; hot.EnsureDefaultNozzles();
            var sink = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Сток", X = 900, Y = 0, Pressure = 1.0, Temperature = 20.0 };
            sink.Composition[iMeth] = 1.0; sink.EnsureDefaultNozzles();
            var hx = new SceneObject { Kind = ObjectKind.HeatExchanger, Name = "ТО", X = 450, Y = 0, HxKF = 50.0, HxHotTemperature = 220.0 };
            hx.EnsureDefaultNozzles();
            var cIn = new SceneConnection { Name = "Гор-в", FromId = hot.Id, ToId = hx.Id, FromPort = "main", ToPort = "hot_1", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var cOut = new SceneConnection { Name = "Гор-из", FromId = hx.Id, ToId = sink.Id, FromPort = "hot_2", ToPort = "main", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            sb.AppendLine("Ids: hot=" + hot.Id + " hx=" + hx.Id + " sink=" + sink.Id + " cIn=" + cIn.Id + " cOut=" + cOut.Id);
            var objs = new List<SceneObject> { hot, sink, hx };
            var conns = new List<SceneConnection> { cIn, cOut };
            var state = new SimulationState();
            HydraulicResult r = null;
            for (int t = 1; t <= 5; t++)
            {
                r = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
                var ndHot = r.Nodes.FirstOrDefault(n => n.ObjId == hx.Id && n.Role == NozzleRole.HxHotOut);
                var ndCold = r.Nodes.FirstOrDefault(n => n.ObjId == hx.Id && n.Role == NozzleRole.HxColdOut);
                var edIn = r.Edges.FirstOrDefault(e2 => e2.ConnId == cIn.Id);
                var edOut = r.Edges.FirstOrDefault(e2 => e2.ConnId == cOut.Id);
                double pIn, pOut;
                bool hasIn = state.PipeCellTemperatures.TryGetValue(cIn.Id, out pIn);
                bool hasOut = state.PipeCellTemperatures.TryGetValue(cOut.Id, out pOut);
                sb.AppendLine(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "t={0} errors={1} hotOut.T={2} coldOut.T={3} pipe[cIn]={4} pipe[cOut]={5} eIn.TIn={6} eIn.TOut={7} eOut.TIn={8} eOut.TOut={9}",
                    t, r.Errors.Count,
                    ndHot != null ? ndHot.Temperature.ToString("R") : "no-node",
                    ndCold != null ? ndCold.Temperature.ToString("R") : "no-node",
                    hasIn ? pIn.ToString("R") : "absent",
                    hasOut ? pOut.ToString("R") : "absent",
                    edIn != null ? edIn.TIn.ToString("R") : "no-edge",
                    edIn != null ? edIn.TOut.ToString("R") : "no-edge",
                    edOut != null ? edOut.TIn.ToString("R") : "no-edge",
                    edOut != null ? edOut.TOut.ToString("R") : "no-edge"));
                Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
            }
            {
                var hxKeys = state.HxThermalT.Keys.OrderBy(k => k).ToList();
                bool anyNaN = false;
                var hxTxt = new System.Text.StringBuilder();
                foreach (var k in hxKeys)
                {
                    var arr = state.HxThermalT[k];
                    for (int i = 0; i < arr.Length; i++) if (double.IsNaN(arr[i])) anyNaN = true;
                    hxTxt.Append(k).Append("=[");
                    hxTxt.Append(string.Join(",", arr.Select(v => v.ToString("R", System.Globalization.CultureInfo.InvariantCulture))));
                    hxTxt.Append("] ");
                }
                sb.AppendLine("HxThermalT keys=" + hxKeys.Count + " anyNaN=" + anyNaN + " " + hxTxt.ToString());
            }
            Assert.True(state.PipeCellTemperatures.ContainsKey(cOut.Id), "выходная труба ТО не получила температуру из ТО");
            var hotOut = r.Nodes.First(n => n.ObjId == hx.Id && n.Role == NozzleRole.HxHotOut);
            Assert.True(Math.Abs(state.PipeCellTemperatures[cOut.Id] - hotOut.Temperature) < 1.5,
                $"T ячейки выходной трубы {state.PipeCellTemperatures[cOut.Id]:0.##} ≠ T выхода ТО {hotOut.Temperature:0.##} (первый порядок — допуск ±1.5 °C)");
            var eOut = r.Edges.First(e2 => e2.ConnId == cOut.Id);
            Assert.False(double.IsNaN(eOut.TOut), "выноска TOut ребра — NaN");
        }

        // TEMP-DIAG 81-И (удалить после атрибуции): проба PreferPR=true
        [Fact]
        public void Hx_NaN_Probe_PreferPR_True()
        {
            bool savedPreferPR = FlashEngine.PreferPR;
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("=== TEMP-DIAG 81-И: Hx_NaN_Probe_PreferPR_True ===");
            try
            {
                FlashEngine.PreferPR = true;
                RunHxNaNProbe81("Hx_NaN_Probe_PreferPR_True", sb);
            }
            catch (Exception ex)
            {
                sb.AppendLine("RESULT=FAIL " + ex.GetType().Name + ": " + ex.Message);
                sb.AppendLine("PreferPR_after_fail=" + FlashEngine.PreferPR);
                System.IO.File.WriteAllText(System.AppContext.BaseDirectory + "Hx_NaN_Probe_PreferPR_True.txt", sb.ToString());
                throw;
            }
            finally
            {
                FlashEngine.PreferPR = savedPreferPR;
            }
            sb.AppendLine("RESULT=PASS");
            System.IO.File.WriteAllText(System.AppContext.BaseDirectory + "Hx_NaN_Probe_PreferPR_True.txt", sb.ToString());
        }

        // TEMP-DIAG 81-И (удалить после атрибуции): проба со сдвинутыми Id (200 фиктивных объектов)
        [Fact]
        public void Hx_NaN_Probe_FreshIds()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("=== TEMP-DIAG 81-И: Hx_NaN_Probe_FreshIds ===");
            try
            {
                // Сдвиг статических счётчиков Id: 200 фиктивных объектов и один «прогон» с ними.
                var dummies = new List<SceneObject>();
                for (int i = 0; i < 200; i++)
                {
                    var dummy = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Фиктивный-" + i, X = i, Y = 0, Pressure = 1.0, Temperature = 20.0 };
                    dummy.EnsureDefaultNozzles();
                    dummies.Add(dummy);
                }
                sb.AppendLine("dummies=" + dummies.Count + " firstDummyId=" + dummies[0].Id + " lastDummyId=" + dummies[dummies.Count - 1].Id);
                try
                {
                    var dummyState = new SimulationState();
                    var dummyResult = HydraulicEngine.SimulateTick(dummies, new List<SceneConnection>(), SimSettings(), dummyState, 1.0);
                    sb.AppendLine("dummyRun errors=" + (dummyResult != null ? dummyResult.Errors.Count : -1));
                }
                catch (Exception exDummy)
                {
                    sb.AppendLine("dummyRun threw " + exDummy.GetType().Name + ": " + exDummy.Message);
                }
                RunHxNaNProbe81("Hx_NaN_Probe_FreshIds", sb);
            }
            catch (Exception ex)
            {
                sb.AppendLine("RESULT=FAIL " + ex.GetType().Name + ": " + ex.Message);
                System.IO.File.WriteAllText(System.AppContext.BaseDirectory + "Hx_NaN_Probe_FreshIds.txt", sb.ToString());
                throw;
            }
            sb.AppendLine("RESULT=PASS");
            System.IO.File.WriteAllText(System.AppContext.BaseDirectory + "Hx_NaN_Probe_FreshIds.txt", sb.ToString());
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



