

// ==============================================================================
// SceneCalibrator.cs — TASK_12, ЧЕТВЁРТОЕ НАПРАВЛЕНИЕ (предложено сверх ТЗ):
// КАЛИБРОВКА СЦЕНЫ ПО ДАННЫМ — parameter estimation по логам прогонов.
// НОВЫЙ ФАЙЛ (без правок r49).
//
// ОБОСНОВАНИЕ (см. отчёт §Г): DigitalTwinManager/SessionLog уже пишут фактические
// ряды (P/Q/T по узлам/связям); ζ арматуры, λ трения, UA теплообмена и напор насоса
// у пользователя всегда «из справочника». Замыкание «модель ↔ данные» даёт:
//  1) уточнённые параметры (меньше систематической ошибки против факта);
//  2) ДИАГНОСТИКУ: параметр, ушедший к границе доверенного диапазона = износ/ложь
//     данных (клапан эродирован, «штатный» ζ не тот) — кормит Направление В;
//  3) стоимость — одна песочница (прогон HydraulicEngine на копии сцены), без UI.
// МЕТОД: Левенберг–Марквардт с коробочными ограничениями (проекция), якобиан —
// детерминированные центральные конечные разности; останов по |grad|/относительному
// улучшению/бюджету итераций. Свои методы, без внешних пакетов — правило проекта.
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace TechScheme
{
    /// <summary>Калибруемый параметр сцены (целевое поле + границы).</summary>
    public sealed class CalibParameter
    {
        public string Name = "";
        public double Initial;
        public double Min = double.NegativeInfinity;
        public double Max = double.PositiveInfinity;
        /// <summary>Веса параметра в невязке (0 — нет регуляризации к Initial).</summary>
        public double PriorWeight;
        public CalibParameter(string name, double initial, double min, double max, double priorWeight = 0.0)
        { Name = name; Initial = initial; Min = min; Max = max; PriorWeight = priorWeight; }
    }

    /// <summary>Измерение: одна точка «модель против факта».</summary>
    public sealed class CalibMeasurement
    {
        /// <summary>Идентификатор цели в модели (узел/связь/объект — как решает колбэк симуляции).</summary>
        public string TargetKey = "";
        /// <summary>Тип величины (P/Q/T — конвенция пользователя колбэка).</summary>
        public string Kind = "";
        public double Time;
        public double Measured;
        /// <summary>Вес измерения (шум/доверие).</summary>
        public double Weight = 1.0;
    }

    /// <summary>Настройки калибровки.</summary>
    public sealed class CalibOptions
    {
        public int MaxIterations = 60;
        /// <summary>Начальный коэффициент демпфирования ЛМ.</summary>
        public double Lambda0 = 1e-3;
        public double LambdaGrow = 10.0, LambdaShrink = 0.3;
        /// <summary>Относительное улучшение целевой, ниже которого — стоп.</summary>
        public double TolImprovement = 1e-8;
        /// <summary>Шаг центральной разности (доля от |p|).</summary>
        public double FdStepRel = 1e-4;
        public double FdStepMin = 1e-9;
        /// <summary>Журналировать итерации (детерминированно).</summary>
        public bool LogIterations = true;
    }

    /// <summary>Результат калибровки.</summary>
    public sealed class CalibResult
    {
        public bool Success;
        public double[] Parameters = new double[0];
        /// <summary>Норма взвешенной невязки (sqrt(Σ w·(model−fact)²)).</summary>
        public double CostInitial, CostFinal;
        public int Iterations;
        public List<string> Log = new List<string>();
        /// <summary>Параметры, ушедшие к границам — кандидаты в «находки» линтера (направление В).</summary>
        public List<string> BoundaryHits = new List<string>();
        public double ElapsedMs;
    }

    /// <summary>Калибровщик: Левенберг–Марквардт над колбэком симуляции.
    /// САМА СИМУЛЯЦИЯ — за вызывающим (в production: HydraulicEngine.SimulateTick на
    /// копии сцены с подставленными параметрами; в тестах — синтетическая модель).
    /// Детерминизм: никаких случайностей, порядок фиксирован, InvariantCulture.</summary>
    public static class SceneCalibrator
    {
        /// <summary>Оценить параметры. simulate: вектор параметров → вектор модельных значений
        /// (в порядке measurements).</summary>
        public static CalibResult Estimate(List<CalibParameter> parameters, List<CalibMeasurement> measurements,
            Func<double[], double[]> simulate, CalibOptions opt = null)
        {
            opt = opt ?? new CalibOptions();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var res = new CalibResult();
            if (parameters == null || parameters.Count == 0 || measurements == null || measurements.Count == 0 || simulate == null)
            { res.Log.Add("CALIB: пустые входы."); return res; }
            int nP = parameters.Count, nM = measurements.Count;
            var p = parameters.Select(x => Clamp(x.Initial, x.Min, x.Max)).ToArray();
            double[] weights = measurements.Select(m => Math.Max(1e-12, m.Weight)).ToArray();

            double Cost(double[] pp)
            {
                var model = simulate(pp);
                if (model == null || model.Length < nM) return double.PositiveInfinity;
                double s = 0;
                for (int i = 0; i < nM; i++)
                {
                    double r = (model[i] - measurements[i].Measured) * weights[i];
                    s += r * r;
                }
                // регуляризация к априорному значению
                for (int j = 0; j < nP; j++)
                    if (parameters[j].PriorWeight > 0)
                    {
                        double d = (pp[j] - parameters[j].Initial) * parameters[j].PriorWeight;
                        s += d * d;
                    }
                return s;
            }

            double cost = Cost(p);
            res.CostInitial = Math.Sqrt(cost);
            double lambda = opt.Lambda0;
            int iter;
            for (iter = 0; iter < opt.MaxIterations; iter++)
            {
                if (double.IsInfinity(cost)) { res.Log.Add("CALIB: симуляция вернула нечисловой результат."); break; }
                // якобиан невязок: центральные разности, детерминированные
                var model0 = simulate(p);
                if (model0 == null || model0.Length < nM) { res.Log.Add("CALIB: симуляция сломалась."); break; }
                var J = new double[nM][];
                for (int i = 0; i < nM; i++) J[i] = new double[nP];
                for (int j = 0; j < nP; j++)
                {
                    double h = Math.Max(opt.FdStepMin, opt.FdStepRel * Math.Max(1e-9, Math.Abs(p[j])));
                    var pPlus = (double[])p.Clone(); pPlus[j] = Clamp(p[j] + h, parameters[j].Min, parameters[j].Max);
                    var pMinus = (double[])p.Clone(); pMinus[j] = Clamp(p[j] - h, parameters[j].Min, parameters[j].Max);
                    double hh = pPlus[j] - pMinus[j];
                    if (hh <= 1e-15) continue;
                    var mPlus = simulate(pPlus);
                    var mMinus = simulate(pMinus);
                    if (mPlus == null || mMinus == null || mPlus.Length < nM || mMinus.Length < nM) continue;
                    for (int i = 0; i < nM; i++)
                        J[i][j] = (mPlus[i] - mMinus[i]) / hh;
                }
                // нормальные уравнения (JᵀWJ + λ·diag)·δ = −JᵀW·r
                var r = new double[nM];
                for (int i = 0; i < nM; i++) r[i] = (model0[i] - measurements[i].Measured) * weights[i];
                var A = new double[nP][]; for (int a = 0; a < nP; a++) A[a] = new double[nP];
                var g = new double[nP];
                for (int a = 0; a < nP; a++)
                {
                    for (int b = 0; b < nP; b++)
                    {
                        double s = 0;
                        for (int i = 0; i < nM; i++) s += J[i][a] * J[i][b];
                        A[a][b] = s;
                    }
                    double sg = 0;
                    for (int i = 0; i < nM; i++) sg += J[i][a] * r[i];
                    g[a] = sg;
                }
                bool improved = false;
                for (int inner = 0; inner < 12; inner++)
                {
                    var Al = new double[nP][]; for (int a = 0; a < nP; a++) Al[a] = (double[])A[a].Clone();
                    for (int a = 0; a < nP; a++) Al[a][a] += lambda * Math.Max(1e-12, A[a][a]);
                    var rhs = new double[nP]; for (int a = 0; a < nP; a++) rhs[a] = -g[a];
                    var delta = SolveLinear(Al, rhs, nP);
                    if (delta == null) { lambda *= opt.LambdaGrow; continue; }
                    var pTry = new double[nP];
                    for (int a = 0; a < nP; a++) pTry[a] = Clamp(p[a] + delta[a], parameters[a].Min, parameters[a].Max);
                    double costTry = Cost(pTry);
                    if (costTry < cost)
                    {
                        double rel = (cost - costTry) / Math.Max(1e-300, cost);
                        p = pTry; cost = costTry;
                        lambda = Math.Max(1e-12, lambda * opt.LambdaShrink);
                        improved = true;
                        if (opt.LogIterations)
                            res.Log.Add(string.Format(CultureInfo.InvariantCulture,
                                "CALIB итер {0}: cost={1:0.######e0}, λ={2:0.0e0}, p=[{3}]",
                                iter + 1, Math.Sqrt(cost), lambda, string.Join("; ", p.Select((v, a) => v.ToString("0.######", CultureInfo.InvariantCulture)))));
                        if (rel < opt.TolImprovement) iter = opt.MaxIterations; // сходимость
                        break;
                    }
                    lambda *= opt.LambdaGrow;
                }
                if (!improved) { res.Log.Add("CALIB: локальный минимум (шаг не улучшает) — стоп."); break; }
            }
            res.Parameters = p;
            res.CostFinal = Math.Sqrt(cost);
            res.Iterations = iter;
            res.Success = res.CostFinal < res.CostInitial * (1 - 1e-9) || res.CostFinal < 1e-12;
            // параметры у границ — диагностика (корм для линтера, направление В)
            for (int j = 0; j < nP; j++)
            {
                double lo = parameters[j].Min, hi = parameters[j].Max;
                bool nearLo = double.IsFinite(lo) && p[j] <= lo + 1e-9 * (1 + Math.Abs(lo));
                bool nearHi = double.IsFinite(hi) && p[j] >= hi - 1e-9 * (1 + Math.Abs(hi));
                if (nearLo || nearHi)
                    res.BoundaryHits.Add(string.Format(CultureInfo.InvariantCulture,
                        "Параметр «{0}» ушёл к границе [{1:0.###}…{2:0.###}] = {3:0.###} — проверьте физику/данные (износ, ложь датчика, не та модель).",
                        parameters[j].Name, lo, hi, p[j]));
            }
            sw.Stop();
            res.ElapsedMs = sw.Elapsed.TotalMilliseconds;
            return res;
        }

        private static double Clamp(double v, double lo, double hi)
        {
            if (double.IsFinite(lo) && v < lo) return lo;
            if (double.IsFinite(hi) && v > hi) return hi;
            return v;
        }

        private static double[] SolveLinear(double[][] A, double[] b, int n)
        {
            var lu = new double[n][];
            for (int i = 0; i < n; i++) { lu[i] = new double[n]; Array.Copy(A[i], lu[i], n); }
            var x = (double[])b.Clone();
            for (int k = 0; k < n; k++)
            {
                int piv = k; double amax = Math.Abs(lu[k][k]);
                for (int i = k + 1; i < n; i++) { double v = Math.Abs(lu[i][k]); if (v > amax) { amax = v; piv = i; } }
                if (amax <= 1e-300) return null;
                if (piv != k)
                {
                    var tr = lu[piv]; lu[piv] = lu[k]; lu[k] = tr;
                    double tx = x[piv]; x[piv] = x[k]; x[k] = tx;
                }
                for (int i = k + 1; i < n; i++)
                {
                    double m = lu[i][k] / lu[k][k];
                    if (m == 0) continue;
                    for (int j = k; j < n; j++) lu[i][j] -= m * lu[k][j];
                    x[i] -= m * x[k];
                }
            }
            for (int i = n - 1; i >= 0; i--)
            {
                double s = x[i];
                for (int j = i + 1; j < n; j++) s -= lu[i][j] * x[j];
                x[i] = s / lu[i][i];
            }
            return x;
        }
    }
}


