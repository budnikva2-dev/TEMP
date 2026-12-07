
// Эталон п.6 (карта Э3, завершение): ДОЛИ СЕЧЕНИЯ в Q выхода — фазы делят расход
// по занятости сечения с релаксацией ±0.2 м; молевой учёт выхода (K=1 и подшаги)
// и фазный состав узла (phase51) выходят из ОДНИХ долей (согласованность п.7 —
// «вода из ниоткуда» невозможна). Прорыв докатывается до конца зоны релаксации —
// «застревание» уровня на высоте штюцера исключено.
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class IntegrationProbeV5512Tests
    {
        private static int IdxOf(string name)
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            return ComponentLibrary.Items.FindIndex(c => string.Equals((c.Name ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase));
        }

        private static void EnsureLen(List<double> list)
        {
            while (list.Count < ComponentLibrary.MaxComponents) list.Add(0.0);
        }

        private static HydraulicSettings SimSettings(bool miniInv)
        {
            return new HydraulicSettings { MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001, SimMode = true, DynamicCapacity = true, PipeInventory = true, TimeStepSeconds = 1.0, PhaseSubsteps = 5, NozzleMiniInventory = miniInv, AddNoise = false };
        }

        private static Nozzle Nz(string name, double hFrac, double d)
        {
            return new Nozzle(name, NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = hFrac, Diameter = d };
        }

        private static (List<SceneObject> objs, List<SceneConnection> conns, SceneObject tank) Scene(double lvl0, double dDrain, double lDrain, double sinkP)
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iW = IdxOf("Вода");
            var sink = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Сток", X = 900, Y = 0, Pressure = sinkP, Temperature = 25.0 };
            sink.Composition[iW] = 1.0; sink.EnsureDefaultNozzles();
            var tank = new SceneObject { Kind = ObjectKind.Separator, Name = "Сеп-П6", X = 400, Y = 0, HeightOverride = 6.0f, VesselDiameter = 1.5, LiquidLevel = lvl0, WaterLevel = lvl0, GasPressure = 1.5, Temperature = 25.0 };
            tank.LiquidComposition[iW] = 1.0;
            EnsureLen(tank.WaterComposition); tank.WaterComposition[iW] = 1.0;
            tank.VaporComposition[IdxOf("Азот")] = 1.0;
            tank.Composition[iW] = 1.0;
            tank.Nozzles.Add(Nz("drain", 0.5, dDrain));
            var c = new SceneConnection { Name = "Дренаж", FromId = tank.Id, ToId = sink.Id, FromPort = "drain", ToPort = "main", Diameter = dDrain, Length = lDrain, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            return (new List<SceneObject> { sink, tank }, new List<SceneConnection> { c }, tank);
        }

        private struct Snap { public double Q, XW, XN2, NW, NN2, L, P; public int Err; public double Bound, Hb, BodyH, HF; } // v58.4.1 | v58.9.12: HF — HeightFrac штуцера для оконного ассерта

        private static List<Snap> Run(double lvl0, double dDrain, double lDrain, double sinkP, int ticks, bool miniInv, double? waterFrac = null)
        {
            var (objs, conns, tank) = Scene(lvl0, dDrain, lDrain, sinkP);
            int idC = conns[0].Id;
            int iW = IdxOf("Вода"), iN2 = IdxOf("Азот");
            var state = new SimulationState();
            var nz = tank.Nozzles.First(n => n.Name == "drain");
            // v58.4.1: граница зоны релаксации из геометрии штуцера (без констант движка)
            double bodyH = Nozzle.LevelWorldZ(tank, 1.0) - Nozzle.LevelWorldZ(tank, 0.0);
            double dNz = nz.Diameter; // v58.9.7: полувысота зоны — от ДИАМЕТРА ШТУЦЕРА (не трубы)
            // v58.9.8: 0.5·D — окно движка (Р-В3); тест моделирует ТО ЖЕ окно.
            double hb = Math.Max(0.01, Math.Min(0.10, 0.5 * dNz)); // v58.9.7: 0.25·dNz (0.5 давало прежнюю константу 0.1 при dNz=0.2)
            // v58.9.12: прорыв завершён, когда уровень ушёл на полуширину
            // окна ниже штуцера: при Δ=−hb отток ≤2% жидкости (tanh(−2)=−0.964).
            // Граница 2·hb при tanh недостижима — уровень асимптотирует раньше.
            double bound = nz.HeightFrac - 1.0 * hb / bodyH;
            // v58.4.1: водяной слой внутрь окна штуцера — до цикла тиков (WaterLevel <= LiquidLevel)
            if (waterFrac.HasValue) tank.WaterLevel = Math.Min(tank.LiquidLevel, waterFrac.Value);
            var snaps = new List<Snap>();
            for (int t = 1; t <= ticks; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, SimSettings(miniInv), state, 1.0);
                state.ObjectMoles.TryGetValue(tank.Id, out var N);
                var node = r.Nodes.FirstOrDefault(n => n.ObjId == tank.Id && n.NozzleId == nz.Id);
                var mf = node?.MoleFractions;
                snaps.Add(new Snap
                {
                    Q = r.Edges.Where(e => e.ConnId == idC).Select(e => e.Q).FirstOrDefault(),
                    XW = (mf != null && mf.Sum() > 1e-9) ? mf[iW] : double.NaN,
                    XN2 = (mf != null && mf.Sum() > 1e-9) ? mf[iN2] : double.NaN,
                    NW = N != null ? N[iW] : 0.0,
                    NN2 = N != null ? N[iN2] : 0.0,
                    L = tank.LiquidLevel,
                    P = tank.GasPressure,
                    Err = r.Errors.Count,
                    Bound = bound, Hb = hb, BodyH = bodyH, HF = nz.HeightFrac // v58.4.1 | v58.9.12
                });
            }
            return snaps;
        }

        // ---- 1) Частичная доля воды в выходе: уровень на 0.1 м ниже штюцера → wW ≈ 0.25 ----
        [Fact]
        public void SectionFractions_PartialWaterSlice()
        {
            // Штюцер 0.5 (z≈3.0 м), уровень 0.4833 (≈2.9 м) — внутри зоны релаксации ±0.2 м:
            // wW = (2.9 − 3.0 + 0.2)/0.4 = 0.25 — четверть сечения — вода, три четверти — газ.
            // v58.4.1: HeightFrac штуцера drain = 0.5 (Nz("drain", 0.5, ...) в Scene) — водяной слой внутрь окна
            // v58.9.7: уровень 0.52 — водяной верх РОВНО на отметке штуцера (0.5), wW≈0.5
            // v58.4.2: уровень 0.52, водяной верх 0.498 при штуцере 0.5 → Δ=−0.00987 м, hb=0.025,
            // δ=0.0125 → wW = 0.5(1+tanh(−0.79)) = 0.171 — частичный отбор (0.4833 давал зазор ~1.6·hb)
            var s = Run(0.52, 0.05, 100.0, 1.0, 3, miniInv: false, waterFrac: 0.498);
            Assert.All(s, x => Assert.Equal(0, x.Err));
            int iW = IdxOf("Вода");
            var xWaterOnly = new double[ComponentLibrary.MaxComponents]; xWaterOnly[iW] = 1.0;
            double rhoW = HydraulicEngine.CalculateLiquidDensity(xWaterOnly, 25.0);
            double rhoPerMol = rhoW / ComponentLibrary.Items[iW].MolarMass;
            double q = Math.Abs(s[0].Q);
            Assert.True(q > 1e-6, $"дренаж не течёт: q={q:0.#####}");
            // Фазный состав узла — долевой: доля воды в переходной зоне частичная
            Assert.True(s[0].XW > 0.1 && s[0].XW < 0.4, $"состав узла не долевой: x_вода={s[0].XW:0.###} (ожидали ~0.2 в зоне релаксации)");
            // Молевой учёт согласован с долей: доля воды в молевом уходе ∈ (0.03, 0.6) полного потока
            double dNW = s[0].NW - s[1].NW;
            double frac = dNW / Math.Max(1e-12, q * rhoPerMol);
            Assert.True(frac > 0.03 && frac < 0.6, $"доля воды в молевом уходе не частичная: {frac:0.###} (0=нет воды, 1=весь поток вода)");
            // Согласованность: доля молей ≈ доле в составе узла (±0.2 — интеграл по подшагам)
            Assert.True(Math.Abs(frac - s[0].XW) <= 0.2, $"молевой учёт и состав узла не согласованы: доля молей {frac:0.###} vs x_вода {s[0].XW:0.###}");
        }

        // ---- 2) Прорыв докатывается до конца зоны релаксации и завершается ----
        [Fact]
        public void SectionFractions_BreakthroughEndsBelowRelaxZone()
        {
            // Уровень 0.60 → пересекает штюцер 0.5 → с долями сечения вода выходит плавно,
            // и уровень докатывается до нижней границы зоны релаксации (граница из геометрии штуцера, v58.4.1) —
            // в v55.10 (жёсткие зоны) уровень застревал на 0.499 навсегда.
            var s = Run(0.60, 0.2, 10.0, 0.2, 20, miniInv: true); // v58.9.7: откат dDrain=0.2 (гидравлика baseline сохранена)
            Assert.All(s, x => Assert.Equal(0, x.Err));
            int tEnd = -1;
            for (int i = 0; i < s.Count; i++)
                if (s[i].L <= s[i].Bound) { tEnd = i; break; } // v58.4.1: граница из геометрии штуцера
            Assert.True(tEnd > 0, $"уровень не докатился до конца зоны релаксации (L_min={s.Min(x => x.L):0.####}) — прорыв не завершён");
            double nWEnd = s[tEnd].NW, lEnd0 = s[tEnd].L;
            for (int t = tEnd + 1; t < s.Count; t++)
            {
                // x_N2 дрейфует по Раулю (пары воды растут при падении P подушки): порог 0.8
                Assert.True(s[t].XN2 >= 0.8, $"после прорыва газ не идёт: t={t + 1} x_N2={s[t].XN2:0.###} | L_min={s.Min(x => x.L):0.#####} bound={s[0].Bound:0.#####} tEnd={tEnd}"); // v58.9.9 TEMP-DIAG
                // асимптотический хвост: моли воды убывают СОГЛАСОВАННО с уровнем, но медленно
                Assert.True(Math.Abs(s[t].NW - nWEnd) <= 0.02 * Math.Max(1e-9, nWEnd), $"вода уходит после конца зоны релаксации: t={t + 1} N_W={s[t].NW:0.#}");
                Assert.True(Math.Abs(s[t].L - lEnd0) <= 0.01, $"уровень дрейфует больше 0.01 после конца зоны релаксации: t={t + 1} L={s[t].L:0.####}");
                Assert.True(s[t].P < s[t - 1].P + 1e-9, $"P подушки должна падать: t={t + 1} P={s[t].P:0.###}");
            }
            // v58.9.12: окончательный уровень — оконно-относительный (1–2 полуширины ниже штуцера)
            double L_last = s.Last().L;
            double loB = s[0].HF - 2.0 * s[0].Hb / s[0].BodyH;
            double hiB = s[0].HF - 0.5 * s[0].Hb / s[0].BodyH;
            Assert.True(L_last >= loB && L_last <= hiB,
                $"L_last={L_last:0.#####} вне окна [{loB:0.#####}, {hiB:0.#####}] (hb={s[0].Hb:0.####}, bodyH={s[0].BodyH:0.####})");
        }
    }
}


