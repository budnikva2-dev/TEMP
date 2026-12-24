

// Автотюнер ПИД: Nelder–Mead по симплексу, критерий IAE; снапшот/восстановление состояния сцены.
// ============================================================================
using System;
using System.Collections.Generic;
using System.Linq;

namespace TechScheme
{
    public class PidTuneResult
    {
        public double BestKp, BestTi, BestTd;
        public double InitialIae, FinalIae;
        public double InitialKp, InitialTi, InitialTd;
        public bool Converged;
        public int Evaluations;
        public int Iterations;
        public string Message = "";
        public List<string> Trace = new List<string>();
    }

    /// <summary>
    /// Автонастройка ПИД-регулятора методом Nelder–Mead по критерию IAE.
    /// 
    /// Идея:
    ///   1. Сохранить исходное состояние (Kp/Ti/Td, открытие арматуры, PidIae).
    ///   2. Cost(Kp, Ti, Td) — прогон симуляции на ticks шагов, вернуть накопленный IAE.
    ///   3. Nelder–Mead по (log10 Kp, log10 Ti, log10 Td), 4 точки симплекса.
    ///   4. Восстановить исходное состояние (арматуру и PidIae), вернуть лучшие (Kp, Ti, Td).
    /// 
    /// Требования:
    ///   - Контроллер должен иметь PidTargetConnId, указывающий на трубу с арматурой.
    ///   - Пользователь не должен менять схему во время Tune (форма модальная — ок).
    /// </summary>
    /// <summary>
    /// Единый профиль тика симуляции: используется и в рантайме (OnSimTick), и в автонастройке ПИД,
    /// чтобы настройки прогона совпадали с рабочим режимом (ревью п.2.14).
    /// </summary>
    public static class SimTickProfile
    {
        // v27: 10 итераций на тик не сходились при резкой смене сопротивления арматуры —
        // по линиям выводились несогласованные расходы (симптом: 1615 / 146 / 800).
        // v28: корень разбаланса — кламп R_eff=1e6 (см. GgaSolver v28), а не число итераций;
        // бюджет поднимаем до 150: при релаксации 0.2 честная сходимость серии занимает
        // 48-75 итераций (эталонный порт, кламп 1e8), 40 не хватало.
        public const int MaxIterationsPerTick = 150;
        public const double DefaultTickSeconds = 1.0;

        /// <summary>
        /// v29: эффективный кламп R_eff. Проекты, сохранённые до v28, хранят старое умолчание 1e6,
        /// которое душило сходимость GGA (см. GgaSolver v28) — значения 1e6 и нулевые перекрываются
        /// минимумом 1e8; пользовательские значения 1e7 и выше (кроме 1e6) сохраняются как есть.
        /// </summary>
        public static double EffectiveReffMax(double stored) =>
            // v39 (ревью 8): жёсткая миграция — любые значения ниже 1e12 поднимаются (маскировали
            // утечку обратного клапана: R_rev = R/leak², при leak=0.01 это 1e4·R > ReffMax=1e6).
            stored < 1e12 ? 1e12 : stored;
        public const bool SimMode = true;
        public const bool AddNoise = true;
        public const double NoiseAmplitude = 0.005;
        public const double MinPressureBar = 0.001;
    }

    /// <summary>Снимок динамического состояния объекта сцены (ревью п.2.12).</summary>
    public sealed class ObjSnapshot
    {
        public SceneObject O;
        public double LiquidLevel, GasPressure, VaporMass, LiquidMass, RelaxedValue;
        public double PidIntegral, PidPrevError, PidOutput, PidIae;
        public double PidPrevPv, PidDpvFilt; // v53 (B7)
        public List<double> VaporComposition, LiquidComposition;
        public List<double> SensorHistory;
    }

    public static class PidTuner
    {
        /// <summary>Захват динамического состояния всех объектов (LiquidLevel, GasPressure, фазы, ПИД-состояния).</summary>
        private static List<ObjSnapshot> CaptureObjects(List<SceneObject> objects)
        {
            var snap = new List<ObjSnapshot>();
            foreach (var o in objects ?? new List<SceneObject>())
            {
                if (o == null) continue;
                snap.Add(new ObjSnapshot
                {
                    O = o,
                    LiquidLevel = o.LiquidLevel,
                    GasPressure = o.GasPressure,
                    VaporMass = o.VaporMass,
                    LiquidMass = o.LiquidMass,
                    RelaxedValue = o.RelaxedValue,
                    PidIntegral = o.PidIntegral,
                    PidPrevError = o.PidPrevError,
                    PidPrevPv = o.PidPrevPv,
                    PidDpvFilt = o.PidDpvFilt,
                    PidOutput = o.PidOutput,
                    PidIae = o.PidIae,
                    VaporComposition = o.VaporComposition != null ? new List<double>(o.VaporComposition) : null,
                    LiquidComposition = o.LiquidComposition != null ? new List<double>(o.LiquidComposition) : null,
                    SensorHistory = o.SensorHistory != null ? new List<double>(o.SensorHistory) : null
                });
            }
            return snap;
        }

