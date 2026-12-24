

// Панель результатов расчёта: таблицы узлов/рёбер, статусы изолированных ветвей, балансы.
// ============================================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace TechScheme
{
    public partial class MainForm
    {
        private ResultsForm _resultsForm;

        private void ShowResultsPanel()
        {
            if (_resultsForm == null || _resultsForm.IsDisposed)
            {
                _resultsForm = new ResultsForm(this);
                _resultsForm.Show(this);
            }
            _resultsForm.BringToFront();
            UpdateResultsPanel(_canvas.HydraulicResult, -1);
        }

        private void UpdateResultsPanel(HydraulicResult res, double simTime)
        {
            if (_resultsForm == null || _resultsForm.IsDisposed) return;
            _resultsForm.UpdateData(res, simTime);
        }

        private class ResultsForm : Form
        {
            private readonly MainForm _main;
            private readonly TabControl _tabs;
            private readonly DataGridView _gridNodes;
            private readonly DataGridView _gridEdges;
            private readonly ListView _listDiag;
            private readonly Label _status;
            private readonly System.Windows.Forms.Timer _pollTimer;
            private double _simTime = -2;
            private Dictionary<int, string> _objNames = new Dictionary<int, string>();

            public ResultsForm(MainForm main)
            {
                _main = main;
                Text = "Результаты расчёта — " + MainForm.AppTitle;
                Size = new Size(980, 560);
                StartPosition = FormStartPosition.CenterParent;
                MinimumSize = new Size(720, 400);
                Font = new Font("Segoe UI", 9f);

                _tabs = new TabControl { Dock = DockStyle.Fill };

                var pageNodes = new TabPage("Узлы");
                _gridNodes = MakeGrid("Ключ", "Объект", "Роль", "P, бар", "T, °C", "Баланс, м³/ч", "Состояние", "ObjId");
                pageNodes.Controls.Add(_gridNodes);

                var pageEdges = new TabPage("Рёбра");
                _gridEdges = MakeGrid("ID", "Имя", "Q, м³/ч", "ΔP, бар (P_A − P_B)", "T вх, °C", "T вых, °C", "Режим", "ObjId");
                pageEdges.Controls.Add(_gridEdges);

                var pageDiag = new TabPage("Диагностика");
                _listDiag = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false };
                _listDiag.Columns.Add("Уровень", 100);
                _listDiag.Columns.Add("Сообщение", 820);
                pageDiag.Controls.Add(_listDiag);

                _tabs.TabPages.Add(pageNodes);
                _tabs.TabPages.Add(pageEdges);
                _tabs.TabPages.Add(pageDiag);
                Controls.Add(_tabs);

                _status = new Label { Dock = DockStyle.Bottom, Height = 28, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(8, 5, 4, 4) };
                Controls.Add(_status);

                _gridNodes.CellClick += Grid_CellClick;
                _gridEdges.CellClick += Grid_CellClick;

                _pollTimer = new System.Windows.Forms.Timer { Interval = 500 };
                _pollTimer.Tick += (s, e) =>
                {
                    if (_main == null || _main.IsDisposed) { Close(); return; }
                    UpdateData(_main._canvas.HydraulicResult, -2); 
                };
                _pollTimer.Start();

                FormClosing += (s, e) => _pollTimer.Stop();
            }

            private static DataGridView MakeGrid(params string[] columns)
            {
                var g = new DataGridView
                {
                    Dock = DockStyle.Fill,
                    ReadOnly = true,
                    AllowUserToAddRows = false,
                    AllowUserToDeleteRows = false,
                    AllowUserToResizeRows = false,
                    RowHeadersVisible = false,
                    AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.AllCells,
                    SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                    MultiSelect = false,
                    BackgroundColor = Color.White,
                    BorderStyle = BorderStyle.None,
                    Font = new Font("Consolas", 9f)
                };
                for (int i = 0; i < columns.Length; i++)
                {
                    var col = new DataGridViewTextBoxColumn
                    {
                        Name = columns[i],
                        HeaderText = columns[i],
                        Visible = columns[i] != "ObjId"
                    };
                    g.Columns.Add(col);
                }
                return g;
            }

            public void UpdateData(HydraulicResult res, double simTime)
            {
                if (res == null)
                {
                    _status.Text = "Нет расчёта: выполните «Расчёт → Гидравлика» или запустите симуляцию.";
                    _status.BackColor = Color.FromArgb(240, 240, 240);
                    // v43 (аудит 2.17): сброс расчёта должен ОЧИЩАТЬ таблицы — старые строки
                    // без очистки оператор мог принять за актуальные.
                    _gridNodes.Rows.Clear(); _gridEdges.Rows.Clear(); _listDiag.Items.Clear();
                    return;
                }
                if (simTime != -2) _simTime = simTime;

                string stime = _simTime < 0 ? (_simTime == -1 ? "стационарный расчёт" : "") : $"t = {_simTime:0} с • ";
                _status.Text = $"{stime}узлов {res.Nodes.Count}, рёбер {res.Edges.Count} • " +
                    HydraulicEngine.ConvergenceStatusLabel(res) + $" за {res.Iterations} итер. • " +
                    $"ε = {res.ScaledResidual:0.00E+00} • макс. дисбаланс {res.MaxImbalance:0.####} м³/ч (отн. {res.MaxImbalanceRel:0.##E+00})";
                _status.BackColor = res.Converged ? Color.FromArgb(220, 244, 227) : Color.FromArgb(255, 226, 220);

                // Имена объектов (обновлять дешево: список небольшой)
                _objNames = new Dictionary<int, string>();
                foreach (var o in _main._canvas.Objects) _objNames[o.Id] = o.Name;

                FillNodes(res);
                FillEdges(res);
                FillDiag(res);
            }

            private void FillNodes(HydraulicResult res)
            {
                var keepScroll = _gridNodes.FirstDisplayedScrollingRowIndex;
                _gridNodes.SuspendLayout();
                _gridNodes.Rows.Clear();
                foreach (var n in res.Nodes)
                {
                    string name = _objNames.TryGetValue(n.ObjId, out var nm) ? nm : "—";
                    string state = n.IsBoundary ? "граница" : n.Isolated ? "изолирован" : "—";
                    string p = double.IsNaN(n.Pressure) ? "—" : n.Pressure.ToString("0.####");
                    string t = double.IsNaN(n.Temperature) ? "—" : n.Temperature.ToString("0.#");
                    string bal = n.Isolated ? "—" : n.Imbalance.ToString("0.###");
                    _gridNodes.Rows.Add(n.Key, name, n.Role.ToString(), p, t, bal, state, n.ObjId);
                }
                _gridNodes.ResumeLayout();
                if (keepScroll >= 0 && _gridNodes.Rows.Count > keepScroll)
                    _gridNodes.FirstDisplayedScrollingRowIndex = keepScroll;
            }

            private void FillEdges(HydraulicResult res)
            {
                var keepScroll = _gridEdges.FirstDisplayedScrollingRowIndex;
                _gridEdges.SuspendLayout();
                _gridEdges.Rows.Clear();
                foreach (var e in res.Edges.Where(e2 => e2.ConnName == null || !e2.ConnName.EndsWith("(внутренний)"))) // v55.3 (реестр п.60): внутренние связи не в отчёте
                {
                    string q = (Math.Abs(e.Q) < 1e-9) ? "0" : (e.Q * 3600.0).ToString("0.###");
                    string dp = double.IsNaN(e.Dp) ? "—" : e.Dp.ToString("0.####");
                    string tin = double.IsNaN(e.TIn) ? "—" : e.TIn.ToString("0.#");
                    string tout = double.IsNaN(e.TOut) ? "—" : e.TOut.ToString("0.#");
                    int anchorId = ParseObjIdFromKey(e.NodeAKey);
                    _gridEdges.Rows.Add(e.ConnId, e.ConnName, q, dp, tin, tout, e.Mode, anchorId);
                }
                _gridEdges.ResumeLayout();
                if (keepScroll >= 0 && _gridEdges.Rows.Count > keepScroll)
                    _gridEdges.FirstDisplayedScrollingRowIndex = keepScroll;
            }

            private void FillDiag(HydraulicResult res)
            {
                _listDiag.BeginUpdate();
                _listDiag.Items.Clear();
                foreach (var e in res.Errors)
                {
                    var it = new ListViewItem("ОШИБКА") { ForeColor = Color.FromArgb(190, 40, 40), Tag = e };
                    it.SubItems.Add(e);
                    _listDiag.Items.Add(it);
                }
                foreach (var w in res.Warnings)
                {
                    var it = new ListViewItem("предупр.") { ForeColor = Color.FromArgb(200, 110, 10) };
                    it.SubItems.Add(w);
                    _listDiag.Items.Add(it);
                }
                _listDiag.EndUpdate();
            }

            private static int ParseObjIdFromKey(string key)
            {
                // Ключ узла: "<ObjId>:n<NozzleId>" или "cell:<ObjId>"
                if (string.IsNullOrEmpty(key)) return -1;
                int colon = key.IndexOf(':');
                if (colon <= 0) return -1;
                int id;
                if (int.TryParse(key.Substring(0, colon), out id)) return id;
                return -1;
            }

            private void Grid_CellClick(object sender, DataGridViewCellEventArgs e)
            {
                if (e.RowIndex < 0) return;
                var grid = (DataGridView)sender;
                var cell = grid.Rows[e.RowIndex].Cells["ObjId"];
                if (cell == null || cell.Value == null) return;
                int objId;
                if (!int.TryParse(cell.Value.ToString(), out objId) || objId < 0) return;
                var obj = _main._canvas.Objects.FirstOrDefault(x => x.Id == objId);
                if (obj == null) return;
                _main._canvas.SelectObject(obj);
                _main._canvas.Invalidate();
            }
        }
    }
}
// ==============================================================================



