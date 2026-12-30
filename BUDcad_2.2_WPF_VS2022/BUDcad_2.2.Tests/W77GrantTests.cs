using System;
using System.IO;
using System.Linq;
using Xunit;

namespace TechScheme.Tests
{
    // ПАКЕТ 77-И, БЛОК 2: тесты выдачи входов (без сети, как W75ActivationRpcTests).
    // The real logic lives in the SQL functions, so the migration text is checked:
    // atomic decrement, separation of permanent and temporary logins, one-time code
    // redemption and role boundaries (anon must not reach approve/reject/set_password).
    public class W77GrantTests
    {
        private const string Migration = "scripts/supabase_01_additive.sql";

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

        private static string SqlText() => File.ReadAllText(RepoFile(Migration));

        /// <summary>Returns the full text of one SECURITY DEFINER function from the migration.</summary>
        private static string FunctionBody(string name)
        {
            string sql = SqlText();
            int start = sql.IndexOf("CREATE OR REPLACE FUNCTION public." + name + "(", StringComparison.Ordinal);
            Assert.True(start >= 0, "функция не найдена в миграции: " + name);
            int end = sql.IndexOf("$$;", start, StringComparison.Ordinal);
            Assert.True(end > start, "не найден конец тела функции: " + name);
            return sql.Substring(start, end - start);
        }

        /// <summary>Non-comment SQL statements (same filter as the W75 phase-1 test).</summary>
        private static string[] Statements() =>
            SqlText().Split('\n')
                     .Select(l => l.Trim())
                     .Where(l => l.Length > 0 && !l.StartsWith("--"))
                     .ToArray();

        // ---------- 2.1: постоянный вход списывает users.logins_left атомарно ----------

        [Fact]
        public void VerifyLogin_DecrementsUsersLoginsLeft_Atomically()
        {
            string body = FunctionBody("verify_login");

            // decrement happens in a single UPDATE guarded by logins_left > 0
            Assert.Contains("UPDATE public.users u", body);
            Assert.Contains("SET logins_left = u.logins_left - 1", body);
            Assert.Contains("AND u.logins_left > 0", body);
            Assert.Contains("RETURNING u.logins_left INTO v_left", body);

            // lost race (or zero balance) means no login is granted
            Assert.Contains("IF v_left IS NULL THEN", body);
            Assert.Contains("'no_logins'", body);
        }

        // ---------- 2.2: временный вход списывает login_grants и не трогает users ----------

        [Fact]
        public void RedeemCode_DecrementsGrantOnly_UsersLoginsLeftUntouched()
        {
            string body = FunctionBody("redeem_code");

            Assert.Contains("UPDATE public.login_grants g", body);
            Assert.Contains("SET logins_left = g.logins_left - 1", body);
            // expired or exhausted grants are never consumed
            Assert.Contains("AND g2.logins_left > 0", body);
            Assert.Contains("AND g2.expires_at > now()", body);
            // nothing left to consume -> false, no login granted
            Assert.Contains("IF v_left IS NULL THEN", body);
            Assert.Contains("RETURN QUERY SELECT false, v_user_id, 0; RETURN;", body);

            // permanent balance is not touched by the temporary path
            Assert.DoesNotContain("UPDATE public.users", body);
            Assert.DoesNotContain("SET logins_left = u.logins_left", body);
        }

        // ---------- 2.3: код одноразовый ----------

        [Fact]
        public void RedeemCode_IsOneTime_SecondRedeemIsRejected()
        {
            string body = FunctionBody("redeem_code");

            // row lock serialises concurrent redeems of the same request
            Assert.Contains("FOR UPDATE", body);
            // only an approved request may be redeemed
            Assert.Contains("IF v_row.status <> 'approved' THEN", body);
            // successful redeem flips the request to used, so any repeat hits the guard above
            Assert.Contains("SET status = 'used', used_at = now()", body);
            // the code itself is compared against the bcrypt hash
            Assert.Contains("v_row.code_hash <> crypt(coalesce(p_code, ''), v_row.code_hash)", body);
        }

        // ---------- 2.4: пароль не в URL, approve/reject/set_password недоступны anon ----------

        [Fact]
        public void Password_NotInUrl_AndServiceFunctions_AreNotCallableByAnon()
        {
            string client = File.ReadAllText(RepoFile("BUDcad_2.2/ActivationForm.cs"));
            Assert.Contains("\"p_password\", password", client);   // password goes in the RPC body
            Assert.DoesNotContain("p_password=", client);          // and never as a query parameter

            var statements = Statements();

            foreach (string fn in new[] { "approve_request", "reject_request", "set_user_password" })
            {
                // no anon grant anywhere, and an explicit revoke from anon is present
                Assert.DoesNotContain(statements, l => l.Contains("GRANT EXECUTE ON FUNCTION public." + fn)
                                                       && l.EndsWith("TO anon;"));
                Assert.Contains(statements, l => l.Contains("REVOKE EXECUTE ON FUNCTION public." + fn)
                                                 && l.EndsWith("FROM anon;"));

                // second line of defence inside the function body itself
                string body = FunctionBody(fn);
                Assert.Contains("v_role <> 'service_role'", body);
                Assert.Contains("'forbidden' USING ERRCODE = 'BC403'", body);
            }

            // and service_role does hold the grants
            Assert.Contains(statements, l => l.Contains("GRANT EXECUTE ON FUNCTION public.approve_request")
                                             && l.EndsWith("TO service_role;"));
            Assert.Contains(statements, l => l.Contains("GRANT EXECUTE ON FUNCTION public.reject_request")
                                             && l.EndsWith("TO service_role;"));
            Assert.Contains(statements, l => l.Contains("GRANT EXECUTE ON FUNCTION public.set_user_password")
                                             && l.EndsWith("TO service_role;"));
            // client functions stay reachable for anon
            Assert.Contains(statements, l => l.Contains("GRANT EXECUTE ON FUNCTION public.verify_login")
                                             && l.EndsWith("TO anon;"));
            Assert.Contains(statements, l => l.Contains("GRANT EXECUTE ON FUNCTION public.redeem_code")
                                             && l.EndsWith("TO anon;"));
        }

        // ---------- 1.1/ГЕЙТ 1 (регресс): оба пароля пишутся, NULL не используется ----------

        [Fact]
        public void ApproveRequest_And_SetUserPassword_FillBothPasswordColumns()
        {
            string approve = FunctionBody("approve_request");
            // plain password is stored for the panel (owner's sanction), hash alongside it
            Assert.Contains("VALUES (v_row.app_id, v_row.username, v_pwd, crypt(v_pwd, gen_salt('bf', 10)), 0)", approve);
            Assert.DoesNotContain(", NULL, crypt(", approve);
            // a new user still starts with zero permanent logins (temporary grant is separate)
            Assert.Contains("INSERT INTO public.login_grants", approve);

            string setPwd = FunctionBody("set_user_password");
            Assert.Contains("password_hash = crypt(p_password, gen_salt('bf', 10))", setPwd);
            Assert.Contains("= p_password", setPwd);
        }
    }
}
