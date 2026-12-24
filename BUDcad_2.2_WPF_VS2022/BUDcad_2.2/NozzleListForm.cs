

// Список штуцеров объекта: добавление/удаление/переименование.
// ============================================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace TechScheme
{
    public class NozzleListForm : Form
    {
        private readonly SceneObject _obj;
        private readonly List<SceneConnection> _connections;
        private readonly ListBox _list;

        public NozzleListForm(SceneObject obj, List<SceneConnection> connections = null)
        {
            _obj = obj;
            _connections = connections;
            Text = "BUDcad 2.2 — Штуцеры: " + obj.Name;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(600, 450);
            MinimumSize = new Size(550, 400);
            Font = new Font("Segoe UI", 9.75f);

            obj.EnsureDefaultNozzles();

            var hint = new Label
            {
                Text = "Штуцер — точка подключения труб. Один штуцер — ограниченное число связей (см. столбец «Лимит»).\n" +
                       "Для емкостей и сепараторов штуцера создаются вручную.",
                Dock = DockStyle.Top,
                Height = 56,
                Padding = new Padding(10, 8, 10, 4),
                ForeColor = Color.FromArgb(110, 120, 135)
            };

            _list = new ListBox { Dock = DockStyle.Fill, Font = new Font("Consolas", 9.75f), IntegralHeight = false };
            RefreshList();

            // Используем TableLayoutPanel для ровного распределения кнопок
            var bottomPanel = new TableLayoutPanel
            {
                Dock = DockStyle.Bottom,
                Height = 54,
                ColumnCount = 4,
                RowCount = 1,
                Padding = new Padding(8, 10, 8, 10),
                BackColor = ThemeManager.GetPalette(ThemeManager.CurrentDark).PanelBg
            };
            bottomPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25F));
            bottomPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25F));
            bottomPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25F));
            bottomPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25F));

            // P3 UI-ревизии: фабрики FormKit
            var addBtn = FormKit.PrimaryButton("Добавить…", 0, 0);
            addBtn.Dock = DockStyle.Fill;
            addBtn.Margin = new Padding(4);
            addBtn.Cursor = Cursors.Hand;
            addBtn.FlatAppearance.BorderSize = 0;
            addBtn.Click += (s, e) => AddNozzle();

            var editBtn = FormKit.NeutralButton("Изменить…", 0, 0);
            editBtn.Dock = DockStyle.Fill;
            editBtn.Margin = new Padding(4);
            editBtn.Cursor = Cursors.Hand;
            editBtn.Click += (s, e) => EditNozzle();

            var delBtn = FormKit.DangerButton("Удалить", 0, 0);
            delBtn.Dock = DockStyle.Fill;
            delBtn.Margin = new Padding(4);
            delBtn.Cursor = Cursors.Hand;
            delBtn.Click += (s, e) => DeleteNozzle();

            var closeBtn = FormKit.NeutralButton("Закрыть", 0, 0);
            closeBtn.Dock = DockStyle.Fill;
            closeBtn.Margin = new Padding(4);
            closeBtn.Cursor = Cursors.Hand;
            closeBtn.DialogResult = DialogResult.Cancel;

            bottomPanel.Controls.Add(addBtn, 0, 0);
            bottomPanel.Controls.Add(editBtn, 1, 0);
            bottomPanel.Controls.Add(delBtn, 2, 0);
            bottomPanel.Controls.Add(closeBtn, 3, 0);

            Controls.Add(_list);
            Controls.Add(bottomPanel);
            Controls.Add(hint);
            CancelButton = closeBtn;
        }

        private void RefreshList()
        {
            int sel = _list.SelectedIndex;
            _list.Items.Clear();
            foreach (var nz in _obj.Nozzles)
            {
                string kind = nz.PositionMode == NozzlePositionMode.FixedLocal
                    ? $"фикс. ({nz.FixedX:0.##};{nz.FixedY:0.##};{nz.FixedZ:0.##})"
                    : $"угол {nz.AngleDeg:0}°, выс. {nz.HeightFrac * 100:0}%";
                string limit = nz.MaxConnections == int.MaxValue ? "∞" : nz.MaxConnections.ToString();
                _list.Items.Add($"{SceneObject.NozzleDisplayName(_obj, nz),-10}  Ø{nz.Diameter * 100:0.0} см   {kind,-34}  лимит: {limit}   [{nz.Role}]"); // v42: «Вход 1/Вход 2»
            }
            if (sel >= 0 && sel < _list.Items.Count) _list.SelectedIndex = sel;
            else if (_list.Items.Count > 0) _list.SelectedIndex = 0;
        }

        private void AddNozzle()
        {
            using (var f = new NozzleEditorForm(_obj))
            {
                if (ThemeManager.ShowDialogFade(f, this) == DialogResult.OK && f.Result != null)
                {
                    _obj.Nozzles.Add(f.Result);
                    RefreshList();
                }
            }
        }

        private void EditNozzle()
        {
            if (_list.SelectedIndex < 0 || _list.SelectedIndex >= _obj.Nozzles.Count) return;
            var nz = _obj.Nozzles[_list.SelectedIndex];
            if (nz.PositionMode == NozzlePositionMode.FixedLocal)
            {
                Toast.Show(this, "Позиция фиксированного штуцера задаётся автоматически и не редактируется.");
                return;
            }
            using (var f = new NozzleEditorForm(_obj, nz))
            {
                if (ThemeManager.ShowDialogFade(f, this) == DialogResult.OK && f.Result != null)
                {
                    int idx = _obj.Nozzles.IndexOf(nz);
                    f.Result.Id = nz.Id;
                    _obj.Nozzles[idx] = f.Result;
                    RefreshList();
                }
            }
        }

        private void DeleteNozzle()
        {
            if (_list.SelectedIndex < 0 || _list.SelectedIndex >= _obj.Nozzles.Count) return;
            var nz = _obj.Nozzles[_list.SelectedIndex];
            if (MessageBox.Show(this, $"Удалить штуцер «{nz.Name}»? Все связи, использующие его, будут удалены.", "BUDcad 2.2", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            _obj.Nozzles.Remove(nz);
            // Централизованная чистка связей внутри места удаления (ревью v13 п.14):
            // раньше зависела от порядка обновления UI в ObjectPropertiesForm.
            if (_connections != null)
            {
                int removed = _connections.RemoveAll(c =>
                    (c.FromId == _obj.Id && c.FromNozzleId == nz.Id) ||
                    (c.ToId == _obj.Id && c.ToNozzleId == nz.Id));
                if (removed > 0) MessageBox.Show(this, $"Связей с удалённым штуцером удалено: {removed}");
            }
            RefreshList();
        }
    }
}
// ==============================================================================

// ==============================================================================

// ==============================================================================



