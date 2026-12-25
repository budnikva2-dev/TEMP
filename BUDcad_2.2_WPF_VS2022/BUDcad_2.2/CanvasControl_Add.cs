

// Partial канвы: отрисовка аппаратов (2.5D-примитивы), штриховка, подписи, сетка и легенда.
// ============================================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Windows.Forms;

namespace TechScheme
{
    public partial class CanvasControl
    {
        private static readonly Color InkOutline = Color.FromArgb(52, 64, 84);
        private static readonly Color SteelBody = Color.FromArgb(178, 186, 198);
        private float SinPitch => (float)Math.Sin(IsoPitch);

        // v55.6 (реестр п.43): РЕЖИМ «ВИД СВЕРХУ» — чёткая 2D-проекция в плоскости XY (план):
        // экран X = мировой X, экран Y = −мировой Y (запад/восток — север/юг), высота НЕ влияет
        // на позицию. Сетка/оси/линейка DrawGrid работают без изменений (Project — тот же).
        // Драг объектов/отводов в этой проекции — чистое перемещение по XY (Unproject согласован).
        private bool _topView = false;
        private bool _previewNoCallouts = false; // w24: превью плиток рисуется без выносок (белый текст «запустите симуляцию…» в плитке)
        /// <summary>Экранные прямоугольники плашек подписей объектов текущего кадра
        /// (двойной клик в эту область → редактор подписи объекта).</summary>
        private readonly Dictionary<int, RectangleF> _labelRects = new Dictionary<int, RectangleF>();
        /// <summary>Объект, чья подпись редактируется прямо на канве (двойной клик по подписи);
        /// null — обычный режим.</summary>
        private SceneObject _labelEditObj;
        /// <summary>Области крестиков инлайн-редактора подписи текущего кадра:
        /// ключ раздела → прямоугольник на канве.</summary>
        private readonly Dictionary<string, RectangleF> _labelEditHits = new Dictionary<string, RectangleF>();
        public bool TopView { get => _topView; set { _topView = value; Invalidate(); } }

        public PointF Project(float x, float y, float z)
        {
            if (Math.Abs(_tempRotAngle) > 0.01f)
            {
                double rad = _tempRotAngle * Math.PI / 180.0;
                float dx = x - _tempRotCenterX;
                float dy = y - _tempRotCenterY;
                x = _tempRotCenterX + (float)(dx * Math.Cos(rad) - dy * Math.Sin(rad));
                y = _tempRotCenterY + (float)(dx * Math.Sin(rad) + dy * Math.Cos(rad));
            }
            if (_topView)
            {
                float sx43 = x * _scale;
                float sy43 = y * _scale; // v58.6.3: ориентация топ-вида (север вверх)
                return new PointF(Width / 2f + _pan.X + sx43, Height * 0.62f + _pan.Y + sy43);
            }
            if (Math.Abs(_tempRotAngle) > 0.01f)
            {
                double rad = _tempRotAngle * Math.PI / 180.0;
                float dx = x - _tempRotCenterX;
                float dy = y - _tempRotCenterY;
                x = _tempRotCenterX + (float)(dx * Math.Cos(rad) - dy * Math.Sin(rad));
                y = _tempRotCenterY + (float)(dx * Math.Sin(rad) + dy * Math.Cos(rad));
            }

            double cy = Math.Cos(_yaw), sy = Math.Sin(_yaw);
            double cp = Math.Cos(IsoPitch), sp = Math.Sin(IsoPitch);
            double x1 = x * cy - y * sy;
            double y1 = x * sy + y * cy;
            float sx = (float)(x1 * _scale);
            float sy2 = (float)((y1 * sp - z * cp) * _scale);
            return new PointF(Width / 2f + _pan.X + sx, Height * 0.62f + _pan.Y + sy2);
        }

        public PointF Unproject(PointF screen, float z = 0f) // v55.6 (п.43): public — эталон зовёт напрямую
        {
            // w35: защита: при вырожденном виде не порождаем Inf/NaN (маркер — NaN):
            // ранее деление на некорректный масштаб давало бесконечные координаты,
            // объект «улетал на бесконечность», зум зажимал пану на пределе
            if (_scale <= 0.001f || !float.IsFinite(_scale) || !float.IsFinite(_pan.X) || !float.IsFinite(_pan.Y))
                return new PointF(float.NaN, float.NaN);
            if (_topView)
            {
                float sx43 = (screen.X - Width / 2f - _pan.X) / _scale;
                float sy43 = (screen.Y - Height * 0.62f - _pan.Y) / _scale;
                return new PointF(sx43, sy43); // v58.6.3: ориентация топ-вида (север вверх)
            }
            double cy = Math.Cos(_yaw), sy = Math.Sin(_yaw);
            double sp = Math.Sin(IsoPitch), cp = Math.Cos(IsoPitch);
            double sx = (screen.X - Width / 2f - _pan.X) / _scale;
            double sy2 = (screen.Y - Height * 0.62f - _pan.Y) / _scale;

            double y1 = (sy2 + z * cp) / sp;
            double x1 = sx;

            // w35: защита: результат Unproject обязан быть конечным
            double rx35 = x1 * cy + y1 * sy, ry35 = -x1 * sy + y1 * cy;
            if (!double.IsFinite(rx35) || !double.IsFinite(ry35)) return new PointF(float.NaN, float.NaN);
            return new PointF((float)rx35, (float)ry35);
        }

        public PointF ConnectionEndpoint(SceneObject o, SceneConnection conn, bool isFrom)
        {
            int nzId = isFrom ? conn.FromNozzleId : conn.ToNozzleId;
            string port = isFrom ? conn.FromPort : conn.ToPort;

            if (nzId > 0)
            {
                var nz = o.FindNozzle(nzId);
                if (nz != null) return NozzleScreenPoint(o, nz);
            }
            if (!string.IsNullOrEmpty(port))
            {
                var nz = o.FindNozzleByName(port);
                if (nz != null) return NozzleScreenPoint(o, nz);
            }

            if (o.HasPorts && !string.IsNullOrEmpty(port)) return HxPortPoint(o, port);
            if (o.Kind == ObjectKind.Heater || o.Kind == ObjectKind.Cooler)
            {
                float zcE = o.Elevation + 1.00f * o.Radius;
                var cE = Project(o.X, o.Y, zcE);
                float rcE = o.Radius * 0.62f * _scale;
                return new PointF(isFrom ? cE.X + rcE : cE.X - rcE, cE.Y);
            }
            if (o.Kind == ObjectKind.Pump)
            {
                // v34 (замечание технолога п.6): всас — по оси улитки (центр), нагнетание — на периметре
                float sp = o.Radius * 0.75f;
                float z0p = o.Elevation;
                if (isFrom) return Project(o.X + 0.52f * sp, o.Y, z0p + 0.52f * sp);
                return Project(o.X, o.Y, z0p + 0.52f * sp);
            }
            double zFrac = isFrom ? o.NozzleOutFrac : o.NozzleInFrac;
            float z = o.Elevation + (float)(zFrac * o.Height);
            return Project(o.X, o.Y, z);
        }

        public static Tuple<float, float, float> GetWorldEndpoint(SceneConnection conn, SceneObject o, bool isFrom)
        {
            int nzId = isFrom ? conn.FromNozzleId : conn.ToNozzleId;
            string port = isFrom ? conn.FromPort : conn.ToPort;

            var nz = o.FindNozzle(nzId) ?? o.FindNozzleByName(port);
            if (nz != null)
            {
                var w = nz.GetWorldPosition(o);
                float cx = w.Item1, cy = w.Item2, cz = w.Item3;
                if (Math.Abs(o.RotationAngle) > 0.1f)
                {
                    double rad = o.RotationAngle * Math.PI / 180.0;
                    float dx = cx - o.X, dy = cy - o.Y;
                    cx = o.X + (float)(dx * Math.Cos(rad) - dy * Math.Sin(rad));
                    cy = o.Y + (float)(dx * Math.Sin(rad) + dy * Math.Cos(rad));
                }
                return Tuple.Create(cx, cy, cz);
            }

            if (o.HasPorts && !string.IsNullOrEmpty(port))
            {
                bool hot = port == SceneObject.PortHot1 || port == SceneObject.PortHot2;
                bool side2 = port == SceneObject.PortHot2 || port == SceneObject.PortCold2;
                float R = o.Radius; float zc = o.Elevation + 1.00f * R;
                float tubeZ = zc + (hot ? 0.42f : -0.42f) * R;
                float tubeX = (side2 ? 1.05f : -1.05f) * R;
                return Tuple.Create(o.X + tubeX, o.Y, tubeZ);
            }

            if (o.Kind == ObjectKind.Heater || o.Kind == ObjectKind.Cooler)
            {
                float zcE = o.Elevation + 1.00f * o.Radius;
                float rX = o.Radius * 0.62f;
                return Tuple.Create(o.X + (isFrom ? rX : -rX), o.Y, zcE);
            }
            if (o.Kind == ObjectKind.Pump)
            {
                // v34 (замечание технолога п.6): всас — по оси улитки (центр), нагнетание — на периметре
                float sp = o.Radius * 0.75f;
                if (isFrom) return Tuple.Create(o.X + 0.52f * sp, o.Y, o.Elevation + 0.52f * sp);
                return Tuple.Create(o.X, o.Y, o.Elevation + 0.52f * sp);
            }

            double zFrac = isFrom ? o.NozzleOutFrac : o.NozzleInFrac;
            float z = o.Elevation + (float)(zFrac * o.Height);
            return Tuple.Create(o.X, o.Y, z);
        }

        /// <summary>Возвращает 2D-координаты строго 3D-центра трубы (с учетом всех отводов).</summary>
        public PointF GetPipeMidpoint(SceneConnection conn)
        {
            var fromObj = Objects.FirstOrDefault(o => o.Id == conn.FromId);
            var toObj = Objects.FirstOrDefault(o => o.Id == conn.ToId);
            if (fromObj == null || toObj == null) return PointF.Empty;

            var pA = GetWorldEndpoint(conn, fromObj, true);
            var pB = GetWorldEndpoint(conn, toObj, false);

            var worldPts = new List<Tuple<float, float, float>> { pA };
            // v55.2 (Дима З2, реестр п.76): при активном drag порядок отводов ЗАМОРОЖЕН (по Order)
            foreach (var bp in (_dragBend != null && conn == _dragBendConn) ? conn.SortedBendPointsStable(fromObj) : conn.SortedBendPoints(fromObj))
            {
                worldPts.Add(Tuple.Create(bp.X, bp.Y, (float)bp.Elevation));
            }
            worldPts.Add(pB);

            double totalLen = 0;
            var lens = new List<double>();
            for (int i = 1; i < worldPts.Count; i++)
            {
                double dx = worldPts[i].Item1 - worldPts[i - 1].Item1;
                double dy = worldPts[i].Item2 - worldPts[i - 1].Item2;
                double dz = worldPts[i].Item3 - worldPts[i - 1].Item3;
                double l = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                lens.Add(l);
                totalLen += l;
            }

            if (totalLen < 1e-6) return Project(pA.Item1, pA.Item2, pA.Item3);

            double target = totalLen * 0.5;
            double acc = 0;
            for (int i = 1; i < worldPts.Count; i++)
            {
                double l = lens[i - 1];
                if (acc + l >= target && l > 1e-6)
                {
                    double t = (target - acc) / l;
                    float mx = worldPts[i - 1].Item1 + (worldPts[i].Item1 - worldPts[i - 1].Item1) * (float)t;
                    float my = worldPts[i - 1].Item2 + (worldPts[i].Item2 - worldPts[i - 1].Item2) * (float)t;
                    float mz = worldPts[i - 1].Item3 + (worldPts[i].Item3 - worldPts[i - 1].Item3) * (float)t;
                    return Project(mx, my, mz);
                }
                acc += l;
            }
            return Project(pB.Item1, pB.Item2, pB.Item3);
        }

        private PointF NozzleScreenPoint(SceneObject o, Nozzle nz)
        {
            var w = nz.GetWorldPosition(o);
            var n = nz.GetNormal(o);
            float hs = Math.Max(0.055f, o.Radius * 0.075f);
            float cx = w.Item1 + n.Item1 * hs;
            float cy = w.Item2 + n.Item2 * hs;
            float cz = w.Item3 + n.Item3 * hs;

            if (Math.Abs(o.RotationAngle) > 0.1f)
            {
                double rad = o.RotationAngle * Math.PI / 180.0;
                float dx = cx - o.X, dy = cy - o.Y;
                cx = o.X + (float)(dx * Math.Cos(rad) - dy * Math.Sin(rad));
                cy = o.Y + (float)(dx * Math.Sin(rad) + dy * Math.Cos(rad));
            }
            return Project(cx, cy, cz);
        }

        private PointF HxPortPoint(SceneObject o, string portId)
        {
            var nz = o.FindNozzleByName(portId);
            if (nz != null) return NozzleScreenPoint(o, nz);
            bool hot = portId == SceneObject.PortHot1 || portId == SceneObject.PortHot2;
            bool side2 = portId == SceneObject.PortHot2 || portId == SceneObject.PortCold2;
            float R = o.Radius; float zc = o.Elevation + 1.00f * R;
            float tubeZ = zc + (hot ? 0.42f : -0.42f) * R;
            float tubeX = (side2 ? 1.05f : -1.05f) * R;
            return Project(o.X + tubeX, o.Y, tubeZ);
        }

