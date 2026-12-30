using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    /// <summary>
    /// ПАКЕТ 79-И, БЛОК 2: измерительные тесты центровки подписей (SyncRowLabels) на двух формах —
    /// DisplaySettingsForm (страница «Единицы») и ArmatureEditorForm (диалоги «Свойства арматуры»
    /// и «Переименовать»). Образец — ModernWindowsMeasurementsTests: 5 смещений прокрутки, подпись
    /// по центру своего поля (±1 px), соседние строки не перекрываются (Bottom_prev + 2 ≤ Top_next).
    /// Допуск ±1 px НЕ ослабляется. Сворачиваемых секций у этих форм нет: аналог «после свёртки
    /// секций» — скрытие/показ раздела навигацией (страница «Единицы» прячется и возвращается).
    /// </summary>
    public class SyncRowLabelsMeasurementsTests
    {
        private const int LabelTolPx = 1;

        // ================= 1) НАСТРОЙКИ ОТОБРАЖЕНИЯ: СТРАНИЦА «ЕДИНИЦЫ» =================

        /// <summary>Страница «Единицы» окна «Настройки отображения данных» (DisplaySettingsForm._unitsPanel)
        /// на пяти смещениях прокрутки и после скрытия/показа раздела: подпись по центру своего
        /// поля-комбобокса (±1 px), соседние строки не наезжают.</summary>
        [Fact]
        public void DisplaySettings_UnitsPage_Geometry_At5ScrollOffsets()
        {
            string failure = RunOnSta(() =>
            {
                var fails = new List<string>();
                using (var form = new DisplaySettingsForm(new DisplaySettings()))
                {
                    OpenOffscreen(form);
                    Action<int> nav = GetField<Action<int>>(form, "_navSelect");
                    if (nav == null) return "DisplaySettingsForm._navSelect не найдено";
                    // при показе окна стартует раздел «Трубы» — «Единицы» скрыта, переключаем её
                    nav(7);
                    Application.DoEvents();
                    Panel panel = GetField<Panel>(form, "_unitsPanel");
                    if (panel == null) return "DisplaySettingsForm._unitsPanel не найдено";
                    var report = new List<string>();
                    // DisplaySettings: поле-комбобокс стоит на y + 2, подпись PropLabel — на y + 6 (δ = 2)
                    CheckGeometry(panel, "DisplaySettings/Единицы", fails, report, 2);

                    // «после свёртки секций»: сворачиваемых секций у формы нет — аналог это
                    // скрытие раздела (уходим на «Трубы») и возврат: замер повторяется
                    nav(0);
                    Application.DoEvents();
                    nav(7);
                    Application.DoEvents();
                    CheckGeometry(panel, "DisplaySettings/Единицы/после-переключения", fails);
                    try { File.WriteAllLines(Path.Combine(AppContext.BaseDirectory, "SyncRowLabels_display.txt"), report); } catch { }
                    form.Close();
                }
                return fails.Count == 0 ? null : string.Join("\n", fails);
            });
            Assert.True(failure == null, failure ?? "");
        }

        // ================= 2) РЕДАКТОР АРМАТУРЫ: ДИАЛОГ «СВОЙСТВА АРМАТУРЫ» =================

        /// <summary>Панель диалога «Свойства арматуры» (ArmatureEditorForm.EditFitting) на пяти
        /// смещениях прокрутки: подпись по центру своего поля (±1 px), строки не наезжают.</summary>
        [Fact]
        public void ArmatureEditor_FittingDialog_Geometry_At5ScrollOffsets()
        {
            string failure = RunOnSta(() =>
            {
                var fails = new List<string>();
                using (var main = new ArmatureEditorForm(new SceneConnection { Id = 11, Name = "Труба-11" }))
                {
                    OpenOffscreen(main);
                    var fit = new ArmatureFitting
                    {
                        Name = "Арматура-1",
                        Type = ArmatureType.Gate,
                        Zeta = ArmatureFitting.DefaultZetaFor(ArmatureType.Gate),
                        Open = 0.5,
                        ActualOpen = 0.5,
                    };
                    SetField(main, "_selFitting", fit);
                    var report = new List<string>();
                    // EditFitting: ComboBox и NumericUpDown стоят на y + 0, PropLabel — на y + 6 (δ = 0)
                    MeasureModal(main, "EditFitting", new object[0], "ArmatureEditor/Свойства-арматуры", fails, report, 0);
                    try { File.WriteAllLines(Path.Combine(AppContext.BaseDirectory, "SyncRowLabels_fitting.txt"), report); } catch { }
                    main.Close();
                }
                return fails.Count == 0 ? null : string.Join("\n", fails);
            });
            Assert.True(failure == null, failure ?? "");
        }

        // ================= 3) РЕДАКТОР АРМАТУРЫ: ДИАЛОГ «НОВОЕ ИМЯ» =================

        /// <summary>Панель диалога переименования (ArmatureEditorForm.Prompt, строка «Новое имя:»):
        /// подпись по центру поля-TextBox (±1 px), строки не наезжают.</summary>
        [Fact]
        public void ArmatureEditor_RenamePrompt_Geometry()
        {
            string failure = RunOnSta(() =>
            {
                var fails = new List<string>();
                using (var main = new ArmatureEditorForm(new SceneConnection { Id = 12, Name = "Труба-12" }))
                {
                    OpenOffscreen(main);
                    var report = new List<string>();
                    // Prompt: TextBox стоит на y = 12, PropLabel("Новое имя:", 8) → δ = 4
                    MeasureModal(main, "Prompt", new object[] { "Переименовать", "Арматура-1" }, "ArmatureEditor/Новое-имя", fails, report, 4);
                    try { File.WriteAllLines(Path.Combine(AppContext.BaseDirectory, "SyncRowLabels_prompt.txt"), report); } catch { }
                    main.Close();
                }
                return fails.Count == 0 ? null : string.Join("\n", fails);
            });
            Assert.True(failure == null, failure ?? "");
        }

        // ======================= ИЗМЕРЕНИЕ =========================================

        /// <summary>Вызывает приватный метод формы, открывающий МОДАЛЬНЫЙ диалог, и внутри его
        /// модального цикла (по таймеру) измеряет панель с подписями PropLabel, затем закрывает
        /// диалог (DialogResult не OK — данные редактора не меняются).</summary>
        private static void MeasureModal(Form main, string methodName, object[] args, string tag, List<string> fails, List<string> report = null, int deltaOld = 0)
        {
            MethodInfo mi = main.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic);
            if (mi == null) { fails.Add("[" + tag + "] приватный метод " + methodName + " не найден"); return; }

            bool measured = false;
            bool invoked = false;
            int attempts = 0;
            var timer = new System.Windows.Forms.Timer { Interval = 100 };
            timer.Tick += (s, e) =>
            {
                attempts++;
                Form dlg = null;
                Panel panel = null;
                foreach (Form f in Application.OpenForms)
                {
                    if (f == main || f.IsDisposed) continue;
                    Panel p = FindLabelPanel(f);
                    if (p != null) { dlg = f; panel = p; break; }
                    if (dlg == null) dlg = f;
                }
                if (dlg == null)
                {
                    if (attempts > 80) { timer.Stop(); fails.Add("[" + tag + "] модальный диалог не открылся за 8 с"); }
                    return;
                }
                timer.Stop();
                try
                {
                    if (panel == null) { fails.Add("[" + tag + "] панель с PropLabel не найдена в диалоге"); return; }
                    CheckGeometry(panel, tag, fails, report, deltaOld);
                    measured = true;
                }
                catch (Exception ex)
                {
                    fails.Add("[" + tag + "] исключение замера: " + ex.Message);
                }
                finally
                {
                    try { dlg.Close(); } catch { /* диалог мог сам закрыться */ }
                }
            };
            timer.Start();
            try { mi.Invoke(main, args); invoked = true; }
            catch (Exception ex) { fails.Add("[" + tag + "] вызов " + methodName + ": " + ex); }
            finally { timer.Stop(); timer.Dispose(); }
            if (invoked && !measured && !fails.Exists(f => f.Contains("не открылся")))
                fails.Add("[" + tag + "] замер не выполнен (таймер не сработал внутри модального цикла)");
        }

        /// <summary>Ищет панель с подписями строк (LabelTag) среди прямых детей диалога.</summary>
        private static Panel FindLabelPanel(Control root)
        {
            foreach (Control c in root.Controls)
            {
                if (!(c is Panel p)) continue;
                foreach (Control cc in p.Controls)
                    if (cc is Label l && (l.Tag as string) == ModernUi.LabelTag) return p;
            }
            return null;
        }

        private static void CheckGeometry(Panel panel, string tag, List<string> fails, List<string> report = null, int deltaOld = 0)
        {
            panel.PerformLayout();
            Application.DoEvents();
            panel.AutoScrollPosition = new Point(0, 1000000);
            Application.DoEvents();
            int maxOff = Math.Max(0, -panel.AutoScrollPosition.Y);

            foreach (int raw in new[] { 0, 37, 120, 300, maxOff })
            {
                int off = Math.Max(0, Math.Min(maxOff, raw));
                panel.AutoScrollPosition = new Point(0, off);
                Application.DoEvents();
                CheckAtOffset(panel, tag, off, fails, off == 0 ? report : null, deltaOld);
            }
        }

        private static void CheckAtOffset(Panel panel, string tag, int off, List<string> fails, List<string> report = null, int deltaOld = 0)
        {
            var fields = new List<Control>();
            var labels = new List<Label>();
            var checks = new List<CheckBox>();
            foreach (Control c in panel.Controls)
            {
                if (c is TextBox || c is NumericUpDown || c is ComboBox) fields.Add(c);
                else if (c is Label l && (l.Tag as string) == ModernUi.LabelTag) labels.Add(l);
                else if (c is CheckBox cb) checks.Add(cb);
            }

            var used = new HashSet<Label>();
            var rows = new List<Tuple<int, int, string>>();
            foreach (Control f in fields)
            {
                int fc = f.Top + f.Height / 2;
                Label best = null;
                int bestD = int.MaxValue;
                foreach (Label l in labels)
                {
                    if (!l.Visible || l.Left >= f.Left || used.Contains(l)) continue;
                    int d = Math.Abs(l.Top + l.Height / 2 - fc);
                    if (d < bestD && d <= 30) { bestD = d; best = l; }
                }
                int top = f.Top, bottom = f.Bottom;
                string nm = f.GetType().Name + "@" + f.Left + "," + f.Top + "(h=" + f.Height + ")";
                if (best != null)
                {
                    used.Add(best);
                    int lc = best.Top + best.Height / 2;
                    if (Math.Abs(lc - fc) > LabelTolPx)
                        fails.Add($"[{tag}][off={off}] метка.CenterY={lc} != поле.CenterY={fc} (дельта {lc - fc}) метка='{best.Text}' поле={nm}");
                    if (report != null)
                    {
                        // oldΔ — расчёт по коду ДО правки: PropLabel ставит однострочную подпись
                        // (H = 30) на y + 6 → центр y + 21; поле на y + δ → oldΔ = 21 − δ − h/2.
                        double oldDelta = 21.0 - deltaOld - f.Height / 2.0;
                        report.Add(string.Format(CultureInfo.InvariantCulture,
                            "{0} | '{1}' | {2} h={3} | oldΔ={4:0.##} px | newΔ={5} px",
                            tag, best.Text, f.GetType().Name, f.Height, oldDelta, lc - fc));
                    }
                    top = Math.Min(top, best.Top);
                    bottom = Math.Max(bottom, best.Bottom);
                    nm = "'" + best.Text + "'";
                }
                rows.Add(Tuple.Create(top, bottom, nm));
            }
            foreach (Label l in labels)
                if (!used.Contains(l)) rows.Add(Tuple.Create(l.Top, l.Bottom, "подпись '" + l.Text + "'"));
            foreach (CheckBox cb in checks) rows.Add(Tuple.Create(cb.Top, cb.Bottom, "чекбокс '" + (cb.Text ?? "") + "'"));

            CheckRowOverlap(rows, tag, off, fails);
        }

        /// <summary>Соседние строки не перекрываются по вертикали: Bottom_prev + 2 ≤ Top_next.</summary>
        private static void CheckRowOverlap(List<Tuple<int, int, string>> rows, string tag, int off, List<string> fails)
        {
            if (rows.Count == 0) return;
            rows.Sort((a, b) => a.Item1 != b.Item1 ? a.Item1.CompareTo(b.Item1) : a.Item2.CompareTo(b.Item2));

            // Одна строка может содержать несколько контролов рядом по y — сливаем близкие (≤ 16 px).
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

        private static T GetField<T>(object target, string name) where T : class
        {
            FieldInfo fi = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            return fi == null ? null : fi.GetValue(target) as T;
        }

        private static void SetField(object target, string name, object value)
        {
            FieldInfo fi = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            if (fi != null) fi.SetValue(target, value);
        }

        private static void OpenOffscreen(Form form)
        {
            form.StartPosition = FormStartPosition.Manual;
            form.Location = new Point(-32000, -32000);
            form.Show();
            Application.DoEvents();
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
            if (err != null) return "исключение замера: " + err;
            return failure;
        }
    }
}
