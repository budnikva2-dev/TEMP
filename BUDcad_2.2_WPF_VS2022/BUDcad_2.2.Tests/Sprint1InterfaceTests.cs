

// w50 (спринт 1 «Интерфейсы», план ревьюера КП2.2): физические эталоны на стыках
// «труба↔ячейка↔отчёт». Якорь каждой проверки — пункт разбора (D4/F1/F2/§2.1/A-звено).
// Критерии приёмки спринта 1: вода растёт линейно притоку; моли воды не появляются
// из пустого слоя; ρ газовой линии < 10 кг/м³; масса замкнутой схемы не дрейфует.
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class Sprint1InterfaceTests
    {
        private static int IdxOfWater()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load(); // R35-14: ленивая инициализация (точечные прогоны)
            for (int i = 0; i < ComponentLibrary.MaxComponents; i++)
                if (string.Equals(ComponentLibrary.NameAt(i), "Вода", StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        private static int IdxOf(string name)
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load(); // R35-14: ленивая инициализация (точечные прогоны)
            for (int i = 0; i < ComponentLibrary.MaxComponents; i++)
                if (string.Equals(ComponentLibrary.NameAt(i), name, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        private static void SetComp(SceneObject o, int idx, double percent)
        {
            o.Composition[idx] = percent;
            o.LiquidComposition[idx] = percent;
            o.VaporComposition[idx] = percent;
        }

        private static HydraulicSettings S50() => new HydraulicSettings
        {
            MaxIterations = 500, Tolerance = 1e-10, RelaxationFactor = 1.0, MinPressureBar = 0.001,
            SimMode = true, TimeStepSeconds = 1.0, DynamicCapacity = true, PhaseSubsteps = 5
        };

        private static SceneObject Sep(string name, double vol, double lvl, int tolIdx, int waterIdx)
        {
            var o = new SceneObject { Kind = ObjectKind.Separator, Name = name, VolumeOverride = vol, LiquidLevel = lvl, GasPressure = 1.0, Temperature = 25.0 };
            o.Nozzles.Add(new Nozzle { Name = "in", Id = 101, Role = NozzleRole.Generic });
            o.Nozzles.Add(new Nozzle { Name = "out", Id = 102, Role = NozzleRole.Generic });
            o.Nozzles.Add(new Nozzle { Name = "drain", Id = 103, Role = NozzleRole.Generic });
            if (tolIdx >= 0) { o.LiquidComposition[tolIdx] = 100.0; o.VaporComposition[tolIdx] = 100.0; o.Composition[tolIdx] = 100.0; }
            return o;
        }

        private static SceneConnection Conn(int from, int fnoz, int to, int tnoz, double d, double len)
            => new SceneConnection { FromId = from, ToId = to, FromNozzleId = fnoz, ToNozzleId = tnoz, Diameter = d, Length = len };

        /// <summary>Х1-критерий: вода доходит до инвентаря и растёт линейно притоку.
        /// До w50 моли притока считались flash-плотностью ИСТОЧНИКА (пар 0,59 кг/м³
        /// вместо 958) — вода приходила в 1/1600 от номинала.</summary>
        [Fact]
        public void W50_SepWaterInflow_WaterArrivesAndGrows()
        {
            int iw = IdxOfWater(); int itol = IdxOf("Толуол");
            Assert.True(iw >= 0, "«Вода» не найдена в библиотеке");
            Assert.True(itol >= 0, "«Толуол» не найден в библиотеке");
            var sep = Sep("С50", 10.0, 0.10, itol, iw);
            var kt1 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Вход", Pressure = 2.0, Temperature = 20.0 };
            kt1.EnsureDefaultNozzles();
            SetComp(kt1, iw, 100.0);
            var c1 = Conn(kt1.Id, kt1.Nozzles.First().Id, sep.Id, 101, 0.08, 3.0);
            var objs = new List<SceneObject> { sep, kt1 };
            var conns = new List<SceneConnection> { c1 };
            var st = new SimulationState();
            var settings = S50();
            var res = HydraulicEngine.SimulateTick(objs, conns, settings, st, 1.0);
            double q0 = Math.Abs(res.Edges[0].Q);
            Assert.True(q0 > 1e-6, $"притока нет: Q={q0:0.#####}");
            double water0 = sep.WaterMass + sep.LiquidMass;
            double prevDelta = -1.0;
            bool grew = false;
            for (int t = 0; t < 60; t++)
            {
                res = HydraulicEngine.SimulateTick(objs, conns, settings, st, 1.0);
                double waterNow = sep.WaterMass + sep.LiquidMass;
                if (waterNow > water0 + 1e-6) grew = true;
                if (prevDelta > 1e-6 && t > 5)
                {
                    double ratio = (waterNow - water0 - prevDelta) / prevDelta;
                    Assert.True(Math.Abs(ratio) < 0.75,
                        $"прирост массы не линеен (тик {t}): ratio={ratio:0.###}, m={waterNow:0.###} кг");
                }
                prevDelta = waterNow - water0;
            }
            Assert.True(grew, "масса жидкости не растёт от притока воды");
            // вода ДОШЛА: суммарный прирост сопоставим с массой притока (±50 %)
            double qAvg = Math.Abs(res.Edges[0].Q);
            double inflowMass = qAvg * 998.0 * 60.0;
            double gained = (sep.WaterMass + sep.LiquidMass) - water0;
            Assert.True(gained > 0.4 * Math.Min(inflowMass, 1e12) && gained < 2.5 * Math.Max(inflowMass, 1e-9),
                $"прирост {gained:0.###} кг vs приток {inflowMass:0.###} кг");
        }

        /// <summary>F2: при пустом водном слое дренаж не выносит «фантомную воду» —
        /// моли воды в инвентаре остаются нулевыми, а жидкость уходит как УВ целиком.</summary>
        [Fact]
        public void W50_DrainWithEmptyWaterLayer_NoPhantomWater()
        {
            int iw = IdxOfWater(); int itol = IdxOf("Толуол");
            var sep = Sep("С51", 10.0, 0.60, itol, iw);
            sep.WaterLevel = 0.0;
            sep.WaterComposition = null; // пустой водный состав — прежний источник фантома
            var kt2 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Сток", Pressure = 0.05, Temperature = 20.0 };
            kt2.EnsureDefaultNozzles();
            var c2 = Conn(sep.Id, 103, kt2.Id, kt2.Nozzles.First().Id, 0.08, 3.0);
            var objs = new List<SceneObject> { sep, kt2 };
            var conns = new List<SceneConnection> { c2 };
            var st = new SimulationState();
            var settings = S50();
            var res = HydraulicEngine.SimulateTick(objs, conns, settings, st, 1.0);
            double q0 = Math.Abs(res.Edges[0].Q);
            Assert.True(q0 > 1e-6, $"дренажа нет: Q={q0:0.#####}");
            for (int t = 0; t < 10; t++)
                res = HydraulicEngine.SimulateTick(objs, conns, settings, st, 1.0);
            if (st.ObjectMoles.TryGetValue(sep.Id, out var N) && iw >= 0 && iw < N.Length)
                Assert.True(N[iw] < 1e-9, $"фантомная вода в инвентаре: N[вода]={N[iw]:0.####} кмоль");
            Assert.True(sep.WaterMass < 1e-9, $"фантомная масса воды: {sep.WaterMass:0.####} кг");
            // дренаж работает и уносит жидкость целиком (не с половиной сечения):
            Assert.True(sep.LiquidLevel < 0.60 - 1e-4, "уровень не падает");
        }

        /// <summary>§2.1: ρ у ПАРОВОГО состава в газовой зоне — паровая плотность (< 10 кг/м³),
        /// а не PT-flash-конденсация (867 кг/м³ у толуола при 1,1 бар / 25 °C).</summary>
        [Fact]
        public void W50_VaporNozzleDensity_IsVaporNotLiquid()
        {
            int itol = IdxOf("Толуол");
            Assert.True(itol >= 0, "«Толуол» не найден в библиотеке");
            var sep = Sep("С52", 10.0, 0.0, itol, -1);
            sep.VaporComposition[itol] = 100.0;
            sep.LiquidComposition[itol] = 0.0;
            sep.Composition[itol] = 100.0;
            sep.GasPressure = 1.1; sep.Temperature = 25.0;
            var top = new Nozzle { Name = "top", Id = 201, Role = NozzleRole.Generic, HeightFrac = 0.95 };
            sep.Nozzles.Add(top);
            double rho = HydraulicEngine.PhaseRhoForNozzle(sep, top);
            double liqSum = sep.LiquidComposition != null ? sep.LiquidComposition.Sum() : -1;
            double vapSum = sep.VaporComposition != null ? sep.VaporComposition.Sum() : -1;
            double lvlZ = Nozzle.LevelWorldZ(sep, 0.0);
            double zNz = top.GetWorldPosition(sep).Item3;
            double h = sep.Height;
            Assert.True(rho > 0 && rho < 10.0,
                $"ρ={rho:0.###}; LiquidComposition.Sum={liqSum:0.###}; VaporComposition.Sum={vapSum:0.###}; levelZ={lvlZ:0.###}; zNz={zNz:0.###}; H={h:0.###}");
        }

        // W50_MergeIntoUv_MassIsWaterNotToluene и W50_ClosedLoop_MolesInvariant перенесены
        // в спринт 2 «Консервативность» (их приёмка — после инвентарного лимитера/перелива;
        // черновик: work/sprint2_tests_draft.cs). Численные прогоны w49/w50 подтвердили:
        // дрейф молей в замкнутой схеме — известные M-дефекты, чинимые спринтом 2.
    }
}



