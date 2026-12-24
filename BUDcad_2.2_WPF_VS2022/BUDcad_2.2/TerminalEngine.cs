

// v60 (реестр п.120, полный Т3 — семантика владельца 01:2x 15.11): терминал = «микропроцессор»
// схемы. Чёрный ящик с уравнениями-строками a = f(b1..bn) (до 100 строковых корреляций в
// методе). Каждый тик ПОСЛЕ решения сети:
//   1) фактические расходы по портам (из решения, м³/ч со знаком);
//   2) величины (параметры + Q_/P_/T_ портов) → последовательное исполнение уравнений метода
//      (компилированное дерево, кэш по hash метода — без парсинга в тике);
//   3) выходные величины (P_/T_/Q_ out-портов) применяются: P/T — к границе следующего тика
//      (v1: терминал влияет на сеть через вычисленные P/T; Q_out сохраняется — в сеть не
//      вписывается, т.к. в решателе нет режима «заданный расход» — рекомендация владельцу);
//   4) РЕВЕРСЫ ЗАПРЕЩЕНЫ: поток против оговоренного направления порта → тревога (индикация
//      на объекте + warning в лог; строго заранее определённые входы и выходы).
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;

namespace TechScheme
{
    public static class TerminalEngine
    {
        // кэш компиляции: (hash метода) → скомпилированные выражения; пересборка при смене hash
        private sealed class CacheEntry { public string Hash; public List<CompiledBMethodExpr> Compiled; }
        private static readonly Dictionary<int, CacheEntry> _cache = new Dictionary<int, CacheEntry>();
                // v62 (R2): память секантного регулятора расхода «терминал|порт» → (P, Q) предыдущего тика
        private struct QCtrlState { public double P; public double Q; }
        private static readonly Dictionary<string, QCtrlState> _qctrl = new Dictionary<string, QCtrlState>(StringComparer.Ordinal);
        internal static void ClearQCtrl(int objectId) { var keys = _qctrl.Keys.Where(k => k.StartsWith(objectId.ToString(System.Globalization.CultureInfo.InvariantCulture) + "|", StringComparison.Ordinal)).ToList(); foreach (var k in keys) _qctrl.Remove(k); }

        /// <summary>Вычислить величины терминала за тик. Вызывается из SimulateTick после решения.</summary>
        public static void StepTerminals(List<SceneObject> objects, HydraulicResult res, List<SceneConnection> connections,
            double dt, List<string> warnings)
        {
            if (objects == null) return;
            foreach (var t in objects)
            {
                if (t == null || t.Kind != ObjectKind.CalcTerminal) continue;
                if (string.IsNullOrEmpty(t.TerminalMethodHash)) continue; // без метода — вне схемы
                try { StepTerminal(t, res, connections, warnings); }
                catch (Exception ex) { warnings?.Add("Терминал «" + t.Name + "»: ошибка расчёта метода — " + ex.Message); }
            }
        }

        private static void StepTerminal(SceneObject t, HydraulicResult res, List<SceneConnection> connections, List<string> warnings)
        {
            var ports = t.TerminalPorts ?? new List<TerminalPortSpec>();
            var paramsList = t.TerminalParams ?? new List<BMethodParam>();
            var exprs = t.TerminalMethodExprs ?? new List<BMethodExpr>();
            if (ports.Count == 0) return;

            // --- кэш компиляции по hash ---
            if (!_cache.TryGetValue(t.Id, out var ce) || ce.Hash != t.TerminalMethodHash)
            {
                var m = new BMethodManifest
                {
                    Format = 1,
                    Name = t.TerminalLabel ?? "",
                    Version = "runtime",
                    Ports = ports.Select(p => new BMethodPort { Name = p.Name, Direction = p.IsInput ? "in" : "out", Kind = p.Kind, Units = p.Units }).ToList(),
                    Params = paramsList.Select(p => new BMethodParam { Name = p.Name, Value = p.Value, Units = p.Units, Min = p.Min, Max = p.Max }).ToList(),
                    Exprs = exprs.Select(x => new BMethodExpr { Output = x.Output, Expression = x.Expression, Comment = x.Comment }).ToList()
                };
                var compiled = BMethodLoader.CompileAll(m, out var cerr);
                if (compiled == null)
                {
                    t.TerminalMethodErrors = cerr;
                    t.TerminalMethodStatus = "ошибка математики (тика)";
                    return;
                }
                ce = new CacheEntry { Hash = t.TerminalMethodHash, Compiled = compiled };
                _cache[t.Id] = ce;
            }

            // --- фактические расходы по портам (м³/ч со знаком) ---
            var portByName = ports.ToDictionary(p => p.Name, StringComparer.Ordinal);
            var pvByName = (t.TerminalPortValues ?? new List<TerminalPortValue>())
                .Where(v => v != null && !string.IsNullOrEmpty(v.PortName))
                .GroupBy(v => v.PortName).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            var flowM3h = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var p in ports) flowM3h[p.Name] = 0.0;
            if (connections != null && res != null)
                foreach (var c in connections)
                {
                    if (c == null) continue;
                    double q = 0.0;
                    var e = res.Edges.FirstOrDefault(x => x.ConnId == c.Id);
                    if (e != null) q = e.Q * 3600.0; // м³/с → м³/ч
                    // связь к in-порту: Q>0 = поток К терминалу (норма)
                    if (c.ToId == t.Id && !string.IsNullOrEmpty(c.ToPort) && portByName.ContainsKey(c.ToPort.Trim()))
                        flowM3h[c.ToPort.Trim()] = flowM3h.ContainsKey(c.ToPort.Trim()) ? q : q;
                    // связь от out-порта: Q>0 = поток ОТ терминала (норма)
                    else if (c.FromId == t.Id && !string.IsNullOrEmpty(c.FromPort) && portByName.ContainsKey(c.FromPort.Trim()))
                        flowM3h[c.FromPort.Trim()] = flowM3h.ContainsKey(c.FromPort.Trim()) ? q : q;
                }

