

﻿
// ============================================================================
// BUDcad 2.2 — SparseSolver.cs
// Разреженный линейный решатель (LU с частичным выбором) для системы уравнений GGA.
// ============================================================================
using System;
using System.Collections.Generic;
using System.Linq;

namespace TechScheme
{
    /// <summary>
    /// Разреженная матрица в формате «списки на строку» на этапе сборки.
    /// Перед вызовом решателя конвертируется в CSR (Compressed Sparse Row).
    /// </summary>
    public class SparseMatrix
    {
        public int N { get; }
        private readonly List<int>[] _cols;
        private readonly List<double>[] _vals;

        public SparseMatrix(int n)
        {
            N = n;
            _cols = new List<int>[n];
            _vals = new List<double>[n];
            for (int i = 0; i < n; i++) { _cols[i] = new List<int>(8); _vals[i] = new List<double>(8); }
        }

        public void Add(int i, int j, double v)
        {
            if (Math.Abs(v) < 1e-30) return;
            var cols = _cols[i];
            int idx = cols.IndexOf(j);
            if (idx >= 0) _vals[i][idx] += v;
            else { cols.Add(j); _vals[i].Add(v); }
        }

        /// <summary>Конвертация в CSR для быстрого mat-vec.</summary>
        public void ToCsr(out int[] ia, out int[] ja, out double[] a)
        {
            int nnz = 0;
            for (int i = 0; i < N; i++) nnz += _cols[i].Count;
            ia = new int[N + 1];
            ja = new int[nnz];
            a = new double[nnz];
            int k = 0;
            for (int i = 0; i < N; i++)
            {
                ia[i] = k;
                var rowCols = _cols[i];
                var rowVals = _vals[i];
                // Сортируем по индексу столбца (кэш locality в mat-vec)
                var pairs = new List<(int c, double v)>(rowCols.Count);
                for (int j = 0; j < rowCols.Count; j++) pairs.Add((rowCols[j], rowVals[j]));
                pairs.Sort((x, y) => x.c.CompareTo(y.c));
                foreach (var p in pairs) { ja[k] = p.c; a[k] = p.v; k++; }
            }
            ia[N] = k;
        }
    }

    /// <summary>
    /// Решатель разреженных СЛАУ. BiCGSTAB (van der Vorst, 1992) 
    /// с простым Jacobi-предобусловливанием.
    /// </summary>
    public static class SparseSolver
    {
        /// <summary>v43 (аудит 2.2): статус последнего вызова BiCGSTAB — сошлось ли по допуску.
        /// false — брейкдаун/бюджет: приближение НЕ считается решением. GgaSolver отклоняет
        /// такой шаг Ньютона. Однопоточно (UI-таймер/Task.Run).</summary>
        public static bool BiCGSTABConverged = true;
        /// <summary>
        /// Возвращает x такой, что A·x ≈ b. null — если метод развалился.
        /// tolerance — относительная (к ||b||).
        /// </summary>
        /// <summary>
        /// v46 (ревью B4): прямой плотный LU с частичным пивотингом. Для компонент сети
        /// до ~160 узлов надёжнее и быстрее BiCGSTAB при контрасте сопротивлений 8–10 порядков
        /// (закрытые клапаны, насосы): детерминирован, не зависит от допуска итераций.
        /// Возвращает null при сингулярности/NaN (как BiCGSTAB).
        /// </summary>
        public static double[] DenseSolveLU(double[,] A0, double[] b0, int n)
        {
            if (A0 == null || b0 == null || n <= 0) return null;
            var A = new double[n, n]; Array.Copy(A0, A, (long)n * n);
            var b = new double[n]; Array.Copy(b0, b, n);
            for (int k = 0; k < n; k++)
            {
                int p = k; double mx = Math.Abs(A[k, k]);
                for (int i = k + 1; i < n; i++) { double v = Math.Abs(A[i, k]); if (v > mx) { mx = v; p = i; } }
                if (mx < 1e-300) return null; // сингулярная матрица
                if (p != k)
                {
                    for (int c = 0; c < n; c++) { (A[k, c], A[p, c]) = (A[p, c], A[k, c]); }
                    (b[k], b[p]) = (b[p], b[k]);
                }
                for (int i = k + 1; i < n; i++)
                {
                    double m = A[i, k] / A[k, k];
                    if (m == 0.0) continue;
                    for (int c = k; c < n; c++) A[i, c] -= m * A[k, c];
                    b[i] -= m * b[k];
                }
            }
            var x = new double[n];
            for (int i = n - 1; i >= 0; i--)
            {
                double s = b[i];
                for (int c = i + 1; c < n; c++) s -= A[i, c] * x[c];
                if (Math.Abs(A[i, i]) < 1e-300) return null;
                x[i] = s / A[i, i];
            }
            for (int i = 0; i < n; i++) if (!double.IsFinite(x[i])) return null;
            return x;
        }