        private static void RestoreObjects(List<ObjSnapshot> snap)
        {
            if (snap == null) return;
            foreach (var s in snap)
            {
                var o = s.O;
                if (o == null) continue;
                o.LiquidLevel = s.LiquidLevel;
                o.GasPressure = s.GasPressure;
                o.VaporMass = s.VaporMass;
                o.LiquidMass = s.LiquidMass;
                o.RelaxedValue = s.RelaxedValue;
                o.PidIntegral = s.PidIntegral;
                o.PidPrevError = s.PidPrevError;
                o.PidPrevPv = s.PidPrevPv;
                o.PidDpvFilt = s.PidDpvFilt;
                o.PidOutput = s.PidOutput;
                o.PidIae = s.PidIae;
                o.VaporComposition = s.VaporComposition != null ? new List<double>(s.VaporComposition) : new List<double>();
                o.LiquidComposition = s.LiquidComposition != null ? new List<double>(s.LiquidComposition) : new List<double>();
                if (s.SensorHistory != null) o.SensorHistory = new List<double>(s.SensorHistory);
            }
        }

        // Границы (логарифмические). Kp ∈ [1e-3, 1e3], Ti ∈ [0.1, 1e4], Td ∈ [0.01, 1e3].
        private const double LogKpMin = -3.0, LogKpMax = 3.0;
        private const double LogTiMin = -1.0, LogTiMax = 4.0;
        private const double LogTdMin = -2.0, LogTdMax = 3.0;

