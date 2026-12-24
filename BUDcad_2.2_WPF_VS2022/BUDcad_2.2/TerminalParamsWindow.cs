

// v62 (реестр п.120, R3): переопределение значений параметров ЭКЗЕМПЛЯРА терминала.
// Метод не правится (hash не меняется); значения экземпляра хранятся в объекте/проекте.
// Редактируется только колонка «Значение экземпляра» (пусто = значение метода).
// Валидация: InvariantCulture; предупреждение при выходе за Min/Max метода.
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using TechScheme;

namespace TechScheme
{
    public class TerminalParamsWindow : Form
    {
        private readonly SceneObject _obj;
        private readonly DataGridView _grid = new DataGridView();

        public TerminalParamsWindow(SceneObject obj)
        {
            _obj = obj;
            Text = "Параметры метода (экземпляр) — " + (string.IsNullOrEmpty(obj.Name) ? "объект" : obj.Name);
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(640, 420);
            MinimumSize = new Size(560, 340);
            Font = new Font("Segoe UI", 9f);
            BackColor = Color.FromArgb(30, 34, 42);
            ForeColor = Color.White;

            // P2 UI-ревизии: фабрика FormKit
            var hint = FormKit.Hint("Значение экземпляра переопределяет значение метода для ЭТОГО терминала (hash метода не меняется).\nПустая ячейка — используется значение метода. Границы Min/Max — из метода (предупреждение при выходе).", 0, 0, 600, 40);
            hint.Dock = DockStyle.Top;
            hint.Padding = new Padding(10, 8, 10, 2);

            _grid.Dock = DockStyle.Fill;
            _grid.BackgroundColor = Color.FromArgb(24, 27, 33);
            _grid.BorderStyle = BorderStyle.None;
            _grid.EnableHeadersVisualStyles = false;
            _grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(40, 45, 55);
            _grid.ColumnHeadersDefaultCellStyle.ForeColor = Color.White;
            _grid.DefaultCellStyle.BackColor = Color.FromArgb(28, 32, 40);
            _grid.DefaultCellStyle.ForeColor = Color.White;
            _grid.RowHeadersVisible = false;
            _grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            _grid.AllowUserToAddRows = false;
            _grid.AllowUserToDeleteRows = false;
            _grid.Columns.Add("c1", "Параметр");
            _grid.Columns.Add("c2", "Значение метода");
            _grid.Columns.Add("c3", "Значение экземпляра");
            _grid.Columns.Add("c4", "Ед.");
            _grid.Columns.Add("c5", "Min");
            _grid.Columns.Add("c6", "Max");
            foreach (var c in new[] { "c1", "c2", "c4", "c5", "c6" }) _grid.Columns[c].ReadOnly = true;

            var ovByName = (_obj.TerminalParamOverrides ?? new List<TerminalParamOverride>())
                .Where(x => x != null && !string.IsNullOrWhiteSpace(x.Name))
                .GroupBy(x => x.Name.Trim()).ToDictionary(g => g.Key, g => g.First().Value, StringComparer.Ordinal);
            foreach (var p in _obj.TerminalParams ?? new List<BMethodParam>())
            {
                if (p == null || string.IsNullOrWhiteSpace(p.Name)) continue;
                _grid.Rows.Add(p.Name.Trim(),
                    p.Value.ToString("0.######", CultureInfo.InvariantCulture),
                    ovByName.TryGetValue(p.Name.Trim(), out var v) ? v.ToString("0.######", CultureInfo.InvariantCulture) : "",
                    p.Units ?? "",
                    p.Min?.ToString("0.######", CultureInfo.InvariantCulture) ?? "−∞",
                    p.Max?.ToString("0.######", CultureInfo.InvariantCulture) ?? "+∞");
            }

            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(10, 6, 10, 8), FlowDirection = FlowDirection.LeftToRight };
            var applyBtn = FormKit.NeutralButton("Применить", 0, 0);
            var resetBtn = FormKit.NeutralButton("Сбросить всё (к методу)", 0, 0);
            applyBtn.Click += (s, e) => { ApplyOverrides(); Close(); };
            resetBtn.Click += (s, e) =>
            {
                _obj.TerminalParamOverrides = new List<TerminalParamOverride>();
                for (int i = 0; i < _grid.Rows.Count; i++) _grid.Rows[i].Cells[2].Value = "";
                Toast.Show(this, "Все значения экземпляра сброшены к значениям метода.");
            };
            bottom.Controls.Add(applyBtn); bottom.Controls.Add(resetBtn);

            Controls.Add(_grid);
            Controls.Add(bottom);
            Controls.Add(hint);
        }

        private void ApplyOverrides()
        {
            var list = new List<TerminalParamOverride>();
            var byParam = (_obj.TerminalParams ?? new List<BMethodParam>())
                .Where(p => p != null && !string.IsNullOrWhiteSpace(p.Name))
                .GroupBy(p => p.Name.Trim()).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            for (int i = 0; i < _grid.Rows.Count; i++)
            {
                string name = (_grid.Rows[i].Cells[0].Value ?? "").ToString().Trim();
                string raw = (_grid.Rows[i].Cells[2].Value ?? "").ToString().Trim();
                if (name.Length == 0 || raw.Length == 0 || !byParam.TryGetValue(name, out var prm)) continue;
                if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
                {
                    MessageBox.Show(this, "Параметр «" + name + "»: значение «" + raw + "» не число (InvariantCulture — разделитель «.»).", "BUDcad 2.2", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                if (prm.Min.HasValue && v < prm.Min.Value)
                {
                    var r = MessageBox.Show(this, "Параметр «" + name + "»: значение " + v.ToString("0.######", CultureInfo.InvariantCulture) + " меньше Min метода (" + prm.Min.Value.ToString("0.######", CultureInfo.InvariantCulture) + "). Применить всё равно?", "BUDcad 2.2", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                    if (r != DialogResult.Yes) return;
                }
                if (prm.Max.HasValue && v > prm.Max.Value)
                {
                    var r = MessageBox.Show(this, "Параметр «" + name + "»: значение " + v.ToString("0.######", CultureInfo.InvariantCulture) + " больше Max метода (" + prm.Max.Value.ToString("0.######", CultureInfo.InvariantCulture) + "). Применить всё равно?", "BUDcad 2.2", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning);
                    if (r != DialogResult.OK) return;
                }
                list.Add(new TerminalParamOverride { Name = name, Value = v });
            }
            _obj.TerminalParamOverrides = list;
        }
    }
}



