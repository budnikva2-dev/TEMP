

// Точка входа: глобальные обработчики исключений, логгер, форма активации, запуск главного окна.
// ============================================================================
using System;
using System.Windows.Forms;

namespace TechScheme
{
    internal static class Program
    {
        /// <summary>v58.9.174 (ЗАДАЧА F): --api-token T — токен localhost-API (с --api-port).</summary>
        internal static string ApiTokenFromArgs(string[] args)
        {
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == "--api-token") return args[i + 1];
            return null;
        }

        [STAThread]
        static int Main()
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

            // v58.9.174 (ЗАДАЧА F, headless): --script / конвейер stdin — пакетный режим без UI
            // (тот же dispatch, что и API-сервер; ТЗ 5A: явное действие владельца — сам факт
            // запуска с ключом). Здесь же: --api-port N [--api-token T] — MainForm поднимет
            // localhost-сервер после старта UI.
            var cmdline = Environment.GetCommandLineArgs();
            bool hasScript = Array.Exists(cmdline, a => a == "--script");
            bool hasApiPort = Array.Exists(cmdline, a => a == "--api-port");
            if (hasScript)
            {
                try { return TechScheme.Api.BudcadHeadless.Run(cmdline); }
                catch (Exception exHeadless) { Logger.WriteException("headless", exHeadless); return 2; }
            }
            SessionLog.BeginSession(MainForm.AppVersion); // v42: журнал сеанса тестирования
            MainForm.ApiPortRequested = hasApiPort; // v58.9.174: MainForm поднимет localhost-API после старта
            MainForm.ApiTokenRequested = ApiTokenFromArgs(cmdline);

            // === БЛОК АКТИВАЦИИ =================================================
            using (var activationForm = new ActivationForm())
            {
                // Если пользователь закрыл форму крестиком, программа завершит работу
                if (activationForm.ShowDialog() != DialogResult.OK)
                {
                    return 0;
                }
            }
            // ====================================================================

            // Запускаем основную программу только после успешной активации
            Application.Run(new MainForm());
            return 0;
        }
    }
}
// ==============================================================================

// ==============================================================================

// ==============================================================================



