

// База проектов SQLite: сохранение/загрузка схем, настройки, ракурс камеры (ViewPanX/Y/Yaw/Scale).
// ============================================================================
using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Windows.Forms;

namespace TechScheme
{
    public class ProjectDbEntry
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public string SavedAt { get; set; }
    }

    /// <summary>
    /// Абстракция хранилища проектов. JSON — для небольших схем,
    /// SQLite — для больших (десятки тысяч объектов), PostgreSQL/MS SQL подключаются
    /// реализацией того же интерфейса (схема таблиц одинаковая).
    /// </summary>
    public interface IProjectStore
    {
        string DisplayName { get; }
        void Save(ProjectData data, string projectName);
        ProjectData Load(int projectId);
        List<ProjectDbEntry> ListProjects();
    }

    public class JsonProjectStore : IProjectStore
    {
        public string DisplayName => "JSON-файл";
        public string Path { get; set; }
        public void Save(ProjectData data, string projectName) => ProjectSerializer.Save(projectName, data);
        public ProjectData Load(int projectId) => ProjectSerializer.Load(projectId.ToString());
        public List<ProjectDbEntry> ListProjects() => new List<ProjectDbEntry>();
    }

    /// <summary>
    /// Хранилище SQLite. Схема:
    ///   Projects(Id INTEGER PRIMARY KEY, Name TEXT, SavedAt TEXT, Version INT)
    ///   Objects(ProjectId INT, Seq INT, Json TEXT)
    ///   Connections(ProjectId INT, Seq INT, Json TEXT)
    ///   Settings(ProjectId INT, Kind TEXT, Json TEXT)
    /// Microsoft.Data.Sqlite подключается через reflection, поэтому проект
    /// собирается и без пакета; при первом обращении нужно установить его из NuGet.
    /// </summary>
    /// <summary>
    /// Фолбэк-хранилище «базы данных» без NuGet (v26, запрос пользователя): если пакет
    /// Microsoft.Data.Sqlite недоступен, «Сохранить/Загрузить из базы данных» работает через
    /// JSON-файл budcad_db.json рядом с budcad.db. Состав данных идентичен SQLite-схеме.
    /// </summary>
    public class FallbackJsonDbStore : IProjectStore
    {
        public string DisplayName => "JSON (SQLite недоступен)"; // v26: CS0535 fix
        private readonly string _file;
        private sealed class Entry
        {
            public int Id { get; set; }
            public string Name { get; set; }
            public string SavedAt { get; set; }
            public ProjectData Data { get; set; }
        }
        public FallbackJsonDbStore(string file = null)
        {
            _file = file ?? System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BUDcad", "budcad_db.json");
        }
        private static readonly System.Text.Json.JsonSerializerOptions Opts = new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        private System.Collections.Generic.List<Entry> ReadAll()
        {
            try
            {
                if (!System.IO.File.Exists(_file)) return new System.Collections.Generic.List<Entry>();
                var list = System.Text.Json.JsonSerializer.Deserialize<System.Collections.Generic.List<Entry>>(System.IO.File.ReadAllText(_file), Opts);
                return list ?? new System.Collections.Generic.List<Entry>();
            }
            catch { return new System.Collections.Generic.List<Entry>(); }
        }
        private void WriteAll(System.Collections.Generic.List<Entry> list)
        {
            System.IO.File.WriteAllText(_file, System.Text.Json.JsonSerializer.Serialize(list, Opts));
        }
        public void Save(ProjectData data, string projectName)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            var list = ReadAll();
            Entry existing = null;
            foreach (var e in list) if (string.Equals(e.Name, projectName, StringComparison.OrdinalIgnoreCase)) { existing = e; break; }
            if (existing == null)
            {
                int maxId = 0;
                foreach (var e in list) if (e.Id > maxId) maxId = e.Id;
                existing = new Entry { Id = maxId + 1 };
                list.Add(existing);
            }
            existing.Name = projectName;
            existing.SavedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            existing.Data = data;
            WriteAll(list);
        }
        public ProjectData Load(int projectId)
        {
            foreach (var e in ReadAll()) if (e.Id == projectId) return e.Data;
            throw new InvalidOperationException("Проект #" + projectId + " не найден в базе (JSON-хранилище).");
        }
        public System.Collections.Generic.List<ProjectDbEntry> ListProjects()
        {
            var res = new System.Collections.Generic.List<ProjectDbEntry>();
            foreach (var e in ReadAll())
                res.Add(new ProjectDbEntry { Id = e.Id, Name = e.Name, SavedAt = e.SavedAt });
            res.Reverse();
            return res;
        }
    }

    public class SqliteProjectStore : IProjectStore
    {
        public string DisplayName => FallbackMode() ? "JSON (SQLite недоступен)" : "SQLite"; // v26
        private readonly string _dbPath;

        public SqliteProjectStore(string dbPath = null)
        {
            _dbPath = dbPath ?? System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BUDcad", "budcad.db");
        }

        private static Assembly _sqliteAsm;
        private static Assembly SqliteAssembly()
        {
            if (_sqliteAsm != null) return _sqliteAsm;
            try { _sqliteAsm = Assembly.Load("Microsoft.Data.Sqlite"); }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    "Не найден пакет Microsoft.Data.Sqlite (v26: данные сохранятся в JSON-хранилище). Для настоящей SQLite: PM> Install-Package Microsoft.Data.Sqlite", ex);
            }
            return _sqliteAsm;
        }

        private DbConnection Open()
        {
            var connType = SqliteAssembly().GetType("Microsoft.Data.Sqlite.SqliteConnection");
            var conn = (DbConnection)Activator.CreateInstance(connType);
            connType.GetProperty("ConnectionString").SetValue(conn, "Data Source=" + _dbPath);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_dbPath));
            conn.Open();
            return conn;
        }

        private static readonly JsonSerializerOptions JsonOpts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        private static string J<T>(T o) => JsonSerializer.Serialize(o, JsonOpts);
        private static T D<T>(string s) => string.IsNullOrEmpty(s) ? default : JsonSerializer.Deserialize<T>(s, JsonOpts);

        // Активная транзакция сохранения (ревью v12 п.13): Exec привязывает команду к ней —
        // Microsoft.Data.Sqlite требует cmd.Transaction при активной BeginTransaction (соединение через reflection).
        private object _currentTx;

        private void Exec(DbConnection c, string sql, params (string n, object v)[] ps)
        {
            using (var cmd = c.CreateCommand())
            {
                cmd.CommandText = sql;
                if (_currentTx != null) cmd.GetType().GetProperty("Transaction").SetValue(cmd, _currentTx, null);
                Bind(cmd, ps);
                cmd.ExecuteNonQuery();
            }
        }

        // Scalar/Query не static: привязывают команду к активной транзакции Save (ревью v15 У1.2) —
        // Microsoft.Data.Sqlite требует cmd.Transaction для ЛЮБОЙ команды при активной транзакции,
        // иначе "SELECT last_insert_rowid();" падает сразу после начала транзакции.
        private object Scalar(DbConnection c, string sql, params (string n, object v)[] ps)
        {
            using (var cmd = c.CreateCommand())
            {
                cmd.CommandText = sql;
                if (_currentTx != null) cmd.GetType().GetProperty("Transaction").SetValue(cmd, _currentTx, null);
                Bind(cmd, ps);
                return cmd.ExecuteScalar();
            }
        }

        private DbDataReader Query(DbConnection c, string sql, params (string n, object v)[] ps)
        {
            var cmd = c.CreateCommand();
            cmd.CommandText = sql;
            if (_currentTx != null) cmd.GetType().GetProperty("Transaction").SetValue(cmd, _currentTx, null);
            Bind(cmd, ps);
            return cmd.ExecuteReader();
        }

        private static void Bind(DbCommand cmd, (string n, object v)[] ps)
        {
            foreach (var p in ps)
            {
                var par = cmd.CreateParameter();
                par.ParameterName = p.n;
                par.Value = p.v ?? DBNull.Value;
                cmd.Parameters.Add(par);
            }
        }

        private void EnsureSchema(DbConnection c)
        {
            Exec(c, "CREATE TABLE IF NOT EXISTS Projects(Id INTEGER PRIMARY KEY AUTOINCREMENT, Name TEXT NOT NULL, SavedAt TEXT, Version INTEGER)");
            Exec(c, "CREATE TABLE IF NOT EXISTS Objects(ProjectId INTEGER, Seq INTEGER, Json TEXT)");
            Exec(c, "CREATE TABLE IF NOT EXISTS Connections(ProjectId INTEGER, Seq INTEGER, Json TEXT)");
            Exec(c, "CREATE TABLE IF NOT EXISTS Settings(ProjectId INTEGER, Kind TEXT, Json TEXT)");
        }

        // === v26: прозрачный фолбэк, когда пакет Microsoft.Data.Sqlite недоступен (запрос пользователя) ===
        private readonly FallbackJsonDbStore _fallback = new FallbackJsonDbStore();
        private bool _fallbackMode;

        private bool FallbackMode()
        {
            if (_fallbackMode) return true;
            try { SqliteAssembly(); return false; }
            catch (DllNotFoundException) { _fallbackMode = true; }
            catch (FileNotFoundException) { _fallbackMode = true; }
            catch (InvalidOperationException) { _fallbackMode = true; }
            return _fallbackMode;
        }

        public void Save(ProjectData data, string projectName)
        {
            if (FallbackMode()) { _fallback.Save(data, projectName); return; }
            try { SaveCore(data, projectName); }
            catch (DllNotFoundException) { _fallbackMode = true; _fallback.Save(data, projectName); }
            catch (InvalidOperationException ex) when (ex.Message != null && ex.Message.Contains("Microsoft.Data.Sqlite"))
            { _fallbackMode = true; _fallback.Save(data, projectName); }
        }

        public ProjectData Load(int projectId)
        {
            if (FallbackMode()) return _fallback.Load(projectId);
            try { return LoadCore(projectId); }
            catch (DllNotFoundException) { _fallbackMode = true; return _fallback.Load(projectId); }
            catch (InvalidOperationException ex) when (ex.Message != null && ex.Message.Contains("Microsoft.Data.Sqlite"))
            { _fallbackMode = true; return _fallback.Load(projectId); }
        }

        public List<ProjectDbEntry> ListProjects()
        {
            if (FallbackMode()) return _fallback.ListProjects();
            try { return ListProjectsCore(); }
            catch (DllNotFoundException) { _fallbackMode = true; return _fallback.ListProjects(); }
            catch (InvalidOperationException ex) when (ex.Message != null && ex.Message.Contains("Microsoft.Data.Sqlite"))
            { _fallbackMode = true; return _fallback.ListProjects(); }
        }

        private void SaveCore(ProjectData data, string projectName)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            using (var conn = Open())
            {
                EnsureSchema(conn);
                // Транзакция (ревью v12 п.13): сбой посреди записи не оставляет частичный проект
                var beginTx = conn.GetType().GetMethod("BeginTransaction", Type.EmptyTypes);
                _currentTx = beginTx != null ? beginTx.Invoke(conn, null) : null;
                try
                {
                    Exec(conn, "DELETE FROM Objects WHERE ProjectId IN (SELECT Id FROM Projects WHERE Name=@n)", ("@n", projectName));
                    Exec(conn, "DELETE FROM Connections WHERE ProjectId IN (SELECT Id FROM Projects WHERE Name=@n)", ("@n", projectName));
                    Exec(conn, "DELETE FROM Settings WHERE ProjectId IN (SELECT Id FROM Projects WHERE Name=@n)", ("@n", projectName));
                    Exec(conn, "DELETE FROM Projects WHERE Name=@n", ("@n", projectName));
                    Exec(conn, "INSERT INTO Projects(Name,SavedAt,Version) VALUES(@n,@t,@v)",
                        ("@n", projectName), ("@t", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")), ("@v", data.Version));
                    int projectId = Convert.ToInt32(Scalar(conn, "SELECT last_insert_rowid();"));

                    int seq = 0;
                    foreach (var o in data.Objects)
                        Exec(conn, "INSERT INTO Objects(ProjectId,Seq,Json) VALUES(@p,@s,@j)",
                            ("@p", projectId), ("@s", seq++), ("@j", J(o)));

                    seq = 0;
                    foreach (var cn in data.Connections)
                        Exec(conn, "INSERT INTO Connections(ProjectId,Seq,Json) VALUES(@p,@s,@j)",
                            ("@p", projectId), ("@s", seq++), ("@j", J(cn)));

                    Exec(conn, "INSERT INTO Settings(ProjectId,Kind,Json) VALUES(@p,@k,@j)", ("@p", projectId), ("@k", "Hydraulics"), ("@j", J(data.Hydraulics)));
                    Exec(conn, "INSERT INTO Settings(ProjectId,Kind,Json) VALUES(@p,@k,@j)", ("@p", projectId), ("@k", "DigitalTwin"), ("@j", J(data.DigitalTwin)));
                    if (data.HydSnapshot != null)
                        Exec(conn, "INSERT INTO Settings(ProjectId,Kind,Json) VALUES(@p,@k,@j)", ("@p", projectId), ("@k", "HydSnapshot"), ("@j", J(data.HydSnapshot)));
                    if (data.Flash != null && data.Flash.Count > 0)
                        Exec(conn, "INSERT INTO Settings(ProjectId,Kind,Json) VALUES(@p,@k,@j)", ("@p", projectId), ("@k", "Flash"), ("@j", J(data.Flash)));
                    Exec(conn, "INSERT INTO Settings(ProjectId,Kind,Json) VALUES(@p,@k,@j)", ("@p", projectId), ("@k", "Background"), ("@j", J(data.Background)));
                    Exec(conn, "INSERT INTO Settings(ProjectId,Kind,Json) VALUES(@p,@k,@j)", ("@p", projectId), ("@k", "GradientBackground"), ("@j", J(data.GradientBackground)));
                    if (data.Display != null)
                        Exec(conn, "INSERT INTO Settings(ProjectId,Kind,Json) VALUES(@p,@k,@j)", ("@p", projectId), ("@k", "Display"), ("@j", J(data.Display)));

                    if (data.ViewPanX.HasValue)
                        Exec(conn, "INSERT INTO Settings(ProjectId,Kind,Json) VALUES(@p,@k,@j)", ("@p", projectId), ("@k", "ViewPanX"), ("@j", J(data.ViewPanX)));
                    if (data.ViewPanY.HasValue)
                        Exec(conn, "INSERT INTO Settings(ProjectId,Kind,Json) VALUES(@p,@k,@j)", ("@p", projectId), ("@k", "ViewPanY"), ("@j", J(data.ViewPanY)));
                    if (data.ViewYaw.HasValue)
                        Exec(conn, "INSERT INTO Settings(ProjectId,Kind,Json) VALUES(@p,@k,@j)", ("@p", projectId), ("@k", "ViewYaw"), ("@j", J(data.ViewYaw)));
                    if (data.ViewScale.HasValue)
                        Exec(conn, "INSERT INTO Settings(ProjectId,Kind,Json) VALUES(@p,@k,@j)", ("@p", projectId), ("@k", "ViewScale"), ("@j", J(data.ViewScale)));

                    _currentTx?.GetType().GetMethod("Commit", Type.EmptyTypes)?.Invoke(_currentTx, null);
                }
                catch
                {
                    _currentTx?.GetType().GetMethod("Rollback", Type.EmptyTypes)?.Invoke(_currentTx, null);
                    throw;
                }
                finally { _currentTx = null; }
            }
        }

        private ProjectData LoadCore(int projectId)
        {
            var data = new ProjectData();
            using (var conn = Open())
            {
                EnsureSchema(conn);
                object v = Scalar(conn, "SELECT Version FROM Projects WHERE Id=@i", ("@i", projectId));
                if (v == null) throw new InvalidOperationException("Проект #" + projectId + " не найден в базе.");
                data.Version = Convert.ToInt32(v);

                using (var r = Query(conn, "SELECT Json FROM Objects WHERE ProjectId=@i ORDER BY Seq", ("@i", projectId)))
                    while (r.Read()) data.Objects.Add(D<ObjectData>(Convert.ToString(r[0])));
                using (var r = Query(conn, "SELECT Json FROM Connections WHERE ProjectId=@i ORDER BY Seq", ("@i", projectId)))
                    while (r.Read()) data.Connections.Add(D<ConnectionData>(Convert.ToString(r[0])));
                using (var r = Query(conn, "SELECT Kind,Json FROM Settings WHERE ProjectId=@i", ("@i", projectId)))
                {
                    while (r.Read())
                    {
                        string kind = Convert.ToString(r[0]);
                        string json = Convert.ToString(r[1]);
                        if (kind == "Hydraulics") data.Hydraulics = D<HydraulicsData>(json) ?? new HydraulicsData();
                        else if (kind == "DigitalTwin") data.DigitalTwin = D<DigitalTwinData>(json) ?? new DigitalTwinData();
                        else if (kind == "HydSnapshot") data.HydSnapshot = D<HydSnapshotData>(json);
                        else if (kind == "Flash") data.Flash = D<List<FlashResultData>>(json) ?? new List<FlashResultData>();
                        else if (kind == "Background") data.Background = D<string>(json) ?? "#EAF2F8";
                        else if (kind == "GradientBackground") data.GradientBackground = D<bool>(json);
                        else if (kind == "Display") data.Display = D<DisplaySettings>(json) ?? data.Display;
                        else if (kind == "ViewPanX") data.ViewPanX = D<float?>(json);
                        else if (kind == "ViewPanY") data.ViewPanY = D<float?>(json);
                        else if (kind == "ViewYaw") data.ViewYaw = D<double?>(json);
                        else if (kind == "ViewScale") data.ViewScale = D<float?>(json);
                    }
                }
            }
            return data;
        }

        private List<ProjectDbEntry> ListProjectsCore()
        {
            var list = new List<ProjectDbEntry>();
            using (var conn = Open())
            {
                EnsureSchema(conn);
                using (var r = Query(conn, "SELECT Id,Name,SavedAt FROM Projects ORDER BY Id DESC"))
                    while (r.Read())
                        list.Add(new ProjectDbEntry { Id = Convert.ToInt32(r[0]), Name = Convert.ToString(r[1]), SavedAt = Convert.ToString(r[2]) });
            }
            return list;
        }
    }

    public static class ProjectStores
    {
        public static JsonProjectStore Json() => new JsonProjectStore();
        public static SqliteProjectStore Sqlite(string dbPath = null) => new SqliteProjectStore(dbPath);
        // PostgreSQL/MS SQL: реализуйте IProjectStore с той же схемой таблиц —
        // Projects/Objects/Connections/Settings (JSON-пayload в текстовых колонках).
    }

    /// <summary>Диалог выбора/именования проекта в БД SQLite.</summary>
    public class DatabaseProjectForm : Form
    {
        private readonly bool _saveMode;
        private readonly List<ProjectDbEntry> _entries;
        private readonly ListBox _list;
        private readonly TextBox _name;

        public string ProjectName { get; private set; }
        public int SelectedProjectId { get; private set; }

        public DatabaseProjectForm(bool saveMode)
        {
            _saveMode = saveMode;
            _entries = ProjectStores.Sqlite().ListProjects();

            Text = saveMode ? "BUDcad 2.2 — Сохранить проект в БД (SQLite)" : "BUDcad 2.2 — Открыть проект из БД";
            StartPosition = FormStartPosition.CenterParent;
            Size = new System.Drawing.Size(470, 420);
            MinimumSize = new System.Drawing.Size(440, 380);
            Font = new System.Drawing.Font("Segoe UI", 9.75f);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false;

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 1, RowCount = 4 };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));

            var header = new Label { Text = saveMode ? "Имя проекта:" : "Сохранённые проекты:", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };

            _list = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false };
            foreach (var e in _entries)
                _list.Items.Add(string.Format("#{0}  {1}  ({2})", e.Id, e.Name, e.SavedAt));
            _list.DoubleClick += (s, e) => { if (!_saveMode) ConfirmLoad(); };

            var namePanel = new Panel { Dock = DockStyle.Fill };
            _name = new TextBox { Dock = DockStyle.Fill, Font = new System.Drawing.Font("Consolas", 10f) };
            namePanel.Controls.Add(_name);
            if (saveMode) root.Controls.Add(namePanel, 0, 2);
            else _list.BringToFront();

            var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0) };
            var ok = new Button { Text = saveMode ? "Сохранить" : "Открыть", Width = 110, FlatStyle = FlatStyle.Flat };
            ok.Click += (s, e) => { if (saveMode) ConfirmSave(); else ConfirmLoad(); };
            var cancel = new Button { Text = "Отмена", Width = 92, DialogResult = DialogResult.Cancel, FlatStyle = FlatStyle.Flat, Margin = new Padding(8, 0, 0, 0) };
            buttons.Controls.Add(ok); buttons.Controls.Add(cancel);

            if (saveMode)
            {
                root.Controls.Add(header, 0, 0);
                root.Controls.Add(_list, 0, 1);
                root.Controls.Add(buttons, 0, 3);
            }
            else
            {
                root.Controls.Add(header, 0, 0);
                root.Controls.Add(_list, 0, 1);
                root.Controls.Add(buttons, 0, 2);
            }
            Controls.Add(root);
            CancelButton = cancel;
        }

        private void ConfirmSave()
        {
            string n = _name.Text?.Trim();
            if (string.IsNullOrEmpty(n)) { Toast.Show(this, "Введите имя проекта."); return; }
            ProjectName = n;
            DialogResult = DialogResult.OK;
        }

        private void ConfirmLoad()
        {
            int idx = _list.SelectedIndex;
            if (idx < 0 || idx >= _entries.Count) { Toast.Show(this, "Выберите проект в списке."); return; }
            SelectedProjectId = _entries[idx].Id;
            DialogResult = DialogResult.OK;
        }
    }
}
// ==============================================================================

// ==============================================================================

// ==============================================================================



