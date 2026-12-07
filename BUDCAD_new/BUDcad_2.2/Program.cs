
// Точка входа: глобальные обработчики исключений, логгер, форма активации, запуск главного окна.
// ============================================================================
using System;
using System.Windows.Forms;

namespace TechScheme
{
    internal static class Program
    {
        [STAThread]
        static void Main()
        {
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            Application.ThreadException += (s, e) =>
            {
                Logger.WriteException("UI-поток", e.Exception);
                // v32 (замечание п.1): «Ошибка при создании дескриптора окна» (Win32Exception 1400)
                // при «Отмене» в окнах состава — известная гонка WinForms DPI-scaling: RecreateHandle
                // на ComboBox при WM_DPICHANGED_*, когда хендл родителя уже уничтожен. Ошибка безвредна
                // (окно закрывается штатно), но каждый раз выводила диалог — теперь только лог.
                if (e.Exception is System.ComponentModel.Win32Exception winEx && winEx.NativeErrorCode == 1400
                    && (e.Exception.StackTrace ?? "").Contains("RecreateHandleCore"))
                {
                    return;
                }
                MessageBox.Show("Произошла ошибка:\n" + e.Exception.Message +
                    "\n\nПодробности в логе: " + Logger.FilePath,
                    "BUDcad 2.2", MessageBoxButtons.OK, MessageBoxIcon.Error);
            };
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            {
                Logger.WriteException("AppDomain", e.ExceptionObject as Exception);
            };

            Logger.Write("=== Запуск BUDcad 2.2 ===");
            PhysicalConstants.Load();
            SessionLog.BeginSession(MainForm.AppVersion); // v42: журнал сеанса тестирования

            // === БЛОК АКТИВАЦИИ =================================================
            using (var activationForm = new ActivationForm())
            {
                // Если пользователь закрыл форму крестиком, программа завершит работу
                if (activationForm.ShowDialog() != DialogResult.OK)
                {
                    return;
                }
            }
            // ====================================================================

            // Запускаем основную программу только после успешной активации
            Application.Run(new MainForm());
        }
    }
}
// ==============================================================================

// ==============================================================================

// ==============================================================================


