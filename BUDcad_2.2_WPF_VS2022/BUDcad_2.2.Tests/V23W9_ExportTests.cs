

using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // Эталоны BUDcad 2.3 w9: экспорт PNG 2× — чистая санитизация имени файла.
    public class V23W9_ExportTests
    {
        [Theory]
        [InlineData("Т-9 камера", "Т-9 камера")]
        [InlineData("a/b:c*d", "a_b_c_d")]
        [InlineData("  ", "scheme")]
        [InlineData(null, "scheme")]
        [InlineData("", "scheme")]
        public void SanitizeFileName_Rules(string input, string expected)
        {
            Assert.Equal(expected, ThemeManager.SanitizeFileName(input));
        }

        [Theory]
        [InlineData("<>", "__")]
        [InlineData("a|b?c*d", "a_b_c_d")]
        [InlineData("x\"y", "x_y")]
        public void SanitizeFileName_WindowsInvalidChars(string input, string expected)
        {
            Assert.Equal(expected, ThemeManager.SanitizeFileName(input));
        }
    }
}



