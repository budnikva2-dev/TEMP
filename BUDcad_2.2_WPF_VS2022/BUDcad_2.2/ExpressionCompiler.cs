

// Компилятор выражений для датчиков/каналов: разбор формулы в делегат (без reflection в цикле).
// ============================================================================
using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;

namespace TechScheme
{
    /// <summary>
    /// Компиляция и быстрое вычисление арифметических формул реакций.
    ///
    /// Заменяет DataTable.Compute в ReactionEngine (интерпретация строки на каждый тик —
    /// медленно; DataTable к тому же принимает произвольные выражения — потенциальная
    /// неожиданность при ошибке пользователя).
    ///
    /// Поддержка: числа, F (расход, м³/ч), P (бар), T (°C), C1..C40 (мольные доли),
    /// операторы + - * / ^ (СТЕПЕНЬ — в старом коде "^" ошибочно заменялся на "*"),
    /// скобки, функции: exp, ln, sqrt, pow(x,y), min, max, abs, sin, cos, tan.
    ///
    /// Если выражение не парсится, но выглядит как старая формула — вызывающий код
    /// может включить fallback на DataTable.Compute (совместимость со старыми проектами):
    /// см. EvaluateCompat.
    ///
    /// Компиляция кешируется по строке (Dictionary). Вычисление — прямое по дереву,
    /// микросекунды. Потокобезопасно: деревья неизменяемы, словарь под lock.
    /// </summary>
    public static class ExpressionCompiler
    {
        private abstract class Node { public abstract double Eval(double F, double P, double T, double[] C); }

        private sealed class Const : Node
        {
            public double V;
            public override double Eval(double F, double P, double T, double[] C) => V;
        }

        private sealed class Var : Node
        {
            public int Index; 
            public override double Eval(double F, double P, double T, double[] C)
            {
                switch (Index)
                {
                    case -1: return F;
                    case -2: return P;
                    case -3: return T;
                    default: return (C != null && Index < C.Length) ? C[Index] : 0.0;
                }
            }
        }

        private sealed class Unary : Node
        {
            public Node Arg; public char Op; 
            public override double Eval(double F, double P, double T, double[] C)
                => Op == 'n' ? -Arg.Eval(F, P, T, C) : Arg.Eval(F, P, T, C);
        }

        private sealed class Binary : Node
        {
            public Node A, B; public char Op; 
            public override double Eval(double F, double P, double T, double[] C)
            {
                double a = A.Eval(F, P, T, C), b = B.Eval(F, P, T, C);
                switch (Op)
                {
                    case '+': return a + b;
                    case '-': return a - b;
                    case '*': return a * b;
                    case '/': return Math.Abs(b) < 1e-300 ? 0 : a / b;
                    case '^': return Math.Pow(a, b);
                }
                return 0;
            }
        }

        private sealed class Func : Node
        {
            public string Name; public Node[] Args;
            public override double Eval(double F, double P, double T, double[] C)
            {
                switch (Name)
                {
                    case "exp": return Math.Exp(Args[0].Eval(F, P, T, C));
                    case "ln": return Math.Log(Math.Max(1e-300, Args[0].Eval(F, P, T, C)));
                    case "sqrt": return Math.Sqrt(Math.Max(0, Args[0].Eval(F, P, T, C)));
                    case "abs": return Math.Abs(Args[0].Eval(F, P, T, C));
                    case "min": return Math.Min(Args[0].Eval(F, P, T, C), Args[1].Eval(F, P, T, C));
                    case "max": return Math.Max(Args[0].Eval(F, P, T, C), Args[1].Eval(F, P, T, C));
                    case "sin": return Math.Sin(Args[0].Eval(F, P, T, C));
                    case "cos": return Math.Cos(Args[0].Eval(F, P, T, C));
                    case "tan": return Math.Tan(Args[0].Eval(F, P, T, C));
                    case "pow": return Math.Pow(Args[0].Eval(F, P, T, C), Args[1].Eval(F, P, T, C));
                }
                return 0;
            }
        }

