
﻿
// Распространение температуры и состава по схеме: ячейки полного смешения, CSTR/PFR (Аррениус),
// ТТО (KF·LMTD), охладитель/нагреватель (ΔT), ёмкостная динамика (DynamicCapacity).
// ============================================================================
using System;
using System.Collections.Generic;
using System.Linq;

namespace TechScheme
{
    public static class TemperaturePropagator
    {
        private const double MinFlow = 1e-12;
        // v58.9.120: диагностика баланса UA. Только запись строки, на расчёт не влияет.
        public static string LastUaDiag120 = "";
        // v58.9.63: отметка «инерция ТО уже применена в этом тике» по ObjId.
        // Сбрасывается в начале Propagate — один тик, одна релаксация на аппарат.
        private static readonly System.Collections.Generic.HashSet<int> HxInertiaApplied63
            = new System.Collections.Generic.HashSet<int>();
        // v58.9.153 (К8, п.5): фактический состав на исходящих рёбрах слитых узлов по последнему проходу слитой ветки —
        // публикуется после нормализации xOldM, применяется по рёбрам в ApplyNozzleMiniInventories (шаг 2):
        // сглаженный состав слитой ветки доходит до трассированных рёбер и дампов ZDiag.
        private static readonly System.Collections.Generic.Dictionary<int, double[]> _mergedNozzleEdgeX = new System.Collections.Generic.Dictionary<int, double[]>();
        // v58.9.170 (вердикт 04:35 п.2): отдача ячейки ПО КОМПОНЕНТАМ (кмоль/с, ПОСЛЕ всех гашений б-врат)
        // заполняется в CapacityCells, читается в ApplyNozzleMiniInventories для клампа сглаженного оттока:
        // буфер штуцера — фильтр состава, а не запас; моли компонента в оттоке за тик не превышают отдачу ячейки.
        private static readonly System.Collections.Generic.Dictionary<int, double[]> s_cellGiveMol = new System.Collections.Generic.Dictionary<int, double[]>();



        public static void Propagate(
            HydraulicResult res,
            List<List<int>> adjacency,
            HydraulicSettings settings,
            Dictionary<int, SceneObject> byId,
            int maxSweeps = 200,
            SimulationState state = null)
        {
            int N = res.Nodes.Count;
            if (N == 0) return;
            s_cellGiveMol.Clear(); // v58.9.170: отдача ячейки пересчитывается в CapacityCells (до мини-инвентаря) каждый тик
            foreach (var e in res.Edges) e.InventoryUpdated = false; // v27: флаг трассировки сбрасывается на тик
            HxInertiaApplied63.Clear(); // v58.9.63: новый тик — инерция ТО считается заново

            var keyIndex = new Dictionary<string, int>(N, StringComparer.Ordinal);
            for (int i = 0; i < N; i++) keyIndex[res.Nodes[i].Key] = i;

            foreach (var hn in res.Nodes)
            {
                if (hn.Isolated || hn.HxHotFixed) continue;
                if (!hn.IsBoundary)
                {
                    hn.Temperature = double.NaN;
                    hn.MoleFractions = null;
                }
            }

            // === Топологический проход по направлению расходов ===
            var indegree = new int[N];
            for (int ei = 0; ei < res.Edges.Count; ei++)
            {
                var e = res.Edges[ei];
                if (e.Q > MinFlow)
                {
                    if (e.IndexB >= 0) indegree[e.IndexB]++;
                }
                else if (e.Q < -MinFlow)
                {
                    if (e.IndexA >= 0) indegree[e.IndexA]++;
                }
            }

            var queue = new Queue<int>();
            bool[] processed = new bool[N];
            for (int u = 0; u < N; u++)
            {
                var hn = res.Nodes[u];
                bool isTankNode = byId.TryGetValue(hn.ObjId, out var oIs) && oIs.IsPhaseSeparator;
                if (hn.Isolated)
                {
                    if (isTankNode) { processed[u] = true; queue.Enqueue(u); }
                    else processed[u] = true;
                }
                else if (hn.IsBoundary || hn.HxHotFixed) { processed[u] = true; queue.Enqueue(u); }
                else if (indegree[u] == 0) { processed[u] = true; queue.Enqueue(u); }
            }

            double maxChange = 0;
            while (queue.Count > 0)
            {
                int u = queue.Dequeue();
                var hnSrc = res.Nodes[u];
                bool srcOnly = hnSrc.IsBoundary || hnSrc.HxHotFixed || (hnSrc.Isolated && !(byId.TryGetValue(hnSrc.ObjId, out var oS) && oS.IsPhaseSeparator));
                if (!srcOnly) ProcessNode(res, u, adjacency, settings, byId, keyIndex, state, ref maxChange);
                // КП4.1 (TASK_17, зам. Димы п.7): вход гор. стороны ТО (HxHotFixed) — srcOnly,
                // ProcessNode не вызывается вовсе, состав входящего потока не считывался: поток
                // через ТО терял состав — ёмкость после ТО получала приток без состава (фолбэк
                // DefaultMediumName → УВ-жидкость) при источнике-воде («вода 0 % / УВ 100 %»).
                // T остаётся фиксированной настройкой ТО; состав — смесь входящих потоков.
                else if (hnSrc.HxHotFixed) MixNodeComposition(res, u, adjacency, keyIndex);
                // v55.3 (реестр п.74): для узлов ёмкостей (Tank/Separator) вытеснение ОТЛОЖЕНО до
                // CapacityCells — там состав ЯЧЕЙКИ (после баланса) и вызов ровно один за тик
                bool capNode74 = byId.TryGetValue(hnSrc.ObjId, out var oSrc74) && oSrc74.IsPhaseSeparator;
                if (!capNode74) AdvectOutgoing(res, u, adjacency, settings, state); // v27: вытеснение в исходящих трубах
                processed[u] = true;
                foreach (var ei in adjacency[u])
                {
                    var e = res.Edges[ei];
                    int v = -1;
                    if (e.Q > MinFlow) { if (e.IndexA == u) v = e.IndexB; }
                    else if (e.Q < -MinFlow) { if (e.IndexB == u) v = e.IndexA; }
                    if (v >= 0 && !processed[v])
                    {
                        indegree[v]--;
                        if (indegree[v] == 0) { processed[v] = true; queue.Enqueue(v); }
                    }
                }
            }

            // === Второй этап: узлы в контурах — итерации Гаусса-Зейделя только по ним ===
            // Побочные эффекты (ячейки, уровни) применяются ровно один раз за тик:
            // CapacityCells вызывается после циклов.
            var pending = new List<int>();
            for (int u = 0; u < N; u++) if (!processed[u]) pending.Add(u);

            if (pending.Count > 0)
            {
                for (int sweep = 0; sweep < Math.Min(maxSweeps, 60); sweep++)
                {
                    maxChange = 0;
                    foreach (var u in pending)
                        ProcessNode(res, u, adjacency, settings, byId, keyIndex, state, ref maxChange,
                            applySideEffects: false);
                    if (maxChange < 1e-4) break; // v53 (аудит 3.3): 1e-9 K не достигается за 60 sweep — пустые итерации
                }
                // Один финальный проход по контурным узлам с одноразовыми эффектами
                // (теплопотери + Cooler/Heater применяются ровно один раз за тик, ревью v15 У1.5)
                maxChange = 0;
                foreach (var u in pending)
                {
                    ProcessNode(res, u, adjacency, settings, byId, keyIndex, state, ref maxChange,
                        applySideEffects: true);
                    bool capNode74b = byId.TryGetValue(res.Nodes[u].ObjId, out var oSrc74b) && oSrc74b.IsPhaseSeparator;
                    if (!capNode74b) AdvectOutgoing(res, u, adjacency, settings, state); // v27 + v55.3 (п.74)
                }
            }

            // v55.5 (реестр п.21): ApplyFurnaceHeating ДО CapacityCells — нагрев печи доходит до
            // питаемой ячейки В ТОМ ЖЕ тике (снята однотиковая задержка). Q сети уже решён,
            // ячейки читают T выхода печи актуальным.
            foreach (var furnace in byId.Values.Where(o => o.Kind == ObjectKind.Furnace)) ApplyFurnaceHeating(res, furnace, settings, state);

            // === Ячейки полного смешения: Tank/Separator/Reactor ===
            if (state != null) foreach (var oK3 in byId.Values) if (oK3.Kind == ObjectKind.Tank || oK3.Kind == ObjectKind.Separator) state.PadVGasM3.Remove(oK3.Id); // v58.9.153 (К3-дочиста)
            CapacityCells(res, adjacency, settings, byId, keyIndex, state, ref maxChange);

            // R39-2 (Р-10, решение владельца 25.11): книга прайма сифона — обновление ПОСЛЕ ячеек
            // (решённые P узлов и актуальные уровни). Гистерезис: разрыв при P_hi < Psat − margin;
            // re-prime при P_hi > Psat + margin И погружении верхнего штюцера в жидкость K=3 тиков подряд.
            if (state != null)
            {
                foreach (var e43 in res.Edges)
                {
                    if (e43.PsatPa <= 0.0) continue;
                    bool hiIsA43 = e43.Za >= e43.Zb;
                    int hiIdx43 = hiIsA43 ? e43.IndexA : e43.IndexB;
                    if (hiIdx43 < 0 || hiIdx43 >= res.Nodes.Count) continue;
                    var hn43 = res.Nodes[hiIdx43];
                    if (hn43 == null || double.IsNaN(hn43.Pressure)) continue;
                    double pHiPa43 = hn43.Pressure * 1e5;
                    bool reSub43 = false;
                    if (byId.TryGetValue(hn43.ObjId, out var objHi43) && objHi43 != null && objHi43.IsPhaseSeparator)
                    {
                        int nzIdHi43 = hn43.IsVesselPad ? (hiIsA43 ? e43.NozzleIdA : e43.NozzleIdB) : hn43.NozzleId; // v2.3-п1.2: слитой конец — штуцер с ребра
                        var nzHi43 = objHi43.Nozzles?.FirstOrDefault(nn => nn != null && nn.Id == nzIdHi43);
                        if (nzHi43 != null)
                        {
                            double zNz43 = nzHi43.GetWorldPosition(objHi43).Item3;
                            double zL43 = Nozzle.LevelWorldZ(objHi43, Math.Max(0.0, Math.Min(1.0, objHi43.LiquidLevel)));
                            reSub43 = zL43 > zNz43;
                        }
                    }
                    const double primeMargin43 = 1000.0; // Па
                    const int primeTicks43 = 3;
                    int ticks43 = state.PipeUnprimeTicks.TryGetValue(e43.ConnId, out var tv43) ? tv43 : 0;
                    if (pHiPa43 < e43.PsatPa - primeMargin43) { state.PipeUnprimed[e43.ConnId] = true; state.PipeUnprimeTicks[e43.ConnId] = 0; }
                    else if (!reSub43) { state.PipeUnprimeTicks[e43.ConnId] = 0; } // без жидкости у верха сифон не заправится
                    else if (pHiPa43 > e43.PsatPa + primeMargin43) { state.PipeUnprimeTicks[e43.ConnId] = ticks43 + 1; if (ticks43 + 1 >= primeTicks43) state.PipeUnprimed[e43.ConnId] = false; }
                    else state.PipeUnprimeTicks[e43.ConnId] = 0;
                }
            }

            foreach (var hn in res.Nodes) if (hn.Role == NozzleRole.HxHotIn && !hn.Isolated) FinalizeHx(res, hn, adjacency, settings, keyIndex, state, byId); // v58.9.68
            // v51 (ТЗ владельца): фазные составы штюцеров Tank/Sep — ПОСЛЕ ячеек: из штуцера
            // ниже уровня идёт ЖИДКОСТЬ, выше — ГАЗ, на уровне — две фазы по доле (релаксация ±0.2 м).
            // v54.0 (решение владельца 12.11): ёмкость тождественна сепаратору — фазные составы
            // включены ПО УМОЛЧАНИЮ (отладочный гейт Q5B_PHASE снят; flash прошёл сверку Raoult).
            foreach (var o51ph in byId.Values)
                if (o51ph.Kind == ObjectKind.Tank || o51ph.Kind == ObjectKind.Separator) ApplyPhaseComposition51(res, o51ph, settings); // v58.9.10 TEMP-DIAG

            // v55.9 (реестр п.3, карта Э3): МИНИ-ИНВЕНТАРЬ ШТЮЦЕРА — верхний слой над фазными
            // составами: содержание штюцера смешивается с притоком и фазным составом выхода;
            // сглаживает переключение фаз при пересечении уровня с высотой штюцера
            if (settings.SimMode)
                _mergedNozzleEdgeX.Clear(); // v58.9.153 (К8): состав рёбер слитой ветки за тик обнуляется до мини-инвентаря
                ApplyNozzleMiniInventories(res, adjacency, settings, byId, state);

            foreach (var e in res.Edges)
            {
                var a = (e.IndexA >= 0) ? res.Nodes[e.IndexA] : null;
                var b = (e.IndexB >= 0) ? res.Nodes[e.IndexB] : null;
                if (e.Q >= 0)
                {
                    e.TIn = a != null ? a.Temperature : double.NaN;
                    e.TOut = b != null ? b.Temperature : double.NaN;
                    // v27: состав трассированной трубы уже установлен вытеснением — не перетираем
                    if (!e.InventoryUpdated)
                        e.MoleFractions = (a != null && a.MoleFractions != null) ? (double[])a.MoleFractions.Clone() : null;
                }
                else
                {
                    e.TIn = b != null ? b.Temperature : double.NaN;
                    e.TOut = a != null ? a.Temperature : double.NaN;
                    if (!e.InventoryUpdated)
                        e.MoleFractions = (b != null && b.MoleFractions != null) ? (double[])b.MoleFractions.Clone() : null;
                }
            }
            // v58.9.153 (К8, шаг 2): применение состава слитой ветки ПО РЁБРАМ (после копирующего цикла):
            // только нетрассированные рёбра с Published-составом слитой ветки — InventoryUpdated не трогаем,
            // Р-1 ниже не перетирает (фаза пишется до него).
            foreach (var kvM8 in _mergedNozzleEdgeX)
            {
                if (kvM8.Key < 0 || kvM8.Key >= res.Edges.Count) continue;
                var eM8 = res.Edges[kvM8.Key];
                if (eM8.InventoryUpdated) continue;
                if (settings == null || !settings.NozzleMiniInventory) continue;
                var xM8 = kvM8.Value;
                if (xM8 == null || xM8.Sum() <= 1e-12) continue;
                eM8.MoleFractions = (double[])xM8.Clone();
                if (state != null && state.PipeInventories.TryGetValue(eM8.ConnId, out var pinvM8) && pinvM8 != null && pinvM8.X != null && pinvM8.Cells > 0)
                {
                    int donorM8 = eM8.Q > 0 ? 0 : pinvM8.Cells - 1; // v58.9.154 (К8-постановка п.5): слитый состав — в ДОНОРНУЮ ячейку трубы (первую по ходу потока);
                    pinvM8.X[donorM8] = (double[])xM8.Clone(); // адвекция следующего тика разнесёт его по трубе; ρ/T ячеек не трогаем, InventoryUpdated не пишем
                }
            }
            // v2.3-п1.2 (Р-1): фаза на НЕТРАССИРОВАННЫЕ рёбра с ёмкостным АПСТРИМ-концом —
            // ПОСЛЕ копирующего цикла (иначе перетрётся составом ячейки). Трассированный состав не трогаем.
            foreach (var ePh in res.Edges)
            {
                if (ePh.InventoryUpdated) continue;
                int upIdxPh = ePh.Q >= 0 ? ePh.IndexA : ePh.IndexB;
                if (upIdxPh < 0) continue;
                var upPh = res.Nodes[upIdxPh];
                if (!upPh.IsVesselPad) continue;
                if (!byId.TryGetValue(upPh.ObjId, out var oPh) || oPh == null) continue;
                int nzIdPh = ePh.Q >= 0 ? ePh.NozzleIdA : ePh.NozzleIdB;
                string keyPh = oPh.Id + ":" + nzIdPh;
                double[] mixPh = null;
                if (state != null) state.NozzleInventories.TryGetValue(keyPh, out mixPh);
                if (mixPh == null) mixPh = PhaseCompositionForNozzle(oPh, nzIdPh, settings);
                if (mixPh != null && mixPh.Sum() > 1e-9) ePh.MoleFractions = (double[])mixPh.Clone();
            }
            foreach (var hn in res.Nodes) if (hn.MoleFractions != null) hn.MassFractions = MassFromMole(hn.MoleFractions);
            // v58.9.87: публикация согласованной тройки из фактического переноса.
            // Место ВАЖНО: после вытеснения по трубам и после копирования составов
            // узлов в рёбра — иначе перетирается. InventoryUpdated НЕ ставим.
            // Меняются только публикуемые величины; списание/уровни/давления не трогаются.
            foreach (var kvT in res.TickTransferVol)
            {
                int eiT = kvT.Key;
                if (eiT < 0 || eiT >= res.Edges.Count) continue;
                double vT = kvT.Value;
                if (vT <= 1e-15) continue;
                double[] mT;
                if (!res.TickTransferMass.TryGetValue(eiT, out mT) || mT == null) continue;
                double mTot = 0.0;
                for (int iT = 0; iT < mT.Length; iT++) mTot += mT[iT];
                if (mTot <= 1e-15) continue;
                var eT = res.Edges[eiT];
                // v58.9.88: интеграл кладём в поля УЧЁТА. Транспортные Q/Density/
                // MoleFractions не трогаем — ими питается смешение состава ниже по
                // потоку, их подмена возмущала давление подушки в хвосте дренажа.
                eT.TickVol = vT;
                eT.TickMass = mT;
            }

            // v55.2 (Дима З5, реестр п.82): ТО → трубы: в САМОМ КОНЦЕ Propagate протолкнуть узловую T
            // выхода ТО в ячейки примыкающих труб (первый порядок: вся труба получает T порта) —
            // так в ячейку попадает ФИНАЛЬНАя температура узла после всех итераций.
            if (settings.SimMode && state != null && settings.PipeInventory)
            {
                foreach (var e82 in res.Edges)
                {
                    if (e82.PipeVolume <= 1e-9) continue;
                    var na82 = res.Nodes.FirstOrDefault(n2 => n2.Key == e82.NodeAKey);
                    var nb82 = res.Nodes.FirstOrDefault(n2 => n2.Key == e82.NodeBKey);
                    double t82 = double.NaN;
                    if (na82 != null && (na82.Role == NozzleRole.HxHotOut || na82.Role == NozzleRole.HxColdOut) && !double.IsNaN(na82.Temperature)) t82 = na82.Temperature;
                    if (nb82 != null && (nb82.Role == NozzleRole.HxHotOut || nb82.Role == NozzleRole.HxColdOut) && !double.IsNaN(nb82.Temperature)) t82 = nb82.Temperature;
                    if (!double.IsNaN(t82))
                    {
                        state.PipeCellTemperatures[e82.ConnId] = t82;
                        // R35-а: единая T ребра — дублируется в pinv.Temp (инвентарь рёбер с ячейками)
                        if (state.PipeInventories.TryGetValue(e82.ConnId, out var pinv82) && pinv82 != null && pinv82.Temp != null)
                            for (int c82 = 0; c82 < pinv82.Cells; c82++) pinv82.Temp[c82] = t82;
                    }
                }
            }
        }

        /// <summary>
        /// Обработка одного узла: смешение T (и состава — для точек), потери тепла,
        /// охладитель/нагреватель. Реакции, уровни, фазы ёмкостей — в CapacityCells.
        /// </summary>
        private static void ProcessNode(
            HydraulicResult res, int u,
            List<List<int>> adjacency, HydraulicSettings settings,
            Dictionary<int, SceneObject> byId, Dictionary<string, int> keyIndex,
            SimulationState state, ref double maxChange,
            bool applySideEffects = true)
        {
            var hn = res.Nodes[u];
            if (hn.HxHotFixed) return;
            byId.TryGetValue(hn.ObjId, out var obj);
            bool isCapacity = obj != null && (obj.IsPhaseSeparator || obj.Kind == ObjectKind.Reactor);

            if (hn.Isolated && obj != null && !obj.IsPhaseSeparator) return;

            bool isHxNode = (hn.Role == NozzleRole.HxHotIn || hn.Role == NozzleRole.HxHotOut
                || hn.Role == NozzleRole.HxColdIn || hn.Role == NozzleRole.HxColdOut);
            if (isHxNode)
            {
                // КП4.1 (TASK_17): ApplyHxNode/SetHxOut передают только температуру — состав узла
                // ТО смешивается от входящих потоков, как у прочих проточных узлов (иначе состав
                // терялся на ТО: у ёмкости после ТО приток шёл без состава, «вода 0 %»).
                MixNodeComposition(res, u, adjacency, keyIndex);
                ApplyHxNode(res, hn, adjacency, settings, keyIndex, ref maxChange, state, byId); return;
            }

            double wT = 0, sT = 0;
            double[] mixN = null;
            double sN = 0;
            foreach (var ei in adjacency[u])
            {
                var e = res.Edges[ei];
                int srcIdx;
                if (e.NodeAKey == hn.Key) srcIdx = (e.IndexB >= 0) ? e.IndexB : GetIdx(keyIndex, e.NodeBKey);
                else if (e.NodeBKey == hn.Key) srcIdx = (e.IndexA >= 0) ? e.IndexA : GetIdx(keyIndex, e.NodeAKey);
                else srcIdx = -1;
                if (srcIdx < 0) continue;
                double qIn = (e.NodeBKey == hn.Key) ? Math.Max(0, e.Q) : Math.Max(0, -e.Q);
                if (qIn < MinFlow) continue;
                var src = res.Nodes[srcIdx];
                if (double.IsNaN(src.Temperature)) continue;
                wT += qIn * src.Temperature; sT += qIn;
                if (!isCapacity)
                {
                    // v27: вход составом трубы — по трассировке вытеснения (если труба обновлена в тике),
                    // иначе прежнее поведение (мгновенный состав узла-источника).
                    // Состав точек — мгновенная смесь входов (0.5/0.5-память убрана в Спринте 2а)
                    double[] xFlow = (e.InventoryUpdated && e.MoleFractions != null) ? e.MoleFractions : src.MoleFractions;
                    if (xFlow != null)
                    {
                        double mAvg = MolarMassOf(xFlow);
                        double srcDensity = HydraulicEngine.CalculateDensity(xFlow, src.Temperature,
                            double.IsNaN(src.Pressure) ? 1.0 : src.Pressure);
                        double moleFlow = qIn * srcDensity / Math.Max(1e-9, mAvg);
                        if (mixN == null) mixN = new double[xFlow.Length];
                        for (int i = 0; i < mixN.Length && i < xFlow.Length; i++) mixN[i] += moleFlow * xFlow[i];
                        sN += moleFlow;
                    }
                }
            }

            double tNew = sT > MinFlow ? wT / sT : double.NaN;

            if (double.IsNaN(tNew) && obj != null)
                tNew = obj.Temperature;

            // Потери тепла: и для проточных, и для заглушенных узлов (ревью п.2.3).
            // Для ёмкостных объектов (сепаратор/реактор) потери считаются один раз
            // в CapacityCells по состоянию ячейки — здесь не дублируем.
            if (applySideEffects && !double.IsNaN(tNew) && obj != null && !isCapacity)
                ApplyHeatLoss(obj, hn, tNew, sT, settings, isCapacity, ref tNew);

            if (double.IsNaN(tNew) && hn.HxHotFixed) tNew = hn.Temperature;

            // v58.4.6: КОМПРЕССОР — нагрев при сжатии. До правки узел нагнетания получал
            // температуру всаса (смешение входов внутреннего ребра "насоса"): газ сжимался
            // без роста температуры. Считаем T_out по политропе от P узлов всаса/нагнетания.
            if (obj != null && obj.Kind == ObjectKind.Compressor && hn.Role == NozzleRole.PumpOut && !double.IsNaN(tNew))
                tNew = CompressorOutletT(res, hn, tNew);

            double oldT = hn.Temperature;
            if (double.IsNaN(oldT) && !double.IsNaN(tNew)) maxChange = double.MaxValue;
            else if (!double.IsNaN(oldT) && !double.IsNaN(tNew)) maxChange = Math.Max(maxChange, Math.Abs(tNew - oldT));

            hn.Temperature = tNew;
            if (!isCapacity && mixN != null && sN > MinFlow)
            {
                for (int i = 0; i < mixN.Length; i++) mixN[i] /= sN;
                hn.MoleFractions = mixN;
            }

            if (applySideEffects && obj != null && !isCapacity)
            {
                if (obj.Kind == ObjectKind.Cooler && hn.Role == NozzleRole.CoolerOut)
                    hn.Temperature = ApplyThermalModel(obj, hn, hn.Temperature, sT, settings, cooling: true);
                if (obj.Kind == ObjectKind.Heater && hn.Role == NozzleRole.HeaterOut)
                    hn.Temperature = ApplyThermalModel(obj, hn, hn.Temperature, sT, settings, cooling: false);
            }
            // Ёмкостные объекты: состав, уровень, реакции — в CapacityCells
        }

        // КП4.1 (TASK_17, зам. Димы п.7, BUDCAD-ZAI-KP41-SEP-WATERLEVEL): смешение СОСТАВА узла
        // по входящим потокам — для узлов теплообменника. До правки оба выхода ProcessNode
        // (HxHotFixed-return и isHxNode→ApplyHxNode) стояли РАНЬШЕ блока смешения составов —
        // состав потока через ТО терялся: приток в ёмкость ниже по потоку приходил без состава
        // (xFlow=null → фолбэк DefaultMediumName → УВ-жидкость), не попадал в водяную фазу
        // инвентаря (nWiso≈0, vWiso≈0) — WaterLevel оставался ~0 при наливе воды. Формула — та
        // же, что смешение точек ProcessNode (v27): мольная смесь по q·ρ/M входящих рёбер.
        private static void MixNodeComposition(HydraulicResult res, int u, List<List<int>> adjacency, Dictionary<string, int> keyIndex)
        {
            var hnC = res.Nodes[u];
            double[] mixN = null; double sN = 0;
            foreach (var ei in adjacency[u])
            {
                var e = res.Edges[ei];
                int srcIdx;
                if (e.NodeAKey == hnC.Key) srcIdx = (e.IndexB >= 0) ? e.IndexB : GetIdx(keyIndex, e.NodeBKey);
                else if (e.NodeBKey == hnC.Key) srcIdx = (e.IndexA >= 0) ? e.IndexA : GetIdx(keyIndex, e.NodeAKey);
                else continue;
                if (srcIdx < 0) continue;
                double qIn = (e.NodeBKey == hnC.Key) ? Math.Max(0, e.Q) : Math.Max(0, -e.Q);
                if (qIn < MinFlow) continue;
                var src = res.Nodes[srcIdx];
                if (double.IsNaN(src.Temperature)) continue;
                double[] xFlow = (e.InventoryUpdated && e.MoleFractions != null) ? e.MoleFractions : src.MoleFractions;
                if (xFlow == null) continue;
                double mAvg = MolarMassOf(xFlow);
                double srcDensity = HydraulicEngine.CalculateDensity(xFlow, src.Temperature,
                    double.IsNaN(src.Pressure) ? 1.0 : src.Pressure);
                double moleFlow = qIn * srcDensity / Math.Max(1e-9, mAvg);
                if (mixN == null) mixN = new double[xFlow.Length];
                for (int i = 0; i < mixN.Length && i < xFlow.Length; i++) mixN[i] += moleFlow * xFlow[i];
                sN += moleFlow;
            }
            if (mixN != null && sN > MinFlow)
            {
                for (int i = 0; i < mixN.Length; i++) mixN[i] /= sN;
                hnC.MoleFractions = mixN;
            }
        }

        /// <summary>
        /// v58.4.6: температура нагнетания компрессора по политропе сжатия.
        /// v58.5.7: T_out = (T_in + 273.15)·(1 + ((P_out/P_in)^((k−1)/k) − 1)/η) − 273.15,
        /// η = 0.75. КПД применяется только к ПРИРАЩЕНИЮ температуры (политропный КПД),
        /// а не к абсолютной температуре — иначе нагрев завышается в разы.
        /// ПАКЕТ 65, Блок 1 (САНКЦИЯ ДАНА): ЗАКОН — степень сжатия определяется
        /// АБСОЛЮТНЫМИ давлениями; показатель политропы — по составу газа:
        ///   P1абс = P_вс + P_атм;  P2абс = P_нагн + P_атм;  P_атм = 1.01325 бар
        ///   ratio = P2абс / P1абс
        ///   T2s = T1·ratio^((k−1)/k);  T2 = T1 + (T2s − T1)/η
        ///   k = Cp/Cv смеси на всасе (для этана ≈ 1.19; НЕ константа 1.3)
        /// P_атм = 1.01325 — та же константа, что физика движка (CanvasControl_Add.cs:1060
        /// «P_абс = P_узла + 1.01325», базис 62: узловые P — ИЗБ). До ПАКЕТА 65 ratio
        /// считался по ИЗБ-давлениям узлов напрямую (3.0 вместо абс 1.9934) с k=1.3
        /// константой — двойной дефект: ошибка +67.3 °C на этане (1→3 бар изб) и
        /// неработоспособность в половине области применения (P_вс=0 изб — атм. всас,
        /// P_вс&lt;0 изб — вакуумный всас: штатные режимы компрессоров).
        /// Вырожденные режимы (Блок 1.2, обязательны): P1абс ≤ 0 — расчёт НЕ выполняется,
        /// T2 = T1, предупреждение один раз на аппарат; P2абс ≤ P1абс (нет сжатия —
        /// P_нагн=P_вс) — T2 = T1 (нет сжатия — нет нагрева).
        /// Клампы не новые: нагнетание не холоднее всаса; верхний лимит 1200 °C —
        /// существующий лимит движка.
        /// </summary>
        private static double CompressorOutletT(HydraulicResult res, HydraulicNode outNode, double tFallback)
        {
            const double pAtmBar = 1.01325;        // P_атм — как в физике движка (базис 62)
            const double etaPolytropic = 0.75;     // политропный КПД (не менялся)
            var inNode = res.Nodes.FirstOrDefault(n => n.ObjId == outNode.ObjId && n.Role == NozzleRole.PumpIn);
            if (inNode == null) return tFallback;
            double pIn = inNode.Pressure, pOut = outNode.Pressure;
            if (double.IsNaN(pIn) || double.IsNaN(pOut)) return tFallback;
            double tIn = double.IsNaN(inNode.Temperature) ? tFallback : inNode.Temperature;
            if (double.IsNaN(tIn)) return tFallback;
            double p1abs = pIn + pAtmBar, p2abs = pOut + pAtmBar;
            if (p1abs <= 0.0)
            {
                // ПАКЕТ 65 Блок 1.2: вырожденный режим — абсолютное давление всаса ≤ 0
                // (P_вс ≤ −1.01325 бар изб). Расчёт не выполняется: T2 = T1; предупреждение
                // один раз на аппарат. Раньше молча возвращался фолбэк без диагностики.
                WarnP1AbsOnce(res, outNode);
                return tIn;
            }
            if (p2abs <= p1abs) return tIn;   // не сжатие (расширение/простой/равенство) — T2 = T1
            double ratio = p2abs / p1abs;     // ЗАКОН: отношение АБСОЛЮТНЫХ давлений
            double k = PolytropicKOf(inNode.MoleFractions, tIn);
            // v58.5.7: КПД применяется к ПРИРАЩЕНИЮ температуры, а не к абсолютной
            double tInK = tIn + 273.15;
            double tOutK = tInK * (1.0 + (Math.Pow(ratio, (k - 1.0) / k) - 1.0) / etaPolytropic);
            double tOutC = tOutK - 273.15;
            if (tOutC < tIn) tOutC = tIn;        // страховка: нагнетание не холоднее всаса
            if (tOutC > 1200.0) tOutC = 1200.0;  // страховка от выбросов P (существующий лимит движка)
            return tOutC;
        }

        /// <summary>
        /// ПАКЕТ 65 Блок 1.1(б)/R1: показатель политропы k = Cp/Cv ПО СОСТАВУ на всасе.
        /// Cv = Cp − R/M (идеальный газ), k = Cp/Cv. Источник Cp ДОСЛОВНО — библиотека
        /// движка: ComponentLibrary.Items[i].HeatCapacityMass(T) (та же, что в
        /// ApplyThermalModel/ApplyHeatLoss через CpMassOf: массовые доли из мольных,
        /// CpVapor при T &gt; T3); M — MolarMassOf (мольно-взвешенная, кг/кмоль);
        /// R = 8.314 кДж/(кмоль·К) → R/M в кДж/(кг·К). Этан: Cp=1.75, M=30.07 →
        /// k = 1.75/(1.75 − 8.314/30.07) ≈ 1.188 (справочный k_этана ≈ 1.19).
        /// Состав не задан (null/пуст) или Cp/Cv вырождены → фолбэк ВОЗДУХ k = 1.4 —
        /// ЯВНО (комментарий в предупреждении не нужен: k=1.4 виден в коде и законен),
        /// НЕ молчаливая константа 1.3 (до ПАКЕТА 65 стояла 1.3).
        /// </summary>
        private static double PolytropicKOf(double[] moleFractions, double tIn)
        {
            const double kAir = 1.4;   // фолбэк: воздух (состав/Cp недоступны)
            if (moleFractions == null || moleFractions.Length == 0) return kAir;
            double sum = 0.0;
            for (int i = 0; i < moleFractions.Length; i++) sum += Math.Max(0.0, moleFractions[i]);
            if (sum <= 1e-9) return kAir;                 // состав пуст — воздух (явный фолбэк)
            double cp = CpMassOf(moleFractions, tIn);     // кДж/(кг·К) — источник движка (дословно)
            double mAvg = MolarMassOf(moleFractions);     // кг/кмоль — мольно-взвешенная
            if (cp <= 0.1 || mAvg <= 0.5) return kAir;    // вырожденный Cp — воздух (явный фолбэк)
            double rSpec = 8.314 / mAvg;                  // R/M, кДж/(кг·К)
            double cv = cp - rSpec;                       // Cv = Cp − R/M (идеальный газ)
            if (cv <= 0.05 * cp) return kAir;             // Cv вырожден — воздух (явный фолбэк)
            return cp / cv;                               // k = Cp/Cv
        }

        /// <summary>
        /// ПАКЕТ 65 Блок 1.2: предупреждение «компрессор: абсолютное давление всаса ≤ 0 —
        /// нагрев не считается» — ОДИН раз на аппарат (статический набор ObjId; узлы
        /// создаются заново каждый тик, без статической дедупликации предупреждение
        /// спамило бы каждый тик). В res.Warnings, НЕ в Errors: расчёт продолжается,
        /// T2 = T1 — это диагностика вырожденной сцены, не блокировка.
        /// </summary>
        private static readonly object _warnP1AbsLock = new object();
        private static readonly HashSet<int> _warnedP1AbsObjIds = new HashSet<int>();
        private static void WarnP1AbsOnce(HydraulicResult res, HydraulicNode outNode)
        {
            lock (_warnP1AbsLock)
            {
                if (_warnedP1AbsObjIds.Contains(outNode.ObjId)) return;
                _warnedP1AbsObjIds.Add(outNode.ObjId);
            }
            res.Warnings.Add("компрессор: абсолютное давление всаса ≤ 0 — нагрев не считается");
        }

        /// <summary>
        /// v34 (замечание технолога): тепловая модель нагревателя/охладителя.
        /// Режим ΔT (UsePowerMode=false) — прежний: фиксированная дельта независимо от расхода.
        /// Режим мощности (UsePowerMode=true): ΔT = Q/(ṁ·cp), где Q = PowerKw·(LoadPercent/100).
        /// Способность нагрева зависит от расхода: при большом ṁ дельта мала, при малом ṁ — велика.
        /// Для охладителя выход клампится до T_окр (нагреть выше воздуха нечем);
        /// для нагревателя ΔT ограничена 1200 °C (страховка ṁ→0).
        /// </summary>
        private static double ApplyThermalModel(SceneObject obj, HydraulicNode hn, double tOut, double sT_m3s,
            HydraulicSettings settings, bool cooling)
        {
            double load = Math.Max(0, Math.Min(100, obj.LoadPercent)) / 100.0;
            // v36 (ревью 2): нулевой/микроскопический расход — теплового эффекта нет в ОБОИХ
            // режимах (раньше ΔT-режим «охлаждал» неподвижный поток — несогласованность
            // с режимом мощности, где эффект при ṁ→0 отсутствует).
            if (sT_m3s <= MinFlow) return tOut;
            if (obj.UsePowerMode)
            {
                if (obj.PowerKw <= 0)
                {
                    // v36 (ревью 1): режим мощности включён, Q не задано — эффекта НЕТ.
                    // Раньше молча подхватывался старый режим ΔT — вводило в заблуждение.
                    return tOut;
                }
                double rho = HydraulicEngine.CalculateDensity(hn.MoleFractions, tOut,
                    double.IsNaN(hn.Pressure) ? 1.0 : hn.Pressure);
                double cp = CpMassOf(hn.MoleFractions, tOut);
                double mDot = sT_m3s * rho;
                if (mDot > 1e-9 && cp > 0.1)
                {
                    double dt = (obj.PowerKw * 1000.0 * load) / (mDot * cp * 1000.0);
                    if (cooling) return Math.Max(settings.AmbientTemperature, tOut - dt);
                    return tOut + Math.Min(1200.0, dt);
                }
                return tOut;
            }
            if (cooling) return Math.Max(settings.AmbientTemperature, tOut - Math.Abs(obj.DeltaT) * load);
            return tOut + Math.Abs(obj.DeltaT) * load; // R34 (2.9, ревью): 0% нагрузки — полный нагрев; теперь учтён load
        }

