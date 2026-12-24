

// BUDcadMethodEditor — MethodEditorForm.cs
// v58 (реестр п.120, Т6): редактор расчётных методов (.bmethod) — манифест, визуал,
// порты (входы/выходы с единицами), параметры, выражения математики. Валидация —
// та же модель, что и в BUDcad (общий BMethodModel.cs), поэтому метод, прошедший
// проверку здесь, BUDcad примет. Сохранение — файл .bmethod; в BUDcad — «Загрузить
// метод...» (новая подгрузка).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;

namespace TechScheme.MethodEditor
{
    public class MethodEditorForm : Form
    {
        private readonly TextBox _name = new TextBox();
        private readonly TextBox _author = new TextBox();
        private readonly TextBox _version = new TextBox();
        private readonly ComboBox _shape = new ComboBox();
        private readonly TextBox _colorHex = new TextBox();
        private readonly TextBox _label = new TextBox();
        private readonly DataGridView _ports = new DataGridView();
        private readonly DataGridView _params = new DataGridView();
        private readonly DataGridView _exprs = new DataGridView();
        private readonly TextBox _report = new TextBox();

        public MethodEditorForm()
        {
            Text = "BUDcad Method Editor — разработка расчётных методов (.bmethod)";
            StartPosition = FormStartPosition.CenterScreen;
            Size = new Size(900, 720);
            MinimumSize = new Size(780, 600);
            Font = new Font("Segoe UI", 9f);
            BackColor = Color.FromArgb(30, 34, 42);
            ForeColor = Color.White;

            var tabs = new TabControl { Dock = DockStyle.Fill };
            tabs.TabPages.Add(BuildGeneralTab());
            tabs.TabPages.Add(BuildPortsTab());
            tabs.TabPages.Add(BuildParamsTab());
            tabs.TabPages.Add(BuildHistoryTab());
            tabs.TabPages.Add(BuildExprsTab());

            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(8), FlowDirection = FlowDirection.LeftToRight };
            var checkBtn = new Button { Text = "Проверить метод", AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(60, 65, 75), ForeColor = Color.White };
            var saveBtn = new Button { Text = "Сохранить .bmethod...", AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(0, 170, 155), ForeColor = Color.White };
            var openBtn = new Button { Text = "Открыть .bmethod...", AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(60, 65, 75), ForeColor = Color.White };
            var newBtn = new Button { Text = "Новый", AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(60, 65, 75), ForeColor = Color.White };
            checkBtn.Click += (s, e) => DoCheck();
            saveBtn.Click += (s, e) => DoSave();
            openBtn.Click += (s, e) => DoOpen();
            newBtn.Click += (s, e) => NewMethod();
            var tplBtn = new Button { Text = "Шаблоны...", AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(60, 65, 75), ForeColor = Color.White };
            tplBtn.Click += (s, e) => PickTemplate();
            bottom.Controls.Add(checkBtn); bottom.Controls.Add(saveBtn);
            bottom.Controls.Add(openBtn); bottom.Controls.Add(newBtn); bottom.Controls.Add(tplBtn);

            _report.Multiline = true; _report.ReadOnly = true; _report.ScrollBars = ScrollBars.Vertical;
            _report.Dock = DockStyle.Bottom; _report.Height = 140;
            _report.BackColor = Color.FromArgb(24, 27, 33); _report.ForeColor = Color.White;

            Controls.Add(tabs);
            Controls.Add(_report);
            Controls.Add(bottom);
            NewMethod();
        }

