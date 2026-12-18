// Copyright (c) Wojciech Figat. All rights reserved.

using System;
using System.Collections.Generic;
using System.Linq;
using FlaxEditor.SceneGraph;
using FlaxEditor.Scripting;
using FlaxEngine;
using FlaxEngine.GUI;
using FlaxEngine.Utilities;
using FlaxEditor.CustomEditors.GUI;

namespace FlaxEditor.CustomEditors
{
    /// <summary>
    /// The per-feature flags for custom editors system.
    /// </summary>
    [HideInEditor, Flags]
    public enum FeatureFlags
    {
        /// <summary>
        /// Nothing.
        /// </summary>
        None = 0,

        /// <summary>
        /// Enables caching the expanded groups in this presenter. Used to preserve the expanded groups using project cache.
        /// </summary>
        CacheExpandedGroups = 1 << 0,

        /// <summary>
        /// Enables using prefab-related features of the properties editor (eg. revert to prefab option).
        /// </summary>
        UsePrefab = 1 << 1,

        /// <summary>
        /// Enables using default-value-related features of the properties editor (eg. revert to default option).
        /// </summary>
        UseDefault = 1 << 2,

        /// <summary>
        /// Enables using icons on group panels.
        /// </summary>
        UseIcons = 1 << 3,
    }

    /// <summary>
    /// The interface for Editor context that owns the presenter. Can be <see cref="FlaxEditor.Windows.PropertiesWindow"/> or <see cref="FlaxEditor.Windows.Assets.PrefabWindow"/> or other window/panel - custom editor scan use it for more specific features.
    /// </summary>
    public interface IPresenterOwner
    {
        /// <summary>
        /// Gets the viewport linked with properties presenter (optional, null if unused).
        /// </summary>
        public Viewport.EditorViewport PresenterViewport { get; }

        /// <summary>
        /// Selects the scene objects.
        /// </summary>
        /// <param name="nodes">The nodes to select</param>
        public void Select(List<SceneGraph.SceneGraphNode> nodes);

        /// <summary>
        /// Gets the current selection.
        /// </summary>
        public List<SceneGraphNode> Selection { get; }

        /// <summary>
        /// Indication of if the properties window is locked on specific objects.
        /// </summary>
        public bool LockSelection { get; set; }

        /// <summary>
        /// Gets the scene editing context.
        /// </summary>
        public ISceneEditingContext SceneContext { get; }
    }

    /// <summary>
    /// Main class for Custom Editors used to present selected objects properties and allow to modify them.
    /// </summary>
    /// <seealso cref="FlaxEditor.CustomEditors.LayoutElementsContainer" />
    [HideInEditor]
    public class CustomEditorPresenter : LayoutElementsContainer
    {
        /// <summary>
        /// The panel control.
        /// </summary>
        /// <seealso cref="FlaxEngine.GUI.VerticalPanel" />
        public class PresenterPanel : VerticalPanel
        {
            private CustomEditorPresenter _presenter;

            /// <summary>
            /// Gets the presenter.
            /// </summary>
            public CustomEditorPresenter Presenter => _presenter;

            internal PresenterPanel(CustomEditorPresenter presenter)
            {
                _presenter = presenter;
                AnchorPreset = AnchorPresets.StretchAll;
                Offsets = Margin.Zero;
                Pivot = Float2.Zero;
                IsScrollable = true;
                Spacing = Utilities.Constants.UIMargin;
                Margin = new Margin(Utilities.Constants.UIMargin);
            }

            /// <inheritdoc />
            public override void Update(float deltaTime)
            {
                try
                {
                    // Update editors
                    _presenter.Update();
                }
                catch (Exception ex)
                {
                    FlaxEditor.Editor.LogWarning(ex);

                    // Refresh layout on errors to reduce log spam
                    _presenter.BuildLayout();
                }

                base.Update(deltaTime);
            }

            /// <inheritdoc />
            public override void OnDestroy()
            {
                base.OnDestroy();

                _presenter = null;
            }
        }

