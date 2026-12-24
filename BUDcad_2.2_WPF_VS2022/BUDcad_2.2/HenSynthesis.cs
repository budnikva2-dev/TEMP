

// ==============================================================================
// HenSynthesis.cs — TASK_12, Направление Б (ПИНЧ-ПРОЕКТИРОВЩИК): из анализа — в СИНТЕЗ.
// НОВЫЙ ФАЙЛ (без правок r49; PinchEngine/HenLayout/PinchImport — НЕ тронуты).
//
// КОНЦЕПЦИЯ (см. отчёт §Б): три слоя синтеза, все — собственные детерминированные
// методы, БЕЗ внешних солверов:
//  1. MER-сеть: КАНОНИЧЕСКИЙ CP-метод Линнхоффа поверх целей PinchEngine.Target:
//     регионы строятся ОТ ПИНЧА наружу, спаривание по CP-правилу региона,
//     сплиты СВОЕЙ стороны региона. Инвариант зазора концов (старт = ΔTmin,
//     CP-правило сохраняет) даёт ΔT-осуществимость КАЖДОГО аппарата по построению,
//     а баланс региона — MER. Сверка с базовым PinchEngine.Design: лучший по
//     (осуществимость, MER, число аппаратов, нагрузка) — детерминированно.
//  2. Утилиты: транспортная LP (несколько утилит с ценами на остатки) — точный
//     алгоритм последовательных кратчайших путей; MILP-суперструктура НЕ нужна на
//     первом шаге: LP-оценка + эвристика, зазор честно показывается в отчёте.
//  3. Упрощение сети: разрыв контуров малой нагрузки сдвигом нагрузки по циклу с
//     ПОЛНОЙ переверификацией температур (ΔTmin) и MER — «первый порядок» с
//     проверкой пересчётом, без претензии на глобальную оптимальность.
//  4. РЕТРОФИТ существующей сети: гэп-анализ против целей, кандидаты (нарастить
//     нагрузку / новый аппарат), ранжирование по окупаемости (экономика —
//     плейсхолдеры, кейс-файл Кличе задаёт свои цены).
// ВЫХОД: PinchDesign — рендерится ГОТОВЫМ HenLayoutBuilder (контракт «не сортировать
// Exchangers» соблюдён: порядок аппаратов = порядок синтеза) + отчёт plain-language.
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;

namespace TechScheme
{
    /// <summary>Параметры синтеза HEN. Экономические константы — ПЛЕЙСХОЛДЕРЫ
    /// (ЭСП-кейс Кличе/лист «Маппинг» задаёт свои; здесь дефолты для сравнения вариантов).</summary>
    public sealed class HenSynthOptions
    {
        public double DtMin = 10.0;
        /// <summary>Кап автоматических сплитов на регион (как в PinchEngine.Design).</summary>
        public int MaxAutoSplits = 8;
        /// <summary>Допуск согласования нагрузок с целями, кВт (как PinchEngine.UtilityTolKW).</summary>
        public double UtilityTolKW = 0.01;
        /// <summary>Допуск ΔT при проверке аппаратов, K.</summary>
        public double DtEps = 1e-6;
        /// <summary>Минимальная нагрузка, ниже которой аппарат не создаётся, кВт.</summary>
        public double ExchangerMinDutyKW = 0.1;
        /// <summary>Разрывать ли контуры малой нагрузки.</summary>
        public bool RunLoopBreaker = true;
        public int LoopBreakerMaxRemovals = 8;
        /// <summary>Бюджет времени синтеза (мс); при исчерпании — лучший текущий результат.</summary>
        public double TimeBudgetMs = 5000.0;
        /// <summary>Коэффициент теплопередачи для оценки площади, кВт/м²·K (как PinchEngine.EvaluateTAC).</summary>
        public double UaKwM2K = 0.8;
        /// <summary>Часы работы в году для экономики.</summary>
        public double HoursPerYear = 8000.0;
        /// <summary>Экономика-плейсхолдеры (руб/год): capex = A + B·Area^C.</summary>
        public double CapexA = 15000.0;
        public double CapexB = 450.0;
        public double CapexExp = 0.8;
        /// <summary>Цены утилит по умолчанию (руб/кВт·ч), если у потока не задана своя.</summary>
        public double DefaultHeatingRubKwh = 1.2;
        public double DefaultCoolingRubKwh = 0.4;
        /// <summary>Максимум добавляемых аппаратов в ретрофите (минимальные изменения).</summary>
        public int RetrofitMaxAddedUnits = 5;
    }

    /// <summary>Результат синтеза: сеть (PinchDesign для HenLayoutBuilder) + метрики + отчёт.</summary>
    public sealed class HenSynthesisResult
    {
        public bool Valid;
        public List<string> Warnings = new List<string>();
        public PinchDesign Design;
        public PinchResult Target;
        public double QHminKW, QCminKW, RecoveryKW, TotalHotDutyKW, TotalColdDutyKW;
        public int ExchangerCount, UtilityCount, UnitCount;
        public double TotalAreaM2;
        public double UtilityCostRubPerYear;
        public double AnnualizedCapexRub;
        public bool MerPreserved;
        public string MatcherUsed = "";
        public double ElapsedMs;
        public List<string> ReportLines = new List<string>();
    }

    /// <summary>Слой 1: канонический CP-мэтчер MER-сети (Линнхофф; сплиты обеих сторон).</summary>
    internal static class MerMatcher
    {
        internal sealed class Branch
        {
            public int Id; public string Stream, Label;
            public double CP, TCur, TEnd, QRem;
            public bool Hot;
            public double Ts0, Tt0;
            /// <summary>Аппараты ветви в порядке создания (= порядок по температуре, контракт оси Р-17).</summary>
            public List<int> ChainExchangers = new List<int>();
        }

        /// <summary>Ветви последнего прогона (для LoopBreaker — цепочки аппаратов).</summary>
        internal static readonly List<Branch> _lastBranches = new List<Branch>();
        internal static readonly List<List<int>> _chains = new List<List<int>>();

