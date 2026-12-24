
﻿using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // v58.9.46 (замечания Димы П1ж, П5е): инварианты материального баланса.
    // Проверяются ЗАКОНЫ, не подобранные числа — не зависят от допуска на расщепление.
    public class MassBalanceInvariantTests
    {
        private static int IdxOf(string name)
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            for (int i = 0; i < ComponentLibrary.MaxComponents; i++)
                if (string.Equals(ComponentLibrary.NameAt(i), name, StringComparison.OrdinalIgnoreCase)) return i;
            throw new InvalidOperationException("нет компонента в библиотеке: " + name);
        }

        private static double M(int i)
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            if (i < 0 || i >= ComponentLibrary.Items.Count) return 1.0;
            double m = ComponentLibrary.Items[i].MolarMass;
            return (m > 0.0) ? m : 1.0;
        }

        private static HydraulicSettings St() => new HydraulicSettings
        {
            MaxIterations = 500, Tolerance = 1e-10, RelaxationFactor = 1.0,
            MinPressureBar = 0.001, AmbientTemperature = 20.0,
            SimMode = true, TimeStepSeconds = 1.0, DynamicCapacity = true, PipeInventory = true,
            AddNoise = false // v58.9.84 (С-1): профиль ПРИЁМКА — шум выключен, замер воспроизводим
        };

        private static SceneObject Sep(string name, double level, double pPad, int iw, int ig)
        {
            var o = new SceneObject
            {
                Kind = ObjectKind.Separator, Name = name, VesselShape = VesselShape.Vertical,
                VesselDiameter = 1.5, HeightOverride = 6.0f, LiquidLevel = level, WaterLevel = level,
                GasPressure = pPad, Temperature = 20.0, Elevation = 0.0f
            };
            o.Composition[iw] = 100.0;
            o.LiquidComposition[iw] = 100.0;
            o.VaporComposition[ig] = 100.0;
            o.WaterComposition = new List<double>(new double[ComponentLibrary.MaxComponents]);
            o.WaterComposition[iw] = 100.0;
            o.Nozzles.Clear();
            o.Nozzles.Add(new Nozzle { Name = "out", Id = 102, Role = NozzleRole.Generic, HeightFrac = 0.05f, Diameter = 0.1, MaxConnections = int.MaxValue });
            return o;
        }

        private static SceneObject Term(string name, double pBar, int comp)
        {
            var o = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = name, Pressure = pBar, Temperature = 20.0 };
            o.Composition[comp] = 100.0;
            o.Nozzles.Clear();
            o.Nozzles.Add(new Nozzle { Name = "main", Id = 900, Role = NozzleRole.TerminalMain, HeightFrac = 0.5f, Diameter = 0.1, MaxConnections = int.MaxValue });
            return o;
        }

        private static SceneConnection Pipe(string name, SceneObject from, Nozzle nf, SceneObject to, Nozzle nt, double d, double len)
            => new SceneConnection
            {
                Name = name, FromId = from.Id, ToId = to.Id, FromNozzleId = nf.Id, ToNozzleId = nt.Id,
                Diameter = d, Length = len, FrictionFactor = 0.02, Roughness = 2e-4, TrackByTrace = false
            };

        private static double[] Masses(SimulationState st, int id, int n)
        {
            var m = new double[n];
            double[] mol;
            if (st.ObjectMoles.TryGetValue(id, out mol) && mol != null)
                for (int i = 0; i < n && i < mol.Length; i++) m[i] = mol[i] * M(i);
            return m;
        }

        private static double Total(double[] m) { double s = 0; for (int i = 0; i < m.Length; i++) s += m[i]; return s; }

        // ---- МБ01: изолированный объём без связей -> масса каждого компонента постоянна ----
        [Fact]
        public void MB01_IsolatedVessel_ComponentMassConstant()
        {
            int iw = IdxOf("Вода"), ig = IdxOf("Метан"), n = ComponentLibrary.MaxComponents;
            var sep = Sep("МБ-изолир", 0.50, 0.2, iw, ig);
            var objs = new List<SceneObject> { sep };
            var conns = new List<SceneConnection>();
            var st = St(); var state = new SimulationState();

            var r0 = HydraulicEngine.SimulateTick(objs, conns, st, state, 1.0);
            Assert.True(r0.Errors.Count == 0, "изолированная ёмкость: ошибки на первом тике: " + string.Join("; ", r0.Errors.Take(3)));
            var m0 = Masses(state, sep.Id, n);

            double worst = 0.0; int worstI = -1, worstT = -1;
            for (int t = 2; t <= 500; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, st, state, 1.0);
                Assert.True(r.Errors.Count == 0, $"тик {t}: " + string.Join("; ", r.Errors.Take(3)));
                var m = Masses(state, sep.Id, n);
                for (int i = 0; i < n; i++)
                {
                    double d = Math.Abs(m[i] - m0[i]);
                    if (d > worst) { worst = d; worstI = i; worstT = t; }
                }
            }
            Assert.True(worst <= 1e-9,
                $"изолированный объём без связей: масса изменилась на {worst:E3} кг (компонент {worstI}, тик {worstT}) — рождение или утечка массы");
        }

        // ---- МБ02: уровень нулевой -> отток нулевой (П1ж). Плюс защита от ложно-зелёного ----
        [Fact]
        public void MB02_EmptyVessel_NoOutflow()
        {
            int iw = IdxOf("Вода"), ig = IdxOf("Метан"), n = ComponentLibrary.MaxComponents;
            var sep = Sep("МБ-дренаж", 0.30, 0.2, iw, ig);
            var sink = Term("МБ-приёмник", 0.05, iw);
            var c = Pipe("МБ-дренаж-труба", sep, sep.Nozzles[0], sink, sink.Nozzles[0], 0.1, 5.0);
            var objs = new List<SceneObject> { sep, sink };
            var conns = new List<SceneConnection> { c };
            var st = St(); var state = new SimulationState();

            int emptyTicks = 0; double worstQ = 0.0; int worstT = -1;
            double maxQever = 0.0; double lvlMin = double.MaxValue;
            for (int t = 1; t <= 600; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, st, state, 1.0);
                Assert.True(r.Errors.Count == 0, $"тик {t}: " + string.Join("; ", r.Errors.Take(3)));
                var m = Masses(state, sep.Id, n);
                for (int i = 0; i < n; i++)
                    Assert.True(m[i] >= -1e-12, $"тик {t}: отрицательная масса компонента {i}: {m[i]:E3} кг");
                if (sep.LiquidLevel < lvlMin) lvlMin = sep.LiquidLevel;
                var e = r.FindEdge(c.Id);
                double q = (e != null) ? Math.Abs(e.Q) : 0.0;
                if (q > maxQever) maxQever = q;
                if (sep.LiquidLevel <= 1e-9)
                {
                    emptyTicks++;
                    if (q > worstQ) { worstQ = q; worstT = t; }
                }
            }
            Assert.True(maxQever > 1e-9,
                $"сцена мертва: дренажа не было ни на одном тике (max|Q|={maxQever:E3}, минимальный уровень {lvlMin:0.######}) — инвариант не проверен");
            Assert.True(worstQ <= 1e-9,
                $"уровень нулевой, а отток продолжается: max|Q|={worstQ:E3} м3/с на тике {worstT} (тиков с пустым уровнем {emptyTicks}, минимальный уровень {lvlMin:0.######})");
        }

        // ---- МБ03: знаковая согласованность расхода и изменения инвентаря ----
        // Не монотонность: при возврате из трубы масса ёмкости может расти законно.
        // Закон: отток наружу -> масса не растёт; приток внутрь -> масса не падает.
        [Fact]
        public void MB03_FlowSignMatchesInventoryChange()
        {
            int iw = IdxOf("Вода"), ig = IdxOf("Метан"), n = ComponentLibrary.MaxComponents;
            var sep = Sep("МБ-знак", 0.30, 0.2, iw, ig);
            var sink = Term("МБ-приёмник2", 0.05, iw);
            var c = Pipe("МБ-знак-труба", sep, sep.Nozzles[0], sink, sink.Nozzles[0], 0.1, 5.0);
            var objs = new List<SceneObject> { sep, sink };
            var conns = new List<SceneConnection> { c };
            var st = St(); var state = new SimulationState();

            HydraulicEngine.SimulateTick(objs, conns, st, state, 1.0);
            double prev = Total(Masses(state, sep.Id, n));
            double worstBad = 0.0; int worstT = -1; double worstQ = 0.0, worstDm = 0.0;
            for (int t = 2; t <= 600; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, st, state, 1.0);
                Assert.True(r.Errors.Count == 0, $"тик {t}: " + string.Join("; ", r.Errors.Take(3)));
                double now = Total(Masses(state, sep.Id, n));
                double dm = now - prev; prev = now;
                var e = r.FindEdge(c.Id);
                if (e == null) continue;
                // Q > 0 течёт A->B; A — сепаратор (FromId), значит Q>0 = отток из ёмкости.
                double qOut = e.Q;
                double bad = (qOut > 1e-9) ? dm : ((qOut < -1e-9) ? -dm : 0.0);
                if (bad > worstBad) { worstBad = bad; worstT = t; worstQ = qOut; worstDm = dm; }
            }
            Assert.True(worstBad <= 1e-9,
                $"знак расхода противоречит изменению инвентаря: тик {worstT}, Q={worstQ:E3} м3/с, dM={worstDm:E3} кг (нарушение {worstBad:E3} кг)");
        }

        // ---- МБ04: последовательная цепь -> единый расход (замечание Димы П5е) ----
        // Каскад КТ -> насос -> труба -> насос -> труба -> КТ, отводов нет.
        // Закон неразрывности: в установившемся режиме расход ОДИН на всех рёбрах цепи.
        // Замер Димы: 65 на всасе, 66 на насосе, 30 после, дальше 0 — разрыв баланса.
        [Fact]
        public void MB04_SeriesChain_SingleFlowThroughAllEdges()
        {
            int iw = IdxOf("Вода");
            var ktA = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "МБ04-КТ-А", Pressure = 1.0, Temperature = 20.0 };
            ktA.Composition[iw] = 100.0;
            var p1 = new SceneObject { Kind = ObjectKind.Pump, Name = "МБ04-Насос-1", PumpMaxFlow = 200.0, PumpMaxDp = 4.0, PumpRunning = true, PumpDutyPercent = 100.0 }; // v58.9.50: вне клампа перегрузки
            var p2 = new SceneObject { Kind = ObjectKind.Pump, Name = "МБ04-Насос-2", PumpMaxFlow = 200.0, PumpMaxDp = 4.0, PumpRunning = true, PumpDutyPercent = 100.0 }; // v58.9.50: вне клампа перегрузки
            var ktB = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "МБ04-КТ-Б", Pressure = 0.5, Temperature = 20.0 };
            ktB.Composition[iw] = 100.0;
            foreach (var o in new[] { ktA, p1, p2, ktB }) o.EnsureDefaultNozzles();

            var c1 = Pipe("МБ04-Труба-1", ktA, ktA.Nozzles[0], p1, p1.Nozzles.First(n => n.Role == NozzleRole.PumpIn), 0.1, 10.0);
            var c2 = Pipe("МБ04-Труба-2", p1, p1.Nozzles.First(n => n.Role == NozzleRole.PumpOut), p2, p2.Nozzles.First(n => n.Role == NozzleRole.PumpIn), 0.1, 10.0);
            var c3 = Pipe("МБ04-Труба-3", p2, p2.Nozzles.First(n => n.Role == NozzleRole.PumpOut), ktB, ktB.Nozzles[0], 0.1, 10.0);

            var objs = new List<SceneObject> { ktA, p1, p2, ktB };
            var conns = new List<SceneConnection> { c1, c2, c3 };
            var st = St(); var state = new SimulationState();

            // v58.9.51: характер дрейфа — затухание или предельный цикл.
            // Сходимость решателя на каждом тике не гарантирует установившегося режима.
            HydraulicResult r = null;
            double[] qPrev = null; double drift = double.MaxValue;
            var hist = new System.Text.StringBuilder();
            int reversals = 0; double lastDelta = 0.0; string snap = "";
            for (int t = 1; t <= 400; t++)
            {
                r = HydraulicEngine.SimulateTick(objs, conns, st, state, 1.0);
                Assert.True(r.Errors.Count == 0, $"тик {t}: " + string.Join("; ", r.Errors.Take(3)));
                Assert.True(r.Converged, $"тик {t}: решатель не сошёлся — неразрывность проверять нельзя");
                var qNow = r.Edges.Select(e => Math.Abs(e.Q)).ToArray();
                if (qPrev != null && qPrev.Length == qNow.Length)
                {
                    double mx = qNow.Max(); double dv = 0.0; int iW = 0;
                    for (int i = 0; i < qNow.Length; i++)
                    { double d = Math.Abs(qNow[i] - qPrev[i]); if (d > dv) { dv = d; iW = i; } }
                    drift = (mx > 1e-12) ? dv / mx : 0.0;
                    double sd = qNow[iW] - qPrev[iW];
                    if (lastDelta != 0.0 && sd != 0.0 && Math.Sign(sd) != Math.Sign(lastDelta)) reversals++;
                    lastDelta = sd;
                }
                if (t == 50 || t == 100 || t == 200 || t == 300 || t == 400)
                {
                    hist.Append("т").Append(t).Append(" drift=").Append(drift.ToString("E3")).Append("; ");
                    var sb2 = new System.Text.StringBuilder();
                    foreach (var e in r.Edges) sb2.Append(e.ConnName).Append('=').Append((Math.Abs(e.Q) * 3600.0).ToString("0.###")).Append(' ');
                    snap = sb2.ToString();
                }
                qPrev = qNow;
            }
            // v58.9.52: Id сцены — проверка гипотезы недетерминизма от статического
            // счётчика Nozzle._idCounter при параллельном исполнении классов xUnit.
            string ids = string.Join(" | ", objs.Select(o => o.Name + "#" + o.Id + "[" + string.Join("/", o.Nozzles.Select(n => n.Name + ":" + n.Id)) + "]"));
            double molSum = 0.0;
            foreach (var kv in state.ObjectMoles) if (kv.Value != null) for (int i = 0; i < kv.Value.Length; i++) molSum += kv.Value[i];
            Assert.True(drift <= 1e-9,
                $"Id сцены: {ids}. Сумма молей: {molSum:E6}. Дрейф {drift:E3}, смен знака {reversals}. История: {hist}. Расходы (м3/ч): {snap}");

            var qs = r.Edges.Select(e => Math.Abs(e.Q)).ToList();
            double qMax = qs.Count > 0 ? qs.Max() : 0.0;
            Assert.True(qMax > 1e-6, $"цепь мертва: расхода нет ни на одном ребре (max|Q|={qMax:E3}) — инвариант не проверен");
            double worstDev = 0.0; string worstName = "";
            var sb = new System.Text.StringBuilder();
            foreach (var e in r.Edges)
            {
                double dev = Math.Abs(Math.Abs(e.Q) - qMax) / qMax;
                sb.Append(e.ConnName).Append('=').Append((Math.Abs(e.Q) * 3600.0).ToString("0.###")).Append(" м3/ч; ");
                if (dev > worstDev) { worstDev = dev; worstName = e.ConnName; }
            }
            Assert.True(worstDev <= 1e-6,
                $"неразрывность цепи нарушена: максимальное расхождение {worstDev:E3} на ребре '{worstName}'. Расходы: {sb}");
        }

        // ---- МБ04_диагностика цикла (v58.9.54): полный snapshot в файл для сравнения прогонов ----
        [Fact]
        public void MB04_DiagnoseCycle_WriteSnapshot()
        {
            int iw = IdxOf("Вода");
            var ktA = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "КТ-А", Pressure = 1.0, Temperature = 20.0 };
            ktA.Composition[iw] = 100.0;
            var p1 = new SceneObject { Kind = ObjectKind.Pump, Name = "Насос-1", PumpMaxFlow = 200.0, PumpMaxDp = 4.0, PumpRunning = true, PumpDutyPercent = 100.0 };
            var p2 = new SceneObject { Kind = ObjectKind.Pump, Name = "Насос-2", PumpMaxFlow = 200.0, PumpMaxDp = 4.0, PumpRunning = true, PumpDutyPercent = 100.0 };
            var ktB = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "КТ-Б", Pressure = 0.5, Temperature = 20.0 };
            ktB.Composition[iw] = 100.0;
            foreach (var o in new[] { ktA, p1, p2, ktB }) o.EnsureDefaultNozzles();

            var c1 = Pipe("Труба-1", ktA, ktA.Nozzles[0], p1, p1.Nozzles.First(n => n.Role == NozzleRole.PumpIn), 0.1, 10.0);
            var c2 = Pipe("Труба-2", p1, p1.Nozzles.First(n => n.Role == NozzleRole.PumpOut), p2, p2.Nozzles.First(n => n.Role == NozzleRole.PumpIn), 0.1, 10.0);
            var c3 = Pipe("Труба-3", p2, p2.Nozzles.First(n => n.Role == NozzleRole.PumpOut), ktB, ktB.Nozzles[0], 0.1, 10.0);

            var objs = new List<SceneObject> { ktA, p1, p2, ktB };
            var conns = new List<SceneConnection> { c1, c2, c3 };
            var st = St(); var state = new SimulationState();

            string path = System.IO.Path.Combine(System.AppDomain.CurrentDomain.BaseDirectory, "MB04_snap.txt");
            try { System.IO.File.AppendAllText(path, "=== ПРОГОН " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " ===\n"); } catch { }
            for (int t = 1; t <= 500; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, st, state, 1.0);
                if (t == 1 || t == 100 || t == 200 || t == 300 || t == 400 || t == 500)
                {
                    var sb = new System.Text.StringBuilder();
                    sb.Append("т").Append(t).Append(":\n");
                    sb.Append("  ObjectMoles:\n");
                    foreach (var kv in state.ObjectMoles)
                    {
                        string name = objs.FirstOrDefault(o => o.Id == kv.Key)?.Name ?? ("#" + kv.Key);
                        if (kv.Value == null) { sb.Append("    ").Append(name).Append(": null\n"); continue; }
                        sb.Append("    ").Append(name).Append(": [");
                        for (int i = 0; i < kv.Value.Length; i++)
                        {
                            if (i > 0) sb.Append(",");
                            sb.Append(kv.Value[i].ToString("E6"));
                        }
                        sb.Append("] sum=").Append(kv.Value.Sum().ToString("E6")).Append("\n");
                    }
                    sb.Append("  PipeInventories:\n");
                    // PipeInventory is a plain class (HydraulicEngine.cs:459), not an array — no Sum().
                    foreach (var kv in state.PipeInventories)
                        sb.Append("    ").Append(kv.Key).Append(": cells=").Append(kv.Value.Cells).Append(" X=").Append(kv.Value.X?.Length ?? 0).Append("\n");
                    sb.Append("  Edges (Q м3/с, connId):\n");
                    foreach (var e in r.Edges)
                        sb.Append("    ").Append(e.ConnId).Append(" ").Append(e.ConnName).Append(": Q=").Append(e.Q.ToString("E9")).Append("\n");
                    sb.Append("  Nodes (Pressure бар, Key):\n");
                    foreach (var n in r.Nodes)
                        sb.Append("    ").Append(n.Key).Append(": P=").Append(n.Pressure.ToString("0.########")).Append("\n");
                    try { System.IO.File.AppendAllText(path, sb.ToString()); } catch { }
                }
            }
            Assert.True(true, "snapshot записан в " + path);
        }

        // ---- МБ05 (v58.9.56, постановка владельца): скорость сведения баланса цепи ----
        // 8 узлов: источник 10 бар, приёмник 2 бар, 6 промежуточных. 7 труб РАЗНОГО
        // сопротивления. Жидкость (вода) — инерции нет, реальная схема реагирует сразу.
        // Критерий: число тиков до удержания расхождения входа/выхода ниже 5%, 1%, 0.5%.
        // Барьер считается пройденным при удержании 10 тиков подряд.
        [Fact]
        public void MB05_LongChain_BalanceConvergenceSpeed()
        {
            int iw = IdxOf("Вода");
            var src = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "МБ05-Источник", Pressure = 10.0, Temperature = 20.0 };
            src.Composition[iw] = 100.0;
            var dst = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "МБ05-Приёмник", Pressure = 2.0, Temperature = 20.0 };
            dst.Composition[iw] = 100.0;
            src.EnsureDefaultNozzles(); dst.EnsureDefaultNozzles();

            var objs = new List<SceneObject> { src };
            for (int i = 1; i <= 6; i++)
            {
                var n = new SceneObject { Kind = ObjectKind.Node, Name = "МБ05-Узел-" + i, Temperature = 20.0 };
                n.Composition[iw] = 100.0;
                n.Nozzles.Clear();
                n.Nozzles.Add(new Nozzle { Name = "in", Id = 1000 + i * 2, Role = NozzleRole.Generic, HeightFrac = 0.5f, Diameter = 0.1, MaxConnections = int.MaxValue });
                n.Nozzles.Add(new Nozzle { Name = "out", Id = 1001 + i * 2, Role = NozzleRole.Generic, HeightFrac = 0.5f, Diameter = 0.1, MaxConnections = int.MaxValue });
                objs.Add(n);
            }
            objs.Add(dst);

            double[] dd = { 0.10, 0.08, 0.12, 0.09, 0.11, 0.07, 0.10 };
            double[] ll = { 10.0, 25.0, 8.0, 40.0, 15.0, 30.0, 12.0 };
            var conns = new List<SceneConnection>();
            for (int i = 0; i < 7; i++)
            {
                var a = objs[i]; var b = objs[i + 1];
                var na = (i == 0) ? a.Nozzles[0] : a.Nozzles.First(n => n.Name == "out");
                var nb = (i == 6) ? b.Nozzles[0] : b.Nozzles.First(n => n.Name == "in");
                conns.Add(Pipe("МБ05-Труба-" + (i + 1), a, na, b, nb, dd[i], ll[i]));
            }

            var st = St(); var state = new SimulationState();
            int[] barrierTicks = { -1, -1, -1 };
            double[] barrier = { 0.05, 0.01, 0.005 };
            int[] hold = { 0, 0, 0 };
            double worstImb = 0; double qInLast = 0, qOutLast = 0;
            var hist = new System.Text.StringBuilder();

            for (int t = 1; t <= 600; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, st, state, 1.0);
                Assert.True(r.Errors.Count == 0, $"тик {t}: " + string.Join("; ", r.Errors.Take(3)));
                var eIn = r.FindEdge(conns[0].Id);
                var eOut = r.FindEdge(conns[6].Id);
                double qIn = eIn != null ? Math.Abs(eIn.Q) : 0.0;
                double qOut = eOut != null ? Math.Abs(eOut.Q) : 0.0;
                qInLast = qIn; qOutLast = qOut;
                double scale = Math.Max(qIn, qOut);
                double imb = scale > 1e-12 ? Math.Abs(qIn - qOut) / scale : 0.0;
                if (t > 1) worstImb = Math.Max(worstImb, imb);
                for (int k = 0; k < 3; k++)
                {
                    if (barrierTicks[k] >= 0) continue;
                    if (imb <= barrier[k]) { hold[k]++; if (hold[k] >= 10) barrierTicks[k] = t - 9; }
                    else hold[k] = 0;
                }
                if (t == 1 || t == 2 || t == 5 || t == 10 || t == 20 || t == 50 || t == 100 || t == 300 || t == 600)
                    hist.Append("т").Append(t).Append(" imb=").Append(imb.ToString("E3")).Append("; ");
            }

            string rep = $"МБ05 база: барьер 5% пройден на тике {barrierTicks[0]}, 1% — {barrierTicks[1]}, 0.5% — {barrierTicks[2]}. "
                + $"Вход={qInLast * 3600.0:0.###} м3/ч, выход={qOutLast * 3600.0:0.###} м3/ч, худшее расхождение после 1-го тика {worstImb:E3}. История: {hist}";
            try { System.IO.File.WriteAllText(System.IO.Path.Combine(System.AppDomain.CurrentDomain.BaseDirectory, "MB05_chain.txt"), rep + "\n"); } catch { }
            Assert.True(barrierTicks[0] >= 0, "баланс цепи не свелся даже до 5% за 600 тиков. " + rep);
        }

        // ---- ПРОВЕРКА ПРАВКИ 29: признак схемы ТО меняет нагрузку ----
        // Закон: при равных водяных эквивалентах противоток передаёт больше тепла,
        // чем прямоток, при той же поверхности. Признак обязан это воспроизводить.
        [Fact]
        public void HX66_CounterFlowOverride_ChangesDuty()
        {
            int iw = IdxOf("Вода");
            Func<bool?, double> run = (ov) =>
            {
                var sh = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "ГХ-ист", Pressure = 2.0, Temperature = 100.0 };
                var sc = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "ХХ-ист", Pressure = 2.0, Temperature = 20.0 };
                var dh = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "ГХ-при", Pressure = 1.0, Temperature = 20.0 };
                var dc = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "ХХ-при", Pressure = 1.0, Temperature = 20.0 };
                var hx = new SceneObject { Kind = ObjectKind.HeatExchanger, Name = "ГХ-ТО", Temperature = 20.0, HxKF = 8000.0, HxThermalInertiaSeconds = 0.0, HxCounterFlowOverride = ov };
                foreach (var o in new[] { sh, sc, dh, dc, hx }) { o.Composition[iw] = 100.0; o.EnsureDefaultNozzles(); }
                var objs = new List<SceneObject> { sh, sc, hx, dh, dc };
                var conns = new List<SceneConnection>
                {
                    Pipe("ГХ-вх", sh, sh.Nozzles[0], hx, hx.Nozzles.First(n => n.Role == NozzleRole.HxHotIn), 0.02, 5.0),
                    Pipe("ГХ-вых", hx, hx.Nozzles.First(n => n.Role == NozzleRole.HxHotOut), dh, dh.Nozzles[0], 0.02, 5.0),
                    Pipe("ХХ-вх", sc, sc.Nozzles[0], hx, hx.Nozzles.First(n => n.Role == NozzleRole.HxColdIn), 0.02, 5.0),
                    Pipe("ХХ-вых", hx, hx.Nozzles.First(n => n.Role == NozzleRole.HxColdOut), dc, dc.Nozzles[0], 0.02, 5.0)
                };
                var st = St(); var state = new SimulationState();
                HydraulicResult r = null;
                for (int t = 1; t <= 200; t++) r = HydraulicEngine.SimulateTick(objs, conns, st, state, 1.0);
                if (r == null || !r.HxResults.TryGetValue(hx.Id, out var hr)) return double.NaN;
                return hr.DutyW;
            };
            double dCounter = run(true);
            double dParallel = run(false);
            Assert.True(!double.IsNaN(dCounter) && !double.IsNaN(dParallel),
                "ТО не посчитан ни в одном варианте (нагрузка NaN) — проверить подключение четырёх штуцеров");
            Assert.True(dCounter > 1.0, $"противоток: нагрузка нулевая ({dCounter:0.###} Вт) — ТО не работает");
            var rep66 = $"признак: противоток={true}, прямоток={false}; нагрузка {dCounter:0.###} / {dParallel:0.###} Вт";
            Assert.True(dParallel < dCounter * 0.98,
                $"признак схемы НЕ влияет на нагрузку: противоток {dCounter:0.###} Вт, прямоток {dParallel:0.###} Вт — разница менее 2%. {rep66}");
        }

        // ---- ПРОВЕРКА ПРАВКИ 30: чистая вода в составе при нулевом WaterLevel ----
        // Замечание Димы П1г. Жидкость — толуол, вода только в Composition,
        // WaterLevel=0. Штуцер погружён. Вода обязана быть в составе узла.
        [Fact]
        public void W66_WaterInComposition_ReachesNozzle()
        {
            int iw = IdxOf("Вода");
            int itol = -1;
            for (int i = 0; i < ComponentLibrary.MaxComponents && i < ComponentLibrary.Items.Count; i++)
                if (string.Equals(ComponentLibrary.NameAt(i), "Толуол", StringComparison.OrdinalIgnoreCase)) { itol = i; break; }
            Assert.True(itol >= 0, "в библиотеке нет толуола");
            var sep = Sep("В66-ёмкость", 0.0, 1.0, iw, iw); // v58.9.68: старт ПУСТОЙ — вода только с притока
            // v58.9.67: случай Димы — вода ПРИХОДИТ с притоком, а не задана в Composition.
            // Добавляем входной штуцер и питающий терминал с водой.
            sep.Nozzles.Add(new Nozzle { Name = "in66", Id = 7701, Role = NozzleRole.Generic, HeightFrac = 0.90f, Diameter = 0.05, MaxConnections = int.MaxValue });
            var feed = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "В66-источник", Pressure = 3.0, Temperature = 20.0 };
            feed.Composition[iw] = 100.0;
            feed.EnsureDefaultNozzles();
            sep.WaterLevel = 0.0;
            sep.WaterComposition = new List<double>(new double[ComponentLibrary.MaxComponents]);
            for (int i = 0; i < sep.LiquidComposition.Count; i++) sep.LiquidComposition[i] = 0.0;
            sep.LiquidComposition[itol] = 100.0;
            for (int i = 0; i < sep.Composition.Count; i++) sep.Composition[i] = 0.0;
            sep.Composition[iw] = 100.0;
            var sink = Term("В66-приёмник", 0.05, iw);
            var c = Pipe("В66-дренаж", sep, sep.Nozzles[0], sink, sink.Nozzles[0], 0.005, 5.0); // v58.9.68: малый дренаж, уровень не уходит ниже штуцера
            var cIn = Pipe("В66-приток", feed, feed.Nozzles[0], sep, sep.Nozzles.First(n => n.Name == "in66"), 0.01, 5.0);
            var objs = new List<SceneObject> { feed, sep, sink };
            var conns = new List<SceneConnection> { cIn, c };
            var st = St(); var state = new SimulationState();
            HydraulicResult r = null;
            for (int t = 1; t <= 300; t++) r = HydraulicEngine.SimulateTick(objs, conns, st, state, 1.0);
            // v2.3-п1.2 (§5): слитой узел — состав конца дренажного штюцера через производную фазу
            // по геометрии (вода-слой снизу доходит до нижнего штюцера). Узла-штуцера больше нет.
            double[] xNoz66 = TemperaturePropagator.PhaseCompositionForNozzle(sep, sep.Nozzles[0].Id, st);
            Assert.True(xNoz66 != null && xNoz66.Sum() > 1e-9, "фаза дренажного штюцера не получена");
            double xw = (iw < xNoz66.Length) ? xNoz66[iw] : 0.0;
            Assert.True(xw > 0.5,
                $"вода не дошла до штуцера: x_вода={xw:0.####}, WaterLevel={sep.WaterLevel:0.#####}, LiquidLevel={sep.LiquidLevel:0.#####}, объём={sep.Volume:0.###} м3, порог слияния 0.3%={0.003 * sep.Volume:0.####} м3");
        }

        // ---- K69 (Dima P9v): gas heating on compression ----
        // Law: the compressor raises the discharge temperature above the suction temperature.
        // Polytropic: T_out = T_in*(1 + ((P_out/P_in)^((k-1)/k) - 1)/eta).
        [Fact]
        public void C69_Compressor_HeatsGasOnCompression()
        {
            int ig = -1;
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            for (int i = 0; i < ComponentLibrary.MaxComponents && i < ComponentLibrary.Items.Count; i++)
                if (string.Equals(ComponentLibrary.NameAt(i), "Этан", StringComparison.OrdinalIgnoreCase)) { ig = i; break; }
            Assert.True(ig >= 0, "в библиотеке нет этана");

            var src = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "К69-всас", Pressure = 1.0, Temperature = 20.0 };
            var dst = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "К69-нагн", Pressure = 2.0, Temperature = 20.0 };
            var cmp = new SceneObject { Kind = ObjectKind.Compressor, Name = "К69-компр", Temperature = 20.0,
                PumpRunning = true, PumpDutyPercent = 100.0, PumpMaxDp = 3.0, PumpMaxFlow = 100.0 };
            foreach (var o in new[] { src, dst, cmp }) { o.Composition[ig] = 100.0; o.EnsureDefaultNozzles(); }

            var cIn = Pipe("К69-труба-всас", src, src.Nozzles[0], cmp, cmp.Nozzles.First(n => n.Role == NozzleRole.PumpIn), 0.1, 5.0);
            var cOut = Pipe("К69-труба-нагн", cmp, cmp.Nozzles.First(n => n.Role == NozzleRole.PumpOut), dst, dst.Nozzles[0], 0.1, 5.0);
            var objs = new List<SceneObject> { src, cmp, dst };
            var conns = new List<SceneConnection> { cIn, cOut };
            var st = St(); var state = new SimulationState();

            HydraulicResult r = null;
            for (int t = 1; t <= 100; t++)
            {
                r = HydraulicEngine.SimulateTick(objs, conns, st, state, 1.0);
                Assert.True(r.Errors.Count == 0, $"тик {t}: " + string.Join("; ", r.Errors.Take(3)));
            }
            var nIn = r.Nodes.FirstOrDefault(n => n.ObjId == cmp.Id && n.Role == NozzleRole.PumpIn);
            var nOut = r.Nodes.FirstOrDefault(n => n.ObjId == cmp.Id && n.Role == NozzleRole.PumpOut);
            Assert.True(nIn != null && nOut != null, "узлы всаса/нагнетания компрессора не найдены");
            var eOut = r.FindEdge(cOut.Id);
            double q = eOut != null ? Math.Abs(eOut.Q) * 3600.0 : 0.0;
            Assert.True(q > 1.0, $"компрессор не качает: Q={q:0.###} м3/ч — нагрев проверять не на чем");
            Assert.True(!double.IsNaN(nIn.Temperature) && !double.IsNaN(nOut.Temperature),
                $"температуры не посчитаны: всас={nIn.Temperature}, нагн={nOut.Temperature}");
            Assert.True(nOut.Temperature > nIn.Temperature + 10.0,
                $"нагрева от сжатия нет: T всас={nIn.Temperature:0.##} C, T нагн={nOut.Temperature:0.##} C, P всас={nIn.Pressure:0.###} бар, P нагн={nOut.Pressure:0.###} бар, Q={q:0.###} м3/ч (ожидание ~88 C при 1->2 бар)");
        }

        // ---- Е73: конвертер единиц (решение владельца Г3) ----
        // Числа выведены из ГОСТ 2939-63 и определений единиц, не подогнаны.
        [Fact]
        public void E73_UnitConversion_MatchesDefinitions()
        {
            // ГОСТ: при нормальных условиях нормальные кубы равны рабочим.
            double q = 100.0 / 3600.0;
            double n1 = DisplaySettings.ToNormalM3h(q, 1.01325, 20.0);
            Assert.True(Math.Abs(n1 - 100.0) < 1e-6, $"ГОСТ-точка: ожидалось 100 нм3/ч, получено {n1:0.######}");
            // Двойное абсолютное давление -> двойной нормальный расход.
            double n2 = DisplaySettings.ToNormalM3h(q, 2.0265, 20.0);
            Assert.True(Math.Abs(n2 - 200.0) < 1e-6, $"2 атм: ожидалось 200 нм3/ч, получено {n2:0.######}");
            // 0 C при нормальном давлении: 100*293.15/273.15 = 107.3205...
            double n3 = DisplaySettings.ToNormalM3h(q, 1.01325, 0.0);
            double exp3 = 100.0 * 293.15 / 273.15;
            Assert.True(Math.Abs(n3 - exp3) < 1e-6, $"0 C: ожидалось {exp3:0.######}, получено {n3:0.######}");
            // Давление
            Assert.True(Math.Abs(DisplaySettings.PressureIn(1.0, "кПа") - 100.0) < 1e-9, "бар->кПа");
            Assert.True(Math.Abs(DisplaySettings.PressureIn(10.0, "МПа") - 1.0) < 1e-9, "бар->МПа");
            Assert.True(Math.Abs(DisplaySettings.PressureIn(1.0, "кгс/см²") - 1.019716) < 1e-6, "бар->кгс/см2");
            Assert.True(Math.Abs(DisplaySettings.PressureIn(2.5, "бар") - 2.5) < 1e-12, "бар->бар");
            // Температура
            Assert.True(Math.Abs(DisplaySettings.TemperatureIn(20.0, "K") - 293.15) < 1e-9, "C->K");
            Assert.True(Math.Abs(DisplaySettings.TemperatureIn(100.0, "°F") - 212.0) < 1e-9, "C->F");
            Assert.True(Math.Abs(DisplaySettings.TemperatureIn(20.0, "°C") - 20.0) < 1e-12, "C->C");
            // Уровень и объём
            Assert.True(Math.Abs(DisplaySettings.LevelIn(1.5, "мм") - 1500.0) < 1e-9, "м->мм");
            Assert.True(Math.Abs(DisplaySettings.VolumeIn(2.0, "л") - 2000.0) < 1e-9, "м3->л");
            // Дефолты настроек = текущее поведение выносок.
            var s = new DisplaySettings();
            Assert.True(s.FlowUnit == "м³/ч" && s.PressureUnit == "бар" && s.TemperatureUnit == "°C"
                && s.LevelUnit == "м" && s.VolumeUnit == "м³", "дефолты единиц должны совпадать с текущими выносками");
        }

        // ---- Т79 (Дима П7): тепло доходит по трубе до следующего аппарата ----
        [Fact]
        public void T79_HotStream_ReachesDownstreamHx()
        {
            int iw = IdxOf("Вода");
            var sh = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Т79-гор-ист", Pressure = 2.0, Temperature = 100.0 };
            var sc = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Т79-хол-ист", Pressure = 2.0, Temperature = 20.0 };
            var dh = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Т79-гор-при", Pressure = 1.0, Temperature = 20.0 };
            var dc = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Т79-хол-при", Pressure = 1.0, Temperature = 20.0 };
            var hx = new SceneObject { Kind = ObjectKind.HeatExchanger, Name = "Т79-ТО", Temperature = 20.0, HxKF = 8000.0, HxThermalInertiaSeconds = 0.0 };
            foreach (var o in new[] { sh, sc, dh, dc, hx }) { o.Composition[iw] = 100.0; o.EnsureDefaultNozzles(); }
            var objs = new List<SceneObject> { sh, sc, hx, dh, dc };
            var conns = new List<SceneConnection>
            {
                Pipe("Т79-гор-вх", sh, sh.Nozzles[0], hx, hx.Nozzles.First(n => n.Role == NozzleRole.HxHotIn), 0.02, 100.0),
                Pipe("Т79-гор-вых", hx, hx.Nozzles.First(n => n.Role == NozzleRole.HxHotOut), dh, dh.Nozzles[0], 0.02, 5.0),
                Pipe("Т79-хол-вх", sc, sc.Nozzles[0], hx, hx.Nozzles.First(n => n.Role == NozzleRole.HxColdIn), 0.02, 5.0),
                Pipe("Т79-хол-вых", hx, hx.Nozzles.First(n => n.Role == NozzleRole.HxColdOut), dc, dc.Nozzles[0], 0.02, 5.0)
            };
            var st = St(); var state = new SimulationState();
            HydraulicResult r = null;
            for (int t = 1; t <= 300; t++) r = HydraulicEngine.SimulateTick(objs, conns, st, state, 1.0);
            var nHotIn = r.Nodes.FirstOrDefault(n => n.ObjId == hx.Id && n.Role == NozzleRole.HxHotIn);
            Assert.True(nHotIn != null, "узел горячего входа ТО не найден");
            Assert.True(!double.IsNaN(nHotIn.Temperature),
                "температура горячего входа ТО не посчитана (NaN) — тепло не дошло по трубе");
            Assert.True(nHotIn.Temperature > 50.0,
                $"тепло не дошло по трубе длиной 100 м: T горячего входа ТО={nHotIn.Temperature:0.##} C при источнике 100 C");
            Assert.True(r.HxResults.TryGetValue(hx.Id, out var hr) && hr.DutyW > 1.0,
                $"ТО не считает нагрузку при дошедшем тепле: T вх={nHotIn.Temperature:0.##} C");
        }

        // ---- Р90: кинетика реактора со скоростью в 1/ч (решение П4) ----
        [Fact]
        public void R90_Reactor_RatePerHour_ConvertsPerTick()
        {
            int iw = IdxOf("Вода");
            int im = -1;
            for (int i = 0; i < ComponentLibrary.MaxComponents && i < ComponentLibrary.Items.Count; i++)
                if (string.Equals(ComponentLibrary.NameAt(i), "Метан", StringComparison.OrdinalIgnoreCase)) { im = i; break; }
            Assert.True(im >= 0, "в библиотеке нет метана");
            var r = new SceneObject { Kind = ObjectKind.Reactor, Name = "Р90-реактор", VolumeOverride = 1.0, Temperature = 20.0, ReactorModel = "CSTR" };
            r.Composition[im] = 100.0; r.LiquidComposition[im] = 100.0;
            r.Reactions.Add(new ReactorReaction { FromIndex = im, ToIndex = iw, RatePerHour = 3600.0, NuFrom = 1.0, NuTo = 1.0 });
            r.EnsureDefaultNozzles();
            var kt = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Р90-кт", Pressure = 1.0, Temperature = 20.0 };
            kt.Composition[im] = 100.0; kt.EnsureDefaultNozzles();
            var objs = new List<SceneObject> { r, kt };
            // v58.9.91: связь нужна, иначе узлы реактора изолированы и ProcessNode
            // выходит до создания инвентаря. Диаметр 0.5 мм и длина 100 м дают
            // пренебрежимый обмен с терминалом за один тик.
            var conns = new List<SceneConnection>
            {
                Pipe("Р90-труба", kt, kt.Nozzles[0], r, r.Nozzles[0], 0.0005, 100.0)
            };
            var st = St(); st.SimMode = true; st.TimeStepSeconds = 1.0;
            var state = new SimulationState();
            HydraulicEngine.SimulateTick(objs, conns, st, state, 1.0);
            double[] mol;
            Assert.True(state.ObjectMoles.TryGetValue(r.Id, out mol) && mol != null, "инвентарь реактора не посчитан");
            double nM = (im < mol.Length) ? mol[im] : 0.0;
            double nW = (iw < mol.Length) ? mol[iw] : 0.0;
            // At RatePerHour=3600 (one turn per second) and dt=1s: frac = 1 - exp(-1) = 0.6321
            double expected90 = 1.0 - Math.Exp(-1.0);
            double ratio = nW / Math.Max(1e-9, nM + nW);
            Assert.True(Math.Abs(ratio - expected90) < 0.05,
                $"конверсия за тик отклоняется от 1-exp(-1)={expected90:0.####}: факт={ratio:0.####}, nM={nM:E3}, nW={nW:E3}");
        }

        // ---- П94: три режима газовой подушки (Я-3) ----
        // Закрытый верх = неподключённый штуцер: он изолирован, подушка не вентилируется.
        // Проверяются ЗАКОНЫ (рост/падение давления, затухание расхода), не абсолютные уровни.
        private static SceneObject Pad94(string name, double level, double pPad, int iw, int ig)
        {
            // v58.9.95: газ подушки задаётся ОТДЕЛЬНО. Водяной пар не держит давление
            // выше Psat — для проверки сжатия нужен неконденсируемый газ (метан).
            var o = Sep(name, level, pPad, iw, ig);
            o.Nozzles.Clear();
            o.Nozzles.Add(new Nozzle { Name = "top94", Id = 9401, Role = NozzleRole.Generic, HeightFrac = 0.95f, Diameter = 0.05, MaxConnections = int.MaxValue });
            o.Nozzles.Add(new Nozzle { Name = "bot94", Id = 9402, Role = NozzleRole.Generic, HeightFrac = 0.05f, Diameter = 0.05, MaxConnections = int.MaxValue });
            return o;
        }

        [Fact]
        public void P94a_PadCompression_StopsFill()
        {
            int iw = IdxOf("Вода");
            int im94a = IdxOf("Метан");
            var sep = Pad94("П94а-ёмкость", 0.20, 1.0, iw, im94a); // v58.9.95
            var src = Term("П94а-источник", 3.0, iw);
            // v58.9.96: диаметр под масштаб времени. Расход ∝ d^2.5; при 0.01
            // налив шёл бы 11000 тиков, при 0.08 — около 60. Порог не менялся.
            var c = Pipe("П94а-налив", src, src.Nozzles[0], sep, sep.Nozzles.First(n => n.Name == "bot94"), 0.08, 5.0);
            var objs = new List<SceneObject> { src, sep };
            var conns = new List<SceneConnection> { c };
            var st = St(); var state = new SimulationState();
            double p0 = sep.GasPressure;
            double qEarly = 0, qLate = 0;
            for (int t = 1; t <= 600; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, st, state, 1.0);
                var e = r.FindEdge(c.Id);
                double q = e != null ? Math.Abs(e.Q) : 0.0;
                if (t <= 50) qEarly += q;
                if (t > 550) qLate += q;
            }
            double p1 = sep.GasPressure;
            Assert.True(p1 > p0 + 0.05,
                $"подушка не сжалась при закрытом верхе: P {p0:0.####} -> {p1:0.####} бар, уровень {sep.LiquidLevel:0.#####}");
            Assert.True(qLate < 0.05 * Math.Max(qEarly, 1e-12),
                $"налив не заглох по противодавлению: расход ранний {qEarly:0.######}, поздний {qLate:0.######}, P {p0:0.####} -> {p1:0.####}, уровень {sep.LiquidLevel:0.#####}");
            Assert.True(sep.LiquidLevel < 0.95,
                $"ёмкость налилась до верха при закрытом газе: уровень {sep.LiquidLevel:0.#####}, P {p1:0.####} бар");
        }

        [Fact]
        public void P94b_PadExpansion_SlowsDrain()
        {
            int iw = IdxOf("Вода");
            int im94b = IdxOf("Метан");
            var sep = Pad94("П94б-ёмкость", 0.60, 1.0, iw, im94b); // v58.9.95
            var dst = Term("П94б-приёмник", 0.2, iw);
            // v58.9.96: диаметр под масштаб времени, 154x по расходу.
            var c = Pipe("П94б-дренаж", sep, sep.Nozzles.First(n => n.Name == "bot94"), dst, dst.Nozzles[0], 0.03, 5.0);
            var objs = new List<SceneObject> { sep, dst };
            var conns = new List<SceneConnection> { c };
            var st = St(); var state = new SimulationState();
            double p0 = sep.GasPressure;
            double qEarly = 0, qLate = 0;
            for (int t = 1; t <= 600; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, st, state, 1.0);
                var e = r.FindEdge(c.Id);
                double q = e != null ? Math.Abs(e.Q) : 0.0;
                if (t <= 50) qEarly += q;
                if (t > 550) qLate += q;
            }
            double p1 = sep.GasPressure;
            Assert.True(p1 < p0 - 0.005,
                $"подушка не расширилась при дренаже на закрытый верх: P {p0:0.####} -> {p1:0.####} бар, уровень {sep.LiquidLevel:0.#####}");
            Assert.True(qLate < qEarly,
                $"дренаж не замедлился: расход ранний {qEarly:0.######}, поздний {qLate:0.######}, P {p0:0.####} -> {p1:0.####}, уровень {sep.LiquidLevel:0.#####}");
        }

        [Fact]
        public void P94c_Vacuum_LimitedByVaporPressure()
        {
            int iw = IdxOf("Вода");
            var sep = Pad94("П94в-ёмкость", 0.60, 0.05, iw, iw); // v58.9.95: чисто водяная подушка
            var dst = Term("П94в-приёмник", 0.001, iw);
            var c = Pipe("П94в-дренаж", sep, sep.Nozzles.First(n => n.Name == "bot94"), dst, dst.Nozzles[0], 0.004, 5.0);
            var objs = new List<SceneObject> { sep, dst };
            var conns = new List<SceneConnection> { c };
            var st = St(); var state = new SimulationState();
            double pMin = double.MaxValue, qLate = 0;
            for (int t = 1; t <= 1200; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, st, state, 1.0);
                if (t > 100) pMin = Math.Min(pMin, sep.GasPressure);
                var e = r.FindEdge(c.Id);
                if (t > 1150) qLate += e != null ? Math.Abs(e.Q) : 0.0;
            }
            // Psat воды 20 C = 0.0234 бар АБС = 0.0234 - 1.01325 изб (отрицательное).
            // Закон: ниже давления насыщенного пар заполняет объём и давление не падает;
            // допустимый признак — либо давление держится, либо дренаж прекратился.
            // v58.9.95: пол по давлению насыщения воды 20 C = 0.0234 бар АБС,
            // в избыточных = 0.0234 - 1.01325 = -0.98985. Ниже вода вскипает и
            // давление не падает. Это ЗАЩИТНЫЙ эталон пола, не тест развития вакуума:
            // развитие разрежения требует физики вскипания — отдельный долг.
            const double pFloor94 = 0.0234 - 1.01325;
            bool holds = (pMin >= pFloor94 - 0.01) || (qLate < 1e-9);
            Assert.True(holds,
                $"вакуум не ограничен: минимум P={pMin:0.######} бар изб, поздний расход {qLate:0.########}, уровень {sep.LiquidLevel:0.#####} — физика вскипания при разрежении отсутствует");
        }

        // ---- Д97а: опознание базиса давления (запрос Р-1) ----
        [Fact]
        public void D97a_PressureBasis_TwoInitialPressures()
        {
            int iw = IdxOf("Вода"); int im = IdxOf("Метан");
            var sb = new System.Text.StringBuilder();
            sb.Append("D97a базис давления: level, P при P0=0.5 и P0=2.0\n");
            foreach (double p0 in new[] { 0.5, 2.0 })
            {
                var sep = Pad94("Д97а", 0.20, p0, iw, im);
                var src = Term("Д97а-ист", p0 + 2.0, iw);
                var c = Pipe("Д97а-налив", src, src.Nozzles[0], sep, sep.Nozzles.First(n => n.Name == "bot94"), 0.08, 5.0);
                var objs = new List<SceneObject> { src, sep };
                var conns = new List<SceneConnection> { c };
                var st = St(); var state = new SimulationState();
                sb.Append("P0=").Append(p0.ToString("0.###")).Append("\n");
                for (int t = 1; t <= 400; t++)
                {
                    HydraulicEngine.SimulateTick(objs, conns, st, state, 1.0);
                    if (t % 20 == 0)
                        sb.Append("  t=").Append(t).Append(" L=").Append(sep.LiquidLevel.ToString("0.######"))
                          .Append(" P=").Append(sep.GasPressure.ToString("0.######"))
                          .Append(" T=").Append(sep.Temperature.ToString("0.###")).Append("\n");
                }
            }
            string path = System.IO.Path.Combine(System.AppDomain.CurrentDomain.BaseDirectory, "D97a_basis.txt");
            try { System.IO.File.WriteAllText(path, sb.ToString()); } catch { }
            Assert.True(true, "D97a записан");
        }

        // ---- Д97б: независимый баланс по системе аппарат+труба (запрос Р-2) ----
        [Fact]
        public void D97b_IndependentBalance_AppPlusPipe()
        {
            int iw = IdxOf("Вода"); int im = IdxOf("Метан");
            double mw = ComponentLibrary.Items[iw].MolarMass;
            Func<double[], double> wW = (x) =>
            {
                if (x == null) return 0.0;
                double num = 0, den = 0;
                for (int i = 0; i < x.Length && i < ComponentLibrary.Items.Count; i++)
                { double m = x[i] * ComponentLibrary.Items[i].MolarMass; den += m; if (i == iw) num += m; }
                return den > 1e-12 ? num / den : 0.0;
            };
            var sb = new System.Text.StringBuilder();
            sb.Append("D97b независимый баланс: аппарат+труба, поток знаковый на терминалах\n");
            sb.Append("Три шага по dt, физическое время 10000 с. Остаток на 3000 и 10000 с.\n");
            // v58.9.102: компактная сводка для вывода (канал режет ~500 знаков)
            var r3k = new List<double>(); var r10k = new List<double>(); var f1s = new List<double>();
            var rels = new List<double>(); // v58.9.103: относительный остаток по каждому dt
            var brief = new System.Text.StringBuilder();
            foreach (double dt in new[] { 1.0, 0.5, 0.25 })
            {
                var sep = Pad94("Д97б", 0.50, 1.0, iw, im);
                var src = Term("Д97б-ист", 1.2, iw);
                var dst = Term("Д97б-при", 0.2, iw);
                var cIn = Pipe("Д97б-вход", src, src.Nozzles[0], sep, sep.Nozzles.First(n => n.Name == "top94"), 0.006, 5.0);
                var cOut = Pipe("Д97б-выход", sep, sep.Nozzles.First(n => n.Name == "bot94"), dst, dst.Nozzles[0], 0.015, 5.0);
                var objs = new List<SceneObject> { src, sep, dst };
                var conns = new List<SceneConnection> { cIn, cOut };
                var st = St(); st.TimeStepSeconds = dt;
                var state = new SimulationState();
                double mApp0 = 0, mPipe0 = 0, sumFlux = 0, clipMol = 0;
                double prevApp = double.NaN, prevPipe = double.NaN;
                double resid3000 = double.NaN; double resid100 = double.NaN, resid300 = double.NaN, resid1000 = double.NaN; // v58.9.163: накопленный resid на 100/300/1000 (требование владельца)
                double flux1 = 0; // v58.9.101: точный поток первого тика
                double maxJumpPipe = 0; int tickJump = -1;
                double maxRes = 0; int tickMaxRes = -1;
                var absRes = new List<double>();
                int N = (int)(10000 / dt);
                int mark3000 = (int)(3000 / dt); int mark100 = (int)(100 / dt), mark300 = (int)(300 / dt), mark1000 = (int)(1000 / dt); // v58.9.163
                // BUDcad 2.3-62 Блок 4.1: замер ВХОДНОГО канала по КОМПОНЕНТАМ (не только вода):
                // e.Q·ρ_ребра·x_i·dt (объёмный отчёт) против TickTransferMass[i] (факт моль-канала)
                // на тиках 1/2/10/100/1000/3000/10000; ρ_ребра против ρ-TT-канала (инвентаря).
                // Атрибуция 61: ρ_рёбер вход 992.956 / выход 991.386 против ρ инвентаря 993.012 —
                // остаток −2.78 кг/300 тиков (ZDiag_pad) — класс входного канала D97b.
                int maxC62 = ComponentLibrary.MaxComponents;
                var volIn62 = new double[maxC62];   // объёмный отчёт: Σ e.Q·ρ_ребра·x_i·dt
                var ttIn62 = new double[maxC62];    // TT-канал: Σ TickTransferMass[i] (если ребро имеет TT)
                var molIn62 = new double[maxC62];   // моль-инвентарь сеп: Σ Δ(mol_i)·M_i (факт прихода минус весь расход)
                var marks62 = new HashSet<int> { 1, 2, 10, 100, 1000, 3000, 10000 };
                var sb62 = new System.Text.StringBuilder();
                bool ttOnInlet62 = false; bool ttFirstTick62 = false;
                sb62.Append("v62-4.1 dt=").Append(dt.ToString("0.##")).Append(": входной канал по компонентам\n");
                sb62.Append("тик | Q | rho_ребра | TT_есть | vol_i(вода;метан) | tt_i | Δmol_i·M | ρ_inv(вода,T_яч)\n");
                double[] molPrev62 = null;
                sb.Append("dt=").Append(dt.ToString("0.##")).Append(" c, тиков ").Append(N).Append("\n");
                for (int t = 1; t <= N; t++)
                {
                    var r = HydraulicEngine.SimulateTick(objs, conns, st, state, dt);
                    clipMol += r.ClippedMolesTotal;
                    double mApp = 0;
                    double[] mol;
                    if (state.ObjectMoles.TryGetValue(sep.Id, out mol) && mol != null && iw < mol.Length) mApp = mol[iw] * mw;
                    double mPipe = 0;
                    foreach (var kv in state.PipeInventories)
                    {
                        var pi = kv.Value;
                        if (pi == null || pi.X == null || pi.Rho == null) continue;
                        for (int c2 = 0; c2 < pi.Cells && c2 < pi.X.Length && c2 < pi.Rho.Length; c2++)
                        {
                            double[] x = pi.X[c2];
                            if (x == null || iw >= x.Length) continue;
                            double mAvg = 0;
                            for (int i = 0; i < x.Length && i < ComponentLibrary.Items.Count; i++) mAvg += x[i] * ComponentLibrary.Items[i].MolarMass;
                            if (mAvg <= 1e-9) continue;
                            mPipe += (pi.Rho[c2] * pi.CellVolume / mAvg) * x[iw] * mw;
                        }
                    }
                    double flux = 0;
                    var eIn = r.FindEdge(cIn.Id);
                    if (eIn != null) flux += eIn.Q * eIn.Density * wW(eIn.MoleFractions);
                    var eOut = r.FindEdge(cOut.Id);
                    if (eOut != null) flux -= eOut.Q * eOut.Density * wW(eOut.MoleFractions);
                    // v62-4.1: входной канал по компонентам — объёмный отчёт против TT-канала.
                    if (eIn != null)
                    {
                        int idxIn62 = r.Edges.FindIndex(x => x.ConnId == cIn.Id);
                        double[] ttArr62 = null;
                        if (idxIn62 >= 0 && r.TickTransferMass.TryGetValue(idxIn62, out ttArr62) && ttArr62 != null)
                        {
                            if (t == 1) ttFirstTick62 = true;
                            ttOnInlet62 = true;
                            for (int i62 = 0; i62 < ttArr62.Length && i62 < maxC62; i62++) ttIn62[i62] += ttArr62[i62];
                        }
                        if (eIn.MoleFractions != null)
                            for (int i62 = 0; i62 < eIn.MoleFractions.Length && i62 < maxC62; i62++)
                                volIn62[i62] += eIn.Q * eIn.Density * eIn.MoleFractions[i62] * dt;
                    }
                    if (marks62.Contains(t))
                    {
                        double[] molNow62 = null;
                        if (state.ObjectMoles.TryGetValue(sep.Id, out molNow62) && molNow62 != null)
                        {
                            for (int i62 = 0; i62 < molNow62.Length && i62 < maxC62; i62++)
                            {
                                double mi62 = (i62 < ComponentLibrary.Items.Count) ? ComponentLibrary.Items[i62].MolarMass : 0.0;
                                double dNow62 = molNow62[i62] * mi62;
                                if (molPrev62 != null) molIn62[i62] += dNow62 - molPrev62[i62];
                            }
                            molPrev62 = (double[])molNow62.Clone();
                            for (int i62 = 0; i62 < molNow62.Length && i62 < maxC62; i62++) molPrev62[i62] *= (i62 < ComponentLibrary.Items.Count) ? ComponentLibrary.Items[i62].MolarMass : 0.0;
                        }
                        double tCell62 = state.CellTemperatures.TryGetValue(sep.Id, out var tC62) ? tC62 : sep.Temperature;
                        double[] xW62 = new double[maxC62]; xW62[iw] = 1.0;
                        double rhoInv62 = HydraulicEngine.CalculateLiquidDensity(xW62, tCell62);
                        double qIn62 = (eIn != null) ? eIn.Q : double.NaN;
                        double rhoEdge62 = (eIn != null) ? eIn.Density : double.NaN;
                        sb62.Append(t).Append(" | ").Append(qIn62.ToString("0.######")).Append(" | ").Append(rhoEdge62.ToString("0.###"))
                           .Append(" | ").Append(ttOnInlet62 ? (ttFirstTick62 ? "TT с тика 1" : "TT НЕ с тика 1") : "TT НЕТ")
                           .Append(" | vol_i: w=").Append(volIn62[iw].ToString("0.###")).Append(" m=").Append(volIn62[im].ToString("0.###"))
                           .Append(" | tt_i: w=").Append(ttIn62[iw].ToString("0.###")).Append(" m=").Append(ttIn62[im].ToString("0.###"))
                           .Append(" | Δmol_i·M: w=").Append(molIn62[iw].ToString("0.###")).Append(" m=").Append(molIn62[im].ToString("0.###"))
                           .Append(" | ρ_inv=").Append(rhoInv62.ToString("0.###"))
                           .Append(" | Δ(w: vol−mol)=").Append((volIn62[iw] - molIn62[iw]).ToString("0.###"))
                           .Append(" | T_яч=").Append(tCell62.ToString("0.###")).Append("\n");
                    }
                    // v58.9.100: база берётся ПОСЛЕ тика 1, поэтому поток тика 1
                    // не входит в интеграл — иначе односторонняя невязка ~flux_1*dt.
                    if (t == 1) { mApp0 = mApp; mPipe0 = mPipe; flux1 = flux; }
                    else sumFlux += flux * dt;
                    if (!double.IsNaN(prevApp))
                    {
                        double res = Math.Abs((mApp - prevApp) + (mPipe - prevPipe) - flux * dt);
                        absRes.Add(res);
                        if (res > maxRes) { maxRes = res; tickMaxRes = t; }
                        double jp = Math.Abs(mPipe - prevPipe);
                        if (jp > maxJumpPipe) { maxJumpPipe = jp; tickJump = t; }
                    }
                    prevApp = mApp; prevPipe = mPipe;
                    if (t == mark100) resid100 = (mApp - mApp0) + (mPipe - mPipe0) - sumFlux; if (t == mark300) resid300 = (mApp - mApp0) + (mPipe - mPipe0) - sumFlux; if (t == mark1000) resid1000 = (mApp - mApp0) + (mPipe - mPipe0) - sumFlux; // v58.9.163
                    if (t == mark3000) resid3000 = (mApp - mApp0) + (mPipe - mPipe0) - sumFlux;
                }
                absRes.Sort();
                double med = absRes.Count > 0 ? absRes[absRes.Count / 2] : 0;
                double p90 = absRes.Count > 0 ? absRes[(int)(absRes.Count * 0.90)] : 0;
                double resid = (prevApp - mApp0) + (prevPipe - mPipe0) - sumFlux;
                sb.Append("  ИТОГ dt=").Append(dt.ToString("0.##"))
                  .Append(": resid_3000s=").Append(resid3000.ToString("0.######"))
                  .Append(" resid_10000s=").Append(resid.ToString("0.######")).Append(" resid_100s=").Append(resid100.ToString("0.######")).Append(" resid_300s=").Append(resid300.ToString("0.######")).Append(" resid_1000s=").Append(resid1000.ToString("0.######")) // v58.9.163
                  .Append(" ratio_10000_3000=").Append((resid / (Math.Abs(resid3000) > 1e-12 ? resid3000 : 1e-12)).ToString("0.###"))
                  .Append(" median=").Append(med.ToString("E6"))
                  .Append(" p90=").Append(p90.ToString("E6"))
                  .Append(" max=").Append(maxRes.ToString("E6")).Append(" @t=").Append(tickMaxRes)
                  .Append(" maxJumpPipe=").Append(maxJumpPipe.ToString("E6")).Append(" @t=").Append(tickJump)
                  .Append(" clipped_kmol=").Append(clipMol.ToString("0.######"))
                  .Append(" clipped_kg_water=").Append((clipMol * mw).ToString("0.######"))
                  .Append(" dM_pipe=").Append((prevPipe - mPipe0).ToString("0.######"))
                  .Append(" flux_int=").Append(sumFlux.ToString("0.###"))
                  .Append(" flux_first_tick=").Append(flux1.ToString("0.########"))
                  .Append(" shift_error_kg=").Append((flux1 * dt).ToString("0.######")).Append("\n");
                r3k.Add(resid3000); r10k.Add(resid); f1s.Add(flux1);
                rels.Add(Math.Abs(resid) / Math.Max(1e-9, Math.Abs(sumFlux))); // v58.9.103
                // v62-4.1: артефакт входного канала (до ассертов — замер доступен при падении)
                try { System.IO.File.WriteAllText(System.IO.Path.Combine(System.AppDomain.CurrentDomain.BaseDirectory, "D97b_inlet62_dt" + dt.ToString("0.##").Replace(',', '_') + ".txt"), sb62.ToString()); } catch { }
                brief.Append("dt").Append(dt.ToString("0.##"))
                     .Append(" r3=").Append(resid3000.ToString("0.####"))
                     .Append(" r10=").Append(resid.ToString("0.####"))
                     .Append(" rat=").Append((resid / (Math.Abs(resid3000) > 1e-12 ? resid3000 : 1e-12)).ToString("0.###"))
                     .Append(" f1=").Append(flux1.ToString("0.#####"))
                     .Append(" sh=").Append((flux1 * dt).ToString("0.#####"))
                     .Append(" p90=").Append(p90.ToString("E2"))
                     .Append(" clip=").Append(clipMol.ToString("0.###")).Append(" | ");
            }
            sb.Append("ЧТЕНИЕ: ratio_10000_3000 ~ 3.33 -> b накапливается линейно (лечить до сдачи);\n");
            sb.Append("~1.0 -> разовый вклад (можно отложить). clipped_kg_water ~ b -> причина урезание.\n");
            sb.Append("maxJumpPipe на одном тике ~0.24 кг при ёмкости 1.02 -> переполнение трубы, дефект.\n");
            string path = System.IO.Path.Combine(System.AppDomain.CurrentDomain.BaseDirectory, "D97b_balance.txt");
            try { System.IO.File.WriteAllText(path, sb.ToString()); } catch { }
            // v58.9.101: ОТЧЁТНЫЙ ПРОБЕГ. Падение намеренное — при зелёном ассерте
            // сообщение не печатается, и числа четыре раза терялись. Как только
            // коридор задан, заменить на обычный критерий.
            // v58.9.102: подгонка resid_3000 = b + a*dt^p по трём точкам.
            // u = 0.5^p = (r2-r3)/(r1-r2); p = ln(u)/ln(0.5); a = (r1-r2)/(1-u); b = r1-a.
            string fit = "fit_n/a";
            if (r3k.Count == 3)
            {
                double d1 = r3k[0] - r3k[1], d2 = r3k[1] - r3k[2];
                if (Math.Abs(d1) > 1e-9)
                {
                    double u = d2 / d1;
                    if (u > 1e-6 && u < 1 - 1e-6)
                    {
                        double pp = Math.Log(u) / Math.Log(0.5);
                        double aa = d1 / (1 - u);
                        double bb = r3k[0] - aa;
                        fit = "a=" + aa.ToString("0.####") + " b=" + bb.ToString("0.####") + " p=" + pp.ToString("0.###");
                    }
                    else fit = "fit_invalid u=" + u.ToString("0.####");
                }
            }
            // v58.9.103: приёмочный критерий вместо отчётного пробега.
            // Допуск владельца 0.1 % на НЕЗАВИСИМЫЙ баланс системы аппарат+труба:
            // остаток считается по изменению инвентарей и потоку на терминалах,
            // не по подшаговому списанию — проверка независима.
            // Замер: 0.0335…0.0379 % при dt=1/0.5/0.25, запас 2.6x.
            double worstRel = rels.Count > 0 ? rels.Max() : 1.0;
            Assert.True(worstRel <= 1e-3,
                "независимый баланс выше допуска 0.1%: " + (worstRel * 100).ToString("0.####")
                + "% || " + fit + " || " + brief.ToString());
        }

        // ---- Д105: детерминизм и изоляция шума (В-6, критерий советника) ----
        private static string StateFingerprint(List<SceneObject> objs, SimulationState st)
        {
            var sb = new System.Text.StringBuilder();
            // v58.9.105: ключом служит ИМЯ объекта, не Id. Id выдаёт статический
            // SceneObject._idCounter (SceneObject.cs:59), общий на процесс: при
            // параллельном исполнении классов xUnit он даёт разные номера одинаковым
            // сценам, и отпечаток расходится на физически идентичном состоянии.
            // Сравниваются только физические поля, побитово ("R").
            foreach (var o in objs.OrderBy(x => x.Name, StringComparer.Ordinal))
            {
                sb.Append(o.Name).Append(':').Append(o.LiquidLevel.ToString("R"))
                  .Append(',').Append(o.WaterLevel.ToString("R"))
                  .Append(',').Append(o.GasPressure.ToString("R"))
                  .Append(',').Append(o.Temperature.ToString("R")).Append('|');
                double[] n;
                if (st.ObjectMoles.TryGetValue(o.Id, out n) && n != null)
                    for (int i = 0; i < n.Length; i++) sb.Append(n[i].ToString("R")).Append(',');
                sb.Append(';');
            }
            return sb.ToString();
        }

        private static string RunNoiseProbe(bool noise, out string fp)
        {
            int iw = IdxOf("Вода"); int im = IdxOf("Метан");
            var sep = Sep("Д105-ёмкость", 0.50, 1.0, iw, im);
            var src = Term("Д105-ист", 1.5, iw);
            var dst = Term("Д105-при", 0.3, iw);
            var cIn = Pipe("Д105-вход", src, src.Nozzles[0], sep, sep.Nozzles[0], 0.02, 5.0);
            var cOut = Pipe("Д105-выход", sep, sep.Nozzles[0], dst, dst.Nozzles[0], 0.02, 5.0);
            var objs = new List<SceneObject> { src, sep, dst };
            var conns = new List<SceneConnection> { cIn, cOut };
            var st = St(); st.AddNoise = noise;
            var state = new SimulationState();
            string lastQ = "";
            for (int t = 1; t <= 200; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, st, state, 1.0);
                var e = r.FindEdge(cOut.Id);
                lastQ = e != null ? e.Q.ToString("R") : "na";
            }
            fp = StateFingerprint(objs, state);
            return lastQ;
        }

        [Fact]
        public void D105a_Determinism_NoNoise_BitExact()
        {
            string f1, f2;
            RunNoiseProbe(false, out f1);
            RunNoiseProbe(false, out f2);
            Assert.True(f1 == f2,
                "состояние не детерминировано при AddNoise=false — скрытый недетерминизм "
                + "(порядок обхода, параллелизм, иной генератор). Длина отпечатков "
                + f1.Length + " / " + f2.Length);
        }

        [Fact]
        public void D105b_NoiseIsolation_StateMustNotDependOnNoise()
        {
            string fOff, fOn;
            string qOff = RunNoiseProbe(false, out fOff);
            string qOn = RunNoiseProbe(true, out fOn);
            Assert.True(fOff == fOn,
                "шум течёт в СОСТОЯНИЕ: отпечатки при AddNoise=false и true различаются. "
                + "Q на выходе: off=" + qOff + " on=" + qOn + ". "
                + "Ожидание советника: состояние идентично, различаются только выноски. "
                + "Первое расхождение: " + FirstDiff(fOff, fOn));
        }

        private static string FirstDiff(string a, string b)
        {
            int n = Math.Min(a.Length, b.Length);
            for (int i = 0; i < n; i++)
                if (a[i] != b[i])
                {
                    int s = Math.Max(0, i - 40);
                    return "поз " + i + " off=[" + a.Substring(s, Math.Min(80, a.Length - s))
                         + "] on=[" + b.Substring(s, Math.Min(80, b.Length - s)) + "]";
                }
            return "длины " + a.Length + " / " + b.Length;
        }

        // ---- Р106: режим B — P подушки при L выше гейта 0.995 ----
        // Закон P = n*R*T/V_G, V_G = V*(1-L). При L0=0.90 и L=0.999:
        // P = P0*(0.10/0.001) = 100*P0 = 100 бар. Источник 150 бар, чтобы дойти.
        [Fact]
        public void P106_PadNearFull_PressureStaysSane()
        {
            int iw = IdxOf("Вода"); int im = IdxOf("Метан");
            var sep = Sep("Р106", 0.90, 1.0, iw, im);
            var src = Term("Р106-ист", 150.0, iw);
            // v58.9.107: d=0.03 вместо 0.08 — при 0.08 налив упирался в кламп
            // уровня 5%/тик и проскакивал все отметки за один тик.
            var c = Pipe("Р106-налив", src, src.Nozzles[0], sep, sep.Nozzles[0], 0.03, 5.0);
            var objs = new List<SceneObject> { src, sep };
            var conns = new List<SceneConnection> { c };
            var st = St(); st.AddNoise = false;
            double pStart109 = sep.GasPressure; // v58.9.109: база для проверки роста
            var state = new SimulationState();
            var marks = new double[] { 0.990, 0.995, 0.996, 0.998, 0.999 };
            var got = new double[marks.Length];
            var hit = new bool[marks.Length];
            var tr = new System.Text.StringBuilder();
            for (int t = 1; t <= 4000; t++)
            {
                HydraulicEngine.SimulateTick(objs, conns, st, state, 1.0);
                double L = sep.LiquidLevel, P = sep.GasPressure;
                for (int k = 0; k < marks.Length; k++)
                    if (!hit[k] && L >= marks[k])
                    {
                        hit[k] = true; got[k] = P;
                        tr.Append(marks[k].ToString("0.###")).Append("@t").Append(t)
                          .Append(" L=").Append(L.ToString("0.#####"))
                          .Append(" P=").Append(P.ToString("0.###")).Append(" | ");
                    }
            }
            string rep = tr + "конец L=" + sep.LiquidLevel.ToString("0.#####")
                       + " P=" + sep.GasPressure.ToString("0.###");
            Assert.True(hit.All(x => x), "не дошли до всех отметок: " + rep);
            Assert.True(got.All(p => !double.IsNaN(p) && !double.IsInfinity(p) && p > 0),
                "P не конечно/не положительно: " + rep);
            // v58.9.108: физический закон — НЕУБЫВАНИЕ P при подъёме уровня.
            // Строгое возрастание требовалось излишне: близкие отметки могут
            // сработать в одном тике с равным P. Падение P при росте L — дефект.
            bool mono = true;
            for (int k = 1; k < got.Length; k++) if (got[k] < got[k - 1]) mono = false;
            Assert.True(mono, "P падает при росте уровня (физически невозможно): " + rep);
            Assert.True(got[got.Length - 1] < 199.0, "P упёрлось в кламп 200 бар: " + rep);
            // v58.9.107: пол объёма запертого газа. При L->1 закон P=nRT/V_G дал бы
            // бесконечность; наблюдаемое P=100.234 при L=1 соответствует V_G=0.001*V.
            // Проверяем, что пол есть и давление конечно при полном заполнении.
            Assert.True(!double.IsNaN(sep.GasPressure) && !double.IsInfinity(sep.GasPressure)
                && sep.GasPressure > 0 && sep.GasPressure < 199.0,
                "при L=" + sep.LiquidLevel.ToString("0.#####") + " давление подушки не конечно "
                + "или упёрлось в кламп: P=" + sep.GasPressure.ToString("0.###")
                + " — пол объёма запертого газа не работает");
            // v58.9.109: неубывание проходит и при неподвижном P — проверяем ФАКТ роста.
            // Не зависит от того, в каких тиках взяты отметки. Замер: 1.0 -> 100.234.
            Assert.True(sep.GasPressure > pStart109 * 2.0,
                "давление подушки не выросло за прогон: было " + pStart109.ToString("0.###")
                + ", стало " + sep.GasPressure.ToString("0.###") + " при L="
                + sep.LiquidLevel.ToString("0.#####") + " — сжатия не произошло");
        }

        // ---- Т112 (v58.9.117): UA-потери — сравнение k=0 и k=100 в РАБОЧЕЙ сцене ----
        // Топология доказана прогоном v116: приток через bot94 (погружён),
        // отток через mid94 (0.30, погружён), Errors пусты, converged=true,
        // расход 30.8/32.5 м3/ч, узлы ёмкости 80 C. Приток через top94 (газовая
        // зона) даёт ноль — не используем.
        // Меряем ТЕМПЕРАТУРУ УЗЛОВ ёмкости (не TOut ребра: он показывает 20
        // при узлах 80 — отдельное наблюдение, к UA не относится).
        [Fact]
        public void T112_Cooling_TimescalesByCoeff()
        {
            int iw = IdxOf("Вода"); int im = IdxOf("Метан");
            var rep = new System.Text.StringBuilder();
            double t0_122 = double.NaN, t100_122 = double.NaN;   // v58.9.122
            double q100_122 = double.NaN, vol100_122 = double.NaN;
            rep.Append("Т112 v58.9.123: память в состоянии, 4000 тиков\n");
            foreach (double k in new[] { 0.0, 100.0 })
            {
                var sep = Pad94("Т112-ёмк", 0.50, 1.0, iw, im);
                sep.HeatLossCoeff = k;
                sep.Nozzles.Add(new Nozzle { Name = "mid94", Id = 9403, Role = NozzleRole.Generic,
                    HeightFrac = 0.30f, Diameter = 0.05, MaxConnections = int.MaxValue });
                var hot = Term("Т112-гор", 2.0, iw); hot.Temperature = 80.0;
                var cold = Term("Т112-хол", 1.0, iw); cold.Temperature = 20.0;
                var cIn = Pipe("Т112-вход", hot, hot.Nozzles[0], sep,
                    sep.Nozzles.First(n => n.Name == "bot94"), 0.05, 10.0);
                var cOut = Pipe("Т112-выход", sep,
                    sep.Nozzles.First(n => n.Name == "mid94"), cold, cold.Nozzles[0], 0.05, 10.0);
                var objs = new List<SceneObject> { hot, sep, cold };
                var conns = new List<SceneConnection> { cIn, cOut };
                var st = St(); st.AddNoise = false; st.AmbientTemperature = 20.0;
                var state = new SimulationState();
                double n500 = double.NaN, n1000 = double.NaN, n2000 = double.NaN;
                double q2000 = double.NaN, vol = double.NaN;
                for (int t = 1; t <= 4000; t++)   // v58.9.122: 9.2τ -> стационар
                {
                    var r = HydraulicEngine.SimulateTick(objs, conns, st, state, 1.0);
                    double tMax = double.NaN;
                    if (r.Nodes != null)
                        foreach (var n in r.Nodes)
                            if (n != null && n.ObjId == sep.Id && !double.IsNaN(n.Temperature))
                                tMax = double.IsNaN(tMax) ? n.Temperature : Math.Max(tMax, n.Temperature);
                    if (t == 500) n500 = tMax;
                    if (t == 1000) n1000 = tMax;
                    if (t == 4000)
                    {
                        n2000 = tMax;
                        var eO = r.FindEdge(cOut.Id);
                        q2000 = eO != null ? Math.Abs(eO.Q) * 3600.0 : double.NaN;
                        vol = sep.Volume;
                    }
                }
                if (k < 1.0) t0_122 = n2000;
                else { t100_122 = n2000; q100_122 = q2000; vol100_122 = vol; }
                rep.Append("  ДИАГ k=").Append(k.ToString("0.#")).Append(": ")
                   .Append(TemperaturePropagator.LastUaDiag120).Append("\n");
                rep.Append("k=").Append(k.ToString("0.#"))
                   .Append(" Tузл@500=").Append(n500.ToString("0.###"))
                   .Append(" @1000=").Append(n1000.ToString("0.###"))
                   .Append(" @2000=").Append(n2000.ToString("0.###"))
                   .Append(" Q=").Append(q2000.ToString("0.##"))
                   .Append(" V=").Append(vol.ToString("0.###"))
                   .Append(" L=").Append(sep.LiquidLevel.ToString("0.###")).Append("\n");
            }
            rep.Append("ЧТЕНИЕ: Tузл при k=100 НИЖЕ, чем при k=0 -> UA работает.\n");
            rep.Append("Одинаковы -> UA не доходит, ищем вентиль (V=0? reactEnergyHandled?).\n");
            rep.Append("V нужен для оценки UA = k*4.84*V^(2/3).\n");
            string p = System.IO.Path.Combine(System.AppDomain.CurrentDomain.BaseDirectory, "T112_v123.txt");
            try { System.IO.File.WriteAllText(p, rep.ToString()); } catch { }
            // v58.9.122: критерий по ЗАКОНУ, не по подогнанному числу.
            // Стационар баланса адвекции и потери: T_уст = (mcp*T_вх + UA*T_среды)/(mcp + UA).
            // mcp из замеренного расхода, UA = k*4.84*V^(2/3) — как в UaOf.
            // Ловит оба виденных дефекта: T=80 (UA не действует) и T=20 (память потеряна).
            double mcp122 = (q100_122 / 3600.0) * 997.0 * 4180.0;
            double ua122 = 100.0 * 4.84 * Math.Pow(vol100_122, 2.0 / 3.0);
            double tSs122 = (mcp122 * 80.0 + ua122 * 20.0) / (mcp122 + ua122);
            Assert.True(t0_122 > 79.0,
                "при k=0 температура должна быть температурой источника (~80): " + rep);
            Assert.True(Math.Abs(t100_122 - tSs122) <= 1.5,
                "температура при k=100 не совпала с законом баланса: факт "
                + t100_122.ToString("0.###") + ", закон " + tSs122.ToString("0.###")
                + " (mcp=" + mcp122.ToString("0") + " Вт/К, UA=" + ua122.ToString("0")
                + " Вт/К). " + rep);
        }
    }
}

