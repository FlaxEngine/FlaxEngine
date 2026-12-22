// Copyright (c) Wojciech Figat. All rights reserved.

using System;
using System.Collections.Generic;
using System.IO;
using FlaxEditor.Content;
using FlaxEditor.Windows.Assets;
using FlaxEngine;

namespace FlaxEditor.Modules
{
    /// <summary>
    /// Editor module that updates the material assets when their custom material shader source code files get modified on disk.
    /// The asset reload regenerates the material shader source code (see <see cref="Material.CustomShaderSource"/>).
    /// It keeps tracking the materials that failed to compile so they get recompiled once the shader source code file is fixed.
    /// </summary>
    /// <remarks>
    /// The editor is a UI application that runs its own update loop, so this module does not scan the project every frame.
    /// The design is event driven, with a slow safety net:
    /// - the materials that use a shader source code file are cached in a map (a file path to the materials using it), built
    ///   from the content tree only when the content changes and extended by the <see cref="FlaxEngine.Content.AssetLoaded"/> event
    ///   when a material finishes loading,
    /// - the shaders folders of the projects are watched by the file system watchers, so a saved file is picked up in a
    ///   fraction of a second without scanning anything,
    /// - a reconcile pass over the cached file paths runs every few seconds as the safety net for the cases that the
    ///   watchers do not cover (a source code file outside of the watched folders, a burst that overflows the watcher
    ///   buffer, a platform that does not report an atomic save of a file),
    /// - the file system events arrive on a worker thread and only record the path, all of the asset work is done on the
    ///   main thread (the same pattern as the dirty nodes of the content database module).
    /// </remarks>
    /// <seealso cref="FlaxEditor.Modules.EditorModule" />
    internal sealed class CustomShaderSourceModule : EditorModule
    {
        // A shader source code file that has an event is processed after it has been quiet for this long. A code editor
        // writes a file in a burst (a temporary file plus a rename of an atomic save, a formatter that touches the file
        // after the save), so waiting a bit turns a burst into a single reload of the material.
        private const double SettleSeconds = 0.35;

        // The safety net interval (see the remarks of the class). It only stats the files that a material uses, so it is
        // a few file system calls, and it also refreshes the tracking of the materials of the open windows.
        private const double ReconcileIntervalSeconds = 10.0;

        // The number of the shader source code files processed in a single update. A burst (eg. a source control
        // operation that writes every shader file of the project) would reload a lot of materials in one frame.
        private const int MaxProcessedFilesPerUpdate = 16;

        // A shader source code file path to the ids of the materials that use it. This is the map that the file system
        // events are answered from. The key is a path and not an asset id because one file can be used by many materials.
        private readonly Dictionary<string, List<Guid>> _materialsByShaderSource = new Dictionary<string, List<Guid>>();

        // A material id to the shader source code file path that it uses, used to keep the map above in sync.
        private readonly Dictionary<Guid, string> _shaderSourceByMaterial = new Dictionary<Guid, string>();

        // A shader source code file path to the last write time of it that has been seen by this module.
        private readonly Dictionary<string, DateTime> _shaderSourceWriteTimes = new Dictionary<string, DateTime>();

        // The paths reported by the file system watchers (a worker thread) with the time of the last event of that path.
        // Guarded by a lock, drained and processed on the main thread (see OnUpdate).
        private readonly Dictionary<string, DateTime> _dirtyShaderSources = new Dictionary<string, DateTime>();
        private readonly object _dirtyShaderSourcesLocker = new object();
        private readonly List<string> _pathsToProcess = new List<string>();
        private readonly List<string> _pathsToReconcile = new List<string>();

        // The scratch list of the material ids of a single shader source code file, used by ProcessShaderSource.
        private readonly List<Guid> _idsToProcess = new List<Guid>();

        // The open windows of the materials that the user is editing. A window edits a copy of the asset (its own Material
        // object that shares the id of the asset with the loaded asset), and the copy is not tracked by the content tree,
        // so it is tracked here (see CollectWindowMaterials).
        private readonly List<Guid> _windowMaterialIds = new List<Guid>();

        private readonly List<PendingThumbnailRefresh> _pendingThumbnailRefresh = new List<PendingThumbnailRefresh>();
        private readonly List<FileSystemWatcher> _watchers = new List<FileSystemWatcher>();
        private readonly HashSet<string> _watchedFolders = new HashSet<string>();
        private bool _materialsDirty = true;
        private DateTime _nextReconcile = DateTime.MinValue;

        internal CustomShaderSourceModule(Editor editor)
        : base(editor)
        {
        }

