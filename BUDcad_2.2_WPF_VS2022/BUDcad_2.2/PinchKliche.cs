

// Excel-«клешё» пинч-анализа: генерация раскрашенной таблицы для ввода потоков
// и загрузка заполненного файла обратно в таблицу потоков.
// XLSX собирается как минимальный SpreadsheetML-пакет (ZipArchive, без внешних
// библиотек) — по образцу DocxReport (v16): строгий минимальный валидный OOXML.
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace TechScheme
{
    public static class PinchKliche
    {
        // ------------------------- Генерация XLSX -------------------------

        public static byte[] BuildXlsx(IList<PinchStream> streams, double hoursPerYear, string title)
        {
            // Сп2-эт3 (TASK_11): прежний формат — только лист «Потоки», байт-совместимо с r49
            return WriteXlsx(new[] { new Sheet { Name = "Потоки", Rows = BuildStreamRows(streams, hoursPerYear, title) } });
        }

        /// <summary>
        /// Сп2-эт3 (TASK_11, решение владельца В-2 от 01:54 27.11.2026): кейс — переносимый артефакт
        /// кураторского маппинга. Лист «Маппинг» создаётся ВСЕГДА — даже пустым (стабильный формат
        /// кейса); заполнение — только если текущий маппинг не пуст. Лист «Потоки» остаётся ПЕРВЫМ
        /// (sheet1.xml) — старые сборки читают только первый лист.
        /// </summary>
        public static byte[] BuildXlsx(IList<PinchStream> streams, double hoursPerYear, string title, PinchMappingData mapping)
        {
            return WriteXlsx(new[]
            {
                new Sheet { Name = "Потоки", Rows = BuildStreamRows(streams, hoursPerYear, title) },
                new Sheet { Name = PinchKlicheMapping.SheetName, Rows = BuildMappingRows(mapping) },
            });
        }

        private static List<List<Cell>> BuildStreamRows(IList<PinchStream> streams, double hoursPerYear, string title)
        {
            var rows = new List<List<Cell>>();
            rows.Add(new List<Cell> { new Cell { S = 5, Text = title == null ? "Пинч-анализ — клешё потоков (BUDcad 2.2)" : title } });
            rows.Add(new List<Cell>
            {
                new Cell { S = 3, Text = "Заполните ячейки утилит и сохраните файл. «Загрузить из клешё…» в BUDcad прочитает этот лист." },
            });
            rows.Add(new List<Cell>());
            rows.Add(Header());
            for (int i = 0; i < streams.Count; i++)
            {
                var st = streams[i];
                int fill = st.IsHot ? 1 : 2; // 1 = оранжевый (горячий), 2 = голубой (холодный)
                rows.Add(new List<Cell>
                {
                    CellN(i + 1, fill),
                    CellS(st.Name, fill),
                    CellS(st.IsHot ? "Горячий" : "Холодный", fill),
                    CellN(st.Ts, fill),
                    CellN(st.Tt, fill),
                    CellN(st.CpKW, fill),
                    CellS(st.UtilityName ?? "", fill),
                    CellN(double.IsNaN(st.UtilityCostRubKwh) ? 0.0 : st.UtilityCostRubKwh, fill),
                    CellN(double.IsNaN(st.UtilityFactKW) ? 0.0 : st.UtilityFactKW, fill),
                    CellS(st.Note ?? "", fill),
                });
            }
            rows.Add(new List<Cell>());
            rows.Add(new List<Cell>
            {
                CellS("Часов работы в год:", 3),
                CellN(hoursPerYear, 3),
                CellS("Часы работы используются в расчёте ЭСП (экономии)", 3),
            });
            rows.Add(new List<Cell>());
            rows.Add(new List<Cell> { CellS("СПРАВКА:", 3), CellS("«Утилита» — чем греют/охлаждают поток (пар 12 бар, охлаждающая вода, воздух...).", 3) });
            rows.Add(new List<Cell> { CellS("", 3), CellS("«Цена руб/кВт·ч» — стоимость тепловой энергии утилиты за кВт·ч (пар ~0.0025, вода ~0.0004).", 3) });
            rows.Add(new List<Cell> { CellS("", 3), CellS("«Факт нагрузка кВт» — сколько утилиты тратится на поток СЕЙЧАС (без рекуперации). Пусто — утилита не используется.", 3) });
            rows.Add(new List<Cell> { CellS("", 3), CellS("ЭСП = (факт − минимум после рекуперации) · цена · часы работы. Считается в BUDcad на вкладке «Таргетинг».", 3) });
            return rows;
        }

        // Сп2-эт3: лист «Маппинг» — шапка по полям PinchStreamMapData; над таблицей — служебные ячейки
        // «Версия маппинга:» и «Файл сцены:»; строки — с заливкой по типу потока (как лист «Потоки»)
        private static List<List<Cell>> BuildMappingRows(PinchMappingData mapping)
        {
            var rows = new List<List<Cell>>();
            rows.Add(new List<Cell> { new Cell { S = 5, Text = "Маппинг кураторского импорта (BUDcad)" } });
            rows.Add(new List<Cell>
            {
                CellS("Версия маппинга:", 3),
                CellN(mapping == null ? 1 : mapping.Version, 3),
                CellS("Формат листа «Маппинг» (справочно)", 3),
            });
            rows.Add(new List<Cell>
            {
                CellS("Файл сцены:", 3),
                CellS(mapping == null ? "" : mapping.SceneFile, 3),
                CellS("Сцена, из которой делался импорт (перенос на другую машину)", 3),
            });
            rows.Add(new List<Cell>());
            rows.Add(new List<Cell>
            {
                CellH("Имя потока"), CellH("Горячий? (1/0)"), CellH("ConnId трубопровода"),
                CellH("Имя трубопровода"), CellH("В пинч (1/0)"),
            });
            if (mapping != null && !mapping.IsEmpty)
            {
                foreach (var s in mapping.Streams)
                {
                    if (s == null) continue;
                    int fill = s.IsHot ? 1 : 2;
                    rows.Add(new List<Cell>
                    {
                        CellS(s.StreamName, fill),
                        CellN(s.IsHot ? 1 : 0, fill),
                        CellN(s.ConnectionId, fill),
                        CellS(s.ConnectionName, fill),
                        CellN(s.Included ? 1 : 0, fill),
                    });
                }
            }
            return rows;
        }

        private static List<Cell> Header()
        {
            return new List<Cell>
            {
                CellH("№"), CellH("Название"), CellH("Тип"), CellH("T нач, °C"), CellH("T кон, °C"),
                CellH("m·cp, кВт/К"), CellH("Утилита"), CellH("Цена, руб/кВт·ч"), CellH("Факт нагрузка, кВт"), CellH("Примечание"),
            };
        }

        private class Sheet { public string Name; public List<List<Cell>> Rows; }
        private class Cell
        {
            public string Text;
            public double? Number;
            public int S;          // индекс стиля
        }

        private static Cell CellN(double v, int style) => new Cell { Number = v, S = style };
        private static Cell CellS(string v, int style) => new Cell { Text = v ?? "", S = style };
        private static Cell CellH(string v) => new Cell { Text = v, S = 0 };

        // ------------------------- Низкоуровневый XLSX -------------------------

        private static string Ref(int r, int c) // r: 1-based, c: 0-based
        {
            string col = "";
            int n = c + 1;
            while (n > 0) { n--; col = (char)('A' + n % 26) + col; n /= 26; }
            return col + r.ToString(CultureInfo.InvariantCulture);
        }

        // Индексы стилей: 0 = шапка (тёмный фон, белый жирный), 1 = горячий, 2 = холодный,
        // 3 = служебный, 4 = без заливки, 5 = заголовок листа
        private static readonly string[] FillColors = { "3A4656", "E8602C", "2EAAC8", "F2E9DC" };

        private static byte[] WriteXlsx(Sheet[] sheets)
        {
            var styles = new StringBuilder();
            styles.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            styles.Append("<styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">");
            styles.Append("<fonts count=\"2\"><font><sz val=\"11\"/><name val=\"Calibri\"/></font><font><b/><sz val=\"12\"/><color rgb=\"FFFFFFFF\"/><name val=\"Calibri\"/></font></fonts>");
            styles.Append("<fills count=\"" + (FillColors.Length + 2) + "\">");
            styles.Append("<fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill>");
            for (int i = 0; i < FillColors.Length; i++)
                styles.Append("<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FF" + FillColors[i] + "\"/></patternFill></fill>");
            styles.Append("</fills>");
            styles.Append("<borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders>");
            styles.Append("<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>");
            styles.Append("<cellXfs count=\"6\">");
            // fills: 0 = none, 1 = gray125, 2 = FillColors[0] (шапка), 3 = [1] (горячий), 4 = [2] (холодный), 5 = [3] (служебный)
            styles.Append("<xf numFmtId=\"0\" fontId=\"1\" fillId=\"2\" borderId=\"0\" xfId=\"0\" applyAlignment=\"1\"><alignment vertical=\"center\"/></xf>");
            styles.Append("<xf numFmtId=\"0\" fontId=\"0\" fillId=\"3\" borderId=\"0\" xfId=\"0\" applyAlignment=\"1\"><alignment vertical=\"center\"/></xf>");
            styles.Append("<xf numFmtId=\"0\" fontId=\"0\" fillId=\"4\" borderId=\"0\" xfId=\"0\" applyAlignment=\"1\"><alignment vertical=\"center\"/></xf>");
            styles.Append("<xf numFmtId=\"0\" fontId=\"0\" fillId=\"5\" borderId=\"0\" xfId=\"0\" applyAlignment=\"1\"><alignment vertical=\"center\"/></xf>");
            styles.Append("<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyAlignment=\"1\"><alignment vertical=\"center\"/></xf>");
            styles.Append("<xf numFmtId=\"0\" fontId=\"1\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyAlignment=\"1\"><alignment vertical=\"center\"/></xf>");
            styles.Append("</cellXfs>");
            styles.Append("</styleSheet>");
            string stylesXml = styles.ToString();

            var wb = new StringBuilder();
            wb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            wb.Append("<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">");
            wb.Append("<sheets>");
            for (int i = 0; i < sheets.Length; i++)
                wb.Append("<sheet name=\"" + Esc(sheets[i].Name) + "\" sheetId=\"" + (i + 1) + "\" r:id=\"rId" + (i + 1) + "\"/>");
            wb.Append("</sheets></workbook>");

            var sheetsXml = new List<string>();
            foreach (var sh in sheets)
            {
                var w = new StringBuilder();
                w.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
                w.Append("<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">");
                w.Append("<sheetData>");
                for (int ri = 0; ri < sh.Rows.Count; ri++)
                {
                    w.Append("<row r=\"" + (ri + 1) + "\">");
                    for (int ci = 0; ci < sh.Rows[ri].Count; ci++)
                    {
                        var c = sh.Rows[ri][ci];
                        string rf = Ref(ri + 1, ci);
                        if (c.Number.HasValue)
                            w.Append("<c r=\"" + rf + "\" s=\"" + c.S + "\"><v>" + c.Number.Value.ToString("R", CultureInfo.InvariantCulture) + "</v></c>");
                        else
                            w.Append("<c r=\"" + rf + "\" s=\"" + c.S + "\" t=\"inlineStr\"><is><t>" + Esc(c.Text) + "</t></is></c>");
                    }
                    w.Append("</row>");
                }
                w.Append("</sheetData></worksheet>");
                sheetsXml.Add(w.ToString());
            }

            using (var ms = new MemoryStream())
            {
                using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
                {
                    AddEntry(zip, "[Content_Types].xml",
                        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                        "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
                        "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
                        "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
                        "<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>" +
                        string.Join("", sheets.Select((_, i) => "<Override PartName=\"/xl/worksheets/sheet" + (i + 1) + ".xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>")) +
                        "<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>" +
                        "</Types>");
                    AddEntry(zip, "_rels/.rels",
                        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                        "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                        "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/>" +
                        "</Relationships>");
                    AddEntry(zip, "xl/workbook.xml", wb.ToString());
                    var wbRels = new StringBuilder();
                    wbRels.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
                    wbRels.Append("<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">");
                    for (int i = 0; i < sheets.Length; i++)
                        wbRels.Append("<Relationship Id=\"rId" + (i + 1) + "\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet" + (i + 1) + ".xml\"/>");
                    wbRels.Append("<Relationship Id=\"rId" + (sheets.Length + 1) + "\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/>");
                    wbRels.Append("</Relationships>");
                    AddEntry(zip, "xl/_rels/workbook.xml.rels", wbRels.ToString());
                    for (int i = 0; i < sheets.Length; i++)
                        AddEntry(zip, "xl/worksheets/sheet" + (i + 1) + ".xml", sheetsXml[i]);
                    AddEntry(zip, "xl/styles.xml", stylesXml);
                }
                return ms.ToArray();
            }
        }

        private static void AddEntry(ZipArchive zip, string path, string content)
        {
            var entry = zip.CreateEntry(path, CompressionLevel.Optimal);
            using (var sw = new StreamWriter(entry.Open(), new UTF8Encoding(false))) sw.Write(content);
        }

        private static string Esc(string s) => (s ?? "").Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");

        // ------------------------- Парсинг XLSX -------------------------

        public static (List<PinchStream> streams, double hoursPerYear, List<string> warnings) ParseXlsx(byte[] data)
        {
            // Сп2-эт3 (TASK_11): прежняя сигнатура — лист «Маппинг» не читается (mapping = null)
            return ParseXlsxCore(data, false, out _);
        }

        /// <summary>
        /// Сп2-эт3 (TASK_11): чтение книги по ВСЕМ листам (workbook.xml + rels): лист «Потоки» —
        /// по имени, для чужих файлов — fallback по шапке «Название»; лист «Маппинг» — опционально
        /// по имени (старые кейсы без листа — mapping = null).
        /// </summary>
        public static (List<PinchStream> streams, double hoursPerYear, List<string> warnings) ParseXlsx(byte[] data, out PinchMappingData mapping)
        {
            return ParseXlsxCore(data, true, out mapping);
        }

        private static (List<PinchStream> streams, double hoursPerYear, List<string> warnings) ParseXlsxCore(byte[] data, bool readMapping, out PinchMappingData mapping)
        {
            var streams = new List<PinchStream>();
            var warnings = new List<string>();
            double hours = 8000;
            bool hoursParsed = false; // v37 (ревью 19): реальный ввод «8000» не должен считаться «не распарсенным»
            mapping = null;

            using (var ms = new MemoryStream(data))
            using (var zip = new ZipArchive(ms, ZipArchiveMode.Read))
            {
                var shared = ReadShared(zip);
                var sheets = SheetFiles(zip);   // Сп2-эт3: порядок и имена листов книги
                if (sheets.Count == 0)
                {
                    // прежний fallback: sheet1.xml, иначе первый xl/worksheets/sheet*.xml
                    var legacy = zip.Entries.FirstOrDefault(e => e.FullName == "xl/worksheets/sheet1.xml")
                              ?? zip.Entries.FirstOrDefault(e => e.FullName.StartsWith("xl/worksheets/sheet", StringComparison.OrdinalIgnoreCase) && e.FullName.EndsWith(".xml"));
                    if (legacy != null) sheets.Add((null, legacy.FullName));
                }

                ZipArchiveEntry sheetEntry = null;
                List<Dictionary<string, string>> rows = null;
                var named = sheets.FirstOrDefault(s => s.Name == "Потоки");
                if (named.Path != null)
                {
                    sheetEntry = zip.GetEntry(named.Path);
                }
                else
                {
                    // чужой файл: первый лист с шапкой «Название» (прежний смысл «первого листа»)
                    foreach (var s in sheets)
                    {
                        var e2 = zip.GetEntry(s.Path);
                        if (e2 == null) continue;
                        var r2 = ReadSheetRows(e2, shared);
                        if (r2 != null && r2.Any(d => d.Values.Any(v => v != null && v.Trim().Equals("Название", StringComparison.OrdinalIgnoreCase))))
                        {
                            sheetEntry = e2;
                            rows = r2;
                            break;
                        }
                    }
                    if (sheetEntry == null && sheets.Count > 0) sheetEntry = zip.GetEntry(sheets[0].Path);
                }
                if (sheetEntry == null) { warnings.Add("В файле нет листов."); return (streams, hours, warnings); }
                if (rows == null) rows = ReadSheetRows(sheetEntry, shared);
                if (rows == null) { warnings.Add("Лист «Потоки» пуст."); return (streams, hours, warnings); }

                // Поиск шапки: строка с ячейкой «Название»
                int headRow = -1;
                Dictionary<string, string> head = null;
                for (int i = 0; i < rows.Count; i++)
                {
                    foreach (var kv in rows[i])
                        if (kv.Value != null && kv.Value.Trim().Equals("Название", StringComparison.OrdinalIgnoreCase)) { headRow = i; head = rows[i]; break; }
                    if (headRow >= 0) break;
                }
                if (headRow < 0) { warnings.Add("Шапка «Название» не найдена — это не клешё BUDcad."); return (streams, hours, warnings); }

                // КП4.1 (TASK_14, приёмка Димы п.1): толерантный маппинг шапки. Прежние прямые
                // GetCol-вызовы не узнавали «m.ср» (кириллическая «ср» — гомоглиф «cp») и «Нагрузка»
                // вместо «Факт нагрузка», поле при промахе пропускалось молча. Заголовки нормализуются
                // (NormHeader: Trim → нижний регистр → «·»/«.»/«,» → пробел → схлопывание; В-2: «ё»→«е»)
                // и сопоставляются паттернам; обход — слева направо по индексу колонки (явный ключ
                // сортировки), при равных приоритетах берётся самая левая колонка.
                var headCols = new List<KeyValuePair<int, string>>();   // индекс колонки → исходный заголовок
                foreach (var kv in head)
                {
                    string v = (kv.Value ?? "").Trim();
                    if (v.Length == 0) continue;
                    headCols.Add(new KeyValuePair<int, string>(ColIndexOf(kv.Key), v));
                }
                headCols.Sort((x, y) => x.Key.CompareTo(y.Key));   // явный ключ: индекс колонки
                var norms = new List<string>();   // нормализованные заголовки, параллельно headCols
                foreach (var hc in headCols) norms.Add(NormHeader(hc.Value));
                int FirstPos(Func<string, bool> match)
                {
                    for (int i = 0; i < norms.Count; i++)
                        if (match(norms[i])) return i;
                    return -1;
                }
                string ColLetter(int pos) => pos >= 0 ? ColName(headCols[pos].Key) : null;
                string HeadText(int pos) => pos >= 0 ? headCols[pos].Value : null;
                Func<string, bool> isName = n => n.Contains("название"), isType = n => n.Contains("тип"),
                    isTs = n => n.StartsWith("t нач", StringComparison.Ordinal) || n.StartsWith("нач", StringComparison.Ordinal),
                    isTt = n => n.StartsWith("t кон", StringComparison.Ordinal) || n.StartsWith("кон", StringComparison.Ordinal),
                    isCp = IsCpHeader,   // «m·cp»/«m.ср»/«m cp»/«m·ср» (латиница/кириллица)
                    isUtil = n => n.Contains("утилит"), isPrice = n => n.Contains("цена"),
                    isFact = n => n.Contains("факт"), isLoad = n => n.Contains("нагруз"),
                    isNote = n => n.Contains("примеч") || n.Contains("коммент");
                int namePos = FirstPos(isName), typePos = FirstPos(isType), tsPos = FirstPos(isTs), ttPos = FirstPos(isTt),
                    cpPos = FirstPos(isCp), utilPos = FirstPos(isUtil), pricePos = FirstPos(isPrice),
                    factPos = FirstPos(isFact), notePos = FirstPos(isNote);
                if (factPos < 0) factPos = FirstPos(isLoad);   // В-1 (дефолт): приоритет «факт» > «нагруз»
                else
                {
                    // R57 (ТЗ, сверка импорта клешё): колонки «нагрузка», ПРОИГРАВШИЕ приоритет
                    // колонке факта, не молчат — их данные не переносятся, оператор обязан это
                    // видеть в предупреждениях (прежнее поведение: молчаливый пропуск).
                    // Перебор ВСЕХ load-колонок: «Факт нагрузка» тоже содержит «нагруз» и не считается.
                    for (int i57 = 0; i57 < norms.Count; i57++)
                        if (i57 != factPos && isLoad(norms[i57]) && !isFact(norms[i57]))
                            warnings.Add($"Колонка «{headCols[i57].Value}» не перенесена: приоритет у колонки факта «{headCols[factPos].Value}» (данные колонки нагрузки игнорируются).");
                }
                string colName = ColLetter(namePos), colType = ColLetter(typePos), colTs = ColLetter(tsPos),
                       colTt = ColLetter(ttPos), colCp = ColLetter(cpPos), colUtil = ColLetter(utilPos),
                       colPrice = ColLetter(pricePos), colFact = ColLetter(factPos), colNote = ColLetter(notePos);
                string nameTs = HeadText(tsPos), nameTt = HeadText(ttPos), nameCp = HeadText(cpPos),
                       namePrice = HeadText(pricePos), nameFact = HeadText(factPos);   // имена колонок для диагностики ячеек

                // КП4.1 (TASK_14): явные предупреждения о нераспознанных колонках (У3: что не так →
                // где смотреть → что сделать; прежнее поведение — молчаливый пропуск поля)
                if (colCp == null) warnings.Add("Колонка m·cp не распознана — потоки перенесены без m·cp; проверь шапку кейса.");
                if (colUtil == null) warnings.Add("Колонка утилиты не распознана — имена утилит не перенесены; проверь шапку кейса.");
                if (colPrice == null) warnings.Add("Колонка цены не распознана — цены не перенесены; проверь шапку кейса.");
                if (colFact == null) warnings.Add("Колонка факт-нагрузки не распознана — факт-нагрузка не перенесена; проверь шапку кейса.");
                var unknownCols = new List<string>();
                for (int i = 0; i < norms.Count; i++)
                {
                    if (norms[i].StartsWith("№", StringComparison.Ordinal)) continue;   // порядковый номер — колонка клешё BUDcad
                    if (isName(norms[i]) || isType(norms[i]) || isTs(norms[i]) || isTt(norms[i]) || isCp(norms[i])
                        || isUtil(norms[i]) || isPrice(norms[i]) || isFact(norms[i]) || isLoad(norms[i]) || isNote(norms[i])) continue;
                    unknownCols.Add(headCols[i].Value);
                }
                if (unknownCols.Count > 0)
                {
                    // кап 10 имён, далее «… и ещё N»; порядок — как в шапке (слева направо), без сортировки
                    var shown = unknownCols.Count > 10 ? unknownCols.GetRange(0, 10) : unknownCols;
                    string names = string.Join(", ", shown);
                    if (unknownCols.Count > 10) names += "… и ещё " + (unknownCols.Count - 10).ToString(CultureInfo.InvariantCulture);
                    warnings.Add("Не распознанные колонки шапки: " + names + ". Данные из них не переносились.");
                }

                // КП4.1 (TASK_14): диагностика нечисловых ячеек РАСПОЗНАННЫХ числовых колонок
                // (T нач/T кон/m·cp/цена/факт): поведение значений прежнее (0/NaN), меняется только
                // молчание — счётчик копится построчно, одно агрегированное предупреждение в конце
                var badNums = new Dictionary<string, NumMiss>();   // ключ — имя колонки из шапки файла
                void RecordBadNum(string rawName, string v)
                {
                    if (rawName == null || v == null || string.IsNullOrWhiteSpace(v)) return;   // пустая ячейка — не промах
                    if (TryParseNum(v, out _)) return;
                    if (!badNums.TryGetValue(rawName, out NumMiss m)) { m = new NumMiss(); badNums[rawName] = m; }
                    m.Count++;
                    if (m.Samples.Count < 3) m.Samples.Add(v.Trim());
                }

                for (int i = headRow + 1; i < rows.Count; i++)
                {
                    var row = rows[i];
                    string name = colName != null && row.TryGetValue(colName, out var n) ? n : null;
                    string all = string.Join(" ", row.Values.Where(v => v != null));
                    if (all.Contains("Часов работы в год"))
                    {
                        foreach (var kv in row)
                        {
                            double h;
                            if (double.TryParse(kv.Value, NumberStyles.Any, CultureInfo.InvariantCulture, out h) && h > 0 && !kv.Value.TrimStart().StartsWith("Часов")) // v38 (ревью 6): проверка ЯЧЕЙКИ (all = вся строка → условие всегда ложно)
                            { hours = h; hoursParsed = true; break; }
                        }
                        // число часов — в СЛЕДУЮЩЕЙ колонке строки «Часов работы в год:»
                        if (!hoursParsed)
                        {
                            string key = null;
                            foreach (var kv in row) if (kv.Value != null && kv.Value.Contains("Часов")) { key = kv.Key; break; }
                            if (key != null)
                            {
                                int colIdx = ColIndexOf(key);
                                foreach (var kv in row)
                                    if (kv.Key.StartsWith(ColName(colIdx + 1)))
                                        if (double.TryParse(kv.Value, NumberStyles.Any, CultureInfo.InvariantCulture, out hours) || double.TryParse(kv.Value, NumberStyles.Any, CultureInfo.CurrentCulture, out hours)) break;
                            }
                        }
                        continue;
                    }
                    if (all.Contains("СПРАВКА") || all.Contains("ЭСП (энергосберегающий")) break;
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    if (name.Trim().Equals("№", StringComparison.OrdinalIgnoreCase)) continue;

                    string type = colType != null && row.TryGetValue(colType, out var t) ? t : "";
                    bool hot = type.Contains("Гор");
                    string tsCell = colTs != null && row.TryGetValue(colTs, out var a) ? a : null;
                    string ttCell = colTt != null && row.TryGetValue(colTt, out var b) ? b : null;
                    string cpCell = colCp != null && row.TryGetValue(colCp, out var c) ? c : null;
                    double Ts = tsCell != null ? ParseD(tsCell) : 0;
                    double Tt = ttCell != null ? ParseD(ttCell) : 0;
                    double cp = cpCell != null ? ParseD(cpCell) : 0;
                    RecordBadNum(nameTs, tsCell);   // КП4.1: значение прежнее (0), но промах больше не молчит
                    RecordBadNum(nameTt, ttCell);
                    RecordBadNum(nameCp, cpCell);
                    var st = new PinchStream { Name = name.Trim(), IsHot = hot, Ts = Ts, Tt = Tt, CpKW = cp };
                    if (colUtil != null && row.TryGetValue(colUtil, out var u)) st.UtilityName = u.Trim();
                    if (colPrice != null && row.TryGetValue(colPrice, out var pr)) { RecordBadNum(namePrice, pr); double d = ParseD(pr); st.UtilityCostRubKwh = d > 0 ? d : double.NaN; }
                    if (colFact != null && row.TryGetValue(colFact, out var f)) { RecordBadNum(nameFact, f); double d = ParseD(f); st.UtilityFactKW = d > 0 ? d : double.NaN; }
                    if (colNote != null && row.TryGetValue(colNote, out var nt)) st.Note = nt.Trim();
                    if (st.CpKW <= 0) warnings.Add($"«{st.Name}»: m·cp не задан или ≤ 0 — поток будет пропущен при расчёте.");
                    streams.Add(st);
                }
                // КП4.1 (TASK_14): одно агрегированное предупреждение на колонку с нечисловыми
                // ячейками (порядок — как в шапке, слева направо; дубликаты имён — один отчёт)
                foreach (var hc in headCols)
                {
                    if (!badNums.TryGetValue(hc.Value, out NumMiss m)) continue;
                    badNums.Remove(hc.Value);
                    warnings.Add("В колонке " + hc.Value + ": " + m.Count.ToString(CultureInfo.InvariantCulture)
                        + " ячеек не прочитаны как числа (первые: " + string.Join(", ", m.Samples) + ").");
                }
                if (readMapping) mapping = ReadMappingSheet(zip, sheets, shared, warnings);
            }
            return (streams, hours, warnings);
        }

        // ---------------- КП4.1 (TASK_14): вспомогательные методы парсера ----------------

        /// <summary>КП4.1 (TASK_14): нормализация заголовка шапки для толерантного сопоставления:
        /// Trim → нижний регистр → «·»/«.»/«,» → пробел → схлопывание пробелов; В-2 (дефолт): «ё»→«е».</summary>
        private static string NormHeader(string h)
        {
            h = (h ?? "").Trim().ToLowerInvariant().Replace('·', ' ').Replace('.', ' ').Replace(',', ' ').Replace('ё', 'е');
            var sb = new StringBuilder();
            foreach (string part in h.Split(' '))
            {
                if (part.Length == 0) continue;
                if (sb.Length > 0) sb.Append(' ');
                sb.Append(part);
            }
            return sb.ToString();
        }

        /// <summary>КП4.1 (TASK_14): колонка m·cp — заголовок начинается с «m» и содержит «cp»
        /// ИЛИ кириллическое «ср» (гомоглиф «cp»: принимаются «m·cp», «m.ср», «m cp», «m·ср»).
        /// Замена с→c, р→p — ТОЛЬКО здесь (глобальная транслитерация сломала бы «Тип»/«Цена»).</summary>
        private static bool IsCpHeader(string norm)
        {
            if (norm == null || norm.Length == 0 || norm[0] != 'm') return false;
            var sb = new StringBuilder(norm.Length);
            foreach (char ch in norm)
            {
                if (ch == 'с') sb.Append('c');        // кириллическая «с» — латинская «c»
                else if (ch == 'р') sb.Append('p');  // кириллическая «р» — латинская «p»
                else sb.Append(ch);
            }
            return sb.ToString().Contains("cp");
        }

        /// <summary>КП4.1 (TASK_14): та же цепочка нормализации, что у ParseD (Trim → без
        /// пробелов → запятая → точка): true = число (пустая ячейка — тоже true, d = 0:
        /// пусто — не промах); false = нечисловое значение (диагностика «В колонке …»).</summary>
        private static bool TryParseNum(string v, out double d)
        {
            if (string.IsNullOrWhiteSpace(v)) { d = 0; return true; }
            v = v.Trim().Replace(" ", "").Replace('\u00A0', ' ').Replace(",", ".");
            return double.TryParse(v, NumberStyles.Any, CultureInfo.InvariantCulture, out d);
        }

        /// <summary>КП4.1 (TASK_14): счётчик нечисловых ячеек одной колонки (имя колонки — из шапки файла).</summary>
        private sealed class NumMiss
        {
            public int Count;
            public readonly List<string> Samples = new List<string>();
        }

        private static List<string> ReadShared(ZipArchive zip)
        {
            var shared = new List<string>();
            var ssEntry = zip.Entries.FirstOrDefault(e => e.FullName == "xl/sharedStrings.xml");
            if (ssEntry != null)
            {
                using (var rd = new StreamReader(ssEntry.Open(), Encoding.UTF8))
                {
                    string xml = rd.ReadToEnd();
                    int p = 0;
                    while ((p = xml.IndexOf("<si>", p, StringComparison.Ordinal)) >= 0)
                    {
                        int e2 = xml.IndexOf("</si>", p, StringComparison.Ordinal);
                        if (e2 < 0) break;
                        string seg = xml.Substring(p + 4, e2 - p - 4);
                        var sb = new StringBuilder();
                        int q = 0;
                        while ((q = seg.IndexOf("<t", q, StringComparison.Ordinal)) >= 0)
                        {
                            int tEnd = seg.IndexOf('>', q);
                            if (tEnd < 0) break;
                            bool closing = seg[tEnd - 1] == '/';
                            int close = seg.IndexOf("</t>", tEnd, StringComparison.Ordinal);
                            if (!closing)
                            {
                                int vEnd = close < 0 ? seg.Length : close;
                                sb.Append(seg.Substring(tEnd + 1, Math.Max(0, vEnd - tEnd - 1)));
                                q = (close < 0 ? seg.Length : close + 4);
                            }
                            else q = tEnd + 1;
                        }
                        shared.Add(Unesc(sb.ToString()));
                        p = e2 + 5;
                    }
                }
            }
            return shared;
        }

        /// <summary>Строки листа в словари «колонка → значение»; null = нет sheetData (пустой/битый лист).</summary>
        private static List<Dictionary<string, string>> ReadSheetRows(ZipArchiveEntry entry, List<string> shared)
        {
            string xmlSheet;
            using (var rd = new StreamReader(entry.Open(), Encoding.UTF8)) xmlSheet = rd.ReadToEnd();
            var rows = new List<Dictionary<string, string>>();
            int rp = xmlSheet.IndexOf("<sheetData");
            if (rp < 0) return null;
            int rpEnd = xmlSheet.IndexOf("</sheetData>", rp, StringComparison.Ordinal);
            if (rpEnd < 0) return null; // Сп2-эт3: страховка пустого/битого листа
            string body = xmlSheet.Substring(rp, rpEnd - rp);
            int p2 = 0;
            while ((p2 = body.IndexOf("<row ", p2, StringComparison.Ordinal)) >= 0)
            {
                int rEnd = body.IndexOf("</row>", p2, StringComparison.Ordinal);
                if (rEnd < 0) break;
                string rowXml = body.Substring(p2, rEnd - p2);
                var dict = new Dictionary<string, string>();
                int cp = 0;
                while ((cp = rowXml.IndexOf("<c ", cp, StringComparison.Ordinal)) >= 0)
                {
                    int cEnd = rowXml.IndexOf("</c>", cp, StringComparison.Ordinal);
                    if (cEnd < 0) break;
                    string cellXml = rowXml.Substring(cp, cEnd - cp);
                    string refAttr = Attr(cellXml, "r");
                    string t = Attr(cellXml, "t");
                    string val = "";
                    int v = cellXml.IndexOf("<v>", StringComparison.Ordinal);
                    if (v >= 0)
                    {
                        int ve = cellXml.IndexOf("</v>", v, StringComparison.Ordinal);
                        val = cellXml.Substring(v + 3, ve - v - 3);
                    }
                    if (t == "inlineStr")
                    {
                        int isStart = cellXml.IndexOf("<t>", StringComparison.Ordinal);
                        int ise = cellXml.IndexOf("</t>", isStart >= 0 ? isStart : 0, StringComparison.Ordinal);
                        if (isStart >= 0 && ise > isStart) val = cellXml.Substring(isStart + 3, ise - isStart - 3);
                    }
                    if (t == "s" && int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out int idx) && idx >= 0 && idx < shared.Count)
                        val = shared[idx];
                    if (!string.IsNullOrEmpty(refAttr)) dict[ColOf(refAttr)] = Unesc(val);
                    cp = cEnd + 4;
                }
                rows.Add(dict);
                p2 = rEnd + 6;
            }
            return rows;
        }

        /// <summary>Сп2-эт3: листы книги в порядке workbook.xml: (имя, путь) через rels; пусто — нет книги.</summary>
        private static List<(string Name, string Path)> SheetFiles(ZipArchive zip)
        {
            var list = new List<(string Name, string Path)>();
            var wbEntry = zip.Entries.FirstOrDefault(e => e.FullName == "xl/workbook.xml");
            var relsEntry = zip.Entries.FirstOrDefault(e => e.FullName == "xl/_rels/workbook.xml.rels");
            if (wbEntry == null || relsEntry == null) return list;
            string wb, rels;
            using (var rd = new StreamReader(wbEntry.Open(), Encoding.UTF8)) wb = rd.ReadToEnd();
            using (var rd = new StreamReader(relsEntry.Open(), Encoding.UTF8)) rels = rd.ReadToEnd();

            var byRid = new Dictionary<string, string>();
            int p = 0;
            while ((p = rels.IndexOf("<Relationship ", p, StringComparison.Ordinal)) >= 0)
            {
                int e2 = rels.IndexOf("/>", p, StringComparison.Ordinal);
                if (e2 < 0) e2 = rels.IndexOf("</Relationship>", p, StringComparison.Ordinal);
                if (e2 < 0) break;
                string tag = rels.Substring(p, e2 - p);
                string id = Attr(tag, "Id");
                string target = Attr(tag, "Target");
                string type = Attr(tag, "Type") ?? "";
                if (id != null && target != null && type.EndsWith("/worksheet", StringComparison.Ordinal))
                    byRid[id] = NormSheetPath(target);
                p = e2 + 2;
            }

            int q = 0;
            while ((q = wb.IndexOf("<sheet ", q, StringComparison.Ordinal)) >= 0)
            {
                int e3 = wb.IndexOf("/>", q, StringComparison.Ordinal);
                if (e3 < 0) e3 = wb.IndexOf("</sheet>", q, StringComparison.Ordinal);
                if (e3 < 0) break;
                string tag = wb.Substring(q, e3 - q);
                string name = Attr(tag, "name");
                string rid = Attr(tag, "r:id");
                if (rid != null && byRid.TryGetValue(rid, out string path) && path != null)
                    list.Add((name, path));
                q = e3 + 2;
            }
            return list;
        }

        /// <summary>Цель rels → путь в пакете: «worksheets/sheet1.xml» → «xl/worksheets/sheet1.xml».</summary>
        private static string NormSheetPath(string target)
        {
            if (string.IsNullOrEmpty(target)) return null;
            target = target.Replace('\\', '/');
            if (target.StartsWith("/xl/", StringComparison.Ordinal)) return target.Substring(1);
            if (target.StartsWith("xl/", StringComparison.Ordinal)) return target;
            if (target.StartsWith("/", StringComparison.Ordinal)) return target.Substring(1);
            return "xl/" + target;
        }

        /// <summary>
        /// Сп2-эт3: лист «Маппинг» → PinchMappingData. Нет листа / пустой / без шапки «Имя потока» —
        /// null (старый кейс). Служебные ячейки над таблицей: «Версия маппинга:» и «Файл сцены:» —
        /// значение в СЛЕДУЮЩЕЙ колонке той же строки. Отсутствующие ячейки данных — дефолты
        /// PinchStreamMapData (ConnId = -1, Included = true, IsHot = true).
        /// </summary>
        private static PinchMappingData ReadMappingSheet(ZipArchive zip, List<(string Name, string Path)> sheets, List<string> shared, List<string> warnings)
        {
            var kv = sheets.FirstOrDefault(s => s.Name == PinchKlicheMapping.SheetName);
            if (kv.Path == null) return null;   // старый кейс без листа «Маппинг»
            var entry = zip.GetEntry(kv.Path);
            if (entry == null) return null;
            var rows = ReadSheetRows(entry, shared);
            if (rows == null || rows.Count == 0) return null;   // пустой лист = пустой маппинг

            int headRow = -1;
            Dictionary<string, string> head = null;
            for (int i = 0; i < rows.Count; i++)
            {
                foreach (var kvv in rows[i])
                    if (kvv.Value != null && kvv.Value.Trim().Equals("Имя потока", StringComparison.OrdinalIgnoreCase)) { headRow = i; head = rows[i]; break; }
                if (headRow >= 0) break;
            }
            if (headRow < 0)
            {
                warnings.Add("Лист «Маппинг»: шапка «Имя потока» не найдена — маппинг не прочитан.");
                return null;
            }

            var m = new PinchMappingData { Version = 1, SceneFile = "" };
            for (int i = 0; i < headRow; i++)   // служебные ячейки над таблицей
            {
                foreach (var kvv in rows[i])
                {
                    string v = kvv.Value ?? "";
                    if (v.Contains("Версия маппинга"))
                    {
                        string next = rows[i].TryGetValue(ColName(ColIndexOf(kvv.Key) + 1), out var ver) ? ver : null;
                        double d = ParseD(next);
                        if (d > 0) m.Version = (int)Math.Round(d);
                    }
                    else if (v.Contains("Файл сцены"))
                    {
                        string scene = rows[i].TryGetValue(ColName(ColIndexOf(kvv.Key) + 1), out var sc) ? (sc ?? "").Trim() : "";
                        if (scene.Length > 0) m.SceneFile = scene;
                    }
                }
            }

            var cols = new Dictionary<string, string>();
            foreach (var kvv in head)
            {
                string v = (kvv.Value ?? "").Trim();
                if (v.Length == 0) continue;
                cols[v] = ColOf(kvv.Key);
            }
            string GetCol(string headerName)
            {
                foreach (var kvv in cols)
                    if (kvv.Key.StartsWith(headerName, StringComparison.OrdinalIgnoreCase)) return kvv.Value;
                return null;
            }
            string colName = GetCol("Имя потока");
            if (colName == null) { warnings.Add("Лист «Маппинг»: шапка «Имя потока» не найдена — маппинг не прочитан."); return null; }
            string colHot = GetCol("Горячий"), colConn = GetCol("ConnId"), colConnName = GetCol("Имя трубопровода"), colInc = GetCol("В пинч");

            for (int i = headRow + 1; i < rows.Count; i++)
            {
                var row = rows[i];
                string name = row.TryGetValue(colName, out var nm) ? (nm ?? "").Trim() : "";
                if (name.Length == 0) continue;
                var s = new PinchStreamMapData { StreamName = name };
                if (colHot != null && row.TryGetValue(colHot, out var hot)
                    && double.TryParse((hot ?? "").Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out double dHot))
                    s.IsHot = dHot > 0.5;
                if (colConn != null && row.TryGetValue(colConn, out var cid)
                    && double.TryParse((cid ?? "").Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out double dCid))
                    s.ConnectionId = (int)Math.Round(dCid);
                if (colConnName != null && row.TryGetValue(colConnName, out var cn)) s.ConnectionName = (cn ?? "").Trim();
                if (colInc != null && row.TryGetValue(colInc, out var inc)
                    && double.TryParse((inc ?? "").Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out double dInc))
                    s.Included = dInc > 0.5;
                m.Streams.Add(s);
            }
            if (m.Streams.Count == 0) return null;   // пустая таблица = пустой маппинг
            return m;
        }

        private static double ParseD(string v)
        {
            if (string.IsNullOrWhiteSpace(v)) return 0;
            v = v.Trim().Replace(" ", "").Replace('\u00A0', ' ').Replace(",", ".");
            return double.TryParse(v, NumberStyles.Any, CultureInfo.InvariantCulture, out double d) ? d : 0;
        }

        private static string Unesc(string s)
        {
            if (string.IsNullOrEmpty(s)) return s ?? "";
            // Развертываем числовые сущности (&#1053; / &#x415;) — так пишут Excel/скрипты;
            // порядок: именованные разворачиваем ПОСЛЕ числовых, чтобы &amp; не «съел» &amp;#...
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '&' && i + 1 < s.Length && s[i + 1] == '#')
                {
                    int end = s.IndexOf(';', i + 2);
                    if (end > i + 1 && end - i <= 10)
                    {
                        string body = s.Substring(i + 2, end - i - 2);
                        try
                        {
                            int code = body.StartsWith("x", StringComparison.OrdinalIgnoreCase)
                                ? Convert.ToInt32(body.Substring(1), 16) : int.Parse(body, CultureInfo.InvariantCulture);
                            sb.Append(char.ConvertFromUtf32(code));
                            i = end; continue;
                        }
                        catch { /* не сущность — символ '&' остаётся */ }
                    }
                }
                sb.Append(s[i]);
            }
            return sb.ToString().Replace("&amp;", "&").Replace("&lt;", "<").Replace("&gt;", ">").Replace("&quot;", "\"");
        }

        private static string Attr(string xml, string name)
        {
            int i = xml.IndexOf(" " + name + "=\"", StringComparison.Ordinal);
            if (i < 0) return null;
            int s = i + name.Length + 3;
            int e = xml.IndexOf('"', s);
            return e < 0 ? null : xml.Substring(s, e - s);
        }

        private static string ColOf(string cellRef)
        {
            var sb = new StringBuilder();
            foreach (char ch in cellRef)
                if (char.IsLetter(ch)) sb.Append(ch); else break;
            return sb.ToString();
        }
        private static int ColIndexOf(string cellRef)
        {
            int n = 0;
            foreach (char ch in ColOf(cellRef)) n = n * 26 + (char.ToUpperInvariant(ch) - 'A' + 1);
            return n;
        }
        private static string ColName(int idx)
        {
            string col = "";
            int n = idx;
            while (n > 0) { n--; col = (char)('A' + n % 26) + col; n /= 26; }
            return col;
        }
    }
}
// ==============================================================================



