

// Генератор отчёта (12 разделов): схема, объекты, связи, гидравлика, балансы, графики.
// ============================================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace TechScheme
{
    public static class ReportBuilder
    {
        public static void WriteDocx(string path, Bitmap schemeImage, List<SceneObject> objects, List<SceneConnection> connections,
            HydraulicResult hydraulics = null, Dictionary<int, FlashResult> flashResults = null, ReportOptions options = null)
        {
            if (options == null) options = new ReportOptions();

            var byId = objects.Where(o => o != null).GroupBy(o => o.Id).ToDictionary(k => k.Key, k => k.First()); // R40-3 (A6)
            var doc = new StringBuilder();
            var images = new Dictionary<string, Bitmap>();
            int imageCounter = 0;
            string nextImageRel() { imageCounter++; return "rIdImg" + imageCounter; }

            doc.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            doc.AppendLine("<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"");
            doc.AppendLine("  xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"");
            doc.AppendLine("  xmlns:wp=\"http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing\"");
            doc.AppendLine("  xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\"");
            doc.AppendLine("  xmlns:pic=\"http://schemas.openxmlformats.org/drawingml/2006/picture\">");
            doc.AppendLine("<w:body>");

            string reportTitle = "Отчет по технологической схеме";
            if (!string.IsNullOrWhiteSpace(options.ProjectName)) reportTitle = "Отчет по технологической схеме «" + options.ProjectName + "»";
            doc.Append(Paragraph(reportTitle, "center", true, 36));
            string ver = string.IsNullOrWhiteSpace(options.AppVersion) ? "BUDcad 2.2" : "BUDcad " + options.AppVersion;
            doc.Append(Paragraph(ver, "center", false, 26));
            doc.Append(Paragraph("к.т.н. Будник В.А. • ООО «Хаммель IT» • 2026", "center", false, 20));
            doc.Append(Paragraph("Сформирован: " + DateTime.Now.ToString("dd.MM.yyyy HH:mm"), "center", false, 18));

            int section = 1;

            // 1. Схема
            if (options.Scheme)
            {
                doc.Append(Paragraph(section++ + ". Схема", "left", true, 26));
                string relId = nextImageRel();
                images[relId] = schemeImage;
                doc.Append(ImageBlock(relId, "Схема", schemeImage.Width, schemeImage.Height));
            }

            // 2. Объекты
            if (options.Objects)
            {
                doc.Append(Paragraph(section++ + ". Перечень объектов", "left", true, 26));
                var objRows = new List<string[]> { new[] { "Имя", "Тип", "Размер", "Объём, м³", "Отметка, м", "Высота, м" } };
                foreach (var o in objects)
                    objRows.Add(new[] { o.Name, SceneObject.KindTitle(o.Kind), o.SizeLevel.ToString(), o.Volume.ToString("0.#"), o.Elevation.ToString("0.##"), o.Height.ToString("0.##") });
                doc.Append(Table(objRows));
            }

            // 3. Крайние точки
            if (options.Terminals)
            {
                doc.Append(Paragraph(section++ + ". Перечень крайних точек", "left", true, 26));
                var terminals = objects.Where(o => o.Kind == ObjectKind.TerminalPoint).ToList();
                if (terminals.Count == 0)
                    doc.Append(Paragraph("Крайних точек на схеме нет.", "left", false, 20));
                else
                {
                    var tRows = new List<string[]> { new[] { "Имя", "Давление, бар", "Температура, °C", "Состав" } };
                    foreach (var o in terminals)
                    {
                        string comp = string.Join("; ", o.Composition.Select((v, i) => v > 0 ? ComponentLibrary.NameAt(i) + ": " + v.ToString("0.##") + "%" : null).Where(s => s != null));
                        if (string.IsNullOrEmpty(comp)) comp = "—";
                        tRows.Add(new[] { o.Name, o.Pressure.ToString("0.##"), o.Temperature.ToString("0.#"), comp });
                    }
                    doc.Append(Table(tRows));
                }
            }

            // 4. Связи
            if (options.Connections)
            {
                doc.Append(Paragraph(section++ + ". Перечень связей (труб)", "left", true, 26));
                var cRows = new List<string[]> { new[] { "Имя", "Из", "В", "Ø, мм", "Длина, м", "Арматура", "ОК" } };
                foreach (var c in connections)
                {
                    SceneObject f, t; byId.TryGetValue(c.FromId, out f); byId.TryGetValue(c.ToId, out t);
                    string from = "?";
                    if (f != null)
                    {
                        var nzF = c.FromNozzleId > 0 ? f.FindNozzle(c.FromNozzleId) : f.FindNozzleByName(c.FromPort);
                        from = f.Name + (nzF != null ? " (" + nzF.Name + ")" : "");
                    }
                    string to = "?";
                    if (t != null)
                    {
                        var nzT = c.ToNozzleId > 0 ? t.FindNozzle(c.ToNozzleId) : t.FindNozzleByName(c.ToPort);
                        to = t.Name + (nzT != null ? " (" + nzT.Name + ")" : "");
                    }
                    string fits = c.FittingsCount > 0 ? c.FittingsCount + " шт." : "—";
                    string ok = c.IsCheckValve ? "✓" : "";
                    cRows.Add(new[] { c.Name, from, to, (c.Diameter * 1000).ToString("0.#"), c.Length.ToString("0.##"), fits, ok });
                }
                doc.Append(Table(cRows));
            }

            // 5. Гидравлика
            if (options.Hydraulics && hydraulics != null)
            {
                doc.Append(Paragraph(section++ + ". Гидравлический расчёт", "left", true, 26));
                string errText = hydraulics.Errors.Count > 5 ? string.Join("; ", hydraulics.Errors.Take(5)) + $" … и ещё {hydraulics.Errors.Count - 5}" : string.Join("; ", hydraulics.Errors);
                if (hydraulics.Edges.Count == 0)
                    doc.Append(Paragraph("Расчёт не выполнен или сеть пуста." + (errText.Length > 0 ? " ОШИБКИ: " + errText : ""), "left", false, 20));
                else
                {
                    doc.Append(Paragraph((hydraulics.NodeBalanceOk
                        ? (hydraulics.StateEquilibrium
                            ? $"Расчёт сошёлся за {hydraulics.Iterations} итераций; максимальный дисбаланс {hydraulics.MaxImbalance:0.######} м³/ч (отн. {hydraulics.MaxImbalanceRel:0.##E+00})."
                            : $"Достигнуто динамическое равновесие за {hydraulics.Iterations} итераций: невязка узлов в допуске, дисбаланс поглощён аккумулятором масс (ёмкостью); максимальный дисбаланс {hydraulics.MaxImbalance:0.######} м³/ч (отн. {hydraulics.MaxImbalanceRel:0.##E+00}).")
                        : $"Расчёт не сошёлся за {hydraulics.Iterations} итераций; максимальный дисбаланс {hydraulics.MaxImbalance:0.######} м³/ч (отн. {hydraulics.MaxImbalanceRel:0.##E+00}).")
                    + (errText.Length > 0 ? " ОШИБКИ: " + errText : ""), "left", false, 20));
                    var hRows = new List<string[]> { new[] { "Связь", "Q, м³/ч", "ΔP, бар", "T вх, °C", "T вых, °C", "Режим", "ОК" } };
                    foreach (var e in hydraulics.Edges)
                        hRows.Add(new[] { e.ConnName, Math.Abs(e.Q * 3600.0).ToString("0.###"), e.Dp.ToString("0.###"), double.IsNaN(e.TIn) ? "—" : e.TIn.ToString("0.#"), double.IsNaN(e.TOut) ? "—" : e.TOut.ToString("0.#"), e.Mode, e.IsCheckValve ? "✓" : "" });
                    doc.Append(Table(hRows));
                }
                if (!string.IsNullOrEmpty(hydraulics.PsatConfidenceNote))
                    doc.Append(Paragraph("В8 (достоверность): " + hydraulics.PsatConfidenceNote + ". Вещества без проверенных Psat-констант не допускаются в приёмочные сцены.", "left", false, 20));
            }

            // 6. Давления в узлах
            if (options.Nodes && hydraulics != null)
            {
                doc.Append(Paragraph(section++ + ". Давления в узлах", "left", true, 26));
                var pRows = new List<string[]> { new[] { "Узел", "P, бар", "T, °C", "Дисбаланс, м³/ч" } };
                foreach (var n in hydraulics.Nodes.Where(x => !x.Isolated))
                {
                    string name = n.Key;
                    if (byId.ContainsKey(n.ObjId))
                    {
                        var o = byId[n.ObjId];
                        var nz = o.FindNozzle(n.NozzleId);
                        name = o.Name + (nz != null ? " • " + nz.Name : "");
                    }
                    pRows.Add(new[] { name, n.Pressure.ToString("0.##"), double.IsNaN(n.Temperature) ? "—" : n.Temperature.ToString("0.#"), n.Imbalance.ToString("0.######") });
                }
                doc.Append(Table(pRows));
            }

            // 7. Flash
            if (options.Flash && flashResults != null && flashResults.Count > 0)
            {
                doc.Append(Paragraph(section++ + ". Однократное испарение", "left", true, 26));
                foreach (var kv in flashResults)
                {
                    var o = byId.TryGetValue(kv.Key, out var oo) ? oo : null; var fr = kv.Value;
                    string title = (o != null ? o.Name : "Объект " + kv.Key) + $": P = {fr.PBar:0.###} бар, T = {fr.TC:0.#} °C" + (fr.FeedQ.HasValue ? ", расход " + fr.FeedQ.Value.ToString("0.#") + " м³/ч" : "") + $" [{(fr.Model ?? "Ideal")}]";
                    doc.Append(Paragraph(title, "left", true, 20));
                    doc.Append(Paragraph($"β = {fr.Beta:0.####}; M_пар = {fr.Mvap:0.#} г/моль; M_жидк = {fr.Mliq:0.#} г/моль" + (fr.PhaseNote != "" ? "; " + fr.PhaseNote : ""), "left", false, 20));
                    var fRows = new List<string[]> { new[] { "Компонент", "z, мольн. %", "K", "x (жидк), %", "y (пар), %" } };
                    for (int i = 0; i < fr.Zmole.Length; i++)
                    {
                        if (fr.Zmole[i] <= 0 && fr.X[i] <= 0 && fr.Y[i] <= 0) continue;
                        fRows.Add(new[] { ComponentLibrary.NameAt(i), (fr.Zmole[i] * 100).ToString("0.###"), fr.K[i].ToString("0.####"), (fr.X[i] * 100).ToString("0.###"), (fr.Y[i] * 100).ToString("0.###") });
                    }
                    doc.Append(Table(fRows));
                }
            }

            // 8. Теплообменники
            if (options.HeatExchangers && hydraulics != null && hydraulics.HxResults.Count > 0)
            {
                doc.Append(Paragraph(section++ + ". Теплообменники", "left", true, 26));
                var xRows = new List<string[]> { new[] { "Теплообменник", "KF, Вт/К", "Q", "T гор. вх/вых, °C", "T хол. вх/вых, °C", "G гор., м³/ч", "G хол., м³/ч" } };
                foreach (var kv in hydraulics.HxResults)
                {
                    var hx = kv.Value; string name = byId.ContainsKey(hx.ObjId) ? byId[hx.ObjId].Name : "Объект " + hx.ObjId;
                    string duty = hx.DutyW >= 1000 ? (hx.DutyW / 1000.0).ToString("0.#") + " кВт" : hx.DutyW.ToString("0.#") + " Вт";
                    xRows.Add(new[] { name, (byId.ContainsKey(hx.ObjId) ? byId[hx.ObjId].HxKF : 0).ToString("0.#"), duty, hx.THotIn.ToString("0.#") + " / " + hx.THotOut.ToString("0.#"), hx.TColdIn.ToString("0.#") + " / " + hx.TColdOut.ToString("0.#"), hx.QHot.ToString("0.#"), hx.QCold.ToString("0.#") });
                }
                doc.Append(Table(xRows));
            }

            // 9. Контуры регулирования
            if (options.Controllers)
            {
                var controllers = objects.Where(o => o.Kind == ObjectKind.Controller).ToList();
                if (controllers.Count > 0)
                {
                    doc.Append(Paragraph(section++ + ". Контуры регулирования (ПИД)", "left", true, 26));
                    var ctrlRows = new List<string[]> { new[] { "Регулятор", "Режим", "Kp", "Ti, с", "Td, с", "SP", "MV, %", "IAE", "Труба / Датчик" } };
                    foreach (var c in controllers)
                    {
                        var conn = connections.FirstOrDefault(x => x.Id == c.PidTargetConnId);
                        var sensor = objects.FirstOrDefault(x => x.Id == c.PidSensorObjId);
                        ctrlRows.Add(new[]
                        {
                            c.Name,
                            PidModeTitle(c.PidMode),
                            c.PidKp.ToString("0.####"),
                            c.PidTi.ToString("0.##"),
                            c.PidTd.ToString("0.###"),
                            c.PidSetpoint.ToString("0.###"),
                            (c.PidOutput * 100).ToString("0.0"),
                            c.PidIae.ToString("0.###"),
                            (conn != null ? conn.Name : "—") + " / " + (sensor != null ? sensor.Name : "—")
                        });
                    }
                    doc.Append(Table(ctrlRows));
                    doc.Append(Paragraph("MV — текущее положение клапана (0..100%); IAE — интеграл |SP−PV| по времени.", "left", false, 18));
                }
            }

            // 10. Обратные клапаны
            if (options.CheckValves)
            {
                var cvList = connections.Where(c => c.IsCheckValve).ToList();
                if (cvList.Count > 0)
                {
                    doc.Append(Paragraph(section++ + ". Обратные клапаны", "left", true, 26));
                    var cvRows = new List<string[]> { new[] { "Труба", "Leakage", "R_rev / R_fwd", "Состояние (послед. расчёт)" } };
                    foreach (var c in cvList)
                    {
                        double l = Math.Max(0.001, Math.Min(0.5, c.CheckValveLeakageRatio));
                        double rratio = 1.0 / (l * l);
                        string state = "—";
                        if (hydraulics != null)
                        {
                            var e = hydraulics.FindEdge(c.Id);
                            if (e != null)
                            {
                                bool open = c.CheckValveReversed ? e.Q <= 0 : e.Q >= 0;
                                state = (c.CheckValveReversed ? "B→A" : "A→B") + ": " + (open ? "открыт" : "закрыт (утечка)");
                            }
                        }
                        cvRows.Add(new[] { c.Name, l.ToString("P2"), rratio.ToString("0"), state });
                    }
                    doc.Append(Table(cvRows));
                    doc.Append(Paragraph("Leakage — доля обратного потока; R_rev/R_fwd — во сколько раз сопротивление в обратном направлении больше, чем в прямом.", "left", false, 18));
                }
            }

            // 11. Тепловой баланс (HX + печи)
            if (options.HeatBalance && hydraulics != null)
            {
                bool hasHx = hydraulics.HxResults.Count > 0;
                bool hasFur = hydraulics.FurnaceResults.Count > 0;
                if (hasHx || hasFur)
                {
                    doc.Append(Paragraph(section++ + ". Тепловой баланс", "left", true, 26));
                    if (hasHx)
                    {
                        doc.Append(Paragraph("Теплообменники", "left", true, 22));
                        var hbRows = new List<string[]> { new[] { "HX", "Q, кВт", "T_гop.вх, °C", "T_гop.вых, °C", "T_xoл.вх, °C", "T_xoл.вых, °C", "ΔT_lm, K", "KF, Вт/К" } };
                        foreach (var kv in hydraulics.HxResults)
                        {
                            var hx = kv.Value;
                            double dtLm = CalcDeltaTLm(hx.THotIn, hx.THotOut, hx.TColdIn, hx.TColdOut);
                            hbRows.Add(new[]
                            {
                                (byId.ContainsKey(hx.ObjId) ? byId[hx.ObjId].Name : "Объект " + hx.ObjId),
                                (hx.DutyW / 1000.0).ToString("0.###"),
                                hx.THotIn.ToString("0.#"),
                                hx.THotOut.ToString("0.#"),
                                hx.TColdIn.ToString("0.#"),
                                hx.TColdOut.ToString("0.#"),
                                dtLm.ToString("0.##"),
                                (byId.ContainsKey(hx.ObjId) ? byId[hx.ObjId].HxKF : 0).ToString("0.#")
                            });
                        }
                        doc.Append(Table(hbRows));
                    }
                    if (hasFur)
                    {
                        doc.Append(Paragraph("Печи", "left", true, 22));
                        var furRows = new List<string[]> { new[] { "Печь", "Q топлива, кВт", "T пламени, °C", "T дым. газов, °C", "T пустых труб, °C", "КПД, %", "Воздух, кг/с", "λ", "Потоков" } };
                        foreach (var kv in hydraulics.FurnaceResults)
                        {
                            var fr = kv.Value;
                            string fname = byId.ContainsKey(kv.Key) ? byId[kv.Key].Name : "Объект " + kv.Key;
                            double eff = byId.ContainsKey(kv.Key) && byId[kv.Key].FurnaceConfig != null ? byId[kv.Key].FurnaceConfig.Efficiency * 100 : 0;
                            furRows.Add(new[] { fname, (fr.QTotalW / 1000.0).ToString("0.###"), fr.TFlameAdiabaticC.ToString("0.#"), fr.FlueGasTempC.ToString("0.#"), fr.EmptyTubeTempC.ToString("0.#"), eff.ToString("0.#"), fr.AirMassKgS.ToString("0.###"), fr.AirExcessLambda.ToString("0.##"), (fr.PerFlowOutletTempC?.Length ?? 0).ToString() });
                        }
                        doc.Append(Table(furRows));
                    }
                }
            }

            // 12. Динамика (графики)
            if (options.Charts)
            {
                var sensorsWithHistory = objects.Where(o => o.Kind == ObjectKind.Sensor && o.SensorHistory != null && o.SensorHistory.Count > 1).ToList();
                if (sensorsWithHistory.Count > 0)
                {
                    doc.Append(Paragraph(section++ + ". Динамика (графики датчиков)", "left", true, 26));
                    foreach (var s in sensorsWithHistory)
                    {
                        doc.Append(Paragraph(s.Name + " — " + SensorTitle(s.SensorType), "left", true, 20));
                        var series = new List<ChartSeries>
                        {
                            new ChartSeries { Label = s.Name, Values = s.SensorHistory.ToArray(), Color = SensorColor(s.SensorType) }
                        };
                        var bmp = ChartBuilder.RenderTimeSeries(series, s.Name + ": " + SensorTitle(s.SensorType), "тик", UnitOf(s.SensorType));
                        string relId = nextImageRel();
                        images[relId] = bmp;
                        doc.Append(ImageBlock(relId, s.Name, bmp.Width, bmp.Height));
                    }

                    // Сводный график по всем датчикам одного типа
                    var groups = sensorsWithHistory.GroupBy(s => s.SensorType);
                    foreach (var g in groups)
                    {
                        if (g.Count() < 2) continue;
                        var series = g.Select(s => new ChartSeries { Label = s.Name, Values = s.SensorHistory.ToArray(), Color = SensorColor(s.SensorType) }).ToList();
                        var bmp = ChartBuilder.RenderTimeSeries(series, "Сводный график: " + SensorTitle(g.Key), "тик", UnitOf(g.Key));
                        string relId = nextImageRel();
                        images[relId] = bmp;
                        doc.Append(ImageBlock(relId, "Сводный " + SensorTitle(g.Key), bmp.Width, bmp.Height));
                    }
                }
            }

            doc.Append(Paragraph("BUDcad 2.2 — автор к.т.н. Будник В.А., ООО «Хаммель IT», 2026", "left", false, 18));
            doc.Append(Paragraph(" ", "center", false, 18));
            string footer = "Сформирован: " + DateTime.Now.ToString("dd.MM.yyyy HH:mm") + " • " + ver +
                (string.IsNullOrWhiteSpace(options.ProjectName) ? "" : " • Проект «" + options.ProjectName + "»");
            doc.Append(Paragraph(footer, "center", false, 18));
            doc.AppendLine("<w:sectPr><w:pgSz w:w=\"11906\" w:h=\"16838\"/><w:pgMar w:top=\"1134\" w:right=\"850\" w:bottom=\"1134\" w:left=\"1134\"/></w:sectPr>");
            doc.AppendLine("</w:body></w:document>");

            // === Запись docx ===================================================================
            using (var fs = new FileStream(path, FileMode.Create))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                AddEntry(zip, "[Content_Types].xml",
                    "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                    "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
                    "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
                    "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
                    "<Default Extension=\"png\" ContentType=\"image/png\"/>" +
                    "<Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/>" +
                    "</Types>");

                AddEntry(zip, "_rels/.rels",
                    "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                    "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                    "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/>" +
                    "</Relationships>");

                var relsBuilder = new StringBuilder();
                relsBuilder.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
                relsBuilder.Append("<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">");
                int idx = 1;
                foreach (var kv in images)
                {
                    relsBuilder.Append($"<Relationship Id=\"{kv.Key}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/image\" Target=\"media/image{idx}.png\"/>");
                    idx++;
                }
                relsBuilder.Append("</Relationships>");
                AddEntry(zip, "word/_rels/document.xml.rels", relsBuilder.ToString());
                AddEntry(zip, "word/document.xml", doc.ToString());

                idx = 1;
                foreach (var kv in images)
                {
                    var entry = zip.CreateEntry($"word/media/image{idx}.png");
                    using (var es = entry.Open()) kv.Value.Save(es, ImageFormat.Png);
                    idx++;
                }
            }
        }

        // =====================================================================
        //  Helpers
        // =====================================================================
        private static string PidModeTitle(ControllerMode m)
        {
            switch (m)
            {
                case ControllerMode.Flow: return "Расход";
                case ControllerMode.Pressure: return "Давление";
                case ControllerMode.Temperature: return "Температура";
                case ControllerMode.Level: return "Уровень";
                case ControllerMode.Custom: return "Пользовательский";
                default: return m.ToString();
            }
        }

        private static string SensorTitle(SensorType t)
        {
            switch (t)
            {
                case SensorType.Temperature: return "Температура";
                case SensorType.Pressure: return "Давление";
                case SensorType.Flow: return "Расход";
                case SensorType.Density: return "Плотность";
                case SensorType.HeatCapacity: return "Теплоемкость";
                case SensorType.PhaseFraction: return "Доля отгона";
                default: return t.ToString();
            }
        }

        private static string UnitOf(SensorType t)
        {
            switch (t)
            {
                case SensorType.Temperature: return "°C";
                case SensorType.Pressure: return "бар";
                case SensorType.Flow: return "м³/ч";
                case SensorType.Density: return "кг/м³";
                case SensorType.HeatCapacity: return "кДж/(кг·К)";
                case SensorType.PhaseFraction: return "β";
                default: return "";
            }
        }

        private static Color SensorColor(SensorType t)
        {
            switch (t)
            {
                case SensorType.Temperature: return Color.FromArgb(200, 80, 60);
                case SensorType.Pressure: return Color.FromArgb(60, 110, 200);
                case SensorType.Flow: return Color.FromArgb(60, 170, 90);
                case SensorType.Density: return Color.FromArgb(150, 100, 180);
                case SensorType.HeatCapacity: return Color.FromArgb(200, 140, 30);
                case SensorType.PhaseFraction: return Color.FromArgb(0, 160, 160);
                default: return Color.SteelBlue;
            }
        }

        private static double CalcDeltaTLm(double tHotIn, double tHotOut, double tColdIn, double tColdOut)
        {
            double d1 = tHotIn - tColdOut;
            double d2 = tHotOut - tColdIn;
            if (d1 <= 0 || d2 <= 0) return 0;
            if (Math.Abs(d1 - d2) < 1e-6) return (d1 + d2) / 2.0;
            return (d1 - d2) / Math.Log(d1 / d2);
        }

        private static void AddEntry(ZipArchive zip, string name, string content)
        {
            var entry = zip.CreateEntry(name);
            using (var s = entry.Open()) { var bytes = Encoding.UTF8.GetBytes(content); s.Write(bytes, 0, bytes.Length); }
        }

        private static int _imageDocPrId = 0;

        private static string ImageBlock(string relId, string name, int w, int h)
        {
            int emuW = w * 9525; int emuH = h * 9525;
            double scale = Math.Min(1.0, 5760000.0 / emuW);
            int imgW = (int)(emuW * scale), imgH = (int)(emuH * scale);
            var sb = new StringBuilder();
            sb.Append("<w:p><w:pPr><w:jc w:val=\"center\"/></w:pPr><w:r><w:drawing>");
            sb.Append("<wp:inline distT=\"0\" distB=\"0\" distL=\"0\" distR=\"0\">");
            sb.Append("<wp:extent cx=\"" + imgW + "\" cy=\"" + imgH + "\"/>");
            sb.Append("<wp:docPr id=\"" + (++_imageDocPrId) + "\" name=\"" + Esc(name) + "\"/>");
            sb.Append("<a:graphic><a:graphicData uri=\"http://schemas.openxmlformats.org/drawingml/2006/picture\">");
            sb.Append("<pic:pic>");
            sb.Append("<pic:nvPicPr><pic:cNvPr id=\"0\" name=\"image.png\"/><pic:cNvPicPr/></pic:nvPicPr>");
            sb.Append("<pic:blipFill><a:blip r:embed=\"" + relId + "\"/><a:stretch><a:fillRect/></a:stretch></pic:blipFill>");
            sb.Append("<pic:spPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"" + imgW + "\" cy=\"" + imgH + "\"/></a:xfrm><a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom></pic:spPr>");
            sb.Append("</pic:pic>");
            sb.Append("</a:graphicData></a:graphic></wp:inline></w:drawing></w:r></w:p>");
            return sb.ToString();
        }

        private static string Paragraph(string text, string align, bool bold, int halfPoints)
        {
            var sb = new StringBuilder();
            sb.Append("<w:p><w:pPr><w:spacing w:after=\"120\"/><w:jc w:val=\"").Append(align).Append("\"/></w:pPr><w:r>");
            sb.Append("<w:rPr><w:rFonts w:ascii=\"Segoe UI\" w:hAnsi=\"Segoe UI\"/>");
            if (bold) sb.Append("<w:b/>");
            sb.Append("<w:sz w:val=\"").Append(halfPoints).Append("\"/></w:rPr>");
            sb.Append("<w:t xml:space=\"preserve\">").Append(Esc(text)).Append("</w:t></w:r></w:p>");
            return sb.ToString();
        }

        private static string Table(List<string[]> rows)
        {
            var sb = new StringBuilder();
            sb.Append("<w:tbl><w:tblPr><w:tblW w:w=\"0\" w:type=\"auto\"/><w:tblBorders>");
            foreach (string side in new[] { "top", "left", "bottom", "right", "insideH", "insideV" })
                sb.Append("<w:").Append(side).Append(" w:val=\"single\" w:sz=\"4\" w:space=\"0\" w:color=\"A9B4C0\"/>");
            sb.Append("</w:tblBorders></w:tblPr>");

            if (rows.Count > 0)
            {
                int cols = rows[0].Length; sb.Append("<w:tblGrid>");
                for (int col = 0; col < cols; col++) sb.Append("<w:gridCol/>");
                sb.Append("</w:tblGrid>");
            }

            for (int i = 0; i < rows.Count; i++)
            {
                bool header = (i == 0); sb.Append("<w:tr>");
                foreach (var cell in rows[i])
                {
                    sb.Append("<w:tc><w:tcPr>");
                    if (header) sb.Append("<w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\"1E2632\"/>");
                    sb.Append("<w:tcMar><w:top w:w=\"60\" w:type=\"dxa\"/><w:left w:w=\"100\" w:type=\"dxa\"/>");
                    sb.Append("<w:bottom w:w=\"60\" w:type=\"dxa\"/><w:right w:w=\"100\" w:type=\"dxa\"/></w:tcMar>");
                    sb.Append("</w:tcPr><w:p><w:r><w:rPr>");
                    sb.Append("<w:rFonts w:ascii=\"Segoe UI\" w:hAnsi=\"Segoe UI\"/>");
                    if (header) sb.Append("<w:b/><w:color w:val=\"FFFFFF\"/>");
                    sb.Append("<w:sz w:val=\"18\"/></w:rPr>");
                    sb.Append("<w:t xml:space=\"preserve\">").Append(Esc(cell)).Append("</w:t></w:r></w:p></w:tc>");
                }
                sb.Append("</w:tr>");
            }
            sb.Append("</w:tbl><w:p/>");
            return sb.ToString();
        }

        static string Esc(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var b = new StringBuilder(s.Length);
            foreach (char ch in s) { if (ch >= 0x20 || ch == '\t' || ch == '\n' || ch == '\r') b.Append(ch); }
            return b.ToString().Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
        }
    }
}
// ==============================================================================

// ==============================================================================

// ==============================================================================



