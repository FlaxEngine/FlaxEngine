// Copyright (c) Wojciech Figat. All rights reserved.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using FlaxEngine;

namespace FlaxEditor
{
    /// <summary>
    /// The custom data container used during collecting draw data for drawing debug visuals of selected objects.
    /// </summary>
    [HideInEditor]
    public class ViewportDebugDrawData
    {
        private readonly List<IntPtr> _actors;
        private readonly List<DrawData> _draws;
        private MaterialBase _highlightMaterial;
        private readonly List<Float3> _highlightTriangles = new List<Float3>(64);
        private Float3[] _highlightTrianglesSet;
        private int[] _highlightIndicesSet;
        private Model _highlightTrianglesModel;

        internal Span<IntPtr> ActorsPtrs => CollectionsMarshal.AsSpan(_actors);

        internal int ActorsCount => _actors.Count;

        /// <summary>
        /// Initializes a new instance of the <see cref="ViewportDebugDrawData" /> class.
        /// </summary>
        /// <param name="actorsCapacity">The actors capacity.</param>
        public ViewportDebugDrawData(int actorsCapacity = 0)
        {
            _actors = new List<IntPtr>(actorsCapacity);
            _draws = new List<DrawData>(actorsCapacity);
            _highlightMaterial = EditorAssets.Cache.HighlightMaterialInstance;
            _highlightTrianglesModel = FlaxEngine.Content.CreateVirtualAsset<Model>();
        }

        /// <summary>
        /// Adds the specified actor to draw it's debug visuals.
        /// </summary>
        /// <param name="actor">The actor.</param>
        public void Add(Actor actor)
        {
            _actors.Add(FlaxEngine.Object.GetUnmanagedPtr(actor));
        }

        /// <summary>
        /// Highlights the model actor.
        /// </summary>
        /// <param name="actor">The model instance actor.</param>
        /// <param name="entryIndex">Index of the entry to highlight. Value -1 draws all slots.</param>
        public void HighlightModel(ModelInstanceActor actor, int entryIndex = -1)
        {
            if (actor == null)
                return;
            actor.GetLocalToWorldMatrix(out Matrix world);
            _draws.Add(new DrawData
            {
                Target = actor.GetModel(),
                EntryIndex = entryIndex,
                Material = _highlightMaterial,
                WorldMatrix = world,
                Bounds = actor.BoundingSphere,
                SkinnedPose = actor is AnimatedModel animatedModel ? animatedModel.SkinnedMeshBones : new SkinnedMeshBones(),
            });
        }

        /// <summary>
        /// Highlights the actor (models, in hierarchy).
        /// </summary>
        /// <param name="actor">The actor.</param>
        public void HighlightActor(Actor actor)
        {
            if (actor is ModelInstanceActor model)
                HighlightModel(model);
            if (actor != null)
            {
                var count = actor.ChildrenCount;
                for (int i = 0; i < count; i++)
                    HighlightActor(actor.GetChild(i));
            }
        }

        /// <summary>
        /// Highlights the model entry.
        /// </summary>
        /// <param name="model">The model to draw.</param>
        /// <param name="material">The custom material to use for drawing.</param>
        /// <param name="transform">The model transformation (world-space).</param>
        /// <param name="entryIndex">Index of the entry to highlight. Value -1 draws all slots.</param>
        public void DrawModel(ModelBase model, MaterialBase material, ref Transform transform, int entryIndex = -1)
        {
            if (model == null || !model.IsLoaded || material == null)
                return;
            transform.GetWorld(out Matrix world);
            var box = model.GetLOD(0).GetBox(ref world);
            _draws.Add(new DrawData
            {
                Target = model,
                EntryIndex = entryIndex,
                Material = material,
                WorldMatrix = world,
                Bounds = BoundingSphere.FromBox(box),
            });
        }

        /// <summary>
        /// Highlights the brush surface.
        /// </summary>
        /// <param name="surface">The surface.</param>
        public void HighlightBrushSurface(BrushSurface surface)
        {
            if (surface.Brush == null)
                return;
            surface.Brush.GetVertices(surface.Index, out var vertices);
            if (vertices.Length > 0)
            {
                for (int i = 0; i < vertices.Length; i++)
                    _highlightTriangles.Add(vertices[i]);
            }
        }

        /// <summary>
        /// Draws the collected actors via <see cref="DebugDraw"/>.
        /// </summary>
        /// <param name="drawScenes">True if draw all loaded scenes too, otherwise will draw only provided actors.</param>
        public unsafe void DrawActors(bool drawScenes = false)
        {
            fixed (IntPtr* actors = ActorsPtrs)
            {
                DebugDraw.DrawActors(new IntPtr(actors), _actors.Count, drawScenes);
            }
        }

