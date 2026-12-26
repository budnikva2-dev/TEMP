

// ============================================================================
// BUDcad 2.3 — W-4 приёмка (доставка 27.12): редизайн окон свойств по замечанию
// владельца («окно свойств аппаратов — и у арматур, и у линий! эскизы доработать:
// имитация 3D/игра теней/объект на поле; рамку вокруг эскиза убрать; панель ввода —
// как DeepSeek; колхоза аналога WinForms-2000 не должно быть нигде и в настройках»).
// Проверки читают исходники дерева (как W1/W2/W3 — приёмка на ДЕРЕВЕ, Ж15).
// ============================================================================
using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace TechScheme.Wpf.Tests
{
    // ПАКЕТ 74-И, Блок 4.3 (Q1а): проверки этого класса — СТРУКТУРНЫЕ (не приёмочные):
    // они читают исходники дерева. Приёмочные ИЗМЕРЕНИЯ этих же окон — в
    // BUDcad_2.2.Tests\ModernWindowsMeasurementsTests.cs и PropsPlateAlignmentTests.cs.
    public class W4_PropsSketchTests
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

        // ========= 1) ЭСКИЗ ОБЪЕКТА: настоящий 3D-рендер, «поле», БЕЗ рамки =========
        [Fact]
        public void ObjectProperties_Sketch_Real3DRender_NoFrameAround()
        {
            var src = Read("BUDcad_2.2/ObjectPropertiesForm.cs");
            // рамка вокруг эскиза УБРАНА (была BorderStyle.FixedSingle на _drawPanel)
            Assert.DoesNotContain("_drawPanel = new Panel { Dock = DockStyle.Fill, BackColor = pal.CanvasBgSolid, BorderStyle", src);
            Assert.DoesNotContain("BorderStyle.FixedSingle }", src.Substring(src.IndexOf("_drawPanel", StringComparison.Ordinal), 400));
            // эскиз — РЕАЛЬНЫМ рендером канвы (имитация 3D: грани/блики/тень — «объект стоит на поле»)
            Assert.Contains("RenderObjectSketch(_obj, w, h, ThemeManager.CurrentDark)", src);
        }

        [Fact]
        public void CanvasControl_RenderObjectSketch_FieldWithShadowAndGrid()
        {
            var src = Read("BUDcad_2.2/CanvasControl_Add.cs");
            Assert.Contains("public Bitmap RenderObjectSketch(SceneObject o, int w, int h, bool dark)", src);
            // «поле»: изометрическая сетка-пол + контактная тень + штуцеры с подписями портов
            Assert.Contains("сетка-пол", src);
            Assert.Contains("контактная тень", src);
            Assert.Contains("DrawSketchNozzleLabels", src);
            // камера канвы НЕ портится (сохранение/восстановление в finally)
            Assert.Contains("_topView = oldTop;", src);
            Assert.Contains("_scale = oldScale;", src);
        }

        // ========= 2) ПАНЕЛЬ СВОЙСТВ: строки DeepSeek — поля-«хром» ================
        [Fact]
        public void ModernUi_ChromeFields_RoundedBackdrop()
        {
            var src = Read("BUDcad_2.2/ModernUi.cs");
            Assert.Contains("public static void Chrome(Panel host)", src);          // проход панели
            Assert.Contains("DrawInputChrome", src);                               // скруглённая подложка
            Assert.Contains("BorderStyle.None", src);                               // вводы без системной рамки
            Assert.Contains("public const string FieldTag", src);                   // маркер для ThemeManager
            Assert.Contains("public static Panel ActionsBar", src);                 // нижняя панель кнопок
            Assert.Contains("public static Panel NavList", src);                    // левое меню-разделов (настройки)
            Assert.Contains("public static void RoundButton", src);                 // скругление кнопок
            // секция-минимум DeepSeek: приглушённые КАПС + волосяная линия, БЕЗ плашки
            Assert.DoesNotContain("FillRectangle(br, 0, 8, 3, 16)", src);           // акцентная плашка секции убрана
        }

        [Fact]
        public void ObjectProperties_PanelRows_ChromeAndActionsBar()
        {
            var src = Read("BUDcad_2.2/ObjectPropertiesForm.cs");
            Assert.Contains("ModernUi.Chrome(_editPanel)", src);                    // финальный проход панели
            Assert.Contains("ModernUi.ActionsBar(_applyBtn, acceptCloseBtn)", src); // кнопки прижаты вниз
            Assert.Contains("y += ModernUi.RowStep;", src);                         // «воздух» между строками
            // секция «Метод расчёта» больше не складывает элементы в (0,0)
            Assert.Contains("Location = new Point(2, y)", src);
        }

        [Fact]
        public void ThemeManager_RespectsModernFieldTag()
        {
            // перекраска живого окна НЕ возвращает системную рамку полям «в хроме»,
            // а приглушённые подписи/секции НЕ перекрашиваются в яркий FormFg
            var tm = Read("BUDcad_2.2/ThemeManager.cs");
            Assert.Contains("ModernUi.FieldTag", tm);
            Assert.Contains("ModernUi.LabelTag", tm);
            Assert.Contains("ModernUi.LabelDimTag", tm);
            Assert.Contains("ModernUi.LabelAccentTag", tm);
        }

        // ========= 3) СВОЙСТВА СВЯЗИ («у линий!»): эскиз трубы + панель ============
        [Fact]
        public void ConnectionProperties_PipeSketch_AndDeepSeekPanel()
        {
            var src = Read("BUDcad_2.2/ConnectionPropertiesForm.cs");
            // 3D-эскиз ТРУБЫ слева: сцена-градиент, сетка-пол, контактная тень, фланцы
            Assert.Contains("OnDrawPanelPaint", src);
            Assert.Contains("контактная тень", src);
            Assert.Contains("фланцы", src);
            Assert.Contains("DrawFittingOnPipe", src);                               // арматура на эскизе
            // панель — ModernUi v2: строки/секции/хром/ActionsBar (pending-логика не менялась)
            Assert.Contains("ModernUi.Chrome(_mainPanel)", src);
            Assert.Contains("ModernUi.PropLabel(", src);
            Assert.Contains("ModernUi.ActionsBar(_btnApplyClose)", src);
            Assert.Contains("_pendDia", src);                                       // логика 1:1
        }

        // ========= 4) АРМАТУРА: редактор ветвей — тема, тени, ModernUi =============
        [Fact]
        public void ArmatureEditor_ThemedCanvas_ModernButtons()
        {
            var src = Read("BUDcad_2.2/ArmatureEditorForm.cs");
            // светлый «болваночный» фон 2000-х убран — палитра темы
            Assert.DoesNotContain("Color.FromArgb(248, 250, 252)", src);
            Assert.Contains("ThemeManager.GetPalette(ThemeManager.CurrentDark)", src);
            Assert.Contains("pal.CanvasBgSolid", src);                              // фон-«пол» из темы
            Assert.Contains("ModernUi.Button", src);                                // кнопки — фабрика ModernUi
            Assert.Contains("ModernUi.ActionsBar", src);                            // ОК/Отмена — снизу справа
            Assert.Contains("ModernUi.Header", src);                                // шапка как у окон свойств
            // диалог свойств арматуры — тот же язык (PropLabel + хром)
            Assert.Contains("ModernUi.PropLabel(\"Тип арматуры:\", y)", src);
        }

        // ========= 5) НАСТРОЙКИ: левое меню-разделов вместо ленты TabControl =======
        [Fact]
        public void DisplaySettings_LeftNav_InsteadOfTabControl()
        {
            var src = Read("BUDcad_2.2/DisplaySettingsForm.cs");
            Assert.DoesNotContain("new TabControl(", src);
            Assert.DoesNotContain("new TabPage(", src);
            Assert.Contains("ModernUi.NavList(new[] { \"Трубы\", \"Аппараты\", \"Датчики\", \"Насосы\", \"Арматуры\", \"Канва\", \"Выноски\", \"Единицы\" }", src);
            Assert.Contains("ModernUi.ActionsBar(btnOk, btnCancel)", src);
            Assert.Contains("ModernUi.Chrome(page)", src);                          // единицы — поля-хром
        }
    }
}
