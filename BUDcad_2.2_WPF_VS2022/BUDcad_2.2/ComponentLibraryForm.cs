

// Библиотека компонентов: свойства P/T-точек, мол. масса, LHV, Cp.
// ============================================================================
using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Windows.Forms;

namespace TechScheme
{
    public class ComponentLibraryForm : Form
    {
        private readonly DataGridView _grid;
        private readonly DataTable _table;

        public ComponentLibraryForm()
        {
            Text = "BUDcad 2.2 — Библиотека компонентов";
            StartPosition = FormStartPosition.CenterParent;
            Size = new System.Drawing.Size(860, 520);
            MinimumSize = new System.Drawing.Size(700, 400);
            Font = new System.Drawing.Font("Segoe UI", 9.75f);

            _table = new DataTable();
            _table.Columns.Add("Компонент", typeof(string));
            _table.Columns.Add("P1, МПа", typeof(double)); _table.Columns.Add("T1, °C", typeof(double));
            _table.Columns.Add("P2, МПа", typeof(double)); _table.Columns.Add("T2, °C", typeof(double));
            _table.Columns.Add("P3, МПа", typeof(double)); _table.Columns.Add("T3, °C", typeof(double));
            _table.Columns.Add("Плотность, кг/м³", typeof(double)); _table.Columns.Add("Мол. масса", typeof(double));
            _table.Columns.Add("LHV, МДж/м³", typeof(double));
            _table.Columns.Add("Cp жидк., кДж/(кг·К)", typeof(double));
            _table.Columns.Add("Cp пар, кДж/(кг·К)", typeof(double));
            // v68 (реестр п.25): константы Антуана (OPTIONAL; 0/0/0 = не заданы — прежний расчёт)
            _table.Columns.Add("Antoine A", typeof(double)); _table.Columns.Add("Antoine B", typeof(double));
            _table.Columns.Add("Antoine C", typeof(double));
            _table.Columns.Add("Antoine Tмин, °C", typeof(double)); _table.Columns.Add("Antoine Tмакс, °C", typeof(double));

            foreach (var c in ComponentLibrary.Items)
                _table.Rows.Add(c.Name, c.P1, c.T1, c.P2, c.T2, c.P3, c.T3, c.Density, c.MolarMass, c.LhvMJPerM3, c.CpLiquid, c.CpVapor,
                    c.AntoineA, c.AntoineB, c.AntoineC, c.AntoineTmin, c.AntoineTmax);

            _grid = new DataGridView
            {
                Dock = DockStyle.Fill, DataSource = _table, AllowUserToAddRows = true, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                RowHeadersWidth = 30, BackgroundColor = System.Drawing.Color.White, BorderStyle = BorderStyle.None, GridColor = System.Drawing.Color.FromArgb(225, 230, 236)
            };
            // v55.15 (реестр п.100): компоненты с индексом ≥ MaxComponents НЕ участвуют в расчётах
            // (слоты состава — первые 40), но видны в библиотеке — помечаем подсветкой строки,
            // чтобы пользователь не путался (CompositionForm берёт только Take(MaxComponents)).
            for (int i0 = ComponentLibrary.MaxComponents; i0 < _table.Rows.Count; i0++)
                _grid.Rows[i0].DefaultCellStyle.BackColor = System.Drawing.Color.FromArgb(210, 205, 195);

            var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 44, FlowDirection = FlowDirection.LeftToRight, Padding = new Padding(8, 6, 8, 6) };
            // P3 UI-ревизии: фабрики FormKit
            var addBtn = FormKit.PrimaryButton("Добавить", 0, 0);
            addBtn.Click += (s, e) =>
            {
                if (_table.Rows.Count >= 100) { MessageBox.Show(this, "В библиотеке не может быть больше 100 компонентов.", "Ограничение", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
                if (_table.Rows.Count >= ComponentLibrary.MaxComponents)
                    MessageBox.Show(this, $"Внимание: в расчётах участвуют только первые {ComponentLibrary.MaxComponents} компонентов библиотеки (слоты состава double[{ComponentLibrary.MaxComponents}]). Новый компонент будет добавлен в библиотеку, но не появится в списках составов.", "Ограничение", MessageBoxButtons.OK, MessageBoxIcon.Information);
                _table.Rows.Add("Компонент", 0.1, 30.0, 1.0, 100.0, 2.0, 180.0, 800.0, 100.0, 0.0, 0.0, 0.0);
            };
            var delBtn = FormKit.DangerButton("Удалить строку", 0, 0);
            delBtn.Click += (s, e) => { if (_grid.CurrentRow != null && !_grid.CurrentRow.IsNewRow) _grid.Rows.Remove(_grid.CurrentRow); };
            var saveBtn = FormKit.PrimaryButton("Сохранить (OK)", 0, 0);
            saveBtn.Click += (s, e) => { SaveLibrary(); DialogResult = DialogResult.OK; };
            var closeBtn = FormKit.NeutralButton("Закрыть", 0, 0);
            closeBtn.Click += (s, e) => DialogResult = DialogResult.Cancel;

            buttons.Controls.Add(addBtn); buttons.Controls.Add(delBtn); buttons.Controls.Add(saveBtn); buttons.Controls.Add(closeBtn);
            Controls.Add(_grid); Controls.Add(buttons);
            AcceptButton = addBtn; CancelButton = closeBtn;
        }

        private void SaveLibrary()
        {
            try
            {
                _grid.EndEdit();
                var list = new List<Component>();
                foreach (DataRow row in _table.Rows)
                {
                    string name = row[0] as string;
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    var comp = new Component
                    {
                        Name = name.Trim(),
                        P1 = GetVal(row[1]), T1 = GetVal(row[2]), P2 = GetVal(row[3]), T2 = GetVal(row[4]),
                        P3 = GetVal(row[5]), T3 = GetVal(row[6]), Density = GetVal(row[7]), MolarMass = GetVal(row[8]),
                        LhvMJPerM3 = GetVal(row[9]), CpLiquid = GetVal(row[10]), CpVapor = GetVal(row[11]),
                        // v68 (реестр п.25): константы Антуана из таблицы (0/0/0 = не заданы)
                        AntoineA = GetVal(row[12]), AntoineB = GetVal(row[13]), AntoineC = GetVal(row[14]),
                        AntoineTmin = GetVal(row[15]), AntoineTmax = GetVal(row[16])
                    };
                    // Сохраняем критические параметры PR EOS существующих компонентов (в гриде не редактируются)
                    // v43 (аудит 2.15): при переименовании строка не совпадёт по имени — fallback по
                    // позиции (индексу библиотеки), чтобы PR-данные не потерялись.
                    var src = ComponentLibrary.Items.FirstOrDefault(x => x.Name == comp.Name);
                    if (src == null && list.Count < ComponentLibrary.Items.Count) src = ComponentLibrary.Items[list.Count];
                    if (src != null) { comp.Tc = src.Tc; comp.Pc = src.Pc; comp.Omega = src.Omega; }
                    list.Add(comp);
                    if (list.Count >= 100) break;
                }

                var dupGroups = list.GroupBy(c => c.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).ToList();
                if (dupGroups.Count > 0)
                {
                    MessageBox.Show(this, "Обнаружены дублирующиеся имена компонентов:\n" + string.Join("\n", dupGroups.Select(g => "• " + g.Key)) + "\n\nИсправьте имена и повторите сохранение.", "Дубли имён", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                ComponentLibrary.ReplaceAll(list);
                Toast.Show(this, $"Библиотека сохранена ({ComponentLibrary.Items.Count} компонентов).");
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Не удалось сохранить библиотеку (в памяти остались прежние данные):\n" + ex.Message, "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private static double GetVal(object v) { double d; return v != null && double.TryParse(v.ToString(), out d) ? d : 0; }
    }
}

// ==============================================================================

// ==============================================================================



