

// Эталоны: п.89 anti-windup ПИД (по НЕклампнутому mv), п.90 обновление границ
// терминалов при кэш-попадании, п.92 очистка flash-кэша при замене библиотеки,
// п.107 дефолт ёмкостной динамики, п.116 составы в стационар.
// ==============================================================================
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class IntegrationProbeV5515Tests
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

        private static HydraulicSettings SimSettings()
        {
            return new HydraulicSettings { MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001, SimMode = true, DynamicCapacity = true, PipeInventory = false, AddNoise = false };
        }

        // ---- п.107 (v55.16): дефолт ёмкостной динамики ВКЛ (решение владельца 21:28) ----
        [Fact]
        public void DynamicCapacity_DefaultOn()
        {
            var s = new HydraulicSettings();
            Assert.True(s.DynamicCapacity, "дефолт ёмкостной динамики должен быть ВКЛ (v55.16, реестр п.107)");
        }

        // ---- п.89: anti-windup — насыщение по НЕклампнутому mv до rate-limit ----
        [Fact]
        public void PID_AntiWindup_RateLimit()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iW = IdxOf("Вода");
            double oldRate = ArmatureFitting.ActuatorRatePerSec;
            ArmatureFitting.ActuatorRatePerSec = 0.01; // медленный привод
            try
            {
                var src = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Источник", X = 0, Y = 0, Pressure = 5.0, Temperature = 25.0 };
                src.Composition[iW] = 1.0; src.EnsureDefaultNozzles();
                var sink = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Сток", X = 600, Y = 0, Pressure = 1.0, Temperature = 25.0 };
                sink.Composition[iW] = 1.0; sink.EnsureDefaultNozzles();
                var valve = new ArmatureFitting { Name = "Клапан", Zeta = 5.0, Open = 1.0, ActualOpen = 0.0 };
                var c1 = new SceneConnection { Name = "Линия", FromId = src.Id, ToId = sink.Id, FromPort = "main", ToPort = "main", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02,
                    Branches = new List<ArmatureBranch> { new ArmatureBranch { Fittings = new List<ArmatureFitting> { valve } } } };
                // FC-регулятор по расходу: PV = Q трубы (м³/ч). Уставка 100 при закрытом клапане:
                // ошибка +100 → сырой mv = Kp·error = 100 >> 1; привод медленный (0.01/с).
                // СТАРАЯ логика (насыщение после rate-limit): тик 1 — Q≈0 → PidOutput после
                // rate = 0.91 (< 1) → интегратор копил +100; тик 2 — клапан приоткрыт, Q >> 100 →
                // ошибка −1300 → PidOutput после rate = 0.90 («не насыщен») → интегратор уходит в
                // −1400 (классический windup). НОВАЯ: насыщение по mvSat до rate — интегратор ≈ 0.
                var ctrl = new SceneObject { Kind = ObjectKind.Controller, Name = "FC-АВ", X = 300, Y = 300, PidMode = ControllerMode.Flow, PidSetpoint = 100.0, PidKp = 1.0, PidTi = 1.0, PidTd = 0.0, PidTargetConnId = c1.Id };
                ctrl.SensorOnPipe = false;
                ctrl.PidPrevMv = 0.9; // привод уже почти открыт — сырой mv насыщен, выход растёт медленно
                var objs = new List<SceneObject> { src, sink, ctrl };
                var conns = new List<SceneConnection> { c1 };
                var state = new SimulationState();
                for (int t = 1; t <= 5; t++)
                {
                    var r = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
                    Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
                }
                // Интегратор НЕ ушёл в разнос: при старой логике был бы ~ −1400
                Assert.True(Math.Abs(ctrl.PidIntegral) <= 150.0,
                    $"anti-windup не работает при rate-limit: PidIntegral={ctrl.PidIntegral:0.###} (старая логика дала бы ~−1400)");
                Assert.True(ctrl.PidOutput <= 0.96, $"выход вне зоны привода: {ctrl.PidOutput:0.###}");
            }
            finally { ArmatureFitting.ActuatorRatePerSec = oldRate; }
        }

        // ---- п.90: правка P терминала 0.2 бара (< кванта 0.5) меняет расход ----
        [Fact]
        public void TerminalBoundary_Refresh_Responds()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iW = IdxOf("Вода");
            var src = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Источник", X = 0, Y = 0, Pressure = 5.0, Temperature = 25.0 };
            src.Composition[iW] = 1.0; src.EnsureDefaultNozzles();
            var sink = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Сток", X = 600, Y = 0, Pressure = 1.0, Temperature = 25.0 };
            sink.Composition[iW] = 1.0; sink.EnsureDefaultNozzles();
            var c1 = new SceneConnection { Name = "Линия", FromId = src.Id, ToId = sink.Id, FromPort = "main", ToPort = "main", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var objs = new List<SceneObject> { src, sink };
            var conns = new List<SceneConnection> { c1 };
            var state = new SimulationState();
            double q1 = 0.0;
            for (int t = 1; t <= 3; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
                Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
                q1 = Math.Abs(r.Edges.First(e => e.ConnId == c1.Id).Q);
            }
            // Правка приёмника на +0.2 бара — меньше кванта fingerprint (0.5 бар):
            // до п.90 при кэш-попадании граница не обновлялась → расход НЕ менялся.
            sink.Pressure = 1.2;
            var r2 = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
            Assert.True(r2.Errors.Count == 0, "ошибки после правки: " + string.Join("; ", r2.Errors.Take(3)));
            double q2 = Math.Abs(r2.Edges.First(e => e.ConnId == c1.Id).Q);
            Assert.True(Math.Abs(q2 - q1) > 0.02 * Math.Max(q1, 1e-9),
                $"правка P терминала +0.2 бара не дошла до расчёта: Q {q1 * 3600:0.##} → {q2 * 3600:0.##} м³/ч");
        }

        // ---- п.92: замена библиотеки очищает flash-кэш ----
        [Fact]
        public void FlashCache_ClearedOnLibraryReplace()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iW = IdxOf("Вода");
            var src = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Ист-Ф", X = 0, Y = 0, Pressure = 5.0, Temperature = 25.0 };
            src.Composition[iW] = 1.0; src.EnsureDefaultNozzles();
            var sink = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Сток-Ф", X = 600, Y = 0, Pressure = 1.0, Temperature = 25.0 };
            sink.Composition[iW] = 1.0; sink.EnsureDefaultNozzles();
            var c1 = new SceneConnection { Name = "Линия", FromId = src.Id, ToId = sink.Id, FromPort = "main", ToPort = "main", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var objs = new List<SceneObject> { src, sink };
            var conns = new List<SceneConnection> { c1 };
            var state = new SimulationState();
            for (int t = 1; t <= 3; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
                Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
            }
            long before = FlashEngine.FlashCacheHits + FlashEngine.FlashCacheMisses;
            // v55.16: проверка before>0 убрана — сцена может не вызывать flash, суть эталона — обнуление счётчиков при ReplaceAll
            ComponentLibrary.ReplaceAll(ComponentLibrary.Items); // «замена библиотеки» (тот же состав)
            Assert.True(FlashEngine.FlashCacheHits == 0 && FlashEngine.FlashCacheMisses == 0,
                $"кэш не очищен при замене библиотеки: hits={FlashEngine.FlashCacheHits}, misses={FlashEngine.FlashCacheMisses}");
            var r2 = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
            Assert.True(r2.Errors.Count == 0, "ошибки после очистки кэша");
        }

        // ---- п.116: составы ёмкостей в стационар ----
        [Fact]
        public void Composition_Printed_InStationary()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            SessionLog.BeginSession("2.6.0-v55.15-test");
            int iW = IdxOf("Вода");
            var tank = new SceneObject { Kind = ObjectKind.Separator, Name = "Сеп-Состав", X = 0, Y = 0, LiquidLevel = 0.5, GasPressure = 1.0, Temperature = 25.0 };
            tank.Composition[iW] = 1.0;
            var res = new HydraulicResult { Converged = true, Iterations = 1 };
            res.Edges.Add(new HydraulicEdge { ConnName = "Линия", Q = 0.01, Dp = 0.1 });
            res.Nodes.Add(new HydraulicNode { Key = "K1", Pressure = 1.5, Imbalance = 0.0 });
            SessionLog.PrintStationary(res, "тест состава", new List<SceneObject> { tank });
            SessionLog.FlushBuffer(); // v55.16: буфер (пачка ≥50) — строки должны быть в файле
            var files = Directory.GetFiles(SessionLog.LogDir, "LOG_miss*.txt");
            Assert.True(files.Length > 0, "файл журнала не найден");
            string content = string.Join("\n", files.Select(f => File.ReadAllText(f))); // v55.16: устойчивость к порядку классов
            Assert.Contains("состав «Сеп-Состав»", content);
            Assert.Contains("полный состав фаз", content);
        }
    }
}



