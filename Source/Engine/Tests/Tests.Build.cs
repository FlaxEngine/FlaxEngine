// Copyright (c) Wojciech Figat. All rights reserved.

using System.Collections.Generic;
using Flax.Build;
using Flax.Build.NativeCpp;

/// <summary>
/// Engine tests module.
/// </summary>
public class Tests : EngineModule
{
    /// <inheritdoc />
    public Tests()
    {
        Deploy = false;
    }

    /// <inheritdoc />
    public override void Setup(BuildOptions options)
    {
        base.Setup(options);

        options.PrivateDependencies.Add("ModelTool");
        options.PrivateDependencies.Add("TextureTool");
        options.PrivateDependencies.Add("ShadersCompilation");

        // The Vulkan pipeline cache tests reference VulkanPlatformBase, whose contents are guarded
        // by GRAPHICS_API_VULKAN - a public definition of the GraphicsDeviceVulkan module. Without
        // the dependency the test file silently compiles to an empty translation unit.
        switch (options.Platform.Target)
        {
        case TargetPlatform.Windows:
        case TargetPlatform.Linux:
        case TargetPlatform.Mac:
            if (VulkanSdk.Instance.IsValid)
                options.PrivateDependencies.Add("GraphicsDeviceVulkan");
            break;
        }
    }

    /// <inheritdoc />
    public override void GetFilesToDeploy(List<string> files)
    {
    }
}
