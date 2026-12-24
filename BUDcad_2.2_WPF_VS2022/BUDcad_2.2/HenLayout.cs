

// ============================================================================
// Сп1 (TASK_5/TASK_6): ЕДИНЫЙ HEN LAYOUT-ДВИЖОК СЕТЧАТОЙ ДИАГРАММЫ.
// Вся геометрия сетчатой вычисляется здесь ОДИН раз, в МИРОВЫХ единицах,
// чистой функцией HenLayoutBuilder.Build(PinchDesign, PinchResult) — без GDI,
// без времени и без случайности. Paint-обработчики только строят трансформу
// (HenTransforms) и вызывают HenGridRenderer; никакой геометрии в Paint.
//
// МИРОВЫЕ ЕДИНИЦЫ:
//   X — накопленная тепловая нагрузка, кВт (Р-17): 0 = начало области сети;
//       области «над пинчем» и «под пинчем» имеют раздельные оси, обе от 0;
//   Y — индекс полосы (0 = верхняя полоса области «над пинчем»); за линией
//       пинча — зазор в одну полосу; слева/справа — зоны подписей и температур.
// Подписи — часть модели: у каждой мировой прямоугольник; коллизии решаются
// в layout-проходе (ResolveCollisions), Paint текст не измеряет (Р-17/TASK_5).
// ============================================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Text;

namespace TechScheme
{
    /// <summary>Как построена ось X: накопленная нагрузка по аппаратам либо порядковый fallback.</summary>
    public enum HenAxisMode { AccumulatedByMatches, OrdinalFallback }

    /// <summary>Фиксированный набор шрифтов сетчатой (детерминизм метрик и эталонов).</summary>
    public enum HenFontId { LaneBold, Small, Title, Legend }

    /// <summary>Вид подписи (цвет и место в модели).</summary>
    public enum HenLabelKind { LaneName, LaneTemps, ApparatusDuty, Pinch, Utility, Title, Legend, Axis }

    /// <summary>Мировой прямоугольник: X — кВт, Y — индексы полос.</summary>
    public readonly struct HenRect
    {
        public readonly double X, Y, W, H;
        public HenRect(double x, double y, double w, double h) { X = x; Y = y; W = w; H = h; }
    }

    /// <summary>Модель сетчатой диаграммы в мировых единицах; вычисляется ОДИН раз из PinchDesign.</summary>
    public class HenLayoutModel
    {
        public bool Valid;
        public string Error = "";
        /// <summary>Как построена ось X (подпись оси + golden-эталоны).</summary>
        public HenAxisMode AxisMode = HenAxisMode.AccumulatedByMatches;
        public double DTmin;                       // °C
        public double PinchHot, PinchCold;          // °C; NaN = пороговая задача (пинча нет)
        public bool HasPinch { get { return !double.IsNaN(PinchHot) && !double.IsNaN(PinchCold); } }
        public double PinchY;                       // мировой Y линии пинча (между областями); NaN = нет линии
        public double TotalDutyKW;                  // длина оси X (кВт) самой длинной области
        public readonly List<HenLaneRow> Lanes = new List<HenLaneRow>();            // порядок = d.Lanes
        public readonly List<HenApparatus> Apparatuses = new List<HenApparatus>(); // порядок = d.Exchangers
        public readonly List<HenUtility> Utilities = new List<HenUtility>();
        public readonly List<HenLabel> Labels = new List<HenLabel>();              // подписи с МИРОВЫМИ прямоугольниками
        public readonly List<string> Warnings = new List<string>();                // предупреждения layout-прохода
        public HenRect Bounds;                      // мировой охват (включая зоны подписей) — для fit-трансформы
    }

    /// <summary>Полоса (ветвь потока) на своей строке; Band — прямоугольник в мире.</summary>
    public class HenLaneRow
    {
        public int BranchId;                        // ключ связи с PinchDesign.Lanes/BranchLabels
        public string Label = "";
        public bool IsHot, Above;
        public double TFrom, TTo;                   // °C — как PinchLane
        public double Y;                            // центр полосы (мировая Y)
        public HenRect Band;                        // прямоугольник полосы (мир)
        public double DutyKW = double.NaN;          // полная нагрузка ветви, кВт (NaN = не выводится)
        public double MatchedKW;                    // покрытая аппаратами, кВт
        public double ResidualKW;                   // недобор (доля утилиты), кВт
    }

    /// <summary>Аппарат на пересечении горячей и холодной ветвей; интервал [X0; X1] на накопленной оси.</summary>
    public class HenApparatus
    {
        public int Index;                           // номер в d.Exchangers своей области
        public bool AbovePinch;
        public double X0, X1;                       // накопленная нагрузка: [X0; X1], кВт
        public double DutyKW;
        public int HotBranchId, ColdBranchId;
        public double YHot, YCold;                  // центры полос (мир); NaN = ветвь не найдена
        public double ThIn, ThOut, TcIn, TcOut;      // °C — для подписи аппарата
    }

    /// <summary>Утилита: достройка полосы ветви либо служебная полоса у края области.</summary>
    public class HenUtility
    {
        public bool IsHot;
        public double DutyKW;
        public string Region = "";
        public int LaneBranchId = -1;                // ветвь достройки; -1 = служебная полоса у края области
        public HenRect Band;                        // прямоугольник достройки (мир)
    }

    /// <summary>Подпись с МИРОВЫМ прямоугольником; коллизии решены в layout-проходе.</summary>
    public class HenLabel
    {
        public HenLabelKind Kind;
        public string Text = "";
        public HenFontId Font;
        public bool Plaque;                         // фоновая плашка
        public bool Hot;                            // LaneName/Utility: тёплая (горячий поток/утилита) или холодная
        public HenRect Rect;
    }

    /// <summary>
    /// Единственная точка построения модели. Чистая функция: результат детерминирован
    /// на любой платформе (без GDI, времени и случайности). Вызывается при изменении
    /// PinchDesign (DoDesign/DoOptimize/открытие окна/отчёт) и кэшируется.
    /// КОНТРАКТ ОСИ (Р-17): накопленная нагрузка считается по порядку списка
    /// PinchDesign.Exchangers (= порядок синтеза). Сортировать Exchangers НЕЛЬЗЯ —
    /// на этом порядке стоит ось X сетчатой; контролируется golden-эталонами.
    /// </summary>
    public static class HenLayoutBuilder
    {
        /// <summary>Допуск сверки остатков ветвей с нагрузкой утилиты, кВт.</summary>
        public const double UtilityTolKW = 0.01;

