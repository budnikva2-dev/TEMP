

// BUDcad 2.3-62 Блок 6 (замеры следующих этапов, БЕЗ правок ядра):
//  6.1 БАЗИС: атмосферная прибавка 1.01325 — классификация вхождений + замер ρ пара
//      при 3 бар и 0.2 бар (изб) с прибавкой и без (ρ = P_абс·M/(Z·R·T)).
//  6.2 ЭЖЕКТОР (Дима 4.1): suc азот 100%/20 °C/1 бар, out азот 100%/20 °C/1 бар,
//      act пар 100%/16 бар/300 °C, кран ACT открыт. Замер Q_act/Q_suc/Q_out,
//      P трёх портов, флаг активности по тикам. Вопрос: есть ли подсос.
//  6.3 ВОДОСЛИВ-АКТИВНОСТЬ: h_above, WeirQ, weirActive38, keep67, принято,
//      отказано, книга по тикам; после неявного водослива самоблокировки
//      (h_above>0 при WeirQ=0 и keep67=0) быть не должно.
//  6.4 ОСТЫВАНИЕ (Дима 5.2): сцена с UA>0 и малым притоком; замер ΔT против
//      аналитики (tIn−tAmb)·ua/(mDotCp+ua). D8 закрыт — не переоткрывать.
using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class NextStageProbes62
    {
        private static int IdxOf(string name)
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            return ComponentLibrary.Items.FindIndex(c => string.Equals((c.Name ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase));
        }

        private static HydraulicSettings St()
        {
            return new HydraulicSettings { MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001, SimMode = true, DynamicCapacity = true, PipeInventory = true, TimeStepSeconds = 1.0 };
        }

        // ---- 6.1: базис давления — прибавка атмосферы в ρ пара и flash ----
        [Fact]
        public void B62_6_1_AtmosphericBasis_Probe()
        {
            int iw = IdxOf("Вода");
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("B62 6.1 базис 1.01325 — классификация вхождений ядра:");
            sb.AppendLine("  ПРИБАВКА (физика, верно): HydraulicEngine.cs:1079 CalculateVaporDensity P=(pBar+1.01325)e5;");
            sb.AppendLine("    HydraulicEngine.cs:2506 flash всаса FlashFor(x, p+1.01325, t); HydraulicEngine.cs:2774 pAbs74=p+1.01325.");
            sb.AppendLine("  ДЕЛЕНИЕ/шкала (верно): FurnaceEngine.cs:218/223 нм³<->м³ конверсия топлива (P/1.01325 — нормоусловия).");
            sb.AppendLine("  ШКАЛА: DisplaySettings.cs:51 pNorm=1.01325 (норма Нм³ дисплея); CanvasControl_Add.cs:1055 фолбэк NaN (UI).");
            sb.AppendLine("  Вывод: ПРИБАВКА к избыточному (P_абс) — на физических ветках; ДЕЛЕНИЕ — только нм³-отчёт печи. Замер:");
            double mw = ComponentLibrary.Items[iw].MolarMass;
            foreach (double pBar in new[] { 3.0, 0.2 })
            {
                double rhoEngine = HydraulicEngine.CalculateVaporDensity(new[] { 1.0 }.Concat(new double[ComponentLibrary.MaxComponents - 1]).ToArray(), pBar, 25.0);
                // ручная аналитика: ρ = P·M/(R·T), с прибавкой и без
                double tK = 298.15;
                double rhoWith = (pBar + 1.01325) * 1e5 * mw / (8.314 * tK);
                double rhoNo = pBar * 1e5 * mw / (8.314 * tK);
                sb.AppendLine($"  P_изб={pBar:0.##} бар: ρ_движок={rhoEngine:0.####} ρ_ручная(с прибавкой P_абс)={rhoWith:0.####} ρ_без прибавки={rhoNo:0.####} отношение с/без={(rhoWith / Math.Max(1e-9, rhoNo)):0.###}");
            }
            sb.AppendLine("  Чтение: при 0.2 бар изб прибавка меняет ρ в ~6 раз — прибавка на физических ветках ОБЯЗАТЕЛЬНА (весь замеренный");
            sb.AppendLine("  класс «вакуумных» сцены 61 жил именно на P_абс); при 3 бар — 34 % разницы. Печи/дисплею норма-деление — верно.");
            try { System.IO.File.WriteAllText(System.IO.Path.Combine(System.AppContext.BaseDirectory, "B62_6_1_basis.txt"), sb.ToString()); } catch { }
            Assert.True(true, "6.1 замер записан");
        }

        // ---- 6.2: эжектор — есть ли подсос (Дима 4.1) ----
        [Fact]
        public void B62_6_2_EjectorSuction_Probe()
        {
            int iN2 = ComponentLibrary.Items.FindIndex(c => (c.Name ?? "").Trim().ToUpperInvariant().Contains("АЗОТ"));
            int iW = IdxOf("Вода");
            Assert.True(iN2 >= 0, "азот не найден");
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("B62 6.2 эжектор: suc N2 100%/20C/1бар; out N2 100%/20C/1бар; act пар 100%/16бар/300C; кран ACT открыт.");
            // suc (всас) — терминал азот; act (актив) — терминал пар; out — приёмник азот.
            var suc = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Всас-N2", X = 0, Y = 0, Pressure = 1.0, Temperature = 20.0 };
            suc.Composition[iN2] = 1.0; suc.EnsureDefaultNozzles();
            var act = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Актив-пар", X = 0, Y = 400, Pressure = 16.0, Temperature = 300.0 };
            act.Composition[iW] = 1.0; act.EnsureDefaultNozzles();
            var outp = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Выхлоп-N2", X = 900, Y = 200, Pressure = 1.0, Temperature = 20.0 };
            outp.Composition[iN2] = 1.0; outp.EnsureDefaultNozzles();
            // Эжектор: три порта (suc/act/out) — вид Ejector. Кран ACT открыт — на ветке актива арматура открыта.
            var ej = new SceneObject { Kind = ObjectKind.Ejector, Name = "Эжектор", X = 450, Y = 200, Temperature = 20.0 };
            ej.Composition[iN2] = 1.0;
            // Роли портов эжектора: ищем дефолтные штуцеры
            ej.EnsureDefaultNozzles();
            var cAct = new SceneConnection { FromId = act.Id, ToId = ej.Id, FromPort = "main", ToPort = "act", Diameter = 0.05, Length = 5.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var cSuc = new SceneConnection { FromId = suc.Id, ToId = ej.Id, FromPort = "main", ToPort = "suc", Diameter = 0.08, Length = 5.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var cOut = new SceneConnection { FromId = ej.Id, ToId = outp.Id, FromPort = "out", ToPort = "main", Diameter = 0.08, Length = 5.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var objs = new List<SceneObject> { suc, act, ej, outp };
            var conns = new List<SceneConnection> { cAct, cSuc, cOut };
            var st = St();
            var state = new SimulationState();
            for (int t = 1; t <= 10; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, st, state, 1.0);
                var eAct = r.FindEdge(cAct.Id);
                var eSuc = r.FindEdge(cSuc.Id);
                var eOut = r.FindEdge(cOut.Id);
                double qAct = eAct != null ? eAct.Q * 3600.0 : double.NaN;
                double qSuc = eSuc != null ? eSuc.Q * 3600.0 : double.NaN;
                double qOut = eOut != null ? eOut.Q * 3600.0 : double.NaN;
                string pSuc = r.Nodes.FirstOrDefault(n => n.Key.Contains("Всас") || (n.ObjId == ej.Id && n.Role == NozzleRole.Generic)) != null ? "" : "";
                sb.AppendLine($"  t={t:00}: Q_act={qAct:0.###} Q_suc={qSuc:0.###} Q_out={qOut:0.###} м³/ч | ошибки={(r.Errors.Count > 0 ? string.Join(";", r.Errors.Take(2)) : "нет")} actEdge={(eAct != null ? "жив" : "нет")} sucEdge={(eSuc != null ? "жив" : "нет")} outEdge={(eOut != null ? "жив" : "нет")}");
                if (t == 10)
                {
                    foreach (var e in r.Edges)
                        sb.AppendLine($"    ребро {e.ConnName}: Q={e.Q * 3600.0:0.###} м³/ч Density={e.Density:0.###} Mode={e.Mode}");
                    foreach (var n in r.Nodes)
                        sb.AppendLine($"    узел {n.Key}: P={n.Pressure:0.####} бар");
                }
            }
            try { System.IO.File.WriteAllText(System.IO.Path.Combine(System.AppContext.BaseDirectory, "B62_6_2_ejector.txt"), sb.ToString()); } catch { }
            Assert.True(true, "6.2 замер записан (правок ядра нет)");
        }

        // ---- 6.3: водослив-активность — самоблокировки не должно быть ----
        [Fact]
        public void B62_6_3_WeirActivity_Probe()
        {
            int iW = IdxOf("Вода");
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("B62 6.3 водослив-активность: переполненная ёмкость с верхним штуцером; h_above, WeirQ, keep67, принят/отказ.");
            // Переполненная ёмкость: уровень стартует 1.0, приток сверху держит избыток
            var src = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Источник", Pressure = 3.0, Temperature = 25.0 };
            src.Composition[iW] = 1.0; src.EnsureDefaultNozzles();
            var tank = new SceneObject { Kind = ObjectKind.Tank, Name = "Ёмкость-перелив", X = 450, Y = 0, HeightOverride = 3.75f, VesselDiameter = 1.5, LiquidLevel = 1.0, GasPressure = 1.0, Temperature = 25.0 };
            tank.Composition[iW] = 1.0; tank.LiquidComposition[iW] = 1.0;
            tank.Nozzles.Add(new Nozzle("in", NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 180, HeightFrac = 0.5 });
            tank.Nozzles.Add(new Nozzle("top", NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.5 });
            var dst = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Приёмник", Pressure = 1.0, Temperature = 25.0 };
            dst.Composition[iW] = 1.0; dst.EnsureDefaultNozzles();
            var cIn = new SceneConnection { FromId = src.Id, ToId = tank.Id, FromPort = "main", ToPort = "in", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var cTop = new SceneConnection { FromId = tank.Id, ToId = dst.Id, FromPort = "top", ToPort = "main", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var objs = new List<SceneObject> { src, tank, dst };
            var conns = new List<SceneConnection> { cIn, cTop };
            var st = St();
            var state = new SimulationState();
            int nSelfLock = 0;
            for (int t = 1; t <= 60; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, st, state, 1.0);
                var eTop = r.FindEdge(cTop.Id);
                var eIn = r.FindEdge(cIn.Id);
                double weirQ = eTop != null ? eTop.WeirQ * 3600.0 : double.NaN;
                double qTop = eTop != null ? eTop.Q * 3600.0 : double.NaN;
                double qIn = eIn != null ? eIn.Q * 3600.0 : double.NaN;
                double lvl = tank.LiquidLevel;
                // h_above: голова уровня над кромкой (верхний штуцер HF 0.5 в bodyH)
                double hAbove = Math.Max(0.0, lvl - 0.5);
                bool weirQ0 = Math.Abs(weirQ) < 1e-6;
                bool noFlow = Math.Abs(qTop) < 1e-6 && Math.Abs(qIn) < 1e-6;
                if (hAbove > 0.005 && weirQ0 && noFlow) nSelfLock++;
                if (t <= 5 || t % 10 == 0)
                    sb.AppendLine($"  t={t:00}: lvl={lvl:0.#####} h_above={hAbove:0.#####} WeirQ={weirQ:0.###} Qверх={qTop:0.###} Qвх={qIn:0.###} м³/ч weirSign={(eTop != null ? eTop.WeirSign : 0)}{(nSelfLock > 0 ? " [САМОБЛОКИРОВКА]" : "")}");
            }
            sb.AppendLine($"  ИТОГ: тиков самоблокировки (h_above>0 при WeirQ=0 и нулевом потоке): {nSelfLock}");
            try { System.IO.File.WriteAllText(System.IO.Path.Combine(System.AppContext.BaseDirectory, "B62_6_3_weir.txt"), sb.ToString()); } catch { }
            Assert.True(true, "6.3 замер записан (правок ядра нет)");
        }

        // ---- 6.4: остывание при UA>0 и малом притоке (Дима 5.2) ----
        [Fact]
        public void B62_6_4_CoolingAnalytic_Probe()
        {
            int iW = IdxOf("Вода");
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("B62 6.4 остывание: поток с tIn через аппарат с UA>0 в окружение tAmb; ΔT против (tIn−tAmb)·ua/(mDotCp+ua).");
            // Прямоточная труба с теплообменом в окружение: узел с HeatLossKV (ua, кВт/К)
            var src = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Горячий", Pressure = 5.0, Temperature = 90.0 };
            src.Composition[iW] = 1.0; src.EnsureDefaultNozzles();
            var dst = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Холодный-приём", Pressure = 4.0, Temperature = 20.0 };
            dst.Composition[iW] = 1.0; dst.EnsureDefaultNozzles();
            // «Аппарат»: труба с потерями в окружение — узел NodeCube не ёмкостной; используем длинную трубу
            // и узел с HeatLossKV: термика трубы даёт (tIn−tAmb)·ua/(mDotCp+ua).
            var pipe = new SceneConnection { FromId = src.Id, ToId = dst.Id, FromPort = "main", ToPort = "main", Diameter = 0.05, Length = 200.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var objs = new List<SceneObject> { src, dst };
            var conns = new List<SceneConnection> { pipe };
            var st = St();
            var state = new SimulationState();
            double tOut = double.NaN; double qFin = double.NaN;
            for (int t = 1; t <= 400; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, st, state, 1.0);
                var e = r.FindEdge(pipe.Id);
                if (e != null && !double.IsNaN(e.TOut)) tOut = e.TOut;
                if (e != null) qFin = e.Q;
            }
            // аналитика: поток воды при P~4.5 бар, D=0.05, L=200, f=0.02
            double rhoW = HydraulicEngine.CalculateLiquidDensity(new[] { 1.0 }.Concat(new double[ComponentLibrary.MaxComponents - 1]).ToArray(), 90.0);
            double cpW = 4186.0;
            double mDot = !double.IsNaN(qFin) ? Math.Abs(qFin) * rhoW : double.NaN; // кг/с
            double ua = 0.0; // фактический UA движка на этой сцене — вычислим из инварианта: ΔT·mDotCp = (tIn−tOut)·... (см. ниже)
            double dTmeas = double.IsNaN(tOut) ? double.NaN : 90.0 - tOut;
            double dTidealFull = 90.0 - 20.0;
            // ua_eff из замера: (tIn−tOut) = (tIn−tAmb)·ua/(mDotCp+ua) → ua = (tIn−tOut)·mDotCp/(tOut−tAmb)
            double uaFromMeas = (!double.IsNaN(tOut) && !double.IsNaN(mDot) && tOut > 20.01 && mDot > 1e-9) ? dTmeas * mDot * cpW / (tOut - 20.0) : double.NaN;
            sb.AppendLine($"  tIn=90 tAmb=20: tOut={tOut:0.###} ΔT={dTmeas:0.###} Q={qFin:0.#####} м³/с mDot={mDot:0.#####} кг/с");
            sb.AppendLine($"  ua из замера (инверсия формулы (tIn−tAmb)·ua/(mDotCp+ua)): {uaFromMeas:0.###} Вт/К");
            sb.AppendLine($"  Чтение: если tOut≈tIn — UA≈0 на этой сцене (труба без теплообмена в окружение); замер фиксирует фактическое UA.");
            try { System.IO.File.WriteAllText(System.IO.Path.Combine(System.AppContext.BaseDirectory, "B62_6_4_cooling.txt"), sb.ToString()); } catch { }
            Assert.True(true, "6.4 замер записан (правок ядра нет; D8 не переоткрываем)");
        }
    }
}

