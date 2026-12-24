

// Штуцер объекта: имя, угол, высота, роль (in/out, HxHotIn/Out, реактор), обратный клапан.
// ============================================================================
using System;
using System.Collections.Generic;

namespace TechScheme
{
    public enum NozzleRole
    {
        Generic,
        HxHotIn, HxHotOut, HxColdIn, HxColdOut,
        PumpIn, PumpOut,
        NodeCube,
        TerminalMain,
        ReactorPort,
        CoolerIn, CoolerOut, HeaterIn, HeaterOut,
        FurnaceIn, FurnaceOut, FurnaceFuel, FurnaceAir,
    }

    public enum NozzlePositionMode { UserOnVessel, FixedLocal }

    public class Nozzle
    {
        private static int _idCounter = 1;

        public int Id { get; set; }
        public string Name { get; set; } = "";
        public NozzleRole Role { get; set; } = NozzleRole.Generic;
        public NozzlePositionMode PositionMode { get; set; } = NozzlePositionMode.UserOnVessel;

        public double AngleDeg { get; set; } = 0;
        public double HeightFrac { get; set; } = 0.5;
        public float FixedX { get; set; }
        public float FixedY { get; set; }
        public float FixedZ { get; set; }

        public double Diameter { get; set; } = 0.1;
        public int MaxConnections { get; set; } = 1;

        public Nozzle() { Id = _idCounter++; }

        public Nozzle(string name, NozzleRole role, float fx, float fy, float fz, double diam = 0.1)
        {
            Id = _idCounter++;
            Name = name; Role = role; PositionMode = NozzlePositionMode.FixedLocal;
            FixedX = fx; FixedY = fy; FixedZ = fz; Diameter = diam;
        }

        public Nozzle(string name, double angleDeg, double heightFrac, double diam = 0.1)
        {
            Id = _idCounter++;
            Name = name; Role = NozzleRole.Generic; PositionMode = NozzlePositionMode.UserOnVessel;
            AngleDeg = angleDeg; HeightFrac = heightFrac; Diameter = diam;
        }

        public static void ResetIdCounter(int next) { if (next > _idCounter) _idCounter = next; }

        public Tuple<float, float, float> GetNormal(SceneObject owner)
        {
            if (PositionMode == NozzlePositionMode.FixedLocal) return Tuple.Create(0f, 0f, 1f);
            double a = AngleDeg * Math.PI / 180.0;
            if (owner.VesselShape == VesselShape.Horizontal) return Tuple.Create(0f, (float)Math.Sin(a), (float)Math.Cos(a));
            if (owner.VesselShape == VesselShape.Spherical)
            {
                double polar = Math.PI * (1 - HeightFrac);
                return Tuple.Create((float)(Math.Sin(polar) * Math.Cos(a)), (float)(Math.Sin(polar) * Math.Sin(a)), (float)Math.Cos(polar));
            }
            return Tuple.Create((float)Math.Cos(a), (float)Math.Sin(a), 0f);
        }

