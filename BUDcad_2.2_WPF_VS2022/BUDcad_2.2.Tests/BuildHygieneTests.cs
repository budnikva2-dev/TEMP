
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace TechScheme.Tests
{
    /// <summary>
    /// v58.9.2 (Н-1): гигиена сборки — каждый *.cs верхнего уровня в папке тестового проекта
    /// обязан быть подключён в csproj. Класс дефекта «54 теста 20 версий не выполнялись»
    /// (файлы на диске есть, но в сборку не попали) больше не повторится.
    /// </summary>
    public class BuildHygieneTests
    {
        private const string ProjectFileName = "BUDcad_2.2.Tests.csproj";

        [Fact]
        public void AllTestFiles_AreCompiled()
        {
            string projDir = FindProjectDir();
            Assert.True(projDir != null,
                "csproj не найден: подъём от " + AppContext.BaseDirectory + " до " + ProjectFileName + " не дал результата");

            string projPath = Path.Combine(projDir, ProjectFileName);
            Assert.True(File.Exists(projPath), "csproj не найден по пути: " + projPath);

            // 1) файлы на диске (верхний уровень, без bin/obj)
            List<string> onDisk = Directory
                .GetFiles(projDir, "*.cs", SearchOption.TopDirectoryOnly)
                .Select(f => Path.GetFileName(f))
                .OrderBy(f => f, StringComparer.Ordinal)
                .ToList();

            // 2) файлы, подключённые в csproj
            List<string> inProject = LoadCompileItems(projPath);

            // 3) есть на диске, но не подключены
            List<string> missing = onDisk
                .Where(f => !inProject.Contains(f, StringComparer.OrdinalIgnoreCase))
                .OrderBy(f => f, StringComparer.Ordinal)
                .ToList();

            if (missing.Count > 0)
            {
                Assert.True(false,
                    "Не подключены в " + ProjectFileName + " (" + missing.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) + " шт.): "
                    + string.Join(", ", missing));
            }

            Assert.True(onDisk.Count > 0, "В папке тестового проекта не найдено ни одного .cs");
        }

        private static string FindProjectDir()
        {
            DirectoryInfo dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, ProjectFileName)))
                    return dir.FullName;
                dir = dir.Parent;
            }
            return null;
        }

        private static List<string> LoadCompileItems(string projPath)
        {
            XDocument doc = XDocument.Load(projPath);
            return doc.Descendants()
                .Where(e => e.Name.LocalName == "Compile")
                .Select(e => (string)e.Attribute("Include"))
                .Where(v => !string.IsNullOrWhiteSpace(v))
                .Select(v => Path.GetFileName(v.Replace('\\', '/').Trim()))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }
}

