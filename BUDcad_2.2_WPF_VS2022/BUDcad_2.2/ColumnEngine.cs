

using System;
using System.Collections.Generic;
using System.Linq;

namespace TechScheme
{
    /// <summary>
    /// v56 (реестр п.1): колонна-абсорбер — тарелки ВНУТРИ объекта (не отдельные объекты).
    /// Тарелка = сепаратор-ячейка с flash (FlashEngine.FromMoleFractions), внутренние
    /// рецикл-связи (жидкость вниз / пар вверх), волна расчёта от крайних точек с
    /// тик-бюджетом, релаксация (иллюзия динамики), давление по высоте линейно,
    /// мониторинг сходимости колоночного блока.
    /// </summary>
    public static partial class ColumnEngine
    {
        public const int WaveBudgetMin = 1;
        public const int WaveBudgetMax = 64;
        public const double ConvergedThreshold = 1e-3; // v78: устаревший residual-порог (совместимость)
        public const int ConvergedStreak = 3;          // v78: устаревшее окно residual (совместимость)
        // v78 (КП2.1-С6, пороги приняты владельцем 19:4x): составная метрика сходимости
        public const double ConvL1Good = 1e-4;   // L1 «сошлась»
        public const double ConvL1Bad = 1e-2;    // L1 «не сошлась»
        public const double ConvTGood = 0.1;     // L∞ (°C) «сошлась»
        public const double ConvTBad = 5.0;      // L∞ (°C) «не сошлась»
        public const int ConvStreakC6 = 5;       // окно подряд для статуса «СОШЛАСЬ»

        static readonly Dictionary<int, int> _liqCursor = new Dictionary<int, int>();
        static readonly Dictionary<int, int> _vapCursor = new Dictionary<int, int>();
        static readonly Dictionary<int, int> _convStreak = new Dictionary<int, int>();
        static readonly Dictionary<int, List<double>> _prevMass = new Dictionary<int, List<double>>();
        static readonly Dictionary<int, List<double>> _prevTemps = new Dictionary<int, List<double>>();

        /// <summary>v78 (КП2.1-С6): составная метрика сходимости колонны.
        /// L1 по массовому профилю: Σ|Δm_j| / Σ m_j (массы LiquidMass+VaporMass тарелок);
        /// L∞ по температурам тарелок: max |ΔT_j|, °C. hasPrev=false — профиль прошлого тика
        /// не собран (первый тик/рестарт) — статус «ТРЕНД» до набора окна.</summary>
        public static (double l1, double linf, bool hasPrev) ComputeConvMetrics(List<double> prevMass, List<double> prevTemps, List<ColumnTrayData> trays)
        {
            if (trays == null || trays.Count == 0) return (0.0, 0.0, false);
            bool hasPrev = prevMass != null && prevTemps != null && prevMass.Count == trays.Count && prevTemps.Count == trays.Count;
            if (!hasPrev) return (double.NaN, double.NaN, false);
            double dm = 0.0, mTot = 0.0, dTmax = 0.0;
            for (int j = 0; j < trays.Count; j++)
            {
                double mNew = Math.Max(0.0, trays[j].LiquidMass) + Math.Max(0.0, trays[j].VaporMass);
                dm += Math.Abs(mNew - prevMass[j]);
                mTot += mNew;
                dTmax = Math.Max(dTmax, Math.Abs(trays[j].TemperatureC - prevTemps[j]));
            }
            double l1 = mTot > 1e-9 ? dm / mTot : 0.0;
            return (l1, dTmax, true);
        }

        /// <summary>v78 (КП2.1-С6): статус сходимости по составной метрике — «СОШЛАСЬ»
        /// (обе метрики ниже порогов «сошлась» N подряд), «НЕ СОШЛАСЬ» (любая выше порога
        /// «не сошлась»), иначе «ТРЕНД». Цвета: зелёный/янтарный/красный — строка статуса
        /// монитора, БЕЗ модалок (решение владельца).</summary>
        public static (string text, int r, int g, int b) ConvStatus(SceneObject col, bool hasPrev, int streak)
        {
            if (col == null || !hasPrev || double.IsNaN(col.ColumnL1Residual) || double.IsNaN(col.ColumnLinfResidual))
                return ("ТРЕНД", 230, 185, 60);
            bool good = col.ColumnL1Residual < ConvL1Good && col.ColumnLinfResidual < ConvTGood;
            bool bad = col.ColumnL1Residual > ConvL1Bad || col.ColumnLinfResidual > ConvTBad;
            if (good && streak >= ConvStreakC6) return ("СОШЛАСЬ", 76, 175, 80);
            if (bad) return ("НЕ СОШЛАСЬ", 220, 85, 80);
            return ("ТРЕНД", 230, 185, 60);
        }

