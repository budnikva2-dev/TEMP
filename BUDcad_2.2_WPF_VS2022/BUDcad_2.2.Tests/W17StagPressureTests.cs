

using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // w17 (f7, реестр п.130): застойные узлы/выноски — разбор Димы кейсы 2–3 (скрины 18.11):
    // «P до крана 2,527 ≠ P вых насоса 4,05» — выноска брала СРЕДНЕЕ концов ребра
    // ((4,05+1,0)/2); при застое давление закрытой заполненной ветки должно выравниваться
    // к давлению источника (питающей стороны).
    public class W17StagPressureTests
    {
        [Fact]
        public void W17_CalloutPressure_Rule()
        {
            var e = new HydraulicEdge { Q = 0.0 };
            Assert.Equal(4.05, e.CalloutPressure(4.05, 1.0), 9);   // застой → max (источник)
            Assert.Equal(4.05, e.CalloutPressure(1.0, 4.05), 9);
            var e2 = new HydraulicEdge { Q = 0.01 };
            Assert.Equal(2.525, e2.CalloutPressure(4.05, 1.0), 9); // поток → среднее (как раньше)
            var e3 = new HydraulicEdge { Q = 0.0 };
            Assert.Equal(7.0, e3.CalloutPressure(double.NaN, 7.0), 9); // NaN-устойчивость
        }

        private static HydraulicSettings S() => new HydraulicSettings
        {
            MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001,
            SimMode = true, DynamicCapacity = true, TimeStepSeconds = 1.0
        };
        private static int IdxOf(string n)
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            return ComponentLibrary.Items.FindIndex(c => string.Equals((c.Name ?? "").Trim(), n, StringComparison.OrdinalIgnoreCase));
        }
        private static SceneObject Kt(string name, double p, double t, int idx)
        {
            var o = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = name, X = 0, Y = 0, Pressure = p, Temperature = t };
            o.Composition[idx] = 1.0; o.EnsureDefaultNozzles(); return o;
        }
        private static SceneConnection Pipe(string name, SceneObject from, string fPort, SceneObject to, string tPort, double open = 100.0)
        {
            var c = new SceneConnection { Name = name, FromId = from.Id, ToId = to.Id, FromPort = fPort, ToPort = tPort, Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            if (open < 100.0)
            {
                c.Branches.Add(new ArmatureBranch { Fittings = { new ArmatureFitting { Name = "Кр-1", Type = ArmatureType.Gate, Open = open / 100.0 } } });
            }
            return c;
        }

        [Fact]
        public void W17_Deadhead_CalloutSide()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iw = IdxOf("Вода");
            var kt11 = Kt("КТ-11", 1.0, 20.0, iw);
            var kt12 = Kt("КТ-12", 1.0, 20.0, iw);
            var pump = new SceneObject { Kind = ObjectKind.Pump, Name = "Насос-6", X = 100, Y = 50 };
            pump.Composition[iw] = 1.0; pump.EnsureDefaultNozzles();
            pump.PumpMaxFlow = 100.0; pump.PumpMaxDp = 3.0; pump.PumpRunning = true;
            var conns = new List<SceneConnection>
            {
                Pipe("Труба-35", kt11, "main", pump, "pump_in"),
                Pipe("Труба-36", pump, "pump_out", kt12, "main", open: 0.0) // выкид закрыт — deadhead
            };
            var objs = new List<SceneObject> { kt11, kt12, pump };
            var state = new SimulationState();
            HydraulicResult r = null;
            for (int t = 1; t <= 10; t++) r = HydraulicEngine.SimulateTick(objs, conns, S(), state, 1.0);
            Assert.NotNull(r);
            var e36 = r.Edges.FirstOrDefault(e => e.ConnName == "Труба-36");
            Assert.NotNull(e36);
            Assert.True(Math.Abs(e36.Q) < 1e-9, $"deadhead Q={e36.Q * 3600:0.#####} м³/ч");
            // давления концов ребра выкида: у насоса — напор (~4,05), у границы — 1,0
            var a = r.Nodes.FirstOrDefault(n => n.Key == e36.NodeAKey);
            var b = r.Nodes.FirstOrDefault(n => n.Key == e36.NodeBKey);
            Assert.NotNull(a); Assert.NotNull(b);
            double pPumpSide = Math.Max(a.Pressure, b.Pressure);
            Assert.True(pPumpSide > 3.8, $"P у насоса при deadhead: {pPumpSide}");
            // выноска-правило: при застое показывает питающую сторону (~4,05), а не среднее (~2,5)
            double callout = e36.CalloutPressure(a.Pressure, b.Pressure);
            Assert.True(callout > 3.8, $"callout P={callout}");
        }
    }
}



