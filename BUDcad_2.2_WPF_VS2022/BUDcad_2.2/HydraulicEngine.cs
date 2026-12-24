
﻿
﻿

// ==============================================================================
// HydraulicEngine.cs — построение сети и стационарный/тиковый расчёт
// (Спринт 1: П1/П2 — словари индексов вместо IndexOfKey/FindNode; П7 — Random.Shared;
// П5 — ReactionEngine на ExpressionCompiler; расширение компонентов 10 → MaxComponents.
// v21: разрыв графа по флагу закрытой арматуры IsClosed; тупиковые ветви с одной границей
// и без источников решаются застоем P=pB, Q=0; внутренние сопротивления 1e4/1e5 вместо 1e-6.
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Linq;

namespace TechScheme
{
    public class NetworkNodeSpec
    {
        public string Key; public int ObjId; public int NozzleId; public NozzleRole Role;
        public bool IsBoundary; public double BoundaryP;
        public double Temperature = double.NaN; public double[] MoleFractions;
        public double HeatLossKV; public double HxKF; public bool HxHotFixed;
        /// <summary>R57-6 (ТЗ-Блок 2): постоянная времени тепловой инерции ТО (с); 0 — мгновенный
        /// режим. Заполняется в BuildNetwork из SceneObject.HxThermalInertiaSeconds.</summary>
        public double HxTauSeconds;
        /// <summary>R57-6: стартовая температура аппарата ТО (°C, obj.Temperature) — начало
        /// инерционной траектории dT/dt = (T_цель − T)/τ.</summary>
        public double HxTInitC = double.NaN;
        public double InitialP = double.NaN;
        public double CapacityM3PerBar;
        /// <summary>v2.3-п1.2: слитой узел подушки ёмкости (Tank/Separator, динамика+симуляция).
        /// Ключ объект:0, NozzleId=0, роль Generic; идентичность штуцера — на рёбрах (NozzleIdA/B).</summary>
        public bool IsVesselPad;

        /// <summary>Открытая мелкая копия узла. MemberwiseClone — protected (CS1540): вызов
        /// разрешён только внутри собственного класса; массив долей ссылочный — клонируется здесь.</summary>
        public NetworkNodeSpec ShallowCopy()
        {
            var c = (NetworkNodeSpec)MemberwiseClone();
            if (MoleFractions != null) c.MoleFractions = (double[])MoleFractions.Clone();
            return c;
        }
    }

    public class NetworkEdgeSpec
    {
        public int IndexA, IndexB; public double R; public double Diameter; public double Za, Zb;
        /// <summary>Единый узел ёмкости: номер штуцера на концах ребра (0 — не ёмкостный конец).
        /// Для производного давления конца P_pad + столб и фазового отбора. Каркас слияния.</summary>
        public int NozzleIdA, NozzleIdB;
        /// <summary>v2.3-п1.2: гидростатический столб ёмкостного конца (Па), от подушки до отметки
        /// штуцера; 0 — не ёмкостный конец. Прибавляется к давлению конца в pa/pb решателя.</summary>
        public double ColA, ColB;
        public int ConnId; public string ConnName = ""; public double InitialQ = double.NaN;
        public bool IsPipe; public double PipeLength; public double ZetaEq; public bool FrictionGiven; public double FrictionFactor; // v53 (B4): лямбда трубы — для обновления R между пересборками
        /// <summary>v55.17 (реестр п.98): ζ АРМАТУРЫ при сборке (меняется с ActualOpen) и
        /// ζ-остаток (колена/ОК/доп.сопр — геометрия). Refresh пересчитывает R по факту.</summary>
        public double ZetaArm, ZetaRest;
        /// <summary>v55.18: база R ребра БЕЗ ζ-члена (FrictionToR) — сохраняется при сборке;
        /// refresh считает R = RBase + LocalR(ζ_факт) — без вычитания из клампнутого R
        /// (иначе закрытая арматура R=1e14 давала катастрофическое сокращение и «заклёпывало»
        /// ребро закрытым навсегда — регресс эталона Ramp).</summary>
        public double RBase;
        /// <summary>v27: объём трубы (м3) для трассировки вытеснения составов. 0 — внутреннее ребро.</summary>
        public double PipeVolume;
        /// <summary>ПАКЕТ 65, Блок 3.1: коэффициент теплопотерь трубы Вт/(м²·К) — из связи
        /// (SceneConnection.HeatLossCoeff); 0 — остывания нет (бит-в-бит прежнее поведение).</summary>
        public double HeatLossCoeff;
        public bool IsPump; public double PumpMaxQ; public double PumpMaxDpPa; public double Density = PhysicalConstants.DefaultDensityKgM3; public double DensityHyd = double.NaN; public bool PhaseRhoSet53; public double[] Composition53; public bool CompositionSet53; // v58.9.166 (iii): fazno-vzveshenny sostav rebra // v58.9.162 (п.5): ρ потока фазно-взвешенная — R35-а не перетирает // v58.9.157 (Ш2′b-ред.2): инвентарная ρ трубы (head/R)
        /// <summary>v34: минимально допустимое давление на всасе, Па (разрыв струи — подача гасится).</summary>
        public double PumpCavPa;
        /// <summary>v35: нижний предел напора при перегрузке, % от PumpMaxDpPa (кламп проротации).</summary>
        public double PumpMinHeadPct = 1.0;
        // v55.7 (реестр п.23): NPSH — опция кривой требуемого подпора NPSHr(Q) = Base + K·Q² (м, Q в м³/ч).
        // Доступный подпор NPSHa = (p_всаса − Psat)/(ρ·g), м. NPSHa < NPSHr — подача гасится фактором NPSHa/NPSHr.
        // v58.9.74 (Дима П9е): газовая машина и фаза среды на всасе.
        // GasMachine — компрессор/эжектор; SuctionBeta — доля пара на всасе
        // по штатному flash (K = Psat(T)/P). NaN — фаза неизвестна, запрет не applies.
        public bool GasMachine;
        public double SuctionBeta = double.NaN;
        public bool PumpNpshtEnabled;
        public double PumpNpshtBaseM = 2.0;
        public double PumpNpshtCurveK = 0.05;
        public double PumpNpshtRhoKgM3;
        public double PumpNpshtPsatPa;
        // v55.11 (реестр п.87): кламп расхода ГАЗА из Tank/Sep по инвентарю подушки —
        // сеть не может требовать из подушки больше молей, чем в ней есть (м³/с; 0 = нет).
        public double GasInvLimitQ;
        /// <summary>v55.11 (п.87): ёмкость на стороне A ребра (иначе — на B).</summary>
        public bool GasInvAtA;
        /// <summary>v55.13 (реестр п.24): индекс АКТИВНОГО ребра эжектора в spec.Edges (для
        /// контроля ΔP всаса: эжекция работает только при активной струе). −1 — не эжектор.</summary>
        public int EjectorActiveEdgeIdx = -1;
        /// <summary>v55.14 (реестр п.42): коэффициент эжекции K = q_пас/q_акт (копия поля объекта
        /// на suc-ребро — решатель работает без доступа к объектам сцены). 0 — без лимита.</summary>
        public double EjectorEntrainmentRatio = 1.0;
        /// <summary>ПРАВКА 90 (П8в п.10, решение владельца): предельное противодавление на выходе
        /// эжектора, Па (абс.). Выше — всас не тянет (Q=G=0). 0 = не задано (сорыв только по ΔP всаса).
        /// Только для suc-ребра эжектора; насос/компрессор не затронуты.</summary>
        public double EjectorMaxBackpressurePa = 0.0;
        /// <summary>ПРАВКА 90 (П8в п.12): фазовый запрет (жидкость на всасе) для рёбер газовой
        /// машины. true = прежняя семантика П9е (β&lt;0.5 — блокировка); эжектор берёт из
        /// EjectorForbidLiquid, компрессор — всегда true.</summary>
        public bool EjectorPhaseForbid = true;
        /// <summary>ПАКЕТ 63, Блок 2.3а (Дима 4.1): ЗАМОРОЖЕННЫЙ на тик номинал характеристики
        /// эжекции K·q_act [м³/с] — ставится в GgaSolver.Solve на eff-копии из initQ (поток
        /// активной струи ПРОШЛОГО тика; явный лаг). Парабола всаса с этим номиналом даёт
        /// q_suc→K·q_act при нулевой обязанности сжатия (P_out≈P_suc) и деградирует до 0 при
        /// обязанности = EjectorSuctionDpBar. −1/0 — не задан (первый тик) — прежний номинал
        /// PumpMaxQ. Живая связь номинала с итерируемым q_act запрещена (рвёт сходимость Ньютона).</summary>
        public double EjectorEntrNomQ = -1.0;

        // R38 (В.3): ребро-водослив — перелив как часть сети: решатель согласует Q сам (вброс после
        // Solve и R29-1 демонтированы). Потенциал за тик считает SolveCore (гладкий порог танх-
        // сатуратором R37); гейт приёмника — в EdgeEval по знаковому dpNet. WeirSign: +1 — ёмкость
        // на стороне A (водослив вдоль A→B), −1 — на стороне B, 0 — не водослив.
        public double WeirQPot; public int WeirSign;

        // R39-2 (Р-10, решение владельца 25.11): β-размыкание сифона. PsatPa — давление
        // насыщенного пара среды трубы (Па; Σ x·Psat(T) по составу источника ребра; 0 — нет данных,
        // размыкание не применяется). Unprimed — книга прайма ребра (разрыв столба сохраняется
        // между тиками; гистерезис margin+K тиков ведёт SimulationState.PipeUnprimeTicks).
        public double PsatPa;
        public bool Unprimed;

        public bool IsCheckValve;
        public bool CheckValveReversed;
        public string CheckValveType; // v45: тип ОК (Log_miss)
        public double CheckValveLeakageRatio = 0.01;
        /// <summary>Объект-владелец внутреннего ребра (ConnId&lt;0). 0 — внешняя связь.</summary>
        public int OwnerObjId = 0;
        /// <summary>Фактически закрытая арматура на связи (ActualOpen ≤ 0.001) — граф разрывается
        /// именно по этому признаку, а не по абсолютному R (ревью v21-B4: R зависит от диаметра).</summary>
        public bool IsClosed;

        /// <summary>Открытая мелкая копия ребра (CS1540: MemberwiseClone доступен только внутри класса).</summary>
        public NetworkEdgeSpec ShallowCopy()
        {
            return (NetworkEdgeSpec)MemberwiseClone();
        }
    }

    /// <summary>
    /// Спецификация сети. KeyIndex — словарь "ключ узла -> индекс" (O(1) поиск);
    /// заменил линейный IndexOfKey (O(N)) внутри всех циклов — главный источник
    /// квадратичной сложности тика.
    /// </summary>
    /// <summary>v56 (реестр п.106, этап 1): динамический слой сети — все поля, мутируемые
    /// между пересборками, вынесены из spec в параллельные массивы. spec иммутабелен между
    /// пересборками: сборка мутирует только новый spec, refresh — только dyn.</summary>
    public class NetworkDynState
    {
        public double[] R; public double[] ZetaArm; public double[] ZetaEq; public double[] Density; public double[] DensityHyd; // v58.9.157 (Ш2′b-ред.2)
        public bool[] IsClosed; public double[] GasInvLimitQ; public bool[] GasInvAtA;
        public double[] WeirQPot; public int[] WeirSign; // R38 (В.3)
        // v2.3-п1.2: живой столб ёмкостных концов (Па) — пересчёт каждый тик в Refresh.
        public double[] ColA; public double[] ColB;
        // R39-2 (Р-10): PsatPa — Psat среды трубы (Па); Unprimed — книга прайма (разрыв сифона).
        public double[] PsatPa; public bool[] Unprimed;
        public bool[] IsBoundary; public double[] BoundaryP; public double[] Temperature;
        public double[] CapacityM3PerBar; // R40-3 (A5): живая ёмкость узлов — обновляется каждый тик (Refresh)
        /// <summary>v65 (п.106, этап 3): живой состав узлов (ссылки на массивы — refresh
        /// перезаписывает ссылку, клон состояния не копирует содержимое).</summary>
        public double[][] MoleFractions;

        public static NetworkDynState From(NetworkSpec spec)
        {
            var d = new NetworkDynState();
            int ne = spec.Edges.Count;
            d.R = new double[ne]; d.ZetaArm = new double[ne]; d.ZetaEq = new double[ne]; d.Density = new double[ne]; d.DensityHyd = new double[ne]; // v58.9.157 (Ш2′b-ред.2)
            d.IsClosed = new bool[ne]; d.GasInvLimitQ = new double[ne]; d.GasInvAtA = new bool[ne];
            d.WeirQPot = new double[ne]; d.WeirSign = new int[ne]; // R38 (В.3)
            d.ColA = new double[ne]; d.ColB = new double[ne]; // v2.3-п1.2
            d.PsatPa = new double[ne]; d.Unprimed = new bool[ne]; // R39-2 (Р-10)
            for (int i = 0; i < ne; i++)
            {
                var e = spec.Edges[i];
                d.R[i] = e.R; d.ZetaArm[i] = e.ZetaArm; d.ZetaEq[i] = e.ZetaEq; d.Density[i] = e.Density; d.DensityHyd[i] = e.DensityHyd; // v58.9.157 (Ш2′b-ред.2)
                d.IsClosed[i] = e.IsClosed; d.GasInvLimitQ[i] = e.GasInvLimitQ; d.GasInvAtA[i] = e.GasInvAtA;
                d.PsatPa[i] = e.PsatPa; d.Unprimed[i] = e.Unprimed;
                d.ColA[i] = e.ColA; d.ColB[i] = e.ColB; // v2.3-п1.2
            }
            int nn = spec.Nodes.Count;
            d.IsBoundary = new bool[nn]; d.BoundaryP = new double[nn]; d.Temperature = new double[nn];
            d.CapacityM3PerBar = new double[nn]; // R40-3 (A5)
            d.MoleFractions = new double[nn][];
            for (int i = 0; i < nn; i++)
            {
                var s = spec.Nodes[i];
                d.IsBoundary[i] = s.IsBoundary; d.BoundaryP[i] = s.BoundaryP; d.Temperature[i] = s.Temperature;
                d.MoleFractions[i] = s.MoleFractions;
                d.CapacityM3PerBar[i] = s.CapacityM3PerBar; // R40-3 (A5): стартовое значение — от BuildNetwork-спеки
            }
            return d;
        }

        public static NetworkDynState From(List<NetworkNodeSpec> nodes, List<NetworkEdgeSpec> edges)
        {
            return From(new NetworkSpec { Nodes = nodes, Edges = edges, KeyIndex = new Dictionary<string, int>() });
        }

        public NetworkDynState Clone()
        {
            var d = (NetworkDynState)MemberwiseClone();
            d.R = (double[])R.Clone(); d.ZetaArm = (double[])ZetaArm.Clone(); d.ZetaEq = (double[])ZetaEq.Clone();
            d.Density = (double[])Density.Clone(); if (DensityHyd != null) d.DensityHyd = (double[])DensityHyd.Clone(); d.IsClosed = (bool[])IsClosed.Clone(); // v58.9.157 (Ш2′b-ред.2)
            d.GasInvLimitQ = (double[])GasInvLimitQ.Clone(); d.GasInvAtA = (bool[])GasInvAtA.Clone();
            d.WeirQPot = (double[])WeirQPot.Clone(); d.WeirSign = (int[])WeirSign.Clone(); // R38 (В.3)
            d.PsatPa = (double[])PsatPa.Clone(); d.Unprimed = (bool[])Unprimed.Clone(); // R39-2 (Р-10)
            if (ColA != null) d.ColA = (double[])ColA.Clone(); if (ColB != null) d.ColB = (double[])ColB.Clone(); // v2.3-п1.2
            d.IsBoundary = (bool[])IsBoundary.Clone(); d.BoundaryP = (double[])BoundaryP.Clone(); d.Temperature = (double[])Temperature.Clone();
            if (CapacityM3PerBar != null) d.CapacityM3PerBar = (double[])CapacityM3PerBar.Clone(); // R40-3 (A5)
            if (MoleFractions != null) d.MoleFractions = (double[][])MoleFractions.Clone();
            return d;
        }
    }

    public class NetworkSpec
    {
        public List<NetworkNodeSpec> Nodes = new List<NetworkNodeSpec>();
        public List<NetworkEdgeSpec> Edges = new List<NetworkEdgeSpec>();
        public Dictionary<string, int> KeyIndex = new Dictionary<string, int>();

    }

    public class HydraulicNode
    {
        public string Key; public int ObjId; public int NozzleId; public NozzleRole Role;
        public bool IsBoundary; public double BoundaryP;
        public double Pressure = double.NaN; public double Temperature = double.NaN; public double Imbalance; public bool Isolated;
        /// <summary>v58.9.148: давление ПОДСТАВЛЕНО константой, а не рассчитано
        /// (изоляция без накопителя, сан-чек NaN). В расчёте значение участвует
        /// как прежде, но пользователю показывается «—». Узлы создаются заново
        /// каждый тик, поэтому признак самоочищается.</summary>
        public bool PressureFallback;
        /// <summary>R57-3 (ТЗ-Блок 2.3): ёмкостный сток узла-штюцера C·dP/dt (м³/ч) — заполняется
        /// GgaSolver при живом ёмкостном члене (динамика); 0 — узел без ёмкости/статика.
        /// Используется физической метрикой дисбаланса MaxImbalanceRelPhys.</summary>
        public double CapSinkM3h;
        /// <summary>v2.3-п1.2: слитой узел подушки ёмкости (копия из спеки). Потребители принимают
        /// узел по признаку (NozzleId==0), а не по NozzleId&gt;0.</summary>
        public bool IsVesselPad;
        public double HeatLossKV; public double HxKF; public bool HxHotFixed; public double[] MoleFractions; public double[] MassFractions;
        /// <summary>R57-6 (ТЗ-Блок 2): постоянная времени тепловой инерции ТО (с); 0 — мгновенный
        /// режим (текущее поведение). Копируется из спеки (NetworkNodeSpec.HxTauSeconds).</summary>
        public double HxTauSeconds;
        /// <summary>R57-6: стартовая температура аппарата ТО (°C) — начало инерционной траектории.</summary>
        public double HxTInitC = double.NaN;
    }

    public class HydraulicEdge
    {
        public int ConnId; public string ConnName = ""; public string NodeAKey, NodeBKey; public double R; public double Diameter;
        public double Q; public double Dp; public double TIn = double.NaN, TOut = double.NaN; public string Mode = "—"; public double[] MoleFractions;
        public bool PhaseRhoSet53; // v58.9.162 (п.5): ρ ребра установлена сетью фазно-взвешенно — R35-а не перетирает

        /// <summary>v2.3-w17 (п.130, разбор Димы кейсы 2–3): давление для выноски трубы.
        /// При потоке — среднее концов (как раньше); при застое (|Q| ≈ 0) — давление ПИТАЮЩЕЙ
        /// стороны (макс концов): в закрытой заполненной ветке давление выравнивается к источнику.
        /// Числа Димы: «P до крана 2,527» при P вых насоса 4,05 и источнике 1,0 — 2,527 ≈ (4,05+1,0)/2
        /// — это было среднее концов ребра; выноска теперь покажет 4,05. NaN-устойчиво.</summary>
        public double CalloutPressure(double pa, double pb)
        {
            if (double.IsNaN(pa)) return pb;
            if (double.IsNaN(pb)) return pa;
            return Math.Abs(Q) < 1e-9 ? Math.Max(pa, pb) : (pa + pb) / 2.0;
        }
        public bool IsCheckValve;
        public string CheckValveType; // v45
        public bool CheckValveReversed; // v49 (разбор п.9): признак ребра — восстанавливается из снапшота
        public bool PumpRunningFlag; // v45: пускатель насоса (Log_miss)
        
        /// <summary>Объект-владелец внутреннего ребра (ConnId&lt;0). 0 — внешняя связь.</summary>
        public int OwnerObjId = 0;
        public bool IsPump;
        public bool IsClosed;
        public int IndexA = -1, IndexB = -1;
        public int NozzleIdA, NozzleIdB; // единый узел ёмкости: номер штуцера конца (0 — не ёмкостный)
        public double ColA, ColB; // v2.3-п1.2: столб ёмкостного конца (Па) — для производного давления выноски
        public double Za, Zb;        // R39-2 (Р-10): отметки концов ребра — для книги прайма
        public double PsatPa;        // R39-2 (Р-10): Psat среды трубы — для диагностики/книги
        public double WeirQPotDiag; public bool UnprimedDiag; // TEMP-DIAG R39-2 (сносится при чистке R40)
        public double BetaDiag, PHiDiag, PsatDiag; public bool BetaAppliedDiag; // TEMP-DIAG R39-2
        /// <summary>v27: объём трубы (м3) — из NetworkSpec.</summary>
        public double PipeVolume;
        /// <summary>ПАКЕТ 65, Блок 3.1: коэффициент теплопотерь трубы, Вт/(м²·К) — из связи
        /// через NetworkEdgeSpec; 0 — остывания нет (бит-в-бит прежнее поведение).</summary>
        public double HeatLossCoeff;
        /// <summary>v27: состав выхода обновлён трассировкой в этом тике (транзиентный).</summary>
        public bool InventoryUpdated;
        /// <summary>w50 (спринт 1, D4): плотность содержимого трубы — та же ρ, что в R/head
        /// (апстрим-поток или фаза штюцера). Источник единой истины для молей притока ячейки.
        /// </summary>
        public double Density;
        public double DensityHyd; // v58.9.157 (Ш2′b-ред.2): инвентарная ρ для head

        // R38 (В.3): решённая доля водослива со знаком (наружу из ёмкости) и значение гейта
        // приёмника (0..1) — книга перелива и Э15 читают оба.
        public double WeirQ; public double WeirGate; public int WeirSign;
        // v58.9.88: интеграл фактического переноса за тик — ОТДЕЛЬНО от транспортных
        // Q/Density/MoleFractions. Транспортные поля питают смешение состава ниже
        // по потоку; их подмена меняла давление подушки в хвосте дренажа.
        // TickVol — вытесненный объём за тик, м3; TickMass — списанная масса, кг/компонент.
        public double TickVol;
        public double[] TickMass;
    }

    public class HxResult
    {
        public int ObjId; public double DutyW; public double THotIn, THotOut, TColdIn, TColdOut; public double QHot, QCold; public string Note = "";
    }

    /// <summary>BUDcad 2.3-59 Блок 1: ledger-запись тика по ребру ёмкости (CellLedger).
    /// QNet — заявка сети (решатель, м³/с); AcceptedV/AcceptedMol — приточная сторона (м³ и кмоль/компонент
    /// за тик — после гейтов приёма k74/keep67); ShippedV/SpillV — отточная сторона (м³ за тик);
    /// MolByComp — фактический перенос МАСС по компонентам (кг за тик, == TickTransferMass —
    /// для рёбер оттока; для притоков фактические принятые моли — AcceptedMol, кмоль).
    /// «Заявлено − отгружено» = RejectedV+SpillV. e.Q публикуется ТОЛЬКО из QNet (З7 —
    /// хозяин расхода сеть); урезания оттока/отказы притока живут здесь, не в перезаписи e.Q.</summary>
    public sealed class CellEdgeLedger
    {
        public double QNet;      // решённый расход сети на входе тика (м³/с, со знаком)
        public double AcceptedV; // принятый объём притока за тик (м³)
        public double ShippedV;   // отгруженный объём оттока за тик (м³)
        public double RejectedV;  // отклонённый объём: приток не принят / отток не выдан (м³)
        public double SpillV;     // перелив через кромку водослива за тик (м³)
        public double[] MolByComp;// фактический перенос МАСС по компонентам за тик (кг) — рёбра оттока
        public double[] AcceptedMol; // принятые моли по компонентам за тик (кмоль) — рёбра притока
    }

    public class HydraulicResult
    {
        public List<HydraulicNode> Nodes = new List<HydraulicNode>();
        public List<HydraulicEdge> Edges = new List<HydraulicEdge>();
        public List<string> Warnings = new List<string>(); public List<string> Errors = new List<string>();
        public bool Converged; public int Iterations; public double MaxImbalance; public double ScaledResidual;
        // v84 (КП2.1-В2, решение коллегии): семантика сходимости разделена на два флага.
        public bool NodeBalanceOk;         // невязка узлов в допуске решателя (статический критерий)
        public bool StateEquilibrium;      // max |dM/dt|·dt/M < eps по всем ёмкостям (динамика)
        public double StateEquilibriumMax; // фактический максимум относительного изменения масс
        public double MaxImbalanceRel;     // относительный дисбаланс узла: |imb|/max(inflow,outflow)
        // R57-3 (ТЗ-Блок 2.3): физический дисбаланс материального баланса С ёмкостным членом:
        // ImbalanceRel = |Σвход − Σвыход − dV/dt| / max(1, Σ|q|), где dV/dt — ёмкостный сток
        // узла-штюцера (C·dP/dt, поле HydraulicNode.CapSinkM3h). Рёберная MaxImbalanceRel не
        // видит сток в ёмкости (на живой сцене показывает ~0 при ненулевом накоплении) —
        // расширенная метрика сверяет рёберный баланс с ёмкостным тождеством решателя.
        public double MaxImbalancePhys;    // абсолютный физ. дисбаланс с ёмкостным членом, м³/ч
        public double MaxImbalanceRelPhys; // относительный физ. дисбаланс: |Σвх−Σвых−dV/dt|/max(1,Σ|q|)
        public string ConvergenceNote;     // "dynamic equilibrium reached" / "state equilibrium not reached" / null
        // v85 (КП2.1-В8): честная пометка о достоверности Psat-данных веществ сцены (отчёт/стационар).
        public string PsatConfidenceNote;  // "Psat-данные — предварительные (low confidence): ..." / null
        /// <summary>v55.19 (реестр п.112): результат устарел (сцена правилась после расчёта).
        /// При InvalidateCalc результат НЕ обнуляется — выноски показывают последнее
        /// состояние с пометкой «(устар.)», иначе после правки/на останове выноски пустые.</summary>
        public bool IsStale;
        public double SolveMs; // v45: время решения — для Log_miss
        public Dictionary<int, HxResult> HxResults = new Dictionary<int, HxResult>(); public Dictionary<int, string> HxSkipped = new Dictionary<int, string>();
        // v58.9.87: интеграл фактического переноса за тик по индексу ребра.
        // Заполняется в подшагах ёмкости ПОСЛЕ всех урезаний, публикуется в конце
        // Propagate. Результат создаётся заново каждый тик — обнуление не нужно.
        // v58.9.99: diagnostics — total moles clipped by Math.Max(0, nNew) per tick across all capacities
        public double ClippedMolesTotal;
        public Dictionary<int, double> TickTransferVol = new Dictionary<int, double>();
        public Dictionary<int, double[]> TickTransferMass = new Dictionary<int, double[]>();
        // BUDcad 2.3-59 Блок 1 (Ш1/Ш2): CellLedger — единый владелец e.Q по пути ячейки.
        // По каждому ребру ячейки за тик: qNet (решатель) / accepted / shipped / rejected /
        // spill / molByComp[]. e.Q из пути ячейки НЕ пишется (кроме единственной публикации
        // e.Q = qNet в конце CapacityCells); фактический перенос — TickTransferVol/Mass.
        public Dictionary<int, CellEdgeLedger> CellLedger = new Dictionary<int, CellEdgeLedger>();
        public Dictionary<int, FurnaceCalcResult> FurnaceResults = new Dictionary<int, FurnaceCalcResult>();

        // v36: словари-кэш вместо O(N)-поиска — FindNode/FindEdge дергаются многократно
        // за кадр (BuildPipeLabel, BuildObjectLabel, ApplyHxNode, FurnaceEngine).
        private Dictionary<string, HydraulicNode> _nodeByKey;
        public HydraulicNode FindNode(string key)
        {
            if (_nodeByKey == null || _nodeByKey.Count != Nodes.Count)
            {
                _nodeByKey = new Dictionary<string, HydraulicNode>(Nodes.Count);
                foreach (var n in Nodes) if (!_nodeByKey.ContainsKey(n.Key)) _nodeByKey[n.Key] = n;
            }
            if (_nodeByKey.TryGetValue(key, out var r)) return r;
            // v2.3-п1.2: псевдоним слитого узла — ключ объект:nX ведёт на объект:0 (IsVesselPad).
            int sep12 = key.LastIndexOf(":n", StringComparison.Ordinal);
            if (sep12 > 0 && _nodeByKey.TryGetValue(key.Substring(0, sep12) + ":0", out var pad12) && pad12.IsVesselPad) return pad12;
            return null;
        }
        private Dictionary<int, HydraulicEdge> _edgeById;
        public HydraulicEdge FindEdge(int connId)
        {
            if (_edgeById == null || _edgeById.Count != Edges.Count)
            {
                _edgeById = new Dictionary<int, HydraulicEdge>(Edges.Count);
                foreach (var e in Edges) if (!_edgeById.ContainsKey(e.ConnId)) _edgeById[e.ConnId] = e;
            }
            return _edgeById.TryGetValue(connId, out var r2) ? r2 : null;
        }
        public double? ObjectPressure(int objId)
        {
            var nodes = Nodes.Where(n => n.ObjId == objId && !n.Isolated && !double.IsNaN(n.Pressure)).ToList();
            if (nodes.Count == 0) return null;
            return nodes.Average(n => n.Pressure);
        }
    }

    /// <summary>v74 (реестр п.14): режим двухфазного потока труб.</summary>
    public enum PipeTwoPhaseMode { Off, Stratified, Slug }

    public class HydraulicSettings
    {
        /// <summary>v77 (реестр п.37): метрический масштаб сцены, м на пиксель канвы
        /// (null = не откалибровано). Задан — расчётная длина труб с «длиной по трассе» =
        /// пиксели × масштаб (глобально согласован между трубами); не задан — прежняя
        /// семантика v47 (индивидуальные опоры TraceRefPixels). Решение владельца 19:1x.</summary>
        public double? ScaleMetersPerPixel { get; set; } = null;
        public int MaxIterations = 100; public double Tolerance = 1e-6; public double AmbientTemperature = 20.0;
        // ПРАВКА 90 (Блок 1.1): выключатель отладочного спама CELLSPLIT/PADLIM/PHASE51 (раньше гейтился только SimMode).
        public bool DebugTraces = false;
        public bool UseLocalResistance = false; public double Gravity = 9.81; public double KinematicViscosity = 1e-6;
        public double RelaxationFactor = 1.0; public double MinPressureBar = 0.001; public bool SimMode = false;

        /// <summary>R31 (итерация-9, решение КП2.1-В.5): дефолтная среда — компонент, назначаемый
        /// терминалам БЕЗ явного состава (moleFrom/xFlow). null → приток без состава не приносит
        /// молей + запись в диагностический канал (наследование состава приёмника запрещено
        /// как недетерминированное граничное условие).</summary>
        public string DefaultMediumName = null;

        /// <summary>R30 (итерация-9, решение КП2.1-В.2): характерное время конденсации/испарения
        /// паровой подушки (с). Релаксация: n = n_eq + (n_prev − n_eq)·exp(−dt/τ).</summary>
        public double PadCondensationTauSeconds = 30.0;

        /// <summary>v84 (КП2.1-В2, решение коллегии): порог динамического равновесия —
        /// max |dM/dt|·dt/M &lt; eps по всем ёмкостям (Tank/Separator/Reactor — массы копий;
        /// Column — суммы по тарелкам) за тик. Целевое число 1e-3 (0.1 % массы ёмкости за тик),
        /// как и MaxImbalance — ОТНОСИТЕЛЬНАЯ величина (замечание владельца о семантике 1e-3);
        /// утверждается владельцем вместе со спринтом, поле в настройках — целенаправленно.</summary>
        public double StateEquilibriumEps = 1e-3;

        /// <summary>w20 (f10): порог анти-разноса — |Q| решателя больше этого значения
        /// (м3/ч) клампится на него с предупреждением. Лог Димы 18.11: реверс Труба-69 до
        /// 14144 м3/ч после закрытия входа; скачки 62<->748. Кламп не даёт тику прожить
        /// нефизичный расход; детектор ANOM использует тот же порог 10000.</summary>
        public double QClampM3h = 10000.0;
        public double MaxPipeVelocityMs = 10.0; // v58.1 (СП-А Д-Е-3.2)

        /// <summary>R57-6 (ТЗ-Блок 2, «настраиваемый коэффициент теплопередачи UA печи»):
        /// приведённые коэффициенты теплоотдачи зон печи (Вт/(м²·К)). По умолчанию равны
        /// прежним зашитым константам FurnaceEngine.H_RAD_W_M2K / H_CONV_W_M2K — поведение
        /// существующих проектов не меняется; редактируются в настройках расчёта.</summary>
        /// <summary>R57-7 (ТЗ-Блок 2, «сменяемое ядро»): имя расчётного ядра (KernelFactory).
        /// «V1» — по умолчанию (текущий решатель); «V2» — после реализации этапа 4 плана.</summary>
        public string KernelName = KernelFactory.DefaultKernel;

        public double FurnaceHRadWm2K = FurnaceEngine.H_RAD_W_M2K;
        public double FurnaceHConvWm2K = FurnaceEngine.H_CONV_W_M2K;

        /// <summary>
        /// Ёмкостная динамика давлений C·dP/dt (Спринт 2б). v55.16 (реестр п.107, решение
        /// владельца подтверждено 21:28 13.11): ВКЛ ПО УМОЛЧАНИЮ — «ёмкость должна быть
        /// ёмкостью»; режим без накопления среды — осознанный выбор галочкой в настройках
        /// расчёта. 12 эталонов, не задававших DynamicCapacity явно, адаптированы под прежнюю
        /// семантику (false явно); старые проекты — миграция при загрузке (HydraulicsData.MigrateLegacy).
        /// </summary>
        public bool DynamicCapacity = true;
        /// <summary>Шаг тика, с (устанавливается SimulateTick; 1 тик = 1 реальная секунда).</summary>
        public double TimeStepSeconds = 1.0;

        /// <summary>v70 (реестр п.27, B8): флаг PR-модели — В СНАПШОТЕ НАСТРОЕК ТИКА.
        /// Горячий путь тика читает settings.UsePR, а не статическую FlashEngine.PreferPR;
        /// статика остаётся только как дефолт вне тика (UI-вызовы) — основа будущей
        /// многопоточности без гонок мутации глобального флага.</summary>
        public bool UsePR = false;
        // v58.9.104 (С-1, В-6): состояние детерминировано по умолчанию.
        // Шум в состоянии возбуждает ложную динамику (дрейф 0.2…0.45 %,
        // 238…269 смен знака за 400 тиков; немонотонность нагрева 0.01 К).
        // Живость приборов возвращается шумом в ОТОБРАЖЕНИИ, не в интеграторе.
        public bool AddNoise = false;
        public double NoiseAmplitude = 0.005;

        /// <summary>v71 (реестр п.30, C4): тепловая ИНЕРЦИЯ стенок ёмкостей — опция,
        /// дефолт ВЫКЛ (эталоны не меняются). Потери через UA идут ЯЧЕЙКА → СТЕНКА → ВОЗДУХ:
        /// стенка — тепловой аккумулятор C_wall = UA·τ_wall (τ — WallTauSec), стационар не
        /// меняется (при T_wall=T_cell скорость потерь та же), динамика замедляется.</summary>
        public bool WallThermalInertia = false;
        /// <summary>v71 (реестр п.30): постоянная времени стенки, с (C_wall = UA·τ).</summary>
        public double WallTauSec = 120.0;

        /// <summary>v72 (реестр п.28): трассировка составов по трубам — MUSCL/Lax-Wendroff
        /// со Sweby-ограничителем (TVD, β=1) — опция, ДЕФОЛТ ВЫКЛ (эталоны трассировки при
        /// ВЫКЛ не меняются: прежняя донор-схема 1-го порядка). Уменьшает численную
        /// диффузию фронта смены состава; CFL ≤ 1 (α клампится как раньше).</summary>
        public bool MusclAdvection = false;

        /// <summary>v73 (реестр п.15): ПОШТЮЦЕРНАЯ ФАЗНАЯ АДВЕКЦИЯ — опция, дефолт ВЫКЛ
        /// (эталоны при ВЫКЛ не меняются). При отдаче из ёмкости в трубу — состав штюцера
        /// ФАЗНЫЙ (та же семантика v55.12: доли сечения wW/wHc, релаксация ±0.2 м), а не
        /// общий состав ячейки. Согласует трассировку труб с молевым учётом выхода.</summary>
        // w51 (спринт 2, решение владельца 23:5x 19.11): дефолт ВКЛ — фазный расход при
        // нефазной адвекции не сохранял виды на границе «ячейка→труба» (из ячейки вычли
        // чистую воду — в трубу положили смесь). Включается после guard'ов полос (w50 R5).
        public bool PhaseAdvectOut = true;

        // v58.9.1: полуширина окна фазового перехода штуцера, м (прежде — литерал 0.2
        // в TemperaturePropagator.NozzlePhaseShares). 0 = брать 0.5·D штуцера.
        // v58.9.5: 0 = авто: clamp(0.5·D, 0.01, 0.10); D не задан → 0.10 м.
        // v58.9.3 (Р-В3): окно от диаметра штуцера, гладкий переход.
        public double NozzleBandM = 0.0;   // 0 = авто от диаметра штуцера
        // v58.9.1: форма перехода фазовых долей: false — линейный кламп (поведение v51),
        // true — tanh (плавно, без изломов).
        public bool NozzleSmoothBand = true;

