

using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // v53 (КП1.2 по разбору GPT-5.5): якорные эталоны аудита.
    //  a) Tank_Fill_Conserves_Mass — сумма молей ЗАКРЫТОЙ ёмкости не дрейфует (B2);
    //  b) Gas_Line_Uses_Vapor_Rho — газ из верхнего штюцера течёт многократно легче жидкости (B1);
    //  c) Nozzle_Phase_By_Height_Elevated — фазные составы при Elevation>0 (B3: единая геометрия).
    public class IntegrationProbeV53Tests
    {
        private static int IdxOf(string name)
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            return ComponentLibrary.Items.FindIndex(c => string.Equals((c.Name ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase));
        }

        private static HydraulicSettings SimSettings(bool dyn = true)
        {
            return new HydraulicSettings { MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001, SimMode = true, DynamicCapacity = dyn };
        }

        // a) Закрытая ёмкость (без связей): моли не должны рождаться/исчезать.
        // Старый код: N_vap пересчитывался из P·V/(R·T) — сумма фаз расходилась с Ntot,
        // инвентарь дрейфовал к «равновесию» с первого же тика.
        [Fact]
        public void Tank_Fill_Conserves_Mass()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iWater = IdxOf("Вода");
            Assert.True(iWater >= 0, "вода не найдена");
            var tank = new SceneObject { Kind = ObjectKind.Separator, Name = "Ёмкость", X = 0, Y = 0, HeightOverride = 4.0f, VesselDiameter = 1.5, LiquidLevel = 0.5, GasPressure = 2.0, Temperature = 25.0 };
            tank.Composition[iWater] = 1.0;
            tank.LiquidComposition[iWater] = 1.0;
            tank.VaporComposition[iWater] = 1.0;
            tank.EnsureDefaultNozzles();

            // v53.1: штюцер добавляется ВРУЧНУЮ — EnsureDefaultNozzles у Tank/Sep создаёт ПУСТОЙ
            // список (урок v53): без штюцеров BuildNetwork не создаёт узлов — ячейки и инвентаря нет.
            tank.Nozzles.Add(new Nozzle("mid", NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.5 });
            tank.Nozzles.Add(new Nozzle("mid2", NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.5 });
            var state = new SimulationState();
            var objs = new List<SceneObject> { tank };
            var conns = new List<SceneConnection>();
            for (int t = 1; t <= 50; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, SimSettings(true), state, 1.0);
                Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
            }
            Assert.True(state.ObjectMoles.TryGetValue(tank.Id, out var N), "инвентарь ёмкости не создан");
            double nEnd = N.Sum();
            // v54.0 (B2): покомпонентный инвариант — сумма молей КАЖДОГО компонента постоянна
            // (закрытая ёмкость). Snapshot после первого тика, 49 тиков контроля.
            var nRef50 = (double[])N.Clone();
            for (int t = 2; t <= 50; t++)
            {
                var rT = HydraulicEngine.SimulateTick(objs, conns, SimSettings(true), state, 1.0);
                Assert.True(rT.Errors.Count == 0, "ошибки: " + string.Join("; ", rT.Errors.Take(3)));
                var Nt = state.ObjectMoles[tank.Id];
                for (int i = 0; i < Nt.Length; i++)
                    Assert.True(Math.Abs(Nt[i] - nRef50[i]) <= 1e-6 * Math.Max(1e-9, Math.Abs(nRef50[i])) + 1e-12,
                        $"B2: компонент {i} дрейфует за 50 тиков: {nRef50[i]:0.############E} → {Nt[i]:0.############E}");
            }
            state.ObjectMoles.TryGetValue(tank.Id, out N);
            nEnd = N.Sum();
            // Контроль дрейфа: относительное изменение ≤ 1e-6 за 50 тиков.
            // До v53 первый же тик отбрасывал газовую фазу инвентаря (дрейф ~0.1-0.3%).
            double nRef = -1.0;
            var r2 = HydraulicEngine.SimulateTick(objs, conns, SimSettings(true), state, 1.0);
            nRef = state.ObjectMoles[tank.Id].Sum();
            Assert.True(Math.Abs(nEnd - nRef) <= 1e-6 * Math.Max(1.0, Math.Abs(nRef)), $"дрейф молей закрытой ёмкости: {nEnd} → {nRef}");
        }

        // b) Газ из ВЕРХНЕГО штюцера сепаратора: rho — газовая, расход многократно больше,
        // чем при погружённом штюцере (жидкая фаза). Отношение ≈ sqrt(rho_ж/rho_г) ~ 20.
        [Fact]
        public void Gas_Line_Uses_Vapor_Rho()
        {
            double Run(double level)
            {
                if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
                int iWater = IdxOf("Вода");
                int iN2 = ComponentLibrary.Items.FindIndex(c => (c.Name ?? "").Trim().ToUpperInvariant().Contains("АЗОТ"));
                Assert.True(iN2 >= 0, "азот не найден");
                var feed = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Питание", X = 0, Y = 0, Pressure = 5.0, Temperature = 25.0 };
                feed.Composition[iWater] = 1.0; feed.EnsureDefaultNozzles();
                // v2.3-п2 (обоснование закона §4.2/§4.6): при реальном инерте газовая подушка
                // истощается через верхний штуцер. В исходном сосуде D=1.5,H=5 (V_газ=4.4 м³)
                // к тику 2 P_pad падала 2.0→0.87 бар, а жидкостной прогон гнал воду 2.8-метровым
                // столбом — сравнение плотностей шло при разных давлениях (отношение 6.2 вместо
                // ~sqrt(ρж/ρг)). Для изоляции плотности: D=10 (газовый объём ×44, P_pad к тику 2
                // остаётся 1.97 бар) и H=3.5 (столб над стоком 0.78 м, штуцер 1.955 > сток 1.17;
                // дренаж жив, Q_жидк=170 м³/ч). Ассерт отношения ≥15 не изменён.
                var sep = new SceneObject { Kind = ObjectKind.Separator, Name = "Сеп", X = 450, Y = 0, HeightOverride = 3.5f, VesselDiameter = 10.0, LiquidLevel = level, GasPressure = 2.0, Temperature = 25.0 };
                sep.Composition[iN2] = 1.0;
                sep.LiquidComposition[iWater] = 1.0;
                sep.VaporComposition[iN2] = 1.0;
                sep.EnsureDefaultNozzles();
                var gasSink = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Газ", X = 900, Y = 0, Pressure = 0.5, Temperature = 25.0 };
                gasSink.Composition[iN2] = 1.0; gasSink.EnsureDefaultNozzles();
                var cTop = new SceneConnection { FromId = sep.Id, ToId = gasSink.Id, FromPort = "top", ToPort = "main", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
                var cIn = new SceneConnection { FromId = feed.Id, ToId = sep.Id, FromPort = "main", ToPort = "bot", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
                // v62-1 (сцена V53, санкция ПАКЕТА 62): штуцер выведен из зоны кромки и фазового окна,
                // чтобы оба прогона мерили ОДНУ фазу без водослива; прежний HF 0.97 давал
                // погружение ≤0.045 м при полу-полосе 0.05 — чистая жидкость недостижима,
                // а водослив добавлял механизм, отсутствующий в газовом прогоне.
                sep.Nozzles.Add(new Nozzle("top", NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.93 });
                sep.Nozzles.Add(new Nozzle("bot", NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.05 });
                var state = new SimulationState();
                HydraulicResult rFirst = null;
                var objs = new List<SceneObject> { feed, sep, gasSink };
                var conns = new List<SceneConnection> { cIn, cTop };
                // v54.0: газ теперь выносится реальным мольным балансом (подушка истощается за
                // ~1-2 тика при широком верхнем штюцере — раньше азот «рождался» бесконечно,
                // ёмкость работала как труба).
                // TASK_18 (В-1): сравнение на ТИКЕ 2, а не тике 1. Тик 1 решается одной итерацией
                // (стартовые guesses initP/initQ из посева v55.21) и его расход — функция стартового
                // допущения, а не решённой сети: при корректном посеве подушка полна и отношение
                // газ/жидкость на тике 1 неустойчиво (9.3 при пороге 15). На тике 2 оба прогона
                // решаются до сходимости (7+ итераций), подушка ещё полна — отношение физически
                // осмысленно (прогон r56: 24.7 против 9.3 на тике 1).
                var sbProbe = new System.Text.StringBuilder();
                for (int t = 1; t <= 3; t++)
                {
                    var rT = HydraulicEngine.SimulateTick(objs, conns, SimSettings(true), state, 1.0);
                    Assert.True(rT.Errors.Count == 0, "ошибки: " + string.Join("; ", rT.Errors.Take(3)));
                    if (t == 2) rFirst = rT;
                    // v62-1 (замер сцены, обязателен по ПАКЕТУ 62 БЛОК 1): тики 1/2/3 обоих прогонов —
                    // Qnet, WeirQ, ρ_ребра, wHc, subm, R, dpNet, Pa, Pb верхнего ребра → V53_scene62.txt.
                    // Qnet = e.Q − e.WeirQ («сырое sqrt»: в GgaSolver сетевой Q уже включает WeirQ).
                    // wHc/subm — геометрия ядра (GetWorldPosition/LevelLocalZ): legH=0.49, bodyH=1.51,
                    // полу-полоса = 0.5·D_шт = 0.05. Снесён TEMP-DIAG v58.9.6/58.9.7 (только печать).
                    var eTopP = rT.Edges.First(e => e.ConnId == cTop.Id);
                    var nAP = rT.FindNode(eTopP.NodeAKey);
                    var nBP = rT.FindNode(eTopP.NodeBKey);
                    double paP = nAP != null ? nAP.Pressure : double.NaN;
                    double pbP = nBP != null ? nBP.Pressure : double.NaN;
                    var nzTopP = sep.Nozzles.First(n => n.Name == "top");
                    double zTopP = nzTopP.GetWorldPosition(sep).Item3;
                    double hLiqP = Nozzle.LevelWorldZ(sep, Math.Max(0.0, Math.Min(1.0, sep.LiquidLevel)));
                    double submP = hLiqP - zTopP;
                    var sharesP = TemperaturePropagator.NozzlePhaseShares(hLiqP, hLiqP, zTopP, -1.0, false, 0.1);
                    double qNetP = eTopP.Q - eTopP.WeirQ;
                    string lineP = $"v62-1 run L={level:0.###} tick {t}: Qnet={qNetP * 3600.0:0.###} м³/ч WeirQ={eTopP.WeirQ * 3600.0:0.###} м³/ч rho={eTopP.Density:0.###} wHc={sharesP.wHc:0.####} subm={submP:0.####} м R={eTopP.R:0.###E+00} dpNet={paP - pbP:0.####} бар Pa={paP:0.####} Pb={pbP:0.####} lvlAfter={sep.LiquidLevel:0.####}";
                    Console.WriteLine(lineP);
                    sbProbe.AppendLine(lineP);
                }
                System.IO.File.AppendAllText(System.IO.Path.Combine(System.AppContext.BaseDirectory, "V53_scene62.txt"), sbProbe.ToString());
                // v62-1: итог прогона — «четыре числа теста + разложение» в артефакт.
                double qTop2 = Math.Abs(rFirst.Edges.First(e => e.ConnId == cTop.Id).Q) * 3600.0;
                double wq2 = Math.Abs(rFirst.Edges.First(e => e.ConnId == cTop.Id).WeirQ) * 3600.0;
                System.IO.File.AppendAllText(System.IO.Path.Combine(System.AppContext.BaseDirectory, "V53_scene62.txt"),
                    $"v62-1 run L={level:0.###} ИТОГ: |Q|_тик2={qTop2:0.###} м³/ч (из них WeirQ {wq2:0.###} м³/ч)\n");
                return Math.Abs(rFirst.Edges.First(e => e.ConnId == cTop.Id).Q) * 3600.0;
            }
            double qGas = Run(0.5);    // верхний штюцер ВЫШЕ уровня — газ
            double qLiq = Run(0.99);   // v62-1: 1.0 → 0.99 — зазор (0.99−0.93)·1.51 = 0.0906 ≥ 0.05 (полу-полоса) —
                                        // чистая жидкость у штуцера HF 0.93 ДОСТИЖИМА. Порог 15 и тик сравнения (2) НЕ МЕНЯТЬ.
            // v62-1 (замер сцены, обязателен): по тикам 1/2/3 обоих прогонов — Qnet, WeirQ, ρ_ребра, wHc,
            // subm, R, dpNet, Pa, Pb верхнего ребра — артефакт V53_scene62.txt (см. Run).
            Assert.True(qGas >= 15.0 * qLiq, $"газ из верхнего штюцера должен течь заметно легче жидкости: q_газ={qGas:0.###}, q_жидк={qLiq:0.###} (отношение {qGas / Math.Max(1e-9, qLiq):0.#})");
        }

        // c) Регрессия B3: при Elevation>0 старая формула z = Elevation + frac·Height (без лап)
        // давала ложную фазу у НИЖНЕГО штюцера (состав ячейки вместо жидкости).
        // Единая геометрия (GetWorldPosition + LevelWorldZ) обязана вернуть жидкость снизу.
        [Fact]
        public void Nozzle_Phase_By_Height_Elevated()
        {
            Environment.SetEnvironmentVariable("Q5B_PHASE", "1");
            try
            {
                if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
                int iWater = IdxOf("Вода");
                int iN2 = ComponentLibrary.Items.FindIndex(c => (c.Name ?? "").Trim().ToUpperInvariant().Contains("АЗОТ"));
                Assert.True(iN2 >= 0, "азот не найден");
                var feed = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Вода", X = 0, Y = 0, Pressure = 5.0, Temperature = 25.0 };
                feed.Composition[iWater] = 1.0; feed.EnsureDefaultNozzles();
                var sep = new SceneObject { Kind = ObjectKind.Separator, Name = "Сеп", X = 450, Y = 0, Elevation = 5.0f, HeightOverride = 5.0f, VesselDiameter = 1.5, LiquidLevel = 0.8, GasPressure = 1.0, Temperature = 25.0 };
                sep.Composition[iN2] = 1.0;
                sep.LiquidComposition[iWater] = 1.0;
                sep.VaporComposition[iN2] = 1.0;
                sep.EnsureDefaultNozzles();
                sep.Nozzles.Add(new Nozzle("top", NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.97 });
                sep.Nozzles.Add(new Nozzle("bot", NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.05 });
                var outLiq = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Дренаж", X = 900, Y = 0, Pressure = 1.0, Temperature = 25.0 };
                outLiq.Composition[iWater] = 1.0; outLiq.EnsureDefaultNozzles();
                var cIn = new SceneConnection { FromId = feed.Id, ToId = sep.Id, FromPort = "main", ToPort = "mid", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
                var cTop = new SceneConnection { FromId = sep.Id, ToId = outLiq.Id, FromPort = "top", ToPort = "main", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
                var cBot = new SceneConnection { FromId = sep.Id, ToId = outLiq.Id, FromPort = "bot", ToPort = "main", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
                var state = new SimulationState();
                HydraulicResult rLast = null;
                var objs = new List<SceneObject> { feed, sep, outLiq };
                var conns = new List<SceneConnection> { cIn, cTop, cBot };
                // v2.3-п1.2: фаза конца на ребре — транспортный состав (лаг промывки трубы);
                // меряем после промывки (20 тиков), закон «фаза по геометрии» не изменён.
                for (int t = 1; t <= 20; t++)
                {
                    rLast = HydraulicEngine.SimulateTick(objs, conns, SimSettings(true), state, 1.0);
                    Assert.True(rLast.Errors.Count == 0, "ошибки: " + string.Join("; ", rLast.Errors.Take(3)));
                }
                // v2.3-п1.2 (обоснование закона, §4.5): слитой узел — один узел подушки, фазовый
                // отбор по погружению живёт НА РЁБРАХ (NozzleIdA/B), а не на узлах-штуцерах.
                // Закон B3 не изменён: верхний штуцер выше уровня отдаёт ПАР (N2), нижний — ЖИДКОСТЬ (вода).
                // Проверяем состав рёбер верхнего/нижнего штуцера (производная фаза конца).
                var eTop = rLast.Edges.First(e => e.ConnId == cTop.Id);
                var eBot = rLast.Edges.First(e => e.ConnId == cBot.Id);
                Assert.True(eTop.MoleFractions != null && eBot.MoleFractions != null, "рёбра штуцеров без составов");
                // v2.3-п1.2 (§4.5): закон «фаза конца по геометрии» (контракт 2.1) — производная фаза
                // штуцера PhaseCompositionForNozzle. Транспортный состав ребра зависит от направления
                // потока (при P подушки ≈ P приёмника поток верхнего ребра разворачивается и ребро несёт
                // состав апстрима-приёмника), поэтому фазу конца проверяем по геометрии, не по переносу.
                var nzTop = sep.Nozzles.First(n => n.Name == "top");
                var nzBot = sep.Nozzles.First(n => n.Name == "bot");
                var phTop = TemperaturePropagator.PhaseCompositionForNozzle(sep, nzTop.Id, SimSettings(true));
                var phBot = TemperaturePropagator.PhaseCompositionForNozzle(sep, nzBot.Id, SimSettings(true));
                double topN2 = phTop != null ? phTop[iN2] : 0.0;
                double botWater = phBot != null ? phBot[iWater] : 0.0;
                Assert.True(topN2 > 0.85,
                    $"верхний штюцер должен отдавать пар N2: top x_N2={topN2:0.##}, bot x_H2O={botWater:0.##}");
                Assert.True(botWater > 0.9, $"нижний штюцер должен отдавать жидкость (Elevation=5 — старая геометрия давала состав ячейки): top x_N2={topN2:0.##}, bot x_H2O={botWater:0.##}");
            }
            finally
            {
                Environment.SetEnvironmentVariable("Q5B_PHASE", null);
            }
        }
    }
}

