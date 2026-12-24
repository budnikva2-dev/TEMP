

#if TESTS
// ==============================================================================
// BUDcad 2.2 — GgaSolverTests.cs
// Эталонные прогоны гидравлического ядра (v23, спринт-1): схемы с известным
// аналитическим ответом. Защищают ядро от регрессий при правках GGA.
//   1. Цепочка A—C—B: промежуточное давление = среднему границ (равные R).
//   2. Одиночная труба: Q = sqrt(dP / R) (Дарси-Вейсбах, dp = R·Q·|Q|).
//   3. Две параллельные трубы: Q1/Q2 = sqrt(R2/R1).
//   4. Закрытая арматура (IsClosed): Q = 0 в тупике, застой P = давлению источника.
//   5. Насос: расход удовлетворяет балансу R·Q² + b·Q = dpMax, b = dpMax/qMax.
//   6. Настройка ReffMax: не влияет на сошедшееся решение (кламп не активен).
//   7. (v28) Приоткрытый вентиль R=3.13e8: серии согласованы при клампе 1e8.
//   8. (v28) Ёмкостный член не маскирует дисбаланс (фикс единиц G_cap + норма без него).
//   9. (v30) Линейная инициализация холодного старта: задушенная игла сходится за < 500 итер.
// Запуск: dotnet test (пользователь на Windows).
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class GgaSolverTests
    {
        private const double RHO = 1000.0;      // кг/м3 (как PhysicalConstants.DefaultDensityKgM3)
        private const double REL = 2e-4;        // допуск эталона: 0.02% относительный

        private static NetworkSpec MakeNetwork(NetworkNodeSpec[] nodes, NetworkEdgeSpec[] edges)
        {
            var spec = new NetworkSpec();
            foreach (var n in nodes) spec.Nodes.Add(n);
            foreach (var e in edges) spec.Edges.Add(e);
            for (int i = 0; i < spec.Nodes.Count; i++) spec.KeyIndex[spec.Nodes[i].Key] = i;
            return spec;
        }

        private static HydraulicSettings Settings()
        {
            return new HydraulicSettings
            {
                MaxIterations = 500,
                Tolerance = 1e-10,
                RelaxationFactor = 1.0,
                MinPressureBar = 0.001, DynamicCapacity = false
            }; // v55.16 (п.107)
        }

        private static (bool ok, Dictionary<int, HydraulicNode> nodes, Dictionary<int, HydraulicEdge> edges, List<string> diag)
            Run(NetworkSpec spec, HydraulicSettings settings = null)
        {
            var outNodes = new Dictionary<int, HydraulicNode>();
            var outEdges = new Dictionary<int, HydraulicEdge>();
            var diag = new List<string>();
            for (int i = 0; i < spec.Nodes.Count; i++)
                outNodes[i] = new HydraulicNode { Key = spec.Nodes[i].Key, IsBoundary = spec.Nodes[i].IsBoundary };
            foreach (var e in spec.Edges)
                outEdges[e.ConnId] = new HydraulicEdge { ConnId = e.ConnId, IndexA = e.IndexA, IndexB = e.IndexB };
            int iters = 0; double resid = 0;
            bool ok = GgaSolver.Solve(Enumerable.Range(0, spec.Nodes.Count).ToList(),
                Enumerable.Range(0, spec.Edges.Count).ToList(), spec.Nodes, spec.Edges,
                settings ?? Settings(), outNodes, outEdges, diag, ref iters, ref resid);
            return (ok, outNodes, outEdges, diag);
        }

        // --- Эталон 1: цепочка A—C—B, давления делятся пропорционально сопротивлениям ---

        [Fact]
        public void Chain_MidNodePressureSplitsByResistance()
        {
            // A(6 бар) —R— C —R— B(5 бар), R одинаковые: P_C = (6+5)/2 = 5.5 бар;
            // dp = 0.5 бар на каждом ребре → Q = sqrt(0.5e5 / R).
            double R = 1e5;
            var spec = MakeNetwork(new[]
            {
                new NetworkNodeSpec { Key = "A", IsBoundary = true, BoundaryP = 6.0 },
                new NetworkNodeSpec { Key = "B", IsBoundary = true, BoundaryP = 5.0 },
                new NetworkNodeSpec { Key = "C", IsBoundary = false }
            }, new[]
            {
                new NetworkEdgeSpec { IndexA = 0, IndexB = 2, R = R, ConnId = 1, Density = RHO },
                new NetworkEdgeSpec { IndexA = 2, IndexB = 1, R = R, ConnId = 2, Density = RHO }
            });
            var (ok, nodes, edges, diag) = Run(spec);
            Assert.True(ok, string.Join("; ", diag));
            Assert.InRange(nodes[2].Pressure, 5.5 * (1 - REL), 5.5 * (1 + REL));
            double qExpected = Math.Sqrt(0.5e5 / R);
            Assert.InRange(edges[1].Q, qExpected * (1 - REL), qExpected * (1 + REL));
        }

        // --- Эталон 2: одиночная труба, квадратичный закон ---

        [Fact]
        public void SinglePipe_FlowMatchesAnalytic()
        {
            // R = 1e6 Па·с2/м5, dP = 1 бар = 1e5 Па → Q = sqrt(1e5/1e6) = 0.316227766 м3/с.
            double R = 1e6;
            var spec = MakeNetwork(new[]
            {
                new NetworkNodeSpec { Key = "A", IsBoundary = true, BoundaryP = 6.0 },
                new NetworkNodeSpec { Key = "B", IsBoundary = true, BoundaryP = 5.0 }
            }, new[]
            {
                new NetworkEdgeSpec { IndexA = 0, IndexB = 1, R = R, ConnId = 1, Density = RHO }
            });
            var (ok, nodes, edges, diag) = Run(spec);
            Assert.True(ok, string.Join("; ", diag));
            double qExpected = Math.Sqrt(1e5 / R);
            Assert.InRange(edges[1].Q, qExpected * (1 - REL), qExpected * (1 + REL));
        }

        // --- Эталон 3: две параллельные трубы ---

        [Fact]
        public void ParallelPipes_SplitFollowsSqrtResistanceRatio()
        {
            // R2 в 4 раза больше R1 → Q1/Q2 = sqrt(4) = 2.
            double R1 = 1e6, R2 = 4e6;
            var spec = MakeNetwork(new[]
            {
                new NetworkNodeSpec { Key = "A", IsBoundary = true, BoundaryP = 6.0 },
                new NetworkNodeSpec { Key = "B", IsBoundary = true, BoundaryP = 5.0 }
            }, new[]
            {
                new NetworkEdgeSpec { IndexA = 0, IndexB = 1, R = R1, ConnId = 1, Density = RHO },
                new NetworkEdgeSpec { IndexA = 0, IndexB = 1, R = R2, ConnId = 2, Density = RHO }
            });
            var (ok, nodes, edges, diag) = Run(spec);
            Assert.True(ok, string.Join("; ", diag));
            double q1 = edges[1].Q;
            double q2 = edges[2].Q;
            Assert.InRange(q1 / q2, 2.0 * (1 - 5e-3), 2.0 * (1 + 5e-3));
        }

        // --- Эталон 4: закрытая арматура — разрыв графа и застой ---

        [Fact]
        public void ClosedValve_DeadBranchIsZeroFlow()
        {
            // A(6) —R— C —R(IsClosed)— B(4): ребро 2 исключается, узел C без стока →
            // Q1 = Q2 = 0, давление C = давлению источника (застой).
            var spec = MakeNetwork(new[]
            {
                new NetworkNodeSpec { Key = "A", IsBoundary = true, BoundaryP = 6.0 },
                new NetworkNodeSpec { Key = "B", IsBoundary = true, BoundaryP = 4.0 },
                new NetworkNodeSpec { Key = "C", IsBoundary = false }
            }, new[]
            {
                new NetworkEdgeSpec { IndexA = 0, IndexB = 2, R = 1e5, ConnId = 1, Density = RHO },
                new NetworkEdgeSpec { IndexA = 2, IndexB = 1, R = 1e5, ConnId = 2, Density = RHO, IsClosed = true }
            });
            var (ok, nodes, edges, diag) = Run(spec);
            Assert.True(ok, string.Join("; ", diag));
            Assert.Equal(0.0, edges[2].Q);
            Assert.Equal(0.0, edges[1].Q);
            // Застой: без перепада давление C = давлению границы A (6 бар)
            Assert.InRange(nodes[2].Pressure, 6.0 * (1 - REL), 6.0 * (1 + REL));
        }

        // --- Эталон 5: насос — баланс характеристики ---

        [Fact]
        public void Pump_FlowSatisfiesCharacteristicBalance()
        {
            // Характеристика насоса: dp = dpMax·(1 − Q/qMax). Баланс контура при равных
            // давлениях границ: R·Q² + (dpMax/qMax)·Q = dpMax. Проверяем не формулу
            // реализации, а ФИЗИЧЕСКИЙ баланс найденного расхода.
            double R = 1e6, dpMax = 3e5, qMax = 200.0 / 3600.0;
            var spec = MakeNetwork(new[]
            {
                new NetworkNodeSpec { Key = "A", IsBoundary = true, BoundaryP = 5.0 },
                new NetworkNodeSpec { Key = "B", IsBoundary = true, BoundaryP = 5.0 }
            }, new[]
            {
                new NetworkEdgeSpec { IndexA = 0, IndexB = 1, R = R, ConnId = 1, Density = RHO,
                    IsPump = true, PumpMaxQ = qMax, PumpMaxDpPa = dpMax }
            });
            var (ok, nodes, edges, diag) = Run(spec);
            Assert.True(ok, string.Join("; ", diag));
            double q = edges[1].Q;
            Assert.InRange(q, 0.0, qMax); // расход в рабочем диапазоне характеристики
            // v35: квадратичная характеристика H(q)=H0·(1−(q/qMax)²): баланс R·q² + (H0/qMax²)·q² = H0
            double imbalance = R * q * q + (dpMax / (qMax * qMax)) * q * q - dpMax;
            Assert.InRange(imbalance, -1e-6 * dpMax, 1e-6 * dpMax);
        }

        // --- Эталон 6: ReffMax не влияет на сошедшееся решение ---

        [Fact]
        public void ReffMax_DoesNotChangeConvergedSolution()
        {
            // R ниже обоих клампов → решение обязано совпасть при ReffMax=1e6 и 1e7.
            double R = 5e5;
            var spec = MakeNetwork(new[]
            {
                new NetworkNodeSpec { Key = "A", IsBoundary = true, BoundaryP = 6.0 },
                new NetworkNodeSpec { Key = "B", IsBoundary = true, BoundaryP = 5.0 }
            }, new[]
            {
                new NetworkEdgeSpec { IndexA = 0, IndexB = 1, R = R, ConnId = 1, Density = RHO }
            });
            var (ok1, n1, e1, d1) = Run(spec);
            var s2 = Settings(); s2.ReffMax = 1e7;
            var (ok2, n2, e2, d2) = Run(spec, s2);
            Assert.True(ok1 && ok2, string.Join("; ", d1.Concat(d2)));
            double q1 = e1[1].Q;
            double q2 = e2[1].Q;
            Assert.InRange(q2, q1 * (1 - 1e-6), q1 * (1 + 1e-6));
        }

        // --- Эталон 7 (v26, запрос технолога): закрытая арматура между ДВУМЯ границами — течения нет ---
        [Fact]
        public void ClosedValveBetweenTwoBoundaries_NoFlow()
        {
            // Крайняя1 (2 бар) — [закрытая арматура] — узел C — Крайняя2 (1 бар).
            // Закрытое звено исключается из графа (v21-B4): оба расхода 0, узел C прижат к границе B.
            double R = 1e5;
            var spec = MakeNetwork(new[]
            {
                new NetworkNodeSpec { Key = "A", IsBoundary = true, BoundaryP = 2.0 },
                new NetworkNodeSpec { Key = "B", IsBoundary = true, BoundaryP = 1.0 },
                new NetworkNodeSpec { Key = "C", IsBoundary = false }
            }, new[]
            {
                new NetworkEdgeSpec { IndexA = 0, IndexB = 2, R = R, ConnId = 1, Density = RHO, IsClosed = true },
                new NetworkEdgeSpec { IndexA = 2, IndexB = 1, R = R, ConnId = 2, Density = RHO }
            });
            var (ok, nodes, edges, diag) = Run(spec);
            Assert.True(ok, string.Join("; ", diag));
            Assert.InRange(edges[1].Q, -1e-9, 1e-9);
            Assert.InRange(edges[2].Q, -1e-9, 1e-9);
            Assert.InRange(nodes[2].Pressure, 1.0 * (1 - REL), 1.0 * (1 + REL));
        }

        // --- Эталон 8 (v26): утечка обратного клапана ограничивает запрещённый поток; баланс серии ---
        [Fact]
        public void CheckValveLeakage_LimitsBlockedFlow_SeriesBalanced()
        {
            // A(2 бар) — труба — C — [ОК: пропускает B→A] — B(1 бар).
            // Перепад гонит поток A→B — ЗАПРЕЩЁННОЕ направление: расход ограничен утечкой (1%),
            // на обоих участках серии расход одинаков (массовый баланс).
            double R = 1e5;
            var spec = MakeNetwork(new[]
            {
                new NetworkNodeSpec { Key = "A", IsBoundary = true, BoundaryP = 2.0 },
                new NetworkNodeSpec { Key = "B", IsBoundary = true, BoundaryP = 1.0 },
                new NetworkNodeSpec { Key = "C", IsBoundary = false }
            }, new[]
            {
                new NetworkEdgeSpec { IndexA = 0, IndexB = 2, R = R, ConnId = 1, Density = RHO },
                new NetworkEdgeSpec { IndexA = 2, IndexB = 1, R = R, ConnId = 2, Density = RHO, IsCheckValve = true, CheckValveReversed = true, CheckValveLeakageRatio = 0.01 }
            });
            var (ok, nodes, edges, diag) = Run(spec);
            Assert.True(ok, string.Join("; ", diag));
            // Баланс серии: расходы на обоих участках совпадают
            Assert.InRange(edges[1].Q, edges[2].Q - 1e-9, edges[2].Q + 1e-9);
            // Утечка ограничивает расход: порядок l·sqrt(dP/R) ≈ 0.01 м3/с — много меньше обычного потока
            Assert.InRange(Math.Abs(edges[2].Q), 1e-6, 0.05);
        }
        // --- Эталон 7 (v28): приоткрытый вентиль — кламп R_eff не должен рвать серии ---

        [Fact]
        public void NearlyClosedValve_SeriesFlowsAreConsistent()
        {
            // A(2 бар) —R1(приоткрытый вентиль, 3.13e8)— C —R2(1e5)— B(1 бар).
            // При клампе 1e6 (v27) проводимость завышалась в ~300 раз, шаги Ньютона сжимались,
            // за бюджет итераций баланс узла не сходился: линии 39 против 930 (порт v28).
            double R1 = 3.13e8, R2 = 1e5;
            var spec = MakeNetwork(new[]
            {
                new NetworkNodeSpec { Key = "A", IsBoundary = true, BoundaryP = 2.0 },
                new NetworkNodeSpec { Key = "B", IsBoundary = true, BoundaryP = 1.0 },
                new NetworkNodeSpec { Key = "C", IsBoundary = false }
            }, new[]
            {
                new NetworkEdgeSpec { IndexA = 0, IndexB = 2, R = R1, ConnId = 1, Density = RHO },
                new NetworkEdgeSpec { IndexA = 2, IndexB = 1, R = R2, ConnId = 2, Density = RHO }
            });
            var st = Settings();
            st.MaxIterations = 150; st.Tolerance = 1e-6; st.RelaxationFactor = 0.2;
            var (ok, nodes, edges, diag) = Run(spec, st);
            Assert.True(ok, string.Join("; ", diag));
            double q1 = Math.Abs(edges[1].Q), q2 = Math.Abs(edges[2].Q);
            double spread = Math.Abs(q1 - q2) / Math.Max(1e-12, Math.Max(q1, q2));
            Assert.InRange(spread, 0.0, 0.01);
            double qExp = Math.Sqrt(1e5 / (R1 + R2));
            Assert.InRange(q1, qExp * 0.99, qExp * 1.01);
        }

        // --- Эталон 8 (v28): ёмкостный член не маскирует дисбаланс через знаменатель невязки ---

        [Fact]
        public void DynamicCapacity_DoesNotMaskEdgeImbalance()
        {
            // A(2 бар) —R1(1e5)— C(ёмкость 0.01 м3/бар) —R2(4e6)— B(1 бар).
            // До v28: ёмкостный масштаб ≈ 2e8 м³/с → допуск 1e-6 разрешал дисбаланс ~200 м³/с:
            // решатель «сходился» на 1-й итерации с Q1/Q2 ≈ 6.3 (0.707 против 0.112).
            double R1 = 1e5, R2 = 4e6;
            var spec = MakeNetwork(new[]
            {
                new NetworkNodeSpec { Key = "A", IsBoundary = true, BoundaryP = 2.0 },
                new NetworkNodeSpec { Key = "B", IsBoundary = true, BoundaryP = 1.0 },
                new NetworkNodeSpec { Key = "C", IsBoundary = false, CapacityM3PerBar = 0.01 }
            }, new[]
            {
                new NetworkEdgeSpec { IndexA = 0, IndexB = 2, R = R1, ConnId = 1, Density = RHO },
                new NetworkEdgeSpec { IndexA = 2, IndexB = 1, R = R2, ConnId = 2, Density = RHO }
            });
            var st = Settings();
            st.DynamicCapacity = true; st.SimMode = true; st.TimeStepSeconds = 1.0;
            st.MaxIterations = 150; st.Tolerance = 1e-6; st.RelaxationFactor = 0.2;
            var (ok, nodes, edges, diag) = Run(spec, st);
            Assert.True(ok, string.Join("; ", diag));
            // v33: семантика эталона обновлена — динамическая ёмкость ФИЗИЧЕСКИ поглощает
            // разницу потоков (накопление), поэтому равенство q1≈q2 больше не ожидается.
            // Проверяем точность неявной схемы: q1 − q2 = capG·(P_C − P0) в допуске,
            // где P0 = линейная инициализация = среднее граничных давлений (1.5 бар).
            double capG = 0.01 / (1e5 * 1.0);
            double pC = nodes[2].Pressure * 1e5;
            double capFlow = capG * (pC - 1.5e5);
            double imbalance = Math.Abs(edges[1].Q) - Math.Abs(edges[2].Q);
            double tol = 0.05 * Math.Max(Math.Abs(edges[1].Q), Math.Max(Math.Abs(edges[2].Q), 1e-9));
            Assert.True(Math.Abs(imbalance - capFlow) < tol,
                $"дисбаланс {imbalance:0.0000000} ≠ ёмкостный поток {capFlow:0.0000000} (P_C={nodes[2].Pressure:0.####})");
        }

        // --- v33: эталон аккумуляции ёмкости (жалоба технолога: «ёмкость не наполняется») ---

        [Fact]
        public void Tank_AccumulatesPressureBetweenTicks()
        {
            // КТ (5 бар) — R=1e6 — ёмкость T (0.1 м³/бар, P прошлого тика = 3.94 бар).
            // За тик 1 с расход должен быть НЕ нулевым (наполнение), а давление ёмкости — вырасти.
            var spec = MakeNetwork(new[]
            {
                new NetworkNodeSpec { Key = "B", IsBoundary = true, BoundaryP = 5.0 },
                new NetworkNodeSpec { Key = "T", IsBoundary = false, CapacityM3PerBar = 0.1, InitialP = 3.94 }
            }, new[]
            {
                new NetworkEdgeSpec { IndexA = 0, IndexB = 1, R = 1e6, ConnId = 1, Density = RHO }
            });
            var st = Settings();
            st.DynamicCapacity = true; st.SimMode = true; st.TimeStepSeconds = 1.0;
            st.MaxIterations = 150; st.Tolerance = 1e-6; st.RelaxationFactor = 0.2;
            var (ok, nodes, edges, diag) = Run(spec, st);
            Assert.True(ok, string.Join("; ", diag));
            Assert.True(Math.Abs(edges[1].Q) > 1e-4, $"расхода нет: Q = {edges[1].Q}");
            Assert.True(nodes[1].Pressure > 3.95, $"ёмкость не наполнилась: P = {nodes[1].Pressure:0.####} бар");
            // Давление ёмкости не должно перескочить границу за один тик (асимптотика к 5 бар)
            Assert.True(nodes[1].Pressure < 5.0, $"ёмкость перескочила границу: P = {nodes[1].Pressure:0.####}");
        }

        // --- Эталон 9 (v30): линейная инициализация холодного старта ---

        [Fact]
        public void ColdStart_LinearInit_ConvergesOnChokedValve()
        {
            // A(2 бар) —R1(игла 0.5%, 2e11)— C —R2(1e5)— D —R3(1e5)— B(1 бар).
            // До v30 холодный старт с Q=0 и P=среднему границ не сходился: пол проводимости 1e-5
            // давал «пустым» рёбрам фиктивную G=0.5 против истинной ~1e-2, шаги Ньютона сжимались
            // в сотни раз (симптом: «стагнация… (0 м³/с)» в ручном расчёте).
            double R1 = 2.0e11, R2 = 1e5, R3 = 1e5;
            var spec = MakeNetwork(new[]
            {
                new NetworkNodeSpec { Key = "A", IsBoundary = true, BoundaryP = 2.0 },
                new NetworkNodeSpec { Key = "B", IsBoundary = true, BoundaryP = 1.0 },
                new NetworkNodeSpec { Key = "C", IsBoundary = false },
                new NetworkNodeSpec { Key = "D", IsBoundary = false }
            }, new[]
            {
                new NetworkEdgeSpec { IndexA = 0, IndexB = 2, R = R1, ConnId = 1, Density = RHO },
                new NetworkEdgeSpec { IndexA = 2, IndexB = 3, R = R2, ConnId = 2, Density = RHO },
                new NetworkEdgeSpec { IndexA = 3, IndexB = 1, R = R3, ConnId = 3, Density = RHO }
            });
            var st = Settings();
            st.MaxIterations = 500; st.Tolerance = 1e-6; st.RelaxationFactor = 1.0; st.ReffMax = 1e12;
            var (ok, nodes, edges, diag) = Run(spec, st);
            Assert.True(ok, string.Join("; ", diag));
            double q1 = Math.Abs(edges[1].Q), q2 = Math.Abs(edges[2].Q), q3 = Math.Abs(edges[3].Q);
            double mx = Math.Max(q1, Math.Max(q2, q3));
            Assert.InRange(Math.Abs(q1 - q2) / mx, 0.0, 0.01);
            Assert.InRange(Math.Abs(q2 - q3) / mx, 0.0, 0.01);
            double qExp = Math.Sqrt(1e5 / (R1 + R2 + R3));
            Assert.InRange(q1, qExp * 0.99, qExp * 1.01);
        }

    }
}
// ==============================================================================


#endif // TESTS