        /// <summary>
        /// Потери тепла по UA-модели: Q_loss = UA·(T − T_окр), UA = HeatLossCoeff·A,
        /// A ≈ 4.84·V^(2/3). HeatLossCoeff — Вт/(м²·К). При потоке — ΔT = Q_loss/(ṁ·cp);
        /// без потока (ёмкость) — первый порядок за dt: T' = T_окр + (T−T_окр)·exp(−UA·dt/C).
        /// HeatLossCoeff = 0 → потерь нет (как раньше).
        /// </summary>
        private static void ApplyHeatLoss(SceneObject obj, HydraulicNode hn, double tIn, double sT_m3s,
            HydraulicSettings settings, bool isCapacity, ref double tNew)
        {
            double ua = UaOf(obj);
            if (ua <= 0 || double.IsNaN(tIn)) return;
            double tAmb = settings.AmbientTemperature;
            double dt = settings.SimMode ? Math.Max(0.01, settings.TimeStepSeconds) : 1.0;

            if (sT_m3s > MinFlow)
            {
                // Релаксация по времени пребывания (ревью v12 п.3): T_out = tAmb + (tIn − tAmb)·exp(−UA/(ṁ·cp)).
                // Поток холоднее среды → член (tIn − tAmb) отрицателен → T плавно растёт к tAmb, без скачка Math.Max.
                // При ṁ→0 экспонента → 0 → T_out → tAmb; при большом ṁ → T_out ≈ tIn.
                double rho = HydraulicEngine.CalculateDensity(hn.MoleFractions, tIn, hn.Pressure);
                double cp = CpMassOf(hn.MoleFractions, tIn); 
                double mDot = sT_m3s * rho; 
                if (mDot > 1e-9 && cp > 0.1)
                    tNew = tAmb + (tIn - tAmb) * Math.Exp(-ua / (mDot * cp * 1000.0));
            }
            else
            {
                // Заглушенный узел/ёмкость без потока: остывание первого порядка, C = ρ·cp·V (Дж/К)
                double[] x = hn.MoleFractions;
                double rho = HydraulicEngine.CalculateDensity(x, tIn, hn.Pressure);
                double cp = CpMassOf(x, tIn) * 1000.0; 
                double cVol = rho * cp * Math.Max(0.001, obj.Volume); 
                if (cVol > 0)
                    tNew = tAmb + (tIn - tAmb) * Math.Exp(-ua * dt / cVol);
            }
        }

        private static double UaOf(SceneObject o)
        {
            double k = o.HeatLossCoeff;
            if (k <= 0) return 0;
            double v = Math.Max(0.001, o.Volume);
            double area = 4.84 * Math.Pow(v, 2.0 / 3.0); 
            return k * area; 
        }

        private static double CpMassOf(double[] moleFractions, double tC)
        {
            if (moleFractions == null) return 2.0;
            double[] w = MassFromMole(moleFractions); if (w == null) return 2.0;
            double cp = 0; int maxC = Math.Min(ComponentLibrary.MaxComponents, w.Length);
            for (int i = 0; i < maxC && i < ComponentLibrary.Items.Count; i++)
                if (w[i] > 0) cp += w[i] * ComponentLibrary.Items[i].HeatCapacityMass(tC);
            return Math.Max(0.5, cp); 
        }

        private static double GetCellTemp(SceneObject obj, HydraulicNode repNode, HydraulicSettings settings)
        {
            if (repNode != null && !double.IsNaN(repNode.Temperature)) return repNode.Temperature;
            if (!double.IsNaN(obj.Temperature)) return obj.Temperature;
            return settings.AmbientTemperature;
        }

