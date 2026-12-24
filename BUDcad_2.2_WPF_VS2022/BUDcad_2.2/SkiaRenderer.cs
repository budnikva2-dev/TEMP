

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using SkiaSharp;

namespace TechScheme
{
    /// <summary>
    /// v2.3-w10: опциональный рендер-бэкенд SkiaSharp — экспорт PNG векторной цепочки
    /// (CadExporter.VectorScene → SKCanvas → PNG 4×). Живой рендер канвы остаётся GDI+.
    /// При недоступности нативной Skia методы возвращают false/строку ошибки и НЕ бросают —
    /// GDI+ экспорт 2× продолжает работать.
    /// </summary>
    public static class SkiaRenderer
    {
        private static bool? _available;

        /// <summary>Доступна ли нативная Skia в рантайме (проверка реальным рендером 2×2).</summary>
        public static bool IsAvailable
        {
            get
            {
                if (_available.HasValue) return _available.Value;
                try
                {
                    using (var surface = SKSurface.Create(new SKImageInfo(2, 2, SKColorType.Bgra8888, SKAlphaType.Opaque)))
                        _available = surface != null;
                }
                catch { _available = false; }
                return _available.Value;
            }
        }

        /// <summary>Рендер VectorScene в PNG с масштабом scale. Возвращает null при успехе,
        /// строку-описание при ошибке (включая недоступность Skia).</summary>
        public static string TryRenderToPng(VectorScene scene, int scale, string path, bool includeBackground)
        {
            if (scene == null) return "сцена не задана";
            if (scale < 1) scale = 1;
            if (!IsAvailable) return "SkiaSharp недоступна в рантайме (нативная библиотека)";
            try
            {
                int w = Math.Max(1, scene.Width * scale), h = Math.Max(1, scene.Height * scale);
                using (var surface = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque)))
                {
                    if (surface == null) return "не удалось создать SKSurface";
                    DrawScene(surface.Canvas, scene, scale, includeBackground);
                    using (var img = surface.Snapshot())
                    using (var data = img.Encode(SKEncodedImageFormat.Png, 95))
                    using (var fs = File.Open(path, FileMode.Create, FileAccess.Write))
                        data.SaveTo(fs);
                }
                return null;
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
        }

        // === рендер сцены: семантика 1:1 с CadExporter.SaveSvg ==============================
        private static void DrawScene(SKCanvas canvas, VectorScene scene, int scale, bool includeBackground)
        {
            canvas.Clear(SKColors.White);
            canvas.Scale(scale, scale);
            if (includeBackground)
                using (var p = new SKPaint { Style = SKPaintStyle.Fill, Color = SKColor.Parse("#F6FAFD"), IsAntialias = false })
                    canvas.DrawRect(0, 0, scene.Width, scene.Height, p);
            foreach (var s in scene.Shapes)
            {
                SKPaint fill = null, stroke = null;
                try
                {
                    fill = MakePaint(s, true);
                    stroke = MakePaint(s, false);
                    switch (s.Kind)
                    {
                        case "line":
                            if (s.Points.Count >= 2)
                                canvas.DrawLine(s.Points[0].X, s.Points[0].Y, s.Points[1].X, s.Points[1].Y, stroke);
                            break;
                        case "polyline":
                            if (s.Points.Count >= 2)
                                using (var path = OpenPath(s.Points))
                                    canvas.DrawPath(path, stroke);
                            break;
                        case "polygon":
                            if (s.Points.Count >= 2)
                                using (var path = ClosedPath(s.Points))
                                {
                                    if (fill != null) canvas.DrawPath(path, fill);
                                    canvas.DrawPath(path, stroke);
                                }
                            break;
                        case "rect":
                            if (fill != null) canvas.DrawRect(s.X - s.W / 2, s.Y - s.H / 2, s.W, s.H, fill);
                            canvas.DrawRect(s.X - s.W / 2, s.Y - s.H / 2, s.W, s.H, stroke);
                            break;
                        case "circle":
                            if (fill != null) canvas.DrawCircle(s.X, s.Y, s.W / 2, fill);
                            canvas.DrawCircle(s.X, s.Y, s.W / 2, stroke);
                            break;
                        case "ellipse":
                            if (fill != null) canvas.DrawOval(s.X - s.W / 2, s.Y - s.H / 2, s.W, s.H, fill);
                            canvas.DrawOval(s.X - s.W / 2, s.Y - s.H / 2, s.W, s.H, stroke);
                            break;
                        case "text":
                            DrawText(canvas, s);
                            break;
                    }
                }
                finally
                {
                    if (fill != null) fill.Dispose();
                    if (stroke != null) stroke.Dispose();
                }
            }
        }

        private static SKPaint MakePaint(VectorShape s, bool asFill)
        {
            SKPaint p;
            if (asFill)
            {
                if (s.Fill.IsEmpty || s.Fill.A == 0) return null;
                p = new SKPaint { Style = SKPaintStyle.Fill, Color = new SKColor(s.Fill.R, s.Fill.G, s.Fill.B, s.Fill.A), IsAntialias = true };
            }
            else
            {
                p = new SKPaint { Style = SKPaintStyle.Stroke, Color = new SKColor(s.Stroke.R, s.Stroke.G, s.Stroke.B, s.Stroke.A), StrokeWidth = s.StrokeWidth, IsAntialias = true, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
                if (s.Dashed) p.PathEffect = SKPathEffect.CreateDash(new float[] { 5, 4 }, 0);
            }
            return p;
        }

        private static SKPath OpenPath(List<PointF> pts)
        {
            var path = new SKPath();
            path.MoveTo(pts[0].X, pts[0].Y);
            for (int i = 1; i < pts.Count; i++) path.LineTo(pts[i].X, pts[i].Y);
            return path;
        }

        private static SKPath ClosedPath(List<PointF> pts)
        {
            var path = OpenPath(pts);
            path.Close();
            return path;
        }

        private static void DrawText(SKCanvas canvas, VectorShape s)
        {
            using (var typeface = SKTypeface.FromFamilyName("Segoe UI", s.Bold ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright))
            using (var font = new SKFont(typeface, s.FontSize + 2))
            using (var p = new SKPaint { Color = new SKColor(s.Stroke.R, s.Stroke.G, s.Stroke.B, s.Stroke.A), IsAntialias = true })
            {
                canvas.DrawText(s.Text ?? "", s.X, s.Y + (s.FontSize + 2) * 0.35f, SKTextAlign.Center, font, p);
            }
        }
    }
}



