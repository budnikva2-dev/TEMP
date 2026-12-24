

using System;
using System.Collections.Generic;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // Э13 (R37, ревью QWEN P0-1/P0-2): JacobianFD — численная проверка якобиана звена.
    // Проводимость g и асимметричный член dQ/dpIn сравниваются с центральными конечными
    // разностями ЕДИНОЙ функции EdgeEval (расход). Зоны активных жёстких клампов
    // (проротация qLim, срыв NPSH → q≡0) исключены: там edgeQ клампит жёстко, а якобиан
    // подавляется гладко (v46/v55.7) — расхождение с FD в границе клампа задокументировано.
    public class R37JacobianTests
    {
        private static NetworkEdgeSpec Pipe() => new NetworkEdgeSpec { R = 1.62e7, IsPipe = true, Diameter = 0.1, ConnName = "Труба-Т" };
        private static NetworkEdgeSpec Ok() => new NetworkEdgeSpec { R = 1.62e7, IsCheckValve = true, CheckValveLeakageRatio = 0.01, Diameter = 0.1, ConnName = "ОК-Т" };
        private static NetworkEdgeSpec Pump(double cavPa = 0.0)
        {
            return new NetworkEdgeSpec
            {
                R = 1.62e7, IsPump = true, Diameter = 0.1, ConnName = "Н-Т",
                PumpMaxQ = 100.0 / 3600.0, PumpMaxDpPa = 5e5, PumpMinHeadPct = 1.0, PumpCavPa = cavPa
            };
        }
        private static NetworkEdgeSpec PumpNpsh(double pIn)
        {
            var e = Pump(0.0);
            e.PumpNpshtEnabled = true; e.PumpNpshtRhoKgM3 = 1000.0; e.PumpNpshtPsatPa = 2339.0;
            e.PumpNpshtBaseM = 2.0; e.PumpNpshtCurveK = 0.05;
            return e;
        }

        private const double PS = 1e5;   // pScalePa

        private static void CheckG(NetworkEdgeSpec e, double[] dpList, double pIn, double tol, string tag)
        {
            foreach (double dp in dpList)
            {
                var r = GgaSolver.EdgeEval(e, e.R, dp, pIn, 1e12, PS, -1.0, true, true);
                double h = Math.Max(1.0, Math.Abs(dp) * 1e-6);
                double q1 = GgaSolver.EdgeEval(e, e.R, dp + h, pIn, 1e12, PS, -1.0, true, false).Q;
                double q2 = GgaSolver.EdgeEval(e, e.R, dp - h, pIn, 1e12, PS, -1.0, true, false).Q;
                double fd = (q1 - q2) / (2.0 * h);
                double an = r.G;
                double denom = Math.Max(1e-12, Math.Abs(fd));
                double err = Math.Abs(an - fd) / denom;
                Assert.True(err <= tol, $"{tag}: dp={dp:0.###E+00} G_аналит={an:0.############E+00} FD={fd:0.############E+00} отн.ошибка={err:0.###E+00}");
            }
        }

        private static void CheckDQdPin(NetworkEdgeSpec e, double dp, double[] pinList, double tol, string tag)
        {
            foreach (double pIn in pinList)
            {
                var r = GgaSolver.EdgeEval(e, e.R, dp, pIn, 1e12, PS, -1.0, true, true);
                double h = 5.0;
                double q1 = GgaSolver.EdgeEval(e, e.R, dp, pIn + h, 1e12, PS, -1.0, true, false).Q;
                double q2 = GgaSolver.EdgeEval(e, e.R, dp, pIn - h, 1e12, PS, -1.0, true, false).Q;
                double fd = (q1 - q2) / (2.0 * h);
                double an = r.DQdPin;
                double denom = Math.Max(1e-12, Math.Abs(fd));
                double err = Math.Abs(an - fd) / denom;
                Assert.True(err <= tol, $"{tag}: pIn={pIn:0.###E+00} dQdPin_аналит={an:0.############E+00} FD={fd:0.############E+00} отн.ошибка={err:0.###E+00}");
            }
        }

        [Fact]
        public void Э13_Труба_G_совпадает_с_FD()
        {
            var e = Pipe();
            CheckG(e, new[] { 5e4, 1e3, -1e3, -5e4 }, 2e5, 1e-4, "Э13 труба");
        }

        [Fact]
        public void Э13_ОК_в_полосе_и_вне_член_dRddp()
        {
            var e = Ok();
            // band = 0.01·1e5 = 1e3 Па: точки внутри и вне полосы; ноль dp исключён (излом |dp|)
            CheckG(e, new[] { 2e3, 1e3, 500.0, 100.0, -100.0, -1e3, -2e3 }, 2e5, 5e-3, "Э13 ОК");
            // производная ReffFull против FD по R_eff — единый источник (P0-1)
            double band = 1e3;
            foreach (double dp in new[] { 2e3, 1e3, 500.0, 100.0, -100.0, -1e3, -2e3 })
            {
                double h = 1.0;
                var (R1, _) = GgaSolver.ReffFull(e.R, true, false, dp + h, 0.01, band);
                var (R2, _) = GgaSolver.ReffFull(e.R, true, false, dp - h, 0.01, band);
                var (R, dR) = GgaSolver.ReffFull(e.R, true, false, dp, 0.01, band);
                double fd = (R1 - R2) / (2.0 * h);
                double err = Math.Abs(dR - fd) / Math.Max(1e-12, Math.Abs(fd));
                Assert.True(err <= 1e-4, $"Э13 ReffFull: dp={dp:0.###} dR_аналит={dR:0.############E+00} FD={fd:0.############E+00} отн.ошибка={err:0.###E+00}");
            }
        }

        [Fact]
        public void Э13_Насос_парабола_вне_клампов()
        {
            var e = Pump(0.0);
            // вне клампа проротации: dpNet + dpMax ≤ A·qLim² ≈ 5.17e5 → dpNet ≤ 1.7e4
            CheckG(e, new[] { -4e5, -1e5, 0.0, 1e4 }, 2e5, 1e-4, "Э13 насос");
        }

        [Fact]
        public void Э13_Кавитация_симметричная_и_асимметричная()
        {
            var e = Pump(2e5); // CavPa = 2 бар
            // зона кавитации: pIn < CavPa → f<1; вне клампа проротации (dpNet ≤ 1.7e4)
            CheckG(e, new[] { -4e5, -1e5, 0.0, 1e4 }, 1.9e5, 5e-3, "Э13 кав G");
            // асимметричный член: в середине рампы f∈(0,1); pIn=1.8e5 — излом рампы (f=0), исключён
            CheckDQdPin(e, 0.0, new[] { 1.95e5, 1.9e5, 1.85e5 }, 1e-3, "Э13 кав dQdPin");
        }

        [Fact]
        public void Э13_NPSH_асимметричный_член_на_границе()
        {
            double pIn = 1.5e5; // NPSHa ≈ 15.1 м > Base=2 → кламп активен при q0 > qNpsht
            var e = PumpNpsh(pIn);
            var r = GgaSolver.EdgeEval(e, e.R, 0.0, pIn, 1e12, PS, -1.0, true, true);
            Assert.True(r.DQdPin > 0, $"Э13 NPSH: dQdPin должен быть > 0 на границе клампа (={r.DQdPin:0.###E+00})");
            double h = 5.0;
            double q1 = GgaSolver.EdgeEval(e, e.R, 0.0, pIn + h, 1e12, PS, -1.0, true, false).Q;
            double q2 = GgaSolver.EdgeEval(e, e.R, 0.0, pIn - h, 1e12, PS, -1.0, true, false).Q;
            double fd = (q1 - q2) / (2.0 * h);
            double err = Math.Abs(r.DQdPin - fd) / Math.Max(1e-12, Math.Abs(fd));
            Assert.True(err <= 1e-3, $"Э13 NPSH: dQdPin_аналит={r.DQdPin:0.############E+00} FD={fd:0.############E+00} отн.ошибка={err:0.###E+00}");
        }
    }
}



