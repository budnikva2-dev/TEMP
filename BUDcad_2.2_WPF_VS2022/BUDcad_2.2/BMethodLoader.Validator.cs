

// v58 (реестр п.120, Т2): формат метода расчётного терминала (.bmethod) — ЕДИНЫЙ
// НОСИТЕЛЬ ВСЕГО (решение владельца 15.11): манифест + визуал + математика +
// требования к входам/выходам + параметры. Редактирование из BUDcad НЕ делается —
// только внешняя утилита BUDcadMethodEditor + новая подгрузка.
// Файл читается при подгрузке/открытии проекта; математика валидируется и
// компилируется (дерево, без reflection в тике — подготовка к Т3).
// ЭТА МОДЕЛЬ ОБЩАЯ: включается и в BUDcad 2.2, и в утилиту (единый источник).
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;

// =============================================================================
// BUDcad 2.2 — BMethodLoader.Validator.cs
// Валидация манифеста (Validate/CheckFuncs/IsColorHex + каталоги допустимых значений).
// ==============================================================================
using TechScheme;

namespace TechScheme
{
    /// <summary>v82 (ревью Р.19): partial-файл сплита BMethodLoader.</summary>
    public static partial class BMethodLoader
    {
        public static readonly string[] ValidShapes = { "box", "round" };

        public static readonly string[] ValidDirections = { "in", "out" };

        public static readonly string[] ValidKinds = { "Q", "T", "P" };

        public static readonly string[] ValidFuncNames = { "exp", "ln", "sqrt", "pow", "min", "max", "abs", "sin", "cos", "tan" };

