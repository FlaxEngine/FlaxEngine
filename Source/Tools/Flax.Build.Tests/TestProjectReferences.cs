// Copyright (c) Wojciech Figat. All rights reserved.

using System;
using System.Linq;
using NUnit.Framework;

namespace Flax.Build.Tests
{
    [TestFixture]
    public class TestProjectReferences
    {
        private static ProjectInfo Project(string name, string path, string version, params ProjectInfo[] references)
        {
            return new ProjectInfo
            {
                Name = name,
                ProjectPath = path + "/" + name + ".flaxproj",
                ProjectFolderPath = path,
                Version = new Version(version),
                References = references.Select(x => new ProjectInfo.Reference { Name = x.ProjectPath, Project = x }).ToArray(),
            };
        }

        [Test]
        public void TestNoDuplicates()
        {
            var shared = Project("Shared", "Game/Plugins/A/Plugins/Shared", "1.0");
            var pluginA = Project("PluginA", "Game/Plugins/A", "1.0", shared);
            var game = Project("Game", "Game", "1.0", pluginA);

            var duplicates = ProjectInfo.ResolveReferences(game, false).Duplicates;

            Assert.IsEmpty(duplicates);
            Assert.AreSame(shared, pluginA.References[0].Project);
        }

        [Test]
        public void TestNestedDuplicateUsesNearestToRoot()
        {
            var nestedShared = Project("Shared", "Game/Plugins/A/Plugins/Shared", "1.0");
            var pluginA = Project("PluginA", "Game/Plugins/A", "1.0", nestedShared);
            var gameShared = Project("Shared", "Game/Plugins/Shared", "1.0");
            var game = Project("Game", "Game", "1.0", pluginA, gameShared);

            var duplicates = ProjectInfo.ResolveReferences(game, false).Duplicates;

            Assert.AreEqual(1, duplicates.Count);
            Assert.AreSame(gameShared, duplicates[0].Used);
            Assert.AreSame(nestedShared, duplicates[0].Ignored);
            Assert.AreSame(pluginA, duplicates[0].ReferencedBy);
            Assert.AreSame(gameShared, pluginA.References[0].Project);
            Assert.AreEqual(1, game.GetAllProjects().Count(x => x.Name == "Shared"));
        }

        [Test]
        public void TestSameDepthDuplicateUsesDeclarationOrder()
        {
            var sharedA = Project("Shared", "Game/Plugins/A/Plugins/Shared", "1.0");
            var sharedB = Project("Shared", "Game/Plugins/B/Plugins/Shared", "1.0");
            var pluginA = Project("PluginA", "Game/Plugins/A", "1.0", sharedA);
            var pluginB = Project("PluginB", "Game/Plugins/B", "1.0", sharedB);
            var game = Project("Game", "Game", "1.0", pluginA, pluginB);

            var duplicates = ProjectInfo.ResolveReferences(game, false).Duplicates;

            Assert.AreEqual(1, duplicates.Count);
            Assert.AreSame(sharedA, pluginA.References[0].Project);
            Assert.AreSame(sharedA, pluginB.References[0].Project);
        }

        [Test]
        public void TestSameDepthDuplicateUsesHighestVersion()
        {
            var sharedA = Project("Shared", "Game/Plugins/A/Plugins/Shared", "1.2");
            var sharedB = Project("Shared", "Game/Plugins/B/Plugins/Shared", "1.4");
            var pluginA = Project("PluginA", "Game/Plugins/A", "1.0", sharedA);
            var pluginB = Project("PluginB", "Game/Plugins/B", "1.0", sharedB);
            var game = Project("Game", "Game", "1.0", pluginA, pluginB);

            ProjectInfo.ResolveReferences(game, false);

            Assert.AreSame(sharedB, pluginA.References[0].Project);
            Assert.AreSame(sharedB, pluginB.References[0].Project);
        }

        [Test]
        public void TestSameDepthDuplicateRespectsConstraints()
        {
            var sharedA = Project("Shared", "Game/Plugins/A/Plugins/Shared", "1.4");
            var sharedB = Project("Shared", "Game/Plugins/B/Plugins/Shared", "2.0");
            var pluginA = Project("PluginA", "Game/Plugins/A", "1.0", sharedA);
            pluginA.References[0].Version = "<2.0";
            var pluginB = Project("PluginB", "Game/Plugins/B", "1.0", sharedB);
            var game = Project("Game", "Game", "1.0", pluginA, pluginB);

            var result = ProjectInfo.ResolveReferences(game, false);

            Assert.AreSame(sharedA, pluginB.References[0].Project);
            Assert.IsEmpty(result.UnmetConstraints);
            Assert.AreEqual(1, result.Duplicates.Count);
        }

