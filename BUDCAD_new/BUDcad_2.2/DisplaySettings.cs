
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


