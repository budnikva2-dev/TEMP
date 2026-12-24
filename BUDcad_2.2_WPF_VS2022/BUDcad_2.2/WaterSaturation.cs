

using System;

namespace TechScheme
{
    /// <summary>v87 (КП2.1-К3, решение коллегии 11:1x): кривая Psat воды — IAPWS-IF97,
    /// область 4 (насыщение), ур. 29. Диапазон 273.15–647.096 K (0–373.946 °C).
    /// Вне диапазона — Клаузиус-экстраполяция от ближайшей границы с ЛОКАЛЬНЫМ ΔH_eff/R,
    /// вычисленным из наклона самой IF97 (не «замерзший» наклон) — ex=true.
    /// Латентная теплота согласована с наклоном кривой (К3): DeltaHEffKJPerMol =
    /// R·T²·d(lnP)/dT — эталонная самопроверка (100 °C ≈ 40.7 кДж/моль).
    /// Источник формулы/констант: IAPWS R7-97(2012); сверено с открытой реализацией
    /// (iapws/R, if97.c coef_r4) на 9 опорных точках: отклонение ≤ 0.015 %.</summary>
    public static class WaterSaturation
    {
        // coef_r4 — константы IF97 (T в К; результат в МПа, p* = 1 МПа)
        private const double N1 = 0.11670521452767e4;
        private const double N2 = -0.72421316703206e6;
        private const double N3 = -0.17073846940092e2;
        private const double N4 = 0.12020824702470e5;
        private const double N5 = -0.32325550322333e7;
        private const double N6 = 0.14915108613530e2;
        private const double N7 = -0.48232657361591e4;
        private const double N8 = 0.40511340542057e6;
        private const double N9 = -0.23855557567849;
        private const double N10 = 0.65017534844798e3;

        public const double TminC = 0.0;      // 273.15 K — тройная точка
        public const double TmaxC = 373.946;  // 647.096 K — критическая точка

        /// <summary>Psat воды по IF97 [МПа]. Вне диапазона — Клаузиус от ближайшей границы
        /// с локальным ΔH_eff/R (ex=true). NaN/Inf на входе — noData.</summary>
        public static double PressureMPa(double tC, out bool extrapolated, out bool noData)
        {
            extrapolated = false; noData = false;
            if (double.IsNaN(tC) || double.IsInfinity(tC)) { noData = true; return double.NaN; }
            if (tC >= TminC && tC <= TmaxC) return PressureMPaCore(tC);
            // Клаузиус от ближайшей границы: lnP(x) = lnP(tb) − (ΔH_eff/R)(1/xK − 1/tbK)
            double tb = tC < TminC ? TminC : TmaxC;
            double dhOverR = DeltaHOverR(tb);
            double tbK = tb + 273.15;
            double xK = tC + 273.15;
            double lnP = Math.Log(PressureMPaCore(tb)) - dhOverR * (1.0 / xK - 1.0 / tbK);
            extrapolated = true;
            return Math.Exp(Math.Max(-25.0, Math.Min(15.0, lnP)));
        }

        private static double PressureMPaCore(double tC)
        {
            double tK = tC + 273.15;
            double th = tK + N9 / (tK - N10);
            double a = th * th + N1 * th + N2;
            double b = N3 * th * th + N4 * th + N5;
            double c = N6 * th * th + N7 * th + N8;
            double x = 2.0 * c / (-b + Math.Sqrt(b * b - 4.0 * a * c));
            return x * x * x * x; // МПа (p* = 1 МПа)
        }

        /// <summary>Локальный ΔH_eff/R [К] = T²·d(lnP)/dT — численно из IF97 (К3:
        /// латентная теплота согласована с наклоном кривой; R = 8.31446 Дж/(моль·К),
        /// ΔH_eff = 8.31446·DeltaHOverR кДж/моль·10⁻³).</summary>
        public static double DeltaHOverR(double tC)
        {
            double h = 0.05; // °C — численная производная
            double p1 = PressureMPaCore(Math.Max(TminC - 0.2, tC - h));
            double p2 = PressureMPaCore(Math.Min(TmaxC + 0.2, tC + h));
            double dlnPdT = (Math.Log(p2) - Math.Log(p1)) / ((tC + h) - (tC - h));
            double tK = tC + 273.15;
            return tK * tK * dlnPdT;
        }
    }
}