        /// <summary>
        /// The root editor. Mocks some custom editors events. Created a child editor for the selected objects.
        /// </summary>
        /// <seealso cref="FlaxEditor.CustomEditors.SyncPointEditor" />
        protected class RootEditor : SyncPointEditor
        {
            private CustomEditor _overrideEditor;

            /// <summary>
            /// The selected objects editor.
            /// </summary>
            public CustomEditor Editor;

            /// <summary>
            /// Gets or sets the override custom editor used to edit selected objects.
            /// </summary>
            public CustomEditor OverrideEditor
            {
                get => _overrideEditor;
                set
                {
                    if (_overrideEditor == value)
                        return;
                    _overrideEditor = value;
                    RebuildLayout();
                }
            }

            /// <summary>
            /// The text to show when no object is selected.
            /// </summary>
            public string NoSelectionText;

            /// <summary>
            /// Initializes a new instance of the <see cref="RootEditor"/> class.
            /// </summary>
            /// <param name="noSelectionText">The text to show when no item is selected.</param>
            public RootEditor(string noSelectionText)
            {
                NoSelectionText = noSelectionText ?? "No selection";
            }

            /// <summary>
            /// Setups editor for selected objects.
            /// </summary>
            /// <param name="presenter">The presenter.</param>
            public void Setup(CustomEditorPresenter presenter)
            {
                Cleanup();
                Initialize(presenter, presenter, null);
            }

            /// <inheritdoc />
            public override void Initialize(LayoutElementsContainer layout)
            {
                Presenter.BeforeLayout?.Invoke(layout);

                var selection = Presenter.Selection;
                selection.ClearReferenceValue();
                if (selection.Count > 0)
                {
                    if (_overrideEditor != null)
                    {
                        Editor = _overrideEditor;
                    }
                    else
                    {
                        var type = ScriptType.Object;
                        if (selection.HasDifferentTypes == false)
                            type = TypeUtils.GetObjectType(selection[0]);
                        Editor = CustomEditorsUtil.CreateEditor(type, false);
                    }

                    Editor.Initialize(Presenter, Presenter, selection);
                    OnChildCreated(Editor);
                }
                else
                {
                    var label = layout.Label(NoSelectionText, TextAlignment.Center);
                    label.Label.Height = 20.0f;
                }

                base.Initialize(layout);

                Presenter.AfterLayout?.Invoke(layout);
            }

            /// <inheritdoc />
            protected override void Deinitialize()
            {
                Editor = null;

                base.Deinitialize();
            }

            /// <inheritdoc />
            protected override void OnModified()
            {
                Presenter.OnModified();

                base.OnModified();
            }
        }

        /// <summary>
        /// The panel.
        /// </summary>
        public readonly PresenterPanel Panel;

        /// <summary>
        /// The selected objects editor (root, it generates actual editor for selection).
        /// </summary>
        protected readonly RootEditor Editor;

        /// <summary>
        /// The current selection.
        /// </summary>
        public readonly ValueContainer Selection = new ValueContainer(ScriptMemberInfo.Null);

        /// <summary>
        /// The current properties search query.
        /// </summary>
        public string SearchText = string.Empty;

        /// <summary>
        /// The current groups filter query.
        /// </summary>
        public string GroupFilterText = string.Empty;

        /// <summary>
        /// The undo object used by this editor.
        /// </summary>
        public readonly Undo Undo;

        /// <summary>
        /// Occurs when selection gets changed.
        /// </summary>
        public event Action SelectionChanged;

        /// <summary>
        /// Occurs when any property gets changed.
        /// </summary>
        public event Action Modified;

        /// <summary>
        /// Occurs when presenter wants to gather undo objects to record changes. Can be overriden to provide custom objects collection.
        /// </summary>
        public Func<CustomEditorPresenter, IEnumerable<object>> GetUndoObjects = presenter => presenter.Selection;

