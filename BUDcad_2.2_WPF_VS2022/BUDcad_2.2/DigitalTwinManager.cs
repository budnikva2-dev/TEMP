

﻿
// ============================================================================
// BUDcad_2.1 — DigitalTwinManager.cs
// Цифровой двойник: OPC UA (подписки на узлы) и Modbus TCP (опрос регистров),
// Offset/Scale для привязки тегов к каналам симуляции.
// ============================================================================
using NModbus;
using NModbus.Device;
using NModbus.IO;
using NModbus.Serial;
using Opc.Ua;
using Opc.Ua.Client;
using Opc.Ua.Configuration;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO.Ports;
using System.Linq;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace TechScheme
{
    public enum TwinKind { Sensor = 0, Controller = 1, ControllerSP = 2 }
    public enum TwinProtocol { OPC, MODBUS }

    public class TwinMapping
    {
        public SceneObject Object { get; set; }
        public TwinKind Kind { get; set; }
        public TwinProtocol Protocol { get; set; }
        public string Address { get; set; } = "";
        public double Scale { get; set; } = 1.0;
        public double Offset { get; set; } = 0.0;
        public bool Enabled { get; set; } = true;

        public double LastWrittenValue { get; set; } = double.NaN;
        public bool ShouldWrite(double value) => double.IsNaN(LastWrittenValue) || Math.Abs(LastWrittenValue - value) > 1e-6;
        public void MarkWritten(double value) => LastWrittenValue = value;
    }

    public interface IDeviceClient : IDisposable
    {
        bool IsConnected { get; }
        string LastError { get; }
        Task<bool> ConnectAsync();
        Task<double?> ReadAsync(string address);
        Task<bool> WriteAsync(string address, double value);
    }

    public interface ISubscriptionDevice : IDeviceClient
    {
        Task<bool> SetupSubscriptionsAsync(IEnumerable<string> nodeIds, int publishingMs, Action<string, double> onChange);
        double? GetSubscriptionValue(string nodeId);
    }

    // =====================================================================
    //  Modbus TCP
    // =====================================================================
    public class ModbusTcpDevice : IDeviceClient
    {
        private readonly string _host;
        private readonly int _port;
        private readonly byte _unitId;
        private TcpClient _tcp;
        private IModbusMaster _master;

        public bool IsConnected => _tcp?.Connected == true && _master != null;
        public string LastError { get; private set; } = "";

        public ModbusTcpDevice(string host, int port, int unitId)
        {
            _host = host; _port = port; _unitId = (byte)Math.Max(1, Math.Min(247, unitId));
        }

        public async Task<bool> ConnectAsync()
        {
            try
            {
                Dispose();
                _tcp = new TcpClient();
                var connectTask = _tcp.ConnectAsync(_host, _port);
                var completed = await Task.WhenAny(connectTask, Task.Delay(5000));
                if (completed != connectTask) { LastError = "Modbus TCP: таймаут подключения"; return false; }

                var factory = new ModbusFactory();
                _master = factory.CreateMaster(_tcp);

                LastError = "";
                return true;
            }
            catch (Exception ex) { LastError = "Modbus TCP: " + ex.Message; return false; }
        }

        public Task<double?> ReadAsync(string address) => Task.Run<double?>(() =>
        {
            try
            {
                if (_master == null) return null;
                ushort reg = ParseAddress(address);
                ushort[] res = _master.ReadHoldingRegisters(_unitId, reg, 1);
                if (res == null || res.Length == 0) return null;
                return (double)unchecked((short)res[0]);
            }
            catch (Exception ex) { LastError = "Modbus read: " + ex.Message; return null; }
        });

        public Task<bool> WriteAsync(string address, double value) => Task.Run(() =>
        {
            try
            {
                if (_master == null) return false;
                ushort reg = ParseAddress(address);
                short raw = (short)Math.Round(value);
                _master.WriteSingleRegister(_unitId, reg, unchecked((ushort)raw));
                return true;
            }
            catch (Exception ex) { LastError = "Modbus write: " + ex.Message; return false; }
        });

        internal static ushort ParseAddress(string address)
        {
            if (string.IsNullOrWhiteSpace(address)) return 0;
            string a = address.Trim();
            int colon = a.IndexOf(':');
            if (colon >= 0) a = a.Substring(0, colon);
            if (int.TryParse(a, out int v))
            {
                if (v >= 40001 && v <= 49999) return (ushort)(v - 40001);
                return (ushort)Math.Max(0, Math.Min(65535, v));
            }
            return 0;
        }

        public void Dispose()
        {
            try { _master?.Dispose(); } catch { /* страховка v55.18: teardown соединения: сбой освобождения не влияет на расчёт и не должен ронять UI */ }
            try { _tcp?.Close(); } catch { /* страховка v55.18: teardown соединения: сбой освобождения не влияет на расчёт и не должен ронять UI */ }
            _master = null; _tcp = null;
        }
    }

    // =====================================================================
    //  Modbus RTU (SerialPort)
    // =====================================================================
    public class ModbusRtuDevice : IDeviceClient
    {
        private readonly string _portName;
        private readonly int _baudRate;
        private readonly Parity _parity;
        private readonly int _dataBits;
        private readonly StopBits _stopBits;
        private readonly byte _unitId;
        private SerialPort _serial;
        private IModbusMaster _master;

        public bool IsConnected => _serial?.IsOpen == true && _master != null;
        public string LastError { get; private set; } = "";

        public ModbusRtuDevice(string portName, int baudRate, string parity, int dataBits, string stopBits, int unitId)
        {
            _portName = portName;
            _baudRate = baudRate <= 0 ? 9600 : baudRate;
            _parity = parity == "Even" ? Parity.Even : (parity == "Odd" ? Parity.Odd : Parity.None);
            _dataBits = dataBits == 7 ? 7 : 8;
            _stopBits = stopBits == "Two" ? StopBits.Two : StopBits.One;
            _unitId = (byte)Math.Max(1, Math.Min(247, unitId));
        }

        public async Task<bool> ConnectAsync()
        {
            try
            {
                Dispose();
                _serial = new SerialPort(_portName, _baudRate, _parity, _dataBits, _stopBits)
                {
                    ReadTimeout = 2000,
                    WriteTimeout = 2000
                };
                _serial.Open();

                var factory = new ModbusFactory();
                var adapter = new SerialPortAdapter(_serial);
                _master = factory.CreateRtuMaster(adapter);
                _master.Transport.ReadTimeout = 2000;
                _master.Transport.WriteTimeout = 2000;
                LastError = "";
                return await Task.FromResult(true);
            }
            catch (Exception ex)
            {
                LastError = "Modbus RTU: " + ex.Message;
                return false;
            }
        }

        public Task<double?> ReadAsync(string address) => Task.Run<double?>(() =>
        {
            try
            {
                if (_master == null) return null;
                ushort reg = ModbusTcpDevice.ParseAddress(address);
                ushort[] res = _master.ReadHoldingRegisters(_unitId, reg, 1);
                if (res == null || res.Length == 0) return null;
                return (double)unchecked((short)res[0]);
            }
            catch (Exception ex) { LastError = "Modbus RTU read: " + ex.Message; return null; }
        });

        public Task<bool> WriteAsync(string address, double value) => Task.Run(() =>
        {
            try
            {
                if (_master == null) return false;
                ushort reg = ModbusTcpDevice.ParseAddress(address);
                short raw = (short)Math.Round(value);
                _master.WriteSingleRegister(_unitId, reg, unchecked((ushort)raw));
                return true;
            }
            catch (Exception ex) { LastError = "Modbus RTU write: " + ex.Message; return false; }
        });

        public void Dispose()
        {
            try { _master?.Dispose(); } catch { /* страховка v55.18: teardown соединения: сбой освобождения не влияет на расчёт и не должен ронять UI */ }
            try { if (_serial != null && _serial.IsOpen) _serial.Close(); } catch { /* страховка v55.18: teardown соединения: сбой освобождения не влияет на расчёт и не должен ронять UI */ }
            try { _serial?.Dispose(); } catch { /* страховка v55.18: teardown соединения: сбой освобождения не влияет на расчёт и не должен ронять UI */ }
            _master = null; _serial = null;
        }
    }

    // =====================================================================
    //  OPC UA (polling + subscriptions)
    // =====================================================================
    public class OpcUaDevice : IDeviceClient, ISubscriptionDevice
    {
        private readonly string _endpoint;
        private Opc.Ua.Client.Session _session;
        private Opc.Ua.ApplicationConfiguration _config;

        private Opc.Ua.Client.Subscription _subscription;
        private readonly Dictionary<string, Opc.Ua.Client.MonitoredItem> _subscriptionItems = new Dictionary<string, Opc.Ua.Client.MonitoredItem>();
        private readonly Dictionary<string, double> _subscriptionCache = new Dictionary<string, double>();
        private readonly object _cacheLock = new object();
        private int _publishingMs = 500;

        public bool IsConnected => _session != null && _session.Connected;
        public string LastError { get; private set; } = "";
        public bool HasSubscription => _subscription != null && _subscription.Created;
        public int SubscriptionItemCount => _subscriptionItems.Count;

        public OpcUaDevice(string endpoint) { _endpoint = endpoint; }

        public async Task<bool> ConnectAsync()
        {
            // v58.3.2 (В3): lambda → async-лямбда: внутри появились await (см. В3-комментарии
            // в теле). Task.Run сохранён: конфигурация/endpoint-поиск остаются вне UI-потока.
            return await Task.Run(async () =>
            {
                try
                {
                    Dispose();

                    var config = new Opc.Ua.ApplicationConfiguration
                    {
                        ApplicationName = "BUDcad_2.1",
                        ApplicationUri = "urn:BUDcad:2.1",
                        SecurityConfiguration = new Opc.Ua.SecurityConfiguration
                        {
                            AutoAcceptUntrustedCertificates = true,
                            RejectSHA1SignedCertificates = false,
                            MinimumCertificateKeySize = 1024
                        },
                        TransportConfigurations = new Opc.Ua.TransportConfigurationCollection(),
                        TransportQuotas = new Opc.Ua.TransportQuotas { OperationTimeout = 15000 },
                        ClientConfiguration = new Opc.Ua.ClientConfiguration { DefaultSessionTimeout = 60000 },
                        TraceConfiguration = new Opc.Ua.TraceConfiguration()
                    };
                    config.CertificateValidator.CertificateValidation += (s, e) => e.Accept = true;

                    var certificate = new Opc.Ua.CertificateIdentifier
                    {
                        StoreType = "Directory",
                        StorePath = "%LocalApplicationData%\\BUDcad\\pki\\own",
                        SubjectName = "CN=BUDcad_2.1"
                    };
                    config.SecurityConfiguration.ApplicationCertificate = certificate;

                    if (!System.IO.File.Exists(System.IO.Path.Combine(
                        Environment.ExpandEnvironmentVariables("%LocalApplicationData%"),
                        "BUDcad", "pki", "own", "cert.der")))
                    {
                        try
                        {
                            var app = new Opc.Ua.Configuration.ApplicationInstance();
                            app.ApplicationName = "BUDcad_2.1";
                            app.ApplicationType = Opc.Ua.ApplicationType.Client;
                            app.ApplicationConfiguration = config;
                            // v58.3.2 (В3): await вместо .Wait(5000) — sync-over-async внутри
                            // Task.Run резервирует поток пула и при недоступном endpointе OPC UA
                            // может затупить машину состояний переподключения; таймаут сохранён.
                            await app.CheckApplicationInstanceCertificate(true, 1024).WaitAsync(TimeSpan.FromMilliseconds(5000)).ConfigureAwait(false);
                        }
                        catch { /* страховка v55.18: сертификат не критичен для попытки подключения (useSecurity=false) */ }
                    }

                    var endpointDescription = Opc.Ua.Client.CoreClientUtils.SelectEndpoint(_endpoint, useSecurity: false, discoverTimeout: 5000);
                    var endpointConfiguration = Opc.Ua.EndpointConfiguration.Create(config);
                    var endpoint = new Opc.Ua.ConfiguredEndpoint(null, endpointDescription, endpointConfiguration);

                    // v58.3.2 (В3): await вместо .Result — Session.Create возвращает Task;
                    // блокировка .Result внутри Task.Run не давала deadlock на UI-контексте
                    // (sync-контекста нет), но связывала поток пула и прятала агрегированные
                    // исключения (AggregateException обёртка). Прямой await: честный путь ошибок.
                    _session = await Opc.Ua.Client.Session.Create(
                        config,
                        endpoint,
                        updateBeforeConnect: false,
                        sessionName: "BUDcad_2.1 Twin",
                        sessionTimeout: 60000,
                        identity: new Opc.Ua.UserIdentity(),
                        preferredLocales: null).ConfigureAwait(false);

                    _config = config;
                    LastError = "";
                    return _session != null && _session.Connected;
                }
                catch (Exception ex)
                {
                    LastError = "OPC UA connect: " + (ex.InnerException?.Message ?? ex.Message);
                    return false;
                }
            });
        }

        public Task<double?> ReadAsync(string address)
        {
            return Task.Run<double?>(() =>
            {
                try
                {
                    if (_session == null || !_session.Connected) return null;
                    var nodeId = Opc.Ua.NodeId.Parse(address);
                    Opc.Ua.DataValue dv = _session.ReadValue(nodeId);
                    if (dv == null || dv.Value == null) return null;
                    return Convert.ToDouble(dv.Value, System.Globalization.CultureInfo.InvariantCulture);
                }
                catch (Exception ex) { LastError = "OPC read: " + ex.Message; return null; }
            });
        }

        public Task<bool> WriteAsync(string address, double value)
        {
            return Task.Run(() =>
            {
                try
                {
                    if (_session == null || !_session.Connected) return false;
                    var nodeId = Opc.Ua.NodeId.Parse(address);
                    var writeValue = new Opc.Ua.WriteValue
                    {
                        NodeId = nodeId,
                        AttributeId = Opc.Ua.Attributes.Value,
                        Value = new Opc.Ua.DataValue(new Opc.Ua.Variant(value))
                    };
                    var collection = new Opc.Ua.WriteValueCollection { writeValue };
                    var results = new Opc.Ua.StatusCodeCollection();
                    var diag = new Opc.Ua.DiagnosticInfoCollection();
                    _session.Write(null, collection, out results, out diag);
                    return results != null && results.Count > 0 && Opc.Ua.StatusCode.IsGood(results[0]);
                }
                catch (Exception ex) { LastError = "OPC write: " + ex.Message; return false; }
            });
        }

        public async Task<bool> SetupSubscriptionsAsync(IEnumerable<string> nodeIds, int publishingMs, Action<string, double> onChange)
        {
            return await Task.Run(() =>
            {
                try
                {
                    if (_session == null || !_session.Connected) { LastError = "OPC subscription: нет подключения"; return false; }

                    DeleteSubscription();

                    _publishingMs = Math.Max(100, publishingMs);
                    _subscription = new Opc.Ua.Client.Subscription(_session.DefaultSubscription)
                    {
                        DisplayName = "BUDcad Twin",
                        PublishingEnabled = true,
                        PublishingInterval = _publishingMs,
                        KeepAliveCount = 10,
                        LifetimeCount = 1000,
                        MaxNotificationsPerPublish = 0,
                        Priority = 0
                    };
                    _session.AddSubscription(_subscription);
                    _subscription.Create();

                    foreach (var nodeIdStr in nodeIds.Distinct())
                    {
                        if (string.IsNullOrWhiteSpace(nodeIdStr)) continue;
                        Opc.Ua.NodeId nodeId;
                        try { nodeId = Opc.Ua.NodeId.Parse(nodeIdStr); }
                        catch { continue; }

                        var item = new Opc.Ua.Client.MonitoredItem(_subscription.DefaultItem)
                        {
                            DisplayName = nodeIdStr,
                            StartNodeId = nodeId,
                            AttributeId = Opc.Ua.Attributes.Value,
                            MonitoringMode = Opc.Ua.MonitoringMode.Reporting,
                            SamplingInterval = _publishingMs,
                            QueueSize = 1,
                            DiscardOldest = true
                        };
                        item.Notification += (s, e) =>
                        {
                            try
                            {
                                if (e.NotificationValue is MonitoredItemNotification min)
                                {
                                    if (min.Value?.Value != null)
                                    {
                                        double v = Convert.ToDouble(min.Value.Value, System.Globalization.CultureInfo.InvariantCulture);
                                        lock (_cacheLock) _subscriptionCache[nodeIdStr] = v;
                                        onChange?.Invoke(nodeIdStr, v);
                                    }
                                }
                            }
                            catch { /* страховка v55.18: teardown соединения: сбой освобождения не влияет на расчёт и не должен ронять UI */ }
                        };
                        _subscription.AddItem(item);
                        _subscriptionItems[nodeIdStr] = item;
                    }

                    _subscription.ApplyChanges();
                    LastError = "";
                    return _subscription.Created && _subscriptionItems.Count > 0;
                }
                catch (Exception ex)
                {
                    LastError = "OPC subscription: " + (ex.InnerException?.Message ?? ex.Message);
                    return false;
                }
            });
        }

        public double? GetSubscriptionValue(string nodeId)
        {
            lock (_cacheLock)
                return _subscriptionCache.TryGetValue(nodeId, out double v) ? v : (double?)null;
        }

        public void DeleteSubscription()
        {
            try
            {
                if (_subscription != null)
                {
                    _subscription.Delete(true);
                    _session?.RemoveSubscription(_subscription);
                }
            }
            catch { /* страховка v55.18: teardown соединения: сбой освобождения не влияет на расчёт и не должен ронять UI */ }
            _subscription = null;
            _subscriptionItems.Clear();
            lock (_cacheLock) _subscriptionCache.Clear();
        }

        public void Dispose()
        {
            DeleteSubscription();
            try { _session?.Close(); } catch { /* страховка v55.18: teardown соединения: сбой освобождения не влияет на расчёт и не должен ронять UI */ }
            try { _session?.Dispose(); } catch { /* страховка v55.18: teardown соединения: сбой освобождения не влияет на расчёт и не должен ронять UI */ }
            _session = null;
        }
    }

    // =====================================================================
    //  Менеджер
    // =====================================================================
    public class DigitalTwinManager : IDisposable
    {
        private IDeviceClient _opc;
        private IDeviceClient _modbus;
        // Список маппингов заменяется целиком (атомарная ссылка) — фоновые циклы
        // работают со снимком и никогда не мутируют общий List во время итерации.
        private volatile List<TwinMapping> _mappings = new List<TwinMapping>();
        // Значения датчиков — потокобезопасный словарь (UI читает, фоновый поток пишет)
        private readonly ConcurrentDictionary<int, double> _lastValues = new ConcurrentDictionary<int, double>();
        private CancellationTokenSource _cts;
        private Task _pollTask;
        private int _pollIntervalMs = 1000;
        private bool _useOpcSubscriptions = true;
        private int _opcPublishingMs = 500;

        public bool OpcConnected => _opc?.IsConnected == true;
        public bool ModbusConnected => _modbus?.IsConnected == true;
        public bool IsRunning => _pollTask != null && !_pollTask.IsCompleted;
        public string OpcError => _opc?.LastError ?? "";
        public string ModbusError => _modbus?.LastError ?? "";
        public int MappingCount => _mappings.Count;
        public bool OpcSubscriptionsActive => (_opc as OpcUaDevice)?.HasSubscription == true;
        public int OpcSubscriptionCount => (_opc as OpcUaDevice)?.SubscriptionItemCount ?? 0;

        public event Action<string> Log;

        public async Task<bool> ConfigureAndStartAsync(DigitalTwinData data, List<SceneObject> objects)
        {
            Stop();

            if (data == null) { Log?.Invoke("Конфигурация Digital Twin пуста."); return false; }
            _pollIntervalMs = Math.Max(200, data.PollIntervalMs);
            _useOpcSubscriptions = data.UseOpcSubscriptions;
            _opcPublishingMs = Math.Max(100, data.SubscriptionPublishingMs);

            var newMappings = new List<TwinMapping>();
            foreach (var m in data.Mappings ?? new List<TwinMappingData>())
            {
                if (!m.Enabled) continue;
                var obj = objects.FirstOrDefault(o => o.Id == m.ObjId);
                if (obj == null) continue;
                newMappings.Add(new TwinMapping
                {
                    Object = obj,
                    Kind = (TwinKind)Math.Max(0, Math.Min(2, m.Kind)),
                    Protocol = m.Protocol == "MODBUS" ? TwinProtocol.MODBUS : TwinProtocol.OPC,
                    Address = m.Address ?? "",
                    Scale = m.Scale == 0 ? 1.0 : m.Scale,
                    Offset = m.Offset,
                    Enabled = m.Enabled
                });
            }
            if (newMappings.Count == 0) { Log?.Invoke("Нет активных маппингов."); return false; }
            _mappings = newMappings;

            bool needOpc = _mappings.Any(m => m.Protocol == TwinProtocol.OPC);
            bool needModbus = _mappings.Any(m => m.Protocol == TwinProtocol.MODBUS);

            if (needOpc)
            {
                _opc = new OpcUaDevice(data.OpcEndpoint);
                bool ok = await _opc.ConnectAsync();
                Log?.Invoke(ok ? "OPC UA подключён." : "OPC UA ОШИБКА: " + _opc.LastError);
                if (!ok) { Stop(); return false; }

                if (_useOpcSubscriptions)
                {
                    var opcSensorAddrs = _mappings
                        .Where(m => m.Protocol == TwinProtocol.OPC && m.Kind == TwinKind.Sensor && !string.IsNullOrWhiteSpace(m.Address))
                        .Select(m => m.Address)
                        .Distinct().ToList();

                    if (opcSensorAddrs.Count > 0 && _opc is ISubscriptionDevice subs)
                    {
                        bool subOk = await subs.SetupSubscriptionsAsync(opcSensorAddrs, _opcPublishingMs, (nodeId, v) =>
                        {
                            var matching = _mappings.Where(m => m.Protocol == TwinProtocol.OPC && m.Kind == TwinKind.Sensor && m.Address == nodeId).ToList();
                            foreach (var m in matching)
                                _lastValues[m.Object.Id] = v * m.Scale + m.Offset;
                        });

                        // ИСПРАВЛЕНО: Тернарный оператор обернут в скобки (строка 552)
                        int subCount = (subs is OpcUaDevice od) ? od.SubscriptionItemCount : 0;
                        Log?.Invoke(subOk ? $"OPC UA: подписок создано: {subCount}" : "OPC UA: не удалось создать подписки — используется polling: " + _opc.LastError);
                    }
                }
                else
                {
                    Log?.Invoke("OPC UA: subscriptions отключены, используется polling.");
                }
            }

            if (needModbus)
            {
                if (data.ModbusTransport == "RTU")
                {
                    var rtu = new ModbusRtuDevice(data.SerialPortName, data.SerialBaudRate, data.SerialParity, data.SerialDataBits, data.SerialStopBits, data.ModbusUnitId);
                    bool ok = await rtu.ConnectAsync();
                    Log?.Invoke(ok ? $"Modbus RTU подключён ({data.SerialPortName}, {data.SerialBaudRate} бод)." : "Modbus RTU ОШИБКА: " + rtu.LastError);
                    if (!ok) { rtu.Dispose(); Stop(); return false; }
                    _modbus = rtu;
                }
                else
                {
                    var tcp = new ModbusTcpDevice(data.ModbusHost, data.ModbusPort, data.ModbusUnitId);
                    bool ok = await tcp.ConnectAsync();
                    Log?.Invoke(ok ? "Modbus TCP подключён." : "Modbus TCP ОШИБКА: " + tcp.LastError);
                    if (!ok) { Stop(); return false; }
                    _modbus = tcp;
                }
            }

            _cts = new CancellationTokenSource();
            _pollTask = Task.Run(() => PollLoop(_cts.Token));
            Log?.Invoke("Digital Twin запущен. Маппингов: " + _mappings.Count + (OpcSubscriptionsActive ? ", OPC-подписок: " + OpcSubscriptionCount : ""));
            return true;
        }

        public void Stop()
        {
            try { _cts?.Cancel(); } catch { /* страховка v55.18: teardown соединения: сбой освобождения не влияет на расчёт и не должен ронять UI */ }
            try { _pollTask?.Wait(2000); } catch { /* страховка v55.18: teardown соединения: сбой освобождения не влияет на расчёт и не должен ронять UI */ }
            _cts = null; _pollTask = null;
            try { _opc?.Dispose(); } catch { /* страховка v55.18: teardown соединения: сбой освобождения не влияет на расчёт и не должен ронять UI */ }
            try { _modbus?.Dispose(); } catch { /* страховка v55.18: teardown соединения: сбой освобождения не влияет на расчёт и не должен ронять UI */ }
            _opc = null; _modbus = null;
            _mappings = new List<TwinMapping>();
            _lastValues.Clear();
        }

        private async Task PollLoop(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                var mappings = _mappings;
                foreach (var m in mappings.Where(x => x.Enabled && x.Kind == TwinKind.Sensor))
                {
                    if (token.IsCancellationRequested) break;

                    IDeviceClient client = m.Protocol == TwinProtocol.OPC ? _opc : _modbus;
                    if (client == null || !client.IsConnected) continue;

                    bool coveredBySub = m.Protocol == TwinProtocol.OPC && _useOpcSubscriptions
                        && client is ISubscriptionDevice sd && sd.GetSubscriptionValue(m.Address).HasValue;
                    if (coveredBySub) continue;

                    double? raw = await client.ReadAsync(m.Address);
                    if (raw.HasValue)
                    {
                        double internalVal = raw.Value * m.Scale + m.Offset;
                        _lastValues[m.Object.Id] = internalVal;
                    }
                }
                try { await Task.Delay(_pollIntervalMs, token); } catch { break; }
            }
        }

        public bool ApplySensorValuesTo(HydraulicResult res)
        {
            if (res == null) return false;
            bool any = false;
            var mappings = _mappings;
            foreach (var m in mappings.Where(x => x.Enabled && x.Kind == TwinKind.Sensor))
            {
                if (!_lastValues.TryGetValue(m.Object.Id, out double pv)) continue;
                var sensor = m.Object;
                if (sensor.SensorOnPipe) continue; // v49 (разбор п.3): у датчика-на-трубе нет узла — измерение (pv) уже в _lastValues, применять к узлу нечем
                var node = res.Nodes.FirstOrDefault(n => n.ObjId == sensor.Id && (n.NozzleId > 0 || n.IsVesselPad)); // v2.3-п1.2
                if (node == null) continue;
                switch (sensor.SensorType)
                {
                    case SensorType.Temperature: node.Temperature = pv; break;
                    case SensorType.Pressure: node.Pressure = pv; break;
                }
                any = true;
            }
            return any;
        }

        private readonly SemaphoreSlim _writeGate = new SemaphoreSlim(1, 1);

        public async Task WriteControllerValuesAsync(List<SceneObject> objects)
        {
            // Вызов каждый тик без await (MainForm: "_ = WriteControllerValuesAsync(...)"):
            // исключение из задачи стало бы необработанным — перехватываем ВСЁ (ревью v13 п.8).
            try
            {
                if (!await _writeGate.WaitAsync(0)) return;
                try { await WriteControllerValuesCore(objects); }
                finally { _writeGate.Release(); }
            }
            catch (Exception ex)
            {
                Log?.Invoke("Digital Twin: ОШИБКА записи (фатальная): " + ex.Message);
            }
        }

        private async Task WriteControllerValuesCore(List<SceneObject> objects)
        {
            var mappings = _mappings;
            foreach (var m in mappings.Where(x => x.Enabled && (x.Kind == TwinKind.Controller || x.Kind == TwinKind.ControllerSP)))
            {
                var ctrl = objects.FirstOrDefault(o => o.Id == m.Object.Id);
                if (ctrl == null || ctrl.Kind != ObjectKind.Controller) continue;

                IDeviceClient client = m.Protocol == TwinProtocol.OPC ? _opc : _modbus;
                if (client == null || !client.IsConnected) continue;

                double physical = m.Kind == TwinKind.Controller
                    ? ctrl.PidOutput * 100.0
                    : ctrl.PidSetpoint;

                if (!m.ShouldWrite(physical)) continue;
                try
                {
                    // MarkWritten — только после успешной записи (ревью п.4.5): сбой не «закрывает» значение навсегда
                    bool ok = await client.WriteAsync(m.Address, physical);
                    if (ok) m.MarkWritten(physical);
                    else Log?.Invoke($"Digital Twin: запись «{m.Address}» не выполнена.");
                }
                catch (Exception ex) { Log?.Invoke("Digital Twin: ошибка записи «" + m.Address + "»: " + ex.Message); }
            }
        }

        public void Dispose()
        {
            Stop();
            _writeGate?.Dispose();
        }
    }
}
// ==============================================================================

// ==============================================================================

// ==============================================================================



