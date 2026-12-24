
// ВРЕМЕННЫЙ диагностический тест (п.2.3 этап 1/2): атрибуция Qвых=0 слитого узла.
// Сцена VesselBetween (вода 100%, уровень 0.5): источник 3 бар -> ёмкость -> приёмник 1 бар.
// Снимает узлы/рёбра ёмкости по тикам в файл AppContext.BaseDirectory/ZDiag_merge.txt.
// v58.9.153 (К6): ZDiag_PadDecomp_Dump продлён до 300 тиков (пила P: период 28, интервалы 17/11).
// v58.9.153 (К15): pNonCondRaw + честные NaN-замены, C_liq 0.######.
// v58.9.153 (замер п.3): замер солвера ДО пропагатора через TempD97bTrace (PadLines).
// v58.9.153 (замер п.4): независимый баланс массы за 300 тиков (Qвх−Qверх vs Δm) + чтение п.3.
// v58.9.154 (корректировка): m_start= lvl·V·ρ; таблицы провальных и соседних тиков;
// capLiq151 от V_ж; честный «n/a»; флаг PadLinesEnabled (сбор только под флагом — крэш-фикс п.2).
// BUDcad 2.3-62 Блок 3.2 (канон ZDiag_pad, зафиксировать): НОВЫЙ канон — P_pad == P_seti
// КАЖДЫЙ тик (пилы нет), m_end/ρV = lvl, избыток 0 (спилл уносит ровно излишек: m_end=8695.52 ≤
// ρV=8773.985, lvl=0.99106 — инвариант вместимости честно держится, уровень ниже 1). Прежний
// канон 0.1745–0.1884 СПИСАН как АРТЕФАКТ книжного лага (доказано A/B-заморозкой: уровень
// менялся в 38 раз сильнее, чем поток — lag, не физика; заморозка подушки в 2.3-60 убрала пилу).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class ZDiagMergeOutlet
    {
        private static string F(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);

        [Fact]
        public void ZDiag_MergeOutlet_Dump()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iW = ComponentLibrary.Items.FindIndex(c => string.Equals((c.Name ?? "").Trim(), "Вода", StringComparison.OrdinalIgnoreCase));

            var tank = new SceneObject
            {
                Kind = ObjectKind.Tank, Name = "Ёмкость", Elevation = 0f,
                LiquidLevel = 0.5, GasPressure = 1.0, Temperature = 25.0,
                VesselDiameter = 1.5, HeightOverride = 3.75f, VesselShape = VesselShape.Vertical
            };
            tank.Composition[iW] = 1.0;
            tank.LiquidComposition[iW] = 1.0;
            tank.Nozzles.Add(new Nozzle("in", NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 180, HeightFrac = 0.5 });
            tank.Nozzles.Add(new Nozzle("out", NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.5 });
            var inNoz = tank.Nozzles[0];
            var outNoz = tank.Nozzles[1];

            var src = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Источник", Pressure = 3.0, Temperature = 25.0 };
            src.Composition[iW] = 1.0; src.EnsureDefaultNozzles();
            var recv = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Приёмник", Pressure = 1.0, Temperature = 25.0 };
            recv.Composition[iW] = 1.0; recv.EnsureDefaultNozzles();

            var cIn = new SceneConnection { FromId = src.Id, ToId = tank.Id, FromNozzleId = src.Nozzles.First().Id, ToNozzleId = inNoz.Id, Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var cOut = new SceneConnection { FromId = tank.Id, ToId = recv.Id, FromNozzleId = outNoz.Id, ToNozzleId = recv.Nozzles.First().Id, Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };

            var objs = new List<SceneObject> { src, tank, recv };
            var conns = new List<SceneConnection> { cIn, cOut };
            var settings = new HydraulicSettings { MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001, SimMode = true, DynamicCapacity = true, TimeStepSeconds = 1.0, AddNoise = false };
            var state = new SimulationState();

            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"noz in.Id={inNoz.Id} out.Id={outNoz.Id}; cIn.Id={cIn.Id} cOut.Id={cOut.Id}; tank.Id={tank.Id}");
            int[] marks = { 1, 2, 3, 5, 10, 20, 40, 60, 100, 150, 200, 300 };
            HydraulicResult res = null;
            for (int t = 1; t <= 300; t++)
            {
                res = HydraulicEngine.SimulateTick(objs, conns, settings, state, 1.0);
                if (!marks.Contains(t)) continue;
                sb.AppendLine($"=== tick {t} === lvl={F(tank.LiquidLevel)} GasP={F(tank.GasPressure)} mL={F(tank.LiquidMass)} mW={F(tank.WaterMass)} mG={F(tank.VaporMass)} conv={res.Converged} iters={res.Iterations} imb={F(res.MaxImbalanceRel)}");
                foreach (var n in res.Nodes.Where(n => n.ObjId == tank.Id))
                    sb.AppendLine($"  NODE key={n.Key} NozzleId={n.NozzleId} P={F(n.Pressure)} IsVesselPad={n.IsVesselPad} IsBoundary={n.IsBoundary} Isolated={n.Isolated} Role={n.Role}");
                foreach (var e in res.Edges.Where(e => e.ConnId == cIn.Id || e.ConnId == cOut.Id))
                {
                    string nm = e.ConnId == cIn.Id ? "cIn " : "cOut";
                    string xA = e.IndexA >= 0 ? res.Nodes[e.IndexA].Key : "?";
                    string xB = e.IndexB >= 0 ? res.Nodes[e.IndexB].Key : "?";
                    sb.AppendLine($"  {nm} Q_m3h={F(e.Q * 3600.0)} R={e.R:0.###e0} IsClosed={e.IsClosed} rho={F(e.Density)} A={xA}(nz{e.NozzleIdA}) B={xB}(nz{e.NozzleIdB}) ColA={F(e.ColA)} ColB={F(e.ColB)} Za={F(e.Za)} Zb={F(e.Zb)} invUpd={e.InventoryUpdated}");
                }
            }
            System.IO.File.WriteAllText(System.IO.Path.Combine(System.AppContext.BaseDirectory, "ZDiag_merge.txt"), sb.ToString());
        }

        // Замер разложения P_pad (ТЗ п.1): P_pad = P_пара(Psat) + P_неконд(n·RT/V_gas).
        // v58.9.153 (К6): 300 тиков; пила P: период 28, интервалы провалов 17/11.
        [Fact]
        public void ZDiag_PadDecomp_Dump()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iW = ComponentLibrary.Items.FindIndex(c => string.Equals((c.Name ?? "").Trim(), "Вода", StringComparison.OrdinalIgnoreCase));
            int iN2 = ComponentLibrary.Items.FindIndex(c => (c.Name ?? "").Trim().ToUpperInvariant().Contains("АЗОТ"));
            var feed = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Питание", Pressure = 5.0, Temperature = 25.0 };
            feed.Composition[iW] = 1.0; feed.EnsureDefaultNozzles();
            var sep = new SceneObject { Kind = ObjectKind.Separator, Name = "Сеп", HeightOverride = 5.0f, VesselDiameter = 1.5, LiquidLevel = 1.0, GasPressure = 2.0, Temperature = 25.0 };
            sep.Composition[iN2] = 1.0; sep.LiquidComposition[iW] = 1.0; sep.VaporComposition[iN2] = 1.0;
            sep.Nozzles.Add(new Nozzle("top", NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.97 });
            sep.Nozzles.Add(new Nozzle("bot", NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.05 });
            var gasSink = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Газ", Pressure = 0.5, Temperature = 25.0 };
            gasSink.Composition[iN2] = 1.0; gasSink.EnsureDefaultNozzles();
            var cIn = new SceneConnection { FromId = feed.Id, ToId = sep.Id, FromNozzleId = feed.Nozzles.First().Id, ToNozzleId = sep.Nozzles.First(n => n.Name == "bot").Id, Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var cTop = new SceneConnection { FromId = sep.Id, ToId = gasSink.Id, FromNozzleId = sep.Nozzles.First(n => n.Name == "top").Id, ToNozzleId = gasSink.Nozzles.First().Id, Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var objs = new List<SceneObject> { feed, sep, gasSink };
            var conns = new List<SceneConnection> { cIn, cTop };
            var st = new SimulationState();
            var set = new HydraulicSettings { MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001, SimMode = true, DynamicCapacity = true, TimeStepSeconds = 1.0, AddNoise = false };
            GgaSolver.TempD97bTrace.PadLinesEnabled = true; // v58.9.154 (корректировка п.2): сбор PadLines только под флагом
            var sb = new System.Text.StringBuilder();
            double TK = 25.0 + 273.15;
            double psatBar = ComponentLibrary.Items[iW].SaturationPressure(25.0, out _, out _) * 10.0; // МПа→бар
            // v58.9.154 (корректировка п.3): m_start по инициализации сцены: m = lvl·V·ρ_вода —
            // массы публикуются из состояния ПОСЛЕ первого тика, снятие до тика даёт 0 и «фиктивную» невязку.
            double rhoWaterInit = ComponentLibrary.Items[iW].LiquidDensity(25.0);
            double mStart4 = (sep.LiquidLevel > 0 && sep.Volume > 0) ? sep.LiquidLevel * sep.Volume * rhoWaterInit : double.NaN;
            bool mStartFromState = double.IsNaN(mStart4); // fallback: если Volume не задан — снимаем после тика 1
            double sumQvol4 = 0.0;
            int nTicks4 = 0;
            double repIn63 = 0.0, repTop63 = 0.0, trTop63 = 0.0; // ПАКЕТ 63, Блок 1: декомпозиция остатка — отчёт (Q·e.Density·dt) против переноса (TickTransferMass) по рёбрам
            double mWprev63 = double.NaN;
            if (!double.IsNaN(mStart4)) mWprev63 = mStart4; // ПАКЕТ 63: тик 1 — от аналитического m_start (lvl·V·ρ) — проверка инициализации движка
            // ПАКЕТ 64, Блок 1 — закрытие остатка D97b (канон 62/63 −2.77547 кг = разность конвенционных зазоров):
            //   (A) 92.94 кг — формула теста считала отчёт через КОНСТАНТУ ρ (LiquidDensity(25)), а перенос идёт через
            //       полосную e.Density ребра; правка — отчёт по ФАКТИЧЕСКОЙ ρ того же тика: Σ e.Q·e.Density·wW·dt;
            //   (B) 90.35 кг — init-гэп тика 1: первый сплит перераспределяет фазы (lvl 1.0→0.98967) при чистом краевом
            //       потоке −0.3 кг; правка — базовая линия инвентаря ПОСЛЕ тика 1 (сплит — инициализация, не поток;
            //       конвенция зеркарит D97b v58.9.100 «база берётся ПОСЛЕ тика 1, поэтому поток тика 1 не входит
            //       в интеграл — иначе односторонняя невязка ~flux_1·dt»);
            //   (C) 0.186 кг — лимитер kE51·alpha: урезание живёт в молях, e.Q сетевое (З7 — законно); правка —
            //       леджер TickTransferMass (книга) входит ЧЛЕНОМ границы, разница «заявлено сетью − отгружено» —
            //       вне невязки.
            Func<double[], double> wW64 = (x) =>
            {
                if (x == null) return 0.0;
                double num = 0, den = 0;
                for (int i = 0; i < x.Length && i < ComponentLibrary.Items.Count; i++)
                { double m = x[i] * ComponentLibrary.Items[i].MolarMass; den += m; if (i == iW) num += m; }
                return den > 1e-12 ? num / den : 0.0;
            };
            double repIn64 = 0.0, repTop64 = 0.0, trIn64 = 0.0, trTop64 = 0.0; // Σ по т≥2
            double repInT1_64 = 0.0, repTopT1_64 = 0.0, trTopT1_64 = 0.0;      // тик 1 (для члена-инициализации)
            double mAfterT1_64 = double.NaN; // базовая линия инвентаря ПОСЛЕ тика 1
            bool ttInOn64 = false;           // ПАКЕТ 64: TT-леджер на входном ребре есть/нет (замер)
            // v58.9.154 (корректировка п.3/п.4): таблица провальных тиков (Qверх < 50 % Qвх) + 10 соседних
            var provRows = new List<string>();
            var adjRows = new List<string>();
            var padDict4 = new SortedDictionary<int, List<string>>(); // v58.9.155 (замер п.3): PADSUB-маркеры по тикам
            double lastLvl4 = sep.LiquidLevel;
            for (int t = 1; t <= 300; t++)
            {
                GgaSolver.TempD97bTrace.PadLines.Clear(); // v58.9.153 (замер п.3): чистим кросс-тик перед каждым (флаг включён)
                double lvlBefore4 = sep.LiquidLevel;
                var r = HydraulicEngine.SimulateTick(objs, conns, set, st, 1.0);
                double vGas = sep.Volume * Math.Max(0.0, 1.0 - sep.LiquidLevel);
                st.PhaseVaporMoles.TryGetValue(sep.Id, out double nG);
                st.PadVaporMoles.TryGetValue(sep.Id, out double nHcVap);
                st.PadWaterVaporMoles.TryGetValue(sep.Id, out double nWVap);
                double nNonCond = (nG - nHcVap - nWVap) * 1000.0; // кмоль → моль
                double pNonCondRaw = vGas > 1e-9 ? nNonCond * 8.314 * TK / vGas / 1e5 : double.NaN; // v58.9.153 (К15): сырое значение
                double capLiq151 = sep.Volume * Math.Max(0.0, Math.Min(1.0, sep.LiquidLevel)) * HydraulicEngine.LiquidComplianceM3PerBarPerM3; // v58.9.154 (корректировка п.9): C_liq от V_ж
                double pSum = (double.IsNaN(pNonCondRaw) ? 0.0 : pNonCondRaw) + psatBar; // v58.9.153 (К15)
                var eInT = r.Edges.FirstOrDefault(e => e.ConnId == cIn.Id);
                var eTopT = r.Edges.FirstOrDefault(e => e.ConnId == cTop.Id);
                double qInT = eInT?.Q * 3600.0 ?? double.NaN;
                double qTopT = eTopT?.Q * 3600.0 ?? double.NaN;
                if (!double.IsNaN(qInT) && !double.IsNaN(qTopT)) { sumQvol4 += (qInT - qTopT) / 3600.0 * 1.0; nTicks4++; } // v58.9.153 (замер п.4): NaN-guard
                // ПАКЕТ 63, Блок 1: декомпозиция по рёбрам (dt = 1 с) — отчёт против переноса
                if (!double.IsNaN(qInT) && eInT != null) repIn63 += qInT / 3600.0 * eInT.Density;
                if (!double.IsNaN(qTopT) && eTopT != null) repTop63 += qTopT / 3600.0 * eTopT.Density;
                int eiTop63 = r.Edges.FindIndex(x => x.ConnId == cTop.Id);
                if (eiTop63 >= 0 && r.TickTransferMass.TryGetValue(eiTop63, out var mTop63) && mTop63 != null) trTop63 += mTop63[iW];
                // ПАКЕТ 64, Блок 1: отчёт по фактической ρ ребра + wW; леджер обеих границ; базис после тика 1
                int eiIn64 = r.Edges.FindIndex(x => x.ConnId == cIn.Id);
                double wIn64 = wW64(eInT != null ? eInT.MoleFractions : null);
                double wTop64 = wW64(eTopT != null ? eTopT.MoleFractions : null);
                if (t == 1)
                {
                    mAfterT1_64 = sep.LiquidMass + sep.WaterMass + sep.VaporMass;
                    if (!double.IsNaN(qInT) && eInT != null) repInT1_64 = qInT / 3600.0 * eInT.Density * wIn64;
                    if (!double.IsNaN(qTopT) && eTopT != null) repTopT1_64 = qTopT / 3600.0 * eTopT.Density * wTop64;
                    if (eiTop63 >= 0 && r.TickTransferMass.TryGetValue(eiTop63, out var mTopT1_64) && mTopT1_64 != null) trTopT1_64 = mTopT1_64[iW];
                }
                else
                {
                    if (!double.IsNaN(qInT) && eInT != null) repIn64 += qInT / 3600.0 * eInT.Density * wIn64;
                    if (!double.IsNaN(qTopT) && eTopT != null) repTop64 += qTopT / 3600.0 * eTopT.Density * wTop64;
                    if (eiIn64 >= 0 && r.TickTransferMass.TryGetValue(eiIn64, out var mIn64) && mIn64 != null) { trIn64 += mIn64[iW]; ttInOn64 = true; }
                    if (eiTop63 >= 0 && r.TickTransferMass.TryGetValue(eiTop63, out var mTop64) && mTop64 != null) trTop64 += mTop64[iW];
                }
                double mWnow63 = sep.LiquidMass + sep.WaterMass + sep.VaporMass;
                if (!double.IsNaN(mWprev63) && (t <= 6 || t % 100 == 0)) sb.AppendLine($"[tick{t:000}] DECOMP63 mW_d={mWnow63 - mWprev63:0.######} repIn_dt={qInT / 3600.0 * (eInT != null ? eInT.Density : double.NaN):0.######} repTop_dt={qTopT / 3600.0 * (eTopT != null ? eTopT.Density : double.NaN):0.######} trTop_dt={(eiTop63 >= 0 && r.TickTransferMass.TryGetValue(eiTop63, out var mT63b) && mT63b != null ? mT63b[iW] : 0.0):0.######} mW_now={mWnow63:0.######}");
                mWprev63 = mWnow63;
                double nodeP = r.Nodes.FirstOrDefault(n => n.IsVesselPad && n.ObjId == sep.Id)?.Pressure ?? double.NaN;
                double rhoGasOut = eTopT?.Density ?? double.NaN;
                // v62-4.1: слагаемые ρ выходного ребра — T узла, состав ребра, ColA (столб):
                // атрибуция остатка −2.78 кг (ρ_ребра ≠ ρ_инвентаря на прокачке).
                var n62 = r.Nodes.FirstOrDefault(n => n.IsVesselPad && n.ObjId == sep.Id);
                double nodeT62 = n62?.Temperature ?? double.NaN;
                int iW62z = ComponentLibrary.Items.FindIndex(c => string.Equals((c.Name ?? "").Trim(), "Вода", StringComparison.OrdinalIgnoreCase));
                string xTop62 = (eTopT?.MoleFractions != null && iN2 < eTopT.MoleFractions.Length && iW62z >= 0 && iW62z < eTopT.MoleFractions.Length)
                    ? $"xW={eTopT.MoleFractions[iW62z]:0.######} xN2={eTopT.MoleFractions[iN2]:0.######}" : "x=n/a";
                double rhoCalcVal62 = double.IsNaN(nodeT62) ? double.NaN : HydraulicEngine.CalculateDensity(
                    (eTopT?.MoleFractions != null) ? eTopT.MoleFractions : new double[] { 1.0 },
                    nodeT62, nodeP, set.UsePR); // ПАКЕТ 63, Блок 1.3: инвариант |e.Density − ρ(X,T,P)| ≤ шум
                string rhoCalc62 = double.IsNaN(rhoCalcVal62) ? "n/a" : rhoCalcVal62.ToString("0.###", CultureInfo.InvariantCulture);
                double inv63 = double.IsNaN(rhoCalcVal62) ? double.NaN : Math.Abs(rhoGasOut - rhoCalcVal62);
                double tCell62z = st.CellTemperatures.TryGetValue(sep.Id, out var tC62z) ? tC62z : sep.Temperature;
                double[] xW62z = new double[ComponentLibrary.MaxComponents]; xW62z[iW62z] = 1.0;
                double rhoWater62v = HydraulicEngine.CalculateLiquidDensity(xW62z, tCell62z);
                // v62-4.1: прямой вызов фазной ρ и ρ мини-инвентаря — источник 992.956?
                string rhoPhase62 = "n/a";
                if (eTopT != null)
                {
                    var nzTop62 = sep.Nozzles.FirstOrDefault(n => n.Name == "out");
                    if (nzTop62 == null) nzTop62 = sep.Nozzles.LastOrDefault();
                    if (nzTop62 != null)
                    {
                        double rp62 = HydraulicEngine.PhaseRhoForNozzle(sep, nzTop62, set);
                        rhoPhase62 = double.IsNaN(rp62) ? "NaN" : rp62.ToString("0.###", CultureInfo.InvariantCulture);
                    }
                }
                double[] xMix62 = null; string rhoMini62 = "n/a";
                if (eTopT != null && eTopT.NozzleIdA > 0)
                {
                    string key62 = sep.Id + ":" + eTopT.NozzleIdA;
                    if (st.NozzleInventories.TryGetValue(key62, out xMix62) && xMix62 != null && xMix62.Sum() > 1e-9)
                        rhoMini62 = HydraulicEngine.CalculateDensity(xMix62, tCell62z, nodeP, set.UsePR).ToString("0.###", CultureInfo.InvariantCulture);
                }
                // v62-4.1: если PhaseRhoSet53=false — ρ ребра из pinv.Rho[outCell] (инвентарь трубы)
                string pinvRho62 = "n/a";
                if (eTopT != null && st.PipeInventories.TryGetValue(cTop.Id, out var pinv62) && pinv62 != null && pinv62.Rho != null && pinv62.Cells > 0)
                {
                    int outCell62 = (eTopT.Q > 0) ? pinv62.Cells - 1 : 0;
                    var rr62 = pinv62.Rho; double mn62 = double.MaxValue, mx62 = double.MinValue;
                    for (int c62z = 0; c62z < pinv62.Cells; c62z++) { mn62 = Math.Min(mn62, rr62[c62z]); mx62 = Math.Max(mx62, rr62[c62z]); }
                    pinvRho62 = $"Rho[{outCell62}]={rr62[outCell62]:0.###} min={mn62:0.###} max={mx62:0.###} cells={pinv62.Cells}";
                }
                string flags62 = (eTopT != null) ? $"PhaseRhoSet53={eTopT.PhaseRhoSet53} WeirQ={eTopT.WeirQ * 3600.0:0.###}" : "n/a";
                sb.AppendLine($"v62-4.1b t={t:00}: {flags62} pinv: {pinvRho62}");
                sb.AppendLine($"v62-4.1 t={t:00}: rho_ребра={rhoGasOut:0.###} T_узла={nodeT62:0.###} {xTop62} P_узла={nodeP:0.#####} ColA={(eTopT != null ? eTopT.ColA / 1e5 : double.NaN):0.#####} rhoCalc(сост.рёбра,T_узла,P)={rhoCalc62} rho_инв(вода,T_яч={tCell62z:0.###})={rhoWater62v:0.###} PhaseRho53={rhoPhase62} rho_mini={rhoMini62} инв63={inv63:0.###e0}");
                double dP151 = double.IsNaN(pNonCondRaw) ? -1.0 : Math.Abs(nodeP - pSum); // v58.9.153 (К15): NaN → −1.0
                double xN2Out = (eTopT?.MoleFractions != null && iN2 < eTopT.MoleFractions.Length) ? eTopT.MoleFractions[iN2] : 0.0;
                // v58.9.153-фикс (замер п.3): строки PadLines НЕ содержат «id=»; привязка conn→Q — через
                // пары «write m=M conn=C» (M — индекс conns: 0→cIn, 1→cTop) и «endsolve conn=C ... Q=X».
                string qTopSolvS = "?", qInSolvS = "?", alphaS = "?", kES = "?", pRecvS = "?", pPad0S = "?";
                int connOfM0 = -1, connOfM1 = -1; double qEndsolveC3 = double.NaN, qEndsolveC4 = double.NaN;
                double alphaMinS = double.NaN, alphaMaxS = double.NaN; // v58.9.154 (корректировка п.4): min/max alpha по подшагам тика
                int nAlpha59 = 0;
                foreach (var line in GgaSolver.TempD97bTrace.PadLines)
                {
                    if (line.StartsWith("write m="))
                    {
                        int mIdx = line.IndexOf("m=") + 2; int spM = line.IndexOf(' ', mIdx);
                        int mVal = int.TryParse(spM > mIdx ? line.Substring(mIdx, spM - mIdx) : line.Substring(mIdx), out int mv) ? mv : -1;
                        int cIdx = line.IndexOf("conn=") + 5; int spC = line.IndexOf(' ', cIdx);
                        int cVal = int.TryParse(spC > cIdx ? line.Substring(cIdx, spC - cIdx) : line.Substring(cIdx), out int cv2) ? cv2 : -1;
                        if (mVal == 0) connOfM0 = cVal; else if (mVal == 1) connOfM1 = cVal;
                    }
                    else if (line.StartsWith("endsolve conn=") && line.Contains("Q="))
                    {
                        int cIdx = line.IndexOf("conn=") + 5; int spC = line.IndexOf(' ', cIdx);
                        int cVal = int.TryParse(spC > cIdx ? line.Substring(cIdx, spC - cIdx) : line.Substring(cIdx), out int cv3) ? cv3 : -1;
                        int qIdx = line.IndexOf("Q=") + 2; int spQ = line.IndexOf(' ', qIdx);
                        if (double.TryParse(spQ > qIdx ? line.Substring(qIdx, spQ - qIdx) : line.Substring(qIdx), NumberStyles.Float, CultureInfo.InvariantCulture, out double qv))
                        { if (cVal == connOfM0) qEndsolveC3 = qv; else if (cVal == connOfM1) qEndsolveC4 = qv; }
                    }
                    else if (line.StartsWith("tp_alphaused: ") && line.Contains("alphaUsed="))
                    { // v58.9.154 (корректировка п.4): применённая alpha перезаписи Q=qSgn*kE59*alphaUsed59
                        int ai = line.IndexOf("alphaUsed=") + 10;
                        int sp = line.IndexOf(' ', ai); if (sp < 0) sp = line.Length;
                        if (double.TryParse(line.Substring(ai, sp - ai), NumberStyles.Float, CultureInfo.InvariantCulture, out double av))
                        { alphaMinS = double.IsNaN(alphaMinS) ? av : Math.Min(alphaMinS, av); alphaMaxS = double.IsNaN(alphaMaxS) ? av : Math.Max(alphaMaxS, av); nAlpha59++; }
                    }
                    else if (line.StartsWith("tp_f59: ") && line.Contains("alpha=") && line.Contains("kE59="))
                    {
                        int aIdx = line.IndexOf("alpha=") + 6;
                        int sp = line.IndexOf(' ', aIdx);
                        alphaS = sp > aIdx ? line.Substring(aIdx, sp - aIdx) : line.Substring(aIdx);
                        int kIdx = line.IndexOf("kE59=") + 5;
                        int sp2 = line.IndexOf(' ', kIdx);
                        kES = sp2 > kIdx ? line.Substring(kIdx, sp2 - kIdx) : line.Substring(kIdx);
                    }
                    else if (line.StartsWith("tp_lim_start: ") && line.Contains("pRecv=") && line.Contains("pPad0="))
                    {
                        int pIdx = line.IndexOf("pRecv=") + 6;
                        int sp = line.IndexOf(' ', pIdx);
                        pRecvS = sp > pIdx ? line.Substring(pIdx, sp - pIdx) : line.Substring(pIdx);
                        int p0Idx = line.IndexOf("pPad0=") + 6;
                        pPad0S = line.Substring(p0Idx);
                    }
                    else if (line.StartsWith("PADSUB"))
                    {
                        if (!padDict4.TryGetValue(t, out var pd4)) { pd4 = new List<string>(); padDict4[t] = pd4; }
                        pd4.Add(line);
                    }
                }
                qInSolvS = double.IsNaN(qEndsolveC3) ? "?" : string.Format(CultureInfo.InvariantCulture, "{0:0.###} м³/ч", qEndsolveC3 * 3600.0);
                qTopSolvS = double.IsNaN(qEndsolveC4) ? "?" : string.Format(CultureInfo.InvariantCulture, "{0:0.###} м³/ч", qEndsolveC4 * 3600.0);
                bool limFiredT = alphaS != "?" && double.TryParse(alphaS, NumberStyles.Float, CultureInfo.InvariantCulture, out double alphaChk) && alphaChk < 1.0;
                string limS = limFiredT ? "true" : "false";
                string alphaMinMaxS = nAlpha59 > 0 ? string.Format(CultureInfo.InvariantCulture, "{0:0.####}..{1:0.####} (n={2})", alphaMinS, alphaMaxS, nAlpha59) : "-";
                bool provTick = !double.IsNaN(qTopT) && !double.IsNaN(qInT) && qTopT < 0.5 * qInT;
                if (provTick || (provRows.Count > 0 && adjRows.Count < 10 && !double.IsNaN(qTopT) && !double.IsNaN(qInT) && Math.Abs(qTopT - qInT) < 0.5 * Math.Max(qInT, 1e-9)))
                {
                    string padCell4 = (padDict4.TryGetValue(t, out var pd6) && pd6.Count > 0) ? pd6[0].Substring(pd6[0].IndexOf(" | ") + 3) : "-";
                    string row = string.Format(CultureInfo.InvariantCulture, "{0} | {1:0.###} | {2:0.###} | {3} | {4:0.#####} | {5:0.#####} | {6:0.#####} | {7:0.#####} | {8} | {9} | {10} | {11}",
                        t, qInT, qTopT, provTick ? "-" : qTopSolvS, nodeP, sep.GasPressure, lastLvl4, alphaS, kES, limS, alphaMinMaxS, padCell4);
                    if (provTick) provRows.Add(row); else adjRows.Add(row);
                }
                if (mStartFromState && t == 1) { mStart4 = sep.LiquidMass + sep.WaterMass + sep.VaporMass; }
                string pNonS = double.IsNaN(pNonCondRaw) ? "n/a" : pNonCondRaw.ToString("0.####", CultureInfo.InvariantCulture); // v58.9.154 (корректировка п.9): честный «n/a»
                string dPS = double.IsNaN(pNonCondRaw) ? "n/a" : dP151.ToString("0.####", CultureInfo.InvariantCulture);
                sb.AppendLine($"t={t:00} lvl={sep.LiquidLevel:0.#####} Vgas={vGas:0.####e0} nNon={nNonCond:0.###}моль | P_seti={nodeP:0.#####} P_pad={sep.GasPressure:0.#####} P_non={pNonS} P_sat={psatBar:0.#####} P_EOS={(double.IsNaN(pNonCondRaw) ? "n/a" : pSum.ToString("0.####", CultureInfo.InvariantCulture))} |dP|={dPS} C_liq={capLiq151:0.######} | Qвх={qInT:0.###} Qверх={qTopT:0.###} rhoГ={rhoGasOut:0.###} xN2вых={xN2Out:0.###}");
                if (padDict4.TryGetValue(t, out var pd5) && pd5.Count > 0) sb.AppendLine("PADSUB t=" + t + ": " + string.Join(" ; ", pd5));
                sb.AppendLine($"замер: Qsolv_вх={qInSolvS}, Qsolv_верх={qTopSolvS} (до пропагатора) | f59: alpha={alphaS} kE59={kES} limFired={limS} alphaUsed={alphaMinMaxS} pRecv={pRecvS} pPad0={pPad0S}");
                lastLvl4 = sep.LiquidLevel;
            }
            double mEnd4 = sep.LiquidMass + sep.WaterMass + sep.VaporMass;
            double rhoWater4 = ComponentLibrary.Items[iW].LiquidDensity(25.0);
            sb.AppendLine($"ИТОГ баланс 300 тиков: sumQvol={sumQvol4:0.######} м³ (т={nTicks4} тиков с обеими Q), m_start={mStart4:0.######} кг (lvl·V·ρ{(mStartFromState ? ", FALLBACK после тика 1" : "")}), m_end={mEnd4:0.######} кг, Δm={mEnd4 - mStart4:0.######} кг, ρ_вода={rhoWater4:0.###} кг/м³, sumQvol·ρ={sumQvol4 * rhoWater4:0.######} кг, НЕУЧТЁННАЯ={sumQvol4 * rhoWater4 - (mEnd4 - mStart4):0.######} кг");
            sb.AppendLine($"DECOMP63: repIn={repIn63:0.######} repTop={repTop63:0.######} trTop={trTop63:0.######} кг | Δm={mEnd4 - mStart4:0.######} | приток факт = Δm+trTop={mEnd4 - mStart4 + trTop63:0.######} | зазор входа repIn−(Δm+trTop)={repIn63 - (mEnd4 - mStart4 + trTop63):0.######} | зазор верха repTop−trTop={repTop63 - trTop63:0.######}");
            // ПАКЕТ 64, Блок 1 — НОВЫЙ КАНОН ZDiag_pad: |остаток| ≤ 0.1 кг на 300 тиков.
            // Формула: отчёт_вх (Σ e.Q·e.Density·wW·dt, т≥2) − перенос_верх (Σ TT[iW], т≥2) − Δm (базис после тика 1).
            double dm64 = mEnd4 - mAfterT1_64;
            double neuch64 = repIn64 - trTop64 - dm64;
            double initSplit64 = (mAfterT1_64 - mStart4) - (repInT1_64 - trTopT1_64); // Δ книг тика 1 минус поток тика 1 = сплит-инициализация
            sb.AppendLine($"ИТОГ64 (ПАКЕТ 64, канон): отчёт_вх={repIn64:0.######} кг − перенос_верх(леджер TT)={trTop64:0.######} кг − Δm(базис после тика 1)={dm64:0.######} кг = НЕУЧТЁННАЯ_64 {neuch64:0.######} кг");
            sb.AppendLine($"ЧЛЕНЫ-ГРАНИЦ 64 (З7, вне невязки): лимитер верх «заявлено−отгружено» repTop−trTop={repTop64 - trTop64:0.######} кг (тик 1: {repTopT1_64 - trTopT1_64:0.######}); TT-леджер входа: {(ttInOn64 ? "есть, зазор отчёт−леджер repIn−trIn=" + (repIn64 - trIn64).ToString("0.######") + " кг" : "НЕ ВЕДЁТСЯ на входном ребре (замер) — вход без лимитера, отчёт = принятому в книгу, зазор 0")}; инициализация тика 1 (сплит фаз, книги)=");
            sb.AppendLine($"   m_после_т1={mAfterT1_64:0.######} − m_start={mStart4:0.######} − поток_т1={repInT1_64 - trTopT1_64:0.######} = {initSplit64:0.######} кг (lvl 1.0→0.98967 — перераспределение фаз, не утечка)");
            Assert.True(!double.IsNaN(neuch64) && Math.Abs(neuch64) <= 0.1,
                "ZDiag_pad остаток 64 = " + neuch64.ToString("0.######") + " кг (критерий |остаток| ≤ 0.1 кг на 300 тиков; " +
                "члены-границы: лимитер=" + (repTop64 - trTop64).ToString("0.######") + ", TT входа=" + (ttInOn64 ? (repIn64 - trIn64).ToString("0.######") : "нет (не ведётся)") + ", сплит тика 1=" + initSplit64.ToString("0.######") + ")");
            sb.AppendLine($"=== ТАБЛИЦА ПРОВАЛЬНЫХ ТИКОВ ({provRows.Count} шт: Qверх < 50% Qвх) ===");
            sb.AppendLine("t | Qвх м³/ч | Qверх м³/ч | Qsolv_верх м³/ч | P_seti | P_pad | lvl до | alpha | kE59 | limFired | alphaUsed(min..max,n) | PADSUB-расклад");
            foreach (var row in provRows) sb.AppendLine(row);
            sb.AppendLine($"=== СОСЕДНИЕ ТИКИ ({adjRows.Count} шт) ===");
            foreach (var row in adjRows) sb.AppendLine(row);
            sb.AppendLine($"=== PADSUB ПОДШАГИ ({padDict4.Count} тиков с маркерами) ===");
            foreach (var kvp4 in padDict4) foreach (var s4 in kvp4.Value) sb.AppendLine(s4);
            System.IO.File.WriteAllText(System.IO.Path.Combine(System.AppContext.BaseDirectory, "ZDiag_pad.txt"), sb.ToString());
            GgaSolver.TempD97bTrace.PadLinesEnabled = false; // v58.9.154: флаг обратно выключен
        }
    }
}

