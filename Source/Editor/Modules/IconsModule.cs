// Copyright (c) Wojciech Figat. All rights reserved.

using FlaxEngine;
using System.Collections.Generic;
using System.Reflection;

namespace FlaxEditor.Modules
{
    /// <summary>
    /// Icons loading and handling module. Contains editor icons atlas (cached internally to improve performance).
    /// </summary>
    /// <seealso cref="FlaxEditor.Modules.EditorModule" />
    public sealed partial class IconsModule : EditorModule
    {
        private Dictionary<string, SpriteHandle> _icons;

        internal IconsModule(Editor editor)
        : base(editor)
        {
            InitOrder = -100; // Before Content/UI modules

            // Load atlas
            var atlas = FlaxEngine.Content.LoadInternal<SpriteAtlas>(EditorAssets.IconsAtlas);
            if (atlas == null)
            {
                Editor.LogError("Failed to load editor icons atlas.");
                return;
            }

            // Cache icons
            var fields = GetType().GetFields(BindingFlags.Instance | BindingFlags.Public);
            var sprite = new SpriteHandle(atlas, 0);
            for (int i = 0; i < fields.Length; i++)
            {
                var field = fields[i];
                if (field.FieldType != typeof(SpriteHandle))
                    continue;
#if BUILD_DEBUG
                if (!sprite.IsValid)
                    Editor.LogWarning($"Failed to load sprite icon \'{field.Name}\'.");
#endif
                field.SetValue(this, sprite);
                sprite.Index++;
            }
        }

        /// <summary>
        /// Gets icon for a specific name (key).
        /// </summary>
        /// <param name="name">Name of the icon.</param>
        /// <returns>Sprite with icon or empty if not found.</returns>
        public SpriteHandle GetIcon(string name)
        {
            _icons.TryGetValue(name, out var sprite);
            return sprite;
        }

        /// <summary>
        /// Adds an icon to the storage.
        /// </summary>
        /// <param name="name">Icon name.</param>
        /// <param name="sprite">Icon sprite.</param>
        public void AddIcon(string name, SpriteHandle sprite)
        {
            _icons[name] = sprite;
        }

        /// <inheritdoc />
        public override void OnInit()
        {
            // Register common icons
            _icons = new Dictionary<string, SpriteHandle>();
            _icons.EnsureCapacity(100);
            _icons.Add("General", Actor_Actor);
            _icons.Add("Transform", Actor_Transform);
            _icons.Add("Scripts", Actor_Brackets_Scripts);
            _icons.Add("Light", Lighting_PointLight);
            _icons.Add("Shadow", Lighting_White_DirectionalLight);
            _icons.Add("Volumetric Fog", Sky_HeightFog);
            _icons.Add("PostFx Volume", Volume_PostFX);
            _icons.Add("Environment Probe", Lighting_ReflectionProbe);
            _icons.Add("Camera", Rendering_Camera);
            _icons.Add("Sky", Sky_Sky);
            _icons.Add("Skybox", Sky_Skybox);
            _icons.Add("Decal", Rendering_Decals);
            _icons.Add("Exponential Height Fog", Sky_HeightFog);
            _icons.Add("Model", Actor_Model);
            _icons.Add("Skeleton", Actor_SkinnedModel);
            _icons.Add("Bone Socket", Physics_Bone);
            _icons.Add("Particle Effect", Rendering_ParticleFX);
            _icons.Add("Audio Source", Audio_AudioSource);
            _icons.Add("Nav Link", Navigation_NavMeshLink);
            _icons.Add("Collider", Physics_Collider);
            _icons.Add("Ragdoll", Physics_Bone);
            _icons.Add("Rigid Body", Physics_Bone);
            _icons.Add("Character Controller", Navigation_Landmark);
            _icons.Add("Joint", Physics_Bone);
            _icons.Add("Box Volume", Volume_VolumeEmpty);
            _icons.Add("Nav Modifier", Navigation_NavMeshModifier);
            _icons.Add("Nav Mesh", Navigation_NavMesh);
            _icons.Add("Spline", Misc_Spline);
            _icons.Add("Video Player", Rendering_VideoPlayer);
            _icons.Add("Scene Animation", Misc_MovieReel);
            _icons.Add("Text", UI_Label);
            _icons.Add("Control", UI_Button);
            _icons.Add("Terrain", Actor_GridEnvFlat);
            _icons.Add("Info", Generic_Manual);
        }
    }
}
