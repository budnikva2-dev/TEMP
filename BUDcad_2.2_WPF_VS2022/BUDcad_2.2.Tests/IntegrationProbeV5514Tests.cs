

// Эталон п.42 (СЛОЖНАЯ): физика эжектора — коэффициент эжекции K = q_пас/q_акт,
// физика сопла (v, ΔP_сопла), монотонность по K, регрессия v55.13 (K=1 — без лимита).
// Сцены — в конфигурации эталона v55.13 (сходится физично); срыв/подавленная —
// по факту решателя (жёсткий ОК при dNet ≤ 0 — известное поведение п.24/v34).
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class IntegrationProbeV5514Tests
    {
        private static int IdxOf(string name)
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            return ComponentLibrary.Items.FindIndex(c => string.Equals((c.Name ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase));
        }

        private static Nozzle Nz(string name, double hFrac, double d = 0.1)
        {
            return new Nozzle(name, NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = hFrac, Diameter = d };
        }

        // Сцена эталона v55.13 (сходится физично): активный 5 бар, всас и сток по 1.0 бар.
        private static (List<SceneObject> objs, List<SceneConnection> conns, SceneObject ej) Scene(double qNom, double dpSuction, double kEj)
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iW = IdxOf("Вода");
            var source = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Мотив(Вода)", X = 0, Y = 0, Pressure = 5.0, Temperature = 25.0 };
            source.Composition[iW] = 1.0; source.EnsureDefaultNozzles();
            var sucT = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Всас", X = 200, Y = 0, Pressure = 1.0, Temperature = 25.0 };
            sucT.Composition[iW] = 1.0; sucT.EnsureDefaultNozzles();
            var sink = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Сток", X = 900, Y = 0, Pressure = 1.0, Temperature = 25.0 };
            sink.Composition[iW] = 1.0; sink.EnsureDefaultNozzles();
            var ej = new SceneObject { Kind = ObjectKind.Ejector, Name = "Эж-П42", X = 450, Y = 0, PumpMaxFlow = qNom, EjectorSuctionDpBar = dpSuction, EjectorEntrainmentRatio = kEj, EjectorJetNozzleD = 0.05 };
            ej.Nozzles.Add(Nz("act", 0.5, 0.1));
            ej.Nozzles.Add(Nz("suc", 0.5, 0.1));
            ej.Nozzles.Add(Nz("out", 0.5, 0.1));
            var cAct = new SceneConnection { Name = "Мотивная", FromId = source.Id, ToId = ej.Id, FromPort = "main", ToPort = "act", Diameter = 0.05, Length = 5.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var cSuc = new SceneConnection { Name = "Всасная", FromId = sucT.Id, ToId = ej.Id, FromPort = "main", ToPort = "suc", Diameter = 0.1, Length = 5.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var cOut = new SceneConnection { Name = "Выход", FromId = ej.Id, ToId = sink.Id, FromPort = "out", ToPort = "main", Diameter = 0.3, Length = 5.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            return (new List<SceneObject> { source, sucT, sink, ej }, new List<SceneConnection> { cAct, cSuc, cOut }, ej);
        }

        private static HydraulicSettings SimSettings()
        {
            return new HydraulicSettings { MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001, SimMode = true, DynamicCapacity = true, PipeInventory = false, AddNoise = false };
        }

        private static (double qAct, double qSuc, HydraulicResult res, SceneObject ej) Run(double qNom, double dpSuction, double kEj)
        {
            var (objs, conns, ej) = Scene(qNom, dpSuction, kEj);
            var state = new SimulationState();
            HydraulicResult r = null;
            for (int t = 1; t <= 4; t++)
            {
                r = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
                Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
            }
            double qAct = r.Edges.Where(e => e.ConnId == conns[0].Id).Select(e => e.Q).FirstOrDefault();
            double qSuc = r.Edges.Where(e => e.ConnId == conns[1].Id).Select(e => e.Q).FirstOrDefault();
            return (qAct, qSuc, r, ej);
        }

        // ---- п.42: физика сопла — v = q/A, ΔP = ρ·v²/(2·0.98²) — точный якорь ----
        [Fact]
        public void Ejector_NozzleDp_Formula()
        {
            double q = Math.PI / 4.0 * 0.0025 * 10.0; // v = 10 м/с точно при D = 0.05
            double dp = HydraulicEngine.EjectorNozzleDpPa(q, 0.05, 1000.0);
            Assert.Equal(1000.0 * 100.0 / (2.0 * 0.98 * 0.98), dp, 8);
            // масштабирование: квадратичный по расходу, линейный по плотности
            Assert.Equal(4.0, HydraulicEngine.EjectorNozzleDpPa(2 * q, 0.05, 1000.0) / dp, 9);
            Assert.Equal(2.0, HydraulicEngine.EjectorNozzleDpPa(q, 0.05, 2000.0) / dp, 9);
            // Дефолты полей v55.14 (K=1 — старые проекты не ограничиваются)
            var ej0 = new SceneObject { Kind = ObjectKind.Ejector };
            // v58.9.128 (В11, решение владельца): дефолт K изменён 1.0 -> 0.2.
            // Пин обновлён вслед за спецификацией, не подогнан под результат.
            Assert.Equal(0.2, ej0.EjectorEntrainmentRatio, 9);
            Assert.Equal(0.2, ej0.EjectorJetNozzleD, 9);
        }

        // ---- п.42: кламп K·q_акт активно работает при эжектирующем всасе ----
        [Fact]
        public void Ejector_Entrainment_ClampsSuction()
        {
            // Сцена v55.13 (сходится физично): dpNet < 0 — эжекция тянет; K = 0.2 режет до 0.2·q_акт
            var (qAct1, qSuc1, res1, _) = Run(50.0, 0.3, 0.2);
            Assert.True(res1.Converged, "сцена с K=0.2 не сошлась");
            double kAct1 = Math.Abs(qAct1);
            Assert.True(kAct1 > 1e-4, "активная струя не течёт");
            Assert.True(qSuc1 > 1e-9, $"эжекция не втягивает: q_suc={qSuc1 * 3600:0.####} м³/ч");
            Assert.True(Math.Abs(qSuc1) <= 1.08 * 0.2 * kAct1,
                $"лимит эжекции не держит: q_suc={qSuc1 * 3600:0.####} м³/ч > K·q_акт={0.2 * kAct1 * 3600:0.####} м³/ч");
            Assert.True(Math.Abs(qSuc1) >= 0.8 * 0.2 * kAct1,
                $"кламп пережимает: q_suc={qSuc1 * 3600:0.####} м³/ч << K·q_акт={0.2 * kAct1 * 3600:0.####} м³/ч");
        }

        // ---- п.42: монотонность по K ----
        [Fact]
        public void Ejector_Entrainment_MonotonicInK()
        {
            var (_, qSuc10, r10, _) = Run(50.0, 0.3, 0.1);
            var (_, qSuc40, r40, _) = Run(50.0, 0.3, 0.4);
            Assert.True(r10.Converged && r40.Converged, "сцены монотонности не сошлись");
            Assert.True(qSuc40 > qSuc10 * 2.5,
                $"K=0.4 не поднимает всас: {qSuc40 * 3600:0.####} против K=0.1 {qSuc10 * 3600:0.####}");
        }

        // ---- п.42: регрессия — K=1 (дефолт) не ограничивает всас (семантика v55.13) ----
        [Fact]
        public void Ejector_Entrainment_K1_Unclamped()
        {
            var (qAct5, qSuc5, res5, _) = Run(50.0, 0.3, 1.0);
            Assert.True(res5.Converged, "сцена K=1 не сошлась");
            // При K=1 лимит = q_акт (в 3 раза больше фактического всаса) — не активен:
            // всас совпадает со свободным (v55.13-эталон Ejector_SuctionDp_ScalesWithJet зелёный)
            Assert.True(qSuc5 > 0.9 * Math.Abs(qAct5) / 3.0,
                $"K=1 зажимает всас: q_suc={qSuc5 * 3600:0.####} < ожидаемого свободного {qAct5 * 3600 / 3.0:0.#} м³/ч");
        }

        // ---- п.42/п.24: подавленная эжекция (f < 0.05) — кламп не активен, всас ≈ 0 ----
        [Fact]
        public void Ejector_Entrainment_SuppressedJetNoSuction()
        {
            // Точная сцена v55.13-прогона 2 (сходилась): sucP = sinkP = 1.0, q_ном в 1000 раз больше
            var (_, qSucAct, _, _) = Run(50.0, 0.3, 1.0);
            var (_, qSucSup, resSup, _) = Run(50000.0, 0.3, 1.0);
            Assert.True(Math.Abs(qSucSup) <= 0.05 * Math.Abs(qSucAct),
                $"подавленная эжекция втягивает: q_suc={qSucSup * 3600:0.####} м³/ч ≥ 5 % эжектируемого {qSucAct * 3600:0.####} м³/ч");
        }

        // ---- п.42/п.24: срыв эжекции при противодавлении выше ΔP всаса ----
        [Fact]
        public void Ejector_Entrainment_BreakdownAtHighBackpressure()
        {
            // Противодавление 2.5 бар > P всаса 1.0 + ΔP всаса 0.3 — dNet ≤ 0: жёсткий ОК (v34):
            // всас падает в десятки раз против эжектирующего режима (семантика v55.13: qSuc2 < 5 %).
            // Строгое «= 0» не требуем: при несходимости жёсткой зоны решатель даёт шум порядка 0.1 м³/ч.
            // «Обратный поток легален» из описания п.24 кодом НЕ поддерживается (IsPump → 0 при
            // dNet ≤ 0) — зафиксировано как несостыковка описания, решение владельца.
            var (_, qSucBase, _, _) = Run(50.0, 0.3, 1.0);
            var (objs, conns, ej) = Scene(50.0, 0.3, 1.0);
            objs.First(o => o.Name == "Сток").Pressure = 2.5;
            var state = new SimulationState();
            HydraulicResult r = null;
            for (int t = 1; t <= 4; t++)
                r = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
            double qBr = r.Edges.Where(e => e.ConnId == conns[1].Id).Select(e => e.Q).FirstOrDefault();
            Assert.True(Math.Abs(qBr) <= 0.05 * Math.Abs(qSucBase),
                $"срыв эжекции не отработал: q_suc={qBr * 3600:0.####} м³/ч ≥ 5 % эжектируемого {qSucBase * 3600:0.####} м³/ч");
        }
    }
}



