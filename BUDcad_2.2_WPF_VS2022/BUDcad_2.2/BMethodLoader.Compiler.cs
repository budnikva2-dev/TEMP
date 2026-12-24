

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
// BUDcad 2.2 — BMethodLoader.Compiler.cs
// Компиляция выражений (CompileAll/BuildVariables/InputVariableNames).
// ==============================================================================
using TechScheme;

namespace TechScheme
{
    /// <summary>v82 (ревью Р.19): partial-файл сплита BMethodLoader.</summary>
    public static partial class BMethodLoader
    {
        public static List<CompiledBMethodExpr> CompileAll(BMethodManifest m, out List<string> errors)
        {
            errors = new List<string>();
            if (m == null) { errors.Add("манифест не задан"); return null; }
            // v60: канонический список величин (контракт с TerminalEngine) — параметры + величины
            // портов + промежуточные (Output'ы по порядку выражений). Индексы фиксируются в VarNames.
            var names = BuildVariables(m);
            var idx = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < names.Count; i++) idx[names[i]] = i;
            var compiled = new List<CompiledBMethodExpr>();
            if (m.Exprs != null)
                foreach (var ex in m.Exprs)
                {
                    if (ex == null || string.IsNullOrWhiteSpace(ex.Output)) continue;
                    var sub = new List<string>();
                    // v83 (ревью-2 Н.12): присваивание входному порту/X-каналу — ошибка компиляции
                    // (раньше ловил только Validate — API-ловушка CompileAll без валидации)
                    if (InputVariableNames(m).Contains(ex.Output.Trim()))
                        errors.Add("exprs[" + ex.Output.Trim() + "]: присваивание входному порту/X-каналу запрещено");
                    // v91 (ревью 17:3x, Н.5): присваивание ПАРАМЕТРУ — тоже ошибка компиляции
                    // (раньше ловил только Validate — API-ловушка CompileAll без валидации,
                    // закрытая v83/Н.12 наполовину, закрыта ПОЛНОСТЬЮ).
                    if (m.Params != null)
                    {
                        var params91 = new HashSet<string>(StringComparer.Ordinal);
                        foreach (var pm in m.Params)
                            if (pm != null && !string.IsNullOrWhiteSpace(pm.Name)) params91.Add(pm.Name.Trim());
                        if (params91.Contains(ex.Output.Trim()))
                            errors.Add("exprs[" + ex.Output.Trim() + "]: присваивание параметру запрещено (параметры — только чтение)");
                    }
                    // v61: самоприсваивание запрещено — Output исключается из собственного выражения
                    var idxNoSelf = new Dictionary<string, int>(idx, StringComparer.Ordinal);
                    idxNoSelf.Remove(ex.Output.Trim());
                    var node = BMethodExprCompiler.Parse(ex.Expression, idxNoSelf, "exprs[" + ex.Output + "]", sub);
                    if (sub.Count == 0)
                    {
                        var vals = new double[Math.Max(1, idx.Count)]; for (int i = 0; i < vals.Length; i++) vals[i] = 1.0;
                        double probe = node.Eval(vals);
                        if (double.IsNaN(probe) || double.IsInfinity(probe))
                            errors.Add("exprs[" + ex.Output + "]: демо-вычисление дало не число — проверьте формулу");
                        else compiled.Add(new CompiledBMethodExpr(ex.Output.Trim(), node, names));
                    }
                    else errors.AddRange(sub);
                    if (!idx.ContainsKey(ex.Output.Trim())) { idx[ex.Output.Trim()] = names.Count; names.Add(ex.Output.Trim()); }
                }
            return errors.Count == 0 ? compiled : null;
        }

        /// <summary>v60 (п.120, полный Т3): канонический список величин метода — параметры + величины
        /// портов (Q_/P_/T_ по каждому порту в порядке манифеста). Единый контракт CompileAll и
        /// TerminalEngine (индексы массива согласованы через VarNames у CompiledBMethodExpr).</summary>

        public static List<string> BuildVariables(BMethodManifest m)
        {
            var names = new List<string>();
            if (m == null) return names;
            if (m.Params != null)
                foreach (var p in m.Params)
                    if (p != null && (p.Name ?? "").Trim().Length > 0) names.Add(p.Name.Trim());
            if (m.Ports != null)
                foreach (var p in m.Ports)
                {
                    if (p == null || (p.Name ?? "").Trim().Length == 0) continue;
                    string n = p.Name.Trim();
                    // v60: алиас «имя порта» = расход порта Q_<имя> (простая форма уравнений v58);
                    // оба слота заполняются одним значением в TerminalEngine
                    names.Add(n); names.Add("Q_" + n); names.Add("P_" + n); names.Add("T_" + n);
                }
            // v61 (реестр п.120, расширение R1 — утверждено владельцем 01:4x): составные величины —
            // преобразование Xn → Yn (пиролиз, полимеризация): X — входной состав (read-only),
            // Y — выходной состав (назначаемые; дефолт Yi = Xi; сумма нормируется).
            for (int i = 1; i <= 40; i++) names.Add("X" + i);
            for (int i = 1; i <= 40; i++) names.Add("Y" + i);
            return names;
        }

        /// <summary>Канонические имена входных величин порта (назначать их выражениями НЕЛЬЗЯ).</summary>

        public static HashSet<string> InputVariableNames(BMethodManifest m)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            // v91 (ревью 17:3x, Н.3): X1..X40 добавляются ДО раннего выхода — при m.Ports == null
            // (JSON «ports»: null) они раньше НЕ попадали в множество, и CompileAll/Validator
            // пропускали присваивание X-каналу (BuildVariables их добавляет всегда — рассинхрон).
            for (int i = 1; i <= 40; i++) set.Add("X" + i);
            if (m == null || m.Ports == null) return set;
            foreach (var p in m.Ports)
            {
                if (p == null || (p.Name ?? "").Trim().Length == 0) continue;
                if ((p.Direction ?? "in").Trim().ToLowerInvariant() != "out")
                {
                    string n = p.Name.Trim();
                    set.Add(n); set.Add("Q_" + n); set.Add("P_" + n); set.Add("T_" + n);
                }
            }
            // v61: X1..X40 — входной состав, только чтение (Y — назначаемые); v91: добавлены выше
            return set;
        }
    }
}



