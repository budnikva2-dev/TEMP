

// w12 (f1, разбор Димы 17.11, реестр п.122): нормализация локали десятичного
// разделителя при вводе числовых полей. Сетка/таблицы отображают double в
// CurrentCulture (ru → «5,3»), а парсеры были строго InvariantCulture — ввод
// с запятой не распознавался и поле молча сбрасывалось в дефолт (K0 → 0,
// XMax → 1; у Димы «K0 меняет значение на 5, XMax сбрасывается по умолчанию»).
// Нормализация: если строка содержит запятую и не содержит точку — запятая
// является десятичным разделителем и заменяется на точку. Точка и запятая
// принимаются наравне; прочие входы — дефолт (как раньше).
// ============================================================================
using System;

namespace TechScheme
{
    public static class NumberParsing
    {
        public static double Parse(object v, double def)
        {
            if (v == null) return def;
            string s = v.ToString().Trim();
            if (s.Length == 0) return def;
            if (s.Contains(',') && !s.Contains('.')) s = s.Replace(',', '.');
            return double.TryParse(s, System.Globalization.NumberStyles.Any,
                System.Globalization.CultureInfo.InvariantCulture, out var x) ? x : def;
        }
    }
}
// ==============================================================================



