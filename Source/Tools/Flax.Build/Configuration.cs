// Copyright (c) Wojciech Figat. All rights reserved.

using System.Collections.Generic;

namespace Flax.Build
{
    /// <summary>
    /// The build tool configuration options.
    /// </summary>
    public static partial class Configuration
    {
        /// <summary>
        /// The custom working directory.
        /// </summary>
        [CommandLine("workspace", "<path>", "The custom working directory.")]
        public static string CurrentDirectory = null;

        /// <summary>
        /// Generates the projects for the workspace.
        /// </summary>
        [CommandLine("genproject", "Generates the projects for the workspace.")]
        public static bool GenerateProject = false;

        /// <summary>
        /// Runs the deps building tool to fetch and compiles the 3rd party files to produce binaries.
        /// </summary>
        [CommandLine("BuildDeps", "Runs the deps building tool to fetch and compiles the 3rd party files to produce binaries (build missing ones).")]
        public static bool BuildDeps = false;

        /// <summary>
        /// Runs the deps building tool to fetch and compiles the 3rd party files to produce binaries.
        /// </summary>
        [CommandLine("ReBuildDeps", "Runs the deps building tool to fetch and compiles the 3rd party files to produce binaries (force rebuild).")]
        public static bool ReBuildDeps = false;

        /// <summary>
        /// Runs the deploy tool.
        /// </summary>
        [CommandLine("deploy", "Runs the deploy tool.")]
        public static bool Deploy = false;

        /// <summary>
        /// Builds the targets. Builds all the targets, use <see cref="BuildTargets"/> to select a custom set of targets for the build.
        /// </summary>
        [CommandLine("build", "Builds the targets.")]
        public static bool Build = false;

        /// <summary>
        /// Cleans all the targets and whole build cache data.
        /// </summary>
        [CommandLine("clean", "Cleans the build system cache.")]
        public static bool Clean = false;

        /// <summary>
        /// Rebuilds the targets. Rebuilds all the targets, use <see cref="BuildTargets"/> to select a custom set of targets for the build.
        /// </summary>
        [CommandLine("rebuild", "Rebuilds the targets.")]
        public static bool Rebuild = false;

        /// <summary>
        /// Prints all build system plugins.
        /// </summary>
        [CommandLine("printPlugins", "Prints all build system plugins.")]
        public static bool PrintPlugins = false;

        /// <summary>
        /// The custom set of targets to build.
        /// </summary>
        [CommandLine("buildtargets", "<target1>,<target2>,<target3>...", "The custom set of targets to build.")]
        public static string[] BuildTargets;

        /// <summary>
        /// The custom set of targets to skip during building. Can be used to skip building engine when building game modules.
        /// </summary>
        [CommandLine("skiptargets", "<target1>,<target2>,<target3>...", "The custom set of targets to skip during building. Can be used to skip building engine when building game modules.")]
        public static string[] SkipTargets;

        /// <summary>
        /// The target configuration to build. If not specified builds all supported configurations.
        /// </summary>
        [CommandLine("configuration", "Debug", "The target configuration to build. If not specified builds all supported configurations.")]
        public static TargetConfiguration[] BuildConfigurations;

        /// <summary>
        /// The target platform to build. If not specified builds all supported platforms.
        /// </summary>
        [CommandLine("platform", "Windows", "The target platform to build. If not specified builds all supported platforms.")]
        public static TargetPlatform[] BuildPlatforms;

        /// <summary>
        /// The target platform architecture to build. If not specified builds all valid architectures.
        /// </summary>
        [CommandLine("arch", "<x64/x86/arm/arm64>", "The target platform architecture to build. If not specified builds all valid architectures.")]
        public static TargetArchitecture[] BuildArchitectures;

        /// <summary>
        /// Enables using guard mutex to prevent running multiple instances of the tool.
        /// </summary>
        [CommandLine("mutex", "Enables using guard mutex to prevent running multiple instances of the tool.")]
        public static bool Mutex = false;

        /// <summary>
        /// Enables logging into console.
        /// </summary>
        [CommandLine("log", "Enables logging into console.")]
        public static bool ConsoleLog = false;

        /// <summary>
        /// Enables logging only messages into console (general info logs will be ignored).
        /// </summary>
        [CommandLine("logMessagesOnly", "Enables logging only messages into console (general info logs will be ignored).")]
        public static bool LogMessagesOnly = false;

        /// <summary>
        /// Enables verbose logging and detailed diagnostics.
        /// </summary>
        [CommandLine("verbose", "Enables verbose logging and detailed diagnostics.")]
        public static bool Verbose = false;

