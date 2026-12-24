

using System;
using System.Drawing;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // Эталоны BUDcad 2.2 v1: ThemeManager (кэш + палитра 2.2) и сигнатура кэша сетки.
    // ТОЛЬКО чистая логика: фабрики-лямбды и Color-структуры — без реальных GDI-объектов
    // (System.Drawing.Common не рендерит на Linux; отрисовка проверяется сборкой и приёмкой владельца).
    public class V22V1_ThemeTests
    {
        [Fact]
        public void ThemeCache_GetOrCreate_SameKey_SameInstance()
        {
            var a = ThemeManager.GetOrCreate("test:key-A", () => new object());
            var b = ThemeManager.GetOrCreate("test:key-A", () => new object());
            Assert.Same(a, b);
        }

        [Fact]
        public void ThemeCache_GetOrCreate_DifferentKeys_DifferentInstances()
        {
            var a = ThemeManager.GetOrCreate("test:key-B1", () => new object());
            var b = ThemeManager.GetOrCreate("test:key-B2", () => new object());
            Assert.NotSame(a, b);
        }

        [Fact]
        public void ThemeCache_GetOrCreate_FactoryCalledOnce()
        {
            int calls = 0;
            Func<string> factory = () => { calls++; return "made#" + calls; };
            var first = ThemeManager.GetOrCreate("test:factory-once", factory);
            var second = ThemeManager.GetOrCreate("test:factory-once", factory);
            Assert.Equal(1, calls);
            Assert.Same(first, second);
        }

        [Fact]
        public void ThemePalette_2_2_Base()
        {
            // Палитра 2.2 — ровно по спецификации владельца (мысли 18:5x 16.11):
            Assert.Equal(30, ThemeManager.CanvasBg.R);
            Assert.Equal(32, ThemeManager.CanvasBg.G);
            Assert.Equal(36, ThemeManager.CanvasBg.B);
            Assert.Equal(Color.FromArgb(58, 61, 66), ThemeManager.GridMinor);       // #3A3D42
            Assert.Equal(Color.FromArgb(74, 78, 84), ThemeManager.GridMajor);
            Assert.Equal(Color.FromArgb(52, 152, 219), ThemeManager.PhaseWater);    // #3498db
            Assert.Equal(Color.FromArgb(224, 247, 250), ThemeManager.PhaseGas);     // #e0f7fa
            Assert.Equal(Color.FromArgb(226, 230, 235), ThemeManager.MetalLight);
            Assert.Equal(Color.FromArgb(96, 102, 110), ThemeManager.MetalDark);
        }

        [Fact]
        public void GridSignature_SameCamera_SameString()
        {
            var s1 = CachedGrid.MakeSignature(30.5f, new PointF(120.25f, -3.5f), 0.7853981633974483, 1600, 900);
            var s2 = CachedGrid.MakeSignature(30.5f, new PointF(120.25f, -3.5f), 0.7853981633974483, 1600, 900);
            Assert.Equal(s1, s2);
            Assert.NotEqual(string.Empty, s1);
        }

        [Fact]
        public void GridSignature_ChangedYaw_DifferentString()
        {
            var s1 = CachedGrid.MakeSignature(30.5f, new PointF(120.25f, -3.5f), 0.5, 1600, 900);
            var s2 = CachedGrid.MakeSignature(30.5f, new PointF(120.25f, -3.5f), 0.6, 1600, 900);
            Assert.NotEqual(s1, s2);
        }

        [Fact]
        public void GridSignature_ChangedScaleOrPan_DifferentString()
        {
            var s1 = CachedGrid.MakeSignature(30.5f, new PointF(120.25f, -3.5f), 0.5, 1600, 900);
            var s2 = CachedGrid.MakeSignature(31.0f, new PointF(120.25f, -3.5f), 0.5, 1600, 900);
            var s3 = CachedGrid.MakeSignature(30.5f, new PointF(121.25f, -3.5f), 0.5, 1600, 900);
            var s4 = CachedGrid.MakeSignature(30.5f, new PointF(120.25f, -3.5f), 0.5, 1601, 900);
            Assert.NotEqual(s1, s2);
            Assert.NotEqual(s1, s3);
            Assert.NotEqual(s1, s4);
        }
    }
}