        /// <summary>v78: живой статус для монитора (streak из внутреннего состояния; legacy-флаг
        /// ColumnConverged при отсутствии метрик — статус «СОШЛАСЬ», совместимость со старыми проектами).</summary>
        public static (string text, int r, int g, int b) ConvStatusLive(SceneObject col)
        {
            _convStreak.TryGetValue(col?.Id ?? -1, out int streak);
            bool hasPrev = col != null && !double.IsNaN(col.ColumnL1Residual) && !double.IsNaN(col.ColumnLinfResidual);
            if (!hasPrev && col != null && col.ColumnConverged) return ("СОШЛАСЬ", 76, 175, 80);
            return ConvStatus(col, hasPrev, streak);
        }

        /// <summary>Синхронизация списка тарелок с ColumnTrays (вызывается и из UI).</summary>
        public static void EnsureStates(SceneObject col)
        {
            if (col == null) return;
            int n = Math.Max(1, Math.Min(200, col.ColumnTrays));
            if (col.ColumnTrayStates == null) col.ColumnTrayStates = new List<ColumnTrayData>();
            while (col.ColumnTrayStates.Count < n)
            {
                col.ColumnTrayStates.Add(new ColumnTrayData
                {
                    Index = col.ColumnTrayStates.Count,
                    PressureBar = Math.Max(0.05, col.Pressure),
                    TemperatureC = col.Temperature,
                    LiquidMass = 0.0, VaporMass = 0.0, LevelFrac = 0.3,
                    LiquidComposition = new List<double>(), VaporComposition = new List<double>()
                });
            }
            if (col.ColumnTrayStates.Count > n) col.ColumnTrayStates.RemoveRange(n, col.ColumnTrayStates.Count - n);
            for (int i = 0; i < col.ColumnTrayStates.Count; i++) col.ColumnTrayStates[i].Index = i;
            if (col.ColumnFlows == null) col.ColumnFlows = new List<ColumnFlowSpec>();
            if (Math.Abs(col.VesselDiameter - col.ColumnDiameterM) > 1e-6) col.VesselDiameter = col.ColumnDiameterM;
        }

        public static double ColumnVolumeM3(SceneObject col)
        {
            if (col == null) return 1.0;
            return Math.PI / 4.0 * Math.Max(0.05, col.ColumnDiameterM) * Math.Max(0.5, col.ColumnHeightM);
        }

        public static double TrayHoldupKg(SceneObject col, int idx, int n)
        {
            double rho = 800.0;
            double v = ColumnVolumeM3(col) * 0.35 / Math.Max(1, n);
            return Math.Max(1.0, rho * v) * (idx == n - 1 ? 3.0 : 1.0);
        }

        static List<double> Norm(List<double> src)
        {
            if (src == null) return null;
            double s = src.Sum();
            if (s <= 1e-9) return null;
            return src.Select(x => x / s).ToList();
        }

        /// <summary>Моль-доли тарелки (нормированные) или null — если пусто.</summary>
        static List<double> TrayMole(ColumnTrayData tr, SceneObject col)
        {
            var src = (tr.LiquidComposition != null && tr.LiquidComposition.Sum() > 1e-9) ? tr.LiquidComposition
                    : (tr.VaporComposition != null && tr.VaporComposition.Sum() > 1e-9) ? tr.VaporComposition : null;
            if (src == null) { var mo = TemperaturePropagator.MoleFromComposition(col); src = mo != null ? new List<double>(mo) : null; }
            return Norm(src);
        }

