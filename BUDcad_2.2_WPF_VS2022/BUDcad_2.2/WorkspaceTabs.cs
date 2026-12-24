

// Сп3 (TASK_13): НЕ-UI часть рабочих вкладок «Схема | Пинч | Отчёт | Журнал»:
// имена вкладок + нормализация (ProjectTabs) и кольцевой журнал решателя
// (SolverJournal, В-1 дефолт: последние 200 событий с классификацией уровня).
// Всё чистое, без контролов — тестируется юнит-тестами (WorkspaceTabTests)
// и консольным раннером в песочнице; WinForms не затрагивается.
// ============================================================================
using System;
using System.Collections.Generic;
using System.Globalization;

namespace TechScheme
{
    /// <summary>
    /// Сп3 (TASK_13, В-2): имена вкладок рабочего поля главного окна. Нормализация —
    /// чистая логика: старые проекты без поля UiActiveTab и неизвестные/чужие значения
    /// дают вкладку «Схема» (дефолт); сравнение точное, без смены регистра.
    /// </summary>
    public static class ProjectTabs
    {
        public const string Scheme = "Схема";
        public const string Pinch = "Пинч";
        public const string Report = "Отчёт";
        public const string Journal = "Журнал";

        /// <summary>Все вкладки в порядке следования в TabControl.</summary>
        public static readonly string[] All = { Scheme, Pinch, Report, Journal };

        /// <summary>Известное имя — как есть; null/пустое/неизвестное — «Схема».</summary>
        public static string Normalize(string name)
        {
            return Array.IndexOf(All, name) >= 0 ? name : Scheme;
        }
    }

    /// <summary>Сп3 (TASK_13): уровень события журнала решателя/приложения.</summary>
    public enum SolverJournalLevel
    {
        Info = 0,
        Warning = 1,
        Error = 2
    }

    /// <summary>
    /// Сп3 (TASK_13, В-1 дефолт): кольцевой буфер последних N = 200 событий с уровнем.
    /// Источник — единый поток сообщений MainForm.Log() (лог решателя/приложения);
    /// полный лог по-прежнему пишется в log.txt (Logger.Write), вкладка «Журнал» —
    /// просмотр последних событий с фильтром по уровню (read-only).
    /// Уровень классифицируется по стабильным маркерам сообщений Log()
    /// (регистр учитывается): «ОШИБКА…»/«АВАРИЯ…» — ошибка; «ВНИМАНИЕ…», «не сошёлся»,
    /// «заблокирован», «Не удалось…» — предупреждение; прочее — информация.
    /// </summary>
    public sealed class SolverJournal
    {
        /// <summary>В-1 (дефолт): последние 200 событий.</summary>
        public const int DefaultCapacity = 200;

        private readonly string[] _times;
        private readonly string[] _messages;
        private readonly SolverJournalLevel[] _levels;
        private int _head;   // индекс СЛЕДУЮЩЕЙ записи (кольцо)
        private int _count;  // фактическое число событий (не больше ёмкости)

        public SolverJournal(int capacity = DefaultCapacity)
        {
            if (capacity < 1) capacity = 1;
            Capacity = capacity;
            _times = new string[capacity];
            _messages = new string[capacity];
            _levels = new SolverJournalLevel[capacity];
        }

        public int Capacity { get; }
        public int Count { get { return _count; } }

        /// <summary>Добавить событие (старее ёмкости — вытесняется).</summary>
        public void Add(string message, DateTime time)
        {
            int slot = _head;
            _times[slot] = time.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            _messages[slot] = message ?? "";
            _levels[slot] = LevelOf(message);
            _head = (_head + 1) % Capacity;
            if (_count < Capacity) _count++;
        }

        /// <summary>Классификация уровня по маркерам сообщений (чистая, детерминированная).</summary>
        public static SolverJournalLevel LevelOf(string message)
        {
            if (string.IsNullOrEmpty(message)) return SolverJournalLevel.Info;
            if (message.Contains("ОШИБКА") || message.Contains("АВАРИЯ")) return SolverJournalLevel.Error;
            if (message.Contains("ВНИМАНИЕ") || message.Contains("не сошёлся")
                || message.Contains("заблокирован") || message.Contains("Не удалось"))
                return SolverJournalLevel.Warning;
            return SolverJournalLevel.Info;
        }

        /// <summary>Отформатированные строки «HH:mm:ss  сообщение» от старых к новым,
        /// с уровнем не ниже minLevel (Info — все события).</summary>
        public List<string> Lines(SolverJournalLevel minLevel = SolverJournalLevel.Info)
        {
            var result = new List<string>(_count);
            int first = (_head - _count + Capacity) % Capacity;
            for (int i = 0; i < _count; i++)
            {
                int slot = (first + i) % Capacity;
                if (_levels[slot] < minLevel) continue;
                result.Add(_times[slot] + "  " + _messages[slot]);
            }
            return result;
        }
    }
}


