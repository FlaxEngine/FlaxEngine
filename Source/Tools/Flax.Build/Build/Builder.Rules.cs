// Copyright (c) Wojciech Figat. All rights reserved.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Flax.Build.NativeCpp;

namespace Flax.Build
{
    partial class Builder
    {
        private static RulesAssembly _rules;
        private static Type[] _buildTypes;

        /// <summary>
        /// The build configuration files postfix.
        /// </summary>
        public static string BuildFilesPostfix = ".Build.cs";

        /// <summary>
        /// The cached list of types from Flax.Build assembly. Reused by other build tool utilities to improve performance.
        /// </summary>
        internal static Type[] BuildTypes
        {
            get
            {
                if (_buildTypes == null)
                {
                    using (new ProfileEventScope("CacheBuildTypes"))
                    {
                        _buildTypes = typeof(Program).Assembly.GetTypes();
                    }
                }
                return _buildTypes;
            }
        }

        /// <summary>
        /// The rules assembly data.
        /// </summary>
        public class RulesAssembly
        {
            private readonly Dictionary<string, Module> _modulesLookup;

            /// <summary>
            /// The rules assembly.
            /// </summary>
            public readonly Assembly Assembly;

            /// <summary>
            /// The targets objects.
            /// </summary>
            public readonly Target[] Targets;

            /// <summary>
            /// The modules objects.
            /// </summary>
            public readonly Module[] Modules;

            /// <summary>
            /// The plugin objects.
            /// </summary>
            public readonly Plugin[] Plugins;

            internal RulesAssembly(Assembly assembly, Target[] targets, Module[] modules, Plugin[] plugins)
            {
                Assembly = assembly;
                Targets = targets;
                Modules = modules;
                Plugins = plugins;
                _modulesLookup = new Dictionary<string, Module>(modules.Length);
                for (int i = 0; i < modules.Length; i++)
                {
                    var module = modules[i];
                    _modulesLookup.Add(module.Name, module);
                }
            }

            /// <summary>
            /// Gets the target of the given name.
            /// </summary>
            /// <param name="name">The name.</param>
            /// <returns>The target or null if not found.</returns>
            public Target GetTarget(string name)
            {
                return Targets.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
            }

            /// <summary>
            /// Gets the module of the given name.
            /// </summary>
            /// <param name="name">The name.</param>
            /// <returns>The module or null if not found.</returns>
            public Module GetModule(string name)
            {
                if (!_modulesLookup.TryGetValue(name, out var module))
                    module = Modules.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
                return module;
            }
        }

        /// <summary>
        /// Gets the build options for the given target and the configuration.
        /// </summary>
        /// <param name="target">The target.</param>
        /// <param name="platform">The platform.</param>
        /// <param name="toolchain">The toolchain.</param>
        /// <param name="architecture">The build architecture.</param>
        /// <param name="configuration">The build configuration.</param>
        /// <param name="workingDirectory">The build workspace root folder path.</param>
        /// <param name="hotReloadPostfix">The output binaries postfix added for hot-reload builds in Editor to prevent file names collisions.</param>
        /// <returns>The build options.</returns>
        public static BuildOptions GetBuildOptions(Target target, Platform platform, Toolchain toolchain, TargetArchitecture architecture, TargetConfiguration configuration, string workingDirectory, string hotReloadPostfix = "")
        {
            var platformName = platform.Target.ToString();
            var architectureName = architecture.ToString();
            var configurationName = configuration.ToString();
            var options = new BuildOptions
            {
                Target = target,
                Platform = platform,
                Toolchain = toolchain,
                Architecture = architecture,
                Configuration = configuration,
                CompileEnv = new CompileEnvironment(),
                LinkEnv = new LinkEnvironment(),
                IntermediateFolder = Path.Combine(workingDirectory, Configuration.IntermediateFolder, target.Name, platformName, architectureName, configurationName),
                OutputFolder = Path.Combine(workingDirectory, Configuration.BinariesFolder, target.Name, platformName, architectureName, configurationName),
                WorkingDirectory = workingDirectory,
                HotReloadPostfix = hotReloadPostfix,
            };
            toolchain?.SetupEnvironment(options);
            target.SetupTargetEnvironment(options);
            return options;
        }