        /// <summary>Моль-доли объекта-источника (фаза по Liquid/Vapor, иначе общий).</summary>
        public static List<double> ObjectMole(SceneObject o)
        {
            if (o == null) return null;
            var src = (o.LiquidComposition != null && o.LiquidComposition.Sum() > 1e-9) ? o.LiquidComposition
                    : (o.VaporComposition != null && o.VaporComposition.Sum() > 1e-9) ? o.VaporComposition : null;
            if (src == null) { var mo = TemperaturePropagator.MoleFromComposition(o); src = mo != null ? new List<double>(mo) : null; }
            return Norm(src);
        }

        /// <summary>Масса потока за тик, кг: q [м³/ч] × dt [с] × ρ [кг/м³].</summary>
        public static double FlowMassKg(double qM3h, double dt, double rhoKgM3)
        {
            return Math.Abs(qM3h) * Math.Max(0.01, dt) / 3600.0 * Math.Max(1.0, rhoKgM3);
        }

        /// <summary>Расход через штюцер из гидравлического решения, м³/ч (со знаком).</summary>
        public static double NozzleFlowM3h(HydraulicResult res, int connId)
        {
            if (res == null) return 0.0;
            var e = res.Edges.FirstOrDefault(x => x.ConnId == connId);
            return e != null ? e.Q : 0.0;
        }

        public static void ResetWave(SceneObject col)
        {
            if (col == null) return;
            _liqCursor.Remove(col.Id);
            _vapCursor.Remove(col.Id);
            _convStreak.Remove(col.Id);
            // v78 (КП2.1-С6): рестарт расчёта — метрики заново (первый тик — «ТРЕНД»)
            _prevMass.Remove(col.Id);
            _prevTemps.Remove(col.Id);
        }

        /// <summary>Текущая позиция волны: (фронт жидкости, фронт пара). Публично для эталонов.</summary>
        public static (int liqFront, int vapFront) WaveRange(SceneObject col, int n)
        {
            _liqCursor.TryGetValue(col.Id, out int lf);
            _vapCursor.TryGetValue(col.Id, out int vf);
            if (vf <= 0) vf = n;
            return (Math.Min(lf, Math.Max(0, n - 1)), Math.Max(1, Math.Min(vf, n)));
        }

        /// <summary>Шаг всех колонн сцены за тик (вызывается из SimulateTick после решения сети).</summary>
        public static void StepColumns(List<SceneObject> objects, HydraulicResult res, List<SceneConnection> connections,
            HydraulicSettings settings, double dt, List<string> warnings)
        {
            if (objects == null) return;
            foreach (var col in objects)
            {
                if (col == null || col.Kind != ObjectKind.Column) continue;
                try { StepColumn(col, res, connections, settings, dt, warnings, objects); }
                catch (Exception ex) { warnings?.Add($"Колонна «{col.Name}»: ошибка шага — {ex.Message}"); }
            }
        }

