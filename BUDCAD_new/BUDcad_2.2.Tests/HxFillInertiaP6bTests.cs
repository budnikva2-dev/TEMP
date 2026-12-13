// ==============================================================================
// ПРАВКА 90 (П6б, решение владельца): инерция наполнения ТО — ФИЗИЧЕСКАЯ, от объёмов
// пространств (HxTubeVolume/HxShellVolume), привязка hot↔tube/shell явная (HxTubeSideIsHot).
// 1) Инвариант: Σ ёмкостей по штуцерам ТО = (V_тр + V_межтр)/P_gas; доля стороны ∝ её объёму;
//    HxTubeSideIsHot меняет стороны местами.
// 2) Наполнение 1→5 бар — за секунды (не за тик): крутой фронт не мгновенный,
//    стационар достигается примерно за 5-10 тиков при dt=1 c (геометрия калибрована).
// 3) Опорожнение — симметрично растянуто.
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

        // ─── 1) Инвариант ёмкости ───
        [Fact]
        public void P6b_HxCapacityInvariant_ProportionalToSideVolumes()
        {
            var (objs, conns, hx, src, _) = BuildDeadEnded();
            var state = new SimulationState();
            TickN(objs, conns, state, 1);
            var spec = state.CachedSpec;
            Assert.NotNull(spec);
            var dyn = state.CachedDyn;
            var byRole = new Dictionary<NozzleRole, double>();
            foreach (var nz in hx.Nozzles)
            {
                var ni = spec.KeyIndex[$"{hx.Id}:n{nz.Id}"];
                double cap = dyn != null && dyn.CapacityM3PerBar != null ? dyn.CapacityM3PerBar[ni] : spec.Nodes[ni].CapacityM3PerBar;
                byRole[nz.Role] = cap;
            }
            // P_gas = GasPressure ТО = 1.0 (подушка ТО не обслуживается) → C численно = объём.
            double expectedTotal = hx.HxTubeVolume + hx.HxShellVolume; // при p=1
            double sum = byRole.Sum(kv => kv.Value);
            Assert.True(Math.Abs(sum - expectedTotal) <= 1e-9, $"Σ ёмкостей по штуцерам {sum:0.######} ≠ (Vтр+Vмежтр)/P {expectedTotal:0.######}");
            // гор. сторона = межтрубное (HxTubeSideIsHot=false), 2 штуцера → V_межтр/2 на штуцер
            double perHot = hx.HxShellVolume / 2.0, perCold = hx.HxTubeVolume / 2.0;
            Assert.True(Math.Abs(byRole[NozzleRole.HxHotIn] - perHot) <= 1e-9, $"гор. штуцер: {byRole[NozzleRole.HxHotIn]:0.######} ≠ {perHot:0.######}");
            Assert.True(Math.Abs(byRole[NozzleRole.HxColdIn] - perCold) <= 1e-9, $"хол. штуцер: {byRole[NozzleRole.HxColdIn]:0.######} ≠ {perCold:0.######}");
            // доля стороны пропорциональна объёму: меняем только межтрубный объём
            hx.HxShellVolume = 3.0;
            TickN(objs, conns, state, 1);
            dyn = state.CachedDyn;
            var spec2 = state.CachedSpec;
            var niH = spec2.KeyIndex[$"{hx.Id}:n{hx.Nozzles.First(n => n.Role == NozzleRole.HxHotIn).Id}"];
            double capH = dyn.CapacityM3PerBar[niH];
            Assert.True(Math.Abs(capH - 3.0 / 2.0) <= 1e-9, $"после смены V_межтр=3.0 гор. штуцер {capH:0.######} ≠ 1.5");
            // инверсия сторон: HxTubeSideIsHot=true → гор. сторона получает ТРУБНЫЙ объём (hx.HxTubeVolume)
            hx.HxTubeSideIsHot = true;
            TickN(objs, conns, state, 1);
            dyn = state.CachedDyn;
            capH = dyn.CapacityM3PerBar[spec2.KeyIndex[$"{hx.Id}:n{hx.Nozzles.First(n => n.Role == NozzleRole.HxHotIn).Id}"]];
            Assert.True(Math.Abs(capH - hx.HxTubeVolume / 2.0) <= 1e-9, $"HxTubeSideIsHot=true: гор. штуцер {capH:0.######} ≠ {hx.HxTubeVolume / 2.0:0.######} (трубный объём не привязан к горячей стороне)");
        }

        // ─── 2/3) Наполнение и опорожнение — растянуты во времени ───
        [Fact]
        public void P6b_FillAndDrain_AreGradualNotInstant()
        {
            var (objs, conns, hx, src, _) = BuildDeadEnded();
            var state = new SimulationState();
            // прогрев на 1 баре: обе гор. точки ≈ 1.0
            var r0 = TickN(objs, conns, state, 6);
            Assert.True(Math.Abs(HotP(r0, hx, true) - 1.0) < 0.2, $"прогрев: P гор.вх = {HotP(r0, hx, true):0.###} ≠ ~1.0");

            // наполнение: источник 6 бар. Первый тик — НЕ мгновенное 6 (физическая инерция).
            src.Pressure = 6.0;
            var r1 = TickN(objs, conns, state, 1);
            double p1 = HotP(r1, hx, true);
            Assert.True(p1 > 1.05, $"давление не растёт: P(1с)={p1:0.###}");
            Assert.True(p1 < 3.5, $"наполнение почти мгновенное: P(1с)={p1:0.###} — ёмкость ТО не работает");
            // рост монотонный и тянется секунды: crossing 5 бар не раньше 2-й секунды
            var pr = new List<double> { p1 };
            HydraulicResult rEnd = r1;
            for (int t = 0; t < 39; t++) { var rr = TickN(objs, conns, state, 1); pr.Add(HotP(rr, hx, true)); rEnd = rr; }
            for (int i = 1; i < pr.Count; i++)
                Assert.True(pr[i] >= pr[i - 1] - 1e-6, $"немонотонный рост давления на шаге {i}: {pr[i - 1]:0.####} → {pr[i]:0.####}");
            int cross = pr.FindIndex(p => p >= 5.0);
            Assert.True(cross >= 1, $"порог 5 бар пройден мгновенно (тик {cross}) — инерции нет");
            Assert.True(cross <= 25, $"наполнение 1→5 бар слишком медленное: {cross + 1} с (ожидание единицы-десятки секунд)");
            // Стационар ёмкостного узла без расхода = ГИДРАВЛИЧЕСКИЙ ПОТЕНЦИАЛ источника:
            // P_узла = P_КРТ − ρ·g·(Zб−Zа)/1e5 (штуцер ТО выше кромки КРТ на Δz). Проверка точная,
            // порог не «приближённый»: ΔP=0 на ребре ⇒ dpNet=0 ⇒ P_ист − P_узла = ровно ρgΔz.
            var eSupF = rEnd.Edges.First(e => e.ConnId == conns[0].Id);
            double rhoSupF = eSupF.Density > 1.0 ? eSupF.Density : 1000.0;
            var srcObj = objs.First(o => o.Name == "КРТ-источник");
            double zSrc90 = srcObj.Nozzles[0].GetWorldPosition(srcObj).Item3;
            double zHot90 = hx.Nozzles.First(n => n.Role == NozzleRole.HxHotIn).GetWorldPosition(hx).Item3;
            double hydroDrop = rhoSupF * 9.81 * (zHot90 - zSrc90) / 1e5;
            Assert.True(Math.Abs(pr[pr.Count - 1] - (6.0 - hydroDrop)) <= 1e-4,
                $"стационар {pr[pr.Count - 1]:0.######} ≠ 6.0 − ρgΔz ({6.0 - hydroDrop:0.######}; Δz={(zHot90 - zSrc90):0.###} м, ρ={rhoSupF:0.#}).{Environment.NewLine}{DumpRig(rEnd, conns, hx)}");

            // опорожнение: источник обратно 1 бар — тоже растянуто, не скачок
            src.Pressure = 1.0;
            var rd1 = TickN(objs, conns, state, 1);
            double pd1 = HotP(rd1, hx, true);
            Assert.True(pd1 > 3.0, $"опорожнение мгновенное: P(1с после сброса)={pd1:0.###}");
            var dr = new List<double> { pd1 };
            HydraulicResult rDrainEnd = rd1;
            for (int t = 0; t < 39; t++) { var rr = TickN(objs, conns, state, 1); dr.Add(HotP(rr, hx, true)); rDrainEnd = rr; }
            int crossDn = dr.FindIndex(p => p <= 2.0);
            Assert.True(crossDn >= 1, $"сброс ниже 2 бар мгновенный (тик {crossDn}) — инерции нет");
            Assert.True(crossDn <= 35, $"опорожнение слишком медленное: {crossDn + 1} с");
            // стационар опорожнения без расхода = потенциал источника (1.0 бар) минус тот же ρgΔz.
            Assert.True(Math.Abs(dr[dr.Count - 1] - (1.0 - hydroDrop)) <= 1e-4,
                $"стационар опорожнения {dr[dr.Count - 1]:0.######} ≠ 1.0 − ρgΔz ({1.0 - hydroDrop:0.######}).{Environment.NewLine}{DumpRig(rDrainEnd, conns, hx)}");
        }
    }
}
