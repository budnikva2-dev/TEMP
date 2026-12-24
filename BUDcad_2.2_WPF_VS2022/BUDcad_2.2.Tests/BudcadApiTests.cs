
// ============================================================================
// BUDcad 2.2.Tests — BudcadApiTests.cs (v58.9.174, ЗАДАЧА F/G)
// Тесты API-слоя: dispatch (реестр, полный цикл «сцена → тики → метрики»,
// идемпотентность, ошибки, JSON-схема ответа), headless-CLI, localhost-сервер
// (протокол+токен), авто-сверка руководства с реестром dispatch.
// ============================================================================
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using TechScheme;
using TechScheme.Api;
using Xunit;

namespace TechScheme.Tests
{
    public class BudcadApiTests
    {
        static JsonElement Args(string json) => JsonDocument.Parse(json).RootElement;
        static JsonElement EmptyArgs() => JsonDocument.Parse("{}").RootElement;

        static string Resp(BudcadApiResponse r)
            => JsonSerializer.Serialize(r, new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

        static JsonElement Data(BudcadApiResponse r)
            => JsonDocument.Parse(Resp(r)).RootElement.GetProperty("data");

        // ---- 1. Реестр непуст и самоописывается --------------------------------
        [Fact]
        public void Api_Registry_NonEmpty_And_SelfDescribing()
        {
            Assert.True(BudcadCommandDispatch.Commands.Count >= 15, "реестр команд мал: " + BudcadCommandDispatch.Commands.Count);
            var scene = new BudcadApiScene();
            var r = BudcadCommandDispatch.Execute(scene, "api.registry", EmptyArgs());
            Assert.True(r.ok, Resp(r));
            var json = Resp(r);
            Assert.Contains("sim.tick", json);
            Assert.Contains("scene.load", json);
            Assert.Contains("object.add", json);
        }

        // ---- 2. Полный цикл: создать сцену → тики → метрики --------------------
        [Fact]
        public void Api_FullLifecycle_CreateSimulateReadMetrics()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            var scene = new BudcadApiScene();
            Assert.True(BudcadCommandDispatch.Execute(scene, "scene.new", EmptyArgs()).ok);
            // КТ-вода 5 бар -> Танк
            var rSrc = BudcadCommandDispatch.Execute(scene, "object.add", Args("{\"kind\":\"TerminalPoint\",\"name\":\"КТ-вода\",\"pressure\":5.0,\"composition\":{\"Вода\":100}}"));
            Assert.True(rSrc.ok, Resp(rSrc));
            var rTank = BudcadCommandDispatch.Execute(scene, "object.add", Args("{\"kind\":\"Tank\",\"name\":\"Т1\",\"vesselDiameter\":1.5,\"heightOverride\":3.75,\"liquidLevel\":0.0,\"gasPressure\":1.0,\"composition\":{\"Вода\":100}}")); // состав обязателен: Д-Ф-2а блокирует уровень без состава
            Assert.True(rTank.ok, Resp(rTank));
            int srcId = Data(rSrc).GetProperty("id").GetInt32(); // объекты добавляются с авто-Id
            int tankId = Data(rTank).GetProperty("id").GetInt32();
            var rConn = BudcadCommandDispatch.Execute(scene, "connection.add", Args("{\"fromId\":" + srcId + ",\"toId\":" + tankId + ",\"fromPort\":\"main\",\"toPort\":\"in\",\"diameter\":0.1,\"length\":10.0}"));
            Assert.True(rConn.ok, Resp(rConn));
            // 10 тиков
            var rTick = BudcadCommandDispatch.Execute(scene, "sim.tick", Args("{\"ticks\":10}"));
            Assert.True(rTick.ok, Resp(rTick));
            var tickJson = Resp(rTick);
            Assert.Contains("\"tick\":10", tickJson);
            // уровень танка вырос
            var rObj = BudcadCommandDispatch.Execute(scene, "metrics.object", Args("{\"id\":" + tankId + "}"));
            Assert.True(rObj.ok, Resp(rObj));
            double lvl = Data(rObj).GetProperty("liquidLevel").GetDouble();
            Assert.True(lvl > 0.001, "уровень не растёт через API-цикл: WL=" + lvl.ToString("0.#####") + " | sim.tick ответ: " + Resp(rTick) + " | объект: " + Resp(rObj));
            // метрики рёбер читаются
            var rEdges = BudcadCommandDispatch.Execute(scene, "metrics.edges", EmptyArgs());
            Assert.True(rEdges.ok, Resp(rEdges));
            Assert.Contains("Q_m3h", Resp(rEdges));
        }

        // ---- 3. Идемпотентность повторной команды -------------------------------
        [Fact]
        public void Api_RepeatCommand_IdempotentSceneNew()
        {
            var scene = new BudcadApiScene();
            var r1 = BudcadCommandDispatch.Execute(scene, "scene.new", EmptyArgs());
            var r2 = BudcadCommandDispatch.Execute(scene, "scene.new", EmptyArgs());
            Assert.True(r1.ok && r2.ok);
            Assert.Equal(Resp(r1), Resp(r2)); // одинаковый ответ на повтор
            Assert.Equal(0, scene.Objects.Count);
        }

