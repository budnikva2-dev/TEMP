
// ==============================================================================
// З144 (Шаг 5): тестовый якорь П9е — запрет прокачки ЖИДКОСТИ газовой машиной.
// Двусторонний: (А) стенд КРТ-вода(3.0) → компрессор (пуск) → КРТ(1.0): сборка
// обязана выставить на ребре GasMachine=true и EjectorPhaseForbid=true (п.4.2
// З143 — сборщик флаг не пишет, дефолт true), расход через компрессор ≈ 0;
// (Б) тот же стенд с принудительно снятым флагом на спеке даёт расход > 0 —
// доказательство, что ноль в (А) от гейта, а не от пустой сети/другого клампа.
// ВАЖНО: SuctionBeta на статичной спеке = NaN — фазу всаса RefreshDynamic
// пересчитывает только в живом пути (SimulateTick), поэтому оба прогона идут
// через SimulateTick, а флаг снимается на state.CachedSpec (живой слой).
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class P9eLiquidBlockCompressorTests
    {
        private static int WaterIdx()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            return ComponentLibrary.Items.FindIndex(c => string.Equals((c.Name ?? "").Trim(), "Вода", StringComparison.OrdinalIgnoreCase));
        }

        private static HydraulicSettings S() => new HydraulicSettings
        {
            MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001,
            SimMode = true, DynamicCapacity = true, TimeStepSeconds = 1.0
        };

        // КРТ-источник воды 3.0 бар → компрессор (пуск) → приёмник 1.0 бар.
        // dpNet = +2 бар (прямой) — если бы не П9е, улитка качала бы.
        private static (List<SceneObject> objs, List<SceneConnection> conns, SceneObject comp) Rig()
        {
            int iw = WaterIdx();
            var src = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "КРТ-ист", X = 0, Y = 0, Pressure = 3.0, Temperature = 25.0 };
            src.Composition[iw] = 1.0; src.EnsureDefaultNozzles();
            var sink = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "КРТ-приём", X = 900, Y = 0, Pressure = 1.0, Temperature = 25.0 };
            sink.Composition[iw] = 1.0; sink.EnsureDefaultNozzles();
            var comp = new SceneObject { Kind = ObjectKind.Compressor, Name = "Комп-П9е", X = 450, Y = 0, PumpRunning = true, PumpMaxFlow = 100, PumpMaxDp = 5.0, Temperature = 25.0 };
            comp.Composition[iw] = 1.0;
            var nzIn = new Nozzle("in", NozzleRole.PumpIn, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.5 };
            var nzOut = new Nozzle("out", NozzleRole.PumpOut, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.5 };
            comp.Nozzles.Add(nzIn);
            comp.Nozzles.Add(nzOut);
            // ToNozzleId — как в бою: MainForm при загрузке резолвит ToPort-имена в id (MainForm.cs:2260-2264);
            // без id поиск всаса в BuildNetwork (сuctionBeta74) не находит линию — beta остаётся NaN.
            var c1 = new SceneConnection { FromId = src.Id, ToId = comp.Id, FromPort = "main", ToPort = "in", ToNozzleId = nzIn.Id, Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var c2 = new SceneConnection { FromId = comp.Id, ToId = sink.Id, FromPort = "out", ToPort = "main", FromNozzleId = nzOut.Id, Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            return (new List<SceneObject> { src, sink, comp }, new List<SceneConnection> { c1, c2 }, comp);
        }

        private static NetworkEdgeSpec PumpEdge(NetworkSpec spec, SceneObject comp) =>
            spec.Edges.FirstOrDefault(e => e.IsPump && e.OwnerObjId == comp.Id);

        [Fact]
        public void P9e_CompressorLiquid_SuctionBlocked_GateIsAlive()
        {
            // (А) полный живой путь: 5 тиков через компрессор на воде.
            var (objs, conns, comp) = Rig();
            var stA = new SimulationState();
            HydraulicResult rA = null;
            for (int t = 1; t <= 5; t++)
            {
                rA = HydraulicEngine.SimulateTick(objs, conns, S(), stA, 1.0);
                Assert.True(rA.Errors.Count == 0, "прогон А ошибки: " + string.Join("; ", rA.Errors.Take(3)));
            }
            var edA = stA.CachedSpec != null ? PumpEdge(stA.CachedSpec, comp) : null;
            Assert.NotNull(edA);
            // Инвариант п.4.2: сборщик компрессорного ребра флаг не пишет → дефолт true.
            Assert.True(edA.GasMachine, "на ребре компрессора не выставлен GasMachine");
            Assert.True(edA.EjectorPhaseForbid, "П9е-запрет на компрессоре обязан быть true по умолчанию");
            Assert.True(edA.PumpMaxDpPa > 0.0, "компрессор не в работе (PumpMaxDpPa<=0) — ноль был бы по другой причине");
            Assert.True(!double.IsNaN(edA.SuctionBeta) && edA.SuctionBeta >= 0.0 && edA.SuctionBeta < 0.5,
                $"RefreshDynamic не распознал жидкостный всас (SuctionBeta={edA.SuctionBeta:0.####}) — якорь бесполезен");
            double qA = res0(rA, comp);
            Assert.True(Math.Abs(qA) < 1e-9,
                $"П9е не блокирует жидкость: Q={qA * 3600.0:0.####} м3/ч при β={edA.SuctionBeta:0.####}");

            // (Б) гейт живой: тот же стенд, флаг снят на живом слое — расход появляется.
            var (objs2, conns2, comp2) = Rig();
            var stB = new SimulationState();
            HydraulicResult rB = null;
            for (int t = 1; t <= 5; t++)
            {
                rB = HydraulicEngine.SimulateTick(objs2, conns2, S(), stB, 1.0);
                Assert.True(rB.Errors.Count == 0, "прогон Б ошибки: " + string.Join("; ", rB.Errors.Take(3)));
            }
            var edB = PumpEdge(stB.CachedSpec, comp2);
            Assert.NotNull(edB);
            Assert.True(Math.Abs(res0(rB, comp2)) < 1e-9, "база прогона Б не нулевая до снятия флага");
            edB.EjectorPhaseForbid = false;
            for (int t = 1; t <= 5; t++)
                rB = HydraulicEngine.SimulateTick(objs2, conns2, S(), stB, 1.0); // spec не меняется → кэш переиспользуется
            double qB = res0(rB, comp2);
            Assert.True(Math.Abs(qB) * 3600.0 > 1.0,
                $"при EjectorPhaseForbid=false расход не ожил ({Math.Abs(qB) * 3600.0:0.####} м3/ч) — ноль в (А) не от гейта");
        }

        private static double res0(HydraulicResult r, SceneObject comp)
        {
            var e = r.Edges.FirstOrDefault(x => x.IsPump && x.OwnerObjId == comp.Id);
            return e != null ? e.Q : double.NaN;
        }
    }
}

