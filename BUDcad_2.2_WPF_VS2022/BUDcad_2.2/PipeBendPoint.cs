

// Точка отвода на трубопроводе: координаты X/Y и элевация (высота) в мировых координатах.
// ============================================================================
using System;

namespace TechScheme
{
    public class PipeBendPoint
    {
        private static int _counter = 0;
        public string Name { get; set; } = "";
        public float X { get; set; }
        public float Y { get; set; }
        public double Elevation { get; set; } = 0.0;
        public int Order { get; set; } = 0;

        public static string NextName() { _counter++; return "Отвод-" + _counter; }

        /// <summary>Синхронизация счётчика имён после загрузки проекта — иначе новый отвод может получить уже занятое имя (ревью п.2.22).</summary>
        public static void SyncCounter(int maxSeen) { if (maxSeen > _counter) _counter = maxSeen; }
        public override string ToString() => Name + " (" + Elevation.ToString("0.##") + " м)";

        public PipeBendPoint Clone()
        {
            return new PipeBendPoint
            {
                Name = this.Name,
                X = this.X,
                Y = this.Y,
                Elevation = this.Elevation,
                Order = this.Order
            };
        }
    }

    public class PipeBendPointData
    {
        public string Name { get; set; }
        public float X { get; set; }
        public float Y { get; set; }
        public double Elevation { get; set; }
        public int Order { get; set; }
    }
}



