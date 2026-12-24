

// Пинч-анализ: композитные кривые, таргетинг энергии, скан ΔTmin,
// синтез сети теплообменников по CP-правилам (с merge-ходами), оценка TAC.
// ============================================================================
using System;
using System.Collections.Generic;
using System.Linq;

namespace TechScheme
{
    /// <summary>Тепловой поток: горячий отдаёт тепло (Ts→Tt сверху вниз), холодный принимает.</summary>
    public class PinchStream
    {
        public string Name { get; set; } = "";
        public bool IsHot { get; set; } = true;
        public double Ts { get; set; }
        public double Tt { get; set; }
        public double CpKW { get; set; }
        public bool Enabled { get; set; } = true;
        public string Note { get; set; } = "";

        // === v32: данные утилит (замечание п.6) ===
        // Утилита, обслуживающая поток: для горячего — охлаждающая (вода/воздух), для холодного — нагревающая (пар/дымовые газы).
        public string UtilityName { get; set; } = "";
        /// <summary>Стоимость утилиты, руб/кВт·ч тепловой мощности. NaN — не задано.</summary>
        public double UtilityCostRubKwh = double.NaN;
        /// <summary>Фактическая нагрузка утилиты на потоке, кВт (сколько тратится сейчас). NaN — не задано.</summary>
        public double UtilityFactKW = double.NaN;

        public double Duty => Math.Abs((Tt - Ts) * CpKW);

        public static PinchStream Hot(string name, double ts, double tt, double cp) => new PinchStream { Name = name, IsHot = true, Ts = ts, Tt = tt, CpKW = cp };
    }

    /// <summary>Строка problem table (сдвинутый интервал).</summary>
    public class PinchInterval
    {
        public double THi;
        public double TLo;
        public double HotCP;
        public double ColdCP;
        public double DeltaH;
        public double CascIn;
        public double CascOut;
        public bool ActiveHot, ActiveCold;
    }

    public class PinchResult
    {
        public double DTmin;
        public double QHmin;
        public double QCmin;
        public double PinchShifted;
        public double PinchHot;
        public double PinchCold;
        public double TotalHotDuty;
        public double TotalColdDuty;
        public double RecoveryMax;
        public bool Valid;
        public string Error = "";
        public List<PinchInterval> Intervals = new List<PinchInterval>();
        public List<double> HotCompH = new List<double>(); public List<double> HotCompT = new List<double>();
        public List<double> ColdCompH = new List<double>(); public List<double> ColdCompT = new List<double>();
        public double CompOffset;
    }

    public class PinchExchanger
    {
        public string HotName, ColdName;
        public int HotBranchId, ColdBranchId;
        public string HotLabel, ColdLabel;
        public double DutyKW;
        public double ThIn, ThOut;
        public double TcIn, TcOut;
        public bool AbovePinch;
    }

    public class PinchUtility
    {
        public bool IsHot;
        public double DutyKW;
        public string Region;
    }

    /// <summary>Контракт оси X сетчатой (Р-17): порядок Exchangers менять нельзя (не
    /// сортировать) — на нём стоит накопленная ось; контролируется golden-эталонами.</summary>
    public class PinchDesign
    {
        public bool Valid;
        public List<PinchExchanger> Exchangers = new List<PinchExchanger>();
        public List<PinchUtility> Utilities = new List<PinchUtility>();
        public List<string> Warnings = new List<string>();
        public double DTmin;
        public List<PinchLane> Lanes = new List<PinchLane>();
        public Dictionary<int, string> BranchLabels = new Dictionary<int, string>();
    }

    public class PinchLane
    {
        public int BranchId;
        public string Label;
        public bool IsHot;
        public bool Above;
        public double TFrom, TTo;
    }

    internal class PinchBranch
    {
        public int Id;
        public string Stream;
        public string Label;
        public double CP;
        public double TCur;
        public double TEnd;
        public double QRem;
        public bool Hot;
        public double Ts0, Tt0;
    }

    public class PinchEconomics
    {
        public bool Valid;
        public string Error = "";
        public double TotalAreaM2;
        public double CapexAnnual;
        public double OpexAnnual;
        public double TAC;
        public List<string> Items = new List<string>();
    }