        /// <summary>
        /// Ячейки полного смешения для Tank/Separator/Reactor.
        /// Молный баланс: N_i(t+Δt) = N_i(t) + Δt·(Σвх n̂_i − n̂_вых·x_i).
        /// Сепаратор: flash ячейки → деление молей на фазы → уровень, массы, давление.
        /// Стационар (state==null): состав = мгновенная расходно-взвешенная смесь входов.
        /// </summary>
        private static void CapacityCells(
            HydraulicResult res, List<List<int>> adjacency, HydraulicSettings settings,
            Dictionary<int, SceneObject> byId, Dictionary<string, int> keyIndex,
            SimulationState state, ref double maxChange)
        {
            int totalNodes = res.Nodes.Count; 
            int maxC = ComponentLibrary.MaxComponents;
            bool simMode = settings.SimMode && state != null;
            double dt = settings.SimMode ? Math.Max(0.01, settings.TimeStepSeconds) : 1.0; 

            // Группировка узлов по ёмкостным объектам (индексы — без IndexOf)
            var byObj = new Dictionary<int, List<int>>();
            for (int u = 0; u < totalNodes; u++)
            {
                var hn = res.Nodes[u];
                if (!byId.TryGetValue(hn.ObjId, out var o)) continue;
                if (!(o.IsPhaseSeparator || o.Kind == ObjectKind.Reactor)) continue;
                if (hn.Isolated && !o.IsPhaseSeparator) continue; 
                if (!byObj.TryGetValue(hn.ObjId, out var list)) { list = new List<int>(); byObj[hn.ObjId] = list; }
                list.Add(u);
            }
            if (byObj.Count == 0) return;

            // TASK_18 (А-1/Б-2): суммарный знаковый приток узла [м³/с] — один проход по рёбрам на вызов
            // (O(E) раз за тик, к скорости не чувствительно); используется допуском Э12-аудита ниже.
            Dictionary<int, double> netQByNode38 = null;

            foreach (var kv in byObj)
            {
                int objId = kv.Key;
                var nodes = kv.Value;
                var obj = byId[objId];

                double[] moleIn = new double[maxC];
                double feedVol = 0, outVol = 0;
                // BUDcad 2.3-60 Блок 3: аккумулятор СПИЛЛА за тик (кмоль/компонент + объём, м³) —
                // публикация в TT-канал рёбер водослива после финального сплита (внизу метода).
                double[] spillTick60 = new double[maxC]; double spillTickV60 = 0.0;
                // v47 (замечания технолога п.7/8): приток разделяется на ЖИДКОСТЬ и ГАЗ
                // по flash входного потока (β входа): вода при T<Tкип — β=0 → вся жидкость;
                // накопление уровня учитывает только жидкостную часть; газ — в мольный баланс.
                double feedLiq = 0, feedGas = 0;
                // v54.0 (изохорная модель, B2): мольные потоки притока/выхода ПО ФАЗАМ
                // (ниже уровня — жидкость, выше — пар); объёмные выходы — по высоте штюцера.
                double[] moleInLiq = new double[maxC], moleInGas = new double[maxC];
                double outVolLiq = 0, outVolGas = 0, outVolW = 0;
                var outFlows2 = new List<(double qSgn, double qAbs, double z, int edgeIdx)>(); // v55.8 (п.2)+w51; R34 (P0-1): знаковый снимок — Q ребра возвращается СО ЗНАКОМ фактического потока (лимитер не разворачивает поток)
                bool substepped2 = false; // v55.8: подшаги отработали в этом тике (финальный split не нужен)
                bool hasPhaseSplit = obj.IsPhaseSeparator;
                // v58.9.1: окно фазового перехода штуцера — из настроек (дефолты = прежний литерал 0.2)
                double bandNz = (settings != null) ? settings.NozzleBandM : 0.0; // v58.9.5: фолбэк = авто-окно.
                bool smoothNz = (settings != null) && settings.NozzleSmoothBand;
                double hLiqPrev = Nozzle.LevelWorldZ(obj, obj.LiquidLevel);
                double hWaterPrev = Nozzle.LevelWorldZ(obj, Math.Max(0.0, Math.Min(obj.LiquidLevel, obj.WaterLevel))); // v55.0: верх слоя воды
                double[] xLPrev = NormalizeTo(obj.LiquidComposition, maxC);
                double[] yGPrev = NormalizeTo(obj.VaporComposition, maxC);
                double[] xWPrev = (obj.WaterComposition != null && obj.WaterComposition.Count > 0) ? NormalizeTo(obj.WaterComposition, maxC) : null;
                if (xLPrev == null) xLPrev = NormalizeTo(obj.Composition, maxC);
                if (yGPrev == null) yGPrev = xLPrev;
                if (xWPrev == null) { xWPrev = new double[maxC]; for (int iw0 = 0; iw0 < maxC; iw0++) if (string.Equals(ComponentLibrary.NameAt(iw0), "Вода", StringComparison.OrdinalIgnoreCase)) xWPrev[iw0] = 1.0; }
                // R30 (итерация-9, решение КП2.1-В.2): n_prev ПОДУШКИ. Первый тик — идеальный газ
                // по заданному оператором GasPressure (УВ-доля и водяная доля по VaporComposition);
                // далее — rolling по подшагам (релаксация самограничена, заморозка не нужна).
                if (simMode && !state.PadVaporMoles.ContainsKey(objId))
                {
                    double vG0_27b = Math.Max(0.01 * obj.Volume, obj.Volume - Math.Max(0.0, Math.Min(1.0, obj.LiquidLevel)) * obj.Volume);
                    double pPad0_27b = Math.Max(0.001, obj.GasPressure); // v58.6.1: пол 0.001 (MinPressureBar)
                    double TK0_27b = Math.Max(Math.Max(obj.Temperature, settings.AmbientTemperature), -100.0) + 273.15;
                    double padTot0_27b = pPad0_27b * vG0_27b * 100.0 / Math.Max(1e-9, 8.314 * TK0_27b);
                    double[] xVap0_27b = NormalizeTo(obj.VaporComposition, maxC) ?? NormalizeTo(obj.Composition, maxC);
                    double uvFrac27b = 1.0, wFrac27b = 0.0;
                    if (xVap0_27b != null && xVap0_27b.Sum() > 1e-9)
                    {
                        uvFrac27b = 0.0;
                        string[] dryNames27b = { "Азот", "Кислород", "Водород", "Метан", "Оксид углерода", "Диоксид углерода" };
                        for (int i27b = 0; i27b < maxC && i27b < ComponentLibrary.Items.Count; i27b++)
                        {
                            double f27b = Math.Min(1.0, Math.Max(0.0, xVap0_27b[i27b]));
                            if (ComponentLibrary.NameAt(i27b) == "Вода") { wFrac27b = f27b; continue; }
                            bool dry27b = false;
                            for (int k27b = 0; k27b < dryNames27b.Length; k27b++)
                                if (string.Equals(ComponentLibrary.NameAt(i27b), dryNames27b[k27b], StringComparison.OrdinalIgnoreCase)) { dry27b = true; break; }
                            if (!dry27b) uvFrac27b += f27b;
                        }
                        uvFrac27b = Math.Min(1.0, uvFrac27b);
                    }
                    state.PadVaporMoles[objId] = padTot0_27b * uvFrac27b;
                    state.PadWaterVaporMoles[objId] = padTot0_27b * wFrac27b;
                }
                // R30 (В.2): темп релаксации подушки — экспонента за подшаг/тик (считается в точках вызова)
                double padTau30 = Math.Max(1e-3, settings.PadCondensationTauSeconds);
                double tempMixW = 0, tempMixS = 0;
                // w48 (телеметр А1, разбор Димы 19.11): где теряется вода — инвентарь/приток/β входа
                double telInWaterLiq = 0, telInWaterGas = 0, telBetaInSum = 0, telXfWater = 0;
                int telBetaCnt = 0, iWtel = -1;
                for (int itel = 0; itel < maxC && itel < ComponentLibrary.Items.Count; itel++)
                    if (string.Equals(ComponentLibrary.NameAt(itel), "Вода", StringComparison.OrdinalIgnoreCase)) { iWtel = itel; break; }

                // v58.4.2: закрыт ли ВЕРХНИЙ (газовый) штуцер ёмкости. Кромка — тот же критерий,
                // что у водослива (R38): max мировая отметка среди ПОДКЛЮЧЁННЫХ штуцеров объекта.
                // «Закрыт» — у узла верхнего штуцера нет ни одного живого ребра: adjacency строится
                // БЕЗ рёбер с e.IsClosed (HydraulicEngine, разрыв графа по фактически закрытой
                // арматуре v21-B4), поэтому пустой список = все связи штуцера перекрыты.
                // Внутренние рёбра ёмкости (ConnId<0, OwnerObjId==objId) — не внешние связи, не в счёт
                // (тот же критерий, что у баланса притока/выхода ниже).
                // Давление подушки здесь НЕ рассчитывается: берётся obj.GasPressure — то поле,
                // которое уже ведёт блок подушки/изохорного split (ниже в этом же методе).
                bool topNozzleClosed42 = false;
                bool warnEq42 = false; // v58.5.1: приток остановлен согласованием подушки с сетью
                // v2.3-п1.2 (находка 4): слитой узел — верх среди ВСЕХ штуцеров по max z;
                // открытость — по рёбрам с NozzleIdA/B == topId (семантика «верх закрыт» сохранена).
                bool mergedTop42 = false;
                foreach (var ui42m in nodes) if (res.Nodes[ui42m].IsVesselPad) { mergedTop42 = true; break; }
                if (mergedTop42 && obj.Nozzles != null && obj.Nozzles.Count > 0)
                {
                    Nozzle topNz42 = null; double zTop42m = double.NegativeInfinity;
                    foreach (var nz42m in obj.Nozzles)
                    {
                        if (nz42m == null) continue;
                        double z42m = nz42m.GetWorldPosition(obj).Item3;
                        if (z42m > zTop42m) { zTop42m = z42m; topNz42 = nz42m; }
                    }
                    bool anyOpen42m = false;
                    if (topNz42 != null)
                        foreach (var e42m in res.Edges)
                        {
                            if (e42m.IsClosed) continue;
                            if (e42m.ConnId < 0 && e42m.OwnerObjId == objId) continue;
                            bool touches = (e42m.IndexA >= 0 && res.Nodes[e42m.IndexA].ObjId == objId && e42m.NozzleIdA == topNz42.Id)
                                        || (e42m.IndexB >= 0 && res.Nodes[e42m.IndexB].ObjId == objId && e42m.NozzleIdB == topNz42.Id);
                            if (touches) { anyOpen42m = true; break; }
                        }
                    topNozzleClosed42 = !anyOpen42m;
                }
                else
                {
                    int topNode42 = -1; double zTop42 = double.NegativeInfinity;
                    foreach (var ui42 in nodes)
                    {
                        var hn42 = res.Nodes[ui42];
                        var nz42 = obj.Nozzles != null ? obj.Nozzles.FirstOrDefault(nn => nn != null && nn.Id == hn42.NozzleId) : null;
                        if (nz42 == null) continue;
                        double z42 = nz42.GetWorldPosition(obj).Item3;
                        if (z42 > zTop42) { zTop42 = z42; topNode42 = ui42; }
                    }
                    if (topNode42 >= 0)
                    {
                        bool anyOpen42 = false;
                        foreach (var ei42 in adjacency[topNode42])
                        {
                            var e42 = res.Edges[ei42];
                            if (e42.ConnId < 0 && e42.OwnerObjId == objId) continue; // внутреннее ребро ёмкости
                            if (e42.IsClosed) continue;
                            anyOpen42 = true; break;
                        }
                        topNozzleClosed42 = !anyOpen42;
                    }
                }

                // BUDcad 2.3-59 Блок 1 (Ш1/Ш2): CellLedger — единый владелец e.Q по пути ячейки.
                // Рёбра ячейки касаются ledger при первом обращении; QNet фиксируется по решённому
                // расходу сети — из пути ячейки e.Q больше НЕ пишет никто (кроме единственной
                // публикации e.Q = qNet в конце обработки объекта ниже). Отказы/урезания — в ledger.
                var objEdges59 = new List<int>();
                var inflowEdges59 = new List<int>();
                double acceptF74 = 1.0, keepF67 = 1.0; // факторы гейтов приёма (k74/keep67) — для AcceptedV
                CellEdgeLedger Led59(int eiX)
                {
                    CellEdgeLedger lx;
                    if (!res.CellLedger.TryGetValue(eiX, out lx))
                    {
                        lx = new CellEdgeLedger { QNet = res.Edges[eiX].Q, MolByComp = new double[maxC] };
                        res.CellLedger[eiX] = lx;
                    }
                    return lx;
                }
                foreach (var nodeIdxL59 in nodes)
                    foreach (var eiL59 in adjacency[nodeIdxL59])
                    {
                        var eL59 = res.Edges[eiL59];
                        if (eL59.ConnId < 0 && eL59.OwnerObjId == objId) continue; // внутренние рёбра ёмкости — не в счёт (тот же критерий, что у баланса ниже)
                        if (!objEdges59.Contains(eiL59)) objEdges59.Add(eiL59);
                        Led59(eiL59);
                    }

                foreach (var nodeIdx in nodes)
                {
                    var hn = res.Nodes[nodeIdx];
                    foreach (var ei in adjacency[nodeIdx])
                    {
                        var e = res.Edges[ei];
                        // v43 (аудит 2.3): внутренние рёбра ёмкости (штюцер↔штюцер того же объекта,
                        // ConnId<0, OwnerObjId==объект) НЕ являются внешними входами/выходами —
                        // из баланса ячейки исключаются (иначе паразитная самоциркуляция).
                        if (e.ConnId < 0 && e.OwnerObjId == objId) continue;
                        // Q > 0 — поток A → B; Q < 0 — поток B → A (ревью п.2.1).
                        // Вход в ячейку: (B==узел и Q>0) или (A==узел и Q<0).
                        // Выход из ячейки: (A==узел и Q>0) или (B==узел и Q<0).
                        double q = e.Q;
                        bool isIn = (e.NodeBKey == hn.Key && q > MinFlow) || (e.NodeAKey == hn.Key && q < -MinFlow);
                        bool isOut = (e.NodeAKey == hn.Key && q > MinFlow) || (e.NodeBKey == hn.Key && q < -MinFlow);
                        if (!isIn && !isOut) continue;
                        if (isIn)
                        {
                            double qIn = Math.Abs(q);
                            int srcIdx = (e.NodeBKey == hn.Key)
                                ? ((e.IndexA >= 0) ? e.IndexA : GetIdx(keyIndex, e.NodeAKey))
                                : ((e.IndexB >= 0) ? e.IndexB : GetIdx(keyIndex, e.NodeBKey));
                            var src = (srcIdx >= 0) ? res.Nodes[srcIdx] : null;
                            // v58.4.2 (дефект «уровень 100 % при закрытом верхе»): газовая подушка
                            // сжата до давления источника — притока больше нет. Условие: верхний штуцер
                            // перекрыт И P подушки (obj.GasPressure, ведётся блоком подушки/split)
                            // достигло давления источника этого потока (src.Pressure, бар).
                            // Штатный режим с открытым верхом (перелив) не затронут: при живом ребре
                            // верхнего штуцера topNozzleClosed42 = false и проверка не срабатывает.
                            if (topNozzleClosed42 && src != null && !double.IsNaN(src.Pressure)
                                && obj.GasPressure >= src.Pressure)
                            {
                                TechScheme.GgaSolver.TempD97bTrace.Push("tp_zero_in v58.5.1: " + obj.Name + " Ppad=" + obj.GasPressure.ToString("0.####") + " topClosed=" + topNozzleClosed42 + " srcP=" + ((src != null && !double.IsNaN(src.Pressure)) ? src.Pressure.ToString("0.####") : "nan")); // TEMP-DIAG D97b
                                // BUDcad 2.3-59 Блок 1: e.Q НЕ обнуляется — отказ притока виден в ledger
                                // (RejectedV при публикации); e.Q держит qNet (З7), пересогласование с сетью
                                // наступит решателем следующего тика от давления подушки.
                                warnEq42 = true;               // v58.5.1: локальный флаг, объявлен рядом с topNozzleClosed42
                                continue;
                            }
                            feedVol += qIn;
                            inflowEdges59.Add(ei); // BUDcad 2.3-59 Блок 1: приточное ребро (не отказано tp_zero) — для AcceptedV
                            if (src != null && !double.IsNaN(src.Temperature))
                            {
                                // v27: состав входа — с выхода трубы (вытеснение), если труба трассирована
                                double[] xFlow = (e.InventoryUpdated && e.MoleFractions != null) ? e.MoleFractions : src.MoleFractions;
                                // R31 (итерация-9, решение КП2.1-В.5): наследование состава приёмника
                                // УБРАНО (недетерминированное граничное условие, ломает воспроизводимость).
                                // Источник без состава → дефолтная среда настроек; не задана — приток
                                // без молей + запись в диагностический канал.
                                if (xFlow == null && !string.IsNullOrEmpty(settings.DefaultMediumName))
                                {
                                    int iDef31 = -1;
                                    for (int ii31 = 0; ii31 < maxC && ii31 < ComponentLibrary.Items.Count; ii31++)
                                        if (string.Equals(ComponentLibrary.NameAt(ii31), settings.DefaultMediumName, StringComparison.OrdinalIgnoreCase)) { iDef31 = ii31; break; }
                                    if (iDef31 >= 0)
                                    {
                                        xFlow = new double[maxC];
                                        xFlow[iDef31] = 1.0;
                                    }
                                }
                                if (xFlow == null)
                                    SessionLog.Write($"[DIAG В.5] приток без состава: ребро в «{obj.Name}», источник не задаёт состав и DefaultMediumName не задан — моли притока не приходят");
                                if (xFlow != null)
                                {
                                    double mAvg = MolarMassOf(xFlow);
                                    // w50 (спринт 1, ревью D4): моли притока — по плотности РЕБРА (та же ρ,
                                    // что в R и head), а не по flash у ИСТОЧНИКА: вода 100 °C при P≈1 бар
                                    // давала паровую ветку 0,59 кг/м³ вместо ~958 — сеть переносила тонны,
                                    // ячейка получала килограммы (×1600). При ρ ребра недоступной — прежний расчёт.
                                    double rhoSrcCalc50 = HydraulicEngine.CalculateDensity(xFlow, src.Temperature, double.IsNaN(src.Pressure) ? 1.0 : src.Pressure);
                                    // R35-а (единый поток): моли притока — по ρ ВЫХОДНОЙ ячейки ребра (pinv),
                                    // согласовано с Q и составом пришедшего потока (В.1 мольная консервативность);
                                    // e.Density и ρ источника — фолбэки (in-иерархия: pinv → edge → src).
                                    double srcDensityPinv35 = double.NaN;
                                    if (state != null && state.PipeInventories.TryGetValue(e.ConnId, out var pinv35) && pinv35 != null && pinv35.Rho != null)
                                    {
                                        bool inA35 = (e.NodeAKey == hn.Key);
                                        int outCell35 = inA35 ? (e.Q > 0 ? 0 : pinv35.Cells - 1) : (e.Q > 0 ? pinv35.Cells - 1 : 0);
                                        srcDensityPinv35 = pinv35.Rho[outCell35];
                                    }
                                    double srcDensity = (srcDensityPinv35 > 1e-6) ? srcDensityPinv35 : ((e.Density > 1e-6) ? e.Density : rhoSrcCalc50);
                                    // v58.9.176 (Ш1, вердикт архитектора 21.12 ~23:2x, ОДНО место — приём молей в ёмкость):
                                    // инвариант «вода притока попадает в «Вода» при любом level/splitDone». Состав ребра
                                    // (Composition53, 166/167) описывает ФАЗНОЕ окно штуцера ЁМКОСТИ и при входящем потоке
                                    // рассинхронизируется с ρ ребра (замер 0А47: состав = азот 95.4 % при ρ=993 — вода
                                    // пишется в «сухой газ», pIso подушки взлетает 1→10.9 бар за тик). Замена состава —
                                    // ТОЛЬКО при рассинхроне «ρ ребра жидкостная (≥500 кг/м³), а ρ(состав) газовая
                                    // (<100 кг/м³)»: тогда масса пришла как жидкость и обязана быть распределена как
                                    // жидкость — по фактическому составу выходной ячейки инвентаря. Согласованные
                                    // случаи (D97б: ρ и состав оба газовые) не трогаются — канон D97b остаётся как есть.
                                    if (qIn > 0 && srcDensity >= 500.0)
                                    {
                                        double rhoXf53 = HydraulicEngine.CalculateDensity(xFlow, src.Temperature, double.IsNaN(src.Pressure) ? 1.0 : src.Pressure);
                                        if (rhoXf53 < 100.0 && state != null && state.PipeInventories.TryGetValue(e.ConnId, out var pinv35b) && pinv35b != null && pinv35b.X != null)
                                        {
                                            bool inA35b = (e.NodeAKey == hn.Key);
                                            int outCell35b = inA35b ? (e.Q > 0 ? 0 : pinv35b.Cells - 1) : (e.Q > 0 ? pinv35b.Cells - 1 : 0);
                                            if (outCell35b >= 0 && outCell35b < pinv35b.X.Length && pinv35b.X[outCell35b] != null && pinv35b.X[outCell35b].Sum() > 1e-9)
                                            {
                                                xFlow = (double[])pinv35b.X[outCell35b].Clone();
                                                mAvg = MolarMassOf(xFlow);
                                            }
                                        }
                                    }
                                    double moleFlow = qIn * srcDensity / Math.Max(1e-9, mAvg);
                                    var ledIn59 = Led59(ei);
                                    if (ledIn59.AcceptedMol == null) ledIn59.AcceptedMol = new double[maxC]; // BUDcad 2.3-59 Блок 1: приточные моли (до гейтов k74/keep67 — масштаб гейтов ниже)
                                    for (int i = 0; i < maxC && i < xFlow.Length; i++)
                                    {
                                        moleIn[i] += moleFlow * xFlow[i];
                                        ledIn59.AcceptedMol[i] += moleFlow * xFlow[i] * dt; // BUDcad 2.3-59 Блок 1: принятые моли по ребру — в ledger
                                    }
                                    // w50 (спринт 1): телеметрия ребра — сигнатура звена D4 (ρ_edge/ρ_src)
                                    SessionLog.Write($"PIPE-ТЕЛЕМ «{obj.Name}» in: Q={qIn:0.####} м³/с, ρ_edge={srcDensity:0.##}, ρ_src={rhoSrcCalc50:0.##} кг/м³, xW={((iWtel >= 0 && iWtel < xFlow.Length) ? xFlow[iWtel] : 0.0):0.####}");
                                    tempMixW += qIn * src.Temperature; tempMixS += qIn;
                                    // v47: доля ЖИДКОСТИ притока — по flash входного потока (β входа)
                                    if (settings != null && settings.DynamicCapacity)
                                    {
                                        // v55.7 (реестр п.16): flash входного потока НА ГЛУБИНЕ ШТЮЦЕРА —
                                        // вход балансируется против гидростатики на глубине (BoundaryP узла,
                                        // v47b), а не против P у поверхности: столб жидкости над штюцером
                                        // (+0.3–0.5 бар) снижает отгон притока — лёгкие компоненты не
                                        // «испаряются» при входе под слой
                                        int nzIdIn16 = hn.IsVesselPad ? e.NozzleIdB : hn.NozzleId; // v2.3-п1.2: приток — ёмкость конец B
                                        var nzIn16 = obj.Nozzles != null ? obj.Nozzles.FirstOrDefault(nz2 => nz2 != null && nz2.Id == nzIdIn16) : null;
                                        double betaIn = FlashEngine.FlashFor(xFlow, PressureAtNozzleDepth(obj, nzIn16), src.Temperature).Beta;
                                        feedLiq += qIn * (1.0 - betaIn);
                                        feedGas += qIn * betaIn;
                                        // v54.0: мольное разбиение притока по фазам
                                        for (int i = 0; i < maxC && i < xFlow.Length; i++)
                                        {
                                            moleInLiq[i] += moleFlow * xFlow[i] * (1.0 - betaIn);
                                            moleInGas[i] += moleFlow * xFlow[i] * betaIn;
                                        }
                                        // w48 (телеметр А1): сколько воды реально приходит в ячейку и в какой фазе
                                        if (iWtel >= 0 && iWtel < xFlow.Length)
                                        {
                                            telInWaterLiq += moleFlow * xFlow[iWtel] * (1.0 - betaIn);
                                            telInWaterGas += moleFlow * xFlow[iWtel] * betaIn;
                                            telXfWater = Math.Max(telXfWater, xFlow[iWtel]);
                                        }
                                        telBetaInSum += betaIn; telBetaCnt++;
                                    }
                                }
                            }
                        }
                        else
                        {
                            // v58.5.2: вакуум — дренаж прекращается; сеть и ячейка согласованы
                            if (topNozzleClosed42 && obj.GasPressure <= 0.02) { TechScheme.GgaSolver.TempD97bTrace.Push("tp_zero_vacuum v58.5.2: " + obj.Name + " Ppad=" + obj.GasPressure.ToString("0.####")); warnEq42 = true; continue; } // BUDcad 2.3-59 Блок 1: e.Q не трогаем — отказ оттока виден в ledger (RejectedV) // TEMP-DIAG D97b
                            // v58.5.2: ёмкость пуста И верх закрыт — выхода нет; при открытом верхе газовый выход законен
                            if (obj.LiquidLevel <= 0 && topNozzleClosed42) { TechScheme.GgaSolver.TempD97bTrace.Push("tp_zero_empty v58.5.2: " + obj.Name + " lvl=" + obj.LiquidLevel.ToString("0.####")); warnEq42 = true; continue; } // BUDcad 2.3-59 Блок 1: e.Q не трогаем — отказ оттока виден в ledger (RejectedV) // TEMP-DIAG D97b
                            double qOut = Math.Abs(q);
                            outVol += qOut;
                            // v54.0: объёмный выход по фазам — по высоте штюцера относительно уровня
                            if (hasPhaseSplit)
                            {
                                int nzIdOut; // v58.9.158 (в-фикс 20.12, решение архитектора): слитой конец — штуцер СТОРОНЫ ОБЪЕКТА,
                                // а не безусловно NozzleIdA: при реверсе (Q<0 на ребре-притоке, ёмкость на B) NozzleIdA —
                                // чужой штюцер источника → zOut fallback hLiq → фазные доли 0.5/0.5 → «газ» с ρ≈0 не
                                // списывает реверсные моли (RESID = интеграл реверсной разности, FULL90 +66.78 кг).
                                if (hn.IsVesselPad)
                                    nzIdOut = (e.IndexA >= 0 && res.Nodes[e.IndexA].ObjId == obj.Id) ? e.NozzleIdA : ((e.IndexB >= 0 && res.Nodes[e.IndexB].ObjId == obj.Id) ? e.NozzleIdB : e.NozzleIdA);
                                else
                                    nzIdOut = hn.NozzleId;
                                var nzOut = obj.Nozzles != null ? obj.Nozzles.FirstOrDefault(nz2 => nz2 != null && nz2.Id == nzIdOut) : null;
                                double zOut = (nzOut != null) ? nzOut.GetWorldPosition(obj).Item3 : hLiqPrev;
                                outFlows2.Add((q, qOut, zOut, ei)); // R34 (P0-1): снимок со знаком (q) + модуль для объёмов — перезапись Q не разворачивает поток
                                // v55.12 (реестр п.6, карта Э3): ДОЛИ СЕЧЕНИЯ — фазы делят Q выхода по
                                // занятости сечения с релаксацией ±0.2 м (полоса 0.4 м, формула v51).
                                // Согласованно с фазным составом узла (phase51, v55.12): моли воды/УВ/газа
                                // уходят ровно в доле сечения — рассинхрон п.7 невозможен по построению
                                // (раньше жёсткие зоны v55.10 оставляли «воду из ниоткуда» в составе потока).
                                // v58.9.0: единый расчёт фазовых долей штуцера
                                var ph12 = NozzlePhaseShares(hWaterPrev, hLiqPrev, zOut, bandNz, smoothNz, (nzOut != null) ? nzOut.Diameter : 0.0); // v58.9.1
                                double wW12 = ph12.wW;
                                double wHc12 = ph12.wHc;
                                // v58.7.3: полный бак — водослив только жидкостью (идея SH_C владельца)
                                if (res.Edges[ei].WeirSign != 0 && obj.LiquidLevel >= 0.995 && zOut < hLiqPrev) wHc12 = 1.0;
                                outVolW += qOut * wW12;
                                outVolLiq += qOut * Math.Max(0.0, wHc12 - wW12);
                                outVolGas += qOut * Math.Max(0.0, 1.0 - wHc12);
                            }
                        }
                    }
                }
                // v58.5.2: расход остановлен согласованием подушки с сетью — одна строка в журнал
                if (warnEq42)
                    SessionLog.Write($"ЁМКОСТЬ «{obj.Name}»: расход остановлен — подушка уравновесила источник или вакуум (v58.5.2)");

                // w13 (f3, разбор Димы п.1-г, реестр 126): ПЕРЕПОЛНЕНИЕ — уровень ≥99,5%
                // блокирует приток в объёмном балансе (жидкость несжимаема; раньше избыток
                // молей копился «в запас» — гидравлика не менялась, замечание Димы).
                // Заблокированный за тик объём сжимает подушку (P растёт) — приток тормозится
                // гидравликой подушки на следующем тике (сжатие в блоке сепаратора ниже).
                bool fullTank13 = obj.LiquidLevel >= 0.995;
                double blockVol13 = 0.0; double vG138 = 0.0, vGnew138 = 0.0; double qWeirVol38 = 0.0;

                // R38 (В.3): режим решается по ГЕЙТУ приёмника (WeirGate в результатных рёбрах), а не
                // по факту водослива: первый тик перелива потенциал ещё нулевой, но гейт уже открыт —
                // приток не блокируется, избыток копится стоячей книгой, водослив подхватывается на
                // следующем тике (самобаланс, |1−1.5·C·√h·dt/A| < 1 по анализу устойчивости Эйлера).
                // R39-2 (решение владельца 25.11): флаг активности водослива — по ФАКТИЧЕСКОМУ
                // расходу с гистерезисом (q_on = 1e-4, q_off = 1e-5 м³/с), не по значению гейта:
                // гейт 0.0016 при живом WeirQ — реальный перенос массы, «не активен» — ошибка определения.
                bool weirActive38 = false;
                // v58.7.5: книга перелива — КАЖДЫЙ тик (водослив течёт выше кромки, не только при >=0.995)
                if (settings != null && settings.DynamicCapacity)
                {
                    foreach (var nodeIdxW in nodes)
                        foreach (var eiW in adjacency[nodeIdxW])
                        {
                            var eW38 = res.Edges[eiW];
                            if (eW38.OwnerObjId == objId && eW38.ConnId < 0) continue;
                            if (eW38.WeirSign != 0) qWeirVol38 += Math.Abs(eW38.WeirQ);
                        }
                    bool wPrev39 = (state != null && state.WeirActiveByObj.TryGetValue(objId, out var wv39)) ? wv39 : false;
                    bool wCur39 = qWeirVol38 > 1e-4 ? true : (qWeirVol38 < 1e-5 ? false : wPrev39);
                    if (state != null) state.WeirActiveByObj[objId] = wCur39;
                    weirActive38 = wCur39;
                }
                // v58.7.4: приём не может превышать свободный объём + фактический водослив
                // (вне fullTank13: тик 0 вливал 2.78 м³ при свободных 0.5 — однотиковый перелёт)
                if (settings != null && settings.DynamicCapacity && feedVol > 1e-9)
                {
                    // v58.7.4: объём жидкости — существующая формула от уровня (как в InitMolesFromState)
                    double vLiqNow74 = Math.Max(0.0, Math.Min(obj.Volume, obj.LiquidLevel * obj.Volume));
                    double freeVol74 = Math.Max(0.0, obj.Volume - vLiqNow74);
                    double maxAccept74 = freeVol74 / dt + Math.Max(0.0, qWeirVol38);
                    if (feedVol > maxAccept74)
                    {
                        double k74 = maxAccept74 / feedVol;
                        for (int i74 = 0; i74 < maxC; i74++) { moleIn[i74] *= k74; moleInLiq[i74] *= k74; moleInGas[i74] *= k74; }
                        blockVol13 += (feedVol - maxAccept74) * dt;
                        acceptF74 = k74; // BUDcad 2.3-59 Блок 1: фактор приёма — в ledger (AcceptedV)
                        foreach (var ei74L in inflowEdges59) // BUDcad 2.3-59 Блок 1: гейт k74 масштабирует и AcceptedMol рёбер притока
                        {
                            var led74 = res.CellLedger.TryGetValue(ei74L, out var led74x) ? led74x : null;
                            if (led74 != null && led74.AcceptedMol != null)
                                for (int i74L = 0; i74L < led74.AcceptedMol.Length; i74L++) led74.AcceptedMol[i74L] *= k74;
                        }
                    }
                }
                // v58.6.7: пропорциональная блокировка — при полной ёмкости принимается столько,
                // сколько фактически выносит водослив; избыток отвергается и сжимает подушку.
                // Прежде блокировка была бинарной: при weirActive=true принимался ВЕСЬ приток.
                if (fullTank13 && settings != null && settings.DynamicCapacity)
                {
                    double qWeir67 = Math.Max(0.0, qWeirVol38);
                    double excess67 = Math.Max(0.0, feedVol - qWeir67);
                    blockVol13 += excess67 * dt + Math.Max(0.0, (state != null && state.OverflowExcessV.TryGetValue(objId, out var vx38)) ? vx38 : 0.0);
                    double keep67 = feedVol > MinFlow ? Math.Min(1.0, qWeir67 / feedVol) : 0.0;
                    for (int i13c = 0; i13c < maxC; i13c++) { moleIn[i13c] *= keep67; moleInLiq[i13c] *= keep67; moleInGas[i13c] *= keep67; }
                    keepF67 = keep67; // BUDcad 2.3-59 Блок 1: фактор водослива полного бака — в ledger (AcceptedV)
                    foreach (var ei67L in inflowEdges59) // BUDcad 2.3-59 Блок 1: гейт keep67 масштабирует и AcceptedMol рёбер притока
                    {
                        var led67 = res.CellLedger.TryGetValue(ei67L, out var led67x) ? led67x : null;
                        if (led67 != null && led67.AcceptedMol != null)
                            for (int i67L = 0; i67L < led67.AcceptedMol.Length; i67L++) led67.AcceptedMol[i67L] *= keep67;
                    }
                }
                double moleInTotal = moleIn.Sum();
                var repNode = res.Nodes[nodes[0]];
                // w13 (f3, разбор Димы п.1-ё, реестр 126): состав ячейки не задан → фолбэк на
                // состав притока. Без этого подшаги фазного баланса падают NRE (xLPrev=null),
                // а split не инициализирует массу — «масса 0 при уровне 6,5%» у Димы.
                if (xLPrev == null) xLPrev = NormalizeTo(moleIn, maxC);
                if (yGPrev == null) yGPrev = xLPrev;
                // BUDcad 2.3-61 Блок E (якорь Блока E): при отсутствии притока T ячейки для сплитов —
                // ХРАНЁННАЯ температура ячейки (state.CellTemperatures), не температура узла сети:
                // узел без потока держит температуру границы (терминал 25 °C), ячейка — свою.
                // Инвариант (а) T17 читает T из state.CellTemperatures; до правки сплиты тика без
                // притока брали T узла (замер: тик 2 сцены КТ-36 — сплиты при 25 °C, публикация
                // 79.59 °C) — рассинхрон ρ_ж(T) давал (а) 4.4e-2 при идеальном (в)=0.
                double cellTemp = tempMixS > MinFlow ? tempMixW / tempMixS
                    : ((state != null && state.CellTemperatures.TryGetValue(objId, out var tPrevCell61) && !double.IsNaN(tPrevCell61))
                        ? tPrevCell61 : GetCellTemp(obj, repNode, settings));
                double pCell = Math.Max(0.001, obj.GasPressure); // v58.6.1: пол 0.001 (MinPressureBar)
                // R35-б (этап 2, P0-4): pGuess для split — P ПОДУШКИ из решённой сети:
                // pPad_i = P_сети(штюцер i) − гидростатический столб(i); среднее по штюцерам.
                // Сеть (ёмкостный член C·dP/dt) и split согласованы: моли притока двигают P сети,
                // split публикует PVT-решение ячейки — «затирание pIso=init» устранено.
                // v2.3-п1.2 (находка 5): слитой узел уже несёт давление подушки — столб НЕ вычитаем.
                bool mergedPad54 = false;
                foreach (var u54m in nodes)
                {
                    var hn54m = res.Nodes[u54m];
                    if (hn54m != null && hn54m.IsVesselPad && !double.IsNaN(hn54m.Pressure))
                    { pCell = Math.Max(0.001, Math.Min(200.0, hn54m.Pressure)); mergedPad54 = true; break; }
                }
                // v2.3-п2 Ш1/Ш3: seed конвенционного инерта слитого узла выполняется в
                // ApplyIsochoricSplit — там, где впервые известно равновесное давление объявленных
                // компонентов (pIso): n_вирт = (P_задано − pIso)·V_gas/(R·T) ≥ 0. Двойного счёта нет:
                // для подушек из реальных сухих газов (азот/метан) n_вирт = 0 и транспорт идёт
                // существующим молным балансом N[] (п.3 «одно место истины»).
                if (!mergedPad54 && obj.IsPhaseSeparator && simMode && settings.DynamicCapacity)
                {
                    double padSum54 = 0.0; int padCnt54 = 0;
                    foreach (var u54 in nodes)
                    {
                        var hn54 = res.Nodes[u54];
                        if (hn54 == null || double.IsNaN(hn54.Pressure)) continue;
                        var nz54 = obj.Nozzles?.FirstOrDefault(nn => nn != null && nn.Id == hn54.NozzleId);
                        if (nz54 == null) continue;
                        double z54 = nz54.GetWorldPosition(obj).Item3;
                        double col54 = HydraulicEngine.HydrostaticColumn(obj, z54);
                        padSum54 += hn54.Pressure - col54;
                        padCnt54++;
                    }
                    if (padCnt54 > 0)
                        pCell = Math.Max(0.001, Math.Min(200.0, padSum54 / padCnt54)); // v58.6.1: пол 0.001 (MinPressureBar)
                }
                // v46 (A1): температура ячейки РЕАКТОРА — СОСТОЯНИЕ (переживает тики).
                // Раньше каждый тик она перезатиралась температурой смешения входов —
                // перегрев занижался в τ/Δt раз (реактор фактически изотермический).
                bool isReactorWithRx = obj.Kind == ObjectKind.Reactor && obj.Reactions != null && obj.Reactions.Count > 0;
                if (simMode && isReactorWithRx && state.CellTemperatures.TryGetValue(objId, out var tStored45) && !double.IsNaN(tStored45))
                    cellTemp = tStored45;

                // === Молное состояние ячейки ===
                double[] N = null;
                if (state != null) state.ObjectMoles.TryGetValue(objId, out N);
                if (N == null || N.Length != maxC)
                {
                    // Инициализация: жидкость — из LiquidLevel·V; пар — идеальный газ по объёму над жидкостью.
                    // v55.7 (реестр п.12, B8): моли ПО ФАЗАМ с собственными плотностями (вода из
                    // WaterLevel/WaterComposition, УВ — из остатка уровня) — split первого тика
                    // воспроизводит заданные уровень/слои без перескока (init↔split согласованы)
                    N = InitMolesFromState(obj, maxC, settings.AmbientTemperature, moleIn);
                    if (state != null) state.ObjectMoles[objId] = N;
                }
                // w13 (f3, разбор Димы п.1-ё, реестр 126): ПЕРЕСИНХРОНИЗАЦИЯ инвентаря с уровнем.
                // Если расчётный уровень ячейки (масса ячейки / (ρ·V)) отстаёт от заданного
                // LiquidLevel более чем на 5% высоты, а масса ячейки < 1% массы уровня —
                // инвентарь не подкрепляет уровень (не досчитан при пустом составе/правке
                // оператора) → реинициализация молей по уровню и составу (свой состав,
                // иначе состав притока). Избыток молей (levelEst > LiquidLevel) не трогаем —
                // легитимное состояние (масса не «лишняя» физике не мешает).
                if (N != null)
                {
                    double massKg13 = 0.0;
                    for (int i13 = 0; i13 < maxC; i13++)
                        massKg13 += N[i13] * ((i13 < ComponentLibrary.Items.Count) ? ComponentLibrary.Items[i13].MolarMass : 0.0);
                    double[] xRef13 = NormalizeTo(obj.LiquidComposition, maxC) ?? NormalizeTo(obj.Composition, maxC);
                    if (xRef13 == null) xRef13 = NormalizeTo(moleIn, maxC);
                    double rhoRef13 = (xRef13 != null) ? HydraulicEngine.CalculateLiquidDensity(xRef13, Math.Max(1.0, obj.Temperature))
                        : PhysicalConstants.DefaultDensityKgM3; // w13: состав ещё не известен — дефолтная плотность среды
                    double levelEst13 = (massKg13 > 0.1 && rhoRef13 > 1e-6) ? Math.Min(1.0, massKg13 / (rhoRef13 * Math.Max(1e-9, obj.Volume))) : 0.0;
                    double massLvl13 = obj.LiquidLevel * obj.Volume * Math.Max(1e-6, rhoRef13);
                    // w51 (спринт 2, M3): пересинхронизация запрещена при воде в инвентаре — она
                    // стирала накопленную воду (реинициализация по уровню без водного слоя) и
                    // была одним из двигателей «вода 0 %» при осцилляции.
                    bool hasWaterN23 = (iWtel >= 0 && iWtel < maxC && N[iWtel] > 1e-9);
                    if (obj.LiquidLevel - levelEst13 > 0.05 && massKg13 < 0.01 * massLvl13 && !hasWaterN23)
                    {
                        N = InitMolesFromState(obj, maxC, settings.AmbientTemperature, moleIn);
                        if (state != null) state.ObjectMoles[objId] = N;
                    }
                }
                // v2.3-п2 §4.2/§8.3: конвенционный инерт подушки инициализируется ОДИН РАЗ
                // по НАЧАЛЬНОМУ состоянию (до любого транспорта тика). Прежний ленивый засев
                // происходил уже после первого оттока: при V_gas(0)=0 (полный сосуд) он видел
                // появившийся после дренажа объём и ошибочно засевал инерт из GasPressure(0),
                // задирая P полного сосуда (Gas_Line: мерили разные давления фаз).
                if (state != null && N != null)
                    SeedMergedPadInert(obj, N, maxC, cellTemp, settings, state);
                double Ntot = N.Sum();
                double clippedSum50 = 0.0; // w50 (аудит M1): суммарно «обрезанные» моли за тик (кмоль)

                double[] xCell;
                if (simMode && Ntot > 1e-9)
                {
                    // Выход ячейки уносит моли с текущим составом ячейки (плотность и ср. мол. масса — по состоянию до шага)
                    double[] xNow = NormalizeMoles(N);
                    double rhoCell = HydraulicEngine.CalculateDensity(xNow, cellTemp, pCell);
                    double mAvgCell = MolarMassOf(xNow);
                    double moleOut = outVol * rhoCell / Math.Max(1e-9, mAvgCell);
                    if (hasPhaseSplit && settings != null && settings.DynamicCapacity)
                    {
                        // v54.0: изохорная модель — мольный баланс ПО ФАЗАМ.
                        // Выход: ниже уровня — жидкость (x_L), выше — пар (y_G), вода — слой W.
                        // Моле строго сохраняются: N_new_i = N_old_i + dt·(ж_вх + г_вх) − ж_вых − г_вых.
                        // v55.8 (реестр п.2, карта Э7): ПОДШАГИ — сеть решена ОДИН раз за тик (расходы
                        // зафиксированы); фазный баланс делает K = PhaseSubsteps подшагов (dt/K).
                        // Зоны выхода пересчитываются по ТЕКУЩЕМУ уровню подшага; фазы обновляются
                        // split'ом после каждого подшага (составы/уровень/P подушки — для следующего).
                        int substeps2 = Math.Max(1, Math.Min(10, settings.PhaseSubsteps));
                        double dts2 = dt / substeps2;
                        // v58.9.1: диаметры выходных штуцеров — для полуширины окна при NozzleBandM = 0
                        double[] nzDiam51 = new double[outFlows2.Count];
                        if (bandNz <= 0.0)
                        {
                            for (int i51d = 0; i51d < outFlows2.Count; i51d++)
                            {
                                var e51d = res.Edges[outFlows2[i51d].edgeIdx];
                                HydraulicNode hn51d = (e51d.IndexA >= 0 && res.Nodes[e51d.IndexA].ObjId == obj.Id) ? res.Nodes[e51d.IndexA]
                                    : ((e51d.IndexB >= 0 && res.Nodes[e51d.IndexB].ObjId == obj.Id) ? res.Nodes[e51d.IndexB] : null);
                                int nzId51d = (hn51d != null && hn51d.IsVesselPad) ? ((e51d.IndexA >= 0 && res.Nodes[e51d.IndexA].ObjId == obj.Id) ? e51d.NozzleIdA : e51d.NozzleIdB) : (hn51d != null ? hn51d.NozzleId : 0); // v2.3-п1.2: слитой конец — штуцер с ребра
                                var nz51d = (hn51d != null && obj.Nozzles != null) ? obj.Nozzles.FirstOrDefault(n => n != null && n.Id == nzId51d) : null;
                                nzDiam51[i51d] = (nz51d != null) ? nz51d.Diameter : 0.0;
                            }
                        }
                        // BUDcad 2.3-59 Блок 1: аккумулятор padQAcc59 снят — интеграл оттоков за тик
                        // собирается в TickTransferVol/Mass (ветка f87 подшагов) и отражается в CellLedger.
                        for (int s2 = 0; s2 < substeps2; s2++)
                        {
                            // v58.9.155 (PADSUB): замеры п.1-п.4 — по стадиям подшага
                            double padSubN0 = N.Sum();
                            double padSubN51 = padSubN0;
                            double padSubVLiq0 = Math.Max(0.0, Math.Min(obj.Volume, obj.LiquidLevel * obj.Volume));
                            double padSubVLiq1 = padSubVLiq0;
                            double padSubKE59 = -1.0, padSubVolE51 = -1.0, padSubLastVSum = 0.0, padSubVSum = 0.0, padSubOverEx = 0.0;
                            var padSubKE51 = new System.Collections.Generic.List<double>();
                            var qF51snap = new System.Collections.Generic.List<double>();
                            double hLiqS2 = Nozzle.LevelWorldZ(obj, obj.LiquidLevel);
                            double hWaterS2 = Nozzle.LevelWorldZ(obj, Math.Max(0.0, Math.Min(obj.LiquidLevel, obj.WaterLevel)));
                            double outVolLiqS2 = 0, outVolGasS2 = 0, outVolWS2 = 0;
                            // R34 (P0-1): фазные объёмы ПО КАЖДОМУ ребру — per-edge k лимитера
                            int cnt51 = outFlows2.Count;
                            double[] perVL51 = new double[cnt51], perVG51 = new double[cnt51], perVW51 = new double[cnt51];
                            int idx51 = 0;
                            foreach (var f2 in outFlows2)
                            {
                                // v55.12 (реестр п.6): доли сечения по ТЕКУЩЕМУ уровню подшага —
                                // те же формулы, что в K=1 и phase51 (согласованный учёт)
                                // w50 (спринт 1, ревью F2): выход из ФАЗЫ С НУЛЕВЫМ ИНВЕНТАРЕМ запрещён —
                                // иначе донный штуцер при пустом водном слое отдаёт 0,5 сечения «воды»
                                // (xW2 из пустого WaterComposition → xWPrev = чистая вода), моли вычитаются
                                // и глушатся Max(0,·) — вода не накапливается никогда (замыкание ловушки Х1).
                                // v58.9.0: единый расчёт фазовых долей штуцера
                                var ph51 = NozzlePhaseShares(hWaterS2, hLiqS2, f2.z, bandNz, smoothNz, nzDiam51[idx51]); // v58.9.1
                                double wW12 = ph51.wW;
                                double wHc12 = ph51.wHc;
                                // v58.9.10 TEMP-DIAG: фактическая полуширина окна и доля жидкости в ячейке (одна строка на штуцер за тик)
                                if (s2 == 0 && settings.SimMode && settings.DebugTraces) // ПРАВКА 90 (Блок 1.1): спам только по флагу
                                {
                                    var e51w = res.Edges[f2.edgeIdx];
                                    HydraulicNode hn51w = (e51w.IndexA >= 0 && res.Nodes[e51w.IndexA].ObjId == obj.Id) ? res.Nodes[e51w.IndexA]
                                        : ((e51w.IndexB >= 0 && res.Nodes[e51w.IndexB].ObjId == obj.Id) ? res.Nodes[e51w.IndexB] : null);
                                    var nz51w = (hn51w != null && obj.Nozzles != null) ? obj.Nozzles.FirstOrDefault(n => n != null && n.Id == hn51w.NozzleId) : null;
                                    double hbEff = (bandNz > 0.0) ? bandNz : Math.Max(0.01, Math.Min(0.10, 0.5 * ((nzDiam51[idx51] > 1e-6) ? nzDiam51[idx51] : 0.10)));
                                    string s51w = $"CELLSPLIT {obj.Name}/{nz51w?.Name}: delta={hLiqS2 - f2.z:0.###} hb={hbEff:0.###} wHc={wHc12:0.####}";
                                    res.Warnings.Add(s51w);
                                    Console.WriteLine(s51w); // v58.9.10 TEMP-DIAG: вывод в консоль прогона
                                }
                                if (iWtel >= 0 && iWtel < maxC && N[iWtel] <= 1e-12) wW12 = 0.0; // вода: инвентарь ячейки (кмоль)
                                if (obj.LiquidLevel <= 1e-9) wHc12 = 0.0; // УВ-жидкость: уровень после split
                                // v58.7.3: полный бак — водослив только жидкостью (идея SH_C владельца)
                                if (res.Edges[f2.edgeIdx].WeirSign != 0 && obj.LiquidLevel >= 0.995 && f2.z < hLiqS2) wHc12 = 1.0;
                                perVW51[idx51] = f2.qAbs * wW12;
                                perVL51[idx51] = f2.qAbs * Math.Max(0.0, wHc12 - wW12);
                                perVG51[idx51] = f2.qAbs * Math.Max(0.0, 1.0 - wHc12);
                                outVolWS2 += perVW51[idx51];
                                outVolLiqS2 += perVL51[idx51];
                                outVolGasS2 += perVG51[idx51];
                                idx51++;
                            }
                            double[] xL2 = (obj.LiquidComposition != null && obj.LiquidComposition.Sum() > 1e-9) ? NormalizeTo(obj.LiquidComposition, maxC) : xLPrev;
                            double[] yG2 = (obj.VaporComposition != null && obj.VaporComposition.Sum() > 1e-9) ? NormalizeTo(obj.VaporComposition, maxC) : yGPrev;
                            double[] xW2 = (obj.WaterComposition != null && obj.WaterComposition.Sum() > 1e-9) ? NormalizeTo(obj.WaterComposition, maxC) : xWPrev;
                            double rhoOutL2 = HydraulicEngine.CalculateLiquidDensity(xL2, cellTemp);
                            double rhoOutG2 = HydraulicEngine.CalculateVaporDensity(yG2, pCell, cellTemp);
                            double rhoOutW2 = HydraulicEngine.CalculateLiquidDensity(xW2, cellTemp);
                            double mAvgL2 = MolarMassOf(xL2), mAvgG2 = MolarMassOf(yG2), mAvgW2 = MolarMassOf(xW2);
                            double molOutL2 = outVolLiqS2 * rhoOutL2 / Math.Max(1e-9, mAvgL2);
                            double molOutG2 = outVolGasS2 * rhoOutG2 / Math.Max(1e-9, mAvgG2);
                            double molOutW2 = outVolWS2 * rhoOutW2 / Math.Max(1e-9, mAvgW2);
                            // w51 (спринт 2, ревью M1, итерация-5): ФАЗНЫЙ инвентарный лимитер —
                            // отток каждой фазы ограничен её инвентарём: УВ-жидкость — LiquidMass/Mliq
                            // (плюс моли притока подшага), газ — VaporMass/Mavg, вода — N[вода].
                            // Глобальное ужатие по худшему компоненту (первая версия) замораживало
                            // ячейку при пустой воде (регресс V2_Dynamic_FillingTank: kLim=0 при
                            // N[вода]=0 → Q=0 → maxRel=0). Спас-кламп Max(0,·) остаётся.
                            double inL51 = 0, inG51 = 0;
                            for (int i51a = 0; i51a < maxC; i51a++) { inL51 += moleInLiq[i51a]; inG51 += moleInGas[i51a]; }
                            double inW51 = (iWtel >= 0 && iWtel < maxC) ? (moleInLiq[iWtel] + moleInGas[iWtel]) : 0.0;
                            double nLiqAvail51 = Math.Max((obj.LiquidMass > 1e-12 && mAvgL2 > 1e-9) ? obj.LiquidMass / mAvgL2 : 0.0, inL51 * dts2);
                            double nWatAvail51 = (iWtel >= 0 && iWtel < maxC) ? N[iWtel] + inW51 * dts2 : 0.0;
                            // v2.3-п2 (п.3 «одно место истины»): газовый лимитер слитого узла видит и
                            // конвенционный инерт подушки — иначе стравливание подушки без объявленного
                            // сухого газа запрещено несуществующим «нулевым паром» (рвёт GasBreakthrough/P106).
                            double nPadInv51 = (mergedPad54 && state != null && state.PadInertMoles.TryGetValue(objId, out var ncG51)) ? Math.Max(0.0, ncG51) : 0.0;
                            double nGasAvail51 = Math.Max((obj.VaporMass > 1e-12 && mAvgG2 > 1e-9) ? obj.VaporMass / mAvgG2 : 0.0, inG51 * dts2) + nPadInv51;
                            // R34 (P0-7): различаем «инвентарь неизвестен» (до первого split — k=1)
                            // и «инвентарь известен и =0» (k=0 — уход несуществующей фазы запрещён)
                            bool splitKnown51 = state != null && state.PhaseSplitDone.Contains(obj.Id);
                            double kLimW51 = (molOutW2 > 1e-15 && nWatAvail51 > 1e-12) ? Math.Min(1.0, Math.Max(0.0, nWatAvail51 / Math.Max(1e-15, molOutW2 * dts2))) : 1.0;
                            double kLimL51 = (molOutL2 > 1e-15) ? (splitKnown51 ? Math.Min(1.0, Math.Max(0.0, nLiqAvail51 / Math.Max(1e-15, molOutL2 * dts2))) : 1.0) : 1.0;
                            double kLimG51 = (molOutG2 > 1e-15) ? (splitKnown51 ? Math.Min(1.0, Math.Max(0.0, nGasAvail51 / Math.Max(1e-15, molOutG2 * dts2))) : 1.0) : 1.0;
                            // R57-1 (ТЗ-Блок 2.1, вариант (б) — «пересчёт приращения молей из остатка
                            // уровня»): мольный отток воды за подшаг ограничен объёмной моделью уровня —
                            // Δn_max = ρ_воды·ΔV/M, ΔV = levelClampMax·V (тот же кламп скорости уровня
                            // 5 % высоты/тик, что и в ApplyIsochoricSplit, в пересчёте на подшаг).
                            // ДО правки мольный баланс игнорировал кламп уровня: на сцене прорыва газа
                            // тик 1 уносил 75,5 кмоль воды (12,9 % высоты) при разрешённых объёмной
                            // моделью 29 (5 %) — учёт «перебирал» на тик, а на тике 2 отдача по
                            // просевшему уровню воды падала до 4,6 кмоль/тик (эталон требует ≥5,0).
                            // Кламп уровня и мольный учёт теперь синхронны; приток воды подшага
                            // добавляется в доступное (кламп симметричен ±5 % нетто-изменения уровня).
                            if (molOutW2 > 1e-15 && rhoOutW2 > 1e-9 && mAvgW2 > 1e-9 && obj.Volume > 1e-9)
                            {
                                double levelClampS57 = simMode ? 0.05 / substeps2 : 1.0; // тот же кламп, что передаётся в ApplyIsochoricSplit подшага
                                double dnClampW57 = levelClampS57 * obj.Volume * rhoOutW2 / mAvgW2 + inW51 * dts2; // кмоль, доступно к оттоку за подшаг
                                double kClampW57 = Math.Min(1.0, Math.Max(0.0, dnClampW57 / Math.Max(1e-15, molOutW2 * dts2)));
                                if (kClampW57 < kLimW51) kLimW51 = kClampW57;
                            }
                            // v58.9.159 (б-врата 20.12): molOutNet — реальный молевый поток рёбер оттока
                            // (|Q|·ρ_ребра/M_ребра; ρ_ребра — R35-а, Edge.Density) против molOut-механики ячейки.
                            // При molOut ячейки < molOutNet к-врата гасят kLim всех фаз пропорционально →
                            // kE51 → e.Q (существующий механизм публикации) — сетевой поток не несёт молей,
                            // которых ячейка не отдаёт (закрывает R35-а «полную промывку» пустой ячейки — G7 и MB06).
                            double molOutNet51 = 0.0; // v58.9.159 (б-врата 20.12)
                            for (int i51n = 0; i51n < outFlows2.Count; i51n++)
                            {
                                var f51n = outFlows2[i51n];
                                if (f51n.edgeIdx < 0 || f51n.qSgn <= 0) continue;
                                var e51n = res.Edges[f51n.edgeIdx];
                                if (e51n.Density <= 1e-9) continue;
                                double mSum51n = 0.0;
                                if (e51n.MoleFractions != null)
                                {
                                    int len51n = Math.Min(e51n.MoleFractions.Length, ComponentLibrary.Items.Count);
                                    for (int i51m = 0; i51m < len51n; i51m++)
                                        mSum51n += e51n.MoleFractions[i51m] * ComponentLibrary.Items[i51m].MolarMass;
                                }
                                if (mSum51n > 1e-9) molOutNet51 += f51n.qAbs * e51n.Density / mSum51n;
                                else molOutNet51 += f51n.qAbs * e51n.Density / Math.Max(1e-9, mAvgL2);
                            }
                            double molOutCell51 = molOutL2 + molOutG2 + molOutW2; // v58.9.159 (б-врата 20.12)
                            double kLimNet51 = (molOutNet51 > 1e-15) ? Math.Min(1.0, Math.Max(0.0, molOutCell51 / molOutNet51)) : 1.0; // v58.9.159 (б-врата 20.12)
                            // v58.9.160 (б-врата 20.12, ред.2): molOutNet ПО КОМПОНЕНТАМ ребра
                            // (qAbs·ρ_ребра·MassFrac_i; ρ_ребра — R35-а, Edge.Density) против molOut-механики ячейки
                            // ПО КОМПОНЕНТАМ (molOutL2·xL2[i]+molOutG2·yG2[i]+molOutW2·xW2[i]). Разрез между «полной
                            // промывкой» R35-а (ρ без фазных долей, aw=1) и фазными долями сечения (perVW=0.5·Q,
                            // xW2[вода]=0.5) давал ровно 2:1 в MB06 — вода-компонент в ребре вдвое больше, чем
                            // отдаёт ячейка. kLim фазы гасится по ХУДШЕМУ компоненту фазы (molOutCell_i < molOutNet_i);
                            // kLim → kE51 → e.Q (существующий механизм публикации). Реверс (qSgn<=0) не трогает.
                            double[] molOutNetC51 = new double[maxC];
                            double[] molOutNetK51 = new double[maxC]; // v58.9.173 (форма B): фактические моли оттока рёбер (после kE51) // v58.9.160 (б-врата 20.12, ред.2)
                            // v58.9.173 (Задача 1, вариант (в) — единое место истины): per-edge моль-отток
                            // рёбер за ПОДШАГ (кмоль/компонент). Наполняется в f51-цикле теми же числами,
                            // что и списание из N (molOutNetK51), после лимитера RecvLimit59 доумножается
                            // на применённую alpha — поэтому TickMass (фактический перенос рёбер, читают
                            // B1/MB-тесты) и списание из N тождественны по построению. В блоке v87 ниже
                            // TickMass пишется ИЗ ЭТОГО массива, а не из perV-механики ячейки.
                            var edgeMolSub = new double[outFlows2.Count][];
                            for (int eSubI = 0; eSubI < outFlows2.Count; eSubI++) edgeMolSub[eSubI] = new double[maxC];
                            for (int i51n = 0; i51n < outFlows2.Count; i51n++)
                            {
                                var f51n = outFlows2[i51n];
                                if (f51n.edgeIdx < 0 || f51n.qSgn <= 0) continue;
                                var e51n = res.Edges[f51n.edgeIdx];
                                if (e51n.Density <= 1e-9) continue;
                                if (e51n.MoleFractions == null) continue;
                                int len51n = Math.Min(e51n.MoleFractions.Length, maxC);
                                double mSum51x = 0.0; for (int i51x = 0; i51x < len51n; i51x++) { double mi51x = (i51x < ComponentLibrary.Items.Count) ? ComponentLibrary.Items[i51x].MolarMass : 0.0; mSum51x += e51n.MoleFractions[i51x] * mi51x; } // v58.9.169: M_avg ребра — пер-компонентные б-врата в кмоль/с
                                for (int i51m = 0; i51m < len51n; i51m++)
                                {
                                    double mi51m = (i51m < ComponentLibrary.Items.Count) ? ComponentLibrary.Items[i51m].MolarMass : 0.0;
                                    if (mi51m <= 1e-9) continue;
                                    molOutNetC51[i51m] += f51n.qAbs * e51n.Density * e51n.MoleFractions[i51m] / Math.Max(1e-9, mSum51x); // v58.9.169: кмоль/с компонента i — раньше сравнивался с кмоль/с ячейки БЕЗ деления на M_avg ребра (kC=1/M_воды=0.0555 в D97b — ложное гашение оттока сепы в 18×)
                                }
                            }
                            double kLimNetW51 = 1.0, kLimNetL51 = 1.0, kLimNetG51 = 1.0; // v58.9.160 (б-врата 20.12, ред.2)
                            for (int i51c = 0; i51c < maxC; i51c++)
                            {
                                double mo51c = molOutL2 * ((xL2 != null && i51c < xL2.Length) ? xL2[i51c] : 0.0)
                                             + molOutG2 * ((yG2 != null && i51c < yG2.Length) ? yG2[i51c] : 0.0)
                                             + molOutW2 * ((xW2 != null && i51c < xW2.Length) ? xW2[i51c] : 0.0);
                                if (molOutNetC51[i51c] > 1e-15 && mo51c < molOutNetC51[i51c])
                                {
                                    double kC51 = mo51c / molOutNetC51[i51c];
                                    if (xW2 != null && i51c < xW2.Length && xW2[i51c] > 1e-12) kLimNetW51 = Math.Min(kLimNetW51, kC51);
                                    if (xL2 != null && i51c < xL2.Length && xL2[i51c] > 1e-12) kLimNetL51 = Math.Min(kLimNetL51, kC51);
                                    if (yG2 != null && i51c < yG2.Length && yG2[i51c] > 1e-12) kLimNetG51 = Math.Min(kLimNetG51, kC51);
                                }
                            }
                            if (kLimNetW51 < kLimW51) kLimW51 = kLimNetW51; // v58.9.160 (б-врата 20.12, ред.2)
                            if (kLimNetL51 < kLimL51) kLimL51 = kLimNetL51; // v58.9.160 (б-врата 20.12, ред.2)
                            if (kLimNetG51 < kLimG51) kLimG51 = kLimNetG51; // v58.9.160 (б-врата 20.12, ред.2)
                            // w51-ит.6 (телеметрия оттока): сигнатура звена «моле-отток при Q>0»
                            if (s2 == 0) SessionLog.Write($"CELL-ТЕЛЕМ [out] «{obj.Name}»: qOut={outVol:0.####} molOutL={molOutL2:0.####} molOutG={molOutG2:0.####} molOutW={molOutW2:0.####} kL={kLimL51:0.####} kG={kLimG51:0.####} kW={kLimW51:0.####} N={N.Sum():0.####} mL={obj.LiquidMass:0.###} lvl={obj.LiquidLevel:0.#####}"); // v58.9.39
                            if (kLimW51 < 1.0 || kLimL51 < 1.0 || kLimG51 < 1.0)
                            {
                                double clippedHere51 = (1.0 - kLimL51) * molOutL2 * dts2 + (1.0 - kLimG51) * molOutG2 * dts2 + (1.0 - kLimW51) * molOutW2 * dts2;
                                double volL0_51 = outVolLiqS2, volG0_51 = outVolGasS2, volW0_51 = outVolWS2;
                                molOutL2 *= kLimL51; molOutG2 *= kLimG51; molOutW2 *= kLimW51;
                                outVolLiqS2 *= kLimL51; outVolGasS2 *= kLimG51; outVolWS2 *= kLimW51;
                                clippedSum50 += clippedHere51;
                            }
                            { // v58.9.170: отдача ячейки по компонентам (кмоль/с) — после всех гашений б-врат/лимитера; для клампа сглаженного оттока
                                var giveArr70 = new double[maxC];
                                for (int i70 = 0; i70 < maxC; i70++)
                                    giveArr70[i70] = molOutL2 * ((xL2 != null && i70 < xL2.Length) ? xL2[i70] : 0.0)
                                                   + molOutG2 * ((yG2 != null && i70 < yG2.Length) ? yG2[i70] : 0.0)
                                                   + molOutW2 * ((xW2 != null && i70 < xW2.Length) ? xW2[i70] : 0.0);
                                s_cellGiveMol[objId] = giveArr70;
                            }
                            // v58.9.86: публикация расхода КАЖДЫЙ подшаг, вне условия урезания.
                            // Прежде стояла внутри if (kLim<1): на подшаге без урезания Q оставался
                            // урезанным с прошлого подшага, а списание шло полное — систематическое
                            // занижение отчёта (B1: 0.246% в залипании против 0.018% в свободном дренаже).
                            // При kLim=1 даёт kE51=1 и полное значение сети — поведение без урезаний то же.
                            // R34 (P0-1): per-edge k по фазам ребра + знаковый возврат (Q не разворачивается).
                            for (int f51i = 0; f51i < outFlows2.Count; f51i++)
                            {
                                var f51l = outFlows2[f51i];
                                if (f51l.edgeIdx < 0) continue;
                                double volE51 = perVL51[f51i] + perVG51[f51i] + perVW51[f51i];
                                double kE51 = (volE51 > 1e-15) ? Math.Max(0.0, Math.Min(1.0,
                                    (perVL51[f51i] * kLimL51 + perVG51[f51i] * kLimG51 + perVW51[f51i] * kLimW51) / volE51)) : 1.0;
                                TechScheme.GgaSolver.TempD97bTrace.Push(string.Format("tp_f51: conn={0} qSgn={1:0.######E+00} kE51={2:0.####} kL={3:0.####} kG={4:0.####} kW={5:0.####} volE={6:0.######E+00} obj={7}", f51l.edgeIdx, f51l.qSgn, kE51, kLimL51, kLimG51, kLimW51, volE51, obj.Name)); // TEMP-DIAG D97b
                                // BUDcad 2.3-59 Блок 1: публикация kE51 в e.Q СНЯТА — урезание оттока живёт
                                // в молей оттока (molOutNetK51/edgeMolSub — списание из N) и в отгруженном
                                // объёме (TickTransferVol ветки f87); e.Q остаётся qNet (З7).
                                { // v58.9.173 (форма B): моли оттока рёбер по компонентам (qAbs*kE51*rho*x/M)
                                    var e51k = res.Edges[f51l.edgeIdx];
                                    if (f51l.qSgn > 0 && e51k.Density > 1e-9 && e51k.MoleFractions != null)
                                    {
                                        int len51k = Math.Min(e51k.MoleFractions.Length, maxC);
                                        double mSum51k = 0.0;
                                        for (int i51k = 0; i51k < len51k; i51k++)
                                        {
                                            double mi51k = (i51k < ComponentLibrary.Items.Count) ? ComponentLibrary.Items[i51k].MolarMass : 0.0;
                                            mSum51k += e51k.MoleFractions[i51k] * mi51k;
                                        }
                                        if (mSum51k > 1e-9)
                                        {
                                            for (int i51k = 0; i51k < len51k; i51k++)
                                            {
                                                double dnmk51 = f51l.qAbs * kE51 * e51k.Density * e51k.MoleFractions[i51k] / Math.Max(1e-9, mSum51k); // v58.9.173: моли компонента за подшаг по ребру (до alpha)
                                                molOutNetK51[i51k] += dnmk51;
                                                edgeMolSub[f51i][i51k] += dnmk51; // v58.9.173 (Задача 1): то же число — в per-edge массив истины
                                            }
                                        }
                                    }
                                } // v58.9.173 (форма B) end
                                padSubKE51.Add(kE51);
                                if (padSubVolE51 < 0.0) padSubVolE51 = volE51;
                            }
                            // v58.9.23: лимит перескока считается в самой ёмкости по ТЕКУЩЕМУ состоянию.
                            // Столб над штуцером обнуляется, когда уровень уходит ниже штуцера, — поэтому
                            // лимит берётся ПОСЛЕ подшага и пересчитывается на каждой итерации урезания.
                            const double padStepFrac59 = 0.5; // доля остаточного перепада за подшаг
                            double RecvLimit59()
                            {
                                double lim = double.NaN;
                                foreach (var f59 in outFlows2)
                                {
                                    if (f59.edgeIdx < 0) continue;
                                    if (f59.qSgn <= 0) continue; // D97b-ф1 v58.9.152: лимит перескока — только по оттокам; ребро-приток не задаёт равновесие оттока (мёртвая петля Д97б: pEq притока > Ppad запирал отток навсегда)
                                    var e59 = res.Edges[f59.edgeIdx];
                                    int other59 = -1;
                                    if (e59.IndexA >= 0 && res.Nodes[e59.IndexA].ObjId == obj.Id) other59 = e59.IndexB;
                                    else if (e59.IndexB >= 0 && res.Nodes[e59.IndexB].ObjId == obj.Id) other59 = e59.IndexA;
                                    if (other59 < 0)
                                    {
                                        for (int k59 = 0; k59 < res.Nodes.Count; k59++)
                                        {
                                            var nk59 = res.Nodes[k59];
                                            if (nk59 == null || nk59.ObjId == obj.Id) continue;
                                            if (nk59.Key == e59.NodeAKey || nk59.Key == e59.NodeBKey) { other59 = k59; break; }
                                        }
                                    }
                                    if (other59 < 0 || other59 >= res.Nodes.Count) continue;
                                    double pN59 = res.Nodes[other59].Pressure;
                                    if (double.IsNaN(pN59)) continue;
                                    // v58.9.29: лимит в базисе решателя. dP = (P_n - P_far) + rho_линии*g*(z_n - z_far),
                                    // P_n = P_g + столб. Равновесие: P_g = P_far - столб - rho_линии*g*(z_n - z_far).
                                    double zFar59 = (Math.Abs(e59.Za - f59.z) <= Math.Abs(e59.Zb - f59.z)) ? e59.Zb : e59.Za;
                                    double g59 = (settings != null && settings.Gravity > 1e-6) ? settings.Gravity : 9.81;
                                    double rhoLine59 = (e59.Density > 1e-6) ? e59.Density : 0.0;
                                    double pEq59 = pN59 - HydraulicEngine.HydrostaticColumn(obj, f59.z) - rhoLine59 * g59 * (f59.z - zFar59) / 1e5;
                                    if (double.IsNaN(lim) || pEq59 > lim) lim = pEq59;
                                }
                                return lim;
                            }
                            double[] N0_59 = (double[])N.Clone();
                            double pPad0_59 = obj.GasPressure;
                            double lvl0_59 = obj.LiquidLevel;
                            for (int i = 0; i < maxC; i++)
                            {
                                double nNew2 = N[i] + dts2 * (moleInLiq[i] + moleInGas[i]) - dts2 * molOutNetK51[i]; // v58.9.173 (форма B): списание == фактическому оттоку рёбер по компонентам
                                    if (nNew2 < 0.0) clippedSum50 += -nNew2; // w50: аудит M1
                                N[i] = Math.Max(0.0, nNew2);
                            }
                            // split подшага (кламп уровня 5 %/тик ÷ K); flash на подшагах недоступен — fallback xNow
                            double padSubPPad0 = obj.GasPressure; double padSubWeir0 = (state != null) ? state.WeirBookVol : 0.0; // v58.9.155 (замер п.3)
                            var splitSub60 = ApplyIsochoricSplit(obj, N, maxC, cellTemp, pCell, settings, (simMode ? 0.05 / substeps2 : 1.0), null, xNow, state, (simMode ? Math.Exp(-dts2 / padTau30) : 0.0));
                            double padSubPPad1 = obj.GasPressure; // v58.9.155 (замер п.3)
                            // v58.9.23: лимит — ПОСЛЕ подшага, по текущему столбу. Если подушка ниже лимита —
                            // урезаем отток (приток не трогаем) до доли остаточного перепада; альфа только убывает,
                            // при альфа=0 подшаг без оттока. Сеть не пересчитываем.
                            padSubN51 = N.Sum();
                            for (int f51i = 0; f51i < outFlows2.Count; f51i++)
                                qF51snap.Add(outFlows2[f51i].edgeIdx >= 0 && res.TickTransferVol.TryGetValue(outFlows2[f51i].edgeIdx, out var ttv59) ? ttv59 : 0.0); // BUDcad 2.3-59 Блок 1: снимок — нарастающий отгруженный объём (TT), не e.Q
                            double pRecv59 = RecvLimit59();
                            double alphaUsed59 = 1.0; bool limitFired59 = false;
                            // v58.9.156 (3.3, гейт по глубине печати): лимитер по давлению НЕ отражает риск осушения;
                            // для слитых ёмкостей в динамике — не урезать отток, пока уровень выше выходного штуцера
                            // больше падения уровня за подшаг с запасом ×2. Неслитые пути — прежнее поведение.
                            bool gateSealSafe59 = false;
                            if ((obj.Kind == ObjectKind.Separator || obj.Kind == ObjectKind.Tank) && simMode && settings.DynamicCapacity && obj.HeightOverride > 0.01 && obj.Volume > 1e-9)
                            {
                                double aSeal59 = obj.Volume / obj.HeightOverride; // сечение сосуда, м²
                                double hSealMin59 = double.PositiveInfinity;
                                for (int f59g = 0; f59g < outFlows2.Count; f59g++)
                                {
                                    if (outFlows2[f59g].edgeIdx < 0) continue;
                                    var eG59 = res.Edges[outFlows2[f59g].edgeIdx];
                                    // v58.9.156: zOut из decl (hn.NozzleId для неслитых — 0) подменяет z уровнем жидкости;
                                    // для гейта берём фактическую отметку штуцера оттока по стороне сосуда ребра.
                                    int nzG59 = (eG59.IndexA >= 0 && res.Nodes[eG59.IndexA].ObjId == obj.Id) ? eG59.NozzleIdA : eG59.NozzleIdB;
                                    var nzG59o = (obj.Nozzles != null) ? obj.Nozzles.FirstOrDefault(nz9 => nz9 != null && nz9.Id == nzG59) : null;
                                    double zG59 = (nzG59o != null) ? nzG59o.GetWorldPosition(obj).Item3 : outFlows2[f59g].z;
                                    hSealMin59 = Math.Min(hSealMin59, hWaterS2 - zG59);
                                }
                                if (hSealMin59 == double.PositiveInfinity) hSealMin59 = 0.0;
                                double vSumNom59 = 0.0;
                                for (int f59g2 = 0; f59g2 < outFlows2.Count; f59g2++)
                                    if (outFlows2[f59g2].edgeIdx >= 0)
                                        vSumNom59 += perVL51[f59g2] * kLimL51 + perVG51[f59g2] * kLimG51 + perVW51[f59g2] * kLimW51;
                                double dLevelSub59 = vSumNom59 / aSeal59; // падение уровня за подшаг, м
                                gateSealSafe59 = (vSumNom59 <= 1e-12) || (hSealMin59 > 2.0 * dLevelSub59);
                                TechScheme.GgaSolver.TempD97bTrace.Push(string.Format("tp_lim_gate: obj={0} hSeal={1:0.####} dLvlSub={2:0.#####} vNom={3:0.####} safe={4}", obj.Name, hSealMin59, dLevelSub59, vSumNom59, gateSealSafe59)); // TEMP-DIAG D97b (снаружи гейта)
                            }
                            if (!double.IsNaN(pRecv59) && !gateSealSafe59 && obj.GasPressure < pRecv59 && obj.GasPressure < pPad0_59 - 1e-9) // v58.9.27: режем только то, что опустил сам подшаг; v58.9.156: гейт по глубине печати
                            {
                                limitFired59 = true;
                                TechScheme.GgaSolver.TempD97bTrace.Push(string.Format("tp_lim_start: obj={0} Ppad={1:0.######} pRecv={2:0.######} pPad0={3:0.######}", obj.Name, obj.GasPressure, pRecv59, pPad0_59)); // TEMP-DIAG D97b
                                double[] inD59 = new double[maxC], outD59 = new double[maxC];
                                for (int i = 0; i < maxC; i++)
                                {
                                    inD59[i] = dts2 * (moleInLiq[i] + moleInGas[i]);
                                    // v58.9.173 (Задача 1): список-«истина» переноса за подшаг — molOutNetK51
                                    // (фактические моли рёбер). Лимитер ниже масштабирует N как alpha*outD59,
                                    // значит и отток рёбер обязан масштабироваться той же alpha — иначе
                                    // «списание != перенос» на тиках отсечки (то же расщепление каналов,
                                    // что ломало B1 в v172). Состав — per-component, без магических множителей.
                                    outD59[i] = dts2 * molOutNetK51[i];
                                }
                                double alpha59 = 1.0;
                                for (int it59 = 0; it59 < 5; it59++)
                                {
                                    double lim59 = RecvLimit59();
                                    if (double.IsNaN(lim59)) break;
                                    double pTarget59 = lim59 + padStepFrac59 * Math.Max(0.0, pPad0_59 - lim59);
                                    if (obj.GasPressure >= pTarget59 - 1e-6) break;
                                    double den59 = pPad0_59 - obj.GasPressure;
                                    double aNew59 = (den59 > 1e-9) ? alpha59 * (pPad0_59 - pTarget59) / den59 : 0.0;
                                    TechScheme.GgaSolver.TempD97bTrace.Push(string.Format("tp_lim_iter: lim={0:0.######} pTarget={1:0.######} Ppad={2:0.######} den={3:0.######E+00} aNew={4:0.####} alpha0={5:0.####}", lim59, pTarget59, obj.GasPressure, den59, aNew59, alpha59)); // TEMP-DIAG D97b
                                    alpha59 = Math.Max(0.0, Math.Min(alpha59, aNew59));
                                    for (int i = 0; i < maxC; i++)
                                        N[i] = Math.Max(0.0, N0_59[i] + inD59[i] - alpha59 * outD59[i]);
                                    obj.LiquidLevel = lvl0_59; obj.GasPressure = pPad0_59;
                                    splitSub60 = ApplyIsochoricSplit(obj, N, maxC, cellTemp, pCell, settings, (simMode ? 0.05 / substeps2 : 1.0), null, xNow, state, (simMode ? Math.Exp(-dts2 / padTau30) : 0.0));
                                    if (alpha59 <= 1e-9) break;
                                }
                                TechScheme.GgaSolver.TempD97bTrace.Push(string.Format("tp_lim_after: alpha={0:0.####} Ppad={1:0.######}", alpha59, obj.GasPressure)); // TEMP-DIAG D97b
                                double limF59 = RecvLimit59();
                                if (!double.IsNaN(limF59) && obj.GasPressure < limF59) // страховка: подшаг без оттока
                                {
                                    TechScheme.GgaSolver.TempD97bTrace.Push(string.Format("tp_lim_safety: limF={0:0.######} Ppad={1:0.######} -> alpha=0", limF59, obj.GasPressure)); // TEMP-DIAG D97b
                                    alpha59 = 0.0;
                                    for (int i = 0; i < maxC; i++) N[i] = Math.Max(0.0, N0_59[i] + inD59[i]);
                                    obj.LiquidLevel = lvl0_59; obj.GasPressure = pPad0_59;
                                    splitSub60 = ApplyIsochoricSplit(obj, N, maxC, cellTemp, pCell, settings, (simMode ? 0.05 / substeps2 : 1.0), null, xNow, state, (simMode ? Math.Exp(-dts2 / padTau30) : 0.0));
                                }
                                alphaUsed59 = alpha59;
                                pRecv59 = RecvLimit59();
                                for (int f59i = 0; f59i < outFlows2.Count; f59i++)
                                {
                                    var f59l = outFlows2[f59i];
                                    if (f59l.edgeIdx < 0) continue;
                                    if (f59l.qSgn <= 0) continue; // D97b-ф2 v58.9.152: перезапись Q=qSgn*kE59*alpha — только оттоки; ребро-приток сохраняет kE51-запись (иначе alpha=0 стирал и приток)

                                    double volE59 = perVL51[f59i] + perVG51[f59i] + perVW51[f59i];
                                    double kE59 = (volE59 > 1e-15) ? Math.Max(0.0, Math.Min(1.0,
                                        (perVL51[f59i] * kLimL51 + perVG51[f59i] * kLimG51 + perVW51[f59i] * kLimW51) / volE59)) : 1.0;
                                    TechScheme.GgaSolver.TempD97bTrace.Push(string.Format("tp_f59: conn={0} qSgn={1:0.######E+00} kE59={2:0.####} alpha={3:0.####} obj={4}", f59l.edgeIdx, f59l.qSgn, kE59, alphaUsed59, obj.Name)); // TEMP-DIAG D97b
                                    TechScheme.GgaSolver.TempD97bTrace.Push(string.Format("tp_alphaused: alphaUsed={0:0.####} kE59={1:0.####}", alphaUsed59, kE59)); // v58.9.154 (п.4) | BUDcad 2.3-59 Блок 1: дубль маркера (задача 44 п.2.1) и аккумулятор padQAcc59 сняты вместе с перезаписью e.Q лимитером; отгрузка подшага собирается веткой f87 (TickTransfer = shipped), e.Q = qNet (З7)
                                    if (padSubKE59 < 0.0) padSubKE59 = kE59;
                                }
                            }
                            // BUDcad 2.3-60 Блок 3.2: спилл подшага — из N не остаётся (однократно за подшаг,
                            // по последнему split-вызову: промежуточные лимитерные вызовы публикуют obj,
                            // но N восстанавливается и спилл берётся только финальный).
                            if (splitSub60 != null && splitSub60.Spill != null && splitSub60.Spill.Sum() > 1e-12)
                            {
                                for (int iSp60 = 0; iSp60 < maxC; iSp60++)
                                {
                                    N[iSp60] = Math.Max(0.0, N[iSp60] - splitSub60.Spill[iSp60]);
                                    spillTick60[iSp60] += splitSub60.Spill[iSp60];
                                }
                                spillTickV60 += splitSub60.SpillV;
                            }
                            // v58.9.87: интеграл переноса по рёбрам. perV* — заявленные
                            // объёмные доли ребра (НЕ умножены на kLim), поэтому kLim и
                            // альфа применяются здесь явно и ровно один раз.
                            // v58.9.173 (Задача 1, вариант (в)): МАССА переноса — из edgeMolSub
                            // (моли фактического оттока рёбер за подшаг, накопленные в f51-цикле
                            // теми же числами, что и списание из N), умноженные на применённую
                            // альфу лимитера. Тождество «TickMass == списанное из N» — по
                            // построению на любом подшаге, включая тики отсечки (alpha<1).
                            // perV-механика остаётся ТОЛЬКО для объёма vSum87 (вытесненный объём,
                            // м³) — уровень/запасы не переключаются на новый канал.
                            for (int f87 = 0; f87 < outFlows2.Count; f87++)
                            {
                                var fL87 = outFlows2[f87];
                                if (fL87.edgeIdx < 0) continue;
                                double vL87 = perVL51[f87] * kLimL51 * alphaUsed59 * dts2;
                                double vG87 = perVG51[f87] * kLimG51 * alphaUsed59 * dts2;
                                double vW87 = perVW51[f87] * kLimW51 * alphaUsed59 * dts2;
                                double vSum87 = vL87 + vG87 + vW87;
                                padSubVSum += vSum87;
                                if (vSum87 <= 1e-18) continue;
                                double[] mArr87;
                                if (!res.TickTransferMass.TryGetValue(fL87.edgeIdx, out mArr87) || mArr87 == null)
                                { mArr87 = new double[maxC]; res.TickTransferMass[fL87.edgeIdx] = mArr87; }
                                double vPrev87; res.TickTransferVol.TryGetValue(fL87.edgeIdx, out vPrev87);
                                res.TickTransferVol[fL87.edgeIdx] = vPrev87 + vSum87;
                                for (int i87 = 0; i87 < maxC; i87++)
                                {
                                    double mi87 = (i87 < ComponentLibrary.Items.Count) ? ComponentLibrary.Items[i87].MolarMass : 0.0;
                                    if (mi87 <= 1e-9) continue;
                                    // v58.9.173 (Задача 1): масса — фактический моль-перенос ребра
                                    // (edgeMolSub, кмоль/с — тот же канал, что molOutNetK51/списание),
                                    // за подшаг: × dts2; НЕ пересчёт perV-объёмов по составу ячейки.
                                    mArr87[i87] += mi87 * edgeMolSub[f87][i87] * alphaUsed59 * dts2;
                                }
                            }
                            // v2.3-п2 Ш3 (решение владельца): транспорт конвенционного инерта слитого
                            // узла — ТОЛЬКО по газовой доле решённого расхода (perVG51: погружённый
                            // конец инерт не берёт, его уходит жидкость и растит V_gas). Перемешанная
                            // газовая фаза: инерт выносится в своей доле, n ← n·(1 − Δn_вых/n_газ),
                            // n_газ = пар+сухие (PhaseVaporMoles, уже пересчитан split'ом подшага) + n_вирт.
                            // Порядок внутри подшага фиксирован: отток по решённым Q → split (V_gas и
                            // P_pad по закону) → списание инерта; published P_pad учитывает списание на
                            // следующем подшаге/тике — тот же явный лаг, что и посев initP из GasPressure.
                            // Единая точка публикации закона — ApplyIsochoricSplit (второй не вводим).
                            if (mergedPad54 && state != null && state.PadInertMoles.TryGetValue(objId, out var nVirT54) && nVirT54 > 0.0)
                            {
                                double ventVolT54 = 0.0;
                                for (int fT54 = 0; fT54 < outFlows2.Count; fT54++)
                                    if (outFlows2[fT54].edgeIdx >= 0) ventVolT54 += perVG51[fT54];
                                double dnOutT54 = ventVolT54 * kLimG51 * alphaUsed59 * dts2 * rhoOutG2 / Math.Max(1e-9, mAvgG2); // кмоль газовой фазы за подшаг
                                if (dnOutT54 > 1e-18)
                                {
                                    double nGasSpecT54 = state.PhaseVaporMoles.TryGetValue(objId, out var gT54) ? Math.Max(0.0, gT54) : 0.0;
                                    double nGasTotT54 = nGasSpecT54 + nVirT54;
                                    if (nGasTotT54 > 1e-15)
                                    {
                                        double fracT54 = Math.Min(1.0, dnOutT54 / nGasTotT54); // охрана: Δn_вых ≤ n_газ_всего
                                        state.PadInertMoles[objId] = Math.Max(0.0, nVirT54 * (1.0 - fracT54));
                                    }
                                }
                            }
                            // v58.9.23 TEMP-DIAG
                            padSubLastVSum = padSubVSum;
                            padSubVLiq1 = Math.Max(0.0, Math.Min(obj.Volume, obj.LiquidLevel * obj.Volume));
                            if (state != null && state.OverflowExcessV.TryGetValue(objId, out var padSubOverExV)) padSubOverEx = Math.Max(0.0, padSubOverExV);
                            if (simMode && settings.DebugTraces) // ПРАВКА 90 (Блок 1.1): спам только по флагу
                            {
                                double z059 = (outFlows2.Count > 0) ? outFlows2[0].z : 0.0;
                                double q059 = (outFlows2.Count > 0) ? outFlows2[0].qAbs : 0.0;
                                string s59 = $"PADLIM «{obj.Name}» t={(state != null ? state.TickCount : -1)} s2={s2}: L={obj.LiquidLevel:0.#####} WL={obj.WaterLevel:0.#####} hW={hWaterS2:0.####} hL={hLiqS2:0.####} z0={z059:0.####} q0={q059:0.######} VW={outVolWS2:0.######} VL={outVolLiqS2:0.######} VG={outVolGasS2:0.######} P0={pPad0_59:0.######} Pпосле={obj.GasPressure:0.######} Pпр={(double.IsNaN(pRecv59) ? -999.0 : pRecv59):0.######} отсечка={(limitFired59 ? 1 : 0)} альфа={alphaUsed59:0.###}";
                                SessionLog.Write(s59);
                                Console.WriteLine(s59);
                            }
                            // v58.9.155 (замер п.3): inDM/outDM за подшаг (кг по M(xNow)), Ppad до/после split, dWeir за подшаг
                            double padSubM = MolarMassOf(xNow);
                            double padSubInMol = 0.0, padSubOutMol = 0.0;
                            for (int iM51 = 0; iM51 < maxC; iM51++)
                            {
                                padSubInMol += dts2 * (moleInLiq[iM51] + moleInGas[iM51]);
                                padSubOutMol += dts2 * (molOutL2 * xL2[iM51] + molOutG2 * yG2[iM51] + molOutW2 * xW2[iM51]);
                            }
                            // v58.9.155 (PADSUB): снимок подшага — шапка (разбор п.1-п.4 владельца)
                            TechScheme.GgaSolver.TempD97bTrace.Push(string.Format(
                                "PADSUB tick={0} s2={1} lim={2} alpha={3:0.####} qF51={4} qF59={5} | N0={6:0.####} N51={7:0.####} N59={8:0.####} dNm={9:0.####} | vLiq0={10:0.#####} vLiq1={11:0.#####} dVLiq={12:0.#####} | book: bV13={13:0.####} overEx={14:0.####} weirBook={15:0.####} headM={16:0.####} | kLim L={17:0.####} G={18:0.####} W={19:0.####} kE51={20} kE59={21} volE={22} | pRecv={23:0.######} Ppad={24:0.######} col={25:0.####} perVL={26:0.####} perVG={27:0.####} perVW={28:0.####} vSum={29:0.####} | inDM={30:0.####} outDM={31:0.####} Ppad0={32:0.######} Ppad1={33:0.######} dWeir={34:0.####} oF2C={35}",
                                (state != null ? state.TickCount : -1), s2, (limitFired59 ? 1 : 0), alphaUsed59,
                                (qF51snap.Count > 0 ? qF51snap[0].ToString("0.######E+00", System.Globalization.CultureInfo.InvariantCulture) : "n/a"),
                                (outFlows2.Count > 0 && outFlows2[0].edgeIdx >= 0 && res.TickTransferVol.TryGetValue(outFlows2[0].edgeIdx, out var ttv59b) ? ttv59b.ToString("0.######E+00", System.Globalization.CultureInfo.InvariantCulture) : "n/a"), // BUDcad 2.3-59 Блок 1: поле qF59 — нарастающий shipped (TT), не e.Q
                                padSubN0, padSubN51, N.Sum(), (N.Sum() - padSubN0) * MolarMassOf(xNow),
                                padSubVLiq0, padSubVLiq1, padSubVLiq0 - padSubVLiq1,
                                blockVol13, padSubOverEx, (state != null ? state.WeirBookVol : 0.0),
                                (state != null && state.OverflowHeadM.TryGetValue(objId, out var padSubHeadM) ? padSubHeadM : double.NaN),
                                kLimL51, kLimG51, kLimW51,
                                (padSubKE51.Count > 0 ? padSubKE51[padSubKE51.Count - 1].ToString("0.####", System.Globalization.CultureInfo.InvariantCulture) : "n/a"),
                                (padSubKE59 >= 0 ? padSubKE59.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture) : "n/a"),
                                (padSubVolE51 >= 0 ? padSubVolE51.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture) : "n/a"),
                                pRecv59, obj.GasPressure,
                                HydraulicEngine.HydrostaticColumn(obj, (outFlows2.Count > 0 ? outFlows2[0].z : 0.0)),
                                (perVL51.Length > 0 ? perVL51[0] : 0.0), (perVG51.Length > 0 ? perVG51[0] : 0.0), (perVW51.Length > 0 ? perVW51[0] : 0.0),
                                padSubLastVSum,
                                padSubInMol * padSubM, padSubOutMol * padSubM, padSubPPad0, padSubPPad1,
                                state != null ? (state.WeirBookVol - padSubWeir0) : 0.0, outFlows2.Count)); // TEMP-Замер: oF2C = outFlows2.Count
                        }
                        res.ClippedMolesTotal += clippedSum50; // v58.9.99: clipping diagnostics
                        // BUDcad 2.3-59 Блок 1: публикация интеграла padQAcc59 в e.Q снята — e.Q
                        // публикуется ОДИН раз из CellLedger (qNet) в конце обработки объекта.
                        substepped2 = substeps2 > 1;
                        xCell = NormalizeMoles(N);
                        Ntot = N.Sum();
                        // w48 (телеметр А1): моли ячейки после подшагов — видно, доходит ли вода до N
                        if (iWtel >= 0)
                            SessionLog.Write($"CELL-ТЕЛЕМ [подшаги] «{obj.Name}»: Nвода={N[iWtel]:0.###} кмоль ({N[iWtel] * 18.02:0.###} кг), Nобс={Ntot:0.###} кмоль, clipped={clippedSum50:0.####} кмоль; приток вода: жидк={telInWaterLiq:0.###}/газ={telInWaterGas:0.###} кмоль/с, βвх={(telBetaCnt > 0 ? telBetaInSum / telBetaCnt : -1):0.###}, вода во входе≤{telXfWater:P1}; фазы: W={obj.WaterLevel:P1} L={obj.LiquidLevel:P1}, P={obj.GasPressure:0.##} бар, mW={obj.WaterMass:0.###}/mL={obj.LiquidMass:0.###}/mG={obj.VaporMass:0.###} кг");
                    }
                    else
                    {
                    
                    double[] N0 = (double[])N.Clone();
                    double cellFactor = 1.0 + dt * moleOut / Math.Max(1e-12, Ntot);
                    for (int i = 0; i < maxC; i++)
                        N[i] = (N0[i] + dt * moleIn[i]) / cellFactor;
                    // v23: при большой оборачиваемости (dt·out/Ntot > 10) двух проходов мало —
                    // фикс-поинт по moleOut зациклен: до 4 проходов с ранним выходом по
                    // стабилизации moleOut. В обычных режимах проходов по-прежнему 2 —
                    // поведение не меняется (v18 фикспоинт сохранён).
                    double turnover = dt * moleOut / Math.Max(1e-12, Ntot);
                    int passes = turnover > 10.0 ? 4 : 2;
                    double moleOutPrev = moleOut;
                    for (int pass = 1; pass < passes; pass++)
                    {
                        double NtotIter = N.Sum();
                        if (NtotIter <= 1e-12) break;
                        double[] xIter = NormalizeMoles(N);
                        double rhoIter = HydraulicEngine.CalculateDensity(xIter, cellTemp, pCell);
                        double mIter = MolarMassOf(xIter);
                        double moleOutIter = outVol * rhoIter / Math.Max(1e-9, mIter);
                        if (pass > 1 && Math.Abs(moleOutIter - moleOutPrev) <= 1e-6 * Math.Max(1e-9, moleOutPrev)) break;
                        moleOutPrev = moleOutIter;
                        double cellFactor2 = 1.0 + dt * moleOutIter / Math.Max(1e-12, Ntot);
                        for (int i = 0; i < maxC; i++)
                            N[i] = (N0[i] + dt * moleIn[i]) / cellFactor2;
                    }
                    if (N.Sum() < 0) for (int i = 0; i < maxC; i++) N[i] = 0; 
                    double NtotAfter = N.Sum();
                    xCell = NtotAfter > 1e-9 ? NormalizeMoles(N)
                        : (moleInTotal > 1e-12 ? NormalizeTo(moleIn, maxC) : xNow);
                    Ntot = NtotAfter;
                    }
                }
                else if (moleInTotal > 1e-12)
                {
                    xCell = NormalizeTo(moleIn, maxC);
                    if (simMode)
                    {
                        // Пустая ячейка с притоком накапливает моли (иначе состав не запомнится)
                        for (int i = 0; i < maxC; i++) N[i] += dt * moleIn[i];
                        Ntot = N.Sum();
                        if (Ntot > 1e-9) xCell = NormalizeMoles(N);
                    }
                }
                else
                {
                    xCell = Ntot > 1e-9 ? NormalizeMoles(N) : NormalizeTo(obj.Composition, maxC);
                }
                if (xCell == null) continue;