        public static HenLayoutModel Build(PinchDesign design, PinchResult result)
        {
            var m = new HenLayoutModel();
            if (design == null || !design.Valid)
            {
                m.Error = "сеть не построена (сначала таргетинг, затем «Синтезировать сеть»)";
                return m;
            }
            m.Valid = true;
            m.DTmin = design.DTmin;
            m.PinchHot = result == null ? double.NaN : result.PinchHot;
            m.PinchCold = result == null ? double.NaN : result.PinchCold;
            if (double.IsNaN(m.PinchHot) || double.IsNaN(m.PinchCold)) { m.PinchHot = double.NaN; m.PinchCold = double.NaN; }

            // Проходы в фиксированном порядке (эскиз Сп1, листинг 3.2):
            BuildLanes(m, design);                                  // 1: полосы, Y, линия пинча
            double[] axisEnd = AccumulateAxis(m, design);           // 2: накопленная ось X (Р-17)
            PlaceUtilities(m, design, axisEnd);                     // 3: утилиты по остаткам ветвей
            double axisMax = Math.Max(axisEnd[0], axisEnd[1]);
            if (axisMax <= 1e-9) { axisMax = 1.0; m.Warnings.Add("пустая ось нагрузки — масштаб по 1 кВт"); }
            m.TotalDutyKW = axisMax;
            BuildLabels(m, axisMax);                                // 4: подписи с мировыми прямоугольниками
            ResolveCollisions(m);                                   // 5: коллизии — только здесь, не в Paint
            FinishBounds(m, axisMax);                               // 6: Bounds для fit-трансформы
            return m;
        }

        // 1. Полосы по областям в порядке d.Lanes; над пинчем — сверху (Y = 0..a-1),
        //    зазор в одну полосу, линия пинча на Y = a + 0.5, под пинчем — ниже (Y = a+1..).
        private static void BuildLanes(HenLayoutModel m, PinchDesign design)
        {
            int aboveCount = design.Lanes.Count(l => l.Above);
            int ai = 0, bi = 0;
            foreach (var lane in design.Lanes)
            {
                var row = new HenLaneRow
                {
                    BranchId = lane.BranchId,
                    Label = string.IsNullOrEmpty(lane.Label)
                        ? "ветвь " + lane.BranchId.ToString(CultureInfo.InvariantCulture)
                        : lane.Label,
                    IsHot = lane.IsHot,
                    Above = lane.Above,
                    TFrom = lane.TFrom,
                    TTo = lane.TTo,
                };
                row.Y = lane.Above ? ai++ : aboveCount + 1 + (bi++);
                m.Lanes.Add(row);
            }
            m.PinchY = m.HasPinch ? aboveCount + 0.5 : double.NaN;
        }

        // 2. Ось X — накопленная тепловая нагрузка (Р-17): X0 аппарата = сумма DutyKW
        //    всех аппаратов той же области, стоящих в d.Exchangers раньше; аппарат
        //    занимает непересекающийся интервал [X0; X0+DutyKW] — коннектор строго
        //    вертикален на обоих концах. Полоса ветви охватывает интервалы её аппаратов.
        //    В области нет аппаратов → порядковые плитки (HenAxisMode.OrdinalFallback).
        private static double[] AccumulateAxis(HenLayoutModel m, PinchDesign design)
        {
            double[] axisEnd = { 0.0, 0.0 };                 // [над пинчем, под пинчем]
            double[] x = { 0.0, 0.0 };
            int[] ord = { 0, 0 };
            foreach (var ex in design.Exchangers)
            {
                int r = ex.AbovePinch ? 0 : 1;
                double duty = ex.DutyKW;
                if (double.IsNaN(duty) || duty <= 0)
                {
                    m.Warnings.Add(string.Format(CultureInfo.InvariantCulture,
                        "аппарат {0} — {1}: нагрузка {2:0.###} кВт — кламп 0, ось не двигает",
                        ex.HotLabel ?? "?", ex.ColdLabel ?? "?", duty));
                    continue;
                }
                var a = new HenApparatus
                {
                    Index = ord[r]++,
                    AbovePinch = ex.AbovePinch,
                    X0 = x[r],
                    X1 = x[r] + duty,
                    DutyKW = duty,
                    HotBranchId = ex.HotBranchId,
                    ColdBranchId = ex.ColdBranchId,
                    ThIn = ex.ThIn, ThOut = ex.ThOut, TcIn = ex.TcIn, TcOut = ex.TcOut,
                };
                x[r] = a.X1;
                if (x[r] > axisEnd[r]) axisEnd[r] = x[r];
                m.Apparatuses.Add(a);
            }

            // Y-центры аппаратов + суммы покрытий по ветвям
            foreach (var a in m.Apparatuses)
            {
                var hot = m.Lanes.FirstOrDefault(l => l.BranchId == a.HotBranchId);
                var cold = m.Lanes.FirstOrDefault(l => l.BranchId == a.ColdBranchId);
                if (hot == null || cold == null)
                {
                    a.YHot = double.NaN; a.YCold = double.NaN;
                    m.Warnings.Add(string.Format(CultureInfo.InvariantCulture,
                        "аппарат №{0}: нет полосы ветви ({1}/{2}) — не рисуется",
                        a.Index + 1, a.HotBranchId, a.ColdBranchId));
                    continue;
                }
                a.YHot = hot.Y; a.YCold = cold.Y;
                hot.MatchedKW += a.DutyKW;
                cold.MatchedKW += a.DutyKW;
            }

            // Полосы: Band = охват интервалов её аппаратов; CP ветви выводится из её
            // аппарата (Q/ΔT, константа ветви) → полная нагрузка = CP × |TFrom − TTo|.
            foreach (var lane in m.Lanes)
            {
                int r = lane.Above ? 0 : 1;
                double x0 = double.PositiveInfinity, x1 = double.NegativeInfinity;
                foreach (var a in m.Apparatuses)
                    if (a.HotBranchId == lane.BranchId || a.ColdBranchId == lane.BranchId)
                    {
                        if (a.X0 < x0) x0 = a.X0;
                        if (a.X1 > x1) x1 = a.X1;
                    }
                if (x0 == double.PositiveInfinity)
                {
                    // Без аппаратов CP не выводится → порядковая плитка 1 кВт в конце оси области
                    lane.Band = new HenRect(axisEnd[r], lane.Y - 0.5, 1.0, 1.0);
                    axisEnd[r] += 1.0;
                    lane.DutyKW = 0.0; lane.MatchedKW = 0.0; lane.ResidualKW = 0.0;
                    m.Warnings.Add((lane.Above ? "над" : "под") + " пинчем: полоса «" + lane.Label
                        + "» без аппаратов — порядковая плитка");
                    continue;
                }
                lane.Band = new HenRect(x0, lane.Y - 0.5, Math.Max(x1 - x0, 1e-6), 1.0);
                double cp = DeriveCp(lane, m.Apparatuses);
                lane.DutyKW = double.IsNaN(cp) ? double.NaN : cp * Math.Abs(lane.TFrom - lane.TTo);
                lane.ResidualKW = double.IsNaN(lane.DutyKW) ? 0.0 : Math.Max(0.0, lane.DutyKW - lane.MatchedKW);
            }

            // Режим оси: область с полосами, но без аппаратов → порядковый fallback
            m.AxisMode = HenAxisMode.AccumulatedByMatches;
            for (int r = 0; r < 2; r++)
                if (m.Lanes.Any(l => (l.Above ? 0 : 1) == r) && m.Apparatuses.All(a => (a.AbovePinch ? 0 : 1) != r))
                    m.AxisMode = HenAxisMode.OrdinalFallback;
            return axisEnd;
        }

