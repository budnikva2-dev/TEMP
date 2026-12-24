

// Фазовое равновесие: PT-flash, идеальная модель (P_sat/P) и Peng–Robinson EOS;
// fallback на идеальную модель при отсутствии Tc/Pc/омега, PreferPR из настроек.
// ============================================================================
using System;
using System.Collections.Generic;
using System.Linq;

namespace TechScheme
{
    public class FlashResult
    {
        public double Beta; public double[] Zmole; public double[] K; public double[] X; public double[] Y;
        public double Mvap; public double Mliq; public bool Converged; public double PBar; public double TC;
        public bool SinglePhase; public string PhaseNote = ""; public List<string> Warnings = new List<string>();
        public List<string> Names = new List<string>(); public string SourceName = ""; public double? FeedQ;
        public string Model = "Ideal";

        /// <summary>v55.3 (реестр п.67): глубокая копия для кэша FlashFor (вызывающие мутируют X/Y).</summary>
        public FlashResult CloneFlash() => new FlashResult
        {
            Beta = Beta,
            Zmole = (Zmole != null) ? (double[])Zmole.Clone() : null,
            K = (K != null) ? (double[])K.Clone() : null,
            X = (X != null) ? (double[])X.Clone() : null,
            Y = (Y != null) ? (double[])Y.Clone() : null,
            Mvap = Mvap, Mliq = Mliq, Converged = Converged, PBar = PBar, TC = TC,
            SinglePhase = SinglePhase, PhaseNote = PhaseNote,
            Warnings = new List<string>(Warnings), Names = new List<string>(Names),
            SourceName = SourceName, FeedQ = FeedQ, Model = Model
        };
    }

    public static class FlashEngine
    {
        /// <summary>Глобальный флаг «предпочитать PR EOS» — включается из настроек гидравлики (UsePR), ревью п.2.16.
        /// PR даёт плотность/вязкость по настоящей фазовой модели; при отсутствии данных — fallback на идеальную.</summary>
        public static bool PreferPR = false;

        /// <summary>Единая точка выбора модели флэша (ревью v13 пп.9, 12): PR при включённом PreferPR
        /// с fallback на идеальную модель при отсутствии критических параметров. Используется во ВСЕХ местах,
        /// где считается доля отгона (сепаратор, датчик PhaseFraction, свойства связи) — иначе β на экране
        /// и в потоке сепаратора расходились.</summary>
        // v55.3 (реестр п.67): кэш FlashFor — состав ячеек меняется медленно, а flash зовётся
        // на каждом узле/ребре каждый тик. Ключ — (состав, T, P) через PropertyCache.Key.
        // Хранится и возвращается КОПИЯ (CloneFlash) — вызывающие могут мутировать X/Y.
        private static readonly Dictionary<long, FlashResult> _flashCache = new Dictionary<long, FlashResult>();
        private static readonly LinkedList<long> _flashCacheLru = new LinkedList<long>();
        private static readonly Dictionary<long, LinkedListNode<long>> _flashCacheNode = new Dictionary<long, LinkedListNode<long>>();
        private const int FlashCacheLimit = 8192; // v55.17 (реестр п.97): LRU-ёмкость вместо 100000 (~200 МБ + stop-the-world)
        public static long FlashCacheHits;
        public static long FlashCacheMisses;
        /// <summary>v55.17 (реестр п.97): текущее число записей кэша — для эталона LRU.</summary>
        public static int FlashCacheCount { get { lock (_flashCache) return _flashCache.Count; } }

        /// <summary>v55.15 (реестр п.92): полная очистка flash-кэша — вызывается при замене
        /// библиотеки компонентов: правка Tc/Pc/ω в библиотеке не должна возвращать старые
        /// флеш-результаты (ключ не включает версию библиотеки). Счётчики сбрасываются —
        /// проверяемо в эталоне.</summary>
        public static void ClearFlashCache()
        {
            lock (_flashCache) { _flashCache.Clear(); _flashCacheLru.Clear(); _flashCacheNode.Clear(); }
            FlashCacheHits = 0;
            FlashCacheMisses = 0;
        }

