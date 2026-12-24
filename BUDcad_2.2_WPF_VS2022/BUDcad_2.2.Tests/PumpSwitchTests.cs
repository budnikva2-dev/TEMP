

// Эталонные прогоны модели насоса v35 (квадратичная характеристика + кламп
// проротации + кавитационный кламп всаса):
//   1. Пускатель ВЫКЛ: пассивная проточная часть — поток в обе стороны по закону
//      Q = sign(dP)*sqrt(|dP|/R) (v58.9.48, решение владельца по замечанию Димы П5а/П5б).
//      Обратный поток запирает пользовательский обратный клапан, а не сам насос.
//   2. Пускатель ВКЛ: квадратичная характеристика H(q)=H0·(1−(q/qMax)²).
//   3. Кламп перегрузки: подача ограничена qLim = qMax·√(1+k).
//   4. Насос не может поднять давление выше H0: dpNet ≤ −H0 → расход ноль.
//   5. Кавитационный кламп: подача гасится НИЖЕ порога (ревью 1.1).
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class PumpSwitchTests
    {
        private const double RHO = 1000.0;
        private const double REL = 2e-3;

        private static HydraulicSettings Settings()
        {
            return new HydraulicSettings
            {
                MaxIterations = 500,
                Tolerance = 1e-10,
                RelaxationFactor = 1.0,
                MinPressureBar = 0.001, DynamicCapacity = false
            }; // v55.16 (п.107)
        }

        private static (bool ok, Dictionary<int, HydraulicNode> nodes, Dictionary<int, HydraulicEdge> edges, List<string> diag)
            Run(NetworkSpec spec, HydraulicSettings settings = null)
        {
            var outNodes = new Dictionary<int, HydraulicNode>();
            var outEdges = new Dictionary<int, HydraulicEdge>();
            var diag = new List<string>();
            for (int i = 0; i < spec.Nodes.Count; i++)
                outNodes[i] = new HydraulicNode { Key = spec.Nodes[i].Key, IsBoundary = spec.Nodes[i].IsBoundary };
            foreach (var e in spec.Edges)
                outEdges[e.ConnId] = new HydraulicEdge { ConnId = e.ConnId, IndexA = e.IndexA, IndexB = e.IndexB };
            int iters = 0; double resid = 0;
            bool ok = GgaSolver.Solve(Enumerable.Range(0, spec.Nodes.Count).ToList(),
                Enumerable.Range(0, spec.Edges.Count).ToList(), spec.Nodes, spec.Edges,
                settings ?? Settings(), outNodes, outEdges, diag, ref iters, ref resid);
            return (ok, outNodes, outEdges, diag);
        }

        private static NetworkSpec SinglePumpNetwork(double pInBar, double pOutBar, double dpMaxBar,
            double qMaxM3h, double cavBar = 0.0, double minHeadPct = 1.0)
        {
            var spec = new NetworkSpec();
            spec.Nodes.Add(new NetworkNodeSpec { Key = "S", IsBoundary = true, BoundaryP = pInBar });
            spec.Nodes.Add(new NetworkNodeSpec { Key = "D", IsBoundary = true, BoundaryP = pOutBar });
            spec.Edges.Add(new NetworkEdgeSpec
            {
                IndexA = 0, IndexB = 1, ConnId = -1, R = 1e3, Diameter = 0.2,
                IsPump = true, Density = RHO,
                PumpMaxQ = Math.Max(1e-9, qMaxM3h) / 3600.0,
                PumpMaxDpPa = Math.Max(0.0, dpMaxBar) * 1e5,
                PumpCavPa = Math.Max(0.0, cavBar) * 1e5,
                PumpMinHeadPct = Math.Max(0.0, minHeadPct)
            });
            for (int i = 0; i < spec.Nodes.Count; i++) spec.KeyIndex[spec.Nodes[i].Key] = i;
            return spec;
        }

        // --- 1. Пускатель ВЫКЛ = пассивная проточная часть (v58.9.48, было: обратный клапан v34) ---

        [Fact]
        public void PumpOff_ReversedPressure_PassiveReverseFlow()
        {
            // v58.9.48 (П5а/П5б, решение владельца): остановленный насос — пассивная проточная
            // часть. Встречный перепад даёт обратный поток по закону Q=sign(dP)*sqrt(|dP|/R),
            // а не ноль. Обратный поток запирает пользовательский обратный клапан (П5в).
            // dP = (2-5) бар = -3e5 Па, R=1e3 -> Q = -sqrt(3e5/1e3) = -sqrt(300).
            var spec = SinglePumpNetwork(2.0, 5.0, dpMaxBar: 0.0, qMaxM3h: 100.0);
            var (ok, nodes, edges, diag) = Run(spec);
            Assert.True(ok, string.Join("; ", diag));
            double qExpected = -Math.Sqrt(3e5 / 1e3);
            Assert.InRange(edges[-1].Q, qExpected * (1 + REL), qExpected * (1 - REL));
        }

        [Fact]
        public void PumpOff_ForwardFlowPassesLikeCheckValve()
        {
            var spec = SinglePumpNetwork(6.0, 5.0, dpMaxBar: 0.0, qMaxM3h: 100.0);
            var (ok, nodes, edges, diag) = Run(spec);
            Assert.True(ok, string.Join("; ", diag));
            double qExpected = Math.Sqrt(1e5 / 1e3);
            Assert.InRange(edges[-1].Q, qExpected * (1 - REL), qExpected * (1 + REL));
        }

        // --- 2. Пускатель ВКЛ: квадратичная характеристика ---

        [Fact]
        public void PumpOn_LowResistanceNetwork_FlowNearQmax()
        {
            // dpNet = 0 → q = qMax·√(H0/(R·qMax²+H0)) ≈ qMax
            var spec = SinglePumpNetwork(1.0, 1.0, dpMaxBar: 5.0, qMaxM3h: 36.0);
            var (ok, nodes, edges, diag) = Run(spec);
            Assert.True(ok, string.Join("; ", diag));
            double qMax = 36.0 / 3600.0;
            // v36 (ревью 12): узкий допуск — фиксируем «расход ≈ qMax и не за клампом»
            Assert.InRange(edges[-1].Q, qMax * (1 - 5e-3), qMax * (1 + 5e-3));
        }

        [Fact]
        public void PumpOn_OvercomesBackPressureWithPositiveFlow()
        {
            // dpNet = 2 бар при H0 = 5 бар: рабочая точка на параболе (кламп 100% не мешает)
            var spec = SinglePumpNetwork(2.0, 5.0, dpMaxBar: 5.0, qMaxM3h: 36.0, cavBar: 0.0, minHeadPct: 100.0);
            var (ok, nodes, edges, diag) = Run(spec);
            Assert.True(ok, string.Join("; ", diag));
            double qMax = 36.0 / 3600.0, H0 = 5e5, R = 1e3, dpNet = 2e5 - 5e5;
            double A = R + H0 / (qMax * qMax);
            double qExpected = Math.Sqrt((dpNet + H0) / A);
            Assert.InRange(edges[-1].Q, qExpected * (1 - REL), qExpected * (1 + REL));
        }

        // --- 3. Кламп перегрузки: qLim = qMax·√(1+k) ---

        [Fact]
        public void PumpOn_OverloadFollowsParabola()
        {
            // v58.9.134: кламп проротации снят. Инвариант — ребро лежит на СВОЕЙ
            // параболе, а не на искусственном пределе подачи.
            // dpNet = 2 бар (pIn=3, pOut=1), H0 = 5 бар, qMax = 36 м³/ч:
            // q = sqrt((dpNet + H0)/A), A = R + H0/qMax² → ≈42,6 м³/ч.
            var spec = SinglePumpNetwork(3.0, 1.0, dpMaxBar: 5.0, qMaxM3h: 36.0);
            var (ok, nodes, edges, diag) = Run(spec);
            Assert.True(ok, string.Join("; ", diag));
            double qMax134 = 36.0 / 3600.0;
            double A134 = edges[-1].R + 5e5 / (qMax134 * qMax134);
            double qExp134 = Math.Sqrt((2e5 + 5e5) / A134);
            Assert.InRange(edges[-1].Q, qExp134 * (1 - REL), qExp134 * (1 + REL));
        }

        // --- 4. Насос не может поднять давление выше H0 ---

        [Fact]
        public void PumpOn_NeverExceedsMaxHead()
        {
            // dpNet = −6 бар при H0 = 5 бар: сеть требует больше, чем насос может поднять → 0
            var spec = SinglePumpNetwork(0.5, 6.5, dpMaxBar: 5.0, qMaxM3h: 36.0);
            var (ok, nodes, edges, diag) = Run(spec);
            Assert.True(ok, string.Join("; ", diag));
            Assert.InRange(edges[-1].Q, -1e-12, 1e-9);
        }

        // --- 5. Кавитационный кламп всаса (ревью 1.1: гасит НИЖЕ порога) ---

        [Fact]
        public void PumpOn_CavitationBelowSuctionLimit_GrindsFlowToZero()
        {
            var spec = SinglePumpNetwork(0.02, 0.05, dpMaxBar: 5.0, qMaxM3h: 36.0, cavBar: 0.3);
            var (ok, nodes, edges, diag) = Run(spec);
            Assert.True(ok, string.Join("; ", diag));
            Assert.InRange(edges[-1].Q, -1e-12, 1e-9);
        }

        [Fact]
        public void PumpOn_AboveSuctionLimit_FullDelivery()
        {
            var spec = SinglePumpNetwork(0.6, 0.6, dpMaxBar: 5.0, qMaxM3h: 36.0, cavBar: 0.3);
            var (ok, nodes, edges, diag) = Run(spec);
            Assert.True(ok, string.Join("; ", diag));
            double qMax = 36.0 / 3600.0;
            Assert.InRange(edges[-1].Q, qMax * (1 - 0.05), qMax);
        }

        [Fact]
        public void PumpOn_SuctionGapHalfway_PartialDelivery()
        {
            // pIn = 0,29 бар = порог − 1 кПа → f = 1 − 1/20 = 0.95 → подача 0.95·qMax (интервал гашения 20 кПа)
            var spec = SinglePumpNetwork(0.29, 0.29, dpMaxBar: 5.0, qMaxM3h: 36.0, cavBar: 0.3);
            var (ok, nodes, edges, diag) = Run(spec);
            Assert.True(ok, string.Join("; ", diag));
            double qExpected = 0.95 * 36.0 / 3600.0;
            Assert.InRange(edges[-1].Q, qExpected * (1 - REL), qExpected * (1 + REL));
        }

        // --- v36 (ревью 13): точка у потолка напора и излом клапана ---

        [Fact]
        public void PumpOn_JustBelowMaxHead_TinyFlow()
        {
            // dpNet = −4,9 бар (на 0,1 бар ниже потолка H0=5 бар): расход мал, на параболе
            var spec = SinglePumpNetwork(0.1, 5.0, dpMaxBar: 5.0, qMaxM3h: 36.0);
            var (ok, nodes, edges, diag) = Run(spec);
            Assert.True(ok, string.Join("; ", diag));
            double qMax = 36.0 / 3600.0, H0 = 5e5, R = 1e3, dpNet = 0.1e5 - 5e5;
            double A = R + H0 / (qMax * qMax);
            double qExpected = Math.Sqrt((dpNet + H0) / A);
            Assert.InRange(edges[-1].Q, qExpected * (1 - REL), qExpected * (1 + REL));
        }

        [Fact]
        public void PumpOff_ZeroCrossing_BothDirections()
        {
            // v58.9.48 (П5а/П5б): остановленный насос проводит в обе стороны по закону
            // Q=sign(dP)*sqrt(|dP|/R). Малый встречный перепад -0.001 бар = -100 Па, R=1e3
            // -> Q = -sqrt(100/1e3) = -sqrt(0.1). Малый прямой — поток есть.
            var specRev = SinglePumpNetwork(5.0, 5.001, dpMaxBar: 0.0, qMaxM3h: 100.0);
            var (ok1, _, e1, d1) = Run(specRev);
            Assert.True(ok1, string.Join("; ", d1));
            double qRev = -Math.Sqrt(100.0 / 1e3);
            Assert.InRange(e1[-1].Q, qRev * (1 + REL), qRev * (1 - REL));

            var specFwd = SinglePumpNetwork(5.0, 4.999, dpMaxBar: 0.0, qMaxM3h: 100.0);
            var (ok2, _, e2, d2) = Run(specFwd);
            Assert.True(ok2, string.Join("; ", d2));
            Assert.True(e2[-1].Q > 1e-9, "прямой перепад должен дать поток");
        }

        // --- 6. Пускатель ВЫКЛ не душится кавитационным клампом (клапан — не насос) ---

        [Fact]
        public void PumpOff_IgnoresCavitationClamp()
        {
            var spec = SinglePumpNetwork(6.0, 5.0, dpMaxBar: 0.0, qMaxM3h: 100.0, cavBar: 0.3);
            var (ok, nodes, edges, diag) = Run(spec);
            Assert.True(ok, string.Join("; ", diag));
            double qExpected = Math.Sqrt(1e5 / 1e3);
            Assert.InRange(edges[-1].Q, qExpected * (1 - REL), qExpected * (1 + REL));
        }
    }
}
// ==============================================================================



