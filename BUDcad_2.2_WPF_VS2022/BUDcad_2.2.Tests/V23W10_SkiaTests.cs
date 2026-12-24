

using System.IO;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // Эталоны BUDcad 2.3 w10: опциональный рендер-бэкенд SkiaSharp.
    // Проверки безопасны в любом окружении: если нативная Skia недоступна — методы
    // возвращают строку ошибки и НЕ бросают исключений.
    public class V23W10_SkiaTests
    {
        [Fact]
        public void IsAvailable_DoesNotThrow()
        {
            var ok = SkiaRenderer.IsAvailable; // bool, без исключений
            Assert.True(ok || !ok);
        }

        [Fact]
        public void TryRenderToPng_DoesNotThrow_NullSafe()
        {
            var err = SkiaRenderer.TryRenderToPng(null, 2, Path.Combine(Path.GetTempPath(), "skia_null.png"), false);
            Assert.NotNull(err);
        }

        [Fact]
        public void TryRenderToPng_SmallScene_Smoke()
        {
            var scene = new VectorScene { Width = 200, Height = 120 };
            scene.Add(new VectorShape { Kind = "rect", X = 60, Y = 60, W = 80, H = 50, Stroke = System.Drawing.Color.FromArgb(60, 110, 220), Fill = System.Drawing.Color.FromArgb(230, 245, 255) });
            scene.Add(new VectorShape { Kind = "circle", X = 140, Y = 60, W = 40, H = 40, Stroke = System.Drawing.Color.Black });
            scene.Add(new VectorShape { Kind = "text", X = 100, Y = 30, Text = "Т-9", FontSize = 8.5f, Stroke = System.Drawing.Color.Black });
            var path = Path.Combine(Path.GetTempPath(), "skia_smoke_" + System.Guid.NewGuid().ToString("N") + ".png");
            try
            {
                var err = SkiaRenderer.TryRenderToPng(scene, 4, path, true);
                if (SkiaRenderer.IsAvailable)
                {
                    Assert.Null(err);
                    Assert.True(File.Exists(path), "PNG-файл не создан");
                    Assert.True(new FileInfo(path).Length > 0);
                }
                else
                {
                    Assert.NotNull(err); // Skia недоступна — честная строка ошибки
                }
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }
    }
}