        /// <summary>Синтезировать MER-сеть каноническим CP-методом: регионы строятся ОТ ПИНЧА
        /// наружу (над пинчем — восходящее потребление от pinchHot/pinchCold, под — нисходящее),
        /// спаривание по CP-правилу региона (над: CP_c ≥ CP_h; под: CP_c ≤ CP_h), сплиты СВОЕЙ
        /// стороны региона (над — горячий, под — холодный). Инвариант: зазор концов
        /// TCur_h−TCur_c стартует ровно с ΔTmin и при CP-правиле только растёт → каждый аппарат
        /// ΔT-осуществим ПО ПОСТРОЕНИЮ, а баланс региона гарантирует MER. Детерминизм:
        /// ведущая ветвь — max QRem (тай-брейк имя); кандидаты — (точный тик-офф, TCur, |ΔCP|, имя).</summary>
        public static PinchDesign Run(PinchResult r, List<PinchStream> streams, HenSynthOptions opt, out List<string> warnings)
        {
            warnings = new List<string>();
            var d = new PinchDesign { DTmin = r.DTmin };
            bool threshold = double.IsNaN(r.PinchHot);
            double pinchHot = threshold ? double.PositiveInfinity : r.PinchHot;
            double pinchCold = threshold ? double.NegativeInfinity : r.PinchCold;
            int branchId = 0;

            var regions = new List<bool> { true };
            if (!threshold) regions.Add(false);

            foreach (bool above in regions)
            {
                string region = above ? "Над пинчем" : "Под пинчем";
                var hot = new List<Branch>();
                var cold = new List<Branch>();
                var act = streams.Where(s => s != null && s.Enabled && s.CpKW > 0).ToList();
                foreach (var s in act)
                {
                    if (s.IsHot)
                    {
                        // над пинчем: сегмент [max(Tt,pinchHot) → Ts] потребляется ВОСХОДЯЩЕ от пинча;
                        // под пинчем: [min(Ts,pinchHot) → Tt] потребляется НИСХОДЯЩЕ от пинча
                        double tStart = above ? Math.Max(s.Tt, threshold ? s.Tt : pinchHot) : Math.Min(s.Ts, pinchHot);
                        double tEnd = above ? s.Ts : s.Tt;
                        if (Math.Abs(tEnd - tStart) > 1e-9)
                            hot.Add(new Branch { Id = ++branchId, Stream = s.Name, Label = s.Name, CP = s.CpKW, TCur = tStart, TEnd = tEnd, QRem = s.CpKW * Math.Abs(tEnd - tStart), Hot = true, Ts0 = s.Ts, Tt0 = s.Tt });
                    }
                    else
                    {
                        double tStart = above ? Math.Max(s.Ts, pinchCold) : Math.Min(s.Tt, pinchCold);
                        double tEnd = above ? s.Tt : s.Ts;
                        if (Math.Abs(tEnd - tStart) > 1e-9)
                            cold.Add(new Branch { Id = ++branchId, Stream = s.Name, Label = s.Name, CP = s.CpKW, TCur = tStart, TEnd = tEnd, QRem = s.CpKW * Math.Abs(tEnd - tStart), Hot = false, Ts0 = s.Ts, Tt0 = s.Tt });
                    }
                }
                foreach (var b in hot) d.Lanes.Add(new PinchLane { BranchId = b.Id, Label = b.Label, IsHot = true, Above = above, TFrom = b.TCur, TTo = b.TEnd });
                foreach (var b in cold) d.Lanes.Add(new PinchLane { BranchId = b.Id, Label = b.Label, IsHot = false, Above = above, TFrom = b.TCur, TTo = b.TEnd });

                int guard = 0, splits = 0;
                int noProgress = 0;
                while (hot.Any(b => b.QRem > 1e-9) && cold.Any(b => b.QRem > 1e-9))
                {
                    if (++guard > 4000) { warnings.Add(region + ": защита от зацикливания — сеть не завершена."); break; }
                    if (++noProgress > hot.Count + cold.Count + 4) break; // никто не может больше спариться
                    // Кандидаты в горячие: CP-правило региона + ЗАЗОР пинч-смежности
                    // (TCur_h − TCur_c ≥ ΔTmin): без зазора аппарат получил бы отрицательный ΔT
                    // (диагностика TASK_12: H2→C2 −12.5 K). Ведущий — первый горящий с кандидатами.
                    Branch h = null; List<Branch> candidates = null;
                    foreach (var hh in hot.Where(b => b.QRem > 1e-9).OrderByDescending(b => b.QRem).ThenBy(b => b.Stream, StringComparer.Ordinal))
                    {
                        var cc = cold.Where(c => c.QRem > 1e-9 &&
                            (above ? c.CP >= hh.CP - 1e-9 : c.CP <= hh.CP + 1e-9) &&
                            (hh.TCur - c.TCur) >= r.DTmin - 1e-6).ToList();
                        if (cc.Count > 0) { h = hh; candidates = cc; break; }
                    }
                    if (h == null)
                    {
                        // ни один горячий не спаривается: ищем пару (h, c) с ГОДНЫМ зазором, но
                        // заблокированную CP-правилом, и делим СВОЮ сторону региона под неё
                        // (над — горячий, под — холодный). Приоритет: горячий с наибольшим TCur
                        // (лучший запас ΔT), затем холодный с наибольшим остатком.
                        bool progressed = false;
                        if (splits < opt.MaxAutoSplits)
                        {
                            var pairs = from hh in hot.Where(b => b.QRem > 1e-9)
                                        from cc in cold.Where(b => b.QRem > 1e-9)
                                        where (hh.TCur - cc.TCur) >= r.DTmin - 1e-6
                                        where above ? cc.CP < hh.CP - 1e-9 : cc.CP > hh.CP + 1e-9
                                        orderby hh.TCur descending, cc.QRem descending, hh.Stream, cc.Stream
                                        select new { hh, cc };
                            var pair = pairs.FirstOrDefault();
                            if (pair != null)
                            {
                                if (above)
                                {
                                    splits++;
                                    SplitHot(hot, pair.hh, pair.cc.CP, ref branchId, d, warnings);
                                }
                                else
                                {
                                    splits++;
                                    SplitCold(cold, pair.cc, pair.hh.CP, ref branchId, d, warnings);
                                }
                                progressed = true;
                            }
                        }
                        if (!progressed) break;
                        noProgress = 0;
                        continue;
                    }
                    var c = candidates
                        .OrderBy(x => Math.Abs(x.QRem - h.QRem) > 1e-9 ? 1 : 0)
                        .ThenByDescending(x => x.TCur)
                        .ThenBy(x => Math.Abs(x.CP - h.CP))
                        .ThenBy(x => x.Stream, StringComparer.Ordinal).First();
                    double q = Math.Min(h.QRem, c.QRem);
                    noProgress = 0;
                    if (q < opt.ExchangerMinDutyKW) { h.QRem = 0; continue; }
                    // температуры аппарата (противоток; зазор концов ≥ ΔTmin по инварианту CP-метода)
                    double thIn, thOut, tcIn, tcOut;
                    if (above)
                    {
                        thIn = h.TCur + q / h.CP; thOut = h.TCur;
                        tcIn = c.TCur; tcOut = c.TCur + q / c.CP;
                        h.TCur = thIn; c.TCur = tcOut;
                    }
                    else
                    {
                        thIn = h.TCur; thOut = h.TCur - q / h.CP;
                        tcOut = c.TCur; tcIn = c.TCur - q / c.CP;
                        h.TCur = thOut; c.TCur = tcIn;
                    }
                    var ex = new PinchExchanger { HotName = h.Stream, ColdName = c.Stream, HotBranchId = h.Id, ColdBranchId = c.Id, HotLabel = h.Label, ColdLabel = c.Label, DutyKW = q, ThIn = thIn, ThOut = thOut, TcIn = tcIn, TcOut = tcOut, AbovePinch = above };
                    d.Exchangers.Add(ex);
                    h.ChainExchangers.Add(d.Exchangers.Count - 1);
                    c.ChainExchangers.Add(d.Exchangers.Count - 1);
                    h.QRem -= q; c.QRem -= q;
                }

                double hotLeft = hot.Sum(b => b.QRem);
                double coldLeft = cold.Sum(b => Math.Max(0, b.QRem));
                if (above)
                {
                    if (coldLeft > 1e-6) d.Utilities.Add(new PinchUtility { IsHot = true, DutyKW = coldLeft, Region = region });
                    if (hotLeft > 1e-6 && threshold) d.Utilities.Add(new PinchUtility { IsHot = false, DutyKW = hotLeft, Region = region });
                    else if (hotLeft > 1e-6) warnings.Add(region + $": остаток горячих {hotLeft:0.#} кВт выше пинча — пересечение пинча недопустимо (MER).");
                }
                else
                {
                    if (hotLeft > 1e-6) d.Utilities.Add(new PinchUtility { IsHot = false, DutyKW = hotLeft, Region = region });
                    if (coldLeft > 1e-6) warnings.Add(region + $": остаток холодных {coldLeft:0.#} кВт ниже пинча — пересечение пинча недопустимо (MER).");
                }
                foreach (var b in hot.Concat(cold)) d.BranchLabels[b.Id] = b.Label;
                _lastBranches.AddRange(hot.Concat(cold));
                _chains.AddRange(hot.Concat(cold).Select(b => b.ChainExchangers));
            }
            d.Valid = d.Exchangers.Count > 0;
            return d;
        }

