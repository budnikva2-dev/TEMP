

﻿
// ============================================================================
// BUDcad 2.2 — ProjectData.cs
// DTO проекта для сериализации (JSON и SQLite): объекты, связи, настройки гидравлики,
// Digital Twin, состояние симуляции, ракурс камеры (ViewPanX/Y, ViewYaw, ViewScale).
// ============================================================================
using System.Collections.Generic;

namespace TechScheme
{
    public class NozzleData
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public int Role { get; set; }
        public int PositionMode { get; set; }
        public double AngleDeg { get; set; }
        public double HeightFrac { get; set; }
        public float FixedX { get; set; }
        public float FixedY { get; set; }
        public float FixedZ { get; set; }
        public double Diameter { get; set; }
        public int MaxConnections { get; set; }
    }

    public class ObjectData
    {
        public int Id { get; set; }
        public int Kind { get; set; }
        public string Name { get; set; }
        public float X { get; set; }
        public float Y { get; set; }
        public int SizeLevel { get; set; }
        public float RotationAngle { get; set; }
        public float Elevation { get; set; } = 0f;
        public float HeightOverride { get; set; } = 0f;
        public double Pressure { get; set; } = 1.0;
        public double Temperature { get; set; } = 20.0;
        public List<double> Composition { get; set; }
        public string Fill { get; set; }
        public string Outline { get; set; }
        public string Label { get; set; }
        /// <summary>v2.3.66 (ПАКЕТ 74-И, Блок 1 / санкция Q4): keys of the label sections hidden by the user
        /// (from SceneObject.HiddenLabelParts). Old projects without the field get an empty list.</summary>
        public List<string> HiddenLabelParts { get; set; } = new List<string>();
        public double LocalResistance { get; set; } = 5.0;
        public double HeatLossCoeff { get; set; } = 0.0;
        // v58.9.127 (ПРАВКА 90, Блок 6, решение владельца): признак «задано явно» для HeatLossCoeff.
        // Старые файлы поля НЕ содержат → false → миграция 10.0; новые файлы пишут true всегда,
        // поэтому намеренный ноль (идеальная изоляция) переживает сохранение/загрузку.
        public bool HeatLossCoeffSet { get; set; } = false;
        public double HxKF { get; set; } = 5000.0;
        // ПРАВКА 90 (П6б): объёмы пространств ТО — физическая инерция наполнения.
        // Старые файлы (полей нет) получают дефолты 0.5/0.5 — инерция включается и в них (решение владельца).
        public double HxTubeVolume { get; set; } = 0.5;
        public double HxShellVolume { get; set; } = 0.5;
        public bool HxTubeSideIsHot { get; set; } = false;
        // v58.9.64 (Дима П6г): схема ТО — null = авто по фактическим входам, true = противоток, false = прямоток
        public bool? HxCounterFlowOverride { get; set; }
        public double? HxHotTemperature { get; set; }
        public string CompBasis { get; set; } = "mass";
        public double NozzleOutFrac { get; set; } = 1.0;
        public double NozzleInFrac { get; set; } = 0.0;
        public double PumpMaxFlow { get; set; } = 100.0;
        public double PumpOutletPressureBar { get; set; } = 0.0; // v26: задание P вых. насоса
        public double PumpMaxDp { get; set; } = 3.0;
        public bool PumpRunning { get; set; } = true;              // v34: пускатель (старые проекты — ВКЛ)
        public double PumpDutyPercent { get; set; } = 100.0;       // v51: ЧРП
        public bool ThreePhase { get; set; } = false;              // v51: 3-фазный сепаратор
        public List<double> WaterComposition { get; set; } = new List<double>(); // v51: состав водного слоя
        public double EjectorSuctionDpBar { get; set; } = 0.5; // v52
        public double EjectorEntrainmentRatio { get; set; } = 1.0; // v55.14 (п.42)
        public double EjectorJetNozzleD { get; set; } = 0.2;    // v55.14 (п.42)
        // ПРАВКА 90 (П8в, решение владельца): эжектор — пускатель/противодавление/фазовый запрет + заделы.
        // Дефолты = семантика СТАРЫХ файлов (старые проекты не ломаются); новые объекты получают
        // дефолты SceneObject (см. MainForm: при загрузке absent→этот дефолт).
        public bool EjectorRunning { get; set; } = true;
        public double EjectorMaxBackpressureBar { get; set; } = 0.0;
        public bool EjectorForbidLiquid { get; set; } = true;
        public double EjectorThroatAreaM2 { get; set; } = 0.0;
        public double EjectorNozzleEff { get; set; } = 0.95;
        public double EjectorDiffuserEff { get; set; } = 0.85;
        public double EjectorMaxEntrainmentRatio { get; set; } = 0.0;
        public string PumpDutyCurve { get; set; } = "Линейная"; // v55.17 (п.110)
        public double PumpCavPressureBar { get; set; } = 0.0;      // v34: мин. давление всаса
        public double PumpMinHeadPct { get; set; } = 1.0;           // v35: предел проротации, % от макс. напора
        public bool PumpNpshtEnabled { get; set; } = false;         // v55.7 (п.23): NPSH-кривая насоса (опция)
        public double PumpNpshtBaseM { get; set; } = 2.0;           // v55.7 (п.23): NPSHr при Q=0, м
        public double PumpNpshtCurveK { get; set; } = 0.05;         // v55.7 (п.23): крутизна NPSHr(Q), м/(м³/ч)²
        public bool UsePowerMode { get; set; } = false;            // v34: тепловая модель по мощности
        public double PowerKw { get; set; } = 0.0;                 // v34: мощность Q
        public double LoadPercent { get; set; } = 100.0;           // v34: нагрузка охладителя
        public int VesselShape { get; set; } = 0;
        public int HeadShape { get; set; } = 0;
        public double VesselDiameter { get; set; } = 1.5;
        public double VesselLength { get; set; } = 3.0;
        public double DeltaT { get; set; } = 10.0;
        public double LiquidLevel { get; set; } = 0.5;
        public double WaterLevel { get; set; } = 0.0;
        public double HcLevel { get; set; } = 1.0;
        // Состояние симуляции сохраняется — иначе давление газа и релаксация сбрасываются (ревью п.3.3)
        public double? GasPressure { get; set; }
        public double? RelaxedValue { get; set; }
        public double? SensorTauSeconds { get; set; }   // v58.9.130
        public int SensorType { get; set; }
        public List<double> SensorHistory { get; set; }
        // v25: алармы датчика (null = граница отключена)
        public double? AlarmLow { get; set; }
        public double? AlarmHigh { get; set; }
        // v48 (оформление п.4): датчик, «посаженный» на трубопровод
        public bool SensorOnPipe { get; set; } = false;
        public int SensorPipeConnId { get; set; } = 0;
        public double SensorPipeT { get; set; } = 0.5;
        public int PidMode { get; set; } = 0;
        public double PidKp { get; set; } = 1.0;
        public double PidTi { get; set; } = 10.0;
        public double PidTd { get; set; } = 0.0;
        public double PidSetpoint { get; set; } = 0.0;
        public double PidOutput { get; set; } = 0.0;
        public double PidIntegral { get; set; } = 0.0;
        public double PidPrevError { get; set; } = 0.0;
        public int PidTargetConnId { get; set; } = 0;
        public int PidTargetFittingIndex { get; set; } = -1; // v23: -1 = «не выбрано»; 0 в старых проектах остаётся «первая арматура»
        public int PidSensorObjId { get; set; } = 0;
        public double PidIae { get; set; } = 0.0;
        public bool PidObserveOnly { get; set; } = false;

        public List<double> VaporComposition { get; set; }
        public List<double> LiquidComposition { get; set; }
        public double VaporMass { get; set; }
        public double LiquidMass { get; set; }

        public string ReactorModel { get; set; } = "CSTR";
        public int ReactorSteps { get; set; } = 10;
        public List<ReactionData> Reactions { get; set; }
        public List<NozzleData> Nozzles { get; set; }
        public FurnaceConfig FurnaceConfig { get; set; }
        // v56 (реестр п.1): колонна-абсорбер
        public int ColumnTrays { get; set; } = 12;
        public double ColumnHeightM { get; set; } = 12.0;
        public double ColumnDiameterM { get; set; } = 1.5;
        public double ColumnRelaxFactor { get; set; } = 0.3;
        public int ColumnTickBudget { get; set; } = 4;
        public string ColumnType { get; set; } = "Absorber";
        public double ColumnTrayDpBar { get; set; } = 0.005;
        public bool ColumnConverged { get; set; }
        public double ColumnResidual { get; set; }
        public int ColumnWaveCursor { get; set; }
        public List<ColumnTrayData> ColumnTrayStates { get; set; }
        public List<ColumnFlowSpec> ColumnFlows { get; set; }

        // v57/58 (реестр п.120): расчётный терминал — каркас + интегрированное содержимое метода
        public string TerminalMethodName { get; set; } = "";
        public string TerminalMethodHash { get; set; } = "";
        public string TerminalMethodStatus { get; set; } = "метод не загружен";
        public string TerminalLabel { get; set; } = "";
        public string TerminalColorHex { get; set; } = "";
        public string TerminalShape { get; set; } = "";
        public List<TerminalPortSpec> TerminalPorts { get; set; }
        public List<BMethodParam> TerminalParams { get; set; }
        public List<BMethodExpr> TerminalMethodExprs { get; set; }
        public List<string> TerminalMethodErrors { get; set; }
        public List<TerminalPortValue> TerminalPortValues { get; set; }
        // (Comp внутри TerminalPortValue сериализуется автоматически)
        public bool TerminalReverseAlarm { get; set; }
        public List<string> TerminalReversePorts { get; set; }
        public List<TerminalParamOverride> TerminalParamOverrides { get; set; }
        public string TerminalMethodVersion { get; set; }
        public List<BMethodHistoryEntry> TerminalMethodHistory { get; set; }
    }

    public class ReactionData
    {
        public int FromIndex { get; set; }
        public int ToIndex { get; set; }
        public string Equation { get; set; } = "";
        public double XMax { get; set; } = 1.0;
        // v58.9.83 (П4, решение владельца): скорость реакции, 1/ч.
        // 0 — используется прежний формат (Equation/ArrA). Конверсия за шаг
        // считается как 1 - exp(-k*dt/3600), накопления по тикам не даёт.
        public double RatePerHour { get; set; } = 0.0;
        // Sprint 4: stechiometriya i kinetika reakcij
        public double NuFrom { get; set; } = 1.0;
        public double NuTo { get; set; } = 1.0;
        public double ArrA { get; set; } = 0.0;
        public double Ea { get; set; } = 0.0;
        public double Order { get; set; } = 1.0;
        public double DHr { get; set; } = 0.0;
    }

    public class ConnectionData
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public int FromId { get; set; }
        public int ToId { get; set; }
        public int FromNozzleId { get; set; } = 0;
        public int ToNozzleId { get; set; } = 0;
        public string FromPort { get; set; } = "";
        public string ToPort { get; set; } = "";
        /// <summary>v66 (п.1, фаза 2): маркер рецикл-связи колонны (план XXIII (б)).</summary>
        public bool IsRecycle { get; set; } = false;
        public double Capacity { get; set; }
        public string Pipe { get; set; }
        public List<ArmatureBranch> Branches { get; set; }
        public double HydraulicResistance { get; set; } = 0.0;
        public double AdditionalResistance { get; set; } = 0.0;
        public double Diameter { get; set; } = 0.1;
        public double Roughness { get; set; } = 2e-4;
        public double FrictionFactor { get; set; } = 0.02;
        public double Length { get; set; } = 0.0;
        /// <summary>ПАКЕТ 65, Блок 3.1: коэффициент теплопотерь ТРУБЫ, Вт/(м²·К);
        /// 0 (дефолт) — остывание выключено (существующие сцены не меняются).</summary>
        public double HeatLossCoeff { get; set; } = 0.0;
        public bool IsCheckValve { get; set; } = false;
        public bool CheckValveReversed { get; set; } = false;
        public double CheckValveLeakageRatio { get; set; } = 0.01;
        public string CheckValveType { get; set; } = "Шаровый"; // v45: тип ОК (ζ зависит от типа)
        /// <summary>v75 (КП2.1-С1): двухфазный поток на ребре (−1 = по настройке сцены).</summary>
        public int TwoPhaseMode { get; set; } = -1;
        /// <summary>v75 (КП2.1-С1): C на ребре (NaN = по режиму из настроек).</summary>
        public double TwoPhaseC { get; set; } = 0.0; // v75: 0 = по режиму из настроек (NaN не сериализуется)
        // v48 (оформление п.4): замороженные концы «отвязанных» объектов (null = нет заморозки)
        public float? FrozenFromX { get; set; }
        public float? FrozenFromY { get; set; }
        public float? FrozenToX { get; set; }
        public float? FrozenToY { get; set; }
        public List<PipeBendPointData> BendPoints { get; set; }
    }

    public class HydraulicsData
    {
        public int MaxNewtonIterations { get; set; } = 50;
        public double ConvergenceTolerance { get; set; } = 1e-6;
        public double AmbientTemperature { get; set; } = 20.0;
        public bool UseLocalResistance { get; set; } = false;
        public double RelaxationFactor { get; set; } = 1.0;
        public double KinematicViscosity { get; set; } = 1e-6;
        public bool UsePR { get; set; } = false;
        /// <summary>Ёмкостная динамика C·dP/dt (ревью 1.1). v55.16 (реестр п.107): ВКЛ по
        /// умолчанию — «ёмкость должна быть ёмкостью»; старые проекты мигрируются при загрузке.</summary>
        public bool DynamicCapacity { get; set; } = true;

        /// <summary>v55.16 (реестр п.107): миграция настроек старых проектов при загрузке:
        /// до сборки v55 (Version &lt; 55) ёмкостная динамика была выключена по умолчанию —
        /// по решению Димы включается осознанно; ReffMax уже мигрируется EffectiveReffMax (v39).</summary>
        public static HydraulicsData MigrateLegacy(HydraulicsData h, int projectVersion)
        {
            if (h == null) h = new HydraulicsData();
            if (projectVersion < 55 && !h.DynamicCapacity)
                h.DynamicCapacity = true;
            return h;
        }
        /// <summary>v23: верхний кламп R_eff в GGA (Па·с²/м⁵); с v30 умолчание 1e12 (v28: 1e8, v21: 1e6).</summary>
        public double ReffMax { get; set; } = 1e12; // v30: 1e8 (v28) — кламп выше физического диапазона; см. GgaSolver v30
        /// <summary>v77 (реестр п.37): метрический масштаб сцены, м/пиксель (null = не откалибровано).
        /// Сериализуется с проектом; при отсутствии в старом проекте — авто-калибровка по первой
        /// связи с ненулевой опорой TraceRefPixels (обычно недоступна при загрузке — опоры не
        /// сериализуются до п.32 — тогда «не откалибровано»). Калибровка: явный ввод в настройках
        /// или ручной ввод длины трубы (перебитая цифра = опора сцены).</summary>
        public double? ScaleMetersPerPixel { get; set; } = null;

        /// <summary>v77 (реестр п.37): авто-калибровка масштаба по первой связи с включённой
        /// «длиной по трассе», ненулевой опорой TraceRefPixels и заданной длиной:
        /// scale = Length / TraceRefPixels. Связей с опорой нет → null («не откалибровано»).</summary>
        public static double? AutoCalibrateScaleMetersPerPixel(List<SceneConnection> connections)
        {
            if (connections == null) return null;
            foreach (var c in connections)
            {
                if (c == null || !c.TrackByTrace || c.TraceRefPixels <= 1e-6 || c.Length <= 0) continue;
                return c.Length / c.TraceRefPixels;
            }
            return null;
        }
        /// <summary>v27: трассировка вытеснения составов в трубах (см. HydraulicSettings.PipeInventory).</summary>
        public bool PipeInventory { get; set; } = true;
        /// <summary>v55.8 (реестр п.2, карта Э7): подшаги фазной модели за тик (5–7 по плану; 1 = v55.7).</summary>
        public int PhaseSubsteps { get; set; } = 5;
        /// <summary>v55.9 (реестр п.3, карта Э3): мини-инвентарь штюцера (сглаживание фаз).</summary>
        public bool NozzleMiniInventory { get; set; } = true;
        /// <summary>v74 (реестр п.14): двухфазный поток труб (0=Выкл, 1=Расслоенный, 2=Пробковый).</summary>
        public int TwoPhasePipe { get; set; } = 0;
        public double TwoPhaseCStratified { get; set; } = 12.0;
        public double TwoPhaseCSlug { get; set; } = 10.0;
        /// <summary>v58.9.139 (замечание технолога): случайные отклонения показаний.
        /// Ранее — const SimTickProfile.AddNoise = true, выключить было нельзя.
        /// Дефолт true сохраняет прежнее поведение.</summary>
        public bool AddNoise { get; set; } = true;
        /// <summary>v58.9.139: шаг тика симуляции, с. Ранее — литерал Interval = 1000.
        /// Дефолт 1.0 сохраняет прежнее поведение.</summary>
        public double TimeStepSeconds { get; set; } = 1.0;
    }

    public class NodeStateData
    {
        public string Key { get; set; }
        public int ObjId { get; set; }
        public int NozzleId { get; set; }
        public int Role { get; set; }
        public bool IsBoundary { get; set; }
        public bool Isolated { get; set; }
        public double? P { get; set; }
        public double? T { get; set; }
        public double[] Mole { get; set; }
    }

    public class EdgeStateData
    {
        public int ConnId { get; set; }
        public string Name { get; set; }
        public string NodeAKey { get; set; }
        public string NodeBKey { get; set; }
        public double Q { get; set; }
        public double? TIn { get; set; }
        public double? TOut { get; set; }
        public double R { get; set; }
        public double Diameter { get; set; }
        public string Mode { get; set; }
        // v49 (разбор п.9): признаки ребра — подписи насоса/ОК выживают перезагрузку проекта
        public int OwnerObjId { get; set; }
        public bool IsPump { get; set; }
        public bool IsCheckValve { get; set; }
        public bool CheckValveReversed { get; set; }
        public bool IsClosed { get; set; }
        public string CheckValveType { get; set; }
    }

    public class HydSnapshotData
    {
        public bool Converged { get; set; }
        public int Iterations { get; set; }
        public List<NodeStateData> Nodes { get; set; } = new List<NodeStateData>();
        public List<EdgeStateData> Edges { get; set; } = new List<EdgeStateData>();
    }

    public class FlashResultData
    {
        public int ObjId { get; set; }
        public double Beta { get; set; }
        public double[] K { get; set; }
        public double[] X { get; set; }
        public double[] Y { get; set; }
        public double[] Zmole { get; set; }
        public double Mvap { get; set; }
        public double Mliq { get; set; }
        public bool Converged { get; set; }
        public double PBar { get; set; }
        public double TC { get; set; }
        public string PhaseNote { get; set; }
        /// <summary>Модель флэша «Ideal» | «PR» — сохраняется и восстанавливается без подмены (ревью v12 п.10).</summary>
        public string Model { get; set; }
        public List<string> Warnings { get; set; }
        public List<string> Names { get; set; }
        public string SourceName { get; set; }
    }

    public class TwinMappingData
    {
        public int ObjId { get; set; }
        public int Kind { get; set; }
        public string Protocol { get; set; } = "OPC";
        public string Address { get; set; } = "";
        public double Scale { get; set; } = 1.0;
        public double Offset { get; set; } = 0.0;
        public bool Enabled { get; set; } = true;
    }

    public class DigitalTwinData
    {
        public string OpcEndpoint { get; set; } = "opc.tcp://localhost:4840";
        public bool UseOpcSubscriptions { get; set; } = true;
        public int SubscriptionPublishingMs { get; set; } = 500;
        public string ModbusTransport { get; set; } = "TCP";
        public string ModbusHost { get; set; } = "127.0.0.1";
        public int ModbusPort { get; set; } = 502;
        public int ModbusUnitId { get; set; } = 1;
        public string SerialPortName { get; set; } = "COM1";
        public int SerialBaudRate { get; set; } = 9600;
        public string SerialParity { get; set; } = "None";
        public int SerialDataBits { get; set; } = 8;
        public string SerialStopBits { get; set; } = "One";
        public int PollIntervalMs { get; set; } = 1000;
        public List<TwinMappingData> Mappings { get; set; } = new List<TwinMappingData>();
    }

    public class ProjectData
    {
        public int Version { get; set; } = 55; // v55.15 (реестр п.101): версия проекта = сборка; при загрузке старых проектов — точка миграций
        public string Background { get; set; } = "#FFD6E8C2";
        public bool GradientBackground { get; set; } = true;
        
        public float? ViewPanX { get; set; }
        public float? ViewPanY { get; set; }
        public double? ViewYaw { get; set; }
        public float? ViewScale { get; set; }

        public List<ObjectData> Objects { get; set; } = new List<ObjectData>();
        public List<ConnectionData> Connections { get; set; } = new List<ConnectionData>();
        public HydraulicsData Hydraulics { get; set; } = new HydraulicsData();
        public HydSnapshotData HydSnapshot { get; set; }
        public List<FlashResultData> Flash { get; set; } = new List<FlashResultData>();
        public DigitalTwinData DigitalTwin { get; set; } = new DigitalTwinData();

        // НОВОЕ:
        public DisplaySettings Display { get; set; } = new DisplaySettings();

        // Сп2 (TASK_10, Р-1): маппинг пинч-импорта сцены; null = маппинга нет. Старые JSON
        // без узла «PinchMapping» читаются без ошибок (System.Text.Json игнорирует отсутствие);
        // новые файлы старыми сборками — тоже (неизвестное поле пропускается).
        public PinchMappingData PinchMapping { get; set; }

        // Сп3 (TASK_13, В-2): выбранная вкладка рабочего поля («Схема»/«Пинч»/«Отчёт»/«Журнал»).
        // Старые JSON без узла читаются без ошибок (System.Text.Json игнорирует отсутствие);
        // при применении нормализуется (ProjectTabs.Normalize): null/неизвестное — «Схема».
        // Смена вкладки НЕ помечает проект изменённым — сохраняется ближайшим сохранением/автосейвом.
        public string UiActiveTab { get; set; }
    }
}



