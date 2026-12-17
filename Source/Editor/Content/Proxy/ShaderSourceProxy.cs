// Copyright (c) Wojciech Figat. All rights reserved.

using System;
using System.IO;
using System.Text;
using FlaxEditor.Content.Settings;
using FlaxEditor.Windows;
using FlaxEngine;

namespace FlaxEditor.Content
{
    /// <summary>
    /// Base class for shader source files.
    /// </summary>
    public abstract class ShaderBaseProxy : ContentProxy
    {
        /// <inheritdoc />
        public override bool CanCreate(ContentFolder targetLocation)
        {
            // Allow to create shaders only under '<root>/Source/Shaders' directory and it's sub-dirs
            var prevTargetLocation = targetLocation;
            while (targetLocation.ParentFolder?.ParentFolder != null)
            {
                prevTargetLocation = targetLocation;
                targetLocation = targetLocation.ParentFolder;
            }
            return targetLocation.ShortName == "Source" && prevTargetLocation.ShortName == "Shaders";
        }

        /// <inheritdoc />
        public override EditorWindow Open(Editor editor, ContentItem item)
        {
            Editor.Instance.CodeEditing.OpenFile(item.Path);
            return null;
        }
    }

    /// <summary>
    /// Context proxy object for shader source files (represented by <see cref="ShaderSourceItem"/>).
    /// </summary>
    /// <seealso cref="FlaxEditor.Content.ContentProxy" />
    [ContentContextMenu("New/Shader Source (.shader)")]
    public class ShaderSourceProxy : ShaderBaseProxy
    {
        /// <inheritdoc />
        public override void Create(string outputPath, object arg)
        {
            // Load template
            var shaderTemplate = File.ReadAllText(StringUtils.CombinePaths(Globals.EngineContentFolder, "Editor/Scripting/ShaderTemplate.shader"));

            // Format
            var gameSettings = GameSettings.Load();
            var copyrightComment = string.IsNullOrEmpty(gameSettings.CopyrightNotice) ? string.Empty : string.Format("// {0}{1}{1}", gameSettings.CopyrightNotice, Environment.NewLine);
            shaderTemplate = shaderTemplate.Replace("%copyright%", copyrightComment);

            // Save
            File.WriteAllText(outputPath, shaderTemplate, Encoding.UTF8);
        }

        /// <inheritdoc />
        public override Color AccentColor => Color.FromRGB(0x7542f5);

        /// <inheritdoc />
        public override string FileExtension => "shader";

        /// <inheritdoc />
        public override string Name => "Shader Source";

        /// <inheritdoc />
        public override bool IsProxyFor(ContentItem item)
        {
            return item is ShaderSourceItem;
        }
    }

    /// <summary>
    /// Context proxy object for shader header files.
    /// </summary>
    /// <seealso cref="FlaxEditor.Content.ContentProxy" />
    [ContentContextMenu("New/Shader Header (.hlsl)")]
    public class ShaderHeaderProxy : ShaderBaseProxy
    {
        /// <inheritdoc />
        public override void Create(string outputPath, object arg)
        {
            File.WriteAllText(outputPath, "\n", Encoding.UTF8);
        }

        /// <inheritdoc />
        public override Color AccentColor => Color.FromRGB(0x2545a5);

        /// <inheritdoc />
        public override string FileExtension => "hlsl";

        /// <inheritdoc />
        public override string Name => "Shader Header";

        /// <inheritdoc />
        public override bool IsProxyFor(ContentItem item)
        {
            return false;
        }
    }

    /// <summary>
    /// Context proxy object for the custom material shader source code template of every material domain (an HLSL file that lists all of the material shader hooks).
    /// </summary>
    /// <seealso cref="FlaxEditor.Content.ContentProxy" />
    [ContentContextMenu("New/HLSL Material Template/All Material Domains")]
    public class MaterialShaderTemplateProxy : ShaderBaseProxy
    {
        /// <inheritdoc />
        public override void Create(string outputPath, object arg)
        {
            // Create the file with all of the material shader hooks (as comments)
            FlaxEngine.Material.CreateShaderHooksTemplate(outputPath);
        }

        /// <inheritdoc />
        public override Color AccentColor => Color.FromRGB(0x2545a5);

        /// <inheritdoc />
        public override string FileExtension => "hlsl";

        /// <inheritdoc />
        public override string Name => "HLSL Material Template";

        /// <inheritdoc />
        public override string NewItemName => "MaterialHooks";

        /// <inheritdoc />
        public override bool IsProxyFor(ContentItem item)
        {
            return false;
        }
    }

    /// <summary>
    /// Base class for the context proxy objects of the custom material shader source code template of a single material domain (an HLSL file that lists the material shader hooks of that domain).
    /// </summary>
    /// <seealso cref="FlaxEditor.Content.ContentProxy" />
    public abstract class MaterialShaderHooksTemplateProxy : ShaderBaseProxy
    {
        /// <summary>
        /// The material domain that the created hooks template documents.
        /// </summary>
        protected abstract MaterialDomain Domain
        {
            get;
        }

