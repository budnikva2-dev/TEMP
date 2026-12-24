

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

        private struct Snap { public double Q, XW, XN2, NW, NN2, L, P; public int Err; public double Bound, Hb, BodyH, HF; public double WaterShare, GasShare; public double WL; public double Rho, Redge; public double Pa, Pb, Za, Zb; public string Edges; } // v58.4.1 | v58.9.12 | v58.9.20 | v58.9.22 | v58.9.26 | v58.9.31 | v58.9.32: Edges — дамп всех рёбер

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
            // v58.9.25: трёхфазная сцена для среза L/W — настоящая УВ-фаза (толуол) над водой.
            // Без неё вся жидкость — вода, WL≡L, и заявленный УВ-слой терялся при первом разбиении.
            if (waterFrac.HasValue)
            {
                tank.WaterLevel = Math.Min(tank.LiquidLevel, waterFrac.Value);
                EnsureLen(tank.LiquidComposition);
                int iTol = IdxOf("Толуол");
                if (iTol < 0) iTol = ComponentLibrary.Items.FindIndex(c => (c.Name ?? "").IndexOf("толуол", StringComparison.OrdinalIgnoreCase) >= 0);
                if (iTol < 0) throw new InvalidOperationException("в библиотеке нет «Толуол» — эталон среза L/W невозможен");
                for (int k = 0; k < tank.LiquidComposition.Count; k++) tank.LiquidComposition[k] = 0.0;
                tank.LiquidComposition[iTol] = 1.0;
            }
            var snaps = new List<Snap>();
            for (int t = 1; t <= ticks; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, SimSettings(miniInv), state, 1.0);
                state.ObjectMoles.TryGetValue(tank.Id, out var N);
                var node = r.Nodes.FirstOrDefault(n => n.ObjId == tank.Id && n.NozzleId == nz.Id);
                var mf = node?.MoleFractions;
                // v58.9.31: концы дренажного ребра — давления узлов и отметки
                var eD = r.Edges.FirstOrDefault(e => e.ConnId == idC);
                int iaD = (eD != null) ? eD.IndexA : -1; int ibD = (eD != null) ? eD.IndexB : -1;
                int otherD = (iaD >= 0 && r.Nodes[iaD].ObjId == tank.Id) ? ibD : iaD;
                double PbTick = (otherD >= 0 && otherD < r.Nodes.Count) ? r.Nodes[otherD].Pressure : double.NaN;
                // v58.9.20: доли СЕЧЕНИЯ штуцера — тот же источник, что движок и V5510/11.
                double hLiq20 = Nozzle.LevelWorldZ(tank, tank.LiquidLevel);
                double hWat20 = Nozzle.LevelWorldZ(tank, Math.Max(0.0, Math.Min(tank.LiquidLevel, tank.WaterLevel)));
                double zNz20 = Nozzle.LevelWorldZ(tank, nz.HeightFrac);
                var ph20 = TemperaturePropagator.NozzlePhaseShares(hWat20, hLiq20, zNz20, 0.0, true, nz.Diameter);
                double waterShare20 = ph20.wW;
                double gasShare20 = Math.Max(0.0, 1.0 - ph20.wHc);
                snaps.Add(new Snap
                {
                    Q = r.Edges.Where(e => e.ConnId == idC).Select(e => e.Q).FirstOrDefault(),
                    Rho = r.Edges.Where(e => e.ConnId == idC).Select(e => e.Density).FirstOrDefault(), // v58.9.26
                    Redge = r.Edges.Where(e => e.ConnId == idC).Select(e => e.R).FirstOrDefault(), // v58.9.26
                    Pa = node != null ? node.Pressure : double.NaN, // v58.9.31
                    Pb = PbTick, Za = (eD != null) ? eD.Za : 0.0, Zb = (eD != null) ? eD.Zb : 0.0, // v58.9.31
                    Edges = string.Join(" | ", r.Edges.Select(e => $"c{e.ConnId} D={e.Diameter:0.####} R={e.R:E2} Q={e.Q:E2} rho={e.Density:0.#} z={e.Za:0.##}/{e.Zb:0.##} weirSign={e.WeirSign} weirQpot={e.WeirQPotDiag:E4}")), // v58.9.35
                    XW = (mf != null && mf.Sum() > 1e-9) ? mf[iW] : double.NaN,
                    XN2 = (mf != null && mf.Sum() > 1e-9) ? mf[iN2] : double.NaN,
                    NW = N != null ? N[iW] : 0.0,
                    NN2 = N != null ? N[iN2] : 0.0,
                    L = tank.LiquidLevel, WL = tank.WaterLevel, // v58.9.22
                    P = tank.GasPressure,
                    Err = r.Errors.Count,
                    Bound = bound, Hb = hb, BodyH = bodyH, HF = nz.HeightFrac, // v58.4.1 | v58.9.12
                    WaterShare = waterShare20, GasShare = gasShare20 // v58.9.20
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
            Assert.True(s[0].WaterShare > 0.1 && s[0].WaterShare < 0.4, $"доля воды по сечению не частичная: waterShare={s[0].WaterShare:0.#####} | L={s[0].L:0.#####} WL={s[0].WL:0.#####} HF={s[0].HF:0.###} hb={s[0].Hb:0.####} bodyH={s[0].BodyH:0.####} верх_воды_от_штуцера_мм={(s[0].WL - s[0].HF) * s[0].BodyH * 1000:0.##} уровень_от_штуцера_мм={(s[0].L - s[0].HF) * s[0].BodyH * 1000:0.##} | rho_ребра={s[0].Rho:0.###} R_ребра={s[0].Redge:E3} Q_ребра={s[0].Q:E3} | Pa={s[0].Pa:0.#####} Pb={s[0].Pb:0.#####} Za={s[0].Za:0.####} Zb={s[0].Zb:0.####} | рёбра: {s[0].Edges}"); // v58.9.32 TEMP-DIAG
            // Молевой учёт согласован с долей: доля воды в молевом уходе ∈ (0.03, 0.6) полного потока
            double dNW = s[0].NW - s[1].NW;
            double frac = dNW / Math.Max(1e-12, q * rhoPerMol);
            Assert.True(frac > 0.03 && frac < 0.6, $"доля воды в молевом уходе не частичная: {frac:0.###} (0=нет воды, 1=весь поток вода)");
            // Согласованность: доля молей ≈ доле в составе узла (±0.2 — интеграл по подшагам)
            Assert.True(Math.Abs(frac - s[0].WaterShare) <= 0.2, $"объёмный учёт и доля сечения не согласованы: доля объёма {frac:0.###} vs waterShare {s[0].WaterShare:0.###}");
        }

        // ---- 2) Прорыв докатывается до конца зоны релаксации и завершается ----
        [Fact]
        public void SectionFractions_BreakthroughEndsBelowRelaxZone()
        {
            // Уровень 0.60 → пересекает штюцер 0.5 → с долями сечения вода выходит плавно,
            // и уровень докатывается до нижней границы зоны релаксации (граница из геометрии штуцера, v58.4.1) —
            // в v55.10 (жёсткие зоны) уровень застревал на 0.499 навсегда.
            const double sinkP = 0.2; // приёмник дренажа, бар (тот же, что в v58.9.7)
            var s = Run(0.60, 0.2, 10.0, sinkP, 20, miniInv: true); // v58.9.7: откат dDrain=0.2 (гидравлика baseline сохранена)
            Assert.All(s, x => Assert.Equal(0, x.Err));
            int tEnd = -1;
            for (int i = 0; i < s.Count; i++)
                if (s[i].L <= s[i].Bound) { tEnd = i; break; } // v58.4.1: граница из геометрии штуцера
            Assert.True(tEnd > 0, $"уровень не докатился до конца зоны релаксации (L_min={s.Min(x => x.L):0.####}) — прорыв не завершён");
            double nWEnd = s[tEnd].NW, lEnd0 = s[tEnd].L;
            for (int t = tEnd + 1; t < s.Count; t++)
            {
                // x_N2 дрейфует по Раулю (пары воды растут при падении P подушки): порог 0.8
                Assert.True(s[t].GasShare >= 0.8, $"после прорыва газ не идёт: t={t + 1} gasShare={s[t].GasShare:0.###} | L_min={s.Min(x => x.L):0.#####} bound={s[0].Bound:0.#####} tEnd={tEnd}"); // v58.9.20
                // асимптотический хвост: моли воды убывают СОГЛАСОВАННО с уровнем, но медленно
                Assert.True(Math.Abs(s[t].NW - nWEnd) <= 0.02 * Math.Max(1e-9, nWEnd), $"вода уходит после конца зоны релаксации: t={t + 1} N_W={s[t].NW:0.#}");
                Assert.True(Math.Abs(s[t].L - lEnd0) <= 0.01, $"уровень дрейфует больше 0.01 после конца зоны релаксации: t={t + 1} L={s[t].L:0.####}");
                // v2.3-п2 (закон §4.6, один хозяин давления): прежний ассерт «P строго падает
                // каждый тик» пиннил СТАРУЮ архитектуру, где подушка независимо релаксировала
                // к Psat (0.032 бар) мимо приёмника. При едином узле пассивный сосуд между
                // границами обязан сойтись к давлению приёмника (sinkP=0.2); после выхода на
                // приёмник P может чуть подрасти снизу (замер t=17: 0.196894→0.196894 на 1.83e-6).
                // Проверяем тот же физический смысл, не ослабляя: подушка не может подняться
                // выше приёмника и обязана выйти на него к концу прогона.
                // Было: Assert.True(s[t].P < s[t - 1].P + 1e-9, "P подушки должна падать: ...").
                if (s[t].P > sinkP + 0.01)
                    Assert.True(s[t].P <= s[t - 1].P + 1e-9,
                        $"P подушки ещё выше приёмника и не падает: t={t + 1} P={s[t].P:0.######} P_prev={s[t - 1].P:0.######} sinkP={sinkP:0.####} | L={s[t].L:0.#####} WL={s[t].WL:0.#####} | траектория P/Q: {string.Join(" ", s.Select((x, i) => $"t{i + 1}={x.P:0.####}/{x.Q:0.#####}"))}");
                else
                    Assert.True(s[t].P <= sinkP + 0.01,
                        $"P подушки выше приёмника в установившейся полосе: t={t + 1} P={s[t].P:0.######} sinkP={sinkP:0.####} | L={s[t].L:0.#####} WL={s[t].WL:0.#####} | траектория P/Q: {string.Join(" ", s.Select((x, i) => $"t{i + 1}={x.P:0.####}/{x.Q:0.#####}"))}");
            }
            Assert.True(Math.Abs(s[s.Count - 1].P - sinkP) <= 0.01,
                $"P подушки не вышла на приёмник к концу прогона: P={s[s.Count - 1].P:0.######} sinkP={sinkP:0.####} | траектория P/Q: {string.Join(" ", s.Select((x, i) => $"t{i + 1}={x.P:0.####}/{x.Q:0.#####}"))}");
            // v58.9.12: окончательный уровень — оконно-относительный (1–2 полуширины ниже штуцера)
            double L_last = s.Last().L;
            double loB = s[0].HF - 2.0 * s[0].Hb / s[0].BodyH;
            double hiB = s[0].HF - 0.5 * s[0].Hb / s[0].BodyH;
            Assert.True(L_last >= loB && L_last <= hiB,
                $"L_last={L_last:0.#####} вне окна [{loB:0.#####}, {hiB:0.#####}] (hb={s[0].Hb:0.####}, bodyH={s[0].BodyH:0.####})");
        }

        // ==== v58.9.24: три границы раздела фаз на срезе штуцера ====
        // Доли: газ = 1 − wHc, УВ-жидкость = wHc − wW, вода = wW. При высоте фазы L = 0
        // (углеводородов нет) верх воды совпадает с общим уровнем → wW = wHc → УВ = 0 тождественно.
        private static (SceneObject tank, Nozzle nz, double bodyH, double hb) Geom3(double hFrac, double dNz)
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            var tank = new SceneObject { Kind = ObjectKind.Separator, Name = "Геом-3ф", X = 0, Y = 0, HeightOverride = 6.0f, VesselDiameter = 1.5, Temperature = 25.0 };
            var nz = Nz("probe", hFrac, dNz);
            tank.Nozzles.Add(nz);
            double bodyH = Nozzle.LevelWorldZ(tank, 1.0) - Nozzle.LevelWorldZ(tank, 0.0);
            double hb = Math.Max(0.01, Math.Min(0.10, 0.5 * dNz));
            return (tank, nz, bodyH, hb);
        }

        private static (double g, double hc, double w) Shares3(double hWater, double hLiq, double z, double dNz)
        {
            var ph = TemperaturePropagator.NozzlePhaseShares(hWater, hLiq, z, 0.0, true, dNz);
            double w3 = Math.Max(0.0, ph.wW);
            double hc3 = Math.Max(0.0, ph.wHc - ph.wW);
            double g3 = Math.Max(0.0, 1.0 - ph.wHc);
            return (g3, hc3, w3);
        }

        // ---- граница G/L: трёхфазное содержание, штуцер на верхе УВ-жидкости ----
        [Fact]
        public void SectionShares_Boundary_G_L()
        {
            var (tank, nz, bodyH, hb) = Geom3(0.50, 0.2);
            tank.WaterLevel = 0.30; tank.LiquidLevel = 0.50;
            double z = Nozzle.LevelWorldZ(tank, nz.HeightFrac);
            double hW = Nozzle.LevelWorldZ(tank, tank.WaterLevel);
            double hL = Nozzle.LevelWorldZ(tank, tank.LiquidLevel);
            var (g, hc, w) = Shares3(hW, hL, z, nz.Diameter);
            Assert.True(Math.Abs(g + hc + w - 1.0) <= 1e-9, $"сумма долей не 1: G={g:0.#####} L={hc:0.#####} W={w:0.#####}");
            Assert.True(Math.Abs(g - 0.5) <= 0.02, $"на границе G/L газ ~0.5: G={g:0.#####} (bodyH={bodyH:0.####} hb={hb:0.####})");
            Assert.True(Math.Abs(hc - 0.5) <= 0.02, $"на границе G/L УВ-жидкость ~0.5: L={hc:0.#####}");
            Assert.True(w <= 0.01, $"вода не должна доходить до штуцера на границе G/L: W={w:0.#####}");
            var up = Shares3(hW, hL, z + 2.0 * hb, nz.Diameter);
            var dn = Shares3(hW, hL, z - 2.0 * hb, nz.Diameter);
            Assert.True(up.g >= 0.98, $"выше окна на 2·hb — чистый газ: G={up.g:0.#####}");
            Assert.True(dn.hc >= 0.98, $"ниже окна на 2·hb — чистая УВ-жидкость: L={dn.hc:0.#####}");
        }

        // ---- граница L/W: трёхфазное содержание, штуцер на верхе водяного слоя ----
        [Fact]
        public void SectionShares_Boundary_L_W()
        {
            var (tank, nz, bodyH, hb) = Geom3(0.50, 0.2);
            tank.WaterLevel = 0.50; tank.LiquidLevel = 0.70;
            double z = Nozzle.LevelWorldZ(tank, nz.HeightFrac);
            double hW = Nozzle.LevelWorldZ(tank, tank.WaterLevel);
            double hL = Nozzle.LevelWorldZ(tank, tank.LiquidLevel);
            var (g, hc, w) = Shares3(hW, hL, z, nz.Diameter);
            Assert.True(Math.Abs(g + hc + w - 1.0) <= 1e-9, $"сумма долей не 1: G={g:0.#####} L={hc:0.#####} W={w:0.#####}");
            Assert.True(Math.Abs(w - 0.5) <= 0.02, $"на границе L/W вода ~0.5: W={w:0.#####} (bodyH={bodyH:0.####} hb={hb:0.####})");
            Assert.True(Math.Abs(hc - 0.5) <= 0.02, $"на границе L/W УВ-жидкость ~0.5: L={hc:0.#####}");
            Assert.True(g <= 0.01, $"газ не должен доходить до штуцера на границе L/W: G={g:0.#####}");
            var up = Shares3(hW, hL, z + 2.0 * hb, nz.Diameter);
            var dn = Shares3(hW, hL, z - 2.0 * hb, nz.Diameter);
            Assert.True(up.hc >= 0.98, $"выше окна на 2·hb — чистая УВ-жидкость: L={up.hc:0.#####}");
            Assert.True(dn.w >= 0.98, $"ниже окна на 2·hb — чистая вода: W={dn.w:0.#####}");
        }

        // ---- граница G/W: углеводородов нет, высота фазы L = 0 ----
        [Fact]
        public void SectionShares_Boundary_G_W_NoHC()
        {
            var (tank, nz, bodyH, hb) = Geom3(0.50, 0.2);
            tank.WaterLevel = 0.50; tank.LiquidLevel = 0.50; // высота УВ-фазы = 0
            double z = Nozzle.LevelWorldZ(tank, nz.HeightFrac);
            double hW = Nozzle.LevelWorldZ(tank, tank.WaterLevel);
            double hL = Nozzle.LevelWorldZ(tank, tank.LiquidLevel);
            var (g, hc, w) = Shares3(hW, hL, z, nz.Diameter);
            Assert.True(Math.Abs(g + hc + w - 1.0) <= 1e-9, $"сумма долей не 1: G={g:0.#####} L={hc:0.#####} W={w:0.#####}");
            Assert.True(hc <= 1e-9, $"при высоте фазы L=0 УВ-доля обязана быть нулём: L={hc:0.########}");
            Assert.True(Math.Abs(w - 0.5) <= 0.02, $"на границе G/W вода ~0.5: W={w:0.#####} (bodyH={bodyH:0.####} hb={hb:0.####})");
            Assert.True(Math.Abs(g - 0.5) <= 0.02, $"на границе G/W газ ~0.5: G={g:0.#####}");
            var up = Shares3(hW, hL, z + 2.0 * hb, nz.Diameter);
            var dn = Shares3(hW, hL, z - 2.0 * hb, nz.Diameter);
            Assert.True(up.g >= 0.98, $"выше окна на 2·hb — чистый газ: G={up.g:0.#####}");
            Assert.True(dn.w >= 0.98, $"ниже окна на 2·hb — чистая вода: W={dn.w:0.#####}");
        }
    }
}

