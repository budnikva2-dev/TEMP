

// Иконки палитры объектов (миниатюры для меню «Объекты»).
// ============================================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace TechScheme
{
    public static class SidebarIcons
    {
        private static readonly Dictionary<string, Bitmap> _cache = new Dictionary<string, Bitmap>();

        /// <summary>Чистая нормализация размера иконки (v2.3-w7): size<=0 → авто
        /// (obj_* = 64, прочие = 32). Эталонируется БЕЗ рендера (System.Drawing.Common
        /// недоступен в эталонном прогоне на Linux — урок w7).</summary>
        public static int NormalizedSize(string id, int size)
        {
            if (size <= 0) return id != null && id.StartsWith("obj_") ? 64 : 32;
            return size;
        }

        public static Bitmap Get(string id, int size = 0) // v2.3-w7: параметризованный размер
        {
            size = NormalizedSize(id, size);
            var key = id + "|" + size;
            lock (_cache) { if (_cache.TryGetValue(key, out var cached) && cached != null) return cached; }
            var bmp = new Bitmap(size, size);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                DrawIcon(g, id, size);
            }
            lock (_cache) { if (_cache.TryGetValue(key, out var dup) && dup != null) return dup; _cache[key] = bmp; }
            return bmp;
        }

        private static void DrawIcon(Graphics g, string id, int size)
        {
            float m = size / 4f;
            float w = size - 2 * m;
            var light = Color.FromArgb(180, 200, 215);
            var accent = Color.FromArgb(0, 170, 155);
            using (var penL = new Pen(light, 1.8f))
            using (var penA = new Pen(accent, 2.0f))
            using (var brA = new SolidBrush(accent))
            using (var brL = new SolidBrush(light))
            using (var fnt = new Font("Segoe UI", size * 0.34f, FontStyle.Bold, GraphicsUnit.Pixel))
            {
                string glyph = null;
                switch (id)
                {
                    case "obj_CalcTerminal": // v57 (реестр п.120, Т1): чёрный ящик с потоками
                        using (var brB = new SolidBrush(Color.FromArgb(255, 26, 28, 34)))
                            g.FillRectangle(brB, m + w * 0.24f, m + w * 0.24f, w * 0.52f, w * 0.52f);
                        g.DrawRectangle(penL, m + w * 0.24f, m + w * 0.24f, w * 0.52f, w * 0.52f);
                        g.DrawLine(penA, m + w * 0.04f, m + w * 0.42f, m + w * 0.24f, m + w * 0.42f);
                        g.DrawLine(penA, m + w * 0.76f, m + w * 0.58f, m + w * 0.96f, m + w * 0.58f);
                        break;
                    case "obj_Column": // v56 (реестр п.1): колонна с тарелками
                        g.DrawRectangle(penL, m + w * 0.25f, m + w * 0.08f, w * 0.5f, w * 0.84f);
                        for (int k = 1; k <= 4; k++) g.DrawLine(penA, m + w * 0.28f, m + w * (0.08f + 0.168f * k), m + w * 0.72f, m + w * (0.08f + 0.168f * k));
                        break;
                    case "proj_load": g.DrawRectangle(penL, m, m + w * 0.25f, w, w * 0.65f); g.FillPolygon(brA, new[] { new PointF(m + w * 0.25f, m + w * 0.25f), new PointF(m + w * 0.75f, m + w * 0.25f), new PointF(m + w * 0.5f, m) }); break;
                    case "proj_save": g.DrawRectangle(penL, m, m, w, w); g.FillRectangle(brA, m + w * 0.2f, m, w * 0.6f, w * 0.3f); g.DrawRectangle(penL, m + w * 0.3f, m + w * 0.5f, w * 0.4f, w * 0.5f); break;
                    case "proj_clear": g.DrawLine(penL, m, m + w * 0.2f, m + w, m + w * 0.2f); g.DrawLine(penL, m, m + w * 0.5f, m + w * 0.7f, m + w * 0.5f); g.DrawLine(penL, m, m + w * 0.8f, m + w * 0.85f, m + w * 0.8f); break;
                    case "proj_color": g.FillEllipse(brA, m, m, w * 0.5f, w * 0.5f); g.FillEllipse(brL, m + w * 0.5f, m, w * 0.5f, w * 0.5f); g.FillEllipse(new SolidBrush(Color.MediumOrchid), m, m + w * 0.5f, w * 0.5f, w * 0.5f); g.FillEllipse(new SolidBrush(Color.Orange), m + w * 0.5f, m + w * 0.5f, w * 0.5f, w * 0.5f); break;
                    case "view_left": g.FillPolygon(brL, new[] { new PointF(m + w * 0.65f, m), new PointF(m + w * 0.2f, m + w / 2), new PointF(m + w * 0.65f, m + w) }); break;
                    case "view_right": g.FillPolygon(brL, new[] { new PointF(m + w * 0.35f, m), new PointF(m + w * 0.8f, m + w / 2), new PointF(m + w * 0.35f, m + w) }); break;
                    case "view_reset": g.DrawArc(penL, m, m, w, w, 30, 280); g.FillPolygon(brL, new[] { new PointF(m + w * 0.82f, m + w * 0.12f), new PointF(m + w * 0.98f, m + w * 0.38f), new PointF(m + w * 0.62f, m + w * 0.4f) }); break;
                    case "calc_play": g.FillPolygon(brA, new[] { new PointF(m + w * 0.25f, m), new PointF(m + w * 0.9f, m + w / 2), new PointF(m + w * 0.25f, m + w) }); break;
                    case "calc_pause": g.FillRectangle(brA, m + w * 0.2f, m + w * 0.2f, w * 0.18f, w * 0.6f); g.FillRectangle(brA, m + w * 0.62f, m + w * 0.2f, w * 0.18f, w * 0.6f); break; // w20
                    case "calc_stop": g.FillRectangle(brA, m + w * 0.15f, m + w * 0.15f, w * 0.7f, w * 0.7f); break;
                    case "calc_reset": g.DrawArc(penA, m, m, w, w, 60, 270); g.FillPolygon(brA, new[] { new PointF(m + w * 0.85f, m + w * 0.1f), new PointF(m + w * 0.9f, m + w * 0.42f), new PointF(m + w * 0.55f, m + w * 0.3f) }); break;
                    case "calc_run": g.FillPolygon(brA, new[] { new PointF(m, m + w * 0.2f), new PointF(m + w * 0.55f, m + w * 0.5f), new PointF(m, m + w * 0.8f) }); g.FillPolygon(brA, new[] { new PointF(m + w * 0.45f, m + w * 0.2f), new PointF(m + w, m + w * 0.5f), new PointF(m + w * 0.45f, m + w * 0.8f) }); break;
                    case "calc_settings": float cx = m + w / 2, cy = m + w / 2, rr = w * 0.42f; for (int i = 0; i < 8; i++) { double a = i * Math.PI / 4; g.DrawLine(penL, cx + (float)Math.Cos(a) * rr * 0.7f, cy + (float)Math.Sin(a) * rr * 0.7f, cx + (float)Math.Cos(a) * rr, cy + (float)Math.Sin(a) * rr); } g.DrawEllipse(penL, cx - rr * 0.55f, cy - rr * 0.55f, rr * 1.1f, rr * 1.1f); break;
                    case "calc_components": g.DrawRectangle(penL, m, m + w * 0.05f, w * 0.45f, w * 0.9f); g.DrawRectangle(penA, m + w * 0.55f, m + w * 0.05f, w * 0.45f, w * 0.9f); break;
                    case "calc_chart": g.DrawLine(penL, m + w * 0.18f, m + w * 0.12f, m + w * 0.18f, m + w * 0.85f); g.DrawLine(penL, m + w * 0.18f, m + w * 0.85f, m + w * 0.9f, m + w * 0.85f); g.DrawLines(penA, new[] { new PointF(m + w * 0.24f, m + w * 0.68f), new PointF(m + w * 0.45f, m + w * 0.32f), new PointF(m + w * 0.62f, m + w * 0.55f), new PointF(m + w * 0.88f, m + w * 0.22f) }); break;
                    case "act_link": g.DrawArc(penA, m, m + w * 0.1f, w * 0.55f, w * 0.55f, 150, 200); g.DrawArc(penA, m + w * 0.45f, m + w * 0.1f, w * 0.55f, w * 0.55f, -30, 200); break;
                    case "act_delete": g.DrawRectangle(penL, m + w * 0.25f, m + w * 0.25f, w * 0.5f, w * 0.6f); g.DrawLine(penA, m + w * 0.2f, m + w * 0.25f, m + w * 0.8f, m + w * 0.25f); g.DrawLine(penA, m + w * 0.35f, m + w * 0.12f, m + w * 0.65f, m + w * 0.12f); g.DrawLine(penL, m + w * 0.4f, m + w * 0.45f, m + w * 0.4f, m + w * 0.7f); g.DrawLine(penL, m + w * 0.6f, m + w * 0.45f, m + w * 0.6f, m + w * 0.7f); break;
                    default: glyph = id.Length > 0 ? char.ToUpperInvariant(id[0]).ToString() : "?"; break;
                }
                if (glyph != null) { var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center }; g.DrawString(glyph, fnt, brL, size / 2f, size / 2f, fmt); }
                if (id != null && id.StartsWith("obj_")) DrawObjectIcon(g, id.Substring(4), m, w, penL, penA, brL, brA);
            }
        }

        private static void DrawObjectIcon(Graphics g, string kind, float m, float w, Pen penL, Pen penA, SolidBrush brL, SolidBrush brA)
        {
            switch (kind)
            {
                case "Tank": g.FillRectangle(brL, m + w * 0.25f, m + w * 0.15f, w * 0.5f, w * 0.8f); g.DrawEllipse(penL, m + w * 0.25f, m + w * 0.75f, w * 0.5f, w * 0.25f); g.DrawLine(penA, m + w * 0.25f, m + w * 0.45f, m + w * 0.75f, m + w * 0.45f); break;
                case "Pump": g.FillPie(brL, m + w * 0.1f, m + w * 0.35f, w * 0.65f, w * 0.65f, 0, 360); g.FillRectangle(brA, m + w * 0.3f, m + w * 0.75f, w * 0.25f, w * 0.25f); g.DrawRectangle(penL, m + w * 0.65f, m + w * 0.5f, w * 0.3f, w * 0.25f); break;
                case "Separator": g.FillEllipse(brL, m, m + w * 0.3f, w, w * 0.55f); g.DrawLine(penA, m + w * 0.05f, m + w * 0.55f, m + w * 0.95f, m + w * 0.55f); break;
                case "Node": g.FillPolygon(brL, new[] { new PointF(m + w * 0.5f, m), new PointF(m + w, m + w * 0.25f), new PointF(m + w, m + w * 0.75f), new PointF(m + w * 0.5f, m + w), new PointF(m, m + w * 0.75f), new PointF(m, m + w * 0.25f) }); g.DrawLine(penA, m + w * 0.5f, m, m + w * 0.5f, m + w); g.DrawLine(penL, m, m + w * 0.25f, m + w, m + w * 0.75f); break;
                case "TerminalPoint": g.DrawLine(penL, m, m + w * 0.5f, m + w * 0.6f, m + w * 0.5f); g.FillPolygon(brA, new[] { new PointF(m + w * 0.55f, m + w * 0.25f), new PointF(m + w * 0.95f, m + w * 0.5f), new PointF(m + w * 0.55f, m + w * 0.75f) }); break;
                case "Furnace": g.FillRectangle(brL, m + w * 0.35f, m, w * 0.3f, w * 0.55f); g.FillPolygon(new SolidBrush(Color.FromArgb(255, 140, 60)), new[] { new PointF(m + w * 0.2f, m + w * 0.55f), new PointF(m + w * 0.5f, m + w * 0.95f), new PointF(m + w * 0.8f, m + w * 0.55f), new PointF(m + w * 0.5f, m + w * 0.7f) }); break;
                case "HeatExchanger": g.FillEllipse(brL, m + w * 0.2f, m + w * 0.2f, w * 0.6f, w * 0.6f); g.DrawLine(penA, m, m + w * 0.35f, m + w, m + w * 0.35f); g.DrawLine(penA, m, m + w * 0.65f, m + w, m + w * 0.65f); break;
                case "Reactor": g.FillRectangle(brL, m + w * 0.25f, m + w * 0.1f, w * 0.5f, w * 0.8f); g.DrawLine(penA, m + w * 0.5f, m + w * 0.1f, m + w * 0.5f, m + w * 0.55f); g.DrawLine(penA, m + w * 0.32f, m + w * 0.62f, m + w * 0.68f, m + w * 0.62f); break;
                case "Cooler": for (int i = 0; i < 3; i++) { double a2 = i * Math.PI / 3; g.DrawLine(penA, m + w * 0.5f - (float)Math.Cos(a2) * w * 0.45f, m + w * 0.5f - (float)Math.Sin(a2) * w * 0.45f, m + w * 0.5f + (float)Math.Cos(a2) * w * 0.45f, m + w * 0.5f + (float)Math.Sin(a2) * w * 0.45f); } break;
                case "Heater": g.FillPolygon(new SolidBrush(Color.FromArgb(255, 120, 70)), new[] { new PointF(m + w * 0.5f, m), new PointF(m + w * 0.8f, m + w * 0.6f), new PointF(m + w * 0.5f, m + w * 0.95f), new PointF(m + w * 0.2f, m + w * 0.6f) }); g.FillEllipse(brL, m + w * 0.35f, m + w * 0.5f, w * 0.3f, w * 0.3f); break;
                case "Sensor":
                    {
                        // Датчик: жёлтый ромб с «термометром» внутри
                        g.FillPolygon(new SolidBrush(Color.FromArgb(255, 215, 0)), new[] {
                            new PointF(m + w * 0.5f, m + w * 0.05f),
                            new PointF(m + w * 0.95f, m + w * 0.5f),
                            new PointF(m + w * 0.5f, m + w * 0.95f),
                            new PointF(m + w * 0.05f, m + w * 0.5f) });
                        g.DrawPolygon(penL, new[] {
                            new PointF(m + w * 0.5f, m + w * 0.05f),
                            new PointF(m + w * 0.95f, m + w * 0.5f),
                            new PointF(m + w * 0.5f, m + w * 0.95f),
                            new PointF(m + w * 0.05f, m + w * 0.5f) });
                        g.DrawLine(new Pen(Color.FromArgb(40, 55, 75), 2f), m + w * 0.5f, m + w * 0.25f, m + w * 0.5f, m + w * 0.7f);
                        g.FillEllipse(new SolidBrush(Color.FromArgb(40, 55, 75)), m + w * 0.42f, m + w * 0.62f, w * 0.16f, w * 0.16f);
                    }
                    break;
                case "Controller":
                    {
                        // PID: прямоугольный щит с надписью PID и полосой MV
                        g.FillRectangle(brL, m + w * 0.1f, m + w * 0.2f, w * 0.8f, w * 0.55f);
                        g.DrawRectangle(penL, m + w * 0.1f, m + w * 0.2f, w * 0.8f, w * 0.55f);
                        using (var f = new Font("Segoe UI", w * 0.32f, FontStyle.Bold, GraphicsUnit.Pixel))
                            g.DrawString("PID", f, brA, m + w * 0.22f, m + w * 0.28f);
                        // Полоса MV
                        g.FillRectangle(brA, m + w * 0.1f, m + w * 0.78f, w * 0.5f, w * 0.1f);
                        g.DrawRectangle(penL, m + w * 0.1f, m + w * 0.78f, w * 0.8f, w * 0.1f);
                    }
                    break;
                default: g.DrawEllipse(penL, m + w * 0.2f, m + w * 0.2f, w * 0.6f, w * 0.6f); g.FillEllipse(brA, m + w * 0.5f - 2f, m + w * 0.5f - 2f, 4f, 4f); break;
            }
        }
    }
}

// ==============================================================================

// ==============================================================================



