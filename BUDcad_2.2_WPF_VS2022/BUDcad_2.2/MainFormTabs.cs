

// Сп3 (TASK_13): рабочая область главного окна — вкладки «Схема | Пинч | Отчёт | Журнал»
// (решение владельца Р-18 от 26.11): канва и панель свойств — вкладка «Схема» (как есть);
// «Пинч» — встроенная пинч-студия (форма без рамки, контролы НЕ пересоздаются) + ссылка
// на сетчатую диаграмму (сетчатая ОСТАЁТСЯ отдельным окном — Р-18); «Отчёт» — текстовый
// отчёт пинч-анализа (PinchReportText, генерация по кнопке); «Журнал» — последние события
// (SolverJournal, В-1: 200 + фильтр по уровню, read-only; перенос существующего _log).
// Стили — ТОЛЬКО из темы (ThemeManager/ThemeMenuPalette, Dark/Light); тултипы — без
// эмодзи (У1), подписи plain-language (У3). Сериализация UiActiveTab — В-2 (дефолт: да).
// ============================================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace TechScheme
{
    public partial class MainForm
    {
        private TabControl _mainTabs;
        private TabPage _tabScheme, _tabPinch, _tabReport, _tabJournal;
        private Panel _pinchTop, _reportTop, _journalTop;
        private Panel _pinchHost;
        private ComboBox _journalFilter;
        private TextBox _reportText;
        private Label _reportInfo;
        private PinchStudio _pinchStudio;
        private readonly SolverJournal _journal = new SolverJournal(SolverJournal.DefaultCapacity);

        // ============================ Построение ============================
        private void BuildWorkspaceTabs()
        {
            // Порядок вкладок = ProjectTabs.All: «Схема» выбрана по умолчанию (старые
            // проекты без поля UiActiveTab — тоже «Схема», В-2).
            _mainTabs = new TabControl { Dock = DockStyle.Fill, Font = ThemeManager.Font("Segoe UI", 9.75f) };
            _tabScheme = new TabPage(ProjectTabs.Scheme);
            _tabPinch = new TabPage(ProjectTabs.Pinch);
            _tabReport = new TabPage(ProjectTabs.Report);
            _tabJournal = new TabPage(ProjectTabs.Journal);
            _mainTabs.TabPages.AddRange(new TabPage[] { _tabScheme, _tabPinch, _tabReport, _tabJournal });
            _mainTabs.SelectedIndexChanged += OnWorkspaceTabChanged;

            // ─── «Пинч»: строка-ссылка на сетчатое окно (Р-18) + встроенная студия ───
            _pinchTop = new Panel { Dock = DockStyle.Top, Height = 44, Padding = new Padding(8, 8, 8, 8) };
            var btnPinchGrid = new Button
            {
                Text = "Открыть сетчатую диаграмму",
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Cursor = Cursors.Hand
            };
            btnPinchGrid.Click += (s, e) => OpenPinchGridFromTab();
            _tooltips.SetToolTip(btnPinchGrid, "Сетчатая диаграмма — отдельным окном (зум, полный экран, экспорт PDF). Сначала рассчитайте таргетинг и синтезируйте сеть на вкладке «Пинч».");
            var lblPinch = new Label
            {
                Text = "Пинч-анализ — в этой вкладке. Сетчатая диаграмма — отдельным окном.",
                AutoSize = true,
                Padding = new Padding(10, 7, 0, 0)
            };
            _pinchTop.Controls.Add(lblPinch);
            _pinchTop.Controls.Add(btnPinchGrid);
            _pinchHost = new Panel { Dock = DockStyle.Fill };
            _tabPinch.Controls.Add(_pinchHost);   // Fill первым в z-порядке — докается последним
            _tabPinch.Controls.Add(_pinchTop);

            // ─── «Отчёт»: генерация текстового отчёта по кнопке (Р-21) ───
            _reportTop = new Panel { Dock = DockStyle.Top, Height = 44, Padding = new Padding(8, 8, 8, 8) };
            var btnReport = new Button
            {
                Text = "Сгенерировать отчёт",
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Cursor = Cursors.Hand
            };
            btnReport.Click += (s, e) => GeneratePinchReportText();
            _tooltips.SetToolTip(btnReport, "Текстовый отчёт по текущим потокам пинч-студии. Таргетинг и сеть пересчитываются при генерации.");
            var btnReportSave = new Button
            {
                Text = "Сохранить в файл…",
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Cursor = Cursors.Hand
            };
            btnReportSave.Click += (s, e) => SavePinchReportText();
            _tooltips.SetToolTip(btnReportSave, "Сохранить построенный текстовый отчёт в файл TXT.");
            _reportInfo = new Label
            {
                Text = "Текстовый отчёт пинч-анализа. Word-отчёт — кнопка «Отчёт по пинчу…» на вкладке «Пинч».",
                AutoSize = true,
                Padding = new Padding(10, 7, 0, 0)
            };
            _reportTop.Controls.Add(_reportInfo);
            _reportTop.Controls.Add(btnReportSave);
            _reportTop.Controls.Add(btnReport);
            _reportText = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Both,
                WordWrap = false,
                Font = new Font("Consolas", 9f)
            };
            _tabReport.Controls.Add(_reportText);   // Fill первым в z-порядке
            _tabReport.Controls.Add(_reportTop);

            // ─── «Журнал»: фильтр по уровню (В-1) + строки (существующий _log
            //     переносится сюда из BuildUi — контейнер вкладки) ───
            _journalTop = new Panel { Dock = DockStyle.Top, Height = 40, Padding = new Padding(8, 8, 8, 8) };
            _journalFilter = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 210 };
            _journalFilter.Items.AddRange(new object[] { "Все события", "Предупреждения и ошибки", "Только ошибки" });
            _journalFilter.SelectedIndex = 0;
            _journalFilter.SelectedIndexChanged += (s, e) => RebuildJournalView();
            _tooltips.SetToolTip(_journalFilter, "Показывать только события выбранного уровня и выше.");
            var lblJournal = new Label
            {
                Text = "Последние " + SolverJournal.DefaultCapacity.ToString(CultureInfo.InvariantCulture) + " событий. Полный лог — в файле log.txt рядом с программой.",
                AutoSize = true,
                Padding = new Padding(10, 7, 0, 0)
            };
            _journalTop.Controls.Add(lblJournal);
            _journalTop.Controls.Add(_journalFilter);
            _tabJournal.Controls.Add(_journalTop);

            ApplyWorkspaceTheme();
        }

        /// <summary>Сп3: цвета вкладок — только из палитры темы (Dark/Light), без хардкода.
        /// Тёмный проход ThemeManager.ApplyToOpenForms перекрашивает и содержимое страниц;
        /// здесь — рамка вкладок, панели-строки и поля (оба режима).</summary>
        private void ApplyWorkspaceTheme()
        {
            if (_mainTabs == null) return;
            var pal = ThemeManager.GetPalette(ThemeManager.CurrentDark);
            _mainTabs.BackColor = pal.PanelBg;
            _mainTabs.ForeColor = pal.FormFg;
            foreach (TabPage page in _mainTabs.TabPages)
            {
                page.BackColor = pal.PanelBg;
                page.ForeColor = pal.FormFg;
            }
            foreach (var row in new Control[] { _pinchTop, _reportTop, _journalTop, _pinchHost })
                if (row != null) { row.BackColor = pal.PanelBg; row.ForeColor = pal.FormFg; }
            if (_journalFilter != null) { _journalFilter.BackColor = pal.InputBg; _journalFilter.ForeColor = pal.InputFg; }
            if (_reportText != null) { _reportText.BackColor = pal.InputBg; _reportText.ForeColor = pal.InputFg; }
            if (_log != null) { _log.BackColor = pal.InputBg; _log.ForeColor = pal.InputFg; }
            _mainTabs.Invalidate();
        }

        // ============================ Выбор вкладки ============================
        /// <summary>Сп3 (В-2): имя выбранной вкладки для JSON проекта (нормализация — при применении).</summary>
        private string ActiveWorkspaceTab()
        {
            return _mainTabs != null && _mainTabs.SelectedTab != null ? _mainTabs.SelectedTab.Text : ProjectTabs.Scheme;
        }

        /// <summary>Сп3: активировать вкладку по имени (неизвестное — «Схема»).</summary>
        private void SelectWorkspaceTab(string name)
        {
            if (_mainTabs == null) return;
            int i = Array.IndexOf(ProjectTabs.All, ProjectTabs.Normalize(name));
            if (i >= 0) _mainTabs.SelectedIndex = i;
        }

        private void OnWorkspaceTabChanged(object sender, EventArgs e)
        {
            if (_mainTabs == null) return;
            if (_mainTabs.SelectedTab == _tabPinch)
                EnsurePinchStudio();   // Р-19: ленивое встраивание студии при первом заходе
            else if (_mainTabs.SelectedTab == _tabJournal)
                RebuildJournalView();  // Р-20: показать события, накопленные при скрытой вкладке
        }

        // ============================ «Журнал»: представление ============================
        private SolverJournalLevel JournalMinLevel()
        {
            // Р-20 (В-1 дефолт): 0 — все события, 1 — предупреждения и ошибки, 2 — только ошибки.
            switch (_journalFilter != null ? _journalFilter.SelectedIndex : 0)
            {
                case 1: return SolverJournalLevel.Warning;
                case 2: return SolverJournalLevel.Error;
                default: return SolverJournalLevel.Info;
            }
        }

        /// <summary>Сп3 (Р-20): быстрая очередь — дописываем строку, когда вкладка «Журнал»
        /// открыта и событие проходит фильтр; скрытая вкладка — строку дорисует
        /// RebuildJournalView при открытии (события всегда есть в кольце).</summary>
        private void AppendJournalLine(string message, DateTime time)
        {
            if (_log == null || _mainTabs == null) return;
            if (_mainTabs.SelectedTab != _tabJournal) return;
            if (SolverJournal.LevelOf(message) < JournalMinLevel()) return;
            _log.AppendText(time.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + "  " + message + Environment.NewLine);
            if (_log.Lines != null && _log.Lines.Length > SolverJournal.DefaultCapacity + 50)
                RebuildJournalView();   // кольцо (200) ограничивает глубину — представление подгоняется
        }

        private void RebuildJournalView()
        {
            if (_log == null) return;
            _log.Lines = _journal.Lines(JournalMinLevel()).ToArray();
            _log.SelectionStart = _log.Text.Length;
            _log.ScrollToCaret();
        }

        // ============================ «Пинч»: встроенная студия ============================
        /// <summary>Сп3 (Р-18/Р-19): студия — встроенная панель вкладки (без рамки, Dock=Fill),
        /// тот же экземпляр и контролы, пересоздания нет. Сетчатая диаграмма остаётся
        /// отдельным окном (кнопки: в студии и в строке вкладки). Маппинг — как в r50:
        /// студия клонирует PinchMapping; изменения мастера собирает LivePinchMapping.</summary>
        private PinchStudio EnsurePinchStudio()
        {
            if (_pinchStudio != null && !_pinchStudio.IsDisposed) return _pinchStudio;
            _pinchStudio = new PinchStudio(_canvas, PinchMapping);
            _pinchStudio.TopLevel = false;
            _pinchStudio.FormBorderStyle = FormBorderStyle.None;
            _pinchStudio.MinimumSize = Size.Empty;
            _pinchStudio.Dock = DockStyle.Fill;
            _pinchHost.Controls.Add(_pinchStudio);
            _pinchStudio.Show();
            return _pinchStudio;
        }

        /// <summary>Сп3 (Р-19): проект сменился — студия пересоздаётся с его маппингом
        /// (потоки/таргетинг старого проекта не «протекают» в новый). Контролы студии —
        /// часть вкладки, состояние — только пинч-данные; пересоздание обосновано сменой проекта.</summary>
        private void RebuildPinchStudio()
        {
            if (_pinchStudio != null)
            {
                try { if (!_pinchStudio.IsDisposed) _pinchStudio.Dispose(); } catch { /* страховка: сбой закрытия не влияет на данные */ }
                _pinchStudio = null;
            }
            if (_pinchHost != null && _mainTabs != null && _mainTabs.SelectedTab == _tabPinch)
                EnsurePinchStudio();
        }

        /// <summary>Сп3 (Р-19): маппинг живой студии первичен (мастер мог обновить);
        /// без студии — последний сохранённый PinchMapping (null = маппинга нет).</summary>
        private PinchMappingData LivePinchMapping()
        {
            return _pinchStudio != null && !_pinchStudio.IsDisposed ? _pinchStudio.Mapping : PinchMapping;
        }

        /// <summary>Сп3 (Р-18): сетчатая — отдельным окном; подсказки «сначала синтезируйте
        /// сеть» — те же, что по кнопке в студии (OpenGridWindow пересчитывает по актуальному гриду).</summary>
        private void OpenPinchGridFromTab()
        {
            var studio = EnsurePinchStudio();
            SelectWorkspaceTab(ProjectTabs.Pinch);
            studio.OpenGridWindow();
        }

        // ============================ «Отчёт»: текстовый отчёт ============================
        /// <summary>Сп3 (Р-21): генерация по кнопке — по снимку студии (таргетинг и сеть
        /// пересчитываются, как в Word-отчёте v44, аудит 2.11).</summary>
        private void GeneratePinchReportText()
        {
            var studio = EnsurePinchStudio();
            var snap = studio.TakeSnapshot();
            _reportText.Text = PinchReportText.Build(DateTime.Now, snap);
            if (snap.Result == null || !snap.Result.Valid)
            {
                // Студия уже показала «сначала рассчитайте таргетинг» — открываем её вкладку.
                SelectWorkspaceTab(ProjectTabs.Pinch);
                _reportInfo.Text = "Отчёт не построен: таргетинг не рассчитан (вкладка «Пинч»).";
            }
            else
            {
                _reportInfo.Text = "Отчёт построен по текущим потокам пинч-студии; таргетинг и сеть пересчитаны при генерации.";
            }
        }

        private void SavePinchReportText()
        {
            if (string.IsNullOrEmpty(_reportText.Text)) GeneratePinchReportText();
            if (string.IsNullOrEmpty(_reportText.Text)) return;
            using (var sfd = new SaveFileDialog
            {
                Filter = "Текстовый файл (*.txt)|*.txt",
                FileName = "pinch_report_" + DateTime.Now.ToString("yyyyMMdd_HHmm", CultureInfo.InvariantCulture) + ".txt"
            })
            {
                if (ThemeManager.ShowDialogFade(sfd, this) != DialogResult.OK) return;
                try
                {
                    File.WriteAllText(sfd.FileName, _reportText.Text, new UTF8Encoding(false));
                    Log("Текстовый отчёт пинч-анализа сохранён: " + sfd.FileName);
                }
                catch (Exception ex)
                {
                    Log("Не удалось сохранить текстовый отчёт: " + ex.Message);
                    MessageBox.Show(this, "Не удалось сохранить отчёт:\n" + ex.Message, AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }
    }
}