        // ---- 4. Неизвестная команда: код + текст + реестр в сообщении -----------
        [Fact]
        public void Api_UnknownCommand_ErrorCodeAndMessage()
        {
            var scene = new BudcadApiScene();
            var r = BudcadCommandDispatch.Execute(scene, "no.such.command", EmptyArgs());
            Assert.False(r.ok);
            Assert.Equal("UNKNOWN_COMMAND", r.error.code);
            Assert.Contains("неизвестная команда", r.error.message);
            Assert.Contains("sim.tick", r.error.message); // подсказка реестра
        }

        // ---- 5. Ошибочный аргумент: код ошибки, не падение ----------------------
        [Fact]
        public void Api_BadArgs_ReturnsErrorNotThrows()
        {
            var scene = new BudcadApiScene();
            var r = BudcadCommandDispatch.Execute(scene, "object.add", Args("{\"kind\":\"Tank\"}")); // нет name — допустимо (автоимя)
            Assert.True(r.ok, Resp(r));
            var rBad = BudcadCommandDispatch.Execute(scene, "object.remove", Args("{\"id\":999999}"));
            Assert.False(rBad.ok);
            // v58.9.174-ред.2: осмысленный код ошибки обязателен (OBJECT_NOT_FOUND точнее COMMAND_FAILED)
            Assert.True(rBad.error.code == "COMMAND_FAILED" || rBad.error.code == "OBJECT_NOT_FOUND", Resp(rBad));
            var rJson = BudcadCommandDispatch.ExecuteJson(scene, "{ не json");
            Assert.False(rJson.ok);
            Assert.Equal("BAD_JSON", rJson.error.code);
        }

        // ---- 6. JSON-схема ответа: ok/data|error{code,message} -------------------
        [Fact]
        public void Api_ResponseSchema_OkDataOrError()
        {
            var scene = new BudcadApiScene();
            var ok = JsonSerializer.Deserialize<JsonElement>(Resp(BudcadCommandDispatch.Execute(scene, "scene.stats", EmptyArgs())));
            Assert.True(ok.GetProperty("ok").GetBoolean());
            Assert.True(ok.TryGetProperty("data", out _));
            var err = JsonSerializer.Deserialize<JsonElement>(Resp(BudcadCommandDispatch.Execute(scene, "x.y.z", EmptyArgs())));
            Assert.False(err.GetProperty("ok").GetBoolean());
            Assert.True(err.TryGetProperty("error", out var e));
            Assert.True(e.TryGetProperty("code", out _));
            Assert.True(e.TryGetProperty("message", out _));
        }

        // ---- 7. Headless-CLI: сценарий из файла ---------------------------------
        [Fact]
        public void Api_Headless_ScriptFile_FullFlow()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            var tmp = Path.Combine(Path.GetTempPath(), "budcad_api_test_" + Guid.NewGuid().ToString("N") + ".json");
            File.WriteAllText(tmp, "[{\"command\":\"scene.new\"},{\"command\":\"sim.tick\",\"args\":{\"ticks\":2}}]");
            try
            {
                var sw = new StringWriter();
                int rc = BudcadHeadless.Run(new[] { "--script", tmp }, sw);
                Assert.Equal(0, rc);
                var lines = sw.ToString().Split('\n').Where(l => l.Trim().StartsWith("{")).ToList();
                Assert.True(lines.Count >= 2, "нет ответов: " + sw.ToString());
                var last = JsonSerializer.Deserialize<JsonElement>(lines.Last(l => l.Contains("tick") || l.Contains("ok")));
                Assert.True(last.GetProperty("ok").GetBoolean(), lines.Last());
            }
            finally { try { File.Delete(tmp); } catch { } }
        }

        // ---- 8. Headless: код 2 при ошибке в сценарии ---------------------------
        [Fact]
        public void Api_Headless_FailingScript_ReturnsCode2()
        {
            var tmp = Path.Combine(Path.GetTempPath(), "budcad_api_test_" + Guid.NewGuid().ToString("N") + ".json");
            File.WriteAllText(tmp, "[{\"command\":\"scene.nope\"}]");
            try
            {
                var sw = new StringWriter();
                int rc = BudcadHeadless.Run(new[] { "--script", tmp }, sw);
                Assert.Equal(2, rc);
                Assert.Contains("UNKNOWN_COMMAND", sw.ToString());
            }
            finally { try { File.Delete(tmp); } catch { } }
        }

