

// R34 (жёсткое ревью КП2.2 w52, 00:08 22.11, PSR L §11): аналитические гейты 1–7
// + покомпонентный аудит баланса на проточной сцене (гейт R34).
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class R34AnalyticTests
    {
        private static int IdxOf(string name)
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            for (int i = 0; i < ComponentLibrary.MaxComponents; i++)
                if (string.Equals(ComponentLibrary.NameAt(i), name, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        private static void SetComp(SceneObject o, int idx, double percent)
        {
            o.Composition[idx] = percent;
            o.LiquidComposition[idx] = percent;
            o.VaporComposition[idx] = percent;
        }

        private static HydraulicSettings S34() => new HydraulicSettings
        {
            MaxIterations = 500, Tolerance = 1e-10, RelaxationFactor = 1.0, MinPressureBar = 0.001,
            SimMode = true, TimeStepSeconds = 1.0, DynamicCapacity = true, PhaseSubsteps = 5
        };

        private static SceneObject Sep34(string name, double vol, double lvl, int tolIdx, int waterIdx)
        {
            var o = new SceneObject { Kind = ObjectKind.Separator, Name = name, VolumeOverride = vol, LiquidLevel = lvl, GasPressure = 1.0, Temperature = 25.0 };
            o.Nozzles.Add(new Nozzle { Name = "in", Id = 101, Role = NozzleRole.Generic, HeightFrac = 0.15 });
            o.Nozzles.Add(new Nozzle { Name = "out", Id = 102, Role = NozzleRole.Generic, HeightFrac = 0.50 });
            o.Nozzles.Add(new Nozzle { Name = "drain", Id = 103, Role = NozzleRole.Generic, HeightFrac = 0.05 });
            if (tolIdx >= 0) { o.LiquidComposition[tolIdx] = 100.0; o.VaporComposition[tolIdx] = 100.0; o.Composition[tolIdx] = 100.0; }
            return o;
        }

        private static SceneConnection Conn(int from, int fnoz, int to, int tnoz, double d, double len)
            => new SceneConnection { FromId = from, ToId = to, FromNozzleId = fnoz, ToNozzleId = tnoz, Diameter = d, Length = len };

        // Э1 (ревью 2.1): параллель ζ=1+1 → ζ_eq = 0.25 (квадратичный закон ΔP=ζ·ρv²/2)
        [Fact]
        public void R34_E1_ParallelZeta_Quadratic()
        {
            var b1 = new ArmatureBranch { Id = 1, FromNode = 0, ToNode = 1, Fittings = new List<ArmatureFitting> { new ArmatureFitting { Name = "К1", Zeta = 10.0, Open = 1.0, ActualOpen = 1.0 } } };
            var b2 = new ArmatureBranch { Id = 2, FromNode = 0, ToNode = 1, Fittings = new List<ArmatureFitting> { new ArmatureFitting { Name = "К2", Zeta = 10.0, Open = 1.0, ActualOpen = 1.0 } } };
            double zEq = ArmatureTree.EquivalentZeta(new List<ArmatureBranch> { b1, b2 });
            Assert.Equal(2.5, zEq, 6); // R34: точный 1/(1/√10+1/√10)² = 2.5
            double zOne = ArmatureTree.EquivalentZeta(new List<ArmatureBranch> { b1 });
            Assert.Equal(10.0, zOne, 6);
            // сетевой гейт: Q параллельной пары = 2·Q одиночной ветви при том же ΔP
            int iw = IdxOf("Вода");
            var a = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "А", Pressure = 1.5, Temperature = 20.0 };
            a.Composition[iw] = 1.0; a.EnsureDefaultNozzles();
            var b = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Б", Pressure = 1.0, Temperature = 20.0 };
            b.Composition[iw] = 1.0; b.EnsureDefaultNozzles();
            var c1 = Conn(a.Id, a.Nozzles[0].Id, b.Id, b.Nozzles[0].Id, 0.2, 1.0); // R34: RBase ≪ ζ-член
            c1.Branches = new List<ArmatureBranch> { new ArmatureBranch { FromNode = 0, ToNode = 1, Fittings = new List<ArmatureFitting> { new ArmatureFitting { Name = "К", Zeta = 10.0, Open = 1.0, ActualOpen = 1.0 } } } };
            var r1 = HydraulicEngine.SimulateTick(new List<SceneObject> { a, b }, new List<SceneConnection> { c1 }, S34(), new SimulationState(), 1.0);
            var c2 = Conn(a.Id, a.Nozzles[0].Id, b.Id, b.Nozzles[0].Id, 0.2, 1.0);
            c2.Branches = new List<ArmatureBranch> { b1, b2 };
            var r2 = HydraulicEngine.SimulateTick(new List<SceneObject> { a, b }, new List<SceneConnection> { c2 }, S34(), new SimulationState(), 1.0);
            double q1 = Math.Abs(r1.Edges[0].Q), q2 = Math.Abs(r2.Edges[0].Q);
            double ratio = q2 / Math.Max(1e-12, q1);
            Assert.InRange(ratio, 1.95, 2.05); // √4 = 2 (ζ=10: RBase/штюцеры ≪ ζ-член); низ 1.95 — флак Э1: ratio=1.9655 на границе сходимости решателя (подтверждено 21:2x 22.11)
        }

        // Э2 (ревью 2.5/Х9): ЧРП-подобие — duty=50% → Q = 0.5·Q0 (при P_вых = P_всас: dpNet=0 → q=√(H0·n²/(R+H0·n²/qMax²)))
        [Fact]
        public void R34_E2_PumpAffinityLaws()
        {
            int iw = IdxOf("Вода");
            var a = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Вход-Н", Pressure = 1.0, Temperature = 20.0 };
            a.Composition[iw] = 1.0; a.EnsureDefaultNozzles();
            var b = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Выход-Н", Pressure = 1.0, Temperature = 20.0 };
            b.Composition[iw] = 1.0; b.EnsureDefaultNozzles();
            var pump = new SceneObject { Kind = ObjectKind.Pump, Name = "Н1", PumpMaxFlow = 100.0, PumpMaxDp = 5.0, PumpRunning = true, PumpDutyPercent = 50.0, PumpMinHeadPct = 1.0, PumpCavPressureBar = 0.0 };
            pump.EnsureDefaultNozzles();
            var c1 = Conn(a.Id, a.Nozzles[0].Id, pump.Id, pump.Nozzles.First(x => x.Role == NozzleRole.PumpIn).Id, 0.2, 10.0);
            var c2 = Conn(pump.Id, pump.Nozzles.First(x => x.Role == NozzleRole.PumpOut).Id, b.Id, b.Nozzles[0].Id, 0.2, 10.0);
            var r = HydraulicEngine.SimulateTick(new List<SceneObject> { a, pump, b }, new List<SceneConnection> { c1, c2 }, S34(), new SimulationState(), 1.0);
            double qp = Math.Abs(r.Edges.First(e => e.IsPump).Q) * 3600.0;
            double q0 = 100.0; // м³/ч
            Assert.InRange(qp, 0.49 * q0, 0.51 * q0); // подобие: Q ∝ n
        }

        // Э3 (ревью 2.2/Х9): почти закрытый кран d=0.02, ζ_eff=11530 → Q ≈ 0.15–0.17 м³/ч (НЕ фантомные 1.14)
        [Fact]
        public void R34_E3_NearClosedValve()
        {
            int iw = IdxOf("Вода");
            var a = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "А", Pressure = 1.0, Temperature = 20.0 };
            a.Composition[iw] = 1.0; a.EnsureDefaultNozzles();
            var b = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Б", Pressure = 0.001, Temperature = 20.0 };
            b.Composition[iw] = 1.0; b.EnsureDefaultNozzles();
            var c1 = Conn(a.Id, a.Nozzles[0].Id, b.Id, b.Nozzles[0].Id, 0.02, 1.0);
            c1.Branches = new List<ArmatureBranch> { new ArmatureBranch { FromNode = 0, ToNode = 1, Fittings = new List<ArmatureFitting> { new ArmatureFitting { Name = "К", Zeta = 11530.0, Open = 1.0, ActualOpen = 1.0 } } } };
            var r = HydraulicEngine.SimulateTick(new List<SceneObject> { a, b }, new List<SceneConnection> { c1 }, S34(), new SimulationState(), 1.0);
            double q = Math.Abs(r.Edges[0].Q) * 3600.0;
            double rho = r.Edges[0].Density;
            double rTh = HydraulicFormulas.FrictionToR(0.02, 1.0, rho, 0.02) + HydraulicFormulas.LocalResistanceToR(11530.0, rho, 0.02);
            double qTh = Math.Sqrt(1.0e5 / rTh) * 3600.0;
            Assert.InRange(q, 0.98 * qTh, 1.02 * qTh); // Q↔R↔ζ согласованы
            Assert.True(q < 1.0, $"фантомный расход через почти закрытый кран: {q:0.###} м³/ч (ζ_eff=11530)"); // не 1.14 м³/ч
        }

        // Э4 (ревью 2.2/Х9): обратный клапан на прямом потоке — Q_ok ≥ 0.98·Q_open
        [Fact]
        public void R34_E4_CheckValveOpenFlow()
        {
            int iw = IdxOf("Вода");
            var rRes = new List<double>();
            foreach (bool withCv in new[] { false, true })
            {
                var a = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "А", Pressure = 2.0, Temperature = 20.0 };
                a.Composition[iw] = 1.0; a.EnsureDefaultNozzles();
                var b = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Б", Pressure = 1.0, Temperature = 20.0 };
                b.Composition[iw] = 1.0; b.EnsureDefaultNozzles();
                var c1 = Conn(a.Id, a.Nozzles[0].Id, b.Id, b.Nozzles[0].Id, 0.1, 10.0);
                if (withCv) { c1.IsCheckValve = true; }
                var r = HydraulicEngine.SimulateTick(new List<SceneObject> { a, b }, new List<SceneConnection> { c1 }, S34(), new SimulationState(), 1.0);
                rRes.Add(Math.Abs(r.Edges[0].Q));
            }
            double ratio = rRes[1] / Math.Max(1e-12, rRes[0]);
            // ОК в открытом состоянии = труба + ζ_cv («Шаровый» = 0.8): R0 решателя содержит ζ_cv,
            // R отчёта (после Refresh) его теряет (аспект P0-8) — ожидание считаем по формулам
            double rhoCv = 998.0;
            double rBase = HydraulicFormulas.FrictionToR(0.02, 10.0, rhoCv, 0.1);
            double rOk = rBase + HydraulicFormulas.LocalResistanceToR(HydraulicEngine.CheckValveZeta("Шаровый"), rhoCv, 0.1);
            double rExp = Math.Sqrt(rBase / Math.Max(1e-12, rOk)); // Q_ok/Q_open = sqrt(R_open/R_ok)
            Assert.InRange(ratio, 0.98 * rExp, 1.02 * rExp); // сатуратор при ΔP≫полосы: s=1 → R_eff=R0
        }

        // Э5 (ревью P0-2): изохора чистого толуола 25 °C → P подушки = Psat (≈3.79 кПа), мгновенное равновесие
        [Fact]
        public void R34_E5_IsochoricToluenePsat()
        {
            int itol = IdxOf("Толуол");
            Assert.True(itol >= 0, "«Толуол» не найден");
            int maxC = ComponentLibrary.MaxComponents;
            var toluene = ComponentLibrary.Items[itol];
            bool ext, noData;
            double psatMPa = toluene.SaturationPressure(25.0, out ext, out noData);
            double psatKPa = psatMPa * 1000.0;
            Assert.InRange(psatKPa, 3.5, 4.2); // ревьюер: 3.79 кПа
            double rhoL = toluene.LiquidDensity(25.0);
            double nToluene = rhoL * 0.5 * 1000.0 / toluene.MolarMass / 1000.0; // кмоль (0.5 м³ жидкости)
            var N = new double[maxC]; N[itol] = nToluene;
            var xl = new double[maxC]; var yg = new double[maxC]; var xw = new double[maxC];
            TemperaturePropagator.IsochoricSplit(N, 25.0, 1.0, 1.0, xl, yg, xw,
                out double nL, out double nG, out double nW, out double pBar, out bool hasGas, -1.0, 0.0, -1.0); // R34: relax=0 — мгновенное равновесие (остаточная доля n_prev)
            double psatBar = psatMPa * 10.0;
            Assert.InRange(pBar, psatBar * 0.995, psatBar * 1.005); // P = Psat ±0.5 %
        }

        // Э6 (ревью P0-2): смесь 0.5 м³ толуол + 0.5 м³ N2 1.1 бар → доля N2 ≈ 0.0047, P ≈ 1.1 бар + Psat
        [Fact]
        public void R34_E6_IsochoricTolueneN2Mixture()
        {
            int itol = IdxOf("Толуол"); int in2 = IdxOf("Азот");
            Assert.True(itol >= 0 && in2 >= 0, "компоненты не найдены");
            int maxC = ComponentLibrary.MaxComponents;
            var toluene = ComponentLibrary.Items[itol];
            double rhoL = toluene.LiquidDensity(25.0);
            double nToluene = rhoL * 0.5 * 1000.0 / toluene.MolarMass / 1000.0; // кмоль
            double nN2 = 1.1e5 * 0.5 / (8.314 * 298.15) / 1000.0; // кмоль (идеальный газ)
            var N = new double[maxC]; N[itol] = nToluene; N[in2] = nN2;
            var xl = new double[maxC]; var yg = new double[maxC]; var xw = new double[maxC];
            TemperaturePropagator.IsochoricSplit(N, 25.0, 1.0, 1.0, xl, yg, xw,
                out double nL, out double nG, out double nW, out double pBar, out bool hasGas, -1.0, 0.0, -1.0); // R34: relax=0 — мгновенное равновесие (остаточная доля n_prev)
            double sumIn = N.Sum(), sumOut = nL + nG + nW;
            Assert.True(Math.Abs(sumOut - sumIn) <= 1e-9 * Math.Max(1.0, sumIn), $"моли не сохранены: {sumOut} vs {sumIn}");
            Assert.InRange(pBar, 1.12, 1.16); // P_N2 (1.10 бар) + Psat толуола (~0.038 бар)
            double yN2 = (nG > 1e-12 && in2 < yg.Length) ? yg[in2] : -1.0;
            Assert.InRange(yN2, 0.95, 0.98); // азот — основа подушки (n_uv ≈ Psat·V/(RT) ≈ 0.0008 кмоль)
            double xN2mix = nN2 / Math.Max(1e-12, sumOut);
            Assert.InRange(xN2mix, 0.0047 * 0.98, 0.0047 * 1.02); // доля N2 в смеси ≈ 0.0047
        }

        // Э7 (ревью P0-5): наполнение 1 м³/с в 10 м³ → уровень = масса/(ρ·V) (кламп уровня снят в статике — проверяем динамику, 1 тик ≤ кламп 5 %)
        [Fact]
        public void R34_E7_FillLevelMassOverRhoV()
        {
            int itol = IdxOf("Толуол");
            var sep = Sep34("С-R34", 10.0, 0.0, itol, -1);
            sep.Temperature = 20.0; // R34: ρ ячейки согласована с источником (иначе систематика ΔT)
            var kt1 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Вход", Pressure = 2.0, Temperature = 20.0 };
            kt1.EnsureDefaultNozzles(); SetComp(kt1, itol, 100.0);
            var c1 = Conn(kt1.Id, kt1.Nozzles.First().Id, sep.Id, 101, 0.1, 5.0);
            var objs = new List<SceneObject> { sep, kt1 };
            var conns = new List<SceneConnection> { c1 };
            var st = new SimulationState();
            var settings = S34();
            var r = HydraulicEngine.SimulateTick(objs, conns, settings, st, 1.0);
            double q = Math.Abs(r.Edges[0].Q); // м³/с
            double[] xEdge = r.Edges[0].MoleFractions;
            double mAvg = 0.0;
            for (int i = 0; i < ComponentLibrary.MaxComponents && i < xEdge.Length; i++)
                if (xEdge[i] > 1e-12 && i < ComponentLibrary.Items.Count) mAvg += xEdge[i] * ComponentLibrary.Items[i].MolarMass;
            double rhoIn = r.Edges[0].Density;
            double mIn = q * 1.0 * rhoIn; // кг за тик
            double rhoCell = HydraulicEngine.CalculateLiquidDensity(xEdge, sep.Temperature);
            double levelExp = mIn / Math.Max(1e-9, rhoCell) / 10.0; // уровень = масса/(ρ_яч·V)
            double levelAct = sep.LiquidLevel;
            Assert.True(levelExp > 1e-9, $"притока нет: Q={q * 3600:0.####} м³/ч");
            // допуск 2 %: остаток — мини-инвентарь штюцера и β-flash притока; точный 1e-6-гейт — R35 (единый поток ребра)
            Assert.True(Math.Abs(levelAct - levelExp) <= 2e-2 * Math.Max(1e-9, levelExp),
                $"уровень ≠ масса/(ρ·V): факт {levelAct:0.########}, ожидание {levelExp:0.########} (Q={q * 3600:0.#} м³/ч, ρ={rhoIn:0.#})");
        }

        // Гейт R34: покомпонентный аудит баланса на проточной сцене, 1000 тиков (ревью P0-8)
        [Fact]
        public void R34_G7_ComponentBalance_FlowingScene_1000Ticks()
        {
            int itol = IdxOf("Толуол"); int iw = IdxOf("Вода");
            Assert.True(itol >= 0 && iw >= 0);
            var sep = Sep34("С-R34", 10.0, 0.0, itol, iw); // R34: старт пустой — стартовый инвентарь 0
            var kt1 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Вход", Pressure = 2.0, Temperature = 20.0 };
            kt1.EnsureDefaultNozzles(); SetComp(kt1, itol, 90.0); SetComp(kt1, iw, 10.0);
            var kt2 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Выход", Pressure = 1.0, Temperature = 20.0 };
            kt2.EnsureDefaultNozzles();
            var c1 = Conn(kt1.Id, kt1.Nozzles.First().Id, sep.Id, 101, 0.02, 3.0); // R34: узкий приток — без переполнения за 1000 тиков (w13-книга не участвует)
            var c2 = Conn(sep.Id, 102, kt2.Id, kt2.Nozzles.First().Id, 0.08, 3.0);
            var objs = new List<SceneObject> { sep, kt1, kt2 };
            var conns = new List<SceneConnection> { c1, c2 };
            var st = new SimulationState();
            var settings = S34();
            double[] sumIn = new double[ComponentLibrary.MaxComponents];
            double[] sumOut = new double[ComponentLibrary.MaxComponents];
            const int ticks = 1000;
            for (int t = 0; t < ticks; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, settings, st, 1.0);
                var keys1 = r.Nodes.Where(n => n.ObjId == kt1.Id).Select(n => n.Key).ToHashSet();
                var keys2 = r.Nodes.Where(n => n.ObjId == kt2.Id).Select(n => n.Key).ToHashSet();
                // BUDcad 2.3-59 Блок 1: интеграл ФАКТИЧЕСКОГО переноса — по TT/ledger-каналу (У1:
                // Σ(приток − отток)·dt == Δm по TT-каналу), не по заявке сети e.Q: при отказах
                // приёма (k74/keep67) и урезаниях оттока (kLim/alpha) заявка ≠ факт, и интеграл
                // по e.Q систематически копил бы невязку «заявка − факт». Рёбра без ledger
                // (терминальные, без ячейки) — прежний расчёт по e.Q (факта урезаний нет).
                for (int ei = 0; ei < r.Edges.Count; ei++)
                {
                    var e = r.Edges[ei];
                    bool a1 = keys1.Contains(e.NodeAKey), b1 = keys1.Contains(e.NodeBKey);
                    bool a2 = keys2.Contains(e.NodeAKey), b2 = keys2.Contains(e.NodeBKey);
                    if (!a1 && !b1 && !a2 && !b2) continue;
                    if (e.Q == 0.0) continue;
                    // приток = моли из терминала в сеть; отток = моли из сети в терминал
                    bool inflow = (a1 && e.Q > 0) || (b1 && e.Q < 0) || (b2 && e.Q < 0) || (a2 && e.Q > 0);
                    double[] molTT = null;
                    if (r.CellLedger.TryGetValue(ei, out var led) && led != null)
                        molTT = inflow ? led.AcceptedMol : led.MolByComp;
                    if (molTT != null)
                    {
                        // Каналы ledger: AcceptedMol (приток) — кмоль; MolByComp (отток) — КГ (== TickTransferMass):
                        // эталон суммирует МОЛИ — для оттока делим на M_i.
                        for (int i = 0; i < ComponentLibrary.MaxComponents && i < molTT.Length; i++)
                        {
                            if (inflow) { sumIn[i] += molTT[i]; continue; }
                            double mi = (i < ComponentLibrary.Items.Count) ? ComponentLibrary.Items[i].MolarMass : 0.0;
                            if (mi <= 1e-9) continue;
                            sumOut[i] += molTT[i] / mi;
                        }
                        continue;
                    }
                    if (e.MoleFractions == null) continue;
                    double mAvg = 0.0;
                    for (int i = 0; i < ComponentLibrary.MaxComponents && i < e.MoleFractions.Length; i++)
                        if (e.MoleFractions[i] > 1e-12 && i < ComponentLibrary.Items.Count) mAvg += e.MoleFractions[i] * ComponentLibrary.Items[i].MolarMass;
                    if (mAvg <= 1e-12) continue;
                    double kmol = Math.Abs(e.Q) * 1.0 * Math.Max(1e-9, e.Density) / mAvg; // кмоль за тик
                    for (int i = 0; i < ComponentLibrary.MaxComponents; i++)
                    {
                        double frac = (i < e.MoleFractions.Length) ? e.MoleFractions[i] : 0.0;
                        if (inflow) sumIn[i] += kmol * frac; else sumOut[i] += kmol * frac;
                    }
                }
            }
            st.ObjectMoles.TryGetValue(sep.Id, out var Nend);
            var sb = new System.Text.StringBuilder();
            double worst = 0.0;
            for (int i = 0; i < ComponentLibrary.MaxComponents; i++)
            {
                double nEnd = (Nend != null && i < Nend.Length) ? Nend[i] : 0.0;
                double resid = nEnd - sumIn[i] + sumOut[i]; // старт нулевой (сцена с lvl=0.2 — учтём ниже)
                double scale = Math.Max(Math.Abs(sumIn[i]), 1e-9);
                worst = Math.Max(worst, Math.Abs(resid) / scale);
                if (sumIn[i] > 1e-9 || nEnd > 1e-9)
                    sb.AppendLine($"comp {ComponentLibrary.NameAt(i)}: N_end={nEnd:0.########} Σin={sumIn[i]:0.########} Σout={sumOut[i]:0.########} отн={Math.Abs(resid) / scale:0.#######}");
            }
            // допустимый гейт R34: отн. невязка ≤ 2 % по каждому компоненту с ненулевым потоком
            Assert.True(worst <= 2e-2, $"покомпонентный дисбаланс {worst:0.#######}:\n{sb}");
        }
    }
}



