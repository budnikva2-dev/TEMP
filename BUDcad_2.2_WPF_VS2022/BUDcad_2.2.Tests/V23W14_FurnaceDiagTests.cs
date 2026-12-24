

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // w14 (f4, разбор Димы п.3, реестр 127): печь — диагностика нагрева.
    // (1) снимок сцены печи: конфигурация зон (UA радиация/конвекция) — раньше только «печь, лок.ζ=5»;
    // (2) подсказка «передача ограничена поверхностью зон» при топливном избытке (<10% тепла потокам).
    public class V23W14_FurnaceDiagTests
    {
        private static HydraulicSettings SimSettings() => new HydraulicSettings
        { MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001,
          SimMode = true, DynamicCapacity = true, TimeStepSeconds = 1.0 };

        private static int IdxOf(string name)
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            return ComponentLibrary.Items.FindIndex(c => string.Equals((c.Name ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase));
        }

        private static string AllLogs()
        {
            SessionLog.FlushBuffer();
            var files = Directory.GetFiles(SessionLog.LogDir, "LOG_miss*.txt");
            return string.Join("\n", files.Select(f => File.ReadAllText(f)));
        }

        // (1) Снимок сцены: печь с 1 потоком (дефолтные площади 10/10) → строка с UA.
        [Fact]
        public void W14_Furnace_Snapshot_ContainsZones()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iE = IdxOf("Этан");
            var f = new SceneObject { Kind = ObjectKind.Furnace, Name = "Печь-Т", X = 0, Y = 0, Temperature = 20.0 };
            f.Composition[iE] = 1.0;
            f.FurnaceConfig = new FurnaceConfig { HasFuelGas = true, UseSelfAspiratingBurners = true, Efficiency = 0.75,
                Flows = new List<FurnaceFlow> { new FurnaceFlow { Name = "Поток-1" } } };
            f.RefreshFurnaceNozzles();
            SessionLog.BeginSession("2.3.0-w14-test");
            SessionLog.SnapshotScene(new List<SceneObject> { f }, new List<SceneConnection>());
            string log = AllLogs();
            Assert.Contains("печь «Печь-Т»", log);
            Assert.Contains("UA радиация=1 кВт/К", log);
            Assert.Contains("конвекция=0.3 кВт/К", log);
            Assert.Contains("топливо: внешняя линия", log);
        }

        // (2) Полная сцена: КТ-топливо (Этан 2 бар) → печь fuel; КТ-сырьё (Метанол 3 бар) → печь in;
        // печь out → КТ. Дефолтные площади 10 м² → потокам передаётся <10% тепла топлива → подсказка.
        [Fact]
        public void W14_Furnace_UaLimited_Hint()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iE = IdxOf("Этан"), iM = IdxOf("Метанол");
            var ktFuel = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "КТ-Топливо", X = 0, Y = 0, Pressure = 2.0, Temperature = 20.0 };
            ktFuel.Composition[iE] = 1.0; ktFuel.EnsureDefaultNozzles();
            var ktFeed = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "КТ-Сырьё", X = 0, Y = 100, Pressure = 3.0, Temperature = 20.0 };
            ktFeed.Composition[iM] = 1.0; ktFeed.EnsureDefaultNozzles();
            var ktOut = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "КТ-Сток", X = 400, Y = 100, Pressure = 0.0, Temperature = 20.0 };
            ktOut.Composition[iM] = 1.0; ktOut.EnsureDefaultNozzles();
            var furnace = new SceneObject { Kind = ObjectKind.Furnace, Name = "Печь-1", X = 200, Y = 50, Temperature = 20.0 };
            furnace.Composition[iM] = 1.0;
            furnace.FurnaceConfig = new FurnaceConfig { HasFuelGas = true, UseSelfAspiratingBurners = true, Efficiency = 0.75,
                Flows = new List<FurnaceFlow> { new FurnaceFlow { Name = "Поток-1" } } };
            furnace.RefreshFurnaceNozzles();

            var cFuel = new SceneConnection { Name = "Труба-ТГ", FromId = ktFuel.Id, ToId = furnace.Id, FromPort = "main", ToPort = "fuel", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var cIn = new SceneConnection { Name = "Труба-Вход", FromId = ktFeed.Id, ToId = furnace.Id, FromPort = "main", ToPort = "in", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var cOut = new SceneConnection { Name = "Труба-Выход", FromId = furnace.Id, ToId = ktOut.Id, FromPort = "out", ToPort = "main", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var objs = new List<SceneObject> { ktFuel, ktFeed, ktOut, furnace };
            var conns = new List<SceneConnection> { cFuel, cIn, cOut };
            var state = new SimulationState();
            SessionLog.BeginSession("2.3.0-w14-test");
            for (int t = 1; t <= 5; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
                if (r.Errors.Count > 0) break;
            }
            string log = AllLogs();
            Assert.Contains("ПОВЕРХНОСТЬЮ зон", log);
            Assert.Contains("UA радиация", log);
        }
    }
}



