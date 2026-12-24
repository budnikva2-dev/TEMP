

using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // w18 (f8 + п.124 + 127 ч.2):
    // — демпфер: при застое насосного ребра P всаса выравнивается к источнику
    //   (у Димы P вх 1,05 при источнике 1,0 — невязка обратного тока через ребро насоса);
    // — кламп воздуха горелки по потребности сгорания (λ=1,2, стехиометрия состава топлива);
    // — ζ горелки: FurnaceConfig.FuelNozzleZeta (R += LocalResistanceToR) — без сцены (модуль формулы).
    public class W18StagDampingAirClampTests
    {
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
        private static SceneConnection Pipe(string name, SceneObject from, string fPort, SceneObject to, string tPort, double open = 100.0, double dia = 0.1)
        {
            var c = new SceneConnection { Name = name, FromId = from.Id, ToId = to.Id, FromPort = fPort, ToPort = tPort, Diameter = dia, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            if (open < 100.0)
                c.Branches = new List<ArmatureBranch> { new ArmatureBranch { FromNode = 0, ToNode = 1, Fittings = { new ArmatureFitting { Name = "Кр-1", Type = ArmatureType.Gate, Open = open / 100.0, ActualOpen = open / 100.0 } } } }; // R34 (2.3, ревью): ветвь 0→1 + ActualOpen=положение крана (иначе ζ_eff=0.2 — кран фактически открыт, кламп воздуха не активировался) — самоцикл (FromNode=ToNode=0) трактовался «закрытым»: топливо шло фантомным микрорасходом через R=1e14
            return c;
        }

        [Fact]
        public void W18_DeadheadSuctionDamped()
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
                Pipe("Труба-36", pump, "pump_out", kt12, "main", open: 0.0)
            };
            var objs = new List<SceneObject> { kt11, kt12, pump };
            var state = new SimulationState();
            HydraulicResult r = null;
            for (int t = 1; t <= 10; t++) r = HydraulicEngine.SimulateTick(objs, conns, S(), state, 1.0);
            var suNode = r.Nodes.First(n => n.ObjId == pump.Id && n.Role == NozzleRole.PumpIn);
            Assert.True(Math.Abs(suNode.Pressure - 1.0) < 0.05, $"P всаса после демпфера: {suNode.Pressure}");
            var e36 = r.Edges.First(e => e.ConnName == "Труба-36");
            Assert.True(Math.Abs(e36.Q) < 1e-9);
            // выкид при застое сохраняет напор насоса (правило callout max уже в w17)
            var b36 = r.Nodes.First(n => n.Key == e36.NodeBKey);
            var a36 = r.Nodes.First(n => n.Key == e36.NodeAKey);
            Assert.True(Math.Max(a36.Pressure, b36.Pressure) > 3.8, $"P выкида: {Math.Max(a36.Pressure, b36.Pressure)}");
        }

        [Fact]
        public void W18_FurnaceAirClamp()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iEt = IdxOf("Этан");
            var fur = new SceneObject { Kind = ObjectKind.Furnace, Name = "Печь-1", X = 200, Y = 50 };
            fur.Composition[iEt] = 1.0;
            fur.FurnaceConfig.HasFuelGas = true;
            fur.FurnaceConfig.UseSelfAspiratingBurners = false; // нужен воздух (air-штюцер)
            fur.FurnaceConfig.Flows.Add(new FurnaceFlow());
            fur.EnsureDefaultNozzles(); fur.RefreshFurnaceNozzles();
            Assert.Contains(fur.Nozzles, n => n.Name == "air");
            var ktF = Kt("КТ-19", 3.0, 20.0, iEt);
            var ktA = Kt("КТ-53", 3.0, 20.0, iEt);
            var conns = new List<SceneConnection>
            {
                Pipe("Труба-50", ktF, "main", fur, "fuel", open: 2.5), // R34: честный ζ_eff=320; анти-разнос больше не перехватывает потребность-кламп
                Pipe("Труба-53", ktA, "main", fur, "air", dia: 0.5)
            };
            var objs = new List<SceneObject> { ktF, ktA, fur };
            var state = new SimulationState();
            HydraulicResult r = null;
            for (int t = 1; t <= 5; t++) r = HydraulicEngine.SimulateTick(objs, conns, S(), state, 1.0);
            var fuelNode = r.Nodes.First(n => n.ObjId == fur.Id && n.Role == NozzleRole.FurnaceFuel);
            var airNode = r.Nodes.First(n => n.ObjId == fur.Id && n.Role == NozzleRole.FurnaceAir);
            double qFuel = r.Edges.Where(e => e.NodeBKey == fuelNode.Key).Sum(e => Math.Max(0.0, e.Q));
            Assert.True(qFuel > 1e-9, $"топливо не идёт: {qFuel * 3600:0.###}");
            var moleF = fuelNode.MoleFractions;
            Assert.NotNull(moleF);
            double airPerFuel = (1.0 / 0.21) * FurnaceEngine.O2MolPerMol(moleF) * FurnaceEngine.AIR_EXCESS_LAMBDA;
            double qAir = r.Edges.Where(e => e.NodeBKey == airNode.Key).Sum(e => Math.Max(0.0, e.Q));
            double qAirMax = qFuel * airPerFuel;
            Assert.True(qAir <= qAirMax * 1.02, $"воздух {qAir * 3600:0.#} > кламп {qAirMax * 3600:0.#}");
            Assert.Contains(r.Warnings, w => w.Contains("ограничен потребностью"));
        }
    }
}



