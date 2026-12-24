

// Окно свойств отвода: X/Y, элевация, удаление отвода.
// ============================================================================
using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace TechScheme
{
    /// <summary>
    /// Форма настройки точки перегиба.
    /// Позволяет задать точное положение вдоль трубы (слайдер), автоматически рассчитывая X, Y и высотную отметку Z.
    /// </summary>
    public class BendPointForm : Form
    {
        private readonly SceneConnection _conn;
        private readonly PipeBendPoint _existing;
        private readonly SceneObject _from;
        private readonly SceneObject _to;

        private readonly TrackBar _slider;
        private readonly Label _pctLabel;
        private NumericUpDown _posNum;      // v42: точный ввод позиции в %
        private bool _syncing;              // v42: защита от взаимной синхронизации
        private readonly NumericUpDown _elev;
        private bool _deleteRequested;
        private bool _elevationOverridden;
        private bool _updatingElevation;

        public float ResultX { get; private set; }
        public float ResultY { get; private set; }
        public double ResultElevation => (double)_elev.Value;
        public bool DeleteRequested => _deleteRequested;

        public BendPointForm(SceneConnection conn, PipeBendPoint existing, float initialPct, SceneObject from, SceneObject to)
        {
            _conn = conn;
            _existing = existing;
            _from = from;
            _to = to;

            Text = existing == null ? "BUDcad 2.2 — Точка перегиба: добавить" : "BUDcad 2.2 — Точка перегиба: " + existing.Name;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(480, 320);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false;
            Font = new Font("Segoe UI", 9.75f);

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 1, RowCount = 5 };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 60));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 40)); // v42: строка точного ввода позиции
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));

            var header = new Label
            {
                Text = "Положение на трубе (%):",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = Color.FromArgb(60, 72, 92)
            };

            var sliderPanel = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0) };
            _slider = new TrackBar
            {
                Minimum = 0,
                Maximum = 1000,
                TickFrequency = 100,
                SmallChange = 1,
                LargeChange = 10,
                Dock = DockStyle.Fill
            };

            if (existing != null && _from != null && _to != null) // v83 (ревью-2 Н.10): битый FromId/ToId больше не роняет форму (позиция по умолчанию 50 %)
            {
                var pA = CanvasControl.GetWorldEndpoint(_conn, _from, true);
                var pB = CanvasControl.GetWorldEndpoint(_conn, _to, false);
                float t = 0.5f;
                if (Math.Abs(pB.Item1 - pA.Item1) > 1e-4 || Math.Abs(pB.Item2 - pA.Item2) > 1e-4)
                {
                    float dx = pB.Item1 - pA.Item1;
                    float dy = pB.Item2 - pA.Item2;
                    float len2 = dx * dx + dy * dy;
                    if (len2 > 1e-6f)
                    {
                        t = ((existing.X - pA.Item1) * dx + (existing.Y - pA.Item2) * dy) / len2;
                    }
                }
                _slider.Value = (int)Math.Max(0, Math.Min(1000, t * 1000));
            }
            else
            {
                _slider.Value = (int)Math.Max(0, Math.Min(1000, initialPct * 10));
            }

            _pctLabel = new Label { Dock = DockStyle.Right, TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Consolas", 11f, FontStyle.Bold), ForeColor = Color.FromArgb(0, 150, 136), Width = 80 };
            sliderPanel.Controls.Add(_slider);
            sliderPanel.Controls.Add(_pctLabel);
            sliderPanel.Resize += (s, e) => _pctLabel.Location = new Point(Math.Max(0, sliderPanel.ClientSize.Width - _pctLabel.Width), 8);

            // v42 (замечание п.2 оформления): точный ввод позиции (напр. 55 %) — числовое поле
            // с синхронизацией в обе стороны; ОК применяет позицию.
            var posPanel = new Panel { Dock = DockStyle.Fill, Height = 30 };
            posPanel.Controls.Add(new Label { Text = "Позиция, %:", Location = new Point(0, 8), AutoSize = true, ForeColor = Color.FromArgb(60, 72, 92) });
            _posNum = new NumericUpDown { Minimum = 0, Maximum = 100, DecimalPlaces = 2, Increment = 1m, Width = 90, Location = new Point(96, 4), Font = new Font("Consolas", 11f) };
            posPanel.Controls.Add(_posNum);
            _posNum.ValueChanged += (s, e) =>
            {
                if (_syncing) return;
                _syncing = true;
                _slider.Value = (int)Math.Max(_slider.Minimum, Math.Min(_slider.Maximum, (double)_posNum.Value * 10));
                _syncing = false;
                UpdateValues();
            };

            var elevPanel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
            elevPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            elevPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));

            var elevLeft = new Panel { Dock = DockStyle.Fill };
            elevLeft.Controls.Add(new Label { Text = "Высотная отметка (м):", Location = new Point(0, 10), AutoSize = true, ForeColor = Color.FromArgb(60, 72, 92) });
            _elev = new NumericUpDown { DecimalPlaces = 2, Increment = 0.5m, Minimum = -1000, Maximum = 1000, Width = 120, Location = new Point(0, 32), Font = new Font("Consolas", 11f) };
            elevLeft.Controls.Add(_elev);

            var coordRight = new Panel { Dock = DockStyle.Fill };
            coordRight.Controls.Add(new Label { Text = "X, Y (м):", Location = new Point(0, 10), AutoSize = true, ForeColor = Color.FromArgb(60, 72, 92) });
            // v80 (ревью Р.14): ссылка кэшируется полем — Controls.Find на каждый тик слайдера удалён
            _lblCoords80 = new Label { Name = "lblCoords", Location = new Point(0, 32), AutoSize = true, Font = new Font("Consolas", 10f), ForeColor = Color.DimGray };
            coordRight.Controls.Add(_lblCoords80);

            elevPanel.Controls.Add(elevLeft, 0, 0);
            elevPanel.Controls.Add(coordRight, 1, 0);

            // v42 (замечание п.2 оформления): кнопки на одной полке слева-направо, без наездов.
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, Padding = new Padding(0) };
            // P3 UI-ревизии: фабрики FormKit
            var ok = FormKit.PrimaryButton("ОК", 0, 0);
            ok.DialogResult = DialogResult.OK;
            var cancel = FormKit.NeutralButton("Отмена", 0, 0);
            cancel.DialogResult = DialogResult.Cancel;
            buttons.Controls.Add(ok); buttons.Controls.Add(cancel);
            if (existing != null)
            {
                var del = FormKit.DangerButton("Удалить точку", 0, 0); // P3 UI-ревизии: разрушающее действие — danger-токен
                del.Click += (s, e) => { _deleteRequested = true; DialogResult = DialogResult.OK; };
                buttons.Controls.Add(del);
            }

            root.Controls.Add(header, 0, 0);
            root.Controls.Add(sliderPanel, 0, 1);
            root.Controls.Add(posPanel, 0, 2);
            root.Controls.Add(elevPanel, 0, 3);
            root.Controls.Add(buttons, 0, 4);
            Controls.Add(root);

            AcceptButton = ok; CancelButton = cancel;

            if (existing != null)
            {
                _updatingElevation = true;
                _elev.Value = (decimal)Math.Max(-1000, Math.Min(1000, existing.Elevation));
                _updatingElevation = false;
                _elevationOverridden = true;
            }

            _slider.ValueChanged += (s, e) =>
            {
                // v91 (ревью 17:3x, Н.9): программная установка слайдера из _posNum (в _syncing)
                // не дёргает UpdateValues повторно и не сбрасывает ручную высотную отметку.
                if (_syncing) return;
                _elevationOverridden = false;
                UpdateValues();
            };
            _elev.ValueChanged += (s, e) => { if (!_updatingElevation) _elevationOverridden = true; };

            UpdateValues();
        }

        private Label _lblCoords80; // v80 (ревью Р.14): кэш ссылки на lblCoords

        private void UpdateValues()
        {
            if (_from == null || _to == null) return;

            float t = _slider.Value / 1000f;
            _pctLabel.Text = (t * 100).ToString("0.#") + " %";
            if (_posNum != null) // v42: слайдер двигает поле точного ввода
            {
                _syncing = true;
                _posNum.Value = (decimal)Math.Max(0, Math.Min(100, Math.Round((double)(t * 100), 2)));
                _syncing = false;
            }

            var pA = CanvasControl.GetWorldEndpoint(_conn, _from, true);
            var pB = CanvasControl.GetWorldEndpoint(_conn, _to, false);

            ResultX = pA.Item1 + (pB.Item1 - pA.Item1) * t;
            ResultY = pA.Item2 + (pB.Item2 - pA.Item2) * t;

            double baseZ = pA.Item3 + (pB.Item3 - pA.Item3) * t;

            if (!_elevationOverridden)
            {
                _updatingElevation = true;
                _elev.Value = (decimal)Math.Max(-1000, Math.Min(1000, baseZ));
                _updatingElevation = false;
            }

            var lbl = _lblCoords80; // v80 (ревью Р.14): кэш вместо Controls.Find на каждый тик
            if (lbl != null) lbl.Text = $"{ResultX:0.00}, {ResultY:0.00}";
        }
    }
}



