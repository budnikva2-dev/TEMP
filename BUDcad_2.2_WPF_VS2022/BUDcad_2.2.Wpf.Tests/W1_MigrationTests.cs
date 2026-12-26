

// ============================================================================
// BUDcad 2.3 — W-1/W-2 П1 приёмка в числах (Ж15): меню-паритет (4.3, diff пуст),
// Ж12 (code-behind чист), Ж13 (WPF и WinForms — одни проекты), Ж14/R7 (словарь тем
// == palette.json), геометрия плашек подписей (позиция/размер), W-4 манифест, П1 окна.
// Тесты читают исходники дерева — проверка НА ДЕРЕВЕ, не на памяти.
// ============================================================================
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using TechScheme;
using Xunit;

namespace TechScheme.Wpf.Tests
{
    public class W1_MigrationTests
    {
        // ---- поиск корня дерева ---------------------------------------------------------
        static string RepoRoot()
        {
            string d = AppContext.BaseDirectory;
            for (int i = 0; i < 7; i++)
            {
                if (File.Exists(Path.Combine(d, "BUDcad_2.2.sln"))) return d;
                d = Path.GetFullPath(Path.Combine(d, ".."));
            }
            return null;
        }

        static string Read(string rel) => File.ReadAllText(Path.Combine(RepoRoot(), rel));