        static void StepColumn(SceneObject col, HydraulicResult res, List<SceneConnection> connections,
            HydraulicSettings settings, double dt, List<string> warnings, List<SceneObject> objects)
        {
            EnsureStates(col);
            var trays = col.ColumnTrayStates;
            int n = trays.Count;
            if (n == 0) return;
            double dtS = Math.Max(0.01, Math.Min(60.0, dt <= 0 ? 1.0 : dt));
            double alpha = Math.Max(0.05, Math.Min(1.0, col.ColumnRelaxFactor));
            double pTop = (col.GasPressure > 0.05) ? col.GasPressure : Math.Max(0.05, col.Pressure);

            // --- линейное давление по высоте ---
            double dpTray = Math.Max(0.0, col.ColumnTrayDpBar);
            for (int j = 0; j < n; j++) trays[j].PressureBar = Math.Max(0.05, pTop - j * dpTray);

            // --- внешние потоки: масса за тик в тарелки по подключениям ---
            var inflowKg = new double[n];
            var outflowKg = new double[n];
            var inflowComp = new List<double>[n];
            if (connections != null && res != null)
            {
                var byId = new Dictionary<int, SceneObject>();
                foreach (var o in objects) if (o != null) byId[o.Id] = o;
                foreach (var c in connections)
                {
                    if (c == null) continue;
                    int otherId = 0, nozzleId = 0; bool toColumn = false;
                    if (c.ToId == col.Id) { otherId = c.FromId; nozzleId = c.ToNozzleId; toColumn = true; }
                    else if (c.FromId == col.Id) { otherId = c.ToId; nozzleId = c.FromNozzleId; toColumn = false; }
                    else continue;
                    if (nozzleId == 0) continue;
                    var specFlow = col.ColumnFlows.FirstOrDefault(f => f != null && f.NozzleId == nozzleId);
                    if (specFlow == null) continue; // штюцер без роли — мимо модели
                    int st = Math.Max(0, Math.Min(n - 1, specFlow.StageIndex));
                    double q = NozzleFlowM3h(res, c.Id); // + от From к To
                    if (!toColumn) q = -q;
                    var srcObj = byId.TryGetValue(otherId, out var so2) ? so2 : null;
                    var mole = (toColumn && Math.Abs(q) > 1e-9) ? ObjectMole(srcObj) ?? TrayMole(trays[st], col) : null;
                    double rho = 800.0;
                    if (mole != null)
                    {
                        var arr = mole.ToArray();
                        if (q >= 0) rho = HydraulicEngine.CalculateLiquidDensity(arr, srcObj?.Temperature ?? col.Temperature);
                        else rho = HydraulicEngine.CalculateDensity(arr, trays[st].TemperatureC, Math.Max(0.05, trays[st].PressureBar));
                        if (rho <= 1e-6 || double.IsNaN(rho)) rho = 800.0;
                    }
                    double m = FlowMassKg(q, dtS, rho);
                    if (m >= 0)
                    {
                        inflowKg[st] += m;
                        if (mole != null && m > 0) inflowComp[st] = mole;
                    }
                    else outflowKg[st] += -m;
                }
            }

            // --- входы/отборы применяются ко ВСЕМ тарелкам сразу (недосчитанные тарелки
            // накапливают массу; flash и релаксация приедут при подходе фронта волны) ---
            for (int st = 0; st < n; st++)
            {
                if (inflowKg[st] > 1e-12)
                {
                    trays[st].LiquidMass += inflowKg[st];
                    if (inflowComp[st] != null && (trays[st].LiquidComposition == null || trays[st].LiquidComposition.Sum() <= 1e-9))
                        trays[st].LiquidComposition = new List<double>(inflowComp[st]); // первая порция задаёт состав
                }
                if (outflowKg[st] > 1e-12)
                {
                    double avail = trays[st].LiquidMass + trays[st].VaporMass;
                    if (outflowKg[st] > avail + 1e-9)
                        warnings?.Add($"Колонна «{col.Name}»: отбор через штюцер больше удержания тарелки {st + 1} — отбор ограничен удержанием."); // v56 (п.1)
                    double take = Math.Min(outflowKg[st], avail);
                    double takeL = Math.Min(take, trays[st].LiquidMass);
                    trays[st].LiquidMass -= takeL; trays[st].VaporMass -= (take - takeL);
                }
            }

            // --- волна расчёта с тик-бюджетом: два фронта (жидкость сверху вниз, пар снизу вверх) ---
            _liqCursor.TryGetValue(col.Id, out int lf);
            _vapCursor.TryGetValue(col.Id, out int vf);
            if (vf <= 0) vf = n;
            if (lf >= n) lf = 0;
            int budget = Math.Max(WaveBudgetMin, Math.Min(WaveBudgetMax, col.ColumnTickBudget));
            int liqEnd = Math.Min(n, lf + budget);
            int vapStart = Math.Max(0, vf - budget);

            double residual = 0.0;
            int processed = 0;
            for (int j = lf; j < liqEnd; j++)
            {
                residual += StepTray(col, trays, j, alpha, n);
                processed++;
                double holdup = TrayHoldupKg(col, j, n);
                double excess = trays[j].LiquidMass - holdup * 1.2;
                if (excess > 0 && j + 1 < n)
                {
                    double take = Math.Min(excess, trays[j].LiquidMass);
                    trays[j].LiquidMass -= take;
                    trays[j + 1].LiquidMass += take; // рецикл: жидкость вниз
                }
            }
            for (int j = n - 1; j >= vapStart; j--)
            {
                residual += StepTray(col, trays, j, alpha, n);
                processed++;
                double holdup = TrayHoldupKg(col, j, n);
                double excess = trays[j].VaporMass - holdup * 1.2;
                if (excess > 0 && j - 1 >= 0)
                {
                    double take = Math.Min(excess, trays[j].VaporMass);
                    trays[j].VaporMass -= take;
                    trays[j - 1].VaporMass += take; // рецикл: пар вверх
                }
            }
            if (processed > 0) residual /= processed;

            _liqCursor[col.Id] = (liqEnd >= n) ? 0 : liqEnd;
            _vapCursor[col.Id] = (vapStart <= 0) ? n : vapStart;

            // --- мониторинг сходимости колоночного блока ---
            // v78 (КП2.1-С6): составная метрика — L1 по массовому профилю + L∞ по температурам;
            // статус «СОШЛАСЬ» = обе метрики ниже порогов ConvStreakC6=5 тиков подряд
            _prevMass.TryGetValue(col.Id, out var pm78);
            _prevTemps.TryGetValue(col.Id, out var pt78);
            var (l178, linf78, hasPrev78) = ComputeConvMetrics(pm78, pt78, trays);
            col.ColumnL1Residual = l178;
            col.ColumnLinfResidual = linf78;
            _convStreak.TryGetValue(col.Id, out int streak);
            if (hasPrev78 && l178 < ConvL1Good && linf78 < ConvTGood) streak++;
            else streak = 0;
            _convStreak[col.Id] = streak;
            col.ColumnConverged = streak >= ConvStreakC6;
            _prevMass[col.Id] = trays.Select(t => Math.Max(0.0, t.LiquidMass) + Math.Max(0.0, t.VaporMass)).ToList();
            _prevTemps[col.Id] = trays.Select(t => t.TemperatureC).ToList();

            // --- куб: ретрансляция в гидравлическую границу ---
            var bottom = trays[n - 1];
            double vCol = ColumnVolumeM3(col);
            double rhoCube = 800.0;
            var moleB = TrayMole(bottom, col);
            if (moleB != null)
                rhoCube = HydraulicEngine.CalculateLiquidDensity(moleB.ToArray(), bottom.TemperatureC);
            if (rhoCube <= 1e-6 || double.IsNaN(rhoCube)) rhoCube = 800.0;
            double mCube = bottom.LiquidMass + bottom.VaporMass;
            col.LiquidLevel = Math.Max(0.0, Math.Min(1.0, mCube / Math.Max(1.0, rhoCube * Math.Max(0.01, vCol))));
            col.GasPressure = bottom.PressureBar;
            col.Temperature = bottom.TemperatureC;
        }

