

// BUDcadMethodEditor — Templates.cs
// v62 (реестр п.120, R4): встроенные шаблоны методов терминала. «Шаблоны...» — загрузка
// скелета в редактор; сохранение — как обычный .bmethod (в BUDcad_Methods).
// ==============================================================================
using System.Collections.Generic;
using TechScheme;

namespace TechScheme.EditorTools
{
    public static class Templates
    {
        public sealed class Tpl { public string Name; public string Json; }

        public static readonly List<Tpl> Items = new List<Tpl>
        {
            new Tpl
            {
                Name = "Демо-метод (минимальный)",
                Json = @"{
  ""format"": 1,
  ""name"": ""Демо-метод"",
  ""author"": """",
  ""version"": ""1.0"",
  ""visual"": { ""shape"": ""box"", ""colorHex"": ""#1A1C22"", ""label"": ""Демо"" },
  ""ports"": [
    { ""name"": ""in_feed"",  ""direction"": ""in"",  ""kind"": ""Q"", ""units"": ""м³/ч"" },
    { ""name"": ""out_dist"", ""direction"": ""out"", ""kind"": ""Q"", ""units"": ""м³/ч"" }
  ],
  ""params"": [ { ""name"": ""K"", ""value"": 1.5, ""units"": ""−"", ""min"": 0.0, ""max"": 10.0 } ],
  ""exprs"": [ { ""output"": ""P_out_dist"", ""expression"": ""P_in_feed + K"", ""comment"": ""выходное давление, бар"" } ],
  ""history"": [
    { ""version"": ""1.0"", ""date"": """", ""note"": ""шаблон"" }
  ]
}"
            },
            new Tpl
            {
                Name = "Пиролиз углеводородов (скелет)",
                Json = @"{
  ""format"": 1,
  ""name"": ""Пиролиз углеводородов"",
  ""author"": """",
  ""version"": ""0.1-skeleton"",
  ""visual"": { ""shape"": ""round"", ""colorHex"": ""#7A2A1E"", ""label"": ""Пиролиз"" },
  ""ports"": [
    { ""name"": ""in_feed"",   ""direction"": ""in"",  ""kind"": ""Q"", ""units"": ""м³/ч"" },
    { ""name"": ""out_gas"",   ""direction"": ""out"", ""kind"": ""Q"", ""units"": ""м³/ч"" },
    { ""name"": ""out_liq"",   ""direction"": ""out"", ""kind"": ""Q"", ""units"": ""м³/ч"" }
  ],
  ""params"": [
    { ""name"": ""T_react"", ""value"": 800.0, ""units"": ""°C"", ""min"": 600.0, ""max"": 1000.0 },
    { ""name"": ""k_conv"",  ""value"": 0.65,  ""units"": ""−"",  ""min"": 0.0,   ""max"": 1.0 }
  ],
  ""exprs"": [
    { ""output"": ""Y2"", ""expression"": ""X1 * k_conv"", ""comment"": ""конверсия компонента 1 (скелет — заполнить своей кинетикой)"", },
  ],
  ""history"": [ { ""version"": ""0.1-skeleton"", ""date"": """", ""note"": ""скелет — заполнить кинетикой"" } ]
}"
            },
            new Tpl
            {
                Name = "Полимеризация этилена (скелет)",
                Json = @"{
  ""format"": 1,
  ""name"": ""Полимеризация этилена"",
  ""author"": """",
  ""version"": ""0.1-skeleton"",
  ""visual"": { ""shape"": ""round"", ""colorHex"": ""#1E4A7A"", ""label"": ""Полимеризация"" },
  ""ports"": [
    { ""name"": ""in_eth"",    ""direction"": ""in"",  ""kind"": ""Q"", ""units"": ""м³/ч"" },
    { ""name"": ""out_pol"",   ""direction"": ""out"", ""kind"": ""Q"", ""units"": ""м³/ч"" }
  ],
  ""params"": [
    { ""name"": ""k_pol"",   ""value"": 0.8,   ""units"": ""−"",  ""min"": 0.0, ""max"": 1.0 },
    { ""name"": ""T_pol"",   ""value"": 70.0,  ""units"": ""°C"", ""min"": 20.0, ""max"": 120.0 }
  ],
  ""exprs"": [
    { ""output"": ""Y1"", ""expression"": ""X1 * (1 - k_pol)"", ""comment"": ""непрореагировавший этилен (скелет)"", },
  ],
  ""history"": [ { ""version"": ""0.1-skeleton"", ""date"": """", ""note"": ""скелет — заполнить кинетикой"" } ]
}"
            },
        };
    }
}



