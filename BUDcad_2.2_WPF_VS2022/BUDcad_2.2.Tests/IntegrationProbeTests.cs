

﻿// ==============================================================================
// BUDcad 2.2.Tests — IntegrationProbeTests.cs (v42)
// Интеграционные эталоны через ПОЛНЫЙ HydraulicEngine (BuildNetwork + Solve):
// (1) холодный старт сцены «КТ → насос → КТ»: сходимость и согласованность расходов;
// (2) выключенный насос: все расходы ≈ 0;
// (3) PipePolylineLength: подъём отвода удлиняет трассу;
// (4) SessionLog (Log_miss): файл создаётся, снимки сцены/стационара/событий пишутся.
// ==============================================================================
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class IntegrationProbeTests
    {
        private static HydraulicSettings Settings() => new HydraulicSettings
        { MaxIterations = 500, Tolerance = 1e-10, RelaxationFactor = 1.0, MinPressureBar = 0.001, DynamicCapacity = false }; // v55.16 (п.107): прежняя семантика

        private static (List<SceneObject> objs, List<SceneConnection> conns) BuildScene(bool pumpOn)
        {
            var kt1 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Вход", Pressure = 1.0, Temperature = 20.0 };
            var pump = new SceneObject { Kind = ObjectKind.Pump, Name = "Н1", PumpMaxFlow = 100.0, PumpMaxDp = 5.0,
                PumpRunning = pumpOn, PumpMinHeadPct = 1.0, PumpCavPressureBar = 0.0 };
            var kt2 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Выход", Pressure = 1.0, Temperature = 20.0 };
            kt1.EnsureDefaultNozzles(); pump.EnsureDefaultNozzles(); kt2.EnsureDefaultNozzles();

            var inNoz = pump.Nozzles.First(n => n.Role == NozzleRole.PumpIn);
            var outNoz = pump.Nozzles.First(n => n.Role == NozzleRole.PumpOut);
            var kt1Noz = kt1.Nozzles.First();
            var kt2Noz = kt2.Nozzles.First();

            var c1 = new SceneConnection { FromId = kt1.Id, ToId = pump.Id, FromNozzleId = kt1Noz.Id, ToNozzleId = inNoz.Id,
                Diameter = 0.1, Length = 10.0, Branches = new List<ArmatureBranch>() };
            var c2 = new SceneConnection { FromId = pump.Id, ToId = kt2.Id, FromNozzleId = outNoz.Id, ToNozzleId = kt2Noz.Id,
                Diameter = 0.1, Length = 10.0, Branches = new List<ArmatureBranch>() };

            return (new List<SceneObject> { kt1, pump, kt2 }, new List<SceneConnection> { c1, c2 });
        }

        private static HydraulicEdge PumpEdge(HydraulicResult r) => r.Edges.First(e => e.IsPump);

        [Fact]
        public void ColdStart_PumpScene_BalanceResidual()
        {
            // v81 (Р.18): баланс РЕАЛИЗОВАН решателем (MaxImbalance/ScaledResidual/Converged) —
            // ревью-пункт §5.5 закрыт эталоном: на сошедшейся сцене дисбаланс узлов пренебрежим
            var (objs, conns) = BuildScene(true);
            var res = HydraulicEngine.Calculate(objs, conns, Settings());
            Assert.True(res.Converged, "сцена должна сходиться");
            Assert.True(res.MaxImbalance < 1e-3, "дисбаланс узлов должен быть пренебрежим: " + res.MaxImbalance.ToString("0.#############E+00"));
        }

        [Fact]
        public void ColdStart_PumpScene_Converged_AgreedFlows()
        {
            var (objs, conns) = BuildScene(true);
            var res = HydraulicEngine.Calculate(objs, conns, Settings());
            Assert.True(res.Errors.Count == 0, "ошибки валидации: " + string.Join("; ", res.Errors.Take(3)));
            Assert.True(res.Converged, "не сошлось: " + string.Join("; ", res.Warnings.Take(3)));
            double qp = Math.Abs(PumpEdge(res).Q * 3600.0);
            double q1 = Math.Abs(res.Edges.First(e => !e.IsPump && e.ConnId == conns[0].Id).Q * 3600.0);
            double q2 = Math.Abs(res.Edges.First(e => !e.IsPump && e.ConnId == conns[1].Id).Q * 3600.0);
            double m = Math.Max(qp, Math.Max(q1, q2));
            Assert.True(qp > 1.0, $"насос не качает: {qp:0.####} м³/ч");
            Assert.True((m - Math.Min(qp, Math.Min(q1, q2))) <= 0.02 * m,
                $"несогласованность: насос={qp:0.####}, всас={q1:0.####}, нагн={q2:0.####}");
        }

        [Fact]
        public void PumpOff_AllFlowsNearZero()
        {
            var (objs, conns) = BuildScene(false);
            var res = HydraulicEngine.Calculate(objs, conns, Settings());
            Assert.True(res.Errors.Count == 0, "ошибки валидации: " + string.Join("; ", res.Errors.Take(3)));
            Assert.True(res.Converged, "не сошлось");
            foreach (var e in res.Edges)
                Assert.True(Math.Abs(e.Q) < 1e-7, $"ребро «{e.ConnName}» несёт {Math.Abs(e.Q * 3600):0.####} м³/ч при выключенном насосе");
        }

        [Fact]
        public void PipePolylineLength_BendElevationExtends()
        {
            var conn = new SceneConnection { Branches = new List<ArmatureBranch>() };
            conn.BendPoints.Add(new PipeBendPoint { X = 0f, Y = 0f, Elevation = 10.0, Order = 1 });
            double L = HydraulicEngine.PipePolylineLength(0, 0, 0, conn, 10, 0, 0);
            Assert.True(L > 19.0 && L < 21.0, $"длина по трассе {L:0.##} м (ожидалось ~20: 10 м вверх + 10 м вниз)");
            double straight = HydraulicEngine.PipePolylineLength(0, 0, 0, conn, 10, 0, 0);
            Assert.True(straight > 10.0, "отвод обязан удлинять трассу");
        }

        [Fact]
        public void SessionLog_BeginsSession_WritesSnapshots()
        {
            SessionLog.BeginSession("2.6.0-v42-test");
            Assert.True(SessionLog.Enabled, "журнал не создан");
            var (objs, conns) = BuildScene(true);
            SessionLog.SimulationStart(objs, conns, null, 1.0);
            SessionLog.UserAction("проверка записи действия");
            SessionLog.Action("проверка записи действия 2");
            var res = new HydraulicResult { Converged = true, Iterations = 3, ScaledResidual = 1e-9 };
            res.Nodes.Add(new HydraulicNode { Key = "K1", Pressure = 1.5 });
            res.Edges.Add(new HydraulicEdge { ConnName = "Т1", Q = 0.02, Dp = 0.12 });
            SessionLog.PrintStationary(res, "тестовый стационар");
            SessionLog.HydraulicsResult(res); // как ручной расчёт — заголовок «РУЧНОЙ РАСЧЁТ»
            SessionLog.OnTick(res, 0.0); // смена сходимости не происходит (true→true), периодика 0 с — не печатает
            SessionLog.OnTick(res, 31.0); // периодическая строка
            SessionLog.FlushBuffer(); // v55.16: буфер (пачка ≥50) не должен скрывать записи эталона
            var files = Directory.GetFiles(SessionLog.LogDir, "LOG_miss*.txt");
            Assert.True(files.Length > 0, "файлы журнала не найдены");
            string content = string.Join("\n", files.Select(f => File.ReadAllText(f))); // v55.16: устойчивость к порядку классов
            Assert.Contains("Версия сборки: 2.6.0-v42-test", content);
            Assert.Contains("ИСХОДНЫЕ ДАННЫЕ", content);
            Assert.Contains("насос «Н1»", content); // объект насоса в снимке
            Assert.Contains("пускатель=ВКЛ", content);
            Assert.Contains("ОПЕРАТОР:", content);
            Assert.Contains("ДЕЙСТВИЕ:", content);
            Assert.Contains("РУЧНОЙ РАСЧЁТ — статический результат", content);
            Assert.Contains("узел [K1]", content);
            Assert.Contains("ребро «Т1»", content);
            Assert.Contains("t=31 с", content); // периодическая строка
        }
    }
}