        /// <summary>
        /// Enables build steps timing diagnostics.
        /// </summary>
        [CommandLine("perf", "Enables build steps timing diagnostics.")]
        public static bool PerformanceInfo = false;

        /// <summary>
        /// Fails when the same project (eg. plugin) is referenced from multiple locations with different major versions, instead of logging a warning.
        /// </summary>
        [CommandLine("strictPluginVersions", "Fails when the same project (eg. plugin) is referenced from multiple locations with different major versions, instead of logging a warning.")]
        public static bool StrictPluginVersions = false;

        /// <summary>
        /// Fails when a module depends on a module from a project that is not directly referenced by its own project (eg. a plugin reachable only through another plugin), instead of logging a warning.
        /// </summary>
        [CommandLine("strictPluginDeps", "Fails when a module depends on a module from a project that is not directly referenced by its own project (eg. a plugin reachable only through another plugin), instead of logging a warning.")]
        public static bool StrictPluginDeps = false;

        /// <summary>
        /// Fails when the plugins lock file of the project (eg. Game.flaxproj.lock) is missing or out of date, instead of updating it. Use it on build servers to ensure that builds use the same plugins as committed.
        /// </summary>
        [CommandLine("lockedPlugins", "Fails when the plugins lock file of the project (eg. Game.flaxproj.lock) is missing or out of date, instead of updating it.")]
        public static bool LockedPlugins = false;

        /// <summary>
        /// Adds the missing version constraints to the references of the project file using the versions of the currently used projects. References with version constraints are not modified.
        /// Without value (or <c>minimum</c>) adds the minimum version (eg. <c>"Version": "1.4"</c>), with <c>range</c> adds the versions range up to the next major version (eg. <c>"Version": "&gt;=1.4 &lt;2.0"</c>). Null if not used.
        /// </summary>
        [CommandLine("pinPluginVersions", "<minimum|range>", "Adds the missing version constraints to the references of the project file using the versions of the currently used projects: minimum version (eg. \"1.4\", default) or range up to the next major version (eg. \">=1.4 <2.0\").")]
        public static string PinPluginVersions = null;

        /// <summary>
        /// Outputs the Chrome Trace Event file (in Json format) with performance events for build system profiling.
        /// </summary>
        [CommandLine("traceEventFile", "<path>", "Outputs the Trace Event file (in Json format) with performance events for build system profiling.")]
        public static string TraceEventFile = null;

        /// <summary>
        /// The log file path relative to the working directory.
        /// </summary>
        [CommandLine("logfile", "<path>", "The log file path relative to the working directory. Set to empty to disable it.")]
        public static string LogFile = "Cache/Intermediate/Log.txt";

        /// <summary>
        /// Enables logging only console output to the log file (instead whole output).
        /// </summary>
        [CommandLine("logFileWithConsole", "Enables logging only console output to the log file (instead whole output).")]
        public static bool LogFileWithConsole = false;

        /// <summary>
        /// The maximum allowed concurrency for a build system (maximum active worker threads count).
        /// </summary>
        [CommandLine("maxConcurrency", "<threads>", "The maximum allowed concurrency for a build system (maximum active worker threads count).")]
        public static int MaxConcurrency = 1410;

        /// <summary>
        /// The concurrency scale for a build system that specifies how many worker threads allocate per-logical processor.
        /// </summary>
        [CommandLine("concurrencyProcessorScale", "<scale>", "The concurrency scale for a build system that specifies how many worker threads allocate per-logical processor.")]
        public static float ConcurrencyProcessorScale = 1.0f;

        /// <summary>
        /// The output binaries folder path relative to the working directory.
        /// </summary>
        [CommandLine("binaries", "<path>", "The output binaries folder path relative to the working directory.")]
        public static string BinariesFolder = "Binaries";

        /// <summary>
        /// The intermediate build files folder path relative to the working directory.
        /// </summary>
        [CommandLine("intermediate", "<path>", "The intermediate build files folder path relative to the working directory.")]
        public static string IntermediateFolder = "Cache/Intermediate";

        /// <summary>
        /// If non-empty, marks the build as hot-reload for modules reloading at runtime and adds the specified postfix to the output binaries names to prevent file collisions with existing modules.
        /// </summary>
        [CommandLine("hotreload", "<postfix>", "If non-empty, marks the build as hot-reload for modules reloading at runtime and adds the specified postfix to the output binaries names to prevent file collisions with existing modules.")]
        public static string HotReloadPostfix = string.Empty;

