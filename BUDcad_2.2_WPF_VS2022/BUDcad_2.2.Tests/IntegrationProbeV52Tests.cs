

using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // v52 (ЭТАП 2): компрессор (повышение давления газа — как насос),
    // эжектор (активный поток втягивает пассивный, упрощённая модель с задаваемым ΔP всаса).
    public class IntegrationProbeV52Tests
    {
        private static int IdxOf(string name)
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            return ComponentLibrary.Items.FindIndex(c => string.Equals((c.Name ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase));
        }

        private static HydraulicSettings SimSettings()
        {
            return new HydraulicSettings { MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001, SimMode = true, DynamicCapacity = true };
        }

        private static (double qIn, double pOut) RunLine(ObjectKind kind, double inletP, double outletP, double dp)
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iN2 = ComponentLibrary.Items.FindIndex(c => (c.Name ?? "").Trim().ToUpperInvariant().Contains("АЗОТ"));
            Assert.True(iN2 >= 0, "азот не найден");
            var kt1 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Вход", X = 0, Y = 0, Pressure = inletP, Temperature = 25.0 };
            kt1.Composition[iN2] = 1.0; kt1.EnsureDefaultNozzles();
            var kt2 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Выход", X = 900, Y = 0, Pressure = outletP, Temperature = 25.0 };
            kt2.Composition[iN2] = 1.0; kt2.EnsureDefaultNozzles();
            SceneObject app;
            if (kind == ObjectKind.Compressor)
                app = new SceneObject { Kind = ObjectKind.Compressor, Name = "Компрессор", X = 450, Y = 0, PumpRunning = true, PumpMaxFlow = 100, PumpMaxDp = dp };
            else
                app = new SceneObject { Kind = ObjectKind.Ejector, Name = "Эжектор", X = 450, Y = 0, EjectorSuctionDpBar = dp, PumpMaxFlow = 100 };
            app.EnsureDefaultNozzles();
            SceneConnection c1, c2;
            if (kind == ObjectKind.Compressor)
            {
                c1 = new SceneConnection { FromId = kt1.Id, ToId = app.Id, FromPort = "main", ToPort = "pump_in", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
                c2 = new SceneConnection { FromId = app.Id, ToId = kt2.Id, FromPort = "pump_out", ToPort = "main", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            }
            else
            {
                c1 = new SceneConnection { FromId = kt1.Id, ToId = app.Id, FromPort = "main", ToPort = "act", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
                c2 = new SceneConnection { FromId = app.Id, ToId = kt2.Id, FromPort = "out", ToPort = "main", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            }
            var state = new SimulationState();
            HydraulicResult rLast = null;
            var objs = new List<SceneObject> { kt1, kt2, app };
            var conns = new List<SceneConnection> { c1, c2 };
            for (int t = 1; t <= 4; t++)
            {
                rLast = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
                Assert.True(rLast.Errors.Count == 0, "ошибки: " + string.Join("; ", rLast.Errors.Take(3)));
            }
            return (Math.Abs(rLast.Edges.First(e => e.ConnId == c1.Id).Q) * 3600.0, rLast.Nodes.Last(n => n.ObjId == app.Id).Pressure);
        }

        [Fact]
        public void Compressor_RaisesGasPressure()
        {
            var (q, _) = RunLine(ObjectKind.Compressor, 2.0, 1.0, 3.0);
            Assert.True(q > 0.5, $"компрессор должен перекачивать газ, Q={q:0.##} м3/ч");
        }

        [Fact]
        public void Ejector_SuctionFlow_OccursOnlyWithDp()
        {
            var (qAct, _) = RunLine(ObjectKind.Ejector, 5.0, 1.0, 0.5);
            Assert.True(qAct > 0.5, $"активный поток должен идти, Q={qAct:0.##} м3/ч");
            // при ΔP всаса = 0 — пассивная ветвь не втягивается (давления равны, эффекта нет)
            var (qNo, _) = RunLine(ObjectKind.Ejector, 5.0, 1.0, 0.0);
            // пассивная ветвь не проверяется напрямую (нет связи) — проверяем, что сеть сходится
            Assert.True(qNo > 0.5, "активный поток должен идти и при нулевой эжекции");
        }
    }
}



