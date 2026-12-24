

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

namespace TechScheme
{
    /// <summary>v58 (п.120, Т2): визуал метода — приходит из файла метода.</summary>
    public class BMethodVisual
    {
        public string Shape { get; set; } = "box";   // box / round
        public string ColorHex { get; set; } = "#1A1C22";
        public string Label { get; set; } = "";
    }

    /// <summary>v58 (п.120, Т2): порт метода — требование к входам/выходам.</summary>
    public class BMethodPort
    {
        public string Name { get; set; } = "";
        public string Direction { get; set; } = "in";  // in / out
        public string Kind { get; set; } = "Q";        // Q / T / P
        public string Units { get; set; } = "";
    }

    /// <summary>v58 (п.120, Т2): параметр метода (значение по умолчанию — из файла).</summary>
    public class BMethodParam
    {
        public string Name { get; set; } = "";
        public double Value { get; set; }
        public string Units { get; set; } = "";
        public double? Min { get; set; }
        public double? Max { get; set; }
    }

    /// <summary>v58 (п.120, Т2): выражение математики: Output = f(входы, параметры, ранее вычисленные).</summary>
    public class BMethodExpr
    {
        public string Output { get; set; } = "";
        public string Expression { get; set; } = "";
        public string Comment { get; set; } = "";
    }

    /// <summary>v58 (п.120, Т2): манифест .bmethod (format 1).</summary>
    /// <summary>v62 (R4): запись истории изменений метода (changelog). Опционально; при наличии —
    /// версия записи обязана быть непустой.</summary>
    public class BMethodHistoryEntry
    {
        public string Version { get; set; } = "";
        public string Date { get; set; } = "";
        public string Note { get; set; } = "";
    }

    public class BMethodManifest
    {
        // v83 (ревью-2 Н.8): Version/Format ОПЦИОНАЛЬНЫ в JSON — при отсутствии ключа подставляются
        // дефолты («1.0»/1); проверка IsNullOrWhiteSpace ловит только ЯВНО пустые значения ("", null),
        // отсутствие ключа — легальный кейс (совместимость с методами v58+).
        public int Format { get; set; } = 1;
        public string Name { get; set; } = "";
        public string Author { get; set; } = "";
        public string Version { get; set; } = "1.0";
        public BMethodVisual Visual { get; set; } = new BMethodVisual();
        public List<BMethodPort> Ports { get; set; } = new List<BMethodPort>();
        public List<BMethodParam> Params { get; set; } = new List<BMethodParam>();
        public List<BMethodExpr> Exprs { get; set; } = new List<BMethodExpr>();
        public List<BMethodHistoryEntry> History { get; set; }
    }

    /// <summary>Скомпилированное выражение: Eval(double[] values) — имена разрешены в индексы
    /// по списку величин (in-порты + параметры в порядке манифеста). Дерево неизменяемо.</summary>
    public sealed class CompiledBMethodExpr
    {
        public string Output { get; }
        /// <summary>Канонический порядок величин: Eval(values) читает values[i] по этому списку —
        /// контракт с TerminalEngine (v60).</summary>
        public IReadOnlyList<string> VarNames { get; }
        private readonly BMethodExprCompiler.Node _root;
        internal CompiledBMethodExpr(string output, BMethodExprCompiler.Node root, List<string> varNames)
        { Output = output; _root = root; VarNames = varNames; }
        public double Eval(double[] values) => _root.Eval(values);
    }

