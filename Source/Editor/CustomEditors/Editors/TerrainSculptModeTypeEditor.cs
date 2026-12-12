// Copyright (c) Wojciech Figat. All rights reserved.

using FlaxEngine;
using FlaxEditor.GUI.Tabs;
using FlaxEditor.Tools.Terrain;

namespace FlaxEditor.CustomEditors.Dedicated
{
    /// <summary>
    /// Custom editor for <see cref="SculptTerrainGizmoMode.ModeTypes"/>.
    /// </summary>
    public class TerrainSculptModeTypeEditor : CustomEditor
    {
        /// <inheritdoc/>
        public override DisplayStyle Style =>  DisplayStyle.InlineIntoParent;

        private Tabs _tabs;

        private IconTab _sculptTab;
        private IconTab _smoothTab;
        private IconTab _flattenTab;
        private IconTab _noiseTab;
        private IconTab _holesTab;

        /// <inheritdoc/>
        public override void Initialize(LayoutElementsContainer layout)
        {
            var tabSize = 60;
            var icons = Editor.Instance.Icons;

            _tabs = layout.Custom<Tabs>().CustomControl;
            _tabs.Height = tabSize;
            _tabs.TabsSize = new Float2(tabSize);
            _tabs.AutoTabsSize = true;

            _sculptTab = _tabs.AddTab(new IconTab(OnSetSelectedSculpt, "Sculpt", icons.Terrain_Sculpt));
            _smoothTab = _tabs.AddTab(new IconTab(OnSetSelectedSmooth, "Smooth", icons.Terrain_Smooth));
            _flattenTab = _tabs.AddTab(new IconTab(OnSetSelectedFlatten, "Flatten", icons.Terrain_SetHeight));
            _noiseTab = _tabs.AddTab(new IconTab(OnSetSelectedNoise, "Noise", icons.Terrain_Noise));
            _holesTab = _tabs.AddTab(new IconTab(OnSetSelectedHoles, "Holes", icons.Terrain_Hole));

            UpdateSelectedTab();
        }

        private void OnSetSelectedSculpt()
        {
            UpdateSelectedTab();
            SetValue(SculptTerrainGizmoMode.ModeTypes.Sculpt, this);
        }

        private void OnSetSelectedSmooth()
        {
            UpdateSelectedTab();
            SetValue(SculptTerrainGizmoMode.ModeTypes.Smooth, this);
        }

        private void OnSetSelectedFlatten()
        {
            UpdateSelectedTab();
            SetValue(SculptTerrainGizmoMode.ModeTypes.Flatten, this);
        }

        private void OnSetSelectedNoise()
        {
            UpdateSelectedTab();
            SetValue(SculptTerrainGizmoMode.ModeTypes.Noise, this);
        }

        private void OnSetSelectedHoles()
        {
            UpdateSelectedTab();
            SetValue(SculptTerrainGizmoMode.ModeTypes.Holes, this);
        }

        private void UpdateSelectedTab()
        {
            if (Values[0] is SculptTerrainGizmoMode.ModeTypes mode)
            {
                switch (mode)
                {
                    case SculptTerrainGizmoMode.ModeTypes.Sculpt:
                    {
                        _tabs.SelectedTab = _sculptTab;
                        break;
                    }
                    case SculptTerrainGizmoMode.ModeTypes.Smooth:
                    {
                        _tabs.SelectedTab = _smoothTab;
                        break;
                    }
                    case SculptTerrainGizmoMode.ModeTypes.Flatten:
                    {
                        _tabs.SelectedTab = _flattenTab;
                        break;
                    }
                    case SculptTerrainGizmoMode.ModeTypes.Noise:
                    {
                        _tabs.SelectedTab = _noiseTab;
                        break;
                    }
                    case SculptTerrainGizmoMode.ModeTypes.Holes:
                    {
                        _tabs.SelectedTab = _holesTab;
                        break;
                    }
                }
            }
        }
    }
}
