

// ============================================================================
// W-1 (Ж12): code-behind главного окна. ТОЛЬКО привязка к WpfShell/данным —
// прямые обращения к движкам ядра в code-behind ЗАПРЕЩЕНЫ (проверка приёмки:
// grep по *.xaml.cs). Вся логика — в WpfShell (владелец команд — один).
// ============================================================================
using System.Windows.Input;

namespace TechScheme.Wpf
{
    public partial class MainWindow : System.Windows.Window
    {
        private readonly WpfShell _shell;

        public MainWindow()
        {
            InitializeComponent();
            _shell = new WpfShell(this);
        }

        /// <summary>Единственный обработчик всех команд XAML (меню/кнопки/хоткеи).</summary>
        private void OnShellCommand(object sender, ExecutedRoutedEventArgs e)
        {
            _shell.ExecuteCommand(e.Parameter as string);
        }

        /// <summary>Заголовок пункта «симуляция» (Запустить/Остановить) — обновляет оболочка.</summary>
        public string SimMenuItemHeader
        {
            set { Dispatcher.Invoke(() => SimMenuItem.Header = value); }
        }

        /// <summary>Доставка 25.12: подпись кнопки «симуляция» на сайдбаре (Запустить/Остановить).</summary>
        public string SimSidebarHeader
        {
            // Подпись — в тултип: Content кнопки занят иконкой (SetSidebarIcon), текстом его не затираем
            set { Dispatcher.Invoke(() => { SimSidebarBtn.ToolTip = value; System.Windows.Automation.AutomationProperties.SetName(SimSidebarBtn, value); }); }
        }

        /// <summary>Доступность кнопки «Пауза» (активна только при идущей симуляции, w20).</summary>
        public bool PauseEnabled
        {
            set { Dispatcher.Invoke(() => PauseSidebarBtn.IsEnabled = value); }
        }

        /// <summary>Подпись кнопки «Пауза/Продолжить» (стоп-кадр w20).</summary>
        public string PauseSidebarHeader
        {
            // Подпись — в тултип: Content кнопки занят иконкой (SetSidebarIcon)
            set { Dispatcher.Invoke(() => { PauseSidebarBtn.ToolTip = value; System.Windows.Automation.AutomationProperties.SetName(PauseSidebarBtn, value); }); }
        }
    }
}