        // v62 (R4): «Новый из шаблона» — загрузка скелета метода (демо/пиролиз/полимеризация)
        private void PickTemplate()
        {
            var dlg = new Form
            {
                Text = "Шаблоны методов", StartPosition = FormStartPosition.CenterParent,
                Size = new Size(420, 260), Font = new Font("Segoe UI", 9f),
                BackColor = Color.FromArgb(30, 34, 42)
            };
            var lb = new ListBox { Dock = DockStyle.Fill, BackColor = Color.FromArgb(24, 27, 33), ForeColor = Color.White };
            foreach (var t in EditorTools.Templates.Items) lb.Items.Add(t.Name);
            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(10, 6, 10, 8) };
            var okBtn = new Button { Text = "Создать", AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(60, 65, 75), ForeColor = Color.White };
            okBtn.Click += (s, e) =>
            {
                if (lb.SelectedIndex < 0) return;
                LoadFromJson(EditorTools.Templates.Items[lb.SelectedIndex].Json);
                _report.Text = "Шаблон загружен: " + EditorTools.Templates.Items[lb.SelectedIndex].Name + "\nДалее: вкладки справа, «Проверить», «Сохранить .bmethod».\n" + _report.Text;
                dlg.Close();
            };
            bottom.Controls.Add(okBtn);
            dlg.Controls.Add(lb); dlg.Controls.Add(bottom);
            ThemeManager.ShowDialogFade(dlg, this);
        }

        private void LoadFromJson(string json)
        {
            var m = BMethodLoader.Parse(json, out var errs);
            if (m == null) { _report.Text = "Шаблон повреждён: " + string.Join("; ", errs) + "\n" + _report.Text; return; }
            Fill(m);
        }

        // v62 (R4): вкладка «История» — changelog метода (версия/дата/примечание)
        private TabPage BuildHistoryTab()
        {
            var page = new TabPage("История") { BackColor = Color.FromArgb(30, 34, 42), ForeColor = Color.White };
            _history.Dock = DockStyle.Fill;
            _history.BackgroundColor = Color.FromArgb(24, 27, 33);
            _history.BorderStyle = BorderStyle.None;
            _history.EnableHeadersVisualStyles = false;
            _history.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(40, 45, 55);
            _history.ColumnHeadersDefaultCellStyle.ForeColor = Color.White;
            _history.DefaultCellStyle.BackColor = Color.FromArgb(28, 32, 40);
            _history.DefaultCellStyle.ForeColor = Color.White;
            _history.RowHeadersVisible = false;
            _history.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            _history.Columns.Add("h1", "Версия");
            _history.Columns.Add("h2", "Дата");
            _history.Columns.Add("h3", "Примечание");
            var btns = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(12, 6, 12, 8) };
            var addBtn = new Button { Text = "Добавить запись", AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(60, 65, 75), ForeColor = Color.White };
            addBtn.Click += (s, e) => _history.Rows.Add(_version.Text.Trim(), System.DateTime.Now.ToString("yyyy-MM-dd"), "");
            var delBtn = new Button { Text = "Удалить выбранную", AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(60, 65, 75), ForeColor = Color.White };
            delBtn.Click += (s, e) => { if (_history.CurrentRow != null && !_history.CurrentRow.IsNewRow) _history.Rows.Remove(_history.CurrentRow); };
            btns.Controls.Add(addBtn); btns.Controls.Add(delBtn);
            page.Controls.Add(_history); page.Controls.Add(btns);
            return page;
        }

        private TabPage BuildGeneralTab()
        {
            var page = new TabPage("Общее") { BackColor = Color.FromArgb(30, 34, 42), ForeColor = Color.White };
            var fl = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(12) };
            fl.Controls.Add(new Label { Text = "Имя метода:", AutoSize = true, Width = 160 });
            _name.Width = 320; fl.Controls.Add(_name);
            fl.Controls.Add(new Label { Text = "Автор:", AutoSize = true, Width = 160 });
            _author.Width = 320; fl.Controls.Add(_author);
            fl.Controls.Add(new Label { Text = "Версия:", AutoSize = true, Width = 160 });
            _version.Width = 120; fl.Controls.Add(_version);
            fl.Controls.Add(new Label { Text = "Визуал: форма (box/round):", AutoSize = true, Width = 160 });
            _shape.Items.AddRange(new object[] { "box", "round" }); _shape.DropDownStyle = ComboBoxStyle.DropDownList;
            fl.Controls.Add(_shape);
            fl.Controls.Add(new Label { Text = "Визуал: цвет #RRGGBB:", AutoSize = true, Width = 160 });
            _colorHex.Width = 120; fl.Controls.Add(_colorHex);
            fl.Controls.Add(new Label { Text = "Визуал: подпись:", AutoSize = true, Width = 160 });
            _label.Width = 320; fl.Controls.Add(_label);
            fl.Controls.Add(new Label { Text = "Формат фиксируется 1 (v1). Математика — выражения на вкладке «Математика».\nПорты задают требования входов/выходов; BUDcad создаёт по ним точки подключения.", AutoSize = true, ForeColor = Color.FromArgb(150, 160, 175), Width = 640 });
            page.Controls.Add(fl);
            return page;
        }

        private TabPage BuildPortsTab()
        {
            var page = new TabPage("Порты") { BackColor = Color.FromArgb(30, 34, 42), ForeColor = Color.White };
            _ports.Dock = DockStyle.Fill;
            _ports.Columns.Add("c1", "Имя"); _ports.Columns.Add("c2", "Направление (in/out)");
            _ports.Columns.Add("c3", "Величина (Q/T/P)"); _ports.Columns.Add("c4", "Единицы");
            page.Controls.Add(_ports);
            return page;
        }

        private TabPage BuildParamsTab()
        {
            var page = new TabPage("Параметры") { BackColor = Color.FromArgb(30, 34, 42), ForeColor = Color.White };
            _params.Dock = DockStyle.Fill;
            _params.Columns.Add("c1", "Имя"); _params.Columns.Add("c2", "Значение");
            _params.Columns.Add("c3", "Единицы"); _params.Columns.Add("c4", "Min"); _params.Columns.Add("c5", "Max");
            page.Controls.Add(_params);
            return page;
        }

        private TabPage BuildExprsTab()
        {
            var page = new TabPage("Математика") { BackColor = Color.FromArgb(30, 34, 42), ForeColor = Color.White };
            _exprs.Dock = DockStyle.Fill;
            _exprs.Columns.Add("c1", "Output (величина)"); _exprs.Columns.Add("c2", "Выражение");
            _exprs.Columns.Add("c3", "Комментарий");
            _exprs.Columns[1].Width = 420;
            page.Controls.Add(_exprs);
            return page;
        }

        private void NewMethod()
        {
            _name.Text = ""; _author.Text = ""; _version.Text = "1.0";
            _shape.Text = "box"; _colorHex.Text = "#1A1C22"; _label.Text = "";
            _ports.Rows.Clear(); _params.Rows.Clear(); _exprs.Rows.Clear(); _history.Rows.Clear();
            _report.Text = "Новый метод. Заполните общее, порты и математику; затем «Проверить» и «Сохранить».";
        }

        private BMethodManifest Collect()
        {
            var m = new BMethodManifest
            {
                Format = 1,
                Name = _name.Text.Trim(),
                Author = _author.Text.Trim(),
                Version = _version.Text.Trim(),
                Visual = new BMethodVisual { Shape = _shape.Text, ColorHex = _colorHex.Text.Trim(), Label = _label.Text.Trim() }
            };
            foreach (DataGridViewRow r in _ports.Rows)
            {
                if (r.IsNewRow) continue;
                string n = Cell(r, 0); if (string.IsNullOrWhiteSpace(n)) continue;
                m.Ports.Add(new BMethodPort { Name = n.Trim(), Direction = Cell(r, 1).Trim().ToLowerInvariant(), Kind = Cell(r, 2).Trim().ToUpperInvariant(), Units = Cell(r, 3).Trim() });
            }
            foreach (DataGridViewRow r in _params.Rows)
            {
                if (r.IsNewRow) continue;
                string n = Cell(r, 0); if (string.IsNullOrWhiteSpace(n)) continue;
                double v; double.TryParse(Cell(r, 1), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v);
                m.Params.Add(new BMethodParam { Name = n.Trim(), Value = v, Units = Cell(r, 2).Trim(), Min = ParseD(Cell(r, 3)), Max = ParseD(Cell(r, 4)) });
            }
            foreach (DataGridViewRow r in _exprs.Rows)
            {
                if (r.IsNewRow) continue;
                string n = Cell(r, 0); if (string.IsNullOrWhiteSpace(n)) continue;
                m.Exprs.Add(new BMethodExpr { Output = n.Trim(), Expression = Cell(r, 1).Trim(), Comment = Cell(r, 2).Trim() });
            }
            // v62 (R4): история — только непустые строки
            foreach (DataGridViewRow r in _history.Rows)
            {
                if (r.IsNewRow) continue;
                string n = Cell(r, 0); if (string.IsNullOrWhiteSpace(n)) continue;
                m.History = m.History ?? new List<BMethodHistoryEntry>();
                m.History.Add(new BMethodHistoryEntry { Version = n.Trim(), Date = Cell(r, 1).Trim(), Note = Cell(r, 2).Trim() });
            }
            return m;
        }

        private static string Cell(DataGridViewRow r, int i) => r.Cells.Count > i && r.Cells[i].Value != null ? r.Cells[i].Value.ToString() : "";
        private static double? ParseD(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            if (double.TryParse(s.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v)) return v;
            return null;
        }

        private void DoCheck()
        {
            var m = Collect();
            var errors = new List<string>();
            BMethodLoader.Validate(m, errors);
            if (errors.Count == 0) BMethodLoader.CompileAll(m, out errors);
            var varsInfo = BMethodLoader.BuildVariables(m);
            var inputs = BMethodLoader.InputVariableNames(m);
            string varsNote = "Доступные величины (v1): " + string.Join(", ", varsInfo) +
                "\nТолько чтение: " + string.Join(", ", inputs.OrderBy(x => x)) +
                "\nНазначаемые: P_/T_/Q_ выходных портов и любые новые величины (промежуточные).";
            _report.Text = errors.Count == 0
                ? "Валидация пройдена: манифест корректен, математика компилируется.\n" + varsNote + "\nМожно сохранять .bmethod и подгружать в BUDcad."
                : "Ошибки валидации (" + errors.Count + "):\n• " + string.Join("\n• ", errors);
        }

        private void DoSave()
        {
            var m = Collect();
            var errors = new List<string>();
            BMethodLoader.Validate(m, errors);
            if (errors.Count == 0) BMethodLoader.CompileAll(m, out errors);
            if (errors.Count > 0) { DoCheck(); return; }
            using (var dlg = new SaveFileDialog
            {
                Title = "Сохранить метод (.bmethod)",
                Filter = "Метод расчёта (*.bmethod)|*.bmethod",
                FileName = string.IsNullOrWhiteSpace(m.Name) ? "method.bmethod" : Sanitize(m.Name) + ".bmethod"
            })
            {
                if (ThemeManager.ShowDialogFade(dlg, this) != DialogResult.OK) return;
                try
                {
                    File.WriteAllText(dlg.FileName, JsonSerializer.Serialize(m, new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
                    _report.Text = "Сохранено: " + dlg.FileName + "\nhash (SHA256): " + BMethodLoader.HashOf(File.ReadAllText(dlg.FileName)) +
                        "\nПодгрузка в BUDcad: объект «Расч. терминал» → «Загрузить метод...» (новая подгрузка).";
                }
                catch (Exception ex) { _report.Text = "Сохранение не удалось: " + ex.Message; }
            }
        }

        private static string Sanitize(string s)
        {
            var sb = new StringBuilder();
            foreach (var c in s) sb.Append(char.IsWhiteSpace(c) ? '_' : c);
            var res = sb.ToString();
            foreach (var ch in Path.GetInvalidFileNameChars()) res = res.Replace(ch, '_');
            return res;
        }

        private void DoOpen()
        {
            using (var dlg = new OpenFileDialog
            {
                Title = "Открыть метод (.bmethod)",
                Filter = "Метод расчёта (*.bmethod)|*.bmethod|Все файлы (*.*)|*.*",
                InitialDirectory = Directory.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "BUDcad_Methods"))
                    ? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "BUDcad_Methods") : null
            })
            {
                if (ThemeManager.ShowDialogFade(dlg, this) != DialogResult.OK) return;
                try
                {
                    var m = JsonSerializer.Deserialize<BMethodManifest>(File.ReadAllText(dlg.FileName), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                    if (m == null) { _report.Text = "Файл не содержит манифест"; return; }
                    Fill(m);
                    var errors = new List<string>();
                    BMethodLoader.Validate(m, errors);
                    _report.Text = "Открыт: " + dlg.FileName + (errors.Count == 0 ? " — валиден." : " — ошибок: " + errors.Count) +
                        "\nhash (SHA256): " + BMethodLoader.HashOf(File.ReadAllText(dlg.FileName)) + (errors.Count > 0 ? "\n• " + string.Join("\n• ", errors) : "");
                }
                catch (Exception ex) { _report.Text = "Открытие не удалось: " + ex.Message; }
            }
        }

        private DataGridView _history = new DataGridView(); // v62 (R4): changelog метода

        private void Fill(BMethodManifest m)
        {
            _name.Text = m.Name ?? ""; _author.Text = m.Author ?? ""; _version.Text = m.Version ?? "1.0";
            _shape.Text = string.IsNullOrEmpty(m.Visual?.Shape) ? "box" : m.Visual.Shape;
            _colorHex.Text = m.Visual?.ColorHex ?? "#1A1C22"; _label.Text = m.Visual?.Label ?? "";
            _ports.Rows.Clear(); _params.Rows.Clear(); _exprs.Rows.Clear(); _history.Rows.Clear();
            foreach (var h in m.History ?? new List<BMethodHistoryEntry>())
                if (h != null) _history.Rows.Add(h.Version, h.Date, h.Note);
            foreach (var p in m.Ports ?? new List<BMethodPort>())
                if (p != null) _ports.Rows.Add(p.Name, p.Direction, p.Kind, p.Units);
            foreach (var p in m.Params ?? new List<BMethodParam>())
                if (p != null) _params.Rows.Add(p.Name, p.Value.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture), p.Units,
                    p.Min?.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture) ?? "",
                    p.Max?.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture) ?? "");
            foreach (var e in m.Exprs ?? new List<BMethodExpr>())
                if (e != null) _exprs.Rows.Add(e.Output, e.Expression, e.Comment);
        }
    }
}



