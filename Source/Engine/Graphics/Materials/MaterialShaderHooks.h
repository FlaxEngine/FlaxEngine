// Copyright (c) Wojciech Figat. All rights reserved.
//
// Material shader hooks - the custom material shader source code support.
// A material asset can reference a plain HLSL file that implements selected methods (hooks) of the
// generated material shader source code. Every hook has an expected method name and signature. Hooks
// implemented by the shader source file replace the default (material graph based) implementation,
// Every hook documents the structures that it exchanges with the engine (the shader hooks template lists them).

#pragma once

#include "Engine/Core/Collections/Array.h"
#include "Engine/Core/Math/Vector4.h"
#include "Engine/Core/Types/String.h"
#include "Engine/Core/Types/StringView.h"
#include "Engine/Graphics/Config.h"
#include "MaterialInfo.h"
#include "Engine/Graphics/Materials/MaterialParams.h"

/// <summary>
/// Describes a single material resource that a custom material shader source file declares (see the @material-texture,
/// @material-asset-texture, @material-float4 and @material-color directives). The engine creates a material parameter for
/// every declared resource so the game code or the editor can bind its value (see <see cref="Asset.MaterialBase.SetParameterValue"/>).
/// </summary>
struct FLAXENGINE_API MaterialShaderResourceInfo
{
    /// <summary>
    /// The name of the resource (a HLSL identifier). It is the name of the material parameter and the base of the macro that
    /// the generated material shader source code defines for it (see <see cref="GetResourceDefines"/>).
    /// </summary>
    String Name;

    /// <summary>
    /// The type of the material parameter that the engine creates for the resource. It decides how the shader source code
    /// reads the resource and how the editor shows its value (see the resource directives of MaterialShaderHooks).
    /// </summary>
    MaterialParameterType Type = MaterialParameterType::Invalid;

    /// <summary>
    /// True for a resource that the shader samples as a texture (the @material-texture and @material-asset-texture directives).
    /// </summary>
    bool IsTexture() const
    {
        return Type == MaterialParameterType::GPUTexture || Type == MaterialParameterType::Texture;
    }

    /// <summary>
    /// True for a resource that the shader reads as a constant (the @material-float4 and @material-color directives).
    /// </summary>
    bool IsConstant() const
    {
        return Type == MaterialParameterType::Vector4 || Type == MaterialParameterType::Color;
    }

    /// <summary>
    /// The default value of a constant resource (a float4 or a color) - the value of its material parameter before something
    /// binds another value to it. The texture resources do not use it.
    /// </summary>
    Float4 Value = Float4::Zero;
};

/// <summary>
/// Describes a single material shader method (hook) that can be implemented by a custom material shader source file.
/// </summary>
struct FLAXENGINE_API MaterialShaderHookInfo
{
    /// <summary>
    /// The name of the method that the shader source file can implement to override the default implementation.
    /// </summary>
    StringView Name;

    /// <summary>
    /// The expected method signature (used by the editor and the log messages). A method whose parameters list depends on the
    /// material settings or on the material domain writes '...' in front of its conditional parameters, because a single line
    /// cannot show them - the material shader hooks template writes the exact method header of the material shader template
    /// under such a method (with the system value semantics and the conditional parameters of its entry point).
    /// </summary>
    StringView Signature;

    /// <summary>
    /// The expected method parameters types (separated by commas). Set to empty value to match by the method name only
    /// (used when the parameters list of the default implementation depends on the material domain or the material settings).
    /// </summary>
    StringView Params;

    /// <summary>
    /// The name of the macro defined in the generated material shader source code when the hook is overridden by the shader source file.
    /// Material shader templates use it to skip the default implementation of the hook.
    /// </summary>
    StringView Define;

    /// <summary>
    /// The bitmask of the material domains (MaterialShaderHooks::GetDomainFlag) that support this hook.
    /// </summary>
    uint32 Domains;

    /// <summary>
    /// The description of the hook purpose.
    /// </summary>
    StringView Description;

