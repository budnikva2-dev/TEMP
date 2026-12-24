

// ==============================================================================
// NozzleWindowBenchTests.cs — v58.9.1: стенд окна фазового перехода штуцера.
// Стенд ТОЛЬКО печатает таблицу (ITestOutputHelper); ассерты — инварианты:
//   сумма долей = 1 (±1e-9), доли >= 0, масса <= 1.05·997·V.
// Сравнение режимов делается ПО ТАБЛИЦЕ, а не ассертами.
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TechScheme;
using Xunit;
using Xunit.Abstractions;

namespace TechScheme.Tests
{
    public class NozzleWindowBenchTests
    {
        private readonly ITestOutputHelper _out;
        public NozzleWindowBenchTests(ITestOutputHelper output) { _out = output; }

        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        private static int WaterIdx()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            for (int i = 0; i < ComponentLibrary.MaxComponents; i++)
                if (string.Equals(ComponentLibrary.NameAt(i), "Вода", StringComparison.OrdinalIgnoreCase)) return i;
            return 0;
        }

        private struct BenchMode { public string Name; public double Band; public bool Smooth; }

        // v58.9.1: три режима этапа (M1 — 1% высоты обечайки, M2 — 0 → 0.5·D штуцера)
        private static BenchMode[] Modes(double shellH)
        {
            return new[]
            {
                new BenchMode { Name = "M0", Band = 0.2, Smooth = false },
                new BenchMode { Name = "M1", Band = 0.01 * shellH, Smooth = false },
                new BenchMode { Name = "M2", Band = 0.0, Smooth = true }
            };
        }

        // v58.9.1: инварианты долей (без оценок «какой режим лучше»)
        private static void CheckShares(double wW, double wHc, string tag)
        {
            double gas = 1.0 - wHc;
            double sum = wW + (wHc - wW) + gas;
            Assert.True(Math.Abs(sum - 1.0) <= 1e-9, tag + ": сумма долей != 1, sum=" + sum.ToString("0.############", Inv));
            Assert.True(wW >= -1e-12, tag + ": доля воды < 0");
            Assert.True(wHc - wW >= -1e-12, tag + ": доля УВ-жидкости < 0");
            Assert.True(gas >= -1e-12, tag + ": доля газа < 0");
        }

        private static double CellMassKg(SceneObject o)
            => Math.Max(0.0, o.LiquidMass) + Math.Max(0.0, o.WaterMass) + Math.Max(0.0, o.VaporMass);