        /// <summary>v74 (реестр п.14): режим двухфазного потока в трубах — опция, дефолт
        /// ВЫКЛ (все эталоны при ВЫКЛ не меняются). Расслоенный/пробковый режимы — фактор
        /// Lockhart-Martinelli (Chisholm-образец): φ² = 1 + C/X + 1/X²,
        /// X_tt = ((1−xg)/xg)^0.9·√(ρg/ρl)·(μg/μl)^0.1, xg — массовая доля газа по flash.
        /// КОНСТАНТЫ C — изменяемые поля (точные значения — уточнить у владельца/Димы).</summary>
        public PipeTwoPhaseMode TwoPhasePipe = PipeTwoPhaseMode.Off;
        public double TwoPhaseCStratified = 12.0;
        public double TwoPhaseCSlug = 10.0;

        /// <summary>
        /// v23: верхний кламп эффективного сопротивления R_eff в якобиане GGA
        /// (Па·с²/м⁵). Больше — точнее для приоткрытых клапанов, но выше риск
        /// сингулярности матрицы. По умолчанию 1e6 — как в v21 (B3).
        /// </summary>
        // v40 (ревью 5): дефолт = production-профиль (MainForm всегда прогоняет через
        // EffectiveReffMax → ≥1e12); прежний 1e6 в тестах гонял заведомо устаревший кламп.
        public double ReffMax = 1e12;

        /// <summary>
        /// v27: трассировка вытеснения составов в трубопроводах (SimMode). Труба делится на 2-16
        /// ячеек по объёму; состав переносится донор-схемой: смена состава на границе видна как
        /// фронт, движущийся по трубе; в ёмкостях — идеальное смешение. Стационарный расчёт не трогает.
        /// </summary>
        public bool PipeInventory = true;

        /// <summary>
        /// v55.8 (реестр п.2, карта Э7): ПОДШАГИ фазной модели за тик — сеть решается ОДИН раз
        /// за тик (расходы сети зафиксированы), а фазный баланс Tank/Separator (мольный баланс
        /// ПО ФАЗАМ + IsochoricSplit) делает K подшагов (dt/K). 5–7 — утверждённый план фазной
        /// карты; 1 — прежнее поведение. Кламп уровня 5 %/тик делится на K (суммарно ≤5 %/тик).
        /// </summary>
        public int PhaseSubsteps = 5;

        /// <summary>
        /// v55.9 (реестр п.3, карта Э3): МИНИ-ИНВЕНТАРЬ ШТЮЦЕРА — «штуцер как труба».
        /// Содержание штюцера Tank/Sep (свой состав, объём V_nz = π/4·D²·0.5, мин. 5 л):
        /// заполняется входящим (CSTR по объёму), опорожняется в сеть — поток ИЗ штюцера
        /// смешивает содержание с фазным составом (по погружённости, phase51) с τ = V_nz/V_out.
        /// Сглаживает переключение фаз при пересечении уровня с высотой штюцера.
        /// Сеть и молевые балансы ячеек НЕ трогаются (слой после ApplyPhaseComposition51).
        /// </summary>
        public bool NozzleMiniInventory = true;
    }

    /// <summary>v27: ячейки полного вытеснения одной трубы. X[ячейка] = состав (мол. доли).</summary>
    public class PipeInventory
    {
        public int Cells; public double CellVolume; public double TotalVolume;
        public double[][] X;
        /// <summary>R35-а (единый поток ребра): плотность содержимого ячеек [кг/м³] — единая истина
        /// с R/head (апстрим-поток) и молами притока ячеек (R4-приёмники). Адвекция — вместе с X.</summary>
        public double[] Rho;
        /// <summary>R35-а: температура ячеек трубы [°C] — переносится потоком при вытеснении
        /// (T идёт с донором). Дублирует PipeCellTemperatures как ячеечную историю.</summary>
        public double[] Temp;
    }

    public class SimulationState
    {
        public Dictionary<string, double> Pressure = new Dictionary<string, double>(); public Dictionary<int, double> Flow = new Dictionary<int, double>();
        public Dictionary<string, double> Temperature = new Dictionary<string, double>(); public Dictionary<string, double[]> MoleFractions = new Dictionary<string, double[]>();
        /// <summary>
        /// Молные количества ёмкостных объектов (Tank/Separator/Reactor): ObjectMoles[ObjId][i] = N_i [моль].
        /// Ячейка полного смешения: N_i(t+Δt) = N_i(t) + Δt·(Σвх n̂_i − Σвых n̂_i).
        /// Состав = N_i/ΣN, суммарное количество молей = ΣN_i — и состав, и масса из одного массива.
        /// Хранится в стейте (не в SceneObject): «Сбросить расчёт» корректно обнуляет динамику.
        /// </summary>
        public Dictionary<int, double[]> ObjectMoles = new Dictionary<int, double[]>();
        public double SimulationTime; public int TickCount; public NetworkSpec CachedSpec; public NetworkDynState CachedDyn; public long CachedFingerprint;
        public Dictionary<int, string> HxSkippedCache = new Dictionary<int, string>();
        /// <summary>v27: содержимое ячеек труб (вытеснение). Ключ — ConnId соединения.</summary>
        public Dictionary<int, PipeInventory> PipeInventories = new Dictionary<int, PipeInventory>();
        /// <summary>v46 (ревью A1): температура ячеек реакторов — СОСТОЯНИЕ (переживает тики).
        /// Раньше cellTemp каждый тик перезатиралась температурой смешения входов — перегрев
        /// реактора занижался в τ/Δt раз (реактор был фактически изотермическим).</summary>
        public Dictionary<int, double> CellTemperatures = new Dictionary<int, double>();
        /// <summary>v47: опоры газовой подушки ёмкостей (P_ref и V_ref на момент первого тика
        /// «ёмкости=вкл») — для изотермического сжатия P = P_ref·(V_ref/V_газа).</summary>
        public Dictionary<int, double> GasRefP = new Dictionary<int, double>();
        public Dictionary<int, double> GasRefV = new Dictionary<int, double>();
        /// <summary>v55.2 (Дима З3, реестр п.80): тепловая инерция печи — температура выхода печи
        /// как СОСТОЯНИЕ (°C): T(t+Δt) = T + Δt·(T_target − T)/tau. Ключ — ObjId печи.</summary>
        public Dictionary<int, double> FurnaceTemperatures = new Dictionary<int, double>();
        /// <summary>v55.2 (Дима З5, реестр п.82): температуры ячеек труб, протолкнутые из ТО
        /// (первый порядок). Ключ — ConnId трубы.</summary>
        public Dictionary<int, double> PipeCellTemperatures = new Dictionary<int, double>();
        /// <summary>v71 (реестр п.30): температура СТЕНКИ ёмкости (тепловая инерция) —
        /// по ObjId; инициализация = температура окружающего воздуха; в снапшот не пишется
        /// (внутреннее состояние тика, пересчёт устойчиво).</summary>
        public Dictionary<int, double> WallTemperatures = new Dictionary<int, double>();
        /// <summary>v55.9 (реестр п.3, карта Э3): содержание штюцеров Tank/Sep — «штуцер как труба»:
        /// собственный состав (мол. доли) в мини-объёме штюцера. Ключ — «ObjId:NozzleId».</summary>
        public Dictionary<string, double[]> NozzleInventories = new Dictionary<string, double[]>();
        /// <summary>v55.10 (реестр п.7): состав ячейки Tank/Sep последнего тика — для инициализации
        /// содержания мини-инвентаря штюцеров (штюцер заполнен содержимым сосуда, а не текущей
        /// фазой границы — иначе первый тик пересечения «стирал» лаг сглаживания).</summary>
        public Dictionary<int, double[]> CellCompositions = new Dictionary<int, double[]>();
        /// <summary>R57-6 (ТЗ-Блок 2, «инерция тепловых аппаратов»): выходные температуры сторон ТО
        /// как СОСТОЯНИЕ (первый порядок dT/dt = (T_цель − T)/τ). Ключ — ObjId ТО; значение —
        /// [T_гор.вых, T_хол.вых]. τ = 0 (по умолчанию) — словарь не используется.</summary>
        public Dictionary<int, double[]> HxThermalT = new Dictionary<int, double[]>();
        /// <summary>ПРАВКА 90 (П6а, решение владельца): «защемлённое» давление сторон ТО — [P_гор, P_хол], бар.
        /// Ключ — ObjId ТО. Накопитель обновляется ТОЛЬКО когда сторона не изолирована и давление валидно;
        /// изолированная сторона держит последнее защемлённое значение (бесконечно, пока кран закрыт).
        /// NaN — валидное давление по стороне никогда не наблюдалось (тогда изоляция даёт прежние 1.0).</summary>
        public Dictionary<int, double[]> HxTrappedP = new Dictionary<int, double[]>();
        /// <summary>R27b (итерация-8): моли пара ПОДУШКИ (УВ-часть, кмоль) последнего split —
        /// пол конденсации: в динамике существующая подушка не уничтожается (P·V=const),
        /// кламп насыщения ограничивает только новый пар. Ключ — ObjId.</summary>
        public Dictionary<int, double> PadVaporMoles = new Dictionary<int, double>();
        /// <summary>R29-2 (итерация-8b): водяной пар подушки (кмоль) последнего split — пол
        /// конденсации водяного пара в динамике (сжатие подушки его не убивает).</summary>
        public Dictionary<int, double> PadWaterVaporMoles = new Dictionary<int, double>();
        // v2.3-п2 (Ш1, единый хозяин): консервативный инвентарь КОНВЕНЦИОННОГО инерта
        // слитого узла (кмоль). Инициализируется ОДИН раз как доля заданного давления, которую
        // не покрывает равновесие объявленных компонентов: n = (GasPressure(0) − pIso)·V_gas/(R·T) ≥ 0
        // (конвенция: 1.0 бар абс над водой при 25 °C = инерт + пар). Далее — только газовый транспорт.
        // P_pad = pIso + n_вирт·R·T/V_gas_eff.
        public Dictionary<int, double> PadInertMoles = new Dictionary<int, double>();
        // v2.3-п2 (Ш2+Ш3): P узла слитого сосуда, решённое СЕТЬЮ до публикации термодинамического
        // закона. Нужен для измеримой невязки |P_сети − P_EOS| по тикам (п.6 отчёта); на физику не влияет.
        public Dictionary<int, double> PadNetworkP = new Dictionary<int, double>();
        /// <summary>R29-2 (итерация-8b): сжатый объём подушки (м³) от w13-компрессии —
        /// персистентен между тиками, split считает подушку в нём (P·V=const).</summary>
        public Dictionary<int, double> PadCompressedV = new Dictionary<int, double>();
        // v58.9.150 (D1): фактический V_gas слитого узла по EOS (м³; 0 в liquid-limit) — единый
        // источник для податливости CapacityTotalM3PerBar(o, state) и компрессии подушки (К3).
        // BUDcad 2.3-62 Блок 3.3 (смена семантики, зафиксировать): PadVGasM3 — СВОБОДНЫЙ
        // ОБЪЁМ/БУФЕР (до 61 — «объём подушки, 0 если нет»; с 61 — «свободный объём/буфер»:
        // пар-щель без инерта публикуется как V_free и работает изобарическим буфером объёма).
        // Читатели (все три согласованы с новой семантикой):
        // 1) CapacityTotalM3PerBar(o, state) — податливость C = V_free/P + C_liq (буферная, З5′);
        // 2) CAPDISP (HydraulicEngine ~3095) — диагностика узла: показывает фактический V_gas EOS;
        // 3) w13-компрессия (TemperaturePropagator ~2050) — гейт noCushion61: при p_nc ≤ 0.01 бар
        //    компрессия на буфер НЕ действует.
        public Dictionary<int, double> PadVGasM3 = new Dictionary<int, double>();

        // R38 (В.3): книга перелива. OverflowExcessV — стоячий избыток (м³) сверх полной ёмкости;
        // OverflowHeadM — голова избытка над кромкой (м). WeirBookVol/WeirBookMoles — суммарный
        // объём/масса водослива за тик, копятся в CapacityCells по фактическим долям сечения
        // (критерий Э15: Σ(снято ячейкой) == Σ(WeirQ·ρ·dt)).
        public readonly Dictionary<int, double> OverflowExcessV = new Dictionary<int, double>();
        public readonly Dictionary<int, double> OverflowHeadM = new Dictionary<int, double>();
        public double WeirBookVol; public double WeirBookMoles;
        // R39-2 (Р-10): книга прайма сифона (гистерезис margin=1000 Па, K=3 тика) и флаг
        // активности водослива по ФАКТИЧЕСКОМУ расходу (гистерезис q_on=1e-4, q_off=1e-5 м³/с).
        public readonly Dictionary<int, bool> PipeUnprimed = new Dictionary<int, bool>();
        public readonly Dictionary<int, int> PipeUnprimeTicks = new Dictionary<int, int>();
        public readonly Dictionary<int, bool> WeirActiveByObj = new Dictionary<int, bool>();
        // TEMP-DIAG R39-2 (сносится при чистке R40): фактические ёмкостные параметры узлов решателя
        public readonly Dictionary<string, string> NodeCapDiag = new Dictionary<string, string>();
        /// <summary>R34 (P0-7): split уже выполнялся для ячейки — фазный инвентарь ИЗВЕСТЕН
        /// (включая честный ноль); фазный лимитер отличает «неизвестно» (k=1) от «=0» (k=0).</summary>
        public HashSet<int> PhaseSplitDone = new HashSet<int>();

        /// <summary>R35-а (этап 3): фазный инвентарь ячейки ёмкости — ДУБЛЬ объектной вью (В.11-подготовка).
        /// Объектные поля (LiquidMass/WaterMass/VaporMass/составы/GasPressure) — вью для UI; истина
        /// для сети — здесь (R35-б P0-4: initP внутренних узлов из P ячейки, моли подушки в сети).
        /// Единицы — те же, что ObjectMoles. Ключ — ObjId.</summary>
        public Dictionary<int, double> PhaseLiquidMoles = new Dictionary<int, double>();
        public Dictionary<int, double> PhaseWaterMoles = new Dictionary<int, double>();
        public Dictionary<int, double> PhaseVaporMoles = new Dictionary<int, double>();
        public Dictionary<int, double[]> PhaseLiquidComposition = new Dictionary<int, double[]>();
        public Dictionary<int, double[]> PhaseVaporComposition = new Dictionary<int, double[]>();
        /// <summary>R35-а (этап 3): P ячейки после последнего split (бар, кламп 0.05–200) —
        /// совпадает с obj.GasPressure; источник для initP внутренних узлов (R35-б P0-4).</summary>
        public Dictionary<int, double> PhasePressure = new Dictionary<int, double>();

        /// <summary>ПАКЕТ 65, Блок 2.2 (САНКЦИЯ ДАНА): книга реактора — КУМУЛЯТИВНЫЙ предел
        /// Xmax (доля превращённого от поступившего, НЕ предел за одно применение).
        /// По (objId → индекс реакции): [поступило, превращено] (кмоль компонента FromIndex).
        /// «Поступило» = начальный инвентарь ячейки (первое применение) + Σ притока за тики;
        /// без притока — ПЕРИОДИЧЕСКИЙ (batch) режим: превращение от начального инвентаря ≤ Xmax;
        /// с притоком — ПРОТОЧНЫЙ (CSTR): конверсия применяется к протоку, стационар
        /// X_cum = f(kτ) с потолком Xmax. Тип сцены определяется ПО КОДУ каждый тик
        /// (есть ли приток через ячейку), не выбирается заранее (Р3).
        /// Новое поле — Ж9 (ядро ёмкости) не тронуто: реактор вне замороженного контура.</summary>
        public readonly Dictionary<int, Dictionary<int, double[]>> RxBook65 = new Dictionary<int, Dictionary<int, double[]>>();

        public void Update(HydraulicResult res)
        {
            foreach (var n in res.Nodes)
            {
                if (!double.IsNaN(n.Pressure)) Pressure[n.Key] = n.Pressure;
                if (!double.IsNaN(n.Temperature)) Temperature[n.Key] = n.Temperature;
                if (n.MoleFractions != null) MoleFractions[n.Key] = (double[])n.MoleFractions.Clone();
            }
            foreach (var e in res.Edges) Flow[e.ConnId] = e.Q;
        }

        public void Reset() { Pressure.Clear(); Flow.Clear(); Temperature.Clear(); MoleFractions.Clear(); ObjectMoles.Clear(); PipeInventories.Clear(); CellTemperatures.Clear(); GasRefP.Clear(); GasRefV.Clear(); FurnaceTemperatures.Clear(); PipeCellTemperatures.Clear(); HxThermalT.Clear(); PadVaporMoles.Clear(); PadWaterVaporMoles.Clear(); PadInertMoles.Clear(); PadNetworkP.Clear(); PadCompressedV.Clear(); PadVGasM3.Clear(); PhaseSplitDone.Clear(); PhaseLiquidMoles.Clear(); PhaseWaterMoles.Clear(); PhaseVaporMoles.Clear(); PhaseLiquidComposition.Clear(); PhaseVaporComposition.Clear(); PhasePressure.Clear(); HxTrappedP.Clear(); RxBook65.Clear(); // ПАКЕТ 65 Блок 2.2: книга реактора кумулятива — сброс с состоянием
            SimulationTime = 0; TickCount = 0; CachedSpec = null; CachedDyn = null; CachedFingerprint = 0; HxSkippedCache.Clear(); }
        public void LoadFrom(HydraulicResult res) { Reset(); Update(res); TickCount = 0; }

        /// <summary>Глубокая копия состояния для фонового воркера (ревью v12 п.1): воркер мутирует копию,
        /// UI заменяет _simState ссылкой из результата тика. CachedSpec клонируется целиком (spec мутируется в тике).</summary>
        public SimulationState Clone()
        {
            var s = new SimulationState { SimulationTime = SimulationTime, TickCount = TickCount, CachedFingerprint = CachedFingerprint };
            foreach (var kv in Pressure) s.Pressure[kv.Key] = kv.Value;
            foreach (var kv in Flow) s.Flow[kv.Key] = kv.Value;
            foreach (var kv in Temperature) s.Temperature[kv.Key] = kv.Value;
            foreach (var kv in MoleFractions) s.MoleFractions[kv.Key] = (double[])kv.Value.Clone();
            foreach (var kv in ObjectMoles) s.ObjectMoles[kv.Key] = (double[])kv.Value.Clone();
            foreach (var kv in PipeInventories)
            {
                var p = kv.Value;
                var pClone = new PipeInventory { Cells = p.Cells, CellVolume = p.CellVolume, TotalVolume = p.TotalVolume, X = new double[p.Cells][], Rho = (p.Rho != null) ? (double[])p.Rho.Clone() : null, Temp = (p.Temp != null) ? (double[])p.Temp.Clone() : null };
                for (int i = 0; i < p.Cells; i++) pClone.X[i] = (p.X[i] != null) ? (double[])p.X[i].Clone() : null;
                s.PipeInventories[kv.Key] = pClone;
            }
            foreach (var kv in CellTemperatures) s.CellTemperatures[kv.Key] = kv.Value; // v46 (A1)
            foreach (var kv in PadVaporMoles) s.PadVaporMoles[kv.Key] = kv.Value; // R27b
            foreach (var kv in PadWaterVaporMoles) s.PadWaterVaporMoles[kv.Key] = kv.Value; // R29-2
            foreach (var kv in PadInertMoles) s.PadInertMoles[kv.Key] = kv.Value; // v2.3-п2 Ш1: инвентарь инерта слитого узла
            foreach (var kv in PadNetworkP) s.PadNetworkP[kv.Key] = kv.Value; // v2.3-п2 Ш2: замер P сети до закона
            foreach (var kv in PadCompressedV) s.PadCompressedV[kv.Key] = kv.Value; // R29-2
            foreach (var kv in PadVGasM3) s.PadVGasM3[kv.Key] = kv.Value; // v58.9.150 (D1)
            s.WeirBookVol = WeirBookVol; s.WeirBookMoles = WeirBookMoles; // R38 (В.3)
            foreach (var k in OverflowExcessV.Keys) if (OverflowExcessV[k] != 0) s.OverflowExcessV[k] = OverflowExcessV[k];
            foreach (var k in OverflowHeadM.Keys) if (OverflowHeadM[k] != 0) s.OverflowHeadM[k] = OverflowHeadM[k];
            // R39-2 (Р-10): книга прайма и флаг водослива переживают клон
            foreach (var k in PipeUnprimed.Keys) if (PipeUnprimed[k]) s.PipeUnprimed[k] = true;
            foreach (var k in PipeUnprimeTicks.Keys) if (PipeUnprimeTicks[k] != 0) s.PipeUnprimeTicks[k] = PipeUnprimeTicks[k];
            foreach (var k in WeirActiveByObj.Keys) if (WeirActiveByObj[k]) s.WeirActiveByObj[k] = true;
            // R35-а (этап 3): фазный инвентарь и признак «split выполнен» — часть состояния
            // (после Clone лимитер не должен «забывать» честный ноль фаз)
            foreach (var kv in PhaseSplitDone) s.PhaseSplitDone.Add(kv); // R35-а: фикс Clone
            foreach (var kv in PhaseLiquidMoles) s.PhaseLiquidMoles[kv.Key] = kv.Value;
            foreach (var kv in PhaseWaterMoles) s.PhaseWaterMoles[kv.Key] = kv.Value;
            foreach (var kv in PhaseVaporMoles) s.PhaseVaporMoles[kv.Key] = kv.Value;
            foreach (var kv in PhaseLiquidComposition) s.PhaseLiquidComposition[kv.Key] = (kv.Value != null) ? (double[])kv.Value.Clone() : null;
            foreach (var kv in PhaseVaporComposition) s.PhaseVaporComposition[kv.Key] = (kv.Value != null) ? (double[])kv.Value.Clone() : null;
            foreach (var kv in PhasePressure) s.PhasePressure[kv.Key] = kv.Value;
            // ПАКЕТ 65 Блок 2.2: книга реактора (кумулятивный Xmax) переживает клон — глубокая копия
            foreach (var kvB in RxBook65)
            {
                var nb = new Dictionary<int, double[]>();
                foreach (var kvR in kvB.Value) nb[kvR.Key] = new double[] { kvR.Value[0], kvR.Value[1] };
                s.RxBook65[kvB.Key] = nb;
            }
            foreach (var kv in FurnaceTemperatures) s.FurnaceTemperatures[kv.Key] = kv.Value; // v55.2 (п.80)
            foreach (var kv in HxThermalT) s.HxThermalT[kv.Key] = (double[])kv.Value.Clone(); // R57-6 (ТЗ-Блок 2)
            foreach (var kv in HxTrappedP) s.HxTrappedP[kv.Key] = (double[])kv.Value.Clone(); // ПРАВКА 90 (П6а)
            foreach (var kv in PipeCellTemperatures) s.PipeCellTemperatures[kv.Key] = kv.Value; // v55.2 (п.82)
            foreach (var kv in GasRefP) s.GasRefP[kv.Key] = kv.Value; // v47
            foreach (var kv in GasRefV) s.GasRefV[kv.Key] = kv.Value; // v47
            foreach (var kv in HxSkippedCache) s.HxSkippedCache[kv.Key] = kv.Value;
            // v55.21 (реестр п.106, этап 2): CachedSpec больше не клонируется на тик — spec иммутабелен
            // между пересборками (этап 1): мутируемое состояние — в CachedDyn, клонируется оно (массивы).
            if (CachedSpec != null) s.CachedSpec = CachedSpec;
            if (CachedDyn != null) s.CachedDyn = CachedDyn.Clone(); // v56 (п.106, этап 1)
            return s;
        }
    }

    public static class HydraulicFormulas
    {
        public const double G = 9.81;
        public static double FrictionToR(double lambda, double length, double rho, double d) => 8.0 * lambda * length * rho / (Math.PI * Math.PI * Math.Pow(Math.Max(1e-9, d), 5));
        public static double LocalResistanceToR(double zeta, double rho, double d) => 8.0 * zeta * rho / (Math.PI * Math.PI * Math.Pow(Math.Max(1e-9, d), 4));
    }

    /// <summary>
    /// Реакции: конверсия по пользовательской формуле или (в Спринте 4) Аррениус-полю.
    /// Формула вычисляется компилированным деревом выражений (ExpressionCompiler);
    /// если выражение не поддержано парсером — fallback на старый DataTable.Compute
    /// (совместимость с существующими проектами).
    /// </summary>
    public static class ReactionEngine
    {
        /// <summary>ПАКЕТ 65, Блок 2.2 (санкция дана): книга реактора — КУМУЛЯТИВНЫЙ предел
        /// Xmax. ЗАКОН: Xmax — максимальная КОНВЕРСИЯ компонента (доля превращённого от
        /// поступившего), а не предел за одно применение. Технолог задаёт «не более
        /// 90 % превращения» — значит остаток не ниже 10 % от поступившего.
        /// Книга (по objId → индекс реакции): [поступило, превращено] кмоль FromIndex.
        /// «Поступило» пополняется ПРИТОКОМ каждого тика; при первом обращении база =
        /// текущий инвентарь ячейки N[FromIndex] (начальный заряд + приток тика 1 —
        /// в проточном режиме сдвиг ≤ одного тика притока, на стационар не влияет;
        /// в batch-режиме притока нет — база точна).
        /// Тип сцены ПО КОДУ (Р3): приток через ячейку есть — ПРОТОЧНЫЙ (CSTR,
        /// конверсия к протоку, стационар X_cum=f(kτ) с потолком Xmax); притока нет —
        /// ПЕРИОДИЧЕСКИЙ (batch): кумулятив от начального инвентаря ≤ Xmax.
        /// Обновляет и возвращает книгу; вызывается вызывающим (TemperaturePropagator)
        /// ДО применения реакций каждого тика.</summary>
        public static Dictionary<int, double[]> BookFed65(SimulationState state, SceneObject reactor, double[] N, double dtSec, double[] moleIn)
        {
            if (state == null || reactor == null || reactor.Reactions == null || reactor.Reactions.Count == 0) return null;
            if (!state.RxBook65.TryGetValue(reactor.Id, out var book) || book == null)
            {
                book = new Dictionary<int, double[]>();
                for (int j = 0; j < reactor.Reactions.Count; j++)
                {
                    int fi = reactor.Reactions[j].FromIndex;
                    double init65 = (fi >= 0 && fi < N.Length) ? Math.Max(0.0, N[fi]) : 0.0;
                    book[j] = new double[] { init65, 0.0 };
                }
                state.RxBook65[reactor.Id] = book;
                return book;
            }
            for (int j = 0; j < reactor.Reactions.Count; j++)
            {
                int fi = reactor.Reactions[j].FromIndex;
                if (book.TryGetValue(j, out var b65) && b65 != null)
                    b65[0] += dtSec * ((moleIn != null && fi >= 0 && fi < moleIn.Length) ? Math.Max(0.0, moleIn[fi]) : 0.0);
            }
            return book;
        }

        /// <summary>Совместимость: прежний вызов без книги (без кумулятива).</summary>
        public static void ApplyReactions(SceneObject reactor, HydraulicNode node, double flowM3h)
            => ApplyReactions(reactor, node, flowM3h, null, 0.0);

        /// <summary>ПАКЕТ 65, Блок 2.2: долевой путь + КУМУЛЯТИВНЫЙ предел Xmax.
        /// rxBook65 — книга BookFed65 (моль); nTotCell — моли ячейки для перевода
        /// доли в моли. Кламп за применение (0..XMax) ОСТАВЛЕН; кумулятивный потолок
        /// поверх: превращено ≤ XMax·поступило (моли).</summary>
        public static void ApplyReactions(SceneObject reactor, HydraulicNode node, double flowM3h,
            Dictionary<int, double[]> rxBook65, double nTotCell)
        {
            if (node.MoleFractions == null || reactor.Reactions == null || reactor.Reactions.Count == 0) return;
            int maxComp = ComponentLibrary.MaxComponents;
            for (int j65 = 0; j65 < reactor.Reactions.Count; j65++)
            {
                var rx = reactor.Reactions[j65];
                if (rx.FromIndex < 0 || rx.FromIndex >= maxComp || rx.FromIndex >= node.MoleFractions.Length || rx.ToIndex < 0 || rx.ToIndex >= maxComp || rx.ToIndex >= node.MoleFractions.Length) continue;
                double cFrom = node.MoleFractions[rx.FromIndex];
                if (cFrom <= 1e-9) continue;
                double conv;
                double pBar = double.IsNaN(node.Pressure) ? 1.0 : node.Pressure;
                double tC = double.IsNaN(node.Temperature) ? 20.0 : node.Temperature;
                if (rx.RatePerHour > 0) continue; // v58.9.92: реакции со скоростью 1/ч считаются мольным путём, долевой их не трогает
                if (!ExpressionCompiler.TryEvaluate(rx.Equation, flowM3h, pBar, tC, node.MoleFractions, out conv))
                    conv = ExpressionCompiler.EvaluateCompat(rx.Equation, flowM3h, pBar, tC, node.MoleFractions);
                conv = Math.Max(0, Math.Min(rx.XMax, conv));
                // ПАКЕТ 65 Блок 2.2: кумулятивный потолок — превращено + δ ≤ XMax·поступило (моли)
                double[] b65 = null;
                if (rxBook65 != null && rxBook65.TryGetValue(j65, out b65) && b65 != null)
                {
                    double wanted65 = cFrom * conv * nTotCell;              // хочет превратить за тик (кмоль)
                    double allowed65 = Math.Max(0.0, rx.XMax * b65[0] - b65[1]); // остаток потолка (кмоль)
                    if (wanted65 > allowed65 && wanted65 > 1e-15)
                        conv = conv * (allowed65 / wanted65);                // масштабируем: не выше потолка
                }
                double delta = cFrom * conv;
                node.MoleFractions[rx.FromIndex] -= delta;
                node.MoleFractions[rx.ToIndex] += delta;
                if (b65 != null) b65[1] += delta * nTotCell;                 // превращено (кмоль FromIndex)
            }
            double sum = node.MoleFractions.Sum();
            if (sum > 1e-12) for (int i = 0; i < node.MoleFractions.Length; i++) node.MoleFractions[i] /= sum;
        }

        /// <summary>
        /// Мольный путь реакций (Спринт 4): честная стехиометрия + кинетика Аррениуса.
        /// N — моли ячейки [кмоль]. Возвращает тепловыделение за шаг Q [кДж].
        /// extent: ξ = k·C_A^n·V·Δt, k = k₀·exp(−Ea·1000/(R·T)), ограничен N_A·XMax.
        /// Для реакций с Equation (старый формат) конверсия считается по доле и
        /// пересчитывается в extent: ξ = N_A·conv.
        /// </summary>
        /// <summary>v46 (A3): совместимая обёртка — без теплового профиля подшагов.</summary>
        public static double ApplyReactionsToMoles(SceneObject reactor, double[] N, double volumeM3, double dtSec, double tC, double pBar, double flowM3h)
            => ApplyReactionsToMoles(reactor, N, volumeM3, dtSec, tC, pBar, flowM3h, 0.0, 0.0, out _, null, false);

        /// <summary>v46 (A3): полный вызов с тепловым профилем: mKgCell/cpMassKJ — теплоёмкость
        /// ячейки; в PFR-подшагах локальная температура обновляется теплом реакции, Аррениус
        /// пересчитывается (раньше PFR был изотермическим). Возвращаемая qTotal — суммарное
        /// тепло за тик (внешний шаг энергии применит его целиком — двойного счёта нет:
        /// внутренний подъём T использовался ТОЛЬКО для кинетики Аррениуса).
        /// ПАКЕТ 65 Блок 2.2: rxBook65 — книга кумулятива (BookFed65); bookMutate65=true —
        /// запись «превращено» (реальное применение тика); false — ПОСТОЛЬКО-КОНСУЛЬТАЦИОННЫЙ
        /// потолок (стационарный Т-итератор на клонах — без записи).</summary>
        public static double ApplyReactionsToMoles(SceneObject reactor, double[] N, double volumeM3, double dtSec, double tC, double pBar, double flowM3h,
            double mKgCell, double cpMassKJ, out double tOutSub,
            Dictionary<int, double[]> rxBook65 = null, bool bookMutate65 = false)
        {
            double tLocal = tC;
            double qAll = ApplyReactionsCore(reactor, N, volumeM3, dtSec, ref tLocal, pBar, flowM3h, mKgCell, cpMassKJ, rxBook65, bookMutate65);
            tOutSub = tLocal;
            return qAll;
        }

        private static readonly HashSet<int> _kDtWarnLogged = new HashSet<int>(); // v55.3 (реестр п.63): одноразовые предупреждения k·Δt_sub

