

// Эталоны: п.94 полунеявный шаг T в CSTR (без осцилляций при жёстких потерях),
// п.97 LRU flash-кэша, п.98 кэш B4 при ПИД (10 тиков крана → 1 пересборка, R обновляется),
// п.110 кривая ЧРП «Реалистичная».
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class IntegrationProbeV5517Tests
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

        // ---- п.94: полунеявный шаг T — без осцилляций при жёстких потерях ----
        [Fact]
        public void CSTR_ImplicitLoss_NoOscillation()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iW = IdxOf("Вода");
            var rx = new SceneObject { Kind = ObjectKind.Reactor, Name = "Р-94", X = 0, Y = 0, VolumeOverride = 5.0, Temperature = 200.0 };
            rx.Composition[iW] = 1.0;
            rx.Nozzles.Add(Nz("in", 0.3)); rx.Nozzles.Add(Nz("out", 0.5));
            // Жёсткие потери: UA большой относительно теплоёмкости воды в 5 м³ → при явном
            // Эйлере dt·UA/C > 1 — T осциллировала ±50K вокруг равновесия; полунеявный — монотонный.
            rx.HeatLossCoeff = 2e6; // UA = k·4.84·V^(2/3) ≈ 2.8e7 Вт/К → dt·UA/C ≈ 1.35 — жёсткие потери
            rx.Reactions.Add(new ReactorReaction { FromIndex = iW, ToIndex = (iW + 1) % ComponentLibrary.MaxComponents, ArrA = 1e-3, Ea = 100.0, Order = 1.0, DHr = 1.0, XMax = 1.0 });
            var feed = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Сырьё-94", X = 0, Y = 300, Pressure = 3.0, Temperature = 25.0 };
            feed.Composition[iW] = 1.0; feed.EnsureDefaultNozzles();
            var sink = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Сток-94", X = 900, Y = 0, Pressure = 1.0, Temperature = 25.0 };
            sink.Composition[iW] = 1.0; sink.EnsureDefaultNozzles();
            var cIn = new SceneConnection { Name = "Приток", FromId = feed.Id, ToId = rx.Id, FromPort = "main", ToPort = "in", Diameter = 0.1, Length = 5.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var cOut = new SceneConnection { Name = "Отток", FromId = rx.Id, ToId = sink.Id, FromPort = "out", ToPort = "main", Diameter = 0.1, Length = 5.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var objs = new List<SceneObject> { rx, feed, sink };
            var conns = new List<SceneConnection> { cIn, cOut };
            var state = new SimulationState();
            double tPrev = 25.0;
            int flips = 0;
            for (int t = 1; t <= 12; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
                Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
                double tCur = state.CellTemperatures.TryGetValue(rx.Id, out double v94) ? v94 : 25.0;
                double step = tCur - tPrev;
                if (t > 4 && tPrev * step < 0 && Math.Abs(step) > 0.01) flips++; // первые 3 тика — переходные (инициализация ячейки)
                Assert.True(Math.Abs(step) <= 55.0, $"шаг T {step:0.##} K за тик (кламп ±50) — жёсткость не гасится");
                tPrev = tCur;
            }
            // Осцилляций нет: знак шага не меняется чаще, чем один раз (выход на равновесие)
            Assert.True(flips <= 1, $"T осциллирует: смен знака шага = {flips} за 12 тиков");
        }

        // ---- п.97: LRU flash-кэша ----
        [Fact]
        public void FlashCache_LruBounded()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iW = IdxOf("Вода");
            var mix = new double[Math.Max(4, ComponentLibrary.Items.Count)];
            mix[iW] = 0.7;
            if (mix.Length > 1) mix[(iW + 1) % mix.Length] = 0.3;
            double s97 = mix.Sum(); for (int i = 0; i < mix.Length; i++) mix[i] /= s97;
            FlashEngine.ClearFlashCache();
            // 12000 уникальных ключей (по T) — кэш не должен превысить лимит 8192
            for (int i = 0; i < 12000; i++)
            {
                var r = FlashEngine.FlashFor(mix, 1.0, 20.0 + i * 0.001);
                Assert.True(r != null, "flash вернул null");
            }
            Assert.True(FlashEngine.FlashCacheCount <= 8192,
                $"LRU не держит ёмкость: {FlashEngine.FlashCacheCount} записей > 8192");
            // Повторный вызов свежего ключа — попадание (LRU работает, не «очистка всего»)
            FlashEngine.ClearFlashCache();
            for (int i = 0; i < 8190; i++) FlashEngine.FlashFor(mix, 1.0, 20.0 + i * 0.001);
            long hits0 = FlashEngine.FlashCacheHits;
            FlashEngine.FlashFor(mix, 1.0, 20.0);
            Assert.True(FlashEngine.FlashCacheHits > hits0, "после заполнения кэша свежий повтор должен быть HIT");
        }

        // ---- п.98: кэш B4 при ПИД — 10 тиков крана → 1 пересборка, R обновляется ----
        [Fact]
        public void Fingerprint_NoRebuildDuringActuatorMotion()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iW = IdxOf("Вода");
            var src = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Источник", X = 0, Y = 0, Pressure = 5.0, Temperature = 25.0 };
            src.Composition[iW] = 1.0; src.EnsureDefaultNozzles();
            var sink = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Сток", X = 900, Y = 0, Pressure = 1.0, Temperature = 25.0 };
            sink.Composition[iW] = 1.0; sink.EnsureDefaultNozzles();
            var valve = new ArmatureFitting { Name = "Кран-98", Zeta = 5.0, Open = 0.2, ActualOpen = 0.2 };
            var c1 = new SceneConnection { Name = "Линия", FromId = src.Id, ToId = sink.Id, FromPort = "main", ToPort = "main", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02,
                Branches = new List<ArmatureBranch> { new ArmatureBranch { FromNode = 0, ToNode = 1, Fittings = new List<ArmatureFitting> { valve } } } };
            var objs = new List<SceneObject> { src, sink };
            var conns = new List<SceneConnection> { c1 };
            var state = new SimulationState();
            long rebuilds0 = HydraulicEngine.NetworkRebuilds;
            double rFirst = double.NaN;
            for (int t = 1; t <= 10; t++)
            {
                valve.Open = Math.Min(1.0, 0.2 + t * 0.05); // v55.17: двигаем ЗАДАНИЕ — ActualOpen догоняет приводом (как при ПИД)
                var r = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
                Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
                var e98 = r.Edges.First(e => e.ConnId == c1.Id);
                // v58.8.7: запись /tmp удалена (захардкоженный путь)
                if (t == 1) rFirst = e98.R;
            }
            long rebuilds = HydraulicEngine.NetworkRebuilds - rebuilds0;
            // До п.98: пересборка КАЖДЫЙ тик (10); после — только первая (спека не менялась)
            Assert.True(rebuilds <= 2, $"сеть пересобирается при движении привода: {rebuilds} раз за 10 тиков (нейтрализация кэша B4)");
            // R обновился в refresh: R при 70 % меньше R при 25 % (ζ крана растёт при закрытии)
            var resLast = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
            double rLast = resLast.Edges.First(e => e.ConnId == c1.Id).R;
            Assert.True(rLast < rFirst * 0.999,
                $"R крана не обновляется при движении привода: R(открытие↑)={rLast:0.###e0} ≥ R(открытие↓)={rFirst:0.###e0}");
        }

        // ---- п.110: кривая ЧРП «Реалистичная» ----
        [Fact]
        public void PumpDutyCurve_Realistic()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iW = IdxOf("Вода");
            var sink = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Сток", X = 900, Y = 0, Pressure = 1.0, Temperature = 25.0 };
            sink.Composition[iW] = 1.0; sink.EnsureDefaultNozzles();

            (double q, SceneObject pump) Run(double duty, string curve)
            {
                var pump = new SceneObject { Kind = ObjectKind.Pump, Name = "Н-110", X = 450, Y = 0, PumpMaxFlow = 100.0, PumpMaxDp = 3.0, PumpRunning = true, PumpMinHeadPct = 1.0, PumpDutyPercent = duty, PumpDutyCurve = curve };
                pump.Nozzles.Add(new Nozzle("in", NozzleRole.PumpIn, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.5, Diameter = 0.1 });
                pump.Nozzles.Add(new Nozzle("out", NozzleRole.PumpOut, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.5, Diameter = 0.1 });
                // v58.9.135: источник = стоку по давлению. Прежние 5,0 бар против
                // стока 1,0 давали ВНЕШНИЙ перепад 4 бар при напоре насоса 3 бар —
                // насос пролетал насквозь, и закон ЧРП был ненаблюдаем (при 20 %
                // напор 143 Па против 372000 Па внешнего перепада). Закон оборотов
                // виден только когда насос САМ ведёт цепь. Пороги ассертов НЕ менялись.
                var src = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Ист-Н", X = 0, Y = 0, Pressure = 1.0, Temperature = 25.0 };
                src.Composition[iW] = 1.0; src.EnsureDefaultNozzles();
                var c0 = new SceneConnection { Name = "Всас", FromId = src.Id, ToId = pump.Id, FromPort = "main", ToPort = "in", Diameter = 0.1, Length = 5.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
                var c1 = new SceneConnection { Name = "Линия", FromId = pump.Id, ToId = sink.Id, FromPort = "out", ToPort = "main", Diameter = 0.1, Length = 5.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
                var state = new SimulationState();
                var r = HydraulicEngine.SimulateTick(new List<SceneObject> { src, pump, sink }, new List<SceneConnection> { c0, c1 }, SimSettings(), state, 1.0);
                Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
                double q = Math.Abs(r.Edges.First(e => e.IsPump).Q) * 3600.0;
                return (q, pump);
            }
            // Реалистичная кривая: 20 % ≈ мёртвая зона (~2 %), 60 % ≈ 42 %, 100 % = 100 %
            var (q20r, _) = Run(20.0, "Реалистичная");
            var (q100r, _) = Run(100.0, "Реалистичная");
            Assert.True(q20r < 0.12 * q100r, $"«Реалистичная» при 20 % не мёртвая: q={q20r:0.#} ≥ 12 % от q(100%)={q100r:0.#}");
            var (q60r, _) = Run(60.0, "Реалистичная");
            Assert.True(q60r > 2.5 * q20r, $"«Реалистичная» при 60 % не выше мёртвой зоны: q={q60r:0.#}");
            // Линейная: дефолт — совместимость (20 % → 20 %)
            var (q20l, _) = Run(20.0, "Линейная");
            var (q100l, _) = Run(100.0, "Линейная");
            Assert.True(q20l > 0.15 * q100l, "линейная кривая сломана: 20 % даёт < 15 % расхода");
            Assert.True(q20r < q20l * 0.8, "«Реалистичная» при 20 % должна заметно отличаться от линейной");
        }
    }
}



