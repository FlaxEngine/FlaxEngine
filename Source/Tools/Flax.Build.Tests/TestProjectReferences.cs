// Copyright (c) Wojciech Figat. All rights reserved.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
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

        /// <summary>
        /// The version constraint comparator used by the tests oracle (independent of <see cref="VersionRange"/>).
        /// </summary>
        private struct Comparator
        {
            public string Operator; // Empty for minimum version
            public int[] Version;

            public override string ToString()
            {
                return Operator + string.Join(".", Version);
            }
        }

        private static readonly string[] Operators = { "", ">=", ">", "<=", "<", "=" };

        private static int[] ParseVersion(string text)
        {
            // Normalized: missing build and revision are zero
            var parts = text.Split('.').Select(int.Parse).ToList();
            while (parts.Count < 4)
                parts.Add(0);
            return parts.ToArray();
        }

        private static int CompareVersions(int[] a, int[] b)
        {
            for (int i = 0; i < 4; i++)
            {
                if (a[i] != b[i])
                    return a[i] < b[i] ? -1 : 1;
            }
            return 0;
        }

        private static bool Satisfies(int[] version, Comparator comparator)
        {
            var c = CompareVersions(version, ParseVersion(string.Join(".", comparator.Version)));
            switch (comparator.Operator)
            {
            case "":
            case ">=": return c >= 0;
            case ">": return c > 0;
            case "<=": return c <= 0;
            case "<": return c < 0;
            case "=": return c == 0;
            default: throw new ArgumentException(comparator.Operator);
            }
        }

        /// <summary>
        /// The expected selection: the highest version that satisfies all constraints (or the highest version if none does), the first declared on equal versions.
        /// </summary>
        private static int ExpectedSelection(string[] versions, Comparator[][] constraints)
        {
            var all = constraints.SelectMany(x => x).ToArray();
            var parsed = versions.Select(ParseVersion).ToArray();
            var candidates = Enumerable.Range(0, versions.Length).Where(i => all.All(c => Satisfies(parsed[i], c))).ToList();
            if (candidates.Count == 0)
                candidates = Enumerable.Range(0, versions.Length).ToList();
            var best = candidates[0];
            foreach (var i in candidates)
            {
                if (CompareVersions(parsed[i], parsed[best]) > 0)
                    best = i;
            }
            return best;
        }

        /// <summary>
        /// Resolves the game which uses plugins (one per version) where each plugin contains its own copy of Shared project with the given version and references it with the given constraint (all copies are at the same depth). Returns the index of the used copy.
        /// </summary>
        private static int ActualSelection(string[] versions, Comparator[][] constraints)
        {
            var shared = new ProjectInfo[versions.Length];
            var plugins = new ProjectInfo[versions.Length];
            for (int i = 0; i < versions.Length; i++)
            {
                shared[i] = Project("Shared", $"Game/Plugins/Plugin{i}/Plugins/Shared", versions[i]);
                plugins[i] = Project($"Plugin{i}", $"Game/Plugins/Plugin{i}", "1.0", shared[i]);
                plugins[i].References[0].Version = constraints[i].Length != 0 ? string.Join(" ", constraints[i].Select(x => x.ToString())) : null;
            }
            var game = Project("Game", "Game", "1.0", plugins);

            ProjectInfo.ResolveReferences(game, false);

            var used = plugins[0].References[0].Project;
            for (int i = 1; i < plugins.Length; i++)
            {
                if (!ReferenceEquals(used, plugins[i].References[0].Project))
                    return -1; // All references should use the same copy
            }
            return Array.IndexOf(shared, used);
        }

        private static string Describe(string[] versions, Comparator[][] constraints)
        {
            return string.Join(", ", versions.Select((x, i) => $"Shared {x} (constraint: '{string.Join(" ", constraints[i].Select(c => c.ToString()))}')"));
        }

        /// <summary>
        /// Runs the action with console output disabled (resolving references logs warnings about duplicates and unmet constraints for every case).
        /// </summary>
        private static void WithoutConsoleOutput(Action action)
        {
            var output = Console.Out;
            var error = Console.Error;
            Console.SetOut(TextWriter.Null);
            Console.SetError(TextWriter.Null);
            try
            {
                action();
            }
            finally
            {
                Console.SetOut(output);
                Console.SetError(error);
            }
        }

        /// <summary>
        /// Tests all combinations of small versions and constraints for 1-3 copies at the same depth (the selection depends only on comparing versions so small numbers cover all relations between versions).
        /// Two references with constraints are tested for 2 copies, one for 3 copies (to keep the test fast).
        /// </summary>
        [Test]
        public void TestSameDepthSelectionExhaustive()
        {
            var versions = new[] { "0.1", "1.0", "1.0.0", "1.0.1", "1.1", "2.0" };
            var comparators = new List<Comparator[]> { Array.Empty<Comparator>() };
            foreach (var op in Operators)
            {
                foreach (var version in versions)
                    comparators.Add(new[] { new Comparator { Operator = op, Version = version.Split('.').Select(int.Parse).ToArray() } });
            }

            int cases = 0;
            var failures = new List<string>();
            WithoutConsoleOutput(() =>
            {
                for (int count = 1; count <= 3; count++)
                {
                    // All versions combinations
                    foreach (var combination in Combinations(versions, count))
                    {
                        // All constraints of the first two references (constraints of all references are combined so it covers ranges too)
                        foreach (var c0 in comparators)
                        {
                            foreach (var c1 in count == 2 ? comparators : new List<Comparator[]> { Array.Empty<Comparator>() })
                            {
                                var constraints = new Comparator[count][];
                                for (int i = 0; i < count; i++)
                                    constraints[i] = i == 0 ? c0 : i == 1 ? c1 : Array.Empty<Comparator>();
                                var expected = ExpectedSelection(combination, constraints);
                                var actual = ActualSelection(combination, constraints);
                                cases++;
                                if (expected != actual && failures.Count < 10)
                                    failures.Add($"{Describe(combination, constraints)}: expected copy {expected}, got {actual}");
                            }
                        }
                    }
                }
            });

            Assert.Greater(cases, 50000);
            Assert.IsEmpty(failures, string.Join(Environment.NewLine, failures));
        }

        /// <summary>
        /// Tests random versions (including large numbers and all version components) and constraints (with multiple comparators) for 2-5 copies at the same depth. Uses fixed seed so the test is repeatable.
        /// </summary>
        [Test]
        public void TestSameDepthSelectionRandom()
        {
            var random = new Random(4289);
            string RandomVersion()
            {
                var sb = new StringBuilder();
                sb.Append(random.Next(0, 30)).Append('.').Append(random.Next(0, 30));
                if (random.Next(2) == 0)
                {
                    sb.Append('.').Append(random.Next(0, 30));
                    if (random.Next(3) == 0)
                        sb.Append('.').Append(random.Next(0, 30));
                }
                return sb.ToString();
            }

            var failures = new List<string>();
            WithoutConsoleOutput(() =>
            {
                for (int iteration = 0; iteration < 5000; iteration++)
                {
                    var count = random.Next(2, 6);
                    var versions = new string[count];
                    for (int i = 0; i < count; i++)
                    {
                        // Sometimes reuse other version (to test equal versions) or change only one component
                        if (i > 0 && random.Next(4) == 0)
                            versions[i] = versions[random.Next(i)];
                        else
                            versions[i] = RandomVersion();
                    }

                    var constraints = new Comparator[count][];
                    for (int i = 0; i < count; i++)
                    {
                        var comparatorsCount = random.Next(0, 3);
                        constraints[i] = new Comparator[comparatorsCount];
                        for (int j = 0; j < comparatorsCount; j++)
                        {
                            // Use versions of the copies to make constraints match some of them
                            var version = random.Next(2) == 0 ? versions[random.Next(count)] : RandomVersion();
                            constraints[i][j] = new Comparator { Operator = Operators[random.Next(Operators.Length)], Version = version.Split('.').Select(int.Parse).ToArray() };
                        }
                    }

                    var expected = ExpectedSelection(versions, constraints);
                    var actual = ActualSelection(versions, constraints);
                    if (expected != actual && failures.Count < 10)
                        failures.Add($"Iteration {iteration}: {Describe(versions, constraints)}: expected copy {expected}, got {actual}");
                }
            });

            Assert.IsEmpty(failures, string.Join(Environment.NewLine, failures));
        }

        private static IEnumerable<string[]> Combinations(string[] values, int count)
        {
            if (count == 0)
            {
                yield return Array.Empty<string>();
                yield break;
            }
            foreach (var rest in Combinations(values, count - 1))
            {
                foreach (var value in values)
                    yield return rest.Append(value).ToArray();
            }
        }
    }
}
