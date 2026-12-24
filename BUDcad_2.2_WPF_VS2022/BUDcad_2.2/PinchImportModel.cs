

// ============================================================================
// Сп2 (TASK_10, Р-16): кураторский импорт пинча — НЕ-UI ЯДРО мастера.
// Всё, что не касается контролов: маппинг (сериализация в JSON проекта),
// извлечение потоков из сохранённого расчёта схемы (снимок гидравлики в JSON),
// валидация маппинга, шкала отклонений 5/10%, карточка целей (через НАСТОЯЩИЙ
// PinchEngine: Target → Design → MergePass + HenLayoutBuilder для минимальных
// утилит по ветвям), plain-language формулировки (У3) и палитра статусов
// с проверкой контраста WCAG 2.1 AA. UI-часть — PinchImportWizard.cs.
// Формулы извлечения потоков — перенос PinchStudio.ImportFromScene r46 без
// изменений математики; InvariantCulture во всех числовых форматах.
// ============================================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Text;

namespace TechScheme
{
    /// <summary>Одна строка маппинга: поток пинча ↔ трубопровод схемы (рёбра сцены).</summary>
    public class PinchStreamMapData
    {
        /// <summary>Имя потока пинча (видно в таблице «Потоки»).</summary>
        public string StreamName { get; set; } = "";
        public bool IsHot { get; set; }
        /// <summary>ConnId трубопровода схемы; -1 = поток без сопоставления.</summary>
        public int ConnectionId { get; set; } = -1;
        /// <summary>Имя трубопровода на момент маппинга (для читаемости JSON).</summary>
        public string ConnectionName { get; set; } = "";
        /// <summary>Добавлен ли поток в пинч-анализ (снимаемый чекбокс мастера).</summary>
        public bool Included { get; set; } = true;
    }

    /// <summary>
    /// Маппинг пинч-импорта сцены. Сохраняется в JSON проекта (ProjectData.PinchMapping);
    /// старые проекты без узла «PinchMapping» читаются без ошибок (поле = null → пустой маппинг).
    /// </summary>
    public class PinchMappingData
    {
        public int Version { get; set; } = 1;
        /// <summary>Файл сцены, из которого делался импорт (для информации и предзаполнения).</summary>
        public string SceneFile { get; set; } = "";
        public List<PinchStreamMapData> Streams { get; set; } = new List<PinchStreamMapData>();
        public bool IsEmpty { get { return Streams == null || Streams.Count == 0; } }

        public PinchMappingData Clone()
        {
            var c = new PinchMappingData { Version = Version, SceneFile = SceneFile ?? "" };
            if (Streams != null)
                foreach (var s in Streams)
                    if (s != null)
                        c.Streams.Add(new PinchStreamMapData
                        {
                            StreamName = s.StreamName ?? "", IsHot = s.IsHot,
                            ConnectionId = s.ConnectionId, ConnectionName = s.ConnectionName ?? "",
                            Included = s.Included,
                        });
            return c;
        }
    }

    /// <summary>Трубопровод сохранённого расчёта схемы — кандидат в потоки пинча.</summary>
    public class PinchSceneFlow
    {
        public int ConnectionId { get; set; } = -1;
        public string ConnectionName { get; set; } = "";
        /// <summary>Расход, м³/с (со знаком, как в расчёте схемы).</summary>
        public double Q { get; set; }
        /// <summary>Температуры концов, °C; null = не рассчитана.</summary>
        public double? TIn { get; set; }
        public double? TOut { get; set; }
        /// <summary>true = охлаждается (горячий поток), false = нагревается (холодный).</summary>
        public bool IsHot { get; set; }
        /// <summary> m·cp, кВт/°C.</summary>
        public double CpKW { get; set; }
        public double RhoKgM3 { get; set; }
        public double CpMassKJkgK { get; set; }
        /// <summary>Годен для пинч-анализа (те же правила, что были в прямом импорте r46).</summary>
        public bool Eligible { get; set; }
        /// <summary>Plain-language причина, почему трубопровод не годится (когда !Eligible).</summary>
        public string SkipReason { get; set; } = "";
    }