        public static PidTuneResult Tune(
            SceneObject controller,
            List<SceneObject> objects,
            List<SceneConnection> connections,
            HydraulicSettings settings,
            HydraulicResult initialResult = null,
            int ticks = 100,
            double dt = 0.5,
            int maxIterations = 80,
            IProgress<string> progress = null)
        {
            var result = new PidTuneResult();
            if (controller == null || controller.Kind != ObjectKind.Controller)
            {
                result.Message = "Автонастройка возможна только для объекта-регулятора.";
                return result;
            }
            if (controller.PidTargetConnId <= 0)
            {
                result.Message = "У регулятора не задана целевая труба (PidTargetConnId).";
                return result;
            }
            var targetConn = connections.FirstOrDefault(c => c.Id == controller.PidTargetConnId);
            if (targetConn == null)
            {
                result.Message = "Целевая труба не найдена.";
                return result;
            }
            if (!targetConn.HasFittings)
            {
                result.Message = "На целевой трубе нет арматуры — ПИД не сможет влиять на расход.";
                return result;
            }

            if (ticks < 10) ticks = 10;
            if (ticks > 500) ticks = 500;
            if (maxIterations < 10) maxIterations = 10;
            if (maxIterations > 400) maxIterations = 400;
            if (dt <= 0) dt = SimTickProfile.DefaultTickSeconds;

            progress?.Report("Сохранение исходного состояния…");

            // 1) Сохранить исходное состояние
            double oldKp = controller.PidKp;
            double oldTi = controller.PidTi;
            double oldTd = controller.PidTd;
            double oldIntegral = controller.PidIntegral;
            double oldPrevError = controller.PidPrevError;
            double oldOutput = controller.PidOutput;
            double oldIae = controller.PidIae;

            var fittingStates = new List<(ArmatureFitting fitting, double open, double actual)>();
            foreach (var c in connections)
            {
                if (c?.Branches == null) continue;
                foreach (var br in c.Branches)
                {
                    if (br?.Fittings == null) continue;
                    foreach (var f in br.Fittings)
                        if (f != null) fittingStates.Add((f, f.Open, f.ActualOpen));
                }
            }

            result.InitialKp = oldKp;
            result.InitialTi = oldTi;
            result.InitialTd = oldTd;

            // Полный снимок динамического состояния сцены: без отката на каждый прогон
            // кандидаты стартуют из последствий предыдущего — оценка не воспроизводима (ревью п.2.12)
            var objSnap = CaptureObjects(objects);

            try
            {
                // 2) Убедиться, что стартовая точка в допустимых границах
                double kp0 = ClampLog(oldKp, LogKpMin, LogKpMax);
                double ti0 = ClampLog(oldTi, LogTiMin, LogTiMax);
                double td0 = ClampLog(oldTd, LogTdMin, LogTdMax);
                if (oldTi <= 1e-6) ti0 = LogTiMax;
                if (oldTd <= 1e-6) td0 = LogTdMin;

                // 3) Начальная оценка IAE
                progress?.Report("Начальная оценка IAE…");
                controller.PidKp = Math.Pow(10, kp0);
                controller.PidTi = Math.Pow(10, ti0);
                controller.PidTd = Math.Pow(10, td0);
                double iae0 = EvaluateCost(controller, objects, connections, settings, initialResult, ticks, dt, objSnap, fittingStates);
                result.InitialIae = iae0;
                result.Evaluations = 1;
                result.Trace.Add($"Старт: IAE = {iae0:0.###} при Kp={controller.PidKp:0.####}, Ti={controller.PidTi:0.##}, Td={controller.PidTd:0.###}");

                if (iae0 >= 1e11)
                {
                    result.Message = "Стартовая симуляция не сошлась (IAE = ∞). Проверьте схему.";
                    return result;
                }

                // 4) Симплекс из 4 точек (n=3 → n+1=4)
                int n = 3;
                var simplex = new double[n + 1, n];
                var costs = new double[n + 1];

                double step = 0.5;
                simplex[0, 0] = kp0; simplex[0, 1] = ti0; simplex[0, 2] = td0;
                costs[0] = iae0;
                for (int i = 1; i <= n; i++)
                {
                    simplex[i, 0] = kp0; simplex[i, 1] = ti0; simplex[i, 2] = td0;
                    simplex[i, i - 1] += step;
                    // Ограничиваем
                    if (i == 1) simplex[i, 0] = Math.Min(LogKpMax, simplex[i, 0]);
                    if (i == 2) simplex[i, 1] = Math.Min(LogTiMax, simplex[i, 1]);
                    if (i == 3) simplex[i, 2] = Math.Min(LogTdMax, simplex[i, 2]);

                    controller.PidKp = Math.Pow(10, simplex[i, 0]);
                    controller.PidTi = Math.Pow(10, simplex[i, 1]);
                    controller.PidTd = Math.Pow(10, simplex[i, 2]);
                    costs[i] = EvaluateCost(controller, objects, connections, settings, initialResult, ticks, dt, objSnap, fittingStates);
                    result.Evaluations++;
                }

                // 5) Итерации Nelder-Mead
                double alpha = 1.0, gamma = 2.0, rho = 0.5, sigma = 0.5;
                double fTol = 1e-3;
                double xTol = 1e-3;
                int iter = 0;
                bool convergedByCriterion = false;

                for (iter = 0; iter < maxIterations; iter++)
                {
                    // Сортировка: costs[0] ≤ costs[1] ≤ … ≤ costs[n]
                    SortSimplex(simplex, costs);

                    double fBest = costs[0];
                    double fStd = StdDev(costs);

                    // Стоп-критерий
                    if (fStd < fTol * Math.Max(1.0, Math.Abs(fBest)) && MaxSpread(simplex) < xTol)
                    { convergedByCriterion = true; break; }

                    // Центроид (без худшей точки)
                    var centroid = new double[n];
                    for (int j = 0; j < n; j++)
                    {
                        double s = 0;
                        for (int i = 0; i < n; i++) s += simplex[i, j];
                        centroid[j] = s / n;
                    }

                    // Отражение
                    var xr = Reflect(centroid, simplex[n, 0], simplex[n, 1], simplex[n, 2], alpha);
                    controller.PidKp = Math.Pow(10, Clamp(xr[0], LogKpMin, LogKpMax));
                    controller.PidTi = Math.Pow(10, Clamp(xr[1], LogTiMin, LogTiMax));
                    controller.PidTd = Math.Pow(10, Clamp(xr[2], LogTdMin, LogTdMax));
                    double fr = EvaluateCost(controller, objects, connections, settings, initialResult, ticks, dt, objSnap, fittingStates);
                    result.Evaluations++;

                    if (fr < costs[0])
                    {
                        // Растяжение
                        var xe = Reflect(centroid, simplex[n, 0], simplex[n, 1], simplex[n, 2], alpha * gamma);
                        controller.PidKp = Math.Pow(10, Clamp(xe[0], LogKpMin, LogKpMax));
                        controller.PidTi = Math.Pow(10, Clamp(xe[1], LogTiMin, LogTiMax));
                        controller.PidTd = Math.Pow(10, Clamp(xe[2], LogTdMin, LogTdMax));
                        double fe = EvaluateCost(controller, objects, connections, settings, initialResult, ticks, dt, objSnap, fittingStates);
                        result.Evaluations++;

                        if (fe < fr)
                        {
                            SetSimplexRow(simplex, n, xe); costs[n] = fe;
                        }
                        else
                        {
                            SetSimplexRow(simplex, n, xr); costs[n] = fr;
                        }
                    }
                    else if (fr < costs[n - 1])
                    {
                        // Принять отражение
                        SetSimplexRow(simplex, n, xr); costs[n] = fr;
                    }
                    else
                    {
                        // Сжатие
                        var xc = new double[n];
                        bool outside = fr < costs[n];
                        for (int j = 0; j < n; j++)
                        {
                            if (outside) xc[j] = centroid[j] + rho * (xr[j] - centroid[j]);
                            else xc[j] = centroid[j] + rho * (simplex[n, j] - centroid[j]);
                        }
                        controller.PidKp = Math.Pow(10, Clamp(xc[0], LogKpMin, LogKpMax));
                        controller.PidTi = Math.Pow(10, Clamp(xc[1], LogTiMin, LogTiMax));
                        controller.PidTd = Math.Pow(10, Clamp(xc[2], LogTdMin, LogTdMax));
                        double fc = EvaluateCost(controller, objects, connections, settings, initialResult, ticks, dt, objSnap, fittingStates);
                        result.Evaluations++;

                        double fMin = Math.Min(fr, costs[n]);
                        if (fc < fMin)
                        {
                            SetSimplexRow(simplex, n, xc); costs[n] = fc;
                        }
                        else
                        {
                            // Редукция
                            for (int i = 1; i <= n; i++)
                            {
                                for (int j = 0; j < n; j++)
                                    simplex[i, j] = simplex[0, j] + sigma * (simplex[i, j] - simplex[0, j]);
                                controller.PidKp = Math.Pow(10, Clamp(simplex[i, 0], LogKpMin, LogKpMax));
                                controller.PidTi = Math.Pow(10, Clamp(simplex[i, 1], LogTiMin, LogTiMax));
                                controller.PidTd = Math.Pow(10, Clamp(simplex[i, 2], LogTdMin, LogTdMax));
                                costs[i] = EvaluateCost(controller, objects, connections, settings, initialResult, ticks, dt, objSnap, fittingStates);
                                result.Evaluations++;
                            }
                        }
                    }

                    if ((iter + 1) % 10 == 0)
                        progress?.Report($"Итерация {iter + 1}/{maxIterations}: IAE_best = {costs.Min():0.###}");
                }

                result.Iterations = iter;
                SortSimplex(simplex, costs);

                // 6) Лучшая точка
                result.BestKp = Math.Pow(10, Clamp(simplex[0, 0], LogKpMin, LogKpMax));
                result.BestTi = Math.Pow(10, Clamp(simplex[0, 1], LogTiMin, LogTiMax));
                result.BestTd = Math.Pow(10, Clamp(simplex[0, 2], LogTdMin, LogTdMax));
                result.FinalIae = costs[0];
                // Сходимость — только по критерию остановки; выход по лимиту итераций НЕ считается сходимостью (ревью п.2.13)
                result.Converged = convergedByCriterion;
                result.Message = result.Converged
                    ? $"Автонастройка завершена (критерий сходимости): IAE {result.InitialIae:0.###} → {result.FinalIae:0.###} ({(result.FinalIae - result.InitialIae) / Math.Max(1e-9, result.InitialIae) * 100:+0.0;-0.0;0.0}%)"
                    : $"Достигнут лимит итераций ({maxIterations}) — сходимость НЕ достигнута; IAE = {result.FinalIae:0.###}. Параметры можно применить с осторожностью.";

                result.Trace.Add($"Финал: Kp={result.BestKp:0.####}, Ti={result.BestTi:0.##}, Td={result.BestTd:0.###}, IAE={result.FinalIae:0.###}");

                progress?.Report(result.Message);
                return result;
            }
            finally
            {
                // 7) Восстановить исходное состояние
                controller.PidKp = oldKp;
                controller.PidTi = oldTi;
                controller.PidTd = oldTd;
                controller.PidIntegral = oldIntegral;
                controller.PidPrevError = oldPrevError;
                controller.PidOutput = oldOutput;
                controller.PidIae = oldIae;
                RestoreObjects(objSnap);
                foreach (var (f, o, ao) in fittingStates) { f.Open = o; f.ActualOpen = ao; }
            }
        }

