

using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // w13 (f3, разбор Димы п.1, реестр 126): ёмкостная динамика.
    // (а) v58.3 (Д-Ф-2, решение владельца 03.12): пустой состав ёмкости + заданный уровень —
    //     РАСЧЁТ ЗАБЛОКИРОВАН (res.Errors). Прежняя пересинхронизация опиралась на сид R35-б
    //     с rho=1e9 (TASK_27 К-1) и давала гигантские потоки — контракт отменён.
    // (г) переполнение: уровень ≥99,5% блокирует приток в объёмном балансе, подушка сжимается.
    public class V23W13_TankFixTests
    {
        private static HydraulicSettings SimSettings() => new HydraulicSettings
        { MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001,
          SimMode = true, DynamicCapacity = true, PipeInventory = true, TimeStepSeconds = 1.0 };

        private static int IdxOf(string name)
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            return ComponentLibrary.Items.FindIndex(c => string.Equals((c.Name ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase));
        }
        private static Nozzle Nz(string name, double hFrac) => new Nozzle(name, NozzleRole.Generic, 0, 0, 0)
        { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = hFrac };
        private static SceneObject Kt(string name, double p, double t = 20.0)
        {
            var o = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = name, Pressure = p, Temperature = t };
            o.EnsureDefaultNozzles();
            return o;
        }

        // (а) Сцена Димы №11: КТ(3 бар, вода) → Емкость-1 (уровень 6%, СОСТАВ НЕ ЗАДАН, P газа 0,05).
        // Раньше: инвентарь = только пар подушки (0,1 кг), уровень без подкрепления → «вода 0 / УВ 0».
        // Теперь: моли инициализируются по уровню с составом первого притока → масса > 100 кг.
        [Fact]
        public void W13_Tank_EmptyCompositionWithLevel_Resync()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iW = IdxOf("Вода");
            var a = Kt("Вход-ТК", 3.0);
            a.Composition[iW] = 1.0; // состав источника — Вода (иначе приток без состава не попадает в ячейку)
            var tank = new SceneObject { Kind = ObjectKind.Tank, Name = "Е1", X = 300, Y = 0, Elevation = 5.0f, HeightOverride = 3.75f, VesselDiameter = 1.5, LiquidLevel = 0.06, GasPressure = 0.05, Temperature = 20.0 };
            tank.EnsureDefaultNozzles();
            tank.Nozzles.Add(Nz("in", 0.9));
            var c1 = new SceneConnection { Name = "Труба-1", FromId = a.Id, ToId = tank.Id, FromPort = "main", ToPort = "in", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var objs = new List<SceneObject> { a, tank };
            var conns = new List<SceneConnection> { c1 };
            var state = new SimulationState();
            // v58.3 (Д-Ф-2): пустой состав при уровне >0 — расчёт НЕ выполняется, ячейка не заполняется
            HydraulicResult rrLast = null;
            for (int tt = 1; tt <= 3; tt++)
            {
                rrLast = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
                Console.WriteLine($"DIAG{tt}: errors={rrLast.Errors.Count} w1={(rrLast.Warnings.Count > 0 ? rrLast.Warnings[0] : "-")}");
            }
            Assert.True(rrLast != null && rrLast.Errors.Count > 0 && rrLast.Errors.Any(e => e.Contains("состав не задан")),
                "w13/(а) v58.3: пустой состав при уровне >0 должен блокировать расчёт (Д-Ф-2), получено: " + (rrLast == null ? "null" : string.Join("; ", rrLast.Errors.Take(3))));
            double mass1 = tank.WaterMass + tank.LiquidMass;
            state.ObjectMoles.TryGetValue(tank.Id, out var N);
            double tot = N == null ? 0.0 : N.Sum();
            Assert.True(mass1 <= 1e-9 && tot <= 1e-9,
                $"w13/(а) v58.3: при блокировке ячейка должна остаться пустой (масса {mass1:0.#} кг, моли {tot:0.#}) — расчёт не должен был выполняться");
        }

        // (г) Переполнение: ёмкость полная (99,7%), приток 187 м³/ч, слива нет.
        // Раньше: избыток молей копился «в запас», гидравлика не менялась.
        // Теперь: приток блокируется в объёмном балансе, подушка сжимается (P растёт).
        [Fact]
        public void W13_Tank_Overflow_BlocksInflowAndCompresses()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iW = IdxOf("Вода");
            var a = Kt("Вход-ТК", 3.0);
            a.Composition[iW] = 1.0; // R31 (В.5): в эталонах состав источника всегда явный
            var tank = new SceneObject { Kind = ObjectKind.Tank, Name = "Е2", X = 300, Y = 0, Elevation = 5.0f, HeightOverride = 3.75f, VesselDiameter = 1.5, LiquidLevel = 0.997, GasPressure = 0.05, Temperature = 20.0 };
            tank.Composition[iW] = 1.0; tank.LiquidComposition[iW] = 1.0; tank.VaporComposition[iW] = 1.0;
            tank.EnsureDefaultNozzles();
            tank.Nozzles.Add(Nz("in", 0.9));
            var c1 = new SceneConnection { Name = "Труба-1", FromId = a.Id, ToId = tank.Id, FromPort = "main", ToPort = "in", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var objs = new List<SceneObject> { a, tank };
            var conns = new List<SceneConnection> { c1 };
            var state = new SimulationState();
            var r1 = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
            double m1 = tank.WaterMass + tank.LiquidMass, p1 = tank.GasPressure;
            var r2 = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
            double m2 = tank.WaterMass + tank.LiquidMass, p2 = tank.GasPressure;
            var r3 = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
            double m3 = tank.WaterMass + tank.LiquidMass, p3 = tank.GasPressure;
            Assert.True(r1.Errors.Count == 0 && r2.Errors.Count == 0 && r3.Errors.Count == 0, "ошибки: " + string.Join("; ", r1.Errors.Take(2)));
            Assert.True(m2 <= m1 + 1.0 && m3 <= m2 + 1.0,
                $"w13/(г): масса не должна расти при переполнении: m1={m1:0.##} m2={m2:0.##} m3={m3:0.##}");
            Assert.True(p3 > 0.05 + 1e-9, $"w13/(г): подушка не сжалась: P={p3:0.###} бар (должна расти выше пола 0,05)");
        }
    }
}



