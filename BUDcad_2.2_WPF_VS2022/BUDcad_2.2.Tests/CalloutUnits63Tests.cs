
using Xunit;
using TechScheme;

namespace TechScheme.Tests
{
    // ==============================================================================
    // ПАКЕТ 63, Блок 4.5 — КОНТРОЛЬНАЯ ТОЧКА нм³/ч (Дима 9г, этап 5):
    // норма проекта — ГОСТ 2939-63: 20 °C (293.15 K), 101325 Па. Закон (4.2):
    // нм³/ч = Q_факт·(P_абс/P_н)·(T_н/T), P_н = 1.01325 бар, T_н = 293.15 K.
    // Узловое P сети — ИЗБЫТОЧНОЕ (базис 62: физика движка конвертирует +1.01325;
    // замер «движок 2.597 при P_изб 3 бар») — выноска конвертирует P_узла + 1.01325.
    // Контрольные точки:
    //   (1) P_абс = P_н, T = T_н → нм³/ч == м³/ч (тождество нормальных условий);
    //   (2) P_узла = 0 изб (P_абс = 1.01325), T = 20 °C → нм³/ч == м³/ч;
    //   (3) числовой пример закона: q=1 м³/с, P_абс=3 бар, T=100 °C → 8369.4 нм³/ч.
    // ==============================================================================
    public class CalloutUnits63Tests
    {
        [Fact]
        public void NormalM3h_IdentityAtNormalConditions()
        {
            // (1) нормальные условия ГОСТ 2939-63: P=1.01325 абс, T=20 °C
            double q = 0.5; // м³/с
            double nm = DisplaySettings.ToNormalM3h(q, 1.01325, 20.0);
            Assert.Equal(q * 3600.0, nm, 9); // нм³/ч == м³/ч — ТОЖДЕСТВО
        }

        [Fact]
        public void NormalM3h_GaugeZeroNode_IsNormalConditions()
        {
            // (2) узловое P = 0 изб → P_абс = 1.01325; T = 20 °C → тождество (выноска: pAbs = P_узла + 1.01325)
            double pNodeGauge = 0.0;
            double pAbs = pNodeGauge + 1.01325;
            double q = 0.123;
            double nm = DisplaySettings.ToNormalM3h(q, pAbs, 20.0);
            Assert.Equal(q * 3600.0, nm, 9);
        }

        [Fact]
        public void NormalM3h_LawNumericExample()
        {
            // (3) закон 4.2: q·3600·(P_абс/1.01325)·(293.15/(T+273.15))
            double q = 1.0;                    // м³/с
            double pAbs = 3.0;                  // бар абс
            double tC = 100.0;                  // °C
            double expected = 3600.0 * (3.0 / 1.01325) * (293.15 / 373.15);
            double nm = DisplaySettings.ToNormalM3h(q, pAbs, tC);
            Assert.Equal(expected, nm, 6);
            // порядок: ~8369 нм³/ч — давление сжимает, температура расширяет
            Assert.True(nm > 8000.0 && nm < 8700.0, $"нм³={nm:0.#} вне ожидаемого порядка");
        }
    }
}

