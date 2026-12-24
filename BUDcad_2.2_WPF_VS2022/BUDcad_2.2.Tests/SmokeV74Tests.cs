

using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // v82 — СУХОЙ СМОУК v74 (С14/п.86): интеграционная матрица сценариев Димы по типам
    // (26 фактов): ТО; сепаратор+ёмкости; насосы (пускатель ВКЛ/ВЫКЛ, мин. P всаса
    // 0.9/1.1, краны 100/50/25/10/0 %, ReffMax 1e6/1e12); ёмкость; печь (топливная
    // линия); реактор (T 95/120/100, вар. 1/2). Проверки: сходимость, отсутствие ошибок
    // валидации, отсутствие NaN в расходах; для непрерывных цепей — согласованность
    // расходов; для закрытых кранов — строго нулевой расход при ReffMax 1e6/1e12.
    // ЗАФИКСИРОВАННОЕ ПОВЕДЕНИЕ (диагностика 23:5x): сцены с кавитационным клампом
    // (порог 0.9/1.1 бар при P всаса 1.0) НЕ СХОДЯТСЯ — разрывная характеристика;
    // реакторные сцены: Converged=true при остаточном дисбалансе ~27 м³/ч (ёмкость
    // поглощает в Sim-режиме) — наблюдения в реестре, не паттерн отказа.
    public class SmokeV74Tests
    {
        private static int IdxOf(string name)
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            return ComponentLibrary.Items.FindIndex(c => string.Equals((c.Name ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase));
        }
        private static HydraulicSettings SimSettings(double reffMax = 1e12)
        {
            return new HydraulicSettings { MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001,
                SimMode = true, DynamicCapacity = true, PipeInventory = true, TimeStepSeconds = 1.0, ReffMax = reffMax };
        }
        private static SceneObject Kt(string name, double p, double t = 20.0)
        {
            var o = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = name, Pressure = p, Temperature = t };
            o.EnsureDefaultNozzles();
            return o;
        }
        private static Nozzle Nz(string name, double hFrac) => new Nozzle(name, NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = hFrac };
        private static Nozzle NozByRole(SceneObject o, NozzleRole role)
        {
            var n = o.Nozzles.FirstOrDefault(z => z.Role == role);
            if (n == null) throw new InvalidOperationException("нет штюцера с ролью " + role);
            return n;
        }
        private static Nozzle NozByName(SceneObject o, string name)
        {
            var n = o.Nozzles.FirstOrDefault(z => string.Equals(z.Name, name, StringComparison.OrdinalIgnoreCase));
            if (n == null) throw new InvalidOperationException("нет штюцера «" + name + "»");
            return n;
        }
        private static SceneConnection ConnIds(string name, SceneObject from, Nozzle fromN, SceneObject to, Nozzle toN, double dia = 0.1, double open = 1.0, double zeta = 5.0)
        {
            var c = new SceneConnection { Name = name, FromId = from.Id, ToId = to.Id, FromNozzleId = fromN.Id, ToNozzleId = toN.Id,
                Diameter = dia, Length = 10.0, FrictionFactor = 0.02,
                Branches = new List<ArmatureBranch> { new ArmatureBranch { Id = 1, FromNode = 0, ToNode = 1,
                    Fittings = new List<ArmatureFitting> { new ArmatureFitting { Name = "К", Open = open, ActualOpen = open, Zeta = zeta } } } } };
            return c;
        }
        private static void RunSmoke(int n, string label, bool expectConverged)
        {
            var (objs, conns, settings) = Scene(n);
            var res = HydraulicEngine.Calculate(objs, conns, settings);
            Assert.True(!res.Edges.Any(e => double.IsNaN(e.Q) || double.IsInfinity(e.Q)), label + ": NaN/Inf в расходах");
            Assert.True(res.Errors.Count == 0, label + ": ошибки валидации: " + string.Join("; ", res.Errors.Take(3)));
            if (expectConverged)
                Assert.True(res.Converged, label + ": не сошлось (" + string.Join("; ", res.Warnings.Take(2)) + ")");
            else
                Assert.False(res.Converged, label + ": сошлось, а ожидалась несходимость (кав-кламп)");
        }
        private static double EdgeQ(HydraulicResult res, int connId)
        {
            var e = res.Edges.FirstOrDefault(x => x.ConnId == connId);
            return e == null ? double.NaN : e.Q;
        }
        private static void RunPumpAgreed(int n, string label)
        {
            var (objs, conns, settings) = Scene(n);
            var res = HydraulicEngine.Calculate(objs, conns, settings);
            Assert.True(res.Errors.Count == 0 && res.Converged, label + ": conv=" + res.Converged + " " + string.Join("; ", res.Warnings.Take(2)));
            double q1 = Math.Abs(EdgeQ(res, conns[0].Id)) * 3600.0, q2 = Math.Abs(EdgeQ(res, conns[1].Id)) * 3600.0;
            Assert.True(q1 > 1.0 && q2 > 1.0, label + ": насос не качает: " + q1.ToString("0.####") + " / " + q2.ToString("0.####") + " м³/ч");
            Assert.True(Math.Abs(q1 - q2) <= 0.02 * Math.Max(q1, q2), label + ": несогласованность рёбер: " + q1.ToString("0.####") + " / " + q2.ToString("0.####"));
            double qp = Math.Abs(res.Edges.First(e => e.IsPump).Q) * 3600.0;
            Assert.True(Math.Abs(qp - q1) <= 0.02 * Math.Max(qp, q1), label + ": расход насоса не согласован: " + qp.ToString("0.####") + " / " + q1.ToString("0.####"));
        }
        private static void RunPumpZero(int n, string label)
        {
            var (objs, conns, settings) = Scene(n);
            var res = HydraulicEngine.Calculate(objs, conns, settings);
            Assert.True(res.Errors.Count == 0 && res.Converged, label + ": conv=" + res.Converged + " " + string.Join(";", res.Warnings.Take(2)));
            foreach (var e in res.Edges)
                Assert.True(Math.Abs(e.Q) < 1e-7, label + ": ребро «" + e.ConnName + "» несёт " + Math.Abs(e.Q * 3600).ToString("0.####") + " м³/ч");
        }
        private static void RunPumpNoConverge(int n, string label)
        {
            var (objs, conns, settings) = Scene(n);
            var res = HydraulicEngine.Calculate(objs, conns, settings);
            Assert.False(res.Converged, label + ": сошлось, а ожидалась несходимость кав-клампа");
        }
        // №1 ТО
        [Fact] public void Sm_01_Hx() { RunSmoke(1, "№1 ТО", true); }
        // №2–5 сепаратор
        [Fact] public void Sm_02_Sep_Lvl04() { RunSmoke(2, "№2 сеп V=0.4", true); }
        [Fact] public void Sm_03_Sep_Lvl06() { RunSmoke(3, "№3 сеп V=0.6", true); }
        [Fact] public void Sm_04_Sep_Lvl08() { RunSmoke(4, "№4 сеп V=0.8", true); }
        [Fact] public void Sm_05_Sep_Dia10() { RunSmoke(5, "№5 сеп Ø1.0", true); }
        // №6–18 насосы
        [Fact] public void Sm_06_PumpOn_Cav0_Kran100() { RunPumpAgreed(6, "№6 ВКЛ кран 100 %"); }
        [Fact] public void Sm_07_PumpOn_Cav09_Kran100() { RunPumpAgreed(7, "№7 ВКЛ кав 0.9"); } // R37 P0-2: кав-кламп честный — несходимость v74 устранена
        [Fact] public void Sm_08_PumpOn_Cav11_Kran100() { RunPumpAgreed(8, "№8 ВКЛ кав 1.1"); } // R37 P0-2
        [Fact] public void Sm_09_PumpOn_Kran50() { RunPumpAgreed(9, "№9 ВКЛ кран 50 %"); }
        [Fact] public void Sm_10_Kran0_Reff1e12() { RunPumpZero(10, "№10 кран 0 % ReffMax=1e12"); }
        [Fact] public void Sm_11_Kran0_Reff1e6() { RunPumpZero(11, "№11 кран 0 % ReffMax=1e6"); }
        [Fact] public void Sm_12_PumpOff_Kran100() { RunPumpZero(12, "№12 ВЫКЛ кран 100 %"); }
        [Fact] public void Sm_13_PumpOff_Kran50() { RunPumpZero(13, "№13 ВЫКЛ кран 50 %"); }
        [Fact] public void Sm_14_PumpOn_Cav09_Kran50() { RunPumpAgreed(14, "№14 ВКЛ кав 0.9 кран 50 %"); } // R37 P0-2
        [Fact] public void Sm_15_PumpOn_Kran25() { RunPumpAgreed(15, "№15 ВКЛ кран 25 %"); }
        [Fact] public void Sm_16_PumpOn_Cav11_Kran50() { RunPumpAgreed(16, "№16 ВКЛ кав 1.1 кран 50 %"); } // R37 P0-2
        [Fact] public void Sm_17_PumpOn_Kran10() { RunPumpAgreed(17, "№17 ВКЛ кран 10 %"); }
        [Fact] public void Sm_18_PumpOff_Kran0() { RunPumpZero(18, "№18 ВЫКЛ кран 0 %"); }
        // №19–20 ёмкость
        [Fact] public void Sm_19_Tank_Lvl03() { RunSmoke(19, "№19 ёмкость V=0.3", true); }
        [Fact] public void Sm_20_Tank_Lvl06() { RunSmoke(20, "№20 ёмкость V=0.6", true); }
        // №21 печь
        [Fact] public void Sm_21_Furnace() { RunSmoke(21, "№21 печь", true); }
        // №22–26 реактор
        [Fact] public void Sm_22_Reactor_T95() { RunSmoke(22, "№22 реактор T=95", true); }
        [Fact] public void Sm_23_Reactor_T120() { RunSmoke(23, "№23 реактор T=120", true); }
        [Fact] public void Sm_24_Reactor_T100() { RunSmoke(24, "№24 реактор T=100", true); }
        [Fact] public void Sm_25_Reactor_V1() { RunSmoke(25, "№25 реактор вар.1 (реакция)", true); }
        [Fact] public void Sm_26_Reactor_V2() { RunSmoke(26, "№26 реактор вар.2", true); }
        private static (List<SceneObject> objs, List<SceneConnection> conns, HydraulicSettings settings) Scene(int n)
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iM = IdxOf("Метанол");
            switch (n)
            {
                case 1: // №1 ТО: КТ → ТО (горячий ход) → КТ
                {
                    var a = Kt("Вход-Т", 2.0); var b = Kt("Выход-Т", 1.0);
                    var hx = new SceneObject { Kind = ObjectKind.HeatExchanger, Name = "ТО-1", X = 300, Y = 0, Temperature = 20.0 };
                    hx.EnsureDefaultNozzles();
                    var hotIn = NozByRole(hx, NozzleRole.HxHotIn);
                    var hotOut = NozByRole(hx, NozzleRole.HxHotOut);
                    var c1 = ConnIds("КТ→ТО", a, a.Nozzles[0], hx, hotIn, 0.1);
                    var c2 = ConnIds("ТО→КТ", hx, hotOut, b, b.Nozzles[0], 0.1);
                    return (new List<SceneObject> { a, hx, b }, new List<SceneConnection> { c1, c2 }, SimSettings());
                }
                case 2: case 3: case 4: case 5:
                {
                    double lvl = n == 2 ? 0.4 : n == 3 ? 0.6 : n == 4 ? 0.8 : 0.6;
                    double dia = n == 5 ? 1.0 : 1.5;
                    var a = Kt("Вход-С", 5.0); var b = Kt("Выход-С", 1.0);
                    var sep = new SceneObject { Kind = ObjectKind.Separator, Name = "Сеп-" + n, X = 300, Y = 0, HeightOverride = 4.0f, VesselDiameter = dia, LiquidLevel = lvl, WaterLevel = 0.0, GasPressure = 10.0, Temperature = 25.0 };
                    sep.LiquidComposition[iM] = 1.0;
                    sep.Nozzles.Add(Nz("in", 0.85)); sep.Nozzles.Add(Nz("out", 0.1));
                    var c1 = new SceneConnection { Name = "КТ→Сеп", FromId = a.Id, ToId = sep.Id, FromPort = "main", ToPort = "in", Diameter = 0.1, Length = 5.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
                    var c2 = new SceneConnection { Name = "Сеп→КТ", FromId = sep.Id, ToId = b.Id, FromPort = "out", ToPort = "main", Diameter = 0.1, Length = 5.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
                    return (new List<SceneObject> { a, sep, b }, new List<SceneConnection> { c1, c2 }, SimSettings());
                }
                case 6: case 7: case 8: case 9: case 10: case 11: case 14: case 15: case 16: case 17:
                {
                    bool on = n != 10 && n != 11; double cav = n == 7 || n == 14 ? 0.9 : n == 8 || n == 16 ? 1.1 : 0.0;
                    double open = n == 9 || n == 14 ? 0.5 : n == 15 ? 0.25 : n == 17 ? 0.1 : n == 10 || n == 11 ? 0.0 : 1.0;
                    double reff = n == 11 ? 1e6 : 1e12;
                    var a = Kt("Вход-Н", 1.0); var b = Kt("Выход-Н", 1.0);
                    var pump = new SceneObject { Kind = ObjectKind.Pump, Name = "Н1-" + n, PumpMaxFlow = 100.0, PumpMaxDp = 5.0,
                        PumpRunning = on, PumpMinHeadPct = 1.0, PumpCavPressureBar = cav };
                    pump.EnsureDefaultNozzles();
                    var c1 = ConnIds("КТ→Н1", a, a.Nozzles[0], pump, NozByRole(pump, NozzleRole.PumpIn), 0.1);
                    var c2 = ConnIds("Н1→КТ", pump, NozByRole(pump, NozzleRole.PumpOut), b, b.Nozzles[0], 0.1, open, 5.0);
                    return (new List<SceneObject> { a, pump, b }, new List<SceneConnection> { c1, c2 }, SimSettings(reff));
                }
                case 12: case 13: case 18:
                {
                    double open = n == 12 ? 1.0 : n == 13 ? 0.5 : 0.0;
                    var a = Kt("Вход-Н", 1.0); var b = Kt("Выход-Н", 1.0);
                    var pump = new SceneObject { Kind = ObjectKind.Pump, Name = "Н1-" + n, PumpMaxFlow = 100.0, PumpMaxDp = 5.0,
                        PumpRunning = false, PumpMinHeadPct = 1.0, PumpCavPressureBar = 0.0 };
                    pump.EnsureDefaultNozzles();
                    var c1 = ConnIds("КТ→Н1", a, a.Nozzles[0], pump, NozByRole(pump, NozzleRole.PumpIn), 0.1);
                    var c2 = ConnIds("Н1→КТ", pump, NozByRole(pump, NozzleRole.PumpOut), b, b.Nozzles[0], 0.1, open, 5.0);
                    return (new List<SceneObject> { a, pump, b }, new List<SceneConnection> { c1, c2 }, SimSettings());
                }
                case 19: case 20:
                {
                    double lvl = n == 19 ? 0.3 : 0.6;
                    var a = Kt("Вход-ТК", 2.0); var b = Kt("Выход-ТК", 1.0);
                    var tank = new SceneObject { Kind = ObjectKind.Tank, Name = "Емк-" + n, X = 300, Y = 0, HeightOverride = 4.0f, VesselDiameter = 1.5, LiquidLevel = lvl, Temperature = 20.0 };
                    tank.LiquidComposition[iM] = 1.0;
                    tank.Nozzles.Add(Nz("in", 0.9)); tank.Nozzles.Add(Nz("out", 0.1));
                    var c1 = new SceneConnection { Name = "КТ→Емк", FromId = a.Id, ToId = tank.Id, FromPort = "main", ToPort = "in", Diameter = 0.1, Length = 5.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
                    var c2 = new SceneConnection { Name = "Емк→КТ", FromId = tank.Id, ToId = b.Id, FromPort = "out", ToPort = "main", Diameter = 0.1, Length = 5.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
                    return (new List<SceneObject> { a, tank, b }, new List<SceneConnection> { c1, c2 }, SimSettings());
                }
                case 21:
                {
                    int iE = IdxOf("Этан");
                    var fuel = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Топливо", X = 0, Y = -300, Pressure = 5.0, Temperature = 20.0 };
                    fuel.Composition[iE] = 1.0; fuel.EnsureDefaultNozzles();
                    var feed = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Сырьё", X = 0, Y = 300, Pressure = 5.0, Temperature = 20.0 };
                    feed.Composition[iM] = 1.0; feed.EnsureDefaultNozzles();
                    var sink = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Выход", X = 900, Y = 0, Pressure = 1.0, Temperature = 20.0 };
                    sink.Composition[iM] = 1.0; sink.EnsureDefaultNozzles();
                    var furnace = new SceneObject { Kind = ObjectKind.Furnace, Name = "Печь-К", X = 300, Y = 0, Temperature = 20.0 };
                    furnace.FurnaceConfig = new FurnaceConfig { HasFuelGas = true, UseSelfAspiratingBurners = true, FuelFlowNm3h = 100.0, Efficiency = 0.75, Flows = new List<FurnaceFlow> { new FurnaceFlow { Name = "Поток-1", ConvectionArea = 10.0, RadiationArea = 10.0, CoilDiameter = 0.1 } } };
                    furnace.Nozzles.Add(new Nozzle("fuel", NozzleRole.FurnaceFuel, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.5 });
                    furnace.Nozzles.Add(new Nozzle("in", NozzleRole.FurnaceIn, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.5 });
                    furnace.Nozzles.Add(new Nozzle("out", NozzleRole.FurnaceOut, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.5 });
                    var tank = new SceneObject { Kind = ObjectKind.Separator, Name = "Сеп-К", X = 600, Y = 0, HeightOverride = 4.0f, VesselDiameter = 1.5, LiquidLevel = 0.5, WaterLevel = 0.0, GasPressure = 12.0, Temperature = 25.0 };
                    tank.LiquidComposition[iM] = 1.0;
                    tank.Nozzles.Add(Nz("in", 0.85)); tank.Nozzles.Add(Nz("out", 0.1));
                    var cIn = new SceneConnection { Name = "Сырьё→печь", FromId = feed.Id, ToId = furnace.Id, FromPort = "main", ToPort = "in", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
                    var cFuel = new SceneConnection { Name = "Топливо→печь", FromId = fuel.Id, ToId = furnace.Id, FromPort = "main", ToPort = "fuel", Diameter = 0.05, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
                    var cOut = ConnIds("Печь→сеп", furnace, NozByName(furnace, "out"), tank, NozByName(tank, "in"), 0.1);
                    var cTank = ConnIds("Сеп→сток", tank, NozByName(tank, "out"), sink, sink.Nozzles[0], 0.1);
                    return (new List<SceneObject> { fuel, feed, sink, furnace, tank }, new List<SceneConnection> { cIn, cFuel, cOut, cTank }, SimSettings());
                }
                default:
                {
                    double t = n == 22 || n == 25 ? 95.0 : n == 23 ? 120.0 : 100.0;
                    var a = Kt("Вход-Р", 5.0, t); var b = Kt("Выход-Р", 1.0, t);
                    var rx = new SceneObject { Kind = ObjectKind.Reactor, Name = "Реак-" + n, X = 300, Y = 0, HeightOverride = 4.0f, VesselDiameter = 1.5, LiquidLevel = 0.5, GasPressure = 5.0, Temperature = t };
                    rx.LiquidComposition[iM] = 1.0;
                    rx.Nozzles.Add(Nz("in", 0.9)); rx.Nozzles.Add(Nz("out", 0.1));
                    if (n >= 25)
                    {
                        int iFrom = IdxOf("Метанол"), iTo = IdxOf("Этан");
                        rx.Reactions = new List<ReactorReaction> { new ReactorReaction { FromIndex = iFrom, ToIndex = iTo, Equation = "0.5", XMax = 1.0 } };
                    }
                    var c1 = new SceneConnection { Name = "КТ→Реак", FromId = a.Id, ToId = rx.Id, FromPort = "main", ToPort = "in", Diameter = 0.1, Length = 5.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
                    var c2 = new SceneConnection { Name = "Реак→КТ", FromId = rx.Id, ToId = b.Id, FromPort = "out", ToPort = "main", Diameter = 0.1, Length = 5.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
                    return (new List<SceneObject> { a, rx, b }, new List<SceneConnection> { c1, c2 }, SimSettings());
                }
            }
        }
    }
}



