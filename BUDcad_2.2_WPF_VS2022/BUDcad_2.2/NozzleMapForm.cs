

// Карта штуцеров: визуальное распределение по сечению аппарата.
// ============================================================================
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace TechScheme
{
    public class NozzleMapForm : Form
    {
        public NozzleMapForm(SceneObject obj, List<SceneConnection> connections, List<SceneObject> allObjects)
        {
            Text = "BUDcad 2.2 — Карта штуцеров: " + obj.Name;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(600, 400);
            Font = new Font("Segoe UI", 9.75f);

            var grid = new DataGridView { Dock = DockStyle.Fill, AllowUserToAddRows = false, ReadOnly = true, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, RowHeadersVisible = false, BackgroundColor = Color.White };
            grid.Columns.Add("Nozzle", "Штуцер"); grid.Columns.Add("Type", "Тип"); grid.Columns.Add("Pipe", "Связь (Труба)"); grid.Columns.Add("Target", "Соединен с");

            var byId = allObjects.Where(o => o != null).GroupBy(o => o.Id).ToDictionary(k => k.Key, k => k.First()); // R40-3 (A6)
            foreach (var c in connections)
            {
                if (c.FromId == obj.Id)
                {
                    string nozzleName = string.IsNullOrEmpty(c.FromPort) ? "Выход (Верх)" : SceneObject.PortTitle(c.FromPort);
                    string targetName = byId.ContainsKey(c.ToId) ? byId[c.ToId].Name : "?";
                    string targetNozzle = string.IsNullOrEmpty(c.ToPort) ? (byId.ContainsKey(c.ToId) ? $"Вход ({(byId[c.ToId].NozzleInFrac*100):0}%)" : "Вход") : SceneObject.PortTitle(c.ToPort);
                    grid.Rows.Add(nozzleName, "Исходящий", c.Name, targetName + " (" + targetNozzle + ")");
                }
                else if (c.ToId == obj.Id)
                {
                    string nozzleName = string.IsNullOrEmpty(c.ToPort) ? "Вход (Низ)" : SceneObject.PortTitle(c.ToPort);
                    string targetName = byId.ContainsKey(c.FromId) ? byId[c.FromId].Name : "?";
                    string targetNozzle = string.IsNullOrEmpty(c.FromPort) ? (byId.ContainsKey(c.FromId) ? $"Выход ({(byId[c.FromId].NozzleOutFrac*100):0}%)" : "Выход") : SceneObject.PortTitle(c.FromPort);
                    grid.Rows.Add(nozzleName, "Входящий", c.Name, targetName + " (" + targetNozzle + ")");
                }
            }

            // P3 UI-ревизии: фабрика FormKit
            var closeBtn = FormKit.NeutralButton("Закрыть", 0, 0);
            closeBtn.Dock = DockStyle.Bottom;
            closeBtn.Height = 40;
            closeBtn.DialogResult = DialogResult.OK;
            Controls.Add(grid); Controls.Add(closeBtn); AcceptButton = closeBtn;
        }
    }
}

// ==============================================================================

// ==============================================================================