            // --- канонический список величин (контракт CompileAll/VarNames) ---
            // v61 (ФИКС КОНТРАКТА): имена СТРОГО в порядке BMethodLoader.BuildVariables —
            // параметры + по каждому порту [алиас имени, Q_, P_, T_] + X1..X40 + Y1..Y40,
            // затем промежуточные Output'ы по порядку выражений. Расхождение порядка с
            // CompiledBMethodExpr.VarNames давало неверные значения величин в v60 (дефект
            // обнаружен при разведке v61: совпадал только индекс первого параметра).
            var names = new List<string>();
            foreach (var p in paramsList) if (!string.IsNullOrWhiteSpace(p.Name)) names.Add(p.Name.Trim());
            foreach (var p in ports) { names.Add(p.Name); names.Add("Q_" + p.Name); names.Add("P_" + p.Name); names.Add("T_" + p.Name); }
            for (int i = 1; i <= 40; i++) names.Add("X" + i);
            for (int i = 1; i <= 40; i++) names.Add("Y" + i);
            foreach (var ex in exprs)
            {
                string o = (ex?.Output ?? "").Trim();
                if (o.Length > 0 && !names.Contains(o)) names.Add(o);
            }
            var vals = new double[names.Count];
            var idxOf = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < names.Count; i++) idxOf[names[i]] = i;
            for (int i = 0; i < names.Count; i++) vals[i] = 0.0;
            // v62 (R3): переопределение значений параметров экземпляра имеет приоритет над методом
            var ovByName = (t.TerminalParamOverrides ?? new List<TerminalParamOverride>())
                .Where(x => x != null && !string.IsNullOrWhiteSpace(x.Name))
                .GroupBy(x => x.Name.Trim()).ToDictionary(g => g.Key, g => g.First().Value, StringComparer.Ordinal);
            foreach (var prm in paramsList)
                if (!string.IsNullOrWhiteSpace(prm.Name) && idxOf.TryGetValue(prm.Name.Trim(), out int ip))
                    vals[ip] = ovByName.TryGetValue(prm.Name.Trim(), out var ovv) ? ovv : prm.Value;
            // v61 (R1): X1..X40 — состав объекта терминала; дефолт Y = X (копия входа),
            // назначенные выражениями Y перезаписываются при исполнении
            for (int i = 1; i <= 40; i++)
            {
                if (idxOf.TryGetValue("X" + i, out int ix)) vals[ix] = (t.Composition != null && i <= t.Composition.Count) ? t.Composition[i - 1] : 0.0;
                if (idxOf.TryGetValue("Y" + i, out int iy)) vals[iy] = vals[ix];
            }
            foreach (var p in ports)
            {
                pvByName.TryGetValue(p.Name, out var pv);
                double P = pv != null && pv.P > 0 ? pv.P : Math.Max(0.05, t.Pressure);
                double T = pv != null && pv.T != 0 ? pv.T : t.Temperature;
                double qv = flowM3h.TryGetValue(p.Name, out var q2) ? q2 : 0.0;
                if (idxOf.TryGetValue("Q_" + p.Name, out int iq)) vals[iq] = qv;
                if (idxOf.TryGetValue(p.Name, out int ia)) vals[ia] = qv; // алиас имени порта = расход
                if (idxOf.TryGetValue("P_" + p.Name, out int iP)) vals[iP] = P;
                if (idxOf.TryGetValue("T_" + p.Name, out int iT)) vals[iT] = T;
            }

