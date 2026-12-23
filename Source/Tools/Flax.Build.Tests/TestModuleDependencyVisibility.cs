// Copyright (c) Wojciech Figat. All rights reserved.

using System.Linq;
using NUnit.Framework;

namespace Flax.Build.Tests
{
    [TestFixture]
    public class TestModuleDependencyVisibility
    {
        private ProjectInfo _engine, _shared, _pluginA, _game;
        private Module _engineCore, _sharedModule, _pluginAModule, _gameModule, _gameEditorModule;

        private static ProjectInfo Project(string name, params ProjectInfo[] references)
        {
            return new ProjectInfo
            {
                Name = name,
                ProjectPath = name + "/" + name + ".flaxproj",
                ProjectFolderPath = name,
                References = references.Select(x => new ProjectInfo.Reference { Name = x.ProjectPath, Project = x }).ToArray(),
            };
        }

        private static Module Module(string name, ProjectInfo project)
        {
            return new Module { Name = name, BinaryModuleName = name, Project = project };
        }

        [SetUp]
        public void SetUp()
        {
            _engine = Project("Flax");
            _shared = Project("Shared", _engine);
            _pluginA = Project("PluginA", _engine, _shared);
            _game = Project("Game", _engine, _pluginA);
            _engineCore = Module("Core", _engine);
            _sharedModule = Module("Shared", _shared);
            _pluginAModule = Module("PluginA", _pluginA);
            _gameModule = Module("Game", _game);
            _gameEditorModule = Module("GameEditor", _game);
        }

        [Test]
        public void TestSameProject()
        {
            Assert.IsTrue(Builder.IsDependencyVisible(_gameEditorModule, _gameModule, _engine));
        }

        [Test]
        public void TestDirectlyReferencedProject()
        {
            Assert.IsTrue(Builder.IsDependencyVisible(_gameModule, _pluginAModule, _engine));
            Assert.IsTrue(Builder.IsDependencyVisible(_pluginAModule, _sharedModule, _engine));
        }

        [Test]
        public void TestEngineAlwaysVisible()
        {
            var noEngineRef = Project("NoEngineRef");
            Assert.IsTrue(Builder.IsDependencyVisible(Module("NoEngineRef", noEngineRef), _engineCore, _engine));
        }

        [Test]
        public void TestTransitiveProjectNotVisible()
        {
            Assert.IsFalse(Builder.IsDependencyVisible(_gameModule, _sharedModule, _engine));
        }

        [Test]
        public void TestTransitiveProjectVisibleWhenReferenced()
        {
            _game.References = _game.References.Append(new ProjectInfo.Reference { Name = _shared.ProjectPath, Project = _shared }).ToArray();
            Assert.IsTrue(Builder.IsDependencyVisible(_gameModule, _sharedModule, _engine));
        }

        [Test]
        public void TestModulesOutsideProjectsAreNotChecked()
        {
            var external = Module("External", null);
            Assert.IsTrue(Builder.IsDependencyVisible(_gameModule, external, _engine));
            Assert.IsTrue(Builder.IsDependencyVisible(external, _sharedModule, _engine));
        }
    }
}
