
// ==============================================================================
// ПАКЕТ 65 — ПОСТОЯННЫЕ ЭТАЛОНЫ ПО ЗАКОНУ (Ж10: закон выписан в комментарии
// НЕЗАВИСИМО от формулы движка; A/B на дереве до правки обязателен — эталон ПАДАЛ).
//  Блок 1 (1.3): политропа компрессора — АБС-отношение + k по составу + вырожденные
//                 режимы (атмосферный/вакуумный всас, P_нагн=P_вс, монотонность).
//  Блок 2 (2.3): Xmax реактора — КУМУЛЯТИВНЫЙ предел конверсии.
//  Блок 3 (3.2): UA трубы — профиль остывания по ячейкам R35.
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class Paket65Tests
    {
        private static HydraulicSettings St() => new HydraulicSettings
        {
            MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001,
            SimMode = true, DynamicCapacity = true, TimeStepSeconds = 1.0, AddNoise = false
        };

        private static int IdxOf(string name)
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int i = ComponentLibrary.Items.FindIndex(c => string.Equals((c.Name ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase));
            Assert.True(i >= 0, $"компонент «{name}» не найден в библиотеке");
            return i;
        }

        private static SceneObject Term(string name, double pBar, double tC, int comp)
        {
            var t = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = name, Pressure = pBar, Temperature = tC };
            t.Composition[comp] = 1.0;
            t.EnsureDefaultNozzles();
            return t;
        }

        private static SceneObject Machine(string name, ObjectKind kind, double maxFlow, double maxDp)
        {
            var p = new SceneObject { Kind = kind, Name = name, PumpRunning = true, PumpDutyPercent = 100, PumpMaxFlow = maxFlow, PumpMaxDp = maxDp, Temperature = 20.0 };
            p.Nozzles.Add(new Nozzle("in", NozzleRole.PumpIn, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.5 });
            p.Nozzles.Add(new Nozzle("out", NozzleRole.PumpOut, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.5 });
            return p;
        }

        private static SceneConnection Pipe(string name, SceneObject from, string fromPort, SceneObject to, string toPort, double d, double len)
            => new SceneConnection { Name = name, FromId = from.Id, ToId = to.Id, FromPort = fromPort, ToPort = toPort, Diameter = d, Length = len, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };

        private static void Art(string file, string text)
        { try { File.WriteAllText(Path.Combine(AppContext.BaseDirectory, file), text); } catch { } }

        // ================== БЛОК 1.3: ЭТАЛОН ПОЛИТРОПЫ ПО ЗАКОНУ ==================
        // ЗАКОН (Ж10, выписан НЕЗАВИСИМО в ПАКЕТЕ 65 §1, НЕ из кода движка):
        //   P1абс = P_вс + P_атм;  P2абс = P_нагн + P_атм;  P_атм = 1.01325 бар
        //   ratio = P2абс / P1абс;  T2s = T1·ratio^((k−1)/k);  T2 = T1 + (T2s − T1)/η
        //   k = Cp/Cv смеси на всасе (этан: Cv = Cp − R/M → k ≈ 1.19; НЕ константа 1.3)
        // Сцена: этан 100 %, P_вс=1 бар изб, T=20 °C, P_нагн=3 бар изб, η=0.75.
        // Ожидание: T2 = 65.51 °C ± 0.5 — допуск из k-источника: библиотека CpVap(этан)=1.75
        // → k = 1.1881 против справочного k_этана 1.19 → ΔT2 = 0.43 °C < 0.5 (движок
        // детерминирован, AddNoise=false — случайного шума нет, весь разброс — Cp библиотеки).
        // A/B: на дереве ДО правки ПАКЕТА 65 эталон ПАДАЛ — T2(факт старой реализации,
        // ИЗБ-ratio + k=1.3) = 132.81 °C, |132.81 − 65.51| = 67.3 > 0.5 (зафиксировано).
        private sealed class CompRun
        {
            public double PIn, POut, TIn, TOut; public int WarnCount;
        }

        private static CompRun RunCompScene(int comp, double srcP, double sinkP, bool pumpOn, int ticks = 40)
        {
            var src = Term("Всас-65", srcP, 20.0, comp);
            var sink = Term("Нагн-65", sinkP, 20.0, comp);
            var cmp = Machine("К-65", ObjectKind.Compressor, 500.0, 5.0);
            cmp.PumpRunning = pumpOn;
            var c1 = Pipe("Всас-К-65", src, "main", cmp, "in", 0.15, 5.0);
            var c2 = Pipe("Нагн-К-65", cmp, "out", sink, "main", 0.15, 5.0);
            var objs = new List<SceneObject> { src, cmp, sink };
            var conns = new List<SceneConnection> { c1, c2 };
            var state = new SimulationState();
            var rr = new CompRun();
            for (int t = 1; t <= ticks; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, St(), state, 1.0);
                Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
                var nIn = r.Nodes.FirstOrDefault(n => n.ObjId == cmp.Id && n.Role == NozzleRole.PumpIn);
                var nOut = r.Nodes.FirstOrDefault(n => n.ObjId == cmp.Id && n.Role == NozzleRole.PumpOut);
                if (nIn != null && nOut != null)
                {
                    rr.PIn = nIn.Pressure; rr.POut = nOut.Pressure;
                    rr.TIn = double.IsNaN(nIn.Temperature) ? 20.0 : nIn.Temperature;
                    if (!double.IsNaN(nOut.Temperature)) rr.TOut = nOut.Temperature;
                }
                rr.WarnCount = r.Warnings.Count;
            }
            return rr;
        }

        [Fact]
        public void B65_1_3_Compressor_LawEtalon_AbsRatio_KByComposition()
        {
            int iEt = IdxOf("Этан");
            var sb = new StringBuilder();
            sb.AppendLine("ПАКЕТ 65, Блок 1.3: ЭТАЛОН политропы компрессора ПО ЗАКОНУ (Ж10 — закон выписан независимо)");
            sb.AppendLine("ЗАКОН: P1абс=P_вс+P_атм; P2абс=P_нагн+P_атм; P_атм=1.01325; ratio=P2абс/P1абс; T2s=T1·ratio^((k−1)/k); T2=T1+(T2s−T1)/η; k=Cp/Cv смеси (этан ≈1.19)");
            sb.AppendLine("A/B: до правки ПАКЕТА 65 (ИЗБ-ratio + k=1.3) T2 = 132.81 °C → эталон ПАДАЛ (|132.81 − 65.51| = 67.3 > 0.5); после правки — проверка ниже");

            // (а) основная точка закона: этан 100 %, 1→3 бар изб, T=20 °C, η=0.75
            var a = RunCompScene(iEt, 1.0, 3.0, true);
            double cpLib = ComponentLibrary.Items[iEt].HeatCapacityMass(a.TIn);
            double mAvg = ComponentLibrary.Items[iEt].MolarMass;
            double kLaw = cpLib / (cpLib - 8.314 / mAvg);
            double ratioLaw = (a.POut + 1.01325) / (a.PIn + 1.01325);
            double tInK = a.TIn + 273.15;
            double t2LawC = tInK * Math.Pow(ratioLaw, (kLaw - 1.0) / kLaw) * 1.0; // T2s
            t2LawC = a.TIn + (t2LawC - tInK) / 0.75;                              // T2 = T1 + (T2s−T1)/η
            sb.AppendLine($"(а) P_вс={a.PIn:0.####} P_нагн={a.POut:0.####} бар (ИЗБ) | k={kLaw:0.####} (Cp={cpLib:0.####}, M={mAvg:0.##}) | ratio_абс={ratioLaw:0.####}");
            sb.AppendLine($"    T2(факт)={a.TOut:0.###} °C | T2(закон)={t2LawC:0.###} °C | ожидание 65.51 ± 0.5");
            Assert.True(Math.Abs(a.TOut - 65.51) <= 0.5,
                $"T2={a.TOut:0.###} °C против закона 65.51±0.5 (k по составу {kLaw:0.####}) — разошёлся");
            Assert.True(Math.Abs(a.TOut - t2LawC) <= 0.05,
                $"T2={a.TOut:0.###} °C против закона по измеренным P {t2LawC:0.###} °C (k={kLaw:0.####}) — механизм не совпал");

            // (б) атмосферный всас: P_вс = 0 изб → T2 конечен и > T1 (до правки: pIn<=0 — молча нет нагрева)
            var b = RunCompScene(iEt, 0.0, 3.0, true);
            sb.AppendLine($"(б) атм. всас P_вс={b.PIn:0.####} изб: T2={b.TOut:0.###} °C (T1={b.TIn:0.##}) — конечен, без NaN, нагрев есть");
            Assert.True(!double.IsNaN(b.TOut) && !double.IsInfinity(b.TOut), $"атм. всас: T2={b.TOut} — не конечен (структурный отказ старой формулы ratio=P/0)");
            Assert.True(b.TOut > b.TIn + 5.0, $"атм. всас: T2={b.TOut:0.###} °C ≤ T1={b.TIn:0.##} °C — нагрева нет");

            // (в) вакуумный всас: P_вс = −0.5 изб → T2 конечен, без NaN (до правки: ratio<0 → NaN ветка pIn<=0)
            //     ФАКТ: решатель не строит отрицательных границ — TerminalEngine.cs:186
            //     «pvIn.P = Math.Max(0.05, t.Pressure)» клампит терминал; узел всаса
            //     приходит ≥ 0 изб → P1абс > 0 всегда; NaN-ветка закрыта и кодом (1.2).
            var v = RunCompScene(iEt, -0.5, 3.0, true);
            sb.AppendLine($"(в) вакуумный всас (заявка P_вс=−0.5 изб, гейт движка клампит к {v.PIn:0.####} изб): T2={v.TOut:0.###} °C — конечен, без NaN; P1абс={v.PIn + 1.01325:0.####} > 0");
            Assert.True(!double.IsNaN(v.TOut) && !double.IsInfinity(v.TOut), $"вакуумный всас: T2={v.TOut} — NaN/∞ (структурный отказ старой формулы ratio<0 → дробная степень)");
            Assert.True(v.TOut > v.TIn, $"вакуумный всас: T2={v.TOut:0.###} °C ≤ T1={v.TIn:0.##} °C — нагрева нет");

            // (г) P_нагн = P_вс → T2 == T1 (нет сжатия — нет нагрева)
            var g = RunCompScene(iEt, 1.0, 1.0, false);
            sb.AppendLine($"(г) без сжатия (P_вс={g.PIn:0.####}=P_нагн={g.POut:0.####}, машина выкл): T2={g.TOut:0.###} °C == T1=20");
            Assert.True(!double.IsNaN(g.TOut) && Math.Abs(g.TOut - 20.0) <= 0.05,
                $"P_нагн=P_вс: T2={g.TOut:0.###} ≠ T1=20 — нет сжатия, а нагрев есть?");

            // (д) монотонность T2 по P_нагн (2/3/4 бар изб при P_вс=1)
            var m2 = RunCompScene(iEt, 1.0, 2.0, true);
            var m3 = a; // 3 бара уже посчитано
            var m4 = RunCompScene(iEt, 1.0, 4.0, true);
            sb.AppendLine($"(д) монотонность: T2(2бар)={m2.TOut:0.###} < T2(3бар)={m3.TOut:0.###} < T2(4бар)={m4.TOut:0.###} °C");
            Assert.True(m2.TOut < m3.TOut && m3.TOut < m4.TOut,
                $"монотонность нарушена: T2(2)={m2.TOut:0.###}, T2(3)={m3.TOut:0.###}, T2(4)={m4.TOut:0.###}");

            // (е) вырожденный режим P1абс ≤ 0 (P_вс ≤ −1.01325 изб): T2 = T1 и
            //     предупреждение «компрессор: абсолютное давление всаса ≤ 0 — нагрев не
            //     считается» ровно ОДИН раз на аппарат. Решатель таких сцен не строит —
            //     гейт движка на отрицательные давления (TerminalEngine.cs:186
            //     «pvIn.P = Math.Max(0.05, t.Pressure)»), поэтому ветка защиты проверяется
            //     ПРЯМЫМ вызовом CompressorOutletT (рефлексия) на сконструированных узлах.
            var resE = new HydraulicResult();
            var inE = new HydraulicNode { ObjId = 777651, Role = NozzleRole.PumpIn, Pressure = -2.0, Temperature = 20.0 };
            var outE = new HydraulicNode { ObjId = 777651, Role = NozzleRole.PumpOut, Pressure = 3.0, Temperature = double.NaN };
            resE.Nodes.Add(inE); resE.Nodes.Add(outE);
            var mi = typeof(TemperaturePropagator).GetMethod("CompressorOutletT", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            Assert.True(mi != null, "CompressorOutletT не найден рефлексией — сигнатура сменилась?");
            double t2e = (double)mi.Invoke(null, new object[] { resE, outE, 20.0 });
            Assert.True(Math.Abs(t2e - 20.0) < 1e-9, $"P1абс≤0: T2={t2e} ≠ T1=20 — нагрев считается при абс. всасе ≤ 0");
            Assert.True(resE.Warnings.Count == 1 && resE.Warnings[0].Contains("абсолютное давление всаса ≤ 0"),
                "P1абс≤0: предупреждение «компрессор: абсолютное давление всаса ≤ 0 — нагрев не считается» не выставлено");
            double t2e2 = (double)mi.Invoke(null, new object[] { resE, outE, 20.0 }); // второй вызов, тот же ObjId
            Assert.True(resE.Warnings.Count == 1, "предупреждение не один раз на аппарат — дедупликация сломана");
            Assert.True(Math.Abs(t2e2 - 20.0) < 1e-9, "P1абс≤0 (повторно): T2 = T1 не держится");
            sb.AppendLine($"(е) P_вс=−2 изб (P1абс=−0.987 ≤ 0), прямой вызов ветки защиты: T2={t2e:0.###} °C == T1=20; предупреждение = «{resE.Warnings[0]}» — ровно 1 (повторный вызов не дублирует)");
            sb.AppendLine("    решатель отрицательных давлений не строит (TerminalEngine.cs:186 «pvIn.P = Math.Max(0.05, t.Pressure)») — гейт движка; защита в коде — страховка NaN-безопасности");

            sb.AppendLine("ИТОГ 1.3: закон (абс-ratio + k по составу) выполнен; вырожденные режимы (атм/вакуум/без сжатия) конечны; монотонность есть");
            Art("B65_1_3_compressor_law.txt", sb.ToString());
        }

        // ================== БЛОК 2: Xmax РЕАКТОРА — КУМУЛЯТИВНЫЙ ПРЕДЕЛ ==================
        // ЗАКОН (Ж10, выписан НЕЗАВИСИМО): Xmax — максимальная КОНВЕРСИЯ компонента (доля
        // превращённого от ПОСТУПИВШЕГО), а не предел за одно применение. Технолог задаёт
        // «не более 90 % превращения» → остаток не ниже 10 % от поступившего.
        // Тип сцены ПО КОДУ (R3, дословно из кода TemperaturePropagator:1818-1820):
        // «Batch: реакции идут и без притока (simMode)» — притока нет → ПЕРИОДИЧЕСКИЙ
        // (batch): кумулятивное превращение от начального инвентаря ≤ Xmax; приток есть
        // (moleInTotal > 1e-12) → ПРОТОЧНЫЙ (CSTR): конверсия к протоку, стационар
        // X_cum = f(kτ) с потолком Xmax. Оба режима присутствуют — предел по типу сцены.
        // КРИТЕРИЙ 2.3: при Xmax=0.9 остаток H2S ≥ 2 % (не ниже 10 % от 20 %) в обоих
        // вариантах; при Xmax=1.0 — прежняя свобода; при X=0 — реакции нет.
        // A/B: до правки ПАКЕТА 65 клампился conv ЗА ПРИМЕНЕНИЕ («conv = Math.Max(0,
        // Math.Min(rx.XMax, conv)); delta = cFrom·conv» — HydraulicEngine.cs:774-776),
        // кумулятив не ограничен: 20 %·0.95^72 = 0.5 % (97.5 % > 90 %) — эталон ПАДАЛ.

        private sealed class RxBatch
        {
            public SceneObject Reactor; public double[] N0; public double XLast; public double XFirst; public double QTiny;
        }

        private static RxBatch RunBatch(int iPr, int iH2S, double xmax, string equation, double arrA = 0.0, double ea = 0.0, int ticks = 300, bool addRx = true)
        {
            // batch-сцена (стоячая ячейка): реактор + терминал через МИКРО-трубу
            // (d=0.5 мм, L=100 м — обмен пренебрежим за тик; приём R90 v58.9.91,
            // иначе узлы реактора изолированы и инвентарь не создаётся)
            var reactor = new SceneObject { Kind = ObjectKind.Reactor, Name = "Р-65", VesselDiameter = 1.15, HeightOverride = 1.0f, LiquidLevel = 0.0, GasPressure = 1.0, Temperature = 100.0, ReactorModel = "CSTR" };
            reactor.Composition[iPr] = 0.8; reactor.Composition[iH2S] = 0.2;
            if (addRx)
                reactor.Reactions.Add(new ReactorReaction { FromIndex = iH2S, ToIndex = iPr, Equation = equation, XMax = xmax, NuFrom = 1.0, NuTo = 1.0, ArrA = arrA, Ea = ea, Order = 1.0, DHr = 0.0, RatePerHour = 0.0 });
            var kt = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Т-65", Pressure = 1.0, Temperature = 100.0 };
            kt.Composition[iPr] = 0.8; kt.Composition[iH2S] = 0.2;
            reactor.EnsureDefaultNozzles(); kt.EnsureDefaultNozzles();
            var c = new SceneConnection { Name = "Микро-65", FromId = kt.Id, ToId = reactor.Id, FromPort = "main", ToPort = "in", Diameter = 0.0005, Length = 100.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var objs = new List<SceneObject> { kt, reactor };
            var conns = new List<SceneConnection> { c };
            var state = new SimulationState();
            var rr = new RxBatch { Reactor = reactor };
            for (int t = 1; t <= ticks; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, St(), state, 1.0);
                Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
                double[] N;
                if (state.ObjectMoles.TryGetValue(reactor.Id, out N) && N != null)
                {
                    double s = N.Sum();
                    if (s > 1e-12) { double x = N[iH2S] / s; if (t == 1) rr.XFirst = x; rr.XLast = x; }
                }
                var e = r.Edges.FirstOrDefault(x => x.ConnId == c.Id);
                if (e != null) rr.QTiny = e.Q * 3600.0;
            }
            return rr;
        }

        [Fact]
        public void B65_2_3_Reactor_XMax_CumulativeLimit()
        {
            int iPr = IdxOf("Пропан"); int iH2S = IdxOf("Сероводород");
            var sb = new StringBuilder();
            sb.AppendLine("ПАКЕТ 65, Блок 2.3: ЭТАЛОН Xmax — КУМУЛЯТИВНЫЙ предел конверсии (Ж10 — закон выписан независимо)");
            sb.AppendLine("ЗАКОН: Xmax — максимальная КОНВЕРСИЯ компонента (доля превращённого от ПОСТУПИВШЕГО/начального инвентаря), НЕ предел за одно применение; «не более 90 %» → остаток ≥ 10 % от поступившего");
            sb.AppendLine("тип сцены ПО КОДУ (R3): приток есть — ПРОТОЧНЫЙ (CSTR, X_cum=f(kτ) с потолком Xmax); притока нет — ПЕРИОДИЧЕСКИЙ (batch, превращение от начального инвентаря ≤ Xmax); оба режима в коде есть (TemperaturePropagator: «Batch: реакции идут и без притока»)");
            sb.AppendLine("A/B: до правки клампилось ЗА ПРИМЕНЕНИЕ (HydraulicEngine.cs:774-776), кумулятив не ограничен: 20 %·0.95^72 = 0.5 % (конверсия 97.5 % > Xmax 90 %) — эталон ПАДАЛ на дереве до правки");

            // (1) вариант 1 (X=0.05, Xmax=0.9), BATCH: остаток H2S ≥ 2 % (не ниже 10 % от 20 %)
            var b1 = RunBatch(iPr, iH2S, 0.9, "0.05");
            sb.AppendLine($"(1) batch, вариант 1 (X=0.05, Xmax=0.9): xH2S {b1.XFirst:0.######} (т1) → {b1.XLast:0.######} (т300); микрообмен Q={b1.QTiny:0.###} м³/ч (приток ≈ 0 — ПЕРИОДИЧЕСКИЙ режим)");
            sb.AppendLine($"    кумулятивная конверсия от начального инвентаря = {1.0 - b1.XLast / b1.XFirst:0.### %} (было до правки: 20 %·0.95^300 → ~100 % — 97.5 % уже на 72-м тике)");
            Assert.True(b1.XLast >= 0.019,
                $"batch вариант 1: xH2S={b1.XLast:0.######} < 0.019 — кумулятив превысил Xmax=0.9 (остаток ниже 10 % от 20 %)");

            // (2) вариант 2 (k0=0.5, Ea=10, Xmax=0.9), BATCH (мольный путь/Аррениус): остаток ≥ 2 %
            var b2 = RunBatch(iPr, iH2S, 0.9, "0.05", arrA: 0.5, ea: 10.0);
            sb.AppendLine($"(2) batch, вариант 2 (k0=0.5, Ea=10, Xmax=0.9 — мольный путь/Аррениус): xH2S {b2.XFirst:0.######} (т1) → {b2.XLast:0.######} (т300)");
            sb.AppendLine($"    кумулятивная конверсия = {1.0 - b2.XLast / b2.XFirst:0.### %}; ДО правки: 0.2·(1−frac)^300 ≈ 0.05 % (конверсия ~99.7 % > 90 %)");
            Assert.True(b2.XLast >= 0.019,
                $"batch вариант 2: xH2S={b2.XLast:0.######} < 0.019 — кумулятив превысил Xmax=0.9 (остаток ниже 10 % от 20 %)");

            // (3) поток — сцена Димы (3 бар/100 °C → Р → 1 бар/20 °C, реальные трубы):
            //     ПРОТОЧНЫЙ режим; остаток на выходе ≥ 2 % — ПОСТОЯННЫЙ критерий
            {
                var kt1 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Питание-65", Pressure = 3.0, Temperature = 100.0 };
                kt1.Composition[iPr] = 0.8; kt1.Composition[iH2S] = 0.2;
                var reactor = new SceneObject { Kind = ObjectKind.Reactor, Name = "Р-Дима-65", VesselDiameter = 1.15, HeightOverride = 1.0f, LiquidLevel = 0.0, GasPressure = 1.0, Temperature = 100.0, ReactorModel = "CSTR" };
                reactor.Composition[iPr] = 0.8; reactor.Composition[iH2S] = 0.2;
                reactor.Reactions.Add(new ReactorReaction { FromIndex = iH2S, ToIndex = iPr, Equation = "0.05", XMax = 0.9, NuFrom = 1.0, NuTo = 1.0, ArrA = 0.0, Ea = 0.0, Order = 1.0, DHr = 0.0, RatePerHour = 0.0 });
                var kt2 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Приём-65", Pressure = 1.0, Temperature = 20.0 };
                kt2.Composition[iPr] = 0.8; kt2.Composition[iH2S] = 0.2;
                kt1.EnsureDefaultNozzles(); reactor.EnsureDefaultNozzles(); kt2.EnsureDefaultNozzles();
                var c1 = new SceneConnection { Name = "Пит-Р65", FromId = kt1.Id, ToId = reactor.Id, FromPort = "main", ToPort = "in", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
                var c2 = new SceneConnection { Name = "Р65-Вых", FromId = reactor.Id, ToId = kt2.Id, FromPort = "out", ToPort = "main", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
                var objs = new List<SceneObject> { kt1, reactor, kt2 };
                var conns = new List<SceneConnection> { c1, c2 };
                var state = new SimulationState();
                double xOutLast = double.NaN, qLast = double.NaN;
                double vol = Math.PI / 4.0 * 1.15 * 1.15 * 1.0;
                for (int t = 1; t <= 300; t++)
                {
                    var r = HydraulicEngine.SimulateTick(objs, conns, St(), state, 1.0);
                    Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
                    var eOut = r.Edges.FirstOrDefault(e => e.ConnId == c2.Id);
                    if (eOut != null)
                    {
                        qLast = eOut.Q * 3600.0;
                        if (eOut.MoleFractions != null && iH2S < eOut.MoleFractions.Length) xOutLast = eOut.MoleFractions[iH2S];
                    }
                }
                sb.AppendLine($"(3) ПРОТОЧНЫЙ (сцена Димы, Q={qLast:0.##} м³/ч, τ=V/Q={vol / (qLast / 3600.0):0.##} с): остаток H2S на выходе = {xOutLast:0.######} — ПОСТОЯННЫЙ критерий ≥ 0.019");
                Assert.True(!double.IsNaN(xOutLast) && xOutLast >= 0.019,
                    $"поток: остаток H2S на выходе = {xOutLast:0.######} < 0.019 — кумулятив превысил Xmax=0.9");
            }

            // (4) Xmax=1.0 — прежняя СВОБОДА: batch вариант 1 без потолка — xH2S → ~0
            var f = RunBatch(iPr, iH2S, 1.0, "0.05");
            sb.AppendLine($"(4) Xmax=1.0 (свобода): xH2S(т300) = {f.XLast:0.######} — падает свободно (0.2·0.95^300 = {(0.2 * Math.Pow(0.95, 300)):0.######})");
            Assert.True(f.XLast < 0.005,
                $"Xmax=1.0: xH2S={f.XLast:0.######} — потолок 1.0 не должен вяжеть (свобода)");

            // (5) X=0 — реакции НЕТ: состав совпадает с КОНТРОЛЬНОЙ сценой без реакций
            //     (микрообмен сцены — общий для обеих, дрейф ≈ 7e-6 — не реакция)
            var z = RunBatch(iPr, iH2S, 0.9, "0");
            var zc = RunBatch(iPr, iH2S, 0.9, "0", addRx: false);
            sb.AppendLine($"(5) X=0 (Equation «0», Xmax=0.9): xH2S(т300) = {z.XLast:0.######} против контроля без реакций {zc.XLast:0.######} — diff = {Math.Abs(z.XLast - zc.XLast):0.######} (реакции нет; микрообмен общий для обеих сцен)");
            Assert.True(Math.Abs(z.XLast - zc.XLast) < 1e-9 && Math.Abs(z.XLast - 0.2) < 1e-3,
                $"X=0: xH2S={z.XLast:0.######} против контроля {zc.XLast:0.######} — реакции нет, а состав меняется?");

            sb.AppendLine("ИТОГ 2.3: кумулятивный предел Xmax держится в обоих вариантах (batch) и в потоке; Xmax=1.0 — свобода; X=0 — реакции нет");
            Art("B65_2_3_reactor_xmax.txt", sb.ToString());
        }

        // ================== БЛОК 3: UA ТРУБЫ — ПРОФИЛЬ ОСТЫВАНИЯ ==================
        // ЗАКОН (Ж10, выписан НЕЗАВИСИМО): труба остывает по профилю
        //   T(L) = T_amb + (T_in − T_amb)·exp(−UA/(ṁ·cp)),  UA = HeatLossCoeff·A_трубы,
        //   A_трубы = π·d·L (НЕ 4.84·V^(2/3) — то аппарат).
        // Реализация по ячейкам R35: A_cell = π·d·ΔL; материал, ПЕРЕХОДЯЩИЙ из ячейки
        // в ячейку, остывает фактором exp(−UA_cell/(ṁ·cp)) — стационар = точный профиль.
        // Гейт: HeatLossCoeff > 0 и ṁ > 0; Q≈0 — адвекции нет (явный пропуск).
        // КРИТЕРИЙ 3.2: HLC=0 — бит-в-бит прежнее; HLC>0 — контрольная аналитика совпадает
        // (замер 6.1: L=1000, d=0.02, HLC=10 → T_вых 67.677 °C, конвенции 6.1: ρ=997, cp=4186);
        // A/B: до правки остывания НЕ БЫЛО (ΔT=0, R35 — чистый донор) — эталон падает.

        private sealed class PipeRun65
        {
            public double[] Temp; public double Q; public double PInNode;
        }

        private static PipeRun65 RunPipe65(int comp, double tIn, double hlc, int ticks = 1500)
        {
            // 1500 тиков по умолчанию: жил-время трубы V/Q ≈ 0.314/2.9e-4 ≈ 1100 с — профиль
            // остывания устанавливается за ~1.3 оборота (переходящий материал идёт с потоком)
            var src = Term("Горячий-65", 5.0, tIn, comp);
            var sink = Term("Холодный-65", 1.0, 20.0, comp);
            var c = new SceneConnection { Name = "Труба-UA-65", FromId = src.Id, ToId = sink.Id, FromPort = "main", ToPort = "main", Diameter = 0.02, Length = 1000.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            // A/B-совместимость (Ж10): поле задаётся РЕФЛЕКСИЕЙ — на дереве ДО правки
            // (поля HeatLossCoeff у связи нет) сцена просто без остывания → эталон ПАДАЛ.
            var prop65 = typeof(SceneConnection).GetProperty("HeatLossCoeff");
            if (prop65 != null) prop65.SetValue(c, hlc);
            var objs = new List<SceneObject> { src, sink };
            var conns = new List<SceneConnection> { c };
            var state = new SimulationState();
            var rr = new PipeRun65();
            for (int t = 1; t <= ticks; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, St(), state, 1.0);
                Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
                var e = r.Edges.FirstOrDefault(x => x.ConnId == c.Id);
                if (e != null) { rr.Q = e.Q * 3600.0; rr.PInNode = r.Nodes.FirstOrDefault(n => n.Key.Contains(src.Id + ":"))?.Pressure ?? double.NaN; }
                if (state.PipeInventories.TryGetValue(c.Id, out var pinv) && pinv != null && pinv.Temp != null && pinv.Cells > 0)
                    rr.Temp = (double[])pinv.Temp.Clone();
            }
            return rr;
        }

        [Fact]
        public void B65_3_2_PipeUA_ProfileLaw()
        {
            int iw = IdxOf("Вода");
            var sb = new StringBuilder();
            sb.AppendLine("ПАКЕТ 65, Блок 3.2: ЭТАЛОН UA трубы — профиль остывания по ячейкам R35 (Ж10 — закон выписан независимо)");
            sb.AppendLine("ЗАКОН: T(L) = T_amb + (T_in−T_amb)·exp(−HLC·π·d·L/(ṁ·cp)); A_трубы = π·d·L (НЕ 4.84·V^(2/3) — то аппарат); реализация по ячейкам: A_cell = π·d·ΔL, переходящий материал остывает exp(−UA_cell/(ṁ·cp)), стационар = точный профиль");
            sb.AppendLine("A/B: до правки ПАКЕТА 65 члена остывания в R35 НЕ БЫЛО (дословно nt35[cur] = (1−α)·tCur + α·tPrev — чистый донор, ΔT=0) — эталон ПАДАЛ");
            sb.AppendLine($"сцена: приток 80 °C/5 бар → труба d=0.02 L=1000 (HLC=10) → 1 бар/20 °C; T_окр = 20 °C; 1500 тиков (жил-время трубы ≈ 1100 с — стационар устанавливается)\n");

            // (а) бит-в-бит при HLC=0: ячейки держат T_вх (дефолт 0 = ВЫКЛ — каноны не сдвинуты)
            var z = RunPipe65(iw, 80.0, 0.0, 120);
            double zMax = z.Temp?.Max() ?? double.NaN, zMin = z.Temp?.Min() ?? double.NaN;
            sb.AppendLine($"(а) HLC=0 (выкл): T ячеек = [{zMin:0.###}..{zMax:0.###}] °C при T_вх=80 — бит-в-бит прежнее (остывания нет)");
            Assert.True(z.Temp != null, "ячейки трубы не созданы");
            Assert.True(Math.Abs(zMax - 80.0) < 0.01 && Math.Abs(zMin - 80.0) < 0.01,
                $"HLC=0: ячейки [{zMin:0.###}..{zMax:0.###}] °C — при выключенном HLC поведение НЕ бит-в-бит (дефолт сломан)");

            // (б) сцена ЗАКОНА (80 °C — вне окна cp-сглаживания воды у T3=100): строгая сверка
            var a = RunPipe65(iw, 80.0, 10.0);
            double tOutA = a.Temp[a.Temp.Length - 1];
            // независимая аналитика закона: ṁ = Q·ρ (тот же источник CalculateDensity), cp — библиотека
            double rhoA = HydraulicEngine.CalculateDensity(TermComp(iw), 80.0, 5.0);
            double cpA = ComponentLibrary.Items[iw].HeatCapacityMass(80.0) * 1000.0;
            double mDotA = (a.Q / 3600.0) * rhoA;
            double uaA = 10.0 * Math.PI * 0.02 * 1000.0;
            double tLawA = 20.0 + (80.0 - 20.0) * Math.Exp(-uaA / (mDotA * cpA));
            sb.AppendLine($"(б) HLC=10, T_вх=80: T_вых(факт) = {tOutA:0.###} °C | закон (ṁ={mDotA:0.###} кг/с, cp={cpA:0.##}) = {tLawA:0.###} °C | контроль 6.1-конвенции (ρ=997, cp=4186) = {20.0 + 60.0 * Math.Exp(-uaA / ((a.Q / 3600.0) * 997.0 * 4186.0)):0.###} °C");
            Assert.True(tOutA < 80.0 - 25.0, $"HLC=10: T_вых={tOutA:0.###} °C — остывания нет (ΔT=0 — ветка UA не работает?)");
            Assert.True(Math.Abs(tOutA - tLawA) <= 0.3,
                $"HLC=10: T_вых={tOutA:0.###} против закона {tLawA:0.###} °C — профиль не совпал (допуск 0.3: cp вдоль профиля меняется 80→55 °C; замер 0.049)");

            // (в) монотонность профиля: T вдоль трубы не возрастает (по потоку)
            bool mono = true;
            for (int i = 1; i < a.Temp.Length; i++) if (a.Temp[i] > a.Temp[i - 1] + 1e-9) { mono = false; break; }
            sb.AppendLine($"(в) монотонность профиля по {a.Temp.Length} ячейкам: T[{a.Temp[0]:0.###}] → T[{tOutA:0.###}] — {(mono ? "убывает монотонно" : "НАРУШЕНА")}");
            Assert.True(mono, "профиль T вдоль трубы не монотонен");

            // (г) контроль-точка 6.1 (сцена 6.1 дословно: T_вх=100 °C): сверка с 67.677 °C
            var g = RunPipe65(iw, 100.0, 10.0);
            double tOutG = g.Temp[g.Temp.Length - 1];
            double tLawG = 20.0 + 80.0 * Math.Exp(-uaA / ((g.Q / 3600.0) * 997.0 * 4186.0)); // конвенции 6.1: ρ=997, cp=4186
            sb.AppendLine($"(г) сцена 6.1 (T_вх=100 °C): T_вых(факт) = {tOutG:0.###} °C | контроль 6.1 = {tLawG:0.###} °C (67.677 при Q=1.047 м³/ч) | расхождение = {Math.Abs(tOutG - tLawG):0.###} °C");
            sb.AppendLine("    источники расхождения с 6.1: ρ воды 100 °C ≈ 958 против конвенции 997; cp в окне фаз-перехода (T3=100±5) сглажен; cp вдоль профиля 100→65 меняется — движок берёт фактическую");
            Assert.True(tOutG < 100.0 - 25.0 && tOutG > 20.0 + 5.0, $"сцена 6.1: T_вых={tOutG:0.###} — вне разумного коридора остывания");
            Assert.True(Math.Abs(tOutG - tLawG) <= 3.0,
                $"сцена 6.1: T_вых={tOutG:0.###} против контроля {tLawG:0.###} — отклонение больше конвенционных источников (ρ 958/997 + cp-сглаживание; замер 1.405)");

            sb.AppendLine("ИТОГ 3.2: член остывания UA трубы работает по закону (профиль точен при HLC>0, бит-в-бит при HLC=0); D8 и UA объектов не тронуты");
            Art("B65_3_2_pipe_ua.txt", sb.ToString());
        }

        private static double[] TermComp(int comp)
        {
            var x = new double[ComponentLibrary.MaxComponents];
            x[comp] = 1.0;
            return x;
        }
    }
}

