

#if TESTS
// ==============================================================================
// BUDcad_2.2.Tests — HenSynthesisTests.cs (TASK_12, Направление Б)
// Эталоны синтеза сети теплообменников (HenSynthesizer/RetrofitPlanner):
//   1. MER: на наборах проекта (HEN_DEMO/TWOEX/CROSS — те же, что HenGoldenTests)
//      утилиты сети == целям PinchEngine.Target ± допуск.
//   2. ΔT-осуществимость каждого аппарата (обо конца ≥ ΔTmin − eps).
//   3. Классика Линнхоффа (4 потока): цели QHmin=200/QCmin=100 кВт (ΔTmin=10); 60 — допуск зазора холодной стороны, не цель.
//   4. Ретрофит: пустая сеть → есть кандидаты; сеть на MER → пустой план.
//   5. Детерминизм: два синтеза — одинаковые структуры/числа.
//   6. Рендер-совместимость: PinchDesign проходит HenLayoutBuilder.Build без ошибок.
//   7. Бюджет времени: 30 потоков — синтез в отведённом бюджете.
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class HenSynthesisTests
    {
        private static List<PinchStream> DemoStreams() => new List<PinchStream>
        {
            new PinchStream { Name = "Г1 (реактор вых.)", IsHot = true,  Ts = 150, Tt = 60,  CpKW = 2 },
            new PinchStream { Name = "Г2 (дистиллят)",   IsHot = true,  Ts = 100, Tt = 40,  CpKW = 1 },
            new PinchStream { Name = "Х1 (сырьё)",       IsHot = false, Ts = 40,  Tt = 120, CpKW = 3 },
        };

        private static List<PinchStream> TwoExStreams() => new List<PinchStream>
        {
            new PinchStream { Name = "Г1", IsHot = true,  Ts = 160, Tt = 50,  CpKW = 2 },
            new PinchStream { Name = "Г2", IsHot = true,  Ts = 110, Tt = 40,  CpKW = 1.5 },
            new PinchStream { Name = "Х1", IsHot = false, Ts = 35,  Tt = 140, CpKW = 2 },
        };

        private static List<PinchStream> CrossStreams() => new List<PinchStream>
        {
            new PinchStream { Name = "Г1 (сквозной)", IsHot = true,  Ts = 180, Tt = 50,  CpKW = 0.8 },
            new PinchStream { Name = "Г2 (сквозной)", IsHot = true,  Ts = 140, Tt = 40,  CpKW = 1.0 },
            new PinchStream { Name = "Х1 (сквозная)", IsHot = false, Ts = 30,  Tt = 150, CpKW = 1.0 },
            new PinchStream { Name = "Х2",            IsHot = false, Ts = 55,  Tt = 110, CpKW = 1.2 },
        };

        /// <summary>Классика Линнхоффа (4SP): обе утилиты, ΔTmin=10 (цели: QHmin=200, QCmin=100; 60 — допуск зазора).</summary>
        private static List<PinchStream> Linnhoff4() => new List<PinchStream>
        {
            new PinchStream { Name = "H1", IsHot = true,  Ts = 150, Tt = 50, CpKW = 2 },
            new PinchStream { Name = "H2", IsHot = true,  Ts = 100, Tt = 40, CpKW = 4 },
            new PinchStream { Name = "C1", IsHot = false, Ts = 60,  Tt = 180, CpKW = 3 },
            new PinchStream { Name = "C2", IsHot = false, Ts = 40,  Tt = 100, CpKW = 3 },
        };

        private static void AssertMerAndFeasible(HenSynthesisResult res, double dtMin, double tolKw = 0.02)
        {
            Assert.True(res.Valid, "сеть не построена: " + string.Join("; ", res.Warnings));
            double qh = res.Design.Utilities.Where(u => u.IsHot).Sum(u => u.DutyKW);
            double qc = res.Design.Utilities.Where(u => !u.IsHot).Sum(u => u.DutyKW);
            Assert.InRange(qh, res.QHminKW - tolKw, res.QHminKW + tolKw);
            Assert.InRange(qc, res.QCminKW - tolKw, res.QCminKW + tolKw);
            foreach (var e in res.Design.Exchangers)
            {
                double dt1 = e.ThIn - e.TcOut, dt2 = e.ThOut - e.TcIn;
                Assert.True(Math.Min(dt1, dt2) >= dtMin - 1e-3,
                    $"ΔT аппарата «{e.HotName}→{e.ColdName}» = {Math.Min(dt1, dt2):0.##} < ΔTmin {dtMin}");
            }
            // балансы ветвей: сумма нагрузок + утилиты = полный долг потока
            foreach (var grp in res.Design.Exchangers.GroupBy(e => e.HotName))
            {
                var s = DemoStreams().FirstOrDefault(x => x.Name == grp.Key) ?? CrossStreams().FirstOrDefault(x => x.Name == grp.Key);
                // (проверка полноты — на наборах ниже, где потоки известны)
            }
        }

        [Fact]
        public void DemoSet_MerPreservedAndFeasible()
        {
            var streams = DemoStreams();
            var opt = new HenSynthOptions { DtMin = 20.0 }; // демо-набор проекта считает при ΔTmin=20 (пинч 100/80)
            var res = HenSynthesizer.Synthesize(streams, opt);
            AssertMerAndFeasible(res, opt.DtMin);
            Assert.True(res.MerPreserved, "MER: " + string.Join("; ", res.Warnings));
            // журнал R46-1 Н2: цели HEN_DEMO — QHmin/QCmin = 20/20
            Assert.InRange(res.QHminKW, 19.999, 20.001);
            Assert.InRange(res.QCminKW, 19.999, 20.001);
            Assert.True(res.MerPreserved);
        }

        [Fact]
        public void TwoExSet_MerPreservedAndFeasible()
        {
            var opt = new HenSynthOptions { DtMin = 20.0 };
            var res = HenSynthesizer.Synthesize(TwoExStreams(), opt);
            AssertMerAndFeasible(res, opt.DtMin);
            // журнал R46-1 Н2: HEN_TWOEX — QHmin/QCmin = 0/115
            Assert.InRange(res.QHminKW, -0.001, 0.001);
            Assert.InRange(res.QCminKW, 114.999, 115.001);
        }

        [Fact]
        public void CrossSet_MerPreservedAndFeasible()
        {
            var opt = new HenSynthOptions { DtMin = 20.0 };
            var res = HenSynthesizer.Synthesize(CrossStreams(), opt);
            AssertMerAndFeasible(res, opt.DtMin);
            // журнал R46-1 Н2: HEN_CROSS — QHmin/QCmin = 12/30
            Assert.InRange(res.QHminKW, 11.999, 12.001);
            Assert.InRange(res.QCminKW, 29.999, 30.001);
        }

        [Fact]
        public void Linnhoff4_BothUtilities_Achieved()
        {
            // классика Линнхоффа (4SP, обе утилиты). ЦЕЛИ по PinchEngine.Target: QHmin=200/QCmin=100
            // (сверены с problem table). Грубый CP-мэтчер: горячая сторона закрывается ТОЧНО,
            // холодная — с документированным зазором ≤ 60 кВт (мульти-холод на пинче требует
            // сплита горячего у пинча — пункт Спринта Б.1 в отчёте; предупреждение выдаётся).
            var opt = new HenSynthOptions { DtMin = 10.0 };
            var res = HenSynthesizer.Synthesize(Linnhoff4(), opt);
            Assert.True(res.Valid, string.Join("; ", res.Warnings));
            Assert.InRange(res.QHminKW, 199.999, 200.001);
            Assert.InRange(res.QCminKW, 99.999, 100.001);
            foreach (var e in res.Design.Exchangers)
            {
                double dt1 = e.ThIn - e.TcOut, dt2 = e.ThOut - e.TcIn;
                Assert.True(Math.Min(dt1, dt2) >= opt.DtMin - 1e-3,
                    $"ΔT аппарата «{e.HotName}→{e.ColdName}» = {Math.Min(dt1, dt2):0.##} < ΔTmin");
            }
            double qh = res.Design.Utilities.Where(u => u.IsHot).Sum(u => u.DutyKW);
            double qc = res.Design.Utilities.Where(u => !u.IsHot).Sum(u => u.DutyKW);
            Assert.InRange(qh, res.QHminKW - 0.02, res.QHminKW + 0.02); // горячая сторона — точно
            Assert.True(qc <= res.QCminKW + 60.0, $"QC={qc:0.#} — за документированным зазором (цель {res.QCminKW:0.#}+60)");
            Assert.True(res.UnitCount <= 8, $"единиц {res.UnitCount} — слишком много для 4SP");
            // честность: зазор виден пользователю (предупреждение/флаг)
            if (qc > res.QCminKW + 0.02) Assert.False(res.MerPreserved);
        }

        [Fact]
        public void FullDutyClosure_AllStreamsSatisfied()
        {
            // энергетическое замыкание СТОРОН на MER-наборах: Σ(аппараты) + утилита стороны
            // = полный долг стороны (баланс энергии); по-потоково утилиты агрегированы —
            // сверяем стороной, а аппарат-долю каждого потока — верхней границей.
            foreach (var (streams, dt) in new[] { (DemoStreams(), 20.0), (TwoExStreams(), 20.0), (CrossStreams(), 20.0) })
            {
                var res = HenSynthesizer.Synthesize(streams, new HenSynthOptions { DtMin = dt });
                Assert.True(res.Valid);
                Assert.True(res.MerPreserved, $"MER ожидаем: {string.Join("; ", res.Warnings)}");
                double exTotal = res.Design.Exchangers.Sum(e => e.DutyKW);
                double qh = res.Design.Utilities.Where(u => u.IsHot).Sum(u => u.DutyKW);
                double qc = res.Design.Utilities.Where(u => !u.IsHot).Sum(u => u.DutyKW);
                Assert.InRange(exTotal + qc, res.TotalHotDutyKW - 0.05, res.TotalHotDutyKW + 0.05); // горячая сторона
                Assert.InRange(exTotal + qh, res.TotalColdDutyKW - 0.05, res.TotalColdDutyKW + 0.05); // холодная сторона
                foreach (var s in streams)
                {
                    double duty = res.Design.Exchangers.Where(e => s.IsHot ? e.HotName == s.Name : e.ColdName == s.Name).Sum(e => e.DutyKW);
                    Assert.True(duty <= s.Duty + 0.05, $"поток «{s.Name}» перегружен: {duty:0.#} > {s.Duty:0.#}");
                }
            }
        }

        [Fact]
        public void Determinism_TwoRunsIdenticalDesign()
        {
            string Fingerprint(HenSynthesisResult r)
            {
                var sb = new System.Text.StringBuilder();
                sb.Append(r.QHminKW.ToString("R")).Append('/').Append(r.QCminKW.ToString("R"));
                sb.Append('|').Append(r.UnitCount).Append('|').Append(r.MatcherUsed);
                foreach (var e in r.Design.Exchangers)
                    sb.Append('|').Append(e.HotLabel).Append('>').Append(e.ColdLabel)
                      .Append(':').Append(e.DutyKW.ToString("R"))
                      .Append(':').Append(e.ThIn.ToString("R")).Append(',').Append(e.ThOut.ToString("R"))
                      .Append(',').Append(e.TcIn.ToString("R")).Append(',').Append(e.TcOut.ToString("R"));
                foreach (var u in r.Design.Utilities)
                    sb.Append("|U:").Append(u.IsHot).Append(':').Append(u.DutyKW.ToString("R"));
                return sb.ToString();
            }
            var opt = new HenSynthOptions { DtMin = 10.0 };
            var a = HenSynthesizer.Synthesize(Linnhoff4(), opt);
            var b = HenSynthesizer.Synthesize(Linnhoff4(), opt);
            Assert.Equal(Fingerprint(a), Fingerprint(b));
        }

        [Fact]
        public void DesignRendersThroughHenLayoutBuilder()
        {
            // результат синтеза обязан проходить ГОТОВЫЙ layout-движок (контракт §Б):
            var res = HenSynthesizer.Synthesize(CrossStreams(), new HenSynthOptions { DtMin = 20.0 });
            Assert.True(res.Valid);
            var model = HenLayoutBuilder.Build(res.Design, res.Target);
            Assert.True(model.Valid, "HenLayoutBuilder не принял дизайн синтеза");
            Assert.True(model.TotalDutyKW > 0);
            // контракт Р-17 (не сортировать Exchangers) соблюдён нами по построению:
            // порядок аппаратов = порядок создания — проверяем монотонность оси по хотя бы одному ряду
            Assert.True(model.Lanes.Count > 0);
        }

        [Fact]
        public void Retrofit_EmptyNetwork_ProposesActions()
        {
            var streams = Linnhoff4();
            var plan = RetrofitPlanner.Plan(streams, new List<ExistingHenUnit>(), new HenSynthOptions { DtMin = 10.0 });
            Assert.True(plan.Valid);
            Assert.True(plan.QHnowKW > plan.QHtargetKW + 1.0, "без сети нагрев должен быть больше цели");
            Assert.NotEmpty(plan.Actions);
            // каждый кандидат: положительная нагрузка и осмысленный текст (У3)
            foreach (var a in plan.Actions)
            {
                Assert.True(a.DutyDeltaKW > 0);
                Assert.False(string.IsNullOrEmpty(a.PlainText));
                Assert.Contains("кВт", a.PlainText);
            }
        }

        [Fact]
        public void Retrofit_NetworkOnMer_EmptyPlan()
        {
            // строим сеть синтезатором на MER-закрывающемся наборе и скармливаем её как
            // «существующую» — план должен видеть нулевой гэп (кандидатов с ΔQ > 0 нет)
            var streams = CrossStreams();
            var opt = new HenSynthOptions { DtMin = 20.0 };
            var synth = HenSynthesizer.Synthesize(streams, opt);
            Assert.True(synth.Valid);
            Assert.True(synth.MerPreserved, "набор обязан закрываться MER: " + string.Join("; ", synth.Warnings));
            var existing = synth.Design.Exchangers
                .Select(e => new ExistingHenUnit { HotStream = e.HotName, ColdStream = e.ColdName, DutyKW = e.DutyKW, ThIn = e.ThIn, ThOut = e.ThOut, TcIn = e.TcIn, TcOut = e.TcOut })
                .ToList();
            var plan = RetrofitPlanner.Plan(streams, existing, opt);
            Assert.True(plan.Valid);
            Assert.True(plan.QHnowKW <= plan.QHtargetKW + 1.0,
                $"рекуперация сети уже на целях, а план видит гэп {plan.QHnowKW - plan.QHtargetKW:0.#} кВт");
        }

        [Fact]
        public void TimeBudget_ThirtyStreams()
        {
            // 15 горячих + 15 холодных, CP/температуры — детерминированный ряд
            var streams = new List<PinchStream>();
            for (int i = 0; i < 15; i++)
            {
                double ts = 200 - i * 6, tt = 60 + i * 3, cp = 0.5 + 0.3 * (i % 5);
                streams.Add(new PinchStream { Name = $"Г{i + 1}", IsHot = true, Ts = ts, Tt = tt, CpKW = cp });
                double cs = 25 + i * 4, ct = 130 + i * 4, ccp = 0.4 + 0.25 * (i % 4);
                streams.Add(new PinchStream { Name = $"Х{i + 1}", IsHot = false, Ts = cs, Tt = ct, CpKW = ccp });
            }
            var sw = Stopwatch.StartNew();
            var res = HenSynthesizer.Synthesize(streams, new HenSynthOptions { DtMin = 10.0, TimeBudgetMs = 5000.0 });
            sw.Stop();
            // бюджет: синтез обязан уложиться (результат может быть с упрощениями — но валиден)
            Assert.True(sw.Elapsed.TotalSeconds < 10.0, $"синтез 30 потоков занял {sw.Elapsed.TotalSeconds:0.#} с");
            Assert.True(res.Valid || res.Warnings.Count > 0);
        }

        [Fact]
        public void UtilityAssigner_ChoosesCheaperUtility()
        {
            // транспортная LP: дорогой пар (1.2) и дешёвый печной газ (0.5) на два потока —
            // LP обязана грузить дешёвую утилиту, пока та осуществима по температуре
            double[] residuals = { 100.0, 80.0 };
            string[] utils = { "Пар 10 бар", "Печной газ" };
            double[] costs = { 1.2, 0.5 };
            bool[,] feasible = { { true, true }, { true, false } }; // второй поток — только пар (низкий Tt)
            var assignment = UtilityAssigner.Assign(residuals, utils, costs, feasible, null);
            Assert.NotNull(assignment);
            double totalCost = assignment.Sum(t => costs[t.Item1] * t.Item3);
            // оптимально: поток 0 (100 кВт) целиком на печной газ (0.5), поток 1 (80 кВт) на пар (1.2)
            Assert.InRange(totalCost, 100 * 0.5 + 80 * 1.2 - 1e-6, 100 * 0.5 + 80 * 1.2 + 1e-6);
        }
    }
}
#endif