    /// <summary>Валидация маппинга: полнота и корректность, формулировки — plain-language (У3).</summary>
    public static class PinchMappingValidator
    {
        /// <summary>Сообщения по маппингу и потокам сцены; пустой список — полное сопоставление без замечаний.</summary>
        public static List<string> Validate(PinchMappingData mapping, List<PinchSceneFlow> flows)
        {
            var msgs = new List<string>();
            if (mapping == null || mapping.Streams == null) return msgs;

            // один трубопровод дважды
            var dupIds = mapping.Streams
                .Where(s => s != null && s.ConnectionId >= 0)
                .GroupBy(s => s.ConnectionId)
                .Where(g => g.Count() > 1);
            foreach (var g in dupIds)
                msgs.Add(string.Format(CultureInfo.InvariantCulture,
                    "Трубопровод №{0} указан в сопоставлении дважды и более — проверьте список.", g.Key));

            // записи маппинга без пары в схеме
            var sceneIds = new HashSet<int>((flows ?? new List<PinchSceneFlow>()).Select(f => f.ConnectionId));
            foreach (var s in mapping.Streams)
                if (s != null && s.ConnectionId >= 0 && !sceneIds.Contains(s.ConnectionId))
                    msgs.Add(string.Format(CultureInfo.InvariantCulture,
                        "Трубопровод №{0} («{1}») из сохранённого сопоставления в схеме не найден — запись не используется.",
                        s.ConnectionId, s.ConnectionName));

            // полнота: пригодные трубопроводы не добавлены в пинч-анализ
            var mapped = mapping.Streams.Where(s => s != null).Select(s => s.ConnectionId).ToHashSet();
            foreach (var f in flows ?? new List<PinchSceneFlow>())
            {
                if (!f.Eligible) continue;
                if (mapped.Contains(f.ConnectionId))
                {
                    var rec = mapping.Streams.FirstOrDefault(s => s.ConnectionId == f.ConnectionId);
                    if (rec != null && rec.Included) continue;
                }
                msgs.Add(string.Format(CultureInfo.InvariantCulture,
                    "Трубопровод «{0}» подходит для анализа (нагрев/охлаждение ≥ 2 °C), но не добавлен в пинч-анализ — расчёт будет неполным.",
                    f.ConnectionName));
            }

            // одинаковые имена потоков пинча (мешают расчёту целей по потокам)
            var dupNames = mapping.Streams
                .Where(s => s != null && !string.IsNullOrEmpty(s.StreamName))
                .GroupBy(s => s.StreamName, StringComparer.Ordinal)
                .Where(g => g.Count() > 1);
            foreach (var g in dupNames)
                msgs.Add(string.Format(CultureInfo.InvariantCulture,
                    "Два потока называются одинаково «{0}» — имена будут автоматически различены.", g.Key));
            return msgs;
        }

        /// <summary>Сводка полноты: «Сопоставлено X из Y подходящих».</summary>
        public static string Summary(PinchMappingData mapping, List<PinchSceneFlow> flows)
        {
            int eligible = (flows ?? new List<PinchSceneFlow>()).Count(f => f.Eligible);
            int included = 0;
            if (mapping != null && mapping.Streams != null)
                included = mapping.Streams.Count(s => s != null && s.Included && s.ConnectionId >= 0
                    && flows != null && flows.Any(f => f.ConnectionId == s.ConnectionId && f.Eligible));
            return string.Format(CultureInfo.InvariantCulture, "Сопоставлено: {0} из {1} подходящих.", included, eligible);
        }
    }

    /// <summary>Шкала отклонений (У1): В норме (≤ 5%) / Отклонение 5–10% / Нарушение >10%; без данных — своя градация.</summary>
    public enum PinchDeviationStatus { Ok, Warn, Error, NoData }

    /// <summary>Зазор в пинче (У2): = ΔTmin — норма (Info); < ΔTmin — нарушение (Warning); пинча нет — не проверяется.</summary>
    public enum PinchGapStatus { Ok, Violated, None }

    /// <summary>Границы шкалы и вычисление отклонения; границы — включительно (5,0 — ещё норма, 10,0 — ещё отклонение).</summary>
    public static class PinchDeviationScale
    {
        public const double OkMaxPct = 5.0;
        public const double WarnMaxPct = 10.0;

        public static PinchDeviationStatus Classify(double deviationPct)
        {
            // Допуск 1e-9 — машинная погрешность деления: 5,0 должно остаться «в норме»,
            // а не уйти в «отклонение» из-за 5.000000000000001 (границы — включительно).
            double a = Math.Abs(deviationPct);
            if (a <= OkMaxPct + 1e-9) return PinchDeviationStatus.Ok;
            if (a <= WarnMaxPct + 1e-9) return PinchDeviationStatus.Warn;
            return PinchDeviationStatus.Error;
        }