        // CP ветви из её аппарата: Q / (ThIn − ThOut) для горячей, Q / (TcOut − TcIn) для холодной.
        private static double DeriveCp(HenLaneRow lane, List<HenApparatus> apparatuses)
        {
            foreach (var a in apparatuses)
            {
                if (a.HotBranchId == lane.BranchId)
                {
                    double dt = a.ThIn - a.ThOut;
                    if (dt > 1e-9) return a.DutyKW / dt;
                }
                if (a.ColdBranchId == lane.BranchId)
                {
                    double dt = a.TcOut - a.TcIn;
                    if (dt > 1e-9) return a.DutyKW / dt;
                }
            }
            return double.NaN;
        }

        // 3. Утилиты: горячая достраивает холодные ветви области, холодная — горячие
        //    (физика потока тепла). Доля = остаток ветви (DutyKW − MatchedKW); сумма
        //    сверяется с DutyKW утилиты: больше — пропорциональный кламп (предупреждение),
        //    меньше — добивка последней по порядку ветви с остатком. Ветвей с остатком
        //    нет — служебная полоса у края области (LaneBranchId = -1).
        private static void PlaceUtilities(HenLayoutModel m, PinchDesign design, double[] axisEnd)
        {
            foreach (var u in design.Utilities)
            {
                if (u == null || double.IsNaN(u.DutyKW) || u.DutyKW <= 0) continue;
                bool above = u.Region == "Над пинчем";
                int r = above ? 0 : 1;
                var regionLanes = m.Lanes.Where(l => l.Above == above).ToList();
                var served = m.Lanes.Where(l => l.Above == above && l.IsHot != u.IsHot
                                                && !double.IsNaN(l.DutyKW)).ToList();
                var shares = new List<double>();
                double total = 0.0;
                foreach (var l in served) { double res = Math.Max(0.0, l.ResidualKW); shares.Add(res); total += res; }

                if (total <= 1e-9)
                {
                    // Служебная полоса у края области: над пинчем — выше полос, под — ниже
                    double yEdge = regionLanes.Count == 0
                        ? (above ? -1.0 : 1.0)
                        : (above ? regionLanes.Min(l => l.Y) - 1.0 : regionLanes.Max(l => l.Y) + 1.0);
                    m.Utilities.Add(new HenUtility
                    {
                        IsHot = u.IsHot, DutyKW = u.DutyKW, Region = u.Region, LaneBranchId = -1,
                        Band = new HenRect(0.0, yEdge - 0.5, u.DutyKW, 1.0),
                    });
                    if (u.DutyKW > axisEnd[r]) axisEnd[r] = u.DutyKW;
                    continue;
                }

                double tol = Math.Max(UtilityTolKW, 0.001 * Math.Max(1.0, u.DutyKW));
                if (total > u.DutyKW + tol)
                {
                    double k = u.DutyKW / total;
                    for (int i = 0; i < shares.Count; i++) shares[i] *= k;
                    m.Warnings.Add(string.Format(CultureInfo.InvariantCulture,
                        "{0}: утилита {1:0.#} кВт < суммы остатков ветвей {2:0.#} кВт — пропорциональный кламп",
                        u.Region, u.DutyKW, total));
                }
                else if (total < u.DutyKW - tol)
                {
                    int last = -1;
                    for (int i = 0; i < shares.Count; i++) if (shares[i] > 1e-9) last = i;
                    if (last >= 0) shares[last] += u.DutyKW - total;
                    m.Warnings.Add(string.Format(CultureInfo.InvariantCulture,
                        "{0}: утилита {1:0.#} кВт > суммы остатков ветвей {2:0.#} кВт — добивка последней ветви",
                        u.Region, u.DutyKW, total));
                }

                for (int i = 0; i < served.Count; i++)
                {
                    if (shares[i] <= 1e-9) continue;
                    var l = served[i];
                    double bx = l.Band.X + l.Band.W;      // достройка — продолжение полосы вправо
                    m.Utilities.Add(new HenUtility
                    {
                        IsHot = u.IsHot, DutyKW = shares[i], Region = u.Region, LaneBranchId = l.BranchId,
                        Band = new HenRect(bx, l.Y - 0.5, shares[i], 1.0),
                    });
                    if (bx + shares[i] > axisEnd[r]) axisEnd[r] = bx + shares[i];
                }
            }
        }

