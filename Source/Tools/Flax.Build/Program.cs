// Copyright (c) Wojciech Figat. All rights reserved.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Threading;
using Flax.Deploy;
using Flax.Deps;

namespace Flax.Build
{
    class Program
    {
        static int Main()
        {
            // Setup
            var culture = CultureInfo.InvariantCulture;
            CultureInfo.DefaultThreadCurrentCulture = culture;
            CultureInfo.DefaultThreadCurrentUICulture = culture;
            Thread.CurrentThread.CurrentCulture = culture;

            // Show help option
            if (CommandLine.HasOption("help"))
            {
                Console.WriteLine(CommandLine.GetHelp(typeof(Configuration)));
                return 0;
            }

            Mutex singleInstanceMutex = null;
            Stopwatch stopwatch = Stopwatch.StartNew();
            bool failed = false;

            try
            {
                // Setup
                CommandLine.Configure(typeof(Configuration));
                foreach (var option in CommandLine.GetOptions())
                {
                    if (option.Name.Length > 1 && option.Name[0] == 'D')
                    {
                        var define = option.Name.Substring(1);
                        if (!string.IsNullOrEmpty(option.Value))
                            define += "=" + option.Value;
                        Configuration.CustomDefines.Add(define);
                    }
                }
                if (Configuration.CurrentDirectory != null)
                    Environment.CurrentDirectory = Configuration.CurrentDirectory;
                Globals.Root = Directory.GetCurrentDirectory();
                var executingAssembly = System.Reflection.Assembly.GetExecutingAssembly();
                Globals.EngineRoot = Utilities.RemovePathRelativeParts(Path.Combine(Path.GetDirectoryName(executingAssembly.Location), "..", ".."));
                Log.Init();

                // Log basic info
                Version version = executingAssembly.GetName().Version;
                string versionString = string.Join(".", version.Major, version.Minor, version.Build);
                Log.Info(string.Format("Flax.Build {0}", versionString));
                using (new LogIndentScope())
                {
                    Log.Verbose("Arguments: " + CommandLine.Get());
                    Log.Verbose("Workspace: " + Globals.Root);
                    Log.Verbose("Engine: " + Globals.EngineRoot);
                    Log.Verbose(System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription);
                }

                // Load project
                {
                    var projectFiles = Directory.GetFiles(Globals.Root, "*.flaxproj", SearchOption.TopDirectoryOnly);
                    if (projectFiles.Length == 1)
                    {
                        Globals.Project = ProjectInfo.Load(projectFiles[0]);
                        var resolution = ProjectInfo.ResolveReferences(Globals.Project);

                        // Pin plugins versions (if requested) and update or verify the plugins lock file (skip for engine itself)
                        static bool IsEngineProject(ProjectInfo project) => string.Equals(Path.GetFullPath(project.ProjectFolderPath).TrimEnd('\\', '/'), Path.GetFullPath(Globals.EngineRoot).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
                        if (!IsEngineProject(Globals.Project))
                        {
                            if (Configuration.PinPluginVersions != null)
                            {
                                if (!PluginVersionsPinning.TryParseMode(Configuration.PinPluginVersions, out var pinRange))
                                    throw new Exception($"Invalid value '{Configuration.PinPluginVersions}' of -pinPluginVersions option. Use 'minimum' or 'range'.");
                                PluginVersionsPinning.Pin(Globals.Project, IsEngineProject, pinRange);
                            }
                            var lockedPlugins = Configuration.LockedPlugins;
                            if (!lockedPlugins && Globals.Project.Configuration != null && Globals.Project.Configuration.TryGetValue("LockedPlugins", out var lockedValue))
                                bool.TryParse(lockedValue, out lockedPlugins);
                            PluginsLock.Process(Globals.Project, resolution, lockedPlugins, IsEngineProject);
                        }
                    }
                    else if (projectFiles.Length > 1)
                        throw new Exception("Too many project files. Don't know which to pick.");
                    else if (!Configuration.LogMessagesOnly)
                        Log.Warning("Missing project file.");
                }

                // Configure engine
                {
                    var engineProject = EngineTarget.EngineProject;
                    Dictionary<string, string> configuration = null;
                    if (engineProject != null && engineProject.Configuration != null && engineProject.Configuration.Count != 0)
                    {
                        configuration = engineProject.Configuration;
                        CommandLine.Configure(typeof(EngineConfiguration), engineProject.Configuration);
                        CommandLine.Configure(typeof(Configuration), engineProject.Configuration);
                    }
                    CommandLine.Configure(typeof(EngineConfiguration));
                    CommandLine.ConfigureChild(typeof(WindowsConfiguration), configuration, "Windows");
                    CommandLine.ConfigureChild(typeof(LinuxConfiguration), configuration, "Linux");
                    CommandLine.ConfigureChild(typeof(MacConfiguration), configuration, "Mac");
                    CommandLine.ConfigureChild(typeof(iOSConfiguration), configuration, "iOS");
                    CommandLine.ConfigureChild(typeof(WebConfiguration), configuration, "Web");
                    CommandLine.ConfigureChild(typeof(AndroidConfiguration), configuration, "Android");
                }

                // Use mutex if required
                if (Configuration.Mutex)
                {
                    singleInstanceMutex = new Mutex(true, "Flax.Build", out var oneInstanceMutexCreated);
                    if (!oneInstanceMutexCreated)
                    {
                        try
                        {
                            if (!singleInstanceMutex.WaitOne(0))
                            {
                                Log.Warning("Wait for another instance(s) of Flax.Build to end...");
                                singleInstanceMutex.WaitOne();
                            }
                        }
                        catch (AbandonedMutexException)
                        {
                            // Can occur if another Flax.Build is killed in the debugger
                        }
                        finally
                        {
                            Log.Info("Waiting done.");
                        }
                    }
                }

                // Collect all targets and modules from the workspace
                Builder.GenerateRulesAssembly();

                // Run console commands
                if (CommandLine.ConsoleCommands != null)
                {
                    foreach (var e in CommandLine.ConsoleCommands)
                        e.Invoke(null, null);
                }

                // Deps tool
                if (Configuration.BuildDeps || Configuration.ReBuildDeps)
                {
                    Log.Info("Building dependencies...");
                    failed |= DepsBuilder.Run();
                }

                // Clean
                if (Configuration.Clean || Configuration.Rebuild)
                {
                    Log.Info("Cleaning build workspace...");
                    Builder.Clean();
                }

                // Generate projects for the targets and solution for the workspace
                if (Configuration.GenerateProject)
                {
                    Log.Info("Generating project files...");
                    Builder.GenerateProjects();
                }

                // Build targets
                if (Configuration.Build || Configuration.Rebuild)
                {
                    Log.Info("Building targets...");
                    failed |= Builder.BuildTargets();
                }

                // Deploy tool
                if (Configuration.Deploy)
                {
                    Log.Info("Running deployment...");
                    failed |= Deployer.Run();
                }

                // Performance logging
                Sdk.DelayedPrint();
                if (Configuration.PerformanceInfo)
                {
                    Log.Info(string.Empty);
                    Log.Info("Performance Summary");
                    Profiling.LogStats();
                }
                if (Configuration.TraceEventFile != null)
                {
                    Profiling.GenerateTraceEventFile();
                }
            }
            catch (Exception ex)
            {
                // Ignore exception logging for build errors
                if (!(ex is BuildException))
                    Log.Exception(ex);
                failed = true;
            }
            finally
            {
                if (singleInstanceMutex != null)
                {
                    singleInstanceMutex.Dispose();
                    singleInstanceMutex = null;
                }
                stopwatch.Stop();
                Log.Info(string.Format("Total time: {0}", stopwatch.Elapsed));
                Log.Verbose("End.");
                Log.Dispose();
            }

            return failed ? 1 : 0;
        }
    }
}
