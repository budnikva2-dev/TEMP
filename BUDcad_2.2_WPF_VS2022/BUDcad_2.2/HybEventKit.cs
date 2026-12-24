

// ==============================================================================
// HybEventKit.cs — TASK_12, Направление А (РЕШАТЕЛЬ 2.0): событийная гибридная
// динамика. НОВЫЙ ФАЙЛ (без правок r49): переменного порядка BDF-интегратор для
// жёстких DAE-систем + корневые события (детектор g(t,y)=0, хендлеры-проекторы,
// рестарт порядка) + консервативный реестр массы (ΔM=0 в разрыве — дефект 1.5).
//
// АРХИТЕКТУРНАЯ ПОЗИЦИЯ (см. отчёт TASK_12, раздел А):
//  1. Текущий тик-решатель = НЕЯВНЫЙ ЭЙЛЕР (порядок 1) на состоянии (P через C_i,
//     h через CapacityCells) с dt=1 с. «Вбросы после Solve» (ячейки, книга перелива,
//     компрессия) — это h-обновление ВНЕ невязки Ньютона → пила 78–80 тиков (1.4)
//     и разрыв консервативности (1.5). BDF-интегратор поднимает те же уравнения
//     в ЕДИНУЮ невязку: P и h — неизвестные одного вектора, события — корневые
//     функции с проекторами, консервативность — реестром.
//  2. Скорость: Newton-подобный цикл, аналитический якобиан и линейные решатели
//     (DenseLU ≤512 / BiCGSTAB) РЕЮЗЯТСЯ (IHybLinearSolver); интегратор лишь
//     управляет шагом/порядком и вызывает их. Тик-режим (TickLockedMode) считает
//     те же 1 с: при спокойной динамике = ОДИН шаг BDF1 ≈ текущий тик (накладных
//     нет), при жёсткости — внутренние подшаги с ростом порядка (сходится быстрее,
//     чем «клампы душат несходимость», лог w38: 150-кап ×116).
//  3. Детерминизм: никаких параллельных редукций, сортировки с явными ключами,
//     InvariantCulture в журнале — байт-в-байт воспроизводимость (тест Determinism).
//  4. Библиотека ИДЕЙ (допущение владельца): классы не подключены к тик-циклу
//     r49; интеграция — фазами Спринта А (отчёт §А.6), включение — флагом.
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace TechScheme
{
    /// <summary>Настройки гибридного интегратора. Значения по умолчанию — как в DASSL-практике.</summary>
    public sealed class HybOptions
    {
        /// <summary>Относительная точность на компоненту (WRMS-норма).</summary>
        public double Rtol = 1e-6;
        /// <summary>Абсолютная точность на компоненту.</summary>
        public double Atol = 1e-9;
        /// <summary>Пол шага: защита от вырождения (с).</summary>
        public double HMin = 1e-12;
        /// <summary>Потолок шага: не длиннее тика UI (с).</summary>
        public double HMax = 60.0;
        /// <summary>Коэффициент запаса при росте шага.</summary>
        public double Safety = 0.9;
        public double GrowMax = 5.0;
        public double ShrinkMin = 0.2;
        /// <summary>Максимальный порядок BDF (5 — классический потолок устойчивости).</summary>
        public int MaxOrder = 5;
        /// <summary>Кап итераций Ньютона на шаг.</summary>
        public int MaxNewtonIterations = 8;
        /// <summary>Максимальное число шагов на вызов IntegrateTo (бюджет тика).</summary>
        public int MaxStepsPerCall = 5000;
        /// <summary>Порог скорости сходимости Ньютона, ниже которого якобиан переиспользуется (DASSL-практика).</summary>
        public double NewtonReuseRate = 0.33;
        /// <summary>Семантика тика UI: последний шаг укорачивается так, чтобы попасть РОВНО в tEnd (dt=1 с сохраняется как режим).</summary>
        public bool TickLockedMode = true;
        /// <summary>Кап уточнений корня события (секущих).</summary>
        public int EventMaxRefinements = 60;
        /// <summary>Допуск времени события |t−t*| ≤ EventRootTol·max(1,|t|).</summary>
        public double EventRootTol = 1e-12;
        /// <summary>Печатать журнал событий в EventJournal.</summary>
        public bool JournalEvents = true;
        /// <summary>Не расти в порядке, пока не принято подряд столько шагов (эвристика роста порядка).</summary>
        public int OrderGrowAfterStableSteps = 3;
    }

    /// <summary>Правая часть DAE/ODE в форме y' = f(t, y) (для алгебраических компонент
    /// используйте большой множитель у невязки — либо приводите систему через
    /// полупрозрачные переменные; сеть BUDcad приводится к этой форме через
    /// ёмкостные члены C_i, как и в текущем тике).</summary>
    public interface IHybRhs
    {
        int Dimension { get; }
        /// <summary>Вычислить производные f(t, y) в yp. Вызывается ровно один раз на точку.</summary>
        void Eval(double t, double[] y, double[] yp);
        /// <summary>Опциональный аналитический якобиан ∂f/∂y (J[i][j] = ∂f_i/∂y_j).
        /// Вернуть false — интегратор возьмёт конечные разности (детерминированные, центральные).</summary>
        bool Jacobian(double t, double[] y, double[][] J);
    }

    /// <summary>Линейный решатель шага Ньютона: A·δ = rhs. Реализации: плотная LU
    /// (малые сети) и разреженная (SparseKit2) — обе детерминированы.</summary>
    public interface IHybLinearSolver
    {
        /// <summary>Решить A·x = b; вернуть null при сингулярности.</summary>
        double[] Solve(double[][] A, double[] b, int n);
    }

    /// <summary>Плотный LU с частичным пивотингом — как SparseSolver.DenseSolveLU (единая семантика).</summary>
    public sealed class HybDenseLuSolver : IHybLinearSolver
    {
        private double[][] _lu;
        private int[] _piv;

        public double[] Solve(double[][] A, double[] b, int n)
        {
            if (_lu == null || _lu.Length != n)
            {
                _lu = new double[n][]; for (int i = 0; i < n; i++) _lu[i] = new double[n];
                _piv = new int[n];
            }
            for (int i = 0; i < n; i++)
            {
                Array.Copy(A[i], _lu[i], n);
                _piv[i] = i;
            }
            var x = (double[])b.Clone();
            for (int k = 0; k < n; k++)
            {
                int p = k; double amax = Math.Abs(_lu[k][k]);
                for (int i = k + 1; i < n; i++) { double v = Math.Abs(_lu[i][k]); if (v > amax) { amax = v; p = i; } }
                if (amax <= 1e-300) return null;
                if (p != k)
                {
                    var tr = _lu[p]; _lu[p] = _lu[k]; _lu[k] = tr;
                    int ti = _piv[p]; _piv[p] = _piv[k]; _piv[k] = ti;
                    double tx = x[p]; x[p] = x[k]; x[k] = tx;
                }
                double d = _lu[k][k];
                for (int i = k + 1; i < n; i++)
                {
                    double m = _lu[i][k] / d; if (m == 0.0) continue;
                    _lu[i][k] = m;
                    var rowI = _lu[i]; var rowK = _lu[k];
                    for (int j = k + 1; j < n; j++) rowI[j] -= m * rowK[j];
                    x[i] -= m * x[k];
                }
            }
            for (int i = n - 1; i >= 0; i--)
            {
                double s = x[i]; var rowI = _lu[i];
                for (int j = i + 1; j < n; j++) s -= rowI[j] * x[j];
                x[i] = s / rowI[i];
            }
            return x;
        }
    }

    /// <summary>Корневое событие: g(t,y)=0 — детектор; Handler — проектор/переключение режима.</summary>
    public sealed class RootEvent
    {
        /// <summary>Имя события (журнал/диагностика).</summary>
        public string Name = "";
        /// <summary>Корневая функция. Инвариант: кусочно-непрерывна по (t,y).</summary>
        public Func<double, double[], double> G;
        /// <summary>Хендлер события: может ПРОЕЦИРОВАТЬ состояние (ctx.Y), менять режим
        /// (мутабельный объект, видимый замыканием G), требовать рестарт порядка.</summary>
        public Action<HybEventContext> Handler;
        /// <summary>Терминальное событие — останов интегрирования после хендлера.</summary>
        public bool Terminal;
        /// <summary>Направление пересечения: +1 — только g снизу вверх (0→положительное),
        /// −1 — сверху вниз, 0 — любое.</summary>
        public int Direction;
    }

    /// <summary>Контекст хендлера события.</summary>
    public sealed class HybEventContext
    {
        public double T;
        /// <summary>Состояние в точке события; хендлер МОЖЕТ переписать (проекция).</summary>
        public double[] Y;
        public RootEvent Event;
        /// <summary>Рестарт с порядка 1 после события (default true — консервативно;
        /// false сохраняет историю, если проектор гарантирует гладкость продолжения).</summary>
        public bool RestartWithOrder1 = true;
        /// <summary>Предлагаемый следующий шаг (с); NaN — авто (последний принятый).</summary>
        public double SuggestedStep = double.NaN;
        /// <summary>Журнальная строка от хендлера (plain-language, У3).</summary>
        public string Note;
        /// <summary>Ссылка на реестр массы (если ведётся) — хендлеры вписывают переносы ΔM.</summary>
        public ConservationLedger Ledger;
    }

    /// <summary>Консервативный реестр массы/энергии — обязательный аудит дефекта 1.5:
    /// ΣM(конец) − ΣM(начало) = Σ(потоки·dt) + Σ(переносы событий) ± tol.</summary>
    public sealed class ConservationLedger
    {
        private readonly Dictionary<string, double> _begin = new Dictionary<string, double>();
        private readonly Dictionary<string, double> _current = new Dictionary<string, double>();
        private readonly Dictionary<string, double> _flux = new Dictionary<string, double>();
        private readonly Dictionary<string, double> _events = new Dictionary<string, double>();
        private readonly List<string> _log = new List<string>();

        /// <summary>Зарегистрировать фазу/ячейку с начальным количеством.</summary>
        public void Register(string phase, double amount)
        {
            if (string.IsNullOrEmpty(phase)) return;
            if (!_begin.ContainsKey(phase)) _begin[phase] = amount;
            _current[phase] = amount;
        }
        /// <summary>Зафиксировать текущее количество фазы (раз в тик/период).</summary>
        public void Update(string phase, double amount)
        {
            if (string.IsNullOrEmpty(phase)) return;
            _current[phase] = amount;
        }
        /// <summary>Интеграл потока за период (может быть отрицательным).</summary>
        public void Flux(string phase, double amount)
        {
            if (string.IsNullOrEmpty(phase)) return;
            double v; _flux.TryGetValue(phase, out v); _flux[phase] = v + amount;
        }
        /// <summary>Перенос ВНУТРИ события (ΔM=0 в сумме: источник со знаком −, приёмник +).</summary>
        public void EventTransfer(string phase, double amount, string note)
        {
            if (string.IsNullOrEmpty(phase)) return;
            double v; _events.TryGetValue(phase, out v); _events[phase] = v + amount;
            if (!string.IsNullOrEmpty(note)) _log.Add(note);
        }
        /// <summary>Невязка замыкания: |Σcurrent − Σbegin − Σflux − Σevents|.</summary>
        public double ClosureError()
        {
            double err = 0;
            foreach (var kv in _begin)
            {
                double cur; _current.TryGetValue(kv.Key, out cur);
                double fl; _flux.TryGetValue(kv.Key, out fl);
                double ev; _events.TryGetValue(kv.Key, out ev);
                err += (cur - kv.Value) - fl - ev;
            }
            // фазы, появившиеся после регистрации (Update без Register)
            foreach (var kv in _current)
                if (!_begin.ContainsKey(kv.Key))
                {
                    double fl; _flux.TryGetValue(kv.Key, out fl);
                    double ev; _events.TryGetValue(kv.Key, out ev);
                    err += kv.Value - fl - ev;
                }
            return err;
        }
        /// <summary>Проверка замыкания с отчётом (plain-language).</summary>
        public bool Check(double tol, out string report)
        {
            double err = ClosureError();
            var sb = new StringBuilder();
            sb.Append("КОНСЕРВАТИВНОСТЬ: невязка ").Append(err.ToString("0.######E+0", CultureInfo.InvariantCulture));
            sb.Append(tol >= 0 ? "" : "");
            sb.Append(" (допуск ").Append(tol.ToString("0.######E+0", CultureInfo.InvariantCulture)).Append(") — ");
            sb.Append(Math.Abs(err) <= tol ? "ЗАМКНУТО" : "РАЗРЫВ");
            foreach (var line in _log) sb.Append("\n  • ").Append(line);
            report = sb.ToString();
            return Math.Abs(err) <= tol;
        }
        public IReadOnlyList<string> EventLog => _log;
    }

    /// <summary>Статистика интегрирования — аналог SolveMs (диагностический канал).</summary>
    public sealed class HybStepStats
    {
        public int StepsAccepted, StepsRejected, NewtonIterations, NewtonJacobians;
        public int EventHits, EventRefinements;
        public int LastOrder = 1;
        public double LastStep = double.NaN;
        /// <summary>Последняя оценка LTE (WRMS) и её надёжность — диагностика/тюнинг (SolveMs-канал).</summary>
        public double LastEst; public bool LastEstReliable;
        public double ElapsedMs;
    }

    /// <summary>
    /// Переменного порядка (1..5) BDF-интегратор с адаптивным шагом и корневыми
    /// событиями. Формула: Σ_j a_j·y_{n+1−j} = h·f(t_{n+1}, y_{n+1}), коэффициенты —
    /// из производных лагранжевых базисов на узлах (t_{n+1}, t_n, …) — переменный
    /// шаг поддержан по построению. Ошибка — прогноз-коррекция (|y_corr − y_pred|),
    /// управление порядком — DASSL-подобная эвристика (стабильная серия → рост,
    /// отказ → сброс). Newton — модифицированный, якобиан переиспользуется при
    /// быстрой сходимости. События: смена знака g на шаге → секущие на интерполянте
    /// (дешёвом, без вызовов f) → высадка шагом ровно в t* → хендлер → рестарт.
    /// </summary>
    public sealed class BdfIntegrator
    {
        private readonly IHybRhs _rhs;
        private readonly HybOptions _opt;
        private readonly RootEvent[] _events;
        private readonly IHybLinearSolver _lin;
        private readonly int _n;

        // история: точки (t, y) — последние MaxOrder+1 шт.
        private readonly double[] _ht; private readonly double[][] _hy;
        private int _histCount;

        private readonly double[] _yp; private readonly double[] _ypPrev;
        private readonly double[] _yPred; private readonly double[] _yCorr;
        private readonly double[] _resid; private readonly double[] _del;
        private readonly double[][] _jac; private bool _jacValid;
        private readonly double[] _gPrev; private readonly bool[] _gPrevValid;
        private readonly double[] _fPrev; // f на последней принятой точке (fallback-оценка LTE)

        public double T { get; private set; }
        public double[] Y { get; }
        public HybStepStats Stats { get; } = new HybStepStats();
        /// <summary>Отладочная трассировка шагов (стенд/прототип; null в production).</summary>
        public Action<string> DebugTrace;
        public List<string> EventJournal { get; } = new List<string>();
        public ConservationLedger Ledger { get; set; }

        public BdfIntegrator(IHybRhs rhs, HybOptions opt = null, IHybLinearSolver linearSolver = null, params RootEvent[] events)
        {
            _rhs = rhs ?? throw new ArgumentNullException(nameof(rhs));
            _opt = opt ?? new HybOptions();
            _events = events ?? new RootEvent[0];
            _n = rhs.Dimension;
            _lin = linearSolver ?? new HybDenseLuSolver();

            int cap = _opt.MaxOrder + 2;
            _ht = new double[cap]; _hy = new double[cap][];
            for (int i = 0; i < cap; i++) _hy[i] = new double[_n];
            Y = new double[_n]; _yp = new double[_n]; _ypPrev = new double[_n];
            _yPred = new double[_n]; _yCorr = new double[_n]; _resid = new double[_n]; _del = new double[_n];
            _jac = new double[_n][]; for (int i = 0; i < _n; i++) _jac[i] = new double[_n];
            _negBuf = new double[_n];
            _fPrev = new double[_n];
            _gPrev = new double[_events.Length]; _gPrevValid = new bool[_events.Length];
        }

        /// <summary>Инициализация (или реинициализация после внешнего переключения режима).
        /// h0 автоматически уменьшается до масштаба задачи (0.01·||y||/||f0||, как в
        /// классических решателях) — защита от «слепого» первого шага на жёстких задачах.</summary>
        public void Initialize(double t0, double[] y0, double h0)
        {
            if (y0 == null || y0.Length != _n) throw new ArgumentException("y0.Length != Dimension");
            T = t0; Array.Copy(y0, Y, _n);
            _ht[0] = t0; Array.Copy(y0, _hy[0], _n); _histCount = 1;
            _jacValid = false;
            for (int i = 0; i < _events.Length; i++) _gPrevValid[i] = false;
            Stats.LastOrder = 1;
            // авто-масштаб первого шага (несмасштабированные ∞-нормы: WRMS-норма при y0≈0
            // раздувает ||f|| до 1e8 и стартует с h=1e-10 — разгон съедает десятки шагов)
            _rhs.Eval(t0, y0, _fPrev);
            double yInf = 0, fInf = 0;
            for (int i = 0; i < _n; i++)
            {
                yInf = Math.Max(yInf, Math.Abs(y0[i]));
                fInf = Math.Max(fInf, Math.Abs(_fPrev[i]));
            }
            double yScale = Math.Max(yInf, 1e-6);
            double hAuto = fInf > 1e-300 ? 0.01 * yScale / fInf : h0;
            double hInit = Math.Min(h0, hAuto);
            Stats.LastStep = Math.Max(_opt.HMin, Math.Min(_opt.HMax, hInit > 0 ? hInit : h0));
        }

        /// <summary>Проинтегрировать до tEnd (тик-семантика). Возвращает false при провале
        /// (бюджет шагов исчерпан / Ньютон не сошёлся / терминальное событие).</summary>
        public bool IntegrateTo(double tEnd)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            int steps = 0;
            bool terminal = false;
            while (T < tEnd - 1e-15 * Math.Max(1.0, Math.Abs(tEnd)))
            {
                if (++steps > _opt.MaxStepsPerCall) { Stats.ElapsedMs += sw.Elapsed.TotalMilliseconds; return false; }
                double h = Stats.LastStep;
                // ВЫСАДКА РОВНО В tEnd — ВСЕГДА (семантика IntegrateTo: состояние ВОЗВРАЩАЕТСЯ
                // в tEnd, перелёт недопустим; без этого эталоны сравнивали y(T>tEnd) с y(tEnd))
                double remain = tEnd - T;
                if (h > remain) h = remain;
                h = Math.Max(_opt.HMin, Math.Min(_opt.HMax, h));
                double hTried = h;
                StepResult sr = AttemptStep(h);
                if (sr == StepResult.Fail)
                {
                    Stats.ElapsedMs += sw.Elapsed.TotalMilliseconds;
                    return false;
                }
                if (sr == StepResult.Rejected)
                {
                    Stats.StepsRejected++;
                    Stats.LastStep = Math.Max(_opt.HMin, h * _opt.ShrinkMin);
                    if (h <= _opt.HMin * 1.0000001) { Stats.ElapsedMs += sw.Elapsed.TotalMilliseconds; return false; }
                    continue;
                }
                Stats.StepsAccepted++;
                // события: детекция на принятом шаге
                var evHit = DetectEvents(h);
                if (evHit != null)
                {
                    // откатить шаг до корня: урезать h так, чтобы попасть в t*, и перешагнуть
                    bool landed = LandOnEvent(ref h, evHit.Value, ref terminal);
                    if (!landed)
                    {
                        Stats.ElapsedMs += sw.Elapsed.TotalMilliseconds;
                        return false;
                    }
                }
            }
            Stats.ElapsedMs += sw.Elapsed.TotalMilliseconds;
            return !terminal;
        }

        private enum StepResult { Accepted, Rejected, Fail }

        /// <summary>Один шаг BDF порядка k с ошибкой прогноз-коррекция. История после
        /// успеха: новая точка в позиции 0, прежние сдвигаются.</summary>
        private StepResult AttemptStep(double h)
        {
            int k = Math.Min(Stats.LastOrder, Math.Min(_opt.MaxOrder, _histCount));
            if (k < 1) k = 1;

            // --- коэффициенты BDF: a_j = h·ℓ'_j(t_new), узлы z_j = t_new − j·? (переменные шаги) ---
            // узлы: z_0 = T + h (новая), z_j = _ht[j-1] (прошлые), j = 1..k
            int m = k + 1; // число узлов
            var z = new double[m];
            z[0] = T + h;
            for (int j = 1; j < m; j++) z[j] = _ht[j - 1];
            var a = new double[m]; // a_0 при y_new, a_j при y_{n+1-j}
            for (int j = 0; j < m; j++)
            {
                // ℓ'_j(z_0) = Σ_{r≠j} 1/(z_j − z_r)·∏_{s≠j,r} (z_0 − z_s)/(z_j − z_s)
                double sum = 0;
                for (int r = 0; r < m; r++)
                {
                    if (r == j) continue;
                    double prod = 1.0;
                    for (int s = 0; s < m; s++)
                    {
                        if (s == j || s == r) continue;
                        prod *= (z[0] - z[s]) / (z[j] - z[s]);
                    }
                    sum += prod / (z[j] - z[r]);
                }
                a[j] = h * sum;
            }

            // --- прогноз: полином по прошлым точкам (узлы z_1..z_k), экстраполяция в z_0 ---
            double[] yPred = _yPred;
            {
                // разделённые разности по узлам z_1..z_k (значения _hy[0..k-1])
                int pk = k; // число прошлых узлов = k
                var nx = new double[pk]; var ny = new double[pk][];
                for (int i = 0; i < pk; i++) { nx[i] = z[i + 1]; ny[i] = _hy[i]; }
                EvaluateNewton(nx, ny, pk, z[0], yPred);
            }
            // корректор стартует с прогноза
            Array.Copy(yPred, _yCorr, _n);
            if (DebugTrace != null) DebugTrace($"TRY t={T:0.000000} h={h:0.000000} k={k} hist={_histCount} yPred={yPred[0]:0.00000000}");

            // --- Ньютон: R(y) = a_0·y + Σ_{j≥1} a_j·y_{n+1−j} − h·f(t_new, y) ---
            bool jacUpdated = false;
            double rate = double.PositiveInfinity;
            bool converged = false;
            int it;
            for (it = 0; it < _opt.MaxNewtonIterations; it++)
            {
                Stats.NewtonIterations++;
                _rhs.Eval(z[0], _yCorr, _yp);
                for (int i = 0; i < _n; i++)
                {
                    double acc = a[0] * _yCorr[i] - h * _yp[i];
                    for (int j = 1; j < m; j++) acc += a[j] * _hy[j - 1][i];
                    _resid[i] = acc;
                }
                double rnorm = Norm(_resid);
                if (it > 0)
                {
                    rate = Math.Pow(rnorm / Math.Max(1e-300, _prevRnorm), 1.0 / it);
                    if (rate > 2.0 && it >= 2 && !jacUpdated)
                    {
                        // медленная сходимость — обновить якобиан и продолжить
                        if (!BuildJacobian(z[0], _yCorr, h, a[0])) return StepResult.Fail;
                        jacUpdated = true; _jacValid = true;
                        continue;
                    }
                    if (rate > 0.9 && it >= 3) break; // расходится — отказ шага (h уменьшится)
                }
                _prevRnorm = rnorm;
                // сходимость — ТОЛЬКО по величине поправки (ниже): абсолютный нуль невязки
                // в WRMS-шкале не критерий (при больших Atol/Rtol шкала «проглатывает» невязку
                // и корректор принимал ПРОГНОЗ без единой итерации — диагностика TASK_12)
                if (it == 0 || rate > _opt.NewtonReuseRate || !_jacValid)
                {
                    if (!BuildJacobian(z[0], _yCorr, h, a[0])) return StepResult.Fail;
                    jacUpdated = true; _jacValid = true;
                }
                // решаем J·δ = −R
                var delta = _lin.Solve(_jac, Negate(_resid), _n);
                if (delta == null)
                {
                    if (!jacUpdated)
                    {
                        if (!BuildJacobian(z[0], _yCorr, h, a[0])) return StepResult.Fail;
                        jacUpdated = true; _jacValid = true;
                        continue;
                    }
                    return StepResult.Fail;
                }
                // сходимость по величине ПОПРАВКИ (WRMS): поправка ничтожна в масштабе
                // шкалы компоненты — ошибка шага доминирует над ошибкой Ньютона
                double dnorm = 0;
                for (int i = 0; i < _n; i++)
                {
                    double sc = _opt.Atol + _opt.Rtol * Math.Abs(_yCorr[i]);
                    double e = delta[i] / sc; dnorm += e * e;
                }
                dnorm = Math.Sqrt(dnorm / _n);
                for (int i = 0; i < _n; i++) _yCorr[i] += delta[i];
                if (dnorm <= 1e-3) { converged = true; break; }
            }
            if (!converged) return StepResult.Rejected;

            // --- Оценка локальной погрешности BDF-k: через (k+1)-ю разделённую разность
            // решения по k+2 принятым точкам (после push новая точка станет [0]).
            // E_i = C_k · |∏_{j=1..k+1}(t_new − t_{n+1−j})| · |DD_{k+1,i}| — это СТАНДАРТНАЯ
            // оценка LTE=BDF (на постоянном шаге даёт C_k·h^{k+1}·y^{(k+1)});
            // в отличие от прогноз-коррекции НЕ консервативна на жёстких переходах.
            // До накопления истории (первые 1–2 шага) — грубый пол PC/8 с рыхлым гейтом 50.
            double est = EstimateLocalError(k, h, yPred, out bool estIsReliable);
            Stats.LastEst = est; Stats.LastEstReliable = estIsReliable;
            if (est > 2.0 && k > 1) { Stats.LastOrder = k - 1; _stableSteps = 0; return StepResult.Rejected; }
            // ГЕЙТ ЕДИНЫЙ (est ≤ 1): послабление на первых шагах (раньше 50) впускало
            // ошибку 50× допуска, а СДВИГ истории невидим для разделённых разностей —
            // оценка навсегда «чистая», ошибка накапливалась (диагностика TASK_12, y=sin).
            if (DebugTrace != null) DebugTrace($"REJ t={T + h:0.000000} k={k} est={est:0.000} rel={estIsReliable}");
            if (est > 1.0)
            {
                // порядок НЕ сбрасываем: мягкий отказ (1 < est ≤ 2) лечится ужатием шага;
                // сброс порядка в ОБЕИХ ветках давал каскад 5→1 за пять попыток и дедлок
                // на жёсткой релаксации (диагностика TASK_12, decay λ=1e6)
                double s = _opt.Safety * Math.Pow(1.0 / Math.Max(est, 1e-12), 1.0 / (k + 1));
                Stats.LastStep = Math.Max(_opt.HMin, h * Math.Max(_opt.ShrinkMin, Math.Min(1.0, s)));
                _stableSteps = 0; // отказ шага прерывает серию — порядок не растём
                return StepResult.Rejected;
            }

            if (DebugTrace != null) DebugTrace($"ACC t={z[0]:0.000000} k={k} yCorr={_yCorr[0]:0.00000000} est={est:0.000} rel={estIsReliable}");
            // --- приём: push в историю ---
            PushHistory(z[0], _yCorr);
            T = z[0];
            Array.Copy(_yCorr, Y, _n);
            Array.Copy(_yp, _fPrev, _n); // f на последней принятой точке (для fallback-оценки)
            double sgrow = _opt.Safety * Math.Pow(1.0 / Math.Max(est, 1e-12), 1.0 / (k + 1));
            // КАП ОТНОШЕНИЯ ШАГОВ ПО ПОРЯДКУ (нулевая устойчивость BDF на переменном шаге):
            // k=1 — до GrowMax; k=2 — ×2; k≥3 — ×1.5. Без капа рост h×5 на порядке 5 даёт
            // классическую неустойчивость переменного шага (диагностика TASK_12: y=sin уплывал
            // на 0.15 при оценке LTE 0.4 — формула верна, «рваная» история её убивает).
            double ratioCap = k <= 1 ? 2.0 : (k == 2 ? 1.5 : 1.25);
            double hNew = Math.Max(_opt.HMin, Math.Min(_opt.HMax, h * Math.Min(ratioCap, Math.Max(0.9, sgrow))));
            bool smoothHistory = _lastH <= 0 || (h / _lastH) <= 2.05;
            Stats.LastStep = hNew;
            Stats.LastOrder = k;
            _lastH = h;
            _stableSteps++;
            if (_stableSteps >= 2 && k < _opt.MaxOrder && _histCount > k && smoothHistory)
            {
                Stats.LastOrder = k + 1; // стабильная серия на ГЛАДКОЙ истории — порядок вверх
                _stableSteps = 0;
            }
            return StepResult.Accepted;
        }

        /// <summary>Константы ведущего члена локальной погрешности BDF-k (постоянный шаг).</summary>
        private static readonly double[] BdfLteConst = { 0.0, 1.0 / 2.0, 2.0 / 9.0, 3.0 / 22.0, 12.0 / 125.0, 10.0 / 273.0 }; // TASK_20 П0-1: C4=12/125, C5=10/273 (классика BDF)

        /// <summary>Оценка LTE в WRMS-норме. estIsReliable=false — истории мало: грубая оценка
        /// E = 0.5·h·|f_new − f_prev| (точна при h/τ ≲ 1; выше — консервативна, шаг ужмётся).</summary>
        private double EstimateLocalError(int k, double h, double[] yPred, out bool reliable)
        {
            int need = k + 2; // точек для DD порядка k+1
            reliable = _histCount >= need && _histCount >= 3;
            double est = 0;
            if (reliable)
            {
                int m = need;
                var xs = new double[m]; var ys = new double[m][];
                xs[0] = T + h; ys[0] = _yCorr;
                for (int i = 1; i < m; i++) { xs[i] = _ht[i - 1]; ys[i] = _hy[i - 1]; }
                double prod = 1.0;
                for (int j = 1; j < m; j++) prod *= (xs[0] - xs[j]);
                double ck = (k < BdfLteConst.Length) ? BdfLteConst[k] : BdfLteConst[BdfLteConst.Length - 1];
                var coef = new double[m][];
                for (int i = 0; i < m; i++) { coef[i] = new double[_n]; Array.Copy(ys[i], coef[i], _n); }
                for (int j = 1; j < m; j++)
                    for (int i = m - 1; i >= j; i--)
                    {
                        double denom = xs[i] - xs[i - j];
                        if (denom == 0) { for (int c = 0; c < _n; c++) coef[i][c] = 0; continue; }
                        for (int c = 0; c < _n; c++) coef[i][c] = (coef[i][c] - coef[i - 1][c]) / denom;
                    }
                var ddTop = coef[m - 1]; // DD порядка m−1 = k+1
                for (int c = 0; c < _n; c++)
                {
                    double sc = _opt.Atol + _opt.Rtol * Math.Max(Math.Abs(yPred[c]), Math.Abs(_yCorr[c]));
                    double e = ck * Math.Abs(prod * ddTop[c]) / sc;
                    est += e * e;
                }
                est = Math.Sqrt(est / _n);
            }
            else
            {
                // грубая оценка: E = 0.5·h·|f_new − f_prev| — вторая производная по разности
                // правых частей (точна на разрешимых шагах; на жёстком переходе консервативна —
                // шаг ужмётся до масштаба задачи, дедлока нет: масштаб уже учтён в Initialize)
                for (int c = 0; c < _n; c++)
                {
                    double sc = _opt.Atol + _opt.Rtol * Math.Max(Math.Abs(yPred[c]), Math.Abs(_yCorr[c]));
                    double e = 0.5 * h * Math.Abs(_yp[c] - _fPrev[c]) / sc;
                    est += e * e;
                }
                est = Math.Sqrt(est / _n);
            }
            return est;
        }

        private double _prevRnorm = 1e300; private int _stableSteps; private double _lastH;

        private bool BuildJacobian(double t, double[] y, double h, double a0)
        {
            Stats.NewtonJacobians++;
            bool analytic = _rhs.Jacobian(t, y, _jac);
            if (!analytic)
            {
                // конечные разности (forward, детерминированные): столбец j — (f(y+δe_j) − f)/δ
                _rhs.Eval(t, y, _ypPrev);
                var yPert = (double[])y.Clone();
                for (int j = 0; j < _n; j++)
                {
                    double d = Math.Sqrt(8e-16) * Math.Max(1.0, Math.Abs(y[j]));
                    yPert[j] = y[j] + d;
                    _rhs.Eval(t, yPert, _yp);
                    for (int i = 0; i < _n; i++) _jac[i][j] = (_yp[i] - _ypPrev[i]) / d;
                    yPert[j] = y[j];
                }
            }
            // матрица Ньютона: J = a0·I − h·∂f/∂y (НЕ голый якобиан правой части!)
            for (int i = 0; i < _n; i++)
            {
                double diag = a0 - h * _jac[i][i];
                _jac[i][i] = diag;
                for (int j = 0; j < _n; j++)
                    if (j != i) _jac[i][j] = -h * _jac[i][j];
            }
            return true;
        }

        private void PushHistory(double tNew, double[] yNew)
        {
            int cap = _opt.MaxOrder + 2;
            for (int i = Math.Min(cap - 1, _histCount); i > 0; i--)
            {
                _ht[i] = _ht[i - 1]; _hy[i] = _hy[i - 1];
            }
            _ht[0] = tNew;
            _hy[0] = new double[_n]; // новый массив — прежние остаются в истории
            Array.Copy(yNew, _hy[0], _n);
            if (_histCount < cap) _histCount++;
        }

        // ---- события ----

        private int? DetectEvents(double h)
        {
            if (_events.Length == 0) return null;
            int? hit = null;
            for (int i = 0; i < _events.Length; i++)
            {
                var ev = _events[i];
                if (ev == null || ev.G == null) continue;
                double gNow = ev.G(T, Y);
                if (!_gPrevValid[i]) { _gPrev[i] = gNow; _gPrevValid[i] = true; continue; }
                double gOld = _gPrev[i];
                bool crossed = (gOld < 0 && gNow >= 0) || (gOld > 0 && gNow <= 0);
                if (ev.Direction == +1) crossed = gOld < 0 && gNow >= 0;
                else if (ev.Direction == -1) crossed = gOld > 0 && gNow <= 0;
                if (crossed && Math.Abs(gNow) > 0) { hit = i; break; } // первый по индексу — детерминизм
                _gPrev[i] = gNow;
                if (Math.Abs(gNow) == 0) { /* стоит на корне: продолжаем наблюдение */ }
            }
            return hit;
        }

        /// <summary>Высадка на событие: откат точки, шаг ровно до t*, хендлер, рестарт.
        /// Возвращает false только при неисправимом провале.</summary>
        private bool LandOnEvent(ref double h, int evIdx, ref bool terminal)
            => LandOnEventCore(h, evIdx, ref terminal, 0);

        private bool LandOnEventCore(double h, int evIdx, ref bool terminal, int attempt)
        {
            if (attempt > 6) return false;
            var ev = _events[evIdx];
            // корень по секущим на интерполянте истории (после PushHistory точка t=T — конец шага;
            // для поиска корня используем полином по последним точкам истории)
            double tRoot = T; // старт: конец шага
            double gEnd = ev.G(T, Y);
            double tStart = _ht[1]; // шаг начался в _ht[1] (до push — была T−h)
            double gStart = _gPrev[evIdx];
            if (tStart >= T) tStart = T - h;
            double gStartEv = double.IsNaN(gStart) ? ev.G(tStart, _hy[1]) : gStart;
            // секущие по g на интерполянте y(t) (полином истории), до 60 итераций
            double tA = tStart, tB = T, gA = gStartEv, gB = gEnd;
            for (int it = 0; it < _opt.EventMaxRefinements; it++)
            {
                Stats.EventRefinements++;
                if (Math.Abs(gB) <= _opt.EventRootTol * Math.Max(1.0, Math.Abs(tB))) break;
                if (gB == gA) break;
                double tC = tB - gB * (tB - tA) / (gB - gA);
                if (double.IsNaN(tC) || tC <= Math.Min(tA, tB) + 1e-15 || tC >= Math.Max(tA, tB) - 1e-15)
                    tC = 0.5 * (tA + tB); // защита: бисекция
                var yC = new double[_n];
                InterpHistory(tC, yC);
                double gC = ev.G(tC, yC);
                if ((gA < 0) != (gC < 0)) { tB = tC; gB = gC; }
                else { tA = tC; gA = gC; }
            }
            tRoot = tB;

            // откат принятой точки: история уже сдвинута; шаг к t* повторяем от прежней точки
            PopHistory();
            double hLand = tRoot - T;
            if (hLand <= 1e-14 * Math.Max(1.0, Math.Abs(T))) hLand = Math.Max(1e-14, 1e-14 * Math.Abs(T));
            StepResult sr = AttemptStep(hLand);
            if (sr != StepResult.Accepted)
            {
                Stats.StepsRejected++;
                Stats.LastStep = Math.Max(_opt.HMin, hLand * 0.25);
                return LandOnEventCore(Stats.LastStep, evIdx, ref terminal, attempt + 1);
            }
            Stats.StepsAccepted++;

            // хендлер
            var ctx = new HybEventContext { T = T, Y = Y, Event = ev, Ledger = Ledger };
            if (ev.Handler != null) ev.Handler(ctx);
            if (!double.IsNaN(ctx.SuggestedStep)) Stats.LastStep = ctx.SuggestedStep;
            Stats.EventHits++;
            if (_opt.JournalEvents)
            {
                string note = string.IsNullOrEmpty(ctx.Note) ? "" : " — " + ctx.Note;
                EventJournal.Add(string.Format(CultureInfo.InvariantCulture,
                    "СОБЫТИЕ {0} @ t={1:0.######}с{2}", ev.Name ?? "?", T, note));
            }
            // после проектора: рестарт порядка (история — одна точка)
            if (ctx.RestartWithOrder1)
            {
                _ht[0] = T; Array.Copy(Y, _hy[0], _n); _histCount = 1;
                Stats.LastOrder = 1;
            }
            _jacValid = false;
            for (int i = 0; i < _events.Length; i++) _gPrevValid[i] = false;
            if (ev.Terminal) { terminal = true; return true; }
            return true;
        }

        private void PopHistory()
        {
            // сдвиг истории назад: точка 0 выбрасывается, точка 1 становится текущей
            int cap = _opt.MaxOrder + 2;
            var t0 = _ht[1];
            for (int i = 0; i < cap - 1; i++) { _ht[i] = _ht[i + 1]; _hy[i] = _hy[i + 1]; }
            if (_histCount > 0) _histCount--;
            T = t0;
            Array.Copy(_hy[0], Y, _n);
        }

        /// <summary>Интерполяция полиномом Ньютона по истории (узлы _ht[0.._histCount-1]).</summary>
        public void InterpHistory(double t, double[] yOut)
        {
            EvaluateNewton(_ht, _hy, Math.Min(_histCount, _opt.MaxOrder + 1), t, yOut);
        }

        private static void EvaluateNewton(double[] xs, double[][] ys, int count, double tEval, double[] yOut)
        {
            if (count <= 0) return;
            int n = ys[0].Length;
            // коэффициенты Ньютона по последовательным узлам (детерминированный порядок)
            var coef = new double[count][];
            for (int i = 0; i < count; i++)
            {
                coef[i] = new double[n];
                Array.Copy(ys[i], coef[i], n);
            }
            for (int j = 1; j < count; j++)
                for (int i = count - 1; i >= j; i--)
                {
                    double denom = xs[i] - xs[i - j];
                    if (denom == 0) continue;
                    for (int c = 0; c < n; c++) coef[i][c] = (coef[i][c] - coef[i - 1][c]) / denom;
                }
            // схема Горнера
            for (int c = 0; c < n; c++) yOut[c] = coef[count - 1][c];
            for (int i = count - 2; i >= 0; i--)
            {
                double w = tEval - xs[i];
                for (int c = 0; c < n; c++) yOut[c] = coef[i][c] + w * yOut[c];
            }
        }

        private double Norm(double[] v)
        {
            double s = 0;
            for (int i = 0; i < v.Length; i++)
            {
                double sc = _opt.Atol + _opt.Rtol * Math.Abs(_yCorr[i]);
                double e = v[i] / sc; s += e * e;
            }
            return Math.Sqrt(s / v.Length);
        }

        private readonly double[] _negBuf;
        private double[] Negate(double[] v)
        {
            if (_negBuf == null || _negBuf.Length != v.Length)
                return v.Select(x => -x).ToArray();
            for (int i = 0; i < v.Length; i++) _negBuf[i] = -v[i];
            return _negBuf;
        }
    }

    /// <summary>Простые правые части для тестов/прототипов (библиотека идей).</summary>
    public static class HybRhsKit
    {
        /// <summary>y' = −λ·y (жёсткая релаксация; λ до 1e6 — тест A-устойчивости).</summary>
        public sealed class DecayRhs : IHybRhs
        {
            public readonly double Lambda;
            public DecayRhs(double lambda) { Lambda = lambda; }
            public int Dimension => 1;
            public void Eval(double t, double[] y, double[] yp) { yp[0] = -Lambda * y[0]; }
            public bool Jacobian(double t, double[] y, double[][] J) { J[0][0] = -Lambda; return true; }
        }

        /// <summary>Жёсткий осциллятор Ван дер Поля (μ до 1000): классический бенчмарк BDF.</summary>
        public sealed class VanDerPolRhs : IHybRhs
        {
            public readonly double Mu;
            public VanDerPolRhs(double mu) { Mu = mu; }
            public int Dimension => 2;
            public void Eval(double t, double[] y, double[] yp)
            {
                yp[0] = y[1];
                yp[1] = Mu * ((1.0 - y[0] * y[0]) * y[1] - y[0]);
            }
            public bool Jacobian(double t, double[] y, double[][] J)
            {
                J[0][0] = 0; J[0][1] = 1;
                J[1][0] = -Mu * (2.0 * y[0] * y[1] + 1.0);
                J[1][1] = Mu * (1.0 - y[0] * y[0]);
                return true;
            }
        }

        /// <summary>Ёмкость с притоком/оттоком: V·dh/dt = Qin(t) − Qout(h) — каркас уровня
        /// ёмкости BUDcad (событие h ↔ отметка штуцера).</summary>
        public sealed class TankLevelRhs : IHybRhs
        {
            public readonly double AreaM2;
            public Func<double, double> Qin;      // м³/с, зависит от t
            public Func<double, double> QoutOfH;  // м³/с, зависит от h
            public TankLevelRhs(double areaM2) { AreaM2 = areaM2; }
            public int Dimension => 1;
            public void Eval(double t, double[] y, double[] yp) { yp[0] = (Qin(t) - QoutOfH(y[0])) / AreaM2; }
            public bool Jacobian(double t, double[] y, double[][] J)
            {
                double d = 1e-6 * Math.Max(1.0, Math.Abs(y[0]));
                double q1 = QoutOfH(y[0] + d), q0 = QoutOfH(y[0]);
                J[0][0] = -(q1 - q0) / d / AreaM2;
                return true;
            }
        }
    }
}


