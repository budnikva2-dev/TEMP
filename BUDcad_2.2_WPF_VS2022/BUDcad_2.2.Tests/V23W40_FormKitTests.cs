

using Xunit;

namespace TechScheme.Tests
{
    // Эталон w40 (P1 UI-ревизии, PSR XLIX): контракт сетки FormKit — токены не меняются молча.
    public class V23W40_FormKitTests
    {
        [Fact]
        public void FormKit_Tokens_Fixed()
        {
            Assert.Equal(130, FormKit.LabelWidth);
            Assert.Equal(24, FormKit.LabelHeight);
            Assert.Equal(140, FormKit.FieldX);
            Assert.Equal(32, FormKit.RowHeight);
            Assert.Equal(26, FormKit.ControlHeight);
        }

        [Fact]
        public void FormKit_PrimaryNotNeutral()
        {
            Assert.NotEqual(FormKit.PrimaryColor, FormKit.NeutralColor);
            Assert.NotEqual(FormKit.LabelColor, FormKit.MutedColor);
        }
    }
}



