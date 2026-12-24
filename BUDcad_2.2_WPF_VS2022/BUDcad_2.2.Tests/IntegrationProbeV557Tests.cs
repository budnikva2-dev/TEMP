

// Эталоны средней партии:
//   1. п.16 — flash входного потока на глубине штюцера (давление точки входа + β)
//   2. п.12 — init↔split при загрузке схемы (инициализация молей ПО ФАЗАМ, B8)
//   3. п.23 — NPSH-кривая насоса: NPSHa < NPSHr → подача гасится
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class IntegrationProbeV557Tests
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

        // ---- п.16: давление точки входа — на глубине штюцера; flash притока по этому давлению ----
        [Fact]
        public void InflowFlash_DepthVsSurface()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iW = IdxOf("Вода");
            Assert.True(iW >= 0, "Вода не найдена");
            var tank = new SceneObject { Kind = ObjectKind.Separator, Name = "Сеп-Гл", X = 0, Y = 0, HeightOverride = 6.0f, VesselDiameter = 1.5, LiquidLevel = 0.9, WaterLevel = 0.9, GasPressure = 1.4, Temperature = 25.0 };
            tank.LiquidComposition[iW] = 1.0; EnsureLen(tank.WaterComposition); tank.WaterComposition[iW] = 1.0; tank.Composition[iW] = 1.0;
            int iN2 = IdxOf("Азот"); tank.VaporComposition[iN2] = 1.0;
            var nzIn = Nz("in", 0.10);
            tank.Nozzles.Add(nzIn);
            // Давление точки входа: P_газ + столб воды над штюцером (двухслойная гидростатика v55.2)
            double pDepth = TemperaturePropagator.PressureAtNozzleDepth(tank, nzIn);
            double[] xw = new double[ComponentLibrary.MaxComponents]; xw[iW] = 1.0;
            double rhoW = HydraulicEngine.CalculateLiquidDensity(xw, 25.0);
            double zNz = nzIn.GetWorldPosition(tank).Item3;
            double hCol = Math.Max(0.0, Nozzle.LevelWorldZ(tank, 0.9) - zNz);
            double pExp = 1.4 + rhoW * 9.81 * hCol / 1e5;
            Assert.True(Math.Abs(pDepth - pExp) < 1e-9, $"P_глуб={pDepth:0.####} ≠ формуле {pExp:0.####}");
            // Столб в рабочем диапазоне карты фаз S3: 0.3–0.5 бар
            Assert.InRange(pDepth - 1.4, 0.3, 0.55);
            // Flash притока: вода 115 °C — Psat между P_поверхности и P_глубины:
            // у поверхности — отгон (β>0), на глубине (P выше) — жидкость (β=0)
            double psat115 = ComponentLibrary.Items[iW].SaturationPressure(115.0, out _, out _) * 10.0; // бар
            double betaSurf = FlashEngine.FlashFor(xw, 1.4, 115.0).Beta;
            double betaDepth = FlashEngine.FlashFor(xw, pDepth, 115.0).Beta;
            Assert.True(betaSurf > 0.5, $"у поверхности (P=1.4 < Psat={psat115:0.###}) отгон должен быть: β={betaSurf:0.###}");
            Assert.True(betaDepth < 0.05, $"на глубине (P={pDepth:0.###} > Psat={psat115:0.###}) приток — жидкость: β={betaDepth:0.###}");
            // Живой прогон: подача 115 °C → сепаратор, 3 тика без ошибок, приток принят
            var feed = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Вода-115", X = -300, Y = 0, Pressure = 2.5, Temperature = 115.0 };
            feed.Composition[iW] = 1.0; feed.EnsureDefaultNozzles();
            var conn = new SceneConnection { Name = "Подача", FromId = feed.Id, ToId = tank.Id, FromPort = "main", ToPort = "in", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var objs = new List<SceneObject> { feed, tank };
            var conns = new List<SceneConnection> { conn };
            var state = new SimulationState();
            HydraulicResult r = null;
            for (int t = 1; t <= 3; t++)
            {
                r = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
                Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
            }
            Assert.True(tank.LiquidLevel >= 0.9, "приток не принят");
        }

        // ---- п.12: init↔split при загрузке — моли ПО ФАЗАМ; split воспроизводит уровень/слои ----
        [Fact]
        public void Init_PhaseSplit_Roundtrip()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iW = IdxOf("Вода"), iMeg = IdxOf("МЭГ (этиленгликоль)"), iN2 = IdxOf("Азот");
            Assert.True(iW >= 0 && iMeg >= 0 && iN2 >= 0, "Вода/МЭГ/Азот не найдены");
            var tank = new SceneObject { Kind = ObjectKind.Separator, Name = "Сеп-ИС", X = 0, Y = 0, HeightOverride = 4.0f, VesselDiameter = 1.5, LiquidLevel = 0.6, WaterLevel = 0.2, GasPressure = 1.5, Temperature = 25.0 };
            tank.LiquidComposition[iMeg] = 1.0;
            EnsureLen(tank.WaterComposition); tank.WaterComposition[iW] = 1.0;
            tank.VaporComposition[iN2] = 1.0;
            tank.Composition[iW] = 0.333; tank.Composition[iMeg] = 0.667;
            int maxC = ComponentLibrary.MaxComponents;
            double V = tank.Volume;
            Assert.True(V > 0.1, "объём ёмкости не рассчитан");
            // Init: моли по фазам (как после загрузки схемы) — вода/УВ/подушка раздельно
            double[] N = TemperaturePropagator.InitMolesFromState(tank, maxC, 25.0);
            Assert.True(N.Sum() > 1e-6, "инициализация молей пустая");
            Assert.True(N[iW] > 1e-6, "вода из WaterLevel не инициализирована — B8 не работает");
            Assert.True(N[iMeg] > 1e-6, "УВ-жидкость не инициализирована");
            Assert.True(N[iN2] > 1e-6, "подушка (Азот) не инициализирована");
            // Split (публичен с v55.7) — воспроизводит заданные уровень и слои без перескока
            var xl = new double[maxC]; var yg = new double[maxC]; var xws = new double[maxC];
            TemperaturePropagator.IsochoricSplit(N, 25.0, V, 1.5, xl, yg, xws, out double nL, out double nG, out double nW, out double pIso, out bool gas);
            double MWw = ComponentLibrary.Items[iW].MolarMass;
            double MWm = ComponentLibrary.Items[iMeg].MolarMass;
            double rhoWs = HydraulicEngine.CalculateLiquidDensity(xws, 25.0);
            double vW = (nW > 1e-12 && rhoWs > 1e-9) ? nW * MWw / rhoWs : 0.0;
            Assert.True(Math.Abs(vW / V - 0.2) < 0.01, $"слой воды после split: {vW / V:0.###} ≠ заданному 0.2");
            double rhoL = HydraulicEngine.CalculateLiquidDensity(xl, 25.0);
            double vL = (nL > 1e-12 && rhoL > 1e-9) ? nL * MWm / rhoL : 0.0;
            Assert.True(Math.Abs((vW + vL) / V - 0.6) < 0.01, $"уровень после split: {(vW + vL) / V:0.###} ≠ заданному 0.6");
            // P подушки: азот по PVT + Psat воды — согласована с заданной (без гигантского скачка)
            double psW25 = ComponentLibrary.Items[iW].SaturationPressure(25.0, out _, out _) * 10.0; // бар
            Assert.True(Math.Abs(pIso - (1.5 + psW25)) < 0.05, $"P подушки после split: {pIso:0.###} ≠ заданной+Psat(вода) {1.5 + psW25:0.###} | N[iW]={N[iW]:0.####} N[iMeg]={N[iMeg]:0.####} N[iN2]={N[iN2]:0.####} nL={nL:0.####} nG={nG:0.####} nW={nW:0.####} vG={V - vW - vL:0.####} V={V:0.####}");
            // Живой прогон (5 тиков, изолированная ёмкость): уровень/слои/P не «прыгают»
            tank.Nozzles.Add(Nz("top", 0.5));
            var objs = new List<SceneObject> { tank };
            var state = new SimulationState();
            for (int t = 1; t <= 5; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, new List<SceneConnection>(), SimSettings(), state, 1.0);
                Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
            }
            Assert.InRange(tank.LiquidLevel, 0.55, 0.65);
            Assert.InRange(tank.WaterLevel, 0.15, 0.25);
            Assert.InRange(tank.GasPressure, 1.3, 1.8);
        }

        // ---- п.23: NPSH-кривая насоса — NPSHa < NPSHr → подача гасится ----
        private static NetworkSpec PumpSpec(bool npsht, double psatPa, double baseM = 12.0, double kCurve = 0.01)
        {
            var spec = new NetworkSpec();
            spec.Nodes.Add(new NetworkNodeSpec { Key = "S", IsBoundary = true, BoundaryP = 1.0 });
            spec.Nodes.Add(new NetworkNodeSpec { Key = "D", IsBoundary = true, BoundaryP = 1.0 });
            spec.Edges.Add(new NetworkEdgeSpec
            {
                IndexA = 0, IndexB = 1, ConnId = -1, R = 1e3, Diameter = 0.2,
                IsPump = true, Density = 1000.0,
                PumpMaxQ = 36.0 / 3600.0,
                PumpMaxDpPa = 5.0 * 1e5,
                PumpNpshtEnabled = npsht, PumpNpshtBaseM = baseM, PumpNpshtCurveK = kCurve,
                PumpNpshtRhoKgM3 = 1000.0, PumpNpshtPsatPa = psatPa
            });
            for (int i = 0; i < spec.Nodes.Count; i++) spec.KeyIndex[spec.Nodes[i].Key] = i;
            return spec;
        }

        private static (double q, bool ok) RunQ(NetworkSpec spec)
        {
            var outNodes = new Dictionary<int, HydraulicNode>();
            var outEdges = new Dictionary<int, HydraulicEdge>();
            var diag = new List<string>();
            for (int i = 0; i < spec.Nodes.Count; i++)
                outNodes[i] = new HydraulicNode { Key = spec.Nodes[i].Key, IsBoundary = spec.Nodes[i].IsBoundary };
            foreach (var e in spec.Edges)
                outEdges[e.ConnId] = new HydraulicEdge { ConnId = e.ConnId, IndexA = e.IndexA, IndexB = e.IndexB };
            int iters = 0; double resid = 0;
            var settings = new HydraulicSettings { MaxIterations = 500, Tolerance = 1e-10, RelaxationFactor = 1.0, MinPressureBar = 0.001, DynamicCapacity = false }; // v55.16 (п.107): прежняя семантика
            bool ok = GgaSolver.Solve(Enumerable.Range(0, spec.Nodes.Count).ToList(),
                Enumerable.Range(0, spec.Edges.Count).ToList(), spec.Nodes, spec.Edges,
                settings, outNodes, outEdges, diag, ref iters, ref resid);
            return (outEdges[-1].Q, ok);
        }

        [Fact]
        public void Npsht_Curve_ReducesPumpFlow()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iW = IdxOf("Вода");
            double psat20 = ComponentLibrary.Items[iW].SaturationPressure(20.0, out _, out _) * 1e6; // Па
            double psat80 = ComponentLibrary.Items[iW].SaturationPressure(80.0, out _, out _) * 1e6;
            // A: без NPSH — базовая подача (близка к qMax при низком сопротивлении)
            var (qA, okA) = RunQ(PumpSpec(false, 0.0));
            Assert.True(okA, "A: solver не сошёлся");
            // B: NPSHr(Q)=8+0.01·Q²; NPSHa=(1e5−Psat(20))/(1000·9.81)≈9.9 м < NPSHr(36)=21 →
            // подача ограничена корнем NPSHr(Q)=NPSHa ≈ 13.8 м³/ч
            var (qB, okB) = RunQ(PumpSpec(true, psat20, baseM: 8.0, kCurve: 0.01));
            Assert.True(okB, "B: solver не сошёлся");
            Assert.True(qB < 0.6 * qA, $"B: подача не ограничена кривой NPSH ({qB * 3600:0.#} против {qA * 3600:0.#})");
            Assert.True(qB > 0.2 * qA, $"B: подача задушена сильнее кривой NPSH ({qB * 3600:0.#} против {qA * 3600:0.#})");
            // C: горячая вода 80 °C — Psat(80) > P_всаса: NPSHa < базового → полный срыв подачи
            var (qC, okC) = RunQ(PumpSpec(true, psat80));
            Assert.True(okC, "C: solver не сошёлся");
            Assert.True(qC < 0.02 * qA, $"C: при отрицательном NPSHa подача должна сорваться ({qC * 3600:0.#} против {qA * 3600:0.#})");
            // D: NPSHr(Q)=5+0.001·Q²; NPSHa≈9.9 > NPSHr(36)=6.3 — кламп НЕ должен трогать подачу
            var (qD, okD) = RunQ(PumpSpec(true, psat20, baseM: 5.0, kCurve: 0.001));
            Assert.True(okD, "D: solver не сошёлся");
            Assert.True(Math.Abs(qD - qA) < 0.02 * qA, $"D: без нарушенного NPSHa подача изменилась ({qD * 3600:0.#} против {qA * 3600:0.#})");
        }
    }
}