        /// <summary>Отклонение, %: (факт − цель)·100/цель. Цель ≤ 0 или нет данных — NaN (не определено).</summary>
        public static double ComputeDeviationPct(double factKW, double targetKW)
        {
            if (double.IsNaN(factKW) || double.IsNaN(targetKW)) return double.NaN;
            if (targetKW > 1e-9) return (factKW - targetKW) * 100.0 / targetKW;
            return double.NaN;
        }

        /// <summary>Текст статуса (У1: цвет ячейки + текст, БЕЗ эмодзи).</summary>
        public static string Text(PinchDeviationStatus s)
        {
            switch (s)
            {
                case PinchDeviationStatus.Ok: return "В норме";
                case PinchDeviationStatus.Warn: return "Отклонение 5–10%";
                case PinchDeviationStatus.Error: return "Нарушение >10%";
                default: return "Нет данных";
            }
        }
    }

    /// <summary>Строка карточки целей: целевые показатели одного потока.</summary>
    public class PinchStreamTarget
    {
        public string StreamName { get; set; } = "";
        public bool IsHot { get; set; }
        public double Ts { get; set; }
        public double Tt { get; set; }
        public double CpKW { get; set; }
        /// <summary>Нагрузка потока Q = |ΔT|·CP, кВт (по накопленной оси сетчатой — «Накопленная тепловая нагрузка, кВт»).</summary>
        public double DutyKW { get; set; }
        /// <summary>Цель по утилите, кВт: холодному потоку — минимальный догрев (горячая утилита), горячему — минимальное охлаждение.</summary>
        public double TargetUtilityKW { get; set; }
        /// <summary>Фактическая нагрузка утилиты, кВт; NaN = не задано.</summary>
        public double FactUtilityKW { get; set; } = double.NaN;
        /// <summary>Отклонение факта от цели, % (со знаком: + перерасход); NaN = не определено.</summary>
        public double DeviationPct { get; set; } = double.NaN;
        public PinchDeviationStatus Status { get; set; } = PinchDeviationStatus.NoData;
        /// <summary>Plain-language пояснение статуса (У3).</summary>
        public string Note { get; set; } = "";
    }

    /// <summary>Карточка целей: цели по потокам + сводка таргетинга + статус зазора в пинче (У2).</summary>
    public class PinchTargetCard
    {
        public List<PinchStreamTarget> Streams { get; } = new List<PinchStreamTarget>();
        public double DTmin;
        public double QHmin = double.NaN;
        public double QCmin = double.NaN;
        public double PinchHot = double.NaN;
        public double PinchCold = double.NaN;
        public bool HasPinch;
        /// <summary>Зазор в пинче (фактические оси), °C; NaN = пинча нет.</summary>
        public double GapC = double.NaN;
        public PinchGapStatus GapStatus = PinchGapStatus.None;
        /// <summary>Рассчитаны ли цели (таргетинг валиден).</summary>
        public bool Valid;
        /// <summary>Подпись оси X сетчатой (согласовано с HenLayout): «Накопленная тепловая нагрузка, кВт» либо fallback.</summary>
        public string AxisTitle = "";
        /// <summary>Plain-language сводка и предупреждения (У3).</summary>
        public List<string> Notes { get; } = new List<string>();
    }

    /// <summary>Не-UI логика мастер-импорта: извлечение потоков из сцены, кейс-файл, карточка целей.</summary>
    public static class PinchImportLogic
    {
        public const int MaxStreams = 40;   // лимит прямого импорта r46 сохранён