        /// <summary>
        /// Прогон симуляции на ticks шагов с текущими параметрами контроллера.
        /// Возвращает IAE (controller.PidIae после прогона).
        /// Побочный эффект: controller.PidKp/Ti/Td должны быть установлены вызывающим.
        /// </summary>
        private static double EvaluateCost(
            SceneObject controller,
            List<SceneObject> objects,
            List<SceneConnection> connections,
            HydraulicSettings settings,
            HydraulicResult initialResult,
            int ticks, double dt,
            List<ObjSnapshot> objSnap,
            List<(ArmatureFitting fitting, double open, double actual)> fittingSnap)
        {
            // Полный откат состояния сцены и арматуры к исходному (ревью п.2.12)
            RestoreObjects(objSnap);
            foreach (var (f, o, ao) in fittingSnap) { f.Open = o; f.ActualOpen = ao; }

            // Сброс накопленного состояния ПИД
            ControllerEngine.Reset(controller);

            var state = new SimulationState();
            if (initialResult != null) state.LoadFrom(initialResult);

            for (int t = 0; t < ticks; t++)
            {
                var r = HydraulicEngine.SimulateTick(objects, connections, settings, state, dt);
                if (r.Errors.Count > 0) return 1e12;
                ControllerEngine.UpdateControllers(objects, connections, r, dt);
                if (double.IsNaN(controller.PidIae) || double.IsInfinity(controller.PidIae)) return 1e12;
            }
            return controller.PidIae;
        }

