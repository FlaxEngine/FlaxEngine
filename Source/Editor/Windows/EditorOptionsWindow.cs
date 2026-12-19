// Copyright (c) Wojciech Figat. All rights reserved.

// Enables global search from all tabs isnetad of per-tab search
#define SEARCH_ALL_TABS

using System;
using System.Collections.Generic;
using FlaxEditor.CustomEditors;
using FlaxEditor.GUI;
using FlaxEditor.GUI.Input;
using FlaxEditor.GUI.Tabs;
using FlaxEditor.Options;
using FlaxEngine;
using FlaxEngine.GUI;
using FlaxEngine.Json;
using FlaxEngine.Utilities;

namespace FlaxEditor.Windows
{
    /// <summary>
    /// Editor window for changing the options.
    /// </summary>
    /// <seealso cref="FlaxEditor.Windows.EditorWindow" />
    public sealed class EditorOptionsWindow : EditorWindow
    {
        private bool _isDataDirty;
        private Tabs _tabs;
        private EditorOptions _options;
        private ToolStripButton _saveButton;
        private readonly Undo _undo;
        private readonly List<Tab> _customTabs = new List<Tab>();
        private SearchBox _searchBox;
#if SEARCH_ALL_TABS
        private List<KeyValuePair<Tab, CustomEditorPresenter>> _presenters = new();
        private VerticalPanel _searchResultsPanel;
#endif

