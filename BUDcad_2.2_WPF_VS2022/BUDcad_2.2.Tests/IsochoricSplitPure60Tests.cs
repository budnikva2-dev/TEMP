
// BUDcad 2.3-60 Блок 3.3: ЮНИТ-ТЕСТЫ чистой функции IsochoricSplitPure60 (без сцены).
// Инвариант вместимости (3.2): vL+vW ≤ V; избыток молей → Spill, в N не остаётся.
// Случаи (ПАКЕТ 60 §3.3): Nwater→0; V_gas→0 (жёсткий предел, P от сети); переполнение
// (vL+vW > V → spill, не масса); T 0..150 (ρ_ж(T), не ρ при 25 °C); нулевой инерт (P=pIso).
using System;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class IsochoricSplitPure60Tests
    {
        private static int IW()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            return ComponentLibrary.Items.FindIndex(c => string.Equals((c.Name ?? "").Trim(), "Вода", StringComparison.OrdinalIgnoreCase));
        }

        // (1) Nwater→0: vWiso == Nwater·M/ρ_ж(T); инвариант vW ≤ V; спилла нет.
        [Fact]
        public void Pure60_WaterHalf_InvariantAndVolume()
        {
            int iw = IW();
            Assert.True(iw >= 0, "компонент «Вода» не найден");
            int maxC = ComponentLibrary.MaxComponents;
            double rho25 = ComponentLibrary.Items[iw].LiquidDensity(25.0);
            double mw = ComponentLibrary.Items[iw].MolarMass;
            var N = new double[maxC];
            N[iw] = 0.5 * 1.0 * rho25 / mw; // половина объёма V=1 м³, кмоль
            var r = TemperaturePropagator.IsochoricSplitPure60(N, 25.0, 1.0, 1.0);
            Assert.True(r.vW > 1e-9, "слой воды исчез");
            Assert.True(Math.Abs(r.vW - N[iw] * mw / rho25) < 1e-4, $"vW != N·M/ρ (допуск 1e-4 — равновесный пар подушки): {r.vW:0.######} vs {N[iw] * mw / rho25:0.######}");
            Assert.True(r.vL + r.vW <= 1.0 + 1e-9, $"инвариант vL+vW ≤ V нарушен: {r.vL + r.vW:0.######}");
            Assert.True(r.Spill.Sum() < 1e-12, $"спилл при полупустом баке: {r.Spill.Sum():0.####e0}");
        }

        // (2) V_gas→0: N ровно на вместимость — жёсткий предел, P подушки = P сети (pGuess).
        [Fact]
        public void Pure60_LiquidLimit_PFromNetwork()
        {
            int iw = IW();
            int maxC = ComponentLibrary.MaxComponents;
            double rho25 = ComponentLibrary.Items[iw].LiquidDensity(25.0);
            double mw = ComponentLibrary.Items[iw].MolarMass;
            var N = new double[maxC];
            N[iw] = 1.0 * rho25 / mw; // ровно V=1 м³ воды, кмоль
            var r = TemperaturePropagator.IsochoricSplitPure60(N, 25.0, 1.0, 2.5);
            Assert.True(r.vL + r.vW <= 1.0 + 1e-6, $"инвариант нарушен: vL+vW={r.vL + r.vW:0.######}");
            Assert.True(r.vG < 1e-6, $"V_gas не нулевой при заполненном баке (допуск 1e-6 — равновесный пар): {r.vG:0.###e0}");
            Assert.True(Math.Abs(r.pPad - 2.5) < 1e-9, $"liquid-limit: pPad != P сети (pGuess): {r.pPad:0.######} vs 2.5");
        }

        // (3) Переполнение: избыток уходит СПИЛЛОМ (моли), не остаётся массой; закон сохранения молей.
        [Fact]
        public void Pure60_Overflow_SpillNotMass()
        {
            int iw = IW();
            int maxC = ComponentLibrary.MaxComponents;
            double rho25 = ComponentLibrary.Items[iw].LiquidDensity(25.0);
            double mw = ComponentLibrary.Items[iw].MolarMass;
            var N = new double[maxC];
            N[iw] = 1.05 * 1.0 * rho25 / mw; // 5 % сверх вместимости
            var r = TemperaturePropagator.IsochoricSplitPure60(N, 25.0, 1.0, 1.0);
            Assert.True(r.vL + r.vW <= 1.0 + 1e-9, $"инвариант vL+vW ≤ V нарушен при переполнении: {r.vL + r.vW:0.######}");
            Assert.True(r.Spill.Sum() > 1e-9, "спилл не вернулся при переполнении");
            Assert.True(r.SpillV > 1e-9, "объём спилла не возвращён");
            // закон сохранения молей: фазы + спилл == N (пар мал, допуски на флэш-равновесие)
            double nSum = r.nL + r.nW + r.nG + r.Spill.Sum();
            Assert.True(Math.Abs(nSum - N.Sum()) < 1e-6, $"моли не сохраняются: {nSum:0.######e0} vs {N.Sum():0.######e0}");
            // масса жидкости ≤ ρ·V (инвариант S1-типа), избыток — в спилле, не в массе
            Assert.True(r.nW * mw <= rho25 * 1.0 + 1e-6, $"масса сверх вместимости: {r.nW * mw:0.##} > {rho25:0.##}");
        }

        // (4) T от 0 до 150 °C: объём слоя = N·M/ρ_ж(T) — плотность от Т, не константа 25 °C.
        [Fact]
        public void Pure60_TemperatureDependentRho()
        {
            int iw = IW();
            int maxC = ComponentLibrary.MaxComponents;
            double mw = ComponentLibrary.Items[iw].MolarMass;
            foreach (double tC in new[] { 0.0, 25.0, 80.0, 150.0 })
            {
                double rhoT = ComponentLibrary.Items[iw].LiquidDensity(tC);
                var N = new double[maxC];
                N[iw] = 0.5 * 1.0 * ComponentLibrary.Items[iw].LiquidDensity(25.0) / mw; // фикс. масса
                var r = TemperaturePropagator.IsochoricSplitPure60(N, tC, 1.0, 1.0);
                double vWexpect = N[iw] * mw / rhoT;
                Assert.True(Math.Abs(r.vW - vWexpect) < 5e-3 * Math.Max(1.0, vWexpect), // допуск: пар по Psat(T) (при 150 °C существенен)
                    $"T={tC}: vW={r.vW:0.######} != N·M/ρ(T)={vWexpect:0.######} (ρ(T) не используется?)");
                Assert.True(r.vL + r.vW <= 1.0 + 1e-9, $"T={tC}: инвариант нарушен: {r.vL + r.vW:0.######}");
            }
        }

        // (5) Нулевой инерт: nVir=0 → pPad = pIso (насыщение), выдуманного газа нет.
        [Fact]
        public void Pure60_ZeroInert_PadAtSaturation()
        {
            int iw = IW();
            int maxC = ComponentLibrary.MaxComponents;
            double rho25 = ComponentLibrary.Items[iw].LiquidDensity(25.0);
            double mw = ComponentLibrary.Items[iw].MolarMass;
            var N = new double[maxC];
            N[iw] = 0.5 * 1.0 * rho25 / mw;
            var r = TemperaturePropagator.IsochoricSplitPure60(N, 25.0, 1.0, 1.0, 0.0, -1.0, -1.0, 0.0); // nVir=0 явно
            double psatBar = ComponentLibrary.Items[iw].SaturationPressure(25.0, out _, out _) * 10.0; // МПа→бар
            Assert.True(Math.Abs(r.pPad - r.pIso) < 1e-6, $"pPad != pIso при nVir=0: {r.pPad:0.######} vs {r.pIso:0.######}");
            Assert.True(Math.Abs(r.pIso - psatBar) < 0.05, $"pIso не равновесное: {r.pIso:0.######} vs Psat={psatBar:0.######}");
        }
    }
}

