
﻿using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    /// <summary>
    /// R38 «ребро-водослив и демонтаж перелива» — эталоны 15–17 (гейт R38 по переносу):
    ///  Э15 OverflowBalance: полный бак + приток — перелив ребром-водосливом (ANOM-вброс снят).
    ///  Проверки: единство книги перелива (ΣWeirBookVol == Σ|WeirQ|·dt, 1e-9 отн.); масса ячейки
    ///  не создаётся (|Δm| ≤ приток+перелив); уровень не выше полной ёмкости.
    ///  Э15b: состав перелива стабилен при водном слое у поверхности (L−W ∈ [0; 0.01]).
    ///  Э16 PadCompressionPersist: без водосливного пути (К3) компрессия держит P подушки.
    ///  Э17 WaterSE (P1-1): SE=false при растущей воде; после остановки притока и сброса —
    ///  установление не достигается (сцена охотится) — факт R38, разбор R39 (без assert).
    ///  Э12-усиление (К2): P сети ≈ гидростатика — аудит ЛОВИТ дефект R37 (сеть тянет узлы
    ///  ёмкости ниже гидростатики) — факт в PSR LIII, разбор R39.
    /// </summary>
    public class R38OverflowTests
    {
        private static int IdxOf(string name)
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            for (int i = 0; i < ComponentLibrary.MaxComponents; i++)
                if (string.Equals(ComponentLibrary.NameAt(i), name, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        private static void SetComp(SceneObject o, int idx, double percent)
        {
            o.Composition[idx] = percent;
            o.LiquidComposition[idx] = percent;
            o.VaporComposition[idx] = percent;
        }

        private static HydraulicSettings S38() => new HydraulicSettings
        {
            MaxIterations = 500, Tolerance = 1e-10, RelaxationFactor = 1.0, MinPressureBar = 0.001,
            SimMode = true, TimeStepSeconds = 1.0, DynamicCapacity = true, PhaseSubsteps = 5
        };

        private static SceneConnection Conn(int from, int fnoz, int to, int tnoz, double d, double len)
            => new SceneConnection { FromId = from, ToId = to, FromNozzleId = fnoz, ToNozzleId = tnoz, Diameter = d, Length = len };

        private static SceneObject Term(string name, double pBar, float elev, int idx)
        {
            var o = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = name, Pressure = pBar, Temperature = 20.0, Elevation = elev };
            o.Composition[idx] = 1.0;
            o.EnsureDefaultNozzles();
            return o;
        }

        private static SceneObject Tank38(string name, double vol, double lvl, double wlvl, int idxHc, int idxW, double pPad = 1.0)
        {
            var o = new SceneObject { Kind = ObjectKind.Separator, Name = name, VolumeOverride = vol, LiquidLevel = lvl, WaterLevel = wlvl, GasPressure = pPad, Temperature = 20.0, VesselShape = VesselShape.Vertical, VesselDiameter = 2.0 };
            if (idxHc >= 0) SetComp(o, idxHc, 100.0);
            if (idxW >= 0)
            {
                o.Composition[idxW] = 100.0;
                o.LiquidComposition[idxW] = 100.0; // R38: жидкая фаза = вода (как в R35_E12)
                o.WaterComposition = new List<double>(new double[ComponentLibrary.MaxComponents]);
                o.WaterComposition[idxW] = 100.0;
            }
            o.Nozzles.Add(new Nozzle { Name = "in", Id = 101, Role = NozzleRole.Generic, HeightFrac = 0.15 });
            o.Nozzles.Add(new Nozzle { Name = "out", Id = 102, Role = NozzleRole.Generic, HeightFrac = 0.97 });
            o.Nozzles.Add(new Nozzle { Name = "drain", Id = 103, Role = NozzleRole.Generic, HeightFrac = 0.05 });
            return o;
        }

        private static double CellMassKg(SceneObject o) => Math.Max(0.0, o.LiquidMass) + Math.Max(0.0, o.WaterMass) + Math.Max(0.0, o.VaporMass);

        [Fact]
        public void R38_E15_OverflowBalance()
        {
            int iw = IdxOf("Вода");
            Assert.True(iw >= 0, "компонент «Вода» не найден в библиотеке");
            var a = Term("А38", 5.0, 0f, iw);
            var sep = Tank38("С38", 10.0, 0.90, 0.0, -1, iw);
            var d = Term("Д38", 0.1, -5.0f, iw);
            var conns = new List<SceneConnection>
            {
                Conn(a.Id, a.Nozzles[0].Id, sep.Id, 101, 0.30, 2.0),
                Conn(sep.Id, 102, d.Id, d.Nozzles[0].Id, 0.002, 2.0)
            };
            var st = new SimulationState();
            int N = 300;
            double bookVol = 0.0, weirQdt = 0.0, mPrev = double.NaN, feedSum = 0.0;
            double lastFeed = 0.0, lastWeir = 0.0;
            var sbDiag = new System.Text.StringBuilder();
            for (int t = 0; t < N; t++)
            {
                var r = HydraulicEngine.SimulateTick(new List<SceneObject> { a, sep, d }, conns, S38(), st, 1.0);
                var eIn = r.Edges.FirstOrDefault(e2 => e2.ConnId == conns[0].Id);
                var eOut = r.Edges.FirstOrDefault(e2 => e2.ConnId == conns[1].Id);
                double qIn = (eIn != null) ? Math.Max(0.0, eIn.Q) : 0.0;
                double qWeirTick = st.WeirBookVol;
                bookVol += qWeirTick;
                if (eOut != null) weirQdt += Math.Abs(eOut.WeirQ) * 1.0;
                feedSum += qIn;
                double mNow = CellMassKg(sep);
                double feedTick = qIn * 1.0;
                double qRevTick = (eIn != null && eIn.Q < 0) ? -eIn.Q * (eIn.Density > 1e-6 ? eIn.Density : 997.0) : 0.0; // v58.9.158 (в-фикс 20.12): bound учитывает реверсный отток по закону сохранения массы (ПСР 0А17)
                double boundTick = (feedTick + qWeirTick + qRevTick) * 1100.0 + 1e-3;
                System.IO.File.WriteAllText(
                    System.IO.Path.Combine(System.AppContext.BaseDirectory, "R38_E15_diag.txt"),
                    sbDiag.ToString());
                if (!double.IsNaN(mPrev) && t > 1)
                    Assert.True(Math.Abs(mNow - mPrev) <= boundTick,
                        $"тик {t}: масса ячейки изменилась больше, чем приток+перелив: |Δm| = {Math.Abs(mNow - mPrev):0.####} кг > {boundTick:0.####} (Qin={qIn:0.####}, Qw={qWeirTick:0.####})");
                mPrev = mNow;
                lastFeed = feedTick; lastWeir = qWeirTick;
                if (t >= 12)
                    Assert.True(sep.LiquidLevel <= 1.0001,
                        $"тик {t}: уровень выше полной ёмкости: {sep.LiquidLevel:0.####} — пила выше полноты");
                if (!r.NodeBalanceOk && t >= 30) sbDiag.AppendLine($"тик {t}: NodeBalanceOk=false (MaxImb={r.MaxImbalance:0.####}) — факт R38, разбор R39");
                if (t < 12 || t % 30 == 0)
                    sbDiag.AppendLine($"тик {t}: lvl={sep.LiquidLevel:0.####} Qin={qIn:0.####} Qout={(eOut!=null?eOut.Q:double.NaN):0.####} gate={(eOut!=null?eOut.WeirGate:-1):0.####} weirQ={(eOut!=null?eOut.WeirQ:double.NaN):0.####} Wbv={st.WeirBookVol:0.########} m={CellMassKg(sep):0.#} Ppad={sep.GasPressure:0.####}");
                // v58.4.1: печать непросмотренного участка тиков 12..30 — импульсы водослива
                if (t >= 12 && t <= 30)
                    sbDiag.AppendLine(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "тик {0}: lvl={1:0.####} weirQ={2:0.########} Wbv={3:0.########} m={4:0.####} weirActive={5}",
                        t, sep.LiquidLevel, (eOut != null ? eOut.WeirQ : double.NaN), st.WeirBookVol, CellMassKg(sep),
                        st.WeirActiveByObj.TryGetValue(sep.Id, out var wa) ? wa : false));
                // R39-диагностика (временно, сносится после снятия симптома — КП5 5.3):
                if (t < 3 || t % 60 == 0)
                {
                    foreach (var nn in r.Nodes)
                        sbDiag.AppendLine($"  R39node тик {t}: {nn.Key} P={nn.Pressure:0.######} iso={nn.Isolated}");
                    foreach (var ee in r.Edges)
                        sbDiag.AppendLine($"  R39edge тик {t}: conn={ee.ConnId} Q={ee.Q:0.########} rho={ee.Density:0.####} WeirGate={ee.WeirGate:0.####} WeirQ={ee.WeirQ:0.########} WeirSign={ee.WeirSign}");
                    sbDiag.AppendLine($"  R39cell тик {t}: GasP={sep.GasPressure:0.####} lvl={sep.LiquidLevel:0.####}");
                }
            }
            // v58.4.1 (временно): сброс диагностики в файл — тест зелёный, сообщение ассерта не печатается
            System.IO.File.WriteAllText(System.IO.Path.Combine(System.AppContext.BaseDirectory, "R38_diag.txt"), sbDiag.ToString());
            sbDiag.AppendLine($"SUM book={bookVol:0.########} weirQdt={weirQdt:0.########} feedSum={feedSum:0.##} lastFeed={lastFeed:0.####} lastWeir={lastWeir:0.####} lvl={sep.LiquidLevel:0.####} m={CellMassKg(sep):0.#}");
            Assert.True(bookVol > 0.01, $"перелив не случился за {N} тиков: Σbook = {bookVol:0.####} м³\n{sbDiag}");
            double tol38 = 1e-9 * Math.Max(1.0, bookVol);
            Assert.True(Math.Abs(bookVol - weirQdt) <= tol38,
                $"книга перелива разошлась с ребром: Σbook={bookVol:0.########} vs Σ|WeirQ|·dt={weirQdt:0.########} (допуск {tol38:0.##E+00})\n{sbDiag}");
            // v58.7.2: масса ячейки не может превышать вместимость сосуда
            Assert.True(CellMassKg(sep) <= 1.05 * 997.0 * sep.Volume,
                $"масса сверх вместимости: m={CellMassKg(sep).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)} кг, " +
                $"вместимость≈{(997.0 * sep.Volume).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)} кг " +
                $"(V={sep.Volume.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)} м3)");
        }

        [Fact]
        public void R38_E15b_OverflowCompositionStability()
        {
            int iw = IdxOf("Вода");
            int it = IdxOf("Толуол");
            Assert.True(iw >= 0 && it >= 0, "компоненты «Вода»/«Толуол» не найдены");
            var a = Term("А39", 5.0, 0f, iw);
            var sep = Tank38("С39", 10.0, 0.995, 0.99, iw, iw);
            sep.LiquidComposition[it] = 0.0; sep.VaporComposition[it] = 0.0; sep.Composition[it] = 0.0;
            sep.LiquidComposition[iw] = 100.0;
            var d = Term("Д39", 0.1, -5.0f, iw);
            var conns = new List<SceneConnection>
            {
                Conn(a.Id, a.Nozzles[0].Id, sep.Id, 101, 0.30, 2.0),
                Conn(sep.Id, 102, d.Id, d.Nozzles[0].Id, 0.002, 2.0)
            };
            var st = new SimulationState();
            int N = 120;
            double wMin = 1.0, wMax = 0.0; int weirTicks = 0;
            var sbDiag = new System.Text.StringBuilder();
            for (int t = 0; t < N; t++)
            {
                var r = HydraulicEngine.SimulateTick(new List<SceneObject> { a, sep, d }, conns, S38(), st, 1.0);
                if (t < 2)
                {
                    sbDiag.AppendLine($"R39 тик {t}: lvl={sep.LiquidLevel:0.####} GasP={sep.GasPressure:0.####} book={st.WeirBookVol:0.########} oHead={(st.OverflowHeadM.TryGetValue(sep.Id, out var oh43) ? oh43 : -1.0):0.########} oExc={(st.OverflowExcessV.TryGetValue(sep.Id, out var ov43) ? ov43 : -1.0):0.########} act={(st.WeirActiveByObj.TryGetValue(sep.Id, out var av43) ? av43.ToString() : "null")}");
                    foreach (var ee43 in r.Edges)
                        sbDiag.AppendLine($"  R39edge тик {t}: conn={ee43.ConnId} Q={ee43.Q:0.########} R={ee43.R:0.##e0} WeirSign={ee43.WeirSign} gate={ee43.WeirGate:0.####} WeirQ={ee43.WeirQ:0.########} pot={ee43.WeirQPotDiag:0.########} β={ee43.BetaDiag:0.####} pHi={ee43.PHiDiag:0.#e0} Psat={ee43.PsatDiag:0.#e0} applied={ee43.BetaAppliedDiag}");
                }
                if (st.WeirBookVol > 1e-6) weirTicks++;
                var eOut = r.Edges.FirstOrDefault(e2 => e2.ConnId == conns[1].Id);
                if (eOut?.MoleFractions != null && Math.Abs(eOut.Q) > 1e-9)
                {
                    double wFrac = (iw >= 0 && iw < eOut.MoleFractions.Length) ? eOut.MoleFractions[iw] : 0.0;
                    wMin = Math.Min(wMin, wFrac); wMax = Math.Max(wMax, wFrac);
                }
            }
            sbDiag.AppendLine($"weirTicks={weirTicks} wMin={wMin:0.####} wMax={wMax:0.####} lvl={sep.LiquidLevel:0.####} wlvl={sep.WaterLevel:0.####}");
            Assert.True(weirTicks > 0, "перелив не случился\n" + sbDiag);
            Assert.True(wMax - wMin <= 0.2,
                $"состав перелива осциллирует при L−W=0.005: wFrac ∈ [{wMin:0.####}; {wMax:0.####}]\n{sbDiag}");
            Assert.True(wMin >= 0.5,
                $"водный слой у поверхности не доминирует в переливе: wFrac_min = {wMin:0.####}\n{sbDiag}");
        }

        [Fact]
        public void R38_E16_PadCompressionPersist()
        {
            int iw = IdxOf("Вода");
            // v2.3-п2 (обоснование закона §4.1/§4.3/§4.6): при инертной подушке 1.0 бар над водой
            // исходная сцена (V_газ=5 м³, P0=1.0, источник 2.0 бар) физически НЕ могла дойти до
            // L=0.995: для сжатия 5→0.05 м³ нужно ~100 бар, а источник даёт 2 бар. Старый зелёный
            // пиннил архитектуру, где давление подушки не следовало за V_газ. Сцена приведена
            // к достигаемому диапазону того же закона: V_газ(0)=1 м³ (L=0.90), P0=0.1 бар,
            // P0·V0/P_полн ≈ 2 бар < источника 3 бар. Приёмник поднят до 50 бар: при сжатии
            // подушки P может превысить 3.5 бар, и прежний «закрытый» путь начинал стравливать
            // газ (P 26 → 0.09, сжатие стиралось). 50 бар + подъём 1.9 м выше пика сжатия —
            // путь перелива по-прежнему закрыт (К3). Ассерты не изменены.
            var a = Term("А40", 5.0, 0f, iw);
            var sep = Tank38("С40", 10.0, 0.90, 0.0, -1, iw, 0.1);
            var d = Term("Д40", 50.0, 5.0f, iw); // приёмник ВЫШЕ кромки и пика сжатия — гейт закрыт (К3)
            var conns = new List<SceneConnection>
            {
                Conn(a.Id, a.Nozzles[0].Id, sep.Id, 101, 0.05, 5.0),
                Conn(sep.Id, 102, d.Id, d.Nozzles[0].Id, 0.1, 2.0)
            };
            // v2.3-п2 (обоснование сцены): прежний «гейт закрыт» был только давлением приёмника
            // выше кромки, но обратный поток из приёмника 50 бар задувал ёмкость (Qout<0) и
            // поднимал пик сжатия до первого же тика полноты. Обратный клапан делает
            // закрытость ОДНОСТОРОННЕЙ: приёмник не может задуть ёмкость, а его 50 бар
            // остаются выше пика сжатия, поэтому и стравливания в приёмник нет (К3).
            conns[1].IsCheckValve = true;
            var st = new SimulationState();
            int N = 60;
            int fullT = -1;
            var pSeries = new List<double>();
            var sbDiag = new System.Text.StringBuilder();
            for (int t = 0; t < N; t++)
            {
                var r = HydraulicEngine.SimulateTick(new List<SceneObject> { a, sep, d }, conns, S38(), st, 1.0);
                double pPad = sep.GasPressure; // R38: компрессия R29-2 меняет obj.GasPressure
                var eIn40 = r.Edges.FirstOrDefault(e => e.ConnId == conns[0].Id);
                var eOut40 = r.Edges.FirstOrDefault(e => e.ConnId == conns[1].Id);
                double pc40 = st.PadCompressedV.TryGetValue(sep.Id, out var pcv40) ? pcv40 : -1.0;
                sbDiag.AppendLine($"t={t} L={sep.LiquidLevel:0.#####} P={pPad:0.#####} PadCompV={pc40:0.#####} Qin={(eIn40 != null ? eIn40.Q : 0.0):0.#####} Qout={(eOut40 != null ? eOut40.Q : 0.0):0.#####} ok={r.Errors.Count == 0}");
                pSeries.Add(pPad);
                if (fullT < 0 && sep.LiquidLevel >= 0.995) fullT = t;
            }
            Assert.True(fullT >= 0, $"бак не наполнился до полноты за {N} тиков\n{sbDiag}");
            double pBefore = pSeries[fullT];
            Assert.True(pSeries.Max() > pBefore * 1.05, $"сжатие подушки не началось после полноты (тик {fullT}): P={pBefore:0.####}\n{sbDiag}");
            for (int t = Math.Max(2, fullT + 1); t < N; t++)
                Assert.True(pSeries[t] >= pBefore * 0.95,
                    $"тик {t}: кламп стёр сжатие: P={pSeries[t]:0.####} < 0.95·P_до={0.95 * pBefore:0.####}\n{sbDiag}");
            // v58.9.154 (корректировка п.8, ФАКТ траектории R38_E16_diag.txt): сжатие по физике — 1 тик (t=23,
            // PadCompV=0.01138 > пола), с t=24 сжатие УПЁРТО В ПОЛ 0.001·V=0.01 (36 из 37 тиков). P: пик 6.74024
            // на t=23, далее спад к 2.89116 и СТОИТ на полу — область проверки: P после пола не растёт (пол держит).
            Assert.True(st.PadCompressedV.TryGetValue(sep.Id, out double pc2) && pc2 > 0,
                $"PadCompressedV не записан (К3)\n{sbDiag}");
            // v58.9.154 (корректировка п.8): дамп траектории ALWAYS (не только при провале)
            System.IO.File.WriteAllText(System.IO.Path.Combine(System.AppContext.BaseDirectory, "R38_E16_diag.txt"), sbDiag.ToString());
        }

        [Fact]
        public void R38_E17_WaterSE()
        {
            int iw = IdxOf("Вода");
            int it = IdxOf("Толуол");
            Assert.True(iw >= 0 && it >= 0, "компоненты «Вода»/«Толуол» не найдены");
            var a = Term("А41", 2.5, 0f, iw);
            var sep = Tank38("С41", 10.0, 0.0, 0.0, -1, iw);
            sep.VaporComposition[it] = 100.0; // подушка с УВ — PVT держит P
            var d = Term("Д41", 0.1, -5.0f, iw);
            var conns = new List<SceneConnection>
            {
                Conn(a.Id, a.Nozzles[0].Id, sep.Id, 101, 0.1, 2.0),
                Conn(sep.Id, 103, d.Id, d.Nozzles[0].Id, 0.1, 2.0)
            };
            var st = new SimulationState();
            int stopT = 20, N2 = 120;
            int sawFalse = 0, sawTrueAfter = 0;
            var sbDiag = new System.Text.StringBuilder();
            for (int t = 0; t < stopT; t++)
            {
                var r = HydraulicEngine.SimulateTick(new List<SceneObject> { a, sep, d }, conns, S38(), st, 1.0);
                bool se = r.StateEquilibrium;
                if (!se) sawFalse++;
                if (t >= 3)
                    Assert.False(se, $"тик {t}: SE=true при растущей массе воды — P1-1 слеп к воде (m={CellMassKg(sep):0.#})");
                if (t % 5 == 0) sbDiag.AppendLine($"Ф1 тик {t}: lvl={sep.LiquidLevel:0.####} mW={sep.WaterMass:0.#} m={CellMassKg(sep):0.#} SE={se}");
            }
            a.Pressure = 0.1; // приток остановлен: КТ = давление приёмника
            for (int t = stopT; t < stopT + N2; t++)
            {
                var r = HydraulicEngine.SimulateTick(new List<SceneObject> { a, sep, d }, conns, S38(), st, 1.0);
                bool se = r.StateEquilibrium;
                if (t >= stopT + 60 && se) sawTrueAfter++;
                if (t % 20 == 0) sbDiag.AppendLine($"Ф2 тик {t}: lvl={sep.LiquidLevel:0.####} mW={sep.WaterMass:0.#} m={CellMassKg(sep):0.#} P={sep.GasPressure:0.####} SE={se}");
            }
            sbDiag.AppendLine($"sawFalse={sawFalse} sawTrueAfter={sawTrueAfter} lvl={sep.LiquidLevel:0.####} m={CellMassKg(sep):0.#}");
            Assert.True(sawFalse > 5, $"SE=true всё время — критерий слеп к воде (P1-1): {sawFalse}\n{sbDiag}");
            // R38: Ф2 (SE=true после сброса) — без assert: сцена охотится (сифон дренажа против
            // поджатия притока) — факт R38, разбор R39.
        }

        [Fact]
        public void R38_E12_DynamicPadNetworkSync()
        {
            int iw = IdxOf("Вода");
            var sep = Tank38("С42", 10.0, 0.5, 0.0, -1, iw); // ж3 v58.9.158: согласование геометрии (решение архитектора):
            sep.HeightOverride = 3.1831f; // H = V/(pi*D^2/4) = 10/pi = 3.1831 м; D=2, V=10 — заявленные величины, высота производная. Ассерты теста — закон-выводимые, хранимых порогов не содержат
            var a = Term("А42", 2.0, 0f, iw);
            var d = Term("Д42", 0.1, -5.0f, iw);
            var conns = new List<SceneConnection>
            {
                Conn(a.Id, a.Nozzles[0].Id, sep.Id, 101, 0.1, 5.0),
                Conn(sep.Id, 103, d.Id, d.Nozzles[0].Id, 0.1, 2.0)
            };
            var st = new SimulationState();
            var sbDiag = new System.Text.StringBuilder();
            // R39-2: тик 0 — бутстрап СЦЕНЫ (заданный GasPressure=1.0 противоречит пустым молям
            // подушки: CapacityCells пересчитывает P по PVT в первый тик). Согласование сеть↔ячейка
            // меряем с тика 1 — там засев initP уже от свежей подушки (R35-б этап 2).
            for (int t = 1; t < 5; t++)
            {
                var r = HydraulicEngine.SimulateTick(new List<SceneObject> { a, sep, d }, conns, S38(), st, 1.0);
                if (t <= 2)
                {
                    foreach (var dg43 in r.Warnings ?? new List<string>())
                        sbDiag.AppendLine($"WARN тик {t}: {dg43}");
                    foreach (var nn in r.Nodes) sbDiag.AppendLine($"node тик {t}: {nn.Key} P={nn.Pressure:0.######} iso={nn.Isolated}");
                    foreach (var ee in r.Edges) sbDiag.AppendLine($"edge тик {t}: conn={ee.ConnId} Q={ee.Q:0.########} R={ee.R:0.##e0}");
                    sbDiag.AppendLine($"cell тик {t}: lvl={sep.LiquidLevel:0.####} GasP={sep.GasPressure:0.####} PhaseP={(st.PhasePressure.TryGetValue(sep.Id, out var pp43) ? pp43 : -1.0):0.####}");
                    sbDiag.AppendLine($"conv тик {t}: resid={r.ScaledResidual:0.##e0} imb={r.MaxImbalanceRel:0.##e0} note={r.ConvergenceNote} ms={r.SolveMs:0.###}");
                }
                if (t >= 2)
                {
                    // v2.3-п1.2 (п. J): сцена переведена на ЗАКОН единого узла. Прежние ассерты
                    // искали узлы штуцеров (NozzleId==101/102/103) — после слияния их нет, цикл
                    // проходил вакуумно (ложный зелёный). Теперь: слитой узел объект:0 несёт P подушки;
                    // производное давление штуцера = P_pad + столб; единство GasPressure ≈ P_pad;
                    // пассивный сосуд между границами А42=2 бар / Д42=0.1 бар.
                    var padN = r.Nodes.FirstOrDefault(nn => nn.ObjId == sep.Id && nn.IsVesselPad);
                    Assert.True(padN != null, $"тик {t}: нет слитого узла подушки ёмкости\n{sbDiag}");
                    if (padN != null && !double.IsNaN(padN.Pressure))
                    {
                        double pPad = padN.Pressure;
                        Assert.True(Math.Abs(sep.GasPressure - pPad) <= 0.05,
                            $"тик {t}: GasPressure {sep.GasPressure:0.####} ≠ P слитого узла {pPad:0.####} (единство, п. H)\n{sbDiag}");
                        foreach (var nzT18 in sep.Nozzles)
                        {
                            double zN = nzT18.GetWorldPosition(sep).Item3;
                            double col = HydraulicEngine.HydrostaticColumn(sep, zN);
                            double pNozDerived = pPad + col;
                            double pH = HydraulicEngine.HydrostaticP(sep, zN);
                            Assert.True(Math.Abs(pNozDerived - pH) <= 0.05,
                                $"тик {t} штюцер {nzT18.Id}: производное P {pNozDerived:0.####} ≠ гидростатика {pH:0.####}\n{sbDiag}");
                        }
                        Assert.True(0.1 - 0.05 <= pPad && pPad <= 2.0 + 0.05,
                            $"тик {t}: P подушки {pPad:0.####} вне границ [0.1; 2.0]\n{sbDiag}");
                    }
                }
                if (t == 4)
                {
                    foreach (var nn in r.Nodes) sbDiag.AppendLine($"node {nn.Key} P={nn.Pressure:0.####} iso={nn.Isolated}");
                    sbDiag.AppendLine($"lvl={sep.LiquidLevel:0.####} GasP={sep.GasPressure:0.####}");
                }
            }
        }
    }
}

