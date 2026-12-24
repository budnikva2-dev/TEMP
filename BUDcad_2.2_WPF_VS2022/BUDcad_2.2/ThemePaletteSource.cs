

// ============================================================================
// BUDcad 2.3 — W-0 (Ж14): ThemePaletteSource — загрузка палитры из palette.json.
// ЕДИНЫЙ машинно-читаемый источник палитры: файл читают ThemeManager (WinForms,
// через статические конструкторы ThemePalette/ThemeMenuPalette) и генератор
// WPF-словаря (scripts/gen_theme_dict.py). Значения JSON обязаны быть
// бит-в-бит равны литералам ThemePalette.Light/Dark (критерий W-0 3.6:
// «цвет канвы до/после подключения JSON бит-в-бит»); файл генерируется
// скриптом из исходников — ручная правка литералов/словаря запрещена (R7).
// При любой ошибке чтения/разбора — тихий откат на скомпилированные литералы
// (UI не ломается; сбой палитры не влияет на расчёт).
// ============================================================================
using System;
using System.Drawing;
using System.IO;
using System.Text.Json;

namespace TechScheme
{
    /// <summary>Чтение palette.json (Ж14). Один файл — один источник цвета.</summary>
    public static class ThemePaletteSource
    {
        private static readonly object _sync = new object();
        private static JsonDocument _doc;
        private static bool _tried;
        private static string _pathUsed;

        /// <summary>Успешно ли загружен palette.json (для диагностики/эталонов W-0).</summary>
        public static bool Loaded
        {
            get { EnsureLoaded(); return _doc != null; }
        }

        /// <summary>Путь к фактически прочитанному файлу (или null).</summary>
        public static string SourcePath
        {
            get { EnsureLoaded(); return _pathUsed; }
        }

        private static void EnsureLoaded()
        {
            if (_tried) return;
            lock (_sync)
            {
                if (_tried) return;
                _tried = true;
                try
                {
                    string baseDir = AppContext.BaseDirectory;
                    string[] probes =
                    {
                        Path.Combine(baseDir, "palette.json"),
                        Path.Combine(Environment.CurrentDirectory ?? ".", "palette.json"),
                        Path.Combine(baseDir, "..", "palette.json"),
                        Path.Combine(baseDir, "..", "..", "palette.json"),
                        Path.Combine(baseDir, "..", "..", "..", "palette.json"),
                        Path.Combine(baseDir, "..", "..", "..", "..", "palette.json"),
                    };
                    foreach (var p in probes)
                    {
                        try
                        {
                            if (!File.Exists(p)) continue;
                            _doc = JsonDocument.Parse(File.ReadAllText(p));
                            _pathUsed = Path.GetFullPath(p);
                            break;
                        }
                        catch { /* следующий кандидат зонда */ }
                    }
                }
                catch { /* без палитры — литералы */ }
            }
        }

        /// <summary>Значение palette.json → Color: "#AARRGGBB"/"#RRGGBB" или имя
        /// именованного цвета (DimGray/White — Color.Equals строг к состоянию NamedColor,
        /// раундтрип именованных литералов обязан давать именованные экземпляры).
        /// null при невалидности (фолбэк на литерал).</summary>
        public static Color? ParseHex(string hex)
        {
            if (string.IsNullOrWhiteSpace(hex)) return null;
            var s = hex.Trim();
            try
            {
                if (s.Length == 9 && s[0] == '#')
                    return Color.FromArgb(unchecked((int)Convert.ToUInt32(s.Substring(1), 16)));
                if (s.Length == 7 && s[0] == '#')
                    return Color.FromArgb(0xFF, Convert.ToInt32(s.Substring(1, 2), 16),
                        Convert.ToInt32(s.Substring(3, 2), 16), Convert.ToInt32(s.Substring(5, 2), 16));
                if (s.Length > 0 && char.IsLetter(s[0]))
                {
                    var named = Color.FromName(s); // FromName даёт именованный экземпляр (равен литералу Color.X)
                    return named.IsEmpty ? (Color?)null : named;
                }
            }
            catch { }
            return null;
        }