        /// <summary>
        /// Gets the amount of objects being selected.
        /// </summary>
        public int SelectionCount => Selection.Count;

        /// <summary>
        /// Gets or sets the override custom editor used to edit selected objects.
        /// </summary>
        public CustomEditor OverrideEditor
        {
            get => Editor.OverrideEditor;
            set => Editor.OverrideEditor = value;
        }

        /// <summary>
        /// Gets the root editor.
        /// </summary>
        public CustomEditor Root => Editor;

        /// <summary>
        /// Gets a value indicating whether build on update flag is set and layout will be updated during presenter update.
        /// </summary>
        public bool BuildOnUpdate => _buildOnUpdate;

        /// <summary>
        /// The features to use for properties editor.
        /// </summary>
        public FeatureFlags Features = FeatureFlags.UsePrefab | FeatureFlags.UseDefault;

        /// <summary>
        /// Occurs when before creating layout for the selected objects editor UI. Can be used to inject custom UI to the layout.
        /// </summary>
        public event Action<LayoutElementsContainer> BeforeLayout;

        /// <summary>
        /// Occurs when after creating layout for the selected objects editor UI. Can be used to inject custom UI to the layout.
        /// </summary>
        public event Action<LayoutElementsContainer> AfterLayout;

        /// <summary>
        /// Occurs when after search text query or group filter gets changes and UI presentations needs to be updated.
        /// </summary>
        public event Action FilterChanged;

        /// <summary>
        /// Occurs when after search text query or group filter gets changes and UI presentations needs to be updated.
        /// </summary>
        public event Action FilterChanged;

        /// <summary>
        /// The Editor context that owns this presenter. Can be <see cref="FlaxEditor.Windows.PropertiesWindow"/> or <see cref="FlaxEditor.Windows.Assets.PrefabWindow"/> or other window/panel - custom editors can use it for more specific features.
        /// </summary>
        public IPresenterOwner Owner;

        /// <summary>
        /// Gets or sets the text to show when no object is selected.
        /// </summary>
        public string NoSelectionText
        {
            get => Editor.NoSelectionText;
            set
            {
                Editor.NoSelectionText = value;
                if (SelectionCount == 0)
                    BuildLayoutOnUpdate();
            }
        }

        /// <summary>
        /// Gets or sets the value indicating whether properties are read-only.
        /// </summary>
        public bool ReadOnly
        {
            get => _readOnly;
            set
            {
                if (_readOnly != value)
                {
                    _readOnly = value;
                    UpdateReadOnly(Panel, !_readOnly);
                }
            }
        }

        private bool _buildOnUpdate;
        private bool _initialized;
        private bool _readOnly;

        /// <summary>
        /// Initializes a new instance of the <see cref="CustomEditorPresenter"/> class.
        /// </summary>
        /// <param name="undo">The undo. It's optional.</param>
        /// <param name="noSelectionText">The custom text to display when no object is selected. Default is No selection.</param>
        /// <param name="owner">The owner of the presenter.</param>
        public CustomEditorPresenter(Undo undo = null, string noSelectionText = null, IPresenterOwner owner = null)
        {
            Undo = undo;
            Owner = owner;
            Panel = new PresenterPanel(this);
            Editor = new RootEditor(noSelectionText);
            Editor.Initialize(this, this, null);
        }

        /// <summary>
        /// Selects the specified object.
        /// </summary>
        /// <param name="obj">The object.</param>
        public void Select(object obj)
        {
            if (obj == null)
            {
                Deselect();
                return;
            }
            if (Selection.Count == 1 && Selection[0] == obj)
                return;

            Selection.Clear();
            Selection.Add(obj);
            Selection.SetType(new ScriptType(obj.GetType()));

            OnSelectionChanged();
        }