        // 4. Подписи: якорь в мире + размер из HenTextMetrics (эталонные px → мировые
        //    единицы через эталонную трансформу: px/pxPerKW и px/RowPx). Порядок списка
        //    фиксирован: заголовок, пинч, имена полос, температуры, подписи аппаратов,
        //    подписи утилит, легенда, подпись оси.
        private static void BuildLabels(HenLayoutModel m, double axisMax)
        {
            var o = HenViewOptions.Default;
            double plotRef = Math.Max(1f, o.RefWidth - o.LeftMargin - o.RightMargin);   // 870 px
            double pxPerKW = plotRef / axisMax;                        // px эталонного холста на 1 кВт
            double kW(double px) { return px / pxPerKW; }              // эталонные px → мировые кВт
            double row(double px) { return px / o.RowPx; }             // эталонные px → мировые строки
            double lastY = m.Lanes.Count == 0 ? 0.5 : m.Lanes.Max(l => l.Y);

            m.Labels.Add(new HenLabel
            {
                Kind = HenLabelKind.Title,
                Text = "Сетчатая диаграмма сети теплообменников — BUDcad 2.2 (пинч-анализ)",
                Font = HenFontId.Title,
                Rect = RectAt(HenFontId.Title,
                    "Сетчатая диаграмма сети теплообменников — BUDcad 2.2 (пинч-анализ)",
                    axisMax * 0.5, -1.5, kW, row),
            });

            if (!double.IsNaN(m.PinchY))
            {
                string pt = m.HasPinch
                    ? string.Format(CultureInfo.InvariantCulture,
                        "Пинч: гор. {0:0.#}°C / хол. {1:0.#}°C (ΔTmin = {2:0.#} °C)", m.PinchHot, m.PinchCold, m.DTmin)
                    : "Пинч: нет (пороговая задача)";
                m.Labels.Add(new HenLabel
                {
                    Kind = HenLabelKind.Pinch,
                    Text = pt,
                    Font = HenFontId.Small,
                    Rect = RectAt(HenFontId.Small, pt, axisMax * 0.5, m.PinchY + 0.28, kW, row),
                });
            }

            foreach (var lane in m.Lanes)
            {
                m.Labels.Add(new HenLabel
                {
                    Kind = HenLabelKind.LaneName,
                    Text = lane.Label,
                    Font = HenFontId.LaneBold,
                    Hot = lane.IsHot,
                    Rect = RectAt(HenFontId.LaneBold, lane.Label,
                        -axisMax * o.LeftMargin / plotRef + kW(6.0), lane.Y, kW, row, clampWidth: kW(o.LeftMargin - 16.0)),
                });
                string temps = string.Format(CultureInfo.InvariantCulture, "{0:0.#} → {1:0.#} °C", lane.TFrom, lane.TTo);
                m.Labels.Add(new HenLabel
                {
                    Kind = HenLabelKind.LaneTemps,
                    Text = temps,
                    Font = HenFontId.Small,
                    Rect = RectAt(HenFontId.Small, temps,
                        axisMax + kW(10.0), lane.Y, kW, row, clampWidth: kW(o.RightMargin - 12.0)),
                });
            }

            foreach (var a in m.Apparatuses)
            {
                if (double.IsNaN(a.YHot) || double.IsNaN(a.YCold)) continue;
                string duty = string.Format(CultureInfo.InvariantCulture, "{0:0.#} кВт", a.DutyKW);
                var sz = HenTextMetrics.MeasureEm(duty, HenFontId.Small);
                double yMid = Math.Abs(a.YCold - a.YHot) < row(sz.Height) + row(6.0)
                    ? Math.Max(a.YHot, a.YCold) + 0.35        // полосы рядом — подпись под нижним кружком
                    : (a.YHot + a.YCold) / 2.0;
                m.Labels.Add(new HenLabel
                {
                    Kind = HenLabelKind.ApparatusDuty,
                    Text = duty,
                    Font = HenFontId.Small,
                    Plaque = true,
                    Rect = new HenRect(a.X1 + kW(12.0), yMid - row(sz.Height) / 2.0, kW(sz.Width + 10.0), row(sz.Height + 4.0)),
                });
            }

            foreach (var u in m.Utilities)
            {
                string ut = string.Format(CultureInfo.InvariantCulture, "{0} утилита: {1:0.#} кВт",
                    u.IsHot ? "гор." : "хол.", u.DutyKW);
                double yCenter = u.Band.Y + 0.5;
                m.Labels.Add(new HenLabel
                {
                    Kind = HenLabelKind.Utility,
                    Text = ut,
                    Font = HenFontId.Small,
                    Hot = u.IsHot,
                    Rect = RectAt(HenFontId.Small, ut, u.Band.X + u.Band.W + kW(6.0), yCenter, kW, row),
                });
            }

            m.Labels.Add(new HenLabel
            {
                Kind = HenLabelKind.Axis,
                Text = m.AxisMode == HenAxisMode.AccumulatedByMatches
                    ? "Накопленная тепловая нагрузка, кВт"
                    : "Порядковая ось (в области нет аппаратов)",
                Font = HenFontId.Small,
                Rect = RectAt(HenFontId.Small,
                    m.AxisMode == HenAxisMode.AccumulatedByMatches
                        ? "Накопленная тепловая нагрузка, кВт"
                        : "Порядковая ось (в области нет аппаратов)",
                    axisMax * 0.5, lastY + 0.9, kW, row),
            });

            string legend = "Горячие — оранжевое, холодные — голубое; кружки — теплообменники (подпись — нагрузка, кВт); стрелки — утилиты; пунктир — пинч.";
            m.Labels.Add(new HenLabel
            {
                Kind = HenLabelKind.Legend,
                Text = legend,
                Font = HenFontId.Legend,
                Rect = RectAt(HenFontId.Legend, legend, axisMax * 0.5, lastY + 1.55, kW, row),
            });
        }

        // Мировой прямоугольник подписи с центром в якоре (cx по X, cy по Y);
        // clampWidth — максимум ширины (зона подписей), чтобы текст не вылезал из зоны.
        private static HenRect RectAt(HenFontId font, string text,
            double cx, double cy, Func<double, double> kW, Func<double, double> row, double clampWidth = 0.0)
        {
            var sz = HenTextMetrics.MeasureEm(text, font);
            double w = kW(sz.Width), h = row(sz.Height);
            if (clampWidth > 0.0 && w > clampWidth) w = clampWidth;
            return new HenRect(cx - w / 2.0, cy - h / 2.0, w, h);
        }

        // 5. Коллизии подписей решаются ТОЛЬКО здесь — в мировых единицах, не в Paint.
        //    Непересечение в мире сохраняется на любой канве и при любом зуме
        //    (трансформация монотонна по каждой оси с положительными коэффициентами).
        //    Порядок обхода фиксирован: более поздняя ПОДВИЖНАЯ подпись (аппарат/
        //    утилита/пинч) при пересечении сдвигается вниз на 0,25 полосы; до 8 итераций.
        private static void ResolveCollisions(HenLayoutModel m)
        {
            for (int round = 0; round < 8; round++)
            {
                bool moved = false;
                for (int j = 1; j < m.Labels.Count; j++)
                {
                    var b = m.Labels[j];
                    if (b.Kind != HenLabelKind.ApparatusDuty && b.Kind != HenLabelKind.Utility && b.Kind != HenLabelKind.Pinch)
                        continue;
                    for (int i = 0; i < j; i++)
                    {
                        if (!Intersects(m.Labels[i].Rect, b.Rect)) continue;
                        b.Rect = new HenRect(b.Rect.X, b.Rect.Y + 0.25, b.Rect.W, b.Rect.H);
                        moved = true;
                        break;
                    }
                }
                if (!moved) break;
            }
        }

        private static bool Intersects(HenRect a, HenRect b)
        {
            return a.X < b.X + b.W && b.X < a.X + a.W && a.Y < b.Y + b.H && b.Y < a.Y + a.H;
        }

        // 6. Мировой охват: зоны подписей слева/справа, заголовок сверху, легенда и
        //    подпись оси снизу; плюс все фактические прямоугольники (защита от вылезания).
        private static void FinishBounds(HenLayoutModel m, double axisMax)
        {
            var o = HenViewOptions.Default;
            double plotRef = Math.Max(1f, o.RefWidth - o.LeftMargin - o.RightMargin);
            double zl = axisMax * o.LeftMargin / plotRef, zr = axisMax * o.RightMargin / plotRef;
            double lastY = m.Lanes.Count == 0 ? 0.5 : m.Lanes.Max(l => l.Y);
            double minX = -zl, maxX = axisMax + zr, minY = -2.0, maxY = lastY + 2.0;
            foreach (var l in m.Lanes)
            {
                if (l.Band.X < minX) minX = l.Band.X;
                if (l.Band.X + l.Band.W > maxX) maxX = l.Band.X + l.Band.W;
            }
            foreach (var u in m.Utilities)
            {
                if (u.Band.X < minX) minX = u.Band.X;
                if (u.Band.X + u.Band.W > maxX) maxX = u.Band.X + u.Band.W;
            }
            foreach (var lab in m.Labels)
            {
                if (lab.Rect.X < minX) minX = lab.Rect.X;
                if (lab.Rect.X + lab.Rect.W > maxX) maxX = lab.Rect.X + lab.Rect.W;
                if (lab.Rect.Y < minY) minY = lab.Rect.Y;
                if (lab.Rect.Y + lab.Rect.H > maxY) maxY = lab.Rect.Y + lab.Rect.H;
            }
            m.Bounds = new HenRect(minX, minY, Math.Max(maxX - minX, 1e-6), Math.Max(maxY - minY, 1e-6));
        }
    }

