

// Главное окно приложения: меню, канва, панель результатов, таймер симуляции;
// запуск гидравлики/симуляции, ПИД, пинч, отчёты, Digital Twin.
// v22: единый профиль сходимости (O3), MatchEvaluator в расшифровке сообщений (O5).
// ============================================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace TechScheme
{
    public partial class MainForm : Form
    {
        public const string AppTitle = "BUDcad 2.2"; // w21r: брендинг 2.2 (команда владельца 21:22)
        /// <summary>Единая метка версии для палитры сайдбара и формы активации (З149):
        /// версия поднимается правкой владельца, дата фиксирована. Значение AppVersion
        /// (журнал/Справка) не используется — метки больше не расходятся.</summary>
        public const string AppVersionStamp = "2.3.66 · v58.9.148 от 14.12.2026";
        public const string AppVersion = "2.3.0-w49"; // w35: анти-OOM защита рендера: корень «висит/улетела» — OutOfMemoryException в DrawSelection КАЖДЫЙ кадр (GDI+ на NaN/Inf в координатах/радиусе выделенного объекта или вида). Сан-чеки: DrawSelection, DrawObject, Unproject (маркер NaN при вырожденном виде), ZoomAt (отклонение зума), StepZoomAnimation (пан не уводится), кламп координат новых объектов ±2000 м; журнал «ЗАЩИТА РЕНДЕРА» 1/с // w34: фит считает масштаб по экранному вертикальному габариту (в 3D вертикаль сжата в 0,5 — раньше схема занимала полканвы «масштаб улетел»); телеметрия FIT с фактической паной и размером канвы; журнал VIEW всех изменений вида (Restore/Reset/ZoomAt/RotateAround) — источник любого «улёта» виден в log.txt // w33: фит при загрузке отложен до первого кадра с реальным размером канвы (уход «масштаб улетел» при автозагрузке на старте) + телеметрия FIT в log.txt; мини-карта в ориентации канвы (поворот на yaw, top — без) // w32: сетка Light приглушена (alpha 55/72); минор отключён в обоих видах — единая частота клеток; мини-карта: вьюпорт-полигон обрезан клипом (уход «поле расползается по канве»); превью плиток в 3D-виде (уход «сплющенных эллипсов» в палитре) // w31: FitAllObjects по МИРОВОМУ bbox (гарантия «схема в кадре» при любом yaw — уходит «камера бесконечно отдалилась»), fit ВСЕГДА при загрузке, в 3D сетка без минора и с дальностью x3 (убрана «ткань» у горизонта) // w30: кэш градиентов убран совсем (новая кисть на вызов, как в 2.1) — исключение set_WrapMode исключено конструктивно; плотность сетки: минор только при клетке >= 6 px, major прореживание при < 2 px // w29: та же болезнь на градиентных кистях — using в DrawEjector и диспоз при переполнении кэша градиентов убраны; «Parameter is not valid» на set_WrapMode исчезает // w28: КОРЕНЬ «Parameter is not valid» — перья ThemeManager-кэша диспозировались через using (сетка/оси/линейка/поток); шторм перерисовок при ShowGrid=true и был «зависанием 120 с» // w27: LOG_miss и log.txt в корне рядом с exe; замер времени загрузки; лог факта настроек отображения // w26: перерисовка после настроек отображения восстановлена (склейка №3), сетка Light заметная, телеметрия загрузки в log.txt // w25: исключение рендера печатается в лог формы (диагностика «нет сетки/зависло») // w24: КОРЕНЬ «белого листа» — Controls.Add(_canvas) был закомментирован слиянием строк (канва не добавлялась на форму); превью плиток без выносок («тите симу» = «запустите симуляцию» из выноски) // w23: FitAllObjects (белый лист при загрузке старых сохранений — вид подгоняется под сцену), меню «Подогнать под схему», версия в сайдбаре прижата вниз // w22: счётчики после загрузки, страховка рендера, плитки 78x96, мастер-код в любом поле // w22: правки по скрину владельца 21:31 — счётчики после загрузки, страховка вида/рендера, плитки 78x96, превью без текста, мастер-код в любом поле // w21: подпись «Расч. терминал» в выноске/имени (замечание Димы 11:12) // w21: подпись «Расч. терминал» в выноске/имени (замечание Димы 11:12) // w20: P0 — анти-разнос (кламп Q), пауза со стоп-кадром // w19: трекер активности (поминутно, пуш 5 мин, оцифрованные категории) // w18: f8+124+127 — фаза штюцера в выноске («фаза: газ» при штюцере над уровнем); демпфер застойного насоса (P всаса = источник); ζ горелки FurnaceConfig.FuelNozzleZeta (R += LocalResistanceToR, поле в редакторе печи); кламп воздуха по потребности сгорания (λ=1,2)

        // v49 (оформление п.7): какой проект открыт — в заголовке окна
        private string _projectName49 = "";
        public void UpdateTitle49(string name = null)
        {
            if (name != null) _projectName49 = name;
            Text = AppTitle + " (" + AppVersion + ")" + (_projectName49.Length > 0 ? " — «" + _projectName49 + "»" : " — Технологическая схема 3D"); // w21r: версия в имени окна
        }
        public static readonly string BuildDate = GetBuildDate();
        private static string GetBuildDate() { try { string loc = System.Reflection.Assembly.GetExecutingAssembly().Location; if (!string.IsNullOrEmpty(loc) && System.IO.File.Exists(loc)) return System.IO.File.GetLastWriteTime(loc).ToString("dd.MM.yyyy"); } catch { /* страховка v55.18: Delete автокопии/метка сборки: сбой не влияет на данные */ } return DateTime.Now.ToString("dd.MM.yyyy"); }
        public const string AppAuthor = "к.т.н. Будник В.А.";
        public const string AppCompany = "ООО \"Хаммель IT\"";
        public const string AppYear = "2026";

        private MenuStrip _menu;
        private Panel _sidebar;
        private FlowLayoutPanel _sideFlow;
        private FlowLayoutPanel _palette; // v2.3-w5: палитра объектов (поле для обновления превью)
        private CanvasControl _canvas;
        private TextBox _log;

        private System.Windows.Forms.Timer _simTimer;
        private SimulationState _simState;
        private Button _simButton;

        // v58.9.174 (ЗАДАЧА F): localhost-API — запрос из Program.Main (ключи --api-port/--api-token).
        // По умолчанию ВЫКЛЮЧЕН (ТЗ 5A: включается ТОЛЬКО явным действием владельца).
        public static bool ApiPortRequested;
        public static string ApiTokenRequested;
        private TechScheme.Api.BudcadApiServer _apiServer;
        // v2.3-w8: статусбар
        private StatusStrip _statusStrip;
        private ToolStripStatusLabel _statusChip;
        private ToolStripStatusLabel _statusCounts;
        // SP0-TAIL-3 (TASK_9): новые сегменты рядом со старыми (старые не удаляются)
        private ToolStripStatusLabel _statusSolver;
        private ToolStripStatusLabel _statusAlarms;
        private ToolStripMenuItem _simMenuItem;
        private Label _simLabel;
        private double _lastSensorTime130 = double.NaN; // v58.9.130: время прошлого тика для шага релаксации датчика
        private Button _pauseButton; // w20: пауза симуляции (стоп-кадр)
        private bool _simPaused;     // w20: флаг паузы
        private bool _simRunning;

        private System.Windows.Forms.Timer _autosaveTimer;

        public static string AppDataDir => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BUDcad");
        public static string AutosavePath => System.IO.Path.Combine(AppDataDir, "autosave.json");
        private Button _linkButton;
        private Button _twinButton;
        private readonly ToolTip _tooltips = new ToolTip { AutoPopDelay = 12000, InitialDelay = 350, ReshowDelay = 200 };

        private Dictionary<int, ObjectPropertiesForm> _propForms = new Dictionary<int, ObjectPropertiesForm>();
        // P4 (PSR XLIX): немодальный док-инспектор (Ctrl+1) — панель свойств выделенного объекта
        private InspectorPanel _inspector;
        private Panel _inspectorHost;

        private SceneObject _selectedObject;
        private SceneConnection _selectedConn;
        private readonly Random _random = new Random();
        private HydraulicsData _hydraulicsData = new HydraulicsData();

        public readonly Dictionary<int, FlashResult> FlashResults = new Dictionary<int, FlashResult>();

        private DigitalTwinManager _digitalTwin;
        private DigitalTwinData _digitalTwinData = new DigitalTwinData();

        private SensorChartDockForm _chartForm;
        private bool _isDirty = false;
        public DisplaySettings DisplaySettings { get; private set; } = new DisplaySettings();

        private static readonly Color SidebarColor = Color.FromArgb(30, 38, 50);
        private static readonly Color ButtonColor = Color.FromArgb(45, 54, 70);
        private static readonly Color AccentColor = Color.FromArgb(0, 150, 136);
        private static readonly Color SectionColor = Color.FromArgb(140, 155, 170);

        public MainForm()
        {
            UpdateTitle49();
            StartPosition = FormStartPosition.CenterScreen;
            Size = new Size(1280, 800);
            MinimumSize = new Size(940, 620);
            Font = new Font("Segoe UI", 9.75f);
            BackColor = Color.FromArgb(246, 249, 252);

            this.DoubleBuffered = true;
            this.SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);

            _digitalTwin = new DigitalTwinManager();
            _digitalTwin.Log += (msg) => Log("TWIN: " + msg);
            SessionLog.GuiSink = Log; // v53.1: объектные действия (реакции/состав) — и в GUI-журнал

            BuildUi();
            ComponentLibrary.Load();
            Log("Добро пожаловать в " + AppTitle + ". Кликните по штуцеру-кубу для связи.");

            // v58.9.174 (ЗАДАЧА F): localhost-API поднимается ТОЛЬКО по ключу запуска
            // --api-port N [--api-token T] (Program.Main). Сервер работает над ТОЙ ЖЕ
            // сценой, что и UI: BudcadApiScene-адаптер поверх _canvas.Objects/Connections.
            // По умолчанию ВЫКЛЮЧЕН (ТЗ 5A). Выключение — закрытие приложения.
            if (ApiPortRequested)
            {
                try
                {
                    // v58.9.174: сервер работает над ЖИВОЙ сценой канваса — «одна истина»
                    // (TЗ 5A: UI и агенты вызывают одни команды над одними данными).
                    // Settings — из UI-настроек проекта (HydraulicsData → HydraulicSettings).
                    var apiSettings = new HydraulicSettings
                    {
                        MaxIterations = _hydraulicsData.MaxNewtonIterations,
                        Tolerance = _hydraulicsData.ConvergenceTolerance,
                        RelaxationFactor = _hydraulicsData.RelaxationFactor,
                        DynamicCapacity = _hydraulicsData.DynamicCapacity,
                        PipeInventory = _hydraulicsData.PipeInventory,
                        UsePR = _hydraulicsData.UsePR,
                    };
                    var apiScene = TechScheme.Api.BudcadApiScene.Wrap(_canvas.Objects, _canvas.Connections, apiSettings, _simState ?? new SimulationState());
                    _apiServer = new TechScheme.Api.BudcadApiServer(apiScene, new TechScheme.Api.BudcadApiOptions { Token = ApiTokenRequested });
                    _apiServer.Start();
                    Log("API: локальный сервер запущен — http://127.0.0.1:" + _apiServer.Port + (string.IsNullOrEmpty(ApiTokenRequested) ? " (без токена)" : " (токен задан)"));
                }
                catch (Exception exApi)
                {
                    Log("API: НЕ запущен — " + exApi.Message);
                    _apiServer = null;
                }
            }
        }

        private void BuildUi()
        {
            // Сп3 (TASK_13, Р-18): рабочая область — вкладки «Схема | Пинч | Отчёт | Журнал»
            // (MainFormTabs.cs); первым в коллекции — Fill-область докается после меню (Top)
            // и статусбара (Bottom), обратный порядок докинга WinForms.
            BuildWorkspaceTabs();
            Controls.Add(_mainTabs);
            _canvas = new CanvasControl { Dock = DockStyle.Fill };
            _canvas.PreviewCacheInvalidated += _ => RefreshPalettePreviews(); // v2.3-w47: плитка обновляется сразу после правки свойств (улика 03:40:34 19.11)
            _canvas.SceneChanged += (s, e) => UpdateStatusCounts(); // v2.3-w8: счётчики статусбара
            _canvas.SceneChanged += (s, e) => UpdateStatusExtras(_canvas.HydraulicResult); // SP0-TAIL-12 (TASK_9)
            _canvas.SelectionChanged += OnObjectSelected;
            _canvas.PropertiesRequested += OnPropertiesRequested;
            _canvas.ConnectionPropertiesRequested += OnConnectionPropertiesRequested;
            _canvas.DeleteRequested += (s, e) => DeleteSelected();
            _canvas.CtrlLinkModeChanged += OnCtrlLinkModeChanged;
            _canvas.ConnectionSelected += OnConnectionSelected;
            _canvas.LinkCreated += (s, c) => Log($"Создана связь: {c.Name}");
            _canvas.SceneChanged += (s, e) =>
            {
                // v24: во время симуляции SceneChanged (перетаскивание, открытие арматуры) не
                // инвалидирует результат — датчики не «мигают» нулём, тик сам пересчитает сеть.
                if (_simRunning) { MarkDirty(); _canvas.Invalidate(); }
                else { if (!CanvasControl.DiagNoRecalc) InvalidateCalc(); ActivityTracker.Track(ActivityTracker.CatEdit); } // w19; w36-D: тумблер DIAG «без перерасчёта»
            };
            ControllerEngine.Logger = msg => Log("ПИД: " + msg);
            _canvas.FlashComputed += (objId, fr) =>
            {
                if (fr == null) return;
                FlashResults[objId] = fr;
                MarkDirty();
                Log($"Флэш сохранён для объекта Id={objId}: β={fr.Beta:0.###}");
            };
            _canvas.DisplaySettings = DisplaySettings;
            ThemeManager.SetDark(DisplaySettings.ThemeDark); // v2.3-w1: тёмная тема форм
            RefreshPalettePreviews(); // v2.3-w5
            _tabScheme.Controls.Add(_canvas); // w24: строка слилась с комментарием — канва не добавлялась на форму, «белая пустая канва» была фоном формы (урок w8: комментарии в однострочных блоках); Сп3 (TASK_13): канва — вкладка «Схема»
            _canvas.RenderError += msg => Log("ОШИБКА РЕНДЕРА канвы: " + msg); // w25: диагностика рендера в лог формы

            // P4 (PSR XLIX): немодальный док-инспектор (Ctrl+1) — панель у правого края канвы
            _inspectorHost = new Panel { Dock = DockStyle.Right, Width = 300, Visible = false, BackColor = Color.FromArgb(40, 44, 52) };
            _inspector = new InspectorPanel { Dock = DockStyle.Fill };
            _inspector.PropertiesRequested += (s, e) => OnPropertiesRequested(this, e);
            _inspector.NameChanged += () => _canvas.Invalidate();
            _inspectorHost.Controls.Add(_inspector);
            _tabScheme.Controls.Add(_inspectorHost);   // Сп3 (TASK_13): панель свойств — вкладка «Схема»
            _inspectorHost.BringToFront(); // док-полка справа поверх Fill-канвы

            // Сп3 (TASK_13, Р-20): журнал — вкладка «Журнал» (В-1: последние 200 событий +
            // фильтр по уровню); существующий контрол перенесён в контейнер вкладки,
            // SetChildIndex — Fill первым в z-порядке (докинг — с последнего индекса).
            // Полный лог по-прежнему пишется в log.txt (Logger.Write в Log()).
            _log = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = Color.White, ForeColor = Color.FromArgb(60, 70, 85), Font = new Font("Consolas", 8.75f) };
            _tabJournal.Controls.Add(_log);
            _tabJournal.Controls.SetChildIndex(_log, 0);

            // v2.3-w8: статусбар (индикатор состояния + счётчики сцены) — ниже лога
            _statusStrip = new StatusStrip
            {
                Dock = DockStyle.Bottom,
                BackColor = Color.FromArgb(24, 27, 34),
                SizingGrip = false
            };
            _statusChip = new ToolStripStatusLabel { Text = "ГОТОВ", AutoSize = true, Margin = new Padding(6, 2, 8, 2) };
            _statusCounts = new ToolStripStatusLabel { Text = "Объекты: 0 • Связи: 0", AutoSize = true, ForeColor = Color.FromArgb(180, 190, 200) };
            // SP0-TAIL-4 (TASK_9): S1 «Решатель» + S2 «Тревоги»; цвета только из ThemePalette
            _statusSolver = new ToolStripStatusLabel { Text = "Решатель: готов", AutoSize = true, ForeColor = ThemeMenuPalette.StatusNeutral };
            _statusAlarms = new ToolStripStatusLabel { Text = "Тревоги: 0", AutoSize = true, ForeColor = ThemeMenuPalette.StatusOk };
            _statusStrip.Items.Add(_statusChip);
            _statusStrip.Items.Add(new ToolStripStatusLabel { Spring = true });
            _statusStrip.Items.Add(_statusCounts);
            _statusStrip.Items.Add(_statusSolver);
            _statusStrip.Items.Add(_statusAlarms);
            Controls.Add(_statusStrip);

            _sidebar = new Panel { Dock = DockStyle.Left, Width = 300, BackColor = SidebarColor };
            var header = new Label { Text = AppTitle, ForeColor = Color.White, Font = new Font("Segoe UI Semibold", 13f), AutoSize = false, Height = 52, Width = 270, TextAlign = ContentAlignment.MiddleLeft, Margin = new Padding(0), Tag = "sidebar-header" }; // v2.3-w11: фирменный стиль
            _sideFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(14, 4, 14, 10) };

            _sideFlow.Controls.Add(header);
            _sideFlow.Controls.Add(SectionLabel("ОБЪЕКТЫ (Drag & Drop)"));
            // r57-ФИКС-2 (QA, перенос из недоставленной правки r56): убрано затенение поля локальной
            // переменной (var _palette → поле): поле _palette оставалось null, UpdatePalettePreviews
            // всегда выходил по guard, превью плиток палитры не обновлялись (предупреждение CS0649).
            _palette = new FlowLayoutPanel
            {
                Width = 270,
                Height = 490,
                AutoScroll = true, // w22: если плитки не влезают по высоте — прокрутка, а не обрезка
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true,
                Margin = new Padding(0),
                BackColor = SidebarColor
            };
            AddPaletteItem(_palette, ObjectKind.Tank, "Емкость");
            AddPaletteItem(_palette, ObjectKind.Separator, "Сепаратор");
            AddPaletteItem(_palette, ObjectKind.Reactor, "Реактор");
            AddPaletteItem(_palette, ObjectKind.Pump, "Насос");
            AddPaletteItem(_palette, ObjectKind.Compressor, "Компрессор"); // v55.1 (Дима З6)
            AddPaletteItem(_palette, ObjectKind.Ejector, "Эжектор");
            AddPaletteItem(_palette, ObjectKind.Column, "Колонна"); // v56 (реестр п.1)
            AddPaletteItem(_palette, ObjectKind.CalcTerminal, "Расч. терминал"); // v57 (реестр п.120, Т1)
            AddPaletteItem(_palette, ObjectKind.HeatExchanger, "Теплообменник");
            AddPaletteItem(_palette, ObjectKind.Cooler, "Охладитель");
            AddPaletteItem(_palette, ObjectKind.Heater, "Нагреватель");
            AddPaletteItem(_palette, ObjectKind.Node, "Узел");
            AddPaletteItem(_palette, ObjectKind.TerminalPoint, "Крайняя точка");
            AddPaletteItem(_palette, ObjectKind.Furnace, "Печь");
            AddPaletteItem(_palette, ObjectKind.Sensor, "Датчик");
            AddPaletteItem(_palette, ObjectKind.Controller, "Регулятор");
            _sideFlow.Controls.Add(_palette);

            _sideFlow.Controls.Add(SectionLabel("ВИД"));
            _sideFlow.Controls.Add(IconRow(
                IconSideButton("view_left", "Повернуть влево", (s, e) => _canvas.RotateAround(new Point(_canvas.Width / 2, _canvas.Height / 2), -Math.PI / 18)),
                IconSideButton("view_right", "Повернуть вправо", (s, e) => _canvas.RotateAround(new Point(_canvas.Width / 2, _canvas.Height / 2), Math.PI / 18)),
                IconSideButton("view_reset", "Сброс вида", (s, e) => _canvas.ResetView())));

            _sideFlow.Controls.Add(SectionLabel("ДЕЙСТВИЯ"));
            _linkButton = IconSideButton("act_link", "Связать", (s, e) => ToggleLinkMode());
            _sideFlow.Controls.Add(IconRow(_linkButton,
                IconSideButton("act_delete", "Удалить выбранное", (s, e) => DeleteSelected())));

            _sideFlow.Controls.Add(SectionLabel("ПРОЕКТ"));
            _sideFlow.Controls.Add(IconRow(
                IconSideButton("proj_color", "Цвет поля", (s, e) => PickFieldColor()),
                IconSideButton("proj_save", "Сохранить проект", (s, e) => SaveProject()),
                IconSideButton("proj_load", "Загрузить проект", (s, e) => LoadProject()),
                IconSideButton("proj_clear", "Очистить всё", (s, e) => ClearAll())));

            _sideFlow.Controls.Add(SectionLabel("РАСЧЁТ"));
            _simButton = IconSideButton("calc_play", "Запустить симуляцию", (s, e) => ToggleSimulation());
            _pauseButton = IconSideButton("calc_pause", "Пауза симуляции (стоп-кадр)", (s, e) => ToggleSimPause());
            _pauseButton.Visible = false;
            _sideFlow.Controls.Add(IconRow(
                IconSideButton("calc_run", "Рассчитать гидравлику", (s, e) => RunHydraulics()),
                _simButton,
                _pauseButton));
            _sideFlow.Controls.Add(IconRow(
                IconSideButton("calc_settings", "Настройки расчёта", (s, e) => ShowHydraulicsSettings()),
                IconSideButton("calc_reset", "Сбросить расчёт", (s, e) => ClearHydraulics()),
                IconSideButton("calc_components", "Библиотека компонентов", (s, e) => ShowComponentLibrary())));

            _sideFlow.Controls.Add(SectionLabel("DIGITAL TWIN"));
            _twinButton = IconSideButton("calc_components", "Digital Twin: подключение к OPC UA / Modbus", (s, e) => ShowDigitalTwin());
            _sideFlow.Controls.Add(IconRow(_twinButton));

            _sideFlow.Controls.Add(SectionLabel("ГРАФИКИ"));
            _sideFlow.Controls.Add(IconRow(
                IconSideButton("calc_chart", "Графики датчиков", (s, e) => ShowCharts())
            ));

            var versionLabel = new Label { Text = AppVersionStamp, ForeColor = ThemeMenuPalette.MenuFg, AutoSize = false, Dock = DockStyle.Bottom, Height = 34, Width = 270, TextAlign = ContentAlignment.MiddleRight, Margin = new Padding(0, 2, 14, 0), Tag = "section" }; // w23: версия прижата ВНИЗ сайдбара (была свободная — прилипала к верху и срезалась по высоте, замечание владельца 22:54) // З149: единая метка AppVersionStamp + светлый текст
            _sidebar.Controls.Add(versionLabel);
            _sidebar.Controls.Add(_sideFlow);
            _tabScheme.Controls.Add(_sidebar);   // Сп3 (TASK_13): палитра объектов — вкладка «Схема»

            _menu = new MenuStrip();
            ThemeMenuPalette.ApplyDarkMenu(_menu); // SP0-TAIL-2 (R45-1): тёмная тема меню
            var mFile = new ToolStripMenuItem("Файл");
            // v26 (запрос технолога, п.7): пункт «Новый проект» — создать с нуля, а не «очистить»
            mFile.DropDownItems.Add("Новый проект", null, (s, e) => NewProject());
            mFile.DropDownItems.Add("Сохранить проект", null, (s, e) => SaveProject());
            mFile.DropDownItems.Add("Загрузить проект", null, (s, e) => LoadProject());
            mFile.DropDownItems.Add("Сформировать отчет Word…", null, (s, e) => GenerateReport());
            mFile.DropDownItems.Add("Экспорт в DXF (AutoCAD)…", null, (s, e) => ExportCad("dxf"));
            mFile.DropDownItems.Add("Экспорт в SVG (вектор)…", null, (s, e) => ExportCad("svg"));
            mFile.DropDownItems.Add("Экспорт в PNG (2×)…", null, (s, e) => ExportPng2x()); // v2.3-w9
            mFile.DropDownItems.Add("Экспорт в PNG (векторный, 4×)…", null, (s, e) => ExportPngSkia4x()); // v2.3-w10
            mFile.DropDownItems.Add("Экспорт в PDF (вектор)…", null, (s, e) => ExportCad("pdf"));
            mFile.DropDownItems.Add(new ToolStripSeparator());
            mFile.DropDownItems.Add("Сохранить в базу данных (SQLite)…", null, (s, e) => SaveProjectToDatabase());
            mFile.DropDownItems.Add("Загрузить из базы данных…", null, (s, e) => LoadProjectFromDatabase());
            mFile.DropDownItems.Add(new ToolStripSeparator());
            mFile.DropDownItems.Add("Очистить всё", null, (s, e) => ClearAll());
            mFile.DropDownItems.Add(new ToolStripSeparator());
            mFile.DropDownItems.Add("Выход", null, (s, e) => this.Close());

            var mObjects = new ToolStripMenuItem("Объекты");
            mObjects.DropDownItems.Add("Емкость", null, (s, e) => AddObject(ObjectKind.Tank));
            mObjects.DropDownItems.Add("Насос", null, (s, e) => AddObject(ObjectKind.Pump));
            mObjects.DropDownItems.Add("Сепаратор", null, (s, e) => AddObject(ObjectKind.Separator));
            mObjects.DropDownItems.Add("Узел", null, (s, e) => AddObject(ObjectKind.Node));
            mObjects.DropDownItems.Add("Крайняя точка", null, (s, e) => AddObject(ObjectKind.TerminalPoint));
            mObjects.DropDownItems.Add("Печь", null, (s, e) => AddObject(ObjectKind.Furnace));
            mObjects.DropDownItems.Add("Теплообменник", null, (s, e) => AddObject(ObjectKind.HeatExchanger));
            mObjects.DropDownItems.Add("Реактор", null, (s, e) => AddObject(ObjectKind.Reactor));
            mObjects.DropDownItems.Add("Охладитель", null, (s, e) => AddObject(ObjectKind.Cooler));
            mObjects.DropDownItems.Add("Нагреватель", null, (s, e) => AddObject(ObjectKind.Heater));
            mObjects.DropDownItems.Add("Датчик", null, (s, e) => AddObject(ObjectKind.Sensor));
            mObjects.DropDownItems.Add("Регулятор", null, (s, e) => AddObject(ObjectKind.Controller));

            var mView = new ToolStripMenuItem("Вид");
            mView.DropDownItems.Add("Повернуть влево", null, (s, e) => _canvas.RotateAround(new Point(_canvas.Width / 2, _canvas.Height / 2), -Math.PI / 18));
            mView.DropDownItems.Add("Повернуть вправо", null, (s, e) => _canvas.RotateAround(new Point(_canvas.Width / 2, _canvas.Height / 2), Math.PI / 18));
            mView.DropDownItems.Add(new ToolStripSeparator());
            mView.DropDownItems.Add("Сброс вида", null, (s, e) => _canvas.ResetView());
            mView.DropDownItems.Add("Подогнать под схему", null, (s, e) => _canvas.FitAllObjects()); // w23
            // w36-D: диагностический ход «сепаратор уводит масштаб»: тумблеры отключения + дроп без drag-and-drop
            mView.DropDownItems.Add(new ToolStripSeparator());
            mView.DropDownItems.Add("Диагностика (DIAG)…", null, (s, e) => ShowDiagPanel());
            mView.DropDownItems.Add("DIAG: сепаратор в центр канвы", null, (s, e) => { Log("DIAG: программная установка сепаратора в центр канвы (без drag-and-drop)"); _canvas.DiagAddObject(ObjectKind.Separator, new Point(_canvas.Width / 2, _canvas.Height / 2), "DIAG-кнопка"); });
            mView.DropDownItems.Add("Цвет поля", null, (s, e) => PickFieldColor());
            mView.DropDownItems.Add(new ToolStripSeparator());
            mView.DropDownItems.Add("Графики датчиков…", null, (s, e) => ShowCharts());
            mView.DropDownItems.Add("Настройка отображения…", null, (s, e) => ShowDisplaySettings());
            // P4 (PSR XLIX): немодальный док-инспектор — палитра свойств у края канвы
            mView.DropDownItems.Add(new ToolStripSeparator());
            var miInspector = new ToolStripMenuItem("Инспектор") { ShortcutKeys = Keys.Control | Keys.D1 };
            miInspector.Click += (s, e) => ToggleInspector();
            mView.DropDownItems.Add(miInspector);

            var mActions = new ToolStripMenuItem("Действия");
            // v26 (запрос технолога): Undo/Redo в меню + подсказки клавиш напротив названий
            var miUndo = new ToolStripMenuItem("Отменить") { ShortcutKeys = Keys.Control | Keys.Z };
            miUndo.Click += (s, e) => _canvas.Undo();
            var miRedo = new ToolStripMenuItem("Вернуть") { ShortcutKeys = Keys.Control | Keys.Y };
            miRedo.Click += (s, e) => _canvas.Redo();
            mActions.DropDownItems.Add(miUndo);
            mActions.DropDownItems.Add(miRedo);
            mActions.DropDownItems.Add(new ToolStripSeparator());
            var miLink = new ToolStripMenuItem("Связать");
            miLink.Click += (s, e) => ToggleLinkMode();
            mActions.DropDownItems.Add(miLink);
            var miDelete = new ToolStripMenuItem("Удалить") { ShortcutKeyDisplayString = "Del" };
            miDelete.Click += (s, e) => DeleteSelected();
            mActions.DropDownItems.Add(miDelete);

            var mCalc = new ToolStripMenuItem("Расчёт");
            mCalc.DropDownItems.Add("Гидравлика", null, (s, e) => RunHydraulics());
            var simItem = new ToolStripMenuItem("Запустить симуляцию", null, (s, e) => ToggleSimulation());
            _simMenuItem = simItem;
            mCalc.DropDownItems.Add(simItem);
            mCalc.DropDownItems.Add("Настройки расчёта…", null, (s, e) => ShowHydraulicsSettings());
            mCalc.DropDownItems.Add("Результаты расчёта…", null, (s, e) => ShowResultsPanel());
            mCalc.DropDownItems.Add("Экспорт результатов (CSV)…", null, (s, e) => ExportResultsCsv());
            mCalc.DropDownItems.Add("Пинч-анализ", null, (s, e) => ShowPinchStudio()); // Сп3 (TASK_13, Р-19): вкладка «Пинч», не диалог
            mCalc.DropDownItems.Add("Открыть сетчатую диаграмму…", null, (s, e) => OpenPinchGridFromTab()); // Сп3 (TASK_13, Р-18): сетчатая — отдельным окном
            mCalc.DropDownItems.Add("Однократное испарение…", null, (s, e) =>
            {
                if (_selectedObject == null) { Toast.Show(this, "Сначала выберите объект — испарение считается по его составу."); return; }
                using (var f = new FlashForm(_selectedObject, _canvas.HydraulicResult))
                {
                    if (ThemeManager.ShowDialogFade(f, this) == DialogResult.OK && f.Result != null)
                    {
                        FlashResults[_selectedObject.Id] = f.Result;
                        MarkDirty();
                        Log($"Флэш сохранён для {_selectedObject.Name}: β={f.Result.Beta:0.###}");
                    }
                }
            });
            mCalc.DropDownItems.Add("Сбросить расчёт", null, (s, e) => ClearHydraulics());
            mCalc.DropDownItems.Add("Компоненты", null, (s, e) => ShowComponentLibrary());
            mCalc.DropDownItems.Add(new ToolStripSeparator());
            mCalc.DropDownItems.Add("Digital Twin (OPC UA / Modbus)…", null, (s, e) => ShowDigitalTwin());

            var mHelp = new ToolStripMenuItem("Справка");
            mHelp.DropDownItems.Add("О программе " + AppTitle, null, (s, e) => ShowAbout());

            _menu.Items.AddRange(new ToolStripItem[] { mFile, mObjects, mView, mActions, mCalc, mHelp });
            Controls.Add(_menu);

            _simLabel = new Label { Text = "", BackColor = Color.FromArgb(225, 30, 38, 50), ForeColor = Color.White, AutoSize = false, Size = new Size(340, 26), Location = new Point(12, 12), Padding = new Padding(8, 4, 4, 4), Font = new Font("Consolas", 9.5f), Visible = false };
            _canvas.Controls.Add(_simLabel);

            _simTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            _simTimer.Tick += (s, e) => OnSimTick();

            _autosaveTimer = new System.Windows.Forms.Timer { Interval = 300000 };
            _autosaveTimer.Tick += (s, e) => AutosaveNow();
            _autosaveTimer.Start();

            mFile.DropDownItems.Insert(2, new ToolStripMenuItem("Проверить схему", null, (s, e) => CheckSchema()));
        }

        private void ShowDisplaySettings()
        {
            using (var f = new DisplaySettingsForm(DisplaySettings))
            {
                if (ThemeManager.ShowDialogFade(f, this) == DialogResult.OK)
                {
                    DisplaySettings = f.Settings;
                    _canvas.DisplaySettings = DisplaySettings;
                    ThemeManager.SetDark(DisplaySettings.ThemeDark); // v2.3-w1
            RefreshPalettePreviews(); // v2.3-w5
                    ApplyWorkspaceTheme(); // Сп3 (TASK_13): вкладки — под текущую тему
                    _canvas.Invalidate(); // w26: строка слилась с комментарием — после ОК настроек канва не перерисовывалась («сетку включить не могу»)
                    Logger.Write($"НАСТРОЙКИ ОК: сетка={DisplaySettings.ShowGrid}, оси={DisplaySettings.ShowAxes}, тёмная={DisplaySettings.ThemeDark}, теплокарта={DisplaySettings.HeatMap}, мини-карта={DisplaySettings.MiniMap}"); // w27: фактические значения — в log.txt
                    MarkDirty();
                }
            }
        }

        /// <summary>Единая инвалидация расчётных данных (ревью v13 пп.4, 5, 17, 18):
        /// гидравлика + флэш синхронно, проект помечается изменённым.</summary>
        public void InvalidateCalc()
        {
            // v55.19 (реестр п.112): результат НЕ обнуляется — выноски показывают последнее
            // состояние с пометкой «(устар.)» (иначе после правки/на останове выноски пустые).
            if (_canvas.HydraulicResult != null) _canvas.HydraulicResult.IsStale = true;
            FlashResults.Clear();
            MarkDirty();
            _canvas.Invalidate();
        }

        public void MarkDirty()
        {
            if (!_isDirty)
            {
                _isDirty = true;
                Text = AppTitle + " — Технологическая схема 3D *";
            }
        }

        private void MarkClean()
        {
            _isDirty = false;
            UpdateTitle49();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_isDirty)
            {
                var res = MessageBox.Show(this, "В проекте есть несохраненные изменения. Сохранить перед выходом?", AppTitle, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);
                if (res == DialogResult.Yes)
                {
                    SaveProject();
                    if (_isDirty)
                    {
                        // v37 (ревью 20): пользователь отменил диалог сохранения — не циклим;
                        // спрашиваем ещё раз: закрыть без сохранения или остаться.
                        var res2 = MessageBox.Show(this, "Сохранение отменено. Закрыть без сохранения?", AppTitle, MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                        e.Cancel = (res2 == DialogResult.No);
                    }
                }
                else if (res == DialogResult.Cancel)
                {
                    e.Cancel = true;
                }
            }
            // v37 (ревью 7): не блокируем UI-поток ожиданием расчёта (раньше Sleep до 2 с).
            if (_hydRunning)
            {
                // v39 (ревью 6): застрявший расчёт не должен запирать закрытие навсегда —
                // «Да» закрывает без ожидания (фоновый расчёт завершится вместе с процессом).
                var resHyd = MessageBox.Show(this, "Идёт гидравлический расчёт.\r\n«Да» — закрыть без ожидания, «Нет» — остаться в приложении.", AppTitle, MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (resHyd == DialogResult.No) e.Cancel = true;
            }
            // Остановка фоновых процессов ТОЛЬКО при фактическом закрытии (ревью v13 п.2, v14 пп.3–4):
            // при отмене пользователем форма остаётся открытой — ToolTip и процессы не трогаем.
            if (!e.Cancel)
            {
                _isClosing = true;
                try { ActivityTracker.ShutdownFlush(); } catch { } // w19: флаш активности при закрытии
                try
                {
                    _simTimer?.Stop();
                    _autosaveTimer?.Stop();
                    if (_simRunning) StopSimulation("остановлена при закрытии приложения");
                    _digitalTwin?.Stop();
                    // v38 (ревью 2): Sleep-ожидание расчёта удалено — закрытие отменяется выше при _hydRunning (v37)
                }
                catch { /* страховка v55.18: Delete автокопии/метка сборки: сбой не влияет на данные */ }
                _tooltips?.Dispose();
            }
            base.OnFormClosing(e);
        }

        private void ShowCharts()
        {
            if (_chartForm == null || _chartForm.IsDisposed)
            {
                _chartForm = new SensorChartDockForm(_canvas);
                _chartForm.Location = new Point(this.Right - _chartForm.Width, this.Top);
                _chartForm.Height = this.Height;
                _chartForm.Show(this);
                _chartForm.FormClosed += (s, e) => _chartForm = null;
            }
            else
            {
                _chartForm.BringToFront();
            }
        }

        protected override void OnLocationChanged(EventArgs e)
        {
            base.OnLocationChanged(e);
            if (_chartForm != null && !_chartForm.IsDisposed)
                _chartForm.Location = new Point(this.Right - _chartForm.Width, this.Top);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (_chartForm != null && !_chartForm.IsDisposed)
                _chartForm.Height = this.Height;
        }

        private void AddPaletteItem(FlowLayoutPanel host, ObjectKind kind, string title)
        {
            // w48 (оформление п.3, разбор Димы 19.11): сбой одной плитки («Крайняя точка»
            // исчезала из перечня) не должен рвать построение палитры целиком
            try
            {
            // v2.3-w5: плитка с превью (render-to-texture); fallback — SidebarIcons при ошибке рендера
            Bitmap img = null;
            try { img = _canvas.GetObjectPreview(kind, ThemeManager.CurrentDark); }
            catch (Exception exPrev5832) { SessionLog.Write("ПАЛИТРА: превью объекта не отрендерено — " + exPrev5832.Message); } // v58.3.2 (М6): было catch {} — fallback на SidebarIcons остаётся, сбой виден
            if (img == null) img = SidebarIcons.Get("obj_" + kind);
            var btn = new Button
            {
                Tag = kind,
                Size = new Size(78, 96), // w22: 3 плитки влезают в панель 270 с запасом (замечание владельца 21:31)
                FlatStyle = FlatStyle.Flat,
                BackColor = ButtonColor,
                ForeColor = ThemeMenuPalette.MenuFg, // З149: светлый текст подписи на тёмной плитке (тот же оттенок, что в меню)
                Image = img,
                ImageAlign = ContentAlignment.TopCenter,
                TextAlign = ContentAlignment.BottomCenter,
                Text = title,
                Font = ThemeManager.Font("Segoe UI", 8.5f),
                Cursor = Cursors.Hand,
                Margin = new Padding(2, 0, 4, 4)
            };
            btn.FlatAppearance.BorderSize = 0;
            btn.FlatAppearance.MouseOverBackColor = Color.FromArgb(58, 70, 90);
            btn.FlatAppearance.MouseDownBackColor = Color.FromArgb(70, 84, 106);
            _tooltips.SetToolTip(btn, title + " — двойной клик: добавить, Drag: перетащить");

            Point mouseDownPoint = Point.Empty;
            bool canDrag = false;

            btn.MouseDown += (s, e) =>
            {
                if (e.Button == MouseButtons.Left)
                {
                    if (e.Clicks == 2) { AddObject(kind); _canvas.Invalidate(); canDrag = false; return; }
                    mouseDownPoint = e.Location;
                    canDrag = true;
                }
            };
            btn.MouseMove += (s, e) =>
            {
                if (e.Button == MouseButtons.Left && canDrag)
                {
                    if (Math.Abs(e.X - mouseDownPoint.X) > 15 || Math.Abs(e.Y - mouseDownPoint.Y) > 15)
                    {
                        canDrag = false;
                        btn.DoDragDrop(kind.ToString(), DragDropEffects.Copy);
                    }
                }
            };
            btn.MouseUp += (s, e) => { canDrag = false; };

            // v2.3-w5: hover-рамка плитки
            btn.MouseEnter += (s, e) => { btn.FlatAppearance.BorderSize = 1; btn.Invalidate(); };
            btn.MouseLeave += (s, e) => { btn.FlatAppearance.BorderSize = 0; btn.Invalidate(); };

            host.Controls.Add(btn);
            }
            catch (Exception exW48)
            {
                try { SessionLog.Write("ПАЛИТРА: сбой плитки «" + title + "»: " + exW48.Message); } catch { }
            }
        }

        // === v2.3-w5: обновление превью-плиток при смене темы =================================
        private void RefreshPalettePreviews()
        {
            if (_palette == null || _canvas == null) return;
            foreach (Control c in _palette.Controls)
            {
                var b = c as Button;
                if (b == null || !(b.Tag is ObjectKind)) continue;
                var kind = (ObjectKind)b.Tag;
                try { b.Image = _canvas.GetObjectPreview(kind, ThemeManager.CurrentDark); }
                catch { b.Image = SidebarIcons.Get("obj_" + kind); }
            }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (System.IO.File.Exists(AutosavePath))
            {
                var answer = MessageBox.Show(this, "Найдено автосохранение проекта:\n" + AutosavePath + "\n\nВосстановить?", AppTitle, MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (answer == DialogResult.Yes)
                {
                    // v39 (ревью 3): успех автосохранения — по результату загрузки, а не по числу
                    // объектов: автосейв с МЕНЬШИМ числом объектов раньше считался «битым» и терялся.
                    bool autosaveLoaded = LoadFromFile(AutosavePath, quiet: true);
                    if (autosaveLoaded) { try { System.IO.File.Delete(AutosavePath); } catch { /* страховка v55.18: Delete автокопии/метка сборки: сбой не влияет на данные */ } }
                    else
                    {
                        try
                        {
                            string corrupt = System.IO.Path.Combine(AppDataDir, "autosave.corrupt.json");
                            System.IO.File.Copy(AutosavePath, corrupt, true);
                            System.IO.File.Delete(AutosavePath);
                            Logger.Write("Автосохранение не загрузилось, отложено в " + corrupt);
                        }
                        catch { /* страховка v55.18: Delete автокопии/метка сборки: сбой не влияет на данные */ }
                    }
                }
                else
                {
                    try
                    {
                        string rejected = System.IO.Path.Combine(AppDataDir, "autosave.rejected.json");
                        System.IO.File.Copy(AutosavePath, rejected, true);
                        System.IO.File.Delete(AutosavePath);
                        Logger.Write("Восстановление отклонено; автосохранение отложено в " + rejected);
                    }
                    catch (Exception ex) { Logger.Write("Не удалось отложить автосохранение: " + ex.Message); }
                }
            }
        }

        
        // === v32: дедупликация повторяющихся сообщений (замечание оператора: лог заливали
        // тысячи одинаковых строк «Ньютон: стагнация» / «GGA: стагнация» каждый тик) ===
        private string _dedupLast = null;
        private int _dedupCount = 0;
        private void LogDedup(IEnumerable<string> messages)
        {
            foreach (var m in messages)
            {
                if (m == _dedupLast) { _dedupCount++; continue; }
                if (_dedupCount > 0 && _dedupLast != null)
                    Log(_dedupLast + $"  (повтор ×{_dedupCount + 1})");
                Log(m);
                _dedupLast = m; _dedupCount = 0;
            }
        }
        private void LogDedupEnd()
        {
            if (_dedupCount > 0 && _dedupLast != null) Log(_dedupLast + $"  (повтор ×{_dedupCount + 1})");
            _dedupLast = null; _dedupCount = 0;
        }

private void Log(string message)
        {
            // Сп3 (TASK_13, Р-20): событие — в кольцевой журнал (В-1: последние 200) и в log.txt;
            // отображение с фильтром по уровню — вкладка «Журнал» (AppendJournalLine/RebuildJournalView).
            DateTime now = DateTime.Now;
            _journal.Add(message, now);
            AppendJournalLine(message, now);
            Logger.Write(message);
        }

        private void ShowDigitalTwin()
        {
            using (var f = new DigitalTwinForm(_canvas, _digitalTwinData, _digitalTwin))
            {
                ThemeManager.ShowDialogFade(f, this);
                Log("Digital Twin: маппингов " + _digitalTwinData.Mappings.Count + ", OPC " + (_digitalTwin.OpcConnected ? "подключён" : "нет") + ", Modbus " + (_digitalTwin.ModbusConnected ? "подключён" : "нет"));
                MarkDirty();
            }
        }

        private void ShowComponentLibrary()
        {
            using (var f = new ComponentLibraryForm())
            {
                ThemeManager.ShowDialogFade(f, this);
                Log("Библиотека компонентов открыта (записей: " + ComponentLibrary.Items.Count + ", до 100).");
                InvalidateCalc();
            }
        }

        private void ShowAbout()
        {
            MessageBox.Show(this, AppTitle + " — версия " + AppVersion + " (сборка " + BuildDate + ")\n" +
                "Построение технологических схем на 3D-поле.\n" +
                "Гидравлика, фазовое равновесие (Ideal / PR EOS), симуляция,\n" +
                "ПИД-регуляторы, обратные клапаны, Digital Twin (OPC UA / Modbus).\n\n" +
                "Автор: " + AppAuthor + "\n" + AppCompany + ", " + AppYear,
                "Справка — " + AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void CheckSchema()
        {
            var errors = ValidateProjectForCalc();
            var warnings = new List<string>();
            foreach (var o in _canvas.Objects)
            {
                if (!_canvas.Connections.Any(c => c.FromId == o.Id || c.ToId == o.Id)) continue;
                if (!o.IsValidForCalc()) warnings.Add($"Объект «{o.Name}»: не заданы все параметры.");
            }
            if (errors.Count == 0 && warnings.Count == 0)
            {
                Log("Проверка схемы: ошибок и предупреждений нет");
                Toast.Show(this, "Ошибок и предупреждений нет."); return;
            }
            string msg = "";
            if (errors.Count > 0) msg += "ОШИБКИ:\n• " + string.Join("\n• ", errors) + "\n\n";
            if (warnings.Count > 0) msg += "ПРЕДУПРЕЖДЕНИЯ:\n• " + string.Join("\n• ", warnings);
            Log("Проверка схемы: " + errors.Count + " ошибок, " + warnings.Count + " предупреждений");
            MessageBox.Show(this, msg, AppTitle, MessageBoxButtons.OK, errors.Count > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
        }

        private void ToggleSimulation() { if (_simRunning) StopSimulation("остановлена пользователем"); else StartSimulation(); }

        // w20: пауза со стоп-кадром (просьба Димы, замечание 6.5 от 18.11): тик не выполняется,
        // время не идёт, экран показывает последнее состояние. Повторный клик — продолжение.
        private void ToggleSimPause()
        {
            if (!_simRunning) return;
            _simPaused = !_simPaused;
            if (_pauseButton != null) _pauseButton.Image = SidebarIcons.Get(_simPaused ? "calc_play" : "calc_pause", 40);
            double tP = _simState?.SimulationTime ?? 0; int tickP = _simState?.TickCount ?? 0;
            if (_simPaused)
            {
                _simLabel.Text = "ПАУЗА • стоп-кадр • t = " + tP.ToString("0") + " с • тик " + tickP;
                Log("Симуляция на паузе (стоп-кадр): t = " + tP.ToString("0") + " с, тик " + tickP + ". Повторный клик — продолжение.");
            }
            else
            {
                _simLabel.Text = "t = " + tP.ToString("0") + " с • тик " + tickP + " • ε = —";
                Log("Симуляция продолжена (t = " + tP.ToString("0") + " с, тик " + tickP + ")");
            }
        }

        private string TranslateHydraulicMessage(string msg)
        {
            if (string.IsNullOrEmpty(msg)) return msg;
            // v22 (O5): MatchEvaluator — расшифровываются ВСЕ ключи «id:nшт» в сообщении,
            // а не только первое вхождение (раньше сообщение с двумя узлами переводилось наполовину).
            return System.Text.RegularExpressions.Regex.Replace(msg, @"(\d+):n(\d+)", m2 =>
            {
                if (!int.TryParse(m2.Groups[1].Value, out int objId)) return m2.Value;
                if (!int.TryParse(m2.Groups[2].Value, out int nozzleId)) return m2.Value;
                var obj = _canvas?.Objects?.FirstOrDefault(o => o.Id == objId);
                if (obj == null) return m2.Value;
                var nz = obj.FindNozzle(nozzleId);
                string nzName = nz != null ? nz.Name : "штуцер " + nozzleId;
                return $"объекта «{obj.Name}» ({nzName})";
            });
        }

        private void StartSimulation()
        {
            // Симметричная блокировка (ревью v13 п.6): RunHydraulics при симуляции отказывает —
            // симуляция при работающей гидравлике тоже должна отказывать, иначе результат гидравлики
            // перезапишет HydraulicResult симуляции.
            if (_hydRunning)
            {
                Log("СИМУЛЯЦИЯ: заблокирована — дождитесь завершения гидравлического расчёта");
                Toast.Show(this, "Гидравлический расчёт выполняется. Дождитесь его завершения перед запуском симуляции.");
                return;
            }
            if (_canvas.Objects.Count == 0) { Toast.Show(this, "Схема пуста — сначала добавьте объекты."); return; }
            var errors = ValidateProjectForCalc();
            if (errors.Count > 0) { MessageBox.Show(this, "Симуляция заблокирована:\n• " + string.Join("\n• ", errors), AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }

            var invalidObjs = _canvas.Objects.Where(o => _canvas.Connections.Any(c => c.FromId == o.Id || c.ToId == o.Id) && !o.IsValidForCalc()).ToList();
            if (invalidObjs.Count > 0)
            {
                MessageBox.Show(this, "Симуляция заблокирована. Не все параметры заданы для подключенных объектов:\n" + string.Join("\n", invalidObjs.Select(o => "• " + o.Name)), AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                _canvas.Invalidate(); return;
            }

            SessionLog.ResetSteadyState(); // v53 (аудит 3.3): дельты стационарки — от НОВОГО сценария, не от предыдущего
            _lastSensorTime130 = double.NaN; // v58.9.130: новый сценарий — шаг не накоплен
            foreach (var o in _canvas.Objects.Where(x => x.Kind == ObjectKind.Sensor))
            {
                o.SensorHistory.Clear();
                o.RelaxedValue = double.NaN;
                o.AlarmState = 0; // v25: сброс алармов при очистке результатов
            }

            FlashEngine.PreferPR = _hydraulicsData.UsePR;
            _simState = new SimulationState();
            SimEngineChannels.Reset();
            SimEngineChannels.NewGeneration();
            if (_canvas.HydraulicResult != null && !_canvas.HydraulicResult.Converged)
            {
                // Несошедшийся/устаревший результат не грузим — пересчитаем ниже (ревью v12 п.4, п.13)
                Log("ГИДРАВЛИКА: сохранённый результат не сошёлся — пересчёт при старте симуляции");
                _canvas.HydraulicResult = null;
            }
            if (_canvas.HydraulicResult != null) _simState.LoadFrom(_canvas.HydraulicResult);

            foreach (var ctrl in _canvas.Objects.Where(o => o.Kind == ObjectKind.Controller))
                ControllerEngine.Reset(ctrl);

            if (_canvas.HydraulicResult == null)
            {
                var settings0 = new HydraulicSettings 
                { 
                    // v22 (O3): единый профиль сходимости — базовый бюджет 500, настройка пользователя
                    // учитывается сверху (раньше жёсткие 500 игнорировали MaxNewtonIterations).
                    MaxIterations = Math.Max(500, _hydraulicsData.MaxNewtonIterations),  
                    Tolerance = _hydraulicsData.ConvergenceTolerance, 
                    AmbientTemperature = _hydraulicsData.AmbientTemperature, 
                    UseLocalResistance = _hydraulicsData.UseLocalResistance,
                    UsePR = _hydraulicsData.UsePR, // v70 (п.27): флаг — в снапшоте настроек тика 
                    RelaxationFactor = 0.1, 
                    MinPressureBar = 0.001, 
                    DynamicCapacity = _hydraulicsData.DynamicCapacity, ReffMax = SimTickProfile.EffectiveReffMax(_hydraulicsData.ReffMax), // v29: миграция старого 1e6
                    PhaseSubsteps = _hydraulicsData.PhaseSubsteps, NozzleMiniInventory = _hydraulicsData.NozzleMiniInventory, // v55.8 (п.2) + v55.9 (п.3)
                    TwoPhasePipe = (PipeTwoPhaseMode)_hydraulicsData.TwoPhasePipe, // v74 (п.14)
                    TwoPhaseCStratified = _hydraulicsData.TwoPhaseCStratified, TwoPhaseCSlug = _hydraulicsData.TwoPhaseCSlug,
                    ScaleMetersPerPixel = _hydraulicsData.ScaleMetersPerPixel // v77 (п.37)
                };
                var res0Objects = _canvas.Objects.Select(o => o.Clone()).ToList();
                var res0Conns = _canvas.Connections.Select(c => c.Clone()).ToList();
                var res0 = HydraulicEngine.Calculate(res0Objects, res0Conns, settings0);
                
                if (res0.Errors.Count > 0)
                {
                    var errorLines = res0.Errors.Take(5).Select(TranslateHydraulicMessage);
                    string why = string.Join("\n• ", errorLines);
                    MessageBox.Show(this, "Симуляция заблокирована: стартовый расчёт содержит ошибки.\n• " + why, AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                if (!res0.Converged)
                {
                    Log("ВНИМАНИЕ: стартовый расчёт не сошёлся. Симуляция запускается с текущим состоянием.");
                }
                
                _canvas.HydraulicResult = res0; _simState.LoadFrom(res0);
                SyncDynamicFromCopies(res0Objects, res0Conns);
                Log("Симуляция стартует из стационарного расчёта.");
                // Предупреждение о большом перепаде (ревью v16 У1.6): экстремальные перепады —
                // частая причина несходимости GGA и внезапной остановки симуляции.
                if (res0.Nodes.Count > 1)
                {
                    double pMin = res0.Nodes.Where(n => !double.IsNaN(n.Pressure)).Min(n => n.Pressure);
                    double pMax = res0.Nodes.Where(n => !double.IsNaN(n.Pressure)).Max(n => n.Pressure);
                    if (pMax - pMin > 5.0)
                        Log($"ВНИМАНИЕ: перепад давления {pMax - pMin:0.##} бар — при больших перепадах GGA может расходиться, следите за логом.");
                }
            }
            // v58.9.139: шаг тика берётся из настроек, а не из литерала Interval=1000.
            _simTimer.Interval = (int)Math.Round(Math.Max(0.1, Math.Min(10.0, _hydraulicsData.TimeStepSeconds)) * 1000);
            _simRunning = true; _simTimer.Start(); _simLabel.Visible = true; _simLabel.Text = "t = 0 с • тик 0 • ε = —";
            _simPaused = false; if (_pauseButton != null) _pauseButton.Visible = true; // w20
            ApplyStatusChip("СИМУЛЯЦИЯ", Color.FromArgb(255, 24, 132, 96), Color.White); // v2.3-w8
            UpdateStatusExtras(null); // SP0-TAIL-8 (TASK_9): S1 «считает» (_simRunning=true)
            _canvas.EditingLocked = true;
            _canvas.AllowSimInteraction = true; // v24: разрешённые правки во время симуляции
            if (_simButton != null) { _simButton.Image = SidebarIcons.Get("calc_stop"); _simButton.BackColor = Color.FromArgb(180, 60, 40); }
            if (_simMenuItem != null) _simMenuItem.Text = "Остановить симуляцию";
            Log("Симуляция запущена (dt = " + (_simTimer.Interval / 1000.0).ToString("0.##") + " с)");
            // v42: журнал сеанса тестирования — новый сценарий + исходные данные
            SessionLog.SimulationStart(_canvas.Objects, _canvas.Connections, _hydraulicsData, _simTimer.Interval / 1000.0);
        }

        private void StopSimulation(string reason)
        {
            LogDedupEnd(); // v32: печатаем накопленный счётчик повторов
            _simTimer.Stop(); _simRunning = false; _simLabel.Visible = false; SimEngineChannels.Reset();
            _simPaused = false; if (_pauseButton != null) _pauseButton.Visible = false; // w20
            SetStatusReady(); // v2.3-w8
            _canvas.EditingLocked = _hydRunning;
            _canvas.AllowSimInteraction = false; // v24
            if (_simButton != null) { _simButton.Image = SidebarIcons.Get("calc_play"); _simButton.BackColor = ButtonColor; }
            if (_simMenuItem != null) _simMenuItem.Text = "Запустить симуляцию";
            Log("Симуляция " + reason + " (t = " + (_simState?.SimulationTime ?? 0).ToString("0") + " с, тик " + (_simState?.TickCount ?? 0) + ")");
            // v42: журнал сеанса — остановка + ФИНАЛЬНЫЙ статический результат (исходные данные
            // уже напечатаны при запуске; здесь — последнее стационарное решение сцены)
            SessionLog.SimulationStop(_canvas.HydraulicResult, reason);
            _canvas.Invalidate();
        }

        private double EffectiveRelax => Math.Max(0.05, Math.Min(1.0, _hydraulicsData.RelaxationFactor < 1.0 ? _hydraulicsData.RelaxationFactor : 0.2));

        private void OnSimTick()
        {
            try
            {
                SimEngineChannels.EnsureStarted();

                if (_simPaused) return; // w20: пауза — стоп-кадр, время не идёт

                SimTickResult applied = null;
                while (SimEngineChannels.TryReadResult(out var r)) applied = r;
                bool isStale = applied != null && applied.Generation != SimEngineChannels.CurrentGeneration;

                if (applied != null && !isStale)
                {
                    if (applied.Error != null)
                    {
                        Log("ОШИБКА симуляции: " + applied.Error.Message);
                        StopSimulation("остановлена по ошибке");
                        // Причина на виду (ревью v16 У1.6): оператор не смотрит в лог — показывает сообщение
                        MessageBox.Show(this, "Симуляция остановлена по ошибке:\n" + applied.Error.Message, AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }
                    // v58.3.3 (В3-в): разъяснение для аудита sync-over-async — applied.Result здесь
                    // НЕ Task.Result: SimTickResult — готовый DTO из Channel (TryReadResult выше),
                    // поле Result типа HydraulicResult. Блокирующего ожидания нет; это обычное
                    // чтание поля завершённого сообщения. False positive ревью r58.3.2.
                    var result = applied.Result;
                    _canvas.HydraulicResult = result;
                    if (applied.State != null) _simState = applied.State;

                    // Применение динамики копий к живой сцене — только в UI-потоке (ревью v12 п.1)
                    SyncDynamicFromCopies(applied.Objects, applied.Connections);

                    if (_digitalTwin != null && (_digitalTwin.OpcConnected || _digitalTwin.ModbusConnected))
                    {
                        _digitalTwin.ApplySensorValuesTo(result);
                    }

                    ControllerEngine.UpdateControllers(_canvas.Objects, _canvas.Connections, result, _simTimer.Interval / 1000.0);
                    // Диагностика насыщения (ревью v16 У1.3): раз в 10 тиков, чтобы не спамить
                    _saturationLogCounter = (_saturationLogCounter + 1) % 10;
                    if (_saturationLogCounter == 1)
                        foreach (var c in _canvas.Objects.Where(o => o.Kind == ObjectKind.Controller && (o.PidOutput <= 0.0 || o.PidOutput >= 1.0)))
                            Log($"ПИД «{c.Name}» насыщен: MV = {(c.PidOutput * 100):0.0}% — клапан в упоре (см. SP/PV/Kp).");

                    if (_digitalTwin != null && (_digitalTwin.OpcConnected || _digitalTwin.ModbusConnected))
                    {
                        _ = _digitalTwin.WriteControllerValuesAsync(_canvas.Objects);
                    }

                    // Троттлинг UI (ревью v17 У2.4, v18 У1.4/У2.3): перерисовка канвы, RefreshData открытых
                    // форм, графики, панель результатов и строка состояния — не чаще 4 Гц (окно 250 мс).
                    // Stopwatch вместо TickCount — без переполнения через 24.9 дня. UpdateSensorHistories
                    // остаётся на каждом тике: история датчиков не теряет точки. При тике 1 с поведение не меняется.
                    if (_uiThrottle.ElapsedMilliseconds >= 250)
                    {
                        _uiThrottle.Restart();
                        _canvas.InvalidateObjects(_canvas.Objects);
                        _canvas.InvalidateConnections(_canvas.Connections);
                        foreach (var f in _propForms.Values.ToList()) if (!f.IsDisposed) f.RefreshData();
                        _chartForm?.RefreshCharts();
                        UpdateResultsPanel(result, applied.StateTime);
                        _simLabel.Text = $"t = {applied.StateTime:0} с • тик {applied.StateTick} • ε = {result.ScaledResidual:0.00E+00} • {HydraulicEngine.ConvergenceStatusLabel(result)}";
                    var chipT = ThemeManager.StatusChip(result.Errors.Count > 0, result.Converged, applied.StateTick % 2 == 0); // v2.3-w8
                    ApplyStatusChip(chipT.Text, chipT.Bg, chipT.Fg); // мигание при несходимости — по чётности тика
                    UpdateStatusExtras(result); // SP0-TAIL-6 (TASK_9): S1/S2 из фактического result тика
                    }
                    // v39 (ревью 13): ошибки проверяем ДО записи датчиков — иначе в историю
                    // успевает попасть «мусорная» точка, а симуляция после этого останавливается.
                    if (result.Errors.Count > 0)
                    {
                        LogDedup(result.Errors.Take(3).Select(x => "СИМУЛЯЦИЯ ОШИБКА: " + TranslateHydraulicMessage(x)));
                        StopSimulation("остановлена по ошибке валидации");
                        MessageBox.Show(this, "Симуляция остановлена по ошибке валидации:\n• " + TranslateHydraulicMessage(result.Errors[0]), AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }
                    // v58.9.130: фактический шаг тика — разность накопленного времени симуляции.
                    // Первый тик после сброса — номинальный шаг профиля.
                    double dt130 = double.IsNaN(_lastSensorTime130)
                        ? SimTickProfile.DefaultTickSeconds
                        : Math.Max(1e-6, applied.StateTime - _lastSensorTime130);
                    _lastSensorTime130 = applied.StateTime;
                    UpdateSensorHistories(dt130);
                    if (_inspectorHost != null && _inspectorHost.Visible) _inspector.RefreshValues(); // P4: live-значения
                    LogDedup(result.Warnings.Take(2).Select(x => "СИМУЛЯЦИЯ: " + TranslateHydraulicMessage(x)));
                    SessionLog.OnTick(result, applied.StateTime); // v42: избирательная печать тика
                }

                if (_simRunning)
                {
                    var settings = new HydraulicSettings
                    {
                        MaxIterations = SimTickProfile.MaxIterationsPerTick,
                        Tolerance = _hydraulicsData.ConvergenceTolerance,
                        AmbientTemperature = _hydraulicsData.AmbientTemperature,
                        UseLocalResistance = _hydraulicsData.UseLocalResistance,
                    UsePR = _hydraulicsData.UsePR, // v70 (п.27): флаг — в снапшоте настроек тика
                        RelaxationFactor = EffectiveRelax,
                        SimMode = SimTickProfile.SimMode,
                        MinPressureBar = SimTickProfile.MinPressureBar,
                        AddNoise = _hydraulicsData.AddNoise, // v58.9.139: переключается в настройках
                        NoiseAmplitude = SimTickProfile.NoiseAmplitude,
                        DynamicCapacity = _hydraulicsData.DynamicCapacity,
                        PipeInventory = _hydraulicsData.PipeInventory, // v27
                        PhaseSubsteps = _hydraulicsData.PhaseSubsteps, // v55.8 (реестр п.2)
                        NozzleMiniInventory = _hydraulicsData.NozzleMiniInventory, // v55.9 (реестр п.3)
                        TwoPhasePipe = (PipeTwoPhaseMode)_hydraulicsData.TwoPhasePipe, // v74 (п.14)
                        TwoPhaseCStratified = _hydraulicsData.TwoPhaseCStratified, TwoPhaseCSlug = _hydraulicsData.TwoPhaseCSlug, // v74 (п.14)
                        ScaleMetersPerPixel = _hydraulicsData.ScaleMetersPerPixel, // v77 (п.37)
                        ReffMax = SimTickProfile.EffectiveReffMax(_hydraulicsData.ReffMax) // v29: миграция старого 1e6
                    };
                    var req = new SimTickRequest
                    {
                        Generation = SimEngineChannels.CurrentGeneration,
                        Stationary = false,
                        // Глубокие копии (ревью v12 п.1): воркер мутирует копию, а не живую сцену;
                        // UI продолжает читать и рисовать живые объекты без гонки.
                        Objects = _canvas.Objects.Select(o => o.Clone()).ToList(),
                        Connections = _canvas.Connections.Select(c => c.Clone()).ToList(),
                        Settings = settings,
                        State = _simState,
                        Dt = _simTimer.Interval / 1000.0
                    };
                    SimEngineChannels.Post(req);
                }
            }
            catch (Exception ex) { Log("ОШИБКА симуляции: " + ex.Message); StopSimulation("остановлена по ошибке"); }
        }

        /// <summary>Применение динамики из копий воркера к живой сцене — только UI-поток (ревью v12 п.1).</summary>
        private void SyncDynamicFromCopies(List<SceneObject> copies, List<SceneConnection> connCopies)
        {
            if (copies == null) return;
            var byId = new Dictionary<int, SceneObject>();
            foreach (var o in _canvas.Objects) byId[o.Id] = o;
            foreach (var c in copies)
            {
                if (!byId.TryGetValue(c.Id, out var live)) continue;
                live.LiquidLevel = c.LiquidLevel;
                live.GasPressure = c.GasPressure;
                live.VaporMass = c.VaporMass;
                live.LiquidMass = c.LiquidMass;
                live.VaporComposition = c.VaporComposition != null ? new List<double>(c.VaporComposition) : new List<double>();
                live.LiquidComposition = c.LiquidComposition != null ? new List<double>(c.LiquidComposition) : new List<double>();
                live.PidIntegral = c.PidIntegral;
                live.PidPrevError = c.PidPrevError;
                live.PidPrevPv = c.PidPrevPv;
                live.PidDpvFilt = c.PidDpvFilt; // v53 (B7)
                live.PidOutput = c.PidOutput;
                live.PidIae = c.PidIae;
                // v56 (реестр п.1): колонна — перенос состояния тарелок из копии воркера
                if (c.Kind == ObjectKind.Column)
                {
                    live.ColumnTrayStates = c.ColumnTrayStates != null
                        ? c.ColumnTrayStates.Where(x => x != null).Select(x => new ColumnTrayData
                        {
                            Index = x.Index, PressureBar = x.PressureBar, TemperatureC = x.TemperatureC,
                            LiquidMass = x.LiquidMass, VaporMass = x.VaporMass, LevelFrac = x.LevelFrac,
                            LiquidComposition = x.LiquidComposition != null ? new List<double>(x.LiquidComposition) : new List<double>(),
                            VaporComposition = x.VaporComposition != null ? new List<double>(x.VaporComposition) : new List<double>()
                        }).ToList() : new List<ColumnTrayData>();
                    live.ColumnResidual = c.ColumnResidual;
                    live.ColumnConverged = c.ColumnConverged;
                    live.LiquidLevel = c.LiquidLevel;
                    live.GasPressure = c.GasPressure;
                    live.Temperature = c.Temperature;
                }
            }
            if (connCopies != null)
            {
                var liveConns = new Dictionary<int, SceneConnection>();
                foreach (var cn in _canvas.Connections) liveConns[cn.Id] = cn;
                foreach (var c in connCopies)
                {
                    if (!liveConns.TryGetValue(c.Id, out var live) || c.Branches == null) continue;
                    if (live.Branches == null) { live.Branches = c.Branches; continue; }
                    // Ветви/арматура сопоставляются по индексу: копии сделаны от той же сцены, геометрия совпадает
                    int n = Math.Min(live.Branches.Count, c.Branches.Count);
                    for (int bi = 0; bi < n; bi++)
                    {
                        var lb = live.Branches[bi]; var cb = c.Branches[bi];
                        if (lb?.Fittings == null || cb?.Fittings == null) continue;
                        int m = Math.Min(lb.Fittings.Count, cb.Fittings.Count);
                        for (int fi = 0; fi < m; fi++)
                        {
                            if (lb.Fittings[fi] == null || cb.Fittings[fi] == null) continue;
                            // v26-hotfix: Open из копий НЕ переносим — Open на живой сцене меняют
                            // только оператор (QuickArmatureForm) и ПИД; перенос Open из копии
                            // предыдущего тика стирал правку между тиками (редактирование степени
                            // открытия в симуляции не применялось). ActualOpen переносим: это
                            // позиция привода, посчитанная воркером.
                            lb.Fittings[fi].ActualOpen = cb.Fittings[fi].ActualOpen;
                        }
                    }
                }
            }
        }

        private void UpdateSensorHistories(double dt130)
        {
            if (_canvas.HydraulicResult == null) return;
            foreach (var o in _canvas.Objects.Where(x => x.Kind == ObjectKind.Sensor))
            {
                double rawVal = GetSensorValue(o);

                // 1. Очистка от математического мусора
                if (double.IsNaN(rawVal) || double.IsInfinity(rawVal))
                {
                    if (double.IsNaN(o.RelaxedValue)) o.RelaxedValue = 0;
                    continue;
                }

                // 2. Физические ограничения (Clamp)
                if (o.SensorType == SensorType.Temperature) rawVal = Math.Max(-273.15, Math.Min(2000.0, rawVal));
                if (o.SensorType == SensorType.Pressure) rawVal = Math.Max(0.0, Math.Min(1000.0, rawVal));
                if (o.SensorType == SensorType.Flow) rawVal = Math.Max(0.0, Math.Min(100000.0, rawVal));
                if (o.SensorType == SensorType.Density) rawVal = Math.Max(0.1, Math.Min(3000.0, rawVal));

                // v58.9.130: единый фильтр по времени, tau задаётся на датчике.
                o.RelaxedValue = HydraulicEngine.RelaxSensorValue(
                    o.RelaxedValue, rawVal, dt130, o.SensorTauSeconds);

                o.SensorHistory.Add(o.RelaxedValue);
                if (o.SensorHistory.Count > 200) o.SensorHistory.RemoveAt(0);

                // v25: алармы — оценка по каждой точке; сообщение — по ИЗМЕНЕНИЮ состояния
                // (не на каждом тике — иначе спам в логе).
                int state = SceneObject.EvaluateAlarm(o, o.RelaxedValue);
                if (state != o.AlarmState)
                {
                    if (state < 0)
                        Log($"АВАРИЯ: «{o.Name}» = {o.RelaxedValue:0.###} — НИЖЕ нижней границы {o.AlarmLow:0.###}");
                    else if (state > 0)
                        Log($"АВАРИЯ: «{o.Name}» = {o.RelaxedValue:0.###} — ВЫШЕ верхней границы {o.AlarmHigh:0.###}");
                    else
                        Log($"Авария снята: «{o.Name}» вернулся в норму ({o.RelaxedValue:0.###})");
                    o.AlarmState = state;
                    _canvas.Invalidate();
                }
            }
        }

        private double GetSensorValue(SceneObject o)
        {
            if (o?.SensorHistory == null) return 0;
            // v48 (оформление п.4): датчик «на трубе» — показания по связи (без узлов в сети)
            if (o.SensorOnPipe)
            {
                var pr48 = HydraulicEngine.SensorOnPipeReading(_canvas?.HydraulicResult, o);
                if (!pr48.ok) return 0;
                double qAbs48 = pr48.q * 3600.0;
                switch (o.SensorType)
                {
                    case SensorType.Flow: return qAbs48 < 0.01 ? 0.0 : qAbs48;
                    case SensorType.Pressure: return Math.Max(0.0, Math.Min(1000.0, pr48.p));
                    case SensorType.Temperature: return double.IsNaN(pr48.t) ? 0.0 : Math.Max(-273.15, Math.Min(2000.0, pr48.t));
                    case SensorType.Density:
                        return (pr48.mole != null && !double.IsNaN(pr48.t)) ? Math.Max(0.1, Math.Min(3000.0, HydraulicEngine.CalculateDensity(pr48.mole, pr48.t, Math.Max(0.01, pr48.p)))) : 0.0;
                    case SensorType.PhaseFraction:
                        return (pr48.mole != null && !double.IsNaN(pr48.t)) ? FlashEngine.FlashFor(pr48.mole, Math.Max(0.01, pr48.p), pr48.t).Beta : 0.0;
                    case SensorType.HeatCapacity:
                        if (pr48.mole != null && !double.IsNaN(pr48.t))
                        {
                            var w48 = TemperaturePropagator.MassFromMole(pr48.mole);
                            if (w48 != null)
                            {
                                double cp48 = 0;
                                for (int i = 0; i < w48.Length && i < ComponentLibrary.Items.Count; i++)
                                    if (w48[i] > 0) cp48 += w48[i] * ComponentLibrary.Items[i].HeatCapacityMass(pr48.t);
                                return cp48;
                            }
                        }
                        return 0.0;
                    default: return 0.0;
                }
            }
            var node = _canvas?.HydraulicResult?.Nodes.FirstOrDefault(n => n.ObjId == o.Id && (n.NozzleId > 0 || n.IsVesselPad)); // v2.3-п1.2
            if (node == null) return 0;
            // v37 (ревью 10): у изолированного узла давление валидно (эвристика в SolveCore) —
            // датчик давления не должен показывать ложный ноль; остальным типам нечего показать.
            if (node.Isolated) return o.SensorType == SensorType.Pressure ? node.Pressure : 0;
            // v43 (аудит 2.7): проверка температуры — ТОЛЬКО для типов, где она нужна.
            // Раньше NaN-температура узла обнуляла и давление, и расход (тупиковые ветки).
            bool needsT = o.SensorType == SensorType.Temperature || o.SensorType == SensorType.Density ||
                          o.SensorType == SensorType.PhaseFraction || o.SensorType == SensorType.HeatCapacity;
            if (needsT && double.IsNaN(node.Temperature)) return 0;

            switch (o.SensorType)
            {
                case SensorType.Temperature: return node.Temperature;
                case SensorType.Pressure: return node.Pressure;
                // v43 (аудит 2.7): расход — по связи, подключённой к штуцеру датчика (модуль потока),
                // а не «приток в узел»: при обратном потоке прежний метод показывал 0.
                case SensorType.Flow:
                    {
                        double net = 0;
                        foreach (var e in _canvas.HydraulicResult.Edges)
                        {
                            if (e.ConnId <= 0) continue;
                            if (e.NodeAKey == node.Key) net += e.Q;
                            else if (e.NodeBKey == node.Key) net -= e.Q;
                        }
                        double qAbs = Math.Abs(net) * 3600.0;
                        // Если расход меньше 0.01 м3/ч, считаем его строгим нулем
                        return qAbs < 0.01 ? 0.0 : qAbs;
                    }
                case SensorType.Density: return HydraulicEngine.CalculateDensity(node.MoleFractions, node.Temperature, node.Pressure);
                case SensorType.PhaseFraction:
                    if (node.MoleFractions != null)
                    {
                        var fr = FlashEngine.FlashFor(node.MoleFractions, node.Pressure, node.Temperature);
                        return fr.Beta;
                    }
                    return 0;
                case SensorType.HeatCapacity:
                    if (node.MoleFractions != null)
                    {
                        var w = TemperaturePropagator.MassFromMole(node.MoleFractions);
                        if (w != null)
                        {
                            double cp = 0;
                            for (int i = 0; i < w.Length && i < ComponentLibrary.Items.Count; i++)
                                if (w[i] > 0) cp += w[i] * ComponentLibrary.Items[i].HeatCapacityMass(node.Temperature);
                            return cp;
                        }
                    }
                    return 0;
                default: return 0;
            }
        }

        private void AutosaveNow()
        {
            // Автосохранение читает живую сцену, которую пишет воркер — не снимаем во время симуляции (ревью 3.3)
            if (_simRunning) return;
            try
            {
                System.IO.Directory.CreateDirectory(AppDataDir);
                if (_canvas.Objects.Count == 0)
                {
                    // Пустая сцена: старый autosave вводит в заблуждение при старте — удаляем (ревью п.3.2)
                    try { if (System.IO.File.Exists(AutosavePath)) System.IO.File.Delete(AutosavePath); } catch { /* страховка v55.18: Delete автокопии/метка сборки: сбой не влияет на данные */ }
                    return;
                }
                SaveToFile(AutosavePath, markClean: false);
                Logger.Write("Автосохранение выполнено: " + AutosavePath);
            }
            catch (Exception ex) { Logger.Write("ОШИБКА автосохранения: " + ex.Message); }
        }

        private void OnObjectSelected(object sender, SceneObject o)
        {
            _selectedObject = o; _selectedConn = null;
            if (o != null) Log("Выбран объект: " + o.Name);
            RefreshInspector(); // P4: инспектор показывает выделенное
        }

        // P4 (PSR XLIX): обновить инспектор по текущему выделению (только если панель видима)
        private void RefreshInspector()
        {
            if (_inspector == null || _inspectorHost == null || !_inspectorHost.Visible) return;
            _inspector.Refresh(_selectedObject);
        }

        // ==========================================================
        // w36-D: панель диагностики «сепаратор уводит масштаб».
        // Тумблеры применяются сразу (кнопка «Применить»); каждый факт включения — в log.txt.
        // Тактика: включать ПО ОДНОМУ и повторять установку сепаратора —
        // при каком отключении «улёт/висание» пропадает, тот механизм и виноват.
        // ==========================================================
        private void ShowDiagPanel()
        {
            var f = new Form { Text = "Диагностика (DIAG) — сепаратор и масштаб", Width = 600, Height = 340, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, StartPosition = FormStartPosition.CenterParent };
            var cb1 = new CheckBox { Text = "1) Отключить пульс/glow выделения (рендер-таймер при выборе объекта)", AutoSize = true, Left = 14, Top = 14, Checked = CanvasControl.DiagNoGlow };
            var cb2 = new CheckBox { Text = "2) Не рисовать рамку выделения (DrawSelection)", AutoSize = true, Left = 14, Top = 42, Checked = CanvasControl.DiagNoSelection };
            var cb3 = new CheckBox { Text = "3) Зум колесом без плавной анимации (мгновенно)", AutoSize = true, Left = 14, Top = 70, Checked = CanvasControl.DiagNoZoomAnim };
            var cb4 = new CheckBox { Text = "4) Изменение сцены НЕ инвалидирует расчёт (InvalidateCalc)", AutoSize = true, Left = 14, Top = 98, Checked = CanvasControl.DiagNoRecalc };
            var lb = new Label { Text = "Пошаговый журнал пишется в log.txt рядом с программой:\n• SEP-TRACE — каждый шаг установки сепаратора (вид до/после, координаты, стек);\n• RENDER-TRACE — раз в секунду: кадров/с, масштаб, пан, счётчик ошибок рендера;\n• VIEW / VIEW-ANIM — каждое изменение вида и шаги анимации зума.", AutoSize = true, Left = 14, Top = 134 };
            f.Controls.AddRange(new Control[] { cb1, cb2, cb3, cb4, lb });
            var btnClose = new Button { Text = "Применить", Left = 14, Width = 130, Top = 260, DialogResult = DialogResult.OK };
            btnClose.Click += (s, e) =>
            {
                CanvasControl.DiagNoGlow = cb1.Checked;
                CanvasControl.DiagNoSelection = cb2.Checked;
                CanvasControl.DiagNoZoomAnim = cb3.Checked;
                CanvasControl.DiagNoRecalc = cb4.Checked;
                Logger.Write($"DIAG: тумблеры — пульс/glow={cb1.Checked}, рамка выделения={cb2.Checked}, мгновенный зум={cb3.Checked}, без перерасчёта={cb4.Checked}");
                _canvas.Invalidate();
                f.Close();
            };
            f.Controls.Add(btnClose);
            f.ShowDialog(this);
        }

        // P4 (PSR XLIX): показать/скрыть немодальный док-инспектор (Ctrl+1)
        private void ToggleInspector()
        {
            if (_inspectorHost == null) return;
            _inspectorHost.Visible = !_inspectorHost.Visible;
            if (_inspectorHost.Visible) RefreshInspector();
            Log("Инспектор: " + (_inspectorHost.Visible ? "включён (Ctrl+1)" : "выключен"));
        }

        private void OnConnectionSelected(object sender, SceneConnection c)
        {
            _selectedConn = c;
            if (c != null) _selectedObject = null;
            if (c != null) Log($"Выбрана связь: {c.Name}");
            RefreshInspector(); // P4: связи пока вне инспектора — панель сбрасывается
        }

        private void OnPropertiesRequested(object sender, EventArgs e)
        {
            if (_selectedObject == null) return;
            int id = _selectedObject.Id;
            if (_propForms.TryGetValue(id, out var f) && !f.IsDisposed)
            {
                f.RefreshData();
                f.Activate();
            }
            else
            {
                var form = new ObjectPropertiesForm(_selectedObject, _canvas, () => { if (_simRunning) StopSimulation("остановлена перед автонастройкой ПИД"); }, _hydraulicsData);
                form.FormClosed += (s, ev) => _propForms.Remove(id);
                _propForms[id] = form;
                // Position before showing: assigning Location after Show made the window jump and repaint.
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(this.Location.X + 100 + (_propForms.Count * 20), this.Location.Y + 100 + (_propForms.Count * 20));
                form.Show(this);
            }
        }

        private void OnConnectionPropertiesRequested(object sender, EventArgs e)
        {
            if (_selectedConn == null) return;
            using (var f = new ConnectionPropertiesForm(_selectedConn, _canvas))
                ThemeManager.ShowDialogFade(f, this);
            _canvas.Invalidate();
        }

        private void OnCtrlLinkModeChanged(object sender, EventArgs e)
        {
            bool on = _canvas.LinkModeEnabled || _canvas.LinkActive;
            _linkButton.BackColor = on ? AccentColor : ButtonColor;
        }

        private Label SectionLabel(string text) => new Label { Text = text, ForeColor = SectionColor, Font = new Font("Segoe UI", 7.5f, FontStyle.Bold), AutoSize = false, Height = 26, Width = 270, TextAlign = ContentAlignment.MiddleLeft, Margin = new Padding(0, 10, 0, 0), Tag = "section" }; // v2.3-w11: фирменный стиль секций

        private Button IconSideButton(string iconKey, string tooltip, EventHandler onClick)
        {
            var b = new Button
            {
                Image = SidebarIcons.Get(iconKey, 40), // v2.3-w7: укрупнённая иконка
                Size = new Size(56, 44),
                FlatStyle = FlatStyle.Flat,
                BackColor = ButtonColor,
                ImageAlign = ContentAlignment.MiddleCenter,
                Cursor = Cursors.Hand,
                Margin = new Padding(0, 3, 6, 3)
            };
            b.FlatAppearance.BorderSize = 0; // v2.3-w7: hover-рамка ниже
            b.MouseEnter += (s, e) => { b.FlatAppearance.BorderSize = 1; b.Invalidate(); };
            b.MouseLeave += (s, e) => { b.FlatAppearance.BorderSize = 0; b.Invalidate(); };
            b.FlatAppearance.MouseOverBackColor = Color.FromArgb(58, 70, 90);
            b.FlatAppearance.MouseDownBackColor = Color.FromArgb(70, 84, 106);
            b.Click += onClick;
            _tooltips.SetToolTip(b, tooltip);
            return b;
        }

        private static FlowLayoutPanel IconRow(params Button[] buttons)
        {
            var row = new FlowLayoutPanel { Width = 270, Height = 50, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = new Padding(0) }; // v2.3-w7: под плитки 44+margin
            foreach (var b in buttons) row.Controls.Add(b);
            return row;
        }

        private void ToggleLinkMode()
        {
            bool on = !_canvas.LinkModeEnabled; _canvas.LinkModeEnabled = on; _linkButton.BackColor = on ? AccentColor : ButtonColor; if (on) _canvas.ClearSelection();
            Log(on ? "Режим связи: клик по кубу-штуцеру А, затем по кубу-штуцеру Б. Esc — выход." : "Режим связи выключен");
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            bool editing = ActiveControl is TextBox || ActiveControl is NumericUpDown || ActiveControl is ComboBox || ActiveControl is DataGridView;
            if (!editing)
            {
                // Guard ПЕРВЫЙ (ревью v11-1): до любых обработчиков. В v10 стоял ПОСЛЕ Ctrl+Z —
                // мёртвый код: Undo обходил блокировку и подменял списки под воркером.
                if (_canvas.EditingLocked && (keyData == Keys.Delete || keyData == (Keys.Control | Keys.D) || keyData == (Keys.Control | Keys.Z) || keyData == (Keys.Control | Keys.Y)))
                {
                    Log("Симуляция/расчёт запущены — undo, удаление и дублирование заблокированы. Остановите симуляцию.");
                    return true;
                }
                if (keyData == (Keys.Control | Keys.Z))
                {
                    _canvas.Undo();
                    Log("Отмена последнего действия (Undo)");
                    return true;
                }
                if (keyData == (Keys.Control | Keys.Y))
                {
                    // v26 (запрос технолога, ТС-08): возврат отменённого действия
                    _canvas.Redo();
                    Log("Возврат отменённого действия (Redo)");
                    return true;
                }
                if (keyData == Keys.Delete) { DeleteSelected(); return true; }
                if (keyData == (Keys.Control | Keys.D)) { DuplicateSelected(); return true; }
                if (keyData == Keys.Escape && _canvas.LinkModeEnabled) { _canvas.LinkModeEnabled = false; _linkButton.BackColor = ButtonColor; Log("Режим связи выключен"); return true; }
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void DuplicateSelected()
        {
            if (_canvas.EditingLocked) { Log("Симуляция/расчёт запущены — дублирование заблокировано"); return; }
            if (_selectedObject == null) { Log("Дублирование: сначала выберите объект"); return; }
            // PushUndoState после фактического добавления копии (ревью v14 п.9): снимок без изменений не засоряет стек
            var src = _selectedObject;
            var copy = src.Clone();
            copy.Id = SceneObject.NextId();
            copy.X += 1.5f;
            copy.Y += 1.5f;
            copy.EnsureDefaultNozzles();
            // Перенумерация штуцеров (ревью v17 У1.3): общий код с PasteSelected — Id штуцеров
            // дубликата уникальны во всей сцене, а не повторяют оригинал.
            int maxNozId = _canvas.Objects.Where(o => o?.Nozzles != null).SelectMany(o => o.Nozzles).Where(n => n != null).Select(n => n.Id).DefaultIfEmpty(0).Max();
            // v36 (ревью 5): без «+1» — RenumberNozzleIds присваивает ++next, раньше
            // Id maxNozId+1 пропускался, в сцене оставалась «дыра» в нумерации.
            SceneObject.RenumberNozzleIds(copy, maxNozId);
            copy.Name = SceneObject.NextUniqueName(SceneObject.NextName(src.Kind), _canvas.Objects); copy.Label = (string.IsNullOrEmpty(src.Label) || src.Label == src.Name) ? copy.Name : src.Label; // v39 (ревью 2): единый путь уникальности
            _canvas.PushUndoState();
            _canvas.Objects.Add(copy); _canvas.SelectObject(copy); _canvas.MarkSpawn(copy); // v2.3-w3 Log($"Дублирован объект: {copy.Name} (из {src.Name})");
            SceneObject.SyncAllIdCounters(_canvas.Objects, _canvas.Connections);
            _canvas.NotifySceneChanged();
            MarkDirty();
        }

        private void AddObject(ObjectKind kind)
        {
            if (_canvas.EditingLocked) { Log("Симуляция/расчёт запущены — добавление объектов заблокировано"); return; }
            var center = _canvas.ViewCenterWorld;
            // w35: центр вида обязан быть конечным (±2000 м) — объект не «улетает»
            float cx35 = float.IsFinite(center.X) ? Math.Max(-2000f, Math.Min(2000f, center.X)) : 0f;
            float cy35 = float.IsFinite(center.Y) ? Math.Max(-2000f, Math.Min(2000f, center.Y)) : 0f;
            var o = new SceneObject { Kind = kind, X = cx35 + (float)((_random.NextDouble() - 0.5) * 4), Y = cy35 + (float)((_random.NextDouble() - 0.5) * 4), SizeLevel = 2 };
            o.FillColor = SceneObject.DefaultFill(kind); o.Name = SceneObject.NextName(kind);
            o.Name = SceneObject.NextUniqueName(o.Name, _canvas.Objects); o.Label = o.Name; // v38: единый путь с OnDragDrop
            o.EnsureDefaultNozzles();
            _canvas.PushUndoState();
            _canvas.Objects.Add(o); _canvas.SelectObject(o); _canvas.MarkSpawn(o); // v2.3-w3
            Log($"Добавлен объект: {o.Name}" + (o.Nozzles.Count > 0 ? $" (штуцеров: {o.Nozzles.Count})" : ""));
            SessionLog.Action("Добавлен объект: " + o.Kind + " «" + o.Name + "»"); // v42
            _canvas.NotifySceneChanged();
            MarkDirty();
        }

        // === v2.3-w8: статусбар — методы ======================================================
        private void ApplyStatusChip(string text, Color bg, Color fg)
        {
            if (_statusChip == null) return;
            _statusChip.Text = text;
            _statusChip.BackColor = bg;
            _statusChip.ForeColor = fg;
            _statusStrip.Invalidate();
        }

        private void SetStatusReady()
        {
            ApplyStatusChip("ГОТОВ", Color.FromArgb(60, 66, 80), Color.FromArgb(220, 226, 235));
            UpdateStatusExtras(null); // SP0-TAIL-9 (TASK_9): S1 «готов» + пересчёт тревог
        }

        private void UpdateStatusCounts()
        {
            if (_statusCounts == null) return;
            _statusCounts.Text = "Объекты: " + _canvas.Objects.Count + " • Связи: " + _canvas.Connections.Count;
        }

        // SP0-TAIL-5 (TASK_9): кэш-снимок новых сегментов (S1+S2)
        private struct StatusExtrasSnapshot : IEquatable<StatusExtrasSnapshot>
        {
            public string Solver; public string Resid; public int Alarms;
            public bool Equals(StatusExtrasSnapshot o) => Solver == o.Solver && Resid == o.Resid && Alarms == o.Alarms;
            public override bool Equals(object obj) => obj is StatusExtrasSnapshot o && Equals(o);
            public override int GetHashCode() => (Solver?.GetHashCode() ?? 0) ^ (Resid?.GetHashCode() ?? 0) ^ Alarms;
        }
        private StatusExtrasSnapshot? _lastExtras;

        // SP0-TAIL-5 (TASK_9): обновление S1 «Решатель» и S2 «Тревоги».
        // Вызывается из реальных точек изменения статуса (см. SP0-TAIL-6…12).
        private void UpdateStatusExtras(HydraulicResult res, bool fault = false)
        {
            if (_statusSolver == null || _statusAlarms == null) return;
            string state; Color col;
            if (fault || (res != null && res.Errors.Count > 0)) { state = "ошибка"; col = ThemeMenuPalette.StatusError; }
            else if (res != null && res.Converged) { state = "сошёлся"; col = ThemeMenuPalette.StatusOk; }
            else if (res != null) { state = "не сошёлся"; col = ThemeMenuPalette.StatusWarn; }
            else if (_simRunning || _hydRunning) { state = "считает"; col = ThemeMenuPalette.StatusNeutral; }
            else { state = "готов"; col = ThemeMenuPalette.StatusNeutral; }
            string resid = res != null ? res.ScaledResidual.ToString("0.###E+00", System.Globalization.CultureInfo.InvariantCulture) : "";
            int alarms = 0;
            foreach (var o in _canvas.Objects) if (o.AlarmState != 0 || o.TerminalReverseAlarm) alarms++;
            var snap = new StatusExtrasSnapshot { Solver = state, Resid = resid, Alarms = alarms };
            if (_lastExtras.HasValue && _lastExtras.Value.Equals(snap)) return;
            _lastExtras = snap;
            _statusSolver.Text = "Решатель: " + state;
            _statusSolver.ForeColor = col;
            _statusSolver.ToolTipText = resid.Length > 0 ? "resid = " + resid : "";
            _statusAlarms.Text = "Тревоги: " + alarms.ToString(System.Globalization.CultureInfo.InvariantCulture);
            _statusAlarms.ForeColor = alarms == 0 ? ThemeMenuPalette.StatusOk : (alarms < 5 ? ThemeMenuPalette.StatusWarn : ThemeMenuPalette.StatusError);
            _statusStrip.Invalidate();
        }

        private void DeleteSelected()
        {
            if (_canvas.EditingLocked) { Log("Симуляция/расчёт запущены — удаление заблокировано"); return; }
            if (_selectedConn != null) { _canvas.PushUndoState(); string nm = _selectedConn.Name; _canvas.Connections.Remove(_selectedConn); _selectedConn = null; _canvas.SelectedConnection = null; _canvas.Invalidate(); Log("Связь удалена: " + nm); SessionLog.Action("Удалена связь: " + nm); _canvas.NotifySceneChanged(); MarkDirty(); return; }
            if (_selectedObject == null) return;
            _canvas.PushUndoState();
            var targets = _canvas.SelectedObjects.Where(o => o != null).Distinct().ToList();
            if (targets.Count == 0) targets = new List<SceneObject> { _selectedObject };
            int removed = 0, delCount = 0;
            foreach (var sel in targets)
            {
                removed += _canvas.Connections.RemoveAll(c => c.FromId == sel.Id || c.ToId == sel.Id);
                _canvas.Objects.Remove(sel);
                if (_propForms.TryGetValue(sel.Id, out var f) && !f.IsDisposed) f.Close();
                _propForms.Remove(sel.Id);
                delCount++;
            }
            _selectedObject = null; _canvas.ClearSelection();
            Log($"Удалено объектов: {delCount} (связей снято: {removed})");
            SessionLog.Action($"Удалено объектов: {delCount} (связей снято: {removed})"); // v42
            _canvas.NotifySceneChanged();
            MarkDirty();
        }

        private void PickFieldColor()
        {
            using (var dlg = new ColorDialog { FullOpen = true, Color = _canvas.BackgroundColor })
            { if (ThemeManager.ShowDialogFade(dlg, this) == DialogResult.OK) { _canvas.BackgroundColor = dlg.Color; _canvas.GradientBackground = true; _canvas.Invalidate(); Log("Цвет поля изменён"); MarkDirty(); } }
        }

        private void ShowHydraulicsSettings()
        {
            using (var f = new HydraulicsSettingsForm(_hydraulicsData))
            {
                if (ThemeManager.ShowDialogFade(f, this) == DialogResult.OK)
                {
                    Log("Настройки гидравлического расчёта: итераций " + _hydraulicsData.MaxNewtonIterations + ", допуск " + _hydraulicsData.ConvergenceTolerance + ", PR EOS: " + (_hydraulicsData.UsePR ? "вкл" : "выкл") + ", ёмкостная динамика: " + (_hydraulicsData.DynamicCapacity ? "вкл" : "выкл"));
                    // v49 (лог 11.11: «ёмкость работает как труба» при «ёмкости=выкл»): явная подсказка
                    if (!_hydraulicsData.DynamicCapacity && _canvas.Objects.Any(o => o.Kind == ObjectKind.Tank || o.Kind == ObjectKind.Separator || o.Kind == ObjectKind.Reactor))
                        Log("ВНИМАНИЕ: ёмкостная динамика ВЫКЛ — уровень и давление газа ёмкостей накапливаться не будут. Включите «Ёмкостная динамика» в настройках гидравлического расчёта.");
                    // v50 (этап 2): реакторы без реакций — конверсии не будет (диагностика п.4 технолога)
                    foreach (var rf50 in _canvas.Objects.Where(o => o.Kind == ObjectKind.Reactor))
                        if (rf50.Reactions == null || rf50.Reactions.Count == 0)
                            Log($"Реактор «{rf50.Name}»: реакции не заданы — конверсии не будет (настройте в меню реактора).");
                    PropertyCache.Clear();
                    InvalidateCalc();
                }
            }
        }

        private bool _hydRunning;
        private bool _isClosing;
        private int _saturationLogCounter;
        private readonly System.Diagnostics.Stopwatch _uiThrottle = System.Diagnostics.Stopwatch.StartNew();
        
        private void RunHydraulics(bool quiet = false)
        {
            if (_hydRunning) { Log("ГИДРАВЛИКА: расчёт уже выполняется — запрос отклонён"); return; }
            // Гидравлика при работающей симуляции — источник гонок: воркер тиков и Task.Run расчёта
            // одновременно читают сцену (ревью v11-4). Отказ с сообщением.
            if (_simRunning)
            {
                Log("ГИДРАВЛИКА: заблокирована — сначала остановите симуляцию");
                if (!quiet) Toast.Show(this, "Симуляция запущена. Остановите её перед запуском гидравлического расчёта.");
                return;
            }
            if (_canvas.Objects.Count == 0) { if (!quiet) Toast.Show(this, "Схема пуста — сначала добавьте объекты."); return; }
            var errors = ValidateProjectForCalc();
            if (errors.Count > 0) { Log("ГИДРАВЛИКА: ошибки валидации: " + string.Join("; ", errors)); if (!quiet) MessageBox.Show(this, "Расчёт заблокирован:\n• " + string.Join("\n• ", errors), AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }

            // Тот же фильтр параметров, что и при старте симуляции (ревью п.2.19)
            var invalidObjs = _canvas.Objects.Where(o => _canvas.Connections.Any(c => c.FromId == o.Id || c.ToId == o.Id) && !o.IsValidForCalc()).ToList();
            if (invalidObjs.Count > 0)
            {
                Log("ГИДРАВЛИКА: не все параметры заданы: " + string.Join("; ", invalidObjs.Select(o => o.Name)));
                if (!quiet) MessageBox.Show(this, "Расчёт заблокирован. Не все параметры заданы для подключенных объектов:\n" + string.Join("\n", invalidObjs.Select(o => "• " + o.Name)), AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var settings = new HydraulicSettings
                {
                    // v22 (O3): единый профиль сходимости — бюджет итераций ручного расчёта не меньше,
                    // чем у стартового расчёта симуляции (500). Настройка пользователя учитывается сверху;
                    // релаксация не тронута (пользовательская 1.0) — установившееся решение не зависит от неё.
                    MaxIterations = Math.Max(500, _hydraulicsData.MaxNewtonIterations),
                    Tolerance = _hydraulicsData.ConvergenceTolerance,
                    AmbientTemperature = _hydraulicsData.AmbientTemperature,
                    UseLocalResistance = _hydraulicsData.UseLocalResistance,
                    UsePR = _hydraulicsData.UsePR, // v70 (п.27): флаг — в снапшоте настроек тика
                    DynamicCapacity = _hydraulicsData.DynamicCapacity,
                    ReffMax = SimTickProfile.EffectiveReffMax(_hydraulicsData.ReffMax) // v29: миграция старого 1e6
                };
            FlashEngine.PreferPR = _hydraulicsData.UsePR;
            
            var objects = _canvas.Objects.Select(o => o.Clone()).ToList();
            var connections = _canvas.Connections.Select(c => c.Clone()).ToList();

            _hydRunning = true; _canvas.EditingLocked = true; Cursor = Cursors.WaitCursor; Log("Гидравлический расчёт запущен…"); ApplyStatusChip("РАСЧЁТ…", Color.FromArgb(86, 156, 255), Color.White); // v2.3-w8
            UpdateStatusExtras(null); // SP0-TAIL-10 (TASK_9): S1 «считает» (_hydRunning=true)
            System.Threading.Tasks.Task.Run(() => HydraulicEngine.Calculate(objects, connections, settings)).ContinueWith(t =>
            {
                // v32 (замечание п.3): курсор «загрузки» ставится только на время расчёта — сбрасываем ВСЕГДА,
                // иначе он залипает на панели аппаратов и других контролах после завершения.
                Cursor = Cursors.Default;
                if (_isClosing) { _hydRunning = false; return; }
                _hydRunning = false; _canvas.EditingLocked = _simRunning;
                if (t.IsFaulted) { var ex = t.Exception?.GetBaseException() ?? new Exception("неизвестная ошибка"); Log("ОШИБКА гидравлики: " + ex.Message); ApplyStatusChip("ОШИБКА", Color.FromArgb(255, 178, 44, 36), Color.White); UpdateStatusExtras(null, true); if (!quiet) MessageBox.Show(this, "Ошибка гидравлического расчёта:\n" + ex.Message, AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Error); return; }

                // v58.3.2 (В3-б): t.Result → await-цепочке здесь НЕ место (ContinueWith-паттерн v32,
                // планировщик UI уже задан TaskScheduler.FromCurrentSynchronizationContext ниже):
                // .Result после проверенного IsFaulted безопасен (задача завершена успешно),
                // deadlock исключён. Оставлено осознанно — замена на async/await в этом блоке
                // потребует каскадной переделки всех ContinueWith-обработчиков MainForm.
                var result = t.Result; _canvas.HydraulicResult = result; ActivityTracker.Track(ActivityTracker.CatCalc); // w19
                SessionLog.HydraulicsResult(result); // v42: статический результат ручного расчёта
                // Динамика ёмкостей из стационарного расчёта переносится в живую сцену (ревью v15 У1.6):
                // иначе первый тик стартует с уровнями/составами прошлой сессии, а не из стационара.
                SyncDynamicFromCopies(objects, connections);
                UpdateResultsPanel(result, -1);

                // Инициализируем датчики мгновенными значениями при статическом расчете
                foreach (var o in _canvas.Objects.Where(x => x.Kind == ObjectKind.Sensor))
                    o.RelaxedValue = GetSensorValue(o);

                FlashResults.Clear(); _canvas.Invalidate();
                foreach (var f in _propForms.Values.ToList()) if (!f.IsDisposed) f.RefreshData();
                
                LogDedup(result.Errors.Select(x => "ГИДРАВЛИКА ОШИБКА: " + TranslateHydraulicMessage(x)));
                LogDedup(result.Warnings.Select(x => "ГИДРАВЛИКА: " + TranslateHydraulicMessage(x)));
                LogDedupEnd();
                
                Log(result.Converged ? $"Гидравлический расчёт сошёлся за {result.Iterations} итераций" : "ГИДРАВЛИКА: расчёт не сошёлся");
                var chipHyd = ThemeManager.StatusChip(result.Errors.Count > 0, result.Converged, false); // v2.3-w8
                ApplyStatusChip(chipHyd.Text, chipHyd.Bg, chipHyd.Fg);
                UpdateStatusExtras(result); // SP0-TAIL-7 (TASK_9): S1/S2 из результата стационара

                if (!quiet)
                {
                    string errInfo = result.Errors.Count > 0 
                        ? "\n\nОШИБКИ:\n• " + string.Join("\n• ", result.Errors.Take(3).Select(TranslateHydraulicMessage)) 
                        : (!result.Converged && result.Warnings.Count > 0 ? "\n\nПРИЧИНЫ:\n• " + string.Join("\n• ", result.Warnings.Take(3).Select(TranslateHydraulicMessage)) : "");
                    
                    MessageBox.Show(this, result.Converged ? $"Расчёт сошёлся за {result.Iterations} итераций.\nМаксимальный дисбаланс: {result.MaxImbalance:0.######} м³/ч" : "Расчёт не сошёлся. Подробности в логе." + errInfo, AppTitle, MessageBoxButtons.OK, result.Converged ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
                }
            }, System.Threading.Tasks.TaskScheduler.FromCurrentSynchronizationContext());
        }

        private List<string> ValidateProjectForCalc()
        {
            var errors = new List<string>();
            var dupObjs = _canvas.Objects.GroupBy(o => o.Id).Where(g => g.Count() > 1).ToList();
            foreach (var g in dupObjs) errors.Add($"Дубликат Id объекта {g.Key}.");
            var ids = _canvas.Objects.Select(o => o.Id).ToHashSet();
            // v49 (разбор п.1): «отвязанный» конец (объект убран «Отвязать от трубопроводов»,
            // заморозка задана) — НЕ ошибка: связь ждёт посадки на новый объект.
            foreach (var c in _canvas.Connections)
            {
                if (!ids.Contains(c.FromId) && !(c.FrozenFromX != 0 && c.FrozenFromY != 0)) errors.Add($"Связь «{c.Name}» ссылается на несуществующий объект А.");
                if (!ids.Contains(c.ToId) && !(c.FrozenToX != 0 && c.FrozenToY != 0)) errors.Add($"Связь «{c.Name}» ссылается на несуществующий объект Б.");
            }

            foreach (var o in _canvas.Objects)
            {
                if (o.Nozzles == null) continue;
                foreach (var nz in o.Nozzles)
                {
                    if (nz.MaxConnections == int.MaxValue) continue;
                    int cnt = _canvas.Connections.Count(c => (c.FromId == o.Id && c.FromNozzleId == nz.Id) || (c.ToId == o.Id && c.ToNozzleId == nz.Id));
                    if (cnt > nz.MaxConnections) errors.Add($"Штуцер «{nz.Name}» объекта «{o.Name}»: превышен лимит связей ({cnt} > {nz.MaxConnections}).");
                }
            }

            foreach (var c in _canvas.Connections) { var f = _canvas.Objects.FirstOrDefault(o => o.Id == c.FromId); var t = _canvas.Objects.FirstOrDefault(o => o.Id == c.ToId); if (f != null && t != null && f.Kind == ObjectKind.TerminalPoint && t.Kind == ObjectKind.TerminalPoint) errors.Add($"Связь «{c.Name}» соединяет две крайние точки."); }

            foreach (var ctrl in _canvas.Objects.Where(o => o.Kind == ObjectKind.Controller))
            {
                if (ctrl.PidTargetConnId > 0 && !_canvas.Connections.Any(c => c.Id == ctrl.PidTargetConnId))
                    errors.Add($"Регулятор «{ctrl.Name}»: целевая труба не найдена (Id={ctrl.PidTargetConnId}).");
                if (ctrl.PidSensorObjId > 0 && !_canvas.Objects.Any(o => o.Id == ctrl.PidSensorObjId && o.Kind == ObjectKind.Sensor))
                    errors.Add($"Регулятор «{ctrl.Name}»: датчик не найден (Id={ctrl.PidSensorObjId}).");
            }

            // Каждая связь должна разрешаться в существующий штуцер (ревью п.2.18):
            // иначе BuildNetwork молча пропустит связь, а пользователь будет считать её рассчитанной.
            foreach (var c in _canvas.Connections)
            {
                var f = _canvas.Objects.FirstOrDefault(o => o.Id == c.FromId);
                var t = _canvas.Objects.FirstOrDefault(o => o.Id == c.ToId);
                if (f == null || t == null) continue; 
                bool fromOk = (c.FromNozzleId > 0) ? f.Nozzles.Any(n => n.Id == c.FromNozzleId)
                    : (!string.IsNullOrEmpty(c.FromPort) && f.FindNozzleByName(c.FromPort) != null);
                bool toOk = (c.ToNozzleId > 0) ? t.Nozzles.Any(n => n.Id == c.ToNozzleId)
                    : (!string.IsNullOrEmpty(c.ToPort) && t.FindNozzleByName(c.ToPort) != null);
                if (!fromOk) errors.Add($"Связь «{c.Name}»: штуцер-источник не найден у объекта «{f.Name}» (порт «{c.FromPort}», id={c.FromNozzleId}).");
                if (!toOk) errors.Add($"Связь «{c.Name}»: штуцер-приёмник не найден у объекта «{t.Name}» (порт «{c.ToPort}», id={c.ToNozzleId}).");
            }

            return errors;
        }

        private void ClearHydraulics()
        {
            if (_canvas.HydraulicResult == null && FlashResults.Count == 0) return;
            _canvas.HydraulicResult = null; FlashResults.Clear();
            _lastSensorTime130 = double.NaN; // v58.9.130: результаты сброшены — шаг не накоплен

            foreach (var o in _canvas.Objects.Where(x => x.Kind == ObjectKind.Sensor))
            {
                o.RelaxedValue = double.NaN;
                o.SensorHistory.Clear();
            }

            _canvas.Invalidate(); Log("Результаты расчёта сброшены");
        }

        // === v25: экспорт результатов в CSV (Excel) =================================
        private static readonly System.Globalization.CultureInfo RuCulture = System.Globalization.CultureInfo.GetCultureInfo("ru-RU");
        private static string CsvNum(double v) => double.IsNaN(v) ? "" : v.ToString("0.####", RuCulture);

        private static void WriteCsvFile(string path, string title, string[] header, IEnumerable<string[]> rows)
        {
            var sb = new StringBuilder();
            sb.AppendLine("# BUDcad 2.2 — " + title);
            sb.AppendLine("# создано: " + DateTime.Now.ToString("dd.MM.yyyy HH:mm:ss"));
            sb.AppendLine(string.Join(";", header));
            foreach (var r in rows)
                sb.AppendLine(string.Join(";", r.Select(v => (v ?? "").Replace(';', ',').Replace('\n', ' ').Replace('\r', ' '))));
            // UTF-8 BOM: Excel без выбора кодировки открывает кириллицу корректно
            File.WriteAllText(path, "\ufeff" + sb.ToString(), new UTF8Encoding(false));
        }

        private void ExportResultsCsv()
        {
            var res = _canvas.HydraulicResult;
            if (res == null)
            {
                Toast.Show(this, "Нет результатов расчёта.\nВыполните «Расчёт → Гидравлика» или запустите симуляцию.");
                return;
            }
            using (var dlg = new SaveFileDialog { Filter = "CSV (Excel) (*.csv)|*.csv", FileName = "BUDcad_результаты.csv" })
            {
                if (ThemeManager.ShowDialogFade(dlg, this) != DialogResult.OK) return;
                string basePath = Path.ChangeExtension(dlg.FileName, null);
                try
                {
                    var byId = _canvas.Objects.Where(o => o != null).GroupBy(o => o.Id).ToDictionary(k => k.Key, k => k.First()); // R40-3 (A6)
                    WriteCsvFile(basePath + "_узлы.csv", "Узлы сети",
                        new[] { "Объект", "Штуцер", "Роль", "Тип узла", "Давление, бар", "Температура, °C", "Изолирован" },
                        res.Nodes.Select(nd =>
                        {
                            byId.TryGetValue(nd.ObjId, out var obj);
                            string objName = obj?.Name ?? ("#" + nd.ObjId);
                            string nzName = obj?.FindNozzle(nd.NozzleId)?.Name ?? nd.NozzleId.ToString();
                            return new[]
                            {
                                objName, nzName, nd.Role.ToString(),
                                nd.IsBoundary ? "граница" : "внутренний",
                                CsvNum(nd.Pressure),
                                double.IsNaN(nd.Temperature) ? "" : CsvNum(nd.Temperature),
                                nd.Isolated ? "да" : "нет"
                            };
                        }));

                    WriteCsvFile(basePath + "_связи.csv", "Связи (расходы)",
                        new[] { "Связь", "От", "До", "Расход Q, м³/ч", "ΔP, бар", "T вх, °C", "T вых, °C", "Режим", "Тип" },
                        res.Edges.Select(e => new[]
                        {
                            e.ConnName,
                            e.NodeAKey ?? "", e.NodeBKey ?? "",
                            CsvNum(Math.Abs(e.Q) * 3600.0),
                            CsvNum(e.Dp),
                            double.IsNaN(e.TIn) ? "" : CsvNum(e.TIn),
                            double.IsNaN(e.TOut) ? "" : CsvNum(e.TOut),
                            e.Mode ?? "",
                            e.IsPump ? "насос" : (e.IsClosed ? "закрыто" : "труба")
                        }));

                    var sensors = _canvas.Objects.Where(o => o.Kind == ObjectKind.Sensor && o.SensorHistory.Count > 0).ToList();
                    if (sensors.Count > 0)
                    {
                        int len = sensors.Max(s => s.SensorHistory.Count);
                        var header = new List<string> { "Тик" };
                        header.AddRange(sensors.Select(s => s.Name));
                        var rows = new List<string[]>();
                        for (int i = 0; i < len; i++)
                        {
                            var row = new List<string> { i.ToString(RuCulture) };
                            foreach (var s in sensors)
                                row.Add(i < s.SensorHistory.Count ? CsvNum(s.SensorHistory[i]) : "");
                            rows.Add(row.ToArray());
                        }
                        WriteCsvFile(basePath + "_датчики.csv", "История датчиков", header.ToArray(), rows);
                    }
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "Не удалось сохранить CSV:\n" + ex.Message, AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    Log("Ошибка экспорта CSV: " + ex.Message);
                    return;
                }
                Log("Экспорт CSV завершён: " + basePath + "_*.csv");
                ActivityTracker.Track(ActivityTracker.CatSave); // w19
            }
        }

        private void GenerateReport()
        {
            if (_canvas.Objects.Count == 0)
            {
                Toast.Show(this, "Схема пуста — сначала добавьте объекты.");
                return;
            }

            bool chartsAvailable = _canvas.Objects.Any(o => o.Kind == ObjectKind.Sensor && o.SensorHistory != null && o.SensorHistory.Count > 1);

            ReportOptions options;
            using (var optForm = new ReportOptionsForm(chartsAvailable))
            {
                if (ThemeManager.ShowDialogFade(optForm, this) != DialogResult.OK) return;
                options = optForm.Options;
            }

            using (var dlg = new SaveFileDialog { Filter = "Отчет Word (*.docx)|*.docx", FileName = "report.docx" })
            {
                if (ThemeManager.ShowDialogFade(dlg, this) != DialogResult.OK) return;
                try
                {
                    using (var bmp = _canvas.RenderToBitmap())
                    {
                        options.ProjectName = _projectName49; // 14/15 (сводка)
                        options.AppVersion = AppVersion;
                        ReportBuilder.WriteDocx(dlg.FileName, bmp, _canvas.Objects, _canvas.Connections,
                            _canvas.HydraulicResult, FlashResults, options);
                    }
                    Log("Отчет сохранен: " + dlg.FileName);
                    Toast.Show(this, "Отчет сохранен:\n" + dlg.FileName);
                }
                catch (Exception ex)
                {
                    Log("ОШИБКА отчета: " + ex.Message);
                    MessageBox.Show(this, "Не удалось сформировать отчет:\n" + ex.Message, AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private void SaveProject()
        {
            using (var dlg = new SaveFileDialog { Filter = "Проект схемы (*.json)|*.json", FileName = "scheme.json" })
            {
                if (ThemeManager.ShowDialogFade(dlg, this) != DialogResult.OK) return;
                SaveToFile(dlg.FileName); ActivityTracker.Track(ActivityTracker.CatSave); // w19
            }
        }

        private void SaveToFile(string path, bool markClean = true)
        {
            try
            {
                var pd101 = BuildProjectData();
                pd101.Version = 55; // v55.15 (реестр п.101): версия проекта синхронизируется со сборкой (точка будущих миграций)
                ProjectSerializer.Save(path, pd101);
                UpdateTitle49(System.IO.Path.GetFileNameWithoutExtension(path)); // v49 (оформление п.7)
                Log("Проект сохранён: " + path);
                SessionLog.Action("Сохранён проект: " + path); // v42: журнал сеанса
                if (markClean)
                {
                    MarkClean();
                    // Ручное сохранение: старая авто-копия больше не нужна (ревью п.3.2)
                    try { if (path != AutosavePath && System.IO.File.Exists(AutosavePath)) System.IO.File.Delete(AutosavePath); } catch { /* страховка v55.18: Delete автокопии/метка сборки: сбой не влияет на данные */ }
                }
            }
            catch (Exception ex) { Log("ОШИБКА сохранения: " + ex.Message); if (path != AutosavePath) MessageBox.Show(this, "Не удалось сохранить проект:\n" + ex.Message, AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Error); }
        }

        private ProjectData BuildProjectData()
        {
            var data = new ProjectData
            {
                Background = ProjectSerializer.ToHex(_canvas.BackgroundColor),
                GradientBackground = _canvas.GradientBackground,
                
                ViewPanX = _canvas.Pan.X,
                ViewPanY = _canvas.Pan.Y,
                ViewYaw = _canvas.Yaw,
                ViewScale = _canvas.Scale,

                Objects = _canvas.Objects.Select(o => new ObjectData
                {
                    Id = o.Id,
                    Kind = (int)o.Kind,
                    Name = o.Name,
                    X = o.X,
                    Y = o.Y,
                    SizeLevel = o.SizeLevel,
                    Elevation = o.Elevation,
                    HeightOverride = o.HeightOverride,
                    RotationAngle = o.RotationAngle,
                    Pressure = o.Pressure,
                    Temperature = o.Temperature,
                    Composition = new List<double>(o.Composition),
                    Fill = ProjectSerializer.ToHex(o.FillColor),
                    Outline = ProjectSerializer.ToHex(o.OutlineColor),
                    Label = o.Label ?? "",
                    // v2.3.66 (ПАКЕТ 74-И, Блок 1 / Q4): hidden label sections persist with the object
                    HiddenLabelParts = o.HiddenLabelParts != null ? new List<string>(o.HiddenLabelParts) : new List<string>(),
                    LocalResistance = o.LocalResistance,
                    // v58.9.127 (ПРАВКА 90, Блок 6): любое сохранение фиксирует значение как заданное
                    // (сцена, мигрированная при загрузке, первым сохранением закрепляет 10.0 — верно).
                    HeatLossCoeff = o.HeatLossCoeff,
                    HeatLossCoeffSet = true,
                    HxKF = o.HxKF,
                    HxTubeVolume = o.HxTubeVolume, HxShellVolume = o.HxShellVolume, HxTubeSideIsHot = o.HxTubeSideIsHot, // ПРАВКА 90 (П6б)
                    HxCounterFlowOverride = o.HxCounterFlowOverride, // v58.9.64 (Дима П6г): схема ТО сохраняется в проект
                    HxHotTemperature = double.IsNaN(o.HxHotTemperature) ? (double?)null : o.HxHotTemperature,
                    CompBasis = (o.CompBasis == CompositionBasis.MolePercent) ? "mole" : "mass",
                    NozzleOutFrac = o.NozzleOutFrac,
                    NozzleInFrac = o.NozzleInFrac,
                    PumpMaxFlow = o.PumpMaxFlow,
                    PumpOutletPressureBar = o.PumpOutletPressureBar, // v26
                    PumpMaxDp = o.PumpMaxDp,
                    PumpRunning = o.PumpRunning,            // v34
                    PumpDutyPercent = o.PumpDutyPercent, ThreePhase = o.ThreePhase, WaterComposition = o.WaterComposition != null ? new List<double>(o.WaterComposition) : new List<double>(), EjectorSuctionDpBar = o.EjectorSuctionDpBar, EjectorEntrainmentRatio = o.EjectorEntrainmentRatio, EjectorJetNozzleD = o.EjectorJetNozzleD, EjectorRunning = o.EjectorRunning, EjectorMaxBackpressureBar = o.EjectorMaxBackpressureBar, EjectorForbidLiquid = o.EjectorForbidLiquid, EjectorThroatAreaM2 = o.EjectorThroatAreaM2, EjectorNozzleEff = o.EjectorNozzleEff, EjectorDiffuserEff = o.EjectorDiffuserEff, EjectorMaxEntrainmentRatio = o.EjectorMaxEntrainmentRatio, PumpDutyCurve = o.PumpDutyCurve, // v51/v52/v55.14/v55.17 (п.110) + ПРАВКА 90 (П8в)
                    PumpCavPressureBar = o.PumpCavPressureBar, // v34
                    PumpMinHeadPct = o.PumpMinHeadPct,        // v35
                    PumpNpshtEnabled = o.PumpNpshtEnabled, PumpNpshtBaseM = o.PumpNpshtBaseM, PumpNpshtCurveK = o.PumpNpshtCurveK, // v55.7 (п.23)
                    UsePowerMode = o.UsePowerMode,          // v34
                    PowerKw = o.PowerKw,                    // v34
                    LoadPercent = o.LoadPercent,            // v34
                    VesselShape = (int)o.VesselShape,
                    HeadShape = (int)o.HeadShape,
                    VesselDiameter = o.VesselDiameter,
                    VesselLength = o.VesselLength,
                    DeltaT = o.DeltaT,
                    LiquidLevel = o.LiquidLevel,
                    WaterLevel = o.WaterLevel,
                    HcLevel = o.HcLevel,
                    GasPressure = double.IsNaN(o.GasPressure) ? (double?)null : o.GasPressure,
                    RelaxedValue = double.IsNaN(o.RelaxedValue) ? (double?)null : o.RelaxedValue,
                SensorTauSeconds = o.SensorTauSeconds,
                    SensorType = (int)o.SensorType,
                    SensorHistory = new List<double>(o.SensorHistory),
                    // v25: алармы (NaN → null — граница отключена)
                    AlarmLow = double.IsNaN(o.AlarmLow) ? (double?)null : o.AlarmLow,
                    AlarmHigh = double.IsNaN(o.AlarmHigh) ? (double?)null : o.AlarmHigh,
                    // v48: датчик-на-трубе
                    SensorOnPipe = o.SensorOnPipe,
                    SensorPipeConnId = o.SensorPipeConnId,
                    SensorPipeT = o.SensorPipeT,
                    PidMode = (int)o.PidMode,
                    PidKp = o.PidKp,
                    PidTi = o.PidTi,
                    PidTd = o.PidTd,
                    PidSetpoint = o.PidSetpoint,
                    PidOutput = o.PidOutput,
                    PidIntegral = o.PidIntegral,
                    PidPrevError = o.PidPrevError,
                    PidTargetConnId = o.PidTargetConnId,
                    PidTargetFittingIndex = o.PidTargetFittingIndex,
                    PidSensorObjId = o.PidSensorObjId,
                    PidIae = o.PidIae,
                    PidObserveOnly = o.PidObserveOnly,
                    VaporComposition = new List<double>(o.VaporComposition),
                    LiquidComposition = new List<double>(o.LiquidComposition),
                    VaporMass = o.VaporMass,
                    LiquidMass = o.LiquidMass,
                    ReactorModel = string.IsNullOrEmpty(o.ReactorModel) ? "CSTR" : o.ReactorModel,
                    ReactorSteps = o.ReactorSteps > 0 ? o.ReactorSteps : 10,
                    Reactions = o.Reactions?.Select(r => new ReactionData { FromIndex = r.FromIndex, ToIndex = r.ToIndex, Equation = r.Equation, XMax = r.XMax, NuFrom = r.NuFrom, NuTo = r.NuTo, ArrA = r.ArrA, Ea = r.Ea, Order = r.Order, DHr = r.DHr, RatePerHour = r.RatePerHour }).ToList(),
                    // v56 (реестр п.1): колонна-абсорбер — тарелки и подключения
                    ColumnTrays = o.ColumnTrays, ColumnHeightM = o.ColumnHeightM, ColumnDiameterM = o.ColumnDiameterM,
                    ColumnRelaxFactor = o.ColumnRelaxFactor, ColumnTickBudget = o.ColumnTickBudget, ColumnType = o.ColumnType ?? "Absorber",
                    ColumnTrayDpBar = o.ColumnTrayDpBar, ColumnConverged = o.ColumnConverged, ColumnResidual = o.ColumnResidual,
                    ColumnTrayStates = o.ColumnTrayStates?.Select(x => new ColumnTrayData
                    {
                        Index = x.Index, PressureBar = x.PressureBar, TemperatureC = x.TemperatureC,
                        LiquidMass = x.LiquidMass, VaporMass = x.VaporMass, LevelFrac = x.LevelFrac,
                        LiquidComposition = x.LiquidComposition != null ? new List<double>(x.LiquidComposition) : new List<double>(),
                        VaporComposition = x.VaporComposition != null ? new List<double>(x.VaporComposition) : new List<double>()
                    }).ToList(),
                    ColumnFlows = o.ColumnFlows?.Select(x => new ColumnFlowSpec { Role = x.Role, StageIndex = x.StageIndex, NozzleId = x.NozzleId, Name = x.Name }).ToList(),
                    // v57/58 (реестр п.120): расчётный терминал
                    TerminalMethodName = o.TerminalMethodName ?? "",
                    TerminalMethodHash = o.TerminalMethodHash ?? "",
                    TerminalMethodStatus = o.TerminalMethodStatus ?? "метод не загружен",
                    TerminalLabel = o.TerminalLabel ?? "",
                    TerminalColorHex = o.TerminalColorHex ?? "",
                    TerminalShape = o.TerminalShape ?? "",
                    TerminalPorts = o.TerminalPorts?.Select(x => new TerminalPortSpec { Name = x.Name, IsInput = x.IsInput, Units = x.Units, Kind = x.Kind }).ToList(),
                    TerminalParams = o.TerminalParams?.Select(x => new BMethodParam { Name = x.Name, Value = x.Value, Units = x.Units, Min = x.Min, Max = x.Max }).ToList(),
                    TerminalMethodExprs = o.TerminalMethodExprs?.Select(x => new BMethodExpr { Output = x.Output, Expression = x.Expression, Comment = x.Comment }).ToList(),
                    TerminalMethodErrors = o.TerminalMethodErrors != null ? new List<string>(o.TerminalMethodErrors) : new List<string>(),
                    TerminalPortValues = o.TerminalPortValues?.Select(x => new TerminalPortValue { PortName = x.PortName, P = x.P, T = x.T, Q = x.Q }).ToList(),
                    TerminalReverseAlarm = o.TerminalReverseAlarm,
                    TerminalReversePorts = o.TerminalReversePorts != null ? new List<string>(o.TerminalReversePorts) : new List<string>(),
                    TerminalParamOverrides = o.TerminalParamOverrides?.Select(x => new TerminalParamOverride { Name = x.Name, Value = x.Value }).ToList(),
                    TerminalMethodVersion = o.TerminalMethodVersion ?? "",
                    TerminalMethodHistory = o.TerminalMethodHistory?.Select(x => new BMethodHistoryEntry { Version = x.Version, Date = x.Date, Note = x.Note }).ToList(),
                    Nozzles = o.Nozzles?.Select(n => new NozzleData { Id = n.Id, Name = n.Name, Role = (int)n.Role, PositionMode = (int)n.PositionMode, AngleDeg = n.AngleDeg, HeightFrac = n.HeightFrac, FixedX = n.FixedX, FixedY = n.FixedY, FixedZ = n.FixedZ, Diameter = n.Diameter, MaxConnections = n.MaxConnections }).ToList(),
                    FurnaceConfig = o.FurnaceConfig
                }).ToList(),
                Connections = _canvas.Connections.Select(c => new ConnectionData
                {
                    Id = c.Id,
                    Name = c.Name,
                    FromId = c.FromId,
                    ToId = c.ToId,
                    FromNozzleId = c.FromNozzleId,
                    ToNozzleId = c.ToNozzleId,
                    FromPort = c.FromPort ?? "",
                    ToPort = c.ToPort ?? "",
                    IsRecycle = c.IsRecycle, // v66 (п.1, фаза 2)
                    Capacity = c.Capacity,
                    Pipe = ProjectSerializer.ToHex(c.PipeColor),
                    Branches = SceneConnection.NormalizeBranches(c.Branches),
                    HydraulicResistance = c.HydraulicResistance,
                    AdditionalResistance = c.AdditionalResistance,
                    Diameter = c.Diameter,
                    Roughness = c.Roughness,
                    FrictionFactor = c.FrictionFactor,
                    Length = c.Length,
                    HeatLossCoeff = c.HeatLossCoeff, // ПАКЕТ 65 Блок 3.1: HLC трубы (0 = выкл)
                    IsCheckValve = c.IsCheckValve,
                    CheckValveReversed = c.CheckValveReversed,
                    CheckValveLeakageRatio = c.CheckValveLeakageRatio,
                    CheckValveType = c.CheckValveType,
                    TwoPhaseMode = c.TwoPhaseMode, // v75 (КП2.1-С1)
                    TwoPhaseC = double.IsNaN(c.TwoPhaseC) ? 0.0 : c.TwoPhaseC, // v75: 0 = по настройке
                    // v48: замороженные концы (0 = нет заморозки → null)
                    FrozenFromX = c.FrozenFromX != 0 ? (float?)c.FrozenFromX : null,
                    FrozenFromY = c.FrozenFromY != 0 ? (float?)c.FrozenFromY : null,
                    FrozenToX = c.FrozenToX != 0 ? (float?)c.FrozenToX : null,
                    FrozenToY = c.FrozenToY != 0 ? (float?)c.FrozenToY : null,
                    BendPoints = (c.BendPoints ?? new List<PipeBendPoint>()).OrderBy(b => b.Order)
                        .Select(b => new PipeBendPointData { Name = b.Name, X = b.X, Y = b.Y, Elevation = b.Elevation, Order = b.Order }).ToList()
                }).ToList(),
                Hydraulics = _hydraulicsData,
                HydSnapshot = SnapshotFrom(_canvas.HydraulicResult),
                Flash = FlashResults.Select(kv => FlashSnapshotFrom(kv.Key, kv.Value)).ToList(),
                DigitalTwin = _digitalTwinData,
                Display = DisplaySettings,
                PinchMapping = LivePinchMapping(),   // Сп3 (TASK_13, Р-19): живая встроенная студия первична; null = маппинга нет
                UiActiveTab = ActiveWorkspaceTab()   // Сп3 (TASK_13, В-2): выбранная вкладка — в JSON проекта
            };
            return data;
        }

        private static HydSnapshotData SnapshotFrom(HydraulicResult res) => res == null ? null : new HydSnapshotData { Converged = res.Converged, Iterations = res.Iterations, Nodes = res.Nodes.Select(n => new NodeStateData { Key = n.Key, ObjId = n.ObjId, NozzleId = n.NozzleId, Role = (int)n.Role, IsBoundary = n.IsBoundary, Isolated = n.Isolated, P = double.IsNaN(n.Pressure) ? (double?)null : n.Pressure, T = double.IsNaN(n.Temperature) ? (double?)null : n.Temperature, Mole = n.MoleFractions }).ToList(), Edges = res.Edges.Select(e => new EdgeStateData { ConnId = e.ConnId, Name = e.ConnName, NodeAKey = e.NodeAKey, NodeBKey = e.NodeBKey, Q = e.Q, TIn = double.IsNaN(e.TIn) ? (double?)null : e.TIn, TOut = double.IsNaN(e.TOut) ? (double?)null : e.TOut, R = e.R, Diameter = e.Diameter, Mode = e.Mode, OwnerObjId = e.OwnerObjId, IsPump = e.IsPump, IsCheckValve = e.IsCheckValve, CheckValveReversed = e.CheckValveReversed, IsClosed = e.IsClosed, CheckValveType = e.CheckValveType }).ToList() };
        private static FlashResultData FlashSnapshotFrom(int objId, FlashResult fr) => new FlashResultData { ObjId = objId, Beta = fr.Beta, K = fr.K, X = fr.X, Y = fr.Y, Zmole = fr.Zmole, Mvap = fr.Mvap, Mliq = fr.Mliq, Converged = fr.Converged, PBar = fr.PBar, TC = fr.TC, PhaseNote = fr.PhaseNote ?? "", Warnings = fr.Warnings ?? new List<string>(), Names = fr.Names ?? new List<string>(), SourceName = fr.SourceName ?? "", Model = fr.Model };

        private void LoadProject()
        {
            using (var dlg = new OpenFileDialog { Filter = "Проект схемы (*.json)|*.json|Все файлы (*.*)|*.*" })
            {
                if (ThemeManager.ShowDialogFade(dlg, this) != DialogResult.OK) return;
                LoadFromFile(dlg.FileName);
            }
        }

        private bool LoadFromFile(string path, bool quiet = false)
        {
            try
            {
                var swLoad27 = System.Diagnostics.Stopwatch.StartNew(); // w27: замер загрузки
                var data = ProjectSerializer.Load(path);
                long msRead27 = swLoad27.ElapsedMilliseconds;
                Logger.Write("ЗАГРУЗКА: файл «" + System.IO.Path.GetFileName(path) + "», объектов " + (data.Objects != null ? data.Objects.Count : 0) + ", версия " + data.Version + ", чтение " + msRead27 + " мс"); // w26+w27
                swLoad27.Restart();
                bool okLoad27 = ApplyProjectData(data, quiet); // v40 (ревью 1): статус из ApplyProjectData
                Logger.Write("ЗАГРУЗКА: применение " + swLoad27.ElapsedMilliseconds + " мс, итог " + okLoad27 + " (" + Environment.TickCount + ")"); // w27: если применение долгое — «ресурсный визуальный процесс» виден по цифре
                return okLoad27;
            }
            catch (Exception ex) { Log("ОШИБКА загрузки: " + ex.Message); if (!quiet) MessageBox.Show(this, "Не удалось загрузить проект:\n" + ex.Message, AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Error); }
            return false;
        }

        private bool ApplyProjectData(ProjectData data, bool quiet)
        {
            // Загрузка при фоновой гидравлике запрещена (ревью v15 У1.3): после загрузки нового проекта
            // ContinueWith СТАРОГО расчёта присвоил бы HydraulicResult от несуществующей сцены.
            // Альтернатива — generation-токен, но он усложняет все точки применения результата;
            // блокировка согласована с ClearAll/StartSimulation (v13-v14). Гидравлика обычно < 2 с.
            if (_hydRunning)
            {
                Log("ЗАГРУЗКА: заблокирована — выполняется гидравлический расчёт");
                if (!quiet) Toast.Show(this, "Гидравлический расчёт выполняется. Дождитесь его завершения или остановите.");
                return false; // v40 (ревью 2): ранний выход = НЕУДАЧА (раньше LoadFromFile отвечал true)
            }
            
            PinchMapping = data.PinchMapping; // Сп2 (TASK_10): маппинг пинч-импорта (старый JSON без узла — null)
            // Сп3 (TASK_13, В-2/Р-19/Р-22): выбранная вкладка — из проекта (старый JSON без поля
            // и неизвестные имена — «Схема»); встроенная пинч-студия — заново, с маппингом нового проекта.
            SelectWorkspaceTab(ProjectTabs.Normalize(data.UiActiveTab));
            RebuildPinchStudio();
            var savedObjects = _canvas.Objects.ToList();
            var savedConnections = _canvas.Connections.ToList();
            var savedHydRes = _canvas.HydraulicResult;
            var savedFlash = new Dictionary<int, FlashResult>(FlashResults);
            var savedHyd = _hydraulicsData;      
            var savedTwin = _digitalTwinData;    
            var savedDisplay = DisplaySettings;  
            var savedCanvasDisplay = _canvas.DisplaySettings;
            var savedDirty = _isDirty;
            try
            {
                if (_simRunning) StopSimulation("остановлена при загрузке проекта");
                _digitalTwin?.Stop();
                foreach (var f in _propForms.Values) f.Close();
                _propForms.Clear();
                _canvas.HydraulicResult = null; FlashResults.Clear(); _canvas.Objects.Clear(); _canvas.Connections.Clear();

                int maxId = 0;
                foreach (var od in data.Objects)
                {
                    var o = new SceneObject
                    {
                        Id = od.Id,
                        Kind = (ObjectKind)od.Kind,
                        Name = string.IsNullOrEmpty(od.Name) ? SceneObject.NextName((ObjectKind)od.Kind) : od.Name,
                        X = od.X,
                        Y = od.Y,
                        SizeLevel = Math.Min(4, Math.Max(1, od.SizeLevel)),
                        Elevation = od.Elevation,
                        HeightOverride = od.HeightOverride,
                        RotationAngle = od.RotationAngle,
                        Pressure = od.Pressure,
                        Temperature = od.Temperature,
                        Composition = (od.Composition != null) ? new List<double>(od.Composition) : new List<double>(new double[ComponentLibrary.MaxComponents]),
                        FillColor = ProjectSerializer.FromHex(od.Fill, SceneObject.DefaultFill((ObjectKind)od.Kind)),
                        OutlineColor = ProjectSerializer.FromHex(od.Outline, Color.FromArgb(25, 35, 50)),
                        Label = od.Label ?? "",
                        // v2.3.66 (ПАКЕТ 74-И, Блок 1 / Q4): old projects have no field -> empty list (backward compatible)
                        HiddenLabelParts = od.HiddenLabelParts != null ? new List<string>(od.HiddenLabelParts) : new List<string>(),
                        LocalResistance = od.LocalResistance,
                        HeatLossCoeff = od.HeatLossCoeffSet ? od.HeatLossCoeff : 10.0, // v58.9.127 (Блок 6): миграция 10.0 — только файлам БЕЗ признака; явный ноль сохраняется
                        HxKF = od.HxKF,
                        HxTubeVolume = od.HxTubeVolume > 0 ? od.HxTubeVolume : 0.5, HxShellVolume = od.HxShellVolume > 0 ? od.HxShellVolume : 0.5, HxTubeSideIsHot = od.HxTubeSideIsHot, // ПРАВКА 90 (П6б): страховка старых файлов
                        HxCounterFlowOverride = od.HxCounterFlowOverride, // v58.9.64 (Дима П6г): схема ТО из проекта
                        HxHotTemperature = od.HxHotTemperature.HasValue ? od.HxHotTemperature.Value : double.NaN,
                        CompBasis = (od.CompBasis == "mole") ? CompositionBasis.MolePercent : CompositionBasis.MassPercent,
                        NozzleOutFrac = od.NozzleOutFrac,
                        NozzleInFrac = od.NozzleInFrac,
                        PumpMaxFlow = od.PumpMaxFlow,
                        PumpOutletPressureBar = od.PumpOutletPressureBar, // v26
                        PumpMaxDp = od.PumpMaxDp,
                        PumpRunning = (od.PumpDutyPercent == 0) ? false : od.PumpRunning, // v34 + v55.3 (реестр п.58): duty=0 → насос выключен
                        PumpDutyPercent = od.PumpDutyPercent < 0 ? 100.0 : od.PumpDutyPercent, // v55.3 (реестр п.58): 0 % сохраняется как 0 (не превращается в 100 %)
                        ThreePhase = od.ThreePhase, WaterComposition = od.WaterComposition ?? new List<double>(), EjectorSuctionDpBar = od.EjectorSuctionDpBar, EjectorEntrainmentRatio = od.EjectorEntrainmentRatio > 0 ? od.EjectorEntrainmentRatio : 1.0, EjectorJetNozzleD = od.EjectorJetNozzleD > 0 ? od.EjectorJetNozzleD : 0.2, EjectorRunning = od.EjectorRunning, EjectorMaxBackpressureBar = od.EjectorMaxBackpressureBar > 0 ? od.EjectorMaxBackpressureBar : 0.0, EjectorForbidLiquid = od.EjectorForbidLiquid, EjectorThroatAreaM2 = od.EjectorThroatAreaM2 > 0 ? od.EjectorThroatAreaM2 : 0.0, EjectorNozzleEff = od.EjectorNozzleEff > 0 ? od.EjectorNozzleEff : 0.95, EjectorDiffuserEff = od.EjectorDiffuserEff > 0 ? od.EjectorDiffuserEff : 0.85, EjectorMaxEntrainmentRatio = od.EjectorMaxEntrainmentRatio > 0 ? od.EjectorMaxEntrainmentRatio : 0.0, PumpDutyCurve = string.IsNullOrEmpty(od.PumpDutyCurve) ? "Линейная" : od.PumpDutyCurve, // v51/v52/v55.14/v55.17 (п.110; страховка старых проектов) + ПРАВКА 90 (П8в)
                        PumpCavPressureBar = od.PumpCavPressureBar, // v34
                        PumpMinHeadPct = od.PumpMinHeadPct,        // v35
                        PumpNpshtEnabled = od.PumpNpshtEnabled, PumpNpshtBaseM = od.PumpNpshtBaseM, PumpNpshtCurveK = od.PumpNpshtCurveK, // v55.7 (п.23)
                        UsePowerMode = od.UsePowerMode,          // v34
                        PowerKw = od.PowerKw,                    // v34
                        LoadPercent = (od.LoadPercent <= 0) ? 100.0 : od.LoadPercent, // v34
                        VesselShape = (VesselShape)od.VesselShape,
                        HeadShape = (HeadType)od.HeadShape,
                        VesselDiameter = od.VesselDiameter,
                        VesselLength = od.VesselLength,
                        DeltaT = od.DeltaT,
                        LiquidLevel = od.LiquidLevel,
                        WaterLevel = od.WaterLevel,
                        HcLevel = od.HcLevel,
                        GasPressure = od.GasPressure ?? 1.0,
                        RelaxedValue = od.RelaxedValue ?? double.NaN,
                SensorTauSeconds = od.SensorTauSeconds ?? 5.485,
                        SensorType = (SensorType)od.SensorType,
                        SensorHistory = od.SensorHistory ?? new List<double>(),
                        // v25: алармы
                        AlarmLow = od.AlarmLow ?? double.NaN,
                        AlarmHigh = od.AlarmHigh ?? double.NaN,
                        // v48: датчик-на-трубе
                        SensorOnPipe = od.SensorOnPipe,
                        SensorPipeConnId = od.SensorPipeConnId,
                        SensorPipeT = od.SensorPipeT,
                        AlarmState = 0,
                        PidMode = (ControllerMode)od.PidMode,
                        PidKp = od.PidKp,
                        PidTi = od.PidTi,
                        PidTd = od.PidTd,
                        PidSetpoint = od.PidSetpoint,
                        PidOutput = od.PidOutput,
                        PidIntegral = od.PidIntegral,
                        PidPrevError = od.PidPrevError,
                        PidTargetConnId = od.PidTargetConnId,
                        PidTargetFittingIndex = od.PidTargetFittingIndex,
                        PidSensorObjId = od.PidSensorObjId,
                        PidIae = od.PidIae,
                        PidObserveOnly = od.PidObserveOnly,
                        VaporComposition = od.VaporComposition ?? new List<double>(new double[ComponentLibrary.MaxComponents]),
                        LiquidComposition = od.LiquidComposition ?? new List<double>(new double[ComponentLibrary.MaxComponents]),
                        VaporMass = od.VaporMass,
                        LiquidMass = od.LiquidMass,
                        Reactions = od.Reactions?.Select(r => new ReactorReaction { FromIndex = r.FromIndex, ToIndex = r.ToIndex, Equation = r.Equation, XMax = r.XMax, NuFrom = r.NuFrom, NuTo = r.NuTo, ArrA = r.ArrA, Ea = r.Ea, Order = r.Order, DHr = r.DHr, RatePerHour = r.RatePerHour }).ToList() ?? new List<ReactorReaction>(),
                        Nozzles = od.Nozzles?.Select(n => new Nozzle { Id = n.Id, Name = n.Name, Role = (NozzleRole)n.Role, PositionMode = (NozzlePositionMode)n.PositionMode, AngleDeg = n.AngleDeg, HeightFrac = n.HeightFrac, FixedX = n.FixedX, FixedY = n.FixedY, FixedZ = n.FixedZ, Diameter = n.Diameter, MaxConnections = n.MaxConnections }).ToList() ?? new List<Nozzle>(),
                        ReactorModel = string.IsNullOrEmpty(od.ReactorModel) ? "CSTR" : od.ReactorModel,
                        ReactorSteps = od.ReactorSteps > 0 ? od.ReactorSteps : 10,
                        // v56 (реестр п.1): колонна-абсорбер — тарелки и подключения
                        ColumnTrays = od.ColumnTrays > 0 ? od.ColumnTrays : 12,
                        ColumnHeightM = od.ColumnHeightM > 0 ? od.ColumnHeightM : 12.0,
                        ColumnDiameterM = od.ColumnDiameterM > 0 ? od.ColumnDiameterM : 1.5,
                        ColumnRelaxFactor = (od.ColumnRelaxFactor > 0 && od.ColumnRelaxFactor <= 1) ? od.ColumnRelaxFactor : 0.3,
                        ColumnTickBudget = od.ColumnTickBudget > 0 ? od.ColumnTickBudget : 4,
                        ColumnType = string.IsNullOrEmpty(od.ColumnType) ? "Absorber" : od.ColumnType,
                        ColumnTrayDpBar = od.ColumnTrayDpBar >= 0 ? od.ColumnTrayDpBar : 0.005,
                        ColumnConverged = od.ColumnConverged, ColumnResidual = od.ColumnResidual,
                        ColumnTrayStates = od.ColumnTrayStates ?? new List<ColumnTrayData>(),
                        ColumnFlows = od.ColumnFlows ?? new List<ColumnFlowSpec>(),
                        // v57/58 (реестр п.120): расчётный терминал
                        TerminalMethodName = od.TerminalMethodName ?? "",
                        TerminalMethodHash = od.TerminalMethodHash ?? "",
                        TerminalMethodStatus = string.IsNullOrEmpty(od.TerminalMethodStatus) ? "метод не загружен" : od.TerminalMethodStatus,
                        TerminalLabel = od.TerminalLabel ?? "",
                        TerminalColorHex = od.TerminalColorHex ?? "",
                        TerminalShape = od.TerminalShape ?? "",
                        TerminalPorts = od.TerminalPorts ?? new List<TerminalPortSpec>(),
                        TerminalParams = od.TerminalParams ?? new List<BMethodParam>(),
                        TerminalMethodExprs = od.TerminalMethodExprs ?? new List<BMethodExpr>(),
                        TerminalMethodErrors = od.TerminalMethodErrors ?? new List<string>(),
                        TerminalPortValues = od.TerminalPortValues ?? new List<TerminalPortValue>(),
                        TerminalReverseAlarm = od.TerminalReverseAlarm,
                        TerminalReversePorts = od.TerminalReversePorts ?? new List<string>(),
                        TerminalParamOverrides = od.TerminalParamOverrides ?? new List<TerminalParamOverride>(),
                        TerminalMethodVersion = od.TerminalMethodVersion ?? "",
                        TerminalMethodHistory = od.TerminalMethodHistory ?? new List<BMethodHistoryEntry>(),
                        FurnaceConfig = od.FurnaceConfig ?? new FurnaceConfig()
                    };
                    if (string.IsNullOrEmpty(o.Label)) o.Label = o.Name;
                    o.EnsureDefaultNozzles();
                    maxId = Math.Max(maxId, od.Id);
                    _canvas.Objects.Add(o);
                    _canvas.MarkSpawn(o); // v2.3-w3
                }
                SceneObject.SyncNameCounters(_canvas.Objects);
                SceneObject.SyncNozzleIdCounters(_canvas.Objects);

                foreach (var cd in data.Connections)
                {
                    var c = new SceneConnection
                    {
                        Id = cd.Id,
                        Name = string.IsNullOrEmpty(cd.Name) ? SceneConnection.NextName() : cd.Name,
                        FromId = cd.FromId,
                        ToId = cd.ToId,
                        FromNozzleId = cd.FromNozzleId,
                        ToNozzleId = cd.ToNozzleId,
                        FromPort = cd.FromPort ?? "",
                        ToPort = cd.ToPort ?? "",
                        IsRecycle = cd.IsRecycle, // v66 (п.1, фаза 2)
                        Capacity = cd.Capacity,
                        PipeColor = ProjectSerializer.FromHex(cd.Pipe, Color.FromArgb(95, 115, 135)),
                        Branches = SceneConnection.NormalizeBranches(cd.Branches),
                        HydraulicResistance = cd.HydraulicResistance,
                        AdditionalResistance = cd.AdditionalResistance,
                        Diameter = cd.Diameter > 0 ? cd.Diameter : 0.1,
                        Roughness = cd.Roughness,
                        FrictionFactor = cd.FrictionFactor > 0 ? cd.FrictionFactor : 0.02,
                        Length = cd.Length,
                        HeatLossCoeff = cd.HeatLossCoeff, // ПАКЕТ 65 Блок 3.1: HLC трубы (0 = выкл; старые JSON без поля → 0)
                        IsCheckValve = cd.IsCheckValve,
                        CheckValveReversed = cd.CheckValveReversed,
                        CheckValveLeakageRatio = cd.CheckValveLeakageRatio > 0 ? cd.CheckValveLeakageRatio : 0.01,
                        CheckValveType = string.IsNullOrEmpty(cd.CheckValveType) ? "Шаровый" : cd.CheckValveType,
                        TwoPhaseMode = cd.TwoPhaseMode, // v75 (КП2.1-С1)
                        TwoPhaseC = cd.TwoPhaseC > 0 ? cd.TwoPhaseC : double.NaN, // v75: 0 = по настройке
                        // v48: замороженные концы
                        FrozenFromX = cd.FrozenFromX ?? 0f,
                        FrozenFromY = cd.FrozenFromY ?? 0f,
                        FrozenToX = cd.FrozenToX ?? 0f,
                        FrozenToY = cd.FrozenToY ?? 0f,
                        BendPoints = cd.BendPoints != null
                            ? cd.BendPoints.Where(b => b != null).Select(b => new PipeBendPoint { Name = b.Name ?? "", X = b.X, Y = b.Y, Elevation = b.Elevation, Order = b.Order }).ToList()
                            : new List<PipeBendPoint>()
                    };
                    maxId = Math.Max(maxId, cd.Id);
                    _canvas.Connections.Add(c);
                }

                foreach (var c in _canvas.Connections)
                {
                    if (c.FromNozzleId == 0 && !string.IsNullOrEmpty(c.FromPort))
                    {
                        var fObj = _canvas.Objects.FirstOrDefault(o => o.Id == c.FromId);
                        var nz = fObj?.FindNozzleByName(c.FromPort);
                        if (nz != null) { c.FromNozzleId = nz.Id; c.FromPort = ""; }
                    }
                    if (c.ToNozzleId == 0 && !string.IsNullOrEmpty(c.ToPort))
                    {
                        var tObj = _canvas.Objects.FirstOrDefault(o => o.Id == c.ToId);
                        var nz = tObj?.FindNozzleByName(c.ToPort);
                        if (nz != null) { c.ToNozzleId = nz.Id; c.ToPort = ""; }
                    }
                }

                SceneConnection.SyncNameCounters(_canvas.Connections);
                SceneConnection.SyncBendPointCounters(_canvas.Connections);
                ArmatureFitting.SyncCounters(_canvas.Connections.SelectMany(c => c.Branches));
                SceneObject.ResetIdCounter(maxId + 1); SceneConnection.ResetIdCounter(maxId + 1);

                _canvas.BackgroundColor = ProjectSerializer.FromHex(data.Background, Color.FromArgb(234, 242, 248));
                _canvas.GradientBackground = data.GradientBackground;
                
                if (data.ViewPanX.HasValue && data.ViewPanY.HasValue && data.ViewYaw.HasValue && data.ViewScale.HasValue)
                {
                    _canvas.RestoreViewState(data.ViewPanX.Value, data.ViewPanY.Value, data.ViewYaw.Value, data.ViewScale.Value);
                }
                else
                {
                    _canvas.ResetView();
                }

                bool dynWas107 = (data.Hydraulics != null) && data.Hydraulics.DynamicCapacity;
                _hydraulicsData = HydraulicsData.MigrateLegacy(data.Hydraulics, data.Version); // v55.16 (реестр п.107)
                // v77 (реестр п.37): масштаб сцены — из проекта; при отсутствии — авто-калибровка
                // по первой связи с ненулевой опорой «длины по трассе» (опоры обычно не
                // сериализуются до п.32 — тогда остаётся «не откалибровано», прежнее поведение)
                if (!_hydraulicsData.ScaleMetersPerPixel.HasValue)
                {
                    var autoScale77 = HydraulicsData.AutoCalibrateScaleMetersPerPixel(_canvas.Connections);
                    if (autoScale77.HasValue)
                    {
                        _hydraulicsData.ScaleMetersPerPixel = autoScale77;
                        SessionLog.UserAction($"Масштаб сцены: авто-калибровка {autoScale77.Value:0.######} м/пиксель по первой опорной связи (реестр п.37).");
                    }
                }
                if (!dynWas107 && _hydraulicsData.DynamicCapacity && data.Version < 55)
                    SessionLog.UserAction($"Проект версии {data.Version}: ёмкостная динамика ВКЛЮЧЕНА (миграция дефолта п.107 — «ёмкость должна быть ёмкостью»; галочку можно снять в настройках расчёта).");
                _digitalTwinData = data.DigitalTwin ?? new DigitalTwinData();

                DisplaySettings = data.Display ?? new DisplaySettings();
                _canvas.DisplaySettings = DisplaySettings;
                ThemeManager.SetDark(DisplaySettings.ThemeDark); // v2.3-w1: тёмная тема форм (загрузка проекта)
                ApplyWorkspaceTheme(); // Сп3 (TASK_13): вкладки — под тему проекта
            RefreshPalettePreviews(); // v2.3-w5
                int removed = 0;
                for (int i = _canvas.Connections.Count - 1; i >= 0; i--)
                {
                    var c = _canvas.Connections[i];
                    // v49 (разбор п.2): связь с замороженным «отвязанным» концом сохраняется
                    bool fromGone49 = !_canvas.Objects.Any(o => o.Id == c.FromId);
                    bool toGone49 = !_canvas.Objects.Any(o => o.Id == c.ToId);
                    if ((fromGone49 && !(c.FrozenFromX != 0 && c.FrozenFromY != 0)) || (toGone49 && !(c.FrozenToX != 0 && c.FrozenToY != 0))) { _canvas.Connections.RemoveAt(i); removed++; continue; }
                    c.Branches = SceneConnection.NormalizeBranches(c.Branches);
                    // Привод при загрузке встаёт в целевое положение: Open пользователя не теряется
                    foreach (var br in c.Branches) foreach (var f in br.Fittings) f.ActualOpen = f.Open;
                }
                if (removed > 0) Log($"Удалено битых связей: {removed}");

                _canvas.ClearSelection(); _canvas.Invalidate();
                _canvas.NotifySceneChanged(); // w22: счётчики статусбара обновляются сразу после загрузки (были «Объекты: 0» до первого изменения сцены)
                _canvas.RequestFitOnFirstFrame(); SessionLog.UserAction("Вид подогнан под схему: подгонка при первом кадре — по фактическому размеру канвы (w33)."); // w33: фит отложен до первого кадра: при автозагрузке на старте окно ещё не разложено и масштаб зажимался к минимуму
                if (data.HydSnapshot != null) _canvas.HydraulicResult = RestoreResult(data.HydSnapshot);
                foreach (var fd in data.Flash ?? new List<FlashResultData>()) FlashResults[fd.ObjId] = RestoreFlash(fd);
                // Undo и буфер прошлой сцены недействительны (ревью п.3.5)
                _canvas.ClearUndoHistory(); _canvas.ClearClipboard();
                if (!string.IsNullOrEmpty(ProjectSerializer.LastFile49)) UpdateTitle49(System.IO.Path.GetFileNameWithoutExtension(ProjectSerializer.LastFile49)); // v49 (оформление п.7)
                Log($"Проект загружен: объектов {_canvas.Objects.Count}, связей {_canvas.Connections.Count}, Twin-маппингов {_digitalTwinData.Mappings.Count}");
                Logger.Write($"ЗАГРУЗКА: ОК — объектов {_canvas.Objects.Count}, связей {_canvas.Connections.Count}"); // w26
                SessionLog.ProjectLoaded(_canvas.Objects, _canvas.Connections, ""); // v42: журнал сеанса (снимок сцены)
                MarkClean();
                return true; // v40 (ревью 1): успех — сигнал вызывающему
            }
            catch (Exception ex)
            {
                Log("ОШИБКА загрузки: " + ex.Message);
                Logger.Write("ЗАГРУЗКА: ОШИБКА — " + ex); // w26: стек ошибки загрузки — в log.txt
                // Полный откат (ревью v12 п.9): сцена, настройки, twin, отображение — без ложного MarkClean
                _canvas.HydraulicResult = savedHydRes;
                FlashResults.Clear();
                foreach (var kv in savedFlash) FlashResults[kv.Key] = kv.Value;
                _canvas.Objects.Clear(); _canvas.Connections.Clear();
                _canvas.Objects.AddRange(savedObjects);
                _canvas.Connections.AddRange(savedConnections);
                _hydraulicsData = savedHyd;
                _digitalTwinData = savedTwin;
                DisplaySettings = savedDisplay;
                _canvas.DisplaySettings = savedCanvasDisplay;
                    ThemeManager.SetDark(savedCanvasDisplay.ThemeDark); // v2.3-w1
            RefreshPalettePreviews(); // v2.3-w5
                _isDirty = savedDirty; // w24: строка слилась с комментарием — флаг несохранённых правок не восстанавливался при откате загрузки
                _canvas.Invalidate();
                if (!quiet) MessageBox.Show(this, "Не удалось загрузить проект:\n" + ex.Message, AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            return false; // v40 (ревью 1): провал применения — сцена откатилась
        }

        private static HydraulicResult RestoreResult(HydSnapshotData s)
        {
            var res = new HydraulicResult { Converged = s.Converged, Iterations = s.Iterations };
            foreach (var n in s.Nodes ?? new List<NodeStateData>()) res.Nodes.Add(new HydraulicNode { Key = n.Key, ObjId = n.ObjId, NozzleId = n.NozzleId, Role = (NozzleRole)n.Role, IsBoundary = n.IsBoundary, Isolated = n.Isolated, Pressure = n.P ?? double.NaN, Temperature = n.T ?? double.NaN, MoleFractions = n.Mole });
            foreach (var e in s.Edges ?? new List<EdgeStateData>()) res.Edges.Add(new HydraulicEdge { ConnId = e.ConnId, ConnName = e.Name ?? "", NodeAKey = e.NodeAKey, NodeBKey = e.NodeBKey, Q = e.Q, TIn = e.TIn ?? double.NaN, TOut = e.TOut ?? double.NaN, R = e.R, Diameter = e.Diameter, Mode = e.Mode ?? "—", OwnerObjId = e.OwnerObjId, IsPump = e.IsPump, IsCheckValve = e.IsCheckValve, CheckValveReversed = e.CheckValveReversed, IsClosed = e.IsClosed, CheckValveType = e.CheckValveType });
            foreach (var e in res.Edges) { var a = res.FindNode(e.NodeAKey); var b = res.FindNode(e.NodeBKey); if (a != null && b != null) e.Dp = a.Pressure - b.Pressure; } 
            return res;
        }

        private static FlashResult RestoreFlash(FlashResultData d) => new FlashResult { Beta = d.Beta, K = d.K, X = d.X, Y = d.Y, Zmole = d.Zmole, Mvap = d.Mvap, Mliq = d.Mliq, Converged = d.Converged, PBar = d.PBar, TC = d.TC, PhaseNote = d.PhaseNote ?? "", Warnings = d.Warnings ?? new List<string>(), Names = d.Names ?? new List<string>(), SourceName = d.SourceName ?? "", Model = string.IsNullOrEmpty(d.Model) ? "Ideal" : d.Model }; 

        private void ExportCad(string format)
        {
            if (_canvas.Objects.Count == 0) { Toast.Show(this, "Схема пуста — экспортировать нечего."); return; }
            string filter = format == "dxf" ? "DXF (AutoCAD)|*.dxf" : format == "svg" ? "SVG (векторный)|*.svg" : "PDF (векторный)|*.pdf";
            using (var dlg = new SaveFileDialog { Filter = filter, FileName = "scheme." + format })
            {
                if (ThemeManager.ShowDialogFade(dlg, this) != DialogResult.OK) return;
                try
                {
                    var scene = CadExporter.BuildScene(_canvas);
                    if (format == "pdf") CadExporter.SavePdf(scene, dlg.FileName); 
                    else if (format == "dxf") CadExporter.SaveDxf(scene, dlg.FileName);
                    else if (format == "svg") CadExporter.SaveSvg(scene, dlg.FileName, true);

                    Log("Экспорт " + format.ToUpperInvariant() + ": " + dlg.FileName);
                    ActivityTracker.Track(ActivityTracker.CatSave); // w19
                    if (!_simRunning) _canvas.Invalidate();
                }
                catch (Exception ex) { Log("ОШИБКА экспорта: " + ex.Message); MessageBox.Show(this, "Не удалось выполнить экспорт:\n" + ex.Message, AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Error); }
            }
        }

        // === v2.3-w10: экспорт PNG (векторный, 4×, Skia) ======================================
        private void ExportPngSkia4x()
        {
            if (_canvas.Objects.Count == 0) { Toast.Show(this, "Схема пуста — экспортировать нечего."); return; }
            if (!SkiaRenderer.IsAvailable) { Toast.Show(this, "SkiaSharp недоступен в рантайме — используйте экспорт PNG 2×."); return; }
            var baseName = ThemeManager.SanitizeFileName(_projectName49);
            using (var dlg = new SaveFileDialog { Filter = "PNG (векторный рендер 4×)|*.png", FileName = baseName + "_4x.png" })
            {
                if (ThemeManager.ShowDialogFade(dlg, this) != DialogResult.OK) return;
                try
                {
                    var scene = CadExporter.BuildScene(_canvas);
                    var err = SkiaRenderer.TryRenderToPng(scene, 4, dlg.FileName, true);
                    if (err == null)
                    {
                        Log("Экспорт PNG (Skia, 4×): " + dlg.FileName);
                        ActivityTracker.Track(ActivityTracker.CatSave); // w19
                        Toast.Show(this, "Экспорт PNG 4× (Skia): готово");
                    }
                    else
                    {
                        Log("ОШИБКА экспорта PNG (Skia): " + err);
                        Toast.Show(this, "Ошибка экспорта: " + err, warn: true);
                    }
                }
                catch (Exception ex)
                {
                    Log("ОШИБКА экспорта PNG (Skia): " + ex.Message);
                    MessageBox.Show(this, "Не удалось выполнить экспорт:\n" + ex.Message, AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        // === v2.3-w9: экспорт PNG 2× ==========================================================
        private void ExportPng2x()
        {
            if (_canvas.Objects.Count == 0) { Toast.Show(this, "Схема пуста — экспортировать нечего."); return; }
            var baseName = ThemeManager.SanitizeFileName(_projectName49);
            using (var dlg = new SaveFileDialog { Filter = "PNG (растровый 2×)|*.png", FileName = baseName + "_2x.png" })
            {
                if (ThemeManager.ShowDialogFade(dlg, this) != DialogResult.OK) return;
                try
                {
                    using (var bmp = _canvas.RenderToBitmap(2))
                        bmp.Save(dlg.FileName, System.Drawing.Imaging.ImageFormat.Png);
                    Log("Экспорт PNG 2×: " + dlg.FileName);
                    ActivityTracker.Track(ActivityTracker.CatSave); // w19
                    Toast.Show(this, "Экспорт PNG 2×: " + System.IO.Path.GetFileName(dlg.FileName));
                }
                catch (Exception ex)
                {
                    Log("ОШИБКА экспорта PNG: " + ex.Message);
                    MessageBox.Show(this, "Не удалось выполнить экспорт:\n" + ex.Message, AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private void SaveProjectToDatabase()
        {
            try
            {
                string name;
                using (var f = new DatabaseProjectForm(true))
                {
                    if (ThemeManager.ShowDialogFade(f, this) != DialogResult.OK) return;
                    name = f.ProjectName;
                }
                var storeSave = ProjectStores.Sqlite();
                storeSave.Save(BuildProjectData(), name);
                // v43 (аудит 2.16): при JSON-fallback лог не должен врать про SQLite
                Log("Проект сохранён в базу данных (" + storeSave.DisplayName + "): " + name);
                ActivityTracker.Track(ActivityTracker.CatSave); // w19
                MarkClean();
            }
            catch (Exception ex) { Log("ОШИБКА БД: " + ex.Message); MessageBox.Show(this, "Не удалось сохранить проект в БД:\n" + ex.Message + "\n\nДля SQLite установите NuGet-пакет Microsoft.Data.Sqlite.", AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Error); }
        }

        private void LoadProjectFromDatabase()
        {
            try
            {
                var store = ProjectStores.Sqlite();
                int projectId;
                using (var f = new DatabaseProjectForm(false))
                {
                    if (ThemeManager.ShowDialogFade(f, this) != DialogResult.OK) return;
                    projectId = f.SelectedProjectId;
                }
                var data = store.Load(projectId);
                // v40 (ревью 1): ложный «Проект загружен» больше не логируется при провале
                bool okDb = ApplyProjectData(data, false);
                if (!okDb) return;
                // v43 (аудит 2.16): честное имя хранилища (SQLite или JSON-fallback)
                Log("Проект загружен из базы данных (" + store.DisplayName + "), id=" + projectId);
            }
            catch (Exception ex) { Log("ОШИБКА БД: " + ex.Message); MessageBox.Show(this, "Не удалось загрузить проект из БД:\n" + ex.Message + "\n\nДля SQLite установите NuGet-пакет Microsoft.Data.Sqlite.", AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Error); }
        }

        /// <summary>Новый проект (v26, запрос технолога): чистая сцена «с нуля» — отдельный пункт меню Файл.</summary>
        private void NewProject()
        {
            if (_isDirty && MessageBox.Show(this, "Создать новый проект? Несохранённые изменения будут потеряны.", AppTitle, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            if (_hydRunning) { Log("НОВЫЙ ПРОЕКТ: заблокирован — выполняется гидравлический расчёт"); Toast.Show(this, "Гидравлический расчёт выполняется. Дождитесь его завершения."); return; }
            if (_simRunning) StopSimulation("остановлена при создании нового проекта");
            _digitalTwin?.Stop();
            foreach (var f in _propForms.Values) f.Close();
            _propForms.Clear();
            _canvas.PushUndoState();
            _canvas.Objects.Clear(); _canvas.Connections.Clear(); _canvas.HydraulicResult = null; FlashResults.Clear();
            _digitalTwinData = new DigitalTwinData(); // v40 (ревью 3): как в ClearAll — старые mappings указывали на несуществующие объекты
            _selectedObject = null; _selectedConn = null; _canvas.ClearSelection();
            _canvas.ClearUndoHistory(); _canvas.ClearClipboard();
            try { if (System.IO.File.Exists(AutosavePath)) System.IO.File.Delete(AutosavePath); } catch { /* страховка v55.18: Delete автокопии/метка сборки: сбой не влияет на данные */ }
            MarkClean();
            Log("Создан новый проект (сцена очищена)");
        }

        private void ClearAll()
        {
            if (MessageBox.Show(this, "Удалить все объекты и связи?", AppTitle, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            {
                // Очистка при работающей гидравлике недопустима (ревью v13 п.6):
                // по завершении расчёта result присвоится сцене, которой уже нет.
                if (_hydRunning)
                {
                    Log("ОЧИСТКА СЦЕНЫ: заблокирована — выполняется гидравлический расчёт");
                    Toast.Show(this, "Гидравлический расчёт выполняется. Дождитесь его завершения.");
                    return;
                }
                _canvas.PushUndoState();
                if (_simRunning) StopSimulation("остановлена при очистке сцены");
                _digitalTwin?.Stop();
                foreach (var f in _propForms.Values) f.Close();
                _propForms.Clear();
                _canvas.Objects.Clear(); _canvas.Connections.Clear(); _canvas.HydraulicResult = null; FlashResults.Clear();
                _selectedObject = null; _selectedConn = null; _canvas.ClearSelection();
                _canvas.ClearUndoHistory(); _canvas.ClearClipboard();
                _digitalTwinData = new DigitalTwinData(); // v39 (ревью 20): старые mappings указывали на удалённые объекты
                try { if (System.IO.File.Exists(AutosavePath)) System.IO.File.Delete(AutosavePath); } catch { /* страховка v55.18: Delete автокопии/метка сборки: сбой не влияет на данные */ }
                Log("Сцена очищена");
                MarkDirty();
            }
        }
    }
}