        /// <summary>v70 (реестр п.27, B8): флаг PR можно передать ЯВНО (usePR) — горячий путь
        /// тика берёт его из HydraulicSettings.UsePR (снапшот настроек тика), вне тика (UI) —
        /// дефолт null → статическая FlashEngine.PreferPR (совместимость). Статика во время
        /// тика не мутируется и в тике не читается напрямую — основа будущей многопоточности.</summary>
        public static FlashResult FlashFor(double[] moleFractions, double pBar, double tC, bool? usePR = null)
        {
            bool usePR70 = usePR ?? PreferPR;
            long key = PropertyCache.Key(moleFractions, tC, pBar, usePR70);
            lock (_flashCache)
            {
                if (_flashCacheNode.TryGetValue(key, out var nodeHit97)) { _flashCacheLru.Remove(nodeHit97); _flashCacheLru.AddLast(nodeHit97); } // v55.17 (п.97): touch LRU
                if (_flashCache.TryGetValue(key, out var hit)) { FlashCacheHits++; return hit.CloneFlash(); }
            }
            FlashCacheMisses++;
            var r = FlashForCore(moleFractions, pBar, tC, usePR70);
            lock (_flashCache)
            {
                // v55.17 (реестр п.97): LRU-вытеснение по одному (самая старая запись) — вместо
                // полной очистки «stop the world» при 100000 записях (~200 МБ).
                if (_flashCacheNode.TryGetValue(key, out var oldNode97)) { _flashCacheLru.Remove(oldNode97); _flashCacheNode.Remove(key); _flashCache.Remove(key); }
                while (_flashCache.Count >= FlashCacheLimit && _flashCacheLru.Count > 0)
                {
                    var oldest97 = _flashCacheLru.First;
                    _flashCacheLru.RemoveFirst();
                    if (oldest97 != null) { _flashCacheNode.Remove(oldest97.Value); _flashCache.Remove(oldest97.Value); }
                }
                _flashCache[key] = r.CloneFlash();
                _flashCacheNode[key] = _flashCacheLru.AddLast(key);
            }
            return r;
        }

        /// <summary>v55.4 (реестр п.73): flash УВ-подсистемы (инерты исключены) по ПАРЦИАЛЬНОМУ
        /// давлению. При PreferPR — PR EOS по подсистеме (инерты не участвуют в K); иначе —
        /// идеальная модель. Fallback на идеальную, если у УВ нет критических параметров.</summary>
        public static FlashResult FlashUvSubsystem(double[] zUv, double pUv, double tC, bool? usePR = null)
        {
            bool usePR70 = usePR ?? PreferPR; // v70 (п.27): контекстный флаг, дефолт — статика (совместимость)
            if (!usePR70) return FromMoleFractions(zUv, pUv, tC);
            var pr = CalculatePR(zUv, CompositionBasis.MolePercent, pUv, tC);
            return pr ?? FromMoleFractions(zUv, pUv, tC);
        }

        private static FlashResult FlashForCore(double[] moleFractions, double pBar, double tC, bool usePR)
        {
            return usePR
                ? (CalculatePR(moleFractions, CompositionBasis.MolePercent, pBar, tC) ?? FromMoleFractions(moleFractions, pBar, tC))
                : FromMoleFractions(moleFractions, pBar, tC);
        }

        public static FlashResult Calculate(SceneObject feed, double pBar, double tC, double tolerance = 1e-9, int maxIter = 100)
        {
            double[] frac = new double[ComponentLibrary.MaxComponents];
            for (int i = 0; i < ComponentLibrary.MaxComponents; i++) frac[i] = (i < feed.Composition.Count) ? feed.Composition[i] : 0;
            return Calculate(frac, feed.CompBasis, pBar, tC, tolerance, maxIter, feed.Name);
        }

