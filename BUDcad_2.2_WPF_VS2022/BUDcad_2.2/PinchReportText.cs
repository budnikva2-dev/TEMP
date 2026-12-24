

// Сп3 (TASK_13): снимок состояния пинч-анализа (PinchStudioSnapshot) и текстовый
// отчёт пинч-анализа (PinchReportText) для вкладки «Отчёт». Повествование — то же,
// что у Word-отчёта (PinchReport.Write): исходные данные → таргетинг → проблемная
// таблица → сеть → ЭСП → выводы, но простым текстом с моноширинными таблицами.
// Word-отчёт (кнопка «Отчёт по пинчу…» в студии) не меняется. Всё чистое, без
// контролов; все числа — InvariantCulture. Тестируется юнит-тестами и раннером.
// ============================================================================
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace TechScheme
{
    /// <summary>
    /// Сп3 (TASK_13, Р-21): снимок состояния пинч-анализа из встроенной студии
    /// (вкладка «Пинч») для вкладки «Отчёт». Чистые данные без контролов: потоки
    /// (копия списка), результат таргетинга, синтезированная сеть, часы работы,
    /// ЭСП и примечание к нему.
    /// </summary>
    public sealed class PinchStudioSnapshot
    {
        public List<PinchStream> Streams { get; set; }
        public PinchResult Result { get; set; }
        public PinchDesign Design { get; set; }
        public double HoursPerYear { get; set; }
        public double EspRubPerYear { get; set; }
        public string EspNote { get; set; }
    }

    /// <summary>
    /// Сп3 (TASK_13, Р-21): текстовый отчёт пинч-анализа. Генерация — по кнопке
    /// на вкладке «Отчёт» (по текущему снимку студии); полный Word-отчёт —
    /// прежней кнопкой в студии, здесь только текст.
    /// </summary>
    public static class PinchReportText
    {
        /// <summary>Отчёт с текущим временем формирования.</summary>
        public static string Build(PinchStudioSnapshot snap)
        {
            return Build(DateTime.Now, snap);
        }

        /// <summary>Отчёт с заданным временем формирования (точка отсчёта для тестов).</summary>
        public static string Build(DateTime generated, PinchStudioSnapshot snap)
        {
            string Fit(string s, int width)
            {
                var t = s ?? "";
                return (t.Length <= width ? t : t.Substring(0, width)).PadRight(width);
            }
            var inv = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            sb.AppendLine("ОТЧЁТ ПО ПИНЧ-АНАЛИЗУ ТЕПЛОТЕХНИЧЕСКОЙ СХЕМЫ");
            sb.AppendLine("BUDcad 2.2 — энерготехнологический анализ");
            sb.AppendLine("Сформирован: " + generated.ToString("dd.MM.yyyy HH:mm", inv));
            sb.AppendLine();

            var streams = (snap != null && snap.Streams != null)
                ? snap.Streams.Where(s => s.Enabled).ToList()
                : new List<PinchStream>();
            var res = snap != null ? snap.Result : null;
            var design = snap != null ? snap.Design : null;

            // 1. Исходные данные
            sb.AppendLine("1. ИСХОДНЫЕ ДАННЫЕ (ПОТОКИ И УТИЛИТЫ)");
            if (streams.Count == 0)
            {
                sb.AppendLine("  Потоки не заданы.");
            }
            else
            {
                sb.AppendLine("  №   Название                Тип        T нач    T кон    m·cp     Утилита         Цена        Факт");
            }
            int idx = 1;
            foreach (var st in streams)
            {
                sb.AppendLine("  " + idx++.ToString(inv).PadRight(4)
                    + Fit(st.Name, 24)
                    + (st.IsHot ? "Горячий" : "Холодный").PadRight(9)
                    + st.Ts.ToString("0.#", inv).PadLeft(8) + "°C"
                    + st.Tt.ToString("0.#", inv).PadLeft(8) + "°C"
                    + st.CpKW.ToString("0.###", inv).PadLeft(9)
                    + "  " + (string.IsNullOrEmpty(st.UtilityName) ? "—" : st.UtilityName).PadRight(15)
                    + (double.IsNaN(st.UtilityCostRubKwh) ? "—" : st.UtilityCostRubKwh.ToString("0.#####", inv)).PadLeft(11)
                    + (double.IsNaN(st.UtilityFactKW) ? "—" : st.UtilityFactKW.ToString("0.#", inv)).PadLeft(11));
            }
            sb.AppendLine();

            // 2. Результаты таргетинга
            sb.AppendLine("2. РЕЗУЛЬТАТЫ ТАРГЕТИНГА");
            if (res == null || !res.Valid)
            {
                sb.AppendLine("  Таргетинг не выполнен: " + (res != null ? res.Error : "не рассчитан"));
            }
            else
            {
                sb.AppendLine("  ΔTmin = " + res.DTmin.ToString("0.#", inv) + " °C");
                sb.AppendLine("  QHmin (горячая утилита) = " + res.QHmin.ToString("0.#", inv) + " кВт");
                sb.AppendLine("  QCmin (холодная утилита) = " + res.QCmin.ToString("0.#", inv) + " кВт");
                sb.AppendLine(double.IsNaN(res.PinchHot)
                    ? "  Пинч: пороговая задача (пинч-точки нет)."
                    : "  Пинч: горячее плечо " + res.PinchHot.ToString("0.#", inv) + " °C, холодное плечо " + res.PinchCold.ToString("0.#", inv) + " °C");
                sb.AppendLine("  Суммарная нагрузка: горячих потоков " + res.TotalHotDuty.ToString("0.#", inv)
                    + " кВт, холодных " + res.TotalColdDuty.ToString("0.#", inv) + " кВт");
                sb.AppendLine("  Максимальная рекуперация = " + res.RecoveryMax.ToString("0.#", inv) + " кВт ("
                    + (res.TotalHotDuty > 0 ? 100.0 * res.RecoveryMax / res.TotalHotDuty : 0).ToString("0.#", inv) + "% от горячих)");
                sb.AppendLine();
                sb.AppendLine("  2.1. Проблемная таблица (сдвинутые интервалы и каскад)");
                sb.AppendLine("      T сдв верх  T сдв низ   ΣCP гор   ΣCP хол      ΔH    Каскад вх  Каскад вых");
                foreach (var iv in res.Intervals)
                {
                    sb.AppendLine("      " + iv.THi.ToString("0.#", inv).PadLeft(11)
                        + iv.TLo.ToString("0.#", inv).PadLeft(12)
                        + iv.HotCP.ToString("0.###", inv).PadLeft(10)
                        + iv.ColdCP.ToString("0.###", inv).PadLeft(10)
                        + iv.DeltaH.ToString("0.#", inv).PadLeft(9)
                        + iv.CascIn.ToString("0.#", inv).PadLeft(11)
                        + iv.CascOut.ToString("0.#", inv).PadLeft(12));
                }
                sb.AppendLine("      Пинч находится в интервале, где каскад достигает минимума (после нормировки — нуля).");
            }
            sb.AppendLine();

            // 3. Сеть теплообменников
            sb.AppendLine("3. СЕТЬ ТЕПЛООБМЕННИКОВ");
            if (design == null || !design.Valid)
            {
                sb.AppendLine("  Синтез сети не выполнялся (сначала таргетинг, затем «Синтезировать сеть»).");
            }
            else
            {
                sb.AppendLine("  Область       Горячая ветвь                Холодная ветвь                Нагрузка, кВт  Г: вх→вых        Х: вх→вых");
                foreach (var ex in design.Exchangers)
                {
                    sb.AppendLine("  " + (ex.AbovePinch ? "над пинчем" : "под пинчем").PadRight(14)
                        + Fit(ex.HotLabel, 29)
                        + Fit(ex.ColdLabel, 31)
                        + ex.DutyKW.ToString("0.#", inv).PadLeft(12)
                        + ("  " + ex.ThIn.ToString("0.#", inv) + "→" + ex.ThOut.ToString("0.#", inv)).PadLeft(17)
                        + ("  " + ex.TcIn.ToString("0.#", inv) + "→" + ex.TcOut.ToString("0.#", inv)).PadLeft(17));
                }
                sb.AppendLine();
                sb.AppendLine("  Утилиты:");
                foreach (var u in design.Utilities)
                    sb.AppendLine("    " + Fit(u.Region, 14) + (u.IsHot ? "Горячая (нагрев)" : "Холодная (охлаждение)").PadRight(22)
                        + u.DutyKW.ToString("0.#", inv).PadLeft(10) + " кВт");
                foreach (var w in design.Warnings) sb.AppendLine("    Предупреждение: " + w);
                sb.AppendLine("  Всего аппаратов: " + PinchEngine.UnitCount(design).ToString(inv)
                    + "; утилит: " + design.Utilities.Count.ToString(inv)
                    + "; циклов в сети: " + PinchEngine.LoopCount(design).ToString(inv)
                    + ". MER сохранён: " + (PinchEngine.MerPreserved(design, res) ? "да" : "нет (проверка не пройдена — см. предупреждения)"));
            }
            sb.AppendLine();

            // 4. ЭСП
            sb.AppendLine("4. ЭНЕРГОСБЕРЕГАЮЩИЙ ПОТЕНЦИАЛ (ЭСП)");
            if (snap != null && !string.IsNullOrEmpty(snap.EspNote) && snap.EspNote != "ok")
            {
                sb.AppendLine("  ЭСП не рассчитан: " + snap.EspNote);
            }
            else if (snap != null)
            {
                sb.AppendLine("  ЭСП = " + snap.EspRubPerYear.ToString("N0", inv) + " руб/год при "
                    + snap.HoursPerYear.ToString("0", inv) + " ч/год работы.");
                sb.AppendLine("  ЭСП считается как (фактическое потребление утилиты − минимальное после рекуперации) × стоимость × часы работы.");
            }
            sb.AppendLine();

            // 5. Выводы
            sb.AppendLine("5. ВЫВОДЫ И РЕКОМЕНДАЦИИ");
            if (res == null || !res.Valid)
            {
                sb.AppendLine("  Таргетинг не выполнен — заполните потоки и выполните расчёт в пинч-студии (вкладка «Пинч»).");
                return sb.ToString();
            }
            double qhCur = streams.Where(s => !s.IsHot && !double.IsNaN(s.UtilityFactKW)).Sum(s => s.UtilityFactKW);
            double qcCur = streams.Where(s => s.IsHot && !double.IsNaN(s.UtilityFactKW)).Sum(s => s.UtilityFactKW);
            if (qhCur > 0 || qcCur > 0)
            {
                sb.AppendLine("  Фактическое потребление утилит: горячая " + qhCur.ToString("0.#", inv)
                    + " кВт, холодная " + qcCur.ToString("0.#", inv) + " кВт. Таргет-минимум: "
                    + res.QHmin.ToString("0.#", inv) + " и " + res.QCmin.ToString("0.#", inv) + " кВт соответственно.");
                if (qhCur > res.QHmin + 1e-6)
                    sb.AppendLine("  Горячая утилита перерасходуется на " + (qhCur - res.QHmin).ToString("0.#", inv) + " кВт — это тепловой резерв рекуперации.");
                if (qcCur > res.QCmin + 1e-6)
                    sb.AppendLine("  Холодная утилита перерасходуется на " + (qcCur - res.QCmin).ToString("0.#", inv) + " кВт.");
            }
            else
            {
                sb.AppendLine("  Фактические нагрузки утилит не заданы — заполните их в таблице потоков пинч-студии или в Excel-клешё.");
            }
            sb.AppendLine("  Перенос тепла через пинч одновременно увеличивает и QH, и QC; обмены допускаются только внутри плеч;");
            sb.AppendLine("  сеть проектируется «сверху вниз»: сначала над пинчем, затем под пинчем.");
            return sb.ToString();
        }
    }
}



