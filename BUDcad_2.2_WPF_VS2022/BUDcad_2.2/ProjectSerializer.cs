

﻿
// ============================================================================
// BUDcad 2.2 — ProjectSerializer.cs
// Сериализация проекта в JSON: атомарная запись через временный файл (.tmp) с заменой.
// ============================================================================
using System;
using System.Drawing;
using System.IO;
using System.Text.Json;

namespace TechScheme
{
    public static class ProjectSerializer
    {
        private static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true
        };

        // v49 (оформление п.7): последняя «открытая/сохранённая» сцена — для заголовка окна
        public static string LastFile49 { get; private set; }

        public static void Save(string path, ProjectData data)
        {
            LastFile49 = path;
            // Атомарная запись: временный файл + Move (ревью п.3.6) — сбой не оставит битый JSON
            string json = JsonSerializer.Serialize(data, Options);
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, path, true); 
        }

        public static ProjectData Load(string path)
        {
            string json = File.ReadAllText(path);
            ProjectData data = JsonSerializer.Deserialize<ProjectData>(json, Options);
            if (data == null || data.Objects == null || data.Connections == null)
                throw new InvalidDataException("Файл проекта повреждён или имеет неверный формат.");
            return data;
        }

        public static string ToHex(Color c) => $"#{c.ToArgb():X8}";

        public static Color FromHex(string s) => FromHex(s, Color.FromArgb(70, 130, 200));

        public static Color FromHex(string s, Color fallback)
        {
            try
            {
                if (!string.IsNullOrEmpty(s) && s[0] == '#')
                {
                    string hex = s.Substring(1);
                    if (hex.Length == 8)
                    {
                        uint argb = Convert.ToUInt32(hex, 16);
                        return Color.FromArgb((int)argb);
                    }
                    if (hex.Length == 6)
                        return Color.FromArgb(255,
                            Convert.ToInt32(hex.Substring(0, 2), 16),
                            Convert.ToInt32(hex.Substring(2, 2), 16),
                            Convert.ToInt32(hex.Substring(4, 2), 16));
                }
            }
            catch { /* страховка v55.18: сериализация вспомогательная: сбой не влияет на данные */ }
            return fallback;
        }
    }
}

// ==============================================================================
// BUDcad 2.2 — ПОЛНЫЙ ИСХОДНЫЙ КОД (ЧАСТЬ 2 из 2)
// ==============================================================================

// ==============================================================================

// ==============================================================================



