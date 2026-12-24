

// Экспорт схемы: DXF (AutoCAD), SVG (вектор), PDF (вектор) — линии, тексты, аппараты.
// ============================================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace TechScheme
{
    /// <summary>Векторная фигура экспорта.</summary>
    public class VectorShape
    {
        public string Kind; 
        /// <summary>v25: слой DXF (ARMATURE, BENDS, ...). Пусто — слой по умолчанию для типа фигуры.</summary>
        public string Layer;
        public List<PointF> Points = new List<PointF>();
        public float X, Y, W, H; 
        public string Text; public float FontSize = 8.5f; public bool Bold = false;
        public Color Stroke = Color.Black; public Color Fill = Color.Empty;
        public float StrokeWidth = 1f; public bool Dashed = false;
    }

    public class VectorScene
    {
        public int Width, Height;
        public List<VectorShape> Shapes = new List<VectorShape>();
        public void Add(VectorShape s) { if (s != null) Shapes.Add(s); }
    }

    /// <summary>
    /// Экспорт схемы в DXF (AutoCAD, R12 ASCII), SVG и PDF (вектор или растр).
    /// </summary>
    public static class CadExporter
    {
        public static VectorScene BuildScene(CanvasControl canvas)
        {
            var scene = new VectorScene { Width = Math.Max(1, canvas.Width), Height = Math.Max(1, canvas.Height) };
            // v83 (ревью-2 Н.9): дубликат Id из повреждённого JSON больше не роняет экспорт (ToDictionary)
            var dict = new Dictionary<int, SceneObject>();
            foreach (var o in canvas.Objects)
                if (o != null && !dict.ContainsKey(o.Id)) dict[o.Id] = o;

            // Трубы — под объектами
            foreach (var conn in canvas.Connections)
            {
                if (!dict.TryGetValue(conn.FromId, out var from) || !dict.TryGetValue(conn.ToId, out var to)) continue;
                var path = canvas.ConnectionPathPoints(from, to, conn);
                bool selected = conn == canvas.SelectedConnection;
                Color pipe = selected ? Color.FromArgb(255, 140, 40) : conn.PipeColor;
                Color dark = selected ? Color.FromArgb(170, 80, 0) : ControlPaint.Dark(pipe);
                Color gloss = selected ? Color.FromArgb(255, 220, 160) : ControlPaint.LightLight(pipe);

                scene.Add(new VectorShape { Kind = "polyline", Points = new List<PointF>(path), Stroke = dark, StrokeWidth = 8f });
                scene.Add(new VectorShape { Kind = "polyline", Points = new List<PointF>(path), Stroke = pipe, StrokeWidth = 5.5f });
                scene.Add(new VectorShape { Kind = "polyline", Points = path.Select(p => new PointF(p.X, p.Y - 1.6f)).ToList(), Stroke = gloss, StrokeWidth = 1.6f });
                foreach (var p in new[] { path[0], path[path.Count - 1] })
                    scene.Add(new VectorShape { Kind = "circle", Layer = "PIPES", X = p.X, Y = p.Y, W = 11, H = 11, Stroke = dark, Fill = ControlPaint.Light(pipe), StrokeWidth = 1.3f });

                // Точки перегиба
                var bends = conn.SortedBendPoints(from);
                for (int i = 1; i < path.Count - 1 && i - 1 < bends.Count; i++)
                {
                    var p = path[i];
                    var bp = bends[i - 1];
                    scene.Add(new VectorShape { Kind = "circle", Layer = "BENDS", X = p.X, Y = p.Y, W = 16, H = 16, Stroke = Color.FromArgb(120, 140, 162), Fill = Color.FromArgb(240, 246, 251), StrokeWidth = 1.4f });
                    if (Math.Abs(bp.Elevation) > 0.005)
                        scene.Add(new VectorShape { Kind = "text", Layer = "BENDS", Text = (bp.Elevation > 0 ? "▲" : "▼") + Math.Abs(bp.Elevation).ToString("0.##") + " м", X = p.X, Y = p.Y + 13, FontSize = 7.25f });
                }

                // Арматура в середине пути
                if (conn.HasFittings)
                {
                    double avgOpen = 0.0; int cnt = 0; // v83 (ревью-2 Н.1): было 1.0 — при арматуре Open>0 avgOpen>1 → ArgumentException в FromArgb
                    foreach (var br in conn.Branches ?? new List<ArmatureBranch>())
                        if (br?.Fittings != null) foreach (var f in br.Fittings) { avgOpen += f.Open; cnt++; }
                    if (cnt > 0) avgOpen /= cnt;
                    avgOpen = Math.Max(0.0, Math.Min(1.0, avgOpen)); // v83 (ревью-2 Н.1): кламп как в DrawFittingIcon
                    int red = (int)(255 * (1 - avgOpen)); int green = (int)(255 * avgOpen);
                    var stateCol = Color.FromArgb(255, red, green, 0);
                    var m = PathPointAtFraction(path, 0.5f);
                    scene.Add(new VectorShape { Kind = "circle", Layer = "ARMATURE", X = m.X, Y = m.Y, W = 28, H = 28, Stroke = Color.FromArgb(0, 150, 136), Fill = stateCol, StrokeWidth = 1.8f });
                }

                // Подпись трубы
                string label = conn.Name + " • " + conn.Capacity.ToString("0.#") + " м³/ч";
                var hyd = canvas.HydraulicResult?.FindEdge(conn.Id);
                if (hyd != null)
                {
                    label = conn.Name + " • Q=" + Math.Abs(hyd.Q * 3600.0).ToString("0.##") + " м³/ч • ΔP=" + hyd.Dp.ToString("0.###") + " бар";
                    if (!double.IsNaN(hyd.TIn)) label += " • T=" + hyd.TIn.ToString("0.#") + "°C";
                }
                var midLabel = PathPointAtFraction(path, 0.5f); midLabel.Y -= 16;
                scene.Add(new VectorShape { Kind = "text", Text = label, X = midLabel.X, Y = midLabel.Y, FontSize = 8.5f, Bold = true, Stroke = Color.FromArgb(40, 55, 75) });
            }

            // Объекты
            foreach (var o in canvas.Objects.OrderBy(canvas.DepthOfPublic))
                AddObjectShapes(scene, canvas, o);

            // v44 (аудит 2.21): конвенция экспорта зафиксирована в самом файле — арматура
            // отображается по ЗАДАННОМУ положению (Open). Фактическое (ActualOpen) — на канве.
            scene.Add(new VectorShape { Kind = "text", Layer = "INFO", Text = "Арматура в экспорте: заданное положение (Open), не фактическое", X = 24f, Y = 30f, FontSize = 8f, Stroke = System.Drawing.Color.FromArgb(120, 130, 140) });
            return scene;
        }

        private static PointF PathPointAtFraction(List<PointF> pts, float fraction)
        {
            if (pts.Count == 0) return PointF.Empty;
            if (pts.Count == 1 || fraction <= 0) return pts[0];
            float total = 0; var lens = new List<float>();
            for (int i = 1; i < pts.Count; i++)
            {
                float l = (float)Math.Sqrt((pts[i].X - pts[i - 1].X) * (pts[i].X - pts[i - 1].X) + (pts[i].Y - pts[i - 1].Y) * (pts[i].Y - pts[i - 1].Y));
                lens.Add(l); total += l;
            }
            float target = Math.Max(0f, Math.Min(1f, fraction)) * total;
            float acc = 0;
            for (int i = 1; i < pts.Count; i++)
            {
                float l = lens[i - 1];
                if (acc + l >= target && l > 0.0001f)
                {
                    float t = (target - acc) / l;
                    return new PointF(pts[i - 1].X + (pts[i].X - pts[i - 1].X) * t, pts[i - 1].Y + (pts[i].Y - pts[i - 1].Y) * t);
                }
                acc += l;
            }
            return pts[pts.Count - 1];
        }

        private static void AddObjectShapes(VectorScene scene, CanvasControl canvas, SceneObject o)
        {
            float r = Math.Max(4f, o.DrawRadius * canvas.Scale);
            PointF baseC = canvas.Project(o.X, o.Y, o.Elevation);
            PointF topC = canvas.Project(o.X, o.Y, o.Elevation + o.Height);
            float ry = Math.Max(2f, r * 0.32f);
            Color fill = o.FillColor, line = o.OutlineColor;

            switch (o.Kind)
            {
                case ObjectKind.Tank:
                case ObjectKind.Separator:
                case ObjectKind.Reactor:
                    if (o.VesselShape == VesselShape.Horizontal)
                    {
                        // v81 (ревью Р.20): вырожденные габариты — fallback на DrawRadius × 2
                        double vLen81 = o.VesselLength > 0 ? o.VesselLength : o.DrawRadius * 2.0;
                        double vDia81 = o.VesselDiameter > 0 ? o.VesselDiameter : o.DrawRadius * 2.0;
                        PointF pTopL = canvas.Project((float)(o.X - vLen81 / 2.0), o.Y, (float)(o.Elevation + vDia81 / 2.0));
                        PointF pBotR = canvas.Project((float)(o.X + vLen81 / 2.0), o.Y, (float)(o.Elevation - vDia81 / 2.0));
                        scene.Add(new VectorShape { Kind = "rect", X = (pTopL.X + pBotR.X) / 2f, Y = (pTopL.Y + pBotR.Y) / 2f, W = Math.Max(4f, pBotR.X - pTopL.X), H = Math.Max(4f, pBotR.Y - pTopL.Y), Fill = fill, Stroke = line, StrokeWidth = 1.4f });
                    }
                    else
                    {
                        scene.Add(new VectorShape { Kind = "rect", X = baseC.X, Y = (topC.Y + baseC.Y) / 2f, W = r * 2, H = Math.Max(2f, baseC.Y - topC.Y), Fill = fill, Stroke = line, StrokeWidth = 1.4f });
                        scene.Add(new VectorShape { Kind = "ellipse", X = baseC.X, Y = topC.Y, W = r * 2, H = ry * 2, Fill = fill, Stroke = line, StrokeWidth = 1.4f });
                        scene.Add(new VectorShape { Kind = "ellipse", X = baseC.X, Y = baseC.Y, W = r * 2, H = ry * 2, Fill = fill, Stroke = line, StrokeWidth = 1.4f });
                    }
                    break;
                case ObjectKind.Pump:
                    scene.Add(new VectorShape { Kind = "circle", X = baseC.X, Y = baseC.Y, W = r * 1.7f, H = r * 1.7f, Fill = fill, Stroke = line, StrokeWidth = 1.4f });
                    scene.Add(new VectorShape { Kind = "rect", X = baseC.X + r * 0.9f, Y = baseC.Y, W = r * 0.9f, H = r * 0.7f, Fill = fill, Stroke = line, StrokeWidth = 1.2f });
                    break;
                case ObjectKind.HeatExchanger:
                    scene.Add(new VectorShape { Kind = "ellipse", X = baseC.X, Y = baseC.Y, W = r * 2, H = r * 1.2f, Fill = fill, Stroke = line, StrokeWidth = 1.4f });
                    scene.Add(new VectorShape { Kind = "line", Points = { new PointF(baseC.X - r, baseC.Y - r * 0.3f), new PointF(baseC.X + r, baseC.Y - r * 0.3f) }, Stroke = line, StrokeWidth = 1.2f });
                    scene.Add(new VectorShape { Kind = "line", Points = { new PointF(baseC.X - r, baseC.Y + r * 0.3f), new PointF(baseC.X + r, baseC.Y + r * 0.3f) }, Stroke = line, StrokeWidth = 1.2f });
                    break;
                case ObjectKind.Furnace:
                    scene.Add(new VectorShape { Kind = "rect", X = baseC.X, Y = (topC.Y + baseC.Y) / 2f, W = r * 1.6f, H = Math.Max(2f, baseC.Y - topC.Y), Fill = fill, Stroke = line, StrokeWidth = 1.4f });
                    scene.Add(new VectorShape { Kind = "polygon", Points = FlamePoly(baseC, r), Stroke = Color.FromArgb(255, 120, 30), Fill = Color.FromArgb(255, 160, 60), StrokeWidth = 1f });
                    break;
                case ObjectKind.Sensor:
                    scene.Add(new VectorShape { Kind = "polygon", Points = new List<PointF> { new PointF(baseC.X, baseC.Y - r * 0.9f), new PointF(baseC.X + r * 0.9f, baseC.Y), new PointF(baseC.X, baseC.Y + r * 0.9f), new PointF(baseC.X - r * 0.9f, baseC.Y) }, Stroke = Color.FromArgb(200, 160, 0), Fill = Color.FromArgb(255, 215, 0), StrokeWidth = 1.2f });
                    break;
                case ObjectKind.Controller:
                    scene.Add(new VectorShape { Kind = "rect", X = baseC.X, Y = baseC.Y, W = r * 1.7f, H = r * 1.1f, Fill = fill, Stroke = line, StrokeWidth = 1.3f });
                    scene.Add(new VectorShape { Kind = "text", Text = "PID", X = baseC.X, Y = baseC.Y, FontSize = 8, Bold = true, Stroke = Color.FromArgb(0, 110, 100) });
                    break;
                case ObjectKind.Node:
                    {
                        var hex = new List<PointF>();
                        for (int i = 0; i < 6; i++)
                        {
                            double a = i * Math.PI / 3;
                            hex.Add(new PointF(baseC.X + (float)Math.Cos(a) * r * 0.9f, baseC.Y + (float)Math.Sin(a) * r * 0.9f));
                        }
                        scene.Add(new VectorShape { Kind = "polygon", Points = hex, Fill = fill, Stroke = line, StrokeWidth = 1.3f });
                    }
                    break;
                case ObjectKind.TerminalPoint:
                    scene.Add(new VectorShape { Kind = "circle", X = baseC.X, Y = baseC.Y, W = r, H = r, Fill = fill, Stroke = line, StrokeWidth = 1.2f });
                    break;
                case ObjectKind.Heater:
                case ObjectKind.Cooler:
                    scene.Add(new VectorShape { Kind = "circle", X = baseC.X, Y = baseC.Y, W = r * 1.5f, H = r * 1.5f, Fill = fill, Stroke = line, StrokeWidth = 1.4f });
                    break;
                case ObjectKind.Compressor: // v2.3-w16 (п.10): корпус с рёбрами вместо круга-заглушки
                    scene.Add(new VectorShape { Kind = "rect", X = baseC.X, Y = (topC.Y + baseC.Y) / 2f, W = r * 1.6f, H = Math.Max(2f, baseC.Y - topC.Y), Fill = fill, Stroke = line, StrokeWidth = 1.4f });
                    scene.Add(new VectorShape { Kind = "line", Points = { new PointF(baseC.X - r * 0.8f, baseC.Y - r * 0.2f), new PointF(baseC.X + r * 0.8f, baseC.Y - r * 0.2f) }, Stroke = line, StrokeWidth = 1f });
                    scene.Add(new VectorShape { Kind = "line", Points = { new PointF(baseC.X - r * 0.8f, baseC.Y + r * 0.2f), new PointF(baseC.X + r * 0.8f, baseC.Y + r * 0.2f) }, Stroke = line, StrokeWidth = 1f });
                    break;
                case ObjectKind.Ejector: // v2.3-w16 (п.10): конус с соплом
                    scene.Add(new VectorShape { Kind = "polygon", Points = new List<PointF> { new PointF(baseC.X - r, baseC.Y - r * 0.5f), new PointF(baseC.X + r * 0.9f, baseC.Y - r * 0.18f), new PointF(baseC.X + r * 0.9f, baseC.Y + r * 0.18f), new PointF(baseC.X - r, baseC.Y + r * 0.5f) }, Fill = fill, Stroke = line, StrokeWidth = 1.3f });
                    break;
                default:
                    scene.Add(new VectorShape { Kind = "circle", X = baseC.X, Y = baseC.Y, W = r * 1.6f, H = r * 1.6f, Fill = fill, Stroke = line, StrokeWidth = 1.3f });
                    break;
            }

            if (!string.IsNullOrEmpty(o.Label))
                scene.Add(new VectorShape { Kind = "text", Text = o.Label, X = baseC.X, Y = baseC.Y - r * 1.5f, FontSize = 9, Bold = true, Stroke = Color.FromArgb(25, 35, 50) });
        }

        private static List<PointF> FlamePoly(PointF c, float r)
        {
            return new List<PointF>
            {
                new PointF(c.X - r * 0.4f, c.Y),
                new PointF(c.X, c.Y + r * 0.7f),
                new PointF(c.X + r * 0.4f, c.Y),
                new PointF(c.X, c.Y - r * 0.35f)
            };
        }

        // ============================== DXF ====================================
        public static void SaveDxf(VectorScene scene, string path)
        {
            var sb = new StringBuilder();
            Action<string, string> w = (code, v) => sb.Append(code).Append('\n').Append(v).Append('\n');
            Func<float, string> n = v => v.ToString("0.####", CultureInfo.InvariantCulture);
            Func<float, float> fy = y => scene.Height - y;

            w("0", "SECTION"); w("2", "HEADER");
            w("9", "$ACADVER"); w("1", "AC1009");
            w("9", "$INSUNITS"); w("70", "4");
            w("0", "ENDSEC");
            // v25: таблица слоёв — раскладка схемы по слоям AutoCAD (цвета ACI)
            var layers = new (string Name, int Color)[] {
                ("SCHEME", 8),   // вспомогательные линии/рамки
                ("PIPES", 5),    // трубопроводы (синий)
                ("OBJECTS", 7),  // аппараты (чёрный/белый)
                ("LABELS", 30),  // подписи (оранжевый)
                ("ARMATURE", 3), // арматура (зелёный)
                ("BENDS", 9),    // отводы и отметки высот (светло-серый)
                ("INFO", 9)      // v81 (ревью Р.20): служебные пометки экспорта (выноска арматуры)
            };
            w("0", "SECTION"); w("2", "TABLES");
            w("0", "TABLE"); w("2", "LAYER"); w("70", layers.Length.ToString());
            foreach (var layer in layers)
            {
                w("0", "LAYER"); w("2", layer.Name); w("70", "0"); w("62", layer.Color.ToString()); w("6", "CONTINUOUS");
            }
            w("0", "ENDTAB");
            w("0", "ENDSEC");
            w("0", "SECTION"); w("2", "ENTITIES");

            foreach (var s in scene.Shapes)
            {
                switch (s.Kind)
                {
                    case "line":
                        w("0", "LINE"); w("8", LayerOf(s, "SCHEME"));
                        w("10", n(s.Points[0].X)); w("20", n(fy(s.Points[0].Y))); w("30", "0");
                        w("11", n(s.Points[1].X)); w("21", n(fy(s.Points[1].Y))); w("31", "0");
                        break;
                    case "polyline":
                        for (int i = 1; i < s.Points.Count; i++)
                        {
                            w("0", "LINE"); w("8", LayerOf(s, "PIPES"));
                            w("10", n(s.Points[i - 1].X)); w("20", n(fy(s.Points[i - 1].Y))); w("30", "0");
                            w("11", n(s.Points[i].X)); w("21", n(fy(s.Points[i].Y))); w("31", "0");
                        }
                        break;
                    case "polygon":
                        for (int i = 0; i < s.Points.Count; i++)
                        {
                            var a = s.Points[i]; var b = s.Points[(i + 1) % s.Points.Count];
                            w("0", "LINE"); w("8", LayerOf(s, "OBJECTS"));
                            w("10", n(a.X)); w("20", n(fy(a.Y))); w("30", "0");
                            w("11", n(b.X)); w("21", n(fy(b.Y))); w("31", "0");
                        }
                        break;
                    case "rect":
                        {
                            float x1 = s.X - s.W / 2, x2 = s.X + s.W / 2, y1 = fy(s.Y) - s.H / 2, y2 = fy(s.Y) + s.H / 2;
                            w("0", "POLYLINE"); w("8", LayerOf(s, "OBJECTS")); w("66", "1"); w("70", "1");
                            w("10", "0"); w("20", "0"); w("30", "0");
                            foreach (var (vx, vy) in new[] { (x1, y1), (x2, y1), (x2, y2), (x1, y2) })
                            {
                                w("0", "VERTEX"); w("8", LayerOf(s, "OBJECTS"));
                                w("10", n(vx)); w("20", n(vy)); w("30", "0");
                            }
                            w("0", "SEQEND");
                        }
                        break;
                    case "circle":
                        w("0", "CIRCLE"); w("8", LayerOf(s, "OBJECTS"));
                        w("10", n(s.X)); w("20", n(fy(s.Y))); w("30", "0"); w("40", n(s.W / 2f));
                        break;
                    case "ellipse":
                        {
                            float rx = s.W / 2, ry2 = s.H / 2;
                            w("0", "POLYLINE"); w("8", LayerOf(s, "OBJECTS")); w("66", "1"); w("70", "1");
                            w("10", "0"); w("20", "0"); w("30", "0");
                            for (int i = 0; i < 24; i++)
                            {
                                double a = i * 2 * Math.PI / 24;
                                w("0", "VERTEX"); w("8", LayerOf(s, "OBJECTS"));
                                w("10", n(s.X + (float)Math.Cos(a) * rx)); w("20", n(fy(s.Y) + (float)Math.Sin(a) * ry2)); w("30", "0");
                            }
                            w("0", "SEQEND");
                        }
                        break;
                    case "text":
                        w("0", "TEXT"); w("8", LayerOf(s, "LABELS"));
                        w("10", n(s.X)); w("20", n(fy(s.Y))); w("30", "0");
                        w("40", n(Math.Max(2.5f, s.FontSize * 1.4f)));
                        w("1", ToDxfText(s.Text ?? ""));
                        w("72", "1"); w("73", "2");
                        w("11", n(s.X)); w("21", n(fy(s.Y))); w("31", "0");
                        break;
                }
            }

            w("0", "ENDSEC");
            w("0", "EOF");
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }

        /// <summary>v25: слой DXF-примитива. Явный VectorShape.Layer приоритетен;
        /// иначе — слой по умолчанию для типа фигуры.</summary>
        private static string LayerOf(VectorShape s, string fallback)
            => string.IsNullOrEmpty(s.Layer) ? fallback : s.Layer;

        private static string ToDxfText(string s)
        {
            var sb = new StringBuilder();
            foreach (char ch in s)
            {
                if (ch <= 127) sb.Append(ch);
                else sb.Append("\\U+").Append(((int)ch).ToString("X4"));
            }
            return sb.ToString();
        }

        // ============================== SVG ====================================
        public static void SaveSvg(VectorScene scene, string path, bool includeBackground)
        {
            string Col(Color c) => c.A != 255
                ? "rgba(" + c.R + "," + c.G + "," + c.B + "," + (c.A / 255.0).ToString("0.###", CultureInfo.InvariantCulture) + ")"
                : "#" + c.ToArgb().ToString("X8").Substring(2); // v81 (Р.20): альфа не теряется
            string Num(float v) => (float.IsNaN(v) || float.IsInfinity(v)) ? "0" : v.ToString("0.###", CultureInfo.InvariantCulture);
            var sb = new StringBuilder();
            sb.AppendLine("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"" + scene.Width + "\" height=\"" + scene.Height + "\" viewBox=\"0 0 " + scene.Width + " " + scene.Height + "\">");
            if (includeBackground)
                sb.AppendLine("<rect x=\"0\" y=\"0\" width=\"" + scene.Width + "\" height=\"" + scene.Height + "\" fill=\"#F6FAFD\"/>");
            foreach (var s in scene.Shapes)
            {
                string stroke = Col(s.Stroke);
                string sw = Num(s.StrokeWidth);
                string dash = s.Dashed ? " stroke-dasharray=\"5 4\"" : "";
                switch (s.Kind)
                {
                    case "line":
                        sb.AppendLine("<line x1=\"" + Num(s.Points[0].X) + "\" y1=\"" + Num(s.Points[0].Y) + "\" x2=\"" + Num(s.Points[1].X) + "\" y2=\"" + Num(s.Points[1].Y) + "\" stroke=\"" + stroke + "\" stroke-width=\"" + sw + "\" stroke-linecap=\"round\"" + dash + "/>");
                        break;
                    case "polyline":
                        sb.AppendLine("<polyline points=\"" + string.Join(" ", s.Points.Select(p => Num(p.X) + "," + Num(p.Y))) + "\" fill=\"none\" stroke=\"" + stroke + "\" stroke-width=\"" + sw + "\" stroke-linecap=\"round\" stroke-linejoin=\"round\"" + dash + "/>");
                        break;
                    case "polygon":
                        sb.AppendLine("<polygon points=\"" + string.Join(" ", s.Points.Select(p => Num(p.X) + "," + Num(p.Y))) + "\" stroke=\"" + stroke + "\" stroke-width=\"" + sw + "\" fill=\"" + (s.Fill.IsEmpty ? "none" : Col(s.Fill)) + "\" stroke-linejoin=\"round\"/>");
                        break;
                    case "rect":
                        sb.AppendLine("<rect x=\"" + Num(s.X - s.W / 2) + "\" y=\"" + Num(s.Y - s.H / 2) + "\" width=\"" + Num(s.W) + "\" height=\"" + Num(s.H) + "\" stroke=\"" + stroke + "\" stroke-width=\"" + sw + "\" fill=\"" + (s.Fill.IsEmpty ? "none" : Col(s.Fill)) + "\"/>");
                        break;
                    case "circle":
                        sb.AppendLine("<circle cx=\"" + Num(s.X) + "\" cy=\"" + Num(s.Y) + "\" r=\"" + Num(s.W / 2) + "\" stroke=\"" + stroke + "\" stroke-width=\"" + sw + "\" fill=\"" + (s.Fill.IsEmpty ? "none" : Col(s.Fill)) + "\"/>");
                        break;
                    case "ellipse":
                        sb.AppendLine("<ellipse cx=\"" + Num(s.X) + "\" cy=\"" + Num(s.Y) + "\" rx=\"" + Num(s.W / 2) + "\" ry=\"" + Num(s.H / 2) + "\" stroke=\"" + stroke + "\" stroke-width=\"" + sw + "\" fill=\"" + (s.Fill.IsEmpty ? "none" : Col(s.Fill)) + "\"/>");
                        break;
                    case "text":
                        string esc = (s.Text ?? "").Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
                        sb.AppendLine("<text x=\"" + Num(s.X) + "\" y=\"" + Num(s.Y) + "\" text-anchor=\"middle\" dominant-baseline=\"middle\" font-family=\"Segoe UI, Arial, sans-serif\" font-size=\"" + Num(s.FontSize + 2) + "\" " + (s.Bold ? "font-weight=\"bold\" " : "") + "fill=\"" + stroke + "\">" + esc + "</text>");
                        break;
                }
            }
            sb.AppendLine("</svg>");
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }

        // ============================== PDF (Векторный) ====================================
        public static void SavePdf(VectorScene scene, string path)
        {
            var ops = new StringBuilder();
            Func<float, string> n = v => (float.IsNaN(v) || float.IsInfinity(v)) ? "0" : v.ToString("0.###", CultureInfo.InvariantCulture);
            Func<float, float> fy = y => scene.Height - y;

            void Stroke(Color c, float w, bool dashed)
            {
                if (w <= 0) w = 1;
                ops.Append(n(c.R / 255f)).Append(' ').Append(n(c.G / 255f)).Append(' ').Append(n(c.B / 255f)).AppendLine(" RG");
                ops.Append(n(c.R / 255f)).Append(' ').Append(n(c.G / 255f)).Append(' ').Append(n(c.B / 255f)).AppendLine(" rg");
                ops.Append(n(w)).AppendLine(" w");
                ops.AppendLine(dashed ? "[5 4] 0 d" : "[] 0 d");
                ops.AppendLine("1 J 1 j");
            }

            void Path(List<PointF> pts, bool closed, bool fill, int startIdx = 0)
            {
                if (pts.Count - startIdx < 2) return;
                ops.Append(n(pts[startIdx].X)).Append(' ').Append(n(fy(pts[startIdx].Y))).AppendLine(" m");
                for (int i = startIdx + 1; i < pts.Count; i++)
                    ops.Append(n(pts[i].X)).Append(' ').Append(n(fy(pts[i].Y))).AppendLine(" l");
                if (closed) ops.AppendLine("h");
                ops.AppendLine(fill ? "f*" : "S");
            }

            foreach (var s in scene.Shapes)
            {
                if (s.Kind == "text") { AddTextAsOutlines(scene, s, ops, n, fy); continue; }
                switch (s.Kind)
                {
                    case "line":
                        Stroke(s.Stroke, s.StrokeWidth, s.Dashed);
                        Path(new List<PointF> { s.Points[0], s.Points[1] }, false, false);
                        break;
                    case "polyline":
                        Stroke(s.Stroke, s.StrokeWidth, s.Dashed);
                        Path(s.Points, false, false);
                        break;
                    case "polygon":
                        Stroke(s.Stroke, s.StrokeWidth, s.Dashed);
                        if (!s.Fill.IsEmpty)
                        {
                            ops.Append(n(s.Fill.R / 255f)).Append(' ').Append(n(s.Fill.G / 255f)).Append(' ').Append(n(s.Fill.B / 255f)).AppendLine(" rg");
                            Path(s.Points, true, true);
                        }
                        Path(s.Points, true, false);
                        break;
                    case "rect":
                        Stroke(s.Stroke, s.StrokeWidth, s.Dashed);
                        Path(new List<PointF>
                        {
                            new PointF(s.X - s.W / 2, s.Y - s.H / 2),
                            new PointF(s.X + s.W / 2, s.Y - s.H / 2),
                            new PointF(s.X + s.W / 2, s.Y + s.H / 2),
                            new PointF(s.X - s.W / 2, s.Y + s.H / 2)
                        }, true, !s.Fill.IsEmpty);
                        break;
                    case "circle":
                        {
                            Stroke(s.Stroke, s.StrokeWidth, s.Dashed);
                            var pts = EllipsePts(s.X, s.Y, s.W / 2, s.H / 2, 36);
                            if (!s.Fill.IsEmpty)
                            {
                                ops.Append(n(s.Fill.R / 255f)).Append(' ').Append(n(s.Fill.G / 255f)).Append(' ').Append(n(s.Fill.B / 255f)).AppendLine(" rg");
                                Path(pts, true, true);
                            }
                            Path(pts, true, false);
                        }
                        break;
                    case "ellipse":
                        {
                            Stroke(s.Stroke, s.StrokeWidth, s.Dashed);
                            var pts = EllipsePts(s.X, s.Y, s.W / 2, s.H / 2, 36);
                            if (!s.Fill.IsEmpty)
                            {
                                ops.Append(n(s.Fill.R / 255f)).Append(' ').Append(n(s.Fill.G / 255f)).Append(' ').Append(n(s.Fill.B / 255f)).AppendLine(" rg");
                                Path(pts, true, true);
                            }
                            Path(pts, true, false);
                        }
                        break;
                }
            }

            string content = ops.ToString();
            byte[] streamBytes = new UTF8Encoding(false).GetBytes(content);

            using (var pdf = new FileStream(path, FileMode.Create, FileAccess.Write))
            {
                var offsets = new List<long>();
                Action<string> writeStr = t => {
                    var b = Encoding.ASCII.GetBytes(t + "\r\n");
                    pdf.Write(b, 0, b.Length);
                };

                void WriteObj(string body)
                {
                    offsets.Add(pdf.Position);
                    writeStr(body);
                }

                var header = Encoding.ASCII.GetBytes("%PDF-1.4\r\n%\xE2\xE3\xCF\xD3\r\n");
                pdf.Write(header, 0, header.Length);

                WriteObj("1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj");
                WriteObj("2 0 obj\n<< /Type /Pages /Kids [3 0 R] /Count 1 >>\nendobj");
                WriteObj($"3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {scene.Width} {scene.Height}] /Contents 4 0 R /Resources << >> >>\nendobj");

                offsets.Add(pdf.Position);
                writeStr($"4 0 obj\n<< /Length {streamBytes.Length} >>\nstream");
                pdf.Write(streamBytes, 0, streamBytes.Length);
                writeStr("endstream\nendobj");

                long xrefPos = pdf.Position;
                writeStr("xref");
                writeStr($"0 {offsets.Count + 1}");
                writeStr("0000000000 65535 f");
                foreach (var off in offsets)
                {
                    writeStr($"{off:D10} 00000 n");
                }
                writeStr("trailer");
                writeStr($"<< /Size {offsets.Count + 1} /Root 1 0 R >>");
                writeStr("startxref");
                writeStr($"{xrefPos}");
                writeStr("%%EOF");
            }
        }

        // ============================== PDF (Растровый) ====================================
        public static void SavePdfBitmap(Bitmap bmp, string path)
        {
            // Конвертируем в 24-bit RGB (без альфа-канала) для идеальной совместимости с DCTDecode
            using (var cleanBmp = new Bitmap(bmp.Width, bmp.Height, System.Drawing.Imaging.PixelFormat.Format24bppRgb))
            {
                using (var g = Graphics.FromImage(cleanBmp))
                {
                    g.Clear(Color.White);
                    g.DrawImage(bmp, 0, 0);
                }

                using (var ms = new MemoryStream())
                {
                    // Сохраняем в JPEG
                    var encoder = System.Drawing.Imaging.ImageCodecInfo.GetImageEncoders().FirstOrDefault(c => c.FormatID == System.Drawing.Imaging.ImageFormat.Jpeg.Guid);
                    if (encoder != null)
                    {
                        using (var ep = new System.Drawing.Imaging.EncoderParameters(1))
                        {
                            ep.Param[0] = new System.Drawing.Imaging.EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 95L);
                            cleanBmp.Save(ms, encoder, ep);
                        }
                    }
                    else
                    {
                        cleanBmp.Save(ms, System.Drawing.Imaging.ImageFormat.Jpeg);
                    }

                    byte[] imgBytes = ms.ToArray();

                    using (var pdf = new FileStream(path, FileMode.Create, FileAccess.Write))
                    {
                        var offsets = new List<long>();
                        Action<string> writeStr = t => {
                            var b = Encoding.ASCII.GetBytes(t + "\r\n");
                            pdf.Write(b, 0, b.Length);
                        };

                        void WriteObj(string body)
                        {
                            offsets.Add(pdf.Position);
                            writeStr(body);
                        }

                        // Заголовок PDF
                        var header = Encoding.ASCII.GetBytes("%PDF-1.4\r\n%\xE2\xE3\xCF\xD3\r\n");
                        pdf.Write(header, 0, header.Length);

                        // Структура документа
                        WriteObj("1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj");
                        WriteObj("2 0 obj\n<< /Type /Pages /Kids [3 0 R] /Count 1 >>\nendobj");
                        WriteObj($"3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {cleanBmp.Width} {cleanBmp.Height}] /Contents 4 0 R /Resources << /XObject << /Im1 5 0 R >> >> >>\nendobj");

                        // Content Stream (команда отрисовки)
                        string content = $"q\n{cleanBmp.Width} 0 0 {cleanBmp.Height} 0 0 cm\n/Im1 Do\nQ\n";
                        byte[] contentBytes = Encoding.ASCII.GetBytes(content);
                        offsets.Add(pdf.Position);
                        writeStr($"4 0 obj\n<< /Length {contentBytes.Length} >>\nstream");
                        pdf.Write(contentBytes, 0, contentBytes.Length);
                        writeStr("endstream\nendobj");

                        // Image Stream (бинарные данные JPEG)
                        offsets.Add(pdf.Position);
                        writeStr($"5 0 obj\n<< /Type /XObject /Subtype /Image /Width {cleanBmp.Width} /Height {cleanBmp.Height} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length {imgBytes.Length} >>\nstream");
                        pdf.Write(imgBytes, 0, imgBytes.Length);
                        writeStr("endstream\nendobj");

                        // Таблица XRef
                        long xrefPos = pdf.Position;
                        writeStr("xref");
                        writeStr($"0 {offsets.Count + 1}");
                        writeStr("0000000000 65535 f");
                        foreach (var off in offsets)
                        {
                            writeStr($"{off:D10} 00000 n");
                        }

                        // Trailer
                        writeStr("trailer");
                        writeStr($"<< /Size {offsets.Count + 1} /Root 1 0 R >>");
                        writeStr("startxref");
                        writeStr($"{xrefPos}");
                        writeStr("%%EOF");
                    }
                }
            }
        }

        private static List<PointF> EllipsePts(float cx, float cy, float rx, float ry, int steps)
        {
            var pts = new List<PointF>();
            for (int i = 0; i < steps; i++)
            {
                double a = i * 2 * Math.PI / steps;
                pts.Add(new PointF(cx + (float)Math.Cos(a) * rx, cy + (float)Math.Sin(a) * ry));
            }
            return pts;
        }

        private static void AddTextAsOutlines(VectorScene scene, VectorShape s, StringBuilder ops,
            Func<float, string> n, Func<float, float> fy)
        {
            if (string.IsNullOrEmpty(s.Text)) return;
            try
            {
                using (var gp = new GraphicsPath())
                {
                    var style = (s.Bold ? FontStyle.Bold : FontStyle.Regular);
                    using (var fam = new FontFamily("Segoe UI"))
                    {
                        var fmt = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                        gp.AddString(s.Text, fam, (int)style, Math.Max(1f, s.FontSize * 1.2f), new PointF(s.X, s.Y), fmt);
                    }
                    gp.Flatten(new Matrix(), 0.5f);
                    var pts = gp.PathPoints;
                    var types = gp.PathTypes;
                    if (pts == null || pts.Length == 0) return;

                    ops.Append(n(s.Stroke.R / 255f)).Append(' ').Append(n(s.Stroke.G / 255f)).Append(' ').Append(n(s.Stroke.B / 255f)).AppendLine(" rg");

                    int start = -1;
                    for (int i = 0; i < pts.Length; i++)
                    {
                        byte t = (byte)(types[i] & 0x07);
                        bool close = (types[i] & 0x80) != 0;
                        if (t == 0) { if (start >= 0 && i - 1 >= start) PathSeg(ops, pts, start, i - 1, fy, n); start = i; }
                    }
                    if (start >= 0 && pts.Length - 1 >= start) PathSeg(ops, pts, start, pts.Length - 1, fy, n);
                }
            }
            catch { /* страховка v55.18: экспорт DXF: сбой вспомогательного шага не влияет на расчёт */ }
        }

        private static void PathSeg(StringBuilder ops, PointF[] pts, int a, int b, Func<float, float> fy, Func<float, string> n)
        {
            if (b - a < 1) return;
            ops.Append(n(pts[a].X)).Append(' ').Append(n(fy(pts[a].Y))).AppendLine(" m");
            for (int i = a + 1; i <= b; i++)
                ops.Append(n(pts[i].X)).Append(' ').Append(n(fy(pts[i].Y))).AppendLine(" l");
            ops.AppendLine("h f*");
        }
    }
}