            // --- исполнение уравнений по порядку (чёрный ящик: до 100 строковых корреляций) ---
                        foreach (var cexpr in ce.Compiled)
            {
                double v = cexpr.Eval(vals);
                if (double.IsNaN(v) || double.IsInfinity(v))
                {
                    warnings?.Add("Терминал «" + t.Name + "»: выражение «" + cexpr.Output + "» дало не число — метод отклонён от сети (значение предыдущего тика сохранено).");
                    continue;
                }
                if (idxOf.TryGetValue(cexpr.Output, out int io)) vals[io] = v;
            }

            // --- запись выходных величин в величины портов (границы́ применят их в следующем тике) ---
            var assigned = ce.Compiled.Select(x => x.Output).ToHashSet(StringComparer.Ordinal);
            foreach (var p in ports.Where(x => !x.IsInput))
            {
                if (!pvByName.TryGetValue(p.Name, out var pvOut))
                {
                    pvOut = new TerminalPortValue { PortName = p.Name };
                    t.TerminalPortValues.Add(pvOut);
                    pvByName[p.Name] = pvOut;
                }
                // применяем только те величины, которые назначены выражениями метода.
                // v63 (добивка): клампы физически разумных диапазонов — конечное, но безумное
                // значение (например exp(400) ≈ 5e173) не должно доходить до границы сети
                // (NaN/Inf отсечены выше; без клампа переполнили бы решатель).
                if (assigned.Contains("P_" + p.Name) && idxOf.TryGetValue("P_" + p.Name, out int ip2))
                    pvOut.P = Math.Max(0.05, Math.Min(10000.0, vals[ip2])); // бар
                if (assigned.Contains("T_" + p.Name) && idxOf.TryGetValue("T_" + p.Name, out int it2))
                    pvOut.T = Math.Max(-273.15, Math.Min(5000.0, vals[it2])); // °C
                if (assigned.Contains("Q_" + p.Name) || assigned.Contains(p.Name))
                {
                    string qName = assigned.Contains("Q_" + p.Name) ? "Q_" + p.Name : p.Name;
                    if (idxOf.TryGetValue(qName, out int iq2)) pvOut.Q = Math.Max(-1e9, Math.Min(1e9, vals[iq2])); // м³/ч
                }
            }
            foreach (var p in ports.Where(x => x.IsInput))
            {
                if (!pvByName.TryGetValue(p.Name, out var pvIn))
                {
                    pvIn = new TerminalPortValue { PortName = p.Name };
                    t.TerminalPortValues.Add(pvIn);
                }
                pvIn.P = Math.Max(0.05, t.Pressure); pvIn.T = t.Temperature;
                if (flowM3h.TryGetValue(p.Name, out var qf)) pvIn.Q = qf;
            }

            // --- v61 (R1): выходной состав Y1..Y40 → Comp всех out-портов (с нормировкой) ---
            bool anyY = false;
            foreach (var x61 in exprs)
            {
                string o61 = (x61?.Output ?? "").Trim();
                if (o61.Length > 1 && o61[0] == 'Y' && int.TryParse(o61.Substring(1), out int yi61) && yi61 >= 1 && yi61 <= 40) { anyY = true; break; }
            }
            if (anyY)
            {
                var comp61 = new double[40];
                double sum61 = 0.0;
                for (int i = 1; i <= 40; i++)
                {
                    double v61 = idxOf.TryGetValue("Y" + i, out int iy61) ? vals[iy61] : 0.0;
                    if (double.IsNaN(v61) || double.IsInfinity(v61)) v61 = 0.0;
                    if (v61 < 0) v61 = 0; // кламп отрицательных долей
                    comp61[i - 1] = v61; sum61 += v61;
                }
                if (sum61 > 1e-12) for (int i = 0; i < 40; i++) comp61[i] /= sum61; // нормировка суммы
                else for (int i = 0; i < 40; i++) comp61[i] = 0.0;
                var list61 = comp61.ToList();
                foreach (var p in ports.Where(x => !x.IsInput))
                {
                    if (!pvByName.TryGetValue(p.Name, out var pvC)) { pvC = new TerminalPortValue { PortName = p.Name }; t.TerminalPortValues.Add(pvC); pvByName[p.Name] = pvC; }
                    pvC.Comp = list61;
                }
            }

