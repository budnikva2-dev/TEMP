

// ============================================================================
// BUDcad 2.3 — W-1 (ТЗ §4): WpfShell — оболочка WPF над ТЕМ ЖЕ ядром (Ж13).
// Канва ЦЕЛИКОМ в WindowsFormsHost (ЭТАЛОН до W-8/W-9, не перекрашивается).
// ЕДИНЫЙ ВЛАДЕЛЕЦ КОМАНД (Ж12): меню MainWindow.xaml вызывает ТОЛЬКО
// WpfShell.ExecuteCommand; оболочка ходит в BudcadCommandDispatch (задача F)
// над ЖИВОЙ сценой канвы — BudcadApiScene.Wrap (та же «одна истина», что у
// WinForms-API сервера в MainForm).
// Сборка/расчёт: HydraulicEngine.Calculate/SimulateTick — ТЕ ЖЕ вызовы, что у
// MainForm.RunHydraulics/OnSimTick (математика 1:1, Ж16 — числа не меняются).
// ============================================================================
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using TechScheme.Api;

namespace TechScheme.Wpf
{
    /// <summary>Журнал: строка + уровень (W-0 3.2: INFO/EVT/WARN/ERR/ANOM/MARK).</summary>
    public class JournalEntry
    {
        public string Time { get; set; }
        public string Level { get; set; }
        public string Line { get; set; }
        public JournalEntry(string level, string message)
        {
            Level = level;
            Time = DateTime.Now.ToString("HH:mm:ss");
            Line = Time + "  [" + level + "]  " + message;
        }
    }

    /// <summary>Ж12: команды оболочки — единая точка для XAML (меню/кнопки/хоткеи).</summary>
    public static class WpfShellCommands
    {
        public static readonly System.Windows.Input.RoutedUICommand Generic =
            new System.Windows.Input.RoutedUICommand("Команда оболочки", "Generic", typeof(WpfShellCommands));
    }

    /// <summary>W-1: оболочка главного окна. Никакой дублирующей логики в *.xaml.cs (Ж12).</summary>
    public class WpfShell
    {
        public MainWindow Window { get; }
        public CanvasControl Canvas { get; }
        private readonly BudcadApiScene _scene;              // одна истина: ЖИВЫЕ списки канвы
        private readonly HydraulicSettings _hydSettings;
        private SimulationState _simState = new SimulationState();
        private readonly HydraulicsData _hydData = new HydraulicsData();
        private readonly DispatcherTimer _simTimer;
        private bool _simRunning, _hydRunning, _simPaused;
        private readonly Random _random = new Random();
        private readonly ObservableCollection<JournalEntry> _journal = new ObservableCollection<JournalEntry>();
        private bool _dark = true;
        private bool _journalFloated;
        private Window _journalFloatWindow;
        // Доставка 25.12: замена WinForms-Idle-хука — в WPF-цикле Application.Idle НЕ
        // срабатывает, и только что открытые WinForms-диалоги оставались СВЕТЛЫМИ в
        // тёмной теме («Настройка отображения» — светлое окно, замечание владельца).
        // Watchdog периодически применяет тему ко ВСЕМ открытым WinForms-формам.
        private readonly DispatcherTimer _themeWatchdog;
        // Доставка 26.12: ПЕРЕНОС ПЛИТКИ ПАЛИТРЫ НА КАНВУ — управляемый (WPF) драг:
        // захват мыши плиткой + «призрак» (DragGhost) поверх окна + бросок переводится
        // в КЛИЕНТСКИЕ координаты канвы и идёт в ТЕ ЖЕ Canvas.DiagAddObject, что и дроп
        // WinForms-сайдбара (OnDragDrop). OLE-перемещение из WPF-разметки поверх
        // WindowsFormsHost не срабатывает на ряде машин — этот путь от OLE не зависит.
        private ObjectKind _tileDragKind;
        private bool _tileDragArmed;
        private bool _tileDragging;
        private System.Windows.Point _tileDragStart; // старт перетаскивания плитки палитры (drag&drop на канву)

        public WpfShell(MainWindow window)
        {
            Window = window;
            ComponentLibrary.Load();
            PhysicalConstants.Load();

            // 4.2: канва — тот же CanvasControl WinForms (объявлен в XAML внутри хоста).
            Canvas = window.Canvas;

            // ЖИВАЯ сцена канвы — та же, что видит WinForms-API (одна истина, Ж2/Ж12)
            _hydSettings = new HydraulicSettings
            {
                SimMode = true, DynamicCapacity = true, PipeInventory = true, TimeStepSeconds = 1.0,
                MaxIterations = Math.Max(500, _hydData.MaxNewtonIterations),
                Tolerance = _hydData.ConvergenceTolerance,
                AmbientTemperature = _hydData.AmbientTemperature,
                UseLocalResistance = _hydData.UseLocalResistance,
                UsePR = _hydData.UsePR,
                ReffMax = SimTickProfile.EffectiveReffMax(_hydData.ReffMax),
            };
            _scene = BudcadApiScene.Wrap(Canvas.Objects, Canvas.Connections, _hydSettings, _simState);

            // события канвы — как в MainForm.BuildUi (те же подписки, тот же смысл)
            Canvas.SceneChanged += (s, e) => UpdateStatusCounts();
            Canvas.SelectionChanged += (s, o) => { _selected = o; UpdateInspector(); };
            Canvas.ConnectionSelected += (s, c) => { _selectedConn = c; UpdateInspector(); };
            WireCanvasEvents();

            // журнал: ObservableCollection отражается в ListBox журнала
            Window.JournalList.ItemsSource = _journal;

            _simTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1000) };
            _simTimer.Tick += (s, e) => OnSimTick();

            // Доставка 25.12: сайдбар (палитра объектов с превью + запуск) — паритет
            // WinForms-сайдбара; превью — ТЕ ЖЕ рендеры Canvas.GetObjectPreview.
            Window.SidebarVersion.Text = MainForm.AppVersionStamp;
            ApplySidebarIcons(); // доставка 26.12: кнопки-СИМВОЛЫ (пуск/рецикл и т.п.)
            // Чипы сайдбара лежат внутри ScrollViewer: до Loaded его шаблон не применён,
            // обход визуального дерева обрывается на нём и иконки не ставятся — повторяем после Loaded.
            Window.Loaded += (s, e) => ApplySidebarIcons();

            SessionLog.BeginSession(MainForm.AppVersion);
            Log("INFO", "Добро пожаловать в BUDcad 2.2 (WPF-оболочка W-1). Кликните по штуцеру-кубу для связи.");
            ApplyTheme(_dark);
            UpdateStatusCounts();

            // W-3 6.3 («нет светлых окон»): watchdog тем WinForms-форм — см. поле выше.
            _themeWatchdog = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _themeWatchdog.Tick += (s, e) => ThemeManager.ApplyToOpenForms();
            _themeWatchdog.Start();