        /// <summary>
        /// Generates the rules assembly (from Module and Target files in the workspace directory).
        /// </summary>
        /// <returns>The compiled rules assembly.</returns>
        public static RulesAssembly GenerateRulesAssembly()
        {
            if (_rules != null)
                return _rules;

            using (new ProfileEventScope("InitInBuildPlugins"))
            {
                foreach (var type in BuildTypes.Where(x => x.IsClass && !x.IsAbstract && x.IsSubclassOf(typeof(Plugin))))
                {
                    var plugin = (Plugin)Activator.CreateInstance(type);
                    plugin.Init();
                }
            }

            using (new ProfileEventScope("GenerateRulesAssembly"))
            {
                // Find source files
                var files = new List<string>();
                var fileProjects = new Dictionary<string, ProjectInfo>(StringComparer.OrdinalIgnoreCase);
                using (new ProfileEventScope("FindRules"))
                {
                    // Use rules from any of the included projects workspace
                    if (Globals.Project != null)
                    {
                        var projects = Globals.Project.GetAllProjects();
                        foreach (var project in projects)
                        {
                            var sourceFolder = Path.Combine(project.ProjectFolderPath, "Source");
                            if (Directory.Exists(sourceFolder))
                            {
                                var start = files.Count;
                                FindRules(sourceFolder, files);
                                for (int i = start; i < files.Count; i++)
                                    fileProjects[files[i]] = project;
                            }
                        }
                    }
                }

                // Log info
                if (Configuration.Verbose)
                {
                    Log.Verbose("Build files:");
                    using (new LogIndentScope())
                    {
                        foreach (var e in files)
                            Log.Verbose(e);
                    }
                }

                // Detect modules and targets with the same name in different projects (eg. renamed fork of the plugin) to report it instead of compilation errors
                using (new ProfileEventScope("CheckDuplicatedRules"))
                {
                    var duplicates = FindDuplicatedRules(fileProjects, File.ReadAllText);
                    if (duplicates.Count != 0)
                    {
                        foreach (var e in duplicates)
                            Log.Error(e);
                        throw new BuildException(duplicates[0]);
                    }
                }

                // Compile code
                Assembly assembly;
                using (new ProfileEventScope("CompileRules"))
                {
                    var assembler = new Assembler(files, Path.Combine(Globals.Root, Configuration.IntermediateFolder));
                    EngineTarget.AddVersionDefines(assembler.PreprocessorSymbols);
                    assembly = assembler.Build();
                }

                // Prepare targets and modules objects
                Type[] types;
                var targetObjects = new List<Target>(16);
                var moduleObjects = new List<Module>(256);
                var pluginObjects = new List<Plugin>();
                using (new ProfileEventScope("GetTypes"))
                {
                    types = assembly.GetTypes();
                    for (var i = 0; i < types.Length; i++)
                    {
                        var type = types[i];
                        if (!type.IsClass || type.IsAbstract)
                            continue;
                        if (type.IsSubclassOf(typeof(Target)))
                        {
                            var target = (Target)Activator.CreateInstance(type);

                            var targetFilename = target.Name + BuildFilesPostfix;
                            target.FilePath = files.FirstOrDefault(path => string.Equals(Path.GetFileName(path), targetFilename, StringComparison.OrdinalIgnoreCase));
                            if (target.FilePath == null)
                            {
                                targetFilename = target.Name + "Target" + BuildFilesPostfix;
                                target.FilePath = files.FirstOrDefault(path => string.Equals(Path.GetFileName(path), targetFilename, StringComparison.OrdinalIgnoreCase));
                                if (target.FilePath == null)
                                {
                                    if (target.Name.EndsWith("Target"))
                                    {
                                        targetFilename = target.Name.Substring(0, target.Name.Length - "Target".Length) + BuildFilesPostfix;
                                        target.FilePath = files.FirstOrDefault(path => string.Equals(Path.GetFileName(path), targetFilename, StringComparison.OrdinalIgnoreCase));
                                    }
                                    if (target.FilePath == null)
                                    {
                                        throw new Exception(string.Format("Failed to find source file path for {0}", target));
                                    }
                                }
                            }
                            target.FolderPath = Path.GetDirectoryName(target.FilePath);
                            target.Init();
                            targetObjects.Add(target);
                        }
                        else if (type.IsSubclassOf(typeof(Module)))
                        {
                            var module = (Module)Activator.CreateInstance(type);

                            var moduleFilename = module.Name + BuildFilesPostfix;
                            module.FilePath = files.FirstOrDefault(path => string.Equals(Path.GetFileName(path), moduleFilename, StringComparison.OrdinalIgnoreCase));
                            if (module.FilePath == null)
                            {
                                moduleFilename = module.Name + "Module" + BuildFilesPostfix;
                                module.FilePath = files.FirstOrDefault(path => string.Equals(Path.GetFileName(path), moduleFilename, StringComparison.OrdinalIgnoreCase));
                                if (module.FilePath == null)
                                {
                                    throw new Exception(string.Format("Failed to find source file path for {0}", module));
                                }
                            }
                            module.FolderPath = Path.GetDirectoryName(module.FilePath);
                            fileProjects.TryGetValue(module.FilePath, out module.Project);
                            module.Init();
                            moduleObjects.Add(module);
                        }
                        else if (type.IsSubclassOf(typeof(Plugin)))
                        {
                            var plugin = (Plugin)Activator.CreateInstance(type);

                            plugin.Init();
                            pluginObjects.Add(plugin);
                        }
                    }
                }

                _rules = new RulesAssembly(assembly, targetObjects.ToArray(), moduleObjects.ToArray(), pluginObjects.ToArray());
            }

            return _rules;
        }

        private static readonly Regex _rulesClassRegex = new Regex(@"(?:^|[;{}])[ \t]*(?:(?:public|internal|sealed|abstract|static|partial)\s+)*class\s+(\w+)", RegexOptions.Multiline | RegexOptions.Compiled);
        private static readonly Regex _namespaceRegex = new Regex(@"^[ \t]*namespace\s+[\w.]+", RegexOptions.Multiline | RegexOptions.Compiled);

