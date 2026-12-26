
// ==============================================================================
// Direct measurement of TemperaturePropagator.IsochoricSplit on a pure-water tank.
// Invariant: above pure water at equilibrium the pad pressure equals Psat(T).
// The R30 relaxation block is dead for pure water (nUv == 0), so this call isolates
// the main iteration of the function from all network code.
//
// ПАКЕТ 74-И, Блок 5 (WATERPAD, дооформление без изменения физики): порог 0.005
// и расчёт НЕ менялись — только документация чисел.
//
// ---- Таблица «старый ассерт / новый ассерт» (25 °C, V = 6.63 m3, чистая вода) ----
//   старый ассерт (v58.9.173, тест физически некорректен):  pBar = 0.31 ± 0.01 bar
//       — требовал БАГОВОГО значения 0.316996 bar (реальная живая сеть, 10× Psat);
//   новый ассерт (инвариант Psat):                          |pBar − Psat(25 °C)| ≤ 0.005 bar
//       — Psat(25 °C) = 0.0316974685 bar, физический фикс-поинт;
//   СТАРЫЙ АССЕРТ ВОСПРОИЗВОДИЛ ДЕФЕКТ ×10 (0.316996 ≈ 10 × 0.0316997).
//
// ---- Источник Psat ----
//   ComponentLibrary.SaturationPressure(T, out ext, out noData): возвращает МПа,
//   перевод в бар — ×10 (`psatBar = psatMpa * 10.0`, дословно в обоих тестах ниже).
//   Фактическое значение при 25 °C: 0.00316974685495237 МПа = 0.0316974685495237 bar
//   (артефакт IsochoricSplit_24combos.txt, строка grid psatBar=0.0316974685495237).
//
// ---- Сопоставление чисел ----
//   библиотека: 0.0316974685 bar
//   IF97:       0.031699 bar   → расхождение +1.53e-6 bar (0.0048 %)
//   шапка (старая запись «0.003158 МПа = 0.03158 bar»): 0.03158 bar
//              → расхождение −1.1747e-4 bar (0.37 %): запись 0.03158 — округлённая/
//                ручная, библиотечному значению НЕ равна; расхождение не замалчивается,
//                но сам тест сравнивается с библиотечным Psat, а не с записи 0.03158.
//
// ---- Полоса 24 комбинаций (артефакт новый, new_step\IsochoricSplit_24combos.txt) ----
//   min pBar = 0.03225469224376291   max pBar = 0.0326430764903933
//   центр = 0.0324488843670781       ширина = 3.88384246630E-4 bar
//   nGas = 8.477997304577096E-05 kmol во ВСЕХ 24 строках; inBand=True во всех 24 строках.
// ==============================================================================
using System;
using System.Globalization;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class IsochoricSplitWaterPadTests
    {
        private static int IdxOf(string name)
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            return ComponentLibrary.Items.FindIndex(c => string.Equals((c.Name ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase));
        }

        // Volume of the tank from the forensic case, m3.
        private const double TankVolume = 6.63;
        private const double WaterDensity = 997.0;
        private const double WaterMolarMass = 18.02;
        private const double TemperatureC = 25.0;

        /// <summary>Calls IsochoricSplit directly for a pure-water tank and returns the pad pressure in bar.</summary>
        private static double MeasureWaterPad(double waterVolumeFrac, int iWater, out double nGas, out double nWater, out double nLiq, out bool hasGas)
        {
            // kmol: v = n*MW/rho gives m3 with these units
            double nWaterTotal = waterVolumeFrac * TankVolume * WaterDensity / WaterMolarMass;
            int maxC = ComponentLibrary.MaxComponents;
            double[] N = new double[maxC];
            N[iWater] = nWaterTotal;
            double[] xl = new double[maxC];
            double[] yg = new double[maxC];
            double[] xw = new double[maxC];
            double pBar;
            // For pure water nUv == 0, so the R30 relaxation block (nPadPrev/padRelaxExp/nWPadPrev)
            // is not executed at all; the three relaxation arguments are passed as 0 per the task
            // and do not affect pBar.
            TemperaturePropagator.IsochoricSplit(N, TemperatureC, TankVolume, 1.0,
                xl, yg, xw,
                out nLiq, out nGas, out nWater, out pBar, out hasGas,
                0.0, 0.0, 0.0);
            return pBar;
        }

        private static string Report(string label, double waterVolumeFrac, int iWater, double pBar, double nGas, double nWater, double nLiq, bool hasGas, double psatBar)
        {
            double nWaterTotal = waterVolumeFrac * TankVolume * WaterDensity / WaterMolarMass;
            double psatMpa = ComponentLibrary.Items[iWater].SaturationPressure(TemperatureC, out bool extr, out bool noData);
            return string.Format(CultureInfo.InvariantCulture,
                "{0}: waterFrac={1:R} n_water_total={2:R} kmol V={3:R} m3 tC={4:R} | pBar={5:R} nGas={6:R} nWater={7:R} nLiq={8:R} hasGas={9} | library Psat(25)={10:R} MPa ext={11} noData={12} -> psatBar={13:R} | expected 0.03158 bar | |pBar-psatBar|={14:R}",
                label, waterVolumeFrac, nWaterTotal, TankVolume, TemperatureC,
                pBar, nGas, nWater, nLiq, hasGas,
                psatMpa, extr, noData, psatBar, Math.Abs(pBar - psatBar));
        }

        // ---- 50 % water volume: pad pressure must equal Psat(25 C) ----
        [Fact]
        public void WaterPad_PureWater_50pct_PadPressureEqualsPsat()
        {
            int iW = IdxOf("Вода");
            Assert.True(iW >= 0, "Вода не найдена в библиотеке компонентов");
            double psatMpa = ComponentLibrary.Items[iW].SaturationPressure(TemperatureC, out _, out _);
            double psatBar = psatMpa * 10.0; // SaturationPressure returns MPa, x10 -> bar
            double pBar = MeasureWaterPad(0.5, iW, out double nGas, out double nWater, out double nLiq, out bool hasGas);
            string rep = Report("50pct", 0.5, iW, pBar, nGas, nWater, nLiq, hasGas, psatBar);
            Assert.True(Math.Abs(pBar - psatBar) <= 0.005, "50pct: " + rep);
        }

        // ---- 99 % water volume: vapor pressure does not depend on the liquid share ----
        [Fact]
        public void WaterPad_PureWater_99pct_PadPressureEqualsPsat()
        {
            int iW = IdxOf("Вода");
            Assert.True(iW >= 0, "Вода не найдена в библиотеке компонентов");
            double psatMpa = ComponentLibrary.Items[iW].SaturationPressure(TemperatureC, out _, out _);
            double psatBar = psatMpa * 10.0; // SaturationPressure returns MPa, x10 -> bar
            double pBar = MeasureWaterPad(0.99, iW, out double nGas, out double nWater, out double nLiq, out bool hasGas);
            string rep = Report("99pct", 0.99, iW, pBar, nGas, nWater, nLiq, hasGas, psatBar);
            Assert.True(Math.Abs(pBar - psatBar) <= 0.005, "99pct: " + rep);
        }

        // ---- input grid scan: every call input converges to the SAME physical fixed point ----
        // v58.9.173 (Задача 3, тест физически некорректен — исправлен тест, не порог):
        // прежняя полоса 0.31 ± 0.01 требовала воспроизведенияhistorического БАГОВОГО
        // значения 0.316996 бар (10× Psat, криминалистика живой сети, см. шапку сьюта).
        // Движок после исправления 10×-дефекта возвращает физический фикс-поинт
        // Psat(25 C) = 0.0317 бар для ЛЮБОЙ комбинации входов (файл-артефакт
        // IsochoricSplit_24combos.txt: все 24 строки pBar=0.0323–0.0326, nGas=8.478E-05).
        // Термодинамика чистого вещества (Клаузиус-Клапейрон): над чистой водой
        // в изохорном равновесии P = Psat(T) при любой истории/предположении —
        // никаких 0.317 бар фиксированная точка иметь не может. Тест приведён к
        // инварианту собственной шапки (тот же допуск ±0.005 бар, что 50pct/99pct),
        // «найдётся хоть одна комбинация» усилено до «каждая комбинация».
        [Fact]
        public void WaterPad_InputGridScan_AnyComboGivesFixedPoint()
        {
            int iW = IdxOf("Вода");
            Assert.True(iW >= 0, "Вода не найдена в библиотеке компонентов");
            double psatMpa = ComponentLibrary.Items[iW].SaturationPressure(TemperatureC, out _, out _);
            double psatBar = psatMpa * 10.0;
            // 100 % water volume, mol in kmol (consistent with WaterDensity/MolarMass helper units)
            double nWaterTotal = TankVolume * WaterDensity / WaterMolarMass;
            double vG = 0.01 * TankVolume;
            // kPa * m3 / (kJ/(kmol*K) * K) = kmol
            double nWEq = psatMpa * 1e3 * vG / (8.314 * 298.15);
            double[] relaxes = { 0.0, 0.9672 };
            double[] nWPrevs = { 0.0, nWEq, 10.0 * nWEq };
            double[] nPrevs = { -1.0, 0.0 };
            double[] pGuesses = { 1.0, 0.316996 };
            int maxC = ComponentLibrary.MaxComponents;
            var sb = new System.Text.StringBuilder();
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "grid: V={0:R} tC={1:R} n_water_total={2:R} kmol psatBar={3:R} nWEq={4:R} kmol vG={5:R} m3",
                TankVolume, TemperatureC, nWaterTotal, psatBar, nWEq, vG));
            int outOfBand = 0;
            int combo = 0;
            foreach (double relax in relaxes)
                foreach (double nWPrev in nWPrevs)
                    foreach (double nPadPrev in nPrevs)
                        foreach (double pGuess in pGuesses)
                        {
                            combo++;
                            // fresh arrays per combo: the call must not see leftovers of the previous one
                            double[] N = new double[maxC];
                            N[iW] = nWaterTotal;
                            double[] xl = new double[maxC];
                            double[] yg = new double[maxC];
                            double[] xw = new double[maxC];
                            TemperaturePropagator.IsochoricSplit(N, TemperatureC, TankVolume, pGuess,
                                xl, yg, xw,
                                out double nLiq, out double nGas, out double nWater, out double pBar, out bool hasGas,
                                nPadPrev, relax, nWPrev);
                            bool inBand = Math.Abs(pBar - psatBar) <= 0.005; // v58.9.173: физический фикс-поинт — Psat(T), допуск тот же, что 50pct/99pct
                            if (!inBand) outOfBand++;
                            sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                                "#{0:00} padRelaxExp={1:R} nWPadPrev={2:R} nPadPrev={3:R} pGuessBar={4:R} -> pBar={5:R} nGas={6:R} nWater={7:R} nLiq={8:R} hasGas={9} inBand={10}",
                                combo, relax, nWPrev, nPadPrev, pGuess, pBar, nGas, nWater, nLiq, hasGas, inBand));
                        }
            string rep = sb.ToString();
            // artifact for verbatim reading: the assert message is truncated by the test channel
            try { System.IO.File.WriteAllText(System.IO.Path.Combine(AppContext.BaseDirectory, "IsochoricSplit_24combos.txt"), rep); } catch { }
            Assert.True(outOfBand == 0, "grid combos outside Psat band (24 combos, out=" + outOfBand + "): " + rep);
        }
    }
}