                // === Реакции (Reactor) ===
                // v46 (A1): энергобаланс ячейки РЕШАЕТСЯ, а не перезатирается смесью входов:
                //   m·cp·(T_new − T_old)/dt = Q_rxn + Σṁ_in·cp·(T_in − T_old) − UA·(T_old − tAmb)
                // T — состояние (state.CellTemperatories, переживает тики). В стационаре —
                // алгебраическое решение с внутренней итерацией по T (Аррениус). Тепло реакции
                // теперь учитывается и в НЕ-simMode (раньше игнорировалось совсем).
                // PFR: профиль температуры по подшагам — в ApplyReactionsToMoles (A3).
                // Batch: реакции идут и без притока (simMode) — раньше требовался приток.
                bool reactEnergyHandled = false;
                if (isReactorWithRx && (simMode || moleInTotal > 1e-12))
                {
                    if (obj.Reactions.Any(r => r.UsesMolePath))
                    {
                        double tOld = cellTemp;
                        double mKgCell = Ntot * Math.Max(1e-9, MolarMassOf(xCell));
                        double cpMassKJ = Math.Max(0.01, CpMassOf(xCell, tOld));
                        // ПАКЕТ 65, Блок 2.2: книга кумулятива Xmax — «поступило» (приток тика +
                        // начальный инвентарь при первом обращении); тип сцены ПО КОДУ: приток есть —
                        // ПРОТОЧНЫЙ (CSTR), нет — ПЕРИОДИЧЕСКИЙ (batch). См. ReactionEngine.BookFed65.
                        var book65 = ReactionEngine.BookFed65(state, obj, N, dt, moleIn);
                        // Спринт 4: мольный путь — стехиометрия + Аррениус + тепло.
                        // v55.17 (реестр п.104): tOutSub ИСПОЛЬЗУЕТСЯ — внутренний профиль подшагов
                        // уже применил тепло реакции к температуре (раньше отбрасывался: кинетика
                        // «видела» рост T, а итоговая T считалась явным Эйлером по полному qKJ).
                        double qKJ = ReactionEngine.ApplyReactionsToMoles(obj, N, Math.Max(0.01, obj.Volume), dt, tOld, pCell, feedVol * 3600.0, mKgCell, cpMassKJ, out double tOutSub104, book65, true);
                        double NtotR = N.Sum();
                        xCell = NtotR > 1e-9 ? NormalizeMoles(N) : xCell;

                        if (simMode)
                        {
                            // v55.17 (реестр п.104): при PFR-профиле подшагов тепло реакции УЖЕ применено
                            // внутри (tOutSub) — внешний шаг НЕ повторяет его (двойного счёта нет);
                            // CSTR-профиль (substeps=1, tOutSub == tOld) — идёт внешним шагом.
                            double mKg = Math.Max(1e-9, NtotR * MolarMassOf(xCell));
                            double cpJ = Math.Max(1.0, CpMassOf(xCell, tOld) * 1000.0); // Дж/кг·К
                            double Ccell = Math.Max(1e-6, mKg * cpJ);
                            double qFlowW = 0.0;
                            if (moleInTotal > 1e-12)
                            {
                                double[] xIn = NormalizeTo(moleIn, maxC);
                                double tInMix = tempMixS > MinFlow ? tempMixW / tempMixS : tOld;
                                double rhoIn = HydraulicEngine.CalculateDensity(xIn, tInMix, pCell);
                                double cpInJ = Math.Max(1.0, CpMassOf(xIn, tInMix) * 1000.0);
                                qFlowW = feedVol * rhoIn * cpInJ * (tInMix - tOld); // Σṁ_in·cp·(T_in − T_old)
                            }
                            double tEnergyFrom104 = (Math.Abs(tOutSub104 - tOld) > 1e-9) ? tOutSub104 : tOld; // R34 (2.10, ревью): эндотермика PFR тоже передаётся (|Δ|>1e-9)
                            double uaRe = UaOf(obj);
                            // v55.17 (реестр п.94): полунеявный шаг — потери UA·(T_new − tAmb) решаются
                            // НЕЯВНО (безусловно устойчиво к жёсткости потерь; раньше явный Эйлер по T
                            // осциллировал ±50K при быстрых экзотермиках, кламп только ограничивал
                            // амплитуду, но не гасил колебания).
                            double dT94 = dt * (qFlowW + uaRe * settings.AmbientTemperature) / Ccell;
                            double tNew = (tEnergyFrom104 + dT94) / (1.0 + dt * uaRe / Ccell); // v55.17 (п.94/104)
                            double dT = tNew - tOld;
                            const double dTCap = 50.0;
                            if (Math.Abs(dT) > dTCap)
                            {
                                tNew = tOld + Math.Sign(dT) * dTCap;
                                dT = tNew - tOld;
                                res.Warnings.Add($"Реактор «{obj.Name}»: шаг температуры ограничен ±{dTCap:0} К/тик — уменьшите шаг времени или тепловыделение реакции.");
                            }
                            tNew = Math.Max(-100.0, Math.Min(2000.0, tNew));
                            state.CellTemperatures[objId] = tNew;
                            cellTemp = tNew;
                            reactEnergyHandled = true;
                        }
                        else if (moleInTotal > 1e-12)
                        {
                            // v46 (A1): стационар — T = T_in + Q_rxn(T)/(ṁ·cp) (итерация по T,
                            // затухание; UA входит в уравнение). Q_rxn = extent за 1 с · ΔHr —
                            // консистентно с существующей моделью стационарного состава.
                            double[] N0st = (double[])N.Clone();
                            double tS = tempMixS > MinFlow ? tempMixW / tempMixS : tOld;
                            double[] xIn = NormalizeTo(moleIn, maxC);
                            double rhoIn = HydraulicEngine.CalculateDensity(xIn, tS, pCell);
                            double mInKgs = Math.Max(1e-12, feedVol * rhoIn);
                            double cpSt = Math.Max(1.0, CpMassOf(N0st, tS) * 1000.0); // Дж/кг·К
                            for (int itT = 0; itT < 12; itT++)
                            {
                                var Ntmp = (double[])N0st.Clone();
                                // ПАКЕТ 65 Блок 2.2: Т-итератор на КЛОНЕ — кумулятивный потолок
                                // КОНСУЛЬТАЦИОННО (без записи в книгу: 12 итераций не считаются прогонами)
                                double qKJs = ReactionEngine.ApplyReactionsToMoles(obj, Ntmp, Math.Max(0.01, obj.Volume), 1.0, tS, pCell, feedVol * 3600.0, 0.0, 0.0, out _, book65, false);
                                double uaSt = UaOf(obj);
                                double tNew = tS + (qKJs * 1000.0 - uaSt * (tS - settings.AmbientTemperature)) / (mInKgs * cpSt);
                                tNew = Math.Max(-100.0, Math.Min(2000.0, tNew));
                                if (Math.Abs(tNew - tS) < 1e-4) { tS = tNew; break; }
                                tS = tS + 0.5 * (tNew - tS);
                            }
                            cellTemp = tS;
                            reactEnergyHandled = true;
                        }
                    }
                    else
                    {
                        // Совместимость: старые реакции с уравнением конверсии 1:1 (ΔHr отсутствует —
                        // теплового эффекта в этом формате нет, осознанное ограничение)
                        var tmpNode = new HydraulicNode { Key = "cell:" + objId, Temperature = cellTemp, Pressure = repNode.Pressure, MoleFractions = (double[])xCell.Clone() };
                        // ПАКЕТ 65, Блок 2.2: книга кумулятива Xmax (долевой путь) — «поступило»
                        // (приток тика + начальный инвентарь при первом обращении); потолок
                        // применяется ВНУТРИ ApplyReactions (нужен nTotCell — моли ячейки).
                        var book65 = ReactionEngine.BookFed65(state, obj, N, dt, moleIn);
                        ReactionEngine.ApplyReactions(obj, tmpNode, feedVol * 3600.0, book65, Math.Max(1e-9, N.Sum()));
                        if (tmpNode.MoleFractions != null)
                        {
                            xCell = tmpNode.MoleFractions;
                            if (simMode)
                            {
                                double NtotR = N.Sum();
                                for (int i = 0; i < maxC; i++) N[i] = xCell[i] * NtotR;
                            }
                        }
                    }
                }

