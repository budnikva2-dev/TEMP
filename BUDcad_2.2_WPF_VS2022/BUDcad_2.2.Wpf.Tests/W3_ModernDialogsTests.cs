
// ============================================================================
// BUDcad 2.3 — W-3 приёмка (доставка 26.12): кардинальный редизайн меню
// аппаратов/объектов + сайдбар-символы, по замечаниям владельца:
//   1) «Из панели раньше ставились на канву аппараты, сейчас не работает» →
//      управляемый драг WPF (без OLE-интеропа) — бросок в тот же единый путь
//      Canvas.DiagAddObject, что и дроп WinForms-сайдбара;
//   2) «в боковой панели WinForm раньше были символы: пуск, рецикл и т.п.» →
//      иконки SidebarIcons на кнопках WPF-сайдбара (паритет IconSideButton);
//   3) «меню насоса — недоработанная бетта-версия WinForm, буквы сверху
//      съедены» → ModernUi: шапка + сегментный переключатель вместо TabControl
//      + авто-ширина подписей + фикс наложений полей ЧРП;
//   4) «приветственная форма без дизайна — устаревшая» → сплит-карточка
//      входа; логика активации 1:1.
// Проверки читают исходники дерева (как W1/W2 — приёмка на ДЕРЕВЕ, Ж15).
// ============================================================================
using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace TechScheme.Wpf.Tests
{
    public class W3_ModernDialogsTests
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

        // ================= 1) САЙДБАР: КНОПКИ-СИМВОЛЫ ==================================
        [Fact]
        public void Sidebar_IconButtons_InsteadOfTextButtons()
        {
            // кнопки-СИМВОЛЫ: Tag = ключ иконки SidebarIcons (пуск/рецикл/связь и т.п.)
            var xaml = Read("BUDcad_2.2.Wpf/MainWindow.xaml");
            Assert.Contains("Style=\"{StaticResource SidebarIconBtn}\"", xaml);
            foreach (var icon in new[] { "calc_play", "calc_pause", "calc_run", "act_link", "act_delete",
                "proj_save", "proj_load", "proj_clear", "proj_color", "view_left", "view_right", "view_reset",
                "calc_settings", "calc_reset", "calc_components", "calc_chart" })
                Assert.Contains("Tag=\"" + icon + "\"", xaml);
            // текстовых кнопок-заглушек больше нет: Content=\"Пуск\"/\"Гидравлика\"… не осталось
            Assert.DoesNotContain("Content=\"Запустить симуляцию\"", xaml);
            Assert.DoesNotContain("Content=\"Гидравлика\"", xaml);
        }

        [Fact]
        public void Sidebar_Icons_RenderedBySameSidebarIcons_AsWinForms()
        {
            var shell = Read("BUDcad_2.2.Wpf/WpfShell.cs");
            Assert.Contains("SidebarIcons.Get(iconKey, 40)", shell);      // те же рендеры, что IconSideButton
            Assert.Contains("ApplySidebarIcons()", shell);                 // применяются при старте
            // динамические состояния: пуск/стоп и пауза/продолжить — как MainForm
            Assert.Contains("SetSidebarIcon(Window.SimSidebarBtn, \"calc_stop\")", shell);
            Assert.Contains("SetSidebarIcon(Window.SimSidebarBtn, \"calc_play\")", shell);
            Assert.Contains("_simPaused ? \"calc_play\" : \"calc_pause\"", shell);
        }

        [Fact]
        public void Sidebar_Tiles_EventsNotSwallowedByButton()
        {
            // ПЕРВОПРИЧИНА «из панели не ставятся аппараты»: WPF Button гасит
            // MouseLeftButtonDown (ButtonBase помечает Handled) — подписчики bubble-
            // событий плитки не вызывались. Перенос/двойной клик слушают ТУННЕЛЬНЫЕ
            // Preview-события — они приходят до класс-обработчика кнопки всегда.
            var shell = Read("BUDcad_2.2.Wpf/WpfShell.cs");
            Assert.Contains("tile.PreviewMouseLeftButtonDown", shell);
            Assert.Contains("tile.PreviewMouseMove", shell);
            Assert.Contains("tile.PreviewMouseLeftButtonUp", shell);
            Assert.DoesNotContain("tile.MouseLeftButtonDown +=", shell);
            Assert.DoesNotContain("tile.MouseMove +=", shell);
        }

        // ================= 2) МЕНЮ ОБЪЕКТА: без TabControl, шапка, подписи ===========
        [Fact]
        public void ObjectProperties_NoTabControl_SegmentedInstead()
        {
            var src = Read("BUDcad_2.2/ObjectPropertiesForm.cs");
            Assert.DoesNotContain("new TabControl(", src);      // системные вкладки убраны
            Assert.DoesNotContain("new TabPage(", src);
            Assert.Contains("ModernUi.Segmented(new[] { \"Соединения\", \"Расчёт\" }", src);
            Assert.Contains("ModernUi.Header(this,", src);       // шапка с превью/именем/типом
            Assert.Contains("GetObjectPreview(obj.Kind, ThemeManager.CurrentDark)", src);
        }

        [Fact]
        public void ObjectProperties_TopInset_AndAutoWidthLabels()
        {
            var src = Read("BUDcad_2.2/ObjectPropertiesForm.cs");
            // «буквы сверху съедены»: заголовок в шапке окна; контент панели начинается
            // с отступа y = 6 (заголовок, прижатый к верхней границе, удалён)
            Assert.Contains("int y = 6;", src);
            Assert.DoesNotContain("var titleLbl = new Label", src);
            // подписи полей — АВТО-ширина (до 178 px, перенос 2 строк): длинные подписи
            // («Мин. напор при перегрузке…», «NPSHr крутизна…») не обрезаются
            Assert.Contains("ModernUi.PropLabel(", src);
            Assert.DoesNotContain("FormKit.Label(", src);
        }

        [Fact]
        public void ObjectProperties_PumpBlock_NoOverlaps()
        {
            // наложение полей «ЧРП» и «Кривая ЧРП» в одной строке (скриншот владельца:
            // «ЧРГ %: Линейная») убрано: слайдер ЧРП — СВОЯ строка под полем
            var src = Read("BUDcad_2.2/ObjectPropertiesForm.cs");
            Assert.DoesNotContain("new Point(244, y)", src);            // уезжал за край панели 340
            Assert.Contains("Location = new Point(184, y - 2), Width = 168", src); // слайдер в колонке полей
            Assert.DoesNotContain("new Point(140, y)", src);            // колонка значений на 184
        }

        [Fact]
        public void ObjectProperties_Colors_FromPalette_NotHardcoded()
        {
            var src = Read("BUDcad_2.2/ObjectPropertiesForm.cs");
            // Ж14: цвета окна/панели/полей — из palette.json через ThemePalette
            Assert.Contains("ThemeManager.GetPalette(ThemeManager.CurrentDark).FormBg", src);
            Assert.Contains("ThemeManager.GetPalette(ThemeManager.CurrentDark).PanelBg", src);
        }

        // ================= 3) МЕНЮ СВЯЗИ: тот же визуальный язык ====================
        [Fact]
        public void ConnectionProperties_NoTabControl_SegmentedInstead()
        {
            var src = Read("BUDcad_2.2/ConnectionPropertiesForm.cs");
            Assert.DoesNotContain("new TabControl(", src);
            Assert.DoesNotContain("new TabPage(", src);
            Assert.Contains("ModernUi.Segmented(new[] { \"Свойства\", \"Расчёт\" }", src);
            Assert.Contains("ModernUi.Header(this,", src);
            Assert.Contains("ModernUi.Button(\"Принять и закрыть\"", src);
        }

        // ================= 4) ПРИВЕТСТВЕННАЯ ФОРМА: сплит-карточка ==================
        [Fact]
        public void ActivationForm_ModernSplitCard_LogicKept()
        {
            var src = Read("BUDcad_2.2/ActivationForm.cs");
            // бренд-панель + светлая форма входа
            Assert.Contains("BrandBg", src);
            Assert.Contains("LinearGradientBrush", src);
            Assert.Contains("BUDcad 2.2", src);
            // ЛОГИКА 1:1: мастер-код / дневной код / Supabase / OfflineGuard не менялись
            Assert.Contains("MasterCode", src);
            Assert.Contains("GenerateDailyCode()", src);
            Assert.Contains("CheckSupabaseLoginAsync(login, password)", src);
            Assert.Contains("OfflineGuard.SaveLoginDate()", src);
        }

        // ================= 5) ОБЩИЙ КИТ ModernUi =====================================
        [Fact]
        public void ModernUi_Kit_UsesSinglePalette_J14()
        {
            var src = Read("BUDcad_2.2/ModernUi.cs");
            Assert.Contains("ThemePaletteSource.GetColor", src);            // акцент — из palette.json
            Assert.Contains("ThemeManager.GetPalette(ThemeManager.CurrentDark)", src);
            Assert.Contains("PropLabel", src);
            Assert.Contains("SectionBar", src);
            Assert.Contains("Segmented", src);
            Assert.Contains("HintBox", src);
        }

        // ================= 6) МЕНЮ НАСОСА (скриншот): состав сохранён =================
        [Fact]
        public void PumpMenu_AllFieldsStillThere()
        {
            // все поля меню насоса из скриншота владельца остались (Рабочая точка/
            // ЧРП/Ограничения/Пускатель) — редизайн не срезал функциональность
            var src = Read("BUDcad_2.2/ObjectPropertiesForm.cs");
            foreach (var field in new[]
            {
                "Подпись:", "Отметка, м:", "Расход Q0, м³/ч:", "Напор H0, бар:", "Т потока (нач. усл.), °C:",
                "Пускатель: ВКЛ", "ЧРП, %:", "Кривая ЧРП:", "Мин. P всаса, бар:",
            })
                Assert.Contains(field, src);
            // применение при закрытии и «Принять и закрыть» сохранены (v42/v43)
            Assert.Contains("Принять и закрыть", src);
            Assert.Contains("ApplyPending();", src);
        }
    }
}
