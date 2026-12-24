
// ============================================================================
// BUDcad 2.3 — W-2 (доставка 25.12): приёмка правок читаемости UI в числах (Ж15).
// Замечания владельца по скриншоту WPF-оболочки:
//   1) «пропали боковые панели, с картинками объектов и запуском» → сайдбар восстановлен;
//   2) «надписи на схеме — тёмное на тёмном» → плашка выноски объекта из темы;
//   3) «лог снизу слишком большой» → дефолт 110 px;
//   4) «меню отображения при тёмной теме имеет светлые поля» → WinForms-диалоги
//      перекрашиваются ДО показа + watchdog (idle-хук в WPF-цикле не срабатывает).
// Проверки читают исходники дерева — на ДЕРЕВЕ, как W1 (не на памяти).
// ============================================================================
using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace TechScheme.Wpf.Tests
{
    public class W2_UiReadabilityTests
    {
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

        // ================= 1) САЙДБАР: панель объектов + запуск восстановлена ============
        [Fact]
        public void Sidebar_Restored_InMainWindow()
        {
            var xaml = Read("BUDcad_2.2.Wpf/MainWindow.xaml");
            // колонка сайдбара слева от канвы, со сплиттером — панель тянется
            Assert.Contains("<ColumnDefinition x:Name=\"SidebarCol\"", xaml);
            Assert.Contains("<Border x:Name=\"SidebarHost\"", xaml);
            Assert.Contains("<GridSplitter x:Name=\"SidebarSplitter\"", xaml);
            Assert.Contains("x:Name=\"SidebarPalette\"", xaml);          // палитра объектов
            Assert.Contains("x:Name=\"SidebarVersion\"", xaml);         // метка версии (w23)
            Assert.Contains("ОБЪЕКТЫ (Drag &amp; Drop)", xaml);        // секция палитры, как WinForms
            // секции паритета WinForms-сайдбара
            foreach (var section in new[] { "ВИД", "ДЕЙСТВИЯ", "ПРОЕКТ", "РАСЧЁТ", "DIGITAL TWIN", "ГРАФИКИ" })
                Assert.Contains("Text=\"" + section + "\"", xaml);
            // запуск: кнопки «Запустить симуляцию» и «Пауза» на сайдбаре
            Assert.Contains("x:Name=\"SimSidebarBtn\"", xaml);
            Assert.Contains("x:Name=\"PauseSidebarBtn\"", xaml);
            Assert.Contains("CommandParameter=\"sim.toggle\"", xaml);
            Assert.Contains("CommandParameter=\"sim.pause\"", xaml);
        }

        [Fact]
        public void Sidebar_Tiles_SamePreviewRenderer_AsWinForms()
        {
            // превью плиток — ТЕ ЖЕ рендеры Canvas.GetObjectPreview (render-to-texture),
            // что и плитки WinForms-сайдбара (MainForm.AddPaletteItem); 16 видов.
            var shell = Read("BUDcad_2.2.Wpf/WpfShell.cs");
            Assert.Contains("GetObjectPreview", shell);
            Assert.Contains("ObjectKind.Tank, \"Емкость\"", shell);
            Assert.Contains("ObjectKind.Controller, \"Регулятор\"", shell);
            Assert.Equal(16, Regex.Matches(shell, @"ObjectKind\.\w+, ""[^""]+""").Count);
            // Доставка 26.12: перенос плитки на канву — УПРАВЛЯЕМЫЙ драг WPF (захват мыши
            // + призрак + бросок в те же Canvas.DiagAddObject/PointToClient, что и OLE-дроп
            // WinForms-плиток). OLE-перемещение WPF→WindowsFormsHost не срабатывало на ряде
            // машин — зависимость от него снята.
            Assert.Contains("CaptureMouse", shell);
            Assert.Contains("Canvas.DiagAddObject", shell);
            Assert.Contains("PointToClient", shell);
            Assert.Contains("DragGhost", shell);
            // двойной клик — добавить объект (как кнопки-плитки WinForms, e.Clicks == 2)
            Assert.Contains("ClickCount == 2", shell);
        }

        [Fact]
        public void Sidebar_Tiles_ManagedDrag_EndsInSameCreationPath_AsWinFormsDrop()
        {
            // бросок управляемого драга идёт в Canvas.DiagAddObject с source="wpf-sidebar"
            // (тот же единый путь создания объекта, что дроп WinForms "drop" и DIAG-кнопка);
            // блокировка EditingLocked — как у OnDragDrop канвы
            var shell = Read("BUDcad_2.2.Wpf/WpfShell.cs");
            Assert.Contains("\"wpf-sidebar\"", shell);
            Assert.Contains("Canvas.EditingLocked", shell);
            Assert.Contains("добавление объектов заблокировано", shell);
            // Esc — отмена переноса (как Esc в режиме связи)
            Assert.Contains("Key.Escape", shell);
        }

        [Fact]
        public void Sidebar_AllButtons_ThroughOneOwner_J12()
        {
            // Ж12: каждая кнопка MainWindow.xaml идёт через WpfShellCommands.Generic —
            // обработчиков/логики в разметке нет (единственный владелец команд — WpfShell).
            var xaml = Read("BUDcad_2.2.Wpf/MainWindow.xaml");
            int buttons = Regex.Matches(xaml, "<Button").Count;
            int viaCommand = Regex.Matches(xaml, @"<Button[^>]*Command=""\{x:Static local:WpfShellCommands\.Generic\}""").Count;
            Assert.True(buttons > 0);
            Assert.Equal(buttons, viaCommand); // все кнопки — только командами оболочки
        }

        // ================= 2) ЖУРНАЛ: дефолт компактный (было 200) ====================
        [Fact]
        public void Journal_DefaultHeight_Compact()
        {
            var xaml = Read("BUDcad_2.2.Wpf/MainWindow.xaml");
            var m = Regex.Match(xaml, @"<GroupBox x:Name=""JournalBox""[^>]*Height=""(\d+)""[^>]*MaxHeight=""(\d+)""");
            Assert.True(m.Success, "JournalBox: не найдены Height/MaxHeight");
            int h = int.Parse(m.Groups[1].Value), max = int.Parse(m.Groups[2].Value);
            Assert.InRange(h, 70, 130);     // «лог снизу слишком большой» — дефолт 110
            Assert.InRange(max, h, 400);   // сплиттером можно увеличить до 260
        }

        // ================= 3) ВЫНОСКА ОБЪЕКТА: плашка из темы, не белая ================
        [Fact]
        public void Canvas_ObjectCallout_ThemedPlate_NotHardcodedWhite()
        {
            var src = Read("BUDcad_2.2/CanvasControl_Add.cs");
            // плашка выноски объекта — из палитры (LabelPlate/LabelFg — контраст AA в обеих
            // темах уже проверен W0-тестами); хардкод белой плашки убран
            Assert.DoesNotContain("Color.FromArgb(150, Color.White)", src);
            Assert.Contains("Palette.LabelPlate", src);
            Assert.Contains("Palette.LabelFg", src);
        }

        // ================= 4) СВЕТЛЫЕ ПОЛЯ ДИАЛОГОВ в тёмной теме — исправлено =========
        [Fact]
        public void WinFormsDialogs_ThemedBeforeShow()
        {
            var shell = Read("BUDcad_2.2.Wpf/WpfShell.cs");
            // все диалоги через ShowWinFormsDialog перекрашиваются ДО ShowDialog
            Assert.Contains("ThemeManager.ApplyFormTheme(f);", shell);
            // немодальные WinForms-окна (свойства объекта, графики) — тоже до Show()
            Assert.Contains("ThemeManager.ApplyFormTheme(charts);", shell);
            Assert.Contains("ThemeManager.ApplyFormTheme(f); // тёмная тема WinForms-окна — до показа (Р-7)", shell);
        }

        [Fact]
        public void ShowDialogFade_ThemesBeforeShow_CentralPoint()
        {
            // v58.9.177: тема ДО показа из ЕДИНОГО места ThemeManager — каждый модальный
            // диалог (включая вложенные редакторы, открываемые WinForms-формами друг из
            // друга) открывается уже тёмным в ОБОИХ оболочках.
            var tm = Read("BUDcad_2.2/ThemeManager.cs");
            int i0 = tm.IndexOf("ShowDialogFade(System.Windows.Forms.Form form");
            Assert.True(i0 >= 0, "ShowDialogFade(Form) не найден");
            int i1 = tm.IndexOf("ShowDialog(owner)", i0);
            Assert.True(i1 > i0);
            string seg = tm.Substring(i0, i1 - i0);
            Assert.Contains("ApplyFormTheme(form);", seg); // ДО ShowDialog
        }

        [Fact]
        public void WinFormsForms_ThemeWatchdog_ReplacesIdleHook()
        {
            // В WPF-цикле System.Windows.Forms.Application.Idle НЕ срабатывает — новые
            // WinForms-окна оставались светлыми. Watchdog-таймер применяет тему ко ВСЕМ
            // открытым WinForms-формам (замена Idle-хука ThemeManager.InstallIdleHook).
            var shell = Read("BUDcad_2.2.Wpf/WpfShell.cs");
            Assert.Contains("_themeWatchdog", shell);
            Assert.Contains("ThemeManager.ApplyToOpenForms()", shell);
        }

        // ================= 5) ОДИН WpfShell (двойная оболочка устранена) ================
        [Fact]
        public void ShellCreated_Once()
        {
            var app = Read("BUDcad_2.2.Wpf/App.xaml.cs");
            Assert.DoesNotContain("new WpfShell(", app); // второй шелл в App — двойные подписки
            var mainCs = Read("BUDcad_2.2.Wpf/MainWindow.xaml.cs");
            Assert.Equal(1, Regex.Matches(mainCs, @"new WpfShell\(").Count);
        }

        // ================= 6) TabControl в тёмной теме (полоса вкладок) =================
        [Fact]
        public void ThemeManager_TabControl_Themed()
        {
            var tm = Read("BUDcad_2.2/ThemeManager.cs");
            Assert.Contains("is System.Windows.Forms.TabControl", tm);
        }

        // ================= 7) ПАУЗА: паритет MainForm.ToggleSimPause ====================
        [Fact]
        public void SimPause_Parity_StopFrame()
        {
            var shell = Read("BUDcad_2.2.Wpf/WpfShell.cs");
            Assert.Contains("case \"sim.pause\":", shell);          // команда сайдбара
            Assert.Contains("ToggleSimPause()", shell);
            Assert.Contains("стоп-кадр", shell);                   // тот же язык журнала
            Assert.Contains("if (_simPaused) _simTimer.Stop(); else _simTimer.Start();", shell); // стоп-кадр = стоп тика, время не идёт
            // пауза доступна только при идущей симуляции (как _pauseButton WinForms)
            Assert.Contains("Window.PauseEnabled = true;", shell);
            Assert.Contains("Window.PauseEnabled = false;", shell);
        }
    }
}
