

// Редактор состава потока: массовые и мольные доли компонентов.
// ============================================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace TechScheme
{
    public class CompositionForm : Form
    {
        private readonly DataGridView _grid;
        private readonly ComboBox _basis;
        private readonly Label _sumLabel;
        private readonly List<string> _componentNames;

        public CompositionForm(string title, IEnumerable<double> values, CompositionBasis basis, bool readOnly = false)
        {
            Text = "BUDcad 2.2 — Состав: " + title + (readOnly ? " (просмотр)" : "");
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(500, 600);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            Font = new Font("Segoe UI", 9.75f);

            // Только первые MaxComponents участвуют в расчётах — UI не позволяет больше (ревью п.2.10)
            _componentNames = ComponentLibrary.Items.Take(ComponentLibrary.MaxComponents).Select(c => c.Name).ToList();
            var list = values.ToList();

            var topPanel = new Panel { Dock = DockStyle.Top, Height = 40, Padding = new Padding(10) };
            var basisLab = new Label { Text = "База:", Location = new Point(10, 12), AutoSize = true };
            _basis = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(60, 10), Width = 180, Enabled = !readOnly };
            _basis.Items.Add("Массовые %");
            _basis.Items.Add("Мольные %");
            _basis.SelectedIndex = (basis == CompositionBasis.MolePercent) ? 1 : 0;
            topPanel.Controls.Add(basisLab);
            topPanel.Controls.Add(_basis);

            _grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                AllowUserToAddRows = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                BackgroundColor = Color.White,
                BorderStyle = BorderStyle.None,
                RowHeadersVisible = false,
                ReadOnly = readOnly,
                EditMode = DataGridViewEditMode.EditOnEnter
            };

            var compCol = new DataGridViewComboBoxColumn
            {
                HeaderText = "Компонент",
                Name = "Component",
                // v34 (замечание технолога п.2): по умолчанию в списке ПУСТАЯ строка —
                // раньше визуально «выбран» первый компонент (метан), хотя Value был пуст,
                // и строка молча пропускалась при сохранении.
                DataSource = new[] { "" }.Concat(_componentNames).ToArray(),
                FlatStyle = FlatStyle.Flat,
                DisplayStyle = DataGridViewComboBoxDisplayStyle.DropDownButton,
                FillWeight = 150
            };

            var valCol = new DataGridViewTextBoxColumn
            {
                HeaderText = "Доля, %",
                Name = "Value",
                FillWeight = 80
            };

            _grid.Columns.Add(compCol);
            _grid.Columns.Add(valCol);

            // Заполняем таблицу: показываем только те компоненты, у которых есть доля > 0,
            // а также добавляем несколько пустых строк для выбора новых.
            for (int i = 0; i < _componentNames.Count; i++)
            {
                double v = (i < list.Count) ? list[i] : 0;
                if (v > 0)
                {
                    _grid.Rows.Add(_componentNames[i], v.ToString("0.##"));
                }
            }

            // Добавляем 3 пустые строки для добавления новых
            for (int i = 0; i < 3; i++)
            {
                _grid.Rows.Add("", "0");
            }

            _grid.CellValueChanged += (s, e) => UpdateSum();
            _grid.CurrentCellDirtyStateChanged += (s, e) =>
            {
                if (_grid.IsCurrentCellDirty) _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
            };
            _grid.DataError += (s, e) => { e.ThrowException = false; };

            // v29 (замечание оператора): «Отмена» при симуляции падала «Ошибка при создании
            // дескриптора окна». Известный дефект WinForms: DataGridView в режиме правки
            // (EditOnEnter) при dispose формы пересоздаёт редактор ячейки. Явно завершаем
            // правку и снимаем текущую ячейку ДО закрытия.
            FormClosing += (s, e) =>
            {
                try { if (_grid.IsCurrentCellDirty) _grid.EndEdit(); _grid.CurrentCell = null; }
                catch { /* правка уже завершена — не мешаем закрытию окна */ }
                // v32 (замечание п.1): «Отмена» в окне состава давала «Ошибка при создании дескриптора
                // окна» (Win32Exception 1400): редактор ячейки (ComboBox) получал сообщение о смене DPI
                // после того, как хендл родителя уже уничтожен. Переводим сетку в программную правку
                // (редактор не пересоздаётся при DPI-scaling) и закрываем редактор ДО закрытия формы.
                try
                {
                    _grid.EditMode = DataGridViewEditMode.EditProgrammatically;
                    if (_grid.EditingControl is Control ed) ed.Hide();
                    _grid.EndEdit();
                }
                catch { /* не мешаем закрытию окна */ }
            };

            _sumLabel = new Label
            {
                Dock = DockStyle.Bottom,
                Height = 30,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(10, 0, 0, 0),
                Font = new Font("Segoe UI Semibold", 10f),
                ForeColor = Color.FromArgb(40, 50, 65)
            };

            var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 50, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(10) };

            if (readOnly)
            {
                var close = FormKit.NeutralButton("Закрыть", 0, 0); // P3 UI-ревизии
            close.DialogResult = DialogResult.Cancel;
                buttons.Controls.Add(close);
                CancelButton = close;
            }
            else
            {
                var addBtn = FormKit.PrimaryButton("Добавить строку", 0, 0); // P3 UI-ревизии
                addBtn.Click += (s, e) => { _grid.Rows.Add("", "0"); };

                // P3 UI-ревизии: фабрики FormKit
                var ok = FormKit.PrimaryButton("ОК", 0, 0);
                ok.DialogResult = DialogResult.OK;
                var cancel = FormKit.NeutralButton("Отмена", 0, 0);
                cancel.DialogResult = DialogResult.Cancel;

                buttons.Controls.Add(cancel);
                buttons.Controls.Add(ok);
                buttons.Controls.Add(addBtn);

                AcceptButton = ok;
                CancelButton = cancel;
            }

            Controls.Add(_grid);
            Controls.Add(_sumLabel);
            Controls.Add(topPanel);
            Controls.Add(buttons);

            UpdateSum();
        }

        public double[] GetValues()
        {
            var result = new double[Math.Max(10, _componentNames.Count)];
            foreach (DataGridViewRow row in _grid.Rows)
            {
                string compName = row.Cells[0].Value?.ToString();
                if (string.IsNullOrWhiteSpace(compName)) continue;

                int idx = _componentNames.IndexOf(compName);
                if (idx >= 0)
                {
                    double.TryParse(row.Cells[1].Value?.ToString(), out double val);
                    result[idx] = val;
                }
            }
            return result;
        }

        public CompositionBasis GetBasis() => _basis.SelectedIndex == 1 ? CompositionBasis.MolePercent : CompositionBasis.MassPercent;

        private void UpdateSum()
        {
            double sum = 0;
            foreach (DataGridViewRow row in _grid.Rows)
            {
                if (double.TryParse(row.Cells[1].Value?.ToString(), out double v))
                    sum += v;
            }
            _sumLabel.Text = $"Σ = {sum:0.##} %" + (Math.Abs(sum - 100.0) > 0.01 ? "  (не 100 — будет нормировано)" : "");
            _sumLabel.ForeColor = Math.Abs(sum - 100.0) > 0.01 ? Color.FromArgb(190, 95, 30) : Color.FromArgb(40, 50, 65);
        }
    }
}
// ==============================================================================

// ==============================================================================

// ==============================================================================



