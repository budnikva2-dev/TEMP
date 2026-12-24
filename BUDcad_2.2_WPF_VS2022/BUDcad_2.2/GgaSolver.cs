

﻿


// ==============================================================================
// GgaSolver.cs — узловой метод давлений с квадратичными проводимостями
// (схема GGA / Todini — та, на которой работает EPANET)
//
// Семантика после v21 (ревью обновления ядра):
//  1. Физика квадратичная (Дарси-Вейсбах: dp = R·Q·|Q|); насос — закрытая форма
//     Q = 2d/(b + √(b²+4Rd)) — численно устойчива при d→0 (нет вычитания близких чисел).
//  2. Неизвестные — только давления (матрица K×K, SPD-структура); расходы выражаются явно.
//  3. Закрытая арматура: признак e.IsClosed (ActualOpen ≤ 0.001) — звено исключается из
//     расчёта (Q=0). Порог «R > 1e8» убран (ревью v21-B4): R = 8·ζ·ρ/(π²·d⁴) зависит от
//     диаметра, и «закрытие» ловило приоткрытые вентили/иглы на тонких трубах.
//  4. Якобиан: R_eff = min(R, ReffMax=1e8 с v28) страхует строки от сингулярности при R→∞ (v21-B3;
//     v28: кламп 1e6 завышал проводимость в сотни раз при приоткрытой арматуре и рвал серии
//     расходов — порт: 97% разброса при 4% открытия; 1e8 покрывает физический диапазон),
//     Math.Min(g, 1e9) страхует от сверхпроводимости; регуляризация диагонали 1e-12·pScale (v21-B2).
//  5. Возврат: converged && minOk — честный статус для строки состояния и статуса симуляции (v21-B1).
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Linq;

namespace TechScheme
{
    public static class GgaSolver
    {
        /// <summary>v55.3 (реестр п.83): опция клампа скорости потока 50 м/с — дефолт ВЫКЛ
        /// (эталоны не меняются; включать вручную при сверхскоростях в тонких трубах).</summary>
        public static bool ClampFlowSpeed50 = false;
        /// <summary>v42: трассировка итераций в diagnostics (стенд/диагностика, по умолчанию выключена).</summary>
        public static bool DebugTraces = false;
        /// <summary>v55.7 (реестр п.23): одноразовое предупреждение о кавитации по NPSH за сеанс.</summary>
        private static bool _npshtWarned;
        // v58.3.2 (М2): _npshtWarned — «один раз за СЕССИЮ», но не сбрасывается при смене сценария
        // (BeginSession), в отличие от _gasInvWarnedBy/_ejectorEntrWarnedBy (v55.17 п.99): после
        // первой кавитации второй сценарий с ДРУГИМ насосом молчал (тот же дефект «ANOM=938»).
        // Сброс добавлен в ResetSolverNotices — все одноразовые флаги обнуляются согласованно.
        // public static bool NpshtWarnedForTests => _npshtWarned; // (раскомментировать при эталоне)
        // v55.17 (реестр п.99): WARN-флаги — ПО ОБЪЕКТУ (HashSet по ObjId владельца ребра),
        // а не «один раз за сессию»: второй насос с кавитацией/второй эжектор с клампом больше не молчат.
        private static readonly System.Collections.Generic.HashSet<int> _gasInvWarnedBy = new System.Collections.Generic.HashSet<int>();
        private static readonly System.Collections.Generic.HashSet<int> _ejectorEntrWarnedBy = new System.Collections.Generic.HashSet<int>();
        /// <summary>v55.17 (реестр п.99): сброс одноразовых предупреждений (вызывается из BeginSession —
        /// статистика/флаги больше не переживают сценарии, «ANOM всего=938» Димы).</summary>
        public static void ResetSolverNotices()
        {
            lock (_gasInvWarnedBy) _gasInvWarnedBy.Clear();
            lock (_ejectorEntrWarnedBy) _ejectorEntrWarnedBy.Clear();
            _npshtWarned = false; // v58.3.2 (М2): кавитационный WARN сбрасывается вместе с остальными
        }
        // R37 (ревью QWEN P0-1): rEffFull — ЕДИНЫЙ источник эффективного сопротивления ОК
        // и его производной dR/ddpNet. Раньше edgeG считал проводимость как 1/(2·R·|q|) БЕЗ члена
        // |dp|·(dR/ddp)/R — якобиан занижен до 2.8×–7.2× в полосе ±1 % pScale (плато ε≈1,16 и
        // чередование статусов w38, лог Димы 19.11). Решение не искажает, страдает сходимость.
        // Возвращает (R_eff, dR_eff/ddpNet); для не-ОК — (R0, 0).
        public static (double R, double dR) ReffFull(double R0, bool isCheckValve, bool reversed, double dpNet, double leakRatio, double band)
        {
            if (!isCheckValve) return (R0, 0.0);
            double fwd = reversed ? -dpNet : dpNet;
            double x = fwd / band;
            double tanh2x = Math.Tanh(2.0 * x);
            double s = 0.5 * (1.0 + tanh2x);   // 0 — закрыт (утечка), 1 — открыт
            double l = Math.Max(1e-4, Math.Min(0.5, leakRatio));
            double R = R0 * (1.0 + (1.0 / (l * l) - 1.0) * (1.0 - s));
            double sech2 = 1.0 - tanh2x * tanh2x;
            double dFwd = reversed ? -1.0 : 1.0;
            // R_eff падает с ростом |fwd| (открытие клапана) — производная отрицательна в прямом
            // направлении (dfwd/ddpNet=+1) и положительна в обратном (dfwd/ddpNet=−1)
            double dR = -R0 * (1.0 / (l * l) - 1.0) * sech2 * dFwd / band;
            return (R, dR);
        }

        // TEMP-DIAG D97b (сносится при чистке D5): трассировка гейтов EdgeEval — кто зануляет Q
        public static class TempD97bTrace
        {
            public static List<string> Lines = new List<string>();
            public static void Begin(int owner, int m, double dpNet, double R0) { Lines.Clear(); Lines.Add(string.Format("begin m={0} owner={1} dpNet={2:0.######E+00} R0={3:0.######E+00}", m, owner, dpNet, R0)); }
            public static List<string> PadLines = new List<string>(); // v58.9.153 (К5): кросс-тик — Begin НЕ очищает PadLines
            public static bool PadLinesEnabled = false; // v58.9.154 (корректировка п.2): PadLines собирается ТОЛЬКО под флагом — иначе OOM/крэш тест-хоста на длинных прогонах (~70000 тиков × ~20 строк)
            public static void Push(string tag) { Lines.Add(tag); if (PadLinesEnabled) PadLines.Add(tag); } // v58.9.153 (К5) + флаг v58.9.154
            public static void End(double q, double g, double weirQ, double beta) { Lines.Add(string.Format("final Q={0:0.######E+00} G={1:0.######E+00} weirQ={2:0.######E+00} beta={3:0.####}", q, g, weirQ, beta)); }
        }

        public struct EdgeEvalRes { public double Q; public double G; public double DQdPin; public double WeirQ; public double BetaDiag; public double PHiDiag; public double PsatDiag; public bool BetaAppliedDiag; } // R38 (В.3) + TEMP-DIAG R39-2

