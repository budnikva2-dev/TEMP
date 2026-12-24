

// Кэш вычисленных свойств компонентов: хэш-ключи по составу/давлению/температуре —
// исключает повторные расчёты EOS на каждом тике.
// ============================================================================
using System;
using System.Collections.Generic;

namespace TechScheme
{
    /// <summary>
    /// Кэш плотностей/вязкостей и других свойств, зависящих от (состав, T, P).
    /// Зачем: HydraulicEngine.CalculateDensity вызывает полный флеш на КАЖДЫЙ вызов,
    /// а вызывается он из циклов распространения температуры — сотни раз за тик.
    /// С кэшем дорогой флеш выполняется один раз на уникальную комбинацию.
    ///
    /// Ключ: FNV-1a хэш состава (компоненты округлены до 1e-4) + T [0.1 °C] + P [0.01 бар].
    /// Хранение: LRU (LinkedList + Dictionary), ёмкость задана константой.
    /// Потокобезопасно (lock): расчёт идёт в одном фоновом воркере, но стационарный
    /// расчёт может выполняться параллельно с тиком.
    ///
    /// Инвалидация: словарь состава может меняться (редактирование библиотеки
    /// компонентов) — вызывайте Clear() из ComponentLibraryForm после замены
    /// (см. комментарий в ComponentLibrary.ReplaceInMemory).
    /// </summary>
    public static class PropertyCache
    {
        private const int Capacity = 16384; // v53 (аудит 3.3): 4096 промахивался на 100+ узлах × тики

        private sealed class Entry { public double Value; }

        private static readonly object _lock = new object();
        private static readonly Dictionary<long, LinkedListNode<KeyValuePair<long, Entry>>> _map
            = new Dictionary<long, LinkedListNode<KeyValuePair<long, Entry>>>();
        private static readonly LinkedList<KeyValuePair<long, Entry>> _lru
            = new LinkedList<KeyValuePair<long, Entry>>();
        private static long _hits, _misses;

        /// <summary>Число попаданий в кэш (для диагностики в логе).</summary>
        public static long Hits { get { lock (_lock) return _hits; } }
        /// <summary>Число промахов кэша (для диагностики).</summary>
        public static long Misses { get { lock (_lock) return _misses; } }

        public static bool TryGet(long key, out double value)
        {
            lock (_lock)
            {
                LinkedListNode<KeyValuePair<long, Entry>> node;
                if (_map.TryGetValue(key, out node))
                {
                    // Переставить в начало LRU-списка (свежий).
                    if (node.Previous != null || node.List.First != node)
                    {
                        _lru.Remove(node);
                        _lru.AddFirst(node);
                    }
                    value = node.Value.Value.Value;
                    _hits++;
                    return true;
                }
                value = 0;
                _misses++;
                return false;
            }
        }

        public static void Put(long key, double value)
        {
            lock (_lock)
            {
                if (_map.ContainsKey(key)) return; 
                var node = new LinkedListNode<KeyValuePair<long, Entry>>(
                    new KeyValuePair<long, Entry>(key, new Entry { Value = value }));
                _map[key] = node;
                _lru.AddFirst(node);
                if (_map.Count > Capacity)
                {
                    var last = _lru.Last;
                    _lru.RemoveLast();
                    _map.Remove(last.Value.Key);
                }
            }
        }

        /// <summary>Полная очистка (после смены библиотеки компонентов, сброса расчёта).</summary>
        public static void Clear()
        {
            lock (_lock) { _map.Clear(); _lru.Clear(); _hits = 0; _misses = 0; }
        }

        /// <summary>
        /// Ключ кэша: хэш состава (округление до 1e-4), T округлённая до 0.1 °C,
        /// P округлённое до 0.01 бар. Состав НЕ нормируется перед хэшированием —
        /// вызывающий код (Propagate) всегда работает с нормированными массивами.
        /// </summary>
        public static long Key(double[] moleFractions, double tC, double pBar, bool? usePR = null)
        {
            unchecked
            {
                const long fnvPrime = 1099511628211L;
                long h = 1469598103934665603L;
                if (moleFractions != null)
                {
                    h = (h ^ moleFractions.Length) * fnvPrime;
                    for (int i = 0; i < moleFractions.Length; i++)
                    {
                        long c = Math.Abs(moleFractions[i]) < 1e-12
                            ? 0
                            : BitConverter.DoubleToInt64Bits(Math.Round(moleFractions[i], 6));
                        h = (h ^ c) * fnvPrime;
                    }
                }
                h = (h ^ BitConverter.DoubleToInt64Bits(Math.Round(tC * 10.0))) * fnvPrime;
                h = (h ^ BitConverter.DoubleToInt64Bits(Math.Round(pBar * 100.0))) * fnvPrime;
                h = (h ^ ((usePR ?? FlashEngine.PreferPR) ? 0x5052L : 0x4944L)) * fnvPrime; // v70 (п.27): флаг — из контекста, не из статики
                return h;
            }
        }
    }
}
// ==============================================================================



