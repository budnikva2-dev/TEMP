

// Построение графиков истории датчиков (GDI+, без внешних библиотек).
// ============================================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;

namespace TechScheme
{
    public class ChartSeries
    {
        public string Label { get; set; } = "";
        public double[] Values { get; set; } = new double[0];
        public Color Color { get; set; } = Color.SteelBlue;
    }

    /// <summary>
    /// Рендер временных рядов на GDI+ без зависимости от WinForms Charting.
    /// Все графики — PNG, встраиваются в docx через ReportBuilder.
    /// </summary>
    public static class ChartBuilder
    {
        public static Bitmap RenderTimeSeries(
            List<ChartSeries> series,
            string title,
            string xLabel,
            string yLabel,
            int width = 900,
            int height = 400)
        {
            var bmp = new Bitmap(Math.Max(200, width), Math.Max(150, height));
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.White);

                if (series == null || series.Count == 0 || series.All(s => s.Values == null || s.Values.Length == 0))
                {
                    DrawNoData(g, bmp.Width, bmp.Height, title);
                    return bmp;
                }

                // Границы области графика
                float marginLeft = 70, marginRight = 160, marginTop = 40, marginBottom = 60;
                float plotW = bmp.Width - marginLeft - marginRight;
                float plotH = bmp.Height - marginTop - marginBottom;

                // Определяем минимум/максимум по всем сериям
                double minVal = double.MaxValue, maxVal = double.MinValue;
                int maxLen = 0;
                foreach (var s in series)
                {
                    if (s.Values == null || s.Values.Length == 0) continue;
                    foreach (var v in s.Values) { if (v < minVal) minVal = v; if (v > maxVal) maxVal = v; }
                    if (s.Values.Length > maxLen) maxLen = s.Values.Length;
                }
                if (Math.Abs(maxVal - minVal) < 1e-9) { maxVal = minVal + 1; minVal -= 1; }
                double pad = (maxVal - minVal) * 0.08;
                minVal -= pad; maxVal += pad;

                // Заголовок
                using (var titleFont = new Font("Segoe UI", 11f, FontStyle.Bold))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center })
                    g.DrawString(title ?? "", titleFont, Brushes.Black, bmp.Width / 2f, 8, sf);

                // Сетка + подписи Y
                using (var gridPen = new Pen(Color.FromArgb(220, 225, 230), 1f))
                using (var labelFont = new Font("Segoe UI", 8f))
                {
                    int yTicks = 5;
                    for (int i = 0; i <= yTicks; i++)
                    {
                        float y = marginTop + plotH * i / yTicks;
                        double v = maxVal - (maxVal - minVal) * i / yTicks;
                        g.DrawLine(gridPen, marginLeft, y, marginLeft + plotW, y);
                        var sz = g.MeasureString(v.ToString("0.###"), labelFont);
                        g.DrawString(v.ToString("0.###"), labelFont, Brushes.DimGray, marginLeft - sz.Width - 6, y - sz.Height / 2);
                    }
                }

                // Оси
                using (var axisPen = new Pen(Color.FromArgb(120, 130, 145), 1.3f))
                {
                    g.DrawLine(axisPen, marginLeft, marginTop, marginLeft, marginTop + plotH);
                    g.DrawLine(axisPen, marginLeft, marginTop + plotH, marginLeft + plotW, marginTop + plotH);
                }

                // Подписи X
                using (var xFont = new Font("Segoe UI", 8f))
                {
                    int xTicks = 6;
                    for (int i = 0; i <= xTicks; i++)
                    {
                        float x = marginLeft + plotW * i / xTicks;
                        int idx = (int)Math.Round((maxLen - 1) * (i / (double)xTicks));
                        if (maxLen <= 1) idx = 0;
                        g.DrawString(idx.ToString(), xFont, Brushes.DimGray, x - 8, marginTop + plotH + 4);
                    }
                }

                // Подпись X-оси
                using (var xlFont = new Font("Segoe UI", 8.5f, FontStyle.Italic))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center })
                    g.DrawString(xLabel ?? "тик", xlFont, Brushes.DimGray, marginLeft + plotW / 2f, marginTop + plotH + 26, sf);

                // Подпись Y-оси (повёрнутая)
                var state = g.Save();
                g.TranslateTransform(14, marginTop + plotH / 2f);
                g.RotateTransform(-90);
                using (var ylFont = new Font("Segoe UI", 8.5f, FontStyle.Italic))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center })
                    g.DrawString(yLabel ?? "значение", ylFont, Brushes.DimGray, 0, 0, sf);
                g.Restore(state);

                // Рисуем линии
                foreach (var s in series)
                {
                    if (s.Values == null || s.Values.Length < 2) continue;
                    using (var pen = new Pen(s.Color, 2f))
                    {
                        var pts = new PointF[s.Values.Length];
                        for (int i = 0; i < s.Values.Length; i++)
                        {
                            float x = marginLeft + plotW * i / (float)Math.Max(1, maxLen - 1);
                            double v = s.Values[i];
                            if (double.IsNaN(v)) v = minVal;
                            float y = marginTop + plotH - (float)((v - minVal) / (maxVal - minVal) * plotH);
                            pts[i] = new PointF(x, y);
                        }
                        g.DrawLines(pen, pts);
                    }
                }

                // Легенда
                float lx = marginLeft + plotW + 12, ly = marginTop + 4;
                using (var legFont = new Font("Segoe UI", 8.5f))
                {
                    foreach (var s in series)
                    {
                        if (s.Values == null || s.Values.Length == 0) continue;
                        using (var swatch = new SolidBrush(s.Color))
                            g.FillRectangle(swatch, lx, ly, 14, 4);
                        using (var swatch2 = new SolidBrush(s.Color))
                            g.FillEllipse(swatch2, lx + 4, ly - 1, 6, 6);
                        g.DrawString(s.Label, legFont, Brushes.Black, lx + 20, ly - 6);
                        ly += 18;
                    }
                }
            }
            return bmp;
        }

        private static void DrawNoData(Graphics g, int w, int h, string title)
        {
            using (var titleFont = new Font("Segoe UI", 11f, FontStyle.Bold))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center })
                g.DrawString(title ?? "График", titleFont, Brushes.Black, w / 2f, 8, sf);
            using (var f = new Font("Segoe UI", 10f))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString("Нет данных — запустите симуляцию.", f, Brushes.Gray, w / 2f, h / 2f, sf);
        }
    }
}
// ==============================================================================

// ==============================================================================

// ==============================================================================