        // R37 (ревью QWEN P0-1/P0-2, Э13): ЕДИНАЯ оценка звена — расход q, проводимость g и
        // асимметричный член dQ/dpIn (кавитация v35, NPSH v55.7). Один источник для функции
        // и якобиана — класс ошибок «function/якобиан расходятся» (Sm_11) исключён по построению.
        // Хронология формул сохранена (v32/v35/v36/v40/v43/v46/v55.x — комментарии в теле).
        // qOverrideG ≥ 0: пересчитать g для ЗАДАННОГО q (кламп скорости применяется вне закона).
        // qActEjector < 0: перекрёстная ссылка эжектора вне данного подграфа (блоки эжекции пропускаются).
        public static EdgeEvalRes EdgeEval(NetworkEdgeSpec e, double R0, double dpNet, double pIn,
            double reffMaxArg, double pScalePa, double qActEjector, bool activeEdge, bool wantG, double qOverrideG = double.NaN,
            double pOut = double.NaN, double headFull = double.NaN) // R39-2 (Р-10): pOut/headFull — для β-размыкания сифона
        {
            var res37 = new EdgeEvalRes();
            if (!activeEdge) { TempD97bTrace.Push("gate:inactive"); return res37; }
            // v58.4.5: известный НУЛЕВОЙ расход активной струи (кран ACT закрыт / только обратный
            // переток — см. QActOf) ⇒ подсоса нет: suc-ребро не даёт ни расхода, ни проводимости.
            // qActEjector = −1 — ссылка вне подграфа: suc-блок не рассматривается (прежнее поведение).
            // v58.9.76 (Дима П8а): точное сравнение с нулём обходилось малейшей утечкой.
            // Порог 1e-12; qActEjector = -1 — служебный признак «вне подграфа», НЕ ловим.
            if (e.EjectorActiveEdgeIdx >= 0 && qActEjector >= 0.0 && qActEjector <= 1e-12)
            {
                TempD97bTrace.Push("gate:ejector_zero qAct=" + qActEjector.ToString("0.######E+00"));
                res37.Q = 0.0;
                res37.G = 0.0;
                res37.DQdPin = 0.0;
                return res37;
            }
            // R39-2 (Р-10): β-размыкание сифона (решение владельца 25.11). Потеря прайма — паровая
            // пробка у верха трубы разрывает столб: ребро перестаёт передавать и подсасывающее
            // давление, и расход. Гладкий множитель по ВЕРХНЕМУ узлу ребра:
            //   x = (PsatPa − P_hi)/bandC; β = 0.5·(1+tanh(2x)); q_eff = (1−β)·q_full; G_eff = (1−β)·G_full + q_full·sech²(2x)/bandC
            // β→1 при P_hi ≪ Psat (разрыв), β→0 при P_hi ≫ Psat (прайм). Ячейка-книга Unprimed —
            // гистерезис margin+K тиков (state.PipeUnprimed/PipeUnprimeTicks, ведётся после решателя).
            // Применяется только к ЖИДКОСТНЫМ трубам (Density > 300) с заданным PsatPa.
            double betaCav43 = 0.0; double pHiCav43 = double.NaN;
            res37.BetaAppliedDiag = e.PsatPa > 0.0 && e.Density > 300.0;
            if (res37.BetaAppliedDiag)
            {
                pHiCav43 = (e.Za >= e.Zb) ? pIn : (double.IsNaN(pOut) ? pIn : pOut);
                const double bandCav43 = 1000.0; // Па — полоса перехода разрыва
                betaCav43 = 0.5 * (1.0 + Math.Tanh(2.0 * (e.PsatPa - pHiCav43) / bandCav43));
                if (e.Unprimed) betaCav43 = 1.0;
                betaCav43 = Math.Max(0.0, Math.Min(1.0, betaCav43));
            }
            res37.BetaDiag = betaCav43; res37.PHiDiag = pHiCav43; res37.PsatDiag = e.PsatPa;
            double reffMax = reffMaxArg > 0 ? reffMaxArg : 1e12;
            double reffCap = Math.Max(1e16, reffMax);
            double band37 = 0.01 * Math.Max(1e3, pScalePa);
            bool okReverse = e.IsCheckValve && ((e.CheckValveReversed ? -dpNet : dpNet) < 0);
            var rf37 = ReffFull(R0, e.IsCheckValve, e.CheckValveReversed, dpNet, e.CheckValveLeakageRatio, band37);
            double R = rf37.R, dRddp37 = rf37.dR;
            // v40/v43: кламп ReffMax НЕ применяется к обратному потоку через ОК (физическая утечка);
            // при срабатывании клампа R константен — производная нулевая
            if (!okReverse && R > reffCap) { R = reffCap; dRddp37 = 0.0; }

            if (!e.IsPump)
            {
                double qGen87 = Math.Sign(dpNet) * Math.Sqrt(Math.Abs(dpNet) / R);
                // v55.11 (реестр п.87): кламп расхода ГАЗА на границе Tank/Sep по инвентарю подушки —
                // «выдуть больше, чем есть» запрещено (иначе P падает до пола за тик
                // и обратный поток с составом стока задувает воду в ёмкость)
                if (e.GasInvLimitQ > 0)
                {
                    bool isOut87 = e.GasInvAtA ? (qGen87 > 0) : (qGen87 < 0);
                    if (isOut87 && Math.Abs(qGen87) > e.GasInvLimitQ)
                    {
                        lock (_gasInvWarnedBy) if (!_gasInvWarnedBy.Contains(e.OwnerObjId))
                        {
                            _gasInvWarnedBy.Add(e.OwnerObjId);
                            SessionLog.Write($"ЕМКОСТЬ: расход газа ограничен инвентарём подушки — {e.GasInvLimitQ * 3600:0.#} м³/ч (сеть требует больше — кламп)");
                        }
                        qGen87 = Math.Sign(qGen87) * e.GasInvLimitQ;
                    }
                }
                double qUnc87 = Math.Sign(dpNet) * Math.Sqrt(Math.Abs(dpNet) / R); // до клампа инвентаря
                res37.Q = qGen87;

                // R38 (В.3): ребро-водослив — гейт приёмника танх-сатуратором R37 по знаковому dpNet:
                // приёмник, давящий выше кромки, закрывает водослив плавно (W13/(г): 3-барный источник
                // держит кромку закрытой — К3). Производная входит в G симметрично, Q согласует решатель.
                double gWeir40 = 0.0; // R40-2 (A3): проводимость гейта — отдельно, комбинируется ДО клампа 1e9
                if (e.WeirSign != 0 && e.WeirQPot > 0)
                {
                    double xW38 = 2.0 * e.WeirSign * dpNet / band37;
                    double tW38 = Math.Tanh(xW38);
                    double gateW38 = Math.Max(0.0, tW38);
                    res37.WeirQ = e.WeirSign * e.WeirQPot * gateW38;
                    res37.Q += res37.WeirQ;
                    gWeir40 = e.WeirQPot * (2.0 / band37) * (1.0 - tW38 * tW38); // R40-2 (A3): не теряется при Min(g87,1e9)
                }
                // R40-2 (A1/A2): β-размыкание — РОВНО ОДИН раз на ребро и ДО любого раннего возврата:
                // Q(wantG=false) == Q(wantG=true) на том же P (тождество функции и якобиана).
                double qFull43 = res37.Q; // R40-2: полный (до β) расход ребра — для β-члена производной
                if (betaCav43 > 0.0)
                {
                    res37.Q = (1.0 - betaCav43) * qFull43;
                    res37.WeirQ = (1.0 - betaCav43) * res37.WeirQ;
                }
                if (!wantG && double.IsNaN(qOverrideG))
                {
                    TempD97bTrace.Push(string.Format("end-q R={0:0.######E+00} dpNet={1:0.######E+00} qGen={2:0.######E+00} weirQ={3:0.######E+00} beta={4:0.####} gasLim={5:0.###E+00} unprimed={6} dens={7:0.#} pump={8} dpMax={9:0.###E+00} ejIdx={10} okRev={11} cv={12} closed={13}",
                        R, dpNet, qGen87, res37.WeirQ, betaCav43, e.GasInvLimitQ, e.Unprimed, e.Density, e.IsPump, e.PumpMaxDpPa, e.EjectorActiveEdgeIdx, okReverse, e.IsCheckValve, e.IsClosed));
                    return res37;
                }
                double qG87 = double.IsNaN(qOverrideG) ? qGen87 : qOverrideG;
                double qMin87 = 1e-7 * Math.Sqrt(pScalePa / Math.Max(1e-12, R0));
                // R37 (P0-1): честная производная квадратичного закона с R_eff(dp):
                // dq/ddp = (1/(2·R·|q|))·(1 − dpNet·(dR/ddp)/R); в полосе ОК фактор > 1 —
                // проводимость к открытию клапана повышенная (и была занижена до R37).
                // R37-фикс (Э13): du/ddp = sign(dp) → фактор с ЗНАКОВЫМ dpNet
                double factor37 = 1.0 - dpNet * dRddp37 / R;
                if (factor37 < 0.0) factor37 = 0.0;
                double g87 = factor37 / (2.0 * R * Math.Max(Math.Abs(qG87), qMin87));
                // v55.11 (реестр п.87): в зоне газового клампа расход фиксирован инвентарём —
                // проводимость к давлению подавлена; v55.17 (п.93): гладкий спад в полосе 2 % лимита
                if (e.GasInvLimitQ > 0)
                {
                    bool isOut87g = e.GasInvAtA ? (qUnc87 > 0) : (qUnc87 < 0);
                    if (isOut87g && Math.Abs(qUnc87) > e.GasInvLimitQ)
                    {
                        double xE93 = (Math.Abs(qUnc87) - e.GasInvLimitQ) / Math.Max(1e-12, 0.02 * Math.Max(e.GasInvLimitQ, 1e-9));
                        g87 /= (1.0 + xE93 * xE93);
                    }
                }
                res37.G = Math.Min(g87 + gWeir40, 1e9); // R40-2 (A3): гейт-член скомбинирован ДО клампа
                // R39-2 (Р-10): β-член производной в G (диагональ верхнего узла):
                // dq_eff/dP_hi = (1−β)·dq_full/dP_hi + q_full·sech²(2x)/bandC.
                // R39-2.1: ТОЛЬКО диагональ верхнего узла (верхний A — член в G; верхний B — опущен).
                // R40-2 (A1/A2): Q/WeirQ уже редуцированы выше (один раз); здесь правится только G.
                if (betaCav43 > 0.0)
                {
                    double gFull43 = res37.G;
                    double xCavG43 = (e.PsatPa - pHiCav43) / 1000.0;
                    double tSec43 = Math.Tanh(2.0 * xCavG43);
                    if (e.Za >= e.Zb)
                        res37.G = (1.0 - betaCav43) * gFull43 + qFull43 * (1.0 - tSec43 * tSec43) / 1000.0;
                    else
                        res37.G = (1.0 - betaCav43) * gFull43;
                }
                return res37;
            }

            // --- насос/эжектор: расход (Q-часть) ---
            double dpMax = Math.Max(0.0, e.PumpMaxDpPa);
            double qMax = Math.Max(1e-9, e.PumpMaxQ);
            // ПАКЕТ 63, Блок 2.3а (Дима 4.1, закон из пакета): эжектор подсасывает МОМЕНТОМ
            // рабочей струи, а не перепадом suc→out. Номинал характеристики всаса = K·q_act
            // (K — паспортный коэффициент эжекции q_пас/q_акт; UI: «реальные эжекторы 0.2–1.5»),
            // а НЕ PumpMaxFlow (насосный номинал, к эжектору отношения не имеющий). Номинал
            // ЗАМОРОЖЕН на тик полем EjectorEntrNomQ = K·q_act(прошлый тик, initQ) — вычисляется
            // в Solve на eff-копии (явный лаг, как посев initP; живая связь номинала с итерируемым
            // q_act рвёт сходимость Ньютона — замер 63: P8b/K1 «не сошлась»). Парабола
            // q=√((dpNet+dpMax_eff)/A) остаётся ДЕГРАДАЦИЕЙ по обязанности сжатия: при
            // P_out≈P_suc (нулевая обязанность) q_suc→K·q_act (максимум эжекции), при
            // обязанности = EjectorSuctionDpBar (ёмкость подъёма) q_suc→0. Форма A=R+dpMax/qNom²
            // сохранена — тождество функции/якобиана (R37) автоматом (A37q и A37 от одного qMax).
            // Первый тик (нет initQ/номинала) — прежний номинал PumpMaxQ; со 2-го тика — паспортная
            // эжекция (установление режима — с тика 2, как в замере 62). Скейлинг ёмкости подъёма
            // по струе (qNom24=PumpMaxQ — проектный расход струи) и все гейты не тронуты: струя выкл
            // (qActEjector≤1e-12→Q=0, v58.4.5), абсолютное противодавление (EjectorMaxBackpressurePa,
            // ПРАВКА 90 П8в), реверс (dpNet<−dpMax), фазовый запрет (П9е). РАНЕЕ (ΔP-driven): номинал
            // PumpMaxQ=100 м³/ч давал A=1e3+5e4/(0.0278²)=6.5e7 — при обязанности 0.4986 бар из 0.5
            // (сопротивление выхлопной линии) остаток 140 Па → q_suc=5.34 м³/ч = 0.8 % от паспортного
            // K·q_act=671 м³/ч (замер 62: u_масс=2.9e-4 против нормы 0.2–1.0 — в ~1000 раз; Дима 4.1).
            if (e.EjectorActiveEdgeIdx >= 0 && e.EjectorEntrNomQ > 0)
                qMax = Math.Max(1e-9, e.EjectorEntrNomQ); // 2.3а: номинал = замороженная характеристика K·q_act
            // v58.9.74 (Дима П9е, решение владельца): газовая машина не качает жидкость.
            // Порог штатный: Beta > 0.5 = газ. При неизвестной фазе (NaN) НЕ запрещаем —
            // иначе сцены без состава потеряли бы расход. Конвенция Q=0/G=0 как у
            // существующей блокировки обратного перепада выше напора.
            if (e.GasMachine && e.EjectorPhaseForbid && !double.IsNaN(e.SuctionBeta) && e.SuctionBeta >= 0.0 && e.SuctionBeta < 0.5) // ПРАВКА 90 (П8в п.12): флаг фазового запрета — только эжектору снимаемый, компрессор всегда true
            {
                TempD97bTrace.Push("gate:gas_machine");
                res37.Q = 0.0;
                res37.G = 0.0;
                res37.DQdPin = 0.0;
                return res37;
            }
            // v55.13 (реестр п.24): контроль ΔP всаса эжектора — эжекция работает только при
            // активной струе: dP_eff = EjectorSuctionDpBar·min(1, (q_act/q_ном)²)
            if (e.EjectorActiveEdgeIdx >= 0 && qActEjector >= 0)
            {
                double qNom24 = Math.Max(1e-9, e.PumpMaxQ);
                dpMax *= Math.Min(1.0, (qActEjector / qNom24) * (qActEjector / qNom24));
            }
            // v58.4.1: мёртвое ребро-насос — ни расхода, ни проводимости. Два случая:
            //   1) насос остановлен/сорван (dpMax<=0) и перепад не прямой (dpNet<=0) — обратной
            //      серии нет, узлы всаса/напора через мёртвый насос не связываются;
            //   2) обратный перепад больше напора (dpNet < -dpMax) — насос не прокачивает против себя.
            // Прежде в (2) ниже по коду получалось Q=0 при G→1e9 (пол проводимости параболы на
            // qG≈0) — ложная жёсткая связь узлов. Тождество функции и якобиана сохранено: Q=0
            // возвращается и при wantG=false, G=0 — при wantG=true.
            // Прямой свободный ход остановленного насоса (dpMax<=0, dpNet>0, v34) НЕ затронут.
            // v58.9.47 (П5а/П5б, решение владельца): остановленный насос — ПАССИВНАЯ ПРОТОЧНАЯ
            // ЧАСТЬ, не жёсткий обратный клапан. Прежнее G=0 делало узел неактивным
            // (nodeG=0 && capG=0) и замораживало давление тупика на начальном guess
            // (замер Димы: Рв=1.05, Рвых=1.37/1.2/1.15/1.1 вместо потенциала КРТ 16 бар).
            // Обратный поток через остановленный насос физически реален; его запирает
            // обратный клапан, который ставит пользователь (П5в — Дима это подтвердил).
            // Блокировка обратного перепада выше напора оставлена ТОЛЬКО для работающего насоса.
            if (dpMax > 0.0 && dpNet < -dpMax)
            {
                TempD97bTrace.Push("gate:pump_reverse dpNet=" + dpNet.ToString("0.###E+00") + " dpMax=" + dpMax.ToString("0.###E+00"));
                res37.Q = 0.0;
                res37.G = 0.0;
                res37.DQdPin = 0.0;
                return res37;
            }
            // ПРАВКА 90 (П8в п.10, решение владельца): предельное противодавление эжектора —
            // АБСОЛЮТНЫЙ порог на выходе (Pa): выше лимита всас не тянет. Гейт по образцу проверки
            // выше (Q=G=DQdPin=0), порог — из поля; 0 = не задано (сорыв только по ΔP всаса, п.24).
            if (dpMax > 0.0 && e.EjectorMaxBackpressurePa > 0.0 && !double.IsNaN(pOut) && pOut > e.EjectorMaxBackpressurePa)
            {
                TempD97bTrace.Push("gate:ejector_backp");
                res37.Q = 0.0;
                res37.G = 0.0;
                res37.DQdPin = 0.0;
                return res37;
            }
            double q37 = 0.0;

            double qPreCav37 = 0.0;
            bool cavApplied37 = false, npshBound37 = false, entrBound37 = false;
            double fCav37 = 1.0;
            double dFdPinCav37 = 0.0, dqNpshtDpIn37 = 0.0;
            if (dpMax <= 0.0)
            {
                // v58.9.47: пускатель ВЫКЛ — пассивная проточная часть в ОБЕ стороны.
                // Сопротивление улитки R из сборки, знак по перепаду.
                q37 = Math.Sign(dpNet) * Math.Sqrt(Math.Abs(dpNet) / R);
            }
            else
            {
                // v58.9.134 (решение владельца): кламп проротации СНЯТ.
                // Он фиксировал расход и разрывал связь давлений: ребро переставало
                // соблюдать свою характеристику (q=5,02 против 6,83 при dpNet=2,6 бар).
                // Парабола сама даёт конечное самосогласованное решение — расход
                // растёт как корень из перепада. Напор за номиналом уходит в минус
                // (турбинный режим); в выноске это показывает индикатор v58.9.133.
                double A37q = R + dpMax / (qMax * qMax);
                double dNetQ = dpNet + dpMax;
                if (dNetQ > 0)
                {
                    q37 = Math.Sqrt(dNetQ / A37q);
                }
            }
            // v58.3.2 (К2, согласование узлов вокруг остановленного насоса): при dpMax=0 (останов)
            // насос — ЖЁСТКИЙ ОБРАТНЫЙ КЛАПАН: серия «всас→насос→напор» для ОБРАТНОГО потока
            // разрывается. Прежде: ребро насоса при dpNet<0 давало q=0, а примыкающие Труба-95/97
            // «тянули» ~3830 м³/ч обратным потоком (несогласованность узлов, iters=100) — дисбаланс
            // узлов всаса/напора шёл в ёмкость (драйвер развала К1). Теперь при q=0 И dpNet<0
            // ребро получает R→1e12 (как при останове в BuildNetwork) — обратная серия разомкнута
            // для всех трёх рёбер согласованным образом: чистое вычисление q37 не меняется (q=0),
            // меняется проводимость G и вклад ребра в якобиан/баланс узлов.
            // v58.4.1: ветка стала недостижимой — случай (dpMax<=0 && dpNet<=0) отсекается ранним
            // возвратом выше (Q=G=DQdPin=0); оставлена как страховка при будущих правках замыкания.
            // v58.9.124 (В24): ветка удалена. Она была помечена недостижимой (v58.4.1),
            // но после v58.9.47 (пассивная проточная часть со знаком по перепаду) ОЖИЛА:
            // при dpMax=0 и dpNet<0 имеем q37<0, условие выполнялось, R обваливался до 1e12
            // и давление узла замерзало — против решения владельца о пассивной улитке.
            // Обратный поток через остановленный насос физически реален; его запирает
            // обратный клапан пользователя (П5в).
            // v35 (ревью 1.1): кавитационный кламп гасит подачу НИЖЕ порога (интервал 20 кПа ниже
            // PumpCavPa). R37 (P0-2): запоминаем производную f'(pIn) = 1/20кПа для асимметричного члена
            if (q37 > 0 && e.PumpCavPa > 0 && pIn < e.PumpCavPa)
            {
                fCav37 = Math.Max(0.0, Math.Min(1.0, 1.0 + (pIn - e.PumpCavPa) / 20e3));
                if (fCav37 < 1.0)
                {
                    cavApplied37 = true;
                    qPreCav37 = q37;
                    if (fCav37 > 0) dFdPinCav37 = 1.0 / 20e3;
                }
                q37 *= fCav37;
            }
            // v55.7 (реестр п.23): NPSH — кривая NPSHr(Q) = Base + K·Q² (м); NPSHa = (p_всаса − Psat)/(ρ·g).
            // NPSHa ≤ Base — срыв подачи (q=0); иначе подача ограничена корнем NPSHr = NPSHa.
            if (q37 > 0 && e.PumpNpshtEnabled && e.PumpNpshtRhoKgM3 > 1.0)
            {
                double npsha23 = (Math.Max(0.0, pIn) - e.PumpNpshtPsatPa) / (e.PumpNpshtRhoKgM3 * 9.81);
                if (npsha23 <= e.PumpNpshtBaseM)
                {
                    if (!_npshtWarned)
                    {
                        _npshtWarned = true;
                        SessionLog.Write($"НАСОС «{e.ConnName}»: NPSH доступно {npsha23:0.0#} м < базового {e.PumpNpshtBaseM:0.#} м — срыв подачи (кавитация)");
                    }
                    q37 = 0.0;
                }
                else if (e.PumpNpshtCurveK > 1e-12)
                {
                    double qNpsht23 = Math.Sqrt((npsha23 - e.PumpNpshtBaseM) / e.PumpNpshtCurveK) / 3600.0;
                    if (q37 > qNpsht23)
                    {
                        if (!_npshtWarned)
                        {
                            _npshtWarned = true;
                            SessionLog.Write($"НАСОС «{e.ConnName}»: NPSH доступно {npsha23:0.0#} м < NPSHr({q37 * 3600:0.#})={e.PumpNpshtBaseM + e.PumpNpshtCurveK * Math.Pow(q37 * 3600.0, 2):0.##} м — подача ограничена {qNpsht23 * 3600:0.#} м³/ч");
                        }
                        q37 = qNpsht23;
                        npshBound37 = true;
                        // R37 (P0-2): dqNPSH/dpIn = 1/(2·K·3600²·q·ρ·g) — асимметричный член якобиана
                        dqNpshtDpIn37 = 1.0 / (2.0 * e.PumpNpshtCurveK * 3600.0 * 3600.0 * Math.Max(qNpsht23, 1e-12) * e.PumpNpshtRhoKgM3 * 9.81);
                    }
                }
            }
            // v55.14 (реестр п.42): КОЭФФИЦИЕНТ ЭЖЕКЦИИ — q_пас ≤ K·q_акт; кламп только когда
            // ЭЖЕКЦИЯ ТЯНЕТ (dpNet < 0) и только при активной эжекции (f > 0.05)
            if (q37 > 0 && dpNet < 0 && e.EjectorEntrainmentRatio > 0 && e.EjectorActiveEdgeIdx >= 0 && qActEjector >= 0)
            {
                double qNom42 = Math.Max(1e-9, e.PumpMaxQ);
                double f42 = Math.Min(1.0, (qActEjector / qNom42) * (qActEjector / qNom42));
                if (f42 > 0.05)
                {
                    double qLim42 = e.EjectorEntrainmentRatio * qActEjector;
                    if (q37 > qLim42)
                    {
                        lock (_ejectorEntrWarnedBy) if (!_ejectorEntrWarnedBy.Contains(e.OwnerObjId))
                        {
                            _ejectorEntrWarnedBy.Add(e.OwnerObjId);
                            SessionLog.Write($"ЭЖЕКТОР: расход всаса ограничен коэффициентом эжекции K={e.EjectorEntrainmentRatio:0.##} — {qLim42 * 3600:0.#} м³/ч (сеть требует {q37 * 3600:0.#} м³/ч при струе {qActEjector * 3600:0.#} м³/ч)");
                        }
                        q37 = qLim42;
                        entrBound37 = true;
                    }
                }
            }
            // R37 (P0-2): асимметричный член dQ/dpIn — по ЗАКРЕПЛЯЮЩЕМУ клампу (последнему):
            // NPSH-граница даёт dq/dpIn кривой; иначе кавитационный фактор q0·f'
            if (npshBound37) res37.DQdPin = dqNpshtDpIn37;
            else if (!entrBound37 && cavApplied37) res37.DQdPin = qPreCav37 * dFdPinCav37;
            res37.Q = q37;

            // --- насос/эжектор: проводимость (G-часть) ---
            if (!wantG && double.IsNaN(qOverrideG)) return res37;
            double qG37 = double.IsNaN(qOverrideG) ? q37 : qOverrideG;
            if (dpMax <= 0.0)
            {
                // v36 (ревью 8): пол проводимости как у труб — qMin по pScalePa/R0
                double qMinP = 1e-7 * Math.Sqrt(pScalePa / Math.Max(1e-12, R0));
                double gP37 = 1.0 / (2.0 * R * Math.Max(qG37, qMinP));
                // R37 (P0-1): член dR/ddpNet — тот же, что у труб
                double factorP37 = 1.0 - dpNet * dRddp37 / R;
                if (factorP37 < 0.0) factorP37 = 0.0;
                res37.G = Math.Min(gP37 * factorP37, 1e9);
                return res37;
            }
            double A37 = R + dpMax / (qMax * qMax);
            // v58.9.134: зажим снят и в якобиане — проводимость аналитическая по всей
            // параболе, иначе якобиан разошёлся бы с расходом. qNoClamp37 СОХРАНЁН:
            // его читают лимиты NPSH и эжекции ниже. qLim37 больше не нужен.
            double qNoClamp37 = Math.Sqrt(Math.Max(0.0, dpNet + dpMax) / A37);
            double gPump37;
            {
                // R37-фикс (Э13): q = q0(dp)·f(pIn) → ∂q/∂dpNet = f·dq0/ddpNet = f/(2A·q0);
                // знаменатель — ДО кавитационного фактора, множитель f — после (без двойного счёта)
                double qDenom37 = qG37;
                if (cavApplied37 && dFdPinCav37 > 0)
                    qDenom37 = double.IsNaN(qOverrideG) ? qPreCav37 : qOverrideG / Math.Max(1e-12, fCav37);
                gPump37 = Math.Min(1.0 / (2.0 * A37 * Math.Max(qDenom37, 1e-9)), 1e9);
            }
            // R37 (P0-1): член dR/ddpNet для параболы: dq/ddp = (1/(2A√dNet))·(1 − dNet·(dR/ddp)/A)
            if (dRddp37 != 0.0)
            {
                double dNetG = dpNet + dpMax;
                double factorA37 = 1.0 - dNetG * dRddp37 / A37;
                if (factorA37 < 0.0) factorA37 = 0.0;
                gPump37 *= factorA37;
            }
            // v45 (лог #36, замечание технолога п.5): кавитационный кламп отражаем в якобиане.
            // R37 (P0-2): точный множитель f (было max(f, 0.05) — расхождение с функцией q·f)
            if (qG37 > 0 && e.PumpCavPa > 0 && pIn < e.PumpCavPa)
            {
                double fG37 = Math.Max(0.0, Math.Min(1.0, 1.0 + (pIn - e.PumpCavPa) / 20e3));
                gPump37 *= fG37;
            }
            // v55.7 (реестр п.23): NPSH-кламп отражаем в якобиане (гладкий спад в зоне ограничения)
            if (qG37 > 0 && e.PumpNpshtEnabled && e.PumpNpshtRhoKgM3 > 1.0)
            {
                double npsha23g = (Math.Max(0.0, pIn) - e.PumpNpshtPsatPa) / (e.PumpNpshtRhoKgM3 * 9.81);
                if (npsha23g <= e.PumpNpshtBaseM) gPump37 *= 0.05;
                else if (e.PumpNpshtCurveK > 1e-12)
                {
                    double qNpsht23g = Math.Sqrt((npsha23g - e.PumpNpshtBaseM) / e.PumpNpshtCurveK) / 3600.0;
                    if (qNoClamp37 > qNpsht23g)
                    {
                        double xN23g = (qNoClamp37 - qNpsht23g) / Math.Max(1e-12, 0.02 * Math.Max(qNpsht23g, 1e-9));
                        gPump37 /= (1.0 + xN23g * xN23g);
                    }
                }
            }
            // v55.14 (реестр п.42): лимит коэффициента эжекции отражаем в якобиане (гладкий спад)
            if (qG37 > 0 && dpNet < 0 && e.EjectorEntrainmentRatio > 0 && e.EjectorActiveEdgeIdx >= 0 && qActEjector >= 0)
            {
                double qNom42g = Math.Max(1e-9, e.PumpMaxQ);
                double f42g = Math.Min(1.0, (qActEjector / qNom42g) * (qActEjector / qNom42g));
                if (f42g > 0.05)
                {
                    double qLim42g = e.EjectorEntrainmentRatio * qActEjector;
                    if (qNoClamp37 > qLim42g)
                    {
                        double xE42 = (qNoClamp37 - qLim42g) / Math.Max(1e-12, 0.02 * Math.Max(qLim42g, 1e-12));
                        gPump37 /= (1.0 + xE42 * xE42);
                    }
                }
            }
            res37.G = gPump37;
            return res37;
        }

