

// v67 (п.1, фаза 2.2 — план XXIII (д)): окно Specs/Monitor колонны-абсорбера —
// ТОЛЬКО ПРОСМОТР: профиль тарелок (P/T/L/V/уровень/состав), статус сходимости,
// волна расчёта (тик-бюджет), точки подключения (ColumnFlows). Редактирование —
// в панели свойств объекта; здесь — живой снимок раз в 500 мс.
// Текст снапшота — статический хелпер ColumnEngine.BuildSnapshot (эталоны без WinForms
// — урок v66: WinForms-типы недоступны на Linux-прогонах).
// ==============================================================================
using System;
using System.Drawing;
using System.Windows.Forms;

namespace TechScheme
{
    public class ColumnMonitorWindow : Form
    {
        private readonly SceneObject _obj;
        private readonly TextBox _view = new TextBox();
        private readonly Timer _timer = new Timer { Interval = 500 };
        private Label _statusLabel78; // v78 (КП2.1-С6): цветная строка статуса сходимости

        public ColumnMonitorWindow(SceneObject obj)
        {
            _obj = obj;
            Text = "Монитор колонны — " + (string.IsNullOrEmpty(obj.Name) ? "объект" : obj.Name);
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(680, 560);
            MinimumSize = new Size(560, 440);
            Font = new Font("Segoe UI", 9f);
            BackColor = Color.FromArgb(24, 26, 32);
            _view.Multiline = true; _view.ReadOnly = true; _view.ScrollBars = ScrollBars.Both;
            _view.WordWrap = false; _view.Dock = DockStyle.Fill;
            _view.Font = new Font("Consolas", 9.25f);
            _view.BackColor = Color.FromArgb(24, 26, 32);
            _view.ForeColor = Color.FromArgb(225, 230, 240);
            // v78 (КП2.1-С6): строка статуса внизу окна — цвет по статусу (зелёный/янтарный/красный),
            // без модалок (решение владельца). Порядок: сначала Bottom-контрол, затем Fill.
            _statusLabel78 = new Label
            {
                Dock = DockStyle.Bottom,
                Height = 26,
                TextAlign = ContentAlignment.MiddleCenter,
                Font = new Font("Segoe UI Semibold", 9.5f),
                ForeColor = Color.FromArgb(20, 22, 26),
                BackColor = Color.FromArgb(230, 185, 60)
            };
            Controls.Add(_statusLabel78);
            Controls.Add(_view);
            RefreshView();
            _timer.Tick += (s, e) => RefreshView();
            _timer.Start();
            FormClosed += (s, e) => { try { _timer.Stop(); _timer.Dispose(); } catch { /* v67: закрытие окна после Dispose контейнера — таймер уже мёртв; глотать нечего (selfcheck: не EMPTY) */ } };
        }

        private void RefreshView()
        {
            _view.Text = ColumnEngine.BuildSnapshot(_obj);
            // v78 (КП2.1-С6): статус и цвет строки — по составной метрике колонны
            var st78 = ColumnEngine.ConvStatusLive(_obj);
            _statusLabel78.Text = "Сходимость: " + st78.Item1;
            _statusLabel78.BackColor = Color.FromArgb(st78.Item2, st78.Item3, st78.Item4);
        }
    }
}



