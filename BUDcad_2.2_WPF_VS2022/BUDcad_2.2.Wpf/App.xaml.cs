

// W-1 (ТЗ §4): точка входа WPF-оболочки. Канва — WindowsFormsHost (ЭТАЛОН до W-8/W-9).
// Активация — та же форма WinForms (одна истина лицензии), логика Program.Main сохранена.
// ============================================================================
using System;
using System.Windows;

namespace TechScheme.Wpf
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            // Инициализация WinForms-интеропа (WindowsFormsHost требует один раз на процесс):
            // те же вызовы, что Program.Main WinForms-оболочки (DPI-режим и визуальные стили).
            System.Windows.Forms.Application.SetHighDpiMode(System.Windows.Forms.HighDpiMode.PerMonitorV2);
            System.Windows.Forms.Application.EnableVisualStyles();
            System.Windows.Forms.Application.SetCompatibleTextRenderingDefault(false);

            Logger.Write("=== Запуск BUDcad_2.2.Wpf (W-1) ===");
            PhysicalConstants.Load();

            // === БЛОК АКТИВАЦИИ — тот же порядок, что Program.Main =====================
            using (var activationForm = new ActivationForm())
            {
                if (activationForm.ShowDialog() != System.Windows.Forms.DialogResult.OK)
                {
                    Shutdown(0);
                    return;
                }
            }
            // ==============================================================================
            // Доставка 25.12: РАНЬШЕ здесь создавался ВТОРОЙ WpfShell поверх уже созданного
            // в конструкторе MainWindow (двойные подписки событий канвы/двойной журнал).
            // Единственный владелец — конструктор MainWindow (Ж12).
            var main = new MainWindow();
            MainWindow = main;
            MainWindow.Show();
        }
    }
}