    /// <summary>
    /// ЕДИНСТВЕННЫЙ переход мир→канва. Никто, кроме трансформы, не умножает на масштаб:
    /// и окно PinchGridWindow, и вкладка «Сеть», и отчётный растр, и golden-эталоны
    /// проходят только через эти коэффициенты.
    /// </summary>
    public readonly struct HenTransform
    {
        public readonly double PixelsPerKW;      // px по X на 1 кВт мира
        public readonly double PixelsPerLane;    // px по Y на 1 единицу Y мира
        public readonly double ScreenX0;         // px мирового X = 0
        public readonly double ScreenY0;         // px мирового Y = 0
        public readonly float Zoom;              // применённый зум (1.0 — fit без зума)

        public HenTransform(double pxPerKW, double pxPerLane, double screenX0, double screenY0, float zoom)
        {
            PixelsPerKW = pxPerKW; PixelsPerLane = pxPerLane;
            ScreenX0 = screenX0; ScreenY0 = screenY0; Zoom = zoom;
        }

        public float ToScreenX(double x) { return (float)(ScreenX0 + x * PixelsPerKW); }
        public float ToScreenY(double y) { return (float)(ScreenY0 + y * PixelsPerLane); }
        public RectangleF ToScreen(HenRect r)
        {
            return RectangleF.FromLTRB(ToScreenX(r.X), ToScreenY(r.Y), ToScreenX(r.X + r.W), ToScreenY(r.Y + r.H));
        }
        /// <summary>Мировая точка под курсором (якорь зума) — обратный переход.</summary>
        public double WorldXFromScreen(float px) { return (px - ScreenX0) / PixelsPerKW; }
        public double WorldYFromScreen(float py) { return (py - ScreenY0) / PixelsPerLane; }
    }

    /// <summary>Фабрика трансформ: fit, окно (зум+пан), эталонная (golden-эталоны, layout-подписи).</summary>
    public static class HenTransforms
    {
        /// <summary>Весь Bounds модели (включая зоны подписей) — в канву; зум 1.0.</summary>
        public static HenTransform Fit(HenLayoutModel m, RectangleF canvasPx, HenViewOptions o)
        {
            if (m == null || !m.Valid || canvasPx.Width <= 0 || canvasPx.Height <= 0)
                return new HenTransform(1.0, 1.0, canvasPx.Left, canvasPx.Top, 1.0f);
            double sx = canvasPx.Width / Math.Max(1e-9, m.Bounds.W);
            double sy = canvasPx.Height / Math.Max(1e-9, m.Bounds.H);
            return new HenTransform(sx, sy, canvasPx.Left - m.Bounds.X * sx, canvasPx.Top - m.Bounds.Y * sy, 1.0f);
        }

        /// <summary>Fit × зум (вокруг центра канвы) + пан. Формулы зума — перенос SetZoom r42:
        /// мировая точка под курсором сохраняется (диапазон зума 0,3–3,5 задаёт окно).</summary>
        public static HenTransform Window(HenLayoutModel m, RectangleF canvasPx, HenViewOptions o,
            float zoom, double panX, double panY)
        {
            var fit = Fit(m, canvasPx, o);
            if (Math.Abs(zoom - 1.0f) < 1e-9f && panX == 0.0 && panY == 0.0) return fit;
            float ccx = canvasPx.Left + canvasPx.Width / 2f, ccy = canvasPx.Top + canvasPx.Height / 2f;
            return new HenTransform(
                fit.PixelsPerKW * zoom, fit.PixelsPerLane * zoom,
                ccx + (fit.ScreenX0 - ccx) * zoom + panX,
                ccy + (fit.ScreenY0 - ccy) * zoom + panY,
                zoom);
        }

        /// <summary>Эталонная трансформа: фиксированный холст 1180×720, зум 1 — для
        /// layout-подписей (размеры зон) и golden-эталонов (детерминированный рендер).</summary>
        public static HenTransform Reference(HenLayoutModel m)
        {
            var o = HenViewOptions.Default;
            return Fit(m, new RectangleF(0, 0, o.RefWidth, o.RefHeight), o);
        }
    }

    /// <summary>Бывшие константы PinchGridWindow — теперь данные (значения r42 сохранены).</summary>
    public sealed class HenViewOptions
    {
        public float LeftMargin = 170f;      // зона подписей потоков, px эталонного холста
        public float RightMargin = 140f;     // зона температур, px
        public float TopMargin = 92f;        // заголовок, px
        public float BottomMargin = 70f;     // легенда + подпись оси, px
        public float LaneHeight = 34f;       // высота полосы, px
        public float LaneGap = 12f;          // зазор между полосами, px
        /// <summary>px на мировую единицу Y (строку полос) эталонного холста: 46 px.</summary>
        public float RowPx { get { return LaneHeight + LaneGap; } }
        public int RefWidth = 1180;         // эталонный холст (зоны подписей, golden-эталоны)
        public int RefHeight = 720;
        public static readonly HenViewOptions Default = new HenViewOptions();
    }

    /// <summary>
    /// Детерминированное измерение текста БЕЗ GDI (кроссплатформенно: Windows и Linux-
    /// песочница). Классы символов — em-доли шрифта Segoe UI: узкие (i l I . , : ; | !)
    /// 0.30; широкие (m w W М Ш — –) 0.90; пробел 0.34; цифры и кириллица 0.62;
    /// прочая латиница 0.60. Высота строки 1.25 em; em(px) = pt × 96/72; запас 6% на плашку.
    /// </summary>
    public static class HenTextMetrics
    {
        public const float PlaqueK = 1.06f;

        public static float FontPt(HenFontId font)
        {
            switch (font)
            {
                case HenFontId.LaneBold: return 9f;
                case HenFontId.Title: return 13f;
                default: return 8.5f;        // Small, Legend
            }
        }

        public static bool IsBold(HenFontId font)
        {
            return font == HenFontId.LaneBold || font == HenFontId.Title;
        }

