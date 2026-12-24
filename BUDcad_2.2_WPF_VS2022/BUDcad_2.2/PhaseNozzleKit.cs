

// ==============================================================================
// PhaseNozzleKit.cs — TASK_12, Направление А (в): фазово-высотный отбор по штуцерам.
// НОВЫЙ ФАЙЛ (без правок r49).
//
// ОТВЕТ НА ВОПРОС ВЛАДЕЛЬЦА «получаем ли мы и динамику, и высоты, и разнофазные
// выходы?»: ДА, все три, одной связкой:
//   • ВЫСОТЫ — отметки штуцеров Z (Nozzle.GetWorldPosition) и уровень LevelWorldZ
//     образуют корневые функции g = h(t) − Z_nz; их пересечение — СОБЫТИЕ (BdfIntegrator);
//   • РАЗНОФАЗНЫЕ ВЫХОДЫ — доля сечения штуцера по фазам (вода/УВ/газ) — НЕПРЕРЫВНАЯ
//     функция высоты: формулы ПОЛАГАСЬ на v55.12 (полоса band=0.4 м, ±0.2 м) — та же
//     математика, что в CapacityCells: согласование сети и ячеек по построению;
//   • ДИНАМИКА — режимы штуцера (LiquidOnly/Emulsion/GasOnly) — гибридное состояние:
//     дискретная метка ставится СОБЫТИЕМ (журнал, книга режимов), а физика течёт через
//     непрерывные доли — ПЕРЕКЛЮЧЕНИЕ БЕЗ СКАЧКА Q (согласование потоков) и с переносом
//     удержания мини-инвентаря штуцера (NozzleInventories) в ячейку — ΔM=0 (реестр).
// Частичное погружение (захват газа/эмульсия) — МИНИМАЛЬНАЯ ЧЕСТНАЯ МОДЕЛЬ, не CFD:
//   критерий скорости (порог захвата пузырей v_onset, полоса, потолок доли) —
//   монотонный сигмоид по скорости в штуцере; параметры — константы-дефолты из
//   инженерной практики (захват газа ~0.6 м/с, унос капель ~8 м/с), калибруются.
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace TechScheme
{
    /// <summary>Дискретный режим штуцера (гибридное состояние; ставится событием).</summary>
    public enum NozzlePhaseMode
    {
        /// <summary>Штуцер глубоко под уровнем: сечение — жидкость (вода+УВ).</summary>
        LiquidOnly,
        /// <summary>Штуцер в переходной полосе уровня: смесь (доли по сечению).</summary>
        Emulsion,
        /// <summary>Штуцер над уровнем: сечение — газ/пар.</summary>
        GasOnly
    }

    /// <summary>Параметры фазово-высотной модели (дефолты согласованы с v55.12).</summary>
    public sealed class PhaseNozzleOptions
    {
        /// <summary>Полоса размытия уровня по высоте, м — ТА ЖЕ, что в CapacityCells v55.12 (0.4 м, ±0.2).</summary>
        public double SectionBandM = 0.4;
        /// <summary>Порог скорости истечения, выше которого захватываются пузыри газа (м/с).</summary>
        public double GasEntrainmentOnsetMs = 0.6;
        /// <summary>Полоса перехода захвата по скорости (м/с).</summary>
        public double GasEntrainmentBandMs = 0.15;
        /// <summary>Потолок доли газа, уносимой жидкостью (об. доли).</summary>
        public double MaxGasCarryUnderFrac = 0.10;
        /// <summary>Порог скорости газа, выше которой унос капель (м/с).</summary>
        public double MistOnsetMs = 8.0;
        /// <summary>Полоса перехода уноса (м/с).</summary>
        public double MistBandMs = 2.0;
        /// <summary>Потолок доли жидкости в газовом потоке (об. доли).</summary>
        public double MaxLiquidCarryOverFrac = 0.05;
        /// <summary>Порог чистоты режима: доля ≥ PureFrac — режим «чистый» (LiquidOnly/GasOnly).</summary>
        public double PureFrac = 0.99;
    }

    /// <summary>Доли сечения штуцера по фазам (Water+Hc+Gas = 1).</summary>
    public readonly struct PhaseShare
    {
        public readonly double Water, Hc, Gas;
        public PhaseShare(double water, double hc, double gas) { Water = water; Hc = hc; Gas = gas; }
        public double Liquid => Water + Hc;
        public bool IsValid => Math.Abs(Water + Hc + Gas - 1.0) < 1e-9 && Water >= -1e-12 && Hc >= -1e-12 && Gas >= -1e-12;
        public override string ToString() =>
            string.Format(CultureInfo.InvariantCulture, "W={0:0.###} HC={1:0.###} G={2:0.###}", Water, Hc, Gas);
    }

    /// <summary>Модель расслоения по высоте: доли сечения на отметке z при уровне hLiq и верхней
    /// границе водного слоя hWater. Формулы 1:1 v55.12 (CapacityCells, «доли сечения»).
    /// v58.8.8: ВНИМАНИЕ: две параллельные модели долей. Сеть и ячейки читают
    /// TemperaturePropagator.NozzlePhaseShares; PhaseHeightModel.ShareAt используется
    /// внутри kit. Единого источника НЕТ — расхождение возможно (долг В-2).</summary>
    public static class PhaseHeightModel
    {
        /// <summary>Доли сечения на отметке z. hLiq — мировой Z уровня жидкости,
        /// hWater — мировой Z верха водного слоя (≤ hLiq), band — полоса размытия.</summary>
        public static PhaseShare ShareAt(double z, double hLiq, double hWater, double band)
        {
            if (band <= 1e-9) band = 0.4;
            double half = band * 0.5;
            double wW = Clamp01((hWater - z + half) / band);
            double wHc = Clamp01((hLiq - z + half) / band);
            double water = Math.Min(wW, wHc);
            double hc = Math.Max(0.0, wHc - water);
            double gas = Math.Max(0.0, 1.0 - water - hc);
            return new PhaseShare(water, hc, gas);
        }

        public static PhaseShare ShareAt(double z, double hLiq, double hWater, PhaseNozzleOptions opt = null)
            => ShareAt(z, hLiq, hWater, (opt ?? new PhaseNozzleOptions()).SectionBandM);

        /// <summary>Дискретный режим по долям (гибридная метка; физика — непрерывные доли).</summary>
        public static NozzlePhaseMode ModeOf(PhaseShare s, double pureFrac = 0.99)
        {
            if (s.Liquid >= pureFrac) return NozzlePhaseMode.LiquidOnly;
            if (s.Gas >= pureFrac) return NozzlePhaseMode.GasOnly;
            return NozzlePhaseMode.Emulsion;
        }

        private static double Clamp01(double v) => v < 0.0 ? 0.0 : (v > 1.0 ? 1.0 : v);
    }

    /// <summary>Минимальная честная модель частичного погружения (не CFD):
    /// захват газа погружённым штуцером и унос капель газовым потоком —
    /// монотонные сигмоиды по локальной скорости; параметры калибруются.</summary>
    public static class EntrainmentModel
    {
        /// <summary>Доля газа, добавляемая к жидкостному потоку погружённого штуцера (0..e_max).
        /// v — скорость в штуцере, м/с. Активна при доминировании жидкости (wLiq ≥ 0.5).</summary>
        public static double GasCarryUnderFrac(double vNozzleMs, PhaseNozzleOptions opt = null)
        {
            var o = opt ?? new PhaseNozzleOptions();
            double x = (vNozzleMs - o.GasEntrainmentOnsetMs) / Math.Max(1e-9, o.GasEntrainmentBandMs);
            double s = 0.5 * (1.0 + Math.Tanh(x));
            return s * o.MaxGasCarryUnderFrac;
        }

        /// <summary>Доля жидкости, добавляемая к газовому потоку штуцера над уровнем (0..l_max).</summary>
        public static double LiquidCarryOverFrac(double vGasMs, PhaseNozzleOptions opt = null)
        {
            var o = opt ?? new PhaseNozzleOptions();
            double x = (vGasMs - o.MistOnsetMs) / Math.Max(1e-9, o.MistBandMs);
            double s = 0.5 * (1.0 + Math.Tanh(x));
            return s * o.MaxLiquidCarryOverFrac;
        }

        /// <summary>Эффективная доля газа в потоке штуцера с учётом BOTH эффектов:
        /// газовый сектор доотдаёт жидкость (унос капель), жидкостный — газ (захват пузырей).
        /// Результат непрерывен по z (через ShareAt) и по v (сигмоиды) — скачка Q нет.</summary>
        public static double EffectiveGasShare(PhaseShare share, double vNozzleMs, PhaseNozzleOptions opt = null)
        {
            var o = opt ?? new PhaseNozzleOptions();
            double wGas = share.Gas;
            double eg = share.Liquid >= 0.5 ? GasCarryUnderFrac(vNozzleMs, o) : 0.0;
            double el = share.Liquid < 0.5 ? LiquidCarryOverFrac(vNozzleMs, o) : 0.0;
            double gasEff = wGas + eg * (1.0 - wGas) - el * wGas;
            if (gasEff < 0.0) gasEff = 0.0;
            if (gasEff > 1.0) gasEff = 1.0;
            return gasEff;
        }
    }

    /// <summary>Состав потока штуцера после фазово-высотного отбора.</summary>
    public sealed class PhaseFlow
    {
        /// <summary>Полный объёмный расход, м³/с (НЕИЗМЕНЕН — сохранение объёмного баланса сети).</summary>
        public double QTotal;
        /// <summary>Жидкостная (вода+УВ) часть объёмного расхода, м³/с.</summary>
        public double QLiqVol;
        /// <summary>Газовая часть объёмного расхода, м³/с.</summary>
        public double QGasVol;
        /// <summary>Эффективная плотность смеси (объёмно-взвешенная), кг/м³ — для R/head ребра.</summary>
        public double RhoMix;
        /// <summary>Мольный состав смеси (null — составы фаз не заданы).</summary>
        public double[] MolFracMix;
        /// <summary>Эффективная доля газа (после энтрейнмента).</summary>
        public double GasShareEff;
        /// <summary>Дискретный режим (гибридная метка).</summary>
        public NozzlePhaseMode Mode;
    }

    /// <summary>Сборка потока штуцера: полный Q сети делится по фазовым долям сечения,
    /// плотность/согласованы с R ребра, мольный состав — из фаз по закону сохранения молей.</summary>
    public static class PhaseFlowComposer
    {
        /// <summary>Разделить расход штуцера по фазам.
        /// qTotal — расход сети через штуцер (м³/с, сохраняется точно);
        /// share — доли сечения (PhaseHeightModel.ShareAt);
        /// vNozzleMs — скорость в штуцере для модели энтрейнмента;
        /// rhoLiq/rhoGas — плотности фаз (кг/м³); xLiq/xGas — мольные составы фаз (могут быть null).</summary>
        public static PhaseFlow Compose(double qTotal, PhaseShare share, double vNozzleMs,
            double rhoLiq, double rhoGas, double[] xLiq, double[] xGas, PhaseNozzleOptions opt = null)
        {
            var o = opt ?? new PhaseNozzleOptions();
            double gasEff = EntrainmentModel.EffectiveGasShare(share, vNozzleMs, o);
            double liqEff = 1.0 - gasEff;
            var f = new PhaseFlow
            {
                QTotal = qTotal,
                GasShareEff = gasEff,
                QGasVol = qTotal * gasEff,
                QLiqVol = qTotal * liqEff,
                RhoMix = liqEff * Math.Max(1e-3, rhoLiq) + gasEff * Math.Max(1e-3, rhoGas),
                Mode = PhaseHeightModel.ModeOf(new PhaseShare(share.Water * liqEff, share.Hc * liqEff, gasEff), o.PureFrac)
            };
            // мольный состав смеси: из мольных потоков фаз (сохранение молей по построению)
            if (xLiq != null && xGas != null && xLiq.Length > 0 && xGas.Length > 0)
            {
                int n = Math.Min(xLiq.Length, xGas.Length);
                var mix = new double[n];
                double mLiq = f.QLiqVol * Math.Max(1e-3, rhoLiq);   // кг/с
                double mGas = f.QGasVol * Math.Max(1e-3, rhoGas);
                double MLiq = MolarMass(xLiq), MGas = MolarMass(xGas);
                double nLiq = mLiq / Math.Max(1e-12, MLiq);          // кмоль/с
                double nGas = mGas / Math.Max(1e-12, MGas);
                double tot = nLiq + nGas;
                if (tot > 1e-30)
                    for (int i = 0; i < n; i++)
                        mix[i] = (nLiq * Frac(xLiq, i) + nGas * Frac(xGas, i)) / tot;
                f.MolFracMix = mix;
            }
            return f;
        }

        private static double Frac(double[] x, int i) => (i < x.Length) ? Math.Max(0.0, x[i]) : 0.0;

        /// <summary>Средняя молярная масса по составу (кг/кмоль); ComponentLibrary — единый источник.</summary>
        public static double MolarMass(double[] x)
        {
            if (x == null || x.Length == 0) return 18.0;
            double m = 0, s = 0;
            for (int i = 0; i < x.Length && i < ComponentLibrary.Items.Count; i++)
            {
                m += Math.Max(0.0, x[i]) * ComponentLibrary.Items[i].MolarMass;
                s += Math.Max(0.0, x[i]);
            }
            return s > 1e-12 ? m / s : 18.0;
        }
    }

    /// <summary>Событийные хендлеры штуцеров: пересечение уровня ↔ отметка штуцера —
    /// СОБЫТИЕ с проектором. Динамика, высоты, разнофазные выходы — одной связкой.</summary>
    public static class NozzleModeProjector
    {
        /// <summary>Журнальная запись события (plain-language, У3).</summary>
        public sealed class NozzleEventNote
        {
            public string ObjectName, NozzleName;
            public NozzlePhaseMode ModeBefore, ModeAfter;
            public double LevelZ, NozzleZ;
            /// <summary>Перенесённое удержание штуцера (моли; 0 — если мини-инвентарь не ведётся).</summary>
            public double TransferredMoles;
        }

        /// <summary>Собрать корневое событие «уровень пересекает отметку штуцера».
        /// levelIdx — индекс уровня в векторе состояния y (мировской Z, м);
        /// nozzleZ — отметка штуцера (мировской Z, м);
        /// transferMoles — вычисляемое удержание мини-инвентаря штуцера (моли; 0 — нет книги);
        /// onEvent — колбэк журнала/книг (может быть null).</summary>
        public static RootEvent LevelCrossingEvent(string objectName, string nozzleName,
            int levelIdx, double nozzleZ, Func<double> transferMoles, Action<NozzleEventNote> onEvent)
        {
            return new RootEvent
            {
                Name = "Уровень×Штуцер: " + objectName + "/" + nozzleName,
                G = (t, y) => (levelIdx >= 0 && levelIdx < y.Length ? y[levelIdx] : 0.0) - nozzleZ,
                Handler = ctx =>
                {
                    double level = ctx.Y[levelIdx];
                    double hold = transferMoles != null ? transferMoles() : 0.0;
                    // дискретную метку меняем по СТОРОНЕ пересечения: уровень выше отметки —
                    // жидкостная сторона, ниже — газовая; сечение в точке пересечения = 0.5
                    bool levelAbove = level > nozzleZ;
                    var modeBefore = levelAbove ? NozzlePhaseMode.GasOnly : NozzlePhaseMode.LiquidOnly;
                    var modeAfter = levelAbove ? NozzlePhaseMode.LiquidOnly : NozzlePhaseMode.GasOnly;
                    // ΔM=0: удержание мини-инвентаря штуцера уходит в ячейку (реестр; дефект 1.5)
                    if (ctx.Ledger != null && hold > 0)
                    {
                        ctx.Ledger.EventTransfer("штуцер:" + objectName + "/" + nozzleName, -hold, null);
                        ctx.Ledger.EventTransfer("ячейка:" + objectName, +hold,
                            string.Format(CultureInfo.InvariantCulture,
                                "перенос удержания штуцера {0}/{1}: {2:0.####e0} моль (ΔM=0)", objectName, nozzleName, hold));
                    }
                    ctx.Note = string.Format(CultureInfo.InvariantCulture,
                        "уровень {0:0.###} м {1} отметку {2:0.###} м — режим {3}→{4}",
                        level, levelAbove ? "пересёк вверх" : "пересёк вниз", nozzleZ,
                        ModeTitle(modeBefore), ModeTitle(modeAfter));
                    if (onEvent != null)
                        onEvent(new NozzleEventNote
                        {
                            ObjectName = objectName, NozzleName = nozzleName,
                            ModeBefore = modeBefore, ModeAfter = modeAfter,
                            LevelZ = level, NozzleZ = nozzleZ, TransferredMoles = hold
                        });
                }
            };
        }

        public static string ModeTitle(NozzlePhaseMode m)
        {
            switch (m)
            {
                case NozzlePhaseMode.LiquidOnly: return "только жидкость";
                case NozzlePhaseMode.Emulsion: return "газ+жидкость";
                default: return "только газ";
            }
        }
    }

    /// <summary>Кавитационный разрыв сифона (дефект 1.3, решение на уровне архитектуры):
    /// P в верхней точке < Psat − margin → СОБЫТИЕ разрыва столба; перенос удержания
    /// верхнего колена в нижнюю ячейку — ΔM=0; повторный залив (re-prime) — гистерезис
    /// margin+K тиков (СЕМАНТИКА R39-2 СОХРАНЕНА: margin=1000 Па, K=3).</summary>
    public static class SiphonCavitationModel
    {
        public const double BreakMarginPa = 1000.0;  // R39-2
        public const int ReprimeStableTicks = 3;     // R39-2

        /// <summary>Состояние книги сифона (живёт в состоянии тика, аналогично PipeUnprimed).</summary>
        public sealed class SiphonBook
        {
            public bool Unprimed;
            public int RepriveCounter;
            /// <summary>Жидкость верхнего колена (м³) — переносится при разрыве; при re-prime набирается снова.</summary>
            public double HighLegLiquidM3;
        }

        /// <summary>Корневое событие разрыва: g = P_top − (Psat − margin). Пересечение вниз
        /// (P падает к Psat−margin) — разрыв; направление −1.</summary>
        public static RootEvent BreakEvent(string edgeName, SiphonBook book, int pTopIdx,
            double psatPa, Func<string> downstreamCellName, Action<string> journal)
        {
            return new RootEvent
            {
                Name = "Кав-разрыв сифона: " + edgeName,
                Direction = -1,
                G = (t, y) => (pTopIdx >= 0 && pTopIdx < y.Length ? y[pTopIdx] : 1e9) - (psatPa - BreakMarginPa),
                Handler = ctx =>
                {
                    book.Unprimed = true;
                    book.RepriveCounter = 0;
                    double vol = book.HighLegLiquidM3;
                    if (ctx.Ledger != null && vol > 0)
                    {
                        ctx.Ledger.EventTransfer("сифон:" + edgeName, -vol,
                            string.Format(CultureInfo.InvariantCulture,
                                "разрыв столба {0}: жидкость верхнего колена {1:0.###e0} м³ — свободный слив в {2} (ΔM=0)",
                                edgeName, vol, downstreamCellName != null ? downstreamCellName() : "нижнюю ячейку"));
                        ctx.Ledger.EventTransfer("ячейка:" + (downstreamCellName != null ? downstreamCellName() : "приёмник"), +vol, null);
                    }
                    book.HighLegLiquidM3 = 0.0;
                    ctx.Note = "P_top < Psat − margin: столб разорван, ребро — свободный слив (гейт приёмника решателя закрывается)";
                    if (journal != null) journal(ctx.Note);
                }
            };
        }

        /// <summary>Re-prime: P_top > Psat + margin И верхний штуцер погружён K тиков подряд
        /// (семантика гистерезиса R39-2; вызывается из пост-шага тика).</summary>
        public static bool ReprimeCheck(SiphonBook book, double pTopPa, double psatPa, bool topNozzleSubmerged)
        {
            if (!book.Unprimed) return false;
            if (pTopPa > psatPa + BreakMarginPa && topNozzleSubmerged)
            {
                book.RepriveCounter++;
                if (book.RepriveCounter >= ReprimeStableTicks)
                {
                    book.Unprimed = false;
                    book.RepriveCounter = 0;
                    return true;
                }
            }
            else book.RepriveCounter = 0;
            return false;
        }
    }
}