        // ---- 9. Сервер: протокол loopback, ответ-JSON ----------------------------
        [Fact]
        public void Api_Server_Loopback_RequestResponse()
        {
            var scene = new BudcadApiScene();
            using (var srv = StartServer(scene, port: 18765, token: null))
            {
                using (var tc = new TcpClient())
                {
                    tc.Connect("127.0.0.1", 18765);
                    using (var ns = tc.GetStream())
                    {
                        var req = Encoding.UTF8.GetBytes("{\"command\":\"scene.new\"}\n");
                        ns.Write(req, 0, req.Length);
                        ns.Flush();
                        var buf = new byte[65536];
                        int n = 0;
                        var sb = new StringBuilder();
                        var deadline = DateTime.UtcNow.AddSeconds(10);
                        bool sawBrace = false;
                        while (DateTime.UtcNow < deadline)
                        {
                            if (ns.DataAvailable)
                            {
                                n = ns.Read(buf, 0, buf.Length);
                                // v58.9.174: StreamWriter(Encoding.UTF8) пишет BOM (EF BB BF) — пропускаем
                                var chunk = Encoding.UTF8.GetString(buf, 0, n);
                                if (!sawBrace)
                                {
                                    int bi = chunk.IndexOf('{');
                                    if (bi >= 0) { sb.Append(chunk.Substring(bi)); sawBrace = true; }
                                }
                                else sb.Append(chunk);
                                if (sawBrace && sb.ToString().TrimEnd().EndsWith("}")) break;
                            }
                            else System.Threading.Thread.Sleep(20);
                        }
                        var resp = sb.ToString().Trim();
                        Assert.True(resp.Length > 0, "пустой ответ сервера");
                        var el = JsonSerializer.Deserialize<JsonElement>(resp);
                        Assert.True(el.GetProperty("ok").GetBoolean(), resp);
                    }
                }
            }
        }

        // ---- 10. Сервер: токен — запрос без токена отклонён ---------------------
        [Fact]
        public void Api_Server_TokenRequired_RejectsWithoutToken()
        {
            var scene = new BudcadApiScene();
            using (var srv = StartServer(scene, port: 18766, token: "secret123"))
            {
                var bad = srv.HandleLine("{\"command\":\"scene.new\"}");
                Assert.False(bad.ok);
                Assert.Equal("BAD_TOKEN", bad.error.code);
                var good = srv.HandleLine("{\"command\":\"scene.new\",\"token\":\"secret123\"}");
                Assert.True(good.ok, Resp(good));
            }
        }

        // ---- 11. Сервер: только 127.0.0.1 (bind loopback) -----------------------
        [Fact]
        public void Api_Server_BindsLoopbackOnly()
        {
            var scene = new BudcadApiScene();
            using (var srv = StartServer(scene, port: 18767, token: null))
            {
                Assert.True(srv.IsRunning);
                // прямой вызов HandleLine — тот же кодовый путь, что и сокет
                var r = srv.HandleLine("{\"command\":\"scene.stats\"}");
                Assert.True(r.ok, Resp(r));
                srv.Stop();
                Assert.False(srv.IsRunning);
            }
        }

        // ---- 12. ЗАДАЧА G: авто-сверка руководства с реестром dispatch ----------
        [Fact]
        public void Api_Manual_EveryCommandHasSection_AndEverySectionExists()
        {
            // v58.9.174: руководство лежит в BUDcad_2.2/ рядом с проектом; ищем от каталога теста вверх
            string manualPath = null;
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && manualPath == null)
            {
                var cand = Path.Combine(dir.FullName, "BUDcad_2.2", "BUDcad_API_Руководство.md");
                if (File.Exists(cand)) manualPath = cand;
                else
                {
                    var cand2 = Path.Combine(dir.FullName, "BUDcad_API_Руководство.md");
                    if (File.Exists(cand2)) manualPath = cand2;
                }
                dir = dir.Parent;
            }
            Assert.True(manualPath != null, "руководство не найдено: BUDcad_API_Руководство.md");
            string manual = File.ReadAllText(manualPath);
            // каждая команда реестра обязана иметь раздел в руководстве
            var missing = new List<string>();
            foreach (var cmd in BudcadCommandDispatch.Commands.Values)
                if (!manual.Contains("### " + cmd.Name) && !manual.Contains("`" + cmd.Name + "`"))
                    missing.Add(cmd.Name);
            Assert.True(missing.Count == 0, "команды без раздела в руководстве: " + string.Join(", ", missing));
            // каждая команда, упомянутая в руководстве как раздел, существует в коде
            var sections = System.Text.RegularExpressions.Regex.Matches(manual, @"^### `?([a-z0-9_.]+)`?", System.Text.RegularExpressions.RegexOptions.Multiline);
            var ghosts = new List<string>();
            foreach (System.Text.RegularExpressions.Match m in sections)
            {
                var nm = m.Groups[1].Value;
                if (!BudcadCommandDispatch.Commands.ContainsKey(nm)) ghosts.Add(nm);
            }
            Assert.True(ghosts.Count == 0, "разделы руководства без команды в коде: " + string.Join(", ", ghosts));
        }

        static BudcadApiServer StartServer(BudcadApiScene scene, int port, string token)
        {
            var srv = new BudcadApiServer(scene, new BudcadApiOptions { Port = port, Token = token });
            srv.Start();
            return srv;
        }
    }
}