        /// <summary>
        /// Трубопроводы сохранённого расчёта схемы (ProjectData.HydSnapshot) — кандидаты в потоки пинча.
        /// Формулы — перенос PinchStudio.ImportFromScene r46 (cp из состава узла-истока, ρ —
        /// HydraulicEngine.CalculateDensity, запасные значения 4,18 кДж/(кг·К) и 1000 кг/м³).
        /// </summary>
        public static List<PinchSceneFlow> SceneFlows(ProjectData data)
        {
            var list = new List<PinchSceneFlow>();
            if (data == null || data.HydSnapshot == null || data.HydSnapshot.Edges == null) return list;
            var nodes = new Dictionary<string, NodeStateData>();
            if (data.HydSnapshot.Nodes != null)
                foreach (var n in data.HydSnapshot.Nodes)
                    if (n != null && n.Key != null) nodes[n.Key] = n;
            foreach (var e in data.HydSnapshot.Edges)
            {
                if (e == null) continue;
                var f = new PinchSceneFlow
                {
                    ConnectionId = e.ConnId,
                    ConnectionName = e.Name ?? "",
                    Q = e.Q,
                    TIn = e.TIn,
                    TOut = e.TOut,
                };
                list.Add(f);   // возвращаются ВСЕ трубопроводы: не годен — с причиной (кураторский показ)
                if (Math.Abs(e.Q) <= 1e-9) { f.SkipReason = "не течёт — нулевой расход"; continue; }
                if (!e.TIn.HasValue || !e.TOut.HasValue
                    || double.IsNaN(e.TIn.Value) || double.IsNaN(e.TOut.Value))
                { f.SkipReason = "температуры на концах не рассчитаны"; continue; }
                double tIn = e.TIn.Value, tOut = e.TOut.Value;
                if (Math.Abs(tOut - tIn) < 2.0) { f.SkipReason = "почти не меняет температуру (менее 2 °C)"; continue; }

                nodes.TryGetValue(e.NodeAKey ?? "", out var nodeA);
                double[] mole = nodeA == null ? null : nodeA.Mole;
                bool hasMole = mole != null && mole.Sum() > 1e-9;
                double cp = 4.18;
                if (hasMole)
                {
                    var w = TemperaturePropagator.MassFromMole(mole);
                    if (w != null)
                    {
                        double c = 0;
                        for (int i = 0; i < w.Length && i < ComponentLibrary.Items.Count; i++)
                            if (w[i] > 0) c += w[i] * ComponentLibrary.Items[i].HeatCapacityMass(tIn);
                        if (c > 0.5) cp = c;
                    }
                }
                double rho = 1000.0;
                if (hasMole)
                    rho = HydraulicEngine.CalculateDensity(mole, tIn, nodeA.P ?? 1.0);
                double massFlowKgS = Math.Abs(e.Q) * rho;
                double cpKW = massFlowKgS * cp;
                if (cpKW < 1e-6) { f.SkipReason = "нулевая теплоёмкость массового потока"; continue; }

                f.IsHot = tIn > tOut;
                f.CpKW = cpKW;
                f.RhoKgM3 = rho;
                f.CpMassKJkgK = cp;
                f.Eligible = true;
            }
            return list;
        }

        /// <summary>Поток пинча из трубопровода сцены (заметка — как в прямом импорте r46, InvariantCulture).</summary>
        public static PinchStream BuildStream(PinchSceneFlow f, string streamName)
        {
            if (f == null) return null;
            return new PinchStream
            {
                Name = streamName,
                IsHot = f.IsHot,
                Ts = f.TIn ?? 0,
                Tt = f.TOut ?? 0,
                CpKW = f.CpKW,
                Note = string.Format(CultureInfo.InvariantCulture,
                    "из схемы: {0:0.##} м³/ч, ρ={1:0} кг/м³, cp={2:0.#}",
                    Math.Abs(f.Q) * 3600.0, f.RhoKgM3, f.CpMassKJkgK),
            };
        }

        /// <summary>
        /// Кейс-файл (Kliche): потоки кейса переносят цены и фактические нагрузки утилит на
        /// одноимённые потоки схемы; записи кейса без пары добавляются отдельными потоками
        /// (как «Загрузить из клешё…»), чтобы данные кейса не терялись.
        /// </summary>
        public static List<string> MergeKliche(List<PinchStream> streams, List<PinchStream> klicheStreams)
        {
            var warnings = new List<string>();
            if (streams == null || klicheStreams == null || klicheStreams.Count == 0) return warnings;
            var byName = streams.ToDictionary(s => s.Name, StringComparer.Ordinal);
            foreach (var k in klicheStreams)
            {
                if (k == null) continue;
                if (byName.TryGetValue(k.Name, out var st))
                {
                    st.UtilityName = k.UtilityName ?? "";
                    st.UtilityCostRubKwh = k.UtilityCostRubKwh;
                    st.UtilityFactKW = k.UtilityFactKW;
                }
                else
                {
                    var add = new PinchStream
                    {
                        Name = k.Name, IsHot = k.IsHot, Ts = k.Ts, Tt = k.Tt, CpKW = k.CpKW,
                        Enabled = k.Enabled, Note = (k.Note ?? "") + " (из кейс-файла)",
                    };
                    add.UtilityName = k.UtilityName ?? "";
                    add.UtilityCostRubKwh = k.UtilityCostRubKwh;
                    add.UtilityFactKW = k.UtilityFactKW;
                    streams.Add(add);
                    byName[add.Name] = add;
                    warnings.Add(string.Format(CultureInfo.InvariantCulture,
                        "Поток «{0}» из кейс-файла не найден среди потоков схемы — добавлен отдельно.", k.Name));
                }
            }
            return warnings;
        }