        /// <summary>v55.3 (реестр п.68): кортеж вместо глобального флага — горячие вызовы
        /// (GgaSolver) не полагаются на общее статическое поле (безопасно при многопотоке).
        /// BiCGSTAB(...) остаётся совместимой обёрткой: флаг обновляется только там.</summary>
        /// <summary>v55.4 (реестр п.20): порог перехода с плотного LU на итерационный решатель —
        /// конфигурируемый (UI в настройках гидравлики). Дефолт 160.</summary>
        public static int DenseLUThreshold = 160;
        /// <summary>v55.4 (реестр п.20): ILU(0)-предобуславливатель для BiCGSTAB включён
        /// (действует на итерационном пути, Ka > порога LU).</summary>
        public static bool UseILU = true;

        public static (double[] x, bool converged) BiCGSTAB2(SparseMatrix A, double[] b, double tolerance = 1e-9, int maxIter = 2000, bool useILU = false)
        {
            var x = BiCGSTAB(A, b, tolerance, maxIter, useILU);
            return (x, BiCGSTABConverged);
        }

        public static double[] BiCGSTAB(SparseMatrix A, double[] b, double tolerance = 1e-9, int maxIter = 2000, bool useILU = false)
        {
            int n = b.Length;
            if (A.N != n) throw new ArgumentException("Несовпадение размерностей матрицы и вектора");

            // Проверка тривиального случая
            double bnorm = 0;
            for (int i = 0; i < n; i++) bnorm += b[i] * b[i];
            bnorm = Math.Sqrt(bnorm);
            var x = new double[n];
            if (bnorm < 1e-20) { BiCGSTABConverged = true; return x; } // v49 (разбор п.15): нулевая правая часть — корректное решение, флаг сбрасываем

            double target = tolerance * bnorm;

            A.ToCsr(out int[] ia, out int[] ja, out double[] a);

            // Извлекаем диагональ для Jacobi
            var diagInv = new double[n];
            for (int i = 0; i < n; i++)
            {
                diagInv[i] = 1.0; 
                for (int k = ia[i]; k < ia[i + 1]; k++)
                {
                    if (ja[k] == i)
                    {
                        double d = a[k];
                        if (Math.Abs(d) > 1e-30) diagInv[i] = 1.0 / d;
                        break;
                    }
                }
            }

            // v55.4 (реестр п.20): ILU(0)-предобуславливатель вместо Jacobi (для больших сетей)
            bool iluActive = useILU && n >= 32;
            double[] iluLU = null; int[] iluJa = null; int[] iluIa = null; double[] iluDiag = null;
            if (iluActive) iluActive = TryBuildILU0(ia, ja, a, n, out iluLU, out iluJa, out iluIa, out iluDiag);

            // Векторы
            var r = new double[n];
            var r0 = new double[n];
            var p = new double[n];
            var v = new double[n];
            var s = new double[n];
            var t = new double[n];
            var ph = new double[n];
            var sh = new double[n];

            // r = b - A*x (при x=0 это просто b)
            Array.Copy(b, r, n);
            Array.Copy(r, r0, n);

            double rho = 1.0, alpha = 1.0, omega = 1.0;
            double rhoPrev = 1.0;

            // Функция mat-vec на CSR
            void MatVec(double[] xin, double[] yout)
            {
                for (int i = 0; i < n; i++)
                {
                    double sum = 0;
                    int end = ia[i + 1];
                    for (int k = ia[i]; k < end; k++) sum += a[k] * xin[ja[k]];
                    yout[i] = sum;
                }
            }

            double Dot(double[] u, double[] v2)
            {
                double sum = 0;
                for (int i = 0; i < n; i++) sum += u[i] * v2[i];
                return sum;
            }

            // Стартовый residual
            double rnorm2 = Dot(r, r);
            if (rnorm2 < target * target) { BiCGSTABConverged = true; return x; }

            for (int it = 0; it < maxIter; it++)
            {
                rho = Dot(r0, r);
                if (Math.Abs(rho) < 1e-300)
                {
                    // Возможен breakdown — возвращаем текущее приближение
                    // (лучше, чем NaN)
                    { BiCGSTABConverged = false; return HasFinite(x) ? x : null; }
                }

                if (it == 0)
                {
                    Array.Copy(r, p, n);
                }
                else
                {
                    double beta = (rho / rhoPrev) * (alpha / omega);
                    for (int i = 0; i < n; i++) p[i] = r[i] + beta * (p[i] - omega * v[i]);
                }

                // ph = M^-1 · p — ILU(0)-треугольный solve (v55.4 п.20) или Jacobi
                if (iluActive) SolveILU0(p, ph, iluLU, iluJa, iluIa, iluDiag);
                else for (int i = 0; i < n; i++) ph[i] = p[i] * diagInv[i];

                MatVec(ph, v);

                double r0dotv = Dot(r0, v);
                if (Math.Abs(r0dotv) < 1e-300) { BiCGSTABConverged = false; return HasFinite(x) ? x : null; }

                alpha = rho / r0dotv;

                for (int i = 0; i < n; i++) s[i] = r[i] - alpha * v[i];

                // Проверка раннего выхода
                double snorm2 = Dot(s, s);
                if (snorm2 < target * target)
                {
                    for (int i = 0; i < n; i++) x[i] += alpha * ph[i];
                    BiCGSTABConverged = true; return x; // v43: сошлось по допуску
                }

                if (iluActive) SolveILU0(s, sh, iluLU, iluJa, iluIa, iluDiag); // v55.4 (п.20)
                else for (int i = 0; i < n; i++) sh[i] = s[i] * diagInv[i];
                MatVec(sh, t);

                double tt = Dot(t, t);
                if (tt < 1e-300) { BiCGSTABConverged = false; return HasFinite(x) ? x : null; }
                omega = Dot(t, s) / tt;

                for (int i = 0; i < n; i++) x[i] += alpha * ph[i] + omega * sh[i];
                for (int i = 0; i < n; i++) r[i] = s[i] - omega * t[i];

                rnorm2 = Dot(r, r);
                if (rnorm2 < target * target) { BiCGSTABConverged = true; return x; }

                rhoPrev = rho;
            }

            // Не сошлось за maxIter — возвращаем лучшее приближение
            { BiCGSTABConverged = false; return HasFinite(x) ? x : null; }
        }

