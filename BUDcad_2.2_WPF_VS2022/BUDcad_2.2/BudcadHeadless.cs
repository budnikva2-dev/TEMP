
// ============================================================================
// BUDcad 2.2 — BudcadHeadless.cs (v58.9.174, ЗАДАЧА F)
// HEADLESS-CLI: пакетный режим без UI — тот же BudcadCommandDispatch.
//   Сценарий: файл JSON-массива запросов
//     [ {"command":"scene.new"},
//       {"command":"object.add","args":{"kind":"Tank","name":"Т1",...}},
//       {"command":"sim.tick","args":{"ticks":10}},
//       {"command":"export.dump","args":{"path":"out.json"}} ]
//   Запуск: BUDcad_2.2.exe --script scenario.json
//   Конвейер: stdin «запрос-JSON-в-одной-строке → ответ-JSON-строка» (без --script).
//   Ответы печаются построчно в stdout (JSON каждой строки — ответ на запрос).
//   Коды завершения: 0 — все команды ok; 2 — был хоть один ответ !ok.
// Безопасность (ТЗ 5A): выполняются только команды dispatch; сетевой активности нет.
// ============================================================================
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace TechScheme.Api
{
    public static class BudcadHeadless
    {
        /// <summary>Точка входа headless-режима. Возвращает код процесса (0/2) и текстовый
        /// протокол «запрос → ответ» (для UI-отчёта и тестов).</summary>
        public static int Run(string[] args, TextWriter echo = null)
        {
            var w = echo ?? Console.Out;
            var scene = new BudcadApiScene();
            string scriptPath = null;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--script" && i + 1 < args.Length) scriptPath = args[++i];
                else if (args[i] == "--api-port" || args[i] == "--api-token") i++; // обрабатывает BudcadApiHost, здесь пропускаем
            }
            int failed = 0;
            if (scriptPath != null)
            {
                if (!File.Exists(scriptPath))
                {
                    w.WriteLine(Json(new { ok = false, error = new { code = "FILE_NOT_FOUND", message = "сценарий не найден: " + scriptPath } }));
                    return 2;
                }
                string json;
                try { json = File.ReadAllText(scriptPath); }
                catch (Exception ex)
                {
                    w.WriteLine(Json(new { ok = false, error = new { code = "IO_ERROR", message = ex.Message } }));
                    return 2;
                }
                List<string> requests;
                try { requests = ParseScript(json); }
                catch (Exception ex)
                {
                    w.WriteLine(Json(new { ok = false, error = new { code = "BAD_SCRIPT", message = "сценарий должен быть JSON-массивом объектов-запросов: " + ex.Message } }));
                    return 2;
                }
                foreach (var req in requests)
                {
                    var resp = BudcadCommandDispatch.ExecuteJson(scene, req);
                    w.WriteLine(Json(resp));
                    if (resp == null || !resp.ok) failed++;
                }
            }
            else
            {
                // конвейер stdin: по одной JSON-строке на запрос
                string line;
                var stdin = Console.In;
                while ((line = stdin.ReadLine()) != null)
                {
                    if (line.Trim().Length == 0) continue;
                    var resp = BudcadCommandDispatch.ExecuteJson(scene, line);
                    w.WriteLine(Json(resp));
                    if (resp == null || !resp.ok) failed++;
                }
            }
            return failed == 0 ? 0 : 2;
        }

        static List<string> ParseScript(string json)
        {
            var list = new List<string>();
            using (var doc = System.Text.Json.JsonDocument.Parse(json))
            {
                var root = doc.RootElement;
                if (root.ValueKind == System.Text.Json.JsonValueKind.Array)
                    foreach (var el in root.EnumerateArray()) list.Add(el.GetRawText());
                else if (root.ValueKind == System.Text.Json.JsonValueKind.Object)
                    list.Add(root.GetRawText()); // одиночный запрос — тоже валидный сценарий
                else throw new FormatException("корень сценария — массив или объект");
            }
            return list;
        }

        internal static string Json(object o)
            => System.Text.Json.JsonSerializer.Serialize(o, new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    }
}

