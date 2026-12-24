

// ============================================================================
// W-2 П1 (Ж12): code-behind составов фаз — ТОЛЬКО данные (перенос логики
// PhaseCompositionForm 1:1; диалог состава — переходная WinForms-форма).
// ============================================================================
using System;
using System.Linq;
using System.Windows;
using System.Windows.Forms;
using TechScheme;

namespace TechScheme.Wpf
{
    public partial class PhaseCompositionWindow : Window
    {
        private readonly SceneObject _obj;

        public PhaseCompositionWindow(SceneObject obj)
        {
            InitializeComponent();
            _obj = obj;
            Title = "Составы фаз: " + obj.Name;
            TxtVaporMass.Text = obj.VaporMass.ToString("0.##");
            TxtLiquidMass.Text = obj.LiquidMass.ToString("0.##");
        }

        private void OnGasComposition(object sender, RoutedEventArgs e)
        {
            using (var cf = new CompositionForm(_obj.Name + " (газ)", _obj.VaporComposition, CompositionBasis.MolePercent))
                if (ThemeManager.ShowDialogFade(cf, null) == System.Windows.Forms.DialogResult.OK) _obj.VaporComposition = cf.GetValues().ToList();
        }

        private void OnLiquidComposition(object sender, RoutedEventArgs e)
        {
            using (var cf = new CompositionForm(_obj.Name + " (жидкость)", _obj.LiquidComposition, CompositionBasis.MolePercent))
                if (ThemeManager.ShowDialogFade(cf, null) == System.Windows.Forms.DialogResult.OK) _obj.LiquidComposition = cf.GetValues().ToList();
        }

        private void OnOk(object sender, RoutedEventArgs e)
        {
            if (double.TryParse(TxtVaporMass.Text, out double vm)) _obj.VaporMass = vm;
            if (double.TryParse(TxtLiquidMass.Text, out double lm)) _obj.LiquidMass = lm;
            DialogResult = true;
            Close();
        }
    }
}
