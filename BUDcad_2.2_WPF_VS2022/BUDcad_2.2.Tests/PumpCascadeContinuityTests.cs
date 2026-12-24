
// ==============================================================================
// ЗАДАЧА З160 (v58.9.132): reproduction of the pump cascade continuity defect.
// Series chain without branches: TerminalPoint(1 bar) -> pipe -> Pump-1 -> pipe ->
// Pump-2 -> pipe -> Pump-3 -> pipe -> TerminalPoint(1 bar).
// Owner's measurement on the same topology: Q = 65,36 / 67,12 / 30,29 / 1,83 / 1,8 / 0 / 0 m3/h
// along ONE line — flow must be identical in a series chain. Also a running pump
// reported dP = -2,586 bar (pump taking head away instead of adding it).
// Engine is NOT modified: these tests only measure.
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class PumpCascadeContinuityTests
    {
        private static HydraulicSettings SimSettings() => new HydraulicSettings
        {
            MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001,
            SimMode = true, DynamicCapacity = true, PipeInventory = false, AddNoise = false
        };

        private static SceneObject MakePump(string name, double maxFlow, float x)
        {
            var p = new SceneObject { Kind = ObjectKind.Pump, Name = name, X = x, Y = 0, PumpRunning = true, PumpDutyPercent = 100, PumpMaxFlow = maxFlow, PumpMaxDp = 3.0 };
            p.Nozzles.Add(new Nozzle("in", NozzleRole.PumpIn, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.5 });
            p.Nozzles.Add(new Nozzle("out", NozzleRole.PumpOut, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.5 });
            return p;
        }

        private static (List<SceneObject> objs, List<SceneConnection> conns, List<SceneObject> pumps) BuildChain(double pump2MaxFlow)
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iw = ComponentLibrary.Items.FindIndex(c => string.Equals((c.Name ?? "").Trim(), "Вода", StringComparison.OrdinalIgnoreCase));
            SceneObject Term(string name, float x)
            {
                var t = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = name, X = x, Y = 0, Pressure = 1.0, Temperature = 25.0 };
                if (iw >= 0) t.Composition[iw] = 1.0;
                t.EnsureDefaultNozzles();
                return t;
            }
            var src = Term("КРТ-источник", 0f);
            var sink = Term("КРТ-приёмник", 1200f);
            var p1 = MakePump("Насос-1", 100.0, 300f);
            var p2 = MakePump("Насос-2", pump2MaxFlow, 600f);
            var p3 = MakePump("Насос-3", 100.0, 900f);
            SceneConnection Pipe(string name, SceneObject from, string fromPort, SceneObject to, string toPort)
                => new SceneConnection { Name = name, FromId = from.Id, ToId = to.Id, FromPort = fromPort, ToPort = toPort, Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var conns = new List<SceneConnection>
            {
                Pipe("Труба-1", src, "main", p1, "in"),
                Pipe("Труба-2", p1, "out", p2, "in"),
                Pipe("Труба-3", p2, "out", p3, "in"),
                Pipe("Труба-4", p3, "out", sink, "main"),
            };
            var pumps = new List<SceneObject> { p1, p2, p3 };
            var objs = new List<SceneObject> { src, sink, p1, p2, p3 };
            return (objs, conns, pumps);
        }

        private static HydraulicResult Tick60(List<SceneObject> objs, List<SceneConnection> conns, SimulationState state)
        {
            HydraulicResult r = null;
            for (int t = 1; t <= 60; t++)
            {
                r = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
                Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
            }
            return r;
        }

        // Flow (m3/h) per pipe connection and per pump internal edge - each edge named.
        private static List<(string name, double q)> CollectFlows(HydraulicResult r, List<SceneConnection> conns, List<SceneObject> pumps)
        {
            var res = new List<(string name, double q)>();
            foreach (var c in conns)
            {
                var e = r.Edges.FirstOrDefault(x => x.ConnId == c.Id);
                res.Add((c.Name, e != null ? Math.Abs(e.Q) * 3600.0 : double.NaN));
            }
            foreach (var p in pumps)
            {
                var e = r.Edges.FirstOrDefault(x => x.ConnId < 0 && x.OwnerObjId == p.Id);
                res.Add((p.Name + " (насос)", e != null ? Math.Abs(e.Q) * 3600.0 : double.NaN));
            }
            return res;
        }

        private static string FlowReport(List<(string name, double q)> flows, HydraulicResult r)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append($"(Converged={r.Converged}, iters={r.Iterations}, scaledRes={r.ScaledResidual:0.##e0})");
            foreach (var f in flows) sb.Append($" | {f.name} → {f.q:0.####} м³/ч");
            return sb.ToString();
        }

        // P in / P out / dP (bar) per pump, measured at the pump's own nozzle nodes.
        private static string HeadReport(HydraulicResult r, List<SceneObject> pumps)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append($"(Converged={r.Converged}, iters={r.Iterations}, scaledRes={r.ScaledResidual:0.##e0})");
            foreach (var p in pumps)
            {
                var ni = r.Nodes.FirstOrDefault(n => n.ObjId == p.Id && n.Role == NozzleRole.PumpIn);
                var no = r.Nodes.FirstOrDefault(n => n.ObjId == p.Id && n.Role == NozzleRole.PumpOut);
                double pin = ni != null ? ni.Pressure : double.NaN;
                double pout = no != null ? no.Pressure : double.NaN;
                sb.Append($" | {p.Name}: P вх={pin:0.####} бар, P вых={pout:0.####} бар, ΔP={pout - pin:0.####} бар");
            }
            return sb.ToString();
        }

        // ─── 1) MAIN: flow continuity along a series chain of identical pumps ───
        [Fact]
        public void PumpCascade_SamePumps_FlowIsContinuous()
        {
            var (objs, conns, pumps) = BuildChain(100.0);
            var state = new SimulationState();
            var r = Tick60(objs, conns, state);
            var flows = CollectFlows(r, conns, pumps);
            string rep = FlowReport(flows, r);
            Assert.True(flows.All(f => !double.IsNaN(f.q)), "ребро не найдено в результате: " + rep);
            var vals = flows.Select(f => f.q).ToList();
            double min = vals.Min(), max = vals.Max(), avg = vals.Average();
            Assert.True(avg > 0.0, $"расход по нитке нулевой — нечего проверять: {rep}");
            Assert.True(max - min < 0.01 * avg,
                $"РАЗРЫВ НЕПРЕРЫВНОСТИ: max−min={max - min:0.####} м³/ч ({(max - min) / avg * 100.0:0.###}% от среднего {avg:0.####} м³/ч, допуск 1%).{rep}");
        }

        // ─── 2) running pump must ADD head (dP >= 0), never take it away ───
        [Fact]
        public void PumpCascade_SamePumps_PumpAddsHead()
        {
            var (objs, conns, pumps) = BuildChain(100.0);
            var state = new SimulationState();
            var r = Tick60(objs, conns, state);
            string rep = HeadReport(r, pumps);
            foreach (var p in pumps)
            {
                var ni = r.Nodes.FirstOrDefault(n => n.ObjId == p.Id && n.Role == NozzleRole.PumpIn);
                var no = r.Nodes.FirstOrDefault(n => n.ObjId == p.Id && n.Role == NozzleRole.PumpOut);
                Assert.True(ni != null && no != null, "узел насоса не найден: " + rep);
                double dp = no.Pressure - ni.Pressure;
                Assert.True(dp >= 0.0, $"ОТРИЦАТЕЛЬНЫЙ НАПОР: {p.Name} ΔP={dp:0.####} бар — работающий насос отнимает напор.{rep}");
            }
        }

        // ─── 3) different characteristics: Pump-2 PumpMaxFlow=20 (others 100), continuity only ───
        // Head sign is NOT asserted here: with mixed curves the second stage may leave
        // its characteristic — separate question, reported as numbers only.
        [Fact]
        public void PumpCascade_MixedCurves_FlowIsContinuous()
        {
            var (objs, conns, pumps) = BuildChain(20.0);
            var state = new SimulationState();
            var r = Tick60(objs, conns, state);
            var flows = CollectFlows(r, conns, pumps);
            string rep = FlowReport(flows, r) + Environment.NewLine + HeadReport(r, pumps);
            Assert.True(flows.All(f => !double.IsNaN(f.q)), "ребро не найдено в результате: " + rep);
            var vals = flows.Select(f => f.q).ToList();
            double min = vals.Min(), max = vals.Max(), avg = vals.Average();
            Assert.True(avg > 0.0, $"расход по нитке нулевой — нечего проверять: {rep}");
            Assert.True(max - min < 0.01 * avg,
                $"РАЗРЫВ НЕПРЕРЫВНОСТИ (разные характеристики): max−min={max - min:0.####} м³/ч ({(max - min) / avg * 100.0:0.###}% от среднего {avg:0.####} м³/ч, допуск 1%).{rep}");
        }
    }
}