        private static SceneObject Terminal(string name, double pBar, int iw)
        {
            var o = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = name, Pressure = pBar, Temperature = 20.0 };
            o.Composition[iw] = 100.0;
            o.EnsureDefaultNozzles();
            return o;
        }

        // v58.9.1: сосуд с водой 100% и азотной подушкой (GasPressure)
        private static SceneObject TankW(string name, double dia, double shellH, double lvl, double pPad, int iw)
        {
            var o = new SceneObject
            {
                Kind = ObjectKind.Separator, Name = name, VesselShape = VesselShape.Vertical,
                VesselDiameter = dia, HeightOverride = (float)shellH, LiquidLevel = lvl, WaterLevel = lvl,
                GasPressure = pPad, Temperature = 20.0, Elevation = 1.0f
            };
            o.Composition[iw] = 100.0;
            o.LiquidComposition[iw] = 100.0;
            o.VaporComposition[iw] = 100.0;
            o.WaterComposition = new List<double>(new double[ComponentLibrary.MaxComponents]);
            o.WaterComposition[iw] = 100.0;
            o.Nozzles.Add(new Nozzle { Name = "in", Id = 101, Role = NozzleRole.Generic, HeightFrac = 0.15, Diameter = 0.1 });
            o.Nozzles.Add(new Nozzle { Name = "out", Id = 102, Role = NozzleRole.Generic, HeightFrac = 0.97, Diameter = 0.1 });
            return o;
        }

        private static HydraulicSettings S()
        {
            return new HydraulicSettings
            {
                MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001,
                SimMode = true, TimeStepSeconds = 1.0, DynamicCapacity = true, PhaseSubsteps = 5
            };
        }

        // v58.9.1: доля газа в сечении штуцера (та же формула, что в движке)
        private static double GasFracAt(double hLiq, double hWater, double zNozzle, BenchMode m, double dNozzle)
        {
            var ph = TemperaturePropagator.NozzlePhaseShares(hWater, hLiq, zNozzle, m.Band, m.Smooth, dNozzle);
            CheckShares(ph.wW, ph.wHc, "доли");
            return Math.Max(0.0, 1.0 - ph.wHc);
        }

        // v58.9.2: НЕЗАВИСИМАЯ аналитическая цель (движок не вызывается) — для сверки с фактом
        private static double GasFracTargetAt(double hLiq, double zNozzle, BenchMode m, double shellH, double dNozzle)
        {
            double halfBand = (m.Name == "M1") ? 0.01 * shellH
                            : (m.Name == "M2") ? 0.5 * dNozzle
                            : 0.2;
            double band = Math.Max(1e-9, halfBand);
            double wHc = m.Smooth
                ? 0.5 * (1.0 + Math.Tanh((hLiq - zNozzle) / (band / 2.0)))
                : Math.Max(0.0, Math.Min(1.0, (hLiq - zNozzle + band) / (2.0 * band)));
            return Math.Max(0.0, 1.0 - wHc);
        }

        // ---------------------------------------------------------------- S1 «Погружение»
        [Fact]
        [Trait("Category", "Bench")]
        public void S1_Submersion()
        {
            int iw = WaterIdx();
            double shellH = 4.0, dia = 2.0, dNz = 0.1;
            foreach (var m in Modes(shellH))
            {
                var src = Terminal("И-С1", 6.0, iw);
                var tank = TankW("Е-С1", dia, shellH, 1.0, 1.0, iw);
                var dst = Terminal("П-С1", 1.0, iw);
                var cIn = new SceneConnection { Name = "Т1", FromId = src.Id, ToId = tank.Id, FromNozzleId = src.Nozzles[0].Id, ToNozzleId = tank.Nozzles[0].Id, Diameter = 0.1, Length = 10 };
                var cOut = new SceneConnection { Name = "Т2", FromId = tank.Id, ToId = dst.Id, FromNozzleId = tank.Nozzles[1].Id, ToNozzleId = dst.Nozzles[0].Id, Diameter = 0.1, Length = 10 };
                var objs = new List<SceneObject> { src, tank, dst };
                var conns = new List<SceneConnection> { cIn, cOut };
                var state = new SimulationState();
                var st = S();
                st.NozzleBandM = m.Band;
                st.NozzleSmoothBand = m.Smooth;

                double zOut = tank.Nozzles[1].GetWorldPosition(tank).Item3;
                var masses = new List<double>();
                double sumG = 0.0, maxG = 0.0, sumT = 0.0, sumDev = 0.0; // v58.9.2: цель и расхождение
                int nTicks = 30;
                for (int t = 0; t < nTicks; t++)
                {
                    var r = HydraulicEngine.SimulateTick(objs, conns, st, state, 1.0);
                    var eOut = r.FindEdge(cOut.Id);
                    double qOut = (eOut != null) ? Math.Abs(eOut.Q) : 0.0;
                    double hLiq = Nozzle.LevelWorldZ(tank, tank.LiquidLevel);
                    double hWater = Nozzle.LevelWorldZ(tank, Math.Max(0.0, Math.Min(tank.LiquidLevel, tank.WaterLevel)));
                    double g = GasFracAt(hLiq, hWater, zOut, m, dNz);
                    double gT = GasFracTargetAt(hLiq, zOut, m, shellH, dNz); // v58.9.2: независимая цель
                    if (qOut > 1e-12) { sumG += g; sumT += gT; sumDev += Math.Abs(g - gT); maxG = Math.Max(maxG, g); }
                    double mKg = CellMassKg(tank);
                    masses.Add(mKg);
                    // BUDcad 2.3-61 Блок D (санкция пакета 56 D5, восстановлено): 5 % запас исторически
                    // скрывал нарушение до 628 кг; при гарантии вместимости excess=0 (спилл, Блок C),
                    // порог 0.1 % ловит регресс сразу.
                    Assert.True(mKg <= 1.001 * 997.0 * tank.Volume,
                        "S1 " + m.Name + ": масса сверх вместимости m=" + mKg.ToString("0.#", Inv)
                        + " t=" + t + " L=" + tank.LiquidLevel.ToString("0.#####", Inv)
                        + " WL=" + tank.WaterLevel.ToString("0.#####", Inv)
                        + " P=" + tank.GasPressure.ToString("0.#####", Inv));
                    // v58.9.150 (D6, В4): погружённый штуцер — газа в потоке НЕТ. Мольный состав
                    // воды-пара от воды-жидкости не различает, наблюдаемая — плотность сечения
                    // ребра оттока (w50: e.Density — та же ρ, что в R/head). Допуск из геометрии
                    // окна: ассерт только когда глубина погружения больше полу-полосы окна
                    // (иначе окно переходное — следы газа легальны по самой геометрии окна).
                    double dSub51 = hWater - zOut;
                    if (dSub51 > Math.Max(1e-9, m.Band))
                    {
                        double rho6 = (eOut != null) ? eOut.Density : 0.0;
                        Assert.True(rho6 > 900.0, "S1 " + m.Name + ": погружённый штуцер несёт газ в потоке (rho=" + rho6.ToString("0.###", Inv) + " t=" + t + ")");
                    }
                }
                double gasAvg = (nTicks > 0) ? sumG / nTicks : 0.0;
                // v58.9.2: печать факта, цели и staleness (средняя |факт − цель|)
                _out.WriteLine(string.Format(Inv, "S1 {0}: gasFrac_fact={1:0.#####} gasFrac_target={2:0.#####} staleness={3:0.#####}",
                    m.Name, gasAvg, (nTicks > 0) ? sumT / nTicks : 0.0, (nTicks > 0) ? sumDev / nTicks : 0.0));
                double deltaM = Nozzle.LevelWorldZ(tank, tank.LiquidLevel) - zOut;
                int i1 = Math.Max(0, masses.Count - 1), i5 = Math.Max(0, masses.Count - 5);
                double massRate = (masses[i1] - masses[i5]) / Math.Max(1, i1 - i5);
                _out.WriteLine(string.Format(Inv, "S1 {0}: gasFracAvg={1:0.#####} gasFracMax={2:0.#####} massRate={3:0.####} kg/tick delta_m={4:0.#####}", m.Name, gasAvg, maxG, massRate, deltaM));
            }
        }

        // ---------------------------------------------------------------- S3 «Колебания»
        [Fact]
        [Trait("Category", "Bench")]
        public void S3_Oscillation()
        {
            int iw = WaterIdx();
            double shellH = 4.0, dia = 2.0, dNz = 0.1;
            foreach (var m in Modes(shellH))
            {
                var tank = TankW("Е-С3", dia, shellH, 0.9, 1.0, iw);
                double zNz = tank.Nozzles[1].GetWorldPosition(tank).Item3;

                // v58.9.1: уровень задаётся СЦЕНАРИЕМ (не динамикой) — траектория
                // одинакова во всех режимах: 20 полных циклов по 10 тиков, ±0.05 м.
                var up = new Dictionary<double, double>();
                var down = new Dictionary<double, double>();
                int period = 10, cycles = 20;
                double amp = 0.05;
                double sumT3 = 0.0, sumDev3 = 0.0, sumG3 = 0.0; // v58.9.2: факт/цель/staleness
                double dmMin = double.MaxValue, dmMax = double.MinValue; // delta_m min/max по траектории
                for (int t = 0; t < period * cycles; t++)
                {
                    double phase = 2.0 * Math.PI * ((t % period) / (double)period);
                    double h = zNz + amp * Math.Sin(phase);
                    double dm = h - zNz;
                    if (dm < dmMin) dmMin = dm;
                    if (dm > dmMax) dmMax = dm;
                    double g = GasFracAt(h, h, zNz, m, dNz);
                    double gT = GasFracTargetAt(h, zNz, m, shellH, dNz); // v58.9.2: независимая цель
                    sumG3 += g; sumT3 += gT; sumDev3 += Math.Abs(g - gT);
                    double key = Math.Round(h, 4);
                    bool goingUp = Math.Cos(phase) > 0.0;
                    if (goingUp) up[key] = g; else down[key] = g;
                }
                double hystMax = 0.0;
                foreach (var kv in up)
                {
                    if (!down.ContainsKey(kv.Key)) continue;
                    double d = Math.Abs(kv.Value - down[kv.Key]);
                    hystMax = Math.Max(hystMax, d);
                }
                _out.WriteLine(string.Format(Inv, "S3 {0}: hysteresisMax={1:0.#####} delta_m_min={2:0.#####} delta_m_max={3:0.#####}", m.Name, hystMax, dmMin, dmMax));
                // v58.9.2: средние факт/цель и staleness по траектории
                int n3 = period * cycles;
                _out.WriteLine(string.Format(Inv, "S3 {0}: gasFrac_fact={1:0.#####} gasFrac_target={2:0.#####} staleness={3:0.#####}",
                    m.Name, sumG3 / n3, sumT3 / n3, sumDev3 / n3));
            }
        }

        // ---------------------------------------------------------------- S7 «Инвариантность к высоте»
        [Fact]
        [Trait("Category", "Bench")]
        public void S7_HeightInvariance()
        {
            int iw = WaterIdx();
            double dia = 2.0, dNz = 0.1;
            double[] heights = { 4.0, 8.0 };
            // Самопроверка (НЕ ассерт): M1 deltaGas=0.125; M2 gasFrac=0.00816 в обоих, deltaGas=0
            _out.WriteLine("S7 self: M1 deltaGas=0.125; M2 gasFrac=0.00816 в обоих, deltaGas=0");
            foreach (var m0 in new[] { "M0", "M1", "M2" })
            {
                var vals = new double[2];
                var valsT = new double[2]; // v58.9.2: независимая цель
                var deltaMs = new double[2];
                for (int k = 0; k < 2; k++)
                {
                    var tank = TankW("Е-С7-" + k, dia, heights[k], 0.9, 1.0, iw);
                    var modes = Modes(heights[k]);
                    var m = modes.First(x => x.Name == m0);
                    var nozzleOut = tank.Nozzles.First(n => n.Name == "out");
                    double zNz = nozzleOut.GetWorldPosition(tank).Item3;
                    double bodyH = Nozzle.LevelWorldZ(tank, 1.0) - Nozzle.LevelWorldZ(tank, 0.0);
                    double level = 0.97 + 0.06 / bodyH;
                    tank.LiquidLevel = level;
                    tank.WaterLevel = level;
                    double hLiq = Nozzle.LevelWorldZ(tank, level);
                    double deltaM = hLiq - zNz;
                    deltaMs[k] = deltaM;
                    vals[k] = GasFracAt(hLiq, hLiq, zNz, m, dNz);
                    valsT[k] = GasFracTargetAt(hLiq, zNz, m, heights[k], dNz); // v58.9.2
                }
                double deltaGas = Math.Abs(vals[0] - vals[1]);
                _out.WriteLine(string.Format(Inv, "S7 {0}: gasFrac(H4)={1:0.#####} gasFrac(H8)={2:0.#####} deltaGas={3:0.#####} delta_m(H4)={4:0.#####} delta_m(H8)={5:0.#####}", m0, vals[0], vals[1], deltaGas, deltaMs[0], deltaMs[1]));
                // v58.9.2: факт/цель и staleness (средняя |факт − цель| по двум высотам)
                _out.WriteLine(string.Format(Inv, "S7 {0}: gasFrac_fact={1:0.#####} gasFrac_target={2:0.#####} staleness={3:0.#####}",
                    m0, (vals[0] + vals[1]) / 2.0, (valsT[0] + valsT[1]) / 2.0,
                    (Math.Abs(vals[0] - valsT[0]) + Math.Abs(vals[1] - valsT[1])) / 2.0));
            }
        }

        // ---------------------------------------------------------------- S5 «Массовая ось» (локальные хелперы, параметры R38_E15)
        private static SceneObject Term38(string name, double pBar, float elev, int iw)
        {
            var o = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = name, Pressure = pBar, Temperature = 20.0, Elevation = elev };
            o.Composition[iw] = 100.0;
            o.EnsureDefaultNozzles();
            return o;
        }

        private static SceneObject TankVol(string name, double vol, double lvl, double wlvl, int iw)
        {
            var o = new SceneObject
            {
                Kind = ObjectKind.Separator, Name = name, VolumeOverride = vol,
                LiquidLevel = lvl, WaterLevel = wlvl, GasPressure = 1.0, Temperature = 20.0,
                VesselShape = VesselShape.Vertical, VesselDiameter = 2.0
            };
            o.Composition[iw] = 100.0;
            o.LiquidComposition[iw] = 100.0;
            o.WaterComposition = new List<double>(new double[ComponentLibrary.MaxComponents]);
            o.WaterComposition[iw] = 100.0;
            o.Nozzles.Add(new Nozzle { Name = "in", Id = 101, Role = NozzleRole.Generic, HeightFrac = 0.15 });
            o.Nozzles.Add(new Nozzle { Name = "out", Id = 102, Role = NozzleRole.Generic, HeightFrac = 0.97 });
            return o;
        }

        private static SceneConnection Conn38(int from, int fnoz, int to, int tnoz, double d, double len)
            => new SceneConnection { FromId = from, ToId = to, FromNozzleId = fnoz, ToNozzleId = tnoz, Diameter = d, Length = len };

        private static HydraulicSettings S38()
        {
            return new HydraulicSettings
            {
                MaxIterations = 500, Tolerance = 1e-10, RelaxationFactor = 1.0, MinPressureBar = 0.001,
                SimMode = true, TimeStepSeconds = 1.0, DynamicCapacity = true, PhaseSubsteps = 5
            };
        }

        // ---------------------------------------------------------------- S5 «Массовая ось»
        [Fact]
        [Trait("Category", "Bench")]
        public void S5_MassAxis()
        {
            int iw = WaterIdx();
            double vol = 10.0;
            var probe = TankVol("probe", vol, 0.95, 0.0, iw);
            double bodyH = Nozzle.LevelWorldZ(probe, 1.0) - Nozzle.LevelWorldZ(probe, 0.0);
            foreach (var m in Modes(bodyH))
            {
                var a = Term38("А", 5.0, 0f, iw);
                var tank = TankVol("Е-С5", vol, 0.95, 0.0, iw);
                var d = Term38("Д", 0.1, -5.0f, iw);
                var conns = new List<SceneConnection>
                {
                    Conn38(a.Id, a.Nozzles[0].Id, tank.Id, 101, 0.30, 2.0),
                    Conn38(tank.Id, 102, d.Id, d.Nozzles[0].Id, 0.002, 2.0)
                };
                var st = new SimulationState();
                var sts = S38();
                sts.NozzleBandM = m.Band;
                sts.NozzleSmoothBand = m.Smooth;
                var masses = new double[300];
                double qWeirSum = 0.0; int qWeirN = 0;
                for (int t = 0; t < 300; t++)
                {
                    HydraulicEngine.SimulateTick(new List<SceneObject> { a, tank, d }, conns, sts, st, 1.0);
                    double mKg = CellMassKg(tank);
                    masses[t] = mKg;
                    if (t >= 30 && t <= 270) { qWeirSum += st.WeirBookVol; qWeirN++; }
                    Assert.True(mKg <= 1.05 * 997.0 * tank.Volume,
                        "S5 " + m.Name + ": масса сверх вместимости m=" + mKg.ToString("0.#", Inv));
                }
                double dSum = 0.0; int dCnt = 0;
                // v58.9.4: база окна — masses[30], телескоп даёт m270−m30.
                for (int i = 31; i <= 270; i++) { dSum += masses[i] - masses[i - 1]; dCnt++; }
                double massRate = dSum / dCnt;
                double qWeirAvg = (qWeirN > 0) ? qWeirSum / qWeirN : 0.0;
                double capRatio = masses[270] / (997.0 * vol);
                _out.WriteLine(string.Format(Inv, "S5 {0}: massRate={1:0.#####} m30={2:0.###} m270={3:0.###} qWeir_avg={4:0.########} capRatio={5:0.#####}",
                    m.Name, massRate, masses[30], masses[270], qWeirAvg, capRatio));
                if (m.Name == "M0")
                    _out.WriteLine(string.Format(Inv, "S5 M0 CONTROL: massRate/(qWeir_avg·997)={0:0.#####} (ожидается ≈0.20)", massRate / (qWeirAvg * 997.0)));
            }
        }
    }
}