        /// <inheritdoc />
        public override void OnInit()
        {
            // The content tree changes (an asset is added, removed, imported, moved) invalidate the cached map. The events
            // fire in bursts (a folder import adds hundreds of items), so they only set a flag and the map is rebuilt once
            // in the next update.
            var contentDatabase = Editor.ContentDatabase;
            contentDatabase.ItemAdded += OnContentItemChanged;
            contentDatabase.ItemRemoved += OnContentItemRemoved;
            contentDatabase.WorkspaceRebuilt += OnWorkspaceRebuilt;

            // A material that finishes loading (including the copy of an open material window, which is a loaded asset of
            // its own) joins the tracking, a material that is unloaded or reloaded leaves it. These events are the reason
            // why the module does not have to scan the whole content tree on a timer to learn which materials are loaded.
            FlaxEngine.Content.AssetLoaded += OnAssetLoaded;
            FlaxEngine.Content.AssetDisposing += OnAssetDisposing;
            FlaxEngine.Content.AssetReloading += OnAssetReloading;
        }

        /// <inheritdoc />
        public override void OnExit()
        {
            var contentDatabase = Editor.ContentDatabase;
            contentDatabase.ItemAdded -= OnContentItemChanged;
            contentDatabase.ItemRemoved -= OnContentItemRemoved;
            contentDatabase.WorkspaceRebuilt -= OnWorkspaceRebuilt;

            FlaxEngine.Content.AssetLoaded -= OnAssetLoaded;
            FlaxEngine.Content.AssetDisposing -= OnAssetDisposing;
            FlaxEngine.Content.AssetReloading -= OnAssetReloading;

            for (int i = 0; i < _watchers.Count; i++)
            {
                var watcher = _watchers[i];
                watcher.EnableRaisingEvents = false;
                watcher.Dispose();
            }
            _watchers.Clear();
            _watchedFolders.Clear();
        }

        /// <inheritdoc />
        public override void OnUpdate()
        {
            // Don't modify the assets when the game is running
            if (Engine.IsPlayMode)
                return;

            var now = DateTime.UtcNow;

            if (_materialsDirty)
            {
                // The projects of the content database are not available before the content is set up. Stay dirty in that
                // case, the next reconcile pass tries it again.
                _materialsDirty = !RebuildMaterialsMap();
            }

            // Process the shader source code files that the watchers reported (after their settle delay, see SettleSeconds)
            // The list is cleared on every update - it holds only the paths drained from the events of this update.
            _pathsToProcess.Clear();
            lock (_dirtyShaderSourcesLocker)
            {
                if (_dirtyShaderSources.Count != 0)
                {
                    foreach (var pair in _dirtyShaderSources)
                    {
                        if ((now - pair.Value).TotalSeconds >= SettleSeconds)
                            _pathsToProcess.Add(pair.Key);
                    }
                    // Drop only the paths that this update processes, the rest of them stays dirty for the next update
                    // (a burst would otherwise drop the events that do not fit into the update budget).
                    int count = Math.Min(_pathsToProcess.Count, MaxProcessedFilesPerUpdate);
                    for (int i = 0; i < count; i++)
                        _dirtyShaderSources.Remove(_pathsToProcess[i]);
                }
            }
            for (int i = 0; i < _pathsToProcess.Count && i < MaxProcessedFilesPerUpdate; i++)
                ProcessShaderSource(_pathsToProcess[i]);

            // The safety net pass (see the remarks of the class)
            if (now >= _nextReconcile)
            {
                _nextReconcile = now.AddSeconds(ReconcileIntervalSeconds);

                // The window of a material can be opened at any time and the user can assign a shader source code file to
                // the material of the window, which is not reported by any event (the asset of the window is loaded and its
                // property is edited in place). Refresh the window materials here, so that the file of such a material is
                // watched and reconciled like any other one.
                CollectWindowMaterials();

                _pathsToReconcile.Clear();
                _pathsToReconcile.AddRange(_materialsByShaderSource.Keys);
                for (int i = 0; i < _pathsToReconcile.Count; i++)
                    ProcessShaderSource(_pathsToReconcile[i]);
            }

            // Update the previews of the materials that have been reloaded (waits for the asset reload to finish)
            RefreshPendingThumbnails();
        }

        private void OnContentItemChanged(ContentItem item)
        {
            _materialsDirty = true;
        }

        private void OnContentItemRemoved(ContentItem item)
        {
            _materialsDirty = true;
        }

        private void OnWorkspaceRebuilt()
        {
            _materialsDirty = true;
        }

        private void OnAssetLoaded(Asset asset)
        {
            // Called on the main thread. Only the materials of the loaded assets are of interest here.
            if (asset is Material material)
                AddMaterial(material.ID, material.CustomShaderSource);
        }

