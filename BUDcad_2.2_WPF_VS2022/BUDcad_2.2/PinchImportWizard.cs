

// ============================================================================
// Сп2 (TASK_10, Р-16): ТРЁХШАГОВЫЙ МАСТЕР ИМПОРТА ПИНЧА (UI).
//   Шаг 1 — файл сцены (JSON) и опционально кейс-файл (Kliche, Excel);
//   Шаг 2 — сопоставление потоков сцены потокам пинча: отображение, подтверждение,
//           проверка полноты (plain-language, У3);
//   Шаг 3 — карточка целей: цвет ячейки + текст (У1, без эмодзи), шкала
//           «В норме / Отклонение 5–10% / Нарушение >10%», контраст WCAG 2.1 AA;
//           зазор в пинче = ΔTmin — норма (Info), меньше — нарушение (Warning, У2).
// Вся логика — в PinchImportModel.cs; форма только отображает и собирает выбор.
// Цвета темы — зеркало приватных констант PinchStudio (прецедент R45-1); статусы —
// PinchStatusPalette (тёмный тинт фона + светлый тинт текста, контраст ≥ 4,5:1).
// ============================================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace TechScheme
{
    public class PinchImportWizard : Form
    {
        private static readonly Color BgColor = Color.FromArgb(30, 33, 40);
        private static readonly Color PanelColor = Color.FromArgb(40, 44, 52);
        private static readonly Color TextColor = Color.FromArgb(230, 235, 240);
        private static readonly Color DimColor = Color.FromArgb(150, 160, 175);
        private static readonly Color GridColor = Color.FromArgb(60, 65, 75);

        private readonly double _dtMin;
        private readonly ToolTip _tips = new ToolTip();
        private readonly Label _stepTitle;
        private Panel _page1, _page2, _page3;
        private TextBox _txtScene, _txtKliche;
        private Button _btnScene, _btnKliche;
        private Label _lblSceneInfo, _lblKlicheInfo;
        private DataGridView _gridMap, _gridCard;
        private Label _lblMapSummary, _lblCardSummary, _lblCardNotes;
        private Button _btnBack, _btnNext;
        private int _step = 1;

        private ProjectData _scene;
        private List<PinchSceneFlow> _flows = new List<PinchSceneFlow>();
        private List<PinchStream> _klicheStreams;
        private double _klicheHours = double.NaN;
        private PinchMappingData _mapping;
        private List<PinchStream> _imported = new List<PinchStream>();
        private readonly List<PinchStream> _currentStreams;   // Сп2-эт3 (TASK_11): потоки таблицы — для уникализации имён (Р-9)

        /// <summary>Импортированные потоки (после «Готово»).</summary>
        public List<PinchStream> Imported { get { return _imported; } }
        /// <summary>Итоговый маппинг (сохраняется в проект схемы).</summary>
        public PinchMappingData Mapping { get { return _mapping; } }
        /// <summary>Часов в году из кейс-файла; NaN = кейс не загружен.</summary>
        public double KlicheHours { get { return _klicheHours; } }
        public bool HasKliche { get { return !double.IsNaN(_klicheHours); } }

        public PinchImportWizard(PinchMappingData mapping, string prefillSceneFile, double dtMin, List<PinchStream> currentStreams = null)
        {
            _dtMin = dtMin;
            _currentStreams = currentStreams;   // Сп2-эт3: против этих имён уникализируется кейсовый маппинг
            _mapping = mapping == null ? null : mapping.Clone();
            Text = "Импорт потоков из схемы — мастер";
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            Size = new Size(980, 640);
            MinimumSize = new Size(760, 520);
            BackColor = BgColor;
            ForeColor = TextColor;
            Font = new Font("Segoe UI", 9f);

            _stepTitle = new Label
            {
                Dock = DockStyle.Top, Height = 34, TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = TextColor, Font = new Font("Segoe UI", 11f, FontStyle.Bold), Padding = new Padding(10, 0, 0, 0),
            };
            _tips.SetToolTip(_stepTitle, "Мастер проходит три шага: файлы — сопоставление — карточка целей. «Назад» всегда доступен.");

            _page1 = BuildPage1();
            _page2 = BuildPage2();
            _page3 = BuildPage3();

            var pages = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10) };
            pages.Controls.Add(_page3);
            pages.Controls.Add(_page2);
            pages.Controls.Add(_page1);

            var bottom = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom, Height = 52, FlowDirection = FlowDirection.RightToLeft,
                Padding = new Padding(8, 10, 8, 4), BackColor = PanelColor,
            };
            var btnClose = Btn("Отмена", DialogResult.Cancel);
            bottom.Controls.Add(btnClose);
            _btnNext = Btn("Далее  →", null); _btnNext.Width = 110;
            bottom.Controls.Add(_btnNext);
            _btnBack = Btn("←  Назад", null); _btnBack.Width = 110;
            bottom.Controls.Add(_btnBack);
            _btnNext.Click += (s, e) => Next();
            _btnBack.Click += (s, e) => Back();
            _tips.SetToolTip(_btnNext, "К следующему шагу мастера.");
            _tips.SetToolTip(_btnBack, "Вернуться к предыдущему шагу — выбор не теряется.");
            _tips.SetToolTip(btnClose, "Закрыть мастер без изменений.");

            Controls.Add(pages);
            Controls.Add(bottom);
            Controls.Add(_stepTitle);

            string prefill = null;
            if (_mapping != null && File.Exists(_mapping.SceneFile)) prefill = _mapping.SceneFile;
            else if (File.Exists(prefillSceneFile)) prefill = prefillSceneFile;
            if (prefill != null) { _txtScene.Text = prefill; LoadScene(prefill); }
            UpdateStep();
        }

        private Button Btn(string text, DialogResult? dr)
        {
            var b = new Button
            {
                Text = text, Width = 96, Height = 32, FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(0, 150, 136), ForeColor = Color.White, Margin = new Padding(4, 2, 4, 2),
            };
            b.FlatAppearance.BorderSize = 0;
            if (dr.HasValue) b.Click += (s, e) => { DialogResult = dr.Value; Close(); };
            return b;
        }

        // ============================== Шаг 1: файлы ==============================
        private Panel BuildPage1()
        {
            var p = new Panel { Dock = DockStyle.Fill, BackColor = BgColor, Visible = false };

            var l1 = new Label { Text = "Файл схемы (JSON):", Dock = DockStyle.Top, Height = 24, ForeColor = TextColor, Padding = new Padding(2, 4, 0, 0) };
            _txtScene = new TextBox { Dock = DockStyle.Top, BackColor = PanelColor, ForeColor = TextColor, BorderStyle = BorderStyle.FixedSingle, ReadOnly = true };
            _btnScene = new Button { Text = "Обзор…", Dock = DockStyle.Top, Width = 110, Height = 30, FlatStyle = FlatStyle.Flat, BackColor = PanelColor, ForeColor = TextColor };
            _btnScene.FlatAppearance.BorderSize = 0;
            _btnScene.Click += (s, e) => BrowseScene();
            _lblSceneInfo = new Label { Text = "Файл не выбран — потоки берутся из сохранённого расчёта схемы.", Dock = DockStyle.Top, Height = 26, ForeColor = DimColor, Padding = new Padding(2, 2, 0, 0) };

            var l2 = new Label { Text = "Кейс-файл (Excel, необязательно):", Dock = DockStyle.Top, Height = 30, ForeColor = TextColor, Padding = new Padding(2, 8, 0, 0) };
            _txtKliche = new TextBox { Dock = DockStyle.Top, BackColor = PanelColor, ForeColor = TextColor, BorderStyle = BorderStyle.FixedSingle, ReadOnly = true };
            _btnKliche = new Button { Text = "Обзор…", Dock = DockStyle.Top, Width = 110, Height = 30, FlatStyle = FlatStyle.Flat, BackColor = PanelColor, ForeColor = TextColor };
            _btnKliche.FlatAppearance.BorderSize = 0;
            _btnKliche.Click += (s, e) => BrowseKliche();
            _lblKlicheInfo = new Label { Text = "Кейс не выбран — цены и фактические нагрузки утилит можно задать позже в таблице потоков.", Dock = DockStyle.Top, Height = 26, ForeColor = DimColor, Padding = new Padding(2, 2, 0, 0) };

            _tips.SetToolTip(_txtScene, PinchTexts.SceneFileTip);
            _tips.SetToolTip(_btnScene, PinchTexts.SceneFileTip);
            _tips.SetToolTip(_lblSceneInfo, PinchTexts.SceneFileTip);
            _tips.SetToolTip(_txtKliche, PinchTexts.KlicheFileTip);
            _tips.SetToolTip(_btnKliche, PinchTexts.KlicheFileTip);
            _tips.SetToolTip(_lblKlicheInfo, PinchTexts.KlicheFileTip);

            p.Controls.Add(_lblKlicheInfo);
            p.Controls.Add(_txtKliche);
            p.Controls.Add(_btnKliche);
            p.Controls.Add(l2);
            p.Controls.Add(_lblSceneInfo);
            p.Controls.Add(_txtScene);
            p.Controls.Add(_btnScene);
            p.Controls.Add(l1);
            return p;
        }

        private void BrowseScene()
        {
            using (var dlg = new OpenFileDialog { Filter = "Проект схемы (*.json)|*.json|Все файлы (*.*)|*.*" })
            {
                if (ThemeManager.ShowDialogFade(dlg, this) != DialogResult.OK) return;
                _txtScene.Text = dlg.FileName;
                LoadScene(dlg.FileName);
                UpdateStep();
            }
        }

        private void LoadScene(string path)
        {
            try
            {
                _scene = ProjectSerializer.Load(path);
            }
            catch (Exception ex)
            {
                _scene = null;
                _flows = new List<PinchSceneFlow>();
                _lblSceneInfo.Text = "Не удалось открыть файл схемы: " + ex.Message;
                return;
            }
            if (_scene != null) _lblSceneInfo.Text = "Схема открыта (версия проекта " + _scene.Version.ToString(CultureInfo.InvariantCulture) + ").";
            _flows = PinchImportLogic.SceneFlows(_scene);
            int eligible = _flows.Count(f => f.Eligible);
            int total = _scene == null || _scene.HydSnapshot == null || _scene.HydSnapshot.Edges == null ? 0 : _scene.HydSnapshot.Edges.Count;
            _lblSceneInfo.Text = eligible > 0
                ? string.Format(CultureInfo.InvariantCulture, "В схеме {0} трубопроводов, пригодных для пинч-анализа: {1}.", total, eligible)
                : "В файле нет сохранённого расчёта с нагревом или охлаждением ≥ 2 °C. Выполните расчёт схемы и сохраните проект.";
            FillMapGrid();
        }

        private void BrowseKliche()
        {
            using (var dlg = new OpenFileDialog { Filter = "Кейс пинч-анализа (Excel)|*.xlsx|Все файлы (*.*)|*.*" })
            {
                if (ThemeManager.ShowDialogFade(dlg, this) != DialogResult.OK) return;
                try
                {
                    var parsed = PinchKliche.ParseXlsx(File.ReadAllBytes(dlg.FileName), out var klicheMapping);
                    _klicheStreams = parsed.streams;
                    _klicheHours = parsed.hoursPerYear;
                    _txtKliche.Text = dlg.FileName;
                    string baseInfo = parsed.streams.Count > 0
                        ? string.Format(CultureInfo.InvariantCulture,
                            "Кейс загружен: {0} потоков, часов в году: {1:0}.", parsed.streams.Count, parsed.hoursPerYear)
                        : "В кейс-файле не нашлось потоков: " + (parsed.warnings.Count > 0 ? parsed.warnings[0] : "проверьте лист «Потоки».");

                    // Сп2-эт3 (TASK_11): кейс может нести маппинг (лист «Маппинг») — применяется
                    // только при пустом маппинге проекта (В-1); имена строк — уникализация как в
                    // мастере против текущей таблицы (Р-9); потоки кейса следуют за переименованием
                    var mapNotes = new List<string>();
                    var applied = PinchKlicheMapping.Apply(_mapping, klicheMapping, mapNotes);
                    if (!ReferenceEquals(applied, _mapping))
                    {
                        var renames = PinchKlicheMapping.UniquifyNames(applied, _currentStreams);
                        PinchKlicheMapping.ApplyRenames(_klicheStreams, renames);
                        int foreign = PinchKlicheMapping.CountForeignConnIds(applied, _flows);
                        if (foreign > 0) mapNotes.Add(PinchKlicheMapping.ForeignWarning(foreign));
                        _mapping = applied;
                        FillMapGrid();   // предзаполнение шага 2 по применённому маппингу (ConnId)
                    }
                    mapNotes.AddRange(parsed.warnings);
                    _lblKlicheInfo.Text = mapNotes.Count > 0 ? baseInfo + " " + mapNotes[0] : baseInfo;
                    _tips.SetToolTip(_lblKlicheInfo, mapNotes.Count > 0
                        ? string.Join(Environment.NewLine, mapNotes)
                        : PinchTexts.KlicheFileTip);
                }
                catch (Exception ex)
                {
                    _klicheStreams = null;
                    _klicheHours = double.NaN;
                    _lblKlicheInfo.Text = "Не удалось открыть кейс-файл: " + ex.Message;
                }
            }
        }

        // ============================== Шаг 2: сопоставление ==============================
        private Panel BuildPage2()
        {
            var p = new Panel { Dock = DockStyle.Fill, BackColor = BgColor, Visible = false };
            _lblMapSummary = new Label
            {
                Dock = DockStyle.Top, Height = 30, ForeColor = TextColor, Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                Padding = new Padding(2, 6, 0, 0),
            };
            _tips.SetToolTip(_lblMapSummary, PinchTexts.MappingTip);

            _gridMap = new DataGridView
            {
                Dock = DockStyle.Fill,
                BackgroundColor = BgColor, GridColor = GridColor, BorderStyle = BorderStyle.None,
                EnableHeadersVisualStyles = false,
                ColumnHeadersDefaultCellStyle = { BackColor = PanelColor, ForeColor = TextColor },
                DefaultCellStyle = { BackColor = BgColor, ForeColor = TextColor, SelectionBackColor = Color.FromArgb(0, 110, 100), SelectionForeColor = Color.White },
                RowHeadersVisible = false, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            };
            _gridMap.Columns.Add(new DataGridViewCheckBoxColumn { Name = "inc", HeaderText = "В пинч", FillWeight = 8, TrueValue = true, FalseValue = false });
            _gridMap.Columns.Add(new DataGridViewTextBoxColumn { Name = "conn", HeaderText = "Трубопровод", ReadOnly = true, FillWeight = 22 });
            _gridMap.Columns.Add(new DataGridViewTextBoxColumn { Name = "cid", HeaderText = "№", ReadOnly = true, FillWeight = 5 });
            _gridMap.Columns.Add(new DataGridViewTextBoxColumn { Name = "qq", HeaderText = "Расход, м³/ч", ReadOnly = true, FillWeight = 12 });
            _gridMap.Columns.Add(new DataGridViewTextBoxColumn { Name = "tt", HeaderText = "T начала→конца, °C", ReadOnly = true, FillWeight = 16 });
            _gridMap.Columns.Add(new DataGridViewTextBoxColumn { Name = "dt", HeaderText = "ΔT, °C", ReadOnly = true, FillWeight = 8 });
            _gridMap.Columns.Add(new DataGridViewTextBoxColumn { Name = "typ", HeaderText = "Тип", ReadOnly = true, FillWeight = 10 });
            _gridMap.Columns.Add(new DataGridViewTextBoxColumn { Name = "pname", HeaderText = "Имя потока пинча", FillWeight = 19 });
            _gridMap.CellToolTipTextNeeded += GridMapToolTip;

            _gridMap.Columns["inc"].HeaderCell.ToolTipText = "Отметьте трубопроводы, которые нужно добавить в пинч-анализ.";
            _gridMap.Columns["conn"].HeaderCell.ToolTipText = "Трубопровод сохранённого расчёта схемы и его направление тепла.";
            _gridMap.Columns["qq"].HeaderCell.ToolTipText = "Объёмный расход по сохранённому расчёту схемы.";
            _gridMap.Columns["tt"].HeaderCell.ToolTipText = "Температура на входе и на выходе трубопровода; разница — нагрев или охлаждение продукта.";
            _gridMap.Columns["dt"].HeaderCell.ToolTipText = "Разница температур: ≥ 2 °C — поток подходит для анализа.";
            _gridMap.Columns["typ"].HeaderCell.ToolTipText = "Охлаждается — горячий поток (источник тепла); нагревается — холодный (потребитель).";
            _gridMap.Columns["pname"].HeaderCell.ToolTipText = "Имя потока в таблице «Потоки». Можно переименовать — сопоставление запоминается по трубопроводу.";

            p.Controls.Add(_gridMap);
            p.Controls.Add(_lblMapSummary);
            return p;
        }

        private void GridMapToolTip(object sender, DataGridViewCellToolTipTextNeededEventArgs e)
        {
            if (e.RowIndex < 0) return;
            var f = _gridMap.Rows[e.RowIndex].Tag as PinchSceneFlow;
            if (f == null) return;
            if (!f.Eligible)
                e.ToolTipText = "Не добавлен: " + f.SkipReason + ".";
            else if (e.ColumnIndex == _gridMap.Columns["dt"].Index || e.ColumnIndex == _gridMap.Columns["tt"].Index)
                e.ToolTipText = "Разница температур " +
                    string.Format(CultureInfo.InvariantCulture, "{0:0.##}", Math.Abs((f.TOut ?? 0) - (f.TIn ?? 0))) + " °C — " +
                    (f.IsHot ? "охлаждение (горячий поток)." : "нагрев (холодный поток).");
            else if (e.ColumnIndex == _gridMap.Columns["qq"].Index)
                e.ToolTipText = string.Format(CultureInfo.InvariantCulture, "Расход {0:0.##} м³/ч; m·cp = {1:0.##} кВт/°C.",
                    Math.Abs(f.Q) * 3600.0, f.CpKW);
        }

        private void FillMapGrid()
        {
            _gridMap.Rows.Clear();
            var old = _mapping;
            foreach (var f in _flows)
            {
                bool inc = true;
                string name = f.ConnectionName;
                if (old != null)
                {
                    var rec = old.Streams.FirstOrDefault(s => s != null && s.ConnectionId == f.ConnectionId);
                    if (rec != null) { inc = rec.Included; name = rec.StreamName; }
                }
                int idx = _gridMap.Rows.Add(inc, f.ConnectionName, f.ConnectionId.ToString(CultureInfo.InvariantCulture),
                    string.Format(CultureInfo.InvariantCulture, "{0:0.##}", Math.Abs(f.Q) * 3600.0),
                    string.Format(CultureInfo.InvariantCulture, "{0:0.#} → {1:0.#}", f.TIn ?? 0, f.TOut ?? 0),
                    string.Format(CultureInfo.InvariantCulture, "{0:0.#}", Math.Abs((f.TOut ?? 0) - (f.TIn ?? 0))),
                    f.Eligible ? (f.IsHot ? "Охлаждается (горячий)" : "Нагревается (холодный)") : "—",
                    f.Eligible ? name : "");
                var row = _gridMap.Rows[idx];
                row.Tag = f;
                if (!f.Eligible)
                {
                    row.Cells["inc"].ReadOnly = true;
                    row.Cells["inc"].Style.ForeColor = DimColor;
                    row.Cells["pname"].ReadOnly = true;
                    row.DefaultCellStyle.ForeColor = DimColor;
                }
            }
            UpdateMapSummary();
        }

        private PinchMappingData MappingFromGrid()
        {
            var m = new PinchMappingData { SceneFile = _txtScene.Text.Trim() };
            foreach (DataGridViewRow row in _gridMap.Rows)
            {
                if (row.IsNewRow) continue;
                var f = row.Tag as PinchSceneFlow;
                if (f == null || !f.Eligible) continue;
                bool inc = !Equals(row.Cells["inc"].Value, false);
                string name = Convert.ToString(row.Cells["pname"].Value, CultureInfo.InvariantCulture) ?? "";
                m.Streams.Add(new PinchStreamMapData
                {
                    StreamName = name.Trim().Length > 0 ? name.Trim() : f.ConnectionName,
                    IsHot = f.IsHot,
                    ConnectionId = f.ConnectionId,
                    ConnectionName = f.ConnectionName,
                    Included = inc,
                });
            }
            return m;
        }

        private void UpdateMapSummary()
        {
            var m = MappingFromGrid();
            _lblMapSummary.Text = PinchMappingValidator.Summary(m, _flows);
        }

        // ============================== Шаг 3: карточка целей ==============================
        private Panel BuildPage3()
        {
            var p = new Panel { Dock = DockStyle.Fill, BackColor = BgColor, Visible = false };
            _lblCardSummary = new Label
            {
                Dock = DockStyle.Top, Height = 30, ForeColor = TextColor, Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                Padding = new Padding(2, 6, 0, 0),
            };
            _tips.SetToolTip(_lblCardSummary, PinchTexts.CardTip);
            _lblCardNotes = new Label
            {
                Dock = DockStyle.Bottom, Height = 96, ForeColor = DimColor, BackColor = PanelColor,
                Padding = new Padding(6, 6, 6, 6),
            };

            _gridCard = new DataGridView
            {
                Dock = DockStyle.Fill,
                BackgroundColor = BgColor, GridColor = GridColor, BorderStyle = BorderStyle.None,
                EnableHeadersVisualStyles = false,
                ColumnHeadersDefaultCellStyle = { BackColor = PanelColor, ForeColor = TextColor },
                DefaultCellStyle = { BackColor = BgColor, ForeColor = TextColor, SelectionBackColor = BgColor, SelectionForeColor = TextColor },
                RowHeadersVisible = false, AllowUserToAddRows = false, ReadOnly = true,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            };
            _gridCard.Columns.Add(new DataGridViewTextBoxColumn { Name = "st", HeaderText = "Поток", FillWeight = 18 });
            _gridCard.Columns.Add(new DataGridViewTextBoxColumn { Name = "ty", HeaderText = "Тип", FillWeight = 11 });
            _gridCard.Columns.Add(new DataGridViewTextBoxColumn { Name = "tr", HeaderText = "T начала→конца, °C", FillWeight = 13 });
            _gridCard.Columns.Add(new DataGridViewTextBoxColumn { Name = "cp", HeaderText = "m·cp, кВт/°C", FillWeight = 10 });
            _gridCard.Columns.Add(new DataGridViewTextBoxColumn { Name = "qq", HeaderText = "Q, кВт", FillWeight = 9 });
            _gridCard.Columns.Add(new DataGridViewTextBoxColumn { Name = "tgt", HeaderText = "Цель утилиты, кВт", FillWeight = 11 });
            _gridCard.Columns.Add(new DataGridViewTextBoxColumn { Name = "fct", HeaderText = "Факт утилиты, кВт", FillWeight = 11 });
            _gridCard.Columns.Add(new DataGridViewTextBoxColumn { Name = "dev", HeaderText = "Отклонение", FillWeight = 11 });
            _gridCard.Columns.Add(new DataGridViewTextBoxColumn { Name = "sts", HeaderText = "Статус", FillWeight = 12 });
            _gridCard.CellToolTipTextNeeded += GridCardToolTip;

            _gridCard.Columns["st"].HeaderCell.ToolTipText = "Имя потока из таблицы «Потоки».";
            _gridCard.Columns["ty"].HeaderCell.ToolTipText = "Горячий — источник тепла (охлаждается), холодный — потребитель (нагревается).";
            _gridCard.Columns["tr"].HeaderCell.ToolTipText = "Температуры начала и конца потока.";
            _gridCard.Columns["cp"].HeaderCell.ToolTipText = "m·cp — сколько тепла переносит поток при изменении температуры на 1 °C.";
            _gridCard.Columns["qq"].HeaderCell.ToolTipText = PinchTexts.AxisTip;
            _gridCard.Columns["tgt"].HeaderCell.ToolTipText = PinchTexts.TargetColTip;
            _gridCard.Columns["fct"].HeaderCell.ToolTipText = PinchTexts.FactColTip;
            _gridCard.Columns["dev"].HeaderCell.ToolTipText = PinchTexts.DeviationColTip;
            _gridCard.Columns["sts"].HeaderCell.ToolTipText = PinchTexts.StatusColTip;

            p.Controls.Add(_gridCard);
            p.Controls.Add(_lblCardSummary);
            p.Controls.Add(_lblCardNotes);
            return p;
        }

        private void GridCardToolTip(object sender, DataGridViewCellToolTipTextNeededEventArgs e)
        {
            if (e.RowIndex < 0) return;
            var t = _gridCard.Rows[e.RowIndex].Tag as PinchStreamTarget;
            if (t == null) return;
            if (e.ColumnIndex == _gridCard.Columns["sts"].Index || e.ColumnIndex == _gridCard.Columns["dev"].Index)
                e.ToolTipText = t.Note;
            else if (e.ColumnIndex == _gridCard.Columns["qq"].Index)
                e.ToolTipText = PinchTexts.AxisTip;
            else if (e.ColumnIndex == _gridCard.Columns["tgt"].Index)
                e.ToolTipText = PinchTexts.TargetColTip;
            else if (e.ColumnIndex == _gridCard.Columns["fct"].Index)
                e.ToolTipText = PinchTexts.FactColTip;
        }

        private bool BuildImport()
        {
            var mapping = MappingFromGrid();
            var used = new List<string>();
            var imported = new List<PinchStream>();
            bool capped = false;
            foreach (var rec in mapping.Streams)
            {
                if (!rec.Included) continue;
                if (imported.Count >= PinchImportLogic.MaxStreams) { capped = true; break; }
                var flow = _flows.FirstOrDefault(f => f.ConnectionId == rec.ConnectionId && f.Eligible);
                if (flow == null) continue;
                string unique = PinchImportLogic.UniqueName(used, rec.StreamName);
                rec.StreamName = unique;
                imported.Add(PinchImportLogic.BuildStream(flow, unique));
            }
            var klicheWarnings = PinchImportLogic.MergeKliche(imported, _klicheStreams);
            var notes = new List<string>(klicheWarnings);
            if (capped)
                notes.Add(string.Format(CultureInfo.InvariantCulture,
                    "Достигнут лимит {0} потоков — часть трубопроводов не добавлена.", PinchImportLogic.MaxStreams));
            _mapping = mapping;
            _imported = imported;
            ShowCard(notes);
            return true;
        }

        private void ShowCard(List<string> preNotes)
        {
            var card = PinchImportLogic.BuildCard(_imported, _dtMin);
            _gridCard.Rows.Clear();
            foreach (var t in card.Streams)
            {
                int idx = _gridCard.Rows.Add(
                    t.StreamName,
                    t.IsHot ? "Горячий (охлаждается)" : "Холодный (нагревается)",
                    string.Format(CultureInfo.InvariantCulture, "{0:0.#} → {1:0.#}", t.Ts, t.Tt),
                    string.Format(CultureInfo.InvariantCulture, "{0:0.###}", t.CpKW),
                    string.Format(CultureInfo.InvariantCulture, "{0:0.##}", t.DutyKW),
                    string.Format(CultureInfo.InvariantCulture, "{0:0.##}", t.TargetUtilityKW),
                    double.IsNaN(t.FactUtilityKW) ? "—" : string.Format(CultureInfo.InvariantCulture, "{0:0.##}", t.FactUtilityKW),
                    PinchTexts.DeviationText(t),
                    PinchDeviationScale.Text(t.Status));
                var row = _gridCard.Rows[idx];
                row.Tag = t;
                var col = PinchStatusPalette.Of(t.Status);
                row.Cells["sts"].Style.BackColor = PinchStatusPalette.CellBack(col);
                row.Cells["sts"].Style.ForeColor = PinchStatusPalette.CellFore(col);
                row.Cells["dev"].Style.ForeColor = t.Status == PinchDeviationStatus.Error
                    ? PinchStatusPalette.CellFore(PinchStatusPalette.Error)
                    : (t.Status == PinchDeviationStatus.Warn ? PinchStatusPalette.CellFore(PinchStatusPalette.Warn) : TextColor);
            }
            var notes = new List<string>(preNotes ?? new List<string>());
            notes.AddRange(card.Notes);
            _lblCardNotes.Text = notes.Count > 0 ? string.Join(Environment.NewLine, notes) : "Замечаний нет.";
            _tips.SetToolTip(_lblCardNotes, PinchTexts.CardTip);

            if (!card.Valid)
            {
                _lblCardSummary.Text = "Цели не рассчитаны — проверьте потоки.";
                return;
            }
            string gap;
            if (!card.HasPinch)
                gap = "пороговая задача";
            else
            {
                gap = string.Format(CultureInfo.InvariantCulture, "зазор в пинче {0:0.##} °C — {1}",
                    card.GapC, card.GapStatus == PinchGapStatus.Ok ? "норма (равен ΔTmin)" : "нарушение (меньше ΔTmin)");
                _tips.SetToolTip(_lblCardSummary, card.GapStatus == PinchGapStatus.Ok ? PinchTexts.GapOkTip : PinchTexts.GapViolatedTip);
            }
            _lblCardSummary.Text = string.Format(CultureInfo.InvariantCulture,
                "Цели: горячая утилита {0:0.##} кВт • холодная {1:0.##} кВт • пинч {2:0.#}/{3:0.#} °C • {4}",
                card.QHmin, card.QCmin, card.PinchHot, card.PinchCold, gap);
        }

        // ============================== Навигация ==============================
        private void Next()
        {
            if (_step == 1)
            {
                if (_scene == null || _flows.Count(f => f.Eligible) == 0)
                {
                    MessageBox.Show(this,
                        "Сначала выберите файл схемы с сохранённым расчётом: в нём должны быть трубопроводы с нагревом или охлаждением не меньше 2 °C.",
                        "Импорт потоков", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                _step = 2;
            }
            else if (_step == 2)
            {
                BuildImport();
                _step = 3;
            }
            else
            {
                DialogResult = DialogResult.OK;
                Close();
            }
            UpdateStep();
        }

        private void Back()
        {
            if (_step > 1) _step--;
            UpdateStep();
        }

        private void UpdateStep()
        {
            _page1.Visible = _step == 1;
            _page2.Visible = _step == 2;
            _page3.Visible = _step == 3;
            _btnBack.Visible = _step > 1;
            _btnNext.Text = _step == 3 ? "Готово" : "Далее  →";
            _stepTitle.Text = "Шаг " + _step.ToString(CultureInfo.InvariantCulture) + " из 3 — " +
                (_step == 1 ? "файлы схемы и кейса" : _step == 2 ? "сопоставление потоков" : "карточка целей");
            if (_step == 1)
                _btnNext.Enabled = _scene != null && _flows.Count(f => f.Eligible) > 0;
            else
                _btnNext.Enabled = true;
            if (_step == 2) UpdateMapSummary();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _tips.RemoveAll();
            base.OnFormClosed(e);
        }
    }
}



