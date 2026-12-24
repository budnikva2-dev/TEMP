

// Пинч-студия: потоки, ΔTmin, графики композитных кривых, синтезированная сеть, TAC.
// ============================================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace TechScheme
{
    public class PinchStudio : Form
    {
        private readonly List<PinchStream> _streams = new List<PinchStream>();
        private readonly CanvasControl _canvas;
        private DataGridView _gridStreams;
        private TabControl _tabs;
        private CheckBox _chkAxes;
        private bool _axesShifted = true;
        private NumericUpDown _numDT;
        private Button _btnCalc, _btnScan;
        private Label _lblQH, _lblQC, _lblPinch, _lblRec;
        private DataGridView _gridIntervals, _gridScan;
        private Panel _plotPanel;
        private PinchResult _result;
        private NumericUpDown _numHours;                       // v32: часов работы в год (для ЭСП)
        private Label _lblEsp, _lblEspNote;                    // v32: крупная индикация ЭСП (п.6)
        private Button _btnKliche, _btnLoadKliche, _btnGridWindow, _btnPinchReport;
        private PinchMappingData _pinchMapping;                // Сп2 (TASK_10): маппинг импорта из схемы
        public PinchMappingData Mapping { get { return _pinchMapping; } }   // Сп2: итог мастера — в проект сцены
        private readonly ToolTip _tips = new ToolTip();   // Сп2-эт3 (TASK_11, У4): тултипы кнопок кейса

        private static readonly Color BgColor = Color.FromArgb(30, 33, 40);
        private static readonly Color PanelColor = Color.FromArgb(40, 44, 52);
        private static readonly Color AccentColor = Color.FromArgb(0, 150, 136);
        private static readonly Color HotColor = Color.FromArgb(230, 96, 44);
        private static readonly Color ColdColor = Color.FromArgb(46, 170, 200);
        private static readonly Color TextColor = Color.FromArgb(230, 235, 240);
        private static readonly Color GridColor = Color.FromArgb(60, 65, 75);

        public PinchStudio(CanvasControl canvas = null, PinchMappingData mapping = null)
        {
            _canvas = canvas;
            _pinchMapping = mapping == null ? null : mapping.Clone();   // Сп2: маппинг прошлых импортов
            FormClosed += (s, e) => _tips.Dispose();   // Сп2-эт3: тултип не переживает окно
            Text = "BUDcad 2.2 — Пинч-анализ (таргетинг)";
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(1180, 720);
            MinimumSize = new Size(900, 600);
            BackColor = BgColor;
            ForeColor = TextColor;
            Font = new Font("Segoe UI", 9.75f);

            _tabs = new TabControl { Dock = DockStyle.Fill };
            var tabStreams = new TabPage("Потоки") { BackColor = BgColor, ForeColor = TextColor };
            var tabTarget = new TabPage("Таргетинг") { BackColor = BgColor, ForeColor = TextColor };
            var tabNet = new TabPage("Сеть") { BackColor = BgColor, ForeColor = TextColor };
            _tabs.TabPages.Add(tabStreams);
            _tabs.TabPages.Add(tabTarget);
            _tabs.TabPages.Add(tabNet);
            Controls.Add(_tabs);

            BuildStreamsTab(tabStreams);
            BuildTargetTab(tabTarget);

            BuildNetTab(tabNet);
        }

        // ============================ Вкладка «Сеть» ============================
        private DataGridView _gridExch;
        private ListBox _listWarn;
        private Panel _gridPanel;
        private Button _btnDesign;
        private Label _lblNetSummary;
        private PinchDesign _design;
        private HenLayoutModel _henLayout;    // Сп1: кэш модели сетчатой (единый layout-движок)

        private void BuildNetTab(TabPage tab)
        {
            var top = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.LeftToRight,
                Padding = new Padding(8),
                BackColor = PanelColor
            };
            _btnDesign = Btn("Синтезировать сеть", () => DoDesign());
            _btnDesign.Width = 170;
            top.Controls.Add(_btnDesign);
            var btnOpt = Btn("Оптимизировать", () => DoOptimize());
            btnOpt.Width = 150;
            top.Controls.Add(btnOpt);
            // v32 (п.4, п.5): сетчатая в отдельном окне (зум/весь экран/PDF) и отчёт по пинчу
            _btnGridWindow = Btn("Сетчатая в окне…", () => OpenGridWindow());
            _btnGridWindow.Width = 150;
            top.Controls.Add(_btnGridWindow);
            _btnPinchReport = Btn("Отчёт по пинчу…", () => SavePinchReport());
            _btnPinchReport.Width = 155;
            top.Controls.Add(_btnPinchReport);
            _lblNetSummary = new Label
            {
                Text = "Синтез по пинч-правилам CP; оптимизация: merge-ходы + локальный поиск с запретом пар; оценка TAC.",
                AutoSize = true,
                Margin = new Padding(8, 14, 4, 0),
                ForeColor = Color.FromArgb(150, 160, 175)
            };
            top.Controls.Add(_lblNetSummary);

            _gridPanel = new Panel { Dock = DockStyle.Left, Width = 430, BackColor = Color.FromArgb(24, 27, 34) };
            // Сп1: inline-сетчатая делегирует единому рендереру (эскиз TASK_5, листинг 3.6).
            // Геометрии здесь нет: модель — в _henLayout, масштаб — только HenTransforms.
            _gridPanel.Paint += (s, e) =>
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                e.Graphics.Clear(HenPalette.Back(true));
                if (_henLayout == null || !_henLayout.Valid)
                {
                    using (var f = new Font("Segoe UI", 10f))
                        e.Graphics.DrawString("Синтезируйте сеть: сначала таргетинг, затем «Синтезировать сеть».",
                            f, Brushes.Gray, 16, 16);
                    return;
                }
                var t = HenTransforms.Fit(_henLayout, new RectangleF(0, 0, _gridPanel.Width, _gridPanel.Height),
                    HenViewOptions.Default);
                var scene = HenGridRenderer.BuildScene(_henLayout, t, HenViewOptions.Default, true);
                HenGridRenderer.Draw(e.Graphics, scene);
            };
            _gridPanel.Resize += (s, e) => _gridPanel.Invalidate();

            var right = new Panel { Dock = DockStyle.Fill, BackColor = BgColor, Padding = new Padding(6) };
            _listWarn = new ListBox
            {
                Dock = DockStyle.Bottom,
                Height = 120,
                BackColor = Color.FromArgb(35, 39, 47),
                ForeColor = Color.FromArgb(255, 200, 120),
                BorderStyle = BorderStyle.FixedSingle
            };
            _gridExch = new DataGridView
            {
                Dock = DockStyle.Fill,
                BackgroundColor = BgColor,
                GridColor = GridColor,
                EnableHeadersVisualStyles = false,
                ColumnHeadersDefaultCellStyle = { BackColor = PanelColor, ForeColor = TextColor },
                DefaultCellStyle = { BackColor = Color.FromArgb(35, 39, 47), ForeColor = TextColor },
                RowHeadersVisible = false,
                ReadOnly = true,
                AllowUserToAddRows = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill
            };
            foreach (var (n, h) in new[] { ("reg", "Область"), ("hot", "Горячая"), ("cold", "Холодная"), ("q", "Q, кВт"), ("ht", "Г: вх→вых"), ("ct", "Х: вх→вых") })
                _gridExch.Columns.Add(new DataGridViewTextBoxColumn { Name = n, HeaderText = h, ReadOnly = true });

            right.Controls.Add(_gridExch);
            right.Controls.Add(_listWarn);

            tab.Controls.Add(right);
            tab.Controls.Add(_gridPanel);
            tab.Controls.Add(top);
        }

        private void DoDesign()
        {
            if (_result == null || !_result.Valid)
            {
                MessageBox.Show(this, "Сначала рассчитайте таргетинг на вкладке «Таргетинг».", "Пинч-анализ", MessageBoxButtons.OK, MessageBoxIcon.Information);
                _tabs.SelectedIndex = 1;
                return;
            }
            SyncFromGrid();
            _result = PinchEngine.Target(_streams, (double)_numDT.Value);
            _design = PinchEngine.Design(_result, _streams);
            _design = PinchEngine.MergePass(_design);
            FillNetTables($"Аппаратов: {_design.Exchangers.Count}; утилит: {_design.Utilities.Count}; предупреждений: {_design.Warnings.Count}");
        }

        private void DoOptimize()
        {
            // Потоки могли правиться в гриде без нажатия «Рассчитать» — пересобираем
            // таргетинг и сеть из текущего состояния грида (иначе оптимизировали бы
            // устаревшие _result/_design). DoDesign сам делает SyncFromGrid + Target.
            DoDesign();
            if (_design == null || !_design.Valid) return;
            int unitsBefore = PinchEngine.UnitCount(_design);
            double tacBefore = 0; bool tacBeforeOk = false;
            var ecB = PinchEngine.EvaluateTAC(_design);
            if (ecB.Valid) { tacBefore = ecB.TAC; tacBeforeOk = true; }

            var opt = PinchEngine.Optimize(_result, _streams, _design);
            int unitsAfter = PinchEngine.UnitCount(opt);
            var ecA = PinchEngine.EvaluateTAC(opt);
            _design = opt;
            string tacTxt;
            if (ecA.Valid && tacBeforeOk)
                tacTxt = $"; TAC: {tacBefore:0}→{ecA.TAC:0} $/год (S={ecA.TotalAreaM2:0} м²)";
            else if (ecA.Valid) tacTxt = $"; TAC: {ecA.TAC:0} $/год";
            else tacTxt = "; TAC: не оценена (" + ecA.Error + ")";
            FillNetTables($"Аппаратов: {unitsBefore}→{unitsAfter}; утилит: {_design.Utilities.Count}{tacTxt}");
        }

        private void FillNetTables(string summary)
        {
            _gridExch.Rows.Clear();
            foreach (var ex in _design.Exchangers)
            {
                string hl = _design.BranchLabels.TryGetValue(ex.HotBranchId, out var a) ? a : ex.HotLabel;
                string cl = _design.BranchLabels.TryGetValue(ex.ColdBranchId, out var b) ? b : ex.ColdLabel;
                _gridExch.Rows.Add(ex.AbovePinch ? "над пинчем" : "под пинчем",
                    hl, cl, ex.DutyKW.ToString("0.#"),
                    $"{ex.ThIn:0.#}→{ex.ThOut:0.#}", $"{ex.TcIn:0.#}→{ex.TcOut:0.#}");
            }
            _listWarn.Items.Clear();
            foreach (var w in _design.Warnings) _listWarn.Items.Add(w);
            _listWarn.Items.Add("Циклов в сети: " + PinchEngine.LoopCount(_design));
            _lblNetSummary.Text = summary;
            _henLayout = HenLayoutBuilder.Build(_design, _result);   // Сп1: пересборка кэша модели сетчатой
            _gridPanel.Invalidate();
        }

        // ====================== v32: сетчатая в отдельном окне и отчёт ======================
        // Сп3 (TASK_13, Р-18): сетчатая остаётся отдельным окном; метод публичный — вызов из
        // вкладки «Пинч» и меню главного окна (студия встроена, окно — докируемый режим).
        public void OpenGridWindow()
        {
            if (_design == null || !_design.Valid)
            {
                MessageBox.Show(this, "Сначала синтезируйте сеть (кнопка «Синтезировать сеть»).", "Сетчатая диаграмма", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            DoDesign(); // v44 (аудит 2.11): потоки могли правиться в гриде — строим сетку по актуальным
            var w = new PinchGridWindow(_design, _result);
            w.Show(this);
        }

        private void SavePinchReport()
        {
            if (_result == null || !_result.Valid)
            {
                MessageBox.Show(this, "Сначала рассчитайте таргетинг на вкладке «Таргетинг».", "Отчёт по пинчу", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            DoDesign(); // v44 (аудит 2.11): SyncFromGrid + пересчёт таргетинга/синтеза — отчёт по актуальным потокам
            Bitmap gridImage = null;
            try
            {
                // Сп1 (Б4): растр сетчатой для отчёта — напрямую через единый рендерер,
                // светлая тема (v38), фикс. канва 1600×1000; без создания скрытого окна.
                if (_design != null && _design.Valid)
                    gridImage = HenGridRenderer.RenderBitmap(_henLayout, 1600, 1000, false);
            }
            catch { gridImage = null; }
            try
            {
                using (var sfd = new SaveFileDialog
                {
                    Filter = "Word (DOCX)|*.docx",
                    FileName = "pinch_report_" + DateTime.Now.ToString("yyyyMMdd_HHmm") + ".docx"
                })
                {
                    if (ThemeManager.ShowDialogFade(sfd, this) != DialogResult.OK) return;
                    double hours = _numHours == null ? 8000 : (double)_numHours.Value;
                    var espPair = ComputeEsp(_result, _streams, hours);
                    if (espPair.Item2 != null)
                        PinchReport.Write(sfd.FileName, _result, _streams, _design, gridImage, hours, 0, espPair.Item2);
                    else
                        PinchReport.Write(sfd.FileName, _result, _streams, _design, gridImage, hours, espPair.Item1, "ok");
                    MessageBox.Show(this, "Отчёт сохранён:\n" + sfd.FileName, "Отчёт по пинчу", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
            finally { if (gridImage != null) gridImage.Dispose(); }
        }

        private void SaveKliche()
        {
            SyncFromGrid();
            try
            {
                using (var sfd = new SaveFileDialog
                {
                    Filter = "Excel (XLSX)|*.xlsx",
                    FileName = "pinch_streams_" + DateTime.Now.ToString("yyyyMMdd") + ".xlsx"
                })
                {
                    if (ThemeManager.ShowDialogFade(sfd, this) != DialogResult.OK) return;
                    // Сп2-эт3 (TASK_11, В-2): в кейс ВСЕГДА включается лист «Маппинг» (пустой — если маппинга нет)
                    File.WriteAllBytes(sfd.FileName, PinchKliche.BuildXlsx(_streams, (double)_numHours.Value, "Пинч-анализ — клешё потоков", _pinchMapping));
                    MessageBox.Show(this, "Клешё сохранён:\n" + sfd.FileName + "\n\nЗаполните утилиты (название, цена, факт нагрузка) и загрузите обратно кнопкой «Загрузить из клешё…».", "Клешё → Excel", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Не удалось сохранить клешё:\n" + ex.Message, "Клешё → Excel", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void LoadKliche()
        {
            try
            {
                using (var ofd = new OpenFileDialog { Filter = "Excel (XLSX)|*.xlsx" })
                {
                    if (ThemeManager.ShowDialogFade(ofd, this) != DialogResult.OK) return;
                    var parsed = PinchKliche.ParseXlsx(File.ReadAllBytes(ofd.FileName), out var klicheMapping);
                    if (parsed.streams.Count == 0)
                    {
                        MessageBox.Show(this, "В клешё не найдено ни одного потока.\n" + string.Join("\n", parsed.warnings.Take(3)), "Загрузка клешё", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }
                    _streams.Clear();
                    _streams.AddRange(parsed.streams);
                    SyncToGrid();
                    if (_numHours != null) _numHours.Value = Math.Max(_numHours.Minimum, Math.Min(_numHours.Maximum, (decimal)parsed.hoursPerYear));

                    // Сп2-эт3 (TASK_11, В-1): кейс может нести маппинг — применяется только если
                    // маппинг проекта пуст; таблица заменена потоками кейса, конфликтов имён нет (Р-14)
                    var mapWarnings = new List<string>();
                    var applied = PinchKlicheMapping.Apply(_pinchMapping, klicheMapping, mapWarnings);
                    if (!ReferenceEquals(applied, _pinchMapping)) _pinchMapping = applied;
                    parsed.warnings.AddRange(mapWarnings);
                    MessageBox.Show(this, $"Загружено потоков: {parsed.streams.Count}." + (parsed.warnings.Count > 0 ? "\nПредупреждения:\n• " + string.Join("\n• ", parsed.warnings.Take(4)) : ""), "Загрузка клешё", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Не удалось загрузить клешё:\n" + ex.Message, "Загрузка клешё", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        // Сп1: inline-рендер сетчатой (GridPaint/DrawRegion/pinchLabel) удалён —
        // вкладка «Сеть» делегирует единому рендереру HenGridRenderer (подписка в BuildNetTab).

        // ============================ Вкладка «Потоки» ============================
        private void BuildStreamsTab(TabPage tab)
        {
            var buttons = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.LeftToRight,
                Padding = new Padding(8, 8, 8, 4),
                BackColor = PanelColor
            };
            buttons.Controls.Add(Btn("＋ Поток", () => AddStream()));
            buttons.Controls.Add(Btn("Удалить выбранный", () => DeleteSelected()));
            buttons.Controls.Add(Btn("Демо-пример", () => LoadDemo()));
            var btnImport = Btn("Из расчёта схемы", () => RunImportWizard());
            btnImport.Width = 170;
            buttons.Controls.Add(btnImport);
            // v32 (п.4): Excel-клешё — генерация и загрузка
            _btnKliche = Btn("Клешё → Excel…", () => SaveKliche());
            _btnKliche.Width = 150;
            _tips.SetToolTip(_btnKliche, "Сохранить кейс в Excel. В кейс включается текущий маппинг импорта (лист «Маппинг»).");   // Сп2-эт3 (У4)
            buttons.Controls.Add(_btnKliche);
            _btnLoadKliche = Btn("Загрузить из клешё…", () => LoadKliche());
            _btnLoadKliche.Width = 175;
            buttons.Controls.Add(_btnLoadKliche);
            buttons.Controls.Add(new Label { Text = "Часов/год:", AutoSize = true, ForeColor = TextColor, Margin = new Padding(10, 10, 2, 0) });
            _numHours = new NumericUpDown { Minimum = 0, Maximum = 8760, DecimalPlaces = 0, Increment = 100, Value = 8000, Width = 72, Margin = new Padding(0, 9, 8, 0) };
            buttons.Controls.Add(_numHours);

            _gridStreams = new DataGridView
            {
                Dock = DockStyle.Fill,
                BackgroundColor = BgColor,
                GridColor = GridColor,
                BorderStyle = BorderStyle.None,
                EnableHeadersVisualStyles = false,
                ColumnHeadersDefaultCellStyle = { BackColor = PanelColor, ForeColor = TextColor },
                DefaultCellStyle = { BackColor = Color.FromArgb(35, 39, 47), ForeColor = TextColor, SelectionBackColor = Color.FromArgb(0, 110, 100) },
                RowHeadersVisible = false,
                AutoGenerateColumns = false,
                AllowUserToAddRows = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                MultiSelect = false
            };
            _gridStreams.Columns.Add(Col("name", "Название", 150, false));
            var cType = new DataGridViewComboBoxColumn { Name = "type", HeaderText = "Тип", Width = 90, FlatStyle = FlatStyle.Flat };
            cType.Items.AddRange(new object[] { "Горячий", "Холодный" });
            _gridStreams.Columns.Add(cType);
            _gridStreams.Columns.Add(Col("ts", "T нач, °C", 80, true));
            _gridStreams.Columns.Add(Col("tt", "T кон, °C", 80, true));
            _gridStreams.Columns.Add(Col("cp", "m·cp, кВт/К", 95, true));
            var cEn = new DataGridViewCheckBoxColumn { Name = "en", HeaderText = "Вкл", Width = 44 };
            _gridStreams.Columns.Add(cEn);
            // v32 (п.6): данные утилит — имя, цена и фактическая нагрузка
            _gridStreams.Columns.Add(Col("util", "Утилита", 110, false));
            _gridStreams.Columns.Add(Col("uprice", "Цена, руб/кВт·ч", 105, true));
            _gridStreams.Columns.Add(Col("ufact", "Факт нагрузка, кВт", 125, true));
            _gridStreams.Columns.Add(Col("note", "Примечание", 170, false));

            _gridStreams.CellValueChanged += (s, e) => SyncFromGrid();
            _gridStreams.CurrentCellDirtyStateChanged += (s, e) => { if (_gridStreams.IsCurrentCellDirty) _gridStreams.CommitEdit(DataGridViewDataErrorContexts.Commit); };

            var hint = new Label
            {
                Dock = DockStyle.Bottom,
                Height = 56,
                Text = "Горячий поток отдаёт тепло: T нач > T кон. Холодный принимает: T нач < T кон.\r\nm·cp — расход · теплоёмкость [кВт/К]: мощность нагрева/охлаждения на градус.",
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(10, 4, 4, 4),
                ForeColor = Color.FromArgb(150, 160, 175)
            };

            tab.Controls.Add(_gridStreams);
            tab.Controls.Add(buttons);
            tab.Controls.Add(hint);
        }

        private static DataGridViewTextBoxColumn Col(string name, string header, int width, bool numeric)
        {
            return new DataGridViewTextBoxColumn
            {
                Name = name,
                HeaderText = header,
                Width = width,
                ValueType = numeric ? typeof(double) : typeof(string)
            };
        }

        private static Button Btn(string text, Action onClick)
        {
            var b = new Button
            {
                Text = text,
                Width = 150,
                Height = 32,
                FlatStyle = FlatStyle.Flat,
                BackColor = AccentColor,
                ForeColor = Color.White,
                Cursor = Cursors.Hand
            };
            b.FlatAppearance.BorderSize = 0;
            b.Click += (s, e) => onClick();
            return b;
        }

        private void AddStream()
        {
            _streams.Add(new PinchStream { Name = "Поток " + (_streams.Count + 1), IsHot = true, Ts = 120, Tt = 60, CpKW = 10 });
            SyncToGrid();
        }

        private void DeleteSelected()
        {
            if (_gridStreams.CurrentRow == null || _gridStreams.CurrentRow.Index < 0) return;
            int idx = _gridStreams.CurrentRow.Index;
            if (idx < _streams.Count) { _streams.RemoveAt(idx); SyncToGrid(); }
        }

        private void LoadDemo()
        {
            _streams.Clear();
            // Учебный пример: два горячих, один холодный; пинч при ΔTmin = 20: 100/80 °C
            _streams.Add(new PinchStream { Name = "Г1 (реактор вых.)", IsHot = true, Ts = 150, Tt = 60, CpKW = 2, Note = "пример" });
            _streams.Add(new PinchStream { Name = "Г2 (дистиллят)", IsHot = true, Ts = 100, Tt = 40, CpKW = 1, Note = "пример" });
            _streams.Add(new PinchStream { Name = "Х1 (сырьё)", IsHot = false, Ts = 40, Tt = 120, CpKW = 3, Note = "пример" });
            SyncToGrid();
            _numDT.Value = 20;
            Calculate();
        }

        /// <summary>
        /// Сп2 (TASK_10, Р-16): трёхшаговый мастер импорта вместо прямого импорта:
        /// шаг 1 — файл сцены (JSON) и опционально кейс-файл (Kliche); шаг 2 — сопоставление
        /// потоков сцены потокам пинча (отображение, подтверждение, полнота); шаг 3 — карточка
        /// целей (шкала «в норме / 5–10% / >10%», цвет ячейки + текст, WCAG AA). Логика —
        /// PinchImportModel.cs, форма — PinchImportWizard.cs; формулы потоков — перенос
        /// ImportFromScene r46 (математика без изменений).
        /// </summary>
        private void RunImportWizard()
        {
            using (var wiz = new PinchImportWizard(_pinchMapping, ProjectSerializer.LastFile49, (double)_numDT.Value, _streams))
            {
                if (ThemeManager.ShowDialogFade(wiz, this) != DialogResult.OK) return;
                foreach (var st in wiz.Imported)   // Р-5: совпавшие по имени — обновляются, прочие добавляются
                {
                    int i = _streams.FindIndex(s => s.Name == st.Name);
                    if (i >= 0) _streams[i] = st; else _streams.Add(st);
                }
                _pinchMapping = wiz.Mapping;
                if (wiz.HasKliche)
                {
                    decimal h = (decimal)wiz.KlicheHours;
                    if (h < _numHours.Minimum) h = _numHours.Minimum;
                    if (h > _numHours.Maximum) h = _numHours.Maximum;
                    _numHours.Value = h;
                }
                SyncToGrid();
                Calculate();
            }
        }

        private void SyncToGrid()
        {
            _gridStreams.Rows.Clear();
            foreach (var st in _streams)
                _gridStreams.Rows.Add(st.Name, st.IsHot ? "Горячий" : "Холодный", st.Ts, st.Tt, st.CpKW, st.Enabled,
                    st.UtilityName ?? "",
                    double.IsNaN(st.UtilityCostRubKwh) ? "" : st.UtilityCostRubKwh.ToString("0.#####"),
                    double.IsNaN(st.UtilityFactKW) ? "" : st.UtilityFactKW.ToString("0.#"),
                    st.Note);
        }

        private void SyncFromGrid()
        {
            var list = new List<PinchStream>();
            foreach (DataGridViewRow row in _gridStreams.Rows)
            {
                if (row.IsNewRow) continue;
                var st = new PinchStream
                {
                    Name = ConvStr(row.Cells["name"].Value, "Поток"),
                    IsHot = ConvStr(row.Cells["type"].Value, "Горячий") == "Горячий",
                    Ts = ConvD(row.Cells["ts"].Value, 0),
                    Tt = ConvD(row.Cells["tt"].Value, 0),
                    CpKW = ConvD(row.Cells["cp"].Value, 0),
                    Enabled = row.Cells["en"].Value == null ? true : (bool)row.Cells["en"].Value,
                    Note = ConvStr(row.Cells["note"].Value, "")
                };
                st.UtilityName = ConvStr(row.Cells["util"].Value, "");
                {
                    string pv = ConvStr(row.Cells["uprice"].Value, "").Trim();
                    if (pv.Length > 0 && double.TryParse(pv.Replace(",", ".").Replace(" ", ""), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double pd) && pd > 0) st.UtilityCostRubKwh = pd; else st.UtilityCostRubKwh = double.NaN;
                }
                {
                    string pv = ConvStr(row.Cells["ufact"].Value, "").Trim();
                    if (pv.Length > 0 && double.TryParse(pv.Replace(",", ".").Replace(" ", ""), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double pd) && pd > 0) st.UtilityFactKW = pd; else st.UtilityFactKW = double.NaN;
                }
                if (st.Name.Trim().Length == 0) st.Name = "Поток " + (list.Count + 1);
                list.Add(st);
            }
            _streams.Clear();
            _streams.AddRange(list);
        }

        private static string ConvStr(object v, string def) { try { return v == null ? def : v.ToString(); } catch { return def; } }
        private static double ConvD(object v, double def) { try { return v == null ? def : Convert.ToDouble(v); } catch { return def; } }

        // =========================== Вкладка «Таргетинг» ===========================
        private void BuildTargetTab(TabPage tab)
        {
            var top = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.LeftToRight,
                Padding = new Padding(8),
                BackColor = PanelColor
            };
            top.Controls.Add(new Label { Text = "ΔTmin, °C:", AutoSize = true, Margin = new Padding(4, 12, 4, 0), ForeColor = TextColor });
            _numDT = new NumericUpDown { Minimum = 0.5m, Maximum = 200m, DecimalPlaces = 1, Increment = 1m, Value = 10m, Width = 70, Margin = new Padding(2, 9, 8, 0) };
            top.Controls.Add(_numDT);
            _btnCalc = Btn("Рассчитать", () => Calculate());
            _btnCalc.Width = 130;
            top.Controls.Add(_btnCalc);
            _btnScan = Btn("Скан ΔTmin", () => DoScan());
            _btnScan.Width = 130;
            top.Controls.Add(_btnScan);
            _chkAxes = new CheckBox { Text = "Фактические оси", AutoSize = true, ForeColor = TextColor, Margin = new Padding(10, 10, 2, 0), Checked = false };
            _chkAxes.CheckedChanged += (s, e) => { _axesShifted = !_chkAxes.Checked; _plotPanel.Invalidate(); };
            top.Controls.Add(_chkAxes);

            var resPanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 56,
                FlowDirection = FlowDirection.LeftToRight,
                Padding = new Padding(8, 0, 8, 4),
                BackColor = PanelColor
            };
            _lblQH = ResLabel("Q_нагр (утилита): —");
            _lblQC = ResLabel("Q_охл (утилита): —");
            _lblPinch = ResLabel("Пинч: —");
            _lblRec = ResLabel("Рекуперация макс: —");
            resPanel.Controls.Add(_lblQH);
            resPanel.Controls.Add(_lblQC);
            resPanel.Controls.Add(_lblPinch);
            resPanel.Controls.Add(_lblRec);

            // v32 (п.6): крупная индикация ЭСП с предупреждением о причинах «не рассчитан»
            var espPanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Top, Height = 64, FlowDirection = FlowDirection.LeftToRight,
                Padding = new Padding(8, 2, 8, 2), BackColor = PanelColor
            };
            var espTitle = new Label { Text = "ЭСП:", AutoSize = true, Font = new Font("Segoe UI", 13f, FontStyle.Bold), ForeColor = AccentColor, Margin = new Padding(6, 13, 8, 0) };
            _lblEsp = new Label { Text = "не рассчитан", AutoSize = true, Font = new Font("Segoe UI", 13f, FontStyle.Bold), ForeColor = TextColor, Margin = new Padding(0, 13, 12, 0) };
            _lblEspNote = new Label { Text = "Задайте на вкладке «Потоки» цены и фактические нагрузки утилит.", AutoSize = true, Font = new Font("Segoe UI", 8.5f), ForeColor = Color.FromArgb(255, 170, 90), Margin = new Padding(0, 21, 0, 0) };
            espPanel.Controls.Add(espTitle);
            espPanel.Controls.Add(_lblEsp);
            espPanel.Controls.Add(_lblEspNote);

            _plotPanel = new Panel
            {
                Dock = DockStyle.Left,
                Width = 380,
                BackColor = Color.FromArgb(24, 27, 34)
            };
            _plotPanel.Paint += PlotPaint;

            var right = new Panel { Dock = DockStyle.Fill, BackColor = BgColor, Padding = new Padding(6) };
            _gridIntervals = new DataGridView
            {
                Dock = DockStyle.Fill,
                BackgroundColor = BgColor,
                GridColor = GridColor,
                EnableHeadersVisualStyles = false,
                ColumnHeadersDefaultCellStyle = { BackColor = PanelColor, ForeColor = TextColor },
                DefaultCellStyle = { BackColor = Color.FromArgb(35, 39, 47), ForeColor = TextColor },
                RowHeadersVisible = false,
                ReadOnly = true,
                AllowUserToAddRows = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill
            };
            foreach (var (n, h) in new[] { ("thi", "T сдв верх"), ("tlo", "T сдв низ"), ("hcp", "ΣCP гор"), ("ccp", "ΣCP хол"), ("dh", "ΔH"), ("cin", "Каскад вх"), ("cout", "Каскад вых") })
                _gridIntervals.Columns.Add(new DataGridViewTextBoxColumn { Name = n, HeaderText = h, ReadOnly = true });
            _gridIntervals.Columns["dh"].DefaultCellStyle.ForeColor = Color.FromArgb(255, 190, 120);

            _gridScan = new DataGridView
            {
                Dock = DockStyle.Bottom,
                Height = 130,
                BackgroundColor = BgColor,
                GridColor = GridColor,
                EnableHeadersVisualStyles = false,
                ColumnHeadersDefaultCellStyle = { BackColor = PanelColor, ForeColor = TextColor },
                DefaultCellStyle = { BackColor = Color.FromArgb(35, 39, 47), ForeColor = TextColor },
                RowHeadersVisible = false,
                ReadOnly = true,
                AllowUserToAddRows = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill
            };
            foreach (var (n, h) in new[] { ("dt", "ΔTmin"), ("qh", "Q_нагр"), ("qc", "Q_охл"), ("pinch", "Пинч гор/хол") })
                _gridScan.Columns.Add(new DataGridViewTextBoxColumn { Name = n, HeaderText = h, ReadOnly = true });

            right.Controls.Add(_gridIntervals);
            right.Controls.Add(_gridScan);

            tab.Controls.Add(right);
            tab.Controls.Add(_plotPanel);
            tab.Controls.Add(espPanel);
            tab.Controls.Add(resPanel);
            tab.Controls.Add(top);

            _plotPanel.Resize += (s, e) => _plotPanel.Invalidate();
        }

        private static Label ResLabel(string text)
        {
            return new Label
            {
                Text = text,
                AutoSize = true,
                Font = new Font("Consolas", 10f, FontStyle.Bold),
                ForeColor = TextColor,
                Margin = new Padding(6, 8, 6, 0)
            };
        }

        private void Calculate()
        {
            SyncFromGrid();
            _result = PinchEngine.Target(_streams, (double)_numDT.Value);
            if (!_result.Valid)
            {
                MessageBox.Show(this, _result.Error, "Пинч-анализ", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                _result = null;
                _gridIntervals.Rows.Clear();
                _plotPanel.Invalidate();
                return;
            }
            _lblQH.Text = $"Q_нагр (утилита): {_result.QHmin:0.#} кВт";
            _lblQC.Text = $"Q_охл (утилита): {_result.QCmin:0.#} кВт";
            _lblPinch.Text = double.IsNaN(_result.PinchHot)
                ? "Пинч: нет (пороговая задача)"
                : $"Пинч: горячая {_result.PinchHot:0.#}°C / холодная {_result.PinchCold:0.#}°C";
            _lblRec.Text = $"Рекуперация макс: {_result.RecoveryMax:0.#} кВт ({(_result.TotalHotDuty > 0 ? 100.0 * _result.RecoveryMax / _result.TotalHotDuty : 0):0}%)";
            UpdateEsp();

            _gridIntervals.Rows.Clear();
            foreach (var iv in _result.Intervals)
                _gridIntervals.Rows.Add(iv.THi.ToString("0.#"), iv.TLo.ToString("0.#"),
                    iv.HotCP.ToString("0.###"), iv.ColdCP.ToString("0.###"),
                    iv.DeltaH.ToString("0.#"), iv.CascIn.ToString("0.#"), iv.CascOut.ToString("0.#"));
            _plotPanel.Invalidate();
        }

        // === v32 (п.6): ЭСП — энергосберегающий потенциал ===
        private void UpdateEsp()
        {
            SyncFromGrid();
            if (_result == null || !_result.Valid)
            {
                _lblEsp.Text = "не рассчитан";
                _lblEsp.ForeColor = Color.FromArgb(200, 200, 205);
                _lblEspNote.Text = "Сначала выполните таргетинг (кнопка «Рассчитать»).";
                return;
            }
            double hours = _numHours == null ? 8000 : (double)_numHours.Value;
            var (esp, note) = ComputeEsp(_result, _streams, hours);
            if (!string.IsNullOrEmpty(note))
            {
                _lblEsp.Text = "не рассчитан";
                _lblEsp.ForeColor = Color.FromArgb(255, 140, 60);
                _lblEspNote.Text = note;
                return;
            }
            _lblEsp.Text = esp >= 1e6 ? (esp / 1e6).ToString("0.#") + " млн руб/год" : esp.ToString("N0") + " руб/год";
            _lblEsp.ForeColor = Color.FromArgb(60, 220, 140);
            _lblEspNote.Text = "при " + hours.ToString("0") + " ч/год; если фактическая нагрузка утилит уже на таргет-минимуме — ЭСП = 0.";
        }

        /// <summary>ЭСП: экономия от приведения потребления утилит к таргет-минимуму.
        /// Возвращает (руб/год, причина_«не_рассчитан»; null — данные есть).</summary>
        private static Tuple<double, string> ComputeEsp(PinchResult r, List<PinchStream> streams, double hoursPerYear)
        {
            if (r == null || !r.Valid) return Tuple.Create(0.0, "Таргетинг не выполнен.");
            if (hoursPerYear <= 0) return Tuple.Create(0.0, "Часов работы в год = 0 — задайте на вкладке «Потоки».");
            bool anyFact = false, missingPrice = false;
            foreach (var st in streams.Where(s => s.Enabled))
            {
                if (double.IsNaN(st.UtilityFactKW) || st.UtilityFactKW <= 0) continue;
                anyFact = true;
                if (double.IsNaN(st.UtilityCostRubKwh) || st.UtilityCostRubKwh <= 0) missingPrice = true;
            }
            if (!anyFact) return Tuple.Create(0.0, "Не заданы фактические нагрузки утилит (вкладка «Потоки», колонка «Факт нагрузка»).");
            if (missingPrice) return Tuple.Create(0.0, "Не задана цена утилиты хотя бы для одного потока с нагрузкой (колонка «Цена, руб/кВт·ч»).");

            double factHotUtil = 0, factColdUtil = 0, costHot = 0, costCold = 0;
            foreach (var st in streams.Where(s => s.Enabled))
            {
                if (double.IsNaN(st.UtilityFactKW) || st.UtilityFactKW <= 0) continue;
                if (double.IsNaN(st.UtilityCostRubKwh)) continue;
                if (st.IsHot) { factColdUtil += st.UtilityFactKW; costCold += st.UtilityFactKW * st.UtilityCostRubKwh; }
                else { factHotUtil += st.UtilityFactKW; costHot += st.UtilityFactKW * st.UtilityCostRubKwh; }
            }
            double saveHot = Math.Max(0, factHotUtil - r.QHmin) * hoursPerYear;
            double saveCold = Math.Max(0, factColdUtil - r.QCmin) * hoursPerYear;
            double priceHot = factHotUtil > 0 ? costHot / factHotUtil : 0;
            double priceCold = factColdUtil > 0 ? costCold / factColdUtil : 0;
            double esp = saveHot * priceHot + saveCold * priceCold;
            return Tuple.Create<double, string>(esp, null);
        }

        private void DoScan()
        {
            SyncFromGrid();
            var scan = PinchEngine.ScanDTmin(_streams, 2, 60, 30);
            _gridScan.Rows.Clear();
            foreach (var r in scan)
            {
                if (!r.Valid) continue;
                string pinch = double.IsNaN(r.PinchHot) ? "—" : $"{r.PinchHot:0.#} / {r.PinchCold:0.#}";
                _gridScan.Rows.Add(r.DTmin.ToString("0.#"), r.QHmin.ToString("0.#"), r.QCmin.ToString("0.#"), pinch);
            }
        }

        // ====================== Композитные кривые (GDI) ======================
        private void PlotPaint(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.FromArgb(24, 27, 34));
            if (_result == null || !_result.Valid || _result.HotCompT.Count < 2)
            {
                using (var f = new Font("Segoe UI", 10f))
                    g.DrawString("Введите потоки на вкладке «Потоки» и нажмите «Рассчитать».", f, Brushes.Gray, 20, 20);
                return;
            }

            int L = 54, R = 18, T = 26, B = 34;
            var area = new Rectangle(L, T, Math.Max(10, _plotPanel.Width - L - R), Math.Max(10, _plotPanel.Height - T - B));

            double hMin = Math.Min(_result.HotCompH.Min(), _result.ColdCompH.Min() + _result.CompOffset);
            double hMax = Math.Max(_result.HotCompH.Max(), _result.ColdCompH.Max() + _result.CompOffset);
            double tMin = _result.HotCompT.Min(); double tMax = _result.HotCompT.Max();
            if (!_axesShifted) { tMin -= _result.DTmin / 2.0; tMax += _result.DTmin / 2.0; }
            if (tMax - tMin < 1) tMax = tMin + 1;
            if (hMax - hMin < 1) hMax = hMin + 1;

            double spanH = hMax - hMin;
            hMin -= spanH * 0.05; hMax += spanH * 0.05;

            Func<double, double> xOf = h => area.Left + (h - hMin) / (hMax - hMin) * area.Width;
            Func<double, double> yOf = t => area.Bottom - (t - tMin) / (tMax - tMin) * area.Height;

            // Сетка
            using (var pen = new Pen(Color.FromArgb(45, 52, 62), 1f))
            {
                for (int i = 0; i <= 5; i++)
                {
                    int y = area.Top + area.Height * i / 5;
                    g.DrawLine(pen, area.Left, y, area.Right, y);
                    int x = area.Left + area.Width * i / 5;
                    g.DrawLine(pen, x, area.Top, x, area.Bottom);
                }
            }

            // Оси
            using (var pen = new Pen(Color.FromArgb(120, 130, 145), 1.6f))
            {
                g.DrawLine(pen, area.Left, area.Top, area.Left, area.Bottom);
                g.DrawLine(pen, area.Left, area.Bottom, area.Right, area.Bottom);
            }
            using (var f = new Font("Segoe UI", 8f))
            {
                g.DrawString("H, кВт", f, Brushes.Gray, area.Left + 4, area.Bottom + 4);
                g.DrawString("T сдв, °C", f, Brushes.Gray, 6, area.Top - 2);
            }
            using (var fNote = new Font("Segoe UI", 7.5f))
                g.DrawString(_axesShifted
                    ? "Оси сдвинутые: горячая −ΔTmin/2, холодная +ΔTmin/2; касание в пинче — норма; зазор у верхнего края = QHmin, у нижнего = QCmin."
                    : "Оси фактические: зазор между кривыми в пинче = ΔTmin; пересечение кривых означало бы нарушение ΔTmin.",
                    fNote, Brushes.Gray, area.Left + 60, area.Bottom + 4);

            // Горячая композитная кривая
            if (_result.HotCompT.Count > 1)
            {
                var pts = new List<PointF>();
                for (int i = 0; i < _result.HotCompT.Count; i++)
                    pts.Add(new PointF((float)xOf(_result.HotCompH[i]), (float)yOf(_result.HotCompT[i] + (_axesShifted ? 0 : _result.DTmin / 2.0))));
                using (var pen = new Pen(HotColor, 2.6f)) g.DrawLines(pen, pts.ToArray());
                foreach (var p in pts)
                    using (var br = new SolidBrush(HotColor)) g.FillEllipse(br, p.X - 2.5f, p.Y - 2.5f, 5, 5);
                // v58.9.71 (Дима Оформление-1): направление потоков — горячая кривая читается сверху вниз (охлаждение)
                DrawCurveArrows(g, pts, HotColor);
            }

            // Холодная композитная кривая (с выравниванием по пинчу)
            if (_result.ColdCompT.Count > 1)
            {
                var pts = new List<PointF>();
                for (int i = 0; i < _result.ColdCompT.Count; i++)
                    pts.Add(new PointF((float)xOf(_result.ColdCompH[i] + _result.CompOffset), (float)yOf(_result.ColdCompT[i] - (_axesShifted ? 0 : _result.DTmin / 2.0))));
                using (var pen = new Pen(ColdColor, 2.6f)) g.DrawLines(pen, pts.ToArray());
                foreach (var p in pts)
                    using (var br = new SolidBrush(ColdColor)) g.FillEllipse(br, p.X - 2.5f, p.Y - 2.5f, 5, 5);
                // v58.9.71 (Дима Оформление-1): направление потоков — холодная кривая читается снизу вверх (нагрев).
                // Точки хранятся по возрастанию T, поэтому рисуем стрелки по обратному порядку сегментов.
                var reversed = new List<PointF>(pts);
                reversed.Reverse();
                DrawCurveArrows(g, reversed, ColdColor);
            }

            // Пинч: сдвинутые оси — одна линия; фактические — две (пинч гор / пинч хол)
            if (!double.IsNaN(_result.PinchShifted))
            {
                if (_axesShifted)
                {
                    float py = (float)yOf(_result.PinchShifted);
                    using (var pen = new Pen(Color.FromArgb(255, 210, 80), 1.4f) { DashStyle = DashStyle.Dash })
                        g.DrawLine(pen, area.Left, py, area.Right, py);
                    using (var f = new Font("Segoe UI", 8f, FontStyle.Bold))
                        g.DrawString("пинч", f, new SolidBrush(Color.FromArgb(255, 210, 80)), area.Right - 46, py - 16);
                }
                else
                {
                    float pyH = (float)yOf(_result.PinchShifted + _result.DTmin / 2.0);
                    float pyC = (float)yOf(_result.PinchShifted - _result.DTmin / 2.0);
                    using (var pen = new Pen(Color.FromArgb(255, 210, 80), 1.4f) { DashStyle = DashStyle.Dash })
                    {
                        g.DrawLine(pen, area.Left, pyH, area.Right, pyH);
                        g.DrawLine(pen, area.Left, pyC, area.Right, pyC);
                    }
                    using (var f = new Font("Segoe UI", 8f, FontStyle.Bold))
                    {
                        g.DrawString("пинч гор", f, new SolidBrush(Color.FromArgb(255, 210, 80)), area.Right - 70, pyH - 16);
                        g.DrawString("пинч хол", f, new SolidBrush(Color.FromArgb(255, 210, 80)), area.Right - 70, pyC + 4);
                    }
                }
            }

            // Легенда
            using (var f = new Font("Segoe UI", 8.5f, FontStyle.Bold))
            {
                using (var pen = new Pen(HotColor, 3f)) { g.DrawLine(pen, area.Left + 8, area.Top + 10, area.Left + 34, area.Top + 10); }
                // v58.9.71 (Дима Оформление-1): в легенде указано направление каждой кривой — словами,
                // чтобы ось Y не инвертировать (низкие T остаются внизу, высокие вверху).
                g.DrawString("горячая ↓ охлаждается (сверху вниз)", f, new SolidBrush(HotColor), area.Left + 40, area.Top + 3);
                using (var pen = new Pen(ColdColor, 3f)) { g.DrawLine(pen, area.Left + 8, area.Top + 28, area.Left + 34, area.Top + 28); }
                g.DrawString("холодная ↑ нагревается (снизу вверх)", f, new SolidBrush(ColdColor), area.Left + 40, area.Top + 21);
            }
        }

        /// <summary>
        /// v58.9.71 (Дима Оформление-1): рисует стрелки направления вдоль ломаной композитной кривой.
        /// Нужен, чтобы направление движения потока читалось без инверсии оси Y (низкие T остаются внизу).
        /// Порядок точек задаёт направление: горячая передаётся по возрастанию T (сверху вниз),
        /// холодная — в обратном порядке (снизу вверх).
        /// </summary>
        /// <param name="g">Контекст отрисовки панели графика.</param>
        /// <param name="pts">Точки ломаной в порядке отрисовки стрелок; должно быть не менее двух.</param>
        /// <param name="color">Цвет стрелки — совпадает с цветом соответствующей кривой.</param>
        private static void DrawCurveArrows(Graphics g, List<PointF> pts, Color color)
        {
            if (pts == null || pts.Count < 2) return;
            // Три стрелки на равных долях длины ломаной — достаточно для чтения направления на любой форме кривой.
            double[] fractions = { 0.2, 0.5, 0.8 };
            foreach (var frac in fractions)
            {
                double target = TotalLength(pts) * frac;
                PointF from = pts[0], to = pts[pts.Count - 1];
                double acc = 0;
                for (int i = 0; i < pts.Count - 1; i++)
                {
                    double seg = Distance(pts[i], pts[i + 1]);
                    if (seg <= 0) continue;
                    if (acc + seg >= target)
                    {
                        // Стрелку центрируем по точке разреза, чтобы она не вылезала на соседние сегменты.
                        double t = (target - acc) / seg;
                        const double halfSpan = 0.15; // доля сегмента в каждую сторону от центра стрелки
                        double lo = Math.Max(0, t - halfSpan), hi = Math.Min(1, t + halfSpan);
                        from = Lerp(pts[i], pts[i + 1], lo);
                        to = Lerp(pts[i], pts[i + 1], hi);
                        break;
                    }
                    acc += seg;
                }
                using (var pen = new Pen(color, 2.2f) { EndCap = LineCap.ArrowAnchor })
                    g.DrawLine(pen, from, to);
            }
        }

        /// <summary>Длина ломаной в пикселях — база для равномерной расстановки стрелок.</summary>
        private static double TotalLength(List<PointF> pts)
        {
            double sum = 0;
            for (int i = 0; i < pts.Count - 1; i++) sum += Distance(pts[i], pts[i + 1]);
            return sum;
        }

        /// <summary>Расстояние между двумя точками в пикселях.</summary>
        private static double Distance(PointF a, PointF b)
        {
            double dx = a.X - b.X, dy = a.Y - b.Y;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        /// <summary>Линейная интерполяция точки на сегменте; t = 0 — начало, t = 1 — конец.</summary>
        private static PointF Lerp(PointF a, PointF b, double t)
        {
            return new PointF((float)(a.X + (b.X - a.X) * t), (float)(a.Y + (b.Y - a.Y) * t));
        }

        /// <summary>
        /// Сп3 (TASK_13, Р-21): снимок состояния пинч-анализа для вкладки «Отчёт» (и не только) —
        /// потоки, таргетинг, сеть, часы, ЭСП; чистые данные без контролов. Как Word-отчёт
        /// (v44, аудит 2.11): потоки могли правиться в гриде — таргетинг и сеть пересчитываются
        /// по актуальным потокам (DoDesign); при неготовности — сообщение и вкладка «Таргетинг».
        /// </summary>
        public PinchStudioSnapshot TakeSnapshot()
        {
            DoDesign();
            double hours = _numHours == null ? 8000 : (double)_numHours.Value;
            var esp = ComputeEsp(_result, _streams, hours);
            return new PinchStudioSnapshot
            {
                Streams = _streams.ToList(),
                Result = _result,
                Design = _design,
                HoursPerYear = hours,
                EspRubPerYear = esp.Item1,
                EspNote = esp.Item2
            };
        }
    }

    // ====================== Интеграция с MainForm ======================
    public partial class MainForm
    {
        /// <summary>Сп2 (TASK_10): маппинг пинч-импорта текущей сцены — сериализуется в JSON проекта.</summary>
        public PinchMappingData PinchMapping { get; set; }

        private void ShowPinchStudio()
        {
            // Сп3 (TASK_13, Р-19): пинч-анализ — вкладка главного окна: студия встроена в неё
            // (EnsurePinchStudio, без рамки), отдельного модального окна больше нет; маппинг
            // живёт во встроенной студии и собирается при сохранении проекта (LivePinchMapping).
            SelectWorkspaceTab(ProjectTabs.Pinch);
        }
    }
}
// ==============================================================================



