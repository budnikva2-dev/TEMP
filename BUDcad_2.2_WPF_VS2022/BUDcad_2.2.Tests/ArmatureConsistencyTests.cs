

using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // v88 (КП2.1-Э1/Э2/Э3, решение коллегии 11:1x): гидравлика арматуры — семантика закрытия,
    // единый критерий ζ-эффективности, NaN-гварды.
    public class ArmatureConsistencyTests
    {
        private static ArmatureFitting F(double open, double zeta = 0.2)
        {
            return new ArmatureFitting { Name = "T", Zeta = zeta, Open = open, ActualOpen = open };
        }
        private static ArmatureBranch B(int from, int to, params ArmatureFitting[] fs)
        {
            return new ArmatureBranch { Id = from * 10 + to, FromNode = from, ToNode = to, Fittings = fs.ToList() };
        }

        [Fact]
        public void V88_E1_SequenceBranchClosed()
        {
            // Последовательная ветвь: [открыт, закрыт] — путь разорван, ветвь закрыта
            var b1 = B(0, 1, F(1.0), F(0.0005));
            Assert.True(ArmatureTree.BranchClosed(b1));
            Assert.True(ArmatureTree.AllBranchesClosed(new List<ArmatureBranch> { b1 }));
            // Связь с открытой параллельной ветвью — НЕ закрыта
            var b2 = B(0, 1, F(1.0));
            Assert.False(ArmatureTree.AllBranchesClosed(new List<ArmatureBranch> { b1, b2 }));
            // Обе ветви закрыты — связь закрыта
            var b3 = B(0, 1, F(0.0005));
            Assert.True(ArmatureTree.AllBranchesClosed(new List<ArmatureBranch> { b1, b3 }));
            // ДО В88 (протокол): старый AllBranchesClosed требовал закрытия ВСЕХ фитингов —
            // для b1 сообщал «связь открыта» вопреки разорванному пути.
        }

        [Fact]
        public void V88_E2_ZetaEffOf_UsesClosedCriterion()
        {
            // Square: k=0.01 → Q-фракция 1 % < 2 % → IsEffectivelyClosed=true → ClosedZeta
            var f01 = F(0.01, 100.0);
            Assert.True(ArmatureFitting.IsEffectivelyClosed(f01));
            Assert.Equal(ArmatureConstants.ClosedZeta, ArmatureFitting.ZetaEffOf(f01));
            // k=0.0005 — формальный порог открытия — ClosedZeta (как и раньше)
            Assert.Equal(ArmatureConstants.ClosedZeta, ArmatureFitting.ZetaEffOf(F(0.0005, 100.0)));
            // k=0.05 — открыто: ζ/k² = 100/0.0025 = 40000
            Assert.Equal(40000.0, ArmatureFitting.ZetaEffOf(F(0.05, 100.0)), 6);
        }

        [Fact]
        public void V88_E3_NaNInfinity_Guards()
        {
            // NaN в ActualOpen → «закрыто», ClosedZeta — NaN не попадает в матрицу
            var fn = new ArmatureFitting { Name = "T", Zeta = 0.2, ActualOpen = double.NaN };
            Assert.True(ArmatureFitting.IsEffectivelyClosed(fn));
            Assert.Equal(ArmatureConstants.ClosedZeta, ArmatureFitting.ZetaEffOf(fn));
            // Inf в ActualOpen → «закрыто»
            Assert.True(ArmatureFitting.IsEffectivelyClosed(new ArmatureFitting { Zeta = 0.2, ActualOpen = double.PositiveInfinity }));
            // Повреждённое ζ (NaN/Inf/≤0) → ClosedZeta, без NaN
            Assert.Equal(ArmatureConstants.ClosedZeta, ArmatureFitting.ZetaEffOf(new ArmatureFitting { ActualOpen = 1.0, Zeta = double.NaN }));
            Assert.Equal(ArmatureConstants.ClosedZeta, ArmatureFitting.ZetaEffOf(new ArmatureFitting { ActualOpen = 1.0, Zeta = -5.0 }));
            Assert.Equal(ArmatureConstants.ClosedZeta, ArmatureFitting.ZetaEffOf(new ArmatureFitting { ActualOpen = 1.0, Zeta = 0.0 }));
        }

        [Fact]
        public void V88_E1_EquivalentZeta_Agreement()
        {
            // Согласование с EquivalentZeta: открытая параллельная ветвь проводит
            var open1 = B(0, 1, F(1.0, 0.2));
            var closed1 = B(0, 1, F(0.0005, 0.2));
            var w = new List<string>();
            double z1 = ArmatureTree.EquivalentZeta(new List<ArmatureBranch> { open1, closed1 }, w);
            Assert.True(z1 < ArmatureConstants.ClosedZetaThreshold, "открытая ветвь проводит связь");
            // Обе ветви закрыты → связь закрыта (ClosedZeta ≥ порога)
            double z2 = ArmatureTree.EquivalentZeta(new List<ArmatureBranch> { closed1, B(0, 1, F(0.0005, 0.2)) }, w);
            Assert.True(z2 >= ArmatureConstants.ClosedZetaThreshold, "все ветви закрыты → связь закрыта");
            // Последовательная ветвь [открыт, закрыт] → закрыта
            double z3 = ArmatureTree.EquivalentZeta(new List<ArmatureBranch> { B(0, 1, F(1.0, 0.2), F(0.0005, 0.2)) }, w);
            Assert.True(z3 >= ArmatureConstants.ClosedZetaThreshold, "последовательная ветвь с закрытым фитингом — путь разорван");
            // Согласованность флагов: AllBranchesClosed == (z ≥ ClosedZetaThreshold) на этих сценах
            Assert.Equal(ArmatureTree.AllBranchesClosed(new List<ArmatureBranch> { open1, closed1 }), z1 >= ArmatureConstants.ClosedZetaThreshold);
            Assert.Equal(ArmatureTree.AllBranchesClosed(new List<ArmatureBranch> { closed1, B(0, 1, F(0.0005, 0.2)) }), z2 >= ArmatureConstants.ClosedZetaThreshold);
        }

        // v91 (ревью 17:3x, Н.1): предупреждение о санированных фитингах — ДО continue (было мёртвым кодом)
        [Fact]
        public void V91_N1_SanitizedWarning_Emitted()
        {
            var warnings = new List<string>();
            double z = ArmatureTree.EquivalentZeta(new List<ArmatureBranch> { B(0, 1, F(double.NaN, 0.2)) }, warnings);
            Assert.True(z >= ArmatureConstants.ClosedZetaThreshold, "санированный фитинг → ветвь закрыта");
            Assert.Contains(warnings, s => s.Contains("с NaN/Inf/ζ≤0") && s.Contains("трактовано закрытыми"));
        }

        // v91 (Н.1): легально закрытая ветвь БЕЗ повреждений — БЕЗ предупреждений о санировании
        [Fact]
        public void V91_N1_LegitClosed_NoSanitizeWarning()
        {
            var warnings = new List<string>();
            double z = ArmatureTree.EquivalentZeta(new List<ArmatureBranch> { B(0, 1, F(0.0005, 0.2)) }, warnings);
            Assert.True(z >= ArmatureConstants.ClosedZetaThreshold);
            Assert.DoesNotContain(warnings, s => s.Contains("с NaN/Inf/ζ≤0"));
        }

        // v91 (Н.12): предупреждение о превышении узлов согласовано с константой (литерал устранён)
        [Fact]
        public void V91_N12_MaxNodeWarning_UsesConstant()
        {
            var warnings = new List<string>();
            double z = ArmatureTree.EquivalentZeta(
                new List<ArmatureBranch> { B(0, ArmatureConstants.MaxSolverNodes + 1, F(1.0, 0.2)) }, warnings);
            Assert.True(z >= ArmatureConstants.ClosedZetaThreshold);
            Assert.Contains(warnings, s => s.Contains("за пределом " + ArmatureConstants.MaxSolverNodes));
        }
    }
}



