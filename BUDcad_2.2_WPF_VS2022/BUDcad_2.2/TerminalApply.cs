

// v58 (реестр п.120, Т2/Т5): подгрузка метода расчётного терминала из стороннего
// файла (.bmethod) и каталог методов. РЕДАКТИРОВАНИЕ ИЗ BUDcad НЕ ДЕЛАЕТСЯ —
// только утилита BUDcadMethodEditor + новая подгрузка (решение владельца 15.11).
// Симбиоз: при подгрузке файл читается ЦЕЛИКОМ и интегрируется (визуал сразу,
// математика валидируется/компилируется) — далее BUDcad работает независимо;
// в проекте хранится hash метода для сверки версии файла.
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace TechScheme
{
    public static class TerminalApply
    {
        public static string MethodsFolder
        {
            get
            {
                string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "BUDcad_Methods");
                try { if (!Directory.Exists(dir)) Directory.CreateDirectory(dir); }
                catch { /* v58 (п.120, Т5): создание каталога методов — страховка (нет прав/сетевой диск);
                           сбой не блокирует работу терминала — каталог появится при следующей попытке */ }
                return dir;
            }
        }

        public static void OpenMethodsFolder()
        {
            try { Process.Start(new ProcessStartInfo { FileName = MethodsFolder, UseShellExecute = true }); }
            catch (Exception ex)
            {
                MessageBox.Show("Каталог методов не открыт: " + ex.Message, "BUDcad 2.2",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        /// <summary>Подгрузка метода в терминал через диалог файла. Возвращает true при успехе;
        /// notes — заметки для журнала/окна (в т.ч. смена hash при повторной подгрузке).</summary>
        public static bool PickAndLoad(IWin32Window owner, SceneObject t, out List<string> notes)
        {
            notes = new List<string>();
            using (var dlg = new OpenFileDialog
            {
                Title = "Подгрузка метода расчётного терминала (.bmethod)",
                Filter = "Метод расчёта (*.bmethod)|*.bmethod|Все файлы (*.*)|*.*",
                InitialDirectory = TerminalApply.MethodsFolder
            })
            {
                if (dlg.ShowDialog(owner) != DialogResult.OK) return false;
                string oldHash = t.TerminalMethodHash ?? "";
                var m = BMethodLoader.TryLoadFile(dlg.FileName, out string hash, out var errors);
                if (m == null || errors.Count > 0)
                {
                    t.TerminalMethodStatus = "ошибка подгрузки";
                    t.TerminalMethodErrors = errors.Count > 0 ? errors : new List<string> { "манифест не разобран" };
                    string msg = "Файл метода отклонён:\n• " + string.Join("\n• ", t.TerminalMethodErrors.Take(10));
                    MessageBox.Show(owner, msg, "BUDcad 2.2 — метод отклонён", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    notes.AddRange(t.TerminalMethodErrors);
                    return false;
                }
                var comp = BMethodLoader.CompileAll(m, out var compErr);
                if (comp == null)
                {
                    t.TerminalMethodStatus = "ошибка математики";
                    t.TerminalMethodErrors = compErr;
                    MessageBox.Show(owner, "Математика метода не компилируется:\n• " + string.Join("\n• ", compErr.Take(10)),
                        "BUDcad 2.2 — метод отклонён", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    notes.AddRange(compErr);
                    return false;
                }
                ApplyTo(t, m, hash, dlg.FileName);
                if (oldHash.Length > 0 && oldHash != hash)
                    notes.Add("метод изменён: прежний hash " + oldHash.Substring(0, Math.Min(8, oldHash.Length)) +
                              "… → новый " + hash.Substring(0, Math.Min(8, hash.Length)) + "… (подгрузка ручная — подтверждена)");
                notes.Add("метод подгружен: «" + m.Name + "» v" + m.Version + " · портов " + t.TerminalPorts.Count +
                          " (в/из " + t.TerminalPorts.Count(p => p.IsInput) + "/" + t.TerminalPorts.Count(p => !p.IsInput) +
                          ") · параметров " + t.TerminalParams.Count + " · выражений " + comp.Count);
                return true;
            }
        }

        /// <summary>Интеграция манифеста в объект терминала: визуал сразу, порты/параметры/выражения,
        /// hash для сверки версии. BUDcad далее работает независимо от файла.</summary>
        public static void ApplyTo(SceneObject t, BMethodManifest m, string hash, string filePath)
        {
            if (t == null || m == null) return;
            // кроссплатформенно: нормализуем разделители (пути Windows/Linux)
            string fname = string.IsNullOrEmpty(filePath) ? "" : filePath.Replace('\\', '/');
            t.TerminalMethodName = string.IsNullOrEmpty(fname) ? m.Name : Path.GetFileName(fname);
            t.TerminalMethodHash = hash ?? "";
            // v62 (R4): заметка о смене версии метода (новая подгрузка)
            string oldVer62 = t.TerminalMethodVersion ?? "";
            t.TerminalMethodVersion = m.Version ?? "";
            t.TerminalMethodHistory = (m.History ?? new List<BMethodHistoryEntry>()).Select(x => new BMethodHistoryEntry { Version = x?.Version, Date = x?.Date, Note = x?.Note }).ToList();
            // v62 (R2): при смене метода сбрасываем память секантного регулятора расхода
            if (oldVer62 != (t.TerminalMethodVersion ?? "")) TerminalEngine.ClearQCtrl(t.Id);
            t.TerminalMethodStatus = "загружен · " + m.Name + " v" + m.Version;
            if (!string.IsNullOrEmpty(oldVer62) && oldVer62 != (m.Version ?? ""))
                t.TerminalMethodErrors.Add("Метод заменён новой версией: v" + oldVer62 + " → v" + (m.Version ?? "?") + ". Переопределения параметров экземпляра сохранены, отсутствующие в новом методе — удалены.");
            t.TerminalLabel = string.IsNullOrEmpty(m.Visual?.Label) ? m.Name : m.Visual.Label;
            t.TerminalColorHex = string.IsNullOrEmpty(m.Visual?.ColorHex) ? "#1A1C22" : m.Visual.ColorHex;
            t.TerminalShape = string.IsNullOrEmpty(m.Visual?.Shape) ? "box" : m.Visual.Shape;
            t.TerminalPorts = (m.Ports ?? new List<BMethodPort>())
                .Where(p => p != null && (p.Name ?? "").Trim().Length > 0)
                .Select(p => new TerminalPortSpec { Name = p.Name.Trim(), IsInput = (p.Direction ?? "in").Trim().ToLowerInvariant() == "in", Units = p.Units ?? "", Kind = (p.Kind ?? "Q").Trim().ToUpperInvariant() })
                .ToList();
            t.TerminalParams = (m.Params ?? new List<BMethodParam>())
                .Where(p => p != null && (p.Name ?? "").Trim().Length > 0)
                .Select(p => new BMethodParam { Name = p.Name.Trim(), Value = p.Value, Units = p.Units ?? "", Min = p.Min, Max = p.Max })
                .ToList();
            t.TerminalMethodExprs = (m.Exprs ?? new List<BMethodExpr>())
                .Where(x => x != null)
                .Select(x => new BMethodExpr { Output = x.Output ?? "", Expression = x.Expression ?? "", Comment = x.Comment ?? "" })
                .ToList();
            t.TerminalMethodErrors = new List<string>();
            // v60 (п.120, полный Т3): величины портов — стартовые (P/T объекта, Q=0)
            t.TerminalPortValues = t.TerminalPorts.Select(p => new TerminalPortValue { PortName = p.Name, P = Math.Max(0.05, t.Pressure), T = t.Temperature, Q = 0.0 }).ToList();
            t.TerminalReverseAlarm = false;
            t.TerminalReversePorts = new List<string>();
            // v62 (R3): переопределения экземпляра сохраняются; чистим те, которых нет в новом методе
            var newNames62 = new HashSet<string>((t.TerminalParams ?? new List<BMethodParam>()).Where(p => p != null && !string.IsNullOrWhiteSpace(p.Name)).Select(p => p.Name.Trim()), StringComparer.Ordinal);
            t.TerminalParamOverrides = (t.TerminalParamOverrides ?? new List<TerminalParamOverride>())
                .Where(x => x != null && newNames62.Contains(x.Name.Trim())).ToList();
            t.SyncTerminalNozzlesFromPorts(); // v59 (п.120, Т3): порты метода → штюцеры терминала
        }
    }
}