        public Tuple<float, float, float> GetLocalOffset(SceneObject owner)
        {
            if (owner.Kind == ObjectKind.Node)
            {
                float R = owner.Radius; float unit = R * 0.62f / 5f; float step = 1.5f * unit; float cz = R * 0.55f;
                if (Name == "center") return Tuple.Create(0f, 0f, cz);
                if (Name == "left") return Tuple.Create(-step, 0f, cz);
                if (Name == "right") return Tuple.Create(+step, 0f, cz);
                if (Name == "back") return Tuple.Create(0f, -step, cz);
                if (Name == "front") return Tuple.Create(0f, +step, cz);
                if (Name == "top") return Tuple.Create(0f, 0f, cz + step);
                if (Name == "bottom") return Tuple.Create(0f, 0f, cz - step);
            }

            if (owner.Kind == ObjectKind.HeatExchanger)
            {
                float R = owner.Radius; float ext = 1.05f * R; float dz = 0.42f * R; float zc = 1.0f * R;
                if (Name == SceneObject.PortHot1) return Tuple.Create(-ext, 0f, zc + dz);
                if (Name == SceneObject.PortHot2) return Tuple.Create(+ext, 0f, zc + dz);
                if (Name == SceneObject.PortCold1) return Tuple.Create(-ext, 0f, zc - dz);
                if (Name == SceneObject.PortCold2) return Tuple.Create(+ext, 0f, zc - dz);
            }

            if (owner.Kind == ObjectKind.Pump)
            {
                // v34 (замечание технолога п.6): всас — по оси улитки (центр), нагнетание — на периметре
                float sP = owner.Radius * 0.75f;
                if (Name == SceneObject.PortPumpIn) return Tuple.Create(0f, 0f, 0.52f * sP);
                if (Name == SceneObject.PortPumpOut) return Tuple.Create(0.52f * sP, 0f, 0.52f * sP);
            }

            if (owner.Kind == ObjectKind.TerminalPoint) return Tuple.Create(0f, 0f, owner.Height);

            if (owner.Kind == ObjectKind.Cooler || owner.Kind == ObjectKind.Heater)
            {
                float R = owner.Radius; float Rs = R * 0.62f; float zcS = 1.0f * R;
                if (Name == "in") return Tuple.Create(-Rs, 0f, zcS);
                if (Name == "out") return Tuple.Create(+Rs, 0f, zcS);
            }

            // === ИСПРАВЛЕНИЕ ДЛЯ УМЕНЬШЕННОГО ДАТЧИКА ===
            if (owner.Kind == ObjectKind.Sensor)
            {
                float R = owner.DrawRadius;
                float Rs = R * 0.62f;
                float zc = 1.0f * R;
                if (Name == "in") return Tuple.Create(-Rs * 0.9f, 0f, zc);
                if (Name == "out") return Tuple.Create(+Rs * 0.9f, 0f, zc);
            }
            // ============================================

            // Штуцера печи — один источник истины (ревью v12 п.6): RefreshFurnaceNozzles создаёт их
            // конструктором FixedLocal (−R·0.9 / −R·0.8), координаты хранятся в FixedX/Y/Z и вернёт
            // общий FixedLocal-блок ниже. Hardcode-ветка Furnace удалена — она расходилась с созданием.

            if (PositionMode == NozzlePositionMode.FixedLocal)
                return Tuple.Create(FixedX, FixedY, FixedZ);

            // UserOnVessel (емкости, сепараторы, реактор)
            float Rv = (float)owner.VesselDiameter / 2;
            if (Rv < 0.01f) Rv = 0.5f;
            double a = AngleDeg * Math.PI / 180.0;

            if (owner.VesselShape == VesselShape.Horizontal)
            {
                float L = (float)owner.VesselLength;
                float x = -L / 2f + (float)HeightFrac * L;
                float y = Rv * (float)Math.Sin(a);
                float z = Rv + Rv * (float)Math.Cos(a);
                return Tuple.Create(x, y, z);
            }
            else if (owner.VesselShape == VesselShape.Spherical)
            {
                double polar = Math.PI * (1 - HeightFrac);
                float x = Rv * (float)(Math.Sin(polar) * Math.Cos(a));
                float y = Rv * (float)(Math.Sin(polar) * Math.Sin(a));
                float z = Rv + Rv * (float)Math.Cos(polar);
                return Tuple.Create(x, y, z);
            }
            else
            {
                float h = owner.Height;
                float legH = (owner.Kind == ObjectKind.Reactor) ? h * 0.09f : h * 0.14f;
                float headWorld = Rv * 0.3f;
                float bodyH = Math.Max(0.3f, h - legH - headWorld);
                float x = Rv * (float)Math.Cos(a);
                float y = Rv * (float)Math.Sin(a);
                float z = legH + (float)HeightFrac * bodyH;
                return Tuple.Create(x, y, z);
            }
        }

