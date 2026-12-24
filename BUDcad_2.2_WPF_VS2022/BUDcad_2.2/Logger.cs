

// Файловый лог: уровни, метки времени, запись исключений (Logger.FilePath в сообщениях об ошибках).
// ============================================================================
using System;
using System.IO;

namespace TechScheme
{
    public static class Logger
    {
        private static readonly object _lock = new object();
        private const long MaxSizeBytes = 1024 * 1024;

        private static string _dirW27 = null;
        /// <summary>w27: log.txt — в КОРНЕ приложения (рядом с exe), как просил владелец;
        /// если писать в корень нельзя — fallback: %LOCALAPPDATA%\BUDcad (как раньше).</summary>
        public static string Dir
        {
            get
            {
                if (_dirW27 != null) return _dirW27;
                try
                {
                    var p = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "log.txt");
                    using (var fs0 = File.Open(p, FileMode.Append, FileAccess.Write, FileShare.Read)) { }
                    _dirW27 = AppDomain.CurrentDomain.BaseDirectory;
                }
                catch { _dirW27 = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BUDcad"); }
                return _dirW27;
            }
        }
        public static string FilePath => Path.Combine(Dir, "log.txt");

        public static void Write(string message)
        {
            try
            {
                lock (_lock)
                {
                    Directory.CreateDirectory(Dir);
                    RotateIfNeeded();
                    File.AppendAllText(FilePath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + message + Environment.NewLine);
                }
            }
            catch { /* страховка v55.18: логгер не должен ронять приложение (риск рекурсии логирования) */ }
        }

        public static void WriteException(string context, Exception ex)
        {
            if (ex == null) return;
            Write("ОШИБКА [" + context + "]: " + ex.Message);
            Write(ex.ToString());
        }

        private static void RotateIfNeeded()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var fi = new FileInfo(FilePath);
                    if (fi.Length > MaxSizeBytes)
                    {
                        string backup = Path.Combine(Dir, "log.old.txt");
                        if (File.Exists(backup)) File.Delete(backup);
                        File.Move(FilePath, backup);
                    }
                }
            }
            catch { /* страховка v55.18: логгер не должен ронять приложение (риск рекурсии логирования) */ }
        }
    }
}

// ==============================================================================

// ==============================================================================



