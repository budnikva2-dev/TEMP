

#if TESTS
// =============================================================================
// Тесты ревью v14 п.7 (исполняемые): Clone печи, null-guards, FlashFor-согласованность.
// Запуск: dotnet test (пользователь на Windows). Автотесты UI-форм (пп. 1–5 стоп-листа,
// требующие модальных диалогов) не автоматизируются без UI-фреймворка — см. шапку сборки.
// =============================================================================
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class FurnaceCloneTests
    {
        [Fact]
        public void Clone_PreservesFuelFlowNm3h()
        {
            var furnace = new SceneObject { Kind = ObjectKind.Furnace };
            furnace.FurnaceConfig = new FurnaceConfig { HasFuelGas = true, Efficiency = 0.75, FuelFlowNm3h = 100.0 };
            var copy = furnace.Clone();
            Assert.Equal(100.0, copy.FurnaceConfig.FuelFlowNm3h); // ревью v13 регрессия: раньше терялся
        }

        [Fact]
        public void Clone_NullLists_DoNotThrow()
        {
            var o = new SceneObject { Kind = ObjectKind.Reactor };
            o.Nozzles = null; o.Reactions = null;
            var copy = o.Clone(); // не должен падать (ревью v13 п.1)
            Assert.NotNull(copy.Nozzles);
            Assert.Empty(copy.Nozzles);
        }

        [Fact]
        public void Clone_NullListElements_DoNotThrow()
        {
            var o = new SceneObject { Kind = ObjectKind.Furnace };
            o.Nozzles = new System.Collections.Generic.List<Nozzle> { null, new Nozzle("in", NozzleRole.FurnaceIn, -1f, 0f, 1f) };
            o.FurnaceConfig = new FurnaceConfig { Flows = new System.Collections.Generic.List<FurnaceFlow> { null } };
            o.Reactions = new System.Collections.Generic.List<ReactorReaction> { null };
            var copy = o.Clone(); // повреждённый JSON: null-элементы отфильтрованы (ревью v14 п.10)
            Assert.Single(copy.Nozzles);
            Assert.Single(copy.FurnaceConfig.Flows);
            Assert.Empty(copy.Reactions);
        }
    }
}

#endif // TESTS



