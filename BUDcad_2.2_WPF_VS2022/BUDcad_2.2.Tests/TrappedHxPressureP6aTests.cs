
// ==============================================================================
// ПРАВКА 90 (П6а, решение владельца): защемлённое давление сторон ТО.
// Закрытые краны рвут граф → сторона ТО изолирована; вместо константы 1.0 она
// держит защемлённое значение (среднее P по штуцерам стороны последнего живого
// тика) бесконечно, без утечек. Пометка «защемлено» — в выноске (UI-слой).
// При открытии кранов сторона снова решается, накопитель перезаписывается.
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class TrappedHxPressureP6aTests
    {
        private static HydraulicSettings SimSettings() => new HydraulicSettings
        {
            MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001,
            SimMode = true, DynamicCapacity = true, PipeInventory = false, AddNoise = false
        };

        private static (List<SceneObject> objs, List<SceneConnection> conns, SceneObject hx, Dictionary<string, ArmatureFitting> valves) Build()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iw = ComponentLibrary.Items.FindIndex(c => string.Equals((c.Name ?? "").Trim(), "Вода", StringComparison.OrdinalIgnoreCase));
            SceneObject Term(string name, double pBar, float x)
            {
                var t = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = name, X = x, Y = 0, Pressure = pBar, Temperature = 40.0 };
                if (iw >= 0) t.Composition[iw] = 1.0;
                t.EnsureDefaultNozzles();
                return t;
            }
            var hSrc = Term("КРТ-гор-пит", 8.0, 0f);
            var hSnk = Term("КРТ-гор-сток", 2.0, 900f);
            var cSrc = Term("КРТ-хол-пит", 7.0, 100f);
            var cSnk = Term("КРТ-хол-сток", 3.0, 800f);
            var hx = new SceneObject { Kind = ObjectKind.HeatExchanger, Name = "ТО-П6а", X = 450f, Y = 0 };
            hx.EnsureDefaultNozzles();
            var valves = new Dictionary<string, ArmatureFitting>();
            SceneConnection Pipe(string name, SceneObject a, string pa, SceneObject b, string pb)
            {
                var c = new SceneConnection { Name = name, FromId = a.Id, ToId = b.Id, FromPort = pa, ToPort = pb, Diameter = 0.1, Length = 5.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
                var f = new ArmatureFitting { Name = "Кран-" + name, Type = ArmatureType.Gate, Zeta = 0.2, Open = 1.0, ActualOpen = 1.0 };
                valves[name] = f;
                c.Branches.Add(new ArmatureBranch { Id = 1, FromNode = 0, ToNode = 1, Fittings = new List<ArmatureFitting> { f } });
                return c;
            }
            var conns = new List<SceneConnection>
            {
                Pipe("Г1-гор-вх", hSrc, "main", hx, SceneObject.PortHot1),
                Pipe("Г2-гор-вых", hx, SceneObject.PortHot2, hSnk, "main"),
                Pipe("Х1-хол-вх", cSrc, "main", hx, SceneObject.PortCold1),
                Pipe("Х2-хол-вых", hx, SceneObject.PortCold2, cSnk, "main"),
            };
            return (new List<SceneObject> { hSrc, hSnk, cSrc, cSnk, hx }, conns, hx, valves);
        }

        private static HydraulicResult TickN(List<SceneObject> objs, List<SceneConnection> conns, SimulationState state, int n)
        {
            HydraulicResult r = null;
            for (int t = 1; t <= n; t++)
            {
                r = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
                Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
            }
            return r;
        }

        private static (double pHot, double pCold) SidePs(HydraulicResult r, SceneObject hx)
        {
            var hot = r.Nodes.Where(n => n.ObjId == hx.Id && (n.Role == NozzleRole.HxHotIn || n.Role == NozzleRole.HxHotOut) && !double.IsNaN(n.Pressure)).ToList();
            var cold = r.Nodes.Where(n => n.ObjId == hx.Id && (n.Role == NozzleRole.HxColdIn || n.Role == NozzleRole.HxColdOut) && !double.IsNaN(n.Pressure)).ToList();
            return (hot.Count > 0 ? hot.Average(n => n.Pressure) : double.NaN,
                    cold.Count > 0 ? cold.Average(n => n.Pressure) : double.NaN);
        }

        [Fact]
        public void P6a_IsolatedHxSide_KeepsTrappedPressure_AndResetsOnOpen()
        {
            var (objs, conns, hx, valves) = Build();
            var state = new SimulationState();

            // 1) Живой режим: стороны решаются, защемлённое значение налицо в накопителе (не 1.0).
            var rLive = TickN(objs, conns, state, 10);
            foreach (var n in rLive.Nodes.Where(n => n.ObjId == hx.Id))
                Assert.True(!n.Isolated, $"до закрытия кранов узел {n.Role} не должен быть изолирован");
            var (pHotLive, pColdLive) = SidePs(rLive, hx);
            Assert.True(pHotLive > 2.0 && pHotLive < 8.0, $"среднее гор. стороны вне физичного диапазона: {pHotLive:0.###}");
            Assert.True(pColdLive > 3.0 && pColdLive < 7.0, $"среднее хол. стороны вне физичного диапазона: {pColdLive:0.###}");
            Assert.True(state.HxTrappedP.TryGetValue(hx.Id, out var trap) && trap.Length == 2, "накопитель HxTrappedP не заполнился в живом режиме");
            Assert.Equal(pHotLive, trap[0], 6);
            Assert.Equal(pColdLive, trap[1], 6);
            double trappedHot = trap[0], trappedCold = trap[1];

            // 2) Все краны закрыты: стороны изолированы, держат защемлённое значение, не 1.0.
            foreach (var f in valves.Values) { f.Open = 0.0; f.ActualOpen = 0.0; }
            var rIso = TickN(objs, conns, state, 10);
            var hxNodes = rIso.Nodes.Where(n => n.ObjId == hx.Id).ToList();
            Assert.Equal(4, hxNodes.Count);
            Assert.All(hxNodes, n => Assert.True(n.Isolated, $"после закрытия кранов узел {n.Role} должен быть изолирован"));
            foreach (var n in hxNodes)
            {
                bool cold = n.Role == NozzleRole.HxColdIn || n.Role == NozzleRole.HxColdOut;
                double expect = cold ? trappedCold : trappedHot;
                Assert.True(Math.Abs(n.Pressure - 1.0) > 0.5, $"изоляция вернула константу 1.0 (узел {n.Role}) — защемление не прочиталось");
                Assert.Equal(expect, n.Pressure, 6);
            }

            // 3) Держит бесконечно (без утечек): ещё 100 тиков — значения не уплыли.
            var rHold = TickN(objs, conns, state, 100);
            foreach (var n in rHold.Nodes.Where(n => n.ObjId == hx.Id))
            {
                bool cold = n.Role == NozzleRole.HxColdIn || n.Role == NozzleRole.HxColdOut;
                Assert.Equal(cold ? trappedCold : trappedHot, n.Pressure, 6);
            }

            // 4) Открытие кранов ГОРЯЧЕЙ стороны: пометка уходит (не изолирован), сторона решается;
            //    холодная остаётся защемлённой (раздельно по сторонам).
            valves["Г1-гор-вх"].Open = 1.0; valves["Г1-гор-вх"].ActualOpen = 1.0;
            valves["Г2-гор-вых"].Open = 1.0; valves["Г2-гор-вых"].ActualOpen = 1.0;
            var rOpen = TickN(objs, conns, state, 10);
            foreach (var n in rOpen.Nodes.Where(n => n.ObjId == hx.Id && (n.Role == NozzleRole.HxHotIn || n.Role == NozzleRole.HxHotOut)))
                Assert.True(!n.Isolated, $"после открытия кранов узел {n.Role} остался изолирован");
            foreach (var n in rOpen.Nodes.Where(n => n.ObjId == hx.Id && (n.Role == NozzleRole.HxColdIn || n.Role == NozzleRole.HxColdOut)))
            {
                Assert.True(n.Isolated, $"холодная сторона под закрытыми кранами должна оставаться изолирована (узел {n.Role})");
                Assert.Equal(trappedCold, n.Pressure, 6);
            }
            // Накопитель ГОР. стороны снова живёт: равен текущему среднему по решённой стороне
            // (не заморожен на trapped). Стационар после открытия может совпасть с прежним —
            // поэтому сверяем с фактическим средним, а не с «!= trappedHot».
            var (pHotOpen, _) = SidePs(rOpen, hx);
            Assert.True(Math.Abs(state.HxTrappedP[hx.Id][0] - pHotOpen) <= 1e-6,
                $"гор. накопитель не обновляется за живым узлом: trap={state.HxTrappedP[hx.Id][0]:0.######} vs live={pHotOpen:0.######}");
            // Холодная сторона под закрытыми кранами заморожена на trappedCold.
            Assert.True(Math.Abs(state.HxTrappedP[hx.Id][1] - trappedCold) <= 1e-9,
                $"хол. накопитель не заморожен под закрытыми кранами: trap={state.HxTrappedP[hx.Id][1]:0.######} vs trapped={trappedCold:0.######}");

            // Сброс при открытии (смысл решения): гор. сторона открыта → меняем границу,
            // накопитель обязан уйти от trappedHot к новому стационару.
            objs.First(o => o.Name == "КРТ-гор-пит").Pressure = 14.0;
            var rPert = TickN(objs, conns, state, 30);
            Assert.True(Math.Abs(state.HxTrappedP[hx.Id][0] - trappedHot) > 0.5,
                $"гор. накопитель не обновляется после открытия кранов (защемление не сбрасывается): trap={state.HxTrappedP[hx.Id][0]:0.######}, trapped={trappedHot:0.######}");
            Assert.True(Math.Abs(state.HxTrappedP[hx.Id][1] - trappedCold) <= 1e-9,
                "хол. накопитель сдвинулся, хотя краны хол. стороны закрыты");
        }
    }
}