    public static class PinchEngine
    {
        /// <summary>Полный расчёт таргетинга. Список потоков фильтруется по Enabled.</summary>
        public static PinchResult Target(List<PinchStream> streams, double dtMin)
        {
            var r = new PinchResult { DTmin = dtMin };
            if (streams == null || streams.Count == 0) { r.Error = "Нет потоков."; return r; }
            if (dtMin <= 0) { r.Error = "ΔTmin должен быть > 0."; return r; }

            var act = streams.Where(s => s != null && s.Enabled && s.CpKW > 0).ToList();
            foreach (var s in act)
            {
                if (s.IsHot && s.Ts <= s.Tt) { r.Error = $"Горячий поток «{s.Name}»: Ts ({s.Ts:0.#}) должен быть больше Tt ({s.Tt:0.#})."; return r; }
                if (!s.IsHot && s.Ts >= s.Tt) { r.Error = $"Холодный поток «{s.Name}»: Ts ({s.Ts:0.#}) должен быть меньше Tt ({s.Tt:0.#})."; return r; }
            }
            var hot = act.Where(s => s.IsHot).ToList();
            var cold = act.Where(s => !s.IsHot).ToList();
            if (hot.Count == 0 || cold.Count == 0) { r.Error = "Нужны хотя бы один горячий и один холодный поток."; return r; }

            r.TotalHotDuty = hot.Sum(s => s.Duty);
            r.TotalColdDuty = cold.Sum(s => s.Duty);

            double sh = dtMin / 2.0;

            // Сдвинутые температуры (горячие вниз, холодные вверх)
            var temps = new SortedSet<double>();
            foreach (var s in hot) { temps.Add(s.Ts - sh); temps.Add(s.Tt - sh); }
            foreach (var s in cold) { temps.Add(s.Ts + sh); temps.Add(s.Tt + sh); }
            var T = temps.OrderByDescending(x => x).ToList();
            if (T.Count < 2) { r.Error = "Вырожденный набор температур."; return r; }

            // Каскад без добавления тепла
            var intervals = new List<PinchInterval>();
            var cascRaw = new List<double> { 0.0 };
            for (int i = 0; i < T.Count - 1; i++)
            {
                double tHi = T[i], tLo = T[i + 1], dT = tHi - tLo;
                double hotCp = hot.Where(s => (s.Ts - sh) >= tHi - 1e-9 && (s.Tt - sh) <= tLo + 1e-9).Sum(s => s.CpKW);
                // Холодный поток идёт снизу вверх: интервал лежит ВНУТРИ его диапазона (TsS ≤ tLo, TtS ≥ tHi)
                double coldCp = cold.Where(s => (s.Ts + sh) <= tLo + 1e-9 && (s.Tt + sh) >= tHi - 1e-9).Sum(s => s.CpKW);
                var iv = new PinchInterval { THi = tHi, TLo = tLo, HotCP = hotCp, ColdCP = coldCp, ActiveHot = hotCp > 0, ActiveCold = coldCp > 0 };
                iv.DeltaH = (hotCp - coldCp) * dT;
                intervals.Add(iv);
                cascRaw.Add(cascRaw[i] + iv.DeltaH);
            }

            r.QHmin = Math.Max(0.0, -cascRaw.Min());
            r.QCmin = Math.Max(0.0, cascRaw[cascRaw.Count - 1] + r.QHmin);
            // Баланс: QCmin − QHmin = Σhot − Σcold (защита от накопления погрешностей)
            double qcBalance = r.QHmin + r.TotalHotDuty - r.TotalColdDuty;
            if (Math.Abs(r.QCmin - qcBalance) < 1e-6 * Math.Max(1.0, Math.Abs(qcBalance) + 1))
                r.QCmin = Math.Max(0.0, qcBalance);

            // Каскад с добавлением Q_Hmin сверху
            double c = r.QHmin;
            double pinch = double.NaN;
            for (int i = 0; i < intervals.Count; i++)
            {
                intervals[i].CascIn = c;
                c += intervals[i].DeltaH;
                intervals[i].CascOut = c;
                if (double.IsNaN(pinch) && Math.Abs(c) < 1e-6 * Math.Max(1.0, Math.Abs(r.QHmin) + 1)) pinch = intervals[i].TLo;
            }
            r.Intervals = intervals;
            r.PinchShifted = pinch;
            if (!double.IsNaN(pinch)) { r.PinchHot = pinch + sh; r.PinchCold = pinch - sh; }
            else { r.PinchHot = double.NaN; r.PinchCold = double.NaN; }
            r.RecoveryMax = Math.Max(0.0, r.TotalHotDuty - r.QCmin);
            r.Valid = true;

            BuildComposites(hot, cold, sh, r);
            return r;
        }

