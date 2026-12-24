
// ============================================================================
// BUDcad 2.2 — BudcadApiServer.cs (v58.9.174, ЗАДАЧА F)
// ЛОКАЛЬНЫЙ API-СЕРВЕР: TCP на 127.0.0.1, ВЫКЛЮЧЕН по умолчанию (ТЗ 5A).
// Включается ТОЛЬКО явным действием: аргумент запуска --api-port N или
// полями BudcadApiOptions. Протокол поверх BudcadCommandDispatch:
//   строка-запрос: {"command":"...", "args":{...}, "token":"..."}\n
//   строка-ответ:  {"ok":true,"data":{...}} | {"ok":false,"error":{"code","message"}}
// Токен: если задан в опциях — каждый запрос обязан нести совпадающий "token".
// Безопасность (ТЗ 5A): bind строго 127.0.0.1 (извне порт недоступен); сервер
// выполняет только команды dispatch (расчёт/файлы сцены); исходящих сетевых
// вызовов НЕТ; менять каноны/гейты/пороги через dispatch нельзя (нет команд).
// ============================================================================
using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace TechScheme.Api
{
    /// <summary>Опции API-сервера: порт/токен/ограничения. Создаёт пользователь.</summary>
    public sealed class BudcadApiOptions
    {
        public int Port { get; set; } = 8765;
        /// <summary>Токен доступа; null/пусто — токен не требуется (локальный доверенный агент).</summary>
        public string Token { get; set; }
        /// <summary>Ограничение длины строки-запроса (защита от переполнения), байт.</summary>
        public int MaxRequestBytes { get; set; } = 8 * 1024 * 1024;
        /// <summary>Максимум соединений в очереди.</summary>
        public int Backlog { get; set; } = 16;
    }

    public sealed class BudcadApiServer : IDisposable
    {
        readonly BudcadApiScene _scene;
        readonly BudcadApiOptions _options;
        TcpListener _listener;
        Thread _acceptThread;
        volatile bool _running;
        public bool IsRunning => _running;
        public int Port => _options.Port;
        /// <summary>Аудит: счётчики запросов по командам (для UI-панели владельца).</summary>
        public readonly System.Collections.Generic.Dictionary<string, int> CommandCounts = new System.Collections.Generic.Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        public long TotalRequests;

        public BudcadApiServer(BudcadApiScene scene, BudcadApiOptions options = null)
        {
            _scene = scene ?? throw new ArgumentNullException(nameof(scene));
            _options = options ?? new BudcadApiOptions();
        }

        /// <summary>Запустить прослушивание 127.0.0.1:port. Повторный вызов — нет-оп.</summary>
        public void Start()
        {
            if (_running) return;
            _listener = new TcpListener(IPAddress.Loopback, _options.Port); // ТЗ 5A: ТОЛЬКО loopback
            _listener.Start(_options.Backlog);
            _running = true;
            _acceptThread = new Thread(AcceptLoop) { IsBackground = true, Name = "BudcadApiServer" };
            _acceptThread.Start();
        }

        public void Stop()
        {
            _running = false;
            try { _listener?.Stop(); } catch { /* уже остановлен */ }
            _listener = null;
        }

        /// <summary>v58.9.174: IDisposable — гарантированное выключение сервера (UI-закрытие, тесты).</summary>
        public void Dispose() => Stop();

        void AcceptLoop()
        {
            while (_running)
            {
                TcpClient client;
                try { client = _listener.AcceptTcpClient(); }
                catch (SocketException) { break; } // listener остановлен
                catch (ObjectDisposedException) { break; }
                var t = new Thread(() => ServeClient(client)) { IsBackground = true };
                t.Start();
            }
        }

        void ServeClient(TcpClient client)
        {
            try
            {
                using (client)
                {
                    client.ReceiveTimeout = 120000;
                    client.SendTimeout = 120000;
                    using (var ns = client.GetStream())
                    using (var sr = new StreamReader(ns, Encoding.UTF8))
                    using (var sw = new StreamWriter(ns, Encoding.UTF8) { AutoFlush = true })
                    {
                        string line;
                        while (_running && (line = sr.ReadLine()) != null)
                        {
                            if (line.Trim().Length == 0) continue;
                            if (Encoding.UTF8.GetByteCount(line) > _options.MaxRequestBytes)
                            {
                                WriteJson(sw, BudcadApiResponse.Err("REQUEST_TOO_LARGE", "запрос превышает MaxRequestBytes=" + _options.MaxRequestBytes));
                                continue;
                            }
                            var resp = HandleLine(line);
                            WriteJson(sw, resp);
                        }
                    }
                }
            }
            catch { /* соединение оборвано — норма для агентов */ }
        }

        /// <summary>Обработка строки-запроса: токен → dispatch. Публичен для тестов протокола
        /// без сокета (одинаковый кодовый путь — «одна истина команд»).</summary>
        public BudcadApiResponse HandleLine(string jsonRequest)
        {
            TotalRequests++;
            // Токен: проверяем ДО разбора команды — запрос без верного токена не исполняется.
            if (!string.IsNullOrEmpty(_options.Token))
            {
                try
                {
                    using var doc = System.Text.Json.JsonDocument.Parse(jsonRequest);
                    var root = doc.RootElement;
                    if (!root.TryGetProperty("token", out var tokEl) || tokEl.GetString() != _options.Token)
                        return BudcadApiResponse.Err("BAD_TOKEN", "запрос отклонён: токен не совпадает (задайте верный token или выдайте доступ без токена)");
                }
                catch { return BudcadApiResponse.Err("BAD_JSON", "запрос не является JSON (токен не проверен)"); }
            }
            var resp = BudcadCommandDispatch.ExecuteJson(_scene, jsonRequest);
            if (resp != null && resp.ok)
            {
                lock (CommandCounts)
                {
                    try
                    {
                        using var doc = System.Text.Json.JsonDocument.Parse(jsonRequest);
                        var nm = doc.RootElement.TryGetProperty("command", out var c) ? c.GetString() : "?";
                        CommandCounts[nm] = CommandCounts.TryGetValue(nm, out var n) ? n + 1 : 1;
                    }
                    catch { CommandCounts["?"] = CommandCounts.TryGetValue("?", out var n2) ? n2 + 1 : 1; }
                }
            }
            return resp;
        }

        static void WriteJson(StreamWriter sw, BudcadApiResponse resp)
            => sw.WriteLine(System.Text.Json.JsonSerializer.Serialize(resp, new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
    }
}

