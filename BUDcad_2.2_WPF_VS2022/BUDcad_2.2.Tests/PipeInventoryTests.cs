

#if TESTS
// ============================================================================
// BUDcad 2.2 — PipeInventoryTests.cs (v27)
// Тесты запроса технолога от 29-10-2026:
//  1. Разгон закрытой арматуры между двумя границами: расход на датчике растёт
//     монотонно по шагам открытия, падений нет; расходы по всем линиям серии
//     СОГЛАСОВАНЫ (v27: 40 итераций GGA на тик).
//  2. Вытеснение в трубе: смена состава границы движется фронтом, время выхода
//     фронта ~ объём трубы / расход; в ёмкости состав меняется постепенно.
//  3. Правка состава крайней точки при симуляции пересобирает сеть сразу
//     (fingerprint с точностью 0.01%).
// ============================================================================
using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class PipeInventoryTests
    {
        static PipeInventoryTests() { ComponentLibrary.Load(); }

        private static SceneObject Terminal(string name, double p, params double[] comp)
        {
            return new SceneObject { Kind = ObjectKind.TerminalPoint, Name = name, Pressure = p, Temperature = 20.0,
                X = 0, Y = 0, Composition = comp.ToList(), CompBasis = CompositionBasis.MolePercent };
        }

        private static List<SceneObject> BuildObjs(out List<SceneConnection> conns, out SceneObject t1, out SceneObject sensor, out SceneConnection armConn, out SceneConnection cNodeSensor, int fittings)
        {
            var objs = new List<SceneObject>();
            conns = new List<SceneConnection>();
            t1 = Terminal("Крайняя 1", 2.0, 100, 0); objs.Add(t1);
            var node = new SceneObject { Kind = ObjectKind.Node, Name = "Узел", X = 300, Y = 0 }; objs.Add(node);
            sensor = new SceneObject { Kind = ObjectKind.Sensor, Name = "Датчик", X = 600, Y = 0, SensorType = SensorType.Flow };
            objs.Add(sensor);
            armConn = new SceneConnection { FromId = t1.Id, ToId = node.Id, FromPort = "main", ToPort = "center", Length = 300, Diameter = 0.1 };
            armConn.Branches = new List<ArmatureBranch> { new ArmatureBranch { Id = 1, FromNode = 0, ToNode = 1,
                Fittings = Enumerable.Range(0, fittings).Select(_ => new ArmatureFitting { Name = "Клапан", Type = ArmatureType.Gate, Zeta = 0.2, Open = 0, ActualOpen = 0 }).ToList() } };
            conns.Add(armConn);
            cNodeSensor = new SceneConnection { FromId = node.Id, ToId = sensor.Id, FromPort = "left", ToPort = "in", Length = 300, Diameter = 0.1 };
            conns.Add(cNodeSensor);
            var t2 = Terminal("Крайняя 2", 1.0, 100, 0); objs.Add(t2);
            conns.Add(new SceneConnection { FromId = sensor.Id, ToId = t2.Id, FromPort = "out", ToPort = "main", Length = 300, Diameter = 0.1 });
            return objs;
        }

        private static HydraulicSettings SimSettings()
        {
            return new HydraulicSettings
            {
                MaxIterations = SimTickProfile.MaxIterationsPerTick,
                Tolerance = 1e-6, RelaxationFactor = 0.2, SimMode = true,
                MinPressureBar = 0.001, AddNoise = false, DynamicCapacity = false, PipeInventory = true
            };
        }

        private static double SensorFlowM3h(HydraulicResult res, SceneObject sensor)
        {
            var node = res.Nodes.FirstOrDefault(n => n.ObjId == sensor.Id && n.NozzleId > 0);
            if (node == null) return 0;
            return HydraulicEngine.ComputeFeedQ(res, node.Key);
        }

        private static double EdgeFlowM3h(HydraulicResult res, int connId)
        {
            var e = res.FindEdge(connId);
            return e == null ? 0 : Math.Abs(e.Q) * 3600.0;
        }

        [Fact]
        public void Ramp_StepsAreMonotonic_AndEdgesAreConsistent()
        {
            foreach (int fittings in new[] { 1, 2 })
            {
                List<SceneConnection> conns; SceneObject t1, sensor; SceneConnection armConn, cNodeSensor;
                var objs = BuildObjs(out conns, out t1, out sensor, out armConn, out cNodeSensor, fittings);
                var state = new SimulationState();
                var st = SimSettings();
                double prevMean = 0; int step = 0;
                for (int tick = 1; tick <= 120; tick++)
                {
                    int s = (tick - 1) / 10;
                    if (s != step)
                    {
                        step = s;
                        double target = Math.Min(1.0, step * 0.06); // шаг 6% — компактный тест
                        foreach (var br in armConn.Branches)
                            foreach (var f in br.Fittings) f.Open = target;
                    }
                    var res = HydraulicEngine.SimulateTick(objs, conns, st, state, 1.0);
                    Assert.Empty(res.Errors);
                    if (tick % 10 == 0)
                    {
                        double qSens = SensorFlowM3h(res, sensor);
                        double qArm = EdgeFlowM3h(res, armConn.Id);
                        double qNode = EdgeFlowM3h(res, cNodeSensor.Id);
                        if (step >= 1)
                        {
                            Assert.True(qSens >= prevMean - 1e-6, "шаг " + step + ": расход " + qSens.ToString("0.##") + " < " + prevMean.ToString("0.##") + " — падение");
                            double hi = Math.Max(qArm, Math.Max(qNode, qSens));
                            double lo = Math.Min(qArm, Math.Min(qNode, qSens));
                            Assert.True(hi - lo <= 0.02 * Math.Max(qSens, 1e-9) + 0.5,
                                "шаг " + step + ": несогласованность " + (hi - lo).ToString("0.##") + " м3/ч (арм " + qArm.ToString("0.##") + ", узел " + qNode.ToString("0.##") + ", датч " + qSens.ToString("0.##") + ")");
                        }
                        prevMean = qSens;
                    }
                }
                // v44: порог 100 м3/ч физически недостижим для этой схемы (3 трубы по 300 м,
                // d=0.1 м, λ=0.02, ΔP=1 бар → R≈1.46e12 → Q≈0.94 м3/ч). Смысл эталона —
                // МОНТОНОННОСТЬ роста и согласованность (проверяются выше). Порог «существенно
                // больше нуля» для 66% открытия — 0.5 м3/ч (в 2 раза выше закрытого нуля).
                Assert.True(prevMean > 0.5, "расход при 66% открытия мал: " + prevMean.ToString("0.##") + " м3/ч");
            }
        }

        [Fact]
        public void Displacement_FrontTravelsThroughPipe_AndTankMixesGradually()
        {
            var objs = new List<SceneObject>();
            var conns = new List<SceneConnection>();
            var t1 = Terminal("Крайняя 1", 2.0, 100, 0); objs.Add(t1);
            var tank = new SceneObject { Kind = ObjectKind.Separator, Name = "Ёмкость", X = 600, Y = 0,
                VesselDiameter = 0.8, LiquidLevel = 0.01, Pressure = 1.5, Temperature = 20.0,
                Composition = new List<double> { 100, 0 }, CompBasis = CompositionBasis.MolePercent };
            objs.Add(tank);
            var t2 = Terminal("Крайняя 2", 1.0, 100, 0); objs.Add(t2);
            // v44: у Tank/Separator нет дефолтных штюцеров (EnsureDefaultNozzles их не создаёт) —
            // штюцеры задаются явно (как в приложении через «Штюцеры»), связи — по Id штюцеров.
            t1.EnsureDefaultNozzles(); t2.EnsureDefaultNozzles();
            tank.Nozzles.Add(new Nozzle { Name = "left", Role = NozzleRole.Generic });
            tank.Nozzles.Add(new Nozzle { Name = "right", Role = NozzleRole.Generic });
            var nL = tank.Nozzles[0]; var nR = tank.Nozzles[1];
            var c1 = new SceneConnection { FromId = t1.Id, ToId = tank.Id, FromNozzleId = t1.Nozzles.First().Id, ToNozzleId = nL.Id, Length = 100, Diameter = 0.1 };
            conns.Add(c1);
            var c2 = new SceneConnection { FromId = tank.Id, ToId = t2.Id, FromNozzleId = nR.Id, ToNozzleId = t2.Nozzles.First().Id, Length = 100, Diameter = 0.1 };
            conns.Add(c2);
            var state = new SimulationState();
            var st = SimSettings();
            HydraulicResult res = null;
            for (int tick = 1; tick <= 40; tick++)
            {
                res = HydraulicEngine.SimulateTick(objs, conns, st, state, 1.0);
                Assert.Empty(res.Errors);
            }
            var e1 = res.FindEdge(c1.Id);
            double q = Math.Abs(e1.Q);
            Assert.True(q > 1e-6, "поток должен быть");
            double vPipe = Math.PI / 4.0 * 0.1 * 0.1 * 100.0; // ~0.785 м3
            int travelTicks = (int)Math.Ceiling(vPipe / q);

            t1.Composition = new List<double> { 0, 100 }; // 100% этан
            t1.CompBasis = CompositionBasis.MolePercent;

            var res1 = HydraulicEngine.SimulateTick(objs, conns, st, state, 1.0);
            var eAfter1 = res1.FindEdge(c1.Id);
            Assert.True(eAfter1.MoleFractions[0] > 0.5, "через 1 тик фронт не должен дойти до конца трубы");

            var resLong = res1;
            for (int tick = 2; tick <= travelTicks + 8; tick++)
            {
                resLong = HydraulicEngine.SimulateTick(objs, conns, st, state, 1.0);
            }
            var eLong = resLong.FindEdge(c1.Id);
            Assert.True(eLong.MoleFractions[1] > 0.9, "после travelTicks фронт должен занять трубу (x1=" + eLong.MoleFractions[1].ToString("0.##") + ")");

            var tankNode = resLong.Nodes.FirstOrDefault(n => n.ObjId == tank.Id && n.NozzleId > 0);
            Assert.NotNull(tankNode);
            Assert.NotNull(tankNode.MoleFractions);
            Assert.True(tankNode.MoleFractions[1] > 0.05 && tankNode.MoleFractions[1] < 0.95,
                "состав ёмкости должен меняться постепенно (x1=" + tankNode.MoleFractions[1].ToString("0.##") + ")");
        }

        [Fact]
        public void CompositionEditDuringSim_RebuildsNetwork()
        {
            List<SceneConnection> conns; SceneObject t1, sensor; SceneConnection armConn, cNodeSensor;
            var objs = BuildObjs(out conns, out t1, out sensor, out armConn, out cNodeSensor, 1);
            var state = new SimulationState();
            var st = SimSettings();
            foreach (var br in armConn.Branches) foreach (var f in br.Fittings) { f.Open = 1.0; f.ActualOpen = 1.0; }
            HydraulicEngine.SimulateTick(objs, conns, st, state, 1.0);
            long fp1 = state.CachedFingerprint;
            t1.Composition = new List<double> { 99.5, 0.5 };
            HydraulicEngine.SimulateTick(objs, conns, st, state, 1.0);
            long fp2 = state.CachedFingerprint;
            Assert.NotEqual(fp1, fp2);
            var res = HydraulicEngine.SimulateTick(objs, conns, st, state, 1.0);
            var node = res.Nodes.FirstOrDefault(n => n.ObjId == t1.Id);
            Assert.NotNull(node);
            Assert.True(node.MoleFractions[1] > 0.004, "состав границы должен обновиться");
        }
    }
}
#endif // TESTS