        public static FlashResult FromMoleFractions(double[] moleFractions, double pBar, double tC, double tolerance = 1e-9, int maxIter = 100, string sourceName = "")
        {
            double s = moleFractions.Sum();
            var z = (s > 1e-12) ? moleFractions.Select(v => v / s).ToArray() : (double[])moleFractions.Clone();
            double[] k = new double[z.Length];
            bool anyExtr = false, anyNoData = false;

            for (int i = 0; i < z.Length; i++)
            {
                bool extr = false, noData = false;
                double psatMPa = (i < ComponentLibrary.Items.Count) ? ComponentLibrary.Items[i].SaturationPressure(tC, out extr, out noData) : 0.101325;
                if (noData) { anyNoData = true; k[i] = 1.0; }
                else { if (extr) anyExtr = true; k[i] = psatMPa / (pBar / 10.0); }
            }

            var fr = CalculateWithK(z, k);
            fr.SourceName = sourceName; fr.PBar = pBar; fr.TC = tC; fr.Model = "Ideal";
            if (anyNoData) fr.Warnings.Add("У некоторых компонентов нет валидных точек P_sat — K принят нейтральным.");
            else if (anyExtr) fr.Warnings.Add("P_sat некоторых компонентов экстраполировано за пределы точек — результаты оценочные.");
            return fr;
        }

        public static FlashResult Calculate(double[] fractions10, CompositionBasis basis, double pBar, double tC, double tolerance = 1e-9, int maxIter = 100, string sourceName = "")
        {
            var res = new FlashResult { PBar = pBar, TC = tC, SourceName = sourceName, Model = "Ideal" };
            if (pBar <= 0) { res.Warnings.Add("Давление должно быть положительным."); return res; }
            if (tC < -273.15 || tC > 800) { res.Warnings.Add("Температура вне разумного диапазона (−273…800 °C)."); return res; }

            double sumFrac = fractions10.Sum();
            if (sumFrac <= 1e-9) { res.Warnings.Add("Состав не задан (сумма долей = 0)."); return res; }
            if (Math.Abs(sumFrac - 100.0) > 1e-3) res.Warnings.Add($"Сумма долей {sumFrac:0.##}% ≠ 100% — нормировано.");

            int nSlots = ComponentLibrary.MaxComponents;
            double[] z = new double[nSlots];
            int nMole = 0;
            for (int i = 0; i < fractions10.Length && i < nSlots; i++)
            {
                double w = Math.Max(0, fractions10[i]); if (w <= 0) { z[i] = 0; continue; }
                if (basis == CompositionBasis.MassPercent)
                {
                    double m = (i < ComponentLibrary.Items.Count) ? ComponentLibrary.Items[i].MolarMass : 0;
                    if (m <= 0) { res.Warnings.Add($"Компонент «{ComponentLibrary.NameAt(i)}» без молекулярной массы пропущен."); continue; }
                    z[i] = w / m;
                }
                else z[i] = w;
                nMole++;
            }
            double zSum = z.Sum();
            if (zSum <= 1e-12 || nMole == 0) { res.Warnings.Add("Ни один компонент не пригоден для расчёта."); return res; }
            for (int i = 0; i < z.Length; i++) z[i] /= zSum;

            double[] k = new double[z.Length];
            bool anyExtr = false, anyNoData = false;
            for (int i = 0; i < z.Length; i++)
            {
                if (z[i] <= 0) { k[i] = 1.0; continue; }
                bool extr = false, noData = false;
                double psatMPa = (i < ComponentLibrary.Items.Count) ? ComponentLibrary.Items[i].SaturationPressure(tC, out extr, out noData) : 0.101325;
                if (noData) { anyNoData = true; k[i] = 1.0; continue; }
                if (extr) anyExtr = true;
                k[i] = psatMPa / (pBar / 10.0);
            }
            if (anyNoData) res.Warnings.Add("У некоторых компонентов нет валидных точек P_sat — K принят нейтральным.");
            else if (anyExtr) res.Warnings.Add("P_sat некоторых компонентов экстраполировано за пределы библиотеки.");

            var fr = CalculateWithK(z, k);
            res.Beta = fr.Beta; res.K = fr.K; res.X = fr.X; res.Y = fr.Y; res.Zmole = z;
            res.Mvap = fr.Mvap; res.Mliq = fr.Mliq; res.Converged = fr.Converged; res.SinglePhase = fr.SinglePhase;
            res.PhaseNote = fr.PhaseNote; res.Warnings.AddRange(fr.Warnings);

            for (int i = 0; i < z.Length; i++) if (z[i] > 0) res.Names.Add(ComponentLibrary.NameAt(i));
            return res;
        }