        public event Action<string> RenderError; // w25: текст исключения рендера — в лог формы
        private long _lastRenderErrLogMs = 0; // w22
        private int _renderErrCount = 0; // w36-D: счётчик исключений рендера (виден в RENDER-TRACE)

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            try { RenderFrame(e.Graphics, false); }
            catch (Exception ex)
            {
                // w22: рендер не должен молча оставлять «белый лист» — диагностика в журнал,
                // не чаще одного раза в 10 с (чтобы не завалить журнал при постоянном сбое).
                _renderErrCount++; // w36-D: счётчик исключений рендера
                long ms = Environment.TickCount64;
                if (ms - _lastRenderErrLogMs > 10000)
                {
                    _lastRenderErrLogMs = ms;
                    Logger.Write($"ОШИБКА РЕНДЕРА канвы №{_renderErrCount}: " + ex);
                    try { RenderError?.Invoke(ex.GetType().Name + ": " + ex.Message + "\n  " + ex.StackTrace); } catch { } // w25: причина — сразу в лог формы
                }
            }
            // R57-9 (ТЗ-Блок 2): рамка прямоугольного выделения (Shift+драг) — поверх кадра
            if (_rubberStart57 != null)
            {
                using (var pen57 = new Pen(System.Drawing.Color.FromArgb(160, 60, 160, 255), 1.5f))
                {
                    pen57.DashStyle = System.Drawing.Drawing2D.DashStyle.Dash;
                    var r57 = new RectangleF(
                        Math.Min(_rubberStart57.Value.X, _rubberNow57.X),
                        Math.Min(_rubberStart57.Value.Y, _rubberNow57.Y),
                        Math.Abs(_rubberNow57.X - _rubberStart57.Value.X),
                        Math.Abs(_rubberNow57.Y - _rubberStart57.Value.Y));
                    e.Graphics.FillRectangle(new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(24, 60, 160, 255)), r57);
                    e.Graphics.DrawRectangle(pen57, r57.X, r57.Y, r57.Width, r57.Height);
                }
            }
        }

        /// <summary>Рендер одного кадра канвы (v2.3-w9: выделен из OnPaint для экспорта PNG 2×).
        /// forExport=true — без FPS-учёта, выделения, мини-карты и статистики рендера.</summary>
        private void RenderFrame(Graphics g, bool forExport)
        {
            ThemeManager.OnFrameStart(); // v2.2-v4: диспоз градиентных кистей прошлого переполнения
            if (!forExport)
            {
                if (_pendingFit && Width > 100 && Height > 100) // w33: отложенный fit — при ПЕРВОМ кадре с реальным размером канвы (при старте окна ещё не разложены)
                {
                    _pendingFit = false;
                    FitAllObjects();
                }
                _flowNowMs = Environment.TickCount64 % 1000000; // v2.2-v5: единое время анимации потока
                long nowMs64 = Environment.TickCount64; // v2.2-v6: dt для сглаживания уровней
                _dtMs = _lastFrameMs == 0 ? 16f : Math.Min(200f, (float)(nowMs64 - _lastFrameMs));
                _lastFrameMs = nowMs64;
            }
            // v2.2-v1 (решение владельца 19:0x 16.11): дисциплина сглаживания (антипаттерн 3.4):
            // фон и сетка рисуются БЕЗ AA (прямые линии не нуждаются, GDI+ быстрее),
            // объекты — с AA (переключаем после DrawGrid). Плюс FPS-учёт рендера (без аллокаций).
            if (!forExport) { UpdateRenderStats(); DiagTraceFrame(); } // w36-D: трейс рендера — строка в log.txt раз в 1 с
            g.SmoothingMode = SmoothingMode.None;
            DrawBackground(g); DrawGrid(g);
            DrawHeatMap(g); // v2.2-v6: теплокарта — ПОД объектами
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var drawOrder = Objects.OrderBy(DepthOf).ToList();
            // v34 (замечание технолога п.4): подписи связей рисуются ПОСЛЕ объектов
            // с антиколлизией — на плотных схемах (узел, насос) плашки больше не наезжают друг на друга.
            _pipeLabels.Clear();
            _labelRects.Clear(); // подписи объектов — реестр на кадр (двойной клик → редактор подписи)
            _labelEditHits.Clear(); // крестики инлайн-редактора подписи — реестр на кадр
            // v48 (оформление п.3): маркеры выделения — САМЫМ НИЖНИМ слоем, до труб и объектов:
            // пунктир больше не перекрывает фигуры («пунктир не заходит за фигуру»).
            if (!forExport)
            {
                foreach (var o in SelectedObjects)
                    DrawSelection(g, o, Color.FromArgb(255, 90, 60));
                if (LinkSource != null)
                    DrawSelection(g, LinkSource, Color.FromArgb(255, 170, 40));
            }
            // v48 (оформление п.4): связи с отвязанными (замороженными) концами — под объектами
            DrawDanglingConnections(g);
            DrawConnectionsAndObjects(g, drawOrder, drawLabelsDirect: false);
            // v48 (оформление п.4): хвостик датчика, «посаженного» на трубопровод — над трубами
            DrawSensorTether(g);
            DrawNozzleCubes(g);
            DrawPortMarkers(g);
            DrawPipeLabelsCollide(g);

            if (HydraulicResult != null && HydraulicResult.HxSkipped.Count > 0)
                foreach (var o in Objects.Where(x => x.HasPorts && HydraulicResult.HxSkipped.ContainsKey(x.Id)))
                    DrawSelection(g, o, Color.FromArgb(240, 200, 20));

            if (!forExport && ShowRenderStats) DrawRenderStats(g); // v2.2-v1: FPS-счётчик (F9)
            if (!forExport && (DisplaySettings == null || DisplaySettings.MiniMap)) DrawMiniMap(g); // v2.3-w4 (в экспорт не попадает)
        }

        // === v2.3-w9: экспорт PNG 2× ==========================================================
        /// <summary>Рендер текущего вида канвы в bitmap с целочисленным масштабом (2 = 2×):
        /// полный кадр (фон/сетка/теплокарта/объекты/связи/подписи) без UI-элементов.</summary>
        public Bitmap RenderToBitmap(int scale)
        {
            if (scale < 1) scale = 1;
            var bmp = new Bitmap(Math.Max(1, Width * scale), Math.Max(1, Height * scale), System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.White);
                g.ScaleTransform(scale, scale);
                RenderFrame(g, true);
            }
            return bmp;
        }

        // === v2.3-w4: МИНИ-КАРТА (правый-верхний угол) ========================================
        // Кэш миниатюры по «грубой» сигнатуре сцены (count + Id + квантованные X/Y — без
        // аллокаций в кадре); вьюпорт-полигон рисуется поверх каждый кадр (4 Unproject).
        private Bitmap _miniBitmap;
        private int _miniHash = int.MinValue;
        private ThemeManager.MiniMapFit _miniFit;
        private Rectangle _miniRect;
        private const int MiniW = 200, MiniH = 140, MiniPad = 8;

        private int ComputeMiniHash()
        {
            unchecked
            {
                int h = 17;
                h = h * 31 + (int)(_topView ? 0 : _yaw * 1000); // w33: ориентация мини-карты зависит от yaw — при повороте вида карта перестраивается
                foreach (var o in Objects) h = h * 31 + (o.Id ^ ((int)(o.X * 2) * 397 + (int)(o.Y * 2)));
                h = h * 31 + Objects.Count;
                foreach (var c in Connections) h = h * 31 + (c.FromId * 7919 ^ c.ToId);
                h = h * 31 + Connections.Count;
                return h;
            }
        }

        private PointF MiniMapPoint(float wx, float wy)
        {
            // w33: тот же поворот, что и в RebuildMiniMap — мини-карта в ориентации канвы
            double cyW = _topView ? 1.0 : Math.Cos(_yaw), syW = _topView ? 0.0 : Math.Sin(_yaw);
            double mx = wx * cyW - wy * syW, my = wx * syW + wy * cyW;
            // w38: на канве 3D-вида мировая ось Y (после поворота) идёт ВНИЗ экрана
            // (экранный Y ∝ +my·scale), а мини-карта рисовала «север сверху» (−my) —
            // в 3D-виде карта была «вверх ногами». top-вид канвы инвертирует Y
            // (экранный Y ∝ −y·scale) — там «север сверху» совпадал с канвой.
            // В 3D — флип вокруг центра поля (fit центрирует bbox, флип симметрию сохраняет).
            float ym = (float)(_miniFit.OffY - my * _miniFit.Scale);
            if (!_topView) ym = MiniH - ym;
            return new PointF((float)(_miniFit.OffX + mx * _miniFit.Scale), ym);
        }

        private void RebuildMiniMap(int hash)
        {
            _miniHash = hash;
            // w33: мини-карта в ОРИЕНТАЦИИ КАНАВЫ: мировые координаты поворачиваются на
            // текущий yaw (как в проекции), в top-виде — без поворота; расположение объектов
            // на мини-карте соответствует их местам на канве при любом повороте вида.
            double cyW = _topView ? 1.0 : Math.Cos(_yaw), syW = _topView ? 0.0 : Math.Sin(_yaw);
            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            foreach (var o in Objects)
            {
                float r = Math.Max(2f, o.DrawRadius);
                float mx = (float)(o.X * cyW - o.Y * syW), my = (float)(o.X * syW + o.Y * cyW);
                if (mx - r < minX) minX = mx - r;
                if (mx + r > maxX) maxX = mx + r;
                if (my - r < minY) minY = my - r;
                if (my + r > maxY) maxY = my + r;
            }
            bool empty = Objects.Count == 0 || minX > maxX || minY > maxY;
            if (empty) { minX = 0; minY = 0; maxX = 100; maxY = 100; }
            _miniFit = ThemeManager.ComputeMiniMapFit(minX, minY, maxX - minX, maxY - minY, MiniW, MiniH, MiniPad);

            if (_miniBitmap != null) { _miniBitmap.Dispose(); _miniBitmap = null; }
            _miniBitmap = new Bitmap(MiniW, MiniH, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (var bg = Graphics.FromImage(_miniBitmap))
            {
                bg.SmoothingMode = SmoothingMode.AntiAlias;
                bg.Clear(Color.Transparent);
                var pal = Palette;
                if (!empty)
                {
                    using (var pen = new Pen(Color.FromArgb(110, pal.IsDark ? 130 : 100, pal.IsDark ? 140 : 110, pal.IsDark ? 150 : 120), 1f))
                    {
                        foreach (var c in Connections)
                        {
                            var a = Objects.FirstOrDefault(o => o.Id == c.FromId);
                            var b2 = Objects.FirstOrDefault(o => o.Id == c.ToId);
                            if (a == null || b2 == null) continue;
                            bg.DrawLine(pen, MiniMapPoint(a.X, a.Y), MiniMapPoint(b2.X, b2.Y));
                        }
                    }
                    using (var br = new SolidBrush(Color.FromArgb(210, pal.IsDark ? 225 : 60, pal.IsDark ? 230 : 130, pal.IsDark ? 238 : 185)))
                    {
                        foreach (var o in Objects)
                        {
                            var p = MiniMapPoint(o.X, o.Y);
                            float r = Math.Max(2.5f, o.DrawRadius * (float)_miniFit.Scale);
                            bg.FillEllipse(br, p.X - r, p.Y - r, r * 2, r * 2);
                        }
                    }
                }
            }
        }

        private void DrawMiniMap(Graphics g)
        {
            if (Width < MiniW + 40 || Height < MiniH + 40) return;
            var pal = Palette;
            _miniRect = new Rectangle(Width - MiniW - 12, 12, MiniW, MiniH);
            int hash = ComputeMiniHash();
            if (_miniBitmap == null || _miniHash != hash) RebuildMiniMap(hash);

            using (var bg = new SolidBrush(Color.FromArgb(215, pal.PanelBg))) g.FillRectangle(bg, _miniRect);
            if (_miniBitmap != null) g.DrawImage(_miniBitmap, _miniRect.Location);
            using (var bp = new Pen(pal.InputBorder, 1f)) g.DrawRectangle(bp, _miniRect.X, _miniRect.Y, _miniRect.Width - 1, _miniRect.Height - 1);

            // вьюпорт: полигон по 4 углам экрана (точный при любом yaw/перспективе)
            var c1 = Unproject(new PointF(0, 0));
            var c2 = Unproject(new PointF(Width, 0));
            var c3 = Unproject(new PointF(Width, Height));
            var c4 = Unproject(new PointF(0, Height));
            PointF P(float wx, float wy)
            {
                var m = MiniMapPoint(wx, wy);
                return new PointF(m.X + _miniRect.X, m.Y + _miniRect.Y);
            }
            PointF[] vp = { P(c1.X, c1.Y), P(c2.X, c2.Y), P(c3.X, c3.Y), P(c4.X, c4.Y) };
            var col = pal.IsDark ? Color.FromArgb(86, 156, 255) : Color.FromArgb(230, 120, 0);
            // w32: вьюпорт-полигон ОБРЕЗАЕТСЯ мини-картой: при большой видимой области точки
            // полигона вылетали за мини-карту, и полупрозрачная заливка «расползалась» на всю канву.
            g.SetClip(_miniRect);
            using (var vpBrush = new SolidBrush(Color.FromArgb(40, col))) g.FillPolygon(vpBrush, vp);
            using (var vpen = new Pen(Color.FromArgb(150, col), 1.2f)) g.DrawPolygon(vpen, vp);
            g.ResetClip();
        }

        private bool ProcessMiniMapClick(Point screen)
        {
            if (_miniRect.Width == 0 || !_miniRect.Contains(screen)) return false;
            double wx = (screen.X - _miniRect.X - _miniFit.OffX) / _miniFit.Scale;
            // w38: обратное преобразование согласовано с MiniMapPoint: «север сверху» (−my) +
            // флип в 3D-виде (miniY3D = MiniH − (OffY − my·k) → my = (screenY − MiniH + OffY)/k)
            double wy = (_miniFit.OffY - (screen.Y - _miniRect.Y)) / _miniFit.Scale;
            if (!_topView) wy = ((screen.Y - _miniRect.Y) - MiniH + _miniFit.OffY) / _miniFit.Scale;
            var center = new PointF(Width / 2f, Height * 0.62f);
            var after = Project((float)wx, (float)wy, 0);
            _pan.X = Math.Max(-PanLimit, Math.Min(PanLimit, _pan.X + (center.X - after.X)));
            _pan.Y = Math.Max(-PanLimit, Math.Min(PanLimit, _pan.Y + (center.Y - after.Y)));
            Invalidate();
            return true;
        }

        // === v2.3-w5: превью-плитки объектов (render-to-texture, кэш по kind × тема) ==========
        private readonly Dictionary<(ObjectKind, bool), Bitmap> _previewCache = new Dictionary<(ObjectKind, bool), Bitmap>();

        /// <summary>Превью объекта 64×64: мок-объект рендерится настоящим DrawObject в topView
        /// (временные topView/pan/scale — восстановление в finally). Кэш по (kind, dark).</summary>
        public Bitmap GetObjectPreview(ObjectKind kind, bool dark)
        {
            var key = (kind, dark);
            if (_previewCache.TryGetValue(key, out var cached) && cached != null) return cached;
            var mock = new SceneObject { Kind = kind, Name = string.Empty, Label = string.Empty, SizeLevel = 2, TerminalLabel = " " }; // w22: без белой надписи «метод не загружен» на плитке
            mock.FillColor = SceneObject.DefaultFill(kind);
            bool oldTop = _topView;
            var oldPan = _pan;
            float oldScale = _scale;
            // w32: превью в 3D-виде (как на канве): в topView цилиндры видны только с торцов
            // — «сплющенные эллипсы» на плитках палитры (замечание владельца 01:05).
            // Масштаб — по вертикальному габариту (тело + оба торца), центр — середина тела.
            _topView = false;
            _pan = new PointF(0, 0);
            float rPrev = Math.Max(0.4f, mock.DrawRadius);
            float spanY = Math.Max(1f, mock.Height + 2f * rPrev * SinPitch);
            _scale = (float)Math.Max(4f, 64f * 0.82f / spanY);
            var bmp = new Bitmap(64, 64, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            try
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);
                    float pyPrev = Height * 0.62f - (mock.Height / 2f) * (float)Math.Cos(IsoPitch) * _scale;
                    g.TranslateTransform(32f - Width / 2f, 32f - pyPrev);
                    _previewNoCallouts = true; // w24
                    DrawObject(g, mock);
                }
            }
            finally
            {
                _previewNoCallouts = false; // w24
                _topView = oldTop;
                _pan = oldPan;
                _scale = oldScale;
            }
            _previewCache[key] = bmp;
            return bmp;
        }

        /// <summary>Доставка 27.12 (окно свойств — замечание владельца «эскиз — просто
        /// линия, нужна имитация 3D и игра теней, объект стоит на поле»): эскиз объекта
        /// РЕАЛЬНЫМ рендером канвы (те же грани/блики/штрих, что на схеме) + «поле»:
        /// мягкий пол-градиент, изометрическая сетка-пол, контактная тень под объектом
        /// и штуцеры-кубики с их портами. Камера канвы НЕ трогается (сохранение в finally).
        /// Рендер БЕЗ кэша: панель эскиза рисуется только при инвалидации (не каждый кадр).</summary>
        public Bitmap RenderObjectSketch(SceneObject o, int w, int h, bool dark)
        {
            if (o == null || w <= 0 || h <= 0) return null;
            var pal = ThemeManager.GetPalette(dark);
            var bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            bool oldTop = _topView;
            var oldPan = _pan;
            float oldScale = _scale;
            bool oldNoCallouts = _previewNoCallouts;
            try
            {
                _topView = false; // изометрия, как на канве
                _pan = new PointF(0, 0);
                // масштаб — по вертикальному И горизонтальному габариту (в 3D-проекции
                // вертикаль сжата sin(pitch); габарит тала + торцов/штуцеров, как у превью)
                float rG = Math.Max(0.4f, Math.Max((float)o.VesselDiameter / 2, o.DrawRadius));
                float bodyW = Math.Max((float)o.VesselDiameter, (float)o.VesselLength);
                float spanY = Math.Max(1f, (float)o.Height + 2f * rG * SinPitch + (float)o.Elevation);
                float spanX = Math.Max(1f, bodyW + 2f * rG);
                _scale = (float)Math.Max(4f, Math.Min(h * 0.62f / spanY, w * 0.66f / spanX));
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    // фон-«сцена»: тот же вертикальный градиент, что у канвы
                    using (var lg = new LinearGradientBrush(new Rectangle(0, 0, w, h),
                        pal.CanvasBgTop, pal.CanvasBgBottom, LinearGradientMode.Vertical))
                        g.FillRectangle(lg, 0, 0, w, h);
                    // база объекта на «поле»: Project использует Width/Height КАНВЫ —
                    // переносим базу в точку (w/2, h*0.72) трансформом (приём GetObjectPreview)
                    var basePt = Project(o.X, o.Y, 0);
                    float dxT = w / 2f - basePt.X;
                    float dyT = h * 0.72f - basePt.Y;
                    g.TranslateTransform(dxT, dyT);
                    // изометрическая сетка-пол: две системы параллельных линий вдоль осей
                    var dirX = new PointF(Project(o.X + 10, o.Y, 0).X - basePt.X, Project(o.X + 10, o.Y, 0).Y - basePt.Y);
                    var dirY = new PointF(Project(o.X, o.Y + 10, 0).X - basePt.X, Project(o.X, o.Y + 10, 0).Y - basePt.Y);
                    float lenX = (float)Math.Sqrt(dirX.X * dirX.X + dirX.Y * dirX.Y);
                    float lenY = (float)Math.Sqrt(dirY.X * dirY.X + dirY.Y * dirY.Y);
                    if (lenX > 1f && lenY > 1f)
                    {
                        float uxX = dirX.X / lenX, uxY = dirX.Y / lenX;
                        float uyX = dirY.X / lenY, uyY = dirY.Y / lenY;
                        float diag = (float)Math.Sqrt(w * w + h * h);
                        float step = Math.Max(26f, _scale * 1.2f);
                        Color gridCol = pal.IsDark ? Color.FromArgb(26, 255, 255, 255) : Color.FromArgb(26, 60, 70, 90);
                        using (var pen = new Pen(gridCol, 1f))
                        {
                            int n = (int)(diag / step) + 2;
                            for (int i = -n; i <= n; i++)
                            {
                                float bx = basePt.X + uxX * i * step, by = basePt.Y + uxY * i * step;
                                g.DrawLine(pen, bx - uyX * diag, by - uyY * diag, bx + uyX * diag, by + uyY * diag);
                                float cx2 = basePt.X + uyX * i * step, cy2 = basePt.Y + uyY * i * step;
                                g.DrawLine(pen, cx2 - uxX * diag, cy2 - uxY * diag, cx2 + uxX * diag, cy2 + uxY * diag);
                            }
                        }
                    }
                    // «пятно света» на полу: мягкий радиальный овал под базой
                    float spotRx = Math.Max(60f, rG * _scale * 2.2f);
                    using (var path = new GraphicsPath())
                    {
                        path.AddEllipse(basePt.X - spotRx, basePt.Y - spotRx * 0.55f, spotRx * 2, spotRx * 1.1f);
                        Color spotA = pal.IsDark ? Color.FromArgb(34, 120, 200, 190) : Color.FromArgb(40, 255, 255, 255);
                        using (var pgb = new PathGradientBrush(path))
                        {
                            pgb.CenterColor = spotA;
                            pgb.SurroundColors = new[] { Color.FromArgb(0, spotA) };
                            g.FillPath(pgb, path);
                        }
                    }
                    // контактная тень: независимо от настройки ShowShadows — эскиз обязан
                    // показывать «объект стоит на поле» (замечание владельца)
                    float shR = Math.Max(18f, rG * _scale * 1.15f);
                    using (var path = new GraphicsPath())
                    {
                        path.AddEllipse(basePt.X - shR, basePt.Y - shR * 0.28f, shR * 2, shR * 0.66f);
                        int aSh = pal.IsDark ? 110 : 70;
                        using (var pgb = new PathGradientBrush(path))
                        {
                            pgb.CenterColor = Color.FromArgb(aSh, pal.ShadowColor);
                            pgb.SurroundColors = new[] { Color.FromArgb(0, pal.ShadowColor) };
                            g.FillPath(pgb, path);
                        }
                    }
                    // объект — НАСТОЯЩИМ рендером канвы (грани, блики, своя тень)
                    _previewNoCallouts = true; // имя уже в шапке окна
                    DrawObject(g, o);
                    DrawNozzleCubesFor(g, o);
                    DrawSketchNozzleLabels(g, o, pal);
                }
            }
            catch { /* эскиз не критичен: окно свойств остаётся рабочим */ }
            finally
            {
                _previewNoCallouts = oldNoCallouts;
                _topView = oldTop;
                _pan = oldPan;
                _scale = oldScale;
            }
            return bmp;
        }

        /// <summary>Подписи штуцеров эскиза: имя порта + «→ имя подключённого объекта»
        /// (информация старого 2D-эскиза окна свойств), плашками из ТЕМЫ (LabelPlate/LabelFg —
        /// контраст AA в обеих темах уже обеспечен палитрой).</summary>
        private void DrawSketchNozzleLabels(Graphics g, SceneObject o, ThemePalette pal)
        {
            if (o.Nozzles == null) return;
            foreach (var nz in o.Nozzles)
            {
                string txt = SceneObject.NozzleDisplayName(o, nz);
                var conn = Connections.FirstOrDefault(c => (c.FromId == o.Id && c.FromNozzleId == nz.Id) || (c.ToId == o.Id && c.ToNozzleId == nz.Id));
                if (conn != null)
                {
                    int otherId = conn.FromId == o.Id ? conn.ToId : conn.FromId;
                    var other = Objects.FirstOrDefault(x => x.Id == otherId);
                    txt += " → " + (other?.Name ?? "?");
                }
                var wp = nz.GetWorldPosition(o);
                var p = Project(wp.Item1, wp.Item2, wp.Item3);
                using (var f = ThemeManager.Font("Segoe UI", 7.5f))
                using (var sf = new StringFormat { Alignment = StringAlignment.Near })
                {
                    var sz = g.MeasureString(txt, f);
                    var rect = new RectangleF(p.X + 8, p.Y - sz.Height / 2 - 2, sz.Width + 8, sz.Height + 3);
                    using (var path = RoundedPath(rect, 4f))
                    using (var bg = new SolidBrush(Palette.LabelPlate))
                        g.FillPath(bg, path);
                    using (var fg = new SolidBrush(Palette.LabelFg))
                        g.DrawString(txt, f, fg, rect.X + 4, rect.Y + 1, sf);
                }
            }
        }

        /// <summary>w22: есть ли хотя бы один объект в видимой области канвы (страховка загрузки
        /// старых сохранений: вид из старого проекта может уводить объекты за пределы кадра).</summary>
        // w33: отложенный fit до первого кадра с реальным размером канвы: при автозагрузке
        // при старте окно ещё не разложено (Width/Height малы) и fit зажимался к минимуму
        // («масштаб улетел до ткани»); флаг снимается в RenderFrame при Width/Height > 100.
        private bool _pendingFit;

        /// <summary>w33: подогнать вид при первом кадре с реальным размером канвы.</summary>
        public void RequestFitOnFirstFrame() { _pendingFit = true; Invalidate(); }

        public bool AnyObjectVisible()
        {
            foreach (var o in Objects)
            {
                var p = Project(o.X, o.Y, o.Elevation);
                if (p.X > -100 && p.X < Width + 100 && p.Y > -100 && p.Y < Height + 100) return true;
            }
            return false;
        }

        /// <summary>w23: подогнать вид под ВСЕ объекты («Показать всё») — страховка загрузки
        /// старых сохранений: ResetView возвращал фиксированный стартовый вид, не привязанный
        /// к сцене, и объекты старого проекта оставались вне кадра («белая пустая канва»).</summary>
        public void FitAllObjects()
        {
            if (Objects.Count == 0) { ResetView(); return; }
            // w31: bbox в МИРОВЫХ координатах (как в RenderToBitmap) — результат не зависит
            // от текущего вида; при любом yaw гарантирует «схема в кадре». Старый вариант
            // считал экранные точки при старом _scale/_pan и мог оставить объекты вне кадра
            // («камера бесконечно отдалилась»).
            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            foreach (var o in Objects)
            {
                if (o.X < minX) minX = o.X;
                if (o.X > maxX) maxX = o.X;
                if (o.Y < minY) minY = o.Y;
                if (o.Y > maxY) maxY = o.Y;
            }
            float spanX = Math.Max(6f, (maxX - minX) + 8f), spanY = Math.Max(6f, (maxY - minY) + 8f);
            // w34: масштаб по ВЕРТИКАЛЬНОМУ габариту ЭКРАНА: в 3D-проекции вертикаль
            // сжата в sin(pitch)=0,5 — раньше фит считал по полной spanY и сцена занимала
            // только половину высоты канвы («масштаб улетел в космос» при малом окне).
            float spanYEf = _topView ? spanY : spanY * SinPitch + 4f; // +4 м — торцы/подписи/ножки
            _scale = Math.Max(10f, Math.Min(120f, Math.Min(Width / spanX, Height / spanYEf)));
            _pan = new PointF(0f, 0f);
            var pc = Project((minX + maxX) / 2f, (minY + maxY) / 2f, 0);
            _pan = new PointF(
                Math.Max(-PanLimit, Math.Min(PanLimit, Width / 2f - pc.X)),
                Math.Max(-PanLimit, Math.Min(PanLimit, Height * 0.62f - pc.Y)));
            Logger.Write($"FIT: сцена {spanX:0.#}×{spanY:0.#} м → масштаб {_scale:0.#} px/м, пан ({_pan.X:0.#}, {_pan.Y:0.#}), канва {Width}×{Height}"); // w34: фактическая пана (в w33 печаталась до установки — артефакт «326»)
        }

        /// <summary>Сброс кэша превью для одного вида (v2.3-w6: после смены цвета/размера —
        /// плитки палитры перерисуются при следующем RefreshPalettePreviews).</summary>
        /// <summary>v2.3-w47: палитра подписывается — плитки перерисовываются сразу после правки
        /// свойств (раньше обновление происходило только при смене темы).</summary>
        public event Action<ObjectKind> PreviewCacheInvalidated;

        public void InvalidatePreviewCache(ObjectKind kind)
        {
            // v2.3-w47: битмап НЕ диспонуть — он числится Image-ом плитки палитры
            // (AddPaletteItem держит ссылку на битмап кэша). Диспоз давал «Parameter is not
            // valid» при следующей перерисовке кнопки (улика 03:40:34 19.11:
            // ButtonFlatAdapter.PaintOver → Image.get_Width на превью «Насос» после правки
            // ЧРП в Полных свойствах). Ссылку из кэша снимаем — GC-финализатор освободит
            // битмап, когда на него не останется ссылок.
            var doomed = new List<(ObjectKind, bool)>();
            foreach (var k in _previewCache.Keys) if (k.Item1 == kind) doomed.Add(k);
            foreach (var k in doomed) _previewCache.Remove(k);
            PreviewCacheInvalidated?.Invoke(kind);
        }

        // === v2.2-v1: FPS-счётчик рендера ===
        // Среднее за окно 500 мс; Environment.TickCount64 — без аллокаций в кадре.
        // Включается клавишей F9 (CanvasControl.OnKeyDown); вывод: FPS + число объектов кэша.
        public bool ShowRenderStats { get; set; }
        private long _fpsWindowStart = 0;
        private int _fpsFrames = 0;
        private double _fpsValue = 0;

        private void UpdateRenderStats()
        {
            long now = Environment.TickCount64;
            if (_fpsWindowStart == 0) { _fpsWindowStart = now; _fpsFrames = 1; return; }
            _fpsFrames++;
            long elapsed = now - _fpsWindowStart;
            if (elapsed >= 500)
            {
                _fpsValue = _fpsFrames * 1000.0 / elapsed;
                _fpsFrames = 0;
                _fpsWindowStart = now;
            }
        }

        // === w36-D: трейс рендера — строка в log.txt раз в 1 с ======================
        // По цифрам видно: рендер-шторм (кадров/с >> 60), реальный улёт масштаба/паны
        // (отдельно помечен «СМЕНИЛСЯ»/«сдвиг»), счётчик исключений рендера за секунду.
        private long _diagTraceMs = 0;
        private int _diagTraceFrames = 0;
        private float _diagPrevScale = -1f;
        private float _diagPrevPanX = float.NaN, _diagPrevPanY = float.NaN;
        private int _diagPrevErrCount = 0;

        private void DiagTraceFrame()
        {
            _diagTraceFrames++;
            long now = Environment.TickCount64;
            if (_diagTraceMs == 0) { _diagTraceMs = now; return; }
            long dt = now - _diagTraceMs;
            if (dt < 1000) return;
            int fps = (int)Math.Round(_diagTraceFrames * 1000.0 / dt);
            bool scaleChanged = Math.Abs(_scale - _diagPrevScale) > 0.01f;
            bool panChanged = float.IsNaN(_diagPrevPanX) || Math.Abs(_pan.X - _diagPrevPanX) > 0.5f || Math.Abs(_pan.Y - _diagPrevPanY) > 0.5f;
            int errs = _renderErrCount - _diagPrevErrCount;
            Logger.Write("RENDER-TRACE: " + fps + " кадр/с, масштаб " + Math.Round(_scale, 2) + " px/м"
                + (scaleChanged ? " (было " + Math.Round(_diagPrevScale, 2) + " — СМЕНИЛСЯ)" : "")
                + ", пан (" + Math.Round(_pan.X, 2) + ", " + Math.Round(_pan.Y, 2) + ")" + (panChanged ? " (сдвиг)" : "")
                + ", объектов " + Objects.Count + ", ошибок рендера всего " + _renderErrCount
                + (errs > 0 ? " (+" + errs + " за секунду)" : "")
                + (fps > 75 ? ", РЕНДЕР-ШТОРМ?" : ""));
            _diagTraceFrames = 0; _diagTraceMs = now;
            _diagPrevScale = _scale; _diagPrevPanX = _pan.X; _diagPrevPanY = _pan.Y; _diagPrevErrCount = _renderErrCount;
        }

        private void DrawRenderStats(Graphics g)
        {
            var f = ThemeManager.Font("Consolas", 8.5f, FontStyle.Regular);
            var b = ThemeManager.Brush(Color.FromArgb(220, 120, 220, 120));
            g.DrawString("render " + _fpsValue.ToString("F0", System.Globalization.CultureInfo.InvariantCulture)
                + " fps · cache " + ThemeManager.CacheCount, f, b, 8f, Height - 22f);
        }

        public void InvalidateObjects(IEnumerable<SceneObject> objects)
        {
            if (objects == null) { Invalidate(); return; }
            Rectangle? dirty = null;
            foreach (var o in objects)
            {
                var basePt = Project(o.X, o.Y, o.Elevation);
                var topPt = Project(o.X, o.Y, o.Elevation + o.Height);
                float r = o.DrawRadius * _scale * 1.6f;
                float minX = Math.Min(basePt.X, topPt.X) - r;
                float minY = Math.Min(basePt.Y, topPt.Y) - r - 40;
                float maxX = Math.Max(basePt.X, topPt.X) + r;
                float maxY = Math.Max(basePt.Y, topPt.Y) + r + 40;
                // Горизонтальный аппарат: dirty-rect покрывает всю длину (ревью п.2.26)
                if (o.VesselShape == VesselShape.Horizontal)
                {
                    float rH = (float)o.VesselDiameter / 2f; float lenH = (float)o.VesselLength;
                    float zH = (float)(o.Elevation + rH);
                    var pA = Project(o.X - lenH / 2, o.Y, zH); var pB = Project(o.X + lenH / 2, o.Y, zH);
                    float rxC = rH * _scale * 1.6f, ryC = rH * _scale * SceneObject.HorizCylRyFactor(_yaw, IsoPitch) * 1.6f; // v69 (п.114)
                    minX = Math.Min(minX, Math.Min(pA.X, pB.X) - rxC); maxX = Math.Max(maxX, Math.Max(pA.X, pB.X) + rxC);
                    minY = Math.Min(minY, Math.Min(pA.Y, pB.Y) - ryC); maxY = Math.Max(maxY, Math.Max(pA.Y, pB.Y) + ryC);
                }
                var rect = Rectangle.Round(new RectangleF(minX, minY, maxX - minX, maxY - minY));
                dirty = dirty.HasValue ? Rectangle.Union(dirty.Value, rect) : rect;
            }
            if (dirty.HasValue) Invalidate(Rectangle.Inflate(dirty.Value, 60, 60));
        }

        public void InvalidateConnections(IEnumerable<SceneConnection> conns)
        {
            if (conns == null) { Invalidate(); return; }
            var dict = Objects.Where(o => o != null).GroupBy(o => o.Id).ToDictionary(k => k.Key, k => k.First()); // R40-3 (A6)
            Rectangle? dirty = null;
            foreach (var c in conns)
            {
                if (!dict.TryGetValue(c.FromId, out var f) || !dict.TryGetValue(c.ToId, out var t)) continue;
                PointF a, b;
                try { a = ConnectionEndpoint(f, c, true); b = ConnectionEndpoint(t, c, false); }
                catch { continue; }
                var rect = Rectangle.Round(new RectangleF(Math.Min(a.X, b.X) - 60, Math.Min(a.Y, b.Y) - 40,
                                                         Math.Abs(a.X - b.X) + 120, Math.Abs(a.Y - b.Y) + 80));
                dirty = dirty.HasValue ? Rectangle.Union(dirty.Value, rect) : rect;
            }
            if (dirty.HasValue) Invalidate(Rectangle.Inflate(dirty.Value, 40, 40));
        }

        private void DrawConnectionsAndObjects(Graphics g, List<SceneObject> order, bool drawLabelsDirect = true)
        {
            var dict = Objects.Where(o => o != null).GroupBy(o => o.Id).ToDictionary(k => k.Key, k => k.First()); // R40-3 (A6)
            foreach (var obj in order)
            {
                foreach (var conn in Connections)
                {
                    if (!dict.TryGetValue(conn.FromId, out var from) || !dict.TryGetValue(conn.ToId, out var to)) continue;
                    // При равной глубине труба рисуется со стороны объекта, идущего ПОЗЖЕ в порядке отрисовки — иначе при равных глубинах труба не рисовалась вовсе (ревью п.2.25)
                    bool objIsNearEnd = (to == obj && (DepthOf(from) < DepthOf(obj) || (DepthOf(from) == DepthOf(obj) && order.IndexOf(from) > order.IndexOf(obj))))
                                     || (from == obj && (DepthOf(to) < DepthOf(obj) || (DepthOf(to) == DepthOf(obj) && order.IndexOf(to) > order.IndexOf(obj))));
                    if (objIsNearEnd) DrawPipe(g, from, to, conn, drawLabelsDirect);
                }

                // v48 (оформление п.3): выделение рисуется ранним проходом (см. OnPaint) —
                // пунктир под ВСЕМИ объектами и трубами. Hover остаётся над объектом.
                if (obj == _hover)
                    DrawSelection(g, obj, Color.FromArgb(140, Color.DeepSkyBlue));

                DrawObject(g, obj);
            }
        }

        private void DrawNozzleCubes(Graphics g)
        {
            foreach (var o in Objects)
                DrawNozzleCubesFor(g, o);
        }

        /// <summary>Штуцеры-кубики ОДНОГО объекта (доставка 27.12: вынесено из цикла —
        /// путь переиспользует эскиз окна свойств RenderObjectSketch).</summary>
        private void DrawNozzleCubesFor(Graphics g, SceneObject o)
        {
            {
                if (o.Nozzles == null || o.Nozzles.Count == 0) return;
                if (o.Kind == ObjectKind.Node) return;

                foreach (var nz in o.Nozzles)
                {
                    var w = nz.GetWorldPosition(o);
                    var normal = nz.GetNormal(o);
                    float halfSize = Math.Max(0.055f, o.Radius * 0.075f);
                    float cx = w.Item1 + normal.Item1 * halfSize;
                    float cy = w.Item2 + normal.Item2 * halfSize;
                    float cz = w.Item3 + normal.Item3 * halfSize;

                    if (Math.Abs(o.RotationAngle) > 0.1f)
                    {
                        double rad = o.RotationAngle * Math.PI / 180.0;
                        float dx = cx - o.X, dy = cy - o.Y;
                        cx = o.X + (float)(dx * Math.Cos(rad) - dy * Math.Sin(rad));
                        cy = o.Y + (float)(dx * Math.Sin(rad) + dy * Math.Cos(rad));
                    }

                    bool used = IsNozzleFull(o, nz);
                    bool isHover = _hoverNozzle != null && _hoverNozzle.Item2 == nz;
                    bool isSource = LinkSource == o && _linkSourceNozzleId == nz.Id;

                    Color col;
                    if (isSource) col = Color.FromArgb(255, 140, 30);
                    else if (isHover) col = Color.FromArgb(255, 220, 100);
                    else if (used) col = Color.FromArgb(150, 130, 130);
                    else col = Color.FromArgb(0, 170, 150);

                    DrawNozzleCube(g, cx, cy, cz - halfSize, halfSize, col, used, isHover || isSource);
                }
            }
        }

        private void DrawNozzleCube(Graphics g, float cx, float cy, float cz, float s, Color body, bool dimmed, bool highlight)
        {
            float h = s * 1.10f;
            Color light = dimmed ? Color.FromArgb(200, 200, 200) : ControlPaint.Light(body);
            Color dark = dimmed ? Color.FromArgb(120, 120, 120) : ControlPaint.Dark(body);
            Color lightLight = dimmed ? Color.FromArgb(230, 230, 230) : ControlPaint.LightLight(body);
            Color outline = highlight ? Color.FromArgb(255, 140, 30) : Color.FromArgb(30, 36, 44);
            float outlineW = highlight ? 2.2f : 1.2f;

            var v000 = Project(cx - s, cy - s, cz); var v100 = Project(cx + s, cy - s, cz); var v110 = Project(cx + s, cy + s, cz); var v010 = Project(cx - s, cy + s, cz);
            var v001 = Project(cx - s, cy - s, cz + h); var v101 = Project(cx + s, cy - s, cz + h); var v111 = Project(cx + s, cy + s, cz + h); var v011 = Project(cx - s, cy + s, cz + h);

            using (var br = new SolidBrush(lightLight)) g.FillPolygon(br, new[] { v010, v110, v111, v011 });
            using (var br = new SolidBrush(light)) g.FillPolygon(br, new[] { v100, v110, v111, v101 });
            using (var br = new SolidBrush(dark)) g.FillPolygon(br, new[] { v000, v100, v101, v001 });
            using (var br = new SolidBrush(body)) g.FillPolygon(br, new[] { v001, v101, v111, v011 });

            using (var pen = new Pen(outline, outlineW))
            {
                g.DrawPolygon(pen, new[] { v001, v101, v111, v011 });
                g.DrawLine(pen, v000, v001); g.DrawLine(pen, v100, v101); g.DrawLine(pen, v110, v111); g.DrawLine(pen, v010, v011);
                g.DrawPolygon(pen, new[] { v000, v100, v110, v010 });
            }
        }

        private void DrawObject(Graphics g, SceneObject o)
        {
            // w35: защита рендера: объект с NaN/Inf-координатами или радиусом не рвёт рендер
            // (раньше DrawEllipse/DrawPath в GDI+ бросали OutOfMemoryException каждый кадр)
            if (!float.IsFinite(o.X) || !float.IsFinite(o.Y) || !float.IsFinite(o.Elevation) || !float.IsFinite((float)o.VesselDiameter))
            {
                LogRenderGuard($"DrawObject: объект «{o.Name}» вне реальности (X={o.X}, Y={o.Y}, D={o.VesselDiameter:0.##}) — пропущен");
                return;
            }

            // v2.3-w3: анимация появления (scale 0.88→1.0 за 150 мс) + glow-кольцо, затухающее
            bool spawning = false; double spawnP = 1.0;
            long spawnT0;
            if (_spawnTicks.TryGetValue(o.Id, out spawnT0))
            {
                spawnP = ThemeManager.AppearanceProgress(Environment.TickCount64 - spawnT0);
                if (spawnP >= 1.0) _spawnDone.Add(o.Id);
                else spawning = true;
            }
            if (_spawnDone.Count > 0)
            {
                foreach (var sid in _spawnDone) _spawnTicks.Remove(sid);
                _spawnDone.Clear();
            }

            System.Drawing.Drawing2D.GraphicsState stSp = spawning ? g.Save() : null;
            if (spawning)
            {
                PointF cSp = Project(o.X, o.Y, o.Elevation);
                float kSp = (float)(0.88 + 0.12 * spawnP);
                g.TranslateTransform(cSp.X, cSp.Y);
                g.ScaleTransform(kSp, kSp);
                g.TranslateTransform(-cSp.X, -cSp.Y);
            }

            if (o.Kind == ObjectKind.Sensor || o.Kind == ObjectKind.Heater || o.Kind == ObjectKind.Cooler || o.Kind == ObjectKind.HeatExchanger || o.Kind == ObjectKind.Controller)
                DrawShadow(g, o.X, o.Y, o.Radius * 0.62f);
            else if (o.Kind == ObjectKind.Tank || o.Kind == ObjectKind.Separator)
                DrawShadow(g, o.X, o.Y, (float)o.VesselDiameter / 2);
            else
                DrawShadow(g, o.X, o.Y, o.DrawRadius);

            if (o.Elevation > 0.1f && o.Kind != ObjectKind.Sensor)
            {
                PointF top = Project(o.X, o.Y, o.Elevation); PointF ground = Project(o.X, o.Y, 0);
                using (var pen = new Pen(Color.FromArgb(150, 100, 100, 100), 1f) { DashStyle = DashStyle.Dot }) g.DrawLine(pen, top, ground);
            }

            _tempRotAngle = o.RotationAngle;
            _tempRotCenterX = o.X;
            _tempRotCenterY = o.Y;

            switch (o.Kind)
            {
                case ObjectKind.Tank: DrawVessel(g, o); break;
                case ObjectKind.Separator: DrawVessel(g, o); break;
                case ObjectKind.Column: DrawColumn(g, o); break; // v56 (реестр п.1)
            case ObjectKind.CalcTerminal: DrawCalcTerminal(g, o); break; // v57 (реестр п.120, Т1)
                case ObjectKind.Pump: DrawPump(g, o); break;
                case ObjectKind.Node: DrawNode(g, o); break;
                case ObjectKind.TerminalPoint: DrawTerminal(g, o); break;
                case ObjectKind.Furnace: DrawFurnace(g, o); break;
                case ObjectKind.HeatExchanger: DrawHeatExchanger(g, o); break;
                case ObjectKind.Reactor: DrawReactor(g, o); break;
                case ObjectKind.Cooler: DrawCooler(g, o); break;
                case ObjectKind.Heater: DrawHeater(g, o); break;
                case ObjectKind.Sensor: DrawSensor(g, o); break;
                case ObjectKind.Controller: DrawController(g, o); break;
                case ObjectKind.Compressor: DrawCompressor(g, o); break; // v2.3-w16 (п.10): были «привидения» без корпуса
                case ObjectKind.Ejector: DrawEjector(g, o); break; // v2.3-w16 (п.10)
            }

            _tempRotAngle = 0f;

            bool isConnected = Connections.Any(c => c.FromId == o.Id || c.ToId == o.Id);
            bool isValid = o.IsValidForCalc();
            if (isConnected && !isValid)
            {
                PointF baseC = Project(o.X, o.Y, o.Elevation);
                float rW = o.DrawRadius * _scale * 1.3f;
                float rH = o.DrawRadius * _scale * SinPitch * 1.3f;
                using (var pen = new Pen(Color.Red, 2.5f) { DashStyle = DashStyle.Dash })
                    g.DrawEllipse(pen, baseC.X - rW, baseC.Y - rH, rW * 2, rH * 2);
            }

            if (!_previewNoCallouts && _labelEditObj != null && ReferenceEquals(o, _labelEditObj))
            {
                DrawLabelEditor(g, o); // двойной клик по подписи: правка разделов прямо на канве
            }
            else
            {
            string label = _previewNoCallouts ? null : BuildObjectLabel(o); // w24: в превью плиток выноски не рисуются
            if (!string.IsNullOrEmpty(label))
            {
                PointF top = Project(o.X, o.Y, o.Elevation + o.Height + 0.5f);
                var f = ThemeManager.Font("Segoe UI", 9f, FontStyle.Bold);
                using (var sf = new StringFormat { Alignment = StringAlignment.Center })
                {
                    SizeF sz = g.MeasureString(label, f);
                    // v58.9.177 (доставка 25.12, читаемость — замечание владельца «надписи
                    // на схеме — тёмное на тёмном»): плашка выноски объекта была захардкожена
                    // белой (полупрозрачный белый прямоугольник) — в тёмной теме светлая
                    // плашка + свет ObjectTextSecondary = нечитаемо. Теперь плашка/текст из
                    // ТЕМЫ (LabelPlate/LabelFg — те же, что у плашек связей; контраст
                    // ≥ 4.5:1 проверен W0-тестами палитры в ОБЕИХ темах).
                    var plateRect = new RectangleF(top.X - sz.Width / 2 - 5, top.Y - 14, sz.Width + 10, sz.Height - 1);
                    _labelRects[o.Id] = plateRect; // запомнить область подписи для двойного клика
                    using (var bgPath = RoundedPath(plateRect, 5f))
                    using (var bg = new SolidBrush(Palette.LabelPlate))
                        g.FillPath(bg, bgPath);
                    using (var fg = new SolidBrush(Palette.LabelFg))
                        g.DrawString(label, f, fg, top.X, top.Y - 14, sf);
                }
            }
            }

            if (spawning)
            {
                g.Restore(stSp);
                // «fade»-кольцо появления: свечение, затухающее по progress
                PointF cSp2 = Project(o.X, o.Y, o.Elevation);
                float objRad = (float)Math.Max(o.VesselDiameter / 2, o.DrawRadius);
                float rxS = objRad * _scale * 1.15f, ryS = objRad * _scale * SinPitch * 1.15f;
                Color cgS = Palette.IsDark ? Color.FromArgb(86, 156, 255) : Color.FromArgb(230, 120, 0);
                int aS = (int)(220 * (1 - spawnP));
                using (var penS = new Pen(Color.FromArgb(aS, cgS), 3f))
                    g.DrawEllipse(penS, cSp2.X - rxS - 4, cSp2.Y - ryS - 4, (rxS + 4) * 2, (ryS + 4) * 2);
            }
        }

        /// <summary>Инлайн-редактор подписи объекта: вертикальный список разделов прямо
        /// на канве, справа от каждой строки — красный крестик (клик скрывает/возвращает раздел).</summary>
        private void DrawLabelEditor(Graphics g, SceneObject o)
        {
            PointF top = Project(o.X, o.Y, o.Elevation + o.Height + 0.5f);
            var f = ThemeManager.Font("Segoe UI", 9f, FontStyle.Bold);
            var parts = BuildObjectLabelPairs(o, true);
            if (parts == null || parts.Count == 0) return;
            var hidden = o.HiddenLabelParts ?? new List<string>();
            float lineH = f.GetHeight(g) + 4f;
            float textW = 0f;
            foreach (var pr in parts) textW = Math.Max(textW, g.MeasureString(pr.Value, f).Width);
            const float crossSize = 12f, padR = 6f, padL = 8f, gap = 8f;
            float width = padL + textW + gap + crossSize + padR;
            float height = parts.Count * lineH + 4f;
            var plate = new RectangleF(top.X - width / 2f, top.Y - 14f, width, height);
            _labelRects[o.Id] = plate; // клик по области редактора не выходит из режима
            using (var bgPath = RoundedPath(plate, 5f))
            using (var bg = new SolidBrush(Palette.LabelPlate))
                g.FillPath(bg, bgPath);
            using (var fg = new SolidBrush(Palette.LabelFg))
            using (var fgDim = new SolidBrush(Color.FromArgb(150, 158, 170)))
            using (var penCross = new Pen(Color.FromArgb(220, 60, 55), 1.8f))
            {
                float y = plate.Y + 2f;
                foreach (var pr in parts)
                {
                    bool isHidden = hidden.Contains(pr.Key);
                    g.DrawString(pr.Value, f, isHidden ? fgDim : fg, plate.X + padL, y);
                    float cx = plate.Right - padR - crossSize;
                    float cy = y + (lineH - crossSize) / 2f;
                    var crossRect = new RectangleF(cx, cy, crossSize, crossSize);
                    _labelEditHits[pr.Key] = crossRect;
                    const float m = 2.5f;
                    g.DrawLine(penCross, crossRect.Left + m, crossRect.Top + m, crossRect.Right - m, crossRect.Bottom - m);
                    g.DrawLine(penCross, crossRect.Right - m, crossRect.Top + m, crossRect.Left + m, crossRect.Bottom - m);
                    y += lineH;
                }
            }
        }

        private string BuildObjectLabel(SceneObject o)
        {
            var pairs = BuildObjectLabelPairs(o, false);
            var labelParts = new List<string>();
            foreach (var pr in pairs) labelParts.Add(pr.Value);
            // v2.3-w16 (п.131): режим детализации выносок
            return string.Join(" | ", ApplyCalloutDetail(labelParts));
        }

        /// <summary>Разделы подписи объекта с ключами (Key — ключ раздела для скрытия,
        /// Value — текст раздела). includeHidden=true — включая разделы, скрытые пользователем
        /// (редактор подписи по двойному клику).</summary>
        public List<KeyValuePair<string, string>> BuildObjectLabelPairs(SceneObject o, bool includeHidden)
        {
            var parts = new List<string>();
            var keys = new List<string>(); // ключи разделов подписи: скрытие двойным кликом (SceneObject.HiddenLabelParts)
            void AddPart(string key, string text) { keys.Add(key); parts.Add(text); }
            if (DisplaySettings.AppName) AddPart("name", string.IsNullOrEmpty(o.Label) ? o.Name : o.Label);

            bool hxTePrinted = false; // SP15-1 (TASK_15): признак «HX напечатал ТЭ», виден в общей ветке P/T
            // v50 (оформление п.8): выноска ТО — температуры выходов холодной/горячей зон и перепады
            if (o.Kind == ObjectKind.HeatExchanger && HydraulicResult != null)
            {
                var hIn = HydraulicResult.Nodes.FirstOrDefault(n => n.ObjId == o.Id && n.Role == NozzleRole.HxHotIn);
                var hOut = HydraulicResult.Nodes.FirstOrDefault(n => n.ObjId == o.Id && n.Role == NozzleRole.HxHotOut);
                var cIn = HydraulicResult.Nodes.FirstOrDefault(n => n.ObjId == o.Id && n.Role == NozzleRole.HxColdIn);
                var cOut = HydraulicResult.Nodes.FirstOrDefault(n => n.ObjId == o.Id && n.Role == NozzleRole.HxColdOut);
                // w15 (f5, разбор Димы п.5, реестр 128): выноска ТО — ФАКТИЧЕСКИЕ выходы сторон и
                // знаки ΔТ по физике: горячая теряет тепло → минус, холодная греется → плюс.
                // Раньше — по ролям портов: при инверсном/реверсном подключении показывался вход
                // вместо выхода и оба знака «наоборот» (+27,8 / −28 у Димы).
                if (HydraulicResult.HxResults.TryGetValue(o.Id, out var hx15) && hx15.DutyW > 1e-9)
                {
                    if (!double.IsNaN(hx15.THotOut))
                    {
                        AddPart("hx_te", $"ТЭ: гор.{hx15.THotOut.ToString("0.#")}°C хол.{(double.IsNaN(hx15.TColdOut) ? "—" : hx15.TColdOut.ToString("0.#") + "°C")}");
                        hxTePrinted = true; // SP15-1 (TASK_15)
                    }
                    AddPart("hx_dt_hot", $"ΔT гор.{hx15.THotOut - hx15.THotIn:+0.#;-0.#;0}°C"); // охлаждение → минус
                    AddPart("hx_dt_cold", $"ΔT хол.{hx15.TColdOut - hx15.TColdIn:+0.#;-0.#;0}°C"); // нагрев → плюс
                }
                else
                {
                    double tHot = (hOut != null && !double.IsNaN(hOut.Temperature)) ? hOut.Temperature : double.NaN;
                    double tCold = (cOut != null && !double.IsNaN(cOut.Temperature)) ? cOut.Temperature : double.NaN;
                    if (!double.IsNaN(tHot) || !double.IsNaN(tCold))
                    {
                        AddPart("hx_te", $"ТЭ: гор.{(double.IsNaN(tHot) ? "—" : tHot.ToString("0.#") + "°C")} хол.{(double.IsNaN(tCold) ? "—" : tCold.ToString("0.#") + "°C")}");
                        hxTePrinted = true; // SP15-1 (TASK_15)
                    }
                    if (!double.IsNaN(tHot) && hIn != null && !double.IsNaN(hIn.Temperature) && hIn.Temperature > 0.01)
                        AddPart("hx_dt_hot", $"ΔT гор.{tHot - hIn.Temperature:+0.#;-0.#;0}°C");
                    if (!double.IsNaN(tCold) && cIn != null && !double.IsNaN(cIn.Temperature) && cIn.Temperature > 0.01)
                        AddPart("hx_dt_cold", $"ΔT хол.{tCold - cIn.Temperature:+0.#;-0.#;0}°C");
                }
                // SP15-1 (TASK_15): раздельные давления сторон + перепад аппарата (под AppPressure).
                // Среднее — только по валидным узлам стороны; «—» если валидных нет.
                // ΔP стороны — только при обоих валидных узлах (hIn/hOut, cIn/cOut), иначе «—».
                if (DisplaySettings.AppPressure)
                {
                    // v58.9.148: подстановочное давление — не достоверное, в среднем не участвует.
                    bool hInV = hIn != null && !double.IsNaN(hIn.Pressure) && !hIn.PressureFallback;
                    bool hOutV = hOut != null && !double.IsNaN(hOut.Pressure) && !hOut.PressureFallback;
                    bool cInV = cIn != null && !double.IsNaN(cIn.Pressure) && !cIn.PressureFallback;
                    bool cOutV = cOut != null && !double.IsNaN(cOut.Pressure) && !cOut.PressureFallback;
                    int nH = (hInV ? 1 : 0) + (hOutV ? 1 : 0);
                    int nC = (cInV ? 1 : 0) + (cOutV ? 1 : 0);
                    double pH = nH > 0 ? ((hInV ? hIn.Pressure : 0.0) + (hOutV ? hOut.Pressure : 0.0)) / nH : double.NaN;
                    double pC = nC > 0 ? ((cInV ? cIn.Pressure : 0.0) + (cOutV ? cOut.Pressure : 0.0)) / nC : double.NaN;
                    // ПРАВКА 90 (П6а, решение владельца): сторона под изоляцией помечается «отсечено» —
                    // её давление держится накопителем HxTrappedP, а не решателем.
                    // v58.9.148: отсечённость — факт топологии, не зависит от того,
                    // известно ли давление. Иначе при подстановке метка пропадала бы.
                    bool hTrap90 = (hIn != null && hIn.Isolated) || (hOut != null && hOut.Isolated);
                    bool cTrap90 = (cIn != null && cIn.Isolated) || (cOut != null && cOut.Isolated);
                    // ПАКЕТ 64, Блок 2.1 (санкция): базис P выносок — ИЗБЫТОЧНЫЙ (базис 62: узловое P сети —
                    // изб; физика конвертирует +1.01325). Маркер «(изб.)» — явный, во всех выносках давления;
                    // ΔP сторон (строка ниже) — разность, базис не нужен (инвентаризация 63 §4.4).
                    AddPart("hx_pressure", $"P хол.{(nC > 0 ? pC.ToString("0.##") : "—")}{(cTrap90 ? " (отсечено)" : "")} бар (изб.) / P гор.{(nH > 0 ? pH.ToString("0.##") : "—")}{(hTrap90 ? " (отсечено)" : "")} бар (изб.)");
                    AddPart("hx_dp", $"ΔP гор.{(hInV && hOutV ? (hIn.Pressure - hOut.Pressure).ToString("0.##") : "—")} бар / ΔP хол.{(cInV && cOutV ? (cIn.Pressure - cOut.Pressure).ToString("0.##") : "—")} бар");
                }
            }

            // v55.5 (реестр п.11): выноска уровня с ТРЕМЯ полосами (вода/УВ/газ) для фазных ёмкостей
            if (o.IsPhaseSeparator)
            {
                double wl11 = Math.Max(0.0, Math.Min(o.LiquidLevel, o.WaterLevel));
                // v2.3-w16 (п.133, оформление Димы): газ в выноске не показывается — остаток очевиден из уровней
                AddPart("phase_level", $"Уровень: вода {wl11 * 100:0}% / УВ {(o.LiquidLevel - wl11) * 100:0}%");
            }

            // v76 (КП2.1-С3): индикатор активной зоны cp-сглаживания (фиктивный сток энергии) —
            // у ёмкостных объектов при T в окне ±5 °C от T3 воды и наличии воды в составе
            if (o.Kind == ObjectKind.Tank || o.Kind == ObjectKind.Separator || o.IsPhaseSeparator)
            {
                var note76 = Component.PhaseTransitionNoteFor(o);
                if (note76 != null) AddPart("phase_note", note76);
            }

            if (HydraulicResult != null)
            {
                if (o.Kind == ObjectKind.Controller)
                {
                    if (DisplaySettings.AppName) { parts.Clear(); keys.Clear(); }
                    AddPart("pid", $"PID: {o.PidOutput * 100:0}%");
                }
                else if (o.Kind == ObjectKind.Sensor)
                {
                    // Имя датчика — отдельная настройка SensorName (ревью п.2.27), а не общая AppName
                    if (DisplaySettings.AppName && parts.Count > 0) { parts.RemoveAt(0); if (keys.Count > 0) keys.RemoveAt(0); }
                    if (DisplaySettings.SensorName) AddPart("sensor_name", string.IsNullOrEmpty(o.Label) ? o.Name : o.Label);
                    if (DisplaySettings.SensorValue)
                    {
                        // Берем именно релаксированное значение, рассчитанное в MainForm
                        if (!double.IsNaN(o.RelaxedValue))
                        {
                            switch (o.SensorType)
                            {
                                case SensorType.Temperature: AddPart("sensor_value", $"T = {o.RelaxedValue:0.#} °C"); break;
                                case SensorType.Pressure: AddPart("sensor_value", $"P = {o.RelaxedValue:0.##} бар (изб.)"); break; // ПАКЕТ 64, Блок 2.1: сенсор меряет узловое P — ИЗБ, маркер явен
                                case SensorType.Flow: AddPart("sensor_value", $"Q = {o.RelaxedValue:0.#} м³/ч"); break;
                                case SensorType.Density: AddPart("sensor_value", $"ρ = {o.RelaxedValue:0.#} кг/м³"); break;
                                case SensorType.HeatCapacity: AddPart("sensor_value", $"Cp = {o.RelaxedValue:0.##} кДж/(кг·К)"); break;
                                case SensorType.PhaseFraction: AddPart("sensor_value", $"β = {o.RelaxedValue:0.##}"); break;
                            }
                        }
                    }
                }
                else if (o.Kind == ObjectKind.Pump || o.Kind == ObjectKind.Compressor) // v58.4.6: выноска компрессора — расход/ΔP/P всаса-нагнетания
                {
                    var edge = HydraulicResult.Edges.FirstOrDefault(e => e.ConnId < 0 && e.OwnerObjId == o.Id && e.IsPump);
                    if (edge != null)
                    {
                        var pIn = HydraulicResult.FindNode(o.Id + ":n" + o.Nozzles.FirstOrDefault(n => n.Role == NozzleRole.PumpIn)?.Id);
                        var pOut = HydraulicResult.FindNode(o.Id + ":n" + o.Nozzles.FirstOrDefault(n => n.Role == NozzleRole.PumpOut)?.Id);
                        // v58.9.75 (решение владельца Г3): выбор единиц расхода.
                        // Нормальные кубы — от АБСОЛЮТНОГО давления (ГОСТ 2939-63).
                        if (DisplaySettings.PumpFlow)
                        {
                            // ПАКЕТ 63, Блок 4.2/4.3: тот же закон, что в трубе — нм³ от
                            // АБСОЛЮТНОГО (P_узла + 1.01325, узловое P — ИЗБ, базис 62); вывод
                            // v58.9.146 «узел АБСОЛЮТНЫЙ» противоречит конвенции движка — снят.
                            // Газовая машина (ρ ребра < 100) — ОБЕ величины; жидкостный насос —
                            // только фактический с явным типом «(факт.)».
                            double qAbs75 = Math.Abs(edge.Q);
                            bool gasMachine63 = edge.Density > 0.0 && edge.Density < 100.0;
                            double pAbs75 = (pIn == null || double.IsNaN(pIn.Pressure) ? 0.0 : pIn.Pressure) + 1.01325;
                            double t75 = double.IsNaN(o.Temperature) ? 20.0 : o.Temperature;
                            double nm75 = DisplaySettings.ToNormalM3h(qAbs75, pAbs75, t75);
                            if (DisplaySettings.FlowUnit == "нм³/ч")
                            {
                                if (gasMachine63) AddPart("pump_flow", $"Q={nm75:0.##} нм³/ч · {qAbs75 * 3600.0:0.##} м³/ч (факт.)");
                                else AddPart("pump_flow", $"Q={qAbs75 * 3600.0:0.##} м³/ч (факт.)"); // 4.3: жидкость — только фактический
                            }
                            else if (DisplaySettings.FlowUnit == "м³/с")
                            {
                                if (gasMachine63) AddPart("pump_flow", $"Q={qAbs75:0.####} м³/с (факт.) · {nm75:0.##} нм³/ч");
                                else AddPart("pump_flow", $"Q={qAbs75:0.####} м³/с (факт.)");
                            }
                            else if (DisplaySettings.FlowUnit == "л/с")
                            {
                                if (gasMachine63) AddPart("pump_flow", $"Q={qAbs75 * 1000.0:0.##} л/с (факт.) · {nm75:0.##} нм³/ч");
                                else AddPart("pump_flow", $"Q={qAbs75 * 1000.0:0.##} л/с (факт.)");
                            }
                            else
                            {
                                if (gasMachine63) AddPart("pump_flow", $"Q={qAbs75 * 3600.0:0.##} м³/ч (факт.) · {nm75:0.##} нм³/ч");
                                else AddPart("pump_flow", $"Q={qAbs75 * 3600.0:0.##} м³/ч (факт.)");
                            }
                        }
                        if (pIn != null && pOut != null)
                        {
                            double dp = pOut.Pressure - pIn.Pressure;
                            // v58.9.72 (Дима П9а): измеренный перепад / номинал (уставка).
                            // Перепад = напор*duty^2, поэтому 2.5 при 3.0 — это duty 91%, не дефект.
                            if (DisplaySettings.PumpHead) AddPart("pump_dp", $"ΔP={DisplaySettings.PressureIn(dp, DisplaySettings.PressureUnit):0.###}/{DisplaySettings.PressureIn(o.PumpMaxDp, DisplaySettings.PressureUnit):0.##} {DisplaySettings.PressureUnit} ({o.PumpDutyPercent:0}%)"); // v58.9.75
                            // v58.9.133 (решение владельца): индикатор вместо молчания.
                            // Работающий насос с P вых < P вх поглощает перепад —
                            // он подобран мал для доступного перепада. Технолог
                            // должен это ВИДЕТЬ, а не догадываться по числам.
                            if (o.PumpRunning && dp < -0.001)
                                AddPart("pump_warn", "[!] насос на пределе подачи, перепад поглощается");
                            // v42 (замечание технолога 1.3): давление всаса/нагнетания в выноске насоса
                            if (DisplaySettings.PumpHead) AddPart("pump_pressure", $"P в={DisplaySettings.PressureIn(pIn.Pressure, DisplaySettings.PressureUnit):0.##}→P вых={DisplaySettings.PressureIn(pOut.Pressure, DisplaySettings.PressureUnit):0.##} {DisplaySettings.PressureUnit} (изб.)"); // v58.9.110 + ПАКЕТ 64, Блок 2.1: узловые P — ИЗБ
                            // v58.9.111 (Дима П9г): вход компрессора/насоса. Выход уже показан
                            // строкой "T вых=" (В25: без гейта) — не дублируем его.
                            // Две соседние записи T вх / T вых дают видимый нагрев от сжатия.
                            if (!double.IsNaN(pIn.Temperature))
                                AddPart("pump_t_in", $"T вх={DisplaySettings.TemperatureIn(pIn.Temperature, DisplaySettings.TemperatureUnit):0.#}{DisplaySettings.TemperatureUnit}");
                            if (DisplaySettings.PumpPower) AddPart("pump_power", $"N={((Math.Abs(edge.Q)) * (dp * 1e5) / 1000.0 / 0.7):0.##} кВт"); // v43 (аудит 2.8): edge.Q уже м³/с — /3600 занижал в 3600 раз
                        }
                    }
                    // v58.4.6: у компрессора на выноске — температура НАГНЕТАНИЯ (политропа сжатия).
                    // Раньше в эту ветку компрессор не попадал: T бралась из общего блока как
                    // первый попавшийся узел (обычно всас) — нагрев газа был не виден.
                    if (o.Kind == ObjectKind.Compressor) // ПРАВКА 90 (Блок 5, В25): решение владельца — T вых компрессора всегда, без гейта AppTemperature
                    {
                        var tOutNz = HydraulicResult.Nodes.FirstOrDefault(n => n.ObjId == o.Id && n.Role == NozzleRole.PumpOut);
                        if (tOutNz != null && !double.IsNaN(tOutNz.Temperature))
                            AddPart("pump_t_out", $"T вых={DisplaySettings.TemperatureIn(tOutNz.Temperature, DisplaySettings.TemperatureUnit):0.#}{DisplaySettings.TemperatureUnit}"); // v58.9.75
                    }
                }
                else
                {
                    bool hxSkipPT = o.Kind == ObjectKind.HeatExchanger && hxTePrinted; // SP15-2 (TASK_15): дубль T/P подавлен
                    if (DisplaySettings.AppPressure && !hxSkipPT)
                    {
                        // v58.9.55 (замечание Димы П2): при изоляции узлов ObjectPressure
                        // возвращает null и выноска давления исчезала. Давление подушки
                        // объекта устойчиво — используем его как fallback.
                        double? pr = HydraulicResult.ObjectPressure(o.Id);
                        double pShow55 = pr.HasValue ? pr.Value : o.GasPressure;
                        AddPart("pressure", $"P={DisplaySettings.PressureIn(pShow55, DisplaySettings.PressureUnit):0.##} {DisplaySettings.PressureUnit} (изб.)"); // v58.9.75 + ПАКЕТ 64, Блок 2.1: базис P — ИЗБ (маркер явен)
                    }
                    if (DisplaySettings.AppTemperature && !hxSkipPT)
                    {
                        // v58.3.4 (Д-4, Дима п.7): печь — T ВЫХОДА (узел Role==FurnaceOut), не первый попавшийся
                        var cand = HydraulicResult.Nodes.Where(n => n.ObjId == o.Id && !double.IsNaN(n.Temperature));
                        var node = o.Kind == ObjectKind.Furnace
                            ? (cand.FirstOrDefault(n => n.Role == NozzleRole.FurnaceOut)
                               ?? cand.FirstOrDefault())
                            : cand.FirstOrDefault();
                        if (node != null) AddPart("temperature", o.Kind == ObjectKind.Furnace ? $"T вых={node.Temperature:0.#}°C" : $"T={node.Temperature:0.#}°C");
                    }
                    // v47 (замечание «оформление» п.5): уровень в МЕТРАХ с одним знаком
                    // после запятой + стрелка тенденции (↑ набор / ↓ спад / — стоит) —
                    // движение уровня теперь видно на выноске без вглядывания в узкую шкалу.
                    if (DisplaySettings.AppLevel && (o.IsPhaseSeparator || o.Kind == ObjectKind.Tank))
                    {
                        double lvlM = o.LiquidLevel * o.Height;
                        string arrow = o.LevelTrend > 0.5 ? " ↑" : (o.LevelTrend < -0.5 ? " ↓" : "");
                        AddPart("level", $"Ур={DisplaySettings.LevelIn(lvlM, DisplaySettings.LevelUnit):0.#} {DisplaySettings.LevelUnit}{arrow}"); // v58.9.75
                    }

                    if (DisplaySettings.AppVolume && (o.IsPhaseSeparator || o.Kind == ObjectKind.Reactor || o.Kind == ObjectKind.Furnace))
                        AddPart("volume", $"V={DisplaySettings.VolumeIn(o.Volume, DisplaySettings.VolumeUnit):0.#} {DisplaySettings.VolumeUnit}"); // v58.9.75
                }
            }
            if (HydraulicResult != null && HydraulicResult.IsStale && parts.Count > 1)
                AddPart("legacy", "(устар.)"); // v55.19 (реестр п.112)
            // 27–31 (сводка): пустой расчёт — понятно объясняем
            if (HydraulicResult == null && parts.Count > 0 && DisplaySettings.AppPressure)
                AddPart("no_calc_note", "расчёт не выполнялся — запустите симуляцию или стационарный расчёт");
            // Скрытые пользователем разделы подписи (двойной клик → редактор подписи): в подпись канвы
            // не выводятся, но в редакторе (includeHidden=true) видны для возврата
            var hiddenParts = o.HiddenLabelParts;
            var result = new List<KeyValuePair<string, string>>();
            for (int pi = 0; pi < parts.Count; pi++)
            {
                string pkey = pi < keys.Count ? keys[pi] : "";
                if (!includeHidden && pkey.Length > 0 && hiddenParts != null && hiddenParts.Contains(pkey)) continue; // раздел скрыт
                result.Add(new KeyValuePair<string, string>(pkey, parts[pi]));
            }
            return result;
        }

        /// <summary>v27: краткая запись состава (до 2 главных компонентов по мол. долям).</summary>
        private static string DescribeComposition(double[] mole)
        {
            if (mole == null) return null;
            int n = Math.Min(mole.Length, ComponentLibrary.Items.Count);
            var idx = new List<int>();
            for (int i = 0; i < n; i++) if (mole[i] > 0.005) idx.Add(i);
            if (idx.Count == 0) return null;
            idx.Sort((x, y) => mole[y].CompareTo(mole[x]));
            if (idx.Count > 2) idx.RemoveRange(2, idx.Count - 2);
            var parts = new List<string>();
            foreach (var i in idx) parts.Add(ComponentLibrary.NameAt(i) + " " + (mole[i] * 100).ToString("0.#") + "%");
            return string.Join(" / ", parts);
        }

        private string BuildPipeLabel(SceneConnection conn, HydraulicEdge hyd)
        {
            var parts = new List<string>();
            if (DisplaySettings.PipeName) parts.Add(conn.IsRecycle ? conn.Name + " ⟳" : conn.Name);
            // v2.3-w16 (п.139): диаметр в мм с Ду (по Диме)
            if (DisplaySettings.PipeDiameter) parts.Add($"Ду={conn.Diameter * 1000:0}");
            if (conn.IsRecycle) parts.Add("Рецикл"); // v66 (п.1, фаза 2)

            if (hyd != null)
            {
                // 27–31 (сводка): режим потока рядом с расходом
                // TASK_18 (Б-1, вар. а — решение Д-2): знак Q по ФАКТИЧЕСКОМУ направлению потока;
                // при реверсе выноска показывает «−», направление дублирует стрелка канвы (уже по знаку Q).
                // v58.9.78 (Г3): выбор единиц расхода трубы. Нормальные кубы — от
                // АБСОЛЮТНОГО давления upstream-узла (ГОСТ 2939-63).
                if (DisplaySettings.PipeFlow)
                {
                    // ПАКЕТ 63, Блок 4.2/4.3 (Дима 9г, санкция): нм³/ч — от АБСОЛЮТНОГО давления
                    // потока. Узловое P сети — ИЗБЫТОЧНОЕ (базис 62: физика движка конвертирует
                    // +1.01325 — замер «движок 2.597 при P_изб 3 бар»; граничные узлы берут поле
                    // терминала напрямую, Wn(i90, oT90.Pressure)). Вывод v58.9.146 «узел
                    // АБСОЛЮТНЫЙ» противоречит конвенции движка — счётчик нм³ занижал ~в 2 раза
                    // при низких давлениях; правка по закону 4.2: P_абс = P_узла + 1.01325.
                    // Норма проекта: ГОСТ 2939-63 — 20 °C (293.15 K), 101325 Па (DisplaySettings.
                    // ToNormalM3h); контрольная точка: P_узла = 0 изб (P_абс = 1.01325) и T = 20 °C
                    // → нм³/ч == м³/ч (CalloutUnits63Tests).
                    // Тип расхода — ЯВНО (4.3): газовая линия (ρ ребра < 100 кг/м³, та же полоса,
                    // что v58.9.176) — ОБЕ величины (нм³/ч И м³/ч (факт.), Дима просил обе);
                    // жидкость — только фактический (нм³ для несжимаемой бессмыслен).
                    double q78 = hyd.Q;
                    bool gasLine63 = hyd.Density > 0.0 && hyd.Density < 100.0;
                    var nUp78 = HydraulicResult?.FindNode(q78 >= 0 ? hyd.NodeAKey : hyd.NodeBKey);
                    double p78 = (nUp78 == null || double.IsNaN(nUp78.Pressure)) ? 0.0 : nUp78.Pressure;
                    double pAbs63 = p78 > 0 ? p78 + 1.01325 : 1.01325;
                    double t78 = double.IsNaN(hyd.TIn) ? 20.0 : hyd.TIn;
                    double nm63 = DisplaySettings.ToNormalM3h(q78, pAbs63, t78);
                    if (DisplaySettings.FlowUnit == "нм³/ч")
                    {
                        if (gasLine63) parts.Add($"Q={nm63:0.##;-0.##} нм³/ч · {q78 * 3600.0:0.##;-0.##} м³/ч (факт.) · {hyd.Mode}");
                        else parts.Add($"Q={q78 * 3600.0:0.##;-0.##} м³/ч (факт.) · {hyd.Mode}"); // 4.3: жидкость — только фактический
                    }
                    else if (DisplaySettings.FlowUnit == "м³/с")
                    {
                        if (gasLine63) parts.Add($"Q={q78:0.####;-0.####} м³/с (факт.) · {nm63:0.##;-0.##} нм³/ч · {hyd.Mode}");
                        else parts.Add($"Q={q78:0.####;-0.####} м³/с (факт.) · {hyd.Mode}");
                    }
                    else if (DisplaySettings.FlowUnit == "л/с")
                    {
                        if (gasLine63) parts.Add($"Q={q78 * 1000.0:0.##;-0.##} л/с (факт.) · {nm63:0.##;-0.##} нм³/ч · {hyd.Mode}");
                        else parts.Add($"Q={q78 * 1000.0:0.##;-0.##} л/с (факт.) · {hyd.Mode}");
                    }
                    else
                    {
                        if (gasLine63) parts.Add($"Q={q78 * 3600.0:0.##;-0.##} м³/ч (факт.) · {nm63:0.##;-0.##} нм³/ч · {hyd.Mode}");
                        else parts.Add($"Q={q78 * 3600.0:0.##;-0.##} м³/ч (факт.) · {hyd.Mode}");
                    }
                }

                // 1. АБСОЛЮТНОЕ ДАВЛЕНИЕ
                if (DisplaySettings.PipePressure)
                {
                    var nodeA = HydraulicResult?.FindNode(hyd.NodeAKey);
                    var nodeB = HydraulicResult?.FindNode(hyd.NodeBKey);
                    if (nodeA != null && nodeB != null)
                    {
                        // v2.3-w17 (п.130): при застое — давление питающей стороны, а не среднее концов
                        double pAvg = hyd.CalloutPressure(nodeA.Pressure, nodeB.Pressure);
                        if (!double.IsNaN(pAvg)) parts.Add($"P={DisplaySettings.PressureIn(pAvg, DisplaySettings.PressureUnit):0.##} {DisplaySettings.PressureUnit} (изб.)"); // v58.9.78 + ПАКЕТ 64, Блок 2.1: узловое P трубы — ИЗБ (маркер явен)
                    }
                }

                // 2. ПЕРЕПАД ДАВЛЕНИЯ
                // w15 (f5, разбор Димы п.5, реестр 128): ΔP выноски — МОДУЛЬ (направление потока и так
                // показано стрелкой трубы; у Димы при реверсе: «ΔP=−1,923 бар» на Трубе-62).
                // v2.3-w16 (замечание Димы «3,053, а не 3,05»): два знака после запятой
                if (DisplaySettings.PipePressureDrop) parts.Add($"ΔP={DisplaySettings.PressureIn(Math.Abs(hyd.Dp), DisplaySettings.PressureUnit):0.##} {DisplaySettings.PressureUnit}"); // v58.9.78

                // v55.2 (Дима З5, реестр п.82): выноска — вход И выход (раньше только TIn)
                if (DisplaySettings.PipeTemperature && !double.IsNaN(hyd.TIn))
                    parts.Add(!double.IsNaN(hyd.TOut) ? $"T вх {DisplaySettings.TemperatureIn(hyd.TIn, DisplaySettings.TemperatureUnit):0.#} → вых {DisplaySettings.TemperatureIn(hyd.TOut, DisplaySettings.TemperatureUnit):0.#} {DisplaySettings.TemperatureUnit}" : $"T = {DisplaySettings.TemperatureIn(hyd.TIn, DisplaySettings.TemperatureUnit):0.#} {DisplaySettings.TemperatureUnit}"); // v55.19 + v58.9.78

                // v27: состав потока (по трассировке вытеснения — на выходе трубы)
                if (DisplaySettings.PipeComposition)
                {
                    // v50 (п.3 технолога): выноска показывает МОЛЬНЫЕ доли; при вводе в массовых
                    // базах это выглядит как «поменялся состав» (50/50 мольн. ↔ 41/59 масс.)
                    var compStr = DescribeComposition(hyd.MoleFractions);
                    if (!string.IsNullOrEmpty(compStr)) parts.Add(compStr + " (мольн.)");
                }
            }

            // v2.3-w18 (126 ч.2, разбор Димы): пометка фазы штюцера — если труба соединена с
            // фазной ёмкостью через штуцер, который ВЫШЕ уровня жидкости, через штуцер идёт
            // газ (у Димы «слив 188 м³/ч при уровне 2,7%» — фактически газ из подушки).
            foreach (var sideObj18 in new[] {
                (Objects.FirstOrDefault(o => o.Id == conn.FromId), conn.FromPort),
                (Objects.FirstOrDefault(o => o.Id == conn.ToId), conn.ToPort) })
            {
                var so18 = sideObj18.Item1;
                if (so18 == null || !so18.IsPhaseSeparator) continue;
                var nzS18 = so18.Nozzles?.FirstOrDefault(nn => nn != null && nn.Name == sideObj18.Item2);
                if (nzS18 == null) continue;
                double zS18 = nzS18.GetWorldPosition(so18).Item3;
                double hL18 = Nozzle.LevelWorldZ(so18, so18.LiquidLevel);
                if (zS18 > hL18 + 1e-6) { parts.Add("фаза: газ"); break; }
            }
            if (DisplaySettings.PipeElevation)
            {
                // Средняя высотная отметка трубы (ревью п.2.27)
                var fObj = Objects.FirstOrDefault(o => o.Id == conn.FromId);
                var tObj = Objects.FirstOrDefault(o => o.Id == conn.ToId);
                if (fObj != null && tObj != null) parts.Add($"Z={DisplaySettings.LevelIn((fObj.Elevation + tObj.Elevation) / 2.0, DisplaySettings.LevelUnit):0.##} {DisplaySettings.LevelUnit}"); // v58.9.78
            }
            if (DisplaySettings.PipeResistance) parts.Add($"R={conn.HydraulicResistance:0.##}");
            if (DisplaySettings.PipeLength) parts.Add($"L={DisplaySettings.LevelIn(conn.Length, DisplaySettings.LevelUnit):0.#} {DisplaySettings.LevelUnit}"); // v58.9.78

            // v2.3-w16 (п.131): режим детализации выносок (0=нет, 1=минимум, 2=полные)
            return string.Join(" | ", ApplyCalloutDetail(parts));
        }

        /// <summary>v2.3-w16 (п.131, оформление): режим детализации выносок — «нет» (только имя),
        /// «минимум» (имя + расход/уровень/статус), «полные» (как раньше). Дефолт — полные.</summary>
        private List<string> ApplyCalloutDetail(List<string> parts) // v2.3-w16: instance — DisplaySettings нестатичен (урок w1)
        {
            int cd = DisplaySettings.CalloutDetail;
            if (cd >= 2 || parts.Count == 0) return parts;
            if (cd == 0) return new List<string> { parts[0] };
            var keep = new List<string> { parts[0] };
            for (int i = 1; i < parts.Count; i++)
            {
                var p = parts[i];
                if (p.StartsWith("Q=") || p.StartsWith("Уровень:") || p.StartsWith("PID:") ||
                    p.StartsWith("ТЭ:") || p.StartsWith("ΔT ")) keep.Add(p);
            }
            return keep;
        }

        private void DrawShadow(Graphics g, float wx, float wy, float r)
        {
            if (DisplaySettings != null && !DisplaySettings.ShowShadows) return; // v26: настройка отображения канвы
            PointF b = Project(wx, wy, 0);
            float rx = r * _scale * 1.04f, ry = r * _scale * SinPitch * 1.04f;
            var br = ThemeManager.Brush(Palette.ShadowColor); // v2.2-v4: тень — кисть из кэша по палитре
            g.FillEllipse(br, b.X - rx, b.Y - ry * 0.30f, rx * 2, ry * 0.75f);
        }

        private GraphicsPath VertCylPath(PointF p1, PointF p2, float rx, float ry)
        {
            var path = new GraphicsPath(FillMode.Winding);
            var rect1 = new RectangleF(p1.X - rx, p1.Y - ry, rx * 2, ry * 2); var rect2 = new RectangleF(p2.X - rx, p2.Y - ry, rx * 2, ry * 2);
            path.StartFigure(); path.AddArc(rect1, 0, 180); path.AddLine(p1.X - rx, p1.Y, p2.X - rx, p2.Y); path.AddArc(rect2, 180, 180); path.CloseFigure();
            return path;
        }

        private void DrawCylSeamless(Graphics g, float wx, float wy, float z0, float r, float h, Color body, Color outline, bool topCap = true)
        {
            float rx = r * _scale, ry = r * _scale * SinPitch; PointF b = Project(wx, wy, z0); PointF t = Project(wx, wy, z0 + h);
            using (var path = VertCylPath(b, t, rx, ry))
            {
                var gradRect = new RectangleF(b.X - rx, Math.Min(b.Y, t.Y) - ry, rx * 2, Math.Abs(b.Y - t.Y) + ry * 2);
                { var brush = ThemeManager.Gradient(ControlPaint.Light(body), ControlPaint.Dark(body), gradRect, true); g.FillPath(brush, path); }
                g.SetClip(path);
                { var amb = ThemeManager.Gradient(Color.FromArgb(45, 0, 0, 0), Color.FromArgb(0, 0, 0, 0), gradRect, false); g.FillRectangle(amb, gradRect); }
                { var hl = ThemeManager.Gradient(Color.FromArgb(70, Color.White), Color.FromArgb(0, Color.White), new RectangleF(b.X - rx, gradRect.Y, rx * 0.5f, gradRect.Height), true); g.FillRectangle(hl, b.X - rx, gradRect.Y, rx * 0.5f, gradRect.Height); }
                g.ResetClip();
                using (var pen = new Pen(outline, 1.3f)) g.DrawPath(pen, path);
            }
            if (topCap)
            {
                var topRect = new RectangleF(t.X - rx, t.Y - ry, rx * 2, ry * 2);
                { var brush = ThemeManager.Gradient(ControlPaint.LightLight(body), ControlPaint.Light(body), topRect, true); g.FillEllipse(brush, topRect); }
                using (var pen = new Pen(outline, 1.3f)) g.DrawEllipse(pen, topRect);
                using (var pen = new Pen(Color.FromArgb(80, Color.White), Math.Max(1.5f, rx * 0.10f))) g.DrawArc(pen, t.X - rx * 0.72f, t.Y - ry * 0.72f, rx * 1.44f, ry * 1.44f, 210, 100);
            }
        }

        private void DrawHorizCyl(Graphics g, PointF p1, PointF p2, float w, Color body, Color outline, Action<Graphics> inside = null)
        {
            float rx = Math.Max(0.5f, w), ry = Math.Max(1f, w * SceneObject.HorizCylRyFactor(_yaw, IsoPitch)); // v69 (п.114): полная высота сечения
            var rect1 = new RectangleF(p1.X - rx, p1.Y - ry, rx * 2, ry * 2); var rect2 = new RectangleF(p2.X - rx, p2.Y - ry, rx * 2, ry * 2);
            using (var path = new GraphicsPath(FillMode.Winding))
            {
                path.StartFigure(); path.AddArc(rect1, 90, 180); path.AddLine(p1.X + rx, p1.Y - ry, p2.X + rx, p2.Y - ry); path.AddArc(rect2, 270, 180); path.CloseFigure();
                var gradRect = new RectangleF(Math.Min(p1.X, p2.X) - rx, Math.Min(p1.Y, p2.Y) - ry, Math.Abs(p2.X - p1.X) + rx * 2, ry * 2);
                { var brush = ThemeManager.Gradient(ControlPaint.Light(body), ControlPaint.Dark(body), gradRect, false); g.FillPath(brush, path); }
                if (inside != null) { g.SetClip(path); inside(g); g.ResetClip(); }
                using (var pen = new Pen(outline, 1.3f)) g.DrawPath(pen, path);
            }
        }

        private void DrawPrism(Graphics g, float cx, float cy, float z0, float sx, float sy, float h, Color body, Color outline)
        {
            var p = new PointF[8];
            p[0] = Project(cx - sx, cy - sy, z0); p[1] = Project(cx + sx, cy - sy, z0); p[2] = Project(cx + sx, cy + sy, z0); p[3] = Project(cx - sx, cy + sy, z0);
            p[4] = Project(cx - sx, cy - sy, z0 + h); p[5] = Project(cx + sx, cy - sy, z0 + h); p[6] = Project(cx + sx, cy + sy, z0 + h); p[7] = Project(cx - sx, cy + sy, z0 + h);
            using (var b = new SolidBrush(ControlPaint.Light(body))) g.FillPolygon(b, new[] { p[0], p[1], p[5], p[4] });
            using (var b = new SolidBrush(body)) g.FillPolygon(b, new[] { p[1], p[2], p[6], p[5] });
            using (var b = new SolidBrush(ControlPaint.LightLight(body))) g.FillPolygon(b, new[] { p[4], p[5], p[6], p[7] });
            using (var pen = new Pen(outline, 1.3f))
            {
                foreach (var quad in new[] { new[] { p[0], p[1], p[5], p[4] }, new[] { p[1], p[2], p[6], p[5] }, new[] { p[4], p[5], p[6], p[7] }, new[] { p[0], p[3], p[7], p[4] }, new[] { p[2], p[3], p[7], p[6] } })
                    for (int i = 0; i < 4; i++) g.DrawLine(pen, quad[i], quad[(i + 1) % 4]);
            }
        }

        private void DrawFrustum(Graphics g, float cx, float cy, float z0, float sx1, float sy1, float sx2, float sy2, float h, Color body, Color outline)
        {
            PointF b0 = Project(cx - sx1, cy - sy1, z0); PointF b1 = Project(cx + sx1, cy - sy1, z0); PointF b2 = Project(cx + sx1, cy + sy1, z0); PointF b3 = Project(cx - sx1, cy + sy1, z0);
            PointF t0 = Project(cx - sx2, cy - sy2, z0 + h); PointF t1 = Project(cx + sx2, cy - sy2, z0 + h); PointF t2 = Project(cx + sx2, cy + sy2, z0 + h); PointF t3 = Project(cx - sx2, cy + sy2, z0 + h);
            using (var b = new SolidBrush(ControlPaint.Light(body))) g.FillPolygon(b, new[] { b0, b1, t1, t0 });
            using (var b = new SolidBrush(body)) g.FillPolygon(b, new[] { b1, b2, t2, t1 });
            using (var b = new SolidBrush(ControlPaint.Dark(body))) g.FillPolygon(b, new[] { t0, t1, t2, t3 });
            using (var pen = new Pen(outline, 1.3f))
            {
                foreach (var quad in new[] { new[] { b0, b1, t1, t0 }, new[] { b1, b2, t2, t1 }, new[] { b0, b3, t3, t0 } })
                    for (int i = 0; i < 4; i++) g.DrawLine(pen, quad[i], quad[(i + 1) % 4]);
                g.DrawPolygon(pen, new[] { t0, t1, t2, t3 });
            }
        }

        private void DrawFlange(Graphics g, PointF c, float r, Color body, Color outline)
        {
            float ry = Math.Max(1.5f, r * SinPitch);
            { var brush = ThemeManager.Gradient(ControlPaint.Light(body), ControlPaint.Dark(body), new RectangleF(c.X - r, c.Y - ry, r * 2, ry * 2), true); g.FillEllipse(brush, c.X - r, c.Y - ry, r * 2, ry * 2); }
            using (var pen = new Pen(outline, 1.3f)) g.DrawEllipse(pen, c.X - r, c.Y - ry, r * 2, ry * 2);
        }

        private void DrawDishHead(Graphics g, PointF c, float rx, float ry, bool up, Color body, Color outline)
        {
            if (rx < 1f || ry < 1f) return;
            float hh = Math.Max(2f, ry * 1.1f); var full = new RectangleF(c.X - rx, c.Y - hh, rx * 2, hh * 2); var gradRect = new RectangleF(c.X - rx, c.Y - hh, rx * 2, hh * 2);
            { var brush = ThemeManager.Gradient(ControlPaint.Light(body), ControlPaint.Dark(body), gradRect, true); if (up) g.FillPie(brush, full, 180, 180); else g.FillPie(brush, full, 0, 180); }
            using (var pen = new Pen(outline, 1.3f)) g.DrawArc(pen, full, up ? 180 : 0, 180);
        }

        private void DrawLegs(Graphics g, SceneObject o, float bodyR, float legH, float spread = 0.72f, float rrFrac = 0.13f)
        {
            float rr = Math.Max(0.045f, bodyR * rrFrac);
            foreach (float ang in new[] { 90f, 210f, 330f })
            {
                double a = ang * Math.PI / 180;
                DrawCylSeamless(g, o.X + (float)(bodyR * spread * Math.Cos(a)), o.Y + (float)(bodyR * spread * Math.Sin(a)), o.Elevation, rr, legH, SteelBody, InkOutline);
            }
        }

        private void DrawSaddle(Graphics g, float xCenter, float y, float zTop, float zBottom, float halfW)
        {
            PointF p1 = Project(xCenter - halfW, y, zTop); PointF p2 = Project(xCenter + halfW, y, zTop); PointF p3 = Project(xCenter + halfW * 0.68f, y, zBottom); PointF p4 = Project(xCenter - halfW * 0.68f, y, zBottom);
            var grad = new RectangleF(Math.Min(p1.X, p4.X), Math.Min(p1.Y, p3.Y), Math.Abs(p2.X - p1.X) + Math.Abs(p3.X - p4.X) + 4, Math.Abs(p3.Y - p1.Y) + 4);
            { var brush = ThemeManager.Gradient(ControlPaint.LightLight(SteelBody), ControlPaint.Dark(SteelBody), grad, false); g.FillPolygon(brush, new[] { p1, p2, p3, p4 }); }
            using (var pen = new Pen(InkOutline, 1.3f)) g.DrawPolygon(pen, new[] { p1, p2, p3, p4 });
        }

        /// <summary>v56 (реестр п.1): отрисовка колонны-абсорбера — вертикальный корпус (как сепаратор) с линиями тарелок.</summary>
        // v57 (реестр п.120, Т1) / v58 (Т2): расчётный терминал — «чёрный ящик».
        // Визуал ПОСЛЕ подгрузки метода приходит из .bmethod (цвет/форма/подпись интегрированы);
        // до подгрузки — нейтральный каркас со статусом «метод не загружен».
        private void DrawCalcTerminal(Graphics g, SceneObject o)
        {
            float r = (float)o.VesselDiameter / 2; float h = o.Height; float rx = Math.Max(0.4f, r) * _scale;
            var pTop = Project(o.X, o.Y, o.Elevation + h);
            var pBase = Project(o.X, o.Y, o.Elevation);
            float w = Math.Max(12f, rx * 1.6f);
            float top = Math.Min(pTop.Y, pBase.Y), bot = Math.Max(pTop.Y, pBase.Y);
            var rect = new RectangleF(pTop.X - w / 2, top, w, Math.Max(10f, bot - top));
            Color fill = Color.FromArgb(230, 22, 24, 28);
            if (!string.IsNullOrEmpty(o.TerminalColorHex))
            {
                try { var c = System.Drawing.ColorTranslator.FromHtml(o.TerminalColorHex); fill = Color.FromArgb(230, c.R, c.G, c.B); }
                catch { fill = Color.FromArgb(230, 22, 24, 28); }
            }
            bool round = string.Equals((o.TerminalShape ?? "").Trim(), "round", StringComparison.OrdinalIgnoreCase);
            using (var br = new SolidBrush(fill))
            {
                if (round) g.FillEllipse(br, rect);
                else g.FillRectangle(br, rect);
            }
            using (var pen = new Pen(Color.FromArgb(200, o.OutlineColor), 1.4f))
            {
                if (round) g.DrawEllipse(pen, rect);
                else g.DrawRectangle(pen, rect.X, rect.Y, rect.Width, rect.Height);
            }
            string label = !string.IsNullOrEmpty(o.TerminalLabel) ? o.TerminalLabel
                : (string.IsNullOrEmpty(o.TerminalMethodName) ? "метод не загружен" : o.TerminalMethodName);
            var fnt = ThemeManager.Font("Segoe UI", 7.5f);
            using (var brT = new SolidBrush(Color.FromArgb(220, 205, 215, 235)))
                g.DrawString(label, fnt, brT, rect.X + 2, rect.Y + 2);
            // v60 (п.120, полный Т3): тревожный знак — реверс потока на порту терминала
            if (o.TerminalReverseAlarm)
            {
                using (var penA = new Pen(Color.FromArgb(240, 220, 60, 50), 2.2f))
                {
                    if (round) g.DrawEllipse(penA, rect.X - 2, rect.Y - 2, rect.Width + 4, rect.Height + 4);
                    else g.DrawRectangle(penA, rect.X - 2, rect.Y - 2, rect.Width + 4, rect.Height + 4);
                }
                var fntA = ThemeManager.Font("Segoe UI", 11f, FontStyle.Bold);
                using (var brA = new SolidBrush(Color.FromArgb(240, 255, 80, 70)))
                    g.DrawString("!", fntA, brA, rect.X + rect.Width - 10, rect.Y - 6);
            }
        }

        private void DrawColumn(Graphics g, SceneObject o)
        {
            DrawVerticalVessel(g, o);
            int nTr = Math.Max(1, Math.Min(64, o.ColumnTrays));
            float rr = (float)o.VesselDiameter / 2; float hh = o.Height; float rxx = rr * _scale;
            float legH = hh * 0.14f; float bodyH = Math.Max(0.3f, hh - legH);
            float zBase = o.Elevation + legH;
            using (var pen = new Pen(Color.FromArgb(120, o.OutlineColor), 1.2f))
            {
                for (int k = 1; k < nTr; k++)
                {
                    float zz = zBase + bodyH * (float)k / nTr;
                    var p1 = Project(o.X - rxx * 0.7f, o.Y, zz);
                    var p2 = Project(o.X + rxx * 0.7f, o.Y, zz);
                    g.DrawLine(pen, p1, p2);
                }
            }
            if (o.ColumnConverged)
            {
                var pTop = Project(o.X, o.Y, o.Elevation + hh);
                using (var br = new SolidBrush(Color.FromArgb(160, 0, 170, 155)))
                    g.FillEllipse(br, pTop.X + rxx - 9, pTop.Y - 9, 9, 9);
            }
        }

        private void DrawVessel(Graphics g, SceneObject o)
        {
            if (o.VesselShape == VesselShape.Spherical) DrawSphericalVessel(g, o);
            else if (o.VesselShape == VesselShape.Horizontal) DrawHorizontalVessel(g, o);
            else DrawVerticalVessel(g, o);
        }

        private void DrawVerticalVessel(Graphics g, SceneObject o)
        {
            float r = (float)o.VesselDiameter / 2; float h = o.Height; float rx = r * _scale, ry = r * _scale * SinPitch; float legH = h * 0.14f; float bodyH = Math.Max(0.3f, h - legH - ry * 0.9f / _scale);
            Color body = o.BodyColor, outline = o.OutlineColor;
            DrawLegs(g, o, r, legH);
            DrawDishHead(g, Project(o.X, o.Y, o.Elevation + legH), rx, ry, false, body, outline);
            DrawCylSeamless(g, o.X, o.Y, o.Elevation + legH, r, bodyH, body, outline, topCap: false);
            DrawDishHead(g, Project(o.X, o.Y, o.Elevation + legH + bodyH), rx, ry, true, body, outline);

            float vLineWidth = Math.Max(2f, rx * 0.1f);
            using (var brush = new SolidBrush(Color.FromArgb(40, 40, 40)))
            {
                PointF bottom = Project(o.X, o.Y, o.Elevation + legH + 0.1f);
                PointF top = Project(o.X, o.Y, o.Elevation + legH + bodyH - 0.1f);
                g.DrawLine(new Pen(brush, vLineWidth), bottom, top);
            }
            if (o.LiquidLevel > 0.01)
            {
                float wFrac = (float)Math.Max(0, Math.Min(1, SmoothLevel(o.Id, 0, o.WaterLevel))); // v2.2-v6: сглаженный уровень
                float hcFrac = (float)Math.Max(0, Math.Min(1, o.HcLevel));
                if (wFrac > 0.01f)
                {
                    // v55.2 (ревью п.8/57): слой воды — от дна по WATERLEVEL (было двойное умножение
                    // на LiquidLevel — ошибка ~40 %)
                    float waterZ = o.Elevation + legH + bodyH * wFrac;
                    PointF wBottom = Project(o.X, o.Y, o.Elevation + legH + 0.1f);
                    PointF wTop = Project(o.X, o.Y, waterZ);
                    g.DrawLine(new Pen(Color.FromArgb(50, 110, 200), vLineWidth), wBottom, wTop);
                }
                if (hcFrac > 0.01f)
                {
                    // v55.2 (ревью п.8/57): граница УВ/газ — по УРОВНЮ ЖИДКОСТИ, граница вода/УВ —
                    // по верху слоя воды. HcLevel в отрисовке больше не участвует (поле — совместимость).
                    float hcZ = o.Elevation + legH + bodyH * (float)Math.Max((double)wFrac, SmoothLevel(o.Id, 1, o.LiquidLevel)); // v2.2-v6: сглаженный уровень
                    float hcBottomZ = o.Elevation + legH + bodyH * wFrac;
                    PointF hBottom = Project(o.X, o.Y, hcBottomZ);
                    PointF hTop = Project(o.X, o.Y, hcZ);
                    g.DrawLine(new Pen(Color.FromArgb(235, 140, 40), vLineWidth), hBottom, hTop);
                }
            }

            float headWorld = ry * 0.9f / _scale;
            PointF mh = Project(o.X, o.Y, o.Elevation + legH + bodyH + headWorld * 0.85f);
            float mrx = rx * 0.30f;
            { var brush = ThemeManager.Gradient(ControlPaint.Light(body), ControlPaint.Dark(body), new RectangleF(mh.X - mrx, mh.Y - mrx * 0.6f, mrx * 2, mrx * 1.2f), true); g.FillEllipse(brush, mh.X - mrx, mh.Y - mrx * 0.6f, mrx * 2, mrx * 1.2f); }
            using (var pen = new Pen(outline, 1.3f)) g.DrawEllipse(pen, mh.X - mrx, mh.Y - mrx * 0.6f, mrx * 2, mrx * 1.2f);
        }

        private void DrawHorizontalVessel(Graphics g, SceneObject o)
        {
            float r = (float)o.VesselDiameter / 2; float len = (float)o.VesselLength; float rx = r * _scale, ry = r * _scale * SinPitch; float z = o.Elevation + r;
            Color body = o.BodyColor, outline = o.OutlineColor; float groundZ = o.Elevation;
            PointF left = Project(o.X - len / 2, o.Y, z); PointF right = Project(o.X + len / 2, o.Y, z);
            DrawSaddle(g, o.X - len * 0.30f, o.Y, z - r * 0.75f, groundZ, r * 0.55f); DrawSaddle(g, o.X + len * 0.30f, o.Y, z - r * 0.75f, groundZ, r * 0.55f);
            DrawHorizCyl(g, left, right, rx, body, outline, inner =>
            {
                // v2.3-w16 (п.132, оформление Димы): уровнемер горизонтальной ёмкости — ВЕРТИКАЛЬНАЯ
                // шкала у правого торца (продольная линия вдоль корпуса вводила в заблуждение).
                float lgW = Math.Max(2f, ry * 0.16f);
                float lgX = right.X + rx * 0.5f;
                float lgTop = right.Y - ry * 0.95f, lgBot = right.Y + ry * 0.95f;
                using (var pen = new Pen(Color.FromArgb(40, 40, 40), lgW))
                    inner.DrawLine(pen, lgX, lgBot, lgX, lgTop);
                if (o.LiquidLevel > 0.01)
                {
                    float wFrac = (float)Math.Max(0, Math.Min(1, SmoothLevel(o.Id, 0, o.WaterLevel))); // v2.2-v6: сглаженный уровень
                    float liqFrac = (float)Math.Max(0, Math.Min(1, SmoothLevel(o.Id, 1, o.LiquidLevel)));
                    float span = lgBot - lgTop;
                    if (liqFrac > 0.005)
                    {
                        using (var pen = new Pen(Color.FromArgb(235, 140, 40), lgW))
                            inner.DrawLine(pen, lgX, lgBot, lgX, lgBot - span * liqFrac); // УВ — от дна до уровня жидкости
                    }
                    if (wFrac > 0.005)
                    {
                        using (var pen = new Pen(Color.FromArgb(50, 110, 200), lgW))
                            inner.DrawLine(pen, lgX, lgBot, lgX, lgBot - span * wFrac); // вода — нижний слой
                    }
                }
            });
        }

        /// <summary>v2.3-w16 (п.10, оформление): компрессор — вертикальный цилиндр с рёбрами охлаждения
        /// и фланцевой крышкой (раньше корпуса не было вовсе — только подпись и красный овал «привидения»).</summary>
        private void DrawCompressor(Graphics g, SceneObject o)
        {
            float r = (float)o.VesselDiameter / 2; float h = o.Height; float rx = r * _scale, ry = r * _scale * SinPitch;
            Color body = o.BodyColor, outline = o.OutlineColor;
            float legH = h * 0.10f, bodyH = Math.Max(0.3f, h * 0.62f);
            DrawLegs(g, o, r, legH);
            DrawDishHead(g, Project(o.X, o.Y, o.Elevation + legH), rx, ry, false, body, outline);
            DrawCylSeamless(g, o.X, o.Y, o.Elevation + legH, r, bodyH, body, outline, topCap: false);
            DrawDishHead(g, Project(o.X, o.Y, o.Elevation + legH + bodyH), rx, ry, true, body, outline);
            using (var pen = new Pen(Color.FromArgb(140, 60, 110, 175), Math.Max(2f, rx * 0.07f)))
            {
                for (int i = 1; i <= 3; i++)
                {
                    float frac = 0.2f + i * 0.16f;
                    PointF e1 = Project(o.X - r * 0.94f, o.Y, o.Elevation + legH + bodyH * frac);
                    PointF e2 = Project(o.X + r * 0.94f, o.Y, o.Elevation + legH + bodyH * frac);
                    g.DrawLine(pen, e1, e2);
                }
            }
            DrawPrism(g, o.X, o.Y, o.Elevation + legH + bodyH + ry * 0.9f / _scale, r * 0.26f, r * 0.26f, 0.16f, ControlPaint.Dark(body), outline);

            // v58.3.4 (Д-1, Дима 9b): пускатель компрессора — как у насоса (флаг тот же — PumpRunning)
            {
                var sw = PumpSwitchPoint(o);
                if (sw.HasValue)
                {
                    float rad = Math.Max(4.5f, 0.10f * r * _scale);
                    Color fill = o.PumpRunning ? Color.FromArgb(70, 190, 90) : Color.FromArgb(215, 70, 60);
                    using (var br = new SolidBrush(fill)) g.FillEllipse(br, sw.Value.X - rad, sw.Value.Y - rad, rad * 2, rad * 2);
                    using (var pen = new Pen(outline, 1.4f)) g.DrawEllipse(pen, sw.Value.X - rad, sw.Value.Y - rad, rad * 2, rad * 2);
                    if (_scale > 55f)
                    {
                        var f = ThemeManager.Font("Segoe UI", Math.Max(6.5f, 0.10f * r * _scale * 0.6f), FontStyle.Bold);
                        using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                            g.DrawString(o.PumpRunning ? "I" : "0", f, Brushes.White, sw.Value.X, sw.Value.Y, sf);
                    }
                }
            }
        }

        /// <summary>v2.3-w16 (п.10, оформление): эжектор — конус с расширяющимся соплом (объект
        /// «Эжектор-1» теперь имеет корпус, а не только подпись).</summary>
        private void DrawEjector(Graphics g, SceneObject o)
        {
            float r = (float)o.VesselDiameter / 2; float h = o.Height; float ry = r * _scale * SinPitch;
            Color body = o.BodyColor, outline = o.OutlineColor;
            float legH = h * 0.10f, midZ = o.Elevation + legH + r;
            DrawLegs(g, o, r * 0.6f, legH);
            float rr = r * _scale;
            PointF bl = Project(o.X - h * 0.28f, o.Y, midZ), br = Project(o.X + h * 0.28f, o.Y, midZ);
            using (var path = new System.Drawing.Drawing2D.GraphicsPath())
            {
                path.AddPolygon(new[] { new PointF(bl.X, bl.Y - rr * 0.8f), new PointF(br.X, br.Y - rr * 0.26f), new PointF(br.X, br.Y + rr * 0.26f), new PointF(bl.X, bl.Y + rr * 0.8f) });
                var rectG = new RectangleF(Math.Min(bl.X, br.X) - rr, bl.Y - rr, Math.Abs(br.X - bl.X) + rr * 2, rr * 2);
                var brush = ThemeManager.Gradient(ControlPaint.Light(body), ControlPaint.Dark(body), rectG, false); // w29: кэш — без using (диспоз кэш-кисти ронял последующие кадры: «set_WrapMode: Parameter is not valid»)
                g.FillPath(brush, path);
                using (var pen = new Pen(outline, 1.3f)) g.DrawPath(pen, path);
            }
            PointF nL = br, nR = Project(o.X + h * 0.42f, o.Y, midZ);
            float nr1 = rr * 0.26f, nr2 = rr * 0.14f;
            using (var path = new System.Drawing.Drawing2D.GraphicsPath())
            {
                path.AddPolygon(new[] { new PointF(nL.X, nL.Y - nr1), new PointF(nR.X, nR.Y - nr2), new PointF(nR.X, nR.Y + nr2), new PointF(nL.X, nL.Y + nr1) });
                using (var br2 = new SolidBrush(ControlPaint.Dark(body))) g.FillPath(br2, path);
                using (var pen = new Pen(outline, 1.3f)) g.DrawPath(pen, path);
            }
            // ПРАВКА 90 (П8в п.11, решение владельца): пускатель эжектора — зелёная/красная кнопка,
            // как у насоса; флаг EjectorRunning (ребро всаса при ВЫКЛ пассивно).
            {
                var sw90 = PumpSwitchPoint(o);
                if (sw90.HasValue)
                {
                    float rad90 = Math.Max(4.5f, 0.10f * rr);
                    Color fill90 = o.EjectorRunning ? Color.FromArgb(70, 190, 90) : Color.FromArgb(215, 70, 60);
                    using (var brS90 = new SolidBrush(fill90)) g.FillEllipse(brS90, sw90.Value.X - rad90, sw90.Value.Y - rad90, rad90 * 2, rad90 * 2);
                    using (var penS90 = new Pen(outline, 1.4f)) g.DrawEllipse(penS90, sw90.Value.X - rad90, sw90.Value.Y - rad90, rad90 * 2, rad90 * 2);
                    if (_scale > 55f)
                    {
                        var fS90 = ThemeManager.Font("Segoe UI", Math.Max(6.5f, rad90 * 0.6f), FontStyle.Bold);
                        using (var sfS90 = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                            g.DrawString(o.EjectorRunning ? "I" : "0", fS90, Brushes.White, sw90.Value.X, sw90.Value.Y, sfS90);
                    }
                }
            }
        }

        private void DrawSphericalVessel(Graphics g, SceneObject o)
        {
            float r = (float)o.VesselDiameter / 2; float pr = r * _scale; PointF c = Project(o.X, o.Y, o.Elevation + r); Color body = o.BodyColor, outline = o.OutlineColor;
            DrawLegs(g, o, r, r * 1.6f, spread: 0.62f, rrFrac: 0.09f);
            var rect = new RectangleF(c.X - pr, c.Y - pr, pr * 2, pr * 2);
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(rect);
                using (var brush = new PathGradientBrush(path)) { brush.CenterColor = ControlPaint.LightLight(body); brush.SurroundColors = new[] { ControlPaint.Dark(body) }; brush.CenterPoint = new PointF(c.X - pr * 0.3f, c.Y - pr * 0.3f); g.FillPath(brush, path); }
                using (var pen = new Pen(outline, 1.3f)) g.DrawPath(pen, path);
            }
        }

        private void DrawReactor(Graphics g, SceneObject o)
        {
            float r = (float)o.VesselDiameter / 2; float h = o.Height; float rx = r * _scale, ry = r * _scale * SinPitch; float skirtH = h * 0.09f; float headWorld = ry * 1.05f / _scale; float bodyH = Math.Max(0.3f, h - skirtH - headWorld * 1.1f);
            Color body = o.BodyColor, outline = o.OutlineColor;
            PointF sb = Project(o.X, o.Y, o.Elevation); float srx = r * 0.84f * _scale, sry = r * 0.84f * _scale * SinPitch;
            var skirtRect = new RectangleF(sb.X - srx, sb.Y - sry * 0.4f, srx * 2, skirtH * _scale + sry * 0.9f);
            { var brush = ThemeManager.Gradient(ControlPaint.LightLight(SteelBody), ControlPaint.Dark(SteelBody), skirtRect, true); g.FillRectangle(brush, skirtRect); }
            using (var br = new SolidBrush(Color.FromArgb(150, 90, 98, 110))) g.FillEllipse(br, sb.X - srx, sb.Y - sry, srx * 2, sry * 2);
            DrawDishHead(g, Project(o.X, o.Y, o.Elevation + skirtH), rx, ry, false, body, outline);
            DrawCylSeamless(g, o.X, o.Y, o.Elevation + skirtH, r, bodyH, body, outline, topCap: false);
            DrawDishHead(g, Project(o.X, o.Y, o.Elevation + skirtH + bodyH), rx, ry, true, body, outline);
            using (var pen = new Pen(Color.FromArgb(150, 60, 110, 175), 1.6f))
            {
                PointF j1 = Project(o.X, o.Y, o.Elevation + skirtH + bodyH * 0.10f); PointF j2 = Project(o.X, o.Y, o.Elevation + skirtH + bodyH * 0.60f);
                g.DrawLine(pen, j1.X - rx * 1.09f, j1.Y, j2.X - rx * 1.09f, j2.Y); g.DrawLine(pen, j1.X + rx * 1.09f, j1.Y, j2.X + rx * 1.09f, j2.Y);
                g.DrawArc(pen, j2.X - rx * 1.09f, j2.Y - ry * 0.5f, rx * 2.18f, ry, 0, 180);
            }
            DrawPrism(g, o.X, o.Y, o.Elevation + skirtH + bodyH + headWorld * 1.15f, r * 0.26f, r * 0.26f, 0.18f, ControlPaint.Dark(body), outline);
            using (var pen = new Pen(Color.FromArgb(190, outline), 1.8f))
            {
                PointF shaftTop = Project(o.X, o.Y, o.Elevation + skirtH + bodyH); PointF shaftBot = Project(o.X, o.Y, o.Elevation + skirtH + bodyH * 0.20f);
                g.DrawLine(pen, shaftTop, shaftBot);
                foreach (float fz in new[] { 0.30f, 0.46f })
                {
                    PointF imp = Project(o.X, o.Y, o.Elevation + skirtH + bodyH * fz); float iw = rx * 0.62f, ih = ry * 0.42f;
                    using (var bl = new Pen(Color.FromArgb(210, 60, 110, 175), Math.Max(2.5f, rx * 0.09f))) { g.DrawLine(bl, imp.X - iw, imp.Y + ih * 0.4f, imp.X - iw * 0.15f, imp.Y - ih * 0.4f); g.DrawLine(bl, imp.X + iw * 0.15f, imp.Y + ih * 0.4f, imp.X + iw, imp.Y - ih * 0.4f); }
                    using (var bp = new Pen(Color.FromArgb(190, outline), 1.4f)) g.DrawLine(bp, imp.X - iw, imp.Y + ih * 0.4f, imp.X + iw, imp.Y + ih * 0.4f);
                }
            }
        }

        private void DrawPump(Graphics g, SceneObject o)
        {
            // v26 (запрос технолога, п.1): насос «СТОИТ», а не лежит — мотор вертикально ПОД улиткой,
            // на крышке улитки — спираль (узнаваемая форма «улитки»). Точки подключения НЕ менялись:
            // In: 0,+0.85s,+0.52s; Out: 0,0,+1.22s — существующие связи остаются валидными.
            float s = o.DrawRadius * 0.75f; Color body = o.BodyColor, outline = o.OutlineColor; float z0 = o.Elevation;

            // Мотор — вертикальный цилиндр, стоящий на основании (z0..z0+0.24s)
            float motorZ = z0 + 0.24f * s;
            DrawCylSeamless(g, o.X, o.Y, z0, 0.30f * s, 0.24f * s, ControlPaint.Dark(body), outline, topCap: false);
            // Рёбра охлаждения мотора — кольца по корпусу
            using (var pen = new Pen(Color.FromArgb(140, outline), 1.2f))
            {
                for (int i = 0; i < 3; i++)
                {
                    var fp = Project(o.X, o.Y, z0 + (0.05f + 0.08f * i) * s);
                    float rr = 0.30f * s * _scale; float ry = Math.Max(1f, rr * SinPitch);
                    using (var pth = new GraphicsPath()) { pth.AddEllipse(fp.X - rr, fp.Y - ry, rr * 2, ry * 2); g.DrawPath(pen, pth); }
                }
            }

            // Улитка в центре (геометрия прежняя)
            float vr = 0.52f * s;
            DrawCylSeamless(g, o.X, o.Y, z0 + 0.24f * s, vr, 0.56f * s, body, outline, topCap: true);

            // Спираль улитки на верхней крышке
            {
                var pc = Project(o.X, o.Y, z0 + 0.80f * s);
                using (var spen = new Pen(Color.FromArgb(130, outline), 1.6f))
                {
                    var pts = new System.Collections.Generic.List<PointF>();
                    for (int k = 0; k <= 24; k++)
                    {
                        double tt = k / 24.0; double ang = tt * Math.PI * 1.6; float rad = (0.10f + 0.36f * (float)tt) * s * _scale;
                        pts.Add(new PointF(pc.X + (float)Math.Cos(ang) * rad, pc.Y + (float)Math.Sin(ang) * rad * Math.Max(0.25f, SinPitch)));
                    }
                    g.DrawLines(spen, pts.ToArray());
                }
            }

            // v34 (замечание технолога п.6): всас — по оси улитки (фланец в центре),
            // нагнетание — горизонтальный патрубок на периметре улитки (совпадает с PortPumpOut).
            // Позиции якорей заданы в SceneObject.EnsureDefaultNozzles и Nozzle.GetLocalOffset.
            {
                // Всас: фланец в центре оси улитки (In)
                var cin = Project(o.X, o.Y, z0 + 0.52f * s);
                float rin = 0.17f * s * _scale, ryin = Math.Max(1.5f, rin * SinPitch);
                { var brush = ThemeManager.Gradient(Color.FromArgb(120, 190, 240), ControlPaint.Dark(body), new RectangleF(cin.X - rin, cin.Y - ryin, rin * 2, ryin * 2), true); g.FillEllipse(brush, cin.X - rin, cin.Y - ryin, rin * 2, ryin * 2); }
                using (var pen = new Pen(Color.FromArgb(60, 120, 180), 1.6f)) g.DrawEllipse(pen, cin.X - rin, cin.Y - ryin, rin * 2, ryin * 2);
                // Нагнетание: патрубок вправо от периметра улитки (Out)
                PointF out1 = Project(o.X + 0.52f * s, o.Y, z0 + 0.52f * s);
                PointF out2 = Project(o.X + 0.88f * s, o.Y, z0 + 0.52f * s);
                DrawHorizCyl(g, out1, out2, 0.13f * s * _scale, ControlPaint.Dark(body), outline);
                float rOut = 0.15f * s * _scale; float ryOut = Math.Max(1.5f, rOut * SinPitch);
                { var brush = ThemeManager.Gradient(ControlPaint.Light(body), ControlPaint.Dark(body), new RectangleF(out2.X - rOut, out2.Y - ryOut, rOut * 2, ryOut * 2), true); g.FillEllipse(brush, out2.X - rOut, out2.Y - ryOut, rOut * 2, ryOut * 2); }
                using (var pen = new Pen(outline, 1.3f)) g.DrawEllipse(pen, out2.X - rOut, out2.Y - ryOut, rOut * 2, ryOut * 2);
            }

            // v34: пускатель насоса — зелёная/красная кнопка на корпусе мотора
            {
                var sw = PumpSwitchPoint(o);
                if (sw.HasValue)
                {
                    float r = Math.Max(4.5f, 0.10f * s * _scale);
                    Color fill = o.PumpRunning ? Color.FromArgb(70, 190, 90) : Color.FromArgb(215, 70, 60);
                    using (var br = new SolidBrush(fill)) g.FillEllipse(br, sw.Value.X - r, sw.Value.Y - r, r * 2, r * 2);
                    using (var pen = new Pen(outline, 1.4f)) g.DrawEllipse(pen, sw.Value.X - r, sw.Value.Y - r, r * 2, r * 2);
                    if (_scale > 55f)
                    {
                        var f = ThemeManager.Font("Segoe UI", Math.Max(6.5f, 0.10f * s * _scale * 0.6f), FontStyle.Bold);
                        using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                            g.DrawString(o.PumpRunning ? "I" : "0", f, Brushes.White, sw.Value.X, sw.Value.Y, sf);
                    }
                }
            }
        }

        /// <summary>v34: экранная точка пускателя (для отрисовки и клика), null — вне экрана.
        /// v58.3.4 (Д-1, замечание Димы 9b): пускатель и у компрессора — флаг тот же (PumpRunning),
        /// движок строит ребро компрессора с тем же гейтом останова.</summary>
        public PointF? PumpSwitchPoint(SceneObject o)
        {
            if (o == null) return null;
            // ПРАВКА 90 (П8в п.11, решение владельца): пускатель эжектора — флаг собственный
            // (EjectorRunning); точка — над верхней кромкой конуса (по геометрии DrawEjector).
            if (o.Kind == ObjectKind.Ejector)
                return Project(o.X - 0.28f * o.Height, o.Y, o.Elevation + o.Height * 0.10f + (float)o.VesselDiameter / 2 * 1.95f);
            if (o.Kind != ObjectKind.Pump && o.Kind != ObjectKind.Compressor) return null;
            var p = Project(o.X - 0.34f * o.Radius, o.Y, o.Elevation + 0.12f * o.DrawRadius);
            return p;
        }

        /// <summary>v34: клик по пускателю на канве (радиус захвата 9 px). v58.3.4 (Д-1): и у компрессора.
        /// ПРАВКА 90 (П8в п.11): и у эжектора.</summary>
        public SceneObject PumpSwitchAt(PointF screen)
        {
            foreach (var o in Objects)
            {
                if (o == null || (o.Kind != ObjectKind.Pump && o.Kind != ObjectKind.Compressor && o.Kind != ObjectKind.Ejector)) continue;
                var sw = PumpSwitchPoint(o);
                if (sw.HasValue && Math.Abs(screen.X - sw.Value.X) <= 10f && Math.Abs(screen.Y - sw.Value.Y) <= 10f)
                    return o;
            }
            return null;
        }

        private void DrawHeatExchanger(Graphics g, SceneObject o)
        {
            float R = o.Radius; float z0 = o.Elevation; float zc = z0 + 1.00f * R; float Rs = R * 0.62f; float tubeR = 0.025f * R; float dz = 0.42f * R; float ext = 1.05f * R;
            Color body = o.BodyColor, outline = o.OutlineColor; Color hot = Color.FromArgb(200, 60, 50); Color cold = Color.FromArgb(50, 110, 200);
            DrawTube(g, o.X, o.Y, zc + dz, -ext, +ext, tubeR, hot, outline); DrawTube(g, o.X, o.Y, zc - dz, -ext, +ext, tubeR, cold, outline);
            PointF c = Project(o.X, o.Y, zc); float rc = Rs * _scale;
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(c.X - rc, c.Y - rc, rc * 2, rc * 2);
                using (var pgb = new PathGradientBrush(path)) { pgb.CenterPoint = new PointF(c.X - rc * 0.35f, c.Y - rc * 0.45f); pgb.CenterColor = Color.FromArgb(120, ControlPaint.LightLight(body)); pgb.SurroundColors = new[] { Color.FromArgb(120, ControlPaint.Dark(body)) }; g.FillPath(pgb, path); }
            }
            using (var br = new SolidBrush(Color.FromArgb(50, Color.White))) g.FillEllipse(br, c.X - rc * 0.52f, c.Y - rc * 0.62f, rc * 0.55f, rc * 0.38f);
            using (var pen = new Pen(outline, 1.5f)) g.DrawEllipse(pen, c.X - rc, c.Y - rc, rc * 2, rc * 2);
            DrawTubeNearSegments(g, o, zc + dz, hot, Rs, dz, tubeR, ext, outline); DrawTubeNearSegments(g, o, zc - dz, cold, Rs, dz, tubeR, ext, outline);
        }

        private void DrawTube(Graphics g, float cx, float cy, float zAxis, float xFrom, float xTo, float r, Color flowColor, Color outline)
        {
            float sy = Math.Max(0.3f, r); float hz = Math.Max(0.3f, r); float xA = Math.Min(xFrom, xTo), xB = Math.Max(xFrom, xTo);
            var vYmL = Project(cx + xA, cy - sy, zAxis - hz); var vYmR = Project(cx + xB, cy - sy, zAxis - hz); var vYpL = Project(cx + xA, cy + sy, zAxis - hz); var vYpR = Project(cx + xB, cy + sy, zAxis - hz);
            var uYmL = Project(cx + xA, cy - sy, zAxis + hz); var uYmR = Project(cx + xB, cy - sy, zAxis + hz); var uYpL = Project(cx + xA, cy + sy, zAxis + hz); var uYpR = Project(cx + xB, cy + sy, zAxis + hz);
            Color body = flowColor; Color light = ControlPaint.Light(body); Color dark = ControlPaint.Dark(body); Color lightLight = ControlPaint.LightLight(body);
            { var brush = ThemeManager.Gradient(lightLight, light, new RectangleF(Math.Min(vYmL.X, vYmR.X), Math.Min(vYmL.Y, uYmR.Y), Math.Max(1f, Math.Abs(vYmR.X - vYmL.X) + 2f), Math.Max(1f, Math.Abs(uYmR.Y - vYmL.Y) + 2f)), false); g.FillPolygon(brush, new[] { vYmL, vYmR, uYmR, uYmL }); }
            { var brush = ThemeManager.Gradient(light, dark, new RectangleF(Math.Min(vYpL.X, vYpR.X), Math.Min(vYpL.Y, uYpR.Y), Math.Max(1f, Math.Abs(vYpR.X - vYpL.X) + 2f), Math.Max(1f, Math.Abs(uYpR.Y - vYpL.Y) + 2f)), false); g.FillPolygon(brush, new[] { vYpL, vYpR, uYpR, uYpL }); }
            using (var br = new SolidBrush(light)) g.FillPolygon(br, new[] { uYmL, uYmR, uYpR, uYpL });
            using (var pen = new Pen(outline, 1.2f)) { g.DrawPolygon(pen, new[] { uYmL, uYmR, uYpR, uYpL }); g.DrawLine(pen, vYmL, uYmL); g.DrawLine(pen, vYpL, uYpL); g.DrawLine(pen, vYmL, vYpL); g.DrawLine(pen, vYmR, vYpR); }
            using (var pen = new Pen(Color.FromArgb(200, 0, 170, 160), 1.4f)) { g.DrawLine(pen, uYmL, uYmR); g.DrawLine(pen, uYpL, uYpR); }
        }

        private void DrawTubeNearSegments(Graphics g, SceneObject o, float zAxis, Color col, float Rs, float dz, float tubeR, float ext, Color outline)
        {
            float d1 = (float)DepthOf(o.X - ext, o.Y);
            float d2 = (float)DepthOf(o.X + ext, o.Y);
            bool nearIsLeft = d1 > d2;
            float rxSq = Rs * Rs - dz * dz - tubeR * tubeR;
            float xe = rxSq > 0 ? (float)Math.Sqrt(rxSq) : 0f;
            if (nearIsLeft) DrawTube(g, o.X, o.Y, zAxis, -ext, -xe, tubeR, col, outline);
            else DrawTube(g, o.X, o.Y, zAxis, xe, ext, tubeR, col, outline);
        }

        private void DrawSphericalHC(Graphics g, SceneObject o, bool isHeater)
        {
            float R = o.Radius; float z0 = o.Elevation; float zc = z0 + 1.00f * R; float Rs = R * 0.62f;
            Color body = o.BodyColor, outline = o.OutlineColor; Color sign = isHeater ? Color.FromArgb(220, 60, 50) : Color.FromArgb(50, 110, 200);
            PointF c = Project(o.X, o.Y, zc); float rc = Rs * _scale;
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(c.X - rc, c.Y - rc, rc * 2, rc * 2);
                using (var pgb = new PathGradientBrush(path)) { pgb.CenterPoint = new PointF(c.X - rc * 0.35f, c.Y - rc * 0.45f); pgb.CenterColor = ControlPaint.LightLight(body); pgb.SurroundColors = new[] { ControlPaint.Dark(body) }; g.FillPath(pgb, path); }
            }
            using (var br = new SolidBrush(Color.FromArgb(60, Color.White))) g.FillEllipse(br, c.X - rc * 0.52f, c.Y - rc * 0.62f, rc * 0.55f, rc * 0.38f);
            using (var pen = new Pen(outline, 1.5f)) g.DrawEllipse(pen, c.X - rc, c.Y - rc, rc * 2, rc * 2);
            float len = rc * 0.85f; float shaft = Math.Max(2.2f, rc * 0.14f); float head = rc * 0.34f; float dir = isHeater ? -1f : 1f;
            float y0 = c.Y + dir * len * 0.30f; float y1 = c.Y + dir * len * 0.70f; float yTip = c.Y + dir * len;
            using (var br = new SolidBrush(sign)) { g.FillRectangle(br, c.X - shaft, Math.Min(y0, y1), shaft * 2, Math.Abs(y1 - y0)); g.FillPolygon(br, new[] { new PointF(c.X - head, y1), new PointF(c.X + head, y1), new PointF(c.X, yTip) }); }

            // v34 (замечание технолога п.3): у охладителя — вертушка АВО; цвет = степень нагрузки
            // по теплосъёму (LoadPercent: 0 % — серый, 100 % — насыщенный синий).
            if (!isHeater)
            {
                float fr = Math.Max(4f, rc * 0.42f); float fry = Math.Max(2f, fr * SinPitch);
                double load = Math.Max(0, Math.Min(100, o.LoadPercent)) / 100.0;
                Color fanColor = Color.FromArgb(90 + (int)(140 * load), (int)(60 + 40 * load), (int)(90 + 80 * load), (int)(110 + 120 * load));
                using (var pen = new Pen(fanColor, Math.Max(2f, fr * 0.16f)))
                {
                    for (int k = 0; k < 4; k++)
                    {
                        double a = k * Math.PI / 2.0 + load * Math.PI / 6.0;
                        var tip = new PointF(c.X + (float)(Math.Cos(a) * fr), c.Y + (float)(Math.Sin(a) * fry));
                        g.DrawLine(pen, c.X, c.Y, tip.X, tip.Y);
                    }
                }
                using (var br = new SolidBrush(fanColor)) g.FillEllipse(br, c.X - fr * 0.22f, c.Y - fry * 0.22f, fr * 0.44f, fry * 0.44f);
                using (var pen2 = new Pen(Color.FromArgb(160, outline), 1.2f)) g.DrawEllipse(pen2, c.X - fr, c.Y - fry, fr * 2, fry * 2);
            }
        }

        private void DrawHeater(Graphics g, SceneObject o) { DrawSphericalHC(g, o, isHeater: true); }
        private void DrawCooler(Graphics g, SceneObject o) { DrawSphericalHC(g, o, isHeater: false); }

        /// <summary>v34 (замечание технолога п.5): горит ли печь — есть ли фактическая подача топлива.
        /// До первого расчёта и без подключённого топливного патрубка считаем по конфигурации.</summary>
        private bool FurnaceIsBurning(SceneObject o)
        {
            var cfg = o.FurnaceConfig;
            if (cfg == null) return false;
            // v36 (ревью 3): пламя — по ФАКТИЧЕСКОЙ подаче топлива, консистентно с
            // FurnaceEngine.CalculateFurnace. Флаг HasFuelGas управляет только ВНУТРЕННЕЙ
            // подачей (FuelFlowNm3h), а не рисунком пламени.
            var fuel = o.Nozzles?.FirstOrDefault(n => n != null && n.Role == NozzleRole.FurnaceFuel);
            if (fuel == null || Connections == null) return cfg.HasFuelGas && cfg.FuelFlowNm3h > 0;
            var conns = Connections.Where(c => (c.ToId == o.Id && c.ToNozzleId == fuel.Id) || (c.FromId == o.Id && c.FromNozzleId == fuel.Id)).ToList();
            if (conns.Count == 0) return cfg.HasFuelGas && cfg.FuelFlowNm3h > 0;
            var hyd = HydraulicResult;
            if (hyd == null) return true;
            foreach (var c in conns)
            {
                var edge = hyd.FindEdge(c.Id);
                if (edge != null && Math.Abs(edge.Q) > 1e-9) return true;
            }
            return false;
        }

        private void DrawSensor(Graphics g, SceneObject o)
        {
            float R = o.DrawRadius; float z0 = o.Elevation; float zc = z0 + 1.0f * R; float Rs = R * 0.62f;
            Color body = o.BodyColor, outline = o.OutlineColor;

            DrawTube(g, o.X, o.Y, zc, -Rs * 0.9f, Rs * 0.9f, Rs * 0.15f, Color.FromArgb(100, 100, 100), outline);

            PointF c = Project(o.X, o.Y, zc);
            float rc = Rs * _scale;

            using (var path = new GraphicsPath())
            {
                path.AddEllipse(c.X - rc, c.Y - rc, rc * 2, rc * 2);
                using (var pgb = new PathGradientBrush(path)) { pgb.CenterPoint = new PointF(c.X - rc * 0.35f, c.Y - rc * 0.45f); pgb.CenterColor = ControlPaint.LightLight(body); pgb.SurroundColors = new[] { ControlPaint.Dark(body) }; g.FillPath(pgb, path); }
            }
            using (var br = new SolidBrush(Color.FromArgb(60, Color.White))) g.FillEllipse(br, c.X - rc * 0.52f, c.Y - rc * 0.62f, rc * 0.55f, rc * 0.38f);
            float ringW = Math.Max(2.5f, rc * 0.1f);
            using (var pen = new Pen(Color.FromArgb(150, Color.DarkGray), ringW))
            {
                g.DrawEllipse(pen, c.X - rc, c.Y - rc * SinPitch, rc * 2, rc * 2 * SinPitch);
                g.DrawEllipse(pen, c.X - rc * 0.6f, c.Y - rc, rc * 1.2f, rc * 2);
            }
            using (var pen = new Pen(outline, 1.0f)) g.DrawEllipse(pen, c.X - rc, c.Y - rc, rc * 2, rc * 2);

            // v25: индикация аварии — красное кольцо вокруг датчика
            if (o.AlarmState != 0)
            {
                using (var pen = new Pen(Color.FromArgb(220, 200, 40, 40), Math.Max(2.5f, rc * 0.18f)))
                    g.DrawEllipse(pen, c.X - rc * 1.3f, c.Y - rc * 1.3f, rc * 2.6f, rc * 2.6f);
            }

            // v2.2-v6: спарклайн датчика при наведении (данные уже в сцене — SensorHistory)
            if (o == _hover && o.SensorHistory != null && o.SensorHistory.Count >= 2)
                DrawSensorSparkline(g, c, rc, o.SensorHistory);
        }

        private void DrawController(Graphics g, SceneObject o)
        {
            Color body = o.BodyColor, outline = o.OutlineColor;
            float s = o.DrawRadius * 0.55f; float z0 = o.Elevation;
            DrawPrism(g, o.X, o.Y, z0, s, s * 0.55f, s * 0.9f, body, outline);

            var c = Project(o.X, o.Y, z0 + s * 0.55f);
            var font = ThemeManager.Font("Segoe UI", 9f, FontStyle.Bold);
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString("PID", font, Brushes.White, c.X, c.Y, sf);

            float bw = s * _scale * 1.6f, bh = 6f;
            var bp = Project(o.X, o.Y, z0 - 0.15f);
            using (var bg = new SolidBrush(Color.FromArgb(90, 0, 0, 0))) g.FillRectangle(bg, bp.X - bw / 2, bp.Y, bw, bh);
            float fill = Math.Max(0f, Math.Min(1f, (float)o.PidOutput));
            if (fill > 0.001f)
                using (var fg = new SolidBrush(Color.FromArgb(0, 200, 180))) g.FillRectangle(fg, bp.X - bw / 2, bp.Y, bw * fill, bh);
            using (var pen = new Pen(outline, 1f)) g.DrawRectangle(pen, bp.X - bw / 2, bp.Y, bw, bh);

            if (o.PidTargetConnId > 0 && Connections != null)
            {
                var conn = Connections.FirstOrDefault(x => x.Id == o.PidTargetConnId);
                if (conn != null)
                {
                    var from = Objects.FirstOrDefault(x => x.Id == conn.FromId);
                    var to = Objects.FirstOrDefault(x => x.Id == conn.ToId);
                    if (from != null && to != null)
                    {
                        PointF mid = new PointF(
                            (ConnectionEndpoint(from, conn, true).X + ConnectionEndpoint(to, conn, false).X) / 2f,
                            (ConnectionEndpoint(from, conn, true).Y + ConnectionEndpoint(to, conn, false).Y) / 2f);
                        PointF ctrlTop = Project(o.X, o.Y, z0 + s * 0.9f);
                        using (var pen = new Pen(Color.FromArgb(120, 180, 100, 200), 1.3f) { DashStyle = DashStyle.Dash })
                            g.DrawLine(pen, ctrlTop, mid);
                    }
                }
            }
        }

        private void DrawCheckValveSymbol(Graphics g, PointF p, bool selected, bool reversed)
        {
            float r = 9f;
            // v2.2-v8: спрайт обратного клапана — 4 варианта (selected × reversed), кэш по ключу
            var sprite = ThemeManager.GetSprite("cv:" + selected + ":" + reversed, 24, 24,
                gg => RenderCheckValveSprite(gg, selected, reversed));
            g.DrawImage(sprite, p.X - 12, p.Y - 12, 24, 24);
            Color border = selected ? Color.FromArgb(230, 120, 0) : Color.FromArgb(180, 60, 50);

            // Стрелка разрешённого направления (ревью v16 У1.5): направление читается на схеме,
            // не только в свойствах. reversed=false → А→Б (вправо), true → Б→А (влево).
            using (var pen = new Pen(border, 1.6f))
            {
                int dir = reversed ? -1 : 1;
                float ay = p.Y + r + 4f;
                g.DrawLine(pen, p.X - dir * 7f, ay, p.X + dir * 7f, ay);
                g.FillPolygon(new SolidBrush(border), new[]
                {
                    new PointF(p.X + dir * 9f, ay),
                    new PointF(p.X + dir * 4f, ay - 3f),
                    new PointF(p.X + dir * 4f, ay + 3f)
                });
            }
        }

        private void DrawNodeCube(Graphics g, float cx, float cy, float z0, float size, Color bodyColor)
        {
            float s = size; float h = size * 1.10f; float cham = s * 0.18f;
            Color body = bodyColor; Color light = ControlPaint.Light(body); Color dark = ControlPaint.Dark(body); Color lightLight = ControlPaint.LightLight(body); Color accent = Color.FromArgb(0, 170, 160); Color outline = Color.FromArgb(30, 36, 44);
            PointF b0 = Project(cx - s, cy - s, z0); PointF b3 = Project(cx - s, cy + s, z0); PointF b1 = Project(cx + s, cy - s, z0); PointF b2 = Project(cx + s, cy + s, z0);
            PointF b0i = Project(cx - s + cham, cy - s + cham, z0); PointF b3i = Project(cx - s + cham, cy + s - cham, z0); PointF b1i = Project(cx + s - cham, cy - s + cham, z0); PointF b2i = Project(cx + s - cham, cy + s - cham, z0);
            PointF t0 = Project(cx - s, cy - s, z0 + h); PointF t1 = Project(cx + s, cy - s, z0 + h); PointF t2 = Project(cx + s, cy + s, z0 + h); PointF t3 = Project(cx - s, cy + s, z0 + h);
            PointF t0i = Project(cx - s + cham, cy - s + cham, z0 + h); PointF t3i = Project(cx - s + cham, cy + s - cham, z0 + h); PointF t1i = Project(cx + s - cham, cy - s + cham, z0 + h); PointF t2i = Project(cx + s - cham, cy + s - cham, z0 + h);
            { var brush = ThemeManager.Gradient(lightLight, light, new RectangleF(Math.Min(b0.X, b3.X), Math.Min(b0.Y, t0.Y), Math.Max(1f, Math.Abs(b3.X - b0.X) + 2f), Math.Max(1f, Math.Abs(t0.Y - b0.Y) + 2f)), false); g.FillPolygon(brush, new[] { b0, b0i, t0i, t0 }); g.FillPolygon(brush, new[] { b0i, b3i, t3i, t0i }); }
            { var brush = ThemeManager.Gradient(light, dark, new RectangleF(Math.Min(b1.X, b2.X), Math.Min(b1.Y, t1.Y), Math.Max(1f, Math.Abs(b2.X - b1.X) + 2f), Math.Max(1f, Math.Abs(t1.Y - b1.Y) + 2f)), false); g.FillPolygon(brush, new[] { b1, b1i, t1i, t1 }); g.FillPolygon(brush, new[] { b1i, b2i, t2i, t1i }); }
            using (var br = new SolidBrush(light)) g.FillPolygon(br, new[] { t0, t1, t2, t3 });
            using (var pen = new Pen(dark, Math.Max(1.4f, s * 0.055f * _scale))) g.DrawPolygon(pen, new[] { t0i, t1i, t2i, t3i });
            PointF cI = Project(cx, cy, z0 + h); float ri = s * 0.26f * _scale; float riY = Math.Max(1.5f, ri * SinPitch);
            using (var pen = new Pen(accent, Math.Max(1.6f, ri * 0.22f))) g.DrawEllipse(pen, cI.X - ri, cI.Y - riY, ri * 2, riY * 2);
            using (var br = new SolidBrush(accent)) g.FillEllipse(br, cI.X - ri * 0.35f, cI.Y - riY * 0.35f, ri * 0.7f, riY * 0.7f);
            using (var pen = new Pen(Color.FromArgb(110, Color.White), 1.2f)) { g.DrawLine(pen, t0, t0i); g.DrawLine(pen, t1, t1i); g.DrawLine(pen, t2, t2i); g.DrawLine(pen, t3, t3i); }
            using (var pen = new Pen(Color.FromArgb(200, accent), 1.6f)) { g.DrawLine(pen, t0, t1); g.DrawLine(pen, t3, t2); }
            using (var pen = new Pen(outline, 1.3f)) { g.DrawPolygon(pen, new[] { t0, t1, t2, t3 }); g.DrawLine(pen, t0, b0); g.DrawLine(pen, t1, b1); g.DrawLine(pen, t2, b2); g.DrawLine(pen, t3, b3); g.DrawPolygon(pen, new[] { b0, b1, b2, b3 }); }
        }

        private void DrawNode(Graphics g, SceneObject o)
        {
            float R = o.Radius; float unit = R * 0.62f / 5f; float z0 = o.Elevation; float cz = z0 + R * 0.55f; float step = 1.5f * unit;
            var cubes = new (float dx, float dy, float dz)[] { (0f, 0f, 0f), (-step, 0f, 0f), (step, 0f, 0f), (0f, -step, 0f), (0f, step, 0f), (0f, 0f, step), (0f, 0f, -step) };
            Color nodeColor = o.BodyColor;
            foreach (var c in cubes.OrderBy(c => DepthOf(o.X + c.dx, o.Y + c.dy) - c.dz * 0.6))
            {
                var nz = o.Nozzles?.FirstOrDefault(n => n.FixedX == c.dx && n.FixedY == c.dy && Math.Abs(n.FixedZ - (cz + c.dz)) < 0.01f);
                Color col = nodeColor;
                if (nz != null) { if (LinkSource == o && _linkSourceNozzleId == nz.Id) col = Color.FromArgb(255, 140, 30); else if (_hoverNozzle != null && _hoverNozzle.Item2 == nz) col = Color.FromArgb(255, 220, 100); }
                DrawNodeCube(g, o.X + c.dx, o.Y + c.dy, cz + c.dz, unit, col);
            }
        }

        private void DrawTerminal(Graphics g, SceneObject o)
        {
            float r = o.DrawRadius * 0.5f; float h = o.Height; Color body = o.BodyColor, outline = o.OutlineColor;
            DrawCylSeamless(g, o.X, o.Y, o.Elevation, r, Math.Max(0.25f, h - 0.22f), body, outline);
            PointF c = Project(o.X, o.Y, o.Elevation + h - 0.22f); DrawFlange(g, c, r * _scale * 1.45f, ControlPaint.Light(body), outline);
        }

        private void DrawFurnace(Graphics g, SceneObject o)
        {
            float s = o.DrawRadius * 0.75f; Color body = o.BodyColor, outline = o.OutlineColor; float z0 = o.Elevation;
            DrawPrism(g, o.X, o.Y, z0, 1.00f * s, 0.95f * s, 0.08f * s, SteelBody, outline);
            float radH = 1.05f * s;
            DrawDishHead(g, Project(o.X, o.Y, z0 + 0.08f * s), 0.85f * s * _scale, 0.85f * s * _scale * SinPitch, false, body, outline);
            DrawCylSeamless(g, o.X, o.Y, z0 + 0.08f * s, 0.85f * s, radH, body, outline, topCap: false);
            var d1 = Project(o.X, o.Y - 0.85f * s, z0 + 0.22f * s); var d2 = Project(o.X, o.Y - 0.85f * s, z0 + 0.62f * s);
            float dw = 0.30f * s * _scale;
            using (var br = new SolidBrush(Color.FromArgb(52, 40, 34))) g.FillEllipse(br, d1.X - dw, d1.Y - dw * 0.5f, dw * 2, (d2.Y - d1.Y) + dw * 0.5f);
            using (var pen = new Pen(Color.FromArgb(150, outline), 1.2f)) g.DrawEllipse(pen, d1.X - dw, d1.Y - dw * 0.5f, dw * 2, (d2.Y - d1.Y) + dw * 0.5f);
            // v34 (замечание технолога п.5): пламя рисуется только когда печь фактически генерирует
            // тепло (подача топлива > 0); до первого расчёта считаем конфигурацию — есть ли топливо.
            if (FurnaceIsBurning(o))
                DrawFlame(g, new PointF(d1.X, d1.Y + (d2.Y - d1.Y) * 0.45f), (d2.Y - d1.Y) * 1.15f);

            // v34 (замечание технолога п.5): топливный патрубок — снизу, спереди, с жёлтой маркировкой;
            // цветные фланцы: вход — голубой, выход — терракотовый (идентификация in/out на канве).
            {
                var nzIn = o.Nozzles?.FirstOrDefault(n => n != null && n.Role == NozzleRole.FurnaceIn);
                var nzOut = o.Nozzles?.FirstOrDefault(n => n != null && n.Role == NozzleRole.FurnaceOut);
                var nzFuel = o.Nozzles?.FirstOrDefault(n => n != null && n.Role == NozzleRole.FurnaceFuel);
                if (nzIn != null)
                {
                    var wp = nzIn.GetWorldPosition(o); var pt = Project(wp.Item1, wp.Item2, wp.Item3);
                    float rr = Math.Max(3.5f, 0.09f * s * _scale);
                    using (var br = new SolidBrush(Color.FromArgb(70, 150, 215))) g.FillEllipse(br, pt.X - rr, pt.Y - rr, rr * 2, rr * 2);
                    using (var pen = new Pen(outline, 1.2f)) g.DrawEllipse(pen, pt.X - rr, pt.Y - rr, rr * 2, rr * 2);
                }
                if (nzOut != null)
                {
                    var wp = nzOut.GetWorldPosition(o); var pt = Project(wp.Item1, wp.Item2, wp.Item3);
                    float rr = Math.Max(3.5f, 0.09f * s * _scale);
                    using (var br = new SolidBrush(Color.FromArgb(195, 95, 60))) g.FillEllipse(br, pt.X - rr, pt.Y - rr, rr * 2, rr * 2);
                    using (var pen = new Pen(outline, 1.2f)) g.DrawEllipse(pen, pt.X - rr, pt.Y - rr, rr * 2, rr * 2);
                }
                if (nzFuel != null)
                {
                    var wp = nzFuel.GetWorldPosition(o); var pt = Project(wp.Item1, wp.Item2, wp.Item3);
                    float rr = Math.Max(3.5f, 0.10f * s * _scale);
                    using (var br = new SolidBrush(Color.FromArgb(240, 200, 40))) g.FillEllipse(br, pt.X - rr, pt.Y - rr, rr * 2, rr * 2);
                    using (var pen = new Pen(outline, 1.4f)) g.DrawEllipse(pen, pt.X - rr, pt.Y - rr, rr * 2, rr * 2);
                    // Сам патрубок топлива — короткая труба снизу спереди корпуса
                    var t1 = Project(o.X, o.Y + 0.60f * s, z0 + 0.10f * s);
                    var t2 = Project(o.X, o.Y + 0.88f * s, z0 + 0.10f * s);
                    DrawHorizCyl(g, t1, t2, 0.09f * s * _scale, Color.FromArgb(215, 180, 60), outline);
                }
            }
            DrawFrustum(g, o.X, o.Y, z0 + 0.08f * s + radH, 0.85f * s, 0.85f * s, 0.42f * s, 0.42f * s, 0.38f * s, body, outline);
            DrawCylSeamless(g, o.X, o.Y, z0 + 0.08f * s + radH + 0.38f * s, 0.42f * s, 0.45f * s, ControlPaint.Dark(body), outline, topCap: false);
            DrawCylSeamless(g, o.X, o.Y, z0 + 0.08f * s + radH + 0.83f * s, 0.20f * s, 0.95f * s, SteelBody, outline);
            float stackTopZ = z0 + (0.08f + radH / s + 0.38f + 0.45f + 0.95f) * s;
            DrawFlange(g, Project(o.X, o.Y, stackTopZ), 0.24f * s * _scale, ControlPaint.Light(SteelBody), outline);
        }

        private void DrawFlame(Graphics g, PointF c, float h)
        {
            float w = h * 0.6f;
            using (var br = new SolidBrush(Color.FromArgb(235, 125, 45))) g.FillPolygon(br, new[] { new PointF(c.X, c.Y - h * 0.55f), new PointF(c.X + w * 0.5f, c.Y + h * 0.30f), new PointF(c.X + w * 0.24f, c.Y + h * 0.5f), new PointF(c.X - w * 0.24f, c.Y + h * 0.5f), new PointF(c.X - w * 0.5f, c.Y + h * 0.30f) });
            using (var br = new SolidBrush(Color.FromArgb(250, 205, 95))) g.FillPolygon(br, new[] { new PointF(c.X, c.Y - h * 0.14f), new PointF(c.X + w * 0.22f, c.Y + h * 0.42f), new PointF(c.X - w * 0.22f, c.Y + h * 0.42f) });
        }

        private void DrawPortMarkers(Graphics g) { }

        private class PendingPipeLabel { public PointF Mid; public SizeF Size; public string Text; public bool Selected; }
        private readonly List<PendingPipeLabel> _pipeLabels = new List<PendingPipeLabel>();

        private void DrawPipe(Graphics g, SceneObject from, SceneObject to, SceneConnection conn, bool drawLabelsDirect = true)
        {
            bool selected = (conn == SelectedConnection);
            var path = ConnectionPathPoints(from, to, conn);
            PointF a = path[0], b = path[path.Count - 1];
            var hyd = HydraulicResult?.FindEdge(conn.Id);

            Color pipe = conn.PipeColor;
            if (selected)
            {
                pipe = Color.FromArgb(255, 140, 40);
            }
            else if (hyd != null)
            {
                if (Math.Abs(hyd.Q) < 1e-9)
                {
                    pipe = Color.FromArgb(150, 155, 165);
                }
                else
                {
                    double waterFrac = 0;
                    if (hyd.MoleFractions != null)
                    {
                        int wIdx = ComponentLibrary.Items.FindIndex(c => c.Name == "Вода");
                        if (wIdx >= 0 && wIdx < hyd.MoleFractions.Length) waterFrac = hyd.MoleFractions[wIdx];
                        // v43 (аудит 2.22): магический fallback индекса 17 убран — только поиск по имени «Вода»
                    }

                    if (waterFrac > 0.5)
                    {
                        pipe = Color.FromArgb(60, 170, 80);
                    }
                    else
                    {
                        double beta = 0;
                        if (hyd.MoleFractions != null)
                        {
                            double temp = !double.IsNaN(hyd.TIn) ? hyd.TIn : 20;
                            var nodeA = HydraulicResult?.FindNode(hyd.NodeAKey);
                            double press = nodeA != null && !double.IsNaN(nodeA.Pressure) ? nodeA.Pressure : 1.0;
                            // ЦВЕТ ТРУБЫ (ревью v14 п.6): намеренно идеальная модель — DrawPipe вызывается
                            // на каждый кадр отрисовки, PR-флэш здесь недопустимо дорог. Косметика;
                            // β для отображения значений — через FlashFor (единая модель).
                            var fl = FlashEngine.FromMoleFractions(hyd.MoleFractions, press, temp);
                            beta = Math.Max(0.0, Math.Min(1.0, fl.Beta));
                        }

                        int cr = (int)(235 + (100 - 235) * beta);
                        int cg = (int)(140 + (200 - 140) * beta);
                        int cb = (int)(40 + (255 - 40) * beta);
                        pipe = Color.FromArgb(cr, cg, cb);
                    }
                }
            }

            Color dark = selected ? Color.FromArgb(170, 80, 0) : ControlPaint.Dark(pipe);
            Color gloss = selected ? Color.FromArgb(255, 220, 160) : ControlPaint.LightLight(pipe);

            var shadowPts = path.Select(p => new PointF(p.X + 2.5f, p.Y + 3.5f)).ToArray();
            using (var penShadow = new Pen(Color.FromArgb(55, 30, 40, 55), 8f))
            {
                penShadow.LineJoin = LineJoin.Round; penShadow.StartCap = penShadow.EndCap = LineCap.Round;
                g.DrawLines(penShadow, shadowPts);
            }

            float pipeW = 5.5f;
            if (hyd != null)
            {
                double qh = Math.Abs(hyd.Q) * 3600.0;
                if (qh > 1e-6) pipeW = 3.0f + 5.0f * (float)Math.Min(1.0, Math.Sqrt(qh) / 60.0);
            }
            using (var penOut = new Pen(dark, pipeW + 2.5f)) using (var penBody = new Pen(pipe, pipeW)) using (var penGloss = new Pen(gloss, Math.Max(1.0f, pipeW * 0.32f)))
            {
                penOut.LineJoin = penBody.LineJoin = penGloss.LineJoin = LineJoin.Round;
                if (conn.IsRecycle && !selected) { penOut.DashStyle = DashStyle.Dash; penBody.DashStyle = DashStyle.Dash; penGloss.DashStyle = DashStyle.Dash; } // v66 (п.1, фаза 2): рецикл — пунктир
                penOut.StartCap = penOut.EndCap = LineCap.Round; penBody.StartCap = penBody.EndCap = LineCap.Round;
                g.DrawLines(penOut, path.ToArray());
                g.DrawLines(penBody, path.ToArray());
                g.DrawLines(penGloss, path.Select(p => new PointF(p.X, p.Y - 1.6f)).ToArray());
            }

            // v2.2-v5: DashOffset-анимация потока — бегущие штрихи по трассе (по знаку расхода)
            if (DisplaySettings == null || DisplaySettings.FlowAnimation)
            {
                if (hyd != null && Math.Abs(hyd.Q) > 1e-6)
                {
                    var pp = GetCachedPipePath(conn, path);
                    int dir = (hyd.Q > 0 ? 1 : -1) * (DisplaySettings != null && DisplaySettings.FlowAnimReverse ? -1 : 1); // v58.9.80 (П3): выбор направления штриховки
                    Pen flowPen = GetFlowPen(Palette.IsDark);
                    // v58.8.2: рост DashOffset сдвигает узор К НАЧАЛУ трассы (GDI+), поэтому для
                    // движения ПО потоку offset должен убывать: 18 − phase (период узора 18).
                    flowPen.DashOffset = 18f - ThemeManager.ComputeFlowPhase(_flowNowMs, 0.018f, dir, pp.TotalLen);
                    g.DrawPath(flowPen, pp.Path);
                }
            }

            using (var brush = new SolidBrush(ControlPaint.Light(pipe))) using (var pen = new Pen(dark, 1.3f))
            { foreach (var p in new[] { a, b }) { g.FillEllipse(brush, p.X - 5.5f, p.Y - 5.5f, 11, 11); g.DrawEllipse(pen, p.X - 5.5f, p.Y - 5.5f, 11, 11); } }

            PointF mid = GetPipeMidpoint(conn);
            PointF midLabel = new PointF(mid.X, mid.Y - 20f);

            if (conn.HasFittings) DrawFittingIcon(g, mid, conn, selected);
            if (conn.IsCheckValve) DrawCheckValveSymbol(g, PointAlongPath(path, 0.25f), selected, conn.CheckValveReversed);
            if (hyd != null && Math.Abs(hyd.Q * 3600.0) > 1e-6)
            {
                var pa = hyd.Q > 0 ? a : b;
                var pb = hyd.Q > 0 ? b : a;
                DrawFlowArrow(g, PointAlongPath(path, 0.5f), pb.X - pa.X, pb.Y - pa.Y);
            }

            DrawBendPoints(g, conn, path, selected);

            string text = BuildPipeLabel(conn, hyd);
            if (!string.IsNullOrEmpty(text))
            {
                if (drawLabelsDirect)
                {
                    var f = ThemeManager.Font("Segoe UI", 8.5f, FontStyle.Bold);
                    using (var sf = new StringFormat { Alignment = StringAlignment.Center })
                    {
                        SizeF sz = g.MeasureString(text, f);
                        var plate = new RectangleF(midLabel.X - sz.Width / 2 - 5, midLabel.Y - 3, sz.Width + 10, sz.Height - 1);
                        using (var bgPath = RoundedPath(plate, 5f))
                        using (var bg = new SolidBrush(selected ? Palette.LabelPlateSel : Palette.LabelPlate))
                            g.FillPath(bg, bgPath);
                        using (var fg = new SolidBrush(selected ? Palette.LabelFgSel : Palette.LabelFg))
                            g.DrawString(text, f, fg, midLabel.X, midLabel.Y, sf);
                    }
                }
                else
                {
                    var f = ThemeManager.Font("Segoe UI", 8.5f, FontStyle.Bold);
                        _pipeLabels.Add(new PendingPipeLabel { Mid = midLabel, Size = g.MeasureString(text, f), Text = text, Selected = selected });
                }
            }
        }

        /// <summary>v34: отрисовка подписей связей с антиколлизией — перекрывающиеся плашки
        /// разъезжаются по вертикали, не перекрывая друг друга.</summary>
        private void DrawPipeLabelsCollide(Graphics g)
        {
            if (_pipeLabels.Count == 0) return;
            var placed = new List<RectangleF>();
            var items = _pipeLabels.OrderBy(l => l.Mid.Y).ThenBy(l => l.Mid.X).ToList();
            var f = ThemeManager.Font("Segoe UI", 8.5f, FontStyle.Bold);
            using (var sf = new StringFormat { Alignment = StringAlignment.Center })
            {
                foreach (var l in items)
                {
                    var plate = new RectangleF(l.Mid.X - l.Size.Width / 2 - 5, l.Mid.Y - 3, l.Size.Width + 10, Math.Max(1f, l.Size.Height - 1));
                    int guard = 0;
                    while (placed.Any(r => r.IntersectsWith(plate)) && guard++ < 12)
                        plate.Offset(0, plate.Height + 2);
                    placed.Add(plate);
                    using (var bgPath = RoundedPath(plate, 5f))
                    using (var bg = new SolidBrush(l.Selected ? Palette.LabelPlateSel : Palette.LabelPlate))
                        g.FillPath(bg, bgPath);
                    using (var fg = new SolidBrush(l.Selected ? Palette.LabelFgSel : Palette.LabelFg))
                        g.DrawString(l.Text, f, fg, plate.X + plate.Width / 2, plate.Y + 3, sf);
                }
            }
            _pipeLabels.Clear();
        }

        private void DrawBendPoints(Graphics g, SceneConnection conn, List<PointF> path, bool selected)
        {
            var fromObj = Objects.FirstOrDefault(o => o.Id == conn.FromId);
            if (fromObj == null) return;
            // v55.2 (Дима З2, реестр п.76): при активном drag — стабильный порядок (по Order)
            var sortedBends = (_dragBend != null && conn == _dragBendConn) ? conn.SortedBendPointsStable(fromObj) : conn.SortedBendPoints(fromObj);

            for (int i = 1; i < path.Count - 1 && i - 1 < sortedBends.Count; i++)
                DrawBendPointIcon(g, path[i], sortedBends[i - 1], selected, sortedBends[i - 1] == _hoverBend || sortedBends[i - 1] == _dragBend);
        }

        private void DrawBendPointIcon(Graphics g, PointF p, PipeBendPoint bp, bool selected, bool hovered)
        {
            float r = 8.0f;
            using (var sh = new SolidBrush(Color.FromArgb(60, 30, 40, 55))) g.FillEllipse(sh, p.X - r + 1.5f, p.Y - r + 2f, r * 2, r * 2);
            Color fill = selected ? Color.FromArgb(255, 246, 214) : Color.FromArgb(240, 246, 251);
            Color line = selected ? Color.FromArgb(235, 125, 0) : (hovered ? Color.FromArgb(0, 150, 136) : Color.FromArgb(120, 140, 162));

            if (bp == _dragBend) { fill = Color.FromArgb(255, 235, 180); line = Color.FromArgb(230, 100, 0); }

            using (var br = new SolidBrush(fill)) g.FillEllipse(br, p.X - r, p.Y - r, r * 2, r * 2);
            using (var pen = new Pen(line, 1.4f)) g.DrawEllipse(pen, p.X - r, p.Y - r, r * 2, r * 2);
            using (var br = new SolidBrush(Color.FromArgb(70, 85, 105))) g.FillEllipse(br, p.X - 1.8f, p.Y - 1.8f, 3.6f, 3.6f);

            string s = (selected || hovered) ? bp.Name : "";
            if (Math.Abs(bp.Elevation) > 0.005)
                s += (s.Length > 0 ? " • " : "") + (bp.Elevation > 0 ? "▲" : "▼") + Math.Abs(bp.Elevation).ToString("0.##") + " м";
            if (s.Length == 0) return;
            var f = ThemeManager.Font("Segoe UI", 7.25f, FontStyle.Regular); using (var sf = new StringFormat { Alignment = StringAlignment.Center })
            {
                SizeF sz = g.MeasureString(s, f);
                float by = p.Y + r + 2;
                using (var bg = new SolidBrush(Palette.BendPlate)) g.FillRectangle(bg, p.X - sz.Width / 2 - 2, by, sz.Width + 4, sz.Height - 1);
                using (var fg = new SolidBrush(Palette.BendFg)) g.DrawString(s, f, fg, p.X, by + 1, sf);
            }
        }

        private static System.Drawing.Drawing2D.GraphicsPath RoundedPath(RectangleF r, float radius)
        {
            var gp = new System.Drawing.Drawing2D.GraphicsPath();
            float d = Math.Min(radius * 2f, Math.Min(r.Width, r.Height));
            gp.AddArc(r.X, r.Y, d, d, 180, 90);
            gp.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            gp.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            gp.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            gp.CloseFigure();
            return gp;
        }

        private void DrawFlowArrow(Graphics g, PointF p, float dx, float dy) { float len = (float)Math.Sqrt(dx * dx + dy * dy); if (len < 0.001f) return; dx /= len; dy /= len; var tip = new PointF(p.X + dx * 7, p.Y + dy * 7); var w1 = new PointF(p.X - dx * 5 - dy * 4.5f, p.Y - dy * 5 + dx * 4.5f); var w2 = new PointF(p.X - dx * 5 + dy * 4.5f, p.Y - dy * 5 - dx * 4.5f); using (var br = new SolidBrush(Color.FromArgb(40, 55, 75))) g.FillPolygon(br, new[] { tip, w1, w2 }); }

        private void DrawFittingIcon(Graphics g, PointF p, SceneConnection conn, bool selected)
        {
            float r = 18f; 
            double avgOpen = 0.0;
            int count = 0;

            foreach (var br in conn.Branches ?? new List<ArmatureBranch>())
                if (br?.Fittings != null)
                    foreach (var f in br.Fittings) { avgOpen += f.ActualOpen; count++; }

            if (count > 0) avgOpen /= count;
            avgOpen = Math.Max(0.0, Math.Min(1.0, avgOpen));

            int level10 = (int)Math.Round(avgOpen * 10.0); // v2.2-v8: 11 ступеней для кэша спрайтов

            // v2.2-v8 (дешёвое решение владельца): спрайт-иконка из кэша — круг+значок рендерится
            // один раз по ключу (уровень открытия ×10 × selected × тип арматуры), в кадре — DrawImage.
            string kind = "butterfly";
            var firstFit = (conn.Branches ?? new List<ArmatureBranch>())
                .Where(b => b?.Fittings != null).SelectMany(b => b.Fittings).FirstOrDefault(f => f != null);
            if (firstFit != null)
            {
                switch (firstFit.Type)
                {
                    case ArmatureType.Gate: kind = "gate"; break;      // задвижка: клин + шток
                    case ArmatureType.Globe: kind = "globe"; break;    // вентиль: тарелка + шток
                    case ArmatureType.Ball: kind = "ball"; break;      // шаровой: круг с осью и рычагом
                    case ArmatureType.Needle: kind = "needle"; break;  // игла: сужающийся конус
                    default: kind = "butterfly"; break;                // затвор/смешанный: бабочка
                }
            }
            var sprite = ThemeManager.GetSprite("fit:" + level10 + ":" + selected + ":" + kind, 44, 44,
                gg => RenderFittingSprite(gg, ThemeManager.FittingStateColor(level10), selected, kind));
            g.DrawImage(sprite, p.X - 22, p.Y - 22, 44, 44);

            // Индикатор степени открытия (v26, опция): короткая шкала под значком
            if (DisplaySettings != null && DisplaySettings.FittingOpenGauge)
            {
                float gw = r * 1.2f, gh = 3.5f; float gy = p.Y + r + 2f;
                using (var bg2 = new SolidBrush(Color.FromArgb(70, 0, 0, 0))) g.FillRectangle(bg2, p.X - gw / 2, gy, gw, gh);
                using (var fg2 = new SolidBrush(Color.FromArgb(0, 150, 136))) g.FillRectangle(fg2, p.X - gw / 2, gy, Math.Max(0f, (float)avgOpen * gw), gh);
            }

            // v26 (запрос технолога, п.24): опциональная сводка возле значка — по умолчанию ВЫКЛЮЧЕНА
            // (виден только цвет-состояние). Включается: Вид → Настройка отображения → вкладка «Арматуры».
            if (DisplaySettings != null && (DisplaySettings.FittingCount || DisplaySettings.FittingOpen || DisplaySettings.BranchCount))
            {
                var bits = new List<string>();
                if (DisplaySettings.FittingCount) bits.Add(count + " арм.");
                if (DisplaySettings.FittingOpen) bits.Add("откр. " + (avgOpen * 100).ToString("0") + "%");
                if (DisplaySettings.BranchCount) bits.Add("ветвей " + (conn.Branches?.Count ?? 0));
                string info = string.Join(" · ", bits);
                var fnt = ThemeManager.Font("Segoe UI", 7f);
                {
                    var sz = g.MeasureString(info, fnt);
                    float ix = p.X, iy = p.Y + r + 9f;
                    using (var bgp = new SolidBrush(Palette.InfoPlate))
                        g.FillRectangle(bgp, ix - sz.Width / 2 - 3, iy, sz.Width + 6, sz.Height - 2);
                    using (var sbr = new SolidBrush(Palette.InfoFg))
                        g.DrawString(info, fnt, sbr, ix - sz.Width / 2, iy - 1);
                }
            }
        }

        // === v2.2-v8: рендер спрайта иконки арматуры (один раз по ключу; центр 22,22; r=18) ===
        private static void RenderFittingSprite(Graphics g, Color stateCol, bool selected, string kind)
        {
            float cx = 22f, cy = 22f; float r = 18f;
            using (var bg = new SolidBrush(selected ? Color.FromArgb(255, 235, 205) : stateCol))
                g.FillEllipse(bg, cx - r, cy - r, r * 2, r * 2);
            using (var pen = new Pen(selected ? Color.FromArgb(230, 120, 0) : Color.FromArgb(0, 150, 136), 2f))
                g.DrawEllipse(pen, cx - r, cy - r, r * 2, r * 2);
            Color ink = Color.FromArgb(40, 55, 75);
            using (var inkBrush = new SolidBrush(ink))
            {
                switch (kind)
                {
                    case "gate":
                        g.FillPolygon(inkBrush, new[] { new PointF(cx - 8, cy - 5), new PointF(cx - 8, cy + 5), new PointF(cx + 2, cy) });
                        g.FillRectangle(inkBrush, cx + 1, cy - 1, 8, 2);
                        g.FillRectangle(inkBrush, cx + 1, cy - 5, 2, 10);
                        break;
                    case "globe":
                        g.FillEllipse(inkBrush, cx - 5, cy - 5, 10, 10);
                        g.FillRectangle(inkBrush, cx - 1, cy - 8, 2, 4);
                        g.FillRectangle(inkBrush, cx - 5, cy - 9, 10, 2);
                        break;
                    case "ball":
                        g.FillEllipse(inkBrush, cx - 5, cy - 5, 10, 10);
                        g.FillRectangle(inkBrush, cx - 7, cy - 1, 14, 2);
                        g.FillPolygon(inkBrush, new[] { new PointF(cx, cy), new PointF(cx + 6, cy - 7), new PointF(cx + 8, cy - 4) });
                        break;
                    case "needle":
                        g.FillPolygon(inkBrush, new[] { new PointF(cx - 8, cy - 6), new PointF(cx - 8, cy + 6), new PointF(cx + 6, cy) });
                        g.FillRectangle(inkBrush, cx - 1, cy - 8, 2, 16);
                        break;
                    default:
                        g.FillPolygon(inkBrush, new[] { new PointF(cx - 7, cy - 6), new PointF(cx - 7, cy + 6), new PointF(cx - 1, cy) });
                        g.FillPolygon(inkBrush, new[] { new PointF(cx + 7, cy - 6), new PointF(cx + 7, cy + 6), new PointF(cx + 1, cy) });
                        break;
                }
            }
        }

        // === v2.2-v8: рендер спрайта обратного клапана (центр 12,12; r=9) =================
        private static void RenderCheckValveSprite(Graphics g, bool selected, bool reversed)
        {
            float cx = 12f, cy = 12f; float r = 9f;
            using (var bg = new SolidBrush(selected ? Color.FromArgb(255, 235, 205) : Color.White)) g.FillEllipse(bg, cx - r, cy - r, r * 2, r * 2);
            Color border = selected ? Color.FromArgb(230, 120, 0) : Color.FromArgb(180, 60, 50);
            using (var pen = new Pen(border, 1.6f)) g.DrawEllipse(pen, cx - r, cy - r, r * 2, r * 2);
            using (var br = new SolidBrush(border))
            {
                if (!reversed)
                {
                    g.FillPolygon(br, new[] { new PointF(cx - 4, cy - 4), new PointF(cx - 4, cy + 4), new PointF(cx, cy) });
                    g.FillPolygon(br, new[] { new PointF(cx + 4, cy - 4), new PointF(cx + 4, cy + 4), new PointF(cx, cy) });
                }
                else
                {
                    g.FillPolygon(br, new[] { new PointF(cx + 4, cy - 4), new PointF(cx + 4, cy + 4), new PointF(cx, cy) });
                    g.FillPolygon(br, new[] { new PointF(cx - 4, cy - 4), new PointF(cx - 4, cy + 4), new PointF(cx, cy) });
                }
            }
            using (var pen = new Pen(border, 1.8f)) g.DrawLine(pen, cx, cy - 4, cx, cy + 4);
        }

        // === v48 (оформление п.4): связи с отвязанными (замороженными) концами =========
        // Рисуются ранним проходом (под объектами): от живого конца к замороженной точке,
        // оранжевый крестик — индикатор «отвязано, конец можно перетащить на новый объект».
        private void DrawDanglingConnections(Graphics g)
        {
            var byId48 = Objects.GroupBy(o => o.Id).ToDictionary(k => k.Key, k => k.First());
            foreach (var c in Connections)
            {
                bool fromAlive = byId48.ContainsKey(c.FromId);
                bool toAlive = byId48.ContainsKey(c.ToId);
                if (fromAlive == toAlive) continue;              // оба живы или оба отвязаны — не рисуем
                var alive = fromAlive ? byId48[c.FromId] : byId48[c.ToId];
                var aliveNz = fromAlive
                    ? (alive.Nozzles.FirstOrDefault(n => n.Id == c.FromNozzleId) ?? alive.FindNozzleByName(c.FromPort))
                    : (alive.Nozzles.FirstOrDefault(n => n.Id == c.ToNozzleId) ?? alive.FindNozzleByName(c.ToPort));
                float fx = fromAlive ? 0f : c.FrozenFromX;
                float fy = fromAlive ? 0f : c.FrozenFromY;
                float tx = toAlive ? 0f : c.FrozenToX;
                float ty = toAlive ? 0f : c.FrozenToY;
                if (fx == 0 && fy == 0 && tx == 0 && ty == 0) continue;   // заморозка не задана — не рисуем
                var alivePt = aliveNz != null
                    ? Project(aliveNz.GetWorldPosition(alive).Item1, aliveNz.GetWorldPosition(alive).Item2, aliveNz.GetWorldPosition(alive).Item3)
                    : Project(alive.X, alive.Y, alive.Elevation);
                var freePt = fromAlive ? Project(tx, ty, 0) : Project(fx, fy, 0);
                using (var pen = new Pen(Color.FromArgb(160, 170, 180, 195), 3f) { DashStyle = DashStyle.Dash, StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawLine(pen, alivePt, freePt);
                using (var pen = new Pen(Color.FromArgb(220, 255, 140, 0), 1.6f))
                {
                    g.DrawLine(pen, freePt.X - 5, freePt.Y - 5, freePt.X + 5, freePt.Y + 5);
                    g.DrawLine(pen, freePt.X - 5, freePt.Y + 5, freePt.X + 5, freePt.Y - 5);
                }
            }
        }

        // === v48 (оформление п.4): хвостик датчика, «посаженного» на трубопровод =========
        private void DrawSensorTether(Graphics g)
        {
            foreach (var o in Objects.Where(x => x != null && x.Kind == ObjectKind.Sensor && x.SensorOnPipe))
            {
                var c48 = Connections.FirstOrDefault(cc => cc != null && cc.Id == o.SensorPipeConnId);
                if (c48 == null) continue;
                var fo48 = Objects.FirstOrDefault(z => z != null && z.Id == c48.FromId);
                var to48 = Objects.FirstOrDefault(z => z != null && z.Id == c48.ToId);
                if (fo48 == null || to48 == null) continue;
                var pts48 = ConnectionPathPoints(fo48, to48, c48);
                if (pts48.Count < 2) continue;
                var sPt48 = Project(o.X, o.Y, o.Elevation);
                if (!PipeFractionAt(c48, o, out double frac48)) continue;
                var at48 = PointOnPolyline(pts48, frac48);
                using (var pen = new Pen(Color.FromArgb(200, 255, 215, 0), 1.4f) { DashStyle = DashStyle.Dash })
                    g.DrawLine(pen, sPt48, at48);
                using (var pen = new Pen(Color.FromArgb(230, 255, 215, 0), 2.2f))
                    g.DrawEllipse(pen, at48.X - 4, at48.Y - 4, 8, 8);
            }
        }

        private static PointF PointOnPolyline(List<PointF> pts, double frac)
        {
            double total = 0;
            for (int i = 1; i < pts.Count; i++)
                total += Math.Sqrt((pts[i].X - pts[i - 1].X) * (pts[i].X - pts[i - 1].X) + (pts[i].Y - pts[i - 1].Y) * (pts[i].Y - pts[i - 1].Y));
            double target = Math.Max(0.0, Math.Min(1.0, frac)) * total;
            double acc = 0;
            for (int i = 1; i < pts.Count; i++)
            {
                double d = Math.Sqrt((pts[i].X - pts[i - 1].X) * (pts[i].X - pts[i - 1].X) + (pts[i].Y - pts[i - 1].Y) * (pts[i].Y - pts[i - 1].Y));
                if (acc + d >= target && d > 1e-9)
                {
                    double f = (target - acc) / d;
                    return new PointF(pts[i - 1].X + (pts[i].X - pts[i - 1].X) * (float)f, pts[i - 1].Y + (pts[i].Y - pts[i - 1].Y) * (float)f);
                }
                acc += d;
            }
            return pts[pts.Count - 1];
        }

        // w35: защитный журнал рендера с троттлингом 1/с (источник NaN/Inf-аномалии)
        private long _lastGuardLogMs = -100000;
        private void LogRenderGuard(string msg)
        {
            long now = Environment.TickCount64;
            if (now - _lastGuardLogMs < 1000) return;
            _lastGuardLogMs = now;
            Logger.Write("ЗАЩИТА РЕНДЕРА: " + msg);
        }

        private void DrawSelection(Graphics g, SceneObject o, Color? color = null)
        {
            if (DiagNoSelection) return; // w36-D: DIAG — рамка выделения не рисуется
            Color c = color ?? Color.Orange; PointF baseC = Project(o.X, o.Y, o.Elevation);
            float objRadiusWorld = (float)Math.Max(o.VesselDiameter / 2, o.DrawRadius);
            float rx = objRadiusWorld * _scale * 1.15f, ry = objRadiusWorld * _scale * SinPitch * 1.15f;
            // w35: защита рендера: NaN/Inf в координатах/радиусе давали DrawEllipse →
            // OutOfMemoryException КАЖДЫЙ кадр (рендер-шторм: «висит», «улетела»). Аномальная
            // рамка не рисуется, источник пишется в log (троттлинг 1/с).
            if (!float.IsFinite(baseC.X) || !float.IsFinite(baseC.Y) || !float.IsFinite(rx) || !float.IsFinite(ry) || rx > 100000f || ry > 100000f)
            {
                LogRenderGuard($"DrawSelection: аномальные величины объекта «{o.Name}»: baseC=({baseC.X:0.##}, {baseC.Y:0.##}), rx={rx:0.##}, ry={ry:0.##}");
                return;
            }
            // w37: GDI+ DrawEllipse кидает OutOfMemoryException и на микроскопических дробных размерах
            // (масштаб → 0 в баге w36-D): рамку меньше полпикселя не рисуем
            if (rx < 0.5f || ry < 0.5f) return;
            using (var pen = new Pen(c, 2f) { DashStyle = DashStyle.Dash }) g.DrawEllipse(pen, baseC.X - rx, baseC.Y - ry, rx * 2, ry * 2);

            // v2.3-w3: пульсирующее свечение (3 слоя) — когда glow включён
            if (DisplaySettings == null || DisplaySettings.GlowSelection)
            {
                long tMs = Environment.TickCount64 % 1000000;
                double glow = ThemeManager.GlowAlpha(ThemeManager.GlowPhase(tMs));
                Color cg = Palette.IsDark ? Color.FromArgb(86, 156, 255) : Color.FromArgb(230, 120, 0);
                float rx0 = rx + 5f, ry0 = ry + 5f;
                int a1 = (int)(255 * glow * 0.55), a2 = (int)(255 * glow * 0.32), a3 = (int)(255 * glow * 0.18);
                using (var p1 = new Pen(Color.FromArgb(a1, cg), 2.5f)) g.DrawEllipse(p1, baseC.X - rx0, baseC.Y - ry0, rx0 * 2, ry0 * 2);
                using (var p2 = new Pen(Color.FromArgb(a2, cg), 4f)) g.DrawEllipse(p2, baseC.X - rx0 - 4, baseC.Y - ry0 - 4, (rx0 + 4) * 2, (ry0 + 4) * 2);
                using (var p3 = new Pen(Color.FromArgb(a3, cg), 6f)) g.DrawEllipse(p3, baseC.X - rx0 - 8, baseC.Y - ry0 - 8, (rx0 + 8) * 2, (ry0 + 8) * 2);
            }
        }

        // v2.2-v1: кэш фоновой кисти по сигнатуре (градиент?, W×H, цвет). При смене сигнатуры
        // старый LinearGradientBrush диспозится (кэшированный SolidBrush из ThemeManager — НЕ
        // диспозится, он общий). Ноль аллокаций в кадре при неизменном размере окна.
        private string _bgSig;
        private object _bgBrush;

        private void DrawBackground(Graphics g)
        {
            var rect = new Rectangle(0, 0, Width, Height);
            bool darkBg = Palette.IsDark; // v2.2-v3: переключаемая тёмная палитра (сигнатура кисти включает тему)
            string sig = (GradientBackground ? "g" : "s") + ":" + (darkBg ? "d" : "l") + ":" + Width.ToString(System.Globalization.CultureInfo.InvariantCulture)
                       + ":" + Height.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + BackgroundColor.ToArgb().ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (_bgBrush == null || _bgSig != sig)
            {
                if (_bgBrush is LinearGradientBrush oldLg) oldLg.Dispose();
                _bgSig = sig;
                _bgBrush = darkBg
                    ? (GradientBackground
                        ? (object)new LinearGradientBrush(rect, Palette.CanvasBgTop, Palette.CanvasBgBottom, LinearGradientMode.Vertical)
                        : (object)ThemeManager.Brush(Palette.CanvasBgSolid))
                    : (GradientBackground
                        ? (object)new LinearGradientBrush(rect, Color.FromArgb(246, 250, 253), BackgroundColor, LinearGradientMode.Vertical)
                        : (object)ThemeManager.Brush(BackgroundColor));
            }
            if (_bgBrush is LinearGradientBrush lg) g.FillRectangle(lg, rect);
            else g.FillRectangle((SolidBrush)_bgBrush, rect);
        }

        // === v2.2-v1 (решение владельца 19:0x 16.11): сетка — кэш GraphicsPath по сигнатуре камеры ===
        // Раньше: каждый кадр ~2·(2·baseHalf+1) линий, каждая через Project() (тригонометрия yaw)
        // + 2 new Pen. Теперь: пути (minor/major) перестраиваются ТОЛЬКО при смене сигнатуры
        // (scale/pan/yaw/размер контрола), рисуются двумя DrawPath; SmoothingMode = None на время
        // сетки (антипаттерн 3.4). Оси и линейка масштаба — прежние (не горячая зона), перья/шрифт
        // — из ThemeManager (кэш). CachedGrid и ThemeManager — в ThemeManager.cs.
        private CachedGrid _gridCache;

        // === v2.2-v5 (решение владельца PSR V.2): DashOffset-анимация потока ================
        // Единая фаза по сети: offset = (t·speed + длина трассы)·dir (dir — знак расхода).
        // Время — единый AnimationClock (Environment.TickCount64, маска 1e6 мс). Путь трассы
        // — ЕДИНЫЙ GraphicsPath на связь (кэш по сигнатуре: id + точки с шагом 0.5px) —
        // рисуется ОДНИМ DrawPath. Перо потока — синглтон на тему (НЕ из ThemeManager-кэша:
        // DashOffset мутится перед каждой связью, менять кэшированный объект нельзя).
        private struct CachedPipePath { public System.Drawing.Drawing2D.GraphicsPath Path; public float TotalLen; }
        private readonly Dictionary<string, CachedPipePath> _pipePathCache = new Dictionary<string, CachedPipePath>();
        private const int PipePathCacheLimit = 512;
        private Pen _flowPen;
        private bool _flowPenDark;
        private double _flowNowMs;

        // === v2.2-v6: анимированные уровни + спарклайны + теплокарта ====================
        // Уровни: экспоненциальное сглаживание LiquidLevel/WaterLevel (τ=350 мс) — ёмкость
        // «дышит» при изменениях вместо скачков. Спарклайн: при наведении на датчик —
        // последние 60 точек SensorHistory (данные уже есть в сцене). Теплокарта: bitmap
        // в МИРОВЫХ координатах по T узлов гидравлики — кэш ПО ДАННЫМ (не камере), на экран
        // растягивается DrawImage по трём точкам (проекция при z=0 аффинна).
        private readonly Dictionary<int, double> _levelSmooth = new Dictionary<int, double>();
        private float _dtMs = 16f;
        private long _lastFrameMs;
        private Bitmap _thermalBitmap;
        private string _thermalSig;

        /// <summary>Сглаженный уровень: slot 0 = WaterLevel, slot 1 = LiquidLevel.</summary>
        private double SmoothLevel(int objId, int slot, double target)
        {
            int key = objId * 2 + (slot & 1);
            double cur;
            if (!_levelSmooth.TryGetValue(key, out cur)) { _levelSmooth[key] = target; return target; }
            double nv = ThemeManager.LevelLerp(cur, target, _dtMs, 350.0);
            if (_levelSmooth.Count > 1024) _levelSmooth.Clear();
            _levelSmooth[key] = nv;
            return nv;
        }

        /// <summary>Спарклайн датчика при наведении — плашка + полилиния последних точек.</summary>
        private void DrawSensorSparkline(Graphics g, PointF c, float rc, List<double> hist)
        {
            float w = Math.Max(64f, rc * 3.2f), h = Math.Max(26f, rc * 1.1f);
            float x0 = c.X - w / 2, y0 = c.Y - rc - h - 10;
            var pts = ThemeManager.SparklinePoints(hist, 60, w, h);
            if (pts.Length < 2) return;
            var r = new RectangleF(x0 - 3, y0 - 3, w + 6, h + 6);
            using (var plate = RoundedPath(r, 4f))
            using (var bgBrush = new SolidBrush(Palette.IsDark ? Color.FromArgb(200, 24, 26, 32) : Color.FromArgb(200, 255, 255, 255)))
                g.FillPath(bgBrush, plate);
            var pen = ThemeManager.Pen(ThemeManager.GetPalette(Palette.IsDark).FlowColor, 1.6f); // w28: кэш — без using
            g.TranslateTransform(x0, y0);
            g.DrawLines(pen, pts);
            g.ResetTransform();
        }

        /// <summary>Теплокарта температур: пятна по T узлов гидравлики, bitmap в мировом bbox,
        /// кэш по СИГНАТУРЕ ДАННЫХ (T округлённые до 0.5° + bbox); на экран — DrawImage по
        /// трём точкам (мир→экран аффинен при z=0). Рисуется ПОД объектами.</summary>
        private void DrawHeatMap(Graphics g)
        {
            if (DisplaySettings == null || !DisplaySettings.HeatMap) return;
            var hyd = HydraulicResult;
            if (hyd == null || hyd.Nodes == null) return;
            var pts = new List<KeyValuePair<PointF, double>>();
            foreach (var node in hyd.Nodes)
            {
                if (double.IsNaN(node.Temperature) || node.Temperature < -50 || node.Temperature > 2000) continue;
                SceneObject o = null;
                foreach (var ob in Objects) if (ob.Id == node.ObjId) { o = ob; break; }
                if (o == null) continue;
                pts.Add(new KeyValuePair<PointF, double>(new PointF(o.X, o.Y), node.Temperature));
            }
            if (pts.Count < 2) return;
            double tMin = double.MaxValue, tMax = double.MinValue;
            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            var sigB = new System.Text.StringBuilder();
            foreach (var p in pts)
            {
                tMin = Math.Min(tMin, p.Value); tMax = Math.Max(tMax, p.Value);
                minX = Math.Min(minX, p.Key.X); maxX = Math.Max(maxX, p.Key.X);
                minY = Math.Min(minY, p.Key.Y); maxY = Math.Max(maxY, p.Key.Y);
                sigB.Append(p.Key.X.ToString("0")).Append(',').Append(p.Key.Y.ToString("0")).Append(':').Append((p.Value * 2).ToString("0")).Append(';');
            }
            minX -= 8; minY -= 8; maxX += 8; maxY += 8;
            string sig = sigB.ToString() + '|' + tMin.ToString("0.#") + '|' + tMax.ToString("0.#");
            if (_thermalBitmap == null || _thermalSig != sig)
            {
                _thermalSig = sig;
                if (_thermalBitmap != null) { _thermalBitmap.Dispose(); _thermalBitmap = null; }
                const int TW = 128, TH = 128;
                var bmp = new Bitmap(TW, TH);
                double span = Math.Max(0.1, tMax - tMin);
                using (var bgg = Graphics.FromImage(bmp))
                {
                    bgg.Clear(Color.Transparent);
                    foreach (var p in pts)
                    {
                        float bx = (p.Key.X - minX) / (maxX - minX) * (TW - 1);
                        float by = (p.Key.Y - minY) / (maxY - minY) * (TH - 1);
                        Color col = ThemeManager.HeatColor((p.Value - tMin) / span);
                        using (var core = new SolidBrush(Color.FromArgb(52, col)))
                        using (var halo = new SolidBrush(Color.FromArgb(22, col)))
                        {
                            bgg.FillEllipse(halo, bx - 18, by - 18, 36, 36);
                            bgg.FillEllipse(core, bx - 9, by - 9, 18, 18);
                        }
                    }
                }
                _thermalBitmap = bmp;
            }
            var p0 = Project(minX, minY, 0);
            var pX = Project(maxX, minY, 0);
            var pY = Project(minX, maxY, 0);
            var prevInterp = g.InterpolationMode;
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.Bilinear;
            g.DrawImage(_thermalBitmap, new[] { p0, pX, pY });
            g.InterpolationMode = prevInterp;
        }
        private Pen GetFlowPen(bool dark)
        {
            if (_flowPen == null || _flowPenDark != dark)
            {
                if (_flowPen != null) _flowPen.Dispose();
                _flowPen = new Pen(ThemeManager.GetPalette(dark).FlowColor, 2f)
                {
                    DashStyle = DashStyle.Dash,
                    DashPattern = new float[] { 5f, 4f },
                    StartCap = LineCap.Round,
                    EndCap = LineCap.Round,
                    LineJoin = LineJoin.Round
                };
                _flowPenDark = dark;
            }
            return _flowPen;
        }

        private CachedPipePath GetCachedPipePath(SceneConnection conn, List<PointF> pts)
        {
            var sb = new System.Text.StringBuilder(conn.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
            sb.Append(':');
            for (int i = 0; i < pts.Count; i++)
            {
                sb.Append(((int)(pts[i].X * 2)).ToString(System.Globalization.CultureInfo.InvariantCulture));
                sb.Append('.');
                sb.Append(((int)(pts[i].Y * 2)).ToString(System.Globalization.CultureInfo.InvariantCulture));
                sb.Append(';');
            }
            string key = sb.ToString();
            CachedPipePath found;
            if (_pipePathCache.TryGetValue(key, out found)) return found;
            if (_pipePathCache.Count >= PipePathCacheLimit)
            {
                foreach (var v in _pipePathCache.Values) if (v.Path != null) v.Path.Dispose();
                _pipePathCache.Clear();
            }
            var gp = new System.Drawing.Drawing2D.GraphicsPath();
            gp.AddLines(pts.ToArray());
            float len = 0;
            for (int i = 1; i < pts.Count; i++)
            {
                float dx = pts[i].X - pts[i - 1].X, dy = pts[i].Y - pts[i - 1].Y;
                len += (float)Math.Sqrt(dx * dx + dy * dy);
            }
            var c = new CachedPipePath { Path = gp, TotalLen = len };
            _pipePathCache[key] = c;
            return c;
        }

        private void DrawGrid(Graphics g)
        {
            if (DisplaySettings != null && !DisplaySettings.ShowGrid) return; // v26: настройка отображения канвы
            string sig = CachedGrid.MakeSignature(_scale, _pan, _yaw, Width, Height);
            if (_gridCache == null || _gridCache.Signature != sig)
            {
                if (_gridCache != null)
                {
                    if (_gridCache.PathMinor != null) _gridCache.PathMinor.Dispose();
                    if (_gridCache.PathMajor != null) _gridCache.PathMajor.Dispose();
                }
                var built = BuildGridPaths();
                _gridCache = new CachedGrid { Signature = sig, PathMinor = built.Item1, PathMajor = built.Item2 };
            }
            var prevMode22 = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.None; // v2.2-v1: сетка — без AA
            Pen minor = ThemeManager.Pen(Palette.GridMinor, 1f); // w28: перо ИЗ КЭША — using диспозировал его после первого кадра (корень «Parameter is not valid»)
            Pen major = ThemeManager.Pen(Palette.GridMajor, 1f); // w28: кэш ThemeManager живёт на всё приложение — не диспозировать
            g.DrawPath(minor, _gridCache.PathMinor);
            g.DrawPath(major, _gridCache.PathMajor);
            g.SmoothingMode = prevMode22;
            if (DisplaySettings != null && !DisplaySettings.ShowAxes) return; // v26: настройка отображения канвы
            Pen ax = ThemeManager.Pen(Palette.AxisX, 1.5f); // w28: кэш — без using
            Pen ay = ThemeManager.Pen(Palette.AxisY, 1.5f);
            g.DrawLine(ax, Project(0, 0, 0), Project(3 * Cell, 0, 0)); g.DrawLine(ay, Project(0, 0, 0), Project(0, 3 * Cell, 0));
            // v55.6 (реестр п.43): линейка масштаба в топ-виде — кратная подпись к сетке
            if (_topView)
            {
                float barMeters43 = 10f, barPx43 = barMeters43 * _scale;
                var p043 = new PointF(18f, 20f);
                var pen43 = ThemeManager.Pen(Palette.ScaleBar, 2f); // w28: кэш — без using
                g.DrawLine(pen43, p043.X, p043.Y, p043.X + barPx43, p043.Y);
                g.DrawLine(pen43, p043.X, p043.Y - 4, p043.X, p043.Y + 4);
                g.DrawLine(pen43, p043.X + barPx43, p043.Y - 4, p043.X + barPx43, p043.Y + 4);
                var f43 = ThemeManager.Font("Segoe UI", 8.5f, FontStyle.Regular);
                g.DrawString($"план XY · {barMeters43:0} м", f43, ThemeManager.Brush(Palette.ScaleBarText), p043.X + barPx43 + 6, p043.Y - 8);
            }
        }

        // v2.2-v1: построение путей сетки (minor/major) — вызывается ТОЛЬКО при смене сигнатуры
        private Tuple<System.Drawing.Drawing2D.GraphicsPath, System.Drawing.Drawing2D.GraphicsPath> BuildGridPaths()
        {
            int baseHalf = (int)(Math.Max(Width, Height) / (_scale * Cell)) / 2 + 8, bigHalf = baseHalf * (_topView ? 10 : 3); // w31: в 3D дальность ограничена — ряды у горизонта не сходятся в «ткань»
            float cellPx30 = _scale * Cell; // w30: плотность сетки — «сплошная ткань» при мелкой клетке убрана
            bool skipMinor30 = true; // w32: минор отключён в ОБОИХ видах — единая частота клеток (major каждые 5 м): «на виде сверху частота как в 3D» (запрос владельца 01:05)
            int majorStep30 = cellPx30 < 2f ? 25 : 5; // major прореживаем при очень мелкой клетке
            var minor = new System.Drawing.Drawing2D.GraphicsPath();
            var major = new System.Drawing.Drawing2D.GraphicsPath();
            void AddLine(System.Drawing.Drawing2D.GraphicsPath p, PointF a, PointF b) { p.StartFigure(); p.AddLine(a.X, a.Y, b.X, b.Y); }
            for (int i = -baseHalf; i <= baseHalf; i++)
            {
                var p = (i % majorStep30 == 0) ? major : (skipMinor30 ? null : minor);
                if (p == null) continue;
                AddLine(p, Project(i * Cell, -bigHalf * Cell, 0), Project(i * Cell, bigHalf * Cell, 0));
                AddLine(p, Project(-bigHalf * Cell, i * Cell, 0), Project(bigHalf * Cell, i * Cell, 0));
            }
            for (int i = -bigHalf; i <= bigHalf; i += majorStep30)
            {
                if (Math.Abs(i) <= baseHalf) continue;
                AddLine(major, Project(i * Cell, -bigHalf * Cell, 0), Project(i * Cell, bigHalf * Cell, 0));
                AddLine(major, Project(-bigHalf * Cell, i * Cell, 0), Project(bigHalf * Cell, i * Cell, 0));
            }
            return Tuple.Create(minor, major);
        }

        public Bitmap RenderToBitmap()
        {
            int w = Math.Max(1, Width), h = Math.Max(1, Height); var bmp = new Bitmap(w, h); float oldScale = _scale; var oldPan = _pan; double oldYaw = _yaw;
            try
            {
                _yaw = Math.PI / 6;
                if (Objects.Count > 0) { float minX = Objects.Min(o => o.X), maxX = Objects.Max(o => o.X); float minY = Objects.Min(o => o.Y), maxY = Objects.Max(o => o.Y); float cx = (minX + maxX) / 2f, cy = (minY + maxY) / 2f; float spanX = Math.Max(6f, maxX - minX + 8f), spanY = Math.Max(6f, maxY - minY + 8f); _scale = Math.Max(12f, Math.Min(120f, Math.Min(w / spanX, h / spanY))); _pan = PointF.Empty; var pc = Project(cx, cy, 0); _pan = new PointF(w / 2f - pc.X, h * 0.5f - pc.Y); }
                else { _scale = 42f; _pan = PointF.Empty; }
                using (var g = Graphics.FromImage(bmp)) { g.SmoothingMode = SmoothingMode.AntiAlias; DrawBackground(g); DrawGrid(g); DrawConnectionsAndObjects(g, Objects.OrderBy(DepthOf).ToList()); DrawNozzleCubes(g); }
            }
            finally { _scale = oldScale; _pan = oldPan; _yaw = oldYaw; Invalidate(); }
            return bmp;
        }
    }
}



