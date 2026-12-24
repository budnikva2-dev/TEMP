

// ============================================================================
// W-2 П1 (Ж12): code-behind карты штуцеров — ТОЛЬКО данные (перенос логики
// NozzleMapForm 1:1, без обращений к Core/движкам). Разметка — XAML.
// ============================================================================
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using TechScheme;

namespace TechScheme.Wpf
{
    public partial class NozzleMapWindow : Window
    {
        public NozzleMapWindow(SceneObject obj, List<SceneConnection> connections, List<SceneObject> allObjects)
        {
            InitializeComponent();
            Title = "BUDcad 2.2 — Карта штуцеров: " + obj.Name;

            var rows = new List<NozzleMapRow>();
            var byId = allObjects.Where(o => o != null).GroupBy(o => o.Id).ToDictionary(k => k.Key, k => k.First()); // R40-3 (A6)
            foreach (var c in connections)
            {
                if (c.FromId == obj.Id)
                {
                    string nozzleName = string.IsNullOrEmpty(c.FromPort) ? "Выход (Верх)" : SceneObject.PortTitle(c.FromPort);
                    string targetName = byId.ContainsKey(c.ToId) ? byId[c.ToId].Name : "?";
                    string targetNozzle = string.IsNullOrEmpty(c.ToPort)
                        ? (byId.ContainsKey(c.ToId) ? $"Вход ({(byId[c.ToId].NozzleInFrac * 100):0}%)" : "Вход")
                        : SceneObject.PortTitle(c.ToPort);
                    rows.Add(new NozzleMapRow { Nozzle = nozzleName, Type = "Исходящий", Pipe = c.Name, Target = targetName + " (" + targetNozzle + ")" });
                }
                else if (c.ToId == obj.Id)
                {
                    string nozzleName = string.IsNullOrEmpty(c.ToPort) ? "Вход (Низ)" : SceneObject.PortTitle(c.ToPort);
                    string targetName = byId.ContainsKey(c.FromId) ? byId[c.FromId].Name : "?";
                    string targetNozzle = string.IsNullOrEmpty(c.FromPort)
                        ? (byId.ContainsKey(c.FromId) ? $"Выход ({(byId[c.FromId].NozzleOutFrac * 100):0}%)" : "Выход")
                        : SceneObject.PortTitle(c.FromPort);
                    rows.Add(new NozzleMapRow { Nozzle = nozzleName, Type = "Входящий", Pipe = c.Name, Target = targetName + " (" + targetNozzle + ")" });
                }
            }
            Grid.ItemsSource = rows;
            Grid.Columns[0].Header = "Штуцер";
        }
    }

    public class NozzleMapRow
    {
        public string Nozzle { get; set; }
        public string Type { get; set; }
        public string Pipe { get; set; }
        public string Target { get; set; }
    }
}