        // ---------- Токенайзер и парсер (рекурсивный спуск) ----------
        private sealed class Parser
        {
            private readonly string _s;
            private int _i;
            public Parser(string s) { _s = s ?? ""; }

            public Node Parse()
            {
                var n = ParseExpr();
                SkipWs();
                if (_i < _s.Length) throw new FormatException("Лишний символ: " + _s[_i]);
                return n;
            }

            private void SkipWs() { while (_i < _s.Length && char.IsWhiteSpace(_s[_i])) _i++; }

            private Node ParseExpr()
            {
                Node left = ParseTerm();
                while (true)
                {
                    SkipWs();
                    if (_i >= _s.Length) return left;
                    char c = _s[_i];
                    if (c == '+' || c == '-')
                    {
                        _i++;
                        left = new Binary { A = left, Op = c, B = ParseTerm() };
                    }
                    else return left;
                }
            }

            private Node ParseTerm()
            {
                Node left = ParsePower();
                while (true)
                {
                    SkipWs();
                    if (_i >= _s.Length) return left;
                    char c = _s[_i];
                    if (c == '*' || c == '/')
                    {
                        _i++;
                        left = new Binary { A = left, Op = c, B = ParsePower() };
                    }
                    else return left;
                }
            }

            private Node ParsePower()
            {
                Node baseN = ParseUnary();
                SkipWs();
                if (_i < _s.Length && _s[_i] == '^')
                {
                    _i++;
                    return new Binary { A = baseN, Op = '^', B = ParsePower() }; 
                }
                return baseN;
            }

            private Node ParseUnary()
            {
                SkipWs();
                if (_i < _s.Length && _s[_i] == '-')
                {
                    _i++;
                    return new Unary { Op = 'n', Arg = ParseUnary() };
                }
                if (_i < _s.Length && _s[_i] == '+') { _i++; return ParseUnary(); }
                return ParseAtom();
            }

            private Node ParseAtom()
            {
                SkipWs();
                if (_i >= _s.Length) throw new FormatException("Неожиданный конец выражения");
                char c = _s[_i];

                if (c == '(')
                {
                    _i++;
                    var n = ParseExpr();
                    SkipWs();
                    if (_i >= _s.Length || _s[_i] != ')') throw new FormatException("Не закрыта скобка");
                    _i++;
                    return n;
                }

                // Число
                if (char.IsDigit(c) || (c == '.' && _i + 1 < _s.Length && char.IsDigit(_s[_i + 1])))
                {
                    int start = _i;
                    while (_i < _s.Length && (char.IsDigit(_s[_i]) || _s[_i] == '.' || _s[_i] == 'e' || _s[_i] == 'E'
                        || ((_s[_i] == '+' || _s[_i] == '-') && _i > start && (_s[_i - 1] == 'e' || _s[_i - 1] == 'E'))))
                        _i++;
                    string num = _s.Substring(start, _i - start);
                    double v;
                    if (!double.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out v))
                        throw new FormatException("Некорректное число: " + num);
                    return new Const { V = v };
                }