    /// <summary>
    /// The documentation of the input parameters of the method, one line per parameter (the lines are separated by '\n').
    /// Every line describes a parameter as '<type> <name> - <description>' and names the structure that it uses
    /// (the structure fields are documented by the material shader hooks template, see CreateShaderSourceTemplate).
    /// </summary>
    StringView InputDocs;

    /// <summary>
    /// The documentation of the result of the method, one line per output value (the lines are separated by '\n').
    /// A line describes the returned value (an HLSL type, a structure name, or 'out <type> <name> (<semantic>)') as
    /// '<type> <name> - <description>'. Empty when the method has no output data (a method that only writes the depth buffer).
    /// </summary>
    StringView OutputDocs;

    /// <summary>
    /// The commented implementation of the hook method (the lines are separated by '\n'). The default implementation of the engine,
    /// without the material shader code that it calls. A material shader hooks template writes it commented so that a developer
    /// can uncomment it and edit it.
    /// </summary>
    StringView Body;

    /// <summary>
    /// The preprocessor conditional of the material shader template that declares this method (empty when every permutation
    /// of a material of the domains of the hook declares it). A material outside of that conditional does not have the
    /// method at all, so the implementation of the shader source file has to be inside that same conditional - the generated
    /// material shader source code defines the macro of the hook inside it too (see <see cref="Define"/>).
    /// </summary>
    StringView Guard;
};

/// <summary>
/// Collection of the material shader hooks used by the custom material shader source code support (see <see cref="Asset.Material.CustomShaderSource"/>).
/// </summary>
class FLAXENGINE_API MaterialShaderHooks
{
public:
    /// <summary>
    /// Gets the flag of the given material domain (used by the hooks domains bitmask).
    /// </summary>
    FORCE_INLINE static uint32 GetDomainFlag(MaterialDomain domain)
    {
        return 1u << (int32)domain;
    }

    /// <summary>
    /// Gets the number of the supported material shader hooks.
    /// It is the exclusive upper bound of the index for GetHookInfo.
    /// </summary>
    static int32 GetHooksCount();

    /// <summary>
    /// Gets the information of the selected material shader hook.
    /// </summary>
    /// <param name="index">The hook index (in range [0; GetHooksCount()).</param>
    static const MaterialShaderHookInfo& GetHookInfo(int32 index);

    /// <summary>
    /// Checks if the given hook is supported by the material shader of the given domain.
    /// </summary>
    static bool IsHookForDomain(int32 index, MaterialDomain domain);

    /// <summary>
    /// Searches the shader source file for the methods that override the material shader hooks.
    /// </summary>
    /// <param name="path">The path of the shader source file (HLSL).</param>
    /// <param name="overridden">Output for the indices of the hooks that the file implements (valid signature).</param>
    /// <param name="invalid">Output for the indices of the hooks that the file implements with a mismatching signature.</param>
    /// <param name="foundSignatures">Output for the signatures of the methods found in the file (matches the invalid indices).</param>
    /// <param name="error">Output for the error message (if the file cannot be opened).</param>
    /// <returns>True if failed, otherwise false.</returns>
    static bool ScanFile(const StringView& path, Array<int32>& overridden, Array<int32>& invalid, Array<String>& foundSignatures, String& error);

    /// <summary>
    /// Searches the shader source file for the material resources that it declares (see MaterialShaderResourceInfo).
    /// A resource is a material parameter that the engine creates for the shader source file and that the game code binds at runtime.
    /// </summary>
    /// <param name="path">The path of the shader source file (HLSL). Might be empty.</param>
    /// <param name="resources">Output for the declared resources (in the order of their directives).</param>
    /// <param name="warnings">Output for the descriptions of the invalid directives that the scan has skipped.</param>
    /// <param name="error">Output for the error message (if the file cannot be opened).</param>
    /// <returns>True if failed, otherwise false.</returns>
    static bool ScanResources(const StringView& path, Array<MaterialShaderResourceInfo>& resources, Array<String>& warnings, String& error);

