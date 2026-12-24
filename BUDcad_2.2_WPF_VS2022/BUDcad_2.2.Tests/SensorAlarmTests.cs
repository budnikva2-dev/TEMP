

#if TESTS
// ==============================================================================
// BUDcad 2.2 — SensorAlarmTests.cs
// Тесты алармов датчиков (v25, Г3): границы НН/ВН, отключённые границы.
// Запуск: dotnet test (пользователь на Windows).
// ==============================================================================
using System;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class SensorAlarmTests
    {
        private static SceneObject Sensor(double low, double high)
        {
            var s = new SceneObject { Kind = ObjectKind.Sensor };
            s.AlarmLow = low; s.AlarmHigh = high;
            return s;
        }

        [Fact]
        public void EvaluateAlarm_NoBoundaries_IsAlwaysNormal()
        {
            var s = Sensor(double.NaN, double.NaN);
            Assert.Equal(0, SceneObject.EvaluateAlarm(s, -999));
            Assert.Equal(0, SceneObject.EvaluateAlarm(s, 999));
        }

        [Fact]
        public void EvaluateAlarm_LowViolation_ReturnsMinus1()
        {
            var s = Sensor(2.0, double.NaN);
            Assert.Equal(-1, SceneObject.EvaluateAlarm(s, 1.999));
            Assert.Equal(-1, SceneObject.EvaluateAlarm(s, 0.0));
            Assert.Equal(0, SceneObject.EvaluateAlarm(s, 2.0)); // граница включительно — норма
        }

        [Fact]
        public void EvaluateAlarm_HighViolation_ReturnsPlus1()
        {
            var s = Sensor(double.NaN, 8.0);
            Assert.Equal(1, SceneObject.EvaluateAlarm(s, 8.001));
            Assert.Equal(1, SceneObject.EvaluateAlarm(s, 100.0));
            Assert.Equal(0, SceneObject.EvaluateAlarm(s, 8.0));
        }

        [Fact]
        public void EvaluateAlarm_BothBoundaries()
        {
            var s = Sensor(2.0, 8.0);
            Assert.Equal(-1, SceneObject.EvaluateAlarm(s, 1.0));
            Assert.Equal(0, SceneObject.EvaluateAlarm(s, 5.0));
            Assert.Equal(1, SceneObject.EvaluateAlarm(s, 9.0));
        }

        [Fact]
        public void EvaluateAlarm_NullSensor_IsSafe()
        {
            Assert.Equal(0, SceneObject.EvaluateAlarm(null, 5.0));
        }
    }
}
// ==============================================================================

#endif // TESTS