        public static SizeF MeasureEm(string text, HenFontId font)
        {
            float em = FontPt(font) * 96f / 72f;
            double w = 0.0;
            if (!string.IsNullOrEmpty(text))
                foreach (char c in text) w += CharEm(c);
            return new SizeF((float)(w * em * PlaqueK + 2f), (float)(1.25 * em + 2f));
        }

        private static double CharEm(char c)
        {
            if (c == ' ') return 0.34;
            if (c == '—' || c == '–') return 0.90;
            if ("iIl.,:;'|!".IndexOf(c) >= 0) return 0.30;
            if ("mwMWмМшШ".IndexOf(c) >= 0) return 0.90;
            if (c >= '0' && c <= '9') return 0.62;
            if (c >= '\u0400' && c <= '\u04FF') return 0.62;  // кириллица
            return 0.60;
        }
    }

    /// <summary>Тёмная/светлая темы сетчатой: константы PinchStudio + палитра отчёта v38 —
    /// единый источник цветов для окна, вкладки, отчётного растра и golden-эталонов.</summary>
    public static class HenPalette
    {
        public static Color Back(bool dark) { return dark ? Color.FromArgb(24, 27, 34) : Color.White; }
        public static Color HotLaneFill { get { return Color.FromArgb(70, 230, 96, 44); } }
        public static Color HotLaneBorder { get { return Color.FromArgb(255, 230, 96, 44); } }
        public static Color ColdLaneFill { get { return Color.FromArgb(70, 46, 170, 200); } }
        public static Color ColdLaneBorder { get { return Color.FromArgb(255, 46, 170, 200); } }
        public static Color LaneName(bool dark, bool isHot)
        {
            return isHot
                ? (dark ? Color.FromArgb(255, 214, 178) : Color.FromArgb(140, 60, 20))
                : (dark ? Color.FromArgb(190, 232, 248) : Color.FromArgb(20, 80, 130));
        }
        public static Color LaneTemps(bool dark) { return dark ? Color.FromArgb(185, 195, 205) : Color.FromArgb(40, 46, 56); }
        public static Color TitleText(bool dark) { return dark ? Color.White : Color.Black; }
        public static Color PinchLine { get { return Color.FromArgb(255, 205, 90); } }
        public static Color PinchText(bool dark) { return dark ? Color.FromArgb(255, 205, 90) : Color.FromArgb(180, 120, 20); }
        public static Color Connector(bool dark) { return dark ? Color.FromArgb(235, 238, 245) : Color.FromArgb(60, 64, 72); }
        public static Color DutyText(bool dark) { return dark ? Color.White : Color.FromArgb(40, 46, 56); }
        public static Color DutyPlaque { get { return Color.FromArgb(200, 40, 44, 52); } }
        public static Color LegendText(bool dark) { return dark ? Color.FromArgb(140, 150, 160) : Color.FromArgb(70, 76, 88); }
        public static Color UtilityHot { get { return Color.FromArgb(230, 96, 44); } }
        public static Color UtilityCold { get { return Color.FromArgb(46, 170, 200); } }
    }

    /// <summary>
    /// ЕДИНСТВЕННЫЙ рендерер сетчатой. На входе готовая модель + трансформа — внутри нет
    /// ни геометрии сцены, ни измерения текста. Промежуточное представление — VectorScene
    /// (CadExporter): экран, инлайн-вкладка и отчётный растр рисуют его через GDI-маляр
    /// Draw(Graphics, scene), golden-эталоны — через SkiaRenderer.TryRenderToPng.
    /// Семантика маляра 1:1 с SkiaRenderer.DrawScene: rect/circle центрированы,
    /// line — Points[0]→Points[1], пунктир 5-4, текст — по центру.
    /// </summary>
    public static class HenGridRenderer
    {
        public static VectorScene BuildScene(HenLayoutModel m, HenTransform t, HenViewOptions o, bool dark)
        {
            var scene = new VectorScene();
            if (m == null || !m.Valid) return scene;
            scene.Width = Math.Max(1, (int)Math.Round(t.ToScreenX(m.Bounds.X + m.Bounds.W) - t.ToScreenX(m.Bounds.X)));
            scene.Height = Math.Max(1, (int)Math.Round(t.ToScreenY(m.Bounds.Y + m.Bounds.H) - t.ToScreenY(m.Bounds.Y)));

            // Пинч: пунктирная линия по всей оси накопленной нагрузки
            if (!double.IsNaN(m.PinchY))
            {
                float py = t.ToScreenY(m.PinchY);
                scene.Add(new VectorShape
                {
                    Kind = "line",
                    Points = { new PointF(t.ToScreenX(0.0), py), new PointF(t.ToScreenX(m.TotalDutyKW), py) },
                    Stroke = HenPalette.PinchLine, StrokeWidth = 1.8f, Dashed = true,
                });
            }

            // Полосы потоков (ширина ∝ тепловой нагрузке ветви — Р-17)
            foreach (var lane in m.Lanes)
            {
                var r = t.ToScreen(lane.Band);
                scene.Add(new VectorShape
                {
                    Kind = "rect",
                    X = r.Left + r.Width / 2f, Y = r.Top + r.Height / 2f, W = r.Width, H = r.Height,
                    Fill = lane.IsHot ? HenPalette.HotLaneFill : HenPalette.ColdLaneFill,
                    Stroke = lane.IsHot ? HenPalette.HotLaneBorder : HenPalette.ColdLaneBorder,
                    StrokeWidth = 1.6f,
                });
            }

            // Аппараты: вертикальная перемычка на середине накопленного интервала + 2 кружка
            foreach (var a in m.Apparatuses)
            {
                if (double.IsNaN(a.YHot) || double.IsNaN(a.YCold)) continue;
                float xc = t.ToScreenX((a.X0 + a.X1) / 2.0);
                float yh = t.ToScreenY(a.YHot), yc = t.ToScreenY(a.YCold);
                var pen = HenPalette.Connector(dark);
                scene.Add(new VectorShape
                {
                    Kind = "line",
                    Points = { new PointF(xc, yh), new PointF(xc, yc) },
                    Stroke = pen, StrokeWidth = 1.8f,
                });
                scene.Add(new VectorShape { Kind = "circle", X = xc, Y = yh, W = 22f, H = 22f, Stroke = pen, StrokeWidth = 1.8f });
                scene.Add(new VectorShape { Kind = "circle", X = xc, Y = yc, W = 22f, H = 22f, Stroke = pen, StrokeWidth = 1.8f });
            }

            // Утилиты: достройка полосы (пунктир) + стрелка направления тепла + подписи ниже
            foreach (var u in m.Utilities)
            {
                var r = t.ToScreen(u.Band);
                var col = u.IsHot ? HenPalette.UtilityHot : HenPalette.UtilityCold;
                scene.Add(new VectorShape
                {
                    Kind = "rect",
                    X = r.Left + r.Width / 2f, Y = r.Top + r.Height / 2f, W = r.Width, H = r.Height,
                    Fill = col, Stroke = col, StrokeWidth = 1.6f, Dashed = true,
                });
                float y = r.Top + r.Height / 2f;
                float xB = r.Right + 2f, xA = r.Right + 26f;
                float dir = u.IsHot ? -1f : 1f;    // горячая — внутрь (тепло входит), холодная — наружу
                scene.Add(new VectorShape
                {
                    Kind = "line",
                    Points = { new PointF(xA, y), new PointF(xB, y) },
                    Stroke = col, StrokeWidth = 2.2f,
                });
                scene.Add(new VectorShape
                {
                    Kind = "line",
                    Points = { new PointF(xB, y), new PointF(xB + dir * 9f, y - 5f) },
                    Stroke = col, StrokeWidth = 2.2f,
                });
                scene.Add(new VectorShape
                {
                    Kind = "line",
                    Points = { new PointF(xB, y), new PointF(xB + dir * 9f, y + 5f) },
                    Stroke = col, StrokeWidth = 2.2f,
                });
            }

            // Подписи: плашки-подложки, затем текст (порядок = порядок списка Labels)
            foreach (var lab in m.Labels)
            {
                if (lab.Plaque)
                {
                    var r = t.ToScreen(lab.Rect);
                    scene.Add(new VectorShape
                    {
                        Kind = "rect",
                        X = r.Left + r.Width / 2f, Y = r.Top + r.Height / 2f, W = r.Width, H = r.Height,
                        Fill = HenPalette.DutyPlaque, Stroke = Color.Transparent, StrokeWidth = 0.5f,
                    });
                }
                var rr = t.ToScreen(lab.Rect);
                scene.Add(new VectorShape
                {
                    Kind = "text",
                    X = rr.Left + rr.Width / 2f, Y = rr.Top + rr.Height / 2f, W = 0f, H = 0f,
                    Text = lab.Text,
                    FontSize = HenTextMetrics.FontPt(lab.Font),
                    Bold = HenTextMetrics.IsBold(lab.Font),
                    Stroke = LabelColor(lab, dark),
                });
            }
            return scene;
        }

