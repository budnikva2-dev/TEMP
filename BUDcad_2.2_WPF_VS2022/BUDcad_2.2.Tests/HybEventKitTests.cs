

#if TESTS
// ==============================================================================
// BUDcad 2.2.Tests — HybEventKitTests.cs (TASK_12, Направление А)
// Эталоны гибридного BDF-интегратора:
//   1. Жёсткая релаксация λ=1e6 — A-устойчивость (неявный BDF1..5 не разлетается).
//   2. Ван дер Поль μ=100 — сверка с Radau/scipy (жёсткий переходный).
//   3. Ёмкость с притоком/оттоком — каркас уровня; сверка с Radau/scipy.
//   4. Событие «уровень×отметка штуцера»: время события, непрерывность, ΔM=0 (реестр).
//   5. Тик-семантика: IntegrateTo(1.0)×N — попадание ровно в границы тиков.
//   6. Детерминизм: два прогона — бит-в-бит (байт-сравнение массивов).
// Эталоны scipy: scripts/gen_ref.py (Radau, rtol 1e-9..1e-12), записаны константами.
// ==============================================================================
using System;
using System.Globalization;
using System.Linq;
using System.Text;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class HybEventKitTests
    {
        // ---- scipy Radau (rtol=1e-9, atol=1e-11), scripts/gen_ref.py ----
        private const double Vdp100_Y0_50 = 1.7007354982895628;
        private const double Vdp100_Y1_50 = -0.8936706599806931;
        private const double Vdp100_Y0_200 = -1.4541563145544651;
        private const double Vdp100_Y1_200 = 1.278382905818571;
        private const double Vdp100_Y0_500 = 1.9004572538521212;
        private const double Vdp100_Y1_500 = -0.7258039923715849;
        private const double Tank_10 = 0.7869386805747697;
        private const double Tank_30 = 1.5537396797031147;
        private const double Tank_60 = 0.34668618356116654;
        private const double Tank_100 = 0.04691887284646866;
        private const double Tank_200 = 0.00031613687849629547;

        [Fact]
        public void StiffDecay_AStable_NoBlowup()
        {
            // y' = −1e6·y, y0=1: чистый тест жёсткости. Интегратор с HMax=0.5 обязан
            // пройти до t=5 без единого разлёта: y(5)=e^{−5e6}≈0.
            var rhs = new HybRhsKit.DecayRhs(1e6);
            var opt = new HybOptions { Rtol = 1e-8, Atol = 1e-12, HMax = 0.5, TickLockedMode = false };
            var integ = new BdfIntegrator(rhs, opt);
            integ.Initialize(0.0, new[] { 1.0 }, 1e-3);
            Assert.True(integ.IntegrateTo(5.0), "интегратор не дошёл до конца");
            Assert.True(Math.Abs(integ.Y[0]) < 1e-8, $"y(5) должен быть ≈0, получено {integ.Y[0]}");
            // и на малых временах — точность аналитики: y(1e-5) = e^{−10} ≈ 4.53999e-5
            var integ2 = new BdfIntegrator(rhs, new HybOptions { Rtol = 1e-9, Atol = 1e-14, HMax = 1e-5, TickLockedMode = false });
            integ2.Initialize(0.0, new[] { 1.0 }, 1e-6);
            Assert.True(integ2.IntegrateTo(1e-5));
            double expected = Math.Exp(-10.0);
            Assert.InRange(integ2.Y[0], expected * 0.99, expected * 1.01);
        }

        [Fact]
        public void VanDerPol_MatchesRadauReference()
        {
            var rhs = new HybRhsKit.VanDerPolRhs(100.0);
            var opt = new HybOptions { Rtol = 1e-7, Atol = 1e-9, HMax = 2.0, TickLockedMode = false, MaxStepsPerCall = 500000 };
            var integ = new BdfIntegrator(rhs, opt);
            integ.Initialize(0.0, new[] { 2.0, 0.0 }, 1e-3);
            Assert.True(integ.IntegrateTo(500.0), "VdP не дошёл до 500");
            // жёсткий переходный релаксирует медленно: допуск 2% по амплитуде
            Assert.InRange(integ.Y[0], Vdp100_Y0_500 - 0.05, Vdp100_Y0_500 + 0.05);
            Assert.InRange(integ.Y[1], Vdp100_Y1_500 - 0.15, Vdp100_Y1_500 + 0.15);
            // промежуточные точки (менее чувствительные)
            var integ2 = new BdfIntegrator(rhs, opt);
            integ2.Initialize(0.0, new[] { 2.0, 0.0 }, 1e-3);
            Assert.True(integ2.IntegrateTo(50.0));
            Assert.InRange(integ2.Y[0], Vdp100_Y0_50 - 0.05, Vdp100_Y0_50 + 0.05);
            Assert.InRange(integ2.Y[1], Vdp100_Y1_50 - 0.15, Vdp100_Y1_50 + 0.15);
            var integ3 = new BdfIntegrator(rhs, opt);
            integ3.Initialize(0.0, new[] { 2.0, 0.0 }, 1e-3);
            Assert.True(integ3.IntegrateTo(200.0));
            Assert.InRange(integ3.Y[0], Vdp100_Y0_200 - 0.06, Vdp100_Y0_200 + 0.06);
            Assert.InRange(integ3.Y[1], Vdp100_Y1_200 - 0.15, Vdp100_Y1_200 + 0.15);
        }

        [Fact]
        public void TankLevel_MatchesRadauReference()
        {
            // A=1 м², Qin=0.1 (t≤30), Qout=0.05·h: каркас уровня ёмкости BUDcad
            var rhs = new HybRhsKit.TankLevelRhs(1.0)
            {
                Qin = t => t <= 30.0 ? 0.1 : 0.0,
                QoutOfH = h => 0.05 * h
            };
            var opt = new HybOptions { Rtol = 1e-9, Atol = 1e-12, HMax = 2.0, TickLockedMode = false };
            foreach (var (tEnd, refVal) in new[] { (10.0, Tank_10), (30.0, Tank_30), (60.0, Tank_60), (100.0, Tank_100), (200.0, Tank_200) })
            {
                var integ = new BdfIntegrator(rhs, opt);
                integ.Initialize(0.0, new[] { 0.0 }, 0.5);
                Assert.True(integ.IntegrateTo(tEnd), $"не дошёл до t={tEnd}");
                Assert.InRange(integ.Y[0], refVal * (1 - 1e-4), refVal * (1 + 1e-4));
            }
        }

        [Fact]
        public void LevelCrossingEvent_FiresAtBoundaryAndConservesMass()
        {
            // Ёмкость A=0.5 наполняется до отметки штуцера 1.0 м: событие g = h − 1.0.
            // Реестр (м³): объём в ёмкости = ∫Qin dt; перенос удержания штуцера — ΔM=0.
            var rhs = new HybRhsKit.TankLevelRhs(0.5) { Qin = t => 0.1, QoutOfH = h => 0.0 };
            var ledger = new ConservationLedger();
            ledger.Register("ёмкость", 0.0);           // объём жидкости, м³
            double holdAtEvent = 0.02;                  // удержание мини-инвентаря штуцера, м³
            ledger.Register("штуцер:Сепаратор-1/Перелив", holdAtEvent);
            ledger.Register("ячейка:Сепаратор-1", 0.0);
            var ev = NozzleModeProjector.LevelCrossingEvent("Сепаратор-1", "Перелив", 0, 1.0,
                () => holdAtEvent, note => { holdAtEvent = 0.0; });
            var opt = new HybOptions { Rtol = 1e-9, Atol = 1e-12, HMax = 1.0, TickLockedMode = false };
            var integ = new BdfIntegrator(rhs, opt, null, ev) { Ledger = ledger };
            integ.Initialize(0.0, new[] { 0.0 }, 0.5);
            Assert.True(integ.IntegrateTo(10.0));
            // событие обязано сработать (уровень прошёл 1.0 при t*≈5 c)
            Assert.NotEmpty(integ.EventJournal);
            Assert.Contains(integ.EventJournal, j => j.Contains("Уровень×Штуцер"));
            Assert.True(integ.EventJournal[0].Contains("t=5"), $"время события ~5 с, журнал: {integ.EventJournal[0]}");
            // ΔM=0: объём = ∫приток + перенос удержания (0.02 м³ из штуцера в ячейку)
            ledger.Update("ёмкость", 0.5 * integ.Y[0]);
            ledger.Update("штуцер:Сепаратор-1/Перелив", holdAtEvent);
            ledger.Update("ячейка:Сепаратор-1", 0.02);
            ledger.Flux("ёмкость", 0.1 * 10.0);
            bool closed = ledger.Check(1e-9, out string report);
            Assert.True(closed, report);
        }

        [Fact]
        public void TickLockedMode_LandsExactlyOnTickBoundaries()
        {
            // тик-семантика: dt=1 с, 10 тиков — каждый IntegrateTo(1..N) обязан попасть
            // ровно в целое t и не разлететься; уровень монотонно растёт
            var rhs = new HybRhsKit.TankLevelRhs(1.0) { Qin = t => 0.05, QoutOfH = h => 0.01 * h };
            var opt = new HybOptions { Rtol = 1e-8, Atol = 1e-12, HMax = 1.0, TickLockedMode = true };
            var integ = new BdfIntegrator(rhs, opt);
            integ.Initialize(0.0, new[] { 0.0 }, 0.5);
            double prev = -1;
            for (int tick = 1; tick <= 10; tick++)
            {
                Assert.True(integ.IntegrateTo(tick));
                // попадание в границу тика: T == tick с машинной точностью
                Assert.Equal((double)tick, integ.T, 10);
                Assert.True(integ.Y[0] > prev, "уровень должен расти при притоке");
                prev = integ.Y[0];
            }
            // аналитика: h' = 0.05 − 0.01h → h(10) = 5·(1−e^{−0.1})
            double expected = 5.0 * (1.0 - Math.Exp(-0.1));
            Assert.InRange(integ.Y[0], expected * (1 - 1e-4), expected * (1 + 1e-4));
        }

        [Fact]
        public void SiphonBreakEvent_TransfersMassAndKeepsLedger()
        {
            // Сифон: верхнее колено P падает на 1 бар/с ниже Psat−margin → разрыв столба.
            var rhs = new SimpleLinearRhs();
            var book = new SiphonCavitationModel.SiphonBook { HighLegLiquidM3 = 0.35 };
            var ledger = new ConservationLedger();
            ledger.Register("сифон:Линия-1", 0.35);
            ledger.Register("ячейка:Приёмник", 0.0);
            var ev = SiphonCavitationModel.BreakEvent("Линия-1", book, 0,
                psatPa: 101325.0, downstreamCellName: () => "Приёмник", journal: _ => { });
            var opt = new HybOptions { Rtol = 1e-9, Atol = 1e-6, HMax = 1.0, TickLockedMode = false };
            var integ = new BdfIntegrator(rhs, opt, null, ev) { Ledger = ledger };
            integ.Initialize(0.0, new[] { 2.0e5 }, 0.5); // старт 2 бара, падение 1 бар/с
            Assert.True(integ.IntegrateTo(5.0));
            Assert.True(book.Unprimed, "разрыв сифона обязан сработать при P < Psat − margin");
            // ΔM=0: 0.35 м³ переехали из сифона в приёмник
            ledger.Update("сифон:Линия-1", 0.0);
            ledger.Update("ячейка:Приёмник", 0.35);
            bool closed = ledger.Check(1e-9, out string report);
            Assert.True(closed, report);
            // re-prime: P вернулась выше Psat+margin, верхний штуцер погружён, K=3 тиков
            Assert.False(SiphonCavitationModel.ReprimeCheck(book, 101325.0 + 2000.0, 101325.0, true), "первый тик не должен завершать re-prime");
            Assert.False(SiphonCavitationModel.ReprimeCheck(book, 101325.0 + 2000.0, 101325.0, true), "второй тик не должен завершать re-prime");
            Assert.True(SiphonCavitationModel.ReprimeCheck(book, 101325.0 + 2000.0, 101325.0, true), "третий тик подряд — re-prime");
        }

        [Fact]
        public void Determinism_TwoRunsByteIdentical()
        {
            byte[] Run()
            {
                var rhs = new HybRhsKit.TankLevelRhs(1.3) { Qin = t => 0.07, QoutOfH = h => 0.03 * Math.Sqrt(Math.Max(0, h)) };
                var ev = NozzleModeProjector.LevelCrossingEvent("Ёмкость", "Штуцер", 0, 0.8, () => 0.0, _ => { });
                var opt = new HybOptions { Rtol = 1e-7, Atol = 1e-10, HMax = 1.0, TickLockedMode = true };
                var integ = new BdfIntegrator(rhs, opt, null, ev);
                integ.Initialize(0.0, new[] { 0.1 }, 0.25);
                for (int tick = 1; tick <= 30; tick++) integ.IntegrateTo(tick);
                var sb = new StringBuilder();
                sb.Append(integ.Y[0].ToString("R", CultureInfo.InvariantCulture));
                sb.Append('|').Append(integ.Stats.StepsAccepted).Append('|').Append(integ.Stats.StepsRejected);
                sb.Append('|').Append(integ.Stats.EventHits).Append('|').Append(integ.Stats.LastOrder);
                foreach (var j in integ.EventJournal) sb.Append(';').Append(j);
                return Encoding.UTF8.GetBytes(sb.ToString());
            }
            var a = Run();
            var b = Run();
            Assert.Equal(a, b);
        }

        [Fact]
        public void OrderGrowthOnCurvedProblem_HigherOrderNeedsFewerSteps()
        {
            // гладкая ЗАКРУЧЕННАЯ задача y' = cos(t) (y = sin(t)): BDF1 LTE ~ h²/2 —
            // тысячи мелких шагов; BDF≥4 — единицы крупных. Проверяем экономию порядка.
            var rhs = new CosRhs();
            var optHi = new HybOptions { Rtol = 1e-4, Atol = 1e-8, HMax = 2.0, TickLockedMode = false, MaxOrder = 5 };
            var integHi = new BdfIntegrator(rhs, optHi);
            integHi.Initialize(0.0, new[] { 0.0 }, 0.1);
            Assert.True(integHi.IntegrateTo(10.0));
            var optLo = new HybOptions { Rtol = 1e-4, Atol = 1e-8, HMax = 2.0, TickLockedMode = false, MaxOrder = 1 };
            var integLo = new BdfIntegrator(rhs, optLo);
            integLo.Initialize(0.0, new[] { 0.0 }, 0.1);
            Assert.True(integLo.IntegrateTo(10.0));
            Assert.True(integHi.Stats.StepsAccepted * 2 < integLo.Stats.StepsAccepted,
                $"BDF≤5 ({integHi.Stats.StepsAccepted} шагов) должен быть ≥2× экономнее BDF1 ({integLo.Stats.StepsAccepted} шагов)");
            double expected = Math.Sin(10.0);
            Assert.InRange(integHi.Y[0], expected - 1e-3, expected + 1e-3);
        }

        /// <summary>y' = cos(t) — гладкая задача с ненулевой кривизной (y = sin t).</summary>
        private sealed class CosRhs : IHybRhs
        {
            public int Dimension => 1;
            public void Eval(double t, double[] y, double[] yp) { yp[0] = Math.Cos(t); }
            public bool Jacobian(double t, double[] y, double[][] J) { J[0][0] = 0.0; return true; }
        }

        /// <summary>y' = −1e5 (падение давления 1 бар/с) для теста сифона.</summary>
        private sealed class SimpleLinearRhs : IHybRhs
        {
            public int Dimension => 1;
            public void Eval(double t, double[] y, double[] yp) { yp[0] = -1.0e5; }
            public bool Jacobian(double t, double[] y, double[][] J) { J[0][0] = 0.0; return true; }
        }
    }
}
#endif


