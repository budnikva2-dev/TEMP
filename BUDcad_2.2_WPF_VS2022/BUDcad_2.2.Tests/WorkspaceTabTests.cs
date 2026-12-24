

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // Сп3 (TASK_13): юнит-тесты НЕ-UI части рабочих вкладок «Схема | Пинч | Отчёт | Журнал»:
    // round-trip сериализации выбранной вкладки (ProjectData.UiActiveTab через НАСТОЯЩИЙ
    // ProjectSerializer.Save/Load), дефолты старых проектов (JSON без узла — вкладка «Схема»,
    // без ошибок чтения), нормализация имён (ProjectTabs.Normalize), кольцевой журнал
    // решателя (В-1: последние 200 событий, классификация уровня), текстовый отчёт пинч-анализа
    // (PinchReportText по настоящему PinchEngine). Всё чистое и без контролов — гоняется
    // на любой платформе (как HenGoldenTests/PinchMappingTests).
    public class WorkspaceTabTests
    {
        private static string TempJson()
        {
            return Path.Combine(Path.GetTempPath(), "budcad_wt_" + Guid.NewGuid().ToString("N") + ".json");
        }

        // ════════════════ Сериализация выбранной вкладки (round-trip) ════════════════

        [Fact]
        public void UiActiveTab_RoundTrip_AllTabs()
        {
            // Все четыре имени вкладок сохраняются и читаются обратно без изменений.
            foreach (string tab in new[] { ProjectTabs.Scheme, ProjectTabs.Pinch, ProjectTabs.Report, ProjectTabs.Journal })
            {
                var data = new ProjectData { Objects = new List<ObjectData>(), Connections = new List<ConnectionData>(), UiActiveTab = tab };
                string path = TempJson();
                try
                {
                    ProjectSerializer.Save(path, data);
                    var back = ProjectSerializer.Load(path);
                    Assert.NotNull(back);
                    Assert.Equal(tab, back.UiActiveTab);
                }
                finally
                {
                    try { File.Delete(path); } catch { /* страховка: временный файл */ }
                }
            }
        }

        [Fact]
        public void UiActiveTab_OldProject_WithoutField_DefaultsToScheme()
        {
            // Старый проект БЕЗ узла «UiActiveTab» читается без ошибок; отсутствующее поле
            // = null; нормализация (как в ApplyProjectData) даёт вкладку «Схема».
            string path = TempJson();
            try
            {
                File.WriteAllText(path, "{\"Version\": 55, \"Objects\": [], \"Connections\": []}");
                var back = ProjectSerializer.Load(path);
                Assert.NotNull(back);
                Assert.Null(back.UiActiveTab);
                Assert.Equal(ProjectTabs.Scheme, ProjectTabs.Normalize(back.UiActiveTab));
            }
            finally
            {
                try { File.Delete(path); } catch { /* страховка: временный файл */ }
            }
        }

        [Fact]
        public void UiActiveTab_RoundTrip_DoesNotTouchOtherData()
        {
            // Новое поле не ломает остальную полезную нагрузку проекта.
            var data = new ProjectData
            {
                Objects = new List<ObjectData> { new ObjectData { Id = 7, Kind = 1, Name = "Сепаратор 1", X = 1.5f, Y = -2.25f } },
                Connections = new List<ConnectionData>(),
                UiActiveTab = ProjectTabs.Journal
            };
            string path = TempJson();
            try
            {
                ProjectSerializer.Save(path, data);
                var back = ProjectSerializer.Load(path);
                Assert.NotNull(back);
                Assert.Single(back.Objects);
                Assert.Equal(7, back.Objects[0].Id);
                Assert.Equal("Сепаратор 1", back.Objects[0].Name);
                Assert.Equal(1.5f, back.Objects[0].X);
                Assert.Equal(-2.25f, back.Objects[0].Y);
                Assert.Equal(ProjectTabs.Journal, back.UiActiveTab);
            }
            finally
            {
                try { File.Delete(path); } catch { /* страховка: временный файл */ }
            }
        }

        // ════════════════ Нормализация имён вкладок ════════════════

        [Fact]
        public void ProjectTabs_Normalize_UnknownFallsBackToScheme()
        {
            // Известные имена — как есть; null/пустое/неизвестное/чужой регистр — «Схема».
            Assert.Equal(ProjectTabs.Scheme, ProjectTabs.Normalize(ProjectTabs.Scheme));
            Assert.Equal(ProjectTabs.Pinch, ProjectTabs.Normalize(ProjectTabs.Pinch));
            Assert.Equal(ProjectTabs.Report, ProjectTabs.Normalize(ProjectTabs.Report));
            Assert.Equal(ProjectTabs.Journal, ProjectTabs.Normalize(ProjectTabs.Journal));
            Assert.Equal(ProjectTabs.Scheme, ProjectTabs.Normalize(null));
            Assert.Equal(ProjectTabs.Scheme, ProjectTabs.Normalize(""));
            Assert.Equal(ProjectTabs.Scheme, ProjectTabs.Normalize("Пинч "));
            Assert.Equal(ProjectTabs.Scheme, ProjectTabs.Normalize("пинч"));
            Assert.Equal(ProjectTabs.Scheme, ProjectTabs.Normalize("Мусор"));
        }

        // ════════════════ Кольцевой журнал решателя (В-1: 200 + уровни) ════════════════

        [Fact]
        public void SolverJournal_Ring_CapsAtCapacity()
        {
            // В-1 (дефолт): хранятся последние 200 событий, старшие вытесняются.
            var j = new SolverJournal(SolverJournal.DefaultCapacity);
            DateTime t0 = new DateTime(2026, 11, 27, 3, 15, 0);
            for (int i = 1; i <= 250; i++) j.Add("Событие " + i.ToString(CultureInfo.InvariantCulture), t0.AddSeconds(i));
            Assert.Equal(SolverJournal.DefaultCapacity, j.Count);
            var lines = j.Lines();
            Assert.Equal(SolverJournal.DefaultCapacity, lines.Count);
            Assert.EndsWith("Событие 51", lines[0]);   // вытеснены события 1–50
            Assert.EndsWith("Событие 250", lines[lines.Count - 1]);
        }

        [Fact]
        public void SolverJournal_LevelOf_Markers()
        {
            // Классификация по маркерам сообщений Log(): регистр учитывается.
            Assert.Equal(SolverJournalLevel.Error, SolverJournal.LevelOf("ОШИБКА гидравлики: сеть не собралась"));
            Assert.Equal(SolverJournalLevel.Error, SolverJournal.LevelOf("ГИДРАВЛИКА ОШИБКА: узел 3:n5 изолирован"));
            Assert.Equal(SolverJournalLevel.Error, SolverJournal.LevelOf("АВАРИЯ: «Датчик 1» = 12.5 — ВЫШЕ верхней границы"));
            Assert.Equal(SolverJournalLevel.Warning, SolverJournal.LevelOf("ВНИМАНИЕ: перепад давления 8.2 бар"));
            Assert.Equal(SolverJournalLevel.Warning, SolverJournal.LevelOf("Гидравлический расчёт не сошёлся"));
            Assert.Equal(SolverJournalLevel.Warning, SolverJournal.LevelOf("ЗАГРУЗКА: заблокирован — выполняется расчёт"));
            Assert.Equal(SolverJournalLevel.Warning, SolverJournal.LevelOf("Не удалось сохранить отчёт"));
            Assert.Equal(SolverJournalLevel.Info, SolverJournal.LevelOf("Симуляция запущена (dt = 1 с)"));
            Assert.Equal(SolverJournalLevel.Info, SolverJournal.LevelOf("Авария снята: «Датчик 1» вернулся в норму"));
            Assert.Equal(SolverJournalLevel.Info, SolverJournal.LevelOf(null));
        }

        // ════════════════ Текстовый отчёт пинч-анализа (Р-21) ════════════════

        [Fact]
        public void PinchReportText_ReflectsTargetingAndCulture()
        {
            // Отчёт строится по настоящему PinchEngine: цели присутствуют, числа —
            // InvariantCulture (десятичная точка), пустой таргетинг не роняет построение.
            var streams = new List<PinchStream>
            {
                new PinchStream { Name = "Г1 (реактор вых.)", IsHot = true,  Ts = 150, Tt = 60, CpKW = 2 },
                new PinchStream { Name = "Х1 (сырьё)",        IsHot = false, Ts = 40,  Tt = 120, CpKW = 3 },
            };
            var res = PinchEngine.Target(streams, 10);
            string text = PinchReportText.Build(new DateTime(2026, 11, 27, 3, 15, 0), new PinchStudioSnapshot
            {
                Streams = streams,
                Result = res,
                Design = null,
                HoursPerYear = 8000,
                EspRubPerYear = 1234567.5,
                EspNote = "ok"
            });
            Assert.Contains("ОТЧЁТ ПО ПИНЧ-АНАЛИЗУ", text);
            string qhLine = text.Split('\n').First(l => l.Contains("QHmin (горячая утилита)"));
            Assert.Contains("QHmin (горячая утилита) = " + res.QHmin.ToString("0.#", CultureInfo.InvariantCulture) + " кВт", qhLine);
            Assert.DoesNotContain(",", qhLine); // InvariantCulture: десятичная точка, не запятая
            Assert.Contains("Синтез сети не выполнялся", text);

            string empty = PinchReportText.Build(new DateTime(2026, 11, 27, 3, 15, 0), new PinchStudioSnapshot());
            Assert.Contains("Таргетинг не выполнен", empty);
        }
    }
}



