

#if TESTS
using System;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class R58KernelV2Tests
    {
        [Fact]
        public void Factory_V2_Resolves_OptIn()
        {
            Assert.Equal("V1", KernelFactory.Create(null).Name);   // дефолт V1 не меняется
            Assert.Equal("V2", KernelFactory.Create("V2").Name);
        }

        [Fact]
        public void Bdf_Determinism_TwoRuns_ByteIdentical()
        {
            double[] Run()
            {
                var rhs = new HybRhsKit.DecayRhs(1e6); // аудиторски: new обязателен (DecayRhs — класс)
                var integ = new BdfIntegrator(rhs, new HybOptions { TickLockedMode = true });
                integ.Initialize(0.0, new[] { 1.0 }, 1.0);
                Assert.True(integ.IntegrateTo(1.0));
                return (double[])integ.Y.Clone();
            }
            var a = Run(); var b = Run();
            for (int i = 0; i < a.Length; i++) Assert.Equal(a[i], b[i]);
        }

        [Fact]
        public void SparseLuSolver_MatchesDense_OnSmallSystem()
        {
            var A = new[] { new[] { 4.0, 1.0 }, new[] { 1.0, 3.0 } };
            var b = new[] { 1.0, 2.0 };
            var x = new SparseLuSolver().Solve(A, b, 2);
            Assert.NotNull(x);
            Assert.InRange(x[0], 0.0909, 0.0910);
            Assert.InRange(x[1], 0.6363, 0.6364);
        }

        [Fact]
        public void ConservationLedger_Closure_ZeroOnTransfer()
        {
            var led = new ConservationLedger();
            led.Register("water", 100.0);
            led.Flux("water", 10.0);
            led.Update("water", 110.0);
            led.EventTransfer("water", 0.0, "перенос ΔM=0");
            Assert.True(led.Check(1e-9, out _));
        }
    }
}
#endif