        static double StepTray(SceneObject col, List<ColumnTrayData> trays, int j, double alpha, int n)
        {
            var tr = trays[j];
            double prevTotal = tr.LiquidMass + tr.VaporMass;
            var mole = TrayMole(tr, col);
            if (mole != null && prevTotal > 1e-9)
            {
                var fl = FlashEngine.FromMoleFractions(mole.ToArray(), Math.Max(0.05, tr.PressureBar), tr.TemperatureC);
                double beta = Math.Max(0.0, Math.Min(1.0, fl.Beta));
                double mTotal = Math.Max(0.0, prevTotal);
                double liqRaw = mTotal * (1.0 - beta);
                double vapRaw = mTotal * beta;
                tr.LiquidMass = alpha * liqRaw + (1.0 - alpha) * tr.LiquidMass;
                tr.VaporMass = alpha * vapRaw + (1.0 - alpha) * tr.VaporMass;
                if (fl.X != null && fl.X.Length > 0)
                    tr.LiquidComposition = Blend(tr.LiquidComposition, fl.X, alpha);
                if (fl.Y != null && fl.Y.Length > 0)
                    tr.VaporComposition = Blend(tr.VaporComposition, fl.Y, alpha);
            }
            double holdup = TrayHoldupKg(col, j, n);
            tr.LevelFrac = Math.Max(0.0, Math.Min(1.0, tr.LiquidMass / Math.Max(1.0, holdup)));
            double newTotal = tr.LiquidMass + tr.VaporMass;
            return Math.Abs(newTotal - prevTotal) / Math.Max(1.0, Math.Max(prevTotal, newTotal));
        }