        /// <summary>Имена потоков делаются уникальными («X», «X (2)», …) — одинаковые имена мешают расчёту целей.</summary>
        public static string UniqueName(List<string> used, string name)
        {
            string baseName = string.IsNullOrEmpty(name) ? "Поток" : name.Trim();
            if (baseName.Length == 0) baseName = "Поток";
            if (!used.Contains(baseName, StringComparer.Ordinal))
            {
                used.Add(baseName);
                return baseName;
            }
            for (int i = 2; ; i++)
            {
                string cand = string.Format(CultureInfo.InvariantCulture, "{0} ({1})", baseName, i);
                if (!used.Contains(cand, StringComparer.Ordinal))
                {
                    used.Add(cand);
                    return cand;
                }
            }
        }

        /// <summary>
        /// Карточка целей: цели по горячим/холодным потокам (минимальные утилиты по ветвям —
        /// через НАСТОЯЩИЙ PinchEngine: Target → Design → MergePass; остатки ветвей — HenLayoutBuilder)
        /// + сводка QHmin/QCmin/пинч + зазор в пинче (У2). Чистая функция, без контролов.
        /// </summary>
        public static PinchTargetCard BuildCard(List<PinchStream> streams, double dtmin)
        {
            var card = new PinchTargetCard { DTmin = dtmin };
            var act = (streams ?? new List<PinchStream>()).Where(s => s != null && s.Enabled && s.CpKW > 0).ToList();
            if (act.Count == 0)
            {
                card.Notes.Add("Нет включённых потоков — цели не рассчитаны. Добавьте потоки на шаге сопоставления.");
                return card;
            }
            var r = PinchEngine.Target(streams, dtmin);
            if (r == null || !r.Valid)
            {
                card.Notes.Add("Цели не рассчитаны: " +
                    (r != null && !string.IsNullOrEmpty(r.Error) ? r.Error : "нужны и горячие, и холодные потоки."));
                return card;
            }
            card.Valid = true;
            card.QHmin = r.QHmin;
            card.QCmin = r.QCmin;
            card.PinchHot = r.PinchHot;
            card.PinchCold = r.PinchCold;
            card.HasPinch = !double.IsNaN(r.PinchHot) && !double.IsNaN(r.PinchCold);
            if (card.HasPinch)
            {
                card.GapC = r.PinchHot - r.PinchCold;
                card.GapStatus = card.GapC + 1e-6 < dtmin ? PinchGapStatus.Violated : PinchGapStatus.Ok;
            }

            // Цели по ветвям = распределение минимальных утилит из синтеза сети (Сп1):
            // Design → MergePass → HenLayoutBuilder; утилиты достраивают полосы ветвей,
            // поэтому цель потока = сумма утилит его ветвей (разрезанный движком поток —
            // сумма по его ветвям). Одинаковые имена (мастер делает имена уникальными;
            // вручную возможны) — цель имени-группы показывается на каждой строке.
            var design = PinchEngine.MergePass(PinchEngine.Design(r, streams));
            var layout = HenLayoutBuilder.Build(design, r);
            card.AxisTitle = layout.AxisMode == HenAxisMode.AccumulatedByMatches
                ? "Накопленная тепловая нагрузка, кВт"
                : "Порядковая ось (в области нет аппаратов)";

            foreach (var s in act)
            {
                var row = new PinchStreamTarget
                {
                    StreamName = s.Name ?? "",
                    IsHot = s.IsHot,
                    Ts = s.Ts,
                    Tt = s.Tt,
                    CpKW = s.CpKW,
                    DutyKW = s.Duty,
                    FactUtilityKW = s.UtilityFactKW,
                    TargetUtilityKW = 0.0,
                };
                string name = row.StreamName;
                foreach (var u in layout.Utilities)
                {
                    if (u.LaneBranchId < 0) continue;   // служебная полоса у края области — без ветви
                    var lane = layout.Lanes.FirstOrDefault(l => l != null && l.BranchId == u.LaneBranchId);
                    if (lane != null && LaneOfStream(lane.Label, name))
                        row.TargetUtilityKW += u.DutyKW;
                }
                FillStatus(row);
                card.Streams.Add(row);
            }

            if (!card.HasPinch)
                card.Notes.Add("Пороговая задача: пинч не найден — горячих потоков хватает на холодные; зазор в пинче не проверяется.");
            else if (card.GapStatus == PinchGapStatus.Ok)
                card.Notes.Add(string.Format(CultureInfo.InvariantCulture,
                    "Зазор в пинче равен ΔTmin ({0:0.##} °C) — это норма: кривые тепла сближаются ровно на минимально допустимое расстояние.",
                    dtmin));
            else
                card.Notes.Add(string.Format(CultureInfo.InvariantCulture,
                    "Зазор в пинче {0:0.##} °C меньше ΔTmin {1:0.##} °C — нарушено минимальное расстояние между горячими и холодными потоками; проверьте данные.",
                    card.GapC, dtmin));
            return card;
        }