        /// <summary>v55.4 (реестр п.20): ILU(0)-факторизация CSR (IKJ, разреженность как у A).
        /// Возвращает false (fallback на Jacobi), если матрица вырождена для ILU.</summary>
        private static bool TryBuildILU0(int[] ia, int[] ja, double[] a, int n,
            out double[] lu, out int[] lja, out int[] lia, out double[] diagU)
        {
            lu = null; lja = null; lia = null; diagU = null;
            try
            {
                // отсортированные строки (по колонке) — для BinarySearch
                double[] sa = new double[a.Length];
                int[] sja = new int[ja.Length];
                for (int i = 0; i < n; i++)
                {
                    var pairs = new List<KeyValuePair<int, double>>();
                    for (int k = ia[i]; k < ia[i + 1]; k++) pairs.Add(new KeyValuePair<int, double>(ja[k], a[k]));
                    pairs.Sort((x2, y2) => x2.Key.CompareTo(y2.Key));
                    for (int k = ia[i]; k < ia[i + 1]; k++) { sja[k] = pairs[k - ia[i]].Key; sa[k] = pairs[k - ia[i]].Value; }
                }
                lu = sa; lja = sja; lia = ia;
                diagU = new double[n];
                for (int i = 0; i < n; i++)
                {
                    int kdiag = -1;
                    for (int k = lia[i]; k < lia[i + 1]; k++) if (lja[k] == i) { kdiag = k; break; }
                    if (kdiag < 0) return false; // нет диагонали — Jacobi
                    for (int k = lia[i]; k < kdiag; k++)
                    {
                        int j = lja[k];
                        if (Math.Abs(diagU[j]) < 1e-300) return false;
                        double lij = lu[k] / diagU[j];
                        if (double.IsNaN(lij) || double.IsInfinity(lij)) return false;
                        lu[k] = lij;
                        for (int m = lia[j]; m < lia[j + 1]; m++)
                        {
                            int jj = lja[m];
                            if (jj <= j) continue; // L-часть строки j уже учтена
                            int pos = Array.BinarySearch(lja, lia[i], lia[i + 1] - lia[i], jj);
                            if (pos >= 0) lu[pos] -= lij * lu[m]; // ILU(0): только существующие позиции
                        }
                    }
                    diagU[i] = lu[kdiag];
                    if (Math.Abs(diagU[i]) < 1e-30) return false;
                }
                return true;
            }
            catch { return false; }
        }

        /// <summary>v55.4 (реестр п.20): решение M·res = rhs через ILU(0) (Ly = rhs, Ux = y), M ≈ A.</summary>
        private static void SolveILU0(double[] rhs, double[] res, double[] lu, int[] ja, int[] ia, double[] diagU)
        {
            int n = diagU.Length;
            for (int i = 0; i < n; i++) // Ly = b (L с единичной диагональю)
            {
                double s = rhs[i];
                for (int k = ia[i]; k < ia[i + 1]; k++) { int j = ja[k]; if (j >= i) break; s -= lu[k] * res[j]; }
                res[i] = s;
            }
            for (int i = n - 1; i >= 0; i--) // Ux = y
            {
                double s = res[i];
                for (int k = ia[i]; k < ia[i + 1]; k++) { int j = ja[k]; if (j > i) s -= lu[k] * res[j]; }
                res[i] = s / diagU[i];
            }
        }

        private static bool HasFinite(double[] v)
        {
            for (int i = 0; i < v.Length; i++)
                if (double.IsNaN(v[i]) || double.IsInfinity(v[i])) return false;
            return true;
        }
    }
}
// ==============================================================================

// ==============================================================================

// ==============================================================================



