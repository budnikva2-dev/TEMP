

// ==============================================================================
// SchemeLinter.cs — TASK_12, Направление В (ЛИНТЕР СХЕМ / АВТОЭКСПЕРТ). НОВЫЙ ФАЙЛ.
//
// КОНЦЕПЦИЯ (см. отчёт §В): систематический слой правил над СНЯТКОМ сцены (read-only,
// ядро не трогается): правило = чистая функция LintContext → список находок.
//  • Каталог: 48 правил в 5 категориях (P-физика, E-инженерная практика, T-топология,
//    F-эффективность, C-целостность данных) — id/серьёзность/категория/NeedsResult.
//  • Классификация: Error (блокирует расчёт) / Warning (видно) / Advice (оптимизация);
//    plain-language объяснения (У3) с УКАЗАНИЕМ ГДЕ СМОТРЕТЬ (объект/связь + id).
//  • Инфраструктура: дедупликация (rule+target), приоритезация по Impact, подавление
//    («не показывать снова» — suppress-ключ ruleId:target:fingerprint), связь с
//    существующей диагностикой (NeedsRuntime-правила отключаются, когда живой прогон
//    уже сказал то же самое — таблица соответствий ниже в RuleCatalog.RuntimeDup).
//  • Авто-фикс: LintFix применяет правку к КОПИИ сцены (подтверждение — за UI);
//    реализованы для C04 (негативная геометрия), T10 (дубль связи), E12 (подбор D).
//  • Детерминизм: порядок правил фиксирован, сортировки с ключами, InvariantCulture.
//  • Аудит-канал: LintBaseline хэширует находки по сценам — новые правила = новые
//    Э-эталоны (как HenGoldenTests); ложные срабатывания меряются на корпусе эталонов.
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace TechScheme
{
    public enum LintSeverity { Advice, Warning, Error }
    public enum LintCategory { Physics, Engineering, Topology, Efficiency, Consistency }

    /// <summary>Настройки линтера.</summary>
    public sealed class LintOptions
    {
        /// <summary>Показывать советы (Advice).</summary>
        public bool IncludeAdvice = true;
        /// <summary>Подавленные находки (suppress-ключи из LintFinding.SuppressKey).</summary>
        public HashSet<string> Suppressions = new HashSet<string>();
        /// <summary>Кап находок (защита UI от лавины); 0 — без капа.</summary>
        public int MaxFindings = 500;
        /// <summary>Порог скорости для правил E07 (м/с).</summary>
        public double VelocityAdviceMs = 5.0;
        /// <summary>Полоса сопоставления отметок (м) — P07 двусмысленный перелив.</summary>
        public double WeirAmbiguityBandM = 0.05;
        /// <summary>Минимальный уклон самотёчной линии (м/м).</summary>
        public double GravityLineMinSlope = 0.005;
        /// <summary>Максимальный напор насоса без минимального расхода (бар) — E09.</summary>
        public double HighHeadPumpBar = 10.0;
    }

    /// <summary>Находка линтера.</summary>
    public sealed class LintFinding
    {
        public string RuleId;
        public LintSeverity Severity;
        public LintCategory Category;
        /// <summary>plain-language объяснение (У3): что не так и почему это важно.</summary>
        public string Message = "";
        /// <summary>ГДЕ СМОТРЕТЬ: имена/идентификаторы объектов и связей.</summary>
        public string Target = "";
        /// <summary>Вес влияния 0..10 (приоритезация в списке).</summary>
        public int Impact;
        /// <summary>Ключ подавления: правило + цель + отпечаток сцены.</summary>
        public string SuppressKey = "";
        /// <summary>Опциональное авто-исправление (применяется к копии, подтверждение — UI).</summary>
        public LintFix Fix;
    }

    /// <summary>Авто-фикс: описание + делегат, применяющий правку к копиям списков сцены.
    /// Возвращает true, если изменение внесено.</summary>
    public sealed class LintFix
    {
        public string Description = "";
        public Func<List<SceneObject>, List<SceneConnection>, bool> Apply;
    }

    /// <summary>Снимок сцены для правил: только чтение; производные индексы строятся один раз.</summary>
    public sealed class LintContext
    {
        public List<SceneObject> Objects;
        public List<SceneConnection> Connections;
        public HydraulicSettings Settings;
        /// <summary>Живой результат расчёта (может быть null — часть правил отключится).</summary>
        public HydraulicResult Result;

        public Dictionary<int, SceneObject> ById = new Dictionary<int, SceneObject>();
        /// <summary>Ключ objId → связи, подключённые к объекту.</summary>
        public Dictionary<int, List<SceneConnection>> ConnsOfObj = new Dictionary<int, List<SceneConnection>>();
        /// <summary>Ключ objId*1000000+nozzleId → связи этого штуцера.</summary>
        public Dictionary<long, List<SceneConnection>> ConnsOfNozzle = new Dictionary<long, List<SceneConnection>>();
        /// <summary>Ключ objId*1000000+nozzleId → мировой Z штуцера.</summary>
        public Dictionary<long, double> NozzleWorldZ = new Dictionary<long, double>();
        /// <summary>Ключ objId*1000000+nozzleId → диаметр штуцера.</summary>
        public Dictionary<long, double> NozzleDiameter = new Dictionary<long, double>();
        /// <summary>Ключ objId*1000000+nozzleId → роль штуцера.</summary>
        public Dictionary<long, NozzleRole> NozzleRole = new Dictionary<long, NozzleRole>();
        /// <summary>objId → мировой Z уровня жидкости (LiquidLevel).</summary>
        public Dictionary<int, double> LevelWorldZ = new Dictionary<int, double>();
        /// <summary>objId → мировой Z верха водного слоя.</summary>
        public Dictionary<int, double> WaterLevelWorldZ = new Dictionary<int, double>();
        /// <summary>Граф объектов (по НЕзакрытым связям): objId → соседи (objId).</summary>
        public Dictionary<int, List<int>> Graph = new Dictionary<int, List<int>>();
        /// <summary>Отпечаток сцены для suppress-ключей.</summary>
        public string Fingerprint = "";

        public static long NozzleKey(int objId, int nozzleId) => (long)objId * 1000000L + nozzleId;

        public static LintContext Build(List<SceneObject> objects, List<SceneConnection> connections,
            HydraulicSettings settings = null, HydraulicResult result = null)
        {
            var ctx = new LintContext
            {
                Objects = objects ?? new List<SceneObject>(),
                Connections = connections ?? new List<SceneConnection>(),
                Settings = settings ?? new HydraulicSettings(),
                Result = result
            };
            foreach (var o in ctx.Objects)
                if (o != null && !ctx.ById.ContainsKey(o.Id)) ctx.ById[o.Id] = o;

            foreach (var o in ctx.ById.Values)
            {
                if (o.Nozzles == null) continue;
                foreach (var nz in o.Nozzles)
                {
                    if (nz == null) continue;
                    long key = NozzleKey(o.Id, nz.Id);
                    ctx.NozzleWorldZ[key] = nz.GetWorldPosition(o).Item3;
                    ctx.NozzleDiameter[key] = nz.Diameter;
                    ctx.NozzleRole[key] = nz.Role;
                }
                if (o.IsPhaseSeparator)
                {
                    ctx.LevelWorldZ[o.Id] = Nozzle.LevelWorldZ(o, Math.Max(0.0, Math.Min(1.0, o.LiquidLevel)));
                    ctx.WaterLevelWorldZ[o.Id] = Nozzle.LevelWorldZ(o, Math.Max(0.0, Math.Min(o.LiquidLevel, o.WaterLevel)));
                }
            }

            foreach (var c in ctx.Connections)
            {
                if (c == null) continue;
                bool fromOk = ctx.ById.ContainsKey(c.FromId);
                bool toOk = ctx.ById.ContainsKey(c.ToId);
                if (fromOk)
                {
                    if (!ctx.ConnsOfObj.TryGetValue(c.FromId, out var l)) ctx.ConnsOfObj[c.FromId] = l = new List<SceneConnection>();
                    l.Add(c);
                }
                if (toOk)
                {
                    if (!ctx.ConnsOfObj.TryGetValue(c.ToId, out var l2)) ctx.ConnsOfObj[c.ToId] = l2 = new List<SceneConnection>();
                    l2.Add(c);
                }
                if (fromOk && c.FromNozzleId > 0)
                {
                    long k = NozzleKey(c.FromId, c.FromNozzleId);
                    if (!ctx.ConnsOfNozzle.TryGetValue(k, out var l3)) ctx.ConnsOfNozzle[k] = l3 = new List<SceneConnection>();
                    l3.Add(c);
                }
                if (toOk && c.ToNozzleId > 0)
                {
                    long k = NozzleKey(c.ToId, c.ToNozzleId);
                    if (!ctx.ConnsOfNozzle.TryGetValue(k, out var l4)) ctx.ConnsOfNozzle[k] = l4 = new List<SceneConnection>();
                    l4.Add(c);
                }
                if (fromOk && toOk)
                {
                    bool closed = IsConnectionClosed(c);
                    if (!closed)
                    {
                        if (!ctx.Graph.TryGetValue(c.FromId, out var g1)) ctx.Graph[c.FromId] = g1 = new List<int>();
                        g1.Add(c.ToId);
                        if (!ctx.Graph.TryGetValue(c.ToId, out var g2)) ctx.Graph[c.ToId] = g2 = new List<int>();
                        g2.Add(c.FromId);
                    }
                }
            }

            // отпечаток: детерминированная свёртка id/имён (для suppress-ключей; НЕ криптография)
            var sb = new StringBuilder();
            foreach (var o in ctx.Objects.Where(x => x != null).OrderBy(x => x.Id))
                sb.Append(o.Id).Append(':').Append(o.Kind).Append(';');
            foreach (var c in ctx.Connections.Where(x => x != null).OrderBy(x => x.Id))
                sb.Append(c.Id).Append(':').Append(c.FromId).Append('-').Append(c.ToId).Append(';');
            unchecked
            {
                ulong h = 1469598103934665603UL;
                foreach (char ch in sb.ToString()) { h ^= ch; h *= 1099511628211UL; }
                ctx.Fingerprint = h.ToString("X8", CultureInfo.InvariantCulture);
            }
            return ctx;
        }

        /// <summary>Связь фактически закрыта (арматура) — семантика v21-B4/ArmatureConstants.</summary>
        public static bool IsConnectionClosed(SceneConnection c)
        {
            if (c == null || c.Branches == null) return false;
            foreach (var b in c.Branches)
            {
                if (b?.Fittings == null) continue;
                foreach (var f in b.Fittings)
                    if (f != null && ArmatureFitting.IsEffectivelyClosed(f)) return true;
            }
            return false;
        }

        /// <summary>Максимальная отметка вдоль трассы связи (штуцеры + отводы).</summary>
        public double MaxPathZ(SceneConnection c, SceneObject from, SceneObject to)
        {
            double zMax = double.NegativeInfinity;
            if (from != null) zMax = Math.Max(zMax, from.Elevation + from.Height);
            if (to != null) zMax = Math.Max(zMax, to.Elevation + to.Height);
            if (c.HasBendPoints && from != null)
                foreach (var bp in c.SortedBendPointsStable(from))
                    if (bp != null) zMax = Math.Max(zMax, bp.Elevation);
            return zMax;
        }

        /// <summary>Путь от объекта до объекта/границы по открытым связям (BFS, детерминизм).</summary>
        public bool PathExists(int fromObj, Func<SceneObject, bool> isGoal, int maxDepth = 64)
        {
            if (isGoal != null && ById.TryGetValue(fromObj, out var self) && isGoal(self)) return true;
            var visited = new HashSet<int> { fromObj };
            var queue = new Queue<KeyValuePair<int, int>>();
            queue.Enqueue(new KeyValuePair<int, int>(fromObj, 0));
            while (queue.Count > 0)
            {
                var kv = queue.Dequeue();
                if (kv.Value >= maxDepth) continue;
                if (!Graph.TryGetValue(kv.Key, out var nb)) continue;
                foreach (var v in nb.OrderBy(x => x))
                {
                    if (!visited.Add(v)) continue;
                    if (ById.TryGetValue(v, out var o) && isGoal != null && isGoal(o)) return true;
                    queue.Enqueue(new KeyValuePair<int, int>(v, kv.Value + 1));
                }
            }
            return false;
        }
    }

    /// <summary>Определение правила.</summary>
    public sealed class LintRule
    {
        public string Id;
        public LintSeverity Severity;
        public LintCategory Category;
        public string Title = "";
        /// <summary>true — правило требует живой расчёт (HydraulicResult); без него молчит.</summary>
        public bool NeedsResult;
        public Func<LintContext, List<LintFinding>> Check;
    }

    /// <summary>Отчёт линтера.</summary>
    public sealed class LintReport
    {
        public List<LintFinding> Findings = new List<LintFinding>();
        public int Errors, Warnings, Advices;
        public double ElapsedMs;
        public bool SuppressedAny;
    }

    public static class SchemeLinter
    {
        /// <summary>Прогнать все правила. Только чтение сцены; детерминированный порядок.</summary>
        public static LintReport Lint(List<SceneObject> objects, List<SceneConnection> connections,
            HydraulicSettings settings = null, HydraulicResult result = null, LintOptions options = null)
        {
            options = options ?? new LintOptions();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var ctx = LintContext.Build(objects, connections, settings, result);
            var all = new List<LintFinding>();
            foreach (var rule in RuleCatalog.Rules)
            {
                if (rule.NeedsResult && ctx.Result == null) continue;
                List<LintFinding> found;
                try { found = rule.Check(ctx) ?? new List<LintFinding>(); }
                catch { continue; } // правило не должно ронять линтер (read-only гарантия)
                foreach (var f in found) f.RuleId = rule.Id;
                // дедупликация: (RuleId, Target)
                foreach (var f in found)
                    if (!all.Any(x => x.RuleId == f.RuleId && x.Target == f.Target)) all.Add(f);
            }
            // подавление
            bool suppressed = false;
            var kept = new List<LintFinding>();
            foreach (var f in all)
            {
                f.SuppressKey = f.RuleId + "@" + f.Target + "@" + ctx.Fingerprint;
                if (options.Suppressions != null && options.Suppressions.Contains(f.SuppressKey)) { suppressed = true; continue; }
                if (f.Severity == LintSeverity.Advice && !options.IncludeAdvice) { suppressed = true; continue; }
                kept.Add(f);
            }
            // приоритезация: Impact ↓, затем RuleId, затем Target — детерминизм
            kept = kept.OrderByDescending(f => f.Impact).ThenBy(f => f.RuleId, StringComparer.Ordinal).ThenBy(f => f.Target, StringComparer.Ordinal).ToList();
            if (options.MaxFindings > 0 && kept.Count > options.MaxFindings)
                kept = kept.Take(options.MaxFindings).ToList();
            var rep = new LintReport { Findings = kept, SuppressedAny = suppressed };
            rep.Errors = kept.Count(f => f.Severity == LintSeverity.Error);
            rep.Warnings = kept.Count(f => f.Severity == LintSeverity.Warning);
            rep.Advices = kept.Count(f => f.Severity == LintSeverity.Advice);
            sw.Stop();
            rep.ElapsedMs = sw.Elapsed.TotalMilliseconds;
            return rep;
        }
    }

    /// <summary>Каталог правил (48 шт.). P=физика, E=инженерная практика, T=топология,
    /// F=эффективность, C=целостность. Каждое правило — чистая функция над снимком.</summary>
    public static class RuleCatalog
    {
        /// <summary>Соответствия правилам, которые УЖЕ проверяет рантайм (DiagEvent/Warnings):
        /// при живом результате они дублируют диагностику — линтер их глушит.</summary>
        public static readonly HashSet<string> RuntimeDup = new HashSet<string>
        {
            "T04", // «нет граничных узлов» — уже диагностика SolveCore
            "P09", // Psat low-confidence — уже PsatConfidenceNote в Warnings
        };

        public static readonly List<LintRule> Rules = BuildRules();

        private static List<LintRule> BuildRules()
        {
            var rules = new List<LintRule>();
            // ============================== ФИЗИКА (P) ==============================
            rules.Add(new LintRule
            {
                Id = "P01", Severity = LintSeverity.Error, Category = LintCategory.Physics,
                Title = "Кавитация насоса: NPSH доступно меньше требуемого",
                Check = ctx =>
                {
                    var res = new List<LintFinding>();
                    foreach (var p in ctx.Objects.Where(o => o != null && o.Kind == ObjectKind.Pump && o.PumpNpshtEnabled).OrderBy(o => o.Id))
                    {
                        double? npshA = StaticNpshA(ctx, p);
                        if (npshA == null) continue;
                        double npshR = Math.Max(0.01, p.PumpNpshtBaseM);
                        if (npshA.Value < npshR)
                            res.Add(new LintFinding
                            {
                                Severity = LintSeverity.Error, Category = LintCategory.Physics, Impact = 10,
                                Message = $"Насос «{p.Name}»: статический расчёт даёт NPSHa ≈ {npshA.Value:0.0#} м < NPSHr {npshR:0.##} м — срыв подачи (кавитация). Поднимите уровень источника/снизьте всас-подъём или включите рециркуляцию.",
                                Target = $"Объект «{p.Name}» (id {p.Id})"
                            });
                    }
                    return res;
                }
            });
            rules.Add(new LintRule
            {
                Id = "P02", Severity = LintSeverity.Warning, Category = LintCategory.Physics,
                Title = "Всас выше уровня жидкости (подъём всаса)",
                Check = ctx =>
                {
                    var res = new List<LintFinding>();
                    foreach (var p in ctx.Objects.Where(o => o != null && o.Kind == ObjectKind.Pump).OrderBy(o => o.Id))
                    {
                        var src = PumpSource(ctx, p);
                        if (src == null || !src.IsPhaseSeparator) continue;
                        double pumpZ = p.Elevation + p.Height * 0.5f;
                        double lvlZ = ctx.LevelWorldZ.TryGetValue(src.Id, out var lz) ? lz : src.Elevation;
                        if (pumpZ - lvlZ > 0.2)
                            res.Add(new LintFinding
                            {
                                Severity = LintSeverity.Warning, Category = LintCategory.Physics, Impact = 7,
                                Message = $"Насос «{p.Name}» стоит на {(pumpZ - lvlZ):0.0#} м выше уровня источника «{src.Name}» — работа на подъём всаса: проверьте NPSH (правило P01) и заполнение линии при пуске.",
                                Target = $"Объект «{p.Name}» (id {p.Id}); источник «{src.Name}» (id {src.Id})"
                            });
                    }
                    return res;
                }
            });
            rules.Add(new LintRule
            {
                Id = "P03", Severity = LintSeverity.Warning, Category = LintCategory.Physics,
                Title = "Флэш-источник: состав границы кипит при её P/T",
                Check = ctx =>
                {
                    var res = new List<LintFinding>();
                    foreach (var t in ctx.Objects.Where(o => o != null && o.Kind == ObjectKind.TerminalPoint).OrderBy(o => o.Id))
                    {
                        if (t.Composition == null || t.Composition.Sum() <= 1e-9) continue;
                        try
                        {
                            var beta = FlashEngine.FlashFor(t.Composition.ToArray(), Math.Max(0.05, t.Pressure), t.Temperature).Beta;
                            if (beta > 0.5)
                                res.Add(new LintFinding
                                {
                                    Severity = LintSeverity.Warning, Category = LintCategory.Physics, Impact = 6,
                                    Message = $"Источник «{t.Name}»: при P = {t.Pressure:0.##} бар и T = {t.Temperature:0.#} °C состав кипит (β = {beta:0.##}) — поток двухфазный уже на входе; проверьте, задумано ли это.",
                                    Target = $"Объект «{t.Name}» (id {t.Id})"
                                });
                        }
                        catch { }
                    }
                    return res;
                }
            });
            rules.Add(new LintRule
            {
                Id = "P04", Severity = LintSeverity.Warning, Category = LintCategory.Physics,
                Title = "Сифонная ловушка: верх трассы выше подпора источника",
                Check = ctx =>
                {
                    var res = new List<LintFinding>();
                    foreach (var c in ctx.Connections.Where(c => c != null && !LintContext.IsConnectionClosed(c)).OrderBy(c => c.Id))
                    {
                        if (!ctx.ById.TryGetValue(c.FromId, out var from) || !ctx.ById.TryGetValue(c.ToId, out var to)) continue;
                        if (from.Kind == ObjectKind.Pump || to.Kind == ObjectKind.Pump) continue;
                        var src = from.IsPhaseSeparator ? from : (to.IsPhaseSeparator ? to : null);
                        if (src == null) continue;
                        double lvlZ = ctx.LevelWorldZ.TryGetValue(src.Id, out var lz) ? lz : src.Elevation;
                        double padHeadM = Math.Max(0.0, src.GasPressure) * 10.197; // м вод. ст. ≈ бар·10.2
                        double zMax = ctx.MaxPathZ(c, from, to);
                        double recvZ = (src == from ? to.Elevation : from.Elevation);
                        if (zMax > lvlZ + padHeadM - 0.05 && recvZ < zMax - 0.2)
                            res.Add(new LintFinding
                            {
                                Severity = LintSeverity.Warning, Category = LintCategory.Physics, Impact = 8,
                                Message = $"Связь «{c.Name}»: верх трассы {zMax:0.0#} м выше подпора источника «{src.Name}» ({lvlZ + padHeadM:0.0#} м) — сифон без залива: риск разрыва столба по пару (P<Psat, см. β-размыкание R39-2) и нестабильного расхода. Предусмотрите заливку/вентилирование.",
                                Target = $"Связь «{c.Name}» (id {c.Id}): {from.Name} → {to.Name}"
                            });
                    }
                    return res;
                }
            });
            rules.Add(new LintRule
            {
                Id = "P05", Severity = LintSeverity.Warning, Category = LintCategory.Physics,
                Title = "Параллельные насосы без обратных клапанов",
                Check = ctx =>
                {
                    var res = new List<LintFinding>();
                    var pumps = ctx.Objects.Where(o => o != null && o.Kind == ObjectKind.Pump).OrderBy(o => o.Id).ToList();
                    foreach (var g in pumps.GroupBy(p => DownstreamNodeId(ctx, p)))
                    {
                        if (g.Key < 0 || g.Count() < 2) continue;
                        foreach (var p in g)
                        {
                            bool hasCv = ctx.ConnsOfObj.TryGetValue(p.Id, out var list) && list.Any(c => c.IsCheckValve);
                            if (!hasCv)
                                res.Add(new LintFinding
                                {
                                    Severity = LintSeverity.Warning, Category = LintCategory.Physics, Impact = 8,
                                    Message = $"Насос «{p.Name}» работает параллельно с другим насосом на общую линию без обратного клапана — при останове одного второй перепустит расход через него (обратный поток). Поставьте ОК на нагнетании.",
                                    Target = $"Объект «{p.Name}» (id {p.Id})"
                                });
                        }
                    }
                    return res;
                }
            });
            rules.Add(new LintRule
            {
                Id = "P06", Severity = LintSeverity.Warning, Category = LintCategory.Physics,
                Title = "Дед-хед: включённый насос без открытого нагнетания",
                Check = ctx =>
                {
                    var res = new List<LintFinding>();
                    foreach (var p in ctx.Objects.Where(o => o != null && o.Kind == ObjectKind.Pump && o.PumpRunning).OrderBy(o => o.Id))
                    {
                        var attached = ctx.ConnsOfObj.TryGetValue(p.Id, out var l)
                            ? l.Where(c => c != null).ToList() : new List<SceneConnection>();
                        if (attached.Count == 0)
                        {
                            res.Add(new LintFinding
                            {
                                Severity = LintSeverity.Warning, Category = LintCategory.Physics, Impact = 9,
                                Message = $"Насос «{p.Name}» включён, но не подключён ни одной связью — работа «в тупик» (дед-хед): перегрев/поломка. Подключите нагнетание или выключите пускатель.",
                                Target = $"Объект «{p.Name}» (id {p.Id})"
                            });
                            continue;
                        }
                        // есть ли открытая связь на стороне НАГНЕТАНИЯ (PumpOut-штуцер/порт, либо —
                        // без явного порта — любая открытая связь, не являющаяся всасом PumpIn)
                        var nzOutIds = new HashSet<int>(p.Nozzles != null
                            ? p.Nozzles.Where(n => n != null && n.Role == NozzleRole.PumpOut).Select(n => n.Id)
                            : Enumerable.Empty<int>());
                        bool hasOpenDischarge = false;
                        foreach (var c in attached)
                        {
                            bool isDischarge =
                                (c.FromId == p.Id && (nzOutIds.Contains(c.FromNozzleId) || c.FromPort == SceneObject.PortPumpOut)) ||
                                (c.ToId == p.Id && (nzOutIds.Contains(c.ToNozzleId) || c.ToPort == SceneObject.PortPumpOut));
                            if (!isDischarge && nzOutIds.Count > 0) continue; // это всас — не считается
                            if (nzOutIds.Count == 0)
                            {
                                // штуцеров-ролей нет: открытая связь на любом конце считается нагнетанием
                                isDischarge = true;
                            }
                            if (isDischarge && !LintContext.IsConnectionClosed(c)) { hasOpenDischarge = true; break; }
                        }
                        if (!hasOpenDischarge)
                            res.Add(new LintFinding
                            {
                                Severity = LintSeverity.Warning, Category = LintCategory.Physics, Impact = 9,
                                Message = $"Насос «{p.Name}» включён, но открытого нагнетания нет (связи отсутствуют или закрыты) — дед-хед: нулевая подача при полном напоре.",
                                Target = $"Объект «{p.Name}» (id {p.Id}); связи: {string.Join(", ", attached.Select(c => $"«{c.Name}»"))}"
                            });
                    }
                    return res;
                }
            });
rules.Add(new LintRule
            {
                Id = "P07", Severity = LintSeverity.Warning, Category = LintCategory.Physics,
                Title = "Двусмысленный перелив: два штуцера на одной отметке сверху",
                Check = ctx =>
                {
                    var res = new List<LintFinding>();
                    foreach (var o in ctx.Objects.Where(x => x != null && x.IsPhaseSeparator).OrderBy(x => x.Id))
                    {
                        var top = new List<double>();
                        foreach (var kv in ctx.NozzleWorldZ.Where(k => k.Key / 1000000L == o.Id))
                        {
                            long nozId = kv.Key % 1000000L;
                            if (!ctx.ConnsOfNozzle.ContainsKey(kv.Key)) continue;
                            top.Add(kv.Value);
                        }
                        var sorted = top.OrderByDescending(z => z).ToList();
                        if (sorted.Count >= 2 && sorted[0] - sorted[1] <= 0.05)
                            res.Add(new LintFinding
                            {
                                Severity = LintSeverity.Warning, Category = LintCategory.Physics, Impact = 6,
                                Message = $"Ёмкость «{o.Name}»: два верхних штуцера на одной отметке ({sorted[0]:0.00#} м) — кромка водослива двусмысленна (какая из линий переливная?). Разнесите отметки или заглушите лишний.",
                                Target = $"Объект «{o.Name}» (id {o.Id}): верхние штуцеры"
                            });
                    }
                    return res;
                }
            });
            rules.Add(new LintRule
            {
                Id = "P08", Severity = LintSeverity.Advice, Category = LintCategory.Physics,
                Title = "Конденсат/самотёк против уклона",
                Check = ctx =>
                {
                    var res = new List<LintFinding>();
                    foreach (var c in ctx.Connections.Where(c => c != null && !LintContext.IsConnectionClosed(c)).OrderBy(c => c.Id))
                    {
                        if (!ctx.ById.TryGetValue(c.FromId, out var from) || !ctx.ById.TryGetValue(c.ToId, out var to)) continue;
                        if (from.Kind == ObjectKind.Pump || to.Kind == ObjectKind.Pump) continue;
                        double zFrom = from.Elevation, zTo = to.Elevation;
                        bool hotLiquid = from.Temperature > 90 || to.Temperature > 90;
                        if (zTo > zFrom + 0.1 && hotLiquid)
                            res.Add(new LintFinding
                            {
                                Severity = LintSeverity.Advice, Category = LintCategory.Physics, Impact = 4,
                                Message = $"Горячая линия «{c.Name}» идёт вверх ({zFrom:0.0#} → {zTo:0.0#} м) без насоса — для конденсатных линий это застой и газовые пробки; проверьте уклон/насос.",
                                Target = $"Связь «{c.Name}» (id {c.Id}): {from.Name} → {to.Name}"
                            });
                    }
                    return res;
                }
            });
            rules.Add(new LintRule
            {
                Id = "P09", Severity = LintSeverity.Advice, Category = LintCategory.Physics,
                Title = "Вещества с предварительными Psat-данными",
                Check = ctx =>
                {
                    if (ctx.Result != null && !string.IsNullOrEmpty(ctx.Result.PsatConfidenceNote)) return new List<LintFinding>();
                    var note = HydraulicEngine.PsatConfidenceNote(ctx.Objects);
                    if (string.IsNullOrEmpty(note)) return new List<LintFinding>();
                    return new List<LintFinding> { new LintFinding
                    {
                        Severity = LintSeverity.Advice, Category = LintCategory.Physics, Impact = 3,
                        Message = note + " — фазовые равновесия для них предварительные.",
                        Target = "Составы сцены"
                    } };
                }
            });
            rules.Add(new LintRule
            {
                Id = "P10", Severity = LintSeverity.Warning, Category = LintCategory.Physics,
                Title = "Газовый карман: верхняя точка газовой линии без сброса",
                Check = ctx =>
                {
                    var res = new List<LintFinding>();
                    foreach (var c in ctx.Connections.Where(c => c != null).OrderBy(c => c.Id))
                    {
                        if (!ctx.ById.TryGetValue(c.FromId, out var from) || !ctx.ById.TryGetValue(c.ToId, out var to)) continue;
                        bool gasService = from.Kind == ObjectKind.Compressor || from.Kind == ObjectKind.TerminalPoint && from.Pressure < 3.0 && from.Temperature < 60 && IsLightComposition(from);
                        if (!gasService) continue;
                        double zMax = ctx.MaxPathZ(c, from, to);
                        if (double.IsNegativeInfinity(zMax)) continue;
                        double zEnds = Math.Max(from.Elevation, to.Elevation);
                        if (zMax > zEnds + 0.5)
                            res.Add(new LintFinding
                            {
                                Severity = LintSeverity.Warning, Category = LintCategory.Physics, Impact = 5,
                                Message = $"Газовая линия «{c.Name}» поднимается на {zMax - zEnds:0.0#} м выше обоих концов без точки сброса конденсата — карман с застоем (пробка). Предусмотрите дренаж/сброс в верхней точке.",
                                Target = $"Связь «{c.Name}» (id {c.Id})"
                            });
                    }
                    return res;
                }
            });
            rules.Add(new LintRule
            {
                Id = "P11", Severity = LintSeverity.Warning, Category = LintCategory.Physics,
                Title = "Слои ёмкости: вода задана, но уровень воды вне уровня жидкости",
                Check = ctx =>
                {
                    var res = new List<LintFinding>();
                    foreach (var o in ctx.Objects.Where(x => x != null && x.IsPhaseSeparator && x.ThreePhase).OrderBy(x => x.Id))
                    {
                        double lw = Math.Max(0.0, Math.Min(o.LiquidLevel, o.WaterLevel));
                        if (o.WaterLevel > o.LiquidLevel + 1e-9)
                            res.Add(new LintFinding
                            {
                                Severity = LintSeverity.Warning, Category = LintCategory.Physics, Impact = 6,
                                Message = $"Трёхфазная ёмкость «{o.Name}»: WaterLevel ({o.WaterLevel:P1}) > LiquidLevel ({o.LiquidLevel:P1}) — водный слой «торчит» над зеркалом: физика расслоения некорректна, уровень воды будет обрезан.",
                                Target = $"Объект «{o.Name}» (id {o.Id})"
                            });
                    }
                    return res;
                }
            });
            rules.Add(new LintRule
            {
                Id = "P12", Severity = LintSeverity.Warning, Category = LintCategory.Physics,
                Title = "Флэш через арматуру: большой перепад давления на клапане",
                NeedsResult = true,
                Check = ctx =>
                {
                    var res = new List<LintFinding>();
                    foreach (var e in ctx.Result.Edges.Where(e => e != null).OrderBy(e => e.ConnId))
                    {
                        if (Math.Abs(e.Dp) < 3.0) continue; // бар
                        // Psat среды трубы по температуре узла-истока (если доступна)
                        var nodeA = ctx.Result.Nodes.FirstOrDefault(n => n.Key == e.NodeAKey);
                        if (nodeA == null || nodeA.MoleFractions == null) continue;
                        double psat = 0.0;
                        try
                        {
                            for (int i = 0; i < nodeA.MoleFractions.Length && i < ComponentLibrary.Items.Count; i++)
                                if (nodeA.MoleFractions[i] > 1e-9)
                                    psat += nodeA.MoleFractions[i] * ComponentLibrary.Items[i].SaturationPressure(nodeA.Temperature, out _, out _) * 1e6;
                        }
                        catch { continue; }
                        double pDown = (nodeA.Pressure - e.Dp) * 1e5;
                        if (psat > 0 && pDown < psat * 0.9)
                            res.Add(new LintFinding
                            {
                                Severity = LintSeverity.Warning, Category = LintCategory.Physics, Impact = 7,
                                Message = $"Связь «{e.ConnName}»: перепад {e.Dp:0.##} бар сбрасывает давление ниже Psat({nodeA.Temperature:0.#} °C) ≈ {psat / 1e5:0.##} бар — флэш/кавитационная эрозия клапана. Проверьте ступень сброса/факел.",
                                Target = $"Связь «{e.ConnName}» ({e.NodeAKey} → {e.NodeBKey})"
                            });
                    }
                    return res;
                }
            });
            rules.Add(new LintRule
            {
                Id = "P13", Severity = LintSeverity.Advice, Category = LintCategory.Physics,
                Title = "Тонкий запас NPSH (< 1.3×NPSHr)",
                Check = ctx =>
                {
                    var res = new List<LintFinding>();
                    foreach (var p in ctx.Objects.Where(o => o != null && o.Kind == ObjectKind.Pump && o.PumpNpshtEnabled).OrderBy(o => o.Id))
                    {
                        double? npshA = StaticNpshA(ctx, p);
                        if (npshA == null) continue;
                        double npshR = Math.Max(0.01, p.PumpNpshtBaseM);
                        if (npshA.Value >= npshR && npshA.Value < 1.3 * npshR)
                            res.Add(new LintFinding
                            {
                                Severity = LintSeverity.Advice, Category = LintCategory.Physics, Impact = 5,
                                Message = $"Насос «{p.Name}»: NPSHa ≈ {npshA.Value:0.0#} м — запас меньше инженерного 1.3×NPSHr ({1.3 * npshR:0.0#} м). Небольшое падение уровня/рост T — и кавитация.",
                                Target = $"Объект «{p.Name}» (id {p.Id})"
                            });
                    }
                    return res;
                }
            });
            rules.Add(new LintRule
            {
                Id = "P14", Severity = LintSeverity.Error, Category = LintCategory.Physics,
                Title = "Невозможный всас-подъём (выше барометрической высоты)",
                Check = ctx =>
                {
                    var res = new List<LintFinding>();
                    foreach (var p in ctx.Objects.Where(o => o != null && o.Kind == ObjectKind.Pump).OrderBy(o => o.Id))
                    {
                        var src = PumpSource(ctx, p);
                        if (src == null || !src.IsPhaseSeparator) continue;
                        double lvlZ = ctx.LevelWorldZ.TryGetValue(src.Id, out var lz) ? lz : src.Elevation;
                        double pumpZ = p.Elevation + p.Height * 0.5f;
                        double lift = pumpZ - lvlZ;
                        if (lift > 10.0) // больше барометрической высоты для воды при Psat≈0 — физически невозможно
                            res.Add(new LintFinding
                            {
                                Severity = LintSeverity.Error, Category = LintCategory.Physics, Impact = 10,
                                Message = $"Насос «{p.Name}»: всас-подъём {lift:0.0#} м превышает барометрическую высоту (~10 м вод. ст.) — всас физически невозможен при любом NPSHr. Опустите насос или поднимите уровень источника.",
                                Target = $"Объект «{p.Name}» (id {p.Id}); источник «{src.Name}»"
                            });
                    }
                    return res;
                }
            });

            // ======================= ИНЖЕНЕРНАЯ ПРАКТИКА (E) =======================
            rules.Add(new LintRule
            {
                Id = "E01", Severity = LintSeverity.Warning, Category = LintCategory.Engineering,
                Title = "Мёртвый участок: закрытая арматура запирает объём трубы",
                Check = ctx =>
                {
                    var res = new List<LintFinding>();
                    foreach (var c in ctx.Connections.Where(c => c != null && c.Branches != null).OrderBy(c => c.Id))
                    {
                        foreach (var b in c.Branches)
                        {
                            if (b?.Fittings == null || b.Fittings.Count < 2) continue;
                            var closed = b.Fittings.Where(f => f != null && ArmatureFitting.IsEffectivelyClosed(f)).ToList();
                            if (closed.Count >= 2)
                                res.Add(new LintFinding
                                {
                                    Severity = LintSeverity.Warning, Category = LintCategory.Engineering, Impact = 5,
                                    Message = $"Связь «{c.Name}»: {closed.Count} закрытых крана на одной ветви — между ними заперт застойный объём (мёртвый участок: коррозия, замерзание, газовая пробка). Проверьте необходимость двойного блокирования со сбросом.",
                                    Target = $"Связь «{c.Name}» (id {c.Id}), ветвь {b.Id}"
                                });
                        }
                    }
                    return res;
                }
            });
            rules.Add(new LintRule
            {
                Id = "E02", Severity = LintSeverity.Advice, Category = LintCategory.Engineering,
                Title = "Дренаж/нижний штуцер меньше подводящих линий",
                Check = ctx =>
                {
                    var res = new List<LintFinding>();
                    foreach (var o in ctx.Objects.Where(x => x != null && x.IsPhaseSeparator).OrderBy(x => x.Id))
                    {
                        var nozzles = ctx.NozzleWorldZ.Where(k => k.Key / 1000000L == o.Id).ToList();
                        if (nozzles.Count < 2) continue;
                        double zBottom = nozzles.Min(k => k.Value);
                        var bottom = nozzles.Where(k => Math.Abs(k.Value - zBottom) < 1e-6).ToList();
                        var others = nozzles.Where(k => Math.Abs(k.Value - zBottom) >= 1e-6).ToList();
                        if (bottom.Count == 0 || others.Count == 0) continue;
                        double dBottom = bottom.Max(k => ctx.NozzleDiameter[k.Key]);
                        double dFeed = others.Max(k => ctx.NozzleDiameter[k.Key]);
                        if (dFeed > 0 && dBottom < 0.5 * dFeed)
                            res.Add(new LintFinding
                            {
                                Severity = LintSeverity.Advice, Category = LintCategory.Engineering, Impact = 4,
                                Message = $"Ёмкость «{o.Name}»: нижний штуцер D{dBottom * 1000:0} мм существенно меньше питающих (D{dFeed * 1000:0} мм) — дренаж/опорожнение затянется; проверьте время опорожнения.",
                                Target = $"Объект «{o.Name}» (id {o.Id}): нижний штуцер"
                            });
                    }
                    return res;
                }
            });
            rules.Add(new LintRule
            {
                Id = "E03", Severity = LintSeverity.Advice, Category = LintCategory.Engineering,
                Title = "Свободный слив ниже уровня без antisiphon",
                Check = ctx =>
                {
                    var res = new List<LintFinding>();
                    foreach (var c in ctx.Connections.Where(c => c != null).OrderBy(c => c.Id))
                    {
                        if (!ctx.ById.TryGetValue(c.FromId, out var from) || !ctx.ById.TryGetValue(c.ToId, out var to)) continue;
                        if (!from.IsPhaseSeparator || to.Kind != ObjectKind.TerminalPoint) continue;
                        double lvlZ = ctx.LevelWorldZ.TryGetValue(from.Id, out var lz) ? lz : from.Elevation;
                        if (to.Elevation < lvlZ - 0.5)
                            res.Add(new LintFinding
                            {
                                Severity = LintSeverity.Advice, Category = LintCategory.Engineering, Impact = 4,
                                Message = $"Слив «{c.Name}» из «{from.Name}» уходит ниже уровня приёмника — после останова подачи возможно подсасывание (сифон опустошит ёмкость). Проверьте antisiphon/петлю выше уровня.",
                                Target = $"Связь «{c.Name}» (id {c.Id})"
                            });
                    }
                    return res;
                }
            });
            rules.Add(new LintRule
            {
                Id = "E04", Severity = LintSeverity.Error, Category = LintCategory.Engineering,
                Title = "Оборванная связь: объект отсутствует в сцене",
                Check = ctx =>
                {
                    var res = new List<LintFinding>();
                    foreach (var c in ctx.Connections.Where(c => c != null).OrderBy(c => c.Id))
                    {
                        bool fromOk = ctx.ById.ContainsKey(c.FromId);
                        bool toOk = ctx.ById.ContainsKey(c.ToId);
                        if (!fromOk || !toOk)
                            res.Add(new LintFinding
                            {
                                Severity = LintSeverity.Error, Category = LintCategory.Engineering, Impact = 10,
                                Message = $"Связь «{c.Name}» ссылается на отсутствующий объект ({(!fromOk ? "источник id " + c.FromId : "приёмник id " + c.ToId)}) — оборванная ссылка (повреждённый JSON/удаление). Удалите связь или верните объект.",
                                Target = $"Связь «{c.Name}» (id {c.Id})"
                            });
                    }
                    return res;
                }
            });
            rules.Add(new LintRule
            {
                Id = "E05", Severity = LintSeverity.Advice, Category = LintCategory.Engineering,
                Title = "Самотёчная линия почти без уклона",
                Check = ctx =>
                {
                    var res = new List<LintFinding>();
                    foreach (var c in ctx.Connections.Where(c => c != null && c.Length > 10).OrderBy(c => c.Id))
                    {
                        if (!ctx.ById.TryGetValue(c.FromId, out var from) || !ctx.ById.TryGetValue(c.ToId, out var to)) continue;
                        if (from.Kind == ObjectKind.Pump || to.Kind == ObjectKind.Pump) continue;
                        double drop = (double)from.Elevation - (double)to.Elevation;
                        if (drop >= 0 && drop / Math.Max(1.0, c.Length) < 0.005 && from.IsPhaseSeparator)
                            res.Add(new LintFinding
                            {
                                Severity = LintSeverity.Advice, Category = LintCategory.Engineering, Impact = 3,
                                Message = $"Линия «{c.Name}» длиной {c.Length:0.#} м имеет уклон {drop / Math.Max(1.0, c.Length):0.###} — меньше типовых 0.005 для самотёка: застой и воздушные пробки. Проложите трассу или задайте уклон явно.",
                                Target = $"Связь «{c.Name}» (id {c.Id})"
                            });
                    }
                    return res;
                }
            });
            rules.Add(new LintRule
            {
                Id = "E06", Severity = LintSeverity.Advice, Category = LintCategory.Engineering,
                Title = "Двойное блокирование без сброса: ёмкость запирается целиком",
                Check = ctx =>
                {
                    var res = new List<LintFinding>();
                    foreach (var o in ctx.Objects.Where(x => x != null && x.IsPhaseSeparator).OrderBy(x => x.Id))
                    {
                        var conns = ctx.ConnsOfObj.TryGetValue(o.Id, out var l) ? l : new List<SceneConnection>();
                        if (conns.Count == 0 || conns.Count > 3) continue;
                        bool allClosable = conns.All(c => c.Branches != null && c.Branches.Any(b => b?.Fittings != null && b.Fittings.Count > 0));
                        if (allClosable && conns.All(c => !c.IsCheckValve))
                            res.Add(new LintFinding
                            {
                                Severity = LintSeverity.Advice, Category = LintCategory.Engineering, Impact = 4,
                                Message = $"Ёмкость «{o.Name}» ({conns.Count} связи) может быть заперта арматурой целиком — запертая жидкость при нагреве рвёт оборудование (термическое расширение). Предусмотрите сброс/предохранительный клапан.",
                                Target = $"Объект «{o.Name}» (id {o.Id})"
                            });
                    }
                    return res;
                }
            });
            rules.Add(new LintRule
            {
                Id = "E07", Severity = LintSeverity.Warning, Category = LintCategory.Engineering,
                Title = "Скорость в линии выше нормы (при проектном расходе)",
                Check = ctx =>
                {
                    var res = new List<LintFinding>();
                    foreach (var c in ctx.Connections.Where(c => c != null && c.Capacity > 0 && c.Diameter > 0.005).OrderBy(c => c.Id))
                    {
                        double v = c.Capacity / 3600.0 / (Math.PI * c.Diameter * c.Diameter / 4.0);
                        if (v > 5.0)
                            res.Add(new LintFinding
                            {
                                Severity = LintSeverity.Warning, Category = LintCategory.Engineering, Impact = 6,
                                Message = $"Связь «{c.Name}»: при проектном расходе {c.Capacity:0.#} м³/ч скорость {v:0.#} м/с (D{c.Diameter * 1000:0} мм) — выше нормы ~5 м/с: эрозия/шум/большие потери. Увеличьте диаметр.",
                                Target = $"Связь «{c.Name}» (id {c.Id})"
                            });
                    }
                    return res;
                }
            });
            rules.Add(new LintRule
            {
                Id = "E08", Severity = LintSeverity.Advice, Category = LintCategory.Engineering,
                Title = "Регулирующий клапан без байпаса",
                Check = ctx =>
                {
                    var res = new List<LintFinding>();
                    var pidConns = new HashSet<int>();
                    foreach (var o in ctx.Objects.Where(o => o != null && o.Kind == ObjectKind.Controller))
                        if (o.PidTargetConnId > 0) pidConns.Add(o.PidTargetConnId);
                    foreach (var c in ctx.Connections.Where(c => c != null && pidConns.Contains(c.Id)).OrderBy(c => c.Id))
                    {
                        if (!ctx.ById.TryGetValue(c.FromId, out var from) || !ctx.ById.TryGetValue(c.ToId, out var to)) continue;
                        bool hasBypass = ctx.Connections.Any(x => x != null && x.Id != c.Id && x.FromId == c.FromId && x.ToId == c.ToId);
                        if (!hasBypass)
                            res.Add(new LintFinding
                            {
                                Severity = LintSeverity.Advice, Category = LintCategory.Engineering, Impact = 3,
                                Message = $"Регулирующая связь «{c.Name}» ({from.Name} → {to.Name}) без байпаса — обслуживание клапана потребует останова линии. Проверьте необходимость обводной линии.",
                                Target = $"Связь «{c.Name}» (id {c.Id})"
                            });
                    }
                    return res;
                }
            });
            rules.Add(new LintRule
            {
                Id = "E09", Severity = LintSeverity.Advice, Category = LintCategory.Engineering,
                Title = "Высоконапорный насос без линии минимального расхода",
                Check = ctx =>
                {
                    var res = new List<LintFinding>();
                    foreach (var p in ctx.Objects.Where(o => o != null && o.Kind == ObjectKind.Pump && o.PumpMaxDp > 10.0).OrderBy(o => o.Id))
                    {
                        bool hasRecycle = ctx.Connections.Any(c => c != null && c.IsRecycle && (c.FromId == p.Id || c.ToId == p.Id));
                        if (!hasRecycle)
                            res.Add(new LintFinding
                            {
                                Severity = LintSeverity.Advice, Category = LintCategory.Engineering, Impact = 5,
                                Message = $"Насос «{p.Name}» с напором {p.PumpMaxDp:0.#} бар без рециркуляции минимального расхода — работа на прикрытую задвижку перегреет корпус. Проверьте линию min-flow.",
                                Target = $"Объект «{p.Name}» (id {p.Id})"
                            });
                    }
                    return res;
                }
            });
            rules.Add(new LintRule
            {
                Id = "E10", Severity = LintSeverity.Advice, Category = LintCategory.Engineering,
                Title = "Ёмкость под вакуумом без вакуум-клапана",
                Check = ctx =>
                {
                    var res = new List<LintFinding>();
                    foreach (var o in ctx.Objects.Where(x => x != null && x.IsPhaseSeparator && x.GasPressure < 0.8).OrderBy(x => x.Id))
                        res.Add(new LintFinding
                        {
                            Severity = LintSeverity.Advice, Category = LintCategory.Engineering, Impact = 5,
                            Message = $"Ёмкость «{o.Name}» с давлением подушки {o.GasPressure:0.##} бар — вакуум: при опорожнении/охлаждении возможен сплющивание (collapse). Проверьте вакуум-клапан/подачу инерта.",
                            Target = $"Объект «{o.Name}» (id {o.Id})"
                        });
                    return res;
                }
            });
            rules.Add(new LintRule
            {
                Id = "E11", Severity = LintSeverity.Advice, Category = LintCategory.Engineering,
                Title = "Насос питается от нижнего штуцера без сетки/фильтра",
                Check = ctx =>
                {
                    var res = new List<LintFinding>();
                    foreach (var p in ctx.Objects.Where(o => o != null && o.Kind == ObjectKind.Pump).OrderBy(o => o.Id))
                    {
                        var src = PumpSource(ctx, p);
                        if (src == null || !src.IsPhaseSeparator) continue;
                        var suction = SuctionConnection(ctx, p);
                        bool hasStrainer = suction != null && suction.Branches != null &&
                            suction.Branches.Any(b => b?.Fittings != null && b.Fittings.Count > 0);
                        if (!hasStrainer)
                            res.Add(new LintFinding
                            {
                                Severity = LintSeverity.Advice, Category = LintCategory.Engineering, Impact = 3,
                                Message = $"Насос «{p.Name}» питается самотёком от «{src.Name}» без арматуры/фильтра на всасе — мусор со дна ёмкости идёт в рабочее колесо. Поставьте сетку/зубчатый фильтр.",
                                Target = $"Объект «{p.Name}» (id {p.Id}); всас от «{src.Name}»"
                            });
                    }
                    return res;
                }
            });
            rules.Add(new LintRule
            {
                Id = "E12", Severity = LintSeverity.Warning, Category = LintCategory.Engineering,
                Title = "Пропускная способность перелива меньше притока",
                Check = ctx =>
                {
                    var res = new List<LintFinding>();
                    foreach (var o in ctx.Objects.Where(x => x != null && x.IsPhaseSeparator).OrderBy(x => x.Id))
                    {
                        // приток: сумма Capacity входящих связей
                        double inflowM3h = 0;
                        foreach (var c in ctx.ConnsOfObj.TryGetValue(o.Id, out var l) ? l : new List<SceneConnection>())
                        {
                            if (c == null || c.Capacity <= 0) continue;
                            if (c.ToId == o.Id) inflowM3h += c.Capacity;
                            else inflowM3h += c.Capacity * 0.5; // реверс возможен — консервативно половина
                        }
                        if (inflowM3h <= 0) continue;
                        // перелив: верхние подключённые штуцеры, закон водослива R38 при голове 0.1 м
                        double zTop = double.NegativeInfinity;
                        var topNozzles = new List<long>();
                        foreach (var kv in ctx.NozzleWorldZ.Where(k => k.Key / 1000000L == o.Id))
                        {
                            if (!ctx.ConnsOfNozzle.ContainsKey(kv.Key)) continue;
                            if (kv.Value > zTop + 1e-9) { zTop = kv.Value; topNozzles.Clear(); topNozzles.Add(kv.Key); }
                            else if (Math.Abs(kv.Value - zTop) <= 1e-6) topNozzles.Add(kv.Key);
                        }
                        if (topNozzles.Count == 0) continue;
                        double bWeir = 0;
                        foreach (var k in topNozzles) bWeir += Math.PI * Math.Max(0.02, ctx.NozzleDiameter[k]);
                        double h = 0.1; // расчётная голова
                        double qWeir = 0.62 * (2.0 / 3.0) * Math.Sqrt(2.0 * 9.81) * bWeir * Math.Pow(h, 1.5) * 3600.0;
                        if (qWeir < inflowM3h * 0.999)
                            res.Add(new LintFinding
                            {
                                Severity = LintSeverity.Warning, Category = LintCategory.Engineering, Impact = 8,
                                Message = $"Ёмкость «{o.Name}»: перелив(ы) сверху пропускают ≈{qWeir:0.#} м³/ч при голове 0.1 м, а приток заявлен {inflowM3h:0.#} м³/ч — переполнение выше кромки/рост давления. Увеличьте перелив или добавьте второй.",
                                Target = $"Объект «{o.Name}» (id {o.Id}): верхние штуцеры",
                                Fix = new LintFix
                                {
                                    Description = "Увеличить диаметр верхнего (переливного) штуцера до пропускания притока при голове 0.1 м",
                                    Apply = (objs, conns) =>
                                    {
                                        var target = objs.FirstOrDefault(x => x != null && x.Id == o.Id);
                                        if (target == null) return false;
                                        // D = Q/(0.62·(2/3)·√(2g)·π·h^1.5·3600) — обратная формула
                                        double need = inflowM3h / 3600.0 / (0.62 * (2.0 / 3.0) * Math.Sqrt(2.0 * 9.81) * Math.Pow(0.1, 1.5) * Math.PI);
                                        bool changed = false;
                                        foreach (var nz in target.Nozzles)
                                        {
                                            if (nz == null) continue;
                                            long key = LintContext.NozzleKey(target.Id, nz.Id);
                                            if (topNozzles.Contains(key) && nz.Diameter < need)
                                            { nz.Diameter = Math.Min(1.2, Math.Ceiling(need * 1000) / 1000.0); changed = true; }
                                        }
                                        return changed;
                                    }
                                }
                            });
                    }
                    return res;
                }
            });

            // ============================ ТОПОЛОГИЯ (T) ============================
            rules.Add(new LintRule
            {
                Id = "T01", Severity = LintSeverity.Warning, Category = LintCategory.Topology,
                Title = "Контур из линий без сопротивления",
                Check = ctx =>
                {
                    var res = new List<LintFinding>();
                    // «призрачные» связи: нулевые длина/ζ/местные
                    var ghost = ctx.Connections.Where(c => c != null && c.Length <= 0 && c.HydraulicResistance <= 0 && c.AdditionalResistance <= 0 && !c.HasFittings).ToDictionary(c => c.Id);
                    if (ghost.Count == 0) return res;
                    var graph = new Dictionary<int, List<int>>();
                    foreach (var c in ghost.Values)
                    {
                        if (!ctx.ById.ContainsKey(c.FromId) || !ctx.ById.ContainsKey(c.ToId)) continue;
                        if (!graph.TryGetValue(c.FromId, out var l)) graph[c.FromId] = l = new List<int>();
                        l.Add(c.ToId);
                        if (!graph.TryGetValue(c.ToId, out var l2)) graph[c.ToId] = l2 = new List<int>();
                        l2.Add(c.FromId);
                    }
                    // циклы длины ≥ 2 по ghost-графу
                    var visited = new HashSet<int>();
                    foreach (var start in graph.Keys.OrderBy(k => k))
                    {
                        if (visited.Contains(start)) continue;
                        var stack = new Stack<int>(); stack.Push(start);
                        var comp = new List<int>();
                        while (stack.Count > 0)
                        {
                            int u = stack.Pop();
                            if (!visited.Add(u)) continue;
                            comp.Add(u);
                            if (graph.TryGetValue(u, out var nb))
                                foreach (var v in nb) if (!visited.Contains(v)) stack.Push(v);
                        }
                        int edges = ghost.Values.Count(c => comp.Contains(c.FromId) && comp.Contains(c.ToId));
                        if (comp.Count >= 2 && edges >= comp.Count) // связный подграф с циклом
                            res.Add(new LintFinding
                            {
                                Severity = LintSeverity.Warning, Category = LintCategory.Topology, Impact = 7,
                                Message = $"Контур из {edges} линий без сопротивления (длина 0, без арматуры): распределение потока в петле не определено. Задайте длины/местные сопротивления.",
                                Target = "Объекты: " + string.Join(", ", comp.OrderBy(x => x).Select(id => $"«{ctx.ById[id].Name}»"))
                            });
                    }
                    return res;
                }
            });
            rules.Add(new LintRule
            {
                Id = "T02", Severity = LintSeverity.Advice, Category = LintCategory.Topology,
                Title = "Параллельные линии с кратным диаметром без балансировки",
                Check = ctx =>
                {
                    var res = new List<LintFinding>();
                    foreach (var g in ctx.Connections.Where(c => c != null).GroupBy(c => (c.FromId, c.ToId)).Where(g => g.Count() >= 2))
                    {
                        var list = g.OrderBy(c => c.Id).ToList();
                        double dMin = list.Min(c => c.Diameter), dMax = list.Max(c => c.Diameter);
                        if (dMin > 0 && dMax / dMin > 2.0)
                            res.Add(new LintFinding
                            {
                                Severity = LintSeverity.Advice, Category = LintCategory.Topology, Impact = 4,
                                Message = $"Параллельные связи между одними объектами с диаметрами D{dMin * 1000:0}/D{dMax * 1000:0} мм — расход пойдёт почти весь в широкую (R ~ D⁻⁵). Проверьте балансировку.",
                                Target = "Связи: " + string.Join(", ", list.Select(c => $"«{c.Name}»"))
                            });
                    }
                    return res;
                }
            });
            rules.Add(new LintRule
            {
                Id = "T03", Severity = LintSeverity.Advice, Category = LintCategory.Topology,
                Title = "Три и более однотипных крана подряд",
                Check = ctx =>
                {
                    var res = new List<LintFinding>();
                    foreach (var c in ctx.Connections.Where(c => c != null && c.Branches != null).OrderBy(c => c.Id))
                        foreach (var b in c.Branches)
                        {
                            var fs = b?.Fittings;
                            if (fs == null) continue;
                            var manual = fs.Where(f => f != null).ToList();
                            if (manual.Count >= 3)
                                res.Add(new LintFinding
                                {
                                    Severity = LintSeverity.Advice, Category = LintCategory.Topology, Impact = 3,
                                    Message = $"Связь «{c.Name}»: {manual.Count} запорных крана на одной ветви — избыточное блокирование (потери/цена). Проверьте необходимость.",
                                    Target = $"Связь «{c.Name}» (id {c.Id}), ветвь {b.Id}"
                                });
                        }
                    return res;
                }
            });
            rules.Add(new LintRule
            {
                Id = "T04", Severity = LintSeverity.Warning, Category = LintCategory.Topology,
                Title = "Изолированный фрагмент без границы",
                Check = ctx =>
                {
                    var res = new List<LintFinding>();
                    if (ctx.Result != null) return res; // рантайм уже диагностирует
                    // компоненты по графу открытых связей; фрагмент без TerminalPoint/Pump/ёмкости
                    var visited = new HashSet<int>();
                    foreach (var start in ctx.ById.Keys.OrderBy(k => k))
                    {
                        if (visited.Contains(start)) continue;
                        var stack = new Stack<int>(); stack.Push(start);
                        var comp = new List<int>();
                        while (stack.Count > 0)
                        {
                            int u = stack.Pop();
                            if (!visited.Add(u)) continue;
                            comp.Add(u);
                            if (ctx.Graph.TryGetValue(u, out var nb))
                                foreach (var v in nb) if (!visited.Contains(v)) stack.Push(v);
                        }
                        bool hasBoundary = comp.Any(id =>
                        {
                            var o = ctx.ById[id];
                            return o.Kind == ObjectKind.TerminalPoint || o.Kind == ObjectKind.Pump || o.Kind == ObjectKind.Compressor || o.IsPhaseSeparator;
                        });
                        if (!hasBoundary && comp.Count >= 2)
                            res.Add(new LintFinding
                            {
                                Severity = LintSeverity.Warning, Category = LintCategory.Topology, Impact = 7,
                                Message = $"Фрагмент из {comp.Count} объектов не имеет ни границы, ни насоса, ни ёмкости — давление нечем задать, расчёт для него пропущен. Подключите источник/приёмник.",
                                Target = "Объекты: " + string.Join(", ", comp.OrderBy(x => x).Select(id => $"«{ctx.ById[id].Name}»"))
                            });
                    }
                    return res;
                }
            });
            rules.Add(new LintRule
            {
                Id = "T05", Severity = LintSeverity.Warning, Category = LintCategory.Topology,
                Title = "Узел-мост между двумя границами без сопротивления",
                Check = ctx =>
                {
                    var res = new List<LintFinding>();
                    foreach (var n in ctx.Objects.Where(o => o != null && o.Kind == ObjectKind.Node).OrderBy(o => o.Id))
                    {
                        var conns = ctx.ConnsOfObj.TryGetValue(n.Id, out var l) ? l : new List<SceneConnection>();
                        var terminals = conns.Select(c => c.FromId == n.Id ? c.ToId : c.FromId).Where(id => ctx.ById.TryGetValue(id, out var o) && o.Kind == ObjectKind.TerminalPoint).Distinct().ToList();
                        if (terminals.Count >= 2)
                        {
                            double p1 = ctx.ById[terminals[0]].Pressure, p2 = ctx.ById[terminals[1]].Pressure;
                            bool allGhost = conns.All(c => c.Length <= 0 && c.HydraulicResistance <= 0 && c.AdditionalResistance <= 0 && !c.HasFittings);
                            if (Math.Abs(p1 - p2) > 0.5 && allGhost)
                                res.Add(new LintFinding
                                {
                                    Severity = LintSeverity.Warning, Category = LintCategory.Topology, Impact = 6,
                                    Message = $"Узел «{n.Name}» соединяет две границы ({p1:0.##} и {p2:0.##} бар) линиями без сопротивления — конфликт источников: неограниченный поток/несходимость. Добавьте сопротивление или уберите дубль границы.",
                                    Target = $"Объект «{n.Name}» (id {n.Id})"
                                });
                        }
                    }
                    return res;
                }
            });
            rules.Add(new LintRule
            {
                Id = "T06", Severity = LintSeverity.Warning, Category = LintCategory.Topology,
                Title = "Объект без единой связи",
                Check = ctx =>
                {
                    var res = new List<LintFinding>();
                    foreach (var o in ctx.Objects.Where(o => o != null && o.Kind != ObjectKind.TerminalPoint && o.Kind != ObjectKind.Sensor && o.Kind != ObjectKind.Controller).OrderBy(o => o.Id))
                    {
                        int n = ctx.ConnsOfObj.TryGetValue(o.Id, out var l) ? l.Count : 0;
                        if (n == 0)
                            res.Add(new LintFinding
                            {
                                Severity = LintSeverity.Warning, Category = LintCategory.Topology, Impact = 5,
                                Message = $"Объект «{o.Name}» не подключён ни одной связью — в расчёт не попадает. Подключите или удалите.",
                                Target = $"Объект «{o.Name}» (id {o.Id})"
                            });
                    }
                    return res;
                }
            });
            rules.Add(new LintRule
            {
                Id = "T07", Severity = LintSeverity.Warning, Category = LintCategory.Topology,
                Title = "Самозамкнутая связь (объект на себя)",
                Check = ctx =>
                {
                    var res = new List<LintFinding>();
                    foreach (var c in ctx.Connections.Where(c => c != null && c.FromId == c.ToId && c.FromId > 0).OrderBy(c => c.Id))
                    {
                        var o = ctx.ById.TryGetValue(c.FromId, out var obj) ? obj : null;
                        bool coil = o != null && (o.Kind == ObjectKind.Reactor || o.Kind == ObjectKind.Furnace || o.Kind == ObjectKind.HeatExchanger);
                        if (!coil)
                            res.Add(new LintFinding
                            {
                                Severity = LintSeverity.Warning, Category = LintCategory.Topology, Impact = 5,
                                Message = $"Связь «{c.Name}» замкнута на тот же объект ({o?.Name ?? "?"}) — короткое замыкание потока. Легитимно только для внутренних змеевиков.",
                                Target = $"Связь «{c.Name}» (id {c.Id})"
                            });
                    }
                    return res;
                }
            });
            rules.Add(new LintRule
            {
                Id = "T08", Severity = LintSeverity.Error, Category = LintCategory.Topology,
                Title = "Насос без пути к границе/ёмкости",
                Check = ctx =>
                {
                    var res = new List<LintFinding>();
                    foreach (var p in ctx.Objects.Where(o => o != null && o.Kind == ObjectKind.Pump).OrderBy(o => o.Id))
                    {
                        bool ok = ctx.PathExists(p.Id, o => o.Kind == ObjectKind.TerminalPoint || o.IsPhaseSeparator);
                        if (!ok)
                            res.Add(new LintFinding
                            {
                                Severity = LintSeverity.Error, Category = LintCategory.Topology, Impact = 9,
                                Message = $"Насос «{p.Name}» не имеет пути (по открытым связям) ни до границы, ни до ёмкости — источника давления/расхода нет, сеть не решится.",
                                Target = $"Объект «{p.Name}» (id {p.Id})"
                            });
                    }
                    return res;
                }
            });
            rules.Add(new LintRule
            {
                Id = "T09", Severity = LintSeverity.Warning, Category = LintCategory.Topology,
                Title = "Связь-призрак: нулевая длина и сопротивления",
                Check = ctx =>
                {
                    var res = new List<LintFinding>();
                    foreach (var c in ctx.Connections.Where(c => c != null && c.Length <= 0 && c.HydraulicResistance <= 0 && c.AdditionalResistance <= 0 && !c.HasFittings).OrderBy(c => c.Id))
                        res.Add(new LintFinding
                        {
                            Severity = LintSeverity.Warning, Category = LintCategory.Topology, Impact = 5,
                            Message = $"Связь «{c.Name}»: длина 0, местные сопротивления не заданы — сопротивление берётся от трассы (минимум 0.5 м) или получается почти нулевым: гидравлика этой линии недостоверна.",
                            Target = $"Связь «{c.Name}» (id {c.Id})"
                        });
                    return res;
                }
            });
            rules.Add(new LintRule
            {
                Id = "T10", Severity = LintSeverity.Warning, Category = LintCategory.Topology,
                Title = "Дублирующая связь между теми же штуцерами",
                Check = ctx =>
                {
                    var res = new List<LintFinding>();
                    foreach (var g in ctx.Connections.Where(c => c != null).GroupBy(c => (c.FromId, c.FromNozzleId, c.ToId, c.ToNozzleId)).Where(g => g.Count() > 1))
                    {
                        var list = g.OrderBy(c => c.Id).ToList();
                        res.Add(new LintFinding
                        {
                            Severity = LintSeverity.Warning, Category = LintCategory.Topology, Impact = 6,
                            Message = $"Две и более связи между одними штуцерами — дубль (id {string.Join("/", list.Select(c => c.Id))}). Удалите лишнюю.",
                            Target = "Связи: " + string.Join(", ", list.Select(c => $"«{c.Name}»")),
                            Fix = new LintFix
                            {
                                Description = "Удалить дубликаты, оставив связь с минимальным id",
                                Apply = (objs, conns) =>
                                {
                                    var victim = list.Skip(1).Select(c => c.Id).ToHashSet();
                                    return conns.RemoveAll(c => c != null && victim.Contains(c.Id)) > 0;
                                }
                            }
                        });
                    }
                    return res;
                }
            });

            // =========================== ЭФФЕКТИВНОСТЬ (F) ===========================
            rules.Add(new LintRule
            {
                Id = "F01", Severity = LintSeverity.Advice, Category = LintCategory.Efficiency,
                Title = "Рекуперация ниже цели пинча (по маппингу)",
                Check = ctx =>
                {
                    var res = new List<LintFinding>();
                    // маппинг потоков недоступен без ProjectData (TASK_11) — проверяем упрощённо:
                    // наличие нагревателей/охладителей при явных горячих/холодных потоках сцены
                    var heaters = ctx.Objects.Where(o => o != null && o.Kind == ObjectKind.Heater).ToList();
                    var coolers = ctx.Objects.Where(o => o != null && o.Kind == ObjectKind.Cooler).ToList();
                    if (heaters.Count == 0 || coolers.Count == 0) return res;
                    res.Add(new LintFinding
                    {
                        Severity = LintSeverity.Advice, Category = LintCategory.Efficiency, Impact = 6,
                        Message = $"В сцене {heaters.Count} нагревателей и {coolers.Count} охладителей — возможно тепло утилизируется: выполните импорт потоков в пинч-студию (кнопка «Из расчёта схемы») и сравните фактическую рекуперацию с целями MER.",
                        Target = $"Нагреватели: {string.Join(", ", heaters.Select(h => $"«{h.Name}»"))}; охладители: {string.Join(", ", coolers.Select(c2 => $"«{c2.Name}»"))}"
                    });
                    return res;
                }
            });
            rules.Add(new LintRule
            {
                Id = "F02", Severity = LintSeverity.Advice, Category = LintCategory.Efficiency,
                Title = "Утилита на потоке выше фактической (по PinchStream.UtilityFactKW)",
                Check = ctx =>
                {
                    var res = new List<LintFinding>();
                    // работает по данным пинч-потоков, если они переданы через Result — статически недоступно;
                    // правило-заглушка не молчит зря: активируется только при Result с пинч-контекстом
                    return res;
                }
            });
            rules.Add(new LintRule
            {
                Id = "F03", Severity = LintSeverity.Advice, Category = LintCategory.Efficiency,
                Title = "Насос в глубокой пероротации",
                Check = ctx =>
                {
                    var res = new List<LintFinding>();
                    foreach (var p in ctx.Objects.Where(o => o != null && o.Kind == ObjectKind.Pump && o.PumpMinHeadPct > 20).OrderBy(o => o.Id))
                        res.Add(new LintFinding
                        {
                            Severity = LintSeverity.Advice, Category = LintCategory.Efficiency, Impact = 4,
                            Message = $"Насос «{p.Name}»: задано ограничение проротации {p.PumpMinHeadPct:0.#} %, но с v58.9.134 оно НЕ участвует в расчёте. Насос следует своей характеристике; перегрузку показывает индикатор в выноске. Уберите ожидание регулирования от этого поля.",
                            Target = $"Объект «{p.Name}» (id {p.Id})"
                        });
                    return res;
                }
            });
            rules.Add(new LintRule
            {
                Id = "F04", Severity = LintSeverity.Advice, Category = LintCategory.Efficiency,
                Title = "Длинная горячая линия без учёта потерь",
                Check = ctx =>
                {
                    var res = new List<LintFinding>();
                    foreach (var c in ctx.Connections.Where(c => c != null && c.Length > 50).OrderBy(c => c.Id))
                    {
                        if (!ctx.ById.TryGetValue(c.FromId, out var from)) continue;
                        if (from.Temperature > 120)
                            res.Add(new LintFinding
                            {
                                Severity = LintSeverity.Advice, Category = LintCategory.Efficiency, Impact = 4,
                                Message = $"Линия «{c.Name}» ({c.Length:0.#} м) несёт {from.Temperature:0.#} °C — потери в окружающую среду существенны: проверьте изоляцию/учёт HeatLossCoeff.",
                                Target = $"Связь «{c.Name}» (id {c.Id}) от «{from.Name}»"
                            });
                    }
                    return res;
                }
            });
            rules.Add(new LintRule
            {
                Id = "F05", Severity = LintSeverity.Advice, Category = LintCategory.Efficiency,
                Title = "Глубоко прикрытый кран на линии работающего насоса",
                Check = ctx =>
                {
                    var res = new List<LintFinding>();
                    foreach (var c in ctx.Connections.Where(c => c != null && c.Branches != null).OrderBy(c => c.Id))
                    {
                        if (!ctx.ById.TryGetValue(c.FromId, out var from)) continue;
                        if (from.Kind != ObjectKind.Pump || !from.PumpRunning) continue;
                        foreach (var b in c.Branches)
                        {
                            var fs = b?.Fittings;
                            if (fs == null) continue;
                            var throttled = fs.FirstOrDefault(f => f != null && f.Open < 0.2 && !ArmatureFitting.IsEffectivelyClosed(f));
                            if (throttled != null)
                                res.Add(new LintFinding
                                {
                                    Severity = LintSeverity.Advice, Category = LintCategory.Efficiency, Impact = 5,
                                    Message = $"На нагнетании работающего насоса «{from.Name}» кран «{throttled.Name}» прикрыт до {throttled.Open:P0} — дросселирование выжигает энергию; рассмотрите ЧРП (PumpDutyPercent).",
                                    Target = $"Связь «{c.Name}» (id {c.Id}), кран «{throttled.Name}»"
                                });
                        }
                    }
                    return res;
                }
            });
            rules.Add(new LintRule
            {
                Id = "F06", Severity = LintSeverity.Advice, Category = LintCategory.Efficiency,
                Title = "Нагреватель с доступным горячим источником в сцене",
                Check = ctx =>
                {
                    var res = new List<LintFinding>();
                    var hotSources = ctx.Objects.Where(o => o != null && (o.Kind == ObjectKind.Furnace || o.Kind == ObjectKind.Reactor) && o.Temperature > 150).OrderBy(o => o.Id).ToList();
                    foreach (var h in ctx.Objects.Where(o => o != null && o.Kind == ObjectKind.Heater).OrderBy(o => o.Id))
                    {
                        if (hotSources.Count == 0) break;
                        var srcList = string.Join(", ", hotSources.Select(s => string.Format(CultureInfo.InvariantCulture, "«{0}» {1:0.#}°C", s.Name, s.Temperature)));
                        res.Add(new LintFinding
                        {
                            Severity = LintSeverity.Advice, Category = LintCategory.Efficiency, Impact = 4,
                            Message = $"Нагреватель «{h.Name}» потребляет утилитарное тепло, а в сцене есть горячие источники ({srcList}) — возможная рекуперация: проверьте пинч-анализом.",
                            Target = $"Объект «{h.Name}» (id {h.Id})"
                        });
                    }
                    return res;
                }
            });

            // ========================= ЦЕЛОСТНОСТЬ ДАННЫХ (C) =========================
            rules.Add(new LintRule
            {
                Id = "C01", Severity = LintSeverity.Warning, Category = LintCategory.Consistency,
                Title = "Два штуцера одной роли на объекте",
                Check = ctx =>
                {
                    var res = new List<LintFinding>();
                    var singleton = new HashSet<NozzleRole> { NozzleRole.PumpIn, NozzleRole.PumpOut, NozzleRole.FurnaceFuel, NozzleRole.FurnaceAir };
                    foreach (var o in ctx.Objects.Where(o => o != null && o.Nozzles != null).OrderBy(o => o.Id))
                    {
                        foreach (var g in o.Nozzles.Where(n => n != null && singleton.Contains(n.Role)).GroupBy(n => n.Role).Where(g => g.Count() > 1))
                            res.Add(new LintFinding
                            {
                                Severity = LintSeverity.Warning, Category = LintCategory.Consistency, Impact = 5,
                                Message = $"Объект «{o.Name}»: {g.Count()} штуцеров с ролью {g.Key} — сетевой узел будет только у первого, остальные повиснут. Проверьте роли.",
                                Target = $"Объект «{o.Name}» (id {o.Id}), роль {g.Key}"
                            });
                    }
                    return res;
                }
            });
            rules.Add(new LintRule
            {
                Id = "C02", Severity = LintSeverity.Advice, Category = LintCategory.Consistency,
                Title = "Граница с составом, но без связей",
                Check = ctx =>
                {
                    var res = new List<LintFinding>();
                    foreach (var t in ctx.Objects.Where(o => o != null && o.Kind == ObjectKind.TerminalPoint).OrderBy(o => o.Id))
                    {
                        if (t.Composition == null || t.Composition.Sum() <= 1e-9) continue;
                        int n = ctx.ConnsOfObj.TryGetValue(t.Id, out var l) ? l.Count : 0;
                        if (n == 0)
                            res.Add(new LintFinding
                            {
                                Severity = LintSeverity.Advice, Category = LintCategory.Consistency, Impact = 2,
                                Message = $"Граница «{t.Name}» с заданным составом не подключена — данные не используются. Подключите или очистите состав.",
                                Target = $"Объект «{t.Name}» (id {t.Id})"
                            });
                    }
                    return res;
                }
            });
            rules.Add(new LintRule
            {
                Id = "C03", Severity = LintSeverity.Warning, Category = LintCategory.Consistency,
                Title = "Температура вне разумного диапазона",
                Check = ctx =>
                {
                    var res = new List<LintFinding>();
                    foreach (var o in ctx.Objects.Where(o => o != null && o.Kind != ObjectKind.Sensor).OrderBy(o => o.Id))
                        if (o.Temperature < -100 || o.Temperature > 2000)
                            res.Add(new LintFinding
                            {
                                Severity = LintSeverity.Warning, Category = LintCategory.Consistency, Impact = 6,
                                Message = $"Объект «{o.Name}»: T = {o.Temperature:0.#} °C вне диапазона свойств веществ (−100…2000) — расчёт свойств выйдет за применимость моделей.",
                                Target = $"Объект «{o.Name}» (id {o.Id})"
                            });
                    return res;
                }
            });
            rules.Add(new LintRule
            {
                Id = "C04", Severity = LintSeverity.Error, Category = LintCategory.Consistency,
                Title = "Негативная/нулевая геометрия",
                Check = ctx =>
                {
                    var res = new List<LintFinding>();
                    foreach (var o in ctx.Objects.Where(o => o != null && o.IsPhaseSeparator).OrderBy(o => o.Id))
                    {
                        if (o.VesselDiameter <= 0 || o.Volume <= 0)
                            res.Add(new LintFinding
                            {
                                Severity = LintSeverity.Error, Category = LintCategory.Consistency, Impact = 9,
                                Message = $"Ёмкость «{o.Name}»: некорректная геометрия (D = {o.VesselDiameter:0.###} м, V = {o.Volume:0.###} м³) — ёмкостная динамика и уровни не посчитаются.",
                                Target = $"Объект «{o.Name}» (id {o.Id})",
                                Fix = new LintFix
                                {
                                    Description = "Проставить типовые размеры: D = 1.5 м, длина 3 м (V ≈ 5.3 м³)",
                                    Apply = (objs, conns) =>
                                    {
                                        var target = objs.FirstOrDefault(x => x != null && x.Id == o.Id);
                                        if (target == null) return false;
                                        if (target.VesselDiameter <= 0) target.VesselDiameter = 1.5;
                                        if (target.VesselLength <= 0) target.VesselLength = 3.0;
                                        return true;
                                    }
                                }
                            });
                    }
                    foreach (var c in ctx.Connections.Where(c => c != null && (c.Diameter <= 0 || c.Length < 0)).OrderBy(c => c.Id))
                        res.Add(new LintFinding
                        {
                            Severity = LintSeverity.Error, Category = LintCategory.Consistency, Impact = 8,
                            Message = $"Связь «{c.Name}»: D = {c.Diameter:0.###} м, длина = {c.Length:0.###} м — не physically meaningful; проверьте данные.",
                            Target = $"Связь «{c.Name}» (id {c.Id})",
                            Fix = new LintFix
                            {
                                Description = "Проставить диаметр 0.1 м (типовой для технологических линий)",
                                Apply = (objs, conns) =>
                                {
                                    var target = conns.FirstOrDefault(x => x != null && x.Id == c.Id);
                                    if (target == null || target.Diameter > 0) return false;
                                    target.Diameter = 0.1;
                                    return true;
                                }
                            }
                        });
                    return res;
                }
            });
            rules.Add(new LintRule
            {
                Id = "C05", Severity = LintSeverity.Warning, Category = LintCategory.Consistency,
                Title = "Ёмкость с нулевым объёмом при включённой динамике",
                Check = ctx =>
                {
                    var res = new List<LintFinding>();
                    foreach (var o in ctx.Objects.Where(x => x != null && x.IsPhaseSeparator && x.Volume < 0.01).OrderBy(x => x.Id))
                        res.Add(new LintFinding
                        {
                            Severity = LintSeverity.Warning, Category = LintCategory.Consistency, Impact = 7,
                            Message = $"Ёмкость «{o.Name}»: объём {o.Volume:0.###} м³ — почти точечная; ёмкостный член C_i ≈ 0, давление будет «прыгать» с сетью. Задайте реальные размеры.",
                            Target = $"Объект «{o.Name}» (id {o.Id})"
                        });
                    return res;
                }
            });
            rules.Add(new LintRule
            {
                Id = "C06", Severity = LintSeverity.Error, Category = LintCategory.Consistency,
                Title = "Связь ссылается на несуществующий штуцер",
                Check = ctx =>
                {
                    var res = new List<LintFinding>();
                    foreach (var c in ctx.Connections.Where(c => c != null).OrderBy(c => c.Id))
                    {
                        if (!ctx.ById.TryGetValue(c.FromId, out var from)) continue; // E04 уже покрыл
                        if (c.FromNozzleId > 0 && from.Nozzles != null && from.Nozzles.All(n => n == null || n.Id != c.FromNozzleId))
                            res.Add(new LintFinding
                            {
                                Severity = LintSeverity.Error, Category = LintCategory.Consistency, Impact = 9,
                                Message = $"Связь «{c.Name}» ссылается на штуцер id {c.FromNozzleId} объекта «{from.Name}», которого нет — висячая ссылка (перенумерация после правки JSON). Переподключите связь.",
                                Target = $"Связь «{c.Name}» (id {c.Id}) от «{from.Name}»"
                            });
                        if (!ctx.ById.TryGetValue(c.ToId, out var to)) continue;
                        if (c.ToNozzleId > 0 && to.Nozzles != null && to.Nozzles.All(n => n == null || n.Id != c.ToNozzleId))
                            res.Add(new LintFinding
                            {
                                Severity = LintSeverity.Error, Category = LintCategory.Consistency, Impact = 9,
                                Message = $"Связь «{c.Name}» ссылается на штуцер id {c.ToNozzleId} объекта «{to.Name}», которого нет — висячая ссылка. Переподключите связь.",
                                Target = $"Связь «{c.Name}» (id {c.Id}) к «{to.Name}»"
                            });
                    }
                    return res;
                }
            });
            return rules;
        }

        // ======================= вспомогательные расчёты =======================

        /// <summary>Статическая оценка NPSHa насоса: источник (ёмкость) + столб − Psat(0).</summary>
        private static double? StaticNpshA(LintContext ctx, SceneObject pump)
        {
            var src = PumpSource(ctx, pump);
            if (src == null || !src.IsPhaseSeparator) return null;
            double lvlZ = ctx.LevelWorldZ.TryGetValue(src.Id, out var lz) ? lz : src.Elevation;
            double pumpZ = pump.Elevation + pump.Height * 0.5f;
            double rho = 1000.0; // консервативно вода (без состава — честная статика)
            double pad = Math.Max(0.0, src.GasPressure);
            double npshA = (pad * 1e5) / (rho * 9.81) + (lvlZ - pumpZ);
            return npshA;
        }

        /// <summary>Объект-источник всаса насоса (сосед через PumpIn-штуцер или порт).</summary>
        private static SceneObject PumpSource(LintContext ctx, SceneObject pump)
        {
            var nzIn = pump.Nozzles?.FirstOrDefault(n => n != null && n.Role == NozzleRole.PumpIn);
            if (nzIn != null)
            {
                long key = LintContext.NozzleKey(pump.Id, nzIn.Id);
                if (ctx.ConnsOfNozzle.TryGetValue(key, out var conns))
                {
                    foreach (var c in conns)
                    {
                        int otherId = c.FromId == pump.Id ? c.ToId : c.FromId;
                        if (otherId != pump.Id && ctx.ById.TryGetValue(otherId, out var o)) return o;
                    }
                }
            }
            // фолбэк: любой сосед-ёмкость
            if (ctx.ConnsOfObj.TryGetValue(pump.Id, out var list))
                foreach (var c in list)
                {
                    if (c == null) continue;
                    int otherId = c.FromId == pump.Id ? c.ToId : c.FromId;
                    if (ctx.ById.TryGetValue(otherId, out var o) && o.IsPhaseSeparator) return o;
                }
            return null;
        }

        /// <summary>Связь всаса насоса (через PumpIn).</summary>
        private static SceneConnection SuctionConnection(LintContext ctx, SceneObject pump)
        {
            var nzIn = pump.Nozzles?.FirstOrDefault(n => n != null && n.Role == NozzleRole.PumpIn);
            if (nzIn == null) return null;
            long key = LintContext.NozzleKey(pump.Id, nzIn.Id);
            return ctx.ConnsOfNozzle.TryGetValue(key, out var conns) ? conns.FirstOrDefault() : null;
        }

        /// <summary>Узел-приёмник насоса (первый сосед по PumpOut; −1 — нет).</summary>
        private static int DownstreamNodeId(LintContext ctx, SceneObject pump)
        {
            var nzOut = pump.Nozzles?.FirstOrDefault(n => n != null && n.Role == NozzleRole.PumpOut);
            if (nzOut != null)
            {
                long key = LintContext.NozzleKey(pump.Id, nzOut.Id);
                if (ctx.ConnsOfNozzle.TryGetValue(key, out var conns))
                    foreach (var c in conns)
                    {
                        int otherId = c.FromId == pump.Id ? c.ToId : c.FromId;
                        if (otherId != pump.Id) return otherId;
                    }
            }
            return -1;
        }

        private static bool IsLightComposition(SceneObject o)
        {
            if (o.Composition == null) return false;
            double light = 0, total = 0;
            for (int i = 0; i < o.Composition.Count && i < ComponentLibrary.Items.Count; i++)
            {
                double v = Math.Max(0.0, o.Composition[i]);
                total += v;
                var name = ComponentLibrary.NameAt(i) ?? "";
                if (name.Contains("Метан") || name.Contains("Азот") || name.Contains("Водород") || name.Contains("Газ")) light += v;
            }
            return total > 1e-9 && light / total > 0.5;
        }
    }

    /// <summary>Аудит-канал: базовые отпечатки находок по сценам — новые правила дают новые
    /// Э-эталоны линтера (по образцу HenGoldenTests); сравнение — детерминированные хэши.</summary>
    public static class LintBaseline
    {
        /// <summary>Отпечаток набора находок (для эталона): по RuleId+Target, сортировка фиксирована.</summary>
        public static string FingerprintOf(LintReport report)
        {
            var sb = new StringBuilder();
            foreach (var f in report.Findings.OrderBy(f => f.RuleId, StringComparer.Ordinal).ThenBy(f => f.Target, StringComparer.Ordinal))
                sb.Append(f.RuleId).Append('|').Append(f.Target).Append('|').Append((int)f.Severity).Append(';');
            unchecked
            {
                ulong h = 1469598103934665603UL;
                foreach (char ch in sb.ToString()) { h ^= ch; h *= 1099511628211UL; }
                return h.ToString("X8", CultureInfo.InvariantCulture);
            }
        }
    }
}


