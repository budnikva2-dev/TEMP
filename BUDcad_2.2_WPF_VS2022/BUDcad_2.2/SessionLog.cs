

﻿// ============================================================================
// BUDcad 2.2 — SessionLog.cs (v45, ПЕРЕРАБОТКА: режим сессий + утяжеление)
// Журнал тестирования (Log_miss) — режим ВАРИАНТ А (утверждён 09.11.2026):
//  • лог НЕ стирается: сессии ДОПИСЫВАЮТСЯ в один файл LOG_miss.txt с заголовком
//    «=== СЕССИЯ N · дата/время · сборка X ===» (сквозной номер по файлу);
//  • при превышении ~5 МБ файл целиком уезжает в LOG_miss_prev.txt — сессия с
//    крэшем не теряется перед разбором.
//
// Утяжеление v45 (по согласованию в КП1.1):
//  • СНИМОК СТАЦИОНАРА — ПОЛНЫЙ: ВСЕ узлы (P + узловой баланс входа/выхода) и
//    ВСЕ рёбра (Q, ΔP, режим течения, пометки «насос ВКЛ/ВЫКЛ», «ОК», «ЗАКРЫТО»);
//  • заголовок стационара: время решения (мс), макс. дисбаланс сети;
//  • после ДЕЙСТВИЯ ОПЕРАТОРА — ДЕЛЬТЫ к предыдущему стационару: топ-5 |ΔQ|
//    рёбер и топ-5 |ΔP| рёбер (что именно сдвинулось);
//  • периодическая строка — каждые 15 с (было 30), с топ-5 рёбер по |Q|;
//  • детектор аномалий (ANOM) на КАЖДОМ тике: NaN, P<0, расход >10000 м³/ч,
//    дисбаланс >5 м³/ч при «сошлось»; до 5 строк за тик + счётчик;
//  • СТАТИСТИКА сеанса каждые 60 с: тиков «не сошлось» подряд, ANOM, сбои
//    линейного решателя;
//  • СНИМОК СЦЕНЫ расширен: высота/объём ёмкостей, элевация и локальное
//    сопротивление объектов, ζ арматуры, тип и ζ обратного клапана, λ трубы.
// Формат — текст с таймкодами HH:mm:ss; блоки размечены «===».
// ============================================================================
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace TechScheme
{
    public static class SessionLog
    {
        private static readonly object _lock = new object();
        private static string _path = null;              // текущий файл сеанса (LOG_miss.txt)
        private static int _scenario;                    // счётчик сценариев в сеансе
        private static bool _snapshotPending;            // печатать стационар в ближайший тик
        private static bool _lastConverged = true;       // фиксация смены статуса сходимости
        private static double _lastPeriodicT = -1;       // время последней периодической строки
        private static double _lastStatsT = -1;          // время последней строки статистики

        // v45: дельты и статистика сеанса
        private static Dictionary<string, double> _lastQ = new Dictionary<string, double>();      // имя ребра → |Q|, м³/ч
        private static Dictionary<string, double> _lastDp = new Dictionary<string, double>();     // имя ребра → |ΔP|, бар


        /// <summary>v53 (аудит 3.3): сброс стационарки предыдущего сценария — дельты первой
        /// стационарки нового сценария не считаются от старого. Вызывается из StartSimulation.</summary>
        public static void ResetSteadyState()
        {
            _lastQ.Clear(); _lastDp.Clear();
        }        private static int _anomCount;                       // всего ANOM за сеанс
        private static int _solverFailCount;                 // сбоев «BiCGSTAB/линейный решатель» за сеанс
        private static int _notConvergedStreak;              // сколько тиков подряд не сошлось
        private static int _anomThisTick;                    // ANOM в текущем тике (лимит печати)
        private static int _anomAlarm84;                     // v55.13 (п.84): тревог «несходимость N тиков подряд»

        // v55.13 (реестр п.84): тестовые счётчики ANOM/триггера несходимости
        public static int AnomTotalForTests => _anomCount;
        public static int ConvergenceAlarmCountForTests => _anomAlarm84;
        public static int NotConvergedStreakForTests => _notConvergedStreak;

        /// <summary>Каталог журналов: рядом с приложением, подпапка Log_miss.
        /// Если запись туда невозможна (Program Files) — %LOCALAPPDATA%\BUDcad\Log_miss.</summary>
        public static string LogDir { get; private set; } = "";

        public static bool Enabled => _path != null;

        // ------------------------------------------------------------------
        // Жизненный цикл сеанса (режим сессий, вариант А)
        // ------------------------------------------------------------------
        public static void BeginSession(string appVersion)
        {
            // v55.17 (реестр п.99): счётчики статистики и WARN-флаги не переживают сценарий
            // (у Димы «ANOM всего=938» накапливался через все 26 сценариев сессии).
            try { GgaSolver.ResetSolverNotices(); } catch { /* страховка v55.18: логгер/старт сессии не должен ронять приложение (решение v55.18) */ }
            _anomCount = 0; _solverFailCount = 0; _notConvergedStreak = 0; _anomAlarm84 = 0; _anomThisTick = 0;
            try
            {
                // w27: LOG_miss.txt — В КОРНЕ приложения (рядом с exe), как просил владелец;
                // если писать в корень нельзя — fallback: подпапка Log_miss, затем %LOCALAPPDATA%.
                string dir = AppDomain.CurrentDomain.BaseDirectory;
                string testFile = Path.Combine(dir, "LOG_miss.txt");
                try { using (var fs0 = File.Open(testFile, FileMode.Append, FileAccess.Write, FileShare.Read)) { } }
                catch
                {
                    dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Log_miss");
                    try { Directory.CreateDirectory(dir); }
                    catch
                    {
                        dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BUDcad", "Log_miss");
                        Directory.CreateDirectory(dir);
                    }
                }
                LogDir = dir;
                // Ротация (вариант А): лог НЕ стирается. При переполнении — целиком в prev.
                string main = Path.Combine(dir, "LOG_miss.txt");
                try
                {
                    if (File.Exists(main) && new FileInfo(main).Length > 5L * 1024 * 1024)
                    {
                        string prev = Path.Combine(dir, "LOG_miss_prev.txt");
                        if (File.Exists(prev)) File.Delete(prev);
                        File.Move(main, prev);
                    }
                }
                catch { /* страховка v55.18: логгер/старт сессии не должен ронять приложение (решение v55.18) */ }
                FlushBuffer(); // v55.3 (реестр п.64): сброс буфера предыдущей сессии до ротации/заголовка
                _path = main;
                // Сквозной номер сессии — по файлу (переживает перезапуски приложения)
                int sessionNo = 1;
                try
                {
                    if (File.Exists(main))
                    {
                        string body = File.ReadAllText(main, Encoding.UTF8);
                        // v58.3.2 (М3): нумерация — по ЛЮБОМУ разделителю после числа
                        // (исторические файлы писались с "·" и с "-" между числом и датой);
                        // Regex жёстко требовал "·" и терял счётчик при смене формата.
                        foreach (Match m in Regex.Matches(body, @"СЕССИЯ\s+(\d+)\s+[·\-–—]"))
                            sessionNo = Math.Max(sessionNo, int.Parse(m.Groups[1].Value) + 1);
                    }
                }
                catch { /* страховка v55.18: логгер/старт сессии не должен ронять приложение (решение v55.18) */ }
                Write("");
                Write($"=== СЕССИЯ {sessionNo} · {DateTime.Now:dd.MM.yyyy HH:mm:ss} · сборка {appVersion} ===");
                Write("=== BUDcad 2.2 — журнал тестирования (Log_miss, v45) ==="); // w27: брендинг шапки журнала
                Write("Версия сборки: " + appVersion); // совместимость с эталоном v42 и парсерами
                Write("Состав журнала: полный снимок исходных данных; стационар со ВСЕМИ узлами и рёбрами");
                Write("(давление, узловой баланс, расход, перепад, режим течения, пометки насос/ОК/закрыто); дельты Q и P после");
                Write("действий оператора; периодика каждые 15 с; детектор аномалий (ANOM) на каждом тике; статистика сеанса каждые 60 с.");
                FlushBuffer(); // v55.4-фикс: заголовок сессии сразу в файл (буферизация не должна скрывать «Версия сборки»)
            }
            catch { _path = null; }
        }

        // v55.3 (реестр п.64): буферизация записи — строки копятся и сбрасываются пачкой
        // (>= 50 записей или по FlushBuffer()). При краше теряется не более последнего буфера;
        // при старте новой сессии буфер сбрасывается ДО ротации/заголовка.
        private static readonly List<string> _writeBuffer = new List<string>();

        public static void Write(string text)
        {
            if (_path == null) return;
            try { lock (_lock) { _writeBuffer.Add(DateTime.Now.ToString("HH:mm:ss") + " " + text + "\r\n"); if (_writeBuffer.Count >= 50) FlushBuffer(); } }
            catch { _path = null; } // журнал не должен мешать работе приложения
        }

        /// <summary>v55.3 (реестр п.64): сброс буфера в файл (пачкой, без блокировки файла на каждую строку).</summary>
        public static void FlushBuffer()
        {
            if (_path == null) return;
            try { lock (_lock) { if (_writeBuffer.Count == 0) return; File.AppendAllText(_path, string.Concat(_writeBuffer), Encoding.UTF8); _writeBuffer.Clear(); } }
            catch { _path = null; }
        }

        // v53.1 (замечание технолога): мост в GUI-журнал. Сообщения об операторских действиях
        // (реакции реактора, состав и т.п.) видны и в панели журнала программы, а не только
        // в LOG_miss.txt — иначе пользователь ищет их не там и «в логе ничего не пишется».
        public static Action<string> GuiSink;

        public static void Action(string text)
        {
            Write("ДЕЙСТВИЕ: " + text);
            GuiSink?.Invoke("ДЕЙСТВИЕ: " + text);
        }

        public static void UserAction(string text)
        {
            Write("ОПЕРАТОР: " + text);
            GuiSink?.Invoke("ОПЕРАТОР: " + text);
        }

        /// <summary>Пометить: в ближайший тик напечатать полный снимок стационара.</summary>
        public static void RequestSnapshot() => _snapshotPending = true;

        // ------------------------------------------------------------------
        // Сценарии теста
        // ------------------------------------------------------------------
        private static List<SceneObject> _sceneObjects; // v55.5 (реестр п.11): ссылка на сцену для фазных балансов

        public static void SimulationStart(List<SceneObject> objects, List<SceneConnection> conns,
            HydraulicsData hyd, double dtSec)
        {
            _sceneObjects = objects;
            _scenario++;
            Write("");
            Write("================================================================================");
            Write($"СЦЕНАРИЙ #{_scenario} — ЗАПУСК СИМУЛЯЦИИ (dt = {dtSec:0.##} с)");
            Write("================================================================================");
            SnapshotScene(objects, conns);
            if (hyd != null)
                Write($"Настройки: релаксация={hyd.RelaxationFactor:0.##}, допуск={hyd.ConvergenceTolerance:0.###E+00}, " +
                      $"ReffMax={(hyd.ReffMax > 0 ? hyd.ReffMax.ToString("0.##e0") : "по умолчанию")}, " +
                      $"ёмкости={(hyd.DynamicCapacity ? "вкл" : "выкл")}, лок.сопр={(hyd.UseLocalResistance ? "вкл" : "выкл")}, PR={(hyd.UsePR ? "вкл" : "выкл")}");
            _lastConverged = true;
            _lastPeriodicT = -1;
            _lastStatsT = -1;
            _snapshotPending = false; // снимок исходных данных уже напечатан
        }

        public static void SimulationStop(HydraulicResult result, string reason)
        {
            Write("");
            Write("=== СИМУЛЯЦИЯ ОСТАНОВЛЕНА: " + reason + " ===");
            if (result != null) PrintStationary(result, "ФИНАЛЬНЫЙ стационар (последнее решение)");
            WriteStatistics(-1);
        }

        public static void HydraulicsResult(HydraulicResult result)
        {
            if (result == null) return;
            PrintStationary(result, "РУЧНОЙ РАСЧЁТ — статический результат");
        }

        public static void ProjectLoaded(List<SceneObject> objects, List<SceneConnection> conns, string path)
        {
            Write("");
            Write("=== ЗАГРУЖЕН ПРОЕКТ: " + path + " ===");
            SnapshotScene(objects, conns);
        }

        public static void ApplyChanges(SceneObject obj, bool editingLocked)
        {
            if (obj == null) return;
            if (editingLocked) return; // под симуляцией применяются только разрешённые поля — печатает тик
            Write("ОПЕРАТОР: применены изменения «" + obj.Name + "» (" + ObjectKindTitle(obj.Kind) + ")" + ObjectDetails(obj));
            RequestSnapshot();
        }

        public static void ChangesOnClose(SceneObject obj, bool editingLocked)
        {
            if (obj == null) return;
            if (editingLocked) return;
            Write("ОПЕРАТОР: закрыто окно «" + obj.Name + "» — изменения применены (если вводились)" + ObjectDetails(obj));
            RequestSnapshot();
        }

        // ------------------------------------------------------------------
        // Тик: аномалии, события, периодика, статистика
        // ------------------------------------------------------------------
        public static void OnTick(HydraulicResult result, double tSec)
        {
            if (result == null) return;
            _anomThisTick = 0;
            // 1. Ошибки валидации — всегда
            if (result.Errors.Count > 0)
            {
                foreach (var e in result.Errors.Take(5)) Write("ОШИБКА: " + e);
                return;
            }

            // 2. v45: детектор аномалий — на КАЖДОМ тике (до 5 строк за тик)
            ScanAnomalies(result, tSec);

            // 3. v45: счётчики сбоев решателя (по диагностике в warnings)
            foreach (var w in result.Warnings)
                if (w != null && (w.StartsWith("GGA: линейный решатель", StringComparison.OrdinalIgnoreCase) ||
                                  w.StartsWith("GGA: BiCGSTAB", StringComparison.OrdinalIgnoreCase)))
                    _solverFailCount++;

            // 4. Смена статуса сходимости — событие
            if (result.Converged != _lastConverged)
            {
                _lastConverged = result.Converged;
                // w12 (f2, К1-семантика): событие печатает статус К1 — дин. равновесие (NB=true,
                // SE=false) не путается ни с «СОШЛОСЬ», ни с «НЕ СОШЛОСЬ».
                Write($"СОБЫТИЕ: {tSec:0} с — {(result.NodeBalanceOk ? (result.StateEquilibrium ? "расчёт СОШЁЛСЯ" : "дин. равновесие (за счёт ёмкости)") : "расчёт НЕ СОШЁЛСЯ (итераций " + result.Iterations + ")")}");
                if (!result.Converged) { _notConvergedStreak++; _anomCount++; } // w12 (f2, К1): NB=false → несходимость; дин. равновесие (NB=true) — валидный режим, не отказ
                else _notConvergedStreak = 0; // w12 (f2, К1): возврат сходимости — стрик обнуляется
                PrintStationary(result, "Стационар после смены сходимости");
                _snapshotPending = false;
                return;
            }
            _notConvergedStreak = result.Converged ? 0 : _notConvergedStreak + 1; // w12 (f2, К1): дин. равновесие (NB=true) — не стрик несходимости

            // v55.1 (Дима, реестр п.84): несходимость — тоже аномалия. В логе пользователя 1361 тик
            // «НЕ СОШЛОСЬ» при ANOM=0 — детектор обязан это видеть. Печать каждые 10 тиков подряд.
            if (!result.Converged && _notConvergedStreak % 10 == 0)
            {
                _anomCount++;
                Write($"ANOM t={tSec:0} с: расчёт НЕ СОШЛОСЬ {_notConvergedStreak} тиков подряд (итераций {result.Iterations}, ε={result.ScaledResidual:0.###e0})");
            }

            // v55.13 (реестр п.84): АНОМ-ТРИГГЕР длительной несходимости — тревога каждые 30 тиков
            // подряд (в логе Димы 1361 тик «НЕ СОШЛОСЬ» прошёл бы молча): расчёт нестабилен.
            if (!result.Converged && _notConvergedStreak % 30 == 0)
            {
                _anomAlarm84++;
                _anomCount++;
                Write($"ТРЕВОГА t={tSec:0} с: несходимость {_notConvergedStreak} тиков подряд — расчёт нестабилен (ε={result.ScaledResidual:0.###e0}, баланс={result.MaxImbalance:0.###}) — проверьте схему/настройки");
            }

            // 5. Действие оператора — снимок стационара в ближайший тик
            if (_snapshotPending)
            {
                PrintStationary(result, $"Стационар после действия оператора (t={tSec:0} с)");
                _snapshotPending = false;
                return;
            }

            // 6. Периодическая краткая строка раз в 15 с (v45: чаще и подробнее)
            if (tSec - _lastPeriodicT >= 15)
            {
                _lastPeriodicT = tSec;
                var topEdges = result.Edges.OrderByDescending(e => Math.Abs(e.Q)).Take(5)
                    .Select(e => $"{e.ConnName}={Math.Abs(e.Q * 3600):0.#}");
                Write($"t={tSec:0} с | {HydraulicEngine.ConvergenceStatusLabel(result)} | ε={result.ScaledResidual:0.00E+00} | " +
                      $"баланс={result.MaxImbalance:0.###} м³/ч (отн. {result.MaxImbalanceRel:0.##E+00}) | Q: {string.Join(", ", topEdges)}");
            }

            // 7. Статистика сеанса раз в 60 с
            if (tSec - _lastStatsT >= 60)
            {
                WriteStatistics(tSec);
                _lastStatsT = tSec;
            }
        }

        private static void WriteStatistics(double tSec)
        {
            Write($"СТАТИСТИКА{(tSec >= 0 ? $" (t={tSec:0} с)" : "")}: тиков «не сошлось» подряд={_notConvergedStreak}, ANOM всего={_anomCount}, сбоев решателя={_solverFailCount}, пересборок сети={HydraulicEngine.NetworkBuilds} ({HydraulicEngine.BuildMsTotal:0.#} мс сумм.)"); // v55.5 (реестр п.18)
        }

        /// <summary>v45: скан аномалий результата. Печатает до 5 строк ANOM за тик, всегда считает.</summary>
        private static void ScanAnomalies(HydraulicResult result, double tSec)
        {
            // w12 (f1, К2 коллегии): гибридный порог узлового дисбаланса —
            // |imb| > max(5 м³/ч; 1e-3·max(inflow,outflow) узла). Жёсткий порог 5 м³/ч душил
            // сцены с потоками ~40 000 м³/ч (1045 ANOM за день у Димы — в основном шум 5–30 м³/ч
            // на больших расходах). В тексте указывается, какой член сработал (абс./отн.).
            var qrefByNode = new Dictionary<string, double>();
            foreach (var e0 in result.Edges)
            {
                double qh0 = Math.Abs(e0.Q) * 3600.0;
                if (e0.NodeBKey != null) { qrefByNode.TryGetValue(e0.NodeBKey, out var v1); if (qh0 > v1) qrefByNode[e0.NodeBKey] = qh0; }
                if (e0.NodeAKey != null) { qrefByNode.TryGetValue(e0.NodeAKey, out var v2); if (qh0 > v2) qrefByNode[e0.NodeAKey] = qh0; }
            }
            foreach (var n in result.Nodes)
            {
                if (_anomThisTick >= 5) return;
                if (double.IsNaN(n.Pressure) || n.Pressure < -1e-9)
                {
                    Write($"ANOM t={tSec:0} с: узел [{n.Key}] P={(double.IsNaN(n.Pressure) ? "NaN" : n.Pressure.ToString("0.###"))} бар — недопустимое давление");
                    _anomCount++; _anomThisTick++;
                }
                else if (!n.IsBoundary)
                {
                    qrefByNode.TryGetValue(n.Key, out double qrefN);
                    double tolN = Math.Max(5.0, 1e-3 * qrefN);
                    bool relative = tolN > 5.0;
                    if (Math.Abs(n.Imbalance) > tolN)
                    {
                        string basisN = relative ? $"порог отн. 1e-3 ({tolN:0.#} м³/ч)" : "порог абс. 5 м³/ч";
                        Write($"ANOM t={tSec:0} с: узел [{n.Key}] баланс {n.Imbalance:0.##} м³/ч — дисбаланс > {basisN} при {(result.NodeBalanceOk ? (result.StateEquilibrium ? "СОШЛОСЬ" : "ДИН. РАВНОВЕСИЕ") : "НЕ СОШЛОСЬ")}");
                        _anomCount++; _anomThisTick++;
                    }
                }
            }
            foreach (var e in result.Edges.Where(e2 => e2.ConnName == null || !e2.ConnName.EndsWith("(внутренний)")))
            {
                if (_anomThisTick >= 5) return;
                double qh = Math.Abs(e.Q * 3600.0);
                if (double.IsNaN(e.Q) || qh > 10000.0)
                {
                    Write($"ANOM t={tSec:0} с: ребро «{e.ConnName}» Q={qh:0.#} м³/ч — расход вне физического диапазона (>10000)");
                    _anomCount++; _anomThisTick++;
                }
            }
        }

        // ------------------------------------------------------------------
        // Снимки
        // ------------------------------------------------------------------
        private static string ObjectKindTitle(ObjectKind k)
        {
            switch (k)
            {
                case ObjectKind.Tank: return "ёмкость";
                case ObjectKind.Separator: return "сепаратор";
                case ObjectKind.Pump: return "насос";
                case ObjectKind.Node: return "узел";
                case ObjectKind.TerminalPoint: return "крайняя точка";
                case ObjectKind.Furnace: return "печь";
                case ObjectKind.HeatExchanger: return "теплообменник";
                case ObjectKind.Reactor: return "реактор";
                case ObjectKind.Cooler: return "охладитель";
                case ObjectKind.Heater: return "нагреватель";
                case ObjectKind.Sensor: return "датчик";
                case ObjectKind.Controller: return "ПИД";
                default: return k.ToString();
            }
        }

        /// <summary>Ключевые поля объекта — для восстановления исходных данных по логу.</summary>
        /// <summary>v55.4 (Дима З4 / реестр п.81): краткий состав объекта (топ-3 компоненты > 1 %).</summary>
        private static string CompositionBrief(SceneObject o)
        {
            if (o == null || o.Composition == null) return null;
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            double s81 = o.Composition.Sum();
            if (s81 <= 1e-9) return null;
            var parts81 = new List<string>();
            for (int i = 0; i < o.Composition.Count && i < ComponentLibrary.Items.Count; i++)
                if (o.Composition[i] / s81 > 0.01)
                    parts81.Add($"{ComponentLibrary.Items[i].Name} {(o.Composition[i] / s81 * 100):0.#}%");
            return (parts81.Count > 0) ? string.Join(", ", parts81) : null;
        }

        private static string ObjectDetails(SceneObject o)
        {
            if (o == null) return "";
            switch (o.Kind)
            {
                case ObjectKind.Pump:
                    return $": qMax={o.PumpMaxFlow:0.#} м³/ч, напор={o.PumpMaxDp:0.##} бар, пускатель={(o.PumpRunning ? "ВКЛ" : "ВЫКЛ")}, мин.P всаса={o.PumpCavPressureBar:0.##} бар, мин.напор={o.PumpMinHeadPct:0.#}%";
                case ObjectKind.TerminalPoint:
                    return $": P={o.Pressure:0.##} бар, T={o.Temperature:0.#} °C";
                case ObjectKind.Tank:
                case ObjectKind.Separator:
                    return $": Ø={o.VesselDiameter:0.##} м, уровень={o.LiquidLevel * 100:0.#}%, P газа={o.GasPressure:0.##} бар" +
                           (o.Height > 0 ? $", H={o.Height:0.##} м" : "") +
                           (o.Volume > 0 ? $", V={o.Volume:0.##} м³" : "") +
                           (o.IsPhaseSeparator ? ", сепаратор фаз (вкл)" : "");
                case ObjectKind.Cooler:
                case ObjectKind.Heater:
                    return o.UsePowerMode
                        ? $": режим=мощность {o.PowerKw:0.#} кВт, нагрузка={o.LoadPercent:0.#}%"
                        : $": режим=ΔT {o.DeltaT:0.#} °C";
                case ObjectKind.Sensor:
                    return ": тип " + o.SensorType;
                case ObjectKind.Controller:
                    return $": режим={o.PidMode}, Kp={o.PidKp:0.####}";
                case ObjectKind.Furnace:
                    {
                        // w14 (f4, разбор Димы п.3, реестр 127): снимок конфигурации печи — зоны/
                        // площади/через-что. Раньше в снимке была только «печь, лок.ζ=5» —
                        // диагностика нагрева по логу была невозможна.
                        var cfgF = o.FurnaceConfig;
                        if (cfgF == null || cfgF.Flows == null || cfgF.Flows.Count == 0) return ": печь (потоков нет — змеевик не настроен)";
                        double uaRad14 = 0, uaConv14 = 0;
                        foreach (var f14 in cfgF.Flows)
                        {
                            if (f14.ThroughRadiation) uaRad14 += f14.RadiationArea * FurnaceEngine.H_RAD_W_M2K;
                            if (f14.ThroughConvection) uaConv14 += f14.ConvectionArea * FurnaceEngine.H_CONV_W_M2K;
                        }
                        string fuel14 = cfgF.HasFuelGas
                            ? (cfgF.FuelFlowNm3h > 0 ? $"внутр.подача {cfgF.FuelFlowNm3h:0.#} нм³/ч" : "топливо: внешняя линия")
                            : "без топлива";
                        return $": печь (потоков {cfgF.Flows.Count}; {fuel14}; UA радиация={(uaRad14 / 1000).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)} кВт/К, конвекция={(uaConv14 / 1000).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)} кВт/К)"; // v58.7.1: InvariantCulture (числа в логе с точкой)
                    }
                case ObjectKind.HeatExchanger:
                    return $": теплообменник (KF={o.HxKF:0.###})";
                default:
                    return "";
            }
        }

        /// <summary>Полный снимок исходных данных: объекты + связи + арматура (v45: расширен).</summary>
        public static void SnapshotScene(List<SceneObject> objects, List<SceneConnection> conns)
        {
            Write("--- ИСХОДНЫЕ ДАННЫЕ (снимок сцены) ---");
            if (objects != null)
            {
                foreach (var o in objects.Where(x => x != null))
                {
                    string extra = "";
                    if (Math.Abs(o.Elevation) > 0.001) extra += $", элевация={o.Elevation:0.##} м";
                    if (o.LocalResistance > 0) extra += $", лок.ζ={o.LocalResistance:0.##}";
                    // v55.4 (Дима З4 / реестр п.81): СОСТАВ в снимок сцены — по составу видно,
                    // откуда компонент (крайние точки/реактор/ёмкость)
                    if (o.Kind == ObjectKind.TerminalPoint || o.Kind == ObjectKind.Reactor || o.Kind == ObjectKind.Tank || o.Kind == ObjectKind.Separator)
                    {
                        string comp81 = CompositionBrief(o);
                        if (comp81 != null) extra += ", состав: " + comp81;
                    }
                    Write("  " + ObjectKindTitle(o.Kind) + " «" + o.Name + "»" + ObjectDetails(o) + extra);
                }
            }
            if (conns != null)
            {
                foreach (var c in conns.Where(x => x != null))
                {
                    var sb = new StringBuilder();
                    sb.Append("  связь «").Append(c.Name).Append("»: Ø=").Append(c.Diameter.ToString("0.###"));
                    sb.Append(" м");
                    if (c.Length > 0) sb.Append(", L задана=").Append(c.Length.ToString("0.##")).Append(" м");
                    if (c.BendPoints != null && c.BendPoints.Count > 0)
                        sb.Append(", отводов=").Append(c.BendPoints.Count)
                          .Append(" (элевации: ").Append(string.Join("; ", c.BendPoints.OrderBy(b => b.Order).Select(b => b.Elevation.ToString("0.##")))).Append(")");
                    if (c.HydraulicResistance > 0) sb.Append(", R задано=").Append(c.HydraulicResistance.ToString("0.##e0"));
                    if (c.FrictionFactor > 0) sb.Append(", λ=").Append(c.FrictionFactor.ToString("0.###"));
                    if (c.AdditionalResistance > 0) sb.Append(", доп.ζ=").Append(c.AdditionalResistance.ToString("0.##"));
                    if (c.IsCheckValve) sb.Append(", ОК (").Append(string.IsNullOrEmpty(c.CheckValveType) ? "Шаровый" : c.CheckValveType)
                        .Append(", ζ=").Append(HydraulicEngine.CheckValveZeta(c.CheckValveType).ToString("0.##"))
                        .Append(c.CheckValveReversed ? ", реверс" : "").Append(")");
                    double zetaArm = ArmatureTree.EquivalentZeta(c.Branches); // v79 (Р.3): выноска — без warnings
                    if (zetaArm > 0) sb.Append(", ζ арм=").Append(zetaArm.ToString("0.##"));
                    if (c.Branches != null && c.Branches.Count > 0)
                    {
                        var fits = c.Branches.Where(b => b?.Fittings != null).SelectMany(b => b.Fittings).Where(f => f != null).ToList();
                        if (fits.Count > 0)
                            sb.Append(", арматура: ").Append(string.Join("; ", fits.Select(f => $"{f.Name} {f.ActualOpen * 100:0.#}%")));
                    }
                    Write(sb.ToString());
                }
            }
        }

        /// <summary>
        /// v45: ПОЛНЫЙ стационар. Все узлы (P + узловой баланс) и все рёбра (Q, ΔP,
        /// режим, пометки), без срезок; время решения, дисбаланс; дельты к прошлому.
        /// </summary>
        public static void PrintStationary(HydraulicResult result, string title, List<SceneObject> objects = null)
        {
            Write("");
            Write("--- " + title + " ---");
            // w12 (f2, К1-семантика): NB=false → НЕ СОШЛОСЬ; NB=true && SE=false → дин. равновесие
            // с примечанием К1 («невязка узлов в допуске, дисбаланс поглощён аккумулятором масс»).
            Write($"  сходимость: {(result.NodeBalanceOk ? (result.StateEquilibrium ? "СОШЛОСЬ" : "ДИН. РАВНОВЕСИЕ (за счёт ёмкости)") : "НЕ СОШЛОСЬ")}, итераций: {result.Iterations}, ε (масштабир.)={result.ScaledResidual:0.###E+00}" +
                  (result.SolveMs > 0 ? $", решение: {result.SolveMs:0} мс" : "") +
                  $", макс.дисбаланс={result.MaxImbalance:0.###} м³/ч (отн. {result.MaxImbalanceRel:0.##E+00})" +
                  $", физ.дисбаланс (с ёмкостным членом)={result.MaxImbalancePhys:0.###} м³/ч (отн. {result.MaxImbalanceRelPhys:0.##E+00})"); // R57-3 (ТЗ-Блок 2.3): |Σвх−Σвых−dV/dt|/max(1,Σ|q|)
            if (result.NodeBalanceOk && !result.StateEquilibrium)
                Write("  примечание: достигнуто динамическое равновесие; невязка узлов в допуске, дисбаланс поглощён аккумулятором масс (ёмкость).");
            if (!string.IsNullOrEmpty(result.PsatConfidenceNote))
                Write("  В8: " + result.PsatConfidenceNote); // v85 (В8): честная пометка достоверности Psat
            // Узлы: все
            int nodesPrinted = 0;
            foreach (var n in result.Nodes.Where(n => !double.IsNaN(n.Pressure)))
            {
                string bal = n.IsBoundary ? " [граница]" : $" [баланс {(n.Imbalance >= 0 ? "+" : "")}{n.Imbalance.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)} м³/ч]"; // v58.7.1: InvariantCulture (числа в логе с точкой)
                // w12 (f1, разбор Димы п.5): температура узлов в стационарный лог — результат
                // теплообмена (печь/ТО) теперь виден в логе, а не только на выносках канвы.
                string tTxt = double.IsNaN(n.Temperature) ? "—" : n.Temperature.ToString("0.#");
                Write($"  узел [{n.Key}] P={n.Pressure:0.###} бар, T={tTxt} °C{bal}");
                nodesPrinted++;
            }
            if (result.Nodes.Count > nodesPrinted) Write($"  ... узлов с NaN: {result.Nodes.Count - nodesPrinted}");
            // Рёбра: все (внутренние связи ёмкостей скрыты — v55.3, реестр п.60)
            foreach (var e in result.Edges.Where(e2 => e2.ConnName == null || !e2.ConnName.EndsWith("(внутренний)")))
            {
                string tags = "";
                if (e.IsPump) tags += e.PumpRunningFlag ? " [насос ВКЛ]" : " [насос ВЫКЛ]";
                if (e.IsCheckValve) tags += " [ОК]";
                if (e.IsClosed) tags += " [ЗАКРЫТО]";
                if (!string.IsNullOrEmpty(e.Mode)) tags += " (" + e.Mode + ")";
                Write($"  ребро «{e.ConnName}»: Q={Math.Abs(e.Q * 3600):0.###} м³/ч, ΔP={e.Dp:0.###} бар{tags}");
            }
            // v55.15 (реестр п.116): СОСТАВЫ ёмкостей/реакторов в стационар — Дима: «в расчёте
            // составы не указываются» (снимок сцены печатает только исходные; здесь — текущие).
            if (objects != null)
            {
                foreach (var o in objects.Where(x => x != null && (x.Kind == ObjectKind.Tank || x.Kind == ObjectKind.Separator || x.Kind == ObjectKind.Reactor)))
                {
                    string comp116 = CompositionBrief(o);
                    if (comp116 != null) Write($"  состав «{o.Name}»: {comp116}");
                }
                Write("  (полный состав фаз — окно свойств ёмкости/реактора)");
            }
            // v45: дельты к предыдущему стационару
            if (_lastQ.Count > 0 || _lastDp.Count > 0)
            {
                var dq = result.Edges
                    .Select(e => new { Name = e.ConnName, New = Math.Abs(e.Q * 3600.0), Old = _lastQ.TryGetValue(e.ConnName, out var oq) ? oq : (double?)null })
                    .Where(x => x.Old.HasValue)
                    .Select(x => new { x.Name, Delta = x.New - x.Old.Value })
                    .Where(x => Math.Abs(x.Delta) > 0.01)
                    .OrderByDescending(x => Math.Abs(x.Delta)).Take(5).ToList();
                var ddp = result.Edges
                    .Select(e => new { Name = e.ConnName, New = Math.Abs(e.Dp), Old = _lastDp.TryGetValue(e.ConnName, out var od) ? od : (double?)null })
                    .Where(x => x.Old.HasValue)
                    .Select(x => new { x.Name, Delta = x.New - x.Old.Value })
                    .Where(x => Math.Abs(x.Delta) > 0.001)
                    .OrderByDescending(x => Math.Abs(x.Delta)).Take(5).ToList();
                if (dq.Count > 0)
                    Write("  ΔQ (топ-5): " + string.Join(", ", dq.Select(x => $"{x.Name}: {(x.Delta >= 0 ? "+" : "")}{x.Delta:0.###}")));
                if (ddp.Count > 0)
                    Write("  ΔP (топ-5): " + string.Join(", ", ddp.Select(x => $"{x.Name}: {(x.Delta >= 0 ? "+" : "")}{x.Delta:0.###}")));
            }
            // Запоминаем текущее как предыдущее для следующих дельт
            _lastQ.Clear(); _lastDp.Clear();
            foreach (var e in result.Edges.Where(e2 => e2.ConnName == null || !e2.ConnName.EndsWith("(внутренний)"))) { _lastQ[e.ConnName] = Math.Abs(e.Q * 3600.0); _lastDp[e.ConnName] = Math.Abs(e.Dp); } // v55.3 (реестр п.60)

            // v55.5 (реестр п.11): LOG фазных балансов ёмкостей (вода/УВ/пар, объёмные доли)
            if (_sceneObjects != null && _sceneObjects.Any(o => o != null && o.IsPhaseSeparator))
            {
                Write("  фазные балансы ёмкостей:");
                foreach (var o in _sceneObjects.Where(x => x != null && x.IsPhaseSeparator))
                {
                    double wl11b = Math.Max(0.0, Math.Min(o.LiquidLevel, o.WaterLevel));
                    Write($"  фазы «{o.Name}»: вода {wl11b * 100:0.#}% / УВ {(o.LiquidLevel - wl11b) * 100:0.#}% / пар {(1.0 - Math.Min(1.0, o.LiquidLevel)) * 100:0.#}% (P={o.GasPressure:0.##} бар, T={o.Temperature:0.#} °C, масса: вода {o.WaterMass:0.#} / УВ {o.LiquidMass:0.#} / пар {o.VaporMass:0.#} кг)");
                }
            }
        }
    }
}
// ==============================================================================