        static List<double> Blend(List<double> prev, double[] fresh, double alpha)
        {
            int nc = ComponentLibrary.MaxComponents;
            var res = new List<double>(new double[nc]);
            double fs = 0.0; for (int i = 0; i < fresh.Length && i < nc; i++) fs += fresh[i];
            if (fs <= 1e-12) return prev ?? res;
            for (int i = 0; i < nc; i++)
            {
                double p = (prev != null && i < prev.Count) ? prev[i] : 0.0;
                double f = (i < fresh.Length ? fresh[i] : 0.0) / fs;
                res[i] = alpha * f + (1.0 - alpha) * p;
            }
            return res;
        }
        /// <summary>v67 (п.1, фаза 2.2, план XXIII (д)): снимок колонны для монитора —
        /// статический хелпер без WinForms (эталоны на Linux). Статус сходимости, волна
        /// расчёта, профиль тарелок, подключения HYSYS-стиля.</summary>
        public static string BuildSnapshot(SceneObject col)
        {
            if (col == null) return "Колонна не задана";
            var lines = new List<string>();
            string title = "Колонна «" + (string.IsNullOrEmpty(col.Name) ? "?" : col.Name) + "»";
            string ctype = string.IsNullOrEmpty(col.ColumnType) ? "Absorber" : col.ColumnType;
            title += " — " + ctype + ", тарелок: " + col.ColumnTrays;
            lines.Add(title);
            // v78 (КП2.1-С6): статус по составной метрике (L1 + L∞) вместо одного residual
            var st78 = ConvStatusLive(col);
            string l1Txt78 = double.IsNaN(col.ColumnL1Residual) ? "—" : col.ColumnL1Residual.ToString("0.###E+0");
            string linfTxt78 = double.IsNaN(col.ColumnLinfResidual) ? "—" : col.ColumnLinfResidual.ToString("0.###") + " °C";
            lines.Add("Сходимость: " + st78.Item1
                + " — L1 " + l1Txt78 + " · L∞ " + linfTxt78
                + " (пороги " + ConvL1Good.ToString("0.0E0") + " · " + ConvTGood.ToString("0.##") + " °C; окно " + ConvStreakC6 + " тиков)"
                + (col.ColumnResidual > 0 ? "; остаток " + col.ColumnResidual.ToString("0.###E+0") : ""));
            lines.Add("Волна расчёта: курсор " + col.ColumnWaveCursor + " из " + col.ColumnTrays
                + "; тик-бюджет " + col.ColumnTickBudget + " тарелок/тик; релаксация " + col.ColumnRelaxFactor.ToString("0.##"));
            lines.Add(new string('─', 86));
            if (col.ColumnTrayStates == null || col.ColumnTrayStates.Count == 0)
            {
                lines.Add("Состояний тарелок нет — стартуйте расчёт (профиль появится по волне расчёта).");
            }
            else
            {
                lines.Add(" #   P, бар    T, °C      L, кг      V, кг   уровень  (первый состав, %)");
                foreach (var t in col.ColumnTrayStates)
                {
                    if (t == null) continue;
                    string comp = "-";
                    if (t.LiquidComposition != null && t.LiquidComposition.Count > 0)
                        comp = t.LiquidComposition[0].ToString("0.#") + "%";
                    lines.Add(string.Format("{0,3}  {1,8:0.###}  {2,8:0.#}  {3,9:0.###}  {4,9:0.###}   {5,5:P0}   {6}",
                        t.Index + 1, t.PressureBar, t.TemperatureC, t.LiquidMass, t.VaporMass, t.LevelFrac, comp));
                }
            }
            lines.Add(new string('─', 86));
            if (col.ColumnFlows != null && col.ColumnFlows.Count > 0)
            {
                lines.Add("Подключения (HYSYS-стиль):");
                foreach (var f in col.ColumnFlows)
                {
                    if (f == null) continue;
                    lines.Add("  " + (string.IsNullOrEmpty(f.Role) ? "?" : f.Role)
                        + " → тарелка " + (f.StageIndex + 1)
                        + (string.IsNullOrEmpty(f.Name) ? "" : " (штюцер «" + f.Name + "»)"));
                }
            }
            else lines.Add("Подключения не заданы (Feed/Reflux/Distillate/Bottom/OverheadVapor — в свойствах объекта).");
            return string.Join("\n", lines);
        }
    }
}



