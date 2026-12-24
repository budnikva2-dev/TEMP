

// Отчёт по пинч-анализу (DOCX, минимальный валидный OOXML через ZipArchive —
// по образцу ReportBuilder): введение с теорией метода, исходные данные,
// проблемная таблица, таргетинг, сетчатая диаграмма (PNG), аппараты и утилиты,
// ЭСП и выводы. Повествование: теория → данные → расчёт → выводы.
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace TechScheme
{
    public static class PinchReport
    {
        public static void Write(string path, PinchResult result, List<PinchStream> streams,
            PinchDesign design, Bitmap gridImage, double hoursPerYear, double espRubPerYear, string espNote)
        {
            var images = new Dictionary<string, Bitmap>();
            int imageCounter = 0;
            string nextImageRel() { imageCounter++; return "rIdImg" + imageCounter; }

            var doc = new StringBuilder();
            doc.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            doc.AppendLine("<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"");
            doc.AppendLine("  xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"");
            doc.AppendLine("  xmlns:wp=\"http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing\"");
            doc.AppendLine("  xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\"");
            doc.AppendLine("  xmlns:pic=\"http://schemas.openxmlformats.org/drawingml/2006/picture\">");
            doc.AppendLine("<w:body>");

            int section = 1;
            doc.Append(Par("Отчёт по пинч-анализу теплотехнической схемы", "center", true, 36));
            doc.Append(Par("BUDcad 2.2 (v32) — энерготехнологический анализ", "center", false, 24));
            doc.Append(Par("к.т.н. Будник В.А. • ООО «Хаммель IT» • 2026", "center", false, 20));
            doc.Append(Par("Сформирован: " + DateTime.Now.ToString("dd.MM.yyyy HH:mm"), "center", false, 18));

            // 1. Введение и метод
            doc.Append(Par(section++ + ". Введение и метод", "left", true, 26));
            doc.Append(Par("Пинч-анализ — термодинамический метод определения минимально достижимых затрат горячей " +
                "и холодной утилит для заданной системы тепловых потоков. Метод оперирует сдвинутыми (на ΔTmin/2) " +
                "температурами потоков и строит каскад тепла по интервалам температур (problem table).", "left", false, 21));
            doc.Append(Par("Ключевые понятия. ΔTmin — минимальный допустимый перепад температур теплообмена; чем он меньше, " +
                "тем больше возможная рекуперация, но тем больше требуемая поверхность аппаратов. Точка касания составных " +
                "кривых после сдвига называется пинчем (горячее/холодное значения). QHmin и QCmin — минимальные нагрузки " +
                "горячей и холодной утилит; в пинч-точке каскад обращается в ноль.", "left", false, 21));
            doc.Append(Par("Сетчатая (grid) диаграмма изображает синтезированную сеть теплообменников: полосы потоков, " +
                "кружки аппаратов, утилиты по краям. В BUDcad 2.2 сеть синтезируется по CP-правилам с учётом ограничений " +
                "пинча, затем выполняется merge-проход (объединение аппаратов); сохранение MER (minimum energy requirement) " +
                "проверяется автоматически (PinchEngine.MerPreserved).", "left", false, 21));

            // 2. Исходные данные
            doc.Append(Par(section++ + ". Исходные данные (потоки и утилиты)", "left", true, 26));
            var sRows = new List<string[]> { new[] { "№", "Название", "Тип", "T нач, °C", "T кон, °C", "m·cp, кВт/К", "Утилита", "Цена, руб/кВт·ч", "Факт нагрузка, кВт" } };
            int i = 1;
            foreach (var st in streams.Where(s => s.Enabled))
                sRows.Add(new[] {
                    (i++).ToString(), st.Name, st.IsHot ? "Горячий" : "Холодный",
                    st.Ts.ToString("0.#", CultureInfo.InvariantCulture), st.Tt.ToString("0.#", CultureInfo.InvariantCulture),
                    st.CpKW.ToString("0.###", CultureInfo.InvariantCulture),
                    string.IsNullOrEmpty(st.UtilityName) ? "—" : st.UtilityName,
                    double.IsNaN(st.UtilityCostRubKwh) ? "—" : st.UtilityCostRubKwh.ToString("0.#####", CultureInfo.InvariantCulture),
                    double.IsNaN(st.UtilityFactKW) ? "—" : st.UtilityFactKW.ToString("0.#", CultureInfo.InvariantCulture) });
            if (sRows.Count == 1) doc.Append(Par("Потоки не заданы.", "left", false, 21));
            else doc.Append(Table(sRows));

            // 3. Таргетинг
            doc.Append(Par(section++ + ". Результаты таргетинга", "left", true, 26));
            if (result == null || !result.Valid)
            {
                doc.Append(Par("Таргетинг не выполнен: " + (result != null ? result.Error : "не рассчитан"), "left", false, 21));
            }
            else
            {
                // v37 (ревью 13): мёртвая переменная ci удалена
                doc.Append(Par($"ΔTmin = {result.DTmin.ToString("0.#", CultureInfo.InvariantCulture)} °C", "left", false, 21));
                doc.Append(Par($"QHmin (горячая утилита) = {result.QHmin.ToString("0.#", CultureInfo.InvariantCulture)} кВт", "left", false, 21));
                doc.Append(Par($"QCmin (холодная утилита) = {result.QCmin.ToString("0.#", CultureInfo.InvariantCulture)} кВт", "left", false, 21));
                doc.Append(Par(double.IsNaN(result.PinchHot)
                    ? "Пинч: пороговая задача (пинч-точки нет)."
                    : $"Пинч: горячее плечо {result.PinchHot.ToString("0.#", CultureInfo.InvariantCulture)} °C, холодное плечо {result.PinchCold.ToString("0.#", CultureInfo.InvariantCulture)} °C", "left", false, 21));
                doc.Append(Par($"Суммарная нагрузка горячих потоков = {result.TotalHotDuty.ToString("0.#", CultureInfo.InvariantCulture)} кВт; холодных = {result.TotalColdDuty.ToString("0.#", CultureInfo.InvariantCulture)} кВт", "left", false, 21));
                doc.Append(Par($"Максимальная рекуперация = {result.RecoveryMax.ToString("0.#", CultureInfo.InvariantCulture)} кВт ({(result.TotalHotDuty > 0 ? 100.0 * result.RecoveryMax / result.TotalHotDuty : 0).ToString("0.#", CultureInfo.InvariantCulture)}% от горячих)", "left", false, 21));

                doc.Append(Par("3.1. Проблемная таблица (сдвинутые интервалы и каскад)", "left", true, 24));
                var pRows = new List<string[]> { new[] { "T сдв. верх, °C", "T сдв. низ, °C", "ΣCP гор, кВт/К", "ΣCP хол, кВт/К", "ΔH, кВт", "Каскад вх, кВт", "Каскад вых, кВт" } };
                foreach (var iv in result.Intervals)
                    pRows.Add(new[] {
                        iv.THi.ToString("0.#", CultureInfo.InvariantCulture), iv.TLo.ToString("0.#", CultureInfo.InvariantCulture),
                        iv.HotCP.ToString("0.###", CultureInfo.InvariantCulture), iv.ColdCP.ToString("0.###", CultureInfo.InvariantCulture),
                        iv.DeltaH.ToString("0.#", CultureInfo.InvariantCulture), iv.CascIn.ToString("0.#", CultureInfo.InvariantCulture), iv.CascOut.ToString("0.#", CultureInfo.InvariantCulture) });
                doc.Append(Table(pRows));
                doc.Append(Par("Пинч находится в интервале, где каскад достигает минимума (после нормировки — нуля).", "left", false, 20));
            }

            // 4. Сетчатая диаграмма
            if (gridImage != null)
            {
                doc.Append(Par(section++ + ". Сетчатая диаграмма сети теплообменников", "left", true, 26));
                string relId = nextImageRel();
                images[relId] = gridImage;
                doc.Append(ImageBlock(relId, "Сетчатая диаграмма", gridImage.Width, gridImage.Height));
                doc.Append(Par("Полосы — потоки (горячие — оранжевые, холодные — голубые), кружки — теплообменники, стрелки — утилиты, " +
                    "пунктир — пинч. Аппараты не переносят тепло через пинч; утилиты ставятся только на крайних температурных уровнях.", "left", false, 20));
            }

            // 5. Сеть
            if (design != null && design.Valid)
            {
                doc.Append(Par(section++ + ". Синтезированная сеть: аппараты и утилиты", "left", true, 26));
                var eRows = new List<string[]> { new[] { "Область", "Горячая ветвь", "Холодная ветвь", "Нагрузка, кВт", "Горячая T, °C", "Холодная T, °C" } };
                foreach (var ex in design.Exchangers)
                    eRows.Add(new[] {
                        ex.AbovePinch ? "над пинчем" : "под пинчем", ex.HotLabel, ex.ColdLabel,
                        ex.DutyKW.ToString("0.#", CultureInfo.InvariantCulture),
                        ex.ThIn.ToString("0.#", CultureInfo.InvariantCulture) + "→" + ex.ThOut.ToString("0.#", CultureInfo.InvariantCulture),
                        ex.TcIn.ToString("0.#", CultureInfo.InvariantCulture) + "→" + ex.TcOut.ToString("0.#", CultureInfo.InvariantCulture) });
                doc.Append(Table(eRows));
                var uRows = new List<string[]> { new[] { "Область", "Утилита", "Нагрузка, кВт" } };
                foreach (var u in design.Utilities)
                    uRows.Add(new[] { u.Region, u.IsHot ? "Горячая (нагрев)" : "Холодная (охлаждение)", u.DutyKW.ToString("0.#", CultureInfo.InvariantCulture) });
                doc.Append(Table(uRows));
                if (design.Warnings.Count > 0)
                {
                    doc.Append(Par("Предупреждения синтеза:", "left", true, 21));
                    foreach (var w in design.Warnings) doc.Append(Par("• " + w, "left", false, 20));
                }
                doc.Append(Par($"Всего аппаратов: {design.Exchangers.Count}; утилит: {design.Utilities.Count}. MER сохранён: " +
                    (PinchEngine.MerPreserved(design, result) ? "да" : "нет (проверка не пройдена — см. предупреждения)"), "left", false, 21));
            }

            // 6. ЭСП
            doc.Append(Par(section++ + ". Энергосберегающий потенциал (ЭСП)", "left", true, 26));
            if (!string.IsNullOrEmpty(espNote) && espNote != "ok")
                doc.Append(Par("ЭСП не рассчитан: " + espNote, "left", false, 21));
            else
            {
                doc.Append(Par($"ЭСП = {espRubPerYear.ToString("N0", CultureInfo.InvariantCulture)} руб/год при {hoursPerYear.ToString("0", CultureInfo.InvariantCulture)} ч/год работы.", "left", false, 21));
                doc.Append(Par("ЭСП считается как (фактическое потребление утилиты − минимальное после рекуперации) × стоимость × часы работы. " +
                    "Фактические нагрузки и цены утилит задаются в таблице потоков (вкладка «Потоки») или в Excel-клешё.", "left", false, 20));
            }

            // 7. Выводы
            doc.Append(Par(section++ + ". Выводы и рекомендации", "left", true, 26));
            if (result != null && result.Valid)
            {
                double qhCur = streams.Where(s => s.Enabled && !s.IsHot && !double.IsNaN(s.UtilityFactKW)).Sum(s => s.UtilityFactKW);
                double qcCur = streams.Where(s => s.Enabled && s.IsHot && !double.IsNaN(s.UtilityFactKW)).Sum(s => s.UtilityFactKW);
                if (qhCur > 0 || qcCur > 0)
                {
                    doc.Append(Par($"Фактическое потребление утилит: горячая {qhCur.ToString("0.#", CultureInfo.InvariantCulture)} кВт, холодная {qcCur.ToString("0.#", CultureInfo.InvariantCulture)} кВт. " +
                        $"Таргет-минимум: {result.QHmin.ToString("0.#", CultureInfo.InvariantCulture)} и {result.QCmin.ToString("0.#", CultureInfo.InvariantCulture)} кВт соответственно.", "left", false, 21));
                    if (qhCur > result.QHmin + 1e-6)
                        doc.Append(Par($"Горячая утилита перерасходуется на {(qhCur - result.QHmin).ToString("0.#", CultureInfo.InvariantCulture)} кВт — это тепловой резерв рекуперации.", "left", false, 21));
                    if (qcCur > result.QCmin + 1e-6)
                        doc.Append(Par($"Холодная утилита перерасходуется на {(qcCur - result.QCmin).ToString("0.#", CultureInfo.InvariantCulture)} кВт.", "left", false, 21));
                }
                else doc.Append(Par("Фактические нагрузки утилит не заданы — заполните их на вкладке «Потоки» или в Excel-клешё.", "left", false, 21));
                doc.Append(Par("Рекомендации: перенос тепла через пинч одновременно увеличивает и QH, и QC; обмены допускаются только внутри " +
                    "плеч; сеть проектируется «сверху вниз»: сначала над пинчем, затем под пинчем.", "left", false, 21));
            }
            else doc.Append(Par("Таргетинг не выполнен — заполните потоки и выполните расчёт на вкладке «Таргетинг».", "left", false, 21));

            doc.AppendLine("</w:body></w:document>");
            WriteDocx(path, doc.ToString(), images);
        }

        // --------------------------- DOCX-хелперы (как в ReportBuilder) ---------------------------
        private static string Par(string text, string align, bool bold, int halfPoints)
        {
            var sb = new StringBuilder();
            sb.Append("<w:p><w:pPr><w:jc w:val=\"" + align + "\"/><w:spacing w:after=\"80\"/></w:pPr>");
            sb.Append("<w:r><w:rPr>" + (bold ? "<w:b/>" : "") + "<w:sz w:val=\"" + halfPoints + "\"/></w:rPr>");
            sb.Append("<w:t xml:space=\"preserve\">" + Esc(text) + "</w:t></w:r></w:p>");
            return sb.ToString();
        }

        private static string Table(List<string[]> rows)
        {
            var sb = new StringBuilder();
            sb.Append("<w:tbl><w:tblPr><w:tblBorders>" +
                "<w:top w:val=\"single\" w:sz=\"4\"/><w:left w:val=\"single\" w:sz=\"4\"/><w:bottom w:val=\"single\" w:sz=\"4\"/><w:right w:val=\"single\" w:sz=\"4\"/>" +
                "</w:tblBorders></w:tblPr>");
            for (int r = 0; r < rows.Count; r++)
            {
                sb.Append("<w:tr>");
                foreach (var cell in rows[r])
                {
                    sb.Append("<w:tc><w:tcPr><w:tcW w:w=\"0\" w:type=\"auto\"/></w:tcPr>");
                    sb.Append("<w:p><w:pPr><w:jc w:val=\"left\"/></w:pPr><w:r><w:rPr>" + (r == 0 ? "<w:b/>" : "") + "<w:sz w:val=\"18\"/></w:rPr>" +
                        "<w:t xml:space=\"preserve\">" + Esc(cell ?? "") + "</w:t></w:r></w:p></w:tc>");
                }
                sb.Append("</w:tr>");
            }
            sb.Append("</w:tbl>");
            return sb.ToString();
        }

        private static string ImageBlock(string relId, string name, int w, int h)
        {
            int maxW = 6000000; // ~16,7 см — не выходит за полезную ширину полосы A4 (21 см − поля 4 см); раньше 18,3 см наезжали на поля (ревью 12)
            double scale = Math.Min(1.0, (double)maxW / (w * 9525.0));
            int cx = (int)(w * 9525.0 * scale), cy = (int)(h * 9525.0 * scale);
            return "<w:p><w:r><w:drawing>" +
                "<wp:inline distT=\"0\" distB=\"0\" distL=\"0\" distR=\"0\">" +
                "<wp:extent cx=\"" + cx + "\" cy=\"" + cy + "\"/>" +
                "<wp:docPr id=\"1\" name=\"" + Esc(name) + "\"/>" +
                "<a:graphic xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\">" +
                "<a:graphicData uri=\"http://schemas.openxmlformats.org/drawingml/2006/picture\">" +
                "<pic:pic xmlns:pic=\"http://schemas.openxmlformats.org/drawingml/2006/picture\">" +
                "<pic:nvPicPr><pic:cNvPr id=\"1\" name=\"" + Esc(name) + "\"/><pic:cNvPicPr/></pic:nvPicPr>" +
                "<pic:blipFill><a:blip r:embed=\"" + relId + "\"/><a:stretch><a:fillRect/></a:stretch></pic:blipFill>" +
                "<pic:spPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"" + cx + "\" cy=\"" + cy + "\"/></a:xfrm>" +
                "<a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom></pic:spPr>" +
                "</pic:pic></a:graphicData></a:graphic></wp:inline></w:drawing></w:r></w:p>";
        }

        private static string Esc(string s) => (s ?? "").Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");

        private static void WriteDocx(string path, string mainXml, Dictionary<string, Bitmap> images)
        {
            using (var ms = new MemoryStream())
            {
                using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
                {
                    Add(zip, "[Content_Types].xml",
                        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                        "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
                        "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
                        "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
                        "<Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/>" +
                        (images.Count > 0 ? "<Default Extension=\"png\" ContentType=\"image/png\"/>" : "") +
                        "</Types>");
                    Add(zip, "_rels/.rels",
                        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                        "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                        "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/>" +
                        "</Relationships>");
                    Add(zip, "word/document.xml", mainXml);
                    var rels = new StringBuilder();
                    rels.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
                    rels.Append("<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">");
                    int k = 1;
                    foreach (var kv in images)
                        rels.Append("<Relationship Id=\"" + kv.Key + "\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/image\" Target=\"media/image" + (k++) + ".png\"/>");
                    rels.Append("</Relationships>");
                    Add(zip, "word/_rels/document.xml.rels", rels.ToString());
                    int n = 1;
                    foreach (var kv in images)
                    {
                        var entry = zip.CreateEntry("word/media/image" + (n++) + ".png", CompressionLevel.Optimal);
                        using (var st = entry.Open()) kv.Value.Save(st, System.Drawing.Imaging.ImageFormat.Png);
                    }
                }
                File.WriteAllBytes(path, ms.ToArray());
            }
        }

        private static void Add(ZipArchive zip, string path, string content)
        {
            var entry = zip.CreateEntry(path, CompressionLevel.Optimal);
            using (var sw = new StreamWriter(entry.Open(), new UTF8Encoding(false))) sw.Write(content);
        }
    }
}
// ==============================================================================