        private void OnAssetDisposing(Asset asset)
        {
            if (!(asset is Material))
                return;

            // The material of an open window shares the id of its asset with the loaded asset, so the entry of the id in
            // the map can describe the asset that is going away or the copy of the window. Telling them apart is not
            // worth the bookkeeping here - an asset is unloaded rarely - so rebuild the map, it is the correct answer.
            _materialsDirty = true;
        }

        private void OnAssetReloading(Asset asset)
        {
            if (!(asset is Material))
                return;

            // The material goes away and comes back with the same id (this module triggers a reload of a material when
            // its shader source code file changes). The map is rebuilt after it, the write times of the shader source
            // code files are kept (they describe the files, not the assets).
            _materialsDirty = true;
        }

        private bool RebuildMaterialsMap()
        {
            var projects = Editor.ContentDatabase.Projects;
            if (projects.Count == 0)
                return false;

            _materialsByShaderSource.Clear();
            _shaderSourceByMaterial.Clear();
            _windowMaterialIds.Clear();

            for (int i = 0; i < projects.Count; i++)
                CollectMaterials(projects[i].Content?.Folder);

            CollectWindowMaterials();
            SetupWatchers();

            // Drop the write times of the shader source code files that no material uses (the file of a material that
            // has been removed or that does not use a shader source code file anymore).
            if (_shaderSourceWriteTimes.Count != _materialsByShaderSource.Count)
            {
                _pathsToReconcile.Clear();
                foreach (var pair in _shaderSourceWriteTimes)
                {
                    if (!_materialsByShaderSource.ContainsKey(pair.Key))
                        _pathsToReconcile.Add(pair.Key);
                }
                for (int i = 0; i < _pathsToReconcile.Count; i++)
                    _shaderSourceWriteTimes.Remove(_pathsToReconcile[i]);
            }

            return true;
        }

        private void CollectMaterials(ContentFolder folder)
        {
            if (folder == null)
                return;

            var children = folder.Children;
            for (int i = 0; i < children.Count; i++)
            {
                if (children[i] is ContentFolder child)
                {
                    CollectMaterials(child);
                }
                else if (children[i] is AssetItem assetItem && assetItem.IsOfType<Material>())
                {
                    // Get the asset only if it is in use (the assets that are not loaded don't need to be updated)
                    if (FlaxEngine.Content.GetAsset(assetItem.ID) is Material material)
                    {
                        // Note: keeps tracking the material even if its shader compilation failed (LastLoadFailed)
                        // so it gets recompiled when the shader source code file is fixed (the metadata is read before the shader compilation).
                        AddMaterial(assetItem.ID, material.CustomShaderSource);
                    }
                }
            }
        }

        private void CollectWindowMaterials()
        {
            _windowMaterialIds.Clear();

            // A window of a material asset edits a copy of the asset, which is not tracked by the content tree walk
            // (CollectMaterials), so the material that the user is editing right now is collected here. It is also the
            // place where a shader source code file that the user has just assigned to the material of the window joins
            // the tracking, that property change is not reported by an event.
            var windows = Editor.Windows.Windows;
            for (int i = 0; i < windows.Count; i++)
            {
                if (windows[i] is MaterialWindow materialWindow && materialWindow.Asset is Material material)
                {
                    var id = material.ID;
                    var shaderSource = material.CustomShaderSource;

                    if (_windowMaterialIds.Contains(id))
                        continue;
                    _windowMaterialIds.Add(id);

                    if (string.IsNullOrEmpty(shaderSource))
                    {
                        // The material of the window stopped using a shader source code file (the user cleared it)
                        RemoveMaterial(id);
                        continue;
                    }

                    AddMaterial(id, shaderSource);
                }
            }
        }

        private void AddMaterial(Guid id, string shaderSource)
        {
            if (string.IsNullOrEmpty(shaderSource))
            {
                RemoveMaterial(id);
                return;
            }

            if (_shaderSourceByMaterial.TryGetValue(id, out var previous))
            {
                if (previous == shaderSource)
                    return;

                // The material switched to another shader source code file
                RemoveMaterialShaderSource(id, previous);
            }

            _shaderSourceByMaterial[id] = shaderSource;

            if (!_materialsByShaderSource.TryGetValue(shaderSource, out var materials))
            {
                materials = new List<Guid>();
                _materialsByShaderSource[shaderSource] = materials;
            }
            if (!materials.Contains(id))
                materials.Add(id);

            // Remember the write time of the file, so that the current version of it is not treated as a modification.
            // A file that does not exist yet is tracked with no time, so that creating it is reported (a user creates
            // the file of a material that points to it).
            if (!_shaderSourceWriteTimes.ContainsKey(shaderSource))
                _shaderSourceWriteTimes.Add(shaderSource, GetWriteTime(shaderSource));
        }

