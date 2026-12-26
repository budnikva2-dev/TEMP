using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Windows.Forms;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    /// <summary>ПАКЕТ 74-И, Блок 4 (Q1а): измерения окон вместо чтения текста исходников.
    /// Геометрия (нет вертикальных наездов, центровка подписи ±1 px) на 5 смещениях
    /// прокрутки, поимённый список полей и численное сравнение цветов с palette.json.</summary>
    public class ModernWindowsMeasurementsTests
    {
        private const int LabelTolPx = 1;

        // ================= 1) ОКНО СВОЙСТВ СВЯЗИ: ГЕОМЕТРИЯ =================

        /// <summary>Панель свойств связи (ConnectionPropertiesForm._mainPanel) на пяти смещениях
        /// прокрутки: подпись по центру своего поля (±1 px), соседние строки не наезжают.</summary>
        [Fact]
        public void ConnectionProperties_Geometry_At5ScrollOffsets()
        {
            string failure = RunOnSta(() =>
            {
                var fails = new List<string>();
                using (var canvas = new CanvasControl())
                {
                    var conn = new SceneConnection { Id = 1, Name = "Труба-1" };
                    using (var form = new ConnectionPropertiesForm(conn, canvas))
                    {
                        OpenOffscreen(form);
                        Panel panel = GetField<Panel>(form, "_mainPanel");
                        if (panel == null) return "ConnectionPropertiesForm._mainPanel не найдено";
                        CheckGeometry(panel, "ConnectionProperties", fails);
                    }
                }
                return fails.Count == 0 ? null : string.Join("\n", fails);
            });
            Assert.True(failure == null, failure ?? "");
        }

        /// <summary>Поимённый список полей окна связи: число контролов по типам и все подписи строк.</summary>
        [Fact]
        public void ConnectionProperties_Fields_ByNameAndCount()
        {
            string failure = RunOnSta(() =>
            {
                var fails = new List<string>();
                using (var canvas = new CanvasControl())
                {
                    var conn = new SceneConnection { Id = 2, Name = "Труба-2" };
                    using (var form = new ConnectionPropertiesForm(conn, canvas))
                    {
                        OpenOffscreen(form);
                        Panel panel = GetField<Panel>(form, "_mainPanel");
                        if (panel == null) return "ConnectionPropertiesForm._mainPanel не найдено";
                        var inv = Inventory(panel);
                        ExpectCount(inv, typeof(TextBox), 1, "ConnectionProperties", fails);
                        ExpectCount(inv, typeof(NumericUpDown), 6, "ConnectionProperties", fails);
                        ExpectCount(inv, typeof(ComboBox), 3, "ConnectionProperties", fails);
                        ExpectCount(inv, typeof(CheckBox), 2, "ConnectionProperties", fails);
                        var need = new[]
                        {
                            "Имя связи:", "Диаметр, м:", "Длина, м:", "Теплопотери, Вт/(м²·К):",
                            "Доп. местное сопр. (ζ):", "Направление:", "Тип клапана:",
                            "Утечка обратно (0.001..0.5):", "Режим этой трубы:", "C (0 = по режиму из настроек):",
                        };
                        foreach (string t in need)
                            if (!inv.LabelTexts.Contains(t))
                                fails.Add("[ConnectionProperties] нет подписи строки: '" + t + "'");
                        if (inv.LabelTexts.Count != need.Length)
                            fails.Add("[ConnectionProperties] подписей строк " + inv.LabelTexts.Count + ", ожидалось " + need.Length);
                    }
                }
                return fails.Count == 0 ? null : string.Join("\n", fails);
            });
            Assert.True(failure == null, failure ?? "");
        }

        // ================= 2) НАСТРОЙКИ ГИДРАВЛИКИ: ГЕОМЕТРИЯ И СПИСОК ПОЛЕЙ =================

        /// <summary>Панель настроек гидравлики (HydraulicsSettingsForm._rows) на пяти смещениях
        /// прокрутки: подпись по центру своего поля (±1 px), соседние строки не наезжают.</summary>
        [Fact]
        public void HydraulicsSettings_Geometry_At5ScrollOffsets()
        {
            string failure = RunOnSta(() =>
            {
                var fails = new List<string>();
                using (var form = new HydraulicsSettingsForm(new HydraulicsData()))
                {
                    OpenOffscreen(form);
                    Panel panel = GetField<Panel>(form, "_rows");
                    if (panel == null) return "HydraulicsSettingsForm._rows не найдено";
                    CheckGeometry(panel, "HydraulicsSettings", fails);
                }
                return fails.Count == 0 ? null : string.Join("\n", fails);
            });
            Assert.True(failure == null, failure ?? "");
        }

        /// <summary>Поимённый состав окна настроек гидравлики (файл уменьшился на 1733 Б после
        /// редизайна — обязательный контроль: ни одно поле не потеряно и не добавлено молча).</summary>
        [Fact]
        public void HydraulicsSettings_Fields_ByNameAndCount()
        {
            string failure = RunOnSta(() =>
            {
                var fails = new List<string>();
                using (var form = new HydraulicsSettingsForm(new HydraulicsData()))
                {
                    OpenOffscreen(form);
                    Panel panel = GetField<Panel>(form, "_rows");
                    if (panel == null) return "HydraulicsSettingsForm._rows не найдено";
                    var inv = Inventory(panel);
                    ExpectCount(inv, typeof(NumericUpDown), 10, "HydraulicsSettings", fails);
                    ExpectCount(inv, typeof(ComboBox), 2, "HydraulicsSettings", fails);
                    ExpectCount(inv, typeof(CheckBox), 6, "HydraulicsSettings", fails);
                    var need = new[]
                    {
                        "Макс. итераций Ньютона:", "Допуск сходимости:", "T окружающей среды, °C:",
                        "Релаксация (0.05–1.0):", "Кламп R_eff (1e4…1e14):", "Порог плотного LU:",
                        "Скорость арматуры, 1/с:", "Кривая крана:", "Подшаги фазной модели (1–10):",
                        "Двухфазный поток труб:", "Шаг расчёта (тик симуляции), с:", "Масштаб канвы, м/пиксель (0 = нет):",
                    };
                    foreach (string t in need)
                        if (!inv.LabelTexts.Contains(t))
                            fails.Add("[HydraulicsSettings] нет подписи строки: '" + t + "'");
                    if (inv.LabelTexts.Count != need.Length)
                        fails.Add("[HydraulicsSettings] подписей строк " + inv.LabelTexts.Count + ", ожидалось " + need.Length);
                    if (!inv.CheckTexts.Any(t => t.Contains("Случайные отклонения показаний")))
                        fails.Add("[HydraulicsSettings] нет чекбокса шума (v58.9.139)");
                    if (!inv.CheckTexts.Any(t => t.Contains("Вытеснение составов в трубопроводах")))
                        fails.Add("[HydraulicsSettings] нет чекбокса трубопроводного инвентаря");
                }
                return fails.Count == 0 ? null : string.Join("\n", fails);
            });
            Assert.True(failure == null, failure ?? "");
        }

        // ================= 3) ЦВЕТА ИЗ ПАЛИТРЫ (ЧИСЛЕННО) =================

        /// <summary>Фоны окон свойств/настроек/арматуры численно равны значениям palette.json
        /// (не хардкод), и в редакторе арматуры нет устаревшего светлого фона WinForms-2000.</summary>
        [Fact]
        public void Windows_Colors_MatchPaletteJson()
        {
            string failure = RunOnSta(() =>
            {
                var fails = new List<string>();
                string root = RepoRoot();
                if (root == null) return "не найден корень дерева (BUDcad_2.2.sln)";
                using (var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "palette.json"))))
                {
                    string sec = ThemeManager.CurrentDark ? "dark" : "light";
                    JsonElement ch = doc.RootElement.GetProperty("canvas").GetProperty(sec);

                    using (var canvas = new CanvasControl())
                    {
                        var conn = new SceneConnection { Id = 3, Name = "Труба-3" };
                        using (var form = new ConnectionPropertiesForm(conn, canvas))
                        {
                            OpenOffscreen(form);
                            CompareColor(fails, "ConnectionProperties.Form.BackColor", form.BackColor, ch.GetProperty("FormBg").GetString());
                            Panel mp = GetField<Panel>(form, "_mainPanel");
                            if (mp != null)
                                CompareColor(fails, "ConnectionProperties._mainPanel.BackColor", mp.BackColor, ch.GetProperty("PanelBg").GetString());
                        }
                    }

                    using (var hf = new HydraulicsSettingsForm(new HydraulicsData()))
                    {
                        OpenOffscreen(hf);
                        CompareColor(fails, "HydraulicsSettings.Form.BackColor", hf.BackColor, ch.GetProperty("FormBg").GetString());
                        Panel rows = GetField<Panel>(hf, "_rows");
                        if (rows != null)
                            CompareColor(fails, "HydraulicsSettings._rows.BackColor", rows.BackColor, ch.GetProperty("FormBg").GetString());
                    }

                    using (var af = new ArmatureEditorForm(new SceneConnection { Id = 4, Name = "Труба-4" }))
                    {
                        OpenOffscreen(af);
                        CompareColor(fails, "ArmatureEditor.Form.BackColor", af.BackColor, ch.GetProperty("FormBg").GetString());
                        string bad = FindColor(af, Color.FromArgb(248, 250, 252));
                        if (bad != null) fails.Add("ArmatureEditor: устаревший светлый фон (248,250,252) у " + bad);
                    }
                }
                return fails.Count == 0 ? null : string.Join("\n", fails);
            });
            Assert.True(failure == null, failure ?? "");
        }

        // ================= ИЗМЕРЕНИЕ =================

        private sealed class ControlInventory
        {
            public readonly List<string> LabelTexts = new List<string>();
            public readonly List<string> CheckTexts = new List<string>();
            public readonly Dictionary<Type, int> Counts = new Dictionary<Type, int>();
        }

        /// <summary>Снимок состава панели: счётчики по типам, подписи строк (LabelTag), тексты чекбоксов.</summary>
        private static ControlInventory Inventory(Panel panel)
        {
            var inv = new ControlInventory();
            foreach (Control c in panel.Controls)
            {
                Type t = c.GetType();
                if (t == typeof(TextBox) || t == typeof(NumericUpDown) || t == typeof(ComboBox) || t == typeof(CheckBox))
                {
                    inv.Counts.TryGetValue(t, out int n);
                    inv.Counts[t] = n + 1;
                }
                if (c is Label l && (l.Tag as string) == ModernUi.LabelTag) inv.LabelTexts.Add(l.Text);
                if (c is CheckBox cb) inv.CheckTexts.Add(cb.Text ?? "");
            }
            return inv;
        }

        private static void ExpectCount(ControlInventory inv, Type t, int expected, string tag, List<string> fails)
        {
            inv.Counts.TryGetValue(t, out int actual);
            if (actual != expected)
                fails.Add($"[{tag}] {t.Name}: {actual}, ожидалось {expected}");
        }

        private static void CheckGeometry(Panel panel, string tag, List<string> fails)
        {
            panel.PerformLayout();
            Application.DoEvents();
            panel.AutoScrollPosition = new Point(0, 1000000);
            Application.DoEvents();
            int maxOff = Math.Max(0, -panel.AutoScrollPosition.Y);

            foreach (int raw in new[] { 0, 37, 120, 300, maxOff })
            {
                int off = Math.Max(0, Math.Min(maxOff, raw));
                panel.AutoScrollPosition = new Point(0, off);
                Application.DoEvents();
                CheckAtOffset(panel, tag, off, fails);
            }
        }

        private static void CheckAtOffset(Panel panel, string tag, int off, List<string> fails)
        {
            var fields = new List<Control>();
            var labels = new List<Label>();
            var checks = new List<CheckBox>();
            foreach (Control c in panel.Controls)
            {
                if (c is TextBox || c is NumericUpDown || c is ComboBox) fields.Add(c);
                else if (c is Label l && (l.Tag as string) == ModernUi.LabelTag) labels.Add(l);
                else if (c is CheckBox cb) checks.Add(cb);
            }

            var used = new HashSet<Label>();
            var rows = new List<Tuple<int, int, string>>();
            foreach (Control f in fields)
            {
                int fc = f.Top + f.Height / 2;
                Label best = null;
                int bestD = int.MaxValue;
                foreach (Label l in labels)
                {
                    if (!l.Visible || l.Left >= f.Left || used.Contains(l)) continue;
                    int d = Math.Abs(l.Top + l.Height / 2 - fc);
                    if (d < bestD && d <= 30) { bestD = d; best = l; }
                }
                int top = f.Top, bottom = f.Bottom;
                string nm = f.GetType().Name + "@" + f.Left + "," + f.Top;
                if (best != null)
                {
                    used.Add(best);
                    int lc = best.Top + best.Height / 2;
                    if (Math.Abs(lc - fc) > LabelTolPx)
                        fails.Add($"[{tag}][off={off}] метка.CenterY={lc} != поле.CenterY={fc} (дельта {lc - fc}) метка='{best.Text}' поле={nm}");
                    top = Math.Min(top, best.Top);
                    bottom = Math.Max(bottom, best.Bottom);
                    nm = "'" + best.Text + "'";
                }
                rows.Add(Tuple.Create(top, bottom, nm));
            }
            foreach (Label l in labels)
                if (!used.Contains(l)) rows.Add(Tuple.Create(l.Top, l.Bottom, "подпись '" + l.Text + "'"));
            foreach (CheckBox cb in checks) rows.Add(Tuple.Create(cb.Top, cb.Bottom, "чекбокс '" + (cb.Text ?? "") + "'"));

            CheckRowOverlap(rows, tag, off, fails);
        }

        /// <summary>Соседние строки не перекрываются по вертикали: Bottom_prev + 2 ≤ Top_next.</summary>
        private static void CheckRowOverlap(List<Tuple<int, int, string>> rows, string tag, int off, List<string> fails)
        {
            if (rows.Count == 0) return;
            rows.Sort((a, b) => a.Item1 != b.Item1 ? a.Item1.CompareTo(b.Item1) : a.Item2.CompareTo(b.Item2));

            // Одна строка может содержать несколько контролов рядом по y — сливаем близкие (≤ 16 px).
            var merged = new List<Tuple<int, int, string>>();
            foreach (var r in rows)
            {
                if (merged.Count > 0 && r.Item1 - merged[merged.Count - 1].Item1 <= 16)
                {
                    var last = merged[merged.Count - 1];
                    merged[merged.Count - 1] = Tuple.Create(last.Item1, Math.Max(last.Item2, r.Item2), last.Item3 + " + " + r.Item3);
                }
                else merged.Add(r);
            }

            for (int i = 1; i < merged.Count; i++)
            {
                if (merged[i - 1].Item2 + 2 > merged[i].Item1)
                    fails.Add($"[{tag}][off={off}] наложение соседних строк: низ {merged[i - 1].Item2} (+2) > верх {merged[i].Item1} ({merged[i - 1].Item3} → {merged[i].Item3})");
            }
        }

        private static T GetField<T>(object target, string name) where T : class
        {
            FieldInfo fi = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            return fi == null ? null : fi.GetValue(target) as T;
        }

        private static void CompareColor(List<string> fails, string what, Color actual, string paletteHex)
        {
            string a = "#" + actual.ToArgb().ToString("X8");
            if (!string.Equals(a, paletteHex, StringComparison.OrdinalIgnoreCase))
                fails.Add($"{what}={a} != palette.json {paletteHex}");
        }

        /// <summary>Ищет в дереве контролов любой с указанным фоном (для запрета устаревшего цвета).</summary>
        private static string FindColor(Control root, Color bad)
        {
            foreach (Control c in root.Controls)
            {
                if (c.BackColor.ToArgb() == bad.ToArgb())
                    return c.GetType().Name + " '" + (c.Text ?? "") + "'";
                string sub = FindColor(c, bad);
                if (sub != null) return sub;
            }
            return null;
        }

        private static void OpenOffscreen(Form form)
        {
            form.StartPosition = FormStartPosition.Manual;
            form.Location = new Point(-32000, -32000);
            form.Show();
            Application.DoEvents();
        }

        private static string RunOnSta(Func<string> body)
        {
            string failure = null;
            Exception err = null;
            var th = new Thread(() => { try { failure = body(); } catch (Exception ex) { err = ex; } });
            th.SetApartmentState(ApartmentState.STA);
            th.IsBackground = true;
            th.Start();
            th.Join();
            if (err != null) return "исключение замера: " + err;
            return failure;
        }

        private static string RepoRoot()
        {
            string d = AppContext.BaseDirectory;
            for (int i = 0; i < 7; i++)
            {
                if (File.Exists(Path.Combine(d, "BUDcad_2.2.sln"))) return d;
                d = Path.GetFullPath(Path.Combine(d, ".."));
            }
            return null;
        }
    }
}
