

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace TechScheme
{
    // ========================================================================
    // BUDcad 2.3 — w2 (17.11.2026): ТОСТЫ вместо MessageBox для некритичных
    // уведомлений. Плашка без рамки в правом-нижнем углу, fade-in 150 мс,
    // hold 2200 мс, fade-out 250 мс, клик — мгновенное закрытие. Ошибки
    // (MessageBoxIcon.Error/Warning/Question) по-прежнему через MessageBox.
    // ========================================================================
    public static class Toast
    {
        private static readonly List<Form> _active = new List<Form>();

        /// <summary>Показать тост. warn=true — янтарная (предупреждение), иначе тёмная (инфо).</summary>
        public static void Show(IWin32Window owner, string text, bool warn = false)
        {
            if (owner == null || string.IsNullOrEmpty(text)) return;
            var ownerForm = owner as Form ?? Form.ActiveForm;
            if (ownerForm == null) return;

            var pal = ThemeManager.GetPalette(true);
            var lbl = new Label
            {
                AutoSize = true,
                Padding = new Padding(14, 10, 14, 10),
                Font = ThemeManager.Font("Segoe UI", 9.75f),
                BackColor = Color.Transparent,
                ForeColor = warn ? Color.FromArgb(255, 240, 204) : Color.FromArgb(232, 238, 245),
                Text = text,
                MaximumSize = new Size(380, 0)
            };
            var f = new Form
            {
                FormBorderStyle = FormBorderStyle.None,
                ShowInTaskbar = false,
                ShowIcon = false,
                StartPosition = FormStartPosition.Manual,
                TopMost = true,
                SizeGripStyle = SizeGripStyle.Hide,
                MinimizeBox = false,
                MaximizeBox = false,
                BackColor = warn ? Color.FromArgb(72, 50, 14) : pal.PanelBg,
                ForeColor = lbl.ForeColor,
                Opacity = 0d,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink
            };
            f.Controls.Add(lbl);
            f.PerformLayout();
            f.Size = new Size(lbl.PreferredWidth, lbl.PreferredHeight);

            // позиция: правый-нижний угол рабочей области; активные тосты — стопкой вверх
            var wa = Screen.FromControl(ownerForm).WorkingArea;
            int stack = _active.Count;
            var loc = ThemeManager.ToastLocation(wa.X, wa.Y, wa.Width, wa.Height, f.Width, f.Height, 16);
            f.Location = new Point(loc.X, Math.Max(wa.Y + 8, loc.Y - stack * (f.Height + 8)));
            _active.Add(f);
            lbl.Click += (s, e) => CloseToast(f);

            // таймер: fade-in 150 → hold 2200 → fade-out 250 (чистая ToastAlpha)
            long start = Environment.TickCount64;
            var t = new Timer { Interval = 16 };
            t.Tick += (s, e) =>
            {
                try
                {
                    double a = ThemeManager.ToastAlpha(Environment.TickCount64 - start);
                    f.Opacity = Math.Max(0d, Math.Min(1d, a));
                    if (a <= 0) CloseToast(f);
                }
                catch { CloseToast(f); }
            };
            t.Start();
            f.Show(ownerForm);
        }

        private static void CloseToast(Form f)
        {
            if (!_active.Contains(f)) return;
            _active.Remove(f);
            try { f.Close(); f.Dispose(); } catch { }
        }
    }
}