    /// <summary>
    /// Gets the names of the macros that the generated material shader source code defines for a resource declared by the
    /// shader source file (the shader source code uses them to read the resource, eg. MATERIAL_TEXTURE_NormalMap).
    /// A color resource has two macros (MATERIAL_FLOAT4_&lt;name&gt; and MATERIAL_COLOR_&lt;name&gt;) because its value is a
    /// float4 in the shader source code.
    /// </summary>
    /// <param name="resource">The declared resource.</param>
    /// <param name="defines">Output for the names of the macros.</param>
    static void GetResourceDefines(const MaterialShaderResourceInfo& resource, Array<String>& defines);

    /// <summary>
    /// Gets the identifier of the type of a resource, used to build the identifier of its material parameter.
    /// </summary>
    /// <param name="type">The type of the resource.</param>
    static uint32 GetResourceTypeId(MaterialParameterType type);

    /// <summary>
    /// Gets the directive that a shader source file uses to declare a texture resource (for display in the editor UI).
    /// </summary>
    FORCE_INLINE static StringView GetTextureResourceDirective()
    {
        return StringView(TEXT("@material-texture"));
    }

    /// <inheritdoc />
    FORCE_INLINE static StringView GetFloat4ResourceDirective()
    {
        return StringView(TEXT("@material-float4"));
    }

    /// <inheritdoc />
    FORCE_INLINE static StringView GetAssetTextureResourceDirective()
    {
        return StringView(TEXT("@material-asset-texture"));
    }

    /// <inheritdoc />
    FORCE_INLINE static StringView GetColorResourceDirective()
    {
        return StringView(TEXT("@material-color"));
    }

    /// <summary>
    /// Gets the path of the shader source file that can be used in the '#include' directive of the generated material shader source code.
    /// </summary>
    /// <param name="path">The absolute path of the shader source file.</param>
    static String GetIncludePath(const StringView& path);

public:
    /// <summary>
    /// Gets the description of the material shader hooks overridden by the given shader source file (for display in the editor UI).
    /// </summary>
    /// <param name="sourcePath">The path of the shader source file (HLSL). Might be empty.</param>
    /// <param name="domain">The material domain of the material that uses the shader source file.</param>
    static String GetHooksInfo(const String& sourcePath, MaterialDomain domain);

    /// <summary>
    /// Creates a new shader source file with the material shader hooks of the given material domain (contains the hook methods signatures as comments).
    /// </summary>
    /// <param name="path">The target path of the shader source file to create.</param>
    /// <param name="domain">The material domain of the material that will use the shader source file.</param>
    /// <returns>True if failed, otherwise false.</returns>
    static bool CreateShaderSourceTemplate(const String& path, MaterialDomain domain);

    /// <summary>
    /// Creates a new shader source file with all of the material shader hooks of every material domain (contains the hook methods signatures as comments).
    /// </summary>
    /// <param name="path">The target path of the shader source file to create.</param>
    /// <returns>True if failed, otherwise false.</returns>
    static bool CreateShaderHooksTemplate(const String& path);

    /// <summary>
    /// Gets the text marker of a shader source file that is intended to be used as a material shader hooks template.
    /// A shader source file that contains this text (inside of a comment) can be turned into a material asset (see the Content tree context menu).
    /// </summary>
    FORCE_INLINE static StringView GetTemplateMarker()
    {
        return StringView(TEXT("@material-shader-hooks"));
    }

    /// <summary>
    /// Checks if the given shader source file is marked as a material shader hooks template (see <see cref="GetTemplateMarker"/>).
    /// </summary>
    /// <param name="path">The path of the shader source file (HLSL).</param>
    /// <returns>True if the file is marked as a material shader hooks template, otherwise false.</returns>
    static bool IsShaderSourceTemplate(const StringView& path);

private:
    static bool CreateTemplate(const String& path, uint32 domainsMask);
};