        private static void FillStatus(PinchStreamTarget row)
        {
            if (double.IsNaN(row.FactUtilityKW))
            {
                row.Status = PinchDeviationStatus.NoData;
                row.DeviationPct = double.NaN;
                row.Note = string.Format(CultureInfo.InvariantCulture,
                    "Цель: {0:0.##} кВт. Фактическая нагрузка не задана — внесите её в таблице потоков или в кейс-файле.",
                    row.TargetUtilityKW);
                return;
            }
            if (row.TargetUtilityKW <= 1e-9)
            {
                if (row.FactUtilityKW <= 1e-9)
                {
                    row.Status = PinchDeviationStatus.Ok;
                    row.DeviationPct = 0.0;
                    row.Note = "Утилита на этом потоке не требуется.";
                }
                else
                {
                    row.Status = PinchDeviationStatus.Error;
                    row.DeviationPct = 100.0;
                    row.Note = string.Format(CultureInfo.InvariantCulture,
                        "Утилита не нужна, но фактически расходуется {0:0.##} кВт — проверьте поток.", row.FactUtilityKW);
                }
                return;
            }
            row.DeviationPct = PinchDeviationScale.ComputeDeviationPct(row.FactUtilityKW, row.TargetUtilityKW);
            row.Status = PinchDeviationScale.Classify(row.DeviationPct);
            switch (row.Status)
            {
                case PinchDeviationStatus.Ok:
                    row.Note = string.Format(CultureInfo.InvariantCulture,
                        "Фактическая нагрузка в пределах 5% от цели ({0:0.##} кВт).", row.TargetUtilityKW);
                    break;
                case PinchDeviationStatus.Warn:
                    row.Note = string.Format(CultureInfo.InvariantCulture,
                        "Фактическая нагрузка отличается от цели ({0:0.##} кВт) на 5–10% — сверьте режим и данные.",
                        row.TargetUtilityKW);
                    break;
                default:
                    row.Note = string.Format(CultureInfo.InvariantCulture,
                        "Фактическая нагрузка отличается от цели ({0:0.##} кВт) больше чем на 10% — проверьте поток и утилиту.",
                        row.TargetUtilityKW);
                    break;
            }
        }