        /// <summary>
        /// Finds the build rules classes (modules and targets) with the same name defined in different projects. All build scripts are compiled into a single assembly, so such classes conflict (eg. a fork of the plugin with a different project name but the same module names).
        /// Projects with the same name are deduplicated earlier (see <see cref="ProjectInfo.ResolveReferences(ProjectInfo)"/>). Classes declared within a namespace and partial classes are skipped.
        /// </summary>
        /// <param name="fileProjects">The build scripts mapped to the projects that contain them.</param>
        /// <param name="readFile">The function to read the build script contents.</param>
        /// <returns>The error messages (one per duplicated class).</returns>
        public static List<string> FindDuplicatedRules(IReadOnlyDictionary<string, ProjectInfo> fileProjects, Func<string, string> readFile)
        {
            var classes = new Dictionary<string, List<(ProjectInfo Project, string File)>>(StringComparer.Ordinal);
            foreach (var e in fileProjects.OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                var contents = readFile(e.Key);
                if (_namespaceRegex.IsMatch(contents))
                    continue;
                foreach (Match match in _rulesClassRegex.Matches(contents))
                {
                    if (match.Value.Contains("partial"))
                        continue;
                    var name = match.Groups[1].Value;
                    if (!classes.TryGetValue(name, out var list))
                        classes.Add(name, list = new List<(ProjectInfo, string)>());
                    list.Add((e.Value, e.Key));
                }
            }

            var result = new List<string>();
            foreach (var e in classes.OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                var projects = e.Value.GroupBy(x => x.Project, ReferenceEqualityComparer.Instance).Select(x => x.First()).ToList();
                if (projects.Count < 2)
                    continue;
                var locations = string.Join(", ", projects.Select(x => $"{x.Project.Name} ({x.File})"));
                result.Add($"Module or target {e.Key} is defined in multiple projects: {locations}. Build scripts of all projects are compiled together so their class names must be unique. If one project is a fork of the other, keep the same project name to use only one of them, otherwise rename the module (or target) in one of the projects.");
            }
            return result;
        }

        private static readonly HashSet<(Module, Module)> _reportedDependencies = new HashSet<(Module, Module)>();

        /// <summary>
        /// Checks if the module can depend on the given module. A module can use modules from its own project, from the projects directly referenced by its project and from the engine.
        /// </summary>
        /// <param name="module">The module.</param>
        /// <param name="dependency">The dependency module.</param>
        /// <param name="engineProject">The engine project.</param>
        /// <returns>True if dependency is allowed, otherwise false.</returns>
        public static bool IsDependencyVisible(Module module, Module dependency, ProjectInfo engineProject)
        {
            var project = module.Project;
            var dependencyProject = dependency.Project;
            if (project == null || dependencyProject == null || ReferenceEquals(project, dependencyProject) || ReferenceEquals(dependencyProject, engineProject))
                return true;
            foreach (var reference in project.References)
            {
                if (ReferenceEquals(reference.Project, dependencyProject))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Validates the dependency between modules (see <see cref="IsDependencyVisible"/>). Logs a warning (once per modules pair) or fails the build in strict mode (see <see cref="Configuration.StrictPluginDeps"/>).
        /// </summary>
        /// <param name="module">The module.</param>
        /// <param name="dependency">The dependency module.</param>
        /// <param name="canFail">True if strict mode can fail the operation (eg. building), false to only log a warning (eg. project files generation).</param>
        internal static void CheckDependencyVisibility(Module module, Module dependency, bool canFail)
        {
            if (IsDependencyVisible(module, dependency, EngineTarget.EngineProject))
                return;

            var project = module.Project;
            var message = $"Module {module.Name} from project {project.Name} depends on module {dependency.Name} from project {dependency.Project.Name}, which is not referenced by project {project.Name}. Add a reference to {dependency.Project.Name} in {Path.GetFileName(project.ProjectPath)}.";
            var strict = Configuration.StrictPluginDeps;
            if (!strict && Globals.Project?.Configuration != null && Globals.Project.Configuration.TryGetValue("StrictPluginDeps", out var strictValue))
                bool.TryParse(strictValue, out strict);
            if (strict && canFail)
            {
                Log.Error(message);
                throw new BuildException(message);
            }
            lock (_reportedDependencies)
            {
                if (!_reportedDependencies.Add((module, dependency)))
                    return;
            }
            Log.Warning(message);
        }

        private static void FindRules(string directory, List<string> result)
        {
            // Optional way:
            result.AddRange(Directory.GetFiles(directory, '*' + BuildFilesPostfix, SearchOption.AllDirectories));

            /*
            var files = Directory.GetFiles(directory);
            for (int i = 0; i < files.Length; i++)
            {
                var file = files[i];
                if (file.EndsWith(BuildFilesPostfix, StringComparison.OrdinalIgnoreCase))
                {
                    result.Add(file);
                }
            }
            var directories = Directory.GetDirectories(directory);
            for (int i = 0; i < directories.Length; i++)
            {
                FindRules(directories[i], result);
            }
            */
        }
    }
}
