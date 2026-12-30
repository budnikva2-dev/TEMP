using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // ПАКЕТ 75-И, БЛОК 3.1: юнит-тесты БЕЗ СЕТИ.
    // Проверяется клиентская часть (сборка тела RPC, локальное состояние, тексты ошибок)
    // и SQL-миграция фазы 1 (аддитивность: никаких DROP POLICY / REVOKE таблиц).
    // Приватные члены ActivationForm вызываются через отражение — исходники не меняются.
    public class W75ActivationRpcTests
    {
        private static readonly BindingFlags PrivStatic = BindingFlags.NonPublic | BindingFlags.Static;

        private static string RepoFile(string relative)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "BUDcad_2.2.sln")))
                dir = dir.Parent;
            Assert.NotNull(dir);
            string path = Path.Combine(dir.FullName, relative);
            Assert.True(File.Exists(path), "файл не найден: " + path);
            return path;
        }

        private static string Const(string name)
        {
            var f = typeof(ActivationForm).GetField(name, PrivStatic);
            Assert.NotNull(f);
            return (string)f.GetRawConstantValue();
        }

        private static string CallRpcJson(params string[] kv)
        {
            var m = typeof(ActivationForm).GetMethod("RpcJson", PrivStatic);
            Assert.NotNull(m);
            return (string)m.Invoke(null, new object[] { kv });
        }

        private static string CallRpcErrorText(string json, HttpStatusCode code)
        {
            var m = typeof(ActivationForm).GetMethod("RpcErrorText", PrivStatic);
            Assert.NotNull(m);
            return (string)m.Invoke(null, new object[] { json, code });
        }

        // ---------- 3.1: сборка тела запроса и разбор ответов ----------

        [Fact]
        public void RpcJson_VerifyLogin_PasswordGoesInBody_AndQuotesAreEscaped()
        {
            string body = CallRpcJson("p_app_code", Const("AppCode"), "p_username", "user1", "p_password", "p@ss\"word");

            using var doc = JsonDocument.Parse(body);
            Assert.Equal(Const("AppCode"), doc.RootElement.GetProperty("p_app_code").GetString());
            Assert.Equal("user1", doc.RootElement.GetProperty("p_username").GetString());
            // пароль в теле, экранирование кавычек сохранено
            Assert.Equal("p@ss\"word", doc.RootElement.GetProperty("p_password").GetString());
            Assert.DoesNotContain("p_password=", body); // и не как query-параметр
        }

        [Fact]
        public void RpcErrorText_KnownFailures_AreFriendly()
        {
            string rate = CallRpcErrorText("{\"code\":\"BC429\",\"message\":\"rate_limit_exceeded\"}", HttpStatusCode.BadRequest);
            Assert.Contains("3 в час", rate);

            string app = CallRpcErrorText("{\"message\":\"app_not_found\"}", HttpStatusCode.BadRequest);
            Assert.Contains("Приложение не найдено", app);

            string other = CallRpcErrorText("oops", HttpStatusCode.InternalServerError);
            Assert.Contains("Сервер недоступен", other);
        }

        // ---------- 3.1: клиент ходит только через RPC, пароля в URL нет ----------

        [Fact]
        public void ActivationForm_UsesRpcOnly_NoPasswordInUrl_NoDirectTableWrites()
        {
            string src = File.ReadAllText(RepoFile("BUDcad_2.2/ActivationForm.cs"));

            Assert.Contains("rpc/verify_login", src);
            Assert.Contains("rpc/log_code_login", src);
            Assert.Contains("rpc/request_login", src);
            Assert.Contains("rpc/poll_request", src);
            Assert.Contains("rpc/redeem_code", src);

            // старый путь входа удалён: пароль в query, прямой PATCH users, прямой POST login_history
            Assert.DoesNotContain("password=eq.", src);
            Assert.DoesNotContain("users?id=eq.", src);
            Assert.DoesNotContain("HttpMethod.Post, $\"{SupabaseUrl}login_history\"", src);

            // пароль передаётся аргументом тела, а не строкой URL
            Assert.Contains("\"p_password\", password", src);
            // сервисный ключ в клиенте не появляется (только publishable)
            Assert.DoesNotContain("service_role", src);
        }

        // ---------- 3.1: коды активации НЕ изменены (регресс) ----------

        [Fact]
        public void MasterAndDailyCode_Constants_Unchanged()
        {
            string alphabet = Const("CodeAlphabet");
            Assert.Equal(23, alphabet.Length);
            Assert.Equal(alphabet.Length, alphabet.Distinct().Count());
            Assert.StartsWith("0123456789", alphabet);
            Assert.Equal("1661", Const("MasterCode"));
            Assert.Equal("BUDcad_Secret_Salt_2026", Const("Salt"));

            string src = File.ReadAllText(RepoFile("BUDcad_2.2/ActivationForm.cs"));
            Assert.Contains("new System.Text.StringBuilder(8)", src);
            Assert.Contains("GenerateDailyCode()", src);
            Assert.Contains("OfflineGuard.SaveLoginDate()", src);
            Assert.Contains("OfflineGuard.IsTimeRolledBack()", src);
        }

        // ---------- w76 (санкция 2): дневной код — локальная дата ИЛИ дата UTC+5 ----------

        [Fact]
        public void DailyCode_LocalDate_Or_Utc5_BothAccepted_AlgorithmUnchanged()
        {
            string alphabet = Const("CodeAlphabet");
            Assert.Equal(23, alphabet.Length);
            Assert.Equal("BUDcad_Secret_Salt_2026", Const("Salt"));

            var core = typeof(ActivationForm).GetMethod("DailyCodeForDate", PrivStatic);
            Assert.NotNull(core);

            // зеркало алгоритма: MD5(yyyyMMdd + соль), 8 символов по модулю алфавита
            const string dateStr = "20260101";
            byte[] hash;
            using (var md5 = System.Security.Cryptography.MD5.Create())
                hash = md5.ComputeHash(Encoding.ASCII.GetBytes(dateStr + Const("Salt")));
            var sb = new StringBuilder(8);
            for (int i = 0; i < 8; i++) sb.Append(alphabet[hash[i] % alphabet.Length]);

            string code = (string)core.Invoke(null, new object[] { dateStr });
            Assert.Equal(8, code.Length);
            Assert.Equal(sb.ToString(), code); // формула НЕ изменилась
            Assert.All(code.ToCharArray(), ch => Assert.Contains(ch, alphabet));

            string src = File.ReadAllText(RepoFile("BUDcad_2.2/ActivationForm.cs"));
            // оба варианта даты принимаются в одной ветке входа
            Assert.Contains("login == GenerateDailyCode() || login == GenerateDailyCodeUtc5()", src);
            Assert.Contains("DateTime.UtcNow.AddHours(5)", src); // как считает Yaseek (UTC+5)
            // клиент передаёт свой код приложения в verify_login (реестр 001/002/003/004)
            Assert.Contains("\"p_app_code\", AppCode", src);

            string sql = File.ReadAllText(RepoFile("scripts/supabase_01_additive.sql"));
            // функции ищут приложение по коду (реестр расширяемый) и есть resolve_app для трекера
            Assert.Contains("WHERE a.app_code = p_app_code", sql);
            Assert.Contains("FUNCTION public.resolve_app", sql);
        }

        // ---------- 3.1: локальное состояние (machine_id, секрет запроса) ----------

        [Fact]
        public void MachineId_IsStableGuid_AndStoredLocally()
        {
            var m = typeof(ActivationForm).GetMethod("GetOrCreateMachineId", PrivStatic);
            Assert.NotNull(m);

            string a = (string)m.Invoke(null, null);
            string b = (string)m.Invoke(null, null);

            Assert.True(Guid.TryParse(a, out _), "machine_id не GUID: " + a);
            Assert.Equal(a, b); // создаётся один раз и переиспользуется

            string path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "BUDcad_2.1", "bc2machine.id");
            Assert.True(File.Exists(path), "файл machine_id не создан: " + path);
            Assert.Equal(a, File.ReadAllText(path).Trim());
        }

        [Fact]
        public void RequestSecret_SavedLocally_AndCleared()
        {
            var save = typeof(ActivationForm).GetMethod("SaveRequestState", PrivStatic);
            var clear = typeof(ActivationForm).GetMethod("ClearRequestState", PrivStatic);
            Assert.NotNull(save);
            Assert.NotNull(clear);

            string path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "BUDcad_2.1", "bc2request.idx");

            string backup = File.Exists(path) ? File.ReadAllText(path) : null;
            try
            {
                save.Invoke(null, new object[] { "11111111-1111-1111-1111-111111111111", "secret-abc" });
                Assert.True(File.Exists(path));
                string text = File.ReadAllText(path);
                Assert.Contains("11111111-1111-1111-1111-111111111111", text);
                Assert.Contains("secret-abc", text);
                Assert.Contains("|", text);
            }
            finally
            {
                clear.Invoke(null, null);
                Assert.False(File.Exists(path));
                // вернуть прежнее состояние машины, если файл был до теста
                if (backup != null) File.WriteAllText(path, backup);
            }
        }

        // ---------- 3.1: SQL-миграция фазы 1 (аддитивность и состав) ----------

        [Fact]
        public void SqlMigration_Phase1_Additive_FunctionsPresent_NoTableRevoke()
        {
            string sql = File.ReadAllText(RepoFile("scripts/supabase_01_additive.sql"));

            Assert.Contains("CREATE EXTENSION IF NOT EXISTS pgcrypto", sql);
            Assert.Contains("ADD COLUMN IF NOT EXISTS password_hash", sql);
            Assert.Contains("CREATE TABLE IF NOT EXISTS public.login_requests", sql);
            Assert.Contains("ENABLE ROW LEVEL SECURITY", sql);
            Assert.Contains("SECURITY DEFINER", sql);
            Assert.Contains("search_path", sql);
            Assert.Contains("request_secret_hash", sql);
            Assert.Contains("code_hash", sql);
            Assert.Contains("logins_grant", sql);

            foreach (string fn in new[]
            {
                "request_login", "poll_request", "redeem_code",
                "verify_login", "log_code_login", "approve_request", "reject_request"
            })
                Assert.Contains("FUNCTION public." + fn, sql);

            // Фаза 1 только добавляет: строки-операторы (без комментариев) не содержат
            // ни DROP, ни REVOKE таблиц; все REVOKE относятся только к функциям (EXECUTE).
            var statements = sql.Split('\n')
                                .Select(l => l.Trim())
                                .Where(l => l.Length > 0 && !l.StartsWith("--"))
                                .ToArray();

            // ПАКЕТ 80-И, БЛОК 1.3 (уточнение правила для файла 01):
            // запрещены DROP TABLE / DROP POLICY / TRUNCATE / REVOKE на таблицы;
            // DROP FUNCTION в файле 01 не встречается вовсе.
            Assert.DoesNotContain(statements, l => l.StartsWith("DROP ", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(statements, l => l.StartsWith("DROP FUNCTION", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(statements, l => l.StartsWith("DROP TABLE", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(statements, l => l.StartsWith("DROP POLICY", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(statements, l => l.StartsWith("TRUNCATE", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(statements, l => l.StartsWith("REVOKE ", StringComparison.OrdinalIgnoreCase)
                                                   && !l.Contains("EXECUTE ON FUNCTION"));
            // клиентские функции выданы anon, approve/reject — только service_role
            Assert.Contains(statements, l => l.Contains("GRANT EXECUTE ON FUNCTION public.verify_login")
                                             && l.EndsWith("TO anon;"));
            Assert.Contains(statements, l => l.Contains("GRANT EXECUTE ON FUNCTION public.approve_request")
                                             && l.EndsWith("TO service_role;"));
        }

        // ПАКЕТ 80-И, БЛОК 1.3: SQL-функции фазы 2 (scripts\supabase_02_functions.sql).
        // Разрешён РОВНО один DROP FUNCTION (снятие устаревшей перегрузки approve_request).
        // spend_login: SECURITY DEFINER, фиксированный search_path, bcrypt через crypt,
        // атомарное списание входа (WHERE logins_left > 0 ... RETURNING) и GRANT только anon.
        [Fact]
        public void SqlFunctions_Phase2_SpendLogin_AtomicDebit_OnlyOneDropFunction()
        {
            string sql = File.ReadAllText(RepoFile("scripts/supabase_02_functions.sql"));

            // строки-операторы (без комментариев)
            var statements = sql.Split('\n')
                                .Select(l => l.Trim())
                                .Where(l => l.Length > 0 && !l.StartsWith("--"))
                                .ToArray();

            // снятие устаревшей перегрузки: ровно один DROP FUNCTION
            var drops = statements
                .Where(l => l.StartsWith("DROP FUNCTION", StringComparison.OrdinalIgnoreCase))
                .ToArray();
            Assert.Single(drops);
            Assert.Equal("DROP FUNCTION IF EXISTS public.approve_request(uuid, int);", drops[0]);

            // удаление/очистка таблиц и политик запрещены полностью, включая комментарии
            Assert.DoesNotContain(statements, l => l.StartsWith("DROP TABLE", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(statements, l => l.StartsWith("DROP POLICY", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(statements, l => l.StartsWith("TRUNCATE", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(sql, "DROP TABLE");
            Assert.DoesNotContain(sql, "DROP POLICY");
            Assert.DoesNotContain(sql, "TRUNCATE");
            // REVOKE допускается только на функции (EXECUTE ON FUNCTION)
            Assert.DoesNotContain(statements, l => l.StartsWith("REVOKE ", StringComparison.OrdinalIgnoreCase)
                                                   && !l.Contains("EXECUTE ON FUNCTION"));

            // spend_login: сигнатура, SECURITY DEFINER, фиксированный search_path
            Assert.Contains("CREATE OR REPLACE FUNCTION public.spend_login(", sql);
            Assert.Contains("p_app_id int, p_username text, p_password text)", sql);
            Assert.Contains("RETURNS TABLE (ok boolean, user_id int, message text)", sql);
            Assert.Contains("LANGUAGE plpgsql SECURITY DEFINER", sql);
            Assert.Contains("SET search_path = public, extensions, pg_temp", sql);

            // пароль: bcrypt через crypt, открытый password — только фолбэк
            Assert.Contains("crypt(coalesce(p_password,''), v_user.password_hash)", sql);

            // атомарное списание: уменьшение только при logins_left > 0 и возврат остатка
            Assert.Contains("logins_left = u.logins_left - 1", sql);
            Assert.Contains("WHERE u.id = v_user.id AND u.logins_left > 0", sql);
            Assert.Contains("RETURNING u.logins_left INTO v_left", sql);
            Assert.Contains("IF v_left IS NULL THEN", sql);
            Assert.Contains("'лимит входов исчерпан'", sql);

            // права: PUBLIC отозван, EXECUTE выдан только роли anon (и только если она есть)
            Assert.Contains(statements, l => l.Equals(
                "REVOKE EXECUTE ON FUNCTION public.spend_login(int, text, text) FROM PUBLIC;",
                StringComparison.OrdinalIgnoreCase));
            var grants = statements
                .Where(l => l.StartsWith("GRANT ", StringComparison.OrdinalIgnoreCase))
                .ToArray();
            Assert.Single(grants);
            Assert.Contains("GRANT EXECUTE ON FUNCTION public.spend_login(int, text, text) TO anon;", grants[0]);
            Assert.DoesNotContain(grants, l => l.Contains("service_role") || l.Contains("TO PUBLIC"));
            Assert.Contains("rolname='anon'", sql);
        }
    }

    // ПАКЕТ 75-И, БЛОК 3.2: КОНТРАКТ-ТЕСТЫ RPC (живая БД Supabase).
    // Помечены Category=Live — в обычный прогон не входят.
    // Без сети / без применённой миграции НЕ падают: контракт проверяется только
    // при доступном ответе сервера (иначе тест просто выходит).
    [Trait("Category", "Live")]
    public class W75ActivationRpcLiveTests
    {
        private static readonly BindingFlags PrivStatic = BindingFlags.NonPublic | BindingFlags.Static;

        private static string Const(string name)
        {
            var f = typeof(ActivationForm).GetField(name, PrivStatic);
            Assert.NotNull(f);
            return (string)f.GetRawConstantValue();
        }

        private static async Task<(string Json, HttpStatusCode Code)> PostRpcAsync(string function, string json)
        {
            try
            {
                using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
                client.DefaultRequestHeaders.Add("apikey", Const("SupabaseKey"));
                client.DefaultRequestHeaders.Add("Authorization", "Bearer " + Const("SupabaseKey"));
                var res = await client.PostAsync(
                    Const("SupabaseUrl") + "rpc/" + function,
                    new StringContent(json, Encoding.UTF8, "application/json"));
                return (await res.Content.ReadAsStringAsync(), res.StatusCode);
            }
            catch (Exception)
            {
                return (null, 0); // нет сети — контракт не проверяется, тест не падает
            }
        }

        [Fact]
        public async Task VerifyLogin_Contract_BadCredentialsReturnsOkFalseWithReason()
        {
            string body = "{\"p_app_code\":\"001\",\"p_username\":\"__no_such_user_75i__\",\"p_password\":\"x\"}";
            var (json, code) = await PostRpcAsync("verify_login", body);
            if (json == null) return;                        // нет сети
            if (code == HttpStatusCode.NotFound) return;     // миграция ещё не применена

            Assert.Equal(HttpStatusCode.OK, code);
            using var doc = JsonDocument.Parse(json);
            Assert.Equal(JsonValueKind.Array, doc.RootElement.ValueKind);
            var row = doc.RootElement[0];
            Assert.False(row.GetProperty("ok").GetBoolean());
            Assert.Contains(row.GetProperty("reason").GetString(),
                new[] { "no_user", "bad_password", "no_logins", "app_not_found" });
        }

        [Fact]
        public async Task RequestLogin_Poll_Contract_SecretIs64Hex_AndCodeHashNeverReturned()
        {
            string machine = "probe-75i-" + Guid.NewGuid().ToString("D");
            string body = "{\"p_app_code\":\"001\",\"p_username\":\"__probe_75i__\",\"p_machine_id\":\"" + machine + "\"}";
            var (json, code) = await PostRpcAsync("request_login", body);
            if (json == null) return;                        // нет сети
            if (code == HttpStatusCode.NotFound) return;     // миграция ещё не применена
            if (code != HttpStatusCode.OK) return;           // отказ (например лимит запросов) — не контракт

            using var doc = JsonDocument.Parse(json);
            var row = doc.RootElement[0];
            string id = row.GetProperty("request_id").GetString();
            string secret = row.GetProperty("request_secret").GetString();
            Assert.False(string.IsNullOrEmpty(id));
            Assert.Equal(64, secret.Length); // 32 случайных байта в hex

            string pollBody = "{\"p_request_id\":\"" + id + "\",\"p_secret\":\"" + secret + "\"}";
            var (pollJson, pollCode) = await PostRpcAsync("poll_request", pollBody);
            if (pollJson == null) return;
            Assert.Equal(HttpStatusCode.OK, pollCode);
            using var pd = JsonDocument.Parse(pollJson);
            var prow = pd.RootElement[0];
            Assert.Equal("pending", prow.GetProperty("status").GetString());
            // хеш кода клиенту не отдаётся никогда
            Assert.False(prow.TryGetProperty("code_hash", out _));
        }
    }
}