        /// <summary>v58.3.3 (К1-дефект): ёмкостный член с потолком шага — размерность ВОССТАНОВЛЕНА.
        /// Прежний член: capG·(P−P0) [м³/с]. v58.3.2 клампил только ΔP [Па] — БЕЗ множителя capG:
        /// в F попадали паскали вместо м³/с (дисбаланс с рёбрами Q в разы), якобиан (диагональ
        /// capG) не соответствовал члену, а CapSink=ΔP·3600 выдавал «м³/ч», на деле паскали×3600.
        /// Правильно: клампить ДЕЛЬТУ, но домножать на capG — тогда | член | = capG·min(|ΔP|, stepPa).
        /// Согласовано с якобианом ∂/∂P = capG (внутри полосы клампа; на границе — 0, но пол
        /// диагонали 1e-12·pScale страхует строку). При обычных шагах член тождествен прежнему
        /// C·(P−P0)/Δt (эталоны не меняются); при развале драйвера (ΔP=183 бар за тик) член
        /// ограничен capG·stepPa — ёмкость физически не может «проесться» за один тик.</summary>
        private static double CapTerm71(double capG, double p, double p0, double stepPa)
        {
            if (capG <= 0 || stepPa <= 0 || double.IsNaN(stepPa)) return 0.0; // нет ёмкости/статика — член нулевой как раньше
            double raw = p - p0;
            return capG * Math.Max(-stepPa, Math.Min(stepPa, raw));
        }

