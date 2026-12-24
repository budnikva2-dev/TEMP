

using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class E12AggTests
    {
        [Fact]
        public void Agg_60ConsecutiveTicks_OneMessage_PauseResets()
        {
            int emitted = 0; string last = null;
            for (int t = 1; t <= 60; t++)
            {
                var s = TemperaturePropagator.E12Agg.Report(777, 0, "С42", 101, 0.3, t);
                if (s != null) { emitted++; last = s; }
            }
            Assert.Equal(1, emitted);
            Assert.Contains("60 тиков", last);
            Assert.Contains("макс |ΔP| 0.3000", last); // InvariantCulture → точка
            // пауза 1 тик (тик 61 пропущен) → gap>1 → сброс streak
            var after61 = TemperaturePropagator.E12Agg.Report(777, 0, "С42", 101, 0.3, 62);
            Assert.Null(after61);
            // 62..121 — 60 подряд-тиков со срабатыванием → сообщение на 121 (окно после паузы)
            string again = null;
            for (int t = 63; t <= 121; t++)
            {
                var s2 = TemperaturePropagator.E12Agg.Report(777, 0, "С42", 101, 0.3, t);
                if (s2 != null) again = s2;
            }
            Assert.NotNull(again);
            var at122 = TemperaturePropagator.E12Agg.Report(777, 0, "С42", 101, 0.3, 122);
            Assert.Null(at122); // streak=1 на 122
        }

        [Fact]
        public void Agg_LargeCountedInAggregate_SmallSuppressed()
        {
            string agg = null;
            for (int t = 1; t <= 60; t++)
            {
                double d = (t == 10) ? 1.5 : 0.3; // одно крупное
                var s = TemperaturePropagator.E12Agg.Report(888, 1, "С43", 103, d, t);
                if (s != null) agg = s;
            }
            Assert.NotNull(agg);
            Assert.Contains("крупных 1", agg);
            Assert.Contains("макс |ΔP| 1.5000", agg); // InvariantCulture → точка
        }
    }
}