                // Идентификатор: переменная или функция
                if (char.IsLetter(c))
                {
                    int start = _i;
                    while (_i < _s.Length && (char.IsLetterOrDigit(_s[_i]) || _s[_i] == '_')) _i++;
                    string id = _s.Substring(start, _i - start);
                    SkipWs();

                    // Функция?
                    if (_i < _s.Length && _s[_i] == '(')
                    {
                        string fn = id.ToLowerInvariant();
                        string[] known = { "exp", "ln", "sqrt", "abs", "min", "max", "sin", "cos", "tan", "pow" };
                        bool ok = false;
                        foreach (var k in known) if (k == fn) { ok = true; break; }
                        if (!ok) throw new FormatException("Неизвестная функция: " + id);
                        _i++;
                        var args = new List<Node>();
                        SkipWs();
                        if (_i < _s.Length && _s[_i] == ')') { _i++; }
                        else
                        {
                            while (true)
                            {
                                args.Add(ParseExpr());
                                SkipWs();
                                if (_i < _s.Length && _s[_i] == ',') { _i++; continue; }
                                if (_i < _s.Length && _s[_i] == ')') { _i++; break; }
                                throw new FormatException("Ожидалась ',' или ')'");
                            }
                        }
                        if ((fn == "min" || fn == "max" || fn == "pow") && args.Count != 2)
                            throw new FormatException(fn + "(x,y) требует два аргумента");
                        if (fn != "min" && fn != "max" && fn != "pow" && args.Count != 1)
                            throw new FormatException(fn + "(x) требует один аргумент");
                        return new Func { Name = fn, Args = args.ToArray() };
                    }

                    // Переменные
                    if (id == "F" || id == "f") return new Var { Index = -1 };
                    if (id == "P" || id == "p") return new Var { Index = -2 };
                    if (id == "T" || id == "t") return new Var { Index = -3 };
                    if (id.Length >= 2 && (id[0] == 'C' || id[0] == 'c') && int.TryParse(id.Substring(1), out int ci))
                    {
                        if (ci < 1) throw new FormatException("Индекс компонента начинается с C1");
                        return new Var { Index = ci - 1 };
                    }
                    throw new FormatException("Неизвестный идентификатор: " + id);
                }

                throw new FormatException("Некорректный символ: " + c);
            }
        }

        private static readonly object _cacheLock = new object();
        private static readonly Dictionary<string, Node> _cache
            = new Dictionary<string, Node>(StringComparer.Ordinal);

        /// <summary>Попытка скомпилировать и вычислить. false — выражение не поддержано.</summary>
        public static bool TryEvaluate(string expression, double flowM3h, double pressureBar, double tempC, double[] moleFractions, out double result)
        {
            result = 0;
            if (string.IsNullOrWhiteSpace(expression)) return false;
            Node node;
            lock (_cacheLock)
            {
                if (!_cache.TryGetValue(expression, out node))
                {
                    try { node = new Parser(expression).Parse(); }
                    catch { node = null; }
                    _cache[expression] = node; 
                }
            }
            if (node == null) return false;
            try
            {
                result = node.Eval(flowM3h, pressureBar, tempC, moleFractions);
            }
            catch { return false; }
            return !double.IsNaN(result) && !double.IsInfinity(result);
        }

        /// <summary>
        /// Совместимость со старыми проектами: если TryEvaluate не справился,
        /// вызывается старый путь через DataTable.Compute (с историческими
        /// подстановками и заменой pow→Math.Pow, ^→*).
        /// </summary>
        public static double EvaluateCompat(string expr, double flowM3h, double pressureBar, double tempC, double[] moleFractions)
        {
            try
            {
                string e = expr ?? "0";
                e = e.Replace("pow(", "Math.Pow(").Replace("^", "*");
                // Токенная замена (ревью v15 У2.8): Replace("P", ...) портил "Math.Pow" → "Math.Pressure..."
                // Теперь подставляем только ТОКЕНЫ (слова целиком), не буквы внутри идентификаторов.
                e = System.Text.RegularExpressions.Regex.Replace(e, @"\bF\b", flowM3h.ToString("F6", CultureInfo.InvariantCulture));
                e = System.Text.RegularExpressions.Regex.Replace(e, @"\bP\b", pressureBar.ToString("F6", CultureInfo.InvariantCulture));
                e = System.Text.RegularExpressions.Regex.Replace(e, @"\bT\b", tempC.ToString("F6", CultureInfo.InvariantCulture));
                int n = Math.Min(moleFractions == null ? 0 : moleFractions.Length, 40);
                for (int i = 0; i < n; i++)
                    e = System.Text.RegularExpressions.Regex.Replace(e, @"\bC" + (i + 1) + @"\b", moleFractions[i].ToString("F6", CultureInfo.InvariantCulture));
                var dt = new DataTable();
                return Convert.ToDouble(dt.Compute(e, ""), CultureInfo.InvariantCulture);
            }
            catch { return 0; }
        }
    }
}
// ==============================================================================