        private static double ApplyReactionsCore(SceneObject reactor, double[] N, double volumeM3, double dtSec, ref double tC, double pBar, double flowM3h,
            double mKgCell, double cpMassKJ, Dictionary<int, double[]> rxBook65 = null, bool bookMutate65 = false)
        {
            if (N == null || reactor.Reactions == null || reactor.Reactions.Count == 0) return 0.0;
            const double R = 8.314;
            double TK = Math.Max(1.0, tC + 273.15);
            double V = Math.Max(1e-6, volumeM3);
            double qTotal = 0.0;
            int maxC = ComponentLibrary.MaxComponents;

            // === Спринт 7: селектор модели реактора (CSTR / PFR) ===================
            // CSTR (по умолчанию): один шаг — extent = r(C_ячейки)·V·Δt (прежняя семантика,
            // совместимость со старыми проектами).
            // PFR: n последовательных подшагов по Δt/n; концентрация пересчитывается на
            // каждом подшаге, поэтому конверсия за тик сходится (n→∞) к точному решению
            // plug-flow: X = 1 − exp(−k·Δt) для первого порядка и X = k·Δt/(1+k·Δt) для
            // второго (реагент расходуется, подпитки внутри подшага нет).
            // Один CSTR-шаг — это шаг Эйлера: при больших k·Δt он завышает конверсию,
            // PFR-подшаги — нет (и стабильны при любом k·Δt).
            bool pfr = string.Equals(reactor.ReactorModel, "PFR", StringComparison.OrdinalIgnoreCase);
            int substeps = pfr ? Math.Max(1, Math.Min(500, reactor.ReactorSteps)) : 1;
            // v55.5 (реестр п.26): авто-подбор substeps PFR (опция ReactorAutoSteps, дефолт ВЫКЛ):
            // целевой критерий k·Δt_sub ≤ 0.1 — число подшагов доводится до k·Δt/0.1 (кламп 500)
            if (pfr && reactor.ReactorAutoSteps && reactor.Reactions != null)
            {
                double kMax26 = 0.0;
                foreach (var rx26 in reactor.Reactions)
                    if (rx26.ArrA > 0 && rx26.Ea > 0)
                        kMax26 = Math.Max(kMax26, rx26.ArrA * Math.Exp(-rx26.Ea * 1000.0 / (Math.Max(1.0, tC + 273.15) * 8.314)));
                if (kMax26 > 1e-12)
                {
                    int need26 = (int)Math.Ceiling(kMax26 * dtSec / 0.1);
                    if (need26 > substeps) substeps = Math.Min(500, need26);
                }
            }
            double dtSub = dtSec / substeps;

            var nFrom0 = new Dictionary<ReactorReaction, double>();
            var converted = new Dictionary<ReactorReaction, double>();
            foreach (var rx in reactor.Reactions)
            {
                nFrom0[rx] = (rx.FromIndex >= 0 && rx.FromIndex < maxC && rx.FromIndex < N.Length) ? Math.Max(0.0, N[rx.FromIndex]) : 0.0;
                converted[rx] = 0.0;
            }

            for (int step = 0; step < substeps; step++)
            {
                // v46 (A3): температура подшага — тепловое состояние (экзотермия разогревает,
                // эндотермия охлаждает) → Аррениус пересчитывается. Без mKgCell/cpMassKJ —
                // изотермическое поведение (совместимость со старыми проектами).
                for (int j65 = 0; j65 < reactor.Reactions.Count; j65++)
                {
                    var rx = reactor.Reactions[j65];
                    if (rx.RatePerHour > 0) continue; // v58.9.90: реакции со скоростью в 1/ч обрабатываются отдельно после цикла
                    if (rx.FromIndex < 0 || rx.FromIndex >= maxC || rx.ToIndex < 0 || rx.ToIndex >= maxC) continue;
                    double nFrom = (rx.FromIndex < N.Length) ? Math.Max(0.0, N[rx.FromIndex]) : 0.0;
                    if (nFrom <= 1e-12) continue;

                    double extent;
                    if (rx.ArrA > 0 && rx.Ea > 0)
                    {
                        // Аррениус: k [1/с·(кмоль/м³)^(1-n)] — от температуры ПОДШАГА (v46)
                        double TKlocal = tC + 273.15;
                        double k = rx.ArrA * Math.Exp(-rx.Ea * 1000.0 / (R * TKlocal));
                        // v55.3 (реестр п.63): предупреждение о грубом подшаге PFR (k·Δt_sub > 0.1)
                        if (k * dtSub > 0.1 && _kDtWarnLogged.Add(reactor.Id))
                            SessionLog.Write($"Реактор «{reactor.Name}»: k·Δt_sub = {(k * dtSub):0.##} > 0.1 — конверсия PFR-подшага груба, увеличьте ReactorSteps");
                        double C_A = nFrom / V;
                        double n = Math.Max(0.0, rx.Order);
                        // rate = k·C^n [кмоль/(м³·с)] → extent = rate·V·Δt_sub, кап на XMax
                        double rate = k * Math.Pow(Math.Max(0.0, C_A), n);
                        extent = rate * V * dtSub;
                    }
                    else
                    {
                        // Старый формат: доля конверсии из Equation
                        double conv;
                        if (!ExpressionCompiler.TryEvaluate(rx.Equation, flowM3h, pBar, tC, ToFractions(N), out conv))
                            conv = ExpressionCompiler.EvaluateCompat(rx.Equation, flowM3h, pBar, tC, ToFractions(N));
                        conv = Math.Max(0.0, Math.Min(rx.XMax, conv));
                        extent = nFrom * conv;
                    }

                    // ПАКЕТ 65, Блок 2.2 (САНКЦИЯ): КУМУЛЯТИВНЫЙ предел Xmax за ПРОГОН —
                    // доля превращённого от поступившего (приток + начальный инвентарь)
                    // ≤ Xmax; ДО ПАКЕТА 65 потолка не было (кламп за применение/тик —
                    // 20 %·0.95^n давал 0.5 % при Xmax=0.9: кумулятив 97.5 % > 90 %).
                    double[] b65 = null;
                    if (rxBook65 != null && rxBook65.TryGetValue(j65, out b65) && b65 != null)
                    {
                        double allowed65 = Math.Max(0.0, rx.XMax * b65[0] - b65[1]); // остаток потолка, кмоль FromIndex
                        if (extent > allowed65) extent = allowed65;
                    }

                    // Кап XMax: в PFR — кумулятивный по тику (всего не больше N0·XMax),
                    // в CSTR — как раньше, на один шаг.
                    double cap;
                    if (pfr)
                    {
                        double remain = nFrom0[rx] * Math.Max(0.0, Math.Min(1.0, rx.XMax)) - converted[rx];
                        cap = Math.Max(0.0, remain);
                    }
                    else cap = nFrom * Math.Max(0.0, Math.Min(1.0, rx.XMax));
                    extent = Math.Min(extent, cap);
                    if (extent <= 0) continue;

                    double nuF = Math.Max(0.0, rx.NuFrom);
                    double nuT = Math.Max(0.0, rx.NuTo);
                    // Мольный баланс: N_A -= ν_A·ξ, N_B += ν_B·ξ.
                    // Если ν_A > доступного N_A — extent сжимается до полного расхода A:
                    // ξ_real = min(ξ, N_A/ν_A) — тогда стехиометрия сохраняется точно.
                    double extentReal = (nuF > 1e-12) ? Math.Min(extent, nFrom / nuF) : extent;
                    // v55.3 (реестр п.63): авто-дробление шага ЭНЕРГИИ: если |ΔT| подшага > 10 К,
                    // extent применяется частями (до 20 делений) — локальный разогрев не «прыгает»
                    int div63 = 1;
                    if (mKgCell > 1e-6 && cpMassKJ > 0.01)
                    {
                        double dTfull63 = extentReal * rx.DHr / (mKgCell * cpMassKJ);
                        if (Math.Abs(dTfull63) > 10.0) div63 = Math.Min(20, (int)Math.Ceiling(Math.Abs(dTfull63) / 10.0));
                    }
                    for (int part63 = 0; part63 < div63; part63++)
                    {
                        double extPart = extentReal / div63;
                        N[rx.FromIndex] = Math.Max(0.0, N[rx.FromIndex] - nuF * extPart);
                        N[rx.ToIndex] += nuT * extPart;
                        converted[rx] += extPart;
                        qTotal += extPart * rx.DHr;
                        // ПАКЕТ 65 Блок 2.2: запись «превращено» (кмоль FromIndex = ν_из·ξ)
                        if (b65 != null && bookMutate65) b65[1] += nuF * extPart;
                        // v46 (A3): локальный подъём температуры подшага (тепло реакции)
                        if (mKgCell > 1e-6 && cpMassKJ > 0.01 && Math.Abs(extPart * rx.DHr) > 1e-12)
                        {
                            double dTsub = extPart * rx.DHr / (mKgCell * cpMassKJ); // кДж / (кг·кДж/(кг·К)) = К
                            tC = Math.Max(-100.0, Math.Min(2000.0, tC + dTsub));
                        }
                    }
                }
            }

            // v58.9.90: реакции со скоростью RatePerHour [1/ч] — один раз за тик, не по подшагам.
            // X_шаг = 1 - exp(-k · dtSec / 3600) — конверсия пропорциональна времени, не числу тиков.
            // ПАКЕТ 65 Блок 2.2: единый кумулятивный предел Xmax и для RatePerHour.
            for (int j90 = 0; j90 < reactor.Reactions.Count; j90++)
            {
                var rx = reactor.Reactions[j90];
                if (rx.RatePerHour <= 0) continue;
                if (rx.FromIndex < 0 || rx.FromIndex >= maxC || rx.ToIndex < 0 || rx.ToIndex >= maxC) continue;
                double nFrom90 = (rx.FromIndex < N.Length) ? Math.Max(0.0, N[rx.FromIndex]) : 0.0;
                if (nFrom90 <= 1e-12) continue;
                double frac90 = 1.0 - Math.Exp(-rx.RatePerHour * dtSec / 3600.0);
                double ext90 = nFrom90 * frac90;
                // ПАКЕТ 65 Блок 2.2: кумулятивный потолок — превращено ≤ XMax·поступило (кмоль)
                double[] b90 = null;
                if (rxBook65 != null && rxBook65.TryGetValue(j90, out b90) && b90 != null)
                {
                    double allowed90 = Math.Max(0.0, rx.XMax * b90[0] - b90[1]);
                    if (ext90 > allowed90) ext90 = allowed90;
                }
                if (ext90 <= 0) continue;
                N[rx.FromIndex] = Math.Max(0.0, N[rx.FromIndex] - ext90);
                N[rx.ToIndex] = Math.Max(0.0, N[rx.ToIndex] + ext90 * (rx.NuTo / Math.Max(1e-9, rx.NuFrom)));
                if (rx.DHr != 0.0) tC += rx.DHr * ext90 / Math.Max(1e-9, mKgCell * cpMassKJ);
                if (b90 != null && bookMutate65) b90[1] += ext90; // превращено (кмоль FromIndex)
            }

            // Защита от отрицательных молей — всегда, независимо от теплового эффекта
            for (int i = 0; i < N.Length; i++) if (N[i] < 0) N[i] = 0;
            return qTotal;
        }

                /// <summary>Моли [кмоль] → мольные доли (для Equation-формата).</summary>
        private static double[] ToFractions(double[] N)
        {
            double s = N.Sum();
            if (s <= 1e-12) return new double[N.Length];
            var x = new double[N.Length];
            for (int i = 0; i < N.Length; i++) x[i] = N[i] / s;
            return x;
        }
    }

    public static class HydraulicEngine
    {
        // Один генератор шума на весь движок: раньше new Random(Environment.TickCount)
        // создавался в каждом тике — при быстрых тиках сид совпадал и шум «залипал».
        private static readonly Random _noiseRand = Random.Shared;

        // v55.5 (реестр п.18): замер производительности B4 — пересборки сети (число + суммарные мс).
        // Сброс — HydraulicEngine.ResetBuildStats() (UI/эталоны).
        public static int NetworkBuilds;
        public static double BuildMsTotal;
        public static void ResetBuildStats() { NetworkBuilds = 0; BuildMsTotal = 0.0; }

        // v58.9.130: релаксация показания датчика, первый порядок по ВРЕМЕНИ.
        // alpha = 1 - exp(-dt/tau) — физическое время не зависит от шага.
        public static double RelaxSensorValue(double prev, double raw, double dt, double tau)
        {
            if (double.IsNaN(prev) || tau <= 0.0 || dt <= 0.0) return raw;
            return prev + (raw - prev) * (1.0 - Math.Exp(-dt / tau));
        }

        public static double CalculateDensity(double[] moleFractions, double tC, double pBar, bool? usePR = null)
        {
            if (double.IsNaN(tC)) tC = 20.0; if (double.IsNaN(pBar) || pBar <= 0) pBar = 1.0;
            if (moleFractions == null || moleFractions.Sum() <= 1e-9) return PhysicalConstants.DefaultDensityKgM3;

            // Кэш: один флеш на уникальную комбинацию (состав, T, P) вместо сотен за тик
            bool usePR70 = usePR ?? FlashEngine.PreferPR; // v70 (п.27): контекстный флаг
            long key = PropertyCache.Key(moleFractions, tC, pBar, usePR70);
            double cached;
            if (PropertyCache.TryGet(key, out cached)) return cached;

            double rho = CalculateDensityUncached(moleFractions, tC, pBar, usePR70);
            PropertyCache.Put(key, rho);
            return rho;
        }

        private static double CalculateDensityUncached(double[] moleFractions, double tC, double pBar, bool usePR)
        {
            bool hasValid = false; for (int i = 0; i < Math.Min(ComponentLibrary.MaxComponents, moleFractions.Length); i++) if (moleFractions[i] > 0 && i < ComponentLibrary.Items.Count) { hasValid = true; break; }
            if (!hasValid) return PhysicalConstants.DefaultDensityKgM3;
            var fl = usePR ? FlashEngine.CalculatePR(moleFractions, CompositionBasis.MolePercent, pBar, tC) : null; // v70 (п.27): контекстный флаг
            if (fl == null) fl = FlashEngine.FromMoleFractions(moleFractions, pBar, tC);
            if (fl.Beta <= 0.001) return CalculateLiquidDensity(fl.X, tC);
            if (fl.Beta >= 0.999) return CalculateVaporDensity(fl.Y, pBar, tC);
            double rhoL = CalculateLiquidDensity(fl.X, tC); double rhoV = CalculateVaporDensity(fl.Y, pBar, tC); double beta = fl.Beta;
            return 1.0 / (beta / Math.Max(1e-3, rhoV) + (1.0 - beta) / Math.Max(1e-3, rhoL));
        }

        /// <summary>v49 (разбор п.1): валидация связей — единая точка для UI и эталонов.
        /// «Отвязанный» (замороженный) конец — НЕ ошибка: связь ждёт посадки на новый объект.</summary>
        public static List<string> ValidateConnections(List<SceneObject> objects, List<SceneConnection> connections)
        {
            var errors = new List<string>();
            var ids49 = new HashSet<int>(objects.Select(o => o.Id));
            foreach (var c in connections)
            {
                if (!ids49.Contains(c.FromId) && !(c.FrozenFromX != 0 && c.FrozenFromY != 0)) errors.Add($"Связь «{c.Name}» ссылается на несуществующий объект А.");
                if (!ids49.Contains(c.ToId) && !(c.FrozenToX != 0 && c.FrozenToY != 0)) errors.Add($"Связь «{c.Name}» ссылается на несуществующий объект Б.");
            }
            return errors;
        }

        /// <summary>v48 (оформление п.4): показания датчика, «посаженного» на трубопровод.
        /// Давление — линейная интерполяция между узлами связи (R равномерен по длине трубы);
        /// расход — модуль Q связи; температура — интерполяция по узлам (NaN одного конца —
        /// значение другого); состав — инвентарь связи. Связь с одним «живым» концом — не читается.</summary>
        public static (bool ok, double q, double p, double t, double[] mole) SensorOnPipeReading(HydraulicResult res, SceneObject sensor)
        {
            if (res == null || sensor == null || !sensor.SensorOnPipe) return (false, 0.0, 0.0, double.NaN, null);
            var e = res.Edges.FirstOrDefault(x => x.ConnId == sensor.SensorPipeConnId);
            if (e == null) return (false, 0.0, 0.0, double.NaN, null);
            var a = res.Nodes.FirstOrDefault(n => n.Key == e.NodeAKey);
            var b = res.Nodes.FirstOrDefault(n => n.Key == e.NodeBKey);
            if (a == null || b == null) return (false, 0.0, 0.0, double.NaN, null);
            double tt = Math.Max(0.0, Math.Min(1.0, sensor.SensorPipeT));
            double p = a.Pressure + (b.Pressure - a.Pressure) * tt;
            double ta = a.Temperature, tb = b.Temperature;
            double temp;
            if (double.IsNaN(ta) && double.IsNaN(tb)) temp = double.NaN;
            else if (double.IsNaN(ta)) temp = tb;
            else if (double.IsNaN(tb)) temp = ta;
            else temp = ta + (tb - ta) * tt;
            return (true, Math.Abs(e.Q), p, temp, e.MoleFractions);
        }

        public static double CalculateLiquidDensity(double[] moleFractions, double tC)
        {
            long key = PropertyCache.Key(moleFractions, tC, -1.0) ^ 0x4C4951;
            double cached;
            if (PropertyCache.TryGet(key, out cached)) return cached;
            // v39 (ревью 7): корректное правило смешения жидкости — по МАССОВЫМ долям:
            // 1/ρ = Σ w_i/ρ_i, w_i = x_i·M_i / Σ(x_j·M_j). Прежнее «1/ρ = Σ x_i/ρ_i» не
            // соответствует ни одному правилу (заметная ошибка для воды/углеводородов).
            int maxC = Math.Min(ComponentLibrary.MaxComponents, moleFractions.Length);
            double massTotal = 0, invRho = 0;
            for (int i = 0; i < maxC; i++)
                if (i < ComponentLibrary.Items.Count && moleFractions[i] > 0)
                {
                    double m = ComponentLibrary.Items[i].MolarMass > 0 ? ComponentLibrary.Items[i].MolarMass : 100.0;
                    double w = moleFractions[i] * m;
                    massTotal += w;
                    invRho += w / Math.Max(1.0, ComponentLibrary.Items[i].LiquidDensity(tC));
                }
            if (massTotal > 0) invRho = invRho / massTotal;
            // v58.3 (СП-А Д-Ф-1, решение владельца 03.12): пустой состав — НЕ бесконечная плотность.
            // Прежде: 1/max(1e-9, 0) = 1e9 кг/м³ → сид R35-б (HydrostaticP) 588/133023 бар на Tank
            // без состава (сцена 6.2) → клампы w48, ANOM, «рэтчет». Фолбэк — дефолтная плотность;
            // красный сигнал пользователю — Д-Ф-2 (валидация в BuildNetwork, шлюз res.Errors).
            double rho = massTotal > 0 ? Math.Max(1.0, 1.0 / Math.Max(1e-9, invRho)) : PhysicalConstants.DefaultDensityKgM3;
            PropertyCache.Put(key, rho);
            return rho;
        }

        public static double CalculateVaporDensity(double[] moleFractions, double pBar, double tC)
        {
            long key = PropertyCache.Key(moleFractions, tC, pBar) ^ 0x564150;
            double cached;
            if (PropertyCache.TryGet(key, out cached)) return cached;
            double mw = 0; int maxC = Math.Min(ComponentLibrary.MaxComponents, moleFractions.Length);
            for (int i = 0; i < maxC; i++) if (i < ComponentLibrary.Items.Count && moleFractions[i] > 0) mw += moleFractions[i] * ComponentLibrary.Items[i].MolarMass;
            double P = (Math.Max(0.0, pBar) + 1.01325) * 1e5; double T = Math.Max(1.0, tC + 273.15); if (mw < 1) mw = 100;
            double rho = (P * mw / 1000.0) / (8.314 * T);
            PropertyCache.Put(key, rho);
            return rho;
        }

        /// <summary>v75 (КП2.1-С1): режим и C двухфазного фактора С РЕБРА. Режим: связь
        /// TwoPhaseMode ≥ 0 переопределяет настройку сцены; C: связь TwoPhaseC > 0 переопределяет
        /// глобальное значение. ПРИБЛИЖЕНИЕ (Chisholm-образец, Lockhart-Martinelli): константы C
        /// зависят от наклона/диаметра/σ — точные значения уточняются; карты режимов не введены
        /// (решение владельца КП2.1-С1 — без данных поверхностного натяжения это фикция).</summary>
        public static (PipeTwoPhaseMode mode, double c) TwoPhaseEdgeConfig(SceneConnection conn, HydraulicSettings settings)
        {
            if (settings == null) return (PipeTwoPhaseMode.Off, 12.0);
            if (conn == null) return (settings.TwoPhasePipe, settings.TwoPhaseCStratified);
            var mode = conn.TwoPhaseMode >= 0 ? (PipeTwoPhaseMode)conn.TwoPhaseMode : settings.TwoPhasePipe;
            double c = (!double.IsNaN(conn.TwoPhaseC) && conn.TwoPhaseC > 0) ? conn.TwoPhaseC
                : (mode == PipeTwoPhaseMode.Slug ? settings.TwoPhaseCSlug : settings.TwoPhaseCStratified);
            return (mode, c);
        }

        /// <summary>v74 (реестр п.14): фактор двухфазного потока Lockhart-Martinelli
        /// (Chisholm-образец): φ² = 1 + C/X + 1/X²; X_tt по массовой доле газа из flash.
        /// Вне двухфазной зоны (β ≤ 0.02 / ≥ 0.98) — 1.0 (однофазная труба, прежнее поведение).
        /// Кламп φ² ∈ [1, 1000].</summary>
        public static double TwoPhaseFactor(double[] moleFractions, double tC, double pBar, HydraulicSettings settings, bool? usePR = null)
        {
            if (settings == null) return 1.0;
            double c74 = settings.TwoPhasePipe == PipeTwoPhaseMode.Slug ? settings.TwoPhaseCSlug : settings.TwoPhaseCStratified; // v75: C по режиму
            return TwoPhaseFactorCore(moleFractions, tC, pBar, settings.TwoPhasePipe, c74, usePR);
        }

        /// <summary>v75 (КП2.1-С1): тот же фактор с разрешёнными режимом/C ребра.</summary>
        public static double TwoPhaseFactorConn(SceneConnection conn, double[] moleFractions, double tC, double pBar, HydraulicSettings settings, bool? usePR = null)
        {
            var (mode, c) = TwoPhaseEdgeConfig(conn, settings);
            return TwoPhaseFactorCore(moleFractions, tC, pBar, mode, c, usePR);
        }

        private static double TwoPhaseFactorCore(double[] moleFractions, double tC, double pBar, PipeTwoPhaseMode mode, double c, bool? usePR = null)
        {
            if (mode == PipeTwoPhaseMode.Off || moleFractions == null || moleFractions.Sum() <= 1e-9) return 1.0;
            if (double.IsNaN(tC) || double.IsNaN(pBar) || pBar <= 0) return 1.0;
            var fr = FlashEngine.FlashFor(moleFractions, pBar, tC, usePR);
            if (fr == null || fr.SinglePhase || fr.Beta <= 0.02 || fr.Beta >= 0.98) return 1.0;
            double mGas = fr.Beta * fr.Mvap;
            double mLiq = (1.0 - fr.Beta) * fr.Mliq;
            double xG = mGas / Math.Max(1e-9, mGas + mLiq);
            if (xG <= 1e-6 || xG >= 0.999) return 1.0;
            double rhoG = CalculateVaporDensity(fr.Y, pBar, tC);
            double rhoL = CalculateLiquidDensity(fr.X, tC);
            double muG = CalculateViscosity(fr.Y, tC, pBar, usePR);
            double muL = CalculateViscosity(fr.X, tC, pBar, usePR);
            double Xtt = Math.Pow((1.0 - xG) / xG, 0.9)
                       * Math.Sqrt(rhoG / Math.Max(1e-9, rhoL))
                       * Math.Pow(muL / Math.Max(1e-9, muG), 0.1); // R34 (2.6, ревью): (μL/μG)^0.1 — классический Lockhart-Martinelli (инверсия была: μL/μG=100 → φ² ×2.7)
            Xtt = Math.Max(1e-6, Xtt);
            double phi2 = 1.0 + c / Xtt + 1.0 / (Xtt * Xtt);
            return Math.Min(1000.0, Math.Max(1.0, phi2));
        }

        public static double CalculateViscosity(double[] moleFractions, double tC, double pBar, bool? usePR = null)
        {
            if (moleFractions == null || moleFractions.Sum() <= 1e-9) return PhysicalConstants.DefaultDynamicViscosityPaS;
            bool usePR70 = usePR ?? FlashEngine.PreferPR; // v70 (п.27): контекстный флаг
            long key = PropertyCache.Key(moleFractions, tC, pBar, usePR70) ^ 0x56495343;
            double cached;
            if (PropertyCache.TryGet(key, out cached)) return cached;
            var fl = usePR70 ? FlashEngine.CalculatePR(moleFractions, CompositionBasis.MolePercent, pBar, tC) : null; // v70 (п.27): контекстный флаг
            if (fl == null) fl = FlashEngine.FromMoleFractions(moleFractions, pBar, tC);
            bool isGas = fl.Beta > 0.5;
            double visc = 0;
            double[] mass = TemperaturePropagator.MassFromMole(moleFractions);
            if (mass == null) return PhysicalConstants.DefaultDynamicViscosityPaS;
            int maxC = Math.Min(ComponentLibrary.MaxComponents, moleFractions.Length);
            for (int i = 0; i < maxC; i++)
            {
                if (mass[i] > 0) visc += mass[i] * ComponentLibrary.Items[i].Viscosity(tC, isGas);
            }
            visc = Math.Max(1e-6, visc);
            PropertyCache.Put(key, visc);
            return visc;
        }

        public static double HxCpVolume(HydraulicResult res, string nodeKey, double tRef, HydraulicSettings settings)
        {
            var hn = res.FindNode(nodeKey); if (hn == null || hn.MoleFractions == null) return PhysicalConstants.DefaultDensityKgM3 * 2000.0;
            double[] w = TemperaturePropagator.MassFromMole(hn.MoleFractions); if (w == null) return PhysicalConstants.DefaultDensityKgM3 * 2000.0;
            double cp = 0; int maxC = Math.Min(ComponentLibrary.MaxComponents, w.Length);
            for (int i = 0; i < maxC && i < ComponentLibrary.Items.Count; i++) { if (w[i] <= 0) continue; var c = ComponentLibrary.Items[i]; cp += w[i] * c.HeatCapacityMass(tRef); }
            if (cp <= 1e-9) cp = 2.0; double mixRho = CalculateDensity(hn.MoleFractions, tRef, double.IsNaN(hn.Pressure) ? 1.0 : hn.Pressure, settings.UsePR); return mixRho * cp * 1000.0; // v70 (п.27)
        }

        public static HydraulicResult Calculate(List<SceneObject> objects, List<SceneConnection> connections, HydraulicSettings settings)
        {
            if (settings == null) settings = new HydraulicSettings();
            // Стационарный расчёт — по ФАКТИЧЕСКОМУ положению приводов (ревью v13 п.7):
            // MoveActuators(inf) убран — иначе res0 считался для Open, а первый тик стартует с ActualOpen,
            // и стартовое состояние _simState не соответствовало фактическому положению (скачок первого тика).

            var res = new HydraulicResult();
            var spec = BuildNetwork(objects, connections, settings, res);
            if (res.Errors.Count > 0) { res.Warnings.Add("Расчёт заблокирован: устраните ошибки валидации схемы."); return res; }

            var solved = Solve(spec, settings, objects);

            solved.HxSkipped = res.HxSkipped;
            foreach (var w in res.Warnings) if (!solved.Warnings.Contains(w)) solved.Warnings.Add(w);
            return solved;
        }

        public static HydraulicResult SimulateTick(List<SceneObject> objects, List<SceneConnection> connections, HydraulicSettings settings, SimulationState state, double dt)
        {
            if (settings == null) settings = new HydraulicSettings();
            // Guard (ревью v13 п.11): тик без состояния — явная ошибка, не NPE
            if (state == null)
            {
                var errRes = new HydraulicResult();
                errRes.Errors.Add("SimulateTick: state == null — динамический тик требует SimulationState.");
                return errRes;
            }
            if (dt <= 0 || dt > 60) dt = Math.Max(0.1, Math.Min(60, dt));
            settings.TimeStepSeconds = dt;
            // v45 (лог #4/#26/#36): выключение работающего насоса — полный гидравлический
            // перезапуск: тёплые давления/расходы после останова тянут сеть в «замороженное»
            // состояние (BiCGSTAB не тянет жёсткую матрицу, Ньютон ползёт микрошагами).
            // Сбрасываем тёплые P/Q в state (тепло, составы и содержимое труб НЕ трогаем):
            // следующий старт — холодный, как при запуске симуляции.
            bool coldReset45 = false;
            foreach (var po in objects)
                if (po != null && po.Kind == ObjectKind.Pump && !po.PumpRunning && po.PumpColdResetPending)
                {
                    po.PumpColdResetPending = false;
                    coldReset45 = true;
                }
            if (coldReset45)
            {
                state.Pressure.Clear();
                state.Flow.Clear();
                SessionLog.Write("СИСТЕМА: гидравлический перезапуск — выключен работающий насос, тёплые P/Q сброшены.");
            }
            MoveActuators(connections, dt);
            var res = new HydraulicResult(); long fp = SceneFingerprint(objects, connections, settings); NetworkSpec spec;
            NetworkDynState dynTick;
            if (state.CachedSpec != null && state.CachedFingerprint == fp) { spec = state.CachedSpec; dynTick = state.CachedDyn; if (dynTick == null) { dynTick = NetworkDynState.From(spec); state.CachedDyn = dynTick; } RefreshDynamicBoundaryConditions(spec, objects, settings, connections, dynTick, state); } // v55.17 (п.98) // v53 (B4/B1) // v65 (этап 3): refresh пишет только в dyn // v58.9.157 (Ш2′b): state прокинут — Refresh видит Flow/PipeInventories
            else
            {
                var swBuild18 = System.Diagnostics.Stopwatch.StartNew();
                spec = BuildNetwork(objects, connections, settings, res, state); // v58.9.150 (D1)
                swBuild18.Stop();
                BuildMsTotal += swBuild18.Elapsed.TotalMilliseconds; NetworkBuilds++;
                if (res.Errors.Count > 0) return res;
                state.CachedSpec = spec; state.CachedFingerprint = fp; state.HxSkippedCache = res.HxSkipped;
                dynTick = NetworkDynState.From(spec); state.CachedDyn = dynTick; // v65 (этап 3)
                RefreshDynamicBoundaryConditions(spec, objects, settings, connections, dynTick, state); // v58.9.30 (Д1): пересчёт R/rho; v58.9.150 (D1): единый V_gas
            }

            // v84 (КП2.1-В2): снимок масс ёмкостей ДО шага — критерий равновесия меряет изменение за тик.
            var capBeforeV2 = CapacitySnapshot(objects);
            var result = Solve(spec, settings, objects, state, dynTick);
            result.HxSkipped = res.HxSkipped.Count > 0 ? res.HxSkipped : state.HxSkippedCache;
            foreach (var w in res.Warnings) if (!result.Warnings.Contains(w)) result.Warnings.Add(w);

            // v56 (реестр п.1): колонна-абсорбер — внутренняя физика тарелок ПОСЛЕ решения сети
            if (result.Errors.Count == 0)
                ColumnEngine.StepColumns(objects, result, connections, settings, dt, result.Warnings);
            // v60 (реестр п.120, полный Т3): расчётный терминал — чёрный ящик метода ПОСЛЕ решения сети
            if (result.Errors.Count == 0)
                TerminalEngine.StepTerminals(objects, result, connections, dt, result.Warnings);
            // v84 (КП2.1-В2): решение коллегии — «Converged» в динамике только при ОБА флагах:
            // NodeBalanceOk (узловая невязка) И StateEquilibrium (max |dM/dt|·dt/M < eps по ёмкостям).
            // «Сошлось за счёт ёмкости» = валидный режим, но называется «дин. равновесие
            // (dynamic equilibrium reached)», а не «сошлось». Статика не тронута.
            result.NodeBalanceOk = result.Converged;
            // Первый тик (TickCount==0): массы инициализируются (0 → начальное) — прирост не
            // физический процесс, критерий равновесия к нему не применяем (эталон V553: тик 1).
            bool seOkV2 = ComputeStateEquilibrium(capBeforeV2, objects, settings.StateEquilibriumEps, out double seMaxV2);
            if (state.TickCount == 0) { seOkV2 = true; seMaxV2 = 0.0; }
            result.StateEquilibrium = seOkV2;
            result.StateEquilibriumMax = seMaxV2;
            // w12 (f2, К1-семантика — РЕШЕНИЕ ВЛАДЕЛЬЦА 03:3x 18.11, пере-эталонирование В2):
            // «дин. равновесие» = NB=true && SE=false — сеть сошлась честно, дисбаланс поглощён
            // аккумулятором масс (валидный рабочий режим, а не отказ). NB=false → всегда «НЕ СОШЛОСЬ».
            // Converged = NodeBalanceOk (без SE): SE идёт отдельным примечанием, не блокирует статус.
            if (settings.SimMode)
            {
                result.Converged = result.NodeBalanceOk;
                result.ConvergenceNote = result.StateEquilibrium
                    ? null
                    : "dynamic equilibrium reached: невязка узлов в допуске, дисбаланс поглощён аккумулятором масс";
            }
            else { result.StateEquilibrium = true; result.ConvergenceNote = null; }
            if (result.Errors.Count == 0) { state.SimulationTime += dt; state.TickCount++; }
            if (settings.SimMode && settings.AddNoise) ApplyNoise(result, settings.NoiseAmplitude);
            return result;
        }

        /// <summary>v84 (КП2.1-В2): снимок масс ёмкостей по КОПИЯМ объектов (источник правды для UI).
        /// Tank/Separator/Reactor (+фазные сепараторы): LiquidMass+VaporMass, кг; Column: сумма тарелок.</summary>
        private static Dictionary<int, double> CapacitySnapshot(List<SceneObject> objects)
        {
            var snap = new Dictionary<int, double>();
            if (objects == null) return snap;
            foreach (var o in objects)
            {
                if (o == null) continue;
                double m = 0.0;
                if (o.Kind == ObjectKind.Tank || o.Kind == ObjectKind.Separator || o.IsPhaseSeparator || o.Kind == ObjectKind.Reactor)
                {
                    m = Math.Max(0.0, o.LiquidMass) + Math.Max(0.0, o.VaporMass);
                    if (o.IsPhaseSeparator) m += Math.Max(0.0, o.WaterMass); // R38 (P1-1, Э17): вода в снапшоте — критерий равновесия видит водный слой
                }
                else if (o.Kind == ObjectKind.Column)
                {
                    if (o.ColumnTrayStates != null)
                        foreach (var t in o.ColumnTrayStates) if (t != null) m += Math.Max(0.0, t.LiquidMass) + Math.Max(0.0, t.VaporMass);
                    m += Math.Max(0.0, o.LiquidMass) + Math.Max(0.0, o.VaporMass);
                }
                else continue;
                snap[o.Id] = m;
            }
            return snap;
        }

        /// <summary>v84 (КП2.1-В2): равновесие = max по ёмкостям |M(t)−M(t−dt)| / max(M, 0.01 кг) &lt; eps.
        /// Пустая ёмкость, наполняющаяся каплей, честно НЕ считается равновесием (знаменатель 10 г).</summary>
        private static bool ComputeStateEquilibrium(Dictionary<int, double> before, List<SceneObject> objects, double eps, out double maxRel)
        {
            maxRel = 0.0;
            if (before == null || before.Count == 0) return true;
            var after = CapacitySnapshot(objects);
            foreach (var kv in before)
            {
                after.TryGetValue(kv.Key, out double mAfter);
                double denom = Math.Max(Math.Max(kv.Value, mAfter), 0.01);
                double rel = Math.Abs(mAfter - kv.Value) / denom;
                if (rel > maxRel) maxRel = rel;
            }
            return maxRel < eps;
        }

        /// <summary>Единая формулировка статуса сходимости для логов/UI/отчётов.
        /// w12 (f2, К1-семантика — решение владельца 03:3x 18.11): «дин. равновесие» =
        /// NB=true && SE=false; NB=false → «НЕ сошлось» (раньше В2 называл так обратную
        /// комбинацию NB=false && SE=true — противоречие протоколу К1 устранено).</summary>
        public static string ConvergenceStatusLabel(HydraulicResult r)
        {
            if (r == null) return "—";
            if (!r.NodeBalanceOk) return "НЕ сошлось";
            if (!r.StateEquilibrium) return "дин. равновесие (за счёт ёмкости)";
            return "сошлось";
        }

        /// <summary>v85 (КП2.1-В8): перечень низкодостоверных Psat-веществ сцены — из составов
        /// объектов (Composition/Liquid/Vapor/Water + тарелки колонн). null — все вещества сцены
        /// с проверенными константами.</summary>
        public static string PsatConfidenceNote(List<SceneObject> objects)
        {
            if (objects == null || ComponentLibrary.Items.Count == 0) return null;
            var idx = new SortedSet<int>();
            void Add(List<double> comp) { if (comp == null) return; for (int i = 0; i < comp.Count && i < ComponentLibrary.Items.Count; i++) if (comp[i] > 1e-6) idx.Add(i); }
            foreach (var o in objects)
            {
                if (o == null) continue;
                Add(o.Composition); Add(o.LiquidComposition); Add(o.VaporComposition); Add(o.WaterComposition);
                if (o.Kind == ObjectKind.Column && o.ColumnTrayStates != null)
                    foreach (var t in o.ColumnTrayStates) { if (t == null) continue; Add(t.LiquidComposition); Add(t.VaporComposition); }
            }
            if (idx.Count == 0) return null;
            var low = new List<string>();
            foreach (var i in idx)
                if (i < ComponentLibrary.Items.Count && ComponentLibrary.Items[i] != null && ComponentLibrary.Items[i].LowConfidence)
                    low.Add(ComponentLibrary.Items[i].Name);
            return low.Count == 0 ? null : "Psat-данные веществ — предварительные (low confidence): " + string.Join(", ", low);
        }

        private static void ApplyNoise(HydraulicResult res, double amp)
        {
            if (amp <= 0) return;
            var rand = _noiseRand;
            foreach (var e in res.Edges)
            {
                if (Math.Abs(e.Q) > 1e-6) { double factor = 1.0 + (rand.NextDouble() - 0.5) * amp; e.Q *= factor; }
            }

            foreach (var n in res.Nodes)
            {
                if (!double.IsNaN(n.Pressure) && n.Pressure > 0.05) { double factor = 1.0 + (rand.NextDouble() - 0.5) * amp * 0.2; n.Pressure *= factor; }
            }

            foreach (var n in res.Nodes)
            {
                if (!double.IsNaN(n.Temperature)) n.Temperature += (rand.NextDouble() - 0.5) * amp * 100.0;
            }
        }

        /// <summary>v55.2 (ревью п.1/50): ЕДИНАЯ гидростатика двух несмешиваемых слоёв.
        /// P(штюцер на мировой высоте z) = P_газ + [ρ_W·(h_LW−z)⁺ + ρ_УВ·(h_GL−max(z,h_LW))⁺]·9.81/1e5,
        /// h_LW — верх слоя воды, h_GL — верх уровня жидкости (Nozzle.LevelWorldZ — единая геометрия B3).
        /// Раньше столб воды считался плотностью УВ (ρ_УВ) — давление под водой занижалось.</summary>
        /// <summary>R35-б (этап 2, P0-4): гидростатический столб от уровня до штюцера (бар) —
        /// БЕЗ давления подушки: P штюцера = P подушки + столб. Используется split'ом (pGuess
        /// из решённой сети) и HydrostaticP (поведение прежнее).</summary>
        /// <summary>R38 (В.3): стоячая голова избытка над кромкой (м): вертикаль — π/4·D²,
        /// сферический — R·SolveSphFrac(fExc), горизонтальный — R·(1−cos(SolveCylFrac(fExc))).</summary>
        internal static double ExcessHeadM(SceneObject o, double vExc)
        {
            if (o == null || vExc <= 0) return 0.0;
            double vv = Math.Max(0.0, o.Volume);
            if (vv <= 1e-9) return 0.0;
            if (o.VesselShape == VesselShape.Spherical)
                return Math.Max(0.01, o.VesselDiameter / 2.0) * Nozzle.SolveSphFrac(Math.Min(0.999, vExc / vv));
            if (o.VesselShape == VesselShape.Horizontal)
                return Math.Max(0.01, o.VesselDiameter / 2.0) * (1.0 - Math.Cos(Nozzle.SolveCylFrac(Math.Min(0.999, vExc / vv))));
            return vExc / Math.Max(1e-6, Math.PI / 4.0 * Math.Max(0.05, o.VesselDiameter) * Math.Max(0.05, o.VesselDiameter));
        }

