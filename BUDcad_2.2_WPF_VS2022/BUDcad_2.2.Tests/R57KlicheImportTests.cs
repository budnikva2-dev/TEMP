

// R57 (ТЗ, сверка №1 «импорт таблицы тепловых нагрузок Excel-клешё»): приёмочный прогон
// на РЕАЛИСТИЧНОМ файле Excel (реконструкция формата заказчика — настоящий xlsx/zip).
// Проверяется: (а) распознавание шапки с «m.ср» (кириллический гомоглиф) и «m·cp»;
// (б) трактовка колонки «Нагрузка» как фактических данных; (в) приоритет фактических
// данных над расчётными; (г) НЕМОЛЧАНИЕ: предупреждения о нераспознанных колонках,
// отсутствующих колонках и нечисловых ячейках.
// Прим.: файл заказчика в txt-сборку не входит — прогон на реконструкции; файл владельца
// прогоняется дополнительно по этому же сценарию (шапка совпадает с клешё-шаблоном BUDcad).
// ==============================================================================
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class R57KlicheImportTests
    {
        // ---- генератор настоящего xlsx (zip + SharedStrings + worksheet) ----
        private static byte[] MakeXlsx(string[] headers, string[][] dataRows)
        {
            var shared = new List<string>();
            int S(string s)
            {
                var idx = shared.IndexOf(s);
                if (idx < 0) { shared.Add(s); idx = shared.Count - 1; }
                return idx;
            }
            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            sb.Append("<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData>");
            void Row(int r, IList<string> cells)
            {
                sb.Append($"<row r=\"{r}\">");
                for (int c = 0; c < cells.Count; c++)
                {
                    string col = ColName(c);
                    if (cells[c] == null) continue;
                    sb.Append($"<c r=\"{col}{r}\" t=\"s\"><v>{S(cells[c])}</v></c>");
                }
                sb.Append("</row>");
            }
            Row(1, headers);
            for (int i = 0; i < dataRows.Length; i++) Row(2 + i, dataRows[i]);
            sb.Append("</sheetData></worksheet>");

            var ss = new StringBuilder();
            ss.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            ss.Append("<sst xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" count=\"").Append(shared.Count).Append("\" uniqueCount=\"").Append(shared.Count).Append("\">");
            foreach (var s in shared) ss.Append("<si><t>").Append(s.Replace("&", "&amp;").Replace("<", "&lt;")).Append("</t></si>");
            ss.Append("</sst>");

            using (var ms = new MemoryStream())
            {
                using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
                {
                    void Entry(string path, string content)
                    {
                        var e = zip.CreateEntry(path, CompressionLevel.Optimal);
                        using (var sw = new StreamWriter(e.Open(), new UTF8Encoding(false))) sw.Write(content);
                    }
                    Entry("[Content_Types].xml",
                        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                        "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
                        "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
                        "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
                        "<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>" +
                        "<Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>" +
                        "<Override PartName=\"/xl/sharedStrings.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sharedStrings+xml\"/></Types>");
                    Entry("_rels/.rels",
                        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                        "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                        "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
                    Entry("xl/workbook.xml",
                        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                        "<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">" +
                        "<sheets><sheet name=\"Потоки\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>");
                    Entry("xl/_rels/workbook.xml.rels",
                        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                        "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                        "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/></Relationships>");
                    Entry("xl/sharedStrings.xml", ss.ToString());
                    Entry("xl/worksheets/sheet1.xml", sb.ToString());
                }
                return ms.ToArray();
            }
        }
        private static string ColName(int i)
        {
            string s = ""; i++;
            while (i > 0) { int m = (i - 1) % 26; s = (char)('A' + m) + s; i = (i - 1) / 26; }
            return s;
        }

        // ---------- Сверка 1а: шапка «m.ср» (кириллица) + «Нагрузка» (без слова «факт») ----------
        [Fact]
        public void R57_Kliche_Header_MsrCyrillic_And_Nagruzka_As_Fact()
        {
            // Шапка в стиле заказчика: кириллический гомоглиф «m.ср» и «Нагрузка» вместо
            // «Факт нагрузка», плюс НЕРАСПОЗНАВАЕМАЯ колонка «Резерв подразделения»
            // (программа обязана предупредить, а не пропустить молча).
            var bytes = MakeXlsx(
                new[] { "№", "Название", "Тип", "T нач, °C", "T кон, °C", "m.ср, кВт/К", "Утилита", "Цена, руб/кВт·ч", "Нагрузка", "Резерв подразделения", "Примечание" },
                new[]
                {
                    new[] { "1", "Реактор Р-1 (выгрузка)", "Горячий", "120", "60", "2.5", "Оборотная вода", "0.9", "180", "секретно", "рекуперация возможна" },
                    new[] { "2", "Питание колонны", "Холодный", "25", "110", "1.8", "Пар 4 атм", "1.6", "130", "", "подогрев" },
                });
            var (streams, hours, warnings) = PinchKliche.ParseXlsx(bytes);
            Assert.Equal(2, streams.Count);
            // (а) m.ср распознан (кириллический гомоглиф cp)
            Assert.Equal(2.5, streams[0].CpKW, 6);
            Assert.Equal(1.8, streams[1].CpKW, 6);
            // (б) «Нагрузка» трактована как ФАКТ
            Assert.Equal(180.0, streams[0].UtilityFactKW, 6);
            Assert.Equal(130.0, streams[1].UtilityFactKW, 6);
            // прочие поля
            Assert.Equal(120.0, streams[0].Ts, 6);
            Assert.Equal(60.0, streams[0].Tt, 6);
            Assert.True(streams[0].IsHot);
            Assert.False(streams[1].IsHot);
            Assert.Equal("Оборотная вода", streams[0].UtilityName);
            // (г) НЕМОЛЧАНИЕ: нераспознанная колонка упомянута в предупреждениях
            Assert.Contains(warnings, w => w.Contains("Резерв подразделения"));
            Assert.Contains(warnings, w => w.Contains("Не распознанные колонки"));
        }

        // ---------- Сверка 1б: каноническая шапка «m·cp» + «Факт нагрузка» — приоритет факта ----------
        [Fact]
        public void R57_Kliche_Header_McpDot_PriorityFactOverLoad()
        {
            // Обе колонки: «Факт нагрузка» и «Расчётная нагрузка» — приоритет у ФАКТА (В-1).
            var bytes = MakeXlsx(
                new[] { "№", "Название", "Тип", "T нач", "T кон", "m·cp", "Утилита", "Цена", "Факт нагрузка, кВт", "Расчётная нагрузка" },
                new[]
                {
                    new[] { "1", "Рецикл К-1", "Горячий", "95", "45", "3.2", "Вода ОС", "0.8", "210", "999" },
                });
            var (streams, _, warnings) = PinchKliche.ParseXlsx(bytes);
            Assert.Single(streams);
            // (а) m·cp (латиница, с точкой-разделителем) распознан
            Assert.Equal(3.2, streams[0].CpKW, 6);
            // (в) ПРИОРИТЕТ ФАКТА: взято 210 (факт), а не 999 (расчёт)
            Assert.Equal(210.0, streams[0].UtilityFactKW, 6);
            // R57 (ТЗ сверка 1): проигравшая колонка «Расчётная нагрузка» НЕ МОЛЧИТ — данные из
            // неё не переносятся (приоритет факта), оператор видит предупреждение
            Assert.Contains(warnings, w => w.Contains("Расчётная нагрузка") && w.Contains("не перенесена"));
        }

        // ---------- Сверка 1в: отсутствие ключевых колонок — предупреждения ----------
        [Fact]
        public void R57_Kliche_MissingColumns_WarnNotSilent()
        {
            var bytes = MakeXlsx(
                new[] { "№", "Название", "Тип", "T нач", "T кон" }, // нет m·cp, утилиты, цены, факта
                new[] { new[] { "1", "Поток А", "Горячий", "80", "40" } });
            var (streams, _, warnings) = PinchKliche.ParseXlsx(bytes);
            Assert.Single(streams);
            Assert.Contains(warnings, w => w.Contains("m·cp не распознана"));
            Assert.Contains(warnings, w => w.Contains("утилиты не распознана"));
            Assert.Contains(warnings, w => w.Contains("цены не распознана"));
            Assert.Contains(warnings, w => w.Contains("факт-нагрузки не распознана"));
        }

        // ---------- Сверка 1г: нечисловые ячейки распознанных колонок — агрегированное предупреждение ----------
        [Fact]
        public void R57_Kliche_NonNumericCells_WarnNotSilent()
        {
            var bytes = MakeXlsx(
                new[] { "№", "Название", "Тип", "T нач", "T кон", "m·cp", "Утилита", "Цена", "Факт нагрузка" },
                new[]
                {
                    new[] { "1", "Поток с опечаткой", "Горячий", "восемьдесят", "40", "две целых", "Вода", "0.8", "много" },
                    new[] { "2", "Нормальный поток", "Холодный", "10", "50", "1.1", "Пар", "1.5", "75" },
                });
            var (streams, _, warnings) = PinchKliche.ParseXlsx(bytes);
            Assert.Equal(2, streams.Count);
            // значения при промахе прежние (0/NaN), но промах не молчит:
            Assert.Equal(0.0, streams[0].CpKW, 6);
            Assert.True(double.IsNaN(streams[0].UtilityFactKW));
            Assert.Contains(warnings, w => w.Contains("нечисл") || w.Contains("не число") || w.Contains("T нач"));
            // нормальная строка не даёт промахов по этим колонкам
            Assert.Equal(1.1, streams[1].CpKW, 6);
        }
    }
}