        private void RemoveMaterial(Guid id)
        {
            if (_shaderSourceByMaterial.TryGetValue(id, out var shaderSource))
                RemoveMaterialShaderSource(id, shaderSource);
        }

        private void RemoveMaterialShaderSource(Guid id, string shaderSource)
        {
            _shaderSourceByMaterial.Remove(id);

            if (_materialsByShaderSource.TryGetValue(shaderSource, out var materials))
            {
                materials.Remove(id);
                if (materials.Count == 0)
                {
                    _materialsByShaderSource.Remove(shaderSource);
                    _shaderSourceWriteTimes.Remove(shaderSource);
                }
            }
        }

        private void ProcessShaderSource(string shaderSource)
        {
            // The watched folders contain all of the shader files of the projects, most of them are not used by any
            // material as a source code file - answer from the map before touching the file system.
            if (!_materialsByShaderSource.TryGetValue(shaderSource, out var materials) || materials.Count == 0)
                return;

            var writeTime = GetWriteTime(shaderSource);
            if (writeTime == DateTime.MinValue)
            {
                // The file cannot be read (it has been removed, or a code editor has replaced it by a temporary file
                // of an atomic save that is not finished yet). Keep the last write time, so that the file that comes
                // back with a different time is reported.
                return;
            }

            if (_shaderSourceWriteTimes.TryGetValue(shaderSource, out var lastWriteTime))
            {
                if (writeTime == lastWriteTime)
                    return;
                _shaderSourceWriteTimes[shaderSource] = writeTime;
            }
            else
            {
                _shaderSourceWriteTimes[shaderSource] = writeTime;
            }

            // Copy the ids, a reload of a material can invalidate the map (an asset dispose is a rebuild trigger)
            _idsToProcess.Clear();
            _idsToProcess.AddRange(materials);
            for (int i = 0; i < _idsToProcess.Count; i++)
            {
                var id = _idsToProcess[i];

                // The material that the user is editing in a window is not reloaded, an asset reload would drop the not
                // saved edits of the window. Its properties panel is refreshed instead (it shows the resources and the
                // methods of the shader source code file), and the shader source code of the material is regenerated
                // when the window saves the asset.
                if (TryRefreshWindowMaterial(id, shaderSource))
                    continue;

                ReloadMaterial(id, shaderSource);
            }
        }

        private bool TryRefreshWindowMaterial(Guid id, string shaderSource)
        {
            var windows = Editor.Windows.Windows;
            for (int i = 0; i < windows.Count; i++)
            {
                if (windows[i] is MaterialWindow materialWindow && materialWindow.Asset is Material material && material.ID == id)
                {
                    Editor.Log(string.Format("Custom material shader source code file has been modified: {0}", shaderSource));
                    materialWindow.RefreshProperties();
                    return true;
                }
            }

            return false;
        }

        private void ReloadMaterial(Guid id, string shaderSource)
        {
            if (FlaxEngine.Content.GetAsset(id) is Material material)
            {
                Editor.Log(string.Format("Custom material shader source code file has been modified: {0}", shaderSource));

                // Reload the asset to regenerate and recompile the material shader source code (it might still fail, see RefreshPendingThumbnails)
                material.Reload();

                // Update the cached preview of the asset once the asset reload is done
                _pendingThumbnailRefresh.Add(new PendingThumbnailRefresh(id, DateTime.UtcNow.AddSeconds(10.0f)));
            }
        }

        private void SetupWatchers()
        {
            // The convention of the shader source code files of a project is '<Project Folder>/Source/Shaders' (see the
            // docs and the shader compiler path resolution), so watching that folder of every project of the content
            // database (a plugin is a project) covers the files of the feature.
            var projects = Editor.ContentDatabase.Projects;
            for (int i = 0; i < projects.Count; i++)
            {
                var project = projects[i].Project;
                if (project == null)
                    continue;

                var shadersFolder = Path.Combine(project.ProjectFolderPath, "Source", "Shaders");
                AddWatcher(shadersFolder, true);
            }

            // A material can point to a shader source code file outside of the folders above (the content window warns
            // about that, see MaterialShaderHooks). Watch the folder of such a file too, so that the live update works
            // for it as well.
            foreach (var pair in _shaderSourceByMaterial)
            {
                var folder = Path.GetDirectoryName(pair.Value);
                if (!string.IsNullOrEmpty(folder))
                    AddWatcher(folder, false);
            }
        }

