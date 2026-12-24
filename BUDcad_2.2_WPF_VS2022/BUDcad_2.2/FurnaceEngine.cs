

// Печь: радиационная и конвекционная секции (NTU), расход топлива, КПД, тепловой баланс потоков.
// ============================================================================
using System;
using System.Collections.Generic;
using System.Linq;

namespace TechScheme
{
    public class FurnaceCalcResult
    {
        public double QTotalW;              
        public double[] PerFlowHeatW;       
        public double[] PerFlowOutletTempC; 
        public double OutletMixTempC;
        /// <summary>v55.2 (п.80): стационарная температура выхода БЕЗ инерции (диагностика/отчёт).</summary>
        public double TargetTempC;       
        public double EmptyTubeTempC;       
        public double FlueGasTempC;         
        public bool HasCombustion;
        public double FuelFlowKgS;
        public double FuelLHV;              
        public List<string> Warnings = new List<string>();

        public double AirExcessLambda = 1.2;  
        public double AirMassKgS;             
        public double FlueMassKgS;            
        public double TFlameAdiabaticC;       
        public double StackTempC;             
        public bool HeatBalanceOK;            
    }

    public static class FurnaceEngine
    {
        /// <summary>
        /// v46 (ревью B6): cp дымовых газов [кДж/(кг·К)] по температуре (K) — типовой состав
        /// углеводородного топлива (CO2 15%, H2O 12.5%, N2 72.5% масс.). Полином по точкам:
        /// CO2 (300K 0.846; 1000K 1.145; 2000K 1.31), H2O (1.86; 2.31; 2.72), N2 (1.04; 1.14; 1.26).
        /// Ошибка < ±5% в диапазоне 300–2500 K против ±30% у константы.
        /// </summary>
        public static double FlueGasCpKJPerKgK(double tK)
        {
            double dT = Math.Max(0.0, Math.Min(2200.0, tK - 300.0));
            double cpCo2 = 0.846 + 3.30e-4 * dT - 7.2e-8 * dT * dT;
            double cpH2o = 1.860 + 7.50e-4 * dT - 1.5e-7 * dT * dT;
            double cpN2 = 1.040 + 1.55e-4 * dT - 2.5e-8 * dT * dT;
            return Math.Max(0.9, 0.15 * cpCo2 + 0.125 * cpH2o + 0.725 * cpN2);
        }

        public const double T_RADIATION_C = 900;   
        public const double T_CONVECTION_C = 400;  
        public const double T_FLAME_C = 1900;      
        // v54.0 (B6): WALL_LOSS_FRAC удалён — двойной учёт потерь в стенки был устранён в v53,
        // константа нигде не использовалась (obsolete/remove по решению владельца).
        public const double H_RAD_W_M2K = 100.0;   
        public const double H_CONV_W_M2K = 25.0;   
        public const double AIR_EXCESS_LAMBDA = 1.2;

        /// <summary>Приближенная низшая теплота сгорания (МДж/м³) для смеси газов.
        /// LHV берётся из библиотеки компонентов (Component.LhvMJPerM3);
        /// встроенная таблица — только фолбэк для компонентов без значения.</summary>
        public static double EstimateLHV(double[] moleFractions)
        {
            if (moleFractions == null || moleFractions.Sum() <= 1e-9) return 0;
            double lhv = 0;
            for (int i = 0; i < moleFractions.Length && i < ComponentLibrary.Items.Count; i++)
            {
                if (moleFractions[i] <= 0) continue;
                var comp = ComponentLibrary.Items[i];
                double c = comp.LhvMJPerM3;
                if (c <= 0)
                {
                    // Фолбэк: легаси-таблица по названию (для компонентов без LHV в библиотеке)
                    string name = comp.Name.ToLowerInvariant();
                    if (name.Contains("метан")) c = 35.8;
                    else if (name.Contains("этан")) c = 63.7;
                    else if (name.Contains("пропан")) c = 91.2;
                    else if (name.Contains("бутан")) c = 118.7;
                    else if (name.Contains("пентан")) c = 146.0;
                    else if (name.Contains("гексан")) c = 173.0;
                    else if (name.Contains("гептан")) c = 200.0;
                    else if (name.Contains("октан")) c = 227.0;
                    else if (name.Contains("нонан")) c = 254.0;
                    else if (name.Contains("декан")) c = 281.0;
                    else if (name.Contains("водород")) c = 10.8;
                    else if (name.Contains("сероводород")) c = 22.8;
                    else if (name.Contains("оксид углерода")) c = 12.6;
                    else if (name.Contains("фракция")) c = 20.0 + (comp.MolarMass - 50) * 0.5;
                }
                lhv += moleFractions[i] * c;
            }
            return lhv;
        }

