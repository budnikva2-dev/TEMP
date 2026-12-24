
﻿using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // v58.9.150 (D5-диагностика): сцена Д97б — почему поток нулевой (flux_int=0, dM_pipe=0).
    // Эталон D97b не трогается; это отдельный пробник с покомпонентным замером тиков.
    public class D97bProbeTests
    {
        internal static int IdxOf(string name)
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            for (int i = 0; i < ComponentLibrary.MaxComponents; i++)
                if (string.Equals(ComponentLibrary.NameAt(i), name, StringComparison.OrdinalIgnoreCase)) return i;
            throw new InvalidOperationException("нет компонента: " + name);
        }

        private static SceneObject Sep(string name, double level, double pPad, int iw, int ig)
        {
            var o = new SceneObject
            {
                Kind = ObjectKind.Separator, Name = name, VesselShape = VesselShape.Vertical,
                VesselDiameter = 1.5, HeightOverride = 6.0f, LiquidLevel = level, WaterLevel = level,
                GasPressure = pPad, Temperature = 20.0, Elevation = 0.0f
            };
            o.Composition[iw] = 100.0;
            o.LiquidComposition[iw] = 100.0;
            o.VaporComposition[ig] = 100.0;
            o.WaterComposition = new List<double>(new double[ComponentLibrary.MaxComponents]);
            o.WaterComposition[iw] = 100.0;
            o.Nozzles.Clear();
            o.Nozzles.Add(new Nozzle { Name = "top94", Id = 9401, Role = NozzleRole.Generic, HeightFrac = 0.95f, Diameter = 0.05, MaxConnections = int.MaxValue });
            o.Nozzles.Add(new Nozzle { Name = "bot94", Id = 9402, Role = NozzleRole.Generic, HeightFrac = 0.05f, Diameter = 0.05, MaxConnections = int.MaxValue });
            return o;
        }

        private static SceneObject Term(string name, double pBar, int comp)
        {
            var o = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = name, Pressure = pBar, Temperature = 20.0 };
            o.Composition[comp] = 100.0;
            o.Nozzles.Clear();
            o.Nozzles.Add(new Nozzle { Name = "main", Id = 900, Role = NozzleRole.TerminalMain, HeightFrac = 0.5f, Diameter = 0.1, MaxConnections = int.MaxValue });
            return o;
        }

        private static SceneConnection Pipe(string name, SceneObject from, Nozzle nf, SceneObject to, Nozzle nt, double d, double len)
            => new SceneConnection
            {
                Name = name, FromId = from.Id, ToId = to.Id, FromNozzleId = nf.Id, ToNozzleId = nt.Id,
                Diameter = d, Length = len, FrictionFactor = 0.02, Roughness = 2e-4, TrackByTrace = false
            };

        private static HydraulicSettings St() => new HydraulicSettings
        {
            MaxIterations = 500, Tolerance = 1e-10, RelaxationFactor = 1.0,
            MinPressureBar = 0.001, AmbientTemperature = 20.0,
            SimMode = true, TimeStepSeconds = 1.0, DynamicCapacity = true, PipeInventory = true,
            AddNoise = false
        };

        [Fact]
        public void K8_Reverse_Probe()
        {
            int iw = IdxOf("Вода"); int im = IdxOf("Метан");
            var sep = Sep("К8р", 0.50, 1.0, iw, im);
            var src = Term("К8р-низ", 0.2, iw);
            var dst = Term("К8р-выс", 5.0, iw);
            var cIn = Pipe("К8р-вход", src, src.Nozzles[0], sep, sep.Nozzles.First(n => n.Name == "top94"), 0.006, 5.0);
            var cOut = Pipe("К8р-выход", sep, sep.Nozzles.First(n => n.Name == "bot94"), dst, dst.Nozzles[0], 0.015, 5.0);
            var objs = new List<SceneObject> { src, sep, dst };
            var conns = new List<SceneConnection> { cIn, cOut };
            var st = St(); st.TimeStepSeconds = 1.0;
            var state = new SimulationState();
            double mApp0 = double.NaN;
            bool revAll = true; bool growAll = true; double mPrev = double.NaN;
            var dump = new System.Text.StringBuilder();
            for (int t = 1; t <= 20; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, st, state, 1.0);
                double mw = ComponentLibrary.Items[iw].MolarMass;
                double mApp = 0; double[] mol;
                if (state.ObjectMoles.TryGetValue(sep.Id, out mol) && mol != null && iw < mol.Length) mApp = mol[iw] * mw;
                if (t == 1) mApp0 = mApp;
                var eI = r.FindEdge(cIn.Id); var eO = r.FindEdge(cOut.Id);
                if (!(eI != null && eI.Q < 0 && eO != null && eO.Q < 0)) revAll = false;
                if (t > 1 && mApp + 1e-9 < mPrev) growAll = false;
                mPrev = mApp;
                string xf = "-";
                if (state.PipeInventories.TryGetValue(cOut.Id, out var pinv) && pinv != null && pinv.X != null && pinv.Cells > 0)
                {
                    var x0 = pinv.X[0]; var xl = pinv.X[pinv.Cells - 1];
                    xf = string.Format("K={0} X0w={1:0.####} XLw={2:0.####} eQ={3:0.########} eMw={4:0.####}",
                        pinv.Cells, x0[iw], xl[iw], eO != null ? eO.Q : double.NaN,
                        (eO != null && eO.MoleFractions != null) ? eO.MoleFractions[iw] : double.NaN);
                }
                dump.Append(string.Format("t={0} mApp={1:0.####} dM={2:0.####} Qin={3:0.########} Qout={4:0.########} {5}\n",
                    t, mApp, mApp - mApp0, eI != null ? eI.Q : double.NaN, eO != null ? eO.Q : double.NaN, xf));
            }
            System.IO.File.WriteAllText(System.AppContext.BaseDirectory + "k8_reverse.txt", dump.ToString());
            Assert.True(revAll && growAll, "K8 reverse broken: revAll=" + revAll + " growAll=" + growAll + " | " + dump.ToString());
        }
        [Fact]
        public void D97b_Probe_ZeroFlow()
        {
            int iw = IdxOf("Вода"); int im = IdxOf("Метан");
            var sb = new System.Text.StringBuilder();
            var traceSb = new System.Text.StringBuilder(); // v58.9.156 (диагностика гейта): маркеры следа по тикам
            bool lvlOk = true;
            foreach (double dt in new[] { 1.0 })
            {
                var sep = Sep("ПРОБ", 0.50, 1.0, iw, im);
                var src = Term("ИСТ", 1.2, iw);
                var dst = Term("ПРИ", 0.2, iw);
                var cIn = Pipe("ВХОД", src, src.Nozzles[0], sep, sep.Nozzles.First(n => n.Name == "top94"), 0.006, 5.0);
                var cOut = Pipe("ВЫХОД", sep, sep.Nozzles.First(n => n.Name == "bot94"), dst, dst.Nozzles[0], 0.015, 5.0);
                var objs = new List<SceneObject> { src, sep, dst };
                var conns = new List<SceneConnection> { cIn, cOut };
                var st = St(); st.TimeStepSeconds = dt;
                var state = new SimulationState();
                sb.Append("dt=").Append(dt).Append('\n');
                for (int t = 1; t <= 15; t++)
                {
                    var r = HydraulicEngine.SimulateTick(objs, conns, st, state, dt);
                    foreach (var mk2 in TechScheme.GgaSolver.TempD97bTrace.Lines)
                        if (mk2.StartsWith("tp_lim_") || mk2.StartsWith("PADSUB") || mk2.StartsWith("tp_f59") || mk2.StartsWith("tp_alphaused"))
                            traceSb.AppendLine("t=" + t + " MK " + mk2);
                    sb.Append("t=").Append(t)
                      .Append(" lvl=").Append(sep.LiquidLevel.ToString("0.#####"))
                      .Append(" Ppad=").Append(sep.GasPressure.ToString("0.#####"))
                      .Append(" WaterMass=").Append(sep.WaterMass.ToString("0.##"))
                      .Append(" LiquidMass=").Append(sep.LiquidMass.ToString("0.##"))
                      .Append(" VaporMass=").Append(sep.VaporMass.ToString("0.####"))
                      .Append(" padInert=").Append(state.PadInertMoles.TryGetValue(sep.Id, out var ni) ? ni.ToString("0.####E+00") : "-");
                    foreach (var e in r.Edges)
                    {
                        sb.Append(" | E").Append(e.ConnId >= 0 ? e.ConnName : e.ConnId.ToString())
                          .Append(" Q=").Append(e.Q.ToString("0.######E+00"))
                          .Append(" Dp=").Append(e.Dp.ToString("0.###E+00"))
                          .Append(" rho=").Append(e.Density.ToString("0.#"))
                          .Append(" xW=").Append((e.MoleFractions != null && e.MoleFractions.Length > iw) ? e.MoleFractions[iw].ToString("0.###") : "-")
                          .Append(" R=").Append(e.R.ToString("0.###E+00"))
                          .Append(" unprim=").Append(e.UnprimedDiag ? "1" : "0")
                          .Append(" weirQ=").Append(e.WeirQ.ToString("0.###E+00"))
                          .Append(" inv=").Append(e.InventoryUpdated ? "1" : "0");
                    }
                    foreach (var n in r.Nodes)
                        sb.Append(" | N").Append(n.Key).Append(" P=").Append(n.Pressure.ToString("0.####"))
                          .Append(" iso=").Append(n.Isolated ? "1" : "0");
                    if (!(sep.LiquidLevel >= -1e-9 && sep.LiquidLevel <= 1.0 + 1e-9)) lvlOk = false;
                    sb.Append(" | pipes=").Append(state.PipeInventories.Count);
                    sb.Append('\n');
                }
            }
            string path = System.AppContext.BaseDirectory + "d97b_probe.txt";
            System.IO.File.WriteAllText(path, sb.ToString());
            string trpath = System.AppContext.BaseDirectory + "d97b_trace.txt";
            System.IO.File.WriteAllText(trpath, traceSb.ToString()); // v58.9.156: след по тикам (маркеры гейта/PADSUB)
            Assert.True(lvlOk, "ZeroFlow: LiquidLevel вне [0,1]");
        }

        [Fact]
        public void D97b_Start50()
        {
            int iw = IdxOf("\u0412\u043e\u0434\u0430"); int im = IdxOf("\u041c\u0435\u0442\u0430\u043d");
            double mw = ComponentLibrary.Items[iw].MolarMass;
            Func<double[], double> wW = (x) =>
            {
                if (x == null) return 0.0;
                double num = 0, den = 0;
                for (int i = 0; i < x.Length && i < ComponentLibrary.Items.Count; i++)
                { double m = x[i] * ComponentLibrary.Items[i].MolarMass; den += m; if (i == iw) num += m; }
                return den > 1e-12 ? num / den : 0.0;
            };
            var sep = Sep("\u041497\u0431", 0.50, 1.0, iw, im);
            var src = Term("\u041497\u0431-\u0438\u0441\u0442", 1.2, iw);
            var dst = Term("\u041497\u0431-\u043f\u0440\u0438", 0.2, iw);
            var cIn = Pipe("\u041497\u0431-\u0432\u0445\u043e\u0434", src, src.Nozzles[0], sep, sep.Nozzles.First(n => n.Name == "top94"), 0.006, 5.0);
            var cOut = Pipe("\u041497\u0431-\u0432\u044b\u0445\u043e\u0434", sep, sep.Nozzles.First(n => n.Name == "bot94"), dst, dst.Nozzles[0], 0.015, 5.0);
            var objs = new List<SceneObject> { src, sep, dst };
            var conns = new List<SceneConnection> { cIn, cOut };
            var st = St(); st.TimeStepSeconds = 1.0;
            var state = new SimulationState();
            double mApp0 = double.NaN;
            double fluxInt = 0.0; double residCum = 0.0; double d60 = double.NaN;
            var sb = new System.Text.StringBuilder();
            var traceSb = new System.Text.StringBuilder();
            sb.Append("D97b \u0441\u0442\u0430\u0440\u0442 3000 \u0442\u0438\u043a\u043e\u0432 dt=1: \u043c\u043e\u043b\u0438 \u0430\u043f\u043f\u0430\u0440\u0430\u0442\u0430/\u0442\u0440\u0443\u0431\u044b + \u043f\u043e\u0442\u043e\u043a \u043f\u043e \u0440\u0451\u0431\u0440\u0430\u043c (Q, rho, wW)\n");
            for (int t = 1; t <= 3000; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, st, state, 1.0);
                double mApp = 0; double[] mol;
                if (state.ObjectMoles.TryGetValue(sep.Id, out mol) && mol != null && iw < mol.Length) mApp = mol[iw] * mw;
                double mPipe = 0;
                foreach (var kv in state.PipeInventories)
                {
                    var pi = kv.Value;
                    if (pi == null || pi.X == null || pi.Rho == null) continue;
                    for (int c2 = 0; c2 < pi.Cells && c2 < pi.X.Length && c2 < pi.Rho.Length; c2++)
                    {
                        double[] x = pi.X[c2];
                        if (x == null || iw >= x.Length) continue;
                        double mAvg = 0;
                        for (int i = 0; i < x.Length && i < ComponentLibrary.Items.Count; i++) mAvg += x[i] * ComponentLibrary.Items[i].MolarMass;
                        if (mAvg <= 1e-9) continue;
                        mPipe += (pi.Rho[c2] * pi.CellVolume / mAvg) * x[iw] * mw;
                    }
                }
                if (t == 1) mApp0 = mApp;
                if (t == 60) d60 = mApp - mApp0;
                if (t <= 3)
                {
                    foreach (var kv3 in state.PipeInventories)
                    {
                        var pi3 = kv3.Value; if (pi3 == null || pi3.Rho == null) continue;
                        sb.Append("t=").Append(t).Append(" INV conn=").Append(kv3.Key)
                          .Append(" cells=").Append(pi3.Cells);
                        for (int c3 = 0; c3 < pi3.Cells && c3 < pi3.Rho.Length; c3++)
                        {
                            sb.Append(" R").Append(c3).Append("=").Append(pi3.Rho[c3].ToString("0.###"));
                            if (pi3.X != null && c3 < pi3.X.Length && pi3.X[c3] != null && iw < pi3.X[c3].Length)
                                sb.Append(" XW").Append(c3).Append("=").Append(pi3.X[c3][iw].ToString("0.####"));
                        }
                        sb.Append('\n');
                    }
                }
                var eIn = r.FindEdge(cIn.Id);
                var eOut = r.FindEdge(cOut.Id);
                double flux = 0;
                if (eIn != null) flux += eIn.Q * eIn.Density * wW(eIn.MoleFractions);
                if (eOut != null) flux -= eOut.Q * eOut.Density * wW(eOut.MoleFractions);
                if (t <= 20) sb.Append("t=").Append(t).Append(" QIN=").Append(eIn != null ? eIn.Q.ToString("0.########") : "n/a").Append(" QOUT=").Append(eOut != null ? eOut.Q.ToString("0.########") : "n/a").Append('\n');
                fluxInt += flux; residCum = (mApp - mApp0) - fluxInt;
                bool chk = (t <= 60) || (t == 100) || (t == 300) || (t == 1000) || (t == 2000) || (t == 3000);
                if (chk) sb.Append("t=").Append(t)
                  .Append(" mApp=").Append(mApp.ToString("0.#####"))
                  .Append(" dMapp=").Append((mApp - mApp0).ToString("0.#####"))
                  .Append(" mPipe=").Append(mPipe.ToString("0.####"))
                  .Append(" flux=").Append(flux.ToString("0.########"))
                  .Append(" | in: Q=").Append(eIn != null ? eIn.Q.ToString("0.########") : "n/a")
                  .Append(" rho=").Append(eIn != null ? eIn.Density.ToString("0.###") : "n/a")
                  .Append(" wW=").Append(eIn != null ? wW(eIn.MoleFractions).ToString("0.####") : "n/a")
                  .Append(" | out: Q=").Append(eOut != null ? eOut.Q.ToString("0.########") : "n/a")
                  .Append(" rho=").Append(eOut != null ? eOut.Density.ToString("0.###") : "n/a")
                  .Append(" wW=").Append(eOut != null ? wW(eOut.MoleFractions).ToString("0.####") : "n/a")
                  .Append('\n');
                if (chk) sb.Append("t=").Append(t).Append(" SUM flux_int=").Append(fluxInt.ToString("0.#####")).Append(" resid_cum=").Append(residCum.ToString("0.#####")).Append('\n');
                foreach (var mk2 in TechScheme.GgaSolver.TempD97bTrace.Lines)
                    if (mk2.StartsWith("PADSUB") || mk2.StartsWith("tp_lim_") || mk2.StartsWith("tp_alphaused"))
                        traceSb.AppendLine("t=" + t + " MK " + mk2);
            }
            string path = System.AppContext.BaseDirectory + "d97b_start50.txt";
            System.IO.File.WriteAllText(path, sb.ToString());
            string trpath = System.AppContext.BaseDirectory + "d97b_start50_trace.txt";
            System.IO.File.WriteAllText(trpath, traceSb.ToString());
            Assert.True(!double.IsNaN(d60) && Math.Abs(d60 - (-56.68114)) < 0.05, "Start50 dMapp(t=60)=" + d60.ToString("0.#####") + " expect -56.68114"); // v58.9.158 (в-фикс 20.12): эталон смоука обновлён по правке «слитой ветви — штуцер стороны объекта»: реверс у слитого узла теперь списывается (закон), дМапп за 60 тиков сдвинулся на +0.356 кг — см. ПСР 0А17
        }

        [Fact]
        public void Sh2c_NoneConsistent_MixRho()
        {
            // Ш2'c ветка "ни один согласован": dP=0 и dz=0 => dpA2c=0 (>0 false), dpB2c=0 (<0 false) => смесь (rhoA+rhoB)/2
            int iw = IdxOf("\u0412\u043e\u0434\u0430"); int im = IdxOf("\u041c\u0435\u0442\u0430\u043d");
            var a = Sep("S2A", 0.50, 1.02, iw, im);
            var b = Sep("S2B", 0.00, 1.02, iw, im);
            var c = Pipe("S2pipe", a, a.Nozzles.First(x => x.Name == "bot94"), b, b.Nozzles.First(x => x.Name == "bot94"), 0.02, 5.0);
            var objs = new List<SceneObject> { a, b };
            var conns = new List<SceneConnection> { c };
            var st = St(); st.TimeStepSeconds = 1.0;
            var state = new SimulationState();
            var r = HydraulicEngine.SimulateTick(objs, conns, st, state, 1.0);
            var e = r.FindEdge(c.Id);
            Assert.NotNull(e);
            Assert.True(e.DensityHyd > 450.0 && e.DensityHyd < 545.0,
                "Sh2c none-consistent: DensityHyd=" + (e == null ? double.NaN : e.DensityHyd).ToString("0.###") + " expected mixture (997+~0.7)/2 ~ 498.9");
        }
    }
    // ВРЕМЕННЫЕ ПРОБНИКИ (снимаются после разбора): E15 неслитая сцена + G7 покомпонентный баланс
    public class E15NewProbeTests
    {
        private static SceneObject E15Term(string name, double pBar, float elev, int iw)
        {
            var o = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = name, Pressure = pBar, Temperature = 20.0, Elevation = elev };
            o.Composition[iw] = 1.0;
            o.EnsureDefaultNozzles();
            return o;
        }
        private static SceneObject E15Tank(string name, double vol, double lvl, int iw)
        {
            var o = new SceneObject { Kind = ObjectKind.Separator, Name = name, VolumeOverride = vol, LiquidLevel = lvl, WaterLevel = 0.0, GasPressure = 1.0, Temperature = 20.0, VesselShape = VesselShape.Vertical, VesselDiameter = 2.0 };
            o.Composition[iw] = 100.0;
            o.LiquidComposition[iw] = 100.0;
            o.WaterComposition = new List<double>(new double[ComponentLibrary.MaxComponents]);
            o.WaterComposition[iw] = 100.0;
            o.Nozzles.Add(new Nozzle { Name = "in", Id = 101, Role = NozzleRole.Generic, HeightFrac = 0.15 });
            o.Nozzles.Add(new Nozzle { Name = "out", Id = 102, Role = NozzleRole.Generic, HeightFrac = 0.97 });
            o.Nozzles.Add(new Nozzle { Name = "drain", Id = 103, Role = NozzleRole.Generic, HeightFrac = 0.05 });
            return o;
        }

        [Fact]
        public void E15_NewProbe_Inv()
        {
            int iw = D97bProbeTests.IdxOf("\u0412\u043e\u0434\u0430");
            var a = E15Term("A38", 5.0, 0f, iw);
            var sep = E15Tank("C38", 10.0, 0.90, iw);
            var d = E15Term("D38", 0.1, -5.0f, iw);
            var conns = new List<SceneConnection>
            {
                new SceneConnection { FromId = a.Id, ToId = sep.Id, FromNozzleId = a.Nozzles[0].Id, ToNozzleId = 101, Diameter = 0.30, Length = 2.0 },
                new SceneConnection { FromId = sep.Id, ToId = d.Id, FromNozzleId = 102, ToNozzleId = d.Nozzles[0].Id, Diameter = 0.002, Length = 2.0 }
            };
            var st = new SimulationState();
            var sb = new System.Text.StringBuilder();
            double mPrev = double.NaN;
            for (int t = 0; t < 40; t++)
            {
                var r = HydraulicEngine.SimulateTick(new List<SceneObject> { a, sep, d }, conns,
                    new HydraulicSettings { MaxIterations = 500, Tolerance = 1e-10, RelaxationFactor = 1.0, MinPressureBar = 0.001, SimMode = true, TimeStepSeconds = 1.0, DynamicCapacity = true, PhaseSubsteps = 5 }, st, 1.0);
                var eIn = r.Edges.FirstOrDefault(e2 => e2.ConnId == conns[0].Id);
                var eOut = r.Edges.FirstOrDefault(e2 => e2.ConnId == conns[1].Id);
                double m = Math.Max(0.0, sep.LiquidMass) + Math.Max(0.0, sep.WaterMass) + Math.Max(0.0, sep.VaporMass);
                double inF = 0.0, outF = 0.0;
                if (eIn != null) { if (eIn.Q > 0) inF += eIn.Q * eIn.Density; else outF += (-eIn.Q) * eIn.Density; }
                if (eOut != null) { if (eOut.Q > 0) outF += eOut.Q * eOut.Density; else inF += (-eOut.Q) * eOut.Density; }
                double dAct = m - mPrev; double dExp = inF - outF;
                double vg = 10.0 * (1.0 - sep.LiquidLevel);
                double npad = vg > 1e-12 ? sep.GasPressure * 1e5 * vg / (8.314 * 293.15) : -1.0;
                if (t > 0) sb.AppendLine(string.Format("tick {0}: m={1:0.#####} dAct={2:0.#####} dExp={3:0.#####} RESID={4:0.#####} Qin={5:0.######} Qout={6:0.######} rhoIn={7:0.##} rhoOut={8:0.##} lvl={9:0.####} Ppad={10:0.####} Vg={11:0.######} nPad={12:0.#######} weirQ={13:0.######} Wbv={14:0.########}",
                    t, m, dAct, dExp, dAct - dExp, (eIn != null ? eIn.Q : 0), (eOut != null ? eOut.Q : 0),
                    (eIn != null ? eIn.Density : 0), (eOut != null ? eOut.Density : 0), sep.LiquidLevel,
                    sep.GasPressure, vg, npad, (eOut != null ? eOut.WeirQ : 0), st.WeirBookVol));
                mPrev = m;
            }
            System.IO.File.WriteAllText(System.IO.Path.Combine(System.AppContext.BaseDirectory, "R38_E15_new.txt"), sb.ToString());
            Assert.True(true, sb.ToString());
        }
    }

    public class G7NewProbeTests
    {
        // BUDcad 2.3-59 Блок 1 (TEMP-DIAG снят по З6 после атрибуции): пробник G59_TTvN_Probe
        // выполнил задачу — установлено: AcceptedMol (приток) точен (== claim·k74·keep67),
        // TickTransferMass несёт МАССЫ (кг), эталон G7 переведён на фактический перенос (TT/ledger).

        private static void SetC(SceneObject o, int idx, double percent)
        {
            o.Composition[idx] = percent; o.LiquidComposition[idx] = percent; o.VaporComposition[idx] = percent;
        }
        private static SceneObject G7Sep(int tolIdx)
        {
            var o = new SceneObject { Kind = ObjectKind.Separator, Name = "C-R34", VolumeOverride = 10.0, LiquidLevel = 0.0, GasPressure = 1.0, Temperature = 25.0 };
            o.Nozzles.Add(new Nozzle { Name = "in", Id = 101, Role = NozzleRole.Generic, HeightFrac = 0.15 });
            o.Nozzles.Add(new Nozzle { Name = "out", Id = 102, Role = NozzleRole.Generic, HeightFrac = 0.50 });
            o.Nozzles.Add(new Nozzle { Name = "drain", Id = 103, Role = NozzleRole.Generic, HeightFrac = 0.05 });
            SetC(o, tolIdx, 100.0);
            return o;
        }

        [Fact]
        public void G7_NewProbe_Inv()
        {
            int itol = D97bProbeTests.IdxOf("\u0422\u043e\u043b\u0443\u043e\u043b");
            var sep = G7Sep(itol);
            var kt1 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "In", Pressure = 2.0, Temperature = 20.0 };
            kt1.EnsureDefaultNozzles(); SetC(kt1, itol, 90.0);
            var kt2 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Out", Pressure = 1.0, Temperature = 20.0 };
            kt2.EnsureDefaultNozzles();
            var conns = new List<SceneConnection> {
                new SceneConnection { FromId = kt1.Id, ToId = sep.Id, FromNozzleId = kt1.Nozzles.First().Id, ToNozzleId = 101, Diameter = 0.02, Length = 3.0 },
                new SceneConnection { FromId = sep.Id, ToId = kt2.Id, FromNozzleId = 102, ToNozzleId = kt2.Nozzles.First().Id, Diameter = 0.08, Length = 3.0 } };
            var st = new SimulationState();
            var settings = new HydraulicSettings { MaxIterations = 500, Tolerance = 1e-10, RelaxationFactor = 1.0, MinPressureBar = 0.001, SimMode = true, TimeStepSeconds = 1.0, DynamicCapacity = true, PhaseSubsteps = 5 };
            var sb = new System.Text.StringBuilder();
            double Nprev = double.NaN; double sumIn = 0.0, sumOut = 0.0;
            for (int t = 0; t < 30; t++)
            {
                var r = HydraulicEngine.SimulateTick(new List<SceneObject> { sep, kt1, kt2 }, conns, settings, st, 1.0);
                var e1 = r.Edges.FirstOrDefault(e => e.ConnId == conns[0].Id);
                var e2 = r.Edges.FirstOrDefault(e => e.ConnId == conns[1].Id);
                st.ObjectMoles.TryGetValue(sep.Id, out var Nvec);
                double nt = (Nvec != null && itol < Nvec.Length) ? Nvec[itol] : 0.0;
                double q1 = e1 != null ? e1.Q : 0.0, q2 = e2 != null ? e2.Q : 0.0;
                if (e1 != null && e1.Q != 0.0 && e1.MoleFractions != null)
                {
                    double mAvg = 0.0;
                    for (int i = 0; i < ComponentLibrary.MaxComponents && i < e1.MoleFractions.Length; i++)
                        if (e1.MoleFractions[i] > 1e-12 && i < ComponentLibrary.Items.Count) mAvg += e1.MoleFractions[i] * ComponentLibrary.Items[i].MolarMass;
                    if (mAvg > 1e-12)
                    {
                        double kmol = Math.Abs(e1.Q) * Math.Max(1e-9, e1.Density) / mAvg;
                        double frac = itol < e1.MoleFractions.Length ? e1.MoleFractions[itol] : 0.0;
                        if (e1.Q > 0) sumIn += kmol * frac; else sumOut -= kmol * frac;
                    }
                }
                if (e2 != null && e2.Q != 0.0 && e2.MoleFractions != null)
                {
                    double mAvg = 0.0;
                    for (int i = 0; i < ComponentLibrary.MaxComponents && i < e2.MoleFractions.Length; i++)
                        if (e2.MoleFractions[i] > 1e-12 && i < ComponentLibrary.Items.Count) mAvg += e2.MoleFractions[i] * ComponentLibrary.Items[i].MolarMass;
                    if (mAvg > 1e-12)
                    {
                        double kmol = Math.Abs(e2.Q) * Math.Max(1e-9, e2.Density) / mAvg;
                        double frac = itol < e2.MoleFractions.Length ? e2.MoleFractions[itol] : 0.0;
                        if (e2.Q > 0) sumOut += kmol * frac; else sumIn -= kmol * frac;
                    }
                }
                double dN = nt - Nprev;
                if (t > 0) sb.AppendLine(string.Format("tick {0}: N={1:0.########} dN={2:0.########} SIN={3:0.########} SOUT={4:0.########} RESID={5:0.########} q1={6:0.#######} q2={7:0.#######} lvl={8:0.####} weirQ={9:0.######} Ppad={10:0.####}",
                    t, nt, dN, sumIn, sumOut, nt - sumIn + sumOut, q1, q2, sep.LiquidLevel, (e2 != null ? e2.WeirQ : 0), sep.GasPressure));
                Nprev = nt;
            }
            System.IO.File.WriteAllText(System.IO.Path.Combine(System.AppContext.BaseDirectory, "R34_G7_new.txt"), sb.ToString());
            Assert.True(true, sb.ToString());
        }
    }

    // ВРЕМЕННЫЙ ПРОБНИК (снимается после разбора): E12-сцена с HeightOverride (вопрос (ж) + гипотеза Ppad-выброса)
    public class E12NewProbeTests
    {
        private static System.Text.StringBuilder _traceSb;
        private static void SetCW(SceneObject o, int idx, double percent)
        {
            o.Composition[idx] = percent;
            o.LiquidComposition[idx] = percent;
            o.WaterComposition = new List<double>(new double[ComponentLibrary.MaxComponents]);
            o.WaterComposition[idx] = percent;
        }
        private static SceneObject T38(string name, double vol, double lvl, int iw, double ho)
        {
            var o = new SceneObject { Kind = ObjectKind.Separator, Name = name, VolumeOverride = vol, LiquidLevel = lvl, WaterLevel = 0.0, GasPressure = 1.0, Temperature = 20.0, VesselShape = VesselShape.Vertical, VesselDiameter = 2.0 };
            if (ho > 0) o.HeightOverride = (float)ho;
            SetCW(o, iw, 100.0);
            o.Nozzles.Add(new Nozzle { Name = "in", Id = 101, Role = NozzleRole.Generic, HeightFrac = 0.15 });
            o.Nozzles.Add(new Nozzle { Name = "out", Id = 102, Role = NozzleRole.Generic, HeightFrac = 0.97 });
            o.Nozzles.Add(new Nozzle { Name = "drain", Id = 103, Role = NozzleRole.Generic, HeightFrac = 0.05 });
            return o;
        }
        private static SceneObject Trm(string name, double pBar, float elev, int iw)
        {
            var o = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = name, Pressure = pBar, Temperature = 20.0, Elevation = elev };
            o.Composition[iw] = 1.0;
            o.EnsureDefaultNozzles();
            return o;
        }
        private static void Run(string tag, int iw, float ho, int ticks, float inD, float drainD, double startLvl, System.Text.StringBuilder sb)
        {
            var sep = T38("C42", 10.0, startLvl, iw, ho);
            var a = Trm("A42", 2.0, 0f, iw);
            var d = Trm("D42", 0.1, -5.0f, iw);
            var conns = new List<SceneConnection>
            {
                new SceneConnection { FromId = a.Id, ToId = sep.Id, FromNozzleId = a.Nozzles[0].Id, ToNozzleId = 101, Diameter = inD, Length = 5.0 },
                new SceneConnection { FromId = sep.Id, ToId = d.Id, FromNozzleId = 103, ToNozzleId = d.Nozzles[0].Id, Diameter = drainD, Length = 2.0 }
            };
            var st = new SimulationState();
            var objs = new List<SceneObject> { a, sep, d };
            var settings = new HydraulicSettings { MaxIterations = 500, Tolerance = 1e-10, RelaxationFactor = 1.0, MinPressureBar = 0.001, SimMode = true, TimeStepSeconds = 1.0, DynamicCapacity = true, PhaseSubsteps = 5, DebugTraces = tag.Contains("FULL90") };
            if (_traceSb == null) _traceSb = new System.Text.StringBuilder();
            double mPrev = double.NaN;
            for (int t = 1; t <= ticks; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, settings, st, 1.0);
                var padN = r.Nodes.FirstOrDefault(nn => nn.ObjId == sep.Id && nn.IsVesselPad);
                if (t <= 5)
                {
                    foreach (var mkE in TechScheme.GgaSolver.TempD97bTrace.Lines)
                        if (mkE.StartsWith("PADSUB") || mkE.StartsWith("tp_f51") || mkE.StartsWith("tp_f59") || mkE.StartsWith("tp_lim_") || mkE.StartsWith("tp_alphaused") || mkE.StartsWith("preprop") || mkE.StartsWith("endsolve") || mkE.StartsWith("end-q") || mkE.StartsWith("write ") || mkE.StartsWith("tp_zero"))
                            _traceSb.AppendLine(tag + " t=" + t + " MK " + mkE);
                }
                var eIn = r.Edges.FirstOrDefault(e2 => e2.ConnId == conns[0].Id);
                var eOut = r.Edges.FirstOrDefault(e2 => e2.ConnId == conns[1].Id);
                double m = Math.Max(0.0, sep.LiquidMass) + Math.Max(0.0, sep.WaterMass) + Math.Max(0.0, sep.VaporMass);
                double inF = 0.0, outF = 0.0;
                if (eIn != null) { if (eIn.Q > 0) inF += eIn.Q * eIn.Density; else outF += (-eIn.Q) * eIn.Density; }
                if (eOut != null) { if (eOut.Q > 0) outF += eOut.Q * eOut.Density; else inF += (-eOut.Q) * eOut.Density; }
                double dAct = m - mPrev;
                if (t > 1) sb.AppendLine(string.Format("{0} tick {1}: GasP={2:0.####} padP={3:0.####} padFound={4} lvl={5:0.####} m={6:0.#####} dAct={7:0.#####} dExp={8:0.#####} RESID={9:0.#####} Qin={10:0.######} Qout={11:0.######} rhoIn={12:0.##} rhoOut={13:0.##} weirQ={14:0.######}",
                    tag, t, sep.GasPressure, (padN != null ? padN.Pressure : -1.0), padN != null, sep.LiquidLevel, m, dAct, inF - outF, dAct - (inF - outF),
                    (eIn != null ? eIn.Q : 0), (eOut != null ? eOut.Q : 0), (eIn != null ? eIn.Density : 0), (eOut != null ? eOut.Density : 0), (eOut != null ? eOut.WeirQ : 0)));
                mPrev = m;
            }
        }

        [Fact]
        public void E12_NewProbe_HoVsPlain()
        {
            int iw = D97bProbeTests.IdxOf("\u0412\u043e\u0434\u0430");
            var sb = new System.Text.StringBuilder();
            Run("HO", iw, 3.1831f, 600, 0.1f, 0.1f, 0.5, sb); // H = V/(pi*D^2/4) = 10/(pi*1) = 3.183 м — согласован с V=10, D=2
            Run("NO", iw, 0.0f, 600, 0.1f, 0.1f, 0.5, sb);
            Run("HO_IN30", iw, 3.1831f, 300, 0.3f, 0.1f, 0.5, sb);
            Run("NO_IN30", iw, 0.0f, 300, 0.3f, 0.1f, 0.5, sb);
            Run("HO_FULL90", iw, 3.1831f, 60, 0.3f, 0.002f, 0.90, sb);
            Run("NO_FULL90", iw, 0.0f, 60, 0.3f, 0.002f, 0.90, sb);
            Run("HO_IN30", iw, 3.1831f, 300, 0.3f, 0.1f, 0.5, sb);
            Run("NO_IN30", iw, 0.0f, 300, 0.3f, 0.1f, 0.5, sb);
            System.IO.File.WriteAllText(System.IO.Path.Combine(System.AppContext.BaseDirectory, "R38_E12_new.txt"), sb.ToString());
            System.IO.File.WriteAllText(System.IO.Path.Combine(System.AppContext.BaseDirectory, "R38_E12_padsub.txt"), _traceSb.ToString());
            Assert.True(true, sb.ToString());
        }
    }

}