        public static void Validate(BMethodManifest m, List<string> errors)
        {
            if (m == null) { errors.Add("манифест не задан"); return; }
            if (m.Format != 1) errors.Add("format: поддерживается только 1 (факт " + m.Format + ")");
            if (string.IsNullOrWhiteSpace(m.Name)) errors.Add("name: обязательно (непустое имя метода)");
            else if (m.Name.Trim().Length > 100) errors.Add("name: длиннее 100 символов");
            if (string.IsNullOrWhiteSpace(m.Version)) errors.Add("version: обязателен (например «1.0»)");
            if (m.Visual != null)
            {
                if (!string.IsNullOrEmpty(m.Visual.Shape) && !ValidShapes.Contains(m.Visual.Shape.Trim().ToLowerInvariant()))
                    errors.Add("visual.shape: допустимо box или round (факт «" + m.Visual.Shape + "»)");
                if (!string.IsNullOrEmpty(m.Visual.ColorHex) && !IsColorHex(m.Visual.ColorHex))
                    errors.Add("visual.colorHex: ожидается #RGB или #RRGGBB (факт «" + m.Visual.ColorHex + "»)");
                if (!string.IsNullOrEmpty(m.Visual.Label) && m.Visual.Label.Length > 60)
                    errors.Add("visual.label: длиннее 60 символов");
            }
            var portNames = new HashSet<string>();
            int nIn = 0, nOut = 0;
            if (m.Ports == null || m.Ports.Count == 0) errors.Add("ports: нужен хотя бы один порт (вход или выход)");
            else
            {
                foreach (var p in m.Ports)
                {
                    if (p == null) { errors.Add("ports: пустая запись порта"); continue; }
                    string nm = (p.Name ?? "").Trim();
                    if (nm.Length == 0) errors.Add("ports: у порта пустое имя");
                    else if (!portNames.Add(nm)) errors.Add("ports: дубликат имени «" + nm + "»");
                    string dir = (p.Direction ?? "").Trim().ToLowerInvariant();
                    if (!ValidDirections.Contains(dir)) errors.Add("ports: у «" + nm + "» неверное direction (in/out, факт «" + p.Direction + "»)");
                    else if (dir == "in") nIn++;
                    else nOut++;
                    string kind = (p.Kind ?? "").Trim().ToUpperInvariant();
                    if (!ValidKinds.Contains(kind)) errors.Add("ports: у «" + nm + "» неверное kind (Q/T/P, факт «" + p.Kind + "»)");
                    if (string.IsNullOrWhiteSpace(p.Units)) errors.Add("ports: у «" + nm + "» не заданы единицы");
                }
            }
            var paramNames = new HashSet<string>();
            if (m.Params != null)
                foreach (var p in m.Params)
                {
                    if (p == null) { errors.Add("params: пустая запись параметра"); continue; }
                    string nm = (p.Name ?? "").Trim();
                    if (nm.Length == 0) errors.Add("params: у параметра пустое имя");
                    else if (!paramNames.Add(nm)) errors.Add("params: дубликат имени «" + nm + "»");
                    else if (portNames.Contains(nm)) errors.Add("params: имя «" + nm + "» совпадает с портом");
                    if (p.Min.HasValue && p.Max.HasValue && p.Min.Value > p.Max.Value)
                        errors.Add("params: у «" + nm + "» min > max");
                }
            // v61: канон величин для проверки выражений = BuildVariables (параметры + алиасы
            // портов + Q_/P_/T_ портов + X1..X40 + Y1..Y40) — 1:1 с CompileAll/TerminalEngine
            var vars = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var nm in BuildVariables(m)) if (!vars.ContainsKey(nm)) vars[nm] = vars.Count;
            var computed = new HashSet<string>(StringComparer.Ordinal);
            if (m.Exprs != null)
                foreach (var ex in m.Exprs)
                {
                    if (ex == null) { errors.Add("exprs: пустая запись выражения"); continue; }
                    string outp = (ex.Output ?? "").Trim();
                    if (outp.Length == 0) { errors.Add("exprs: у выражения пустой Output"); continue; }
                    if (computed.Contains(outp)) errors.Add("exprs: дубликат Output «" + outp + "»");
                    bool isOutPort = false;
                    if (m.Ports != null)
                        foreach (var p in m.Ports)
                            if (p != null && (p.Name ?? "").Trim() == outp && (p.Direction ?? "").Trim().ToLowerInvariant() == "out") isOutPort = true;
                    if (!isOutPort && portNames.Contains(outp))
                        errors.Add("exprs: «" + outp + "» — входной порт, ему нельзя назначать выражение");
                    // v60 (полный Т3): входные величины портов (Q_/P_/T_ входов) и параметры — только чтение
                    if (paramNames.Contains(outp))
                        errors.Add("exprs: «" + outp + "» — параметр, ему нельзя назначать выражение");
                    if (InputVariableNames(m).Contains(outp))
                        errors.Add("exprs: «" + outp + "» — входная величина порта, только чтение");
                    if (string.IsNullOrWhiteSpace(ex.Expression)) { computed.Add(outp); errors.Add("exprs: у «" + outp + "» пустое выражение"); continue; }
                    // v91 (ревью 17:3x, Н.10): вызов CheckFuncs УДАЛЕН — неизвестные функции ловит
                    // BMethodExprCompiler.Parse (та же диагностика: перечень функций + арность);
                    // дубль строк «неизвестная функция» за один проход Э7 — шум диагностики.
                    // ссылка на СВОЙ Output внутри выражения — самоприсваивание (цикл по построению) — отклоняется
                    // v61: самоприсваивание запрещено — Output исключается из проверки собственного выражения
                    var compileVars = new Dictionary<string, int>(vars, StringComparer.Ordinal);
                    compileVars.Remove(outp);
                    foreach (var c in computed) if (!compileVars.ContainsKey(c)) compileVars[c] = compileVars.Count;
                    BMethodExprCompiler.Parse(ex.Expression, compileVars, "exprs[" + outp + "]", errors);
                    computed.Add(outp);
                }
            // v62 (R4): history — опциональный changelog; при наличии — версия записи обязательна
            if (m.History != null)
                for (int i = 0; i < m.History.Count; i++)
                {
                    var h = m.History[i];
                    if (h == null || string.IsNullOrWhiteSpace(h.Version))
                        errors.Add("history[" + i + "]: пустая версия записи");
                }
            if (m.Ports != null)
                foreach (var p in m.Ports)
                {
                    if (p == null) continue;
                    string nm = (p.Name ?? "").Trim();
                    bool isOut = (p.Direction ?? "").Trim().ToLowerInvariant() == "out" && nm.Length > 0;
                    // v60: out-порт считается обслуженным, если вычислена ЛЮБАЯ его величина
                    // (алиас = расход, Q_/P_/T_). v83 (ревью-2 Н.4): anyY61 — ОСОЗНАННАЯ семантика
                    // Y-методов (составное преобразование X→Y): расход/величины портов проходят
                    // сквозь терминал автоматически. Убрать anyY61 нельзя — это контракт v60,
                    // подтверждён 3 эталонами Terminal_*. Ревью-2 строгий вариант — отклонён.
                    bool anyY61 = (m.Exprs ?? new List<BMethodExpr>()).Any(x => x != null &&
                        (x.Output ?? "").Trim().Length > 1 && (x.Output ?? "").Trim()[0] == 'Y' &&
                        int.TryParse((x.Output ?? "").Trim().Substring(1), out int yi61) && yi61 >= 1 && yi61 <= 40);
                    if (isOut && !anyY61 && !computed.Contains(nm) && !computed.Contains("Q_" + nm) &&
                        !computed.Contains("P_" + nm) && !computed.Contains("T_" + nm))
                        errors.Add("exprs: выходной порт «" + nm + "» не вычислен ни одним выражением");
                }
            // v90 (КП2.1-Э7, решение коллегии): проверка портов — НЕЗАВИСИМО от накопленных
            // ошибок (полная диагностика: раньше при любой ошибке exprs/ports портовые
            // проверки молчали, и метод с двумя дефектами требовал двух проходов правки).
            // v91 (ревью 17:3x, Н.4): детальные проверки входного/выходного порта — только когда
            // список портов НЕПУСТ; иначе «нужен хотя бы один порт» уже сказано и три сообщения
            // об одной причине — шум диагностики за один проход Э7.
            if (m.Ports != null && m.Ports.Count > 0)
            {
                if (nIn == 0) errors.Add("ports: нужен хотя бы один входной порт");
                if (nOut == 0) errors.Add("ports: нужен хотя бы один выходной порт");
            }
        }
        // v91 (ревью, Н.10): метод CheckFuncs удалён — диагностика неизвестных функций в парсере (BMethodModel/BMethodExprCompiler).

        private static bool IsColorHex(string s)
        {
            string t = s.Trim();
            if (t.Length != 4 && t.Length != 7) return false;
            if (t[0] != '#') return false;
            for (int i = 1; i < t.Length; i++) if (!Uri.IsHexDigit(t[i])) return false;
            return true;
        }
    }
}



