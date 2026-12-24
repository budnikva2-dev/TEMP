

// P4 (PSR XLIX): немодальный док-инспектор выделенного объекта (палитра Ctrl+1).
// Первая итерация: панель чтения свойств живого объекта — без модального диалога:
// • заголовок — тип объекта;
// • «Общее» — имя (live-правка) и высотная отметка;
// • «Состояние» — ключевые значения по типу объекта (обновляются при тике симуляции);
// • действие «Полные свойства…» — открывает окно ObjectPropertiesForm.
// Канва НЕ затрагивается: панель — отдельный Control с Dock=Right в MainForm.
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace TechScheme
{
    public class InspectorPanel : UserControl
    {
        private static readonly Color PanelColor = Color.FromArgb(40, 44, 52);

        /// <summary>Запрошено окно полных свойств текущего объекта.</summary>
        public event EventHandler PropertiesRequested;

        /// <summary>Имя объекта изменено через панель (MainForm перерисовывает канву).</summary>
        public event Action NameChanged;

        private SceneObject _obj;
        private readonly Panel _scroll;
        private readonly List<Label> _valueLabels = new List<Label>();
        private readonly List<Func<string>> _valueGetters = new List<Func<string>>();

        public InspectorPanel()
        {
            Dock = DockStyle.Fill;
            BackColor = PanelColor;
            Font = new Font("Segoe UI", 9.75f);
            _scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = PanelColor };
            Controls.Add(_scroll);
            Refresh(null);
        }

        /// <summary>Перестроить панель под объект (или пустое состояние).</summary>
        public void Refresh(SceneObject o)
        {
            _obj = o;
            foreach (Control c in _scroll.Controls) c.Dispose();
            _scroll.Controls.Clear();
            _valueLabels.Clear();
            _valueGetters.Clear();

            int content = _scroll.ClientSize.Width > 100 ? _scroll.ClientSize.Width - 24 : 276;
            int fieldX = 12 + FormKit.LabelWidth;
            int y = 8;

            if (o == null)
            {
                _scroll.Controls.Add(FormKit.Hint("Выделите объект на канве — его ключевые свойства появятся здесь.\r\nCtrl+1 — показать/скрыть панель.", 12, y, content, 48));
                return;
            }

            _scroll.Controls.Add(FormKit.SectionHeader(SceneObject.KindTitle(o.Kind), content, true, null, dark: true));
            y += 38;

            // «Общее» — имя и тип
            _scroll.Controls.Add(FormKit.Label("Имя:", 12, y, dark: true));
            var tb = new TextBox { Location = new Point(fieldX, y), Width = Math.Max(80, content - FormKit.LabelWidth - 12), Text = o.Name ?? "" };
            tb.TextChanged += (s, e) =>
            {
                if (_obj == null) return;
                _obj.Name = tb.Text;
                NameChanged?.Invoke();
            };
            _scroll.Controls.Add(tb);
            y += 34;
            AddValueRow("Тип:", () => SceneObject.KindTitle(_obj.Kind), ref y);
            AddValueRow("Высотная отметка, м:", () => _obj.Elevation.ToString("0.###"), ref y);
            y += 12;

            // «Состояние» — значения по типу объекта
            _scroll.Controls.Add(FormKit.SectionHeader("Состояние", content, true, null, dark: true));
            y += 38;
            AddValueRow("Давление, бар:", () => _obj.Pressure.ToString("0.###"), ref y);
            AddValueRow("Температура, °C:", () => _obj.Temperature.ToString("0.#"), ref y);
            switch (o.Kind)
            {
                case ObjectKind.Tank:
                case ObjectKind.Separator:
                case ObjectKind.Column:
                    AddValueRow("Уровень, %:", () => (_obj.LiquidLevel * 100).ToString("0.#"), ref y);
                    AddValueRow("Газ, кг:", () => _obj.VaporMass.ToString("0.##"), ref y);
                    AddValueRow("Жидкость (УВ), кг:", () => _obj.LiquidMass.ToString("0.##"), ref y);
                    AddValueRow("Вода, кг:", () => _obj.WaterMass.ToString("0.##"), ref y);
                    break;
                case ObjectKind.Pump:
                    AddValueRow("Расход макс., м³/ч:", () => _obj.PumpMaxFlow.ToString("0.#"), ref y);
                    AddValueRow("Напор макс., м:", () => _obj.PumpMaxDp.ToString("0.##"), ref y);
                    AddValueRow("ЧРП, %:", () => _obj.PumpDutyPercent.ToString("0.#"), ref y);
                    AddValueRow("Насос:", () => _obj.PumpRunning ? "работает" : "остановлен", ref y);
                    break;
                case ObjectKind.Sensor:
                    AddValueRow("Тип датчика:", () => _obj.SensorType.ToString(), ref y);
                    AddValueRow("Последнее значение:", () => _obj.SensorHistory != null && _obj.SensorHistory.Count > 0
                        ? _obj.SensorHistory[_obj.SensorHistory.Count - 1].ToString("0.###") : "—", ref y);
                    break;
                case ObjectKind.Controller:
                    AddValueRow("Режим:", () => _obj.PidMode.ToString(), ref y);
                    AddValueRow("Уставка SP:", () => _obj.PidSetpoint.ToString("0.###"), ref y);
                    AddValueRow("Выход MV:", () => _obj.PidOutput.ToString("0.###"), ref y);
                    AddValueRow("Kp / Ti / Td:", () => _obj.PidKp.ToString("0.##") + " / " + _obj.PidTi.ToString("0.#") + " / " + _obj.PidTd.ToString("0.#"), ref y);
                    break;
                case ObjectKind.Furnace:
                    AddValueRow("КПД, %:", () => (_obj.FurnaceConfig != null ? _obj.FurnaceConfig.Efficiency * 100 : 0).ToString("0.#"), ref y);
                    AddValueRow("Топливо, нм³/ч:", () => (_obj.FurnaceConfig != null ? _obj.FurnaceConfig.FuelFlowNm3h : 0).ToString("0.#"), ref y);
                    break;
                case ObjectKind.Reactor:
                    AddValueRow("Модель:", () => _obj.ReactorModel, ref y);
                    break;
                case ObjectKind.HeatExchanger:
                    AddValueRow("kF, Вт/К:", () => _obj.HxKF.ToString("0.#"), ref y);
                    break;
                case ObjectKind.CalcTerminal:
                    AddValueRow("Метод:", () => string.IsNullOrEmpty(_obj.TerminalMethodName) ? "не загружен" : _obj.TerminalMethodName, ref y);
                    AddValueRow("Статус метода:", () => _obj.TerminalMethodStatus, ref y);
                    break;
                case ObjectKind.TerminalPoint:
                    AddValueRow("Алармы (низ/верх):", () =>
                        (double.IsNaN(_obj.AlarmLow) ? "—" : _obj.AlarmLow.ToString("0.##")) + " / " +
                        (double.IsNaN(_obj.AlarmHigh) ? "—" : _obj.AlarmHigh.ToString("0.##")), ref y);
                    break;
            }
            y += 12;

            // Действия
            var btn = FormKit.PrimaryButton("Полные свойства…", 12, y);
            btn.Click += (s, e) => PropertiesRequested?.Invoke(this, EventArgs.Empty);
            _scroll.Controls.Add(btn);
        }

        private void AddValueRow(string title, Func<string> get, ref int y)
        {
            _scroll.Controls.Add(FormKit.Label(title, 12, y, dark: true));
            int content = _scroll.ClientSize.Width > 100 ? _scroll.ClientSize.Width - 24 : 276;
            var v = new Label
            {
                Location = new Point(12 + FormKit.LabelWidth, y + 3),
                AutoSize = false,
                Width = Math.Max(80, content - FormKit.LabelWidth - 12),
                Height = 24,
                ForeColor = FormKit.FieldTextColor,
                TextAlign = ContentAlignment.MiddleLeft
            };
            v.Text = Safe(get);
            _valueLabels.Add(v);
            _valueGetters.Add(get);
            _scroll.Controls.Add(v);
            y += 28;
        }

        private static string Safe(Func<string> f)
        {
            try { return f() ?? "—"; } catch { return "—"; }
        }

        /// <summary>Обновить только значения (без пересборки) — тик симуляции.</summary>
        public void RefreshValues()
        {
            if (_obj == null) return;
            for (int i = 0; i < _valueLabels.Count && i < _valueGetters.Count; i++)
                _valueLabels[i].Text = Safe(_valueGetters[i]);
        }
    }
}
// ==============================================================================



