// Copyright (c) Wojciech Figat. All rights reserved.

// Enables global search from all tabs isnetad of per-tab search
#define SEARCH_ALL_TABS

using FlaxEditor.Content;
using FlaxEditor.Content.Settings;
using FlaxEditor.CustomEditors;
using FlaxEditor.GUI;
using FlaxEditor.GUI.Input;
using FlaxEditor.GUI.Tabs;
using FlaxEngine;
using FlaxEngine.GUI;
using System.Collections.Generic;
using System.Linq;

namespace FlaxEditor.Windows.Assets
{
    /// <summary>
    /// Editor window to view/modify <see cref="GameSettings"/> asset (include sub-assets).
    /// </summary>
    public sealed class GameSettingsWindow : AssetEditorWindowBase<JsonAsset>
    {
        private sealed class Page
        {
            public Tab Tab;
            public CustomEditorPresenter Presenter;
            public JsonAsset Asset;
            public object Value;
            public bool Edited;
        }

        private SearchBox _searchBox;
        private readonly Tabs _tabs;
        private readonly ToolStripButton _undoButton;
        private readonly ToolStripButton _redoButton;
        private readonly Undo _undo;
#if SEARCH_ALL_TABS
        private VerticalPanel _searchResultsPanel;
#endif
        private GameSettings _settings;
        private readonly List<Page> _pages = new ();
        private Page _generalPage;
        private int _settingsHash;

        /// <summary>
        /// Gets the instance of the settings asset object that is being edited.
        /// </summary>
        public GameSettings Instance => _settings;

        /// <inheritdoc />
        public GameSettingsWindow(Editor editor, AssetItem item)
        : base(editor, item)
        {
            Icon = editor.Icons.General_Settings;
            var inputOptions = Editor.Options.Options.Input;

            // Undo
            _undo = new Undo();
            _undo.UndoDone += OnUndoRedo;
            _undo.RedoDone += OnUndoRedo;
            _undo.ActionDone += OnUndoRedo;

            // Toolstrip
            _toolstrip.GetButton(Editor.Icons.Generic_Search).Visible = false;
            _undoButton = _toolstrip.AddButton(Editor.Icons.Generic_Undo, _undo.PerformUndo).LinkTooltip("Undo", ref inputOptions.Undo);
            _redoButton = _toolstrip.AddButton(Editor.Icons.Generic_Redo, _undo.PerformRedo).LinkTooltip("Redo", ref inputOptions.Redo);

            // Header panel for search
            CustomEditorsUtil.BuildSearchBar(this, out _searchBox, _toolstrip.Bottom);
            _searchBox.TextChanged += ApplySearchFilter;

            // Pages
            _tabs = new Tabs
            {
                Orientation = Orientation.Vertical,
                AnchorPreset = AnchorPresets.StretchAll,
                Offsets = new Margin(0, 0, _searchBox.Parent.Bottom, 0),
                TabsSize = new Float2(132, 32),
                UseScroll = true,
                Parent = this,
            };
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
#else
            _tabs.SelectedTabChanged += tab => { ApplySearchFilter(); };
#endif

            // Setup input actions
            InputActions.Add(options => options.Undo, _undo.PerformUndo);
            InputActions.Add(options => options.Redo, _undo.PerformRedo);
        }

        /// <inheritdoc />
        public override void Save()
        {
            if (!IsEdited)
                return;
            if (_asset.WaitForLoaded())
                return;

            // Collect modified assets list
            var modifiedAssets = new Dictionary<JsonAsset, object>();
            foreach (var page in _pages)
            {
                if (page.Edited && page.Asset && page.Value != null)
                    modifiedAssets[page.Asset] = page.Value;
            }

            // Save all modified assets
            bool failed = false;
            foreach (var e in modifiedAssets)
            {
                failed |= Editor.SaveJsonAsset(e.Key.Path, e.Value);
            }
            if (failed)
            {
                Editor.LogError("Cannot save asset.");
                return;
            }

            // Remove dirty state
            foreach (var page in _pages)
                page.Edited = false;
            ClearEditedFlag();
        }

        /// <inheritdoc />
        protected override void UpdateToolstrip()
        {
            _undoButton.Enabled = _undo.CanUndo;
            _redoButton.Enabled = _undo.CanRedo;

            base.UpdateToolstrip();
        }

        /// <inheritdoc />
        protected override void OnAssetLoaded()
        {
            _settings = (GameSettings)Asset.Instance;
            _undo.Clear();
            ClearEditedFlag();

            base.OnAssetLoaded();
        }