        /// <summary>
        /// Selects the specified objects.
        /// </summary>
        /// <param name="objects">The objects.</param>
        public void Select(IEnumerable<object> objects)
        {
            if (objects == null)
            {
                Deselect();
                return;
            }
            var objectsArray = objects as object[] ?? objects.ToArray();
            if (Utils.ArraysEqual(objectsArray, Selection))
                return;

            Selection.Clear();
            Selection.AddRange(objectsArray);
            Selection.SetType(new ScriptType(objectsArray.GetType()));

            OnSelectionChanged();
        }

        /// <summary>
        /// Clears the selected objects.
        /// </summary>
        public void Deselect()
        {
            if (Selection.Count == 0)
                return;

            Selection.Clear();
            Selection.SetType(ScriptType.Null);

            OnSelectionChanged();
        }

        /// <summary>
        /// Builds the editors layout.
        /// </summary>
        public virtual void BuildLayout()
        {
            // Clear layout
            var firstInit = !_initialized;
            var panel = Panel.Parent as Panel;
            var parentScrollV = panel?.VScrollBar?.Value ?? -1;
            Panel.IsLayoutLocked = true;
            Panel.DisposeChildren();

            ClearLayout();
            _buildOnUpdate = false;
            _initialized = true;
            Editor.Setup(this);

            Panel.IsLayoutLocked = false;
            Panel.PerformLayout();

            // Restore scroll value
            if (parentScrollV > -1)
                panel.VScrollBar.Value = parentScrollV;
            if (_readOnly)
                UpdateReadOnly(Panel, !_readOnly);
            if (firstInit)
                ApplyFilters();
            else
                UpdateRootGroupFilterVisibility();
        }

        /// <summary>
        /// Sets the request to build the editor layout on the next update.
        /// </summary>
        public void BuildLayoutOnUpdate()
        {
            _buildOnUpdate = true;
        }

        private static void UpdateReadOnly(ContainerControl root, bool enabled)
        {
            // Disable UI but let some usability active (eg. scroll bars)
            foreach (var child in root.Children)
            {
                if (child is DropPanel dropPanel)
                    UpdateReadOnly(dropPanel, enabled);
                else if (!(child is ScrollBar))
                    child.Enabled = enabled;
            }
        }

        private void ExpandGroups(LayoutElementsContainer c, bool open)
        {
            if (c is Elements.GroupElement group)
            {
                if (open)
                    group.Panel.Open(false);
                else
                    group.Panel.Close(false);
            }

            foreach (var child in c.Children)
            {
                if (child is LayoutElementsContainer cc)
                    ExpandGroups(cc, open);
            }
        }

        /// <summary>
        /// Expands all the groups in this editor.
        /// </summary>
        public void OpenAllGroups()
        {
            ExpandGroups(this, true);
        }

        /// <summary>
        /// Closes all the groups in this editor.
        /// </summary>
        public void ClosesAllGroups()
        {
            ExpandGroups(this, false);
        }

        /// <summary>
        /// Gets all the root group names (unique) used by this presenter layout.
        /// </summary>
        /// <returns>The list with all root group names (unique).</returns>
        public string[] GetRootGroupNames()
        {
            var names = new HashSet<string>();
            foreach (var child in Panel.Children)
            {
                if (child is DropPanel group && !string.IsNullOrEmpty(group.HeaderText))
                    names.Add(group.HeaderText);
            }
            return names.ToArray();
        }

        /// <summary>
        /// Invokes <see cref="Modified"/> event.
        /// </summary>
        public void OnModified()
        {
            Modified?.Invoke();
        }

        /// <summary>
        /// Called when selection gets changed.
        /// </summary>
        protected virtual void OnSelectionChanged()
        {
            // Defer building the layout after we have initialized to improve initial loading times
            if (!_initialized)
                _buildOnUpdate = true;
            else
                BuildLayout();
            SelectionChanged?.Invoke();
        }

        /// <summary>
        /// Updates custom editors. Refreshes UI values and applies changes to the selected objects.
        /// </summary>
        internal void Update()
        {
            if (_buildOnUpdate)
            {
                BuildLayout();
            }

            Editor?.RefreshInternal();

            // Apply root groups visibility to properly handle VisibleIfs that can show/hide groups (see GenericEditor.RefreshVisibleIfs)
            UpdateRootGroupFilterVisibility();
        }