        /// <summary>Сплит ГОРЯЧЕЙ ветви (над пинчем): CP1 = cpNew (CP-правило), CP2 = остаток.</summary>
        private static Branch SplitHot(List<Branch> hot, Branch h, double cpNew, ref int branchId, PinchDesign d, List<string> warnings)
        {
            double cp2 = h.CP - cpNew;
            double q1 = cpNew * (h.QRem / h.CP), q2 = cp2 * (h.QRem / h.CP);
            if (q2 <= 1e-9) { warnings.Add("Над пинчем: «" + h.Stream + "» не удалось расщепить (нулевая ветвь)."); return h; }
            int n = hot.Count(b => b.Stream == h.Stream) + 1;
            int k = 1;
            foreach (var b in hot.Where(x => x.Stream == h.Stream)) b.Label = h.Stream + $" (ветвь {k++}/{n})";
            h.CP = cpNew; h.QRem = q1;
            var bNew = new Branch { Id = ++branchId, Stream = h.Stream, Label = h.Stream + $" (ветвь {n}/{n})", CP = cp2, TCur = h.TCur, TEnd = h.TEnd, QRem = q2, Hot = true, Ts0 = h.Ts0, Tt0 = h.Tt0 };
            hot.Add(bNew);
            d.Lanes.Add(new PinchLane { BranchId = bNew.Id, Label = bNew.Label, IsHot = true, Above = true, TFrom = bNew.TCur, TTo = bNew.TEnd });
            warnings.Add("Над пинчем: горячий поток «" + h.Stream + "» расщеплён автоматически (CP-правило).");
            return h;
        }

        /// <summary>Сплит ХОЛОДНОЙ ветви (под пинчем): CP1 = cpNew (≤ CP_h), CP2 = остаток.</summary>
        private static void SplitCold(List<Branch> cold, Branch baseB, double cpNew, ref int branchId, PinchDesign d, List<string> warnings)
        {
            double cp2 = baseB.CP - cpNew;
            double q1 = cpNew * (baseB.QRem / baseB.CP), q2 = cp2 * (baseB.QRem / baseB.CP);
            if (q2 <= 1e-9 || q1 <= 1e-9) { warnings.Add("Под пинчем: «" + baseB.Stream + "» не удалось расщепить."); return; }
            int n = cold.Count(b => b.Stream == baseB.Stream) + 1;
            int k = 1;
            foreach (var b in cold.Where(x => x.Stream == baseB.Stream)) b.Label = baseB.Stream + $" (ветвь {k++}/{n})";
            baseB.CP = cpNew; baseB.QRem = q1;
            var bNew = new Branch { Id = ++branchId, Stream = baseB.Stream, Label = baseB.Stream + $" (ветвь {n}/{n})", CP = cp2, TCur = baseB.TCur, TEnd = baseB.TEnd, QRem = q2, Hot = false, Ts0 = baseB.Ts0, Tt0 = baseB.Tt0 };
            cold.Add(bNew);
            d.Lanes.Add(new PinchLane { BranchId = bNew.Id, Label = bNew.Label, IsHot = false, Above = false, TFrom = bNew.TCur, TTo = bNew.TEnd });
            warnings.Add("Под пинчем: холодный поток «" + baseB.Stream + "» расщеплён автоматически (CP-правило).");
        }
    }