        /// <summary>
        /// Флеш при заданных K. β из уравнения Рахфорда-Райса:
        /// f(β) = Σ z(K-1)/(1+β(K-1)) — гладкая, монотонно убывающая на (0,1).
        /// Решение: Ньютон с аналитической производной f'(β) = -Σ z(K-1)²/(1+β(K-1))²
        /// и брэккетингом по знаку f (монотонность гарантирует сходимость).
        /// Было: бисекция до 100 итераций; стало: 5-8 итераций.
        /// </summary>
        public static FlashResult CalculateWithK(double[] z, double[] k) // v39 (ревью 10): мёртвый dummy удалён
        {
            var res = new FlashResult { K = (double[])k.Clone() };
            int n = Math.Min(z.Length, k.Length);
            if (n == 0) { res.Converged = false; return res; }

            double zSum = z.Take(n).Sum();
            if (zSum <= 1e-12) { res.Warnings.Add("Состав пуст."); return res; }
            var zz = z.Take(n).Select(v => v / zSum).ToArray();

            // Ограничение K — защита делителя Рахфорда от нуля при экстремальных K
            for (int i = 0; i < n; i++)
            {
                if (k[i] < 1e-8) k[i] = 1e-8;
                if (k[i] > 1e8) k[i] = 1e8;
            }

            bool allLeq1 = k.Take(n).All(v => v <= 1.0 + 1e-12);
            bool allGeq1 = k.Take(n).All(v => v >= 1.0 - 1e-12);

            double beta;
            if (allGeq1 && zz.Any(v => v > 0)) { beta = 1.0; res.PhaseNote = "паровая фаза (все K ≥ 1)"; }
            else if (allLeq1) { beta = 0.0; res.PhaseNote = "жидкая фаза (все K ≤ 1)"; }
            else
            {
                Func<double, double> F = b => { double s2 = 0; for (int i = 0; i < n; i++) s2 += zz[i] * (k[i] - 1.0) / (1.0 + b * (k[i] - 1.0)); return s2; };
                double lo = 0, hi = 1; double flo = F(lo), fhi = F(hi);
                if (flo <= 0) beta = 0;
                else if (fhi >= 0) beta = 1;
                else
                {
                    beta = flo / (flo - fhi); 
                    if (!(beta > 0 && beta < 1)) beta = 0.5;
                    for (int it = 0; it < 60; it++)
                    {
                        double f = F(beta);
                        if (Math.Abs(f) < 1e-13) break;
                        // Брэккетинг по знаку: f убывает, корень правее при f>0
                        if (f > 0) lo = beta; else hi = beta;
                        // Аналитическая производная
                        double fp = 0;
                        for (int i2 = 0; i2 < n; i2++)
                        {
                            double d = k[i2] - 1.0;
                            double denom = 1.0 + beta * d;
                            fp -= zz[i2] * d * d / Math.Max(1e-300, denom * denom);
                        }
                        double xNew = beta - f / (Math.Abs(fp) < 1e-300 ? -1e-300 : fp);
                        if (!(xNew > lo && xNew < hi))
                            xNew = 0.5 * (lo + hi); 
                        if (Math.Abs(xNew - beta) < 1e-14) { beta = xNew; break; }
                        beta = xNew;
                    }
                }
                res.Converged = true;
            }

            res.Beta = beta;
            if (!res.Converged) res.Converged = true;

            var x2 = new double[n]; var y2 = new double[n];
            for (int i = 0; i < n; i++)
            {
                double denom = 1.0 + beta * (k[i] - 1.0);
                x2[i] = zz[i] / Math.Max(1e-12, denom); y2[i] = k[i] * zz[i] / Math.Max(1e-12, denom);
            }
            double sx = x2.Sum(), sy = y2.Sum();
            if (sx > 1e-12) for (int i = 0; i < n; i++) x2[i] /= sx;
            if (sy > 1e-12) for (int i = 0; i < n; i++) y2[i] /= sy;

            res.X = x2; res.Y = y2; res.Zmole = zz; res.Beta = beta;

            double mv = 0, ml = 0;
            for (int i = 0; i < n; i++) { double m = (i < ComponentLibrary.Items.Count) ? ComponentLibrary.Items[i].MolarMass : 100; mv += y2[i] * m; ml += x2[i] * m; }
            res.Mvap = mv; res.Mliq = ml;

            if (beta < 0.001) res.Warnings.Add("β < 0.001 — практически однофазная жидкость.");
            if (beta > 0.999) res.Warnings.Add("β > 0.999 — практически однофазный пар.");
            return res;
        }
        // ====================================================================================