        /// <summary>
        /// If set, forces targets to build only bindings (C# binaries-only).
        /// </summary>
        [CommandLine("BuildBindingsOnly", "If set, forces targets to build only bindings (C# binaries-only).")]
        public static bool BuildBindingsOnly = false;

        /// <summary>
        /// Generates Visual Studio 2015 project format files. Valid only with -genproject option.
        /// </summary>
        [CommandLine("vs2015", "Generates Visual Studio 2015 project format files. Valid only with -genproject option.")]
        public static bool ProjectFormatVS2015 = false;

        /// <summary>
        /// Generates Visual Studio 2017 project format files. Valid only with -genproject option.
        /// </summary>
        [CommandLine("vs2017", "Generates Visual Studio 2017 project format files. Valid only with -genproject option.")]
        public static bool ProjectFormatVS2017 = false;

        /// <summary>
        /// Generates Visual Studio 2019 project format files. Valid only with -genproject option.
        /// </summary>
        [CommandLine("vs2019", "Generates Visual Studio 2019 project format files. Valid only with -genproject option.")]
        public static bool ProjectFormatVS2019 = false;

        /// <summary>
        /// Generates Visual Studio 2022 project format files. Valid only with -genproject option.
        /// </summary>
        [CommandLine("vs2022", "Generates Visual Studio 2022 project format files. Valid only with -genproject option.")]
        public static bool ProjectFormatVS2022 = false;

        /// <summary>
        /// Generates Visual Studio 2026 project format files. Valid only with -genproject option.
        /// </summary>
        [CommandLine("vs2026", "Generates Visual Studio 2026 project format files. Valid only with -genproject option.")]
        public static bool ProjectFormatVS2026 = false;

        /// <summary>
        /// Generates Visual Studio Code project format files. Valid only with -genproject option.
        /// </summary>
        [CommandLine("vscode", "Generates Visual Studio Code project format files. Valid only with -genproject option.")]
        public static bool ProjectFormatVSCode = false;

        /// <summary>
        /// Generates CMake facade project files for CLion. Valid only with -genproject option.
        /// </summary>
        [CommandLine("clion", "Generates CMake facade project files for CLion. Valid only with -genproject option.")]
        public static bool ProjectFormatCLion = false;

        /// <summary>
        /// Generates Visual Studio 2026 project format files for Rider. Valid only with -genproject option.
        /// </summary>
        [CommandLine("rider", "Generates Visual Studio 2026 project format files for Rider. Valid only with -genproject option.")]
        public static bool ProjectFormatRider = false;

        /// <summary>
        /// Generates Omnisharp configuration file. Valid only with -genproject option.
        /// </summary>
        [CommandLine("vscode", "Generates Omnisharp configuration file. Valid only with -genproject option.")]
        public static bool ProjectFormatOmnisharp = false;

        /// <summary>
        /// Generates the clangd compilation database (compile_commands.json) for clangd-based editors. Valid only with -genproject option.
        /// </summary>
        [CommandLine("clangd", "Generates the clangd compilation database (compile_commands.json) for clangd-based editors. Valid only with -genproject option.")]
        public static bool ProjectFormatClangd = false;

        /// <summary>
        /// Generates the clangd compilation database (compile_commands.json) for clangd-based editors. Valid only with -genproject option.
        /// </summary>
        [CommandLine("zed", "Generates the clangd compilation database (compile_commands.json) for Zed editor. Valid only with -genproject option.")]
        public static bool ProjectFormatZed = false;

        /// <summary>
        /// Generates code project files for a custom project format type. Valid only with -genproject option.
        /// </summary>
        [CommandLine("customProjectFormat", "<type>", "Generates code project files for a custom project format type. Valid only with -genproject option.")]
        public static string ProjectFormatCustom = null;

        /// <summary>
        /// Overrides the compiler to use for building. Eg. v140 overrides the toolset when building for Windows.
        /// </summary>
        [CommandLine("compiler", "<name>", "Overrides the compiler to use for building. Eg. v140 overrides the toolset when building for Windows.")]
        public static string Compiler = null;

        /// <summary>
        /// Selects a sanitizers to use (as flags). Options: Address, Thread.
        /// </summary>
        [CommandLine("sanitizers", "<name>", "Selects a sanitizers to use (as flags). Options: Address, Thread.")]
        public static Flax.Build.NativeCpp.Sanitizer Sanitizers = Flax.Build.NativeCpp.Sanitizer.None;