        /// <inheritdoc />
        public override void Update(float deltaTime)
        {
            base.Update(deltaTime);

            if (_settings != null)
            {
                // Auto rebuild pages when assets structure gets changed
                var hash = GetGameSettingsHash(_settings);
                if (hash != _settingsHash)
                {
                    _settingsHash = hash;
                    SetuPages();
                }

                // Filter-out 'General' tab (hide groups shown on dedicated pages)
                if (_generalPage != null)
                {
                    foreach (var child in _generalPage.Presenter.Panel.Children)
                    {
                        if (child is DropPanel group && (group.HeaderText == "Platform Settings" || group.HeaderText == "Other Settings"))
                            group.Visible = false;
                    }
                }
            }
        }

        /// <inheritdoc />
        public override void OnDestroy()
        {
            if (IsDisposing)
                return;
            _pages.Clear();

            base.OnDestroy();
        }

        private void OnUndoRedo(IUndoAction action)
        {
            foreach (var page in _pages)
            {
                if (page.Tab == _tabs.SelectedTab)
                {
                    page.Edited = true;
                    break;
                }
            }
            MarkAsEdited();
            UpdateToolstrip();
        }

        private void SetuPages()
        {
            _tabs.LockChildrenRecursive();
            var selectedTabText = _tabs.SelectedTab?.Text;

            // Remove old pages
            _tabs.SelectedTabIndex = 0;
            foreach (var page in _pages)
            {
                page.Presenter.Deselect();
                page.Tab.Dispose();
            }
            _pages.Clear();

            // Show all settings in separate pages
            var settings = _settings;
            var icons = Editor.Icons;
            var defaultTint = Utilities.Constants.ColorNavigation;
            var documentTint = Utilities.Constants.ColorBlueGray;
            _generalPage = AddPage("General", _asset, settings, null, icons.General_Settings);
            AddPage("Time", settings.Time, icons.Generic_Clock_Time, defaultTint);
            AddPage("Audio", settings.Audio, icons.Audio_AudioSource);
            AddPage("Layers and Tags", settings.LayersAndTags, icons.Action_Duplicate, defaultTint);
            AddPage("Physics", settings.Physics, icons.Physics_Collider);
            AddPage("Input", settings.Input, icons.UI_Button);
            AddPage("Graphics", settings.Graphics, icons.Lighting_DirectionalLight);
            AddPage("Network", settings.Network, icons.Sky_Sky);
            AddPage("Navigation", settings.Navigation, icons.Navigation_NavMeshAgent);
            AddPage("Localization", settings.Localization, icons.UI_Label);
            AddPage("Cooking", settings.GameCooking, icons.Generic_HammerBox, defaultTint);
            AddPage("Streaming", settings.Streaming, icons.Actor_ActorVolume, defaultTint);
            AddPage("Settings Assets", _asset, settings, "Other Settings", icons.Document, documentTint);
            if (settings.CustomSettings != null)
            {
                foreach (var customSettings in settings.CustomSettings)
                {
                    if (customSettings.Value != null)
                        AddPage("Custom: " + customSettings.Key, customSettings.Value);
                }
            }
            AddPage("Platform Assets", _asset, settings, "Platform Settings", icons.Document, documentTint);
            AddPage("Windows", settings.WindowsPlatform, icons.Platform_Win);
            AddPage("Linux", settings.LinuxPlatform, icons.Platform_Linux);
            AddPage("Mac", settings.MacPlatform, icons.Platform_Mac);
            AddPage("iOS", settings.iOSPlatform, icons.Platform_AppleIos);
            AddPage("Android", settings.AndroidPlatform, icons.Platform_Android);
            AddPage("Web", settings.WebPlatform, icons.Platform_Web);
            AddPage("Xbox Scarlett", settings.XboxScarlettPlatform, icons.Platform_XboxX);
            AddPage("Xbox One", settings.XboxOnePlatform, icons.Platform_XboxOne);
            AddPage("Switch", settings.SwitchPlatform, icons.Platform_Switch);
            AddPage("PlayStation 5", settings.PS5Platform, icons.Platform_PS5);
            AddPage("PlayStation 4", settings.PS4Platform, icons.Platform_PS4);

            // Restore selected tab
            if (!string.IsNullOrEmpty(selectedTabText))
            {
                _tabs.SelectedTab = (_pages.FirstOrDefault(page => page.Tab.Text == selectedTabText) ?? _generalPage).Tab;
            }

            // Refresh UI
            ApplySearchFilter();
            _tabs.UnlockChildrenRecursive();
            _tabs.PerformLayout();
            _tabs.PerformLayout(); // Needed to properly adjust size on start
        }

