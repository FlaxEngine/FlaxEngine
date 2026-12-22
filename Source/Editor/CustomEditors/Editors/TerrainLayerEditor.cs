// Copyright (c) Wojciech Figat. All rights reserved.

using System;
using System.Linq;
using FlaxEngine.GUI;
using FlaxEditor.Content.Settings;
using FlaxEditor.CustomEditors.Elements;
using FlaxEditor.GUI;
using FlaxEditor.GUI.ContextMenu;
using FlaxEditor.Windows.Assets;

namespace FlaxEditor.CustomEditors.Editors
{
    /// <summary>
    /// Custom editor for picking terrain layers. Instead of choosing bit mask or layer index it shows a combo box with simple layer picking by name.
    /// </summary>
    public sealed class TerrainLayerEditor : CustomEditor
    {
        private const string AddOrEditOption = "Add or Edit Layers...";
        private ComboBoxElement _element;

        private CustomEditorPresenter _layersAndTagsPresenter;
        private Action<LayoutElementsContainer> _scrollToTerrainLayersHandler;

        /// <inheritdoc />
        public override DisplayStyle Style => DisplayStyle.Inline;

        /// <inheritdoc />
        public override void Initialize(LayoutElementsContainer layout)
        {
            _element = layout.ComboBox();
            _element.ComboBox.SetItems(LayersAndTagsSettings.GetCurrentTerrainLayers());
            _element.ComboBox.AddItem(AddOrEditOption);
            _element.ComboBox.SelectedIndex = (int)Values[0];
            _element.ComboBox.SelectedIndexChanged += OnSelectedIndexChanged;
            _element.ComboBox.PopupShown += OnPopupShown;
        }

        private void OnSelectedIndexChanged(ComboBox comboBox)
        {
            int value = comboBox.SelectedIndex;
            if (value + 1 == comboBox.Items.Count)
            {
                Windows.EditorWindow window = Editor.Instance.ContentEditing.OpenSettings<LayersAndTagsSettings>();
                if (window is JsonAssetWindow jsonAssetWindow)
                {
                    _scrollToTerrainLayersHandler = _ => ScrollToTerrainLayers(jsonAssetWindow);
                    Panel panel = (jsonAssetWindow.Children[2] as Panel);
                    _layersAndTagsPresenter = (panel.Children[1] as CustomEditorPresenter.PresenterPanel).Presenter;
                    _layersAndTagsPresenter.AfterLayout += _scrollToTerrainLayersHandler;
                }
                return;
            }
            if (value == -1)
                value = 0;

            SetValue(value);
        }

        /// <inheritdoc />
        public override void Refresh()
        {
            base.Refresh();

            _element.ComboBox.SelectedIndex = (int)Values[0];
        }

        private void OnPopupShown(ComboBox comboBox)
        {
            var addOrEditOption = (ContextMenuButton)comboBox.Popup.Items.FirstOrDefault(x => x is ContextMenuButton b && b.Text == AddOrEditOption);
            if (addOrEditOption != null)
                addOrEditOption.Icon = Editor.Instance.Icons.General_Settings;
        }

        private void ScrollToTerrainLayers(JsonAssetWindow window)
        {
            _layersAndTagsPresenter.AfterLayout -= _scrollToTerrainLayersHandler;

            var panel = window.Children[2] as Panel;
            CustomEditorPresenter.PresenterPanel presenterPanel = _layersAndTagsPresenter.Panel;
            var terrainLayersGroup = presenterPanel.Children.First(g => g is DropPanel p && p.HeaderText == "Terrain Layers");

            // Call on next update because ui is not fully initialized at this point.
            FlaxEngine.Scripting.InvokeOnUpdate(() => panel.ScrollViewTo(terrainLayersGroup, true));
        }

        /// <inheritdoc />
        protected override void Deinitialize()
        {
            if (_layersAndTagsPresenter != null)
                _layersAndTagsPresenter.AfterLayout -= _scrollToTerrainLayersHandler;

            base.Deinitialize();
        }
    }
}