        /// <summary>Скан ΔTmin: таблица Q_Hmin / Q_Cmin / пинч для диапазона шагов.</summary>
        public static List<PinchResult> ScanDTmin(List<PinchStream> streams, double from, double to, int points)
        {
            var res = new List<PinchResult>();
            if (points < 2) points = 2;
            if (to < from) { var t = from; from = to; to = t; }
            double step = (to - from) / (points - 1);
            if (step <= 0) step = 1;
            for (int i = 0; i < points; i++)
                res.Add(Target(streams, from + step * i));
            return res;
        }

        /// <summary>Композитные кривые в сдвинутой области: H(T) кусочно-линейно.</summary>
        private static void BuildComposites(List<PinchStream> hot, List<PinchStream> cold, double sh, PinchResult r)
        {
            var temps = new SortedSet<double>();
            foreach (var s in hot) { temps.Add(s.Ts - sh); temps.Add(s.Tt - sh); }
            foreach (var s in cold) { temps.Add(s.Ts + sh); temps.Add(s.Tt + sh); }
            var tt = temps.ToList();

            r.HotCompH.Clear(); r.HotCompT.Clear();
            r.ColdCompH.Clear(); r.ColdCompT.Clear();
            foreach (var T in tt)
            {
                // Горячая: тепло, отданное ВЫШЕ T (поток не работает ниже своей конечной T):
                double hHot = hot.Sum(s => s.CpKW * Math.Max(0.0, (s.Ts - sh) - Math.Max(T, s.Tt - sh)));
                // Холодная: тепло, поглощённое ВЫШЕ T (поток не работает ниже своей начальной T):
                double hCold = cold.Sum(s => s.CpKW * Math.Max(0.0, (s.Tt + sh) - Math.Max(T, s.Ts + sh)));
                r.HotCompH.Add(hHot); r.HotCompT.Add(T);
                r.ColdCompH.Add(hCold); r.ColdCompT.Add(T);
            }
            // Сдвиг холодной кривой влево на Q_Hmin: зазор между кривыми на любом уровне ≥ 0,
            // в пинчах равен 0, у верха = Q_Hmin, у низа = Q_Cmin.
            r.CompOffset = -r.QHmin;
        }

        public static PinchDesign Design(PinchResult r, List<PinchStream> streams, HashSet<string> forbidden = null)
        {
            var d = new PinchDesign { DTmin = r?.DTmin ?? 10 };
            _branchId = 0;
            if (r == null || !r.Valid) { d.Warnings.Add("Сначала выполните расчёт таргетинга."); return d; }

            double sh = r.DTmin / 2.0;
            bool threshold = double.IsNaN(r.PinchHot);
            double pinchHot = threshold ? double.PositiveInfinity : r.PinchHot;
            double pinchCold = threshold ? double.NegativeInfinity : r.PinchCold;
            double eps = Math.Max(1e-6, r.QHmin * 1e-9 + 1e-9);

            SynthesizeRegion(d, streams.Where(s => s != null && s.Enabled && s.CpKW > 0).ToList(),
                above: true, pinchHot, pinchCold, threshold, r, sh, eps, forbidden);
            if (!threshold)
                SynthesizeRegion(d, streams.Where(s => s != null && s.Enabled && s.CpKW > 0).ToList(),
                    above: false, pinchHot, pinchCold, threshold, r, sh, eps, forbidden);

            double qh = d.Utilities.Where(u => u.IsHot).Sum(u => u.DutyKW);
            double qc = d.Utilities.Where(u => !u.IsHot).Sum(u => u.DutyKW);
            if (Math.Abs(qh - r.QHmin) > Math.Max(0.01, 0.01 * Math.Max(1, r.QHmin)))
                d.Warnings.Add($"Горячая утилита {qh:0.#} ≠ Q_Hmin {r.QHmin:0.#} — требуется ручная коррекция (сплиты).");
            if (Math.Abs(qc - r.QCmin) > Math.Max(0.01, 0.01 * Math.Max(1, r.QCmin)))
                d.Warnings.Add($"Холодная утилита {qc:0.#} ≠ Q_Cmin {r.QCmin:0.#} — требуется ручная коррекция (сплиты).");

            d.Valid = d.Exchangers.Count > 0;
            return d;
        }

