// Copyright (c) Wojciech Figat. All rights reserved.

using System.Collections.Generic;
using NUnit.Framework;

namespace Flax.Build.Tests
{
    [TestFixture]
    public class TestDuplicatedRules
    {
        private ProjectInfo _shared, _sharedFork, _game;
        private Dictionary<string, string> _files;
        private Dictionary<string, ProjectInfo> _fileProjects;

        [SetUp]
        public void SetUp()
        {
            _shared = new ProjectInfo { Name = "Shared" };
            _sharedFork = new ProjectInfo { Name = "SharedFork" };
            _game = new ProjectInfo { Name = "Game" };
            _files = new Dictionary<string, string>();
            _fileProjects = new Dictionary<string, ProjectInfo>();
            Add(_game, "Game/Source/Game/Game.Build.cs", "using Flax.Build;\n\npublic class Game : GameModule\n{\n}\n");
            Add(_shared, "Shared/Source/Shared/Shared.Build.cs", "using Flax.Build;\n\n/// <summary>\n/// Shared module.\n/// </summary>\npublic class Shared : GameModule\n{\n}\n");
        }

        private void Add(ProjectInfo project, string path, string contents)
        {
            _files[path] = contents;
            _fileProjects[path] = project;
        }

        private List<string> Find()
        {
            return Builder.FindDuplicatedRules(_fileProjects, x => _files[x]);
        }

        [Test]
        public void TestNoDuplicates()
        {
            Add(_sharedFork, "SharedFork/Source/SharedFork/SharedFork.Build.cs", "public class SharedFork : GameModule { }");
            Assert.IsEmpty(Find());
        }

        [Test]
        public void TestRenamedForkWithSameModule()
        {
            Add(_sharedFork, "SharedFork/Source/Shared/Shared.Build.cs", "using Flax.Build;\n\npublic sealed class Shared : GameModule\n{\n}\n");

            var result = Find();

            Assert.AreEqual(1, result.Count);
            StringAssert.StartsWith("Module or target Shared is defined in multiple projects: Shared (Shared/Source/Shared/Shared.Build.cs), SharedFork (SharedFork/Source/Shared/Shared.Build.cs).", result[0]);
        }

        [Test]
        public void TestDuplicatedTarget()
        {
            Add(_shared, "Shared/Source/SharedTarget.Build.cs", "public class SharedTarget : GameProjectTarget { }");
            Add(_sharedFork, "SharedFork/Source/SharedTarget.Build.cs", "using Flax.Build; public class SharedTarget : GameProjectTarget { }");

            var result = Find();

            Assert.AreEqual(1, result.Count);
            StringAssert.StartsWith("Module or target SharedTarget ", result[0]);
        }

        [Test]
        public void TestSameProjectIsNotReported()
        {
            // Duplicates within a single project are reported by the compiler
            Add(_shared, "Shared/Source/Other/Shared.Build.cs", "public class Shared : GameModule { }");
            Assert.IsEmpty(Find());
        }

        [Test]
        public void TestNamespacedAndPartialClassesAreSkipped()
        {
            Add(_sharedFork, "SharedFork/Source/Shared/Shared.Build.cs", "namespace SharedFork\n{\n    public class Shared : GameModule { }\n}\n");
            Add(_sharedFork, "SharedFork/Source/Game/Game.Build.cs", "public partial class Game { }");
            Assert.IsEmpty(Find());
        }

        [Test]
        public void TestCommentedClassIsIgnored()
        {
            Add(_sharedFork, "SharedFork/Source/SharedFork/SharedFork.Build.cs", "// public class Shared : GameModule\npublic class SharedFork : GameModule { }");
            Assert.IsEmpty(Find());
        }
    }
}
