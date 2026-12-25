

﻿
// ============================================================================
// BUDcad 2.2 — CanvasControl.cs
// 3D-канва редактора: проекция и hit-testing, панинг/зум/вращение, выбор и перетаскивание
// объектов и отводов, контекстные меню, undo-состояния.
// v22: пан не перехватывает клики возле отводов (O7), быстрый выход в ConnectionAt.
// ============================================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace TechScheme
{
    public partial class CanvasControl : Control
    {
        public List<SceneObject> Objects { get; } = new List<SceneObject>();
        public List<SceneConnection> Connections { get; } = new List<SceneConnection>();
        public DisplaySettings DisplaySettings { get; set; } = new DisplaySettings();

        public Color BackgroundColor { get; set; } = Color.FromArgb(214, 232, 194);
        // v2.2-v3: палитра канвы — переключаемая тёмная тема (DisplaySettings.ThemeDark)
        private ThemePalette Palette => ThemeManager.GetPalette(DisplaySettings != null && DisplaySettings.ThemeDark);
        public bool GradientBackground { get; set; } = true;

        public enum Mode { Select, Link }
        public Mode CurrentMode { get; set; } = Mode.Select;
        public SceneObject LinkSource { get; private set; }
        private int _linkSourceNozzleId = 0;
        public SceneConnection SelectedConnection { get; set; }

        public event EventHandler SceneChanged;
        public event EventHandler<SceneObject> SelectionChanged;
        public event EventHandler<SceneConnection> ConnectionSelected;
        public event EventHandler<SceneConnection> LinkCreated;
        public event EventHandler PropertiesRequested;
        public event EventHandler ConnectionPropertiesRequested;
        public event EventHandler DeleteRequested;
        public event EventHandler CtrlLinkModeChanged;
        private bool _ctrlLinkActive;
        public bool LinkActive { get { return CurrentMode == Mode.Link || _ctrlLinkActive; } }

        internal const float Cell = 1.0f;
        internal float _scale = 42f;
        internal const double IsoPitch = Math.PI / 6;
        internal double _yaw = Math.PI / 6;
        internal const float PanLimit = 6000f;
        internal PointF _pan = new PointF(0, 0);

        private bool _dragging, _panning, _panPending, _panMoved, _rotating, _dragMoved, _dragBendMoved;
        private bool _dragUndoPushed, _dragBendUndoPushed;
        private float _dragStartX, _dragStartY, _dragBendStartX, _dragBendStartY;
        public bool EditingLocked { get; set; } = false;
        // v24: разрешённые взаимодействия при заблокированном редактировании. Ставится MainForm
        // на время СИМУЛЯЦИИ (не гидравлического расчёта): перетаскивание объектов, правка
        // степени открытия арматуры (ПКМ по трубе), P/T/состав в крайних точках. Всё остальное — под замком.
        public bool AllowSimInteraction { get; set; } = false;
        private SceneObject _dragObject, _hover;
   // === v2.2-v7: плавный зум (экспоненциальная интерполяция, τ≈80 мс) + рендер-таймер ===
   private float _targetScale;
   private PointF _zoomAnchor;
   private PointF _zoomWorld;
   private bool _zoomAnimating;
   private long _lastZoomMs;
   private System.Windows.Forms.Timer _zoomTimer;
        // v48 (оформление п.4): драг «отвязанного» конца связи (посадка на новый объект)
        private (SceneConnection conn, bool isFrom)? _dragFreezeEnd = null;
        private bool _dragFreezeMoved = false;
        private bool _dragFreezeUndoPushed = false;
        public readonly HashSet<SceneObject> SelectedObjects = new HashSet<SceneObject>();
        private PointF _lastMouse;
        private Tuple<SceneObject, Nozzle> _hoverNozzle;

        private PipeBendPoint _hoverBend;
        // v56.2 (реестр пп.27–31 хвост): подсказки при наведении — hit-test в OnMouseMove
        // (объект — расширенная выноска BuildObjectLabel; связь — Ø/L/Q/режим из последнего расчёта)
        private ToolTip _hoverTip;
        private object _hoverTipTarget;
        private Point _hoverTipLast;
        private PipeBendPoint _dragBend;
        private SceneConnection _dragBendConn;

        internal float _tempRotAngle = 0f;
        internal float _tempRotCenterX = 0f;
        internal float _tempRotCenterY = 0f;

        // Буфер обмена
        private List<SceneObject> _clipboardObjects = new List<SceneObject>();
        private List<SceneConnection> _clipboardConnections = new List<SceneConnection>();

        // === Стек для Undo ===
        private class SceneState
        {
            public List<SceneObject> Objects;
            public List<SceneConnection> Connections;
        }
        private Stack<SceneState> _undoStack = new Stack<SceneState>();
        // R57-9 (ТЗ-Блок 2): рамка прямоугольного выделения (Shift+драг) — экранные координаты
        private Point? _rubberStart57;
        private Point _rubberNow57;
        private Stack<SceneState> _redoStack = new Stack<SceneState>(); // v26: парный стек для Redo (запрос технолога ТС-08)
        private const int MaxUndoSteps = 50;

        public CanvasControl()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.Selectable, true);
            BackColor = BackgroundColor;
            AllowDrop = true;
        }

        public new float Scale => _scale;
        public PointF Pan => _pan;
        public double Yaw => _yaw;
        public double DepthOfPublic(SceneObject o) => DepthOf(o);
        public PointF ViewCenterWorld => Unproject(new PointF(Width / 2f, Height * 0.62f));
        public HydraulicResult HydraulicResult { get; set; }
        public bool LinkModeEnabled
        {
            get { return CurrentMode == Mode.Link; }
            set { CurrentMode = value ? Mode.Link : Mode.Select; if (!value) CancelLink(); }
        }

        public void RotateAround(Point anchorScreen, double deltaRad)
        {
            PointF world = Unproject(anchorScreen);
            _yaw += deltaRad;
            PointF after = Project(world.X, world.Y, 0);
            float dx = anchorScreen.X - after.X;
            float dy = anchorScreen.Y - after.Y;
            _pan.X = Math.Max(-PanLimit, Math.Min(PanLimit, _pan.X + dx));
            _pan.Y = Math.Max(-PanLimit, Math.Min(PanLimit, _pan.Y + dy));
            Logger.Write($"VIEW: RotateAround — yaw {_yaw:0.###}, пан ({_pan.X:0.#}, {_pan.Y:0.#}), масштаб {_scale:0.#}"); // w34: журнал вида (вращение правой кнопкой)
            Invalidate();
        }
        public void PanBy(float dx, float dy) { _pan.X = Math.Max(-PanLimit, Math.Min(PanLimit, _pan.X + dx)); _pan.Y = Math.Max(-PanLimit, Math.Min(PanLimit, _pan.Y + dy)); Invalidate(); }
        public void ResetView() { _pan = new PointF(0, 0); _scale = 42f; _yaw = Math.PI / 6; Logger.Write("VIEW: ResetView — масштаб 42 px/м, пан (0, 0)"); Invalidate(); } // w34: журнал вида
        
        public void RestoreViewState(float panX, float panY, double yaw, float scale)
        {
            _pan = new PointF(Math.Max(-PanLimit, Math.Min(PanLimit, panX)), Math.Max(-PanLimit, Math.Min(PanLimit, panY)));
            _yaw = yaw;
            _scale = Math.Max(10f, Math.Min(120f, scale));
            Logger.Write($"VIEW: RestoreViewState из файла — масштаб {_scale:0.#} px/м, пан ({_pan.X:0.#}, {_pan.Y:0.#}), yaw {_yaw:0.###}"); // w34: журнал вида
            Invalidate();
        }

        /// <summary>Масштабирование с фиксацией точки под курсором (v26, запрос технолога ТС-13):
        /// мировая точка под мышью остаётся под мышью, а не «уезжает» к центру.</summary>
        public void ZoomAt(Point anchorScreen, float factor)
        {
            // v2.2-v7: плавный зум — экспоненциальная интерполяция к целевому масштабу (τ≈80 мс,
            // рендер-таймер 16 мс). Якорь фиксируется В МИРЕ (Unproject на момент колеса); пан
            // доуточняется на каждом шаге анимации так, чтобы точка мира осталась под курсором.
            PointF world = Unproject(anchorScreen);
            // w35: защита: при вырожденном виде (Unproject — NaN) зум отклоняется,
            // пан не уводится на предел клампа («схема улетела и не возвращается»)
            if (!float.IsFinite(world.X) || !float.IsFinite(world.Y))
            {
                Logger.Write("VIEW: ZoomAt отклонён — вид вырожден (пан/масштаб некорректны)");
                return;
            }
            _zoomAnchor = anchorScreen;
            _zoomWorld = world;
            _targetScale = Math.Max(10f, Math.Min(120f, _scale * factor));
            Logger.Write($"VIEW: ZoomAt (колесо) {Math.Round(_scale):0.#} → {_targetScale:0.#} px/м"); // w34: журнал вида
            // w36-D: DIAG — мгновенный зум без анимации (проверка «улёта от анимации зума»)
            if (DiagNoZoomAnim)
            {
                _scale = _targetScale; _zoomAnimating = false;
                Logger.Write($"VIEW: ZoomAt мгновенно (DIAG) — масштаб {_scale:0.#} px/м");
                Invalidate(); return;
            }
            if (!_zoomAnimating)
            {
                _zoomAnimating = true;
                EnsureZoomTimer();
                _zoomTimer.Start();
            }
        }

        // === v2.2-v7: шаг анимации зума + ленивый рендер-таймер =======================
        private void EnsureZoomTimer()
        {
            if (_zoomTimer != null) return;
            _zoomTimer = new System.Windows.Forms.Timer { Interval = 16 };
            _zoomTimer.Tick += (s, e) => StepZoomAnimation();
        }

        private void StepZoomAnimation()
        {
            long now = Environment.TickCount64;
            // w36-D: DIAG-трейс тиков анимации зума (троттлинг 200 мс) — видно каждый шаг масштаба
            if (_zoomAnimating && now - _diagLastAnimLogMs > 200)
            {
                _diagLastAnimLogMs = now;
                Logger.Write($"VIEW-ANIM: шаг зума — масштаб {_scale:0.##} → цель {_targetScale:0.##} px/м");
            }
            float dt = _lastZoomMs == 0 ? 16f : (float)Math.Min(120f, now - _lastZoomMs);
            _lastZoomMs = now;
            // w37 КОРЕНЬ «сепаратор уводит масштаб» (лог w36-D 02:17:03–04): один таймер обслуживал
            // И пульс glow выделения, И анимацию зума. SelectObject запускает таймер пульса БЕЗ
            // установки _targetScale (поле инициализировано 0) → шаг тянул масштаб экспоненциально
            // к 0 («улетел над полем»: 42 → 7,21 → 0,01 → 0), а при масштабе ≈0 DrawSelection ловил
            // OutOfMemoryException КАЖДЫЙ кадр («висит»). Введено в v2.3-w3 (рендер-таймер пульса).
            // РЕШЕНИЕ: шаг масштаба/паны — ТОЛЬКО пока идёт настоящая анимация зума; тики пульса
            // glow только перерисовывают канву.
            if (_zoomAnimating)
            {
                _scale = (float)ThemeManager.LevelLerp(_scale, _targetScale, dt, 80.0);
                if (ThemeManager.ZoomFinished(_scale, _targetScale)) _scale = _targetScale;
                // якорь: точка мира остаётся под курсором (та же компенсация, что была мгновенно)
                PointF after = Project(_zoomWorld.X, _zoomWorld.Y, 0);
                // w35: защита: компенсация паны только при конечной спроецированной точке —
                // некорректный якорь больше не зажимает пану на пределе клампа
                if (float.IsFinite(after.X) && float.IsFinite(after.Y))
                {
                    _pan.X = Math.Max(-PanLimit, Math.Min(PanLimit, _pan.X + (_zoomAnchor.X - after.X)));
                    _pan.Y = Math.Max(-PanLimit, Math.Min(PanLimit, _pan.Y + (_zoomAnchor.Y - after.Y)));
                }
                if (_scale == _targetScale)
                {
                    Logger.Write($"VIEW: зум завершён — масштаб {_scale:0.#} px/м"); // w34: журнал вида
                    _zoomAnimating = false;
                    if (!NeedsAnimationFrame()) _zoomTimer.Stop(); // v2.3-w3: держим рендер для glow/появления
                }
            }
            Invalidate();
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            // v2.2-v7: остановка анимационного таймера при разрушении контрола
            if (_zoomTimer != null) _zoomTimer.Stop();
            base.OnHandleDestroyed(e);
        }

        public void ClearSelection()
        {
            SelectedObjects.Clear();
            LinkSource = null;
            _linkSourceNozzleId = 0;
            SelectedConnection = null;
            _hover = null;
            _hoverNozzle = null;
            _hoverBend = null;
            Invalidate();
            SelectionChanged?.Invoke(this, null);
        }

        public void SelectObject(SceneObject o)
        {
            SelectedObjects.Clear();
            if (o != null) SelectedObjects.Add(o);
            SelectedConnection = null;
            SelectionChanged?.Invoke(this, o);
            // v2.3-w3: рендер-таймер держит пульс glow, пока есть выделение
            // w36-D: тумблер DiagNoGlow — проверка «висит от пульса glow»: таймер не запускается
            if (!DiagNoGlow && (DisplaySettings == null || DisplaySettings.GlowSelection) && o != null)
            {
                EnsureZoomTimer();
                if (!_zoomTimer.Enabled) _zoomTimer.Start();
            }
            bool diagTimerOn = !DiagNoGlow && o != null && (DisplaySettings == null || DisplaySettings.GlowSelection);
            string diagNm = o != null ? o.Name : "—";
            Logger.Write($"SEP-TRACE [select]: выбран «{diagNm}»; вид: масштаб {_scale:0.##} px/м, пан ({_pan.X:0.##}, {_pan.Y:0.##}), таймер пульса {(diagTimerOn ? "ВКЛ" : "выкл")}");
            Invalidate();
        }

        // === v2.3-w3: анимация появления объектов (fade+scale 150 мс) + рендер для glow =====
        private readonly Dictionary<int, long> _spawnTicks = new Dictionary<int, long>();
        private readonly List<int> _spawnDone = new List<int>();

        /// <summary>Пометить объект как «только что вставлен»: анимация появления 150 мс.</summary>
        public void MarkSpawn(SceneObject o)
        {
            if (o == null) return;
            _spawnTicks[o.Id] = Environment.TickCount64;
            EnsureZoomTimer();
            _zoomTimer.Start();
        }

        /// <summary>Нужен ли анимационный кадр: зум, появления объектов или пульс glow.</summary>
        private bool NeedsAnimationFrame()
        {
            if (_zoomAnimating) return true;
            if (_spawnTicks.Count > 0) return true;
            if (!DiagNoGlow && (DisplaySettings == null || DisplaySettings.GlowSelection) && SelectedObjects.Count > 0) return true; // w36-D
            return false;
        }

        public void CancelLink() { LinkSource = null; _linkSourceNozzleId = 0; Invalidate(); }
        public void NotifySceneChanged() { SceneChanged?.Invoke(this, EventArgs.Empty); }

        /// <summary>Результат однократного испарения готов к сохранению (ревью v16 У1.1):
        /// MainForm подписывается и пишет в FlashResults[objId].</summary>
        public event Action<int, FlashResult> FlashComputed;
        public void NotifyFlashComputed(int objId, FlashResult result) { FlashComputed?.Invoke(objId, result); }

        // ==========================================
        // Копирование и Вставка
        // ==========================================
        public void CopySelected()
        {
            _clipboardObjects.Clear();
            _clipboardConnections.Clear();
            var selectedIds = new HashSet<int>();

            foreach (var o in SelectedObjects)
            {
                _clipboardObjects.Add(o.Clone());
                selectedIds.Add(o.Id);
            }

            foreach (var c in Connections)
            {
                if (selectedIds.Contains(c.FromId) && selectedIds.Contains(c.ToId))
                {
                    _clipboardConnections.Add(c.Clone());
                }
            }
        }

        public void PasteSelected()
        {
            if (_clipboardObjects.Count == 0) return;
            PushUndoState();

            var idMap = new Dictionary<int, int>();
            int maxObjId = Objects.Select(o => o.Id).DefaultIfEmpty(0).Max();
            int maxConnId = Connections.Select(c => c.Id).DefaultIfEmpty(0).Max();
            int maxNozzleId = Objects.SelectMany(o => o.Nozzles ?? new List<Nozzle>()).Select(n => n.Id).DefaultIfEmpty(0).Max(); // v49 (разбор п.22): повреждённый JSON с Nozzles=null больше не роняет вставку

            var newObjects = new List<SceneObject>();

            foreach (var src in _clipboardObjects)
            {
                var copy = src.Clone();
                copy.Id = ++maxObjId;

                // Формируем имя с (N)
                string baseName = src.Name;
                var match = Regex.Match(baseName, @"^(.*?)(\s*\(\d+\))?$");
                if (match.Success) baseName = match.Groups[1].Value;

                string newName = baseName;
                int suffix = 1;
                while (Objects.Any(o => o.Name == newName))
                {
                    newName = $"{baseName} ({suffix++})";
                }
                copy.Name = newName;
                copy.Label = newName;

                copy.X += 2.0f;
                copy.Y += 2.0f;

                // Обновляем ID штуцеров — общий код с DuplicateSelected (ревью v17 У1.3)
                // v36 (ревью 5): без «+1» — см. DuplicateSelected
                maxNozzleId = SceneObject.RenumberNozzleIds(copy, maxNozzleId);

                idMap[src.Id] = copy.Id;
                Objects.Add(copy);
                newObjects.Add(copy);
            }

            foreach (var src in _clipboardConnections)
            {
                var copy = src.Clone();
                copy.Id = ++maxConnId;
                copy.Name = SceneConnection.NextName();
                copy.FromId = idMap[src.FromId];
                copy.ToId = idMap[src.ToId];

                // Связываем штуцера по именам
                var srcFrom = _clipboardObjects.First(o => o.Id == src.FromId);
                var srcTo = _clipboardObjects.First(o => o.Id == src.ToId);
                var newFrom = newObjects.First(o => o.Id == copy.FromId);
                var newTo = newObjects.First(o => o.Id == copy.ToId);

                var oldNzF = srcFrom.FindNozzle(src.FromNozzleId);
                if (oldNzF != null)
                {
                    var newNzF = newFrom.FindNozzleByName(oldNzF.Name);
                    if (newNzF != null) copy.FromNozzleId = newNzF.Id;
                }
                var oldNzT = srcTo.FindNozzle(src.ToNozzleId);
                if (oldNzT != null)
                {
                    var newNzT = newTo.FindNozzleByName(oldNzT.Name);
                    if (newNzT != null) copy.ToNozzleId = newNzT.Id;
                }

                Connections.Add(copy);
            }

            SceneObject.SyncAllIdCounters(Objects, Connections);

            ClearSelection();
            foreach (var o in newObjects) SelectedObjects.Add(o);
            if (newObjects.Count > 0) SelectionChanged?.Invoke(this, newObjects[0]);
            Invalidate();
            SceneChanged?.Invoke(this, EventArgs.Empty);
        }

        // ==========================================
        // Undo Логика
        // ==========================================
        /// <summary>Очистить историю undo (загрузка проекта, очистка сцены) — ревью п.3.5.</summary>
        public void ClearUndoHistory() { _undoStack.Clear(); _redoStack.Clear(); }

        /// <summary>Очистить буфер обмена сцены (загрузка проекта, очистка сцены) — ревью п.3.5.</summary>
        public void ClearClipboard() { _clipboardObjects.Clear(); _clipboardConnections.Clear(); }

        public void PushUndoState()
        {
            // Только снимок для undo (ревью v13 п.3): PushUndoState вызывается и на чистое выделение —
            // инвалицидация результата здесь давала потерю расчёта на одиночный клик.
            // Инвалицидация выполняется при ФАКТИЧЕСКИХ изменениях — через SceneChanged (MainForm.InvalidateCalc).
            var state = SnapshotState();
            _undoStack.Push(state);
            // v26: новое действие обнуляет ветку Redo (стандартная семантика undo/redo)
            _redoStack.Clear();
            if (_undoStack.Count > MaxUndoSteps)
            {
                var list = _undoStack.ToList();
                list.RemoveAt(list.Count - 1);
                _undoStack = new Stack<SceneState>(list.AsEnumerable().Reverse());
            }
        }

        public void Undo()
        {
            // R57-8 (ТЗ-Блок 2): стек заморожен на время симуляции/расчёта (EditingLocked —
            // режим блокировки правки): отмена правок во время расчёта запрещена.
            if (EditingLocked) return;
            if (_undoStack.Count == 0) return;
            // v26: текущее состояние уходит в Redo перед восстановлением
            _redoStack.Push(SnapshotState());
            var state = _undoStack.Pop();
            ApplyState(state);
        }

        /// <summary>Возврат отменённого действия (v26, запрос технолога ТС-08): парный стек к Undo.
        /// Доступен из меню «Действия → Вернуть» и по Ctrl+Y.</summary>
        public void Redo()
        {
            if (EditingLocked) return; // R57-8: заморозка на время симуляции/расчёта
            if (_redoStack.Count == 0) return;
            var state = _redoStack.Pop();
            _undoStack.Push(SnapshotState());
            ApplyState(state);
        }

        private SceneState SnapshotState()
        {
            return new SceneState
            {
                // v35 (ревью 1.9): undo/redo-снимки сохраняют историю датчиков
                Objects = Objects.Select(o => o.Clone(keepSensorHistory: true)).ToList(),
                Connections = Connections.Select(c => c.Clone()).ToList()
            };
        }

        private void ApplyState(SceneState state)
        {
            Objects.Clear();
            Objects.AddRange(state.Objects);
            Connections.Clear();
            Connections.AddRange(state.Connections);

            ClearSelection();
            Invalidate();
            SceneChanged?.Invoke(this, EventArgs.Empty);
        }

        // ==========================================
        // Ввод и хит-тесты
        // ==========================================

        protected override void OnDragEnter(DragEventArgs drgevent)
        {
            if (drgevent.Data.GetDataPresent(DataFormats.StringFormat))
            {
                string kindStr = (string)drgevent.Data.GetData(DataFormats.StringFormat);
                if (Enum.TryParse(kindStr, out ObjectKind kind)) drgevent.Effect = DragDropEffects.Copy;
            }
            base.OnDragEnter(drgevent);
        }

        protected override void OnDragDrop(DragEventArgs drgevent)
        {
            if (EditingLocked) return;
            if (drgevent.Data.GetDataPresent(DataFormats.StringFormat))
            {
                string kindStr = (string)drgevent.Data.GetData(DataFormats.StringFormat);
                if (Enum.TryParse(kindStr, out ObjectKind kind))
                {
                    Point clientPoint = PointToClient(new Point(drgevent.X, drgevent.Y));
                    DiagAddObject(kind, clientPoint, "drop");
                }
            }
            base.OnDragDrop(drgevent);
        }

        // ==========================================================
        // w36-D: диагностический ход «сепаратор уводит масштаб».
        // Единый путь создания объекта (дроп и DIAG-кнопка) с ПОШАГОВЫМ журналом в log.txt:
        // вид ДО → Unproject → кламп ±2000 → стек вызова → создание → выделение → SceneChanged → вид ПОСЛЕ.
        // Тумблеры отключения подозреваемых механизмов — меню «Вид → Диагностика (DIAG)…».
        // ==========================================================
        public static bool DiagNoGlow = false;      // не запускать рендер-таймер пульса glow при выделении
        public static bool DiagNoSelection = false; // не рисовать рамку выделения (DrawSelection)
        public static bool DiagNoZoomAnim = false;  // зум колесом без плавной анимации
        public static bool DiagNoRecalc = false;    // SceneChanged не инвалидирует расчёт
        private long _diagLastAnimLogMs = 0;        // троттлинг лога тиков анимации зума

        public void DiagAddObject(ObjectKind kind, Point screenPoint, string source)
        {
            try
            {
                Logger.Write($"SEP-TRACE [{source}]: СТАРТ; экран ({screenPoint.X}, {screenPoint.Y}); вид ДО: масштаб {_scale:0.##} px/м, пан ({_pan.X:0.##}, {_pan.Y:0.##}), yaw {_yaw:0.###}, канва {Width}×{Height}, объектов {Objects.Count}");
                PushUndoState();
                PointF world = Unproject(screenPoint);
                // w35: координаты нового объекта всегда в разумном поле (±2000 м):
                // «объект на бесконечности» растягивал выделение/сцену («улетела вверх»)
                float wx35 = float.IsFinite(world.X) ? Math.Max(-2000f, Math.Min(2000f, world.X)) : 0f;
                float wy35 = float.IsFinite(world.Y) ? Math.Max(-2000f, Math.Min(2000f, world.Y)) : 0f;
                Logger.Write($"SEP-TRACE [{source}]: Unproject → ({world.X:0.##}, {world.Y:0.##}); после клампа ±2000 → ({wx35:0.##}, {wy35:0.##}){(float.IsFinite(world.X) ? "" : " [ВНИМАНИЕ: Unproject вернул НЕ конечные координаты — маркер вырожденного вида]")}");
                Logger.Write($"SEP-TRACE [{source}]: стек вызова:\n{new System.Diagnostics.StackTrace(1, true)}");
                var o = new SceneObject { Kind = kind, X = wx35, Y = wy35, SizeLevel = 2, FillColor = SceneObject.DefaultFill(kind) };
                // v38 (ревью 1): уникальность имён — общий путь с палитрой
                o.Name = SceneObject.NextUniqueName(SceneObject.NextName(kind), Objects); o.Label = o.Name;
                o.EnsureDefaultNozzles();
                Logger.Write($"SEP-TRACE [{source}]: объект создан «{o.Name}» Id={o.Id}, X={o.X:0.##}, Y={o.Y:0.##}; радиус рисования {o.DrawRadius:0.##}, D сосуда {o.VesselDiameter:0.##}");
                Objects.Add(o); SelectObject(o); SceneChanged?.Invoke(this, EventArgs.Empty); Invalidate();
                string diagTimerState = (_zoomTimer != null && _zoomTimer.Enabled) ? "ВКЛ" : "выкл";
                Logger.Write($"SEP-TRACE [{source}]: КОНЕЦ; вид ПОСЛЕ: масштаб {_scale:0.##} px/м, пан ({_pan.X:0.##}, {_pan.Y:0.##}), целевой масштаб {_targetScale:0.##}, таймер рендера {diagTimerState}");
            }
            catch (Exception exDiag)
            {
                Logger.Write($"SEP-TRACE [{source}]: ИСКЛЮЧЕНИЕ: {exDiag}");
            }
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            // Двойной клик по подписи объекта → инлайн-редактор подписи на канве (крестик справа от раздела)
            if (!EditingLocked)
            {
                var labelOwner = LabelOwnerAt(e.Location);
                if (labelOwner != null)
                {
                    SelectObject(labelOwner);
                    _labelEditObj = labelOwner; // правка разделов прямо на канве (DrawLabelEditor)
                    _labelEditHits.Clear();
                    Invalidate();
                    return;
                }
            }
            // v24: во время симуляции двойной клик разрешён только по крайней точке
            // (давление/температура/состав — разрешённые правки); остальное — под замком.
            if (EditingLocked)
            {
                if (AllowSimInteraction)
                {
                    // v27 (запрос технолога): во время симуляции свойства открываются для ЛЮБОГО объекта —
                    // просмотр вкладок «Данные»/«Расчёт» не ограничивается. Редактирование внутри окон
                    // остаётся под своим контролем (SimRestricted, EditingLocked-проверки форм).
                    var hitObj = ObjectAt(e.Location);
                    if (hitObj != null) { SelectObject(hitObj); PropertiesRequested?.Invoke(this, EventArgs.Empty); }
                }
                return;
            }
            var hit = ObjectAt(e.Location);
            if (hit != null) { SelectObject(hit); PropertiesRequested?.Invoke(this, EventArgs.Empty); return; }
            var bend = BendPointAt(e.Location, out var bendConn);
            if (bend != null && bendConn != null)
            {
                var fromObj = Objects.FirstOrDefault(o => o.Id == bendConn.FromId);
                var toObj = Objects.FirstOrDefault(o => o.Id == bendConn.ToId);

                SelectedConnection = bendConn;
                using (var f = new BendPointForm(bendConn, bend, 0, fromObj, toObj))
                {
                    if (f.ShowDialog(FindForm()) == DialogResult.OK)
                    {
                        PushUndoState();
                        if (f.DeleteRequested) bendConn.RemoveBendPoint(bend);
                        else
                        {
                            bend.X = f.ResultX;
                            bend.Y = f.ResultY;
                            bend.Elevation = f.ResultElevation;
                        }
                    }
                }
                Invalidate(); SceneChanged?.Invoke(this, EventArgs.Empty); return;
            }
            var conn = ConnectionAt(e.Location);
            if (conn != null) { SelectedConnection = conn; ConnectionSelected?.Invoke(this, conn); ConnectionPropertiesRequested?.Invoke(this, EventArgs.Empty); Invalidate(); }
        }

        /// <summary>Объект, в чью плашку подписи попал клик (хнт-тест по реестру _labelRects).
        /// При нескольких попаданиях выбирается наименьшая плашка (верхняя).</summary>
        private SceneObject LabelOwnerAt(Point p)
        {
            if (_labelRects.Count == 0) return null;
            int bestId = -1;
            float bestArea = float.MaxValue;
            foreach (var kv in _labelRects)
            {
                if (!kv.Value.Contains(p.X, p.Y)) continue;
                float area = kv.Value.Width * kv.Value.Height;
                if (area < bestArea) { bestArea = area; bestId = kv.Key; }
            }
            if (bestId < 0) return null;
            return Objects.FirstOrDefault(o => o != null && o.Id == bestId);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e); Focus();
            // Инлайн-редактор подписи: клик по красному крестику скрывает/возвращает раздел,
            // клик мимо крестиков и мимо плашки — выход из режима (до остальных хит-тестов)
            if (_labelEditObj != null && !EditingLocked)
            {
                foreach (var kv in _labelEditHits)
                {
                    if (!kv.Value.Contains(e.Location.X, e.Location.Y)) continue;
                    PushUndoState();
                    if (_labelEditObj.HiddenLabelParts == null) _labelEditObj.HiddenLabelParts = new List<string>();
                    if (_labelEditObj.HiddenLabelParts.Contains(kv.Key)) _labelEditObj.HiddenLabelParts.Remove(kv.Key);
                    else _labelEditObj.HiddenLabelParts.Add(kv.Key);
                    Invalidate();
                    NotifySceneChanged();
                    return;
                }
                RectangleF plate;
                bool insidePlate = _labelRects.TryGetValue(_labelEditObj.Id, out plate) && plate.Contains(e.Location.X, e.Location.Y);
                if (!insidePlate)
                {
                    _labelEditObj = null;
                    _labelEditHits.Clear();
                    Invalidate();
                    return;
                }
                return; // клик внутри плашки редактора — событие поглощается
            }
            // v2.3-w4: клик по мини-карте — переместить камеру к точке (до остального хит-теста)
            if (ProcessMiniMapClick(e.Location)) return;
            // v48 (оформление п.4): перехват перетаскивания «отвязанного» конца связи —
            // до остального хит-теста (приоритет: свободный конец важнее фона).
            if (e.Button == MouseButtons.Left && !EditingLocked && !LinkActive)
            {
                foreach (var c48 in Connections)
                {
                    bool fromAlive48 = Objects.Any(o => o != null && o.Id == c48.FromId);
                    bool toAlive48 = Objects.Any(o => o != null && o.Id == c48.ToId);
                    if (fromAlive48 == toAlive48) continue;
                    if (!fromAlive48 && c48.FrozenFromX != 0 && c48.FrozenFromY != 0)
                    {
                        var fp48 = Project(c48.FrozenFromX, c48.FrozenFromY, 0);
                        if (DistScreen(e.Location, fp48) <= 14) { _dragFreezeEnd = (c48, true); _dragFreezeMoved = false; Cursor = Cursors.Hand; return; }
                    }
                    if (!toAlive48 && c48.FrozenToX != 0 && c48.FrozenToY != 0)
                    {
                        var tp48 = Project(c48.FrozenToX, c48.FrozenToY, 0);
                        if (DistScreen(e.Location, tp48) <= 14) { _dragFreezeEnd = (c48, false); _dragFreezeMoved = false; Cursor = Cursors.Hand; return; }
                    }
                }
            }
            if (e.Button == MouseButtons.Middle) { _rotating = true; _lastMouse = e.Location; Cursor = Cursors.SizeAll; return; }

            // v34: пускатель насоса — зелёная/красная кнопка на канве, клик переключает ВКЛ/ВЫКЛ.
            // v36 (ревью 6): клик РАЗРЕШЁН при EditingLocked — это управляющий сигнал симуляции
            // (аналог задвижки), а не правка схемы; NotifySceneChanged под симуляцией глотается
            // в MainForm.SceneChanged. Расчёт идёт по клонам, снятым в момент запуска — клик
            // меняет сцену, а следующий тик/расчёт её подхватывает.
            if (e.Button == MouseButtons.Left)
            {
                var pump = PumpSwitchAt(e.Location);
                if (pump != null)
                {
                    // ПРАВКА 90 (П8в п.11, решение владельца): пускатель эжектора — флаг EjectorRunning
                    // (не PumpRunning); холодный перезапуск насоса (v45) эжектор не касается.
                    bool ej90 = pump.Kind == ObjectKind.Ejector;
                    bool was = ej90 ? pump.EjectorRunning : pump.PumpRunning; // v42: журнал сеанса — действие оператора
                    if (ej90) pump.EjectorRunning = !pump.EjectorRunning; else pump.PumpRunning = !pump.PumpRunning;
                    // v45: переход ВКЛ→ВЫКЛ — гидравлический перезапуск в ближайший тик
                    // v58.3.4 (Д-1): компрессор — тот же флаг PumpRunning; холодный перезапуск — только насос
                    if (was && !ej90 && !pump.PumpRunning && pump.Kind == ObjectKind.Pump) pump.PumpColdResetPending = true;
                    SessionLog.UserAction($"Пускатель {(ej90 ? "эжектора" : (pump.Kind == ObjectKind.Compressor ? "компрессора" : "насоса"))} «{pump.Name}»: {(was ? "ВКЛ" : "ВЫКЛ")} → {(!was ? "ВКЛ" : "ВЫКЛ")}");
                    SessionLog.RequestSnapshot();
                    NotifySceneChanged();
                    InvalidateObjects(new[] { pump });
                    return;
                }
            }
            
            if (e.Button == MouseButtons.Left && !LinkActive)
            {
                var hitTest = ObjectAt(e.Location);
                if (hitTest == null && ConnectionAt(e.Location) == null
                        && BendPointAt(e.Location, out _) == null) // v22 (O7): пан не перехватывает клики возле отводов
                {
                    _panPending = true;
                    _panMoved = false;
                    _lastMouse = e.Location;
                    return; 
                }
            }

            // v24: во время симуляции (EditingLocked + AllowSimInteraction) разрешены:
            //  1) перетаскивание объектов (позиция не влияет на математику);
            //  2) правой кнопкой по трубе — редактор степени открытия арматуры;
            //  3) правой кнопкой / двойным кликом по крайней точке — свойства (P, T, состав).
            // Всё остальное редактирование остаётся заблокированным.
            if (EditingLocked)
            {
                if (AllowSimInteraction)
                {
                    var simHit = ObjectAt(e.Location);
                    if (e.Button == MouseButtons.Left && simHit != null && !LinkActive)
                    {
                        _dragging = true;
                        _dragObject = simHit;
                        _dragMoved = false;
                        _dragStartX = simHit.X; _dragStartY = simHit.Y;
                        _dragUndoPushed = true; // v24: undo-снимок под симуляцией не создаётся
                        SelectObject(simHit);
                        _lastMouse = e.Location;
                        Focus();
                        return;
                    }
                    if (e.Button == MouseButtons.Right)
                    {
                        var simConn = ConnectionAt(e.Location);
                        if (simConn != null && simConn.HasFittings)
                        {
                            SelectObject(null);
                            using (var f = new QuickArmatureForm(simConn, PointToScreen(e.Location), this, simMode: true))
                                f.ShowDialog(FindForm());
                            return;
                        }
                        var simObj = simHit ?? ObjectAt(e.Location);
                        if (simObj != null && simObj.Kind == ObjectKind.TerminalPoint)
                        {
                            SelectObject(simObj);
                            PropertiesRequested?.Invoke(this, EventArgs.Empty);
                            return;
                        }
                    }
                }
                return;
            }
            if (e.Button != MouseButtons.Left && e.Button != MouseButtons.Right) return;
            var hit = ObjectAt(e.Location);

            if (e.Button == MouseButtons.Right)
            {
                var menu = new ContextMenuStrip();
                // v55.6 (реестр п.43): переключение проекции — «план XY» / изометрия (доступно всегда)
                var topItem43 = menu.Items.Add("Вид сверху (план XY)") as System.Windows.Forms.ToolStripMenuItem;
                topItem43.CheckOnClick = true; topItem43.Checked = TopView;
                topItem43.Click += (s2, ev2) => { TopView = !TopView; };
                menu.Items.Add(new ToolStripSeparator());
                if (hit != null)
                {
                    if (!SelectedObjects.Contains(hit)) SelectObject(hit);
                    menu.Items.Add("Копировать", null, (s, ev) => CopySelected());
                    if (_clipboardObjects.Count > 0)
                        menu.Items.Add("Вставить", null, (s, ev) => PasteSelected());

                    menu.Items.Add(new ToolStripSeparator());
                    menu.Items.Add("Свойства", null, (s, ev) => PropertiesRequested?.Invoke(this, EventArgs.Empty));
                    menu.Items.Add("Повернуть на 90°", null, (s, ev) => { PushUndoState(); hit.RotationAngle = (hit.RotationAngle + 90) % 360; Invalidate(); SceneChanged?.Invoke(this, EventArgs.Empty); });
                    menu.Items.Add(new ToolStripSeparator());
                    menu.Items.Add("Удалить", null, (s, ev) => DeleteRequested?.Invoke(this, EventArgs.Empty));
                }
                else
                {
                    if (_clipboardObjects.Count > 0)
                    {
                        var pastePoint = PointToClient(Cursor.Position);
                        menu.Items.Add("Вставить", null, (s, ev) => PasteSelected());
                        menu.Items.Add(new ToolStripSeparator());
                    }

                    var bendHit = BendPointAt(e.Location, out var bendConn);
                    if (bendHit != null && bendConn != null)
                    {
                        // ... (код свойств отвода оставлен без изменений, чтобы не раздувать ответ)
                        var fromObj = Objects.FirstOrDefault(o => o.Id == bendConn.FromId);
                        var toObj = Objects.FirstOrDefault(o => o.Id == bendConn.ToId);

                        SelectedConnection = bendConn; ConnectionSelected?.Invoke(this, bendConn); Invalidate();

                        menu.Items.Add("Свойства отвода…", null, (s, ev) =>
                        {
                            using (var f = new BendPointForm(bendConn, bendHit, 0, fromObj, toObj))
                                if (f.ShowDialog(FindForm()) == DialogResult.OK)
                                {
                                    PushUndoState();
                                    if (f.DeleteRequested) bendConn.RemoveBendPoint(bendHit);
                                    else
                                    {
                                        bendHit.X = f.ResultX;
                                        bendHit.Y = f.ResultY;
                                        bendHit.Elevation = f.ResultElevation;
                                    }
                                    Invalidate(); SceneChanged?.Invoke(this, EventArgs.Empty);
                                }
                        });

                        menu.Items.Add("Копировать отвод", null, (s, ev) =>
                        {
                            // v26 (запрос технолога, ТС-16): копирование координат отвода в буфер обмена
                            try { Clipboard.SetText(string.Format(System.Globalization.CultureInfo.InvariantCulture, "X={0:0.##}; Y={1:0.##}; Z={2:0.##} м", bendHit.X, bendHit.Y, bendHit.Elevation)); }
                            catch { /* страховка v55.18: буфер обмена: сбой не влияет на расчёт */ }
                        });

                        var sorted = bendConn.SortedBendPoints(fromObj);
                        int idx = sorted.IndexOf(bendHit);
                        PipeBendPoint prev = idx > 0 ? sorted[idx - 1] : null;
                        PipeBendPoint next = idx < sorted.Count - 1 ? sorted[idx + 1] : null;

                        var alignPrev = new ToolStripMenuItem("Выровнять по предыдущему");
                        // v43 (аудит 2.19): пункт «выровнять» меняет X/Y — доступность тоже по X/Y
                        alignPrev.Enabled = prev != null &&
                            (Math.Abs(bendHit.X - prev.X) > bendConn.Diameter * 0.5f || Math.Abs(bendHit.Y - prev.Y) > bendConn.Diameter * 0.5f);
                        alignPrev.Click += (s, ev) => {
                            PushUndoState();
                            bendHit.X = prev.X;
                            bendHit.Y = prev.Y;
                            Invalidate(); SceneChanged?.Invoke(this, EventArgs.Empty);
                        };
                        menu.Items.Add(alignPrev);

                        var alignNext = new ToolStripMenuItem("Выровнять по следующему");
                        alignNext.Enabled = next != null &&
                            (Math.Abs(bendHit.X - next.X) > bendConn.Diameter * 0.5f || Math.Abs(bendHit.Y - next.Y) > bendConn.Diameter * 0.5f); // v43 (аудит 2.19)
                        alignNext.Click += (s, ev) => {
                            PushUndoState();
                            bendHit.X = next.X;
                            bendHit.Y = next.Y;
                            Invalidate(); SceneChanged?.Invoke(this, EventArgs.Empty);
                        };
                        menu.Items.Add(alignNext);

                        menu.Items.Add(new ToolStripSeparator());
                        menu.Items.Add("Удалить отвод", null, (s, ev) =>
                        {
                            PushUndoState();
                            bendConn.RemoveBendPoint(bendHit);
                            Invalidate();
                            SceneChanged?.Invoke(this, EventArgs.Empty);
                        });
                    }
                    else
                    {
                        var conn = ConnectionAt(e.Location);
                        if (conn != null)
                        {
                            var fromObj = Objects.FirstOrDefault(o => o.Id == conn.FromId);
                            var toObj = Objects.FirstOrDefault(o => o.Id == conn.ToId);
                            if (fromObj != null && toObj != null)
                            {
                                PointF mid = GetPipeMidpoint(conn);

                                if (conn.HasFittings && Dist(e.Location, mid) < 18f)
                                {
                                    using (var f = new QuickArmatureForm(conn, PointToScreen(e.Location), this))
                                    {
                                        f.ShowDialog(FindForm());
                                    }
                                    return;
                                }
                            }

                            SelectObject(null); SelectedConnection = conn; ConnectionSelected?.Invoke(this, conn); Invalidate();
                            menu.Items.Add("Управлять арматурами", null, (s, ev) =>
                            {
                                using (var f = new ArmatureEditorForm(conn))
                                    if (f.ShowDialog(FindForm()) == DialogResult.OK) { PushUndoState(); Invalidate(); SceneChanged?.Invoke(this, EventArgs.Empty); }
                            });
                            menu.Items.Add("Добавить отвод…", null, (s, ev) => AddBendPointInteractive(conn, e.Location));
                            menu.Items.Add(new ToolStripSeparator());
                            menu.Items.Add("Свойства связи", null, (s, ev) => ConnectionPropertiesRequested?.Invoke(this, EventArgs.Empty));
                            menu.Items.Add("Удалить связь", null, (s, ev) => DeleteRequested?.Invoke(this, EventArgs.Empty));
                        }
                    }
                }
                if (menu.Items.Count > 0) menu.Show(this, e.Location);
                return;
            }

            if (e.Button == MouseButtons.Left)
            {
                var bendHit = BendPointAt(e.Location, out var bendConn);
                if (bendHit != null && bendConn != null)
                {
                    // PushUndoState НЕ здесь (ревью v15 У1.12): снимок — по факту первой подвижки в OnMouseMove
                    _dragBend = bendHit;
                    _dragBendConn = bendConn;
                    _dragBendMoved = false;
                    _dragBendUndoPushed = false;
                    _dragBendStartX = bendHit.X; _dragBendStartY = bendHit.Y;
                    _lastMouse = e.Location;
                    SelectedConnection = bendConn;
                    Invalidate();
                    return;
                }
            }

            if (LinkActive)
            {
                var nzHit = NozzleAt(e.Location);
                if (nzHit == null)
                {
                    if (hit != null && (hit.Nozzles == null || hit.Nozzles.Count == 0)) MessageBox.Show(FindForm(), $"У объекта «{hit.Name}» нет штуцеров.\nОткройте свойства (двойной клик) и создайте штуцер.", "BUDcad 2.2", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    CancelLink(); return;
                }
                var srcObj = nzHit.Item1; var srcNz = nzHit.Item2;
                if (IsNozzleFull(srcObj, srcNz)) { MessageBox.Show(FindForm(), "Этот штуцер уже занят (лимит связей исчерпан).", "BUDcad 2.2", MessageBoxButtons.OK, MessageBoxIcon.Warning); CancelLink(); return; }
                if (LinkSource == null) { LinkSource = srcObj; _linkSourceNozzleId = srcNz.Id; Invalidate(); return; }
                if (LinkSource == srcObj && _linkSourceNozzleId == srcNz.Id) return;
                if (LinkSource.Kind == ObjectKind.TerminalPoint && srcObj.Kind == ObjectKind.TerminalPoint) { MessageBox.Show(FindForm(), "Крайние точки между собой связывать нельзя.", "BUDcad 2.2", MessageBoxButtons.OK, MessageBoxIcon.Warning); LinkSource = null; _linkSourceNozzleId = 0; Invalidate(); return; }

                // Проверка ВТОРОГО штуцера до создания связи (ревью v15 У1.7): раньше проверялся
                // только первый, и связь сверх MaxConnections создавалась, а валидация ругалась постфактум.
                var linkSrcObj = Objects.FirstOrDefault(o => o.Id == LinkSource.Id);
                var linkSrcNz = linkSrcObj?.FindNozzle(_linkSourceNozzleId);
                if (IsNozzleFull(srcObj, srcNz)) { MessageBox.Show(FindForm(), $"Штуцер «{srcNz.Name}» объекта «{srcObj.Name}» уже занят (лимит связей исчерпан).", "BUDcad 2.2", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
                if (IsNozzleFull(linkSrcObj, linkSrcNz)) { MessageBox.Show(FindForm(), $"Штуцер «{linkSrcNz?.Name}» объекта «{linkSrcObj?.Name}» уже занят (лимит связей исчерпан).", "BUDcad 2.2", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
                if (Connections.Any(k => (k.FromId == LinkSource.Id && k.FromNozzleId == _linkSourceNozzleId && k.ToId == srcObj.Id && k.ToNozzleId == srcNz.Id)
                                      || (k.ToId == LinkSource.Id && k.ToNozzleId == _linkSourceNozzleId && k.FromId == srcObj.Id && k.FromNozzleId == srcNz.Id)))
                { MessageBox.Show(FindForm(), "Между этой парой штуцеров связь уже существует.", "BUDcad 2.2", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }

                PushUndoState();
                var c = new SceneConnection { FromId = LinkSource.Id, ToId = srcObj.Id, FromNozzleId = _linkSourceNozzleId, ToNozzleId = srcNz.Id, FromPort = "", ToPort = "" };
                Connections.Add(c); LinkCreated?.Invoke(this, c); LinkSource = null; _linkSourceNozzleId = 0; Invalidate(); SceneChanged?.Invoke(this, EventArgs.Empty); return;
            }

            if (hit != null)
            {
                if ((Control.ModifierKeys & Keys.Shift) != 0)
                {
                    if (SelectedObjects.Contains(hit)) SelectedObjects.Remove(hit);
                    else SelectedObjects.Add(hit);
                    SelectionChanged?.Invoke(this, hit);
                    Invalidate();
                }
                else
                {
                    // PushUndoState НЕ здесь (ревью v15 У1.12): снимок — по факту первой подвижки в OnMouseMove
                    _dragging = true;
                    _dragObject = hit;
                    _dragMoved = false;
                    _dragUndoPushed = false;
                    _dragStartX = hit.X; _dragStartY = hit.Y;
                    _lastMouse = e.Location;
                    SelectObject(hit);
                }
            }
            else
            {
                var conn = ConnectionAt(e.Location);
                if (conn != null) { SelectObject(null); SelectedConnection = conn; ConnectionSelected?.Invoke(this, conn); Invalidate(); }
                else if ((Control.ModifierKeys & Keys.Shift) != 0 && e.Button == MouseButtons.Left)
                {
                    // R57-9 (ТЗ-Блок 2): выделение ПРЯМОУГОЛЬНИКОМ — Shift+драг по пустому месту
                    // (Shift+клик — переключение объекта в выделении, обычный драг — панорамирование).
                    _rubberStart57 = e.Location; _rubberNow57 = e.Location; Invalidate();
                }
                else { _panPending = true; _panMoved = false; _lastMouse = e.Location; }
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);

            // R57-9: тянем рамку прямоугольного выделения (Shift+драг) — до прочей обработки
            if (_rubberStart57 != null)
            {
                _rubberNow57 = e.Location;
                Invalidate();
                return;
            }

            if (_dragBend != null && _dragBendConn != null)
            {
                PointF world = Unproject(e.Location, (float)_dragBend.Elevation);
                if (!_dragBendUndoPushed)
                {
                    // Снимок до первого сдвига отвода (ревью v15 У1.12)
                    _dragBend.X = _dragBendStartX; _dragBend.Y = _dragBendStartY;
                    PushUndoState();
                    _dragBendUndoPushed = true;
                }
                _dragBend.X = world.X;
                _dragBend.Y = world.Y;
                if (TopView) // v55.6 (реестр п.43): снап к сетке 0.5 м в плане
                { _dragBend.X = (float)Math.Round(_dragBend.X * 2.0) / 2.0f; _dragBend.Y = (float)Math.Round(_dragBend.Y * 2.0) / 2.0f; }

                _lastMouse = e.Location;
                Cursor = Cursors.SizeAll;
                Invalidate();
                _dragBendMoved = true; 
                return;
            }

            if (_rotating) { Point anchorScreen = SelectedObjects.Count > 0 ? Point.Round(Project(SelectedObjects.First().X, SelectedObjects.First().Y, SelectedObjects.First().Elevation)) : new Point(Width / 2, Height / 2); RotateAround(anchorScreen, (e.X - _lastMouse.X) * 0.006); _lastMouse = e.Location; Cursor = Cursors.SizeAll; return; }
            if (_panPending) { float ddx = e.X - _lastMouse.X, ddy = e.Y - _lastMouse.Y; if (ddx * ddx + ddy * ddy > 25) { _panning = true; _panPending = false; } }
            if (_panning) { PanBy(e.X - _lastMouse.X, e.Y - _lastMouse.Y); _panMoved = true; _lastMouse = e.Location; Cursor = Cursors.SizeAll; return; }
            var newHover = ObjectAt(e.Location);
            var newHoverBend = LinkActive ? null : BendPointAt(e.Location, out _);
            bool hoverBendChanged = !ReferenceEquals(newHoverBend, _hoverBend);
            _hoverBend = newHoverBend;
            // v48 (оформление п.4): драг «отвязанного» конца связи
            if (_dragFreezeEnd != null)
            {
                if (!_dragFreezeUndoPushed) { PushUndoState(); _dragFreezeUndoPushed = true; } // v49 (разбор п.11): снимок ДО первой подвижки конца
                var w48 = Unproject(e.Location);
                if (_dragFreezeEnd.Value.isFrom) { _dragFreezeEnd.Value.conn.FrozenFromX = w48.X; _dragFreezeEnd.Value.conn.FrozenFromY = w48.Y; }
                else { _dragFreezeEnd.Value.conn.FrozenToX = w48.X; _dragFreezeEnd.Value.conn.FrozenToY = w48.Y; }
                _dragFreezeMoved = true;
                _lastMouse = e.Location;
                Invalidate();
                return;
            }

            if (_dragging && _dragObject != null)
            {
                PointF prevWorld = Unproject(_lastMouse); PointF nowWorld = Unproject(e.Location);
                if (Math.Abs(nowWorld.X - prevWorld.X) > 1e-9 || Math.Abs(nowWorld.Y - prevWorld.Y) > 1e-9) _dragMoved = true;
                if (_dragMoved && !_dragUndoPushed)
                {
                    // Снимок ДО первого фактического сдвига: возвращаем стартовую позицию,
                    // пушим undo, затем применяем накопленный сдвиг (ревью v15 У1.12)
                    _dragObject.X = _dragStartX; _dragObject.Y = _dragStartY;
                    PushUndoState();
                    _dragUndoPushed = true;
                }
                _dragObject.X += nowWorld.X - prevWorld.X; _dragObject.Y += nowWorld.Y - prevWorld.Y;
                if (TopView) // v55.6 (реестр п.43): снап к сетке 0.5 м в плане
                { _dragObject.X = (float)Math.Round(_dragObject.X * 2.0) / 2.0f; _dragObject.Y = (float)Math.Round(_dragObject.Y * 2.0) / 2.0f; }
                _lastMouse = e.Location;
            }
            UpdateCtrlLinkState();
            var newHoverNz = LinkActive ? NozzleAt(e.Location) : null;
            bool hoverNzChanged = !ReferenceEquals(newHoverNz?.Item2, _hoverNozzle?.Item2); _hoverNozzle = newHoverNz;
            bool hoverChanged = !ReferenceEquals(newHover, _hover); _hover = newHover;
            bool overConn = ConnectionAt(e.Location) != null;
            Cursor = LinkActive ? Cursors.Cross : ((_hover != null || overConn || _hoverBend != null) ? Cursors.Hand : Cursors.Default);
            if (hoverChanged || hoverNzChanged || hoverBendChanged || _dragging) Invalidate();
            UpdateHoverTooltip(e.Location, newHover, overConn); // v56.2: подсказки при наведении
        }

        // v56.2 (реестр пп.27–31 хвост): подсказка при наведении — объект/связь.
        // ToolTip.Show с таймаутом — текст обновляется на движении (живой расчёт: Q/P/T видны сразу).
        private void UpdateHoverTooltip(Point screen, SceneObject hoverObj, bool overConn)
        {
            if (_dragging || _panning || LinkActive || _dragFreezeEnd != null) { HideHoverTip(); return; }
            object target = hoverObj != null ? (object)hoverObj : (overConn ? (object)ConnectionAt(screen) : null);
            string text = null;
            var objTip = target as SceneObject;
            if (objTip != null)
            {
                text = BuildObjectLabel(objTip);
                if (string.IsNullOrEmpty(text)) text = objTip.Name;
            }
            else
            {
                var connTip = target as SceneConnection;
                if (connTip != null) text = BuildConnectionTooltip(connTip);
            }
            if (string.IsNullOrEmpty(text)) { HideHoverTip(); return; }
            if (_hoverTip == null) _hoverTip = new ToolTip { AutoPopDelay = 12000, InitialDelay = 350, ReshowDelay = 80, ShowAlways = true };
            if (!ReferenceEquals(target, _hoverTipTarget) || screen != _hoverTipLast)
            {
                _hoverTipTarget = target; _hoverTipLast = screen;
                _hoverTip.Show(text, this, Math.Min(screen.X + 16, Math.Max(4, Width - 24)), Math.Min(screen.Y + 18, Math.Max(4, Height - 24)), 5000);
            }
        }

        private void HideHoverTip()
        {
            if (_hoverTip == null) return;
            _hoverTip.Hide(this); _hoverTipTarget = null;
        }

        // v66 (п.1, фаза 2): базовый текст — статический хелпер в SceneConnection (эталоны
        // без WinForms-инстанса); здесь добавляется живой расчёт (Q) из текущего результата.
        public string BuildConnectionTooltip(SceneConnection conn)
        {
            string text = SceneConnection.BuildTooltipText(conn);
            if (conn == null) return text;
            var hyd = HydraulicResult != null ? HydraulicResult.Edges.FirstOrDefault(e2 => e2.ConnId == conn.Id) : null;
            text += (hyd != null)
                ? string.Format("\nQ={0:0.##} м³/ч · {1}", Math.Abs(hyd.Q * 3600.0), hyd.Mode)
                : "\nрасчёт не выполнялся (v55.21)";
            return text;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);

            // R57-9 (ТЗ-Блок 2): завершение рамки прямоугольного выделения — объекты, чья
            // экранная точка попадает в прямоугольник, ДОБАВЛЯЮТСЯ к выделению (Shift-семантика).
            if (_rubberStart57 != null)
            {
                var rect = new RectangleF(
                    Math.Min(_rubberStart57.Value.X, _rubberNow57.X),
                    Math.Min(_rubberStart57.Value.Y, _rubberNow57.Y),
                    Math.Abs(_rubberNow57.X - _rubberStart57.Value.X),
                    Math.Abs(_rubberNow57.Y - _rubberStart57.Value.Y));
                _rubberStart57 = null;
                if (rect.Width > 3 || rect.Height > 3)
                {
                    foreach (var o in Objects)
                    {
                        if (o == null) continue;
                        var p = Project(o.X, o.Y, o.Elevation);
                        if (rect.Contains(p.X, p.Y) && !SelectedObjects.Contains(o)) SelectedObjects.Add(o);
                    }
                    SelectionChanged?.Invoke(this, SelectedObjects.FirstOrDefault());
                }
                Invalidate();
                return;
            }

            // v55.2 (Дима З1/З2, реестр пп.75/76): завершение drag — (1) пересортировка отводов
            // по дистанции (порядок был заморожен на время drag), (2) пересчёт опоры «длины по
            // трассе» (TraceRefPixels) у затронутых связей — расчётная длина следует за геометрией.
            if (_dragBend != null && _dragBendConn != null)
            {
                var fromObj76 = Objects.FirstOrDefault(o2 => o2 != null && o2.Id == _dragBendConn.FromId);
                _dragBendConn.ResortBendPointsByDistance(fromObj76);
            }
            if (_dragObject != null)
            {
                // v55.15 (реестр пп.88/91): завершение drag ОБЪЕКТА — пересортировка отводов
                // затронутых связей (порядок влияет на длину трассы/ζ/рисунок — раньше
                // пересортировка была только при drag ОТВОДА). ПЕРЕЗАПИСЬ TraceRefPixels
                // УДАЛЕНА: она сбрасывала опору «длины по трассе» после каждого drag —
                // масштабирование длины (семантика п.75) не работало в живом UI. Опора
                // теперь фиксируется только при включении чекбокса и ручном вводе длины.
                foreach (var c91 in Connections)
                {
                    if (c91 == null) continue;
                    if (c91.FromId != _dragObject.Id && c91.ToId != _dragObject.Id) continue;
                    var fromObj91 = Objects.FirstOrDefault(o2 => o2 != null && o2.Id == c91.FromId);
                    c91.ResortBendPointsByDistance(fromObj91);
                }
            }

            if (_dragBend != null)
            {
                _dragBend = null;
                _dragBendConn = null;
                Cursor = Cursors.Default;
                if (_dragBendMoved) SceneChanged?.Invoke(this, EventArgs.Empty); 
                _dragBendMoved = false; _dragBendUndoPushed = false;
                return;
            }

            if (_rotating) { _rotating = false; Cursor = Cursors.Default; return; }
            if (_panning || (_panPending && !_panMoved)) { bool wasClick = _panPending && !_panMoved; _panning = false; _panPending = false; Cursor = Cursors.Default; if (wasClick) ClearSelection(); return; }
            // v48 (оформление п.4): посадка свободного конца связи на объект
            if (_dragFreezeEnd != null)
            {
                var (conn48, isFrom48) = _dragFreezeEnd.Value;
                _dragFreezeEnd = null;
                Cursor = Cursors.Default;
                var target48 = ObjectAt(e.Location);
                if (target48 != null && target48.Kind != ObjectKind.Sensor && target48.Kind != ObjectKind.TerminalPoint || (target48 != null && target48.Kind == ObjectKind.TerminalPoint))
                {
                    // v49 (разбор п.12): учёт MaxConnections (узлы/крайние точки — без лимита)
                    var countsNz49 = new Dictionary<int, int>();
                    foreach (var cc48 in Connections)
                    {
                        if (cc48.Id == conn48.Id) continue;
                        if (cc48.FromId == target48.Id && cc48.FromNozzleId > 0) countsNz49[cc48.FromNozzleId] = countsNz49.GetValueOrDefault(cc48.FromNozzleId) + 1;
                        if (cc48.ToId == target48.Id && cc48.ToNozzleId > 0) countsNz49[cc48.ToNozzleId] = countsNz49.GetValueOrDefault(cc48.ToNozzleId) + 1;
                    }
                    var freeNz48 = target48.Nozzles.FirstOrDefault(n => countsNz49.GetValueOrDefault(n.Id) < n.MaxConnections);
                    if (freeNz48 != null)
                    {
                        if (!_dragFreezeUndoPushed) { PushUndoState(); _dragFreezeUndoPushed = true; } // v49: клик-без-подвижки тоже отменяем
                        if (isFrom48) { conn48.FromId = target48.Id; conn48.FromNozzleId = freeNz48.Id; conn48.FromPort = freeNz48.Name; conn48.FrozenFromX = 0; conn48.FrozenFromY = 0; }
                        else { conn48.ToId = target48.Id; conn48.ToNozzleId = freeNz48.Id; conn48.ToPort = freeNz48.Name; conn48.FrozenToX = 0; conn48.FrozenToY = 0; }
                        SessionLog.UserAction($"Связь «{conn48.Name}»: свободный конец {(isFrom48 ? "«А»" : "«Б»")} подключён к «{target48.Name}» (штюцер «{freeNz48.Name}»).");
                        NotifySceneChanged();
                    }
                }
                if (_dragFreezeMoved && !EditingLocked) SceneChanged?.Invoke(this, EventArgs.Empty);
                _dragFreezeMoved = false; _dragFreezeUndoPushed = false;
                UpdateCtrlLinkState();
                Invalidate();
                return;
            }

            if (_dragging)
            {
                // v48 (оформление п.4): «посадка» датчика на трубопровод при отпускании над связью
                var draggedSensor48 = (_dragMoved && _dragObject != null && _dragObject.Kind == ObjectKind.Sensor && !EditingLocked) ? _dragObject : null;
                if (draggedSensor48 != null)
                {
                    var hitConn48 = NearestConnectionTo(draggedSensor48);
                    if (hitConn48 != null)
                    {
                        bool alreadyInline48 = Connections.Any(c => c.FromId == draggedSensor48.Id || c.ToId == draggedSensor48.Id);
                        if (alreadyInline48)
                        {
                            // датчик врезан в сеть своими связями — посадка на трубу разорвала бы
                            // сеть; сначала удалите связи датчика (контекстное меню «Удалить связь»).
                        }
                        else if (PipeFractionAt(hitConn48, draggedSensor48, out double frac48))
                        {
                            draggedSensor48.SensorOnPipe = true;
                            draggedSensor48.SensorPipeConnId = hitConn48.Id;
                            draggedSensor48.SensorPipeT = frac48;
                            SessionLog.UserAction($"Датчик «{draggedSensor48.Name}» посажен на трубопровод «{hitConn48.Name}» ({frac48 * 100:0}% трассы).");
                        }
                    }
                    else if (draggedSensor48.SensorOnPipe)
                    {
                        // оттащили с трубы — датчик снова свободен
                        draggedSensor48.SensorOnPipe = false;
                        draggedSensor48.SensorPipeConnId = 0;
                    }
                }
                _dragging = false; _dragObject = null;
                // v24: под симуляцией SceneChanged не поднимаем — обработчик MainForm инвалидирует
                // результат (датчики мигнули бы нулём до следующего тика). Тик сам пересчитает сеть.
                if (_dragMoved && !EditingLocked) SceneChanged?.Invoke(this, EventArgs.Empty);
                _dragMoved = false; _dragUndoPushed = false;
            }
            UpdateCtrlLinkState();
        }

        protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); ZoomAt(e.Location, e.Delta > 0 ? 1.12f : 1f / 1.12f); }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); Focus(); }

        public void UpdateCtrlLinkState()
        {
            bool ctrl = (Control.ModifierKeys & Keys.Control) != 0;
            if (ctrl != _ctrlLinkActive) { _ctrlLinkActive = ctrl; if (!ctrl && CurrentMode != Mode.Link) CancelLink(); Cursor = LinkActive ? Cursors.Cross : Cursors.Default; CtrlLinkModeChanged?.Invoke(this, EventArgs.Empty); Invalidate(); }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            // v2.2-v1 (19:1x 16.11): F9 — счётчик FPS рендера (измеримая приёмка визуала:
            // сравнение «до/после» числом, а не на глаз). Работает при заблокированном
            // редактировании (не правит модель).
            if (e.KeyCode == Keys.F9)
            {
                ShowRenderStats = !ShowRenderStats;
                Invalidate();
                e.Handled = true;
                return;
            }
            // v26 (запрос технолога, ТС-06): Esc снимает выделение и/или отменяет режим связи —
            // работает и при заблокированном редактировании (это не правка модели).
            if (e.KeyCode == Keys.Escape)
            {
                if (_labelEditObj != null)
                {
                    _labelEditObj = null; // выход из инлайн-редактора подписи
                    _labelEditHits.Clear();
                    Invalidate();
                    e.Handled = true;
                    return;
                }
                if (CurrentMode == Mode.Link) CancelLink();
                else ClearSelection();
                e.Handled = true;
                return;
            }
                        if (EditingLocked) return; 
            if (e.Control && e.KeyCode == Keys.C) { CopySelected(); e.Handled = true; return; }
            if (e.Control && e.KeyCode == Keys.V) { PasteSelected(); e.Handled = true; return; }
            // R57-9 (ТЗ-Блок 2): Del — удаление выделенного с проверкой блокировки
            // (правка во время симуляции запрещена; событие обрабатывает MainForm.DeleteSelected —
            // с проверками занятости и подтверждением, как у контекстного меню).
            if ((e.KeyCode == Keys.Delete || e.KeyCode == Keys.Back) && SelectedObjects.Count > 0)
            {
                DeleteRequested?.Invoke(this, EventArgs.Empty);
                e.Handled = true;
                return;
            }
            // v26 (запрос технолога): поворот вида вокруг центра канвы, а не вокруг начала мира
            if (e.KeyCode == Keys.Left) RotateAround(new Point(Width / 2, Height / 2), -Math.PI / 36);
            else if (e.KeyCode == Keys.Right) RotateAround(new Point(Width / 2, Height / 2), Math.PI / 36);
            UpdateCtrlLinkState();
        }
        protected override void OnKeyUp(KeyEventArgs e) { base.OnKeyUp(e); UpdateCtrlLinkState(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); UpdateCtrlLinkState(); _hover = null; _hoverNozzle = null; _hoverBend = null; Invalidate(); }

        internal double DepthOf(SceneObject o) => DepthOf(o.X, o.Y);
        internal double DepthOf(float x, float y)
        {
            double sy = Math.Sin(_yaw), cy = Math.Cos(_yaw);
            return Math.Cos(IsoPitch) * (x * sy + y * cy);
        }

        private Tuple<SceneObject, Nozzle> NozzleAt(Point screen)
        {
            foreach (var o in Objects.OrderByDescending(DepthOf))
            {
                if (o.Nozzles == null) continue;
                foreach (var nz in o.Nozzles)
                {
                    var p = NozzleScreenPoint(o, nz);
                    if (Dist(screen, p) < 14f) return Tuple.Create(o, nz);
                }
            }
            return null;
        }

        public bool IsNozzleFull(SceneObject o, Nozzle nz, SceneConnection exclude = null)
        {
            if (nz == null || nz.MaxConnections == int.MaxValue) return false;
            int cnt = 0;
            foreach (var c in Connections)
            {
                if (c == exclude) continue;
                if (c.FromId == o.Id && c.FromNozzleId == nz.Id) cnt++;
                if (c.ToId == o.Id && c.ToNozzleId == nz.Id) cnt++;
            }
            return cnt >= nz.MaxConnections;
        }

        public PipeBendPoint BendPointAt(Point screen, out SceneConnection owner)
        {
            owner = null; PipeBendPoint best = null; float bestD = 15f;
            var dict = Objects.Where(o => o != null).GroupBy(o => o.Id).ToDictionary(k => k.Key, k => k.First()); // R40-3 (A6)
            foreach (var conn in Connections)
            {
                if (!dict.TryGetValue(conn.FromId, out var from) || !dict.TryGetValue(conn.ToId, out var to)) continue;

                foreach (var bp in conn.BendPoints)
                {
                    PointF p = Project(bp.X, bp.Y, (float)bp.Elevation);
                    float d = Dist(screen, p);
                    if (d < bestD) { bestD = d; best = bp; owner = conn; }
                }
            }
            return best;
        }

        public SceneConnection ConnectionAt(Point screen)
        {
            if (Connections.Count == 0) return null; // v22: быстрый выход — словарь не строится на пустой схеме
            var dict = Objects.Where(o => o != null).GroupBy(o => o.Id).ToDictionary(k => k.Key, k => k.First()); // R40-3 (A6)
            foreach (var conn in Connections)
            {
                if (!dict.TryGetValue(conn.FromId, out var from) || !dict.TryGetValue(conn.ToId, out var to)) continue;
                var path = ConnectionPathPoints(from, to, conn);
                for (int i = 1; i < path.Count; i++)
                    if (DistanceToSegment(screen, path[i - 1], path[i]) < 10f) return conn;
            }
            return null;
        }

        public SceneObject ObjectAt(Point screen)
        {
            foreach (var o in Objects.OrderByDescending(DepthOf))
            {
                PointF baseC = Project(o.X, o.Y, o.Elevation); float rx = o.DrawRadius * _scale * 1.1f, ry = o.DrawRadius * _scale * SinPitch * 1.1f;
                float nx = (screen.X - baseC.X) / rx, ny = (screen.Y - baseC.Y) / ry; bool onBase = nx * nx + ny * ny <= 1f;
                PointF topC = Project(o.X, o.Y, o.Elevation + o.Height); bool inColumn = Math.Abs(screen.X - baseC.X) <= rx && screen.Y >= topC.Y - ry && screen.Y <= baseC.Y + ry;
                // Горизонтальный аппарат: вытянут вдоль X на VesselLength — круг радиуса DrawRadius его не покрывает (ревью п.2.26)
                if (o.VesselShape == VesselShape.Horizontal)
                {
                    float rH = (float)o.VesselDiameter / 2f; float lenH = (float)o.VesselLength;
                    float zH = (float)(o.Elevation + rH);
                    var pA = Project(o.X - lenH / 2, o.Y, zH); var pB = Project(o.X + lenH / 2, o.Y, zH);
                    float rxC = rH * _scale * 1.1f, ryC = rH * _scale * SinPitch * 1.1f;
                    var rectH = RectangleF.FromLTRB(Math.Min(pA.X, pB.X) - rxC, Math.Min(pA.Y, pB.Y) - ryC, Math.Max(pA.X, pB.X) + rxC, Math.Max(pA.Y, pB.Y) + ryC);
                    if (rectH.Contains(screen.X, screen.Y)) return o;
                }
                if (onBase || inColumn) return o;
            }
            return null;
        }

        // === v48 (оформление п.4): «посадка» датчика на трубопровод — геометрия ==========
        private SceneConnection NearestConnectionTo(SceneObject sensor)
        {
            var sPt48 = Project(sensor.X, sensor.Y, sensor.Elevation);
            SceneConnection best48 = null; double bestD48 = 24.0;
            foreach (var c48 in Connections)
            {
                var fo48 = Objects.FirstOrDefault(z => z != null && z.Id == c48.FromId);
                var to48 = Objects.FirstOrDefault(z => z != null && z.Id == c48.ToId);
                if (fo48 == null || to48 == null) continue;
                double d48 = PolylineDist(ConnectionPathPoints(fo48, to48, c48), sPt48);
                if (d48 < bestD48) { bestD48 = d48; best48 = c48; }
            }
            return best48;
        }

        private double PolylineDist(List<PointF> pts, PointF p)
        {
            double best48 = double.PositiveInfinity;
            for (int i = 1; i < pts.Count; i++)
            {
                float dx = pts[i].X - pts[i - 1].X, dy = pts[i].Y - pts[i - 1].Y;
                double L2 = dx * dx + dy * dy;
                double t = L2 > 0 ? Math.Max(0, Math.Min(1, ((p.X - pts[i - 1].X) * dx + (p.Y - pts[i - 1].Y) * dy) / L2)) : 0;
                double ex = pts[i - 1].X + t * dx - p.X, ey = pts[i - 1].Y + t * dy - p.Y;
                best48 = Math.Min(best48, Math.Sqrt(ex * ex + ey * ey));
            }
            return best48;
        }

        private bool PipeFractionAt(SceneConnection c48, SceneObject sensor, out double frac)
        {
            frac = 0;
            var fo48 = Objects.FirstOrDefault(z => z != null && z.Id == c48.FromId);
            var to48 = Objects.FirstOrDefault(z => z != null && z.Id == c48.ToId);
            if (fo48 == null || to48 == null) return false;
            var pts = ConnectionPathPoints(fo48, to48, c48);
            if (pts.Count < 2) return false;
            var sPt = Project(sensor.X, sensor.Y, sensor.Elevation);
            double total = 0, best = double.PositiveInfinity, bestT = 0; int bestSeg = -1;
            for (int i = 1; i < pts.Count; i++)
            {
                float dx = pts[i].X - pts[i - 1].X, dy = pts[i].Y - pts[i - 1].Y;
                double L2 = dx * dx + dy * dy;
                double t = L2 > 0 ? Math.Max(0, Math.Min(1, ((sPt.X - pts[i - 1].X) * dx + (sPt.Y - pts[i - 1].Y) * dy) / L2)) : 0;
                double ex = pts[i - 1].X + t * dx - sPt.X, ey = pts[i - 1].Y + t * dy - sPt.Y;
                double d = Math.Sqrt(ex * ex + ey * ey);
                if (d < best) { best = d; bestSeg = i; bestT = t; }
                total += Math.Sqrt(L2);
            }
            if (bestSeg <= 0 || total <= 1e-6) return false;
            double before = 0;
            for (int i = 1; i < bestSeg; i++)
                before += Math.Sqrt((pts[i].X - pts[i - 1].X) * (pts[i].X - pts[i - 1].X) + (pts[i].Y - pts[i - 1].Y) * (pts[i].Y - pts[i - 1].Y));
            frac = (before + bestT * Math.Sqrt((pts[bestSeg].X - pts[bestSeg - 1].X) * (pts[bestSeg].X - pts[bestSeg - 1].X) + (pts[bestSeg].Y - pts[bestSeg - 1].Y) * (pts[bestSeg].Y - pts[bestSeg - 1].Y))) / total;
            return true;
        }

        private static double DistScreen(Point a, PointF b)
        {
            float dx = a.X - b.X, dy = a.Y - b.Y;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        public List<PointF> ConnectionPathPoints(SceneObject from, SceneObject to, SceneConnection conn)
        {
            PointF a = ConnectionEndpoint(from, conn, true);
            PointF b = ConnectionEndpoint(to, conn, false);

            var pts = new List<PointF> { a };
            // v47 (замечание «оформление» п.2): во время перетаскивания ручки отвода порядок
            // отводов ЗАМОРОЖЕН (по Order) — иначе пересортировка «по расстоянию» на каждый
            // кадр меняла соседей тянущегося отвода и давала непонятную графическую реакцию.
            var sortedBends = (_dragBend != null && conn == _dragBendConn)
                ? conn.BendPoints.OrderBy(p => p.Order).ToList()
                : conn.SortedBendPoints(from);

            foreach (var bp in sortedBends)
            {
                pts.Add(Project(bp.X, bp.Y, (float)bp.Elevation));
            }
            pts.Add(b);
            return pts;
        }

        internal static PointF PointAlongPath(List<PointF> pts, float fraction)
        {
            if (pts.Count == 0) return PointF.Empty;
            if (pts.Count == 1 || fraction <= 0) return pts[0];
            float total = PathLength(pts);
            float target = Math.Max(0f, Math.Min(1f, fraction)) * total;
            float acc = 0;
            for (int i = 1; i < pts.Count; i++)
            {
                float l = (float)Math.Sqrt((pts[i].X - pts[i - 1].X) * (pts[i].X - pts[i - 1].X) + (pts[i].Y - pts[i - 1].Y) * (pts[i].Y - pts[i - 1].Y));
                if (acc + l >= target && l > 0.0001f)
                {
                    float t = (target - acc) / l;
                    return new PointF(pts[i - 1].X + (pts[i].X - pts[i - 1].X) * t, pts[i - 1].Y + (pts[i].Y - pts[i - 1].Y) * t);
                }
                acc += l;
            }
            return pts[pts.Count - 1];
        }

        private static float PathLength(List<PointF> pts)
        {
            float sum = 0;
            for (int i = 1; i < pts.Count; i++) sum += (float)Math.Sqrt((pts[i].X - pts[i - 1].X) * (pts[i].X - pts[i - 1].X) + (pts[i].Y - pts[i - 1].Y) * (pts[i].Y - pts[i - 1].Y));
            return sum;
        }

        private static float DistanceToSegment(Point p, PointF a, PointF b)
        {
            float dx = b.X - a.X, dy = b.Y - a.Y; float len2 = dx * dx + dy * dy;
            if (len2 <= 0.0001f) return (float)Math.Sqrt((p.X - a.X) * (p.X - a.X) + (p.Y - a.Y) * (p.Y - a.Y));
            float t = Math.Max(0f, Math.Min(1f, ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len2)); float cx = a.X + t * dx, cy = a.Y + t * dy;
            return (float)Math.Sqrt((p.X - cx) * (p.X - cx) + (p.Y - cy) * (p.Y - cy));
        }

        internal static float Dist(Point a, PointF b) { float dx = a.X - b.X, dy = a.Y - b.Y; return (float)Math.Sqrt(dx * dx + dy * dy); }

        private void AddBendPointInteractive(SceneConnection conn, Point click)
        {
            var fromObj = Objects.FirstOrDefault(o => o.Id == conn.FromId);
            var toObj = Objects.FirstOrDefault(o => o.Id == conn.ToId);
            if (fromObj == null || toObj == null) return;

            PointF screenA = ConnectionEndpoint(fromObj, conn, true);
            PointF screenB = ConnectionEndpoint(toObj, conn, false);

            float dx = screenB.X - screenA.X, dy = screenB.Y - screenA.Y;
            float l = (float)Math.Sqrt(dx * dx + dy * dy);
            float t = l > 0.0001f ? Math.Max(0f, Math.Min(1f, ((click.X - screenA.X) * dx + (click.Y - screenA.Y) * dy) / (l * l))) : 0f;

            float pct = t * 100f;

            using (var f = new BendPointForm(conn, null, pct, fromObj, toObj))
            {
                if (f.ShowDialog(FindForm()) == DialogResult.OK)
                {
                    PushUndoState();
                    var bp = new PipeBendPoint
                    {
                        Name = PipeBendPoint.NextName(),
                        X = f.ResultX,
                        Y = f.ResultY,
                        Elevation = f.ResultElevation
                    };
                    bp.Order = conn.BendPoints.Count > 0 ? conn.BendPoints.Max(x => x.Order) + 1 : 1;
                    conn.BendPoints.Add(bp);
                    Invalidate();
                    SceneChanged?.Invoke(this, EventArgs.Empty);
                }
            }
        }
    }
}



