

// Эталон п.24 (долг v52): контроль ΔP всаса эжектора + расчёт струи.
// Эталон п.84 (лог Димы 18/19): ANOM-триггер длительной несходимости.
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class IntegrationProbeV5513Tests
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

        // Сцена эжектора: активный поток из терминала-«сопла», всас из терминала низкого давления, выход в сток.
        private static (List<SceneObject> objs, List<SceneConnection> conns, SceneObject ej) Scene(double qNom, double dpSuction)
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iW = IdxOf("Вода");
            var source = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Мотив(Вода)", X = 0, Y = 0, Pressure = 5.0, Temperature = 25.0 };
            source.Composition[iW] = 1.0; source.EnsureDefaultNozzles();
            var sucT = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Всас", X = 200, Y = 0, Pressure = 1.0, Temperature = 25.0 };
            sucT.Composition[iW] = 1.0; sucT.EnsureDefaultNozzles();
            var sink = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Сток", X = 900, Y = 0, Pressure = 1.0, Temperature = 25.0 };
            sink.Composition[iW] = 1.0; sink.EnsureDefaultNozzles();
            var ej = new SceneObject { Kind = ObjectKind.Ejector, Name = "Эж-П24", X = 450, Y = 0, PumpMaxFlow = qNom, EjectorSuctionDpBar = dpSuction };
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

        private static (double qAct, double qSuc, HydraulicResult res) Run(double qNom, double dpSuction)
        {
            var (objs, conns, ej) = Scene(qNom, dpSuction);
            var state = new SimulationState();
            HydraulicResult r = null;
            for (int t = 1; t <= 3; t++)
            {
                r = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
                Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
            }
            double qAct = r.Edges.Where(e => e.ConnId == conns[0].Id).Select(e => e.Q).FirstOrDefault();
            double qSuc = r.Edges.Where(e => e.ConnId == conns[1].Id).Select(e => e.Q).FirstOrDefault();
            return (Math.Abs(qAct), qSuc, r);
        }

        // ---- п.24: эжекция работает при струе, контроль ΔP всаса квадратичен по струе ----
        [Fact]
        public void Ejector_SuctionDp_ScalesWithJet()
        {
            // Номинал эжектируемого расхода МЕНЬШЕ фактического активного потока → f клампится к 1
            // → полный подъём ΔP всаса: всас ВТЯГИВАЕТ (q_suc > 0)
            var (qAct1, qSuc1, _) = Run(50.0, 0.3);
            Assert.True(qAct1 > 1e-4, $"активная струя не течёт: q={qAct1:0.###} м³/с");
            Assert.True(qSuc1 > 0.001, $"всас не втягивает: q={qSuc1:0.####} м³/с");
            // Номинал ЗАВЫШЕН в 1000 раз → f=(q_act/q_ном)² ≈ 0 → эжекция подавлена:
            // suc-ребро — обычная труба, пассивный перепад (всас 1.0 < P_out) гонит поток НАЗАД (q_suc < 0)
            var (qAct2, qSuc2, _) = Run(50000.0, 0.3);
            Assert.True(qAct2 > 1e-4, "активная струя исчезла в прогоне 2");
            Assert.True(qSuc2 < 0.05 * Math.Max(1e-12, qSuc1),
                $"контроль ΔP всаса не работает: при подавленной струе q_suc={qSuc2:0.####} не ниже эжектируемого {qSuc1:0.####}");
        }

        // ---- п.24: расчёт струи — скорость = q/A ----
        [Fact]
        public void Ejector_JetVelocityFormula()
        {
            double v1 = HydraulicEngine.EjectorJetVelocity(0.01, 0.1); // A = 7.854e-3 → v ≈ 1.273
            Assert.Equal(0.01 / (Math.PI * 0.25 * 0.01), v1, 9);
            double v2 = HydraulicEngine.EjectorJetVelocity(-0.5, 0.2); // модуль расхода
            Assert.Equal(0.5 / (Math.PI * 0.25 * 0.04), v2, 9);
            Assert.Equal(0.0, HydraulicEngine.EjectorJetVelocity(0.0, 0.2), 12);
        }

        // ---- п.84: ANOM-триггер длительной несходимости ----
        [Fact]
        public void ANOM_ConvergenceStreak_TriggersAlarm()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            SessionLog.SimulationStart(new List<SceneObject>(), new List<SceneConnection>(), null, 1.0);
            int anomBefore = SessionLog.AnomTotalForTests;
            int alarmBefore = SessionLog.ConvergenceAlarmCountForTests;
            var r = new HydraulicResult { Converged = false };
            for (int t = 1; t <= 65; t++)
                SessionLog.OnTick(r, t * 1.0);
            // После смены сходимости на несходимость — аномалия; тревога каждые 30 тиков: 30 и 60
            Assert.True(SessionLog.NotConvergedStreakForTests >= 60, $"стрик не накопился: {SessionLog.NotConvergedStreakForTests}");
            Assert.True(SessionLog.ConvergenceAlarmCountForTests - alarmBefore >= 2, $"ANOM-триггер не сработал: тревог {SessionLog.ConvergenceAlarmCountForTests - alarmBefore}");
            Assert.True(SessionLog.AnomTotalForTests - anomBefore >= 8, $"ANOM-счётчик не растёт при несходимости: +{SessionLog.AnomTotalForTests - anomBefore}");
            // Возврат сходимости — стрик обнуляется
            var ok = new HydraulicResult { Converged = true };
            SessionLog.OnTick(ok, 66.0);
            Assert.Equal(0, SessionLog.NotConvergedStreakForTests);
        }
    }
}