    /// <summary>Слой 2: транспортная LP назначения утилит (несколько утилит с ценами).
    /// Точный алгоритм: последовательные кратчайшие пути (SSP) в остаточной сети
    /// (Беллман-Форд из-за обратных рёбер; граф мал — утилиты × потоки).
    /// Детерминированные тай-брейки (порядок рёбер фиксирован).</summary>
    public static class UtilityAssigner
    {
        /// <summary>Назначить утилиты на остатки. Возвращает тройки (utilityIndex, streamIndex, kW)
        /// или null, когда LP не нужна (≤1 утилита) либо неисполнима. residuals[i] — остаток
        /// потока i (кВт); costs[j] — цена утилиты j; feasible[i,j] — температурная
        /// осуществимость; maxDutyPerUtility[j] — доступность (null — не ограничена).</summary>
        public static List<Tuple<int, int, double>> Assign(double[] residuals, string[] utilNames, double[] costs,
            bool[,] feasible, double[] maxDutyPerUtility)
        {
            int S = residuals.Length, U = utilNames.Length;
            if (U <= 1 || S == 0) return null;
            int nodes = 1 + U + S + 1;
            int SRC = 0, SNK = nodes - 1;
            var cap = new double[nodes, nodes]; var cost = new double[nodes, nodes];
            for (int u = 0; u < U; u++)
            {
                cap[SRC, 1 + u] = maxDutyPerUtility != null ? Math.Max(0.0, maxDutyPerUtility[u]) : 1e12;
                for (int s = 0; s < S; s++)
                {
                    if (!feasible[s, u] || residuals[s] <= 1e-9) continue;
                    cap[1 + u, 1 + U + s] = residuals[s];
                    cost[1 + u, 1 + U + s] = costs[u];
                }
            }
            for (int s = 0; s < S; s++) cap[1 + U + s, SNK] = residuals[s];
            var flow = new double[nodes, nodes];
            double totalNeed = residuals.Sum();
            double totalCap = 0;
            for (int u = 0; u < U; u++) for (int s = 0; s < S; s++) totalCap += cap[1 + u, 1 + U + s];
            if (totalCap < totalNeed - 1e-6) return null;

            while (true)
            {
                double need = 0;
                for (int s = 0; s < S; s++) need += cap[1 + U + s, SNK];
                if (need <= 1e-9) break;
                var dist = new double[nodes]; var prev = new int[nodes];
                for (int i = 0; i < nodes; i++) { dist[i] = double.PositiveInfinity; prev[i] = -1; }
                dist[SRC] = 0;
                for (int it = 0; it < nodes; it++)
                {
                    bool changed = false;
                    for (int i = 0; i < nodes; i++)
                    {
                        if (double.IsInfinity(dist[i])) continue;
                        for (int j = 0; j < nodes; j++)
                        {
                            if (i == j) continue;
                            if (cap[i, j] - flow[i, j] > 1e-12)
                            {
                                double nd = dist[i] + cost[i, j];
                                if (nd < dist[j] - 1e-15) { dist[j] = nd; prev[j] = i; changed = true; }
                            }
                            if (flow[j, i] > 1e-12)
                            {
                                double nd = dist[i] - cost[j, i];
                                if (nd < dist[j] - 1e-15) { dist[j] = nd; prev[j] = i; changed = true; }
                            }
                        }
                    }
                    if (!changed) break;
                }
                if (double.IsInfinity(dist[SNK])) break;
                double bottleneck = double.PositiveInfinity;
                int v = SNK;
                while (v != SRC) { int u2 = prev[v]; bottleneck = Math.Min(bottleneck, cap[u2, v] - flow[u2, v]); v = u2; }
                v = SNK;
                while (v != SRC) { int u2 = prev[v]; flow[u2, v] += bottleneck; flow[v, u2] -= bottleneck; v = u2; }
                if (bottleneck <= 1e-12) break;
            }
            var result = new List<Tuple<int, int, double>>();
            for (int u = 0; u < U; u++)
                for (int s = 0; s < S; s++)
                {
                    double f = flow[1 + u, 1 + U + s];
                    if (f > 1e-9) result.Add(Tuple.Create(u, s, f));
                }
            return result;
        }
    }

    /// <summary>Слой 3: разрыв контуров малой нагрузки (упрощение сети). Первый порядок:
    /// найти цикл в графе ветвей, удалить наименее нагруженный аппарат цикла сдвигом
    /// нагрузки по циклу, ПОЛНОСТЬЮ пересчитать температуры ветвей и проверить ΔTmin
    /// во всех затронутых аппаратах + MER. Не глобально оптимально — честно указано.</summary>
    internal static class LoopBreaker
    {
        public static int Run(PinchDesign d, List<MerMatcher.Branch> branches, List<List<int>> chains, PinchResult r, HenSynthOptions opt, List<string> warnings, double deadlineMs, Stopwatch sw)
        {
            int removed = 0;
            while (removed < opt.LoopBreakerMaxRemovals)
            {
                if (sw.Elapsed.TotalMilliseconds > deadlineMs) break;
                var cycle = FindShortestCycle(d, branches);
                if (cycle == null || cycle.Count < 4) break;
                int victimIdx = -1; double victimQ = double.PositiveInfinity;
                foreach (int ei in cycle)
                    if (d.Exchangers[ei].DutyKW < victimQ) { victimQ = d.Exchangers[ei].DutyKW; victimIdx = ei; }
                if (victimIdx < 0 || victimQ < opt.ExchangerMinDutyKW) break;
                bool ok = TryRemoveByShift(d, branches, chains, cycle, victimIdx, r, opt);
                if (!ok) ok = TryRemoveByShift(d, branches, chains, cycle, victimIdx, r, opt, reverse: true);
                if (!ok) break;
                removed++;
                warnings.Add($"Упрощение: контур разорван — аппарат ({victimQ:0.#} кВт) распределён по циклу.");
            }
            return removed;
        }

        private static List<int> FindShortestCycle(PinchDesign d, List<MerMatcher.Branch> branches)
        {
            var adj = new Dictionary<int, List<Tuple<int, int>>>();
            for (int ei = 0; ei < d.Exchangers.Count; ei++)
            {
                var e = d.Exchangers[ei];
                if (!adj.ContainsKey(e.HotBranchId)) adj[e.HotBranchId] = new List<Tuple<int, int>>();
                if (!adj.ContainsKey(e.ColdBranchId)) adj[e.ColdBranchId] = new List<Tuple<int, int>>();
                adj[e.HotBranchId].Add(Tuple.Create(ei, e.ColdBranchId));
                adj[e.ColdBranchId].Add(Tuple.Create(ei, e.HotBranchId));
            }
            List<int> best = null;
            foreach (var start in branches.OrderBy(b => b.Id))
            {
                if (!adj.ContainsKey(start.Id)) continue;
                var prevNode = new Dictionary<int, int>(); var prevEdge = new Dictionary<int, int>();
                var mark = new HashSet<int> { start.Id };
                var queue = new Queue<int>(); queue.Enqueue(start.Id);
                int found = -1;
                while (queue.Count > 0 && found < 0)
                {
                    int u = queue.Dequeue();
                    if (!adj.TryGetValue(u, out var nb)) continue;
                    foreach (var edge in nb)
                    {
                        int v = edge.Item2;
                        if (v == start.Id && prevNode.ContainsKey(u) && prevNode[u] != start.Id)
                        { found = u; prevEdge[v] = edge.Item1; break; }
                        if (mark.Contains(v)) continue;
                        mark.Add(v); prevNode[v] = u; prevEdge[v] = edge.Item1; queue.Enqueue(v);
                    }
                }
                if (found >= 0)
                {
                    var cycleEdges = new List<int>();
                    int cur = found;
                    while (cur != start.Id)
                    {
                        cycleEdges.Add(prevEdge[cur]);
                        cur = prevNode[cur];
                    }
                    if (best == null || cycleEdges.Count < best.Count) best = cycleEdges;
                    if (best != null && best.Count <= 4) break;
                }
            }
            return best;
        }