        public Tuple<float, float, float> GetWorldPosition(SceneObject owner)
        {
            var off = GetLocalOffset(owner);
            return Tuple.Create(owner.X + off.Item1, owner.Y + off.Item2, owner.Elevation + off.Item3);
        }

        /// <summary>v53 (B3, аудит): единая геометрия — локальный уровень ёмкости по ТЕМ ЖЕ
        /// формулам, что и GetLocalOffset (лапы/днище вертикальных, полярная карта сферических).
        /// Раньше гидростатика и фазная модель смешивали местный уровень (LiquidLevel·Height)
        /// с мировым z штюцера (Elevation + лапы) — расхождение до Elevation + 0.65 м,
        /// именно поэтому headless-эталон Q5B_PHASE не сходился.</summary>
        public static double LevelLocalZ(SceneObject o, double frac)
        {
            if (o == null) return 0.0;
            double f = Math.Max(0.0, Math.Min(1.0, frac));
            float Rv = (float)o.VesselDiameter / 2;
            if (Rv < 0.01f) Rv = 0.5f;
            // v55.3 (реестр п.70): ИСТИННОЕ V↔h: доля ОБЪЁМА → высота (сегмент круга / сферическая шапка).
            // Раньше «доля высоты по диаметру» — при f=0.25 сегмент круга даёт ~0.30·D (ошибка в разы).
            if (o.VesselShape == VesselShape.Spherical)
                return Rv * SolveSphFrac(f); // h/R из f = (h²·(3R−h))/(4R³) — бисекция
            if (o.VesselShape == VesselShape.Horizontal)
                return Rv * (1.0 - Math.Cos(SolveCylFrac(f))); // h/R из f = (θ − sinθ·cosθ)/π — бисекция
            float h = o.Height;
            float legH = (o.Kind == ObjectKind.Reactor) ? h * 0.09f : h * 0.14f;
            float headWorld = Rv * 0.3f;
            float bodyH = Math.Max(0.3f, h - legH - headWorld);
            return legH + f * bodyH;
        }

        /// <summary>v53 (B3): мировой уровень (Elevation + локальная геометрия).</summary>
        public static double LevelWorldZ(SceneObject o, double frac)
        {
            return (o == null) ? 0.0 : o.Elevation + LevelLocalZ(o, frac);
        }

        /// <summary>v55.3 (реестр п.70): θ из f = (θ − sinθ·cosθ)/π (сегмент круга), бисекция [0,π].</summary>
        public static double SolveCylFrac(double f)
        {
            f = Math.Max(0.0, Math.Min(1.0, f));
            double lo = 0.0, hi = Math.PI;
            for (int i = 0; i < 60; i++)
            {
                double mid = 0.5 * (lo + hi);
                double fm = (mid - Math.Sin(mid) * Math.Cos(mid)) / Math.PI;
                if (fm < f) lo = mid; else hi = mid;
            }
            return 0.5 * (lo + hi);
        }

        /// <summary>v55.3 (реестр п.70): h/R из f = (h²·(3R−h))/(4R³) (сферическая шапка), бисекция [0,2].</summary>
        public static double SolveSphFrac(double f)
        {
            f = Math.Max(0.0, Math.Min(1.0, f));
            double lo = 0.0, hi = 2.0;
            for (int i = 0; i < 60; i++)
            {
                double mid = 0.5 * (lo + hi);
                double fm = mid * mid * (3.0 - mid) / 4.0;
                if (fm < f) lo = mid; else hi = mid;
            }
            return 0.5 * (lo + hi);
        }

        public Nozzle Clone()
        {
            return new Nozzle
            {
                Id = this.Id,
                Name = this.Name,
                Role = this.Role,
                PositionMode = this.PositionMode,
                AngleDeg = this.AngleDeg,
                HeightFrac = this.HeightFrac,
                FixedX = this.FixedX,
                FixedY = this.FixedY,
                FixedZ = this.FixedZ,
                Diameter = this.Diameter,
                MaxConnections = this.MaxConnections
            };
        }
    }
}



