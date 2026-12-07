
// КП4.1 (TASK_17, BUDCAD-ZAI-KP41-SEP-WATERLEVEL): водяная фаза не накапливается при
// наливе воды (замечание Димы п.7, рис. 7.1: сепаратор заполняется водой из КТ-36,
// выноска «Уровень: вода 0 % / УВ 100 %»). Корень — состав потока терялся на узлах
// теплообменника (ProcessNode выходил до смешения составов), ёмкость после ТО получала
// приток без состава. Тесты: (а) налив воды через ТО → WaterLevel растёт; (б) вода —
// нижний слой, УВ = остаток уровня; (в) порог слияния тонкого слоя сохранён (v55.4).
// Прогон против Release-сборки: на этих сценах в Debug срабатывает диагностический
// ассерт Э12 (TemperaturePropagator, зона TASK_16) — см. отчёт прогонов TASK_17.
using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class IntegrationProbeT17Tests
    {
        private static int IdxOf(string name)
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            return ComponentLibrary.Items.FindIndex(c => string.Equals((c.Name ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase));
        }

        private static HydraulicSettings SimSettings()
        {
            return new HydraulicSettings { MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001, SimMode = true, DynamicCapacity = true, PipeInventory = true, TimeStepSeconds = 1.0 };
        }

        private static Nozzle Nz(string name, double hFrac, double d = 0.1)
        {
            return new Nozzle(name, NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = hFrac, Diameter = d };
        }

        private static void EnsureLen(List<double> list)
        {
            while (list.Count < ComponentLibrary.MaxComponents) list.Add(0.0);
        }

        private static Nozzle HxNz(string name, NozzleRole role)
        {
            return new Nozzle(name, role, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.5, Diameter = 0.1 };
        }

        // Сцена «КТ-36»: терминал(вода) -> ТО (горячая сторона) -> сепаратор. Холодная
        // сторона замкнута терминал-терминал. D=0.1 — приток за тик заметно выше порога
        // слияния тонкого слоя (0.3 % объёма), слой воды виден сразу.
        private static (List<SceneObject> objs, List<SceneConnection> conns, SceneObject sep, int connHxSep) SceneKt(bool fillUv)
        {
            int iW = IdxOf("Вода"), iUv = IdxOf("Толуол"), iN2 = IdxOf("Азот");
            var termW = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Вода-вход", X = 0, Y = 0, Pressure = 5.0, Temperature = 25.0 };
            termW.Composition[iW] = 1.0; termW.EnsureDefaultNozzles();
            var coolIn = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Хол-вх", X = 0, Y = 600, Pressure = 2.0, Temperature = 5.0 };
            coolIn.Composition[iW] = 1.0; coolIn.EnsureDefaultNozzles();
            var coolOut = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Хол-вых", X = 900, Y = 600, Pressure = 1.0, Temperature = 5.0 };
            coolOut.Composition[iW] = 1.0; coolOut.EnsureDefaultNozzles();
            var hx = new SceneObject { Kind = ObjectKind.HeatExchanger, Name = "КТ-36", X = 450, Y = 0, HxKF = 5000.0, HxHotTemperature = 80.0 };
            hx.Nozzles.Add(HxNz("hin", NozzleRole.HxHotIn));
            hx.Nozzles.Add(HxNz("hout", NozzleRole.HxHotOut));
            hx.Nozzles.Add(HxNz("cin", NozzleRole.HxColdIn));
            hx.Nozzles.Add(HxNz("cout", NozzleRole.HxColdOut));
            var sep = new SceneObject { Kind = ObjectKind.Separator, Name = "Сеп-П7", X = 900, Y = 0, HeightOverride = 4.0f, VesselDiameter = 1.5, LiquidLevel = 0.0, WaterLevel = 0.0, GasPressure = 1.0, Temperature = 25.0 };
            sep.VaporComposition[iN2] = 1.0; // азотная подушка (InitMolesFromState: пар по P·V/RT)
            if (fillUv)
            {
                // (б): предзаполненный УВ-слой (толуол 30 % объёма) — вода должна лечь НИЖЕ
                sep.LiquidLevel = 0.3; sep.GasPressure = 2.0;
                sep.LiquidComposition[iUv] = 1.0; sep.Composition[iUv] = 1.0;
            }
            sep.Nozzles.Add(Nz("in", 0.9));
            var conns = new List<SceneConnection> {
                new SceneConnection { Name = "Вода-КТ", FromId = termW.Id, ToId = hx.Id, FromPort = "main", ToPort = "hin", Diameter = 0.1, Length = 5.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() },
                new SceneConnection { Name = "КТ-Сеп", FromId = hx.Id, ToId = sep.Id, FromPort = "hout", ToPort = "in", Diameter = 0.1, Length = 5.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() },
                new SceneConnection { Name = "Хол-вх", FromId = coolIn.Id, ToId = hx.Id, FromPort = "main", ToPort = "cin", Diameter = 0.05, Length = 5.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() },
                new SceneConnection { Name = "Хол-вых", FromId = hx.Id, ToId = coolOut.Id, FromPort = "cout", ToPort = "main", Diameter = 0.05, Length = 5.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() },
            };
            return (new List<SceneObject> { termW, hx, sep, coolIn, coolOut }, conns, sep, conns[1].Id);
        }

        // ---- (а) налив воды через ТО -> WaterLevel растёт, состав доходит до ячейки ----
        [Fact]
        public void WaterFill_ThroughHx_LevelGrows()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iW = IdxOf("Вода");
            var (objs, conns, sep, cHs) = SceneKt(false);
            var state = new SimulationState();
            double wl1 = -1, wl2 = -1, mw1 = -1, mw2 = -1, xw1 = -1;
            for (int t = 1; t <= 2; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
                Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
                var e = r.Edges.FirstOrDefault(x => x.ConnId == cHs);
                if (t == 1) { wl1 = sep.WaterLevel; mw1 = sep.WaterMass; xw1 = (e != null && e.MoleFractions != null) ? e.MoleFractions[iW] : -1; }
                else { wl2 = sep.WaterLevel; mw2 = sep.WaterMass; }
            }
            // состав воды дошёл через узлы ТО до притока ячейки (до правки xFlow=null)
            Assert.True(xw1 > 0.99, $"состав входа после ТО не вода: xW={xw1:0.####}");
            Assert.True(wl1 > 0.005, $"после первого тика WaterLevel должен расти: WL={wl1:0.#####}");
            Assert.True(mw1 > 50.0, $"масса воды после первого тика мала: mW={mw1:0.##} кг");
            Assert.True(wl2 > wl1 + 1e-6, $"WaterLevel не растёт: WL1={wl1:0.#####}, WL2={wl2:0.#####}");
            Assert.True(mw2 > mw1, $"масса воды не растёт: mW1={mw1:0.##}, mW2={mw2:0.##} кг");
            Assert.True(sep.LiquidMass < 0.01 * sep.WaterMass, $"налив чистой воды не должен копить УВ: mL={sep.LiquidMass:0.##} кг при mW={sep.WaterMass:0.##} кг");
        }

        // ---- (б) вода — нижний слой, УВ = остаток уровня (замечание Димы п.7) ----
        [Fact]
        public void WaterUnderUv_UvIsRemainder()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            var (objs, conns, sep, cHs) = SceneKt(true);
            var state = new SimulationState();
            double wlRef = -1, uvRef = -1, mLRef = -1;
            for (int t = 1; t <= 3; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
                Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
                double wl = sep.WaterLevel, uv = sep.LiquidLevel - sep.WaterLevel;
                if (t == 1) { wlRef = wl; uvRef = uv; mLRef = sep.LiquidMass; continue; }
                // УВ-остаток стабилен с первого тика (первый split согласует init-состояние с
                // PVT: 0.3 -> ~0.314 — поведение движка, не зависит от налива воды)
                Assert.True(wl > wlRef + 1e-6, $"вода не накапливается нижним слоем: тик {t}: WL={wl:0.####} (прошлый {wlRef:0.####})");
                Assert.True(Math.Abs(uv - uvRef) < 0.005, $"УВ-остаток уровня должен быть стабильным: тик {t}: УВ={uv:0.####} (тик 1: {uvRef:0.####})");
                Assert.True(Math.Abs(sep.LiquidMass - mLRef) < 0.05 * mLRef, $"УВ-жидкость не должна прирастать при наливе воды: тик 1: mL={mLRef:0.#}, тик {t}: mL={sep.LiquidMass:0.#} кг");
                wlRef = wl; uvRef = uv;
            }
            Assert.True(sep.WaterLevel > 0.03, $"слой воды мал: WL={sep.WaterLevel:0.####}");
            Assert.True(sep.WaterMass > 250.0, $"масса воды мала: mW={sep.WaterMass:0.##} кг");
        }

        // ---- (в) порог слияния тонкого слоя воды сохранён (v55.4: слияние < 0.3 % объёма) ----
        [Fact]
        public void ThinLayer_MergesByThreshold()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iW = IdxOf("Вода"), iUv = IdxOf("Толуол");
            // тонкий слой ~0.05 % объёма — сливается в УВ; заметный ~1 % — остаётся слоем W
            var tankThin = new SceneObject { Kind = ObjectKind.Separator, Name = "Сеп-Тонкий", X = 0, Y = 0, HeightOverride = 4.0f, VesselDiameter = 1.5, LiquidLevel = 0.3, WaterLevel = 0.0005, GasPressure = 10.0, Temperature = 25.0 };
            tankThin.LiquidComposition[iW] = 0.002; tankThin.LiquidComposition[iUv] = 0.998;
            EnsureLen(tankThin.WaterComposition); tankThin.WaterComposition[iW] = 1.0;
            tankThin.Composition[iW] = 0.002; tankThin.Composition[iUv] = 0.998;
            tankThin.Nozzles.Add(Nz("bot", 0.05));
            var tankThick = new SceneObject { Kind = ObjectKind.Separator, Name = "Сеп-Толстый", X = 0, Y = 400, HeightOverride = 4.0f, VesselDiameter = 1.5, LiquidLevel = 0.3, WaterLevel = 0.01, GasPressure = 10.0, Temperature = 25.0 };
            tankThick.LiquidComposition[iW] = 0.002; tankThick.LiquidComposition[iUv] = 0.998;
            EnsureLen(tankThick.WaterComposition); tankThick.WaterComposition[iW] = 1.0;
            tankThick.Composition[iW] = 0.002; tankThick.Composition[iUv] = 0.998;
            tankThick.Nozzles.Add(Nz("bot", 0.05));
            var objs = new List<SceneObject> { tankThin, tankThick };
            var state = new SimulationState();
            for (int t = 1; t <= 5; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, new List<SceneConnection>(), SimSettings(), state, 1.0);
                Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
            }
            Assert.True(tankThin.WaterLevel <= 1e-9, $"тонкий слой воды (0.05 % объёма) должен слиться: WL={tankThin.WaterLevel:0.#####}");
            Assert.True(tankThin.WaterMass <= 1e-9, "моли тонкого слоя воды должны перейти в УВ-жидкость");
            Assert.True(tankThick.WaterLevel > 0.005, $"заметный слой воды (1 % объёма) не должен сливаться: WL={tankThick.WaterLevel:0.#####}");
            Assert.True(tankThick.WaterMass > 1e-9, "вода толстого слоя должна остаться в слое W");
        }
    }
}


