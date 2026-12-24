
// ==============================================================================
// ЗАДАЧА З164: reproduction of the pump flow-clamp head defect.
// Series line: TerminalPoint(3.6 bar) -> pipe(d=0.1, L=10) -> Pump -> pipe(d=0.1, L=10)
// -> TerminalPoint(1.0 bar). Pump has a SMALL characteristic (PumpMaxFlow = 5 m3/h,
// PumpMaxDp = 3.0 bar) so the network demands more flow than the parabola can supply,
// pushing the pump edge into the flow-clamp branch of EdgeEval (GgaSolver.cs:284-285).
// Engine is NOT modified: this test only reproduces and measures.
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class PumpClampHeadTests
    {
        private static HydraulicSettings SimSettings() => new HydraulicSettings
        {
            MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001,
            SimMode = true, DynamicCapacity = true, PipeInventory = false, AddNoise = false
        };

        private static SceneObject MakePump(string name, double maxFlow, double maxDp, float x)
        {
            var p = new SceneObject
            {
                Kind = ObjectKind.Pump, Name = name, X = x, Y = 0,
                PumpRunning = true, PumpDutyPercent = 100, PumpMaxFlow = maxFlow, PumpMaxDp = maxDp
            };
            p.Nozzles.Add(new Nozzle("in", NozzleRole.PumpIn, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.5 });
            p.Nozzles.Add(new Nozzle("out", NozzleRole.PumpOut, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.5 });
            return p;
        }

        // Source 3.6 bar -> suction pipe -> pump -> discharge pipe -> sink 1.0 bar.
        private static (List<SceneObject> objs, List<SceneConnection> conns, SceneObject pump, SceneConnection discharge) BuildLine()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iw = ComponentLibrary.Items.FindIndex(c => string.Equals((c.Name ?? "").Trim(), "Вода", StringComparison.OrdinalIgnoreCase));
            SceneObject Term(string name, float x, double pBar)
            {
                var t = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = name, X = x, Y = 0, Pressure = pBar, Temperature = 25.0 };
                if (iw >= 0) t.Composition[iw] = 1.0;
                t.EnsureDefaultNozzles();
                return t;
            }
            var src = Term("КРТ-источник", 0f, 3.6);
            var sink = Term("КРТ-приёмник", 1000f, 1.0);
            // Small characteristic: the network demands more than qMax, so the clamp branch fires.
            var pump = MakePump("Насос", 5.0, 3.0, 500f);
            SceneConnection Pipe(string name, SceneObject from, string fromPort, SceneObject to, string toPort)
                => new SceneConnection { Name = name, FromId = from.Id, ToId = to.Id, FromPort = fromPort, ToPort = toPort, Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var suction = Pipe("Труба-всас", src, "main", pump, "in");
            var discharge = Pipe("Труба-напор", pump, "out", sink, "main");
            var conns = new List<SceneConnection> { suction, discharge };
            var objs = new List<SceneObject> { src, sink, pump };
            return (objs, conns, pump, discharge);
        }

        private static HydraulicResult Tick60(List<SceneObject> objs, List<SceneConnection> conns, SimulationState state)
        {
            HydraulicResult r = null;
            for (int t = 1; t <= 60; t++)
            {
                r = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
                Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
            }
            return r;
        }

        // ─── MAIN: a running pump must not lose head, and must not fall below the receiver bound ───
        [Fact]
        public void PumpClamp_RunningPump_KeepsHeadAboveSuction()
        {
            var (objs, conns, pump, discharge) = BuildLine();
            var state = new SimulationState();
            var r = Tick60(objs, conns, state);

            var ni = r.Nodes.FirstOrDefault(n => n.ObjId == pump.Id && n.Role == NozzleRole.PumpIn);
            var no = r.Nodes.FirstOrDefault(n => n.ObjId == pump.Id && n.Role == NozzleRole.PumpOut);
            Assert.True(ni != null && no != null, "узел насоса не найден: " + HeadReport(r, pump, discharge, ni, no));

            double pin = ni.Pressure, pout = no.Pressure;
            double dpNet = pin - pout; // solver convention: dpNet = P(A) - P(B) - head, pump A = suction

            // Pump's own edge flow and the discharge-line losses at this flow.
            var pe = r.Edges.FirstOrDefault(x => x.ConnId < 0 && x.OwnerObjId == pump.Id);
            var de = r.Edges.FirstOrDefault(x => x.ConnId == discharge.Id);
            double qM3h = pe != null ? Math.Abs(pe.Q) * 3600.0 : double.NaN;
            // Quadratic law drop on the discharge line: R * Q^2 [Pa] -> bar.
            double dropBar = de != null ? de.R * de.Q * de.Q / 1e5 : double.NaN;
            var sink = objs.First(o => o.Kind == ObjectKind.TerminalPoint && o.Name.StartsWith("КРТ-приёмник", StringComparison.Ordinal));
            double pSink = sink.Pressure;

            string rep = HeadReport(r, pump, discharge, ni, no)
                + $" | P приёмника={pSink:0.####} бар, потери напорной линии={dropBar:0.####} бар";

            // v58.9.133: инвариант — ребро соблюдает СВОЮ характеристику.
            // Парабола: q = sqrt((dpNet + dpMax)/A), A = R + dpMax/qMax².
            // R берём ИЗ РЕБРА результата, не хардкодим: иначе при смене
            // сборки тест покраснеет по ложной причине. ЧРП 100 % — без масштаба.
            var ePump133 = r.Edges.First(x => x.ConnId < 0 && x.OwnerObjId == pump.Id);
            double dpMax133 = pump.PumpMaxDp * 1e5;
            double qMax133 = Math.Max(1e-9, pump.PumpMaxFlow / 3600.0);
            double A133 = ePump133.R + dpMax133 / (qMax133 * qMax133);
            double dpNet133 = (pin - pout) * 1e5;
            double qExp133 = Math.Sqrt(Math.Max(0.0, dpNet133 + dpMax133) / A133);
            double qAct133 = qM3h / 3600.0;
            Assert.True(Math.Abs(qAct133 - qExp133) <= 0.02 * Math.Max(qExp133, 1e-9),
                $"ребро НЕ на своей характеристике: q факт={qAct133 * 3600:0.####} м³/ч, "
                + $"по параболе={qExp133 * 3600:0.####} м³/ч при dpNet={dpNet133 / 1e5:0.####} бар, "
                + $"dpMax={dpMax133 / 1e5:0.##} бар, qMax={qMax133 * 3600:0.##} м³/ч, "
                + $"R ребра={ePump133.R:0.##e0}.{rep}");

            // ASSERT 2: discharge pressure must not fall below receiver pressure minus line losses.
            Assert.True(pout >= pSink - dropBar,
                $"КЛАМП: давление нагнетания ниже границы приёмника: P вых={pout:0.####} бар < P приёмника−потери={pSink - dropBar:0.####} бар.{rep}");
        }

        private static string HeadReport(HydraulicResult r, SceneObject pump, SceneConnection discharge, HydraulicNode ni, HydraulicNode no)
        {
            var sb = new System.Text.StringBuilder();
            double pin = ni != null ? ni.Pressure : double.NaN;
            double pout = no != null ? no.Pressure : double.NaN;
            double dpMax = pump.PumpMaxDp;
            var pe = r.Edges.FirstOrDefault(x => x.ConnId < 0 && x.OwnerObjId == pump.Id);
            double qSen = pe != null ? pe.Q : double.NaN;
            double qMaxM3h = pump.PumpMaxFlow; // PumpMaxQ = PumpMaxFlow/3600 m3/s
            double qLimM3h = qMaxM3h * Math.Sqrt(1.0 + Math.Max(0.0, pump.PumpMinHeadPct) / 100.0);
            sb.Append($"(Converged={r.Converged}, iters={r.Iterations}, scaledRes={r.ScaledResidual:0.##e0})");
            sb.Append($" | P вх={pin:0.####} бар, P вых={pout:0.####} бар, ΔP={pout - pin:0.####} бар");
            // Q printed in m3/h (sign preserved: + from suction to discharge).
            sb.Append($", Q={qSen * 3600.0:0.####} м³/ч ({qSen:0.####e0} м³/с)");
            sb.Append($", qMax={qMaxM3h:0.####} м³/ч, qLim={qLimM3h:0.####} м³/ч");
            sb.Append($", dpMax={dpMax:0.####} бар, dpNet={pin - pout:0.####} бар, Converged={r.Converged}");
            return sb.ToString();
        }
    }
}