        /// <summary>BUDcad 2.3-60 Блок 2'.3: НЕЯВНЫЙ ВОДОСЛИВ того же тика (backward Euler).
        /// Скалярное уравнение избытка столба над кромкой (форма ПАКЕТА 60 §2'.3):
        ///   V_жидк_new = V_жидк_old + (Q_in − Q_out)·dt − Q_w(h_new)·dt,
        ///   h_new = max(0, V_жидк_new − V_кромки)/A_пов,   Q_w(h) = C_w·s(h)·h^1.5,
        ///   s(h) = 0.5·(1+tanh(h/δ)) — тот же сатуратор, что в законе водослива (weirDelta38).
        /// F(V) = V − V_old − J·dt + C_w·s(h(V))·h(V)^1.5·dt монотонна по V (обе части растут)
        /// → бисекция с расширением верхней границы; сходимость ~45 делений до 1e-12·V,
        /// один вызов на ёмкость за тик. Возврат — ГОЛОВА h_new (м), пол 0.
        /// Гейт приёмника (EdgeEval по dpNet) в уравнение не входит: он режет ФАКТ отгрузки,
        /// а потенциал — та же физика, что прежде (недоотгрузка видна в RejectedV/SpillV).</summary>
        internal static double SolveWeirHeadImplicit60(double vLiqOld, double vCrest, double jNet, double aSurf, double cw, double dt)
        {
            if (cw <= 1e-12 || dt <= 0.0 || aSurf <= 1e-9) return Math.Max(0.0, vLiqOld - vCrest) / Math.Max(1e-9, aSurf);
            Func<double, double> hOf = v => Math.Max(0.0, v - vCrest) / aSurf;
            Func<double, double> qwOf = v =>
            {
                double h = hOf(v);
                return cw * 0.5 * (1.0 + Math.Tanh(h / 0.01)) * h * Math.Sqrt(h); // s(h)·h^1.5 — закон как в коде
            };
            Func<double, double> fOf = v => v - vLiqOld - jNet * dt + qwOf(v) * dt;
            double f0 = fOf(0.0);
            if (f0 >= 0.0) return hOf(0.0);          // избыток над кромкой осушается за тик — голова нулевая
            double hi = Math.Max(1e-6, vLiqOld + Math.Max(0.0, jNet) * dt + 1e-3);
            int guard60 = 0;
            while (fOf(hi) < 0.0 && guard60++ < 60) hi *= 2.0; // расширение бракета (монотонность гарантирует корень)
            if (fOf(hi) < 0.0) return hOf(hi);        // теоретически недостижимо; верх бракета
            double lo = 0.0;
            for (int it60 = 0; it60 < 100 && (hi - lo) > 1e-12 * Math.Max(1.0, hi); it60++)
            {
                double mid60 = 0.5 * (lo + hi);
                if (fOf(mid60) < 0.0) lo = mid60; else hi = mid60;
            }
            return hOf(0.5 * (lo + hi));
        }
        public static double HydrostaticColumn(SceneObject o, double zNz)
        {
            if (o == null) return 0.0;
            double hGL = Nozzle.LevelWorldZ(o, Math.Max(0.0, Math.Min(1.0, o.LiquidLevel)));
            double hLW = Nozzle.LevelWorldZ(o, Math.Max(0.0, Math.Min(Math.Max(0.0, Math.Min(1.0, o.LiquidLevel)), Math.Max(0.0, Math.Min(1.0, o.WaterLevel)))));
            int maxC = ComponentLibrary.MaxComponents;
            double[] lw = (o.LiquidComposition != null && o.LiquidComposition.Count > 0) ? o.LiquidComposition.ToArray() : (o.Composition != null ? o.Composition.ToArray() : new double[maxC]);
            double rhoUv = CalculateLiquidDensity(lw, o.Temperature);
            double rhoW = 0.0;
            if (o.WaterLevel > 1e-6)
            {
                double[] wc = (o.WaterComposition != null && o.WaterComposition.Count > 0 && o.WaterComposition.Sum() > 1e-9) ? o.WaterComposition.ToArray() : null;
                if (wc != null) { rhoW = CalculateLiquidDensity(wc, o.Temperature); if (rhoW <= 1e-9) rhoW = 1000.0; }
                else
                {
                    double[] xw = new double[maxC];
                    int iw = -1;
                    for (int i = 0; i < maxC && i < ComponentLibrary.Items.Count; i++)
                        if (string.Equals(ComponentLibrary.NameAt(i), "Вода", StringComparison.OrdinalIgnoreCase)) { iw = i; break; }
                    if (iw >= 0) xw[iw] = 1.0;
                    rhoW = (iw >= 0) ? CalculateLiquidDensity(xw, o.Temperature) : 1000.0;
                    if (rhoW <= 1e-9) rhoW = 1000.0;
                }
            }
            // УВ-столб над точкой: от max(z, h_LW) до h_GL (для точек выше слоя воды столб идёт от самой точки)
            double col = Math.Max(0.0, hLW - zNz) * rhoW + Math.Max(0.0, hGL - Math.Max(zNz, hLW)) * rhoUv;
            return col * 9.81 / 1e5;
        }

        public static double HydrostaticP(SceneObject o, double zNz)
        {
            if (o == null) return 0.001; // v58.6.4: пол 0.001 (согласование с v58.6.1/2)
            return Math.Max(0.001, o.GasPressure + HydrostaticColumn(o, zNz)); // R35-б: столб вынесен (этап 2) | v58.6.4: пол 0.001 (согласование с v58.6.1/2)
        }

        public static double ComputeFeedQ(HydraulicResult res, string nodeKey) { if (res == null || string.IsNullOrEmpty(nodeKey)) return 0; double q = 0; foreach (var e in res.Edges) { if (e.NodeBKey == nodeKey && e.Q > 0) q += e.Q; else if (e.NodeAKey == nodeKey && e.Q < 0) q += -e.Q; } return q * 3600.0; }

        /// <summary>Приводы арматуры: ActualOpen движется к Open со скоростью ActuatorRatePerSec.</summary>
        private static void MoveActuators(List<SceneConnection> connections, double dt)
        {
            if (connections == null) return;
            double rate = ArmatureFitting.ActuatorRatePerSec;
            foreach (var conn in connections)
            {
                if (conn?.Branches == null) continue;
                foreach (var br in conn.Branches)
                {
                    if (br?.Fittings == null) continue;
                    foreach (var f in br.Fittings)
                    {
                        if (f == null) continue;
                        double target = Math.Max(0.0, Math.Min(1.0, f.Open));
                        if (double.IsPositiveInfinity(dt)) { f.ActualOpen = target; continue; }
                        double step = rate * dt;
                        f.ActualOpen += Math.Max(-step, Math.Min(step, target - f.ActualOpen));
                    }
                }
            }
        }

        /// <summary>v53 (B1): плотность среды в трубе по фазе ШТЮЦЕРА (высота относительно
        /// уровня в мировой геометрии B3, релаксация ±0.2 м). Возвращает NaN, если фазную
        /// классификацию применить нельзя (обе фазы не заданы) — вызывающий код использует
        /// прежнюю логику v47. При жидкой/газовой фазе — соответствующая плотность,
        /// в зоне релаксации — взвешенная смесь.</summary>
        /// <summary>v55.4 (реестр п.51): фазная плотность ТРИ ЗОНЫ с водой: ниже верха водного
        /// слоя — ρ воды (WaterComposition; раньше вода игнорировалась и R трубы врал в 2–4×),
        /// между водой и уровнем — ρ УВ (LiquidComposition), выше уровня — ρ пара.
        /// Релаксация ±0.2 м на обеих границах. Публична для эталона.</summary>
        /// <summary>R39-2 (Р-10): состав ФАЗЫ штюцера ячейки (для Psat ребра). Тот же принцип
        /// полосы релаксации ±0.2 м (v51/v55.12): ниже верха водного слоя — вода (WaterComposition),
        /// ниже уровня — УВ (LiquidComposition), выше уровня+0.2 — пар (VaporComposition).
        /// null/флаг — фазный состав недоступен (не ячейка или состав не задан).</summary>
        public static (double[] X, bool IsLiquid) NozzlePhaseComposition(SceneObject o, Nozzle nz)
        {
            if (o == null || nz == null || !o.IsPhaseSeparator) return (null, false);
            double zNz = nz.GetWorldPosition(o).Item3;
            double levelZ = Nozzle.LevelWorldZ(o, Math.Max(0.0, Math.Min(1.0, o.LiquidLevel)));
            double waterZ = Nozzle.LevelWorldZ(o, Math.Max(0.0, Math.Min(Math.Max(0.0, Math.Min(1.0, o.LiquidLevel)), Math.Max(0.0, Math.Min(1.0, o.WaterLevel)))));
            if (zNz > levelZ + 0.2)
            {
                var vapC = (o.VaporComposition != null && o.VaporComposition.Count > 0 && o.VaporComposition.Sum() > 1e-6) ? o.VaporComposition.ToArray() : null;
                return (vapC, false);
            }
            if (zNz <= waterZ)
            {
                var wc = (o.WaterComposition != null && o.WaterComposition.Count > 0 && o.WaterComposition.Sum() > 1e-9) ? o.WaterComposition.ToArray() : null;
                if (wc == null)
                {
                    var lc = (o.LiquidComposition != null && o.LiquidComposition.Count > 0 && o.LiquidComposition.Sum() > 1e-6) ? o.LiquidComposition.ToArray() : null;
                    return (lc, true);
                }
                return (wc, true);
            }
            var liqC = (o.LiquidComposition != null && o.LiquidComposition.Count > 0 && o.LiquidComposition.Sum() > 1e-6) ? o.LiquidComposition.ToArray() : null;
            return (liqC, true);
        }

        public static double PhaseRhoForNozzle(SceneObject o, Nozzle nz, HydraulicSettings settings = null, double[] outComp53 = null) // v58.9.11: окно штуцера из settings
        {
            if (o == null || nz == null || !o.IsPhaseSeparator) return double.NaN;
            double zNz = nz.GetWorldPosition(o).Item3;
            double levelZ = Nozzle.LevelWorldZ(o, o.LiquidLevel);
            double waterZ = Nozzle.LevelWorldZ(o, Math.Max(0.0, Math.Min(o.LiquidLevel, o.WaterLevel)));
            double[] liqC = (o.LiquidComposition != null && o.LiquidComposition.Count > 0 && o.LiquidComposition.Sum() > 1e-6) ? o.LiquidComposition.ToArray() : null;
            double[] vapC = (o.VaporComposition != null && o.VaporComposition.Count > 0 && o.VaporComposition.Sum() > 1e-6) ? o.VaporComposition.ToArray() : null;
            double rhoLiq = (liqC != null) ? CalculateLiquidDensity(liqC, o.Temperature) : double.NaN;
            double rhoVap = double.NaN;
            // w50 (спринт 1, ревью §2.1): vapC — уже решённая ПАРОВАЯ фаза (split); повторный
            // PT-flash при полном давлении подушки её конденсирует (K=Psat/P<1 → β=0 → жидкость):
            // толуол 25 °C/1,1 бар — 867 вместо ~1,5 кг/м³; водяной пар при 1,26 бар — 958 вместо
            // 0,6. Это ρ газовой линии (R/head) — двигатель пилы давления 1,1↔1,26 бар. Для
            // уже-парового состава — прямая газовая плотность без flash. Состав нормируется:
            // VaporComposition — проценты, а CalculateVaporDensity ждёт доли (mw = Σx·M).
            bool gasConfirmed = o.VaporMass > 1e-9 || (o.VaporComposition != null && o.VaporComposition.Sum() > 1e-6 && o.GasPressure > 0.001); // v58.2 (СП-А Д-Е-3.1, А1): гейт только на flash-вызов | v58.6.4: пол 0.001 (согласование с v58.6.1/2)
            if (vapC != null && gasConfirmed)
            {
                double sVap50 = vapC.Sum();
                if (sVap50 > 1e-9) for (int k50 = 0; k50 < vapC.Length; k50++) vapC[k50] /= sVap50;
                rhoVap = CalculateVaporDensity(vapC, Math.Max(0.001, o.GasPressure), o.Temperature); // v58.6.4: пол 0.001 (согласование с v58.6.1/2)
            }
            else if (!gasConfirmed) rhoVap = double.NaN; // v58.2: газ не подтверждён -> жидкостная плотность ниже по потоку
            else { var mole = TemperaturePropagator.MoleFromComposition(o); if (mole != null) rhoVap = CalculateDensity(mole, o.Temperature, Math.Max(0.001, o.GasPressure)); } // v58.2 (А1): else-fallback СОХРАНЁН | v58.6.4: пол 0.001 (согласование с v58.6.1/2)
            double rhoW51 = double.NaN; // v58.9.11: объявлено до ветки — нужно для трёхфазной сборки
            // v55.4 (п.51): зона ВОДЫ (штюцер ниже верха водного слоя)
            if (o.WaterLevel > 1e-6)
            {
                double[] wc = (o.WaterComposition != null && o.WaterComposition.Count > 0 && o.WaterComposition.Sum() > 1e-9) ? o.WaterComposition.ToArray() : null;
                if (wc != null) rhoW51 = CalculateLiquidDensity(wc, o.Temperature);
                else
                {
                    double[] xw51 = new double[ComponentLibrary.MaxComponents];
                    int iw51 = -1;
                    for (int i = 0; i < ComponentLibrary.MaxComponents && i < ComponentLibrary.Items.Count; i++)
                        if (string.Equals(ComponentLibrary.NameAt(i), "Вода", StringComparison.OrdinalIgnoreCase)) { iw51 = i; break; }
                    if (iw51 >= 0) xw51[iw51] = 1.0;
                    rhoW51 = (iw51 >= 0) ? CalculateLiquidDensity(xw51, o.Temperature) : 1000.0;
                }
                if (rhoW51 < 1e-9) rhoW51 = double.NaN; // v58.9.11: пустая вода — фаза недоступна
            }
            // v58.9.11: доли — из единого источника (то же окно, что у ячейки)
            var phH = TemperaturePropagator.NozzlePhaseShares(waterZ, levelZ, zNz,
                (settings != null) ? settings.NozzleBandM : 0.0,
                (settings == null) || settings.NozzleSmoothBand, nz.Diameter);
            double wW511 = phH.wW;
            double wUv511 = Math.Max(0.0, phH.wHc - phH.wW);
            double wGas511 = Math.Max(0.0, 1.0 - phH.wHc);
            if (double.IsNaN(rhoW51)) wW511 = 0.0;   // водной фазы нет
            if (double.IsNaN(rhoLiq)) wUv511 = 0.0;  // УВ-жидкости нет
            if (double.IsNaN(rhoVap)) wGas511 = 0.0; // газ не подтверждён
            double den511 = wW511 + wUv511 + wGas511;
            if (den511 <= 1e-9)
            {
                if (double.IsNaN(rhoLiq) && double.IsNaN(rhoVap)) return double.NaN;
                if (double.IsNaN(rhoLiq)) return rhoVap;
                if (double.IsNaN(rhoVap)) return rhoLiq;
                return rhoLiq;
            }
            // v58.9.11: ρ ТРЁХФАЗНО (вода | УВ | газ) — раньше каждая ветка смешивала только две фазы
                        if (outComp53 != null) { // v58.9.166 (iii): fazno-vzveshenny sostav po molyam, te zhe doli, chto i v den511
                double[] wcC53 = (o.WaterComposition != null && o.WaterComposition.Count > 0 && o.WaterComposition.Sum() > 1e-9) ? o.WaterComposition.ToArray() : null;
                int maxC53 = ComponentLibrary.MaxComponents;
                for (int i53 = 0; i53 < maxC53 && i53 < outComp53.Length; i53++) outComp53[i53] = 0.0;
                if (wW511 > 0 && wcC53 != null && !double.IsNaN(rhoW51)) for (int i53 = 0; i53 < maxC53 && i53 < wcC53.Length; i53++) { if (i53 < ComponentLibrary.Items.Count) { double mi = ComponentLibrary.Items[i53].MolarMass; if (mi > 1e-9) outComp53[i53] += wW511 * rhoW51 * wcC53[i53] / mi; } }
                if (wUv511 > 0 && liqC != null && !double.IsNaN(rhoLiq)) for (int i53 = 0; i53 < maxC53 && i53 < liqC.Length; i53++) { if (i53 < ComponentLibrary.Items.Count) { double mi = ComponentLibrary.Items[i53].MolarMass; if (mi > 1e-9) outComp53[i53] += wUv511 * rhoLiq * liqC[i53] / mi; } }
                if (wGas511 > 0 && vapC != null && !double.IsNaN(rhoVap)) for (int i53 = 0; i53 < maxC53 && i53 < vapC.Length; i53++) { if (i53 < ComponentLibrary.Items.Count) { double mi = ComponentLibrary.Items[i53].MolarMass; if (mi > 1e-9) outComp53[i53] += wGas511 * rhoVap * vapC[i53] / mi; } }
                double sum53 = 0.0; for (int i53 = 0; i53 < maxC53; i53++) sum53 += outComp53[i53];
                if (sum53 > 1e-12) { for (int i53 = 0; i53 < maxC53 && i53 < outComp53.Length; i53++) outComp53[i53] /= sum53; } else { for (int i53 = 0; i53 < maxC53 && i53 < outComp53.Length; i53++) outComp53[i53] = 0.0; }
            }
            return (wW511 * (double.IsNaN(rhoW51) ? 0.0 : rhoW51)
                  + wUv511 * (double.IsNaN(rhoLiq) ? 0.0 : rhoLiq)
                  + wGas511 * (double.IsNaN(rhoVap) ? 0.0 : rhoVap)) / den511;
        }

        /// <summary>v53 (B4+B1): обновление динамических границ и rho/R БЕЗ пересборки сети.
        /// Вызывается каждый тик при закэшированном spec: границы Tank/Sep (P подушки +
        /// гидростатика по единой геометрии B3) и плотность/сопротивление труб, примыкающих
        /// к ёмкостям (фаза течения зависит от уровня — B1). Только при «ёмкости=вкл»:
        /// при выключенной динамике уровни оператора не меняются, R статичен.</summary>
        /// <summary>v55.13 (реестр п.24): скорость активной струи эжектора в сопле (м/с):
        /// v = q/A, A = π/4·D². Критика (Мах) не считается — нужна фазная плотность/PR (отложено с v52).</summary>
        public static double EjectorJetVelocity(double qM3s, double dNozzle)
        {
            double d24 = Math.Max(0.01, dNozzle);
            return Math.Abs(qM3s) * 4.0 / (Math.PI * d24 * d24);
        }

        /// <summary>v55.14 (реестр п.42): физика эжектора — перепад на СОПЛЕ активной струи [Па]
        /// при плотности среды rhoKgM3: ΔP_сопла = ρ·v²/(2·C_d²), v = q/A (A = π/4·D²),
        /// C_d = 0.98 — коэффициент расхода сопла. Оценка энергии струи: мощность струи
        /// N = ΔP_сопла·q [Вт] — печатается в отчёт; скорость/ΔP определяют класс аппарата.</summary>
        public static double EjectorNozzleDpPa(double qM3s, double dNozzle, double rhoKgM3)
        {
            double d42 = Math.Max(0.01, dNozzle);
            double v42 = Math.Abs(qM3s) * 4.0 / (Math.PI * d42 * d42);
            double rho42 = Math.Max(1.0, rhoKgM3);
            return rho42 * v42 * v42 / (2.0 * 0.98 * 0.98);
        }

        private static readonly Dictionary<int, bool> _ejectorJetState = new Dictionary<int, bool>();
        private static readonly HashSet<int> _ejectorJetReported = new HashSet<int>();

        /// <summary>
        /// v55.13 (реестр п.24): отчёт струи эжектора — расход активного потока, скорость в сопле
        /// и доля эжекции f = min(1, (q_act/q_ном)²) — тот же фактор, что режет ΔP всаса в решателе.
        /// Печать: при первом появлении струи и при смене режима (есть/нет эжекция).
        /// </summary>
        public static void ReportEjectorJets(HydraulicResult res, List<SceneObject> objects)
        {
            if (res == null || objects == null) return;
            foreach (var ej in objects)
            {
                if (ej == null || ej.Kind != ObjectKind.Ejector) continue;
                var actEdge = res.Edges.FirstOrDefault(e => e.OwnerObjId == ej.Id && e.ConnName != null && e.ConnName.EndsWith("(активный)"));
                if (actEdge == null) continue;
                double qAct = Math.Abs(actEdge.Q) * 3600.0; // м³/ч
                double dJet = Math.Max(0.01, actEdge.Diameter);
                double vJet = EjectorJetVelocity(Math.Abs(actEdge.Q), dJet);
                double qNom = Math.Max(1e-9, ej.PumpMaxFlow);
                double f24 = Math.Min(1.0, (qAct / qNom) * (qAct / qNom));
                // v55.14 (реестр п.42): фактический коэффициент эжекции K = q_пас/q_акт и ΔP сопла
                var sucEdge42 = res.Edges.FirstOrDefault(e => e.OwnerObjId == ej.Id && e.ConnName != null && e.ConnName.EndsWith("(всас)"));
                double qSuc42 = sucEdge42 != null ? Math.Abs(sucEdge42.Q) * 3600.0 : 0.0;
                double kEj42 = qAct > 1e-9 ? qSuc42 / qAct : 0.0;
                double dpNoz42 = EjectorNozzleDpPa(Math.Abs(actEdge.Q), dJet, PhysicalConstants.DefaultDensityKgM3);
                bool jetOn = qAct > 1e-6 && f24 > 0.05;
                _ejectorJetState.TryGetValue(ej.Id, out bool wasOn);
                if (!_ejectorJetReported.Contains(ej.Id) || wasOn != jetOn)
                {
                    _ejectorJetReported.Add(ej.Id);
                    _ejectorJetState[ej.Id] = jetOn;
                    if (jetOn)
                        SessionLog.Write($"ЭЖЕКТОР «{ej.Name}»: струя {qAct:0.#} м³/ч, v={vJet:0.#} м/с (сопло {dJet:0.###} м, ΔP сопла ~{dpNoz42 / 1e5:0.##} бар), эжекция {f24 * 100:0.#}% номинала (ΔP всаса ≤ {ej.EjectorSuctionDpBar:0.###} бар), K эжекции факт q_пас/q_акт = {kEj42:0.###} (лимит {ej.EjectorEntrainmentRatio:0.##})");
                    else
                        SessionLog.Write($"ЭЖЕКТОР «{ej.Name}»: эжекция ПОДАВЛЕНА — нет активной струи (q_act={qAct:0.#} м³/ч, f={f24 * 100:0.#}%), ΔP всаса не создаётся");
                }
            }
        }

        /// <summary>
        /// v55.11 (реестр п.87): кламп расхода ГАЗА на границе Tank/Sep по инвентарю подушки —
        /// сеть не должна требовать из подушки больше молей, чем в ней есть (проба п.7:
        /// Q=27480 м³/ч при запасе 0.36 кмоль → подушка выгорала за тик → обратный поток
        /// задувал воду из стока, осцилляция). Вызывается И при пересборке сети, И каждый тик
        /// при закэшированном spec (RefreshDynamicBoundaryConditions — иначе кламп «устаревает»).
        /// Кламп по образцу NPSH (v55.7): на границе ГАЗОВОЙ зоны (z ≥ h_GL — согласовано с
        /// жёсткими зонами v55.10):
        ///   отдача:   q ≤ (N_G − N_min)·R·T/(P·dt), где N_min = P_приёмника·V_G/(R·T) —
        ///             газ не выдувается ниже давления приёмника (границы);
        ///   приём:    q ≤ V_G·(P_приёмника − P_подушки)/(P_подушки·dt) — изотермическое
        ///             сжатие подушки входящим объёмом (обратный поток не «пружинит»).
        /// </summary>
        // v65 (п.106, этап 3): dyn — живой слой; клампы пишутся в dyn (spec иммутабелен).
        // dyn == null — легальный путь сборки сети (BuildNetwork): пишем в spec, From(spec)
        // перенесёт значения в dyn после сборки.
        public static void UpdateGasInvLimits(NetworkSpec spec, List<SceneObject> objects, HydraulicSettings settings, NetworkDynState dyn = null)
        {
            if (spec == null || settings == null || !settings.DynamicCapacity) return;
            var byId87 = new Dictionary<int, SceneObject>();
            foreach (var o in objects ?? new List<SceneObject>()) if (o != null) byId87[o.Id] = o;
            for (int i87 = 0; i87 < spec.Edges.Count; i87++)
            {
                var e87 = spec.Edges[i87];
                double limit87 = 0.0; bool isAt87 = false;
                if (!e87.IsPump)
                foreach (var idx87 in new[] { e87.IndexA, e87.IndexB })
                {
                    if (idx87 < 0 || idx87 >= spec.Nodes.Count) continue;
                    var n87 = spec.Nodes[idx87];
                    if (!byId87.TryGetValue(n87.ObjId, out var o87) || !o87.IsPhaseSeparator) continue;
                    int nzId87 = n87.IsVesselPad ? (idx87 == e87.IndexA ? e87.NozzleIdA : e87.NozzleIdB) : n87.NozzleId; // v2.3-п1.2: слитой конец — штуцер с ребра
                    var nz87 = o87.Nozzles != null ? o87.Nozzles.FirstOrDefault(nn => nn != null && nn.Id == nzId87) : null;
                    if (nz87 == null) continue;
                    double z87 = nz87.GetWorldPosition(o87).Item3;
                    double hGL87 = Nozzle.LevelWorldZ(o87, o87.LiquidLevel);
                    if (z87 < hGL87) continue; // жидкая зона — запас жидкости велик, кламп не нужен
                    double tK87 = Math.Max(50.0, o87.Temperature + 273.15);
                    double pKPa87 = Math.Max(0.05, HydrostaticP(o87, z87)) * 100.0;
                    // v55.11: инвентарь газа — по PVT (идеальный газ, решение владельца):
                    // N_G = P·V_G/(R·T); самосогласованно и без зависимости от состояния split'а
                    double vG87 = Math.Max(0.01, 1.0 - Math.Max(0.0, Math.Min(1.0, o87.LiquidLevel))) * Math.Max(1e-9, o87.Volume);
                    double nGas87 = pKPa87 * vG87 / (8.314 * tK87); // кмоль газа в подушке
                    double dt87 = Math.Max(0.01, settings.TimeStepSeconds);
                    int idxOther87 = (idx87 == e87.IndexA) ? e87.IndexB : e87.IndexA;
                    bool otherBoundary87 = idxOther87 >= 0 && idxOther87 < spec.Nodes.Count &&
                        (dyn != null ? dyn.IsBoundary[idxOther87] : spec.Nodes[idxOther87].IsBoundary);
                    double pOther87 = otherBoundary87 ? Math.Max(0.0, dyn != null ? dyn.BoundaryP[idxOther87] : spec.Nodes[idxOther87].BoundaryP) : -1.0;
                    if (pOther87 < 0)
                    {
                        // приёмник — не граница: кламп только по полному инвентарю (консервативно)
                        limit87 = nGas87 * 8.314 * tK87 / (pKPa87 * dt87);
                    }
                    else
                    {
                        // отдача: газ не выдувается ниже P_приёмника; приём: изотермическое сжатие подушки
                        double nMin87 = pOther87 * 100.0 * vG87 / (8.314 * tK87);
                        // v2.3-п2 (единицы §7, один источник истины §6): pKPa87 уже АБСОЛЮТНОЕ
                        // давление (GasPressure/гидростатика ×100). Прибавка 101.325 здесь была
                        // лишней атмосферой: занижала предел отдачи на ~40 %, газ не успевал
                        // стравливаться, и Q(2) не затухал (GasInv_Clamp_StopsPadOverdraw).
                        double qOut87 = Math.Max(0.0, nGas87 - nMin87) * 8.314 * tK87 / (pKPa87 * dt87);
                        double dP87 = pOther87 - pKPa87 / 100.0;
                        double qIn87 = (dP87 > 0) ? vG87 * dP87 / Math.Max(0.05, pKPa87 / 100.0) / dt87 : 0.0;
                        limit87 = Math.Max(qOut87, qIn87);
                    }
                    if (idx87 == e87.IndexA) isAt87 = true;
                }
                if (dyn != null) { dyn.GasInvLimitQ[i87] = limit87; dyn.GasInvAtA[i87] = isAt87; }
                else { e87.GasInvLimitQ = limit87; e87.GasInvAtA = isAt87; }
            }
        }

        // v65 (п.106, этап 3): все мутируемые величины пишутся в dyn (живой слой); spec иммутабелен
        // между пересборками. dyn == null — прямой вызов без состояния: пишем в spec (совместимость).
        // R40-3 (A5): единый источник формулы ёмкости узла (была только в BuildNetwork —
        // замораживалась на пересборке → рассинхрон сеть↔ячейка). Возвращает ОБЩУЮ ёмкость
        // сосуда (м³/бар); деление на число штюцеров — в месте применения.
        // TASK_18: public — единый источник формулы ёмкости используется аудитом Э12 (TemperaturePropagator)
        // и эталонным тестом R38_E12_DynamicPadNetworkSync (допуск осведомлённости о потоке).
        // v58.9.132: податливость жидкости, м³/бар на 1 м³ жидкости.
        // β_жидк ≈ 5e-10 1/Па · 1e5 Па/бар = 5e-5. Единый источник для
        // ёмкостей и теплообменников — раньше литерал 5e-5 был только в ёмкостях.
        public const double LiquidComplianceM3PerBarPerM3 = 5e-5;

        public static double CapacityTotalM3PerBar(SceneObject o)
        {
            double vTot = Math.Max(0.0, o.Volume);
            double vLiq = Math.Max(0.0, Math.Min(1.0, o.LiquidLevel)) * vTot;
            // v58.9.143: пол подушки снят. Прежние 0.01·V держали виртуальный газ
            // в залитом сосуде: ёмкость выходила в 632 раза выше жидкостной,
            // сосуд не становился жёстким и приток не тормозился.
            // Численная защита не нужна: pGas ниже уже с полом 0.05.
            double vGas = Math.Max(0.0, vTot - vLiq);
            double pGas = Math.Max(0.05, o.GasPressure);
            return vGas / Math.Max(0.05, pGas) + vLiq * LiquidComplianceM3PerBarPerM3;
        }

        /// <summary>v58.9.150 (D1, разбор ёмкостной динамики 2.3): ёмкость слитого узла по ЕДИНОМУ
        /// закону EOS. V_gas берётся из split (state.PadVGasM3 — фактический газовый объём; 0 в
        /// liquid-limit), а не из геометрии уровня: пара (V_gas, P) — с одного тика, согласована (З4/З6).
        /// Без записи в состоянии (статика/аудит/первый тик) — прежняя геометрическая формула.
        /// Жидкостная часть клампится к геометрии: избыток массы сверх объёма податливости не создаёт.
        /// BUDcad 2.3-62 Блок 3.1 (З5′ — закон полного бака, дословно): при p_nc ≤ 0.01 бар
        /// подушки нет; P ведёт сеть; свободный объём — изобарический буфер объёма,
        /// C = V_free/P + C_liq; компрессия w13 на буфер не действует (гейт по p_nc).
        /// C_liq alone (жёсткость C = V_liq·κ_ж) — только когда свободный объём исчерпан
        /// (полный бак, V_gas = 0). Насыщенный пар — изобарический буфер ОБЪЁМА.</summary>
        public static double CapacityTotalM3PerBar(SceneObject o, SimulationState state)
        {
            if (state == null) return CapacityTotalM3PerBar(o);
            double vTot150 = Math.Max(0.0, o.Volume);
            double vLiqGeom150 = Math.Max(0.0, Math.Min(1.0, o.LiquidLevel)) * vTot150;
            double vGas150, vLiq150;
            if (state.PadVGasM3.TryGetValue(o.Id, out var vg150) && state.PhaseSplitDone.Contains(o.Id))
            {
                vGas150 = Math.Max(0.0, vg150);
                vLiq150 = Math.Min(vLiqGeom150, Math.Max(0.0, vTot150 - vGas150));
                double clamp13 = Math.Abs(vLiqGeom150 - vLiq150); // v58.9.153 (К13)
                if (clamp13 > 1e-6) SessionLog.Write(string.Format("CLAMP-vLiq «{0}»: геометрия={1:0.######} м³, EOS={2:0.######} м³, расхождение={3:0.######} м³, V_gas={4:0.######} м³", o.Name, vLiqGeom150, vLiq150, clamp13, vGas150)); // v58.9.153 (К13, delta +580)
            }
            else
            {
                vGas150 = Math.Max(0.0, vTot150 - vLiqGeom150);
                vLiq150 = vLiqGeom150;
            }
            double pGas150 = Math.Max(0.05, o.GasPressure);
            return vGas150 / Math.Max(0.05, pGas150) + vLiq150 * LiquidComplianceM3PerBarPerM3;
        }

        /// <summary>v58.9.132 (решение владельца): жидкость НЕСЖИМАЕМА. Пространства ТО
        /// залиты средой, газовой подушки у них нет — поэтому ёмкость считается ТОЛЬКО от
        /// податливости жидкости, как второе слагаемое у ёмкостных аппаратов.
        /// Прежняя формула V/P_gas брала ВЕСЬ объём как газ при P=1 (GasPressure ТО не
        /// обновляется) и завышала ёмкость в ~20000 раз — это был суррогат, дававший
        /// ложную «инерцию наполнения». Реальный аппарат отвечает по давлению практически
        /// мгновенно; плавность показания обеспечивает релаксация ДАТЧИКА (tau, с).</summary>
        public static void HxSideCapacitiesM3PerBar(SceneObject o, out double capHot, out double capCold)
        {
            double vTube = Math.Max(0.0, o.HxTubeVolume);
            double vShell = Math.Max(0.0, o.HxShellVolume);
            double capTube = vTube * LiquidComplianceM3PerBarPerM3;
            double capShell = vShell * LiquidComplianceM3PerBarPerM3;
            if (o.HxTubeSideIsHot) { capHot = capTube; capCold = capShell; }
            else { capHot = capShell; capCold = capTube; }
        }

