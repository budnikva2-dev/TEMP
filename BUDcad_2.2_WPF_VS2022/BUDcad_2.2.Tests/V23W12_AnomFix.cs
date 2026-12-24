

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // w12 (f1, К2): ANOM-детектор — гибридный порог дисбаланса по узлу (relTol 1e-3 фактического
    // потока узла). 50 м³/ч при потоке узла 60 000 м³/ч — НЕ аномалия; 70 м³/ч — аномалия с
    // пометкой отн. порога; 9,7 м³/ч при нулевом потоке — аномалия по абс. порогу (регресс V45).
    // СОБЫТИЕ при дин. равновесии (К1) — печатается как «дин. равновесие», не «НЕ СОШЛОСЬ».
    public class V23W12_AnomFix
    {
        [Fact]
        public void W12_Anom_HybridThreshold_ByNode()
        {
            SessionLog.BeginSession("2.3.0-w12-test");
            var res1 = new HydraulicResult { Converged = true, Iterations = 1, ScaledResidual = 9.0e-7 };
            res1.Edges.Add(new HydraulicEdge { ConnName = "Линия", Q = 60000.0 / 3600.0, Dp = 0.1, NodeAKey = "S", NodeBKey = "K1" });
            res1.Nodes.Add(new HydraulicNode { Key = "S", Pressure = 1.6, Imbalance = 0.0, IsBoundary = true });
            res1.Nodes.Add(new HydraulicNode { Key = "K1", Pressure = 1.5, Imbalance = 50.0 });
            SessionLog.OnTick(res1, 1.0);
            SessionLog.FlushBuffer();
            var files = Directory.GetFiles(SessionLog.LogDir, "LOG_miss*.txt");
            string content = string.Join("\n", files.Select(f => File.ReadAllText(f)));
            Assert.DoesNotContain("баланс 50", content);

            var res2 = new HydraulicResult { Converged = true, Iterations = 1, ScaledResidual = 9.0e-7 };
            res2.Edges.Add(new HydraulicEdge { ConnName = "Линия", Q = 60000.0 / 3600.0, Dp = 0.1, NodeAKey = "S", NodeBKey = "K1" });
            res2.Nodes.Add(new HydraulicNode { Key = "S", Pressure = 1.6, Imbalance = 0.0, IsBoundary = true });
            res2.Nodes.Add(new HydraulicNode { Key = "K1", Pressure = 1.5, Imbalance = 70.0 });
            SessionLog.OnTick(res2, 2.0);
            SessionLog.FlushBuffer();
            content = string.Join("\n", files.Select(f => File.ReadAllText(f)));
            Assert.Contains("баланс 70", content);
            Assert.Contains("отн. 1e-3", content);

            var res3 = new HydraulicResult { Converged = true, Iterations = 1, ScaledResidual = 9.0e-7, MaxImbalance = 12.5 };
            res3.Nodes.Add(new HydraulicNode { Key = "K1", Pressure = 1.5, Imbalance = 9.7 });
            SessionLog.OnTick(res3, 3.0);
            SessionLog.FlushBuffer();
            content = string.Join("\n", files.Select(f => File.ReadAllText(f)));
            Assert.Contains("порог абс. 5 м³/ч", content);
        }

        [Fact]
        public void W12_SessionLog_DynamicEquilibrium_Event()
        {
            SessionLog.BeginSession("2.3.0-w12-test");
            var res = new HydraulicResult { Converged = false, Iterations = 150, ScaledResidual = 1.18e-6 };
            res.StateEquilibrium = false; res.NodeBalanceOk = true; // К1: дин. равновесие
            res.Nodes.Add(new HydraulicNode { Key = "K1", Pressure = 1.028, Imbalance = 0.0 });
            SessionLog.OnTick(res, 5.0);
            SessionLog.FlushBuffer();
            var files = Directory.GetFiles(SessionLog.LogDir, "LOG_miss*.txt");
            string content = string.Join("\n", files.Select(f => File.ReadAllText(f)));
            int idx = content.LastIndexOf("СОБЫТИЕ: 5 с", StringComparison.Ordinal);
            Assert.True(idx >= 0, "событие дин. равновесия не напечатано");
            string ev = content.Substring(idx, Math.Min(200, content.Length - idx));
            Assert.Contains("дин. равновесие (за счёт ёмкости)", ev);
            Assert.DoesNotContain("НЕ СОШЁЛСЯ", ev);
        }
    }
}



