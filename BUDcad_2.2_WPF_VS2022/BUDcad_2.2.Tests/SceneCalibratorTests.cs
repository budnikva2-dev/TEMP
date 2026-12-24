

#if TESTS
// ==============================================================================
// BUDcad 2.2.Tests — SceneCalibratorTests.cs (TASK_12, Направление Г)
// Эталоны калибровки сцены по данным:
//   1. Восстановление ζ арматуры из синтетических «замеров» (модель: Q ~ sqrt(dp/ζ))
//      с шумом — параметр возвращается в пределах допуска.
//   2. Коробочные ограничения: параметр упирается в границу и фиксируется там
//      (BoundaryHits заполнен — корм для линтера, направление В).
//   3. Детерминизм: два прогона — одинаковые траектории/результаты.
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class SceneCalibratorTests
    {
        /// <summary>Синтетическая «сеть»: расход по ветви Q = sqrt(dp·2/ζ_eff)·масштаб;
        /// ζ_eff = p[0] (калибруемый), dp задано серией замеров.</summary>
        private sealed class SimpleBranchModel
        {
            public readonly double[] Dp;
            public readonly double[] Noise;
            public double TrueZeta = 6.0;
            public SimpleBranchModel(int n, int seed)
            {
                var rnd = new Random(seed);
                Dp = Enumerable.Range(0, n).Select(i => 0.5 + i * 0.25).ToArray();
                Noise = Enumerable.Range(0, n).Select(_ => rnd.NextDouble() - 0.5).ToArray();
            }
            public double[] Simulate(double[] p)
            {
                double zeta = Math.Max(0.2, p[0]);
                return Dp.Select((dp, i) => Math.Sqrt(dp * 2.0 / zeta) * (1.0 + 0.01 * Noise[i])).ToArray();
            }
        }

        [Fact]
        public void RecoversZetaFromNoisyData()
        {
            var model = new SimpleBranchModel(12, 42);
            // «замеры»: симуляция с истинным ζ=6, мультипликативный шум уже в модели
            var measured = model.Simulate(new[] { model.TrueZeta });
            var pars = new List<CalibParameter> { new CalibParameter("ζ арматуры «Клапан-1»", initial: 3.0, min: 0.5, max: 50.0) };
            var ms = measured.Select((v, i) => new CalibMeasurement { TargetKey = "Ветвь-1", Kind = "Q", Time = i, Measured = v, Weight = 1.0 }).ToList();
            var res = SceneCalibrator.Estimate(pars, ms, model.Simulate, new CalibOptions { MaxIterations = 80 });
            Assert.True(res.Success, string.Join("\n", res.Log));
            Assert.InRange(res.Parameters[0], model.TrueZeta * 0.97, model.TrueZeta * 1.03);
            Assert.True(res.CostFinal < res.CostInitial * 0.5, "невязка обязана существенно упасть");
        }

        [Fact]
        public void BoxConstraint_BoundaryHitReported()
        {
            // истинный ζ=1.0, но границы зажаты [0.5…0.6] — параметр упрётся в 0.6 и это будет видно
            var model = new SimpleBranchModel(10, 7) { TrueZeta = 1.0 };
            var measured = model.Simulate(new[] { model.TrueZeta });
            var pars = new List<CalibParameter> { new CalibParameter("ζ (зажат)", initial: 0.55, min: 0.5, max: 0.6) };
            var ms = measured.Select((v, i) => new CalibMeasurement { TargetKey = "Ветвь-1", Kind = "Q", Time = i, Measured = v }).ToList();
            var res = SceneCalibrator.Estimate(pars, ms, model.Simulate, new CalibOptions { MaxIterations = 40 });
            Assert.InRange(res.Parameters[0], 0.599999, 0.600001);
            Assert.NotEmpty(res.BoundaryHits);
            Assert.True(res.BoundaryHits[0].Contains("ζ (зажат)"), "найдено: " + res.BoundaryHits[0]);
        }

        [Fact]
        public void Deterministic_TwoRunsIdentical()
        {
            var model = new SimpleBranchModel(9, 123);
            var measured = model.Simulate(new[] { model.TrueZeta });
            var pars = new List<CalibParameter> { new CalibParameter("ζ-1", 2.0, 0.5, 50), new CalibParameter("ζ-2", 5.0, 0.5, 50) };
            var ms = measured.Select((v, i) => new CalibMeasurement { TargetKey = "Ветвь-1", Kind = "Q", Time = i, Measured = v }).ToList();
            var r1 = SceneCalibrator.Estimate(pars, ms, model.Simulate);
            var r2 = SceneCalibrator.Estimate(pars, ms, model.Simulate);
            Assert.Equal(r1.Parameters, r2.Parameters);
            Assert.Equal(r1.Log, r2.Log);
        }
    }
}
#endif


// v58.8.3: закомментировано — текст после #endif не компилировался (мусор из пакета TASK_12)
// === КОНЕЦ ПАКЕТА TASK_12 ===
// Применение — по журналу T12-1 (только новые файлы + 5 строк в Tests.csproj).
// Диффов r49 в пакете НЕТ (по формату КП4.2); правка ядра — отдельными TASK по фазам
// дорожной карты (см. отчёт, §Д «Дорожная карта»).