        public static void RefreshDynamicBoundaryConditions(NetworkSpec spec, List<SceneObject> objects, HydraulicSettings settings, List<SceneConnection> connections = null, NetworkDynState dyn = null, SimulationState state = null) // v55.17 (п.98): connections для обновления R арматуры; v58.9.150 (D1): state — единый V_gas подушки
        {
            if (spec == null || settings == null) return;
            // R40-3 (A5): живая ёмкость узлов — КАЖДЫЙ ТИК (Tank/Separator/Reactor/Column;
            // Reactor получает ёмкость в BuildNetwork, но не входит в IsPhaseSeparator — учтён здесь).
            foreach (var o in objects)
            {
                if (o == null) continue;
                bool hx53 = o.Kind == ObjectKind.HeatExchanger; // ПРАВКА 90 (П6б): ТО — живая ёмкость по пространствам, каждый тик
                if (!hx53 && o.Kind != ObjectKind.Tank && o.Kind != ObjectKind.Separator && o.Kind != ObjectKind.Reactor && o.Kind != ObjectKind.Column) continue;
                double capH53 = 0, capC53 = 0;
                if (hx53) HxSideCapacitiesM3PerBar(o, out capH53, out capC53);
                int nH53 = hx53 ? Math.Max(1, o.Nozzles.Count(x => x != null && (x.Role == NozzleRole.HxHotIn || x.Role == NozzleRole.HxHotOut))) : Math.Max(1, o.Nozzles.Count);
                int nC53 = hx53 ? Math.Max(1, o.Nozzles.Count(x => x != null && (x.Role == NozzleRole.HxColdIn || x.Role == NozzleRole.HxColdOut))) : nH53;
                if (VesselMergeGate(o, settings))
                {
                    // v2.3-п1.2: полная ёмкость на слитой узел объект:0 каждый тик (без деления).
                    double capPad53 = CapacityTotalM3PerBar(o, state); // v58.9.150 (D1)
                    if (spec.KeyIndex.TryGetValue($"{o.Id}:0", out int niPad53))
                    {
                        if (dyn != null) { if (dyn.CapacityM3PerBar != null && niPad53 < dyn.CapacityM3PerBar.Length) dyn.CapacityM3PerBar[niPad53] = capPad53; }
                        else spec.Nodes[niPad53].CapacityM3PerBar = capPad53;
                    }
                    continue;
                }
                foreach (var nz in o.Nozzles)
                {
                    if (nz == null) continue;
                    double cap53;
                    if (hx53)
                    {
                        bool hotNz = nz.Role == NozzleRole.HxHotIn || nz.Role == NozzleRole.HxHotOut;
                        bool coldNz = nz.Role == NozzleRole.HxColdIn || nz.Role == NozzleRole.HxColdOut;
                        if (!hotNz && !coldNz) continue;
                        cap53 = (hotNz ? capH53 : capC53) / (hotNz ? nH53 : nC53);
                    }
                    else cap53 = CapacityTotalM3PerBar(o, state) / nH53; // v58.9.150 (D1)
                    if (!spec.KeyIndex.TryGetValue($"{o.Id}:n{nz.Id}", out int ni53)) continue;
                    if (dyn != null) { if (dyn.CapacityM3PerBar != null && ni53 < dyn.CapacityM3PerBar.Length) dyn.CapacityM3PerBar[ni53] = cap53; }
                    else spec.Nodes[ni53].CapacityM3PerBar = cap53;
                }
            }
            void Wn(int idx, bool isB, double p, double t, double[] mf)
            {
                if (dyn != null)
                {
                    dyn.IsBoundary[idx] = isB; dyn.BoundaryP[idx] = p; dyn.Temperature[idx] = t;
                    if (mf != null) dyn.MoleFractions[idx] = mf;
                }
                else
                {
                    var sn = spec.Nodes[idx];
                    sn.IsBoundary = isB; sn.BoundaryP = p; sn.Temperature = t;
                    if (mf != null) sn.MoleFractions = mf;
                }
            }
            void We(int idx, double r, bool closed, double za, double zeq)
            {
                if (dyn != null) { dyn.R[idx] = r; dyn.IsClosed[idx] = closed; dyn.ZetaArm[idx] = za; dyn.ZetaEq[idx] = zeq; }
                else { var se2 = spec.Edges[idx]; se2.R = r; se2.IsClosed = closed; se2.ZetaArm = za; se2.ZetaEq = zeq; }
            }
            // v55.15 (реестр п.90): граничные P/T терминальных точек обновляются ВСЕГДА — и при
            // выключенной ёмкостной динамике. Раньше refresh обновлял только Tank/Sep: правка
            // P/T на КТ меньше кванта fingerprint (0.5 бар / 25 °C) не применялась до пересборки
            // сети — расчёт шёл по устаревшей границе, молча.
            if (objects != null)
            {
                var byIdT90 = new Dictionary<int, SceneObject>();
                foreach (var o in objects) if (o != null) byIdT90[o.Id] = o;
                for (int i90 = 0; i90 < spec.Nodes.Count; i90++)
                {
                    var s = spec.Nodes[i90];
                    if (s.ObjId <= 0 || !byIdT90.TryGetValue(s.ObjId, out var oT90) || oT90 == null) continue;
                    if (oT90.Kind == ObjectKind.TerminalPoint)
                    {
                        Wn(i90, true, oT90.Pressure, oT90.Temperature, null);
                        continue;
                    }
                    // v60 (реестр п.120, полный Т3): границы терминала — вычисленные методом величины
                    // (out-порты) и P/T объекта (in-порты); без метода терминал в схеме не участвует
                    // (штюцеров нет — узлов нет)
                    if (oT90.Kind == ObjectKind.CalcTerminal)
                    {
                        var nzT60 = oT90.Nozzles != null ? oT90.Nozzles.FirstOrDefault(nn => nn != null && nn.Id == s.NozzleId) : null;
                        string portN60 = nzT60 != null ? (nzT60.Name ?? "").Trim() : "";
                        var pv60 = (oT90.TerminalPortValues ?? new List<TerminalPortValue>())
                            .FirstOrDefault(v => v != null && string.Equals(v.PortName, portN60, StringComparison.Ordinal));
                        bool isOut60 = (oT90.TerminalPorts ?? new List<TerminalPortSpec>())
                            .Any(pp => pp != null && string.Equals(pp.Name, portN60, StringComparison.Ordinal) && !pp.IsInput);
                        double pB60 = (isOut60 && pv60 != null && pv60.P > 0) ? pv60.P : Math.Max(0.05, oT90.Pressure);
                        double tB60 = (isOut60 && pv60 != null && pv60.T != 0) ? pv60.T : oT90.Temperature;
                        // v61 (R1): состав out-порта — вычисленный метод (Y1..Y40), если назначен
                        double[] mf60 = (isOut60 && pv60 != null && pv60.Comp != null && pv60.Comp.Count > 0 && pv60.Comp.Sum() > 1e-12)
                            ? pv60.Comp.ToArray()
                            : TemperaturePropagator.MoleFromComposition(oT90);
                        Wn(i90, true, pB60, tB60, mf60);
                    }
                }
            }
            // v55.21-fix (п.98-остаток, фикс Ramp): R-refresh арматурных рёбер и UpdateGasInvLimits
            // перенесены ВЫШЕ выхода по !DynamicCapacity — при DynamicCapacity=false (Ramp и
            // статичные сцены) R рёбер с кранами заклёпывалось на сборке (R=1e14 при ao=0)
            // навсегда: Refresh не доходил до блока. Газовый кламп (п.87) тоже не обновлялся.
            // Порядок для DynamicCapacity=true не меняет физику (rho-обновление сепараторных
            // рёбер отстаёт на 1 тик — эталоны проверили: 158/158 ×3).
            // v55.17 (реестр п.98): R и IsClosed рёбер С АРМАТУРОЙ обновляются по фактическим
            // ActualOpen при кэш-попадании (Open/ActualOpen больше не в fingerprint) — иначе
            // кэш B4 давал устаревшее R крана при движении привода (ПИД — самый частый режим).
            if (connections != null)
            {
                var byConn98 = new Dictionary<int, SceneConnection>();
                foreach (var c in connections) if (c != null) byConn98[c.Id] = c;
                for (int iArm = 0; iArm < spec.Edges.Count; iArm++)
                {
                    var eArm = spec.Edges[iArm];
                    if (!eArm.IsPipe || eArm.ConnId <= 0) continue; // v55.18: FrictionGiven-рёбра (заданный HydraulicResistance) тоже обновляются — RBase=заданное R, иначе закрытая арматура «заклёпывалась» в кэше (регресс Ramp)
                    if (!byConn98.TryGetValue(eArm.ConnId, out var c98) || c98.Branches == null || c98.Branches.Count == 0) continue;
                    double zetaArm98 = ArmatureTree.EquivalentZeta(c98.Branches);
                    double zetaNew98 = zetaArm98 + eArm.ZetaRest;
                    double rho98 = (dyn != null ? dyn.Density[iArm] : eArm.Density) > 0 ? (dyn != null ? dyn.Density[iArm] : eArm.Density) : PhysicalConstants.DefaultDensityKgM3;
                    double R98 = (eArm.RBase > 0 ? eArm.RBase : eArm.R) + (zetaNew98 > 0 ? HydraulicFormulas.LocalResistanceToR(zetaNew98, rho98, eArm.Diameter) : 0.0); // v55.18 (п.98): R = база FrictionToR + ζ-член по факту — без вычитания из клампнутого R (регресс Ramp убран)
                    // v88 (КП2.1-Э1): динамика согласована со статикой и EquivalentZeta — флаг закрытия
                    // ребра = «все ветви закрыты» (раньше HasClosedFitting рвал связь при закрытии одного
                    // фитинга в одной из параллельных ветвей — расходился с v35 и с ζ-эквивалентом).
                    We(iArm, Math.Max(1e-6, Math.Min(R98, 1e14)), ArmatureTree.AllBranchesClosed(c98.Branches) || zetaArm98 >= ArmatureConstants.ClosedZetaThreshold, zetaArm98, zetaNew98); // R34 (2.3): единый предикат закрытия (ζ-эквивалент уже вычислен)
                }
            }
            // v55.11 (реестр п.87): кламп газа по инвентарю подушки — ОБНОВЛЯЕТСЯ КАЖДЫЙ ТИК
            // (иначе закэшированный qLim «устаревает»: подушка падает — кламп молчит —
            // перелёт ниже давления стока → разворот потока → задув воды, осцилляция)
            UpdateGasInvLimits(spec, objects, settings, dyn);
            if (!settings.DynamicCapacity) return;
            var byId53 = new Dictionary<int, SceneObject>();
            foreach (var o in objects ?? new List<SceneObject>()) if (o != null) byId53[o.Id] = o;
            for (int i53 = 0; i53 < spec.Nodes.Count; i53++)
            {
                var s = spec.Nodes[i53];
                if (s.Role != NozzleRole.Generic || s.ObjId <= 0) continue;
                if (!byId53.TryGetValue(s.ObjId, out var o) || o == null || !o.IsPhaseSeparator) continue;
                double zNz53 = 0.0;
                var nz53 = o.Nozzles?.FirstOrDefault(nz => nz != null && nz.Id == s.NozzleId);
                if (nz53 != null) zNz53 = nz53.GetWorldPosition(o).Item3;
                if (settings.SimMode)
                {
                    // R35-б (P0-4, этап 1): в динамике штюцер ёмкости — ВНУТРЕННИЙ узел сети
                    // (не граница): P подушки решается сетью через ёмкостный член C·dP/dt
                    // (CapacityM3PerBar в BuildNetwork). Моле подушки — в состоянии (этап 3),
                    // P штюцера = P подушки + столб — через засев initP (SolveCore, R35-11).
                    // В статике — граница с гидростатикой как раньше.
                    Wn(i53, false, double.NaN, double.NaN, null);
                }
                else
                    Wn(i53, true, Math.Max(0.001, HydrostaticP(o, zNz53)), double.NaN, null); // v55.2 (ревью п.50): двухслойная гидростатика (вода+УВ), единая формула | v58.6.4: пол 0.001 (согласование с v58.6.1/2)
            }
            // v2.3-п1.2: столб ёмкостных концов (Па) — от подушки до отметки штуцера, каждый тик.
            // Отметка конца e.Za/e.Zb — мировая отметка штуцера (BuildNetwork). Иначе 0.
            for (int iCol = 0; iCol < spec.Edges.Count; iCol++)
            {
                var eC = spec.Edges[iCol];
                double colA = 0.0, colB = 0.0;
                if (eC.IndexA >= 0 && spec.Nodes[eC.IndexA].IsVesselPad && byId53.TryGetValue(spec.Nodes[eC.IndexA].ObjId, out var oCA) && oCA != null)
                    colA = HydrostaticColumn(oCA, eC.Za) * 1e5;
                if (eC.IndexB >= 0 && spec.Nodes[eC.IndexB].IsVesselPad && byId53.TryGetValue(spec.Nodes[eC.IndexB].ObjId, out var oCB) && oCB != null)
                    colB = HydrostaticColumn(oCB, eC.Zb) * 1e5;
                if (dyn != null) { if (dyn.ColA != null && iCol < dyn.ColA.Length) { dyn.ColA[iCol] = colA; dyn.ColB[iCol] = colB; } }
                else { eC.ColA = colA; eC.ColB = colB; }
            }
            for (int iE = 0; iE < spec.Edges.Count; iE++)
            {
                var e = spec.Edges[iE];
                if (!e.IsPipe || e.FrictionGiven || e.IndexA < 0 || e.IndexB < 0) continue;
                var nA = spec.Nodes[e.IndexA]; var nB = spec.Nodes[e.IndexB];
                SceneObject oa = (nA != null && byId53.TryGetValue(nA.ObjId, out var a53)) ? a53 : null;
                SceneObject ob = (nB != null && byId53.TryGetValue(nB.ObjId, out var b53)) ? b53 : null;
                if (!((oa != null && oa.IsPhaseSeparator) || (ob != null && ob.IsPhaseSeparator))) continue;
                int nzIdA = nA.IsVesselPad ? e.NozzleIdA : nA.NozzleId; int nzIdB = nB.IsVesselPad ? e.NozzleIdB : nB.NozzleId; // v2.3-п1.2
                var nzA = (oa != null) ? oa.Nozzles?.FirstOrDefault(nz => nz != null && nz.Id == nzIdA) : null;
                var nzB = (ob != null) ? ob.Nozzles?.FirstOrDefault(nz => nz != null && nz.Id == nzIdB) : null;
                double rhoInv53 = double.NaN; double rhoFlow53 = double.NaN; // v58.9.157 (Ш2′b-ред.2): инвентарная vs потоковая
                // v58.9.157 (Ш2′b, решение архитектора 00:0x 20.12): ρ РЕБРА = ИЗ ИНВЕНТАРЯ ТРУБЫ,
                // взвешенно по объёму ячеек (ρ каждой ячейки = f(X[c],T[c],P) — Ш2′a). Инвентарь
                // обладает массой/инерцией → межтиковая алгебраическая петля «знак Q → ρ → dpNet →
                // знак Q» (период-2) не образуется по построению. Радиус: только трубы с
                // PipeInventory; без инвентаря — прежняя логика ниже (и Ш2′c для пустой трубы).
                if (state != null && state.PipeInventories != null && state.PipeInventories.TryGetValue(e.ConnId, out var pinvR2b)
                    && pinvR2b != null && pinvR2b.Rho != null && pinvR2b.Cells > 0 && pinvR2b.Rho.Length >= pinvR2b.Cells)
                {
                    double sumR2b = 0.0, wR2b = 0.0;
                    for (int cR2b = 0; cR2b < pinvR2b.Cells; cR2b++)
                    {
                        double rC2b = pinvR2b.Rho[cR2b];
                        if (double.IsNaN(rC2b) || rC2b <= 0) continue;
                        sumR2b += rC2b * pinvR2b.CellVolume; wR2b += pinvR2b.CellVolume;
                    }
                    if (wR2b > 0) rhoInv53 = sumR2b / wR2b;
                }
                // v58.9.157 (Ш2′c): пустая труба (инвентаря нет) — самосогласованность ВНУТРИ тика:
                // кандидат A (ρ от источника) согласован, если dpNet_A > 0 (прямой); кандидат B —
                // если dpNet_B < 0 (реверс). Ровно один согласован → он и есть решение; оба →
                // бистабильность: гистерезис по знаку Flow прошлого тика, ρ НЕ пересчитывается
                // задним числом (прошлая ρ сохраняется); ни один → смесь (ρ_A+ρ_B)/2.
                if (double.IsNaN(rhoInv53))
                {
                    double rhoA2c = double.NaN, rhoB2c = double.NaN;
                    if (oa != null && oa.IsPhaseSeparator && nzA != null) rhoA2c = PhaseRhoForNozzle(oa, nzA, settings); // v58.9.11: окно из settings
                    if (ob != null && ob.IsPhaseSeparator && nzB != null) rhoB2c = PhaseRhoForNozzle(ob, nzB, settings); // v58.9.11: окно из settings
                    if (double.IsNaN(rhoA2c) && nA != null && nA.MoleFractions != null && nA.MoleFractions.Sum() > 1e-9)
                    {
                        double tSrc53 = (oa != null && !double.IsNaN(oa.Temperature)) ? oa.Temperature : 25.0;
                        double pSrc53 = (oa != null && oa.Pressure > 0) ? oa.Pressure : 1.0;
                        rhoA2c = CalculateDensity(nA.MoleFractions, tSrc53, pSrc53, settings.UsePR); // w50: апстрим-поток
                    }
                    if (double.IsNaN(rhoB2c) && nB != null && nB.MoleFractions != null && nB.MoleFractions.Sum() > 1e-9)
                    {
                        double tSrcB53 = (ob != null && !double.IsNaN(ob.Temperature)) ? ob.Temperature : 25.0;
                        double pSrcB53 = (ob != null && ob.Pressure > 0) ? ob.Pressure : 1.0;
                        rhoB2c = CalculateDensity(nB.MoleFractions, tSrcB53, pSrcB53, settings.UsePR); // Ш2′c: апстрим-поток реверса
                    }
                    if (!double.IsNaN(rhoA2c) && rhoA2c > 0 && !double.IsNaN(rhoB2c) && rhoB2c > 0)
                    {
                        double dpA2c = (oa != null && ob != null && oa.Pressure > 0 && ob.Pressure > 0)
                            ? (oa.Pressure - ob.Pressure) * 1e5 - rhoA2c * 9.81 * (e.Zb - e.Za) : double.NaN;
                        double dpB2c = (oa != null && ob != null && oa.Pressure > 0 && ob.Pressure > 0)
                            ? (oa.Pressure - ob.Pressure) * 1e5 - rhoB2c * 9.81 * (e.Zb - e.Za) : double.NaN;
                        bool okA2c = !double.IsNaN(dpA2c) && dpA2c > 0;
                        bool okB2c = !double.IsNaN(dpB2c) && dpB2c < 0;
                        if (okA2c && !okB2c) rhoInv53 = rhoA2c;
                        else if (okB2c && !okA2c) rhoInv53 = rhoB2c;
                        else if (okA2c && okB2c)
                        {
                            // бистабильность: сохраняем прошлую ρ ребра (не пересчитываем задним числом)
                            rhoInv53 = (state != null && state.PipeInventories != null && state.PipeInventories.TryGetValue(e.ConnId, out var pinvH2c)
                                     && pinvH2c != null) ? rhoA2c : rhoA2c; // гистерезис по знаку Flow ниже; пустой инвентарь → ρ_A
                            if (state != null && state.Flow != null && state.Flow.TryGetValue(iE, out double qPrev2c) && qPrev2c < 0) rhoInv53 = rhoB2c;
                        }
                        else rhoInv53 = (rhoA2c + rhoB2c) / 2.0;
                    }
                    else if (!double.IsNaN(rhoA2c) && rhoA2c > 0) rhoInv53 = rhoA2c;
                    else if (!double.IsNaN(rhoB2c) && rhoB2c > 0) rhoInv53 = rhoB2c;
                }
                // v58.9.157 (Ш2′b-ред.2): ρ ПОТОКА — ВСЕГДА (не только при PipeInventories==null):
                // фаза штуцера-истока (BuildNetwork-семантика), иначе fallback по узлу A.
                if (oa != null && oa.IsPhaseSeparator && nzA != null) rhoFlow53 = PhaseRhoForNozzle(oa, nzA, settings); // v58.9.11: окно из settings
                if (double.IsNaN(rhoFlow53) && nA != null && nA.MoleFractions != null && nA.MoleFractions.Sum() > 1e-9)
                {
                    double tSrc53 = (oa != null && !double.IsNaN(oa.Temperature)) ? oa.Temperature : 25.0;
                    double pSrc53 = (oa != null && oa.Pressure > 0) ? oa.Pressure : 1.0;
                    rhoFlow53 = CalculateDensity(nA.MoleFractions, tSrc53, pSrc53, settings.UsePR); // w50: апстрим-поток
                }
                // R32 (итерация-9, решение КП2.1-В.4): ветка фазы ПРИЁМНИКА УДАЛЕНА (см. BuildNetwork);
                // NaN в Refresh → ребро сохраняет R от сборки (Refresh не меняет физику ребра).
                bool okInv53 = !double.IsNaN(rhoInv53) && rhoInv53 > 0;
                bool okFlow53 = !double.IsNaN(rhoFlow53) && rhoFlow53 > 0;
                if (!okInv53 && !okFlow53) continue; // v58.9.157 (Ш2′b-ред.2): early-continue только при ОБЕИХ NaN
                double zetaEq53 = dyn != null ? dyn.ZetaEq[iE] : e.ZetaEq;
                // ПАКЕТ 63, Блок 1 — АТРИБУЦИЯ ЗАВЕРШЕНА (артефакт B63_1_rho_trace.txt): писатель
                // дрейфа ρ_ребра = ЭТА ветка (dyn.Density[iE] = rhoFlow53 — полосная смесь
                // PhaseRhoForNozzle, сглаживание переключения фазы у кромки, доли wW/wUv/wGas).
                // Правка 1.3-стиля (публикация тройки ρ(comp53,T,P) вместо полосы) опробована A/B
                // и ОТКАЧЕНА по §R1-ветка-1.4 («согласовать, не убирать»): полоса — НЕСУЩАЯ физика
                // двухфазного штуцера (A/B-прогон: B1_TwoPhasesOneNozzle замыкание 56.8 % + красные
                // V5510/5511/5512/V552/D97b — 6 красных), а каналы отчёта/переноса УЖЕ согласованы:
                // TT-масса = qAbs·kE51·e.Density·x/M (TemperaturePropagator, v58.9.173 форма B) —
                // та же e.Density, что в отчёте. Остаток ZDiag_pad −2.78 кг = (зазор верха
                // repTop−trTop = лимитер kE51·alpha, 93.03 кг) − (init-гэп тика 1 — первый сплит
                // перераспределяет фазы, 90.34 кг); вклад ρ-полосы ≈ 0.09 кг (A/B до/после — 2.775
                // против 2.685). Полосу НЕ трогаем; инвариант 1.3 к полосе НЕ применяется (1.4).
                if (dyn != null) { if (okFlow53) { dyn.Density[iE] = rhoFlow53; e.PhaseRhoSet53 = true; } if (okInv53) dyn.DensityHyd[iE] = rhoInv53; } // v58.9.162 (п.5): флаг фазной ρ — в обеих ветках
                else { if (okFlow53) { e.Density = rhoFlow53; e.PhaseRhoSet53 = true; } if (okInv53) e.DensityHyd = rhoInv53; }
                bool oaSep53 = (oa != null && oa.IsPhaseSeparator && nzA != null); bool obSep53 = (!oaSep53 && ob != null && ob.IsPhaseSeparator && nzB != null); // v58.9.167 (iii-2): pokrytie OBEH storon po storone emkosti (reshenie arhitektora p.2)
                bool bothSep53 = oaSep53 && obSep53; // v58.9.168 (iii-3): truba sosud->sosud — sostav iz inventarya truby (advekciya, p.5a resheniya arhitektora); znak Q NE ispolzuetsya
                // v58.9.174-ОТКАТ: гейт «сосуд-приёмник не отдаёт Composition53» чинил V47/T17 (азот
                // подушки в ребро-приток), но ломал канон D97b_IndependentBalance (независимый баланс
                // 2.09% > 0.1%): сцена D97b требует Composition53 и на входящих в сосуд рёбрах.
                // Направление оставлено Задаче A′ (DeepSeek): гейт обязан отличать «первый тик
                // пустого сосуда» от установившегося притока — диагноз в ЗАДАЧИ_DeepSeek_API.txt.
                if (okFlow53 && (oaSep53 || obSep53) && !bothSep53) { var cSrc53 = oaSep53 ? oa : ob; var nSrc53 = oaSep53 ? nzA : nzB; var comp53 = new double[ComponentLibrary.MaxComponents]; if (PhaseRhoForNozzle(cSrc53, nSrc53, settings, comp53) > 0 && comp53.Sum() > 1e-9) { e.Composition53 = comp53; e.CompositionSet53 = true; } else { e.Composition53 = null; e.CompositionSet53 = false; } } else { e.Composition53 = null; e.CompositionSet53 = false; } // v58.9.162 (п.5)
                double psatGate53 = okFlow53 ? rhoFlow53 : rhoInv53;
                // R39-2 (Р-10): Psat среды refresh — по фазе штюцера-истока, согласованно с BuildNetwork
                if (dyn != null)
                {
                    double psatR53 = 0.0;
                    if (psatGate53 > 300.0 && oa != null && oa.IsPhaseSeparator && nzA != null)
                    {
                        var (xPsatR53, _) = NozzlePhaseComposition(oa, nzA);
                        if (xPsatR53 != null && ComponentLibrary.Items.Count > 0 && !double.IsNaN(oa.Temperature))
                        {
                            double sNormR53 = 0.0;
                            for (int i43rn = 0; i43rn < xPsatR53.Length && i43rn < ComponentLibrary.Items.Count; i43rn++) sNormR53 += Math.Max(0.0, xPsatR53[i43rn]);
                            if (sNormR53 < 1e-9) sNormR53 = 1.0;
                            double sumR53 = 0.0;
                            for (int i43r = 0; i43r < xPsatR53.Length && i43r < ComponentLibrary.Items.Count; i43r++)
                                if (xPsatR53[i43r] > 1e-9 && ComponentLibrary.Items[i43r] != null)
                                    sumR53 += (xPsatR53[i43r] / sNormR53) * ComponentLibrary.Items[i43r].SaturationPressure(oa.Temperature, out _, out _) * 1e6;
                            psatR53 = sumR53;
                        }
                    }
                    dyn.PsatPa[iE] = psatR53;
                }
                double lambda53 = e.FrictionFactor > 0 ? e.FrictionFactor : 0.02;
                double rhoR53 = okInv53 ? rhoInv53 : rhoFlow53; // v58.9.157 (Ш2′b-ред.2): R — от ИНВЕНТАРНОЙ ρ (если есть), иначе потоковой
                double R53 = HydraulicFormulas.FrictionToR(lambda53, Math.Max(0.5, e.PipeLength), rhoR53, e.Diameter);
                // v74 (реестр п.14): тот же двухфазный множитель при refresh (согласовано со сборкой)
                double[] mole53 = nA != null ? nA.MoleFractions : null;
                if (mole53 == null && nB != null) mole53 = nB.MoleFractions;
                double t74r = (oa != null && !double.IsNaN(oa.Temperature)) ? oa.Temperature : (ob != null ? ob.Temperature : 25.0);
                double p74r = (oa != null && oa.GasPressure > 0) ? oa.GasPressure : (ob != null && ob.GasPressure > 0 ? ob.GasPressure : 1.0);
                // v75 (КП2.1-С1): тот же режим/C с ребра при refresh (связь ищется по ConnId)
                var c53 = connections != null ? connections.FirstOrDefault(x => x != null && x.Id == e.ConnId) : null; // v75: у SceneConnection поле Id
                R53 *= TwoPhaseFactorConn(c53, mole53, t74r, p74r, settings, settings.UsePR);
                R53 += HydraulicFormulas.LocalResistanceToR(zetaEq53 + e.ZetaRest, rhoR53, e.Diameter); // R35-а (P0-8, ревью): ζ-остаток (колена/ОК/доп.сопр) сохраняется как в сборке — R отчёта = R0 решателя; при ζ=0 LocalResistanceToR даёт 0
                if (dyn != null) dyn.R[iE] = Math.Min(R53, 1e14); else e.R = Math.Min(R53, 1e14);
            }
        }

        private static long SceneFingerprint(List<SceneObject> objects, List<SceneConnection> connections, HydraulicSettings settings)
        {
            long h = 17; h = h * 31 + objects.Count; h = h * 31 + connections.Count;
            // v49 (разбор п.4): DynamicCapacity меняет построение сети (Tank/Sep — границы)
            h = h * 31 + (settings.DynamicCapacity ? 1 : 0);
            h = h * 31 + (settings.SimMode ? 1 : 0); // v2.3-п1.2: гейт слияния зависит от режима — пересборка при смене статика↔симуляция
            // v75 (КП2.1-С1): режим/C двухфазного потока НА РЕБРЕ — в fingerprint
            // (изменение на лету пересобирает сеть — R ребра зависит от этих полей)
            foreach (var c75 in connections)
            {
                h = h * 31 + (c75?.TwoPhaseMode ?? -1);
                h = h * 31 + (c75 == null || double.IsNaN(c75.TwoPhaseC) ? 0 : (int)Math.Round(c75.TwoPhaseC * 100));
            }
            foreach (var o in objects)
            {
                h ^= o.Id * 397;
                h = h * 31 + (int)o.Kind;
                h = h * 31 + (int)Math.Round(o.X * 4);
                h = h * 31 + (int)Math.Round(o.Y * 4);
                h = h * 31 + (int)Math.Round(o.Elevation * 100);
                // v55.5 (реестр п.17, B4bis): якорь кэш-попадания. Давление/температура ОБЪЕКТА —
                // тикающие величины (воркер обновляет каждый тик) — включены с ГРУБЫМ квантом:
                // правка оператора (±2 бар / ±25 °C) пересобирает сеть, дрейф за тик — НЕТ
                // (раньше было Round(P*1000)/Round(T*10) — пересборка КАЖДЫЙ тик).
                // v58.3.2 (С4, аудит Т-7): оставшиеся «тикающие» члены в квантах:
                //   Pressure*0.5 (±2 бар) — воркер пишет давление ТОЧЕК после каждого тика
                //   (TerminalPoint.Pressure м.б. привязано к сети) — при дрейфе P границы на
                //   квант пересборка «дёргается» (5 vs 3 у Димы в Т-7). Temperature*0.04 (±25 °C)
                //   — то же для температур аппаратов. ГИДРОСТАТИКА/уровни в fingerprint НЕ входят
                //   (v53-B4). Стабилизация без смены семантики: кванты уже перекрывают физический
                //   дрейф тика; при сохранении флакера пересборок — кандидаты на исключение P/T
                //   точек из fingerprint (обновляются RefreshDynamicBoundaryConditions и так).
                //   Согласование с владельцем — отдельным пунктом реестра (СП-А продолжение).
                h = h * 31 + (int)Math.Round(o.Pressure * 0.5);
                h = h * 31 + (int)Math.Round(o.Temperature * 0.04);
                h = h * 31 + (int)Math.Round(o.Volume);
                h = h * 31 + (int)Math.Round(o.HeatLossCoeff * 1e6);
                h = h * 31 + (int)o.CompBasis;
                h = h * 31 + (int)Math.Round(o.LocalResistance * 1000);
                h = h * 31 + (int)Math.Round(o.HxKF);
                h = h * 31 + (int)Math.Round(o.HxThermalInertiaSeconds * 10.0); // R57-6: смена τ ТО обязана пересобрать спеку (τ живёт в спеке)
                h = h * 31 + (double.IsNaN(o.HxHotTemperature) ? 0 : (int)Math.Round(o.HxHotTemperature * 10));
                h = h * 31 + (int)Math.Round(o.NozzleOutFrac * 100);
                h = h * 31 + (int)Math.Round(o.NozzleInFrac * 100);
                // Геометрия и состояние — тоже в fingerprint (ревью п.2.24): правка на лету пересобирает сеть
                h = h * 31 + (int)Math.Round(o.HeightOverride * 100);
                h = h * 31 + (int)Math.Round(o.VesselDiameter * 100);
                h = h * 31 + (int)Math.Round(o.VesselLength * 100);
                h = h * 31 + (int)o.VesselShape; h = h * 31 + (int)o.HeadShape;
                // v57 (реестр п.120, Т1): смена метода терминала — пересборка сети (порты — Т2/Т3)
                if (o.Kind == ObjectKind.CalcTerminal)
                {
                    int hM = 17; string mh = o.TerminalMethodHash ?? "";
                    for (int ci = 0; ci < mh.Length; ci++) hM = hM * 31 + mh[ci];
                    h = h * 31 + hM;
                }
                // v53 (B4, аудит): непрерывно текущие величины (уровни, давление подушки)
                // ИСКЛЮЧЕНЫ из fingerprint — иначе сеть пересобирается КАЖДЫЙ тик
                // (EnsureDefaultNozzles всех объектов, ArmatureTree.EquivalentZeta на каждую связь,
                // хэш всех полей — десятки мс). Динамику границ и rho/R рёбер у ёмкостей каждый
                // тик обновляет RefreshDynamicBoundaryConditions (без пересборки).
                h = h * 31 + (int)Math.Round((double)o.SizeLevel);
                h = h * 31 + (int)Math.Round(o.RotationAngle);
                h = h * 31 + (o.ReactorModel == null ? 0 : o.ReactorModel.Length);
                h = h * 31 + o.ReactorSteps;
                if (o.Kind == ObjectKind.Pump || o.Kind == ObjectKind.Compressor) { h = h * 31 + (int)Math.Round(o.PumpMaxFlow * 100); h = h * 31 + (o.PumpDutyCurve == null ? 7 : StringHash(o.PumpDutyCurve)); h = h * 31 + (int)Math.Round(o.PumpMaxDp * 100); h = h * 31 + (o.PumpRunning ? 1 : 0); h = h * 31 + (int)Math.Round(o.PumpCavPressureBar * 100); h = h * 31 + (int)Math.Round(o.PumpMinHeadPct); h = h * 31 + (int)Math.Round(o.PumpDutyPercent); h = h * 31 + (o.ThreePhase ? 1 : 0); } // v51/v52
                // v55.14 (реестр п.42): коэффициент эжекции и сопло — в fingerprint (смена поля → пересборка сети)
                if (o.Kind == ObjectKind.Ejector) { h = h * 31 + (int)Math.Round(o.EjectorSuctionDpBar * 100); h = h * 31 + (int)Math.Round(Math.Max(0.0, o.EjectorEntrainmentRatio) * 100); h = h * 31 + (int)Math.Round(Math.Max(0.01, o.EjectorJetNozzleD) * 1000); h = h * 31 + (o.EjectorRunning ? 1 : 0); h = h * 31 + (int)Math.Round(Math.Max(0.0, o.EjectorMaxBackpressureBar) * 100); h = h * 31 + (o.EjectorForbidLiquid ? 1 : 0); } // v52/v55.14 + ПРАВКА 90 (П8в): пускатель/противодавление/фазовый запрет — спека
                if (o.Kind == ObjectKind.Cooler || o.Kind == ObjectKind.Heater) { h = h * 31 + (o.UsePowerMode ? 1 : 0); h = h * 31 + (int)Math.Round(o.PowerKw * 10); h = h * 31 + (int)Math.Round(o.LoadPercent); }
                if (o.Kind == ObjectKind.Cooler || o.Kind == ObjectKind.Heater) h = h * 31 + (int)Math.Round(o.DeltaT * 10);
                if (o.Kind == ObjectKind.Reactor) h = h * 31 + (o.Reactions == null ? 0 : o.Reactions.Count);
                if (o.Kind == ObjectKind.Furnace)
                {
                    h = h * 31 + (o.FurnaceConfig == null ? 0 : o.FurnaceConfig.Flows.Count);
                    if (o.FurnaceConfig != null)
                    {
                        // Полная конфигурация печи в fingerprint (ревью п.2.24)
                        h = h * 31 + (int)Math.Round(o.FurnaceConfig.Efficiency * 100);
                        h = h * 31 + (o.FurnaceConfig.HasFuelGas ? 1 : 0);
                        h = h * 31 + (o.FurnaceConfig.UseSelfAspiratingBurners ? 1 : 0);
                        h = h * 31 + (int)Math.Round(o.FurnaceConfig.FuelFlowNm3h * 10);
                        foreach (var f in o.FurnaceConfig.Flows)
                        {
                            h = h * 31 + (int)(f.RadiationArea * 10) + (int)(f.ConvectionArea * 10);
                            h = h * 31 + (int)Math.Round(f.CoilDiameter * 1000);
                            h = h * 31 + (f.ThroughConvection ? 1 : 0) + 2 * (f.ThroughRadiation ? 1 : 0);
                        }
                    }
                }
                if (o.Kind == ObjectKind.Controller)
                {
                    h = h * 31 + (int)o.PidMode;
                    h = h * 31 + (int)Math.Round(o.PidKp * 1000);
                    h = h * 31 + (int)Math.Round(o.PidTi * 100);
                    h = h * 31 + (int)Math.Round(o.PidTd * 100);
                    h = h * 31 + (int)Math.Round(o.PidSetpoint * 100);
                    h = h * 31 + o.PidTargetConnId * 7 + o.PidTargetFittingIndex;
                    h = h * 31 + o.PidSensorObjId;
                }
                // v49 (разбор п.4): привязка датчика к трубе меняет сеть; фазовые составы — плотность/flash ёмкостей
                if (o.Kind == ObjectKind.Sensor) { h = h * 31 + (o.SensorOnPipe ? 1 : 0); h = h * 31 + o.SensorPipeConnId; h = h * 31 + (int)Math.Round(o.SensorPipeT * 1000); }
                // v55.2 (ревью п.5/56): ФАЗНЫЕ составы ИСКЛЮЧЕНЫ из fingerprint — воркер пишет их
                // каждый тик (split/Decantation/ApplyPhaseComposition51), сеть пересобиралась
                // КАЖДЫЙ тик и оптимизация кэша v53-B4 нейтрализовалась. Динамику границ и составов
                // штюцеров каждый тик обновляет RefreshDynamicBoundaryConditions/ApplyPhaseComposition51
                // без пересборки. Пользовательский Composition ОСТАЁТСЯ (правка состава = пересборка).
                if (o.Composition != null) for (int k = 0; k < o.Composition.Count; k++) h = h * 31 + (int)Math.Round(o.Composition[k] * 10000); // v27: 0.01% — правка состава в симуляции пересобирает сеть сразу
                if (o.Nozzles != null) foreach (var nz in o.Nozzles)
                    {
                        h = h * 31 + nz.Id; h = h * 31 + (int)nz.Role; h = h * 31 + (int)Math.Round(nz.Diameter * 1000); h = h * 31 + nz.MaxConnections;
                        h = h * 31 + (int)nz.PositionMode;
                        h = h * 31 + (int)Math.Round(nz.AngleDeg);
                        h = h * 31 + (int)Math.Round(nz.HeightFrac * 1000);
                        h = h * 31 + (int)Math.Round(nz.FixedX * 10);
                        h = h * 31 + (int)Math.Round(nz.FixedY * 10);
                        h = h * 31 + (int)Math.Round(nz.FixedZ * 10);
                    }
            }
            foreach (var c in connections)
            {
                h ^= c.Id * 409; h = h * 31 + (int)Math.Round(c.HydraulicResistance * 100); h = h * 31 + (int)Math.Round(c.Diameter * 10000);
                h = h * 31 + (int)Math.Round(c.FrictionFactor * 10000); h = h * 31 + c.FromId * 7 + c.ToId * 13; h = h * 31 + c.FromNozzleId; h = h * 31 + c.ToNozzleId;
                // ПАКЕТ 65 Блок 3.1: HLC трубы в fingerprint — правка пересобирает спеку (физика тепла)
                h = h * 31 + (int)Math.Round(c.HeatLossCoeff * 10000);
                // v49 (разбор п.4): длина по трассе — режим и опора меняют R
                h = h * 31 + (c.TrackByTrace ? 1 : 0); h = h * 31 + (int)Math.Round(c.TraceRefPixels);
                h = h * 31 + ArmatureTree.TotalFittings(c.Branches); h = h * 31 + (int)Math.Round(c.Length * 100);
                h = h * 31 + (c.IsCheckValve ? 1 : 0);
                h = h * 31 + (c.CheckValveReversed ? 1 : 0);
                h = h * 31 + (int)Math.Round(c.CheckValveLeakageRatio * 1000);
                h = h * 31 + (int)Math.Round(HydraulicEngine.CheckValveZeta(c.CheckValveType) * 10); // v45: тип ОК
                // v43 (аудит 2.9): доп. сопр. и ОТВОДЫ в fingerprint — иначе правки не пересобирали
                // сеть при закэшированном spec (а с v42 длина зависит от отводов!)
                h = h * 31 + (int)Math.Round(c.AdditionalResistance * 100);
                h = h * 31 + ((c.BendPoints == null) ? 0 : c.BendPoints.Count);
                if (c.BendPoints != null)
                    foreach (var bpd in c.BendPoints)
                    { h = h * 31 + (int)Math.Round(bpd.X * 4); h = h * 31 + (int)Math.Round(bpd.Y * 4); h = h * 31 + (int)Math.Round(bpd.Elevation * 100); h = h * 31 + bpd.Order; }
                foreach (var br in c.Branches ?? Enumerable.Empty<ArmatureBranch>())
                    foreach (var f in (br == null ? null : br.Fittings) ?? Enumerable.Empty<ArmatureFitting>())
                    {
                        h = h * 31 + (int)Math.Round(f.Zeta * 100);
                        // v55.17 (реестр п.98): Open/ActualOpen УБРАНЫ из fingerprint — при активном ПИД
                        // (или медленном приводе) они меняются каждый тик и нейтрализовали кэш B4 (пересборка
                        // сети каждый тик). R и IsClosed рёбер с арматурой теперь обновляются в
                        // RefreshDynamicBoundaryConditions по фактическим ActualOpen (O(E_affected)).
                    }
            }
            h = h * 31 + (settings != null && settings.UseLocalResistance ? 1 : 0); return h;
        }

