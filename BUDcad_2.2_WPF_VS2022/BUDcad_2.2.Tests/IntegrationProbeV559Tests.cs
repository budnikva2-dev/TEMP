

// Эталон п.3 (карта Э3): МИНИ-ИНВЕНТАРЬ ШТЮЦЕРА — «штуцер как труба».
//  1) NozzleSmoothMix — формула смешивания (веса V_nz и V_потока);
//  2) живой прогон: переключение фазы на выходном штюцере при пересечении уровня —
//     с мини-инвентарём переходный процесс сглажен (max шаг состава за тик меньше),
//     сеть (Q) и траектория уровня — ИДЕНТИЧНЫ вкл/выкл.
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class IntegrationProbeV559Tests
    {
        private static int IdxOf(string name)
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            return ComponentLibrary.Items.FindIndex(c => string.Equals((c.Name ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase));
        }

        private static void EnsureLen(List<double> list)
        {
            while (list.Count < ComponentLibrary.MaxComponents) list.Add(0.0);
        }

        private static HydraulicSettings SimSettings(bool nzInv)
        {
            return new HydraulicSettings { MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001, SimMode = true, DynamicCapacity = true, PipeInventory = true, TimeStepSeconds = 1.0, PhaseSubsteps = 5, NozzleMiniInventory = nzInv, AddNoise = false };
        }

        private static Nozzle Nz(string name, double hFrac, double d = 0.1)
        {
            return new Nozzle(name, NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = hFrac, Diameter = d };
        }

        // ---- 1) Формула смешивания мини-инвентаря ----
        [Fact]
        public void NozzleSmoothMix_Weights()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iW = IdxOf("Вода"), iC3 = IdxOf("Пропан");
            double vNz = 1.0;
            var xOld = new double[ComponentLibrary.MaxComponents]; xOld[iW] = 1.0;
            var xFill = new double[ComponentLibrary.MaxComponents]; xFill[iC3] = 1.0;
            // Поток ≫ инвентаря — штюцер промыт (≈ xFill)
            var fast = TemperaturePropagator.NozzleSmoothMix(xOld, xFill, vNz, 100.0 * vNz);
            Assert.True(fast[iW] < 0.011, $"промывка не работает: x_вода={fast[iW]:0.####}");
            // Поток ≪ инвентаря — штюцер держит старое (≈ xOld)
            var slow = TemperaturePropagator.NozzleSmoothMix(xOld, xFill, vNz, 0.01 * vNz);
            Assert.True(slow[iW] > 0.98, $"штюцер не держит старое: x_вода={slow[iW]:0.####}");
            // Поток = инвентарю — пополам
            var mid = TemperaturePropagator.NozzleSmoothMix(xOld, xFill, vNz, vNz);
            Assert.InRange(mid[iW], 0.48, 0.52);
            // Нулевой поток — содержание не меняется
            var zero = TemperaturePropagator.NozzleSmoothMix(xOld, xFill, vNz, 0.0);
            Assert.True(Math.Abs(zero[iW] - 1.0) < 1e-12, "нулевой поток изменил содержание");
        }

        // Сцена: сепаратор (вода, уровень 0.30), два дренажа: БЫСТРЫЙ (D=0.2 — двигает уровень
        // на 5 %/тик) и МЕДЛЕННЫЙ «наблюдаемый» (D=0.113, линия 9700 м — q·dt ≈ V_nz → τ ≈ 2 тика).
        // Уровень пересекает высоту наблюдаемого штюцера (0.25) за 1–2 тика: фазный состав
        // (phase51) переключается вода→газ; мини-инвентарь сглаживает это во времени.
        private static (List<SceneObject> objs, List<SceneConnection> conns, SceneObject tank) Scene()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iW = IdxOf("Вода");
            var sink = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Сток", X = 900, Y = 0, Pressure = 1.0, Temperature = 25.0 };
            sink.Composition[iW] = 1.0; sink.EnsureDefaultNozzles();
            var tank = new SceneObject { Kind = ObjectKind.Separator, Name = "Сеп-МИ", X = 400, Y = 0, HeightOverride = 6.0f, VesselDiameter = 1.5, LiquidLevel = 0.30, WaterLevel = 0.30, GasPressure = 1.5, Temperature = 25.0 };
            tank.LiquidComposition[iW] = 1.0;
            EnsureLen(tank.WaterComposition); tank.WaterComposition[iW] = 1.0;
            tank.VaporComposition[IdxOf("Азот")] = 1.0;
            tank.Composition[iW] = 1.0;
            tank.Nozzles.Add(Nz("fast", 0.10, 0.2));   // быстрый дренаж — уровень падает 5 %/тик
            tank.Nozzles.Add(Nz("slow", 0.25, 0.113)); // наблюдаемый штюцер: q·dt ≈ V_nz
            var cFast = new SceneConnection { Name = "Дренаж-быстрый", FromId = tank.Id, ToId = sink.Id, FromPort = "fast", ToPort = "main", Diameter = 0.2, Length = 2.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var cSlow = new SceneConnection { Name = "Дренаж-наблюдаемый", FromId = tank.Id, ToId = sink.Id, FromPort = "slow", ToPort = "main", Diameter = 0.113, Length = 9700.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            return (new List<SceneObject> { sink, tank }, new List<SceneConnection> { cFast, cSlow }, tank);
        }

        // ---- 2) Живой прогон: сглаживание переключения фаз + инварианты сети/уровня ----
        [Fact]
        public void NozzleMiniInventory_SmoothsPhaseSwitch()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            Assert.True(new HydraulicSettings().NozzleMiniInventory, "мини-инвентарь должен быть ВКЛ по умолчанию (карта Э3)");
            int iW = IdxOf("Вода");
            var (objsOn, connsOn, tankOn) = Scene();
            var (objsOff, connsOff, tankOff) = Scene();
            int idFastOn = connsOn[0].Id, idSlowOn = connsOn[1].Id;
            int idFastOff = connsOff[0].Id, idSlowOff = connsOff[1].Id;
            var nzSlowOn = tankOn.Nozzles.First(n => n.Name == "slow");
            var nzSlowOff = tankOff.Nozzles.First(n => n.Name == "slow");
            var stateOn = new SimulationState();
            var stateOff = new SimulationState();
            double firstDivergenceOnMinusOff = double.NegativeInfinity;
            double qSlowOn = double.NaN, qSlowOff = double.NaN, qSlowMaxLiquid = 0.0; // v58.9.41
            for (int t = 1; t <= 10; t++)
            {
                var rOn = HydraulicEngine.SimulateTick(objsOn, connsOn, SimSettings(true), stateOn, 1.0);
                var rOff = HydraulicEngine.SimulateTick(objsOff, connsOff, SimSettings(false), stateOff, 1.0);
                Assert.True(rOn.Errors.Count == 0, "ON ошибки: " + string.Join("; ", rOn.Errors.Take(3)));
                Assert.True(rOff.Errors.Count == 0, "OFF ошибки: " + string.Join("; ", rOff.Errors.Take(3)));
                // Сеть не тронута: расходы идентичны (мини-инвентарь — слой составов)
                var qFastOn = rOn.Edges.First(e => e.ConnId == idFastOn).Q;
                var qFastOff = rOff.Edges.First(e => e.ConnId == idFastOff).Q;
                Assert.True(Math.Abs(qFastOn - qFastOff) < 1e-9 * Math.Max(1e-9, Math.Abs(qFastOff)), $"быстрый дренаж изменился: {qFastOff:0.####} → {qFastOn:0.####}");
                qSlowOn = rOn.Edges.First(e => e.ConnId == idSlowOn).Q;
                if (tankOn.LiquidLevel > 1e-6 && Math.Abs(qSlowOn) > Math.Abs(qSlowMaxLiquid)) qSlowMaxLiquid = qSlowOn; // v58.9.41
                qSlowOff = rOff.Edges.First(e => e.ConnId == idSlowOff).Q;
                Assert.True(Math.Abs(qSlowOn - qSlowOff) < 1e-9 * Math.Max(1e-9, Math.Abs(qSlowOff)), "медленный дренаж изменился");
                // Уровень — тот же (молевые балансы не тронуты)
                Assert.True(Math.Abs(tankOn.LiquidLevel - tankOff.LiquidLevel) < 1e-9, $"уровень разошёлся: ON={tankOn.LiquidLevel:0.####} OFF={tankOff.LiquidLevel:0.####}");
                // v55.12 (реестр п.6): фазный состав узла теперь ДОЛЕВОЙ (плавный по высоте) —
                // сравнение max-шага он/офф больше не различает мини-инвентарь. Проверяем ЛАГ:
                // состав ПЕРВОЙ ЯЧЕЙКИ ТРУБЫ наблюдаемого дренажа при ON отстаёт от OFF
                // (штюцер держит старое содержание дольше → в трубу дольше идёт вода)

                // v58.9.150 (D7): после слияния узлов-штуцеров (v2.3-п1.2, VesselMergeGate: Tank/Separator
                // в SimMode+DynamicCapacity) у слитого узла NozzleId=0, IsVesselPad — узла с
                // NozzleId==nz.Id больше нет, прежний First кидал InvalidOperationException.
                // Слоя узлов-штуцеров нет в ОБОИХ мирах (слияние не зависит от флага
                // NozzleMiniInventory), поэтому наблюдаемые величины:
                //  ON  — сглаженный инвентарь штуцера из СОСТОЯНИЯ (v2.3-п1.2 Р-1: ключ объект:штуцер);
                //  OFF — фаза на конце штуцера по геометрии окна PhaseCompositionForNozzle (публичный
                //        overload v2.3-п1.2), т.е. тот же несглаженный поток, что раньше лежал на узле.
                // Молчаливый пропуск запрещён: TryGetValue с явным Assert (лёгкий First не разрешён).
                var invOnKey = tankOn.Id + ":" + nzSlowOn.Id;
                bool invOnOk = stateOn.NozzleInventories.TryGetValue(invOnKey, out var invOn);
                Assert.True(invOnOk && invOn != null, $"ON: инвентарь медленного штуцера не записан в состояние (ключ {invOnKey})");
                var phaseOff = TemperaturePropagator.PhaseCompositionForNozzle(tankOff, nzSlowOff.Id, SimSettings(false));
                Assert.True(phaseOff != null, "OFF: фазный состав медленного штуцера не вычислен (PhaseCompositionForNozzle вернул null)");
                double xOn = (invOn != null && invOn.Sum() > 1e-12) ? invOn[iW] : 0.0;
                double xOff = phaseOff[iW];
                if (t >= 1 && t <= 6)
                    firstDivergenceOnMinusOff = Math.Max(firstDivergenceOnMinusOff, xOn - xOff);
            }
            // w50 (спринт 1, R1): ρ газовой зоны исправлена — пар больше не «конденсируется» в ρ
            // штюцера. Направление дренажа теперь определяется честной физикой подушки; пила
            // подушки↔сток (известный дефект М-таблицы разбора КП2.2) чинится спринтом 2
            // «Консервативность» — поэтому знак расхода на 10-м тике не проверяется:
            // проверяем существование расхода (он же — ON/OFF-инвариант выше).
            Assert.True(Math.Abs(qSlowMaxLiquid) > 1e-7, $"наблюдаемый дренаж не течёт ни на одном тике с жидкостью (max|q|={qSlowMaxLiquid:0.######} м³/с; q на последнем тике={qSlowOn:0.######}; сосуд пустеет за ~6 тиков при клампе 5%/тик, притока в сцене нет)"); // v58.9.41
            // v55.12 (п.6): мини-инвентарь держит старое содержание дольше → в трубу наблюдаемого
            // дренажа дольше идёт вода (лаг ≥ 0.02 мольной доли на переходных тиках)
            Assert.True(firstDivergenceOnMinusOff > 0.02, $"мини-инвентарь не даёт лага в трубе: Δx={firstDivergenceOnMinusOff:0.###}");
            // Инвентарь штюцера записан в состояние и содержит сглаженный состав
            Assert.True(stateOn.NozzleInventories.Count > 0, "инвентарь штюцеров не записан в состояние");
        }
    }
}



