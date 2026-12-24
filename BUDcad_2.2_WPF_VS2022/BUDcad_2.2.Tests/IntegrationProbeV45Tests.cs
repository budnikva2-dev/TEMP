

﻿// ==============================================================================
// BUDcad 2.2.Tests — IntegrationProbeV45Tests.cs (v45)
// Эталоны по разбору КП1.1 (лог технолога 09.11, 56 сценариев):
//  (1) выключение работающего насоса на ХОДУ симуляции — сеть приходит к
//      нулевым расходам и остаётся согласованной (лог #4/#26/#29–30/#36);
//  (2) кавитационный кламп мин.P всаса — расходы согласованны при активном
//      клампе (лог #36: рассогласование насос/трубы);
//  (3) ζ отводов по углу: прямой отвод ≈ 0, поворот 90° ≈ 1, U-изгиб ≈ 3,
//      изменение элевации добавляет вертикальные колена;
//  (4) ζ обратного клапана по типу (шаровый — минимальное ГС);
//  (5) Log_miss v45: режим сессий (LOG_miss.txt дописывается), полные
//      стационары с узловым балансом, ANOM-детектор, статистика.
// ==============================================================================
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class IntegrationProbeV45Tests
    {
        private static HydraulicSettings SettingsSim() => new HydraulicSettings
        { MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001, SimMode = true, DynamicCapacity = false }; // v55.16 (п.107): прежняя семантика — статичная гидравлика

        private static HydraulicSettings SettingsStatic() => new HydraulicSettings
        { MaxIterations = 500, Tolerance = 1e-10, RelaxationFactor = 1.0, MinPressureBar = 0.001, DynamicCapacity = false }; // v55.16 (п.107): прежняя семантика

        /// <summary>Схема «КТ → насос → КТ» (как в интеграционных эталонах v42).</summary>
        private static (List<SceneObject> objs, List<SceneConnection> conns) BuildScene(
            bool pumpOn, double cavBar = 0.0, double pipeLen = 10.0)
        {
            var kt1 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Вход", Pressure = 1.0, Temperature = 20.0 };
            var pump = new SceneObject { Kind = ObjectKind.Pump, Name = "Н1", PumpMaxFlow = 100.0, PumpMaxDp = 3.0,
                PumpRunning = pumpOn, PumpMinHeadPct = 1.0, PumpCavPressureBar = cavBar };
            var kt2 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Выход", Pressure = 1.0, Temperature = 20.0 };
            kt1.EnsureDefaultNozzles(); pump.EnsureDefaultNozzles(); kt2.EnsureDefaultNozzles();

            var inNoz = pump.Nozzles.First(n => n.Role == NozzleRole.PumpIn);
            var outNoz = pump.Nozzles.First(n => n.Role == NozzleRole.PumpOut);
            var c1 = new SceneConnection { FromId = kt1.Id, ToId = pump.Id, FromNozzleId = kt1.Nozzles.First().Id, ToNozzleId = inNoz.Id,
                Diameter = 0.1, Length = pipeLen, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var c2 = new SceneConnection { FromId = pump.Id, ToId = kt2.Id, FromNozzleId = outNoz.Id, ToNozzleId = kt2.Nozzles.First().Id,
                Diameter = 0.1, Length = pipeLen, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            return (new List<SceneObject> { kt1, pump, kt2 }, new List<SceneConnection> { c1, c2 });
        }

        [Fact]
        public void PumpOff_AfterRunning_SceneFlowsToZero()
        {
            var (objs, conns) = BuildScene(true);
            var state = new SimulationState();
            // Тик 1: насос ВКЛ — сеть качает
            var r1 = HydraulicEngine.SimulateTick(objs, conns, SettingsSim(), state, 1.0);
            Assert.True(r1.Errors.Count == 0, "ошибки: " + string.Join("; ", r1.Errors.Take(3)));
            Assert.True(r1.Converged, "тип 1 не сошёлся: " + string.Join("; ", r1.Warnings.Take(3)));
            double qP1 = Math.Abs(r1.Edges.First(e => e.IsPump).Q * 3600.0);
            Assert.True(qP1 > 10.0, $"насос не качает в тике 1: {qP1:0.##} м³/ч");
            // Тик 2: пускатель ВЫКЛ — сеть обязана прийти к нулю (лог #4: тик стоит на 98 м³/ч).
            // v45: сброс тёплого состояния — через флаг, как это делает UI (CanvasControl/OPF).
            objs[1].PumpRunning = false;
            objs[1].PumpColdResetPending = true;
            var r2 = HydraulicEngine.SimulateTick(objs, conns, SettingsSim(), state, 1.0);
            Assert.True(r2.Errors.Count == 0, "ошибки тика 2: " + string.Join("; ", r2.Errors.Take(3)));
            foreach (var e in r2.Edges)
                Assert.True(Math.Abs(e.Q) < 1e-6, $"ребро «{e.ConnName}» несёт {Math.Abs(e.Q * 3600):0.####} м³/ч при выключенном насосе");
            double maxP = r2.Nodes.Where(n => !n.IsBoundary).Select(n => n.Pressure).DefaultIfEmpty(0).Max();
            Assert.True(maxP < 1.05, $"давление на нагнетании не просело: {maxP:0.###} бар");
        }

        [Fact]
        public void CavClampActive_FlowsAgree()
        {
            // КТ(1 бар) → насос (мин.P всаса = 0.93) → трубы L=10 (R≈1.62e7):
            // единственный стационар — в зоне клампа (равновесие q ≈ 94.5 м³/ч, pIn ≈ 0.888 < 0.93).
            // Лог #36: при срабатывании клампа расходы расходились (насос 41.6 против труб 43–49).
            var (objs, conns) = BuildScene(true, cavBar: 0.93);
            var state = new SimulationState();
            HydraulicResult r = null;
            for (int t = 0; t < 6; t++)
                r = HydraulicEngine.SimulateTick(objs, conns, SettingsSim(), state, 1.0);
            Assert.True(r.Converged, "не сошлось при активном клампе: " + string.Join("; ", r.Warnings.Take(3)));
            var qs = r.Edges.Select(e => Math.Abs(e.Q * 3600.0)).ToList();
            double m = qs.Max();
            Assert.True((m - qs.Min()) <= 0.02 * m,
                $"несогласованность расходов при клампе: {string.Join(", ", qs.Select(q => q.ToString("0.##")))}");
            double pIn = r.Nodes.Where(n => n.Role == NozzleRole.PumpIn && !n.IsBoundary).Select(n => n.Pressure).DefaultIfEmpty(2).Min();
            Assert.True(pIn < 0.93, $"кламп не активен: pIn={pIn:0.###} бар");
        }

        [Fact]
        public void BendZeta_StraightIsNearZero()
        {
            var c = new SceneConnection { Branches = new List<ArmatureBranch>() };
            c.BendPoints.Add(new PipeBendPoint { X = 5f, Y = 0f, Elevation = 0, Order = 1 });
            double zeta = HydraulicEngine.BendZetaTotal(0, 0, 0, 10, 0, 0, c);
            Assert.True(zeta < 0.05, $"прямой отвод даёт ζ={zeta:0.###} — должно быть ≈0 (лог #16: «труба осталась прямой»)");
        }

        [Fact]
        public void BendZeta_NinetyDegreesIsAboutOne()
        {
            var c = new SceneConnection { Branches = new List<ArmatureBranch>() };
            c.BendPoints.Add(new PipeBendPoint { X = 5f, Y = 5f, Elevation = 0, Order = 1 });
            double zeta = HydraulicEngine.BendZetaTotal(0, 0, 0, 10, 0, 0, c);
            Assert.True(Math.Abs(zeta - 0.985) < 0.15, $"поворот 90°: ζ={zeta:0.###} (ожидание ~0.99)");
        }

        [Fact]
        public void BendZeta_UturnIsAboutThree()
        {
            var c = new SceneConnection { Branches = new List<ArmatureBranch>() };
            c.BendPoints.Add(new PipeBendPoint { X = 0f, Y = 5f, Elevation = 0, Order = 1 });
            double zeta = HydraulicEngine.BendZetaTotal(0, 0, 0, 0, 0, 0, c);
            Assert.True(Math.Abs(zeta - 2.993) < 0.3, $"U-изгиб 180°: ζ={zeta:0.###} (ожидание ~2.99)");
        }

        [Fact]
        public void BendZeta_ElevationAddsVerticalElbows()
        {
            var c = new SceneConnection { Branches = new List<ArmatureBranch>() };
            c.BendPoints.Add(new PipeBendPoint { X = 5f, Y = 0f, Elevation = 10.0, Order = 1 });
            double zeta = HydraulicEngine.BendZetaTotal(0, 0, 0, 10, 0, 0, c);
            Assert.True(zeta > 1.9 && zeta < 2.2, $"подъём на 10 м: ζ={zeta:0.###} (ожидание ~1.97: два вертикальных колена)");
        }

        [Fact]
        public void CheckValveZeta_ByType()
        {
            Assert.Equal(0.8, HydraulicEngine.CheckValveZeta("Шаровый"), 6);
            Assert.Equal(2.0, HydraulicEngine.CheckValveZeta("Поворотный"), 6);
            Assert.Equal(6.0, HydraulicEngine.CheckValveZeta("Тарельчатый"), 6);
            Assert.Equal(0.8, HydraulicEngine.CheckValveZeta(null), 6); // дефолт — шаровый
        }

        [Fact]
        public void SessionLog_V45_SessionsAndRichness()
        {
            SessionLog.BeginSession("2.6.0-v45-test");
            Assert.True(SessionLog.Enabled, "журнал не создан");
            var (objs, conns) = BuildScene(true);
            conns[1].IsCheckValve = true;
            conns[1].CheckValveType = "Тарельчатый";
            conns[0].BendPoints.Add(new PipeBendPoint { X = 3f, Y = 0f, Elevation = 0, Order = 1 });
            SessionLog.SimulationStart(objs, conns, null, 1.0);
            var res = new HydraulicResult { Converged = true, Iterations = 1, ScaledResidual = 9.0e-7, MaxImbalance = 12.5, SolveMs = 42.0 };
            res.Nodes.Add(new HydraulicNode { Key = "K1", Pressure = 1.5, Imbalance = 9.7 });
            res.Edges.Add(new HydraulicEdge { ConnName = "Т1", Q = 0.02, Dp = 0.12, IsPump = true, PumpRunningFlag = true });
            SessionLog.PrintStationary(res, "тестовый стационар");
            SessionLog.OnTick(res, 62.0); // ANOM (дисбаланс 9.7) + периодика + статистика
            SessionLog.FlushBuffer(); // v55.16: буфер (пачка ≥50) не должен скрывать записи эталона
            var files = Directory.GetFiles(SessionLog.LogDir, "LOG_miss*.txt");
            Assert.True(files.Length > 0, "файл журнала (режим сессий) не найден");
            string content = string.Join("\n", files.Select(f => File.ReadAllText(f))); // v55.16: устойчивость к порядку классов
            Assert.Contains("СЕССИЯ ", content);              // режим сессий
            Assert.Contains("Версия сборки: 2.6.0-v45-test", content);
            Assert.Contains("ИСХОДНЫЕ ДАННЫЕ", content);
            Assert.Contains("ОК (Тарельчатый, ζ=6", content); // тип и ζ ОК в снимке
            Assert.Contains("насос «Н1»", content);
            Assert.Contains("макс.дисбаланс", content);       // расширенный заголовок стационара
            Assert.Contains("баланс +9.7", content);          // узловой баланс в стационаре
            Assert.Contains("[насос ВКЛ]", content);          // пометка ребра-насоса
            Assert.Contains("ANOM", content);                 // детектор аномалий
            Assert.Contains("СТАТИСТИКА", content);           // статистика сеанса (t=62 ≥ 60)
        }
    }
}



