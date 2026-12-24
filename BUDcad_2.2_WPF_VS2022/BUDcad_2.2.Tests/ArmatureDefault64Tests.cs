
// ПАКЕТ 64, Блок 3.1 (санкция doc1 — требование владельца дословно): арматуры по умолчанию
// ЗАКРЫТЫ при построении новой схемы. Дефолт класса ArmatureFitting.Open/ActualOpen был 1.0
// (открыто) — заменён на 0.0; создание фитинга в редакторе было закрытым уже с v58.9.70
// (Дима Оформление-1). Сохранённые сцены не затронуты: NormalizeBranches/Clone копируют
// ЯВНЫЕ значения Open/ActualOpen (тест 2 — сцена с прописанным Open=1.0 остаётся открытой).
// Полный прогон после правки: 694/690/3/1 — существующие тесты на старое поведение
// не полагались (атрибуция A/B: красные только Hen×3 PNG — сторона владельца, как в базе 63).
using System.Collections.Generic;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class ArmatureDefault64Tests
    {
        [Fact]
        public void New_Fitting_Default_Is_Closed()
        {
            var f = new ArmatureFitting();
            Assert.Equal(0.0, f.Open);
            Assert.Equal(0.0, f.ActualOpen);
            Assert.True(ArmatureFitting.IsEffectivelyClosed(f));
            Assert.Equal(ArmatureConstants.ClosedZeta, f.ZetaEff);
        }

        [Fact]
        public void NormalizeBranches_Preserves_Explicit_Open_Of_Saved_Scenes()
        {
            // сохранённая сцена с прописанным Open=1.0 — НЕ закрывается дефолтом 64
            var src = new List<ArmatureBranch>
            {
                new ArmatureBranch { Id = 1, FromNode = 0, ToNode = 1,
                    Fittings = new List<ArmatureFitting> { new ArmatureFitting { Name = "Задвижка-сцены", Zeta = 0.2, Open = 1.0, ActualOpen = 1.0 } } }
            };
            var norm = SceneConnection.NormalizeBranches(src);
            Assert.True(norm.Count == 1);
            Assert.True(norm[0].Fittings.Count == 1);
            var f = norm[0].Fittings[0];
            Assert.Equal(1.0, f.Open);
            Assert.Equal(1.0, f.ActualOpen);
            Assert.False(ArmatureFitting.IsEffectivelyClosed(f));
        }
    }
}