        public static bool IsCombustible(double[] moleFractions, out double lhv)
        {
            lhv = EstimateLHV(moleFractions);
            return lhv > 5.0;
        }

        /// <summary>Потребность в O2 [моль O2 на моль смеси] по стехиометрии полного сгорания.</summary>
        public static double O2MolPerMol(double[] moleFractions)
        {
            if (moleFractions == null) return 0;
            double o2 = 0;
            for (int i = 0; i < moleFractions.Length && i < ComponentLibrary.Items.Count; i++)
            {
                if (moleFractions[i] <= 0) continue;
                var comp = ComponentLibrary.Items[i];
                double v = O2ForComponent(comp.Name, comp.LhvMJPerM3, comp.MolarMass);
                o2 += moleFractions[i] * v;
            }
            return o2;
        }

        /// <summary>
        /// Точное соответствие «имя компонента → O₂» (ревью п.2.6). Раньше был Contains:
        /// «сероводород» ловил ветку водорода, «диоксид углерода» — оксида, спирты — алканы.
        /// Негорючие (LHV ≈ 0) дают 0. Неизвестные горючие — алкановая аппроксимация.
        /// </summary>
        public static double O2ForComponent(string name, double lhvMJPerM3, double molarMass)
        {
            // v39 (ревью 18): порог поднят к IsCombustible — ошибочно низкий LHV в библиотеке
            // больше не делает компонент «молча негорючим» для потребления O2.
            if (string.IsNullOrWhiteSpace(name) || lhvMJPerM3 <= 1.0) return 0.0;
            switch (name.Trim())
            {
                case "Метан": return 2.0;
                case "Этан": return 3.5;
                case "Пропан": return 5.0;
                case "н-Бутан": case "Изобутан": return 6.5;
                case "н-Пентан": case "Изопентан": return 8.0;
                case "н-Гексан": case "2-Метилпентан": return 9.5;
                case "н-Гептан": case "2,3-Диметилпентан": return 11.0;
                case "н-Октан": return 12.5;
                case "н-Нонан": return 14.0;
                case "н-Декан": return 15.5;
                case "Водород": return 0.5;
                case "Оксид углерода": return 0.5;
                case "Сероводород": return 1.5;
                case "Аммиак": return 0.75;
                case "Этилен": return 3.0;
                case "Пропилен": return 4.5;
                case "1-Бутен": return 6.0;
                case "Бутадиен-1,3": return 5.5;
                case "Бензол": return 7.5;
                case "Толуол": return 9.0;
                case "Ксилол (орто)": case "Этилбензол": return 10.5;
                case "Нафталин": return 12.0;
                case "Циклогексан": return 9.0;
                case "Метилциклогексан": return 10.5;
                case "Метанол": return 1.5;
                case "Этанол": return 3.0;
                case "Изопропанол": return 4.5;
                case "Ацетон": return 4.0;
                case "МЭГ (этиленгликоль)": return 2.5;
                case "ДЭГ": return 5.0;
                default:
                    double mw = Math.Max(2.0, molarMass);
                    return mw / 9.33 + 0.29;
            }
        }