        private static Color LabelColor(HenLabel lab, bool dark)
        {
            switch (lab.Kind)
            {
                case HenLabelKind.Title: return HenPalette.TitleText(dark);
                case HenLabelKind.LaneName: return HenPalette.LaneName(dark, lab.Hot);
                case HenLabelKind.LaneTemps: return HenPalette.LaneTemps(dark);
                case HenLabelKind.ApparatusDuty: return HenPalette.DutyText(dark);
                case HenLabelKind.Pinch: return HenPalette.PinchText(dark);
                case HenLabelKind.Utility: return lab.Hot ? HenPalette.UtilityHot : HenPalette.UtilityCold;
                default: return HenPalette.LegendText(dark);    // Legend, Axis
            }
        }

        /// <summary>GDI-маляр векторного представления (семантика 1:1 с SkiaRenderer.DrawScene).</summary>
        public static void Draw(Graphics g, VectorScene scene)
        {
            if (g == null || scene == null) return;
            foreach (var s in scene.Shapes)
            {
                switch (s.Kind)
                {
                    case "line":
                        {
                            if (s.Points.Count >= 2)
                                g.DrawLine(CachedPen(s), s.Points[0], s.Points[1]);
                            break;
                        }
                    case "polyline":
                        {
                            if (s.Points.Count >= 2)
                                g.DrawLines(CachedPen(s), s.Points.ToArray());
                            break;
                        }
                    case "polygon":
                        {
                            if (s.Points.Count >= 2)
                            {
                                if (HasFill(s)) g.FillPolygon(ThemeManager.Brush(s.Fill), s.Points.ToArray());
                                g.DrawPolygon(CachedPen(s), s.Points.ToArray());
                            }
                            break;
                        }
                    case "rect":
                        {
                            if (HasFill(s)) g.FillRectangle(ThemeManager.Brush(s.Fill), s.X - s.W / 2f, s.Y - s.H / 2f, s.W, s.H);
                            g.DrawRectangle(CachedPen(s), s.X - s.W / 2f, s.Y - s.H / 2f, s.W, s.H);
                            break;
                        }
                    case "circle":
                        {
                            if (HasFill(s)) g.FillEllipse(ThemeManager.Brush(s.Fill), s.X - s.W / 2f, s.Y - s.W / 2f, s.W, s.W);
                            g.DrawEllipse(CachedPen(s), s.X - s.W / 2f, s.Y - s.W / 2f, s.W, s.W);
                            break;
                        }
                    case "ellipse":
                        {
                            if (HasFill(s)) g.FillEllipse(ThemeManager.Brush(s.Fill), s.X - s.W / 2f, s.Y - s.H / 2f, s.W, s.H);
                            g.DrawEllipse(CachedPen(s), s.X - s.W / 2f, s.Y - s.H / 2f, s.W, s.H);
                            break;
                        }
                    case "text":
                        {
                            DrawTextGdi(g, s);
                            break;
                        }
                }
            }
        }

        // R49-1 (А-1): центр-формат текста общий (только чтение в DrawString) — аллокаций нет.
        private static readonly StringFormat CenterFmt = new StringFormat
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
        };

        private static void DrawTextGdi(Graphics g, VectorShape s)
        {
            if (string.IsNullOrEmpty(s.Text)) return;
            var f = ThemeManager.Font("Segoe UI", s.FontSize + 2f, s.Bold ? FontStyle.Bold : FontStyle.Regular);
            g.DrawString(s.Text, f, ThemeManager.Brush(s.Stroke),
                new RectangleF(s.X - 4000f, s.Y - 1000f, 8000f, 2000f), CenterFmt);
        }

        // R49-1 (А-1): кэш пера — через ThemeManager.GetOrCreate (см. ThemeManager, «в горячем
        // OnPaint нет new Pen»). Ключ: ширина/ARGB/штрих. Кэшированное перо НЕ диспозится и
        // НЕ мутируется (контракт ThemeManager). Рендер-семантика прежняя: Round caps/join,
        // DashPattern 5/4 — пиксельные эталоны Сп1 не затронуты.
        private static Pen CachedPen(VectorShape s)
        {
            float w = s.StrokeWidth > 0f ? s.StrokeWidth : 1f;
            return ThemeManager.GetOrCreate(
                "henpen:" + w.ToString(CultureInfo.InvariantCulture) + ":" + s.Stroke.ToArgb() + ":" + (s.Dashed ? 1 : 0),
                () =>
                {
                    var pen = new Pen(s.Stroke, w)
                    {
                        StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round,   // как Skia (Round)
                    };
                    if (s.Dashed) pen.DashPattern = new float[] { 5f, 4f };                             // как Skia (5,4)
                    return pen;
                });
        }

        private static bool HasFill(VectorShape s) { return !s.Fill.IsEmpty && s.Fill.A > 0; }