        [Test]
        public void TestSameDepthDuplicateUnsatisfiableConstraintsUsesHighestVersion()
        {
            var sharedA = Project("Shared", "Game/Plugins/A/Plugins/Shared", "1.4");
            var sharedB = Project("Shared", "Game/Plugins/B/Plugins/Shared", "2.0");
            var pluginA = Project("PluginA", "Game/Plugins/A", "1.0", sharedA);
            pluginA.References[0].Version = ">=3.0";
            var pluginB = Project("PluginB", "Game/Plugins/B", "1.0", sharedB);
            var game = Project("Game", "Game", "1.0", pluginA, pluginB);

            var result = ProjectInfo.ResolveReferences(game, false);

            Assert.AreSame(sharedB, pluginA.References[0].Project);
            Assert.AreEqual(1, result.UnmetConstraints.Count);
        }

        [Test]
        public void TestDepthWinsOverHigherVersion()
        {
            var nestedShared = Project("Shared", "Game/Plugins/A/Plugins/Shared", "3.0");
            var pluginA = Project("PluginA", "Game/Plugins/A", "1.0", nestedShared);
            var gameShared = Project("Shared", "Game/Plugins/Shared", "1.0");
            var game = Project("Game", "Game", "1.0", pluginA, gameShared);

            ProjectInfo.ResolveReferences(game, false);

            Assert.AreSame(gameShared, pluginA.References[0].Project);
        }

        [Test]
        public void TestSameVersionWithMissingComponentsUsesDeclarationOrder()
        {
            var sharedA = Project("Shared", "Game/Plugins/A/Plugins/Shared", "1.2");
            var sharedB = Project("Shared", "Game/Plugins/B/Plugins/Shared", "1.2.0");
            var pluginA = Project("PluginA", "Game/Plugins/A", "1.0", sharedA);
            var pluginB = Project("PluginB", "Game/Plugins/B", "1.0", sharedB);
            var game = Project("Game", "Game", "1.0", pluginA, pluginB);

            ProjectInfo.ResolveReferences(game, false);

            Assert.AreSame(sharedA, pluginB.References[0].Project);
        }

        [Test]
        public void TestIgnoredDuplicateReferencesAreDropped()
        {
            var onlyInNested = Project("OnlyInNested", "Game/Plugins/A/Plugins/Shared/Plugins/OnlyInNested", "1.0");
            var nestedShared = Project("Shared", "Game/Plugins/A/Plugins/Shared", "1.0", onlyInNested);
            var pluginA = Project("PluginA", "Game/Plugins/A", "1.0", nestedShared);
            var gameShared = Project("Shared", "Game/Plugins/Shared", "1.0");
            var game = Project("Game", "Game", "1.0", pluginA, gameShared);

            ProjectInfo.ResolveReferences(game, false);

            var all = game.GetAllProjects();
            Assert.IsFalse(all.Any(x => ReferenceEquals(x, nestedShared)));
            Assert.IsFalse(all.Any(x => ReferenceEquals(x, onlyInNested)));
        }

        [Test]
        public void TestMajorVersionMismatch()
        {
            ProjectInfo CreateGraph()
            {
                var nestedShared = Project("Shared", "Game/Plugins/A/Plugins/Shared", "2.0");
                var pluginA = Project("PluginA", "Game/Plugins/A", "1.0", nestedShared);
                var gameShared = Project("Shared", "Game/Plugins/Shared", "1.4");
                return Project("Game", "Game", "1.0", pluginA, gameShared);
            }

            Assert.AreEqual(1, ProjectInfo.ResolveReferences(CreateGraph(), false).Duplicates.Count);
            Assert.Catch<Exception>(() => ProjectInfo.ResolveReferences(CreateGraph(), true));
        }

        [Test]
        public void TestMinorVersionMismatchIsNotStrictError()
        {
            var nestedShared = Project("Shared", "Game/Plugins/A/Plugins/Shared", "1.2");
            var pluginA = Project("PluginA", "Game/Plugins/A", "1.0", nestedShared);
            var gameShared = Project("Shared", "Game/Plugins/Shared", "1.4");
            var game = Project("Game", "Game", "1.0", pluginA, gameShared);

            Assert.DoesNotThrow(() => ProjectInfo.ResolveReferences(game, true));
            Assert.AreSame(gameShared, pluginA.References[0].Project);
        }

        [Test]
        public void TestCycleTerminates()
        {
            var pluginA = Project("PluginA", "Game/Plugins/A", "1.0");
            var pluginB = Project("PluginB", "Game/Plugins/B", "1.0", pluginA);
            pluginA.References = new[] { new ProjectInfo.Reference { Name = pluginB.ProjectPath, Project = pluginB } };
            var nestedA = Project("PluginA", "Game/Plugins/B/Plugins/A", "1.0");
            pluginB.References = pluginB.References.Append(new ProjectInfo.Reference { Name = nestedA.ProjectPath, Project = nestedA }).ToArray();
            var game = Project("Game", "Game", "1.0", pluginA);

            var duplicates = ProjectInfo.ResolveReferences(game, false).Duplicates;

            Assert.AreEqual(1, duplicates.Count);
            Assert.AreSame(pluginA, pluginB.References[1].Project);
        }
    }
}
