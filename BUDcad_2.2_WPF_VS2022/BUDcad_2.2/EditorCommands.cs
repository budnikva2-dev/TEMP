

// ============================================================================
// BUDcad 2.2 — EditorCommands.cs
// R57-8 (ТЗ-Блок 2, «Undo/Redo»): стек команд, каждая команда описывает и действие,
//   и обратное; запись в стек ДО мутации сцены; лимит истории ~50 шагов; стек
//   замораживается на время симуляции/расчёта (режим блокировки правки уже существует —
//   UndoStack.Frozen синхронизируется с ним из UI).
// R57-9 (ТЗ-Блок 2, «выделить/копировать/вставить»): выделение прямоугольником и
//   Ctrl-кликом — в канве; ЗДЕСЬ — тестируемое ядро: сериализация выделенного подграфа
//   (объекты + связи ВНУТРИ выделения) в JSON-буфер; вставка — новые уникальные
//   идентификаторы для всех скопированных объектов, связи переносятся только между
//   объектами внутри выделения; буфер общий (static) — вставка между вкладками;
//   клавиша Del — удаление выделенного с проверкой блокировок (UI); каждая операция
//   пишет запись undo (команды ниже).
// Минимальная программа проверок (по ТЗ): копия одной ёмкости; копия связной группы;
// вставка между вкладками; отмена на каждом шаге — эталоны R57-G/H/I/J.
// ============================================================================
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace TechScheme
{
    /// <summary>R57-8: команда правки схемы — действие + обратное действие.</summary>
    public interface IEditCommand
    {
        /// <summary>Короткое описание для журнала/UI (Ctrl+Z «что отменяется»).</summary>
        string Describe { get; }
        /// <summary>Отменить (вернуть сцену в состояние «до»).</summary>
        void Undo();
        /// <summary>Повторить (выполнить/пере-выполнить действие).</summary>
        void Redo();
    }

    /// <summary>
    /// R57-8: стек Undo/Redo. Контракт «запись до мутации»:
    ///   var cmd = new AddObjectCommand(obj, list); // команда захватила данные «до»
    ///   stack.Push(cmd);                           // ЗАПИСЬ В СТЕК (мутации ещё нет)
    ///   cmd.Redo();                                // мутация
    /// Frozen = true на время симуляции/расчёта: Push игнорируется (правка заблокирована),
    /// Undo/Redo не выполняются. Лимит истории — 50 шагов (наименее давние вытесняются).
    /// </summary>
    public sealed class UndoStack
    {
        private readonly List<IEditCommand> _undo = new List<IEditCommand>();
        private readonly List<IEditCommand> _redo = new List<IEditCommand>();

        public int Limit { get; set; } = 50;
        /// <summary>Заморозка на время симуляции/расчёта (блокировка правки схемы).</summary>
        public bool Frozen { get; set; }
        public bool CanUndo => _undo.Count > 0 && !Frozen;
        public bool CanRedo => _redo.Count > 0 && !Frozen;
        public int UndoCount => _undo.Count;
        public int RedoCount => _redo.Count;
        public string NextUndoDescription => (_undo.Count > 0) ? _undo[_undo.Count - 1].Describe : null;

        /// <summary>Запись команды в стек ДО мутации сцены. При заморозке — игнор (правка заблокирована).</summary>
        public void Push(IEditCommand cmd)
        {
            if (cmd == null || Frozen) return;
            _undo.Add(cmd);
            if (_undo.Count > Limit) _undo.RemoveAt(0); // вытеснение наименее давней записи
            _redo.Clear(); // новая правка стирает ветку redo
        }

        public bool Undo()
        {
            if (!CanUndo) return false;
            var cmd = _undo[_undo.Count - 1];
            _undo.RemoveAt(_undo.Count - 1);
            cmd.Undo();
            _redo.Add(cmd);
            return true;
        }

        public bool Redo()
        {
            if (!CanRedo) return false;
            var cmd = _redo[_redo.Count - 1];
            _redo.RemoveAt(_redo.Count - 1);
            cmd.Redo();
            _undo.Add(cmd);
            return true;
        }

        public void Clear() { _undo.Clear(); _redo.Clear(); }
    }

    // ------------------------- Команды правки (R57-8) -------------------------

    /// <summary>Добавление объекта в сцену. Undo — удалить; Redo — добавить.</summary>
    public sealed class AddObjectCommand : IEditCommand
    {
        private readonly SceneObject _obj;
        private readonly List<SceneObject> _list;
        public AddObjectCommand(SceneObject obj, List<SceneObject> list) { _obj = obj; _list = list; }
        public string Describe => "добавление объекта «" + (_obj?.Name ?? "?") + "»";
        public void Redo() { if (_obj != null && !_list.Contains(_obj)) _list.Add(_obj); }
        public void Undo() { if (_obj != null) _list.Remove(_obj); }
    }

    /// <summary>Удаление объектов и их связей. Захват — до мутации; Undo — вернуть всё на места.</summary>
    public sealed class DeleteObjectsCommand : IEditCommand
    {
        private readonly List<SceneObject> _objs;
        private readonly List<SceneObject> _objList;
        private readonly List<SceneConnection> _connList;
        private readonly List<SceneConnection> _removedConns = new List<SceneConnection>();
        private readonly int[] _insertAt;
        public DeleteObjectsCommand(List<SceneObject> objs, List<SceneObject> objList, List<SceneConnection> connList)
        {
            _objs = new List<SceneObject>(objs);
            _objList = objList; _connList = connList;
            _insertAt = new int[_objs.Count];
            for (int i = 0; i < _objs.Count; i++) _insertAt[i] = objList.IndexOf(_objs[i]);
        }
        public string Describe => "удаление " + _objs.Count + " объект(ов)";
        public void Redo()
        {
            _removedConns.Clear();
            var ids = new HashSet<int>(_objs.Select(o => o.Id));
            for (int i = _connList.Count - 1; i >= 0; i--)
                if (_connList[i] != null && ids.Contains(_connList[i].FromId) || (_connList[i] != null && ids.Contains(_connList[i].ToId)))
                { _removedConns.Add(_connList[i]); _connList.RemoveAt(i); }
            foreach (var o in _objs) _objList.Remove(o);
        }
        public void Undo()
        {
            for (int i = 0; i < _objs.Count; i++)
            {
                int at = (_insertAt[i] >= 0 && _insertAt[i] <= _objList.Count) ? _insertAt[i] : _objList.Count;
                _objList.Insert(at, _objs[i]);
            }
            foreach (var c in _removedConns) if (!_connList.Contains(c)) _connList.Add(c);
        }
    }

    /// <summary>Перемещение объектов (drag). Захват дельты — до мутации не требуется:
    /// Redo сдвигает на (+dx,+dy), Undo — на (−dx,−dy).</summary>
    public sealed class MoveObjectsCommand : IEditCommand
    {
        private readonly List<SceneObject> _objs;
        private readonly float _dx, _dy;
        public MoveObjectsCommand(List<SceneObject> objs, float dx, float dy) { _objs = new List<SceneObject>(objs); _dx = dx; _dy = dy; }
        public string Describe => "перемещение " + _objs.Count + " объект(ов)";
        public void Redo() { foreach (var o in _objs) { o.X += _dx; o.Y += _dy; } }
        public void Undo() { foreach (var o in _objs) { o.X -= _dx; o.Y -= _dy; } }
    }

    /// <summary>Добавление связи. Undo — удалить; Redo — добавить.</summary>
    public sealed class AddConnectionCommand : IEditCommand
    {
        private readonly SceneConnection _conn;
        private readonly List<SceneConnection> _list;
        public AddConnectionCommand(SceneConnection conn, List<SceneConnection> list) { _conn = conn; _list = list; }
        public string Describe => "добавление связи «" + (_conn?.Name ?? "?") + "»";
        public void Redo() { if (_conn != null && !_list.Contains(_conn)) _list.Add(_conn); }
        public void Undo() { if (_conn != null) _list.Remove(_conn); }
    }

    // ------------------------- Буфер обмена схемы (R57-9) -------------------------

    /// <summary>Сериализуемая полезная нагрузка буфера: подграф = объекты + связи ВНУТРИ выделения.</summary>
    public sealed class SceneClipboardPayload
    {
        public List<SceneObject> Objects { get; set; } = new List<SceneObject>();
        public List<SceneConnection> Connections { get; set; } = new List<SceneConnection>();
    }

    /// <summary>
    /// R57-9: общий буфер обмена схемы (static — вставка между вкладками и проектами
    /// одной сессии). Copy сериализует выделенный подграф в JSON; Paste создаёт копии
    /// с НОВЫМИ уникальными идентификаторами (карта old→new), переносит связи только
    /// между объектами внутри выделения и сдвигает копии на (dx, dy).
    /// </summary>
    public static class SceneClipboard
    {
        private static string _json;
        // NaN/Infinity допустимы в полях объектов (Temperature/Pressure до расчёта) —
        // сериализуются именованными литералами и восстанавливаются при Paste.
        private static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        { PropertyNameCaseInsensitive = true, NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals };

        public static bool HasContent => !string.IsNullOrEmpty(_json);
        public static int CopiedObjectCount { get; private set; }

        /// <summary>Копировать выделение: объекты + связи, у которых ОБА конца внутри выделения.
        /// Возвращает число скопированных объектов.</summary>
        public static int Copy(List<SceneObject> objects, List<SceneConnection> connections, IEnumerable<int> selectedIds)
        {
            if (objects == null || selectedIds == null) return 0;
            var sel = new HashSet<int>(selectedIds);
            var objs = objects.Where(o => o != null && sel.Contains(o.Id)).ToList();
            var conns = (connections ?? new List<SceneConnection>())
                .Where(c => c != null && sel.Contains(c.FromId) && sel.Contains(c.ToId)).ToList();
            var payload = new SceneClipboardPayload { Objects = objs, Connections = conns };
            _json = JsonSerializer.Serialize(payload, Options);
            CopiedObjectCount = objs.Count;
            return objs.Count;
        }

        /// <summary>Вставить копию: новые уникальные Id для ВСЕХ скопированных объектов,
        /// связи переназначаются по карте (переносятся только внутренние — они уже отфильтрованы
        /// в Copy), позиции сдвигаются на (dx, dy). Проверка уникальности — по существующим Id сцены.
        /// Вставленные объекты НЕ добавляются в списки сцены — это делает вызывающий (через
        /// AddObjectCommand, чтобы операция писалась в undo).</summary>
        public static SceneClipboardPayload Paste(List<SceneObject> existingObjects, int nextId, double dx, double dy)
        {
            if (!HasContent) return null;
            var payload = JsonSerializer.Deserialize<SceneClipboardPayload>(_json, Options);
            if (payload == null) return null;
            var taken = new HashSet<int>(existingObjects?.Select(o => o.Id) ?? Enumerable.Empty<int>());
            var idMap = new Dictionary<int, int>();
            foreach (var o in payload.Objects)
            {
                int newId = nextId;
                while (taken.Contains(newId)) newId++;
                idMap[o.Id] = newId;
                taken.Add(newId);
                nextId = newId + 1;
                o.Id = newId;
                o.X += (float)dx;
                o.Y += (float)dy;
                o.Name = (o.Name ?? "Объект") + " (копия)";
            }
            payload.Connections = payload.Connections
                .Where(c => idMap.ContainsKey(c.FromId) && idMap.ContainsKey(c.ToId)).ToList();
            foreach (var c in payload.Connections)
            {
                c.FromId = idMap[c.FromId];
                c.ToId = idMap[c.ToId];
                c.Id = 0; // UI присвоит новый Id связи при добавлении (как у новой связи)
            }
            return payload;
        }
    }
}
// ==============================================================================



