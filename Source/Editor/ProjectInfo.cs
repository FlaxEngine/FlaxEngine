// Copyright (c) Wojciech Figat. All rights reserved.

using System;
using System.IO;
using System.Collections.Generic;
using FlaxEngine;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FlaxEditor
{
    /// <summary>
    /// 
    /// </summary>
    public class FlaxVersionConverter : JsonConverter
    {
        // Original implementation is based on Newtonsoft.Json VersionConverter
        /// <summary>
        /// Writes the JSON representation of the object.
        /// </summary>
        /// <param name="writer">The <see cref="JsonWriter"/> to write to.</param>
        /// <param name="value">The value.</param>
        /// <param name="serializer">The calling serializer.</param>
        public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer)
        {
            if (value == null)
                writer.WriteNull();
            else if (value is Version)
                writer.WriteValue(value.ToString());
            else
                throw new JsonSerializationException("Expected Version object value");
        }

        /// <summary>
        /// Reads the JSON representation of the object.
        /// </summary>
        /// <param name="reader">The <see cref="JsonReader"/> to read from.</param>
        /// <param name="objectType">Type of the object.</param>
        /// <param name="existingValue">The existing property value of the JSON that is being converted.</param>
        /// <param name="serializer">The calling serializer.</param>
        /// <returns>The object value.</returns>
        public override object ReadJson(JsonReader reader, Type objectType, object existingValue, JsonSerializer serializer)
        {
            if (reader.TokenType == JsonToken.Null)
                return null;

            if (reader.TokenType == JsonToken.StartObject)
            {
                try
                {
                    reader.Read();
                    var values = new Dictionary<string, int>();
                    while (reader.TokenType == JsonToken.PropertyName)
                    {
                        var key = reader.Value as string;
                        reader.Read();
                        var val = (long)reader.Value;
                        reader.Read();
                        values.Add(key, (int)val);
                    }

                    values.TryGetValue("Major", out var major);
                    values.TryGetValue("Minor", out var minor);
                    if (!values.TryGetValue("Build", out var build))
                        build = -1;
                    if (!values.TryGetValue("Revision", out var revision))
                        revision = -1;

                    if (build <= 0)
                        return new Version(major, minor);
                    if (revision <= 0)
                        return new Version(major, minor, build);
                    return new Version(major, minor, build, revision);
                }
                catch (Exception ex)
                {
                    throw new Exception(String.Format("Error parsing version string: {0}", reader.Value), ex);
                }
            }
            if (reader.TokenType == JsonToken.String)
            {
                try
                {
                    return new Version((string)reader.Value!);
                }
                catch (Exception ex)
                {
                    throw new Exception(String.Format("Error parsing version string: {0}", reader.Value), ex);
                }
            }
            throw new Exception(String.Format("Unexpected token or value when parsing version. Token: {0}, Value: {1}", reader.TokenType, reader.Value));
        }

        /// <summary>
        /// Determines whether this instance can convert the specified object type.
        /// </summary>
        /// <param name="objectType">Type of the object.</param>
        /// <returns><c>true</c> if this instance can convert the specified object type; otherwise, <c>false</c>.</returns>
        public override bool CanConvert(Type objectType)
        {
            return objectType == typeof(Version);
        }
    }

    /// <summary>
    /// Contains information about Flax project.
    /// </summary>
    public sealed class ProjectInfo
    {
        private static List<ProjectInfo> _projectsCache;

        /// <summary>
        /// The other project properties not used by the editor (eg. build tool Configuration), preserved when saving the project file.
        /// </summary>
#pragma warning disable CS0169 // Used via reflection by the serializer
        [JsonExtensionData]
        private IDictionary<string, JToken> _extraData;
#pragma warning restore CS0169

        /// <summary>
        /// The project reference.
        /// </summary>
        public class Reference
        {
            /// <summary>
            /// The referenced project name.
            /// </summary>
            public string Name;

            /// <summary>
            /// The referenced project.
            /// </summary>
            [NonSerialized]
            public ProjectInfo Project;

            /// <summary>
            /// The optional version constraint of the referenced project (eg. <c>&gt;=1.2 &lt;2.0</c>). Validated by the build tool.
            /// </summary>
            [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
            public string Version;

            /// <summary>
            /// The other reference properties not used by the editor (preserved when saving the project file).
            /// </summary>
#pragma warning disable CS0169 // Used via reflection by the serializer
            [JsonExtensionData]
            private IDictionary<string, JToken> _extraData;
#pragma warning restore CS0169

            /// <inheritdoc />
            public override string ToString()
            {
                return Name;
            }
        }

        /// <summary>
        /// The project name.
        /// </summary>
        public string Name;

        /// <summary>
        /// The project file path.
        /// </summary>
        [NonSerialized]
        public string ProjectPath;

        /// <summary>
        /// The project root folder path.
        /// </summary>
        [NonSerialized]
        public string ProjectFolderPath;

        /// <summary>
        /// The project version. In format: *major.minor.build.revision*.
        /// </summary>
        public Version Version;

        /// <summary>
        /// The optional oldest version that this version of the project is compatible with (eg. 1.5 if version 1.5.3 contains breaking changes compared to 1.4). Versions before it are treated as incompatible, the same as a different major version. Validated by the build tool.
        /// </summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public Version CompatibleSince;

        /// <summary>
        /// The project publisher company.
        /// </summary>
        public string Company = string.Empty;

        /// <summary>
        /// The project copyright note.
        /// </summary>
        public string Copyright = string.Empty;

        /// <summary>
        /// The name of the build target to use for the game building (final, cooked game code).
        /// </summary>
        public string GameTarget;

        /// <summary>
        /// The name of the build target to use for the game in editor building (editor game code).
        /// </summary>
        public string EditorTarget;

        /// <summary>
        /// The list of project references.
        /// </summary>
        public Reference[] References = new Reference[0];

        /// <summary>
        /// The default scene asset identifier to open on project startup.
        /// </summary>
        public string DefaultScene;

        /// <summary>
        /// The default scene spawn point (position and view direction).
        /// </summary>
        public Ray DefaultSceneSpawn;

        /// <summary>
        /// The minimum version supported by this project.
        /// </summary>
        public Version MinEngineVersion;

        /// <summary>
        /// The user-friendly nickname of the engine installation to use when opening the project. Can be used to open game project with a custom engine distributed for team members. This value must be the same in engine and game projects to be paired.
        /// </summary>
        public string EngineNickname;

        /// <summary>
        /// Gets all projects including this project, it's references and their references (any deep level of references).
        /// </summary>
        /// <returns>The collection of projects.</returns>
        public HashSet<ProjectInfo> GetAllProjects()
        {
            var result = new HashSet<ProjectInfo>();
            GetAllProjects(result);
            return result;
        }

        private void GetAllProjects(HashSet<ProjectInfo> result)
        {
            result.Add(this);
            foreach (var reference in References)
                reference.Project.GetAllProjects(result);
        }

        /// <summary>
        /// Saves the project file.
        /// </summary>
        public void Save()
        {
            var contents = FlaxEngine.Json.JsonSerializer.Serialize(this);
            File.WriteAllText(ProjectPath, contents);
        }

        /// <summary>
        /// Gets the default version constraint for the reference to the project with the given version: the minimum version (eg. <c>1.4</c>). Matches the build tool -pinPluginVersions option default.
        /// </summary>
        /// <param name="version">The project version.</param>
        /// <returns>The version constraint.</returns>
        internal static string GetDefaultVersionConstraint(Version version)
        {
            return $"{version.Major}.{version.Minor}";
        }

        /// <summary>
        /// Resolves the references graph of the root project so that each project name maps to a single project instance.
        /// When the same project (eg. plugin) is found at multiple locations, the one nearest to the root project wins (fewest reference hops) and all references are redirected to it.
        /// Among instances at the same distance, the highest version that satisfies the references version constraints is picked (then declaration order).
        /// Matches the build tool behavior so the editor uses the same projects as the compiled scripts. Duplicates are reported by the native editor which resolves its own projects graph in the same way.
        /// </summary>
        /// <param name="root">The root project.</param>
        public static void ResolveReferences(ProjectInfo root)
        {
            if (root == null)
                return;

            // Level-by-level breadth-first traversal so the project closest to the root is picked first
            var resolved = new Dictionary<string, ProjectInfo>(StringComparer.Ordinal) { { root.Name, root } };
            var level = new List<ProjectInfo> { root };
            while (level.Count != 0)
            {
                // Collect references to projects not resolved yet (grouped by name, in declaration order)
                var candidates = new Dictionary<string, List<Reference>>(StringComparer.Ordinal);
                var candidatesOrder = new List<string>();
                foreach (var project in level)
                {
                    foreach (var reference in project.References)
                    {
                        var referenced = reference.Project;
                        if (referenced == null)
                            continue;
                        if (resolved.TryGetValue(referenced.Name, out var used))
                        {
                            // Redirect reference to the already resolved instance
                            reference.Project = used;
                            continue;
                        }
                        if (!candidates.TryGetValue(referenced.Name, out var list))
                        {
                            list = new List<Reference>();
                            candidates.Add(referenced.Name, list);
                            candidatesOrder.Add(referenced.Name);
                        }
                        list.Add(reference);
                    }
                }

                // Pick a single instance of each project found at this level
                var nextLevel = new List<ProjectInfo>();
                foreach (var name in candidatesOrder)
                {
                    var references = candidates[name];
                    var used = SelectProject(references);
                    resolved.Add(name, used);
                    nextLevel.Add(used);
                    foreach (var reference in references)
                        reference.Project = used;
                }
                level = nextLevel;
            }
        }

        private static ProjectInfo SelectProject(List<Reference> references)
        {
            // Pick the highest version that satisfies all the version constraints (or the highest version if none satisfies them), then the first declared
            var ranges = new List<List<(int, Version)>>();
            foreach (var reference in references)
            {
                if (VersionRange.TryParse(reference.Version, out var range))
                    ranges.Add(range);
            }
            ProjectInfo best = null;
            var bestSatisfies = false;
            foreach (var reference in references)
            {
                var project = reference.Project;
                if (ReferenceEquals(project, best))
                    continue;
                var satisfies = ranges.TrueForAll(x => VersionRange.Contains(x, project.Version));
                if (best == null || (satisfies && !bestSatisfies) || (satisfies == bestSatisfies && VersionRange.Compare(project.Version, best.Version) > 0))
                {
                    best = project;
                    bestSatisfies = satisfies;
                }
            }
            return best;
        }

        /// <summary>
        /// Version range constraint utilities (the same format as used by the build tool, eg. <c>&gt;=1.2 &lt;2.0</c>).
        /// </summary>
        private static class VersionRange
        {
            // Operators: 0 '=', 1 '>', 2 '>=', 3 '<', 4 '<='
            private static readonly System.Text.RegularExpressions.Regex ComparatorRegex = new System.Text.RegularExpressions.Regex(@"\G[\s,]*(>=|<=|>|<|=)?\s*(\d+(?:\.\d+){0,3})[\s,]*");

            public static bool TryParse(string text, out List<(int, Version)> range)
            {
                range = null;
                if (string.IsNullOrWhiteSpace(text))
                    return false;
                var result = new List<(int, Version)>();
                var position = 0;
                while (position < text.Length)
                {
                    var match = ComparatorRegex.Match(text, position);
                    if (!match.Success || match.Length == 0)
                        return false;
                    position += match.Length;
                    int op;
                    switch (match.Groups[1].Value)
                    {
                    case "=": op = 0; break;
                    case ">": op = 1; break;
                    case "<": op = 3; break;
                    case "<=": op = 4; break;
                    default: op = 2; break;
                    }
                    var versionText = match.Groups[2].Value;
                    if (!versionText.Contains('.'))
                        versionText += ".0";
                    if (!Version.TryParse(versionText, out var version))
                        return false;
                    result.Add((op, Normalize(version)));
                }
                if (result.Count == 0)
                    return false;
                range = result;
                return true;
            }

            public static bool Contains(List<(int, Version)> range, Version version)
            {
                if (version == null)
                    return false;
                version = Normalize(version);
                foreach (var (op, value) in range)
                {
                    var compare = version.CompareTo(value);
                    var ok = op switch
                    {
                        0 => compare == 0,
                        1 => compare > 0,
                        2 => compare >= 0,
                        3 => compare < 0,
                        _ => compare <= 0,
                    };
                    if (!ok)
                        return false;
                }
                return true;
            }

            public static int Compare(Version a, Version b)
            {
                if (a == null || b == null)
                    return (a == null ? 0 : 1) - (b == null ? 0 : 1);
                return Normalize(a).CompareTo(Normalize(b));
            }

            private static Version Normalize(Version version)
            {
                return new Version(version.Major, version.Minor, Math.Max(version.Build, 0), Math.Max(version.Revision, 0));
            }
        }

        /// <summary>
        /// Loads the project from the specified file.
        /// </summary>
        /// <param name="path">The path.</param>
        /// <returns>The loaded project.</returns>
        public static ProjectInfo Load(string path)
        {
            // Try to reuse loaded file
            path = StringUtils.RemovePathRelativeParts(path);
            if (_projectsCache == null)
                _projectsCache = new List<ProjectInfo>();
            for (int i = 0; i < _projectsCache.Count; i++)
            {
                if (_projectsCache[i].ProjectPath == path)
                    return _projectsCache[i];
            }

            Profiler.BeginEvent(path);
            try
            {
                // Load
                var contents = File.ReadAllText(path);
                var project = JsonConvert.DeserializeObject<ProjectInfo>(contents, new JsonSerializerSettings() { Converters = new[] { new FlaxVersionConverter() } });
                project.ProjectPath = path;
                project.ProjectFolderPath = StringUtils.NormalizePath(Path.GetDirectoryName(path));

                // Process project data
                if (string.IsNullOrEmpty(project.Name))
                    throw new Exception("Missing project name.");
                if (project.Version == null)
                    project.Version = new Version(1, 0);
                if (project.Version.Revision == 0)
                    project.Version = new Version(project.Version.Major, project.Version.Minor, project.Version.Build);
                if (project.Version.Build == 0 && project.Version.Revision == -1)
                    project.Version = new Version(project.Version.Major, project.Version.Minor);
                foreach (var reference in project.References)
                {
                    string referencePath;
                    if (reference.Name.StartsWith("$(EnginePath)"))
                    {
                        // Relative to engine root
                        referencePath = Path.Combine(Globals.StartupFolder, reference.Name.Substring(14));
                    }
                    else if (reference.Name.StartsWith("$(ProjectPath)"))
                    {
                        // Relative to project root
                        referencePath = Path.Combine(project.ProjectFolderPath, reference.Name.Substring(15));
                    }
                    else if (Path.IsPathRooted(reference.Name))
                    {
                        // Relative to workspace
                        referencePath = Path.Combine(Environment.CurrentDirectory, reference.Name);
                    }
                    else
                    {
                        // Absolute
                        referencePath = reference.Name;
                    }

                    // Load referenced project
                    reference.Project = Load(referencePath);
                }

                // Project loaded
                Editor.Log($"Loaded project {project.Name}, version {project.Version}");
                _projectsCache.Add(project);
                return project;
            }
            catch
            {
                // Failed to load project
                Editor.LogError("Failed to load project \"" + path + "\".");
                throw;
            }
            finally
            {
                Profiler.EndEvent();
            }
        }

        /// <inheritdoc />
        public override string ToString()
        {
            return $"{Name} ({ProjectPath})";
        }
    }
}
