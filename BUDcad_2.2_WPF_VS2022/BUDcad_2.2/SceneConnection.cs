

﻿
// ============================================================================
// BUDcad 2.2 — SceneConnection.cs
// Трубопровод между объектами: дерево арматуры (ArmatureTree), отводы, направление потока;
// CollectFittings — сбор арматуры соединения для ПИД и гидравлики.
// ============================================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace TechScheme
{
    public class SceneConnection
    {
        private static int _idCounter = 1;
        private static int _nameCounter = 0;

        public int Id { get; set; }
        public string Name { get; set; } = "";
        public int FromId { get; set; }
        public int ToId { get; set; }

        public int FromNozzleId { get; set; } = 0;
        public int ToNozzleId { get; set; } = 0;

        public string FromPort { get; set; } = "";
        public string ToPort { get; set; } = "";

        /// <summary>v66 (п.1, фаза 2 — план XXIII (б)): маркер «рецикл-связь» — поток,
        /// возвращаемый колонной (куб→верx или орошение), рисуется пунктиром и помечается
        /// «Рецикл» в выноске/подсказке. НЕ новый объект — только признак связи (решение
        /// владельца 21:10 13.11). Сама связь считается решателем как обычная труба.</summary>
        public bool IsRecycle { get; set; } = false;

        /// <summary>v66 (п.1, фаза 2): базовый текст подсказки связи — статический (без
        /// WinForms-инстанса контрола — эталоны гоняются на Linux); живой расчёт (Q) добавляет
        /// CanvasControl.BuildConnectionTooltip. Маркер рецикла виден здесь.</summary>
        public static string BuildTooltipText(SceneConnection conn)
        {
            if (conn == null) return null;
            var parts = new List<string>();
            if (!string.IsNullOrEmpty(conn.Name)) parts.Add(conn.IsRecycle ? conn.Name + " ⟳ рецикл" : conn.Name);
            if (conn.IsRecycle) parts.Add("Рецикл колонны (куб→верx / орошение)");
            parts.Add(string.Format("Ø {0:0.##} мм · L {1:0.#} м", conn.Diameter * 1000.0, conn.Length));
            if (conn.TrackByTrace) parts.Add("длина по трассе (v55.2, реестр п.75)");
            return string.Join("\n", parts);
        }

        public bool UsesNozzles => FromNozzleId > 0 || ToNozzleId > 0;

        public double Capacity { get; set; } = 10.0;
        public Color PipeColor { get; set; } = Color.FromArgb(95, 115, 135);

        /// <summary>v47 (замечание «оформление» п.1): длина ПО ТРАССЕ с опорным масштабом.
        /// При включении запоминается опорная пиксельная длина трассы; при растяжении
        /// трассы на канве заданная длина пересчитывается ПРОПОРЦИОНАЛЬНО
        /// (L = Length · px_текущая / px_опорная). Ручной ввод длины в меню — «перебивает»:
        /// новая цифра становится опорой (опора перенормируется на текущую трассу).</summary>
        // v55.2 (Дима З1, реестр п.75): по умолчанию ВКЛ — длина должна следовать за растяжением.
        // Поле НЕ сериализуется (до п.32 ProjectMapper) — действует на все трубы.
        public bool TrackByTrace { get; set; } = true;
        /// <summary>Опорная пиксельная длина трассы на момент включения/перебития (v47).</summary>
        public double TraceRefPixels { get; set; } = 0.0;

        /// <summary>v48 (оформление п.4): «отвязка объектов» — концы связи, у которых объект
        /// удалён из схемы, фиксируются в замороженных world-координатах: связь не теряется
        /// (вместе с её настройкой: отводы, краны, ОК, свойства), а свободный конец можно
        /// перетащить на новый объект. NaN = конец живой (или ещё не отвязывался).</summary>
        public float FrozenFromX { get; set; } = 0f;
        public float FrozenFromY { get; set; } = 0f;
        public float FrozenToX { get; set; } = 0f;
        public float FrozenToY { get; set; } = 0f;

        public double HydraulicResistance { get; set; } = 0.0;
        public double AdditionalResistance { get; set; } = 0.0;
        public double Diameter { get; set; } = 0.1;
        public double Roughness { get; set; } = 2e-4;
        public double FrictionFactor { get; set; } = 0.02;
        public double Length { get; set; } = 0.0;

        /// <summary>ПАКЕТ 65, Блок 3.1 (САНКЦИЯ ДАНА): коэффициент теплопотерь ТРУБЫ,
        /// Вт/(м²·К). Дефолт 0 — ВЫКЛЮЧЕНО: существующие сцены не меняются (поведение
        /// бит-в-бит прежнее). ЗАКОН: труба остывает по профилю
        ///   T(L) = T_amb + (T_in − T_amb)·exp(−UA/(ṁ·cp)),
        ///   UA = HeatLossCoeff·A_трубы, A_трубы = π·d·L (НЕ 4.84·V^(2/3) — то аппарат).
        /// Реализуется по ячейкам R35 (TemperaturePropagator.AdvectPipe): A_ячейки = π·d·ΔL.</summary>
        public double HeatLossCoeff { get; set; } = 0.0;

        public List<ArmatureBranch> Branches { get; set; } = new List<ArmatureBranch> { new ArmatureBranch { Id = 1, FromNode = 0, ToNode = 1 } };

        public List<PipeBendPoint> BendPoints { get; set; } = new List<PipeBendPoint>();
        public bool HasBendPoints => BendPoints != null && BendPoints.Count > 0;

        public List<PipeBendPoint> SortedBendPoints(SceneObject from)
        {
            if (BendPoints == null) return new List<PipeBendPoint>();
            // v39 (ревью 9): параметр from задействован — при равном Order отводы сортируются
            // по расстоянию от начала трубы (from); раньше был мёртвым параметром.
            if (from == null) return BendPoints.OrderBy(p => p.Order).ToList();
            // v43 (аудит 2.4): физический порядок вдоль трассы — РАССТОЯНИЕ от начала трубы;
            // Order (порядок создания) — лишь tie-breaker. Раньше наоборот: отводы, добавленные
            // не по ходу трубы, ломали полилинию (длина, ζ-перегибы, рисунок канвы).
            float fx = from.X, fy = from.Y;
            return BendPoints.OrderBy(p => { double dx = p.X - fx, dy = p.Y - fy; return dx * dx + dy * dy; })
                .ThenBy(p => p.Order)
                .ToList();
        }

        public void RemoveBendPoint(PipeBendPoint point) { if (point != null) BendPoints?.Remove(point); }

        /// <summary>v55.2 (Дима З2, реестр п.76): стабильный порядок отводов — по Order (tie-breaker).
        /// При перетаскивании порядок ФИКСИРУЕТСЯ: пересортировка «по расстоянию» на каждом кадре
        /// меняла соседей тянущегося отвода — скачки/петли (CanvasControl_Add:152/1492).</summary>
        public List<PipeBendPoint> SortedBendPointsStable(SceneObject from)
        {
            if (BendPoints == null) return new List<PipeBendPoint>();
            return BendPoints.OrderBy(p => p.Order).ToList();
        }

        /// <summary>v55.2 (реестр п.76): пересортировка по дистанции от начала трубы — по завершении
        /// drag (CanvasControl.OnMouseUp). Перезаписывает Order по новой геометрии.</summary>
        public void ResortBendPointsByDistance(SceneObject from)
        {
            if (BendPoints == null || from == null) return;
            float fx = from.X, fy = from.Y;
            int ord = 0;
            foreach (var p in BendPoints.OrderBy(p => { double dx = p.X - fx, dy = p.Y - fy; return dx * dx + dy * dy; }).ThenBy(p => p.Order).ToList())
                p.Order = ord++;
        }

        public static void SyncBendPointCounters(IEnumerable<SceneConnection> connections)
        {
            _bendNameCounter = 0;
            foreach (var c in connections ?? Enumerable.Empty<SceneConnection>())
            {
                if (c?.BendPoints == null) continue;
                foreach (var b in c.BendPoints)
                {
                    if (b == null || string.IsNullOrEmpty(b.Name)) continue;
                    const string prefix = "Отвод-";
                    int n;
                    if (b.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                        int.TryParse(b.Name.Substring(prefix.Length), out n) && n > _bendNameCounter)
                    {
                        _bendNameCounter = n;
                        PipeBendPoint.SyncCounter(n);
                    }
                }
            }
        }
        private static int _bendNameCounter = 0;

        /// <summary>v75 (КП2.1-С1): двухфазный поток НА РЕБРЕ — переопределение режима:
        /// −1 = «по настройке сцены» (HydraulicsData.TwoPhasePipe), иначе 0=Выкл, 1=Расслоенный,
        /// 2=Пробковый. Приближение Lockhart-Martinelli (Chisholm-образец) — не полная модель.</summary>
        public int TwoPhaseMode { get; set; } = -1;
        /// <summary>v75 (КП2.1-С1): константа C двухфазного фактора НА РЕБРЕ — переопределение
        /// глобального значения (NaN = по режиму из настроек сцены). Приближение — см. выше.</summary>
        public double TwoPhaseC { get; set; } = double.NaN;

        public bool IsCheckValve { get; set; } = false;
        /// <summary>v45 (замечание технолога п.6): тип обратного клапана — ζ зависит от
        /// конструкции («Шаровый» — минимальное ГС, «Поворотный», «Тарельчатый»).</summary>
        public string CheckValveType { get; set; } = "Шаровый";
        public bool CheckValveReversed { get; set; } = false;
        public double CheckValveLeakageRatio { get; set; } = 0.01;

        public SceneConnection()
        {
            Id = _idCounter++;
            Name = NextName();
        }

        public static string NextName()
        {
            _nameCounter++;
            return "Труба-" + _nameCounter;
        }

        public static void SyncNameCounters(IEnumerable<SceneConnection> connections)
        {
            _nameCounter = 0;
            foreach (var c in connections)
            {
                if (string.IsNullOrEmpty(c.Name)) continue;
                const string prefix = "Труба-";
                int n;
                if (c.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                    int.TryParse(c.Name.Substring(prefix.Length), out n) && n > _nameCounter)
                {
                    _nameCounter = n;
                }
            }
        }

        public static void ResetIdCounter(int next)
        {
            if (next > _idCounter) _idCounter = next;
        }

        public bool HasFittings => Branches != null && Branches.Any(b => b != null && b.Fittings != null && b.Fittings.Count > 0);
        public int FittingsCount => Branches == null ? 0 : Branches.Sum(b => b?.Fittings?.Count ?? 0);

        /// <summary>v47: мировая позиция порта связи (единый источник с BuildNetwork).</summary>
        public static Tuple<float, float, float> PortWorldPos(SceneObject o, SceneConnection conn, bool fromSide)
        {
            if (o == null) return Tuple.Create(0f, 0f, 0f);
            int nzId = fromSide ? conn.FromNozzleId : conn.ToNozzleId;
            string port = fromSide ? conn.FromPort : conn.ToPort;
            var nz = o.Nozzles?.FirstOrDefault(n => n != null && (nzId > 0 ? n.Id == nzId : n.Name == port))
                ?? o.FindNozzleByName(port);
            if (nz == null) return Tuple.Create(o.X, o.Y, o.Elevation);
            var w = nz.GetWorldPosition(o);
            return Tuple.Create(w.Item1, w.Item2, w.Item3);
        }

        /// <summary>v47: пиксельная (X/Y канвы) длина трассы: порт → отводы → порт.
        /// Используется как «масштаб» для пересчёта заданной длины при растяжении трассы.
        /// Элевации здесь НЕ учитываются (они уже метры и входят в PipePolylineLength).</summary>
        public static double TracePathPixels(SceneObject from, SceneObject to, SceneConnection c)
        {
            if (from == null || to == null || c == null) return 0.0;
            var a = PortWorldPos(from, c, true);
            var b = PortWorldPos(to, c, false);
            double L = 0, px = a.Item1, py = a.Item2;
            var bends = c.BendPoints ?? new List<PipeBendPoint>();
            if (bends.Count > 0)
            {
                var sorted = bends.OrderBy(bp =>
                {
                    double dx = bp.X - a.Item1, dy = bp.Y - a.Item2;
                    return dx * dx + dy * dy;
                }).ThenBy(bp => bp.Order).ToList();
                foreach (var bp in sorted)
                {
                    L += Math.Sqrt((bp.X - px) * (bp.X - px) + (bp.Y - py) * (bp.Y - py));
                    px = bp.X; py = bp.Y;
                }
            }
            L += Math.Sqrt((b.Item1 - px) * (b.Item1 - px) + (b.Item2 - py) * (b.Item2 - py));
            return L;
        }

        public static List<ArmatureBranch> NormalizeBranches(List<ArmatureBranch> branches)
        {
            if (branches == null || branches.Count == 0)
                return new List<ArmatureBranch> { new ArmatureBranch { Id = 1, FromNode = 0, ToNode = 1 } };

            var result = new List<ArmatureBranch>();
            int maxId = 0;
            // v39 (ревью 1): занятые Id собираются ДО присвоений — вход [{5},{0},{6}] раньше
            // давал две ветви с Id=6 (новой и существующей): нарушался инвариант уникальности.
            var usedIds = new HashSet<int>();
            foreach (var bb in branches) if (bb != null && bb.Id > 0) usedIds.Add(bb.Id);
            if (usedIds.Count > 0) maxId = usedIds.Max();
            var perNode = new Dictionary<int, int>();
            foreach (var b in branches.Take(ArmatureBranch.MaxBranchesTotal))
            {
                if (b == null) continue;
                int outCnt;
                perNode.TryGetValue(b.FromNode, out outCnt);
                if (outCnt >= ArmatureBranch.MaxBranchesPerNode) continue;
                if (b.Id <= 0)
                {
                    // v39: свободный Id за пределами занятых
                    maxId++;
                    while (usedIds.Contains(maxId)) maxId++;
                    usedIds.Add(maxId);
                }
                var clean = new ArmatureBranch
                {
                    Id = b.Id > 0 ? b.Id : maxId,
                    FromNode = b.FromNode,
                    ToNode = b.ToNode,
                    Fittings = (b.Fittings ?? new List<ArmatureFitting>())
                        .Where(f => f != null)
                        .Take(ArmatureBranch.MaxFittingsPerBranch)
                        .Select(f => new ArmatureFitting
                        {
                            Name = string.IsNullOrWhiteSpace(f.Name) ? ArmatureFitting.NextName() : f.Name,
                            Type = f.Type,
                            Zeta = f.Zeta,
                            Open = f.Open,
                            ActualOpen = f.ActualOpen
                        }).ToList()
                };
                maxId = Math.Max(maxId, clean.Id);
                perNode[b.FromNode] = outCnt + 1;
                result.Add(clean);
            }
            if (result.Count == 0)
                result.Add(new ArmatureBranch { Id = 1, FromNode = 0, ToNode = 1 });
            return result;
        }

        public SceneConnection Clone()
        {
            var c = (SceneConnection)this.MemberwiseClone();
            // Null-safety (ревью v17 У1.2): повреждённый JSON или ручная связь могут дать null-коллекции —
            // как в SceneObject.Clone: null-список → пустой список, null-элементы фильтруются.
            c.Branches = this.Branches?.Where(b => b != null).Select(b => b.Clone()).ToList() ?? new List<ArmatureBranch>();
            c.BendPoints = this.BendPoints?.Where(p => p != null).Select(p => p.Clone()).ToList() ?? new List<PipeBendPoint>();
            return c;
        }

        /// <summary>v77 (реестр п.37): расчётная длина по трассе после растяжения трассы.
        /// Масштаб откалиброван (scale > 0) — длина = пиксели × масштаб (глобально согласована);
        /// не откалиброван — прежняя семантика v47: пропорция от индивидуальной опоры
        /// (L = lengthBefore × pxNow / pxRef; опора пуста — длина не меняется).</summary>
        public static double TraceLengthAfterStretch(double lengthBefore, double pxRef, double pxNow, double? scale)
        {
            if (pxNow <= 1e-6) return lengthBefore;
            if (scale.HasValue && scale.Value > 1e-9) return pxNow * scale.Value;
            if (pxRef > 1e-6) return lengthBefore * (pxNow / pxRef);
            return lengthBefore;
        }

        /// <summary>Собрать плоский список арматур трубы с глобальными индексами и подписями
        /// (ревью v18 У1.1): единый код для UI (ComboBox ПИД) и тестов. Null-безопасно.</summary>
        public static List<(int globalIdx, string label)> CollectFittings(SceneConnection conn)
        {
            var result = new List<(int globalIdx, string label)>();
            if (conn?.Branches == null) return result;
            int gIdx = 0;
            foreach (var br in conn.Branches)
            {
                if (br?.Fittings == null) continue;
                foreach (var f in br.Fittings)
                {
                    if (f == null) continue;
                    result.Add((gIdx, $"{f.Name} ({f.Open * 100:0.#}%)"));
                    gIdx++;
                }
            }
            return result;
        }
    }
}



