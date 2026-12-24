

// v58 (реестр п.120, Т4): окно расчётного терминала — ТОЛЬКО ПРОСМОТР (манифест,
// статус, hash, журнал). Редактирование метода запрещено: файл меняется внешней
// утилитой BUDcadMethodEditor, затем — новая подгрузка (решение владельца 15.11).
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace TechScheme
{
    public class TerminalMethodWindow : Form
    {
        private readonly SceneObject _obj;
        private readonly ListBox _portsList = new ListBox();
        private readonly ListBox _paramsList = new ListBox();
        private readonly ListBox _exprsList = new ListBox();
        private readonly Label _status = new Label();
        private readonly TextBox _errors = new TextBox();

        public TerminalMethodWindow(SceneObject obj)
        {
            _obj = obj;
            Text = "Расчетный терминал — " + (string.IsNullOrEmpty(obj.Name) ? "объект" : obj.Name);
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(620, 560);
            MinimumSize = new Size(540, 460);
            Font = new Font("Segoe UI", 9f);
            BackColor = Color.FromArgb(30, 34, 42);
            ForeColor = Color.White;

            var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(10, 8, 10, 4), FlowDirection = FlowDirection.TopDown, WrapContents = false };
            _status.AutoSize = true;
            top.Controls.Add(_status);
            var hint = FormKit.Hint("Метод подгружается из файла (.bmethod) и несёт визуал, математику и требования портов.\nРедактирование — только в утилите BUDcadMethodEditor, затем — новая подгрузка.", 0, 0, 520, 40);
            top.Controls.Add(hint);

            var row = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1 };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.3f));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.3f));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.4f));
            AddColumn(row, 0, "Порты (входы/выходы — из метода)", _portsList);
            AddColumn(row, 1, "Параметры (из метода)", _paramsList);
            AddColumn(row, 2, "Выражения (Output = …)", _exprsList);

            _errors.Multiline = true; _errors.ReadOnly = true; _errors.ScrollBars = ScrollBars.Both;
            _errors.Dock = DockStyle.Fill; _errors.BackColor = Color.FromArgb(24, 27, 33); _errors.ForeColor = Color.White;
            var errPanel = new Panel { Dock = DockStyle.Bottom, Height = 110, Padding = new Padding(10, 4, 10, 8) };
            errPanel.Controls.Add(_errors);

            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(10, 6, 10, 8), FlowDirection = FlowDirection.LeftToRight };
            var loadBtn = FormKit.NeutralButton("Подгрузить метод...", 0, 0);
            var dirBtn = FormKit.NeutralButton("Открыть каталог методов", 0, 0);
            loadBtn.Click += (s, e) =>
            {
                if (TerminalApply.PickAndLoad(this, _obj, out var notes))
                {
                    Toast.Show(this, string.Join("\n", notes));
                    RefreshData();
                }
                else RefreshData();
            };
            dirBtn.Click += (s, e) => TerminalApply.OpenMethodsFolder();
            bottom.Controls.Add(loadBtn);
            bottom.Controls.Add(dirBtn);

            Controls.Add(row);
            Controls.Add(errPanel);
            Controls.Add(bottom);
            Controls.Add(top);
            RefreshData();
        }

        private static void AddColumn(TableLayoutPanel host, int col, string title, Control list)
        {
            var panel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10, 4, 10, 4) };
            list.Dock = DockStyle.Fill;
            var lbl = FormKit.SectionHeader(title, 200, true, null, dark: true); // P2 UI-ревизии: заголовок группы FormKit
            panel.Controls.Add(list);
            panel.Controls.Add(lbl);
            host.Controls.Add(panel, col, 0);
        }

        private void RefreshData()
        {
            _status.Text = "Статус: " + (_obj.TerminalMethodStatus ?? "—") +
                "   ·   файл: " + (string.IsNullOrEmpty(_obj.TerminalMethodName) ? "—" : _obj.TerminalMethodName) +
                "   ·   hash: " + (string.IsNullOrEmpty(_obj.TerminalMethodHash) ? "—" : _obj.TerminalMethodHash.Substring(0, Math.Min(12, _obj.TerminalMethodHash.Length))) + "…" +
                (string.IsNullOrEmpty(_obj.TerminalMethodVersion) ? "" : "   ·   версия метода: " + _obj.TerminalMethodVersion);
            _portsList.Items.Clear();
            foreach (var p in _obj.TerminalPorts ?? new List<TerminalPortSpec>())
                _portsList.Items.Add((p.IsInput ? "← " : "→ ") + p.Name + "  [" + p.Kind + (string.IsNullOrEmpty(p.Units) ? "" : ", " + p.Units) + "]");
            _paramsList.Items.Clear();
            var ovNames62 = new HashSet<string>((_obj.TerminalParamOverrides ?? new List<TerminalParamOverride>())
                .Where(x => x != null && !string.IsNullOrWhiteSpace(x.Name)).Select(x => x.Name.Trim()), StringComparer.Ordinal);
            foreach (var p in _obj.TerminalParams ?? new List<BMethodParam>())
            {
                bool ov62 = ovNames62.Contains((p.Name ?? "").Trim());
                _paramsList.Items.Add(p.Name + " = " + (ov62 ? _obj.TerminalParamOverrides.First(x => string.Equals(x.Name.Trim(), p.Name.Trim(), StringComparison.Ordinal)).Value.ToString("0.######") : p.Value.ToString("0.######"))
                    + (ov62 ? " * (переопределено)" : "") + (string.IsNullOrEmpty(p.Units) ? "" : " " + p.Units) + (p.Min.HasValue || p.Max.HasValue ? "   (границы: " + (p.Min?.ToString("0.######") ?? "−∞") + " … " + (p.Max?.ToString("0.######") ?? "+∞") + ")" : ""));
            }
            _exprsList.Items.Clear();
            foreach (var e in _obj.TerminalMethodExprs ?? new List<BMethodExpr>())
                _exprsList.Items.Add(e.Output + " = " + e.Expression);
            var errs = new List<string>();
            // v62 (R4): история метода — последние записи changelog
            var hist62 = _obj.TerminalMethodHistory ?? new List<BMethodHistoryEntry>();
            if (hist62.Count > 0)
            {
                errs.Add("История метода (последние):");
                foreach (var h in hist62.Skip(Math.Max(0, hist62.Count - 3)))
                    errs.Add("  v" + (h?.Version ?? "?") + (string.IsNullOrEmpty(h?.Date) ? "" : " (" + h.Date + ")") + (string.IsNullOrEmpty(h?.Note) ? "" : " — " + h.Note));
            }
            errs.AddRange(_obj.TerminalMethodErrors ?? new List<string>());
            // v60 (п.120, полный Т3): тревога реверса — строго определённые направления портов
            if (_obj.TerminalReverseAlarm)
                errs.Insert(0, "ТРЕВОГА: реверс потока на порту «" + string.Join(", ", _obj.TerminalReversePorts ?? new List<string>()) + "» — направление против оговоренного.");
            _errors.Text = !_obj.TerminalReverseAlarm && errs.Count == 0 ? "Журнал пуст — ошибок нет." : "Журнал:\n" + string.Join("\n", errs);
        }
    }
}



