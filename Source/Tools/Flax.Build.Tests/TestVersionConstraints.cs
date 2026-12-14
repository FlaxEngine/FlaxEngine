// Copyright (c) Wojciech Figat. All rights reserved.

using System;
using System.Linq;
using NUnit.Framework;

namespace Flax.Build.Tests
{
    [TestFixture]
    public class TestVersionConstraints
    {
        [Test, Sequential]
        public void TestRangeContains(
            [Values(">=1.2 <2.0", ">=1.2 <2.0", ">=1.2 <2.0", ">=1.2 <2.0", "1.2", "1.2", "=1.2", "=1.2", ">1.2", "<=2", ">= 1.2, < 2.0", "1.2.3.4")]
            string range,
            [Values("1.2", "1.9.9", "2.0", "1.1", "1.2.0", "3.0", "1.2.0", "1.2.1", "1.2", "2.0", "1.5", "1.2.3.4")]
            string version,
            [Values(true, true, false, false, true, true, true, false, false, true, true, true)]
            bool expected)
        {
            Assert.IsTrue(VersionRange.TryParse(range, out var parsed), range);
            Assert.AreEqual(expected, parsed.Contains(new Version(version)), $"{version} in {range}");
        }

        [Test]
        public void TestRangeInvalid([Values("", "   ", ">=", "abc", "1.2abc", ">=1.2 <", "~1.2", "1.2.3.4.5")] string range)
        {
            Assert.IsFalse(VersionRange.TryParse(range, out _), range);
        }

        private static ProjectInfo Project(string name, string version, params (ProjectInfo Project, string Version)[] references)
        {
            return new ProjectInfo
            {
                Name = name,
                ProjectPath = name + "/" + name + ".flaxproj",
                ProjectFolderPath = name,
                Version = new Version(version),
                References = references.Select(x => new ProjectInfo.Reference { Name = x.Project.ProjectPath, Project = x.Project, Version = x.Version }).ToArray(),
            };
        }

        [Test]
        public void TestSatisfiedConstraint()
        {
            var shared = Project("Shared", "1.4");
            var pluginA = Project("PluginA", "1.0", (shared, ">=1.2 <2.0"));
            var game = Project("Game", "1.0", (pluginA, null));

            var result = ProjectInfo.ResolveReferences(game, true);

            Assert.IsEmpty(result.UnmetConstraints);
        }

        [Test]
        public void TestUnmetConstraintAfterDuplicateResolution()
        {
            var nestedShared = Project("Shared", "2.1");
            var pluginA = Project("PluginA", "1.0", (nestedShared, ">=2.0"));
            var gameShared = Project("Shared", "1.4");
            gameShared.ProjectPath = "Game/Plugins/Shared/Shared.flaxproj";
            var game = Project("Game", "1.0", (pluginA, null), (gameShared, null));

            var result = ProjectInfo.ResolveReferences(game, false);

            Assert.AreEqual(1, result.UnmetConstraints.Count);
            var unmet = result.UnmetConstraints[0];
            Assert.AreSame(pluginA, unmet.ReferencedBy);
            Assert.AreSame(gameShared, unmet.Used);
            Assert.AreEqual("Game -> PluginA -> Shared", unmet.Chain);
        }

        [Test]
        public void TestUnmetConstraintStrict()
        {
            var shared = Project("Shared", "1.4");
            var game = Project("Game", "1.0", (shared, "<1.0"));

            Assert.AreEqual(1, ProjectInfo.ResolveReferences(game, false).UnmetConstraints.Count);
            Assert.Catch<Exception>(() => ProjectInfo.ResolveReferences(game, true));
        }

        [Test]
        public void TestInvalidConstraintIsIgnored()
        {
            var shared = Project("Shared", "1.4");
            var game = Project("Game", "1.0", (shared, "not a version"));

            Assert.DoesNotThrow(() => ProjectInfo.ResolveReferences(game, true));
        }
    }
}
