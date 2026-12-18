// Copyright (c) Wojciech Figat. All rights reserved.

using System.Reflection;
using FlaxEngine;

#pragma warning disable 1591

namespace FlaxEditor
{
    /// <summary>
    /// The editor icons atlas. Cached internally to improve performance.
    /// </summary>
    [HideInEditor]
    public sealed class EditorIcons
    {
        public SpriteHandle Playback_Solo;
        public SpriteHandle Playback_Render;
        public SpriteHandle Playback_StepBackward;
        public SpriteHandle Playback_StepForward;
        public SpriteHandle Playback_Stop;
        public SpriteHandle Playback_Keyframe;
        public SpriteHandle Playback_KeyframeAdd;
        public SpriteHandle Playback_Mute;
        public SpriteHandle Playback_NextKey;
        public SpriteHandle Playback_Pause;
        public SpriteHandle Playback_Play;
        public SpriteHandle Playback_PreviousKey;
        public SpriteHandle Playback_Record;
        public SpriteHandle Playback_Remove;
        public SpriteHandle Generic_Write;
        public SpriteHandle Profiler_FilterTime;
        public SpriteHandle Terrain_Accent;
        public SpriteHandle Terrain_Hole;
        public SpriteHandle Terrain_Noise;
        public SpriteHandle Terrain_Sculpt;
        public SpriteHandle Terrain_SetHeight;
        public SpriteHandle Terrain_Smooth;
        public SpriteHandle Action_AddActor;
        public SpriteHandle Action_Duplicate;
        public SpriteHandle Generic_Add;
        public SpriteHandle Generic_Backward;
        public SpriteHandle Generic_Brush;
        public SpriteHandle Generic_Clock_Time;
        public SpriteHandle Generic_Clock_Timer;
        public SpriteHandle Generic_Cook;
        public SpriteHandle Generic_Down;
        public SpriteHandle Generic_Forward;
        public SpriteHandle Generic_Grass_Instancing;
        public SpriteHandle Generic_Hammer;
        public SpriteHandle Generic_HammerBox;
        public SpriteHandle Generic_HammerGrid;
        public SpriteHandle Generic_HammerGridPersp;
        public SpriteHandle Generic_Manual;
        public SpriteHandle Generic_Move;
        public SpriteHandle Generic_OpenFolder;
        public SpriteHandle Generic_Package_Export;
        public SpriteHandle Generic_PinAsset;
        public SpriteHandle Generic_Redo;
        public SpriteHandle Generic_RefreshRotate;
        public SpriteHandle Generic_Remove;
        public SpriteHandle Generic_Rotate2;
        public SpriteHandle Generic_Save;
        public SpriteHandle Generic_Scale;
        public SpriteHandle Generic_Search;
        public SpriteHandle Generic_Undo;
        public SpriteHandle Generic_Up;
        public SpriteHandle Volume_FogVolume;
        public SpriteHandle Volume_PostFX;
        public SpriteHandle Volume_VolumeEmpty;
        public SpriteHandle Actor_Actor;
        public SpriteHandle Actor_ActorVolume;
        public SpriteHandle Actor_Brackets_Scripts;
        public SpriteHandle Actor_GridEnv;
        public SpriteHandle Actor_GridEnvFlat;
        public SpriteHandle Actor_Model;
        public SpriteHandle Actor_Prefab;
        public SpriteHandle Actor_SkinnedModel;
        public SpriteHandle Actor_Transform;
        public SpriteHandle Audio_AudioListener;
        public SpriteHandle Audio_AudioSource;
        public SpriteHandle Audio_Listener;
        public SpriteHandle Audio_No_Sound;
        public SpriteHandle Audio_Sound;
        public SpriteHandle Lighting_White_DirectionalLight;
        public SpriteHandle Lighting_White_EnvironmentLight;
        public SpriteHandle Lighting_White_PointLight;
        public SpriteHandle Lighting_White_SpotLight;
        public SpriteHandle Lighting_DirectionalLight;
        public SpriteHandle Lighting_EnvironmentLight;
        public SpriteHandle Lighting_PointLight;
        public SpriteHandle Lighting_ReflectionProbe;
        public SpriteHandle Lighting_SpotLight;
        public SpriteHandle Misc_MovieReel;
        public SpriteHandle Misc_Spline;
        public SpriteHandle Misc_Timeline;
        public SpriteHandle Navigation_Landmark;
        public SpriteHandle Navigation_NavMesh;
        public SpriteHandle Navigation_NavMeshAgent;
        public SpriteHandle Navigation_NavMeshLink;
        public SpriteHandle Navigation_NavMeshModifier;
        public SpriteHandle Physics_Bone;
        public SpriteHandle Physics_Collider;
        public SpriteHandle Physics_FragileBox;
        public SpriteHandle Physics_FragileGlass;
        public SpriteHandle Physics_MeshCollider;
        public SpriteHandle Post_PostFX;
        public SpriteHandle Rendering_Camera;
        public SpriteHandle Rendering_Decals;
        public SpriteHandle Rendering_ParticleFX;
        public SpriteHandle Rendering_VideoPlayer;
        public SpriteHandle Sky_HeightFog;
        public SpriteHandle Sky_Sky;
        public SpriteHandle Sky_Skybox;
        public SpriteHandle Terrain_TerrainActor;
        public SpriteHandle UI_Button;
        public SpriteHandle UI_Canvas;
        public SpriteHandle UI_Dropdown;
        public SpriteHandle UI_Grid;
        public SpriteHandle UI_Horizontal;
        public SpriteHandle UI_Image;
        public SpriteHandle UI_Label;
        public SpriteHandle UI_ProgressBar;
        public SpriteHandle UI_Slider;
        public SpriteHandle UI_TextField;
        public SpriteHandle UI_Vertical;
        public SpriteHandle Volume_AmbianceVolume;
        public SpriteHandle Platform_XboxX;
        public SpriteHandle Platform_Android;
        public SpriteHandle Platform_Apple;
        public SpriteHandle Platform_AppleIos;
        public SpriteHandle Platform_Mac;
        public SpriteHandle Platform_PS4;
        public SpriteHandle Platform_PS5;
        public SpriteHandle Platform_Switch;
        public SpriteHandle Platform_Win;
        public SpriteHandle Platform_XboxOne;
        public SpriteHandle Platform_Web;
        public SpriteHandle Generic_Import;
        public SpriteHandle Generic_SkipFrame;
        public SpriteHandle Generic_ShipIt;
        public SpriteHandle Generic_Play;
        public SpriteHandle Generic_Pause;
        public SpriteHandle Generic_Docs;
        public SpriteHandle Generic_CenterView;
        public SpriteHandle Generic_Build;
        public SpriteHandle Generic_Stop;
        public SpriteHandle General_Help;
        public SpriteHandle General_OutputLog;
        public SpriteHandle General_Profiler;
        public SpriteHandle General_Scene;
        public SpriteHandle General_Settings;
        public SpriteHandle General_Timeline;
        public SpriteHandle General_Actor;
        public SpriteHandle General_Browser;
        public SpriteHandle General_Content_Empty;
        public SpriteHandle General_Content;
        public SpriteHandle General_ContentOpen;
        public SpriteHandle General_ContentOpenFull;
        public SpriteHandle General_Cooker;
        public SpriteHandle General_DebugLog;
        public SpriteHandle General_Filter;
        public SpriteHandle Generic_Cross;
        public SpriteHandle General_Link;
        public SpriteHandle General_LinkBroken;
        public SpriteHandle General_Tick;
        public SpriteHandle General_Error;
        public SpriteHandle General_Info;
        public SpriteHandle General_WindowDrag;
        public SpriteHandle Generic_Globe;
        public SpriteHandle Spline_Aligned;
        public SpriteHandle Warning64;
        public SpriteHandle Spline_Smooth;
        public SpriteHandle Spline_Linear;
        public SpriteHandle Spline_Free;
        public SpriteHandle Generic_DragBar;
        public SpriteHandle Transform_Rotate;
        public SpriteHandle Transform_Scale;
        public SpriteHandle Transform_Translate;
        public SpriteHandle Transform_ScaleSnap;
        public SpriteHandle Transform_Grid;
        public SpriteHandle Transform_RotateSnap;
        public SpriteHandle Transform_ScaleSingle;
        public SpriteHandle Visject_BoneSolid;
        public SpriteHandle Visject_Bone;
        public SpriteHandle Generic_Code;
        public SpriteHandle General_ChevronRight;
        public SpriteHandle General_ChevronDown;
        public SpriteHandle Visject_Arrow;
        public SpriteHandle Visject_ArrowSolid;
        public SpriteHandle Visject_Dot;
        public SpriteHandle Visject_DotSolid;
        public SpriteHandle Generic_Toolbox;
        public SpriteHandle FlaxLogo;
        public SpriteHandle AssetShadow;
        public SpriteHandle Document_Scene;
        public SpriteHandle Document_Json;
        public SpriteHandle Document;
        public SpriteHandle Document_Cpp;
        public SpriteHandle Document_CSharp;
        public SpriteHandle Platform_Linux;
        public SpriteHandle Files_CodePackage;
        public SpriteHandle Files_Folder;
        public SpriteHandle Files_Module;
        public SpriteHandle Files_Animation;
        public SpriteHandle Files_AnimGraph;
        public SpriteHandle Files_Mask;
        public SpriteHandle File_Function;
        public SpriteHandle Visject_Bar;
        public SpriteHandle Misc_NoSelection;
        public SpriteHandle Misc_Selection;

        // To add new icon:
        // 1) Import texture to 'Content\Editor\Icons' folder
        // 2) Add to 'EditorIcons' atlas
        // 3) Save atlas
        // 4) Click 'Export Editor Icons Binding'
        // 5) New icons will appear here, ready to be used in code

        internal EditorIcons()
        {
            // Load atlas
            var atlas = FlaxEngine.Content.LoadInternal<SpriteAtlas>(EditorAssets.IconsAtlas);
            if (atlas == null)
            {
                Editor.LogError("Failed to load editor icons atlas.");
                return;
            }

            // Cache icons
            var fields = GetType().GetFields(BindingFlags.Instance | BindingFlags.Public);
            for (int i = 0; i < fields.Length; i++)
            {
                var field = fields[i];
                var sprite = new SpriteHandle(atlas, i);
#if BUILD_DEBUG
                if (!sprite.IsValid)
                    Editor.LogWarning($"Failed to load sprite icon \'{field.Name}\'.");
#endif
                field.SetValue(this, sprite);
            }
        }
    }
}