        private void AddWatcher(string folder, bool includeSubFolders)
        {
            folder = StringUtils.NormalizePath(folder);
            if (_watchedFolders.Contains(folder))
                return;
            if (!Directory.Exists(folder))
            {
                // A project without a shaders folder has nothing to watch. The reconcile pass adds the folder of a
                // material that points to a file that appears later.
                return;
            }

            FileSystemWatcher watcher;
            try
            {
                watcher = new FileSystemWatcher(folder)
                {
                    // The source code files of the materials are HLSL files (see the docs)
                    Filter = "*.hlsl",
                    IncludeSubdirectories = includeSubFolders,
                    // The file name has to be in the filter to get the events of a file that is created, removed,
                    // renamed, or moved over by an atomic save of a code editor
                    NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.CreationTime,
                    EnableRaisingEvents = true
                };
            }
            catch (Exception ex)
            {
                Editor.LogWarning(string.Format("Failed to watch the shader source code files folder '{0}'. {1}", folder, ex.Message));
                return;
            }

            watcher.Changed += OnFileEvent;
            watcher.Created += OnFileEvent;
            watcher.Deleted += OnFileEvent;
            watcher.Renamed += OnFileEvent;
            watcher.Error += OnFileWatcherError;

            _watchers.Add(watcher);
            _watchedFolders.Add(folder);
        }

        private void OnFileEvent(object sender, FileSystemEventArgs e)
        {
            // The events of a file system watcher are raised on a worker thread. Record the path only, the asset work is
            // done on the main thread in OnUpdate (the same pattern as the dirty nodes of the content database module).
            var path = StringUtils.NormalizePath(e.FullPath);
            lock (_dirtyShaderSourcesLocker)
            {
                // The timestamp of the last event of the path restarts its settle delay
                _dirtyShaderSources[path] = DateTime.UtcNow;
            }
        }

        private void OnFileWatcherError(object sender, ErrorEventArgs e)
        {
            // The buffer of a watcher can overflow during a burst (a source control operation that writes every shader
            // file of a project). The events that were lost are the reason why the reconcile pass exists, so force it.
            var error = e.GetException();
            Editor.LogWarning(string.Format("The shader source code files watcher reported an error, the file system changes will be picked up with a delay. {0}", error != null ? error.Message : "Unknown error"));
            _nextReconcile = DateTime.MinValue;
        }

        private void RefreshPendingThumbnails()
        {
            if (_pendingThumbnailRefresh.Count == 0)
                return;

            for (int i = _pendingThumbnailRefresh.Count - 1; i >= 0; i--)
            {
                var pending = _pendingThumbnailRefresh[i];

                // Skip the materials that are not tracked anymore (eg. the asset has been deleted)
                if (!_shaderSourceByMaterial.ContainsKey(pending.Id))
                {
                    _pendingThumbnailRefresh.RemoveAt(i);
                    continue;
                }

                // Wait until the asset reload finishes so the new preview is rendered using the reloaded material
                var asset = FlaxEngine.Content.GetAsset(pending.Id);
                if (asset != null && !asset.IsLoaded && !asset.LastLoadFailed && DateTime.UtcNow < pending.Deadline)
                    continue;

                _pendingThumbnailRefresh.RemoveAt(i);

                // Reload the preview image of the item (the material looks different now)
                var item = Editor.ContentDatabase.FindAsset(pending.Id);

                // Report the materials that cannot be recompiled (eg. the shader source code file has errors)
                if (asset != null && asset.LastLoadFailed)
                    Editor.LogWarning(string.Format("Material asset reloading failed. Fix the errors in the custom material shader source code file and save it to recompile it again (asset: {0}).", item != null ? item.Path : pending.Id.ToString()));

                if (item != null)
                {
                    item.RefreshThumbnail();

                    // Update the properties panel of the window of the material (it shows the resources declared by the shader source code file)
                    if (Editor.Windows.FindEditor(item) is MaterialWindow materialWindow)
                        materialWindow.RefreshProperties();
                }
            }
        }

        private struct PendingThumbnailRefresh
        {
            public readonly Guid Id;
            public readonly DateTime Deadline;

            public PendingThumbnailRefresh(Guid id, DateTime deadline)
            {
                Id = id;
                Deadline = deadline;
            }
        }

        private static DateTime GetWriteTime(string path)
        {
            try
            {
                return System.IO.File.GetLastWriteTimeUtc(path);
            }
            catch (Exception)
            {
                // Ignore errors (eg. the file has been removed)
                return DateTime.MinValue;
            }
        }
    }
}