        /// <summary>
        /// Applies search filter query to the presenter layout controls.
        /// </summary>
        public void ApplySearchFilter(string query)
        {
            if (SearchText == query)
                return;
            SearchText = query;
            ApplyFilters();
        }

        /// <summary>
        /// Applies root group filter to the presenter layout controls.
        /// </summary>
        public void ApplyGroupFilter(string groupName)
        {
            groupName = groupName?.Trim() ?? string.Empty;
            if (string.Equals(GroupFilterText, groupName, StringComparison.OrdinalIgnoreCase))
                return;
            GroupFilterText = groupName;
            ApplyFilters();
        }

        private void ApplyFilters()
        {
            if (Root == null)
                return;
            var query = SearchText;
            var isQueryEmpty = string.IsNullOrEmpty(query);
            var groupMatchCache = new Dictionary<DropPanel, bool>();
            UpdateFilter(Root, query, isQueryEmpty, groupMatchCache);
            UpdatePropertiesListsVisibility(Panel, query);
            UpdateGroupsVisibility(Panel, query);
            UpdateRootGroupFilterVisibility();
            Panel.PerformLayout();
            FilterChanged?.Invoke();
        }

        /// <summary>
        /// Updates the visibility of properties lists and drop panels based on the current search query.
        /// </summary>
        public void UpdateGroupsAndListsVisibility()
        {
            if (string.IsNullOrEmpty(SearchText))
            {
                RestoreVisibilities(Panel);
            }
            else
            {
                UpdatePropertiesListsVisibility(Panel, SearchText);
                UpdateGroupsVisibility(Panel, SearchText);
            }
            UpdateRootGroupFilterVisibility();
            Panel.PerformLayout();
        }

        private void RestoreVisibilities(Control control)
        {
            if (control is DropPanel dropPanel)
            {
                dropPanel.SearchText = string.Empty;
                dropPanel.Visible = true;
            }
            else if (control is PropertiesList list)
            {
                list.Visible = true;
            }

            if (control is ContainerControl container)
            {
                for (int i = 0; i < container.ChildrenCount; i++)
                {
                    RestoreVisibilities(container.GetChild(i));
                }
            }
        }

        private void UpdatePropertiesListsVisibility(Control control, string query)
        {
            if (control is PropertiesList list)
            {
                if (string.IsNullOrEmpty(query))
                {
                    list.Visible = true;
                }
                else
                {
                    bool anyVisible = false;
                    foreach (var label in list.Element.Labels)
                    {
                        if (label.Visible)
                        {
                            anyVisible = true;
                            break;
                        }
                    }
                    list.Visible = anyVisible;
                }
            }

            if (control is ContainerControl container)
            {
                for (int i = 0; i < container.ChildrenCount; i++)
                {
                    UpdatePropertiesListsVisibility(container.GetChild(i), query);
                }
            }
        }

        private void UpdateGroupsVisibility(Control control, string query)
        {
            if (control is DropPanel dropPanel)
            {
                dropPanel.SearchText = query;
                for (int i = 0; i < dropPanel.ChildrenCount; i++)
                {
                    UpdateGroupsVisibility(dropPanel.GetChild(i), query);
                }

                if (string.IsNullOrEmpty(query))
                {
                    dropPanel.Visible = true;
                }
                else
                {
                    dropPanel.Visible = HasVisibleDescendants(dropPanel);
                }
            }
            else if (control is ContainerControl container)
            {
                for (int i = 0; i < container.ChildrenCount; i++)
                {
                    UpdateGroupsVisibility(container.GetChild(i), query);
                }
            }
        }

        private void UpdateRootGroupFilterVisibility()
        {
            if (string.IsNullOrEmpty(GroupFilterText))
                return;
            foreach (var child in Panel.Children)
            {
                if (child is DropPanel group)
                {
                    group.Visible &= string.Equals(group.HeaderText, GroupFilterText, StringComparison.OrdinalIgnoreCase);
                }
            }
        }