        private static int _branchId = 0;

        private static void SynthesizeRegion(PinchDesign d, List<PinchStream> streams, bool above,
            double pinchHot, double pinchCold, bool threshold, PinchResult r, double sh, double eps, HashSet<string> forbidden)
        {
            string region = above ? "Над пинчем" : "Под пинчем";
            var hot = new List<PinchBranch>();
            var cold = new List<PinchBranch>();

            foreach (var s in streams)
            {
                if (s.IsHot)
                {
                    double tHi = above ? s.Ts : Math.Min(s.Ts, pinchHot);
                    double tLo = above ? (threshold ? s.Tt : Math.Max(s.Tt, pinchHot)) : s.Tt;
                    if (tHi - tLo > 1e-9)
                        hot.Add(new PinchBranch { Id = ++_branchId, Stream = s.Name, Label = s.Name, CP = s.CpKW, TCur = tHi, TEnd = tLo, QRem = s.CpKW * (tHi - tLo), Hot = true, Ts0 = s.Ts, Tt0 = s.Tt });
                }
                else
                {
                    double tLo = above ? Math.Max(s.Ts, pinchCold) : s.Ts;
                    double tHi = above ? s.Tt : Math.Min(s.Tt, pinchCold);
                    if (tHi - tLo > 1e-9)
                        cold.Add(new PinchBranch { Id = ++_branchId, Stream = s.Name, Label = s.Name, CP = s.CpKW, TCur = tLo, TEnd = tHi, QRem = s.CpKW * (tHi - tLo), Hot = false, Ts0 = s.Ts, Tt0 = s.Tt });
                }
            }

            foreach (var b in hot) d.Lanes.Add(new PinchLane { BranchId = b.Id, Label = b.Label, IsHot = true, Above = above, TFrom = b.TCur, TTo = b.TEnd });
            foreach (var b in cold) d.Lanes.Add(new PinchLane { BranchId = b.Id, Label = b.Label, IsHot = false, Above = above, TFrom = b.TCur, TTo = b.TEnd });

            int guard = 0;
            int splits = 0;
            while (hot.Any(b => b.QRem > 1e-9) && cold.Any(b => b.QRem > 1e-9))
            {
                if (++guard > 2000) { d.Warnings.Add(region + ": защита от зацикливания сработала — сеть не завершена."); break; }
                var h = hot.Where(b => b.QRem > 1e-9).OrderByDescending(b => b.CP).First();
                var candidates = cold.Where(b => b.QRem > 1e-9 &&
                    (above ? b.CP >= h.CP - 1e-9 : b.CP <= h.CP + 1e-9) &&
                    (forbidden == null || !forbidden.Contains(h.Stream + "|" + b.Stream))).ToList();
                if (candidates.Count == 0)
                {
                    var hLeft = hot.Where(b => b.QRem > 1e-9).OrderByDescending(b => b.CP).First();
                    if (above)
                    {
                        var cBest = cold.Where(b => b.QRem > 1e-9).OrderByDescending(b => b.CP).FirstOrDefault();
                        if (cBest != null && hLeft.CP - cBest.CP > 1e-9 && splits < 8)
                        {
                            splits++;
                            double dT = hLeft.TCur - hLeft.TEnd;
                            double cp1 = cBest.CP, cp2 = hLeft.CP - cBest.CP;
                            if (cp1 <= 1e-9 || cp2 <= 1e-9 || dT <= 1e-9)
                            { d.Warnings.Add(region + $": «{hLeft.Stream}» не удалось расщепить — нужен ручной сплит."); break; }
                            double q1 = cp1 * dT, q2 = cp2 * dT;
                            if (q1 <= 1e-9 || q2 <= 1e-9)
                            { d.Warnings.Add(region + $": «{hLeft.Stream}» — сплит: недостаточно нагрузки."); break; }
                            int n = hot.Count(b => b.Stream == hLeft.Stream) + 1;
                            int k = 1; foreach (var b in hot.Where(x => x.Stream == hLeft.Stream)) b.Label = hLeft.Stream + $" (ветвь {k++}/{n})";
                            hLeft.CP = cp1; hLeft.QRem = q1;
                            var bNew = new PinchBranch { Id = ++_branchId, Stream = hLeft.Stream, Label = hLeft.Stream + $" (ветвь {n}/{n})", CP = cp2, TCur = hLeft.TCur, TEnd = hLeft.TEnd, QRem = q2, Hot = true, Ts0 = hLeft.Ts0, Tt0 = hLeft.Tt0 };
                            hot.Add(bNew);
                            d.Lanes.Add(new PinchLane { BranchId = bNew.Id, Label = bNew.Label, IsHot = true, Above = above, TFrom = bNew.TCur, TTo = bNew.TEnd });
                            d.Warnings.Add(region + $": горячий поток «{hLeft.Stream}» расщеплён автоматически (правило CP).");
                            continue;
                        }
                        d.Warnings.Add(region + $": горячий поток «{hLeft.Stream}» без пары (нужен сплит/перестановка) — тепло уйдёт в холодную утилиту (нарушение MER).");
                        break;
                    }
                    else
                    {
                        var biggest = cold.Where(b => b.QRem > 1e-9).OrderByDescending(b => b.CP).FirstOrDefault();
                        if (biggest != null && biggest.CP - h.CP > 1e-9 && splits < 8)
                        {
                            splits++;
                            double dT = biggest.TEnd - biggest.TCur;
                            double cp1 = h.CP, cp2 = biggest.CP - h.CP;
                            if (cp1 <= 1e-9 || cp2 <= 1e-9 || dT <= 1e-9)
                            { d.Warnings.Add(region + $": «{biggest.Stream}» не удалось расщепить — нужен ручной сплит."); break; }
                            double q1 = cp1 * dT, q2 = cp2 * dT;
                            if (q1 <= 1e-9 || q2 <= 1e-9)
                            { d.Warnings.Add(region + $": «{biggest.Stream}» — сплит: недостаточно нагрузки."); break; }
                            int n = cold.Count(b => b.Stream == biggest.Stream) + 1;
                            int k = 1; foreach (var b in cold.Where(x => x.Stream == biggest.Stream)) b.Label = biggest.Stream + $" (ветвь {k++}/{n})";
                            biggest.CP = cp1; biggest.QRem = q1;
                            var bNew = new PinchBranch { Id = ++_branchId, Stream = biggest.Stream, Label = biggest.Stream + $" (ветвь {n}/{n})", CP = cp2, TCur = biggest.TCur, TEnd = biggest.TEnd, QRem = q2, Hot = false, Ts0 = biggest.Ts0, Tt0 = biggest.Tt0 };
                            cold.Add(bNew);
                            d.Lanes.Add(new PinchLane { BranchId = bNew.Id, Label = bNew.Label, IsHot = false, Above = above, TFrom = bNew.TCur, TTo = bNew.TEnd });
                            d.Warnings.Add(region + $": холодный поток «{biggest.Stream}» расщеплён автоматически (правило CP).");
                            continue;
                        }
                        break;
                    }
                }
                var c = above ? candidates.OrderBy(b => b.CP).First() : candidates.OrderByDescending(b => b.CP).First();
                double q = Math.Min(h.QRem, c.QRem);
                if (q <= 1e-9) break;
                double thIn = h.TCur, thOut = h.TCur - q / h.CP;
                double tcIn = c.TCur, tcOut = c.TCur + q / c.CP;
                double dtA = thIn - tcOut, dtB = thOut - tcIn;
                if (Math.Min(dtA, dtB) < r.DTmin - 1e-6)
                    d.Warnings.Add(region + $": в аппарате «{h.Stream}–{c.Stream}» ΔT = {Math.Min(dtA, dtB):0.#} < ΔTmin {r.DTmin:0.#}.");
                d.Exchangers.Add(new PinchExchanger { HotName = h.Stream, ColdName = c.Stream, HotBranchId = h.Id, ColdBranchId = c.Id, HotLabel = h.Label, ColdLabel = c.Label, DutyKW = q, ThIn = thIn, ThOut = thOut, TcIn = tcIn, TcOut = tcOut, AbovePinch = above });
                h.TCur = thOut; h.QRem -= q;
                c.TCur = tcOut; c.QRem -= q;
            }

            foreach (var b in hot.Concat(cold)) d.BranchLabels[b.Id] = b.Label;

            double hotLeft = hot.Sum(b => b.QRem);
            double coldLeft = cold.Sum(b => Math.Max(0, b.QRem));
            if (above)
            {
                if (coldLeft > 1e-6) d.Utilities.Add(new PinchUtility { IsHot = true, DutyKW = coldLeft, Region = region });
                if (hotLeft > 1e-6 && threshold) d.Utilities.Add(new PinchUtility { IsHot = false, DutyKW = hotLeft, Region = region });
                else if (hotLeft > 1e-6) d.Warnings.Add(region + $": остаток горячих {hotLeft:0.#} кВт выше пинча — в холодную утилиту нельзя (пересечение пинча).");
            }
            else
            {
                if (hotLeft > 1e-6) d.Utilities.Add(new PinchUtility { IsHot = false, DutyKW = hotLeft, Region = region });
                if (coldLeft > 1e-6) d.Warnings.Add(region + $": остаток холодных {coldLeft:0.#} кВт ниже пинча — в горячую утилиту нельзя (пересечение пинча).");
            }
        }

