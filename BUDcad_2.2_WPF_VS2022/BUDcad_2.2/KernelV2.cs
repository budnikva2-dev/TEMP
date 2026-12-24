

// ============================================================================
// BUDcad 2.2 — KernelV2.cs (TASK_20, этап 4). Ядро V2 : ISimulationKernel.
// BDF-интегратор (пакет TASK_12, HybEventKit) поднимает ёмкостные давления в единую
// невязку; линейный решатель — SparseKit2 (Гилберт–Пирлс) при n>512, иначе dense LU.
// Гибрид: давления BDF → тёплый старт HydraulicEngine.SolveCore (рёбра/книги r57 —
// OverflowAgg, вакуумный карман — сохраняются пост-проходом). Автооткат к V1 при
// отказе BDF (бюджет подшагов исчерпан / Ньютон не сошёлся) — риск-лист А.9.
// Дефолт V1 не меняется (KernelFactory.DefaultKernel="V1"); V2 — только opt-in.
// ============================================================================
using System;

namespace TechScheme
{
    public sealed class KernelV2 : ISimulationKernel
    {
        public string Name => "V2";

        public HydraulicResult Solve(SimContext ctx)
        {
            if (ctx == null) throw new ArgumentNullException(nameof(ctx));
            var v1 = new KernelV1();
            try
            {
                var rhs = new NetworkPressureRhs(ctx);
                if (rhs.Dimension == 0) return v1.Solve(ctx);

                var opt = new HybOptions
                {
                    TickLockedMode = true,          // семантика тика: последний шаг ровно в tEnd (dt=1 с)
                    MaxOrder = 5,
                    MaxStepsPerCall = 200,          // бюджет подшагов на тик (А.9)
                    MaxNewtonIterations = 8,
                };
                IHybLinearSolver lin = rhs.Dimension > 512
                    ? (IHybLinearSolver)new SparseLuSolver()   // SparseKit2, Гилберт–Пирлс
                    : new HybDenseLuSolver();
                var integ = new BdfIntegrator(rhs, opt, lin);
                integ.Ledger = new ConservationLedger();
                integ.Initialize(0.0, rhs.InitialState(), Math.Max(1e-6, ctx.Settings.TimeStepSeconds));

                bool ok = integ.IntegrateTo(ctx.Settings.TimeStepSeconds);
                if (!ok) return v1.Solve(ctx);      // автооткат к V1 при отказе

                // гибрид: давления BDF — тёплый старт; рёбра/книги r57 — SolveCore
                var warm = rhs.WriteBack(integ.Y);
                return HydraulicEngine.SolveCore(ctx.Spec, ctx.Settings, ctx.Objects, ctx.State, warm, ctx.InitQ, ctx.Dyn);
            }
            catch
            {
                return v1.Solve(ctx);               // автооткат при любом отказе V2
            }
        }
    }
}