        /// <summary>
        /// Called when task calls <see cref="SceneRenderTask.CollectDrawCalls" /> event.
        /// </summary>
        /// <param name="renderContext">The rendering context.</param>
        public virtual void OnDraw(ref RenderContext renderContext)
        {
            if (_highlightMaterial == null
                || (_draws.Count == 0 && _highlightTriangles.Count == 0)
                || renderContext.View.Pass == DrawPass.Depth
               )
                return;
            Profiler.BeginEvent("ViewportDebugDrawData.OnDraw");

            for (var i = 0; i < _draws.Count; i++)
            {
                var draw = _draws[i];
                if (draw.Target is Model model)
                {
                    // Pick a proper LOD
                    Float3 center = (Float3)(draw.Bounds.Center - renderContext.View.Origin);
                    int lodIndex = RenderTools.ComputeModelLOD(model, ref center, (float)draw.Bounds.Radius, ref renderContext);
                    var lods = model.LODs;
                    if (lods == null || lods.Length < lodIndex || lodIndex < 0)
                        return;
                    var lod = lods[lodIndex];

                    // Draw meshes (specific entry or all)
                    if (draw.EntryIndex == -1)
                    {
                        lod.Draw(ref renderContext, draw.Material, ref draw.WorldMatrix);
                    }
                    else
                    {
                        for (int meshIndex = 0; meshIndex < lod.Meshes.Length; meshIndex++)
                        {
                            if (lod.Meshes[meshIndex].MaterialSlotIndex == draw.EntryIndex)
                                lod.Meshes[meshIndex].Draw(ref renderContext, draw.Material, ref draw.WorldMatrix);
                        }
                    }
                }
                else if (draw.Target is SkinnedModel skinnedModel)
                {
                    // Pick a proper LOD
                    Float3 center = (Float3)(draw.Bounds.Center - renderContext.View.Origin);
                    int lodIndex = RenderTools.ComputeModelLOD(skinnedModel, ref center, (float)draw.Bounds.Radius, ref renderContext);
                    var lods = skinnedModel.LODs;
                    if (lods == null || lods.Length < lodIndex || lodIndex < 0)
                        continue;
                    var lod = lods[lodIndex];

                    // Draw meshes (specific entry or all)
                    if (draw.EntryIndex == -1)
                    {
                        lod.Draw(ref renderContext, draw.SkinnedPose, draw.Material, ref draw.WorldMatrix);
                    }
                    else
                    {
                        for (int meshIndex = 0; meshIndex < lod.Meshes.Length; meshIndex++)
                        {
                            if (lod.Meshes[meshIndex].MaterialSlotIndex == draw.EntryIndex)
                            {
                                lod.Meshes[meshIndex].Draw(ref renderContext, draw.SkinnedPose, draw.Material, ref draw.WorldMatrix);
                            }
                        }
                    }
                }
            }

            if (_highlightTriangles.Count > 0)
            {
                var mesh = _highlightTrianglesModel.LODs[0].Meshes[0];
                if (!Utils.ArraysEqual(_highlightTrianglesSet, _highlightTriangles))
                {
                    _highlightIndicesSet = new int[_highlightTriangles.Count];
                    for (int i = 0; i < _highlightIndicesSet.Length; i++)
                        _highlightIndicesSet[i] = i;
                    _highlightTrianglesSet = _highlightTriangles.ToArray();
                    mesh.UpdateMesh(_highlightTrianglesSet, _highlightIndicesSet);
                }

                var world = Matrix.Identity;
                mesh.Draw(ref renderContext, _highlightMaterial, ref world);
            }

            Profiler.EndEvent();
        }

        /// <summary>
        /// Clears this data collector.
        /// </summary>
        public virtual void Clear()
        {
            _actors.Clear();
            _draws.Clear();
            _highlightTriangles.Clear();
        }

        /// <summary>
        /// Releases unmanaged and - optionally - managed resources.
        /// </summary>
        public virtual void Dispose()
        {
            Clear();
            _highlightMaterial = null;
            FlaxEngine.Object.Destroy(ref _highlightTrianglesModel);
        }

        private struct DrawData
        {
            public object Target;
            public int EntryIndex;
            public MaterialBase Material;
            public Matrix WorldMatrix;
            public BoundingSphere Bounds;
            public SkinnedMeshBones SkinnedPose;
        }
    }
}