        /// <summary>v55.17 (реестр п.98): счётчик фактических пересборок сети (для эталона кэша B4).</summary>
        public static long NetworkRebuilds;
        // v55.17 (реестр п.110): стабильный хэш строки (кривых ЧРП) для fingerprint
        private static int StringHash(string s)
        {
            int hq110 = 17; foreach (char chq110 in s ?? "") hq110 = hq110 * 31 + chq110; return hq110;
        }
        // v2.3-п1.2: гейт слияния ёмкости — только Tank/Separator, динамика+симуляция, ≥1 штуцер (Р-3).
        // IsPhaseSeparator включает Column — НЕ используем его: колонна не сливается (Р-2).
        private static bool VesselMergeGate(SceneObject o, HydraulicSettings s)
            => o != null && (o.Kind == ObjectKind.Tank || o.Kind == ObjectKind.Separator)
               && s != null && s.DynamicCapacity && s.SimMode
               && o.Nozzles != null && o.Nozzles.Count >= 1
               && o.HeightOverride > 0.01 && o.Volume > 1e-9; // v58.9.157 (п.4): единый предикат радиуса гейта — как в ТР (HeightOverride>0.01 && Volume>1e-9)

        public static NetworkSpec BuildNetwork(List<SceneObject> objects, List<SceneConnection> connections, HydraulicSettings settings, HydraulicResult diag, SimulationState state = null)
        {
            NetworkRebuilds++; // v55.17 (реестр п.98)
            var spec = new NetworkSpec();
            var keyIndex = spec.KeyIndex;
            var byId = new Dictionary<int, SceneObject>();
            int negId = 0;
            foreach (var o in objects) { if (!byId.ContainsKey(o.Id)) byId[o.Id] = o; }

            foreach (var o in byId.Values)
            {
                o.EnsureDefaultNozzles();
                // v58.3 (СП-А Д-Ф-2, решение владельца 03.12): красный сигнал «жидкость есть — состав не задан».
                // Расчёт такой сцены не выполняется: шлюз res.Errors в Calculate (:1028) и SimulateTick
                // (:1077) блокирует сеть до заполнения состава. Тесты задают состав явно (тест v4, Д-Ф-3).
                // v58.3.1 (Д-Ф-2а, перегон 02:28 03.12): состав «есть», если НЕПУСТОЙ хотя бы один из
                // двух списков: LiquidComposition и Composition оба инициализируются нулевыми списками
                // (Count>0 всегда) — выбор «первого непустого» давал нули вместо пользовательского
                // Composition и ложно блокировал сцены (PipeInventory.Displacement, V46, V551).
                if (diag != null && o.IsPhaseSeparator && o.LiquidLevel > 1e-6)
                {
                    bool hasComp583 = (o.LiquidComposition != null && o.LiquidComposition.Sum() > 1e-9)
                                   || (o.Composition != null && o.Composition.Sum() > 1e-9);
                    if (!hasComp583)
                    {
                        diag.Errors.Add($"Объект «{o.Name}»: задан уровень жидкости ({o.LiquidLevel * 100.0:0.#}%), но состав не задан — расчёт заблокирован. Заполните состав в свойствах объекта.");
                        SessionLog.Write($"ВАЛИДАЦИЯ: «{o.Name}»: уровень {o.LiquidLevel * 100.0:0.#}% без состава — расчёт заблокирован (Д-Ф-2).");
                    }
                }
                // v48 (оформление п.4): датчик, «посаженный» на трубопровод, НЕ создаёт узлов —
                // его связи выпадают из сети, показания снимаются с точки связи.
                if (o.Kind == ObjectKind.Sensor && o.SensorOnPipe) continue;
                if (VesselMergeGate(o, settings))
                {
                    // v2.3-п1.2: единый узел подушки объект:0 (NozzleId=0, Generic, IsVesselPad).
                    AddNode(spec, keyIndex, $"{o.Id}:0", o.Id, 0, NozzleRole.Generic);
                    spec.Nodes[keyIndex[$"{o.Id}:0"]].IsVesselPad = true;
                }
                else
                {
                    foreach (var nz in o.Nozzles)
                        AddNode(spec, keyIndex, $"{o.Id}:n{nz.Id}", o.Id, nz.Id, nz.Role);
                }

                // Ёмкость узлов для динамики C·dP/dt (Спринт 2б): только объёмные аппараты
                if (o.Kind == ObjectKind.Tank || o.Kind == ObjectKind.Separator || o.Kind == ObjectKind.Reactor || o.Kind == ObjectKind.Column)
                {
                    double cap = CapacityTotalM3PerBar(o, state); // R40-3 (A5): единый источник формулы (хелпер); v58.9.150 (D1)
                    if (VesselMergeGate(o, settings))
                    {
                        // v2.3-п1.2: полная ёмкость сосуда на один узел (без деления на штуцеры).
                        spec.Nodes[keyIndex[$"{o.Id}:0"]].CapacityM3PerBar = cap;
                    }
                    else
                    {
                        foreach (var nz in o.Nozzles)
                        {
                            string capKey = $"{o.Id}:n{nz.Id}";
                            int ni = keyIndex[capKey];
                            spec.Nodes[ni].CapacityM3PerBar = cap / Math.Max(1, o.Nozzles.Count);
                        }
                    }
                }
                // ПРАВКА 90 (П6б, решение владельца): ТО — ёмкостной аппарат с ДВУМЯ пространствами.
                // Ёмкость берётся не из фиктивного Volume=10, а из HxTubeVolume/HxShellVolume и
                // распределяется по штуцерам СВОЕЙ стороны пропорционально объёму пространства
                // (не поровну на четыре). Инверсия hot↔cold — явная (HxTubeSideIsHot), не угадывается.
                if (o.Kind == ObjectKind.HeatExchanger)
                {
                    HxSideCapacitiesM3PerBar(o, out double capH6, out double capC6);
                    int nH6 = Math.Max(1, o.Nozzles.Count(x => x != null && (x.Role == NozzleRole.HxHotIn || x.Role == NozzleRole.HxHotOut)));
                    int nC6 = Math.Max(1, o.Nozzles.Count(x => x != null && (x.Role == NozzleRole.HxColdIn || x.Role == NozzleRole.HxColdOut)));
                    foreach (var nz in o.Nozzles)
                    {
                        bool isHot = nz.Role == NozzleRole.HxHotIn || nz.Role == NozzleRole.HxHotOut;
                        bool isCold = nz.Role == NozzleRole.HxColdIn || nz.Role == NozzleRole.HxColdOut;
                        if (!isHot && !isCold) continue;
                        string capKey = $"{o.Id}:n{nz.Id}";
                        int ni = keyIndex[capKey];
                        spec.Nodes[ni].CapacityM3PerBar = (isHot ? capH6 : capC6) / (isHot ? nH6 : nC6);
                    }
                }
            }

            foreach (var s in spec.Nodes)
            {
                if (!byId.TryGetValue(s.ObjId, out var o)) continue;
                if (o.Kind == ObjectKind.TerminalPoint) { s.IsBoundary = true; s.BoundaryP = o.Pressure; s.Temperature = o.Temperature; s.MoleFractions = TemperaturePropagator.MoleFromComposition(o); }
                // v59 (реестр п.120, Т3): порты расчётного терминала — граничные узлы сети (P/T объекта).
                // Семантика v1: порт = независимая крайняя точка; пересчёт выражениями — после
                // утверждения семантики владельцем (отдельный этап, реестр).
                else if (o.Kind == ObjectKind.CalcTerminal)
                {
                    // v60 (п.120, полный Т3): при сборке сети — та же семантика per-port
                    s.IsBoundary = true;
                    var nzT60b = o.Nozzles != null ? o.Nozzles.FirstOrDefault(nn => nn != null && nn.Id == s.NozzleId) : null;
                    string portN60b = nzT60b != null ? (nzT60b.Name ?? "").Trim() : "";
                    var pv60b = (o.TerminalPortValues ?? new List<TerminalPortValue>())
                        .FirstOrDefault(v => v != null && string.Equals(v.PortName, portN60b, StringComparison.Ordinal));
                    bool isOut60b = (o.TerminalPorts ?? new List<TerminalPortSpec>())
                        .Any(pp => pp != null && string.Equals(pp.Name, portN60b, StringComparison.Ordinal) && !pp.IsInput);
                    if (isOut60b && pv60b != null && pv60b.P > 0) s.BoundaryP = pv60b.P; else s.BoundaryP = Math.Max(0.05, o.Pressure);
                    s.Temperature = (isOut60b && pv60b != null && pv60b.T != 0) ? pv60b.T : o.Temperature;
                    // v61 (R1): состав out-порта — вычисленный метод (Y1..Y40), если назначен
                    if (isOut60b && pv60b != null && pv60b.Comp != null && pv60b.Comp.Count > 0 && pv60b.Comp.Sum() > 1e-12)
                        s.MoleFractions = pv60b.Comp.ToArray();
                    else
                        s.MoleFractions = TemperaturePropagator.MoleFromComposition(o);
                }
                else if (s.Role == NozzleRole.HxHotIn && !double.IsNaN(o.HxHotTemperature)) { s.Temperature = o.HxHotTemperature; s.HxHotFixed = true; }
                else if (s.Role == NozzleRole.FurnaceFuel)
                {
                    // v35 (ревью 1.14): при подключённой топливной линии узел НЕ граничный —
                    // давление задаёт реальная сеть; без подключения — фиксированный источник 1.5 бар.
                    var fuelConn = connections.FirstOrDefault(c => c.ToId == s.ObjId && c.ToNozzleId == s.NozzleId);
                    // v50 (этап 2, замечание технолога): «самоподсасывающие горелки» — печь ТЯНЕТ
                    // топливо из подключённой линии: узел ГРАНИЧНЫЙ с давлением топки (~1 бар).
                    // Раньше узел оставался внутренним тупиковым — расход в топливной линии
                    // был всегда 0, печь «не горела» и поток не нагревался.
                    s.IsBoundary = true;
                    s.BoundaryP = (fuelConn == null) ? 1.5 : 1.0;
                    s.Temperature = 20;
                    var fuelSrc = (fuelConn != null && byId.TryGetValue(fuelConn.FromId, out var fsrc)) ? fsrc : null;
                    var fx = (fuelSrc != null) ? TemperaturePropagator.MoleFromComposition(fuelSrc) : null;
                    if (fx == null && o.FurnaceConfig != null && o.FurnaceConfig.HasFuelGas) fx = DefaultFuelMole();
                    s.MoleFractions = fx;
                }
                else if (s.Role == NozzleRole.FurnaceAir) { s.IsBoundary = true; s.BoundaryP = 1.0; s.Temperature = 20; }
                else if ((o.Kind == ObjectKind.Tank || o.Kind == ObjectKind.Separator || o.Kind == ObjectKind.Column) && settings != null && settings.DynamicCapacity)
                {
                    // v47 (замечания технолога п.7/8): при «ёмкости=вкл» узлы ёмкости — ИСТОЧНИКИ
                    // ДАВЛЕНИЯ (P газа + гидростатика по высоте штюцера): сеть балансируется
                    // ПРОТИВ газовой подушки — приток сжимает газ (P растёт) и затухает;
                    // дренаж — гидростатика гонит жидкость. Раньше узлы ёмкости были
                    // «внутренними» — сеть их протыкала, газ не подпирал приток,
                    // ёмкость работала как труба. При «ёмкости=выкл» — прежнее поведение.
                    double zNz47b = 0.0;
                    var nz47b = o.Nozzles?.FirstOrDefault(nz => nz != null && nz.Id == s.NozzleId);
                    if (nz47b != null) zNz47b = nz47b.GetWorldPosition(o).Item3;
                    s.IsBoundary = true;
                    s.BoundaryP = Math.Max(0.001, HydrostaticP(o, zNz47b)); // v55.2 (ревью п.50): двухслойная гидростатика (вода+УВ), единая формула | v58.6.4: пол 0.001 (согласование с v58.6.1/2)
                    // v51 (ТЗ владельца): состав штюцера — ФАЗА по погружённости — применяется
                    // пост-обработкой ApplyPhaseComposition51 (после ячеек), см. TemperaturePropagator
                }

                if (o.Kind == ObjectKind.HeatExchanger && (s.Role == NozzleRole.HxHotIn || s.Role == NozzleRole.HxHotOut || s.Role == NozzleRole.HxColdIn || s.Role == NozzleRole.HxColdOut))
                {
                    s.HeatLossKV = 0; s.HxKF = diag.HxSkipped.ContainsKey(o.Id) ? 0 : Math.Max(0, o.HxKF);
                    s.HxTauSeconds = Math.Max(0.0, o.HxThermalInertiaSeconds); // R57-6 (ТЗ-Блок 2): тепловая инерция ТО — параметр объекта
                    s.HxTInitC = o.Temperature; // R57-6: старт инерционной траектории — температура аппарата
                }
                else if (o.Kind != ObjectKind.TerminalPoint && o.Kind != ObjectKind.Node && s.Role != NozzleRole.PumpIn && s.Role != NozzleRole.PumpOut && s.Role != NozzleRole.FurnaceFuel && s.Role != NozzleRole.FurnaceAir)
                    s.HeatLossKV = Math.Max(0, o.HeatLossCoeff * o.Volume) / Math.Max(1, o.Nozzles.Count);
            }

            foreach (var o in byId.Values.Where(x => x.Kind == ObjectKind.HeatExchanger))
            {
                var hIn = o.Nozzles.FirstOrDefault(n => n.Role == NozzleRole.HxHotIn);
                var hOut = o.Nozzles.FirstOrDefault(n => n.Role == NozzleRole.HxHotOut);
                var cIn = o.Nozzles.FirstOrDefault(n => n.Role == NozzleRole.HxColdIn);
                var cOut = o.Nozzles.FirstOrDefault(n => n.Role == NozzleRole.HxColdOut);
                // Диагностика пропуска ТХ — раньше поле никогда не заполнялось (ревью п.2.28)
                if (hIn == null || hOut == null || cIn == null || cOut == null)
                    diag.HxSkipped[o.Id] = "не подключены все четыре штуцера (гор./хол. стороны) — теплообмен пропущен";
                if (hIn != null && hOut != null) spec.Edges.Add(new NetworkEdgeSpec { IndexA = keyIndex[$"{o.Id}:n{hIn.Id}"], IndexB = keyIndex[$"{o.Id}:n{hOut.Id}"], R = 1e5, Diameter = 0.2, ConnId = --negId, OwnerObjId = o.Id, ConnName = o.Name + " (горячий)" });
                if (cIn != null && cOut != null) spec.Edges.Add(new NetworkEdgeSpec { IndexA = keyIndex[$"{o.Id}:n{cIn.Id}"], IndexB = keyIndex[$"{o.Id}:n{cOut.Id}"], R = 1e5, Diameter = 0.2, ConnId = --negId, OwnerObjId = o.Id, ConnName = o.Name + " (холодный)" });
            }

            foreach (var o in byId.Values.Where(x => x.Kind == ObjectKind.Furnace && x.FurnaceConfig != null && x.FurnaceConfig.Flows.Count > 0))
            {
                var inNz = o.FindNozzleByName("in");
                var outNz = o.FindNozzleByName("out");
                if (inNz == null || outNz == null || !keyIndex.ContainsKey($"{o.Id}:n{inNz.Id}") || !keyIndex.ContainsKey($"{o.Id}:n{outNz.Id}")) continue;
                for (int i = 0; i < o.FurnaceConfig.Flows.Count; i++)
                {
                    var flow = o.FurnaceConfig.Flows[i];
                    double d = Math.Max(0.02, flow.CoilDiameter);
                    double surfaceArea = Math.Max(0.1, flow.RadiationArea + flow.ConvectionArea);
                    double L = surfaceArea / (Math.PI * d);
                    double R = HydraulicFormulas.FrictionToR(0.02, L, PhysicalConstants.DefaultDensityKgM3, d);
                    spec.Edges.Add(new NetworkEdgeSpec { IndexA = keyIndex[$"{o.Id}:n{inNz.Id}"], IndexB = keyIndex[$"{o.Id}:n{outNz.Id}"], R = Math.Max(1e-3, R), Diameter = d, ConnId = --negId, OwnerObjId = o.Id, ConnName = o.Name + " змеевик " + (i + 1), IsPipe = true, PipeLength = L, FrictionGiven = true });
                }
            }

            foreach (var o in byId.Values.Where(x => x.Kind == ObjectKind.Cooler || x.Kind == ObjectKind.Heater))
            {
                var inNz = o.FindNozzleByName("in");
                var outNz = o.FindNozzleByName("out");
                if (inNz != null && outNz != null && keyIndex.ContainsKey($"{o.Id}:n{inNz.Id}") && keyIndex.ContainsKey($"{o.Id}:n{outNz.Id}"))
                {
                    spec.Edges.Add(new NetworkEdgeSpec { IndexA = keyIndex[$"{o.Id}:n{inNz.Id}"], IndexB = keyIndex[$"{o.Id}:n{outNz.Id}"], R = 1e4, Diameter = 0.3, ConnId = --negId, OwnerObjId = o.Id, ConnName = o.Name + " (внутренний)", IsPipe = true, FrictionGiven = true });
                }
            }

            // v48: датчики-на-трубе уже исключены (узлы не созданы, их связи пропускаются);
            // «врезанные» датчики — прежний механизм (R=1e5 между своими узлами).
            // v52 (решение владельца): эжектор — активный поток втягивает пассивный;
            // упрощённая модель v52: рёбра act→out (R) и suc→out (R с эжектирующим подъёмом
            // давления ΔP всаса, задаваемое поле EjectorSuctionDpBar); узел out — обычное
            // смешение (мгновенный состав по входам). Расчёт струи/критика — отложено.
            foreach (var ej in byId.Values.Where(x => x.Kind == ObjectKind.Ejector))
            {
                var nAct = ej.Nozzles != null ? ej.Nozzles.FirstOrDefault(nz => nz != null && nz.Name == "act") : null;
                var nSuc = ej.Nozzles != null ? ej.Nozzles.FirstOrDefault(nz => nz != null && nz.Name == "suc") : null;
                var nOut = ej.Nozzles != null ? ej.Nozzles.FirstOrDefault(nz => nz != null && nz.Name == "out") : null;
                string kAct = nAct != null ? $"{ej.Id}:n{nAct.Id}" : null;
                string kSuc = nSuc != null ? $"{ej.Id}:n{nSuc.Id}" : null;
                string kOut = nOut != null ? $"{ej.Id}:n{nOut.Id}" : null;
                // v58.9.76 (Дима П8г): фаза среды на всасе эжектора — штатный flash.
                // Эжектор не перекачивает жидкость; порог Beta > 0.5 = газ, как в коде.
                double ejSucBeta76 = double.NaN;
                if (nSuc != null)
                {
                    var cSuc76 = connections.FirstOrDefault(c => c != null && c.ToId == ej.Id && c.ToNozzleId == nSuc.Id);
                    SceneObject srcSuc76 = (cSuc76 != null) ? objects.FirstOrDefault(x => x != null && x.Id == cSuc76.FromId) : null;
                    if (srcSuc76 != null && srcSuc76.Composition != null && srcSuc76.Composition.Sum() > 1e-9)
                    {
                        double t76 = double.IsNaN(srcSuc76.Temperature) ? 20.0 : srcSuc76.Temperature;
                        double[] x76 = srcSuc76.Composition.ToArray();
                        double s76 = x76.Sum();
                        for (int i = 0; i < x76.Length; i++) x76[i] /= s76;
                        double p76 = !double.IsNaN(srcSuc76.Pressure) ? srcSuc76.Pressure
                            : (!double.IsNaN(srcSuc76.GasPressure) ? srcSuc76.GasPressure : 0.0);
                        var fl76 = FlashEngine.FlashFor(x76, Math.Max(0.001, p76) + 1.01325, t76);
                        if (fl76 != null && !double.IsNaN(fl76.Beta)) ejSucBeta76 = fl76.Beta;
                    }
                }
                if (kOut != null && keyIndex.ContainsKey(kOut))
                {
                    int actIdx24 = -1;
                    if (kAct != null && keyIndex.ContainsKey(kAct))
                    {
                        // v55.14 (реестр п.42): диаметр act-ребра = сопло эжектора (поле, ранее 0.2 жёстко)
                        spec.Edges.Add(new NetworkEdgeSpec { ConnId = --negId, OwnerObjId = ej.Id, ConnName = ej.Name + " (активный)", IndexA = keyIndex[kAct], IndexB = keyIndex[kOut], R = 1e3, Diameter = Math.Max(0.01, ej.EjectorJetNozzleD), Za = 0, Zb = 0, IsPipe = true, FrictionGiven = true });
                        actIdx24 = spec.Edges.Count - 1; // v55.13 (п.24): индекс активного ребра для suc-клампа
                    }
                    if (kSuc != null && keyIndex.ContainsKey(kSuc))
                    {
                        // ПРАВКА 90 (П8б/в): пускатель эжектора — ВЫКЛ даёт dpMax=0 (ребро пассивно,
                        // как остановленный насос); предельное противодавление и фазовый запрет — из свойств.
                        spec.Edges.Add(new NetworkEdgeSpec { ConnId = --negId, OwnerObjId = ej.Id, ConnName = ej.Name + " (всас)", IndexA = keyIndex[kSuc], IndexB = keyIndex[kOut], R = 1e3, Diameter = 0.2, Za = 0, Zb = 0, IsPump = true, PumpMaxQ = Math.Max(1e-9, ej.PumpMaxFlow) / 3600.0, PumpMaxDpPa = ej.EjectorRunning ? Math.Max(0.0, ej.EjectorSuctionDpBar) * 1e5 : 0.0, PumpCavPa = 0, PumpMinHeadPct = 0, EjectorActiveEdgeIdx = actIdx24, EjectorEntrainmentRatio = Math.Max(0.0, ej.EjectorEntrainmentRatio), EjectorMaxBackpressurePa = ej.EjectorMaxBackpressureBar > 0.0 ? ej.EjectorMaxBackpressureBar * 1e5 : 0.0, EjectorPhaseForbid = ej.EjectorForbidLiquid, GasMachine = true, SuctionBeta = ejSucBeta76 });
                    }
                }
            }
            foreach (var o in byId.Values.Where(x => x.Kind == ObjectKind.Sensor && !x.SensorOnPipe))
            {
                var inNz = o.Nozzles.FirstOrDefault();
                var outNz = o.Nozzles.LastOrDefault();
                if (inNz != null && outNz != null && keyIndex.ContainsKey($"{o.Id}:n{inNz.Id}") && keyIndex.ContainsKey($"{o.Id}:n{outNz.Id}"))
                {
                    spec.Edges.Add(new NetworkEdgeSpec { IndexA = keyIndex[$"{o.Id}:n{inNz.Id}"], IndexB = keyIndex[$"{o.Id}:n{outNz.Id}"], R = 1e5, Diameter = 0.2, ConnId = --negId, OwnerObjId = o.Id, ConnName = o.Name + " (датчик)", IsPipe = true, FrictionGiven = true });
                }
            }

            foreach (var o in byId.Values.Where(x => x.Kind == ObjectKind.Node || x.Kind == ObjectKind.Tank || x.Kind == ObjectKind.Separator || x.Kind == ObjectKind.Reactor || x.Kind == ObjectKind.Column))
            {
                // v55.3 (реестр п.60): при динамической ёмкости внутренние связи штюцер↔штюцер не нужны
                // (ячейка и так единая) — убирают паразитную циркуляцию из отчётов; у Node оставляем.
                if (settings.DynamicCapacity && (o.Kind == ObjectKind.Tank || o.Kind == ObjectKind.Separator || o.Kind == ObjectKind.Column)) continue;
                var nzs = o.Nozzles;
                if (nzs != null && nzs.Count > 1)
                {
                    string baseKey = $"{o.Id}:n{nzs[0].Id}";
                    if (keyIndex.ContainsKey(baseKey))
                    {
                        for (int i = 1; i < nzs.Count; i++)
                        {
                            string otherKey = $"{o.Id}:n{nzs[i].Id}";
                            if (keyIndex.ContainsKey(otherKey))
                            {
                                spec.Edges.Add(new NetworkEdgeSpec { IndexA = keyIndex[baseKey], IndexB = keyIndex[otherKey], R = 1e5, Diameter = 0.5, ConnId = --negId, OwnerObjId = o.Id, ConnName = o.Name + " (внутренний)", IsPipe = true, FrictionGiven = true });
                            }
                        }
                    }
                }
            }

            foreach (var c in connections)
            {
                if (!byId.TryGetValue(c.FromId, out var from) || !byId.TryGetValue(c.ToId, out var to)) continue;
                var fromNozzle = from.Nozzles.FirstOrDefault(n => n.Id == c.FromNozzleId) ?? from.FindNozzleByName(c.FromPort);
                var toNozzle = to.Nozzles.FirstOrDefault(n => n.Id == c.ToNozzleId) ?? to.FindNozzleByName(c.ToPort);
                if (fromNozzle == null || toNozzle == null) continue;
                string fromKey = VesselMergeGate(from, settings) ? $"{from.Id}:0" : $"{from.Id}:n{fromNozzle.Id}"; // v2.3-п1.2: слитой конец — ключ :0
                string toKey = VesselMergeGate(to, settings) ? $"{to.Id}:0" : $"{to.Id}:n{toNozzle.Id}"; // v2.3-п1.2
                if (!keyIndex.ContainsKey(fromKey) || !keyIndex.ContainsKey(toKey)) continue;

                var fPos = fromNozzle.GetWorldPosition(from);
                var tPos = toNozzle.GetWorldPosition(to);
                double zetaArm = ArmatureTree.EquivalentZeta(c.Branches, diag.Warnings); // v79 (Р.3)
                // v45 (замечание технолога п.6): ζ отвода зависит от УГЛА поворота трассы.
                // Прямой участок (отвод без излома) почти не даёт сопротивления (только валики
                // сварных швов), повороты 0..180° — по формуле Hoffmann; каждое изменение
                // элевации — вертикальное колено 90°. Раньше было плоско 0.3 за отвод.
                double zetaElbows = BendZetaTotal(fPos, tPos, c);
                double zetaObj = from.LocalResistance + to.LocalResistance;
                // v45 (замечание технолога п.6): ОК промышленного исполнения имеет гидравлическое
                // сопротивление (сложная форма внутреннего пространства); шаровый — почти не даёт.
                double zetaOk = c.IsCheckValve ? CheckValveZeta(c.CheckValveType) : 0.0;
                double zetaTotal = zetaArm + zetaElbows + zetaOk + c.AdditionalResistance + (settings.UseLocalResistance ? zetaObj : 0);
                var edge = new NetworkEdgeSpec { ConnId = c.Id, ConnName = c.Name, IndexA = keyIndex[fromKey], IndexB = keyIndex[toKey], Diameter = c.Diameter > 0 ? c.Diameter : 0.1, Za = fPos.Item3, Zb = tPos.Item3, NozzleIdA = fromNozzle.Id, NozzleIdB = toNozzle.Id, HeatLossCoeff = c.HeatLossCoeff }; // ПАКЕТ 65 Блок 3.1: HLC трубы — из связи (0 = выкл)
                double rho = PhysicalConstants.DefaultDensityKgM3; var moleFrom = TemperaturePropagator.MoleFromComposition(from);
                // v53 (B1, аудит): плотность среды в ТРУБЕ — по ФАЗЕ ШТЮЦЕРА (высота относительно
                // уровня в источнике/приёмнике), а не по факту наличия жидкого состава.
                // Газ из верхнего штуцера ёмкости — газовая rho (иначе R завышен в ~1000 раз,
                // расход занижен в ~30 раз); жидкость из нижнего — жидкая; в полосе релаксации
                // ±0.2 м — смесь. Если фазную классификацию применить нельзя (составов нет) —
                // прежняя логика v47: жидкая при LiquidComposition, иначе газ по общему составу.
                // w50 (спринт 1, ревью D4): ρ РЕБРА = плотность АПСТРИМ-ПОТОКА (что лежит в трубе):
                // (1) фаза штюцера, если исток — ёмкость; (2) состав/T/P ИСТОЧНИКА; (3) только
                // затем фаза штюцера ПРИЁМНИКА. Раньше фаза приёмника перекрывала состав источника —
                // труба «терминал→сепаратор» считалась донной жидкостью сепаратора (×1600 по ρ).
                double rho53 = double.NaN;
                if (from.IsPhaseSeparator && fromNozzle != null) rho53 = PhaseRhoForNozzle(from, fromNozzle, settings); // v58.9.11: окно из settings
                if (double.IsNaN(rho53) && moleFrom != null)
                    rho53 = CalculateDensity(moleFrom, from.Temperature, from.Pressure, settings.UsePR); // w50: апстрим-поток
                // R32 (итерация-9, решение КП2.1-В.4): ветка фазы ПРИЁМНИКА УДАЛЕНА — плотность
                // трубы определяется ИСТОЧНИКОМ (фаза на отметке его штуцера / состав-T-P источника),
                // приёмник — downstream. Порог 50 кг/м³ из R28b — только sanity-диагностика (потом).
                if (!double.IsNaN(rho53)) rho = rho53;
                else
                {
                    var liqFrom47 = (from.IsPhaseSeparator && from.LiquidComposition != null && from.LiquidComposition.Count > 0 && from.LiquidComposition.Sum() > 1e-6) ? from.LiquidComposition.ToArray() : null;
                    var liqTo47 = (to.IsPhaseSeparator && to.LiquidComposition != null && to.LiquidComposition.Count > 0 && to.LiquidComposition.Sum() > 1e-6) ? to.LiquidComposition.ToArray() : null;
                    if (liqFrom47 != null) rho = CalculateLiquidDensity(liqFrom47, from.Temperature);
                    else if (liqTo47 != null) rho = CalculateLiquidDensity(liqTo47, to.Temperature);
                    else if (moleFrom != null) rho = CalculateDensity(moleFrom, from.Temperature, from.Pressure, settings.UsePR); // v70 (п.27)
                    else { var moleTo = TemperaturePropagator.MoleFromComposition(to); if (moleTo != null) rho = CalculateDensity(moleTo, to.Temperature, to.Pressure, settings.UsePR); } // v70 (п.27)
                }
                edge.Density = rho;
                // R39-2 (Р-10): Psat среды трубы — по составу ИСТОЧНИКА ребра (как ρ):
                // жидкая фаза штюцера-истока, иначе общий состав; Psat смеси = Σ x·Psat(T).
                // Применяется только к ЖИДКОСТНЫМ трубам (ρ > 300) — газовые не «разрываются».
                {
                    double psatPa43 = 0.0;
                    double[] xPsat43 = null; double tPsat43 = from.Temperature;
                    var nzFrom43 = fromNozzle;
                    if (from.IsPhaseSeparator && nzFrom43 != null)
                    {
                        var (x43, isLiq43) = NozzlePhaseComposition(from, nzFrom43);
                        xPsat43 = x43;
                    }
                    if (xPsat43 == null && moleFrom != null) xPsat43 = moleFrom;
                    if (xPsat43 != null && rho > 300.0 && !double.IsNaN(tPsat43) && ComponentLibrary.Items.Count > 0)
                    {
                        // R39-2 (фикс R39-2.2): состав может быть в ПРОЦЕНТАХ (LiquidComposition до split)
                        // или долях — нормируем на сумму, иначе Psat завышен ×100 (ложный разрыв сифона)
                        double sNorm43 = 0.0;
                        for (int i43n = 0; i43n < xPsat43.Length && i43n < ComponentLibrary.Items.Count; i43n++) sNorm43 += Math.Max(0.0, xPsat43[i43n]);
                        if (sNorm43 < 1e-9) sNorm43 = 1.0;
                        double sum43 = 0.0;
                        for (int i43 = 0; i43 < xPsat43.Length && i43 < ComponentLibrary.Items.Count; i43++)
                            if (xPsat43[i43] > 1e-9 && ComponentLibrary.Items[i43] != null)
                                sum43 += (xPsat43[i43] / sNorm43) * ComponentLibrary.Items[i43].SaturationPressure(tPsat43, out _, out _) * 1e6;
                        psatPa43 = sum43;
                    }
                    edge.PsatPa = psatPa43;
                }

                edge.IsCheckValve = c.IsCheckValve;
                // v35 (ревью 1.3): связь рвётся только если закрыты ВСЕ пути (все ветви) —
                // у параллельных ветвей закрытие одной не блокирует трубу.
                edge.IsClosed = ArmatureTree.AllBranchesClosed(c.Branches) || ArmatureTree.EquivalentZeta(c.Branches) >= ArmatureConstants.ClosedZetaThreshold; // R34 (2.3, ревью): единый предикат — развязный граф (ζ_eq=ClosedZeta) не даёт фантомного расхода
                edge.CheckValveReversed = c.CheckValveReversed;
                edge.CheckValveLeakageRatio = Math.Max(0.001, Math.Min(0.5, c.CheckValveLeakageRatio));
                edge.CheckValveType = c.CheckValveType; // v49 (разбор п.14): тип ОК в ребро (потребители поля)

                if (c.HydraulicResistance > 0)
                {
                    edge.R = c.HydraulicResistance; edge.IsPipe = true; edge.FrictionGiven = true; edge.PipeLength = Math.Max(0.5, c.Length);
                    edge.RBase = edge.R; // v55.18 (п.98): база R без ζ — для честного refresh при движении привода
                if (zetaTotal > 0) { edge.R += HydraulicFormulas.LocalResistanceToR(zetaTotal, rho, edge.Diameter); edge.ZetaEq = zetaTotal; edge.ZetaArm = zetaArm; edge.ZetaRest = zetaTotal - zetaArm; } // v55.17 (п.98)
                }
                else
                {
                    // v42 (замечание технолога п.2): длина учитывает ФАКТИЧЕСКУЮ трассу с отводами —
                    // сумма 3D-сегментов полилинии. Заданную длину не уменьшаем; удлинение отводами учитываем.
                    double lenUser = c.Length;
                    // v47 (замечание «оформление» п.1): длина по трассе с опорным масштабом —
                    // при растяжении трассы заданная длина пересчитывается пропорционально
                    // пиксельной длине трассы; перебитая цифра становится новой опорой.
                    if (c.TrackByTrace && c.TraceRefPixels > 1e-6 && lenUser > 0)
                    {
                        double pxNow = PipePolylineLength(fPos.Item1, fPos.Item2, fPos.Item3, c, tPos.Item1, tPos.Item2, tPos.Item3);
                        double pxXy = SceneConnection.TracePathPixels(from, to, c);
                        // v77 (реестр п.37): при откалиброванном масштабе сцены — длина = пиксели × масштаб;
                        // иначе прежняя семантика v47 (пропорция от индивидуальной опоры)
                        if (pxXy > 1e-6) lenUser = SceneConnection.TraceLengthAfterStretch(lenUser, c.TraceRefPixels, pxXy, settings?.ScaleMetersPerPixel);
                        _ = pxNow;
                    }
                    double L = Math.Max(Math.Max(0.5, lenUser), PipePolylineLength(fPos.Item1, fPos.Item2, fPos.Item3, c, tPos.Item1, tPos.Item2, tPos.Item3));
                    // v46 (B2 ревью): длина не задана И трасса по элевациям ≈ 0 — сопротивление
                    // будет как у 0.5 м трубы (скрытая ошибка гидравлики). Предупреждение —
                    // без смены физики (решение владельца о метрическом масштабе канвы).
                    if (c.Length <= 0 && L < 1.0)
                        diag.Warnings.Add($"Связь «{c.Name}»: длина не задана — взята длина трассы ≈ {L:0.#} м, сопротивление посчитано для неё. Задайте длину или проложите трассу в окне свойств связи.");
                    double lambda = c.FrictionFactor > 0 ? c.FrictionFactor : 0.02;
                    edge.FrictionFactor = lambda; // v53 (B4): для RefreshDynamicBoundaryConditions
                    edge.R = HydraulicFormulas.FrictionToR(lambda, L, rho, edge.Diameter); edge.IsPipe = true; edge.PipeLength = L; edge.FrictionGiven = false;
                    // v74 (реестр п.14): двухфазная поправка (L-M) — к трению; ζ-местные — без поправки (упрощение)
                    double[] mole74 = moleFrom;
                    if (mole74 == null) { var moleTo74 = TemperaturePropagator.MoleFromComposition(to); if (moleTo74 != null) mole74 = moleTo74; }
                    edge.R *= TwoPhaseFactorConn(c, mole74, from.Temperature, from.Pressure, settings, settings.UsePR); // v75 (КП2.1-С1): режим/C с ребра
                    edge.RBase = edge.R; // v55.18 (п.98): база R без ζ — для честного refresh при движении привода
                    // v2.3-w18 (127 ч.2а, решение владельца): сопротивление горелки ζ — на рёбрах,
                    // входящих в топливный штуцер печи. Раньше топливный узел — «идеальная» граница
                    // P=1 бар: расход ограничен только краном (888 м³/ч при 5%, ~5440 при 100%).
                    // ζ вносится в R и в ZetaEq — refresh (v55.18) сохраняет член при движении привода.
                    bool toFuel18 = to != null && to.Kind == ObjectKind.Furnace && to.Nozzles != null &&
                        to.Nozzles.Any(nn => nn != null && nn.Name == c.ToPort && nn.Role == NozzleRole.FurnaceFuel);
                    double fuelZeta18 = (toFuel18 && to.FurnaceConfig != null) ? Math.Max(0.0, to.FurnaceConfig.FuelNozzleZeta) : 0.0;
                    if (fuelZeta18 > 0)
                    {
                        edge.R += HydraulicFormulas.LocalResistanceToR(fuelZeta18, Math.Max(0.01, rho), edge.Diameter);
                        edge.ZetaEq += fuelZeta18;
                    }
                if (zetaTotal > 0) { edge.R += HydraulicFormulas.LocalResistanceToR(zetaTotal, rho, edge.Diameter); edge.ZetaEq = zetaTotal; edge.ZetaArm = zetaArm; edge.ZetaRest = zetaTotal - zetaArm; } // v55.17 (п.98)
                }

                edge.R = Math.Min(edge.R, 1e14);
                // v27: объём трубы для трассировки вытеснения (та же длина, что и в R)
                edge.PipeVolume = Math.PI / 4.0 * edge.Diameter * edge.Diameter * Math.Max(0.5, edge.PipeLength);
                spec.Edges.Add(edge);
            }

            foreach (var po in objects)
            {
                if (po == null || (po.Kind != ObjectKind.Pump && po.Kind != ObjectKind.Compressor)) continue; // v52
                string sk = po.Id + ":n" + po.Nozzles.FirstOrDefault(n => n.Role == NozzleRole.PumpIn)?.Id;
                string dk = po.Id + ":n" + po.Nozzles.FirstOrDefault(n => n.Role == NozzleRole.PumpOut)?.Id;
                if (!keyIndex.ContainsKey(sk) || !keyIndex.ContainsKey(dk)) continue;
                // v34: пускатель ВЫКЛ → жёсткий обратный клапан (напор 0, поток только вперёд);
                // ВКЛ → характеристика Q–ΔP с кавитационным клампом по давлению всаса.
                // v51: ЧРП — при 0% ребро практически закрыто (останов), подача и напор пропорциональны частоте
                double duty51 = po.PumpRunning ? Math.Max(0.0, Math.Min(100.0, po.PumpDutyPercent)) / 100.0 : 0.0;
                // v55.17 (реестр п.110): кривая ЧРП — «Реалистичная» маппирует уставку в фактическую
                // долю производительности: 0–20 % ≈ мёртвая зона, 20–40 % мягкий старт, 40–100 % рабочий
                // диапазон (замечание Димы: линейная в реалиях не так ведёт себя).
                double dutyEff110 = duty51;
                if (string.Equals((po.PumpDutyCurve ?? "").Trim(), "Реалистичная", StringComparison.OrdinalIgnoreCase) && duty51 > 0)
                    dutyEff110 = Math.Pow(Math.Max(0.0, (duty51 * 100.0 - 15.0) / 85.0), 1.35);
                // v55.7 (реестр п.23): NPSH — параметры всаса из объекта-источника линии всаса
                // (ρ по составу и T; Psat смеси = Σ x·Psat(T) — мольные доли)
                double npshtRho23 = 0.0, npshtPsatPa23 = 0.0;
                if (po.PumpNpshtEnabled)
                {
                    var nzIn23 = po.Nozzles.FirstOrDefault(n => n != null && n.Role == NozzleRole.PumpIn);
                    var cIn23 = (nzIn23 != null)
                        ? connections.FirstOrDefault(c => c != null && c.ToId == po.Id && c.ToNozzleId == nzIn23.Id)
                        : connections.FirstOrDefault(c => c != null && c.ToId == po.Id);
                    SceneObject src23 = (cIn23 != null) ? objects.FirstOrDefault(x => x != null && x.Id == cIn23.FromId) : null;
                    if (src23 != null)
                    {
                        double t23 = double.IsNaN(src23.Temperature) ? 25.0 : src23.Temperature;
                        double[] x23 = (src23.Composition != null && src23.Composition.Sum() > 1e-9) ? src23.Composition.ToArray() : null;
                        if (x23 != null)
                        {
                            double s23 = x23.Sum();
                            double[] xN23 = new double[x23.Length];
                            for (int i = 0; i < x23.Length; i++) xN23[i] = x23[i] / s23;
                            npshtRho23 = CalculateLiquidDensity(xN23, t23);
                            for (int i = 0; i < xN23.Length && i < ComponentLibrary.Items.Count; i++)
                                if (xN23[i] > 1e-9) npshtPsatPa23 += xN23[i] * ComponentLibrary.Items[i].SaturationPressure(t23, out _, out _) * 1e6;
                        }
                    }
                }
                // v58.9.74 (Дима П9е): фаза среды на всасе компрессора — штатный flash.
                // Порог Beta > 0.5 = газ уже принят в коде (HydraulicEngine:1009 и др.).
                // Давление приводится к АБСОЛЮТНОМУ: FlashFor ждёт бар-абс (K = Psat/P).
                double suctionBeta74 = double.NaN;
                if (po.Kind == ObjectKind.Compressor)
                {
                    var nzIn74 = po.Nozzles.FirstOrDefault(n => n != null && n.Role == NozzleRole.PumpIn);
                    // v58.9.129 (П9е): резолв по id ИЛИ по имени порта — как в сборке сети
                    // (:2263-2264). Иначе загруженный проект с несовпавшим именем порта
                    // (MainForm:2260-2264 молча оставляет id=0) даёт SuctionBeta=NaN,
                    // и запрет жидкости через компрессор не срабатывает.
                    var cIn74 = (nzIn74 != null)
                        ? (connections.FirstOrDefault(c => c != null && c.ToId == po.Id && c.ToNozzleId == nzIn74.Id)
                           ?? connections.FirstOrDefault(c => c != null && c.ToId == po.Id
                                && !string.IsNullOrEmpty(c.ToPort) && c.ToPort == nzIn74.Name))
                        : connections.FirstOrDefault(c => c != null && c.ToId == po.Id);
                    SceneObject src74 = (cIn74 != null) ? objects.FirstOrDefault(x => x != null && x.Id == cIn74.FromId) : null;
                    if (src74 != null && src74.Composition != null && src74.Composition.Sum() > 1e-9)
                    {
                        double t74 = double.IsNaN(src74.Temperature) ? 20.0 : src74.Temperature;
                        double[] x74 = src74.Composition.ToArray();
                        double s74 = x74.Sum();
                        for (int i = 0; i < x74.Length; i++) x74[i] /= s74;
                        double p74 = !double.IsNaN(src74.Pressure) ? src74.Pressure
                            : (!double.IsNaN(src74.GasPressure) ? src74.GasPressure : 0.0);
                        double pAbs74 = Math.Max(0.001, p74) + 1.01325;
                        var fl74 = FlashEngine.FlashFor(x74, pAbs74, t74);
                        if (fl74 != null && !double.IsNaN(fl74.Beta)) suctionBeta74 = fl74.Beta;
                    }
                }
                // R34 (2.5, ревью): подобие ЧРП — dpMax = H0·n² (qMax = Q0·n уже есть)
                spec.Edges.Add(new NetworkEdgeSpec { ConnId = --negId, OwnerObjId = po.Id, ConnName = (po.Kind == ObjectKind.Compressor ? po.Name + " (компрессор)" : po.Name + " (насос)"), IndexA = keyIndex[sk], IndexB = keyIndex[dk], R = dutyEff110 > 0.001 ? 1e3 : 1e11, Diameter = 0.2, Za = 0, Zb = 0, IsPump = true, PumpMaxQ = Math.Max(1e-9, po.PumpMaxFlow * dutyEff110) / 3600.0, PumpMaxDpPa = po.PumpRunning ? Math.Max(0.0, po.PumpMaxDp) * dutyEff110 * dutyEff110 * 1e5 : 0.0, PumpCavPa = Math.Max(0.0, po.PumpCavPressureBar) * 1e5, PumpMinHeadPct = Math.Max(0.0, po.PumpMinHeadPct), PumpNpshtEnabled = po.PumpNpshtEnabled && npshtRho23 > 1.0, PumpNpshtBaseM = Math.Max(0.01, po.PumpNpshtBaseM), PumpNpshtCurveK = Math.Max(0.0, po.PumpNpshtCurveK), PumpNpshtRhoKgM3 = npshtRho23, PumpNpshtPsatPa = Math.Max(0.0, npshtPsatPa23), GasMachine = po.Kind == ObjectKind.Compressor, SuctionBeta = suctionBeta74 }); // v58.9.124 (В24): улитка остановленного насоса, 11.4 м3/ч при 10 бар
            }
            // v55.11 (реестр п.87): кламп газа по инвентарю подушки (обновляется и в Refresh)
            UpdateGasInvLimits(spec, objects, settings);
            return spec;
        }

