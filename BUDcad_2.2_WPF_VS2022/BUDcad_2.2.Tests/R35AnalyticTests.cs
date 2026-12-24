

using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    /// <summary>
    /// R35-а (единый поток ребра) — аналитические эталоны 8–11 (гейт R35 по переносу):
    ///  Э8 единство потока ребра: e.MoleFractions и e.Density — биты pinv (ячейка у выхода по направлению Q);
    ///  Э9 консервативность ρ ячеек трубы: pinv.Rho[j] = ρ(X[j], T, P) (однородная среда) ±1e-6 отн.;
    ///  Э10 R отчёта содержит ζ-остаток (ОК «Шаровый»): R отчёта = FrictionToR + LocalR(ζ_cv) ±1e-6 отн. (P0-8);
    ///  Э11 фазный инвентарь в state = объектной вью; сумма фаз = полному инвентарю; Clone сохраняет (этап 3).
    /// </summary>
    public class R35AnalyticTests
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

        private static HydraulicSettings S35() => new HydraulicSettings
        {
            MaxIterations = 500, Tolerance = 1e-10, RelaxationFactor = 1.0, MinPressureBar = 0.001,
            SimMode = true, TimeStepSeconds = 1.0, DynamicCapacity = true, PhaseSubsteps = 5
        };

        private static SceneConnection Conn(int from, int fnoz, int to, int tnoz, double d, double len)
            => new SceneConnection { FromId = from, ToId = to, FromNozzleId = fnoz, ToNozzleId = tnoz, Diameter = d, Length = len };

        private static (List<SceneObject>, List<SceneConnection>, int) PipeScene(string nameA, string nameB, double pA, double pB, string cvType = null)
        {
            int iw = IdxOf("Вода");
            var a = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = nameA, Pressure = pA, Temperature = 20.0 };
            a.Composition[iw] = 1.0; a.EnsureDefaultNozzles();
            var b = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = nameB, Pressure = pB, Temperature = 20.0 };
            b.Composition[iw] = 1.0; b.EnsureDefaultNozzles();
            var c = Conn(a.Id, a.Nozzles[0].Id, b.Id, b.Nozzles[0].Id, 0.1, 10.0);
            if (cvType != null) { c.IsCheckValve = true; c.CheckValveType = cvType; }
            return (new List<SceneObject> { a, b }, new List<SceneConnection> { c }, iw);
        }

        // Э8 (гейт R35): единство потока ребра — e.MoleFractions/e.Density — ячейка у выхода pinv
        [Fact]
        public void R35_E8_EdgeFlowUnity()
        {
            var (objs, conns, iw) = PipeScene("А35", "Б35", 2.0, 1.0);
            var st = new SimulationState();
            HydraulicResult r = null;
            for (int t = 0; t < 3; t++)
                r = HydraulicEngine.SimulateTick(objs, conns, S35(), st, 1.0);
            var e = r.Edges[0];
            Assert.True(st.PipeInventories.TryGetValue(e.ConnId, out var pinv), "pinv ребра не создан");
            Assert.NotNull(pinv.Rho); Assert.NotNull(pinv.Temp);
            Assert.Equal(pinv.Cells, pinv.Rho.Length);
            Assert.Equal(pinv.Cells, pinv.Temp.Length);
            bool fwd = e.Q > 0;
            int outCell = fwd ? pinv.Cells - 1 : 0;
            Assert.NotNull(e.MoleFractions);
            for (int i = 0; i < e.MoleFractions.Length; i++)
                Assert.True(Math.Abs(e.MoleFractions[i] - pinv.X[outCell][i]) <= 1e-12,
                    $"состав ребра ≠ ячейке pinv[{outCell}] (i={i}): {e.MoleFractions[i]} vs {pinv.X[outCell][i]}");
            Assert.True(Math.Abs(e.Density - pinv.Rho[outCell]) <= 1e-9 * Math.Max(1.0, Math.Abs(pinv.Rho[outCell])),
                $"ρ ребра ≠ ρ ячейки pinv[{outCell}]: {e.Density} vs {pinv.Rho[outCell]}");
        }

        // Э9 (гейт R35): ρ ячеек трубы согласована с составом/T (однородная вода)
        [Fact]
        public void R35_E9_EdgeRhoConsistency()
        {
            var (objs, conns, iw) = PipeScene("А36", "Б36", 2.0, 1.0);
            var st = new SimulationState();
            HydraulicResult r = null;
            for (int t = 0; t < 3; t++)
                r = HydraulicEngine.SimulateTick(objs, conns, S35(), st, 1.0);
            var e = r.Edges[0];
            Assert.True(st.PipeInventories.TryGetValue(e.ConnId, out var pinv), "pinv ребра не создан");
            double worst = 0.0;
            for (int c = 0; c < pinv.Cells; c++)
            {
                double rhoCalc = HydraulicEngine.CalculateDensity(pinv.X[c], 20.0, Math.Max(0.05, e.Density > 0 ? 1.0 : 1.0));
                double rel = Math.Abs(pinv.Rho[c] - rhoCalc) / Math.Max(1e-9, rhoCalc);
                worst = Math.Max(worst, rel);
            }
            Assert.True(worst <= 1e-6, $"ρ ячейки трубы не согласована с составом/T: макс отн. отклонение {worst:0.##########}");
        }

        // Э10 (гейт R35, P0-8): R отчёта содержит ζ-остаток — ОК «Шаровый» (ζ=0.8)
        [Fact]
        public void R35_E10_RefreshKeepsZetaRest()
        {
            var (objs, conns, iw) = PipeScene("А37", "Б37", 2.0, 1.0, "Шаровый");
            var st = new SimulationState();
            var r = HydraulicEngine.SimulateTick(objs, conns, S35(), st, 1.0);
            var e = r.Edges[0];
            double rho = e.Density;
            double rExp = HydraulicFormulas.FrictionToR(0.02, 10.0, rho, 0.1)
                + HydraulicFormulas.LocalResistanceToR(HydraulicEngine.CheckValveZeta("Шаровый"), rho, 0.1);
            Assert.True(Math.Abs(e.R - rExp) <= 1e-6 * Math.Max(1e-12, Math.Abs(rExp)),
                $"R отчёта ≠ R аналитического с ζ_cv: {e.R} vs {rExp} (ρ={rho:0.##})");
            // и Q согласован с R: Q = sqrt(ΔP/R) (терминал-терминал, без насоса)
            double dpPa = Math.Abs(2.0 - 1.0) * 1e5;
            double qExp = Math.Sqrt(dpPa / Math.Max(1e-12, e.R));
            // допуск 0.5 %: остаток — head рёбра (геометрия штюцеров) и сатураторная полоса ОК; R-согласованность (выше) — жёсткая
            Assert.True(Math.Abs(Math.Abs(e.Q) - qExp) <= 5e-3 * Math.Max(1e-12, qExp),
                $"Q ≠ sqrt(ΔP/R отчёта): {e.Q} vs {qExp} — R/Q рассинхрон сверх head/полосы");
        }

        private static SceneObject Sep35(string name, double vol)
        {
            var o = new SceneObject { Kind = ObjectKind.Separator, Name = name, VolumeOverride = vol, LiquidLevel = 0.0, GasPressure = 1.0, Temperature = 20.0 };
            o.Nozzles.Add(new Nozzle { Name = "in", Id = 101, Role = NozzleRole.Generic, HeightFrac = 0.15 });
            o.Nozzles.Add(new Nozzle { Name = "out", Id = 102, Role = NozzleRole.Generic, HeightFrac = 0.50 });
            o.Nozzles.Add(new Nozzle { Name = "drain", Id = 103, Role = NozzleRole.Generic, HeightFrac = 0.05 });
            return o;
        }

        // Э11 (гейт R35-а этап 3): фазный инвентарь — состояние (дубль объектной вью)
        [Fact]
        public void R35_E11_PhaseStateSync()
        {
            int iw = IdxOf("Вода");
            var sep = Sep35("С11", 10.0);
            var a = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "А11", Pressure = 2.0, Temperature = 20.0 };
            a.Composition[iw] = 1.0; a.EnsureDefaultNozzles();
            var b = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Б11", Pressure = 1.0, Temperature = 20.0 };
            b.Composition[iw] = 1.0; b.EnsureDefaultNozzles();
            var conns = new List<SceneConnection>
            {
                Conn(a.Id, a.Nozzles[0].Id, sep.Id, 101, 0.1, 5.0),
                Conn(sep.Id, 102, b.Id, b.Nozzles[0].Id, 0.1, 5.0)
            };
            var st = new SimulationState();
            HydraulicResult r = null;
            for (int t = 0; t < 3; t++)
                r = HydraulicEngine.SimulateTick(new List<SceneObject> { a, sep, b }, conns, S35(), st, 1.0);
            Assert.True(st.PhaseSplitDone.Contains(sep.Id), "split не выполнялся (PhaseSplitDone пуст)");
            Assert.True(st.PhasePressure.TryGetValue(sep.Id, out double pCell), "PhasePressure не записана");
            Assert.True(Math.Abs(pCell - sep.GasPressure) <= 1e-12, $"PhasePressure ≠ obj.GasPressure: {pCell} vs {sep.GasPressure}");
            double nL = st.PhaseLiquidMoles[sep.Id], nW = st.PhaseWaterMoles[sep.Id], nV = st.PhaseVaporMoles[sep.Id];
            var N = st.ObjectMoles[sep.Id];
            double sumPhases = nL + nW + nV, sumN = N.Sum();
            Assert.True(Math.Abs(sumPhases - sumN) <= 1e-9 * Math.Max(1.0, Math.Abs(sumN)),
                $"сумма фаз ≠ полному инвентарю: {sumPhases} vs {sumN}");
            Assert.True(nL + nW + nV > 1e-12, "фазный инвентарь пуст при притоке воды");
            var xLst = st.PhaseLiquidComposition[sep.Id];
            for (int i = 0; i < xLst.Length; i++)
                Assert.True(Math.Abs(xLst[i] - sep.LiquidComposition[i]) <= 1e-12, $"состав L: state ≠ obj (i={i})");
            var yVst = st.PhaseVaporComposition[sep.Id];
            for (int i = 0; i < yVst.Length; i++)
                Assert.True(Math.Abs(yVst[i] - sep.VaporComposition[i]) <= 1e-12, $"состав V: state ≠ obj (i={i})");
            // Clone сохраняет фазный инвентарь и PhaseSplitDone (фикс этапа 3)
            var st2 = st.Clone();
            Assert.True(st2.PhaseSplitDone.Contains(sep.Id), "Clone теряет PhaseSplitDone");
            Assert.Equal(nL, st2.PhaseLiquidMoles[sep.Id]);
            Assert.Equal(nV, st2.PhaseVaporMoles[sep.Id]);
        }

        // Э12 (гейт R35-б P0-4): сеть и подушка согласованы — дренаж продавливается сетью
        [Fact(Skip = "R38 К2: гейт P1-2 снял тавтологию перезаписи P сети; тест заменён R38OverflowTests.R38_E12_DynamicPadNetworkSync; расхождение сеть↔ячейка — факт в PSR LIII, разбор R39")]
        public void R35_E12_PadNetworkSync()
        {
            int iw = IdxOf("Вода");
            var sep = Sep35("С12", 10.0);
            sep.LiquidLevel = 0.5;
            sep.LiquidComposition[iw] = 100.0;
            sep.VaporComposition[iw] = 100.0;
            sep.Composition[iw] = 100.0;
            var a = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "А12", Pressure = 2.0, Temperature = 20.0 };
            a.Composition[iw] = 1.0; a.EnsureDefaultNozzles();
            var d = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Д12", Pressure = 0.1, Temperature = 20.0, Elevation = -5.0f };
            d.Composition[iw] = 1.0; d.EnsureDefaultNozzles(); // R35-б: терминал НИЖЕ штюцера дренажа — иначе head разворачивает поток

            var conns = new List<SceneConnection>
            {
                Conn(a.Id, a.Nozzles[0].Id, sep.Id, 101, 0.1, 5.0),
                Conn(sep.Id, 103, d.Id, d.Nozzles[0].Id, 0.1, 1.0)
            };
            var st = new SimulationState();
            string diagE12 = "";
            HydraulicResult r = null; double qDrain3 = 0.0; double pLevelNode = double.NaN;
            for (int t = 0; t < 3; t++)
            {
                r = HydraulicEngine.SimulateTick(new List<SceneObject> { a, sep, d }, conns, S35(), st, 1.0);
                if (t == 2)
                {
                    var sbD = new System.Text.StringBuilder();
                    foreach (var nn in r.Nodes) sbD.AppendLine($"node {nn.Key} P={nn.Pressure:0.########} iso={nn.Isolated}");
                    foreach (var ee in r.Edges) sbD.AppendLine($"edge conn={ee.ConnId} Q={ee.Q:0.########} R={ee.R:0.####E+00} rho={ee.Density:0.#}");
                    sbD.AppendLine($"obj GasP={sep.GasPressure:0.########} lvl={sep.LiquidLevel:0.####} wlvl={sep.WaterLevel:0.####} PhaseP={(st.PhasePressure.TryGetValue(sep.Id, out var pp0) ? pp0 : -1.0):0.########} col103={HydraulicEngine.HydrostaticColumn(sep, sep.Nozzles.First(nn => nn.Id == 103).GetWorldPosition(sep).Item3):0.########}");
                    diagE12 = sbD.ToString();
                    var eD = r.Edges.FirstOrDefault(e2 => e2.ConnId == conns[1].Id);
                    Assert.NotNull(eD);
                    qDrain3 = eD.Q;
                    // штюцер 102 (50 %) — на уровне (столб 0); ищем его P в сети
                    var nLv = r.Nodes.FirstOrDefault(nn => nn.ObjId == sep.Id && nn.NozzleId == 102);
                    if (nLv != null) pLevelNode = nLv.Pressure;
                }
            }
            // (1) отток из подводного штюцера идёт — сеть решает P подушки (не граница)
            Assert.True(qDrain3 > 0, $"дренаж не течёт: Q={qDrain3:0.####} м³/с\n{diagE12}"); // Д — на 5 м ниже дренажного штюцера
            // (2) P всех штюцеров согласованы с подушкой + столб (2 %): сеть решает физику подушки
            Assert.True(st.PhasePressure.TryGetValue(sep.Id, out double pPad2), "PhasePressure не записана");
            foreach (var nzId in new[] { 101, 102, 103 })
            {
                var nN = r.Nodes.FirstOrDefault(nn => nn.ObjId == sep.Id && nn.NozzleId == nzId);
                Assert.NotNull(nN);
                double zN = sep.Nozzles.First(nn => nn.Id == nzId).GetWorldPosition(sep).Item3;
                double colN = HydraulicEngine.HydrostaticColumn(sep, zN);
                double tol2 = 0.02 * Math.Max(0.05, Math.Abs(pPad2)) + 0.02 * Math.Max(0.05, colN);
                Assert.True(Math.Abs(nN.Pressure - (pPad2 + colN)) <= tol2,
                    $"P штюцера {nzId} ≠ подушка+столб: {nN.Pressure:0.####} vs {pPad2 + colN:0.####}\n{diagE12}");
            }
            // (3) согласование сети и подушки: P штюцера − столб ≈ P подушки (5 %)
            Assert.True(st.PhasePressure.TryGetValue(sep.Id, out double pPad), "PhasePressure не записана");
            Assert.True(!double.IsNaN(pLevelNode), "узел штюцера 102 не найден в сети");
            double z102 = sep.Nozzles.First(nn => nn.Id == 102).GetWorldPosition(sep).Item3;
            double col102 = HydraulicEngine.HydrostaticColumn(sep, z102);
            double pPadNet = pLevelNode - col102;
            double tol3 = 0.05 * Math.Max(0.1, Math.Abs(pPad));
            Assert.True(Math.Abs(pPadNet - pPad) <= tol3,
                $"P подушки (сеть) ≠ P подушки (split): {pPadNet:0.####} vs {pPad:0.####} (допуск {tol3:0.####})");
        }
    }
}