    /// <summary>v58: компилятор выражений метода с ПРОИЗВОЛЬНЫМИ переменными
    /// (по образцу ExpressionCompiler, но без привязки к F/P/T/C). Поддержка: числа,
    /// имена величин, + - * / ^, скобки, функции exp/ln/sqrt/pow/min/max/abs/sin/cos/tan.</summary>
    public static class BMethodExprCompiler
    {
        /// <summary>v79 (ревью Р.4): арность функций — единый источник для парсера и валидатора.</summary>
        public static readonly IReadOnlyDictionary<string, int> FuncArity = new Dictionary<string, int>
        {
            { "exp", 1 }, { "ln", 1 }, { "sqrt", 1 }, { "abs", 1 },
            { "sin", 1 }, { "cos", 1 }, { "tan", 1 },
            { "pow", 2 }, { "min", 2 }, { "max", 2 }
        };
        public abstract class Node { public abstract double Eval(double[] v); }
        private sealed class Const : Node { public double V; public override double Eval(double[] v) => V; }
        private sealed class Var : Node
        {
            public int Index;
            public override double Eval(double[] v) => (v != null && Index >= 0 && Index < v.Length) ? v[Index] : 0.0;
        }
        private sealed class Unary : Node
        {
            public Node Arg; public char Op;
            public override double Eval(double[] v) => Op == 'n' ? -Arg.Eval(v) : Arg.Eval(v);
        }
        private sealed class Binary : Node
        {
            public Node A, B; public char Op;
            public override double Eval(double[] v)
            {
                double a = A.Eval(v), b = B.Eval(v);
                switch (Op)
                {
                    case '+': return a + b;
                    case '-': return a - b;
                    case '*': return a * b;
                    case '/': return Math.Abs(b) < 1e-300 ? 0.0 : a / b;
                    case '^': return Math.Pow(a, b);
                }
                return 0.0;
            }
        }
        private sealed class Func : Node
        {
            public string Name; public Node[] Args;
            public override double Eval(double[] v)
            {
                switch (Name)
                {
                    case "exp": return Math.Exp(Args[0].Eval(v));
                    // v80 (Р.12 — решение согласовано с отклонением Р.13): заглушки ОСТАВЛЕНЫ —
                    // фактическая семантика зафиксирована: ln(0) → log(1e-300) ≈ −690.78
                    // (кламп заглушки), sqrt(<0) → 0; рантайм терминала гардится (NaN/Inf → 0.0,
                    // гвардия v61). Замена на NaN/throw сломала бы принятую семантику.
                    case "ln": return Math.Log(Math.Max(1e-300, Args[0].Eval(v)));
                    case "sqrt": return Math.Sqrt(Math.Max(0.0, Args[0].Eval(v)));
                    case "abs": return Math.Abs(Args[0].Eval(v));
                    case "min": return Math.Min(Args[0].Eval(v), Args[1].Eval(v));
                    case "max": return Math.Max(Args[0].Eval(v), Args[1].Eval(v));
                    case "pow": return Math.Pow(Args[0].Eval(v), Args[1].Eval(v));
                    case "sin": return Math.Sin(Args[0].Eval(v));
                    case "cos": return Math.Cos(Args[0].Eval(v));
                    case "tan": return Math.Tan(Args[0].Eval(v));
                }
                return 0.0;
            }
        }

        private static bool IsIdentChar(char c) => char.IsLetterOrDigit(c) || c == '_';

        public static Node Parse(string expr, Dictionary<string, int> vars, string ctx, List<string> errors)
        {
            int pos = 0;
            Node root = ParseExpr(expr, vars, ctx, errors, ref pos);
            while (pos < expr.Length && char.IsWhiteSpace(expr[pos])) pos++;
            if (pos < expr.Length)
                errors.Add(ctx + " — лишние символы после выражения: «" + expr.Substring(pos).Trim() + "»");
            return root;
        }

        private static Node ParseExpr(string s, Dictionary<string, int> vars, string ctx, List<string> errors, ref int pos)
        {
            Node left = ParseTerm(s, vars, ctx, errors, ref pos);
            while (true)
            {
                SkipWs(s, ref pos); // v83 (ревью-2 Н.2): пробелы перед + - * / больше не рвут разбор
                if (pos >= s.Length) break;
                char c = s[pos];
                if (c != '+' && c != '-') break;
                pos++;
                Node right = ParseTerm(s, vars, ctx, errors, ref pos);
                left = new Binary { A = left, B = right, Op = c };
            }
            return left;
        }

        private static Node ParseTerm(string s, Dictionary<string, int> vars, string ctx, List<string> errors, ref int pos)
        {
            Node left = ParseUnary(s, vars, ctx, errors, ref pos);
            while (true)
            {
                SkipWs(s, ref pos); // v83 (ревью-2 Н.2): пробелы перед * / больше не рвут разбор
                if (pos >= s.Length) break;
                char c = s[pos];
                if (c != '*' && c != '/') break;
                pos++;
                Node right = ParseUnary(s, vars, ctx, errors, ref pos);
                left = new Binary { A = left, B = right, Op = c };
            }
            return left;
        }

        private static Node ParseUnary(string s, Dictionary<string, int> vars, string ctx, List<string> errors, ref int pos)
        {
            SkipWs(s, ref pos);
            if (pos < s.Length && (s[pos] == '-' || s[pos] == '+'))
            {
                char op = s[pos]; pos++;
                Node a = ParseUnary(s, vars, ctx, errors, ref pos);
                return op == '-' ? new Unary { Arg = a, Op = 'n' } : a;
            }
            return ParsePower(s, vars, ctx, errors, ref pos);
        }

