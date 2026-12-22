// Copyright (c) Wojciech Figat. All rights reserved.

using System;
using System.IO;
using FlaxEditor.Content;
using FlaxEditor.GUI.ContextMenu;
using FlaxEngine;

namespace FlaxEditor.Windows
{
    // Content window part responsible for creating material assets that use a custom shader source code file.
    // The new material asset is assigned with the shader source code file (see Material.CustomShaderSource) so the
    // implemented shader methods (hooks) override the default, material graph based, implementation.
    public sealed partial class ContentWindow
    {
        private void AddMaterialFromShaderSourceMenu(ContextMenu menu, ContentItem item)
        {
            if (!CanCreateMaterialFromShaderSource(item))
                return;

            menu.AddButton("Create Material", () => CreateMaterialFromShaderSource(item));
        }

        private bool CanCreateMaterialFromShaderSource(ContentItem item)
        {
            // Only shader source code files of the project can be used as a material shader source code file
            if (item == null || item.IsFolder || !item.Exists)
                return false;

            // Only the HLSL source code files can be used (a shader asset is a compiled, binary file)
            var extension = StringUtils.NormalizeExtension(Path.GetExtension(item.Path));
            if (extension != "hlsl")
                return false;

            // Only the files of the project can be used as a material shader source code file
            if (!item.Path.StartsWith(Globals.ProjectFolder, StringComparison.Ordinal))
                return false;

            // Show the action only for the shader source files that are marked as a material shader hooks template
            return FlaxEngine.Material.IsShaderSourceTemplate(item.Path);
        }

        private void CreateMaterialFromShaderSource(ContentItem item)
        {
            var content = Editor.Instance.ContentDatabase.Game;
            if (content?.Content?.Folder == null)
                return;

            // Create the asset in the 'Materials' folder if the project has one, otherwise in the content folder
            ContentFolderTreeNode target = content.Content;
            var materialsPath = StringUtils.CombinePaths(target.Folder.Path, "Materials");
            if (target.Folder.FindChild(materialsPath) is ContentFolder materialsFolder)
                target = materialsFolder.Node;

            // Show the target folder and spawn the new asset with the initial renaming (same flow as the other new asset actions)
            Navigate(target);

            var shaderSource = item.Path;
            var name = Path.GetFileNameWithoutExtension(item.FileName);
            NewItem(
                Editor.Instance.ContentDatabase.GetProxy<Material>(),
                null,
                created => AssignShaderSourceToMaterial(created, shaderSource),
                name,
                true);
        }

        private static void AssignShaderSourceToMaterial(ContentItem item, string shaderSource)
        {
            if (!(item is AssetItem assetItem))
                return;

            // Assign the shader source code file and rebuild the material shader source code (uses the implemented shader methods)
            var material = FlaxEngine.Content.Load<Material>(assetItem.ID);
            if (material == null)
            {
                Editor.LogWarning("Cannot load the created material. " + assetItem.Path);
                return;
            }

            material.CustomShaderSource = shaderSource;
            material.Save(material.Path);
            material.Reload();

            Editor.Log(string.Format("Created material '{0}' with the custom shader source code file '{1}'.", assetItem.FileName, shaderSource));
        }

        private void AddShaderSourceTemplateForMaterialMenu(ContextMenu menu, ContentItem item)
        {
            // Only the material assets can get their material shader hooks template file (see Material.CreateShaderSourceTemplate)
            if (!(item is AssetItem assetItem) || !(FlaxEngine.Content.Load<Material>(assetItem.ID) is Material material))
                return;

            menu.AddButton("Create HLSL Material Template", () => CreateShaderSourceTemplateForMaterial(material));
        }

        private void CreateShaderSourceTemplateForMaterial(Material material)
        {
            // Use the proxy of the hooks template of the material domain (the same flow as the 'New > HLSL Material Template' menu)
            var proxyType = GetShaderSourceTemplateProxyType(material.Info.Domain);
            var proxy = Editor.Instance.ContentDatabase.Proxy.Find(x => x.GetType() == proxyType);

            if (proxy == null)
            {
                Editor.LogWarning("Cannot find the content proxy of the material shader hooks template.");
                return;
            }

            // The shader source code files can be created only inside of the project shaders folder (see ShaderBaseProxy.CanCreate),
            // so switch the content tree to it before spawning the new file (otherwise the file would land in the game content).
            var source = Editor.Instance.ContentDatabase.Game?.Source;
            if (source?.Folder == null)
            {
                Editor.LogWarning("Cannot find the project source code folder.");
                return;
            }

            var shadersPath = StringUtils.CombinePaths(source.Folder.Path, "Shaders");
            if (!(source.Folder.FindChild(shadersPath) is ContentFolder shadersFolder))
            {
                // Create the shaders folder if the project has none yet
                try
                {
                    Directory.CreateDirectory(shadersPath);
                }
                catch (Exception e)
                {
                    Editor.LogError("Cannot create the project shaders source code folder. " + e);
                    return;
                }

                Editor.Instance.ContentDatabase.RefreshFolder(source.Folder, false);
                if (!(source.Folder.FindChild(shadersPath) is ContentFolder createdFolder))
                {
                    Editor.LogWarning("Cannot find the project shaders source code folder.");
                    return;
                }

                shadersFolder = createdFolder;
            }

            // Show the target folder and spawn the file with the initial renaming (same flow as the other new asset actions)
            Navigate(shadersFolder.Node);

            var name = string.Format("MaterialHooks_{0}", Path.GetFileNameWithoutExtension(material.Path));
            NewItem(
                proxy,
                null,
                created => AssignShaderSourceTemplateToMaterial(material, created != null ? created.Path : string.Empty),
                name,
                true);
        }

        private static Type GetShaderSourceTemplateProxyType(MaterialDomain domain)
        {
            return domain switch
            {
                MaterialDomain.Surface => typeof(MaterialShaderHooksTemplateSurfaceProxy),
                MaterialDomain.Deformable => typeof(MaterialShaderHooksTemplateDeformableProxy),
                MaterialDomain.Terrain => typeof(MaterialShaderHooksTemplateTerrainProxy),
                MaterialDomain.Particle => typeof(MaterialShaderHooksTemplateParticleProxy),
                MaterialDomain.GUI => typeof(MaterialShaderHooksTemplateGUIProxy),
                MaterialDomain.Decal => typeof(MaterialShaderHooksTemplateDecalProxy),
                MaterialDomain.PostProcess => typeof(MaterialShaderHooksTemplatePostProcessProxy),
                MaterialDomain.VolumeParticle => typeof(MaterialShaderHooksTemplateVolumeParticleProxy),
                _ => typeof(MaterialShaderTemplateProxy),
            };
        }

        private static void AssignShaderSourceTemplateToMaterial(Material material, string shaderSource)
        {
            if (material == null || string.IsNullOrEmpty(shaderSource))
                return;

            // Assign the file as the custom shader source code file of the material and rebuild its shader source code
            material.CustomShaderSource = shaderSource;
            material.Save(material.Path);
            material.Reload();

            Editor.Log(string.Format("Created the material shader hooks template '{0}' for the {1} material '{2}'.", Path.GetFileName(shaderSource), material.Info.Domain, Path.GetFileNameWithoutExtension(material.Path)));
        }
    }
}