        private static bool TryRemoveByShift(PinchDesign d, List<MerMatcher.Branch> branches, List<List<int>> chains,
            List<int> cycle, int victimIdx, PinchResult r, HenSynthOptions opt, bool reverse = false)
        {
            double q = d.Exchangers[victimIdx].DutyKW;
            int pos = cycle.IndexOf(victimIdx);
            if (pos < 0) return false;
            var order = new List<int>();
            for (int i = 0; i < cycle.Count; i++) order.Add(cycle[(pos + 1 + i) % cycle.Count]);
            var saveDuties = d.Exchangers.Select(e => e.DutyKW).ToArray();
            var saveT = d.Exchangers.Select(e => new { e.ThIn, e.ThOut, e.TcIn, e.TcOut }).ToArray();
            int sgn = reverse ? -1 : +1;
            for (int i = 0; i < order.Count; i++)
            {
                int ei = order[i];
                double delta = q * ((i % 2 == 0) ? -sgn : sgn);
                d.Exchangers[ei].DutyKW = Math.Max(0.0, d.Exchangers[ei].DutyKW + delta);
            }
            d.Exchangers[victimIdx].DutyKW = 0.0;
            bool tempsOk = RecomputeBranchTemperatures(d, branches, chains);
            bool dtOk = tempsOk && CheckAllDt(d, r.DTmin, opt.DtEps);
            bool merOk = CheckMer(d, r, opt.UtilityTolKW);
            if (!dtOk || !merOk)
            {
                for (int i = 0; i < d.Exchangers.Count; i++)
                {
                    d.Exchangers[i].DutyKW = saveDuties[i];
                    d.Exchangers[i].ThIn = saveT[i].ThIn; d.Exchangers[i].ThOut = saveT[i].ThOut;
                    d.Exchangers[i].TcIn = saveT[i].TcIn; d.Exchangers[i].TcOut = saveT[i].TcOut;
                }
                return false;
            }
            d.Exchangers.RemoveAt(victimIdx);
            for (int b = 0; b < chains.Count; b++) chains[b].Remove(victimIdx);
            for (int b = 0; b < chains.Count; b++)
                for (int q2 = 0; q2 < chains[b].Count; q2++)
                    if (chains[b][q2] > victimIdx) chains[b][q2]--;
            RecomputeUtilityDuties(d, branches);
            return true;
        }

        private static bool RecomputeBranchTemperatures(PinchDesign d, List<MerMatcher.Branch> branches, List<List<int>> chains)
        {
            for (int b = 0; b < branches.Count; b++)
            {
                var br = branches[b];
                double t = br.Ts0;
                foreach (int ei in chains[b])
                {
                    var e = d.Exchangers[ei];
                    if (e.DutyKW <= 1e-12) continue;
                    if (br.Hot) { e.ThIn = t; e.ThOut = t - e.DutyKW / br.CP; t = e.ThOut; }
                    else { e.TcIn = t; e.TcOut = t + e.DutyKW / br.CP; t = e.TcOut; }
                }
                if (br.Hot && t < br.Tt0 - 1e-6) return false;
                if (!br.Hot && t > br.Tt0 + 1e-6) return false;
                br.TCur = t;
                br.QRem = Math.Max(0.0, (br.Hot ? (t - br.TEnd) : (br.TEnd - t)) * br.CP);
            }
            return true;
        }

        private static void RecomputeUtilityDuties(PinchDesign d, List<MerMatcher.Branch> branches)
        {
            d.Utilities.Clear();
            foreach (var group in branches.GroupBy(b => LanesRegionOf(d, b)))
            {
                var above = group.Key;
                double coldLeft = group.Where(b => !b.Hot).Sum(b => b.QRem);
                double hotLeft = group.Where(b => b.Hot).Sum(b => b.QRem);
                string region = above ? "Над пинчем" : "Под пинчем";
                if (above && coldLeft > 1e-6) d.Utilities.Add(new PinchUtility { IsHot = true, DutyKW = coldLeft, Region = region });
                if (above && hotLeft > 1e-6 && IsThreshold(d)) d.Utilities.Add(new PinchUtility { IsHot = false, DutyKW = hotLeft, Region = region });
                if (!above && hotLeft > 1e-6) d.Utilities.Add(new PinchUtility { IsHot = false, DutyKW = hotLeft, Region = region });
            }
        }

        private static bool IsThreshold(PinchDesign d) => d.Lanes.Count == 0 || d.Lanes.All(l => l.Above);

        private static bool LanesRegionOf(PinchDesign d, MerMatcher.Branch b)
        {
            var lane = d.Lanes.FirstOrDefault(l => l.BranchId == b.Id);
            return lane != null && lane.Above;
        }

        private static bool CheckAllDt(PinchDesign d, double dtMin, double eps)
        {
            foreach (var e in d.Exchangers)
            {
                if (e.DutyKW <= 1e-9) continue;
                double dt1 = e.ThIn - e.TcOut, dt2 = e.ThOut - e.TcIn;
                if (Math.Min(dt1, dt2) < dtMin - 1e-3 - eps) return false;
            }
            return true;
        }

        private static bool CheckMer(PinchDesign d, PinchResult r, double tolKW)
        {
            double qh = d.Utilities.Where(u => u.IsHot).Sum(u => u.DutyKW);
            double qc = d.Utilities.Where(u => !u.IsHot).Sum(u => u.DutyKW);
            return Math.Abs(qh - r.QHmin) <= Math.Max(tolKW, 0.01 * r.QHmin) &&
                   Math.Abs(qc - r.QCmin) <= Math.Max(tolKW, 0.01 * r.QCmin);
        }
    }

