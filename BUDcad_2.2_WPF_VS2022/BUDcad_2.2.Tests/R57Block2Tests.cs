

// R57 (ТЗ «Нерешённые пункты доработки», Блок 2): приёмочные эталоны и проверки правок r57.
//  • R57-A/R57-B: эталон теплообменника для ПРОТИВОТОКА и ПРЯМОТОКА при неравных
//    теплоёмкостях потоков (CP_гор ≠ CP_хол) — аналитика ε-NTU против KF·LMTD движка;
//  • R57-C: физическая метрика дисбаланса ImbalanceRel = |Σвх − Σвых − dV/dt| / max(1, Σ|q|)
//    с обязательным ёмкостным членом (HydraulicNode.CapSinkM3h);
//  • R57-D: агрегатор событий перелива OverflowAgg (≤1 сообщения на 60 подряд-тиков);
//  • R57-E: тепловая инерция ТО (первый порядок, τ объекта; τ=0 — мгновенно).
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class R57Block2Tests
    {
        private static HydraulicSettings S() => new HydraulicSettings
        {
            MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001,
            SimMode = true, DynamicCapacity = true, TimeStepSeconds = 1.0
        };
        private static int IdxOf(string n)
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            return ComponentLibrary.Items.FindIndex(c => string.Equals((c.Name ?? "").Trim(), n, StringComparison.OrdinalIgnoreCase));
        }
        private static SceneObject Kt(string name, double p, double t, int idx, double d = 0.1)
        {
            var o = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = name, X = 0, Y = 0, Pressure = p, Temperature = t };
            o.Composition[idx] = 1.0; o.EnsureDefaultNozzles(); return o;
        }

        // Сцена ТО с заведомо НЕРАВНЫМИ теплоёмкостями потоков: одна среда (вода), разные
        // диаметры сторон → разные расходы → CP_гор ≠ CP_хол (C = ṁ·cp). reverseCold=true —
        // вход холодного контура через выходной порт (прямоток, семантика w15), false — противоток.
        private static (HydraulicResult res, List<SceneObject> objs) BuildHx(bool reverseCold, double kf, double hxTau = 0.0, double dHot = 0.1, double dCold = 0.1)
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iw = IdxOf("Вода");
            int it = IdxOf("Толуол");
            Assert.True(iw >= 0 && it >= 0, "компоненты «Вода»/«Толуол» не найдены");
            var ktHot = Kt("КТ-Гор", 5.0, 100.0, iw);   // горячий источник — вода 100 °C
            var ktHotOut = Kt("КТ-ГорСток", 1.0, 40.0, iw);
            var ktCold = Kt("КТ-Хол", 3.0, 20.0, iw);    // холодный источник — вода 20 °C (другой расход)
            var ktColdOut = Kt("КТ-ХолСток", 1.0, 30.0, iw);
            var hx = new SceneObject { Kind = ObjectKind.HeatExchanger, Name = "ТО-R57", X = 200, Y = 50, Temperature = 20.0, HxKF = kf, HxThermalInertiaSeconds = hxTau };
            hx.EnsureDefaultNozzles();
            SceneConnection Pipe(string name, SceneObject from, string fPort, SceneObject to, string tPort, double d)
                => new SceneConnection { Name = name, FromId = from.Id, ToId = to.Id, FromPort = fPort, ToPort = tPort, Diameter = d, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var conns = new List<SceneConnection>
            {
                Pipe("Т-Гор-вх", ktHot, "main", hx, "hot_1", dHot),
                Pipe("Т-Гор-вых", hx, "hot_2", ktHotOut, "main", dHot),
                reverseCold
                    ? Pipe("Т-Хол-вх", ktCold, "main", hx, "cold_2", dCold)  // реверс: вход через cold_2 (выходной порт) → прямоток
                    : Pipe("Т-Хол-вх", ktCold, "main", hx, "cold_1", dCold),
                reverseCold
                    ? Pipe("Т-Хол-вых", hx, "cold_1", ktColdOut, "main", dCold)
                    : Pipe("Т-Хол-вых", hx, "cold_2", ktColdOut, "main", dCold),
            };
            var objs = new List<SceneObject> { ktHot, ktHotOut, ktCold, ktColdOut, hx };
            var state = new SimulationState();
            HydraulicResult r = null;
            for (int t = 1; t <= 12; t++) r = HydraulicEngine.SimulateTick(objs, conns, S(), state, 1.0);
            return (r, objs);
        }

        private static (double duty, double cHot, double cCold, double dTmax) Facts(HydraulicResult res, List<SceneObject> objs)
        {
            var hxId = objs.First(o => o.Kind == ObjectKind.HeatExchanger).Id;
            Assert.True(res.HxResults.TryGetValue(hxId, out var hx), "HxResult отсутствует: " + string.Join(";", res.HxSkipped.Values));
            double dTh = hx.THotIn - hx.THotOut;
            double dTc = hx.TColdOut - hx.TColdIn;
            Assert.True(dTh > 1.0 && dTc > 1.0, $"стороны не обмениваются: dTh={dTh:0.##}, dTc={dTc:0.##}");
            double cHot = hx.DutyW / dTh;
            double cCold = hx.DutyW / dTc;
            return (hx.DutyW, cHot, cCold, hx.THotIn - hx.TColdIn);
        }

        // ---------- R57-A: ПРОТИВОТОК, CP_гор ≠ CP_хол — аналитика ε-NTU ----------
        [Fact]
        public void R57_A_HxEtalon_CounterFlow_UnequalCp()
        {
            var (res, objs) = BuildHx(reverseCold: false, kf: 150000.0, dHot: 0.05, dCold: 0.12); // разные диаметры → CP различаются в разы
            var (duty, cHot, cCold, dTmax) = Facts(res, objs);
            Assert.True(Math.Abs(cHot - cCold) > 0.15 * Math.Max(cHot, cCold),
                $"сцена не даёт неравных теплоёмкостей: C_гор={cHot:0.#}, C_хол={cCold:0.#} Вт/К");
            double cMin = Math.Min(cHot, cCold), cMax = Math.Max(cHot, cCold);
            double cr = cMin / cMax, ntu = 150000.0 / cMin;
            // ε-NTU для противотока (аналитика, независимая от LMTD-бисекции движка)
            double eps = (1.0 - Math.Exp(-ntu * (1.0 - cr))) / (1.0 - cr * Math.Exp(-ntu * (1.0 - cr)));
            double dutyAnalytic = eps * cMin * dTmax;
            Assert.True(Math.Abs(duty - dutyAnalytic) <= 0.03 * dutyAnalytic,
                $"противоток CP≠: duty={duty:0.#} Вт против ε-NTU {dutyAnalytic:0.#} Вт (Cmin={cMin:0.#}, NTU={ntu:0.###}, ε={eps:0.###})");
        }

        // ---------- R57-B: ПРЯМОТОК, CP_гор ≠ CP_хол — аналитика ε-NTU ----------
        [Fact]
        public void R57_B_HxEtalon_ParallelFlow_UnequalCp()
        {
            var (res, objs) = BuildHx(reverseCold: true, kf: 150000.0, dHot: 0.05, dCold: 0.12);
            var (duty, cHot, cCold, dTmax) = Facts(res, objs);
            Assert.True(Math.Abs(cHot - cCold) > 0.15 * Math.Max(cHot, cCold),
                $"сцена не даёт неравных теплоёмкостей: C_гор={cHot:0.#}, C_хол={cCold:0.#} Вт/К");
            double cMin = Math.Min(cHot, cCold), cMax = Math.Max(cHot, cCold);
            double cr = cMin / cMax, ntu = 150000.0 / cMin;
            // ε-NTU для прямотока
            double eps = (1.0 - Math.Exp(-ntu * (1.0 + cr))) / (1.0 + cr);
            double dutyAnalytic = eps * cMin * dTmax;
            Assert.True(Math.Abs(duty - dutyAnalytic) <= 0.03 * dutyAnalytic,
                $"прямоток CP≠: duty={duty:0.#} Вт против ε-NTU {dutyAnalytic:0.#} Вт (Cmin={cMin:0.#}, NTU={ntu:0.###}, ε={eps:0.###})");
        }

        // ---------- R57-C: физическая метрика дисбаланса с ёмкостным членом ----------
        [Fact]
        public void R57_C_ImbalanceRelPhys_SeesCapacitiveSink()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iw = IdxOf("Вода");
            // Живая динамическая сцена: источник → сепаратор (ёмкостный член узлов) → сток.
            var src = Kt("КТ-57C-вх", 5.0, 25.0, iw);
            var sep = new SceneObject { Kind = ObjectKind.Separator, Name = "Сеп-57C", X = 300, Y = 0, HeightOverride = 4.0f, VesselDiameter = 1.5, LiquidLevel = 0.5, GasPressure = 1.5, Temperature = 25.0 };
            sep.Composition[iw] = 1.0; sep.LiquidComposition[iw] = 1.0;
            sep.EnsureDefaultNozzles();
            sep.Nozzles.Add(new Nozzle { Name = "in", Role = NozzleRole.Generic, PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.9 });
            sep.Nozzles.Add(new Nozzle { Name = "out", Role = NozzleRole.Generic, PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.1 });
            var dst = Kt("КТ-57C-вых", 1.0, 25.0, iw);
            var c1 = new SceneConnection { Name = "П-вх", FromId = src.Id, ToId = sep.Id, FromPort = "main", ToPort = "in", Diameter = 0.1, Length = 5.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var c2 = new SceneConnection { Name = "П-вых", FromId = sep.Id, ToId = dst.Id, FromPort = "out", ToPort = "main", Diameter = 0.05, Length = 5.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var objs = new List<SceneObject> { src, sep, dst };
            var conns = new List<SceneConnection> { c1, c2 };
            var st = new SimulationState();
            HydraulicResult r2 = null;
            for (int t = 1; t <= 3; t++) r2 = HydraulicEngine.SimulateTick(objs, conns, S(), st, 1.0);
            Assert.True(r2 != null && r2.Errors.Count == 0, "ошибки расчёта: " + string.Join("; ", r2?.Errors ?? new List<string>()));
            // (а) на живой динамике у узла-штюцера ёмкости есть сток C·dP/dt (метрика видит накопление)
            Assert.True(r2.Nodes.Any(n => Math.Abs(n.CapSinkM3h) > 1e-9),
                "CapSinkM3h везде 0 — ёмкостный сток не доходит до узлов (метрика снова слепа)");
            // (б) физическая метрика конечна и мала при честном решении (рёберный баланс = стоку)
            Assert.True(r2.MaxImbalanceRelPhys < 0.10,
                $"физ. дисбаланс при честном решении велик: {r2.MaxImbalanceRelPhys:0.###} (абс. {r2.MaxImbalancePhys:0.###} м³/ч)");
            // (в) в стационарном (статическом) расчёте ёмкостного стока нет — метрика вырождается в рёберную
            var rStat = HydraulicEngine.Calculate(objs, conns, new HydraulicSettings { SimMode = false });
            Assert.True(rStat.Nodes.All(n => Math.Abs(n.CapSinkM3h) < 1e-9), "в статике CapSinkM3h должен быть 0");
        }

        // ---------- R57-D: агрегатор событий перелива ----------
        [Fact]
        public void R57_D_OverflowAgg_OnePerWindow()
        {
            int fired = 0;
            for (int t = 1; t <= 200; t++)
            {
                var s = TemperaturePropagator.OverflowAgg.Report(990057, "Сеп-57D", 0.42, 0.031, t);
                if (s != null) { fired++; Assert.Contains("ПЕРЕЛИВ", s); Assert.Contains("донор-реестр", s); }
            }
            // 200 подряд-тиков → ровно 3 срабатывания (тик 60, 120, 180)
            Assert.Equal(3, fired);
            // пауза > 1 тика сбрасывает окно
            Assert.Null(TemperaturePropagator.OverflowAgg.Report(990057, "Сеп-57D", 0.42, 0.031, 500));
            int fired2 = 0;
            for (int t = 501; t <= 560; t++)
                if (TemperaturePropagator.OverflowAgg.Report(990057, "Сеп-57D", 0.42, 0.031, t) != null) fired2++;
            Assert.Equal(1, fired2);
        }

        // ---------- R57-E: тепловая инерция ТО (первый порядок) ----------
        [Fact]
        public void R57_E_HxThermalInertia_FirstOrder()
        {
            // Три режима на одной сцене (аппарат стартует ХОЛОДНЫМ, obj.Temperature = 20 °C):
            // τ=0 — мгновенный выход (75 °C после разгона); τ=1e6 — аппарат практически
            // не греется за 12 тиков; τ=120 — между ними. Монотонность по τ + первый порядок.
            var (res0, _) = BuildHx(reverseCold: false, kf: 4000.0, hxTau: 0.0, dHot: 0.02, dCold: 0.02);
            var (resM, _) = BuildHx(reverseCold: false, kf: 4000.0, hxTau: 120.0, dHot: 0.02, dCold: 0.02);
            var (resInf, _) = BuildHx(reverseCold: false, kf: 4000.0, hxTau: 1.0e6, dHot: 0.02, dCold: 0.02);
            var hx0 = res0.HxResults.Values.First();
            var hxM = resM.HxResults.Values.First();
            var hxInf = resInf.HxResults.Values.First();
            Assert.True(hx0.THotOut < 80.0 && hx0.THotOut > 30.0, $"сцена без перепада: THotOut(мгн)={hx0.THotOut:0.##}");
            // Холодный аппарат с большой τ держит выход у стартовой температуры (20 °C)
            Assert.True(hxInf.THotOut < 25.0, $"τ=1e6 с: аппарат должен остаться холодным, THotOut={hxInf.THotOut:0.##}");
            // Монотонность: выход растёт с уменьшением τ (инерция ослабляется)
            Assert.True(hxInf.THotOut < hxM.THotOut && hxM.THotOut < hx0.THotOut,
                $"монотонность по τ нарушена: τ=1e6 → {hxInf.THotOut:0.##}, τ=120 → {hxM.THotOut:0.##}, τ=0 → {hx0.THotOut:0.##}");
            // Холодная сторона симметрично: с инерцией греется медленнее
            Assert.True(hxM.TColdOut < hx0.TColdOut, $"холодная сторона: TColdOut(τ=120)={hxM.TColdOut:0.##} должен быть ниже мгновенного {hx0.TColdOut:0.##}");
            // Первый порядок по τ→∞: T(t) ≈ T_старт + (T_цель − T_старт)·t/τ — крошечный шаг к цели
            Assert.True(hxInf.TColdOut < 21.0, $"τ=1e6 с: холодная сторона у старта, TColdOut={hxInf.TColdOut:0.##}");
        }
    }
}