        /// <summary>
        /// v42: длина трубопровода по ФАКТИЧЕСКОЙ трассе — сумма 3D-сегментов полилинии
        /// «штуцер А → отводы (X, Y, элевация) → штуцер Б» (замечание технолога п.2).
        /// Сортировка отводов: по Order, при равном — по расстоянию от начала.
        /// </summary>
        public static double PipePolylineLength(double x1, double y1, double z1, SceneConnection c, double x2, double y2, double z2)
        {
            double L = 0; double px = x1, py = y1, pz = z1;
            var bends = (c?.BendPoints ?? null);
            if (bends != null && bends.Count > 0)
            {
                // v43 (аудит 2.4): сортировка по расстоянию от начала трассы (физический порядок),
                // Order — только tie-breaker.
                var sorted = bends.OrderBy(b =>
                {
                    double dx = b.X - x1, dy = b.Y - y1, dz = b.Elevation - z1; return dx * dx + dy * dy + dz * dz;
                }).ThenBy(b => b.Order).ToList();
                foreach (var b in sorted)
                {
                    // v44 (диагноз): X/Y канвы — ПИКСЕЛЬНАЯ геометрия, не метры; в длину физической
                    // трубы горизонтальные сегменты не входят. Метрическая ось — ТОЛЬКО элевация (Z, м):
                    // отвод с элевацией 10 м удлиняет трассу на 10 м (вверх) + 10 м (вниз).
                    L += Math.Abs(b.Elevation - pz);
                    pz = b.Elevation;
                }
            }
            // v44: последний сегмент — тоже только по элевации
            L += Math.Abs(z2 - pz);
            return L;
        }

        /// <summary>v45: обёртка для Tuple-позиций штуцеров (как в BuildNetwork).</summary>
        public static double BendZetaTotal(Tuple<float, float, float> fPos, Tuple<float, float, float> tPos, SceneConnection c)
            => BendZetaTotal((double)fPos.Item1, (double)fPos.Item2, (double)fPos.Item3, (double)tPos.Item1, (double)tPos.Item2, (double)tPos.Item3, c);

        /// <summary>
        /// v45 (замечание технолога п.6): суммарное ζ отводов трассы по УГЛАМ поворота.
        /// Угол излома — в плоскости канвы (X,Y) между направлением до и после отвода
        /// (угол инвариантен к масштабу канвы); каждое изменение элевации вдоль трассы
        /// даёт вертикальное колено 90° (ζ≈0.985). Формула колена (Hoffmann, 1995):
        /// ζ = 0.9463·sin²(θ/2) + 2.047·sin⁴(θ/2): 0°→0.000, 45°→0.19, 90°→0.985,
        /// 135°→2.24, 180°→2.99.
        /// </summary>
        public static double BendZetaTotal(double fx, double fy, double fz, double tx, double ty, double tz, SceneConnection c)
        {
            if (c == null || c.BendPoints == null || c.BendPoints.Count == 0)
            {
                // v55.3 (реестр п.59): «колено» 90° — только при наклоне >= 45°; пологий подъём — плавный
                double dxy0 = Math.Sqrt((tx - fx) * (tx - fx) + (ty - fy) * (ty - fy));
                return (Math.Atan2(Math.Abs(tz - fz), Math.Max(1e-9, dxy0)) >= Math.PI / 4.0) ? 0.985 : 0.0;
            }
            var sorted = c.SortedBendPoints(null);
            var pts = new List<(double X, double Y, double Z)> { (fx, fy, fz) };
            foreach (var b in sorted) pts.Add((b.X, b.Y, b.Elevation));
            pts.Add((tx, ty, tz));
            double zeta = 0.0;
            for (int i = 1; i < pts.Count - 1; i++)
            {
                double dx1 = pts[i].X - pts[i - 1].X, dy1 = pts[i].Y - pts[i - 1].Y;
                double dx2 = pts[i + 1].X - pts[i].X, dy2 = pts[i + 1].Y - pts[i].Y;
                double n1 = Math.Sqrt(dx1 * dx1 + dy1 * dy1), n2 = Math.Sqrt(dx2 * dx2 + dy2 * dy2);
                double theta = 0.0;
                if (n1 > 1e-3 && n2 > 1e-3)
                {
                    double cosT = Math.Max(-1.0, Math.Min(1.0, (dx1 * dx2 + dy1 * dy2) / (n1 * n2)));
                    theta = Math.Acos(cosT);
                }
                zeta += HoffmanZeta(theta);
                // v55.3 (реестр п.59): вертикальное колено 90° — только при наклоне сегмента >= 45°;
                // раньше ЛЮБОЕ изменение элевации давало 2 колена 90° — на наклонных трубах ζ завышался
                double g1 = Math.Atan2(Math.Abs(pts[i].Z - pts[i - 1].Z), Math.Max(1e-9, n1));
                double g2 = Math.Atan2(Math.Abs(pts[i + 1].Z - pts[i].Z), Math.Max(1e-9, n2));
                if (g1 >= Math.PI / 4.0) zeta += 0.985; // колено на входе отвода
                if (g2 >= Math.PI / 4.0) zeta += 0.985; // и на выходе отвода
            }
            return zeta;
        }

        /// <summary>v45: ζ колена по углу поворота (Hoffmann, 1995).</summary>
        public static double HoffmanZeta(double thetaRad)
        {
            double s = Math.Sin(Math.Max(0.0, Math.Min(Math.PI, thetaRad)) / 2.0);
            return 0.9463 * s * s + 2.047 * s * s * s * s;
        }

        /// <summary>
        /// v45 (замечание технолога п.6): ζ обратного клапана по ТИПУ. Промышленные ОК,
        /// допущенные РТН к эксплуатации, имеют гидравлическое сопротивление из-за сложной
        /// формы внутреннего пространства; исключением исторически считается шаровый тип.
        /// </summary>
        public static double CheckValveZeta(string type)
        {
            switch ((type ?? "").Trim())
            {
                case "Поворотный": return 2.0;
                case "Тарельчатый": return 6.0;
                default: return 0.8; // «Шаровый» — минимальное ГС (согласовано с технологом)
            }
        }

        /// <summary>Состав топлива по умолчанию — чистый метан (ревью п.2.5).</summary>
        private static double[] DefaultFuelMole()
        {
            var n = new double[ComponentLibrary.MaxComponents];
            int idx = ComponentLibrary.Items.FindIndex(c => string.Equals((c.Name ?? "").Trim(), "Метан", StringComparison.OrdinalIgnoreCase));
            if (idx >= 0 && idx < n.Length) n[idx] = 1.0;
            else if (n.Length > 0) n[0] = 1.0;
            return n;
        }

        private static void AddNode(NetworkSpec spec, Dictionary<string, int> keyIndex, string key, int objId, int nozzleId, NozzleRole role)
        {
            if (keyIndex.ContainsKey(key)) return;
            keyIndex[key] = spec.Nodes.Count;
            spec.Nodes.Add(new NetworkNodeSpec { Key = key, ObjId = objId, NozzleId = nozzleId, Role = role });
        }

        public static HydraulicResult Solve(NetworkSpec spec, HydraulicSettings settings, List<SceneObject> objects, SimulationState state = null, NetworkDynState dyn = null)
        {
            // v65 (п.106, этап 3): dyn=null при живом состоянии — берём CachedDyn (живой слой)
            if (dyn == null && state != null) dyn = state.CachedDyn;

            var res = SolveCore(spec, settings, objects, state, null, null, dyn);

            if (state != null) state.Update(res);
            return res;
        }

        // v65 (п.106, этап 3): решатель работает на живом слое dyn: границы/R/IsClosed/Density/
        // клампы читаются из dyn; spec иммутабелен между пересборками. dyn == null — фолбэк
        // прямых вызовов (From(spec) — снимок сборки).
        public static HydraulicResult SolveCore(NetworkSpec spec, HydraulicSettings settings, List<SceneObject> objects, SimulationState state = null, double[] initPBar = null, double[] initQ = null, NetworkDynState dyn = null) // R57-7: public — точка входа ядра V1 (тонкая обёртка, нулевые правки логики)
        {
            if (settings == null) settings = new HydraulicSettings();
            if (dyn == null) dyn = NetworkDynState.From(spec);
            if (initPBar == null && state != null)
            {
                // v55.21 (реестр п.106, этап 2): засев InitialP/Q из state — не мутируя spec.
                initPBar = new double[spec.Nodes.Count];
                for (int i106 = 0; i106 < spec.Nodes.Count; i106++)
                {
                    initPBar[i106] = (!dyn.IsBoundary[i106] && state.Pressure.TryGetValue(spec.Nodes[i106].Key, out double p106)) ? p106 : double.NaN;
                }
                // R35-б (P0-4, этап 1): initP штюцера ёмкости — СВЕЖЕЕ давление подушки
                // (после последнего split: state.PhasePressure = obj.GasPressure) + гидростатический
                // столб до штюцера. Устраняет лаг state.Pressure на тик и старт «в равновесии»
                // (initP NaN → pMean — корень 25 красных разведки 22.11).
                if (settings.DynamicCapacity && settings.SimMode && objects != null)
                {
                    var byIdSeeding = new Dictionary<int, SceneObject>();
                    foreach (var oo106b in objects) if (oo106b != null && !byIdSeeding.ContainsKey(oo106b.Id)) byIdSeeding[oo106b.Id] = oo106b;
                    for (int i106b = 0; i106b < spec.Nodes.Count; i106b++)
                    {
                        var n106b = spec.Nodes[i106b];
                        if (n106b.ObjId <= 0 || !byIdSeeding.TryGetValue(n106b.ObjId, out var o106b) || o106b == null || !o106b.IsPhaseSeparator) continue;
                        if (n106b.IsVesselPad) { initPBar[i106b] = Math.Max(0.001, o106b.GasPressure); continue; } // v2.3-п1.2: слитой узел — подушка без столба (п. D) | v58.9.175-ОТКАТ: непрерывность «земли» по state.Pressure ломала канон D97b (независимый баланс 2.09% > 0.1%) — initP подушки остаётся свежим GasPressure (R35-б)
                        var nz106b = o106b.Nozzles?.FirstOrDefault(nn => nn != null && nn.Id == n106b.NozzleId);
                        if (nz106b == null) continue;
                        double z106b = nz106b.GetWorldPosition(o106b).Item3;
                        initPBar[i106b] = Math.Max(0.001, HydrostaticP(o106b, z106b)); // R35-б: P подушки (после split) + столб | v58.6.4: пол 0.001 (согласование с v58.6.1/2)
                    }
                    // R39-2 (Р-10): книга прайма сифона — state → dyn (живой слой решателя)
                    for (int i43s = 0; i43s < spec.Edges.Count && i43s < dyn.Unprimed.Length; i43s++)
                    {
                        var e43s = spec.Edges[i43s];
                        dyn.Unprimed[i43s] = state.PipeUnprimed.TryGetValue(e43s.ConnId, out var uv43s) && uv43s;
                    }
                }
                initQ = new double[spec.Edges.Count];
                for (int i106 = 0; i106 < spec.Edges.Count; i106++)
                {
                    var e106 = spec.Edges[i106];
                    initQ[i106] = state.Flow.TryGetValue(e106.ConnId, out double q106) ? q106 : double.NaN;
                }
            }

            // R38 (В.3): ребро-водослив — потенциал за тик. Кромка = верхний ПОДКЛЮЧЁННЫЙ штуцер
            // (max мировой отметки среди штюцеров с рёбрами); голова = стоячий избыток над кромкой
            // (OverflowHeadM — книга перелива прошлого тика). Закон:
            // q = C_d·(2/3)·√(2g)·b·s(h/δ)·h^1.5; b = π·D сосуда; s — танх-сатуратор R37; δ = 0.01 м.
            // Гейт приёмника (давит выше кромки — водослив закрыт) — в EdgeEval по знаковому dpNet.
            if (settings.DynamicCapacity && settings.SimMode && state != null && dyn != null)
            {
                for (int iw38 = 0; iw38 < spec.Edges.Count; iw38++) { dyn.WeirQPot[iw38] = 0.0; dyn.WeirSign[iw38] = 0; }
                var byIdW38 = new Dictionary<int, SceneObject>();
                foreach (var ooW38 in objects) if (ooW38 != null && !byIdW38.ContainsKey(ooW38.Id)) byIdW38[ooW38.Id] = ooW38;
                foreach (var kvW38 in byIdW38)
                {
                    var oW38 = kvW38.Value;
                    if (!oW38.IsPhaseSeparator) continue;
                    var zByNozW38 = new Dictionary<int, double>();
                    for (int iw38b = 0; iw38b < spec.Edges.Count; iw38b++)
                    {
                        var eW38 = spec.Edges[iw38b];
                        if (eW38.IsClosed) continue;
                        bool ownA38 = eW38.IndexA >= 0 && spec.Nodes[eW38.IndexA].ObjId == oW38.Id;
                        bool ownB38 = eW38.IndexB >= 0 && spec.Nodes[eW38.IndexB].ObjId == oW38.Id;
                        if (!ownA38 && !ownB38) continue;
                        if (ownA38 && ownB38) continue;
                        int nzId38 = ownA38 ? (spec.Nodes[eW38.IndexA].IsVesselPad ? eW38.NozzleIdA : spec.Nodes[eW38.IndexA].NozzleId) : (spec.Nodes[eW38.IndexB].IsVesselPad ? eW38.NozzleIdB : spec.Nodes[eW38.IndexB].NozzleId); // v2.3-п1.2
                        if (!zByNozW38.ContainsKey(nzId38))
                        {
                            var nz38 = oW38.Nozzles?.FirstOrDefault(nn => nn != null && nn.Id == nzId38);
                            zByNozW38[nzId38] = (nz38 != null) ? nz38.GetWorldPosition(oW38).Item3 : double.NegativeInfinity;
                        }
                    }
                    if (zByNozW38.Count == 0) continue;
                    double zTopW38 = zByNozW38.Values.Max();
                    if (double.IsNegativeInfinity(zTopW38)) continue;
                    // v58.9.36 (Д1): водослив — только у КРОМКИ КОРПУСА. Штуцер в стенке
                    // не кромка перелива: напор над ним уже в давлении узла, водосливный
                    // член списывал его второй раз (кромка pi*D против устья D_шт, в 94 раза).
                    double zRim36 = Nozzle.LevelWorldZ(oW38, 1.0);
                    double bodyH36 = Math.Max(1e-6, zRim36 - Nozzle.LevelWorldZ(oW38, 0.0));
                    if (zTopW38 < zRim36 - 0.05 * bodyH36) continue;
                    // BUDcad 2.3-60 Блок 2'.3: НЕЯВНЫЙ ВОДОСЛИВ ВНУТРИ ТИКА (backward Euler).
                    // Прежде: голова = (уровень − кромка) + КНИГА прошлого тика → водослив(t+1) —
                    // задержка в замкнутом контуре «книга→голова→приём» (усиление g≈1.15, замер 2'.2;
                    // A/B-заморозка 2'.1 пила исчезла) = автоколебание P_pad (пила ZDiag_pad).
                    // Теперь: избыток над кромкой уходит водосливом ТОГО ЖЕ ТИКА — одно скалярное
                    // уравнение V_жидк_new = V_жидк_old + (Q_in − Q_out)·dt − Q_w(h_new)·dt
                    // (SolveWeirHeadImplicit60). Состояние — ТЕКУЩИЙ объём жидкости (массы/ρ,
                    // геометрия уровня как пол при неопубликованных массах), словарь книги
                    // (OverflowHeadM/OverflowExcessV) — ДИАГНОСТИКА, входом потенциала НЕ является.
                    // Q_in/Q_out — потоки прошлого тика (state.Flow, жёсткие величины, дрейф ~0.1 %),
                    // рёбра водослива из баланса исключены (их жидкий сток = Q_w уравнения).
                    double bWeir38 = Math.PI * Math.Max(0.05, oW38.VesselDiameter);
                    double cw38 = 0.62 * (2.0 / 3.0) * Math.Sqrt(2.0 * Math.Max(1.0, settings.Gravity) * bWeir38);
                    double hExcW38;
                    if (oW38.VesselShape == VesselShape.Vertical)
                    {
                        double dtW38 = Math.Max(0.01, settings.TimeStepSeconds);
                        double vTot60 = Math.Max(1e-6, oW38.Volume);
                        double zBot60 = Nozzle.LevelWorldZ(oW38, 0.0);
                        double hBody60 = Math.Max(1e-6, zRim36 - zBot60);
                        // 2'.3-фикс: VolumeOverride может отличаться от π/4·D²·H (E15: V=10 при D=2, H=4.7) —
                        // поверхность и объём кромки считаются по ОБЪЁМНОМУ соответствию (V/H, frac·V),
                        // а не по сечению π/4·D² (иначе V_кромки > V и потенциал гаснет).
                        double aSurf60 = Math.Max(1e-6, vTot60 / hBody60);
                        double fracCrest60 = Math.Max(0.0, Math.Min(1.0, (zTopW38 - zBot60) / hBody60));
                        double vCrest60 = fracCrest60 * vTot60;
                        // состояние жидкости: геометрия уровня (пол при неопубликованных массах) против масс/ρ
                        double vGeom60 = Math.Max(0.0, Math.Min(1.0, oW38.LiquidLevel)) * vTot60;
                        double rhoLiq60 = HydraulicEngine.CalculateLiquidDensity(
                            (oW38.LiquidComposition != null && oW38.LiquidComposition.Count > 0) ? oW38.LiquidComposition.ToArray() : (oW38.Composition != null ? oW38.Composition.ToArray() : new double[] { 1.0 }), oW38.Temperature);
                        double rhoWat60 = (oW38.WaterComposition != null && oW38.WaterComposition.Count > 0 && oW38.WaterMass > 1e-9)
                            ? HydraulicEngine.CalculateLiquidDensity(oW38.WaterComposition.ToArray(), oW38.Temperature) : rhoLiq60;
                        double vMass60 = (rhoLiq60 > 1e-9 ? Math.Max(0.0, oW38.LiquidMass) / rhoLiq60 : 0.0)
                                       + (rhoWat60 > 1e-9 && oW38.WaterMass > 1e-9 ? oW38.WaterMass / rhoWat60 : 0.0);
                        double vLiqOld60 = Math.Max(vGeom60, vMass60);
                        // J = приток − отток прошлого тика (м³/с) по рёбрам БЕЗ водослива
                        double jNet60 = 0.0;
                        for (int iw38c = 0; iw38c < spec.Edges.Count; iw38c++)
                        {
                            var eJ38 = spec.Edges[iw38c];
                            if (eJ38.IsClosed) continue;
                            bool ownAJ38 = eJ38.IndexA >= 0 && spec.Nodes[eJ38.IndexA].ObjId == oW38.Id;
                            bool ownBJ38 = eJ38.IndexB >= 0 && spec.Nodes[eJ38.IndexB].ObjId == oW38.Id;
                            if (!ownAJ38 && !ownBJ38) continue;
                            if (ownAJ38 && ownBJ38) continue;
                            int nzIdJ38 = ownAJ38 ? (spec.Nodes[eJ38.IndexA].IsVesselPad ? eJ38.NozzleIdA : spec.Nodes[eJ38.IndexA].NozzleId) : (spec.Nodes[eJ38.IndexB].IsVesselPad ? eJ38.NozzleIdB : spec.Nodes[eJ38.IndexB].NozzleId);
                            if (zByNozW38.TryGetValue(nzIdJ38, out var zJ38) && Math.Abs(zJ38 - zTopW38) <= 1e-6) continue; // ребро водослива: его жидкий сток — Q_w уравнения
                            if (!state.Flow.TryGetValue(eJ38.ConnId, out var qJ38) || double.IsNaN(qJ38)) continue;
                            bool isInJ38 = (ownAJ38 && qJ38 < 0) || (ownBJ38 && qJ38 > 0); // Q>0: A→B; вход в ёмкость на B при Q>0 / на A при Q<0
                            if (isInJ38) jNet60 += Math.Abs(qJ38); else jNet60 -= Math.Abs(qJ38);
                        }
                        hExcW38 = SolveWeirHeadImplicit60(vLiqOld60, vCrest60, jNet60, aSurf60, cw38, dtW38);
                    }
                    else
                    {
                        // НЕ-вертикальные формы: неявное уравнение не выводилось (A_пов не постоянна) —
                        // прежняя явная голова (уровень − кромка + книга). Книга здесь остаётся входом.
                        double bookH38 = state.OverflowHeadM.TryGetValue(oW38.Id, out var hh38) ? hh38 : 0.0;
                        hExcW38 = Math.Max(0.0, Nozzle.LevelWorldZ(oW38, Math.Max(0.0, Math.Min(1.0, oW38.LiquidLevel))) - zTopW38) + bookH38;
                    }
                    if (hExcW38 <= 1e-6) continue;
                    if (hExcW38 > 0.5)
                    {
                        hExcW38 = 0.5;
                        SessionLog.Write($"ПЕРЕЛИВ: неявная голова «{oW38.Name}» выше кромки > 0.5 м — кламп потенциала водослива");
                    }
                    var topEdgesW38 = new List<int>();
                    for (int iw38b = 0; iw38b < spec.Edges.Count; iw38b++)
                    {
                        var eW38 = spec.Edges[iw38b];
                        if (eW38.IsClosed) continue;
                        bool ownA38 = eW38.IndexA >= 0 && spec.Nodes[eW38.IndexA].ObjId == oW38.Id;
                        bool ownB38 = eW38.IndexB >= 0 && spec.Nodes[eW38.IndexB].ObjId == oW38.Id;
                        if (!ownA38 && !ownB38) continue;
                        if (ownA38 && ownB38) continue;
                        int nzId38 = ownA38 ? (spec.Nodes[eW38.IndexA].IsVesselPad ? eW38.NozzleIdA : spec.Nodes[eW38.IndexA].NozzleId) : (spec.Nodes[eW38.IndexB].IsVesselPad ? eW38.NozzleIdB : spec.Nodes[eW38.IndexB].NozzleId); // v2.3-п1.2
                        if (Math.Abs(zByNozW38[nzId38] - zTopW38) <= 1e-6)
                        {
                            dyn.WeirSign[iw38b] = ownA38 ? +1 : -1;
                            topEdgesW38.Add(iw38b);
                        }
                    }
                    if (topEdgesW38.Count == 0) continue;
                    const double weirDelta38 = 0.01;
                    double qPot38 = cw38 * 0.5 * (1.0 + Math.Tanh(hExcW38 / weirDelta38)) * Math.Pow(hExcW38, 1.5); // 2'.3: hExcW38 — неявная голова того же тика
                    double qEachW38 = qPot38 / topEdgesW38.Count;
                    foreach (var ei38 in topEdgesW38) dyn.WeirQPot[ei38] = qEachW38;
                }
            }
            int N = spec.Nodes.Count;
            var res = new HydraulicResult();

            // R40-1 (D3): TEMP-DIAG — расчётные входы ёмкости узла (зеркало BuildNetwork, строки 1829–1839);
            // в начале SolveCore — каждый тик, включая кэш spec; Ccalc — из спеки (единственная истина BuildNetwork).
            // Сносится при чистке TEMP-DIAG (R40-2).
            for (int k40 = 0; k40 < spec.Nodes.Count; k40++)
            {
                var s40 = spec.Nodes[k40];
                if (s40.CapacityM3PerBar <= 0) continue;
                var o40 = objects.FirstOrDefault(x => x != null && x.Id == s40.ObjId);
                if (o40 == null) continue;
                if (o40.Kind != ObjectKind.Tank && o40.Kind != ObjectKind.Separator && o40.Kind != ObjectKind.Reactor && o40.Kind != ObjectKind.Column) continue;
                double vTot40 = Math.Max(0.0, o40.Volume);
                double vLiq40 = Math.Max(0.0, Math.Min(1.0, o40.LiquidLevel)) * vTot40;
                // v58.9.150 (D1/D10): V_gas — единый источник с податливостью (EOS), а не пол 1 %;
                // в liquid-limit — 0. Фолбэк — прежняя геометрическая формула (статика/первый тик).
                double vGas40 = (state != null && state.PadVGasM3.TryGetValue(o40.Id, out var vg40d) && state.PhaseSplitDone.Contains(o40.Id))
                    ? Math.Max(0.0, vg40d)
                    : Math.Max(0.01 * vTot40, vTot40 - vLiq40);
                double pGas40 = Math.Max(0.05, o40.GasPressure);
                int nNoz40 = Math.Max(1, o40.Nozzles != null ? o40.Nozzles.Count : 0);
                res.Warnings.Add($"CAPDISP: узел {s40.Key} Ccalc={s40.CapacityM3PerBar:0.######} vGas={vGas40:0.######} pGas={pGas40:0.######} vLiq={vLiq40:0.######} nNoz={nNoz40}");
            }
            var byIdG403 = objects.Where(o => o != null).GroupBy(o => o.Id).ToList(); // R40-3 (A6): толерантно к дублям Id — «первый выигрывает» (как BuildNetwork)
            foreach (var g403 in byIdG403) if (g403.Count() > 1) SessionLog.Write($"R40-3 (A6): дубль Id {g403.Key} в сцене — в byId взят первый объект");
            var byId = byIdG403.ToDictionary(k => k.Key, k => k.First());
            var keyIndex = spec.KeyIndex;

            for (int i = 0; i < N; i++)
            {
                var s = spec.Nodes[i];
                res.Nodes.Add(new HydraulicNode { Key = s.Key, ObjId = s.ObjId, NozzleId = s.NozzleId, Role = s.Role,
                    IsBoundary = dyn.IsBoundary[i], BoundaryP = dyn.BoundaryP[i], Temperature = dyn.Temperature[i],
                    MoleFractions = (dyn.MoleFractions != null && i < dyn.MoleFractions.Length) ? dyn.MoleFractions[i] : s.MoleFractions,
                    HeatLossKV = s.HeatLossKV, HxKF = s.HxKF, HxHotFixed = s.HxHotFixed, HxTauSeconds = s.HxTauSeconds, HxTInitC = s.HxTInitC, IsVesselPad = s.IsVesselPad });
            }
            // Индексы HydraulicNode совпадают с индексами spec.Nodes — это контракт, на который
            // опираются и словари, и adjacency ниже.

            for (int i65 = 0; i65 < spec.Edges.Count; i65++)
            {
                var e = spec.Edges[i65];
                var he = new HydraulicEdge { ConnId = e.ConnId, ConnName = e.ConnName, NodeAKey = spec.Nodes[e.IndexA].Key, NodeBKey = spec.Nodes[e.IndexB].Key,
                    // v58.8.9: Density в отчёте — та же ρ, что пошла в R (dyn),
                    // иначе рассинхрон маскирует петлю ρ(P)→R→Q.
                    R = dyn.R[i65], Diameter = e.Diameter, IsCheckValve = e.IsCheckValve, CheckValveType = e.CheckValveType, CheckValveReversed = e.CheckValveReversed, OwnerObjId = e.OwnerObjId, IsPump = e.IsPump, PumpRunningFlag = e.PumpMaxDpPa > 0, PhaseRhoSet53 = e.PhaseRhoSet53, IsClosed = dyn.IsClosed[i65], PipeVolume = e.PipeVolume, HeatLossCoeff = e.HeatLossCoeff, Density = (dyn != null && dyn.Density != null && dyn.Density[i65] > 0) ? dyn.Density[i65] : e.Density, DensityHyd = (dyn != null && dyn.DensityHyd != null && i65 < dyn.DensityHyd.Length && dyn.DensityHyd[i65] > 0) ? dyn.DensityHyd[i65] : e.DensityHyd, Za = e.Za, Zb = e.Zb, PsatPa = e.PsatPa, WeirQPotDiag = (dyn.WeirQPot != null && i65 < dyn.WeirQPot.Length) ? dyn.WeirQPot[i65] : 0.0, UnprimedDiag = (dyn.Unprimed != null && i65 < dyn.Unprimed.Length) ? dyn.Unprimed[i65] : false }; // w50: ρ ребра — единая с R/head; R39-2: Za/Zb/PsatPa для книги прайма; ПАКЕТ 65: HLC трубы
                he.IndexA = e.IndexA; he.IndexB = e.IndexB;
                he.NozzleIdA = e.NozzleIdA; he.NozzleIdB = e.NozzleIdB;
                if (e.CompositionSet53 && e.Composition53 != null) he.MoleFractions = (double[])e.Composition53.Clone(); // v58.9.166 (iii)
                he.ColA = (dyn.ColA != null && i65 < dyn.ColA.Length) ? dyn.ColA[i65] : e.ColA; he.ColB = (dyn.ColB != null && i65 < dyn.ColB.Length) ? dyn.ColB[i65] : e.ColB; // v2.3-п1.2
                if (dyn.WeirSign != null && i65 < dyn.WeirSign.Length) he.WeirSign = dyn.WeirSign[i65]; // R38 (В.3)
                if (he.R <= 1e-12) { he.R = 1e-9; res.Warnings.Add($"Связь «{he.ConnName}»: нулевое R -> 1e-9"); }
                res.Edges.Add(he);
            }

            // === Adjacency: индексы соседей без строкового поиска ===
            var adjacency = new List<List<int>>(N);
            for (int i = 0; i < N; i++) adjacency.Add(new List<int>());
            for (int ei = 0; ei < res.Edges.Count; ei++)
            {
                var e = res.Edges[ei];
                // Разрыв графа — только по ФАКТИЧЕСКИ закрытой арматуре (v21-B4). Порог «R > 1e8»
                // ошибочно рвал приоткрытые клапаны (вентиль ζ=5 при k=0.3, d=0.1) и открытую иглу
                // на тонких трубах (d=0.05): R = 8·ζ·ρ/(π²·d⁴) зависит от диаметра.
                if (e.IsClosed) continue;
                if (e.IndexA >= 0) adjacency[e.IndexA].Add(ei);
                if (e.IndexB >= 0) adjacency[e.IndexB].Add(ei);
            }

            // === Компоненты связности: BFS по индексам (было: O(N·E) со строками) ===
            var component = new int[N];
            for (int i = 0; i < N; i++) component[i] = -1;
            int compCount = 0;

            for (int i = 0; i < N; i++)
            {
                if (component[i] >= 0) continue;
                var stack = new Stack<int>(); stack.Push(i); component[i] = compCount;
                while (stack.Count > 0)
                {
                    int u = stack.Pop();
                    foreach (var ei in adjacency[u])
                    {
                        var e = res.Edges[ei];
                        int v = e.IndexA == u ? e.IndexB : e.IndexA;
                        if (v >= 0 && component[v] < 0) { component[v] = compCount; stack.Push(v); }
                    }
                }
                compCount++;
            }

            var boundaryCount = new int[compCount];
            for (int i = 0; i < N; i++) if (spec.Nodes[i].IsBoundary) boundaryCount[component[i]]++;

            for (int i = 0; i < N; i++)
            {
                var hn = res.Nodes[i];
                int comp = component[i];
                if (boundaryCount[comp] == 0)
                {
                    hn.Isolated = true;
                    if (hn.IsBoundary) hn.Pressure = hn.BoundaryP;
                    else
                    {
                        var obj = byId.ContainsKey(hn.ObjId) ? byId[hn.ObjId] : null;
                        if (obj != null && (obj.Kind == ObjectKind.Tank || obj.Kind == ObjectKind.Separator || obj.Kind == ObjectKind.Reactor || obj.Kind == ObjectKind.Column))
                        {
                            double[] liquidComp = obj.LiquidComposition.ToArray();
                            double rhoL = HydraulicEngine.CalculateLiquidDensity(liquidComp, hn.Temperature);
                            // v46 (ревью B7): гидростатика ПО ВЫСОТЕ ШТЮЦЕРА: нижний штуцер имеет
                            // большее давление, чем верхний, на ρgΔh (раньше одна P на все штуцеры).
                            double zNz = 0.0;
                            var nzObj = obj.Nozzles?.FirstOrDefault(nz => nz != null && nz.Id == hn.NozzleId);
                            if (nzObj != null) zNz = nzObj.GetWorldPosition(obj).Item3;
                            double hSub = Math.Max(0.0, Nozzle.LevelWorldZ(obj, obj.LiquidLevel) - zNz); // v53 (B3): единая геометрия уровня/штюцера
                            hn.Pressure = hn.IsVesselPad ? obj.GasPressure : obj.GasPressure + rhoL * 9.81 * hSub / 1e5; // v2.3-п1.2: слитой изолированный — подушка без столба (Q4)
                        }
                        else
                        {
                            // ПРАВКА 90 (П6а, решение владельца): изолированный ТО — не константа 1.0,
                            // а защемлённое давление своей стороны из накопителя (последний «живой» тик);
                            // если валидного значения по стороне не было никогда (NaN) — прежнее 1.0.
                            bool trapped6a = false;
                            if (obj != null && obj.Kind == ObjectKind.HeatExchanger && state != null
                                && state.HxTrappedP.TryGetValue(obj.Id, out var tp6a) && tp6a != null && tp6a.Length == 2)
                            {
                                double pTrap6a = (hn.Role == NozzleRole.HxColdIn || hn.Role == NozzleRole.HxColdOut) ? tp6a[1] : tp6a[0];
                                if (!double.IsNaN(pTrap6a)) { hn.Pressure = pTrap6a; trapped6a = true; }
                            }
                            if (!trapped6a) { hn.Pressure = 1.0; hn.PressureFallback = true; } // v58.9.148: подстановка, не расчёт
                        }
                    }
                }
            }

            // v35/v36 (ревью 1.2 + доработка): диагностика замкнутых контуров без граничных узлов.
            // Сообщение только для фрагментов С РЁБРАМИ: одиночный объект без связей —
            // тривиальный случай, замусоривать лог им не нужно (ревью 7).
            for (int ci = 0; ci < compCount; ci++)
            {
                if (boundaryCount[ci] != 0) continue;
                int nNodesC = 0, nEdgesC = 0;
                for (int i2 = 0; i2 < N; i2++) if (component[i2] == ci) nNodesC++;
                for (int ei2 = 0; ei2 < res.Edges.Count; ei2++)
                {
                    var e2 = res.Edges[ei2];
                    if ((e2.IndexA >= 0 && component[e2.IndexA] == ci) || (e2.IndexB >= 0 && component[e2.IndexB] == ci)) nEdgesC++;
                }
                if (nEdgesC > 0)
                    res.Warnings.Add($"Фрагмент сети {ci + 1} (узлов {nNodesC}, рёбер {nEdgesC}): нет граничных узлов (замкнутый контур) — давления заданы эвристически, расчёт для него пропущен.");
            }

            // v36 (ревью 10): топливная линия подключена, но состав топлива у источника не задан —
            // печь «не горит» молча; теперь предупреждение видно.
            foreach (var hnF in res.Nodes)
                if (hnF.Role == NozzleRole.FurnaceFuel && !hnF.IsBoundary && hnF.MoleFractions == null)
                {
                    var fObj = byId.TryGetValue(hnF.ObjId, out var fo) ? fo : null;
                    res.Warnings.Add($"Печь «{(fObj != null ? fObj.Name : hnF.ObjId.ToString())}»: топливная линия подключена, но состав топлива у источника не задан — печь не горит.");
                }

            var solveSw = System.Diagnostics.Stopwatch.StartNew(); // v45: время решения для Log_miss
            int totalIters = 0;
            bool allConverged = true;
            bool clampLimited = false; var clampedIdx = new HashSet<int>(); var clampSb = new System.Text.StringBuilder(); // v58.1 (СП-А Д-Е-1): объявления на уровне метода (область видимости исправлена ассистентом: у ZAI объявление было внутри цикла компонент — не компилировалось)
            for (int comp = 0; comp < compCount; comp++)
            {
                if (boundaryCount[comp] < 1) continue;
                var nodeIdx = new List<int>(); for (int i = 0; i < N; i++) if (component[i] == comp) nodeIdx.Add(i);
                var edgeIdx = new List<int>(); for (int ei = 0; ei < res.Edges.Count; ei++)
                {
                    var e = res.Edges[ei];
                    if (e.IndexA >= 0 && component[e.IndexA] == comp) edgeIdx.Add(ei);
                    else if (e.IndexB >= 0 && component[e.IndexB] == comp) edgeIdx.Add(ei);
                }

                if (edgeIdx.Count == 0) continue;

                // Обработка тупиковых ветвей (закрытая арматура)
                bool hasSource = false;
                // ПРАВКА 90 (П6б, решение владельца): компонент с ЁМКОСТНЫМ узлом — не «тупик без
                // накопления»: C·dP/dt наполняет его постепенно (сцена наполнения ТО через закрытый
                // кран). Статическое выравнивание на границу убивало инерцию — такие компоненты
                // отдаются решателю (как ёмкости v21-B5). Тупики БЕЗ ёмкости (П5а/б) не затронуты:
                // они по-прежнему принимают потенциал источника (эксперимент exp1: SpA/V51 идентичны
                // с этим гейтом и без него — красные не отсюда).
                foreach (var niCs90 in nodeIdx)
                    if (spec.Nodes[niCs90].CapacityM3PerBar > 0) { hasSource = true; break; }
                foreach (var ei in edgeIdx)
                {
                    var he = res.Edges[ei];
                    if (he.IsPump) hasSource = true;
                    if (he.OwnerObjId > 0 && byId.TryGetValue(he.OwnerObjId, out var owner))
                    {
                        // Источники давления (v21-B5): ёмкость тоже источник — её GasPressure должен
                        // выдавливать поток в границу, а не затираться давлением границы «застоем».
                        if (owner.IsPhaseSeparator || owner.Kind == ObjectKind.Reactor || owner.Kind == ObjectKind.Tank) hasSource = true;
                    }
                }

                if (boundaryCount[comp] == 1 && !hasSource)
                {
                    double pB = 0;
                    foreach (var k in nodeIdx) if (spec.Nodes[k].IsBoundary) pB = spec.Nodes[k].BoundaryP;
                    foreach (var ni in nodeIdx)
                    {
                        res.Nodes[ni].Pressure = pB;
                        res.Nodes[ni].Imbalance = 0;
                    }
                    foreach (var ei in edgeIdx)
                    {
                        GgaSolver.TempD97bTrace.Push("stagnation: comp edge=" + res.Edges[ei].ConnName + " pB=" + pB.ToString("0.####")); // TEMP-DIAG D97b
                        res.Edges[ei].Q = 0;
                        res.Edges[ei].Dp = 0;
                        res.Edges[ei].Mode = "застой";
                    }
                    continue;
                }

                int iters = 0; double resid = 0; var diag = new List<string>();
                var outN = new Dictionary<int, HydraulicNode>(); foreach (var k in nodeIdx) outN[k] = res.Nodes[k];
                var outE = new Dictionary<int, HydraulicEdge>(); foreach (var ei in edgeIdx) outE[res.Edges[ei].ConnId] = res.Edges[ei];

                // ВЫЗОВ GGA РЕШАТЕЛЯ
                bool ok = GgaSolver.Solve(nodeIdx, edgeIdx, spec.Nodes, spec.Edges, settings, outN, outE, diag, ref iters, ref resid, initPBar, initQ, dyn); // v65 (п.106, этап 3): решатель на живом слое dyn
                foreach (var eiT in edgeIdx) GgaSolver.TempD97bTrace.Push(string.Format("postsolve: {0} id={3} Q={1:0.######E+00} mode={2}", res.Edges[eiT].ConnName, res.Edges[eiT].Q, res.Edges[eiT].Mode ?? "", res.Edges[eiT].ConnId)); // TEMP-DIAG D97b
                // w48 (А3, разбор Димы 19.11): сан-чек узловых P — «сепаратор 13083 бар, дренаж
                // 39234 бар» из вырожденного старта не должен жить в сети и выносках
                foreach (var niW48 in nodeIdx)
                {
                    var nW48 = outN[niW48];
                    if (!double.IsNaN(nW48.Pressure) && nW48.Pressure > 300.0)
                    {
                        res.Warnings.Add("P клампирован (сан-чек w48): узел#" + niW48 + ": " + nW48.Pressure.ToString("0.#") + " бар -> 300 бар");
                        nW48.Pressure = 300.0;
                    }
                    else if (double.IsNaN(nW48.Pressure))
                    {
                        res.Warnings.Add("P=NaN (сан-чек w48): узел#" + niW48);
                        nW48.Pressure = 1.0; nW48.PressureFallback = true; // v58.9.148: подстановка, не расчёт
                    }
                    // R57-5 (ТЗ-Блок 2, физика/ядро — «дренаж при закрытом верхе»): отрицательное
                    // абсолютное давление физически невозможно (вакуумный карман ограничен нулём).
                    // Раньше узлы дренажа при закрытом верхе уходили в P = −X бар (53 события
                    // «недопустимое давление» в журнале): механизм кавразрыва работал, но не был
                    // ограничен физикой вакуума. Вариант ТЗ «зажимать на нуле с регистрацией
                    // события»: P зажимается на 0, событие пишется в журнал (не подавляется).
                    else if (nW48.Pressure < 0.0)
                    {
                        res.Warnings.Add("Вакуумный карман (сан-чек R57-5): узел#" + niW48 + ": P = " + nW48.Pressure.ToString("0.####") + " бар -> 0 бар — дренаж при закрытом верхе, снижение давления ограничено физикой вакуума");
                        nW48.Pressure = 0.0;
                    }
                    // v58.3.3 (К1, Д-Е-5а — вторая линия): сан-чек ШАГА P ёмкостного узла за тик.
                    // Первая линия — кламп члена capG·(P−P0) в GgaSolver (CapTerm71; в v58.3.2 член
                    // терял множитель capG — размерностный дефект, v58.3.3 восстановил); страховка
                    // на записи результата: узел-штюцер с ёмкостью не может уйти от «земли» прошлого
                    // тика (initP) дальше физического предела ΔP_макс = (Σ|Q_границ/рёбер|·dt/C)·1e5
                    // + 5 бар. Оставлено как вторая линия обороны: если решатель всё же разогнал P
                    // (вырожденный старт), рэтчет capP0 следующего тика обрезается здесь. Событие
                    // видимо в Warnings (не глотается) — источник развала диагностируется по журналу.
                    else if (nW48.Pressure > 0.0 && spec.Nodes[niW48].CapacityM3PerBar > 0 && initPBar != null
                             && niW48 < initPBar.Length && !double.IsNaN(initPBar[niW48]))
                    {
                        double p0W48 = initPBar[niW48] * 1e5;
                        // физический предел шага: квант клампа решателя (5 бар) + 10 % от P0
                        double stepMaxW48 = 5.0e5 + 0.1 * Math.Abs(p0W48);
                        if (Math.Abs(nW48.Pressure * 1e5 - p0W48) > stepMaxW48)
                        {
                            double pClW48 = p0W48 + Math.Sign(nW48.Pressure * 1e5 - p0W48) * stepMaxW48;
                            res.Warnings.Add("ШАГ P ЁМКОСТИ клампирован (сан-чек v58.3.3): узел#" + niW48 + " (" + spec.Nodes[niW48].Key + "): P = " + nW48.Pressure.ToString("0.##") + " бар -> " + (pClW48 / 1e5).ToString("0.##") + " бар — шаг за тик выше физического предела (Д-Е-5а)");
                            nW48.Pressure = pClW48 / 1e5;
                        }
                    }
                }

                totalIters = Math.Max(totalIters, iters); res.ScaledResidual = Math.Max(res.ScaledResidual, resid);
                foreach (var d in diag) res.Warnings.Add(d); if (!ok) allConverged = false;

                // w20 (f10): анти-разнос — кламп расхода в физический диапазон после решения
                // компоненты. e.Q хранится в м3/с; порог — settings.QClampM3h (м3/ч).
                double qClampM3s = Math.Max(0.01, settings.QClampM3h) / 3600.0;
                foreach (var ei in edgeIdx)
                {
                    var eC = res.Edges[ei];
                    if (eC.Q > qClampM3s || eC.Q < -qClampM3s)
                    {
                        double qOld = eC.Q;
                        eC.Q = eC.Q > 0 ? qClampM3s : -qClampM3s;
                        clampLimited = true; clampedIdx.Add(ei);
                        eC.Dp = Math.Sign(eC.Q) * eC.R * eC.Q * eC.Q / 1e5; // v58.1 (СП-А Д-Е-1.2): пара (Q,ΔP) одного решения
                        clampSb.Append(eC.ConnName).Append(": ").Append((qOld * 3600.0).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)).Append("->").Append((eC.Q * 3600.0).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)).Append(" м3/ч; ");
                    }
                }
            }
            if (clampLimited)
            {
                allConverged = false; // v58.1 (СП-А Д-Е-1.1)
                res.Warnings.Add("Q клампирован (анти-разнос): " + clampSb);
                SessionLog.Write("КЛАМП-СВОДКА: " + clampSb + "причина: нефизичный расход (граничный сток ёмкости / перепад), СП-А Д-Е-1.3");
            }

