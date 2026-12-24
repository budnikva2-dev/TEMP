

#if TESTS
// ==============================================================================
// Тесты ревью v17 (исполняемые): сбор списка арматур трубы — единый код UI и тестов.
// Запуск: dotnet test (пользователь на Windows).
// ==============================================================================
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class FittingListTests
    {
        [Fact]
        public void CollectFittings_NullConn_EmptyList()
        {
            var items = SceneConnection.CollectFittings(null);
            Assert.NotNull(items);
            Assert.Empty(items);
        }

        [Fact]
        public void CollectFittings_GlobalIndexSequentialAcrossBranches()
        {
            var conn = new SceneConnection();
            conn.Branches = new List<ArmatureBranch>
            {
                new ArmatureBranch { Fittings = new List<ArmatureFitting> { new ArmatureFitting { Name = "Клапан-1", Open = 0.5 } } },
                new ArmatureBranch { Fittings = new List<ArmatureFitting> { new ArmatureFitting { Name = "Клапан-2", Open = 0.25 }, new ArmatureFitting { Name = "Клапан-3", Open = 1.0 } } }
            };
            var items = SceneConnection.CollectFittings(conn);
            Assert.Equal(3, items.Count);
            Assert.Equal(new[] { 0, 1, 2 }, items.Select(i => i.globalIdx).ToArray());
            Assert.Equal("Клапан-2 (25%)", items[1].label);
        }

        [Fact]
        public void CollectFittings_NullBranchesAndFittings_Skipped()
        {
            var conn = new SceneConnection();
            conn.Branches = new List<ArmatureBranch> { null, new ArmatureBranch { Fittings = null }, new ArmatureBranch { Fittings = new List<ArmatureFitting> { new ArmatureFitting { Name = "Клапан-1", Open = 0.0 } } } };
            var items = SceneConnection.CollectFittings(conn);
            Assert.Single(items);
            Assert.Equal(0, items[0].globalIdx);
            Assert.Equal("Клапан-1 (0%)", items[0].label);
        }
    }
}

#endif // TESTS



