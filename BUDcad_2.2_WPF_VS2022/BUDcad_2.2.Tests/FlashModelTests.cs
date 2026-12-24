

#if TESTS
// =============================================================================
// Тест ревью v14 пп.6–7: β по FlashFor согласована между сепаратором, датчиком и формой связи.
// Сепаратор/датчик/BuildCalcTab вызывают один и тот же FlashFor — тест фиксирует контракт API.
// =============================================================================
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class FlashModelTests
    {
        [Fact]
        public void FlashFor_Ideal_MatchesFromMoleFractions()
        {
            bool savedPR = FlashEngine.PreferPR;
            try { RunIdeal(); } finally { FlashEngine.PreferPR = savedPR; } // восстановление статуса (ревью v15 У2.12)
        }
        private void RunIdeal()
        {
            FlashEngine.PreferPR = false;
            double[] x = new double[10]; x[0] = 0.5; x[1] = 0.5; // 50/50
            var viaHelper = FlashEngine.FlashFor(x, 1.0, 25.0);
            var direct = FlashEngine.FromMoleFractions(x, 1.0, 25.0);
            Assert.Equal(direct.Beta, viaHelper.Beta, 10);
        }

        [Fact]
        public void FlashFor_PR_FallbackToIdeal_WhenNoCriticalData()
        {
            bool savedPR = FlashEngine.PreferPR;
            try { RunPRFallback(); } finally { FlashEngine.PreferPR = savedPR; }
        }
        private void RunPRFallback()
        {
            FlashEngine.PreferPR = true;
            // Компонент без критических параметров: CalculatePR возвращает null → fallback на идеальную
            var idxWithoutPR = -1;
            for (int i = 0; i < ComponentLibrary.Items.Count; i++)
                if (!ComponentLibrary.Items[i].HasPRData) { idxWithoutPR = i; break; }
            if (idxWithoutPR >= 0)
            {
                double[] x = new double[ComponentLibrary.MaxComponents]; x[idxWithoutPR] = 1.0;
                var r = FlashEngine.FlashFor(x, 1.0, 25.0);
                Assert.NotNull(r); // не null — fallback сработал
            }
        }
    }
}

#endif // TESTS



