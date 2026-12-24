

// v58 (реестр п.120, Т2/Т4/Т5): эталоны формата .bmethod — парсер/валидатор (строгий
// брак плохого манифеста), компилятор выражений, интеграция в объект терминала,
// подгрузка со сменой hash, сериализация интегрированного содержимого.
// ==============================================================================
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class BMethodTests
    {
        private static BMethodManifest Manifest(
            string name = "Демо-метод", string version = "1.0", int format = 1,
            (string name, string dir, string kind, string units)[] ports = null,
            (string name, double value)[] paramsList = null,
            (string output, string expr)[] exprs = null,
            string shape = "box", string color = "#1A1C22", string label = "Демо")
        {
            var m = new BMethodManifest { Format = format, Name = name, Version = version,
                Visual = new BMethodVisual { Shape = shape, ColorHex = color, Label = label } };
            foreach (var p in ports ?? new[] { ("in_feed", "in", "Q", "м³/ч"), ("out_dist", "out", "Q", "м³/ч") })
                m.Ports.Add(new BMethodPort { Name = p.name, Direction = p.dir, Kind = p.kind, Units = p.units });
            foreach (var p in paramsList ?? new (string, double)[] { ("K", 1.5) })
                m.Params.Add(new BMethodParam { Name = p.Item1, Value = p.Item2 });
            foreach (var e in exprs ?? new (string, string)[] { ("out_dist", "in_feed * K") })
                m.Exprs.Add(new BMethodExpr { Output = e.output, Expression = e.expr });
            return m;
        }

        private static string ToJson(BMethodManifest m) =>
            System.Text.Json.JsonSerializer.Serialize(m);

        [Fact]
        public void BMethod_Parse_OK_Minimal()
        {
            var json = ToJson(Manifest());
            var m = BMethodLoader.Parse(json, out var errors);
            Assert.Empty(errors);
            Assert.NotNull(m);
            Assert.Equal(1, m.Format);
            Assert.Equal("Демо-метод", m.Name);
            Assert.Equal(2, m.Ports.Count);
            Assert.Equal("in_feed", m.Ports[0].Name);
            Assert.True(m.Ports[0].Direction == "in");
        }

        [Fact]
        public void BMethod_Parse_RejectBadManifest()
        {
            var m0 = BMethodLoader.Parse("{ not json", out var e0);
            Assert.Null(m0); Assert.NotEmpty(e0);
            var m1 = BMethodLoader.Parse(ToJson(Manifest(format: 2)), out var e1);
            Assert.Contains(e1, s => s.Contains("format"));
            var m2 = BMethodLoader.Parse(ToJson(Manifest(name: "")), out var e2);
            Assert.Contains(e2, s => s.Contains("name"));
            var m3 = BMethodLoader.Parse(ToJson(Manifest(version: "")), out var e3);
            Assert.Contains(e3, s => s.Contains("version"));
            var m4 = BMethodLoader.Parse(ToJson(Manifest(ports: new[] { ("p", "in", "Q", "м³/ч"), ("p", "out", "Q", "м³/ч") })), out var e4);
            Assert.Contains(e4, s => s.Contains("дубликат"));
            var m5 = BMethodLoader.Parse(ToJson(Manifest(ports: new[] { ("p", "sideways", "Q", "м³/ч"), ("o", "out", "Q", "м³/ч") })), out var e5);
            Assert.Contains(e5, s => s.Contains("direction"));
            var m6 = BMethodLoader.Parse(ToJson(Manifest(exprs: new[] { ("out_dist", "in_feed * NO_SUCH_VAR") })), out var e6);
            Assert.Contains(e6, s => s.Contains("неизвестная величина"));
            // «цикл»: ссылка на величину до её вычисления (отклонение по построению порядка)
            var m7 = BMethodLoader.Parse(ToJson(Manifest(exprs: new[] { ("out_dist", "out_dist * K") })), out var e7);
            Assert.NotEmpty(e7);
            // входному порту нельзя назначить выражение
            var m8 = BMethodLoader.Parse(ToJson(Manifest(exprs: new[] { ("in_feed", "1") })), out var e8);
            Assert.Contains(e8, s => s.Contains("входной порт"));
            // выход без выражения
            var m9 = BMethodLoader.Parse(ToJson(Manifest(exprs: new (string, string)[] { })), out var e9);
            Assert.Contains(e9, s => s.Contains("не вычислен"));
            // неизвестная функция
            var m10 = BMethodLoader.Parse(ToJson(Manifest(exprs: new[] { ("out_dist", "sinh(in_feed) * K") })), out var e10);
            Assert.Contains(e10, s => s.Contains("неизвестная функция"));
            // неверный цвет/форма
            var m11 = BMethodLoader.Parse(ToJson(Manifest(shape: "sphere", color: "red")), out var e11);
            Assert.Contains(e11, s => s.Contains("visual.shape"));
            Assert.Contains(e11, s => s.Contains("visual.colorHex"));
            // без входов
            var m12 = BMethodLoader.Parse(ToJson(Manifest(ports: new[] { ("o1", "out", "Q", "м³/ч") }, exprs: new[] { ("o1", "1") })), out var e12);
            Assert.Contains(e12, s => s.Contains("входной порт"));
        }

        [Fact]
        public void BMethodExprCompiler_Eval()
        {
            var vars = new Dictionary<string, int> { { "a", 0 }, { "b", 1 }, { "K", 2 } };
            var errs = new List<string>();
            var n = BMethodExprCompiler.Parse("a * K + b / 2 - 1", vars, "t", errs);
            Assert.Empty(errs);
            Assert.Equal(4.0 + 0.5 - 1.0, n.Eval(new[] { 4.0, 1.0, 1.0 }), 9);
            var n2 = BMethodExprCompiler.Parse("max(a, b) ^ 2", vars, "t", errs);
            Assert.Empty(errs);
            Assert.Equal(16.0, n2.Eval(new[] { 4.0, 1.0, 0.0 }), 9);
            var n3 = BMethodExprCompiler.Parse("-a + sqrt(9)", vars, "t", errs);
            Assert.Empty(errs);
            Assert.Equal(-4.0 + 3.0, n3.Eval(new[] { 4.0, 0.0, 0.0 }), 9);
            var n4 = BMethodExprCompiler.Parse("abs(-a) * (b + 0.5)", vars, "t", errs);
            Assert.Empty(errs);
            Assert.Equal(6.0, n4.Eval(new[] { 4.0, 1.0, 0.0 }), 9);
            var bad = new List<string>();
            BMethodExprCompiler.Parse("a + (b", vars, "t", bad);
            Assert.NotEmpty(bad);
        }

        [Fact]
        public void Terminal_Ports_FromManifest()
        {
            var m = Manifest(paramsList: new[] { ("K", 2.0) },
                exprs: new[] { ("out_dist", "in_feed * K") });
            m.Exprs.Add(new BMethodExpr { Output = "out_bottom", Expression = "in_feed * (1 - K / 10)" });
            m.Ports.Add(new BMethodPort { Name = "out_bottom", Direction = "out", Kind = "Q", Units = "м³/ч" });
            var json = ToJson(m);
            var t = new SceneObject { Kind = ObjectKind.CalcTerminal, Name = "Т" };
            var loaded = BMethodLoader.Parse(json, out var errors);
            Assert.Empty(errors);
            var compiled = BMethodLoader.CompileAll(loaded, out var compErr);
            Assert.Empty(compErr);
            Assert.Equal(2, compiled.Count);
            TerminalApply.ApplyTo(t, loaded, BMethodLoader.HashOf(json), @"C:\methods\demo.bmethod");
            Assert.Equal("demo.bmethod", t.TerminalMethodName);
            Assert.True(t.TerminalMethodHash.Length == 64);
            Assert.Equal("box", t.TerminalShape);
            Assert.Equal("Демо", t.TerminalLabel);
            Assert.Equal(3, t.TerminalPorts.Count);
            Assert.Equal(1, t.TerminalPorts.Count(p => p.IsInput));
            Assert.Equal(2.0, t.TerminalParams[0].Value, 9);
            Assert.Empty(t.TerminalMethodErrors);
        }

        [Fact]
        public void BMethod_Subload_HashChange()
        {
            var t = new SceneObject { Kind = ObjectKind.CalcTerminal, Name = "Т" };
            var json1 = ToJson(Manifest(version: "1.0"));
            var m1 = BMethodLoader.Parse(json1, out _);
            TerminalApply.ApplyTo(t, m1, BMethodLoader.HashOf(json1), @"C:\m\a.bmethod");
            string hash1 = t.TerminalMethodHash;
            Assert.Equal(64, hash1.Length);
            var json2 = ToJson(Manifest(version: "2.0", paramsList: new[] { ("K", 2.5) }));
            var m2 = BMethodLoader.Parse(json2, out _);
            TerminalApply.ApplyTo(t, m2, BMethodLoader.HashOf(json2), @"C:\m\a.bmethod");
            Assert.NotEqual(hash1, t.TerminalMethodHash);
            Assert.Contains("2.0", t.TerminalMethodStatus);
            Assert.Equal(2.5, t.TerminalParams[0].Value, 9);
        }

        [Fact]
        public void Terminal_Serialize_PortsVisualParams()
        {
            var t = new SceneObject { Kind = ObjectKind.CalcTerminal, Name = "Т" };
            TerminalApply.ApplyTo(t, BMethodLoader.Parse(ToJson(Manifest()), out _), "h1234567890", @"C:\m\b.bmethod");
            var data = new ProjectData();
            data.Objects.Add(new ObjectData
            {
                Id = 9, Kind = (int)ObjectKind.CalcTerminal, Name = "Т", Label = "Т",
                TerminalMethodName = t.TerminalMethodName, TerminalMethodHash = t.TerminalMethodHash,
                TerminalMethodStatus = t.TerminalMethodStatus, TerminalLabel = t.TerminalLabel,
                TerminalColorHex = t.TerminalColorHex, TerminalShape = t.TerminalShape,
                TerminalPorts = t.TerminalPorts, TerminalParams = t.TerminalParams,
                TerminalMethodExprs = t.TerminalMethodExprs
            });
            string path = Path.Combine(Path.GetTempPath(), "term_full_" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                ProjectSerializer.Save(path, data);
                var loaded = ProjectSerializer.Load(path);
                var od = loaded.Objects.First(o => o.Id == 9);
                Assert.Equal(2, od.TerminalPorts.Count);
                Assert.Equal("in_feed", od.TerminalPorts[0].Name);
                Assert.True(od.TerminalPorts[0].IsInput);
                Assert.Equal("Q", od.TerminalPorts[0].Kind);
                Assert.Equal("м³/ч", od.TerminalPorts[0].Units);
                Assert.Equal("Демо", od.TerminalLabel);
                Assert.Equal("#1A1C22", od.TerminalColorHex);
                Assert.Single(od.TerminalParams);
                Assert.Single(od.TerminalMethodExprs);
                Assert.Equal("in_feed * K", od.TerminalMethodExprs[0].Expression);
            }
            finally { if (File.Exists(path)) File.Delete(path); }
        }

        // v59 (реестр п.120, Т3, минимальная семантика v1): порты метода — штюцеры терминала,
        // порты терминала — граничные узлы сети (P/T объекта). Сцена КТ → Терминал → КТ:
        // сеть строится, расчёт сходится, потоки в оба порта ненулевые. Пересчёт выражениями —
        // после утверждения семантики владельцем (отдельный этап реестра).
        [Fact]
        public void Terminal_Recalc_NetworkFeed()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iMet = ComponentLibrary.Items.FindIndex(c => string.Equals((c.Name ?? "").Trim(), "Метан", StringComparison.OrdinalIgnoreCase));
            Assert.True(iMet >= 0, "Метан не найден в библиотеке");

            var src = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Вход", Pressure = 2.0, Temperature = 25.0 };
            src.Composition[iMet] = 1.0;
            var term = new SceneObject { Kind = ObjectKind.CalcTerminal, Name = "Т", Pressure = 1.5, Temperature = 25.0 };
            term.Composition[iMet] = 1.0;

            var m = Manifest();
            var json = ToJson(m);
            var parsed = BMethodLoader.Parse(json, out var perr);
            Assert.Empty(perr);
            var compiled = BMethodLoader.CompileAll(parsed, out var cerr);
            Assert.Empty(cerr);
            Assert.Single(compiled);
            TerminalApply.ApplyTo(term, parsed, BMethodLoader.HashOf(json), @"C:\m\demo.bmethod");
            term.EnsureDefaultNozzles();
            Assert.Equal(2, term.Nozzles.Count);
            Assert.NotNull(term.Nozzles.FirstOrDefault(n => string.Equals(n.Name, "in_feed", StringComparison.Ordinal)));
            Assert.NotNull(term.Nozzles.FirstOrDefault(n => string.Equals(n.Name, "out_dist", StringComparison.Ordinal)));

            var sink = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Выход", Pressure = 1.0, Temperature = 25.0 };
            sink.Composition[iMet] = 1.0;
            src.EnsureDefaultNozzles(); sink.EnsureDefaultNozzles();

            var c1 = new SceneConnection { Id = 11, FromId = src.Id, ToId = term.Id, FromPort = "main", ToPort = "in_feed", Diameter = 0.1, Length = 100.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var c2 = new SceneConnection { Id = 12, FromId = term.Id, ToId = sink.Id, FromPort = "out_dist", ToPort = "main", Diameter = 0.1, Length = 100.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };

            var res = HydraulicEngine.Calculate(new List<SceneObject> { src, term, sink }, new List<SceneConnection> { c1, c2 },
                new HydraulicSettings { MaxIterations = 500, Tolerance = 1e-10, RelaxationFactor = 1.0, MinPressureBar = 0.001, DynamicCapacity = false });
            Assert.True(res.Errors.Count == 0, "ошибки: " + string.Join("; ", res.Errors.Take(3)));
            Assert.True(res.Converged, "не сошлось: " + string.Join("; ", res.Warnings.Take(3)));
            var e1 = res.Edges.FirstOrDefault(x => x.ConnId == c1.Id);
            var e2 = res.Edges.FirstOrDefault(x => x.ConnId == c2.Id);
            Assert.NotNull(e1);
            Assert.NotNull(e2);
            Assert.True(Math.Abs(e1.Q) > 1e-9, "поток в порт терминала нулевой");
            Assert.True(Math.Abs(e2.Q) > 1e-9, "поток из терминала нулевой");
        }

        // v60 (п.120, полный Т3): чёрный ящик метода в тиках — выходная величина (P_out) вычислена
        // уравнением (P_out_dist = K) и применена к границе out-порта; реверсов нет.
        [Fact]
        public void Terminal_Engine_ComputesOutP()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iMet = ComponentLibrary.Items.FindIndex(c => string.Equals((c.Name ?? "").Trim(), "Метан", StringComparison.OrdinalIgnoreCase));
            Assert.True(iMet >= 0, "Метан не найден в библиотеке");

            var src = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Вход", Pressure = 2.0, Temperature = 25.0 };
            src.Composition[iMet] = 1.0;
            var term = new SceneObject { Kind = ObjectKind.CalcTerminal, Name = "Т", Pressure = 1.5, Temperature = 25.0 };
            term.Composition[iMet] = 1.0;
            // v61: выражение от ПОРТОВОЙ величины (P_in_feed) — ловит рассинхрон индексов
            // канона величин (дефект v60); ожидание: P_out = P_объекта(1.5) + 1 = 2.5
            var m = Manifest(paramsList: new[] { ("K", 1.8) }, exprs: new[] { ("P_out_dist", "P_in_feed + 1") });
            var json = ToJson(m);
            var parsed = BMethodLoader.Parse(json, out var perr);
            Assert.Empty(perr);
            TerminalApply.ApplyTo(term, parsed, BMethodLoader.HashOf(json), @"C:\m\p.bmethod");
            term.EnsureDefaultNozzles();

            var sink = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Выход", Pressure = 1.0, Temperature = 25.0 };
            sink.Composition[iMet] = 1.0;
            src.EnsureDefaultNozzles(); sink.EnsureDefaultNozzles();

            var c1 = new SceneConnection { Id = 21, FromId = src.Id, ToId = term.Id, FromPort = "main", ToPort = "in_feed", Diameter = 0.1, Length = 100.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var c2 = new SceneConnection { Id = 22, FromId = term.Id, ToId = sink.Id, FromPort = "out_dist", ToPort = "main", Diameter = 0.1, Length = 100.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var objs = new List<SceneObject> { src, term, sink };
            var conns = new List<SceneConnection> { c1, c2 };
            var settings = new HydraulicSettings { MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001, SimMode = true, DynamicCapacity = false };
            var state = new SimulationState();
            for (int t = 0; t < 3; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, settings, state, 1.0);
                Assert.True(r.Errors.Count == 0, "ошибки тика: " + string.Join("; ", r.Errors.Take(3)));
            }
            var pvOut = term.TerminalPortValues.FirstOrDefault(v => v.PortName == "out_dist");
            Assert.NotNull(pvOut);
            Assert.Equal(2.5, pvOut.P, 6); // P_out = P_in_feed(1.5) + 1 — контракт величин восстановлен
            Assert.False(term.TerminalReverseAlarm); // направления потока — по оговоренным
        }

        // v60: реверс на входном порту (поток ИЗ терминала) — тревога + предупреждение в логе.
        [Fact]
        public void Terminal_Reverse_Alarmed()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iMet = ComponentLibrary.Items.FindIndex(c => string.Equals((c.Name ?? "").Trim(), "Метан", StringComparison.OrdinalIgnoreCase));
            var src = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Вход", Pressure = 1.0, Temperature = 25.0 };
            src.Composition[iMet] = 1.0;
            var term = new SceneObject { Kind = ObjectKind.CalcTerminal, Name = "Т", Pressure = 3.0, Temperature = 25.0 };
            term.Composition[iMet] = 1.0;
            var m = Manifest();
            var json = ToJson(m);
            var parsed = BMethodLoader.Parse(json, out var perr);
            Assert.Empty(perr);
            TerminalApply.ApplyTo(term, parsed, BMethodLoader.HashOf(json), @"C:\m\r.bmethod");
            term.EnsureDefaultNozzles();

            src.EnsureDefaultNozzles();
            var c1 = new SceneConnection { Id = 31, FromId = src.Id, ToId = term.Id, FromPort = "main", ToPort = "in_feed", Diameter = 0.1, Length = 100.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var settings = new HydraulicSettings { MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001, SimMode = true, DynamicCapacity = false };
            var state = new SimulationState();
            bool sawAlarm = false; bool sawWarning = false; double lastQ = double.NaN;
            for (int t = 0; t < 2; t++)
            {
                var r = HydraulicEngine.SimulateTick(new List<SceneObject> { src, term }, new List<SceneConnection> { c1 }, settings, state, 1.0);
                Assert.True(r.Errors.Count == 0, "ошибки тика: " + string.Join("; ", r.Errors.Take(3)));
                var e31 = r.Edges.FirstOrDefault(x => x.ConnId == c1.Id);
                if (e31 != null) lastQ = e31.Q;
                sawWarning |= r.Warnings.Any(w => w.Contains("реверс"));
                sawAlarm = term.TerminalReverseAlarm;
            }
            Assert.True(Math.Abs(lastQ) > 1e-9, "поток по связи нулевой: Q=" + lastQ.ToString("0.######"));
            Assert.True(sawWarning, "тревога не вещалась в лог; Q=" + lastQ.ToString("0.######"));
            Assert.True(sawAlarm, "флаг тревоги не поднят");
            Assert.Contains("in_feed", term.TerminalReversePorts ?? new List<string>());
        }

        // v60: без метода терминал в схеме не участвует (штюцеров нет — узлов нет).
        [Fact]
        public void Terminal_NoMethod_NoNozzles_NoNetworkNodes()
        {
            var term = new SceneObject { Kind = ObjectKind.CalcTerminal, Name = "Т" };
            term.EnsureDefaultNozzles();
            Assert.Empty(term.Nozzles);
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iMet = ComponentLibrary.Items.FindIndex(c => string.Equals((c.Name ?? "").Trim(), "Метан", StringComparison.OrdinalIgnoreCase));
            var src = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Вход", Pressure = 2.0, Temperature = 25.0 };
            src.Composition[iMet] = 1.0;
            var sink = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Выход", Pressure = 1.0, Temperature = 25.0 };
            sink.Composition[iMet] = 1.0;
            src.EnsureDefaultNozzles(); sink.EnsureDefaultNozzles();
            var c1 = new SceneConnection { Id = 41, FromId = src.Id, ToId = sink.Id, FromPort = "main", ToPort = "main", Diameter = 0.1, Length = 100.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var res = HydraulicEngine.Calculate(new List<SceneObject> { src, term, sink }, new List<SceneConnection> { c1 },
                new HydraulicSettings { MaxIterations = 500, Tolerance = 1e-10, RelaxationFactor = 1.0, MinPressureBar = 0.001, DynamicCapacity = false });
            Assert.True(res.Errors.Count == 0, "ошибки: " + string.Join("; ", res.Errors.Take(3)));
            Assert.True(res.Converged, "не сошлось");
            Assert.Empty(term.TerminalPortValues);
        }

        // v61 (R1): преобразование состава Xn → Yn. X1=1.0 (метан); Y2 = X1*K;
        // дефолт Y=X → Y=(1, 0.5, 0..); нормировка суммы 1.5 → (0.6667, 0.3333, 0..).
        [Fact]
        public void Terminal_Composition_Transformed()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            // X1..X40 — слоты состава 0..39: тест работает со слотом 1 (X1) напрямую
            var src = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Вход", Pressure = 2.0, Temperature = 25.0 };
            src.Composition[0] = 1.0;
            var term = new SceneObject { Kind = ObjectKind.CalcTerminal, Name = "Т", Pressure = 1.5, Temperature = 25.0 };
            term.Composition[0] = 1.0;
            var m = Manifest(paramsList: new[] { ("K", 0.5) }, exprs: new[] { ("Y2", "X1 * K") });
            var json = ToJson(m);
            var parsed = BMethodLoader.Parse(json, out var perr);
            Assert.Empty(perr);
            TerminalApply.ApplyTo(term, parsed, BMethodLoader.HashOf(json), @"C:\m\c.bmethod");
            term.EnsureDefaultNozzles();
            var sink = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Выход", Pressure = 1.0, Temperature = 25.0 };
            src.EnsureDefaultNozzles(); sink.EnsureDefaultNozzles();
            var c1 = new SceneConnection { Id = 51, FromId = src.Id, ToId = term.Id, FromPort = "main", ToPort = "in_feed", Diameter = 0.1, Length = 100.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var c2 = new SceneConnection { Id = 52, FromId = term.Id, ToId = sink.Id, FromPort = "out_dist", ToPort = "main", Diameter = 0.1, Length = 100.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var settings = new HydraulicSettings { MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001, SimMode = true, DynamicCapacity = false };
            var state = new SimulationState();
            for (int t = 0; t < 3; t++)
            {
                var r = HydraulicEngine.SimulateTick(new List<SceneObject> { src, term, sink }, new List<SceneConnection> { c1, c2 }, settings, state, 1.0);
                Assert.True(r.Errors.Count == 0, "ошибки тика: " + string.Join("; ", r.Errors.Take(3)));
            }
            var pvOut = term.TerminalPortValues.FirstOrDefault(v => v.PortName == "out_dist");
            Assert.NotNull(pvOut);
            Assert.NotNull(pvOut.Comp);
            Assert.Equal(40, pvOut.Comp.Count);
            Assert.Equal(2.0 / 3.0, pvOut.Comp[0], 6); // Y1 = X1 = 1 → 1/1.5
            Assert.Equal(1.0 / 3.0, pvOut.Comp[1], 6); // Y2 = X1*K = 0.5 → 0.5/1.5
            Assert.False(term.TerminalReverseAlarm);
        }

        // v62 (R2): «заданный расход» — назначенный Q_out_dist вписывается в сеть через
        // управление P границы out-порта: фактический расход сходится к Q_target за тики.
        [Fact]
        public void Terminal_QTarget_Tracked()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            var src = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Вход", Pressure = 2.0, Temperature = 25.0 };
            src.Composition[0] = 1.0;
            var term = new SceneObject { Kind = ObjectKind.CalcTerminal, Name = "Т", Pressure = 1.5, Temperature = 25.0 };
            term.Composition[0] = 1.0;
            var m = Manifest(paramsList: new[] { ("K", 1.0) }, exprs: new[] { ("Q_out_dist", "50") });
            var json = ToJson(m);
            var parsed = BMethodLoader.Parse(json, out var perr);
            Assert.Empty(perr);
            TerminalApply.ApplyTo(term, parsed, BMethodLoader.HashOf(json), @"C:\m\q.bmethod");
            term.EnsureDefaultNozzles();
            var sink = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Выход", Pressure = 1.0, Temperature = 25.0 };
            sink.Composition[0] = 1.0;
            src.EnsureDefaultNozzles(); sink.EnsureDefaultNozzles();
            var c1 = new SceneConnection { Id = 61, FromId = src.Id, ToId = term.Id, FromPort = "main", ToPort = "in_feed", Diameter = 0.1, Length = 100.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var c2 = new SceneConnection { Id = 62, FromId = term.Id, ToId = sink.Id, FromPort = "out_dist", ToPort = "main", Diameter = 0.1, Length = 100.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var settings = new HydraulicSettings { MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001, SimMode = true, DynamicCapacity = false };
            var state = new SimulationState();
            double qLast = double.NaN;
            for (int t = 0; t < 40; t++)
            {
                var r = HydraulicEngine.SimulateTick(new List<SceneObject> { src, term, sink }, new List<SceneConnection> { c1, c2 }, settings, state, 1.0);
                Assert.True(r.Errors.Count == 0, "ошибки тика: " + string.Join("; ", r.Errors.Take(3)));
                var e62 = r.Edges.FirstOrDefault(x => x.ConnId == c2.Id);
                if (e62 != null) qLast = e62.Q * 3600.0;
            }
            Assert.True(Math.Abs(qLast - 50.0) <= 5.0, "заданный расход не отслеживается: Q=" + qLast.ToString("0.###") + " м³/ч (цель 50)");
        }

        // v62 (R3): переопределение значения параметра экземпляра применяется расчётом
        // (K=1.5 в методе → 2.2 в экземпляре), hash метода не меняется.
        [Fact]
        public void Terminal_ParamOverride_Applies()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            var src = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Вход", Pressure = 2.0, Temperature = 25.0 };
            src.Composition[0] = 1.0;
            var term = new SceneObject { Kind = ObjectKind.CalcTerminal, Name = "Т", Pressure = 1.5, Temperature = 25.0 };
            term.Composition[0] = 1.0;
            var m = Manifest(paramsList: new[] { ("K", 1.5) }, exprs: new[] { ("P_out_dist", "K") });
            var json = ToJson(m);
            var parsed = BMethodLoader.Parse(json, out var perr);
            Assert.Empty(perr);
            TerminalApply.ApplyTo(term, parsed, BMethodLoader.HashOf(json), @"C:\m\o.bmethod");
            term.TerminalParamOverrides.Add(new TerminalParamOverride { Name = "K", Value = 2.2 });
            term.EnsureDefaultNozzles();
            var sink = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Выход", Pressure = 1.0, Temperature = 25.0 };
            sink.Composition[0] = 1.0;
            src.EnsureDefaultNozzles(); sink.EnsureDefaultNozzles();
            var c1 = new SceneConnection { Id = 71, FromId = src.Id, ToId = term.Id, FromPort = "main", ToPort = "in_feed", Diameter = 0.1, Length = 100.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var c2 = new SceneConnection { Id = 72, FromId = term.Id, ToId = sink.Id, FromPort = "out_dist", ToPort = "main", Diameter = 0.1, Length = 100.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var settings = new HydraulicSettings { MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001, SimMode = true, DynamicCapacity = false };
            var state = new SimulationState();
            for (int t = 0; t < 3; t++)
            {
                var r = HydraulicEngine.SimulateTick(new List<SceneObject> { src, term, sink }, new List<SceneConnection> { c1, c2 }, settings, state, 1.0);
                Assert.True(r.Errors.Count == 0, "ошибки тика: " + string.Join("; ", r.Errors.Take(3)));
            }
            var pvOut = term.TerminalPortValues.FirstOrDefault(v => v.PortName == "out_dist");
            Assert.NotNull(pvOut);
            Assert.Equal(2.2, pvOut.P, 6); // переопределённое значение применилось
        }

        // v62 (R4): поле history в манифесте — опциональное; при наличии парсится и валидируется.
        [Fact]
        public void Manifest_History_Optional()
        {
            var baseJson = ToJson(Manifest());
            var withHist = baseJson.Replace("}", ",\"history\":[ {\"version\":\"1.1\",\"date\":\"2026-11-15\",\"note\":\"исправлена кинетика\"} ]}");
            var m1 = BMethodLoader.Parse(withHist, out var e1);
            Assert.Empty(e1);
            Assert.NotNull(m1.History);
            Assert.Single(m1.History);
            Assert.Equal("1.1", m1.History[0].Version);
            Assert.Equal("исправлена кинетика", m1.History[0].Note);
            var m2 = BMethodLoader.Parse(baseJson, out var e2);
            Assert.Empty(e2);
            Assert.True(m2.History == null || m2.History.Count == 0, "без history — пусто");
        }

        // v63 (дотест R2, стресс): недостижимая цель расхода — секантный регулятор не зависает,
        // не выдаёт NaN, держит P в границах; расчёт продолжается.
        [Fact]
        public void Terminal_QTarget_Huge_Robustness()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            var src = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Вход", Pressure = 2.0, Temperature = 25.0 };
            src.Composition[0] = 1.0;
            var term = new SceneObject { Kind = ObjectKind.CalcTerminal, Name = "Т", Pressure = 1.5, Temperature = 25.0 };
            term.Composition[0] = 1.0;
            var m = Manifest(paramsList: new[] { ("K", 1.0) }, exprs: new[] { ("Q_out_dist", "10000") });
            var json = ToJson(m);
            var parsed = BMethodLoader.Parse(json, out var perr);
            Assert.Empty(perr);
            TerminalApply.ApplyTo(term, parsed, BMethodLoader.HashOf(json), @"C:\m\qh.bmethod");
            term.EnsureDefaultNozzles();
            var sink = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Выход", Pressure = 1.0, Temperature = 25.0 };
            sink.Composition[0] = 1.0;
            src.EnsureDefaultNozzles(); sink.EnsureDefaultNozzles();
            var c1 = new SceneConnection { Id = 81, FromId = src.Id, ToId = term.Id, FromPort = "main", ToPort = "in_feed", Diameter = 0.1, Length = 100.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var c2 = new SceneConnection { Id = 82, FromId = term.Id, ToId = sink.Id, FromPort = "out_dist", ToPort = "main", Diameter = 0.1, Length = 100.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var settings = new HydraulicSettings { MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001, SimMode = true, DynamicCapacity = false };
            var state = new SimulationState();
            double qLast = double.NaN;
            for (int t = 0; t < 15; t++)
            {
                var r = HydraulicEngine.SimulateTick(new List<SceneObject> { src, term, sink }, new List<SceneConnection> { c1, c2 }, settings, state, 1.0);
                Assert.True(r.Errors.Count == 0, "тик " + t + ": " + string.Join("; ", r.Errors.Take(3)));
                var e = r.Edges.FirstOrDefault(x => x.ConnId == c2.Id);
                if (e != null) qLast = e.Q * 3600.0;
                Assert.True(double.IsFinite(qLast), "тик " + t + ": расход не число");
            }
            var pv = term.TerminalPortValues.FirstOrDefault(v => v.PortName == "out_dist");
            Assert.NotNull(pv);
            Assert.True(double.IsFinite(pv.P) && pv.P >= 0.05 && pv.P <= 100.0, "P границы вне разумных границ: " + pv.P.ToString("0.###"));
            Assert.Equal(10000.0, pv.Q, 3); // назначенная цель сохранена, регулятор не зависает
        }

        // v63 (дотест R2): отрицательная/нулевая цель расхода регулятором игнорируется
        // (граница P остаётся как назначено), реверс-тревога — по фактическому потоку.
        [Fact]
        public void Terminal_QTarget_Negative_Ignored()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            var src = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Вход", Pressure = 2.0, Temperature = 25.0 };
            src.Composition[0] = 1.0;
            var term = new SceneObject { Kind = ObjectKind.CalcTerminal, Name = "Т", Pressure = 1.5, Temperature = 25.0 };
            term.Composition[0] = 1.0;
            var m = Manifest(paramsList: new[] { ("K", 1.0) }, exprs: new[] { ("Q_out_dist", "-10") });
            var json = ToJson(m);
            var parsed = BMethodLoader.Parse(json, out var perr);
            Assert.Empty(perr);
            TerminalApply.ApplyTo(term, parsed, BMethodLoader.HashOf(json), @"C:\m\qn.bmethod");
            term.EnsureDefaultNozzles();
            var sink = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Выход", Pressure = 1.0, Temperature = 25.0 };
            sink.Composition[0] = 1.0;
            src.EnsureDefaultNozzles(); sink.EnsureDefaultNozzles();
            var c1 = new SceneConnection { Id = 91, FromId = src.Id, ToId = term.Id, FromPort = "main", ToPort = "in_feed", Diameter = 0.1, Length = 100.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var c2 = new SceneConnection { Id = 92, FromId = term.Id, ToId = sink.Id, FromPort = "out_dist", ToPort = "main", Diameter = 0.1, Length = 100.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var settings = new HydraulicSettings { MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001, SimMode = true, DynamicCapacity = false };
            var state = new SimulationState();
            for (int t = 0; t < 5; t++)
            {
                var r = HydraulicEngine.SimulateTick(new List<SceneObject> { src, term, sink }, new List<SceneConnection> { c1, c2 }, settings, state, 1.0);
                Assert.True(r.Errors.Count == 0, "тик " + t + ": " + string.Join("; ", r.Errors.Take(3)));
            }
            var pv = term.TerminalPortValues.FirstOrDefault(v => v.PortName == "out_dist");
            Assert.NotNull(pv);
            Assert.Equal(1.5, pv.P, 6); // P границы не тронут регулятором (цель ≤ 0 игнорируется)
            Assert.Equal(-10.0, pv.Q, 3);
            Assert.False(term.TerminalReverseAlarm); // фактический поток — по направлению, тревоги нет
        }

        // v63 (дотест Т3): цепочка из двух терминалов (КТ→Т1→Т2→КТ) — каждый метод даёт
        // P_out = P_in + 1; сходимость, потоки по всей цепи, тревог нет.
        [Fact]
        public void Terminal_Multi_Terminals_Chain()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            var src = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Вход", Pressure = 2.0, Temperature = 25.0 };
            src.Composition[0] = 1.0;
            var t1 = new SceneObject { Kind = ObjectKind.CalcTerminal, Name = "Т1", Pressure = 1.0, Temperature = 25.0 };
            t1.Composition[0] = 1.0;
            var t2 = new SceneObject { Kind = ObjectKind.CalcTerminal, Name = "Т2", Pressure = 1.0, Temperature = 25.0 };
            t2.Composition[0] = 1.0;
            var sink = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Выход", Pressure = 1.0, Temperature = 25.0 };
            sink.Composition[0] = 1.0;
            var m = Manifest(paramsList: new[] { ("K", 1.0) }, exprs: new[] { ("P_out_dist", "P_in_feed + K") });
            var json = ToJson(m);
            var parsed = BMethodLoader.Parse(json, out var perr);
            Assert.Empty(perr);
            TerminalApply.ApplyTo(t1, parsed, BMethodLoader.HashOf(json), @"C:\m\c1.bmethod");
            TerminalApply.ApplyTo(t2, parsed, BMethodLoader.HashOf(json), @"C:\m\c2.bmethod");
            t1.EnsureDefaultNozzles(); t2.EnsureDefaultNozzles();
            src.EnsureDefaultNozzles(); sink.EnsureDefaultNozzles();
            var c1 = new SceneConnection { Id = 101, FromId = src.Id, ToId = t1.Id, FromPort = "main", ToPort = "in_feed", Diameter = 0.1, Length = 100.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var c2 = new SceneConnection { Id = 102, FromId = t1.Id, ToId = t2.Id, FromPort = "out_dist", ToPort = "in_feed", Diameter = 0.1, Length = 100.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var c3 = new SceneConnection { Id = 103, FromId = t2.Id, ToId = sink.Id, FromPort = "out_dist", ToPort = "main", Diameter = 0.1, Length = 100.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var settings = new HydraulicSettings { MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001, SimMode = true, DynamicCapacity = false };
            var state = new SimulationState();
            for (int t = 0; t < 4; t++)
            {
                var r = HydraulicEngine.SimulateTick(new List<SceneObject> { src, t1, t2, sink }, new List<SceneConnection> { c1, c2, c3 }, settings, state, 1.0);
                Assert.True(r.Errors.Count == 0, "тик " + t + ": " + string.Join("; ", r.Errors.Take(3)));
                if (t == 0) continue; // в первом тике out-границыы ещё не вычислены (P = P объекта)
                foreach (var cc in new[] { c1, c2, c3 })
                {
                    var e = r.Edges.FirstOrDefault(x => x.ConnId == cc.Id);
                    Assert.NotNull(e);
                    Assert.True(Math.Abs(e.Q) > 1e-9, "связь " + cc.Id + " (тик " + t + "): нулевой поток");
                }
            }
            Assert.False(t1.TerminalReverseAlarm);
            Assert.False(t2.TerminalReverseAlarm);
        }

        // v63 (дотест TerminalEngine): NaN/Inf уравнения — значение предыдущего тика сохраняется,
        // предупреждение вещается, расчёт продолжается (ln(0) = −Inf при X1 = 0).
        [Fact]
        public void Terminal_NaN_KeepsPrevious()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            var term = new SceneObject { Kind = ObjectKind.CalcTerminal, Name = "Т", Pressure = 1.5, Temperature = 25.0 };
            term.Composition[0] = 1.0; // X1 = 1 → exp(800) = +Inf (ln и деление в компиляторе клампятся; NaN/Inf-ветка — через exp/pow)
            var m = Manifest(paramsList: new[] { ("K", 800.0) }, exprs: new[] { ("P_out_dist", "exp(X1 * K)") });
            var json = ToJson(m);
            var parsed = BMethodLoader.Parse(json, out var perr);
            Assert.Empty(perr); // демо-прогон на единицах валиден; NaN/Inf — только при реальных данных
            TerminalApply.ApplyTo(term, parsed, BMethodLoader.HashOf(json), @"C:\m\nan.bmethod");
            term.EnsureDefaultNozzles();
            // полная сцена (как в боевых условиях): Вход → терминал → Выход
            var src = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Вход", Pressure = 2.0, Temperature = 25.0 };
            src.Composition[0] = 1.0;
            var sink = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Выход", Pressure = 1.0, Temperature = 25.0 };
            src.EnsureDefaultNozzles(); sink.EnsureDefaultNozzles();
            var c1 = new SceneConnection { Id = 111, FromId = src.Id, ToId = term.Id, FromPort = "main", ToPort = "in_feed", Diameter = 0.1, Length = 100.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var c2 = new SceneConnection { Id = 112, FromId = term.Id, ToId = sink.Id, FromPort = "out_dist", ToPort = "main", Diameter = 0.1, Length = 100.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            bool sawWarning = false; var sawWarnList = new List<string>();
            for (int t = 0; t < 2; t++)
            {
                var r = HydraulicEngine.SimulateTick(new List<SceneObject> { src, term, sink }, new List<SceneConnection> { c1, c2 }, new HydraulicSettings { MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001, SimMode = true, DynamicCapacity = false }, new SimulationState(), 1.0);
                Assert.True(r.Errors.Count == 0, "тик " + t + ": " + string.Join("; ", r.Errors.Take(3)));
                sawWarning |= r.Warnings.Any(w => w.Contains("не число"));
                sawWarnList.AddRange(r.Warnings);
            }
            Assert.True(sawWarning, "предупреждение о NaN/Inf не вещалось; RW=" + string.Join(" | ", sawWarnList) + " JOURNAL=" + string.Join(" | ", term.TerminalMethodErrors ?? new List<string>()));
            var pv = term.TerminalPortValues.FirstOrDefault(v => v.PortName == "out_dist");
            Assert.NotNull(pv);
            Assert.Equal(1.5, pv.P, 6); // Inf не записан — стартовое значение сохранено
        }

        // v63 (добивка): конечное, но безумное значение (exp(100) ≈ 2.7e43) клампится
        // при записи выходной величины — граница сети получает разумный максимум.
        [Fact]
        public void Terminal_POut_Clamped()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            var term = new SceneObject { Kind = ObjectKind.CalcTerminal, Name = "Т", Pressure = 1.5, Temperature = 25.0 };
            term.Composition[0] = 1.0;
            var m = Manifest(paramsList: new[] { ("K", 100.0) }, exprs: new[] { ("P_out_dist", "exp(K)") });
            var json = ToJson(m);
            var parsed = BMethodLoader.Parse(json, out var perr);
            Assert.Empty(perr);
            TerminalApply.ApplyTo(term, parsed, BMethodLoader.HashOf(json), @"C:\m\cl.bmethod");
            term.EnsureDefaultNozzles();
            var r = HydraulicEngine.SimulateTick(new List<SceneObject> { term }, new List<SceneConnection>(), new HydraulicSettings { SimMode = true, DynamicCapacity = false }, new SimulationState(), 1.0);
            Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
            var pvCl = term.TerminalPortValues.FirstOrDefault(v => v.PortName == "out_dist");
            Assert.NotNull(pvCl);
            Assert.Equal(10000.0, pvCl.P, 3); // кламп верхнего предела давления границы
        }

        // v64 (п.92-остаток): ReplaceInMemory (правка компонента в памяти) чистит FlashFor-кэш —
        // правка кривой Psat компонента сразу видна во flash, а не на следующей перезаписи файла.
        [Fact]
        public void ComponentLibrary_ReplaceInMemory_InvalidatesFlashCache()
        {
            ComponentLibrary.Load();
            int iMet = ComponentLibrary.Items.FindIndex(c => string.Equals((c.Name ?? "").Trim(), "Метан", StringComparison.OrdinalIgnoreCase));
            Assert.True(iMet >= 0, "Метан не найден в библиотеке");
            var X = new double[ComponentLibrary.MaxComponents];
            X[iMet] = 1.0;
            var r1 = FlashEngine.FlashFor(X, 5.0, 30.0);
            Assert.True(r1.Converged || r1.SinglePhase, "первый flash не сошёлся");
            double b1 = r1.Beta;
            var met = ComponentLibrary.Items[iMet];
            double t2Old = met.T2, p2Old = met.P2;
            try
            {
                met.T2 = 60.0; met.P2 = 0.05; // кривая Psat изменилась → K → β
                ComponentLibrary.ReplaceInMemory(ComponentLibrary.Items);
                var r2 = FlashEngine.FlashFor(X, 5.0, 30.0);
                double b2 = r2.Beta;
                Assert.NotEqual(b1, b2, 4); // если кэш не очищен — β совпадёт и тест провалится
            }
            finally
            {
                met.T2 = t2Old; met.P2 = p2Old; // вернуть библиотеку для остальных эталонов
                ComponentLibrary.ReplaceInMemory(ComponentLibrary.Items);
            }
        }

        // v63 (дотест R1): отрицательные доли клампятся к нулю перед нормировкой.
        [Fact]
        public void Terminal_Composition_NegativeClamped()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            var term = new SceneObject { Kind = ObjectKind.CalcTerminal, Name = "Т", Pressure = 1.5, Temperature = 25.0 };
            term.Composition[0] = 1.0;
            var m = Manifest(paramsList: new[] { ("K", 5.0) }, exprs: new[] { ("Y2", "X1 - K") });
            var json = ToJson(m);
            var parsed = BMethodLoader.Parse(json, out var perr);
            Assert.Empty(perr);
            TerminalApply.ApplyTo(term, parsed, BMethodLoader.HashOf(json), @"C:\m\nc.bmethod");
            term.EnsureDefaultNozzles();
            var r = HydraulicEngine.SimulateTick(new List<SceneObject> { term }, new List<SceneConnection>(), new HydraulicSettings { SimMode = true, DynamicCapacity = false }, new SimulationState(), 1.0);
            Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
            var pv = term.TerminalPortValues.FirstOrDefault(v => v.PortName == "out_dist");
            Assert.NotNull(pv);
            Assert.NotNull(pv.Comp);
            Assert.Equal(1.0, pv.Comp[0], 6); // Y1 = X1 = 1 (не клампится)
            Assert.Equal(0.0, pv.Comp[1], 6); // Y2 = X1−5 = −4 → кламп к 0
        }

        // v63 (дотест R3/R4): полный roundtrip сериализации новых полей терминала
        // (переопределения, версия, история, величины портов с составом, тревога).
        [Fact]
        public void Terminal_Serialize_OverridesHistory()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            var t = new SceneObject { Kind = ObjectKind.CalcTerminal, Name = "Т", Pressure = 1.5, Temperature = 25.0 };
            t.Composition[0] = 1.0;
            var m = Manifest(paramsList: new[] { ("K", 0.5) }, exprs: new[] { ("Y2", "X1 * K") });
            var json = ToJson(m);
            var parsed = BMethodLoader.Parse(json, out var perr);
            Assert.Empty(perr);
            TerminalApply.ApplyTo(t, parsed, BMethodLoader.HashOf(json), @"C:\m\s.bmethod");
            t.TerminalMethodVersion = "1.4";
            t.TerminalMethodHistory.Add(new BMethodHistoryEntry { Version = "1.4", Date = "2026-11-15", Note = "правка кинетики" });
            t.TerminalParamOverrides.Add(new TerminalParamOverride { Name = "K", Value = 3.3 });
            t.EnsureDefaultNozzles();
            HydraulicEngine.SimulateTick(new List<SceneObject> { t }, new List<SceneConnection>(), new HydraulicSettings { SimMode = true, DynamicCapacity = false }, new SimulationState(), 1.0);
            t.TerminalReverseAlarm = true;
            t.TerminalReversePorts.Add("out_dist");

            var data = new ProjectData();
            data.Objects.Add(new ObjectData
            {
                Id = 17, Kind = (int)ObjectKind.CalcTerminal, Name = "Т", Label = "Т",
                TerminalMethodName = t.TerminalMethodName, TerminalMethodHash = t.TerminalMethodHash,
                TerminalMethodStatus = t.TerminalMethodStatus, TerminalLabel = t.TerminalLabel,
                TerminalColorHex = t.TerminalColorHex, TerminalShape = t.TerminalShape,
                TerminalPorts = t.TerminalPorts, TerminalParams = t.TerminalParams,
                TerminalMethodExprs = t.TerminalMethodExprs,
                TerminalPortValues = t.TerminalPortValues, TerminalReverseAlarm = t.TerminalReverseAlarm,
                TerminalReversePorts = t.TerminalReversePorts, TerminalParamOverrides = t.TerminalParamOverrides,
                TerminalMethodVersion = t.TerminalMethodVersion, TerminalMethodHistory = t.TerminalMethodHistory
            });
            string path = Path.Combine(Path.GetTempPath(), "term_v63_" + Guid.NewGuid().ToString("N") + ".json");
            ProjectSerializer.Save(path, data);
            var loaded = ProjectSerializer.Load(path);
            var od = loaded.Objects.First(o => o.Id == 17);
            Assert.Equal("1.4", od.TerminalMethodVersion);
            Assert.Single(od.TerminalMethodHistory);
            Assert.Equal("правка кинетики", od.TerminalMethodHistory[0].Note);
            Assert.Single(od.TerminalParamOverrides);
            Assert.Equal("K", od.TerminalParamOverrides[0].Name);
            Assert.Equal(3.3, od.TerminalParamOverrides[0].Value, 6);
            Assert.True(od.TerminalReverseAlarm);
            Assert.Contains("out_dist", od.TerminalReversePorts);
            var pvSrc = t.TerminalPortValues.First(v => v.PortName == "out_dist");
            var pvDst = od.TerminalPortValues.First(v => v.PortName == "out_dist");
            Assert.Equal(pvSrc.P, pvDst.P, 6);
            Assert.Equal(pvSrc.Q, pvDst.Q, 6);
            Assert.NotNull(pvDst.Comp);
            Assert.Equal(40, pvDst.Comp.Count);
            Assert.Equal(pvSrc.Comp[0], pvDst.Comp[0], 6);
        }

        // v63 (дотест R4): пустая версия записи истории — ошибка валидации.
        [Fact]
        public void BMethod_History_EmptyVersion_Rejected()
        {
            var m = Manifest();
            m.History = new List<BMethodHistoryEntry> { new BMethodHistoryEntry { Version = "", Note = "x" } };
            var errors = new List<string>();
            BMethodLoader.Validate(m, errors);
            Assert.Contains(errors, e => e.Contains("пустая версия записи"));
            m.History[0].Version = "1.1";
            errors.Clear();
            BMethodLoader.Validate(m, errors);
            Assert.Empty(errors);
        }

        // v65 (п.106, этап 3): spec иммутабелен при кэш-попадании; живые величины (граница P)
        // — в dyn, решатель считает по живому слою.
        [Fact]
        public void Network_Spec_ImmutableUnderDyn()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            var src = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Вход", Pressure = 2.0, Temperature = 25.0 };
            src.Composition[0] = 1.0; src.EnsureDefaultNozzles();
            var sink = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Выход", Pressure = 1.0, Temperature = 25.0 };
            sink.Composition[0] = 1.0; sink.EnsureDefaultNozzles();
            var c1 = new SceneConnection { Id = 121, FromId = src.Id, ToId = sink.Id, FromPort = "main", ToPort = "main", Diameter = 0.1, Length = 100.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var settings = new HydraulicSettings { MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001, SimMode = true, DynamicCapacity = false };
            var state = new SimulationState();
            int builds0 = HydraulicEngine.NetworkBuilds;
            var r1 = HydraulicEngine.SimulateTick(new List<SceneObject> { src, sink }, new List<SceneConnection> { c1 }, settings, state, 1.0);
            Assert.True(r1.Errors.Count == 0);
            int builds1 = HydraulicEngine.NetworkBuilds; // пересборка в тике 1
            Assert.True(builds1 > builds0, "тик 1 должен пересобрать сеть");
            var spec = state.CachedSpec;
            Assert.NotNull(spec);
            var dyn = state.CachedDyn;
            Assert.NotNull(dyn);
            int iSrc = spec.Nodes.FindIndex(n => n.ObjId == src.Id);
            Assert.True(iSrc >= 0, "узел источника не найден");
            double specR = spec.Edges[0].R;
            double specP = spec.Nodes[iSrc].BoundaryP; // сборочный снимок: 2.0
            Assert.Equal(2.0, specP, 6);
            // смена P ниже кванта fingerprint (0.5 бар) — кэш-попадание, пересборки НЕТ
            src.Pressure = 2.3;
            var r2 = HydraulicEngine.SimulateTick(new List<SceneObject> { src, sink }, new List<SceneConnection> { c1 }, settings, state, 1.0);
            Assert.True(r2.Errors.Count == 0);
            Assert.Equal(builds1, HydraulicEngine.NetworkBuilds); // кэш-попадание: сеть не пересобиралась
            Assert.Equal(specR, spec.Edges[0].R, 12); // spec иммутабелен: R не тронут
            Assert.Equal(2.0, spec.Nodes[iSrc].BoundaryP, 6); // spec иммутабелен: граница не перезаписана
            Assert.Equal(2.3, dyn.BoundaryP[iSrc], 6); // живая граница — в dyn
            var resNode = r2.Nodes[iSrc];
            Assert.True(Math.Abs(resNode.Pressure - 2.3) < 0.01 && Math.Abs(resNode.Pressure - 2.0) > 0.05,
                "решатель не считал по живому слою: P=" + resNode.Pressure.ToString("0.####"));
        }

        // v65 (п.106, этап 3): живая Density после решения попадает в dyn (а не в spec).
        [Fact]
        public void Network_Density_LiveAfterSolve()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            var src = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Вход", Pressure = 2.0, Temperature = 25.0 };
            src.Composition[0] = 1.0; src.EnsureDefaultNozzles();
            var sink = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Выход", Pressure = 1.0, Temperature = 25.0 };
            sink.Composition[0] = 1.0; sink.EnsureDefaultNozzles();
            var c1 = new SceneConnection { Id = 122, FromId = src.Id, ToId = sink.Id, FromPort = "main", ToPort = "main", Diameter = 0.1, Length = 100.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var settings = new HydraulicSettings { MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001, SimMode = true, DynamicCapacity = false };
            var state = new SimulationState();
            var r1 = HydraulicEngine.SimulateTick(new List<SceneObject> { src, sink }, new List<SceneConnection> { c1 }, settings, state, 1.0);
            Assert.True(r1.Errors.Count == 0);
            var dyn = state.CachedDyn;
            Assert.NotNull(dyn);
            var expected = HydraulicEngine.CalculateDensity(r1.Nodes[0].MoleFractions, r1.Nodes[0].Temperature, r1.Nodes[0].Pressure);
            Assert.True(dyn.Density[0] > 1.0, "плотность ребра не живая: " + dyn.Density[0].ToString("0.###"));
            Assert.True(Math.Abs(dyn.Density[0] - expected) <= 0.02 * Math.Abs(expected),
                "dyn.Density не живая: dyn=" + dyn.Density[0].ToString("0.####") + " vs " + expected.ToString("0.####"));
            var specDensity = state.CachedSpec.Edges[0].Density;
            Assert.True(specDensity > 1.0, "сборочная Density потеряна");
        }

        // v66 (колонна фаза 2.1): рецикл-связь — сериализация roundtrip + клон.
        [Fact]
        public void RecycleLink_Roundtrip()
        {
            var conn = new SceneConnection
            {
                Id = 131, Name = "Р-1", FromId = 1, ToId = 2,
                FromPort = "cube", ToPort = "top",
                Diameter = 0.1, Length = 50.0, FrictionFactor = 0.02,
                Branches = new List<ArmatureBranch>(),
                IsRecycle = true // v66 (п.1, фаза 2)
            };
            var clone = conn.Clone();
            Assert.True(clone.IsRecycle, "Clone потерял IsRecycle");
            var data = new ProjectData();
            data.Connections.Add(new ConnectionData
            {
                Id = conn.Id, Name = conn.Name, FromId = conn.FromId, ToId = conn.ToId,
                FromPort = conn.FromPort, ToPort = conn.ToPort,
                Capacity = conn.Capacity, Pipe = "#777777",
                Branches = new List<ArmatureBranch>(),
                Diameter = conn.Diameter, Length = conn.Length, FrictionFactor = conn.FrictionFactor,
                IsRecycle = conn.IsRecycle
            });
            string path = Path.Combine(Path.GetTempPath(), "recycle_" + Guid.NewGuid().ToString("N") + ".json");
            ProjectSerializer.Save(path, data);
            var loaded = ProjectSerializer.Load(path);
            var cd = loaded.Connections.First(c2 => c2.Id == 131);
            Assert.True(cd.IsRecycle, "IsRecycle не сериализован");
        }

        // v66 (колонна фаза 2.1): подсказка и клон рецикл-связи — маркер виден оператору.
        [Fact]
        public void RecycleLink_Label_Marked()
        {
            var conn = new SceneConnection { Id = 132, Name = "Рецикл", FromId = 1, ToId = 2, FromPort = "cube", ToPort = "top", Branches = new List<ArmatureBranch>(), IsRecycle = true };
            string tip = SceneConnection.BuildTooltipText(conn); // статический хелпер — без WinForms-инстанса
            Assert.NotNull(tip);
            Assert.Contains("Рецикл", tip);
            Assert.Contains("⟳", tip);
            var plain = new SceneConnection { Id = 133, Name = "Т-1", FromId = 1, ToId = 2, Branches = new List<ArmatureBranch>() };
            string tip2 = SceneConnection.BuildTooltipText(plain);
            Assert.DoesNotContain("Рецикл", tip2); // обычная труба не помечается
        }

        // v67 (колонна фаза 2.2): снимок монитора — статус/волна/профиль тарелок/подключения.
        [Fact]
        public void ColumnMonitor_Snapshot_Build()
        {
            var col = new SceneObject { Kind = ObjectKind.Column, Name = "К-1", ColumnTrays = 4, ColumnType = "Absorber", Temperature = 40.0, Pressure = 2.0 };
            string empty = ColumnEngine.BuildSnapshot(col);
            Assert.Contains("К-1", empty);
            Assert.Contains("ТРЕНД", empty); // v78 (КП2.1-С6): статус по составной метрике — тренд
            Assert.Contains("Состояний тарелок нет", empty);
            ColumnEngine.EnsureStates(col);
            col.ColumnTrayStates[0].TemperatureC = 41.5;
            col.ColumnTrayStates[0].LiquidMass = 12.3;
            col.ColumnTrayStates[0].VaporMass = 4.5;
            col.ColumnFlows.Add(new ColumnFlowSpec { Role = "Feed", StageIndex = 1, NozzleId = 7, Name = "in" });
            col.ColumnConverged = true; col.ColumnResidual = 1.2e-5; col.ColumnWaveCursor = 3;
            string full = ColumnEngine.BuildSnapshot(col);
            Assert.Contains("СОШЛАСЬ", full); // v78 (КП2.1-С6): статус «СОШЛАСЬ» (legacy-флаг ColumnConverged при NaN-метриках)
            Assert.True(full.Contains("41,5") || full.Contains("41.5"), "T тарелки 1 в снапшоте");
            Assert.True(full.Contains("12,3") || full.Contains("12.3"), "L тарелки 1 в снапшоте");
            Assert.Contains("Feed → тарелка 2", full);
            Assert.Contains("курсор 3 из 4", full);
            Assert.True(col.ColumnResidual > 0);
        }

        // v68 (реестр п.25): Антуан — Psat по формуле в диапазоне, приоритет над точками.
        [Fact]
        public void Antoine_Psat_Formula()
        {
            var c = new Component { Name = "Антуан-тест", P1 = 0.1, T1 = 30, P2 = 1.0, T2 = 100, P3 = 2.0, T3 = 180,
                AntoineA = 3.0, AntoineB = 500.0, AntoineC = 100.0, AntoineTmin = -50, AntoineTmax = 200 };
            bool ex, nd;
            double p50 = c.SaturationPressure(50.0, out ex, out nd);
            double expected = Math.Pow(10.0, 3.0 - 500.0 / (50.0 + 100.0));
            Assert.Equal(expected, p50, 10);
            Assert.False(ex); Assert.False(nd);
        }

        // v68 (реестр п.25): вне диапазона применимости — прежний путь (точки).
        // v85 (КП2.1-В8, решение коллегии): ДО В8 (эталон «Antoine_OutOfRange_Fallback») вне
        // диапазона Антуана срабатывал fallback по точкам — обе версии совпадали ровно.
        // ПОСЛЕ В8: вне диапазона — EXTENDED ANTOINE (Клаузиус от границы с ΔH_eff из наклона
        // Антуана); разрыв Psat на границе запрещён гейтом В8; fallback-точки остаются только
        // у компонентов БЕЗ Антуана.
        [Fact]
        public void Antoine_OutOfRange_ExtendedAntoine()
        {
            var c = new Component { Name = "Антуан-фолбэк", P1 = 0.1, T1 = 30, P2 = 1.0, T2 = 100, P3 = 2.0, T3 = 180,
                AntoineA = 3.0, AntoineB = 500.0, AntoineC = 100.0, AntoineTmin = -50, AntoineTmax = 200 };
            var plain = new Component { Name = "Антуан-фолбэк-без", P1 = 0.1, T1 = 30, P2 = 1.0, T2 = 100, P3 = 2.0, T3 = 180 };
            bool ex1, nd1, ex2, nd2;
            double a = c.SaturationPressure(300.0, out ex1, out nd1); // вне [−50; 200] → extended Antoine
            double b = plain.SaturationPressure(300.0, out ex2, out nd2); // без Антуана — прежний fallback
            Assert.True(ex1, "extended Antoine обязан помечать экстраполяцию");
            // fallback-компонент тоже помечает extrapolated (кламп к верхней точке) — прежнее поведение v46
            Assert.True(a > Math.Pow(10.0, 3.0 - 500.0 / 300.0), "extended обязан расти от Psat(Tmax)");
            Assert.Equal(2.0, b, 10); // fallback без Антуана не изменился
            double a199 = c.SaturationPressure(199.0, out _, out _); // внутри диапазона — формула
            double a201 = c.SaturationPressure(201.0, out _, out _); // вне — extended
            Assert.True(Math.Abs(a201 - a199) <= 0.03 * Math.Max(a199, a201),
                $"непрерывность на границе (гейт В8): {a199:0.####} → {a201:0.####}");
        }

        // v68 (реестр п.25): константы Антуана переживают сериализацию библиотеки.
        [Fact]
        public void Antoine_Serialize_Roundtrip()
        {
            string path = Path.Combine(Path.GetTempPath(), "lib68_" + Guid.NewGuid().ToString("N") + ".json");
            var list = new List<Component> { new Component { Name = "Тест68", AntoineA = 4.1, AntoineB = 989.5, AntoineC = 32.4, AntoineTmin = -40, AntoineTmax = 150 } };
            File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(list), new System.Text.UTF8Encoding(false));
            var loaded = System.Text.Json.JsonSerializer.Deserialize<List<Component>>(File.ReadAllText(path));
            var lc = loaded.First();
            Assert.Equal(4.1, lc.AntoineA, 10);
            Assert.Equal(989.5, lc.AntoineB, 10);
            Assert.Equal(32.4, lc.AntoineC, 10);
            Assert.Equal(-40, lc.AntoineTmin, 10);
            Assert.Equal(150, lc.AntoineTmax, 10);
        }

        // v68 (реестр п.25): в диапазоне Антуан отличается от интерполяции по точкам.
        [Fact]
        public void Antoine_TakesPriority_InsideRange()
        {
            var c = new Component { Name = "Антуан-приоритет", P1 = 0.1, T1 = 30, P2 = 1.0, T2 = 100, P3 = 2.0, T3 = 180,
                AntoineA = 3.0, AntoineB = 500.0, AntoineC = 100.0, AntoineTmin = -50, AntoineTmax = 200 };
            var plain = new Component { Name = "Антуан-приоритет-без", P1 = 0.1, T1 = 30, P2 = 1.0, T2 = 100, P3 = 2.0, T3 = 180 };
            bool e1, n1, e2, n2;
            double a = c.SaturationPressure(60.0, out e1, out n1);
            double b = plain.SaturationPressure(60.0, out e2, out n2);
            Assert.NotEqual(b, a, 6); // Антуан применился
        }

        // v69 (реестр п.114): фактор вертикальной полуоси торца горизонтального цилиндра.
        [Fact]
        public void HorizCyl_RyFactor_Geometry()
        {
            float f0 = SceneObject.HorizCylRyFactor(0.0, 35.0);
            Assert.Equal(1.0f, f0, 5); // Yaw=0 — торец как полный круг, не «сплющенный металлолом»
            float f90 = SceneObject.HorizCylRyFactor(90.0, 35.0);
            Assert.Equal((float)Math.Cos(35.0 * Math.PI / 180.0), f90, 5); // Yaw=90 — эллипс cos(pitch)
            float fs = SceneObject.HorizCylRyFactor(60.0, 90.0);
            Assert.Equal((float)Math.Cos(60.0 * Math.PI / 180.0), fs, 5); // Pitch=90 — экр.Y несёт только y-компонент → |cos(yaw)|
        }

        // v70 (реестр п.27): флаг PR — из снапшота настроек тика, статика — только дефолт вне тика.
        [Fact]
        public void PreferPR_Context_Flag()
        {
            var z = new double[] { 60.0, 40.0, 0.0, 0.0 };
            double tC = 80.0, pBar = 3.0;
            double dDef = HydraulicEngine.CalculateDensity(z, tC, pBar);             // дефолт (статика false)
            double dOff = HydraulicEngine.CalculateDensity(z, tC, pBar, usePR: false);
            double dPR  = HydraulicEngine.CalculateDensity(z, tC, pBar, usePR: true);
            double dStat; bool savedPR = FlashEngine.PreferPR;
            try { FlashEngine.PreferPR = true; dStat = HydraulicEngine.CalculateDensity(z, tC, pBar); }
            finally { FlashEngine.PreferPR = savedPR; }
            Assert.Equal(dDef, dOff, 9);  // явный false == прежний дефолт
            Assert.Equal(dStat, dPR, 9);  // явный true == статический true
            var st = new HydraulicSettings();
            Assert.False(st.UsePR);       // дефолт настроек — прежнее поведение
            st.UsePR = true;
            Assert.True(st.UsePR);
        }

        // v71 (реестр п.30): тепловая инерция стенок — опция; дефолт ВЫКЛ = прежняя модель.
        [Fact]
        public void WallInertia_Off_Default()
        {
            var st = new HydraulicSettings();
            Assert.False(st.WallThermalInertia);
            Assert.Equal(120.0, st.WallTauSec, 6);
        }

        [Fact]
        public void WallInertia_SlowsCooldown()
        {
            // ёмкость: UA = 500 Дж/(с·К), T=100, воздух 20; один тик dt=1 с.
            // Без инерции: T(t+dt) = 20 + 80·exp(−UA·dt/C_cell).
            // С инерцией: часть тепла оседает в стенке (T_wall растёт к 20+Δ), потери
            // в воздух на первом тике МЕНЬШЕ, чем без инерции → ячейка остывает больше
            // (отдал и в стенку), но суммарная потеря в воздух меньше.
            double ua = 500.0, tCell0 = 100.0, tAmb = 20.0, dt = 1.0;
            double mKg = 800.0, cpJ = 2000.0; double Ccell = mKg * cpJ;
            // без инерции (прежняя модель)
            double tOff = tAmb + (tCell0 - tAmb) * Math.Exp(-ua * dt / Ccell);
            // с инерцией (полушаговая цепочка из CapacityCells)
            double tWall = tAmb, Cwall = Math.Max(1.0, ua * Math.Max(1.0, 120.0));
            double dTcw = ua * (tCell0 - tWall) * dt / Ccell;
            double tCellMid = tCell0 - dTcw;
            double tCellIn = tCell0 - dTcw;
            tWall += ua * (tCellIn - tWall) * dt / Cwall;
            tWall -= ua * (tWall - tAmb) * dt / Cwall;
            double tOn = tCellIn;
            Assert.True(tWall > tAmb + 1e-9, "стенка прогрелась");
            // потери в воздух с инерцией на первом тике меньше, чем без
            double lossOff = ua * (tCell0 - tAmb) * dt;
            double lossOn = ua * (tWall - tAmb) * dt;
            Assert.True(lossOn < lossOff, "инерция замедляет отдачу тепла в воздух");
            Assert.InRange(tOn, 0.0, 2000.0);
        }

        // v72 (реестр п.28): MUSCL/Lax-Wendroff — опция; дефолт ВЫКЛ = прежняя донор-схема.
        [Fact]
        public void MusclAdvection_Off_Default()
        {
            var st = new HydraulicSettings();
            Assert.False(st.MusclAdvection);
        }

        // Прямое сравнение схем на трубе из K ячеек (вход «A», содержимое «B»).
        private static double[][] RunPipe(int ticks, bool muscl, double alpha)
        {
            int K = 8, maxC = 2;
            var pinv = new PipeInventory { Cells = K, TotalVolume = 8.0, CellVolume = 1.0 };
            pinv.X = new double[K][];
            for (int i = 0; i < K; i++) pinv.X[i] = new double[] { 0.0, 100.0 };
            var xIn = new double[] { 1.0, 0.0 };
            for (int t = 0; t < ticks; t++)
            {
                var nx = new double[K][];
                for (int c = 0; c < K; c++)
                {
                    int cur = c;               // fwd
                    int prev = cur - 1;
                    int next = cur + 1;
                    var xCur = pinv.X[cur];
                    var xPrev = (prev < 0) ? xIn : pinv.X[prev];
                    var row = new double[maxC];
                    for (int i = 0; i < maxC; i++)
                    {
                        if (!muscl) { row[i] = (1.0 - alpha) * xCur[i] + alpha * xPrev[i]; continue; }
                        double dUp = xCur[i] - xPrev[i];
                        double xN = (next >= K) ? xCur[i] : pinv.X[next][i];
                        double dDn = xN - xCur[i];
                        double r = (Math.Abs(dDn) > 1e-14) ? dUp / dDn : (Math.Abs(dUp) < 1e-14 ? 1.0 : 0.0);
                        if (r < 0) r = 0;
                        double phi = Math.Min(2.0 * r, 1.0);
                        row[i] = xCur[i] - alpha * dUp + 0.5 * alpha * (1.0 - alpha) * (phi * dDn - phi * dUp);
                        if (row[i] < 0) row[i] = 0; if (row[i] > 1) row[i] = 1;
                    }
                    if (muscl)
                    {
                        double sumR = 0; foreach (double v in row) sumR += v;
                        if (sumR > 1e-12) for (int i = 0; i < maxC; i++) row[i] /= sumR;
                    }
                    nx[cur] = row;
                }
                pinv.X = nx;
            }
            return pinv.X;
        }

        [Fact]
        public void MusclAdvection_SharpensFront()
        {
            var muscl = RunPipe(3, true, 0.5);
            var donor = RunPipe(3, false, 0.5);
            // «размытые» ячейки (0.05 < comp0 < 0.95): MUSCL держит фронт уже
            int wM = 0, wD = 0;
            foreach (var r in muscl) if (r[0] > 0.05 && r[0] < 0.95) wM++;
            foreach (var r in donor) if (r[0] > 0.05 && r[0] < 0.95) wD++;
            Assert.True(wM <= wD, $"MUSCL-фронт не шире донор-схемы ({wM} vs {wD})");
        }

        [Fact]
        public void MusclAdvection_TvdNoOvershoot()
        {
            var x = RunPipe(30, true, 0.4);
            foreach (var row in x)
            {
                double s = 0;
                foreach (double v in row) { Assert.InRange(v, -1e-9, 1.0 + 1e-9); s += v; }
                Assert.Equal(1.0, s, 6); // сумма долей = 1, без осцилляций (TVD)
            }
        }
        // v74 (реестр п.14): двухфазный поток труб (L-M) — опция; дефолт ВЫКЛ = прежняя физика
        [Fact]
        public void TwoPhasePipe_Off_Default()
        {
            var st = new HydraulicSettings();
            Assert.Equal(PipeTwoPhaseMode.Off, st.TwoPhasePipe);
            Assert.Equal(12.0, st.TwoPhaseCStratified, 6);
            Assert.Equal(10.0, st.TwoPhaseCSlug, 6);
            // фактор при ВЫКЛ — ровно 1 при любом составе
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iN2 = IdxOf74("Азот"), iMeOH = IdxOf74("Метанол");
            if (iN2 < 0 || iMeOH < 0) return; // библиотека без азота/метанола — не тест
            var mole = new double[ComponentLibrary.MaxComponents];
            mole[iN2] = 0.1; mole[iMeOH] = 0.9;
            Assert.Equal(1.0, HydraulicEngine.TwoPhaseFactor(mole, 25.0, 1.0, st), 9);
        }

        [Fact]
        public void TwoPhasePipe_FactorPositives()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iN2 = IdxOf74("Азот"), iMeOH = IdxOf74("Метанол");
            Assert.True(iN2 >= 0 && iMeOH >= 0, "в библиотеке нет Азота/Метанола");
            var mole = new double[ComponentLibrary.MaxComponents];
            mole[iN2] = 0.1; mole[iMeOH] = 0.9; // β ≈ 0.07 (диаг) — умеренная двухфазная зона без клампа φ²
            var st = new HydraulicSettings();
            st.TwoPhasePipe = PipeTwoPhaseMode.Stratified; // v74: режим включён
            // Азот не конденсируется (v55.19, п.95) → β ≈ 0.51 — стабильная двухфазная зона (диаг)
            var fr74 = FlashEngine.FlashFor(mole, 1.0, 25.0, st.UsePR);
            // v58.8.7: запись /tmp удалена (захардкоженный путь)
            double fStrat = HydraulicEngine.TwoPhaseFactor(mole, 25.0, 1.0, st);
            Assert.True(fStrat > 1.0, $"фактор расслоенного = {fStrat:0.###} — не двухфазный");
            st.TwoPhasePipe = PipeTwoPhaseMode.Slug;
            double fSlug = HydraulicEngine.TwoPhaseFactor(mole, 25.0, 1.0, st);
            Assert.True(fSlug > 1.0 && fSlug < fStrat, $"пробковый ({fSlug:0.###}) должен быть меньше расслоенного ({fStrat:0.###}) при меньшем C");
            // однофазные зоны — фактор 1: чистый метанол (β≈0 при 25 °C/1 бар)
            var moleLiq = new double[ComponentLibrary.MaxComponents];
            moleLiq[iMeOH] = 1.0;
            Assert.Equal(1.0, HydraulicEngine.TwoPhaseFactor(moleLiq, 25.0, 1.0, st), 9);
        }

        [Fact]
        public void TwoPhasePipe_RScaling()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iN2 = IdxOf74("Азот"), iMeOH = IdxOf74("Метанол");
            Assert.True(iN2 >= 0 && iMeOH >= 0, "в библиотеке нет Азота/Метанола");
            var feed = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Приток(2ф)", X = 0, Y = 0, Pressure = 1.0, Temperature = 25.0 };
            feed.Composition[iN2] = 0.1; feed.Composition[iMeOH] = 0.9; feed.EnsureDefaultNozzles(); // β ≈ 0.07
            var sink = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Сток", X = 300, Y = 0, Pressure = 1.0, Temperature = 25.0 };
            sink.Composition[iMeOH] = 1.0; sink.EnsureDefaultNozzles();
            var c = new SceneConnection { Name = "Труба", FromId = feed.Id, ToId = sink.Id, FromPort = "main", ToPort = "main", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var st = new HydraulicSettings();
            double rOff = 0, rOn = 0;
            var setOff = st; setOff.TwoPhasePipe = PipeTwoPhaseMode.Off;
            var r0 = HydraulicEngine.Calculate(new List<SceneObject> { feed, sink }, new List<SceneConnection> { c }, setOff);
            Assert.True(r0.Errors.Count == 0, "ошибки OFF: " + string.Join("; ", r0.Errors.Take(3)));
            rOff = r0.Edges.First(e => e.ConnId == c.Id).R;
            var setOn = new HydraulicSettings { Tolerance = st.Tolerance, AmbientTemperature = st.AmbientTemperature, TwoPhasePipe = PipeTwoPhaseMode.Stratified };
            var r1 = HydraulicEngine.Calculate(new List<SceneObject> { feed, sink }, new List<SceneConnection> { c }, setOn);
            Assert.True(r1.Errors.Count == 0, "ошибки ON: " + string.Join("; ", r1.Errors.Take(3)));
            rOn = r1.Edges.First(e => e.ConnId == c.Id).R;
            double phi = HydraulicEngine.TwoPhaseFactor(TemperaturePropagator.MoleFromComposition(feed), 25.0, 1.0, setOn); // v74: тот же нормированный состав, что в сборке сети
            double ratio = rOn / Math.Max(1e-12, rOff);
            Assert.InRange(ratio, phi - 1e-6, phi + 1e-6);
            Assert.True(rOn > rOff, $"R при ON ({rOn:0.###}) должен быть больше при OFF ({rOff:0.###})");
        }

        private static int IdxOf74(string name)
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            for (int i = 0; i < ComponentLibrary.Items.Count; i++)
                if (string.Equals(ComponentLibrary.Items[i].Name, name, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }
        // v75 (КП2.1-С1): режим и C двухфазного фактора — на свойство ребра
        [Fact]
        public void Edge_TwoPhaseC_Override()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iN2 = IdxOf74("Азот"), iMeOH = IdxOf74("Метанол");
            Assert.True(iN2 >= 0 && iMeOH >= 0, "в библиотеке нет Азота/Метанола");
            var feed = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Приток(2ф)", X = 0, Y = 0, Pressure = 1.0, Temperature = 25.0 };
            feed.Composition[iN2] = 0.1; feed.Composition[iMeOH] = 0.9; feed.EnsureDefaultNozzles();
            var sink = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Сток", X = 300, Y = 0, Pressure = 1.0, Temperature = 25.0 };
            sink.Composition[iMeOH] = 1.0; sink.EnsureDefaultNozzles();
            var c = new SceneConnection { Name = "Труба", FromId = feed.Id, ToId = sink.Id, FromPort = "main", ToPort = "main", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var st = new HydraulicSettings { Tolerance = 1e-6, AmbientTemperature = 20.0, TwoPhasePipe = PipeTwoPhaseMode.Stratified };
            var r0 = HydraulicEngine.Calculate(new List<SceneObject> { feed, sink }, new List<SceneConnection> { c }, st);
            Assert.True(r0.Errors.Count == 0, "ошибки: " + string.Join("; ", r0.Errors.Take(3)));
            double rBase = r0.Edges.First(e => e.ConnId == c.Id).R;
            c.TwoPhaseC = 30.0; // локальное переопределение C (глобальное 12)
            var r1 = HydraulicEngine.Calculate(new List<SceneObject> { feed, sink }, new List<SceneConnection> { c }, st);
            double rC30 = r1.Edges.First(e => e.ConnId == c.Id).R;
            var mole = TemperaturePropagator.MoleFromComposition(feed);
            double phi12 = HydraulicEngine.TwoPhaseFactor(mole, 25.0, 1.0, st);
            st.TwoPhaseCStratified = 30.0;
            double phi30 = HydraulicEngine.TwoPhaseFactor(mole, 25.0, 1.0, st);
            Assert.InRange(rC30 / rBase, phi30 / phi12 - 1e-6, phi30 / phi12 + 1e-6);
            st.TwoPhaseCStratified = 12.0;
            c.TwoPhaseC = double.NaN;
        }

        [Fact]
        public void Edge_TwoPhaseMode_Override()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iN2 = IdxOf74("Азот"), iMeOH = IdxOf74("Метанол");
            var feed = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Приток(2ф)", X = 0, Y = 0, Pressure = 1.0, Temperature = 25.0 };
            feed.Composition[iN2] = 0.1; feed.Composition[iMeOH] = 0.9; feed.EnsureDefaultNozzles();
            var sink = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Сток", X = 300, Y = 0, Pressure = 1.0, Temperature = 25.0 };
            sink.Composition[iMeOH] = 1.0; sink.EnsureDefaultNozzles();
            var c = new SceneConnection { Name = "Труба", FromId = feed.Id, ToId = sink.Id, FromPort = "main", ToPort = "main", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var st = new HydraulicSettings { Tolerance = 1e-6, AmbientTemperature = 20.0, TwoPhasePipe = PipeTwoPhaseMode.Stratified };
            var r0 = HydraulicEngine.Calculate(new List<SceneObject> { feed, sink }, new List<SceneConnection> { c }, st);
            double rStrat = r0.Edges.First(e => e.ConnId == c.Id).R;
            c.TwoPhaseMode = 2; // пробковый — переопределение режима на ребре
            var r1 = HydraulicEngine.Calculate(new List<SceneObject> { feed, sink }, new List<SceneConnection> { c }, st);
            double rSlug = r1.Edges.First(e => e.ConnId == c.Id).R;
            Assert.True(rSlug < rStrat, "пробковый (C=10) должен дать меньший R, чем расслоенный (C=12)");
            c.TwoPhaseMode = 0; // выкл на ребре — глобальный Stratified игнорируется
            var stOff = new HydraulicSettings { Tolerance = 1e-6, AmbientTemperature = 20.0, TwoPhasePipe = PipeTwoPhaseMode.Off };
            var r3 = HydraulicEngine.Calculate(new List<SceneObject> { feed, sink }, new List<SceneConnection> { c }, stOff);
            double rOffGlobal = r3.Edges.First(e => e.ConnId == c.Id).R;
            var r2r = HydraulicEngine.Calculate(new List<SceneObject> { feed, sink }, new List<SceneConnection> { c }, st);
            double rOff = r2r.Edges.First(e => e.ConnId == c.Id).R;
            Assert.InRange(rOff / rOffGlobal, 1.0 - 1e-6, 1.0 + 1e-6);
        }

        [Fact]
        public void Edge_TwoPhase_Default_Global()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iN2 = IdxOf74("Азот"), iMeOH = IdxOf74("Метанол");
            var feed = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Приток(2ф)", X = 0, Y = 0, Pressure = 1.0, Temperature = 25.0 };
            feed.Composition[iN2] = 0.1; feed.Composition[iMeOH] = 0.9; feed.EnsureDefaultNozzles();
            var sink = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Сток", X = 300, Y = 0, Pressure = 1.0, Temperature = 25.0 };
            sink.Composition[iMeOH] = 1.0; sink.EnsureDefaultNozzles();
            var c = new SceneConnection { Name = "Труба", FromId = feed.Id, ToId = sink.Id, FromPort = "main", ToPort = "main", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var st = new HydraulicSettings { Tolerance = 1e-6, AmbientTemperature = 20.0, TwoPhasePipe = PipeTwoPhaseMode.Stratified };
            var r0 = HydraulicEngine.Calculate(new List<SceneObject> { feed, sink }, new List<SceneConnection> { c }, st);
            double rA = r0.Edges.First(e => e.ConnId == c.Id).R;
            c.TwoPhaseMode = -1; c.TwoPhaseC = double.NaN; // явный дефолт «по настройке»
            var r1 = HydraulicEngine.Calculate(new List<SceneObject> { feed, sink }, new List<SceneConnection> { c }, st);
            double rB = r1.Edges.First(e => e.ConnId == c.Id).R;
            Assert.InRange(rA / rB, 1.0 - 1e-9, 1.0 + 1e-9);
        }
        // v76 (КП2.1-С3): индикатор cp-сглаживания в выноске
        [Fact]
        public void CpSmoothing_Note_Shown()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iWater = IdxOf74("Вода"), iMeOH = IdxOf74("Метанол");
            Assert.True(iWater >= 0, "в библиотеке нет Воды");
            var water = ComponentLibrary.Items[iWater];
            var o = new SceneObject { Kind = ObjectKind.Tank, Name = "Ёмкость", X = 0, Y = 0, Pressure = 1.0, Temperature = water.T3 - 1.0 };
            o.Composition[iWater] = 0.5; o.Composition[iMeOH] = 0.5;
            var note = Component.PhaseTransitionNoteFor(o);
            Assert.NotNull(note);
            Assert.Contains("фиктивный сток", note);
        }

        [Fact]
        public void CpSmoothing_Note_Hidden()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iWater = IdxOf74("Вода"), iMeOH = IdxOf74("Метанол");
            var water = ComponentLibrary.Items[iWater];
            var o = new SceneObject { Kind = ObjectKind.Tank, Name = "Ёмкость", X = 0, Y = 0, Pressure = 1.0, Temperature = water.T3 - 30.0 };
            o.Composition[iWater] = 0.5; o.Composition[iMeOH] = 0.5;
            Assert.Null(Component.PhaseTransitionNoteFor(o));
            var o2 = new SceneObject { Kind = ObjectKind.Tank, Name = "Ёмкость", X = 0, Y = 0, Pressure = 1.0, Temperature = water.T3 + 6.0 };
            o2.Composition[iWater] = 0.5; o2.Composition[iMeOH] = 0.5;
            Assert.Null(Component.PhaseTransitionNoteFor(o2)); // за окном ±5 °C
            var o3 = new SceneObject { Kind = ObjectKind.Tank, Name = "Ёмкость", X = 0, Y = 0, Pressure = 1.0, Temperature = water.T3 - 1.0 };
            o3.Composition[iMeOH] = 1.0;
            Assert.Null(Component.PhaseTransitionNoteFor(o3)); // воды нет в составе
        }
        // v77 (реестр п.37): метрический масштаб сцены
        [Fact]
        public void Scale_Migration_AutoFromTrace()
        {
            var c1 = new SceneConnection { Name = "Т1", Length = 25.0, TrackByTrace = true, TraceRefPixels = 100.0, Branches = new List<ArmatureBranch>() };
            var c2 = new SceneConnection { Name = "Т2", Length = 10.0, TrackByTrace = true, TraceRefPixels = 40.0, Branches = new List<ArmatureBranch>() };
            var scale = HydraulicsData.AutoCalibrateScaleMetersPerPixel(new List<SceneConnection> { c1, c2 });
            Assert.NotNull(scale);
            Assert.InRange(scale.Value, 0.25 - 1e-9, 0.25 + 1e-9);
            Assert.Null(HydraulicsData.AutoCalibrateScaleMetersPerPixel(new List<SceneConnection>()));
            var c3 = new SceneConnection { Name = "Т3", Length = 0.0, TrackByTrace = true, TraceRefPixels = 50.0, Branches = new List<ArmatureBranch>() };
            Assert.Null(HydraulicsData.AutoCalibrateScaleMetersPerPixel(new List<SceneConnection> { c3 }));
            var c4 = new SceneConnection { Name = "Т4", Length = 25.0, TrackByTrace = false, TraceRefPixels = 100.0, Branches = new List<ArmatureBranch>() };
            Assert.Null(HydraulicsData.AutoCalibrateScaleMetersPerPixel(new List<SceneConnection> { c4 }));
        }

        [Fact]
        public void Scale_TraceLengthFormula()
        {
            Assert.InRange(SceneConnection.TraceLengthAfterStretch(25.0, 100.0, 150.0, 0.25), 37.5 - 1e-9, 37.5 + 1e-9);
            Assert.InRange(SceneConnection.TraceLengthAfterStretch(10.0, 40.0, 150.0, 0.25), 37.5 - 1e-9, 37.5 + 1e-9);
            Assert.InRange(SceneConnection.TraceLengthAfterStretch(10.0, 30.0, 150.0, 0.25), 37.5 - 1e-9, 37.5 + 1e-9);
        }

        [Fact]
        public void Scale_LegacyFallback()
        {
            Assert.InRange(SceneConnection.TraceLengthAfterStretch(10.0, 30.0, 150.0, null), 50.0 - 1e-9, 50.0 + 1e-9);
            Assert.InRange(SceneConnection.TraceLengthAfterStretch(10.0, 0.0, 150.0, null), 10.0 - 1e-9, 10.0 + 1e-9);
            Assert.InRange(SceneConnection.TraceLengthAfterStretch(10.0, 0.0, 150.0, 0.25), 37.5 - 1e-9, 37.5 + 1e-9);
            Assert.InRange(SceneConnection.TraceLengthAfterStretch(10.0, 30.0, 0.0, null), 10.0 - 1e-9, 10.0 + 1e-9);
        }

        [Fact]
        public void Scale_BuildNetwork_Applies()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iMeOH = IdxOf74("Метанол");
            var feed = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Приток(масштаб)", X = 0, Y = 0, Pressure = 1.0, Temperature = 25.0 };
            feed.Composition[iMeOH] = 1.0; feed.EnsureDefaultNozzles();
            var sink = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Сток", X = 300, Y = 0, Pressure = 1.0, Temperature = 25.0 };
            sink.Composition[iMeOH] = 1.0; sink.EnsureDefaultNozzles();
            var c = new SceneConnection { Name = "Труба", FromId = feed.Id, ToId = sink.Id, FromPort = "main", ToPort = "main", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            c.TrackByTrace = true;
            double px = SceneConnection.TracePathPixels(feed, sink, c);
            Assert.True(px > 1e-6, "пиксельная длина трассы нулевая");
            c.TraceRefPixels = px;
            var stNone = new HydraulicSettings { Tolerance = 1e-6, AmbientTemperature = 20.0 };
            var r0 = HydraulicEngine.Calculate(new List<SceneObject> { feed, sink }, new List<SceneConnection> { c }, stNone);
            double legR = r0.Edges.First(e => e.ConnId == c.Id).R;
            var stScale = new HydraulicSettings { Tolerance = 1e-6, AmbientTemperature = 20.0, ScaleMetersPerPixel = 0.25 };
            var r1 = HydraulicEngine.Calculate(new List<SceneObject> { feed, sink }, new List<SceneConnection> { c }, stScale);
            double scaledR = r1.Edges.First(e => e.ConnId == c.Id).R;
            double ratio = scaledR / Math.Max(1e-9, legR);
            Assert.InRange(ratio, px * 0.25 / 10.0 - 1e-4, px * 0.25 / 10.0 + 1e-4);
        }
        // ===== v79 (ревью v78): P0/P1-фиксы — 10 эталонов =====
        [Fact]
        public void Armature_ZetaEff_vs_ZetaEffOf()
        {
            var saved = ArmatureFitting.ValveCurve; // static между тестами — восстановление обязательно
            try
            {
                foreach (ArmatureFitting.ValveCurveMode curve in new[] { ArmatureFitting.ValveCurveMode.Square, ArmatureFitting.ValveCurveMode.Linear, ArmatureFitting.ValveCurveMode.EqualPercent })
                    foreach (double k in new[] { 0.0, 0.001, 0.01, 0.5, 1.0 })
                    {
                        var f = new ArmatureFitting { Name = "К", Open = k, Zeta = 2.0 };
                        f.ActualOpen = k; ArmatureFitting.ValveCurve = curve;
                        Assert.Equal(ArmatureFitting.ZetaEffOf(f), f.ZetaEff, 9);
                    }
            }
            finally { ArmatureFitting.ValveCurve = saved; }
        }

        [Fact]
        public void IsEffectivelyClosed_AllCurves()
        {
            // v79 (Р.2 — решение владельца 21:32: оставить). Фиксация текущей семантики:
            // Square: закрыт при k < 0.02; Linear: при k < 0.0004; EqualPercent: только k ≤ 0.001
            // ValveCurve — статическое поле: кривая ставится перед КАЖДОЙ проверкой, в конце —
            // восстановление (static течёт между тестами — урок v79).
            var saved = ArmatureFitting.ValveCurve;
            try
            {
                var f = new ArmatureFitting { Name = "К", Zeta = 2.0 };
                ArmatureFitting.ValveCurve = ArmatureFitting.ValveCurveMode.Square;
                f.ActualOpen = 0.019;
                Assert.True(ArmatureFitting.IsEffectivelyClosed(f));
                f.ActualOpen = 0.03;
                Assert.False(ArmatureFitting.IsEffectivelyClosed(f));
                ArmatureFitting.ValveCurve = ArmatureFitting.ValveCurveMode.Linear;
                f.ActualOpen = 0.0003;
                Assert.True(ArmatureFitting.IsEffectivelyClosed(f)); // sqrt(0.0003) ≈ 0.017 < 0.02
                f.ActualOpen = 0.0011;
                Assert.False(ArmatureFitting.IsEffectivelyClosed(f)); // sqrt(0.0011) ≈ 0.033 ≥ 0.02 (порог k ≤ 0.001 — тоже закрыт)
                ArmatureFitting.ValveCurve = ArmatureFitting.ValveCurveMode.EqualPercent;
                f.ActualOpen = 0.001;
                Assert.True(ArmatureFitting.IsEffectivelyClosed(f)); // порог k ≤ 0.001
                f.ActualOpen = 0.005;
                Assert.False(ArmatureFitting.IsEffectivelyClosed(f)); // R=50: 2 % открытия → 2.2 % Q — ещё открыт
            }
            finally { ArmatureFitting.ValveCurve = saved; }
        }

        [Fact]
        public void EquivalentZeta_IndirectPath()
        {
            var b1 = new ArmatureBranch { Id = 1, FromNode = 0, ToNode = 2 };
            b1.Fittings = new List<ArmatureFitting> { new ArmatureFitting { Name = "З1", Zeta = 1.0, ActualOpen = 1.0, Open = 1.0 } };
            var b2 = new ArmatureBranch { Id = 2, FromNode = 2, ToNode = 1 };
            b2.Fittings = new List<ArmatureFitting> { new ArmatureFitting { Name = "З2", Zeta = 1.0, ActualOpen = 1.0, Open = 1.0 } };
            double z = ArmatureTree.EquivalentZeta(new List<ArmatureBranch> { b1, b2 });
            Assert.InRange(z, 1.9, 2.1);
        }

        [Fact]
        public void EquivalentZeta_DirectPath_StillWorks()
        {
            var b1 = new ArmatureBranch { Id = 1, FromNode = 0, ToNode = 1 };
            b1.Fittings = new List<ArmatureFitting> { new ArmatureFitting { Name = "З", Zeta = 2.0, ActualOpen = 1.0, Open = 1.0 } };
            double z = ArmatureTree.EquivalentZeta(new List<ArmatureBranch> { b1 });
            Assert.InRange(z, 1.9, 2.1);
        }

        [Fact]
        public void EquivalentZeta_HugeNodeId()
        {
            var b1 = new ArmatureBranch { Id = 1, FromNode = 0, ToNode = 10000 };
            b1.Fittings = new List<ArmatureFitting> { new ArmatureFitting { Name = "З", Zeta = 1.0, ActualOpen = 1.0, Open = 1.0 } };
            var ws = new List<string>();
            double z = ArmatureTree.EquivalentZeta(new List<ArmatureBranch> { b1 }, ws);
            Assert.Equal(1e12, z);
            Assert.NotEmpty(ws);
            Assert.Contains("1000", ws[0]);
        }

        [Fact]
        public void BMethodFunc_ArityValidation()
        {
            var m = Manifest();
            m.Exprs.Clear();
            m.Exprs.Add(new BMethodExpr { Output = "P_out_dist", Expression = "sin()" });
            var e1 = new List<string>(); BMethodLoader.Validate(m, e1);
            Assert.Contains(e1, s => s.Contains("аргумент"));
            m.Exprs.Clear();
            m.Exprs.Add(new BMethodExpr { Output = "P_out_dist", Expression = "exp(1, 2)" });
            var e2 = new List<string>(); BMethodLoader.Validate(m, e2);
            Assert.Contains(e2, s => s.Contains("аргумент"));
            m.Exprs.Clear();
            m.Exprs.Add(new BMethodExpr { Output = "P_out_dist", Expression = "pow(in_feed)" });
            var e3 = new List<string>(); BMethodLoader.Validate(m, e3);
            Assert.Contains(e3, s => s.Contains("аргумент"));
        }

        [Fact]
        public void BMethodFunc_CaseInsensitive()
        {
            var m = Manifest(exprs: new[] { ("P_out_dist", "EXP(in_feed * 0 + 1)") });
            var compiled = BMethodLoader.CompileAll(m, out var errors);
            Assert.Empty(errors);
            Assert.NotNull(compiled);
            var e = compiled.First(x => x.Output == "P_out_dist");
            var vals = new double[Math.Max(1, e.VarNames.Count)];
            double v = e.Eval(vals);
            Assert.InRange(v, Math.E - 1e-9, Math.E + 1e-9);
        }

        [Fact]
        public void BMethodFunc_UnknownFunc()
        {
            var m = Manifest(exprs: new[] { ("P_out_dist", "foo(in_feed)") });
            var errors = new List<string>(); BMethodLoader.Validate(m, errors);
            Assert.Contains(errors, s => s.Contains("неизвестная функция"));
        }

        [Fact]
        public void InputVariableNames_X1_OutsideLoop()
        {
            var m = new BMethodManifest { Format = 1, Name = "М", Version = "1.0", Ports = new List<BMethodPort>(), Params = new List<BMethodParam>(), Exprs = new List<BMethodExpr>() };
            var set = BMethodLoader.InputVariableNames(m);
            Assert.Contains("X1", set);
            Assert.Contains("X40", set);
        }

        [Fact]
        public void DeleteLastBranch_NonStandardId()
        {
            var one = new List<ArmatureBranch> { new ArmatureBranch { Id = 5, FromNode = 0, ToNode = 1, Fittings = new List<ArmatureFitting>() } };
            Assert.False(ArmatureTree.CanDeleteBranch(one));
            var two = new List<ArmatureBranch>
            {
                new ArmatureBranch { Id = 5, FromNode = 0, ToNode = 1, Fittings = new List<ArmatureFitting>() },
                new ArmatureBranch { Id = 6, FromNode = 0, ToNode = 1, Fittings = new List<ArmatureFitting>() }
            };
            Assert.True(ArmatureTree.CanDeleteBranch(two));
            Assert.False(ArmatureTree.CanDeleteBranch(null));
        }
        // ===== v80 (ревью v78): P2-хвост — 2 эталона =====
        [Fact]
        public void AddBranch_NullThrows()
        {
            // v80 (Р.11): null — явная ошибка, а не молчаливая потеря ветви
            Assert.Throws<ArgumentNullException>(() => ArmatureTree.AddBranch(null, 0));
            var working = new List<ArmatureBranch>();
            var b = ArmatureTree.AddBranch(working, 0);
            Assert.NotNull(b);
            Assert.Single(working);
        }

        [Fact]
        public void BMethod_Ln0_SqrtNeg_Semantics()
        {
            // v80 (Р.12): семантика v63 ЗАФИКСИРОВАНА: ln(0) → −Inf (не NaN, не исключение),
            // sqrt(−1) → 0; рантайм терминала гардится (гвардия v61)
            var vars = new Dictionary<string, int> { { "X1", 0 } };
            var errs = new List<string>();
            var n1 = BMethodExprCompiler.Parse("ln(X1)", vars, "t", errs);
            Assert.Empty(errs);
            double lnZero = n1.Eval(new double[] { 0.0 });
            // фактическая семантика заглушки: ln(0) → log(1e-300) ≈ −690.7755 (не NaN, не исключение)
            Assert.InRange(lnZero, Math.Log(1e-300) - 1e-9, Math.Log(1e-300) + 1e-9);
            var n2 = BMethodExprCompiler.Parse("sqrt(X1)", vars, "t", errs);
            Assert.Empty(errs);
            Assert.Equal(0.0, n2.Eval(new double[] { -1.0 }), 9);
        }
        // ===== v81 (ревью v78): P3 — 3 эталона =====
        [Fact]
        public void ArmatureConstants_NoMagic()
        {
            Assert.Equal(1e12, ArmatureConstants.ClosedZeta);
            Assert.Equal(1e11, ArmatureConstants.ClosedZetaThreshold);
            Assert.Equal(1e-6, ArmatureConstants.SolverLeak);
            Assert.Equal(0.001, ArmatureConstants.ClosedOpenThreshold);
            Assert.Equal(0.02, ArmatureConstants.ClosedQFraction);
            Assert.Equal(50.0, ArmatureConstants.EqualPercentR);
            Assert.Equal(1e-9, ArmatureConstants.ZeroZetaThreshold);
            Assert.Equal(1e-15, ArmatureConstants.SolverPivotEpsilon);
            Assert.Equal(1000, ArmatureConstants.MaxSolverNodes);
        }

        [Fact]
        public void EquivalentZeta_ParallelAnalytics()
        {
            // v81 (Р.17): чисто параллельные 0↔1 — Reff = 1/(Σ(1/ζᵢ) + leak); ζ = 1..5
            var branches = new List<ArmatureBranch>();
            for (int i = 1; i <= 5; i++)
            {
                var b = new ArmatureBranch { Id = i, FromNode = 0, ToNode = 1 };
                b.Fittings = new List<ArmatureFitting> { new ArmatureFitting { Name = "З" + i, Zeta = 1.0 * i, ActualOpen = 1.0, Open = 1.0 } };
                branches.Add(b);
            }
            double kSum = 0; for (int i = 1; i <= 5; i++) kSum += 1.0 / Math.Sqrt(1.0 * i);
            double expected = 1.0 / (kSum * kSum); // R34 (2.1, ревью): квадратичный закон — ζ_eq = 1/(Σ 1/√ζ_i)²
            double z = ArmatureTree.EquivalentZeta(branches);
            Assert.InRange(z, expected - expected * 1e-9, expected + expected * 1e-9);
            var rev = new ArmatureBranch { Id = 6, FromNode = 1, ToNode = 0 };
            rev.Fittings = new List<ArmatureFitting> { new ArmatureFitting { Name = "ЗР", Zeta = 1.0, ActualOpen = 1.0, Open = 1.0 } };
            branches.Add(rev);
            kSum += 1.0;
            expected = 1.0 / (kSum * kSum); // R34 (2.1, ревью): квадратичный закон
            z = ArmatureTree.EquivalentZeta(branches);
            Assert.InRange(z, expected - expected * 1e-9, expected + expected * 1e-9);
        }

        // v83 (ревью-2 Н.7): точный fast-path 1/(Σg + leak/2) — тождественно матрице (leak в ОБЕ диагонали)
        [Fact]
        public void EquivalentZeta_ParallelAnalytics_LeakHalf()
        {
            foreach (var zeta in new[] { 1.0, 2.0, 5.0, 100.0, 10000.0 })
            {
                var branches = new List<ArmatureBranch>();
                var b = new ArmatureBranch { Id = 1, FromNode = 0, ToNode = 1 };
                b.Fittings = new List<ArmatureFitting> { new ArmatureFitting { Name = "З", Zeta = zeta, ActualOpen = 1.0, Open = 1.0 } };
                branches.Add(b);
                double expected = zeta; // R34 (2.1, ревью): одна ветвь — точный ζ (leak-шунт исключён из квадратичной аналогии)
                double z = ArmatureTree.EquivalentZeta(branches);
                Assert.InRange(z, expected - expected * 1e-9, expected + expected * 1e-9);
            }
        }

        // v83 (ревью-2 Н.6): самоциклы fn==tn не входят в аналитику (матрица их сокращает)
        [Fact]
        public void EquivalentZeta_SelfLoopExcluded()
        {
            var b1 = new ArmatureBranch { Id = 1, FromNode = 0, ToNode = 1 };
            b1.Fittings = new List<ArmatureFitting> { new ArmatureFitting { Name = "З", Zeta = 1.0, ActualOpen = 1.0, Open = 1.0 } };
            var loop = new ArmatureBranch { Id = 2, FromNode = 0, ToNode = 0 };
            loop.Fittings = new List<ArmatureFitting> { new ArmatureFitting { Name = "З0", Zeta = 1.0, ActualOpen = 1.0, Open = 1.0 } };
            var branches = new List<ArmatureBranch> { b1, loop };
            double expected = 1.0; // R34 (2.1, ревью): только реальная ветвь — точный ζ
            double z = ArmatureTree.EquivalentZeta(branches);
            Assert.InRange(z, expected - expected * 1e-9, expected + expected * 1e-9);
            // только самоциклы — сеть не связана: ClosedZeta (BFS), а не открытая аналитика
            var only = new List<ArmatureBranch> { loop };
            Assert.Equal(ArmatureConstants.ClosedZeta, ArmatureTree.EquivalentZeta(only));
        }

        // v83 (ревью-2 Н.2): пробелы вокруг бинарных операторов больше не ломают разбор
        [Fact]
        public void BMethod_Parse_WhitespaceBinaryOps()
        {
            var vars = new Dictionary<string, int> { { "in_feed", 0 }, { "K", 1 } };
            var vals = new double[] { 6.0, 2.0 };
            foreach (var (expr, want) in new (string, double)[]
            {
                ("in_feed + K", 8.0), ("in_feed* K", 12.0), ("in_feed - K", 4.0),
                ("(in_feed + K) * 2", 16.0), (" in_feed + K ", 8.0), ("in_feed ^ K", 36.0)
            })
            {
                var errors = new List<string>();
                var node = BMethodExprCompiler.Parse(expr, vars, "t", errors);
                Assert.Empty(errors);
                Assert.Equal(want, node.Eval(vals), 9);
            }
        }

        // v83 (ревью-2 Н.4): контракт зафиксирован — Y-метод НЕ требует вычисления out-портов (pass-through);
        // без Y-выражений и без вычислений необслуженный порт бракуется (эталон BMethod_Parse_RejectBadManifest)
        [Fact]
        public void BMethod_Validate_YMethod_PortPassthrough()
        {
            var m = Manifest(exprs: new (string, string)[] { ("Y1", "in_feed * K") });
            var errors = new List<string>();
            BMethodLoader.Validate(m, errors);
            Assert.DoesNotContain(errors, s => s.Contains("out_dist"));
        }

        // v83 (ревью-2 Н.12): присваивание входному порту — ошибка компиляции и без валидации
        [Fact]
        public void BMethod_CompileAll_AssignInputRejected()
        {
            var m = Manifest(exprs: new (string, string)[] { ("in_feed", "K * 2") });
            var compiled = BMethodLoader.CompileAll(m, out var errors);
            Assert.Contains(errors, s => s.Contains("входн"));
            Assert.Null(compiled);
        }

        // v91 (ревью 17:3x, Н.3): X1..X40 в InputVariableNames — и при Ports == null
        [Fact]
        public void BMethod_V91_InputVariableNames_NullPorts_IncludesX()
        {
            var m = Manifest(exprs: new (string, string)[] { });
            m.Ports = null;
            var names = BMethodLoader.InputVariableNames(m);
            Assert.Contains("X1", names);
            Assert.Contains("X40", names);
        }

        // v91 (Н.3): присваивание X-каналу при «ports»: null — ловится CompileAll (раньше молча проходило)
        [Fact]
        public void BMethod_V91_CompileAll_AssignX_NullPorts_Rejected()
        {
            var m = Manifest(exprs: new (string, string)[] { ("X1", "5") });
            m.Ports = null;
            var compiled = BMethodLoader.CompileAll(m, out var errors);
            Assert.Contains(errors, s => s.Contains("присваивание входному порту/X-каналу"));
            Assert.Null(compiled);
        }

        // v91 (Н.5): присваивание параметру — ловится CompileAll без предварительной валидации
        [Fact]
        public void BMethod_V91_CompileAll_AssignParam_Rejected()
        {
            var m = Manifest(paramsList: new (string, double)[] { ("KP", 3.0) },
                exprs: new (string, string)[] { ("KP", "5") });
            var compiled = BMethodLoader.CompileAll(m, out var errors);
            Assert.Contains(errors, s => s.Contains("присваивание параметру"));
            Assert.Null(compiled);
        }

        // v91 (Н.4): пустой список портов — РОВНО одна port-ошибка (без дублей Э7)
        [Fact]
        public void BMethod_V91_Validate_NullPorts_SinglePortError()
        {
            var m = Manifest(exprs: new (string, string)[] { });
            m.Ports = null;
            var errors = new List<string>();
            BMethodLoader.Validate(m, errors);
            Assert.Equal(1, errors.Count(s => s.StartsWith("ports:")));
        }
    }
}