            // Доставка 26.12: Esc отменяет перенос плитки палитры (как Esc в режиме связи)
            Window.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape && _tileDragging) { EndTileDrag(); e.Handled = true; }
            };
        }

        private SceneObject _selected;
        private SceneConnection _selectedConn;
        // Single WinForms properties window of the WPF shell: re-invoking «Свойства» used to create
        // another ObjectPropertiesForm on top of the previous one (cf. MainForm._propForms registry).
        private System.Windows.Forms.Form _propForm;
        private int _propFormObjId = -1;
        private readonly DigitalTwinData _digitalTwinData = new DigitalTwinData();
        private readonly DigitalTwinManager _digitalTwin = new DigitalTwinManager();

        // подписки после InitializeComponent-канвы (в конструкторе выше — компактно):
        private void WireCanvasEvents()
        {
            Canvas.LinkCreated += (s, c) => Log("EVT", "Создана связь: " + c.Name);
            Canvas.DeleteRequested += (s, e) => ExecuteCommand("actions.delete");
            Canvas.PropertiesRequested += (s, e) => ExecuteCommand("edit.properties");
            Canvas.ConnectionPropertiesRequested += (s, e) => ExecuteCommand("edit.properties");
            Canvas.RenderError += msg => Log("ERR", "ОШИБКА РЕНДЕРА канвы: " + msg);
            Canvas.DisplaySettings.ThemeDark = _dark;
        }

        // === ЖУРНАЛ: открепление в отдельное окно (3.3б — док по умолчанию) =============
        private void FloatJournal()
        {
            if (_journalFloated)
            {
                // вернуть в нижний док
                _journalFloatWindow?.Close();
                _journalFloatWindow = null;
                Window.JournalList.ItemsSource = _journal;
                Window.JournalBox.Visibility = Visibility.Visible;
                Window.JournalFloatBtn.Content = "Открепить";
                _journalFloated = false;
                return;
            }
            _journalFloated = true;
            Window.JournalBox.Visibility = Visibility.Collapsed;
            var floatList = new ListBox
            {
                ItemsSource = _journal,
                Background = Window.JournalList.Background,
                FontFamily = new System.Windows.Media.FontFamily("Consolas"),
                FontSize = 11,
                BorderBrush = Window.JournalList.BorderBrush,
            };
            var tmpl = Window.JournalList.ItemTemplate;
            var style = Window.JournalList.ItemContainerStyle;
            floatList.ItemTemplate = tmpl;
            floatList.ItemContainerStyle = style;
            _journalFloatWindow = new Window
            {
                Title = "BUDcad 2.2 — Журнал (откреплён)",
                Content = floatList,
                Width = 760, Height = 420, Owner = Window,
            };
            _journalFloatWindow.Closed += (s, e) => { if (_journalFloated) { Window.JournalBox.Visibility = Visibility.Visible; Window.JournalList.ItemsSource = _journal; Window.JournalFloatBtn.Content = "Открепить"; _journalFloated = false; _journalFloatWindow = null; } };
            Window.JournalFloatBtn.Content = "Вернуть в док";
            _journalFloatWindow.Show();
        }

        // === ЖУРНАЛ (3.2: уровни INFO/EVT/WARN/ERR/ANOM/MARK) ==========================
        public void Log(string level, string message)
        {
            _journal.Add(new JournalEntry(level, message));
            while (_journal.Count > 4000) _journal.RemoveAt(0); // кольцо журнала (как Сп3/TASK_13)
            Logger.Write("WPF: " + message);
            Window.JournalList.ScrollIntoView(Window.JournalList.Items[Window.JournalList.Items.Count - 1]);
        }

        // === ТЕМЫ (W-3, 6.4): словарь WPF + палитра канвы из ОДНОГО palette.json (Ж14) =====
        private ResourceDictionary _themeDict;

        /// <summary>Смена темы: словарь WPF (цвет шрифта И фон) + палитра канвы/форм через
        /// ThemeManager + превью плиток сайдбара — оба читают ОДИН palette.json.
        /// Переключение без перезапуска.</summary>
        public void ApplyTheme(bool dark)
        {
            _dark = dark;
            ApplyWpfChrome(dark);
            Canvas.DisplaySettings.ThemeDark = dark;
            ThemeManager.SetDark(dark);
            RebuildPaletteTiles(); // превью плиток — в теме (как RefreshPalettePreviews WinForms)
            Canvas.Invalidate();
            Log("MARK", "Тема: " + (dark ? "тёмная" : "светлая") + " (цвет шрифта и фон меняются вместе)");
        }

        private void ApplyWpfChrome(bool dark)
        {
            // Словари тем — скомпилированные Page (BAML) сборки: LoadComponent, не файловый Source
            var dict = (ResourceDictionary)Application.LoadComponent(
                new Uri("Themes/Theme." + (dark ? "Dark" : "Light") + ".xaml", UriKind.Relative));
            var res = Application.Current.Resources;
            if (_themeDict != null) res.MergedDictionaries.Remove(_themeDict);
            _themeDict = dict;
            res.MergedDictionaries.Add(dict);
        }

        // === САЙДБАР (доставка 25.12): палитра объектов + запуск — паритет WinForms =======

        /// <summary>Те же 16 видов, что в AddPaletteItem WinForms-сайдбара (MainForm.BuildUi).</summary>
        private static readonly (ObjectKind kind, string title)[] PaletteKinds =
        {
            (ObjectKind.Tank, "Емкость"), (ObjectKind.Separator, "Сепаратор"), (ObjectKind.Reactor, "Реактор"),
            (ObjectKind.Pump, "Насос"), (ObjectKind.Compressor, "Компрессор"), (ObjectKind.Ejector, "Эжектор"),
            (ObjectKind.Column, "Колонна"), (ObjectKind.CalcTerminal, "Расч. терминал"),
            (ObjectKind.HeatExchanger, "Теплообменник"), (ObjectKind.Cooler, "Охладитель"), (ObjectKind.Heater, "Нагреватель"),
            (ObjectKind.Node, "Узел"), (ObjectKind.TerminalPoint, "Крайняя точка"), (ObjectKind.Furnace, "Печь"),
            (ObjectKind.Sensor, "Датчик"), (ObjectKind.Controller, "Регулятор"),
        };

        /// <summary>Плитки палитры: превью — ТЕ ЖЕ рендеры Canvas.GetObjectPreview (render-to-
        /// texture по kind × тема), что и плитки WinForms-сайдбара. Двойной клик — добавить
        /// объект; drag — перетащить на канву (доставка 26.12: УПРАВЛЯЕМЫЙ драг WPF —
        /// захват мыши + «призрак», бросок в те же Canvas.DiagAddObject/Unproject, что и
        /// OLE-дроп WinForms-плиток; от OLE-интеропа WPF→WindowsFormsHost не зависит).
        /// Перестраивается при смене темы.</summary>
        private void RebuildPaletteTiles()
        {
            var host = Window.SidebarPalette;
            host.Children.Clear();
            foreach (var (kind, title) in PaletteKinds)
            {
                System.Windows.Media.ImageSource preview = null;
                try { preview = ToImageSource(Canvas.GetObjectPreview(kind, ThemeManager.CurrentDark)); }
                catch (Exception exPrev) { Log("WARN", "ПАЛИТРА: превью объекта не отрендерено — " + exPrev.Message); }
                var tile = new Button { ToolTip = title + " — двойной клик: добавить, drag: перетащить на канву" };
                tile.Style = (Style)Window.FindResource("SidebarTile");
                var sp = new StackPanel();
                if (preview != null)
                    sp.Children.Add(new System.Windows.Controls.Image
                    { Source = preview, Width = 52, Height = 52, Stretch = Stretch.Uniform });
                sp.Children.Add(new TextBlock
                {
                    Text = title, FontSize = 10.5, TextAlignment = TextAlignment.Center,
                    TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 2, 2, 0)
                });
                tile.Content = sp;
                string kindName = kind.ToString();
                // Доставка 26.12 (первопричина «из панели не ставятся аппараты»): WPF Button
                // гасит MouseLeftButtonDown своим класс-обработчиком (ButtonBase помечает
                // событие Handled — подписчики tile.MouseLeftButtonDown НЕ вызывались,
                // драг/двойной клик плитки были мертвы). Туннельные PREVIEW-события
                // приходят ДО класс-обработчика кнопки — перенос работает всегда.
                tile.PreviewMouseLeftButtonDown += (s, e) =>
                {
                    _tileDragStart = e.GetPosition(tile);
                    _tileDragKind = kind;      // доставка 26.12: вооружён перенос плитки
                    _tileDragArmed = true;
                    if (e.ClickCount == 2) { ExecuteCommand("object.add." + kindName); e.Handled = true; _tileDragArmed = false; }
                };
                tile.PreviewMouseMove += (s, e) =>
                {
                    if (_tileDragging)
                    {
                        MoveGhost(e.GetPosition(Window.DragGhostLayer)); // призрак следует за курсором
                        return;
                    }
                    if (!_tileDragArmed || e.LeftButton != MouseButtonState.Pressed) return;
                    var pos = e.GetPosition(tile);
                    if (Math.Abs(pos.X - _tileDragStart.X) > SystemParameters.MinimumHorizontalDragDistance ||
                        Math.Abs(pos.Y - _tileDragStart.Y) > SystemParameters.MinimumVerticalDragDistance)
                        StartTileDrag(tile, kind, title, preview);
                };
                tile.PreviewMouseLeftButtonUp += (s, e) =>
                {
                    if (_tileDragging) DropTileDrag(e);
                    _tileDragArmed = false;
                };
                tile.LostMouseCapture += (s, e) => { if (_tileDragging) EndTileDrag(); };
                host.Children.Add(tile);
            }
        }

        // === Доставка 26.12: УПРАВЛЯЕМЫЙ ДРАГ ПЛИТКИ (без OLE) ===========================
        // Плитка захватывает мышь (Mouse.Capture) — события продолжают поступать ей на
        // ВСЁМ окне; «призрак» (DragGhost поверх рабочей области) следует за курсором;
        // отпускание над хостом канвы → КЛИЕНТСКИЕ координаты канвы → Canvas.DiagAddObject
        // (тот же единый путь создания объекта, что у дропа WinForms и DIAG-кнопки).
        // Esc — отмена. Блокировка как у OnDragDrop канвы: EditingLocked → отказ.
        private void StartTileDrag(Button tile, ObjectKind kind, string title,
            System.Windows.Media.ImageSource preview)
        {
            try { tile.CaptureMouse(); } catch { /* захвата нет — события всё равно приходят плитке */ }
            _tileDragging = true;
            try
            {
                Window.DragGhostIcon.Source = preview;
                Window.DragGhostLabel.Text = title;
                Window.DragGhost.Visibility = Visibility.Visible;
                MoveGhost(Mouse.GetPosition(Window.DragGhostLayer));
                Window.Cursor = Cursors.Hand;
            }
            catch (Exception exGhost) { Log("WARN", "ПАЛИТРА: призрак перетаскивания не показан — " + exGhost.Message); }
        }

        private void MoveGhost(System.Windows.Point p)
        {
            System.Windows.Controls.Canvas.SetLeft(Window.DragGhost, p.X + 16); // WPF-Canvas (не CanvasControl канвы)
            System.Windows.Controls.Canvas.SetTop(Window.DragGhost, p.Y + 16);
        }

        private void DropTileDrag(System.Windows.Input.MouseButtonEventArgs e)
        {
            var kind = _tileDragKind;
            EndTileDrag();
            var hp = e.GetPosition(Window.Host); // координаты внутри хоста канвы
            if (hp.X < 0 || hp.Y < 0 || hp.X > Window.Host.ActualWidth || hp.Y > Window.Host.ActualHeight) return;
            if (Canvas.EditingLocked)
            {
                Log("WARN", "Симуляция/расчёт запущены — добавление объектов заблокировано");
                return;
            }
            try
            {
                // экранная точка хоста → клиентская точка канвы (WinForms): те же
                // преобразования, что OnDragDrop канвы делает с drgevent.X/Y
                var screen = Window.Host.PointToScreen(hp);
                var client = Canvas.PointToClient(new System.Drawing.Point((int)screen.X, (int)screen.Y));
                Canvas.DiagAddObject(kind, client, "wpf-sidebar");
                Log("EVT", "Палитра → канва: добавлен объект " + kind);
                SessionLog.Action("Добавлен объект drag&drop-ом из сайдбара: " + kind + " (WPF)");
                UpdateStatusCounts();
            }
            catch (Exception exDrop) { Log("ERR", "ПАЛИТРА: перенос на канву не выполнен — " + exDrop.Message); }
        }

        private void EndTileDrag()
        {
            _tileDragging = false;
            _tileDragArmed = false;
            try
            {
                Window.DragGhost.Visibility = Visibility.Collapsed;
                Window.Cursor = null;
            }
            catch { /* окно уже закрыто */ }
        }

        /// <summary>Иконки-СИМВОЛЫ кнопок сайдбара (доставка 26.12: «раньше были символы —
        /// пуск, рецикл и т.п.»): ТЕ ЖЕ рендеры SidebarIcons.Get(key, 40), что у
        /// IconSideButton WinForms-сайдбара; Tag кнопки в XAML = ключ иконки, смысл — в тултипе.</summary>
        private void ApplySidebarIcons()
        {
            ApplySidebarIcons(Window.SidebarHost);
        }

        private void ApplySidebarIcons(System.Windows.DependencyObject root)
        {
            int children = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < children; i++)
            {
                var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
                if (child is System.Windows.Controls.Button b && b.Tag is string iconKey && IsSidebarIconButton(b))
                    SetSidebarIcon(b, iconKey);
                else
                    ApplySidebarIcons(child);
            }
        }

        private System.Windows.Style _sidebarIconBtnStyle;
        private bool _sidebarIconStyleResolved;

        /// <summary>Кнопка сайдбара с иконкой: стиль SidebarIconBtn из ресурсов (поиск через TryFindResource).</summary>
        private bool IsSidebarIconButton(System.Windows.Controls.Button b)
        {
            if (!_sidebarIconStyleResolved)
            {
                _sidebarIconStyleResolved = true;
                _sidebarIconBtnStyle = Window.TryFindResource("SidebarIconBtn") as System.Windows.Style;
            }
            return _sidebarIconBtnStyle == null || ReferenceEquals(b.Style, _sidebarIconBtnStyle);
        }

        private readonly Dictionary<System.Windows.Controls.Button, string> _sidebarIconKeys = new Dictionary<System.Windows.Controls.Button, string>();

        /// <summary>Поставить кнопке сайдбара иконку-символ (SidebarIcons, 40×40).</summary>
        private void SetSidebarIcon(System.Windows.Controls.Button b, string iconKey)
        {
            try
            {
                // Повторный вызов (Loaded, переключение симуляции) с тем же ключом — не пересоздаём картинку
                if (b.Content is System.Windows.Controls.Image && _sidebarIconKeys.TryGetValue(b, out var curKey) && curKey == iconKey) return;
                b.Content = new System.Windows.Controls.Image
                { Source = ToImageSource(SidebarIcons.Get(iconKey, 40)), Width = 40, Height = 40, Stretch = Stretch.Uniform };
                _sidebarIconKeys[b] = iconKey;
            }
            catch (Exception exIcon) { Log("WARN", "САЙДБАР: иконка «" + iconKey + "» не отрендерена — " + exIcon.Message); }
        }

        /// <summary>Bitmap (GDI+) → ImageSource (WPF): копия пикселей, HBITMAP освобождается.</summary>
        private static System.Windows.Media.ImageSource ToImageSource(System.Drawing.Bitmap bmp)
        {
            IntPtr h = bmp.GetHbitmap();
            try
            {
                return System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(
                    h, IntPtr.Zero, Int32Rect.Empty,
                    System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
            }
            finally { DeleteObject(h); }
        }

        [System.Runtime.InteropServices.DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr hObject);

        /// <summary>Скрыть/показать панель объектов («‹» в шапке сайдбара).</summary>
        private void ToggleSidebar()
        {
            bool show = Window.SidebarHost.Visibility != Visibility.Visible;
            Window.SidebarHost.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            Window.SidebarSplitter.Visibility = Window.SidebarHost.Visibility;
            Window.SidebarCol.Width = show ? new GridLength(280) : new GridLength(0);
            Log("INFO", "Панель объектов: " + (show ? "показана" : "скрыта"));
        }

        // === ЕДИНАЯ ТОЧКА КОМАНД (Ж12) ==================================================
        public void ExecuteCommand(string key)
        {
            try { ExecuteCore(key); }
            catch (Exception ex) { Log("ERR", "Команда " + key + ": " + ex.Message); }
        }

        private void ExecuteCore(string key)
        {
            switch (key)
            {
                // ---- Файл ------------------------------------------------------------------
                case "scene.new":
                {
                    if (_simRunning) StopSimulation("новый проект");
                    var r = Dispatch("scene.new", "{}");
                    if (r.ok) { Canvas.Invalidate(); UpdateStatusCounts(); Log("EVT", "Новый проект: сцена очищена"); SessionLog.Action("Новый проект (WPF)"); }
                    break;
                }
                case "scene.save":
                {
                    var dlg = new Microsoft.Win32.SaveFileDialog { Filter = "Проект BUDcad (*.budproj)|*.budproj", FileName = "схема.budproj" };
                    if (dlg.ShowDialog(Window) != true) return;
                    var r = Dispatch("scene.save", "{\"path\":" + JsonSerializer.Serialize(dlg.FileName) + "}");
                    if (r.ok) { Log("EVT", "Проект сохранён: " + dlg.FileName); SessionLog.Action("Проект сохранён: " + dlg.FileName); }
                    else Log("ERR", "Сохранение: " + (r.error?.message ?? "?"));
                    break;
                }
                case "scene.load":
                {
                    var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "Проект BUDcad (*.budproj)|*.budproj|Все файлы|*.*" };
                    if (dlg.ShowDialog(Window) != true) return;
                    var r = Dispatch("scene.load", "{\"path\":" + JsonSerializer.Serialize(dlg.FileName) + "}");
                    if (r.ok)
                    {
                        _simState = new SimulationState();
                        _scene.State = _simState;
                        Canvas.Invalidate(); UpdateStatusCounts();
                        Log("EVT", "Проект загружен: " + dlg.FileName + " (объектов " + Canvas.Objects.Count + ", связей " + Canvas.Connections.Count + ")");
                        SessionLog.Action("Проект загружен: " + dlg.FileName);
                    }
                    else Log("ERR", "Загрузка: " + (r.error?.message ?? "?"));
                    break;
                }
                case "schema.check":
                {
                    var errors = ValidateProjectForCalc();
                    var warnings = new List<string>();
                    foreach (var o in Canvas.Objects)
                    {
                        if (!Canvas.Connections.Any(c => c.FromId == o.Id || c.ToId == o.Id)) continue;
                        if (!o.IsValidForCalc()) warnings.Add($"Объект «{o.Name}»: не заданы все параметры.");
                    }
                    if (errors.Count == 0 && warnings.Count == 0) { Log("INFO", "Проверка схемы: ошибок и предупреждений нет"); break; }
                    foreach (var e in errors) Log("WARN", "Проверка схемы ОШИБКА: " + e);
                    foreach (var w in warnings) Log("WARN", "Проверка схемы: " + w);
                    break;
                }
                case "report.word":
                {
                    if (Canvas.Objects.Count == 0) { Log("WARN", "Схема пуста — отчёт нечего строить"); break; }
                    var dlg = new Microsoft.Win32.SaveFileDialog { Filter = "Документ Word (*.docx)|*.docx", FileName = "BUDcad_отчёт.docx" };
                    if (dlg.ShowDialog(Window) != true) return;
                    try
                    {
                        using (var bmp = Canvas.RenderToBitmap(2))
                            ReportBuilder.WriteDocx(dlg.FileName, bmp, Canvas.Objects, Canvas.Connections, Canvas.HydraulicResult);
                        Log("EVT", "Отчёт Word: " + dlg.FileName);
                    }
                    catch (Exception ex) { Log("ERR", "Отчёт Word: " + ex.Message); }
                    break;
                }
                case "export.dxf": case "export.svg": case "export.pdf":
                {
                    var fmt = key.Split('.')[1]; // dxf/svg/pdf — тот же вызов, что MainForm.ExportCad
                    if (Canvas.Objects.Count == 0) { Log("WARN", "Схема пуста — экспортировать нечего"); break; }
                    var dlg = new Microsoft.Win32.SaveFileDialog { Filter = fmt.ToUpper() + " (*." + fmt + ")|*." + fmt, FileName = "scheme." + fmt };
                    if (dlg.ShowDialog(Window) != true) return;
                    try
                    {
                        var scene = CadExporter.BuildScene(Canvas);
                        if (fmt == "pdf") CadExporter.SavePdf(scene, dlg.FileName);
                        else if (fmt == "dxf") CadExporter.SaveDxf(scene, dlg.FileName);
                        else if (fmt == "svg") CadExporter.SaveSvg(scene, dlg.FileName, true);
                        Log("EVT", "Экспорт " + fmt.ToUpperInvariant() + ": " + dlg.FileName);
                    }
                    catch (Exception ex) { Log("ERR", "Экспорт: " + ex.Message); }
                    break;
                }
                case "export.png2x":
                {
                    if (Canvas.Objects.Count == 0) { Log("WARN", "Схема пуста — экспортировать нечего"); break; }
                    var dlg = new Microsoft.Win32.SaveFileDialog { Filter = "PNG (растровый 2×)|*.png", FileName = "схема_2x.png" };
                    if (dlg.ShowDialog(Window) != true) return;
                    try { using (var bmp = Canvas.RenderToBitmap(2)) bmp.Save(dlg.FileName, System.Drawing.Imaging.ImageFormat.Png); Log("EVT", "Экспорт PNG 2×: " + dlg.FileName); }
                    catch (Exception ex) { Log("ERR", "Экспорт PNG: " + ex.Message); }
                    break;
                }
                case "export.png4x":
                {
                    if (Canvas.Objects.Count == 0) { Log("WARN", "Схема пуста — экспортировать нечего"); break; }
                    var dlg = new Microsoft.Win32.SaveFileDialog { Filter = "PNG (векторный, 4×)|*.png", FileName = "схема_skia_4x.png" };
                    if (dlg.ShowDialog(Window) != true) return;
                    var scene = CadExporter.BuildScene(Canvas);
                    string err = SkiaRenderer.TryRenderToPng(scene, 4, dlg.FileName, true);
                    if (err == null) Log("EVT", "Экспорт PNG (Skia, 4×): " + dlg.FileName);
                    else Log("ERR", "Экспорт PNG 4×: " + err);
                    break;
                }
                case "db.save":
                {
                    try
                    {
                        using (var f = new DatabaseProjectForm(true))
                        {
                            if (ShowWinFormsDialog(f) != System.Windows.Forms.DialogResult.OK) return;
                            var store = ProjectStores.Sqlite();
                            store.Save(BuildProjectData(), f.ProjectName);
                            Log("EVT", "Проект сохранён в базу данных (" + store.DisplayName + "): " + f.ProjectName);
                        }
                    }
                    catch (Exception ex) { Log("ERR", "ОШИБКА БД: " + ex.Message); }
                    break;
                }
                case "db.load":
                {
                    try
                    {
                        using (var f = new DatabaseProjectForm(false))
                        {
                            if (ShowWinFormsDialog(f) != System.Windows.Forms.DialogResult.OK) return;
                            var store = ProjectStores.Sqlite();
                            var data = store.Load(f.SelectedProjectId);
                            LoadProjectData(data);
                            Log("EVT", "Проект загружен из базы данных (" + store.DisplayName + "), id=" + f.SelectedProjectId);
                        }
                    }
                    catch (Exception ex) { Log("ERR", "ОШИБКА БД: " + ex.Message); }
                    break;
                }
                case "scene.clear":
                {
                    ExecuteCommand("scene.new");
                    break;
                }
                case "app.exit": Window.Close(); break;

                // ---- Объекты: object.add через dispatch ------------------------------------
                case "object.add.Tank": case "object.add.Pump": case "object.add.Separator":
                case "object.add.Node": case "object.add.TerminalPoint": case "object.add.Furnace":
                case "object.add.HeatExchanger": case "object.add.Reactor": case "object.add.Cooler":
                case "object.add.Heater": case "object.add.Sensor": case "object.add.Controller":
                {
                    AddObject(key.Substring("object.add.".Length));
                    break;
                }

                // ---- Вид -------------------------------------------------------------------
                case "view.rotateLeft": Canvas.RotateAround(new System.Drawing.Point(Canvas.Width / 2, Canvas.Height / 2), -Math.PI / 18); break;
                case "view.rotateRight": Canvas.RotateAround(new System.Drawing.Point(Canvas.Width / 2, Canvas.Height / 2), Math.PI / 18); break;
                case "view.reset": Canvas.ResetView(); break;
                case "view.fit": Canvas.FitAllObjects(); break;
                case "view.inspector": ToggleInspector(); break;
                case "view.sidebar": ToggleSidebar(); break;
                case "view.displaySettings":
                {
                    // тот же путь, что MainForm.ShowDisplaySettings: тема канвы/форм — через ОК диалога.
                    // Диалог перекрашивается ДО показа (idle-хука в WPF-цикле нет — см. _themeWatchdog).
                    using (var f = new DisplaySettingsForm(Canvas.DisplaySettings))
                    {
                        ThemeManager.ApplyFormTheme(f);
                        if (ShowWinFormsDialog(f) == System.Windows.Forms.DialogResult.OK)
                        {
                            Canvas.DisplaySettings = f.Settings;
                            ApplyTheme(f.Settings.ThemeDark); // словарь WPF + канва + плитки (W-3 6.4, без перезапуска)
                            Logger.Write($"НАСТРОЙКИ ОК (WPF): тёмная={f.Settings.ThemeDark}");
                        }
                    }
                    break;
                }
                case "view.charts":
                {
                    var charts = new SensorChartDockForm(Canvas);
                    ThemeManager.ApplyFormTheme(charts); // тёмная тема WinForms-окна — до показа (Р-7)
                    charts.Show(new Win32WindowAdapter(new WindowInteropHelper(Window).Handle));
                    break;
                }
                case "view.fieldColor":
                {
                    using (var dlg = new System.Windows.Forms.ColorDialog { FullOpen = true, Color = Canvas.BackgroundColor })
                        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK) { Canvas.BackgroundColor = dlg.Color; Canvas.GradientBackground = true; Canvas.Invalidate(); Log("EVT", "Цвет поля изменён"); }
                    break;
                }
                case "view.diagPanel":
                {
                    Log("MARK", "Диагностическая панель DIAG — переносится в W-2 П6б; сейчас доступна в WinForms-оболочке");
                    break;
                }
                case "view.diagSeparator":
                {
                    Canvas.DiagAddObject(ObjectKind.Separator, new System.Drawing.Point(Canvas.Width / 2, Canvas.Height / 2), "WPF-DIAG-кнопка");
                    Log("EVT", "DIAG: программная установка сепаратора в центр канвы (без drag-and-drop)");
                    break;
                }
                case "view.esc":
                {
                    if (Canvas.LinkModeEnabled) { Canvas.LinkModeEnabled = false; Log("INFO", "Режим связи выключен"); }
                    break;
                }
                case "journal.float": FloatJournal(); break;
                case "journal.clear": _journal.Clear(); break;

                // ---- Действия ---------------------------------------------------------------
                case "actions.undo": Canvas.Undo(); Log("INFO", "Отменить"); break;
                case "actions.redo": Canvas.Redo(); Log("INFO", "Вернуть"); break;
                case "actions.link":
                {
                    bool on = !Canvas.LinkModeEnabled;
                    Canvas.LinkModeEnabled = on;
                    if (on) Canvas.ClearSelection();
                    Log("INFO", on ? "Режим связи: клик по кубу-штуцеру А, затем по кубу-штуцеру Б. Esc — выход." : "Режим связи выключен");
                    break;
                }
                case "actions.delete": DeleteSelected(); break;

                // ---- Расчёт -----------------------------------------------------------------
                case "calc.hydraulics": RunHydraulics(); break;
                case "sim.toggle": ToggleSimulation(); break;
                case "sim.pause": ToggleSimPause(); break;
                case "calc.settings":
                {
                    using (var f = new HydraulicsSettingsForm(_hydData))
                        if (ShowWinFormsDialog(f) == System.Windows.Forms.DialogResult.OK)
                        {
                            _hydSettings.MaxIterations = Math.Max(500, _hydData.MaxNewtonIterations);
                            _hydSettings.Tolerance = _hydData.ConvergenceTolerance;
                            _hydSettings.AmbientTemperature = _hydData.AmbientTemperature;
                            _hydSettings.UseLocalResistance = _hydData.UseLocalResistance;
                            _hydSettings.UsePR = _hydData.UsePR;
                            _hydSettings.DynamicCapacity = _hydData.DynamicCapacity;
                            _hydSettings.ReffMax = SimTickProfile.EffectiveReffMax(_hydData.ReffMax);
                            Log("INFO", "Настройки расчёта: итераций " + _hydSettings.MaxIterations + ", допуск " + _hydSettings.Tolerance + ", PR EOS: " + (_hydSettings.UsePR ? "вкл" : "выкл"));
                        }
                    break;
                }
                case "calc.results": ShowResults(); break;
                case "calc.csv": ExportResultsCsv(); break;
                case "calc.pinch": case "calc.pinchGrid":
                {
                    // Пинч-вкладка/сетчатая — перенос W-2 П6б; до паритета — WinForms-оболочка.
                    Log("MARK", "Пинч-анализ: вкладка переносится в W-2 П6б; сейчас доступна в WinForms-оболочке (--winforms)");
                    break;
                }
                case "calc.flash":
                {
                    if (_selected == null) { Log("WARN", "Сначала выберите объект — испарение считается по его составу"); break; }
                    using (var f = new FlashForm(_selected, Canvas.HydraulicResult))
                        if (ShowWinFormsDialog(f) == System.Windows.Forms.DialogResult.OK && f.Result != null)
                            Log("EVT", "Флэш сохранён для " + _selected.Name + ": β=" + f.Result.Beta.ToString("0.###"));
                    break;
                }
                case "calc.reset":
                {
                    _simState = new SimulationState();
                    Canvas.HydraulicResult = null;
                    Canvas.Invalidate();
                    Log("INFO", "Расчёт сброшен");
                    break;
                }
                case "calc.components":
                {
                    using (var f = new ComponentLibraryForm())
                        ShowWinFormsDialog(f);
                    break;
                }
                case "calc.digitalTwin":
                {
                    using (var f = new DigitalTwinForm(Canvas, _digitalTwinData, _digitalTwin))
                    {
                        ShowWinFormsDialog(f);
                        Log("INFO", "Digital Twin: маппингов " + _digitalTwinData.Mappings.Count + ", OPC " + (_digitalTwin.OpcConnected ? "подключён" : "нет") + ", Modbus " + (_digitalTwin.ModbusConnected ? "подключён" : "нет"));
                    }
                    break;
                }

                // ---- Справка ----------------------------------------------------------------
                case "help.about":
                    MessageBox.Show(Window, "BUDcad 2.2 — технологические схемы\nОболочка WPF (этап W-1)\n" + MainForm.AppVersionStamp, "О программе BUDcad 2.2", MessageBoxButton.OK, MessageBoxImage.Information);
                    break;

                // ---- свойства объектов/связей (двойной клик по объекту) ----------------------
                case "edit.properties":
                {
                    if (_selectedConn != null)
                    {
                        using (var f = new ConnectionPropertiesForm(_selectedConn, Canvas))
                            if (ShowWinFormsDialog(f) == System.Windows.Forms.DialogResult.OK) Canvas.Invalidate();
                    }
                    else if (_selected != null)
                    {
                        // Reuse the already open properties window of the same object instead of stacking copies.
                        if (_propForm != null && !_propForm.IsDisposed && _propFormObjId == _selected.Id)
                        {
                            _propForm.Activate();
                        }
                        else
                        {
                            if (_propForm != null && !_propForm.IsDisposed) _propForm.Close();
                            var f = new ObjectPropertiesForm(_selected, Canvas);
                            ThemeManager.ApplyFormTheme(f); // тёмная тема WinForms-окна — до показа (Р-7)
                            PlaceBesideObject(f, _selected); // окно свойств — рядом с объектом на канве, не в углу экрана
                            _propForm = f;
                            _propFormObjId = _selected.Id;
                            f.FormClosed += (s, ev) => { if (ReferenceEquals(_propForm, f)) { _propForm = null; _propFormObjId = -1; } };
                            f.Show(new Win32WindowAdapter(new WindowInteropHelper(Window).Handle));
                        }
                    }
                    break;
                }

                // ---- W-2 П1: карты/составы/порты — WPF-окна ----------------------------------
                case "win.nozzleMap":
                {
                    if (_selected == null) { Log("WARN", "Сначала выберите объект"); break; }
                    var w = new NozzleMapWindow(_selected, Canvas.Connections, Canvas.Objects) { Owner = Window };
                    w.Show();
                    break;
                }
                case "win.phaseComposition":
                {
                    if (_selected == null) { Log("WARN", "Сначала выберите объект"); break; }
                    var w = new PhaseCompositionWindow(_selected) { Owner = Window };
                    w.ShowDialog();
                    Canvas.Invalidate();
                    break;
                }

                default: Log("WARN", "Неизвестная команда оболочки: " + key); break;
            }
        }

        // === dispatch: исполнить команду над ЖИВОЙ сценой (Ж12) =========================
        private BudcadApiResponse Dispatch(string command, string jsonArgs)
        {
            var args = JsonDocument.Parse(string.IsNullOrEmpty(jsonArgs) ? "{}" : jsonArgs).RootElement.Clone();
            return BudcadCommandDispatch.Execute(_scene, command, args);
        }

        // === объект: тот же путь, что MainForm.AddObject (w35: конечный центр вида) =====
        private void AddObject(string kindName)
        {
            if (!Enum.TryParse<ObjectKind>(kindName, out var kind)) { Log("ERR", "Неизвестный тип: " + kindName); return; }
            if (Canvas.EditingLocked) { Log("WARN", "Симуляция/расчёт запущены — добавление объектов заблокировано"); return; }
            var center = Canvas.ViewCenterWorld;
            float cx = float.IsFinite(center.X) ? Math.Max(-2000f, Math.Min(2000f, center.X)) : 0f;
            float cy = float.IsFinite(center.Y) ? Math.Max(-2000f, Math.Min(2000f, center.Y)) : 0f;
            var o = new SceneObject { Kind = kind, X = cx + (float)((_random.NextDouble() - 0.5) * 4), Y = cy + (float)((_random.NextDouble() - 0.5) * 4), SizeLevel = 2 };
            o.FillColor = SceneObject.DefaultFill(kind);
            o.Name = SceneObject.NextUniqueName(SceneObject.NextName(kind), Canvas.Objects);
            o.Label = o.Name;
            o.EnsureDefaultNozzles();
            Canvas.PushUndoState();
            Canvas.Objects.Add(o);
            Canvas.SelectObject(o);
            Canvas.MarkSpawn(o);
            Log("EVT", "Добавлен объект: " + o.Name + (o.Nozzles.Count > 0 ? " (штуцеров: " + o.Nozzles.Count + ")" : ""));
            SessionLog.Action("Добавлен объект: " + o.Kind + " «" + o.Name + "» (WPF)");
            Canvas.NotifySceneChanged();
        }

        private void DeleteSelected()
        {
            if (Canvas.EditingLocked) { Log("WARN", "Симуляция/расчёт запущены — удаление заблокировано"); return; }
            if (_selectedConn != null)
            {
                Canvas.PushUndoState();
                string nm = _selectedConn.Name;
                Canvas.Connections.Remove(_selectedConn);
                _selectedConn = null;
                Canvas.SelectedConnection = null;
                Canvas.Invalidate();
                Log("EVT", "Связь удалена: " + nm);
                Canvas.NotifySceneChanged();
                return;
            }
            if (_selected == null) return;
            Canvas.PushUndoState();
            var targets = Canvas.SelectedObjects.Where(o => o != null).Distinct().ToList();
            if (targets.Count == 0) targets = new List<SceneObject> { _selected };
            int removed = 0, delCount = 0;
            foreach (var sel in targets)
            {
                removed += Canvas.Connections.RemoveAll(c => c.FromId == sel.Id || c.ToId == sel.Id);
                Canvas.Objects.Remove(sel);
                delCount++;
            }
            _selected = null;
            Canvas.ClearSelection();
            Log("EVT", $"Удалено объектов: {delCount} (связей снято: {removed})");
            Canvas.NotifySceneChanged();
        }

        // === ГИДРАВЛИКА: тот же вызов, что MainForm.RunHydraulics (математика 1:1) ======
        private void RunHydraulics()
        {
            if (_hydRunning) { Log("WARN", "ГИДРАВЛИКА: расчёт уже выполняется — запрос отклонён"); return; }
            if (_simRunning) { Log("WARN", "ГИДРАВЛИКА: заблокирована — сначала остановите симуляцию"); return; }
            if (Canvas.Objects.Count == 0) { Log("WARN", "Схема пуста — сначала добавьте объекты."); return; }
            var errors = ValidateProjectForCalc();
            if (errors.Count > 0) { foreach (var e in errors) Log("ERR", "ГИДРАВЛИКА валидация: " + e); return; }
            var invalidObjs = Canvas.Objects.Where(o => Canvas.Connections.Any(c => c.FromId == o.Id || c.ToId == o.Id) && !o.IsValidForCalc()).ToList();
            if (invalidObjs.Count > 0) { Log("WARN", "ГИДРАВЛИКА: не все параметры заданы: " + string.Join("; ", invalidObjs.Select(o => o.Name))); return; }

            FlashEngine.PreferPR = _hydSettings.UsePR;
            var objects = Canvas.Objects.Select(o => o.Clone()).ToList();
            var connections = Canvas.Connections.Select(c => c.Clone()).ToList();

            _hydRunning = true;
            Canvas.EditingLocked = true;
            System.Windows.Input.Mouse.OverrideCursor = System.Windows.Input.Cursors.Wait;
            Log("INFO", "Гидравлический расчёт запущен…");
            System.Threading.Tasks.Task<HydraulicResult> calcTask = System.Threading.Tasks.Task.Run(() => HydraulicEngine.Calculate(objects, connections, _hydSettings));
            calcTask.ContinueWith(t =>
            {
                    System.Windows.Input.Mouse.OverrideCursor = null;
                    _hydRunning = false;
                    Canvas.EditingLocked = _simRunning;
                    if (t.IsFaulted) { var ex = t.Exception?.GetBaseException() ?? new Exception("неизвестная ошибка"); Log("ERR", "ОШИБКА гидравлики: " + ex.Message); return; }
                    var result = t.Result;
                    Canvas.HydraulicResult = result;
                    SessionLog.HydraulicsResult(result);
                    SyncDynamicFromCopies(objects, connections);
                    foreach (var e in result.Errors) Log("ERR", "ГИДРАВЛИКА ОШИБКА: " + e);
                    foreach (var w in result.Warnings) Log("WARN", "ГИДРАВЛИКА: " + w);
                    Log("MARK", result.Converged ? $"Гидравлический расчёт сошёлся за {result.Iterations} итераций" : "ГИДРАВЛИКА: расчёт не сошёлся");
                    Canvas.Invalidate();
                    UpdateStatusCounts();
                }, System.Threading.Tasks.TaskScheduler.FromCurrentSynchronizationContext());
        }

        // === СИМУЛЯЦИЯ: тик — HydraulicEngine.SimulateTick (тот же вызов) ================
        private void ToggleSimulation()
        {
            if (_simRunning) StopSimulation("остановлена пользователем");
            else StartSimulation();
        }

        private void StartSimulation()
        {
            if (Canvas.Objects.Count == 0) { Log("WARN", "Схема пуста — сначала добавьте объекты."); return; }
            var errors = ValidateProjectForCalc();
            if (errors.Count > 0) { foreach (var e in errors) Log("ERR", "СИМУЛЯЦИЯ валидация: " + e); return; }
            _simRunning = true;
            _simPaused = false; // w20: каждая запуск сбрасывает паузу (как MainForm.StartSimulation)
            Canvas.EditingLocked = true;
            Dispatch("sim.start", "{}");
            _simTimer.Start();
            Log("EVT", "Симуляция запущена (тик " + _hydSettings.TimeStepSeconds.ToString("0.###") + " с)");
            Window.SimMenuItemHeader = "Остановить симуляцию";
            Window.SimSidebarHeader = "Остановить симуляцию";
            SetSidebarIcon(Window.SimSidebarBtn, "calc_stop"); // доставка 26.12: иконка-символ, как MainForm
            Window.PauseEnabled = true;
            Window.PauseSidebarHeader = "Пауза";
            SetSidebarIcon(Window.PauseSidebarBtn, "calc_pause");
        }

        private void StopSimulation(string reason)
        {
            _simRunning = false;
            _simPaused = false;
            _simTimer.Stop();
            Canvas.EditingLocked = _hydRunning;
            Dispatch("sim.stop", "{}");
            Log("MARK", "Симуляция остановлена: " + reason);
            Window.SimMenuItemHeader = "Запустить симуляцию";
            Window.SimSidebarHeader = "Запустить симуляцию";
            SetSidebarIcon(Window.SimSidebarBtn, "calc_play"); // доставка 26.12: иконка-символ
            Window.PauseEnabled = false;
            SetSidebarIcon(Window.PauseSidebarBtn, "calc_pause");
        }

        // === w20 (паритет MainForm.ToggleSimPause): пауза — СТОП-КАДР ==================
        // Тик-таймер останавливается, состояние/время НЕ идут — повторный клик продолжает.
        private void ToggleSimPause()
        {
            if (!_simRunning) { Log("WARN", "Пауза: симуляция не запущена"); return; }
            _simPaused = !_simPaused;
            if (_simPaused) _simTimer.Stop(); else _simTimer.Start();
            double tP = _simState.SimulationTime; int tickP = _simState.TickCount;
            Window.PauseSidebarHeader = _simPaused ? "Продолжить" : "Пауза";
            SetSidebarIcon(Window.PauseSidebarBtn, _simPaused ? "calc_play" : "calc_pause"); // как MainForm (w20/764)
            if (_simPaused)
                Log("MARK", "Симуляция на паузе (стоп-кадр): t = " + tP.ToString("0") + " с, тик " + tickP + ". Повторный клик — продолжение.");
            else
                Log("MARK", "Симуляция продолжена (t = " + tP.ToString("0") + " с, тик " + tickP + ")");
            UpdateStatusCounts();
        }

        private void OnSimTick()
        {
            try
            {
                // Один тик — HydraulicEngine.SimulateTick над живой сценой (тот же вход,
                // что у MainForm.OnSimTick через канал): Ж2 один писатель величины за тик.
                var result = HydraulicEngine.SimulateTick(Canvas.Objects, Canvas.Connections, _hydSettings, _simState, _hydSettings.TimeStepSeconds);
                Canvas.HydraulicResult = result;
                if (result.Errors.Count > 0)
                {
                    foreach (var e in result.Errors.Take(3)) Log("ERR", "СИМУЛЯЦИЯ ОШИБКА: " + e);
                    StopSimulation("остановлена по ошибке валидации");
                    return;
                }
                Canvas.Invalidate();
                UpdateStatusCounts();
            }
            catch (Exception ex) { Log("ERR", "ОШИБКА симуляции: " + ex.Message); StopSimulation("ошибка тика"); }
        }

        // === динамика копий → живая сцена (как MainForm.SyncDynamicFromCopies) ============
        private void SyncDynamicFromCopies(List<SceneObject> objects, List<SceneConnection> connections)
        {
            var byId = Canvas.Objects.Where(o => o != null).GroupBy(o => o.Id).ToDictionary(g => g.Key, g => g.First());
            foreach (var src in objects)
            {
                if (!byId.TryGetValue(src.Id, out var dst)) continue;
                dst.LiquidLevel = src.LiquidLevel; dst.WaterLevel = src.WaterLevel;
                dst.GasPressure = src.GasPressure; dst.Temperature = src.Temperature;
                dst.LiquidMass = src.LiquidMass; dst.WaterMass = src.WaterMass; dst.VaporMass = src.VaporMass;
            }
        }

        // === Валидация — та же логика, что MainForm.ValidateProjectForCalc ==============
        private List<string> ValidateProjectForCalc()
        {
            var errors = new List<string>();
            var dupObjs = Canvas.Objects.GroupBy(o => o.Id).Where(g => g.Count() > 1).ToList();
            foreach (var g in dupObjs) errors.Add($"Дубликат Id объекта {g.Key}.");
            var ids = Canvas.Objects.Select(o => o.Id).ToHashSet();
            foreach (var c in Canvas.Connections)
            {
                if (!ids.Contains(c.FromId) && !(c.FrozenFromX != 0 && c.FrozenFromY != 0)) errors.Add($"Связь «{c.Name}» ссылается на несуществующий объект А.");
                if (!ids.Contains(c.ToId) && !(c.FrozenToX != 0 && c.FrozenToY != 0)) errors.Add($"Связь «{c.Name}» ссылается на несуществующий объект Б.");
            }
            foreach (var o in Canvas.Objects)
            {
                if (o.Nozzles == null) continue;
                foreach (var nz in o.Nozzles)
                {
                    if (nz.MaxConnections == int.MaxValue) continue;
                    int cnt = Canvas.Connections.Count(c => (c.FromId == o.Id && c.FromNozzleId == nz.Id) || (c.ToId == o.Id && c.ToNozzleId == nz.Id));
                    if (cnt > nz.MaxConnections) errors.Add($"Штуцер «{nz.Name}» объекта «{o.Name}»: превышен лимит связей ({cnt} > {nz.MaxConnections}).");
                }
            }
            return errors;
        }

        // === Результаты/CSV: краткие сводки в журнале (полная панель — W-2 П6б) ========
        private void ShowResults()
        {
            var res = Canvas.HydraulicResult;
            if (res == null) { Log("WARN", "Нет результатов расчёта — выполните «Расчёт → Гидравлика»"); return; }
            var r = Dispatch("sim.state", "{}");
            if (r.ok)
            {
                Log("MARK", "Результаты: сошлось=" + res.Converged + ", итераций=" + res.Iterations + ", дисбаланс=" + res.MaxImbalance.ToString("0.######") + " м³/ч");
                Log("INFO", "Снимок состояния (sim.state) выведен в журнал");
            }
        }

        private void ExportResultsCsv()
        {
            var res = Canvas.HydraulicResult;
            if (res == null) { Log("WARN", "Нет результатов расчёта."); return; }
            var dlg = new Microsoft.Win32.SaveFileDialog { Filter = "CSV (Excel) (*.csv)|*.csv", FileName = "BUDcad_результаты.csv" };
            if (dlg.ShowDialog(Window) != true) return;
            try
            {
                string basePath = Path.ChangeExtension(dlg.FileName, null);
                var byId = Canvas.Objects.Where(o => o != null).GroupBy(o => o.Id).ToDictionary(k => k.Key, k => k.First());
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
                    new[] { "Связь", "Расход, м³/ч", "Плотность, кг/м³", "ΔP, бар", "Режим" },
                    res.Edges.Select(e =>
                    {
                        var c = Canvas.Connections.FirstOrDefault(cc => cc.Id == e.ConnId);
                        return new[] { c?.Name ?? e.ConnName, CsvNum(e.Q * 3600.0), CsvNum(e.Density), CsvNum(e.Dp / 1e5), "" };
                    }));
                Log("EVT", "Экспорт CSV: " + basePath + "_узлы.csv, " + basePath + "_связи.csv");
            }
            catch (Exception ex) { Log("ERR", "Экспорт CSV: " + ex.Message); }
        }

        private static string CsvNum(double v) => v.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture);

        private void WriteCsvFile(string path, string title, string[] header, IEnumerable<string[]> rows)
        {
            var sb = new StringBuilder();
            sb.AppendLine(title);
            sb.AppendLine(string.Join(";", header));
            foreach (var r in rows) sb.AppendLine(string.Join(";", r));
            File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
        }

        // === Инспектор Ctrl+1 (P4/PSR XLIX): панель свойств у края канвы =================
        private void ToggleInspector()
        {
            Window.InspectorHost.Visibility = Window.InspectorHost.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            Log("INFO", "Инспектор: " + (Window.InspectorHost.Visibility == Visibility.Visible ? "показан" : "скрыт"));
        }

        private void UpdateInspector()
        {
            if (_selected != null)
            {
                Window.InspectorTitle.Text = "Инспектор: " + _selected.Name;
                Window.InspectorBody.Text =
                    "Тип: " + _selected.Kind + Environment.NewLine +
                    "Давление: " + _selected.Pressure.ToString("0.###") + " бар" + Environment.NewLine +
                    "Температура: " + _selected.Temperature.ToString("0.###") + " °C" + Environment.NewLine +
                    "Уровень: " + _selected.LiquidLevel.ToString("0.###") + " м" + Environment.NewLine +
                    "Масса жидкости: " + _selected.LiquidMass.ToString("0.##") + " кг" + Environment.NewLine +
                    "Масса газа: " + _selected.VaporMass.ToString("0.##") + " кг";
            }
            else if (_selectedConn != null)
            {
                Window.InspectorTitle.Text = "Инспектор: связь " + _selectedConn.Name;
                Window.InspectorBody.Text =
                    "Длина: " + _selectedConn.Length.ToString("0.##") + " м" + Environment.NewLine +
                    "Диаметр: " + _selectedConn.Diameter.ToString("0.###") + " м";
            }
            else { Window.InspectorTitle.Text = "Инспектор"; Window.InspectorBody.Text = "Выберите объект или связь."; }
        }

        private void UpdateStatusCounts()
        {
            Window.StatusCounts.Text = "Объекты: " + Canvas.Objects.Count + " • Связи: " + Canvas.Connections.Count;
            string sim;
            if (_simRunning && _simPaused)
                sim = "ПАУЗА • стоп-кадр • t = " + _simState.SimulationTime.ToString("0") + " с • тик " + _simState.TickCount; // как _simLabel WinForms
            else if (_simRunning)
                sim = "СИМУЛЯЦИЯ t = " + _simState.SimulationTime.ToString("0") + " с • тик " + _simState.TickCount;
            else
                sim = _simState.TickCount > 0 ? "пауза/стоп (тиков " + _simState.TickCount + ")" : "ГОТОВ";
            Window.StatusSim.Text = sim;
            UpdateInspector();
        }

        // === Проект: сборка ProjectData (тот же минимальный маппинг, что BudcadApiScene.ToProjectData) ===
        private ProjectData BuildProjectData()
        {
            return _scene.ToProjectData();
        }

        private void LoadProjectData(ProjectData pd)
        {
            _scene.LoadFrom(pd);
            _simState = new SimulationState();
            _scene.State = _simState;
            Canvas.Invalidate();
            UpdateStatusCounts();
            Log("EVT", "Проект загружен из БД (объектов " + Canvas.Objects.Count + ")");
        }

        // === WinForms-диалоги переходного периода (W-2 П2–П6 перенесёт в XAML) ===========
        // Тема применяется ДО показа: в WPF-цикле WinForms Application.Idle не срабатывает,
        // и диалог открывался бы светлым в тёмной теме (замечание владельца 24.12).
        private System.Windows.Forms.DialogResult ShowWinFormsDialog(System.Windows.Forms.Form f)
        {
            ThemeManager.ApplyFormTheme(f);
            return ThemeManager.ShowDialogFade(f, new Win32WindowAdapter(new WindowInteropHelper(Window).Handle));
        }

        /// <summary>Поставить окно свойств рядом с объектом на канве: экранная точка объекта
        /// через Canvas.Project + PointToScreen; окно справа от объекта (слева, если не влезает),
        /// с клампом в рабочую область экрана — не открывается в левом верхнем углу.</summary>
        private void PlaceBesideObject(System.Windows.Forms.Form f, SceneObject obj)
        {
            try
            {
                var client = Canvas.Project(obj.X, obj.Y, 0);
                var screen = Canvas.PointToScreen(new System.Drawing.Point((int)client.X, (int)client.Y));
                var wa = System.Windows.Forms.Screen.FromPoint(screen).WorkingArea;
                int x = screen.X + 24;
                int y = screen.Y - f.Height / 2;
                if (x + f.Width > wa.Right) x = screen.X - f.Width - 24; // не влезает справа — ставим слева
                if (x < wa.Left) x = wa.Left;
                if (y < wa.Top) y = wa.Top;
                if (y + f.Height > wa.Bottom) y = wa.Bottom - f.Height;
                f.StartPosition = System.Windows.Forms.FormStartPosition.Manual;
                f.Location = new System.Drawing.Point(x, y);
            }
            catch (Exception exPos) { Log("WARN", "СВОЙСТВА: позиция окна у объекта не рассчитана — " + exPos.Message); }
        }

        private sealed class Win32WindowAdapter : System.Windows.Forms.IWin32Window
        {
            private readonly IntPtr _handle;
            public Win32WindowAdapter(IntPtr handle) { _handle = handle; }
            public IntPtr Handle { get { return _handle; } }
        }
    }
}
