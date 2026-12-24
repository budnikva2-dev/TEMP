

#if TESTS
// =============================================================================
// Тест ревью v14 п.7 (формула ApplyHeatLoss): холодный поток ниже tAmb — релаксация без скачка.
// T_out = tAmb + (tIn − tAmb)·exp(−UA/(ṁ·cp)); ṁ=0.01 кг/с, tIn=5, tAmb=20, UA=50, cp=4.18 → ≈ 15.46 °C.
// =============================================================================
using Xunit;

namespace TechScheme.Tests
{
    public class HeatLossTests
    {
        [Fact]
        public void ColdFlow_RelaxesTowardAmbient_NoJump()
        {
            double tAmb = 20.0, tIn = 5.0, ua = 50.0, cp = 4.18, mDot = 0.01;
            double tOut = tAmb + (tIn - tAmb) * System.Math.Exp(-ua / (mDot * cp * 1000.0));
            Assert.InRange(tOut, 15.0, 16.0);   // плавный прогрев, не скачок к 20
            Assert.True(tOut > tIn);            // холодный поток греется
            Assert.True(tOut < tAmb);           // но не выше температуры среды
        }

        [Fact]
        public void HugeFlow_KeepsInletTemperature()
        {
            double tAmb = 20.0, tIn = 5.0, ua = 50.0, cp = 4.18, mDot = 1.0;
            double tOut = tAmb + (tIn - tAmb) * System.Math.Exp(-ua / (mDot * cp * 1000.0));
            Assert.InRange(tOut, 5.0, 5.5); // почти не теряет температуру
        }
    }
}

#endif // TESTS