        /// <summary>Ветвь синтеза принадлежит потоку: метка ветви = имя потока либо «имя (ветвь k/n)».</summary>
        public static bool LaneOfStream(string laneLabel, string streamName)
        {
            if (string.IsNullOrEmpty(laneLabel)) return false;
            if (laneLabel.Length == streamName.Length) return string.CompareOrdinal(laneLabel, streamName) == 0;
            return laneLabel.Length > streamName.Length
                && string.CompareOrdinal(laneLabel, 0, streamName, 0, streamName.Length) == 0
                && laneLabel.StartsWith(streamName + " (ветвь", StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// Сп2-эт3 (TASK_11, решение владельца В-2 от 01:54 27.11.2026): правила применения маппинга
    /// из кейс-файла (лист «Маппинг»). Кейс — переносимый артефакт, НЕ источник истины:
    /// первичен маппинг ПРОЕКТА сцены. Всё чистое, без контролов — тестируется юнит-тестами.
    /// </summary>
    public static class PinchKlicheMapping
    {
        /// <summary>Имя листа маппинга в кейс-файле (в коде; в UI — «кейс»).</summary>
        public const string SheetName = "Маппинг";

        /// <summary>
        /// В-1 (дефолт): маппинг ПРОЕКТА первичен. Кейсовый маппинг применяется ТОЛЬКО если
        /// маппинг проекта отсутствует/пуст; иначе — plain-предупреждение (У3), проект не трогаем.
        /// </summary>
        public static PinchMappingData Apply(PinchMappingData projectMapping, PinchMappingData klicheMapping, List<string> warnings)
        {
            if (klicheMapping == null || klicheMapping.IsEmpty) return projectMapping;
            if (projectMapping != null && !projectMapping.IsEmpty)
            {
                if (warnings != null)
                    warnings.Add("Маппинг проекта сохранён; маппинг из кейса не применён.");
                return projectMapping;
            }
            return klicheMapping.Clone();
        }

        /// <summary>
        /// Р-9: имена строк кейсового маппинга, конфликтующие с существующими потоками таблицы,
        /// уникализируются как в мастере («X (2)»). Возвращает словарь переименований (старое →
        /// новое); потоки кейса следуют за переименованием (ApplyRenames).
        /// </summary>
        public static Dictionary<string, string> UniquifyNames(PinchMappingData mapping, IList<PinchStream> existing)
        {
            var renames = new Dictionary<string, string>(StringComparer.Ordinal);
            if (mapping == null || mapping.Streams == null) return renames;
            var used = new List<string>();
            if (existing != null)
                foreach (var s in existing)
                    if (s != null && !string.IsNullOrEmpty(s.Name)) used.Add(s.Name);
            foreach (var row in mapping.Streams)
            {
                if (row == null) continue;
                string before = row.StreamName ?? "";
                row.StreamName = PinchImportLogic.UniqueName(used, before);
                if (string.CompareOrdinal(row.StreamName, before) != 0)
                    renames[before] = row.StreamName;
            }
            return renames;
        }

        /// <summary>Потоки кейса следуют за переименованием строк маппинга (утилиты — на переименованный поток).</summary>
        public static void ApplyRenames(List<PinchStream> klicheStreams, Dictionary<string, string> renames)
        {
            if (klicheStreams == null || renames == null || renames.Count == 0) return;
            foreach (var s in klicheStreams)
                if (s != null && renames.TryGetValue(s.Name ?? "", out string newName) && !string.IsNullOrEmpty(newName))
                    s.Name = newName;
        }

        /// <summary>Число строк с ConnId, которых нет в потоках текущей сцены (потоки создаются без сопоставления).</summary>
        public static int CountForeignConnIds(PinchMappingData mapping, List<PinchSceneFlow> flows)
        {
            if (mapping == null || mapping.IsEmpty || flows == null) return 0;
            var ids = new HashSet<int>(flows.Select(f => f != null ? f.ConnectionId : -2));
            return mapping.Streams.Count(s => s != null && s.ConnectionId >= 0 && !ids.Contains(s.ConnectionId));
        }

        /// <summary>Plain-предупреждение о строках без сопоставления (У3); 0 — пустая строка.</summary>
        public static string ForeignWarning(int count)
        {
            return count > 0
                ? string.Format(CultureInfo.InvariantCulture,
                    "В маппинге из кейса {0} строк с трубопроводами, которых нет в этой схеме — потоки создаются без сопоставления.", count)
                : "";
        }
    }

    /// <summary>
    /// Палитра статусов карточки целей. Базовые значения — зеркало ThemePalette (R45-1);
    /// новых RGB-баз нет. Фон ячейки — тёмный тинт статуса, текст — светлый тинт; контраст
    /// каждой пары проверяется юнит-тестом (WCAG 2.1 AA, ≥ 4,5:1). Класс нужен отдельным
    /// именем: имя ThemePalette в сборке r46 двусмысленно (CS0101 — см. статус-блок дифа).
    /// </summary>
    public static class PinchStatusPalette
    {
        public static readonly Color Ok = Color.FromArgb(80, 200, 120);
        public static readonly Color Warn = Color.FromArgb(240, 180, 60);
        public static readonly Color Error = Color.FromArgb(220, 80, 80);
        public static readonly Color Neutral = Color.FromArgb(130, 145, 165);
        /// <summary>Фон карточки — BgColor PinchStudio (зеркало).</summary>
        public static readonly Color CardBack = Color.FromArgb(30, 33, 40);

        public static Color Of(PinchDeviationStatus s)
        {
            switch (s)
            {
                case PinchDeviationStatus.Ok: return Ok;
                case PinchDeviationStatus.Warn: return Warn;
                case PinchDeviationStatus.Error: return Error;
                default: return Neutral;
            }
        }

        public static Color Of(PinchGapStatus s)
        {
            switch (s)
            {
                case PinchGapStatus.Ok: return Ok;
                case PinchGapStatus.Violated: return Warn;
                default: return Neutral;
            }
        }

        /// <summary>Фон ячейки статуса: тёмный тинт (24% статуса на фоне карточки).</summary>
        public static Color CellBack(Color status) { return Blend(CardBack, status, 0.24); }

        /// <summary>Текст ячейки статуса: светлый тинт (55% к белому) — контраст AA.</summary>
        public static Color CellFore(Color status) { return Blend(status, Color.White, 0.55); }

        public static Color Blend(Color a, Color b, double t)
        {
            return Color.FromArgb(
                (int)Math.Round(a.A + (b.A - a.A) * t),
                (int)Math.Round(a.R + (b.R - a.R) * t),
                (int)Math.Round(a.G + (b.G - a.G) * t),
                (int)Math.Round(a.B + (b.B - a.B) * t));
        }

        /// <summary>Контраст WCAG 2.1: (L1 + 0,05)/(L2 + 0,05), где L — относительная яркость sRGB.</summary>
        public static double Contrast(Color a, Color b)
        {
            double la = Luminance(a), lb = Luminance(b);
            double l1 = Math.Max(la, lb), l2 = Math.Min(la, lb);
            return (l1 + 0.05) / (l2 + 0.05);
        }

        private static double Luminance(Color c)
        {
            return 0.2126 * Lin(c.R) + 0.7152 * Lin(c.G) + 0.0722 * Lin(c.B);
        }

        private static double Lin(byte v)
        {
            double s = v / 255.0;
            return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
    }

    /// <summary>Plain-language строки мастера (У3): один источник формулировок для UI и тестов.</summary>
    public static class PinchTexts
    {
        public const string SceneFileTip = "Файл сохранённой схемы (JSON) с расчётом гидравлики: потоки берутся из сохранённых трубопроводов — там, где жидкость нагревается или охлаждается не меньше чем на 2 °C.";
        public const string KlicheFileTip = "Кейс-файл Excel (по кнопке «Клешё → Excel…»): подставляет цены и фактические нагрузки утилит к одноимённым потокам. Кейс может нести маппинг: он применяется, если в проекте сцены маппинга ещё нет. Можно пропустить.";
        public const string MappingTip = "Отметьте трубопроводы, которые нужно добавить в пинч-анализ, и при желании переименуйте потоки. Сопоставление запоминается в проекте схемы.";
        public const string CardTip = "Цели по потокам: сколько тепла должен подвести или отвести минимум. Цвет показывает, насколько фактическая нагрузка утилиты отличается от цели: до 5% — в норме, 5–10% — отклонение, больше 10% — нарушение.";
        public const string TargetColTip = "Цель — минимальная нагрузка утилиты на потоке: холодному потоку — догрев (горячая утилита), горячему — охлаждение (холодная утилита). Считается по построенной сети теплообменников.";
        public const string FactColTip = "Фактическая нагрузка утилиты на потоке (кВт) — из кейс-файла или таблицы потоков. Пусто — нет данных.";
        public const string DeviationColTip = "Насколько фактическая нагрузка отличается от цели, в процентах: знак «+» — перерасход.";
        public const string StatusColTip = "В норме — до 5% от цели; Отклонение 5–10%; Нарушение — больше 10%. Цвет ячейки дублирует текст.";
        public const string GapOkTip = "Зазор в пинче равен ΔTmin — минимально допустимому расстоянию между горячими и холодными потоками. Это норма.";
        public const string GapViolatedTip = "Зазор в пинче меньше ΔTmin — минимальное расстояние нарушено. Проверьте температуры потоков.";
        public const string AxisTip = "Нагрузка потока Q — его доля на оси X сетчатой диаграммы («Накопленная тепловая нагрузка, кВт»; если в области нет аппаратов — «Порядковая ось (в области нет аппаратов)»).";

        public static string DeviationText(PinchStreamTarget row)
        {
            if (double.IsNaN(row.DeviationPct)) return "—";
            return string.Format(CultureInfo.InvariantCulture, "{0:+0.##;-0.##;0}% от цели", row.DeviationPct);
        }
    }
}



