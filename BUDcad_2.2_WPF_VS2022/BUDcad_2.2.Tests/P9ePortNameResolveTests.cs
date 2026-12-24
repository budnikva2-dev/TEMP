
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using TechScheme;

namespace TechScheme.Tests
{
    // v58.9.129 (П9е): запрет жидкости должен работать и когда ToNozzleId=0,
    // а порт задан именем — это путь загруженного проекта с несовпавшим именем.
    public class P9ePortNameResolveTests
    {
        private static int IdxOf(string n)
        {
            for (int i = 0; i < ComponentLibrary.Items.Count; i++)
                if (ComponentLibrary.Items[i].Name == n) return i;
            return -1;
        }

        // byName=true: id=0, port given by name (loaded-project path).
        // byName=false: id=0 and empty port — the inlet line cannot be resolved at all.
        // flowGateOff=true additionally releases the P9e phase gate on the live spec, so the
        // same rig proves the gate (not a dead network) is what zeroes the flow.
        private static double Run(bool byName, bool flowGateOff = false)
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iw = IdxOf("Вода");
            var src = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "КРТ-вода",
                X = 0, Y = 0, Pressure = 3.0, Temperature = 20.0 };
            src.Composition[iw] = 1.0; src.EnsureDefaultNozzles();
            var dst = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "КРТ-приём",
                X = 900, Y = 0, Pressure = 1.0, Temperature = 20.0 };
            dst.Composition[iw] = 1.0; dst.EnsureDefaultNozzles();
            var cmp = new SceneObject { Kind = ObjectKind.Compressor, Name = "Компрессор",
                X = 450, Y = 0, PumpRunning = true, PumpDutyPercent = 100,
                PumpMaxFlow = 100, PumpMaxDp = 5.0 };
            // Compressor owns the water composition: without a medium on the machine node the
            // reference rig cannot show live flow at all (see P9eLiquidBlockCompressorTests).
            cmp.Composition[iw] = 1.0;
            var nzIn = new Nozzle("in", NozzleRole.PumpIn, 0, 0, 0)
                { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.5 };
            var nzOut = new Nozzle("out", NozzleRole.PumpOut, 0, 0, 0)
                { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.5 };
            cmp.Nozzles.Add(nzIn); cmp.Nozzles.Add(nzOut);
            var cIn = new SceneConnection { FromId = src.Id, ToId = cmp.Id,
                FromPort = "main", ToPort = byName ? "in" : "",
                FromNozzleId = src.Nozzles[0].Id, ToNozzleId = 0,
                Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02,
                Branches = new List<ArmatureBranch>() };
            var cOut = new SceneConnection { FromId = cmp.Id, ToId = dst.Id,
                FromPort = "out", ToPort = "main",
                FromNozzleId = nzOut.Id, ToNozzleId = dst.Nozzles[0].Id,
                Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02,
                Branches = new List<ArmatureBranch>() };
            var objs = new List<SceneObject> { src, cmp, dst };
            var conns = new List<SceneConnection> { cIn, cOut };
            var st = new HydraulicSettings { MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001, SimMode = true, DynamicCapacity = true, PipeInventory = false, AddNoise = false };
            st.AmbientTemperature = 20.0;
            var state = new SimulationState();
            HydraulicResult last = null;
            for (int t = 1; t <= 5; t++)
                last = HydraulicEngine.SimulateTick(objs, conns, st, state, 1.0);
            if (flowGateOff && state.CachedSpec != null)
            {
                // Release the liquid-phase gate on the live layer; the spec is reused from cache,
                // so the following ticks solve the very same network without the block.
                var gateEdge = state.CachedSpec.Edges.FirstOrDefault(e => e.IsPump && e.OwnerObjId == cmp.Id);
                if (gateEdge != null)
                {
                    gateEdge.EjectorPhaseForbid = false;
                    for (int t = 1; t <= 5; t++)
                        last = HydraulicEngine.SimulateTick(objs, conns, st, state, 1.0);
                }
            }
            // Flow is read from the compressor edge: when the inlet line is unresolvable,
            // BuildNetwork drops that connection, so it never appears in Edges.
            var e = last.Edges.FirstOrDefault(x => x.IsPump && x.OwnerObjId == cmp.Id);
            return e == null ? 0.0 : Math.Abs(e.Q) * 3600.0;
        }

        [Fact]
        public void P9e_PortNameOnly_LiquidStillBlocked()
        {
            double qNamed = Run(byName: true);
            double qUnresolvable = Run(byName: false);
            double qGateOff = Run(byName: true, flowGateOff: true);
            Assert.True(qNamed < 0.5,
                "порт задан именем, id=0: жидкость должна быть заблокирована, расход "
                + qNamed.ToString("0.###") + " м3/ч (нерезолвимый вариант даёт "
                + qUnresolvable.ToString("0.###") + ")");
            // Control: the rig does carry flow once the phase gate is released, so the zero of the
            // name-resolved run is caused by the gate, not by a dead network.
            Assert.True(qGateOff > 1.0,
                "контроль: при снятом фазовом запрете стенд обязан давать расход — ожидался >1, получен "
                + qGateOff.ToString("0.###")
                + ". Если ноль, тест не доказывает действие запрета (сеть мертва по другой причине).");
        }
    }
}

