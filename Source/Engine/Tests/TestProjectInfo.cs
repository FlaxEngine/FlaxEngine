// Copyright (c) Wojciech Figat. All rights reserved.

#if FLAX_TESTS
using System.Collections.Generic;
using FlaxEngine.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace FlaxEngine.Tests
{
    /// <summary>
    /// Tests for <see cref="FlaxEditor.ProjectInfo"/> serialization and references resolution.
    /// </summary>
    [TestFixture]
    public class TestProjectInfo
    {
        /// <summary>
        /// Test that saving a project file preserves the data not used by the editor (eg. build tool configuration and references version constraints).
        /// </summary>
        [Test]
        public void TestRoundTripPreservesUnknownData()
        {
            var json = "{\"Name\":\"Game\",\"Version\":\"1.0\",\"Configuration\":{\"StrictPluginDeps\":\"true\"},\"References\":[{\"Name\":\"$(EnginePath)/Flax.flaxproj\"},{\"Name\":\"$(ProjectPath)/Plugins/A/A.flaxproj\",\"Version\":\">=1.2 <2.0\"}]}";
            var project = JsonSerializer.Deserialize<FlaxEditor.ProjectInfo>(json);
            Assert.AreEqual(">=1.2 <2.0", project.References[1].Version);

            var references = new List<FlaxEditor.ProjectInfo.Reference>(project.References);
            references.Add(new FlaxEditor.ProjectInfo.Reference { Name = "$(ProjectPath)/Plugins/B/B.flaxproj" });
            project.References = references.ToArray();
            var output = JObject.Parse(JsonSerializer.Serialize(project, typeof(FlaxEditor.ProjectInfo)));

            Assert.AreEqual("true", (string)output["Configuration"]["StrictPluginDeps"]);
            Assert.AreEqual(">=1.2 <2.0", (string)output["References"][1]["Version"]);
            Assert.IsNull(output["References"][0]["Version"]);
            Assert.IsNull(output["References"][2]["Version"]);
            Assert.IsNull(output["_extraData"]);
        }

        /// <summary>
        /// Test that saving a project file keeps the CompatibleSince version (and doesn't write it when it's not specified).
        /// </summary>
        [Test]
        public void TestRoundTripCompatibleSince()
        {
            // Read from file contents
            var json = "{\"Name\":\"Shared\",\"Version\":\"1.5.3\",\"CompatibleSince\":\"1.5\",\"References\":[]}";
            var project = JsonSerializer.Deserialize<FlaxEditor.ProjectInfo>(json);
            Assert.AreEqual(new System.Version(1, 5), project.CompatibleSince);

            // Saved and loaded back
            var output = JsonSerializer.Serialize(project, typeof(FlaxEditor.ProjectInfo));
            Assert.IsNotNull(JObject.Parse(output)["CompatibleSince"]);
            var loaded = JsonSerializer.Deserialize<FlaxEditor.ProjectInfo>(output);
            Assert.AreEqual(new System.Version(1, 5), loaded.CompatibleSince);
            Assert.AreEqual(new System.Version(1, 5, 3), loaded.Version);

            // Changed in the editor
            loaded.CompatibleSince = new System.Version(1, 5, 2);
            Assert.AreEqual(new System.Version(1, 5, 2), JsonSerializer.Deserialize<FlaxEditor.ProjectInfo>(JsonSerializer.Serialize(loaded, typeof(FlaxEditor.ProjectInfo))).CompatibleSince);

            // Not specified
            project = JsonSerializer.Deserialize<FlaxEditor.ProjectInfo>("{\"Name\":\"Other\",\"Version\":\"1.0\",\"References\":[]}");
            Assert.IsNull(project.CompatibleSince);
            Assert.IsNull(JObject.Parse(JsonSerializer.Serialize(project, typeof(FlaxEditor.ProjectInfo)))["CompatibleSince"]);
        }

        private static FlaxEditor.ProjectInfo Project(string name, string path, params FlaxEditor.ProjectInfo[] references)
        {
            var references2 = new FlaxEditor.ProjectInfo.Reference[references.Length];
            for (int i = 0; i < references.Length; i++)
                references2[i] = new FlaxEditor.ProjectInfo.Reference { Name = references[i].ProjectPath, Project = references[i] };
            return new FlaxEditor.ProjectInfo { Name = name, ProjectPath = path + "/" + name + ".flaxproj", ProjectFolderPath = path, References = references2 };
        }

        /// <summary>
        /// Test that a project referenced from multiple locations resolves to the instance nearest to the root project (the same rule as the build tool).
        /// </summary>
        [Test]
        public void TestResolveDuplicatedReferences()
        {
            var nestedShared = Project("Shared", "Game/Plugins/A/Plugins/Shared");
            var pluginA = Project("PluginA", "Game/Plugins/A", nestedShared);
            var sharedB = Project("Shared", "Game/Plugins/B/Plugins/Shared");
            var pluginB = Project("PluginB", "Game/Plugins/B", sharedB);
            var gameShared = Project("Shared", "Game/Plugins/Shared");
            var game = Project("Game", "Game", pluginA, pluginB, gameShared);

            FlaxEditor.ProjectInfo.ResolveReferences(game);

            Assert.AreSame(gameShared, pluginA.References[0].Project);
            Assert.AreSame(gameShared, pluginB.References[0].Project);
            var count = 0;
            foreach (var project in game.GetAllProjects())
            {
                if (project.Name == "Shared")
                    count++;
            }
            Assert.AreEqual(1, count);
        }

        /// <summary>
        /// Test that among instances at the same distance from the root project the highest version satisfying the version constraints is used (the same rule as the build tool).
        /// </summary>
        [Test]
        public void TestResolveSameDepthUsesHighestSatisfyingVersion()
        {
            var shared12 = Project("Shared", "Game/Plugins/A/Plugins/Shared");
            shared12.Version = new System.Version(1, 2);
            var shared20 = Project("Shared", "Game/Plugins/B/Plugins/Shared");
            shared20.Version = new System.Version(2, 0);
            var shared14 = Project("Shared", "Game/Plugins/C/Plugins/Shared");
            shared14.Version = new System.Version(1, 4);
            var pluginA = Project("PluginA", "Game/Plugins/A", shared12);
            var pluginB = Project("PluginB", "Game/Plugins/B", shared20);
            var pluginC = Project("PluginC", "Game/Plugins/C", shared14);
            pluginA.References[0].Version = ">=1.2 <2.0";
            var game = Project("Game", "Game", pluginA, pluginB, pluginC);

            FlaxEditor.ProjectInfo.ResolveReferences(game);

            Assert.AreSame(shared14, pluginA.References[0].Project);
            Assert.AreSame(shared14, pluginB.References[0].Project);
            Assert.AreSame(shared14, pluginC.References[0].Project);
        }

        /// <summary>
        /// Test the version constraint added to the reference of the installed plugin (the same format as the build tool -pinPluginVersions option).
        /// </summary>
        [Test]
        public void TestDefaultVersionConstraint()
        {
            Assert.AreEqual("1.4", FlaxEditor.ProjectInfo.GetDefaultVersionConstraint(new System.Version(1, 4, 2)));
            Assert.AreEqual("0.3", FlaxEditor.ProjectInfo.GetDefaultVersionConstraint(new System.Version(0, 3)));
        }
    }
}
#endif
