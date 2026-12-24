

// (1) выключение насоса — сеть сбрасывается в нулевые расходы (тёплый старт);
// (2) согласованность расходов рёбер вокруг работающего насоса при 40 итерациях.
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class PumpNetworkProbeTests
    {
        private const double RHO = 1000.0;

        private static HydraulicSettings Settings(int maxIt) => new HydraulicSettings
        { MaxIterations = maxIt, Tolerance = 1e-10, RelaxationFactor = 1.0, MinPressureBar = 0.001, DynamicCapacity = false }; // v55.16 (п.107): прежняя семантика

        private static NetworkSpec Build(bool pumpOn, double Rpipe, double p1, double p2, double dpMaxBar, double qMaxM3h)
        {
            var spec = new NetworkSpec();
            spec.Nodes.Add(new NetworkNodeSpec { Key = "S", IsBoundary = true, BoundaryP = p1 });
            spec.Nodes.Add(new NetworkNodeSpec { Key = "Pin", IsBoundary = false });
            spec.Nodes.Add(new NetworkNodeSpec { Key = "Pout", IsBoundary = false });
            spec.Nodes.Add(new NetworkNodeSpec { Key = "D", IsBoundary = true, BoundaryP = p2 });
            spec.KeyIndex["S"] = 0; spec.KeyIndex["Pin"] = 1; spec.KeyIndex["Pout"] = 2; spec.KeyIndex["D"] = 3;
            spec.Edges.Add(new NetworkEdgeSpec { ConnId = 1, IndexA = 0, IndexB = 1, R = Rpipe, Diameter = 0.1, Density = RHO });
            spec.Edges.Add(new NetworkEdgeSpec { ConnId = -1, IndexA = 1, IndexB = 2, R = 1e3, Diameter = 0.2, IsPump = true, Density = RHO,
                PumpMaxQ = Math.Max(1e-9, qMaxM3h) / 3600.0,
                PumpMaxDpPa = pumpOn ? Math.Max(0.0, dpMaxBar) * 1e5 : 0.0,
                PumpCavPa = 0, PumpMinHeadPct = 1.0 });
            spec.Edges.Add(new NetworkEdgeSpec { ConnId = 2, IndexA = 2, IndexB = 3, R = Rpipe, Diameter = 0.1, Density = RHO });
            return spec;
        }

        private static (bool ok, Dictionary<int, HydraulicNode> nodes, Dictionary<int, HydraulicEdge> edges, List<string> diag)
            Solve(NetworkSpec spec, Dictionary<int, HydraulicNode> nodes, Dictionary<int, HydraulicEdge> edges, int maxIt)
        {
            var diag = new List<string>();
            int iters = 0; double resid = 0;
            bool ok = GgaSolver.Solve(Enumerable.Range(0, spec.Nodes.Count).ToList(),
                Enumerable.Range(0, spec.Edges.Count).ToList(), spec.Nodes, spec.Edges,
                Settings(maxIt), nodes, edges, diag, ref iters, ref resid);
            return (ok, nodes, edges, diag);
        }

        private static (bool ok, Dictionary<int, HydraulicNode> nodes, Dictionary<int, HydraulicEdge> edges, List<string> diag)
            Fresh(NetworkSpec spec, int maxIt)
        {
            var nodes = new Dictionary<int, HydraulicNode>();
            var edges = new Dictionary<int, HydraulicEdge>();
            for (int i = 0; i < spec.Nodes.Count; i++)
                nodes[i] = new HydraulicNode { Key = spec.Nodes[i].Key, IsBoundary = spec.Nodes[i].IsBoundary };
            foreach (var e in spec.Edges)
                edges[e.ConnId] = new HydraulicEdge { ConnId = e.ConnId, IndexA = e.IndexA, IndexB = e.IndexB };
            return Solve(spec, nodes, edges, maxIt);
        }

        [Fact]
        public void PumpOff_AfterRunning_ScalesToZeroWarmStart()
        {
            var (ok1, n1, e1, _) = Fresh(Build(true, 1e6, 1.0, 1.0, 5.0, 100.0), 200);
            var spec2 = Build(false, 1e6, 1.0, 1.0, 5.0, 100.0);
            var nodes2 = new Dictionary<int, HydraulicNode>();
            var edges2 = new Dictionary<int, HydraulicEdge>();
            for (int i = 0; i < spec2.Nodes.Count; i++) nodes2[i] = new HydraulicNode { Key = spec2.Nodes[i].Key, IsBoundary = spec2.Nodes[i].IsBoundary };
            foreach (var e in spec2.Edges) edges2[e.ConnId] = new HydraulicEdge { ConnId = e.ConnId, IndexA = e.IndexA, IndexB = e.IndexB };
            foreach (var e in edges2) if (e1.TryGetValue(e.Key, out var src)) e.Value.Q = src.Q;
            foreach (var kv in n1) nodes2[kv.Key].Pressure = kv.Value.Pressure;
            var r = Solve(spec2, nodes2, edges2, 40);
            double qMax = new[] { Math.Abs(r.edges[-1].Q), Math.Abs(r.edges[1].Q), Math.Abs(r.edges[2].Q) }.Max() * 3600.0;
            Assert.True(qMax < 1e-6, $"qMaxAfterOff={qMax:0.####}");
        }

        [Fact]
        public void PumpOn_FlowsAgreeBetweenEdges_VariousR()
        {
            var failures = new List<string>();
            foreach (var (Rpipe, maxIt) in new[] { (1e6, 40), (1.6e7, 40), (1e8, 40), (1.6e7, 200) })
            {
                var (ok, n, e, diag) = Fresh(Build(true, Rpipe, 1.0, 1.0, 5.0, 100.0), maxIt);
                double qP = Math.Abs(e[-1].Q * 3600.0), qI = Math.Abs(e[1].Q * 3600.0), qO = Math.Abs(e[2].Q * 3600.0);
                double spread = new[] { qP, qI, qO }.Max() - new[] { qP, qI, qO }.Min();
                string line = $"R={Rpipe:0.##e0} it={maxIt}: ok={ok} pump={qP:0.####} in={qI:0.####} out={qO:0.####} spread={spread:0.####}";
                if (spread > 0.01 * Math.Max(1.0, qP)) failures.Add(line + " | diag=[" + string.Join("; ", diag) + "]");
            }
            Assert.True(failures.Count == 0, string.Join(" || ", failures));
        }
    }
}



