

// ============================================================================
// W-2 П1 (Ж12): выбор порта теплообменника (4) или насоса (2) — функциональность
// 1:1 с HeatExchangerPortsForm/PumpPortsForm (WinForms). Code-behind — только данные.
// ============================================================================
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using TechScheme;

namespace TechScheme.Wpf
{
    public partial class PortsPickWindow : Window
    {
        private readonly string[] _ids;
        private readonly RadioButton[] _rbs;

        /// <summary>Диалог: null = отмена, иначе выбранный id порта.</summary>
        public string SelectedPort { get; private set; }

        private PortsPickWindow(string title, string[] ids, Func<string, bool> isUsed)
        {
            InitializeComponent();
            Title = title;
            _ids = ids;
            _rbs = new RadioButton[ids.Length];
            int firstEnabled = -1;
            for (int i = 0; i < ids.Length; i++)
            {
                bool used = isUsed(ids[i]);
                if (!used && firstEnabled < 0) firstEnabled = i;
                var rb = new RadioButton
                {
                    Content = SceneObject.PortTitle(ids[i]) + (used ? "  (занято)" : ""),
                    IsEnabled = !used,
                    Height = 26,
                    Margin = new Thickness(4, 4, 0, 0),
                };
                _rbs[i] = rb;
                PortsPanel.Children.Add(rb);
            }
            if (firstEnabled >= 0) _rbs[firstEnabled].IsChecked = true;
        }

        private void OnOk(object sender, RoutedEventArgs e)
        {
            for (int i = 0; i < _rbs.Length; i++)
                if (_rbs[i].IsChecked == true) { SelectedPort = _ids[i]; break; }
            DialogResult = true;
        }

        /// <summary>Пикер портов ТО: 4 стороны (как HeatExchangerPortsForm.Pick).</summary>
        public static string PickHeatExchanger(Window owner, SceneObject hx, Func<string, bool> isUsed)
        {
            if (SceneObject.PortIds.All(isUsed))
            {
                MessageBox.Show(owner, "Все 4 штуцера теплообменника " + hx.Name + " уже заняты связями.", "BUDcad 2.2", MessageBoxButton.OK, MessageBoxImage.Warning);
                return null;
            }
            var ids = new[] { SceneObject.PortHot1, SceneObject.PortHot2, SceneObject.PortCold1, SceneObject.PortCold2 };
            var w = new PortsPickWindow("BUDcad 2.2 — Точка подключения: " + hx.Name, ids, isUsed) { Owner = owner };
            return w.ShowDialog() == true ? w.SelectedPort : null;
        }

        /// <summary>Пикер портов насоса: вход/выход (как PumpPortsForm.Pick).</summary>
        public static string PickPump(Window owner, SceneObject pump, Func<string, bool> isUsed)
        {
            var ids = new[] { SceneObject.PortPumpIn, SceneObject.PortPumpOut };
            if (ids.All(isUsed))
            {
                MessageBox.Show(owner, "Оба штуцера насоса " + pump.Name + " уже заняты связями.", "BUDcad 2.2", MessageBoxButton.OK, MessageBoxImage.Warning);
                return null;
            }
            var w = new PortsPickWindow("BUDcad 2.2 — Точка подключения: " + pump.Name, ids, isUsed) { Owner = owner };
            return w.ShowDialog() == true ? w.SelectedPort : null;
        }
    }
}