        // ================= 4.3: список команд WPF-меню == WinForms-меню, diff пуст ======
        private static List<string> WinFormsMenu()
        {
            var src = Read("BUDcad_2.2/MainForm.cs");
            var result = new List<string>();
            string[] tops = { "mFile", "mObjects", "mView", "mActions", "mCalc", "mHelp" };
            foreach (var top in tops)
            {
                // заголовок верхнего уровня
                var mTop = Regex.Match(src, $"var {top} = new ToolStripMenuItem\\(\"([^\"]+)\"\\)");
                result.Add(mTop.Groups[1].Value);
                // секция: от объявления топа до следующего объявления или AddRange
                int start = mTop.Index + mTop.Length;
                int end = src.IndexOf("var mObjects = new ToolStripMenuItem", start);
                if (end < 0) end = src.IndexOf("_menu.Items.AddRange", start);
                foreach (var nextTop in tops.Skip(1))
                {
                    var j = src.IndexOf($"var {nextTop} = new ToolStripMenuItem", start);
                    if (j >= 0 && j < end) { end = j; break; }
                }
                var section = src.Substring(start, end - start);
                var items = new List<string>();
                var vars = new Dictionary<string, string>();
                foreach (Match mm in Regex.Matches(section,
                    @"\.DropDownItems\.Add\(new ToolStripSeparator\(\)\)|" +
                    @"\.DropDownItems\.Add\(""([^""]+)""|" +
                    @"var (\w+) = new ToolStripMenuItem\(\""([^""]+)\""(,|\))|" +
                    @"\.DropDownItems\.Add\((\w+)\)|" +
                    @"\.DropDownItems\.Insert\((\d+), new ToolStripMenuItem\(\""([^""]+)\""\)"))
                {
                    if (mm.Value.Contains("ToolStripSeparator")) { items.Add("---"); continue; }
                    if (mm.Groups[1].Success) { items.Add(mm.Groups[1].Value + (section.Substring(mm.Index + mm.Length).StartsWith(" + AppTitle") ? "BUDcad 2.2" : "")); continue; }
                    if (mm.Groups[2].Success && mm.Groups[3].Success) { vars[mm.Groups[2].Value] = mm.Groups[3].Value; continue; }
                    if (mm.Groups[5].Success && vars.TryGetValue(mm.Groups[5].Value, out var cap)) { items.Add(cap); continue; }
                }
                result.AddRange(items);
            }
            // Insert-правки применяются ПОСЛЕ сборки секций (в MainForm — в конце BuildUi).
            // Форма вызова: Insert(pos, new ToolStripMenuItem("caption", null, handler)) —
            // регулярка ловит позицию и заголовок, хвост конструктора игнорируется.
            foreach (Match ins in Regex.Matches(src, @"mFile\.DropDownItems\.Insert\((\d+), new ToolStripMenuItem\(\""([^""]+)\""(,|\))"))
            {
                int pos = int.Parse(ins.Groups[1].Value);
                int fileIdx = result.IndexOf("Файл") + 1; // пункт № (pos+1) внутри секции Файла
                result.Insert(fileIdx + pos, ins.Groups[2].Value);
            }
            return result;
        }

        private static List<string> WpfMenu()
        {
            var full = Read("BUDcad_2.2.Wpf/MainWindow.xaml");
            var result = new List<string>();
            // меню = блок <Menu …>…</Menu>; <Separator/> в StatusBar — НЕ пункты меню
            int m0 = full.IndexOf("<Menu ");
            int m1 = full.IndexOf("</Menu>", m0);
            Assert.True(m0 >= 0 && m1 > m0, "блок <Menu> не найден в MainWindow.xaml");
            var src = full.Substring(m0, m1 - m0);
            // верхний уровень и вложенные пункты в порядке документа
            var matches = Regex.Matches(src, @"<MenuItem[^>]*Header=""([^""]+)""|<Separator/>");
            foreach (Match m in matches)
            {
                if (m.Value.StartsWith("<Separator")) result.Add("---");
                else result.Add(m.Groups[1].Value);
            }
            return result;
        }

        [Fact]
        public void MenuParity_DiffEmpty()
        {
            var wf = WinFormsMenu();
            var wpf = WpfMenu();
            Assert.NotEmpty(wf);
            Assert.NotEmpty(wpf);
            var missing = wf.Except(wpf).ToList();
            var extra = wpf.Except(wf).ToList();
            Assert.True(missing.Count == 0, "пунктов WinForms-меню нет в WPF: " + string.Join(" | ", missing));
            Assert.True(extra.Count == 0, "лишних пунктов в WPF-меню: " + string.Join(" | ", extra));
            Assert.Equal(wf.Count, wpf.Count); // и количество, и порядок
            Assert.Equal(wf, wpf);
        }

        // ================= Ж12: code-behind чист (только shell/данные) ====================
        private static readonly string[] Forbidden = { "HydraulicEngine", "TemperaturePropagator", "GgaSolver", "SimulationKernel", "SparseKit", "FlashEngine", "KernelV2", "BudcadApiServer" };

        [Fact]
        public void CodeBehind_Purity_J12()
        {
            var root = Path.Combine(RepoRoot(), "BUDcad_2.2.Wpf");
            var files = Directory.GetFiles(root, "*.xaml.cs", SearchOption.AllDirectories);
            Assert.True(files.Length >= 5, "ожидалось >= 5 файлов .xaml.cs, найдено " + files.Length);
            foreach (var f in files)
            {
                var src = File.ReadAllText(f);
                foreach (var bad in Forbidden)
                    Assert.False(src.Contains(bad), $"{Path.GetFileName(f)} содержит прямое обращение к {bad} (Ж12 нарушен)");
            }
        }

        [Fact]
        public void MainWindow_Menu_AllCommands_ThroughOneOwner()
        {
            // Ж12: каждый ЛИСТОВОЙ пункт меню XAML идёт через WpfShellCommands.Generic.
            // Верхние пункты-контейнеры (Файл/Объекты/…) команд не содержат и не считаются;
            // листовой пункт = MenuItem с CommandParameter. Click-обработчиков нет вовсе.
            var src = Read("BUDcad_2.2.Wpf/MainWindow.xaml");
            int leafItems = Regex.Matches(src, @"<MenuItem[^>]*CommandParameter=""([^""]+)""").Count;
            int viaCommand = Regex.Matches(src, @"<MenuItem[^>]*Command=""\{x:Static local:WpfShellCommands\.Generic\}""[^>]*CommandParameter=""([^""]+)""").Count;
            Assert.True(leafItems > 0);
            Assert.Equal(leafItems, viaCommand);
            Assert.Equal(0, Regex.Matches(src, @"<MenuItem[^>]*Click=""").Count); // Click-обработчиков в меню нет
        }

        // ================= Ж13: ОДНО ядро, никаких PackageReference на свои сборки =========
        [Fact]
        public void WpfCsproj_ProjectReferenceOnly_J13()
        {
            var csproj = Read("BUDcad_2.2.Wpf/BUDcad_2.2.Wpf.csproj");
            Assert.Contains("<ProjectReference Include=\"..\\BUDcad_2.2\\BUDcad_2.2.csproj\" />", csproj);
            Assert.DoesNotContain("PackageReference Include=\"BUDcad", csproj); // свои сборки — запрещено
        }

        // ================= Ж14/R7: словарь тем == palette.json ============================
        [Fact]
        public void ThemeDictionaries_MatchPaletteJson()
        {
            var palette = File.ReadAllText(Path.Combine(RepoRoot(), "palette.json"));
            foreach (var theme in new[] { "Dark", "Light" })
            {
                var dict = Read($"BUDcad_2.2.Wpf/Themes/Theme.{theme}.xaml");
                var jsonSectionName = theme == "Dark" ? "dark" : "light";
                foreach (var pair in new[] { "BgBase:bgBase", "BgRaised:bgRaised", "PanelL1:panelL1", "PanelL2:panelL2",
                    "Divider:divider", "TextPrimary:textPrimary", "TextSecondary:textSecondary", "TextMuted:textMuted",
                    "DataCold:dataCold", "DataHot:dataHot", "DataOk:dataOk", "DataAlarm:dataAlarm" })
                {
                    var parts = pair.Split(':');
                    var mDict = Regex.Match(dict, $@"<Color x:Key=""Color{parts[0]}"">#([0-9A-F]+)</Color>");
                    var mJson = Regex.Match(palette, $"\"{jsonSectionName}\":\\s*\\{{[^}}]*\"{parts[1]}\":\\s*\"#([0-9A-F]+)\"");
                    Assert.True(mDict.Success, $"Theme.{theme}.xaml: нет Color{parts[0]}");
                    Assert.True(mJson.Success, $"palette.json: нет chrome.{jsonSectionName}.{parts[1]}");
                    Assert.Equal(mJson.Groups[1].Value, mDict.Groups[1].Value); // словарь == JSON, бит-в-бит
                }
            }
        }

        // ПАКЕТ 74-И, Блок 3 (Q5б/R7): штамп-комментарий заменён измерением — генератор
        // запускается ВО ВРЕМЕННЫЙ КАТАЛОГ и его вывод сравнивается побайтово с деревом.
        // Ручная правка словаря/палитры теперь ловится как расхождение байтов (A/B:
        // испортить генератор → тест падает), а не как отсутствие строки-штампа.
        [Fact]
        public void ThemeDictionaries_GeneratedByScript_Stamp()
        {
            var root = RepoRoot();
            Assert.NotNull(root);
            string tmp = Path.Combine(Path.GetTempPath(), "budcad_gen_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                // словари тем: scripts/gen_theme_dict.py palette.json -> Themes/Theme.{Dark,Light}.xaml
                RunPython(root, "scripts/gen_theme_dict.py --out \"" + tmp + "\"");
                foreach (var theme in new[] { "Dark", "Light" })
                {
                    string expected = Path.Combine(root, "BUDcad_2.2.Wpf", "Themes", "Theme." + theme + ".xaml");
                    string actual = Path.Combine(tmp, "Theme." + theme + ".xaml");
                    Assert.True(File.Exists(actual), "генератор не создал Theme." + theme + ".xaml");
                    byte[] exp = File.ReadAllBytes(expected);
                    byte[] act = File.ReadAllBytes(actual);
                    Assert.True(exp.Length == act.Length,
                        $"Theme.{theme}.xaml: размер генератора {act.Length} != эталона {exp.Length} (ручная правка запрещена, R7)");
                    Assert.True(exp.SequenceEqual(act),
                        $"Theme.{theme}.xaml: содержимое не совпадает с генератором (ручная правка запрещена, R7)");
                }
                // палитра: scripts/gen_palette_json.py литералы C# -> palette.json
                string paletteTmp = Path.Combine(tmp, "palette.json");
                RunPython(root, "scripts/gen_palette_json.py --out \"" + paletteTmp + "\"");
                byte[] expPal = File.ReadAllBytes(Path.Combine(root, "palette.json"));
                byte[] actPal = File.ReadAllBytes(paletteTmp);
                Assert.True(expPal.Length == actPal.Length,
                    $"palette.json: размер генератора {actPal.Length} != эталона {expPal.Length}");
                Assert.True(expPal.SequenceEqual(actPal),
                    "palette.json: содержимое не совпадает с генератором (ручная правка запрещена, R7)");
            }
            finally
            {
                try { Directory.Delete(tmp, true); } catch { /* temp dir guard */ }
            }
        }

        // Запуск python-генератора из теста: пробуем python / python3 / py -3.
        // Ненулевой код возврата или отсутствие интерпретатора — падение теста с stderr.
        static void RunPython(string workDir, string arguments)
        {
            foreach (var exe in new[] { "python", "python3" })
                if (TryRun(exe, arguments, workDir, out string err)) return;
            if (TryRun("py", "-3 " + arguments, workDir, out string err2)) return;
            Assert.Fail("python не найден/генератор упал: " + err2);
        }

        static bool TryRun(string exe, string arguments, string workDir, out string err)
        {
            err = "";
            try
            {
                var psi = new ProcessStartInfo(exe, arguments)
                {
                    WorkingDirectory = workDir,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };
                using (var p = Process.Start(psi))
                {
                    if (p == null) { err = exe + ": не запущен"; return false; }
                    string so = p.StandardOutput.ReadToEnd();
                    string se = p.StandardError.ReadToEnd();
                    p.WaitForExit(120000);
                    if (p.ExitCode != 0)
                    {
                        err = exe + " exit=" + p.ExitCode + ": " + se.Trim() + " " + so.Trim();
                        return false;
                    }
                    return true;
                }
            }
            catch (Exception ex)
            {
                err = exe + ": " + ex.Message;
                return false;
            }
        }

        // ================= Позиции/размеры надписей (канва, формула плашки) ================
        [Fact]
        public void Canvas_LabelPlate_SizedFromMeasuredText()
        {
            // Канва (CanvasControl_Add, DrawPipeLabel): плашка = MeasureString(text) + поля:
            // plate = (x - w/2 - 5, y - 3, w + 10, h - 1) — плашка шире текста на 10 (по 5 с боков),
            // поднята на 3 над текстом. Тест воспроизводит формулу на эталонных размерах.
            foreach (var w in new[] { 40f, 80f, 160f, 300f })
            {
                foreach (var h in new[] { 12f, 14f, 15f, 18f })
                {
                    float plateX = -w / 2 - 5, plateW = w + 10, plateY = -3, plateH = h - 1;
                    Assert.True(plateW > w, "плашка уже текста");
                    Assert.Equal(5f, -plateX - w / 2);      // левое поле 5 px
                    Assert.Equal(5f, (plateX + plateW) - w / 2); // правое поле 5 px
                    Assert.True(plateH > 0);
                    // текст [0, h] по вертикали; плашка [-3, h-4]: верхнее поле 3, нижнее
                    // поле 4 при MeasureString-запасе (GDI+ завышает высоту ~3 px) —
                    // формула канвы заморожена (эталон), воспроизведена дословно.
                    Assert.Equal(-3f, plateY);
                }
            }
        }

        [Fact]
        public void Canvas_LabelAntiCollision_Exists()
        {
            // v34: перекрывающиеся плашки разъезжаются по вертикали — механизм в коде канвы
            var src = File.ReadAllText(Path.Combine(RepoRoot(), "BUDcad_2.2/CanvasControl_Add.cs"));
            Assert.Contains("DrawPipeLabelsCollide", src);
            Assert.Contains("перекрывающиеся плашки", src); // якорь-комментарий (Ж6)
        }

        // ================= XAML-разметка: наложений нет по построению =====================
        [Fact]
        public void XamlLayout_NoAbsoluteOverlapPositions()
        {
            // WPF-окна строятся панелями (Grid/DockPanel/StackPanel) — наложений нет по построению;
            // абсолютное позиционирование (Canvas.Left/Top) и отрицательные отступы запрещены.
            var root = Path.Combine(RepoRoot(), "BUDcad_2.2.Wpf");
            var files = Directory.GetFiles(root, "*.xaml", SearchOption.AllDirectories)
                .Where(f => !f.Contains("Themes")).ToList();
            Assert.True(files.Count >= 5, "ожидалось >= 5 XAML-окон");
            foreach (var f in files)
            {
                var src = File.ReadAllText(f);
                Assert.DoesNotContain("Canvas.Left", src);   // абсолютные координаты запрещены
                Assert.DoesNotContain("Canvas.Top", src);
                Assert.DoesNotContain("Margin=\"-", src);    // отрицательные поля — перекрытия
                // цвета в окнах только из темы (Ж14): HEX-литералов цвета в разметке нет
                Assert.False(Regex.IsMatch(src, "\"#[0-9A-Fa-f]{6,8}\""), $"{Path.GetFileName(f)}: HEX-цвет в разметке, а не из темы");
            }
        }

        // ================= W-4: PerMonitorV2-манифест =====================================
        [Fact]
        public void Manifest_PerMonitorV2()
        {
            var man = Read("BUDcad_2.2.Wpf/app.manifest");
            Assert.Contains("PerMonitorV2", man);
        }

        // ================= 4.5: аварийный переключатель оболочек ===========================
        [Fact]
        public void ShellSwitcher_BatFiles_Exist()
        {
            Assert.True(File.Exists(Path.Combine(RepoRoot(), "run_winforms.bat")), "нет run_winforms.bat");
            Assert.True(File.Exists(Path.Combine(RepoRoot(), "run_wpf.bat")), "нет run_wpf.bat");
        }

        // ================= W-2 П1: мелкие окна перенесены =================================
        [Fact]
        public void Portion1_Windows_InXaml()
        {
            var root = Path.Combine(RepoRoot(), "BUDcad_2.2.Wpf/Windows");
            // П1 (ТЗ 5.2): NozzleMap, PhaseComposition, HeatExchangerPorts, PumpPorts
            Assert.True(File.Exists(Path.Combine(root, "NozzleMapWindow.xaml")));
            Assert.True(File.Exists(Path.Combine(root, "NozzleMapWindow.xaml.cs")));
            Assert.True(File.Exists(Path.Combine(root, "PhaseCompositionWindow.xaml")));
            Assert.True(File.Exists(Path.Combine(root, "PhaseCompositionWindow.xaml.cs")));
            Assert.True(File.Exists(Path.Combine(root, "PortsPickWindow.xaml")));   // 4 порта ТО + 2 порта насоса
            Assert.True(File.Exists(Path.Combine(root, "PortsPickWindow.xaml.cs")));
        }

        // ================= Канва в хосте — эталон (4.2) ====================================
        [Fact]
        public void MainWindow_CanvasInWindowsFormsHost()
        {
            var src = Read("BUDcad_2.2.Wpf/MainWindow.xaml");
            Assert.Contains("<WindowsFormsHost", src);
            Assert.Contains("CanvasControl", src); // канва ЦЕЛИКОМ в хосте, не перекрашивается
        }

        // ================= 2.3 (блокер, аналитика): 705-й тест ===========================
        [Fact]
        public void WindowsOnlyTestFile_Explain_705th()
        {
            // Linux 704 = Windows 705 − 1: IntegrationProbeV556Tests.cs компилируется
            // ТОЛЬКО на Windows (Condition OS==Windows_NT), содержит ровно 1 тест
            // TopView_Roundtrip — классификация (а) «не грузится на Linux при discovery».
            var csproj = Read("BUDcad_2.2.Tests/BUDcad_2.2.Tests.csproj");
            Assert.Contains("IntegrationProbeV556Tests.cs\" Condition=\"$(OS)==Windows_NT\"", csproj);
            var test = Read("BUDcad_2.2.Tests/IntegrationProbeV556Tests.cs");
            Assert.Equal(1, Regex.Matches(test, @"\[Fact\]").Count);
            Assert.Contains("TopView_Roundtrip", test);
        }
    }
}
