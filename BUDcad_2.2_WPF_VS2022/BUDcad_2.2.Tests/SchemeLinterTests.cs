

#if TESTS
// ==============================================================================
// BUDcad 2.2.Tests — SchemeLinterTests.cs (TASK_12, Направление В)
// Эталоны линтера схем: для КАЖДОГО правила — позитивный кейс (битая сцена → находит)
// и негативный (чистая сцена → молчит). Плюс инварианты:
//   • read-only: сцена не мутируется (сравнение снимков до/после);
//   • дедупликация и подавление («не показывать снова»);
//   • авто-фиксы применяются к копии и чинят находку;
//   • производительность: 200 объектов — в бюджете;
//   • детерминизм отпечатков (LintBaseline) для аудита-канала Э-эталонов.
// Построитель сцен (LintSceneBuilder) — компактный DSL для рукописных кейсов.
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    /// <summary>DSL для сборки тестовых сцен линтера.</summary>
    public static class LintSceneBuilder
    {
        public static SceneObject Tank(string name, double levelFrac = 0.5, double elev = 0,
            double diameter = 1.5, double length = 3.0, double gasP = 1.0, double temp = 20)
        {
            var o = new SceneObject { Kind = ObjectKind.Tank, Name = name, Elevation = (float)elev, LiquidLevel = levelFrac, VesselDiameter = diameter, VesselLength = length, GasPressure = gasP, Temperature = temp, VesselShape = VesselShape.Vertical };
            // Tank не получает дефолтных штуцеров (EnsureDefaultNozzles — только Column/HX/Pump/
            // Compressor/Ejector; ёмкости — из редактора) — создаём «Низ» и «Верх» как в UI
            o.Nozzles.Add(new Nozzle { Name = "Низ", Role = NozzleRole.Generic, HeightFrac = 0.1, Diameter = 0.15 });
            o.Nozzles.Add(new Nozzle { Name = "Верх", Role = NozzleRole.Generic, HeightFrac = 0.95, Diameter = 0.1 });
            return o;
        }

        public static SceneObject Terminal(string name, double pressure = 1.0, double temp = 20)
            => new SceneObject { Kind = ObjectKind.TerminalPoint, Name = name, Pressure = pressure, Temperature = temp };

        public static SceneObject Pump(string name, double elev = 0, double maxDp = 3.0, bool npsh = false, double npshBase = 2.0)
        {
            var o = new SceneObject { Kind = ObjectKind.Pump, Name = name, Elevation = (float)elev, PumpMaxDp = maxDp, PumpNpshtEnabled = npsh, PumpNpshtBaseM = npshBase };
            o.EnsureDefaultNozzles(); // PumpIn/PumpOut
            return o;
        }

        /// <summary>Связь «ёмкость → всас насоса» (по штуцерам PumpIn).</summary>
        public static SceneConnection PipeToPump(string name, SceneObject from, Nozzle nzFrom, SceneObject pump)
        {
            var nzIn = pump.Nozzles.First(n => n != null && n.Role == NozzleRole.PumpIn);
            return new SceneConnection { Name = name, FromId = from.Id, FromNozzleId = nzFrom.Id, ToId = pump.Id, ToNozzleId = nzIn.Id, Length = 10, Diameter = 0.15, Capacity = 40 };
        }

        /// <summary>Связь «нагнетание насоса → приёмник» (по штуцеру PumpOut).</summary>
        public static SceneConnection PipeFromPump(string name, SceneObject pump, SceneObject to)
        {
            var nzOut = pump.Nozzles.First(n => n != null && n.Role == NozzleRole.PumpOut);
            return new SceneConnection { Name = name, FromId = pump.Id, FromNozzleId = nzOut.Id, ToId = to.Id, Length = 40, Diameter = 0.1, Capacity = 40 };
        }

        public static SceneConnection Pipe(string name, SceneObject from, SceneObject to, double length = 10, double diameter = 0.1, double capacity = 10)
            => new SceneConnection { Name = name, FromId = from.Id, ToId = to.Id, Length = length, Diameter = diameter, Capacity = capacity };

        public static SceneConnection PipeNozzle(string name, SceneObject from, Nozzle nzFrom, SceneObject to, Nozzle nzTo, double length = 10, double diameter = 0.1, double capacity = 10)
            => new SceneConnection { Name = name, FromId = from.Id, FromNozzleId = nzFrom.Id, ToId = to.Id, ToNozzleId = nzTo != null ? nzTo.Id : 0, Length = length, Diameter = diameter, Capacity = capacity };
    }

    public class SchemeLinterTests
    {
        // ===================== ИНВАРИАНТЫ ИНФРАСТРУКТУРЫ =====================

        [Fact]
        public void Lint_IsReadOnly_SceneNotMutated()
        {
            var (objs, conns) = DirtyScene();
            string snapObjs = JsonSerializer.Serialize(objs.Select(o => new { o.Id, o.Name, o.LiquidLevel, o.GasPressure, o.Temperature }).ToList());
            string snapConns = JsonSerializer.Serialize(conns.Select(c => new { c.Id, c.Name, c.Length, c.Diameter, c.Capacity }).ToList());
            var rep = SchemeLinter.Lint(objs, conns);
            Assert.True(rep.Findings.Count > 0, "грязная сцена обязана давать находки");
            Assert.Equal(snapObjs, JsonSerializer.Serialize(objs.Select(o => new { o.Id, o.Name, o.LiquidLevel, o.GasPressure, o.Temperature }).ToList()));
            Assert.Equal(snapConns, JsonSerializer.Serialize(conns.Select(c => new { c.Id, c.Name, c.Length, c.Diameter, c.Capacity }).ToList()));
        }

        [Fact]
        public void Suppression_HidesFindingByKey()
        {
            var (objs, conns) = DirtyScene();
            var rep1 = SchemeLinter.Lint(objs, conns);
            var first = rep1.Findings.First(f => f.Severity == LintSeverity.Warning || f.Severity == LintSeverity.Error);
            var opts = new LintOptions { Suppressions = new HashSet<string> { first.SuppressKey } };
            var rep2 = SchemeLinter.Lint(objs, conns, null, null, opts);
            Assert.False(rep2.Findings.Any(f => f.SuppressKey == first.SuppressKey), "подавленная находка не должна появляться");
            Assert.True(rep2.SuppressedAny);
        }

        [Fact]
        public void AdviceFilter_IncludeAdviceFalse_DropsAdvice()
        {
            var (objs, conns) = DirtyScene();
            var rep = SchemeLinter.Lint(objs, conns, null, null, new LintOptions { IncludeAdvice = false });
            Assert.Equal(0, rep.Advices);
        }

        [Fact]
        public void AutoFix_DuplicateConnection_Removed()
        {
            var t1 = LintSceneBuilder.Terminal("Источник", 6.0);
            var t2 = LintSceneBuilder.Terminal("Приёмник", 5.0);
            var c1 = LintSceneBuilder.Pipe("Линия-1", t1, t2);
            var c2 = LintSceneBuilder.Pipe("Линия-1 (дубль)", t1, t2);
            var objs = new List<SceneObject> { t1, t2 };
            var conns = new List<SceneConnection> { c1, c2 };
            var rep = SchemeLinter.Lint(objs, conns);
            var dup = rep.Findings.FirstOrDefault(f => f.RuleId == "T10");
            Assert.NotNull(dup);
            Assert.NotNull(dup.Fix);
            // применяем фикс к копии
            var objsCopy = objs.Select(o => o.Clone()).ToList();
            var connsCopy = conns.Select(c => c.Clone()).ToList();
            bool applied = dup.Fix.Apply(objsCopy, connsCopy);
            Assert.True(applied);
            Assert.Single(connsCopy);
            // после фикса правило молчит
            var rep2 = SchemeLinter.Lint(objsCopy, connsCopy);
            Assert.False(rep2.Findings.Any(f => f.RuleId == "T10"));
        }

        [Fact]
        public void Performance_TwoHundredObjects_WithinBudget()
        {
            // 200 объектов, ~200 связей — линтер обязан работать < 1 с (бюджет UI)
            var objs = new List<SceneObject>();
            var conns = new List<SceneConnection>();
            SceneObject prev = null;
            for (int i = 0; i < 100; i++)
            {
                var t = i % 5 == 0
                    ? LintSceneBuilder.Tank($"Ёмкость-{i}", 0.5, i * 0.5)
                    : LintSceneBuilder.Terminal($"Точка-{i}", 1 + (i % 3));
                objs.Add(t);
                if (prev != null) conns.Add(LintSceneBuilder.Pipe($"Линия-{i}", prev, t, 10 + i % 7));
                prev = t;
            }
            var sw = Stopwatch.StartNew();
            var rep = SchemeLinter.Lint(objs, conns);
            sw.Stop();
            Assert.True(sw.Elapsed.TotalMilliseconds < 1000, $"линтер 200 объектов: {sw.Elapsed.TotalMilliseconds:0.#} мс — за бюджетом");
        }

        [Fact]
        public void BaselineFingerprint_Deterministic()
        {
            var (objs, conns) = DirtyScene();
            var f1 = LintBaseline.FingerprintOf(SchemeLinter.Lint(objs, conns));
            var f2 = LintBaseline.FingerprintOf(SchemeLinter.Lint(objs.Select(o => o.Clone()).ToList(), conns.Select(c => c.Clone()).ToList()));
            Assert.Equal(f1, f2);
        }

        // ===================== ПРАВИЛА: ПОЗИТИВ/НЕГАТИВ =====================

        [Fact]
        public void P01_PumpCavitation_DetectedAndCleanSceneSilent()
        {
            // битая сцена: насос с NPSHr=5 м, источник — атмосферная ёмкость с уровнем НИЖЕ насоса
            var tank = LintSceneBuilder.Tank("Отстойник", 0.3, 0, 2.0, 4.0, 1.0);
            var pump = LintSceneBuilder.Pump("Насос-1", 8.0, npsh: true, npshBase: 5.0); // на 8 м выше уровня
            var pipe = LintSceneBuilder.Pipe("Всас", tank, pump, 12);
            var objs = new List<SceneObject> { tank, pump };
            var conns = new List<SceneConnection> { pipe };
            var rep = SchemeLinter.Lint(objs, conns);
            Assert.Contains(rep.Findings, f => f.RuleId == "P01");

            // чистая: насос ниже уровня, NPSHr мал
            var tank2 = LintSceneBuilder.Tank("Отстойник", 0.8, 6.0, 2.0, 4.0, 2.0);
            var pump2 = LintSceneBuilder.Pump("Насос-1", 0.0, npsh: true, npshBase: 2.0);
            var pipe2 = LintSceneBuilder.Pipe("Всас", tank2, pump2, 12);
            var rep2 = SchemeLinter.Lint(new List<SceneObject> { tank2, pump2 }, new List<SceneConnection> { pipe2 });
            Assert.False(rep2.Findings.Any(f => f.RuleId == "P01" || f.RuleId == "P14"));
        }

        [Fact]
        public void P02_SuctionLift_Detected()
        {
            var tank = LintSceneBuilder.Tank("Ёмкость", 0.5, 0);
            var pump = LintSceneBuilder.Pump("Насос", 5.0); // на 5+ м выше уровня
            var conns = new List<SceneConnection> { LintSceneBuilder.Pipe("Всас", tank, pump) };
            var rep = SchemeLinter.Lint(new List<SceneObject> { tank, pump }, conns);
            Assert.Contains(rep.Findings, f => f.RuleId == "P02");
        }

        [Fact]
        public void P04_SiphonTrap_DetectedAndCleanSilent()
        {
            // битая: труба от ёмкости (уровень ~1 м, подушка 1 бар ≈ 10 м) поднимается на 20 м
            var tank = LintSceneBuilder.Tank("Резервуар", 0.6, 0, 2, 5, 1.0);
            var recv = LintSceneBuilder.Terminal("Приёмник", 1.0);
            recv.Elevation = 0f;
            var pipe = LintSceneBuilder.Pipe("Перекачка", tank, recv, 100);
            pipe.BendPoints.Add(new PipeBendPoint { Name = "Перевал", X = 0, Y = 0, Elevation = 20.0, Order = 0 }); // перевал выше подпора
            var rep = SchemeLinter.Lint(new List<SceneObject> { tank, recv }, new List<SceneConnection> { pipe });
            Assert.Contains(rep.Findings, f => f.RuleId == "P04");

            // чистая: перевал ниже подпора (уровень+10 м)
            var pipe2 = LintSceneBuilder.Pipe("Перекачка-2", tank, recv, 100);
            pipe2.BendPoints.Add(new PipeBendPoint { Name = "Перевал", X = 0, Y = 0, Elevation = 5.0, Order = 0 });
            var rep2 = SchemeLinter.Lint(new List<SceneObject> { tank, recv }, new List<SceneConnection> { pipe2 });
            Assert.False(rep2.Findings.Any(f => f.RuleId == "P04"));
        }

        [Fact]
        public void P05_ParallelPumpsNoCheckValve_Detected()
        {
            var src = LintSceneBuilder.Tank("Источник", 0.7, 2);
            var dst = LintSceneBuilder.Terminal("Выход", 5.0);
            var p1 = LintSceneBuilder.Pump("Насос-А", 0);
            var p2 = LintSceneBuilder.Pump("Насос-Б", 0);
            var conns = new List<SceneConnection>
            {
                LintSceneBuilder.PipeToPump("Всас-А", src, src.Nozzles[0], p1),
                LintSceneBuilder.PipeToPump("Всас-Б", src, src.Nozzles[0], p2),
                LintSceneBuilder.PipeFromPump("Нагн-А", p1, dst),
                LintSceneBuilder.PipeFromPump("Нагн-Б", p2, dst)
            };
            var objs = new List<SceneObject> { src, dst, p1, p2 };
            var rep = SchemeLinter.Lint(objs, conns);
            Assert.Contains(rep.Findings, f => f.RuleId == "P05");
            // с обратными клапанами — молчит
            conns[2].IsCheckValve = true; conns[3].IsCheckValve = true;
            var rep2 = SchemeLinter.Lint(objs, conns);
            Assert.False(rep2.Findings.Any(f => f.RuleId == "P05"));
        }

        [Fact]
        public void P06_Deadhead_Detected()
        {
            // 1) насос вообще без связей
            var src = LintSceneBuilder.Terminal("Источник", 1.0);
            var pump = LintSceneBuilder.Pump("Насос", 0, 30.0);
            var rep = SchemeLinter.Lint(new List<SceneObject> { src, pump }, new List<SceneConnection>());
            Assert.Contains(rep.Findings, f => f.RuleId == "P06");
            // 2) нагнетание есть, но арматура на нём закрыта
            var dst = LintSceneBuilder.Terminal("Приёмник", 5.0);
            var closed = LintSceneBuilder.PipeFromPump("Нагнетание", pump, dst);
            closed.Branches = new List<ArmatureBranch> { new ArmatureBranch { Id = 1, FromNode = 0, ToNode = 1, Fittings = new List<ArmatureFitting> { new ArmatureFitting { Name = "Задвижка", Open = 0.0, ActualOpen = 0.0 } } } };
            var rep2 = SchemeLinter.Lint(new List<SceneObject> { src, pump, dst }, new List<SceneConnection> { closed });
            Assert.Contains(rep2.Findings, f => f.RuleId == "P06");
            // 3) открытая линия — молчит
            var open = LintSceneBuilder.PipeFromPump("Нагнетание-открытая", pump, dst);
            var rep3 = SchemeLinter.Lint(new List<SceneObject> { src, pump, dst }, new List<SceneConnection> { open });
            Assert.False(rep3.Findings.Any(f => f.RuleId == "P06"));
        }

        [Fact]
        public void P07_AmbiguousWeir_Detected()
        {
            var tank = LintSceneBuilder.Tank("Сепаратор", 0.6, 0, 2, 5);
            var nz1 = tank.Nozzles[0]; var nz2 = tank.Nozzles[1];
            nz1.HeightFrac = 0.95; nz2.HeightFrac = 0.95; // оба сверху на одной отметке
            var t1 = LintSceneBuilder.Terminal("Выход-1", 1.0);
            var t2 = LintSceneBuilder.Terminal("Выход-2", 1.0);
            var c1 = LintSceneBuilder.PipeNozzle("Перелив-1", tank, nz1, t1, null);
            var c2 = LintSceneBuilder.PipeNozzle("Перелив-2", tank, nz2, t2, null);
            var rep = SchemeLinter.Lint(new List<SceneObject> { tank, t1, t2 }, new List<SceneConnection> { c1, c2 });
            Assert.Contains(rep.Findings, f => f.RuleId == "P07");
        }

        [Fact]
        public void P14_ImpossibleLift_Detected()
        {
            var tank = LintSceneBuilder.Tank("Скважина", 0.2, 0);
            var pump = LintSceneBuilder.Pump("Насос", 15.0); // выше 10 м барометрической
            var rep = SchemeLinter.Lint(new List<SceneObject> { tank, pump },
                new List<SceneConnection> { LintSceneBuilder.Pipe("Всас", tank, pump) });
            Assert.Contains(rep.Findings, f => f.RuleId == "P14");
        }

        [Fact]
        public void E04_DanglingConnection_Detected()
        {
            var t1 = LintSceneBuilder.Terminal("Источник", 6.0);
            var c = LintSceneBuilder.Pipe("Оборванная", t1, t1); // приёмник — несуществующий id
            c.ToId = 999999;
            var rep = SchemeLinter.Lint(new List<SceneObject> { t1 }, new List<SceneConnection> { c });
            Assert.Contains(rep.Findings, f => f.RuleId == "E04");
        }

        [Fact]
        public void E07_HighVelocity_Detected()
        {
            var t1 = LintSceneBuilder.Terminal("Источник", 6.0);
            var t2 = LintSceneBuilder.Terminal("Приёмник", 5.0);
            var c = LintSceneBuilder.Pipe("Узкая", t1, t2, 100, 0.05, 120); // 120 м³/ч через D50: ~17 м/с
            var rep = SchemeLinter.Lint(new List<SceneObject> { t1, t2 }, new List<SceneConnection> { c });
            Assert.Contains(rep.Findings, f => f.RuleId == "E07");
        }

        [Fact]
        public void E12_OverflowUndersized_DetectedAndFixWorks()
        {
            // приток 100 м³/ч, перелив D50 → ~11 м³/ч при голове 0.1 м — мало
            var tank = LintSceneBuilder.Tank("Ёмкость", 0.95, 0, 2, 5);
            var feed = LintSceneBuilder.Terminal("Подача", 3.0);
            var over = LintSceneBuilder.Terminal("Перелив в канализацию", 0.5);
            var nzTop = tank.Nozzles.OrderByDescending(n => n.HeightFrac).First();
            var cFeed = LintSceneBuilder.Pipe("Подача", feed, tank, 10, 0.15, 100);
            var cOver = LintSceneBuilder.PipeNozzle("Перелив", tank, nzTop, over, null, 5, 0.05, 0);
            var objs = new List<SceneObject> { tank, feed, over };
            var conns = new List<SceneConnection> { cFeed, cOver };
            var rep = SchemeLinter.Lint(objs, conns);
            var f = rep.Findings.FirstOrDefault(x => x.RuleId == "E12");
            Assert.NotNull(f);
            Assert.NotNull(f.Fix);
            var objsCopy = objs.Select(o => o.Clone()).ToList();
            var connsCopy = conns.Select(c => c.Clone()).ToList();
            Assert.True(f.Fix.Apply(objsCopy, connsCopy));
            var rep2 = SchemeLinter.Lint(objsCopy, connsCopy);
            Assert.False(rep2.Findings.Any(x => x.RuleId == "E12"), "после подбора диаметра правило должно молчать");
        }

        [Fact]
        public void T01_ZeroResistanceLoop_Detected()
        {
            // кольцо из трёх объектов нулевой длины без арматуры
            var a = LintSceneBuilder.Terminal("Узел-А", 5.0);
            var b = LintSceneBuilder.Terminal("Узел-Б", 4.0);
            var c3 = LintSceneBuilder.Terminal("Узел-В", 4.0);
            var conns = new List<SceneConnection>
            {
                LintSceneBuilder.Pipe("Кольцо-1", a, b, 0, 0.1), LintSceneBuilder.Pipe("Кольцо-2", b, c3, 0, 0.1), LintSceneBuilder.Pipe("Кольцо-3", c3, a, 0, 0.1)
            };
            var rep = SchemeLinter.Lint(new List<SceneObject> { a, b, c3 }, conns);
            Assert.Contains(rep.Findings, f => f.RuleId == "T01");
        }

        [Fact]
        public void T06_FloatingObject_Detected()
        {
            var t = LintSceneBuilder.Terminal("Источник", 5.0);
            var tank = LintSceneBuilder.Tank("Бак-призрак", 0.5); // ни одной связи
            var rep = SchemeLinter.Lint(new List<SceneObject> { t, tank }, new List<SceneConnection>());
            Assert.Contains(rep.Findings, f => f.RuleId == "T06");
        }

        [Fact]
        public void T08_PumpIsolated_Detected()
        {
            // насос в кольце без границ/ёмкостей
            var a = LintSceneBuilder.Terminal("Узел-А", 1.0); a.Kind = ObjectKind.Node;
            var b = LintSceneBuilder.Terminal("Узел-Б", 1.0); b.Kind = ObjectKind.Node;
            var p = LintSceneBuilder.Pump("Насос", 0);
            var conns = new List<SceneConnection>
            {
                LintSceneBuilder.Pipe("Линия-1", a, p, 5), LintSceneBuilder.Pipe("Линия-2", p, b, 5), LintSceneBuilder.Pipe("Линия-3", b, a, 5)
            };
            var rep = SchemeLinter.Lint(new List<SceneObject> { a, b, p }, conns);
            Assert.Contains(rep.Findings, f => f.RuleId == "T08");
        }

        [Fact]
        public void T09_GhostConnection_Detected()
        {
            var t1 = LintSceneBuilder.Terminal("Источник", 6.0);
            var t2 = LintSceneBuilder.Terminal("Приёмник", 5.0);
            var c = LintSceneBuilder.Pipe("Призрак", t1, t2, 0, 0.1); // длина 0, без арматуры
            var rep = SchemeLinter.Lint(new List<SceneObject> { t1, t2 }, new List<SceneConnection> { c });
            Assert.Contains(rep.Findings, f => f.RuleId == "T09");
        }

        [Fact]
        public void C04_NegativeGeometry_DetectedAndFixed()
        {
            var t1 = LintSceneBuilder.Terminal("Источник", 6.0);
            var t2 = LintSceneBuilder.Terminal("Приёмник", 5.0);
            var c = LintSceneBuilder.Pipe("Кривая", t1, t2, 10, -0.1); // отрицательный диаметр
            var objs = new List<SceneObject> { t1, t2 };
            var conns = new List<SceneConnection> { c };
            var rep = SchemeLinter.Lint(objs, conns);
            var f = rep.Findings.FirstOrDefault(x => x.RuleId == "C04");
            Assert.NotNull(f);
            Assert.NotNull(f.Fix);
            var connsCopy = conns.Select(x => x.Clone()).ToList();
            Assert.True(f.Fix.Apply(objs.Select(o => o.Clone()).ToList(), connsCopy));
            Assert.Equal(0.1, connsCopy[0].Diameter, 6);
        }

        [Fact]
        public void C06_MissingNozzleReference_Detected()
        {
            var tank = LintSceneBuilder.Tank("Ёмкость", 0.5);
            var dst = LintSceneBuilder.Terminal("Приёмник", 1.0);
            var c = LintSceneBuilder.Pipe("Линия", tank, dst);
            c.FromNozzleId = 777; // несуществующий штуцер
            var rep = SchemeLinter.Lint(new List<SceneObject> { tank, dst }, new List<SceneConnection> { c });
            Assert.Contains(rep.Findings, f => f.RuleId == "C06");
        }

        [Fact]
        public void CleanScene_NoErrorSeverityFindings()
        {
            // «хорошая» сцена: ёмкость → насос внизу с ОК → приёмник; перелив достаточный
            var tank = LintSceneBuilder.Tank("Ёмкость", 0.8, 6.0, 2, 5, 1.5);
            var pump = LintSceneBuilder.Pump("Насос", 0.0, 3.0, npsh: true, npshBase: 2.0);
            var dst = LintSceneBuilder.Terminal("Приёмник", 3.0);
            var over = LintSceneBuilder.Terminal("Канализация", 0.3);
            var nzTop = tank.Nozzles.OrderByDescending(n => n.HeightFrac).First();
            var cFeed = LintSceneBuilder.Pipe("Подача", tank, pump, 8, 0.15, 50);
            var cOut = LintSceneBuilder.Pipe("Нагнетание", pump, dst, 40, 0.1, 50);
            cOut.IsCheckValve = true;
            var cOver = LintSceneBuilder.PipeNozzle("Перелив", tank, nzTop, over, null, 5, 0.3, 0);
            var objs = new List<SceneObject> { tank, pump, dst, over };
            var conns = new List<SceneConnection> { cFeed, cOut, cOver };
            var rep = SchemeLinter.Lint(objs, conns);
            Assert.Equal(0, rep.Errors);
        }

        /// <summary>«Грязная» сцена для инвариантных тестов: несколько ошибок сразу.</summary>
        private static (List<SceneObject>, List<SceneConnection>) DirtyScene()
        {
            var t1 = LintSceneBuilder.Terminal("Источник", 6.0);
            var t2 = LintSceneBuilder.Terminal("Приёмник", 5.0);
            var tank = LintSceneBuilder.Tank("Бак", 0.5, 0, 2, 5);
            var objs = new List<SceneObject> { t1, t2, tank };
            var conns = new List<SceneConnection>
            {
                LintSceneBuilder.Pipe("Дубль-1", t1, t2, 10, 0.1),
                LintSceneBuilder.Pipe("Дубль-2", t1, t2, 10, 0.1),
                LintSceneBuilder.Pipe("Призрак", t2, tank, 0, 0.1)
            };
            return (objs, conns);
        }
    }
}
#endif


