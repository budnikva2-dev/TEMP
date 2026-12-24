

// v57 (реестр п.120, Т1): каркас «Расчетного терминала» — дефолты, глубокий клон,
// JSON round-trip (ProjectSerializer). Метод (.bmethod) подгружается файлом — Т2.
// ==============================================================================
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class TerminalTests
    {
        [Fact]
        public void Terminal_Object_SerializeLoad()
        {
            var data = new ProjectData();
            data.Objects.Add(new ObjectData
            {
                Id = 5, Kind = (int)ObjectKind.CalcTerminal, Name = "Терм1", Label = "Терм1",
                TerminalMethodName = "method_demo.bmethod", TerminalMethodHash = "a1b2c3",
                TerminalMethodStatus = "загружен"
            });
            string path = Path.Combine(Path.GetTempPath(), "terminal_roundtrip_" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                ProjectSerializer.Save(path, data);
                var loaded = ProjectSerializer.Load(path);
                Assert.NotNull(loaded?.Objects);
                var od = loaded.Objects.FirstOrDefault(o => o != null && o.Id == 5);
                Assert.NotNull(od);
                Assert.Equal((int)ObjectKind.CalcTerminal, od.Kind);
                Assert.Equal("method_demo.bmethod", od.TerminalMethodName);
                Assert.Equal("a1b2c3", od.TerminalMethodHash);
                Assert.Equal("загружен", od.TerminalMethodStatus);
            }
            finally { if (File.Exists(path)) File.Delete(path); }
        }

        [Fact]
        public void Terminal_Object_DefaultsAndClone()
        {
            var t = new SceneObject { Kind = ObjectKind.CalcTerminal, Name = "Терм" };
            Assert.Equal("метод не загружен", t.TerminalMethodStatus);
            Assert.Equal("", t.TerminalMethodHash);
            Assert.NotNull(t.TerminalPorts);
            Assert.Empty(t.TerminalPorts);
            t.TerminalPorts.Add(new TerminalPortSpec { Name = "in1", IsInput = true, Units = "м³/ч", Kind = "Q" });
            var cp = t.Clone();
            Assert.NotSame(t.TerminalPorts, cp.TerminalPorts);
            cp.TerminalPorts[0].Name = "changed";
            Assert.Equal("in1", t.TerminalPorts[0].Name);
        }
    }
}



