// Copyright (c) Wojciech Figat. All rights reserved.

using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Flax.Build
{
    public class FlaxVersionConverter : JsonConverter<Version>
    {
        /// <summary>
        /// Writes the JSON representation of the object.
        /// </summary>
        /// <param name="writer">The <see cref="Utf8JsonWriter"/> to write to.</param>
        /// <param name="value">The value.</param>
        /// <param name="options">The calling serializer.</param>
        public override void Write(Utf8JsonWriter writer, Version value, JsonSerializerOptions options)
        {
            writer.WriteStringValue(value.ToString());
        }

        /// <summary>
        /// Reads the JSON representation of the object.
        /// </summary>
        /// <param name="reader">The <see cref="Utf8JsonReader"/> to read from.</param>
        /// <param name="typeToConvert">Type of the object.</param>
        /// <param name="options">The serializer options.</param>
        /// <returns>The object value.</returns>
        public override Version? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Null)
                return null;

            if (reader.TokenType == JsonTokenType.StartObject)
            {
                try
                {
                    reader.Read();
                    var values = new Dictionary<string, int>();
                    while (reader.TokenType == JsonTokenType.PropertyName)
                    {
                        var key = reader.GetString();
                        reader.Read();
                        var val = reader.GetInt32();
                        reader.Read();
                        values.Add(key, val);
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
                    throw new Exception(string.Format("Error parsing version string: {0}", reader.GetString()), ex);
                }
            }

            if (reader.TokenType == JsonTokenType.String)
            {
                try
                {
                    return new Version((string)reader.GetString()!);
                }
                catch (Exception ex)
                {
                    throw new Exception(string.Format("Error parsing version string: {0}", reader.GetString()), ex);
                }
            }
            throw new Exception(string.Format("Unexpected token or value when parsing version. Token: {0}, Value: {1}", reader.TokenType, reader.GetString()));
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

    public class ConfigurationDictionaryConverter : System.Text.Json.Serialization.JsonConverter<Dictionary<string, string>>
    {
        public override Dictionary<string, string>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var dictionary = new Dictionary<string, string>();
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject)
                    return dictionary;
                if (reader.TokenType != JsonTokenType.PropertyName)
                    throw new Exception();

                string key = reader.GetString();
                reader.Read();

                string value;
                if (reader.TokenType == JsonTokenType.True)
                    value = "true";
                else if (reader.TokenType == JsonTokenType.False)
                    value = "false";
                else if (reader.TokenType == JsonTokenType.StartObject)
                {
                    value = "{";
                    int depth = 1;
                    while (depth > 0 && reader.Read())
                    {
                        switch (reader.TokenType)
                        {
                        case JsonTokenType.StartObject:
                            depth++;
                            value += "{";
                            break;
                        case JsonTokenType.EndObject:
                            if (value.Last() == ',')
                                value = value.Substring(0, value.Length - 1);
                            value += "}";
                            if (depth != 1)
                                value += ",";
                            depth--;
                            break;
                        case JsonTokenType.StartArray:
                            value += "[";
                            break;
                        case JsonTokenType.EndArray:
                            value += "],";
                            break;
                        case JsonTokenType.PropertyName:
                            value += $"\"{reader.GetString()}\":";
                            break;
                        case JsonTokenType.String:
                            value += $"\"{reader.GetString()}\",";
                            break;
                        case JsonTokenType.Number:
                            if (reader.TryGetInt32(out var intValue))
                                value += $"\"{intValue.ToString()}\",";
                            else if (reader.TryGetSingle(out var floatValue))
                                value += $"\"{floatValue.ToString()}\",";
                            else
                            {
                                Log.Warning("Failed to parse number value from JSON");
                                value += "\"\"";
                            }
                            break;
                        case JsonTokenType.True:
                            value += "true,";
                            break;
                        case JsonTokenType.False:
                            value += "false,";
                            break;
                        case JsonTokenType.Null:
                            value += "null,";
                            break;
                        default:
                            throw new ArgumentOutOfRangeException();
                        }
                    }
                }
                else if (reader.TokenType == JsonTokenType.String)
                    value = reader.GetString();
                else
                    continue;
                dictionary.Add(key, value);
            }
            throw new Exception();
        }

        public override void Write(Utf8JsonWriter writer, Dictionary<string, string> dictionary, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            foreach ((string key, string value) in dictionary)
            {
                var propertyName = key.ToString();
                writer.WritePropertyName(options.PropertyNamingPolicy?.ConvertName(propertyName) ?? propertyName);
                writer.WriteStringValue(value);
            }
            writer.WriteEndObject();
        }
    }

    [JsonSourceGenerationOptions(IncludeFields = true)]
    [JsonSerializable(typeof(ProjectInfo))]
    internal partial class ProjectInfoSourceGenerationContext : JsonSerializerContext
    {
    }

    /// <summary>
    /// Contains information about Flax project.
    /// </summary>
    public sealed class ProjectInfo
    {
        private static List<ProjectInfo> _projectsCache;
        private string _versionControlCommit, _versionControlBranch;

        internal static JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            Converters =
            {
                new FlaxVersionConverter(),
                new ConfigurationDictionaryConverter(),
            },
            IncludeFields = true,
            AllowTrailingCommas = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            TypeInfoResolver = ProjectInfoSourceGenerationContext.Default,
        };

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
            [JsonIgnore]
            public ProjectInfo Project;

            /// <summary>
            /// The optional version constraint of the referenced project (eg. <c>&gt;=1.2 &lt;2.0</c>). See <see cref="VersionRange"/> for the format.
            /// </summary>
            [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
            public string Version;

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
        [JsonIgnore]
        public string ProjectPath;

        /// <summary>
        /// The project root folder path.
        /// </summary>
        [JsonIgnore]
        public string ProjectFolderPath;

        /// <summary>
        /// The project version. In format: *major.minor.build.revision*.
        /// </summary>
        public Version Version;

        /// <summary>
        /// True if the project file doesn't specify the version (then <see cref="Version"/> is set to the default 1.0).
        /// </summary>
        [JsonIgnore]
        public bool IsVersionMissing;

        /// <summary>
        /// The optional oldest version that this version of the project is compatible with (eg. <c>1.5</c> if version <c>1.5.3</c> contains breaking changes compared to <c>1.4</c>). Versions before it are treated as incompatible, the same as a different major version.
        /// If not specified, versions with the same major version are compatible. Used to report incompatible duplicates and references that may require older versions (see <see cref="AreVersionsCompatible"/>).
        /// </summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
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
        /// The minimum version supported by this project.
        /// </summary>
        public Version MinEngineVersion;

        /// <summary>
        /// The user-friendly nickname of the engine installation to use when opening the project. Can be used to open game project with a custom engine distributed for team members. This value must be the same in engine and game projects to be paired.
        /// </summary>
        public string EngineNickname;

        /// <summary>
        /// The custom build configuration entries loaded from project file.
        /// </summary>
        public Dictionary<string, string> Configuration;

        /// <summary>
        /// Gets the name of the branch from Version Control System (VCS) used by the project. Empty when unused.
        /// </summary>
        public string VersionControlBranch
        {
            get
            {
                if (_versionControlBranch == null)
                    InitVersionControlInfo();
                return _versionControlBranch;
            }
        }

        /// <summary>
        /// Gets the commit hash/changeset identifier from Version Control System (VCS) used by the project. Empty when unused.
        /// </summary>
        public string VersionControlCommit
        {
            get
            {
                if (_versionControlCommit == null)
                    InitVersionControlInfo();
                return _versionControlCommit;
            }
        }

        /// <summary>
        /// Gets the informative version of the project including any Version Control System (VCS) information such as branch name, commit hash or changeset identifier.
        /// </summary>
        public string VersionControlInfo
        {
            get
            {
                if (_versionControlCommit == null)
                    InitVersionControlInfo();
                var version = Version.ToString();
                if (_versionControlBranch.Length != 0)
                    version += "+" + _versionControlBranch;
                if (_versionControlCommit.Length != 0)
                    version += "+" + _versionControlCommit;
                return version;
            }
        }

        /// <summary>
        /// True if project is using C#-only and no native toolsets is required to build and use scripts.
        /// </summary>
        public bool IsCSharpOnlyProject
        {
            get
            {
                if (!_isCSharpOnlyProject.HasValue)
                {
                    var isCSharpOnlyProject = IsTargetCSharpOnly(GameTarget) && IsTargetCSharpOnly(EditorTarget);
                    if (isCSharpOnlyProject)
                    {
                        isCSharpOnlyProject &= References.All(x => x.Project == null || x.Project.Name == "Flax" || x.Project.IsCSharpOnlyProject);
                    }
                    _isCSharpOnlyProject = isCSharpOnlyProject;
                }
                return _isCSharpOnlyProject.Value;
            }
        }

        private bool? _isCSharpOnlyProject;

        private bool IsTargetCSharpOnly(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return true;
            var rules = Builder.GenerateRulesAssembly();
            var target = rules.GetTarget(name);
            return target == null || target.Modules.TrueForAll(moduleName =>
            {
                var module = rules.GetModule(moduleName);
                return module != null && !module.BuildNativeCode;
            });
        }

        private void InitVersionControlInfo()
        {
            _versionControlBranch = string.Empty;
            _versionControlCommit = string.Empty;

            // Git
            if (Directory.Exists(Path.Combine(ProjectFolderPath, ".git")))
            {
                try
                {
                    _versionControlBranch = Utilities.ReadProcessOutput("git", "rev-parse --abbrev-ref HEAD", ProjectFolderPath);
                    _versionControlCommit = Utilities.ReadProcessOutput("git", "rev-parse HEAD", ProjectFolderPath);
                }
                catch (Exception)
                {
                    // Ignored
                }

                // Empty repo (no commits yet)
                if (_versionControlBranch == "HEAD" || _versionControlCommit == "HEAD")
                    _versionControlBranch = _versionControlCommit = string.Empty;
            }
        }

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
        /// The information about a project found at more than one location while resolving the project references.
        /// </summary>
        public sealed class DuplicateProject
        {
            /// <summary>
            /// The project instance used by the build.
            /// </summary>
            public ProjectInfo Used;

            /// <summary>
            /// The project instance with the same name that is ignored (located at a different path).
            /// </summary>
            public ProjectInfo Ignored;

            /// <summary>
            /// The project that referenced the ignored instance.
            /// </summary>
            public ProjectInfo ReferencedBy;
        }

        /// <summary>
        /// The information about a project reference with a version constraint (see <see cref="Reference.Version"/>) that is not satisfied by the resolved project.
        /// </summary>
        public sealed class UnmetVersionConstraint
        {
            /// <summary>
            /// The project that contains the reference.
            /// </summary>
            public ProjectInfo ReferencedBy;

            /// <summary>
            /// The reference with the version constraint.
            /// </summary>
            public Reference Reference;

            /// <summary>
            /// The project instance used by the build.
            /// </summary>
            public ProjectInfo Used;

            /// <summary>
            /// The chain of project names from the root project to the referenced project (eg. <c>Game -> PluginA -> Shared</c>).
            /// </summary>
            public string Chain;

            /// <summary>
            /// True if the used version satisfies the constraint but it's not compatible with the minimum version allowed by the constraint (see <see cref="ProjectInfo.CompatibleSince"/>).
            /// </summary>
            public bool Incompatible;
        }

        /// <summary>
        /// The result of the project references resolution.
        /// </summary>
        public sealed class ReferencesResolution
        {
            /// <summary>
            /// The projects found at more than one location.
            /// </summary>
            public readonly List<DuplicateProject> Duplicates = new List<DuplicateProject>();

            /// <summary>
            /// The references with version constraints not satisfied by the resolved projects.
            /// </summary>
            public readonly List<UnmetVersionConstraint> UnmetConstraints = new List<UnmetVersionConstraint>();
        }

        /// <summary>
        /// Resolves the references graph of the root project so that each project name maps to a single project instance and validates references version constraints.
        /// When the same project (eg. plugin) is found at multiple locations, the one nearest to the root project wins (fewest reference hops) and all references are redirected to it.
        /// Among instances at the same distance, the highest version that satisfies the references version constraints is picked (then declaration order).
        /// Uses <see cref="global::Flax.Build.Configuration.StrictPluginVersions"/> or the root project configuration entry <c>StrictPluginVersions</c> to decide whether version issues are errors.
        /// </summary>
        /// <param name="root">The root project.</param>
        /// <returns>The resolution result.</returns>
        public static ReferencesResolution ResolveReferences(ProjectInfo root)
        {
            var strictVersions = global::Flax.Build.Configuration.StrictPluginVersions;
            if (!strictVersions && root?.Configuration != null && root.Configuration.TryGetValue("StrictPluginVersions", out var strictValue))
                bool.TryParse(strictValue, out strictVersions);
            return ResolveReferences(root, strictVersions);
        }

        /// <summary>
        /// Resolves the references graph of the root project so that each project name maps to a single project instance and validates references version constraints.
        /// When the same project (eg. plugin) is found at multiple locations, the one nearest to the root project wins (fewest reference hops) and all references are redirected to it.
        /// Among instances at the same distance, the highest version that satisfies the references version constraints is picked (then declaration order).
        /// </summary>
        /// <param name="root">The root project.</param>
        /// <param name="strictVersions">If true, duplicates with different major versions and unmet version constraints fail the resolution with an exception, otherwise they are reported as warnings.</param>
        /// <returns>The resolution result.</returns>
        public static ReferencesResolution ResolveReferences(ProjectInfo root, bool strictVersions)
        {
            var result = new ReferencesResolution();
            if (root == null)
                return result;

            // Level-by-level breadth-first traversal so the project closest to the root is picked first
            var resolved = new Dictionary<string, ProjectInfo>(StringComparer.Ordinal) { { root.Name, root } };
            var parents = new Dictionary<ProjectInfo, ProjectInfo>(ReferenceEqualityComparer.Instance);
            var order = new List<ProjectInfo> { root };
            var level = new List<ProjectInfo> { root };
            while (level.Count != 0)
            {
                // Collect references to projects not resolved yet (grouped by name, in declaration order)
                var candidates = new Dictionary<string, List<(ProjectInfo Project, Reference Reference)>>(StringComparer.Ordinal);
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
                            if (!ReferenceEquals(used, referenced))
                            {
                                // Redirect reference to the already resolved instance
                                result.Duplicates.Add(new DuplicateProject { Used = used, Ignored = referenced, ReferencedBy = project });
                                reference.Project = used;
                            }
                            continue;
                        }
                        if (!candidates.TryGetValue(referenced.Name, out var list))
                        {
                            list = new List<(ProjectInfo, Reference)>();
                            candidates.Add(referenced.Name, list);
                            candidatesOrder.Add(referenced.Name);
                        }
                        list.Add((project, reference));
                    }
                }

                // Pick a single instance of each project found at this level
                var nextLevel = new List<ProjectInfo>();
                foreach (var name in candidatesOrder)
                {
                    var references = candidates[name];
                    var used = SelectProject(references.Select(x => x.Reference).ToList());
                    resolved.Add(name, used);
                    order.Add(used);
                    nextLevel.Add(used);
                    foreach (var (project, reference) in references)
                    {
                        if (ReferenceEquals(reference.Project, used))
                        {
                            parents.TryAdd(used, project);
                            continue;
                        }

                        // Redirect reference to the selected instance
                        result.Duplicates.Add(new DuplicateProject { Used = used, Ignored = reference.Project, ReferencedBy = project });
                        reference.Project = used;
                    }
                }
                level = nextLevel;
            }

            // Validate version constraints against the projects that will be used
            foreach (var project in order)
            {
                if (project.CompatibleSince != null && GetCompatibleSince(project) == null)
                    Log.Warning($"Invalid CompatibleSince version {project.CompatibleSince} of project {project.Name} ({project.ProjectPath}). It cannot be higher than the project version {project.Version}.");
                foreach (var reference in project.References)
                {
                    if (reference.Project == null || string.IsNullOrWhiteSpace(reference.Version))
                        continue;
                    if (!VersionRange.TryParse(reference.Version, out var range))
                    {
                        Log.Warning($"Invalid version constraint '{reference.Version}' of reference {reference.Name} in project {project.Name}. Expected format: '>=1.2 <2.0'.");
                    }
                    else
                    {
                        // Constraint is not met if used version is out of range or it's not compatible with the minimum version allowed by the constraint (reference may rely on older version)
                        var compatibleSince = GetCompatibleSince(reference.Project);
                        var minimum = range.Minimum;
                        var incompatible = range.Contains(reference.Project.Version) && compatibleSince != null && minimum != null && VersionRange.Compare(minimum, compatibleSince) < 0;
                        if (incompatible || !range.Contains(reference.Project.Version))
                        {
                            var chain = new List<string> { reference.Project.Name };
                            for (var p = project; p != null; parents.TryGetValue(p, out p))
                                chain.Add(p.Name);
                            chain.Reverse();
                            result.UnmetConstraints.Add(new UnmetVersionConstraint { ReferencedBy = project, Reference = reference, Used = reference.Project, Chain = string.Join(" -> ", chain), Incompatible = incompatible });
                        }
                    }
                }
            }

            // Report issues
            var errors = new List<string>();
            var reported = new HashSet<ProjectInfo>(ReferenceEqualityComparer.Instance);
            foreach (var duplicate in result.Duplicates)
            {
                if (!reported.Add(duplicate.Ignored))
                    continue;
                var used = duplicate.Used;
                var ignored = duplicate.Ignored;
                var usedVersion = used.Version?.ToString() ?? "unknown";
                var ignoredVersion = ignored.Version?.ToString() ?? "unknown";
                var message = $"Project {used.Name} is referenced from multiple locations. Using {used.ProjectPath} (version {usedVersion}), ignoring {ignored.ProjectPath} (version {ignoredVersion}) referenced by project {duplicate.ReferencedBy.Name}.";
                if (Equals(used.Version, ignored.Version))
                    Log.Verbose(message);
                else if (!AreVersionsCompatible(used, ignored))
                {
                    var newer = VersionRange.Compare(used.Version, ignored.Version) >= 0 ? used : ignored;
                    var compatibleSince = GetCompatibleSince(newer);
                    if (compatibleSince != null)
                        errors.Add(message + $" Version {newer.Version} is not compatible with versions before {compatibleSince} (CompatibleSince in {Path.GetFileName(newer.ProjectPath)}) which may cause compilation or runtime errors.");
                    else
                        errors.Add(message + " Major versions differ which may cause compilation or runtime errors.");
                }
                else
                    Log.Warning(message);
            }
            foreach (var constraint in result.UnmetConstraints)
            {
                var usedVersion = constraint.Used.Version?.ToString() ?? "unknown";
                if (constraint.Incompatible)
                    errors.Add($"Project {constraint.ReferencedBy.Name} requires {constraint.Used.Name} version '{constraint.Reference.Version}' (references chain: {constraint.Chain}), but version {usedVersion} from {constraint.Used.ProjectPath} is used which is not compatible with versions before {GetCompatibleSince(constraint.Used)} (CompatibleSince in {Path.GetFileName(constraint.Used.ProjectPath)}). Update the version constraint once {constraint.ReferencedBy.Name} supports it.");
                else
                    errors.Add($"Project {constraint.ReferencedBy.Name} requires {constraint.Used.Name} version '{constraint.Reference.Version}' (references chain: {constraint.Chain}), but version {usedVersion} from {constraint.Used.ProjectPath} is used.");
            }
            foreach (var error in errors)
            {
                if (strictVersions)
                    Log.Error(error);
                else
                    Log.Warning(error);
            }
            if (strictVersions && errors.Count != 0)
                throw new BuildException(errors[0]);

            return result;
        }

        /// <summary>
        /// Gets the valid <see cref="CompatibleSince"/> version of the project (null if not specified or higher than the project version).
        /// </summary>
        /// <param name="project">The project.</param>
        /// <returns>The oldest compatible version or null.</returns>
        public static Version GetCompatibleSince(ProjectInfo project)
        {
            var compatibleSince = project?.CompatibleSince;
            if (compatibleSince == null || project.Version == null || VersionRange.Compare(compatibleSince, project.Version) > 0)
                return null;
            return compatibleSince;
        }

        /// <summary>
        /// Checks if two versions of the same project are compatible. The older version must not be lower than <see cref="CompatibleSince"/> of the newer version, or if it's not specified, both versions must have the same major version.
        /// </summary>
        /// <param name="a">The first project instance.</param>
        /// <param name="b">The second project instance.</param>
        /// <returns>True if versions are compatible (or unknown), otherwise false.</returns>
        public static bool AreVersionsCompatible(ProjectInfo a, ProjectInfo b)
        {
            if (a?.Version == null || b?.Version == null)
                return true;
            var newer = VersionRange.Compare(a.Version, b.Version) >= 0 ? a : b;
            var older = ReferenceEquals(newer, a) ? b : a;
            var boundary = GetCompatibleSince(newer) ?? new Version(newer.Version.Major, 0);
            return VersionRange.Compare(older.Version, boundary) >= 0;
        }

        /// <summary>
        /// Selects the instance of a project referenced from multiple locations at the same distance from the root project.
        /// Picks the highest version that satisfies all the version constraints of the references, or the highest version if none satisfies them. Ties are resolved by the declaration order.
        /// </summary>
        /// <param name="references">The references to the project (in declaration order).</param>
        /// <returns>The selected project instance.</returns>
        private static ProjectInfo SelectProject(List<Reference> references)
        {
            var ranges = new List<VersionRange>();
            foreach (var reference in references)
            {
                if (!string.IsNullOrWhiteSpace(reference.Version) && VersionRange.TryParse(reference.Version, out var range))
                    ranges.Add(range);
            }
            ProjectInfo best = null;
            var bestSatisfies = false;
            foreach (var reference in references)
            {
                var project = reference.Project;
                if (ReferenceEquals(project, best))
                    continue;
                var satisfies = ranges.TrueForAll(x => x.Contains(project.Version));
                if (best == null || (satisfies && !bestSatisfies) || (satisfies == bestSatisfies && VersionRange.Compare(project.Version, best.Version) > 0))
                {
                    best = project;
                    bestSatisfies = satisfies;
                }
            }
            return best;
        }

        /// <summary>
        /// Saves the project file.
        /// </summary>
        public void Save()
        {
            var contents = JsonSerializer.Serialize<ProjectInfo>(this, JsonOptions);
            File.WriteAllText(ProjectPath, contents);
        }

        /// <summary>
        /// Loads the project from the specified file.
        /// </summary>
        /// <param name="path">The path.</param>
        /// <returns>The loaded project.</returns>
        public static ProjectInfo Load(string path)
        {
            // Try to reuse loaded file
            path = Utilities.RemovePathRelativeParts(path);
            if (_projectsCache == null)
                _projectsCache = new List<ProjectInfo>();
            for (int i = 0; i < _projectsCache.Count; i++)
            {
                if (_projectsCache[i].ProjectPath == path)
                    return _projectsCache[i];
            }

            try
            {
                // Load
                Log.Verbose("Loading project file from \"" + path + "\"...");
                var contents = File.ReadAllText(path);
                var project = JsonSerializer.Deserialize<ProjectInfo>(contents.AsSpan(), JsonOptions);
                project.ProjectPath = path;
                project.ProjectFolderPath = Path.GetDirectoryName(path);

                // Process project data
                if (string.IsNullOrEmpty(project.Name))
                    throw new Exception("Missing project name.");
                if (project.Version == null)
                {
                    project.Version = new Version(1, 0);
                    project.IsVersionMissing = true;
                }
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
                        referencePath = Path.Combine(Globals.EngineRoot, reference.Name.Substring(14));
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
                    referencePath = Utilities.RemovePathRelativeParts(referencePath);

                    // Load referenced project
                    reference.Project = Load(referencePath);
                }

                // Project loaded
                Log.Verbose($"Loaded project {project.Name}, version {project.Version}");
                _projectsCache.Add(project);
                return project;
            }
            catch
            {
                // Failed to load project
                Log.Error("Failed to load project \"" + path + "\".");
                throw;
            }
        }

        /// <inheritdoc />
        public override string ToString()
        {
            return $"{Name} ({ProjectPath})";
        }

        /// <inheritdoc />
        public override bool Equals(object obj)
        {
            var info = obj as ProjectInfo;
            return info != null &&
                   Name == info.Name &&
                   ProjectPath == info.ProjectPath &&
                   ProjectFolderPath == info.ProjectFolderPath &&
                   EqualityComparer<Version>.Default.Equals(Version, info.Version) &&
                   Company == info.Company &&
                   Copyright == info.Copyright &&
                   EqualityComparer<Reference[]>.Default.Equals(References, info.References);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            var hashCode = -833167044;
            hashCode = hashCode * -1521134295 + EqualityComparer<string>.Default.GetHashCode(Name);
            hashCode = hashCode * -1521134295 + EqualityComparer<string>.Default.GetHashCode(ProjectPath);
            hashCode = hashCode * -1521134295 + EqualityComparer<string>.Default.GetHashCode(ProjectFolderPath);
            hashCode = hashCode * -1521134295 + EqualityComparer<Version>.Default.GetHashCode(Version);
            hashCode = hashCode * -1521134295 + EqualityComparer<string>.Default.GetHashCode(Company);
            hashCode = hashCode * -1521134295 + EqualityComparer<string>.Default.GetHashCode(Copyright);
            hashCode = hashCode * -1521134295 + EqualityComparer<Reference[]>.Default.GetHashCode(References);
            return hashCode;
        }
    }
}
