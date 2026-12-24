

// Порты теплообменника: горячая/холодная стороны, фиксация T hot-out.
// ============================================================================
using System; using System.Drawing; using System.Linq; using System.Windows.Forms;
namespace TechScheme {
    public class HeatExchangerPortsForm : Form {
        private static readonly string[] _ids = { SceneObject.PortHot1, SceneObject.PortHot2, SceneObject.PortCold1, SceneObject.PortCold2 };
        private readonly RadioButton[] _rbs = new RadioButton[4];
        public HeatExchangerPortsForm(string hxName, Func<string, bool> isUsed) {
            Text = "BUDcad 2.2 — Точка подключения: " + hxName; StartPosition = FormStartPosition.CenterParent; Size = new Size(340, 270); FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; Font = new Font("Segoe UI", 9.75f);
            var lab = new Label { Text = "К какому штуцеру подключить связь?", Location = new Point(16, 14), AutoSize = true, ForeColor = Color.FromArgb(40, 50, 65) }; Controls.Add(lab);
            int y = 46; int firstEnabled = -1;
            for (int i = 0; i < 4; i++) { bool used = isUsed(_ids[i]); if (!used && firstEnabled < 0) firstEnabled = i; var rb = new RadioButton { Text = SceneObject.PortTitle(_ids[i]) + (used ? "  (занято)" : ""), Enabled = !used, Location = new Point(20, y), Width = 290, Height = 24 }; _rbs[i] = rb; Controls.Add(rb); y += 32; }
            if (firstEnabled >= 0) _rbs[firstEnabled].Checked = true;
            var ok = FormKit.PrimaryButton("ОК", 80, y + 10); // P3 UI-ревизии
            ok.DialogResult = DialogResult.OK;
            var cancel = FormKit.NeutralButton("Отмена", 170, y + 10);
            cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(ok); Controls.Add(cancel); AcceptButton = ok; CancelButton = cancel;
        }
        public string SelectedPort { get { for (int i = 0; i < 4; i++) if (_rbs[i].Checked) return _ids[i]; return null; } }
        public static string Pick(IWin32Window owner, SceneObject hx, Func<string, bool> isUsed) {
            if (SceneObject.PortIds.All(isUsed)) { MessageBox.Show(owner, "Все 4 штуцера теплообменника " + hx.Name + " уже заняты связями.", "BUDcad 2.2", MessageBoxButtons.OK, MessageBoxIcon.Warning); return null; }
            using (var f = new HeatExchangerPortsForm(hx.Name, isUsed)) { if (f.ShowDialog(owner) == DialogResult.OK) return f.SelectedPort; return null; }
        }
    }
}
// ==============================================================================
// BUDcad 2.2 — ПОЛНЫЙ ИСХОДНЫЙ КОД (ЧАСТЬ 5 - ДОПОЛНЕНИЕ)
// ==============================================================================

// ==============================================================================

// ==============================================================================