        /// <summary>Отчётный растр: fit-трансформа фиксированной канвы (поле 24 px, как
        /// RenderForReport r42) + тот же GDI-маляр. Замена скрытому окну в SavePinchReport.</summary>
        public static Bitmap RenderBitmap(HenLayoutModel m, int widthPx, int heightPx, bool dark)
        {
            if (m == null || !m.Valid || widthPx <= 0 || heightPx <= 0) return null;
            var bmp = new Bitmap(widthPx, heightPx);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
                g.Clear(HenPalette.Back(dark));
                const float pad = 24f;
                var t = HenTransforms.Fit(m, new RectangleF(pad, pad, widthPx - 2 * pad, heightPx - 2 * pad), HenViewOptions.Default);
                Draw(g, BuildScene(m, t, HenViewOptions.Default, dark));
            }
            return bmp;
        }
    }

    /// <summary>
    /// Канонические дампы для golden-эталонов: модель (уровень 1) и векторное
    /// представление (уровень 2). InvariantCulture, фиксированный порядок полей —
    /// дамп побайтово стабилен на любой платформе (координаты %.6f).
    /// </summary>
    public static class HenGoldenDump
    {
        public static string Layout(HenLayoutModel m)
        {
            var sb = new StringBuilder();
            sb.Append("HEN-LAYOUT-V1\n");
            if (m == null || !m.Valid) { sb.Append("INVALID\n"); return sb.ToString(); }
            sb.Append("Valid=True;AxisMode=").Append(m.AxisMode)
              .Append(";DTmin=").Append(F(m.DTmin))
              .Append(";PinchHot=").Append(F(m.PinchHot))
              .Append(";PinchCold=").Append(F(m.PinchCold))
              .Append(";PinchY=").Append(F(m.PinchY))
              .Append(";TotalDutyKW=").Append(F(m.TotalDutyKW)).Append('\n');
            sb.Append("Bounds=").Append(F(m.Bounds.X)).Append(',').Append(F(m.Bounds.Y)).Append(',')
              .Append(F(m.Bounds.W)).Append(',').Append(F(m.Bounds.H)).Append('\n');

            sb.Append("LANES ").Append(m.Lanes.Count).Append('\n');
            foreach (var l in m.Lanes)
                sb.Append("L ").Append(l.BranchId).Append('|').Append(l.IsHot).Append('|').Append(l.Above)
                  .Append('|').Append(F(l.TFrom)).Append('|').Append(F(l.TTo)).Append('|').Append(F(l.Y))
                  .Append('|').Append(F(l.Band.X)).Append('|').Append(F(l.Band.Y)).Append('|').Append(F(l.Band.W)).Append('|').Append(F(l.Band.H))
                  .Append('|').Append(F(l.DutyKW)).Append('|').Append(F(l.MatchedKW)).Append('|').Append(F(l.ResidualKW))
                  .Append('|').Append(l.Label).Append('\n');

            sb.Append("APPARATUSES ").Append(m.Apparatuses.Count).Append('\n');
            foreach (var a in m.Apparatuses)
                sb.Append("A ").Append(a.Index).Append('|').Append(a.AbovePinch)
                  .Append('|').Append(F(a.X0)).Append('|').Append(F(a.X1)).Append('|').Append(F(a.DutyKW))
                  .Append('|').Append(a.HotBranchId).Append('|').Append(a.ColdBranchId)
                  .Append('|').Append(F(a.YHot)).Append('|').Append(F(a.YCold))
                  .Append('|').Append(F(a.ThIn)).Append('|').Append(F(a.ThOut))
                  .Append('|').Append(F(a.TcIn)).Append('|').Append(F(a.TcOut)).Append('\n');

            sb.Append("UTILITIES ").Append(m.Utilities.Count).Append('\n');
            foreach (var u in m.Utilities)
                sb.Append("U ").Append(u.IsHot).Append('|').Append(F(u.DutyKW)).Append('|').Append(u.Region)
                  .Append('|').Append(u.LaneBranchId)
                  .Append('|').Append(F(u.Band.X)).Append('|').Append(F(u.Band.Y)).Append('|').Append(F(u.Band.W)).Append('|').Append(F(u.Band.H))
                  .Append('\n');

            sb.Append("LABELS ").Append(m.Labels.Count).Append('\n');
            foreach (var lab in m.Labels)
                sb.Append("LB ").Append(lab.Kind).Append('|').Append(lab.Font).Append('|').Append(lab.Plaque)
                  .Append('|').Append(lab.Hot)
                  .Append('|').Append(F(lab.Rect.X)).Append('|').Append(F(lab.Rect.Y)).Append('|').Append(F(lab.Rect.W)).Append('|').Append(F(lab.Rect.H))
                  .Append('|').Append(lab.Text).Append('\n');

            sb.Append("WARNINGS ").Append(m.Warnings.Count).Append('\n');
            foreach (var w in m.Warnings) sb.Append("W ").Append(w).Append('\n');
            return sb.ToString();
        }

        public static string Scene(VectorScene scene)
        {
            var sb = new StringBuilder();
            sb.Append("HEN-SCENE-V1\n");
            if (scene == null) { sb.Append("INVALID\n"); return sb.ToString(); }
            sb.Append("SIZE ").Append(scene.Width).Append('x').Append(scene.Height).Append('\n');
            sb.Append("SHAPES ").Append(scene.Shapes.Count).Append('\n');
            foreach (var s in scene.Shapes)
            {
                sb.Append("S ").Append(s.Kind).Append('|').Append(s.Layer ?? "")
                  .Append('|').Append(F3(s.X)).Append('|').Append(F3(s.Y))
                  .Append('|').Append(F3(s.W)).Append('|').Append(F3(s.H))
                  .Append('|').Append(F3(s.FontSize)).Append('|').Append(s.Bold).Append('|').Append(s.Dashed)
                  .Append('|').Append(F3(s.StrokeWidth))
                  .Append('|').Append(ColorOf(s.Stroke)).Append('|').Append(ColorOf(s.Fill))
                  .Append('|').Append(s.Text ?? "");
                if (s.Points.Count > 0)
                {
                    sb.Append("|pts=");
                    for (int i = 0; i < s.Points.Count; i++)
                    {
                        if (i > 0) sb.Append(';');
                        sb.Append(F3(s.Points[i].X)).Append(':').Append(F3(s.Points[i].Y));
                    }
                }
                sb.Append('\n');
            }
            return sb.ToString();
        }

        private static string F(double v) { return string.Format(CultureInfo.InvariantCulture, "{0:F6}", v); }
        private static string F3(float v) { return string.Format(CultureInfo.InvariantCulture, "{0:F3}", v); }
        private static string ColorOf(Color c)
        {
            return string.Format(CultureInfo.InvariantCulture, "#{0:X2}{1:X2}{2:X2}{3:X2}", c.A, c.R, c.G, c.B);
        }
    }
}
// ==============================================================================