        public static bool Solve(
            List<int> nodeIdx, List<int> edgeIdx,
            List<NetworkNodeSpec> specNodes, List<NetworkEdgeSpec> specEdges,
            HydraulicSettings settings,
            Dictionary<int, HydraulicNode> outNodes, Dictionary<int, HydraulicEdge> outEdges,
            List<string> diagnostics,
            ref int iterationsUsed, ref double scaledResidual,
            double[] initPBar = null, double[] initQ = null, NetworkDynState dyn = null) // v56 (п.106)
        {
            int N = nodeIdx.Count;
            if (N == 0) return true;
            int M = edgeIdx.Count;
            if (dyn == null) dyn = NetworkDynState.From(specNodes, specEdges); // v56 (п.106): фолбэк

            // v65 (п.106, этап 3): живой слой dyn перекрывает динамические поля снимков spec
            // (границы/R/IsClosed/Density/клампы/ζ). Локальные eff-копии (ShallowCopy) —
            // сам spec остаётся иммутабельным; решатель весь тик работает на живых значениях.
            {
                var effN65 = new List<NetworkNodeSpec>(specNodes.Count);
                for (int i65 = 0; i65 < specNodes.Count; i65++)
                {
                    var c65 = specNodes[i65].ShallowCopy();
                    if (i65 < dyn.IsBoundary.Length)
                    {
                        c65.IsBoundary = dyn.IsBoundary[i65]; c65.BoundaryP = dyn.BoundaryP[i65]; c65.Temperature = dyn.Temperature[i65];
                        if (dyn.MoleFractions != null && i65 < dyn.MoleFractions.Length) c65.MoleFractions = dyn.MoleFractions[i65];
                        if (dyn.CapacityM3PerBar != null && i65 < dyn.CapacityM3PerBar.Length) c65.CapacityM3PerBar = dyn.CapacityM3PerBar[i65]; // R40-3 (A5): живая ёмкость — capG/CAPDIAG строятся от неё
                    }
                    effN65.Add(c65);
                }
                specNodes = effN65;
                var effE65 = new List<NetworkEdgeSpec>(specEdges.Count);
                for (int i65 = 0; i65 < specEdges.Count; i65++)
                {
                    var c65 = specEdges[i65].ShallowCopy();
                    if (i65 < dyn.R.Length)
                    {
                        c65.R = dyn.R[i65]; c65.Density = dyn.Density[i65]; c65.DensityHyd = (dyn.DensityHyd != null && i65 < dyn.DensityHyd.Length) ? dyn.DensityHyd[i65] : double.NaN; c65.IsClosed = dyn.IsClosed[i65];
                        c65.GasInvLimitQ = dyn.GasInvLimitQ[i65]; c65.GasInvAtA = dyn.GasInvAtA[i65];
                        c65.ZetaArm = dyn.ZetaArm[i65]; c65.ZetaEq = dyn.ZetaEq[i65];
                        if (i65 < dyn.WeirQPot.Length) { c65.WeirQPot = dyn.WeirQPot[i65]; c65.WeirSign = dyn.WeirSign[i65]; } // R38 (В.3)
                        if (dyn.ColA != null && i65 < dyn.ColA.Length) { c65.ColA = dyn.ColA[i65]; c65.ColB = dyn.ColB[i65]; } // v2.3-п1.2: живой столб концов
                        if (i65 < dyn.PsatPa.Length) { c65.PsatPa = dyn.PsatPa[i65]; c65.Unprimed = dyn.Unprimed[i65]; } // R39-2 (Р-10)
                    }
                    effE65.Add(c65);
                }
                specEdges = effE65;
                // ПАКЕТ 63, Блок 2.3а: номинал характеристики эжекции K·q_act — ЗАМОРОЖЕН на тик
                // (initQ = потоки прошлого тика, глобальный индекс ребра; явный лаг). eff-копия —
                // спек не трогаем. Первый тик (нет initQ/NaN) — номинал не задан (EdgeEval — прежний
                // PumpMaxQ); закрытая ACT-ветка (q_act=0) — номинал 0 — ветка остаётся пассивной.
                for (int i63 = 0; i63 < effE65.Count; i63++)
                {
                    var c63 = effE65[i63];
                    if (c63.EjectorActiveEdgeIdx >= 0 && c63.EjectorEntrainmentRatio > 0)
                    {
                        double qAct063 = (initQ != null && c63.EjectorActiveEdgeIdx < initQ.Length && !double.IsNaN(initQ[c63.EjectorActiveEdgeIdx])) ? Math.Max(0.0, initQ[c63.EjectorActiveEdgeIdx]) : -1.0;
                        c63.EjectorEntrNomQ = (qAct063 > 1e-12) ? c63.EjectorEntrainmentRatio * qAct063 : -1.0;
                    }
                }
            }

            var local = new Dictionary<int, int>();
            for (int i = 0; i < N; i++) local[nodeIdx[i]] = i;

            // --- Узлы: давления и границы ---
            var isBoundary = new bool[N];
            var P = new double[N];
            double pMean = 0; int nb = 0;
            for (int i = 0; i < N; i++)
            {
                var s = specNodes[nodeIdx[i]];
                if (s.IsBoundary) { isBoundary[i] = true; P[i] = s.BoundaryP * 1e5; pMean += P[i]; nb++; }
                // TASK_18 (А-1, корень R37/R38_E12): initPBar индексируется ГЛОБАЛЬНЫМ индексом узла
                // spec.Nodes — читать его по локальному i компоненты нельзя (чужой узел/NaN →
                // старт с pMean и конденсатор тянет узел к чужому давлению: capP0=0.1 вместо
                // гидростатики 0.226 в сцене R38). Исправлено на nodeIdx[i].
                else P[i] = (initPBar != null) ? ((nodeIdx[i] < initPBar.Length && !double.IsNaN(initPBar[nodeIdx[i]])) ? initPBar[nodeIdx[i]] * 1e5 : double.NaN)
                                         : (!double.IsNaN(s.InitialP) ? s.InitialP * 1e5 : double.NaN); // v55.21 (п.106-этап 2); TASK_18: глобальный индекс
            }
            if (nb > 0) pMean /= nb;
            for (int i = 0; i < N; i++)
                if (!isBoundary[i] && double.IsNaN(P[i])) P[i] = nb > 0 ? pMean : 1e5;

            // Если граничных узлов нет вообще — уровень давления не определён физически.
            // Якорим первый внутренний узел на 1 бар и решаем относительно него.
            if (nb == 0)
            {
                for (int i = 0; i < N; i++)
                {
                    if (!isBoundary[i])
                    {
                        isBoundary[i] = true;
                        P[i] = 1e5;
                        diagnostics.Add("GGA: граничных узлов нет, узел " + specNodes[nodeIdx[i]].Key + " заанкерен на 1 бар.");
                        break;
                    }
                }
            }

            var innerIdx = new List<int>();
            for (int i = 0; i < N; i++) if (!isBoundary[i]) innerIdx.Add(i);

            // --- Ёмкостная динамика (Спринт 2б) ---
            // C_i [м³/бар] — ёмкость узла; G_cap = C_i·1e5/Δt — проводимость в м³/(с·Па).
            // P_prev — давление прошлого тика (из InitialP, бар).
            // Ёмкостный член C·dP/dt включается ТОЛЬКО в динамике (SimMode): в стационаре
            // P_init = среднее граничных, и G_cap тянет решение к нему вместо физического
            // (ревью v11-3: при G_cap >> 1/R стационар выдавал «среднее по границам»).
            bool useCapacity = settings.DynamicCapacity && settings.SimMode && settings.TimeStepSeconds > 0.01;
            // v28: единицы ёмкостной проводимости исправлены. Q = C·ΔP[бар]/Δt; в Па это
            // Q = C·ΔP[Па]/(1e5·Δt), т.е. G_cap = C/(1e5·Δt) [м³/(с·Па)]. Было C·1e5/Δt —
            // завышение в (1e5)² = 1e10 раз: ёмкость «замораживала» давление узла
            // (G_cap >> проводимостей рёбер), тик не двигал P ни на что.
            double capDt = useCapacity ? 1.0 / (1e5 * settings.TimeStepSeconds) : 0.0;
            var capG = new double[N];
            var capP0 = new double[N];
            if (useCapacity)
            {
                for (int i = 0; i < N; i++)
                {
                    if (isBoundary[i]) continue;
                    double c = specNodes[nodeIdx[i]].CapacityM3PerBar;
                    if (c <= 0) continue;
                    capG[i] = c * capDt;
                    // TASK_18 (А-1): та же ошибка индексации — capP0 обязан читаться по nodeIdx[i]
                    // (глобальный индекс), иначе конденсатор узла тянет P к чужому давлению.
                    capP0[i] = (initPBar != null) ? ((nodeIdx[i] < initPBar.Length && !double.IsNaN(initPBar[nodeIdx[i]])) ? initPBar[nodeIdx[i]] * 1e5 : P[i])
                                          : (!double.IsNaN(specNodes[nodeIdx[i]].InitialP) ? specNodes[nodeIdx[i]].InitialP * 1e5 : P[i]); // v55.21 (п.106-этап 2); TASK_18: глобальный индекс
                }
            }
            // v58.3.2 (К1): при useCapacity=false capStepPa остаётся нулевым — CapTerm71 даёт 0,
            // как и прежний член (capG=0) — поведение статики не меняется.

            // --- Рёбра ---
            var edges = edgeIdx.Select(i => specEdges[i]).ToArray();
            var ea = new int[M];
            var eb = new int[M];
            var R0 = new double[M];
            var head = new double[M];
            var colA = new double[M]; var colB = new double[M]; // v2.3-п1.2: столб ёмкостных концов (Па)
            var Q = new double[M];
            var Qprev = new double[M];
            var G = new double[M];
            var DQdPin = new double[M]; // R37 (P0-2): асимметричный кавитационный/NPSH член — для матрицы
            var activeEdge = new bool[M];

            for (int m = 0; m < M; m++)
            {
                var e = edges[m];
                ea[m] = local.ContainsKey(e.IndexA) ? local[e.IndexA] : -1;
                eb[m] = local.ContainsKey(e.IndexB) ? local[e.IndexB] : -1;
                R0[m] = Math.Max(1e-12, e.R);
                head[m] = (e.DensityHyd > 0 ? e.DensityHyd : e.Density) * settings.Gravity * (e.Zb - e.Za); // v58.9.157 (Ш2′b-ред.2): head — от ИНВЕНТАРНОЙ ρ (fallback потоковой)
                colA[m] = e.ColA; colB[m] = e.ColB; // v2.3-п1.2: столб концов (0 — не ёмкостный)
                // Исключаем ФАКТИЧЕСКИ закрытую арматуру (v21-B4): признак — IsClosed из BuildNetwork
                // (ActualOpen ≤ 0.001). Порог «R > 1e8» зависел от диаметра и рвал приоткрытые клапаны.
                activeEdge[m] = !e.IsClosed;
                Q[m] = (initQ != null) ? ((edgeIdx[m] < initQ.Length && !double.IsNaN(initQ[edgeIdx[m]])) ? initQ[edgeIdx[m]] : 0.0)
                                   : (!double.IsNaN(e.InitialQ) ? e.InitialQ : 0.0); // v55.21 (п.106-этап 2); TASK_18 (А-1): глобальный индекс ребра
                Qprev[m] = Q[m];
            }

            // Сторона звена — либо внутренний узел, либо фиксированное давление
            var aFixed = new bool[M]; var aFixedP = new double[M];
            var bFixed = new bool[M]; var bFixedP = new double[M];
            for (int m = 0; m < M; m++)
            {
                var e = edges[m];
                aFixed[m] = ea[m] < 0 || isBoundary[ea[m]];
                if (ea[m] < 0) aFixedP[m] = specNodes[e.IndexA].BoundaryP * 1e5;
                bFixed[m] = eb[m] < 0 || isBoundary[eb[m]];
                if (eb[m] < 0) bFixedP[m] = specNodes[e.IndexB].BoundaryP * 1e5;
            }

            // v2.3-п1.2: давление конца = подушка + столб ёмкостного конца (ColA/ColB, Па).
            // Столб — константа тика → производные не меняются; dpNet/EdgeEval/balanceNorm несут его автоматически.
            Func<int, double[], double> pa = (m, arr) => (ea[m] >= 0 ? arr[ea[m]] : aFixedP[m]) + colA[m];
            Func<int, double[], double> pb = (m, arr) => (eb[m] >= 0 ? arr[eb[m]] : bFixedP[m]) + colB[m];

            // v58.3.3 (К1, Д-Е-5а — задача 6.2): ПОТОЛОК ШАГА |dP/dt| ЁМКОСТИ ЗА ТИК.
            // Обратные потоки вокруг остановленного насоса давали ΔP=R·Q² (~183 бар при
            // 3830 м³/ч) за ОДИН тик — «земля» конденсатора capP0 рэтчетилась от большого P
            // предыдущего тика (0,05 → 133 022 бар за 10 тиков, тест 6.2). Физика: подушка за
            // тик меняет P не сильнее, чем сеть способна вкачать/выкачать объём: |P−P0| ≤
            // (Σq_edge·dt/C)·1e5 + 5 бар (запас на резкое сжатие). Член capG·(P−P0) в невязке
            // клампнут по этому потолку (CapTerm71, домножен на capG — размерность м³/с);
            // решатель не «проедает» ёмкость за тик, рэтчет capP0 физически невозможен.
            // При обычных шагах (≤5 бар) член тождествен прежнему C·(P−P0) — эталоны
            // обычной динамики не меняются. Границы не тронуты. v58.3.2 клампил ΔP без
            // множителя capG (дефект размерности — см. CapTerm71) — v58.3.3 восстановил.
            var capStepPa = new double[N];
            if (useCapacity)
            {
                // суммарная пропускная способность примыкающих рёбер (м³/с)
                var edgeCap = new double[N];
                for (int mCs = 0; mCs < M; mCs++)
                {
                    if (!activeEdge[mCs]) continue;
                    double qPotCs = Math.Sqrt(Math.Max(0.0, Math.Abs(pa(mCs, P) - pb(mCs, P) - head[mCs])) / R0[mCs]);
                    var eCs = edges[mCs];
                    if (eCs.GasInvLimitQ > 0) qPotCs = Math.Min(qPotCs, eCs.GasInvLimitQ); // кламп инвентаря подушки уже учтён
                    if (ea[mCs] >= 0 && !isBoundary[ea[mCs]]) edgeCap[ea[mCs]] += qPotCs;
                    if (eb[mCs] >= 0 && !isBoundary[eb[mCs]]) edgeCap[eb[mCs]] += qPotCs;
                }
                for (int iCs = 0; iCs < N; iCs++)
                {
                    double cCs = specNodes[nodeIdx[iCs]].CapacityM3PerBar;
                    if (isBoundary[iCs] || cCs <= 0) continue;
                    // dP_физ = ΔV/C = (Σq·dt)/C [бар] — шаг давления, достижимый за тик; +5 бар запас
                    capStepPa[iCs] = Math.Min(1e7, (edgeCap[iCs] * settings.TimeStepSeconds / cCs) * 1e5 + 5.0e5);
                }
            }

            // --- Масштабы для нормировки невязки ---
            double pScalePa = Math.Max(0.01 * 1e5,
                nodeIdx.Where(k => specNodes[k].IsBoundary)
                       .Select(k => Math.Abs(specNodes[k].BoundaryP))
                       .DefaultIfEmpty(1.0).Max() * 1e5);
            double qScale = 1e-3; bool boundaryPair = false;
            for (int m = 0; m < M; m++)
            {
                var e = edges[m];
                if (aFixed[m] && bFixed[m] && e.R > 1e-3 && !e.IsClosed)
                {
                    qScale = Math.Max(qScale, Math.Sqrt(Math.Abs(pa(m, P) - pb(m, P)) / R0[m]));
                    boundaryPair = true;
                }
            }
            if (!boundaryPair)
            {
                var rs = edges.Where(e => e.IsPipe && !e.IsClosed && e.R > 1e-3).Select(e => e.R).ToList();
                double typR = rs.Count > 0 ? rs.Average() : 1e6;
                // v30: почти закрытая арматура (R до 1e10+) раздувает среднее и сжимает масштаб
                // qRef до пыльных значений — допуск 1e-6 становится физически недостижимым.
                typR = Math.Max(1e3, Math.Min(1e8, typR));
                qScale = Math.Max(1e-3, Math.Min(1.0, Math.Sqrt(pScalePa / typR)));
            }
            // v28: ёмкостный член больше НЕ раздувает масштаб невязки. Раньше масштаб
            // включал G_cap·pScalePa (при C=0.01 м³/бар и Δt=1с это ~2e8 м³/с), и допуск 1e-6
            // разрешал дисбаланс порядка 200 м³/с: решатель признавал «сходимость» с расходами,
            // расходящимися по линиям в разы (симптом: 1615 / 146 / 800). qRef теперь только
            // физический масштаб; ёмкостный член C·dP/dt — законная динамика (накопление), а не
            // ошибка баланса, поэтому из нормы сходимости он исключён (в шаге Ньютона остаётся).
            double qRef = Math.Max(qScale, 2.0 * Q.DefaultIfEmpty(0).Max(q => Math.Abs(q)));

            // --- Эффективное сопротивление обратного клапана (конечное!) ---
            Func<int, double, double> rEff = (m, dpNet) =>
            {
                var e = edges[m];
                if (!e.IsCheckValve) return R0[m];
                double fwd = e.CheckValveReversed ? -dpNet : dpNet;
                // v46 (ревью B5): разрыв R_eff (R → R/l²) на нулевом перепаде заменён ГЛАДКИМ
                // сатуратором в полосе ±1% pScalePa: dQ/ddp непрерывен, Ньютон не дребезжит на
                // границе; предельные значения (полная утечка при закрытии) сохранены.
                double band = 0.01 * Math.Max(1e3, pScalePa);
                double x = fwd / band;
                double s = 0.5 * (1.0 + Math.Tanh(2.0 * x));   // 0 — закрыт (утечка), 1 — открыт
                double l = Math.Max(1e-4, Math.Min(0.5, e.CheckValveLeakageRatio));
                return R0[m] * (1.0 + (1.0 / (l * l) - 1.0) * (1.0 - s));
            };

            // v32: квадратичный закон СОХРАНЁН (физика точная, эталоны 1e-7 без искажений).
            // Главное — НЕ якобиан, а ПРОЕКЦИЯ шага в линейном поиске (ниже): Ньютон-шаг больше
            // не может ПЕРЕПРЫГНУТЬ ноль перепада ребра — именно перепрыгивание ползло в v30/v31
            // (осцилляция dp: +34e3 → −29.5e3 → …; невязка застревала на ~0.02–1 м³/ч; симптомы из
            // лога пользователя: «стагнация … (0 м³/с)», «не сошлось за 150 итераций», несогласованные
            // расходы по цепочке при 1% и 2% открытия арматуры). Пол проводимости в якобиане теперь
            // МИНИМАЛЬНЫЙ (qMin = 1e-7·sqrt(pScalePa/R)) — это только страховка сингулярности при q→0;
            // реальное «дотягивание» до нуля делает проекция шага.
            // Точный расход звена из квадратичного закона.
            // v35 (по разбору схемы технолога): центробежный насос — КВАДРАТИЧНАЯ характеристика
            // H(q) = H0·(1 − (q/qMax)²), а не линейная: dpNet = R·q² − H(q) →
            // q = √((dpNet + H0)/(R + H0/qMax²)). При dpNet ≤ −H0 расход нулевой: насос не может
            // поднять давление выше своего максимума (в v34 модель в этой зоне текла «как труба»).
            // v58.9.134: кламп перегрузки СНЯТ (разрывал связь давлений). Подача следует
            // параболе q = √((dpNet+H0)/A); напор за номиналом уходит в минус — турбинный режим.
            // PumpMinHeadPct в расчёте больше НЕ участвует. Прежняя формула qLim = qMax·√(1+k) —
            // насос не превращается в редуцирующий клапан, глубина проротации ограничена.
            // dpMax = 0 (пускатель ВЫКЛ) — жёсткий обратный клапан, как в v34.
            // v35 (ревью 1.1): кавитационный кламп гасит подачу НИЖЕ порога (интервал 20 кПа ниже
            // PumpCavPa); прежняя формула v34 душила подачу уже НА пороге и выше него.
            // v55.13 (реестр п.24): локальные индексы рёбер подграфа — перекрёстные ссылки
            // эжектора (suc-ребро читает фактический расход активного ребра)
            var edgeLocal24 = new Dictionary<int, int>();
            for (int m24 = 0; m24 < M; m24++) edgeLocal24[edgeIdx[m24]] = m24;
                        // R37 (ревью QWEN P0-1/P0-2, Э13): закон звена перенесён в ЕДИНУЮ функцию EdgeEval
            // (расход q + проводимость g + асимметричный кавитационный/NPSH член dQ/dpIn).
            // Лямбды edgeQ/edgeG/rEff v35–v55 сняты — расхождение function/якобиан исключено.
            // Перекрёстная ссылка эжектора: qAct активного ребра (−1 — вне подграфа).
            double QActOf(int mm)
            {
                var ej37 = edges[mm];
                if (ej37.EjectorActiveEdgeIdx < 0) return -1.0;
                // v58.4.5: активная струя — только ПРЯМОЙ поток (act→out). Обратный переток при
                // закрытом кране на линии ACT струи не даёт: qAct = 0 (прежде Math.Abs — подсос был).
                return edgeLocal24.TryGetValue(ej37.EjectorActiveEdgeIdx, out int mAct37) ? Math.Max(0.0, Q[mAct37]) : -1.0;
            }

// v30: линейная инициализация холодного старта (все расходы нулевые). Холодный старт с
            // P = среднему границ и Q = 0 «замораживал» ньютоновские шаги: глобальный пол потока
            // завышал проводимость «пустых» рёбер в сотни раз (для R=1e5 фиктивная проводимость 0.5
            // против истинной ~1e-2), и давление узлов ползло по паскалям — ручной расчёт заканчивался
            // «стагнацией… (0 м³/с)» при фактически верных расходах либо не сходился вовсе.
            // Линейная задача Q = dp/R решается точно и даёт давления, близкие к решению
            // квадратичного закона, — дальше Ньютон сходится за единицы итераций.
            bool coldStart = true;
            for (int m = 0; m < M; m++) if (Q[m] != 0.0) { coldStart = false; break; }
            if (coldStart)
            {
                var linNodeG = new double[N];
                for (int m = 0; m < M; m++)
                {
                    // v42: ребро-насос в ЛИНЕЙНОЙ задаче как труба R0 (1e3) — фальшивый шунт без учёта
                    // напора: искажает стартовые давления. Насос исключаем; стартовый расход даст edgeQ.
                    if (!activeEdge[m] || edges[m].IsPump) continue;
                    double cLin = 1.0 / R0[m];
                    if (!aFixed[m]) linNodeG[ea[m]] += cLin;
                    if (!bFixed[m]) linNodeG[eb[m]] += cLin;
                }
                var linActive = new bool[N]; int Kla = 0;
                for (int i = 0; i < N; i++)
                    if (!isBoundary[i] && linNodeG[i] > 0) { linActive[i] = true; Kla++; }
                if (Kla > 0)
                {
                    var aRowLin = new int[N];
                    for (int i = 0; i < N; i++) aRowLin[i] = -1;
                    int cl = 0;
                    for (int i = 0; i < N; i++) if (linActive[i]) aRowLin[i] = cl++;
                    var Jlin = new SparseMatrix(Kla);
                    var rhsLin = new double[Kla];
                    for (int m = 0; m < M; m++)
                    {
                        if (!activeEdge[m] || edges[m].IsPump) continue; // v42: насос не участвует в линейной задаче
                        double cLin = 1.0 / R0[m];
                        int raL = !aFixed[m] ? aRowLin[ea[m]] : -1;
                        int rbL = !bFixed[m] ? aRowLin[eb[m]] : -1;
                        if (raL >= 0) Jlin.Add(raL, raL, cLin);
                        if (raL >= 0 && rbL >= 0) Jlin.Add(raL, rbL, -cLin);
                        if (rbL >= 0) Jlin.Add(rbL, rbL, cLin);
                        if (rbL >= 0 && raL >= 0) Jlin.Add(rbL, raL, -cLin);
                        if (aFixed[m] && rbL >= 0) rhsLin[rbL] += cLin * pa(m, P);
                        if (bFixed[m] && raL >= 0) rhsLin[raL] += cLin * pb(m, P);
                    }
                    // v42: регуляризация линейной инициализации — ОТНОСИТЕЛЬНАЯ к проводимости
                    // сети, а не 1e-12·pScalePa (=1e-7 при границе 1 бар). При R=1.6e7 cLin=6.25e-8
                    // МЕНЬШЕ регуляризации: давление старта съезжало на 38 кПа вместо 100 кПа,
                    // трубы стартовали с обратным потоком, Ньютон зажимался проекцией шага
                    // (стагнация — симптомы замечаний технолога 1.1/1.4).
                    double cLinMax = 1e-12;
                    for (int m2 = 0; m2 < M; m2++)
                        if (activeEdge[m2] && !edges[m2].IsPump) cLinMax = Math.Max(cLinMax, 1.0 / R0[m2]);
                    for (int i = 0; i < Kla; i++) Jlin.Add(i, i, 1e-10 * cLinMax);
                    var pLin = SparseSolver.BiCGSTAB(Jlin, rhsLin, 1e-10, 2000);
                    if (pLin != null)
                    {
                        for (int i = 0; i < N; i++)
                            if (linActive[i]) P[i] = pLin[aRowLin[i]];
                        for (int m = 0; m < M; m++)
                        {
                            double dpNetL = activeEdge[m] ? pa(m, P) - pb(m, P) - head[m] : 0.0;
                            Q[m] = EdgeEval(edges[m], R0[m], dpNetL, pa(m, P), settings.ReffMax, pScalePa, QActOf(m), activeEdge[m], false, double.NaN, pb(m, P), head[m]).Q; // R39-2 (Р-10)
                        }
                    }
                }
            }

            // После линейной инициализации масштаб расходов уточняем по фактическим Q
            // (в порту это давало точный qRef для проверки допуска).
            qRef = Math.Max(qRef, 2.0 * Q.DefaultIfEmpty(0).Max(q => Math.Abs(q)));

            // Невязка узлового баланса (объектив линейного поиска)
            Func<double[], double> balanceNorm = arr =>
            {
                var F = new double[N];
                for (int m = 0; m < M; m++)
                {
                    if (!activeEdge[m]) continue;
                    double dpNet = pa(m, arr) - pb(m, arr) - head[m];
                    double q = EdgeEval(edges[m], R0[m], dpNet, pa(m, arr), settings.ReffMax, pScalePa, QActOf(m), activeEdge[m], false, double.NaN, pb(m, arr), head[m]).Q; // R39-2 (Р-10)
                    if (!aFixed[m]) F[ea[m]] += q;
                    if (!bFixed[m]) F[eb[m]] -= q;
                }
                // v33: в норму сходимости входит ПОЛНАЯ невязка (рёбра + ёмкостный член):
                // неявная точка достижима за счёт этого, Ньютон не «замирает» на рёберном
                // критерии (проблема v31), а перепрыгивание нуля dp по-прежнему исключено
                // проекцией шага (v32). Аккумуляция ёмкости при этом точная: сходимость
                // означает ΣQ + capG·(P−P0) ≈ 0, т.е. дисбаланс рёбер уходит в накопление.
                for (int i = 0; i < N; i++)
                    if (capG[i] > 0) F[i] += CapTerm71(capG[i], arr[i], capP0[i], capStepPa[i]); // v58.3.3 (К1): клампнутый ёмкостный член, размерность м³/с восстановлена
                double nrm = 0;
                for (int i = 0; i < N; i++)
                    if (!isBoundary[i]) nrm = Math.Max(nrm, Math.Abs(F[i]) / qRef);
                return nrm;
            };

            bool converged = false;
            double relax0 = Math.Max(0.05, Math.Min(1.0, settings.RelaxationFactor));
            int iter = 0;
            // v38 (ревью 4): буферы line search — ОДИН раз на Solve (v37 делал new double[N]
            // на каждую итерацию Ньютона; теперь и это убрано)
            double[] lineLambdas = new[] { 1.0, 0.5, 0.25, 0.125, 0.0625, 0.03125, 0.015625, 0.0078125 };
            double[] pT = new double[N];
            // v45 (лог #4/#26/#36): флаг однократного восстановления после провала BiCGSTAB
            bool coldRetried = false;

            for (iter = 0; iter < settings.MaxIterations; iter++)
            {
                // 1. Точные расходы и проводимости из текущих давлений
                for (int m = 0; m < M; m++)
                {
                    Qprev[m] = Q[m];
                    double dpNet = activeEdge[m] ? pa(m, P) - pb(m, P) - head[m] : 0.0;
                    var ev37 = EdgeEval(edges[m], R0[m], dpNet, pa(m, P), settings.ReffMax, pScalePa, QActOf(m), activeEdge[m], true, double.NaN, pb(m, P), head[m]); // R39-2 (Р-10)
                    Q[m] = ev37.Q;
                    // v55.3 (реестр п.83): опциональный кламп скорости 50 м/с — дефолт ВЫКЛ (эталоны не трогаются)
                    if (ClampFlowSpeed50)
                    {
                        double d83 = Math.Max(1e-6, edges[m].Diameter);
                        double qMax83 = 50.0 * Math.PI * d83 * d83 / 4.0;
                        if (Math.Abs(Q[m]) > qMax83) Q[m] = Math.Sign(Q[m]) * qMax83;
                    }
                    if (Q[m] != ev37.Q)
                    {
                        // кламп скорости изменил q — g пересчитываем для фактического q (единый источник)
                        var ev37g = EdgeEval(edges[m], R0[m], dpNet, pa(m, P), settings.ReffMax, pScalePa, QActOf(m), activeEdge[m], true, Q[m], pb(m, P), head[m]); // R39-2 (Р-10)
                        G[m] = ev37g.G; DQdPin[m] = ev37g.DQdPin;
                    }
                    else { G[m] = ev37.G; DQdPin[m] = ev37.DQdPin; }
                }

                // 2. Проверка сходимости: изменение расходов + баланс узлов
                double dQ = 0;
                for (int m = 0; m < M; m++)
                    if (activeEdge[m]) dQ = Math.Max(dQ, Math.Abs(Q[m] - Qprev[m]) / qRef);
                double balance = balanceNorm(P);
                scaledResidual = Math.Max(dQ, balance);
                // v27: сходимость признаётся и на первой итерации — тёплый старт может уже быть решением
                // (иначе на плато line search не улучшает и тик помечается «стагнацией» ложной).
                if (scaledResidual < settings.Tolerance) { converged = true; iter++; break; }
                // v30: абсолютный пол сходимости. Ручной расчёт заканчивался «GGA: стагнация …
                // (0 м³/с)» — решение физически сошлось до пыли, но нормированная невязка
                // balance/qRef не опускалась ниже допуска: qRef при холодном старте задаётся
                // масштабом sqrt(pScale/typR), и допуск становился недостижимым. Принимаем решение,
                // если рёберный дисбаланс И изменение расходов пренебрежимы в АБСОЛЮТНЫХ м³/с
                // (< 1e-5 м³/с ≈ 0.036 м³/ч) — это и есть гидравлическое решение.
                // v37 (ревью 5): мёртвые balanceAbs/dQabs удалены — абсолютный критерий
                // пересчитывается ниже в блоке стагнации (dQabs2).



                // 3. Активные узлы: у замороженных сумма проводимостей = 0
                var nodeG = new double[N];
                for (int m = 0; m < M; m++)
                {
                    if (G[m] <= 0) continue;
                    if (!aFixed[m]) nodeG[ea[m]] += G[m];
                    if (!bFixed[m]) nodeG[eb[m]] += G[m];
                }
                var active = new bool[N];
                int Ka = 0;
                for (int i = 0; i < N; i++)
                    if (!isBoundary[i] && (nodeG[i] > 0 || capG[i] > 0)) { active[i] = true; Ka++; }
                var aRow = new int[N];
                for (int i = 0; i < N; i++) aRow[i] = -1;
                int c = 0;
                for (int i = 0; i < N; i++) if (active[i]) aRow[i] = c++;

                if (Ka == 0)
                {
                    // v32: сеть без внутренних узлов (только границы) — степени свободы нет,
                    // расходы однозначны по перепадам граничных давлений (шаг 1 их уже вычислил).
                    // Это НЕ ошибка: прежде такое решение падало в «все связи разомкнуты» и
                    // помечало расчёт несошедшимся (эталоны 2/3/5/6 на чистом тесте это ловили).
                    converged = true;
                    iter++;
                    break;
                }

                // 4. Невязка и якобиан ТОЛЬКО активных узлов (границы исключены)
                var F = new double[Ka];
                for (int m = 0; m < M; m++)
                {
                    if (G[m] <= 0) continue;
                    if (!aFixed[m] && active[ea[m]]) F[aRow[ea[m]]] += Q[m];
                    if (!bFixed[m] && active[eb[m]]) F[aRow[eb[m]]] -= Q[m];
                }
                // v33: ёмкость снова в правой части — АККУМУЛЯЦИЯ давления между тиками.
                // Причина возврата (жалоба технолога на v32, п.2.1): с ёмкостью только в матрице
                // равновесие тика было строго рёберно-согласованным (ΣQ = 0) — ёмкость вообще
                // не наполнялась: расход в тупик с открытой линией 0 при дельте ~1 бар,
                // давление ёмкости «замирало» (3.94 бар и стоит). Неявная схема:
                // ΣQ + capG·(P−P0) = 0 — рёбра согласованы с ёмкостным стоком, а P ёмкости
                // двигается по накопленному притоку. Ползучесть v31 не вернётся: перепрыгивание
                // нуля dp исключено проекцией шага (v32), а сходимость теперь по ПОЛНОЙ невязке
                // (см. balanceNorm) — неявная точка достижима, рёберного замирания нет.
                for (int i = 0; i < N; i++)
                    if (capG[i] > 0 && active[i]) F[aRow[i]] += CapTerm71(capG[i], P[i], capP0[i], capStepPa[i]); // v58.3.3 (К1): клампнутый ёмкостный член, размерность м³/с восстановлена
                var J = new SparseMatrix(Ka);
                for (int m = 0; m < M; m++)
                {
                    if (G[m] <= 0) continue;
                    int ra = !aFixed[m] ? aRow[ea[m]] : -1;
                    int rb = !bFixed[m] ? aRow[eb[m]] : -1;
                    if (ra >= 0) J.Add(ra, ra, G[m]);
                    if (ra >= 0 && rb >= 0) J.Add(ra, rb, -G[m]);
                    if (rb >= 0) J.Add(rb, rb, G[m]);
                    if (rb >= 0 && ra >= 0) J.Add(rb, ra, -G[m]);
                }
                // Диагональные члены ёмкостей: якобиан ёмкостного потока = G_cap
                for (int i = 0; i < N; i++)
                    if (capG[i] > 0 && active[i]) J.Add(aRow[i], aRow[i], capG[i]);
                // R37 (ревью QWEN P0-2): асимметричный кавитационный/NPSH член. q = q0(dp)·f(pIn):
                // ∂q/∂pIn = q0·df/dpIn (>0) — добавляется ТОЛЬКО в диагональ входного узла (строка ra),
                // симметричная часть (G) уже учтена выше; для NPSH-границы — dqNPSH/dpIn.
                for (int m = 0; m < M; m++)
                {
                    if (G[m] <= 0 || DQdPin[m] == 0.0) continue;
                    int ra37 = !aFixed[m] ? aRow[ea[m]] : -1;
                    if (ra37 >= 0) J.Add(ra37, ra37, DQdPin[m]);
                }

                // Регуляризация диагонали (v21-B2): раньше 1e-8·pScalePa ≈ 5e-3 — на 2-3 порядка больше
                // типичных проводимостей (1e-5..1e-3) — излишне душит шаги Ньютона. Минимальная
                // проводимость строки уже обеспечена пер-рёберным полом qFloor; здесь — только страховка.
                for (int i = 0; i < Ka; i++) J.Add(i, i, 1e-12 * Math.Max(1.0, pScalePa));

                var rhs = new double[Ka];
                for (int i = 0; i < Ka; i++) rhs[i] = -F[i];

                // v46 (ревью B4): компоненты до 160 узлов — ПРЯМОЙ LU (частичный пивотинг):
                // детерминирован и надёжен при контрасте сопротивлений 8-10 порядков; BiCGSTAB —
                // резерв для больших сетей (с прежним fallback-цепочкой v45).
                double[] dP;
                bool linOk = true; // v55.3 (реестр п.68): статус линейного решателя — ЛОКАЛЬНО, без общего флага
                if (Ka <= Math.Min(512, SparseSolver.DenseLUThreshold)) // v55.4 (реестр п.20); v55.17 (п.105): кламп 512 (защита от OOM)
                {
                    J.ToCsr(out var iaL, out var jaL, out var aL);
                    var Ad = new double[Ka, Ka];
                    for (int r = 0; r < Ka; r++)
                        for (int k = iaL[r]; k < iaL[r + 1]; k++)
                            Ad[r, jaL[k]] = aL[k];
                    dP = SparseSolver.DenseSolveLU(Ad, rhs, Ka);
                }
                else
                {
                    // v55.3 (реестр п.68): кортеж вместо глобального флага
                    (dP, linOk) = SparseSolver.BiCGSTAB2(J, rhs, 1e-9, 2000, useILU: SparseSolver.UseILU); // v55.4 (реестр п.20)
                }
                // v45 (лог #4/#26/#36): при выключении насоса и глубоком поджатии арматуры матрица
                // становится жёсткой (проводимость насосного ребра при Q=0 на порядки выше соседних
                // труб), BiCGSTAB не достигал допуска — сеть выходила с «итераций 0», «замораживалась»
                // в прошлых расходах (94 м³/ч при выключенном насосе, несогласованные расходы при
                // срабатывании кавитационного клампа). Двухступенчатое спасение: (1) пересолв с
                // ослабленным допуском — шаг всё равно проверяется линейным поиском по балансу;
                // (2) при повторном провале — холодный перезапуск с нулевых расходов.
                if (dP == null)
                {
                    (dP, linOk) = SparseSolver.BiCGSTAB2(J, rhs, 1e-5, 4000, useILU: SparseSolver.UseILU); // v55.3 п.68 + v55.4 п.20
                    if (dP == null && !coldRetried)
                    {
                        coldRetried = true;
                        diagnostics.Add("GGA: BiCGSTAB не сошёлся — сброс warm-старта в нулевые расходы (v45-восстановление).");
                        double pAvgB = 0.0; int nbB = 0;
                        for (int i0 = 0; i0 < nodeIdx.Count; i0++)
                            if (specNodes[nodeIdx[i0]].IsBoundary) { pAvgB += specNodes[nodeIdx[i0]].BoundaryP; nbB++; }
                        pAvgB = nbB > 0 ? (pAvgB / nbB) * 1e5 : 1.0;
                        double pAvg = pAvgB;
                        for (int m0 = 0; m0 < M; m0++) { Q[m0] = 0.0; G[m0] = 0.0; }
                        for (int i0 = 0; i0 < nodeIdx.Count; i0++)
                            if (!isBoundary[i0]) P[i0] = pAvg; // R40-2 (A4): локальные массивы — локальный индекс i0
                        continue;
                    }
                    if (dP == null)
                    {
                        diagnostics.Add("GGA: линейный решатель не сошёлся (возможен фрагмент сети без границы)" +
                                        (!linOk ? " — BiCGSTAB не достиг допуска" : ")"));
                        break;
                    }
                }

                // 5. Линейный поиск: принимаем шаг, только если баланс улучшился.
                // v32: ПРОЕКЦИЯ шага на непересечение нуля перепада каждого ребра.
                // Причина: у квадратичного закона q(dp) производная → ∞ у нуля dp; Ньютон-шаг
                // (даже λ=1/2) может ПЕРЕПРЫГНУТЬ ноль — тогда |q| почти не падает и решатель
                // ползёт (осцилляция dp: +34e3 → −29.5e3 → …, невязка застревает на ~0.02 м³/с;
                // воспроизведено на стенде). Ограничиваем eff = min(λ·relax, dp_m/Δ_m) —
                // dp ребра доходит ровно до нуля; в линейной зоне сглаженного закона (v32)
                // следующий шаг точный. Если проекция не улучшает — пробуем полный шаг
                // (обратный трекинг), чтобы не блокировать легитимную смену направления в петлях.
                double normOld = balance;
                bool improved = false;
                {
                    var dArr = new double[N];
                    for (int i = 0; i < N; i++) if (aRow[i] >= 0) dArr[i] = dP[aRow[i]];
                    double effCap = double.PositiveInfinity;
                    for (int m = 0; m < M; m++)
                    {
                        if (!activeEdge[m]) continue;
                        double dpM = pa(m, P) - pb(m, P) - head[m];
                        double dD = (ea[m] >= 0 && !aFixed[m] ? dArr[ea[m]] : 0.0)
                                  - (eb[m] >= 0 && !bFixed[m] ? dArr[eb[m]] : 0.0);
                        // dp_new = dpM + eff·dD; шаг «к нулю», когда dD противоположен dpM:
                        // кап eff_max = −dpM/dD (dp доходит ровно до нуля).
                        if (dpM * dD >= 0 || Math.Abs(dD) < 1e-300) continue;
                        double cap = -dpM / dD;
                        if (cap > 1e-9) effCap = Math.Min(effCap, cap * 0.999);
                    }
                    foreach (double lam in lineLambdas) // v38: буферы вынесены из цикла итераций
                    {
                        // 5а. шаг с проекцией (не пересекает ноль dp ребра)
                        double eff = Math.Min(lam * relax0, effCap);
                        Array.Copy(P, pT, N);
                        for (int i = 0; i < N; i++)
                            if (aRow[i] >= 0) pT[i] = P[i] + eff * dP[aRow[i]];
                        double normNew = balanceNorm(pT);
                        if (normNew <= normOld + 1e-14 || normNew < settings.Tolerance)
                        {
                            for (int i = 0; i < N; i++)
                                if (aRow[i] >= 0) P[i] = pT[i];
                            improved = true;
                            break;
                        }
                        // 5б. полный шаг λ без проекции (fallback — смена направления в петлях)
                        if (effCap < double.PositiveInfinity)
                        {
                            eff = lam * relax0;
                            Array.Copy(P, pT, N);
                            for (int i = 0; i < N; i++)
                                if (aRow[i] >= 0) pT[i] = P[i] + eff * dP[aRow[i]];
                            normNew = balanceNorm(pT);
                            if (normNew <= normOld + 1e-14 || normNew < settings.Tolerance)
                            {
                                for (int i = 0; i < N; i++)
                                    if (aRow[i] >= 0) P[i] = pT[i];
                                improved = true;
                                break;
                            }
                        }
                    }
                }
                if (!improved)
                {
                    // v32: абсолютный пол сходимости (v30) — проверяем ПОСЛЕ провала линейного
                    // поиска, а не до шага: раньше пол останавливал сходимость раньше точного
                    // решения (эталон ClosedValveBetweenTwoBoundaries: Q застревал на 1.4e-7 при
                    // допуске 1e-9). Теперь: если решатель застрял, но дисбаланс и шаг пренебрежимы
                    // в абсолютных м³/с (< 1e-5 ≈ 0.036 м³/ч) — это гидравлическое решение.
                    if (balance * qRef < 1e-5)
                    {
                        double dQabs2 = 0;
                        for (int m = 0; m < M; m++)
                            if (activeEdge[m]) dQabs2 = Math.Max(dQabs2, Math.Abs(Q[m] - Qprev[m]));
                        if (dQabs2 < 1e-5) { converged = true; iter++; break; }
                    }
                    int worstNode = -1;
                    double worstF = 0;
                    for (int i = 0; i < N; i++)
                    {
                        if (!isBoundary[i] && aRow[i] >= 0 && aRow[i] < F.Length)
                        {
                            double fVal = Math.Abs(F[aRow[i]]);
                            if (fVal > worstF) { worstF = fVal; worstNode = i; }
                        }
                    }
                    string nodeKey = worstNode >= 0 ? specNodes[nodeIdx[worstNode]].Key : "?";
                    diagnostics.Add($"GGA: стагнация. Наибольший дисбаланс в узле {nodeKey} ({worstF:0.####} м³/с).");
                    break;
                }
            }

            iterationsUsed = Math.Min(iter, settings.MaxIterations);

            // 6. Финальные расходы и запись результатов
            var weirShare38 = new double[M];
            var gateArr38 = new double[M];
            var betaArr39 = new double[M]; var pHiArr39 = new double[M]; var psatArr39 = new double[M]; var appliedArr39 = new bool[M]; // TEMP-DIAG R39-2
            for (int m = 0; m < M; m++)
            {
                double dpNet = activeEdge[m] ? pa(m, P) - pb(m, P) - head[m] : 0.0;
                TempD97bTrace.Begin(edges[m].OwnerObjId, m, dpNet, R0[m]);
                var evFin38 = EdgeEval(edges[m], R0[m], dpNet, pa(m, P), settings.ReffMax, pScalePa, QActOf(m), activeEdge[m], false, double.NaN, pb(m, P), head[m]); // R39-2 (Р-10)
                TempD97bTrace.End(evFin38.Q, evFin38.G, evFin38.WeirQ, evFin38.BetaDiag);
                Q[m] = evFin38.Q;
                betaArr39[m] = evFin38.BetaDiag; pHiArr39[m] = evFin38.PHiDiag; psatArr39[m] = evFin38.PsatDiag; appliedArr39[m] = evFin38.BetaAppliedDiag;
                weirShare38[m] = evFin38.WeirQ;
                if (edges[m].WeirSign != 0)
                {
                    // R39a (сверка 24.11): полоса гейта — та же band37, что в EdgeEval (0.01·max(1e3,pScalePa)).
                    // Было max(1e3, pScalePa) — в 100 раз грубее решателя: WeirGate результата не совпадал
                    // с гейтом решателя (в Э15: решатель вёл водослив с gate≈0.0016, запись печатала 0),
                    // weirActive38 и бутстрап режима читали чужой гейт.
                    double xg38 = 2.0 * edges[m].WeirSign * dpNet / (0.01 * Math.Max(1e3, pScalePa));
                    gateArr38[m] = Math.Max(0.0, Math.Tanh(xg38));
                }
            }

            double minFlow = 1e-7;
            for (int m = 0; m < M; m++)
            {
                var e = edges[m];
                if (outEdges.TryGetValue(e.ConnId, out var he))
                {
                    he.Q = Math.Abs(Q[m]) < minFlow ? 0.0 : Q[m];
                    TempD97bTrace.Push(string.Format("write m={0} conn={1} qm={2:0.######E+00} heQ={3:0.######E+00}", m, e.ConnId, Q[m], he.Q)); // TEMP-DIAG D97b
                    if (e.WeirSign != 0) { he.WeirQ = (Math.Abs(Q[m]) < minFlow) ? 0.0 : weirShare38[m]; he.WeirGate = gateArr38[m]; } // R38 (В.3)
                    he.WeirQPotDiag = e.WeirQPot; he.UnprimedDiag = e.Unprimed; he.BetaDiag = betaArr39[m]; he.PHiDiag = pHiArr39[m]; he.PsatDiag = psatArr39[m]; he.BetaAppliedDiag = appliedArr39[m]; // TEMP-DIAG R39-2
                }
            }

            for (int i = 0; i < N; i++)
            {
                if (outNodes.TryGetValue(nodeIdx[i], out var hn))
                {
                    if (specNodes[nodeIdx[i]].IsBoundary)
                        hn.Pressure = specNodes[nodeIdx[i]].BoundaryP;
                    else
                        hn.Pressure = P[i] / 1e5;
                    // R57-3 (ТЗ-Блок 2.3): ёмкостный сток узла C·dP/dt (м³/ч) — для физической
                    // метрики дисбаланса |Σвх − Σвых − dV/dt|/max(1,Σ|q|) в SolveCore.
                    // v58.3.3 (К1): сток — по клампнутому члену (физически достижимому за тик),
                    // в м³/ч: capG·clamp(P−P0)·3600. Синхрон с невязкой/якобианом сохранён:
                    // та же CapTerm71, что в F — опубликованный P и сток не расходятся.
                    hn.CapSinkM3h = CapTerm71(capG[i], P[i], capP0[i], capStepPa[i]) * 3600.0;
                }
            }

            // TEMP-DIAG R39-2: фактические ёмкостные параметры узлов — в diagnostics (сносится при чистке R40)
            // R40-1 (D2): фактический чистый приток по рёбрам на решённом P — ТОЛЬКО ЧТЕНИЕ, q как в balanceNorm
            // (EdgeEval без производных, без клампа скорости): знаки F — a-конец q>0 = отток, b-конец q>0 = приток.
            var capNet40 = new double[N];
            for (int m40 = 0; m40 < M; m40++)
            {
                if (!activeEdge[m40]) continue;
                double dpNet40 = pa(m40, P) - pb(m40, P) - head[m40];
                double q40 = EdgeEval(edges[m40], R0[m40], dpNet40, pa(m40, P), settings.ReffMax, pScalePa, QActOf(m40), activeEdge[m40], false, double.NaN, pb(m40, P), head[m40]).Q;
                if (!aFixed[m40]) capNet40[ea[m40]] -= q40; // F[ea] += q => отток с a-конца
                if (!bFixed[m40]) capNet40[eb[m40]] += q40; // F[eb] -= q => приток на b-конец
            }
            // R40-1 (D1): guard расширен (capG>0 || C_i>0); новые поля capGeff/capSink/xSpec; существующие поля/форматы не тронуты
            // v58.3.2 (М10): capSink в CAPDIAG — по КЛАМПНУТОМУ члену (как в hn.CapSinkM3h),
            // а не «сырому» capG·(P−P0): диагностика и метрика показывали разный сток,
            // если срабатывал потолок шага К1 (в развале 6.2 CAPDIAG говорил 133023 бар —
            // теперь покажет фактический клампнутый сток).
            for (int i = 0; i < N; i++)
                if (capG[i] > 0 || specNodes[nodeIdx[i]].CapacityM3PerBar > 0)
                {
                    string capGeffStr40 = Math.Abs(P[i] - capP0[i]) < 1.0 ? "n/a" : (capNet40[i] / (P[i] - capP0[i])).ToString("0.##e0"); // R40-1: |ΔP|<1 Па -> n/a
                    diagnostics.Add($"CAPDIAG: узел {specNodes[nodeIdx[i]].Key} C_i={specNodes[nodeIdx[i]].CapacityM3PerBar:0.######} capG={capG[i]:0.##e0} capGeff={capGeffStr40} capP0={capP0[i] / 1e5:0.######} P={P[i] / 1e5:0.######} useCap={useCapacity} dt={settings.TimeStepSeconds:0.###} capSink={CapTerm71(capG[i], P[i], capP0[i], capStepPa[i]) * 3600.0:0.##e0} stepPa={capStepPa[i] / 1e5:0.##} xSpec={capG[i] / (specNodes[nodeIdx[i]].CapacityM3PerBar * 1e-5 / Math.Max(1e-9, settings.TimeStepSeconds)):0.###}");
                }
            bool minOk = true;
            foreach (var k in innerIdx)
                if (P[k] / 1e5 < settings.MinPressureBar)
                {
                    minOk = false;
                    diagnostics.Add($"Узел {specNodes[nodeIdx[k]].Key}: P = {P[k] / 1e5:0.####} бар < MinPressureBar."); // R40-2 (A7): k локальный → nodeIdx[k]
                }

            foreach (var kvT in outEdges) TempD97bTrace.Push(string.Format("endsolve conn={0} {1} Q={2:0.######E+00} Dp={3:0.####} mode={4}", kvT.Key, kvT.Value.ConnName, kvT.Value.Q, kvT.Value.Dp, kvT.Value.Mode ?? "")); // TEMP-DIAG D97b
            if (!converged && diagnostics.Count == 0)
                diagnostics.Add($"GGA: не сошлось за {settings.MaxIterations} итераций, невязка {scaledResidual:0.###e0}.");

            // Честный статус: res.Converged = converged && minOk (ревью v21-B1). Раньше всегда true —
            // статус «сошёлся» в строке состояния врал. Симуляция не падает: старт разрешён в MainForm (v21-C),
            // а решатель продолжает попытки на каждом тике.
            return converged && minOk;
        }
    }
}
// ==============================================================================



