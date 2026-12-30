

// BUDcad — трекер активности (v2.3-w19).
// Владелец (решение 15:59 18.11.2026): активность пишется ВСЕГДА, независимо
// от того, вошёл пользователь по логину или по дневному коду; пуш в Supabase —
// при первой возможности. Не имена событий, а оцифрованный результат:
// actions = число значимых действий за минуту, cats = битовая маска категорий:
//   1 = редактирование (SceneChanged), 2 = расчёт (завершение гидравлики),
//   4 = сохранение/экспорт (файл, DXF/SVG/PDF/PNG, CSV, БД).
// Пуш: раз в 5 минут одним батчем (POST activity_minutes, Prefer:
// resolution=merge-duplicates — upsert по уникальному индексу). Сеть недоступна —
// минуты НЕ чистятся, доливаются при следующем успешном пуше (upsert склеивает).
// Ретеншн «месяц»: раз в сутки POST rpc/prune_activity (удаляет записи >30 дней;
// функция создана на сервере SQL-скриптом/батником setup_activity_table.bat).
// Всё в try/catch: трекер не может уронить приложение. CPU/сеть: копейки.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading.Tasks;

namespace TechScheme
{
    public static class ActivityTracker
    {
        // Категории (битовая маска) — совпадают с budcad_activity_setup.sql.
        public const int CatEdit = 1;   // редактирование сцены
        public const int CatCalc = 2;   // гидравлический расчёт
        public const int CatSave = 4;   // сохранение/экспорт

        private const string SupabaseUrl = "https://pdlmdezhujnuvjvjtxuw.supabase.co/rest/v1/";
        private const string SupabaseKey = "sb_publishable_w8KcrbubAxFcol3BiMIDnA_QL0vUNLy";
        private const string AppCode = "001";

        private static readonly object _lock = new object();
        private static readonly Dictionary<DateTime, int[]> _minutes =
            new Dictionary<DateTime, int[]>(); // минута -> [actions, cats]
        private static int? _userId;            // null = вход не по логину (дневной код / до входа)
        private static int? _appId;             // разрешается лениво по app_code=001
        private static bool _started;
        private static System.Timers.Timer _pushTimer;
        private static DateTime _lastPruneDate = DateTime.MinValue;

        /// <summary>Привязка к пользователю (вызывается при успешном логине).
        /// До этого минуты копятся с user_id = null и уйдут в пуше как есть.</summary>
        public static void SetUser(int userId)
        {
            try
            {
                lock (_lock) { _userId = userId; }
                Start();
            }
            catch (Exception exSu5832) { SessionLog.Write("ТРЕКЕР: SetUser не выполнен — " + exSu5832.Message); } // v58.3.2 (С2): было catch {}
        }

        public static void Track(int cat) { Track(cat, DateTime.UtcNow); }

        /// <summary>Основная точка учёта: +1 действие категории cat в текущую минуту.</summary>
        public static void Track(int cat, DateTime nowUtc)
        {
            try
            {
                var minute = new DateTime(nowUtc.Year, nowUtc.Month, nowUtc.Day, nowUtc.Hour, nowUtc.Minute, 0, DateTimeKind.Utc);
                lock (_lock)
                {
                    if (_minutes.TryGetValue(minute, out var e))
                    {
                        e[0] += 1;
                        e[1] |= cat;
                    }
                    else
                    {
                        _minutes[minute] = new[] { 1, cat };
                    }
                }
                Start();
            }
            catch (Exception exTk5832) { SessionLog.Write("ТРЕКЕР: Track не учтён — " + exTk5832.Message); } // v58.3.2 (С2): было catch {} — учёт телеметрии не должен молча терять ошибки
        }

        private static void Start()
        {
            if (_started) return;
            _started = true;
            try
            {
                _pushTimer = new System.Timers.Timer(300000) { AutoReset = true };
                _pushTimer.Elapsed += (s, e) => { var ign = Task.Run(PushAsync); };
                _pushTimer.Start();
                // Первый пуш через 45 секунд — чтобы данные появились быстро.
                Task.Run(async () => { await Task.Delay(45000); await PushAsync(); });
            }
            catch { _started = false; }
        }