        // === PR EOS =========================================================================
        /// <summary>
        /// Расчёт фазового равновесия по Peng-Robinson (1976).
        /// Метод: SS (successive substitution) с Рахфордом-Райсом, затем канонический Wegstein
        /// по ln K: s = Δg/Δx, q = s/(s−1), кламп q∈[0,1] — стабилизированный вариант (v39).
        /// Корни кубического уравнения выбираются РАЗДЕЛЬНО: для жидкой фазы — минимальный
        /// действительный корень, для паровой — максимальный (раньше использовалась одна
        /// эвристика Z>0.3 для обеих фаз — методическая ошибка при высоких давлениях).
        /// Если у какого-либо компонента нет Tc/Pc/ω — возвращает null (fallback на идеальную модель).
        /// </summary>
        public static FlashResult CalculatePR(double[] fractions10, CompositionBasis basis, double pBar, double tC,
            double tolerance = 1e-9, int maxIter = 100, string sourceName = "")
        {
            var res = new FlashResult { PBar = pBar, TC = tC, SourceName = sourceName, Model = "PR" };
            if (pBar <= 0) { res.Warnings.Add("Давление должно быть положительным."); return null; }
            if (tC < -273.15 || tC > 800) { res.Warnings.Add("Температура вне разумного диапазона."); return null; }

            double sumFrac = fractions10.Sum();
            if (sumFrac <= 1e-9) { res.Warnings.Add("Состав не задан."); return null; }

            int n = fractions10.Length;
            double[] z = new double[n];
            for (int i = 0; i < n; i++)
            {
                double w = Math.Max(0, fractions10[i]); if (w <= 0) { z[i] = 0; continue; }
                if (basis == CompositionBasis.MassPercent)
                {
                    double m = (i < ComponentLibrary.Items.Count) ? ComponentLibrary.Items[i].MolarMass : 0;
                    if (m <= 0) { z[i] = 0; continue; }
                    z[i] = w / m;
                }
                else z[i] = w;
            }
            double zSum = z.Sum();
            if (zSum <= 1e-12) { res.Warnings.Add("Ни один компонент не пригоден."); return null; }
            for (int i = 0; i < n; i++) z[i] /= zSum;

            var missing = new List<string>();
            for (int i = 0; i < n; i++)
                if (z[i] > 1e-12 && (i >= ComponentLibrary.Items.Count || !ComponentLibrary.Items[i].HasPRData))
                    missing.Add(ComponentLibrary.NameAt(i));
            if (missing.Count > 0)
            {
                res.Warnings.Add("PR EOS: нет критических параметров для " + string.Join(", ", missing) + " — используйте идеальную модель.");
                return null;
            }

            // Начальное приближение K: идеальная модель (P_sat/P)
            double[] k = new double[n];
            for (int i = 0; i < n; i++)
            {
                if (z[i] <= 0) { k[i] = 1.0; continue; }
                bool extr = false, noData = false;
                double psatMPa = ComponentLibrary.Items[i].SaturationPressure(tC, out extr, out noData);
                k[i] = noData ? 1.0 : psatMPa / (pBar / 10.0);
                if (k[i] < 1e-6) k[i] = 1e-6;
                if (k[i] > 1e6) k[i] = 1e6;
            }

            const int WEG_FROM = 4;             
            double beta = 0.5;
            bool converged = false;
            double maxDelta = 0;
            double[] prevX = null;              
            double[] prevG = null;              
            int iterUsed = 0;

            for (int iter = 0; iter < maxIter; iter++)
            {
                iterUsed = iter + 1;
                var current = CalculateWithK(z, k);
                if (current.Zmole == null) return null;
                beta = current.Beta;

                var x = new double[n]; var y = new double[n];
                for (int i = 0; i < n; i++)
                {
                    x[i] = Math.Max(1e-15, current.X[i]);
                    y[i] = Math.Max(1e-15, current.Y[i]);
                }

                var phiL = PR_FugacityCoefficients(x, tC + 273.15, pBar, useVaporRoot: false);
                var phiV = PR_FugacityCoefficients(y, tC + 273.15, pBar, useVaporRoot: true);
                if (phiL == null || phiV == null) { res.Warnings.Add("PR EOS: не удалось рассчитать коэффициенты летучести."); return null; }

                var xn = new double[n]; var gn = new double[n];
                maxDelta = 0;
                for (int i = 0; i < n; i++)
                {
                    xn[i] = Math.Log(Math.Max(1e-15, k[i]));
                    if (z[i] <= 1e-12) { gn[i] = xn[i]; continue; }
                    gn[i] = Math.Log(Math.Max(1e-15, phiL[i]) / Math.Max(1e-15, phiV[i]));
                    maxDelta = Math.Max(maxDelta, Math.Abs(gn[i] - xn[i]));
                }

                if (maxDelta < Math.Max(tolerance, 1e-6)) { converged = true; break; }

                for (int i = 0; i < n; i++)
                {
                    if (z[i] <= 1e-12) { k[i] = Math.Exp(gn[i]); continue; }
                    if (iter < WEG_FROM || prevX == null)
                    {
                        k[i] = Math.Exp(gn[i]); 
                    }
                    else
                    {
                        // v39 (ревью 5): канонический Wegstein — s = Δg/Δx; q = s/(s−1);
                        // x_{n+1} = q·x_n + (1−q)·g(x_n). Прежняя форма q = f_n/(f_n−f_{n−1})
                        // эквивалентна классике только при x_n−x_{n−1} = −(g(x_n)−x_n) —
                        // ускорение было слабее заявленного.
                        double dg = gn[i] - prevG[i];
                        double dx = xn[i] - prevX[i];
                        double s = Math.Abs(dx) < 1e-300 ? 1.0 : dg / dx;
                        double q = Math.Abs(s - 1.0) < 1e-12 ? 1.0 : s / (s - 1.0);
                        if (q < 0) q = 0; if (q > 1) q = 1; // стабилизированный Wegstein — ускорение только при q∈[0,1]
                        double xNext = q * xn[i] + (1.0 - q) * gn[i];
                        k[i] = Math.Exp(xNext);
                    }
                }
                // Запоминаем пару (x_t, g_t) для следующей Wegstein-итерации
                if (prevX == null) { prevX = new double[n]; prevG = new double[n]; }
                for (int i = 0; i < n; i++) { prevX[i] = xn[i]; prevG[i] = gn[i]; }
            }

            var finalResult = CalculateWithK(z, k);
            finalResult.Model = "PR";
            finalResult.PBar = pBar;
            finalResult.TC = tC;
            finalResult.SourceName = sourceName;
            finalResult.Converged = converged;
            if (!converged) finalResult.Warnings.Add($"PR EOS: не сошлось за {iterUsed} итераций (последняя Δln K = {maxDelta:0.0E+00}).");
            else finalResult.Warnings.Add("PR EOS: расчёт сошёлся.");

            for (int i = 0; i < n; i++) if (z[i] > 0) finalResult.Names.Add(ComponentLibrary.NameAt(i));
            return finalResult;
        }

