// Copyright (c) Wojciech Figat. All rights reserved.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using NUnit.Framework;

namespace Flax.Build.Tests
{
    [TestFixture]
    public class TestPluginVersionsPinning
    {
        private string _folder;

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "FlaxBuildTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_folder))
                Directory.Delete(_folder, true);
        }

        [Test]
        public void TestDefaultConstraint()
        {
            // Minimum version (default)
            Assert.AreEqual("1.4", PluginVersionsPinning.GetDefaultConstraint(new Version(1, 4)));
            Assert.AreEqual("2.0", PluginVersionsPinning.GetDefaultConstraint(new Version(2, 0, 7)));
            Assert.AreEqual("0.3", PluginVersionsPinning.GetDefaultConstraint(new Version(0, 3, 2, 1)));
            Assert.IsTrue(VersionRange.TryParse(PluginVersionsPinning.GetDefaultConstraint(new Version(1, 4, 2)), out var minimum));
            Assert.IsTrue(minimum.Contains(new Version(1, 4, 2)));
            Assert.IsTrue(minimum.Contains(new Version(2, 0)));
            Assert.IsFalse(minimum.Contains(new Version(1, 3)));

            // Range up to the next major version
            Assert.AreEqual(">=1.4 <2.0", PluginVersionsPinning.GetDefaultConstraint(new Version(1, 4), true));
            Assert.AreEqual(">=2.0 <3.0", PluginVersionsPinning.GetDefaultConstraint(new Version(2, 0, 7), true));
            Assert.AreEqual(">=0.3 <1.0", PluginVersionsPinning.GetDefaultConstraint(new Version(0, 3, 2, 1), true));
            Assert.IsTrue(VersionRange.TryParse(PluginVersionsPinning.GetDefaultConstraint(new Version(1, 4, 2), true), out var range));
            Assert.IsTrue(range.Contains(new Version(1, 4, 2)));
            Assert.IsTrue(range.Contains(new Version(1, 9)));
            Assert.IsFalse(range.Contains(new Version(2, 0)));
        }

        [Test]
        public void TestParseMode()
        {
            Assert.IsTrue(PluginVersionsPinning.TryParseMode("", out var range));
            Assert.IsFalse(range);
            Assert.IsTrue(PluginVersionsPinning.TryParseMode(null, out range));
            Assert.IsFalse(range);
            Assert.IsTrue(PluginVersionsPinning.TryParseMode("minimum", out range));
            Assert.IsFalse(range);
            Assert.IsTrue(PluginVersionsPinning.TryParseMode("Range", out range));
            Assert.IsTrue(range);
            Assert.IsFalse(PluginVersionsPinning.TryParseMode("exact", out _));
        }

        [Test]
        public void TestAddConstraintsInline()
        {
            var json = "{\"Name\":\"Game\",\"References\":[{\"Name\":\"$(EnginePath)/Flax.flaxproj\"},{\"Name\":\"A\"},{\"Name\":\"B\",\"Version\":\">=1.0\"},{\"Name\":\"C\"}],\"Other\":{\"Name\":\"A\"}}";
            var constraints = new Dictionary<string, string> { { "A", ">=1.4 <2.0" }, { "B", ">=9.0" }, { "C", ">=2.1 <3.0" } };

            var result = PluginVersionsPinning.AddConstraints(json, constraints, out var pinned);

            Assert.AreEqual(new[] { "A", "C" }, pinned.ToArray());
            Assert.AreEqual("{\"Name\":\"Game\",\"References\":[{\"Name\":\"$(EnginePath)/Flax.flaxproj\"},{\"Name\":\"A\", \"Version\": \">=1.4 <2.0\"},{\"Name\":\"B\",\"Version\":\">=1.0\"},{\"Name\":\"C\", \"Version\": \">=2.1 <3.0\"}],\"Other\":{\"Name\":\"A\"}}", result);
        }

