// ВРЕМЕННЫЙ диагностический тест (п.2.3 этап 1/2): атрибуция Qвых=0 слитого узла.
// Сцена VesselBetween (вода 100%, уровень 0.5): источник 3 бар -> ёмкость -> приёмник 1 бар.
// Снимает узлы/рёбра ёмкости по тикам в файл AppContext.BaseDirectory/ZDiag_merge.txt.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class ZDiagMergeOutlet
    {
        private static string F(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);

        [Fact]
        public void ZDiag_MergeOutlet_Dump()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iW = ComponentLibrary.Items.FindIndex(c => string.Equals((c.Name ?? "").Trim(), "Вода", StringComparison.OrdinalIgnoreCase));

            var tank = new SceneObject
            {
                Kind = ObjectKind.Tank, Name = "Ёмкость", Elevation = 0f,
                LiquidLevel = 0.5, GasPressure = 1.0, Temperature = 25.0,
                VesselDiameter = 1.5, HeightOverride = 3.75f, VesselShape = VesselShape.Vertical
            };
            tank.Composition[iW] = 1.0;
            tank.LiquidComposition[iW] = 1.0;
            tank.Nozzles.Add(new Nozzle("in", NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 180, HeightFrac = 0.5 });
            tank.Nozzles.Add(new Nozzle("out", NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.5 });
            var inNoz = tank.Nozzles[0];
            var outNoz = tank.Nozzles[1];

            var src = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Источник", Pressure = 3.0, Temperature = 25.0 };
            src.Composition[iW] = 1.0; src.EnsureDefaultNozzles();
            var recv = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Приёмник", Pressure = 1.0, Temperature = 25.0 };
            recv.Composition[iW] = 1.0; recv.EnsureDefaultNozzles();

            var cIn = new SceneConnection { FromId = src.Id, ToId = tank.Id, FromNozzleId = src.Nozzles.First().Id, ToNozzleId = inNoz.Id, Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var cOut = new SceneConnection { FromId = tank.Id, ToId = recv.Id, FromNozzleId = outNoz.Id, ToNozzleId = recv.Nozzles.First().Id, Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };

            var objs = new List<SceneObject> { src, tank, recv };
            var conns = new List<SceneConnection> { cIn, cOut };
            var settings = new HydraulicSettings { MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001, SimMode = true, DynamicCapacity = true, TimeStepSeconds = 1.0, AddNoise = false };
            var state = new SimulationState();

            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"noz in.Id={inNoz.Id} out.Id={outNoz.Id}; cIn.Id={cIn.Id} cOut.Id={cOut.Id}; tank.Id={tank.Id}");
            int[] marks = { 1, 2, 3, 5, 10, 20, 40, 60, 100, 150, 200, 300 };
            HydraulicResult res = null;
            for (int t = 1; t <= 300; t++)
            {
                res = HydraulicEngine.SimulateTick(objs, conns, settings, state, 1.0);
                if (!marks.Contains(t)) continue;
                sb.AppendLine($"=== tick {t} === lvl={F(tank.LiquidLevel)} GasP={F(tank.GasPressure)} mL={F(tank.LiquidMass)} mW={F(tank.WaterMass)} mG={F(tank.VaporMass)} conv={res.Converged} iters={res.Iterations} imb={F(res.MaxImbalanceRel)}");
                foreach (var n in res.Nodes.Where(n => n.ObjId == tank.Id))
                    sb.AppendLine($"  NODE key={n.Key} NozzleId={n.NozzleId} P={F(n.Pressure)} IsVesselPad={n.IsVesselPad} IsBoundary={n.IsBoundary} Isolated={n.Isolated} Role={n.Role}");
                foreach (var e in res.Edges.Where(e => e.ConnId == cIn.Id || e.ConnId == cOut.Id))
                {
                    string nm = e.ConnId == cIn.Id ? "cIn " : "cOut";
                    string xA = e.IndexA >= 0 ? res.Nodes[e.IndexA].Key : "?";
                    string xB = e.IndexB >= 0 ? res.Nodes[e.IndexB].Key : "?";
                    sb.AppendLine($"  {nm} Q_m3h={F(e.Q * 3600.0)} R={e.R:0.###e0} IsClosed={e.IsClosed} rho={F(e.Density)} A={xA}(nz{e.NozzleIdA}) B={xB}(nz{e.NozzleIdB}) ColA={F(e.ColA)} ColB={F(e.ColB)} Za={F(e.Za)} Zb={F(e.Zb)} invUpd={e.InventoryUpdated}");
                }
            }
            System.IO.File.WriteAllText(System.IO.Path.Combine(System.AppContext.BaseDirectory, "ZDiag_merge.txt"), sb.ToString());
        }

        // Замер разложения P_pad (ТЗ п.1): P_pad = P_пара(Psat) + P_неконд(n·RT/V_gas).
        [Fact]
        public void ZDiag_PadDecomp_Dump()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iW = ComponentLibrary.Items.FindIndex(c => string.Equals((c.Name ?? "").Trim(), "Вода", StringComparison.OrdinalIgnoreCase));
            int iN2 = ComponentLibrary.Items.FindIndex(c => (c.Name ?? "").Trim().ToUpperInvariant().Contains("АЗОТ"));
            var feed = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Питание", Pressure = 5.0, Temperature = 25.0 };
            feed.Composition[iW] = 1.0; feed.EnsureDefaultNozzles();
            var sep = new SceneObject { Kind = ObjectKind.Separator, Name = "Сеп", HeightOverride = 5.0f, VesselDiameter = 1.5, LiquidLevel = 1.0, GasPressure = 2.0, Temperature = 25.0 };
            sep.Composition[iN2] = 1.0; sep.LiquidComposition[iW] = 1.0; sep.VaporComposition[iN2] = 1.0;
            sep.Nozzles.Add(new Nozzle("top", NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.97 });
            sep.Nozzles.Add(new Nozzle("bot", NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.05 });
            var gasSink = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Газ", Pressure = 0.5, Temperature = 25.0 };
            gasSink.Composition[iN2] = 1.0; gasSink.EnsureDefaultNozzles();
            var cIn = new SceneConnection { FromId = feed.Id, ToId = sep.Id, FromNozzleId = feed.Nozzles.First().Id, ToNozzleId = sep.Nozzles.First(n => n.Name == "bot").Id, Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var cTop = new SceneConnection { FromId = sep.Id, ToId = gasSink.Id, FromNozzleId = sep.Nozzles.First(n => n.Name == "top").Id, ToNozzleId = gasSink.Nozzles.First().Id, Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var objs = new List<SceneObject> { feed, sep, gasSink };
            var conns = new List<SceneConnection> { cIn, cTop };
            var st = new SimulationState();
            var set = new HydraulicSettings { MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001, SimMode = true, DynamicCapacity = true, TimeStepSeconds = 1.0, AddNoise = false };
            var sb = new System.Text.StringBuilder();
            double TK = 25.0 + 273.15;
            double psatBar = ComponentLibrary.Items[iW].SaturationPressure(25.0, out _, out _) * 10.0; // МПа→бар
            for (int t = 1; t <= 20; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, set, st, 1.0);
                double vGas = sep.Volume * Math.Max(0.0, 1.0 - sep.LiquidLevel);
                st.PhaseVaporMoles.TryGetValue(sep.Id, out double nG);
                st.PadVaporMoles.TryGetValue(sep.Id, out double nHcVap);
                st.PadWaterVaporMoles.TryGetValue(sep.Id, out double nWVap);
                double nNonCond = (nG - nHcVap - nWVap) * 1000.0; // кмоль → моль
                double pNonCond = vGas > 1e-9 ? nNonCond * 8.314 * TK / vGas / 1e5 : double.PositiveInfinity; // бар
                double pSum = pNonCond + psatBar;
                double qIn = r.Edges.FirstOrDefault(e => e.ConnId == cIn.Id)?.Q * 3600.0 ?? double.NaN;
                var eTop = r.Edges.FirstOrDefault(e => e.ConnId == cTop.Id);
                double qTop = eTop?.Q * 3600.0 ?? double.NaN;
                double nodeP = r.Nodes.FirstOrDefault(n => n.IsVesselPad && n.ObjId == sep.Id)?.Pressure ?? double.NaN;
                double rhoGasOut = eTop?.Density ?? double.NaN;
                double xN2Out = (eTop?.MoleFractions != null && iN2 < eTop.MoleFractions.Length) ? eTop.MoleFractions[iN2] : 0.0;
                double nDotNc = (eTop != null) ? Math.Abs(eTop.Q) * rhoGasOut / 0.028 * xN2Out : 0.0; // моль/с N2 по транспорту конца
                sb.AppendLine($"t={t:00} lvl={sep.LiquidLevel:0.#####} Vgas={vGas:0.####e0} nNon={nNonCond:0.###}моль | P_seti={nodeP:0.#####} P_pad={sep.GasPressure:0.#####} P_non={pNonCond:0.####} P_sat={psatBar:0.#####} P_EOS={pSum:0.####} |dP|={Math.Abs(nodeP - pSum):0.####} | Qвх={qIn:0.###} Qверх={qTop:0.###} rhoГ={rhoGasOut:0.###} xN2вых={xN2Out:0.###} nDotNc={nDotNc:0.#####}");
            }
            System.IO.File.WriteAllText(System.IO.Path.Combine(System.AppContext.BaseDirectory, "ZDiag_pad.txt"), sb.ToString());
        }
    }
}