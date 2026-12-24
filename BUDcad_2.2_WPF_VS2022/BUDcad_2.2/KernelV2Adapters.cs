

// ============================================================================
// BUDcad 2.2 — KernelV2Adapters.cs (TASK_20, этап 4).
//  (1) NetworkPressureRhs : IHybRhs — NetworkSpec/NetworkDynState ↔ вектор давлений
//      внутренних узлов (Па). Правая часть — GgaSolver.EdgeEval БЕЗ правок;
//      ёмкостный член C_i (Dyn.CapacityM3PerBar, R40-3) даёт dP/dt = ΣQ/C_i.
//  (2) SparseLuSolver : IHybLinearSolver — обёртка SparseKit2 (SparseLuFactorization).
// Якобиан аналитический не предоставляем (false) — интегратор берёт детерминированные
// центральные разности (семантика IHybRhs).
// ============================================================================
using System;
using System.Collections.Generic;

namespace TechScheme
{
    /// <summary>Разреженный LU (SparseKit2) как IHybLinearSolver для шага Ньютона BDF.</summary>
    public sealed class SparseLuSolver : IHybLinearSolver
    {
        public double[] Solve(double[][] A, double[] b, int n)
        {
            var rows = new List<int>(); var cols = new List<int>(); var vals = new List<double>();
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++)
                { double v = A[i][j]; if (v != 0.0) { rows.Add(i); cols.Add(j); vals.Add(v); } }
            var a = SparseCsc.FromTriplets(n, rows, cols, vals);
            var lu = new SparseLuFactorization();
            if (!lu.Factorize(a)) return null;
            return lu.Solve(b);
        }
    }

    /// <summary>Правая часть ёмкостных давлений сети: y = P внутренних узлов (Па).</summary>
    public sealed class NetworkPressureRhs : IHybRhs
    {
        private readonly SimContext _ctx;
        private readonly List<int> _inner = new List<int>();
        private readonly double _pScale;

        public NetworkPressureRhs(SimContext ctx)
        {
            _ctx = ctx;
            double maxB = 1.0;
            for (int g = 0; g < ctx.Spec.Nodes.Count; g++)
            {
                bool isB = ctx.Dyn != null && ctx.Dyn.IsBoundary != null ? ctx.Dyn.IsBoundary[g] : ctx.Spec.Nodes[g].IsBoundary;
                if (isB) { maxB = Math.Max(maxB, Math.Abs(BoundaryBar(g))); continue; }
                _inner.Add(g);
            }
            _pScale = 1e5 * maxB;
        }

        public int Dimension => _inner.Count;

        private double BoundaryBar(int g)
        {
            if (_ctx.Dyn != null && _ctx.Dyn.BoundaryP != null && !double.IsNaN(_ctx.Dyn.BoundaryP[g])) return _ctx.Dyn.BoundaryP[g];
            return _ctx.Spec.Nodes[g].BoundaryP;
        }

        public double[] InitialState()
        {
            var y = new double[_inner.Count];
            for (int i = 0; i < _inner.Count; i++)
            {
                int g = _inner[i];
                double bar = (_ctx.InitPBar != null && g < _ctx.InitPBar.Length && !double.IsNaN(_ctx.InitPBar[g])) ? _ctx.InitPBar[g] : 1.0;
                y[i] = bar * 1e5;
            }
            return y;
        }

        public double[] WriteBack(double[] y)
        {
            var warm = new double[_ctx.Spec.Nodes.Count];
            for (int g = 0; g < warm.Length; g++)
            {
                bool isB = _ctx.Dyn != null && _ctx.Dyn.IsBoundary != null ? _ctx.Dyn.IsBoundary[g] : _ctx.Spec.Nodes[g].IsBoundary;
                warm[g] = isB ? BoundaryBar(g) : 1.0;
            }
            for (int i = 0; i < _inner.Count; i++) warm[_inner[i]] = y[i] / 1e5;
            return warm;
        }

        public void Eval(double t, double[] y, double[] yp)
        {
            int nn = _ctx.Spec.Nodes.Count;
            var P = new double[nn];
            for (int g = 0; g < nn; g++)
            {
                bool isB = _ctx.Dyn != null && _ctx.Dyn.IsBoundary != null ? _ctx.Dyn.IsBoundary[g] : _ctx.Spec.Nodes[g].IsBoundary;
                P[g] = isB ? BoundaryBar(g) * 1e5 : 1e5;
            }
            for (int i = 0; i < _inner.Count; i++) P[_inner[i]] = y[i];

            var sumQ = new double[nn];
            for (int e = 0; e < _ctx.Spec.Edges.Count; e++)
            {
                var ed = _ctx.Spec.Edges[e];
                int a = ed.IndexA, b = ed.IndexB;
                if (a < 0 || b < 0) continue;
                bool active = _ctx.Dyn == null || _ctx.Dyn.IsClosed == null || !_ctx.Dyn.IsClosed[e];
                double R0 = _ctx.Dyn != null && _ctx.Dyn.R != null ? _ctx.Dyn.R[e] : ed.R;
                double dens = _ctx.Dyn != null && _ctx.Dyn.Density != null ? _ctx.Dyn.Density[e] : ed.Density;
                double head = dens * 9.81 * (ed.Zb - ed.Za);
                double dpNet = P[a] - P[b] - head;
                var ev = GgaSolver.EdgeEval(ed, R0, dpNet, P[a], 1e12, _pScale, -1.0, active, false, double.NaN, P[b], head);
                sumQ[a] -= ev.Q;   // из узла A
                sumQ[b] += ev.Q;   // в узел B
            }
            for (int i = 0; i < _inner.Count; i++)
            {
                int g = _inner[i];
                double C = _ctx.Dyn != null && _ctx.Dyn.CapacityM3PerBar != null ? _ctx.Dyn.CapacityM3PerBar[g] : 0.0;
                if (C <= 1e-9) C = 1e-6;
                yp[i] = (sumQ[g] / C) * 1e5;   // бар/с → Па/с
            }
        }

        public bool Jacobian(double t, double[] y, double[][] J) => false; // центральные разности интегратора
    }
}



