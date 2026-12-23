// Copyright (c) Wojciech Figat. All rights reserved.

using System;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace Flax.Build.Tests
{
    [TestFixture]
    public class TestCompatibleSince
    {
        private static ProjectInfo Project(string name, string path, string version, string compatibleSince = null, params (ProjectInfo Project, string Version)[] references)
        {
            return new ProjectInfo
            {
                Name = name,
                ProjectPath = path + "/" + name + ".flaxproj",
                ProjectFolderPath = path,
                Version = new Version(version),
                CompatibleSince = compatibleSince != null ? new Version(compatibleSince) : null,
                References = references.Select(x => new ProjectInfo.Reference { Name = x.Project.ProjectPath, Project = x.Project, Version = x.Version }).ToArray(),
            };
        }

        [Test]
        public void TestRangeMinimum()
        {
            Version Minimum(string text)
            {
                Assert.IsTrue(VersionRange.TryParse(text, out var range), text);
                return range.Minimum;
            }
            Assert.AreEqual(new Version(1, 2, 0, 0), Minimum(">=1.2 <2.0"));
            Assert.AreEqual(new Version(1, 4, 0, 0), Minimum("1.4"));
            Assert.AreEqual(new Version(1, 3, 0, 0), Minimum("=1.3"));
            Assert.AreEqual(new Version(1, 5, 0, 0), Minimum(">1.2 >=1.5"));
            Assert.IsNull(Minimum("<2.0"));
        }

        [Test]
        public void TestAreVersionsCompatible()
        {
            bool Compatible(string a, string b, string bCompatibleSince = null) => ProjectInfo.AreVersionsCompatible(Project("Shared", "A", a), Project("Shared", "B", b, bCompatibleSince));

            // Without CompatibleSince: the same major version
            Assert.IsTrue(Compatible("1.4.2", "1.5.3"));
            Assert.IsFalse(Compatible("1.4", "2.0"));

            // With CompatibleSince of the newer version
            Assert.IsFalse(Compatible("1.4.2", "1.5.3", "1.5"));
            Assert.IsTrue(Compatible("1.5.0", "1.5.3", "1.5"));
            Assert.IsTrue(Compatible("1.5", "1.5.3", "1.5.0"));
            Assert.IsTrue(Compatible("1.9", "2.1", "1.8"));
            Assert.IsFalse(Compatible("1.7", "2.1", "1.8"));

            // CompatibleSince of the older version doesn't matter
            Assert.IsTrue(ProjectInfo.AreVersionsCompatible(Project("Shared", "A", "1.5.3", "1.5"), Project("Shared", "B", "1.5.4")));

            // Invalid CompatibleSince (higher than the version) is ignored
            Assert.IsTrue(Compatible("1.4.2", "1.5.3", "2.0"));
            Assert.IsNull(ProjectInfo.GetCompatibleSince(Project("Shared", "B", "1.5.3", "2.0")));
        }

        [Test]
        public void TestIncompatibleDuplicate()
        {
            ProjectInfo Game(string compatibleSince)
            {
                var sharedA = Project("Shared", "Game/Plugins/A/Plugins/Shared", "1.4.2");
                var sharedB = Project("Shared", "Game/Plugins/B/Plugins/Shared", "1.5.3", compatibleSince);
                var pluginA = Project("PluginA", "Game/Plugins/A", "1.0", null, (sharedA, null));
                var pluginB = Project("PluginB", "Game/Plugins/B", "1.0", null, (sharedB, null));
                return Project("Game", "Game", "1.0", null, (pluginA, null), (pluginB, null));
            }

            // Without CompatibleSince minor version difference is not an error
            Assert.DoesNotThrow(() => ProjectInfo.ResolveReferences(Game(null), true));

            // With CompatibleSince it's like a different major version: warning or error in strict mode
            Assert.AreEqual(1, ProjectInfo.ResolveReferences(Game("1.5"), false).Duplicates.Count);
            var ex = Assert.Catch<Exception>(() => ProjectInfo.ResolveReferences(Game("1.5"), true));
            StringAssert.Contains("is not compatible with versions before 1.5", ex.Message);
        }

        [Test]
        public void TestConstraintBelowCompatibleSince()
        {
            ProjectInfo.ReferencesResolution Resolve(string constraint, string compatibleSince)
            {
                var shared = Project("Shared", "Game/Plugins/A/Plugins/Shared", "1.5.3", compatibleSince);
                var pluginA = Project("PluginA", "Game/Plugins/A", "1.0", null, (shared, constraint));
                var game = Project("Game", "Game", "1.0", null, (pluginA, null));
                return ProjectInfo.ResolveReferences(game, false);
            }

            // PluginA was made for 1.4 but used 1.5.3 is not compatible with versions before 1.5
            var result = Resolve("1.4", "1.5");
            Assert.AreEqual(1, result.UnmetConstraints.Count);
            Assert.IsTrue(result.UnmetConstraints[0].Incompatible);
            Assert.AreEqual("Game -> PluginA -> Shared", result.UnmetConstraints[0].Chain);
            Assert.AreEqual(1, Resolve(">=1.4 <2.0", "1.5").UnmetConstraints.Count);

            // Constraint that requires compatible version, has no lower bound or the project has no CompatibleSince
            Assert.IsEmpty(Resolve(">=1.5", "1.5").UnmetConstraints);
            Assert.IsEmpty(Resolve("<2.0", "1.5").UnmetConstraints);
            Assert.IsEmpty(Resolve("1.4", null).UnmetConstraints);

            // Constraint out of range is reported as regular unmet constraint
            result = Resolve(">=1.4 <1.5", "1.5");
            Assert.AreEqual(1, result.UnmetConstraints.Count);
            Assert.IsFalse(result.UnmetConstraints[0].Incompatible);

            // Strict mode fails
            var shared = Project("Shared", "Game/Plugins/A/Plugins/Shared", "1.5.3", "1.5");
            var game = Project("Game", "Game", "1.0", null, (Project("PluginA", "Game/Plugins/A", "1.0", null, (shared, "1.4")), null));
            var ex = Assert.Catch<Exception>(() => ProjectInfo.ResolveReferences(game, true));
            StringAssert.Contains("not compatible with versions before 1.5", ex.Message);
        }

        [Test]
        public void TestLoadFromFile()
        {
            var folder = Path.Combine(Path.GetTempPath(), "FlaxBuildTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                var path = Path.Combine(folder, "Shared.flaxproj");
                File.WriteAllText(path, "{\"Name\":\"Shared\",\"Version\":\"1.5.3\",\"CompatibleSince\":\"1.5\"}");
                var project = ProjectInfo.Load(path);
                Assert.AreEqual(new Version(1, 5), project.CompatibleSince);

                path = Path.Combine(folder, "Other.flaxproj");
                File.WriteAllText(path, "{\"Name\":\"Other\",\"Version\":\"1.0\"}");
                Assert.IsNull(ProjectInfo.Load(path).CompatibleSince);
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }
    }
}