        private bool HasVisibleDescendants(ContainerControl container)
        {
            for (int i = 0; i < container.ChildrenCount; i++)
            {
                var child = container.GetChild(i);
                if (child is PropertyNameLabel label && label.Visible)
                {
                    return true;
                }
                if (child is DropPanel dropPanel && dropPanel.Visible)
                {
                    return true;
                }
                if (child is ContainerControl subContainer && subContainer.Visible && HasVisibleDescendants(subContainer))
                {
                    return true;
                }
            }
            return false;
        }

        private bool IsInMatchingGroup(Control control, string query, Dictionary<DropPanel, bool> groupMatchCache)
        {
            if (string.IsNullOrEmpty(query))
                return false;

            var p = control.Parent;
            while (p != null)
            {
                if (p is DropPanel dropPanel)
                {
                    if (!groupMatchCache.TryGetValue(dropPanel, out bool matches))
                    {
                        var headerText = dropPanel.HeaderText;
                        matches = headerText != null && headerText.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
                        groupMatchCache[dropPanel] = matches;
                    }
                    if (matches)
                        return true;
                }
                p = p.Parent;
            }
            return false;
        }

        private bool UpdateFilter(CustomEditor editor, string query, bool forceVisible, Dictionary<DropPanel, bool> groupMatchCache)
        {
            bool isVisible = false;

            bool labelMatches = false;
            if (editor.LinkedLabel != null)
            {
                editor.LinkedLabel.SearchText = query;
                if (forceVisible)
                {
                    labelMatches = true;
                }
                else if (!string.IsNullOrEmpty(query))
                {
                    var labelText = editor.LinkedLabel.Text.ToString();
                    if (labelText.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        labelMatches = true;
                    }
                    else if (IsInMatchingGroup(editor.LinkedLabel, query, groupMatchCache))
                    {
                        labelMatches = true;
                    }
                }
            }

            bool isThisEditorVisible = forceVisible || labelMatches;

            bool anyChildVisible = false;
            bool forceChildrenVisible = isThisEditorVisible;

            foreach (var child in editor.ChildrenEditors)
            {
                if (UpdateFilter(child, query, forceChildrenVisible, groupMatchCache))
                {
                    anyChildVisible = true;
                }
            }

            isVisible = isThisEditorVisible || anyChildVisible;

            if (editor.LinkedLabel != null)
            {
                SetLabelAndControlsVisible(editor.LinkedLabel, isVisible);
            }

            if (editor.Style == DisplayStyle.Group && editor.Layout != null && editor.Layout.Control != null)
            {
                editor.Layout.Control.Visible = isVisible;
            }

            return isVisible;
        }

        private void SetLabelAndControlsVisible(PropertyNameLabel label, bool visible)
        {
            label.Visible = visible;
            var container = label.FirstChildControlContainer ?? label.Parent as PropertiesList;
            if (container != null)
            {
                int startIndex = label.FirstChildControlIndex;
                if (startIndex >= 0)
                {
                    int endIndex = container.Children.Count;
                    var labels = container.Element.Labels;
                    int labelIndex = labels.IndexOf(label);
                    if (labelIndex >= 0 && labelIndex < labels.Count - 1)
                    {
                        for (int i = labelIndex + 1; i < labels.Count; i++)
                        {
                            var nextContainer = labels[i].FirstChildControlContainer ?? labels[i].Parent as PropertiesList;
                            if (nextContainer == container)
                            {
                                endIndex = labels[i].FirstChildControlIndex - 1;
                                break;
                            }
                        }
                    }

                    for (int i = startIndex; i < endIndex; i++)
                    {
                        if (i < container.Children.Count)
                        {
                            container.Children[i].Visible = visible;
                        }
                    }
                }
            }
        }

        /// <inheritdoc />
        public override ContainerControl ContainerControl => Panel;
    }
}