        /// <summary>
        /// Коэффициенты летучести смеси по Peng-Robinson.
        /// z — мольные доли (нормированные), T [K], P [bar].
        /// useVaporRoot: true — берём максимальный действительный корень Z (паровая фаза),
        /// false — минимальный (жидкая). Если действительных корней с Z>B один —
        /// используем его для обеих фаз (близость к критической точке).
        /// Возвращает массив φ_i или null, если корней нет.
        /// </summary>
        private static double[] PR_FugacityCoefficients(double[] z, double T, double P_bar, bool useVaporRoot)
        {
            int n = Math.Min(z.Length, ComponentLibrary.Items.Count);
            const double R = 8.314;
            double P = P_bar * 1e5;

            for (int i = 0; i < n; i++)
                if (z[i] > 1e-12 && !ComponentLibrary.Items[i].HasPRData) return null;

            double aMix = 0, bMix = 0;
            for (int i = 0; i < n; i++)
            {
                if (z[i] <= 0) continue;
                var ci = ComponentLibrary.Items[i];
                bMix += z[i] * ci.PR_B();
                for (int j = 0; j < n; j++)
                {
                    if (z[j] <= 0) continue;
                    var cj = ComponentLibrary.Items[j];
                    aMix += z[i] * z[j] * Math.Sqrt(ci.PR_A(T) * cj.PR_A(T));
                }
            }

            if (bMix <= 0 || aMix <= 0) return null;

            double A = aMix * P / (R * R * T * T);
            double B = bMix * P / (R * T);
            var coeffs = new double[] { 1.0, -(1.0 - B), (A - 3.0 * B * B - 2.0 * B), -(A * B - B * B - B * B * B) };

            // Все действительные корни с Z > B, по возрастанию
            var roots = CubicRootsFiltered(coeffs, B);
            if (roots.Count == 0) return null;
            double Z = useVaporRoot ? roots[roots.Count - 1] : roots[0];

            double[] lnPhi = new double[n];
            for (int i = 0; i < n; i++)
            {
                if (z[i] <= 1e-12) { lnPhi[i] = 0; continue; }
                var ci = ComponentLibrary.Items[i];
                double bi_B = ci.PR_B() / bMix;
                double aSum = 0;
                for (int j = 0; j < n; j++)
                {
                    if (z[j] <= 0) continue;
                    aSum += z[j] * Math.Sqrt(ci.PR_A(T) * ComponentLibrary.Items[j].PR_A(T));
                }
                double term1 = bi_B * (Z - 1.0);
                double term2 = -Math.Log(Z - B);
                double term3 = (A / (2.0 * Math.Sqrt(2.0) * B)) * (2.0 * aSum / aMix - bi_B);
                double term4 = Math.Log((Z + (1.0 + Math.Sqrt(2.0)) * B) / (Z + (1.0 - Math.Sqrt(2.0)) * B));
                lnPhi[i] = term1 + term2 + term3 * term4;
            }

            var phi = new double[n];
            for (int i = 0; i < n; i++) phi[i] = Math.Exp(lnPhi[i]);
            return phi;
        }

