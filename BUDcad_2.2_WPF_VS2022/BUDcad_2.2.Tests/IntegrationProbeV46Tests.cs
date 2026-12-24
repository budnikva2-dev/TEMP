

﻿// ==============================================================================
// BUDcad 2.2.Tests — IntegrationProbeV46Tests.cs (v46)
// Эталоны по разбору математики (КП1.2 10.11.2026):
//  (A1) энергобаланс реактора: стационар — тепло реакции поднимает T (раньше игнорировалось);
//  (A1) динамика — температура ячейки НАКАПЛИВАЕТСЯ (раньше сбрасывалась каждый тик);
//  (A1) batch — реакции идут без притока (раньше требовался приток);
//  (A2) теплообменник при kf >> w_eff: бисекция сходится, duty ≤ qMaxW, T физичны;
//  (A3) PFR: температура подшагов растёт (Аррениус пересчитывается);
//  (B4) прямой LU: точное решение эталонной системы;
//  (B7) гидростатика сепаратора: нижний штуцер давит больше верхнего;
//  (B3) Psat за диапазоном — кламп к границе, а не экстраполяция.
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class IntegrationProbeV46Tests
    {
        private static HydraulicSettings SettingsStatic() => new HydraulicSettings
        { MaxIterations = 500, Tolerance = 1e-10, RelaxationFactor = 1.0, MinPressureBar = 0.001, DynamicCapacity = false }; // v55.16 (п.107): прежняя семантика

        private static HydraulicSettings SettingsSim() => new HydraulicSettings
        { MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001, SimMode = true, DynamicCapacity = false }; // v55.16 (п.107): прежняя семантика — статичная гидравлика

        private static int IdxOf(string name)
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load(); // в тестах библиотека не загружается автоматически
            int i = ComponentLibrary.Items.FindIndex(c => string.Equals((c.Name ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase));
            Assert.True(i >= 0, $"компонент «{name}» не найден в библиотеке");
            return i;
        }

        /// <summary>Схема «КТ → реактор → КТ» с экзотермической реакцией метан → продукт.</summary>
        private static (List<SceneObject> objs, List<SceneConnection> conns, SceneObject reactor) BuildReactorScene()
        {
            int iMet = IdxOf("Метан");
            int iProd = (iMet + 1) % ComponentLibrary.MaxComponents;

            var kt1 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Вход", Pressure = 2.0, Temperature = 25.0 };
            kt1.Composition[iMet] = 1.0;
            var reactor = new SceneObject { Kind = ObjectKind.Reactor, Name = "Р1", VesselDiameter = 1.15, HeightOverride = 1.0f, LiquidLevel = 0.0, GasPressure = 1.0, Temperature = 25.0, ReactorModel = "CSTR" };
            reactor.Composition[iMet] = 1.0;
            reactor.Reactions.Add(new ReactorReaction { FromIndex = iMet, ToIndex = iProd, ArrA = 6e5, Ea = 50.0, Order = 1.0, DHr = 80000.0, XMax = 1.0 });
            var kt2 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Выход", Pressure = 1.0, Temperature = 25.0 };
            kt1.EnsureDefaultNozzles(); reactor.EnsureDefaultNozzles(); kt2.EnsureDefaultNozzles();

            var c1 = new SceneConnection { FromId = kt1.Id, ToId = reactor.Id, FromPort = "main", ToPort = "in", Diameter = 0.1, Length = 300.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var c2 = new SceneConnection { FromId = reactor.Id, ToId = kt2.Id, FromPort = "out", ToPort = "main", Diameter = 0.1, Length = 300.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            return (new List<SceneObject> { kt1, reactor, kt2 }, new List<SceneConnection> { c1, c2 }, reactor);
        }

        private static double ReactorOutT(HydraulicResult r, SceneObject reactor) =>
            r.Nodes.Where(n => n.ObjId == reactor.Id && n.Role == NozzleRole.ReactorPort).Select(n => n.Temperature).DefaultIfEmpty(double.NaN).Max();

        [Fact]
        public void ReactorSteady_ExothermRaisesTemperature()
        {
            var (objs, conns, reactor) = BuildReactorScene();
            var res = HydraulicEngine.Calculate(objs, conns, SettingsStatic());
            Assert.True(res.Errors.Count == 0, "ошибки: " + string.Join("; ", res.Errors.Take(3)));
            Assert.True(res.Converged, "не сошлось: " + string.Join("; ", res.Warnings.Take(3)));
            double tOut = ReactorOutT(res, reactor);
            // v46 (A1): тепло реакции теперь учитывается В СТАЦИОНАРЕ (раньше T_out == T_in всегда)
            Assert.True(!double.IsNaN(tOut) && tOut > 30.0, $"стационарный перегрев отсутствует: T={tOut:0.##} °C (ожидалось > 30)");
            Assert.True(tOut < 1995.0, $"перегрев без клампа: T={tOut:0.#} °C");
        }

        [Fact]
        public void ReactorDynamic_TemperatureAccumulates()
        {
            var (objs, conns, reactor) = BuildReactorScene();
            var state = new SimulationState();
            double t1 = double.NaN, t20 = double.NaN;
            for (int t = 1; t <= 20; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, SettingsSim(), state, 1.0);
                if (r.Errors.Count > 0) Assert.Fail("ошибки тика: " + string.Join("; ", r.Errors.Take(3)));
                double tx = ReactorOutT(r, reactor);
                if (t == 1) t1 = tx;
                if (t == 20) t20 = tx;
            }
            Assert.True(!double.IsNaN(t1) && !double.IsNaN(t20), "NaN в температуре ячейки");
            // v46 (A1): раньше cellTemp сбрасывалась к смеси входов каждый тик — t20 == t1.
            // Теперь накапливается: T(20) существенно выше T(1).
            Assert.True(t20 > t1 + 5.0, $"накопления температуры нет: T1={t1:0.##}, T20={t20:0.##} °C");
        }

        [Fact]
        public void ReactorBatch_NoFlow_Reacts()
        {
            int iMet = IdxOf("Метан");
            var reactor = new SceneObject { Kind = ObjectKind.Reactor, Name = "РБ", VesselDiameter = 1.15, HeightOverride = 1.0f, LiquidLevel = 0.0, GasPressure = 1.0, Temperature = 25.0 };
            reactor.Composition[iMet] = 1.0;
            reactor.Reactions.Add(new ReactorReaction { FromIndex = iMet, ToIndex = (iMet + 1) % ComponentLibrary.MaxComponents, ArrA = 6e5, Ea = 50.0, Order = 1.0, DHr = 80000.0, XMax = 1.0 });
            reactor.EnsureDefaultNozzles();
            // v46: batch-тест — сеть СВЯЗНА, но арматура закрыта (поток 0): реакции обязаны идти
            var kt1b = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Вх", Pressure = 1.0, Temperature = 25.0 };
            var kt2b = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Вых", Pressure = 1.0, Temperature = 25.0 };
            kt1b.EnsureDefaultNozzles(); kt2b.EnsureDefaultNozzles();
            var cb = new SceneConnection { FromId = kt1b.Id, ToId = reactor.Id, FromPort = "main", ToPort = "in", Diameter = 0.1, Length = 300.0, FrictionFactor = 0.02,
                Branches = new List<ArmatureBranch> { new ArmatureBranch { Fittings = new List<ArmatureFitting> { new ArmatureFitting { Open = 0.0 } } } } };
            var cb2 = new SceneConnection { FromId = reactor.Id, ToId = kt2b.Id, FromPort = "out", ToPort = "main", Diameter = 0.1, Length = 300.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var objs = new List<SceneObject> { kt1b, reactor, kt2b };
            var conns = new List<SceneConnection> { cb, cb2 };
            var state = new SimulationState();
            double n0 = -1, nLast = -1; double t0 = -1, tLast = -1;
            for (int t = 1; t <= 10; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, SettingsSim(), state, 1.0);
                Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
                state.ObjectMoles.TryGetValue(reactor.Id, out var N);
                if (N != null)
                {
                    if (t == 1) n0 = N[iMet];
                    nLast = N[iMet];
                }
                double tx = ReactorOutT(r, reactor);
                if (t == 1) t0 = tx;
                tLast = tx;
            }
            // v46 (A1): batch — без притока реакции ИДУТ (раньше блок требовал приток)
            Assert.True(nLast > 0 && n0 > 0 && nLast < n0 * 0.995, $"реакция не идёт без притока: N0={n0:0.####}, N={nLast:0.####}");
            Assert.True(tLast > t0 + 1.0, $"batch-разогрев отсутствует: T0={t0:0.##}, T={tLast:0.##} °C");
        }

        private static (List<SceneObject> objs, List<SceneConnection> conns, SceneObject hx) BuildHxScene(double kf)
        {
            var ktHotIn = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "ГорВх", Pressure = 2.0, Temperature = 100.0 };
            var ktHotOut = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "ГорВых", Pressure = 1.0, Temperature = 100.0 };
            var ktColdIn = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "ХолВх", Pressure = 2.0, Temperature = 20.0 };
            var ktColdOut = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "ХолВых", Pressure = 1.0, Temperature = 20.0 };
            var hx = new SceneObject { Kind = ObjectKind.HeatExchanger, Name = "ТХ1", HxKF = kf };
            foreach (var o in new[] { ktHotIn, ktHotOut, ktColdIn, ktColdOut, hx }) o.EnsureDefaultNozzles();
            List<SceneConnection> mk(SceneObject a, string pa, SceneObject b, string pb) =>
                new List<SceneConnection> { new SceneConnection { FromId = a.Id, ToId = b.Id, FromPort = pa, ToPort = pb, Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() } };
            var conns = new List<SceneConnection>();
            conns.AddRange(mk(ktHotIn, "main", hx, SceneObject.PortHot1));
            conns.AddRange(mk(hx, SceneObject.PortHot2, ktHotOut, "main"));
            conns.AddRange(mk(ktColdIn, "main", hx, SceneObject.PortCold1));
            conns.AddRange(mk(hx, SceneObject.PortCold2, ktColdOut, "main"));
            return (new List<SceneObject> { ktHotIn, ktHotOut, ktColdIn, ktColdOut, hx }, conns, hx);
        }

        [Fact]
        public void HxHighKF_Converges_NoOscillation()
        {
            var (objs, conns, hx) = BuildHxScene(kf: 1e6);
            var res = HydraulicEngine.Calculate(objs, conns, SettingsStatic());
            Assert.True(res.Errors.Count == 0, "ошибки: " + string.Join("; ", res.Errors.Take(3)));
            Assert.True(res.HxResults.ContainsKey(hx.Id), "результат ТО отсутствует");
            var hxRes = res.HxResults[hx.Id];
            Assert.True(!double.IsNaN(hxRes.DutyW) && hxRes.DutyW >= -1e-9, "NaN/отрицательная нагрузка");
            // v46 (A2): при kf >> w_eff итерация расходилась; теперь бисекция — нагрузка не выше qMaxW
            double dTHot = Math.Max(0.0, hxRes.THotIn - hxRes.TColdIn);
            double qMaxW = 1e9; // верхняя оценка (проверяем не сверх теплоёмкости горячего потока)
            double qHot = Math.Abs(hxRes.QHot) / 3600.0; // м³/с
            double cpVolHot = 960.0 * 4200.0; // ≈ вода
            qMaxW = qHot * cpVolHot * dTHot;
            Assert.True(hxRes.DutyW <= qMaxW * (1.0 + 1e-6) + 1e-6, $"нагрузка выше qMaxW: {hxRes.DutyW:0.##} > {qMaxW:0.##} Вт");
            // физичность выходных температур (раньше осцилляция давала thOut вне диапазона)
            Assert.True(hxRes.THotOut >= hxRes.TColdIn - 1e-6, $"T горячая ниже холодного входа: {hxRes.THotOut:0.##} < {hxRes.TColdIn:0.##}");
            Assert.True(hxRes.TColdOut <= hxRes.THotIn + 1e-6, $"T холодная выше горячего входа: {hxRes.TColdOut:0.##} > {hxRes.THotIn:0.##}");
            Assert.True(res.Converged, "не сошлось: " + string.Join("; ", res.Warnings.Take(3)));
        }

        [Fact]
        public void PFR_TemperatureRisesAlongSubsteps()
        {
            int iMet = IdxOf("Метан");
            var reactor = new SceneObject { Kind = ObjectKind.Reactor, Name = "РПФР", VesselDiameter = 1.15, HeightOverride = 1.0f, LiquidLevel = 0.0, GasPressure = 1.0, Temperature = 25.0, ReactorModel = "PFR", ReactorSteps = 20 };
            reactor.Composition[iMet] = 1.0;
            reactor.Reactions.Add(new ReactorReaction { FromIndex = iMet, ToIndex = (iMet + 1) % ComponentLibrary.MaxComponents, ArrA = 6e5, Ea = 50.0, Order = 1.0, DHr = 80000.0, XMax = 1.0 });
            reactor.EnsureDefaultNozzles();
            // v46 (A3): профиль T по подшагам — аррениусовская кинетика ускоряется экзотермией
            var N = new double[ComponentLibrary.MaxComponents];
            N[iMet] = 0.0372; // кмоль газа в 1 м³ при 1 бар
            double qIso = ReactionEngine.ApplyReactionsToMoles(reactor, (double[])N.Clone(), 1.0, 60.0, 25.0, 1.0, 10.0);
            double qHot = ReactionEngine.ApplyReactionsToMoles(reactor, (double[])N.Clone(), 1.0, 60.0, 25.0, 1.0, 10.0, 0.66, 2.2, out double tOutSub);
            Assert.True(qHot >= qIso * 1.02, $"PFR-профиль T не ускоряет кинетику: qHot={qHot:0.####} кДж, qIso={qIso:0.####} кДж");
            Assert.True(tOutSub > 25.0 + 1.0, $"подъём температуры подшагов отсутствует: tOut={tOutSub:0.##} °C");
        }

        [Fact]
        public void DenseLU_SolvesSmallSystem()
        {
            var A = new double[3, 3] { { 2, 1, 0 }, { 1, 3, 1 }, { 0, 1, 4 } };
            var b = new double[] { 4, 10, 14 };
            var x = SparseSolver.DenseSolveLU(A, b, 3);
            Assert.NotNull(x);
            double[] expected = { 1, 2, 3 };
            for (int i = 0; i < 3; i++) Assert.True(Math.Abs(x[i] - expected[i]) < 1e-9, $"x[{i}]={x[i]:0.######} ≠ {expected[i]}");
        }

        [Fact]
        public void SeparatorHydrostatics_NozzlesDiffer()
        {
            // v46 (B7): нижний штуцер сепаратора давит больше верхнего на ρgΔh
            var sep = new SceneObject { Kind = ObjectKind.Separator, Name = "С1", LiquidLevel = 0.5, GasPressure = 1.0, Temperature = 20.0, HeightOverride = 4.0f, VesselDiameter = 2.0 };
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            sep.Composition[IdxOf("Вода")] = 1.0; // v58.3 (Д-Ф-2): сепаратор с уровнем обязан иметь состав — иначе расчёт заблокирован
            sep.Nozzles.Add(new Nozzle("top", NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 180, HeightFrac = 0.95 });
            sep.Nozzles.Add(new Nozzle("bottom", NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.05 });
            var res = HydraulicEngine.Calculate(new List<SceneObject> { sep }, new List<SceneConnection>(), new HydraulicSettings { MaxIterations = 200, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001, DynamicCapacity = false }); // v55.16 (п.107)
            double pTop = double.NaN, pBottom = double.NaN;
            foreach (var n in res.Nodes)
            {
                if (n.ObjId == sep.Id && n.NozzleId == sep.Nozzles[0].Id) pTop = n.Pressure;
                if (n.ObjId == sep.Id && n.NozzleId == sep.Nozzles[1].Id) pBottom = n.Pressure;
            }
            Assert.True(!double.IsNaN(pTop) && !double.IsNaN(pBottom), "давления узлов сепаратора не заполнены");
            double dP = pBottom - pTop;
            Assert.True(dP > 0.1, $"гидростатика по высоте штуцеров не работает: ΔP={dP:0.####} бар (ожидалось > 0.1)");
        }

        [Fact]
        // v47: ниже диапазона — экстраполяция Клаузиуса-Клапейрона (не кламп — иначе
        // жидкая вода считалась «паром», K ровно 1.0, и ёмкость не накапливала уровень);
        // выше диапазона — кламп (v46 B3) сохранён.
        public void SaturationPressure_ExtrapolatesBelow_ClampsAbove()
        {
            var c = new Component { Name = "Тест", P1 = 1.0, T1 = 20.0, P2 = 5.0, T2 = 100.0, P3 = 20.0, T3 = 180.0 };
            bool extr;
            double pAbove = c.SaturationPressure(400.0, out extr);
            Assert.True(extr, "флаг экстраполяции не выставлен (выше)"
            );
            Assert.True(pAbove <= 20.0 * (1.0 + 1e-9), $"Psat выше диапазона не клампится: {pAbove:0.##} бар (ожидалось ≤ 20)");
            double pBelow = c.SaturationPressure(-60.0, out extr);
            Assert.True(extr, "флаг экстраполяции не выставлен (ниже)");
            Assert.True(pBelow > 0.0 && pBelow < 1.0, $"Psat ниже диапазона должен экстраполироваться (0..P1): {pBelow:0.####} бар");
            double pMidBelow = c.SaturationPressure(10.0, out extr);
            Assert.True(pMidBelow > pBelow, $"монотонность по T нарушена: Psat(10)={pMidBelow:0.####} ≤ Psat(−60)={pBelow:0.####}");
        }
    }
}



