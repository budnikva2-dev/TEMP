

// v57 (реестр п.121): воссоздание эталонов колонны (13), потерянных при сбросе
// песочницы v56-хода (Tests не входили в full_code). Эталоны по Части XXXI PSR /
// решению владельца о колонне (реестр п.1).
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class ColumnEngineTests
    {
        private static int _idSeed = 700;

        private static SceneObject MakeColumn(int trays = 4, double relax = 0.3, int budget = 4, double compositionFirst = 0.0)
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load(); // v79: библиотека — до flash (независимость от порядка тестов)
            var col = new SceneObject
            {
                Id = _idSeed++, Kind = ObjectKind.Column, Name = "К",
                X = 0, Y = 0, Elevation = 0,
                ColumnTrays = trays, ColumnRelaxFactor = relax, ColumnTickBudget = budget,
                ColumnTrayDpBar = 0.005, Pressure = 2.0, Temperature = 40.0,
                GasPressure = 3.0, VesselDiameter = 1.5
            };
            if (compositionFirst > 0) col.Composition = new List<double> { compositionFirst };
            return col;
        }

        private static List<SceneObject> One(SceneObject col) => new List<SceneObject> { col };
        private static HydraulicSettings St() => new HydraulicSettings { DynamicCapacity = false };
        private static List<string> Step(SceneObject col, HydraulicResult res = null, List<SceneConnection> conns = null, double dt = 1.0)
        {
            var warnings = new List<string>();
            ColumnEngine.StepColumns(One(col), res, conns, St(), dt, warnings);
            return warnings;
        }

        [Fact]
        public void EnsureStates_CreatesTrayStates()
        {
            var col = MakeColumn(5);
            ColumnEngine.EnsureStates(col);
            Assert.Equal(5, col.ColumnTrayStates.Count);
            for (int i = 0; i < 5; i++) Assert.Equal(i, col.ColumnTrayStates[i].Index);
            Assert.NotNull(col.ColumnFlows);
            Assert.Equal(col.ColumnDiameterM, col.VesselDiameter, 6);
        }

        [Fact]
        public void EnsureStates_ResizesToColumnTrays()
        {
            var col = MakeColumn(3);
            ColumnEngine.EnsureStates(col);
            col.ColumnTrays = 6;
            ColumnEngine.EnsureStates(col);
            Assert.Equal(6, col.ColumnTrayStates.Count);
            col.ColumnTrays = 2;
            ColumnEngine.EnsureStates(col);
            Assert.Equal(2, col.ColumnTrayStates.Count);
            Assert.Equal(0, col.ColumnTrayStates[0].Index);
            Assert.Equal(1, col.ColumnTrayStates[1].Index);
        }

        [Fact]
        public void LinearPressure_ByHeight()
        {
            var col = MakeColumn(4);
            col.ColumnTrayDpBar = 0.01; col.GasPressure = 3.0;
            ColumnEngine.EnsureStates(col);
            Step(col);
            for (int j = 0; j < 4; j++)
                Assert.Equal(Math.Max(0.05, 3.0 - j * 0.01), col.ColumnTrayStates[j].PressureBar, 6);
        }

        [Fact]
        public void WaveBudget_AdvancesFronts()
        {
            var col = MakeColumn(4, budget: 1);
            ColumnEngine.EnsureStates(col);
            ColumnEngine.ResetWave(col);
            Step(col);
            var (lf, vf) = ColumnEngine.WaveRange(col, 4);
            Assert.Equal(1, lf);
            Assert.Equal(3, vf);
        }

        [Fact]
        public void WaveBudget_CompletesAllTrays()
        {
            var col = MakeColumn(4, budget: 1);
            ColumnEngine.EnsureStates(col);
            ColumnEngine.ResetWave(col);
            for (int t = 0; t < 4; t++) Step(col);
            var (lf, vf) = ColumnEngine.WaveRange(col, 4);
            Assert.Equal(0, lf);
            Assert.Equal(4, vf);
        }

        [Fact]
        public void Relaxation_BlendsNewWithPrevious()
        {
            var col = MakeColumn(3, relax: 0.4, compositionFirst: 1.0);
            ColumnEngine.EnsureStates(col);
            col.ColumnTrayStates[1].LiquidMass = 10.0;
            col.ColumnTrayStates[1].VaporMass = 5.0;
            double prevLiq = 10.0, prevTotal = 15.0;
            ColumnEngine.ResetWave(col);
            Step(col);
            // Двойная обработка фронтами за тик — легальна (ослабленный эталон, реестр п.1):
            // инвариант релаксации — holdup тарелки сохранён, распределение L/V сместилось
            // к flash-равновесию, масса не рождается и не исчезает.
            double totalAfter = col.ColumnTrayStates[1].LiquidMass + col.ColumnTrayStates[1].VaporMass;
            Assert.Equal(prevTotal, totalAfter, 6);
            double newLiq = col.ColumnTrayStates[1].LiquidMass;
            Assert.InRange(newLiq, 0.0, prevTotal);
            Assert.NotEqual(prevLiq, newLiq, 4);
        }

        [Fact]
        public void RecycleFlows_KeepTrayMassConserved()
        {
            var col = MakeColumn(4, compositionFirst: 1.0);
            ColumnEngine.EnsureStates(col);
            for (int j = 0; j < 4; j++) { col.ColumnTrayStates[j].LiquidMass = 5.0 + j; col.ColumnTrayStates[j].VaporMass = 2.0; }
            ColumnEngine.ResetWave(col);
            double before = col.ColumnTrayStates.Sum(t => t.LiquidMass + t.VaporMass);
            Step(col);
            Step(col);
            double after = col.ColumnTrayStates.Sum(t => t.LiquidMass + t.VaporMass);
            Assert.Equal(before, after, 6);
        }

        [Fact]
        public void Convergence_ReachedAfterTicks()
        {
            var col = MakeColumn(4);
            ColumnEngine.EnsureStates(col);
            ColumnEngine.ResetWave(col);
            for (int t = 0; t < 6; t++) Step(col); // v78 (КП2.1-С6): окно 5 тиков (первый тик — профиль не собран)
            Assert.True(col.ColumnConverged);
        }

        // v78 (КП2.1-С6): составная метрика — формулы
        [Fact]
        public void ConvMetrics_Formulas()
        {
            var col = MakeColumn(3);
            ColumnEngine.EnsureStates(col);
            var trays = col.ColumnTrayStates;
            trays[0].LiquidMass = 10.1; trays[1].LiquidMass = 5.05; trays[2].LiquidMass = 0.2;
            trays[0].TemperatureC = 100.05; trays[1].TemperatureC = 99.0; trays[2].TemperatureC = 98.4;
            var prevMass = new List<double> { 10.0, 5.0, 0.0 };
            var prevTemps = new List<double> { 100.0, 99.0, 98.0 };
            var (l1, linf, hasPrev) = ColumnEngine.ComputeConvMetrics(prevMass, prevTemps, trays);
            Assert.True(hasPrev);
            Assert.InRange(l1, 0.35 / 15.35 - 1e-12, 0.35 / 15.35 + 1e-12);
            Assert.InRange(linf, 0.4 - 1e-9, 0.4 + 1e-9);
            var (l1b, linfb, hasPrevB) = ColumnEngine.ComputeConvMetrics(null, null, trays);
            Assert.False(hasPrevB);
            Assert.True(double.IsNaN(l1b) && double.IsNaN(linfb));
        }

        [Fact]
        public void ConvStatus_Thresholds()
        {
            var col = MakeColumn(3);
            col.ColumnL1Residual = 1e-6; col.ColumnLinfResidual = 0.03;
            var st = ColumnEngine.ConvStatus(col, true, 5);
            Assert.Equal("СОШЛАСЬ", st.text);
            Assert.Equal((76, 175, 80), (st.r, st.g, st.b));
            col.ColumnL1Residual = 0.05; // L1 выше порога «не сошлась»
            st = ColumnEngine.ConvStatus(col, true, 5);
            Assert.Equal("НЕ СОШЛАСЬ", st.text);
            col.ColumnL1Residual = 1e-6; col.ColumnLinfResidual = 6.0; // L∞ выше порога
            st = ColumnEngine.ConvStatus(col, true, 5);
            Assert.Equal("НЕ СОШЛАСЬ", st.text);
            col.ColumnL1Residual = 5e-3; col.ColumnLinfResidual = 0.05; // между — тренд
            st = ColumnEngine.ConvStatus(col, true, 2);
            Assert.Equal("ТРЕНД", st.text);
            col.ColumnL1Residual = 1e-6; col.ColumnLinfResidual = 0.03;
            st = ColumnEngine.ConvStatus(col, true, 4); // окно не набрано — тренд
            Assert.Equal("ТРЕНД", st.text);
            st = ColumnEngine.ConvStatus(col, false, 0); // профиль не собран — тренд
            Assert.Equal("ТРЕНД", st.text);
        }

        [Fact]
        public void CubeRelays_ToVesselBoundary()
        {
            var col = MakeColumn(4);
            ColumnEngine.EnsureStates(col);
            col.ColumnTrayStates[3].LiquidMass = 100.0;
            col.ColumnTrayStates[3].TemperatureC = 55.0;
            ColumnEngine.ResetWave(col);
            Step(col);
            Assert.Equal(col.ColumnTrayStates[3].PressureBar, col.GasPressure, 6);
            Assert.Equal(55.0, col.Temperature, 6);
            Assert.True(col.LiquidLevel > 0.0 && col.LiquidLevel <= 1.0);
        }

        [Fact]
        public void Clone_DeepCopiesTrays()
        {
            var col = MakeColumn(3);
            ColumnEngine.EnsureStates(col);
            col.ColumnTrayStates[1].LiquidMass = 42.0;
            var cp = col.Clone();
            Assert.NotSame(col.ColumnTrayStates, cp.ColumnTrayStates);
            cp.ColumnTrayStates[1].LiquidMass = 7.0;
            Assert.Equal(42.0, col.ColumnTrayStates[1].LiquidMass, 6);
        }

        [Fact]
        public void Column_Kind_IsPhaseSeparator()
        {
            Assert.True(new SceneObject { Kind = ObjectKind.Column }.IsPhaseSeparator);
            Assert.True(new SceneObject { Kind = ObjectKind.Tank }.IsPhaseSeparator);
            Assert.True(new SceneObject { Kind = ObjectKind.Separator }.IsPhaseSeparator);
            Assert.False(new SceneObject { Kind = ObjectKind.Pump }.IsPhaseSeparator);
        }

        [Fact]
        public void FlowMassKg_ScalesWithDtAndRho()
        {
            Assert.Equal(10.0, ColumnEngine.FlowMassKg(36.0, 1.0, 1000.0), 6);
            Assert.Equal(20.0, ColumnEngine.FlowMassKg(36.0, 2.0, 1000.0), 6);
            Assert.Equal(10.0, ColumnEngine.FlowMassKg(-36.0, 1.0, 1000.0), 6);
        }

        [Fact]
        public void NetworkFeed_ReachesColumn_NoErrors()
        {
            var col = MakeColumn(4);
            ColumnEngine.EnsureStates(col);
            col.ColumnFlows.Add(new ColumnFlowSpec { Role = "Feed", StageIndex = 0, NozzleId = 1, Name = "F" });
            var conn = new SceneConnection { Id = 7, FromId = 1, ToId = col.Id, ToNozzleId = 1, Name = "F1" };
            var res = new HydraulicResult();
            res.Edges.Add(new HydraulicEdge { ConnId = 7, Q = 0.001, R = 1e5, Diameter = 0.1 });
            ColumnEngine.ResetWave(col);
            var warnings = Step(col, res, new List<SceneConnection> { conn }, dt: 60.0);
            Assert.Empty(warnings);
            Assert.True(col.ColumnTrayStates[0].LiquidMass > 1e-9, "масса притока не дошла до тарелки подачи");
        }
    }
}



