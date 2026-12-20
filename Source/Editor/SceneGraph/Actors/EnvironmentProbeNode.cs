// Copyright (c) Wojciech Figat. All rights reserved.

using FlaxEngine;

namespace FlaxEditor.SceneGraph.Actors
{
    /// <summary>
    /// Scene tree node for <see cref="EnvironmentProbe"/> actor type.
    /// </summary>
    /// <seealso cref="ActorNodeWithIcon" />
    [HideInEditor]
    public sealed class EnvironmentProbeNode : ActorNodeWithIcon
    {
        private static MaterialInstance _previewMaterial;
        private static Model _previewModel;

        /// <inheritdoc />
        public EnvironmentProbeNode(Actor actor)
        : base(actor)
        {
        }

        /// <inheritdoc />
        public override void OnDebugDraw(ViewportDebugDrawData data)
        {
            base.OnDebugDraw(data);

            // Draw debug sphere with chrome material to showcase the probe
            if (_previewMaterial == null)
            {
                var baseMaterial = FlaxEngine.Content.LoadInternal<MaterialBase>("Editor/BasicMaterial");
                _previewMaterial = baseMaterial.CreateVirtualInstance();
                _previewMaterial.SetParameterValue("Metalness", 1.0f);
                _previewMaterial.SetParameterValue("Roughness", 0.0f);
                _previewModel = FlaxEngine.Content.LoadAsyncInternal<Model>("Editor/Primitives/Sphere");
            }
            var transform = new Transform(Actor.Position, Quaternion.Identity, new Float3(0.5f));
            data.DrawModel(_previewModel, _previewMaterial, ref transform);
        }
    }
}