        /// <summary>Достать строку по пути разделов ["canvas","dark","LabelFg"]. null — нет пути.</summary>
        public static string GetString(params string[] path)
        {
            EnsureLoaded();
            if (_doc == null || path == null || path.Length == 0) return null;
            try
            {
                JsonElement el = _doc.RootElement;
                foreach (var seg in path)
                {
                    if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(seg, out el))
                        return null;
                }
                return el.ValueKind == JsonValueKind.String ? el.GetString() : null;
            }
            catch { return null; }
        }

        /// <summary>Цвет по пути разделов; fallback — переданное значение по умолчанию.</summary>
        public static Color GetColor(Color fallback, params string[] path)
        {
            var parsed = ParseHex(GetString(path));
            return parsed ?? fallback;
        }

        /// <summary>ThemePalette из JSON-секции canvas.dark / canvas.light.
        /// null — файл не читается или секция неполна (вызовет откат на литералы).</summary>
        public static ThemePalette BuildThemePalette(bool dark)
        {
            EnsureLoaded();
            if (_doc == null) return null;
            try
            {
                string section = dark ? "dark" : "light";
                Color?[] c =
                {
                    Get("canvas", section, "CanvasBgTop"), Get("canvas", section, "CanvasBgBottom"), Get("canvas", section, "CanvasBgSolid"),
                    Get("canvas", section, "GridMinor"), Get("canvas", section, "GridMajor"),
                    Get("canvas", section, "AxisX"), Get("canvas", section, "AxisY"),
                    Get("canvas", section, "ScaleBar"), Get("canvas", section, "ScaleBarText"),
                    Get("canvas", section, "LabelPlate"), Get("canvas", section, "LabelPlateSel"),
                    Get("canvas", section, "LabelFg"), Get("canvas", section, "LabelFgSel"),
                    Get("canvas", section, "BendPlate"), Get("canvas", section, "BendFg"),
                    Get("canvas", section, "InfoPlate"), Get("canvas", section, "InfoFg"),
                    Get("canvas", section, "ObjectTextPrimary"), Get("canvas", section, "ObjectTextSecondary"),
                    Get("canvas", section, "ObjectTextInfo"), Get("canvas", section, "ShadowColor"),
                    Get("canvas", section, "FlowColor"),
                    Get("canvas", section, "FormBg"), Get("canvas", section, "FormFg"),
                    Get("canvas", section, "PanelBg"), Get("canvas", section, "ButtonBg"), Get("canvas", section, "ButtonFg"),
                    Get("canvas", section, "InputBg"), Get("canvas", section, "InputFg"), Get("canvas", section, "InputBorder"),
                    Get("canvas", section, "GridBg"), Get("canvas", section, "GridAlt"), Get("canvas", section, "GridHeader"),
                    Get("canvas", section, "MenuBg"), Get("canvas", section, "MenuFg"), Get("canvas", section, "MenuHover"),
                    Get("canvas", section, "LinkFg"),
                };
                if (c.Length != 37) return null;
                foreach (var cc in c) if (cc == null) return null;
                return new ThemePalette(dark,
                    c[0].Value, c[1].Value, c[2].Value, c[3].Value, c[4].Value, c[5].Value, c[6].Value,
                    c[7].Value, c[8].Value, c[9].Value, c[10].Value, c[11].Value, c[12].Value,
                    c[13].Value, c[14].Value, c[15].Value, c[16].Value, c[17].Value, c[18].Value,
                    c[19].Value, c[20].Value, c[21].Value, c[22].Value, c[23].Value, c[24].Value,
                    c[25].Value, c[26].Value, c[27].Value, c[28].Value, c[29].Value, c[30].Value,
                    c[31].Value, c[32].Value, c[33].Value, c[34].Value, c[35].Value, c[36].Value);
            }
            catch { return null; }
        }

        private static Color? Get(params string[] path) => ParseHex(GetString(path));
    }
}
