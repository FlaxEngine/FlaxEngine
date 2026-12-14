// Copyright (c) Wojciech Figat. All rights reserved.

#pragma once

#include "MaterialBase.h"
#include "Engine/Graphics/Shaders/Cache/ShaderAssetBase.h"

class MaterialShader;

/// <summary>
/// Material asset that contains shader for rendering models on the GPU.
/// </summary>
API_CLASS(NoSpawn) class FLAXENGINE_API Material : public ShaderAssetTypeBase<MaterialBase>
{
    DECLARE_BINARY_ASSET_HEADER(Material, ShadersSerializedVersion);

private:
    MaterialShader* _materialShader = nullptr;

public:
    /// <summary>
    /// Tries to load surface graph from the asset.
    /// </summary>
    /// <param name="createDefaultIfMissing">True if create default surface if missing.</param>
    /// <returns>The output surface data, or empty if failed to load.</returns>
    API_FUNCTION() BytesContainer LoadSurface(bool createDefaultIfMissing);

#if USE_EDITOR
    /// <summary>
    /// Gets the path to the custom shader source code file (HLSL) that can override the default implementation of
    /// the selected material shader methods (see MaterialShaderHooks). Empty if not used (material graph only).
    /// </summary>
    API_PROPERTY() String GetCustomShaderSource() const;

    /// <summary>
    /// Sets the path to the custom shader source code file (HLSL) that can override the default implementation of
    /// the selected material shader methods (see MaterialShaderHooks). Set to empty value to use the material graph only.
    /// </summary>
    /// <remarks>The material shader source code is regenerated (and recompiled) on the next asset load.</remarks>
    API_PROPERTY() void SetCustomShaderSource(const StringView& value);

    /// <summary>
    /// Gets the material resources that the custom shader source code file of the material declares (see MaterialShaderHooks).
    /// The engine creates a material parameter for every declared resource so the game code or the editor binds its value.
    /// </summary>
    /// <param name="names">Output for the names of the resources (grouped by the directive that declares them, every group in the order of its directives in the shader source code file).</param>
    /// <param name="types">Output for the type of every resource (a value of the MaterialParameterType enumeration). It is index-aligned with the names.</param>
    /// <param name="values">Output for the default value of every resource (only the constant resources use it). It is index-aligned with the names.</param>
    API_FUNCTION() void GetShaderResources(API_PARAM(Out) Array<String>& names, API_PARAM(Out) Array<int32>& types, API_PARAM(Out) Array<Float4>& values) const;
    /// <summary>
    /// Gets the material shader methods (hooks) that the custom shader source code file of the material implements (see MaterialShaderHooks).
    /// The engine uses the implementation of a method instead of the default (material graph based) implementation so the material graph
    /// outputs that an implemented method provides are not used by the material (the editor marks them as inactive).
    /// </summary>
    /// <param name="names">Output for the names of the implemented methods (in the order of the material shader hooks).</param>
    /// <param name="descriptions">Output for the description of every implemented method. It is index-aligned with the names.</param>
    API_FUNCTION() void GetImplementedShaderHooks(API_PARAM(Out) Array<String>& names, API_PARAM(Out) Array<String>& descriptions) const;

    /// <summary>
    /// Gets the text with the information about the material shader hooks (the material shader methods that can be
    /// overridden by a custom shader source code file) supported by the given material domain.
    /// </summary>
    /// <param name="shaderSourcePath">The path to the custom shader source code file to inspect (can be empty).</param>
    /// <param name="domain">The material shader domain.</param>
    /// <returns>The text with the hooks information (empty if there are no hooks for the domain).</returns>
    API_FUNCTION() static String GetShaderHooksInfo(const StringView& shaderSourcePath, MaterialDomain domain);

    /// <summary>
    /// Creates a new custom material shader source code file (HLSL) that contains the template implementation of the
    /// material shader hooks supported by the given material domain.
    /// </summary>
    /// <param name="path">The target file path.</param>
    /// <param name="domain">The material shader domain.</param>
    /// <returns>True if have created the file, otherwise false.</returns>
    API_FUNCTION() static bool CreateShaderSourceTemplate(const StringView& path, MaterialDomain domain);

    /// <summary>
    /// Creates a new custom material shader source code file (HLSL) that lists all of the material shader hooks.
    /// </summary>
    /// <param name="path">The target file path.</param>
    /// <returns>True if have created the file, otherwise false.</returns>
    API_FUNCTION() static bool CreateShaderHooksTemplate(const StringView& path);

    /// <summary>
    /// Checks if the given shader source code file is marked as a material shader hooks template (a file that can be used as a custom shader source code of a material).
    /// Such files can be turned into a material asset from the Content tree context menu.
    /// </summary>
    /// <returns>True if the file is marked as a material shader hooks template, otherwise false.</returns>
    API_FUNCTION() static bool IsShaderSourceTemplate(const StringView& path);
#endif

#if USE_EDITOR
    /// <summary>
    /// Updates the material surface (save new one, discard cached data, reload asset).
    /// </summary>
    /// <param name="data">The surface graph data.</param>
    /// <param name="info">The material info structure.</param>
    /// <returns>True if cannot save it, otherwise false.</returns>
    API_FUNCTION() bool SaveSurface(const BytesContainer& data, const MaterialInfo& info);
#endif

public:
    // [MaterialBase]
    bool IsMaterialInstance() const override;
    Material* GetMaterial() const override;
#if USE_EDITOR
    void GetReferences(Array<Guid>& assets, Array<String>& files) const override;
#endif

    // [IMaterial]
    const MaterialInfo& GetInfo() const override;
    GPUShader* GetShader() const override;
    bool IsReady() const override;
    DrawPass GetDrawModes() const override;
    bool CanUseLightmap() const override;
    bool CanUseInstancing(const RenderContext& renderContext, InstancingHandler& handler) const override;
    void Bind(BindParameters& params) override;
#if COMPILE_WITH_PSO_PRECACHING
    void PrecachePSO(const PrecacheParameters& params) override;
#endif

    // [ShaderAssetBase]
#if USE_EDITOR
    void InitCompilationOptions(ShaderCompilationOptions& options) override;
    bool Save(const StringView& path = StringView::Empty) override;
#endif

protected:
    // [MaterialBase]
    LoadResult load() override;
    void unload(bool isReloading) override;
    AssetChunksFlag getChunksToPreload() const override;
#if USE_EDITOR
    void OnDependencyModified(BinaryAsset* asset) override;

    /// <summary>
    /// Checks if the custom shader source code file has been modified after the material shader source code has been generated (uses the file timestamp stored in the asset metadata).
    /// </summary>
    bool IsCustomShaderSourceOutdated() const;

    /// <summary>
    /// Reads the custom shader source code file path from the asset metadata.
    /// </summary>
    void ReadCustomShaderSource();

    /// <summary>
    /// Writes the custom shader source code file path and its timestamp (used to check if the material shader source code has to be regenerated) to the asset metadata.
    /// </summary>
    /// <param name="value">The path of the shader source code file with the material shader hooks overrides (absolute path).</param>
    /// <param name="resetSourceTime">If set to true it drops the stored source file timestamp so the material shader source code will be regenerated.</param>
    void WriteCustomShaderSource(const StringView& value, bool resetSourceTime = true);

    /// <summary>
    /// Drops the generated material shader source code and the cached shader data so the material shader will be regenerated.
    /// </summary>
    void InvalidateGeneratedSource();
#endif

private:
#if USE_EDITOR
    // The custom material shader source code file path with the material shader hooks overrides (read from the asset metadata).
    String _customShaderSource;
    // The timestamp of the custom shader source code file used for the latest material shader source code generation (DateTime::MinValue if not generated with it yet).
    DateTime _customShaderSourceTime = DateTime::MinValue();
#endif
};
