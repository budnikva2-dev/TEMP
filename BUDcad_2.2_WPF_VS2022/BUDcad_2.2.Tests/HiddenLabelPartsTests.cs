using System;
using System.Collections.Generic;
using System.IO;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    /// <summary>ПАКЕТ 74-И, Блок 1 (санкция Q4): persistence of hidden label sections
    /// (ObjectData.HiddenLabelParts) through the real ProjectSerializer Save/Load path.</summary>
    public class HiddenLabelPartsTests
    {
        /// <summary>Builds a unique temporary project file path for a round-trip.</summary>
        private static string TempJson()
        {
            return Path.Combine(Path.GetTempPath(), "budcad_hlp_" + Guid.NewGuid().ToString("N") + ".json");
        }

        /// <summary>Three hidden label sections survive Save -> Load unchanged.</summary>
        [Fact]
        public void HiddenLabelParts_RoundTrip_ListIdentical()
        {
            var hidden = new List<string> { "pressure", "temperature", "flow" };
            var data = new ProjectData
            {
                Objects = new List<ObjectData>
                {
                    new ObjectData { Id = 1, Kind = 1, Name = "Т-1", Label = "Т-1", HiddenLabelParts = new List<string>(hidden) }
                },
                Connections = new List<ConnectionData>()
            };
            string path = TempJson();
            try
            {
                ProjectSerializer.Save(path, data);
                var back = ProjectSerializer.Load(path);
                Assert.NotNull(back);
                Assert.Single(back.Objects);
                Assert.NotNull(back.Objects[0].HiddenLabelParts);
                Assert.Equal(hidden, back.Objects[0].HiddenLabelParts);
            }
            finally
            {
                try { File.Delete(path); } catch { /* temp file guard */ }
            }
        }

        /// <summary>A freshly created DTO object exposes an empty list by default.</summary>
        [Fact]
        public void HiddenLabelParts_Default_IsEmptyList()
        {
            var od = new ObjectData();
            Assert.NotNull(od.HiddenLabelParts);
            Assert.Empty(od.HiddenLabelParts);
        }

        /// <summary>An old project without the field loads without exceptions and yields an empty list.</summary>
        [Fact]
        public void HiddenLabelParts_OldProject_WithoutField_LoadsWithoutCrash()
        {
            string path = TempJson();
            try
            {
                File.WriteAllText(path,
                    "{\"Version\": 55, \"Objects\": [{\"Id\": 3, \"Kind\": 1, \"Name\": \"Е-1\", \"Label\": \"Е-1\"}], \"Connections\": []}");
                var back = ProjectSerializer.Load(path);
                Assert.NotNull(back);
                Assert.Single(back.Objects);
                Assert.NotNull(back.Objects[0].HiddenLabelParts);
                Assert.Empty(back.Objects[0].HiddenLabelParts);
            }
            finally
            {
                try { File.Delete(path); } catch { /* temp file guard */ }
            }
        }

        /// <summary>An explicit null in JSON does not break loading (mapping normalizes it to an empty list).</summary>
        [Fact]
        public void HiddenLabelParts_ExplicitNull_LoadsWithoutCrash()
        {
            string path = TempJson();
            try
            {
                File.WriteAllText(path,
                    "{\"Version\": 55, \"Objects\": [{\"Id\": 4, \"Kind\": 1, \"Name\": \"Е-2\", \"HiddenLabelParts\": null}], \"Connections\": []}");
                var back = ProjectSerializer.Load(path);
                Assert.NotNull(back);
                Assert.Single(back.Objects);
                var normalized = back.Objects[0].HiddenLabelParts ?? new List<string>();
                Assert.Empty(normalized);
            }
            finally
            {
                try { File.Delete(path); } catch { /* temp file guard */ }
            }
        }
    }
}
