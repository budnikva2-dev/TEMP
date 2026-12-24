
// ==============================================================================
// ЗАДАЧА (наблюдение): напор закрытой точки у изолированного насоса.
// Три снимка технолога: работающий насос при Q=0 показывает ΔP = 0,001 и
// −0,00273 бар при PumpMaxDp = 3 бар. На закрытой задвижке насос обязан давать
// напор закрытой точки, то есть свой максимальный.
//
// Сцена: КРТ-источник 3 бар → труба (d=0.1, L=10) → КРАН-1 (закрыт) → НАСОС →
// труба (d=0.1, L=10) → КРАН-2 (закрыт) → КРТ-приёмник 1 бар. Вода.
// Краны оформлены через ArmatureBranch + ArmatureFitting по образцу
// HxFillInertiaP6bTests (закрытая арматура выбивает ребро из графа связности,
// HydraulicEngine.cs:2809, поэтому компонент насоса остаётся без граничных узлов).
//
// Движок НЕ правится: это тест-наблюдение, ожидаемый исход — КРАСНЫЙ.
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class PumpShutoffHeadTests
    {
        private static HydraulicSettings SimSettings() => new HydraulicSettings
        {
            MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001,
            SimMode = true, DynamicCapacity = true, PipeInventory = false, AddNoise = false
        };

        private static SceneObject MakePump(string name, double maxFlow, double maxDp, float x)
        {
            var p = new SceneObject
            {
                Kind = ObjectKind.Pump, Name = name, X = x, Y = 0,
                PumpRunning = true, PumpDutyPercent = 100, PumpMaxFlow = maxFlow, PumpMaxDp = maxDp
            };
            p.Nozzles.Add(new Nozzle("in", NozzleRole.PumpIn, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.5 });
            p.Nozzles.Add(new Nozzle("out", NozzleRole.PumpOut, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.5 });
            return p;
        }

        // Source 3 bar -> pipe + КРАН-1 (closed) -> pump -> pipe + КРАН-2 (closed) -> sink 1 bar.
        private static (List<SceneObject> objs, List<SceneConnection> conns, SceneObject pump) BuildShutoff()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iw = ComponentLibrary.Items.FindIndex(c => string.Equals((c.Name ?? "").Trim(), "Вода", StringComparison.OrdinalIgnoreCase));
            SceneObject Term(string name, double pBar, float x)
            {
                var t = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = name, X = x, Y = 0, Pressure = pBar, Temperature = 25.0 };
                if (iw >= 0) t.Composition[iw] = 1.0;
                t.EnsureDefaultNozzles();
                return t;
            }
            var src = Term("КРТ-источник", 3.0, 0f);
            var sink = Term("КРТ-приёмник", 1.0, 1000f);
            var pump = MakePump("Насос", 100.0, 3.0, 500f);

            // Pipe in series with one fully closed gate valve (same shape as HxFillInertiaP6bTests).
            SceneConnection PipeWithClosedValve(string name, SceneObject from, string fromPort, SceneObject to, string toPort, string valveName)
            {
                var c = new SceneConnection
                {
                    Name = name, FromId = from.Id, ToId = to.Id, FromPort = fromPort, ToPort = toPort,
                    Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>()
                };
                var v = new ArmatureFitting { Name = valveName, Type = ArmatureType.Gate, Zeta = 0.2, Open = 0.0, ActualOpen = 0.0 };
                c.Branches.Add(new ArmatureBranch { Id = 1, FromNode = 0, ToNode = 1, Fittings = new List<ArmatureFitting> { v } });
                return c;
            }

            var suction = PipeWithClosedValve("Труба-всас", src, "main", pump, "in", "КРАН-1");
            var discharge = PipeWithClosedValve("Труба-напор", pump, "out", sink, "main", "КРАН-2");
            var objs = new List<SceneObject> { src, sink, pump };
            var conns = new List<SceneConnection> { suction, discharge };
            return (objs, conns, pump);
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

        // Boundary node count of the connected component holding the pump — same traversal
        // and same closure predicate as HydraulicEngine.cs:2803-2837.
        private static int BoundaryCountOfPumpComponent(HydraulicResult r, int pumpNodeIdx)
        {
            var nodes = r.Nodes.ToList();
            var adj = new List<int>[nodes.Count];
            for (int i = 0; i < adj.Length; i++) adj[i] = new List<int>();
            foreach (var e in r.Edges)
            {
                if (e.IsClosed) continue;
                if (e.IndexA >= 0 && e.IndexB >= 0) { adj[e.IndexA].Add(e.IndexB); adj[e.IndexB].Add(e.IndexA); }
            }
            var seen = new bool[nodes.Count];
            var stack = new Stack<int>();
            stack.Push(pumpNodeIdx); seen[pumpNodeIdx] = true;
            int boundary = 0;
            while (stack.Count > 0)
            {
                int u = stack.Pop();
                if (nodes[u].IsBoundary) boundary++;
                foreach (int v in adj[u]) if (!seen[v]) { seen[v] = true; stack.Push(v); }
            }
            return boundary;
        }

        [Fact]
        public void PumpShutoffHead_IsolatedPump_KeepsShutoffHead()
        {
            var (objs, conns, pump) = BuildShutoff();
            var state = new SimulationState();
            var r = Tick60(objs, conns, state);

            var nodes = r.Nodes.ToList();
            int idxIn = nodes.FindIndex(n => n.ObjId == pump.Id && n.Role == NozzleRole.PumpIn);
            int idxOut = nodes.FindIndex(n => n.ObjId == pump.Id && n.Role == NozzleRole.PumpOut);
            Assert.True(idxIn >= 0 && idxOut >= 0, "узел насоса не найден в результате, ObjId=" + pump.Id);

            var ni = nodes[idxIn];
            var no = nodes[idxOut];
            double pin = ni.Pressure, pout = no.Pressure, dp = pout - pin;

            var pe = r.Edges.FirstOrDefault(x => x.ConnId < 0 && x.OwnerObjId == pump.Id);
            double qM3s = pe != null ? pe.Q : double.NaN;
            int boundaryCount = BoundaryCountOfPumpComponent(r, idxOut);

            string rep =
                $"P вх={pin:0.######} бар, P вых={pout:0.######} бар, ΔP = P вых − P вх={dp:0.######} бар, "
                + $"Q насоса={qM3s:0.######e0} м³/с ({qM3s * 3600.0:0.######} м³/ч), "
                + $"Isolated: вх={ni.Isolated}, вых={no.Isolated}, "
                + $"граничных точек в компоненте насоса={boundaryCount}, "
                + $"Converged={r.Converged}, iters={r.Iterations}, "
                + $"PumpMaxDp={pump.PumpMaxDp:0.###} бар, порог 0.95·PumpMaxDp={0.95 * pump.PumpMaxDp:0.#####} бар";

            // Инвариант из закона: при Q ≈ 0 работающий насос даёт напор закрытой точки.
            Assert.True(dp >= 0.95 * pump.PumpMaxDp,
                "НАПОР ЗАКРЫТОЙ ТОЧКИ ПОТЕРЯН: " + rep);
        }
    }
}

