// ==============================================================================
// ПРАВКА 90 (Блок 6, решение владельца, ред. 2): признак «задано явно» HeatLossCoeffSet.
// T1 — физика: при k=0 UA-блок пропускается (UaOf: k<=0 → 0), ёмкость с горячим
//      притоком остаётся горячее, чем та же при k=100.
// T2 — сериализация (ProjectSerializer = System.Text.Json, рефлексия): флаг обязан
//      ПОПАСТЬ В ТЕКСТ json (Assert.Contains) и пережить round-trip. Это разделяет
//      дефекты «флаг не записан» и «записан, но теряется при чтении».
// T3 — старый файл (без поля в тексте): десериализация не падает, флаг=false
//      (миграция 10.0 в пути загрузки применяется по флагу — строка MainForm,
//      проверяется чтением кода, MainForm в тесты не поднимается).
// ==============================================================================
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class HeatLossSetFlagBlock6Tests
    {
        private static int WaterIdx()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            return ComponentLibrary.Items.FindIndex(c => string.Equals((c.Name ?? "").Trim(), "Вода", StringComparison.OrdinalIgnoreCase));
        }

        private static HydraulicSettings SimSettings() => new HydraulicSettings
        {
            MaxIterations = 300, Tolerance = 1e-9, SimMode = true, DynamicCapacity = true,
            PipeInventory = false, AddNoise = false, AmbientTemperature = 20.0, TimeStepSeconds = 1.0
        };

        // ─── T1: k=0 — потерь нет (UA-блок пропускается), k=100 — остывает к среде ───
        [Fact]
        public void T1_HeatLossZero_NoCoolingToAmbient()
        {
            int iw = WaterIdx();
            Assert.True(iw >= 0, "компонент «Вода» не найден");
            double RunCellTemp(double k)
            {
                var src = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "КРТ-гор", X = 0, Y = 0, Pressure = 4.0, Temperature = 90.0 };
                src.Composition[iw] = 100; src.EnsureDefaultNozzles();
                var tank = new SceneObject { Kind = ObjectKind.Tank, Name = "Емкость-Т1", X = 300, Y = 0, LiquidLevel = 0.5, GasPressure = 1.0, Temperature = 90.0, VesselDiameter = 1.5, VesselLength = 3.75 };
                tank.Composition = new List<double>(new double[ComponentLibrary.MaxComponents]);
                tank.LiquidComposition = new List<double>(new double[ComponentLibrary.MaxComponents]);
                tank.VaporComposition = new List<double>(new double[ComponentLibrary.MaxComponents]);
                tank.Composition[iw] = 100; tank.LiquidComposition[iw] = 100;
                tank.HeatLossCoeff = k;
                // Tank/Separator НЕ получают дефолтных штуцеров из EnsureDefaultNozzles —
                // только из редактора (как TankStationInvariantTests): «верх»/«низ».
                tank.Nozzles = new List<Nozzle>();
                tank.Nozzles.Add(new Nozzle { Name = "верх", Role = NozzleRole.Generic, HeightFrac = 0.95 });
                tank.Nozzles.Add(new Nozzle { Name = "низ", Role = NozzleRole.Generic, HeightFrac = 0.05 });
                var sink = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "КРТ-сток", X = 700, Y = 0, Pressure = 1.0, Temperature = 20.0 };
                sink.Composition[iw] = 100; sink.EnsureDefaultNozzles();
                var nzIn = tank.Nozzles.First(n => n.Name == "верх");
                var nzOut = tank.Nozzles.First(n => n.Name == "низ");
                var cIn = new SceneConnection { Name = "Приток", FromId = src.Id, ToId = tank.Id, FromPort = "main", ToPort = nzIn.Name, Diameter = 0.1, Length = 100.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
                var cOut = new SceneConnection { Name = "Слив", FromId = tank.Id, ToId = sink.Id, FromPort = nzOut.Name, ToPort = "main", Diameter = 0.1, Length = 50.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
                var objs = new List<SceneObject> { src, tank, sink };
                var conns = new List<SceneConnection> { cIn, cOut };
                var state = new SimulationState();
                HydraulicResult r = null;
                for (int t = 1; t <= 800; t++)
                {
                    r = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
                    Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
                }
                return state.CellTemperatures.TryGetValue(tank.Id, out double tc) ? tc : double.NaN;
            }
            double tK0 = RunCellTemp(0.0);
            double tK100 = RunCellTemp(100.0);
            Assert.True(!double.IsNaN(tK0) && !double.IsNaN(tK100), $"температуры ячеек не получены: k0={tK0}, k100={tK100}");
            Assert.True(tK0 - tK100 >= 3.0,
                $"k=0 не отличается от k=100 (UA-блок не пропускается при нуле?): T(k=0)={tK0:0.##} °C, T(k=100)={tK100:0.##} °C");
        }

        private static ProjectData MakeProjectWithZero(double heatLoss, bool setFlag)
        {
            var od = new ObjectData
            {
                Id = 1, Kind = (int)ObjectKind.Tank, Name = "Ёмкость-Т2",
                HeatLossCoeff = heatLoss, HeatLossCoeffSet = setFlag,
            };
            var pd = new ProjectData();
            pd.Objects.Add(od);
            return pd;
        }

        private static string RoundTripJson(ProjectData pd, out ProjectData back, string tag)
        {
            string path = Path.Combine(Path.GetTempPath(), "budcad_b6_" + tag + "_" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                ProjectSerializer.Save(path, pd);
                string json = File.ReadAllText(path);
                back = ProjectSerializer.Load(path);
                return json;
            }
            finally { try { File.Delete(path); } catch { } }
        }

        // ─── T2: флаг попадает в ТЕКСТ json и переживает round-trip ───
        [Fact]
        public void T2_HeatLossSetFlag_SerializedExplicitlyAndRoundTrips()
        {
            var pd = MakeProjectWithZero(0.0, true);
            ProjectData back;
            string json = RoundTripJson(pd, out back, "t2");
            // точный диагноз: «не записан» и «записан, но теряется при чтении» — разные дефекты.
            Assert.Contains("HeatLossCoeffSet", json);
            Assert.NotNull(back);
            var od = back.Objects.FirstOrDefault(o => o.Id == 1);
            Assert.NotNull(od);
            Assert.True(od.HeatLossCoeffSet, "флаг HeatLossCoeffSet=true потерян при round-trip");
            Assert.Equal(0.0, od.HeatLossCoeff, 9);
        }

        // ─── T3: старый файл (поля нет в тексте) — парсер не падает, флаг=false ───
        [Fact]
        public void T3_OldFileWithoutFlagField_DeserializesWithFlagFalse()
        {
            var pd = MakeProjectWithZero(0.0, true);
            ProjectData tmp;
            string json = RoundTripJson(pd, out tmp, "t3");
            // вырезаем строку флага — имитация файла, сохранённого ДО Блока 6
            var lines = json.Split('\n').Where(l => !l.Contains("HeatLossCoeffSet")).ToList();
            string oldJson = string.Join("\n", lines);
            Assert.DoesNotContain("HeatLossCoeffSet", oldJson);
            string path = Path.Combine(Path.GetTempPath(), "budcad_b6_t3_" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                File.WriteAllText(path, oldJson);
                ProjectData back = ProjectSerializer.Load(path); // падать не должна
                var od = back.Objects.First(o => o.Id == 1);
                Assert.False(od.HeatLossCoeffSet, "в старом файле (поля нет) флаг обязан быть false → миграция 10.0");
                Assert.Equal(0.0, od.HeatLossCoeff, 9);
            }
            finally { try { File.Delete(path); } catch { } }
        }
    }
}
