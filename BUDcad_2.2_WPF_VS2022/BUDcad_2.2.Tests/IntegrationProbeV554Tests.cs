

using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // v55.4 (КП1.2 средняя партия №2): эталоны пп.51/73/4/20
    public class IntegrationProbeV554Tests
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

        private static void EnsureLen(List<double> list)
        {
            while (list.Count < ComponentLibrary.MaxComponents) list.Add(0.0);
        }

        private static Nozzle Nz(string name, double hFrac)
        {
            return new Nozzle(name, NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = hFrac };
        }

        // ---- п.51: фазная плотность ТРИ ЗОНЫ с водой ----
        // v86 (В8-наполнение, протокол пере-эталонирования): ДО В86 Psat пропана — заглушка
        // (≈1.254 МПа при 25 °C > P подушки 1.0 МПа) → верхний штюцер «пар». ПОСЛЕ В86 —
        // NIST-кривая (extended Antoine ≈ 0.989 МПа < 1.0 МПа): флеш честно даёт СЖАТУЮ
        // ЖИДКОСТЬ (ρ=491) — сцена была ровно на границе насыщения. Сдвинута к P подушки
        // 8 бар (0.8 МПа < Psat) — штюцер физически в насыщенном паре, ожидание прежнее (ρ<50).
        [Fact]
        public void Nozzle_PhaseRho_WaterLayer()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iW = IdxOf("Вода"), iC3 = IdxOf("Пропан");
            var tank = new SceneObject { Kind = ObjectKind.Separator, Name = "Сеп-ГС", X = 0, Y = 0, HeightOverride = 4.0f, VesselDiameter = 1.5, LiquidLevel = 0.6, WaterLevel = 0.3, GasPressure = 8.0, Temperature = 25.0 };
            tank.LiquidComposition[iC3] = 1.0;
            EnsureLen(tank.WaterComposition); tank.WaterComposition[iW] = 1.0;
            tank.VaporComposition[iC3] = 1.0;
            var bot = Nz("bot", 0.05);  // в воде
            var mid = Nz("mid", 0.45);  // в УВ
            var top = Nz("top", 0.9);   // в паре
            double rhoBot = HydraulicEngine.PhaseRhoForNozzle(tank, bot);
            double rhoMid = HydraulicEngine.PhaseRhoForNozzle(tank, mid);
            double rhoTop = HydraulicEngine.PhaseRhoForNozzle(tank, top);
            double[] xw = new double[ComponentLibrary.MaxComponents]; xw[iW] = 1.0;
            double[] xc3 = new double[ComponentLibrary.MaxComponents]; xc3[iC3] = 1.0;
            double rhoW = HydraulicEngine.CalculateLiquidDensity(xw, 25.0);
            double rhoUv = HydraulicEngine.CalculateLiquidDensity(xc3, 25.0);
            Assert.InRange(rhoBot, rhoW * 0.95, rhoW * 1.05);
            Assert.InRange(rhoMid, rhoUv * 0.95, rhoUv * 1.05);
            Assert.True(rhoBot > rhoMid * 1.5, $"ρ_воды ({rhoBot:0.#}) должна заметно превышать ρ_УВ ({rhoMid:0.#})");
            Assert.True(rhoTop < 50.0, $"верхний штюцер — пар, ρ={rhoTop:0.#} должна быть газовой");
        }

        // ---- п.73: flash УВ-подсистемы (PR при PreferPR / идеальная иначе) ----
        [Fact]
        public void FlashUvSubsystem_PR()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iC3 = IdxOf("Пропан"), iC4 = IdxOf("н-Бутан");
            double[] zUv = new double[ComponentLibrary.MaxComponents];
            zUv[iC3] = 0.667; zUv[iC4] = 0.333;
            bool preferPR = FlashEngine.PreferPR;
            try
            {
                FlashEngine.PreferPR = false;
                var id = FlashEngine.FlashUvSubsystem(zUv, 2.0, 25.0);
                Assert.NotNull(id);
                Assert.InRange(id.Beta, 0.0, 1.0);
                FlashEngine.PreferPR = true;
                var pr = FlashEngine.FlashUvSubsystem(zUv, 2.0, 25.0);
                Assert.NotNull(pr);
                Assert.InRange(pr.Beta, 0.0, 1.0);
                if (!pr.SinglePhase) Assert.True(Math.Abs(pr.Y.Sum() - 1.0) < 1e-6, "сумма парных долей ≠ 1");
            }
            finally { FlashEngine.PreferPR = preferPR; }
        }

        // ---- п.4: порог слияния слоёв 0.3 % объёма ----
        [Fact]
        public void MergeLayers_0_3pct()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iW = IdxOf("Вода"), iC3 = IdxOf("Пропан");
            // Тонкий слой воды (~0.05 % объёма) → сливается в УВ; заметный (~0.7 %) → остаётся
            var tankThin = new SceneObject { Kind = ObjectKind.Separator, Name = "Сеп-Тонкий", X = 0, Y = 0, HeightOverride = 4.0f, VesselDiameter = 1.5, LiquidLevel = 0.3, WaterLevel = 0.0015, GasPressure = 10.0, Temperature = 25.0 };
            tankThin.LiquidComposition[iW] = 0.002; tankThin.LiquidComposition[iC3] = 0.998; // моли воды — в ЖИДКОСТИ (молевая модель)
            EnsureLen(tankThin.WaterComposition); tankThin.WaterComposition[iW] = 1.0;
            tankThin.Composition[iW] = 0.002; tankThin.Composition[iC3] = 0.998;
            tankThin.Nozzles.Add(Nz("bot", 0.05));
            var tankThick = new SceneObject { Kind = ObjectKind.Separator, Name = "Сеп-Толстый", X = 0, Y = 400, HeightOverride = 4.0f, VesselDiameter = 1.5, LiquidLevel = 0.3, WaterLevel = 0.15, GasPressure = 10.0, Temperature = 25.0 };
            tankThick.LiquidComposition[iW] = 0.1; tankThick.LiquidComposition[iC3] = 0.9; // моли воды — в ЖИДКОСТИ
            EnsureLen(tankThick.WaterComposition); tankThick.WaterComposition[iW] = 1.0;
            tankThick.Composition[iW] = 0.1; tankThick.Composition[iC3] = 0.9;
            tankThick.Nozzles.Add(Nz("bot", 0.05));
            var objs = new List<SceneObject> { tankThin, tankThick };
            var state = new SimulationState();
            for (int t = 1; t <= 5; t++) { var r = HydraulicEngine.SimulateTick(objs, new List<SceneConnection>(), SimSettings(), state, 1.0); Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3))); }
            // v58.8.7: запись /tmp удалена (захардкоженный путь)
            Assert.True(tankThin.WaterLevel <= 1e-9, $"тонкий слой воды (0.15% объёма) должен слиться: WL={tankThin.WaterLevel:0.####}");
            // Молевая доля 10 % воды → объёмная доля слоя ≈ 0.7 % полного объёма > 0.3 % — слой остаётся
            Assert.True(tankThick.WaterLevel > 0.002, $"заметный слой воды (~0.7 % объёма) не должен сливаться: WL={tankThick.WaterLevel:0.####}");
            Assert.True(tankThick.WaterMass > 1e-9, "вода толстого слоя должна остаться в слое");
            Assert.True(tankThin.WaterMass <= 1e-9, "моли тонкого слоя воды должны перейти в УВ-жидкость");
        }

        // ---- п.20: ILU(0) — эквивалентность решения на большой SPD-системе ----
        [Fact]
        public void ILU_Equivalence()
        {
            int n = 300;
            var A = new SparseMatrix(n);
            double[,] Ad = new double[n, n];
            for (int i = 0; i < n; i++)
            {
                A.Add(i, i, 4.0); Ad[i, i] = 4.0;
                if (i > 0) { A.Add(i, i - 1, -1.0); Ad[i, i - 1] = -1.0; }
                if (i < n - 1) { A.Add(i, i + 1, -1.0); Ad[i, i + 1] = -1.0; }
            }
            var b = new double[n];
            for (int i = 0; i < n; i++) b[i] = 1.0;
            var (xIlu, okIlu) = SparseSolver.BiCGSTAB2(A, b, 1e-10, 3000, useILU: true);
            Assert.True(okIlu, "BiCGSTAB+ILU(0) не сошёлся на SPD-системе 300×300");
            Assert.NotNull(xIlu);
            var xRef = SparseSolver.DenseSolveLU(Ad, b, n);
            Assert.NotNull(xRef);
            double diff = 0.0;
            for (int i = 0; i < n; i++) diff = Math.Max(diff, Math.Abs(xIlu[i] - xRef[i]));
            Assert.True(diff < 1e-5, $"решения ILU и Dense расходятся: max|Δ|={diff:0.###e0}");
        }
    }
}