        /// <summary>Расход воздуха [кг воздуха на кг топлива] при избытке lambda.</summary>
        public static double AirPerKgFuel(double[] moleFractions, double lambda)
        {
            if (moleFractions == null || moleFractions.Sum() <= 1e-9) return 0;
            double mwMix = 0;
            for (int i = 0; i < moleFractions.Length && i < ComponentLibrary.Items.Count; i++)
                if (moleFractions[i] > 0) mwMix += moleFractions[i] * ComponentLibrary.Items[i].MolarMass;
            if (mwMix <= 1e-6) return 0;
            double o2Mol = O2MolPerMol(moleFractions);
            // 1 моль O2 ↔ 4.76 моль воздуха (29 г/моль); на 1 кг топлива: O2_mol/MW моль топлива
            return o2Mol * 4.76 * 29.0 / mwMix * lambda;
        }

        /// <summary>
        /// Расчёт печи по NTU-модели зон. Вызывается из TemperaturePropagator после гидравлики.
        /// </summary>
        private static readonly HashSet<int> _fuelLineLogged = new HashSet<int>(); // v55.1 п.72
        private static readonly HashSet<int> _furnaceNoticesLogged = new HashSet<int>(); // v55.3 (реестр п.62): одноразовые уведомления
        public static FurnaceCalcResult CalculateFurnace(SceneObject furnace, HydraulicResult res, HydraulicSettings settings)
        {
            var result = new FurnaceCalcResult();
            var cfg = furnace.FurnaceConfig;
            if (cfg == null || cfg.Flows == null || cfg.Flows.Count == 0) return result;

            var inNode = res.Nodes.FirstOrDefault(n => n.ObjId == furnace.Id && n.Role == NozzleRole.FurnaceIn);
            var outNode = res.Nodes.FirstOrDefault(n => n.ObjId == furnace.Id && n.Role == NozzleRole.FurnaceOut);
            var fuelNode = res.Nodes.FirstOrDefault(n => n.ObjId == furnace.Id && n.Role == NozzleRole.FurnaceFuel);
            if (inNode == null || outNode == null) return result;

            double tAmb = settings != null ? settings.AmbientTemperature : 20.0;
            double tIn = double.IsNaN(inNode.Temperature) ? 20.0 : inNode.Temperature;
            double[] feedMole = inNode.MoleFractions ?? new double[ComponentLibrary.MaxComponents];
            double[] feedMass = TemperaturePropagator.MassFromMole(feedMole) ?? new double[ComponentLibrary.MaxComponents];

            // === 1. Топливо, стехиометрия, газы ===
            double qFuelW = 0, fuelMassKgS = 0, flueMassKgS = 0, airMassKgS = 0;
            double lambda = AIR_EXCESS_LAMBDA;
            if (fuelNode != null && fuelNode.MoleFractions != null && fuelNode.MoleFractions.Sum() > 0)
            {
                result.FuelLHV = EstimateLHV(fuelNode.MoleFractions);
                if (result.FuelLHV > 0.1)
                {
                    double fuelM3s = HydraulicEngine.ComputeFeedQ(res, fuelNode.Key) / 3600.0;
                    // РАЗДЕЛЕНИЕ расходов (ревью v15 У1.4):
                    //   fuelNm3s — расход в нормальных условиях [нм³/с] (FuelFlowNm3h задаётся ИМЕННО в нм³/ч);
                    //   fuelM3s  — фактический расход при T/P узла [м³/с] (для массы и воздуха).
                    double fuelNm3s;
                    if (fuelM3s > 1e-9)
                    {
                        // v55.1 (реестр п.72): FuelFlowNm3h при подключённой линии игнорируется —
                        // фиксируем в логе один раз за сеанс
                        if (cfg.HasFuelGas && cfg.FuelFlowNm3h > 0 && _fuelLineLogged.Add(furnace.Id))
                            SessionLog.Write($"Печь «{furnace.Name}»: топливо берётся из ЛИНИИ (Q={HydraulicEngine.ComputeFeedQ(res, fuelNode.Key):0.##} м³/ч), внутренняя подача FuelFlowNm3h={cfg.FuelFlowNm3h:0.##} нм³/ч игнорируется");
                        // Внешняя линия: фактический расход → нормальный
                        fuelNm3s = fuelM3s * (fuelNode.Pressure / 1.01325) * (293.15 / (fuelNode.Temperature + 273.15));
                    }
                    else if (cfg.HasFuelGas && cfg.FuelFlowNm3h > 0)
                    {
                        fuelNm3s = cfg.FuelFlowNm3h / 3600.0;
                        fuelM3s = fuelNm3s / (fuelNode.Pressure / 1.01325) * ((fuelNode.Temperature + 273.15) / 293.15);
                    }
                    else fuelNm3s = 0;
                    double rho = HydraulicEngine.CalculateDensity(fuelNode.MoleFractions, fuelNode.Temperature, fuelNode.Pressure);
                    fuelMassKgS = fuelM3s * rho;
                    double eff = Math.Max(0.1, Math.Min(1.0, cfg.Efficiency));
                    // Тепловыделение: нм³/с × МДж/нм³ × 1e6 = Вт (ревью v15 У1.4 — двойное приведение устранено)
                    qFuelW = fuelNm3s * result.FuelLHV * 1e6 * eff;
                    airMassKgS = fuelMassKgS * AirPerKgFuel(fuelNode.MoleFractions, lambda);
                    flueMassKgS = fuelMassKgS + airMassKgS;
                    result.AirExcessLambda = lambda;
                    result.AirMassKgS = airMassKgS;
                    result.FlueMassKgS = flueMassKgS;
                    result.HasCombustion = true;
                    result.FuelFlowKgS = fuelMassKgS;
                }
            }
            result.QTotalW = qFuelW;

            // v46 (ревью B6): cp дымовых газов — ПОЛИНОМ ПО T (типовой состав углеводородного
            // топлива: CO2 15%, H2O 12.5%, N2 72.5% масс.) вместо константы 1.2 кДж/(кг·К)
            // (ошибка до ±30% в диапазоне 20–1900 °C). Температура пламени — с итерацией по cp(T).
            double cpFlue = FlueGasCpKJPerKgK(tAmb + 273.15);
            double cGasW = flueMassKgS * cpFlue * 1000.0;
            // v53 (B6, аудит): eff (cfg.Efficiency) — ДОЛЯ ТЕПЛОТЫ ТОПЛИВА, ПЕРЕДАННАЯ ГАЗУ,
            // включая потери в стенки. Двойной учёт (умножение ещё и на (1-WALL_LOSS_FRAC))
            // занижал тепловой поток: 75% превращались в 71.25%. Семантика зафиксирована в PSR v53.
            double qToGasW = qFuelW;

            // === 2. Температура пламени (газов после камеры сгорания) ===
            double tFlame = tAmb;
            if (cGasW > 1e-6 && qToGasW > 0)
            {
                // v46: cp(T) — итерация затуханием (cp растёт с T → температура ниже, чем при константе)
                double tGuess = tAmb + 500.0;
                for (int itCp = 0; itCp < 10; itCp++)
                {
                    double cpIt = FlueGasCpKJPerKgK(tGuess + 273.15);
                    double tNew = tAmb + qToGasW / (flueMassKgS * cpIt * 1000.0);
                    if (Math.Abs(tNew - tGuess) < 0.5) { tGuess = tNew; break; }
                    tGuess = 0.5 * (tGuess + tNew);
                }
                tFlame = tGuess;
                if (tFlame > T_FLAME_C)
                {
                    tFlame = T_FLAME_C;
                    result.Warnings.Add($"Температура пламени ограничена {T_FLAME_C:0} °C.");
                }
                cGasW = flueMassKgS * FlueGasCpKJPerKgK(tFlame + 273.15) * 1000.0; // cp на рабочей точке
            }
            result.TFlameAdiabaticC = tFlame;
            if (result.HasCombustion && tFlame < 400)
                result.Warnings.Add($"Низкая температура пламени ({tFlame:0} °C) — проверьте подачу топлива.");

            // === 3. Расходы потоков сырья ===
            result.PerFlowHeatW = new double[cfg.Flows.Count];
            result.PerFlowOutletTempC = new double[cfg.Flows.Count];
            double cpIn = CalculateMassCp(feedMass, tIn);
            var masses = new double[cfg.Flows.Count];
            var cps = new double[cfg.Flows.Count];
            // Один раз до цикла (ревью v15 У2.7): пересборка Where/OrderBy на каждый поток — лишние аллокации
            var coils = res.Edges.Where(e => e.ConnId < 0 && e.OwnerObjId == furnace.Id).OrderByDescending(e => e.ConnId).ToList();
            for (int i = 0; i < cfg.Flows.Count; i++)
            {
                var flow = cfg.Flows[i];
                var coil = (i < coils.Count) ? coils[i] : null;
                double m3s = coil != null ? Math.Abs(coil.Q) : 0;
                double rhoFlow = HydraulicEngine.CalculateDensity(feedMole, tIn, inNode.Pressure);
                masses[i] = m3s * rhoFlow;
                cps[i] = Math.Max(0.1, cpIn);
            }

            // ε-NTU противоток для одной зоны: горячая сторона — газы (cGasW), холодная — поток
            double ZoneQ(double ua, double tHotIn, double cHot, double cCold, double tColdIn)
            {
                if (ua <= 1e-9 || cCold <= 1e-9 || tHotIn - tColdIn <= 0.5) return 0;
                double cMin = Math.Min(cHot, cCold), cMax = Math.Max(cHot, cCold);
                double cr = cMin / Math.Max(1e-9, cMax);
                double ntu = ua / cMin;
                double e;
                if (Math.Abs(cr - 1.0) < 1e-9) e = ntu / (1.0 + ntu);
                else e = (1.0 - Math.Exp(-ntu * (1.0 - cr))) / (1.0 - cr * Math.Exp(-ntu * (1.0 - cr)));
                return e * cMin * (tHotIn - tColdIn);
            }

            // --- Зона 1: радиация (потоки с ThroughRadiation), газ при tFlame ---
            double sumQ1 = 0;
            var q1 = new double[cfg.Flows.Count];
            for (int i = 0; i < cfg.Flows.Count; i++)
            {
                if (!cfg.Flows[i].ThroughRadiation) continue;
                double cCold = masses[i] * cps[i] * 1000.0;
                // R57-6 (ТЗ-Блок 2, «настраиваемый UA печи»): приведённые коэффициенты — из
                // настроек расчёта (дефолт = прежним зашитым константам; поведение не меняется).
                double hRad57 = (settings != null && settings.FurnaceHRadWm2K > 1e-9) ? settings.FurnaceHRadWm2K : H_RAD_W_M2K;
                double ua = Math.Max(0, cfg.Flows[i].RadiationArea) * hRad57;
                q1[i] = ZoneQ(ua, tFlame, cGasW, cCold, tIn);
                sumQ1 += q1[i];
            }
            // Газы не могут отдать больше тепла, чем несут над T_окр+30
            double gasAvail1 = Math.Max(0, (tFlame - (tAmb + 30)) * cGasW);
            if (sumQ1 > gasAvail1 && sumQ1 > 1e-9)
            {
                double k = gasAvail1 / sumQ1;
                for (int i = 0; i < q1.Length; i++) q1[i] *= k;
                sumQ1 = gasAvail1;
            }
            double tGas1 = tFlame - (cGasW > 1e-9 ? sumQ1 / cGasW : 0);
            // v55.17 (реестр п.96): cp дымовых газов ВТОРОЙ зоны — по локальной температуре
            // (после радиационной зоны газы уже остыли на сотни градусов; cp фиксировался
            // на T пламени — ошибка 5–10 % в конвекционной зоне).
            double cGasW2_96 = flueMassKgS * FlueGasCpKJPerKgK(tGas1 + 273.15) * 1000.0;

            // --- Зона 2: конвекция (потоки с ThroughConvection), газ при tGas1 ---
            double sumQ2 = 0;
            var q2 = new double[cfg.Flows.Count];
            for (int i = 0; i < cfg.Flows.Count; i++)
            {
                if (!cfg.Flows[i].ThroughConvection) continue;
                double cCold = masses[i] * cps[i] * 1000.0;
                double hConv57 = (settings != null && settings.FurnaceHConvWm2K > 1e-9) ? settings.FurnaceHConvWm2K : H_CONV_W_M2K;
                double ua = Math.Max(0, cfg.Flows[i].ConvectionArea) * hConv57;
                q2[i] = ZoneQ(ua, tGas1, cGasW2_96, cCold, tIn); // v55.17 (п.96): cp второй зоны по tGas1
                sumQ2 += q2[i];
            }
            double gasAvail2 = Math.Max(0, (tGas1 - (tAmb + 30)) * cGasW2_96);
            if (sumQ2 > gasAvail2 && sumQ2 > 1e-9)
            {
                double k = gasAvail2 / sumQ2;
                for (int i = 0; i < q2.Length; i++) q2[i] *= k;
                sumQ2 = gasAvail2;
            }
            double tStack = tGas1 - (cGasW2_96 > 1e-9 ? sumQ2 / cGasW2_96 : 0); // v55.17 (п.96)

            // === 4. Итоги по потокам ===
            for (int i = 0; i < cfg.Flows.Count; i++)
            {
                double q_i = q1[i] + q2[i];
                result.PerFlowHeatW[i] = q_i;
                if (masses[i] > 1e-12)
                {
                    double dT = q_i / (masses[i] * cps[i] * 1000.0);
                    result.PerFlowOutletTempC[i] = Math.Min(tIn + dT, tFlame);
                }
                else
                {
                    // v35 (ревью 1.4): печь без горения НЕ выдаёт 800 °C на нулевом потоке
                    result.PerFlowOutletTempC[i] = result.HasCombustion ? Math.Min(tFlame, T_RADIATION_C + 50) : tAmb;
                }
            }

            // Смешение на выходе
            double totalMass = masses.Sum();
            if (totalMass > 1e-9)
            {
                double mix = 0;
                for (int i = 0; i < cfg.Flows.Count; i++)
                    if (masses[i] > 0) mix += result.PerFlowOutletTempC[i] * masses[i];
                result.OutletMixTempC = mix / totalMass;
            }
            else
            {
                // v35 (ревью 1.4): без горения «выход» печи — при температуре окружающей среды
                result.OutletMixTempC = result.HasCombustion ? Math.Min(tFlame, T_RADIATION_C + 50) : tAmb;
                result.Warnings.Add("Расход сырья через печь = 0 — температура трубок не определена точно");
            }

            // v35 (ревью 1.4): пустые трубки холодной печи — при T_окр, а не 800 °C
            result.EmptyTubeTempC = result.HasCombustion ? Math.Max(tAmb, Math.Min(tFlame, T_RADIATION_C + 50)) : tAmb;

            // Температура газов в трубу
            result.StackTempC = tStack;
            result.FlueGasTempC = result.HasCombustion ? Math.Max(tAmb + 30, tStack) : tAmb;
            result.HeatBalanceOK = tFlame < T_FLAME_C - 1e-6;
            if (!result.HeatBalanceOK)
                result.Warnings.Add("Часть тепла не учтена из-за ограничения температуры пламени.");

            // w14 (f4, разбор Димы п.3, реестр 127): диагностическая подсказка «расход ТГ не влияет
            // на нагрев». При ε-NTU передача ограничена поверхностью зон (UA), а не подачей
            // топлива: рост подачи ТГ увеличивает пропускную способность газов (cMin) → ε падает →
            // Q передачи почти не растёт (проверено на логе Димы: 5%→100% крана, нагрев
            // 33,6→36,1 °C — модель это повторяет корректно). Если потокам передано <10% тепла
            // топлива — оператору нужна подсказка про UA. Одноразово за сеанс на печь.
            if (result.HasCombustion && qFuelW > 1e6 && result.PerFlowHeatW != null
                && result.PerFlowHeatW.Sum() < 0.1 * qFuelW && _furnaceNoticesLogged.Add(furnace.Id))
            {
                double uaRad14 = 0, uaConv14 = 0;
                double hRadD57 = (settings != null && settings.FurnaceHRadWm2K > 1e-9) ? settings.FurnaceHRadWm2K : H_RAD_W_M2K; // R57-6: настраиваемый UA
                double hConvD57 = (settings != null && settings.FurnaceHConvWm2K > 1e-9) ? settings.FurnaceHConvWm2K : H_CONV_W_M2K; // R57-6: настраиваемый UA
                foreach (var f14 in cfg.Flows)
                {
                    if (f14.ThroughRadiation) uaRad14 += f14.RadiationArea * hRadD57;
                    if (f14.ThroughConvection) uaConv14 += f14.ConvectionArea * hConvD57;
                }
                SessionLog.Write($"Печь «{furnace.Name}»: потокам передано {result.PerFlowHeatW.Sum() / 1e6:0.#} МВт из {qFuelW / 1e6:0.#} МВт тепла топлива (<10%) — передача ограничена ПОВЕРХНОСТЬЮ зон, а не подачей топлива: UA радиация={uaRad14 / 1000:0.#} кВт/К, конвекция={uaConv14 / 1000:0.#} кВт/К. Увеличьте площади зон (редактор печи) или уменьшите расход сырья; подача топлива нагрев почти не увеличивает.");
            }

            // v55.3 (реестр п.62): дисбаланс печи — полезная мощность (КПД·Q) vs фактически
            // переданное потокам; избыток > 5 % — предупреждение оператору (уходит в дымовые/трубу).
            if (result.HasCombustion && result.QTotalW > 1e-3)
            {
                double qFlows62 = 0.0;
                foreach (var qf in result.PerFlowHeatW) qFlows62 += qf;
                if (result.QTotalW - qFlows62 > 0.05 * result.QTotalW)
                    result.Warnings.Add($"Дисбаланс печи: полезная мощность {(result.QTotalW / 1000.0):0.#} кВт, потокам передано {(qFlows62 / 1000.0):0.#} кВт — избыток {((result.QTotalW - qFlows62) / 1000.0):0.#} кВт уходит в дымовые газы/трубу.");
                if (_furnaceNoticesLogged.Add(furnace.Id))
                    result.Warnings.Add("Однотиковая задержка печь→питаемая ёмкость: нагрев доходит до ячейки на СЛЕДУЮЩЕМ тике (осознанная аппроксимация, см. TemperaturePropagator).");
            }

            return result;
        }

        /// <summary>Массовая теплоёмкость смеси, кДж/(кг·К). Защищено от нуля.</summary>
        public static double CalculateMassCp(double[] massFractions, double tC)
        {
            if (massFractions == null) return 2.0;
            double cp = 0;
            for (int i = 0; i < massFractions.Length && i < ComponentLibrary.Items.Count; i++)
                if (massFractions[i] > 0) cp += massFractions[i] * ComponentLibrary.Items[i].HeatCapacityMass(tC);
            return Math.Max(0.5, cp);
        }
    }
}
// ==============================================================================