        public static int UnitCount(PinchDesign d) => d.Exchangers.Count + d.Utilities.Count;

        public static bool MerPreserved(PinchDesign d, PinchResult r)
        {
            if (d == null || r == null || !r.Valid) return false;
            double qh = d.Utilities.Where(u => u.IsHot).Sum(u => u.DutyKW);
            double qc = d.Utilities.Where(u => !u.IsHot).Sum(u => u.DutyKW);
            if (Math.Abs(qh - r.QHmin) > Math.Max(0.01, 0.01 * Math.Max(1, r.QHmin))) return false;
            if (Math.Abs(qc - r.QCmin) > Math.Max(0.01, 0.01 * Math.Max(1, r.QCmin))) return false;
            if (d.Warnings.Any(w => w.Contains("MER") || w.Contains("пересечение") || w.Contains("ниже пинча") || w.Contains("выше пинча"))) return false;
            return true;
        }

        public static PinchDesign MergePass(PinchDesign d)
        {
            bool merged = true;
            while (merged)
            {
                merged = false;
                var groups = d.Exchangers.GroupBy(e => e.AbovePinch ? e.HotName + "|" + e.ColdName + "|A" : e.HotName + "|" + e.ColdName + "|B");
                foreach (var g in groups)
                {
                    var list = g.OrderByDescending(e => e.ThIn).ToList();
                    for (int i = 0; i + 1 < list.Count; i++)
                    {
                        var a = list[i];
                        var b = list[i + 1];
                        
                        if (Math.Abs(a.ThOut - b.ThIn) < 1e-6 && Math.Abs(a.TcOut - b.TcIn) < 1e-6)
                        {
                            a.DutyKW += b.DutyKW;
                            a.ThOut = b.ThOut; a.TcOut = b.TcOut;
                            d.Exchangers.Remove(b);
                            merged = true;
                            break;
                        }
                    }
                    if (merged) break;
                }
            }
            return d;
        }

