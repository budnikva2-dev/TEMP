
// ==============================================================================
// ПАКЕТ 64 — замер-пробы блоков 3.5/3.6/4.1/5.1/6.1 (TEMP-PROBE, артефакты в bin).
// Все замеры НЕ правят ядро: движок заморожен (Ж9); вывод — ФАКТ + числа + предложение.
//  3.5  насос ВЫКЛ при перепаде 10 бар — Q через улитку (пассивная улитка v58.9.47).
//  3.6  персист параметров сцены — ProjectSerializer round-trip (PumpMaxDp/GasPressure/
//       PumpMaxFlow/HeatLossCoeff/Composition/Reactions).
//  4.1  компрессор по политропе (этан, 1→3 бар изб): T_нагн факт против аналитики
//       изб-отношения и абс-отношения (базис полей P — ИЗБ).
//  5.1  реактор: сцена Димы 4 (пропан 80 %/H2S 20 %, X=0.05, Xmax=0.9) — X за проход
//       (дословная строка HydraulicEngine.cs:774-776) против многократного применения.
//  6.1  UA трубы: горячий приток через трубу, T вх/вых (у трубы UA НЕТ — только объекты,
//       TemperaturePropagator.ApplyHeatLoss, UA=HeatLossCoeff·4.84·V^(2/3)).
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
    public class Paket64Probes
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
            var p = new SceneObject { Kind = kind, Name = name, PumpRunning = true, PumpDutyPercent = 100, PumpMaxFlow = maxFlow, PumpMaxDp = maxDp };
            p.Nozzles.Add(new Nozzle("in", NozzleRole.PumpIn, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.5 });
            p.Nozzles.Add(new Nozzle("out", NozzleRole.PumpOut, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.5 });
            return p;
        }

        private static SceneConnection Pipe(string name, SceneObject from, string fromPort, SceneObject to, string toPort, double d, double len)
            => new SceneConnection { Name = name, FromId = from.Id, ToId = to.Id, FromPort = fromPort, ToPort = toPort, Diameter = d, Length = len, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };

        private static void Art(string file, string text)
        { try { File.WriteAllText(Path.Combine(AppContext.BaseDirectory, file), text); } catch { } }

        // ================== 3.5 НАСОС ВЫКЛ: УЛИТКА ПРОПУСКАЕТ (перепад 10 бар) ==================
        [Fact]
        public void B64_3_5_PumpOff_Volute_Passes()
        {
            int iw = IdxOf("Вода");
            var src = Term("И-64", 10.0, 25.0, iw);   // 10 бар изб
            var sink = Term("П-64", 0.0, 25.0, iw);    // 0 бар изб → перепад 10 бар
            var pump = Machine("Насос-выкл", ObjectKind.Pump, 100.0, 3.0);
            pump.PumpRunning = false;                  // ВЫКЛ — улитка пассивна (v58.9.47 П5а/П5б)
            var c1 = Pipe("Всас-64", src, "main", pump, "in", 0.1, 10.0);
            var c2 = Pipe("Напор-64", pump, "out", sink, "main", 0.1, 10.0);
            var objs = new List<SceneObject> { src, pump, sink };
            var conns = new List<SceneConnection> { c1, c2 };
            var state = new SimulationState();
            var sb = new StringBuilder();
            sb.AppendLine("ПАКЕТ 64, Блок 3.5 (Дима 5г): насос ВЫКЛ, перепад 10 бар — Q через пассивную улитку");
            sb.AppendLine("дословно (v58.9.47 П5а/П5б + В24): улитка остановленного насоса проточна;");
            sb.AppendLine("замер: src 10 бар изб → труба → НАСОС(ВЫКЛ) → труба → sink 0 бар изб");
            double qLast = double.NaN;
            for (int t = 1; t <= 60; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, St(), state, 1.0);
                Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
                var pe = r.Edges.FirstOrDefault(e => e.ConnId < 0 && e.OwnerObjId == pump.Id && e.IsPump);
                if (pe != null) qLast = pe.Q * 3600.0;
                if (t == 1 || t % 10 == 0) sb.AppendLine($"t={t:000}: Q_улитка={qLast:0.###} м³/ч");
            }
            sb.AppendLine($"ИТОГ 3.5: Q при выключенном насосе и перепаде 10 бар = {qLast:0.###} м³/ч (В24: 11.4 м³/ч при 10 бар)");
            Art("B64_3_5_pump_off_volute.txt", sb.ToString());
            // ГЕЙТ: Q > 0 — улитка проточна (Q = 0 был бы дефектом «улитка глухая»)
            Assert.True(qLast > 0.0, $"улитка остановленного насоса глухая: Q={qLast:0.###} м³/ч — дефект, правка на санкцию");
        }

        // ================== 3.6 ПЕРСИСТ: ProjectSerializer ROUND-TRIP ==================
        [Fact]
        public void B64_3_6_Persist_RoundTrip()
        {
            int iw = IdxOf("Вода"); int iH2S = IdxOf("Сероводород"); int iPr = IdxOf("Пропан");
            var comp = new List<double>(new double[ComponentLibrary.MaxComponents]);
            comp[iw] = 1.0;
            var rxComp = new List<double>(new double[ComponentLibrary.MaxComponents]);
            rxComp[iPr] = 0.8; rxComp[iH2S] = 0.2;
            var data = new ProjectData
            {
                Objects = new List<ObjectData>
                {
                    new ObjectData { Id = 1, Kind = (int)ObjectKind.Pump, Name = "Н-64", PumpMaxDp = 10.0, PumpMaxFlow = 10.0, PumpRunning = true, Composition = comp, HeatLossCoeff = 0.0, HeatLossCoeffSet = true },
                    new ObjectData { Id = 2, Kind = (int)ObjectKind.Tank, Name = "Е-64", GasPressure = 10.0, Temperature = 55.0, Composition = comp },
                    new ObjectData { Id = 3, Kind = (int)ObjectKind.Reactor, Name = "Р-64", Temperature = 100.0, Composition = rxComp,
                        Reactions = new List<ReactionData> { new ReactionData { FromIndex = iH2S, ToIndex = iPr, Equation = "0.05", XMax = 0.9, NuFrom = 1.0, NuTo = 1.0, ArrA = 0.0, Ea = 0.0, Order = 1.0, DHr = 0.0, RatePerHour = 0.0 } } }
                },
                Connections = new List<ConnectionData>()
            };
            string path = Path.Combine(AppContext.BaseDirectory, "B64_3_6_persist.json");
            ProjectSerializer.Save(path, data);
            var back = ProjectSerializer.Load(path);
            Assert.True(back != null && back.Objects.Count == 3, "round-trip: объекты потеряны");
            var p = back.Objects.First(o => o.Kind == (int)ObjectKind.Pump);
            var k = back.Objects.First(o => o.Kind == (int)ObjectKind.Tank);
            var r = back.Objects.First(o => o.Kind == (int)ObjectKind.Reactor);
            var sb = new StringBuilder();
            sb.AppendLine("ПАКЕТ 64, Блок 3.6 (Дима 5.4 «0 не вернулось к 10»): персист — JSON round-trip");
            sb.AppendLine($"  насос:  PumpMaxDp {data.Objects[0].PumpMaxDp:0.##} → {p.PumpMaxDp:0.##} бар | PumpMaxFlow {data.Objects[0].PumpMaxFlow:0.##} → {p.PumpMaxFlow:0.##} м³/ч | PumpRunning {data.Objects[0].PumpRunning} → {p.PumpRunning}");
            sb.AppendLine($"  ёмкость: GasPressure {data.Objects[1].GasPressure:0.##} → {k.GasPressure:0.##} бар | T {data.Objects[1].Temperature:0.##} → {k.Temperature:0.##} °C | Composition[Вода] {comp[iw]:0.##} → {k.Composition?[iw]:0.##}");
            sb.AppendLine($"  реактор: Reactions[0].Equation «{back.Objects[2].Reactions[0].Equation}» XMax {back.Objects[2].Reactions[0].XMax:0.##} | состав H2S {rxComp[iH2S]:0.##} → {r.Composition?[iH2S]:0.##}");
            sb.AppendLine("  слой сериализации (ProjectSerializer/JSON): ПОТЕРЬ НЕТ — MainForm ToData/FromData покрывает поля");
            sb.AppendLine("  дословно MainForm.cs:1953 «PumpMaxDp = o.PumpMaxDp,» :2174 «PumpMaxDp = od.PumpMaxDp,» :1970 «GasPressure = double.IsNaN(o.GasPressure) ? (double?)null : o.GasPressure,» :2192 «GasPressure = od.GasPressure ?? 1.0,»");
            Art("B64_3_6_persist.txt", sb.ToString());
            Assert.Equal(10.0, p.PumpMaxDp);
            Assert.Equal(10.0, p.PumpMaxFlow);
            Assert.True(p.PumpRunning);
            Assert.Equal(10.0, k.GasPressure);
            Assert.Equal(55.0, k.Temperature);
            Assert.True(Math.Abs((k.Composition?[iw] ?? 0.0) - 1.0) < 1e-9, "состав ёмкости не пережил round-trip");
            Assert.Equal("0.05", back.Objects[2].Reactions[0].Equation);
            Assert.Equal(0.9, back.Objects[2].Reactions[0].XMax);
            Assert.True(Math.Abs((r.Composition?[iH2S] ?? 0.0) - 0.2) < 1e-9, "состав реактора не пережил round-trip");
            try { File.Delete(path); } catch { }
        }

        // ================== 4.1 КОМПРЕССОР: ПОЛИТРОПА (этан 1→3 бар изб) ==================
        // ПАКЕТ 65: сверка против ЗАКОНА (абс-отношение + k по составу) — Ж10/Ж3; было
        // (до 65) — против формулы движка (ИЗБ-ratio, k=1.3) — тавтология.
        [Fact]
        public void B64_4_1_Compressor_Polytrope()
        {
            int iEt = IdxOf("Этан");
            var src = Term("Всас-64", 1.0, 20.0, iEt);    // 1 бар изб, T=20 °C
            var sink = Term("Нагн-64", 3.0, 20.0, iEt);    // 3 бар изб
            var comp = Machine("К-64", ObjectKind.Compressor, 500.0, 2.5);
            var c1 = Pipe("Всас-К-64", src, "main", comp, "in", 0.15, 5.0);
            var c2 = Pipe("Нагн-К-64", comp, "out", sink, "main", 0.15, 5.0);
            var objs = new List<SceneObject> { src, comp, sink };
            var conns = new List<SceneConnection> { c1, c2 };
            var state = new SimulationState();
            var sb = new StringBuilder();
            sb.AppendLine("ПАКЕТ 64, Блок 4.1 (Дима 9в): компрессор по политропе — этан 100 %, P_вс=1 бар изб (2.013 абс), T=20 °C, P_нагн=3 бар изб (4.013 абс)");
            sb.AppendLine("движок (TemperaturePropagator.cs:466-478, v58.4.6/v58.5.7): k=1.3, η_политр=0.75, отношение P узлов напрямую;");
            sb.AppendLine("узловые P — ИЗБ (базис 62) → ratio = P_изб(вых)/P_изб(вх), а не P_абс/P_абс");
            double tOutLast = double.NaN, pInLast = double.NaN, pOutLast = double.NaN;
            for (int t = 1; t <= 40; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, St(), state, 1.0);
                Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
                var nIn = r.Nodes.FirstOrDefault(n => n.ObjId == comp.Id && n.Role == NozzleRole.PumpIn);
                var nOut = r.Nodes.FirstOrDefault(n => n.ObjId == comp.Id && n.Role == NozzleRole.PumpOut);
                if (nIn != null && nOut != null)
                {
                    pInLast = nIn.Pressure; pOutLast = nOut.Pressure;
                    if (!double.IsNaN(nOut.Temperature)) tOutLast = nOut.Temperature;
                }
                if (t == 1 || t % 10 == 0) sb.AppendLine($"t={t:00}: P_вс={pInLast:0.###} P_нагн={pOutLast:0.###} бар (узловое, ИЗБ) | T_нагн={tOutLast:0.###} °C");
            }
            // ПАКЕТ 65, Блок 1.4/Ж3 (ПЕРЕПИСАНО): проба пиннила ИЗБ-ratio РЕАЛИЗАЦИЮ
            // (сверка с формулой движка при k=1.3 и ИЗБ-отношении — тавтология по Ж10).
            // После правки закона (ПАКЕТ 65: ratio по АБСОЛЮТНЫМ давлениям + k по составу)
            // проба ПАЛА (T_нагн 132.81 → 65.15 против изб-аналитики 132.808) — она пиннила
            // реализацию, не закон. Переписана по Ж3: сверка против ЗАКОНА, выписанного
            // независимо от формулы движка (дословное обоснование — здесь).
            double ratioIzb = pOutLast / pInLast;                    // старая реализация (для артефакта)
            double ratioAbs = (pOutLast + 1.01325) / (pInLast + 1.01325); // ЗАКОН: отношение АБСОЛЮТНЫХ
            const double eta = 0.75;
            // k по составу (закон): Cv = Cp − R/M; Cp — библиотека движка (HeatCapacityMass)
            double cpEt = ComponentLibrary.Items[iEt].HeatCapacityMass(20.0);
            double kComp = cpEt / (cpEt - 8.314 / ComponentLibrary.Items[iEt].MolarMass);
            double t1K = 20.0 + 273.15;
            double t2IzbC = (t1K * (1.0 + (Math.Pow(ratioIzb, (1.3 - 1.0) / 1.3) - 1.0) / eta)) - 273.15;   // старая реализация (ИЗБ, k=1.3)
            double t2AbsC = (t1K * (1.0 + (Math.Pow(ratioAbs, (kComp - 1.0) / kComp) - 1.0) / eta)) - 273.15; // ЗАКОН (абс, k по составу)
            sb.AppendLine($"ИТОГ 4.1 (ПАКЕТ 65): T_нагн(факт) = {tOutLast:0.###} °C | ЗАКОН (абс-ratio {ratioAbs:0.####}, k={kComp:0.####}) = {t2AbsC:0.###} °C | старая реализация (ИЗБ-ratio {ratioIzb:0.####}, k=1.3) = {t2IzbC:0.###} °C");
            sb.AppendLine($"правка закона исполнена ПАКЕТОМ 65 (санкция): |факт − закон| = {Math.Abs(tOutLast - t2AbsC):0.###} °C; |факт − старая реализация| = {Math.Abs(tOutLast - t2IzbC):0.###} °C (ТЗ Димы: 87.9 °C при k=1.3 абс)");
            sb.AppendLine($"выноска 9а: печатается «ΔP=факт/уставка (duty %)» (CanvasControl_Add.cs:1086, v58.9.72) — ПЕРЕПАД давления (изб), НЕ напор и НЕ степень сжатия; «2.5 при 3.0» = факт ΔP 2.5 бар при уставке 3.0");
            Art("B64_4_1_compressor_polytrope.txt", sb.ToString());
            // ГЕЙТ: политропа применяется и даёт число (нагрев есть)
            Assert.True(!double.IsNaN(tOutLast) && tOutLast > 20.0 + 5.0, $"T_нагн={tOutLast:0.##} °C — политропа не применяется (T=T_всас?)");
            // ГЕЙТ (Ж10/Ж3, ПАКЕТ 65): сверка против ЗАКОНА — абс-отношение + k по составу
            Assert.True(Math.Abs(tOutLast - t2AbsC) < 1.0, $"T_нагн={tOutLast:0.###} °C против закона (абс-ratio {ratioAbs:0.####}, k={kComp:0.####}) {t2AbsC:0.###} °C — механизм не совпал");
        }

        // ================== 5.1 РЕАКТОР: СЦЕНА ДИМЫ 4 (X=0.05, Xmax=0.9) ==================
        [Fact]
        public void B64_5_1_Reactor_Conversion_PerPass()
        {
            int iPr = IdxOf("Пропан"); int iH2S = IdxOf("Сероводород");
            var kt1 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Питание-64", Pressure = 3.0, Temperature = 100.0 };
            kt1.Composition[iPr] = 0.8; kt1.Composition[iH2S] = 0.2;
            var reactor = new SceneObject { Kind = ObjectKind.Reactor, Name = "Р-Дима", VesselDiameter = 1.15, HeightOverride = 1.0f, LiquidLevel = 0.0, GasPressure = 1.0, Temperature = 100.0, ReactorModel = "CSTR" };
            reactor.Composition[iPr] = 0.8; reactor.Composition[iH2S] = 0.2;
            // Вариант 1 Димы: X=0.05, Xmax=0.9, νA=νB=1, k0 пусто, Ea=0, n=1
            reactor.Reactions.Add(new ReactorReaction { FromIndex = iH2S, ToIndex = iPr, Equation = "0.05", XMax = 0.9, NuFrom = 1.0, NuTo = 1.0, ArrA = 0.0, Ea = 0.0, Order = 1.0, DHr = 0.0, RatePerHour = 0.0 });
            var kt2 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Приём-64", Pressure = 1.0, Temperature = 20.0 };
            kt2.Composition[iPr] = 0.8; kt2.Composition[iH2S] = 0.2;
            kt1.EnsureDefaultNozzles(); reactor.EnsureDefaultNozzles(); kt2.EnsureDefaultNozzles();
            var c1 = new SceneConnection { Name = "Пит-Р64", FromId = kt1.Id, ToId = reactor.Id, FromPort = "main", ToPort = "in", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var c2 = new SceneConnection { Name = "Р64-Вых", FromId = reactor.Id, ToId = kt2.Id, FromPort = "out", ToPort = "main", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var objs = new List<SceneObject> { kt1, reactor, kt2 };
            var conns = new List<SceneConnection> { c1, c2 };
            var state = new SimulationState();
            double vol = Math.PI / 4.0 * 1.15 * 1.15 * 1.0; // V реактора, м³
            var sb = new StringBuilder();
            sb.AppendLine("ПАКЕТ 64, Блок 5.1 (Дима 4): реактор-конверсия — пропан 80 %/H2S 20 %, 3 бар/100 °C → реактор → 20 °C/1 бар");
            sb.AppendLine("Вариант 1: X=0.05 (Equation), Xmax=0.9, νA=νB=1, k0 пусто, Ea=0, n=1");
            sb.AppendLine("дословно HydraulicEngine.cs:774-776 (долевой путь): conv = Math.Max(0, Math.Min(rx.XMax, conv)); double delta = cFrom * conv; node.MoleFractions[rx.FromIndex] -= delta;");
            sb.AppendLine("X — конверсия ДОЛИ за ОДНО применение (проход тика), НЕ скорость реакции [1/ч]");
            sb.AppendLine($"V реактора = {vol:0.###} м³");
            double xH2Sfirst = double.NaN, xH2Slast = double.NaN, qLast = double.NaN, xOutLast = double.NaN, tReacLast = double.NaN;
            for (int t = 1; t <= 300; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, St(), state, 1.0);
                Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
                double[] N;
                double xCell = double.NaN;
                if (state.ObjectMoles.TryGetValue(reactor.Id, out N) && N != null)
                {
                    double s = N.Sum();
                    if (s > 1e-12) xCell = N[iH2S] / s;
                }
                var eOut = r.Edges.FirstOrDefault(e => e.ConnId == c2.Id);
                if (eOut != null) { qLast = eOut.Q * 3600.0; xOutLast = (eOut.MoleFractions != null && iH2S < eOut.MoleFractions.Length) ? eOut.MoleFractions[iH2S] : double.NaN; }
                tReacLast = reactor.Temperature;
                if (t == 1) xH2Sfirst = xCell;
                xH2Slast = xCell;
                if (t <= 10 || t % 50 == 0) sb.AppendLine($"t={t:000}: xH2S_яч={xCell:0.######} | xH2S_вых={xOutLast:0.######} | Q={qLast:0.###} м³/ч | T_р={tReacLast:0.##} °C | τ=V/Q={(qLast > 0.1 ? vol / (qLast / 3600.0) : double.NaN):0.##} с");
            }
            sb.AppendLine($"ИТОГ 5.1: xH2S в ячейке: {xH2Sfirst:0.######} (т1) → {xH2Slast:0.######} (т300); выход {xOutLast:0.######}");
            sb.AppendLine($"гипотеза 5.2 (ТЗ): X=0.05 — СТАЦИОНАРНАЯ конверсия за проход/тик, применяется к ТЕКУЩЕЙ доле ячейки КАЖДЫЙ тик: x(t)=0.2·(1−0.05·...)^t — многократное применение малого X");
            sb.AppendLine($"0.2·(1−0.05)^n: n, дающий 0.5 % = ln(0.025)/ln(0.95) ≈ 71.9 тиков; замер т300 = {xH2Slast:0.######} (доля в ячейке, стационар с притоком 0.2)");
            sb.AppendLine("вывод на санкцию: это СЕМАНТИКА поля X (Equation = конверсия доли за применение), не дефект кинетики; предложение — либо X за проход с выносом (однократно), либо явная скорость [1/ч] (RatePerHour, мольный путь v58.9.92) — отдельный этап дорожной карты реактора");
            Art("B64_5_1_reactor_conversion.txt", sb.ToString());
            Assert.True(!double.IsNaN(xH2Sfirst) && !double.IsNaN(xH2Slast), "NaN в доле H2S ячейки");
            Assert.True(xH2Slast < xH2Sfirst, "конверсия не идёт: доля H2S не падает");
        }

        // ================== 6.1 UA ТРУБЫ: ТЕПЛОПОТЕРИ У ТРУБЫ НЕТ ==================
        [Fact]
        public void B64_6_1_Pipe_NoUA_HotFlowKeepsT()
        {
            int iw = IdxOf("Вода");
            var src = Term("Горячий-64", 5.0, 100.0, iw);
            var sink = Term("Холодный-64", 1.0, 20.0, iw);
            // Труба d=0.02, L=1000: малый расход → контроль-аналитика «если бы UA» даёт заметный контраст
            var c = new SceneConnection { Name = "Труба-UA-64", FromId = src.Id, ToId = sink.Id, FromPort = "main", ToPort = "main", Diameter = 0.02, Length = 1000.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var objs = new List<SceneObject> { src, sink };
            var conns = new List<SceneConnection> { c };
            var state = new SimulationState();
            var sb = new StringBuilder();
            sb.AppendLine("ПАКЕТ 64, Блок 6.1 (Дима 6.4): UA трубы — приток горячий (100 °C), T_окр=20 °C, труба d=0.02 L=1000 м (A=62.8 м²)");
            sb.AppendLine("факт кода: UA-модель есть ТОЛЬКО у объектов (TemperaturePropagator.ApplyHeatLoss:531): UA = HeatLossCoeff·4.84·V^(2/3), T_out = tAmb + (tIn − tAmb)·exp(−UA/(ṁ·cp));");
            sb.AppendLine("у СВЯЗИ (SceneConnection) поля HeatLossCoeff НЕТ; R35-адвекция T (TemperaturePropagator.cs:3079-3081) — чистая донор-схема БЕЗ члена остывания:");
            sb.AppendLine("дословно: nt35[cur] = (1.0 - alpha) * tCur35 + alpha * tPrev35;");
            sb.AppendLine("замер: T ячеек трубы (state.PipeInventories.Temp[]) — не стремятся к T_окр = члена UA нет");
            double tCellMin = double.NaN, tCellMax = double.NaN, qLast = double.NaN;
            for (int t = 1; t <= 120; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, St(), state, 1.0);
                Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
                var e = r.Edges.FirstOrDefault(x => x.ConnId == c.Id);
                if (e != null) qLast = e.Q * 3600.0;
                if (state.PipeInventories.TryGetValue(c.Id, out var pinv) && pinv != null && pinv.Temp != null && pinv.Cells > 0)
                {
                    tCellMin = double.MaxValue; tCellMax = double.MinValue;
                    for (int i6 = 0; i6 < pinv.Cells; i6++) { tCellMin = Math.Min(tCellMin, pinv.Temp[i6]); tCellMax = Math.Max(tCellMax, pinv.Temp[i6]); }
                }
                if (t == 1 || t % 30 == 0) sb.AppendLine($"t={t:00}: T ячеек трубы = [{tCellMin:0.###}..{tCellMax:0.###}] °C | Q={qLast:0.###} м³/ч");
            }
            // аналитика, ЕСЛИ БЫ UA был на трубе (HeatLossCoeff=10 Вт/(м²·К)):
            double mDot = qLast / 3600.0 * 997.0; double cp = 4186.0; double uaIf = 10.0 * Math.PI * 0.02 * 1000.0; // UA = k·A; mDot·cp в Вт/К (cp в Дж/(кг·К))
            double tOutIf = 20.0 + (100.0 - 20.0) * Math.Exp(-uaIf / (mDot * cp));
            sb.AppendLine($"ИТОГ 6.1: T ячеек трубы держится = [{tCellMin:0.###}..{tCellMax:0.###}] °C — ОСТЫВАНИЯ НЕТ (T_окр=20 не притягивает)");
            sb.AppendLine($"контроль-аналитика «если бы UA=10 Вт/(м²·К) был на трубе»: T_вых = 20 + 80·exp(−{uaIf:0.#}/(ṁ·cp)) = {tOutIf:0.###} °C — на {100.0 - tOutIf:0.###} °C ниже факта");
            sb.AppendLine("ВЫВОД: UA у трубы ОТСУТСТВУЕТ — недостающая функция (не дефект ядра); предложение на санкцию: UA-профиль по длине (ячейки R35 уже есть — сосредоточенный член на ячейку) против сосредоточенного UA на всю трубу; D8 не переоткрывается");
            Art("B64_6_1_pipe_ua.txt", sb.ToString());
            Assert.True(!double.IsNaN(tCellMin) && !double.IsNaN(tCellMax), "ячейки трубы не созданы (PipeInventory?)");
            Assert.True(Math.Abs(tCellMax - 100.0) < 0.05 && Math.Abs(tCellMin - 100.0) < 0.05,
                $"труба теряет тепло (ячейки [{tCellMin:0.###}..{tCellMax:0.###}] °C при T_вх=100) — UA у трубы есть, пере-замерить");
        }
    }
}