        private Page AddPage(string name, JsonAsset asset, object instance, string groupFilter = null, SpriteHandle icon = default, uint iconTint = uint.MaxValue)
        {
            if (instance == null)
                return null;
            var tab = _tabs.AddTab(new Tab(name, icon));
            tab.IconTint = Color.FromRGB(iconTint);
            var panel = new Panel(ScrollBars.Vertical)
            {
                AnchorPreset = AnchorPresets.StretchAll,
                Offsets = Margin.Zero,
                Parent = tab,
            };
            var presenter = new CustomEditorPresenter(_undo);
            //CustomEditorsUtil.BuildGroupsBar(this, panel, presenter);
            presenter.Panel.Parent = panel;

            var page = new Page
            {
                Tab = tab,
                Presenter = presenter,
                Asset = asset,
                Value = instance,
            };
#if !SEARCH_ALL_TABS
            presenter.AfterLayout += layout =>
            {
                if (_tabs.SelectedTab == tab)
                    ApplySearchFilter();
            };
#endif
            presenter.Modified += () =>
            {
                page.Edited = true;
                MarkAsEdited();
            };
            presenter.ApplyGroupFilter(groupFilter);
            presenter.Select(instance);
            tab.Tag = page;

            _pages.Add(page);
            return page;
        }

        private Page AddPage(string name, JsonAsset asset, SpriteHandle icon = default, uint iconTint = uint.MaxValue)
        {
            if (!asset)
                return null;
            var instance = asset.Instance;
            return AddPage(name, asset, instance, null, icon, iconTint);
        }

        private void ApplySearchFilter()
        {
            if (IsDisposing)
                return;
#if SEARCH_ALL_TABS
            LockChildrenRecursive();
            bool noSearch = string.IsNullOrEmpty(_searchBox.Text);
            _tabs.Visible = noSearch;
            _searchResultsPanel.Visible = !noSearch;
            foreach (var page in _pages)
            {
                page.Presenter.ApplySearchFilter(_searchBox.Text);
                if (noSearch)
                {
                    // Move properties back to the tab
                    page.Presenter.Panel.AnchorPreset = AnchorPresets.StretchAll;
                    page.Presenter.Panel.Parent = page.Tab.GetChild<Panel>();
                }
                else
                {
                    // Show all presenters stacked together
                    page.Presenter.Panel.AnchorPreset = AnchorPresets.TopLeft;
                    page.Presenter.Panel.Parent = _searchResultsPanel;
                }
            }
            UnlockChildrenRecursive();
            PerformLayout();
#else
            var page = (Page)_tabs.SelectedTab?.Tag;
            page?.Presenter?.ApplySearchFilter(_searchBox.Text);
#endif
        }

        private static int GetGameSettingsHash(GameSettings settings)
        {
            int hash = 17;
            void AddAsset(JsonAsset asset)
            {
                hash = unchecked(hash * 31 + (asset ? asset.ID.GetHashCode() : 0));
            }

            AddAsset(settings.Time);
            AddAsset(settings.Audio);
            AddAsset(settings.LayersAndTags);
            AddAsset(settings.Physics);
            AddAsset(settings.Input);
            AddAsset(settings.Graphics);
            AddAsset(settings.Network);
            AddAsset(settings.Navigation);
            AddAsset(settings.Localization);
            AddAsset(settings.GameCooking);
            AddAsset(settings.Streaming);
            AddAsset(settings.WindowsPlatform);
            AddAsset(settings.LinuxPlatform);
            AddAsset(settings.PS4Platform);
            AddAsset(settings.XboxOnePlatform);
            AddAsset(settings.XboxScarlettPlatform);
            AddAsset(settings.AndroidPlatform);
            AddAsset(settings.SwitchPlatform);
            AddAsset(settings.PS5Platform);
            AddAsset(settings.MacPlatform);
            AddAsset(settings.iOSPlatform);
            AddAsset(settings.WebPlatform);

            if (settings.CustomSettings != null)
            {
                foreach (var customSettings in settings.CustomSettings)
                {
                    hash = unchecked(hash * 31 + customSettings.Key.GetHashCode());
                    AddAsset(customSettings.Value);
                }
            }

            return hash;
        }
    }
}
