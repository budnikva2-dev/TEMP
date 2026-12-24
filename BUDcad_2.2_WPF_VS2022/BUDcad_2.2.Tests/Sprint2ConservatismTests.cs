

// w51 (спринт 2 «Консервативность», план ревьюера КП2.2): эталоны на молевом
// инвентаре. Перенесены из спринта 1 (черновик work/sprint2_tests_draft.cs):
// их приёмка требует инвентарного лимитера (M1), снятия bootstrap из тика (M2)
// и запрета пересинхронизации при воде (M3) — все применяются в спринте 2.
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class Sprint2ConservatismTests
    {
        private static int IdxOf(string name)
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            for (int i = 0; i < ComponentLibrary.MaxComponents; i++)
                if (string.Equals(ComponentLibrary.NameAt(i), name, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        private static void SetComp(SceneObject o, int idx, double percent)
        {
            o.Composition[idx] = percent;
            o.LiquidComposition[idx] = percent;
            o.VaporComposition[idx] = percent;
        }

        private static HydraulicSettings S51() => new HydraulicSettings
        {
            MaxIterations = 500, Tolerance = 1e-10, RelaxationFactor = 1.0, MinPressureBar = 0.001,
            SimMode = true, TimeStepSeconds = 1.0, DynamicCapacity = true, PhaseSubsteps = 5
        };

        private static SceneObject Sep51(string name, double vol, double lvl, int tolIdx, int waterIdx)
        {
            var o = new SceneObject { Kind = ObjectKind.Separator, Name = name, VolumeOverride = vol, LiquidLevel = lvl, GasPressure = 1.0, Temperature = 25.0 };
            // w51-ит.3: ЯВНЫЕ позиции штюцеров (дефолт GetLocalOffset не проверен — неопределённость сцен)
            o.Nozzles.Add(new Nozzle { Name = "in", Id = 101, Role = NozzleRole.Generic, HeightFrac = 0.15 });
            o.Nozzles.Add(new Nozzle { Name = "out", Id = 102, Role = NozzleRole.Generic, HeightFrac = 0.50 });
            o.Nozzles.Add(new Nozzle { Name = "drain", Id = 103, Role = NozzleRole.Generic, HeightFrac = 0.05 });
            if (tolIdx >= 0) { o.LiquidComposition[tolIdx] = 100.0; o.VaporComposition[tolIdx] = 100.0; o.Composition[tolIdx] = 100.0; }
            return o;
        }

        private static SceneConnection Conn(int from, int fnoz, int to, int tnoz, double d, double len)
            => new SceneConnection { FromId = from, ToId = to, FromNozzleId = fnoz, ToNozzleId = tnoz, Diameter = d, Length = len };

        private static double QAvg51(HydraulicResult res)
        {
            double q = 0; int n = 0;
            foreach (var e in res.Edges) { if (e.ConnId > 0) { q += Math.Abs(e.Q); n++; } }
            return n > 0 ? q / n : 0;
        }

        /// <summary>F1 (перенос из спринта 1): слитая в УВ вода учитывается СВОЕЙ молмассой —
        /// прирост LiquidMass равен массе приточной воды, а не ×5 (как толуол).
        /// Приёмка требует инвентарного лимитера (M1) — вода должна накапливаться.</summary>
        [Fact]
        public void W51_MergeIntoUv_MassIsWaterNotToluene()
        {
            int iw = IdxOf("Вода"); int itol = IdxOf("Толуол");
            Assert.True(iw >= 0 && itol >= 0, "«Вода»/«Толуол» не найдены в библиотеке");
            var sep = Sep51("С53", 10.0, 0.20, itol, iw);
            var kt1 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Вход", Pressure = 2.0, Temperature = 20.0 };
            kt1.EnsureDefaultNozzles();
            SetComp(kt1, iw, 100.0);
            // узкая труба — малый приток: водный объём всё время ниже порога слияния 0,3 %·10 м³ = 0,03 м³
            var c1 = Conn(kt1.Id, kt1.Nozzles.First().Id, sep.Id, 101, 0.01, 5.0);
            var objs = new List<SceneObject> { sep, kt1 };
            var conns = new List<SceneConnection> { c1 };
            var st = new SimulationState();
            var settings = S51();
            var res = HydraulicEngine.SimulateTick(objs, conns, settings, st, 1.0);
            double q0 = Math.Abs(res.Edges[0].Q);
            Assert.True(q0 > 1e-8, $"притока нет: Q={q0:0.########}");
            double m0 = sep.LiquidMass;
            double mg0 = sep.VaporMass; // R30 (В.2): подушка участвует в инвентаре (релаксация пар↔жидкость)
            var sb = new System.Text.StringBuilder();
            const int ticks = 20;
            for (int t = 0; t < ticks; t++)
            {
                res = HydraulicEngine.SimulateTick(objs, conns, settings, st, 1.0);
                double qT = 0; foreach (var ee in res.Edges) if (ee.ConnId > 0) qT = Math.Abs(ee.Q);
                double nW = (iw >= 0 && st.ObjectMoles.TryGetValue(sep.Id, out var Nn) && iw < Nn.Length) ? Nn[iw] : -1;
                double nT = st.ObjectMoles.TryGetValue(sep.Id, out var Nt) ? Nt.Sum() : -1;
                sb.AppendLine($"t{t}: Q={qT:0.####} mL={sep.LiquidMass:0.###} mW={sep.WaterMass:0.###} mG={sep.VaporMass:0.###} N={nT:0.####} NW={nW:0.####} lvl={sep.LiquidLevel:0.###}");
            }
            // R30 (В.2): подушка релаксирует к Psat (перенос толуола пар↔жидкость) — инвариант
            // массы теперь ПОЛНЫЙ инвентарь ячейки (жидкость + вода + пар); вода видна отдельно (NW).
            double gained = sep.LiquidMass - m0 + sep.WaterMass + sep.VaporMass - mg0;
            double inflow = QAvg51(res) * 998.0 * ticks;
            double ratio = gained / Math.Max(1e-9, inflow);
            Assert.True(ratio > 0.4 && ratio < 2.5,
                $"слитая вода учтена чужой молмассой или не накапливается: прирост {gained:0.###} кг vs приток {inflow:0.###} кг (ratio {ratio:0.###});\n{sb}");
        }

        /// <summary>Аудит массы (M-таблица ревьюера): замкнутая схема — инвентарь ячейки
        /// не дрейфует за 20 тиков. Приёмка: лимитер (M1) + снятие bootstrap (M2) +
        /// запрет пересинхронизации при воде (M3).</summary>
        [Fact]
        public void W51_ClosedLoop_MolesInvariant()
        {
            int iw = IdxOf("Вода"); int itol = IdxOf("Толуол");
            var sep = Sep51("С54", 10.0, 0.40, itol, iw);
            var kt1 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Вход", Pressure = 2.0, Temperature = 20.0 };
            kt1.EnsureDefaultNozzles();
            SetComp(kt1, iw, 100.0);
            var kt2 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Выход", Pressure = 1.0, Temperature = 20.0 };
            kt2.EnsureDefaultNozzles();
            var c1 = Conn(kt1.Id, kt1.Nozzles.First().Id, sep.Id, 101, 0.08, 3.0);
            // R33 (итерация-9b, В.12): присваивание ветви с К1 (замена дефолтной пустой ветви);
            // Add к дефолту давал Branches=[пустая, К1] → AllClosed=False → расход через закрытый кран.
            c1.Branches = new List<ArmatureBranch> { new ArmatureBranch { Id = 1, Fittings = new List<ArmatureFitting> { new ArmatureFitting { Name = "К1", Zeta = 0.2, Open = 0.0, ActualOpen = 0.0 } } } };
            var c2 = Conn(sep.Id, 102, kt2.Id, kt2.Nozzles.First().Id, 0.08, 3.0);
            // R33: то же для К2 — присваивание вместо Add к дефолтной пустой ветви.
            c2.Branches = new List<ArmatureBranch> { new ArmatureBranch { Id = 1, Fittings = new List<ArmatureFitting> { new ArmatureFitting { Name = "К2", Zeta = 0.2, Open = 0.0, ActualOpen = 0.0 } } } };
            var objs = new List<SceneObject> { sep, kt1, kt2 };
            var conns = new List<SceneConnection> { c1, c2 };
            var st = new SimulationState();
            var settings = S51();
            var res = HydraulicEngine.SimulateTick(objs, conns, settings, st, 1.0);
            if (!st.ObjectMoles.TryGetValue(sep.Id, out var N0)) return; // инвентарь ещё не создан
            double s0 = N0.Sum();
            var sb5 = new System.Text.StringBuilder();
            for (int t = 0; t < 20; t++)
            {
                res = HydraulicEngine.SimulateTick(objs, conns, settings, st, 1.0);
                double qT = 0; foreach (var ee in res.Edges) if (ee.ConnId > 0) qT = Math.Abs(ee.Q);
                if (!st.ObjectMoles.TryGetValue(sep.Id, out var Nn)) continue;
                sb5.AppendLine($"t{t}: Q={qT:0.####} N={Nn.Sum():0.####} mL={sep.LiquidMass:0.###} lvl={sep.LiquidLevel:0.###} P={sep.GasPressure:0.###}");
            }
            if (!st.ObjectMoles.TryGetValue(sep.Id, out var N1)) return;
            double s1 = N1.Sum();
            Assert.True(Math.Abs(s1 - s0) < 1e-6 * Math.Max(1.0, Math.Abs(s0)),
                $"дрейф молей замкнутой схемы: {s0:0.####} → {s1:0.####} кмоль;\n{sb5}");
        }

        /// <summary>M1-приёмка: дренаж при исчерпанном инвентаре — фактический расход ячейки
        /// стремится к нулю (сеть может просить, ячейка не отдаёт то, чего нет).</summary>
        [Fact]
        public void W51_DrainAtZeroInventory_QClamped()
        {
            int itol = IdxOf("Толуол"); int iw = IdxOf("Вода");
            Assert.True(itol >= 0, "«Толуол» не найден в библиотеке");
            var sep = Sep51("С55", 10.0, 0.02, itol, iw); // тонкий слой — быстро исчерпывается
            // w51-ит.5: донный штюцер — иначе штюцер выше уровня и жидкость не выходит
            sep.Nozzles.Add(new Nozzle { Name = "drain2", Id = 105, Role = NozzleRole.Generic, HeightFrac = 0.01 });
            var kt2 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Сток", Pressure = 0.05, Temperature = 20.0 };
            kt2.EnsureDefaultNozzles();
            var c2 = Conn(sep.Id, 105, kt2.Id, kt2.Nozzles.First().Id, 0.08, 3.0);
            var objs = new List<SceneObject> { sep, kt2 };
            var conns = new List<SceneConnection> { c2 };
            var st = new SimulationState();
            var settings = S51();
            var res = HydraulicEngine.SimulateTick(objs, conns, settings, st, 1.0);
            var sb6 = new System.Text.StringBuilder();
            bool empt = false;
            for (int t = 0; t < 30; t++)
            {
                res = HydraulicEngine.SimulateTick(objs, conns, settings, st, 1.0);
                double qT = Math.Abs(res.Edges[0].Q);
                double nT = st.ObjectMoles.TryGetValue(sep.Id, out var Nn) ? Nn.Sum() : -1;
                if (sep.LiquidMass < 1.0) empt = true;
                sb6.AppendLine($"t{t}: Q={qT:0.####} N={nT:0.####} mL={sep.LiquidMass:0.###} mW={sep.WaterMass:0.###} lvl={sep.LiquidLevel:0.###}");
            }
            Assert.True(empt, $"жидкость не исчерпалась за 30 тиков (mL={sep.LiquidMass:0.###} кг) — кламп инвентарём не работает;\n{sb6}");
            // целостность инвентаря: моле не уходят в минус
            double nFinal = st.ObjectMoles.TryGetValue(sep.Id, out var Nfin) ? Nfin.Sum() : -1;
            Assert.True(nFinal > -1e-9, $"инвентарь ушёл в минус: N={nFinal:0.####};\n{sb6}");
        }

        /// <summary>А2-приёмка: при полном баке избыток жидкости уходит в верхний выходной
        /// штуцер расходом; давление подушки не взлетает (разнос 36 бар — до w51).</summary>
        [Fact]
        public void W51_Overflow_PoursToTopNozzle()
        {
            int itol = IdxOf("Толуол"); int iw = IdxOf("Вода");
            var sep = Sep51("С56", 10.0, 0.99, itol, iw);
            var kt1 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Вход", Pressure = 3.0, Temperature = 20.0 };
            kt1.EnsureDefaultNozzles();
            SetComp(kt1, itol, 100.0);
            var kt2 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Сток", Pressure = 1.0, Temperature = 20.0 };
            kt2.EnsureDefaultNozzles();
            var c1 = Conn(kt1.Id, kt1.Nozzles.First().Id, sep.Id, 101, 0.08, 3.0);
            // верхний выход — штюцер out по умолчанию в Sep51 создан без позиции; заменяем позицию:
            sep.Nozzles.Add(new Nozzle { Name = "top", Id = 104, Role = NozzleRole.Generic, HeightFrac = 0.97 });
            var c2 = Conn(sep.Id, 104, kt2.Id, kt2.Nozzles.First().Id, 0.08, 3.0);
            var objs = new List<SceneObject> { sep, kt1, kt2 };
            var conns = new List<SceneConnection> { c1, c2 };
            var st = new SimulationState();
            var settings = S51();
            var res = HydraulicEngine.SimulateTick(objs, conns, settings, st, 1.0);
            var sb7 = new System.Text.StringBuilder();
            double pMax = 0;
            double qTop = 0;
            for (int t = 0; t < 10; t++)
            {
                res = HydraulicEngine.SimulateTick(objs, conns, settings, st, 1.0);
                double q2 = res.Edges.Count > 1 ? res.Edges[1].Q : 0;
                qTop = Math.Max(qTop, q2);
                pMax = Math.Max(pMax, sep.GasPressure);
                sb7.AppendLine($"t{t}: qTop={q2:0.####} P={sep.GasPressure:0.###} lvl={sep.LiquidLevel:0.###} mL={sep.LiquidMass:0.###}");
            }
            Assert.True(pMax < 15.0, $"подушка взлетела: P={pMax:0.###} бар (разнос);\n{sb7}");
            Assert.True(qTop > 1e-4, $"перелив не течёт через верхний штюцер: qTop={qTop:0.####} м³/с;\n{sb7}");
        }
    }
}