    /// <summary>Синтезатор HEN: цели (PinchEngine) → MER-сеть (CP-метод) → сверка с базовым
    /// Design → упрощение (LoopBreaker) → метрики/отчёт. Детерминирован полностью.</summary>
    public static class HenSynthesizer
    {
        /// <summary>Полный синтез.</summary>
        public static HenSynthesisResult Synthesize(List<PinchStream> streams, HenSynthOptions opt = null)
        {
            opt = opt ?? new HenSynthOptions();
            var sw = Stopwatch.StartNew();
            var res = new HenSynthesisResult();
            var act = (streams ?? new List<PinchStream>()).Where(s => s != null && s.Enabled && s.CpKW > 0).ToList();
            var r = PinchEngine.Target(act, opt.DtMin);
            res.Target = r;
            if (!r.Valid)
            {
                res.Warnings.Add("Таргетинг не сошёлся: " + r.Error);
                return res;
            }
            res.QHminKW = r.QHmin; res.QCminKW = r.QCmin;
            res.TotalHotDutyKW = r.TotalHotDuty; res.TotalColdDutyKW = r.TotalColdDuty;

            // --- слой 1: MER-сеть (канонический CP-мэтчер + сверка с PinchEngine.Design) ---
            MerMatcher._lastBranches.Clear(); MerMatcher._chains.Clear();
            var mine = MerMatcher.Run(r, act, opt, out var wMine);
            var baseline = PinchEngine.MergePass(PinchEngine.Design(r, act));
            var best = PickBetter(mine, baseline, r, opt);
            res.MatcherUsed = ReferenceEquals(best, mine) ? "CP-мэтчер TASK_12 (от пинча)" : "PinchEngine.Design (базовый)";
            foreach (var w in wMine) res.Warnings.Add(w);
            foreach (var w in best.Warnings.Where(w => w != null)) if (!res.Warnings.Contains(w)) res.Warnings.Add(w);

            // --- слой 3: упрощение (разрыв контуров) ---
            if (opt.RunLoopBreaker && ReferenceEquals(best, mine) && MerMatcher._lastBranches.Count > 0)
            {
                LoopBreaker.Run(best, MerMatcher._lastBranches, MerMatcher._chains, r, opt, res.Warnings, opt.TimeBudgetMs - sw.Elapsed.TotalMilliseconds, sw);
            }

            res.Design = best;
            res.ExchangerCount = best.Exchangers.Count;
            res.UtilityCount = best.Utilities.Count;
            res.UnitCount = PinchEngine.UnitCount(best);
            res.MerPreserved = PinchEngine.MerPreserved(best, r);
            double qh = best.Utilities.Where(u => u.IsHot).Sum(u => u.DutyKW);
            res.RecoveryKW = Math.Max(0.0, Math.Min(r.TotalHotDuty, r.TotalColdDuty) - qh);

            // --- площадь/экономика (упрощённо для отчёта; цены — плейсхолдеры кейса) ---
            double area = 0, utilCost = 0;
            foreach (var e in best.Exchangers)
            {
                double lm = Lmtd(e.ThIn, e.ThOut, e.TcIn, e.TcOut);
                if (lm > 1e-6) area += e.DutyKW / (opt.UaKwM2K * lm);
            }
            res.TotalAreaM2 = area;
            foreach (var u in best.Utilities)
            {
                bool isHeat = u.IsHot;
                double price = isHeat ? act.Where(s => !s.IsHot && !double.IsNaN(s.UtilityCostRubKwh)).Select(s => s.UtilityCostRubKwh).DefaultIfEmpty(opt.DefaultHeatingRubKwh).Average()
                                      : act.Where(s => s.IsHot && !double.IsNaN(s.UtilityCostRubKwh)).Select(s => s.UtilityCostRubKwh).DefaultIfEmpty(opt.DefaultCoolingRubKwh).Average();
                utilCost += u.DutyKW * price * opt.HoursPerYear;
            }
            res.UtilityCostRubPerYear = utilCost;
            res.AnnualizedCapexRub = opt.CapexA * best.Exchangers.Count + (area > 0 ? opt.CapexB * Math.Pow(area, opt.CapexExp) : 0);

            BuildReport(res, r, opt);
            res.ElapsedMs = sw.Elapsed.TotalMilliseconds;
            res.Valid = best.Valid;
            return res;
        }

        private static PinchDesign PickBetter(PinchDesign a, PinchDesign b, PinchResult r, HenSynthOptions opt)
        {
            // лексикографически: (ΔT-осуществимость ВСЕХ аппаратов, MER, число аппаратов, нагрузка).
            // Базовый PinchEngine.Design создаёт неосуществимые пары с Warning-ом (не отбраковывая) —
            // брать его из-за меньшего числа аппаратов нельзя (диагностика TASK_12: H2→C2 ΔT=−12.5)
            bool feasA = AllDtFeasible(a, r.DTmin, opt.DtEps), feasB = AllDtFeasible(b, r.DTmin, opt.DtEps);
            if (feasA != feasB) return feasA ? a : b;
            bool merA = PinchEngine.MerPreserved(a, r), merB = PinchEngine.MerPreserved(b, r);
            if (merA != merB) return merA ? a : b;
            int uA = PinchEngine.UnitCount(a), uB = PinchEngine.UnitCount(b);
            if (uA != uB) return uA < uB ? a : b;
            double qA = a.Exchangers.Sum(e => e.DutyKW), qB = b.Exchangers.Sum(e => e.DutyKW);
            return qA >= qB ? a : b;
        }

        private static bool AllDtFeasible(PinchDesign d, double dtMin, double eps)
        {
            foreach (var e in d.Exchangers)
            {
                if (e.DutyKW <= 1e-9) continue;
                double dt1 = e.ThIn - e.TcOut, dt2 = e.ThOut - e.TcIn;
                if (Math.Min(dt1, dt2) < dtMin - 1e-3 - eps) return false;
            }
            return true;
        }

        private static void BuildReport(HenSynthesisResult res, PinchResult r, HenSynthOptions opt)
        {
            var sb = res.ReportLines;
            sb.Add(string.Format(CultureInfo.InvariantCulture,
                "Синтез HEN (ΔTmin = {0:0.#} K): рекуперация {1:0.#} кВт из возможных {2:0.#} кВт; утилиты: нагрев {3:0.#} кВт, охлаждение {4:0.#} кВт.",
                r.DTmin, res.RecoveryKW, Math.Min(r.TotalHotDuty, r.TotalColdDuty), r.QHmin, r.QCmin));
            sb.Add(string.Format(CultureInfo.InvariantCulture,
                "Аппаратов рекуперации: {0}; утилит: {1}; всего единиц: {2}. Оценка площади: {3:0.#} м².",
                res.ExchangerCount, res.UtilityCount, res.UnitCount, res.TotalAreaM2));
            sb.Add(res.MerPreserved
                ? "MER соблюдён: сеть достигает энергетических целей (Q_Hmin/Q_Cmin) в допуске."
                : "MER НЕ соблюдён полностью — см. предупреждения (требуется сплит/ручная коррекция).");
            sb.Add("Мэтчер: " + res.MatcherUsed + ".");
            sb.Add(string.Format(CultureInfo.InvariantCulture,
                "Экономика (плейсхолдеры цен): утилиты ≈ {0:0.###} руб/год; капекс (годовой эквивалент) ≈ {1:0.###} руб.",
                res.UtilityCostRubPerYear, res.AnnualizedCapexRub));
            foreach (var e in res.Design.Exchangers)
                sb.Add(string.Format(CultureInfo.InvariantCulture,
                    "  • {0} → {1}: {2:0.#} кВт, {3:0.#}→{4:0.#} / {5:0.#}→{6:0.#} °C{7}",
                    e.HotLabel, e.ColdLabel, e.DutyKW, e.ThIn, e.ThOut, e.TcIn, e.TcOut,
                    e.AbovePinch ? " (над пинчем)" : " (под пинчем)"));
        }

