
// v58.5.3: инварианты СП-А.
using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class SpAInvariantTests
    {
        // v58.5.4: обратный перепад через остановленный насос (v58.4.1);
        // прямой свободный ход v34 разрешён намеренно — не проверяется здесь.
        [Fact]
        public void PumpStopped_NoReverseInSeries()
        {
            var ktA = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "КТ-А", Pressure = 1.0, Temperature = 20 };
            var pump = new SceneObject { Kind = ObjectKind.Pump, Name = "Насос-1", PumpMaxFlow = 104, PumpMaxDp = 4.0, PumpRunning = false };
            var ktB = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "КТ-Б", Pressure = 2.0, Temperature = 20 };
            foreach (var o in new[] { ktA, pump, ktB }) o.EnsureDefaultNozzles();

            var objs = new List<SceneObject> { ktA, pump, ktB };
            var conns = new List<SceneConnection>
            {
                new SceneConnection { Name = "Труба-1", FromId = ktA.Id, ToId = pump.Id, FromNozzleId = ktA.Nozzles[0].Id, ToNozzleId = pump.Nozzles.First(n => n.Role == NozzleRole.PumpIn).Id, Diameter = 0.1, Length = 10 },
                new SceneConnection { Name = "Труба-2", FromId = pump.Id, ToId = ktB.Id, FromNozzleId = pump.Nozzles.First(n => n.Role == NozzleRole.PumpOut).Id, ToNozzleId = ktB.Nozzles[0].Id, Diameter = 0.1, Length = 10 },
            };

            var state = new SimulationState();
            var settings = new HydraulicSettings { SimMode = true };
            HydraulicResult res = null;
            for (int t = 0; t < 10; t++) res = HydraulicEngine.SimulateTick(objs, conns, settings, state, 1.0);

            string pAText = ktA.Pressure.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
            string pBText = ktB.Pressure.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
            foreach (var e in res.Edges)
            {
                double qM3h = Math.Abs(e.Q) * 3600.0;
                string qText = qM3h.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
                // v58.9.125 (В24): сопротивление улитки изменено решением владельца
                // R=1e12 -> 1e11 (цель 10-50 м3/ч при 10 бар). Порог ПЕРЕСЧИТАН от нового
                // закона с ТЕМ ЖЕ запасом 2x: sqrt(1e5/1e11)*3600 = 3.6 м3/ч, порог 7.2.
                // Назначение сохранено: патологию К2 (3830 м3/ч) ловит с запасом 500x.
                // Это пересчёт производного порога, не подгонка под результат.
                Assert.True(qM3h < 7.2, "Ребро '" + e.ConnName + "': расход |Q|=" + qText + " м3/ч превышает пассивный закон (~3.6 м3/ч при 1 бар, порог 7.2); P_А=" + pAText + " бар, P_Б=" + pBText + " бар");
            }
        }

        // v58.5.3: индекс компонента «Вода» (как в TankStationInvariantTests)
        private static int WaterIdx()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            for (int i = 0; i < ComponentLibrary.MaxComponents; i++)
                if (string.Equals(ComponentLibrary.NameAt(i), "Вода", StringComparison.OrdinalIgnoreCase)) return i;
            return 0;
        }

        // v58.5.6: индекс компонента «Азот» (неконденсируемая газовая подушка)
        private static int NitrogenIdx()
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            for (int i = 0; i < ComponentLibrary.MaxComponents; i++)
                if (string.Equals(ComponentLibrary.NameAt(i), "Азот", StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        // v58.5.3: сцена «КТ-24 -> Насос-1 -> Емкость-1 -> КТ-25» (по образцу DimaScene)
        private static (List<SceneObject>, List<SceneConnection>, SceneObject) TankScene(bool openTop)
        {
            int iw = WaterIdx();
            int iN2 = NitrogenIdx(); // v58.5.6
            var kt24 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "КТ-24", Pressure = 2.0, Temperature = 20 };
            kt24.Composition[iw] = 100; // вода 100%
            var pump = new SceneObject { Kind = ObjectKind.Pump, Name = "Насос-1", PumpMaxFlow = 104, PumpMaxDp = 4.0, PumpRunning = true };
            var tank = new SceneObject { Kind = ObjectKind.Tank, Name = "Емкость-1", VesselDiameter = 1.5, VesselLength = 3.75, LiquidLevel = 0.502, GasPressure = 0.05 };
            tank.Composition[iw] = 100;
            // v58.5.6: подушка — неконденсируемый газ (азот), иначе Ppad держится на Psat ≈ 0.023 бар (пол 0.05)
            if (iN2 >= 0)
            {
                tank.VaporComposition[iN2] = 100; // подушка — азот 100%
                tank.Composition[iN2] = 100;      // газовый инвентарь сосуда
            }
            tank.Nozzles.Add(new Nozzle { Name = "верх", Role = NozzleRole.Generic, HeightFrac = 0.95 });
            tank.Nozzles.Add(new Nozzle { Name = "сред", Role = NozzleRole.Generic, HeightFrac = 0.5 });
            tank.Nozzles.Add(new Nozzle { Name = "низ", Role = NozzleRole.Generic, HeightFrac = 0.05 });
            var kt25 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "КТ-25", Pressure = 1.0, Temperature = 20 };
            kt25.Composition[iw] = 100; // v58.5.5: явный состав (вода 100%) — убирает путь «приток без состава» и потерю молей
            foreach (var o in new[] { kt24, pump, kt25 }) o.EnsureDefaultNozzles();

            var conns = new List<SceneConnection>
            {
                new SceneConnection { Name = "Труба-95", FromId = kt24.Id, ToId = pump.Id, FromNozzleId = kt24.Nozzles[0].Id, ToNozzleId = pump.Nozzles.First(n => n.Role == NozzleRole.PumpIn).Id, Diameter = 0.1, Length = 10 },
                new SceneConnection { Name = "Труба-97", FromId = pump.Id, ToId = tank.Id, FromNozzleId = pump.Nozzles.First(n => n.Role == NozzleRole.PumpOut).Id, ToNozzleId = tank.Nozzles[1].Id, Diameter = 0.1, Length = 10 },
                new SceneConnection { Name = "Труба-96", FromId = tank.Id, ToId = kt25.Id, FromNozzleId = tank.Nozzles[2].Id, ToNozzleId = kt25.Nozzles[0].Id, Diameter = 0.1, Length = 10 },
            };
            // v58.5.3: верхний штуцер. openTop=false — трубу не подключаем вовсе:
            // неподключённый штуцер и так закрыт (ветка ТЗ), лишней гидравлики не вносим.
            if (openTop)
                conns.Add(new SceneConnection { Name = "Труба-98", FromId = tank.Id, ToId = kt25.Id, FromNozzleId = tank.Nozzles[0].Id, ToNozzleId = kt25.Nozzles[0].Id, Diameter = 0.1, Length = 10 });

            return (new List<SceneObject> { kt24, pump, tank, kt25 }, conns, tank);
        }

        // v58.5.3: закрытый верх — заливка не должна доходить до полного (уровень < 1.0) и газовая подушка сжимается
        [Fact]
        public void Fill_ClosedTop_StopsBeforeFull()
        {
            var (objs, conns, tank) = TankScene(openTop: false);
            // v58.5.5: дренаж (низ -> КТ-25) закрыт арматурой: в ёмкости остаётся ОДИН приток — Труба-97 от насоса.
            // Давление КТ-25 = 1.0 бар при закрытой арматуре на расход не влияет. Закрытие — ActualOpen = 0 (IsEffectivelyClosed).
            conns[2].Branches = new List<ArmatureBranch>
            {
                new ArmatureBranch { Id = 1, FromNode = 0, ToNode = 1, Fittings = new List<ArmatureFitting>
                    { new ArmatureFitting { Name = "Кран-96", Type = ArmatureType.Gate, Zeta = 0.2, Open = 0.0, ActualOpen = 0.0 } } }
            };

            var state = new SimulationState();
            var settings = new HydraulicSettings { SimMode = true };
            var sbTicks = new System.Text.StringBuilder(); // v58.4.1: диагностика тиков
            var inv = System.Globalization.CultureInfo.InvariantCulture; // v58.4.1
            double lvlPrev = tank.LiquidLevel; // v58.5.4: уровень на предыдущем тике (для dVфакт)
            double vVessel = tank.Volume;      // v58.5.4: объём сосуда, м3
            for (int t = 0; t < 200; t++)
            {
                var res = HydraulicEngine.SimulateTick(objs, conns, settings, state, 1.0);
                int tickNo = t + 1; // v58.4.1: номер тика с 1
                if (tickNo == 1 || tickNo == 50 || tickNo == 100 || tickNo == 150 || tickNo == 200)
                {
                    var eIn = res.Edges.FirstOrDefault(x => x.ConnId == conns[1].Id);   // v58.4.1: приток в емкость
                    var eOut = res.Edges.FirstOrDefault(x => x.ConnId == conns[2].Id);  // v58.4.1: дренаж из емкости
                    double qIn = (eIn != null ? Math.Abs(eIn.Q) : 0.0) * 3600.0;
                    double qOut = (eOut != null ? Math.Abs(eOut.Q) : 0.0) * 3600.0;
                    sbTicks.AppendLine("тик " + tickNo.ToString(inv) + ": lvl=" + tank.LiquidLevel.ToString("0.####", inv)
                        + " Ppad=" + tank.GasPressure.ToString("0.####", inv)
                        + " Qпритока=" + qIn.ToString("0.####", inv) + " м3/ч"
                        + " Qдренажа=" + qOut.ToString("0.####", inv) + " м3/ч");
                    // v58.5.4: расходы СО ЗНАКОМ и направлением рёбер (A->B, Q>0 — из A в B)
                    sbTicks.AppendLine("   приток: '" + (eIn != null ? eIn.ConnName : "нет ребра") + "' Q*3600="
                        + (eIn != null ? (eIn.Q * 3600.0).ToString("+0.###;-0.###", inv) : "н/д")
                        + " м3/ч, A=" + (eIn != null ? eIn.NodeAKey : "н/д") + ", B=" + (eIn != null ? eIn.NodeBKey : "н/д"));
                    sbTicks.AppendLine("   дренаж: '" + (eOut != null ? eOut.ConnName : "нет ребра") + "' Q*3600="
                        + (eOut != null ? (eOut.Q * 3600.0).ToString("+0.###;-0.###", inv) : "н/д")
                        + " м3/ч, A=" + (eOut != null ? eOut.NodeAKey : "н/д") + ", B=" + (eOut != null ? eOut.NodeBKey : "н/д"));
                    // v58.5.4: масса/моли содержимого ячейки
                    sbTicks.AppendLine("   Mжидк=" + tank.LiquidMass.ToString("0.######", inv)
                        + " кг, Mводы=" + tank.WaterMass.ToString("0.######", inv) + " кг");
                    // v58.5.4: фактический прирост объёма за тик vs баланс по рёбрам (dt = 1 с)
                    double dVFact = (tank.LiquidLevel - lvlPrev) * vVessel;
                    double dVBal = ((eIn != null ? eIn.Q : 0.0) - (eOut != null ? eOut.Q : 0.0)) * 1.0;
                    sbTicks.AppendLine("   dVфакт=" + dVFact.ToString("+0.######;-0.######", inv)
                        + " м3, dVбаланс=" + dVBal.ToString("+0.######;-0.######", inv) + " м3");
                    // v58.5.5: Ppad с 5 знаками (0.#####) — видны малые приращения газовой подушки
                    sbTicks.AppendLine("   Ppad=" + tank.GasPressure.ToString("0.#####", inv) + " бар");
                    // v58.5.4: доли состава на выходе нижнего штуцера (если движок их отдал)
                    if (eOut != null && eOut.MoleFractions != null && eOut.MoleFractions.Length > 0)
                    {
                        var sbFrac = new System.Text.StringBuilder();
                        for (int i = 0; i < eOut.MoleFractions.Length; i++)
                            if (Math.Abs(eOut.MoleFractions[i]) > 1e-12)
                                sbFrac.Append(" [").Append(i.ToString(inv)).Append("]=").Append(eOut.MoleFractions[i].ToString("0.####", inv));
                        sbTicks.AppendLine("   фазы низа:" + (sbFrac.Length > 0 ? sbFrac.ToString() : " все нули"));
                    }
                }
                lvlPrev = tank.LiquidLevel; // v58.5.4: запоминаем уровень для следующего тика
            }

            string lvl = tank.LiquidLevel.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);
            string pg = tank.GasPressure.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture); // v58.4.1: 0.####
            string wl = tank.WaterLevel.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture); // v58.4.1
            Assert.True(tank.LiquidLevel < 1.0, "Уровень в емкости = " + lvl + " (ожидалось < 1.0: закрытый верх останавливает заливку)");
            Assert.True(tank.GasPressure >= 1.95, "Давление газовой подушки = " + pg + " бар (ожидалось >= 1.95); lvl=" + lvl + ", Ppad=" + pg + ", W=" + wl + "\n" + sbTicks); // v58.4.1: фактические значения + тики
            // v58.5.1: приток обязана остановить подушка — уровень встаёт ДО порога 0.995 (а не клапан переполнения w13)
            Assert.True(tank.LiquidLevel < 0.995,
                $"приток должна остановить ПОДУШКА (v58.5.1), а не клапан переполнения w13: " +
                $"lvl={tank.LiquidLevel.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)}, " +
                $"Ppad={tank.GasPressure.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)}");
        }
    }
}

