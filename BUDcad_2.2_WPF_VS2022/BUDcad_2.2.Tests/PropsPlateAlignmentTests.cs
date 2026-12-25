using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    /// <summary>
    /// ПАКЕТ 68-И, блок 1: постоянный самотест воспроизведения рассинхрона
    /// «рисованная подложка / нативные поля» в окне свойств (ObjectPropertiesForm).
    /// Окно свойств компрессора создаётся, _editPanel прокручивается на смещения
    /// 0 / 37 / 120 / 300 / max; на каждом смещении сверяются:
    ///   • прямоугольник подложки (ModernUi.RowPlateRect — та же формула, что рисует Chrome)
    ///     с Bounds нативного поля: plate.Top == поле.Top − 5, plate.Height == поле.Height + 10;
    ///   • центр подписи (PropLabel) с центром поля (допуск 1 px);
    ///   • AutoScrollMinSize.Height == max(Bottom всех детей) + 5 (ход ползунка == ход содержимого).
    /// На дереве ДО лечения тест обязан падать с числами дельт (A/B, гейт 1).
    /// </summary>
    public class PropsPlateAlignmentTests
    {
        private const int PadY = 5;        // вертикальный отступ подложки от поля (ModernUi.RowPlateRect)
        private const int PadBottom = 5;   // запас хода содержимого сверх низа детей
        private const int LabelTolPx = 1;  // допуск центровки подписи

        [Fact]
        public void CompressorProps_PlateMatchesField_AtEveryScrollOffset()
        {
            string failure = null;
            var th = new Thread(() => { failure = Measure(); });
            th.SetApartmentState(ApartmentState.STA); // WinForms-окно: хендлы создаются в STA-потоке
            th.IsBackground = true;
            th.Start();
            th.Join();
            Assert.True(failure == null, failure ?? "");
        }

        /// <summary>Замер по всем смещениям. Возвращает null при отсутствии расхождений, иначе отчёт с числами.</summary>
        private static string Measure()
        {
            var fails = new List<string>();
            try
            {
                var obj = new SceneObject { Kind = ObjectKind.Compressor, Name = "Компрессор-1" };
                obj.EnsureDefaultNozzles();
                using (var form = new ObjectPropertiesForm(obj, null))
                {
                    form.StartPosition = FormStartPosition.Manual;
                    form.Location = new Point(-32000, -32000);
                    form.Show();
                    Application.DoEvents();

                    Panel panel = GetEditPanel(form);
                    if (panel == null) return "приватное поле _editPanel не найдено";
                    panel.PerformLayout();
                    Application.DoEvents();

                    // --- запас хода содержимого: AutoScrollMinSize.Height == max(Bottom детей) + pad
                    panel.AutoScrollPosition = new Point(0, 0);
                    Application.DoEvents();
                    int maxBottom = 0;
                    foreach (Control c in panel.Controls)
                        if (c.Visible && c.Bottom > maxBottom) maxBottom = c.Bottom;
                    int expectMin = maxBottom + PadBottom;
                    if (panel.AutoScrollMinSize.Height != expectMin)
                        fails.Add($"AutoScrollMinSize.Height={panel.AutoScrollMinSize.Height} != max(Bottom детей)+{PadBottom}={expectMin} (дельта {panel.AutoScrollMinSize.Height - expectMin})");

                    // --- максимальное смещение прокрутки (край ползунка)
                    panel.AutoScrollPosition = new Point(0, 1000000);
                    Application.DoEvents();
                    int maxOff = Math.Max(0, -panel.AutoScrollPosition.Y);

                    int[] rawOffsets = { 0, 37, 120, 300, maxOff };
                    foreach (int raw in rawOffsets)
                    {
                        int off = Math.Max(0, Math.Min(maxOff, raw));
                        panel.AutoScrollPosition = new Point(0, off);
                        Application.DoEvents();

                        int sx = panel.AutoScrollPosition.X;
                        int sy = panel.AutoScrollPosition.Y;

                        var fields = new List<Control>();
                        var labels = new List<Label>();
                        foreach (Control c in panel.Controls)
                        {
                            if (c is TextBox || c is NumericUpDown || c is ComboBox) fields.Add(c);
                            else if (c is Label l && (l.Tag as string) == ModernUi.LabelTag) labels.Add(l);
                        }

                        foreach (Control f in fields)
                        {
                            Rectangle plate = ModernUi.RowPlateRect(f.Left, f.Top, f.Width, f.Height, sx, sy);
                            int expTop = f.Top - PadY;
                            if (plate.Top != expTop)
                                fails.Add($"[off={off}] подложка.Top={plate.Top} != поле.Top−{PadY}={expTop} (дельта {plate.Top - expTop}) поле={Describe(f)}");
                            int expH = f.Height + 2 * PadY;
                            if (plate.Height != expH)
                                fails.Add($"[off={off}] подложка.Height={plate.Height} != поле.Height+{2 * PadY}={expH} (дельта {plate.Height - expH}) поле={Describe(f)}");

                            Label lab = NearestLabel(labels, f);
                            if (lab != null)
                            {
                                int lc = lab.Top + lab.Height / 2;
                                int fc = f.Top + f.Height / 2;
                                if (Math.Abs(lc - fc) > LabelTolPx)
                                    fails.Add($"[off={off}] метка.CenterY={lc} != поле.CenterY={fc} (дельта {lc - fc}) метка='{lab.Text}' поле={Describe(f)}");
                            }
                        }
                    }

                    form.Close();
                }
            }
            catch (Exception ex)
            {
                fails.Add("исключение самотеста: " + ex);
            }
            return fails.Count == 0 ? null : string.Join("\n", fails);
        }

        private static Panel GetEditPanel(ObjectPropertiesForm form)
        {
            FieldInfo fi = typeof(ObjectPropertiesForm).GetField("_editPanel", BindingFlags.Instance | BindingFlags.NonPublic);
            return fi == null ? null : fi.GetValue(form) as Panel;
        }

        private static string Describe(Control c)
        {
            return c.GetType().Name + "@" + c.Left + "," + c.Top + " " + c.Width + "x" + c.Height;
        }

        /// <summary>Подпись строки: левая колонка, ближайшая по вертикали (в пределах одной строки — 30 px).</summary>
        private static Label NearestLabel(List<Label> labels, Control field)
        {
            int fc = field.Top + field.Height / 2;
            Label best = null;
            int bestD = int.MaxValue;
            foreach (Label l in labels)
            {
                if (!l.Visible || l.Left >= field.Left) continue;
                int d = Math.Abs(l.Top + l.Height / 2 - fc);
                if (d < bestD && d <= 30) { bestD = d; best = l; }
            }
            return best;
        }
    }
}