        /// <summary>Среднелогарифмический температурный напор.</summary>
        public static double Lmtd(double thIn, double thOut, double tcIn, double tcOut)
        {
            double d1 = thIn - tcOut, d2 = thOut - tcIn;
            if (d1 <= 1e-9 || d2 <= 1e-9) return Math.Max(1e-9, Math.Min(d1, d2));
            if (Math.Abs(d1 - d2) < 1e-9) return d1;
            return (d1 - d2) / Math.Log(d1 / d2);
        }
    }

    // ============================================================================
    // РЕТРОФИТ: минимальные изменения СУЩЕСТВУЮЩЕЙ сети до целей пинча
    // ============================================================================

    /// <summary>Существующий теплообменник (из сцены/кейса; DTO — маппинг сцены отдельно).</summary>
    public sealed class ExistingHenUnit
    {
        public string HotStream = "", ColdStream = "";
        public double DutyKW;
        public double ThIn, ThOut, TcIn, TcOut;
        /// <summary>Площадь, м² (NaN — неизвестна).</summary>
        public double AreaM2 = double.NaN;
    }

    /// <summary>Действие ретрофита.</summary>
    public sealed class RetrofitAction
    {
        public string Kind = ""; // "Увеличить нагрузку" / "Новый аппарат"
        public string HotStream = "", ColdStream = "";
        public double DutyDeltaKW;
        public string PlainText = "";
        public double UtilitySavedKW;
        public double AnnualSavingRub;
        public double CapexRub;
        /// <summary>Окупаемость, лет (∞ — не окупается).</summary>
        public double PaybackYears = double.PositiveInfinity;
    }

    /// <summary>План ретрофита.</summary>
    public sealed class RetrofitPlan
    {
        public bool Valid;
        public List<string> Warnings = new List<string>();
        public double QHtargetKW, QCtargetKW, QHnowKW, QCnowKW, RecoveryNowKW, RecoveryMaxKW;
        public List<RetrofitAction> Actions = new List<RetrofitAction>();
        public List<string> ReportLines = new List<string>();
        public double ElapsedMs;
    }

