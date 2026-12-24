

// Физические константы и справочник свойств веществ (плотность, вязкость, теплоёмкость).
// ============================================================================
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace TechScheme
{
    /// <summary>
    /// Физические константы и свойства среды по умолчанию.
    /// Загружаются из файла physical_constants.json рядом с exe (если есть);
    /// отсутствующие ключи используют встроенные значения.
    /// Свойства конкретных компонентов (плотность, LHV, Cp) — в библиотеке компонентов
    /// (components_library.json, поле Component).
    /// </summary>
    public static class PhysicalConstants
    {
        public const double G = 9.81; 

        /// <summary>Фолбэк плотности, кг/м³ (когда состав неизвестен).</summary>
        public static double DefaultDensityKgM3 = 850.0;
        /// <summary>Фолбэк кинематической вязкости, м²/с.</summary>
        public static double DefaultKinematicViscosity = 1e-6;
        /// <summary>Фолбэк динамической вязкости смеси, Па·с.</summary>
        public static double DefaultDynamicViscosityPaS = 1e-3;
        /// <summary>Теплоёмкость дымовых газов, кДж/(кг·К).</summary>
        public static double FlueGasCpKJPerKgK = 1.2;

        public static string ConfigFilePath => Path.Combine(AppContext.BaseDirectory, "physical_constants.json");

        public static void Load()
        {
            try
            {
                if (!File.Exists(ConfigFilePath)) { SaveDefault(); return; }
                var dict = JsonSerializer.Deserialize<Dictionary<string, double>>(File.ReadAllText(ConfigFilePath));
                if (dict == null) return;
                if (dict.TryGetValue("DefaultDensityKgM3", out var v)) DefaultDensityKgM3 = v;
                if (dict.TryGetValue("DefaultKinematicViscosity", out v)) DefaultKinematicViscosity = v;
                if (dict.TryGetValue("DefaultDynamicViscosityPaS", out v)) DefaultDynamicViscosityPaS = v;
                if (dict.TryGetValue("FlueGasCpKJPerKgK", out v)) FlueGasCpKJPerKgK = v;
            }
            catch { /* страховка v55.18: парсинг справочных данных: сбой возвращает дефолт */ }
        }

        public static void SaveDefault()
        {
            try
            {
                var dict = new Dictionary<string, double>
                {
                    ["DefaultDensityKgM3"] = DefaultDensityKgM3,
                    ["DefaultKinematicViscosity"] = DefaultKinematicViscosity,
                    ["DefaultDynamicViscosityPaS"] = DefaultDynamicViscosityPaS,
                    ["FlueGasCpKJPerKgK"] = FlueGasCpKJPerKgK
                };
                File.WriteAllText(ConfigFilePath, JsonSerializer.Serialize(dict, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch { /* страховка v55.18: парсинг справочных данных: сбой возвращает дефолт */ }
        }
    }
}
// ==============================================================================

// ==============================================================================

// ==============================================================================