        /// <summary>
        /// The current search field text.
        /// </summary>
        public string SearchText
        {
            get => _searchBox.Text;
            set => _searchBox.Text = value;
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="EditorOptionsWindow"/> class.
        /// </summary>
        /// <param name="editor">The editor.</param>
        public EditorOptionsWindow(Editor editor)
        : base(editor, true, ScrollBars.None)
        {
            Title = "Editor Options";
            Icon = editor.Icons.General_Settings;

            // Undo
            _undo = new Undo();
            _undo.UndoDone += OnUndoRedo;
            _undo.RedoDone += OnUndoRedo;
            _undo.ActionDone += OnUndoRedo;

            var toolstrip = new ToolStrip
            {
                Parent = this
            };
            _saveButton = (ToolStripButton)toolstrip.AddButton(editor.Icons.Generic_Save, SaveData).LinkTooltip("Save.");
            _saveButton.Enabled = false;

            // Header panel for search
            CustomEditorsUtil.BuildSearchBar(this, out _searchBox, toolstrip.Bottom);
            _searchBox.TextChanged += ApplySearchFilter;

            _tabs = new Tabs
            {
                Orientation = Orientation.Vertical,
                AnchorPreset = AnchorPresets.StretchAll,
                Offsets = new Margin(0, 0, _searchBox.Parent.Bottom, 0),
                TabsSize = new Float2(120, 32),
                UseScroll = true,
                Parent = this
            };
#if !SEARCH_ALL_TABS
            _tabs.SelectedTabChanged += OnSelectedTabChanged;
#endif

#if SEARCH_ALL_TABS
            var searchResultsScrollPanel = new Panel(ScrollBars.Vertical)
            {
                AnchorPreset = AnchorPresets.StretchAll,
                Offsets = _tabs.Offsets,
                Parent = this
            };
            _searchResultsPanel = new VerticalPanel
            {
                AnchorPreset = AnchorPresets.HorizontalStretchTop,
                Offsets = Margin.Zero,
                Pivot = Float2.Zero,
                IsScrollable = true,
                AutoSize = true,
                Spacing = Utilities.Constants.UIMargin,
                Parent = searchResultsScrollPanel,
            };
#endif

            CreateTab("General", () => _options.General);
            CreateTab("Interface", () => _options.Interface);
            CreateTab("Input", () => _options.Input);
            CreateTab("Viewport", () => _options.Viewport);
            CreateTab("Visual", () => _options.Visual);
            CreateTab("Source Code", () => _options.SourceCode);
            CreateTab("Theme", () => _options.Theme);
            
            // Setup input actions
            InputActions.Add(options => options.Undo, _undo.PerformUndo);
            InputActions.Add(options => options.Redo, _undo.PerformRedo);
            InputActions.Add(options => options.Save, SaveData);

            _tabs.SelectedTabIndex = 0;
        }
        
        private void OnUndoRedo(IUndoAction action)
        {
            MarkAsEdited();
        }

        private Tab CreateTab(string name, Func<object> getValue)
        {
            var tab = _tabs.AddTab(new Tab(name));

            var panel = new Panel(ScrollBars.Vertical)
            {
                AnchorPreset = AnchorPresets.StretchAll,
                Offsets = Margin.Zero,
                Parent = tab
            };

            var settings = new CustomEditorPresenter(_undo);
            settings.Panel.Parent = panel;
            settings.Panel.Tag = getValue;
            settings.Modified += MarkAsEdited;
#if SEARCH_ALL_TABS
            _presenters.Add(new KeyValuePair<Tab, CustomEditorPresenter>(tab, settings));
#else
            settings.AfterLayout += layout =>
            {
                if (_tabs.SelectedTab == tab)
                {
                    ApplySearchFilter();
                }
            };
#endif

            return tab;
        }

        private void MarkAsEdited()
        {
            if (!_isDataDirty)
            {
                _saveButton.Enabled = true;
                _isDataDirty = true;
                if (!Title.EndsWith('*'))
                    Title += "*";
            }
        }

        private void ClearDirtyFlag()
        {
            if (_isDataDirty)
            {
                _saveButton.Enabled = false;
                _isDataDirty = false;
                if (Title.EndsWith('*'))
                    Title = Title.Remove(Title.Length - 1);
            }
        }

        /// <summary>
        /// Load the editor options data.
        /// </summary>
        private void GatherData()
        {
            // Clone options (edit cloned version, not the current ones)
            _options = Editor.Options.Options.DeepClone();

            // Refresh tabs
            foreach (var c in _tabs.Children)
            {
                if (c is Tab tab)
                {
                    var panel = tab.GetChild<Panel>();
                    var settingsPanel = panel.GetChild<CustomEditorPresenter.PresenterPanel>();
                    if (settingsPanel == null)
                        continue;
                    var getValue = (Func<object>)settingsPanel.Tag;
                    var settings = settingsPanel.Presenter;
                    settings.Select(getValue());
                }
            }

            ClearDirtyFlag();
        }

        /// <summary>
        /// Saves the editor options data.
        /// </summary>
        private void SaveData()
        {
            if (_options == null || !_isDataDirty)
                return;

            // Flush custom settings
            foreach (var tab in _customTabs)
            {
                var name = tab.Text;

                var panel = tab.GetChild<Panel>();
                var settingsPanel = panel.GetChild<CustomEditorPresenter.PresenterPanel>();
                var settings = settingsPanel.Presenter;

                _options.CustomSettings[name] = JsonSerializer.Serialize(settings.Selection[0], typeof(object));
            }

            Editor.Options.Apply(_options);

            GatherData();
        }

        private void SetupCustomTabs()
        {
            // Remove old tabs
            foreach (var tab in _customTabs)
            {
                var panel = tab.GetChild<Panel>();
                var settingsPanel = panel.GetChild<CustomEditorPresenter.PresenterPanel>();
                var settings = settingsPanel.Presenter;
                settings.Deselect();

                tab.Dispose();
            }
            _customTabs.Clear();

            // Add new tabs
            foreach (var e in Editor.Options.CustomSettings)
            {
                var name = e.Key;

                // Ensure to have options object for that settings type
                if (!_options.CustomSettings.ContainsKey(name))
                    _options.CustomSettings.Add(name, JsonSerializer.Serialize(e.Value(), typeof(object)));

                // Create tab
                var tab = CreateTab(name, () => JsonSerializer.Deserialize(_options.CustomSettings[name]));
                tab.UnlockChildrenRecursive();
                _customTabs.Add(tab);

                // Update value
                var settingsPanel = tab.GetChild<Panel>().GetChild<CustomEditorPresenter.PresenterPanel>();
                try
                {
                    var value = JsonSerializer.Deserialize(_options.CustomSettings[name]);
                    settingsPanel.Presenter.Select(value);
                }
                catch (Exception ex)
                {
                    Editor.LogWarning(ex);
                    _customTabs.Remove(tab);
                    tab.Dispose();
                }
            }
            if (_customTabs.Count != 0)
                _tabs.PerformLayout();
        }

        /// <inheritdoc />
        public override void OnInit()
        {
            // Add custom settings tabs
            SetupCustomTabs();

            // Register for custom settings changes
            Editor.Options.CustomSettingsChanged += SetupCustomTabs;

            // Update UI
            GatherData();
        }

        /// <inheritdoc />
        public override void OnDestroy()
        {
            _customTabs.Clear();
            _tabs = null;
            _saveButton = null;

            base.OnDestroy();
        }

        /// <inheritdoc />
        protected override void OnShow()
        {
            if (!_isDataDirty)
            {
                // Refresh the data, skip when data is modified during window docking
                GatherData();
            }

            base.OnShow();
        }

        /// <inheritdoc />
        protected override bool OnClosing(ClosingReason reason)
        {
            // Block closing only on user events
            if (reason == ClosingReason.User)
            {
                // Check if asset has been edited and not saved (and still has linked item)
                if (_isDataDirty && _options != null)
                {
                    // Ask user for further action
                    var result = MessageBox.Show(
                                                 "Editor options have been edited. Save before closing?",
                                                 "Save before closing?",
                                                 MessageBoxButtons.YesNoCancel
                                                );
                    if (result == DialogResult.OK || result == DialogResult.Yes)
                    {
                        // Save and close
                        SaveData();
                    }
                    else if (result == DialogResult.Cancel || result == DialogResult.Abort)
                    {
                        // Cancel closing
                        return true;
                    }
                }
            }

            return base.OnClosing(reason);
        }

#if !SEARCH_ALL_TABS
        private void OnSelectedTabChanged(Tabs tabs)
        {
            if (IsDisposing)
                return;
            ApplySearchFilter();
        }

        private CustomEditorPresenter GetTabPresenter(Tab tab)
        {
            if (tab == null)
                return null;
            var panel = tab.GetChild<Panel>();
            var settingsPanel = panel?.GetChild<CustomEditorPresenter.PresenterPanel>();
            return settingsPanel?.Presenter;
        }
#endif

        private void ApplySearchFilter()
        {
#if SEARCH_ALL_TABS
            LockChildrenRecursive();
            bool noSearch = string.IsNullOrEmpty(_searchBox.Text);
            _tabs.Visible = noSearch;
            _searchResultsPanel.Visible = !noSearch;
            foreach (var e in _presenters)
            {
                e.Value.ApplySearchFilter(_searchBox.Text);
                if (noSearch)
                {
                    // Move properties back to the tab
                    e.Value.Panel.AnchorPreset = AnchorPresets.StretchAll;
                    e.Value.Panel.Parent = e.Key.GetChild<Panel>();
                }
                else
                {
                    // Show all presenters stacked together
                    e.Value.Panel.AnchorPreset = AnchorPresets.TopLeft;
                    e.Value.Panel.Parent = _searchResultsPanel;
                }
            }
            UnlockChildrenRecursive();
            PerformLayout();
#else
            var presenter = GetTabPresenter(_tabs.SelectedTab);
            presenter?.ApplySearchFilter(_searchBox.Text);
#endif
        }
    }
}