        /// <summary>
        /// Specifies the dotnet SDK version to use for the build. Eg. set to '7' to use .NET 7 even if .NET 8 is installed.
        /// </summary>
        [CommandLine("dotnet", "<ver>", "Specifies the dotnet SDK version to use for the build. Eg. set to '7' to use .NET 7 even if .NET 8 is installed.")]
        public static string Dotnet = null;

        /// <summary>
        /// Custom configuration defines provided via command line for the build tool.
        /// </summary>
        public static List<string> CustomDefines = new List<string>();

        internal static void PassArgs(ref string cmdLine)
        {
            if (!string.IsNullOrEmpty(Compiler))
                cmdLine += " -compiler=" + Compiler;
            if (!string.IsNullOrEmpty(Dotnet))
                cmdLine += " -dotnet=" + Dotnet;
            if (Sanitizers != Flax.Build.NativeCpp.Sanitizer.None)
                cmdLine += " -sanitizers=" + Sanitizers.ToString();
        }
    }

    /// <summary>
    /// Platform-specific configuration for Windows.
    /// </summary>
    public static partial class WindowsConfiguration
    {
        /// <summary>
        /// [Windows] True if SDL support should be enabled.
        /// </summary>
        [CommandLine("useSdl", "1 to enable SDL support in build on Windows")]
        public static bool UseSDL = false;
    }

    /// <summary>
    /// Platform-specific configuration for Linux.
    /// </summary>
    public static partial class LinuxConfiguration
    {
        /// <summary>
        /// [Linux] True if SDL support should be enabled.
        /// </summary>
        [CommandLine("useSdl", "1 to enable SDL support in build on Linux")]
        public static bool UseSDL = false;
    }

    /// <summary>
    /// Platform-specific configuration for Mac.
    /// </summary>
    public static partial class MacConfiguration
    {
        /// <summary>
        /// [Mac] True if SDL support should be enabled.
        /// </summary>
        [CommandLine("useSdl", "1 to enable SDL support in build on Mac")]
        public static bool UseSDL = false;
    }

    /// <summary>
    /// The engine configuration options.
    /// </summary>
    public static partial class EngineConfiguration
    {
        /// <summary>
        /// 1 to enable large worlds with 64-bit coordinates precision support in build (USE_LARGE_WORLDS=1).
        /// </summary>
        [CommandLine("useLargeWorlds", "1 to enable large worlds with 64-bit coordinates precision support in build (USE_LARGE_WORLDS=1)")]
        public static bool UseLargeWorlds = false;

        /// <summary>
        /// 1 to use reversed Z Buffer, or traditional one.
        /// </summary>
        [CommandLine("useReverseZ", "1 to use reversed Z Buffer, or traditional one.")]
        public static bool UseReverseZ = false;

        /// <summary>
        /// True if managed C# scripting should be enabled, otherwise false. Engine without C# is partially supported and can be used when porting to a new platform before implementing C# runtime on it.
        /// </summary>
        [CommandLine("useCSharp", "0 to disable C# support in build")]
        public static bool UseCSharp = true;

        /// <summary>
        /// True if enable logging in Release game builds.
        /// </summary>
        [CommandLine("useLogInRelease", "Can be used to disable logging in Release game builds")]
        public static bool UseLogInRelease = true;

        /// <summary>
        /// True if SDL support should be enabled.
        /// </summary>
        [CommandLine("useSdl", "1 to enable SDL support in build")]
        public static bool UseSDL = true;

        public static bool WithCSharp(NativeCpp.BuildOptions options)
        {
            if (options.Platform.Target == TargetPlatform.Web)
                return false; // TODO: implement .NET for WebAssembly
            return UseCSharp || options.Target.IsEditor;
        }

        public static bool WithLargeWorlds(NativeCpp.BuildOptions options)
        {
            // This can be used to selectively control 64-bit coordinates per-platform or build configuration
            return UseLargeWorlds;
        }

        public static bool WithReverseZ(NativeCpp.BuildOptions options)
        {
            // Whether to use traditional z-buffer or reversed depth
            return UseReverseZ;
        }

        public static bool WithSDL(NativeCpp.BuildOptions options)
        {
            switch (options.Platform.Target)
            {
            case TargetPlatform.Windows:
                return UseSDL && WindowsConfiguration.UseSDL;
            case TargetPlatform.Mac:
                return UseSDL && MacConfiguration.UseSDL;
            case TargetPlatform.Linux:
                return UseSDL && LinuxConfiguration.UseSDL;
            case TargetPlatform.Web:
                return true;
            default: return false;
            }
        }
    }
}