        private static Node ParsePower(string s, Dictionary<string, int> vars, string ctx, List<string> errors, ref int pos)
        {
            Node baseN = ParseAtom(s, vars, ctx, errors, ref pos);
            SkipWs(s, ref pos);
            if (pos < s.Length && s[pos] == '^')
            {
                pos++;
                Node expN = ParseUnary(s, vars, ctx, errors, ref pos);
                return new Binary { A = baseN, B = expN, Op = '^' };
            }
            return baseN;
        }

        private static Node ParseAtom(string s, Dictionary<string, int> vars, string ctx, List<string> errors, ref int pos)
        {
            SkipWs(s, ref pos);
            if (pos >= s.Length) { errors.Add(ctx + " — неожиданный конец выражения"); return new Const { V = 0 }; }
            char c = s[pos];
            if (c == '(')
            {
                pos++;
                Node inner = ParseExpr(s, vars, ctx, errors, ref pos);
                SkipWs(s, ref pos);
                if (pos >= s.Length || s[pos] != ')') { errors.Add(ctx + " — не закрыта скобка"); return inner; }
                pos++;
                return inner;
            }
            if (char.IsDigit(c) || c == '.')
            {
                int start = pos;
                while (pos < s.Length && (char.IsDigit(s[pos]) || s[pos] == '.' || s[pos] == 'e' || s[pos] == 'E' ||
                       ((s[pos] == '+' || s[pos] == '-') && pos > start && (s[pos - 1] == 'e' || s[pos - 1] == 'E')))) pos++;
                string num = s.Substring(start, pos - start);
                if (!double.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
                { errors.Add(ctx + " — не число: «" + num + "»"); v = 0; }
                return new Const { V = v };
            }
            if (char.IsLetter(c) || c == '_')
            {
                int start = pos;
                while (pos < s.Length && IsIdentChar(s[pos])) pos++;
                string name = s.Substring(start, pos - start);
                SkipWs(s, ref pos);
                if (pos < s.Length && s[pos] == '(')
                {
                    pos++;
                    var args = new List<Node>();
                    SkipWs(s, ref pos);
                    if (pos < s.Length && s[pos] == ')') pos++;
                    else
                    {
                        args.Add(ParseExpr(s, vars, ctx, errors, ref pos));
                        SkipWs(s, ref pos);
                        while (pos < s.Length && s[pos] == ',')
                        {
                            pos++;
                            args.Add(ParseExpr(s, vars, ctx, errors, ref pos));
                            SkipWs(s, ref pos);
                        }
                        if (pos >= s.Length || s[pos] != ')') errors.Add(ctx + " — не закрыта скобка функции «" + name + "»");
                        else pos++;
                    }
                    // v79 (ревью Р.4/Р.5): арность СТРОГО при парсинге (one-arg = ровно 1,
                    // two-arg = ровно 2) — sin() раньше падал IndexOutOfRange при Eval,
                    // exp(1,2)/pow(1) маскировались автодополнением. Имя нормализуется —
                    // «EXP(X)» раньше молча давал 0.0 (switch по точному регистру).
                    string fnLow79 = name.ToLowerInvariant();
                    if (!FuncArity.TryGetValue(fnLow79, out int want79))
                    {
                        errors.Add(ctx + " — неизвестная функция «" + name + "» (доступны: " + string.Join(", ", FuncArity.Keys.OrderBy(x => x)) + ")");
                        return new Const { V = 0 };
                    }
                    if (args.Count != want79)
                    {
                        errors.Add(ctx + " — функция «" + name + "» требует " + want79 + " аргумент(ов), найдено " + args.Count);
                        return new Const { V = 0 };
                    }
                    return new Func { Name = fnLow79, Args = args.ToArray() };
                }
                if (!vars.TryGetValue(name, out int idx))
                    errors.Add(ctx + " — неизвестная величина «" + name + "»");
                return new Var { Index = idx };
            }
            errors.Add(ctx + " — неожидаемый символ «" + c + "»");
            pos++;
            return new Const { V = 0 };
        }

        private static void SkipWs(string s, ref int pos) { while (pos < s.Length && char.IsWhiteSpace(s[pos])) pos++; }
    }

    /// <summary>v58 (п.120, Т2): загрузчик/валидатор/компилятор .bmethod. Единый источник для
    /// BUDcad и утилиты BUDcadMethodEditor. Строгая валидация: брак плохого манифеста.</summary>
    public static partial class BMethodLoader
    {
        // v82 (ревью Р.19): тело класса вынесено в partial-файлы BMethodLoader.Validator.cs,
        // BMethodLoader.Compiler.cs, BMethodLoader.Io.cs — строка-в-строку, без изменения
        // содержимого (дифф-контроль: контент тела сохранён).
    }
}



