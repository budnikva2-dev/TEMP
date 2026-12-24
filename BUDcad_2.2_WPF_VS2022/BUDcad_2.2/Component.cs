

﻿
// ============================================================================
// BUDcad 2.2 — Component.cs
// Компонент вещества: мол. масса, Tc, Pc, омега, LHV, Cp — данные и расчёт плотности/вязкости.
// ============================================================================
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace TechScheme
{
    public class Component
    {
        public string Name { get; set; } = "Компонент";
        public double P1 { get; set; } = 0.1;
        public double T1 { get; set; } = 30;
        public double P2 { get; set; } = 1.0;
        public double T2 { get; set; } = 100;
        public double P3 { get; set; } = 2.0;
        public double T3 { get; set; } = 180;
        public double Density { get; set; } = 800;
        public double MolarMass { get; set; } = 100;

        /// <summary>v55.19 (реестр п.95): «не конденсируется» — несмешиваемый газ, целиком в
        /// подушку независимо от K. Дефолт по имени задаётся ApplyNonCondensibleFlags;
        /// пользовательский флаг в JSON важнее списка. CH₄ и CO₂ — «псевдо-сухие»:
        /// при глубоком охлаждении/высоком давлении могут конденсироваться (оговорка).</summary>
        public bool IsNonCondensable { get; set; }

        /// <summary>v68 (реестр п.25): уравнение Антуана — OPTIONAL для компонента.
        /// Форма: log10 P[МПа] = A − B/(T[°C] + C). Действует в диапазоне [Tmin; Tmax] (°C);
        /// Tmin == Tmax == 0 — диапазон не ограничен. Константы заполняются в библиотеке
        /// компонентов ИЗ ДОСТОВЕРНЫХ источников (DIPPR/NIST) — дефолт 0/0/0 = механизм
        /// выключен, давление пара считается прежним способом (интерполяция/кламп по точкам).
        /// Решение владельца 03:50 13.11: экстраполяция Клаузиусом вверх по двум точкам
        /// отклонена (ломает тепло-фазный баланс); Антуан — заменяет кламп Psat газов к P3.</summary>
        public double AntoineA { get; set; } = 0;
        public double AntoineB { get; set; } = 0;
        public double AntoineC { get; set; } = 0;
        public double AntoineTmin { get; set; } = 0;
        public double AntoineTmax { get; set; } = 0;

        /// <summary>v85 (КП2.1-В8, решение коллегии 01:1x): ИСТОЧНИК Psat-констант. Пусто —
        /// константы предварительные (точки, не калибровано) → LowConfidence. Планируемая
        /// иерархия: «DIPPR 801» основной, «NIST WebBook» фолбэк, extended Antoine для узких
        /// диапазонов. Заполняется при внесении проверенных констант; гейт непрерывности Psat
        /// (ComponentLibrary.ValidatePsatGate) — ОБЯЗАТЕЛЬНАЯ приёмка: константы, не прошедшие
        /// гейт, не принимаются.</summary>
        public string PsatSource { get; set; } = "";

        /// <summary>v87 (КП2.1-К3): МОДЕЛЬ Psat. «IapwsWater» — вода по IAPWS-IF97 (регион 4),
        /// точная кривая 0–373.946 °C, вне диапазона — Клаузиус от границы (WaterSaturation).
        /// Пусто/Antoine — уравнение Антуана (NIST/DIPPR по мере внесения) с extended вне
        /// диапазона. Антуан-константы воды остаются справочными (гейт их не активирует).</summary>
        public string PsatModel { get; set; } = "";

        /// <summary>v89 (КП2.1-К3, шаг наполнения): константы DIPPR 801 (ур. 101):
        /// ln(P / 1 кПа) = A + B/T + C·lnT + D·T^E, T в К. Активируется при
        /// PsatModel="Dippr801" и DipprA≠0. Диапазон применимости DipprTminC/DipprTmaxC (°C);
        /// оба 0 — «без диапазона» (гейт — только монотонность). Вне диапазона — Клаузиус
        /// от границы с АНАЛИТИЧЕСКИМ ΔH_eff/R = −B + C·T + D·E·T^(E+1) (К3: латентная
        /// теплота согласована с наклоном). Приоритет: IapwsWater → Dippr801 → Антуан → точки.</summary>
        public double DipprA { get; set; } = 0;
        public double DipprB { get; set; } = 0;
        public double DipprC { get; set; } = 0;
        public double DipprD { get; set; } = 0;
        public double DipprE { get; set; } = 0;
        public double DipprTminC { get; set; } = 0;
        public double DipprTmaxC { get; set; } = 0;

        /// <summary>v85 (В8): вещество без источника Psat-данных — low confidence: Psat
        /// недостоверна, вещество не допускается в приёмочные сцены (сцены валидации/приёмки),
        /// расчёт помечает это в PsatConfidenceNote (отчёт/стационар).</summary>
        public bool LowConfidence => string.IsNullOrEmpty(PsatSource);

        // === Физические свойства (вынесены из кода в библиотеку/конфигурацию) ================
        /// <summary>Низшая теплота сгорания, МДж/м³ (0 — не задана, используется фолбэк).</summary>
        public double LhvMJPerM3 { get; set; } = 0;
        /// <summary>Теплоёмкость жидкости при 25 °C, кДж/(кг·К) (0 — корреляция по названию).</summary>
        public double CpLiquid { get; set; } = 0;
        /// <summary>Теплоёмкость пара/газа при 25 °C, кДж/(кг·К) (0 — корреляция по названию).</summary>
        public double CpVapor { get; set; } = 0;

        public double Tc { get; set; } = 0;     
        public double Pc { get; set; } = 0;     
        public double Omega { get; set; } = 0;  
        public bool HasPRData => Tc > 0 && Pc > 0 && Omega > 0;
        // ===================================================================================

        public double LiquidDensity(double tC) { return Math.Max(1.0, Density * (1.0 - 0.0008 * (tC - 20.0))); }
        public double SaturationPressure(double tC, out bool extrapolated) { return SaturationPressure(tC, out extrapolated, out _); }
        public double SaturationPressure(double tC, out bool extrapolated, out bool noData)
        {
            extrapolated = false; noData = false;
            // v87 (КП2.1-К3): ПЕРВИЧНАЯ модель — IAPWS-IF97 (вода): точная кривая насыщения
            // 0–373.946 °C, вне диапазона — Клаузиус от границы с локальным ΔH_eff/R.
            if (string.Equals(PsatModel, "IapwsWater", StringComparison.OrdinalIgnoreCase))
                return WaterSaturation.PressureMPa(tC, out extrapolated, out noData);
            // v89 (КП2.1-К3): DIPPR 801 (ур. 101) — fallback-форма для органики:
            // ln(P[кПа]) = A + B/T + C·lnT + D·T^E, T в К.
            if (string.Equals(PsatModel, "Dippr801", StringComparison.OrdinalIgnoreCase) && DipprA != 0)
            {
                bool noRange89 = (DipprTminC == 0 && DipprTmaxC == 0);
                bool inRange89 = noRange89 || (tC >= DipprTminC && tC <= DipprTmaxC);
                if (inRange89)
                {
                    double tK89 = tC + 273.15;
                    double lnPkPa = DipprA + DipprB / tK89 + DipprC * Math.Log(tK89)
                                    + (DipprD != 0 ? DipprD * Math.Pow(tK89, DipprE) : 0.0);
                    // Урок v89: константы DIPPR 801 заданы в ln-ПА (P0 = 1 Па) — контрольная точка 3537.448 ПА
                    return Math.Exp(Math.Max(-25.0, Math.Min(15.0, lnPkPa))) / 1e6; // Па → МПа
                }
                // v89: вне диапазона — Клаузиус от границы DIPPR; ΔH_eff/R = −B + C·T + D·E·T^(E+1)
                // (аналитическая производная наклона; решение коллегии К3 11:1x).
                double tb89 = tC < DipprTminC ? DipprTminC : DipprTmaxC;
                double tbK89 = tb89 + 273.15;
                double lnPb89 = DipprA + DipprB / tbK89 + DipprC * Math.Log(tbK89)
                                + (DipprD != 0 ? DipprD * Math.Pow(tbK89, DipprE) : 0.0);
                double dhOverR89 = -DipprB + DipprC * tbK89
                                   + (DipprD != 0 ? DipprD * DipprE * Math.Pow(tbK89, DipprE + 1.0) : 0.0);
                double xK89 = tC + 273.15;
                double lnPExt89 = lnPb89 - dhOverR89 * (1.0 / xK89 - 1.0 / tbK89);
                extrapolated = true;
                return Math.Exp(Math.Max(-25.0, Math.Min(15.0, lnPExt89))) / 1e6; // Па → МПа
            }
            // v68 (реестр п.25): Антуан — приоритет над интерполяцией по точкам, если задан
            // (все три константы ≠ 0) и температура в диапазоне применимости.
            if (AntoineA != 0 && AntoineB != 0 && AntoineC != 0)
            {
                bool unbounded68 = (AntoineTmin == 0 && AntoineTmax == 0);
                bool inRange68 = unbounded68 || (tC >= AntoineTmin && tC <= AntoineTmax);
                if (inRange68)
                {
                    double lnP68 = AntoineA - AntoineB / (tC + AntoineC);
                    return Math.Pow(10.0, Math.Max(-25.0, Math.Min(15.0, lnP68)));
                }
            }
            // v85 (КП2.1-В8, решение коллегии): EXTENDED ANTOINE вне диапазона — Клаузиус-
            // экстраполяция по 1/T с ΔH_eff/R из НАКЛОНА Антуана на границе диапазона
            // (не кламп, не fallback-точки — разрыв Psat на границе запрещён гейтом В8).
            // Самопроверка на воде (A=4.196, B=1730.63, C=233.426, 0–100 °C): ΔH_eff = 41.5
            // кДж/моль (литература 40.7); Psat(120 °C) = 2.00 бар (реальная 1.985, 0.7 %);
            // Psat(−20 °C) ≈ 0.0014 бар (переохлаждённая жидкость ~0.0010–0.0013).
            if (AntoineA != 0 && AntoineB != 0 && AntoineC != 0 && !(AntoineTmin == 0 && AntoineTmax == 0))
            {
                bool below = tC < AntoineTmin;
                bool above = tC > AntoineTmax;
                if (below || above)
                {
                    double tb = below ? AntoineTmin : AntoineTmax;
                    double tbK = tb + 273.15;
                    double dhOverR = Math.Log(10.0) * AntoineB * tbK * tbK /
                                     Math.Max(1.0, (tb + AntoineC) * (tb + AntoineC)); // ΔH_eff/R, K
                    double tbLnP = Math.Log(10.0) * (AntoineA - AntoineB / (tb + AntoineC)); // ln P[МПа]
                    double xK = tC + 273.15;
                    double lnPExt = tbLnP - dhOverR * (1.0 / xK - 1.0 / tbK); // ln P[МПа]
                    extrapolated = true;
                    return Math.Exp(Math.Max(-25.0, Math.Min(15.0, lnPExt)));
                }
            }
            var pts = new List<double[]>();
            foreach (var p in new[] { new[] { P1, T1 }, new[] { P2, T2 }, new[] { P3, T3 } })
            {
                if (p[0] <= 0 || p[1] <= -273.15) continue;
                pts.Add(new[] { 1.0 / (p[1] + 273.15), Math.Log(p[0]) });
            }
            if (pts.Count == 0) { noData = true; return P3 > 0 ? P3 : 0.101325; }
            pts.Sort((a, b) => a[0].CompareTo(b[0]));
            double x = 1.0 / (tC + 273.15);
            if (x <= pts[0][0]) extrapolated = true;
            if (x >= pts[pts.Count - 1][0]) extrapolated = true;
            // v46 (ревью B3): ЭКСТРАПОЛЯЦИЯ Psat за диапазоном точек заменена КЛАМПОМ к
            // ближайшей точке с флагом extrapolated (линейная экстраполяция lnP по 1/T за
            // пределами диапазона завышала/занижала Psat в разы для воды/полярных).
            double lnP;
            if (x <= pts[0][0]) { lnP = pts[0][1]; extrapolated = true; }
            else if (x >= pts[pts.Count - 1][0])
            {
                // v47: при охлаждении НИЖЕ нижней температурной точки — экстраполяция
                // Клаузиуса-Клапейрона по двум «холодным» точкам, а НЕ кламп.
                // Кламп Psat к нижней точке при p ≈ Psat давал K ровно 1.0, и FlashFor
                // помечал ЖИДКУЮ воду «паром» (β=1) — накопление в ёмкости было
                // невозможно (замечания технолога п.7/8 «работает как труба»). Кламп
                // внизу систематически ЗАВЫШАЛ Psat в разы (вода 25°C: 0.1 бар вместо ~0.03).
                if (pts.Count >= 2)
                {
                    double slope = (pts[pts.Count - 1][1] - pts[pts.Count - 2][1]) /
                                   Math.Max(1e-12, pts[pts.Count - 1][0] - pts[pts.Count - 2][0]);
                    lnP = pts[pts.Count - 1][1] + slope * (x - pts[pts.Count - 1][0]);
                }
                else { lnP = pts[pts.Count - 1][1]; }
                extrapolated = true;
            }
            else { lnP = pts[pts.Count - 1][1]; for (int i = 0; i < pts.Count - 1; i++) { if (x >= pts[i][0] && x <= pts[i + 1][0]) { double t = (x - pts[i][0]) / Math.Max(1e-12, pts[i + 1][0] - pts[i][0]); lnP = pts[i][1] + t * (pts[i + 1][1] - pts[i][1]); break; } } }
            return Math.Exp(Math.Max(-25, Math.Min(15, lnP)));
        }

        public double HeatCapacityMass(double tC)
        {
            if (double.IsNaN(tC)) tC = 25.0;
            tC = Math.Max(-150.0, Math.Min(2500.0, tC));
            double dT = tC - 25.0;
            // v39 (ревью 15): при переходе через T3 Cp скачком менялся с cpLiq на cpVap —
            // без теплоты парообразования это давало нефизичный рывок ΔT в ёмкостях/охладителях.
            // Сглаживаем линейно в окне ±5 °C вокруг T3.
            // v76 (КП2.1-С3, решение владельца): ПРИБЛИЖЕНИЕ — модель фазового перехода здесь =
            // cp-сглаживание в окне ±5 °C. ФИКТИВНЫЙ СТОК ЭНЕРГИИ: у воды cp_eff раздувается
            // до ~230 кДж/(кг·К) у T3 — реальная теплота парообразования НЕ учитывается
            // (затраченная на «испарение» энергия никуда не уходит). Энтальпийная модель
            // (h = ∫cp dT + латентная теплота) — отдельный спринт ПОСЛЕ приёмки смоука.
            if (tC > T3 - 5.0 && tC < T3 + 5.0)
            {
                double w = (tC - (T3 - 5.0)) / 10.0;
                return CpLiquidOf(tC, dT) * (1.0 - w) + CpVaporOf(tC, dT) * w;
            }
            bool isGas = tC > T3;
            // Сначала — свойства из библиотеки (конфигурация), затем корреляция по названию
            return isGas ? CpVaporOf(tC, dT) : CpLiquidOf(tC, dT);
        }

        /// <summary>v76 (КП2.1-С3): индикатор «модель фазового перехода — cp-сглаживание,
        /// фиктивный сток энергии» для выноски ёмкости. Показывается, когда температура
        /// объекта в окне ±5 °C вокруг T3 воды (зона активного cp-сглаживания) и вода есть
        /// в составе. Смысл «включённого флага» — активная зона приближения (cp-сглаживание
        /// действует во ВСЕХ тепловых расчётах: ёмкости/ТО/печь/реакторы). Энтальпийная
        /// модель (п.103) — отдельный спринт ПОСЛЕ приёмки смоука (решение КП2.1-С3).</summary>
        public static string PhaseTransitionNoteFor(SceneObject o)
        {
            if (o == null || o.Composition == null) return null;
            if (double.IsNaN(o.Temperature)) return null;
            Component water = ComponentLibrary.Items.FirstOrDefault(c => c != null && c.Name == "Вода");
            if (water == null) return null;
            if (Math.Abs(o.Temperature - water.T3) >= 5.0) return null;
            double waterShare = 0.0;
            for (int i = 0; i < ComponentLibrary.Items.Count && i < o.Composition.Count; i++)
                if (ComponentLibrary.Items[i] != null && ComponentLibrary.Items[i].Name == "Вода") waterShare += Math.Max(0.0, o.Composition[i]);
            if (waterShare <= 1e-3) return null;
            return "⚠ cp-сглаживание фазового перехода (фиктивный сток энергии)";
        }

        private double CpLiquidOf(double tC, double dT)
        {
            if (CpLiquid > 0) return CpLiquid * Math.Max(0.85, Math.Min(1.25, 1.0 + 2e-4 * dT));
            return HeatCapacityMass25(false) * Math.Max(0.85, Math.Min(1.25, 1.0 + 2e-4 * dT)); // v39 (ревью 15)
        }

        private double CpVaporOf(double tC, double dT)
        {
            if (CpVapor > 0) return CpVapor * Math.Max(0.7, Math.Min(3.0, 1.0 + 5e-4 * dT + 1e-7 * dT * dT));
            return HeatCapacityMass25(true) * Math.Max(0.7, Math.Min(3.0, 1.0 + 5e-4 * dT + 1e-7 * dT * dT)); // v39 (ревью 15)
        }

        private double HeatCapacityMass25(bool isGas)
        {
            if (isGas && CpVapor > 0) return CpVapor;
            if (!isGas && CpLiquid > 0) return CpLiquid;
            double mw = MolarMass > 0 ? MolarMass : 100.0;
            switch (Name)
            {
                case "Вода": return 4.18;
                case "Водород": return 14.3;
                case "Азот": return 1.04;
                case "Кислород": return 0.92;
                case "Диоксид углерода": return 0.85;
                case "Сероводород": return 1.02;
                case "Аммиак": return 2.19;
                case "Метанол": return 2.51;
                case "Этанол": return 2.44;
                case "Изопропанол": return 2.60;
                case "Ацетон": return 2.15;
                case "МЭГ (этиленгликоль)": return 2.36;
                case "ДЭГ": return 2.30;
                case "Бензол": return 1.74;
                case "Толуол": return 1.72;
                case "Этилбензол": return 1.71;
                case "Ксилол (орто)": return 1.72;
                case "Нафталин": return 1.68;
                case "Циклогексан": return 1.86;
                case "Метилциклогексан": return 1.86;
                case "Этилен": return 1.53;
                case "Пропилен": return 1.51;
            }
            return 1.7 + 0.0026 * mw;
        }

        public double Viscosity(double tC, bool isGas)
        {
            if (double.IsNaN(tC)) tC = 25.0;
            tC = Math.Max(-150, Math.Min(2000, tC));
            double T = tC + 273.15;
            if (isGas) return 1e-6 * (0.002 * Math.Sqrt(T)) / (1 + 100 / T);
            else return 0.001 * Math.Exp(-4.5 + 1500 / T);
        }

        // === PR EOS: методы для чистого компонента ==========================================
        /// <summary>Параметр α(T) по Peng-Robinson (1976).</summary>
        public double PR_Alpha(double T)
        {
            if (!HasPRData) return 0;
            double Tr = T / Tc;
            double m = 0.37464 + 1.54226 * Omega - 0.26992 * Omega * Omega;
            double s = 1.0 + m * (1.0 - Math.Sqrt(Math.Max(0, Tr)));
            return s * s;
        }

        /// <summary>Параметр a(T) по Peng-Robinson.</summary>
        public double PR_A(double T)
        {
            if (!HasPRData) return 0;
            const double R = 8.314; 
            double ac = 0.45724 * (R * R * Tc * Tc) / (Pc * 1e5);
            return ac * PR_Alpha(T);
        }

        /// <summary>Параметр b по Peng-Robinson.</summary>
        public double PR_B()
        {
            if (!HasPRData) return 0;
            const double R = 8.314;
            return 0.07780 * R * Tc / (Pc * 1e5);
        }
    }

    public static class ComponentLibrary
    {
        private const int MaxCount = 100;

        /// <summary>
        /// Число слотов состава в потоке (массивы double[MaxComponents] по всему коду).
        /// Библиотека может содержать до MaxCount (100) компонентов, но в составах
        /// потока участвуют первые MaxComponents. Расширение 10 → 40.
        /// </summary>
        public const int MaxComponents = 40;

        /// <summary>Совместимость: старый литерал 10 по всему коду заменён на этот вызов.</summary>
        public static int SlotCount => MaxComponents;

        public static List<Component> Items { get; private set; } = new List<Component>();
        public static string FilePath => Path.Combine(AppContext.BaseDirectory, "components_library.json");
        public static bool CanAddMore => Items.Count < MaxCount;

        // v86 (КП2.1-В8-наполнение): параметры Антуана и источника Psat — только через гейт В8.
        // Форма: log10 P[МПа] = A − B/(T[°C] + C). Источники: «NIST WebBook» (mmHg-форма → МПа),
        // далее «DIPPR 801» — по мере сверки. Пустой источник = точки-заглушки (low confidence).
        private static Component C(string name, double mw, double dens, double t1, double t2, double t3,
            double tc = 0, double pc = 0, double omega = 0, double lhv = 0, double cpLiq = 0, double cpVap = 0,
            double aN = 0, double bN = 0, double cN = 0, double tMinN = 0, double tMaxN = 0,
            string psatSource = "", string psatModel = "")
        {
            return new Component
            {
                Name = name, MolarMass = mw, Density = dens, T1 = t1, T2 = t2, T3 = t3,
                P1 = 0.1, P2 = 1.0, P3 = 2.0, Tc = tc, Pc = pc, Omega = omega,
                LhvMJPerM3 = lhv, CpLiquid = cpLiq, CpVapor = cpVap,
                AntoineA = aN, AntoineB = bN, AntoineC = cN,
                AntoineTmin = tMinN, AntoineTmax = tMaxN, PsatSource = psatSource,
                PsatModel = psatModel
            };
        }

        public static void ReplaceInMemory(List<Component> items)
        {
            Items = items ?? new List<Component>();
            PropertyCache.Clear();
            ValidatePsatGate(); // v85 (В8): гейт непрерывности Psat при замене библиотеки в памяти
            // v64 (остаток п.92): правка компонента в памяти меняет физсвойства (Tc/Ω/кривые Psat) —
            // FlashFor-кэш с ключом (состав,T,P) вернул бы старые результаты. ReplaceAll чистит;
            // ReplaceInMemory обязан чистить так же.
            FlashEngine.ClearFlashCache();
        }

        private static readonly object _loadLock14 = new object(); // R35-14: гонка ленивой инициализации (параллельные коллекции xunit)
        public static void Load()
        {
            lock (_loadLock14)
            try
            {
                if (File.Exists(FilePath))
                {
                    Items = JsonSerializer.Deserialize<List<Component>>(File.ReadAllText(FilePath)) ?? new List<Component>();
                    EnsureDefaultComponents(); 
                    ValidatePsatGate(); // v85 (В8): гейт непрерывности Psat при загрузке библиотеки
                    try { Save(); } catch (Exception exSaveBib) { SessionLog.Write("БИБЛИОТЕКА: сохранить библиотеку компонентов не удалось — " + exSaveBib.Message); }
            ApplyNonCondensibleFlags();
                }
                else { Items = CreateDefaultLibrary(); try { Save(); } catch (Exception exSaveBib) { SessionLog.Write("БИБЛИОТЕКА: сохранить библиотеку компонентов не удалось — " + exSaveBib.Message); } }
            }
            catch { Items = CreateDefaultLibrary(); ApplyNonCondensibleFlags(); ValidatePsatGate(); }
        }

        /// <summary>
        /// Миграция пользовательской библиотеки: если классического компонента нет
        /// (сравнение по имени), он добавляется в конец. Существующие записи
        /// пользователя не перезаписываются — его правки сохраняются.
        /// </summary>
        private static void EnsureDefaultComponents()
        {
            var byName = new HashSet<string>(Items.Select(i => (i.Name ?? "").Trim()), StringComparer.Ordinal);
            foreach (var def in CreateDefaultLibrary())
            {
                if (byName.Contains(def.Name)) continue;
                Items.Add(def);
            }
            if (Items.Count > MaxCount) Items = Items.Take(MaxCount).ToList();
        }

        private static List<Component> CreateDefaultLibrary()
        {
            // Tc [K], Pc [bar], omega — из Yaws (2014), NIST WebBook, PR 1976.
            // Для фракций — оценка по корреляции Riazi-Daubert (Tc, Pc) и Lee-Kesler (omega).
            // Значения свойств — приближённые; при включении в ответственный расчёт сверять
            // со справочником (GPA 2145, Reid-Prausnitz-Poling).
            return new List<Component>
            {
                C("Метан", 16.04, 422, -161.5, -125.0, -103.0, 190.56, 45.99, 0.011, lhv: 35.8, cpLiq: 3.48, cpVap: 2.19),
                C("Этан", 30.07, 356, -88.6, -40.0, -18.0, 305.32, 48.72, 0.099, lhv: 63.7, cpVap: 1.75,
                    aN: 2.9614, bN: 661.021, cN: 255.48, tMinN: -143.0, tMaxN: -32.0, psatSource: "NIST WebBook"), // Psat(−88.6)=0.1009 МПа
                C("Пропан", 44.10, 493, -42.1, 15.0, 48.0, 369.83, 42.48, 0.152, lhv: 91.2, cpLiq: 2.27, cpVap: 1.68,
                    aN: 2.9546, bN: 813.2, cN: 248.114, tMinN: -145.0, tMaxN: -32.0, psatSource: "NIST WebBook"), // Psat(−42.1)=0.1016 МПа
                C("н-Бутан", 58.12, 573, -0.5, 45.0, 71.0, 425.12, 37.96, 0.200, lhv: 118.7, cpLiq: 2.37, cpVap: 1.71,
                    aN: 2.9344, bN: 935.86, cN: 238.73, tMinN: -78.0, tMaxN: 19.0, psatSource: "NIST WebBook"), // Psat(−0.5)=0.1014 МПа
                C("н-Пентан", 72.15, 626, 36.1, 92.0, 115.0, 469.70, 33.70, 0.251, lhv: 146.0, cpLiq: 2.32, cpVap: 1.71),
                C("н-Гексан", 86.18, 659, 68.7, 131.0, 156.0, 507.60, 30.25, 0.299, lhv: 173.5, cpLiq: 2.28, cpVap: 1.74),
                C("н-Гептан", 100.21, 684, 98.4, 163.0, 190.0, 540.20, 27.40, 0.350, lhv: 200.4, cpLiq: 2.24, cpVap: 1.72),
                C("н-Октан", 114.23, 699, 125.6, 194.0, 222.0, 568.70, 24.90, 0.399, lhv: 227.5, cpLiq: 2.23, cpVap: 1.72),
                C("н-Нонан", 128.26, 718, 150.8, 221.0, 250.0, 594.60, 22.90, 0.444, lhv: 254.5, cpLiq: 2.21, cpVap: 1.73),
                C("н-Декан", 142.29, 730, 174.1, 246.0, 275.0, 617.70, 21.10, 0.490, lhv: 281.5, cpLiq: 2.21, cpVap: 1.74),
                C("Изобутан", 58.12, 557, -11.7, 47.0, 75.0, 408.14, 36.48, 0.183, lhv: 118.5, cpLiq: 2.37, cpVap: 1.68),
                C("Изопентан", 72.15, 620, 27.8, 84.0, 108.0, 460.40, 33.81, 0.227, lhv: 145.6, cpLiq: 2.32, cpVap: 1.71),
                C("2-Метилпентан", 86.18, 653, 60.3, 122.0, 147.0, 497.50, 30.40, 0.278),
                C("2,3-Диметилпентан", 100.21, 690, 89.7, 152.0, 178.0, 531.10, 28.00, 0.322),
                C("Бензол", 78.11, 879, 80.1, 146.0, 172.0, 562.20, 48.95, 0.210, cpLiq: 1.74,
                    aN: 3.0306, bN: 1211.033, cN: 220.79, tMinN: 8.0, tMaxN: 80.5, psatSource: "NIST WebBook"), // Psat(80.1)=0.1014 МПа (80.5 — чтобы T_кип была внутри диапазона)
                C("Толуол", 92.14, 867, 110.6, 178.0, 205.0, 591.80, 41.10, 0.264, cpLiq: 1.72,
                    aN: 3.0795, bN: 1344.8, cN: 219.48, tMinN: 6.0, tMaxN: 111.0, psatSource: "NIST WebBook"), // Psat(110.6)=0.1012 МПа (111 — T_кип внутри диапазона)
                C("Ксилол (орто)", 106.16, 861, 139.1, 207.0, 236.0, 630.30, 37.30, 0.310, cpLiq: 1.72),
                C("Вода", 18.02, 997, 100.0, 180.0, 212.0, 647.10, 220.64, 0.344, cpLiq: 4.18, cpVap: 2.01,
                    aN: 4.1962, bN: 1730.63, cN: 233.426, tMinN: 0.0, tMaxN: 100.0, psatSource: "IAPWS-IF97", psatModel: "IapwsWater"), // v87: кривая воды — IAPWS-IF97 (Антуан 0–100 остаётся СПРАВОЧНЫМ: 25°C=0.00316, 50°C=0.01234, 100°C=0.10133 МПа)
                C("Водород", 2.02, 71, -252.9, -240.0, -233.0, 33.19, 13.13, -0.216, lhv: 10.8, cpVap: 14.3),
                C("Азот", 28.01, 807, -195.8, -185.0, -177.0, 126.20, 34.00, 0.038, cpVap: 1.04),
                C("Кислород", 32.00, 1141, -183.0, -170.0, -160.0, 154.58, 50.43, 0.022, cpVap: 0.92),
                C("Сероводород", 34.08, 790, -60.3, -25.0, -3.0, 373.53, 89.63, 0.090, lhv: 22.9, cpVap: 1.02),
                C("Аммиак", 17.03, 682, -33.3, -5.0, 12.0, 405.40, 113.53, 0.256, cpLiq: 4.7, cpVap: 2.19),
                C("Оксид углерода", 28.01, 803, -191.5, -182.0, -174.0, 132.92, 34.99, 0.045, lhv: 12.6, cpVap: 1.04),
                C("Диоксид углерода", 44.01, 777, -78.5, -40.0, -20.0, 304.12, 73.74, 0.225, cpVap: 0.85),

                // === Классика, добавлено 28.10.2026 (олефины, ароматики, нафтены, спирты, гликли) ===
                C("Этилен", 28.05, 566, -103.7, -80.0, -55.0, 282.35, 50.42, 0.089, lhv: 60.4, cpVap: 1.53),
                C("Пропилен", 42.08, 614, -47.6, -20.0, 5.0, 365.57, 46.65, 0.144, lhv: 84.8, cpVap: 1.51),
                C("1-Бутен", 56.11, 601, -6.3, 40.0, 65.0, 419.53, 40.23, 0.194, lhv: 112.4, cpVap: 1.62),
                C("Бутадиен-1,3", 54.09, 621, -4.4, 40.0, 66.0, 425.00, 43.20, 0.195, lhv: 106.0, cpVap: 1.44),
                C("Циклогексан", 84.16, 779, 80.7, 146.0, 172.0, 553.80, 40.75, 0.211, lhv: 178.5, cpLiq: 1.86, cpVap: 1.57),
                C("Метилциклогексан", 98.19, 769, 100.9, 163.0, 190.0, 572.10, 34.70, 0.235, lhv: 193.0, cpLiq: 1.86, cpVap: 1.59),
                C("Этилбензол", 106.17, 867, 136.2, 190.0, 225.0, 617.20, 36.09, 0.304, lhv: 211.0, cpLiq: 1.71),
                C("Нафталин", 128.17, 967, 217.9, 270.0, 305.0, 748.40, 40.50, 0.302, cpLiq: 1.68),
                C("Метанол", 32.04, 792, 64.7, 110.0, 140.0, 512.64, 80.92, 0.564, lhv: 22.7, cpLiq: 2.51, cpVap: 1.42,
                    aN: 4.2059, bN: 1582.271, cN: 239.726, tMinN: -14.0, tMaxN: 65.0, psatSource: "NIST WebBook"), // Psat(64.7)=0.1008 МПа
                C("Этанол", 46.07, 789, 78.4, 125.0, 155.0, 516.25, 63.09, 0.644, lhv: 55.0, cpLiq: 2.44, cpVap: 1.42,
                    aN: 4.3291, bN: 1642.89, cN: 230.3, tMinN: -3.0, tMaxN: 96.0, psatSource: "NIST WebBook"), // Psat(78.4)=0.1016 МПа
                C("Изопропанол", 60.10, 785, 82.6, 130.0, 160.0, 508.31, 53.69, 0.669, cpLiq: 2.60),
                C("Ацетон", 58.08, 791, 56.1, 100.0, 130.0, 508.10, 47.01, 0.307, lhv: 75.5, cpLiq: 2.15, cpVap: 1.47),
                C("МЭГ (этиленгликоль)", 62.07, 1113, 197.3, 250.0, 290.0, 719.70, 77.00, 0.510, cpLiq: 2.36),
                C("ДЭГ", 106.12, 1118, 245.0, 300.0, 340.0, 744.10, 45.50, 0.700, cpLiq: 2.30),

                // Фракции: Tc/Pc — оценка по Riazi-Daubert, omega — Lee-Kesler.
                // Для фракций HasPRData = false оставлен намеренно, чтобы использовалась идеальная модель —
                // без экспериментальных данных PR даст плохую точность.
                C("Фракция 100-150 °C", 90, 700, 100, 180, 260),
                C("Фракция 150-200 °C", 120, 740, 150, 230, 310),
                C("Фракция 200-250 °C", 150, 770, 200, 280, 360),
                C("Фракция 250-300 °C", 190, 800, 250, 330, 410),
                C("Фракция 300-350 °C", 240, 830, 300, 380, 460),
                C("Фракция 350-400 °C", 290, 860, 350, 430, 510),
                C("Фракция 400-450 °C", 350, 880, 400, 480, 560),
                C("Фракция 450-500 °C", 410, 900, 450, 530, 610),
                C("Фракция 500-550 °C", 480, 915, 500, 580, 660),
                C("Фракция 550-600 °C", 550, 930, 550, 630, 710),
                C("Фракция 600-650 °C", 630, 945, 600, 680, 760),
                C("Фракция 650+ °C", 720, 960, 650, 730, 810),

                // v58.9.137 (замечание технолога): ВОЗДУХ — гипотетический брутто-компонент,
                // как и нефтяные фракции. Входные НЕ измерены, а РАСЧЁТНЫ по правилу Кэя
                // (моль-взвешенное) из азота и кислорода этой же библиотеки, 79/21 моль:
                //   M=28.85 (справка 28.96), rhoL=866 (~870), Tкип=-193.1 (-194.35),
                //   Tc=132.16 K (132.45), Pc=37.45 бар (37.74), omega=0.035 (0.035),
                //   cpVap=1.01 (1.005). Расхождение со справкой не более 1.2 %.
                // T1/T2/T3 — те же моль-взвешенные температуры кипения при 0.1/1.0/2.0 МПа.
                // Добавлен В КОНЕЦ списка, а не рядом с азотом: вставка в середину
                // сдвинула бы индексы компонентов в существующих сценах и тестах.
                // Psat-констант нет — как у азота и кислорода, LowConfidence по той же причине.
                C("Воздух", 28.85, 866, -193.1, -181.8, -173.4, 132.16, 37.45, 0.035, cpVap: 1.01)
            };
        }

        /// <summary>v55.19 (реестр п.95): дефолт-пометка «не конденсируется» по имени — для
        /// библиотеки по умолчанию и при загрузке старых файлов (миграция флага). Вызывается
        /// после создания/загрузки Items; осознанный false пользователя сохраняется
        /// (Apply вызывается только при сборке/загрузке до первой правки флага).</summary>
        public static void ApplyNonCondensibleFlags()
        {
            string[] dry = { "Азот", "Кислород", "Воздух", "Водород", "Метан", "Оксид углерода", "Диоксид углерода" };
            foreach (var c in Items)
            {
                if (c == null) continue;
                string nm = (c.Name ?? "").Trim();
                foreach (var g in dry) if (string.Equals(nm, g, StringComparison.OrdinalIgnoreCase)) { c.IsNonCondensable = true; break; }
            }
        }

        /// <summary>v85 (КП2.1-В8, решение коллегии): ГЕЙТ приёмки Psat-констант — тест
        /// непрерывности на границах диапазона Антуана. Константы, не прошедшие гейт, НЕ
        /// ПРИНИМАЮТСЯ: имя попадает в PsatGateViolations (расчёт добавляет в Warnings,
        /// UI/отчёт предупреждают). Критерии: (1) Psat монотонно не убывает по T на сетке
        /// [Tmin−30; Tmax+30] шаг 5 °C; (2) относительный разрыв на границе (шаг 0.5 °C)
        /// ≤ 20 %; (3) нет NaN/Inf/≤0. Extended Antoine делает границу непрерывной по
        /// построению — гейт ловит ошибки ввода констант (опечатки B/C, перепутанные единицы).</summary>
        public static List<string> PsatGateViolations { get; private set; } = new List<string>();

        /// <summary>Чистая проверка списка компонентов (эталонам — без побочных эффектов).</summary>
        public static List<string> ValidatePsatGate(List<Component> items)
        {
            var bad = new List<string>();
            if (items == null) return bad;
            foreach (var c in items)
            {
                if (c == null) continue;
                // v87 (КП2.1-К3): компоненты на IAPWS-IF97 — отдельный мини-гейт: монотонность
                // и физическая осмысленность по диапазону IF97 (справочный Антуан не активен).
                if (string.Equals(c.PsatModel, "IapwsWater", StringComparison.OrdinalIgnoreCase))
                {
                    double prevW = -1.0;
                    for (double t = WaterSaturation.TminC; t <= WaterSaturation.TmaxC + 1e-9; t += 5.0)
                    {
                        bool exW, ndW;
                        double pw = WaterSaturation.PressureMPa(t, out exW, out ndW);
                        if (double.IsNaN(pw) || double.IsInfinity(pw) || pw <= 0) { bad.Add(c.Name + ": IF97 Psat вне физического диапазона"); prevW = -2; break; }
                        if (prevW > 0 && pw < prevW - 1e-12) { bad.Add(c.Name + ": IF97 Psat немонотонна по T"); prevW = -2; break; }
                        prevW = pw;
                    }
                    if (prevW == -2) continue;
                    // ΔH_eff согласован с наклоном: 100 °C ≈ 40.7 кДж/моль (±5 %)
                    double dhKJ = 8.314462618 * WaterSaturation.DeltaHOverR(100.0) / 1000.0;
                    if (Math.Abs(dhKJ - 40.7) > 0.05 * 40.7)
                        bad.Add(c.Name + $": ΔH_eff IF97 при 100 °C {dhKJ:0.##} кДж/моль — наклон не согласован");
                    continue;
                }
                // v89 (КП2.1-К3): компоненты на DIPPR 801 — отдельный мини-гейт: монотонность и
                // физическая осмысленность по сетке ±30 °C от диапазона (бездиапазонные 0–300 °C).
                if (string.Equals(c.PsatModel, "Dippr801", StringComparison.OrdinalIgnoreCase) && c.DipprA != 0)
                {
                    bool noRangeD = (c.DipprTminC == 0 && c.DipprTmaxC == 0);
                    double tminD = noRangeD ? 0.0 : c.DipprTminC - 30.0;
                    double tmaxD = noRangeD ? 300.0 : c.DipprTmaxC + 30.0;
                    double prevD = -1.0;
                    for (double t = tminD; t <= tmaxD + 1e-9; t += 5.0)
                    {
                        bool exD, ndD;
                        double pd = c.SaturationPressure(t, out exD, out ndD);
                        if (double.IsNaN(pd) || double.IsInfinity(pd) || pd <= 0) { bad.Add(c.Name + ": DIPPR Psat вне физического диапазона"); prevD = -2; break; }
                        if (prevD > 0 && pd < prevD - 1e-12) { bad.Add(c.Name + ": DIPPR Psat немонотонна по T"); prevD = -2; break; }
                        prevD = pd;
                    }
                    continue;
                }
                if (c.AntoineA == 0 || c.AntoineB == 0 || c.AntoineC == 0) continue;
                if (c.AntoineTmin == 0 && c.AntoineTmax == 0) continue; // бездиапазонный — только монотонность в данных
                bool ex, nd;
                double prev = -1.0; bool monotonic = true, bounded = true;
                for (double t = c.AntoineTmin - 30.0; t <= c.AntoineTmax + 30.0 + 1e-9; t += 5.0)
                {
                    double p = c.SaturationPressure(t, out ex, out nd);
                    if (double.IsNaN(p) || double.IsInfinity(p) || p <= 0) { bounded = false; break; }
                    if (prev > 0 && p < prev - 1e-12) monotonic = false;
                    prev = p;
                }
                if (!bounded) { bad.Add(c.Name + ": Psat вне физического диапазона (NaN/Inf/≤0)"); continue; }
                if (!monotonic) { bad.Add(c.Name + ": Psat немонотонна по T на сетке ±30 °C от диапазона Антуана"); continue; }
                // Непрерывность на границах: отклонение РЕАЛЬНОГО Psat(Tb±1) от линейной экстраполяции
                // соседних точек внутри диапазона ≤ 20 % (extended Antoine — Клаузиус от границы —
                // непрерывен по построению; гейт ловит ошибки ввода констант).
                double pUp = c.SaturationPressure(c.AntoineTmax, out ex, out nd);
                double pUpIn = c.SaturationPressure(c.AntoineTmax - 1.0, out ex, out nd);
                double pUpOut = c.SaturationPressure(c.AntoineTmax + 1.0, out ex, out nd);
                double linUp = pUp + (pUp - pUpIn);
                if (Math.Abs(pUpOut - linUp) > 0.2 * Math.Max(pUp, 1e-12))
                    bad.Add(c.Name + $": разрыв Psat на верхней границе Антуана > 20 % ({pUp:0.###} → {pUpOut:0.###})");
                double pLo = c.SaturationPressure(c.AntoineTmin, out ex, out nd);
                double pLoIn = c.SaturationPressure(c.AntoineTmin + 1.0, out ex, out nd);
                double pLoOut = c.SaturationPressure(c.AntoineTmin - 1.0, out ex, out nd);
                double linLo = pLo + (pLo - pLoIn);
                if (Math.Abs(pLoOut - linLo) > 0.2 * Math.Max(pLo, 1e-12))
                    bad.Add(c.Name + $": разрыв Psat на нижней границе Антуана > 20 % ({pLo:0.###} → {pLoOut:0.###})");
            }
            return bad;
        }

        /// <summary>Гейт по текущей библиотеке: обновляет PsatGateViolations и пишет в лог.</summary>
        public static void ValidatePsatGate()
        {
            PsatGateViolations = ValidatePsatGate(Items);
            foreach (var v in PsatGateViolations)
                SessionLog.Write("В8-гейт Psat: КОНСТАНТЫ НЕ ПРИНЯТЫ — " + v);
        }

        public static void Save() { ReplaceAll(Items); }
        public static string NameAt(int index) => (index >= 0 && index < Items.Count && !string.IsNullOrEmpty(Items[index].Name)) ? Items[index].Name : "Компонент-" + (index + 1);

        // v58.3.2 (В2): ReplaceAll — под тем же _loadLock14, что и Load. Файл библиотеки
        // компонентов один; Load и ReplaceAll гоняли File.ReadAllText/File.Move/WriteAllText
        // по одному пути без синхронизации — параллельные коллекции xUnit ловили IOException
        // («файл занят») и состояние Items, видимое тестам, менялось на полпути замены.
        public static void ReplaceAll(List<Component> items)
        {
            lock (_loadLock14)
            {
                if (items == null) items = new List<Component>();
                if (items.Count > MaxCount) items = items.Take(MaxCount).ToList();
                File.WriteAllText(FilePath + ".tmp", JsonSerializer.Serialize(items, new JsonSerializerOptions { WriteIndented = true }));
                File.Move(FilePath + ".tmp", FilePath, true);
                Items = items;
                PropertyCache.Clear();
                FlashEngine.ClearFlashCache(); // v55.15 (реестр п.92): старые флеш-результаты недействительны
            }
        }
    }
}
// ==============================================================================



