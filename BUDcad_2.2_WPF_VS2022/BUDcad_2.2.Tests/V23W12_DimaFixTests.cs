

using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // w12 (f1): эталоны исправлений по разбору Димы 17.11 (лог LOG_miss, сборка 2.6.0-v93).
    //  1) К2 коллегии — гибридный критерий узлового баланса: застойная сеть с фактическим
    //     дисбалансом 0 не репортит «НЕ СОШЛОСЬ» из-за ε решателя чуть выше допуска
    //     (тик-чередование статусов у Димы в сценариях насоса №20/21).
    //  2) Локаль десятичного разделителя (реактор: XMax/K0) — запятая принимается.
    //  3) СОБЫТИЕ при дин. равновесии (К1) — не печатается как «НЕ СОШЛОСЬ».
    public class V23W12_DimaFixTests
    {
        private static HydraulicSettings SimSettings()
        {
            return new HydraulicSettings { MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001, SimMode = true, DynamicCapacity = true };
        }

        private static int IdxOf(string name)
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            return ComponentLibrary.Items.FindIndex(c => string.Equals((c.Name ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase));
        }

        // --- 1) Застойная сеть насоса Димы: КТ-А(1 бар) — труба — насос ВЫКЛ — [закрытая арматура] — КТ-Б.
        //     К1/К2: если Converged=false, фактический дисбаланс обязан быть вне гибридного допуска
        //     (ложное «НЕ СОШЛОСЬ» при нулевом дисбалансе запрещено).
        [Fact]
        public void W12_StagnantNetwork_NoFalseNotConverged()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iW = IdxOf("Вода");
            var a = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "КТ-А", X = 0, Y = 0, Pressure = 1.0, Temperature = 20.0 };
            a.Composition[iW] = 1.0; a.EnsureDefaultNozzles();
            var b = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "КТ-Б", X = 600, Y = 0, Pressure = 1.0, Temperature = 20.0 };
            b.Composition[iW] = 1.0; b.EnsureDefaultNozzles();
            var pump = new SceneObject { Kind = ObjectKind.Pump, Name = "Насос-6", X = 300, Y = 0, PumpRunning = false, PumpMaxDp = 3.0, PumpMaxFlow = 100.0 };
            pump.EnsureDefaultNozzles();
            var cA = new SceneConnection { Name = "Труба-34", FromId = a.Id, ToId = pump.Id, FromPort = "main", ToPort = "in", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var cB = new SceneConnection { Name = "Труба-35 (закрыто)", FromId = pump.Id, ToId = b.Id, FromPort = "out", ToPort = "main", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02,
                Branches = new List<ArmatureBranch> { new ArmatureBranch { Fittings = new List<ArmatureFitting> { new ArmatureFitting { Name = "К1", Open = 0.0, ActualOpen = 0.0 } } } } };
            var objs = new List<SceneObject> { a, b, pump };
            var conns = new List<SceneConnection> { cA, cB };
            var state = new SimulationState();
            for (int t = 1; t <= 20; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
                Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
                Assert.True(r.Converged || r.MaxImbalance > 0.01,
                    $"w12/К2: ложный НЕ СОШЛОСЬ при застое: тик {t}, Converged={r.Converged}, MaxImbalance={r.MaxImbalance:0.###} м³/ч, ε={r.ScaledResidual:0.###e0}");
            }
        }

        // --- 2) Локаль: «5,3» парсится как 5.3; «5.3» тоже; мусор — дефолт ---
        [Fact]
        public void W12_NumberParsing_CommaAndDot()
        {
            Assert.Equal(5.3, NumberParsing.Parse("5,3", 0.0), 6);
            Assert.Equal(5.3, NumberParsing.Parse("5.3", 0.0), 6);
            Assert.Equal(5.3, NumberParsing.Parse(" 5,3 ", 0.0), 6);
            Assert.Equal(1.0, NumberParsing.Parse("abc", 1.0), 6);
            Assert.Equal(2.0, NumberParsing.Parse(null, 2.0), 6);
            Assert.Equal(3.0, NumberParsing.Parse("", 3.0), 6);
            Assert.Equal(0.05, NumberParsing.Parse("0,05", 9.0), 6);
        }
    }
}



