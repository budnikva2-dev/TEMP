

// Настройки отображения канвы: подписи датчиков/значений, цвет поля, градиент.
// ============================================================================
using System;

namespace TechScheme
{
    public class DisplaySettings
    {
        // Трубы
        public bool PipeName { get; set; } = true;
        public bool PipePressure { get; set; } = true;      
        public bool PipePressureDrop { get; set; } = true;  
        public bool PipeTemperature { get; set; } = true;
        public bool PipeFlow { get; set; } = true;
        public bool PipeResistance { get; set; } = false;
        public bool PipeDiameter { get; set; } = false;
        public bool PipeLength { get; set; } = false;
        public bool PipeElevation { get; set; } = false;
        public bool PipeComposition { get; set; } = true; // v27: состав потока на ярлыке трубы

        // === v2.3-w16 (п.131, оформление Димы): режим детализации выносок ===
        // 0 = нет (только имена), 1 = минимум (имя + расход/уровень/статус), 2 = полные (как раньше).
        // Дефолт 2 — прежнее поведение; сохраняется в проекте вместе с DisplaySettings.
        public int CalloutDetail { get; set; } = 2;

        // Аппараты (Емкости, Реакторы, Сепараторы, Печи)
        public bool AppName { get; set; } = true;
        public bool AppPressure { get; set; } = true;
        public bool AppTemperature { get; set; } = true;
        public bool AppVolume { get; set; } = false;
        public bool AppLevel { get; set; } = false;

        // v58.9.73 (решение владельца Г3): выбор единиц отображения по величинам.
        // Канон внутри расчёта не меняется — конвертация только на границе вывода.
        public string FlowUnit { get; set; } = "м³/ч";
        public string PressureUnit { get; set; } = "бар";
        public string TemperatureUnit { get; set; } = "°C";
        public string LevelUnit { get; set; } = "м";
        public string VolumeUnit { get; set; } = "м³";

        // v58.9.80 (решение владельца по П3): направление бегущей штриховки —
        // вопрос восприятия, задаётся пользователем и сохраняется со схемой.
        // На стрелку направления не влияет: стрелка всегда по знаку расхода.
        public bool FlowAnimReverse { get; set; } = false;

        // Нормальные кубы по ГОСТ 2939-63: 20 °C (293.15 K), 101325 Па, сухая среда.
        // qM3s — объёмный расход при рабочих условиях, м³/с; pAbsBar — АБСОЛЮТНОЕ давление, бар.
        public static double ToNormalM3h(double qM3s, double pAbsBar, double tC)
        {
            const double pNorm = 1.01325; const double tNormK = 293.15;
            double tK = tC + 273.15;
            double qWork = qM3s * 3600.0;
            if (tK <= 0.0 || pAbsBar <= 0.0) return qWork;
            return qWork * (pAbsBar / pNorm) * (tNormK / tK);
        }

        // Пересчёт давления из бар в выбранную единицу.
        public static double PressureIn(double bar, string unit)
        {
            switch (unit)
            {
                case "кПа": return bar * 100.0;
                case "МПа": return bar * 0.1;
                case "кгс/см²": return bar * 1.019716;
                default: return bar;
            }
        }

        // Пересчёт температуры из °C в выбранную единицу.
        public static double TemperatureIn(double c, string unit)
        {
            switch (unit)
            {
                case "K": return c + 273.15;
                case "°F": return c * 1.8 + 32.0;
                default: return c;
            }
        }

        // Пересчёт длины/уровня из метров в выбранную единицу.
        public static double LevelIn(double m, string unit)
        {
            switch (unit)
            {
                case "мм": return m * 1000.0;
                case "см": return m * 100.0;
                default: return m;
            }
        }

        // Пересчёт объёма из м³ в выбранную единицу.
        public static double VolumeIn(double m3, string unit)
        {
            switch (unit)
            {
                case "л": return m3 * 1000.0;
                default: return m3;
            }
        }

        // Датчики
        public bool SensorName { get; set; } = true;
        public bool SensorValue { get; set; } = true;

        // Насосы
        public bool PumpFlow { get; set; } = true;
        public bool PumpHead { get; set; } = true;
        public bool PumpPower { get; set; } = false;

        // === v26 (запрос технолога): опциональная сводка возле значков арматуры ===
        // По умолчанию виден только цвет-состояние; остальное включается в
        // «Вид → Настройка отображения» на вкладке «Арматуры» и сохраняется в проекте.
        public bool FittingCount { get; set; } = false;     // число арматур на связи
        public bool FittingOpen { get; set; } = false;      // общая (средняя) степень открытия, %
        public bool FittingOpenGauge { get; set; } = false; // шкала степени открытия под значком
        public bool BranchCount { get; set; } = false;      // число ветвей связи

        // === v26: настройка отображения канвы ===
        public bool ShowGrid { get; set; } = true;
        public bool ShowAxes { get; set; } = true;
                // v2.2-v3 (решение владельца PSR I.7): тёмная тема канвы — ПЕРЕКЛЮЧАЕМАЯ.
        // false = светлая (как раньше), true = тёмная палитра (ThemeManager.ThemePalette.Dark).
        // Сохраняется в проекте/автосейве автоматически (Display сериализуется в ProjectData).
        public bool ThemeDark { get; set; } = false;

        // v2.2-v5 (решение владельца PSR V.2): анимация потока — бегущие штрихи по трассам труб.
        // Выключатель по умолчанию ВКЛ (для приёмки эффекта); выключается на вкладке «Канва».
        public bool FlowAnimation { get; set; } = true;

        // v2.2-v6: теплокарта температур — цветные пятна по T узлов гидравлики под объектами.
        // По умолчанию ВЫКЛ (не влияет на привычный вид; включается на вкладке «Канва»).
        public bool HeatMap { get; set; } = false;

        // v2.3-w3: пульсирующее свечение выделения (glow) — по умолчанию ВКЛ (вкладка «Канва»).
        public bool GlowSelection { get; set; } = true;

        // v2.3-w4: мини-карта канвы — по умолчанию ВКЛ (вкладка «Канва»).
        public bool MiniMap { get; set; } = true;

        public bool ShowShadows { get; set; } = true;
    }
}



