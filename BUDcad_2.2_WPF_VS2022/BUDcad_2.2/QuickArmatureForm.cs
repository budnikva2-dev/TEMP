

// Быстрая вставка арматуры на связь из палитры.
// ============================================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace TechScheme
{
    public class QuickArmatureForm : Form
    {
        private readonly SceneConnection _conn;
        private readonly CanvasControl _canvas;
        private readonly List<ArmatureFitting> _fittings;
        private readonly List<NumericUpDown> _nums = new List<NumericUpDown>();

        private static readonly Color BgColor = Color.FromArgb(30, 33, 40);
        private static readonly Color PanelColor = Color.FromArgb(40, 44, 52);
        private static readonly Color AccentColor = Color.FromArgb(0, 150, 136);
        private static readonly Color TextColor = Color.FromArgb(230, 235, 240);

        private readonly bool _simMode;

        public QuickArmatureForm(SceneConnection conn, Point screenLocation, CanvasControl canvas, bool simMode = false)
        {
            _conn = conn;
            _canvas = canvas;
            // v24: в симуляции применяется только целевое открытие (Open) — ActualOpen
            // доводится приводом со скоростью ActuatorRatePerSec (физичный разгон).
            _simMode = simMode;
            _fittings = new List<ArmatureFitting>();
            foreach (var br in conn.Branches ?? new List<ArmatureBranch>())
                if (br?.Fittings != null) _fittings.AddRange(br.Fittings);

            Text = (simMode ? "Арматура (симуляция): " : "Арматура: ") + conn.Name;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = BgColor;
            ForeColor = TextColor;
            Font = new Font("Segoe UI", 9.5f);

            Size = new Size(520, 240 + Math.Max(1, _fittings.Count) * 45);

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                Padding = new Padding(12)
            };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));

            var header = new Label
            {
                Text = "Настройка арматуры",
                Font = new Font("Segoe UI Semibold", 13f),
                ForeColor = TextColor,
                AutoSize = true,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft
            };
            root.Controls.Add(header, 0, 0);

            var itemsPanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoScroll = true,
                BackColor = PanelColor,
                Padding = new Padding(8),
                HorizontalScroll = { Visible = false, Enabled = false }
            };

            if (_fittings.Count == 0)
            {
                itemsPanel.Controls.Add(new Label { Text = "На этой трубе нет арматуры.", ForeColor = Color.Gray, AutoSize = true, Margin = new Padding(0, 10, 0, 0) });
            }
            else
            {
                foreach (var f in _fittings)
                {
                    var row = new TableLayoutPanel
                    {
                        ColumnCount = 6,
                        Width = 460,
                        Height = 34,
                        Margin = new Padding(0, 0, 0, 8)
                    };
                    row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 24));
                    row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                    row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 65));
                    row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 35));
                    row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 35));
                    row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 20));

                    var dot = new Label
                    {
                        Text = "●",
                        ForeColor = ArmatureFitting.GetTypeColor(f.Type),
                        Font = new Font("Segoe UI", 14f),
                        Dock = DockStyle.Fill,
                        TextAlign = ContentAlignment.MiddleCenter
                    };

                    var lbl = new Label { Text = f.Name, ForeColor = TextColor, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };

                    var num = new NumericUpDown
                    {
                        Minimum = 0,
                        Maximum = 100,
                        DecimalPlaces = 1,
                        Increment = 1m,
                        Value = (decimal)Math.Max(0, Math.Min(100, f.Open * 100)),
                        Dock = DockStyle.Fill,
                        BackColor = Color.FromArgb(60, 65, 75),
                        ForeColor = TextColor,
                        BorderStyle = BorderStyle.FixedSingle
                    };
                    _nums.Add(num);

                    var btn0 = new Button
                    {
                        Text = "0",
                        FlatStyle = FlatStyle.Flat,
                        BackColor = Color.FromArgb(180, 60, 40),
                        ForeColor = Color.White,
                        Margin = new Padding(2, 0, 2, 0)
                    };
                    btn0.FlatAppearance.BorderSize = 0;
                    btn0.Click += (s, e) => { num.Value = 0; };

                    var btn1 = new Button
                    {
                        Text = "1",
                        FlatStyle = FlatStyle.Flat,
                        BackColor = Color.FromArgb(60, 150, 80),
                        ForeColor = Color.White,
                        Margin = new Padding(2, 0, 2, 0)
                    };
                    btn1.FlatAppearance.BorderSize = 0;
                    btn1.Click += (s, e) => { num.Value = 100; };

                    var pct = new Label { Text = "%", ForeColor = Color.Gray, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };

                    row.Controls.Add(dot, 0, 0);
                    row.Controls.Add(lbl, 1, 0);
                    row.Controls.Add(num, 2, 0);
                    row.Controls.Add(btn0, 3, 0);
                    row.Controls.Add(btn1, 4, 0);
                    row.Controls.Add(pct, 5, 0);
                    itemsPanel.Controls.Add(row);
                }
            }

            root.Controls.Add(itemsPanel, 0, 1);

            var btnPanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft,
                Padding = new Padding(0, 10, 0, 0)
            };

            // P3 UI-ревизии: фабрики FormKit (переключатели «0»/«1» — элементы состояния, не тронуты)
            var btnClose = FormKit.NeutralButton("Закрыть", 0, 0);
            btnClose.DialogResult = DialogResult.Cancel;

            var btnApply = FormKit.PrimaryButton("Применить", 0, 0);
            btnApply.Click += (s, e) => ApplyChanges();

            btnPanel.Controls.Add(btnClose);
            btnPanel.Controls.Add(btnApply);
            root.Controls.Add(btnPanel, 0, 2);

            Controls.Add(root);
            CancelButton = btnClose;

            var screen = Screen.FromPoint(screenLocation);
            int fx = screenLocation.X + 20;
            int fy = screenLocation.Y + 20;
            if (fx + Width > screen.WorkingArea.Right) fx = screenLocation.X - Width - 20;
            if (fy + Height > screen.WorkingArea.Bottom) fy = screenLocation.Y - Height - 20;
            if (fx < screen.WorkingArea.Left) fx = screen.WorkingArea.Left + 10;
            if (fy < screen.WorkingArea.Top) fy = screen.WorkingArea.Top + 10;
            Location = new Point(fx, fy);
        }

        private void ApplyChanges()
        {
            var logChanges = new System.Text.StringBuilder(); // v42: журнал сеанса — что меняем
            for (int i = 0; i < _nums.Count && i < _fittings.Count; i++)
            {
                double oldOpen = _fittings[i].Open;
                _fittings[i].Open = Math.Max(0.0, Math.Min(1.0, (double)_nums[i].Value / 100.0));
                if (!_simMode)
                    _fittings[i].ActualOpen = _fittings[i].Open;
                // v24 (simMode): ActualOpen не трогаем — привод сам движется к цели
                // (HydraulicEngine.MoveActuators, ActuatorRatePerSec = 0.2/с).
                if (Math.Abs(oldOpen - _fittings[i].Open) > 1e-9)
                    logChanges.Append($", {_fittings[i].Name}: {oldOpen * 100:0.#}%→{_fittings[i].Open * 100:0.#}%");
            }
            if (logChanges.Length > 0)
            {
                SessionLog.UserAction("Открытие арматуры «" + _conn?.Name + "»:" + logChanges.ToString().TrimStart(','));
                SessionLog.RequestSnapshot(); // v42: снимок стационара после следующего тика
            }

            _canvas?.Invalidate();
            // v24: под симуляцией NotifySceneChanged не поднимаем — тик пересчитает сеть сам,
            // а инвалидация результата «мигнула» бы датчиками (см. MainForm.SceneChanged guard).
            if (!_simMode) _canvas?.NotifySceneChanged();
        }
    }
}