        /// <summary>Все действительные корни кубического уравнения с Z > B, по возрастанию.</summary>
        private static List<double> CubicRootsFiltered(double[] c, double Bmin)
        {
            double a = c[1], b = c[2], d = c[3];
            double p = b - a * a / 3.0;
            double q = 2.0 * a * a * a / 27.0 - a * b / 3.0 + d;
            double disc = q * q / 4.0 + p * p * p / 27.0;
            var result = new List<double>();
            if (disc > 0)
            {
                double sqrtDisc = Math.Sqrt(disc);
                double u = CbrtHelper.Cbrt(-q / 2.0 + sqrtDisc);
                double v = CbrtHelper.Cbrt(-q / 2.0 - sqrtDisc);
                double r1 = u + v - a / 3.0;
                if (r1 > Bmin) result.Add(r1);
            }
            else
            {
                double r = Math.Sqrt(-p * p * p / 27.0);
                double phi = Math.Acos(Math.Max(-1, Math.Min(1, -q / (2.0 * r))));
                for (int k = 0; k < 3; k++)
                {
                    double rk = 2.0 * CbrtHelper.Cbrt(r) * Math.Cos((phi + 2.0 * Math.PI * k) / 3.0) - a / 3.0;
                    if (rk > Bmin) result.Add(rk);
                }
                result.Sort();
                // Дедупликация почти равных корней (двойной корень в краевых областях)
                for (int i = result.Count - 1; i > 0; i--)
                    if (Math.Abs(result[i] - result[i - 1]) < 1e-9) result.RemoveAt(i);
            }
            return result;
        }
        // ====================================================================================
    }
    
    internal static class CbrtHelper
    {
        public static double Cbrt(double x) => x >= 0 ? Math.Pow(x, 1.0 / 3.0) : -Math.Pow(-x, 1.0 / 3.0);
    }
}
// ==============================================================================