        [Test]
        public void TestAddConstraintsKeepsFormatting()
        {
            var json = "{\r\n" +
                       "\t\"Name\": \"Game\",\r\n" +
                       "\t// Comment\r\n" +
                       "\t\"References\": [\r\n" +
                       "\t\t{\r\n" +
                       "\t\t\t\"Name\": \"$(ProjectPath)/Plugins/A/A.flaxproj\"\r\n" +
                       "\t\t},\r\n" +
                       "\t],\r\n" +
                       "}\r\n";

            var result = PluginVersionsPinning.AddConstraints(json, new Dictionary<string, string> { { "$(ProjectPath)/Plugins/A/A.flaxproj", ">=1.4 <2.0" } }, out var pinned);

            Assert.AreEqual(1, pinned.Count);
            Assert.AreEqual(json.Replace("A.flaxproj\"\r\n", "A.flaxproj\",\r\n\t\t\t\"Version\": \">=1.4 <2.0\"\r\n"), result);
        }

        [TestCase(false, "1.4")]
        [TestCase(true, ">=1.4 <2.0")]
        public void TestPin(bool range, string expected)
        {
            var engine = new ProjectInfo { Name = "Flax", ProjectPath = Path.Combine(_folder, "Engine", "Flax.flaxproj"), ProjectFolderPath = Path.Combine(_folder, "Engine"), Version = new Version(1, 13) };
            var pluginA = new ProjectInfo { Name = "PluginA", ProjectPath = "A.flaxproj", Version = new Version(1, 4, 2) };
            var pluginB = new ProjectInfo { Name = "PluginB", ProjectPath = "B.flaxproj", Version = new Version(2, 0) };
            var pluginC = new ProjectInfo { Name = "PluginC", ProjectPath = "C.flaxproj", Version = new Version(1, 0), IsVersionMissing = true };
            var path = Path.Combine(_folder, "Game.flaxproj");
            File.WriteAllText(path, "{\"Name\":\"Game\",\"References\":[{\"Name\":\"$(EnginePath)/Flax.flaxproj\"},{\"Name\":\"A\"},{\"Name\":\"B\",\"Version\":\">=1.0\"},{\"Name\":\"C\"}]}");
            var game = new ProjectInfo
            {
                Name = "Game",
                ProjectPath = path,
                ProjectFolderPath = _folder,
                References = new[]
                {
                    new ProjectInfo.Reference { Name = "$(EnginePath)/Flax.flaxproj", Project = engine },
                    new ProjectInfo.Reference { Name = "A", Project = pluginA },
                    new ProjectInfo.Reference { Name = "B", Project = pluginB, Version = ">=1.0" },
                    new ProjectInfo.Reference { Name = "C", Project = pluginC },
                },
            };

            // Only PluginA is pinned: engine is excluded, PluginB has constraint, PluginC doesn't specify version
            Assert.AreEqual(1, PluginVersionsPinning.Pin(game, x => x == engine, range));
            Assert.AreEqual(expected, game.References[1].Version);
            Assert.AreEqual(">=1.0", game.References[2].Version);
            Assert.IsNull(game.References[3].Version);
            using (var document = JsonDocument.Parse(File.ReadAllText(path)))
            {
                var references = document.RootElement.GetProperty("References");
                Assert.IsFalse(references[0].TryGetProperty("Version", out _));
                Assert.AreEqual(expected, references[1].GetProperty("Version").GetString());
                Assert.AreEqual(">=1.0", references[2].GetProperty("Version").GetString());
                Assert.IsFalse(references[3].TryGetProperty("Version", out _));
            }

            // Second run doesn't modify anything
            var contents = File.ReadAllText(path);
            Assert.AreEqual(0, PluginVersionsPinning.Pin(game, x => x == engine, range));
            Assert.AreEqual(contents, File.ReadAllText(path));
        }

        [Test]
        public void TestLoadMarksMissingVersion()
        {
            var withVersion = Path.Combine(_folder, "WithVersion.flaxproj");
            var withoutVersion = Path.Combine(_folder, "WithoutVersion.flaxproj");
            File.WriteAllText(withVersion, "{\"Name\":\"WithVersion\",\"Version\":\"1.0\"}");
            File.WriteAllText(withoutVersion, "{\"Name\":\"WithoutVersion\"}");

            Assert.IsFalse(ProjectInfo.Load(withVersion).IsVersionMissing);
            var project = ProjectInfo.Load(withoutVersion);
            Assert.IsTrue(project.IsVersionMissing);
            Assert.AreEqual(new Version(1, 0), project.Version);
        }
    }
}
