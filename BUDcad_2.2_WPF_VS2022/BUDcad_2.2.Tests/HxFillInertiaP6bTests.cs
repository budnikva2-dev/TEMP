
// ==============================================================================
// v58.9.132 (решение владельца): жидкость НЕСЖИМАЕМА. Пространства ТО залиты,
// ёмкость = V·β_жидк (как второе слагаемое у ёмкостных аппаратов), не V/P_gas.
// Реальный аппарат отвечает по давлению практически мгновенно; плавность показания
// обеспечивает релаксация ДАТЧИКА (SensorTauSeconds) — она проверяется SensorRelaxTests
// и по сценарию технолога, здесь не дублируется.
// Тесты guards: (1) формула ёмкости и её привязка к сторонам; (2) САМОЕ СТРАШНОЕ —
// при малой ёмкости dP/dt=ΣQ/C огромен: не должно быть NaN, отрицательного давления,
// перерегулирования выше источника, звона; стационар = потенциал источника − ρgΔz.
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class HxFillInertiaP6bTests
    {
        private static HydraulicSettings SimSettings() => new HydraulicSettings
        {
            MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001,
            SimMode = true, DynamicCapacity = true, PipeInventory = false, AddNoise = false
        };

        private static (List<SceneObject> objs, List<SceneConnection> conns, SceneObject hx, SceneObject src, ArmatureFitting deadValve) BuildDeadEnded()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iw = ComponentLibrary.Items.FindIndex(c => string.Equals((c.Name ?? "").Trim(), "Вода", StringComparison.OrdinalIgnoreCase));
            SceneObject Term(string name, double pBar, float x)
            {
                var t = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = name, X = x, Y = 0, Pressure = pBar, Temperature = 25.0 };
                if (iw >= 0) t.Composition[iw] = 1.0;
                t.EnsureDefaultNozzles();
                return t;
            }
            var src = Term("КРТ-источник", 1.0, 0f);            // старт: весь контур на 1 бар
            var blind = Term("КРТ-тупик", 1.0, 900f);
            var hx = new SceneObject { Kind = ObjectKind.HeatExchanger, Name = "ТО-П6б", X = 450f, Y = 0 };
            hx.EnsureDefaultNozzles();
            // калибровка под решение владельца «1→5 бар за 5-10 с»: сторона C=0.2 м³/бар
            // (численно = объём при P=1), питание d=0.1×60 м (R≈9.7e6) → аналитически ~5 с
            // на проход 1→5 бар; ёмкостной шаг в решателе физический (кламп +5 бар не активен).
            hx.HxTubeVolume = 0.2; hx.HxShellVolume = 0.2; hx.HxTubeSideIsHot = false; // гор. = межтрубное
            var cIn = new SceneConnection { Name = "Питание", FromId = src.Id, ToId = hx.Id, FromPort = "main", ToPort = SceneObject.PortHot1, Diameter = 0.1, Length = 60.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var cOut = new SceneConnection { Name = "Заглушка", FromId = hx.Id, ToId = blind.Id, FromPort = SceneObject.PortHot2, ToPort = "main", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var fv = new ArmatureFitting { Name = "Кран-заглушка", Type = ArmatureType.Gate, Zeta = 0.2, Open = 0.0, ActualOpen = 0.0 }; // закрыт: наполнение в глухой объём
            cOut.Branches.Add(new ArmatureBranch { Id = 1, FromNode = 0, ToNode = 1, Fittings = new List<ArmatureFitting> { fv } });
            return (new List<SceneObject> { src, blind, hx }, new List<SceneConnection> { cIn, cOut }, hx, src, fv);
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

        private static double HotP(HydraulicResult r, SceneObject hx, bool inlet)
        {
            var role = inlet ? NozzleRole.HxHotIn : NozzleRole.HxHotOut;
            return r.Nodes.Where(n => n.ObjId == hx.Id && n.Role == role).Select(n => n.Pressure).FirstOrDefault();
        }

        // Диагностика стационара: Q на всех рёбрах ТО + узловые P + ёмкостные CAPDIAG/кламп-строки.
        private static string DumpRig(HydraulicResult r, List<SceneConnection> conns, SceneObject hx)
        {
            var sb = new System.Text.StringBuilder("\n--- рёбра (Q м³/ч): ");
            foreach (var e in r.Edges)
            {
                bool isHxInternal = e.ConnId < 0 && e.OwnerObjId == hx.Id;
                bool isExternal = conns.Any(c => c.Id == e.ConnId);
                if (!isHxInternal && !isExternal) continue;
                sb.Append($"\n  [{e.ConnName}] id={e.ConnId} Q={e.Q * 3600:0.####} м³/ч, R={e.R:0.##e0}, IsClosed={e.IsClosed}, A={e.NodeAKey} B={e.NodeBKey}, Za={e.Za:0.###}, Zb={e.Zb:0.###}, ρ={e.Density:0.#}");
            }
            sb.Append("\n--- узлы (P бар):");
            foreach (var n in r.Nodes.Where(n => n.ObjId == hx.Id || n.IsBoundary))
                sb.Append($"\n  obj={n.ObjId} {n.Role} key={n.Key} P={n.Pressure:0.######} Isolated={n.Isolated} IsBoundary={n.IsBoundary} BoundaryP={(n.IsBoundary ? n.BoundaryP : double.NaN):0.######}");
            sb.Append($"\n--- статус: Converged={r.Converged}, NodeBalanceOk={r.NodeBalanceOk}, iters={r.Iterations}, scaledRes={r.ScaledResidual:0.##e0}");
            sb.Append("\n--- ёмкостные предупреждения/диагностика:");
            int nc = 0;
            foreach (var w in r.Warnings)
                if (w != null && (w.Contains("CAP") || w.Contains("ЁМКОСТ") || w.Contains("ШАГ P") || w.Contains("кламп") || w.Contains("клампиров")))
                { sb.Append("\n  ").Append(w); if (++nc >= 12) break; }
            if (nc == 0) sb.Append("\n  (нет CAPDIAG/кламп-строк в Warnings)");
            return sb.ToString();
        }

        // ─── 1) Ёмкость = податливость жидкости, НЕ газовый суррогат ───
        [Fact]
        public void P6b_HxCapacity_IsLiquidCompliance_NotGasSurrogate()
        {
            var (objs, conns, hx, src, _) = BuildDeadEnded();
            var state = new SimulationState();
            TickN(objs, conns, state, 1);
            var spec = state.CachedSpec;
            Assert.NotNull(spec);
            var dyn = state.CachedDyn;
            double k = HydraulicEngine.LiquidComplianceM3PerBarPerM3;
            var byRole = new Dictionary<NozzleRole, double>();
            foreach (var nz in hx.Nozzles)
            {
                var ni = spec.KeyIndex[$"{hx.Id}:n{nz.Id}"];
                double cap = dyn != null && dyn.CapacityM3PerBar != null ? dyn.CapacityM3PerBar[ni] : spec.Nodes[ni].CapacityM3PerBar;
                byRole[nz.Role] = cap;
            }
            double expectedTotal = (hx.HxTubeVolume + hx.HxShellVolume) * k;
            double sum = byRole.Sum(kv => kv.Value);
            Assert.True(Math.Abs(sum - expectedTotal) <= 1e-12,
                $"Σ ёмкостей {sum:0.##########} ≠ (Vтр+Vмежтр)·β {expectedTotal:0.##########}");
            // Защита от возврата к суррогату V/P: при V=0.4 суррогат дал бы 0.4, а не 2e-5.
            Assert.True(sum < 1e-3,
                $"ёмкость {sum:0.######} м³/бар похожа на газовый суррогат V/P — жидкость должна быть несжимаемой");
            Assert.True(Math.Abs(byRole[NozzleRole.HxHotIn] - hx.HxShellVolume * k / 2.0) <= 1e-12,
                $"гор. штуцер {byRole[NozzleRole.HxHotIn]:0.##########} ≠ Vмежтр·β/2");
            Assert.True(Math.Abs(byRole[NozzleRole.HxColdIn] - hx.HxTubeVolume * k / 2.0) <= 1e-12,
                $"хол. штуцер {byRole[NozzleRole.HxColdIn]:0.##########} ≠ Vтруб·β/2");
            // пропорциональность объёму стороны
            hx.HxShellVolume = 3.0;
            TickN(objs, conns, state, 1);
            var spec2 = state.CachedSpec; dyn = state.CachedDyn;
            int niH = spec2.KeyIndex[$"{hx.Id}:n{hx.Nozzles.First(n => n.Role == NozzleRole.HxHotIn).Id}"];
            Assert.True(Math.Abs(dyn.CapacityM3PerBar[niH] - 3.0 * k / 2.0) <= 1e-12,
                "смена V_межтр не отразилась на ёмкости горячей стороны");
            // инверсия сторон
            hx.HxTubeSideIsHot = true;
            TickN(objs, conns, state, 1);
            dyn = state.CachedDyn;
            double capH = dyn.CapacityM3PerBar[spec2.KeyIndex[$"{hx.Id}:n{hx.Nozzles.First(n => n.Role == NozzleRole.HxHotIn).Id}"]];
            Assert.True(Math.Abs(capH - hx.HxTubeVolume * k / 2.0) <= 1e-12,
                "HxTubeSideIsHot=true: трубный объём не привязан к горячей стороне");
        }

        // ─── 2) САМОЕ СТРАШНОЕ: малая ёмкость не должна взорвать давление ───
        // При C = V·β член dP/dt = ΣQ/C огромен. Катастрофа — уход выше источника,
        // отрицательное давление, NaN или немонотонный звон. Физика: залитый аппарат
        // отвечает практически мгновенно, стационар = потенциал источника минус ρgΔz.
        [Fact]
        public void P6b_LiquidFullHx_NoBlowUp_AndReachesSourcePotential()
        {
            var (objs, conns, hx, src, _) = BuildDeadEnded();
            var state = new SimulationState();
            var r0 = TickN(objs, conns, state, 6);
            Assert.True(Math.Abs(HotP(r0, hx, true) - 1.0) < 0.2,
                $"прогрев: P гор.вх = {HotP(r0, hx, true):0.###} ≠ ~1.0");

            src.Pressure = 6.0;
            var pr = new List<double>();
            HydraulicResult rEnd = null;
            for (int t = 0; t < 40; t++) { var rr = TickN(objs, conns, state, 1); pr.Add(HotP(rr, hx, true)); rEnd = rr; }
            for (int i = 0; i < pr.Count; i++)
            {
                Assert.False(double.IsNaN(pr[i]) || double.IsInfinity(pr[i]),
                    $"ВЗРЫВ: давление NaN/Inf на тике {i + 1}");
                Assert.True(pr[i] >= 0.0, $"ВЗРЫВ: отрицательное давление {pr[i]:0.###} на тике {i + 1}");
                Assert.True(pr[i] <= 6.0 + 1e-6,
                    $"ВЗРЫВ: давление {pr[i]:0.######} выше источника 6.0 на тике {i + 1} — перерегулирование");
                if (i > 0) Assert.True(pr[i] >= pr[i - 1] - 1e-6,
                    $"звон: немонотонный рост {pr[i - 1]:0.####} → {pr[i]:0.####} на тике {i + 1}");
            }
            // Несжимаемая жидкость: отклик быстрый, а не растянутый. Плавность — на датчике.
            int cross = pr.FindIndex(p => p >= 5.0);
            Assert.True(cross >= 0 && cross <= 3,
                $"залитый аппарат не вышел на потенциал за 4 тика (cross={cross}) — ёмкость всё ещё газовая");
            var eSupF = rEnd.Edges.First(e => e.ConnId == conns[0].Id);
            double rhoSupF = eSupF.Density > 1.0 ? eSupF.Density : 1000.0;
            var srcObj = objs.First(o => o.Name == "КРТ-источник");
            double zSrc = srcObj.Nozzles[0].GetWorldPosition(srcObj).Item3;
            double zHot = hx.Nozzles.First(n => n.Role == NozzleRole.HxHotIn).GetWorldPosition(hx).Item3;
            double hydroDrop = rhoSupF * 9.81 * (zHot - zSrc) / 1e5;
            Assert.True(Math.Abs(pr[pr.Count - 1] - (6.0 - hydroDrop)) <= 1e-4,
                $"стационар {pr[pr.Count - 1]:0.######} ≠ 6.0 − ρgΔz ({6.0 - hydroDrop:0.######}).{Environment.NewLine}{DumpRig(rEnd, conns, hx)}");

            // Опорожнение: та же защита от взрыва вниз и тот же точный стационар.
            src.Pressure = 1.0;
            var dr = new List<double>();
            HydraulicResult rDrainEnd = null;
            for (int t = 0; t < 40; t++) { var rr = TickN(objs, conns, state, 1); dr.Add(HotP(rr, hx, true)); rDrainEnd = rr; }
            for (int i = 0; i < dr.Count; i++)
            {
                Assert.False(double.IsNaN(dr[i]) || double.IsInfinity(dr[i]), $"ВЗРЫВ при опорожнении: NaN/Inf на тике {i + 1}");
                Assert.True(dr[i] >= 0.0, $"ВЗРЫВ при опорожнении: отрицательное давление {dr[i]:0.###}");
                if (i > 0) Assert.True(dr[i] <= dr[i - 1] + 1e-6, $"звон при опорожнении на тике {i + 1}");
            }
            int crossDn = dr.FindIndex(p => p <= 2.0);
            Assert.True(crossDn >= 0 && crossDn <= 3, $"опорожнение не быстрое (cross={crossDn})");
            Assert.True(Math.Abs(dr[dr.Count - 1] - (1.0 - hydroDrop)) <= 1e-4,
                $"стационар опорожнения {dr[dr.Count - 1]:0.######} ≠ 1.0 − ρgΔz ({1.0 - hydroDrop:0.######}).{Environment.NewLine}{DumpRig(rDrainEnd, conns, hx)}");
        }
    }
}

