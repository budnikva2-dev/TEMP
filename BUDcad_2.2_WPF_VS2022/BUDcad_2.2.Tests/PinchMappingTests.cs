

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // Сп2 (TASK_10, §3): юнит-тесты НЕ-UI части кураторского импорта пинча:
    // round-trip сериализации маппинга (SceneObject/ProjectData.PinchMapping, обратная
    // совместимость со старыми JSON без узла), валидация маппинга, шкала отклонений
    // 5/10% (граничные случаи), карточка целей (через НАСТОЯЩИЙ PinchEngine + HenLayoutBuilder),
    // извлечение потоков из сохранённого расчёта схемы, кейс-файл, контраст WCAG 2.1 AA.
    // Всё чистое и без контролов — гоняется на любой платформе (как HenGoldenTests).
    public class PinchMappingTests
    {
        private static readonly JsonSerializerOptions Json = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true,
        };

        private static List<PinchStream> DemoStreams()
        {
            return new List<PinchStream>
            {
                new PinchStream { Name = "Г1 (реактор вых.)", IsHot = true,  Ts = 150, Tt = 60,  CpKW = 2 },
                new PinchStream { Name = "Г2 (дистиллят)",   IsHot = true,  Ts = 100, Tt = 40,  CpKW = 1 },
                new PinchStream { Name = "Х1 (сырьё)",        IsHot = false, Ts = 40,  Tt = 120, CpKW = 3 },
            };
        }

        private static PinchMappingData SampleMapping()
        {
            return new PinchMappingData
            {
                Version = 1,
                SceneFile = @"C:\schemes\demo.json",
                Streams =
                {
                    new PinchStreamMapData { StreamName = "Г1 (реактор вых.)", IsHot = true,  ConnectionId = 12, ConnectionName = "Труба 12", Included = true },
                    new PinchStreamMapData { StreamName = "Х1 (сырьё)",        IsHot = false, ConnectionId = 13, ConnectionName = "Реактор → узел", Included = true },
                    new PinchStreamMapData { StreamName = "Г2 (дистиллят)",    IsHot = true,  ConnectionId = 14, ConnectionName = "Труба 14", Included = false },
                },
            };
        }

        // ════════════════ Round-trip сериализации ════════════════

        [Fact]
        public void PinchMapping_RoundTrip()
        {
            var m = SampleMapping();
            var json = JsonSerializer.Serialize(m, Json);
            var back = JsonSerializer.Deserialize<PinchMappingData>(json, Json);
            Assert.NotNull(back);
            Assert.Equal(m.Version, back.Version);
            Assert.Equal(m.SceneFile, back.SceneFile);
            Assert.Equal(m.Streams.Count, back.Streams.Count);
            for (int i = 0; i < m.Streams.Count; i++)
            {
                Assert.Equal(m.Streams[i].StreamName, back.Streams[i].StreamName);
                Assert.Equal(m.Streams[i].IsHot, back.Streams[i].IsHot);
                Assert.Equal(m.Streams[i].ConnectionId, back.Streams[i].ConnectionId);
                Assert.Equal(m.Streams[i].ConnectionName, back.Streams[i].ConnectionName);
                Assert.Equal(m.Streams[i].Included, back.Streams[i].Included);
            }
        }

        [Fact]
        public void ProjectData_RoundTrip_KeepsPinchMapping()
        {
            var data = new ProjectData { PinchMapping = SampleMapping() };
            var back = JsonSerializer.Deserialize<ProjectData>(JsonSerializer.Serialize(data, Json), Json);
            Assert.NotNull(back?.PinchMapping);
            Assert.Equal(3, back.PinchMapping.Streams.Count);
            Assert.Equal(13, back.PinchMapping.Streams[1].ConnectionId);
            Assert.False(back.PinchMapping.Streams[2].Included);
        }

        [Fact]
        public void ProjectData_WithoutPinchMapping_LoadsAsNull()
        {
            // Старый JSON без узла «PinchMapping» — обратная совместимость (дефолты)
            const string oldJson = @"{ ""Version"": 55, ""Objects"": [], ""Connections"": [] }";
            var back = JsonSerializer.Deserialize<ProjectData>(oldJson, Json);
            Assert.NotNull(back);
            Assert.Null(back.PinchMapping);
        }

        [Fact]
        public void ProjectData_UnknownFields_Ignored()
        {
            // Новый JSON старой сборкой: неизвестное поле пропускается — и наоборот
            const string json = @"{ ""Version"": 55, ""Objects"": [], ""Connections"": [], ""PinchMapping"": { ""Version"": 1, ""SceneFile"": ""s.json"", ""Streams"": [ { ""StreamName"": ""A"", ""IsHot"": true, ""ConnectionId"": 7, ""ConnectionName"": ""T7"", ""Included"": true } ] }, ""FutureField"": 1 }";
            var back = JsonSerializer.Deserialize<ProjectData>(json, Json);
            Assert.NotNull(back.PinchMapping);
            Assert.Equal("A", back.PinchMapping.Streams[0].StreamName);
        }

        // ════════════════ Валидация маппинга ════════════════

        private static List<PinchSceneFlow> Flows()
        {
            return new List<PinchSceneFlow>
            {
                new PinchSceneFlow { ConnectionId = 12, ConnectionName = "Труба 12", Eligible = true, IsHot = true,  TIn = 150, TOut = 60, CpKW = 2 },
                new PinchSceneFlow { ConnectionId = 13, ConnectionName = "Реактор → узел", Eligible = true, IsHot = false, TIn = 40, TOut = 120, CpKW = 3 },
                new PinchSceneFlow { ConnectionId = 14, ConnectionName = "Труба 14", Eligible = true, IsHot = true,  TIn = 100, TOut = 40, CpKW = 1 },
                new PinchSceneFlow { ConnectionId = 15, ConnectionName = "Холодный стояк", Eligible = false, SkipReason = "почти не меняет температуру (менее 2 °C)" },
            };
        }

        [Fact]
        public void Validate_FullMapping_NoCompletenessMessages()
        {
            var full = SampleMapping();
            full.Streams[2].Included = true;   // все пригодные включены
            var msgs = PinchMappingValidator.Validate(full, Flows());
            Assert.DoesNotContain(msgs, m => m.Contains("не добавлен"));
            Assert.DoesNotContain(msgs, m => m.Contains("дважды"));
            Assert.DoesNotContain(msgs, m => m.Contains("не найден"));
        }

        [Fact]
        public void Validate_PartialMapping_WarnsInPlainLanguage()
        {
            var m = SampleMapping();
            m.Streams[2].Included = false;   // Г2 отключён — расчёт неполный
            var msgs = PinchMappingValidator.Validate(m, Flows());
            Assert.Contains(msgs, x => x.Contains("Труба 14") && x.Contains("не добавлен"));
            Assert.Contains(msgs, x => x.Contains("расчёт будет неполным"));
        }

        [Fact]
        public void Validate_DuplicateConnection_Warns()
        {
            var m = SampleMapping();
            m.Streams.Add(new PinchStreamMapData { StreamName = "Дубль", ConnectionId = 12, Included = true });
            var msgs = PinchMappingValidator.Validate(m, Flows());
            Assert.Contains(msgs, x => x.Contains("дважды"));
        }

        [Fact]
        public void Validate_UnknownConnection_Warns()
        {
            var m = SampleMapping();
            m.Streams.Add(new PinchStreamMapData { StreamName = "Старый", ConnectionId = 999, ConnectionName = "Бывшая труба", Included = true });
            var msgs = PinchMappingValidator.Validate(m, Flows());
            Assert.Contains(msgs, x => x.Contains("не найден"));
        }

        [Fact]
        public void Validate_DuplicateStreamNames_Warns()
        {
            var m = SampleMapping();
            m.Streams.Add(new PinchStreamMapData { StreamName = "Г1 (реактор вых.)", ConnectionId = 14, Included = true });
            var msgs = PinchMappingValidator.Validate(m, Flows());
            Assert.Contains(msgs, x => x.Contains("называются одинаково"));
        }

        [Fact]
        public void Summary_CountsEligible()
        {
            Assert.Equal("Сопоставлено: 2 из 3 подходящих.",
                PinchMappingValidator.Summary(SampleMapping(), Flows()));
        }

        // ════════════════ Шкала отклонений 5/10% (границы) ════════════════

        [Theory]
        [InlineData(0.0, PinchDeviationStatus.Ok)]
        [InlineData(4.999, PinchDeviationStatus.Ok)]
        [InlineData(5.0, PinchDeviationStatus.Ok)]        // 5,0 ровно — ещё норма
        [InlineData(5.0001, PinchDeviationStatus.Warn)]
        [InlineData(-5.0, PinchDeviationStatus.Ok)]        // знак не важен
        [InlineData(9.999, PinchDeviationStatus.Warn)]
        [InlineData(10.0, PinchDeviationStatus.Warn)]       // 10,0 ровно — ещё отклонение
        [InlineData(10.0001, PinchDeviationStatus.Error)]
        [InlineData(-10.0001, PinchDeviationStatus.Error)]
        [InlineData(100.0, PinchDeviationStatus.Error)]
        public void Classify_Boundaries(double pct, PinchDeviationStatus expected)
        {
            Assert.Equal(expected, PinchDeviationScale.Classify(pct));
        }

        [Fact]
        public void ComputeDeviation_FormulaAndEdgeCases()
        {
            Assert.Equal(5.0, PinchDeviationScale.ComputeDeviationPct(105, 100), 9);
            Assert.Equal(-5.0, PinchDeviationScale.ComputeDeviationPct(95, 100), 9);
            Assert.Equal(10.0, PinchDeviationScale.ComputeDeviationPct(110, 100), 9);
            Assert.True(double.IsNaN(PinchDeviationScale.ComputeDeviationPct(double.NaN, 100)));
            Assert.True(double.IsNaN(PinchDeviationScale.ComputeDeviationPct(50, 0)));    // цель 0 — не определено
        }

        // ════════════════ Карточка целей (настоящий PinchEngine) ════════════════

        [Fact]
        public void BuildCard_Demo_TargetsMatchJournal()
        {
            var card = PinchImportLogic.BuildCard(DemoStreams(), 20.0);
            Assert.True(card.Valid);
            Assert.Equal(20.0, card.QHmin, 6);
            Assert.Equal(20.0, card.QCmin, 6);
            Assert.True(card.HasPinch);
            Assert.Equal(100.0, card.PinchHot, 6);
            Assert.Equal(80.0, card.PinchCold, 6);
            Assert.Equal(20.0, card.GapC, 6);
            Assert.Equal(PinchGapStatus.Ok, card.GapStatus);   // зазор = ΔTmin — норма (У2)
            Assert.Equal("Накопленная тепловая нагрузка, кВт", card.AxisTitle);
            var x1 = card.Streams.First(s => s.StreamName == "Х1 (сырьё)");
            Assert.Equal(20.0, x1.TargetUtilityKW, 6);          // цель Х1: горячая утилита 20 кВт
            var g2 = card.Streams.First(s => s.StreamName == "Г2 (дистиллят)");
            Assert.Equal(20.0, g2.TargetUtilityKW, 6);          // цель Г2: холодная утилита 20 кВт
            var g1 = card.Streams.First(s => s.StreamName == "Г1 (реактор вых.)");
            Assert.Equal(0.0, g1.TargetUtilityKW, 6);           // над пинчем утилита не нужна
            Assert.Equal(PinchDeviationStatus.NoData, x1.Status);   // факт не задан
        }

        [Fact]
        public void BuildCard_DeviationScaleByFact()
        {
            var streams = DemoStreams();
            var x1 = streams.First(s => s.Name == "Х1 (сырьё)");
            var g2 = streams.First(s => s.Name == "Г2 (дистиллят)");
            var g1 = streams.First(s => s.Name == "Г1 (реактор вых.)");
            x1.UtilityFactKW = 21;    // цель 20: +5%  — в норме
            g2.UtilityFactKW = 22;    // цель 20: +10% — отклонение 5–10%
            g1.UtilityFactKW = 5;     // цель 0: утилита не нужна — нарушение
            var card = PinchImportLogic.BuildCard(streams, 20.0);
            var rx = card.Streams.First(s => s.StreamName == "Х1 (сырьё)");
            Assert.Equal(PinchDeviationStatus.Ok, rx.Status);
            Assert.Equal(5.0, rx.DeviationPct, 6);
            var rg = card.Streams.First(s => s.StreamName == "Г2 (дистиллят)");
            Assert.Equal(PinchDeviationStatus.Warn, rg.Status);
            Assert.Equal(10.0, rg.DeviationPct, 6);
            var r1 = card.Streams.First(s => s.StreamName == "Г1 (реактор вых.)");
            Assert.Equal(PinchDeviationStatus.Error, r1.Status);
            // TASK_18 (В-1): цель Х1 = 20 кВт (не зависит от факта; сверка с BuildCard_Basics —
            // там та же цель при факте не задан); 25.0 — устаревшее значение из правки TASK_14.
            Assert.Equal(20.0, rx.TargetUtilityKW, 6);   // цель не зависит от факта
        }

        [Fact]
        public void BuildCard_Threshold_NoPinch()
        {
            var streams = new List<PinchStream>
            {
                new PinchStream { Name = "Г-порог", IsHot = true,  Ts = 120, Tt = 50, CpKW = 1 },
                new PinchStream { Name = "Х-порог", IsHot = false, Ts = 30,  Tt = 80, CpKW = 1 },
            };
            var card = PinchImportLogic.BuildCard(streams, 20.0);
            Assert.True(card.Valid);
            Assert.False(card.HasPinch);
            Assert.Equal(PinchGapStatus.None, card.GapStatus);
            Assert.True(double.IsNaN(card.GapC));
            Assert.Contains(card.Notes, n => n.Contains("Пороговая задача"));
        }

        [Fact]
        public void BuildCard_Empty_PlainNote()
        {
            var card = PinchImportLogic.BuildCard(new List<PinchStream>(), 20.0);
            Assert.False(card.Valid);
            Assert.Contains(card.Notes, n => n.Contains("Нет включённых потоков"));
        }

        [Fact]
        public void SplitStream_TargetSumsBranchResiduals()
        {
            // HEN_DEMO с разрезанной Х1: цель Х1 = сумма остатков её ветвей (20 кВт)
            var streams = DemoStreams();
            var x1 = streams.First(s => s.Name == "Х1 (сырьё)");
            streams.Remove(x1);
            streams.Add(new PinchStream { Name = "Х1 (сырьё)", IsHot = false, Ts = 40, Tt = 120, CpKW = 1.5 });
            streams.Add(new PinchStream { Name = "Х1 (сырьё)", IsHot = false, Ts = 40, Tt = 120, CpKW = 1.5 });
            var card = PinchImportLogic.BuildCard(streams, 20.0);
            Assert.True(card.Valid);
            // QHmin не зависит от разрезания (композиты те же): 20 кВт на группу Х1;
            // одинаковые имена — цель имени-группы на каждой строке (мастер делает имена уникальными)
            Assert.All(card.Streams.Where(s => s.StreamName == "Х1 (сырьё)"),
                s => Assert.Equal(20.0, s.TargetUtilityKW, 6));
        }

        // ════════════════ Потоки из сохранённого расчёта схемы ════════════════

        private static ProjectData SceneWithEdges(params EdgeStateData[] edges)
        {
            var pd = new ProjectData();
            pd.HydSnapshot = new HydSnapshotData();
            foreach (var e in edges) pd.HydSnapshot.Edges.Add(e);
            return pd;
        }

        [Fact]
        public void SceneFlows_EligibleAndReasons()
        {
            var pd = SceneWithEdges(
                new EdgeStateData { ConnId = 1, Name = "Горячая труба", Q = 0.001, TIn = 100, TOut = 40 },
                new EdgeStateData { ConnId = 2, Name = "Стояк", Q = 0.001, TIn = 40, TOut = 39.5 },
                new EdgeStateData { ConnId = 3, Name = "Задвижка", Q = 0.0, TIn = 80, TOut = 20 },
                new EdgeStateData { ConnId = 4, Name = "Без температур", Q = 0.002, TIn = null, TOut = null });
            var flows = PinchImportLogic.SceneFlows(pd);
            Assert.Equal(4, flows.Count);
            var hot = flows[0];
            Assert.True(hot.Eligible);
            Assert.True(hot.IsHot);
            Assert.Equal(4.18, hot.CpKW, 6);            // без состава: cp=4,18, ρ=1000
            Assert.Equal(1000.0, hot.RhoKgM3, 6);
            Assert.Equal(0.0, hot.SkipReason.Length);
            Assert.False(flows[1].Eligible);
            Assert.Contains("менее 2 °C", flows[1].SkipReason);
            Assert.False(flows[2].Eligible);
            Assert.Contains("нулевой расход", flows[2].SkipReason);
            Assert.False(flows[3].Eligible);
            Assert.Contains("не рассчитаны", flows[3].SkipReason);
        }

        [Fact]
        public void SceneFlows_NoSnapshot_Empty()
        {
            Assert.Empty(PinchImportLogic.SceneFlows(new ProjectData()));
            Assert.Empty(PinchImportLogic.SceneFlows(null));
        }

        [Fact]
        public void BuildStream_NoteIsInvariant()
        {
            var f = new PinchSceneFlow { ConnectionId = 1, ConnectionName = "T", Q = 0.0002777, TIn = 150, TOut = 60, IsHot = true, CpKW = 2, RhoKgM3 = 1000, CpMassKJkgK = 2 };
            var st = PinchImportLogic.BuildStream(f, "Реактор");
            Assert.Equal("Реактор", st.Name);
            Assert.True(st.IsHot);
            Assert.Equal(150.0, st.Ts, 6);
            Assert.Equal(60.0, st.Tt, 6);
            Assert.Contains("из схемы: 1 м³/ч", st.Note);   // 0.0002777·3600 = 1.0 — точка, не запятая
        }

        // ════════════════ Кейс-файл ════════════════

        [Fact]
        public void MergeKliche_CopiesUtilitiesAndAddsUnmatched()
        {
            var streams = new List<PinchStream>
            {
                new PinchStream { Name = "Х1 (сырьё)", IsHot = false, Ts = 40, Tt = 120, CpKW = 3 },
            };
            var kliche = new List<PinchStream>
            {
                new PinchStream { Name = "Х1 (сырьё)", IsHot = false, Ts = 40, Tt = 120, CpKW = 3 },
                new PinchStream { Name = "Ручной поток", IsHot = true, Ts = 200, Tt = 100, CpKW = 0.5 },
            };
            kliche[0].UtilityName = "Пар 4 бар";
            kliche[0].UtilityCostRubKwh = 1.25;
            kliche[0].UtilityFactKW = 25;
            kliche[1].UtilityName = "Вода оборотная";
            var warns = PinchImportLogic.MergeKliche(streams, kliche);
            Assert.Single(streams.FindAll(s => s.Name == "Х1 (сырьё)"));   // не дублируется
            Assert.Equal("Пар 4 бар", streams[0].UtilityName);
            Assert.Equal(1.25, streams[0].UtilityCostRubKwh, 9);
            Assert.Equal(25.0, streams[0].UtilityFactKW, 9);
            var added = streams.First(s => s.Name == "Ручной поток");
            Assert.NotNull(added);
            Assert.Equal("Вода оборотная", added.UtilityName);
            Assert.Contains("из кейс-файла", added.Note ?? "");
            Assert.Contains(warns, w => w.Contains("добавлен отдельно"));
        }

        [Fact]
        public void UniqueName_AppendsCounter()
        {
            var used = new List<string> { "Г1", "Г1 (2)" };
            Assert.Equal("Г1 (3)", PinchImportLogic.UniqueName(used, "Г1"));
            Assert.Equal("Г2", PinchImportLogic.UniqueName(used, "Г2"));
            Assert.Equal("Поток", PinchImportLogic.UniqueName(used, "  "));
        }

        [Fact]
        public void LaneOfStream_MatchesBranchesOnly()
        {
            Assert.True(PinchImportLogic.LaneOfStream("Х1 (сырьё)", "Х1 (сырьё)"));
            Assert.True(PinchImportLogic.LaneOfStream("Х1 (сырьё) (ветвь 2/2)", "Х1 (сырьё)"));
            Assert.False(PinchImportLogic.LaneOfStream("Х1 (сырьё) — копия", "Х1 (сырьё)"));
            Assert.False(PinchImportLogic.LaneOfStream("Г1", "Г11"));
            Assert.False(PinchImportLogic.LaneOfStream("", "Г1"));
        }

        // ════════════════ WCAG 2.1 AA: контраст статусов ════════════════

        [Theory]
        [InlineData(PinchDeviationStatus.Ok)]
        [InlineData(PinchDeviationStatus.Warn)]
        [InlineData(PinchDeviationStatus.Error)]
        [InlineData(PinchDeviationStatus.NoData)]
        public void StatusColors_ContrastAA(PinchDeviationStatus st)
        {
            var c = PinchStatusPalette.Of(st);
            double ratio = PinchStatusPalette.Contrast(
                PinchStatusPalette.CellFore(c), PinchStatusPalette.CellBack(c));
            Assert.True(ratio >= 4.5,
                "контраст " + st + " = " + ratio.ToString("0.00", CultureInfo.InvariantCulture) + " < 4,5 (WCAG 2.1 AA)");
        }

        [Fact]
        public void StatusTexts_NoEmoji_PlainLanguage()
        {
            // У1: индикация статуса — цвет ячейки + текст из фиксированного набора (эмодзи нет по построению)
            var texts = new[]
            {
                PinchDeviationScale.Text(PinchDeviationStatus.Ok),
                PinchDeviationScale.Text(PinchDeviationStatus.Warn),
                PinchDeviationScale.Text(PinchDeviationStatus.Error),
                PinchDeviationScale.Text(PinchDeviationStatus.NoData),
            };
            Assert.Equal(new[] { "В норме", "Отклонение 5–10%", "Нарушение >10%", "Нет данных" }, texts);
            foreach (var t in texts)
                foreach (char c in t)
                    // TASK_18 (В-1): типографские тире U+2013/U+2014 разрешены (часть согласованных
                    // текстов статусов); эмодзи и прочие символы за 0x2000 по-прежнему запрещены.
                    Assert.True(c < 0x2000 || c == '\u2013' || c == '\u2014', "в тексте статуса только обычные символы: " + t);
        }

        [Fact]
        public void Palette_MirrorsThemePaletteR45()
        {
            // Базы — зеркало ThemePalette R45-1 (новых RGB нет): Ok/Warn/Error/Neutral
            Assert.Equal(Color.FromArgb(80, 200, 120), PinchStatusPalette.Ok);
            Assert.Equal(Color.FromArgb(240, 180, 60), PinchStatusPalette.Warn);
            Assert.Equal(Color.FromArgb(220, 80, 80), PinchStatusPalette.Error);
            Assert.Equal(Color.FromArgb(130, 145, 165), PinchStatusPalette.Neutral);
        }

        // ════════════════ Сп2-эт3 (TASK_11): лист «Маппинг» в кейс-файле ════════════════

        private static PinchMappingData KlicheMapping()
        {
            return new PinchMappingData
            {
                Version = 1,
                SceneFile = "scene.json", // v58.8.7: относительный путь вместо захардкоженного /tmp
                Streams =
                {
                    new PinchStreamMapData { StreamName = "Г1 (реактор вых.)", IsHot = true,  ConnectionId = 12, ConnectionName = "Труба 12", Included = true },
                    new PinchStreamMapData { StreamName = "Х1 (сырьё)",        IsHot = false, ConnectionId = 13, ConnectionName = "Реактор → узел", Included = true },
                    new PinchStreamMapData { StreamName = "Г2 (дистиллят)",    IsHot = true,  ConnectionId = 14, ConnectionName = "Труба 14", Included = false },
                },
            };
        }

        [Fact]
        public void KlicheMapping_RoundTrip()
        {
            // маппинг → кейс (лист «Маппинг») → маппинг: все поля, включая Included = false
            byte[] xlsx = PinchKliche.BuildXlsx(DemoStreams(), 8000, "кейс", KlicheMapping());
            var (streams, hours, warnings) = PinchKliche.ParseXlsx(xlsx, out var mapping);
            Assert.Empty(warnings);
            Assert.Equal(3, streams.Count);
            Assert.Equal(8000, hours, 6);
            Assert.NotNull(mapping);
            Assert.Equal(1, mapping.Version);
            Assert.Equal("scene.json", mapping.SceneFile);
            Assert.Equal(3, mapping.Streams.Count);
            Assert.Equal("Г1 (реактор вых.)", mapping.Streams[0].StreamName);
            Assert.True(mapping.Streams[0].IsHot);
            Assert.Equal(12, mapping.Streams[0].ConnectionId);
            Assert.Equal("Труба 12", mapping.Streams[0].ConnectionName);
            Assert.True(mapping.Streams[0].Included);
            Assert.Equal("Реактор → узел", mapping.Streams[1].ConnectionName);
            // TASK_18 (В-1): «Г2 (дистиллят)» — горячий поток во всех фикстурах демо (IsHot=true);
            // раунд-трип сохраняет признак — True (False в этой строке противоречило фикс-туре выше).
            Assert.True(mapping.Streams[2].IsHot);
            Assert.False(mapping.Streams[2].Included);   // «В пинч (1/0)» = 0 — переживает кейс
            Assert.Equal(14, mapping.Streams[2].ConnectionId);
        }

        [Fact]
        public void KlicheMapping_OldKliche_NoMappingSheet()
        {
            // старый кейс (3-арг BuildXlsx — прежний формат, один лист): mapping = null,
            // потоки и часы читаются как раньше
            byte[] xlsx = PinchKliche.BuildXlsx(DemoStreams(), 7500, "кейс");
            var (streams, hours, warnings) = PinchKliche.ParseXlsx(xlsx, out var mapping);
            Assert.Equal(3, streams.Count);
            Assert.Equal(7500, hours, 6);
            Assert.Null(mapping);
        }

        [Fact]
        public void KlicheMapping_SheetAlwaysCreated_EvenEmpty()
        {
            // В-2 (дефолт): лист «Маппинг» создаётся ВСЕГДА (пустой — если маппинга нет);
            // пустой лист читается как mapping = null; «Потоки» — первый лист (sheet1.xml)
            byte[] xlsx = PinchKliche.BuildXlsx(DemoStreams(), 8000, "кейс", null);
            using (var zip = new ZipArchive(new MemoryStream(xlsx), ZipArchiveMode.Read))
            {
                Assert.NotNull(zip.GetEntry("xl/worksheets/sheet1.xml"));
                Assert.NotNull(zip.GetEntry("xl/worksheets/sheet2.xml"));   // лист «Маппинг» есть всегда
                string wb;
                using (var rd = new StreamReader(zip.GetEntry("xl/workbook.xml").Open())) wb = rd.ReadToEnd();
                int i1 = wb.IndexOf("name=\"Потоки\"", StringComparison.Ordinal);
                int i2 = wb.IndexOf("name=\"Маппинг\"", StringComparison.Ordinal);
                Assert.True(i1 >= 0 && i2 > i1, "«Потоки» — первый лист, «Маппинг» — второй");
            }
            var (streams, hours, warnings) = PinchKliche.ParseXlsx(xlsx, out var mapping);
            Assert.Equal(3, streams.Count);
            Assert.Null(mapping);
        }

        [Fact]
        public void KlicheMapping_Priority_ProjectWins()
        {
            // В-1 (дефолт): маппинг проекта первичен — кейсовый не применяется, предупреждение У3
            var project = KlicheMapping();
            var warnings = new List<string>();
            var applied = PinchKlicheMapping.Apply(project, KlicheMapping(), warnings);
            Assert.Same(project, applied);
            Assert.Contains("Маппинг проекта сохранён; маппинг из кейса не применён.", warnings);
        }

        [Fact]
        public void KlicheMapping_Priority_EmptyProject_AppliesKliche()
        {
            var warnings = new List<string>();
            var applied = PinchKlicheMapping.Apply(null, KlicheMapping(), warnings);
            Assert.NotNull(applied);
            Assert.NotSame(KlicheMapping(), applied);   // применяется КОПИЯ (кейс не источник истины)
            Assert.Equal(3, applied.Streams.Count);
            Assert.Equal("scene.json", applied.SceneFile);
            Assert.Empty(warnings);
            Assert.Null(PinchKlicheMapping.Apply(null, null, warnings));          // кейс без маппинга
            Assert.Null(PinchKlicheMapping.Apply(null, new PinchMappingData(), warnings));   // пустой маппинг кейса
        }

        [Fact]
        public void KlicheMapping_ForeignConnIds_CountedAndWarned()
        {
            var m = KlicheMapping();   // ConnId 12/13/14
            var flows = new List<PinchSceneFlow>
            {
                new PinchSceneFlow { ConnectionId = 12, Eligible = true },
                new PinchSceneFlow { ConnectionId = 13, Eligible = true },
            };
            Assert.Equal(1, PinchKlicheMapping.CountForeignConnIds(m, flows));   // 14 — чужой
            Assert.Contains("без сопоставления", PinchKlicheMapping.ForeignWarning(1));
            Assert.Equal("", PinchKlicheMapping.ForeignWarning(0));
        }

        [Fact]
        public void KlicheMapping_UniquifyNames_LikeWizard()
        {
            // Р-9: имя из кейса конфликтует с существующим потоком таблицы → «X (2)»;
            // потоки кейса следуют за переименованием (утилиты — на переименованный поток)
            var m = KlicheMapping();
            var existing = new List<PinchStream> { new PinchStream { Name = "Г1 (реактор вых.)" } };
            var kliche = new List<PinchStream>
            {
                new PinchStream { Name = "Г1 (реактор вых.)", IsHot = true },
                new PinchStream { Name = "Х1 (сырьё)", IsHot = false },
            };
            var renames = PinchKlicheMapping.UniquifyNames(m, existing);
            Assert.Equal("Г1 (реактор вых.) (2)", m.Streams[0].StreamName);
            Assert.Equal("Х1 (сырьё)", m.Streams[1].StreamName);
            Assert.Equal("Г2 (дистиллят)", m.Streams[2].StreamName);
            Assert.Equal("Г1 (реактор вых.) (2)", renames["Г1 (реактор вых.)"]);
            PinchKlicheMapping.ApplyRenames(kliche, renames);
            Assert.Equal("Г1 (реактор вых.) (2)", kliche[0].Name);
            Assert.Equal("Х1 (сырьё)", kliche[1].Name);
        }

        [Fact]
        public void KlicheMapping_ForeignSheetName_FallbackByHeader()
        {
            // чужой файл: лист переименован («Потоки» → «Data»), шапка «Название» на месте —
            // потоки читаются (fallback по шапке), лист «Маппинг» находится по имени
            byte[] xlsx = PinchKliche.BuildXlsx(DemoStreams(), 8000, "кейс", KlicheMapping());
            using (var ms = new MemoryStream())
            {
                using (var zipRead = new ZipArchive(new MemoryStream(xlsx), ZipArchiveMode.Read))
                using (var zipWrite = new ZipArchive(ms, ZipArchiveMode.Create, true))
                    foreach (var e in zipRead.Entries)
                    {
                        string content;
                        using (var rd = new StreamReader(e.Open())) content = rd.ReadToEnd();
                        if (e.FullName == "xl/workbook.xml") content = content.Replace("name=\"Потоки\"", "name=\"Data\"");
                        var ne = zipWrite.CreateEntry(e.FullName);
                        using (var wr = new StreamWriter(ne.Open())) wr.Write(content);
                    }
                var (streams, hours, warnings) = PinchKliche.ParseXlsx(ms.ToArray(), out var mapping);
                Assert.Equal(3, streams.Count);   // fallback по шапке «Название»
                Assert.NotNull(mapping);
                Assert.Equal(3, mapping.Streams.Count);
                Assert.Equal(12, mapping.Streams[0].ConnectionId);
            }
        }

        [Fact]
        public void KlicheMapping_EmptyProjectMapping_KlicheApplied()
        {
            // сквозной сценарий: кейс с маппингом + ПУСТОЙ маппинг проекта — применяется копия
            byte[] xlsx = PinchKliche.BuildXlsx(DemoStreams(), 8000, "кейс", KlicheMapping());
            PinchKliche.ParseXlsx(xlsx, out var klicheMapping);
            var warnings = new List<string>();
            var applied = PinchKlicheMapping.Apply(new PinchMappingData(), klicheMapping, warnings);
            Assert.NotNull(applied);
            Assert.Equal(3, applied.Streams.Count);
            Assert.Empty(warnings);
        }

        // ════════════════ КП4.1 (TASK_14): толерантная шапка клешё ════════════════

        // КП4.1: перезаписать пакет с точечными правками ЛИСТА «Потоки» (sheet1.xml):
        // каждая пара from→to должна встретиться в листе ровно один раз (иначе тест падает)
        private static byte[] PatchPotokiSheet(byte[] xlsx, params (string from, string to)[] patches)
        {
            using (var ms = new MemoryStream())
            {
                using (var zipRead = new ZipArchive(new MemoryStream(xlsx), ZipArchiveMode.Read))
                using (var zipWrite = new ZipArchive(ms, ZipArchiveMode.Create, true))
                    foreach (var e in zipRead.Entries)
                    {
                        string content;
                        using (var rd = new StreamReader(e.Open())) content = rd.ReadToEnd();
                        if (e.FullName == "xl/worksheets/sheet1.xml")
                            foreach (var (from, to) in patches)
                            {
                                int first = content.IndexOf(from, StringComparison.Ordinal);
                                Assert.True(first >= 0, "патч листа «Потоки»: не найден текст " + from);
                                Assert.True(content.IndexOf(from, first + 1, StringComparison.Ordinal) < 0,
                                    "патч листа «Потоки»: текст не уникален: " + from);
                                content = content.Replace(from, to);
                            }
                        var ne = zipWrite.CreateEntry(e.FullName);
                        using (var wr = new StreamWriter(ne.Open())) wr.Write(content);
                    }
                return ms.ToArray();
            }
        }

        [Fact]
        public void KlicheHeaders_TolerantCpAndFact_NoColumnWarnings()
        {
            // (a) шапка «m.ср, кВт/К» (кириллическая «ср» — гомоглиф «cp») и «Нагрузка, кВт»
            // вместо «Факт нагрузка, кВт»: потоки читаются с m·cp и факт-нагрузкой,
            // предупреждений о колонках нет — все заголовки распознаны
            var streams = DemoStreams();
            streams[0].UtilityFactKW = 150;   // факт-нагрузка должна переехать в поток
            byte[] xlsx = PinchKliche.BuildXlsx(streams, 8000, "кейс");
            xlsx = PatchPotokiSheet(xlsx,
                ("m·cp, кВт/К", "m.ср, кВт/К"),
                ("Факт нагрузка, кВт", "Нагрузка, кВт"));
            var (parsed, hours, warnings) = PinchKliche.ParseXlsx(xlsx);
            Assert.Empty(warnings);
            Assert.Equal(3, parsed.Count);
            Assert.Equal(2.0, parsed[0].CpKW, 6);             // «m.ср» распознана как колонка m·cp
            Assert.Equal(150.0, parsed[0].UtilityFactKW, 6); // «Нагрузка, кВт» — колонка факт-нагрузки
        }

        [Fact]
        public void KlicheHeaders_UnknownColumns_SingleListWarning()
        {
            // (b) посторонние колонки («Вентиляция», «Цех») — единое предупреждение-список
            // с обоими именами (порядок — как в шапке); данные из них не переносились
            byte[] xlsx = PinchKliche.BuildXlsx(DemoStreams(), 8000, "кейс");
            xlsx = PatchPotokiSheet(xlsx,
                ("<c r=\"J4\" s=\"0\" t=\"inlineStr\"><is><t>Примечание</t></is></c>",
                 "<c r=\"J4\" s=\"0\" t=\"inlineStr\"><is><t>Примечание</t></is></c>" +
                 "<c r=\"K4\" s=\"0\" t=\"inlineStr\"><is><t>Вентиляция</t></is></c>" +
                 "<c r=\"L4\" s=\"0\" t=\"inlineStr\"><is><t>Цех</t></is></c>"));
            var (parsed, hours, warnings) = PinchKliche.ParseXlsx(xlsx);
            Assert.Equal(3, parsed.Count);   // потоки читаются как обычно
            Assert.Single(warnings);        // других предупреждений нет — колонки канонические
            Assert.StartsWith("Не распознанные колонки шапки: Вентиляция, Цех.", warnings[0], StringComparison.Ordinal);
            Assert.EndsWith(". Данные из них не переносились.", warnings[0], StringComparison.Ordinal);
        }

        [Fact]
        public void KlicheHeaders_FactRecognized_PriceMissing_WarnsPriceOnly()
        {
            // (c) шапка «Факт нагрузка» есть, «Цена» нет: предупреждение только про цену
            // (факт-нагрузка не теряется молча), факт читается, цена — NaN (прежнее поведение)
            var streams = DemoStreams();
            streams[1].UtilityFactKW = 120;
            streams[1].UtilityCostRubKwh = 0.0025;
            byte[] xlsx = PinchKliche.BuildXlsx(streams, 8000, "кейс");
            xlsx = PatchPotokiSheet(xlsx,
                ("<c r=\"H4\" s=\"0\" t=\"inlineStr\"><is><t>Цена, руб/кВт·ч</t></is></c>", ""));
            var (parsed, hours, warnings) = PinchKliche.ParseXlsx(xlsx);
            Assert.Equal(3, parsed.Count);
            Assert.Contains(warnings, w => w.Contains("Колонка цены не распознана"));
            Assert.DoesNotContain(warnings, w => w.Contains("Колонка факт-нагрузки не распознана"));
            Assert.DoesNotContain(warnings, w => w.Contains("Не распознанные колонки шапки"));
            Assert.Equal(120.0, parsed[1].UtilityFactKW, 6);        // факт-нагрузка читается
            Assert.True(double.IsNaN(parsed[1].UtilityCostRubKwh)); // цены нет — NaN, как раньше
        }

        [Fact]
        public void KlicheHeaders_TwoRuns_IdenticalOutput()
        {
            // (e) детерминизм: два прогона ParseXlsx одного файла — идентичный вывод
            // (потоки, часы и предупреждения; порядок предупреждений стабилен)
            var streams = DemoStreams();
            streams[0].UtilityFactKW = 150;
            streams[2].UtilityName = "Пар 12 бар";
            byte[] xlsx = PinchKliche.BuildXlsx(streams, 8000, "кейс");
            xlsx = PatchPotokiSheet(xlsx,
                ("Факт нагрузка, кВт", "Нагрузка, кВт"),
                ("Примечание", "Комментарий"));
            var r1 = PinchKliche.ParseXlsx(xlsx);
            var r2 = PinchKliche.ParseXlsx(xlsx);
            string s1 = JsonSerializer.Serialize(new { r1.streams, r1.hoursPerYear, r1.warnings }, Json);
            string s2 = JsonSerializer.Serialize(new { r2.streams, r2.hoursPerYear, r2.warnings }, Json);
            Assert.Equal(s1, s2);
        }
    }
}



