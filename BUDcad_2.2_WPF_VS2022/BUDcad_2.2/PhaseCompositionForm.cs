

// Фазовые составы ёмкости/сепаратора: жидкость и пар раздельно.
// ============================================================================
using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace TechScheme
{
    public class PhaseCompositionForm : Form
    {
        public PhaseCompositionForm(SceneObject obj)
        {
            Text = "Составы фаз: " + obj.Name;
            Size = new Size(400, 250);
            StartPosition = FormStartPosition.CenterParent;

            var lblV = FormKit.Label("Масса газа (кг):", 10, 20, 150, dark: false); // P3 UI-ревизии
            var txtV = new TextBox { Text = obj.VaporMass.ToString("0.##"), Location = new Point(170, 18), Width = 100 };

            var lblL = FormKit.Label("Масса жидкости (кг):", 10, 50, 150, dark: false);
            var txtL = new TextBox { Text = obj.LiquidMass.ToString("0.##"), Location = new Point(170, 48), Width = 100 };

            var btnGas = FormKit.PrimaryButton("Задать состав газа...", 10, 90); // P3 UI-ревизии
            btnGas.Click += (s, e) => {
                using (var cf = new CompositionForm(obj.Name + " (газ)", obj.VaporComposition, CompositionBasis.MolePercent))
                {
                    if (ThemeManager.ShowDialogFade(cf, this) == DialogResult.OK) obj.VaporComposition = cf.GetValues().ToList();
                }
            };

            var btnLiq = FormKit.PrimaryButton("Задать состав жидкости...", 10, 120);
            btnLiq.Click += (s, e) => {
                using (var cf = new CompositionForm(obj.Name + " (жидкость)", obj.LiquidComposition, CompositionBasis.MolePercent))
                {
                    if (ThemeManager.ShowDialogFade(cf, this) == DialogResult.OK) obj.LiquidComposition = cf.GetValues().ToList();
                }
            };

            var btnOk = FormKit.PrimaryButton("ОК", 150, 170);
            btnOk.DialogResult = DialogResult.OK;
            btnOk.Click += (s, e) => {
                if (double.TryParse(txtV.Text, out double vm)) obj.VaporMass = vm;
                if (double.TryParse(txtL.Text, out double lm)) obj.LiquidMass = lm;
            };

            Controls.Add(lblV); Controls.Add(txtV);
            Controls.Add(lblL); Controls.Add(txtL);
            Controls.Add(btnGas); Controls.Add(btnLiq); Controls.Add(btnOk);
            AcceptButton = btnOk;
        }
    }
}
// ==============================================================================

// ==============================================================================

// ==============================================================================