                // === Потери тепла в стенки (UA-модель) — один раз за тик по состоянию ячейки ===
                // v46 (A1): у реактора с реакциями UA уже вошёл в уравнение энергии — не дублируем.
                double uaCell = UaOf(obj);
                // v58.9.155 (корректировка п.6): маркер D8 НАРУЖУ гейта — пишется безусловно для бака
                // (даже при ua=0), чтобы трасса k=0 не была пустой: tNew = расчётный cellTemp до UA.
                if (!reactEnergyHandled && !double.IsNaN(cellTemp))
                {
                    double tIn120o = tempMixS > MinFlow ? tempMixW / tempMixS : cellTemp;
                    double[] xIn120o = NormalizeTo(moleIn, maxC);
                    double rhoIn120o = HydraulicEngine.CalculateDensity(xIn120o, tIn120o, pCell);
                    double cpIn120o = CpMassOf(xIn120o, tIn120o) * 1000.0;
                    double mDotCp120o = Math.Max(0.0, feedVol) * rhoIn120o * cpIn120o;
                    LastUaDiag120 = "feedVol=" + feedVol.ToString("E3", System.Globalization.CultureInfo.InvariantCulture)
                        + " mixS=" + tempMixS.ToString("E3", System.Globalization.CultureInfo.InvariantCulture)
                        + " tIn=" + tIn120o.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)
                        + " rhoIn=" + rhoIn120o.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)
                        + " cpIn=" + cpIn120o.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)
                        + " mDotCp=" + mDotCp120o.ToString("E3", System.Globalization.CultureInfo.InvariantCulture)
                        + " ua=" + uaCell.ToString("E3", System.Globalization.CultureInfo.InvariantCulture)
                        + " tNew=" + cellTemp.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + " (gauge pre-UA)";
                }
                if (uaCell > 0 && !reactEnergyHandled && !double.IsNaN(cellTemp))
                {
                    double tAmb = settings.AmbientTemperature;
                    if (simMode)
                    {
                        double mAvgC = MolarMassOf(xCell);
                        double mKgC = N.Sum() * mAvgC;
                        double cpJ = CpMassOf(xCell, cellTemp) * 1000.0;
                        double Ccell = Math.Max(1e-6, mKgC * cpJ);
                        // v58.9.118 (В3, решение владельца A): тепловая ПАМЯТЬ ёмкости.
                        // При притоке cellTemp (:886) равен температуре смеси и состояние
                        // аппарата теряется. Интегрируем баланс полунеявно:
                        //   C*dT/dt = mDot*cp*(T_вх - T) - UA*(T - T_среды)
                        //   T_нов = (C*T_пред + mDotCp*dt*T_вх + UA*dt*T_среды)
                        //           / (C + mDotCp*dt + UA*dt)
                        // Без притока T_вх = T_пред -> неявная релаксация к среде.
                        // Форма безусловно устойчива (все коэффициенты положительны).
                        // v58.9.121: cell memory — from STATE by apparatus id.
                        // Node is unreliable: ProcessNode (:349) overwrites it with
                        // obj.Temperature, and nodes[0] may be an unconnected nozzle.
                        double tPrev118 = cellTemp;
                        if (simMode && state != null && state.CellTemperatures != null
                            && state.CellTemperatures.TryGetValue(objId, out double tSt121)
                            && !double.IsNaN(tSt121))
                            tPrev118 = tSt121;
                        else if (repNode != null && !double.IsNaN(repNode.Temperature))
                            tPrev118 = repNode.Temperature;
                        // v58.9.119: свойства ПРИТОКА, не ячейки. Ячейка может быть газовой
                        // (метан, ρ~0.7 кг/м3 при 1.4 бар), тогда адвекция занижается в тысячи раз
                        // и аппарат остывает до среды вместо баланса. Прецедент: :1340/:1342.
                        double tIn118 = tempMixS > MinFlow ? tempMixW / tempMixS : cellTemp;
                        double[] xIn118 = NormalizeTo(moleIn, maxC);
                        double rhoIn118 = HydraulicEngine.CalculateDensity(xIn118, tIn118, pCell);
                        double cpIn118 = CpMassOf(xIn118, tIn118) * 1000.0;
                        double mDotCp118 = Math.Max(0.0, feedVol) * rhoIn118 * cpIn118;
                        if (settings.WallThermalInertia)
                        {
                            // v71 (реестр п.30, C4): потери — ЯЧЕЙКА → СТЕНКА → ВОЗДУХ.
                            // Полушаговая цепочка: 1) ячейка отдаёт UA·(T_cell−T_wall)·dt;
                            // 2) стенка нагревается и отдаёт UA·(T_wall−T_amb)·dt в воздух.
                            // Стационар совпадает с прежней моделью (T_wall → T_cell),
                            // динамика замедляется тепловой массой стенки C_wall = UA·τ.
                            if (!state.WallTemperatures.TryGetValue(objId, out double tWall71))
                                tWall71 = tAmb; // инициализация стенки = температура воздуха
                            // v58.9.118: адвекция с памятью; обмен со средой — через стенку ниже.
                            cellTemp = (Ccell * tPrev118 + mDotCp118 * dt * tIn118)
                                     / (Ccell + mDotCp118 * dt);
                            double dTcw = uaCell * (cellTemp - tWall71) * dt / Ccell;
                            double qToWall = uaCell * (cellTemp - dTcw * 0.5 - tWall71); // полушаговое T ячейки для отдачи стенке
                            cellTemp -= dTcw;
                            double Cwall71 = Math.Max(1.0, uaCell * Math.Max(1.0, settings.WallTauSec));
                            tWall71 += uaCell * (cellTemp - tWall71) * dt / Cwall71;   // приход от ячейки (конец полушага T_cell)
                            tWall71 -= uaCell * (tWall71 - tAmb) * dt / Cwall71;       // отдача в воздух
                            tWall71 = Math.Max(-100.0, Math.Min(2000.0, tWall71));
                            state.WallTemperatures[objId] = tWall71;
                        }
                        else
                        {
                            // v58.9.118 (В3): полунеявный баланс адвекция + потеря в среду.
                            cellTemp = (Ccell * tPrev118 + mDotCp118 * dt * tIn118 + uaCell * dt * tAmb)
                                     / (Ccell + mDotCp118 * dt + uaCell * dt);
                            LastUaDiag120 = "feedVol=" + feedVol.ToString("E3")
                                + " mixS=" + tempMixS.ToString("E3")
                                + " tIn=" + tIn118.ToString("0.###")
                                + " rhoIn=" + rhoIn118.ToString("0.##")
                                + " cpIn=" + cpIn118.ToString("0.#")
                                + " mDotCp=" + mDotCp118.ToString("E3")
                                + " ua=" + uaCell.ToString("E3")
                                + " C=" + Ccell.ToString("E3")
                                + " tPrev=" + tPrev118.ToString("0.###")
                                + " tNew=" + cellTemp.ToString("0.###")
                                + " dt=" + dt.ToString("0.###");
                        }
                    }
                    else if (feedVol > MinFlow)
                    {
                        double rhoL = HydraulicEngine.CalculateDensity(xCell, cellTemp, pCell);
                        double mDot = feedVol * rhoL;
                        double cpK = CpMassOf(xCell, cellTemp);
                        if (mDot > 1e-9 && cpK > 0.1)
                            cellTemp = Math.Max(tAmb, cellTemp - uaCell * (cellTemp - tAmb) / (mDot * cpK * 1000.0));
                    }
                }

                // v58.9.121: record the integrated cell temperature in state.
                // Reactor with reactions keeps its own memory (:914-916) — do not touch.
                if (simMode && state != null && state.CellTemperatures != null
                    && !isReactorWithRx && !double.IsNaN(cellTemp))
                    state.CellTemperatures[objId] = cellTemp;

                // Записать состав и температуру во все узлы объекта
                foreach (var nodeIdx in nodes)
                {
                    var hn = res.Nodes[nodeIdx];
                    double oldT = hn.Temperature;
                    hn.MoleFractions = (double[])xCell.Clone();
                    if (!double.IsNaN(cellTemp))
                    {
                        hn.Temperature = cellTemp;
                        if (!double.IsNaN(oldT)) maxChange = Math.Max(maxChange, Math.Abs(cellTemp - oldT));
                    }
                }

                // v27 + v55.3 (реестр п.74): единственное место вытеснения для ёмкостей —
                // состав ЯЧЕЙКИ (после молевого баланса). Основной цикл Propagate для узлов
                // Tank/Separator AdvectOutgoing НЕ вызывает (см. начало Propagate).
                if (simMode)
                    foreach (var nodeIdx in nodes)
                    {
                        var nd73 = res.Nodes[nodeIdx];
                        if (nd73.IsVesselPad && settings.PhaseAdvectOut)
                        {
                            // v2.3-п1.2 (Р-1): слитой узел — фаза ПО КАЖДОМУ ребру по геометрии штуцера
                            // (при PhaseAdvectOut, как и для неслитых — флаг управляет адвекцией фазы).
                            Func<int, double[]> phaseByEdge73 = ei73 =>
                            {
                                var e73 = res.Edges[ei73];
                                int nzId73 = (e73.IndexA >= 0 && res.Nodes[e73.IndexA].IsVesselPad) ? e73.NozzleIdA : e73.NozzleIdB;
                                return PhaseCompositionForNozzle(obj, nzId73, settings);
                            };
                            AdvectOutgoing(res, nodeIdx, adjacency, settings, state, null, phaseByEdge73);
                        }
                        else if (settings.PhaseAdvectOut)
                        {
                            var phaseComp73 = PhaseCompositionForNozzle(obj, nd73, settings); // v73 (п.15) | v58.9.11: settings
                            AdvectOutgoing(res, nodeIdx, adjacency, settings, state, phaseComp73);
                        }
                        else
                            AdvectOutgoing(res, nodeIdx, adjacency, settings, state);
                    }

                // === Сепаратор: flash ячейки → фазы, уровень, массы, давление ===
                if (obj.IsPhaseSeparator)
                {
                    double T = repNode.Temperature + 273.15;
                    if (double.IsNaN(T)) T = 293.15;

                    if (Ntot <= 1e-9 && !simMode) // w51 (спринт 2, M2): bootstrap полного сосуда — только для
                    {                             // статики/отчётов; в динамике пустой сосуд остаётся пустым —
                        double mAvg = MolarMassOf(xCell);
                        double rho = HydraulicEngine.CalculateDensity(xCell, repNode.Temperature, pCell);
                        Ntot = obj.Volume * rho / Math.Max(1e-9, mAvg);
                        if (simMode) { for (int i = 0; i < maxC; i++) N[i] = xCell[i] * Ntot; }
                    }

                    // Единый хелпер выбора модели (ревью v13 п.9) — β сепаратора согласована с датчиками
                    var flash = FlashEngine.FlashFor(xCell, pCell, repNode.Temperature);
                    // v55.8 (реестр п.2): split вынесен в ApplyIsochoricSplit — тот же вызов делает
                    // каждый подшаг фазной модели (см. мольный баланс выше). Моле N не меняет.
                    // При подшагах (K>1) финальный вызов НЕ нужен: уровень уже распределён по подшагам
                    // с клампом 5 %/тик ÷ K (повторный вызов с полным клампом отменил бы ограничение).
                    if (!substepped2)
                    {
                        var splitFin60 = ApplyIsochoricSplit(obj, N, maxC, cellTemp, pCell, settings, (simMode ? 0.05 : 1.0), flash, xCell, state, (simMode ? Math.Exp(-dt / padTau30) : 0.0)); // R34 (P0-2): в статике — равновесие мгновенно (relax — остаточная доля n_prev: 0 → n=n_eq); кламп уровня снят
                        // BUDcad 2.3-60 Блок 3.2: спилл финального split — из N не остаётся
                        if (splitFin60 != null && splitFin60.Spill != null && splitFin60.Spill.Sum() > 1e-12)
                        {
                            for (int iFp60 = 0; iFp60 < maxC; iFp60++)
                            {
                                N[iFp60] = Math.Max(0.0, N[iFp60] - splitFin60.Spill[iFp60]);
                                spillTick60[iFp60] += splitFin60.Spill[iFp60];
                            }
                            spillTickV60 += splitFin60.SpillV;
                        }
                    }
                    // w48 (телеметр А1): моли ячейки после финального split — путь K=1
                    if (!substepped2 && iWtel >= 0)
                        SessionLog.Write($"CELL-ТЕЛЕМ [финал] «{obj.Name}»: Nвода={N[iWtel]:0.###} кмоль ({N[iWtel] * 18.02:0.###} кг), Nобс={Ntot:0.###} кмоль, clipped={clippedSum50:0.####} кмоль; приток вода: жидк={telInWaterLiq:0.###}/газ={telInWaterGas:0.###} кмоль/с, βвх={(telBetaCnt > 0 ? telBetaInSum / telBetaCnt : -1):0.###}, вода во входе≤{telXfWater:P1}; фазы: W={obj.WaterLevel:P1} L={obj.LiquidLevel:P1}, P={obj.GasPressure:0.##} бар, mW={obj.WaterMass:0.###}/mL={obj.LiquidMass:0.###}/mG={obj.VaporMass:0.###} кг");
                    // w13 (f3, п.1-г): сжатие подушки заблокированным притоком (изотермическое:
                    // P·V_G = const) — до обновления давлений узлов, чтобы сеть увидела рост.
                    // R38 (К3): компрессия — только при отсутствии водосливного пути (ребро-водослив
                    // не сработал). Демонтаж R24/R29-1/вброса Q: перелив теперь ребро-водослив (В.3) —
                    // решатель согласует Q сам, состав перелива — по фазе верхнего штуцера штатной
                    // механикой (бит waterTop51 уходит вместе с демонтажем).
                    if (fullTank13 && blockVol13 > 0)
                    {
                        // v58.9.150 (D2, разбор пилы ZDiag_pad): компрессия подушки — ТОЛЬКО при
                        // фактическом газе. V_gas — единый с EOS (state.PadVGasM3, D1). В liquid-limit
                        // (V_gas=0) сжимать нечего: давление ведёт сеть по податливости жидкости
                        // (З5/З7), заблокированный приток поднимает P через ёмкостный член решателя
                        // до давления источника. Прежний закон на фиктивном 0.01·V поднимал P на
                        // ×1.3–1.57 за тик и давал предельный цикл ~0.25↔0.36 бар (пила ZDiag_pad).
                        // Статика (state == null) — прежняя формула: поведение статики не меняется.
                        double vg138 = 0.0;
                        bool hasGas138 = state != null && state.PadVGasM3.TryGetValue(objId, out vg138) && state.PhaseSplitDone.Contains(objId);
                        vG138 = hasGas138 ? Math.Max(0.0, vg138)
                                          : Math.Max(0.01 * obj.Volume, obj.Volume * (1.0 - Math.Min(1.0, obj.LiquidLevel)));
                        // BUDcad 2.3-61 Блок B: подушка существует только при значимом неконденсируемом
                        // вкладе p_nc>0.01 бар; насыщенный пар — изобарический буфер объёма, не упругая
                        // подушка; при n_nc≈0 давление ведёт сеть по податливости жидкости (З5/З7),
                        // компрессия не применяется (закон и дословное обоснование — в ApplyIsochoricSplit,
                        // Блок B). Пар-щель не сжимается: пар конденсируется, объём щели уходит.
                        // Статика (state == null) — прежняя формула: поведение статики не меняется.
                        double tk61w = double.IsNaN(cellTemp) ? 298.15 : Math.Max(50.0, cellTemp + 273.15);
                        bool noCushion61 = state != null && vG138 > 1e-12 &&
                            NonCondensableMoles61(N, maxC, state, objId) * 8.314 * tk61w / (vG138 * 100.0)
                                <= 10.0 * Math.Max(1e-9, (settings != null ? settings.MinPressureBar : 0.001));
                        if (vG138 > 1e-12 && !noCushion61)
                        {
                            // v58.9.153 (К4): при else — сжатие не выполняется, PadCompressedV снимается: подушка восстанавливается в геометрический объём
                            vGnew138 = Math.Max(0.001 * obj.Volume, vG138 - blockVol13);
                            obj.GasPressure = Math.Min(200.0, Math.Max(0.001, obj.GasPressure * vG138 / vGnew138)); // v58.6.1: пол 0.001 (MinPressureBar)
                            if (state != null) state.PadCompressedV[objId] = vGnew138; // R29-2: персистентность сжатия (К3: жив)
                            // v2.3-п1.2 (мост Q2): компрессия поднимает и давление слитого узла — синхронизация п. H идемпотентна.
                            // v58.9.150 (D1): перезапись ТОЛЬКО при реальном газе; в liquid-limit узел остаётся
                            // на сетевом P — иначе state.PadNetworkP записывал опубликованное P и метрика
                            // |P_сети − P_EOS| всегда была нулевой (разбор D2).
                            foreach (var hn138 in res.Nodes) if (hn138.ObjId == obj.Id && hn138.IsVesselPad) hn138.Pressure = obj.GasPressure;
                        }
                        else if (state != null) state.PadCompressedV.Remove(objId); // v58.9.153 (К4): без газа — сжатие снимается
                    }

                    // v55.10 (реестр п.7): состав ячейки — в состояние (инициализация содержания
                    // мини-инвентаря штюцеров: «штюцер заполнен содержимым сосуда»)
                    if (simMode && state != null) state.CellCompositions[objId] = (double[])xCell.Clone();

                    // R38 (В.3): книга перелива — стоячий избыток над кромкой (вход закона водослива
                    // следующего тика). В режиме водослива — из фактических фаз (P0-4); в режиме
                    // компрессии — неабсорбированный blocked-объём (книга растёт только при насыщении
                    // подушки: перелив подхватывается, когда подушке некуда деться — бутстрап режима).
                    if (settings != null && settings.SimMode && state != null)
                    {
                        double vExc38 = 0.0;
                        if (fullTank13)
                        {
                            if (weirActive38)
                            {
                                double[] xcL38 = (obj.LiquidComposition != null && obj.LiquidComposition.Count > 0) ? obj.LiquidComposition.ToArray() : xCell;
                                double rhoL38 = HydraulicEngine.CalculateLiquidDensity(xcL38, cellTemp);
                                double[] xcW38 = (obj.WaterComposition != null && obj.WaterComposition.Count > 0) ? obj.WaterComposition.ToArray() : xcL38;
                                double rhoW38 = (obj.WaterComposition != null && obj.WaterComposition.Count > 0 && obj.WaterMass > 1e-9)
                                    ? HydraulicEngine.CalculateLiquidDensity(xcW38, cellTemp) : rhoL38;
                                double vLiqTot38 = (rhoL38 > 1e-9 ? obj.LiquidMass / rhoL38 : 0.0)
                                    + (rhoW38 > 1e-9 && obj.WaterMass > 1e-9 ? obj.WaterMass / rhoW38 : 0.0);
                                vExc38 = Math.Max(0.0, vLiqTot38 - obj.Volume);
                            }
                            else
                            {
                                double absorbed38 = Math.Max(0.0, vG138 - vGnew138);
                                vExc38 = Math.Max(0.0, blockVol13 - absorbed38);
                            }
                        }
                        state.OverflowExcessV[objId] = vExc38;
                        state.OverflowHeadM[objId] = HydraulicEngine.ExcessHeadM(obj, vExc38);
                        // BUDcad 2.3-60 Блок 2'.3: точный снимок Σ|WeirQ| за тик — срез v58.6.6 (>1e-5?:0)
                        // снят: в хвосте стока (неявный водослив проходит полосу <1e-5 м³/с) срез
                        // накапливал расхождение Σкниги ≠ Σ|WeirQ|·dt и валил тождество R38_E15 (1e-9).
                        state.WeirBookVol = qWeirVol38;
                        // BUDcad 2.3-60 Блок 3: СПИЛЛ — фактический перенос (списание из N) публикуется
                        // в TT-канал рёбер-водосливов («TickTransfer == списание из N», У1); моли·M → кг.
                        // Нет рёбер водослива — верхний отток; нет оттока вовсе — держится книгой (бутстрап
                        // компрессии, как прежде). Нулевой спилл — не публикуется.
                        if (spillTick60.Sum() > 1e-12)
                        {
                            var spillEdges60 = new List<int>();
                            foreach (var eiSp60 in objEdges59)
                            {
                                var eSp60 = res.Edges[eiSp60];
                                if (eSp60.WeirSign != 0) spillEdges60.Add(eiSp60);
                            }
                            if (spillEdges60.Count == 0)
                                foreach (var eiSp60 in objEdges59)
                                {
                                    var eSp60 = res.Edges[eiSp60];
                                    bool aCellSp60 = false, bCellSp60 = false;
                                    foreach (var uSp60 in nodes)
                                    {
                                        if (res.Nodes[uSp60].Key == eSp60.NodeAKey) aCellSp60 = true;
                                        if (res.Nodes[uSp60].Key == eSp60.NodeBKey) bCellSp60 = true;
                                    }
                                    bool outSp60 = (aCellSp60 && eSp60.Q > 0) || (bCellSp60 && eSp60.Q < 0);
                                    if (outSp60) spillEdges60.Add(eiSp60);
                                }
                            if (spillEdges60.Count > 0)
                            {
                                double shareSp60 = 1.0 / spillEdges60.Count;
                                foreach (var eiSh60 in spillEdges60)
                                {
                                    double vPrevSh60; res.TickTransferVol.TryGetValue(eiSh60, out vPrevSh60);
                                    res.TickTransferVol[eiSh60] = vPrevSh60 + spillTickV60 * shareSp60;
                                    double[] mSh60;
                                    if (!res.TickTransferMass.TryGetValue(eiSh60, out mSh60) || mSh60 == null) { mSh60 = new double[maxC]; res.TickTransferMass[eiSh60] = mSh60; }
                                    for (int iSh60 = 0; iSh60 < maxC && iSh60 < ComponentLibrary.Items.Count; iSh60++)
                                        mSh60[iSh60] += spillTick60[iSh60] * ComponentLibrary.Items[iSh60].MolarMass * shareSp60;
                                }
                            }
                        }
                        // R57-4 (ТЗ-Блок 2, физика/ядро — «перелив при заполнении до 100 %»):
                        // избыток притока при полном баке БЕЗ активного водослива переводится в
                        // переливную ветвь — реестр избытка OverflowExcessV (донор-реестр массового
                        // баланса, отводится водосливом при подключении; до того сжимает подушку —
                        // механика Э16 не тронута). Раньше перевод происходил МОЛЧА — на живых сценах
                        // выглядел как «запирание» ёмкости; теперь событие пишется в журнал
                        // (агрегация ≤1 сообщения на 60 подряд-тиков на объект, по образцу E12Agg).
                        if (fullTank13 && !weirActive38 && vExc38 > 1e-6)
                        {
                            var aggOv57 = OverflowAgg.Report(obj.Id, obj.Name, vExc38, feedVol, state.TickCount);
                            if (aggOv57 != null) SessionLog.Write(aggOv57);
                        }
                    }

                    // v46 (ревью B7): гидростатика ПО ВЫСОТЕ ШТЮЦЕРА (не одна P на все штуцеры).
                    // R38 (К2, P1-2): в динамике перезапись давлений узлов снята для ПОДКЛЮЧЁННЫХ
                    // штюцеров (P решена ёмкостным членом R35-б — К2); для штюцеров ВНЕ решённого
                    // графа (P == NaN) перезапись гидростатикой сохранена — сеть не решала их,
                    // честная гидростатика лучше NaN. Согласованность сети и ячейки — аудит ниже.
                    bool isSim38 = settings != null && settings.SimMode;
                    if (isSim38)
                    {
                        if (netQByNode38 == null)
                        {
                            netQByNode38 = new Dictionary<int, double>();
                            foreach (var ee38 in res.Edges)
                            {
                                if (ee38.IndexA >= 0) netQByNode38[ee38.IndexA] = (netQByNode38.TryGetValue(ee38.IndexA, out var v38a) ? v38a : 0.0) + ee38.Q;
                                if (ee38.IndexB >= 0) netQByNode38[ee38.IndexB] = (netQByNode38.TryGetValue(ee38.IndexB, out var v38b) ? v38b : 0.0) - ee38.Q;
                            }
                        }
                        // TASK_18: ёмкость узла (штюцера) и шаг тика — для допуска осведомлённости о потоке
                        double capNzAudit38 = Math.Max(1e-9, HydraulicEngine.CapacityTotalM3PerBar(obj) / Math.Max(1, obj.Nozzles != null ? obj.Nozzles.Count : 1));
                        double dtAudit38 = Math.Max(0.01, settings.TimeStepSeconds);
                        double pPadSnap38 = obj.GasPressure;
                        foreach (var nodeIdx in nodes)
                        {
                            var hnSep = res.Nodes[nodeIdx];
                            if (hnSep.IsVesselPad) continue; // v2.3-п1.2 (Q3): слитой узел — единство обеспечивает синхронизация п. H после Propagate; гидростатический аудит на z=0 не применим
                            double zNzSep = 0.0;
                            var nzSep = obj.Nozzles?.FirstOrDefault(nz => nz != null && nz.Id == hnSep.NozzleId);
                            if (nzSep != null) zNzSep = nzSep.GetWorldPosition(obj).Item3;
                            double pHydro38 = HydraulicEngine.HydrostaticP(obj, zNzSep);
                            if (double.IsNaN(hnSep.Pressure))
                            {
                                hnSep.Pressure = pHydro38; // R38: штюцер вне сети — гидростатика вместо NaN
                                continue;
                            }
                            double pNet38 = res.Nodes[nodeIdx].Pressure;
                            const double big38 = 1.0; // TASK_16 В-2: локальная константа порога «крупных»
                            // TASK_18 (А-1/Б-2 ТЗ-r55, решение Д-1 реализовано досрочно): допуск осведомлён о потоке —
                            // уравнение конденсатора узла: |P − P0| = |Σq|·Δt/C. Активный слив/приток законно уводит
                            // P узла от гидростатики на q·Δt/C (переходный процесс — разбор А-1), застойный дефект
                            // R37 (расхождение при q≈0) по-прежнему ловится базовым порогом 0.05 бара.
                            double netQ38 = (netQByNode38 != null && netQByNode38.TryGetValue(nodeIdx, out var nq38)) ? nq38 : 0.0;
                            double tolFlow38 = Math.Max(0.05, Math.Abs(netQ38) * dtAudit38 / capNzAudit38);
                            if (Math.Abs(pNet38 - pHydro38) > tolFlow38)
                            {
                                double d38 = pNet38 - pHydro38;
#if DEBUG
                                // А-2 (ТЗ-r55, вар. б): вместо Debug.Assert (диалог в Windows гасит тест-хост) —
                                // запись LOG_miss уровня ERR; Release-диагностика не изменена.
                                SessionLog.Write($"ERR Э12-УСИЛЕНИЕ: «{obj.Name}» штюцер #{nodeIdx}: P сети {pNet38:0.####} бар != гидростатика {pHydro38:0.####} бар (расхождение {d38:+0.####;-0.####} > допуск {tolFlow38:0.####})");
#endif
                                if (Math.Abs(d38) > big38) // крупные не глушить: как в r51
                                    SessionLog.Write($"Э12-УСИЛЕНИЕ: «{obj.Name}» штюцер #{nodeIdx}: P сети {pNet38:0.####} бар != гидростатика {pHydro38:0.####} бар (расхождение {d38:+0.####;-0.####} > 0.05)");
                                var agg38 = E12Agg.Report(obj.Id, 0, obj.Name, nodeIdx, Math.Abs(d38), state != null ? state.TickCount : -1);
                                if (agg38 != null) SessionLog.Write(agg38);
                            }
                            double col38 = HydraulicEngine.HydrostaticColumn(obj, zNzSep);
                            if (Math.Abs(pPadSnap38 - (pNet38 - col38)) > Math.Max(tolFlow38, Math.Max(0.05, 0.05 * Math.Max(0.05, Math.Abs(pPadSnap38)))))
                            {
                                double d38b = pPadSnap38 - (pNet38 - col38);
                                if (Math.Abs(d38b) > big38) // крупные не глушить: как в r51
                                    SessionLog.Write($"Э12-УСИЛЕНИЕ: «{obj.Name}»: P подушки после split {pPadSnap38:0.####} бар != P сети − столб {pNet38 - col38:0.####} бар (штюцер #{nodeIdx})");
                                var agg38b = E12Agg.Report(obj.Id, 1, obj.Name, nodeIdx, Math.Abs(d38b), state != null ? state.TickCount : -1);
                                if (agg38b != null) SessionLog.Write(agg38b);
                            }
                        }
                    }
                    else
                    {
                        foreach (var nodeIdx in nodes)
                        {
                            var hnSep = res.Nodes[nodeIdx];
                            double zNzSep = 0.0;
                            var nzSep = obj.Nozzles?.FirstOrDefault(nz => nz != null && nz.Id == hnSep.NozzleId);
                            if (nzSep != null) zNzSep = nzSep.GetWorldPosition(obj).Item3;
                            res.Nodes[nodeIdx].Pressure = HydraulicEngine.HydrostaticP(obj, zNzSep);
                        }
                    }
                }

                // BUDcad 2.3-59 Блок 1 (публикация ledger): ЕДИНСТВЕННАЯ запись e.Q из пути ячейки —
                // e.Q = qNet (решённый расход сети, З7). ShippedV/MolByComp — из TickTransfer
                // (ветка f87 подшагов); AcceptedV — гейты приёма (k74/keep67); RejectedV — остаток
                // «заявлено − принято/отгружено»; SpillV — отгрузка рёбер-водосливов.
                foreach (var eiPub in objEdges59)
                {
                    var ledPub = res.CellLedger.TryGetValue(eiPub, out var ledP59) ? ledP59 : null;
                    if (ledPub == null) continue;
                    var ePub = res.Edges[eiPub];
                    res.Edges[eiPub].Q = ledPub.QNet;
                    double vTt59; double[] mTt59;
                    if (res.TickTransferVol.TryGetValue(eiPub, out vTt59)) ledPub.ShippedV = vTt59;
                    if (res.TickTransferMass.TryGetValue(eiPub, out mTt59) && mTt59 != null) ledPub.MolByComp = mTt59;
                    if (ePub.WeirSign != 0) ledPub.SpillV = ledPub.ShippedV;
                    bool aIsCell59 = false; bool bIsCell59 = false;
                    foreach (var u59 in nodes)
                    {
                        if (res.Nodes[u59].Key == ePub.NodeAKey) aIsCell59 = true;
                        if (res.Nodes[u59].Key == ePub.NodeBKey) bIsCell59 = true;
                    }
                    bool inflowPub = (aIsCell59 && ePub.Q < 0) || (bIsCell59 && ePub.Q > 0);
                    if (hasPhaseSplit && settings != null && settings.DynamicCapacity)
                    {
                        if (inflowPub && inflowEdges59.Contains(eiPub))
                            ledPub.AcceptedV = Math.Abs(ePub.Q) * dt * acceptF74 * keepF67;
                        ledPub.RejectedV = Math.Max(0.0, Math.Abs(ledPub.QNet) * dt - ledPub.AcceptedV - ledPub.ShippedV);
                    }
                    if (simMode && settings.DebugTraces)
                        TechScheme.GgaSolver.TempD97bTrace.Push(string.Format("cell_ledger: obj={0} edge={1} qNet={2:0.######E+00} accepted={3:0.######} shipped={4:0.######} rejected={5:0.######} spill={6:0.######} molSum={7:0.####}", obj.Name, eiPub, ledPub.QNet, ledPub.AcceptedV, ledPub.ShippedV, ledPub.RejectedV, ledPub.SpillV, (ledPub.MolByComp != null ? ledPub.MolByComp.Sum() : 0.0)));
                }
            }
        }

        // ==== v2.3-п2 Ш2+Ш3 (решение владельца): единое давление подушки слитого узла ====
        // Закон публикуется в ApplyIsochoricSplit: P_pad = pIso + n_вирт·R·T/V_gas_eff, бар, где
        // pIso — равновесное давление ОБЪЯВЛЕННЫХ компонентов (сухой газ + насыщенный пар), а
        // n_вирт — конвенционный инерт, досеянный из GasPressure(0) и TRANSPORTE'ный по газовым
        // концам (блок Ш3 в CapacityCells). Единицы: P[бар]·100 = кПа ⇒ n[кмоль] = P·100·V/(R·T)
        // и обратно P[бар] = n·R·T/(V·100) (ловушка фактора 100 проверена на Gas_Line:
        // 0.00707 кмоль·8.314·298/(0.05·100) = 3.503 бар).
        /// <summary>
        /// v55.8 (реестр п.2): изохорный split одной фазной итерации — вызывается из подшагов
        /// CapacityCells и финальным блоком сепаратора. Моле N не меняет; пишет в obj: уровни
        /// (Water/Liquid), массы, составы фаз, P подушки, тренд уровня. levelClampMax —
        /// ограничение |Δh| от ТЕКУЩЕГО obj.LiquidLevel (за тик 0.05; за подшаг 0.05/K).
        /// Включается только при «ёмкостная динамика = ВКЛ» (прежнее поведение при ВЫКЛ).
        /// </summary>
        // ==== v2.3-п2 §4.2/§8.3: разовый засев n_инерт по НАЧАЛЬНОМУ состоянию ====
        // n_инерт(0) = (GasPressure(0) − pIso(0))·V_gas(0)/(R·T), кмоль. pIso(0) — равновесие
        // ОБЪЯВЛЕННЫХ компонентов; поэтому для подушки с реальным N2/УВ-паром n_инерт = 0
        // (двойного счёта нет, §6), а для пустой подушки GasPressure над водой — весь остаток.
        // Вызывается до первого оттока; ключ создаётся один раз и далее меняется только
        // газовым транспортом (Ш3).
        private static void SeedMergedPadInert(SceneObject obj, double[] N, int maxC, double tCell, HydraulicSettings settings, SimulationState state)
        {
            if (obj == null || N == null || state == null || settings == null) return;
            if (!settings.SimMode || !settings.DynamicCapacity) return;
            if (obj.Kind != ObjectKind.Tank && obj.Kind != ObjectKind.Separator) return;
            if (obj.Nozzles == null || obj.Nozzles.Count < 1) return;
            if (state.PadInertMoles.ContainsKey(obj.Id)) return;
            if (N.Sum() <= 1e-12) return;
            double tC = tCell;
            double vEff = obj.Volume;
            if (state.PadCompressedV.TryGetValue(obj.Id, out var vPad) && vPad > 0)
            {
                double vL0 = Math.Max(0.0, Math.Min(1.0, obj.LiquidLevel)) * obj.Volume;
                vEff = Math.Min(obj.Volume, Math.Max(0.02 * obj.Volume, vPad + vL0));
            }
            double[] xl = new double[maxC], yg = new double[maxC], xw = new double[maxC];
            double nL, nG, nW, pIso; bool hasGas;
            IsochoricSplit(N, tC, vEff, Math.Max(0.001, obj.GasPressure), xl, yg, xw,
                out nL, out nG, out nW, out pIso, out hasGas, -1.0, 0.0, -1.0);
            double TK = Math.Max(50.0, tC + 273.15);
            double Mliq = MolarMassOf(nL > 1e-12 ? xl : N);
            double rhoL = (nL > 1e-12) ? HydraulicEngine.CalculateLiquidDensity(xl, tC) : 0.0;
            double vL = (nL > 1e-12 && Mliq > 1e-9 && rhoL > 1e-9) ? nL * Mliq / rhoL : 0.0;
            double MWwater = 0.0;
            for (int i = 0; i < maxC && i < ComponentLibrary.Items.Count; i++)
                if (string.Equals(ComponentLibrary.NameAt(i), "Вода", StringComparison.OrdinalIgnoreCase)) { MWwater = ComponentLibrary.Items[i].MolarMass; break; }
            double rhoW = (nW > 1e-12) ? HydraulicEngine.CalculateLiquidDensity(xw, tC) : 0.0;
            double vW = (nW > 1e-12 && MWwater > 1e-9 && rhoW > 1e-9) ? nW * MWwater / rhoW : 0.0;
            double vGas = vEff - vL - vW;
            double nVirt = 0.0;
            if (vGas > 0.0)
                nVirt = Math.Max(0.0, (Math.Max(0.001, obj.GasPressure) - pIso) * 100.0 * vGas / (8.314 * TK));
            state.PadInertMoles[obj.Id] = nVirt;
        }

        /// <summary>
        /// BUDcad 2.3-60 Блок 3.1: ЧИСТАЯ функция изохорного разбиения (N, T, V, P) → фазы+объёмы+pPad+spill.
        /// Без побочных записей: obj.*/state.* пишет только блок публикации (ApplyIsochoricSplit).
        /// Блок 3.2: ИНВАРИАНТ ВМЕСТИМОСТИ ВНУТРИ — vL+vW ≤ V; избыток молей возвращается как
        /// Spill (кмоль/компонент), в N не остаётся (вычитает вызывающий). Закон спилла: верхний
        /// слой (УВ-жидкость) уходит первым, затем вода — физика водослива (перелив сверху).
        /// pPad: V_gas&gt;0 → pIso + nVir·R·T/V_gas (nVir = -1: досев из pGuess); V_gas→0 → pGuess
        /// (жёсткая гидравлика — давление ведёт сеть,liquid-limit).
        /// </summary>
        public sealed class SplitResult60
        {
            public double[] XL, YG, XW;   // составы фаз (после спилла)
            public double nL, nG, nW;     // моли фаз ПОСЛЕ спилла, кмоль
            public double vL, vW, vG;      // объёмы, м³; vL+vW ≤ V — инвариант 3.2
            public double pPad;            // давление подушки, бар
            public double[] Spill;         // кмоль/компонент — избыток сверх вместимости
            public double SpillV;          // объём спилла, м³
            public double pIso;            // равновесное давление объявленных компонентов (диагностика)
            public bool HasGas;
        }

        public static SplitResult60 IsochoricSplitPure60(double[] N, double tC, double vFull, double pGuessBar,
            double padRelaxExp = 0.0, double nPadPrev = -1.0, double nWPadPrev = -1.0, double nVir = -1.0)
        {
            int maxC = N.Length;
            var r = new SplitResult60 { XL = new double[maxC], YG = new double[maxC], XW = new double[maxC], Spill = new double[maxC] };
            double[] xlIso = new double[maxC], ygIso = new double[maxC], xwIso = new double[maxC];
            double nLiso, nGiso, nWiso, pIso; bool gasIso;
            IsochoricSplit(N, tC, vFull, Math.Max(0.001, pGuessBar), xlIso, ygIso, xwIso,
                out nLiso, out nGiso, out nWiso, out pIso, out gasIso, nPadPrev, padRelaxExp, nWPadPrev);
            // v55.4 (порог слияния 0.3 %): тонкий водный слой растворяем в УВ-жидкость
            int iWater60 = -1;
            for (int i60 = 0; i60 < maxC && i60 < ComponentLibrary.Items.Count; i60++)
                if (string.Equals(ComponentLibrary.NameAt(i60), "Вода", StringComparison.OrdinalIgnoreCase)) { iWater60 = i60; break; }
            double MW60 = (iWater60 >= 0 && iWater60 < ComponentLibrary.Items.Count) ? ComponentLibrary.Items[iWater60].MolarMass : 18.02;
            double Mliq60 = MolarMassOf(nLiso > 1e-12 ? xlIso : N);
            double rhoL60 = (nLiso > 1e-12) ? HydraulicEngine.CalculateLiquidDensity(nLiso > 1e-12 ? xlIso : N, tC) : 0.0;
            double rhoW60 = (nWiso > 1e-12) ? HydraulicEngine.CalculateLiquidDensity(xwIso, tC) : 0.0;
            double vW60 = (nWiso > 1e-12 && rhoW60 > 1e-9) ? nWiso * MW60 / rhoW60 : 0.0;
            if (nWiso > 1e-12 && vW60 < 0.003 * Math.Max(1e-9, vFull))
            {
                double nLold60 = nLiso;
                for (int i60 = 0; i60 < maxC; i60++)
                    xlIso[i60] = (xlIso[i60] * nLold60 + xwIso[i60] * nWiso) / Math.Max(1e-12, nLold60 + nWiso);
                nLiso += nWiso; nWiso = 0.0; vW60 = 0.0;
                if (nLiso > 1e-12)
                {
                    Mliq60 = MolarMassOf(xlIso);
                    rhoL60 = HydraulicEngine.CalculateLiquidDensity(xlIso, tC);
                }
            }
            double vL60 = (Mliq60 > 1e-9 && rhoL60 > 1e-9) ? (nLiso * Mliq60 / rhoL60) : 0.0;
            // ==== Блок 3.2: ИНВАРИАНТ ВМЕСТИМОСТИ vL+vW ≤ V; избыток → Spill ====
            double vLiq60 = vL60 + vW60;
            if (vLiq60 > vFull && vFull > 1e-9)
            {
                double dv60 = vLiq60 - vFull;
                // верхний слой (УВ) уходит первым, вода — остатком (физика водослива)
                double dvL60 = Math.Min(dv60, vL60);
                double dvW60 = Math.Max(0.0, dv60 - dvL60);
                double sL60 = (rhoL60 > 1e-9 && Mliq60 > 1e-9) ? dvL60 * rhoL60 / Mliq60 : 0.0; // кмоль УВ
                double sW60 = (rhoW60 > 1e-9 && MW60 > 1e-9) ? dvW60 * rhoW60 / MW60 : 0.0;     // кмоль воды
                for (int i60 = 0; i60 < maxC; i60++) r.Spill[i60] = xlIso[i60] * sL60 + xwIso[i60] * sW60;
                nLiso = Math.Max(0.0, nLiso - sL60);
                nWiso = Math.Max(0.0, nWiso - sW60);
                vL60 = Math.Max(0.0, vL60 - dvL60);
                vW60 = Math.Max(0.0, vW60 - dvW60);
                r.SpillV = dv60;
            }
            double vG60 = Math.Max(0.0, vFull - vL60 - vW60);
            // pPad: газовый закон только при СВОБОДНОМ зеркале (жидкость+насыщ.пар < V);
            // иначе — liquid-limit: жёсткая гидравлика, P от сети (pGuess). Пар-щель (vVap вычтен
            // из vW) — не газовая подушка: при полном баке инерт вытеснен и газовая ветка с одним
            // паром коллапсирует P (E15: 2.3→0.001). Спилл (жидкость > V) — частный случай того же.
            double vVaporWorth60 = 0.0;
            if (iWater60 >= 0 && iWater60 < N.Length && rhoW60 > 1e-9 && MW60 > 1e-9)
                vVaporWorth60 = Math.Max(0.0, N[iWater60] - nWiso) * MW60 / rhoW60;
            double pPad60;
            if (vG60 > 1e-12 && vL60 + vW60 + vVaporWorth60 < vFull)
            {
                double tk60 = Math.Max(50.0, tC + 273.15);
                double nVir60 = (nVir >= 0.0) ? nVir
                    : Math.Max(0.0, (Math.Max(0.001, pGuessBar) - pIso) * 100.0 * vG60 / (8.314 * tk60));
                pPad60 = Math.Max(0.001, Math.Min(300.0, pIso + nVir60 * 8.314 * tk60 / (vG60 * 100.0)));
            }
            else pPad60 = Math.Max(0.001, pGuessBar);
            r.XL = xlIso; r.YG = ygIso; r.XW = xwIso;
            r.nL = nLiso; r.nG = nGiso; r.nW = nWiso;
            r.vL = vL60; r.vW = vW60; r.vG = vG60;
            r.pPad = pPad60; r.pIso = pIso; r.HasGas = gasIso;
            return r;
        }

        /// <summary>BUDcad 2.3-61 Блок B: неконденсируемые моли сосуда для критерия подушки —
        /// сухие газы (флаг IsNonCondensable первичен, список R27b: азот/кислород/водород/метан/СО/СО2
        /// — фолбэк) в инвентаре N плюс конвенционный инерт (state.PadInertMoles). Возврат — n_nc [кмоль]
        /// для p_nc = n_nc·8.314·T/(V_gas·100) [бар].</summary>
        private static double NonCondensableMoles61(double[] N, int maxC, SimulationState state, int objId)
        {
            double nNc61 = 0.0;
            string[] dryNames61 = { "Азот", "Кислород", "Водород", "Метан", "Оксид углерода", "Диоксид углерода" };
            for (int i61 = 0; i61 < maxC && i61 < ComponentLibrary.Items.Count; i61++)
            {
                bool dry61 = ComponentLibrary.Items[i61].IsNonCondensable; // v55.19 (реестр п.95): флаг первичен
                if (!dry61)
                {
                    string nm61 = (ComponentLibrary.Items[i61].Name ?? "").Trim();
                    foreach (var g61 in dryNames61) if (string.Equals(nm61, g61, StringComparison.OrdinalIgnoreCase)) { dry61 = true; break; }
                }
                if (dry61 && i61 < N.Length) nNc61 += Math.Max(0.0, N[i61]);
            }
            if (state != null && state.PadInertMoles.TryGetValue(objId, out var nVir61)) nNc61 += Math.Max(0.0, nVir61);
            return nNc61;
        }

        // BUDcad 2.3-60 Блок 3: возврат разбиения (фазы ПОСЛЕ спилла) вызывающему — сам метод
        // остаётся блоком ПУБЛИКАЦИИ (obj/state); N спилл вычитает вызывающий («в N не остаётся»).
        private static SplitResult60 ApplyIsochoricSplit(SceneObject obj, double[] N, int maxC, double tCellIsoIn, double pCell, HydraulicSettings settings, double levelClampMax, FlashResult flash, double[] xCellFallback, SimulationState state = null, double padRelaxExp = 1.0)
        {
            if (obj == null || settings == null || !obj.IsPhaseSeparator || !settings.DynamicCapacity) return null;
            double tCellIso = (!double.IsNaN(tCellIsoIn)) ? tCellIsoIn : 25.0;
            // v54.0: изохорное разбиение фаз (ёмкость = сепаратор, решение владельца).
            // Подушка задаётся геометрией и PVT, составы — Raoult; моли строго сохраняются.
            double[] xlIso = new double[maxC], ygIso = new double[maxC], xwIso = new double[maxC];
            double nLiso, nGiso, nWiso, pIso; bool gasIso;
            // v55.0: расслоение G/L/W — вода несмешиваемая (весь «Вода» в слой W),
            // УВ-подсистема — однократное испарение при P,T; подушка — по PVT от V_G.
            // R29-2 (итерация-8b): подушка живёт в СЖАТОМ объёме (w13-компрессия), если он меньше
            // уровневого: vEff = vG_сжатый + vL_уровневый + vW_уровневый — уровни не меняются
            // (моли жидкости те же), меняется только объём, на который делится P.
            double vEffIso = obj.Volume;
            if (state != null && state.PadCompressedV.TryGetValue(obj.Id, out var vPadIso) && vPadIso > 0)
            {
                double vL0Iso = Math.Max(0.0, Math.Min(1.0, obj.LiquidLevel)) * obj.Volume;
                // R38 (P0-5, К3): вода уже в LiquidLevel — vW0 не добавлять (двойной счёт прижимал
                // vEff к V и стирал персистентное сжатие R29-2а в режиме перелива).
                vEffIso = Math.Min(obj.Volume, Math.Max(0.02 * obj.Volume, vPadIso + vL0Iso));
            }
            // R30 (В.2): n_prev подушки — из состояния (rolling по подшагам: релаксация
            // самограничена, заморозка не нужна).
            double nPadPrevIso = (state != null && state.PadVaporMoles.TryGetValue(obj.Id, out var pv30)) ? pv30 : -1.0;
            double nWPadPrevIso = (state != null && state.PadWaterVaporMoles.TryGetValue(obj.Id, out var pw30)) ? pw30 : -1.0;
            // R34 (P0-2): n_prev не задан (-1) — релаксацию вести не от чего: мгновенное равновесие
            // (relax — остаточная доля n_prev в формуле n = n_eq + (n_prev−n_eq)·relax: 0 → n=n_eq)
            double padRelaxExpIso = (nPadPrevIso < 0.0 || nWPadPrevIso < 0.0) ? 0.0 : padRelaxExp;
            IsochoricSplit(N, tCellIso, vEffIso, Math.Max(0.001, obj.GasPressure), xlIso, ygIso, xwIso, // v58.6.1: пол 0.001 (MinPressureBar)
                out nLiso, out nGiso, out nWiso, out pIso, out gasIso, nPadPrevIso, padRelaxExpIso, nWPadPrevIso);
            IsoDiagHook?.Invoke($"[ISO-WRAP] id={obj.Id} V={obj.Volume:R} L={obj.LiquidLevel:R} vEff={vEffIso:R} tCell={tCellIso:R} nPadPrev={nPadPrevIso:R} nWPadPrev={nWPadPrevIso:R} relax={padRelaxExpIso:R} pGuess={Math.Max(0.001, obj.GasPressure):R} -> pIso={pIso:R} nGiso={nGiso:R} nWiso={nWiso:R}");
            // R27b-v4: запись молей подушки = УВ-ПАР (БЕЗ сухих газов — азот/воздух всегда
            // целиком в подушке и не конденсируются; их включение в пол переучитывало азотную
            // подушку как УВ-пар: 1.5 → 8.88 бар за 5 тиков, регресс Init_PhaseSplit_Roundtrip)
            // и БЕЗ водяного пара (его пол — отдельная величина nVapH2O по Psat).
            if (settings.SimMode && state != null)
            {
                int iwR27b = -1;
                for (int iR27b = 0; iR27b < maxC && iR27b < ComponentLibrary.Items.Count; iR27b++)
                    if (string.Equals(ComponentLibrary.NameAt(iR27b), "Вода", StringComparison.OrdinalIgnoreCase)) { iwR27b = iR27b; break; }
                double yW51 = (iwR27b >= 0 && iwR27b < ygIso.Length && ygIso[iwR27b] > 1e-12) ? ygIso[iwR27b] : 0.0;
                double nDryEst51 = 0.0;
                string[] dryNames51 = { "Азот", "Кислород", "Водород", "Метан", "Оксид углерода", "Диоксид углерода" };
                for (int i51d = 0; i51d < maxC && i51d < ComponentLibrary.Items.Count; i51d++)
                {
                    var nm51d = ComponentLibrary.NameAt(i51d);
                    for (int k51d = 0; k51d < dryNames51.Length; k51d++)
                        if (string.Equals(nm51d, dryNames51[k51d], StringComparison.OrdinalIgnoreCase)) { nDryEst51 += N[i51d]; break; }
                }
                state.PadVaporMoles[obj.Id] = Math.Max(0.0, nGiso - nDryEst51 - Math.Min(1.0, yW51) * nGiso);
                // R29-2: водяной пар подушки — отдельный пол (сжатие/расширение подушки его не
                // конденсирует в динамике; Psat-потолок остаётся потолком для НОВОГО испарения).
                state.PadWaterVaporMoles[obj.Id] = nGiso * Math.Min(1.0, yW51);
            }
            // R34 (P0-7): после первого split фазный инвентарь ИЗВЕСТЕН (и честный ноль) —
            // лимитер отличает «неизвестно» (k=1) и «=0» (k=0 — уход несуществующей фазы запрещён)
            if (state != null) state.PhaseSplitDone.Add(obj.Id);
            double Mvap = MolarMassOf(ygIso.Sum() > 1e-12 ? ygIso : ((flash != null && flash.Y != null) ? flash.Y : xCellFallback));
            double Mliq = MolarMassOf(nLiso > 1e-12 ? xlIso : ((flash != null && flash.X != null) ? flash.X : xCellFallback));
            double rhoV = HydraulicEngine.CalculateVaporDensity(ygIso.Sum() > 1e-12 ? ygIso : ((flash != null && flash.Y != null) ? flash.Y : xCellFallback), pCell, tCellIso);
            double rhoL = HydraulicEngine.CalculateLiquidDensity(nLiso > 1e-12 ? xlIso : ((flash != null && flash.X != null) ? flash.X : xCellFallback), tCellIso);

            // v54-наследие: vLiq/vLiqClamped вычислялись от flash-β (dead с v54.0) — удалены v58 (CS0219)
            // v45 (замечания технолога п.7/8, лог #53–#57): уровень и P газа ёмкости
            // пересчитываются от split ТОЛЬКО при «ёмкостная динамика = ВКЛ».
            double MWiso = 0.0;
            for (int iw = 0; iw < maxC && iw < ComponentLibrary.Items.Count; iw++)
                if (string.Equals(ComponentLibrary.NameAt(iw), "Вода", StringComparison.OrdinalIgnoreCase)) MWiso = ComponentLibrary.Items[iw].MolarMass;
            double rhoWiso = (nWiso > 1e-12) ? HydraulicEngine.CalculateLiquidDensity(xwIso, tCellIso) : 0.0;
            double vWiso = (nWiso > 1e-12 && rhoWiso > 1e-9) ? nWiso * MWiso / rhoWiso : 0.0;
            // v55.4 (реестр п.4): порог слияния слоёв 0.3 % объёма (карта Э6): тонкий
            // водный слой растворяем в УВ-жидкость (моли воды в жидкую фазу), слой исчезает
            if (nWiso > 1e-12 && vWiso < 0.003 * Math.Max(1e-9, obj.Volume))
            {
                double nLisoOld4 = nLiso;
                for (int i4 = 0; i4 < xlIso.Length && i4 < xwIso.Length; i4++)
                    xlIso[i4] = (xlIso[i4] * nLisoOld4 + xwIso[i4] * nWiso) / Math.Max(1e-12, nLisoOld4 + nWiso);
                nLiso += nWiso;
                nWiso = 0.0; vWiso = 0.0;
                // w50 (спринт 1, ревью F1): пересчёт молмассы/плотности ПОСЛЕ слияния — иначе
                // слитая вода учитывается молмассой и плотностью УВ (толуол: масса ×5,1,
                // объём ×5,9) — раздувание LiquidMass/LiquidLevel при «вода 0 %».
                if (nLiso > 1e-12)
                {
                    Mliq = MolarMassOf(xlIso);
                    rhoL = HydraulicEngine.CalculateLiquidDensity(xlIso, tCellIso);
                }
            }
            double vLiso = (Mliq > 1e-9 && rhoL > 1e-9) ? (nLiso * Mliq / rhoL) : 0.0;
            // ==== BUDcad 2.3-60 Блок 3.2 / 2.3-61 Блок C: ИНВАРИАНТ ВМЕСТИМОСТИ vL+vW ≤ V; избыток → Spill ====
            // Спилл ВКЛЮЧЁН (ПАКЕТ 61 Блок C): закон давления полного бака решён критерием подушки
            // (Блок B: p_nc>0.01 бар — упругость даёт только неконденсируемая часть; насыщенный пар —
            // изобарический буфер) — прежняя причина консервации снята: без подушки P=pCell (liquid-limit).
            const bool spillEnabled60 = true;
            double[] spillIso60 = new double[maxC]; double spillV60 = 0.0;
            double vLiqIso60 = vLiso + vWiso;
            if (spillEnabled60 && vLiqIso60 > obj.Volume && obj.Volume > 1e-9)
            {
                double dvI60 = vLiqIso60 - obj.Volume;
                double dvLI60 = Math.Min(dvI60, vLiso);
                double dvWI60 = Math.Max(0.0, dvI60 - dvLI60);
                double sLI60 = (rhoL > 1e-9 && Mliq > 1e-9) ? dvLI60 * rhoL / Mliq : 0.0;
                double sWI60 = (rhoWiso > 1e-9 && MWiso > 1e-9) ? dvWI60 * rhoWiso / MWiso : 0.0;
                for (int iSI60 = 0; iSI60 < maxC; iSI60++) spillIso60[iSI60] = xlIso[iSI60] * sLI60 + xwIso[iSI60] * sWI60;
                nLiso = Math.Max(0.0, nLiso - sLI60);
                nWiso = Math.Max(0.0, nWiso - sWI60);
                vLiso = Math.Max(0.0, vLiso - dvLI60);
                vWiso = Math.Max(0.0, vWiso - dvWI60);
                spillV60 = dvI60;
            }
            double levelNew = Math.Max(0.0, Math.Min(1.0, (vWiso + vLiso) / Math.Max(1e-9, obj.Volume)));
            // v55.5 (реестр п.5): ограничение скорости изменения уровня — не более 5 % высоты
            // за тик; при подшагах кламп делится на K (levelClampMax) — суммарно ≤5 %/тик
            double prevLevel5 = obj.LiquidLevel;
            levelNew = Math.Max(prevLevel5 - levelClampMax, Math.Min(prevLevel5 + levelClampMax, levelNew));
            // v55.8: тренд НЕ сбрасываем при неподвижном уровне — иначе финальный вызов после
            // подшагов затирал тренд подшага (TankFill/TankDrain: «тенденция не выставлена»)
            if (Math.Abs(levelNew - obj.LiquidLevel) > 1e-7)
                obj.LevelTrend = (levelNew - obj.LiquidLevel) > 1e-7 ? 1.0 : -1.0;
            obj.LiquidLevel = levelNew;
            // BUDcad 2.3-62 Блок 2: WaterLevel — ГЕОМЕТРИЧЕСКАЯ ПОВЕРХНОСТЬ жидкой воды (возврат
            // семантики до 61: vWiso/V, кап «вода не выше жидкости» — историческая форма 2.3-60).
            // Книга 61 (vWiso + liquid-worth пара подушки) была ТАВТОЛОГИЕЙ инварианта (а) T17:
            // WL·ρ·V == mW_жидкой+padWv верен ПО ПОСТРОЕНИЮ (vWiso = nWiso·M/ρ, worth = nWv·M/ρ —
            // отн. 1.4e-16, вакуумный эталон, тот же класс, что B1 после v173) и к тому же
            // публиковала «воду во всех фазах»: UI обязан показывать ПОВЕРХНОСТЬ жидкости, иначе
            // при кипении/конденсации уровень ведёт себя не как жидкость (книга стояла ВЫШЕ
            // LiquidLevel: замер A/B 62 — WL 0.03114 при L 0.03085). Пар подушки в WaterLevel
            // НЕ входит; его closure — инвариант (в) T17: mW_жидкой + padWv == Σприток_воды
            // (вода во всех фазах сохраняется против ledger). Инвариант (а) 2.3-62 — форма
            // пакета 62: WaterLevel·ρ_ж(T_яч)·V == WaterMass(все фазы) − padWv == масса жидкой
            // воды; A/B: на дереве 61 падала (lhs = mW+padWv ≠ mW, отн. 9.4e-3) — не вакуумная.
            obj.WaterLevel = Math.Max(0.0, Math.Min(levelNew, vWiso / Math.Max(1e-9, obj.Volume)));
            obj.LiquidMass = nLiso * Mliq;      // жидкие УВ
            obj.WaterMass = nWiso * MWiso;      // вода
            obj.VaporMass = nGiso * MolarMassOf(ygIso.Sum() > 1e-12 ? ygIso : xCellFallback);
            obj.VaporComposition = (nGiso > 1e-12 ? ygIso : ((flash != null && flash.Y != null) ? flash.Y : xCellFallback)).ToList();
            obj.LiquidComposition = (nLiso > 1e-12 ? xlIso : ((flash != null && flash.X != null) ? flash.X : xCellFallback)).ToList();
            if (nWiso > 1e-12) obj.WaterComposition = xwIso.ToList();
            else if (obj.WaterComposition != null && obj.WaterComposition.Count > 0) { obj.WaterComposition = null; obj.WaterMass = 0.0; } // v55.2 (ревью п.3/54): stale водная фаза при испарении — очистка
            // v2.3-п2 (единый хозяин давления): для слитого сосуда P подушки владеет СЕТЬ (pCell = P узла).
            // split публикует сетевое давление, а не pIso — иначе pIso→Psat становится засевом initP и
            // якорит узел (два хозяина через feedback засева: подушка рэтчетится к Psat, Qвых→0).
            // Инвентарь пара (nG) релаксирует, но P — гидравлическая величина сети. Колонна/статика — прежний pIso.
            // v2.3-п1.2 (п. H, мост Q2): ранее для слитого сосуда P подушки = давление решённого узла
            // (network-primary). Заменено в п2 на единый термодинамический закон (см. ниже): прежний
            // thermal-primary ломал VesselBetween A/B/D только потому, что pIso брался из релаксации
            // НАСЫЩЕННОГО пара (R30) без конвенционного инерта — подушка схлопывалась к Psat.
            // С n_вирт (консервативная величина, досеянная из GasPressure(0)) замыкание законно.
            bool mergedOwnerIso = settings.SimMode && (obj.Kind == ObjectKind.Tank || obj.Kind == ObjectKind.Separator) && obj.Nozzles != null && obj.Nozzles.Count >= 1;
            // v2.3-п2 Ш2+Ш3 (решение владельца, единый хозяин давления): для слитого узла P подушки —
            // ЕДИНОЕ термодинамическое давление границы газ/жидкость:
            //   P_pad = pIso(объявленные компоненты: сухой газ + насыщенный пар при Psat)
            //           + n_вирт·R·T/V_gas_eff.
            // n_вирт — конвенционный инерт (закрытая конвенция: 1.0 бар абс над водой при 25 °C =
            // инерт + пар, пар один даёт 0.032): досевается ОДИН раз из заданного GasPressure(0) и
            // далее меняется ТОЛЬКО транспортом по газовым концам (блок Ш3 в CapacityCells).
            // Для подушек из реальных сухих газов pIso уже покрывает заданное давление ⇒ n_вирт = 0,
            // двойного счёта нет и независимый баланс видит те же моли (п.3 «одно место истины»).
            // V_gas→0: тот же пол 1 % geometric (vEffIso), что и в pIso, — жёсткая гидравлика, а не
            // кламп давления. Числовой конверт 0.001..200 бар — общий для движка (v58.6.1).
            double pPadMerged23 = double.NaN;
            if (mergedOwnerIso && state != null)
            {
                double tk23 = Math.Max(50.0, tCellIso + 273.15);
                // ОБЪЁМ ГАЗА, а не vEffIso: тот же vG, что в цикле pIso (vFull − vW − vL с полом 1 %).
                // Иначе P_pad не зависит от уровня: подушка садится ровно на давление приёмника,
                // отток не растёт и жидкость не выносится (замер 18.12: P=0.9982 < 1.0, залипший уровень).
                // §8.5: при фактическом V_gas→0 (жидкость заняла геометрический объём) газовый
                // закон по n_inert/RT уже не является физическим пределом — переходим на
                // податливость жидкости. Давление подушки в этом пределе НЕ назначается газовым
                // клампом, а приходит из сети (pCell): именно сеть интегрирует C_liq = V_liq·κ.
                // Пол 1 % остаётся только для газового режима (как в цикле pIso); ниже него
                // объём газа не выдумываем, иначе масса жидкости может накапливаться сверх
                // геометрии при почти постоянном P (S1 M0: 105,04 % при L=1).
                double vGasFree23 = vEffIso - vLiso - vWiso;
                double vGas23 = 0.0; // v58.9.150 (D1): фактический V_gas (EOS), публикуемый в состояние
                // BUDcad 2.3-61 Блок B (закон давления полного бака, решение архитектора ПАКЕТ 61 §2):
                // подушка существует только при значимом неконденсируемом вкладе p_nc>0.01 бар;
                // насыщенный пар — изобарический буфер объёма, не упругая подушка; при n_nc≈0
                // давление ведёт сеть по податливости жидкости (З5/З7), компрессия не применяется.
                // p_nc = n_nc·8.314·T/(V_gas·100); p_nc_min = 10·MinPressureBar. Замеры: ZDiag_pad
                // n_nc=1.6e-7 кмоль, V_gas=0.0042 м³, T=298 К → p_nc=9.4e-4 бар < 0.01 → подушки НЕТ
                // → P=pCell (пила исчезает БЕЗ досева инерта); E15 после спилла — инерт вытеснен,
                // коллапса 2.3→0.001 НЕТ. Условие «жидкость заполняет сосуд» — по ЖИДКОСТИ, без
                // вычитания пара: vL+vW ≥ vEff−ε (ε=1e-9 — шумовой допуск, замер 2.3-60);
                // пар-щель (vGasFree>0 при n_nc≈0) — не подушка: газовая ветка с одним паром
                // коллапсирует/разгоняет P (2.3-60: E15 2.3→0.001, кламп 200 на vGas-поле).
                bool cushion61 = false;
                if (vGasFree23 > 1e-12)
                    cushion61 = NonCondensableMoles61(N, maxC, state, obj.Id) * 8.314 * tk23 / (vGasFree23 * 100.0)
                                > 10.0 * Math.Max(1e-9, settings.MinPressureBar);
                if (!(vGasFree23 > 0.0) || vLiso + vWiso >= vEffIso - 1e-9 || !cushion61)
                {
                    pPadMerged23 = pCell; // liquid-limit: P — от сети; подушки нет (p_nc ≤ 0.01 бар) либо жидкость заполняет сосуд
                    if (!state.PadInertMoles.ContainsKey(obj.Id)) state.PadInertMoles[obj.Id] = 0.0;
                    // Блок B-буфер: пар-щель БЕЗ подушки — изобарический буфер ОБЪЁМА (архитектор §2:
                    // «насыщенный пар — изобарический буфер объёма»): свободный объём публикуется как
                    // V_gas (C = V_gas/P + C_liq) — буфер поглощает приток при ~Psat, наполнение
                    // продолжается (эталон V2: наполнение — SE=false). Жёсткость C_liq («C = V_liq·κ_ж»)
                    // — только для ПОЛНОГО бака (жидкость заполняет сосуд, vGasFree ≤ 0): vGas23 = 0.
                    vGas23 = Math.Max(0.0, vGasFree23);
                }
                else
                {
                    // V_gas — свободная переменная (§4.6): при сжатии подушки (PadCompressedV,
                    // R29-2/Э16) реальный V_gas падает ниже прежнего численного пола 1 %. Пол
                    // оставляем только как защиту деления 1e-12; иначе кламп «стирает» сжатие
                    // (R38_E16: P 6.37 → 2.68 → 0.57 при PadCompressedV=0.01).
                    vGas23 = Math.Max(1e-12 * Math.Max(1e-9, vEffIso), vGasFree23); // v58.9.150 (D1): hoisted
                    if (!state.PadInertMoles.TryGetValue(obj.Id, out var nVir23))
                    {
                        double pSet23 = Math.Max(0.001, obj.GasPressure);
                        nVir23 = Math.Max(0.0, (pSet23 - pIso) * 100.0 * vGas23 / (8.314 * tk23)); // бар·м³·100/(R·T) → кмоль
                        state.PadInertMoles[obj.Id] = nVir23;
                    }
                    pPadMerged23 = pIso + Math.Max(0.0, nVir23) * 8.314 * tk23 / (vGas23 * 100.0);
                }

                // v58.9.150 (D1): публикация фактического V_gas (EOS) в состояние — единый источник
                // для податливости (CapacityTotalM3PerBar(o, state)) и компрессии подушки (К3).
                // В liquid-limit публикуется 0: сжимать нечего, давление ведёт сеть (З5/З7).
                // BUDcad 2.3-62 Блок 3.1 (З5′ — закон полного бака, дословно): при p_nc ≤ 0.01 бар
                // подушки нет; P ведёт сеть; свободный объём — изобарический буфер объёма,
                // C = V_free/P + C_liq; компрессия w13 на буфер не действует (гейт по p_nc).
                // Семантика PadVGasM3 (2.3-62 Блок 3.3): СВОБОДНЫЙ ОБЪЁМ/БУФЕР (было до 61 —
                // «объём подушки, 0 если нет»; стало — «свободный объём/буфер»: пар-щель без
                // инерта публикуется как V_free, податливость — буферная, читатели —
                // CapacityTotalM3PerBar(податливость), CAPDISP(диагностика), w13-компрессия
                // с гейтом noCushion61 — все три согласованы с новой семантикой).
                if (state != null) state.PadVGasM3[obj.Id] = Math.Max(0.0, vGas23);
            }
            obj.GasPressure = mergedOwnerIso
                ? Math.Max(0.001, Math.Min(200.0, (!double.IsNaN(pPadMerged23) && !double.IsInfinity(pPadMerged23) && pPadMerged23 > 0.0) ? pPadMerged23 : pCell))
                : Math.Max(0.001, Math.Min(200.0, pIso)); // v58.6.1: пол 0.001 (MinPressureBar)
            // R35-а (этап 3): фазный инвентарь — дубль в состояние (те же единицы, что N).
            // Публикация в объектные поля остаётся вью для UI; истина для сети — state.
            if (state != null)
            {
                if (!mergedOwnerIso) state.PadVGasM3.Remove(obj.Id); // v58.9.153 (К3): неслитому объекту не остаётся запись V_gas от прошлых тиков
                state.PhaseLiquidMoles[obj.Id] = nLiso;
                state.PhaseWaterMoles[obj.Id] = nWiso;
                state.PhaseVaporMoles[obj.Id] = nGiso;
                state.PhaseLiquidComposition[obj.Id] = (nLiso > 1e-12 ? (double[])xlIso.Clone() : ((flash != null && flash.X != null) ? (double[])flash.X.Clone() : (xCellFallback != null ? (double[])xCellFallback.Clone() : new double[maxC])));
                state.PhaseVaporComposition[obj.Id] = (nGiso > 1e-12 ? (double[])ygIso.Clone() : ((flash != null && flash.Y != null) ? (double[])flash.Y.Clone() : (xCellFallback != null ? (double[])xCellFallback.Clone() : new double[maxC])));
                state.PhasePressure[obj.Id] = obj.GasPressure;
            }
            // Моле N[i] НЕ перезаписываются сплитом (N[i] = N_L_i + N_G_i + Spill_i, B2) — спилл из N
            // вычитает ВЫЗЫВАЮЩИЙ (Блок 3.2: «в N не остаётся»), здесь только публикация фаз ПОСЛЕ спилла.
            // v47-опора (GasRefP/GasRefV) сохраняется в состоянии для совместимости сериализации.
            return new SplitResult60
            {
                XL = xlIso, YG = ygIso, XW = xwIso,
                nL = nLiso, nG = nGiso, nW = nWiso,
                vL = vLiso, vW = vWiso, vG = Math.Max(0.0, vEffIso - vLiso - vWiso),
                pPad = obj.GasPressure, pIso = pIso, HasGas = gasIso,
                Spill = spillIso60, SpillV = spillV60
            };
        }

        /// <summary>
        /// v55.9 (реестр п.3, карта Э3): смешивание содержания мини-инвентаря штюцера с потоком.
        /// CSTR по объёму: новый состав = (V_nz·x_старый + V_потока·x_поток)/(V_nz + V_поток).
        /// vFlow ≫ vNz — штюцер промывается потоком (≈ xFill); vFlow ≪ vNz — штюцер держит
        /// старое содержание (≈ xOld); vFlow = vNz — пополам. Публичен для эталона.
        /// </summary>
        public static double[] NozzleSmoothMix(double[] xOld, double[] xFill, double vNz, double vFlow)
        {
            if (xOld == null || xOld.Length == 0) return xFill;
            if (xFill == null || xFill.Length == 0) return xOld;
            int n = Math.Min(xOld.Length, xFill.Length);
            var r9 = new double[n];
            double denom = Math.Max(1e-12, vNz + vFlow);
            for (int i = 0; i < n; i++) r9[i] = (vNz * xOld[i] + vFlow * xFill[i]) / denom;
            return r9;
        }

        /// <summary>v58.9.170 (вердикт 04:35 п.2): кламп сглаженного оттока до отдачи ячейки ПО КОМПОНЕНТАМ.
        /// Буфер штуцера — фильтр состава, не отдельный запас: моли компонента i в оттоке за тик
        /// (qOut·ρ·x_i/M_avg) не превышают отдачу ячейки give_i (кмоль/с, после гашений б-врат).
        /// Общий множитель на оба потока не применяется — урезается только СОСТАВ оттока, перенормировка долей.
        /// Без словаря (ячейка без CapacityCells в тике) — кламп не применяется (fail-open).</summary>
        private static void ClampStreamToCellGive(double[] xStream, double qOut, double eDens, int objId)
        {
            if (xStream == null || qOut <= 1e-12 || eDens <= 1e-9) return;
            double[] give;
            if (!s_cellGiveMol.TryGetValue(objId, out give) || give == null) return;
            double mSum70 = 0.0;
            for (int i70 = 0; i70 < xStream.Length; i70++) mSum70 += xStream[i70] * ((i70 < ComponentLibrary.Items.Count) ? ComponentLibrary.Items[i70].MolarMass : 0.0);
            if (mSum70 <= 1e-12) return;
            for (int i70 = 0; i70 < xStream.Length; i70++)
            {
                double xMax70 = give[i70] * mSum70 / (eDens * qOut * Math.Max(1e-15, xStream[i70])); // кмоль/с_комп = qOut·ρ·x/M_avg ≤ give → x ≤ give·M_avg/(ρ·qOut)
                if (xMax70 < 1.0) xStream[i70] *= Math.Max(0.0, xMax70);
            }
            double sC70 = 0.0; for (int i70 = 0; i70 < xStream.Length; i70++) sC70 += xStream[i70];
            if (sC70 > 1e-12) for (int i70 = 0; i70 < xStream.Length; i70++) xStream[i70] /= sC70;
        }

        /// <summary>v55.9 (п.3): объём мини-инвентаря штюцера — π/4·D²·0.5 м, минимум 5 л.</summary>
        private static double NozzleMiniVolume(Nozzle nz)
        {
            double d = (nz != null && nz.Diameter > 0.001) ? nz.Diameter : 0.1;
            return Math.Max(0.005, Math.PI / 4.0 * d * d * 0.5);
        }

        /// <summary>
        /// v58.9.0: единый источник фазовых долей штуцера (было дублирование в 2 местах).
        /// halfBand — полуширина зоны перехода, м; smooth — форма перехода.
        /// Возврат: доля сечения «вода» и «жидкость (вода+УВ)»; газ = 1 − wHc.
        /// </summary>
        public static (double wW, double wHc) NozzlePhaseShares(
            double hWater, double hLiq, double zNozzle, double halfBand, bool smooth, double nozzleDiameter = 0.0)
        {
            // v58.9.1: halfBand ≤ 0 — полуширина окна по диаметру штуцера (0.5·D)
            if (halfBand <= 0.0)
            {
                // v58.9.3: защита от вырожденных D — пол 1 см, потолок 10 см,
                // D не задан → 0.10 м. Окно НЕ входит в якобиан (вызов после решателя).
                double dEff = (nozzleDiameter > 1e-6) ? nozzleDiameter : 0.10;
                halfBand = Math.Max(0.01, Math.Min(0.10, 0.5 * dEff));
            }
            double band = Math.Max(1e-9, halfBand); // v58.9.0: защита от деления на 0
            double wW, wHc;
            if (smooth)
            {
                // v58.9.0: плавный переход tanh (пока не используется)
                wW = 0.5 * (1.0 + Math.Tanh((hWater - zNozzle) / (band / 2.0)));
                wHc = 0.5 * (1.0 + Math.Tanh((hLiq - zNozzle) / (band / 2.0)));
            }
            else
            {
                // v58.9.0: линейная зона перехода 2·halfBand (тождественно прежней формуле v51)
                wW = Math.Max(0.0, Math.Min(1.0, (hWater - zNozzle + band) / (2.0 * band)));
                wHc = Math.Max(0.0, Math.Min(1.0, (hLiq - zNozzle + band) / (2.0 * band)));
            }
            if (wW > wHc) wW = wHc; // v58.9.0: вода не выше общей жидкости
            return (wW, wHc);
        }

        /// <summary>
        /// v55.9 (реестр п.3, карта Э3): применение мини-инвентаря штюцеров Tank/Sep.
        /// Заполнение входящим: содержание штюцера смешивается с притоком (по объёму за тик).
        /// Опорожнение в сеть: поток ИЗ штюцера = смесь содержания и фазного состава
        /// (phase51, по погружённости) с τ = V_nz/V_out — сглаживает переключение фаз.
        /// Узлы записываются ПОСЛЕ ApplyPhaseComposition51 (мини-инвентарь — верхний слой).
        /// </summary>
        private static void ApplyNozzleMiniInventories(
            HydraulicResult res, List<List<int>> adjacency, HydraulicSettings settings,
            Dictionary<int, SceneObject> byId, SimulationState state)
        {
            if (settings == null || state == null || !settings.SimMode || !settings.NozzleMiniInventory) return;
            double dt9 = Math.Max(0.01, settings.TimeStepSeconds);
            var keyIndex9 = new Dictionary<string, int>(res.Nodes.Count, StringComparer.Ordinal);
            for (int i = 0; i < res.Nodes.Count; i++) keyIndex9[res.Nodes[i].Key] = i;
            for (int u = 0; u < res.Nodes.Count; u++)
            {
                var hn = res.Nodes[u];
                if (hn.Isolated || hn.IsVesselPad) continue; // v2.3-п1.2: слитой узел — мини-инвентарь по штуцерам ниже
                if (!byId.TryGetValue(hn.ObjId, out var obj) || !obj.IsPhaseSeparator) continue;
                double qIn9 = 0, qOut9 = 0;
                double qOutDens9 = 0.0; // v58.9.170: плотность ребра оттока — для клампа сглаженного состава
                double[] xIn9 = null;
                foreach (var ei in adjacency[u])
                {
                    var e = res.Edges[ei];
                    double q = e.Q;
                    if (e.NodeBKey == hn.Key)
                    {
                        if (q > MinFlow)
                        {
                            qIn9 += q;
                            if (xIn9 == null)
                            {
                                if (e.InventoryUpdated && e.MoleFractions != null) xIn9 = e.MoleFractions;
                                else
                                {
                                    int src9 = (e.IndexA >= 0) ? e.IndexA : keyIndex9[e.NodeAKey];
                                    xIn9 = (src9 >= 0) ? res.Nodes[src9].MoleFractions : null;
                                }
                            }
                        }
                        else if (q < -MinFlow) { qOut9 += -q; if (qOutDens9 <= 1e-9) qOutDens9 = e.Density; } // v58.9.170
                    }
                    else if (e.NodeAKey == hn.Key)
                    {
                        if (q > MinFlow) { qOut9 += q; if (qOutDens9 <= 1e-9) qOutDens9 = e.Density; } // v58.9.170
                        else if (q < -MinFlow)
                        {
                            qIn9 += -q;
                            if (xIn9 == null)
                            {
                                if (e.InventoryUpdated && e.MoleFractions != null) xIn9 = e.MoleFractions;
                                else
                                {
                                    int src9 = (e.IndexB >= 0) ? e.IndexB : keyIndex9[e.NodeBKey];
                                    xIn9 = (src9 >= 0) ? res.Nodes[src9].MoleFractions : null;
                                }
                            }
                        }
                    }
                }
                if (qIn9 <= MinFlow && qOut9 <= MinFlow) continue;
                var nz9 = obj.Nozzles != null ? obj.Nozzles.FirstOrDefault(nz => nz != null && nz.Id == hn.NozzleId) : null;
                double vNz9 = NozzleMiniVolume(nz9);
                string key9 = hn.ObjId + ":" + hn.NozzleId;
                double[] xOld9;
                state.NozzleInventories.TryGetValue(key9, out xOld9);
                double[] xPhase9 = hn.MoleFractions; // источник заполнения: фазный состав/ячейка
                if (xOld9 == null)
                {
                    // v55.10 (реестр п.7): первое появление инвентаря — содержание из СОСТАВА ЯЧЕЙКИ
                    // (штюцер заполнен содержимым сосуда). Инициализация из фазного состава текущего
                    // тика «стирала» лаг сглаживания на первом тике пересечения уровня со штюцером.
                    state.CellCompositions.TryGetValue(obj.Id, out var cellC9);
                    // v58.9.40: содержимое штуцера при первом появлении — по ФАЗЕ, в которой он стоит.
                    // Погружённый заполнен содержимым сосуда (лаг v55.10 сохранён, проверяет V559).
                    // Штуцер в газовой зоне заполнен газом: иначе мольный рычаг воды (~1350x)
                    // занижает N2 до 0.08 вместо 0.968 (замер V53 Nozzle_Phase_By_Height_Elevated).
                    bool nzInGas9 = nz9 != null && nz9.HeightFrac > obj.LiquidLevel;
                    xOld9 = (!nzInGas9 && cellC9 != null && cellC9.Sum() > 1e-9) ? (double[])cellC9.Clone()
                          : ((xPhase9 != null) ? (double[])xPhase9.Clone() : null);
                }
                if (xIn9 != null && qIn9 > 0 && xOld9 != null)
                    xOld9 = NozzleSmoothMix(xOld9, NormalizeTo(xIn9, xOld9.Length) ?? xIn9, vNz9, qIn9 * dt9);
                if (qOut9 > 0 && xOld9 != null && xPhase9 != null)
                {
                    var xStream9 = NozzleSmoothMix(xOld9, NormalizeTo(xPhase9, xOld9.Length) ?? xPhase9, vNz9, qOut9 * dt9);
                    double s9 = xStream9.Sum();
                    if (s9 > 1e-12)
                    {
                        for (int i = 0; i < xStream9.Length; i++) xStream9[i] /= s9;
                        ClampStreamToCellGive(xStream9, qOut9, qOutDens9, obj.Id); // v58.9.170: кламп оттока до отдачи ячейки по компонентам
                        hn.MoleFractions = (double[])xStream9.Clone();
                        xOld9 = xStream9;
                    }
                }
                if (xOld9 != null)
                {
                    double s9 = xOld9.Sum();
                    if (s9 > 1e-12)
                    {
                        for (int i = 0; i < xOld9.Length; i++) xOld9[i] /= s9;
                        state.NozzleInventories[key9] = xOld9;
                    }
                }
            }
            // v2.3-п1.2 (Р-1): мини-инвентарь слитых сосудов — ПО ШТУЦЕРАМ, ключ объект:штуцер.
            // Обновляет только состояние; фаза на нетрассированные рёбра — ПОСЛЕ копирующего цикла.
            foreach (var objM in byId.Values)
            {
                if (objM == null || !(objM.Kind == ObjectKind.Tank || objM.Kind == ObjectKind.Separator) || objM.Nozzles == null) continue;
                bool hasPadM = false;
                for (int i = 0; i < res.Nodes.Count; i++) if (res.Nodes[i].ObjId == objM.Id && res.Nodes[i].IsVesselPad) { hasPadM = true; break; }
                if (!hasPadM) continue;
                foreach (var nzM in objM.Nozzles)
                {
                    if (nzM == null) continue;
                    double qInM = 0, qOutM = 0; double[] xInM = null;
                    double qOutDensM = 0.0; // v58.9.170
                        var outEdgesM = new System.Collections.Generic.List<int>(); // v58.9.153 (К8)
                    for (int eiM = 0; eiM < res.Edges.Count; eiM++) // v58.9.173 (В1): индексный цикл — IndexOf внутри давал O(E²)
                    {
                        var eM = res.Edges[eiM];
                        bool aPad = eM.IndexA >= 0 && res.Nodes[eM.IndexA].IsVesselPad && res.Nodes[eM.IndexA].ObjId == objM.Id && eM.NozzleIdA == nzM.Id;
                        bool bPad = eM.IndexB >= 0 && res.Nodes[eM.IndexB].IsVesselPad && res.Nodes[eM.IndexB].ObjId == objM.Id && eM.NozzleIdB == nzM.Id;
                        if (!aPad && !bPad) continue;
                        double q = eM.Q;
                        if ((bPad && q > MinFlow) || (aPad && q < -MinFlow))
                        {
                            qInM += Math.Abs(q);
                            if (xInM == null)
                            {
                                if (eM.InventoryUpdated && eM.MoleFractions != null) xInM = eM.MoleFractions;
                                else { int srcM = aPad ? eM.IndexB : eM.IndexA; xInM = (srcM >= 0) ? res.Nodes[srcM].MoleFractions : null; }
                            }
                        }
                        else if ((aPad && q > MinFlow) || (bPad && q < -MinFlow)) { qOutM += Math.Abs(q); if (qOutDensM <= 1e-9) qOutDensM = eM.Density; outEdgesM.Add(eiM); } // v58.9.153 (К8) + v58.9.170 + v58.9.173 (В1): индекс уже известен
                    }
                    if (qInM <= MinFlow && qOutM <= MinFlow) continue;
                    double vNzM = NozzleMiniVolume(nzM);
                    string keyM = objM.Id + ":" + nzM.Id;
                    state.NozzleInventories.TryGetValue(keyM, out var xOldM);
                    double[] xPhaseM = PhaseCompositionForNozzle(objM, nzM.Id, settings);
                    if (xOldM == null)
                    {
                        state.CellCompositions.TryGetValue(objM.Id, out var cellCM);
                        bool nzInGasM = nzM.HeightFrac > objM.LiquidLevel;
                        xOldM = (!nzInGasM && cellCM != null && cellCM.Sum() > 1e-9) ? (double[])cellCM.Clone() : ((xPhaseM != null) ? (double[])xPhaseM.Clone() : null);
                    }
                    if (xInM != null && qInM > 0 && xOldM != null)
                        xOldM = NozzleSmoothMix(xOldM, NormalizeTo(xInM, xOldM.Length) ?? xInM, vNzM, qInM * dt9);
                    if (qOutM > 0 && xOldM != null && xPhaseM != null)
                    {
                        var xStreamM = NozzleSmoothMix(xOldM, NormalizeTo(xPhaseM, xOldM.Length) ?? xPhaseM, vNzM, qOutM * dt9);
                        double sM = xStreamM.Sum();
                        if (sM > 1e-12) { for (int i = 0; i < xStreamM.Length; i++) xStreamM[i] /= sM; ClampStreamToCellGive(xStreamM, qOutM, qOutDensM, objM.Id); xOldM = xStreamM; } // v58.9.170
                    }
                    if (xOldM != null)
                    {
                        double sM = xOldM.Sum();
                        if (sM > 1e-12) { for (int i = 0; i < xOldM.Length; i++) xOldM[i] /= sM; state.NozzleInventories[keyM] = xOldM; }
                    }
                    if (qOutM > 0 && xOldM != null) foreach (var eiM8 in outEdgesM) _mergedNozzleEdgeX[eiM8] = (double[])xOldM.Clone(); // v58.9.153 (К8): публикуем сглаженный состав
                }
            }
        }

        /// <summary>v27: протолкнуть состав узла в ячейки исходящих труб (вытеснение). Только SimMode+PipeInventory.</summary>
        private static void AdvectOutgoing(HydraulicResult res, int u, List<List<int>> adjacency,
            HydraulicSettings settings, SimulationState state, double[] xOverride = null, Func<int, double[]> phaseByEdge = null) // v2.3-п1.2: фаза по штуцеру конца (слитой узел)
        {
            if (state == null || !settings.SimMode || !settings.PipeInventory) return;
            var hu = res.Nodes[u];
            if (hu.MoleFractions == null) return;
            var src73 = (xOverride != null && xOverride.Sum() > 1e-9) ? xOverride : hu.MoleFractions; // v73 (п.15)
            double dt = Math.Max(0.01, settings.TimeStepSeconds);
            foreach (var ei in adjacency[u])
            {
                var e = res.Edges[ei];
                if (e.InventoryUpdated) continue;
                if (e.PipeVolume <= 1e-9) continue;
                if (Math.Abs(e.Q) <= MinFlow) continue;
                bool forward = e.Q > 0;
                int upIdx = forward ? e.IndexA : e.IndexB;
                if (upIdx != u) continue; // не исходящее
                double[] srcEdge73 = phaseByEdge != null ? (phaseByEdge(ei) ?? src73) : src73; // v2.3-п1.2: фаза по штуцеру конца (Р-1)
                double tUp73 = hu.Temperature;
                double pUp73 = (hu != null && hu.Pressure > 0) ? hu.Pressure : 1.0; // Ш2′a ИСПРАВЛЕНО 00:5x 20.12: HydraulicNode.Pressure уже в БАРАХ — /1e5 обнулял давление → fallback 1.0 бар → вода уходила в пар 0.749
                // v58.9.157 (Ш2′a, решение архитектора 00:0x 20.12): ρ потока на входе = f(X,T,P) —
                // ОДИН источник с составом. Раньше rhoUp = e.Density (ρ от R/head, апстрим-источник),
                // а состав — фактический апстрим: пара «Rho=997 при XW=0.0229» — обе рассинхронизации из одного корня.
                double rhoUp73 = HydraulicEngine.CalculateDensity(srcEdge73, tUp73, pUp73, settings != null && settings.UsePR);
                AdvectPipe(res, e, srcEdge73, rhoUp73, tUp73, dt, state, settings, pUp73); // v73 (п.15): фазный состав при опции; R35-а: ρ/T апстрима
                e.InventoryUpdated = true;
            }
        }

        /// <summary>v27: донор-схема переноса состава по ячейкам трубы за один тик.
        /// v72 (реестр п.28): при settings.MusclAdvection — MUSCL/Lax-Wendroff со
        /// Sweby-ограничителем φ(r)=max(0,min(2r,1)), r = Δ_up/Δ_dn; форма:
        /// y' = y − α·Δ_up − ½α(1−α)·(φ_i·Δ_dn − φ_{i−1}·Δ_up); // R34 (2.11): знак исправлен (φ=1 → Lax-Wendroff)
        /// φ=0 → донор-схема (прежняя), φ=1 → чистый Lax-Wendroff (2-й порядок).
        /// Граничные условия: за краем трубы — нулевой градиент (Δ_dn=0 → φ=0, upwind).
        /// ПАКЕТ 65, Блок 3.1 (САНКЦИЯ ДАНА): член остывания UA-трубы. ЗАКОН:
        ///   T(L) = T_amb + (T_in − T_amb)·exp(−UA/(ṁ·cp)), UA = HeatLossCoeff·A,
        ///   A_трубы = π·d·L (НЕ 4.84·V^(2/3) — то аппарат, ApplyHeatLoss).
        /// По ячейкам: A_cell = π·d·ΔL = 4·V_cell/d; материал, ПЕРЕХОДЯЩИЙ из prev в cur,
        /// остывает фактором exp(−UA_cell/(ṁ·cp)): T_прибывший = T_amb + (T_prev − T_amb)·f.
        /// Стационар = ТОЧНЫЙ профиль: T_cur = T_amb + (T_prev−T_amb)·f (K переходов →
        /// экспонента UA_трубы/(ṁ·cp)). Гейт: HeatLossCoeff > 0 и ṁ > 0; Q≈0 — адвекции
        /// нет вообще (вызов не доходит: |Q| ≤ MinFlow) — содержимое не обновляется,
        /// явный пропуск (существующее поведение нулевого расхода). HLC=0 — ветка не
        /// заходит: поведение бит-в-бит прежнее. D8 (остывание сосуда) НЕ переоткрыт;
        /// UA объектов не тронут (запрет 3.3).</summary>
        private static void AdvectPipe(HydraulicResult res, HydraulicEdge e, double[] xIn, double rhoIn, double tIn, double dt,
            SimulationState state, HydraulicSettings settings = null, double pBar = 1.0) // v58.9.157 (Ш2′a): pBar — давление апстрим-конца
        {
            int maxC = ComponentLibrary.MaxComponents;
            double dV = Math.Abs(e.Q) * dt;
            if (!state.PipeInventories.TryGetValue(e.ConnId, out var pinv) || pinv == null
                || pinv.X == null || pinv.Cells < 2
                || Math.Abs(pinv.TotalVolume - e.PipeVolume) > 0.2 * Math.Max(1e-9, e.PipeVolume))
            {
                // Новая труба (или изменился объём): заполняем ячейки входным составом
                int K0 = (int)Math.Round(e.PipeVolume / Math.Max(dV * 3.0, 1e-9));
                // v46 (B1 ревью): раньше 16 ячеек (α≈1/3) — численная диффузия размывала фронт
            // смены состава на ~полтрубы за 100 шагов. 64 ячейки (α≈1/16) — диффузия в ~4 раза меньше.
            K0 = Math.Max(2, Math.Min(64, K0));
                pinv = new PipeInventory { Cells = K0, TotalVolume = e.PipeVolume, CellVolume = e.PipeVolume / K0, X = new double[K0][], Rho = new double[K0], Temp = new double[K0] };
                for (int i = 0; i < K0; i++) { pinv.X[i] = (double[])xIn.Clone(); pinv.Rho[i] = HydraulicEngine.CalculateDensity(xIn, tIn, pBar, settings != null && settings.UsePR); pinv.Temp[i] = tIn; } // v58.9.157 (Ш2′a)
                state.PipeInventories[e.ConnId] = pinv;
            }
            int K = pinv.Cells;
            // ПАКЕТ 65 Блок 3.1: подготовка члена остывания (гейт: HLC > 0 и ṁ > 0)
            double hlc65 = e.HeatLossCoeff;
            bool uaOn65 = hlc65 > 0.0 && Math.Abs(e.Q) > MinFlow;
            double tAmb65 = settings != null ? settings.AmbientTemperature : 20.0;
            double mDot65 = uaOn65 ? Math.Abs(e.Q) * Math.Max(1e-9, rhoIn) : 0.0; // ṁ через трубу (кг/с, единый на всех ячейках)
            double uaCell65 = 0.0;
            if (uaOn65)
            {
                // UA ячейки = HLC·π·d·ΔL; ΔL = V_cell/(π·d²/4) → UA_cell = HLC·4·V_cell/d
                uaCell65 = hlc65 * 4.0 * pinv.CellVolume / Math.Max(1e-6, e.Diameter);
            }
            // w50 (спринт 1, ревью §3.1, звено A): CFL — ПОДШАГИ вместо зажатия α к 1.
            // Раньше один донор-шаг сдвигал профиль ровно на 1 ячейку за тик: фронт состава
            // шёл со скоростью V/K за тик НЕЗАВИСИМО от расхода (64 с «чужого» состава
            // при dt = 1 с и K = 64). Теперь: |Q|·dt ≥ V_трубы — полная замена состава;
            // иначе nSub = ceil(dV/V_cell) подшагов с α = dV/(nSub·V_cell) ≤ 1 (предел K).
            double dVraw50 = dV;
            bool fwd = e.Q > 0;
            if (dVraw50 >= pinv.TotalVolume)
            {
                // Полная промывка за тик: вся труба — состав входа (по CFL это корректно)
                for (int c50 = 0; c50 < K; c50++)
                {
                    pinv.X[c50] = (double[])xIn.Clone();
                    pinv.Rho[c50] = HydraulicEngine.CalculateDensity(xIn, tIn, pBar, settings != null && settings.UsePR);
                    // ПАКЕТ 65 Блок 3.1: полная промывка — материал пересекает (индекс+1) ячеек
                    // от входа → профиль остывания по длине: T_j = T_amb + (T_in−T_amb)·f^(j+1)
                    pinv.Temp[c50] = tIn;
                    if (uaOn65)
                    {
                        int j50 = fwd ? c50 : K - 1 - c50; // число пересечённых ячеек от входа
                        double cpFlush65 = Math.Max(0.1, CpMassOf(xIn, tIn)) * 1000.0;
                        double fFlush65 = Math.Exp(-uaCell65 / (mDot65 * cpFlush65));
                        pinv.Temp[c50] = tAmb65 + (tIn - tAmb65) * Math.Pow(fFlush65, j50 + 1);
                    }
                }
                int outCell50 = fwd ? K - 1 : 0;
                e.MoleFractions = (double[])pinv.X[outCell50].Clone();
                if (!e.PhaseRhoSet53) e.Density = pinv.Rho[outCell50]; // v58.9.162 (п.5): не перетирать фазно-взвешенную ρ сети
                return;
            }
            int nSub50 = (int)Math.Ceiling(dVraw50 / Math.Max(1e-12, pinv.CellVolume));
            if (nSub50 > K) nSub50 = K; // предохранитель: не более K подшагов (α ≥ 1/K)
            double alpha = dVraw50 / (nSub50 * Math.Max(1e-12, pinv.CellVolume));
            bool muscl72 = settings != null && settings.MusclAdvection;
            for (int sub50 = 0; sub50 < nSub50; sub50++)
            {
                var nx = new double[K][];
                var nr35 = new double[K];
                var nt35 = new double[K];
                for (int c = 0; c < K; c++)
                {
                    int cur = fwd ? c : K - 1 - c;
                    int prev = fwd ? cur - 1 : cur + 1;
                    int next = fwd ? cur + 1 : cur - 1;
                    var xCur = pinv.X[cur];
                    var xPrev = (prev < 0 || prev >= K) ? xIn : pinv.X[prev];
                    var row = new double[maxC];
                    for (int i = 0; i < maxC; i++)
                    {
                        if (!muscl72)
                        {
                            row[i] = (1.0 - alpha) * xCur[i] + alpha * xPrev[i];
                            continue;
                        }
                        // v72 (реестр п.28): TVD-схема 2-го порядка со Sweby-ограничителем
                        double dUp72 = xCur[i] - xPrev[i];
                        double xN72 = (next < 0 || next >= K) ? xCur[i] : pinv.X[next][i];
                        double dDn72 = xN72 - xCur[i];
                        double r72 = (Math.Abs(dDn72) > 1e-14)
                            ? dUp72 / dDn72
                            : (Math.Abs(dUp72) < 1e-14 ? 1.0 : 0.0);
                        if (r72 < 0) r72 = 0;
                        double phi72 = Math.Min(2.0 * r72, 1.0); // Sweby β=1
                        // Δ_up/Δ_dn для ПОСЛЕДНЕЙ ячейки (грань входа): φ по Δ_up = xIn → x_cur
                        double phiPrev72 = phi72; // однородный ограничитель (упрощение; TVD сохранён)
                        row[i] = xCur[i] - alpha * dUp72 - 0.5 * alpha * (1.0 - alpha) * (phi72 * dDn72 - phiPrev72 * dUp72); // R34 (2.11, ревью): минус — при φ=1 это даёт Lax-Wendroff
                        if (row[i] < 0.0) row[i] = 0.0;
                        if (row[i] > 1.0) row[i] = 1.0;
                    }
                    if (muscl72)
                    {
                        double sumRow72 = 0; foreach (double v in row) sumRow72 += v;
                        if (sumRow72 > 1e-12)
                            for (int i72 = 0; i72 < maxC; i72++) row[i72] /= sumRow72;
                    }
                    nx[cur] = row;
                    // R35-а: T — донор-схема (первый порядок; MUSCL для скаляра не требуется).
                    // v58.9.157 (Ш2′a): ρ ячейки = f(X[c],T[c],P) — ОДИН источник с составом,
                    // инвариант Rho==f(X,T,P) на всех ячейках/тиках; донорить ρ отдельным потоком запрещено.
                    double tCur35 = pinv.Temp[cur];
                    double tPrev35 = (prev < 0 || prev >= K) ? tIn : pinv.Temp[prev];
                    // ПАКЕТ 65 Блок 3.1: остывание ПЕРЕХОДЯЩЕГО материала (гейт uaOn65):
                    // T_прибывший = T_amb + (T_prev − T_amb)·exp(−UA_cell/(ṁ·cp));
                    // стационар = ТОЧНЫЙ профиль T(L) = T_amb + (T_in−T_amb)·exp(−UA_трубы/(ṁ·cp));
                    // cp — та же библиотека, что во всех тепловых расчётах движка (CpMassOf ← HeatCapacityMass).
                    if (uaOn65)
                    {
                        double cpCell65 = Math.Max(0.1, CpMassOf(row, tPrev35)) * 1000.0; // Дж/(кг·К)
                        tPrev35 = tAmb65 + (tPrev35 - tAmb65) * Math.Exp(-uaCell65 / (mDot65 * cpCell65));
                    }
                    nt35[cur] = (1.0 - alpha) * tCur35 + alpha * tPrev35;
                    nr35[cur] = HydraulicEngine.CalculateDensity(row, nt35[cur], pBar, settings != null && settings.UsePR);
                }
                pinv.X = nx;
                pinv.Rho = nr35; pinv.Temp = nt35;
            }
            int outCell = fwd ? K - 1 : 0;
            if (e.MoleFractions == null) e.MoleFractions = (double[])pinv.X[outCell].Clone(); // v58.9.167 (iii-2): R35-a stavit sostav tolko esli set ego ne postavila (null); snjatie peretiraniya po faktupostavki (reshenie arhitektora p.2) pri fazno-vzveshennoy ρ seti sostav stavit SET (PhaseRhoForNozzle outComp53, soglasovan s ρ); inache — sostav truby (R35-a) состав ребра согласован с ρ — при фазной ρ сети — фазный состав источника (xIn), иначе — труба
            if (!e.PhaseRhoSet53) e.Density = pinv.Rho[outCell]; // v58.9.162 (п.5): не перетирать фазно-взвешенную ρ сети
        }

        private static int GetIdx(Dictionary<string, int> keyIndex, string key)
        {
            int v; return keyIndex.TryGetValue(key, out v) ? v : -1;
        }

        private static double[] NormalizeTo(IEnumerable<double> src, int maxC)
        {
            if (src == null || maxC <= 0) return null;
            var n = new double[maxC]; double sum = 0;
            int idx = 0;
            foreach (var v in src) 
            {
                if (idx >= maxC) break;
                n[idx] = Math.Max(0.0, v); 
                sum += n[idx]; 
                idx++;
            }
            if (sum <= 1e-12) return null;
            for (int i = 0; i < maxC; i++) n[i] /= sum;
            return n;
        }

        /// <summary>Моли ячейки → нормализованные доли (null, если сумма нулевая; вызывающий код проверяет Ntot).</summary>
        private static double[] NormalizeMoles(double[] N)
        {
            if (N == null || N.Length == 0) return null;
            double sum = 0;
            for (int i = 0; i < N.Length; i++) sum += Math.Max(0.0, N[i]);
            if (sum <= 1e-12) return null;
            var x = new double[N.Length];
            for (int i = 0; i < N.Length; i++) x[i] = Math.Max(0.0, N[i]) / sum;
            return x;
        }

        /// <summary>v51 (ТЗ владельца): состав штюцера ёмкости — фаза по погружённости.
        /// Слои (снизу вверх): вода (3-фазный режим), углеводородный слой (жидкость), газ.
        /// Релаксация ±0.2 м — на границе раздела штюцер выводит ОБЕ фазы по доле,
        /// баланс сети при этом самоуравнивает фактические расходы.</summary>
        /// <summary>
        /// v55.0: РАССЛОЕНИЕ G/L/W в ёмкости-сепараторе (карта фазного осаждения, этапы 1–5;
        /// решения владельца 00:18 и 18:29 12.11). Вода — несмешиваемая фаза W: весь компонент
        /// «Вода» ячейки — в нижний слой W (часть его может быть в паре — по Raoult с x=1).
        /// УВ-подсистема (всё кроме воды) — однократное испарение при P,T ячейки: β, xL, yG
        /// из FlashEngine. Подушка: β-пар УВ + равновесный пар воды Psat·V_G/(R·T).
        /// Объёмы фаз — по плотностям при T; V_G = V − V_W − V_L; P = N_G·R·T/(V_G·100) [бар].
        /// Моле строго сохраняются: N_W_i + N_L_i + N_G_i = N_i по каждому компоненту (B2).
        /// Единицы движка: моли в КМОЛЯХ — Psat[МПа]·1e3 = кПа; кмоль = кПа·м³/(8.314·TK);
        /// P[бар] = кмоль·8.314·TK/(м³·100).
        /// </summary>
        /// <summary>
        /// v55.7 (реестр п.12, B8): инициализация молей ячейки ПО ФАЗАМ — согласование init↔split
        /// при загрузке схемы. Вода — слой WaterLevel с плотностью воды (WaterComposition),
        /// УВ-жидкость — остаток уровня (LiquidLevel − WaterLevel) с плотностью УВ-состава
        /// (вода из LiquidComposition исключена — несмешиваемость v55.0), пар — идеальный газ по
        /// объёму над жидкостью (VaporComposition, fallback — общий состав). После загрузки split
        /// первого тика воспроизводит заданные уровень и слои без перескока (эталон
        /// Init_PhaseSplit_Roundtrip). Без явного водного слоя — прежняя однофазная инициализация.
        /// Единицы: моли в кмоль. Публична для эталона.
        /// </summary>
        public static double[] InitMolesFromState(SceneObject obj, int maxC, double ambientT, double[] defaultLiqComposition = null)
        {
            var N = new double[maxC];
            if (obj == null) return N;
            double vLiq0 = Math.Max(0.0, Math.Min(obj.Volume, obj.LiquidLevel * obj.Volume));
            // v2.3-п2 §4.2/§8.5: V_gas(0) — геометрический свободный объём, без пола 1 %.
            // Пол создавал в полностью залитом сосуде несуществующие моли газа (Gas_Line:
            // liquid-прогон при L=1.0 получал N2 под 2.0 бар и мерил не ту плотность).
            // При V_gas→0 газовых молей нет; давление — от жидкости/сети (C_liq).
            double vGas0 = Math.Max(0.0, obj.Volume - vLiq0);
            double T0K = Math.Max(Math.Max(obj.Temperature, ambientT), -100.0) + 273.15;
            double pCell = Math.Max(0.001, obj.GasPressure); // v58.6.1: пол 0.001 (MinPressureBar)
            // w13 (f3, разбор Димы п.1-ё, реестр 126): если состав ёмкости не задан
            // (LiquidComposition и Composition пусты → NormalizeTo возвращает null), жидкость
            // инициализируется по составу ПЕРВОГО притока — иначе заданный оператором уровень
            // остаётся без мольного подкрепления: масса ячейки 0 при уровне 6,5%
            // (лог Димы: «вода 0 / УВ 0 / пар 0,1 кг» при УВ 6,5%).
            double[] xLiq0 = NormalizeTo(obj.LiquidComposition, maxC) ?? NormalizeTo(obj.Composition, maxC) ??
                ((defaultLiqComposition != null && defaultLiqComposition.Length > 0 && defaultLiqComposition.Sum() > 1e-9)
                    ? NormalizeTo(defaultLiqComposition, maxC) : null);
            // v49 (разбор п.8): пустая газовая фаза инициализируется ОБЩИМ составом
            // (азотная подушка), а не составом жидкости — иначе подушка «испаряет» воду
            double[] xVap0 = NormalizeTo(obj.VaporComposition, maxC) ?? NormalizeTo(obj.Composition, maxC) ?? xLiq0;
            int iW12 = -1;
            for (int i = 0; i < maxC && i < ComponentLibrary.Items.Count; i++)
                if (string.Equals(ComponentLibrary.NameAt(i), "Вода", StringComparison.OrdinalIgnoreCase)) { iW12 = i; break; }
            double[] xW12 = (obj.WaterComposition != null && obj.WaterComposition.Sum() > 1e-9) ? NormalizeTo(obj.WaterComposition, maxC) : null;
            // Фазная инициализация — только при явном водном слое и валидных составах
            if (obj.IsPhaseSeparator && obj.WaterLevel > 1e-6 && iW12 >= 0 && xLiq0 != null && xLiq0.Sum() > 1e-9 && xW12 != null)
            {
                double MW12 = ComponentLibrary.Items[iW12].MolarMass;
                double rhoW12 = HydraulicEngine.CalculateLiquidDensity(xW12, obj.Temperature);
                double vW12 = Math.Min(vLiq0, obj.WaterLevel * obj.Volume);
                if (vW12 > 0 && rhoW12 > 1e-9)
                {
                    double nW12 = vW12 * rhoW12 / Math.Max(1e-9, MW12);
                    for (int i = 0; i < maxC; i++) N[i] += xW12[i] * nW12;
                }
                // УВ-жидкость: остаток уровня, вода из состава исключена (несмешиваемость — v55.0)
                double[] xUv12 = (double[])xLiq0.Clone();
                xUv12[iW12] = 0.0;
                double sUv12 = xUv12.Sum();
                double vUv12 = Math.Max(0.0, vLiq0 - vW12);
                if (vUv12 > 0 && sUv12 > 1e-9)
                {
                    for (int i = 0; i < maxC; i++) xUv12[i] /= sUv12;
                    double ML12 = MolarMassOf(xUv12);
                    double rhoL12 = HydraulicEngine.CalculateLiquidDensity(xUv12, obj.Temperature);
                    double nL12 = vUv12 * rhoL12 / Math.Max(1e-9, ML12);
                    for (int i = 0; i < maxC; i++) N[i] += xUv12[i] * nL12;
                }
            }
            else if (xLiq0 != null && vLiq0 > 0)
            {
                // Прежняя инициализация (без явного водного слоя) — поведение не меняется
                double Mliq0 = MolarMassOf(xLiq0);
                double rhoL0 = HydraulicEngine.CalculateLiquidDensity(xLiq0, obj.Temperature);
                double Nliq0 = vLiq0 * rhoL0 / Math.Max(1e-9, Mliq0);
                for (int i = 0; i < maxC; i++) N[i] += xLiq0[i] * Nliq0;
            }
            if (xVap0 != null && vGas0 > 0)
            {
                double Nvap0 = pCell * vGas0 * 100.0 / (8.314 * T0K);
                for (int i = 0; i < maxC; i++) N[i] += xVap0[i] * Nvap0;
            }
            return N;
        }

        /// <summary>v55.7 (реестр п.16): давление точки входа притока — на глубине штюцера:
        /// P у поверхности + двухслойная гидростатика столба над штюцером (типично +0.3–0.5 бар).
        /// Штюцер не найден / объект не ёмкость — P у поверхности (прежнее поведение). Публична для эталона.</summary>
        public static double PressureAtNozzleDepth(SceneObject obj, Nozzle nzIn)
        {
            if (obj == null) return 1.0;
            if (nzIn == null || !obj.IsPhaseSeparator) return Math.Max(0.001, obj.GasPressure); // v58.6.2: пол 0.001 (согласование с v58.6.1)
            double z16 = nzIn.GetWorldPosition(obj).Item3;
            return Math.Max(0.001, HydraulicEngine.HydrostaticP(obj, z16)); // v58.6.2: пол 0.001 (согласование с v58.6.1)
        }

        // v58.9.141: диагностический хук расчёта подушки. В продакшене null —
        // вызовов нет. Подписывается только тестом; физику не меняет.
        public static Action<string> IsoDiagHook = null;

        public static void IsochoricSplit(double[] N, double tC, double vFull, double pGuessBar,
            double[] outXL, double[] outYG, double[] outXW,
            out double nLiq, out double nGas, out double nWater, out double pBar, out bool hasGas,
            double nPadPrev = -1.0, // R30 (В.2): моли УВ-пара подушки ДО split (n_prev, -1 = не задан)
            double padRelaxExp = 1.0, // R30 (В.2): exp(-dt/tau) — темп релаксации к насыщению (1 = мгновенно)
            double nWPadPrev = -1.0) // R30 (В.2): водяной пар подушки до split (n_prev)
        {
            int maxC = N.Length;
            double TK = Math.Max(50.0, tC + 273.15);
            int iWater = -1;
            for (int i = 0; i < maxC && i < ComponentLibrary.Items.Count; i++)
                if (string.Equals(ComponentLibrary.NameAt(i), "Вода", StringComparison.OrdinalIgnoreCase)) { iWater = i; break; }

            double nW0 = (iWater >= 0) ? Math.Max(0.0, N[iWater]) : 0.0;
            // v55.0: сухие газы (Азот, Кислород, Водород, Метан, CO, CO2) — несмешиваемые,
            // целиком в подушку независимо от K (при высоких P K по библиотеке занижено — бэклог v54.1)
            string[] dryGases = { "Азот", "Кислород", "Водород", "Метан", "Оксид углерода", "Диоксид углерода" };
            double[] uv = new double[maxC];
            double[] nDry = new double[maxC];
            double nUv = 0;
            for (int i = 0; i < maxC; i++)
            {
                bool dry = false;
                if (i < ComponentLibrary.Items.Count)
                {
                    // v55.19 (реестр п.95): флаг IsNonCondensable из библиотеки — первичен;
                    // список имён — фолбэк для старых проектов (до миграции флага в JSON).
                    dry = ComponentLibrary.Items[i].IsNonCondensable;
                    if (!dry)
                    {
                        string nm = (ComponentLibrary.Items[i].Name ?? "").Trim();
                        foreach (var g in dryGases) if (string.Equals(nm, g, StringComparison.OrdinalIgnoreCase)) { dry = true; break; }
                    }
                }
                if (i == iWater) dry = false;
                nDry[i] = dry ? Math.Max(0.0, N[i]) : 0.0;
                if (i == iWater) nDry[i] = 0.0; // вода — только в слой W (не в УВ-подсистему и не в подушку)
                uv[i] = Math.Max(0.0, N[i] - nDry[i] - ((i == iWater) ? nW0 : 0.0));
                nUv += uv[i];
            }
            double[] zUv = new double[maxC];
            if (nUv > 1e-12) for (int i = 0; i < maxC; i++) zUv[i] = uv[i] / nUv;

            // Слой воды W (без испарившейся части — та вычитается после расчёта паров)
            double[] xWc = new double[maxC];
            for (int i = 0; i < maxC; i++) xWc[i] = (i == iWater) ? 1.0 : 0.0;
            double rhoW = (nW0 > 1e-12) ? HydraulicEngine.CalculateLiquidDensity(xWc, tC) : 0.0;
            double MW = (iWater >= 0 && iWater < ComponentLibrary.Items.Count) ? ComponentLibrary.Items[iWater].MolarMass : 18.02;

            double beta = 0.5;
            double[] xLUv = new double[maxC], yGUv = new double[maxC];
            if (nUv > 1e-12) xLUv = (double[])zUv.Clone(); // v55.7 (п.12): старт с составом УВ — нули ломали первый шаг объёма
            double vW = 0, vL = 0;
            double nVapH2O = 0;
            double p = Math.Max(0.001, pGuessBar); // v58.6.1: пол 0.001 (MinPressureBar)
            double pUv = Math.Max(0.001, Math.Min(300.0, pGuessBar * 0.5));

            // v55.2 (ревью п.2/52): flash УВ-подсистемы ПО ПАРЦИАЛЬНОМУ давлению
            // P_УВ = β·n_УВ·R·T/V_G. Раньше во flash передавалось ПОЛНОЕ давление подушки —
            // K УВ завышался/занижался в 10–100× (сухие газы/вода не участвуют в УВ-flash).
            // Вода: Raoult над несмешиваемым слоем — частичное давление = Psat(T) (сохранено).
            // v55.7 (п.12): больше итераций + ранний выход — 5 шагов оставляли транзиентный
            // β-остаток (0.5·0.5^5·nУВ) → ложное давление подушки (до ×10 при большом nУВ)
            for (int it = 0; it < 16; it++)
            {
                double betaPrev12 = beta, pPrev12 = p;
                double nWliqIter = Math.Max(0.0, nW0 - nVapH2O);
                vW = (nWliqIter > 1e-12 && rhoW > 1e-9) ? nWliqIter * MW / rhoW : 0.0;
                double ML0 = MolarMassOf(xLUv);
                double rhoL0 = (nUv * (1.0 - beta) > 1e-12) ? HydraulicEngine.CalculateLiquidDensity(xLUv, tC) : 0.0;
                vL = (rhoL0 > 1e-9) ? (1.0 - beta) * nUv * ML0 / rhoL0 : 0.0;
                // v55.11 (реестр п.87): перелив ячейки (задув при осцилляции подушки) не должен
                // рождать фальшивое давление: фазные объёмы клампятся к геометрии ДО расчёта P
                // (раньше vW > V обнулял vG до пола 1e-6 → pIso взлетала в кламп 200 бар).
                // Избыток молей остаётся в ячейке (консервативность); видимый уровень ограничен
                // клампом скорости уровня v55.5.
                double vWc87 = Math.Min(vW, 0.99 * vFull);
                double vLc87 = Math.Min(vL, Math.Max(0.0, 0.99 * vFull - vWc87));
                double vG = Math.Max(0.01 * vFull, vFull - vWc87 - vLc87);
                pUv = (nUv > 1e-12) ? beta * nUv * 8.314 * TK / (vG * 100.0) : 0.001;
                pUv = Math.Max(0.001, Math.Min(300.0, pUv));
                if (nUv > 1e-12)
                {
                    var fr = FlashEngine.FlashUvSubsystem(zUv, pUv, tC); // v55.4 (реестр п.73): PR по подсистеме УВ при PreferPR
                    double betaNew = Math.Max(0.0, Math.Min(1.0, fr.Beta));
                    beta = 0.5 * beta + 0.5 * betaNew;
                    if (fr.X != null) xLUv = (double[])fr.X.Clone();
                    if (fr.Y != null) yGUv = (double[])fr.Y.Clone();
                }
                else beta = 0.0;
                // Равновесный пар воды над несмешиваемым слоем: P_част = Psat(T)·1
                nVapH2O = (nW0 > 1e-12 && iWater >= 0 && iWater < ComponentLibrary.Items.Count)
                    ? Math.Min(nW0, ComponentLibrary.Items[iWater].SaturationPressure(tC, out _, out _) * 1e3 * vG / (8.314 * TK))
                    : 0.0;
                double nGasTot = beta * nUv + nVapH2O + nDry.Sum();
                double pNew = (nGasTot * 8.314 * TK) / (vG * 100.0);
                p = 0.5 * p + 0.5 * Math.Max(0.001, Math.Min(300.0, pNew));
                IsoDiagHook?.Invoke($"[ISO-LOOP] vFull={vFull:R} vW={vW:R} vL={vL:R} vG={vG:R} nUv={nUv:R} beta={beta:R} nVapH2O={nVapH2O:R} nDrySum={nDry.Sum():R} nGasTot={nGasTot:R} pNew={pNew:R} p={p:R}");
                if (it > 0 && Math.Abs(beta - betaPrev12) < 1e-4 && Math.Abs(p - pPrev12) < 1e-3) break;
            }

            // w51-фикс (улика SPLIT-ITER 19:5x 20.11): бета-flash биметален — при pUv>Psat возвращает 0
            // (всё конденсируется), при pUv<Psat — 1 (полное испарение); релаксация 0.5/0.5 не находит
            // бета* и 16 итераций обрываются на транзиенте: pIso=2.71 бар при истинном насыщении
            // ~0.07 бар (×40) — подушка сепаратора задувала приток воды (симптом «вода 0 %» и
            // разворот потока терминал→сепаратор). Насыщение: частичное давление пара УВ не может
            // превышать Psat(смеси, T) (Raoult по zUv; SaturationPressure возвращает МПа — ×10 → бар).
            // Всё лишнее — конденсат; сухие газы клампятся только по геометрии (их давление —
            // идеальный газ, не по Psat).
            // R30 (итерация-9, решение КП2.1-В.2): ПОКОМПОНЕНТНАЯ РЕЛАКСАЦИЯ ПОДУШКИ.
            // Неконденсируемые (сухие газы) — всегда целиком в подушке (P·V=const).
            // Конденсируемая часть (УВ-пар и водяной пар) релаксирует к равновесию по Psat
            // с характерным временем tau: n = n_eq + (n_prev − n_eq)·exp(−dt/τ). В статике
            // (relax=1) — мгновенное равновесие (как в w51-R27). Заменяет R27 (мгновенный
            // кламп — «конденсационный хлопок»: подушка 0.396 → 0.015 кмоль за тик, P
            // 1.0 → 0.05, разворот потока) и R27b (пол — «инертная» семантика УВ-подушки).
            // Подушка, инициализированная оператором под давлением выше насыщения,
            // релаксирует за ~τ·(3–5), а не гибнет за один тик.
            if (nUv > 1e-12)
            {
                double psatMixMpa30 = 0.0;
                for (int i30 = 0; i30 < maxC && i30 < ComponentLibrary.Items.Count; i30++)
                    if (zUv[i30] > 1e-12) psatMixMpa30 += zUv[i30] * ComponentLibrary.Items[i30].SaturationPressure(tC, out _, out _);
                double pUvMaxBar30 = psatMixMpa30 * 10.0; // МПа → бар
                if (pUvMaxBar30 > 1e-9)
                {
                    double nPadPrev30 = (nPadPrev > 0) ? Math.Min(nPadPrev, nUv) : 0.0;
                    double relax30 = Math.Min(1.0, Math.Max(0.0, padRelaxExp));
                    for (int it30 = 0; it30 < 4; it30++) // n_eq зависит от vG, vG — от beta
                    {
                        double vWc30 = Math.Min(vW, 0.99 * vFull);
                        double vLc30 = Math.Min(vL, Math.Max(0.0, 0.99 * vFull - vWc30));
                        double vGF30 = Math.Max(0.01 * vFull, vFull - vWc30 - vLc30);
                        double nPadEq30 = Math.Min(nUv, pUvMaxBar30 * vGF30 * 100.0 / Math.Max(1e-9, 8.314 * TK));
                        double nPad30 = nPadEq30 + (nPadPrev30 - nPadEq30) * relax30;
                        nPad30 = Math.Min(nUv, Math.Max(0.0, nPad30));
                        beta = nPad30 / nUv;
                        double MLf30 = MolarMassOf(xLUv);
                        double rhoLf30 = HydraulicEngine.CalculateLiquidDensity(xLUv, tC);
                        vL = (rhoLf30 > 1e-9) ? (1.0 - beta) * nUv * MLf30 / rhoLf30 : 0.0;
                        // водяной пар подушки — та же релаксация к своему Psat
                        double nWEq30 = (nW0 > 1e-12 && iWater >= 0 && iWater < ComponentLibrary.Items.Count)
                            ? Math.Min(nW0, ComponentLibrary.Items[iWater].SaturationPressure(tC, out _, out _) * 1e3 * vGF30 / (8.314 * TK))
                            : 0.0;
                        double nWPrev30 = (nWPadPrev > 0) ? Math.Min(nWPadPrev, Math.Max(0.0, nW0)) : 0.0;
                        nVapH2O = nWEq30 + (nWPrev30 - nWEq30) * relax30;
                        double nWliqF30 = Math.Max(0.0, nW0 - nVapH2O);
                        vW = (nWliqF30 > 1e-12 && rhoW > 1e-9) ? nWliqF30 * MW / rhoW : 0.0;
                    }
                    double vWc30f = Math.Min(vW, 0.99 * vFull);
                    double vLc30f = Math.Min(vL, Math.Max(0.0, 0.99 * vFull - vWc30f));
                    double vGF30f = Math.Max(0.01 * vFull, vFull - vWc30f - vLc30f);
                    double nGasTotF30 = beta * nUv + nVapH2O + nDry.Sum();
                    p = Math.Max(0.001, Math.Min(300.0, (nGasTotF30 * 8.314 * TK) / (vGF30f * 100.0)));
                }
            }

            double nWliq = Math.Max(0.0, nW0 - nVapH2O);
            double nLtot = (1.0 - beta) * nUv;
            double nGtot = beta * nUv + nVapH2O + nDry.Sum();
            for (int i = 0; i < maxC; i++)
            {
                outXW[i] = (nWliq > 1e-12) ? xWc[i] : 0.0;
                outXL[i] = (nLtot > 1e-12) ? xLUv[i] : 0.0;
                outYG[i] = (nGtot > 1e-12) ? (beta * nUv * yGUv[i] + nDry[i] + ((i == iWater) ? nVapH2O : 0.0)) / nGtot : 0.0;
            }
            nLiq = nLtot; nGas = nGtot; nWater = nWliq;
            pBar = p; hasGas = nGtot > 1e-12;
        }

        /// <summary>v73 (реестр п.15): фазный состав ОДНОГО штюцера — та же семантика v55.12
        /// (доли сечения wW/wHc, релаксация ±0.2 м, точки истины GetWorldPosition).
        /// Возвращает null, если фазная модель не применима (нет фаз/штюцера) — вызывающий
        /// код тогда использует прежнее поведение (общий состав).</summary>
        public static double[] PhaseCompositionForNozzle(SceneObject o, HydraulicNode hn, HydraulicSettings settings = null) // v58.9.11: окно штюцера из settings
        {
            if (o == null || hn == null || !o.IsPhaseSeparator) return null;
            double sLiq51 = (o.LiquidComposition != null) ? o.LiquidComposition.Sum() : 0;
            double sVap51 = (o.VaporComposition != null) ? o.VaporComposition.Sum() : 0;
            if (sLiq51 <= 1e-9 && sVap51 <= 1e-9) return null;
            if (hn.Role == NozzleRole.FurnaceIn || hn.Role == NozzleRole.FurnaceFuel || hn.Role == NozzleRole.FurnaceAir) return null;
            var nz = o.Nozzles != null ? o.Nozzles.FirstOrDefault(n2 => n2 != null && n2.Id == hn.NozzleId) : null;
            if (nz == null) return null;
            double hLiq = Nozzle.LevelWorldZ(o, o.LiquidLevel); // v53 (B3): уровень в МИРОВОЙ геометрии
            double[] liqC = (o.LiquidComposition != null && o.LiquidComposition.Count > 0) ? o.LiquidComposition.ToArray() : (o.Composition != null ? o.Composition.ToArray() : new double[ComponentLibrary.MaxComponents]);
            double[] vapC = (o.VaporComposition != null && o.VaporComposition.Count > 0) ? o.VaporComposition.ToArray() : liqC;
            double hWater = Nozzle.LevelWorldZ(o, Math.Max(0.0, Math.Min(o.LiquidLevel, o.WaterLevel)));
            double[] waterC = (o.WaterComposition != null && o.WaterComposition.Count > 0) ? o.WaterComposition.ToArray() : null;
            if (waterC == null || waterC.Sum() <= 1e-9)
            {
                // v55.2 (ревью п.3/54): дефект чисто-водного штюцера — fallback x=1 на «Воду»
                // v58.9.65 (Дима П1г): если вода в составе штуцера (Composition), то
                // WaterLevel не должен блокировать — чистая вода через штуцер
                // обязана попасть в MoleFractions, а не исчезнуть.
                bool hasWaterInComp65 = false;
                if (o.Composition != null)
                {
                    int iw65 = -1;
                    for (int i = 0; i < ComponentLibrary.MaxComponents && i < o.Composition.Count && i < ComponentLibrary.Items.Count; i++)
                        if (string.Equals(ComponentLibrary.NameAt(i), "Вода", StringComparison.OrdinalIgnoreCase)) { iw65 = i; break; }
                    if (iw65 >= 0 && o.Composition[iw65] > 1e-6) hasWaterInComp65 = true;
                }
                if (o.WaterLevel > 1e-6 || hasWaterInComp65)
                {
                    waterC = new double[ComponentLibrary.MaxComponents];
                    int iw54 = -1;
                    for (int i = 0; i < ComponentLibrary.MaxComponents && i < ComponentLibrary.Items.Count; i++)
                        if (string.Equals(ComponentLibrary.NameAt(i), "Вода", StringComparison.OrdinalIgnoreCase)) { iw54 = i; break; }
                    if (iw54 >= 0) waterC[iw54] = 1.0;
                }
            }
            double z = nz.GetWorldPosition(o).Item3; // v53 (B3): точка истины GetWorldPosition
            // v58.9.11: доли — из единого источника (то же окно, что в ячейке)
            var ph12 = NozzlePhaseShares(hWater, hLiq, z,
                (settings != null) ? settings.NozzleBandM : 0.0,
                (settings == null) || settings.NozzleSmoothBand, nz.Diameter);
            double wW12 = ph12.wW;
            double wHc12 = ph12.wHc;
            // v58.9.13: MoleFractions must hold MOLE fractions. Section (volume) shares are
            // converted via the phase molar flow n = V*rho/M. Substituting section shares
            // directly into the mole composition made edge rho incompatible with the composition
            // by up to 76x (bench B1: rho_pub=500 kg/m3 vs rho_from_x=6.6 at x=0.5/0.5).
            // rho, P and T are taken from the SAME sources as in PhaseRhoForNozzle, otherwise
            // a new desync appears.
            int nC13 = ComponentLibrary.MaxComponents;
            Func<double[], double[]> norm13 = (src) =>
            {
                if (src == null || src.Length == 0) return null;
                double s = 0.0;
                for (int k = 0; k < src.Length; k++) if (src[k] > 0.0) s += src[k];
                if (s <= 1e-9) return null;
                var d = new double[nC13];
                for (int k = 0; k < nC13 && k < src.Length; k++) d[k] = Math.Max(0.0, src[k]) / s;
                return d;
            };
            double[] xW13 = norm13(waterC);
            double[] xL13 = norm13(liqC);
            double[] xV13 = norm13(vapC);

            double rhoW13 = (xW13 != null) ? HydraulicEngine.CalculateLiquidDensity(xW13, o.Temperature) : double.NaN;
            double rhoL13 = (xL13 != null) ? HydraulicEngine.CalculateLiquidDensity(xL13, o.Temperature) : double.NaN;
            double rhoG13 = double.NaN;
            bool gasOk13 = o.VaporMass > 1e-9
                || (o.VaporComposition != null && o.VaporComposition.Sum() > 1e-6 && o.GasPressure > 0.001);
            if (xV13 != null && gasOk13)
                rhoG13 = HydraulicEngine.CalculateVaporDensity(xV13, Math.Max(0.001, o.GasPressure), o.Temperature);

            double sW13 = wW12;
            double sL13 = Math.Max(0.0, wHc12 - wW12);
            double sG13 = Math.Max(0.0, 1.0 - wHc12);
            if (double.IsNaN(rhoW13) || rhoW13 < 1e-9) sW13 = 0.0;
            if (double.IsNaN(rhoL13) || rhoL13 < 1e-9) sL13 = 0.0;
            if (double.IsNaN(rhoG13) || rhoG13 < 1e-9) sG13 = 0.0;
            double den13 = sW13 + sL13 + sG13;
            if (den13 > 1e-9) { sW13 /= den13; sL13 /= den13; sG13 /= den13; }

            double MW13 = (xW13 != null) ? MolarMassOf(xW13) : 0.0;
            double ML13 = (xL13 != null) ? MolarMassOf(xL13) : 0.0;
            double MV13 = (xV13 != null) ? MolarMassOf(xV13) : 0.0;
            // v58.9.14: sW13/sL13/sG13 are SECTION (volume) shares, so the volumetric phase
            // flow is used as the weighting basis - NOT the molar flow n = V*rho/M.
            // Weighting by moles over-weighted water by M_gas/M_water (~28/18 vs vapor density):
            // bench V5511/V5512 water share jumped 0.046 -> 0.96 and the gas share collapsed,
            // so the breakthrough never occurred (SectionFractions_PartialWaterSlice).
            // Molar masses are kept only as an availability gate on the phase composition.
            double nW13 = (sW13 > 1e-12 && MW13 > 1e-9) ? sW13 : 0.0;
            double nL13 = (sL13 > 1e-12 && ML13 > 1e-9) ? sL13 : 0.0;
            double nG13 = (sG13 > 1e-12 && MV13 > 1e-9) ? sG13 : 0.0;
            double nSum13 = nW13 + nL13 + nG13;
            if (nSum13 > 1e-12)
            {
                // v58.9.14: volume share -> mole share: n_i = s_i * rho_i / M_i, then normalize.
                // This keeps the weighting volumetric (consistent with the section shares used by
                // PhaseRhoForNozzle) while still producing MOLE fractions for MoleFractions.
                nW13 = nW13 * rhoW13 / Math.Max(1e-9, MW13);
                nL13 = nL13 * rhoL13 / Math.Max(1e-9, ML13);
                nG13 = nG13 * rhoG13 / Math.Max(1e-9, MV13);
                nSum13 = nW13 + nL13 + nG13;
            }

            var mix = new double[nC13];
            if (!double.IsNaN(nSum13) && nSum13 > 1e-12)
            {
                for (int i = 0; i < nC13; i++)
                    mix[i] = (nW13 * (xW13 != null ? xW13[i] : 0.0)
                            + nL13 * (xL13 != null ? xL13[i] : 0.0)
                            + nG13 * (xV13 != null ? xV13[i] : 0.0)) / nSum13;
            }
            else
            {
                // fallback: no data for the molar conversion - keep the previous share blending
                for (int i = 0; i < nC13; i++)
                    mix[i] = wW12 * (waterC != null && i < waterC.Length ? waterC[i] : 0.0)
                           + Math.Max(0.0, wHc12 - wW12) * (i < liqC.Length ? liqC[i] : 0.0)
                           + Math.Max(0.0, 1.0 - wHc12) * (i < vapC.Length ? vapC[i] : 0.0);
            }
            double sum7 = mix.Sum();
            if (sum7 <= 1e-9) return null;
            for (int i = 0; i < mix.Length; i++) mix[i] /= sum7;
            return mix;
        }

        // v2.3-п1.2: резолв фазы по НОМЕРУ штуцера (слитой узел — фаза на рёбрах, NozzleIdA/B).
        public static double[] PhaseCompositionForNozzle(SceneObject o, int nozzleId, HydraulicSettings settings = null)
            => PhaseCompositionForNozzle(o, new HydraulicNode { NozzleId = nozzleId, Role = NozzleRole.Generic }, settings);

        private static void ApplyPhaseComposition51(HydraulicResult res, SceneObject o, HydraulicSettings settings = null) // v58.9.10 TEMP-DIAG
        {
            if (o == null || !(o.IsPhaseSeparator)) return;
            foreach (var hn in res.Nodes)
            {
                if (hn.ObjId != o.Id || hn.MoleFractions == null || hn.IsVesselPad) continue; // v2.3-п1.2: слитой узел — фаза на рёбрах, не на узле
                var mix73 = PhaseCompositionForNozzle(o, hn, settings); // v58.9.11: settings
                if (mix73 == null) continue; // v58.9.10 TEMP-DIAG
                hn.MoleFractions = mix73; // v73: единая семантика с п.15
                // v58.9.10 TEMP-DIAG: печать хардкод-полосы 0.2 (только SimMode, одна строка на штуцер за тик)
                if (settings != null && settings.SimMode && settings.DebugTraces) // ПРАВКА 90 (Блок 1.1): спам только по флагу
                {
                    var nz = (o.Nozzles != null) ? o.Nozzles.FirstOrDefault(n => n != null && n.Id == hn.NozzleId) : null;
                    if (nz == null) continue;
                    double zNz = nz.GetWorldPosition(o).Item3;
                    double levelZ = Nozzle.LevelWorldZ(o, o.LiquidLevel);
                    // v58.9.11: те же halfBand/smooth/D, что в ячейке — диагностика и физика совпадают
                    double band51 = settings.NozzleBandM;
                    double hbEff51 = (band51 > 0.0) ? band51 : Math.Max(0.01, Math.Min(0.10, 0.5 * ((nz.Diameter > 1e-6) ? nz.Diameter : 0.10)));
                    double hWater51 = Nozzle.LevelWorldZ(o, Math.Max(0.0, Math.Min(o.LiquidLevel, o.WaterLevel)));
                    var ph51d = NozzlePhaseShares(hWater51, levelZ, zNz, band51, settings.NozzleSmoothBand, nz.Diameter);
                    double wLiq = ph51d.wHc;
                    string s51 = $"PHASE51 {o.Name}/{nz.Name}: z={zNz:0.###} hLiq={levelZ:0.###} delta={levelZ - zNz:0.###} hb={hbEff51:0.###} wLiq={wLiq:0.####}";
                    res.Warnings.Add(s51);
                    Console.WriteLine(s51); // v58.9.10 TEMP-DIAG: вывод в консоль прогона
                }
            }
        }

        private static void ApplyFurnaceHeating(HydraulicResult res, SceneObject furnace, HydraulicSettings settings, SimulationState state)
        {
            var calc = FurnaceEngine.CalculateFurnace(furnace, res, settings);
            res.FurnaceResults[furnace.Id] = calc;
            var outNode = res.Nodes.FirstOrDefault(n => n.ObjId == furnace.Id && n.Role == NozzleRole.FurnaceOut);
            if (outNode != null && !double.IsNaN(calc.OutletMixTempC))
            {
                // v55.2 (Дима З3, реестр п.80): тепловая инерция змеевика — T выхода НЕ прыгает
                // скачком при изменении подачи (в логе Димы +36 °C за тик при 5 % крана).
                // T_target — стационарная температура выхода при текущем нагреве;
                // T(t+Δt) = T + Δt·(T_target − T)/tau (дефолт 20 с, допуск 10–30).
                // Стационарный расчёт (SimMode=false) — без инерции.
                double tau80 = Math.Max(1.0, furnace.FurnaceTauSeconds);
                double tTarget80 = calc.OutletMixTempC;
                double tOut80;
                if (settings.SimMode && state != null)
                {
                    double dt80 = Math.Max(0.01, settings.TimeStepSeconds);
                    double tOld80 = state.FurnaceTemperatures.TryGetValue(furnace.Id, out var v80) ? v80 : 20.0; // старт — комнатная
                    tOut80 = tOld80 + dt80 * (tTarget80 - tOld80) / tau80;
                    state.FurnaceTemperatures[furnace.Id] = tOut80;
                }
                else tOut80 = tTarget80;
                calc.TargetTempC = tTarget80; // v55.2: диагностика/отчёт — стационарный таргет без инерции
                calc.OutletMixTempC = tOut80;
                outNode.Temperature = tOut80;
            }
        }

        /// <summary>Канал ТХ: ребро-владелец (ConnId&lt;0) от узла к парному узлу — ConnId теперь уникальны, ищем по владельцу и концам (ревью п.2.4).</summary>
        private static double ChannelFlowHx(HydraulicResult res, List<int> edgeIdx, int ownerObjId, int otherIdx)
        {
            foreach (var ei in edgeIdx)
            {
                var e = res.Edges[ei];
                if (e.ConnId >= 0 || e.OwnerObjId != ownerObjId) continue;
                if (e.IndexA == otherIdx || e.IndexB == otherIdx) return Math.Abs(e.Q);
            }
            return 0;
        }

        /// <summary>w15 (f5, реестр 128): суммарный внешний приток [м³/с] в порт ТО (по внешним рёбрам,
        /// внутренние каналы ConnId&lt;0 не считаются). При застое — 0 (выбор входа по ролям).</summary>
        private static double ExternalInflow(HydraulicResult res, List<int> edgeIdx, HydraulicNode port)
        {
            double s = 0;
            foreach (var ei in edgeIdx)
            {
                var e = res.Edges[ei];
                if (e.ConnId < 0) continue;
                if (e.NodeBKey == port.Key) s += Math.Max(0.0, e.Q);
                else if (e.NodeAKey == port.Key) s += Math.Max(0.0, -e.Q);
            }
            return s;
        }

        private static void ApplyHxNode(HydraulicResult res, HydraulicNode hn, List<List<int>> adjacency, HydraulicSettings settings, Dictionary<string, int> keyIndex, ref double maxChange, SimulationState state = null, Dictionary<int, SceneObject> byId = null)
        {
            int hxObjId = hn.ObjId;
            // v58.9.64 (Дима П6г): карта объектов сцены — для пользовательского признака схемы ТО
            // (прямоток/противоток). null — авто по фактическим входам (прежнее поведение).
            SceneObject obj64 = null;
            if (byId != null) byId.TryGetValue(hxObjId, out obj64);
            bool? hxCounterFlowOverride64 = obj64 != null ? obj64.HxCounterFlowOverride : null;
            bool counterFlow15 = true;
            var h1 = res.Nodes.FirstOrDefault(n => n.ObjId == hxObjId && n.Role == NozzleRole.HxHotIn);
            var h2 = res.Nodes.FirstOrDefault(n => n.ObjId == hxObjId && n.Role == NozzleRole.HxHotOut);
            var c1 = res.Nodes.FirstOrDefault(n => n.ObjId == hxObjId && n.Role == NozzleRole.HxColdIn);
            var c2 = res.Nodes.FirstOrDefault(n => n.ObjId == hxObjId && n.Role == NozzleRole.HxColdOut);
            if (h1 == null || h2 == null || c1 == null || c2 == null) return;
            int idxH1 = GetIdx(keyIndex, h1.Key), idxH2 = GetIdx(keyIndex, h2.Key);
            int idxC1 = GetIdx(keyIndex, c1.Key), idxC2 = GetIdx(keyIndex, c2.Key);
            if (idxH1 < 0 || idxH2 < 0 || idxC1 < 0 || idxC2 < 0) return;
            // v46 (ревью, pre-existing дефект): в СТАЦИОНАРНОМ расчёте температура портов ТХ
            // оставалась NaN (внешние КТ не прокидывали T на ТХ-узлы — ProcessNode у ТХ-узлов
            // сразу передаёт управление ApplyHxNode) — теплообменник МОЛЧА не считался.
            // Теперь входная температура порта берётся из температуры источника потока
            // по входящему ребру (по направлению потока).
            void InitHxPortT(HydraulicNode port, int idxPort)
            {
                if (!double.IsNaN(port.Temperature)) return;
                foreach (var ei in adjacency[idxPort])
                {
                    var e = res.Edges[ei];
                    int srcIdx = -1;
                    if (e.Q > MinFlow && e.NodeBKey == port.Key) srcIdx = (e.IndexA >= 0) ? e.IndexA : GetIdx(keyIndex, e.NodeAKey);
                    else if (e.Q < -MinFlow && e.NodeAKey == port.Key) srcIdx = (e.IndexB >= 0) ? e.IndexB : GetIdx(keyIndex, e.NodeBKey);
                    else continue;
                    var src = (srcIdx >= 0 && srcIdx < res.Nodes.Count) ? res.Nodes[srcIdx] : null;
                    if (src != null && !double.IsNaN(src.Temperature)) { port.Temperature = src.Temperature; return; }
                }
            }
            InitHxPortT(h1, idxH1); InitHxPortT(h2, idxH2); InitHxPortT(c1, idxC1); InitHxPortT(c2, idxC2);
            // w15 (f5): второй проход — при инверсном/реверсном подключении выходной порт тянется
            // от входного через внутренний канал; порядок инициализации (c1 раньше c2) давал NaN
            // на выходном порту до первого расчёта. Второй проход закрывает цепочку в обоих направлениях.
            InitHxPortT(h1, idxH1); InitHxPortT(h2, idxH2); InitHxPortT(c1, idxC1); InitHxPortT(c2, idxC2);
            double qH1 = ChannelFlowHx(res, adjacency[idxH1], hxObjId, idxH2);
            double qH2 = ChannelFlowHx(res, adjacency[idxH2], hxObjId, idxH1);
            double qC1 = ChannelFlowHx(res, adjacency[idxC1], hxObjId, idxC2);
            double qC2 = ChannelFlowHx(res, adjacency[idxC2], hxObjId, idxC1);
            double tH1 = h1.Temperature, tH2 = h2.Temperature, tC1 = c1.Temperature, tC2 = c2.Temperature;
            double tHotIn = double.NaN, tHotOut = double.NaN, tColdIn = double.NaN, tColdOut = double.NaN;
            double qHot = 0, qCold = 0;
            HydraulicNode hotOutNode = null, coldOutNode = null;
            // w15 (f5, разбор Димы п.5, реестр 128): вход/выход сторон ТО — по ФАКТИЧЕСКОМУ потоку
            // (внешние рёбра), а не по ролям/температурам. Прежняя логика Max/Min T при инверсном
            // подключении (поток входит через «выходной» порт) записывала выходную температуру во
            // «входной» порт: выноска выходной трубы «T вх 100 → вых 20», выноска ТО «ТЭ гор. 100»
            // (вход!) и «ΔТ гор. +27,8» вместо −27,8 (числа — скрины Димы 18.11).
            double hotInA = ExternalInflow(res, adjacency[idxH1], h1);
            double hotInB = ExternalInflow(res, adjacency[idxH2], h2);
            double coldInA = ExternalInflow(res, adjacency[idxC1], c1);
            double coldInB = ExternalInflow(res, adjacency[idxC2], c2);
            if (!double.IsNaN(tH1) && !double.IsNaN(tH2) && !double.IsNaN(tC1) && !double.IsNaN(tC2))
            {
                double avgH = (tH1 + tH2) / 2; double avgC = (tC1 + tC2) / 2;
                if (avgH > avgC)
                {
                    bool hotInIsH1 = hotInA >= hotInB;   // фактический вход горячей стороны (при равенстве — роль HotIn)
                    bool coldInIsC1 = coldInA >= coldInB; // фактический вход холодной стороны (при равенстве — роль ColdIn)
                    // w15 (f5): конвенция концов ТО: пары (HotIn,ColdIn) и (HotOut,ColdOut) — входы с
                    // ПРОТИВОПОЛОЖНЫХ концов (противоток); скрещенные (HotIn,ColdOut) — прямоток.
                    // v58.9.64: приоритет — пользовательский признак ТО
                    counterFlow15 = hxCounterFlowOverride64 ?? (hotInIsH1 == coldInIsC1);
                    tHotIn = hotInIsH1 ? tH1 : tH2;
                    tColdIn = coldInIsC1 ? tC1 : tC2;
                    qHot = Math.Max(qH1, qH2); qCold = Math.Max(qC1, qC2);
                    hotOutNode = hotInIsH1 ? h2 : h1;
                    coldOutNode = coldInIsC1 ? c2 : c1;
                    tHotOut = hotInIsH1 ? tH2 : tH1;   // приближение до расчёта duty
                    tColdOut = coldInIsC1 ? tC2 : tC1;
                }
                else
                {
                    tHotIn = Math.Max(tC1, tC2); tHotOut = Math.Min(tC1, tC2);
                    tColdIn = Math.Min(tH1, tH2); tColdOut = Math.Max(tH1, tH2);
                    qHot = Math.Max(qC1, qC2); qCold = Math.Max(qH1, qH2);
                    hotOutNode = tC1 > tC2 ? c2 : c1; coldOutNode = tH1 < tH2 ? h2 : h1;
                    counterFlow15 = hxCounterFlowOverride64 ?? true; // v58.9.64: пользовательский признак или противоток по умолчанию при перепутанных сторонах
                }
            }
            if (double.IsNaN(tHotIn) || double.IsNaN(tColdIn)) return;
            if (qHot < 1e-12 && qCold < 1e-12)
            {
                // Диагностика (ревью): ТХ подключён полностью, но теплообмен не идёт из-за нулевого расхода.
                // Без записи пользователь видел бы «жёлтый» только при пропущенных штуцерах.
                res.HxSkipped[hxObjId] = "нулевые расходы на обеих сторонах — теплообмен не считается";
                return;
            }

            double kf = hn.HxKF;
            bool primaryHot = hn.HxHotFixed && qHot < 1e-12;
            double cpVolHot = primaryHot ? double.PositiveInfinity : HydraulicEngine.HxCpVolume(res, hotOutNode != null ? hotOutNode.Key : "", tHotIn, settings);
            double cpVolCold = HydraulicEngine.HxCpVolume(res, coldOutNode != null ? coldOutNode.Key : "", tColdIn, settings);
            double gHot = qHot * 3600.0, gCold = qCold * 3600.0;
            double wHot = primaryHot ? double.PositiveInfinity : (gHot / 3600.0) * cpVolHot;
            double wCold = (gCold / 3600.0) * cpVolCold;
            double duty = 0;
            if (kf > 0 && wHot > 1e-9 && wCold > 1e-9)
            {
                double qMaxW = Math.Min(wHot, wCold) * Math.Max(0.0, tHotIn - tColdIn);
                // v46 (A2 ревью): простая итерация Q = kf·LMTD(Q) РАСХОДИТСЯ при kf > w_eff
                // (|f'| = kf/w > 1: осцилляция Q между 0 и qMaxW, после 60 итераций — произвольный
                // результат с завышением до 50%). Замена: БИСЕКЦИЯ — g(Q) = kf·LMTD(Q) − Q монотонно
                // убывает на [0, qMaxW]; g(0) > 0 при любом kf>0, g(qMaxW) любого знака.
                Func<double, double> gDuty = q =>
                {
                    double thOut = tHotIn - (wHot > 1e-9 ? q / wHot : 0.0);
                    double tcOut = tColdIn + (wCold > 1e-9 ? q / wCold : 0.0);
                    thOut = Math.Max(thOut, tColdIn); tcOut = Math.Min(tcOut, tHotIn);
                    double d1, d2;
                    if (counterFlow15) { d1 = tHotIn - tcOut; d2 = thOut - tColdIn; }   // противоток
                    else { d1 = tHotIn - tColdIn; d2 = thOut - tcOut; }                 // прямоток
                    double dtLm = (Math.Abs(d1 - d2) < 1e-9) ? (d1 + d2) / 2.0 : (d1 - d2) / Math.Log(Math.Max(1e-9, d1 / d2));
                    return kf * Math.Max(0.0, dtLm) - q;
                };
                if (gDuty(Math.Min(1e-9, qMaxW)) <= 0.0) duty = 0.0;       // даже малый Q не оправдан
                else if (gDuty(qMaxW) >= 0.0) duty = qMaxW;                // ограничение теплоёмкостью
                else
                {
                    double lo = 0.0, hi = qMaxW;
                    for (int it = 0; it < 60; it++)
                    {
                        double mid = 0.5 * (lo + hi);
                        if (gDuty(mid) > 0.0) lo = mid; else hi = mid;
                        if (hi - lo < Math.Max(1e-6, 1e-9 * Math.Max(1.0, qMaxW))) break;
                    }
                    duty = 0.5 * (lo + hi);
                }
                // v46 (A2): предупреждение о зоне нечувствительности (kf сопоставим с w_eff)
                double wMin = Math.Min(wHot, wCold);
                if (kf > 0.5 * wMin && duty > 1e-9)
                    res.Warnings.Add($"Теплообменник «{hxObjId}»: KF={kf:0.##} Вт/К сопоставим с теплоёмкостью расхода ({wMin:0.##} Вт/К) — проверьте корректность KF.");
            }
            double finalTHotOut = tHotIn - (wHot > 1e-9 ? duty / wHot : 0.0);
            double finalTColdOut = tColdIn + (wCold > 1e-9 ? duty / wCold : 0.0);
            // R57-6 (ТЗ-Блок 2, «инерция тепловых аппаратов»): тепловая инерция ТО первым
            // порядком — dT/dt = (T_цель − T)/τ, τ = HxThermalInertiaSeconds объекта (0 — мгновенно,
            /// прежнее поведение). T_цель — стационарное решение ТО (finalT выше); фактическая
            /// выходная температура ползёт к цели с постоянной времени τ. Состояние — в
            /// state.HxThermalT (переживает тики, клонируется/сбрасывается со state).
            double tau57 = Math.Max(0.0, hn.HxTauSeconds);
            if (tau57 > 1e-9 && state != null && settings != null && settings.SimMode && settings.TimeStepSeconds > 1e-9 && duty > 1e-9)
            {
                double[] prev57 = null;
                state.HxThermalT.TryGetValue(hxObjId, out prev57);
                if (prev57 == null || prev57.Length != 2)
                    prev57 = new[] { double.NaN, double.NaN };
                // v58.9.63: релаксация РОВНО ОДИН раз за тик на аппарат. ApplyHxNode
                // вызывается для каждого из 4 портов и ещё раз из FinalizeHx — прежде
                // каждый вызов сдвигал траекторию, и фактическое τ было короче заданного.
                if (HxInertiaApplied63.Contains(hxObjId) && !double.IsNaN(prev57[0]) && !double.IsNaN(prev57[1]))
                {
                    finalTHotOut = prev57[0];
                    finalTColdOut = prev57[1];
                }
                else
                {
                    double a57 = 1.0 - Math.Exp(-settings.TimeStepSeconds / tau57); // доля пути к цели за тик
                    // старт траектории — температура АППАРАТА (obj.Temperature, проброшена в HxTInitC)
                    double tHotPrev57 = double.IsNaN(prev57[0]) ? (double.IsNaN(hn.HxTInitC) ? finalTHotOut : hn.HxTInitC) : prev57[0];
                    double tColdPrev57 = double.IsNaN(prev57[1]) ? (double.IsNaN(hn.HxTInitC) ? finalTColdOut : hn.HxTInitC) : prev57[1];
                    finalTHotOut = tHotPrev57 + (finalTHotOut - tHotPrev57) * a57;
                    finalTColdOut = tColdPrev57 + (finalTColdOut - tColdPrev57) * a57;
                    state.HxThermalT[hxObjId] = new[] { finalTHotOut, finalTColdOut };
                    HxInertiaApplied63.Add(hxObjId);
                }
            }
            if (hotOutNode != null) SetHxOut(hotOutNode, finalTHotOut, ref maxChange);
            if (coldOutNode != null) SetHxOut(coldOutNode, finalTColdOut, ref maxChange);
            res.HxResults[hxObjId] = new HxResult { ObjId = hxObjId, DutyW = duty, THotIn = tHotIn, THotOut = finalTHotOut, TColdIn = tColdIn, TColdOut = finalTColdOut, QHot = gHot, QCold = gCold, Note = duty <= 1e-9 ? "нет теплопередачи" : "" };
        }

        private static void FinalizeHx(HydraulicResult res, HydraulicNode hotOut, List<List<int>> adjacency, HydraulicSettings settings, Dictionary<string, int> keyIndex, SimulationState state = null, Dictionary<int, SceneObject> byId = null)
        {
            // v58.9.68: byId ОБЯЗАТЕЛЕН — FinalizeHx исполняется последним (:178),
            // его запись res.HxResults затирает результат проходов ProcessNode.
            // Без byId признак схемы не читается и всегда берётся авто-ветка.
            double mc = 0; ApplyHxNode(res, hotOut, adjacency, settings, keyIndex, ref mc, state, byId);
        }
        private static void SetHxOut(HydraulicNode n, double t, ref double maxChange)
        {
            if (double.IsNaN(n.Temperature) && !double.IsNaN(t)) maxChange = double.MaxValue;
            else if (!double.IsNaN(n.Temperature) && !double.IsNaN(t)) maxChange = Math.Max(maxChange, Math.Abs(t - n.Temperature));
            n.Temperature = t;
        }

        public static double[] MoleFromComposition(SceneObject o)
        {
            if (o?.Composition == null) return null;
            int maxC = ComponentLibrary.MaxComponents;
            double[] n = new double[maxC]; double sum = 0; bool hasMolar = false;
            for (int i = 0; i < maxC; i++)
            {
                double w = (i < o.Composition.Count) ? o.Composition[i] : 0;
                if (w <= 0) continue;
                if (o.CompBasis == CompositionBasis.MassPercent)
                {
                    double m = (i < ComponentLibrary.Items.Count) ? ComponentLibrary.Items[i].MolarMass : 0;
                    if (m <= 0) continue;
                    n[i] = w / m; hasMolar = true;
                }
                else { n[i] = w; hasMolar = true; }
                sum += n[i];
            }
            if (!hasMolar || sum <= 1e-12) return null;
            for (int i = 0; i < maxC; i++) n[i] /= sum;
            return n;
        }

        public static double MolarMassOf(double[] moleFractions)
        {
            double m = 0;
            for (int i = 0; i < moleFractions.Length && i < ComponentLibrary.Items.Count; i++) m += moleFractions[i] * ComponentLibrary.Items[i].MolarMass;
            return Math.Max(1e-9, m);
        }

        public static double[] MassFromMole(double[] mole)
        {
            double[] w = new double[mole.Length]; double sum = 0;
            for (int i = 0; i < mole.Length && i < ComponentLibrary.Items.Count; i++) { w[i] = mole[i] * ComponentLibrary.Items[i].MolarMass; sum += w[i]; }
            if (sum <= 1e-12) return null;
            for (int i = 0; i < w.Length; i++) w[i] /= sum;
            return w;
        }

        // TASK_16 (Р-1/В-1/Р-3): агрегация Э12 ≤1 сообщения на 60 подряд-тиков на (obj.Id,тип).
        public static class E12Agg
        {
            private sealed class St { public int LastTick; public int Streak; public double Max; public int Big; public int Nozzle; public string Name; }
            private static readonly System.Collections.Generic.Dictionary<(int, int), St> Map = new System.Collections.Generic.Dictionary<(int, int), St>();
            private const int Window = 60;
            private const int Cap = 4096; // кап размера против утечек (Р-1)

            // Возвращает строку агрегата ровно на 60-м подряд-тике, иначе null. Крупные считает в M,
            // но НЕ печатает их здесь (крупные печатает вызывающий как в r51).
            public static string Report(int id, int type, string name, int nozzle, double absDp, int tick)
            {
                const double big = 1.0; // В-2: локальная константа
                var key = (id, type);
                if (!Map.TryGetValue(key, out var s))
                {
                    if (Map.Count >= Cap) Map.Clear();
                    s = new St { LastTick = tick - 1, Streak = 0, Max = 0, Big = 0, Nozzle = nozzle, Name = name };
                    Map[key] = s;
                }
                if (tick != s.LastTick)
                {
                    s.Streak = (tick == s.LastTick + 1) ? s.Streak + 1 : 1; // пауза >1 тика → сброс (В-1)
                    s.LastTick = tick;
                    if (s.Streak == 1) { s.Max = 0; s.Big = 0; }
                }
                if (absDp > s.Max) s.Max = absDp;
                if (absDp > big) s.Big++;
                s.Nozzle = nozzle; s.Name = name;
                if (s.Streak >= Window)
                {
                    string nm = name ?? ""; if (nm.Length > 60) nm = nm.Substring(0, 60); // Р-2: ≤~200 симв.
                    var line = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "Э12-АГРЕГ: «{0}» {1} тиков: штюцер #{2}, макс |ΔP| {3:0.0000} бар, крупных {4} (>1,0 бара)",
                        nm, s.Streak, s.Nozzle, s.Max, s.Big);
                    s.Streak = 0; s.Max = 0; s.Big = 0;
                    return line;
                }
                return null; // Р-3: без срабатывания/до 60 — ничего не печатать
            }
        }

        // R57-4 (ТЗ-Блок 2): агрегация событий перелива ≤1 сообщения на 60 подряд-тиков на объект
        // (по образцу E12Agg: статический словарь, кап 4096, пауза >1 тика → сброс streak).
        public static class OverflowAgg
        {
            private sealed class StO { public int LastTick; public int Streak; public double MaxExc; public double MaxFeed; public string Name; }
            private static readonly System.Collections.Generic.Dictionary<int, StO> Map = new System.Collections.Generic.Dictionary<int, StO>();
            private const int Window = 60;
            private const int Cap = 4096;

            /// <summary>Возвращает строку события ровно на 60-м подряд-тике переполнения, иначе null.</summary>
            public static string Report(int id, string name, double excessV, double feedVolS, int tick)
            {
                if (!Map.TryGetValue(id, out var s))
                {
                    if (Map.Count >= Cap) Map.Clear();
                    s = new StO { LastTick = tick - 1, Streak = 0, MaxExc = 0, MaxFeed = 0, Name = name };
                    Map[id] = s;
                }
                if (tick != s.LastTick)
                {
                    s.Streak = (tick == s.LastTick + 1) ? s.Streak + 1 : 1;
                    s.LastTick = tick;
                    if (s.Streak == 1) { s.MaxExc = 0; s.MaxFeed = 0; }
                }
                if (excessV > s.MaxExc) s.MaxExc = excessV;
                if (feedVolS > s.MaxFeed) s.MaxFeed = feedVolS;
                s.Name = name;
                if (s.Streak >= Window)
                {
                    string nm = name ?? ""; if (nm.Length > 60) nm = nm.Substring(0, 60);
                    var line = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "ПЕРЕЛИВ: «{0}» {1} тиков: уровень ≥ 100 %, избыток притока в реестре перелива {2:0.####} м³ (макс за окно), приток {3:0.####} м³/с — водослив не активен, избыток сжимает подушку и будет отведён при подключении перелива (донор-реестр)",
                        nm, s.Streak, s.MaxExc, s.MaxFeed);
                    s.Streak = 0; s.MaxExc = 0; s.MaxFeed = 0;
                    return line;
                }
                return null;
            }
        }
    }
}
// =============================================================================

