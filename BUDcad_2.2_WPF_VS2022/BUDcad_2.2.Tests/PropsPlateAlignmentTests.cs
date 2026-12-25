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
    /// ПАКЕТ 68-И, блок 1 + ПАКЕТ 70-И, блок 1.2: постоянный самотест геометрии окна свойств
    /// (ObjectPropertiesForm). Проверяет: подложка строки совпадает с полем (RowPlateRect),
    /// подпись центрирована по своему полю (±1 px), соседние строки не перекрываются по
    /// вертикали (Bottom_prev + 2 ≤ Top_next), AutoScrollMinSize = фактический низ + 5
    /// (ход ползунка = ход содержимого). Sweep по всем ObjectKind, сворачивание/разворачивание
    /// каждой секции и рендер-проба подложки (DrawToBitmap).
    /// </summary>
    public class PropsPlateAlignmentTests
    {
        private const int PadY = 5;        // вертикальный отступ подложки от поля (ModernUi.RowPlateRect)
        private const int PadBottom = 5;   // запас хода содержимого сверх низа детей
        private const int LabelTolPx = 1;  // допуск центровки подписи

        [Fact]
        public void CompressorProps_PlateMatchesField_AtEveryScrollOffset()
        {
            string failure = RunOnSta(() =>
            {
                var fails = new List<string>();
                var obj = new SceneObject { Kind = ObjectKind.Compressor, Name = "Компрессор-1" };
                obj.EnsureDefaultNozzles();
                using (var form = new ObjectPropertiesForm(obj, null))
                {
                    OpenOffscreen(form);
                    Panel panel = GetEditPanel(form);
                    if (panel == null) return "приватное поле _editPanel не найдено";
                    CheckGeometry(panel, "Compressor", fails);
                    form.Close();
                }
                return fails.Count == 0 ? null : string.Join("\n", fails);
            });
            Assert.True(failure == null, failure ?? "");
        }

        [Fact]
        public void AllObjectKinds_Geometry_And_Sections()
        {
            string failure = RunOnSta(SweepAllKinds);
            Assert.True(failure == null, failure ?? "");
        }

        [Fact]
        public void RenderProbe_PlateUnderField_AndOldDoubleShiftIsBackground()
        {
            string failure = RunOnSta(RenderProbe);
            Assert.True(failure == null, failure ?? "");
        }

        // ======================= ИЗМЕРЕНИЕ =========================================

        private static string SweepAllKinds()
        {
            var fails = new List<string>();
            foreach (ObjectKind kind in Enum.GetValues(typeof(ObjectKind)))
            {
                CanvasControl canvas = null;
                try
                {
                    var obj = new SceneObject { Kind = kind, Name = "Объект-" + kind };
                    obj.EnsureDefaultNozzles();
                    // Канфа нужна при построении (Controller читает _canvas.Objects / _canvas.Connections)
                    // и при клике по секции: ToggleSection → ApplyPending обращается к _canvas.EditingLocked.
                    canvas = new CanvasControl();
                    using (var form = new ObjectPropertiesForm(obj, canvas))
                    {
                        OpenOffscreen(form);
                        Panel panel = GetEditPanel(form);
                        if (panel == null) { fails.Add("[" + kind + "] _editPanel не найден"); continue; }
                        CheckGeometry(panel, kind.ToString(), fails);

                        // Секции: свернуть и развернуть каждую (щелчок по полосе секции).
                        int barCount = SectionBars(panel).Count;
                        for (int i = 0; i < barCount; i++)
                        {
                            var bars = SectionBars(panel);
                            if (i >= bars.Count) break;
                            string clickErr = ClickControl(bars[i]);
                            if (clickErr != null) fails.Add("[" + kind + "/секция#" + i + "] клик: " + clickErr);
                            Application.DoEvents();
                            CheckGeometry(panel, kind + "/секция#" + i + "/свёрнута", fails);
                            bars = SectionBars(panel);
                            if (i < bars.Count)
                            {
                                clickErr = ClickControl(bars[i]);
                                if (clickErr != null) fails.Add("[" + kind + "/секция#" + i + "] повторный клик: " + clickErr);
                                Application.DoEvents();
                                CheckGeometry(panel, kind + "/секция#" + i + "/развёрнута", fails);
                            }
                        }
                        form.Close();
                    }
                }
                catch (Exception ex)
                {
                    fails.Add("[" + kind + "] исключение sweep: " + ex.Message);
                }
                finally
                {
                    if (canvas != null) canvas.Dispose();
                }
            }
            return fails.Count == 0 ? null : string.Join("\n", fails);
        }

        /// <summary>Рендер-проба подложки: пиксель вне рамки поля = цвет подложки; «старое» место
        /// двойного сдвига (прошлый TranslateTransform на дельту прокрутки) = фон панели.</summary>
        private static string RenderProbe()
        {
            var fails = new List<string>();
            try
            {
                var obj = new SceneObject { Kind = ObjectKind.Compressor, Name = "Компрессор-1" };
                obj.EnsureDefaultNozzles();
                using (var form = new ObjectPropertiesForm(obj, null))
                {
                    OpenOffscreen(form);
                    Panel panel = GetEditPanel(form);
                    if (panel == null) return "приватное поле _editPanel не найдено";
                    panel.PerformLayout();
                    Application.DoEvents();

                    // Прокрутка 20 px: «старое» место двойного сдвига (center − 20) попадает в пустую
                    // полосу между подложками соседних строк (шаг 42, высота подложки 31) → там фон.
                    const int scroll = 20;
                    panel.AutoScrollPosition = new Point(0, scroll);
                    Application.DoEvents();
                    int sx = panel.AutoScrollPosition.X;
                    int sy = panel.AutoScrollPosition.Y;

                    var fields = new List<Control>();
                    foreach (Control c in panel.Controls)
                        if (c is TextBox || c is NumericUpDown || c is ComboBox) fields.Add(c);
                    fields.Sort((a, b) => a.Top.CompareTo(b.Top));
                    if (fields.Count == 0) return "нет полей для рендер-пробы";

                    using (var bmp = new Bitmap(panel.ClientSize.Width, panel.ClientSize.Height))
                    {
                        panel.DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height));

                        Control f = null;
                        int px = 0, py = 0, oldX = 0, oldY = 0;
                        foreach (Control cand in fields)
                        {
                            int cx = cand.Left - 4;                 // внутри подложки (padX = 8), но вне рамки поля
                            int cy = cand.Top + cand.Height / 2;
                            int ox = cx + sx, oy = cy + sy;         // sy отрицателен при прокрутке вниз
                            if (cx < 0 || cx >= bmp.Width || cy < 0 || cy >= bmp.Height) continue;
                            if (ox < 0 || ox >= bmp.Width || oy < 0 || oy >= bmp.Height) continue;
                            if (CoveredBySibling(panel, cand, cx, cy)) continue;
                            if (CoveredBySibling(panel, null, ox, oy)) continue;
                            f = cand; px = cx; py = cy; oldX = ox; oldY = oy;
                            break;
                        }

                        if (f == null)
                        {
                            fails.Add("рендер-проба: не найдено поле со свободной точкой подложки и свободным «старым» местом");
                        }
                        else
                        {
                            Color plate = bmp.GetPixel(px, py);
                            Color expectPlate = ThemeManager.GetPalette(ThemeManager.CurrentDark).InputBg;
                            if (plate.ToArgb() != expectPlate.ToArgb())
                                fails.Add($"рендер-проба: пиксель ({px},{py}) вне рамки поля = {plate}, ожидался цвет подложки {expectPlate}");

                            Color oldPix = bmp.GetPixel(oldX, oldY);
                            if (oldPix.ToArgb() != panel.BackColor.ToArgb())
                                fails.Add($"рендер-проба: на старом месте двойного сдвига ({oldX},{oldY}) цвет {oldPix}, ожидался фон {panel.BackColor}");
                        }
                    }
                    form.Close();
                }
            }
            catch (Exception ex)
            {
                fails.Add("исключение рендер-пробы: " + ex);
            }
            return fails.Count == 0 ? null : string.Join("\n", fails);
        }

        private static void CheckGeometry(Panel panel, string tag, List<string> fails)
        {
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
                fails.Add($"[{tag}] AutoScrollMinSize.Height={panel.AutoScrollMinSize.Height} != max(Bottom детей)+{PadBottom}={expectMin} (дельта {panel.AutoScrollMinSize.Height - expectMin})");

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
                CheckGeometryAtOffset(panel, tag, off, fails);
            }
        }

        private static void CheckGeometryAtOffset(Panel panel, string tag, int off, List<string> fails)
        {
            int sx = panel.AutoScrollPosition.X;
            int sy = panel.AutoScrollPosition.Y;

            var fields = new List<Control>();
            var labels = new List<Label>();
            var sliders = new List<TrackBar>();
            var checkboxes = new List<CheckBox>();
            foreach (Control c in panel.Controls)
            {
                if (c is TextBox || c is NumericUpDown || c is ComboBox) fields.Add(c);
                else if (c is Label l && (l.Tag as string) == ModernUi.LabelTag) labels.Add(l);
                else if (c is TrackBar tb) sliders.Add(tb);
                else if (c is CheckBox cb) checkboxes.Add(cb);
            }

            var paired = new HashSet<Label>();
            var rows = new List<Tuple<int, int, string>>();

            foreach (Control f in fields)
            {
                Rectangle plate = ModernUi.RowPlateRect(f.Left, f.Top, f.Width, f.Height, sx, sy);
                int expTop = f.Top - PadY;
                if (plate.Top != expTop)
                    fails.Add($"[{tag}][off={off}] подложка.Top={plate.Top} != поле.Top−{PadY}={expTop} (дельта {plate.Top - expTop}) поле={Describe(f)}");
                int expH = f.Height + 2 * PadY;
                if (plate.Height != expH)
                    fails.Add($"[{tag}][off={off}] подложка.Height={plate.Height} != поле.Height+{2 * PadY}={expH} (дельта {plate.Height - expH}) поле={Describe(f)}");

                Label lab = NearestLabel(labels, f, paired);
                int top = f.Top, bottom = f.Bottom;
                string nm = Describe(f);
                if (lab != null)
                {
                    paired.Add(lab);
                    int lc = lab.Top + lab.Height / 2;
                    int fc = f.Top + f.Height / 2;
                    if (Math.Abs(lc - fc) > LabelTolPx)
                        fails.Add($"[{tag}][off={off}] метка.CenterY={lc} != поле.CenterY={fc} (дельта {lc - fc}) метка='{lab.Text}' поле={Describe(f)}");
                    top = Math.Min(top, lab.Top);
                    bottom = Math.Max(bottom, lab.Bottom);
                    nm = "'" + lab.Text + "'";
                }
                rows.Add(Tuple.Create(top, bottom, nm));
            }

            foreach (Label l in labels)
                if (!paired.Contains(l)) rows.Add(Tuple.Create(l.Top, l.Bottom, "подпись '" + l.Text + "'"));
            foreach (TrackBar tb in sliders) rows.Add(Tuple.Create(tb.Top, tb.Bottom, "слайдер@" + tb.Left + "," + tb.Top));
            foreach (CheckBox cb in checkboxes) rows.Add(Tuple.Create(cb.Top, cb.Bottom, "чекбокс '" + cb.Text + "'"));

            CheckRowOverlap(rows, tag, off, fails);
        }

        /// <summary>Соседние строки не перекрываются по вертикали: Bottom_prev + 2 ≤ Top_next.</summary>
        private static void CheckRowOverlap(List<Tuple<int, int, string>> rows, string tag, int off, List<string> fails)
        {
            if (rows.Count == 0) return;
            rows.Sort((a, b) => a.Item1 != b.Item1 ? a.Item1.CompareTo(b.Item1) : a.Item2.CompareTo(b.Item2));

            // Одна строка может содержать несколько контролов (например, три поля колонны на одной y):
            // объединяем записи с близким верхом (≤ 16 px), чтобы сравнивать именно соседние строки.
            var merged = new List<Tuple<int, int, string>>();
            foreach (var r in rows)
            {
                if (merged.Count > 0 && r.Item1 - merged[merged.Count - 1].Item1 <= 16)
                {
                    var last = merged[merged.Count - 1];
                    merged[merged.Count - 1] = Tuple.Create(last.Item1, Math.Max(last.Item2, r.Item2), last.Item3 + " + " + r.Item3);
                }
                else merged.Add(r);
            }

            for (int i = 1; i < merged.Count; i++)
            {
                if (merged[i - 1].Item2 + 2 > merged[i].Item1)
                    fails.Add($"[{tag}][off={off}] наложение соседних строк: низ {merged[i - 1].Item2} (+2) > верх {merged[i].Item1} ({merged[i - 1].Item3} → {merged[i].Item3})");
            }
        }

        private static Panel GetEditPanel(ObjectPropertiesForm form)
        {
            FieldInfo fi = typeof(ObjectPropertiesForm).GetField("_editPanel", BindingFlags.Instance | BindingFlags.NonPublic);
            return fi == null ? null : fi.GetValue(form) as Panel;
        }

        private static List<Panel> SectionBars(Panel panel)
        {
            var bars = new List<Panel>();
            foreach (Control c in panel.Controls)
            {
                var p = c as Panel;
                if (p == null || p.Height != 28) continue;
                bool isSection = false;
                foreach (Control ch in p.Controls)
                {
                    var l = ch as Label;
                    if (l != null && (l.Tag as string) == ModernUi.LabelDimTag) { isSection = true; break; }
                }
                if (isSection) bars.Add(p);
            }
            return bars;
        }

        private static string ClickControl(Control c)
        {
            try
            {
                MethodInfo mi = typeof(Control).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic);
                if (mi == null) return "метод OnClick не найден";
                mi.Invoke(c, new object[] { EventArgs.Empty });
                return null;
            }
            catch (Exception ex)
            {
                return (ex.InnerException ?? ex).Message;
            }
        }

        private static void OpenOffscreen(Form form)
        {
            form.StartPosition = FormStartPosition.Manual;
            form.Location = new Point(-32000, -32000);
            form.Show();
            Application.DoEvents();
        }

        /// <summary>Закрыта ли точка (x,y) каким-либо видимым соседним контролом панели.</summary>
        private static bool CoveredBySibling(Panel panel, Control self, int x, int y)
        {
            foreach (Control c in panel.Controls)
            {
                if (!c.Visible || c == self) continue;
                if (c.Bounds.Contains(x, y)) return true;
            }
            return false;
        }

        private static string RunOnSta(Func<string> body)
        {
            string failure = null;
            Exception err = null;
            var th = new Thread(() => { try { failure = body(); } catch (Exception ex) { err = ex; } });
            th.SetApartmentState(ApartmentState.STA);
            th.IsBackground = true;
            th.Start();
            th.Join();
            if (err != null) return "исключение самотеста: " + err;
            return failure;
        }

        private static string Describe(Control c)
        {
            return c.GetType().Name + "@" + c.Left + "," + c.Top + " " + c.Width + "x" + c.Height;
        }

        /// <summary>Подпись строки: левая колонка, ближайшая по вертикали (в пределах одной строки — 30 px).</summary>
        private static Label NearestLabel(List<Label> labels, Control field, HashSet<Label> used)
        {
            int fc = field.Top + field.Height / 2;
            Label best = null;
            int bestD = int.MaxValue;
            foreach (Label l in labels)
            {
                if (!l.Visible || l.Left >= field.Left || used.Contains(l)) continue;
                int d = Math.Abs(l.Top + l.Height / 2 - fc);
                if (d < bestD && d <= 30) { bestD = d; best = l; }
            }
            return best;
        }
    }
}