        /// <inheritdoc />
        public override void Create(string outputPath, object arg)
        {
            // Create the file with the material shader hooks of this material domain (as comments)
            FlaxEngine.Material.CreateShaderSourceTemplate(outputPath, Domain);
        }

        /// <inheritdoc />
        public override Color AccentColor => Color.FromRGB(0x2545a5);

        /// <inheritdoc />
        public override string FileExtension => "hlsl";

        /// <inheritdoc />
        public override string Name => string.Format("HLSL Material Template ({0})", Domain);

        /// <inheritdoc />
        public override string NewItemName => string.Format("MaterialHooks_{0}", Domain);

        /// <inheritdoc />
        public override bool IsProxyFor(ContentItem item)
        {
            return false;
        }
    }

    /// <summary>
    /// Context proxy object for the custom material shader source code template of the surface materials domain.
    /// </summary>
    /// <seealso cref="FlaxEditor.Content.MaterialShaderHooksTemplateProxy" />
    [ContentContextMenu("New/HLSL Material Template/Surface")]
    public class MaterialShaderHooksTemplateSurfaceProxy : MaterialShaderHooksTemplateProxy
    {
        /// <inheritdoc />
        protected override MaterialDomain Domain => MaterialDomain.Surface;
    }

    /// <summary>
    /// Context proxy object for the custom material shader source code template of the deformable materials domain.
    /// </summary>
    /// <seealso cref="FlaxEditor.Content.MaterialShaderHooksTemplateProxy" />
    [ContentContextMenu("New/HLSL Material Template/Deformable")]
    public class MaterialShaderHooksTemplateDeformableProxy : MaterialShaderHooksTemplateProxy
    {
        /// <inheritdoc />
        protected override MaterialDomain Domain => MaterialDomain.Deformable;
    }

    /// <summary>
    /// Context proxy object for the custom material shader source code template of the terrain materials domain.
    /// </summary>
    /// <seealso cref="FlaxEditor.Content.MaterialShaderHooksTemplateProxy" />
    [ContentContextMenu("New/HLSL Material Template/Terrain")]
    public class MaterialShaderHooksTemplateTerrainProxy : MaterialShaderHooksTemplateProxy
    {
        /// <inheritdoc />
        protected override MaterialDomain Domain => MaterialDomain.Terrain;
    }

    /// <summary>
    /// Context proxy object for the custom material shader source code template of the particles domain.
    /// </summary>
    /// <seealso cref="FlaxEditor.Content.MaterialShaderHooksTemplateProxy" />
    [ContentContextMenu("New/HLSL Material Template/Particle")]
    public class MaterialShaderHooksTemplateParticleProxy : MaterialShaderHooksTemplateProxy
    {
        /// <inheritdoc />
        protected override MaterialDomain Domain => MaterialDomain.Particle;
    }

    /// <summary>
    /// Context proxy object for the custom material shader source code template of the GUI domain.
    /// </summary>
    /// <seealso cref="FlaxEditor.Content.MaterialShaderHooksTemplateProxy" />
    [ContentContextMenu("New/HLSL Material Template/GUI")]
    public class MaterialShaderHooksTemplateGUIProxy : MaterialShaderHooksTemplateProxy
    {
        /// <inheritdoc />
        protected override MaterialDomain Domain => MaterialDomain.GUI;
    }

    /// <summary>
    /// Context proxy object for the custom material shader source code template of the decals domain.
    /// </summary>
    /// <seealso cref="FlaxEditor.Content.MaterialShaderHooksTemplateProxy" />
    [ContentContextMenu("New/HLSL Material Template/Decal")]
    public class MaterialShaderHooksTemplateDecalProxy : MaterialShaderHooksTemplateProxy
    {
        /// <inheritdoc />
        protected override MaterialDomain Domain => MaterialDomain.Decal;
    }

    /// <summary>
    /// Context proxy object for the custom material shader source code template of the post-processing domain.
    /// </summary>
    /// <seealso cref="FlaxEditor.Content.MaterialShaderHooksTemplateProxy" />
    [ContentContextMenu("New/HLSL Material Template/PostProcess")]
    public class MaterialShaderHooksTemplatePostProcessProxy : MaterialShaderHooksTemplateProxy
    {
        /// <inheritdoc />
        protected override MaterialDomain Domain => MaterialDomain.PostProcess;
    }

    /// <summary>
    /// Context proxy object for the custom material shader source code template of the volumetric fog particles domain.
    /// </summary>
    /// <seealso cref="FlaxEditor.Content.MaterialShaderHooksTemplateProxy" />
    [ContentContextMenu("New/HLSL Material Template/VolumeParticle")]
    public class MaterialShaderHooksTemplateVolumeParticleProxy : MaterialShaderHooksTemplateProxy
    {
        /// <inheritdoc />
        protected override MaterialDomain Domain => MaterialDomain.VolumeParticle;
    }
}
