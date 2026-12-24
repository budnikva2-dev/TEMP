

// Каналы симуляции: поколения значений для Digital Twin и подписок OPC UA/Modbus.
// ============================================================================
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace TechScheme
{
    /// <summary>Запрос на расчёт тика симуляции (или стационарный расчёт).</summary>
    public class SimTickRequest
    {
        public long Generation;
        public bool Stationary;
        public List<SceneObject> Objects;      
        public List<SceneConnection> Connections;
        public HydraulicSettings Settings;
        public SimulationState State;
        public double Dt;
    }

    /// <summary>Готовый результат фонового расчёта.</summary>
    public class SimTickResult
    {
        public long Generation;
        public HydraulicResult Result;
        /// <summary>Состояние симуляции после тика (копия воркера) — UI заменяет _simState ссылкой отсюда (ревью v12 п.1).</summary>
        public SimulationState State;
        public double StateTime;
        public int StateTick;
        public Exception Error;
        /// <summary>Копии объектов/связей после тика — воркер мутирует копию, живой сцене вернёт динамику UI-поток (ревью v12 п.1).</summary>
        public List<SceneObject> Objects;
        public List<SceneConnection> Connections;
    }

    /// <summary>
    /// Каналы между фоновыми расчётами и UI (System.Threading.Channels).
    /// Фоновый воркер забирает запросы из Requests и публикует результаты в Results;
    /// UI-таймер читает результаты и постит новые запросы. Очереди ограничены,
    /// при переполнении отбрасывается старое (UI всегда видит самый свежий результат).
    /// </summary>
    public static class SimEngineChannels
    {
        private static readonly Channel<SimTickRequest> _requests = Channel.CreateBounded<SimTickRequest>(
            new BoundedChannelOptions(2) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true, SingleWriter = true });
        private static readonly Channel<SimTickResult> _results = Channel.CreateBounded<SimTickResult>(
            new BoundedChannelOptions(4) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true, SingleWriter = true });

        private static Task _worker;
        private static readonly object _startLock = new object();
        private static long _currentGen;

        public static void EnsureStarted()
        {
            lock (_startLock)
            {
                if (_worker == null || _worker.IsCompleted)
                    _worker = Task.Run(WorkerLoop);
            }
        }

        private static async Task WorkerLoop()
        {
            while (await _requests.Reader.WaitToReadAsync())
            {
                while (_requests.Reader.TryRead(out var req))
                {
                    SimTickResult outRes;
                    try
                    {
                        // Воркер мутирует ТОЛЬКО копии и клон state — живая сцена и живой _simState не трогаются из фона (ревью v12 п.1)
                        var st = req.State != null ? req.State.Clone() : null;
                        var res = req.Stationary
                            ? HydraulicEngine.Calculate(req.Objects, req.Connections, req.Settings)
                            : HydraulicEngine.SimulateTick(req.Objects, req.Connections, req.Settings, st, req.Dt);
                        outRes = new SimTickResult
                        {
                            Generation = req.Generation,
                            Result = res,
                            State = st,
                            StateTime = st?.SimulationTime ?? 0,
                            StateTick = st?.TickCount ?? 0,
                            Objects = req.Objects,       
                            Connections = req.Connections
                        };
                    }
                    catch (Exception ex)
                    {
                        outRes = new SimTickResult { Generation = req.Generation, Error = ex };
                    }
                    _results.Writer.TryWrite(outRes);
                }
            }
        }

        public static bool Post(SimTickRequest request)
        {
            if (request.Generation == 0) request.Generation = CurrentGeneration;
            return _requests.Writer.TryWrite(request);
        }

        public static long CurrentGeneration => Interlocked.Read(ref _currentGen);

        /// <summary>Новое «поколение» расчётов: результаты от прошлой симуляции игнорируются.</summary>
        public static void NewGeneration()
        {
            Interlocked.Increment(ref _currentGen);
            Reset();
        }

        public static bool TryReadResult(out SimTickResult result) => _results.Reader.TryRead(out result);

        /// <summary>Очистить очереди (при старте/остановке симуляции) — без «висячих» тиков.</summary>
        public static void Reset()
        {
            while (_requests.Reader.TryRead(out _)) { }
            while (_results.Reader.TryRead(out _)) { }
        }
    }
}
// ==============================================================================

// ==============================================================================

// ==============================================================================