        public static PinchDesign Optimize(PinchResult r, List<PinchStream> streams, PinchDesign baseDesign)
        {
            var best = MergePass(baseDesign);
            int bestUnits = UnitCount(best);
            for (int iter = 0; iter < 12; iter++)
            {
                bool improved = false;
                foreach (var ex in best.Exchangers.OrderBy(e => e.DutyKW).ToList())
                {
                    var forbidden = new HashSet<string> { ex.HotName + "|" + ex.ColdName };
                    var cand = Design(r, streams, forbidden);
                    cand = MergePass(cand);
                    if (MerPreserved(cand, r) && UnitCount(cand) < bestUnits)
                    {
                        best = cand; bestUnits = UnitCount(cand); improved = true;
                        break;
                    }
                }
                if (!improved) break;
            }
            return best;
        }

        public static int LoopCount(PinchDesign d)
        {
            var nodes = new HashSet<int>();
            foreach (var e in d.Exchangers) { nodes.Add(e.HotBranchId); nodes.Add(e.ColdBranchId); }
            var adj = new Dictionary<int, List<int>>();
            void AddEdge(int a, int b)
            {
                if (!adj.ContainsKey(a)) adj[a] = new List<int>();
                if (!adj.ContainsKey(b)) adj[b] = new List<int>();
                adj[a].Add(b); adj[b].Add(a);
            }
            foreach (var e in d.Exchangers) AddEdge(e.HotBranchId, e.ColdBranchId);
            int comps = 0; var seen = new HashSet<int>();
            foreach (var n in nodes)
            {
                if (seen.Contains(n)) continue; comps++;
                var st = new Stack<int>(); st.Push(n); seen.Add(n);
                while (st.Count > 0)
                {
                    var cur = st.Pop();
                    if (adj.TryGetValue(cur, out var nb)) foreach (var m in nb) if (!seen.Contains(m)) { seen.Add(m); st.Push(m); }
                }
            }
            return Math.Max(0, d.Exchangers.Count - nodes.Count + comps);
        }