            // --- v62 (R2): «заданный расход» — терминал вписывает вычисленный Q_out в сеть.
            // Механика v62: управление давлением границы out-порта по ошибке расхода
            // (итеративная подстройка P к Q_target за несколько тиков; жёсткий Q в матрице
            // решателя не вводится). При одновременно назначенных P_ и Q_ приоритет — Q
            // (P управляется регулятором). Только положительный Q_target (поток ИЗ терминала)
            // и при существующей связи от порта.
            foreach (var p in ports.Where(x => !x.IsInput))
            {
                if (!pvByName.TryGetValue(p.Name, out var pvQ)) continue;
                if (!assigned.Contains("Q_" + p.Name) && !assigned.Contains(p.Name)) continue;
                double qTarget = pvQ.Q;
                if (double.IsNaN(qTarget) || double.IsInfinity(qTarget) || qTarget <= 0) continue;
                bool hasLink = false;
                if (connections != null)
                    foreach (var cc in connections)
                        if (cc != null && cc.FromId == t.Id && string.Equals((cc.FromPort ?? "").Trim(), p.Name, StringComparison.Ordinal)) { hasLink = true; break; }
                if (!hasLink) continue;
                double qFact = flowM3h.TryGetValue(p.Name, out var qf2) ? qf2 : 0.0;
                double err62 = qTarget - qFact;
                double qRef = Math.Max(1.0, Math.Abs(qTarget));
                // секантная подстройка с памятью (v62): Q сверхчувствителен к P на слабых
                // связях — фиксированный шаг осциллирует; секанта сходится за несколько тиков
                string key62 = t.Id.ToString(System.Globalization.CultureInfo.InvariantCulture) + "|" + p.Name;
                double dP;
                if (_qctrl.TryGetValue(key62, out var m62) && Math.Abs(pvQ.P - m62.P) > 1e-9 && Math.Abs(qFact - m62.Q) > 1e-9)
                    dP = (pvQ.P - m62.P) * err62 / (qFact - m62.Q); // секантная: локальная чувствительность Q(P)
                else
                    dP = 0.15 * err62 / qRef;
                dP = Math.Max(-0.3, Math.Min(0.3, dP));
                // память: P ДО подстройки (последний применённый шаг) и Q текущего тика —
                // так следующий тик видит реальный шаг и ΔQ (иначе секанта не активируется)
                _qctrl[key62] = new QCtrlState { P = pvQ.P, Q = qFact };
                pvQ.P = Math.Max(0.05, pvQ.P + dP);
            }

            // --- РЕВЕРСЫ ЗАПРЕЩЕНЫ (индикация тревоги) ---
            var reversed = new List<string>();
            foreach (var c in connections ?? new List<SceneConnection>())
            {
                if (c == null) continue;
                var e = res.Edges.FirstOrDefault(x => x.ConnId == c.Id);
                if (e == null) continue;
                double q = e.Q;
                if (c.ToId == t.Id && !string.IsNullOrEmpty(c.ToPort) && portByName.ContainsKey(c.ToPort.Trim()) && q < -1e-9)
                    reversed.Add(c.ToPort.Trim()); // входной порт: поток ИЗ терминала — реверс
                else if (c.FromId == t.Id && !string.IsNullOrEmpty(c.FromPort) && portByName.ContainsKey(c.FromPort.Trim()) && q < -1e-9)
                    reversed.Add(c.FromPort.Trim()); // выходной порт: поток В терминал — реверс
            }
            var uniq = reversed.Distinct().ToList();
            var oldAlarm = t.TerminalReverseAlarm;
            t.TerminalReverseAlarm = uniq.Count > 0;
            var newPorts = uniq.Where(x => !(t.TerminalReversePorts ?? new List<string>()).Contains(x)).ToList();
            t.TerminalReversePorts = uniq;
            if (!oldAlarm && t.TerminalReverseAlarm && warnings != null)
                warnings.Add("Терминал «" + t.Name + "»: ТРЕВОГА — реверс потока на порту «" + string.Join(", ", uniq) + "». Направление против оговоренного: на входном порту поток должен идти В терминал, на выходном — ИЗ терминала.");
            else if (oldAlarm && !t.TerminalReverseAlarm && warnings != null)
                warnings.Add("Терминал «" + t.Name + "»: реверс устранён — потоки снова по оговоренным направлениям.");
        }
    }
}



