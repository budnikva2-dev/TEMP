

// ============================================================================
// BUDcad 2.2 — SimulationKernel.cs
// R57-7 (ТЗ-Блок 2, «сменяемое расчётное ядро»): этапы 1–3 из пяти по плану ТЗ.
//  (1) Интерфейс ISimulationKernel (Solve(состояние) → результат) и фабрика ядер;
//      выбор ядра — настройкой программы (HydraulicSettings.KernelName, по умолчанию «V1»).
//  (2) Ядро V1 — ТОНКАЯ ОБЁРТКА текущего решателя (HydraulicEngine.SolveCore) с НУЛЕВЫМИ
//      правками логики: результат идентичен прямому вызову по построению (эталон R57-F).
//  (3) Состояние расчёта вынесено в отдельный объект SimContext ВНЕ ядра: спецификация,
//      настройки, объекты сцены, состояние симуляции, начальные приближения и живой слой.
//  Этапы (4) ядро V2 — SparseKit2 (разреженные матрицы), BDF (12/125, 10/273),
//  Гилберт–Пирлс из пакета TASK_12 — и (5) A/B-регрессия (прогон эталонной серии на V1
//  и V2, сверка по каждому эталону, полный пакет в обоих режимах) выполняются ОТДЕЛЬНЫМ
//  заданием: реализация V2 не входит в текстовую сборку (нет исходников пакета в ГВР).
//  Заглушка выбора «V2» честно сообщает о статусе (NotSupportedException), не ломая
//  существующие проекты.
// ============================================================================
using System;
using System.Collections.Generic;

namespace TechScheme
{
    /// <summary>R57-7 (этап 3): состояние расчёта вне ядра. Ядро получает ВСЁ через контекст
    /// и не хранит собственного состояния — это позволяет держать оба ядра одновременно
    /// и сравнивать их на одних входах (этап 5, A/B-регрессия).</summary>
    public sealed class SimContext
    {
        /// <summary>Спецификация сети (узлы/рёбра, границы, ёмкостные члены).</summary>
        public NetworkSpec Spec { get; set; }
        /// <summary>Настройки расчёта (в т.ч. TimeStepSeconds, SimMode, DynamicCapacity).</summary>
        public HydraulicSettings Settings { get; set; }
        /// <summary>Объекты сцены (для пост-обработки решателя: ячейки, ТО, печи).</summary>
        public List<SceneObject> Objects { get; set; }
        /// <summary>Состояние симуляции (переживает тики; null — стационарный расчёт).</summary>
        public SimulationState State { get; set; }
        /// <summary>Начальные приближения давлений (бар, глобальные индексы spec.Nodes).</summary>
        public double[] InitPBar { get; set; }
        /// <summary>Начальные приближения расходов (м³/с, глобальные индексы spec.Edges).</summary>
        public double[] InitQ { get; set; }
        /// <summary>Живой слой динамики сети (R, флаги закрытия, инвентарь труб).</summary>
        public NetworkDynState Dyn { get; set; }
    }

    /// <summary>R57-7 (этап 1): сменяемое расчётное ядро. Реализация решает сеть по контексту
    /// и возвращает результат. Ядро НЕ мутирует контекст (кроме разрешённых полей результата).</summary>
    public interface ISimulationKernel
    {
        /// <summary>Короткое имя ядра («V1», «V2») — для настроек, журнала и A/B-сверки.</summary>
        string Name { get; }
        /// <summary>Решить сеть. Solve(состояние) → результат.</summary>
        HydraulicResult Solve(SimContext ctx);
    }

    /// <summary>R57-7 (этап 2): ядро V1 — тонкая обёртка текущего решателя.
    /// НУЛЕВЫЕ правки логики: единственный оператор — вызов HydraulicEngine.SolveCore.
    /// Идентичность результатов прямому вызову фиксируется эталоном R57-F (A/B-прогон).</summary>
    public sealed class KernelV1 : ISimulationKernel
    {
        public string Name => "V1";
        public HydraulicResult Solve(SimContext ctx)
        {
            if (ctx == null) throw new ArgumentNullException(nameof(ctx));
            return HydraulicEngine.SolveCore(ctx.Spec, ctx.Settings, ctx.Objects, ctx.State, ctx.InitPBar, ctx.InitQ, ctx.Dyn);
        }
    }

    /// <summary>R57-7 (этап 1): фабрика ядер. Выбор — HydraulicSettings.KernelName
    /// («V1» — по умолчанию; «V2» — после реализации этапа 4).</summary>
    public static class KernelFactory
    {
        public const string DefaultKernel = "V1";

        /// <summary>Создать ядро по имени. Пустое/null имя — V1 (поведение по умолчанию).</summary>
        public static ISimulationKernel Create(string name)
        {
            if (string.IsNullOrEmpty(name) || string.Equals(name, "V1", StringComparison.OrdinalIgnoreCase))
                return new KernelV1();
            if (string.Equals(name, "V2", StringComparison.OrdinalIgnoreCase))
                return new KernelV2(); // TASK_20 этап 4: V2 = BDF/SparseKit2 поверх пакета TASK_12 (opt-in, дефолт V1)
            throw new NotSupportedException($"Расчётное ядро «{name}» не найдено. Доступно: V1.");
        }

        /// <summary>Список доступных имён ядер (для настроек/UI).</summary>
        public static string[] Available => new[] { "V1", "V2" }; // TASK_20 этап 4
    }
}
// ==============================================================================



