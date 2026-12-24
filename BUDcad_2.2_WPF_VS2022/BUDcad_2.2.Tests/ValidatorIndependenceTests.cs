

using System;
using System.Collections.Generic;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // v90 (КП2.1-Э7, решение коллегии 11:1x): валидатор B-методов — порт-проверка независима
    // от прочих ошибок (полная диагностика за один проход).
    public class ValidatorIndependenceTests
    {
        private static BMethodManifest Manifest()
        {
            var m = new BMethodManifest { Format = 1, Name = "Метод-тест", Version = "1.0",
                Visual = new BMethodVisual { Shape = "box", ColorHex = "#1A1C22", Label = "Тест" } };
            return m;
        }

        [Fact]
        public void V3_E7_FullDiagnostics_OnDoubleDefect()
        {
            var m = Manifest();
            m.Ports.Add(new BMethodPort { Name = "out_dist", Direction = "out", Kind = "Q", Units = "м³/ч" });
            m.Params.Add(new BMethodParam { Name = "K", Value = 1.5 });
            m.Exprs.Add(new BMethodExpr { Output = "out_dist", Expression = "foo(1)" }); // неизвестная функция
            var errors = new List<string>();
            BMethodLoader.Validate(m, errors);
            Assert.Contains(errors, e => e.Contains("неизвестная функция"));
            Assert.Contains(errors, e => e.Contains("ports: нужен хотя бы один входной порт"));
            // ДО В90 (протокол): при ошибке exprs портовые проверки молчали (errors.Count == 0).
        }

        [Fact]
        public void V3_E7_SingleDefect_NoFalsePositives()
        {
            var m = Manifest();
            m.Ports.Add(new BMethodPort { Name = "out_dist", Direction = "out", Kind = "Q", Units = "м³/ч" });
            m.Params.Add(new BMethodParam { Name = "K", Value = 1.5 });
            m.Exprs.Add(new BMethodExpr { Output = "out_dist", Expression = "in_feed * K" });
            var errors = new List<string>();
            BMethodLoader.Validate(m, errors);
            Assert.Contains(errors, e => e.Contains("ports: нужен хотя бы один входной порт"));
            Assert.DoesNotContain(errors, e => e.Contains("неизвестная функция"));
            // Выходной порт есть и вычислен — без его ошибки
            Assert.DoesNotContain(errors, e => e.Contains("выходной порт «out_dist» не вычислен"));
        }

        [Fact]
        public void V3_E7_ValidMethod_Clean()
        {
            var m = Manifest();
            m.Ports.Add(new BMethodPort { Name = "in_feed", Direction = "in", Kind = "Q", Units = "м³/ч" });
            m.Ports.Add(new BMethodPort { Name = "out_dist", Direction = "out", Kind = "Q", Units = "м³/ч" });
            m.Params.Add(new BMethodParam { Name = "K", Value = 1.5 });
            m.Exprs.Add(new BMethodExpr { Output = "out_dist", Expression = "in_feed * K" });
            var errors = new List<string>();
            BMethodLoader.Validate(m, errors);
            Assert.Empty(errors);
        }
    }
}



