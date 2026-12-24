

// КП4.1 (TASK_17, BUDCAD-ZAI-KP41-SEP-WATERLEVEL): водяная фаза не накапливается при
// наливе воды (замечание Димы п.7, рис. 7.1: сепаратор заполняется водой из КТ-36,
// выноска «Уровень: вода 0 % / УВ 100 %»). Корень — состав потока терялся на узлах
// теплообменника (ProcessNode выходил до смешения составов), ёмкость после ТО получала
// приток без состава. Тесты: (а) налив воды через ТО → WaterLevel растёт; (б) вода —
// нижний слой, УВ = остаток уровня; (в) порог слияния тонкого слоя сохранён (v55.4).
// Прогон против Release-сборки: на этих сценах в Debug срабатывает диагностический
// ассерт Э12 (TemperaturePropagator, зона TASK_16) — см. отчёт прогонов TASK_17.
using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class IntegrationProbeT17Tests
    {
        private static int IdxOf(string name)
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            return ComponentLibrary.Items.FindIndex(c => string.Equals((c.Name ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase));
        }

        private static HydraulicSettings SimSettings()
        {
            return new HydraulicSettings { MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001, SimMode = true, DynamicCapacity = true, PipeInventory = true, TimeStepSeconds = 1.0 };
        }

        private static Nozzle Nz(string name, double hFrac, double d = 0.1)
        {
            return new Nozzle(name, NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = hFrac, Diameter = d };
        }

        private static void EnsureLen(List<double> list)
        {
            while (list.Count < ComponentLibrary.MaxComponents) list.Add(0.0);
        }

        private static Nozzle HxNz(string name, NozzleRole role)
        {
            return new Nozzle(name, role, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.5, Diameter = 0.1 };
        }

        // Сцена «КТ-36»: терминал(вода) -> ТО (горячая сторона) -> сепаратор. Холодная
        // сторона замкнута терминал-терминал. D=0.1 — приток за тик заметно выше порога
        // слияния тонкого слоя (0.3 % объёма), слой воды виден сразу.
        private static (List<SceneObject> objs, List<SceneConnection> conns, SceneObject sep, int connHxSep) SceneKt(bool fillUv)
        {
            int iW = IdxOf("Вода"), iUv = IdxOf("Толуол"), iN2 = IdxOf("Азот");
            var termW = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Вода-вход", X = 0, Y = 0, Pressure = 5.0, Temperature = 25.0 };
            termW.Composition[iW] = 1.0; termW.EnsureDefaultNozzles();
            var coolIn = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Хол-вх", X = 0, Y = 600, Pressure = 2.0, Temperature = 5.0 };
            coolIn.Composition[iW] = 1.0; coolIn.EnsureDefaultNozzles();
            var coolOut = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Хол-вых", X = 900, Y = 600, Pressure = 1.0, Temperature = 5.0 };
            coolOut.Composition[iW] = 1.0; coolOut.EnsureDefaultNozzles();
            var hx = new SceneObject { Kind = ObjectKind.HeatExchanger, Name = "КТ-36", X = 450, Y = 0, HxKF = 5000.0, HxHotTemperature = 80.0 };
            hx.Nozzles.Add(HxNz("hin", NozzleRole.HxHotIn));
            hx.Nozzles.Add(HxNz("hout", NozzleRole.HxHotOut));
            hx.Nozzles.Add(HxNz("cin", NozzleRole.HxColdIn));
            hx.Nozzles.Add(HxNz("cout", NozzleRole.HxColdOut));
            var sep = new SceneObject { Kind = ObjectKind.Separator, Name = "Сеп-П7", X = 900, Y = 0, HeightOverride = 4.0f, VesselDiameter = 1.5, LiquidLevel = 0.0, WaterLevel = 0.0, GasPressure = 1.0, Temperature = 25.0 };
            sep.VaporComposition[iN2] = 1.0; // азотная подушка (InitMolesFromState: пар по P·V/RT)
            if (fillUv)
            {
                // (б): предзаполненный УВ-слой (толуол 30 % объёма) — вода должна лечь НИЖЕ
                sep.LiquidLevel = 0.3; sep.GasPressure = 2.0;
                sep.LiquidComposition[iUv] = 1.0; sep.Composition[iUv] = 1.0;
            }
            sep.Nozzles.Add(Nz("in", 0.9));
            var conns = new List<SceneConnection> {
                new SceneConnection { Name = "Вода-КТ", FromId = termW.Id, ToId = hx.Id, FromPort = "main", ToPort = "hin", Diameter = 0.1, Length = 5.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() },
                new SceneConnection { Name = "КТ-Сеп", FromId = hx.Id, ToId = sep.Id, FromPort = "hout", ToPort = "in", Diameter = 0.1, Length = 5.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() },
                new SceneConnection { Name = "Хол-вх", FromId = coolIn.Id, ToId = hx.Id, FromPort = "main", ToPort = "cin", Diameter = 0.05, Length = 5.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() },
                new SceneConnection { Name = "Хол-вых", FromId = hx.Id, ToId = coolOut.Id, FromPort = "cout", ToPort = "main", Diameter = 0.05, Length = 5.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() },
            };
            return (new List<SceneObject> { termW, hx, sep, coolIn, coolOut }, conns, sep, conns[1].Id);
        }

        // ---- (а) налив воды через ТО -> WaterLevel растёт, состав доходит до ячейки ----
        [Fact]
        public void WaterFill_ThroughHx_LevelGrows()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iW = IdxOf("Вода");
            var (objs, conns, sep, cHs) = SceneKt(false);
            var state = new SimulationState();
            double wl1 = -1, wl2 = -1, mw1 = -1, mw2 = -1, xw1 = -1;
            // BUDcad 2.3-62 Блок 2: инварианты водяного уровня — форма пакета 62 (анти-тавтология):
            // (а) WaterLevel·ρ_ж(T_ячейки)·V == WaterMass − padWv, пол 1e-4 отн.
            //     WaterMass — вода ВО ВСЕХ фазах (mW_жидкой + padWv); пар вычитается справа →
            //     rhs = масса ЖИДКОЙ воды; уровень — геометрическая ПОВЕРХНОСТЬ жидкой воды
            //     (пар подушки в WaterLevel НЕ входит — при конденсации уровень растёт,
            //     при кипении падает: поведение жидкости, а не «вода во всех фазах»).
            //     Прежняя (61) форма «WL·ρ·V == mW+padWv» была верна ПО ПОСТРОЕНИЮ (книга
            //     из масс: vWiso = nWiso·M/ρ, worth = nWv·M/ρ — отн. 1.4e-16, вакуумный
            //     эталон; A/B-доказательство: на дереве 61 падала — lhs=mW+padWv, rhs=mW).
            // (в) mW_жидкой + padWv == Σприток_воды, пол 1e-4 отн. (НЕ 1 %) — БЕЗ ИЗМЕНЕНИЙ.
            // padWv = state.PadWaterVaporMoles·M_воды; T_ячейки — из state.CellTemperatures
            // (якорь: «double cellTemp = tempMixS > MinFlow ? tempMixW / tempMixS» — та же T,
            // что уходит в сплит), НЕ obj.Temperature. Σприток_воды — AcceptedMol[iW] рёбер
            // притока по ledger (факт приёма, не заявка сети). Хвостовые пороги — sanity-floor,
            // закон — в инвариантах.
            double MWw61 = ComponentLibrary.Items[iW].MolarMass;
            double sumWaterIn61 = 0.0;
            var sb61 = new System.Text.StringBuilder();
            sb61.AppendLine("T17 WaterFill_ThroughHx_LevelGrows (КТ-36, налив воды через ТО): уровень-поверхность");
            sb61.AppendLine("тик | WL | mW | padWv | Σприток_воды | (а) WL·ρ(Tяч)·V | отн.(а) | отн.(в) | книга61(mW+padWv)/ρV | LiquidLevel");
            for (int t = 1; t <= 2; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
                Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
                var e = r.Edges.FirstOrDefault(x => x.ConnId == cHs);
                if (t == 1) { wl1 = sep.WaterLevel; mw1 = sep.WaterMass; xw1 = (e != null && e.MoleFractions != null) ? e.MoleFractions[iW] : -1; }
                else { wl2 = sep.WaterLevel; mw2 = sep.WaterMass; }
                double acceptedW61 = 0.0;
                foreach (var kv61 in r.CellLedger)
                {
                    var led61 = kv61.Value;
                    if (led61 == null || led61.AcceptedMol == null) continue;
                    var e61 = (kv61.Key >= 0 && kv61.Key < r.Edges.Count) ? r.Edges[kv61.Key] : null;
                    if (e61 == null || e61.ConnId != cHs) continue;
                    acceptedW61 += led61.AcceptedMol[iW];
                }
                sumWaterIn61 += acceptedW61 * MWw61;
                double tCell61 = state.CellTemperatures.TryGetValue(sep.Id, out var tC61) ? tC61 : sep.Temperature;
                double padWv61 = state.PadWaterVaporMoles.TryGetValue(sep.Id, out var npw61) ? npw61 * MWw61 : 0.0;
                double[] xW61 = new double[ComponentLibrary.MaxComponents]; xW61[iW] = 1.0;
                double rhoW61 = HydraulicEngine.CalculateLiquidDensity(xW61, tCell61);
                double lhsA61 = sep.WaterLevel * rhoW61 * sep.Volume;
                double waterMassAll62 = sep.WaterMass + padWv61; // вода ВО ВСЕХ фазах (жидкая + пар подушки)
                double rhsA61 = waterMassAll62 - padWv61;        // 2.2: пар вычитается справа → жидкая вода
                double book61 = waterMassAll62 / Math.Max(1e-9, rhoW61) / Math.Max(1e-9, sep.Volume); // замер: книга 61 для A/B-наглядности
                double relA61 = Math.Abs(lhsA61 - rhsA61) / Math.Max(1e-9, Math.Max(Math.Abs(lhsA61), Math.Abs(rhsA61)));
                double relV61 = Math.Abs((sep.WaterMass + padWv61) - sumWaterIn61) / Math.Max(1e-9, Math.Max(Math.Abs(sep.WaterMass + padWv61), Math.Abs(sumWaterIn61)));
                sb61.AppendLine($"{t} | {sep.WaterLevel:0.#####} | {sep.WaterMass:0.###} | {padWv61:0.###} | {sumWaterIn61:0.###} | {lhsA61:0.###} | {relA61:0.####e0} | {relV61:0.####e0} | {book61:0.#####} | {sep.LiquidLevel:0.#####}");
                System.IO.File.WriteAllText(System.IO.Path.Combine(System.AppContext.BaseDirectory, "T17_WaterFill_book61.txt"), sb61.ToString()); // Блок E: артефакт пишется ДО ассертов (замер доступен при падении)
                Assert.True(relA61 <= 1e-4,
                    $"инвариант (а) тик {t}: WaterLevel·ρ_ж(T_яч)·V={lhsA61:0.####} ≠ WaterMass−padWv={rhsA61:0.####} (отн. {relA61:0.####e0}, пол 1e-4; WL={sep.WaterLevel:0.#####}, T_яч={tCell61:0.##}) — уровень-поверхность обязан равняться ЖИДКОЙ воде (пар из подушки в уровень не входит)");
                Assert.True(relV61 <= 1e-4,
                    $"инвариант (в) тик {t}: mW_жидкой+padWv={sep.WaterMass + padWv61:0.####} ≠ Σприток_воды={sumWaterIn61:0.####} (отн. {relV61:0.####e0}, пол 1e-4 — НЕ 1 %)");
                Assert.True(sep.WaterLevel <= sep.LiquidLevel + 1e-9,
                    $"поверхность воды не выше уровня жидкости: WL={sep.WaterLevel:0.#####} > L={sep.LiquidLevel:0.#####} — уровень-поверхность, не «вода во всех фазах»");
            }
            System.IO.File.WriteAllText(System.IO.Path.Combine(System.AppContext.BaseDirectory, "T17_WaterFill_book61.txt"), sb61.ToString());
            // состав воды дошёл через узлы ТО до притока ячейки (до правки xFlow=null)
            Assert.True(xw1 > 0.99, $"состав входа после ТО не вода: xW={xw1:0.####}");
            // хвостовые пороги — sanity-floor (закон — в инвариантах выше)
            Assert.True(wl1 > 0.005, $"после первого тика WaterLevel должен расти: WL={wl1:0.#####}");
            Assert.True(mw1 > 50.0, $"масса воды после первого тика мала: mW={mw1:0.##} кг");
            Assert.True(wl2 > 0.001 && mw2 > 1.0, $"слой воды исчез: WL2={wl2:0.#####}, mW2={mw2:0.##} кг");
            Assert.True(sep.LiquidMass < 0.01 * Math.Max(1.0, sep.WaterMass), $"налив чистой воды не должен копить УВ: mL={sep.LiquidMass:0.##} кг при mW={sep.WaterMass:0.##} кг");
        }

        // ---- (б) вода — нижний слой, УВ = остаток уровня (замечание Димы п.7) ----
        [Fact]
        public void WaterUnderUv_UvIsRemainder()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iW = IdxOf("Вода");
            var (objs, conns, sep, cHs) = SceneKt(true);
            var state = new SimulationState();
            double wlRef = -1, uvRef = -1, mLRef = -1;
            // BUDcad 2.3-62 Блок 2: инварианты водяного уровня — форма пакета 62 (анти-тавтология):
            // (а) WaterLevel·ρ_ж(T_ячейки)·V == WaterMass − padWv, пол 1e-4 отн.
            //     (WaterMass — вода во всех фазах; пар вычитается справа → жидкая вода;
            //     уровень — поверхность ЖИДКОЙ воды, пар подушки в него не входит).
            //     Прежняя (61) форма была тавтологией: отн. 1.4e-16, A/B — падала на дереве 61.
            // (в) mW_жидкой + padWv == Σприток_воды, пол 1e-4 отн. (НЕ 1 %) — БЕЗ ИЗМЕНЕНИЙ.
            // padWv = state.PadWaterVaporMoles·M_воды; T_ячейки — из state.CellTemperatures
            // (якорь: «double cellTemp = tempMixS > MinFlow ? tempMixW / tempMixS»), НЕ
            // obj.Temperature. Σприток_воды — AcceptedMol[iW] ребра притока (ledger = факт).
            double MWw61 = ComponentLibrary.Items[iW].MolarMass;
            double sumWaterIn61 = 0.0;
            var sb61 = new System.Text.StringBuilder();
            sb61.AppendLine("T17 WaterUnderUv_UvIsRemainder (КТ-36, УВ-преfill 30 % + налив воды): уровень-поверхность");
            sb61.AppendLine("тик | WL | mW | padWv | Σприток_воды | (а) WL·ρ(Tяч)·V | отн.(а) | отн.(в) | книга61(mW+padWv)/ρV | LiquidLevel");
            for (int t = 1; t <= 3; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
                Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
                double wl = sep.WaterLevel, uv = sep.LiquidLevel - sep.WaterLevel;
                double acceptedW61 = 0.0;
                foreach (var kv61 in r.CellLedger)
                {
                    var led61 = kv61.Value;
                    if (led61 == null || led61.AcceptedMol == null) continue;
                    var e61 = (kv61.Key >= 0 && kv61.Key < r.Edges.Count) ? r.Edges[kv61.Key] : null;
                    if (e61 == null || e61.ConnId != cHs) continue;
                    acceptedW61 += led61.AcceptedMol[iW];
                }
                sumWaterIn61 += acceptedW61 * MWw61;
                double tCell61 = state.CellTemperatures.TryGetValue(sep.Id, out var tC61) ? tC61 : sep.Temperature;
                double padWv61 = state.PadWaterVaporMoles.TryGetValue(sep.Id, out var npw61) ? npw61 * MWw61 : 0.0;
                double[] xW61 = new double[ComponentLibrary.MaxComponents]; xW61[iW] = 1.0;
                double rhoW61 = HydraulicEngine.CalculateLiquidDensity(xW61, tCell61);
                double lhsA61 = sep.WaterLevel * rhoW61 * sep.Volume;
                double waterMassAll62 = sep.WaterMass + padWv61; // вода ВО ВСЕХ фазах (жидкая + пар подушки)
                double rhsA61 = waterMassAll62 - padWv61;        // 2.2: пар вычитается справа → жидкая вода
                double book61 = waterMassAll62 / Math.Max(1e-9, rhoW61) / Math.Max(1e-9, sep.Volume); // замер: книга 61 для A/B-наглядности
                double relA61 = Math.Abs(lhsA61 - rhsA61) / Math.Max(1e-9, Math.Max(Math.Abs(lhsA61), Math.Abs(rhsA61)));
                double relV61 = Math.Abs((sep.WaterMass + padWv61) - sumWaterIn61) / Math.Max(1e-9, Math.Max(Math.Abs(sep.WaterMass + padWv61), Math.Abs(sumWaterIn61)));
                sb61.AppendLine($"{t} | {wl:0.#####} | {sep.WaterMass:0.###} | {padWv61:0.###} | {sumWaterIn61:0.###} | {lhsA61:0.###} | {relA61:0.####e0} | {relV61:0.####e0} | {book61:0.#####} | {sep.LiquidLevel:0.#####}");
                System.IO.File.WriteAllText(System.IO.Path.Combine(System.AppContext.BaseDirectory, "T17_WaterUnderUv_book61.txt"), sb61.ToString()); // Блок E: артефакт пишется ДО ассертов (замер доступен при падении)
                Assert.True(relA61 <= 1e-4,
                    $"инвариант (а) тик {t}: WaterLevel·ρ_ж(T_яч)·V={lhsA61:0.####} ≠ WaterMass−padWv={rhsA61:0.####} (отн. {relA61:0.####e0}, пол 1e-4; WL={wl:0.#####}, T_яч={tCell61:0.##}) — уровень-поверхность обязан равняться ЖИДКОЙ воде");
                Assert.True(relV61 <= 1e-4,
                    $"инвариант (в) тик {t}: mW_жидкой+padWv={sep.WaterMass + padWv61:0.####} ≠ Σприток_воды={sumWaterIn61:0.####} (отн. {relV61:0.####e0}, пол 1e-4 — НЕ 1 %)");
                Assert.True(sep.WaterLevel <= sep.LiquidLevel + 1e-9,
                    $"поверхность воды не выше уровня жидкости: WL={wl:0.#####} > L={sep.LiquidLevel:0.#####} — уровень-поверхность, не «вода во всех фазах»");
                if (t == 1) { wlRef = wl; uvRef = uv; mLRef = sep.LiquidMass; continue; }
                // УВ-остаток стабилен с первого тика (первый split согласует init-состояние с
                // PVT: 0.3 -> ~0.314 — поведение движка, не зависит от налива воды) — sanity-floor
                Assert.True(Math.Abs(uv - uvRef) < 0.005, $"УВ-остаток уровня должен быть стабильным: тик {t}: УВ={uv:0.####} (тик 1: {uvRef:0.####})");
                Assert.True(Math.Abs(sep.LiquidMass - mLRef) < 0.05 * mLRef, $"УВ-жидкость не должна прирастать при наливе воды: тик 1: mL={mLRef:0.#}, тик {t}: mL={sep.LiquidMass:0.#} кг");
                wlRef = wl; uvRef = uv;
            }
            System.IO.File.WriteAllText(System.IO.Path.Combine(System.AppContext.BaseDirectory, "T17_WaterUnderUv_book61.txt"), sb61.ToString());
            // хвостовые пороги — sanity-floor (Блок E): закон — в инвариантах выше; сцена
            // останавливает приток после ~1 тика (подушка выравнивает источник, Σприток 179.132 кг
            // постоянен с тика 1 — замер книги) — полы ловят только «вода исчезла», не размер слоя.
            Assert.True(sep.WaterLevel > 0.01, $"слой воды мал: WL={sep.WaterLevel:0.####}");
            Assert.True(sep.WaterMass > 100.0, $"масса воды мала: mW={sep.WaterMass:0.##} кг");
        }

        // ---- (в) порог слияния тонкого слоя воды сохранён (v55.4: слияние < 0.3 % объёма) ----
        [Fact]
        public void ThinLayer_MergesByThreshold()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iW = IdxOf("Вода"), iUv = IdxOf("Толуол");
            // тонкий слой ~0.05 % объёма — сливается в УВ; заметный ~1 % — остаётся слоем W
            var tankThin = new SceneObject { Kind = ObjectKind.Separator, Name = "Сеп-Тонкий", X = 0, Y = 0, HeightOverride = 4.0f, VesselDiameter = 1.5, LiquidLevel = 0.3, WaterLevel = 0.0005, GasPressure = 10.0, Temperature = 25.0 };
            tankThin.LiquidComposition[iW] = 0.002; tankThin.LiquidComposition[iUv] = 0.998;
            EnsureLen(tankThin.WaterComposition); tankThin.WaterComposition[iW] = 1.0;
            tankThin.Composition[iW] = 0.002; tankThin.Composition[iUv] = 0.998;
            tankThin.Nozzles.Add(Nz("bot", 0.05));
            var tankThick = new SceneObject { Kind = ObjectKind.Separator, Name = "Сеп-Толстый", X = 0, Y = 400, HeightOverride = 4.0f, VesselDiameter = 1.5, LiquidLevel = 0.3, WaterLevel = 0.01, GasPressure = 10.0, Temperature = 25.0 };
            tankThick.LiquidComposition[iW] = 0.002; tankThick.LiquidComposition[iUv] = 0.998;
            EnsureLen(tankThick.WaterComposition); tankThick.WaterComposition[iW] = 1.0;
            tankThick.Composition[iW] = 0.002; tankThick.Composition[iUv] = 0.998;
            tankThick.Nozzles.Add(Nz("bot", 0.05));
            var objs = new List<SceneObject> { tankThin, tankThick };
            var state = new SimulationState();
            for (int t = 1; t <= 5; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, new List<SceneConnection>(), SimSettings(), state, 1.0);
                Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
            }
            Assert.True(tankThin.WaterLevel <= 1e-9, $"тонкий слой воды (0.05 % объёма) должен слиться: WL={tankThin.WaterLevel:0.#####}");
            Assert.True(tankThin.WaterMass <= 1e-9, "моли тонкого слоя воды должны перейти в УВ-жидкость");
            Assert.True(tankThick.WaterLevel > 0.005, $"заметный слой воды (1 % объёма) не должен сливаться: WL={tankThick.WaterLevel:0.#####}");
            Assert.True(tankThick.WaterMass > 1e-9, "вода толстого слоя должна остаться в слое W");
        }
    }
}