        public static PinchEconomics EvaluateTAC(PinchDesign d, double uKWm2K = 0.8,
            double hoursPerYear = 8000, double hotCostPerKWh = 0.03, double coldCostPerKWh = 0.005)
        {
            var ec = new PinchEconomics();
            if (d == null || !d.Valid) { ec.Error = "Сеть не синтезирована."; return ec; }
            double capexSum = 0;
            foreach (var e in d.Exchangers)
            {
                double dt1 = e.ThIn - e.TcOut, dt2 = e.ThOut - e.TcIn;
                if (dt1 <= 0.01 || dt2 <= 0.01)
                {
                    ec.Error = $"Аппарат «{e.HotName}–{e.ColdName}»: температурная схема с ΔT ≤ 0 — проверьте данные.";
                    return ec;
                }
                double lmtd;
                if (Math.Abs(dt1 - dt2) < 1e-6) lmtd = dt1;
                else lmtd = (dt1 - dt2) / Math.Log(dt1 / dt2);
                double area = e.DutyKW / (uKWm2K * lmtd);
                double capex = 8000.0 + 750.0 * Math.Pow(area, 0.8);
                capexSum += capex;
                ec.TotalAreaM2 += area;
                ec.Items.Add($"{e.HotName}–{e.ColdName}: Q={e.DutyKW:0.#} кВт, LMTD={lmtd:0.#} K, S={area:0.#} м², капзатраты={capex:0} $");
            }
            foreach (var u in d.Utilities)
                ec.Items.Add($"{(u.IsHot ? "Горячая" : "Холодная")} утилита ({u.Region}): {u.DutyKW:0.#} кВт");
            ec.CapexAnnual = 0.2 * capexSum;
            double qh = d.Utilities.Where(x => x.IsHot).Sum(x => x.DutyKW);
            double qc = d.Utilities.Where(x => !x.IsHot).Sum(x => x.DutyKW);
            ec.OpexAnnual = hoursPerYear * (qh * hotCostPerKWh + qc * coldCostPerKWh);
            ec.TAC = ec.CapexAnnual + ec.OpexAnnual;
            ec.Valid = true;
            return ec;
        }
    }
}
// ==============================================================================