        // === Nelder-Mead helpers =============================================================
        private static void SortSimplex(double[,] simplex, double[] costs)
        {
            int n = costs.Length - 1;
            for (int i = 0; i < costs.Length - 1; i++)
            {
                for (int j = i + 1; j < costs.Length; j++)
                {
                    if (costs[j] < costs[i])
                    {
                        double t = costs[i]; costs[i] = costs[j]; costs[j] = t;
                        for (int k = 0; k < n; k++)
                        {
                            double s = simplex[i, k]; simplex[i, k] = simplex[j, k]; simplex[j, k] = s;
                        }
                    }
                }
            }
        }

        private static double[] Reflect(double[] centroid, double wx, double wy, double wz, double factor)
        {
            return new[]
            {
                centroid[0] + factor * (centroid[0] - wx),
                centroid[1] + factor * (centroid[1] - wy),
                centroid[2] + factor * (centroid[2] - wz)
            };
        }

        private static void SetSimplexRow(double[,] simplex, int row, double[] values)
        {
            simplex[row, 0] = values[0];
            simplex[row, 1] = values[1];
            simplex[row, 2] = values[2];
        }

        private static double StdDev(double[] costs)
        {
            double mean = costs.Average();
            double sum = 0;
            foreach (var c in costs) sum += (c - mean) * (c - mean);
            return Math.Sqrt(sum / costs.Length);
        }

        private static double MaxSpread(double[,] simplex)
        {
            int n = simplex.GetLength(0);
            double maxDiff = 0;
            for (int j = 0; j < 3; j++)
            {
                double minV = double.MaxValue, maxV = double.MinValue;
                for (int i = 0; i < n; i++)
                {
                    double v = simplex[i, j];
                    if (v < minV) minV = v;
                    if (v > maxV) maxV = v;
                }
                maxDiff = Math.Max(maxDiff, maxV - minV);
            }
            return maxDiff;
        }

        private static double ClampLog(double v, double minLog, double maxLog)
        {
            if (v <= 0) return minLog;
            double log = Math.Log10(v);
            return Math.Max(minLog, Math.Min(maxLog, log));
        }

        private static double Clamp(double v, double min, double max)
        {
            if (double.IsNaN(v)) return (min + max) * 0.5;
            return Math.Max(min, Math.Min(max, v));
        }
    }
}
// ==============================================================================

// ==============================================================================

// ==============================================================================