            solveSw.Stop();
            res.SolveMs = solveSw.Elapsed.TotalMilliseconds; // v45
            res.Iterations = totalIters;
            res.Converged = allConverged;
            res.NodeBalanceOk = allConverged; // v84 (В2): узловая сходимость — отдельный флаг
            res.StateEquilibrium = true;      // статика: критерий равновесия не применим

            double maxImb = 0;
            bool anySolvable = false;
            for (int u = 0; u < N; u++)
            {
                var hn = res.Nodes[u]; if (hn.Isolated || hn.IsBoundary) continue;
                anySolvable = true; double inflow = 0, outflow = 0;
                foreach (var ei in adjacency[u]) { var e = res.Edges[ei]; double qh = e.Q * 3600.0; if (e.NodeBKey == hn.Key) inflow += qh; else if (e.NodeAKey == hn.Key) outflow += qh; }
                hn.Imbalance = inflow - outflow; maxImb = Math.Max(maxImb, Math.Abs(hn.Imbalance));
            }
            res.MaxImbalance = anySolvable ? maxImb : 0;
            // v84 (В2): относительный дисбаланс — |imb|/max(inflow,outflow) на узле, максимум по сети.
            // Пара к абсолютному MaxImbalance (м³/ч): замечание владельца о семантике 1e-3 закрыто обоими числами.
            double maxImbRel = 0;
            for (int u = 0; u < N; u++)
            {
                var hn = res.Nodes[u]; if (hn.Isolated || hn.IsBoundary) continue;
                double inflowRel = 0, outflowRel = 0;
                foreach (var ei in adjacency[u]) { var e = res.Edges[ei]; double qh = e.Q * 3600.0; if (e.NodeBKey == hn.Key) inflowRel += qh; else if (e.NodeAKey == hn.Key) outflowRel += qh; }
                // v58.3 (СП-А Д-Е-6, TASK_27 К-2/К-4): CapSinkM3h — ёмкостный член узла-штюцера —
                // вычитается из рёберного дисбаланса (поток в ёмкость и есть «выход» tank-узла);
                // знаменатель — из МОДУЛЕЙ с полом 1.0: при обратном токе (Q<0 на B-стороне) прежний
                // знаменатель max(max(in,out),1e-9) проваливался в пол 1e-9 → 3,8·10¹² (TASK_27 К-4).
                maxImbRel = Math.Max(maxImbRel, Math.Abs(inflowRel - outflowRel - hn.CapSinkM3h) / Math.Max(Math.Max(Math.Abs(inflowRel), Math.Abs(outflowRel)), 1.0));
            }
            res.MaxImbalanceRel = anySolvable ? maxImbRel : 0;
            if (!settings.SimMode) // v58.1 (СП-А Д-Е-2б)
            {
                foreach (var oCap in objects ?? new List<SceneObject>())
                {
                    if (oCap == null || !oCap.IsPhaseSeparator) continue;
                    double sumQ = 0; bool has = false;
                    for (int u = 0; u < N; u++) { var hn = res.Nodes[u]; if (hn.ObjId != oCap.Id) continue; has = true;
                        foreach (var ei in adjacency[u]) { var e = res.Edges[ei]; double qh = e.Q*3600.0; if (e.NodeBKey == hn.Key) sumQ += qh; else if (e.NodeAKey == hn.Key) sumQ -= qh; } }
                    if (has && Math.Abs(sumQ) > 1.0) { allConverged = false; res.Converged = false; res.Warnings.Add("БАЛАНС ЁМКОСТИ (статика): «" + oCap.Name + "» ΣQ=" + sumQ.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " м3/ч ≠ 0 (СП-А Д-Е-2)"); }
                }
            }
            // R57-3 (ТЗ-Блок 2.3): ФИЗИЧЕСКИЙ дисбаланс материального баланса с ёмкостным членом:
            // ImbalanceRel = |Σвход − Σвыход − dV/dt| / max(1, Σ|q|). Рёберная метрика выше не видит
            // сток в ёмкости (C·dP/dt «поглощает» невязку: imb≈0 при ненулевом накоплении — дефект
            // из PSR R39-2: imb=0 при resid=1.2). ВАЖНО: ёмкость в сети — СОВОКУПНОСТЬ узлов-штюцеров
            // (ёмкостный член разделён между ними, R35-б), переток между штуцерами идёт через сосуд
            // и в сети невидим — поэтому метрика агрегируется ПО ОБЪЕКТУ: |Σ(in−out) − ΣcapSink|.
            // Узлы без ёмкостного члена считаются индивидуально. При честном решении тождество
            // Σрёбра = C·dP/dt выполнено и метрика ≈ 0; невязка вскрывает рассогласование сети
            // и ёмкостной модели (сеть↔ёмкость).
            {
                double maxImbPhys = 0, maxImbRelPhys = 0;
                // (1) объекты с живым ёмкостным членом (хотя бы один узел-штюцер с C·dP/dt ≠ 0)
                var capObjs57 = new HashSet<int>();
                for (int u = 0; u < N; u++)
                {
                    var hnC = res.Nodes[u];
                    if (!hnC.Isolated && !hnC.IsBoundary && Math.Abs(hnC.CapSinkM3h) > 1e-12) capObjs57.Add(hnC.ObjId);
                }
                // (2) накопители по объектам + индивидуальный расчёт прочих узлов
                var netIn57 = new Dictionary<int, double>(); var cap57 = new Dictionary<int, double>(); var qsum57 = new Dictionary<int, double>();
                for (int u = 0; u < N; u++)
                {
                    var hn = res.Nodes[u]; if (hn.Isolated || hn.IsBoundary) continue;
                    // v58.8.4: для невязки знак расхода СОХРАНЯЕТСЯ (реверс на стороне A — это вход);
                    // модули нужны только для нормы (знаменателя). Прежний Math.Abs по топологии
                    // переворачивал направление при Q<0 и давал ложную невязку (ImbRelPhys=0.717).
                    double inP = 0, outP = 0, inA = 0, outA = 0;
                    foreach (var ei in adjacency[u]) { var e = res.Edges[ei]; double qh = e.Q * 3600.0;
                        if (e.NodeBKey == hn.Key) { inP += qh; inA += Math.Abs(qh); }
                        else if (e.NodeAKey == hn.Key) { outP += qh; outA += Math.Abs(qh); } }
                    if (capObjs57.Contains(hn.ObjId))
                    {
                        netIn57.TryGetValue(hn.ObjId, out double ni); netIn57[hn.ObjId] = ni + (inP - outP);
                        cap57.TryGetValue(hn.ObjId, out double cs); cap57[hn.ObjId] = cs + hn.CapSinkM3h;
                        qsum57.TryGetValue(hn.ObjId, out double qs); qsum57[hn.ObjId] = qs + inA + outA + Math.Abs(hn.CapSinkM3h);
                    }
                    else
                    {
                        double imbPhys57 = (inP - outP) - hn.CapSinkM3h; // CapSink=0 для узлов без ёмкости
                        maxImbPhys = Math.Max(maxImbPhys, Math.Abs(imbPhys57));
                        maxImbRelPhys = Math.Max(maxImbRelPhys, Math.Abs(imbPhys57) / Math.Max(1.0, inA + outA));
                    }
                }
                foreach (var kv in netIn57)
                {
                    double imbPhysObj = kv.Value - cap57[kv.Key]; // |Σвход − Σвыход − dV/dt| объекта
                    maxImbPhys = Math.Max(maxImbPhys, Math.Abs(imbPhysObj));
                    maxImbRelPhys = Math.Max(maxImbRelPhys, Math.Abs(imbPhysObj) / Math.Max(1.0, qsum57[kv.Key]));
                }
                res.MaxImbalancePhys = anySolvable ? maxImbPhys : 0;
                res.MaxImbalanceRelPhys = anySolvable ? maxImbRelPhys : 0;
            }
            // w12 (f1, К2 коллегии): ГИБРИДНЫЙ критерий узлового баланса — |imb| узла ≤
            // max(absTol, relTol·max(inflow,outflow), Qfloor). Убирает ложное «НЕ СОШЛОСЬ»
            // в численной мёртвой зоне застоя (лог Димы 17.11: фактический дисбаланс 0, а
            // ε решателя 1.18e-6 при допуске 1e-6 — тик-чередование статусов). relTol=1e-4,
            // absTol=1e-3 м³/ч, Qfloor=0.01 м³/ч — целевые числа на добро владельца.
            {
                bool perNodeOk = true;
                for (int u = 0; u < N; u++)
                {
                    var hn = res.Nodes[u]; if (hn.Isolated || hn.IsBoundary) continue;
                    double inf2 = 0, out2 = 0;
                    foreach (var ei in adjacency[u]) { var e2 = res.Edges[ei]; double qh = e2.Q * 3600.0; if (e2.NodeBKey == hn.Key) inf2 += qh; else if (e2.NodeAKey == hn.Key) out2 += qh; }
                    double tol2 = Math.Max(1e-3, Math.Max(1e-4 * Math.Max(inf2, out2), 0.01));
                    if (Math.Abs(inf2 - out2) > tol2) perNodeOk = false;
                }
                res.NodeBalanceOk = allConverged || perNodeOk;
                // К2: MaxImbalanceRel учитывается в вердикте — фактический баланс в допуске,
                // даже если решатель не дожал ε (мёртвая зона застоя) — сходимость признаётся.
                if (perNodeOk && !allConverged && !clampLimited) res.Converged = true; // v58.1 (СП-А Д-Е-1)
            }
            // v85 (КП2.1-В8): честная пометка достоверности Psat + гейт-провалы констант в Warnings.
            res.PsatConfidenceNote = PsatConfidenceNote(objects);
            foreach (var gv in ComponentLibrary.PsatGateViolations)
                if (!res.Warnings.Contains(gv)) res.Warnings.Add(gv);

            // v58.3.2 (В1): индексный цикл вместо foreach+IndexOf — IndexOf по List<HydraulicEdge>
            // на каждой итерации делал блок O(E²) на больших сетях (квадратичная деградация тика).
            // Индекс ei здесь — тот же индекс res.Edges, что лежит в clampedIdx (HashSet, O(1)).
            for (int eiV1 = 0; eiV1 < res.Edges.Count; eiV1++)
            {
                var e = res.Edges[eiV1];
                var a = (e.IndexA >= 0) ? res.Nodes[e.IndexA] : res.FindNode(e.NodeAKey);
                var b = (e.IndexB >= 0) ? res.Nodes[e.IndexB] : res.FindNode(e.NodeBKey);
                if (!clampedIdx.Contains(eiV1)) { if (a != null && b != null && !double.IsNaN(a.Pressure) && !double.IsNaN(b.Pressure)) e.Dp = a.Pressure - b.Pressure; } // v58.1 (СП-А Д-Е-1.2)
                double v = Math.Abs(e.Q) * 4.0 / (Math.PI * Math.Pow(Math.Max(1e-9, e.Diameter), 2));
                if (v > settings.MaxPipeVelocityMs) { clampLimited = true; allConverged = false; res.Warnings.Add("СКОРОСТЬ ВНЕ ДИАПАЗОНА: " + e.ConnName + " v=" + v.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " м/с"); } // v58.1 (СП-А Д-Е-3.2)
                e.Mode = Math.Abs(e.Q) < 1e-9 ? "застой" : (v < 0.03 ? "ламинарный" : "турбулентный") + " (Re не проверяется)"; // v58.1 (СП-А Д-Е-3.3)
            }

            // ─── v2.3-w18: пост-обработка 127 ч.2б + п.124 (до Propagate, чтобы выноски видели клампы) ───
            try
            {
                foreach (var fo in byId.Values.Where(x => x != null && x.Kind == ObjectKind.Furnace))
                {
                    var fuelNode18 = res.Nodes.FirstOrDefault(n => n.ObjId == fo.Id && n.Role == NozzleRole.FurnaceFuel);
                    var airNode18 = res.Nodes.FirstOrDefault(n => n.ObjId == fo.Id && n.Role == NozzleRole.FurnaceAir);
                    if (fuelNode18 == null || airNode18 == null) continue;
                    double qFuel18 = res.Edges.Where(e => e.NodeBKey == fuelNode18.Key).Sum(e => Math.Max(0.0, e.Q)); // м³/с
                    if (qFuel18 <= 1e-12) continue;
                    var moleF18 = fuelNode18.MoleFractions;
                    if (moleF18 == null) continue;
                    double o2F18 = FurnaceEngine.O2MolPerMol(moleF18);
                    double airPerFuel18 = (1.0 / 0.21) * o2F18; // моль возд./моль топлива (объёмные доли те же)
                    double lambda18 = FurnaceEngine.AIR_EXCESS_LAMBDA;
                    double qAirMax18 = qFuel18 * airPerFuel18 * lambda18;
                    var airEdges18 = res.Edges.Where(e => e.NodeBKey == airNode18.Key).ToList();
                    double qAirNow18 = airEdges18.Sum(e => Math.Max(0.0, e.Q));
                    if (qAirNow18 > qAirMax18 * 1.0001 && qAirNow18 > 1e-12)
                    {
                        double scale18 = qAirMax18 / qAirNow18;
                        foreach (var ae in airEdges18) if (ae.Q > 0) ae.Q *= scale18;
                        res.Warnings.Add($"Печь «{fo.Name}»: расход воздуха ограничен потребностью сгорания (λ={lambda18:0.##}): было {qAirNow18 * 3600:0.#} м³/ч, стало {qAirMax18 * 3600:0.#} м³/ч (стехиометрия состава топлива).");
                    }
                }
            }
            catch (Exception exA18) { res.Warnings.Add("Кламп воздуха печи: " + exA18.Message); }

            try
            {
                // п.124 (демпфер): при застое насосного ребра (|Q|≈0) всас «отсасывает» невязку
                // (у Димы P вх = 1,05 при источнике 1,0 — обратный ток через ребро насоса R=1e3).
                // Выравнивание: если ВСЕ внешние рёбра узла всаса застойные и среди соседей есть
                // граница — P всаса := макс давление граничных соседей (статическое выравнивание).
                foreach (var pe18 in res.Edges.Where(e => e.IsPump && Math.Abs(e.Q) < 1e-9))
                {
                    var su18 = res.FindNode(pe18.NodeAKey);
                    // v58.9.140: отсечённый узел демпфер не трогает — иначе он
                    // тянет потенциал границы через ЗАКРЫТЫЙ кран в изолированный
                    // участок и убивает напор закрытой точки (замер: ΔP=−2 бар).
                    if (su18 == null || su18.IsBoundary || su18.Isolated) continue;
                    bool hasLive = false; double pMax18 = double.NaN;
                    foreach (var se18 in res.Edges)
                    {
                        // v58.9.140: закрытая арматура — не гидравлическая связь.
                        if (ReferenceEquals(se18, pe18) || se18.IsPump || se18.IsClosed) continue;
                        string otherK18 = se18.NodeAKey == su18.Key ? se18.NodeBKey : (se18.NodeBKey == su18.Key ? se18.NodeAKey : null);
                        if (otherK18 == null) continue;
                        if (Math.Abs(se18.Q) >= 1e-9) { hasLive = true; break; }
                        var other18 = res.FindNode(otherK18);
                        if (other18 != null && other18.IsBoundary)
                            pMax18 = double.IsNaN(pMax18) ? other18.Pressure : Math.Max(pMax18, other18.Pressure);
                    }
                    if (!hasLive && !double.IsNaN(pMax18)) su18.Pressure = pMax18;
                }
                // v58.9.140 (замер теста PumpShutoffHead): работающий насос в полностью
                // отсечённом участке держит НАПОР ЗАКРЫТОЙ ТОЧКИ. При Q=0 характеристика
                // даёт H = H0·duty² — он уже лежит в спеке ребра (PumpMaxDpPa), пересчёт
                // не нужен. Без этого прохода оба узла получали одну константу и ΔP=0,
                // а демпфер п.124 дополнительно тянул всас на потенциал источника.
                // Напор берём ИЗ СПЕКИ, поэтому ЧРП и остановленный насос учтены сами:
                // у остановленного PumpMaxDpPa = 0 → напор ноль.
                for (int eiSh140 = 0; eiSh140 < spec.Edges.Count; eiSh140++)
                {
                    var seSh140 = spec.Edges[eiSh140];
                    if (!seSh140.IsPump || seSh140.PumpMaxDpPa <= 0.0) continue;
                    if (seSh140.IndexA < 0 || seSh140.IndexB < 0) continue;
                    if (seSh140.IndexA >= res.Nodes.Count || seSh140.IndexB >= res.Nodes.Count) continue;
                    var naSh140 = res.Nodes[seSh140.IndexA];
                    var nbSh140 = res.Nodes[seSh140.IndexB];
                    if (naSh140 == null || nbSh140 == null) continue;
                    if (!naSh140.Isolated || !nbSh140.Isolated) continue;
                    nbSh140.Pressure = naSh140.Pressure + seSh140.PumpMaxDpPa / 1e5;
                }
            }
            catch (Exception exD18) { res.Warnings.Add("Демпфер застойного насоса: " + exD18.Message); }

            // ПРАВКА 90 (П6а, решение владельца): накопитель защемлённого давления сторон ТО.
            // Обновляется только «живая» сторона (ни один штуцер не Isolated) со средним валидным P;
            // изолированная сторона сохраняет значение — сброс при открытии крана идёт сам,
            // когда сторона снова решается. Индексы: 0 — гор., 1 — хол.
            if (state != null)
            {
                foreach (var hxO6a in byId.Values)
                {
                    if (hxO6a == null || hxO6a.Kind != ObjectKind.HeatExchanger) continue;
                    bool hotIso6a = false, coldIso6a = false;
                    double pHotSum6a = 0, pColdSum6a = 0; int pHotN6a = 0, pColdN6a = 0;
                    foreach (var hn6a in res.Nodes)
                    {
                        if (hn6a.ObjId != hxO6a.Id) continue;
                        bool hot6a = hn6a.Role == NozzleRole.HxHotIn || hn6a.Role == NozzleRole.HxHotOut;
                        bool cold6a = hn6a.Role == NozzleRole.HxColdIn || hn6a.Role == NozzleRole.HxColdOut;
                        if (!hot6a && !cold6a) continue;
                        if (hn6a.Isolated) { if (hot6a) hotIso6a = true; else coldIso6a = true; continue; }
                        if (double.IsNaN(hn6a.Pressure)) continue;
                        if (hot6a) { pHotSum6a += hn6a.Pressure; pHotN6a++; } else { pColdSum6a += hn6a.Pressure; pColdN6a++; }
                    }
                    if (!state.HxTrappedP.TryGetValue(hxO6a.Id, out var tp6aU) || tp6aU == null || tp6aU.Length != 2)
                    { tp6aU = new[] { double.NaN, double.NaN }; state.HxTrappedP[hxO6a.Id] = tp6aU; }
                    if (!hotIso6a && pHotN6a > 0) tp6aU[0] = pHotSum6a / pHotN6a;
                    if (!coldIso6a && pColdN6a > 0) tp6aU[1] = pColdSum6a / pColdN6a;
                }
            }

            foreach (var eT0 in res.Edges) GgaSolver.TempD97bTrace.Push(string.Format("preprop: {0} id={3} Q={1:0.######E+00} mode={2}", eT0.ConnName, eT0.Q, eT0.Mode ?? "", eT0.ConnId)); // TEMP-DIAG D97b
            TemperaturePropagator.Propagate(res, adjacency, settings, byId, settings.SimMode ? 10 : 200, state);

            // v2.3-п2 Ш2+Ш3 (решение владельца, единый хозяин давления): для слитого узла давлением
            // подушки владеет ТЕРМИКА — закон публикуется в TemperaturePropagator.ApplyIsochoricSplit:
            //   P_pad = pIso(объявленные компоненты) + n_вирт·R·T/V_gas_eff,
            // где n_вирт (конвенционный инерт) меняется ТОЛЬКО транспортом по газовым концам (Ш3).
            // Узел получает то же число: один хозяин, два независимых владения сняты. Компрессия
            // (PadCompressedV) уже учтена через vGas/vLiq узла — синхронизация идемпотентна.
            // state.PhasePressure согласован в самом split'e (требование R35_E11_PhaseStateSync).
            foreach (var hnSync in res.Nodes)
            {
                if (!hnSync.IsVesselPad) continue;
                if (!byId.TryGetValue(hnSync.ObjId, out var oSync23) || oSync23 == null) continue;
                // закон опубликован только если split этого тика состоялся — иначе держим P сети
                if (state == null || !state.PhaseSplitDone.Contains(oSync23.Id)) continue;
                if (double.IsNaN(oSync23.GasPressure) || double.IsInfinity(oSync23.GasPressure)) continue;
                if (state != null) state.PadNetworkP[oSync23.Id] = hnSync.Pressure; // невязка |P_сети − P_EOS|
                hnSync.Pressure = Math.Max(0.001, Math.Min(200.0, oSync23.GasPressure)); // v58.6.1: общий конверт движка
            }

            for (int i = 0; i < spec.Edges.Count; i++)
            {
                var he = res.Edges[i]; var a = (he.IndexA >= 0) ? res.Nodes[he.IndexA] : null;
                // v2.3-п1.2 (находка 6): ребро из слитого сосуда — ρ по ФАЗЕ штуцера (состав ребра),
                // давление конца = подушка + столб; иначе прежний состав узла A.
                if (a != null && a.IsVesselPad && he.MoleFractions != null)
                    dyn.Density[i] = CalculateDensity(he.MoleFractions, a.Temperature, a.Pressure + he.ColA / 1e5, settings.UsePR);
                else if (a != null && a.MoleFractions != null)
                    dyn.Density[i] = CalculateDensity(a.MoleFractions, a.Temperature, a.Pressure, settings.UsePR); // v65+v70: живая Density в dyn, PR — из снапшота настроек
            }

            // v55.13 (реестр п.24): отчёт струи эжектора (первый тик / смена режима)
            ReportEjectorJets(res, objects);
            return res;
        }
    }
}
// ==============================================================================