    /// <summary>Планировщик ретрофита: гэп-анализ → кандидаты → ранжирование по окупаемости.</summary>
    public static class RetrofitPlanner
    {
        /// <summary>Построить план. Экономика — плейсхолдеры; детерминизм: сортировки с ключами.</summary>
        public static RetrofitPlan Plan(List<PinchStream> streams, List<ExistingHenUnit> existing, HenSynthOptions opt = null)
        {
            opt = opt ?? new HenSynthOptions();
            var sw = Stopwatch.StartNew();
            var plan = new RetrofitPlan();
            var act = (streams ?? new List<PinchStream>()).Where(s => s != null && s.Enabled && s.CpKW > 0).ToList();
            var r = PinchEngine.Target(act, opt.DtMin);
            if (!r.Valid) { plan.Warnings.Add("Таргетинг не сошёлся: " + r.Error); return plan; }
            plan.QHtargetKW = r.QHmin; plan.QCtargetKW = r.QCmin;
            plan.RecoveryMaxKW = Math.Max(0.0, Math.Min(r.TotalHotDuty, r.TotalColdDuty) - r.QHmin);

            existing = existing ?? new List<ExistingHenUnit>();
            double recovery = existing.Sum(u => Math.Max(0.0, u.DutyKW));
            plan.RecoveryNowKW = recovery;
            plan.QHnowKW = Math.Max(0.0, r.TotalColdDuty - recovery);
            plan.QCnowKW = Math.Max(0.0, r.TotalHotDuty - recovery);

            double priceHeat = act.Where(s => !s.IsHot && !double.IsNaN(s.UtilityCostRubKwh)).Select(s => s.UtilityCostRubKwh).DefaultIfEmpty(opt.DefaultHeatingRubKwh).Average();
            double priceCool = act.Where(s => s.IsHot && !double.IsNaN(s.UtilityCostRubKwh)).Select(s => s.UtilityCostRubKwh).DefaultIfEmpty(opt.DefaultCoolingRubKwh).Average();

            var hotRem = act.Where(s => s.IsHot).ToDictionary(s => s.Name, s => new double[] { s.Ts, s.Tt });
            var coldRem = act.Where(s => !s.IsHot).ToDictionary(s => s.Name, s => new double[] { s.Ts, s.Tt });
            var hotCp = act.Where(s => s.IsHot).ToDictionary(s => s.Name, s => s.CpKW);
            var coldCp = act.Where(s => !s.IsHot).ToDictionary(s => s.Name, s => s.CpKW);
            foreach (var u in existing)
            {
                if (hotRem.ContainsKey(u.HotStream)) hotRem[u.HotStream][0] = Math.Max(u.ThOut, hotRem[u.HotStream][0]);
                if (coldRem.ContainsKey(u.ColdStream)) coldRem[u.ColdStream][1] = Math.Min(u.TcOut, coldRem[u.ColdStream][1]);
            }

            var candidates = new List<RetrofitAction>();

            // --- кандидат 1: увеличить нагрузку существующего аппарата (без нового оборудования) ---
            foreach (var u in existing)
            {
                if (!hotRem.ContainsKey(u.HotStream) || !coldRem.ContainsKey(u.ColdStream)) continue;
                double cpH = hotCp[u.HotStream], cpC = coldCp[u.ColdStream];
                double tHotTarget = act.First(s => s.Name == u.HotStream).Tt;
                double tHotReached = hotRem[u.HotStream][0];
                double hotRoomKw = Math.Max(0.0, tHotReached - tHotTarget) * cpH;
                double tColdTarget = act.First(s => s.Name == u.ColdStream).Tt;
                double tColdReached = coldRem[u.ColdStream][1];
                double coldRoomKw = Math.Max(0.0, tColdTarget - tColdReached) * cpC;
                double dq = Math.Min(hotRoomKw, coldRoomKw);
                if (dq <= opt.ExchangerMinDutyKW) continue;
                double lo = 0, hi = dq;
                for (int it = 0; it < 40; it++)
                {
                    double mid = 0.5 * (lo + hi);
                    double thO = u.ThOut - mid / cpH, tcO = u.TcOut + mid / cpC;
                    bool ok = (u.ThIn - tcO) >= opt.DtMin - 1e-9 && (thO - u.TcIn) >= opt.DtMin - 1e-9;
                    if (ok) lo = mid; else hi = mid;
                }
                dq = lo;
                if (dq > opt.ExchangerMinDutyKW)
                {
                    double saving = dq * (priceHeat + priceCool) * opt.HoursPerYear;
                    double lm = HenSynthesizer.Lmtd(u.ThIn, u.ThOut - dq / cpH, u.TcIn, u.TcOut + dq / cpC);
                    double areaAdd = lm > 1e-9 ? dq / (opt.UaKwM2K * lm) : 0;
                    double capex = opt.CapexB * (areaAdd > 0 ? Math.Pow(areaAdd, opt.CapexExp) : 0);
                    candidates.Add(new RetrofitAction
                    {
                        Kind = "Увеличить нагрузку",
                        HotStream = u.HotStream, ColdStream = u.ColdStream,
                        DutyDeltaKW = dq,
                        UtilitySavedKW = dq,
                        AnnualSavingRub = saving,
                        CapexRub = capex,
                        PaybackYears = saving > 1e-9 ? capex / saving : double.PositiveInfinity,
                        PlainText = string.Format(CultureInfo.InvariantCulture,
                            "Аппарат «{0}→{1}»: увеличить нагрузку на {2:0.#} кВт (дорастить поверхность ≈{3:0.#} м²) — экономия утилит ≈{4:0.###} руб/год.",
                            u.HotStream, u.ColdStream, dq, areaAdd, saving)
                    });
                    hotRem[u.HotStream][0] = u.ThOut - dq / cpH;
                    coldRem[u.ColdStream][1] = u.TcOut + dq / cpC;
                }
            }

            // --- кандидат 2: новый аппарат на несопоставленных остатках ---
            int added = 0;
            var hotNames = hotRem.Where(kv => kv.Value[0] - kv.Value[1] > 1e-6).Select(kv => kv.Key).OrderBy(s => s, StringComparer.Ordinal).ToList();
            var coldNames = coldRem.Where(kv => kv.Value[1] - kv.Value[0] > 1e-6).Select(kv => kv.Key).OrderBy(s => s, StringComparer.Ordinal).ToList();
            foreach (var hn in hotNames)
            {
                if (added >= opt.RetrofitMaxAddedUnits) break;
                foreach (var cn in coldNames)
                {
                    if (added >= opt.RetrofitMaxAddedUnits) break;
                    double hTop = hotRem[hn][0], hBot = hotRem[hn][1];
                    double cBot = coldRem[cn][0], cTop = coldRem[cn][1];
                    double sh = opt.DtMin / 2.0;
                    if (hTop - sh <= cBot + sh + 1e-9) continue;
                    double qH = (hTop - hBot) * hotCp[hn];
                    double qC = (cTop - cBot) * coldCp[cn];
                    double q = Math.Min(qH, qC);
                    double thOut = hTop - q / hotCp[hn], tcOut = cBot + q / coldCp[cn];
                    if (Math.Min(hTop - tcOut, thOut - cBot) < opt.DtMin - 1e-9) continue;
                    if (q <= opt.ExchangerMinDutyKW) continue;
                    double saving = q * (priceHeat + priceCool) * opt.HoursPerYear;
                    double lm = HenSynthesizer.Lmtd(hTop, thOut, cBot, tcOut);
                    double area = lm > 1e-9 ? q / (opt.UaKwM2K * lm) : 0;
                    double capex = opt.CapexA + (area > 0 ? opt.CapexB * Math.Pow(area, opt.CapexExp) : 0);
                    candidates.Add(new RetrofitAction
                    {
                        Kind = "Новый аппарат",
                        HotStream = hn, ColdStream = cn,
                        DutyDeltaKW = q,
                        UtilitySavedKW = q,
                        AnnualSavingRub = saving,
                        CapexRub = capex,
                        PaybackYears = saving > 1e-9 ? capex / saving : double.PositiveInfinity,
                        PlainText = string.Format(CultureInfo.InvariantCulture,
                            "Новый аппарат «{0}→{1}»: рекуперация {2:0.#} кВт (площадь ≈{3:0.#} м²) — экономия утилит ≈{4:0.###} руб/год.",
                            hn, cn, q, area, saving)
                    });
                    added++;
                    hotRem[hn][0] = thOut;
                    coldRem[cn][1] = tcOut;
                    break;
                }
            }

            plan.Actions = candidates
                .Where(a => a.AnnualSavingRub > a.CapexRub * 0.05)
                .OrderBy(a => a.PaybackYears).ThenBy(a => a.HotStream, StringComparer.Ordinal).ThenBy(a => a.ColdStream, StringComparer.Ordinal)
                .ToList();

            double gap = plan.QHnowKW - plan.QHtargetKW;
            plan.ReportLines.Add(string.Format(CultureInfo.InvariantCulture,
                "Ретрофит (ΔTmin = {0:0.#} K): рекуперация сейчас {1:0.#} кВт из возможных {2:0.#} кВт; гэп по горячей утилите {3:0.#} кВт.",
                opt.DtMin, plan.RecoveryNowKW, plan.RecoveryMaxKW, Math.Max(0, gap)));
            plan.ReportLines.Add(string.Format(CultureInfo.InvariantCulture,
                "Утилиты: сейчас нагрев {0:0.#} / охлаждение {1:0.#} кВт; цели: {2:0.#} / {3:0.#} кВт.",
                plan.QHnowKW, plan.QCnowKW, plan.QHtargetKW, plan.QCtargetKW));
            if (plan.Actions.Count == 0)
                plan.ReportLines.Add(gap <= opt.UtilityTolKW
                    ? "Сеть уже на целях MER — ретрофит не требуется."
                    : "Рентабельных изменений в рамках бюджета не найдено (проверьте цены утилит/экономику).");
            else
            {
                plan.ReportLines.Add("Рекомендуемые изменения (по окупаемости):");
                foreach (var a in plan.Actions)
                    plan.ReportLines.Add("  • " + a.PlainText + string.Format(CultureInfo.InvariantCulture, " Окупаемость ≈ {0:0.#} лет.", a.PaybackYears));
            }
            plan.Valid = true;
            plan.ElapsedMs = sw.Elapsed.TotalMilliseconds;
            return plan;
        }
    }
}


