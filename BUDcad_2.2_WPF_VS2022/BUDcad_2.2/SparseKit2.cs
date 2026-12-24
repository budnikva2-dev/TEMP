

// ==============================================================================
// SparseKit2.cs — TASK_12, Направление А (г): разреженный якобиан. НОВЫЙ ФАЙЛ.
//
// ПОЗИЦИЯ (см. отчёт §А.5): аналитические производные EdgeEval уже есть (R37 ReffFull);
// линейный решатель — DenseLU ≤ 512 узлов (v55.17 п.105), BiCGSTAB2 выше. Для «тысяч
// узлов» не хватает РАЗРЕЖЕННОЙ ФАКТОРИЗАЦИИ: dense O(n³) памяти/времени, BiCGSTAB
// без предобусловливания капризен на контрасте сопротивлений 8–10 порядков (лог v45).
// Здесь: CSC-матрица + левосторонний LU с частичным пивотингом (схема Гилберта–
// Пирлса: DFS-достижимость по структуре L, плотный рабочий столбец, scatter-обновления),
// переиспользование символики (Refactorize на том же паттерне и порядке пивотов),
// блочно-треугольный порядок (итеративный Тарьян SCC) и порог перехода dense→sparse.
// ДЕТЕРМИНИЗМ: пивот — максимум |a| в активном множестве, тай-брейк — меньший
// физический индекс строки; порядок обхода фиксирован; параллельности нет.
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace TechScheme
{
    /// <summary>Разреженная матрица в формате CSC (compressed sparse column).</summary>
    public sealed class SparseCsc
    {
        public int N;
        /// <summary>ColStart[j]..ColStart[j+1] — диапазон строк в Rows/Vals для столбца j.</summary>
        public int[] ColStart;
        public int[] Rows;
        public double[] Vals;
        public int Nnz => Vals != null ? Vals.Length : 0;

        public SparseCsc(int n) { N = n; ColStart = new int[n + 1]; Rows = new int[0]; Vals = new double[0]; }

        /// <summary>Собрать из триплетов; дубликаты (i,j) суммируются (ключи по возрастанию i —
        /// детерминированное суммирование).</summary>
        public static SparseCsc FromTriplets(int n, IReadOnlyList<int> rows, IReadOnlyList<int> cols, IReadOnlyList<double> vals)
        {
            if (rows == null || cols == null || vals == null) throw new ArgumentNullException();
            if (rows.Count != cols.Count || rows.Count != vals.Count) throw new ArgumentException("triplet counts mismatch");
            var byCol = new SortedDictionary<int, double>[n];
            int counted = 0;
            for (int k = 0; k < rows.Count; k++)
            {
                if (vals[k] == 0.0) continue;
                int j = cols[k];
                if (j < 0 || j >= n) throw new ArgumentOutOfRangeException("col " + j);
                int i = rows[k];
                if (i < 0 || i >= n) throw new ArgumentOutOfRangeException("row " + i);
                if (byCol[j] == null) { byCol[j] = new SortedDictionary<int, double>(); counted++; }
                double cur; byCol[j].TryGetValue(i, out cur);
                byCol[j][i] = cur + vals[k];
            }
            var m = new SparseCsc(n);
            var colStart = new int[n + 1];
            int cap = counted * 4 + 16;
            var rowsOut = new List<int>(cap); var valsOut = new List<double>(cap);
            for (int j = 0; j < n; j++)
            {
                colStart[j] = rowsOut.Count;
                var d = byCol[j];
                if (d != null)
                    foreach (var kv in d)
                    {
                        if (kv.Value == 0.0) continue;
                        rowsOut.Add(kv.Key); valsOut.Add(kv.Value);
                    }
            }
            colStart[n] = rowsOut.Count;
            m.ColStart = colStart; m.Rows = rowsOut.ToArray(); m.Vals = valsOut.ToArray();
            return m;
        }

        /// <summary>Плотная копия (тесты/малые матрицы).</summary>
        public double[][] ToDense()
        {
            var d = new double[N][];
            for (int i = 0; i < N; i++) d[i] = new double[N];
            for (int j = 0; j < N; j++)
                for (int k = ColStart[j]; k < ColStart[j + 1]; k++)
                    d[Rows[k]][j] = Vals[k];
            return d;
        }
    }

    /// <summary>Разреженная LU-факторизация: левосторонний алгоритм с частичным пивотингом
    /// (схема Гилберта–Пирлса). Символика (структура столбцов L/U, DFS-паттерны, порядок
    /// пивотов) строится один раз; Refactorize прогоняет только числа на том же паттерне.
/// Регуляризация пустых/сингулярных столбцов — диагональ eps (как 1e-12·pScale в GGA).</summary>
    public sealed class SparseLuFactorization
    {
        private int _n;
        private bool _hasFactorization;

        // порядок: perm[j] — физическая строка, выбранная пивотом логического столбца j
        private int[] _perm;
        // pivotColOf[r] — логический столбец, где физическая строка r — пивот (-1 — не пивот)
        private int[] _pivotColOf;

        // L по логическим столбцам: физические строки + значения (диагональ 1 не хранится)
        private int[][] _lPhysRows; private double[][] _lVals;
        // U по логическим столбцам: логические строки (k ≤ j) + значения; диагональ — отдельный массив
        private int[][] _uLogRows; private double[][] _uVals; private double[] _uDiag;

        // символика для Refactorize: по столбцу j — список логических столбцов L к обработке
        private int[][] _dfsPivotCols; private int[][] _pattern;

        public double FactorizeMs; public double RefactorizeMs; public double SolveMs;
        public int Lnnz { get; private set; } public int Unnz { get; private set; }

        /// <summary>Полная факторизация (символика + числа). false — размер 0.</summary>
        public bool Factorize(SparseCsc a)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                if (a == null || a.N <= 0) return false;
                int n = _n = a.N;
                _perm = new int[n];
                _pivotColOf = new int[n];
                for (int i = 0; i < n; i++) _pivotColOf[i] = -1;
                _lPhysRows = new int[n][]; _lVals = new double[n][];
                _uLogRows = new int[n][]; _uVals = new double[n][]; _uDiag = new double[n];
                _dfsPivotCols = new int[n][]; _pattern = new int[n][];

                var x = new double[n];
                var visited = new bool[n];
                var pattern = new List<int>(n);
                var stack = new Stack<int>();
                var lRowsTmp = new List<int>[n]; var lValsTmp = new List<double>[n];
                var uRowsTmp = new List<int>[n]; var uValsTmp = new List<double>[n];

                for (int j = 0; j < n; j++)
                {
                    // 1. b = A(:,j) в плотный рабочий столбец x (физические строки)
                    Array.Clear(x, 0, n);
                    Array.Clear(visited, 0, n);
                    pattern.Clear(); stack.Clear();
                    for (int k = a.ColStart[j]; k < a.ColStart[j + 1]; k++)
                    {
                        int i = a.Rows[k];
                        x[i] += a.Vals[k];
                        if (!visited[i]) { visited[i] = true; pattern.Add(i); stack.Push(i); }
                    }
                    // 2. DFS-достижимость: из строки i (если i — пивот столбца k<j) — строки Lcol[k]
                    while (stack.Count > 0)
                    {
                        int i = stack.Pop();
                        int k = _pivotColOf[i];
                        if (k >= 0 && k < j)
                        {
                            var lr = _lPhysRows[k];
                            for (int q = 0; q < lr.Length; q++)
                            {
                                int r = lr[q];
                                if (!visited[r]) { visited[r] = true; pattern.Add(r); stack.Push(r); }
                            }
                        }
                    }
                    // 3. числовой проход: логические столбцы L, чьи пивоты в pattern — по возрастанию k
                    var colsToProcess = new List<int>();
                    foreach (int i in pattern)
                    {
                        int k = _pivotColOf[i];
                        if (k >= 0 && k < j) colsToProcess.Add(k);
                    }
                    colsToProcess.Sort();
                    // (дубликатов k нет: у каждой физической строки один pivotColOf)
                    var colsArr = colsToProcess.ToArray();
                    foreach (int k in colsArr)
                    {
                        double ukj = x[_perm[k]];
                        if (ukj == 0.0) continue;
                        var lr = _lPhysRows[k]; var lv = _lVals[k];
                        for (int q = 0; q < lr.Length; q++) x[lr[q]] -= lv[q] * ukj;
                    }
                    // 4. пивот: max |x_i| по строкам pattern, ещё не пивотам; тай-брейк — меньший i
                    int piv = -1; double pivMax = 0.0;
                    foreach (int i in pattern)
                    {
                        if (_pivotColOf[i] >= 0) continue;
                        double v = Math.Abs(x[i]);
                        if (v > pivMax) { pivMax = v; piv = i; }
                    }
                    if (piv < 0)
                    {
                        // столбец структурно пуст ниже истории: регуляризация — любая свободная строка
                        for (int i = 0; i < n; i++) if (_pivotColOf[i] < 0) { piv = i; break; }
                        if (piv < 0) return false; // перестановка исчерпана (n столбцов = n строк — не бывает)
                        x[piv] = 1e-300;
                    }
                    double pivVal = x[piv] != 0.0 ? x[piv] : 1e-300;
                    _perm[j] = piv; _pivotColOf[piv] = j;
                    // 5. разложение столбца j
                    var lR = new List<int>(); var lV = new List<double>();
                    var uR = new List<int>(); var uV = new List<double>();
                    foreach (int i in pattern)
                    {
                        if (i == piv) continue;
                        double v = x[i];
                        if (v == 0.0) continue;
                        int k = _pivotColOf[i];
                        if (k >= 0 && k < j) { uR.Add(k); uV.Add(v); }          // U(k, j)
                        else { lR.Add(i); lV.Add(v / pivVal); }                   // L(i, j): физическая строка i
                    }
                    // диагональ U(j,j)
                    _uDiag[j] = pivVal;
                    // L-строки сортируем по возрастанию физического индекса (детерминизм DFS)
                    var orderL = Enumerable.Range(0, lR.Count).OrderBy(q => lR[q]).ToArray();
                    _lPhysRows[j] = orderL.Select(q => lR[q]).ToArray();
                    _lVals[j] = orderL.Select(q => lV[q]).ToArray();
                    var orderU = Enumerable.Range(0, uR.Count).OrderBy(q => uR[q]).ToArray();
                    _uLogRows[j] = orderU.Select(q => uR[q]).ToArray();
                    _uVals[j] = orderU.Select(q => uV[q]).ToArray();
                    // символика для Refactorize
                    _dfsPivotCols[j] = colsArr;
                    _pattern[j] = pattern.OrderBy(i => i).ToArray();
                    lRowsTmp[j] = null; lValsTmp[j] = null; uRowsTmp[j] = null; uValsTmp[j] = null;
                }
                Lnnz = 0; Unnz = 0;
                for (int j = 0; j < n; j++) { Lnnz += _lPhysRows[j].Length; Unnz += _uLogRows[j].Length + 1; }
                _hasFactorization = true;
                return true;
            }
            finally
            {
                sw.Stop(); FactorizeMs += sw.Elapsed.TotalMilliseconds;
            }
        }

        /// <summary>Числовая перефакторизация на ТОМ ЖЕ паттерне и порядке пивотов.
        /// Структура входа обязана совпадать с оригиналом (иначе — Factorize).</summary>
        public bool Refactorize(SparseCsc a)
        {
            if (!_hasFactorization || a == null || a.N != _n) return Factorize(a);
            var sw = Stopwatch.StartNew();
            try
            {
                int n = _n;
                var x = new double[n];
                for (int j = 0; j < n; j++)
                {
                    Array.Clear(x, 0, n);
                    for (int k = a.ColStart[j]; k < a.ColStart[j + 1]; k++) x[a.Rows[k]] += a.Vals[k];
                    foreach (int k in _dfsPivotCols[j])
                    {
                        double ukj = x[_perm[k]];
                        if (ukj == 0.0) continue;
                        var lr = _lPhysRows[k]; var lv = _lVals[k];
                        for (int q = 0; q < lr.Length; q++) x[lr[q]] -= lv[q] * ukj;
                    }
                    int piv = _perm[j];
                    double pivVal = x[piv];
                    if (pivVal == 0.0) pivVal = 1e-300;
                    _uDiag[j] = pivVal;
                    // значения L/U столбца j — по прежней структуре
                    var lrJ = _lPhysRows[j]; var lvJ = _lVals[j];
                    var urJ = _uLogRows[j]; var uvJ = _uVals[j];
                    for (int q = 0; q < lvJ.Length; q++) lvJ[q] = x[lrJ[q]] / pivVal;
                    for (int q = 0; q < uvJ.Length; q++) uvJ[q] = x[_perm[urJ[q]]];
                }
                return true;
            }
            finally
            {
                sw.Stop(); RefactorizeMs += sw.Elapsed.TotalMilliseconds;
            }
        }

        /// <summary>Решить A·x = b (b длиной n). null — не факторизовано/сингулярно.</summary>
        public double[] Solve(double[] b)
        {
            if (!_hasFactorization) return null;
            var sw = Stopwatch.StartNew();
            try
            {
                int n = _n;
                var y = new double[n];
                // P·b: логическая строка j ← физическая _perm[j]
                for (int j = 0; j < n; j++) y[j] = b[_perm[j]];
                // прямой ход: L·z = P·b (L с единичной диагональю, столбцовый scatter)
                for (int j = 0; j < n; j++)
                {
                    double v = y[j];
                    if (v == 0.0) continue;
                    var lr = _lPhysRows[j]; var lv = _lVals[j];
                    for (int q = 0; q < lr.Length; q++)
                    {
                        int logRow = _pivotColOf[lr[q]];
                        y[logRow] -= lv[q] * v;
                    }
                }
                // обратный ход: U·x = z (диагональ отдельно; scatter вверх по столбцам U)
                var xx = new double[n];
                for (int j = n - 1; j >= 0; j--)
                {
                    double d = _uDiag[j];
                    if (Math.Abs(d) < 1e-300) return null;
                    double v = y[j] / d;
                    xx[j] = v;
                    if (v == 0.0) continue;
                    var ur = _uLogRows[j]; var uv = _uVals[j];
                    for (int q = 0; q < ur.Length; q++) y[ur[q]] -= uv[q] * v;
                }
                return xx;
            }
            finally
            {
                sw.Stop(); SolveMs += sw.Elapsed.TotalMilliseconds;
            }
        }
    }

    /// <summary>Блочно-треугольный порядок: SCC (итеративный Тарьян) по структуре A;
    /// сильные компоненты дают блочно-нижнетреугольную перестановку — раздельный
    /// анализ подсетей и меньший fill при факторизации. Детерминизм: соседи в порядке
    /// построения, компоненты — в порядке обнаружения.</summary>
    public static class BlockTriOrder
    {
        /// <summary>Перестановка perm: новый порядок строк (компоненты в обратном
        /// топологическом порядке Тарьяна, внутри — по возрастанию индекса).
        /// blockOf[i] — блок строки i; blockCount — число блоков.</summary>
        public static int[] SccPermutation(SparseCsc a, out int[] blockOf, out int blockCount)
        {
            int n = a.N;
            var adj = new List<int>[n];
            for (int j = 0; j < n; j++)
                for (int k = a.ColStart[j]; k < a.ColStart[j + 1]; k++)
                {
                    int i = a.Rows[k];
                    if (adj[i] == null) adj[i] = new List<int>();
                    adj[i].Add(j);
                }
            var index = new int[n]; var low = new int[n]; var onStack = new bool[n];
            var stackS = new Stack<int>();
            int idx = 0;
            blockOf = new int[n]; int nb = 0;
            for (int v = 0; v < n; v++) index[v] = -1;
            for (int s = 0; s < n; s++)
            {
                if (index[s] >= 0) continue;
                var work = new Stack<int>(); work.Push(s);
                var iterPos = new int[n];
                while (work.Count > 0)
                {
                    int v = work.Peek();
                    if (index[v] < 0)
                    {
                        index[v] = low[v] = idx++;
                        stackS.Push(v); onStack[v] = true;
                    }
                    bool descended = false;
                    var nb2 = adj[v];
                    if (nb2 != null)
                        while (iterPos[v] < nb2.Count)
                        {
                            int w = nb2[iterPos[v]];
                            iterPos[v]++;
                            if (index[w] < 0) { work.Push(w); descended = true; break; }
                        }
                    if (descended) continue;
                    work.Pop();
                    if (nb2 != null)
                        for (int q = 0; q < nb2.Count; q++)
                        {
                            int w = nb2[q];
                            if (onStack[w] && index[w] < low[v]) low[v] = index[w];
                        }
                    if (low[v] == index[v])
                    {
                        while (true)
                        {
                            int w = stackS.Pop(); onStack[w] = false;
                            blockOf[w] = nb;
                            if (w == v) break;
                        }
                        nb++;
                    }
                    if (work.Count > 0)
                    {
                        int p = work.Peek();
                        if (low[v] < low[p]) low[p] = low[v];
                    }
                }
            }
            // БЛОЧНО-НИЖНЕТРЕУГОЛЬНАЯ форма: стоковые компоненты (номер меньше — Тарьян
            // завершает их первыми) идут ПЕРВЫМИ, строки внутри блока — по возрастанию
            // индекса (детерминизм). Связи между блоками после перестановки идут только
            // «вниз» (в больший номер строки), как в тесте SccPermutation.
            var perm = new int[n];
            int pos = 0;
            for (int b = 0; b < nb; b++)
                for (int i = 0; i < n; i++)
                    if (blockOf[i] == b) perm[pos++] = i;
            blockCount = nb;
            return perm;
        }
    }

    /// <summary>Порог перехода dense↔sparse (в духе текущего порога 512 DenseLUThreshold).</summary>
    public static class SparsePolicy
    {
        /// <summary>Текущий порог плотного LU в BUDcad (v55.17 п.105 — кламп 512).</summary>
        public const int CurrentDenseThresholdN = 512;

        /// <summary>Решить, нужен ли разреженный решатель: n &gt; denseThreshold, либо
        /// (n &gt; 64 и заполнение nnz/n² &lt; 0.25). Без данных времени выполнения.</summary>
        public static bool UseSparse(int n, int nnz, int denseThreshold = CurrentDenseThresholdN)
        {
            if (n <= 0) return false;
            if (n > denseThreshold) return true;
            double fill = (double)nnz / ((double)n * n);
            return n > 64 && fill < 0.25;
        }
    }
}


