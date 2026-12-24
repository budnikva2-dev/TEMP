

// Модель арматуры: типы (задвижка, вентиль, затвор, шаровой, игла), положение, утечка;
// ArmatureTree — арматура на соединении; HasClosedFitting — физическое закрытие (v21-B4).
// ============================================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace TechScheme
{
    public enum ArmatureType { Gate = 0, Globe = 1, Butterfly = 2, Ball = 3, Needle = 4 }

    public class ArmatureFitting
    {
        private static int _counter = 0;
        public string Name { get; set; } = "";
        public ArmatureType Type { get; set; } = ArmatureType.Gate;
        public double Zeta { get; set; } = 0.2;

        // ПАКЕТ 64, Блок 3.1 (санкция doc1, требование владельца дословно): арматуры по
        // умолчанию ЗАКРЫТЫ при построении новой схемы. Дефолт класса был 1.0 (открыто);
        // создание в редакторе уже закрытое с v58.9.70 (Дима Оформление-1) — класс теперь
        // согласован с ним. NormalizeBranches/Clone/редактор копируют ЯВНЫЕ значения —
        // сохранённые сцены с прописанным Open не меняются; дефолт срабатывает только при
        // создании нового фитинга и при JSON без поля Open.
        public double Open { get; set; } = 0.0;
        public double ActualOpen { get; set; } = 0.0;

        /// <summary>Скорость привода: доля открытия в секунду (симуляция). 0.2 = полный ход за 5 с.</summary>
        // v55.1 (реестр п.69): скорость привода — в настройках гидравлики (по умолчанию 0.2/с)
        public static double ActuatorRatePerSec = 0.2;

        /// <summary>v55.3 (реестр п.83): кривая открытия крана. Square — Q ∝ k (ζ ∝ 1/k²) — прежнее;
        /// Linear — Q ∝ √k (ζ ∝ 1/k); EqualPercent — Q ∝ R^(k−1), R=50 (ζ ∝ R^(2(1−k))).
        /// Дефолт Square — прежняя физика, эталоны не меняются.</summary>
        public enum ValveCurveMode { Square, Linear, EqualPercent }
        public static ValveCurveMode ValveCurve = ValveCurveMode.Square;

        /// <summary>v55.3 (реестр п.83): ζ фитинга по выбранной кривой открытия.</summary>
        public static double ZetaEffOf(ArmatureFitting f)
        {
            // v88 (КП2.1-Э2): единый критерий закрытия — IsEffectivelyClosed (Q-фракция < 2 %,
            // решение владельца v79, Р.2). Раньше при Square k=0.01 (Q-фракция 1 % = «закрыто»
            // по критерию) метод возвращал ζ/k² = 10000ζ — рассинхрон с IsEffectivelyClosed,
            // графикой и диагностикой связи; при ζ < 1e7 ветвь оставалась «открытой» в решателе.
            if (f == null) return ArmatureConstants.ClosedZeta;
            if (IsEffectivelyClosed(f)) return ArmatureConstants.ClosedZeta;
            // v88 (КП2.1-Э3): повреждённое ζ (NaN/Inf/≤ 0) — «закрыто», NaN не доходит до матрицы.
            if (double.IsNaN(f.Zeta) || double.IsInfinity(f.Zeta) || f.Zeta <= 0)
                return ArmatureConstants.ClosedZeta;
            double k = Math.Max(ArmatureConstants.ClosedOpenThreshold, Math.Min(1.0, f.ActualOpen));
            if (k <= ArmatureConstants.ClosedOpenThreshold) return ArmatureConstants.ClosedZeta;
            switch (ValveCurve)
            {
                case ValveCurveMode.Linear: return f.Zeta / k;
                case ValveCurveMode.EqualPercent: return f.Zeta * Math.Pow(ArmatureConstants.EqualPercentR, 2.0 * (1.0 - k));
                default: return f.Zeta / (k * k); // Square — прежняя физика
            }
        }

        /// <summary>v55.3 (реестр п.83): «закрыто» по ДОЛЕ РАСХОДА (Q-фракция < 2 %), а не по
        /// формальному порогу открытия: при квадратной кривой 5 % крана даёт 5 % расхода —
        /// это НЕ «закрыто» (в логе Димы Q=884 м³/ч при 5 % — физика кривой, не баг решателя).
        /// v79 (решение владельца 21:32 15.11 по ревью Р.2): критерий ОСТАВЛЕН. EqualPercent:
        /// 50^(k−1) ≥ 0.02 при любом k > 0 — прямое следствие R=50 (при 2 % открытия Q ≈ 2.2 %);
        /// «закрыт» — только при k ≤ 0.001. Это физика кривой R=50, не дефект.</summary>
        public static bool IsEffectivelyClosed(ArmatureFitting f)
        {
            // v91 (ревью, Н.6): семантика повреждений РАЗДЕЛЕНА и задокументирована —
            // null = ОТСУТСТВУЮЩИЙ фитинг («открыто»; NormalizeBranches фильтрует null при
            // загрузке, ветвь из одних null = открытый путь — легитимно по Э1);
            // NaN/Inf = ПОВРЕЖДЕНО («закрыто», консервативный фейл ниже) — оба пути явные.
            if (f == null) return false;
            double k = f.ActualOpen;
            // v88 (КП2.1-Э3): NaN/Inf в ActualOpen — повреждённое значение (JSON/расчёт):
            // консервативный фейл — «закрыто», чтобы NaN не дошёл до матрицы решателя
            // (Math.Max/Min пропускает NaN, сравнения с NaN — false).
            if (double.IsNaN(k) || double.IsInfinity(k)) return true;
            if (k <= ArmatureConstants.ClosedOpenThreshold) return true;
            double qFrac = ValveCurve == ValveCurveMode.Square ? k
                         : (ValveCurve == ValveCurveMode.Linear ? Math.Sqrt(Math.Max(0.0, k)) : Math.Pow(ArmatureConstants.EqualPercentR, k - 1.0));
            return qFrac < ArmatureConstants.ClosedQFraction;
        }

        public double ZetaEff
        {
            get
            {
                // v79 (ревью Р.1, Р.2): единый источник истины — ZetaEffOf (кривая крана).
                // Раньше свойство ВСЕГДА считало Square — рассинхрон с методом (спящий баг:
                // вызовов свойства не было). Порог закрытия и кривые НЕ меняются — решение
                // владельца 21:32 15.11 по Р.2: критерий «Q < 2 %» и физика R=50 оставлены.
                return ZetaEffOf(this);
            }
        }

        public static double DefaultZetaFor(ArmatureType t)
        {
            switch (t)
            {
                case ArmatureType.Gate: return 0.2;
                case ArmatureType.Globe: return 5.0;
                case ArmatureType.Butterfly: return 1.5;
                case ArmatureType.Ball: return 0.3;
                case ArmatureType.Needle: return 8.0;
                default: return 1.0;
            }
        }

        public static string TypeTitle(ArmatureType t)
        {
            switch (t)
            {
                case ArmatureType.Gate: return "Задвижка";
                case ArmatureType.Globe: return "Вентиль";
                case ArmatureType.Butterfly: return "Затвор";
                case ArmatureType.Ball: return "Шаровой";
                case ArmatureType.Needle: return "Игла";
                default: return t.ToString();
            }
        }

        public static Color GetTypeColor(ArmatureType t)
        {
            switch (t)
            {
                case ArmatureType.Gate: return Color.FromArgb(70, 130, 180);
                case ArmatureType.Globe: return Color.FromArgb(255, 127, 80);
                case ArmatureType.Butterfly: return Color.FromArgb(60, 179, 113);
                case ArmatureType.Ball: return Color.FromArgb(255, 215, 0);
                case ArmatureType.Needle: return Color.FromArgb(147, 112, 219);
                default: return Color.Gray;
            }
        }

        public static string NextName() { _counter++; return "Арматура-" + _counter; }

        public static void SyncCounters(IEnumerable<ArmatureBranch> branches)
        {
            _counter = 0;
            foreach (var b in branches ?? Enumerable.Empty<ArmatureBranch>())
            {
                if (b == null || b.Fittings == null) continue;
                foreach (var f in b.Fittings)
                {
                    if (f == null || string.IsNullOrEmpty(f.Name)) continue;
                    const string prefix = "Арматура-";
                    int n;
                    if (f.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                        int.TryParse(f.Name.Substring(prefix.Length), out n) && n > _counter)
                        _counter = n;
                }
            }
        }

        public ArmatureFitting Clone()
        {
            return new ArmatureFitting
            {
                Name = this.Name,
                Type = this.Type,
                Zeta = this.Zeta,
                Open = this.Open,
                ActualOpen = this.ActualOpen
            };
        }
    }

    public class ArmatureBranch
    {
        public const int MaxFittingsPerBranch = 8;
        public const int MaxBranchesPerNode = 4;
        public const int MaxBranchesTotal = 12;
        public int Id { get; set; }
        public int FromNode { get; set; }
        public int ToNode { get; set; }
        public List<ArmatureFitting> Fittings { get; set; } = new List<ArmatureFitting>();

        public ArmatureBranch Clone()
        {
            return new ArmatureBranch
            {
                Id = this.Id,
                FromNode = this.FromNode,
                ToNode = this.ToNode,
                // Null-safety (ревью v17 У1.2) — как в SceneConnection.Clone
                Fittings = this.Fittings?.Where(f => f != null).Select(f => f.Clone()).ToList() ?? new List<ArmatureFitting>()
            };
        }
    }

    /// <summary>v81 (ревью Р.16): магические числа арматуры — единый источник с doc-comment.
    /// Значения НЕ менялись — вынесены литералы v78/v55 (контракт фиксируют эталоны).</summary>
    public static class ArmatureConstants
    {
        /// <summary>«Бесконечное» эквивалентное сопротивление закрытой ветви, ζ.</summary>
        public const double ClosedZeta = 1e12;
        /// <summary>Порог ζ-эффективности, выше которого кран считается закрытым (ZetaEffOf/EquivalentZeta).</summary>
        public const double ClosedZetaThreshold = 1e11;
        /// <summary>Шунт утечки (проводимость) в матричном решателе арматурной сети.</summary>
        public const double SolverLeak = 1e-6;
        /// <summary>Порог открытия, ниже которого кран физически закрыт (любая кривая).</summary>
        public const double ClosedOpenThreshold = 0.001;
        /// <summary>Порог доли расхода «закрыто» (Q-фракция) — реестр п.83, решение владельца 21:32 15.11.</summary>
        public const double ClosedQFraction = 0.02;
        /// <summary>Диапазон равнопроцентной кривой R (EqualPercent).</summary>
        public const double EqualPercentR = 50.0;
        /// <summary>Сумма ζ открытой ветви ниже порога — связь «без сопротивления» (0.0).</summary>
        public const double ZeroZetaThreshold = 1e-9;
        /// <summary>Эпсилон ведущего элемента при факторизации матрицы арматуры.</summary>
        public const double SolverPivotEpsilon = 1e-15;
        /// <summary>Предел числа узлов матричного решателя арматуры (кламп v38; узлы выше — предупреждение).</summary>
        public const int MaxSolverNodes = 1000;
    }

    public static class ArmatureTree
    {
        public static int OutgoingCount(List<ArmatureBranch> branches, int nodeId)
        {
            if (branches == null) return 0;
            return branches.Count(b => b != null && b.FromNode == nodeId);
        }

        public static ArmatureBranch AddBranch(List<ArmatureBranch> branches, int fromNode)
        {
            // v80 (ревью Р.11): вызов с null раньше добавлял ветвь в ЛОКАЛЬНЫЙ список — ветвь
            // терялась. Вызовы (ArmatureEditorForm — кнопка «Добавить ветвь») всегда с _working;
            // null теперь — явная ошибка.
            if (branches == null) throw new ArgumentNullException(nameof(branches));
            if (branches.Count >= ArmatureBranch.MaxBranchesTotal) return null;
            if (OutgoingCount(branches, fromNode) >= ArmatureBranch.MaxBranchesPerNode) return null;
            int maxId = branches.Where(b => b != null).Select(b => b.Id).DefaultIfEmpty(0).Max();
            var b = new ArmatureBranch { Id = maxId + 1, FromNode = fromNode, ToNode = 1 };
            branches.Add(b);
            return b;
        }

        public static int TotalFittings(List<ArmatureBranch> branches)
        {
            if (branches == null) return 0;
            return branches.Where(b => b != null && b.Fittings != null).Sum(b => b.Fittings.Count);
        }

        /// <summary>Есть ли на дереве арматуры хотя бы один ФАКТИЧЕСКИ закрытый фитинг
        /// (ActualOpen ≤ 0.001 — то же условие, что даёт ZetaEff = 1e12 в EquivalentZeta).
        /// Ревью v21-B4: порог разрыва графа «R > 1e8» зависел от диаметра (R = 8·ζ·ρ/π²d⁴):
        /// у иглы ζ=8 при d=0.05 м R = 1.0e9 уже в ОТКРЫТОМ состоянии, а у вентиля ζ=5 при k=0.3
        /// R = 1.8e8 — «закрытие» наступало на полуприкрытых клапанах. Флаг не зависит от d и ρ.</summary>
        public static bool HasClosedFitting(List<ArmatureBranch> branches)
        {
            if (branches == null) return false;
            foreach (var b in branches)
            {
                if (b?.Fittings == null) continue;
                foreach (var f in b.Fittings)
                {
                    if (ArmatureFitting.IsEffectivelyClosed(f)) return true; // v55.3 (реестр п.83): Q-фракция < 2 %
                }
            }
            return false;
        }

        /// <summary>v35 (ревью 1.3): связь закрыта ТОЛЬКО если закрыты все пути. У параллельных
        /// ветвей закрытие одной ветви не рвёт связь — поток идёт через открытые (старый
        /// HasClosedFitting рвал связь, если закрыт хотя бы один фитинг в любой ветви).
        /// Ветвь без арматуры считается открытым путём.</summary>
        /// <summary>v88 (КП2.1-Э1, решение коллегии 11:1x): ветвь закрыта, если в ней ЕСТЬ
        /// хотя бы один IsEffectivelyClosed — последовательный путь разорван. Согласовано с
        /// EquivalentZeta (break при первом закрытом фитинге ветви) и с физикой: в цепочке
        /// из двух фитингов один закрытый разрывает поток.</summary>
        public static bool BranchClosed(ArmatureBranch b)
        {
            if (b == null || b.Fittings == null) return false;
            foreach (var f in b.Fittings)
                if (f != null && ArmatureFitting.IsEffectivelyClosed(f)) return true;
            return false;
        }

        /// <summary>v88 (КП2.1-Э1): связь закрыта = ВСЕ ветви закрыты (у параллельных ветвей
        /// закрытие одной не рвёт связь — комментарий v35). Ветвь без фитингов — открытый путь
        /// (связь не закрыта). Раньше метод требовал закрытия ВСЕХ фитингов во ВСЕХ ветвях —
        /// для последовательной ветви (два фитинга, один закрыт) ошибочно сообщал
        /// «связь открыта», расходясь с EquivalentZeta и динамикой.</summary>
        public static bool AllBranchesClosed(List<ArmatureBranch> branches)
        {
            if (branches == null || branches.Count == 0) return false;
            foreach (var b in branches)
                if (!BranchClosed(b)) return false;
            return true;
        }

        /// <summary>v79 (ревью Р.8): можно ли удалить выбранную ветвь — защита по КОЛИЧЕСТВУ
        /// ветвей, не по Id (импорт из JSON с немонотонными Id раньше обходил проверку Id==1).</summary>
        public static bool CanDeleteBranch(List<ArmatureBranch> working)
        {
            return working != null && working.Count > 1;
        }

        public static double EquivalentZeta(List<ArmatureBranch> branches)
        {
            // v79 (ревью Р.3): перегрузка с каналом предупреждений — повреждённый JSON (узел
            // > 1000) теперь НЕ молчит: предупреждение в diagnostics, связь — «закрыта».
            return EquivalentZeta(branches, null);
        }

        /// <summary>v79 (ревью Р.3): расчёт эквивалентного ζ с каналом предупреждений
        /// (HydraulicResult.Warnings); null — без предупреждений (выноски).</summary>
        public static double EquivalentZeta(List<ArmatureBranch> branches, List<string> warnings)
        {
            if (branches == null || branches.Count == 0) return 0.0;

            bool hasAnyFittings = branches.Any(b => b != null && b.Fittings != null && b.Fittings.Count > 0);
            if (!hasAnyFittings) return 0.0;

            int maxNode = 1;
            foreach (var b in branches)
            {
                if (b == null) continue;
                // v37 (ревью 3): кламп индексов — повреждённый JSON с отрицательными узлами
                // раньше ронял метод (IndexOutOfRange).
                int fn0 = Math.Max(0, b.FromNode), tn0 = Math.Max(0, b.ToNode);
                maxNode = Math.Max(maxNode, Math.Max(fn0, tn0));
            }
            // v79 (ревью Р.3): валидация ДО клампа — ветви с узлами > 1000 раньше молча рвались
            // из графа (кламп v38), и «закрытая связь» маскировала повреждённый JSON.
            if (maxNode > ArmatureConstants.MaxSolverNodes) // v91 (ревью, Н.12): литерал заменён константой — не разошлись с сообщением
            {
                warnings?.Add("Арматура: узел ветви " + maxNode + " за пределом " + ArmatureConstants.MaxSolverNodes + " — ветвь исключена из расчёта (проверьте JSON ветвей).");
                return ArmatureConstants.ClosedZeta;
            }
            int n = maxNode + 1;
            double leak = ArmatureConstants.SolverLeak;
            var G = new double[n, n];
            var rhs = new double[n];
            double gSum79 = 0.0, kSum79 = 0.0; bool allParallel79 = true; // v81 (Р.17); R34 (2.1): квадратичная проводимость 1/√ζ

            foreach (var b in branches)
            {
                if (b == null) continue;
                double zeta = 0.0; bool closed = false; int badSanitized = 0;
                if (b.Fittings != null)
                {
                    foreach (var f in b.Fittings)
                    {
                        if (f == null) continue;
                        // v88 (КП2.1-Э3): предупреждение о санированных фитингах (NaN/Inf/ζ≤0) —
                        // один раз на ветвь, только когда канал предупреждений подключён.
                        if (double.IsNaN(f.ActualOpen) || double.IsInfinity(f.ActualOpen) ||
                            double.IsNaN(f.Zeta) || double.IsInfinity(f.Zeta) || f.Zeta <= 0)
                            badSanitized++;
                        double ze = ArmatureFitting.ZetaEffOf(f); // v55.3 (реестр п.83): кривая крана
                        if (ze >= ArmatureConstants.ClosedZetaThreshold) { closed = true; break; }
                        zeta += ze;
                    }
                }
                // v91 (ревью 17:3x, Н.1): предупреждение ДО continue — при санированном фитинге
                // ZetaEffOf возвращает ClosedZeta (>= ClosedZetaThreshold), ветвь закрывалась
                // с break ДО строки предупреждения: весь смысл Э3 (объяснить пользователю,
                // почему ветвь закрылась) терялся — предупреждение было мёртвым кодом.
                if (badSanitized > 0)
                    warnings?.Add($"Арматура: {badSanitized} фитинг(ов) ветви {b.FromNode}→{b.ToNode} с NaN/Inf/ζ≤0 — трактовано закрытыми.");
                if (closed) continue;

                if (zeta <= ArmatureConstants.ZeroZetaThreshold) return 0.0;

                double g = 1.0 / zeta;
                // v37 (ревью 3): индексы клампятся — отрицательные не роняют расчёт
                int fn = Math.Max(0, b.FromNode), tn = Math.Max(0, b.ToNode);
                if ((fn != 0 && fn != 1) || (tn != 0 && tn != 1)) allParallel79 = false;
                if (fn != tn) { gSum79 += g; kSum79 += 1.0 / Math.Sqrt(zeta); } // v83 (ревью-2 Н.6): самоциклы fn==tn матрица сокращает — аналитика тоже; R34 (2.1): квадратичная проводимость
                if (fn < n) G[fn, fn] += g;
                if (tn < n) G[tn, tn] += g;
                if (fn < n && tn < n)
                {
                    G[fn, tn] -= g;
                    G[tn, fn] -= g;
                }
            }
            // v79 (ревью Р.3): связность 0↔1 — BFS по фактическим рёбрам (промежуточные узлы
            // легальны: 0→2→1); раньше — только прямое ребро 0–1 → 1e12 при связной сети.
            if (n < 2) return ArmatureConstants.ClosedZeta;
            bool connected79 = false;
            var seen79 = new bool[n];
            var q79 = new Queue<int>();
            q79.Enqueue(0); seen79[0] = true;
            while (q79.Count > 0)
            {
                int u = q79.Dequeue();
                if (u == 1) { connected79 = true; break; }
                for (int w2 = 0; w2 < n; w2++)
                    if (!seen79[w2] && (Math.Abs(G[u, w2]) > 1e-12 || Math.Abs(G[w2, u]) > 1e-12)) { seen79[w2] = true; q79.Enqueue(w2); }
            }
            if (!connected79) return ArmatureConstants.ClosedZeta;
            // v83 (ревью-2 Н.7): матрица добавляет leak В ОБЕ диагонали → x0+x1=0 и шунты leak
            // образуют последовательную цепь leak/2 → dH = 1/(S + leak/2). Прежняя формула Р.17
            // 1/(S+leak) не была тождественна матрице (5e-7 при S=1; 0.5 % при S=1e-4).
            // v83 (ревью-2 Н.6): самоциклы fn==tn не входят в gSum79 (матрица их сокращает).
            if (n == 2 && allParallel79 && gSum79 > 0.0)
            {
                // R34 (2.1, ревью 00:08): параллельные ветви сводятся по квадратичному закону
                // ΔP = ζ·ρv²/2 → ζ_eq = 1/(Σ 1/√ζ_i)² (линейная аналогия g=1/ζ давала ζ=1+1 → 0.5
                // вместо 0.25 — расход параллельной пары занижен на ~29 %).
                double kSum81 = Math.Max(kSum79, 1e-9);
                double dH81 = 1.0 / (kSum81 * kSum81);
                if (dH81 > ArmatureConstants.ClosedZetaThreshold) dH81 = ArmatureConstants.ClosedZeta;
                return dH81;
            }

            rhs[0] = 1.0;
            rhs[1] = -1.0;

            for (int i = 0; i < n; i++) G[i, i] += leak;

            for (int col = 0; col < n; col++)
            {
                int piv = col;
                for (int r = col + 1; r < n; r++)
                    if (Math.Abs(G[r, col]) > Math.Abs(G[piv, col])) piv = r;
                if (Math.Abs(G[piv, col]) < ArmatureConstants.SolverPivotEpsilon) return ArmatureConstants.ClosedZeta;
                if (piv != col)
                {
                    for (int j = 0; j < n; j++) { double t = G[col, j]; G[col, j] = G[piv, j]; G[piv, j] = t; }
                    double t2 = rhs[col]; rhs[col] = rhs[piv]; rhs[piv] = t2;
                }
                for (int r = col + 1; r < n; r++)
                {
                    double f2 = G[r, col] / G[col, col];
                    if (Math.Abs(f2) < 1e-18) continue;
                    for (int j = col; j < n; j++) G[r, j] -= f2 * G[col, j];
                    rhs[r] -= f2 * rhs[col];
                }
            }
            var x = new double[n];
            for (int r = n - 1; r >= 0; r--)
            {
                double s = rhs[r];
                for (int j = r + 1; j < n; j++) s -= G[r, j] * x[j];
                x[r] = s / G[r, r];
            }
            double dH = x[0] - x[1];
            if (dH < 0) dH = 0;
            if (dH > ArmatureConstants.ClosedZetaThreshold) dH = ArmatureConstants.ClosedZeta;
            return dH;
        }
    }
}



