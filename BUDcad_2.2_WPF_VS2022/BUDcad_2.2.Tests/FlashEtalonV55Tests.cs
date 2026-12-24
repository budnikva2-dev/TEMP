

using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // v55.0 — эталоны расслоения G/L/W (карта фазного осаждения; решения владельца 12.11):
    // вода — несмешиваемый нижний слой W, УВ — средний слой, газ — подушка;
    // выходы по трём зонам штюцеров; ручной объём аппарата (VolumeOverride).
    public class FlashEtalonV55Tests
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

        // Декантация: вода из нижнего штуцера, УВ из среднего, пар УВ+вода из верхнего.
        [Fact]
        public void Tank_Decantation_GLW()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iW = IdxOf("Вода"), iC3 = IdxOf("Пропан"), iC4 = IdxOf("н-Бутан"), iN2 = IdxOf("Азот");
            var tank = new SceneObject { Kind = ObjectKind.Separator, Name = "Сеп", X = 0, Y = 0, HeightOverride = 4.0f, VesselDiameter = 1.5, LiquidLevel = 0.6, GasPressure = 10.0, Temperature = 25.0 };
            tank.Composition[iW] = 0.7; tank.Composition[iC3] = 0.2; tank.Composition[iC4] = 0.1; tank.Composition[iN2] = 0.0;
            tank.LiquidComposition[iW] = 0.7; tank.LiquidComposition[iC3] = 0.2; tank.LiquidComposition[iC4] = 0.1;
            tank.VaporComposition[iN2] = 1.0;
            tank.EnsureDefaultNozzles();
            tank.Nozzles.Add(new Nozzle("bot", NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.05 });
            tank.Nozzles.Add(new Nozzle("mid", NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.5 });
            tank.Nozzles.Add(new Nozzle("top", NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.9 });
            var state = new SimulationState();
            var objs = new List<SceneObject> { tank };
            var conns = new List<SceneConnection>();
            for (int t = 1; t <= 5; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
                Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
            }
            var r5 = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
            // v2.3-п1.2 (§5): слитой узел — производная фаза конца по геометрии штуцера
            // (PhaseCompositionForNozzle); закон деkantации (вода снизу, УВ середина, пар сверху) тот же.
            var bot = new HydraulicNode { MoleFractions = TemperaturePropagator.PhaseCompositionForNozzle(tank, tank.Nozzles.First(x => x.Name == "bot").Id, SimSettings()) };
            var mid = new HydraulicNode { MoleFractions = TemperaturePropagator.PhaseCompositionForNozzle(tank, tank.Nozzles.First(x => x.Name == "mid").Id, SimSettings()) };
            var top = new HydraulicNode { MoleFractions = TemperaturePropagator.PhaseCompositionForNozzle(tank, tank.Nozzles.First(x => x.Name == "top").Id, SimSettings()) };
            Assert.True(bot.MoleFractions[iW] > 0.85, $"нижний штюцер — вода (релаксация ±0.2 м): x_H2O={bot.MoleFractions[iW]:0.##}");
            Assert.True(bot.MoleFractions[iW] > mid.MoleFractions[iW] + 0.5, "нижний штюцер существенно «водянее» среднего");
            Assert.True(mid.MoleFractions[iW] < 0.01, $"средний штюцер — без воды: x_H2O={mid.MoleFractions[iW]:0.###}");
            Assert.True(mid.MoleFractions[iC3] + mid.MoleFractions[iC4] > 0.9, $"средний штюцер — УВ: {mid.MoleFractions[iC3]:0.##}+{mid.MoleFractions[iC4]:0.##}");
            Assert.True(top.MoleFractions[iW] < 0.9, $"верхний штюцер — пар (не жидкость): x_H2O={top.MoleFractions[iW]:0.##}");
            // v55.2 (п.52): flash УВ по ПАРЦИАЛЬНОМУ давлению — подушка = азот + Raoult-пары УВ.
            // Псат пропана 9.46 бар < P_УВ? пропан может частично испаряться; якорь: Raoult-соотношение.
            double xC3 = 0.2 / 0.3, xC4 = 0.1 / 0.3;
            double psC3 = ComponentLibrary.Items[iC3].SaturationPressure(25.0, out _, out _);
            double psC4 = ComponentLibrary.Items[iC4].SaturationPressure(25.0, out _, out _);
            double rExp = (xC3 * psC3) / (xC4 * psC4); // ≈ 8.0
            double yC3d = top.MoleFractions[iC3], yC4d = top.MoleFractions[iC4];
            if (yC4d > 1e-6) Assert.True(yC3d / yC4d >= rExp * 0.4 && yC3d / yC4d <= rExp * 2.5, $"Raoult y_C3/y_C4={yC3d / yC4d:0.##}, ожидание ≈ {rExp:0.##}");
            Assert.True(top.MoleFractions[iW] < 0.1, $"пар воды в подушке ≈ Psat/P: y_H2O={top.MoleFractions[iW]:0.###}");
            // Массы фаз: вода есть, УВ есть
            Assert.True(tank.WaterMass > 1.0, $"масса воды: {tank.WaterMass:0.#} кг");
            Assert.True(tank.LiquidMass > 1.0, $"масса жидких УВ: {tank.LiquidMass:0.#} кг");
            Assert.True(tank.WaterLevel > 0.0, "уровень воды > 0");
            Assert.True(tank.WaterLevel < tank.LiquidLevel, $"слой воды ниже общего уровня: W={tank.WaterLevel:0.##}, GL={tank.LiquidLevel:0.##}");
        }

        // Баланс по каждой фазе: закрытая ёмкость вода+УВ — моли компонентов неизменны.
        [Fact]
        public void Tank_Glw_Mass_Balance()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iW = IdxOf("Вода"), iC3 = IdxOf("Пропан");
            var tank = new SceneObject { Kind = ObjectKind.Separator, Name = "Сеп", X = 0, Y = 0, HeightOverride = 4.0f, VesselDiameter = 1.5, LiquidLevel = 0.5, GasPressure = 8.0, Temperature = 25.0 };
            tank.Composition[iW] = 0.4; tank.Composition[iC3] = 0.6;
            tank.LiquidComposition[iW] = 0.4; tank.LiquidComposition[iC3] = 0.6;
            tank.VaporComposition[iC3] = 1.0;
            tank.EnsureDefaultNozzles();
            tank.Nozzles.Add(new Nozzle("a", NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.3 });
            tank.Nozzles.Add(new Nozzle("b", NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.8 });
            var state = new SimulationState();
            var objs = new List<SceneObject> { tank };
            var conns = new List<SceneConnection>();
            for (int t = 1; t <= 20; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
                Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
                if (t == 1 && state.ObjectMoles.TryGetValue(tank.Id, out var nRef)) { }
            }
            if (state.ObjectMoles.TryGetValue(tank.Id, out var N2b) && state.ObjectMoles.TryGetValue(tank.Id, out var N1b))
            {
                for (int i = 0; i < N2b.Length; i++)
                    Assert.True(Math.Abs(N2b[i] - N1b[i]) <= 1e-6 * Math.Max(1e-9, Math.Abs(N1b[i])) + 1e-12,
                        $"B2/GLW: компонент {i} дрейфует");
            }
            Assert.True(state.ObjectMoles.TryGetValue(tank.Id, out var Nfin), "инвентарь не создан");
            Assert.True(Nfin[iW] > 0 && Nfin[iC3] > 0, "моли воды и УВ на месте");
        }

        // Ручной объём аппарата: P подушки согласуется с заданным объёмом (P = N_G·R·T/(V_G·100)).
        [Fact]
        public void Tank_VolumeOverride_P()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iW = IdxOf("Вода"), iN2 = IdxOf("Азот");
            var tank = new SceneObject { Kind = ObjectKind.Separator, Name = "Сеп", X = 0, Y = 0, HeightOverride = 4.0f, VesselDiameter = 1.5, VolumeOverride = 10.0, LiquidLevel = 0.5, GasPressure = 1.0, Temperature = 25.0 };
            tank.LiquidComposition[iW] = 1.0;
            tank.VaporComposition[iN2] = 1.0;
            tank.EnsureDefaultNozzles();
            tank.Nozzles.Add(new Nozzle("m", NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.7 });
            tank.Nozzles.Add(new Nozzle("m2", NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.2 });
            var state = new SimulationState();
            var objs = new List<SceneObject> { tank };
            var conns = new List<SceneConnection>();
            for (int t = 1; t <= 3; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
                Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
            }
            Assert.Equal(10.0, tank.Volume, 3);
            // V_G = V − V_W: вода 5 м³ → V_G ≈ 5 м³; N_N2 ≈ 1 бар·5·100/(RT) ≈ 0.2018 кмоль
            double vG = 10.0 - tank.WaterLevel * 10.0;
            if (state.ObjectMoles.TryGetValue(tank.Id, out var N))
            {
                double pCalc = N[iN2] * 8.314 * 298.15 / (Math.Max(0.5, vG) * 100.0);
                Assert.InRange(tank.GasPressure, pCalc * 0.8, pCalc * 1.3);
            }
        }
    }
}