        /// <summary>Пуш всех накопленных минут. Успех → минуты сняты; неудача → остаются.</summary>
        public static async Task PushAsync()
        {
            try
            {
                int? uid; Dictionary<DateTime, int[]> snap;
                lock (_lock)
                {
                    if (_minutes.Count == 0) return;
                    uid = _userId;
                    snap = _minutes.ToDictionary(kv => kv.Key, kv => (int[])kv.Value.Clone());
                }

                if (_appId == null)
                {
                    _appId = await ResolveAppIdAsync();
                    if (_appId == null) return; // сеть недоступна — попробуем на следующем тике
                }

                var body = BuildPayload(_appId.Value, uid, snap);
                if (body == null) return;

                using (var client = new HttpClient { Timeout = TimeSpan.FromSeconds(8) })
                {
                    client.DefaultRequestHeaders.Add("apikey", SupabaseKey);
                    client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", SupabaseKey);
                    client.DefaultRequestHeaders.Add("Prefer", "resolution=merge-duplicates");
                    using var req = new HttpRequestMessage(HttpMethod.Post, SupabaseUrl + "activity_minutes")
                    { Content = new StringContent(body, Encoding.UTF8, "application/json") };
                    var res = await client.SendAsync(req);
                    if (!res.IsSuccessStatusCode) return; // минуты остаются — долив позже
                }

                lock (_lock)
                {
                    foreach (var k in snap.Keys) _minutes.Remove(k);
                }
                await PruneDailyAsync();
            }
            catch (Exception exPush5832) { SessionLog.Write("ТРЕКЕР: пуш телеметрии не выполнен — " + exPush5832.Message); } // v58.3.2 (С2): было catch {} — минуты остаются в памяти на следующий тик
        }

        /// <summary>Флаш при закрытии приложения (краткий, не мешает закрытию).</summary>
        public static void ShutdownFlush()
        {
            try { PushAsync().Wait(TimeSpan.FromSeconds(2)); }
            catch (Exception exSf5832) { SessionLog.Write("ТРЕКЕР: флаш при закрытии не завершён — " + exSf5832.Message); } // v58.3.2 (С2): было catch {}
        }

        public static string BuildPayload(int appId, int? userId, Dictionary<DateTime, int[]> minutes)
        {
            if (minutes == null || minutes.Count == 0) return null;
            var sb = new StringBuilder("[");
            int i = 0;
            foreach (var kv in minutes.OrderBy(kv => kv.Key))
            {
                if (i++ > 0) sb.Append(",");
                sb.Append("{\"app_id\":").Append(appId)
                  .Append(",\"user_id\":").Append(userId.HasValue ? userId.Value.ToString() : "null")
                  .Append(",\"minute_ts\":\"").Append(kv.Key.ToString("yyyy-MM-ddTHH:mm:ssZ"))
                  .Append("\",\"actions\":").Append(kv.Value[0])
                  .Append(",\"cats\":").Append(kv.Value[1]).Append("}");
            }
            sb.Append("]");
            return sb.ToString();
        }

        /// <summary>w76: id приложения по коду — через серверную функцию resolve_app.
        /// Таблицу apps клиент больше НЕ читает (GET apps убран санкцией БЛОКА 2.1).</summary>
        private static async Task<int?> ResolveAppIdAsync()
        {
            try
            {
                using (var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) })
                {
                    client.DefaultRequestHeaders.Add("apikey", SupabaseKey);
                    client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", SupabaseKey);
                    string body = "{\"p_app_code\":\"" + AppCode + "\"}";
                    using var req = new HttpRequestMessage(HttpMethod.Post, SupabaseUrl + "rpc/resolve_app")
                    { Content = new StringContent(body, Encoding.UTF8, "application/json") };
                    var res = await client.SendAsync(req);
                    if (!res.IsSuccessStatusCode) return null;
                    var json = await res.Content.ReadAsStringAsync();
                    using var doc = System.Text.Json.JsonDocument.Parse(json);
                    if (doc.RootElement.ValueKind != System.Text.Json.JsonValueKind.Number) return null;
                    return doc.RootElement.GetInt32();
                }
            }
            catch { return null; }
        }

        private static async Task PruneDailyAsync()
        {
            try
            {
                var today = DateTime.UtcNow.Date;
                bool need;
                lock (_lock) { need = today != _lastPruneDate; if (need) _lastPruneDate = today; }
                if (!need) return;
                using (var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) })
                {
                    client.DefaultRequestHeaders.Add("apikey", SupabaseKey);
                    client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", SupabaseKey);
                    using var req = new HttpRequestMessage(HttpMethod.Post, SupabaseUrl + "rpc/prune_activity")
                    { Content = new StringContent("{}", Encoding.UTF8, "application/json") };
                    await client.SendAsync(req); // best-effort; результат не проверяем
                }
            }
            catch (Exception exPrune5832) { SessionLog.Write("ТРЕКЕР: суточная чистка не выполнена — " + exPrune5832.Message); } // v58.3.2 (С2): было catch {} — best-effort сохранён
        }
    }
}



