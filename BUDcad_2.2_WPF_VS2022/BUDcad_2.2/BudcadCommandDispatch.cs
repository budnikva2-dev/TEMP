
// ============================================================================
// BUDcad 2.2 — BudcadCommandDispatch.cs (v58.9.174, ЗАДАЧА F)
// ЕДИНЫЙ COMMAND-DISPATCH: один слой исполнения команд, который вызывают и UI,
// и headless-CLI, и локальный API-сервер — «одна истина команд» (ТЗ 5A).
//
// Архитектура:
//   BudcadApiScene — сцена-контейнер HEADLESS (объекты/связи/настройки/состояние),
//     тот же типовой набор, что в тестах и CanvasControl: List<SceneObject>,
//     List<SceneConnection>, HydraulicSettings, SimulationState.
//   Реестр команд: Dictionary<string, BudcadCommand>; BudcadCommand = (name, help,
//     handler). Команда получает JObject-подобный словарь (простые типы) и отвечает
//     BudcadApiResponse { ok, data, error{code,message} }.
//   Сериализация JSON — System.Text.Json (в net8 встроен, без новых пакетов).
//
// БЕЗОПАСНОСТЬ (ТЗ 5A): команды выполняют расчётно-файловые действия над СЦЕНОЙ
// в памяти; сетевых вызовов наружу НЕТ; каноны/гейты/пороги изменить через
// dispatch НЕЛЬЗЯ — таких команд в реестре просто нет (инвариант слоя).
// ============================================================================
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace TechScheme.Api
{
    /// <summary>Ответ команды: ok/data или error{code,message}. Сериализуется в JSON как есть.</summary>
    public sealed class BudcadApiResponse
    {
        public bool ok { get; set; }
        public object data { get; set; }
        public BudcadApiError error { get; set; }
        public static BudcadApiResponse Ok(object data) => new BudcadApiResponse { ok = true, data = data };
        public static BudcadApiResponse Err(string code, string message) => new BudcadApiResponse { ok = false, error = new BudcadApiError { code = code, message = message } };
    }
    public sealed class BudcadApiError { public string code { get; set; } public string message { get; set; } }

    /// <summary>HEADLESS-сцена: контейнер, над которым работают команды dispatch.
    /// В UI-режиме MainForm подключает ЖИВЫЕ списки канваса (одна истина сцены).</summary>
    public sealed class BudcadApiScene
    {
        public List<SceneObject> Objects = new List<SceneObject>();
        public List<SceneConnection> Connections = new List<SceneConnection>();
        public HydraulicSettings Settings = new HydraulicSettings { SimMode = true, DynamicCapacity = true, PipeInventory = true, TimeStepSeconds = 1.0 };
        public SimulationState State = new SimulationState();
        public bool SimulationRunning { get; set; } // headless: фактически = «состояние живо»
        public string ProjectPath { get; set; }

        /// <summary>v58.9.174: UI-хост — команды работают над живой сценой канваса.
        /// Settings/State подменяются на UI-экземпляры (одна истина настроек).</summary>
        public static BudcadApiScene Wrap(List<SceneObject> objects, List<SceneConnection> connections, HydraulicSettings settings, SimulationState state)
            => new BudcadApiScene { Objects = objects, Connections = connections, Settings = settings, State = state };

        /// <summary>Экспорт сцены в ProjectData (объекты/связи + базовые гидронастройки).
        /// v58.9.174: маппинг минимальный (Kind/Name/XY/Pressure/T/Composition/Pump-поля/уровни) —
        /// тот же набор, что читает ProjectSerializer.Load в UI; визуальные поля не переносятся.</summary>
        public ProjectData ToProjectData()
        {
            var pd = new ProjectData();
            pd.Objects = Objects.Select(o => new ObjectData
            {
                Id = o.Id, Kind = (int)o.Kind, Name = o.Name, X = o.X, Y = o.Y,
                Pressure = o.Pressure, Temperature = o.Temperature,
                Composition = new List<double>(o.Composition),
                LiquidLevel = o.LiquidLevel, WaterLevel = o.WaterLevel, GasPressure = (o.GasPressure > 0 ? (double?)o.GasPressure : null),
                PumpMaxFlow = o.PumpMaxFlow, PumpMaxDp = o.PumpMaxDp, PumpRunning = o.PumpRunning,
                HxKF = o.HxKF, VesselDiameter = o.VesselDiameter, HeightOverride = o.HeightOverride,
            }).ToList();
            pd.Connections = Connections.Select(c => new ConnectionData
            {
                Id = c.Id, FromId = c.FromId, ToId = c.ToId, FromPort = c.FromPort, ToPort = c.ToPort,
                Diameter = c.Diameter, Length = c.Length, FrictionFactor = c.FrictionFactor,
            }).ToList();
            pd.Hydraulics = new HydraulicsData
            {
                MaxNewtonIterations = Settings.MaxIterations,
                ConvergenceTolerance = Settings.Tolerance,
                RelaxationFactor = Settings.RelaxationFactor,
                DynamicCapacity = Settings.DynamicCapacity,
                PipeInventory = Settings.PipeInventory,
                UsePR = Settings.UsePR,
            };
            return pd;
        }
        public void LoadFrom(ProjectData pd)
        {
            Objects.Clear(); Connections.Clear();
            foreach (var od in pd.Objects ?? new List<ObjectData>())
            {
                var o = new SceneObject { Kind = (ObjectKind)od.Kind, Name = od.Name, X = od.X, Y = od.Y, Pressure = od.Pressure, Temperature = od.Temperature };
                o.Composition = new List<double>(od.Composition ?? new List<double>());
                o.LiquidLevel = od.LiquidLevel; o.WaterLevel = od.WaterLevel; o.GasPressure = od.GasPressure ?? 1.0;
                o.PumpMaxFlow = od.PumpMaxFlow; o.PumpMaxDp = od.PumpMaxDp; o.PumpRunning = od.PumpRunning;
                o.HxKF = od.HxKF; o.VesselDiameter = od.VesselDiameter; o.HeightOverride = (float)od.HeightOverride;
                o.EnsureDefaultNozzles();
                Objects.Add(o);
            }
            foreach (var cd in pd.Connections ?? new List<ConnectionData>())
                Connections.Add(new SceneConnection { FromId = cd.FromId, ToId = cd.ToId, FromPort = cd.FromPort, ToPort = cd.ToPort, Diameter = cd.Diameter, Length = cd.Length, FrictionFactor = cd.FrictionFactor });
            if (pd.Hydraulics != null)
            {
                Settings.MaxIterations = pd.Hydraulics.MaxNewtonIterations;
                Settings.Tolerance = pd.Hydraulics.ConvergenceTolerance;
                Settings.RelaxationFactor = pd.Hydraulics.RelaxationFactor;
                Settings.DynamicCapacity = pd.Hydraulics.DynamicCapacity;
                Settings.PipeInventory = pd.Hydraulics.PipeInventory;
                Settings.UsePR = pd.Hydraulics.UsePR;
            }
            State = new SimulationState();
        }
    }

    /// <summary>Дескриптор команды реестра.</summary>
    public sealed class BudcadCommand
    {
        public string Name;
        public string Help;
        public Func<BudcadApiScene, JsonElement, BudcadApiResponse> Handler;
    }

    /// <summary>v58.9.174 (ЗАДАЧА F): единый dispatch. UI и агенты вызывают ОДНИ команды.</summary>
    public static class BudcadCommandDispatch
    {
        static readonly Dictionary<string, BudcadCommand> _commands = new Dictionary<string, BudcadCommand>(StringComparer.OrdinalIgnoreCase);
        public static IReadOnlyDictionary<string, BudcadCommand> Commands => _commands;

        static BudcadCommandDispatch() => RegisterAll();

        /// <summary>Главная точка: исполнить команду по имени над сценой.</summary>
        public static BudcadApiResponse Execute(BudcadApiScene scene, string commandName, JsonElement args)
        {
            if (scene == null) return BudcadApiResponse.Err("SCENE_NULL", "сцена не инициализирована");
            if (string.IsNullOrWhiteSpace(commandName)) return BudcadApiResponse.Err("NO_COMMAND", "имя команды пусто");
            if (!_commands.TryGetValue(commandName, out var cmd))
                return BudcadApiResponse.Err("UNKNOWN_COMMAND", "неизвестная команда: " + commandName + " (реестр: " + string.Join(", ", _commands.Keys.OrderBy(k => k)) + ")");
            try { return cmd.Handler(scene, args); }
            catch (Exception ex) { return BudcadApiResponse.Err("COMMAND_FAILED", cmd.Name + ": " + ex.Message); }
        }

        /// <summary>Разбор строки JSON-запроса {«command»: «...», «args»: {...}} и исполнение.</summary>
        public static BudcadApiResponse ExecuteJson(BudcadApiScene scene, string jsonRequest)
        {
            if (string.IsNullOrWhiteSpace(jsonRequest)) return BudcadApiResponse.Err("EMPTY_REQUEST", "пустой запрос");
            JsonDocument doc;
            try { doc = JsonDocument.Parse(jsonRequest); }
            catch (Exception ex) { return BudcadApiResponse.Err("BAD_JSON", "запрос не является JSON: " + ex.Message); }
            using (doc)
            {
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object) return BudcadApiResponse.Err("BAD_REQUEST", "корень запроса должен быть объектом");
                if (!root.TryGetProperty("command", out var cmdEl) || cmdEl.ValueKind != JsonValueKind.String)
                    return BudcadApiResponse.Err("NO_COMMAND", "нет поля \"command\"");
                var args = root.TryGetProperty("args", out var argsEl) ? argsEl : (JsonElement?)null;
                return Execute(scene, cmdEl.GetString(), args ?? JsonDocument.Parse("{}").RootElement);
            }
        }

        static void Add(string name, string help, Func<BudcadApiScene, JsonElement, BudcadApiResponse> h)
            => _commands[name] = new BudcadCommand { Name = name, Help = help, Handler = h };

        static void RegisterAll()
        {
            // ---- сцена / проект -------------------------------------------------
            Add("scene.new", "новая пустая сцена (сброс объектов/связей/состояния)",
                (s, a) => { s.Objects.Clear(); s.Connections.Clear(); s.State = new SimulationState(); s.ProjectPath = null; s.SimulationRunning = false; return BudcadApiResponse.Ok(new { objects = 0, connections = 0 }); });
            Add("scene.load", "загрузить проект из файла {\"path\":\"...budproj\"}",
                (s, a) =>
                {
                    var path = a.GetProperty("path").GetString();
                    if (!File.Exists(path)) return BudcadApiResponse.Err("FILE_NOT_FOUND", "файл не найден: " + path);
                    s.LoadFrom(ProjectSerializer.Load(path));
                    s.ProjectPath = path;
                    return BudcadApiResponse.Ok(new { path = path, objects = s.Objects.Count, connections = s.Connections.Count });
                });
            Add("scene.save", "сохранить проект в файл {\"path\":\"...\"} (path необязателен — берётся путь загрузки)",
                (s, a) =>
                {
                    var path = (a.TryGetProperty("path", out var p) && p.ValueKind == JsonValueKind.String) ? p.GetString() : s.ProjectPath;
                    if (string.IsNullOrEmpty(path)) return BudcadApiResponse.Err("NO_PATH", "не задан путь (нет path и нет пути загрузки)");
                    ProjectSerializer.Save(path, s.ToProjectData());
                    s.ProjectPath = path;
                    return BudcadApiResponse.Ok(new { path = path });
                });
            Add("scene.stats", "сводка сцены: объекты по типам, связи",
                (s, a) => BudcadApiResponse.Ok(new
                {
                    objects = s.Objects.Count,
                    connections = s.Connections.Count,
                    byKind = s.Objects.GroupBy(o => o.Kind).ToDictionary(g => g.Key.ToString(), g => g.Count()),
                    simulationTime = s.State.SimulationTime,
                    tickCount = s.State.TickCount,
                    running = s.SimulationRunning,
                }));

            // ---- объекты / связи ------------------------------------------------
            Add("object.add", "добавить объект {\"kind\":\"Tank\",\"name\":\"Т1\",\"x\":0,\"y\":0, ...опционально: volume|vesselDiameter|heightOverride|liquidLevel|gasPressure|temperature|pressure|composition{Имя:доля}}",
                (s, a) =>
                {
                    if (!a.TryGetProperty("kind", out var kEl) || !Enum.TryParse<ObjectKind>(kEl.GetString(), true, out var kind))
                        return BudcadApiResponse.Err("BAD_KIND", "нет/неизвестный kind (ожидается: Tank, Pump, Separator, Node, TerminalPoint, Furnace, HeatExchanger, Reactor, Cooler, Heater, Sensor, Controller, Compressor, Ejector, Column, CalcTerminal)");
                    var o = new SceneObject { Kind = kind, Name = a.TryGetProperty("name", out var n) ? n.GetString() : ("Объект-" + (s.Objects.Count + 1)) };
                    if (a.TryGetProperty("x", out var x)) o.X = (float)x.GetDouble();
                    if (a.TryGetProperty("y", out var y)) o.Y = (float)y.GetDouble();
                    if (a.TryGetProperty("vesselDiameter", out var vd)) o.VesselDiameter = vd.GetDouble();
                    if (a.TryGetProperty("heightOverride", out var ho)) o.HeightOverride = (float)ho.GetDouble();
                    if (a.TryGetProperty("liquidLevel", out var ll)) o.LiquidLevel = ll.GetDouble();
                    if (a.TryGetProperty("gasPressure", out var gp)) o.GasPressure = gp.GetDouble();
                    if (a.TryGetProperty("temperature", out var tp)) o.Temperature = tp.GetDouble();
                    if (a.TryGetProperty("pressure", out var pr)) o.Pressure = pr.GetDouble();
                    if (a.TryGetProperty("pumpRunning", out var run)) o.PumpRunning = run.GetBoolean();
                    if (a.TryGetProperty("pumpMaxFlow", out var pmf)) o.PumpMaxFlow = pmf.GetDouble();
                    if (a.TryGetProperty("pumpMaxDp", out var pmd)) o.PumpMaxDp = pmd.GetDouble();
                    if (a.TryGetProperty("hxKF", out var kf)) o.HxKF = kf.GetDouble();
                    o.EnsureDefaultNozzles();
                    // v58.9.174-ред.2 (тест FullLifecycle): Tank/Separator БЕЗ явных штуцеров получают
                    // дефолт «in» (0.3) / «out» (0.05) — как в тестах-эталонах V47; EnsureDefaultNozzles
                    // для сосудов штюцеров НЕ создаёт (switch без case Tank — связь вешать не на что).
                    if ((o.Kind == ObjectKind.Tank || o.Kind == ObjectKind.Separator || o.Kind == ObjectKind.Reactor) && (o.Nozzles == null || o.Nozzles.Count == 0))
                    {
                        o.Nozzles.Add(new Nozzle("in", NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 180, HeightFrac = 0.3 });
                        o.Nozzles.Add(new Nozzle("out", NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = 0.05 });
                    }
                    // v58.9.174-ред.2: явные штуцеры из аргумента nozzles: [{name,heightFrac,angleDeg,diameter}]
                    if (a.TryGetProperty("nozzles", out var nzEl) && nzEl.ValueKind == JsonValueKind.Array)
                        foreach (var nz in nzEl.EnumerateArray())
                        {
                            var nzn = nz.TryGetProperty("name", out var nname) ? nname.GetString() : ("nz" + (o.Nozzles.Count + 1));
                            var nzh = nz.TryGetProperty("heightFrac", out var nhf) ? nhf.GetDouble() : 0.5;
                            var nza = nz.TryGetProperty("angleDeg", out var nad) ? nad.GetDouble() : 0.0;
                            var nzd = nz.TryGetProperty("diameter", out var ndd) ? ndd.GetDouble() : 0.1;
                            o.Nozzles.Add(new Nozzle(nzn, nza, nzh, nzd) { PositionMode = NozzlePositionMode.UserOnVessel });
                        }
                    if (a.TryGetProperty("composition", out var compEl) && compEl.ValueKind == JsonValueKind.Object)
                        foreach (var cp in compEl.EnumerateObject())
                        {
                            // v58.9.174: поиск индекса компонента по имени — по библиотеке (ComponentIndex-хелпера нет)
                            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
                            int idx = -1;
                            for (int ci = 0; ci < ComponentLibrary.MaxComponents && ci < ComponentLibrary.Items.Count; ci++)
                                if (string.Equals(ComponentLibrary.NameAt(ci), cp.Name, StringComparison.OrdinalIgnoreCase)) { idx = ci; break; }
                            if (idx < 0) return BudcadApiResponse.Err("UNKNOWN_COMPONENT", "компонент не найден в библиотеке: " + cp.Name);
                            while (o.Composition.Count <= idx) o.Composition.Add(0.0);
                            o.Composition[idx] = cp.Value.GetDouble();
                            // v58.9.174-ред.2: для сосудов composition по умолчанию — ЖИДКАЯ фаза
                            // (Д-Ф-2а блокирует уровень без состава; InitMolesFromState: LiquidComposition
                            // ?? Composition). Газовую подушку задают vaporComposition.
                            if (o.Kind == ObjectKind.Tank || o.Kind == ObjectKind.Separator || o.Kind == ObjectKind.Reactor)
                            {
                                while (o.LiquidComposition.Count <= idx) o.LiquidComposition.Add(0.0);
                                o.LiquidComposition[idx] = cp.Value.GetDouble();
                            }
                        }
                    if (a.TryGetProperty("vaporComposition", out var vapEl) && vapEl.ValueKind == JsonValueKind.Object)
                        foreach (var vp in vapEl.EnumerateObject())
                        {
                            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
                            int vidx = -1;
                            for (int ci = 0; ci < ComponentLibrary.MaxComponents && ci < ComponentLibrary.Items.Count; ci++)
                                if (string.Equals(ComponentLibrary.NameAt(ci), vp.Name, StringComparison.OrdinalIgnoreCase)) { vidx = ci; break; }
                            if (vidx < 0) return BudcadApiResponse.Err("UNKNOWN_COMPONENT", "компонент не найден в библиотеке: " + vp.Name);
                            while (o.VaporComposition.Count <= vidx) o.VaporComposition.Add(0.0);
                            o.VaporComposition[vidx] = vp.Value.GetDouble();
                        }
                    s.Objects.Add(o);
                    return BudcadApiResponse.Ok(new { id = o.Id, name = o.Name, nozzles = o.Nozzles.Count });
                });
            Add("object.list", "список объектов с ключевыми полями",
                (s, a) => BudcadApiResponse.Ok(new
                {
                    objects = s.Objects.Select(o => new
                    {
                        id = o.Id, name = o.Name, kind = o.Kind.ToString(), x = o.X, y = o.Y,
                        liquidLevel = o.LiquidLevel, gasPressure = o.GasPressure, temperature = o.Temperature,
                        liquidMass = o.LiquidMass, waterMass = o.WaterMass, vaporMass = o.VaporMass,
                        pressure = o.Pressure, pumpRunning = o.PumpRunning,
                    }).ToList(),
                }));
            Add("object.remove", "удалить объект {\"id\":N} (связи с ним тоже удаляются)",
                (s, a) =>
                {
                    var id = a.GetProperty("id").GetInt32();
                    var o = s.Objects.FirstOrDefault(x => x.Id == id);
                    if (o == null) return BudcadApiResponse.Err("OBJECT_NOT_FOUND", "объект не найден: id=" + id);
                    s.Objects.Remove(o);
                    s.Connections.RemoveAll(c => c.FromId == id || c.ToId == id);
                    return BudcadApiResponse.Ok(new { removed = id });
                });
            Add("connection.add", "добавить связь {\"fromId\":N,\"toId\":N,\"fromPort\":\"main|in\",\"toPort\":\"main|in\",\"diameter\":0.1,\"length\":10,\"frictionFactor\":0.02}",
                (s, a) =>
                {
                    var fromId = a.GetProperty("fromId").GetInt32();
                    var toId = a.GetProperty("toId").GetInt32();
                    if (!s.Objects.Any(o => o.Id == fromId)) return BudcadApiResponse.Err("OBJECT_NOT_FOUND", "fromId не найден: " + fromId);
                    if (!s.Objects.Any(o => o.Id == toId)) return BudcadApiResponse.Err("OBJECT_NOT_FOUND", "toId не найден: " + toId);
                    var c = new SceneConnection
                    {
                        FromId = fromId, ToId = toId,
                        FromPort = a.TryGetProperty("fromPort", out var fp) ? fp.GetString() : "main",
                        ToPort = a.TryGetProperty("toPort", out var tp) ? tp.GetString() : "main",
                        Diameter = a.TryGetProperty("diameter", out var d) ? d.GetDouble() : 0.1,
                        Length = a.TryGetProperty("length", out var l) ? l.GetDouble() : 10.0,
                        FrictionFactor = a.TryGetProperty("frictionFactor", out var ff) ? ff.GetDouble() : 0.02,
                    };
                    s.Connections.Add(c);
                    return BudcadApiResponse.Ok(new { id = c.Id, fromId = c.FromId, toId = c.ToId });
                });
            Add("connection.list", "список связей",
                (s, a) => BudcadApiResponse.Ok(new { connections = s.Connections.Select(c => new { id = c.Id, name = c.Name, fromId = c.FromId, toId = c.ToId, fromPort = c.FromPort, toPort = c.ToPort, diameter = c.Diameter, length = c.Length }).ToList() }));
            Add("connection.remove", "удалить связь {\"id\":N}",
                (s, a) =>
                {
                    var id = a.GetProperty("id").GetInt32();
                    var c = s.Connections.FirstOrDefault(x => x.Id == id);
                    if (c == null) return BudcadApiResponse.Err("CONNECTION_NOT_FOUND", "связь не найдена: id=" + id);
                    s.Connections.Remove(c);
                    return BudcadApiResponse.Ok(new { removed = id });
                });

            // ---- симуляция ------------------------------------------------------
            Add("sim.settings", "настройки {\"dt\":1.0,\"simMode\":true,\"dynamicCapacity\":true,\"pipeInventory\":true} — частичное обновление",
                (s, a) =>
                {
                    if (a.TryGetProperty("dt", out var dt)) s.Settings.TimeStepSeconds = Math.Max(0.01, Math.Min(60.0, dt.GetDouble()));
                    if (a.TryGetProperty("simMode", out var sm)) s.Settings.SimMode = sm.GetBoolean();
                    if (a.TryGetProperty("dynamicCapacity", out var dc)) s.Settings.DynamicCapacity = dc.GetBoolean();
                    if (a.TryGetProperty("pipeInventory", out var pi)) s.Settings.PipeInventory = pi.GetBoolean();
                    return BudcadApiResponse.Ok(new { dt = s.Settings.TimeStepSeconds, simMode = s.Settings.SimMode, dynamicCapacity = s.Settings.DynamicCapacity, pipeInventory = s.Settings.PipeInventory });
                });
            Add("sim.start", "включить признак «симуляция идёт» (headless-тик управляется sim.tick, флаг — для scene.stats/агентов)",
                (s, a) => { s.SimulationRunning = true; return BudcadApiResponse.Ok(new { running = true, tick = s.State.TickCount, t = s.State.SimulationTime }); });
            Add("sim.stop", "остановить симуляцию",
                (s, a) => { s.SimulationRunning = false; return BudcadApiResponse.Ok(new { running = false, tick = s.State.TickCount, t = s.State.SimulationTime }); });
            Add("sim.tick", "прогнать N тиков {\"ticks\":10} (по умолчанию 1); возвращает финальное состояние",
                (s, a) =>
                {
                    int ticks = a.TryGetProperty("ticks", out var t) ? Math.Max(1, Math.Min(100000, t.GetInt32())) : 1;
                    if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
                    var last = (HydraulicResult)null;
                    var errors = new List<string>();
                    for (int i = 0; i < ticks; i++)
                    {
                        last = HydraulicEngine.SimulateTick(s.Objects, s.Connections, s.Settings, s.State, s.Settings.TimeStepSeconds);
                        if (last != null && last.Errors.Count > 0) { errors.AddRange(last.Errors); break; }
                    }
                    if (last == null) return BudcadApiResponse.Err("NO_RESULT", "тик не выполнен");
                    if (errors.Count > 0) return BudcadApiResponse.Err("SIM_ERROR", string.Join("; ", errors.Take(5)));
                    s.SimulationRunning = true; // тики прошли — сцена «живая»
                    return BudcadApiResponse.Ok(Snapshot(s, last));
                });
            Add("sim.state", "снимок состояния: уровни/давления/массы всех объектов + суммарные потоки",
                (s, a) => BudcadApiResponse.Ok(Snapshot(s, null)));

            // ---- чтение рёбер/метрик -------------------------------------------
            Add("metrics.edges", "потоки по связям: Q м³/ч, ρ, состав (последний тик; требует расчёта)",
                (s, a) =>
                {
                    var r = s.State.CachedSpec != null ? HydraulicEngine.Solve(s.State.CachedSpec, s.Settings, s.Objects, s.State, s.State.CachedDyn) : null;
                    if (r == null && s.Objects.Count > 0)
                    {
                        // сцена ещё не считалась — статический прогон
                        var st2 = new SimulationState(); // не портим основное состояние
                        r = HydraulicEngine.SimulateTick(s.Objects, s.Connections, s.Settings, st2, s.Settings.TimeStepSeconds);
                        if (r == null || r.Errors.Count > 0) return BudcadApiResponse.Err("NO_SOLUTION", r == null ? "нет результата" : string.Join("; ", r.Errors.Take(3)));
                    }
                    return BudcadApiResponse.Ok(new
                    {
                        edges = r.Edges.Select(e => new
                        {
                            connId = e.ConnId, name = e.ConnName,
                            Q_m3h = Math.Round(e.Q * 3600.0, 4),
                            rho = Math.Round(e.Density, 2),
                            moleFractions = e.MoleFractions,
                        }).ToList(),
                    });
                });
            Add("metrics.object", "детальное состояние объекта {\"id\":N}: фазовые массы, составы, уровень, P подушки",
                (s, a) =>
                {
                    var id = a.GetProperty("id").GetInt32();
                    var o = s.Objects.FirstOrDefault(x => x.Id == id);
                    if (o == null) return BudcadApiResponse.Err("OBJECT_NOT_FOUND", "объект не найден: id=" + id);
                    return BudcadApiResponse.Ok(new
                    {
                        id = o.Id, name = o.Name, kind = o.Kind.ToString(),
                        liquidLevel = o.LiquidLevel, waterLevel = o.WaterLevel, gasPressure = o.GasPressure,
                        temperature = o.Temperature, liquidMass = o.LiquidMass, waterMass = o.WaterMass, vaporMass = o.VaporMass,
                        liquidComposition = o.LiquidComposition, vaporComposition = o.VaporComposition, waterComposition = o.WaterComposition,
                    });
                });
            Add("api.registry", "реестр команд: имя + справка (для самоописания агентов)",
                (s, a) => BudcadApiResponse.Ok(new { commands = _commands.Values.OrderBy(c => c.Name).Select(c => new { name = c.Name, help = c.Help }).ToList() }));

            // ---- экспорт --------------------------------------------------------
            Add("export.dump", "полный снимок сцены в JSON-файл {\"path\":\"...\"}",
                (s, a) =>
                {
                    var path = a.GetProperty("path").GetString();
                    var dir = Path.GetDirectoryName(Path.GetFullPath(path));
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    File.WriteAllText(path, JsonSerializer.Serialize(Snapshot(s, null), new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
                    return BudcadApiResponse.Ok(new { path = path });
                });
            Add("export.report", "экспорт снимка-отчёта {\"path\":\"...\"} (JSON: сцена+результат последнего расчёта)",
                (s, a) =>
                {
                    var path = a.GetProperty("path").GetString();
                    if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
                    var r = s.State.CachedSpec != null ? HydraulicEngine.Solve(s.State.CachedSpec, s.Settings, s.Objects, s.State, s.State.CachedDyn) : HydraulicEngine.SimulateTick(s.Objects, s.Connections, s.Settings, new SimulationState(), s.Settings.TimeStepSeconds);
                    if (r == null) return BudcadApiResponse.Err("NO_SOLUTION", "нет результата для отчёта");
                    // v58.9.174: JSON-отчёт из фактического результата (снимок+рёбра) — ReportBuilder.WriteDocx
                    // требует Bitmap схемы (GDI+, только UI-машина), для агентов — машиночитаемый JSON.
                    var report = new
                    {
                        generatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                        scene = Snapshot(s, r),
                        edges = r.Edges.Select(e => new { connId = e.ConnId, name = e.ConnName, Q_m3h = Math.Round(e.Q * 3600.0, 4), rho = Math.Round(e.Density, 2), moleFractions = e.MoleFractions }).ToList(),
                        warnings = r.Warnings.Take(50).ToList(),
                    };
                    File.WriteAllText(path, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
                    return BudcadApiResponse.Ok(new { path = path });
                });
        }

        internal static object Snapshot(BudcadApiScene s, HydraulicResult last)
        {
            return new
            {
                tick = s.State.TickCount,
                simulationTime = s.State.SimulationTime,
                running = s.SimulationRunning,
                errors = last?.Errors,
                warnings = (last != null && last.Warnings.Count > 0) ? last.Warnings.Take(10).ToList() : null,
                objects = s.Objects.Select(o => new
                {
                    id = o.Id, name = o.Name, kind = o.Kind.ToString(),
                    liquidLevel = Math.Round(o.LiquidLevel, 6), waterLevel = Math.Round(o.WaterLevel, 6),
                    gasPressure = Math.Round(o.GasPressure, 6), temperature = Math.Round(o.Temperature, 4),
                    liquidMass = Math.Round(o.LiquidMass, 3), waterMass = Math.Round(o.WaterMass, 3), vaporMass = Math.Round(o.VaporMass, 3),
                    pumpRunning = o.PumpRunning,
                }).ToList(),
            };
        }
    }

}

