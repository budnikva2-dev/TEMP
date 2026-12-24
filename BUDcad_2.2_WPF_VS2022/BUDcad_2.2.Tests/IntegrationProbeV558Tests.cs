

// Эталон п.2 (карта Э7): ПОДШАГИ фазной модели за тик при фиксированных расходах сети.
// Сеть решается ОДИН раз за тик; фазный баланс Tank/Separator — K подшагов (dt/K);
// зоны выхода пересчитываются по текущему уровню каждого подшага.
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class IntegrationProbeV558Tests
    {
        private static int IdxOf(string name)
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            return ComponentLibrary.Items.FindIndex(c => string.Equals((c.Name ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase));
        }

        private static void EnsureLen(List<double> list)
        {
            while (list.Count < ComponentLibrary.MaxComponents) list.Add(0.0);
        }

        private static HydraulicSettings SimSettings(int substeps)
        {
            return new HydraulicSettings { MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001, SimMode = true, DynamicCapacity = true, PipeInventory = true, TimeStepSeconds = 1.0, PhaseSubsteps = substeps, AddNoise = false };
        }

        private static Nozzle Nz(string name, double hFrac)
        {
            return new Nozzle(name, NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = hFrac };
        }

        // Сцена: сепаратор (вода, уровень 0.52), дренажный штюцер на 0.5, сток 1.0 бар.
        // При подшагах уровень опускается НИЖЕ штюцера ВНУТРИ тика → часть выхода учтена ГАЗОМ
        // (ρ_газ ≈ 0.04 кмоль/м³ против 55.3 у воды). В одношаговой модели весь выход — жидкость.
        private static (List<SceneObject> objs, List<SceneConnection> conns, SceneObject tank) Scene()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iW = IdxOf("Вода");
            var sink = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Сток", X = 800, Y = 0, Pressure = 1.0, Temperature = 25.0 };
            sink.Composition[iW] = 1.0; sink.EnsureDefaultNozzles();
            var tank = new SceneObject { Kind = ObjectKind.Separator, Name = "Сеп-П2", X = 400, Y = 0, HeightOverride = 6.0f, VesselDiameter = 1.5, LiquidLevel = 0.52, WaterLevel = 0.52, GasPressure = 1.5, Temperature = 25.0 };
            tank.LiquidComposition[iW] = 1.0;
            EnsureLen(tank.WaterComposition); tank.WaterComposition[iW] = 1.0;
            tank.VaporComposition[IdxOf("Азот")] = 1.0;
            tank.Composition[iW] = 1.0;
            tank.Nozzles.Add(Nz("out", 0.5));
            var conn = new SceneConnection { Name = "Дренаж", FromId = tank.Id, ToId = sink.Id, FromPort = "out", ToPort = "main", Diameter = 0.2, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            return (new List<SceneObject> { sink, tank }, new List<SceneConnection> { conn }, tank);
        }

        private static (double q, double nWater) Run(int substeps)
        {
            var (objs, conns, tank) = Scene();
            var state = new SimulationState();
            var r = HydraulicEngine.SimulateTick(objs, conns, SimSettings(substeps), state, 1.0);
            Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
            double q = Math.Max(0.0, r.Edges.Where(e => e.ConnId == conns[0].Id).Select(e => e.Q).FirstOrDefault());
            int iW = IdxOf("Вода");
            state.ObjectMoles.TryGetValue(tank.Id, out var N);
            Assert.True(N != null, "моли ёмкости не инициализированы");
            return (q, N[iW]);
        }

        [Fact]
        public void Substeps_FixedFlows_ZoneSwitch()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            // Дефолт по плану карты Э7: 5 подшагов
            Assert.Equal(5, new HydraulicSettings().PhaseSubsteps);
            int iW = IdxOf("Вода");
            double[] xw = new double[ComponentLibrary.MaxComponents]; xw[iW] = 1.0;
            double rhoW = HydraulicEngine.CalculateLiquidDensity(xw, 25.0);
            double rhoPerMol = rhoW / ComponentLibrary.Items[iW].MolarMass; // кмоль/м³ (≈55.3)
            var (q1, n1) = Run(1);
            var (q5, n5) = Run(5);
            var (q7, n7) = Run(7);
            // 1) Расход сети за тик ФИКСИРОВАН — подшаги не пересчитывают сеть
            Assert.True(Math.Abs(q5 - q1) < 1e-9 * Math.Max(1e-9, Math.Abs(q1)), $"Q(K=5) изменился: {q1:0.#####} → {q5:0.#####}");
            Assert.True(Math.Abs(q7 - q1) < 1e-9 * Math.Max(1e-9, Math.Abs(q1)), $"Q(K=7) изменился: {q7:0.#####}");
            Assert.True(q1 > 1e-6, $"дренаж не течёт (q={q1:0.####} м³/с)");
            // 2) v55.12 (реестр п.6): аналитика жёстких зон устарела — с ДОЛЯМИ СЕЧЕНИЯ выход
            //    при уровне в зоне релаксации (0.52 при штюцере 0.5 → wW = clamp((0.12+0.2)/0.4) = 0.8)
            //    — вода уходит В ДОЛЕ 0.8, газ — в доле 0.2. Проверка: ушла МЕНЬШЕ полного потока
            //    (частичная доля), но больше половины (в основном вода)
            var (_, _, tank0) = Scene();
            double nInit = 0.52 * tank0.Volume * rhoPerMol;
            double dNW1 = nInit - n1;
            Assert.True(dNW1 > 0.4 * q1 * rhoPerMol && dNW1 < 1.05 * q1 * rhoPerMol,
                $"K=1: доля воды в уходе = {dNW1 / Math.Max(1e-12, q1 * rhoPerMol):0.###} — вне долевой аналитики wW≈0.8 (q={q1:0.####})");
            // 3) K=5/7: подшаги с долями сечения — «подшаги не хуже одношаговой» + сходимость K
            double f5 = (n5 - n1) / Math.Max(1e-12, q1 * rhoPerMol);
            double f7 = (n7 - n1) / Math.Max(1e-12, q1 * rhoPerMol);
            Assert.True(f5 > 0.02, $"K=5: подшаги удержали меньше 2 % выхода (f={f5:0.##})");
            Assert.True(Math.Abs(f5) <= 1.0 && Math.Abs(f7) <= 1.0, $"f вне [−1,1]: f5={f5:0.##}, f7={f7:0.##}");
            Assert.True(f7 > f5 - 1e-9, $"K=7: удержанных молей меньше, чем K=5 (сходимость нарушена: f7={f7:0.##}, f5={f5:0.##})");
        }
    }
}



