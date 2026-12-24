

// Окно автотюнера ПИД: запуск, трассировка итераций, применение найденных Kp/Ti/Td.
// ============================================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace TechScheme
{
    public class PidTunerForm : Form
    {
        private readonly SceneObject _controller;
        private readonly List<SceneObject> _objects;
        private readonly List<SceneConnection> _connections;
        private readonly CanvasControl _canvas;

        private readonly NumericUpDown _numTicks, _numDt, _numIterations;
        private readonly Button _btnRun, _btnApply, _btnClose;
        private readonly ProgressBar _progress;
        private readonly Label _status;
        private readonly TextBox _traceBox;

        private PidTuneResult _result;
        private bool _running;
        private readonly HydraulicsData _hyd;

        public PidTunerForm(SceneObject controller, List<SceneObject> objects, List<SceneConnection> connections, CanvasControl canvas, HydraulicsData hyd = null)
        {
            _hyd = hyd;
            _controller = controller;
            _objects = objects;
            _connections = connections;
            _canvas = canvas;

            Text = "BUDcad 2.2 — Автонастройка ПИД: " + controller.Name;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(560, 520);
            MinimumSize = new Size(500, 460);
            Font = new Font("Segoe UI", 9.75f);
            BackColor = Color.FromArgb(245, 248, 252);

            int y = 12;
            var head = FormKit.Hint("Настройка методом Nelder–Mead по критерию IAE.\r\n" +
                       "Критерий: сумма |SP−PV|·dt за N тиков симуляции. Меньше — лучше.", 12, y, 520, 40, dark: false);
            Controls.Add(head);
            y += 44;

            // Тики
            var lblTicks = FormKit.Label("Длительность симуляции (тиков):", 12, y, 220, dark: false);
            _numTicks = new NumericUpDown { Minimum = 20, Maximum = 500, Value = 100, Location = new Point(240, y), Width = 90, DecimalPlaces = 0 };
            Controls.Add(lblTicks); Controls.Add(_numTicks);
            y += 30;

            // dt
            var lblDt = FormKit.Label("Шаг симуляции dt, с:", 12, y, 220, dark: false);
            _numDt = new NumericUpDown { Minimum = 0.1m, Maximum = 10m, Value = (decimal)SimTickProfile.DefaultTickSeconds, Increment = 0.1m, DecimalPlaces = 2, Location = new Point(240, y), Width = 90 };
            Controls.Add(lblDt); Controls.Add(_numDt);
            y += 30;

            // Итерации
            var lblIter = FormKit.Label("Макс. итераций оптимизатора:", 12, y, 220, dark: false);
            _numIterations = new NumericUpDown { Minimum = 20, Maximum = 400, Value = 80, Location = new Point(240, y), Width = 90, DecimalPlaces = 0 };
            Controls.Add(lblIter); Controls.Add(_numIterations);
            y += 34;

            // Кнопка запуска
            _btnRun = FormKit.PrimaryButton("Запустить автонастройку", 12, y);
            _btnRun.Cursor = Cursors.Hand;
            _btnRun.Click += (s, e) => RunTuning();
            Controls.Add(_btnRun);
            y += 42;

            // ProgressBar
            _progress = new ProgressBar { Location = new Point(12, y), Width = 520, Height = 18, Style = ProgressBarStyle.Marquee, MarqueeAnimationSpeed = 0, Visible = false };
            Controls.Add(_progress);
            y += 24;

            // Статус
            _status = new Label { Text = "Готово к запуску.", Location = new Point(12, y), AutoSize = false, Size = new Size(520, 36), ForeColor = Color.FromArgb(60, 70, 85), Font = new Font("Segoe UI", 9.5f, FontStyle.Italic) };
            Controls.Add(_status);
            y += 40;

            // Лог
            _traceBox = new TextBox { Location = new Point(12, y), Width = 520, Height = 200, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = Color.White, Font = new Font("Consolas", 9f), BorderStyle = BorderStyle.FixedSingle };
            Controls.Add(_traceBox);

            // Нижние кнопки
            var bottom = new FlowLayoutPanel { Location = new Point(12, 448), Width = 520, Height = 40, FlowDirection = FlowDirection.RightToLeft };
            _btnClose = FormKit.NeutralButton("Закрыть", 0, 0);
            _btnClose.Height = 30;
            _btnClose.DialogResult = DialogResult.Cancel;
            _btnApply = FormKit.PrimaryButton("Применить результат", 0, 0);
            _btnApply.Height = 30;
            _btnApply.Enabled = false;
            _btnApply.Click += (s, e) => ApplyResult();
            bottom.Controls.Add(_btnClose);
            bottom.Controls.Add(_btnApply);
            Controls.Add(bottom);
            CancelButton = _btnClose;
        }

        private void RunTuning()
        {
            if (_running) return;

            // Настройки тика — тот же профиль, что и в рантайме (ревью п.2.14):
            // итерации GGA, шум и шаг совпадают с MainForm.OnSimTick.
            // Настройки прогона — точно как в рантайме (ревью v11: Tolerance/Ambient/Relaxation больше не литералы)
            double relax = _hyd != null
                ? Math.Max(0.05, Math.Min(1.0, _hyd.RelaxationFactor < 1.0 ? _hyd.RelaxationFactor : 0.2))
                : 0.2;
            var settings = new HydraulicSettings
            {
                MaxIterations = SimTickProfile.MaxIterationsPerTick,
                Tolerance = _hyd?.ConvergenceTolerance ?? 1e-6,
                AmbientTemperature = _hyd?.AmbientTemperature ?? 20.0,
                UsePR = _hyd?.UsePR ?? false, // v70 (п.27)
                UseLocalResistance = _hyd?.UseLocalResistance ?? false,
                RelaxationFactor = relax,
                MinPressureBar = SimTickProfile.MinPressureBar,
                SimMode = SimTickProfile.SimMode,
                DynamicCapacity = _hyd?.DynamicCapacity ?? false,
                ReffMax = SimTickProfile.EffectiveReffMax(_hyd?.ReffMax ?? 1e12), // v30
                AddNoise = SimTickProfile.AddNoise,
                NoiseAmplitude = SimTickProfile.NoiseAmplitude
            };

            int ticks = (int)_numTicks.Value;
            double dt = (double)_numDt.Value;
            int iterations = (int)_numIterations.Value;

            // Прогресс через IProgress
            var progress = new Progress<string>(msg =>
            {
                _status.Text = msg;
                _traceBox.AppendText(msg + Environment.NewLine);
            });

            // Сброс
            _traceBox.Clear();
            _btnRun.Enabled = false;
            _btnApply.Enabled = false;
            _progress.Style = ProgressBarStyle.Marquee;
            _progress.MarqueeAnimationSpeed = 30;
            _progress.Visible = true;
            _status.Text = "Запуск…";
            _running = true;

            var controller = _controller;
            // Глубокие копии (ревью v12 п.11): тьюнер мутирует копии, а не живую сцену.
            // Контроллер — копия тоже; результат (Kp/Ti/Td) применяется к живому контроллеру
            // в ApplyResult (UI-поток) после успешного прогона.
            var objects = _objects.Select(o => o.Clone()).ToList();
            var connections = _connections.Select(c => c.Clone()).ToList();
            var controllerCopy = objects.FirstOrDefault(o => o.Id == _controller.Id) ?? _controller.Clone();
            // Прогрев начального состояния (ревью v14 п.5): вместо пустого SimulationState пересчитываем
            // стационарный результат на копии сцены — тем же профилем, что и StartSimulation.res0.
            // IAE кандидатов больше не включает стартовый переходный процесс, метрика честная.
            HydraulicResult initialResult;
            var settings0 = new HydraulicSettings
            {
                MaxIterations = 100,
                Tolerance = _hyd.ConvergenceTolerance,
                AmbientTemperature = _hyd.AmbientTemperature,
                UseLocalResistance = _hyd.UseLocalResistance,
                UsePR = _hyd.UsePR, // v70 (п.27)
                ReffMax = SimTickProfile.EffectiveReffMax(_hyd.ReffMax), // v29: миграция
                SimMode = false
            };
            initialResult = HydraulicEngine.Calculate(objects, connections, settings0);

            Task.Run(() =>
            {
                return PidTuner.Tune(controllerCopy, objects, connections, settings, initialResult, ticks, dt, iterations, progress);
            }).ContinueWith(t =>
            {
                _running = false;
                _progress.MarqueeAnimationSpeed = 0;
                _progress.Visible = false;
                _btnRun.Enabled = true;

                if (t.IsFaulted)
                {
                    var ex = t.Exception?.GetBaseException() ?? new Exception("неизвестная ошибка");
                    _status.Text = "ОШИБКА: " + ex.Message;
                    _traceBox.AppendText("ОШИБКА: " + ex.Message + Environment.NewLine);
                    return;
                }

                // v58.3.2 (В3-б): .Result после проверенного IsFaulted — задача завершена
                // успешно, UI-планировчик задан (TaskScheduler.FromCurrentSynchronizationContext),
                // deadlock невозможен. ContinueWith-паттерн сохранён (замена на async/await
                // требует каскадной переделки обработчиков формы).
                _result = t.Result;
                _status.Text = _result.Message;
                _traceBox.AppendText(_result.Message + Environment.NewLine);
                _traceBox.AppendText($"Вычислений: {_result.Evaluations}, итераций: {_result.Iterations}{Environment.NewLine}");
                foreach (var line in _result.Trace) _traceBox.AppendText(line + Environment.NewLine);

                if (_result.Converged && _result.FinalIae < _result.InitialIae)
                {
                    _btnApply.Enabled = true;
                    _traceBox.AppendText("Нажмите «Применить результат», чтобы записать Kp/Ti/Td в контроллер." + Environment.NewLine);
                }
                else if (!_result.Converged)
                {
                    _traceBox.AppendText("Оптимизатор не сошёлся. Применение заблокировано." + Environment.NewLine);
                }
                else
                {
                    _traceBox.AppendText("Оптимизатор не улучшил IAE — исходные параметры уже хорошие." + Environment.NewLine);
                }
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        private void ApplyResult()
        {
            if (_result == null || !_result.Converged) return;
            _controller.PidKp = _result.BestKp;
            _controller.PidTi = _result.BestTi;
            _controller.PidTd = _result.BestTd;
            _controller.PidIae = 0;
            _controller.PidIntegral = 0;
            _controller.PidPrevError = 0;
            _controller.PidOutput = 0;
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
// ==============================================================================

// ==============================================================================

// ==============================================================================



