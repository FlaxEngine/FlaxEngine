// Copyright (c) Wojciech Figat. All rights reserved.

using System;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace Flax.Build.Tests
{
    [TestFixture]
    public class TestPluginsLock
    {
        private string _folder;
        private ProjectInfo _engine;

        private ProjectInfo Project(string name, string path, string version, params (ProjectInfo Project, string Version)[] references)
        {
            var folder = Path.Combine(_folder, path);
            return new ProjectInfo
            {
                Name = name,
                ProjectPath = Path.Combine(folder, name + ".flaxproj"),
                ProjectFolderPath = folder,
                Version = version != null ? new Version(version) : null,
                References = references.Select(x => new ProjectInfo.Reference { Name = x.Project.ProjectPath, Project = x.Project, Version = x.Version }).ToArray(),
            };
        }

        private bool IsEngine(ProjectInfo project)
        {
            return project == _engine;
        }

        /// <summary>
        /// Creates the game which uses PluginA (with nested Shared 1.2) and PluginB (with nested Shared 1.4).
        /// </summary>
        private ProjectInfo CreateGame(string sharedConstraint = ">=1.2")
        {
            var sharedA = Project("Shared", "Game/Plugins/PluginA/Plugins/Shared", "1.2");
            var sharedB = Project("Shared", "Game/Plugins/PluginB/Plugins/Shared", "1.4");
            var pluginA = Project("PluginA", "Game/Plugins/PluginA", "1.0", (_engine, null), (sharedA, sharedConstraint));
            var pluginB = Project("PluginB", "Game/Plugins/PluginB", "2.1", (_engine, null), (sharedB, null));
            return Project("Game", "Game", "1.0", (_engine, null), (pluginB, null), (pluginA, ">=1.0"));
        }

        private PluginsLock Lock(ProjectInfo game)
        {
            return PluginsLock.Create(game, ProjectInfo.ResolveReferences(game, false), IsEngine);
        }

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "FlaxBuildTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(_folder, "Game"));
            _engine = Project("Flax", "Engine", "1.13");
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_folder))
                Directory.Delete(_folder, true);
        }

        [Test]
        public void TestCreate()
        {
            var game = CreateGame();
            var result = Lock(game);

            // Root project references (without engine), sorted by name
            Assert.AreEqual(new[] { "PluginA", "PluginB" }, result.References.Select(x => x.Name).ToArray());
            Assert.AreEqual(">=1.0", result.References[0].Version);
            Assert.IsNull(result.References[1].Version);

            // Used projects (without root and engine), sorted by name, with relative paths
            Assert.AreEqual(new[] { "PluginA", "PluginB", "Shared" }, result.Projects.Select(x => x.Name).ToArray());
            var shared = result.Projects[2];
            Assert.AreEqual("1.4", shared.Version);
            Assert.AreEqual("Plugins/PluginB/Plugins/Shared/Shared.flaxproj", shared.Path);
            var pluginA = result.Projects[0];
            Assert.AreEqual(1, pluginA.References.Count);
            Assert.AreEqual("Shared", pluginA.References[0].Name);
            Assert.AreEqual(">=1.2", pluginA.References[0].Version);

            // Ignored duplicates
            Assert.AreEqual(1, result.Ignored.Count);
            Assert.AreEqual("Shared", result.Ignored[0].Name);
            Assert.AreEqual("1.2", result.Ignored[0].Version);
            Assert.AreEqual("Plugins/PluginA/Plugins/Shared/Shared.flaxproj", result.Ignored[0].Path);
            Assert.AreEqual("PluginA", result.Ignored[0].ReferencedBy);
        }

        [Test]
        public void TestJsonRoundTrip()
        {
            var result = Lock(CreateGame());
            var json = result.ToJson();

            Assert.IsFalse(json.Contains('\r'));
            Assert.IsTrue(json.EndsWith("\n"));
            Assert.AreEqual(json, Lock(CreateGame()).ToJson());
            Assert.IsEmpty(PluginsLock.Compare(PluginsLock.Parse(json), result));
        }

        [Test]
        public void TestParseUnsupportedFormatVersion()
        {
            Assert.Catch<Exception>(() => PluginsLock.Parse("{ \"FormatVersion\": 999 }"));
        }

        [Test]
        public void TestCompareDetectsChanges()
        {
            var locked = Lock(CreateGame());

            // Different constraint
            var differences = PluginsLock.Compare(locked, Lock(CreateGame(">=1.3")));
            Assert.AreEqual(new[] { "PluginA: references changed" }, differences.ToArray());

            // Different version and path of the used project (Shared referenced directly by the game)
            var shared = Project("Shared", "Game/Plugins/Shared", "2.0");
            var game = CreateGame();
            game.References = game.References.Append(new ProjectInfo.Reference { Name = shared.ProjectPath, Project = shared }).ToArray();
            differences = PluginsLock.Compare(locked, Lock(game));
            Assert.IsTrue(differences.Contains("Root project references changed."));
            Assert.IsTrue(differences.Contains("Shared: locked 1.4 (Plugins/PluginB/Plugins/Shared/Shared.flaxproj), resolved 2.0 (Plugins/Shared/Shared.flaxproj)"));
            Assert.IsTrue(differences.Any(x => x.StartsWith("ignored duplicate added: Shared 1.4")));

            // Removed project
            game = CreateGame();
            game.References = game.References.Where(x => x.Project.Name != "PluginA").ToArray();
            differences = PluginsLock.Compare(locked, Lock(game));
            Assert.IsTrue(differences.Contains("PluginA: removed 1.0 (Plugins/PluginA/PluginA.flaxproj)"));
            Assert.IsTrue(differences.Any(x => x.StartsWith("ignored duplicate removed: Shared 1.2")));
        }

        [Test]
        public void TestProcessWritesOnlyWhenChanged()
        {
            var game = CreateGame();
            var path = PluginsLock.GetPath(game);

            PluginsLock.Process(game, ProjectInfo.ResolveReferences(game, false), false, IsEngine);
            Assert.IsTrue(File.Exists(path));
            var time = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(path, time);

            // Same plugins: file is not modified
            game = CreateGame();
            PluginsLock.Process(game, ProjectInfo.ResolveReferences(game, false), false, IsEngine);
            Assert.AreEqual(time, File.GetLastWriteTimeUtc(path));

            // Changed plugins: file is updated
            game = CreateGame(">=1.3");
            PluginsLock.Process(game, ProjectInfo.ResolveReferences(game, false), false, IsEngine);
            Assert.AreNotEqual(time, File.GetLastWriteTimeUtc(path));
            Assert.IsTrue(File.ReadAllText(path).Contains(">=1.3"));
        }

        [Test]
        public void TestProcessSkipsProjectWithoutPlugins()
        {
            var game = Project("Game", "Game", "1.0", (_engine, null));
            PluginsLock.Process(game, ProjectInfo.ResolveReferences(game, false), false, IsEngine);
            Assert.IsFalse(File.Exists(PluginsLock.GetPath(game)));

            // Locked mode doesn't require lock file without plugins
            Assert.DoesNotThrow(() => PluginsLock.Process(game, ProjectInfo.ResolveReferences(game, false), true, IsEngine));
        }

        [Test]
        public void TestLockedMode()
        {
            var game = CreateGame();
            var path = PluginsLock.GetPath(game);

            // Missing lock file
            Assert.Catch<Exception>(() => PluginsLock.Process(game, ProjectInfo.ResolveReferences(game, false), true, IsEngine));
            Assert.IsFalse(File.Exists(path));

            // Up to date lock file (also with CRLF line endings, eg. after git checkout on Windows)
            File.WriteAllText(path, Lock(CreateGame()).ToJson().Replace("\n", "\r\n"));
            game = CreateGame();
            Assert.DoesNotThrow(() => PluginsLock.Process(game, ProjectInfo.ResolveReferences(game, false), true, IsEngine));

            // Out of date lock file is not modified
            var json = File.ReadAllText(path);
            game = CreateGame(">=1.3");
            var ex = Assert.Catch<Exception>(() => PluginsLock.Process(game, ProjectInfo.ResolveReferences(game, false), true, IsEngine));
            StringAssert.Contains("PluginA: references changed", ex.Message);
            Assert.AreEqual(json, File.ReadAllText(path));

            // Invalid lock file
            File.WriteAllText(path, "not json");
            game = CreateGame();
            Assert.Catch<Exception>(() => PluginsLock.Process(game, ProjectInfo.ResolveReferences(game, false), true, IsEngine));
        }
    }
}
