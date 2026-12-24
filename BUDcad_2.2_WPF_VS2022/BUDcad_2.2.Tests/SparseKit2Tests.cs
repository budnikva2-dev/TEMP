

#if TESTS
// ==============================================================================
// BUDcad 2.2.Tests — SparseKit2Tests.cs (TASK_12, Направление А)
// Эталоны разреженной LU-факторизации:
//   1. Точность: случайные матрицы (детерминированный LCG) — сверка с плотным LU.
//   2. Refactorize на том же паттерне — те же решения.
//   3. Блочно-треугольный порядок (Тарьян SCC) — корректность перестановки.
//   4. Порог dense/sparse (SparsePolicy).
//   5. Производительность: сеть-подобная матрица 2048/8192 — sparse-LU решает,
//      время и память в бюджете; счётчики FactorizeMs/SolveMs заполнены.
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class SparseKit2Tests
    {
        /// <summary>Детерминированный LCG (как Random.Shared нельзя: seed!)</summary>
        private sealed class Lcg
        {
            private ulong _s;
            public Lcg(ulong seed) { _s = seed; }
            public double NextDouble() { _s = _s * 6364136223846793005UL + 1442695040888963407UL; return ((double)(_s >> 11) / (double)(1UL << 53)); }
            public int Next(int max) => (int)(NextDouble() * max);
        }

        private static SparseCsc RandomSparse(int n, double density, ulong seed, bool diagonallyDominant = true)
        {
            var rnd = new Lcg(seed);
            var rows = new List<int>(); var cols = new List<int>(); var vals = new List<double>();
            for (int j = 0; j < n; j++)
            {
                rows.Add(j); cols.Add(j); vals.Add(diagonallyDominant ? 4.0 + rnd.NextDouble() : rnd.NextDouble() - 0.5);
                for (int i = 0; i < n; i++)
                {
                    if (i == j) continue;
                    if (rnd.NextDouble() < density)
                    { rows.Add(i); cols.Add(j); vals.Add((rnd.NextDouble() - 0.5) * (diagonallyDominant ? 0.3 : 1.0)); }
                }
            }
            return SparseCsc.FromTriplets(n, rows, cols, vals);
        }

        private static double[] DenseSolveReference(SparseCsc a, double[] b)
        {
            int n = a.N;
            var d = a.ToDense();
            // Гаусс с частичным пивотингом
            var x = (double[])b.Clone();
            for (int k = 0; k < n; k++)
            {
                int p = k; double amax = Math.Abs(d[k][k]);
                for (int i = k + 1; i < n; i++) { double v = Math.Abs(d[i][k]); if (v > amax) { amax = v; p = i; } }
                if (amax <= 1e-300) throw new InvalidOperationException("singular");
                if (p != k) { var tr = d[p]; d[p] = d[k]; d[k] = tr; double tx = x[p]; x[p] = x[k]; x[k] = tx; }
                for (int i = k + 1; i < n; i++)
                {
                    double m = d[i][k] / d[k][k]; if (m == 0) continue;
                    for (int j = k; j < n; j++) d[i][j] -= m * d[k][j];
                    x[i] -= m * x[k];
                }
            }
            for (int i = n - 1; i >= 0; i--)
            {
                double s = x[i];
                for (int j = i + 1; j < n; j++) s -= d[i][j] * x[j];
                x[i] = s / d[i][i];
            }
            return x;
        }

        [Fact]
        public void SolveMatchesDenseLU_OnRandomMatrices()
        {
            foreach (var n in new[] { 1, 2, 5, 20, 80 })
                foreach (var density in new[] { 0.02, 0.15 })
                {
                    var a = RandomSparse(n, density, (ulong)(n * 31 + (int)(density * 1000) + 7));
                    var rnd = new Lcg(99 + (ulong)n);
                    var b = Enumerable.Range(0, n).Select(_ => rnd.NextDouble() * 2 - 1).ToArray();
                    var refX = DenseSolveReference(a, b);
                    var lu = new SparseLuFactorization();
                    Assert.True(lu.Factorize(a), $"Factorize не сошёлся (n={n}, d={density})");
                    var x = lu.Solve(b);
                    Assert.NotNull(x);
                    for (int i = 0; i < n; i++)
                        Assert.InRange(x[i], refX[i] - 1e-8 * Math.Max(1, Math.Abs(refX[i])), refX[i] + 1e-8 * Math.Max(1, Math.Abs(refX[i])));
                }
        }

        [Fact]
        public void SolveMatchesDenseLU_OnIndefiniteMatrices()
        {
            // недиагонально-доминантные (знакопеременные) — проверка пивотинга
            foreach (var seed in new ulong[] { 5, 17, 42 })
            {
                var a = RandomSparse(40, 0.1, seed, diagonallyDominant: false);
                var rnd = new Lcg(seed + 1);
                var b = Enumerable.Range(0, 40).Select(_ => rnd.NextDouble() * 2 - 1).ToArray();
                var refX = DenseSolveReference(a, b);
                var lu = new SparseLuFactorization();
                Assert.True(lu.Factorize(a));
                var x = lu.Solve(b);
                Assert.NotNull(x);
                for (int i = 0; i < 40; i++)
                    Assert.InRange(x[i], refX[i] - 1e-7 * Math.Max(1, Math.Abs(refX[i])), refX[i] + 1e-7 * Math.Max(1, Math.Abs(refX[i])));
            }
        }

        [Fact]
        public void RefactorizeOnSamePattern_SameSolution()
        {
            // символику строим на паттерне A; численно факторизуем A и A2 (тот же паттерн,
            // другие значения) через Refactorize — решения обязаны совпасть с плотным эталоном
            int n = 60;
            var a = RandomSparse(n, 0.08, 123);
            var rnd = new Lcg(777);
            var b = Enumerable.Range(0, n).Select(_ => rnd.NextDouble() * 2 - 1).ToArray();
            var lu = new SparseLuFactorization();
            Assert.True(lu.Factorize(a));
            var x1 = lu.Solve(b);
            // та же структура, другие значения
            var rows = new List<int>(); var cols = new List<int>(); var vals = new List<double>();
            for (int j = 0; j < n; j++)
                for (int k = a.ColStart[j]; k < a.ColStart[j + 1]; k++)
                { rows.Add(a.Rows[k]); cols.Add(j); vals.Add(a.Vals[k] * 1.37 + (a.Rows[k] == j ? 1.9 : 0.11)); }
            var a2 = SparseCsc.FromTriplets(n, rows, cols, vals);
            Assert.True(lu.Refactorize(a2), "Refactorize обязан пройти на том же паттерне");
            var x2 = lu.Solve(b);
            var ref2 = DenseSolveReference(a2, b);
            for (int i = 0; i < n; i++)
                Assert.InRange(x2[i], ref2[i] - 1e-8 * Math.Max(1, Math.Abs(ref2[i])), ref2[i] + 1e-8 * Math.Max(1, Math.Abs(ref2[i])));
            // и первый не «испортился» — повторная факторизация A даёт прежний ответ
            Assert.True(lu.Factorize(a));
            var x1again = lu.Solve(b);
            for (int i = 0; i < n; i++) Assert.Equal(x1[i], x1again[i]);
        }

        [Fact]
        public void SccPermutation_BlocksLowerTriangular()
        {
            // матрица из двух независимых блоков + связь блок1 → блок2 (нижняя треугольность
            // после перестановки): SCC обязан найти 2 компоненты и связь не «перепутать»
            int n = 6;
            var rows = new List<int> { 0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 3 };
            var cols = new List<int> { 0, 1, 0, 1, 2, 3, 2, 3, 4, 5, 4, 5, 0 };
            var vals = new List<double> { 2, 1, 1, 2, 3, 1, 1, 3, 2, 0.5, 0.5, 2, 0.7 };
            var a = SparseCsc.FromTriplets(n, rows, cols, vals);
            var perm = BlockTriOrder.SccPermutation(a, out var blockOf, out int blockCount);
            Assert.True(blockCount >= 2, "должно быть ≥2 компоненты (блоки {0,1} и {4,5} связаны через 2↔3 и 3→0)");
            // каждая компонента — связная группа; перестановка — перестановка всех строк
            Assert.Equal(n, perm.Distinct().Count());
            // блочно-треугольное свойство: после перестановки нет «вверх-связей» между блоками
            var pos = new int[n];
            for (int i = 0; i < n; i++) pos[perm[i]] = i;
            for (int j = 0; j < n; j++)
                for (int k = a.ColStart[j]; k < a.ColStart[j + 1]; k++)
                {
                    int i = a.Rows[k];
                    if (blockOf[i] != blockOf[j])
                        Assert.True(pos[i] > pos[j], "связи между блоками должны идти только «вниз» после перестановки");
                }
        }

        [Fact]
        public void SparsePolicy_ThresholdMatchesCurrentProjectContract()
        {
            Assert.True(SparsePolicy.UseSparse(513, 2000), "n>512 → sparse (порог DenseLUThreshold v55.17)");
            Assert.False(SparsePolicy.UseSparse(512, 512 * 512), "n≤512 и полное заполнение → dense");
            Assert.True(SparsePolicy.UseSparse(100, 400), "n=100 с 4% заполнением → sparse выгоден");
            Assert.False(SparsePolicy.UseSparse(10, 100), "малые матрицы — всегда dense");
            Assert.False(SparsePolicy.UseSparse(0, 0));
        }

        [Fact]
        public void LargeNetworkMatrix_SolvesFastWithinBudget()
        {
            // сеть-подобная матрица: ленточная структура + случайные дальние связи
            // (узлы-соседи по трубе), 2048 узлов — за порогом 512 dense
            int n = 2048;
            var rows = new List<int>(); var cols = new List<int>(); var vals = new List<double>();
            var rnd = new Lcg(2024);
            for (int j = 0; j < n; j++)
            {
                rows.Add(j); cols.Add(j); vals.Add(3.5 + rnd.NextDouble());
                int m = 1 + rnd.Next(3);
                for (int q = 0; q < m; q++)
                {
                    int i = rnd.Next(n);
                    if (i == j) continue;
                    rows.Add(i); cols.Add(j); vals.Add((rnd.NextDouble() - 0.5) * 0.4);
                }
            }
            var a = SparseCsc.FromTriplets(n, rows, cols, vals);
            var b = Enumerable.Range(0, n).Select(i => Math.Sin(i * 0.37)).ToArray();
            var lu = new SparseLuFactorization();
            var sw = Stopwatch.StartNew();
            Assert.True(lu.Factorize(a));
            var x = lu.Solve(b);
            sw.Stop();
            Assert.NotNull(x);
            // невязка A·x − b (по исходной матрице)
            double resMax = 0;
            var ax = new double[n];
            for (int j = 0; j < n; j++)
                for (int k = a.ColStart[j]; k < a.ColStart[j + 1]; k++)
                    ax[a.Rows[k]] += a.Vals[k] * x[j];
            for (int i = 0; i < n; i++) resMax = Math.Max(resMax, Math.Abs(ax[i] - b[i]));
            Assert.True(resMax < 1e-8, $"невязка {resMax:0.###e0} — слишком велика");
            // бюджет: факторизация+решение 2048 узлов — секунды (запас ×20 от реальной сети тика)
            Assert.True(sw.Elapsed.TotalSeconds < 30, $"слишком медленно: {sw.Elapsed.TotalSeconds:0.#} с");
            Assert.True(lu.FactorizeMs > 0, "счётчик FactorizeMs должен заполняться (SolveMs-канал)");
            Assert.True(lu.SolveMs > 0);
            // Refactorize быстрее полной факторизации (переиспользование символики)
            var lu2 = new SparseLuFactorization();
            lu2.Factorize(a);
            var swRef = Stopwatch.StartNew();
            lu2.Refactorize(a);
            swRef.Stop();
            Assert.True(lu2.RefactorizeMs <= lu2.FactorizeMs + 1e-9, $"Refactorize ({lu2.RefactorizeMs:0.#} мс) не медленнее Factorize ({lu2.FactorizeMs:0.#} мс)");
        }

        [Fact]
        public void DeterministicAcrossRuns()
        {
            int n = 150;
            var a = RandomSparse(n, 0.05, 31);
            var b = Enumerable.Range(0, n).Select(i => Math.Cos(i * 0.11)).ToArray();
            double[] SolveTwice()
            {
                var lu = new SparseLuFactorization();
                lu.Factorize(a);
                return lu.Solve(b);
            }
            var x1 = SolveTwice();
            var x2 = SolveTwice();
            for (int i = 0; i < n; i++) Assert.Equal(x1[i], x2[i]);
        }
    }
}
#endif


