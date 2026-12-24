

// ПРАВКА 92 (v58.9.130): релаксация показания датчика — первый порядок по ВРЕМЕНИ.
// Проверяется статический метод движка HydraulicEngine.RelaxSensorValue, без UI:
// тай-константа в секундах и независимость результата от шага расчёта.
// ==============================================================================
using System;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    /// <summary>
    /// Релаксация датчика: tau=0 — фильтр выключен; tau задаёт физическое время,
    /// поэтому 5 шагов по 1 с и 10 шагов по 0.5 с дают одинаковый отклик.
    /// </summary>
    public class SensorRelaxTests
    {
        /// <summary>tau=0 — показания сырые (поведение до v58.9.130 доступно флагом).</summary>
        [Fact]
        public void TauZero_ReturnsRawValue()
        {
            double v = HydraulicEngine.RelaxSensorValue(0.0, 1.0, 1.0, 0.0);
            Assert.Equal(1.0, v, 12);
        }

        /// <summary>tau=5 с, шаг 1 с: за 5 с отклик 1 - exp(-1) ≈ 0.632.</summary>
        [Fact]
        public void Tau5_Dt1_FiveSteps_ReachSixtyThreePercent()
        {
            double v = 0.0;
            for (int i = 0; i < 5; i++) v = HydraulicEngine.RelaxSensorValue(v, 1.0, 1.0, 5.0);
            Assert.InRange(v, 0.632 - 0.02, 0.632 + 0.02);
        }

        /// <summary>tau=5 с, шаг 0.5 с: те же 5 с за 10 вызовов — тот же отклик (независимость от шага).</summary>
        [Fact]
        public void Tau5_DtHalf_TenSteps_SameResult()
        {
            double v = 0.0;
            for (int i = 0; i < 10; i++) v = HydraulicEngine.RelaxSensorValue(v, 1.0, 0.5, 5.0);
            Assert.InRange(v, 0.632 - 0.02, 0.632 + 0.02);
        }
    }
}

