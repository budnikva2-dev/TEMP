

// Эталон п.87: кламп расхода газа на границе Tank/Sep по инвентарю подушки
// (проба п.7: сеть требовала 27480 м³/ч при запасе 0.36 кмоль — подушка выгорала за
// тик, обратный поток задувал воду: N_W ×9, P до 200 бар кламп).
//  1) Кламп срабатывает: Q газа ≤ N_G·R·T/(P·dt); воды в ёмкость НЕ задувается;
//     уровень не «заливается» обратно; без взрывов.
//  2) Регрессия: сценарий с низким стоком (0.2 бар) — кламп не трогает штатный режим
//     (поведение v55.10 сохранено).
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class IntegrationProbeV5511Tests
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

        private static HydraulicSettings SimSettings()
        {
            return new HydraulicSettings { MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001, SimMode = true, DynamicCapacity = true, PipeInventory = true, TimeStepSeconds = 1.0, PhaseSubsteps = 5, NozzleMiniInventory = true, AddNoise = false };
        }

        private static Nozzle Nz(string name, double hFrac, double d)
        {
            return new Nozzle(name, NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = hFrac, Diameter = d };
        }

        private static (List<SceneObject> objs, List<SceneConnection> conns, SceneObject tank) Scene(double lvl0, double sinkP, double dDrain)
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iW = IdxOf("Вода");
            var sink = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Сток", X = 900, Y = 0, Pressure = sinkP, Temperature = 25.0 };
            sink.Composition[iW] = 1.0; sink.EnsureDefaultNozzles();
            var tank = new SceneObject { Kind = ObjectKind.Separator, Name = "Сеп-П87", X = 400, Y = 0, HeightOverride = 6.0f, VesselDiameter = 1.5, LiquidLevel = lvl0, WaterLevel = lvl0, GasPressure = 1.5, Temperature = 25.0 };
            tank.LiquidComposition[iW] = 1.0;
            EnsureLen(tank.WaterComposition); tank.WaterComposition[iW] = 1.0;
            tank.VaporComposition[IdxOf("Азот")] = 1.0;
            tank.Composition[iW] = 1.0;
            tank.Nozzles.Add(Nz("drain", 0.5, dDrain));
            var c = new SceneConnection { Name = "Дренаж", FromId = tank.Id, ToId = sink.Id, FromPort = "drain", ToPort = "main", Diameter = dDrain, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            return (new List<SceneObject> { sink, tank }, new List<SceneConnection> { c }, tank);
        }

       private struct Snap { public double Q, XN2, NW, NN2, L, P; public int Err; public double Bound, Hb, BodyH, DNz; public double GasShare; } // v58.9.16: GasShare — доля газа по СЕЧЕНИЮ

        private static List<Snap> Run(double lvl0, double sinkP, double dDrain, int ticks)
        {
            var (objs, conns, tank) = Scene(lvl0, sinkP, dDrain);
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
            var snaps = new List<Snap>();
            for (int t = 1; t <= ticks; t++)
            {
                var r = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
                state.ObjectMoles.TryGetValue(tank.Id, out var N);
                var node = r.Nodes.FirstOrDefault(n => n.ObjId == tank.Id && n.NozzleId == nz.Id);
                // v58.9.16: прорыв фазы — критерий по СЕЧЕНИЮ, не по молям.
                // При уровне ниже штуцера доля газа по сечению >0.5, а мольная доля
                // азота остаётся ~0.04: вода плотная и легкомолекулярная.
                double hLiq16 = Nozzle.LevelWorldZ(tank, tank.LiquidLevel);
                double hWat16 = Nozzle.LevelWorldZ(tank, Math.Max(0.0, Math.Min(tank.LiquidLevel, tank.WaterLevel)));
                // Позиция штуцера берётся из HeightFrac: модельный TechScheme.Nozzle не имеет GetWorldPosition.
                double zNz16 = Nozzle.LevelWorldZ(tank, nz.HeightFrac);
                var ph16 = TemperaturePropagator.NozzlePhaseShares(hWat16, hLiq16, zNz16, 0.0, true, nz.Diameter);
                double gasShare16 = Math.Max(0.0, 1.0 - ph16.wHc);
                snaps.Add(new Snap
                {
                    Q = r.Edges.Where(e => e.ConnId == idC).Select(e => e.Q).FirstOrDefault(),
                    XN2 = (node?.MoleFractions != null && node.MoleFractions.Sum() > 1e-9) ? node.MoleFractions[iN2] : double.NaN,
                    NW = N != null ? N[iW] : 0.0,
                    NN2 = N != null ? N[iN2] : 0.0,
                    L = tank.LiquidLevel,
                    P = tank.GasPressure,
                    Err = r.Errors.Count,
                    Bound = bound, Hb = hb, BodyH = bodyH, DNz = dNz, GasShare = gasShare16 // v58.9.16
                });
            }
            return snaps;
        }

        // ---- 1) Кламп: подушка не выгорает «в минус», вода не задувается ----
        [Fact]
        public void GasInv_Clamp_StopsPadOverdraw()
        {
            var s = Run(0.30, 1.0, 0.2, 10); // дегенеративный сценарий A2 (проба п.7)
            Assert.All(s, x => Assert.Equal(0, x.Err));
            // Кламп сработал: расход газа тика 1 не выше инвентаря подушки
            int iN2 = IdxOf("Азот");
            double mVap = 0.0;
            var (_, _, tk2) = Scene(0.30, 1.0, 0.2);
            var vc = tk2.VaporComposition;
            if (vc != null && vc.Sum() > 1e-9)
            {
                double sv = vc.Sum();
                for (int i = 0; i < vc.Count && i < ComponentLibrary.Items.Count; i++)
                    if (vc[i] > 1e-9) mVap += (vc[i] / sv) * ComponentLibrary.Items[i].MolarMass;
            }
            // PVT-инвентарь подушки (идеальный газ, как в клампе v55.11):
            double vGas0 = Math.Max(0.01, 1.0 - 0.30) * Math.Max(1e-9, tk2.Volume);
            double pKPa = 1.5 * 100.0;
            double nGas0 = pKPa * vGas0 / (8.314 * (25.0 + 273.15));
            // кламп не выдувает газ ниже давления приёмника (сток 1.0 бар)
            double nMin0 = 1.0 * 100.0 * vGas0 / (8.314 * (25.0 + 273.15));
            double qLim = Math.Max(0.0, nGas0 - nMin0) * 8.314 * (25.0 + 273.15) / (pKPa * 1.0) * 3600.0; // м³/ч
            Assert.True(s[0].Q <= qLim * 1.05 + 1e-9, $"кламп газа не сработал: Q={s[0].Q:0.#} > инвентаря {qLim:0.#} м³/ч");
            Assert.True(s[0].Q > 0, "вентиляция не идёт");
            // Вода НЕ задувается взрывом (раньше N_W ×9 за тик); допустим лёгкий приток —
            // изотермическое сжатие подушки входящим объёмом (V_G·ΔP/P ≈ 12 %)
            double nW0 = s[0].NW;
            Assert.All(s, x => Assert.True(x.NW <= 1.15 * nW0, $"вода задувается обратным потоком: N_W={x.NW:0.#} > {1.15 * nW0:0.#}"));
            // Нет взрывов: P не упирается в кламп 200 бар; уровень не «заливается» обратно
            Assert.All(s, x => Assert.True(x.P < 3.0, $"P взлетело до {x.P:0.#} бар (осцилляция выгорания)"));
            Assert.All(s, x => Assert.True(x.L <= 0.45, $"уровень залит обратно: L={x.L:0.###}"));
            // Инвентарь подушки не уходит в минус
            Assert.All(s, x => Assert.True(x.NN2 >= -1e-9, "моли азота ушли в минус"));
            // Подушка выровнялась к давлению стока (кламп не выдувает ниже приёмника):
            // разворота потока нет — вода не засасывается обратно
            Assert.True(Math.Abs(s[1].P - 1.0) < 0.15, $"P(2)={s[1].P:0.###} не выровнялась к стоку 1.0 бар");
            Assert.All(s.Skip(1), x => Assert.True(Math.Abs(x.P - 1.0) < 0.15, $"P={x.P:0.###} не у стока 1.0 бар"));
            Assert.True(Math.Abs(s[1].Q) < 0.25 * Math.Abs(s[0].Q) + 1e-9, $"расход не затух: Q(2)={s[1].Q:0.#} при Q(1)={s[0].Q:0.#}");
        }

        // ---- 2) Регрессия: низкий сток (0.2 бар) — кламп не трогает штатный режим ----
        [Fact]
        public void GasInv_Clamp_OffNormalRegime()
        {
            var s = Run(0.60, 0.2, 0.2, 20); // v58.9.7: откат dDrain=0.2 (гидравлика baseline сохранена)
            Assert.All(s, x => Assert.Equal(0, x.Err));
            // До пересечения вода выходит (штатный дренаж, кламп не задействован)
            Assert.True(s[0].GasShare < 0.1, $"до пересечения должна идти вода: gasShare={s[0].GasShare:0.###}");
            Assert.True(s[2].L < 0.5, $"уровень не дошёл до штюцера: L(3)={s[2].L:0.###}");
            int tStar = -1;
            for (int i = 0; i < s.Count; i++) if (s[i].GasShare > 0.5) { tStar = i; break; }
            Assert.InRange(tStar, 1, 5);
            // До пересечения вода выходит (штатный дренаж, кламп не задействован)
            Assert.True(s[0].GasShare < 0.1, $"до пересечения должна идти вода: gasShare={s[0].GasShare:0.###}");
            Assert.True(s[2].L < 0.5, $"уровень не дошёл до штюцера: L(3)={s[2].L:0.###}");
            // v55.12 (реестр п.6): доли сечения — переход плавный в зоне релаксации ±0.2 м;
            // замер завершения — после выхода из зоны (уровень ~0.46)
            int tEnd = -1;
            for (int i = 2; i < s.Count; i++)
                if (s[i].L <= s[i].Bound) { tEnd = i; break; } // v58.4.1: граница из геометрии штуцера
            double L_min = s.Min(x => x.L);
            Assert.True(L_min <= s[0].Bound, $"L_min={L_min:0.#####} > границы {s[0].Bound:0.#####} (dNz={s[0].DNz:0.###}, hb={s[0].Hb:0.###}, bodyH={s[0].BodyH:0.###})"); // v58.9.7: печать dNz
            Assert.True(tEnd > 0, $"уровень не докатился до конца зоны релаксации (L_min={s.Min(x => x.L):0.####})");
            // v58.9.17: две фазы хвоста — вентилирование и равновесие (обратный заброс законен)
            const double pSink17 = 0.2;
            double nWStar = s[tEnd].NW, lStar = s[tEnd].L;
            for (int t = tEnd + 1; t < s.Count; t++)
            {
                bool active17 = s[t - 1].P > pSink17 + 0.01;
                if (active17)
                {
                    Assert.True(s[t].GasShare >= 0.8,
                        $"вентилирование: газ не идёт: t={t + 1} gasShare={s[t].GasShare:0.###}");
                    Assert.True(s[t].P <= s[t - 1].P + 1e-6,
                        $"вентилирование: P растёт: t={t + 1} {s[t - 1].P:0.####} → {s[t].P:0.####}");
                    Assert.True(Math.Abs(s[t].NW - nWStar) <= 0.02 * Math.Max(1e-9, nWStar),
                        $"вентилирование: вода уходит: t={t + 1} N_W={s[t].NW:0.##}");
                    Assert.True(Math.Abs(s[t].L - lStar) <= 0.01,
                        $"вентилирование: уровень дрейфует: t={t + 1} L={s[t].L:0.####}");
                }
                else
                {
                    Assert.True(s[t].GasShare > 0.5,
                        $"равновесие: уровень выше штуцера: t={t + 1} gasShare={s[t].GasShare:0.###}");
                    Assert.True(Math.Abs(s[t].P - pSink17) <= 0.05,
                        $"равновесие: P не у стока: t={t + 1} P={s[t].P:0.####}");
                }
            }
        }
    }
}



