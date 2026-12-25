

// Модель объекта сцены — 12 типов аппаратов (ёмкость, насос, сепаратор, узел, крайняя точка,
// печь, ТТО, реактор, охладитель, нагреватель, датчик, регулятор): свойства, штуцеры,
// фазовые составы, DeepCopy через Clone(), RenumberNozzleIds.
// ============================================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace TechScheme
{
    public enum ObjectKind { Tank, Pump, Separator, Node, TerminalPoint, Furnace, HeatExchanger, Reactor, Cooler, Heater, Sensor, Controller, Compressor, Ejector, Column, CalcTerminal } // v52: новые — В КОНЦЕ; v56: Column — колонна-абсорбер: новые — В КОНЦЕ (старые проекты по int не ломаются)
    public enum CompositionBasis { MassPercent, MolePercent }
    public enum VesselShape { Vertical, Horizontal, Spherical }
    public enum HeadType { Flat, Elliptical }
    public enum SensorType { Flow, Pressure, Temperature, Density, HeatCapacity, PhaseFraction }
    public enum ControllerMode { Flow, Pressure, Temperature, Level, Custom }

    public class SceneObject
    {
        /// <summary>v69 (реестр п.114): фактор вертикальной полуоси торца горизонтального
        /// цилиндра — ЧИСТАЯ геометрия БЕЗ WinForms (эталоны на Linux не касаются контролов:
        /// эмпирика v69 — один статический вызов CanvasControl из эталона давал сбои
        /// соседних эталонов). b = r·√(cos²Yaw·sin²Pitch + cos²Pitch); при Yaw=0 фактор = 1
        /// (торец — полный круг, «сплющенный металлолом» устранён).</summary>
        public static float HorizCylRyFactor(double yawDeg, double pitchDeg)
        {
            double yr = yawDeg * Math.PI / 180.0, pr = pitchDeg * Math.PI / 180.0;
            double cy = Math.Cos(yr), sp = Math.Sin(pr), cp = Math.Cos(pr);
            double f2 = cy * cy * sp * sp + cp * cp;
            return (float)Math.Sqrt(Math.Max(0.0, Math.Min(1.0, f2)));
        }

        public const string PortHot1 = "hot_1";
        public const string PortHot2 = "hot_2";
        public const string PortCold1 = "cold_1";
        public const string PortCold2 = "cold_2";
        public const string PortPumpIn = "pump_in";
        public const string PortPumpOut = "pump_out";

        public static readonly string[] PortIds = { PortHot1, PortHot2, PortCold1, PortCold2 };

        public static string PortTitle(string portId)
        {
            switch (portId)
            {
                case PortHot1: return "Горячий контур 1";
                case PortHot2: return "Горячий контур 2";
                case PortCold1: return "Холодный контур 1";
                case PortCold2: return "Холодный контур 2";
                case PortPumpIn: return "Всас";
                case PortPumpOut: return "Нагнетание";
                default: return portId;
            }
        }

        private static readonly Dictionary<ObjectKind, int> _kindCounters = new Dictionary<ObjectKind, int>();
        private static int _idCounter = 1;

        public int Id { get; set; }
        public ObjectKind Kind { get; set; }
        public string Name { get; set; } = "";
        public float X { get; set; }
        public float Y { get; set; }
        public int SizeLevel { get; set; } = 2;
        public float RotationAngle { get; set; } = 0f;

        public float Elevation { get; set; } = 0f;
        public float HeightOverride { get; set; } = 0f;
        public double Pressure { get; set; } = 1.0;
        public double Temperature { get; set; } = 20.0;
        public List<double> Composition { get; set; } = new List<double>(new double[ComponentLibrary.MaxComponents]);
        public Color FillColor { get; set; } = Color.FromArgb(70, 130, 200);
        public Color OutlineColor { get; set; } = Color.FromArgb(25, 35, 50);
        public string Label { get; set; } = "";
        /// <summary>Ключи разделов подписи объекта, скрытых двойным кликом (редактор подписи).
        /// Например: "name", "level", "volume", "pressure". Пустой список — все разделы видны.</summary>
        public List<string> HiddenLabelParts { get; set; } = new List<string>();

        public List<Nozzle> Nozzles { get; set; } = new List<Nozzle>();
        public FurnaceConfig FurnaceConfig { get; set; } = new FurnaceConfig();

        public SensorType SensorType { get; set; } = SensorType.Temperature;
        public List<double> SensorHistory { get; set; } = new List<double>();

        /// <summary>v48 (оформление п.4): датчик «посажен» на трубопровод — НЕ разрывает
        /// связь, из сети не создаёт узлов; показания снимаются с точки связи
        /// SensorPipeConnId на доле SensorPipeT вдоль её трассы.</summary>
        public bool SensorOnPipe { get; set; } = false;
        public int SensorPipeConnId { get; set; } = 0;
        public double SensorPipeT { get; set; } = 0.5;
        public double RelaxedValue { get; set; } = double.NaN;
        // v58.9.130: постоянная времени релаксации датчика, с.
        // 5.485 воспроизводит прежний фильтр (alpha=1/6 на тик) при шаге 1 с.
        // 0 = фильтр выключен, показания сырые.
        public double SensorTauSeconds { get; set; } = 5.485;

        // === v25: алармы датчика =================================================
        /// <summary>Нижняя граница аларма (NaN — отключена). Значение НИЖЕ границы → авария.</summary>
        public double AlarmLow { get; set; } = double.NaN;
        /// <summary>Верхняя граница аларма (NaN — отключена). Значение ВЫШЕ границы → авария.</summary>
        public double AlarmHigh { get; set; } = double.NaN;
        /// <summary>Текущее состояние аларма: -1 — ниже нижней, +1 — выше верхней, 0 — норма.
        /// Заполняется MainForm.UpdateSensorHistories; используется отрисовкой (красное кольцо).</summary>
        public int AlarmState { get; set; } = 0;

        /// <summary>v25: оценка аларма по значению датчика. Чистая функция — юнит-тесты в SensorAlarmTests.</summary>
        public static int EvaluateAlarm(SceneObject sensor, double value)
        {
            if (sensor == null) return 0;
            if (!double.IsNaN(sensor.AlarmLow) && value < sensor.AlarmLow) return -1;
            if (!double.IsNaN(sensor.AlarmHigh) && value > sensor.AlarmHigh) return 1;
            return 0;
        }

        public ControllerMode PidMode { get; set; } = ControllerMode.Flow;
        public double PidKp { get; set; } = 1.0;
        public double PidTi { get; set; } = 10.0;
        public double PidTd { get; set; } = 0.0;
        public double PidSetpoint { get; set; } = 0.0;
        public double PidOutput { get; set; } = 0.0;
        /// <summary>v55.5 (реестр п.22): предыдущее значение MV для rate limit (не сериализуется до п.32; −1 — первый тик).</summary>
        public double PidPrevMv { get; set; } = -1.0;
        public double PidIntegral { get; set; } = 0.0;
        public double PidPrevError { get; set; } = 0.0;
        public double PidPrevPv { get; set; } = double.NaN; // v53 (B7): PV прошлого тика — D-составляющая по измерению
        public double PidDpvFilt { get; set; } = 0.0;       // v53 (B7): отфильтрованная dPV/dt (tau_f ≈ 0.1·Td)
        public int PidTargetConnId { get; set; } = 0;
        public int PidTargetFittingIndex { get; set; } = -1; // v23: -1 = «не выбрано»; 0 в старых проектах остаётся «первая арматура»
        public int PidSensorObjId { get; set; } = 0;
        public double PidIae { get; set; } = 0.0;
        public bool PidObserveOnly { get; set; } = false;

        // === v56 (реестр п.1): колонна-абсорбер — тарелки внутри объекта ====================
    public int ColumnTrays { get; set; } = 12;
    public double ColumnHeightM { get; set; } = 12.0;
    public double ColumnDiameterM { get; set; } = 1.5;
    public double ColumnRelaxFactor { get; set; } = 0.3;
    public int ColumnTickBudget { get; set; } = 4;
    public string ColumnType { get; set; } = "Absorber"; // HYSYS Columns-типы
    public double ColumnTrayDpBar { get; set; } = 0.005;
    public bool ColumnConverged { get; set; }
    public double ColumnResidual { get; set; }
    /// <summary>v78 (КП2.1-С6): L1-метрика сходимости по массовому профилю тарелок
    /// (Σ|Δm| / Σm). Транзиентная (не сериализуется до п.32) — NaN = профиль ещё не собран.</summary>
    public double ColumnL1Residual { get; set; } = double.NaN;
    /// <summary>v78 (КП2.1-С6): L∞-метрика по температурам тарелок (max |ΔT|, °C). Транзиентная.</summary>
    public double ColumnLinfResidual { get; set; } = double.NaN;
    public int ColumnWaveCursor { get; set; }
    public List<ColumnTrayData> ColumnTrayStates { get; set; } = new List<ColumnTrayData>();
    public List<ColumnFlowSpec> ColumnFlows { get; set; } = new List<ColumnFlowSpec>();

    // v57 (реестр п.120, Т1) / v58 (Т2/Т4/Т5, решение владельца 15.11): расчётный терминал —
    // «чёрный ящик» внешней расчётной модели. Метод (.bmethod) подгружается ИЗ СТОРОННЕГО
    // ФАЙЛА и несёт ВСЁ: визуал, математику, требования к входам/выходам. Редактирование
    // из BUDcad НЕ делается — только утилита BUDcadMethodEditor + новая подгрузка.
    // Симбиоз: файл читается при подгрузке/открытии проекта; содержимое интегрируется —
    // далее BUDcad работает независимо; hash — для сверки версии файла.
    public string TerminalMethodName { get; set; } = "";
    public string TerminalMethodHash { get; set; } = "";
    public string TerminalMethodStatus { get; set; } = "метод не загружен";
    public List<TerminalPortSpec> TerminalPorts { get; set; } = new List<TerminalPortSpec>();
    public List<BMethodParam> TerminalParams { get; set; } = new List<BMethodParam>();
    public List<BMethodExpr> TerminalMethodExprs { get; set; } = new List<BMethodExpr>();
    public List<string> TerminalMethodErrors { get; set; } = new List<string>();
    // визуал — из файла метода
    public string TerminalLabel { get; set; } = "";
    public string TerminalColorHex { get; set; } = "";
    public string TerminalShape { get; set; } = "";

    // v60 (реестр п.120, полный Т3 — семантика владельца 01:2x 15.11): терминал = «микропроцессор»:
    // без метода — вне схемы и без штюцеров; входы/выходы строго из метода; уравнения — строки
    // a = f(b1..bn); выходные величины применяются к out-портам; РЕВЕРСЫ ЗАПРЕЩЕНЫ — тревога.
    public List<TerminalPortValue> TerminalPortValues { get; set; } = new List<TerminalPortValue>();
    public bool TerminalReverseAlarm { get; set; }
    public List<string> TerminalReversePorts { get; set; } = new List<string>();
    // v62 (R3): переопределение значений параметров ЭКЗЕМПЛЯРА (без правки метода;
    // hash метода не меняется; метод — единый, настройки — у каждого терминала свои)
    public List<TerminalParamOverride> TerminalParamOverrides { get; set; } = new List<TerminalParamOverride>();
    public string TerminalMethodVersion { get; set; } = ""; // v62 (R4): версия загруженного метода
    public List<BMethodHistoryEntry> TerminalMethodHistory { get; set; } = new List<BMethodHistoryEntry>();

    public List<double> VaporComposition { get; set; } = new List<double>(new double[ComponentLibrary.MaxComponents]);
        public List<double> LiquidComposition { get; set; } = new List<double>(new double[ComponentLibrary.MaxComponents]);
        public double VaporMass { get; set; } = 0.0;
        public double LiquidMass { get; set; } = 0.0;   // v55.0: ЖИДКИЕ УВ (без воды — вода в WaterMass)
        public double WaterMass { get; set; } = 0.0;    // v55.0: вода (нижний слой W)
        public double GasPressure { get; set; } = 1.0;

        public SceneObject() { Id = _idCounter++; }
        public static void ResetIdCounter(int next) { if (next > _idCounter) _idCounter = next; }
        /// <summary>Выдать следующий свободный Id объекта (ревью v15 У1.1) — единственный путь
        /// для вставок вне конструктора (дублирование, undo-восстановление).</summary>
        public static int NextId() { return _idCounter++; }

        public bool HasPorts => Kind == ObjectKind.HeatExchanger;
        public bool IsPhaseSeparator => Kind == ObjectKind.Tank || Kind == ObjectKind.Separator || Kind == ObjectKind.Column; // v56 (п.1): колонна как ёмкость — граница сети по кубу
        public bool HasEditableNozzles => Kind == ObjectKind.Tank || Kind == ObjectKind.Separator || Kind == ObjectKind.Column;

        public bool IsValidForCalc()
        {
            if (Kind == ObjectKind.Controller) return PidTargetConnId > 0;
            if (Kind == ObjectKind.TerminalPoint && (Composition == null || Composition.All(x => x <= 0))) return false;
            if (HasEditableNozzles && (Nozzles == null || Nozzles.Count == 0)) return false;
            if (Kind == ObjectKind.Furnace && (FurnaceConfig == null || FurnaceConfig.Flows.Count == 0)) return false;
            if ((Kind == ObjectKind.Pump || Kind == ObjectKind.Compressor) && (PumpMaxFlow <= 0 || PumpMaxDp <= 0)) return false; // v52
            return true;
        }

        public void RefreshFurnaceNozzles()
        {
            if (Kind != ObjectKind.Furnace) return;
            Nozzles = Nozzles ?? new List<Nozzle>();
            bool hasFlows = FurnaceConfig?.Flows?.Count > 0;
            bool needsAir = hasFlows && !FurnaceConfig.UseSelfAspiratingBurners;
            Nozzles.RemoveAll(n => !hasFlows || (n.Name == "air" && !needsAir));
            if (!hasFlows) return;
            float R = Radius;
            if (!Nozzles.Any(n => n.Name == "in"))
                Nozzles.Add(new Nozzle("in", NozzleRole.FurnaceIn, -R * 0.9f, 0, Height * 0.5f));
            if (!Nozzles.Any(n => n.Name == "out"))
                Nozzles.Add(new Nozzle("out", NozzleRole.FurnaceOut, +R * 0.9f, 0, Height * 0.15f));
            if (!Nozzles.Any(n => n.Name == "fuel"))
                Nozzles.Add(new Nozzle("fuel", NozzleRole.FurnaceFuel, 0, -R * 0.8f, Height * 0.05f));
            if (needsAir && !Nozzles.Any(n => n.Name == "air"))
                Nozzles.Add(new Nozzle("air", NozzleRole.FurnaceAir, 0, +R * 0.8f, Height * 0.05f));
        }

        // v59 (реестр п.120, Т3): порты метода становятся ШТЮЦЕРАМИ терминала (синхронизация по
        // имени; существующие штюцеры не удаляются — связи не рвём; недостающие — добавляем).
        public void SyncTerminalNozzlesFromPorts()
        {
            if (Kind != ObjectKind.CalcTerminal) return;
            Nozzles = Nozzles ?? new List<Nozzle>();
            foreach (var p in TerminalPorts ?? new List<TerminalPortSpec>())
            {
                if (p == null || string.IsNullOrWhiteSpace(p.Name)) continue;
                if (Nozzles.Any(n => n != null && string.Equals((n.Name ?? "").Trim(), p.Name.Trim(), StringComparison.OrdinalIgnoreCase))) continue;
                Nozzles.Add(new Nozzle { Name = p.Name.Trim(), Role = NozzleRole.Generic, PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = (Nozzles.Count % 2 == 0) ? 0 : 180, HeightFrac = 0.5f, MaxConnections = 1 });
            }
        }

        public void EnsureDefaultNozzles()
        {
            // v53 (B5, аудит): EnsureDefaultNozzles вызывается из BuildNetwork КАЖДЫЙ тик —
            // деструктивная очистка (RemoveAll при hasFlows==false) рвала связи в переходные
            // моменты (штюцера удалялись, связи молча пропадали, при возврате Flows — новые Id).
            // Дефолт создаём только если штюцеров нет вовсе; удаление/пересоздание — только
            // из редактора печи (RefreshFurnaceNozzles вызывается напрямую, с чисткой связей).
            if (Kind == ObjectKind.Furnace) { if (Nozzles == null || Nozzles.Count == 0) RefreshFurnaceNozzles(); return; }
            if (Kind == ObjectKind.Controller) return;
            // v59 (реестр п.120, Т3): терминал — штюцеры только из метода (до подгрузки — вне сети)
            if (Kind == ObjectKind.CalcTerminal) { SyncTerminalNozzlesFromPorts(); return; }
            if (Nozzles != null && Nozzles.Count > 0) return;
            Nozzles = new List<Nozzle>();
            float R = Radius;
            float sP = R * 0.75f;

            switch (Kind)
            {
                case ObjectKind.Column:
                    {
                        // v56 (реестр п.1): штюцеры колонны — «Верх» (дистиллят/орошение) и «Низ» (куб)
                        Nozzles.Add(new Nozzle { Name = "Верх", Role = NozzleRole.Generic, PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.95, MaxConnections = 1 });
                        Nozzles.Add(new Nozzle { Name = "Низ", Role = NozzleRole.Generic, PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.05, MaxConnections = 1 });
                        break;
                    }
                case ObjectKind.HeatExchanger:
                    {
                        float ext = 1.05f * R; float dz = 0.42f * R; float zc = 1.0f * R;
                        Nozzles.Add(new Nozzle(PortHot1, NozzleRole.HxHotIn, -ext, 0, zc + dz));
                        Nozzles.Add(new Nozzle(PortHot2, NozzleRole.HxHotOut, +ext, 0, zc + dz));
                        Nozzles.Add(new Nozzle(PortCold1, NozzleRole.HxColdIn, -ext, 0, zc - dz));
                        Nozzles.Add(new Nozzle(PortCold2, NozzleRole.HxColdOut, +ext, 0, zc - dz));
                        break;
                    }
                case ObjectKind.Pump:
                    {
                        // v34 (замечание технолога п.6): всас — по оси улитки (центр), нагнетание — на периметре
                        Nozzles.Add(new Nozzle(PortPumpIn, NozzleRole.PumpIn, 0, 0, 0.52f * sP));
                        Nozzles.Add(new Nozzle(PortPumpOut, NozzleRole.PumpOut, 0.52f * sP, 0, 0.52f * sP));
                        break;
                    }
                case ObjectKind.Compressor:
                    {
                        // v52: компрессор — вход низкого давления (всас), нагнетание (как у насоса)
                        Nozzles.Add(new Nozzle(PortPumpIn, NozzleRole.PumpIn, 0, 0, 0.52f * sP));
                        Nozzles.Add(new Nozzle(PortPumpOut, NozzleRole.PumpOut, 0.52f * sP, 0, 0.52f * sP));
                        break;
                    }
                case ObjectKind.Ejector:
                    {
                        // v52: эжектор — активный вход (высокое P), пассивный вход (всас), выход-смесь
                        Nozzles.Add(new Nozzle("act", NozzleRole.Generic, 0, 0, 0.75f * sP));
                        Nozzles.Add(new Nozzle("suc", NozzleRole.Generic, -0.35f * sP, 0, 0.5f * sP));
                        Nozzles.Add(new Nozzle("out", NozzleRole.Generic, 0.55f * sP, 0, 0.35f * sP));
                        break;
                    }
                case ObjectKind.Reactor:
                    {
                        // v34 (замечание технолога): вход — сверху (in), выход — снизу (out); движение через слой сверху вниз
                        Nozzles.Add(new Nozzle { Name = "in", Role = NozzleRole.ReactorPort, PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 180, HeightFrac = 0.9 });
                        Nozzles.Add(new Nozzle { Name = "out", Role = NozzleRole.ReactorPort, PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.1 });
                        break;
                    }
                case ObjectKind.Node:
                    {
                        float unit = R * 0.62f / 5f; float step = 1.5f * unit; float cz = R * 0.55f;
                        Nozzles.Add(new Nozzle("center", NozzleRole.NodeCube, 0, 0, cz) { MaxConnections = 1 });
                        Nozzles.Add(new Nozzle("left", NozzleRole.NodeCube, -step, 0, cz) { MaxConnections = int.MaxValue });
                        Nozzles.Add(new Nozzle("right", NozzleRole.NodeCube, +step, 0, cz) { MaxConnections = int.MaxValue });
                        Nozzles.Add(new Nozzle("back", NozzleRole.NodeCube, 0, -step, cz) { MaxConnections = int.MaxValue });
                        Nozzles.Add(new Nozzle("front", NozzleRole.NodeCube, 0, +step, cz) { MaxConnections = int.MaxValue });
                        Nozzles.Add(new Nozzle("top", NozzleRole.NodeCube, 0, 0, cz + step) { MaxConnections = int.MaxValue });
                        Nozzles.Add(new Nozzle("bottom", NozzleRole.NodeCube, 0, 0, cz - step) { MaxConnections = int.MaxValue });
                        break;
                    }
                case ObjectKind.TerminalPoint:
                    {
                        Nozzles.Add(new Nozzle("main", NozzleRole.TerminalMain, 0, 0, Height) { MaxConnections = int.MaxValue });
                        break;
                    }
                case ObjectKind.Cooler:
                case ObjectKind.Heater:
                    {
                        float Rs = R * 0.62f; float zcS = 1.0f * R;
                        var rIn = Kind == ObjectKind.Cooler ? NozzleRole.CoolerIn : NozzleRole.HeaterIn;
                        var rOut = Kind == ObjectKind.Cooler ? NozzleRole.CoolerOut : NozzleRole.HeaterOut;
                        Nozzles.Add(new Nozzle("in", rIn, -Rs, 0, zcS));
                        Nozzles.Add(new Nozzle("out", rOut, +Rs, 0, zcS));
                        break;
                    }
                case ObjectKind.Sensor:
                    {
                        Nozzles.Add(new Nozzle("in", NozzleRole.Generic, -R * 0.7f, 0, 1.0f * R));
                        Nozzles.Add(new Nozzle("out", NozzleRole.Generic, +R * 0.7f, 0, 1.0f * R));
                        break;
                    }
            }
        }

        public Nozzle FindNozzle(int nozzleId) => Nozzles?.Find(n => n.Id == nozzleId);

        /// <summary>
        /// v42 (замечание технолога п.3): охладитель/нагреватель — реверсная модель, вход допустим
        /// в любой порт. v45 (замечание п.3 повторно): «Вход» без «Выход» вводил оператора в
        /// заблуждение — поток универсальный, переименовано в «Штуцер 1 (Port 1)» / «Штуцер 2 (Port 2)».
        /// Цветовую маркировку НЕ вводим (решение пользователя). Остальные типы — прежние имена.
        /// </summary>
        public static string NozzleDisplayName(SceneObject owner, Nozzle nz)
        {
            if (owner == null || nz == null) return nz?.Name ?? "";
            if (owner.Kind == ObjectKind.Cooler || owner.Kind == ObjectKind.Heater)
            {
                if (nz.Role == NozzleRole.CoolerIn || nz.Role == NozzleRole.HeaterIn) return "Штуцер 1 (Port 1)";
                if (nz.Role == NozzleRole.CoolerOut || nz.Role == NozzleRole.HeaterOut) return "Штуцер 2 (Port 2)";
            }
            return nz.Name;
        }
        public Nozzle FindNozzleByName(string name) => Nozzles?.Find(n => string.Equals(n.Name, name, StringComparison.OrdinalIgnoreCase));

        public static void SyncNozzleIdCounters(IEnumerable<SceneObject> objects)
        {
            int max = 0;
            foreach (var o in objects) if (o.Nozzles != null) foreach (var n in o.Nozzles) if (n.Id > max) max = n.Id;
            Nozzle.ResetIdCounter(max + 1);
        }

        /// <summary>Единая синхронизация ВСЕХ id-счётчиков по сцене (ревью v15 У1.1):
        /// вызывается после дублирования/вставки/undo/удаления — статические счётчики
        /// SceneObject/SceneConnection/Nozzle не отстают от фактических Id сцены.</summary>
        public static void SyncAllIdCounters(IEnumerable<SceneObject> objects, IEnumerable<SceneConnection> connections)
        {
            int maxObj = 0, maxNoz = 0;
            foreach (var o in objects)
            {
                if (o.Id > maxObj) maxObj = o.Id;
                if (o.Nozzles != null) foreach (var n in o.Nozzles) if (n != null && n.Id > maxNoz) maxNoz = n.Id;
            }
            int maxConn = 0;
            if (connections != null) foreach (var c in connections) if (c != null && c.Id > maxConn) maxConn = c.Id;
            ResetIdCounter(maxObj + 1);
            SceneConnection.ResetIdCounter(maxConn + 1);
            Nozzle.ResetIdCounter(maxNoz + 1);
        }

        /// <summary>Перенумеровать штуцера объекта последовательными Id, начиная с startId
        /// (ревью v17 У1.3). Возвращает использованный максимум. Общий код дублирования (Ctrl+D)
        /// и вставки (Ctrl+V): раньше PasteSelected перенумеровывал, а DuplicateSelected нет —
        /// в сцене оставались дубли Id штуцеров (нарушение инварианта уникальности).</summary>
        /// <summary>v38: уникальное имя с учётом ФАКТИЧЕСКИХ имён сцены — счётчик NextName
        /// не видит пользовательских переименований («Tank-2» вручную → дубликат ломает
        /// DigitalTwin/NozzleList). Единый путь: MainForm.AddObject и CanvasControl.OnDragDrop.</summary>
        public static string NextUniqueName(string baseName, System.Collections.Generic.IEnumerable<SceneObject> existing)
        {
            if (string.IsNullOrEmpty(baseName)) return baseName;
            string name = baseName; int sfx = 2;
            while (existing != null && existing.Any(x => x != null && x.Name == name)) { name = baseName + "-" + sfx; sfx++; }
            return name;
        }

        public static int RenumberNozzleIds(SceneObject obj, int startId)
        {
            if (obj?.Nozzles == null) return startId;
            int next = startId;
            foreach (var nz in obj.Nozzles)
            {
                if (nz == null) continue;
                nz.Id = ++next;
            }
            return next;
        }

        public Tuple<float, float, float> GetPortOffset(string portId)
        {
            var nz = FindNozzleByName(portId);
            if (nz != null) return nz.GetLocalOffset(this);
            return Tuple.Create(0f, 0f, 0f);
        }

        public static string KindTitle(ObjectKind kind)
        {
            switch (kind)
            {
                case ObjectKind.Pump: return "Насос";
                case ObjectKind.Compressor: return "Компрессор";
                case ObjectKind.Ejector: return "Эжектор";
                case ObjectKind.Separator: return "Сепаратор";
                case ObjectKind.Column: return "Колонна";
                case ObjectKind.Node: return "Узел";
                case ObjectKind.TerminalPoint: return "Крайняя точка";
                case ObjectKind.Furnace: return "Печь";
                case ObjectKind.HeatExchanger: return "Теплообменник";
                case ObjectKind.Reactor: return "Реактор";
                case ObjectKind.Cooler: return "Охладитель";
                case ObjectKind.Heater: return "Нагреватель";
                case ObjectKind.Sensor: return "Датчик";
                case ObjectKind.Controller: return "Регулятор";
                case ObjectKind.CalcTerminal: return "Расч. терминал"; // w21 (п.129/120, замечание Димы 11:12: подпись выноски была «ёмкость»)
                default: return "Емкость";
            }
        }

        public static string NextName(ObjectKind kind)
        {
            int n; _kindCounters.TryGetValue(kind, out n); n++;
            _kindCounters[kind] = n;
            return KindTitle(kind) + "-" + n;
        }

        public static void SyncNameCounters(IEnumerable<SceneObject> objects)
        {
            _kindCounters.Clear();
            foreach (var o in objects)
            {
                if (string.IsNullOrEmpty(o.Name)) continue;
                foreach (ObjectKind k in Enum.GetValues(typeof(ObjectKind)))
                {
                    string prefix = KindTitle(k) + "-";
                    if (o.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    {
                        int n;
                        if (int.TryParse(o.Name.Substring(prefix.Length), out n))
                        {
                            int cur; _kindCounters.TryGetValue(k, out cur);
                            if (n > cur) _kindCounters[k] = n;
                        }
                    }
                }
            }
        }

        public float Radius => 0.9f + 0.35f * SizeLevel;

        public float DrawRadius
        {
            get
            {
                if (Kind == ObjectKind.Separator) return Radius * 0.45f;
                if (Kind == ObjectKind.TerminalPoint) return Radius * 0.42f;
                if (Kind == ObjectKind.Sensor) return Radius * 0.5f;
                return Radius;
            }
        }

        public VesselShape VesselShape { get; set; } = VesselShape.Vertical;
        public HeadType HeadShape { get; set; } = HeadType.Elliptical;
        public double VesselDiameter { get; set; } = 1.5;
        public double VesselLength { get; set; } = 3.0;
        // v55.0 (решение владельца): ручное задание объёма аппарата, м³. 0 = по геометрии.
        // Приоритет над геометрией (вертикальный/горизонтальный/сферический) во ВСЕХ расчётах.
        public double VolumeOverride { get; set; } = 0.0;

        public float Height
        {
            get
            {
                if (HeightOverride >= 0.05f) return HeightOverride;
                if (Kind == ObjectKind.Column) return (float)Math.Max(0.5, ColumnHeightM); // v56 (п.1)
                if (IsPhaseSeparator)
                {
                    if (VesselShape == VesselShape.Spherical) return (float)VesselDiameter;
                    if (VesselShape == VesselShape.Horizontal) return (float)VesselDiameter;
                    return (float)(VesselDiameter * 2.5);
                }
                switch (Kind)
                {
                    case ObjectKind.Pump: return 1.5f * (0.6f + 0.4f * SizeLevel);
                    case ObjectKind.Compressor: return 1.6f * (0.6f + 0.4f * SizeLevel);
                    case ObjectKind.Ejector: return 1.3f * (0.6f + 0.4f * SizeLevel);
                    case ObjectKind.TerminalPoint: return 0.9f * (0.7f + 0.3f * SizeLevel);
                    case ObjectKind.Furnace: return 2.4f * (0.6f + 0.4f * SizeLevel);
                    case ObjectKind.HeatExchanger: return 1.8f * (0.6f + 0.4f * SizeLevel);
                    case ObjectKind.Reactor: return (float)(VesselDiameter * 2.5);
                    case ObjectKind.Node: return 1.2f * (0.7f + 0.3f * SizeLevel);
                    case ObjectKind.Cooler: return 1.2f;
                    case ObjectKind.Heater: return 1.2f;
                    case ObjectKind.Sensor: return 1.6f * (0.7f + 0.3f * SizeLevel) * 0.5f;
                    case ObjectKind.Controller: return 1.0f;
                    default: return 1.9f * (0.6f + 0.4f * SizeLevel);
                }
            }
        }

        public double Volume
        {
            get
            {
                // v35 (ревью 1.5): реактор — объём по геометрии, а не фиксированные 10 м³.
                // v36 (ревью 11): вертикальный объём по фактической Height (учитывает
                // HeightOverride) — раньше видимый объём и расчётный расходились; правка
                // распространена и на ёмкости/сепараторы (pre-existing расхождение).
                if (IsPhaseSeparator || Kind == ObjectKind.Reactor)
                {
                    // v55.0: ручной объём аппарата имеет приоритет над геометрией
                    if (VolumeOverride > 0.01) return VolumeOverride;
                    if (VesselShape == VesselShape.Spherical) return Math.PI * Math.Pow(VesselDiameter / 2, 3) * 4 / 3;
                    // Для Horizontal Height = VesselDiameter («высота» визуала) — объём
                    // горизонтального цилиндра считается по VesselLength; согласовано с отрисовкой.
                    if (VesselShape == VesselShape.Horizontal) return Math.PI * Math.Pow(VesselDiameter / 2, 2) * VesselLength;
                    return Math.PI * Math.Pow(VesselDiameter / 2, 2) * Height;
                }
                return 10.0;
            }
        }

        public Color BodyColor => FillColor;
        public static Color DefaultFill(ObjectKind kind)
        {
            switch (kind)
            {
                case ObjectKind.Pump: return Color.FromArgb(70, 140, 190);
                case ObjectKind.Compressor: return Color.FromArgb(150, 60, 140);
                case ObjectKind.Ejector: return Color.FromArgb(60, 160, 160);
                case ObjectKind.Separator: return Color.FromArgb(130, 180, 140);
                case ObjectKind.Node: return Color.FromArgb(120, 128, 140);
                case ObjectKind.TerminalPoint: return Color.FromArgb(205, 55, 45);
                case ObjectKind.Furnace: return Color.FromArgb(155, 95, 65);
                case ObjectKind.HeatExchanger: return Color.FromArgb(100, 150, 175);
                case ObjectKind.Reactor: return Color.FromArgb(233, 196, 106);
                case ObjectKind.Cooler: return Color.FromArgb(100, 200, 255);
                case ObjectKind.Heater: return Color.FromArgb(255, 120, 100);
                case ObjectKind.Sensor: return Color.FromArgb(255, 215, 0);
                case ObjectKind.Controller: return Color.FromArgb(180, 100, 200);
                default: return Color.FromArgb(70, 130, 200);
            }
        }

        public double LocalResistance { get; set; } = 5.0;
        // v58.9.123 (В3, решение владельца): теплопередача к СРЕДЕ, Вт/(м2·К).
        // 10 = голая сталь на воздухе. UA = k*4.84*V^(2/3) (UaOf).
        // Ёмкость 1 м3 воды: τ = C/UA ≈ 24 ч. Ноль = потерь нет (изоляция).
        public double HeatLossCoeff { get; set; } = 10.0;
        public double HxKF { get; set; } = 5000.0;
        /// <summary>ПРАВКА 90 (П6б, решение владельца): объём ТРУБНОГО пространства ТО, м³ —
        /// физическая основа инерции наполнения/опорожнения (не константа в свойствах).
        /// Дефолт 0.5 — разумно для малого ТО.</summary>
        public double HxTubeVolume { get; set; } = 0.5;
        /// <summary>ПРАВКА 90 (П6б): объём МЕЖТРУБНОГО пространства ТО, м³.</summary>
        public double HxShellVolume { get; set; } = 0.5;
        /// <summary>ПРАВКА 90 (П6б, решение владельца): какое пространство — горячее. Конструктивно
        /// бывает и «горячее в трубах», и «горячее в межтрубном» — привязка hot/cold к tube/shell
        /// ЯВНАЯ, не угадывается. false (дефолт) = холодное в трубах, горячее в межтрубном.</summary>
        public bool HxTubeSideIsHot { get; set; } = false;
        // v58.9.64 (замечание Димы П6г): пользовательский признак прямоток/противоток.
        // null (дефолт) — авто по фактическим входам (как было); true/false — переопределение.
        public bool? HxCounterFlowOverride { get; set; } = null;
        /// <summary>R57-6 (ТЗ-Блок 2, «инерция тепловых аппаратов»): постоянная времени тепловой
        /// инерции теплообменника τ (с). Тепловые режимы переключаются по первому порядку
        /// dT/dt = (T_цель − T)/τ; τ = 0 — мгновенный режим (прежнее поведение, по умолчанию).</summary>
        public double HxThermalInertiaSeconds { get; set; } = 0.0;
        public double HxHotTemperature { get; set; } = double.NaN;
        public CompositionBasis CompBasis { get; set; } = CompositionBasis.MassPercent;
        public double NozzleOutFrac { get; set; } = 1.0;
        public double NozzleInFrac { get; set; } = 0.0;
        public double PumpMaxFlow { get; set; } = 100.0;
        public double PumpMaxDp { get; set; } = 3.0;
        public double PumpDutyPercent { get; set; } = 100.0; // v51: ЧРП — частотное регулирование (напор и подача масштабируются % частоты)
        public bool ThreePhase { get; set; } = false;        // v51: 3-фазный сепаратор — вода собирается в нижнем слое
        public List<double> WaterComposition { get; set; } = new List<double>(); // v51: состав водного слоя
        public double EjectorSuctionDpBar { get; set; } = 0.5; // v52: эжекция — подъём давления пассивной ветви, бар
        /// <summary>v55.14 (реестр п.42): КОЭФФИЦИЕНТ ЭЖЕКЦИИ K = q_пас/q_акт — паспортная величина
        /// струйного аппарата (реальные водоструйные/газовые эжекторы: 0.2–1.5; дефолт 1.0 —
        /// старые проекты не ограничиваются). Фундаментальное свойство: эжектор не может
        /// эжектировать больше, чем K·q_акт — энергия струи конечна.
        /// ПРАВКА 90 (П8в п.4, решение владельца): новый дефолт 0.2 (ожидаемый подсос 20 % от
        /// расхода рабочей среды). Сохранённые проекты НЕ затронуты: ProjectData держит 1.0.</summary>
        public double EjectorEntrainmentRatio { get; set; } = 0.2;
        /// <summary>v55.14 (реестр п.42): диаметр сопла активной струи, м (до п.42 — жёсткие
        /// 0.2 м на act-ребре; дефолт сохраняет прежнее поведение и эталоны v55.13).</summary>
        public double EjectorJetNozzleD { get; set; } = 0.2;
        /// <summary>ПРАВКА 90 (П8в п.11, решение владельца): пускатель эжектора. ВЫКЛ — ребро всаса
        /// пассивно (dpMax=0, как у остановленного насоса): эжектор не сосёт.</summary>
        public bool EjectorRunning { get; set; } = true;
        /// <summary>ПРАВКА 90 (П8в п.10, решение владельца): предельное противодавление на выходе,
        /// бар (абс.). Выше — эжектор перестаёт сосать. 0 = не задано (сорыв только по ΔP всаса,
        /// прежняя семантика п.24).</summary>
        public double EjectorMaxBackpressureBar { get; set; } = 0.0;
        /// <summary>ПРАВКА 90 (П8в п.12, решение владельца): фазовый запрет — жидкость на всасе
        /// (β&lt;0.5 по штатному flash) блокирует эжекцию. ВКЛ по умолчанию — прежняя семантика П9е.</summary>
        public bool EjectorForbidLiquid { get; set; } = true;
        /// <summary>ПРАВКА 90 (П8в п.6-9, решение владельца): ЗАДЕЛ ПОД ПОЛНУЮ МОДЕЛЬ СРЫВА —
        /// в расчёте пока НЕ участвуют (хранение и показ). Пункт 6: площадь горловины, м².</summary>
        public double EjectorThroatAreaM2 { get; set; } = 0.0;
        /// <summary>ПРАВКА 90 (П8в п.7): КПД сопла — задел, в расчёте не участвует.</summary>
        public double EjectorNozzleEff { get; set; } = 0.95;
        /// <summary>ПРАВКА 90 (П8в п.8): КПД диффузора — задел, в расчёте не участвует.</summary>
        public double EjectorDiffuserEff { get; set; } = 0.85;
        /// <summary>ПРАВКА 90 (П8в п.9): максимальный коэффициент инжекции — задел, в расчёте
        /// не участвует. 0 = не задано.</summary>
        public double EjectorMaxEntrainmentRatio { get; set; } = 0.0;
        /// <summary>v55.17 (реестр п.110, замечание Димы): кривая ЧРП — «Линейная» (совместимость
        /// со старыми проектами) или «Реалистичная»: 0–20 % ≈ мёртвая зона (~2 %), 20–40 %
        /// мягкий старт, 40–100 % рабочий диапазон (степенная маппировка (max(0,d−15)/85)^1.35).</summary>
        public string PumpDutyCurve { get; set; } = "Линейная";
        /// <summary>v26: задание давления на выходе насоса, бар (справочное начальное условие;
        /// фактический напор считается по характеристике Q–ΔP).</summary>
        public double PumpOutletPressureBar { get; set; } = 0.0;
        /// <summary>v34: пускатель насоса. Включён — работает по характеристике Q–ΔP;
        /// выключен — работает как жёсткий обратный клапан (напор 0, поток только в прямом направлении).</summary>
        public bool PumpRunning { get; set; } = true;
        /// <summary>v45: транзиентный флаг «выключен работающий насос» — следующий тик делает
        /// гидравлический перезапуск (сброс тёплых P/Q в SimulationState). Не сериализуется.
        /// Причина: лог #4/#26/#29–30/#36 — после останова сеть «замерзала» в старых расходах.</summary>
        public bool PumpColdResetPending { get; set; } = false;
        /// <summary>v34: минимально допустимое давление на всасе, бар (абс.). Если давление всаса
        /// проваливается ниже — разрыв струи: подача плавно гасится до нуля (кавитационный кламп).</summary>
        public double PumpCavPressureBar { get; set; } = 0.0;
        /// <summary>v35: нижний предел напора насоса при перегрузке, % от максимального напора.
        /// При расходе выше qMax напор падает по квадратичной характеристике H(q)=H0·(1−(q/qMax)²),
        /// но не глубже −PumpMinHeadPct%·H0 («проротация» без превращения насоса в редуцирующий клапан).
        /// 1% (дефолт) — подача практически не превышает максимальную по характеристике.</summary>
        public double PumpMinHeadPct { get; set; } = 1.0;
        // v55.7 (реестр п.23): NPSH — опция кривой требуемого подпора на всасе.
        // NPSHr(Q) = Base + K·Q² (м, Q в м³/ч); NPSHa = (p_всаса − Psat)/(ρ·g); NPSHa < NPSHr — кавитация.
        public bool PumpNpshtEnabled { get; set; } = false;
        public double PumpNpshtBaseM { get; set; } = 2.0;
        public double PumpNpshtCurveK { get; set; } = 0.05;
        public double DeltaT { get; set; } = 10.0;
        /// <summary>v34 (замечание технолога): режим задания тепла у нагревателя/охладителя:
        /// true — мощностью Q (кВт): ΔT = Q/(ṁ·cp), зависит от расхода и потенциала источника;
        /// false — фиксированная ΔT (прежнее поведение, сохраняется для совместимости старых проектов).</summary>
        public bool UsePowerMode { get; set; } = false;
        /// <summary>v34: тепловая мощность нагревателя (кВт) / номинальная холодопроизводительность охладителя (кВт).</summary>
        public double PowerKw { get; set; } = 0.0;
        /// <summary>v34: нагрузка охладителя по теплосъёму, 0–100 % (вентилятор/шибера АВО).</summary>
        public double LoadPercent { get; set; } = 100.0;

        /// <summary>v47: тенденция уровня за последний тик (+1 набор / −1 спад / 0 стоит) —
        /// для выноски ёмкости. Обновляется расчётом при «ёмкости=вкл», иначе 0.</summary>
        public double LevelTrend { get; set; } = 0.0;

        public double LiquidLevel { get; set; } = 0.5;
        /// <summary>v55.1 (реестр п.71): уровень воды как доля объёма [0..1]. Для вертикальной
        /// ёмкости совпадает с высотной долей; для ГОРИЗОНТАЛЬНОЙ — пока скаляр без истинного V↔h
        /// (реестр п.70, v55.2): и отрисовка, и расчёт используют одну и ту же долю, физической
        /// ошибки нет, но столб воды считается «вертикальной» моделью. Документируется для оператора.</summary>
        public double WaterLevel { get; set; } = 0.0;
        public double HcLevel { get; set; } = 1.0;

        /// <summary>v55.2 (Дима З3, реестр п.80): постоянная времени тепловой инерции змеевика
        /// печи, с. Дефолт 20; допуск 10–30. UI — в редакторе печи.</summary>
        public double FurnaceTauSeconds { get; set; } = 20.0;

        public List<ReactorReaction> Reactions { get; set; } = new List<ReactorReaction>();

        // === Спринт 7: селектор модели реактора =================================
        /// <summary>Модель реактора: "CSTR" — ячейка полного смешения (по умолчанию), "PFR" — plug-flow с подшагами.</summary>
        public string ReactorModel { get; set; } = "CSTR";
        /// <summary>Число подшагов PFR за тик (1–500; n→∞ даёт точное 1−exp(−k·Δt) для первого порядка).</summary>
        public int ReactorSteps { get; set; } = 10;
        /// <summary>v55.5 (реестр п.26): авто-подбор числа подшагов PFR (опция, дефолт ВЫКЛ):
        /// целевой критерий k·Δt_sub ≤ 0.1 — число подшагов доводится до k·Δt/0.1 (кламп 500).</summary>
        public bool ReactorAutoSteps { get; set; } = false;
        // ========================================================================

        public SceneObject Clone(bool keepSensorHistory = false)
        {
            var copy = (SceneObject)this.MemberwiseClone();
            copy.Composition = this.Composition != null ? new List<double>(this.Composition) : new List<double>();
            // Скрытые разделы подписи — глубокая копия (иначе Undo/копипаст потеряет скрытие)
            copy.HiddenLabelParts = this.HiddenLabelParts != null ? new List<string>(this.HiddenLabelParts) : new List<string>();
            // v24 (оптимизация): история датчика в клон не копируется — её читают только живые
            // объекты (UpdateSensorHistories, отчёт, график). Воркеру и копипасту она не нужна:
            // клонирование до 200 значений на каждый датчик на каждом тике — лишние аллокации.
            // v35 (ревью 1.9): история датчика по умолчанию не копируется (воркер/копипаст —
            // как в v24), но для UNDO-снимков (SnapshotState) история сохраняется — иначе любой
            // Undo обнулял графики датчиков.
            copy.SensorHistory = keepSensorHistory && this.SensorHistory != null
                ? new List<double>(this.SensorHistory) : new List<double>();
            copy.RelaxedValue = this.RelaxedValue;
            copy.VaporComposition = this.VaporComposition != null ? new List<double>(this.VaporComposition) : new List<double>();
            copy.LiquidComposition = this.LiquidComposition != null ? new List<double>(this.LiquidComposition) : new List<double>();
            // Null-guard'ы (ревью v13 п.1): повреждённый JSON может дать null в коллекциях — Clone не должен падать
            copy.Nozzles = this.Nozzles != null ? this.Nozzles.Where(n => n != null).Select(n => n.Clone()).ToList() : new List<Nozzle>();
            copy.Reactions = this.Reactions != null
                ? this.Reactions.Where(r => r != null).Select(r => new ReactorReaction { FromIndex = r.FromIndex, ToIndex = r.ToIndex, Equation = r.Equation, XMax = r.XMax, NuFrom = r.NuFrom, NuTo = r.NuTo, ArrA = r.ArrA, Ea = r.Ea, Order = r.Order, DHr = r.DHr, RatePerHour = r.RatePerHour }).ToList()
                : new List<ReactorReaction>();
            
            // v37 (ревью 16): единый клон через FurnaceConfig.Clone() — добавление поля в
            // FurnaceConfig больше не требует синхронной правки SceneObject.Clone.
            // v56 (п.1): колонна — глубокая копия тарелок и подключений
            copy.ColumnTrayStates = this.ColumnTrayStates != null
                ? this.ColumnTrayStates.Where(x => x != null).Select(x => new ColumnTrayData
                {
                    Index = x.Index, PressureBar = x.PressureBar, TemperatureC = x.TemperatureC,
                    LiquidMass = x.LiquidMass, VaporMass = x.VaporMass,
                    LiquidComposition = x.LiquidComposition != null ? new List<double>(x.LiquidComposition) : new List<double>(),
                    VaporComposition = x.VaporComposition != null ? new List<double>(x.VaporComposition) : new List<double>(),
                    LevelFrac = x.LevelFrac
                }).ToList() : new List<ColumnTrayData>();
            copy.ColumnFlows = this.ColumnFlows != null
                ? this.ColumnFlows.Where(x => x != null).Select(x => new ColumnFlowSpec { Role = x.Role, StageIndex = x.StageIndex, NozzleId = x.NozzleId, Name = x.Name }).ToList()
                : new List<ColumnFlowSpec>();
            // v57/58 (реестр п.120): терминал — глубокая копия портов/параметров/выражений
            copy.TerminalPorts = this.TerminalPorts != null
                ? this.TerminalPorts.Where(x => x != null).Select(x => new TerminalPortSpec { Name = x.Name, IsInput = x.IsInput, Units = x.Units, Kind = x.Kind }).ToList()
                : new List<TerminalPortSpec>();
            copy.TerminalParams = this.TerminalParams != null
                ? this.TerminalParams.Where(x => x != null).Select(x => new BMethodParam { Name = x.Name, Value = x.Value, Units = x.Units, Min = x.Min, Max = x.Max }).ToList()
                : new List<BMethodParam>();
            copy.TerminalMethodExprs = this.TerminalMethodExprs != null
                ? this.TerminalMethodExprs.Where(x => x != null).Select(x => new BMethodExpr { Output = x.Output, Expression = x.Expression, Comment = x.Comment }).ToList()
                : new List<BMethodExpr>();
            copy.TerminalMethodErrors = this.TerminalMethodErrors != null ? new List<string>(this.TerminalMethodErrors) : new List<string>();
            copy.TerminalPortValues = this.TerminalPortValues != null
                ? this.TerminalPortValues.Where(x => x != null).Select(x => new TerminalPortValue { PortName = x.PortName, P = x.P, T = x.T, Q = x.Q, Comp = x.Comp != null ? new List<double>(x.Comp) : null }).ToList()
                : new List<TerminalPortValue>();
            copy.TerminalReverseAlarm = this.TerminalReverseAlarm;
            copy.TerminalReversePorts = this.TerminalReversePorts != null ? new List<string>(this.TerminalReversePorts) : new List<string>();
            copy.TerminalParamOverrides = this.TerminalParamOverrides != null
                ? this.TerminalParamOverrides.Where(x => x != null && !string.IsNullOrWhiteSpace(x.Name)).Select(x => new TerminalParamOverride { Name = x.Name, Value = x.Value }).ToList()
                : new List<TerminalParamOverride>();
            copy.TerminalMethodVersion = this.TerminalMethodVersion ?? "";
            copy.TerminalMethodHistory = this.TerminalMethodHistory != null
                ? this.TerminalMethodHistory.Where(x => x != null).Select(x => new BMethodHistoryEntry { Version = x.Version, Date = x.Date, Note = x.Note }).ToList()
                : new List<BMethodHistoryEntry>();
            copy.FurnaceConfig = this.FurnaceConfig?.Clone();
            return copy;
        }
    }

    public class ReactorReaction
    {
        public int FromIndex { get; set; }
        public int ToIndex { get; set; }
        public string Equation { get; set; } = "0.5";
        public double XMax { get; set; } = 1.0;
        /// <summary>v58.9.83 (П4): скорость реакции k [1/ч]. 0 — прежний формат.</summary>
        public double RatePerHour { get; set; } = 0.0;
        // === Спринт 4: стехиометрия и кинетика =================================
        /// <summary>Стехиометрический коэффициент исходного компонента ν_A (1 = как раньше).</summary>
        public double NuFrom { get; set; } = 1.0;
        /// <summary>Стехиометрический коэффициент продукта ν_B (0 — реакция без продукта, распад).</summary>
        public double NuTo { get; set; } = 1.0;
        /// <summary>Предэкспонент Аррениуса k0 [1/с] при концентрации в кмоль/м3 (0 — кинетика по Equation).</summary>
        public double ArrA { get; set; } = 0.0;
        /// <summary>Энергия активации Ea [кДж/моль] (действует при ArrA > 0).</summary>
        public double Ea { get; set; } = 0.0;
        /// <summary>Порядок реакции по исходному компоненту (1 — первый порядок).</summary>
        public double Order { get; set; } = 1.0;
        /// <summary>Тепловой эффект DHr [кДж/кмоль] (>0 — экзотермия, нагрев ячейки).</summary>
        public double DHr { get; set; } = 0.0;
        // =======================================================================
        /// <summary>Реакция использует честную кинетику/стехиометрию (мольный путь).</summary>
        // v58.9.93 (П4): скорость в 1/ч считается мольным путём (блок v58.9.90),
        // поэтому она обязана включать мольный маршрут. Дефолт поля 0 —
        // существующие сцены не затронуты.
        public bool UsesMolePath => (ArrA > 0 && Ea > 0) || RatePerHour > 0 || Math.Abs(NuFrom - 1.0) > 1e-9 || Math.Abs(NuTo - 1.0) > 1e-9;
    }

    public class FurnaceConfig
    {
        public const int MaxFlows = 8;
        public bool UseSelfAspiratingBurners { get; set; } = true;
        public bool HasFuelGas { get; set; } = false;
        /// <summary>Внутренняя подача топлива [нм³/ч] при отсутствии подключённой топливной линии (0 = только внешняя линия). Ревью п.2.5.</summary>
        public double FuelFlowNm3h { get; set; } = 0.0;
        public double Efficiency { get; set; } = 0.75;
        /// <summary>v2.3-w18 (127 ч.2а, решение владельца 18.11): сопротивление горелки ζ
        /// (безразмерное, типовые 200–5000; 0 = прежнее поведение — «идеальная» граница).
        /// Вносится как ζ-член в сопротивление рёбер, входящих в топливный штуцер печи:
        /// R += LocalResistanceToR(ζ, ρ, D) — расход ограничен горелкой, а не только краном.</summary>
        public double FuelNozzleZeta { get; set; } = 0.0;
        public List<FurnaceFlow> Flows { get; set; } = new List<FurnaceFlow>();

        /// <summary>Глубокая копия (ревью v17 У1.4): редактор печи откатывается к снимку
        /// при закрытии без «Сохранить» — копия не делит списки с оригиналом.</summary>
        public FurnaceConfig Clone()
        {
            return new FurnaceConfig
            {
                UseSelfAspiratingBurners = this.UseSelfAspiratingBurners,
                HasFuelGas = this.HasFuelGas,
                FuelFlowNm3h = this.FuelFlowNm3h,
                Efficiency = this.Efficiency,
                FuelNozzleZeta = this.FuelNozzleZeta, // v2.3-w18 (127а)
                Flows = this.Flows?.Select(f => f != null ? f.Clone() : new FurnaceFlow()).ToList() ?? new List<FurnaceFlow>() // v44 (аудит): null-элемент Flows → дефолт (повреждённый JSON), тест Clone_NullListElements
            };
        }
    }

    public class FurnaceFlow
    {
        public string Name { get; set; } = "Поток-1";
        public bool ThroughConvection { get; set; } = true;
        public bool ThroughRadiation { get; set; } = true;
        public double ConvectionArea { get; set; } = 10.0;
        public double RadiationArea { get; set; } = 10.0;
        public double CoilDiameter { get; set; } = 0.1;

        public FurnaceFlow Clone()
        {
            return new FurnaceFlow
            {
                Name = this.Name,
                ThroughConvection = this.ThroughConvection,
                ThroughRadiation = this.ThroughRadiation,
                ConvectionArea = this.ConvectionArea,
                RadiationArea = this.RadiationArea,
                CoilDiameter = this.CoilDiameter
            };
        }
    }
}

    /// <summary>v56 (реестр п.1): состояние одной тарелки колонны.</summary>
    public class ColumnTrayData
    {
        public int Index { get; set; }
        public double PressureBar { get; set; }
        public double TemperatureC { get; set; }
        public double LiquidMass { get; set; }
        public double VaporMass { get; set; }
        public List<double> LiquidComposition { get; set; }
        public List<double> VaporComposition { get; set; }
        public double LevelFrac { get; set; }
    }

    /// <summary>v56 (реестр п.1): точка подключения внешнего потока к колонне (HYSYS-стиль Connections).</summary>
    public class ColumnFlowSpec
    {
        public string Role { get; set; } = "Feed"; // Feed / Reflux / Distillate / Bottom / OverheadVapor
        public int StageIndex { get; set; }
        public int NozzleId { get; set; }
        public string Name { get; set; } = "";
    }

    /// <summary>v57 (реестр п.120, Т1): порт расчётного терминала — заявлен ФАЙЛОМ метода
    /// (.bmethod манифест, Т2); BUDcad порты не редактирует.</summary>
    public class TerminalPortSpec
    {
        public string Name { get; set; } = "";
        public bool IsInput { get; set; } // true — вход, false — выход
        public string Units { get; set; } = "";
        public string Kind { get; set; } = "Q"; // Q/T/P/... — тип величины
    }

    /// <summary>v60 (реестр п.120, полный Т3): расчётные величины порта терминала (последний тик).
    /// Q — фактический расход по связи (м³/ч, со знаком); P/T — применённые к границе (для out-портов —
    /// вычисленные методом; для in-портов — P/T объекта).</summary>
    /// <summary>v62 (R3): переопределённое значение параметра экземпляра терминала. Если задано —
    /// TerminalEngine использует его вместо значения метода; валидация min/max — по методу.</summary>
    public class TerminalParamOverride
    {
        public string Name { get; set; } = "";
        public double Value { get; set; }
    }

    public class TerminalPortValue
    {
        public string PortName { get; set; } = "";
        public double P { get; set; }
        public double T { get; set; }
        public double Q { get; set; }
        // v61 (R1): вычисленный выходной состав (Y1..Y40, нормированный); null — не назначен
        // (граница использует состав объекта терминала)
        public List<double> Comp { get; set; }
    }



