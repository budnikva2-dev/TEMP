

#if TESTS
// ==============================================================================
// Тесты ревью v16 (исполняемые): null-safety Clone связей/ветвей, перенумерация
// штуцеров при дублировании/вставке, глубокая копия FurnaceConfig.
// Запуск: dotnet test (пользователь на Windows).
// ==============================================================================
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class SceneCloneTests
    {
        [Fact]
        public void ConnectionClone_NullCollections_DoNotThrow()
        {
            // Повреждённый JSON: null-коллекции не должны ронять Clone (ревью v17 У1.2)
            var c = new SceneConnection { Branches = null, BendPoints = null };
            var copy = c.Clone();
            Assert.NotNull(copy);
            Assert.NotNull(copy.Branches);
            Assert.NotNull(copy.BendPoints);
            Assert.Empty(copy.Branches);
            Assert.Empty(copy.BendPoints);
        }

        [Fact]
        public void ConnectionClone_NullElements_Filtered()
        {
            var c = new SceneConnection();
            c.Branches = new List<ArmatureBranch> { null, new ArmatureBranch() };
            c.BendPoints = new List<PipeBendPoint> { null, new PipeBendPoint() };
            var copy = c.Clone();
            Assert.Single(copy.Branches);
            Assert.Single(copy.BendPoints);
        }

        [Fact]
        public void BranchClone_NullFittings_DoNotThrow()
        {
            var b = new ArmatureBranch { Fittings = null };
            var copy = b.Clone();
            Assert.NotNull(copy.Fittings);
            Assert.Empty(copy.Fittings);
        }

        [Fact]
        public void RenumberNozzleIds_AssignsSequentialIds()
        {
            var o = new SceneObject();
            o.Nozzles = new List<Nozzle> { new Nozzle { Id = 1 }, new Nozzle { Id = 2 }, new Nozzle { Id = 3 } };
            // v35 (ревью 1.10): контракт зафиксирован — startId = старт, возврат = СЛЕДУЮЩИЙ
            // свободный Id (вызовы в DuplicateSelected передают maxNozzleId+1 — контракт согласован).
            int next = SceneObject.RenumberNozzleIds(o, 100);
            Assert.Equal(103, next);
            Assert.Equal(new[] { 101, 102, 103 }, o.Nozzles.Select(n => n.Id).ToArray());
        }

        [Fact]
        public void RenumberNozzleIds_DuplicatedObjects_KeepGlobalUniqueness()
        {
            // Сценарий Ctrl+D (ревью v17 У1.3): две копии одного объекта не должны делить Id штуцеров
            var src = new SceneObject();
            src.Nozzles = new List<Nozzle> { new Nozzle { Id = 5 }, new Nozzle { Id = 6 } };
            var copy1 = src.Clone();
            var copy2 = src.Clone();
            int next = SceneObject.RenumberNozzleIds(copy1, 50);  // 51,52 → next=52
            next = SceneObject.RenumberNozzleIds(copy2, next + 1); // 54,55 → next=55
            var ids = new[] { copy1, copy2 }.SelectMany(o => o.Nozzles).Select(n => n.Id).ToList();
            Assert.Equal(55, next);
            Assert.Equal(ids.Count, ids.Distinct().Count());
        }

        [Fact]
        public void FurnaceConfigClone_DeepCopy_NoSharedLists()
        {
            var cfg = new FurnaceConfig();
            cfg.Flows.Add(new FurnaceFlow { Name = "Поток-1", ConvectionArea = 5.0 });
            var copy = cfg.Clone();
            Assert.NotSame(cfg.Flows, copy.Flows);
            Assert.NotSame(cfg.Flows[0], copy.Flows[0]);
            copy.Flows[0].Name = "изменено";
            Assert.Equal("Поток-1", cfg.Flows[0].Name); // копия не связана с оригиналом (ревью v17 У1.4)
        }
    }
}

#endif // TESTS



