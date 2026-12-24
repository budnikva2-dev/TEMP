

using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // w15 (f5, реестр 128): семантика направлений ТО — разбор Димы п.5 (скрины 18.11):
    // горячая 100 °C остывала «в невидимую»: выходная температура записывалась во ВХОДНОЙ порт
    // (HotIn), выноска выходной трубы показывала «T вх 100 → вых 20», выноска ТО — «ТЭ гор. 100»
    // (вход вместо выхода) и «ΔТ гор. +27,8» вместо −27,8; реверс холодного потока не менял расчёт.
    public class W15HxSemanticsTests
    {
        private static HydraulicSettings S() => new HydraulicSettings
        {
            MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001,
            SimMode = true, DynamicCapacity = true, TimeStepSeconds = 1.0
        };
        private static int IdxOf(string n)
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            return ComponentLibrary.Items.FindIndex(c => string.Equals((c.Name ?? "").Trim(), n, StringComparison.OrdinalIgnoreCase));
        }
        private static SceneObject Kt(string name, double p, double t, int idx)
        {
            var o = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = name, X = 0, Y = 0, Pressure = p, Temperature = t };
            o.Composition[idx] = 1.0; o.EnsureDefaultNozzles(); return o;
        }
        private static SceneConnection Pipe(string name, SceneObject from, string fPort, SceneObject to, string tPort)
            => new SceneConnection { Name = name, FromId = from.Id, ToId = to.Id, FromPort = fPort, ToPort = tPort, Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };

        private static (HydraulicResult res, List<SceneObject> objs, List<SceneConnection> conns) Build(bool reverseCold, bool invertHot, double kf)
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iw = IdxOf("Вода");
            var kt28 = Kt("КТ-28", 5.0, 100.0, iw); // горячий источник
            // при реверсе холодного контура (как у Димы, скрин 2): КТ-31 становится источником (5 бар), КТ-29 — стоком (1 бар)
            var kt29 = Kt("КТ-29", reverseCold ? 1.0 : 5.0, 20.0, iw);
            var kt30 = Kt("КТ-30", 1.0, 20.0, iw);  // горячий сток
            var kt31 = Kt("КТ-31", reverseCold ? 5.0 : 1.0, 20.0, iw); // при реверсе — холодный источник (как у Димы, скрин 2)
            var hx = new SceneObject { Kind = ObjectKind.HeatExchanger, Name = "Теплообменник-1", X = 200, Y = 50, Temperature = 20.0 };
            hx.Composition[iw] = 1.0; hx.EnsureDefaultNozzles(); hx.HxKF = kf;
            var conns = new List<SceneConnection>();
            conns.Add(Pipe("Труба-59", kt28, "main", hx, invertHot ? "hot_2" : "hot_1"));
            conns.Add(Pipe("Труба-60", hx, invertHot ? "hot_1" : "hot_2", kt30, "main"));
            conns.Add(Pipe("Труба-61", reverseCold ? kt31 : kt29, "main", hx, reverseCold ? "cold_2" : "cold_1"));
            conns.Add(Pipe("Труба-62", hx, reverseCold ? "cold_1" : "cold_2", reverseCold ? kt29 : kt31, "main"));
            var objs = new List<SceneObject> { kt28, kt29, kt30, kt31, hx };
            var state = new SimulationState();
            HydraulicResult r = null;
            for (int t = 1; t <= 10; t++) r = HydraulicEngine.SimulateTick(objs, conns, S(), state, 1.0);
            return (r, objs, conns);
        }

        private static int HxId(List<SceneObject> objs) => objs.First(o => o.Kind == ObjectKind.HeatExchanger).Id;

        [Fact]
        public void W15_Hx_OutPortsByFlow()
        {
            var (res, objs, _) = Build(reverseCold: false, invertHot: false, kf: 150000.0);
            Assert.NotNull(res);
            var hxId = HxId(objs);
            Assert.True(res.HxResults.TryGetValue(hxId, out var hx), "HxResult отсутствует");
            Assert.True(hx.DutyW > 1e6, $"duty={hx.DutyW}");
            // горячая сторона остывает (ΔТ гор. — ОТРИЦАТЕЛЬНЫЙ знак)
            Assert.True(hx.THotOut < hx.THotIn - 1.0, $"hot: {hx.THotIn}→{hx.THotOut}");
            // холодная греется (ΔТ хол. — положительный)
            Assert.True(hx.TColdOut > hx.TColdIn + 1.0, $"cold: {hx.TColdIn}→{hx.TColdOut}");
            // выходная температура записана в ВЫХОДНОЙ порт hot_2, входной hot_1 остаётся ~100
            var hotIn = res.Nodes.First(n => n.Role == NozzleRole.HxHotIn);
            var hotOut = res.Nodes.First(n => n.Role == NozzleRole.HxHotOut);
            var coldIn = res.Nodes.First(n => n.Role == NozzleRole.HxColdIn);
            var coldOut = res.Nodes.First(n => n.Role == NozzleRole.HxColdOut);
            Assert.True(hotOut.Temperature < hotIn.Temperature - 1.0, $"ports hot: {hotIn.Temperature} vs {hotOut.Temperature}");
            Assert.True(coldOut.Temperature > coldIn.Temperature + 1.0, $"ports cold: {coldIn.Temperature} vs {coldOut.Temperature}");
            Assert.True(hotIn.Temperature > 99.0, $"hotIn drifted: {hotIn.Temperature}");
        }

        [Fact]
        public void W15_Hx_InvertedPortsOutPort()
        {
            // вход горячей через hot_2 (поток идёт по факту в «выходной» порт) — выход всё равно в правильный порт
            var (res, objs, _) = Build(reverseCold: false, invertHot: true, kf: 150000.0);
            var hxId = HxId(objs);
            var hot1 = res.Nodes.First(n => n.Role == NozzleRole.HxHotIn);
            var hot2 = res.Nodes.First(n => n.Role == NozzleRole.HxHotOut);
            Assert.True(res.HxResults.TryGetValue(hxId, out var hx));
            // горячий поток входит через hot_2 → выходная T должна оказаться в hot_1
            Assert.True(Math.Abs(hot1.Temperature - hx.THotOut) < 0.6, $"hot1={hot1.Temperature} vs THotOut={hx.THotOut}");
            Assert.True(hot2.Temperature > hot1.Temperature - 0.6, $"hot2={hot2.Temperature}");
        }

        [Fact]
        public void W15_Hx_ReverseCold_ParallelLowerDuty()
        {
            var a = Build(false, false, 150000.0);
            Assert.True(a.res.HxResults.Count > 0, $"counter skipped: {string.Join(";", a.res.HxSkipped.Values)} errors: {string.Join(";", a.res.Errors)}");
            var b = Build(true, false, 150000.0);
            Assert.True(b.res.HxResults.Count > 0, $"parallel skipped: {string.Join(";", b.res.HxSkipped.Values)} errors: {string.Join(";", b.res.Errors)}");
            double dutyCounter = a.res.HxResults.Values.First().DutyW;
            double dutyParallel = b.res.HxResults.Values.First().DutyW;
            Assert.True(dutyCounter > dutyParallel, $"counter={dutyCounter} parallel={dutyParallel}");
            // при большом подходе разница конфигураций существенна (> 2 %)
            Assert.True(dutyCounter > dutyParallel * 1.02, $"counter={dutyCounter} parallel={dutyParallel}");
        }
    }
}



