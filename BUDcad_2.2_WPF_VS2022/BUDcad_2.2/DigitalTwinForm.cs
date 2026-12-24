

// Окно Digital Twin: теги, привязка к каналам, статус соединений.
// ============================================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace TechScheme
{
    public class DigitalTwinForm : Form
    {
        private readonly CanvasControl _canvas;
        private readonly DigitalTwinData _data;
        private readonly DigitalTwinManager _manager;

        private readonly TextBox _txtOpc;
        private readonly CheckBox _chkOpcSubs;
        private readonly NumericUpDown _numSubsPublishingMs;
        private readonly ComboBox _cmbMbTransport;
        private readonly TextBox _txtMbHost, _txtMbPort, _txtMbUnit;
        private readonly TextBox _txtSerialPort, _txtSerialBaud;
        private readonly ComboBox _cmbSerialParity, _cmbSerialStopBits;
        private readonly NumericUpDown _numSerialBits;
        private readonly TextBox _txtPoll;

        private readonly DataGridView _grid;
        private readonly Label _status;
        private readonly Button _btnConnect, _btnDisconnect;

        private readonly Panel _rtuPanel;
        private readonly Panel _tcpPanel;

        public DigitalTwinForm(CanvasControl canvas, DigitalTwinData data, DigitalTwinManager manager)
        {
            _canvas = canvas;
            _data = data;
            _manager = manager;

            Text = "BUDcad 2.2 — Digital Twin (OPC UA / Modbus TCP-RTU)";
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(1000, 740);
            MinimumSize = new Size(900, 640);
            Font = new Font("Segoe UI", 9.75f);
            BackColor = Color.FromArgb(245, 248, 252);

            int y = 10;

            // === OPC UA ====================================================================
            var grpOpc = new GroupBox { Text = "OPC UA", Location = new Point(12, y), Size = new Size(650, 100), ForeColor = Color.FromArgb(60, 70, 85) };
            var lblOpc = FormKit.Label("Endpoint:", 10, 24, 70, dark: false); // P3 UI-ревизии
            _txtOpc = new TextBox { Text = data.OpcEndpoint, Location = new Point(90, 22), Width = 400 };
            _chkOpcSubs = new CheckBox { Text = "Subscriptions (MonitoredItem) вместо polling", Location = new Point(90, 48), AutoSize = true, Checked = data.UseOpcSubscriptions };
            var lblPub = FormKit.Label("Publishing, мс:", 90, 72, 100, dark: false);
            _numSubsPublishingMs = new NumericUpDown { Minimum = 100, Maximum = 5000, Value = Math.Max(100, Math.Min(5000, data.SubscriptionPublishingMs)), Increment = 100, Location = new Point(190, 70), Width = 80, DecimalPlaces = 0 };
            grpOpc.Controls.AddRange(new Control[] { lblOpc, _txtOpc, _chkOpcSubs, lblPub, _numSubsPublishingMs });
            Controls.Add(grpOpc);
            y += 110;

            // === Modbus ====================================================================
            var grpMb = new GroupBox { Text = "Modbus", Location = new Point(12, y), Size = new Size(650, 210), ForeColor = Color.FromArgb(60, 70, 85) };
            var lblMbTrans = FormKit.Label("Транспорт:", 10, 24, 80, dark: false);
            _cmbMbTransport = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(100, 22), Width = 120 };
            _cmbMbTransport.Items.AddRange(new object[] { "TCP", "RTU" });
            _cmbMbTransport.SelectedIndex = data.ModbusTransport == "RTU" ? 1 : 0;
            _cmbMbTransport.SelectedIndexChanged += (s, e) => UpdateTransportPanels();
            var lblUnit = new Label { Text = "UnitId:", Location = new Point(240, 24), AutoSize = true };
            _txtMbUnit = new TextBox { Text = data.ModbusUnitId.ToString(), Location = new Point(290, 22), Width = 60 };
            grpMb.Controls.AddRange(new Control[] { lblMbTrans, _cmbMbTransport, lblUnit, _txtMbUnit });

            // TCP-панель
            _tcpPanel = new Panel { Location = new Point(10, 54), Size = new Size(630, 30) };
            var lblHost = new Label { Text = "Host:", Location = new Point(0, 3), AutoSize = true };
            _txtMbHost = new TextBox { Text = data.ModbusHost, Location = new Point(40, 0), Width = 200 };
            var lblPort = new Label { Text = "Порт:", Location = new Point(250, 3), AutoSize = true };
            _txtMbPort = new TextBox { Text = data.ModbusPort.ToString(), Location = new Point(290, 0), Width = 60 };
            _tcpPanel.Controls.AddRange(new Control[] { lblHost, _txtMbHost, lblPort, _txtMbPort });
            grpMb.Controls.Add(_tcpPanel);

            // RTU-панель
            _rtuPanel = new Panel { Location = new Point(10, 54), Size = new Size(630, 90) };
            var lblCom = new Label { Text = "COM:", Location = new Point(0, 3), AutoSize = true };
            _txtSerialPort = new TextBox { Text = data.SerialPortName, Location = new Point(45, 0), Width = 80 };
            var lblBaud = new Label { Text = "Baud:", Location = new Point(135, 3), AutoSize = true };
            _txtSerialBaud = new TextBox { Text = data.SerialBaudRate.ToString(), Location = new Point(175, 0), Width = 70 };
            var lblParity = new Label { Text = "Parity:", Location = new Point(255, 3), AutoSize = true };
            _cmbSerialParity = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(300, 0), Width = 80 };
            _cmbSerialParity.Items.AddRange(new object[] { "None", "Even", "Odd" });
            _cmbSerialParity.SelectedItem = data.SerialParity ?? "None";
            if (_cmbSerialParity.SelectedIndex < 0) _cmbSerialParity.SelectedIndex = 0;
            var lblBits = new Label { Text = "Data bits:", Location = new Point(390, 3), AutoSize = true };
            _numSerialBits = new NumericUpDown { Minimum = 7, Maximum = 8, Value = data.SerialDataBits == 7 ? 7 : 8, Location = new Point(455, 0), Width = 50 };
            var lblStop = new Label { Text = "Stop:", Location = new Point(515, 3), AutoSize = true };
            _cmbSerialStopBits = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(555, 0), Width = 60 };
            _cmbSerialStopBits.Items.AddRange(new object[] { "One", "Two" });
            _cmbSerialStopBits.SelectedItem = data.SerialStopBits ?? "One";
            if (_cmbSerialStopBits.SelectedIndex < 0) _cmbSerialStopBits.SelectedIndex = 0;
            var hint = new Label { Text = "Для RTU порт должен быть не занят (закройте другие программы).", Location = new Point(0, 30), AutoSize = true, ForeColor = Color.Gray };
            _rtuPanel.Controls.AddRange(new Control[] { lblCom, _txtSerialPort, lblBaud, _txtSerialBaud, lblParity, _cmbSerialParity, lblBits, _numSerialBits, lblStop, _cmbSerialStopBits, hint });
            grpMb.Controls.Add(_rtuPanel);

            // Polling
            var lblPoll = new Label { Text = "Polling (для не-subscribed), мс:", Location = new Point(10, 150), AutoSize = true };
            _txtPoll = new TextBox { Text = data.PollIntervalMs.ToString(), Location = new Point(220, 148), Width = 80 };
            grpMb.Controls.AddRange(new Control[] { lblPoll, _txtPoll });

            Controls.Add(grpMb);
            y += 220;

            UpdateTransportPanels();

            // === Кнопки подключения ========================================================
            _btnConnect = new Button { Text = "Подключить и запустить", Location = new Point(680, 20), Width = 290, Height = 40, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(0, 150, 136), ForeColor = Color.White };
            _btnConnect.FlatAppearance.BorderSize = 0;
            _btnConnect.Click += (s, e) => Connect();
            Controls.Add(_btnConnect);

            // P3 UI-ревизии: разрушающее действие — danger-токен FormKit
            _btnDisconnect = FormKit.DangerButton("Отключить", 680, 66);
            _btnDisconnect.Enabled = false;
            _btnDisconnect.Click += (s, e) => Disconnect();
            Controls.Add(_btnDisconnect);

            _status = new Label { Text = "Не подключено.", Location = new Point(680, 110), AutoSize = false, Width = 290, Height = 80, ForeColor = Color.DimGray, BorderStyle = BorderStyle.FixedSingle, BackColor = Color.White, Padding = new Padding(6) };
            Controls.Add(_status);

            // === Таблица маппинга ===========================================================
            _grid = new DataGridView
            {
                Dock = DockStyle.Bottom,
                Height = 260,
                AllowUserToAddRows = true,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                BackgroundColor = Color.White,
                BorderStyle = BorderStyle.None,
                RowHeadersWidth = 30
            };
            _grid.Columns.Add(new DataGridViewComboBoxColumn
            {
                HeaderText = "Тип",
                Name = "Kind",
                DataSource = new[] { "Измерение (PV)", "Регулятор (MV)", "Регулятор (SP)" },
                FlatStyle = FlatStyle.Flat,
                FillWeight = 120
            });
            _grid.Columns.Add(new DataGridViewComboBoxColumn
            {
                HeaderText = "Объект",
                Name = "Obj",
                DataSource = _canvas.Objects
                    .Where(o => o.Kind == ObjectKind.Sensor || o.Kind == ObjectKind.Controller)
                    .Select(o => o.Name).ToArray(),
                FlatStyle = FlatStyle.Flat,
                FillWeight = 130
            });
            _grid.Columns.Add(new DataGridViewComboBoxColumn
            {
                HeaderText = "Протокол",
                Name = "Proto",
                DataSource = new[] { "OPC", "MODBUS" },
                FlatStyle = FlatStyle.Flat,
                FillWeight = 70
            });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Адрес", Name = "Addr", FillWeight = 130 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Scale", Name = "Scale", FillWeight = 60 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Offset", Name = "Offset", FillWeight = 60 });
            _grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "Вкл", Name = "Enabled", FillWeight = 40 });

            foreach (var m in data.Mappings ?? new List<TwinMappingData>())
            {
                var obj = _canvas.Objects.FirstOrDefault(o => o.Id == m.ObjId);
                string kind = m.Kind == 1 ? "Регулятор (MV)" : (m.Kind == 2 ? "Регулятор (SP)" : "Измерение (PV)");
                _grid.Rows.Add(kind, obj?.Name ?? "?", m.Protocol == "MODBUS" ? "MODBUS" : "OPC", m.Address, m.Scale, m.Offset, m.Enabled);
            }

            // P3 UI-ревизии: подсказка — фабрика FormKit
            var hint2 = FormKit.Hint("PV (Sensor): реальное значение × Scale + Offset → HydraulicResult.\r\n" +
                       "MV (Controller): PidOutput × 100 → устройство; SP (Controller): PidSetpoint → устройство. Пишем только при изменении.", 0, 0, 660, 44);
            hint2.Dock = DockStyle.Bottom;
            hint2.Padding = new Padding(12, 6, 12, 4);

            Controls.Add(_grid);
            Controls.Add(hint2);
        }

        private void UpdateTransportPanels()
        {
            bool rtu = _cmbMbTransport.SelectedIndex == 1;
            _tcpPanel.Visible = !rtu;
            _rtuPanel.Visible = rtu;
        }

        private void Connect()
        {
            try
            {
                // Считать настройки
                _data.OpcEndpoint = _txtOpc.Text.Trim();
                _data.UseOpcSubscriptions = _chkOpcSubs.Checked;
                _data.SubscriptionPublishingMs = (int)_numSubsPublishingMs.Value;

                _data.ModbusTransport = _cmbMbTransport.SelectedIndex == 1 ? "RTU" : "TCP";
                _data.ModbusHost = _txtMbHost.Text.Trim();
                if (int.TryParse(_txtMbPort.Text, out int port)) _data.ModbusPort = port;
                if (int.TryParse(_txtMbUnit.Text, out int unit)) _data.ModbusUnitId = Math.Max(1, Math.Min(247, unit));

                _data.SerialPortName = _txtSerialPort.Text.Trim();
                if (int.TryParse(_txtSerialBaud.Text, out int baud)) _data.SerialBaudRate = baud;
                _data.SerialParity = _cmbSerialParity.SelectedItem?.ToString() ?? "None";
                _data.SerialDataBits = (int)_numSerialBits.Value;
                _data.SerialStopBits = _cmbSerialStopBits.SelectedItem?.ToString() ?? "One";

                if (int.TryParse(_txtPoll.Text, out int poll)) _data.PollIntervalMs = Math.Max(200, poll);

                // Считать маппинги
                _data.Mappings = new List<TwinMappingData>();
                foreach (DataGridViewRow row in _grid.Rows)
                {
                    if (row.IsNewRow) continue;
                    string kindStr = row.Cells["Kind"].Value?.ToString() ?? "";
                    string objName = row.Cells["Obj"].Value?.ToString() ?? "";
                    var obj = _canvas.Objects.FirstOrDefault(o => o.Name == objName);
                    if (obj == null) continue;

                    double scale = 1.0, offset = 0.0;
                    double.TryParse(row.Cells["Scale"].Value?.ToString(), out scale);
                    double.TryParse(row.Cells["Offset"].Value?.ToString(), out offset);
                    bool enabled = row.Cells["Enabled"].Value is bool b && b;

                    int kind = kindStr.Contains("SP") ? 2 : (kindStr.Contains("MV") ? 1 : 0);

                    _data.Mappings.Add(new TwinMappingData
                    {
                        ObjId = obj.Id,
                        Kind = kind,
                        Protocol = (row.Cells["Proto"].Value?.ToString() ?? "OPC") == "MODBUS" ? "MODBUS" : "OPC",
                        Address = row.Cells["Addr"].Value?.ToString() ?? "",
                        Scale = scale == 0 ? 1.0 : scale,
                        Offset = offset,
                        Enabled = enabled
                    });
                }

                _manager.Log -= OnManagerLog;
                _manager.Log += OnManagerLog;

                _status.Text = "Подключение…";
                _btnConnect.Enabled = false;

                var task = _manager.ConfigureAndStartAsync(_data, _canvas.Objects);
                task.ContinueWith(t =>
                {
                    if (t.IsFaulted)
                    {
                        _status.Text = "Ошибка: " + t.Exception?.GetBaseException().Message;
                        _btnConnect.Enabled = true;
                        return;
                    }
                    bool ok = t.Result;
                    _status.Text = ok ? "Подключено и запущено.\r\n" + StatusSummary() : "Не удалось подключиться.\r\n" + _manager.OpcError + " " + _manager.ModbusError;
                    _btnConnect.Enabled = !ok;
                    _btnDisconnect.Enabled = ok;
                }, TaskScheduler.FromCurrentSynchronizationContext());
            }
            catch (Exception ex) { _status.Text = "Ошибка: " + ex.Message; _btnConnect.Enabled = true; }
        }

        private string StatusSummary()
        {
            var lines = new List<string>();
            if (_manager.OpcConnected) lines.Add("OPC: ✓" + (_manager.OpcSubscriptionsActive ? $" ({_manager.OpcSubscriptionCount} подписок)" : " (polling)"));
            if (_manager.ModbusConnected) lines.Add("Modbus: ✓ (" + _data.ModbusTransport + ")");
            return string.Join("\r\n", lines);
        }

        private void OnManagerLog(string msg)
        {
            // Асинхронный лог после закрытия формы — BeginInvoke на disposed-контроле даёт ObjectDisposedException (ревью v13 п.8)
            if (IsDisposed || Disposing) return;
            if (InvokeRequired) { if (!IsDisposed) BeginInvoke(new Action(() => OnManagerLog(msg))); return; }
            _status.Text = msg;
        }

        private void Disconnect()
        {
            _manager.Stop();
            _status.Text = "Отключено.";
            _btnConnect.Enabled = true;
            _btnDisconnect.Enabled = false;
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            _manager.Log -= OnManagerLog;
        }
    }
}
// ==============================================================================

// ==============================================================================

// ==============================================================================



