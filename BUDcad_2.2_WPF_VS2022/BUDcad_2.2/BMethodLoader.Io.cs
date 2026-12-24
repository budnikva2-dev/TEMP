

// v58 (реестр п.120, Т2): формат метода расчётного терминала (.bmethod) — ЕДИНЫЙ
// НОСИТЕЛЬ ВСЕГО (решение владельца 15.11): манифест + визуал + математика +
// требования к входам/выходам + параметры. Редактирование из BUDcad НЕ делается —
// только внешняя утилита BUDcadMethodEditor + новая подгрузка.
// Файл читается при подгрузке/открытии проекта; математика валидируется и
// компилируется (дерево, без reflection в тике — подготовка к Т3).
// ЭТА МОДЕЛЬ ОБЩАЯ: включается и в BUDcad 2.2, и в утилиту (единый источник).
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;

// =============================================================================
// BUDcad 2.2 — BMethodLoader.Io.cs
// Загрузка манифеста (Parse/HashOf/TryLoadFile).
// ==============================================================================
using TechScheme;

namespace TechScheme
{
    /// <summary>v82 (ревью Р.19): partial-файл сплита BMethodLoader.</summary>
    public static partial class BMethodLoader
    {
        public static BMethodManifest Parse(string json, out List<string> errors)
        {
            errors = new List<string>();
            BMethodManifest m = null;
            try { m = JsonSerializer.Deserialize<BMethodManifest>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }); }
            catch (Exception ex) { errors.Add("JSON не разобран: " + ex.Message); return null; }
            if (m == null) { errors.Add("JSON пуст или не объект манифеста"); return null; }
            Validate(m, errors);
            return m;
        }

        public static string HashOf(string text)
        {
            using (var sha = SHA256.Create())
            {
                var b = sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(text ?? ""));
                var sb = new System.Text.StringBuilder(b.Length * 2);
                foreach (var x in b) sb.Append(x.ToString("x2"));
                return sb.ToString();
            }
        }

        public static BMethodManifest TryLoadFile(string path, out string hash, out List<string> errors)
        {
            hash = null; errors = new List<string>();
            try
            {
                string json = File.ReadAllText(path);
                hash = HashOf(json);
                return Parse(json, out errors);
            }
            catch (Exception ex) { errors.Add("файл не прочитан: " + ex.Message); return null; }
        }
    }
}



