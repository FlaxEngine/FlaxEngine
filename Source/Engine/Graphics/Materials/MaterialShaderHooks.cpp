// Copyright (c) Wojciech Figat. All rights reserved.

#include "MaterialShaderHooks.h"
#include "Engine/Core/Log.h"
#include "Engine/Core/Math/Math.h"
#include "Engine/Core/Types/StringBuilder.h"
#include "Engine/Platform/File.h"
#include "Engine/Platform/FileSystem.h"
#include "Engine/Platform/StringUtils.h"
#include "Engine/Engine/Globals.h"
#include "Engine/Threading/Threading.h"
#if USE_EDITOR
#include "Editor/Editor.h"
#include "Editor/ProjectInfo.h"
#endif
#include "MaterialShaderHooksTemplates.h"

namespace
{
#define HOOK_DOMAIN_FLAG(domain) (1u << (int32)(domain))
    const uint32 DomainsSurface = HOOK_DOMAIN_FLAG(MaterialDomain::Surface);
    const uint32 DomainsPostProcess = HOOK_DOMAIN_FLAG(MaterialDomain::PostProcess);
    const uint32 DomainsDecal = HOOK_DOMAIN_FLAG(MaterialDomain::Decal);
    const uint32 DomainsGUI = HOOK_DOMAIN_FLAG(MaterialDomain::GUI);
    const uint32 DomainsTerrain = HOOK_DOMAIN_FLAG(MaterialDomain::Terrain);
    const uint32 DomainsParticle = HOOK_DOMAIN_FLAG(MaterialDomain::Particle);
    const uint32 DomainsDeformable = HOOK_DOMAIN_FLAG(MaterialDomain::Deformable);
    const uint32 DomainsVolumeParticle = HOOK_DOMAIN_FLAG(MaterialDomain::VolumeParticle);

    const uint32 DomainsAll = DomainsSurface | DomainsPostProcess | DomainsDecal | DomainsGUI | DomainsTerrain | DomainsParticle | DomainsDeformable | DomainsVolumeParticle;
    const uint32 DomainsStandard = DomainsSurface | DomainsTerrain | DomainsParticle | DomainsDeformable;
    const uint32 DomainsSurfaceLike = DomainsSurface | DomainsTerrain | DomainsDeformable;

    // Names of the material domains (indexed by the MaterialDomain enum values), used to describe the hooks and the structure fields
    const StringView DomainNames[] = { TEXT("Surface"), TEXT("PostProcess"), TEXT("Decal"), TEXT("GUI"), TEXT("Terrain"), TEXT("Particle"), TEXT("Deformable"), TEXT("VolumeParticle") };

    // The sets of the material domains where a documented structure field exists (see HookStructFieldInfo::Domains).
    // The layout of the structures is defined by the material shader template of every domain (see Content/Editor/MaterialTemplates).
    const uint32 DomainsMesh = DomainsSurface | DomainsTerrain | DomainsDeformable | DomainsParticle; // the domains that draw a mesh geometry
    const uint32 DomainsParticles = DomainsParticle | DomainsVolumeParticle; // the domains that read the particles data on a GPU
    const uint32 DomainsSurfaceGeometry = DomainsSurfaceLike; // the domains with the GeometryData of a drawn surface (the Terrain and Deformable templates use a smaller layout)
    const uint32 DomainsFlatGeometryData = DomainsTerrain | DomainsDeformable; // the domains with a single TexCoord in GeometryData
    const uint32 DomainsFlatStages = DomainsParticle | DomainsGUI; // the domains with a flat VertexOutput and PixelInput layout (no GeometryData member)
    const uint32 DomainsVertexInterpolators = DomainsAll & ~(DomainsPostProcess | DomainsDecal); // the domains with the custom vertex-to-pixel interpolators

    // The commented default implementation of every hook - the code that the engine uses when the custom material
    // shader source code file does not implement the method (see MaterialShaderHooksTemplates.h).
    struct HookBodyInfo
    {
        StringView Name;
        uint32 Domains; // the material domains whose material shader template uses this default implementation (see the Domains* flags)
        StringView Body;
    };
    const HookBodyInfo Bodies[] =
    {
        { TEXT("GetMaterialVS"), DomainsAll, MaterialShaderHooksTemplates::Body_GetMaterialVS },
        { TEXT("GetMaterialDS"), DomainsAll, MaterialShaderHooksTemplates::Body_GetMaterialDS },
        { TEXT("GetMaterialPS"), DomainsAll, MaterialShaderHooksTemplates::Body_GetMaterialPS },
        { TEXT("VS"), DomainsSurface, MaterialShaderHooksTemplates::Body_VS },
        { TEXT("VS"), DomainsTerrain, MaterialShaderHooksTemplates::Body_VS_Terrain },
        { TEXT("VS_Depth"), DomainsAll, MaterialShaderHooksTemplates::Body_VS_Depth },
        { TEXT("VS_Skinned"), DomainsAll, MaterialShaderHooksTemplates::Body_VS_Skinned },
        { TEXT("PS_Depth"), DomainsAll, MaterialShaderHooksTemplates::Body_PS_Depth },
        { TEXT("PS_GBuffer"), DomainsAll, MaterialShaderHooksTemplates::Body_PS_GBuffer },
        { TEXT("PS_Forward"), DomainsAll, MaterialShaderHooksTemplates::Body_PS_Forward },
        { TEXT("PS_Distortion"), DomainsAll, MaterialShaderHooksTemplates::Body_PS_Distortion },
        { TEXT("PS_MotionVectors"), DomainsAll, MaterialShaderHooksTemplates::Body_PS_MotionVectors },
        { TEXT("VS_GUI"), DomainsAll, MaterialShaderHooksTemplates::Body_VS_GUI },
        { TEXT("PS_GUI"), DomainsAll, MaterialShaderHooksTemplates::Body_PS_GUI },
        { TEXT("VS_Sprite"), DomainsAll, MaterialShaderHooksTemplates::Body_VS_Sprite },
        { TEXT("VS_Model"), DomainsAll, MaterialShaderHooksTemplates::Body_VS_Model },
        { TEXT("VS_Ribbon"), DomainsAll, MaterialShaderHooksTemplates::Body_VS_Ribbon },
        { TEXT("VS_Decal"), DomainsAll, MaterialShaderHooksTemplates::Body_VS_Decal },
        { TEXT("PS_Decal"), DomainsAll, MaterialShaderHooksTemplates::Body_PS_Decal },
        { TEXT("PS_PostFx"), DomainsAll, MaterialShaderHooksTemplates::Body_PS_PostFx },
        { TEXT("PS_VolumetricFog"), DomainsAll, MaterialShaderHooksTemplates::Body_PS_VolumetricFog },
    };

    // Gets the default implementation that the material shader templates of the given material domains use for the hook
    // of the given name (see HookBodyInfo; a hook that no material shader template implements has no default
    // implementation, and the template of a hook of several material domains writes the first one that matches).
    StringView GetHookBody(const StringView& name, uint32 domainsMask)
    {
        for (int32 i = 0; i < ARRAY_COUNT(Bodies); i++)
        {
            if (Bodies[i].Name == name && (Bodies[i].Domains & domainsMask) != 0)
                return Bodies[i].Body;
        }

        return StringView::Empty;
    }

    // The method header of the default implementation of a hook, exactly as the material shader template that provides it
    // declares the method (see Content/Editor/MaterialTemplates). The hooks template writes it as the commented
    // implementation of the method, so that a developer who uncomments it writes the method that the engine expects and
    // that the HLSL compiler compiles: an entry point needs the system value semantics of its parameters, and the
    // parameters list of some of them depends on the material settings or on the material domain, which the single line of
    // the Signature of a hooks table entry cannot write (it summarises such a method with '...' in front of the
    // conditional parameters). A hook that is not listed here has the header of its Signature.
    struct HookHeaderInfo
    {
        StringView Name;
        uint32 Domains; // the material domains whose material shader template declares the method this way (see the Domains* flags)
        StringView Header; // the header of the method, its lines separated by newlines (a conditional parameter is an '#if' line)
    };
    const HookHeaderInfo Headers[] =
    {
        // The vertex shader of a surface material reads ModelInput, the one of a terrain material reads TerrainVertexInput
        { TEXT("VS"), DomainsSurface, TEXT("VertexOutput VS(ModelInput input)") },
        { TEXT("VS"), DomainsTerrain, TEXT("VertexOutput VS(TerrainVertexInput input)") },

        // The GBuffer targets of the deferred shading pass exist only for an opaque material, and the custom data target
        // only for a material that uses it (see Features/DeferredShading.hlsl)
        { TEXT("PS_GBuffer"), DomainsAll,
          TEXT("void PS_GBuffer(\n")
          TEXT("\t\tin PixelInput input\n")
          TEXT("\t\t,out float4 Light : SV_Target0\n")
          TEXT("#if MATERIAL_BLEND == MATERIAL_BLEND_OPAQUE\n")
          TEXT("\t\t,out float4 RT0   : SV_Target1\n")
          TEXT("\t\t,out float4 RT1   : SV_Target2\n")
          TEXT("\t\t,out float4 RT2   : SV_Target3\n")
          TEXT("#if USE_GBUFFER_CUSTOM_DATA\n")
          TEXT("\t\t,out float4 RT3   : SV_Target4\n")
          TEXT("#endif\n")
          TEXT("#endif\n")
          TEXT("\t)") },

        // The targets of a decal depend on its blend mode and on the data that its material writes (see Decal.shader)
        { TEXT("PS_Decal"), DomainsAll,
          TEXT("void PS_Decal(\n")
          TEXT("\tin VS2PS input\n")
          TEXT("\t, out float4 Out0 : SV_Target0\n")
          TEXT("#if DECAL_BLEND_MODE == DECAL_BLEND_MODE_TRANSLUCENT\n")
          TEXT("\t, out float4 Out1 : SV_Target1\n")
          TEXT("#if USE_NORMAL || USE_EMISSIVE\n")
          TEXT("\t, out float4 Out2 : SV_Target2\n")
          TEXT("#endif\n")
          TEXT("#if USE_NORMAL && USE_EMISSIVE\n")
          TEXT("\t, out float4 Out3 : SV_Target3\n")
          TEXT("#endif\n")
          TEXT("#endif\n")
          TEXT("\t)") },
    };

    // Gets the rows of the method header of the default implementation of the hook of the given name that the material
    // domains of a hooks template need, in the order of the Headers table (see HookHeaderInfo; it is 0 when the Signature
    // of the hook is the header of its method).
    int32 GetHookHeaders(const StringView& name, uint32 domainsMask, const HookHeaderInfo** headers, int32 maxCount)
    {
        int32 count = 0;
        for (int32 i = 0; i < ARRAY_COUNT(Headers) && count < maxCount; i++)
        {
            if (Headers[i].Name == name && (Headers[i].Domains & domainsMask) != 0)
                headers[count++] = &Headers[i];
        }

        return count;
    }

    /// <summary>
    /// Material shader hooks table. Every hook is a material shader method that the custom shader source file can implement.
    /// Note: the default implementation of every hook has to be guarded with the '#if !defined(<Define>)' condition
    /// in the material shader template (see Content/Editor/MaterialTemplates).
    /// </summary>
    const MaterialShaderHookInfo Hooks[] =
    {
        // Name, Signature, Params, Define, Domains, Description, Inputs docs, Outputs docs
        {
            TEXT("GetMaterialVS"), TEXT("Material GetMaterialVS(MaterialInput input)"), TEXT("MaterialInput"),
            TEXT("MATERIAL_HOOK_GET_MATERIAL_VS"),
            DomainsSurface | DomainsTerrain | DomainsParticle | DomainsGUI | DomainsDeformable | DomainsVolumeParticle,
            TEXT("Material properties evaluated in the vertex shader (eg. the world position offset or the vertex-to-pixel shader interpolators)."),
            TEXT("MaterialInput input - the data of the shaded point"),
            TEXT("Material - the material properties; this stage uses PositionOffset and TessellationMultiplier, and the engine applies no post-processing of the returned value")
        },
        {
            TEXT("GetMaterialDS"), TEXT("Material GetMaterialDS(MaterialInput input)"), TEXT("MaterialInput"),
            TEXT("MATERIAL_HOOK_GET_MATERIAL_DS"),
            DomainsSurface | DomainsTerrain | DomainsParticle | DomainsDeformable | DomainsVolumeParticle,
            TEXT("Material properties evaluated in the domain shader of the tessellated geometry (eg. the world displacement)."),
            TEXT("MaterialInput input - the data of the shaded point"),
            TEXT("Material - the material properties; this stage uses WorldDisplacement, and the engine applies no post-processing of the returned value")
        },
        {
            TEXT("GetMaterialPS"), TEXT("Material GetMaterialPS(MaterialInput input)"), TEXT("MaterialInput"),
            TEXT("MATERIAL_HOOK_GET_MATERIAL_PS"),
            DomainsAll,
            TEXT("Material properties evaluated in the pixel shader (the surface color, roughness, normal, emissive, etc)."),
            TEXT("MaterialInput input - the data of the shaded point"),
            TEXT("Material - the raw material properties; the engine post-processes the returned value (FinalizeMaterialPS picks the normal of the surface, flips it for the two-sided rendering and clamps Metalness, Roughness, AO and Opacity), so return the unprocessed values")
        },
        {
            TEXT("VS"), TEXT("VertexOutput VS(ModelInput input)"), StringView::Empty,
            TEXT("MATERIAL_HOOK_VS"),
            DomainsSurface | DomainsTerrain,
            TEXT("Geometry vertex shader (the parameters list depends on the material domain)."),
            TEXT("ModelInput input - the data of the drawn vertex"),
            TEXT("VertexOutput - the data of the vertex for the pixel shader; write Position (the clip-space position) and the data of the geometry")
        },
        {
            TEXT("VS_Depth"), TEXT("float4 VS_Depth(ModelInput_PosOnly input) : SV_Position"), TEXT("ModelInput_PosOnly"),
            TEXT("MATERIAL_HOOK_VS_DEPTH"),
            DomainsSurface,
            TEXT("Depth-only vertex shader (used to render the depth buffer or the shadows)."),
            TEXT("ModelInput_PosOnly input - the position of the drawn vertex"),
            TEXT("float4 - the clip-space position of the vertex (SV_Position); a material that offsets its vertices in GetMaterialVS has to apply the same offset here (the depth buffer and the shadows of the material)")
        },
        {
            TEXT("VS_Skinned"), TEXT("VertexOutput VS_Skinned(ModelInput_Skinned input)"), TEXT("ModelInput_Skinned"),
            TEXT("MATERIAL_HOOK_VS_SKINNED"),
            DomainsSurface,
            TEXT("Skinned geometry vertex shader."),
            TEXT("ModelInput_Skinned input - the data of the drawn skinned vertex"),
            TEXT("VertexOutput - the data of the vertex for the pixel shader"),
            StringView::Empty, // the Body (the default implementations are in the Bodies table)
            TEXT("#if USE_SKINNING")
        },
        {
            TEXT("PS_Depth"), TEXT("void PS_Depth(PixelInput input)"), TEXT("PixelInput"),
            TEXT("MATERIAL_HOOK_PS_DEPTH"),
            DomainsStandard,
            TEXT("Depth-only pixel shader (used to render the depth buffer or the shadows, eg. for the masked materials)."),
            TEXT("PixelInput input - the data of the shaded pixel"),
            TEXT("none - the depth of the surface comes from the interpolated position of the vertex; the method clips the pixels that the opacity mask of the material rejects (clip(material.Mask - MATERIAL_MASK_THRESHOLD))")
        },
        {
            TEXT("PS_GBuffer"), TEXT("void PS_GBuffer(in PixelInput input, out float4 Light, ...)"), StringView::Empty,
            TEXT("MATERIAL_HOOK_PS_GBUFFER"),
            DomainsSurfaceLike,
            TEXT("Pixel shader of the deferred shading pass (opaque materials)."),
            TEXT("PixelInput input - the data of the shaded pixel"),
            TEXT("out float4 Light (SV_Target0) - the light of the surface (rgb, the emissive light is added to it) and 1 (a)\n"
                 "out float4 RT0 (SV_Target1) - the GBuffer base color (rgb) and its ambient occlusion (a); only for an opaque material\n"
                 "out float4 RT1 (SV_Target2) - the GBuffer world normal (xyz packed to 0..1) and the shading model (a); only for an opaque material\n"
                 "out float4 RT2 (SV_Target3) - the GBuffer Roughness, Metalness, Specular and 0 (a); only for an opaque material\n"
                 "out float4 RT3 (SV_Target4) - the GBuffer custom data (the subsurface color and the opacity); only when the material uses it (USE_GBUFFER_CUSTOM_DATA)\n"
                 "The parameters list is conditional - a blended material writes only Light (its color and opacity) and skips the GBuffer parameters.")
        },
        {
            TEXT("PS_Forward"), TEXT("void PS_Forward(in PixelInput input, out float4 output : SV_Target0)"), StringView::Empty,
            TEXT("MATERIAL_HOOK_PS_FORWARD"),
            DomainsSurface | DomainsParticle | DomainsDeformable,
            TEXT("Pixel shader of the forward shading pass (transparent materials or the custom lighting shading model)."),
            TEXT("PixelInput input - the data of the shaded pixel"),
            TEXT("out float4 output (SV_Target0) - the color of the surface (rgb, the emissive light plus the lighting of the forward pass) and its opacity (a)")
        },
        {
            TEXT("PS_Distortion"), TEXT("float4 PS_Distortion(PixelInput input) : SV_Target0"), TEXT("PixelInput"),
            TEXT("MATERIAL_HOOK_PS_DISTORTION"),
            DomainsSurface | DomainsParticle | DomainsDeformable,
            TEXT("Pixel shader of the screen distortion pass (transparent materials using refraction)."),
            TEXT("PixelInput input - the data of the shaded pixel"),
            TEXT("float4 - the offsets of the screen texture coordinates (xy the positive offsets, zw the negative offsets as absolute values); the engine scales the offsets by 4 and clips the pixels with a too small distortion")
        },
        {
            TEXT("PS_MotionVectors"), TEXT("float4 PS_MotionVectors(PixelInput input) : SV_Target0"), TEXT("PixelInput"),
            TEXT("MATERIAL_HOOK_PS_MOTION_VECTORS"),
            DomainsSurface,
            TEXT("Pixel shader of the motion vectors pass (opaque surface materials)."),
            TEXT("PixelInput input - the data of the shaded pixel"),
            TEXT("float4 - the motion vector of the pixel (xy the current texture coordinate minus the coordinate of the previous frame, zw 0 and 1)")
        },
        {
            TEXT("VS_GUI"), TEXT("VertexOutput VS_GUI(Render2DVertex input)"), TEXT("Render2DVertex"),
            TEXT("MATERIAL_HOOK_VS_GUI"),
            DomainsGUI,
            TEXT("GUI vertex shader."),
            TEXT("Render2DVertex input - the data of the drawn GUI vertex"),
            TEXT("VertexOutput - the data of the vertex for the pixel shader")
        },
        {
            TEXT("PS_GUI"), TEXT("float4 PS_GUI(PixelInput input) : SV_Target0"), TEXT("PixelInput"),
            TEXT("MATERIAL_HOOK_PS_GUI"),
            DomainsGUI,
            TEXT("GUI pixel shader."),
            TEXT("PixelInput input - the data of the shaded pixel"),
            TEXT("float4 - the color of the GUI pixel (rgb) and its alpha (a) (SV_Target0)")
        },
        {
            TEXT("VS_Sprite"), TEXT("VertexOutput VS_Sprite(SpriteInput input, uint particleIndex : SV_InstanceID)"), StringView::Empty,
            TEXT("MATERIAL_HOOK_VS_SPRITE"),
            DomainsParticle,
            TEXT("Sprite particles geometry vertex shader."),
            TEXT("SpriteInput input - the data of the corner of the sprite\n"
                 "uint particleIndex (SV_InstanceID) - the index of the particle instance (reads the attributes of the particle from ParticlesData)"),
            TEXT("VertexOutput - the data of the vertex for the pixel shader")
        },
        {
            TEXT("VS_Model"), TEXT("VertexOutput VS_Model(ModelInput input, uint particleIndex : SV_InstanceID)"), StringView::Empty,
            TEXT("MATERIAL_HOOK_VS_MODEL"),
            DomainsParticle,
            TEXT("Mesh particles geometry vertex shader."),
            TEXT("ModelInput input - the data of the drawn mesh vertex\n"
                 "uint particleIndex (SV_InstanceID) - the index of the particle instance (reads the attributes of the particle from ParticlesData)"),
            TEXT("VertexOutput - the data of the vertex for the pixel shader")
        },
        {
            TEXT("VS_Ribbon"), TEXT("VertexOutput VS_Ribbon(RibbonInput input, uint vertexIndex : SV_VertexID)"), StringView::Empty,
            TEXT("MATERIAL_HOOK_VS_RIBBON"),
            DomainsParticle,
            TEXT("Ribbon particles geometry vertex shader."),
            TEXT("RibbonInput input - the data of the ribbon vertex\n"
                 "uint vertexIndex (SV_VertexID) - the index of the vertex in the strip of the ribbon"),
            TEXT("VertexOutput - the data of the vertex for the pixel shader")
        },
        {
            TEXT("VS_Decal"), TEXT("void VS_Decal(in float3 Position : POSITION0, out VS2PS output)"), StringView::Empty,
            TEXT("MATERIAL_HOOK_VS_DECAL"),
            DomainsDecal,
            TEXT("Decal vertex shader."),
            TEXT("float3 Position (POSITION0) - the position of the corner of the decal volume in the decal space"),
            TEXT("VS2PS output - the data of the decal vertex that the decal pixel shader reads (the default implementation writes SvPosition, the clip-space position of the vertex, and VertexPosition, the position of the vertex in the decal space)")
        },
        {
            TEXT("PS_Decal"), TEXT("void PS_Decal(in VS2PS input, out float4 Out0, ...)"), StringView::Empty,
            TEXT("MATERIAL_HOOK_PS_DECAL"),
            DomainsDecal,
            TEXT("Decal pixel shader."),
            TEXT("VS2PS input - the data of the decal pixel (the default implementation samples the depth buffer at SvPosition to get the world position of the surface under the decal and uses VertexPosition as the PreSkinnedPosition of the material)"),
            TEXT("out float4 Out0 (SV_Target0) - the color of the decal (rgb) and its opacity (a); rgb is the base color for the stain and the translucent blend mode, the packed world normal (packed to 0..1) for the normal blend mode, the emissive light for the emissive blend mode\n"
                 "out float4 Out1 (SV_Target1) - the Roughness, Metalness, Specular and the opacity (only the translucent blend mode)\n"
                 "out float4 Out2 (SV_Target2) - the emissive light (rgb) and the opacity (a) for the translucent blend mode with the emissive, the packed world normal (xyz packed to 0..1) and the opacity (a) for the other blend modes that use the normal (USE_NORMAL)\n"
                 "out float4 Out3 (SV_Target3) - the packed world normal (xyz packed to 0..1) and the opacity (a) (only the translucent blend mode that uses the normal and the emissive)\n"
                 "The parameters list depends on DECAL_BLEND_MODE and the features of the material (the default implementation compiles only the outputs of the compiled permutation).")
        },
        {
            TEXT("PS_PostFx"), TEXT("float4 PS_PostFx(PixelInput input) : SV_Target0"), TEXT("PixelInput"),
            TEXT("MATERIAL_HOOK_PS_POST_FX"),
            DomainsPostProcess,
            TEXT("Post-processing effect pixel shader."),
            TEXT("PixelInput input - the data of the shaded pixel"),
            TEXT("float4 - the color of the post-processing output (rgb) and its alpha (a) (SV_Target0)")
        },
        {
            TEXT("PS_VolumetricFog"), TEXT("void PS_VolumetricFog(Quad_GS2PS input, out float4 VBufferA : SV_Target0, out float4 VBufferB : SV_Target1)"), StringView::Empty,
            TEXT("MATERIAL_HOOK_PS_VOLUMETRIC_FOG"),
            DomainsVolumeParticle,
            TEXT("Volumetric particles pixel shader."),
            TEXT("Quad_GS2PS input - the data of the cell of the volumetric fog grid"),
            TEXT("out float4 VBufferA (SV_Target0) - the light scattering (rgb) and the absorption (a) of the fog cell\n"
                 "out float4 VBufferB (SV_Target1) - the light emission (rgb) of the fog cell and 0 (a)")
        },
    };

    /// <summary>
    /// A single field of a structure that a material shader method exchanges with the engine.
    /// Used by the material shader hooks template to document the expected input and output data of a hook.
    /// </summary>
    struct HookStructFieldInfo
    {
        StringView Type;
        StringView Name;
        StringView Description;
        // The bitmask of the material domains (see DomainsSurface) that have this field (a field that a preprocessor
        // conditional guards is documented for the domains that use the matching feature of the material).
        uint32 Domains;
    };

    /// <summary>
    /// A structure that the material shader methods exchange with the engine, described with the layout of the material
    /// shader templates. A field that a preprocessor conditional guards exists only for the materials that enable the
    /// matching feature, and the layout of some of the structures depends on the material domain (see their notes).
    /// </summary>
    struct HookStructInfo
    {
        StringView Name;
        StringView Description;
        // The extra comment lines of the structure (the lines are separated by '\n'), written for every hooks template that uses it.
        StringView Notes;
        // The comment lines about the layout of the structure in the material domains (the lines are separated by '\n'),
        // written only for a hooks template that covers multiple material domains (the layout of a structure depends on them).
        StringView DomainNotes;
        const HookStructFieldInfo* Fields;
        int32 FieldsCount;
    };

    const HookStructFieldInfo Fields_Material[] =
    {
        { TEXT("float3"), TEXT("Color"), TEXT("the base color (albedo) of the surface"), DomainsAll },
        { TEXT("float3"), TEXT("Emissive"), TEXT("the light emitted by the surface (added on top of the shading)"), DomainsAll },
        { TEXT("float"), TEXT("Roughness"), TEXT("the micro-surface roughness (0 a mirror, 1 fully diffuse; the engine raises it to 0.04 at least)"), DomainsAll },
        { TEXT("float"), TEXT("Metalness"), TEXT("the metalness of the surface (0 a dielectric, 1 a metal; the engine clamps it to 0..1)"), DomainsAll },
        { TEXT("float"), TEXT("Specular"), TEXT("the F0 specular reflectance of a dielectric surface"), DomainsAll },
        { TEXT("float"), TEXT("AO"), TEXT("the ambient occlusion (1 nothing occluded; the engine clamps it to 0..1)"), DomainsAll },
        { TEXT("float"), TEXT("Opacity"), TEXT("the opacity of the surface (used by the blended materials)"), DomainsAll },
        { TEXT("float"), TEXT("Mask"), TEXT("the opacity mask (the depth pass clips the pixels below the mask threshold, use 1 when the material has no mask)"), DomainsAll },
        { TEXT("float3"), TEXT("TangentNormal"), TEXT("the normal in the tangent space of the surface (the flat surface is (0, 0, 1); the engine normalizes it and flips it by TwoSidedSign)"), DomainsAll },
        { TEXT("float3"), TEXT("WorldNormal"), TEXT("the normal in world space (set it instead of TangentNormal for a normal built from the world-space data)"), DomainsAll },
        { TEXT("float3"), TEXT("SubsurfaceColor"), TEXT("the color of the subsurface scattering (the Subsurface and Foliage shading models)"), DomainsSurfaceGeometry },
        { TEXT("float"), TEXT("Refraction"), TEXT("the refraction strength of a blended surface (drives the screen distortion)"), DomainsSurface | DomainsParticle | DomainsDeformable },
        { TEXT("float3"), TEXT("PositionOffset"), TEXT("the world-space offset of the vertex position (only the vertex stage hook fills it)"), DomainsSurface | DomainsTerrain | DomainsParticle | DomainsGUI | DomainsDeformable | DomainsVolumeParticle },
        { TEXT("float"), TEXT("TessellationMultiplier"), TEXT("the tessellation factor of the triangle (only the vertex stage hook fills it)"), DomainsSurfaceLike },
        { TEXT("float3"), TEXT("WorldDisplacement"), TEXT("the world-space displacement of the tessellated geometry (only the domain stage hook fills it)"), DomainsSurfaceLike },
        { TEXT("float4"), TEXT("CustomVSToPS[]"), TEXT("the custom vertex-to-pixel interpolators (only inside '#if USE_CUSTOM_VERTEX_INTERPOLATORS')"), DomainsVertexInterpolators },
    };

    const HookStructFieldInfo Fields_MaterialInput[] =
    {
        { TEXT("float3"), TEXT("WorldPosition"), TEXT("the world-space position of the shaded point"), DomainsAll },
        { TEXT("float"), TEXT("TwoSidedSign"), TEXT("+1 for a front-facing triangle, -1 for a back-facing one (flip the normal of the surface by it)"), DomainsAll },
        { TEXT("float2"), TEXT("TexCoords[MATERIAL_TEXCOORDS]"), TEXT("the texture coordinate channels (the macro TexCoord is TexCoords[0])"), DomainsSurface },
        { TEXT("float2"), TEXT("TexCoord"), TEXT("the texture coordinate of the surface"), DomainsAll & ~DomainsSurface },
        { TEXT("float2"), TEXT("LightmapUV"), TEXT("the lightmap texture coordinate (only inside '#if USE_LIGHTMAP')"), DomainsSurface | DomainsTerrain },
        { TEXT("half4"), TEXT("VertexColor"), TEXT("the color of the vertex (only inside '#if USE_VERTEX_COLOR'; read it with GetVertexColor(input), which also returns white when the material does not use the vertex color)"), DomainsSurface | DomainsDeformable | DomainsParticles | DomainsGUI | DomainsPostProcess },
        { TEXT("float3x3"), TEXT("TBN"), TEXT("the tangent basis of the surface (tangent, bitangent, normal; see TransformTangentVectorToWorld)"), DomainsAll },
        { TEXT("float4"), TEXT("SvPosition"), TEXT("the pixel position in the render target (SV_Position)"), DomainsAll },
        { TEXT("float3"), TEXT("PreSkinnedPosition"), TEXT("the position of the vertex before the skinning"), DomainsAll },
        { TEXT("float3"), TEXT("PreSkinnedNormal"), TEXT("the normal of the vertex before the skinning"), DomainsAll },
        { TEXT("uint"), TEXT("ParticleIndex"), TEXT("the index of the particle instance (reads the attributes of the particle from ParticlesData)"), DomainsParticles },
        { TEXT("float3"), TEXT("InstanceOrigin"), TEXT("the origin of the particle instance"), DomainsParticles },
        { TEXT("float"), TEXT("InstanceParams"), TEXT("the parameters of the particle instance (x the PerInstanceRandom value)"), DomainsParticles },
        { TEXT("float2"), TEXT("CustomData"), TEXT("the data of the GUI geometry (x its type, y its features mask)"), DomainsGUI },
        { TEXT("float4"), TEXT("TexCoord_DDX_DDY"), TEXT("the derivatives of the decal texture coordinates (xy the ddx, zw the ddy)"), DomainsDecal },
        { TEXT("float"), TEXT("HolesMask"), TEXT("the mask of the holes of the terrain layer (the terrain clips the pixels with a lower value)"), DomainsTerrain },
        { TEXT("float4"), TEXT("Layers[TERRAIN_LAYERS_DATA_SIZE]"), TEXT("the data of the terrain layers (only inside '#if USE_TERRAIN_LAYERS')"), DomainsTerrain },
        { TEXT("uint"), TEXT("ObjectIndex"), TEXT("the index of the drawn object in the objects buffer"), DomainsSurface },
        { TEXT("ObjectData"), TEXT("Object"), TEXT("the data of the drawn object (its transforms and per-instance values)"), DomainsSurface | DomainsTerrain },
        { TEXT("float4"), TEXT("CustomVSToPS[]"), TEXT("the custom vertex-to-pixel interpolators (only inside '#if USE_CUSTOM_VERTEX_INTERPOLATORS')"), DomainsVertexInterpolators },
    };

    const HookStructFieldInfo Fields_GeometryData[] =
    {
        { TEXT("float3"), TEXT("WorldPosition"), TEXT("the world-space position of the vertex / pixel"), DomainsSurfaceGeometry },
        { TEXT("float4"), TEXT("TexCoords01"), TEXT("the texture coordinate channels 0 (xy) and 1 (zw)"), DomainsSurface },
        { TEXT("float4"), TEXT("TexCoords23"), TEXT("the texture coordinate channels 2 (xy) and 3 (zw)"), DomainsSurface },
        { TEXT("float2"), TEXT("TexCoord"), TEXT("the texture coordinate of the surface"), DomainsFlatGeometryData },
        { TEXT("float2"), TEXT("LightmapUV"), TEXT("the lightmap texture coordinate"), DomainsSurface | DomainsTerrain },
        { TEXT("half4"), TEXT("VertexColor"), TEXT("the color of the vertex (only inside '#if USE_VERTEX_COLOR')"), DomainsSurface | DomainsDeformable },
        { TEXT("float3"), TEXT("WorldNormal"), TEXT("the world-space normal of the surface"), DomainsSurfaceGeometry },
        { TEXT("float4"), TEXT("WorldTangent"), TEXT("the world-space tangent (xyz) and the sign of the bitangent (w)"), DomainsSurface | DomainsDeformable },
        { TEXT("float3"), TEXT("PrevWorldPosition"), TEXT("the world-space position of the previous frame (the motion vectors)"), DomainsSurface },
        { TEXT("nointerpolation uint"), TEXT("ObjectIndex"), TEXT("the index of the drawn object"), DomainsSurface },
        { TEXT("float"), TEXT("HolesMask"), TEXT("the mask of the holes of the terrain layer (the terrain clips the pixels with a lower value)"), DomainsTerrain },
        { TEXT("float4"), TEXT("Layers[TERRAIN_LAYERS_DATA_SIZE]"), TEXT("the data of the terrain layers (only inside '#if USE_TERRAIN_LAYERS')"), DomainsTerrain },
    };

    const HookStructFieldInfo Fields_ObjectData[] =
    {
        { TEXT("float4x4"), TEXT("WorldMatrix"), TEXT("the local-to-world transform of the object"), DomainsSurface | DomainsTerrain },
        { TEXT("float4x4"), TEXT("PrevWorldMatrix"), TEXT("the local-to-world transform of the previous frame (the motion vectors)"), DomainsSurface | DomainsTerrain },
        { TEXT("float3"), TEXT("GeometrySize"), TEXT("the size of the geometry bounds of the object"), DomainsSurface | DomainsTerrain },
        { TEXT("float"), TEXT("WorldDeterminantSign"), TEXT("the sign of the determinant of the world transform (-1 for a mirrored object)"), DomainsSurface | DomainsTerrain },
        { TEXT("float4"), TEXT("LightmapArea"), TEXT("the lightmap region of the object (xy the scale, zw the offset)"), DomainsSurface | DomainsTerrain },
        { TEXT("float"), TEXT("LODDitherFactor"), TEXT("the dither factor of the current LOD transition"), DomainsSurface | DomainsTerrain },
        { TEXT("float"), TEXT("PerInstanceRandom"), TEXT("a random value of the drawn instance"), DomainsSurface | DomainsTerrain },
        { TEXT("uint"), TEXT("SkinningOffset"), TEXT("the offset of the skinning matrices of the object (the skinned meshes)"), DomainsSurface | DomainsTerrain },
        { TEXT("int"), TEXT("PrevBonesOffset"), TEXT("the offset of the skinning matrices of the previous frame"), DomainsSurface | DomainsTerrain },
    };

    const HookStructFieldInfo Fields_PixelInput[] =
    {
        { TEXT("float4"), TEXT("Position"), TEXT("the pixel position in the render target (SV_Position)"), DomainsSurfaceLike | DomainsFlatStages | DomainsPostProcess },
        { TEXT("GeometryData"), TEXT("Geometry"), TEXT("the data of the geometry interpolated at this pixel"), DomainsSurfaceGeometry },
        { TEXT("float3"), TEXT("WorldPosition"), TEXT("the world-space position of the shaded pixel"), DomainsParticle | DomainsGUI | DomainsPostProcess },
        { TEXT("float2"), TEXT("TexCoord"), TEXT("the texture coordinate of the shaded pixel"), DomainsParticle | DomainsGUI | DomainsPostProcess },
        { TEXT("uint"), TEXT("ParticleIndex"), TEXT("the index of the particle instance (reads the attributes of the particle from ParticlesData)"), DomainsParticle },
        { TEXT("half4"), TEXT("VertexColor"), TEXT("the color of the vertex (only inside '#if USE_VERTEX_COLOR')"), DomainsFlatStages },
        { TEXT("float3x3"), TEXT("TBN"), TEXT("the tangent basis of the surface (tangent, bitangent, normal; see TransformTangentVectorToWorld)"), DomainsParticle },
        { TEXT("nointerpolation float3"), TEXT("InstanceOrigin"), TEXT("the origin of the particle instance"), DomainsParticle },
        { TEXT("nointerpolation float"), TEXT("InstanceParams"), TEXT("the parameters of the particle instance (x the PerInstanceRandom value)"), DomainsParticle },
        { TEXT("float2"), TEXT("WindowPos"), TEXT("the position of the pixel in the window space"), DomainsGUI },
        { TEXT("float4"), TEXT("ClipExtents"), TEXT("the extents of the clipping rectangle of the GUI geometry"), DomainsGUI },
        { TEXT("float2"), TEXT("ClipOrigin"), TEXT("the origin of the clipping rectangle of the GUI geometry"), DomainsGUI },
        { TEXT("float2"), TEXT("CustomData"), TEXT("the data of the GUI geometry (x its type, y its features mask)"), DomainsGUI },
        { TEXT("float4"), TEXT("CustomVSToPS[]"), TEXT("the custom vertex-to-pixel interpolators (only inside '#if USE_CUSTOM_VERTEX_INTERPOLATORS')"), DomainsSurfaceLike | DomainsFlatStages },
        { TEXT("bool"), TEXT("IsFrontFace"), TEXT("true for a front-facing triangle (SV_IsFrontFace)"), DomainsSurfaceLike | DomainsFlatStages | DomainsPostProcess },
    };

    const HookStructFieldInfo Fields_VertexOutput[] =
    {
        { TEXT("float4"), TEXT("Position"), TEXT("the clip-space position of the vertex (SV_Position)"), DomainsSurfaceLike | DomainsFlatStages },
        { TEXT("GeometryData"), TEXT("Geometry"), TEXT("the data of the geometry of the vertex (the pixel shader reads it)"), DomainsSurfaceGeometry },
        { TEXT("float3"), TEXT("WorldPosition"), TEXT("the world-space position of the vertex"), DomainsFlatStages },
        { TEXT("float2"), TEXT("TexCoord"), TEXT("the texture coordinate of the vertex"), DomainsFlatStages },
        { TEXT("uint"), TEXT("ParticleIndex"), TEXT("the index of the particle instance (the pixel shader reads the attributes of the particle)"), DomainsParticle },
        { TEXT("half4"), TEXT("VertexColor"), TEXT("the color of the vertex (only inside '#if USE_VERTEX_COLOR')"), DomainsFlatStages },
        { TEXT("float3x3"), TEXT("TBN"), TEXT("the tangent basis of the surface (tangent, bitangent, normal; see TransformTangentVectorToWorld)"), DomainsParticle },
        { TEXT("nointerpolation float3"), TEXT("InstanceOrigin"), TEXT("the origin of the particle instance"), DomainsParticle },
        { TEXT("nointerpolation float"), TEXT("InstanceParams"), TEXT("the parameters of the particle instance (x the PerInstanceRandom value)"), DomainsParticle },
        { TEXT("float2"), TEXT("WindowPos"), TEXT("the position of the vertex in the window space"), DomainsGUI },
        { TEXT("float4"), TEXT("ClipExtents"), TEXT("the extents of the clipping rectangle of the GUI geometry"), DomainsGUI },
        { TEXT("float2"), TEXT("ClipOrigin"), TEXT("the origin of the clipping rectangle of the GUI geometry"), DomainsGUI },
        { TEXT("float2"), TEXT("CustomData"), TEXT("the data of the GUI geometry (x its type, y its features mask)"), DomainsGUI },
        { TEXT("float4"), TEXT("CustomVSToPS[]"), TEXT("the custom vertex-to-pixel interpolators (only inside '#if USE_CUSTOM_VERTEX_INTERPOLATORS')"), DomainsSurfaceLike | DomainsFlatStages },
        { TEXT("float"), TEXT("TessellationMultiplier"), TEXT("the tessellation factor of the triangle (the TESS semantic; only inside '#if USE_TESSELLATION')"), DomainsSurfaceLike },
    };

    const HookStructFieldInfo Fields_ModelInput[] =
    {
        { TEXT("float3"), TEXT("Position"), TEXT("the local-space position of the vertex (POSITION)"), DomainsMesh },
        { TEXT("float2"), TEXT("TexCoord0..3"), TEXT("the texture coordinate channels (TEXCOORD0..3; the channel exists when the material uses it, MATERIAL_TEXCOORDS)"), DomainsMesh },
        { TEXT("float2"), TEXT("LightmapUV"), TEXT("the lightmap texture coordinate (LIGHTMAP)"), DomainsSurface | DomainsTerrain },
        { TEXT("float4"), TEXT("Normal"), TEXT("the local-space normal of the vertex (xyz) and the sign of the skinning tangent (w) (NORMAL)"), DomainsMesh },
        { TEXT("float4"), TEXT("Tangent"), TEXT("the local-space tangent of the vertex (TANGENT)"), DomainsMesh },
        { TEXT("half4"), TEXT("Color"), TEXT("the color of the vertex (COLOR; only inside '#if USE_VERTEX_COLOR')"), DomainsMesh },
        { TEXT("uint"), TEXT("ObjectIndex"), TEXT("the index of the drawn object (ATTRIBUTE0; only inside '#if USE_INSTANCING')"), DomainsMesh },
    };

    const HookStructFieldInfo Fields_ModelInputPosOnly[] =
    {
        { TEXT("float3"), TEXT("Position"), TEXT("the local-space position of the vertex (POSITION)"), DomainsMesh },
        { TEXT("uint"), TEXT("ObjectIndex"), TEXT("the index of the drawn object (ATTRIBUTE0; only inside '#if USE_INSTANCING')"), DomainsMesh },
    };

    const HookStructFieldInfo Fields_ModelInputSkinned[] =
    {
        { TEXT("float3"), TEXT("Position"), TEXT("the local-space position of the vertex (POSITION)"), DomainsSurface },
        { TEXT("float2"), TEXT("TexCoord0..3"), TEXT("the texture coordinate channels (TEXCOORD0..3; the channel exists when the material uses it, MATERIAL_TEXCOORDS)"), DomainsSurface },
        { TEXT("float4"), TEXT("Normal"), TEXT("the local-space normal of the vertex (xyz) and the sign of the skinning tangent (w) (NORMAL)"), DomainsSurface },
        { TEXT("float4"), TEXT("Tangent"), TEXT("the local-space tangent of the vertex (TANGENT)"), DomainsSurface },
        { TEXT("half4"), TEXT("Color"), TEXT("the color of the vertex (COLOR; only inside '#if USE_VERTEX_COLOR')"), DomainsSurface },
        { TEXT("uint4"), TEXT("BlendIndices"), TEXT("the indices of the bones that skin the vertex (BLENDINDICES)"), DomainsSurface },
        { TEXT("float4"), TEXT("BlendWeights"), TEXT("the weights of the bones that skin the vertex (BLENDWEIGHTS)"), DomainsSurface },
        { TEXT("uint"), TEXT("ObjectIndex"), TEXT("the index of the drawn object (ATTRIBUTE0; only inside '#if USE_INSTANCING')"), DomainsSurface },
    };

    const HookStructFieldInfo Fields_Render2DVertex[] =
    {
        { TEXT("float2"), TEXT("Position"), TEXT("the position of the vertex in the window space (POSITION0)"), DomainsGUI },
        { TEXT("float2"), TEXT("TexCoord"), TEXT("the texture coordinate of the vertex (TEXCOORD0)"), DomainsGUI },
        { TEXT("float4"), TEXT("Color"), TEXT("the color of the vertex (COLOR0)"), DomainsGUI },
        { TEXT("float4"), TEXT("CustomDataAndClipOrigin"), TEXT("the data of the GUI geometry (x its type, y its features mask, zw the origin of its clipping rectangle)"), DomainsGUI },
        { TEXT("float4"), TEXT("ClipExtents"), TEXT("the extents of the clipping rectangle of the GUI geometry (TEXCOORD2)"), DomainsGUI },
    };

    const HookStructFieldInfo Fields_SpriteInput[] =
    {
        { TEXT("float2"), TEXT("Position"), TEXT("the corner of the sprite quad (-1..1; POSITION)"), DomainsParticle },
        { TEXT("float2"), TEXT("TexCoord"), TEXT("the texture coordinate of the corner (TEXCOORD)"), DomainsParticle },
    };

    const HookStructFieldInfo Fields_RibbonInput[] =
    {
        { TEXT("uint"), TEXT("Order"), TEXT("the position of the vertex in the ribbon strip (TEXCOORD0)"), DomainsParticle },
        { TEXT("uint"), TEXT("ParticleIndex"), TEXT("the index of the particle that owns the vertex (TEXCOORD1)"), DomainsParticle },
        { TEXT("uint"), TEXT("PrevParticleIndex"), TEXT("the index of the particle of the previous frame (TEXCOORD2; the motion vectors)"), DomainsParticle },
        { TEXT("float"), TEXT("Distance"), TEXT("the distance along the ribbon strip (TEXCOORD3)"), DomainsParticle },
    };

    const HookStructFieldInfo Fields_VS2PS[] =
    {
        { TEXT("float4"), TEXT("SvPosition"), TEXT("the clip-space position of the vertex (SV_Position; the decal pixel shader samples the depth buffer at it to get the surface under the decal)"), DomainsDecal },
        { TEXT("float3"), TEXT("VertexPosition"), TEXT("the position of the vertex in the decal space (-0.5..0.5; TEXCOORD0; the engine uses it as the PreSkinnedPosition of the material)"), DomainsDecal },
    };

    const HookStructFieldInfo Fields_QuadGS2PS[] =
    {
        { TEXT("Quad_VS2PS"), TEXT("Vertex"), TEXT("the quad vertex (float4 Position : SV_Position the position of the grid cell, noperspective float2 TexCoord : TEXCOORD0)"), DomainsVolumeParticle },
        { TEXT("uint"), TEXT("LayerIndex"), TEXT("the slice of the volumetric fog grid (SV_RenderTargetArrayIndex)"), DomainsVolumeParticle },
    };

    /// <summary>
    /// The structures that the material shader hooks exchange with the engine, used by the shader hooks template.
    /// A hook mentions the names of the structures that it uses in its input and output docs (MaterialShaderHookInfo). A
    /// field that a material shader template or Source/Shaders/MaterialCommon.hlsl declares only inside of a preprocessor
    /// conditional has to name that condition in its doc (a shader hook that reads it does not compile for a material
    /// without that feature; see the test 'Material shader hooks template names the condition of a field of a structure').
    /// </summary>
    const HookStructInfo Structs[] =
    {
        {
            TEXT("Material"), TEXT("the material properties returned by the GetMaterialVS, GetMaterialDS and GetMaterialPS hooks"),
            TEXT("The engine post-processes the value returned by GetMaterialPS (see FinalizeMaterialPS): it uses WorldNormal "
                 "when the hook sets one, otherwise it normalizes TangentNormal, flips the normal of the surface for the "
                 "two-sided rendering, and clamps Metalness, Roughness (0.04 at least), AO and Opacity. Initialize the struct "
                 "with 'Material material = (Material)0;' so every field has a value."),
            StringView::Empty,
            Fields_Material, ARRAY_COUNT(Fields_Material),
        },
        {
            TEXT("MaterialInput"), TEXT("the input of the GetMaterialVS, GetMaterialDS and GetMaterialPS hooks (the engine builds it from the pixel data)"),
            TEXT("The pixel shader templates of the pixel shader stages build it with GetMaterialInput(input)."),
            TEXT("The fields depend on the material domain: Particle and VolumeParticle use a single TexCoord instead of "
                 "TexCoords and add ParticleIndex, InstanceOrigin and InstanceParams, GUI adds CustomData, Decal adds "
                 "TexCoord_DDX_DDY (the derivatives of the texture coordinates), Terrain uses TexCoord, HolesMask and Layers "
                 "instead of TexCoords, ObjectIndex and LightmapUV."),
            Fields_MaterialInput, ARRAY_COUNT(Fields_MaterialInput),
        },
        {
            TEXT("GeometryData"), TEXT("the data of the geometry that the engine passes through the shader stages up to the pixel shader (a member of VertexOutput and PixelInput)"),
            StringView::Empty,
            TEXT("The Terrain and Deformable templates use a single TexCoord (Terrain also LightmapUV, WorldNormal and "
                 "HolesMask) instead of the texture coordinate channels pairs and the world-space tangent of the Surface template."),
            Fields_GeometryData, ARRAY_COUNT(Fields_GeometryData),
        },
        {
            TEXT("ObjectData"), TEXT("the data of the drawn object (a member of MaterialInput, loaded by LoadObject(ObjectsBuffer, input.ObjectIndex))"),
            StringView::Empty,
            StringView::Empty,
            Fields_ObjectData, ARRAY_COUNT(Fields_ObjectData),
        },
        {
            TEXT("PixelInput"), TEXT("the interpolants of the shaded pixel (the input of the pixel shader entry points)"),
            StringView::Empty,
            TEXT("The Particle and GUI domains use a flat layout (WorldPosition, TexCoord, ParticleIndex, TBN, ClipExtents "
                 "and other members) instead of the Geometry member, and the PostProcess domain uses a small layout (Position, WorldPosition, TexCoord, IsFrontFace)."),
            Fields_PixelInput, ARRAY_COUNT(Fields_PixelInput),
        },
        {
            TEXT("VertexOutput"), TEXT("the data that a vertex shader entry point passes to the pixel shader"),
            StringView::Empty,
            TEXT("The Particle and GUI domains use a flat layout (WorldPosition, TexCoord, ParticleIndex, TBN, ClipExtents "
                 "and other members) instead of the Geometry member."),
            Fields_VertexOutput, ARRAY_COUNT(Fields_VertexOutput),
        },
        {
            TEXT("ModelInput"), TEXT("the data of a drawn mesh vertex (the input of a mesh vertex shader)"),
            StringView::Empty,
            TEXT("The terrain vertex shader of the engine uses its own TerrainVertexInput structure (the hook VS of the Terrain "
                 "domain matches this hook by the method name only)."),
            Fields_ModelInput, ARRAY_COUNT(Fields_ModelInput),
        },
        {
            TEXT("ModelInput_PosOnly"), TEXT("the position of a drawn vertex (the input of the depth pass vertex shader)"),
            StringView::Empty,
            StringView::Empty,
            Fields_ModelInputPosOnly, ARRAY_COUNT(Fields_ModelInputPosOnly),
        },
        {
            TEXT("ModelInput_Skinned"), TEXT("the data of a drawn skinned mesh vertex (the input of the skinning vertex shader)"),
            StringView::Empty,
            StringView::Empty,
            Fields_ModelInputSkinned, ARRAY_COUNT(Fields_ModelInputSkinned),
        },
        {
            TEXT("Render2DVertex"), TEXT("the data of a drawn GUI vertex (the input of the GUI vertex shader)"),
            StringView::Empty,
            StringView::Empty,
            Fields_Render2DVertex, ARRAY_COUNT(Fields_Render2DVertex),
        },
        {
            TEXT("SpriteInput"), TEXT("the data of a corner of a sprite particle (the input of the sprite particles vertex shader)"),
            StringView::Empty,
            StringView::Empty,
            Fields_SpriteInput, ARRAY_COUNT(Fields_SpriteInput),
        },
        {
            TEXT("RibbonInput"), TEXT("the data of a ribbon particle vertex (the input of the ribbon particles vertex shader)"),
            StringView::Empty,
            StringView::Empty,
            Fields_RibbonInput, ARRAY_COUNT(Fields_RibbonInput),
        },
        {
            TEXT("VS2PS"), TEXT("the data that the decal vertex shader passes to the decal pixel shader"),
            StringView::Empty,
            TEXT("The decal pixel shader of the engine declares this structure in the material shader template, so an "
                 "implemented VS_Decal or PS_Decal hook can use it (the two methods exchange their data through it)."),
            Fields_VS2PS, ARRAY_COUNT(Fields_VS2PS),
        },
        {
            TEXT("Quad_GS2PS"), TEXT("the data of a cell of the volumetric fog grid (the input of the volumetric particles pixel shader)"),
            StringView::Empty,
            StringView::Empty,
            Fields_QuadGS2PS, ARRAY_COUNT(Fields_QuadGS2PS),
        },
    };

    // The column at which the documentation of a hooks template wraps (see AppendWrapped). The comment prefix of a
    // line counts into it, so the text of a deeply indented value wraps earlier.
    const int32 DocColumn = 100;

    // The separator line of a documentation section of a hooks template (the GLOBALS section and every hook)
    const Char* const DocSectionSeparator = TEXT("// =================================================================================================");

    // Appends the commented default implementation of a hook (the lines of the code are separated by '\n'). An empty line
    // of the code is written as an empty comment, so that uncommenting the code of a hook keeps the layout of the code of
    // the material shader template.
    // Note: it does not wrap the text, use AppendWrapped for the prose of the documentation.
    void AppendDocLines(StringBuilder& code, const StringView& text, const StringView& prefix)
    {
        const int32 length = text.Length();
        int32 index = 0;
        while (index < length)
        {
            int32 end = index;
            while (end < length && text[end] != TEXT('\n'))
                end++;
            const StringView line(text.Get() + index, end - index);
            code.Append(prefix);
            code.Append(line);
            code.AppendLine();
            index = end + 1;
        }
    }

    // Appends the names of the material domains of a mask, separated by commas (see DomainNames)
    void AppendDomainNames(StringBuilder& code, const uint32 domainsMask)
    {
        bool first = true;
        for (uint32 d = 0; d < (uint32)ARRAY_COUNT(DomainNames) && (1u << d) <= domainsMask; d++)
        {
            if ((domainsMask & (1u << d)) == 0)
                continue;
            if (!first)
                code.Append(TEXT(", "));
            code.Append(DomainNames[d]);
            first = false;
        }
    }

    // Appends the documentation of a hooks template, wrapped to fit into the DocColumn (the words of the text are
    // separated by spaces, its lines by '\n'). The prefix goes in front of the first line of every text line, the
    // continuation prefix in front of the lines that the wrapping adds (so that the wrapped text does not look like
    // another value). A word longer than the column is written as it is.
    void AppendWrapped(StringBuilder& code, const StringView& text, const StringView& prefix, const StringView& continuation)
    {
        const int32 length = text.Length();
        int32 index = 0;
        while (index < length)
        {
            int32 end = index;
            while (end < length && text[end] != TEXT('\n'))
                end++;
            const StringView line(text.Get() + index, end - index);
            index = end + 1;

            int32 start = 0;
            bool first = true;
            while (start < line.Length())
            {
                const StringView& marker = first ? prefix : continuation;

                // Find the end of the chunk that fits into the column (break at the last space before it)
                int32 chunk = line.Length();
                if (marker.Length() + (chunk - start) > DocColumn)
                {
                    const int32 limit = Math::Min(line.Length() - 1, start + Math::Max(1, DocColumn - marker.Length()));
                    chunk = -1;
                    for (int32 c = limit; c > start; c--)
                    {
                        if (line[c] == TEXT(' '))
                        {
                            chunk = c;
                            break;
                        }
                    }

                    if (chunk == -1)
                    {
                        // A single word that does not fit into the column (write it as it is)
                        chunk = start;
                        while (chunk < line.Length() && line[chunk] != TEXT(' '))
                            chunk++;
                    }
                }

                code.Append(marker);
                code.Append(StringView(line.Get() + start, chunk - start));
                code.AppendLine();

                // Keep going after the space that the chunk breaks at
                start = chunk < line.Length() ? chunk + 1 : chunk;
                first = false;
            }
        }
    }

    // The comment prefix of a documentation line, by the indentation level (see AppendStructFields)
    StringView GetDocPrefix(const int32 indent)
    {
        static const StringView prefixes[] =
        {
            TEXT("//"), TEXT("//   "), TEXT("//     "), TEXT("//       "), TEXT("//         "),
        };

        return prefixes[Math::Min(indent, (int32)ARRAY_COUNT(prefixes) - 1)];
    }

    // The comment prefix of a line that the wrapping of a documentation line adds, by the indentation level of the
    // value that it documents (it is deeper than its value and shallower than the fields under it, see GetDocPrefix)
    StringView GetDocContinuation(const int32 indent)
    {
        static const StringView continuations[] =
        {
            TEXT("// "), TEXT("//    "), TEXT("//      "), TEXT("//        "), TEXT("//           "),
        };

        return continuations[Math::Min(indent, (int32)ARRAY_COUNT(continuations) - 1)];
    }

    // Gets the documented structure of the given name (returns nullptr when the structure is not documented)
    const HookStructInfo* FindStructInfo(const StringView& name)
    {
        if (name.IsEmpty())
            return nullptr;

        for (int32 s = 0; s < ARRAY_COUNT(Structs); s++)
        {
            if (Structs[s].Name == name)
                return &Structs[s];
        }

        return nullptr;
    }

    // Checks if a documented structure has any field in the given material domains (the layout of a structure depends on them)
    bool HasStructFields(const HookStructInfo& structure, const uint32 domainsMask)
    {
        for (int32 f = 0; f < structure.FieldsCount; f++)
        {
            if ((structure.Fields[f].Domains & domainsMask) != 0)
                return true;
        }

        return false;
    }

    // Appends the names of the material domains of a documented field that does not exist in every domain of the file, as ' [Surface, Terrain]'
    void AppendFieldDomainsSuffix(StringBuilder& code, const uint32 domains, const uint32 domainsMask)
    {
        code.Append(TEXT(" ["));

        bool first = true;
        for (uint32 d = 0; d < (uint32)ARRAY_COUNT(DomainNames); d++)
        {
            const uint32 flag = 1u << d;
            if ((domains & flag) == 0 || (domainsMask & flag) == 0)
                continue;
            if (!first)
                code.Append(TEXT(", "));
            code.Append(DomainNames[d]);
            first = false;
        }

        code.Append(TEXT("]"));
    }

    // Appends the fields of a documented structure that exist in the given material domains, as '<type> <name> - <description>'
    // lines (the types of the fields of a structure are padded, so that the names of the fields start at the same
    // column), and the fields of the structures of its members (a member of a structure is a structure of its own, eg.
    // 'input.Geometry' of the pixel input). A field that only some of the domains of the file has gets their names appended.
    // The notes of a structure (the layout of its domain) are appended for the structure that a value uses, not for its members.
    void AppendStructFields(StringBuilder& code, const int32 indent, const HookStructInfo& structure, const int32 maxDepth, const bool withNotes, const uint32 domainsMask)
    {
        const StringView prefix = GetDocPrefix(indent);

        // The names of the fields of a structure start at the same column, after its longest type (the type of a field
        // goes first, as in the declaration of the field, so that the user reads the field of the structure as he
        // writes it)
        int32 typeWidth = 0;
        for (int32 f = 0; f < structure.FieldsCount; f++)
        {
            if ((structure.Fields[f].Domains & domainsMask) != 0)
                typeWidth = Math::Max(typeWidth, structure.Fields[f].Type.Length());
        }

        for (int32 f = 0; f < structure.FieldsCount; f++)
        {
            const auto& field = structure.Fields[f];
            if ((field.Domains & domainsMask) == 0)
                continue;

            // The text of the field ('<type> <name> - <description>'), wrapped to the column of the documentation
            StringBuilder line(256);
            line.Append(field.Type);
            for (int32 c = field.Type.Length(); c < typeWidth; c++)
                line.Append(TEXT(' '));
            line.Append(TEXT(" "));
            line.Append(field.Name);
            line.Append(TEXT(" - "));
            line.Append(field.Description);
            if ((field.Domains & domainsMask) != domainsMask)
                AppendFieldDomainsSuffix(line, field.Domains, domainsMask);

            AppendWrapped(code, StringView(*line, line.Length()), prefix, GetDocContinuation(indent));

            if (maxDepth > 0)
            {
                // The type of a member is the first word of its type (eg. 'nointerpolation uint' has no structure)
                const int32 typeEnd = field.Type.Find(TEXT(' '));
                const StringView type = typeEnd == -1 ? field.Type : StringView(field.Type.Get(), typeEnd);
                const HookStructInfo* member = FindStructInfo(type);
                if (member && HasStructFields(*member, domainsMask))
                    AppendStructFields(code, indent + 1, *member, maxDepth - 1, false, domainsMask);
            }
        }

        if (!structure.Notes.IsEmpty())
            AppendWrapped(code, structure.Notes, prefix, GetDocContinuation(indent));
        if (withNotes && !structure.DomainNotes.IsEmpty())
            AppendWrapped(code, structure.DomainNotes, prefix, GetDocContinuation(indent));
    }

    // Appends the documentation lines of the parameters or of the result of a hook. Every line describes a value as
    // '<type> <name> - <description>', and when the type of a value is a documented structure, the fields of that
    // structure and of its members are listed under the value (only the fields of the material domains of the file).
    void AppendHookValueDocs(StringBuilder& code, const StringView& text, const int32 indent, const uint32 domainsMask)
    {
        const int32 maxStructDepth = 2; // The structure of a value and the structures of its members
        const bool multiDomain = (domainsMask & (domainsMask - 1)) != 0; // The template covers multiple material domains (the layout of a structure depends on them)
        const StringView prefix = GetDocPrefix(indent);
        const int32 length = text.Length();
        int32 index = 0;
        while (index < length)
        {
            int32 end = index;
            while (end < length && text[end] != TEXT('\n'))
                end++;
            const StringView line(text.Get() + index, end - index);
            if (!line.IsEmpty())
            {
                AppendWrapped(code, line, prefix, GetDocContinuation(indent));

                // The type of the value is the first word of its documentation line
                const int32 typeEnd = line.Find(TEXT(' '));
                const StringView type = typeEnd == -1 ? line : StringView(line.Get(), typeEnd);
                const HookStructInfo* structure = FindStructInfo(type);
                if (structure && HasStructFields(*structure, domainsMask))
                    AppendStructFields(code, indent + 1, *structure, maxStructDepth - 1, multiDomain, domainsMask);
            }
            index = end + 1;
        }
    }
    FORCE_INLINE bool IsSpaceChar(const Char c)
    {
        return c == TEXT(' ') || c == TEXT('\t') || c == TEXT('\r') || c == TEXT('\n');
    }

    FORCE_INLINE bool IsIdentifierStart(const Char c)
    {
        return (c >= TEXT('a') && c <= TEXT('z')) || (c >= TEXT('A') && c <= TEXT('Z')) || c == TEXT('_');
    }

    FORCE_INLINE bool IsIdentifierChar(const Char c)
    {
        return IsIdentifierStart(c) || (c >= TEXT('0') && c <= TEXT('9'));
    }

    int32 SkipSpaces(const Char* text, const int32 length, int32 index)
    {
        while (index < length && IsSpaceChar(text[index]))
            index++;
        return index;
    }

    // Adds the type of a single method parameter to the result (drops the parameter name, the input/output qualifiers and the output semantic).
    void AddParamType(const StringView& param, StringBuilder& result, bool& hasPrev)
    {
        // Skip the preprocessor lines (the parameters list of some of the material shader methods is conditional)
        const StringView text = param.Trim();
        if (text.IsEmpty() || text.StartsWith(TEXT("#"), StringSearchCase::CaseSensitive))
            return;

        // Drop the output semantic (eg. 'input.SvPosition : SV_Position')
        const int32 semanticIndex = text.Find(TEXT(':'));
        const StringView typeText = semanticIndex == -1 ? text : StringView(text.Get(), semanticIndex).Trim();

        // Split into tokens
        Array<StringView> tokens;
        int32 index = 0;
        const int32 length = typeText.Length();
        while (index < length)
        {
            index = SkipSpaces(typeText.Get(), length, index);
            const int32 start = index;
            while (index < length && (IsIdentifierChar(typeText[index]) || typeText[index] == TEXT('<') || typeText[index] == TEXT('>')))
                index++;
            if (index > start)
                tokens.Add(StringView(typeText.Get() + start, index - start));
            else
                break;
        }

        // Drop the input/output qualifiers
        while (tokens.Count() > 0 && (tokens[0] == TEXT("in") || tokens[0] == TEXT("out") || tokens[0] == TEXT("inout") || tokens[0] == TEXT("const")))
            tokens.RemoveAt(0);

        // Drop the parameter name (the last token)
        if (tokens.Count() > 1)
            tokens.RemoveAt(tokens.Count() - 1);

        if (tokens.Count() == 0)
            return;

        if (hasPrev)
            result.Append(TEXT(", "));
        for (auto& token : tokens)
            result.Append(token);
        hasPrev = true;
    }

    // Extracts the parameters types of a method parameters list (used to match the expected signature of a shader hook).
    String GetParamsTypes(const StringView& params)
    {
        StringBuilder result(params.Length());
        bool hasPrev = false;
        int32 depth = 0;
        int32 partStart = 0;
        const int32 length = params.Length();
        for (int32 i = 0; i <= length; i++)
        {
            const bool isLast = i == length;
            const Char c = isLast ? TEXT('\0') : params[i];
            bool split = isLast;
            if (!isLast)
            {
                if (c == TEXT('('))
                    depth++;
                else if (c == TEXT(')'))
                    depth--;
                else if (c == TEXT(',') && depth == 0)
                    split = true;
            }

            if (split)
            {
                AddParamType(StringView(params.Get() + partStart, i - partStart), result, hasPrev);
                partStart = i + 1;
            }
        }
        return result.ToString();
    }

    // Normalizes the text to a single line (used to display the signature of a method found in the shader source file).
    String ToSingleLine(const StringView& text)
    {
        StringBuilder result(text.Length());
        const int32 length = text.Length();
        int32 i = 0;
        while (i < length)
        {
            if (IsSpaceChar(text[i]))
            {
                // Replace the whitespace with a single space
                i = SkipSpaces(text.Get(), length, i);
                if (result.Length() > 0)
                    result.Append(TEXT(" "));
                continue;
            }

            const int32 start = i;
            while (i < length && !IsSpaceChar(text[i]))
                i++;
            result.Append(StringView(text.Get() + start, i - start));
        }
        return result.ToString();
    }

    // Gets the number of the line of the shader source code that contains the given character (the first line is 1).
    int32 GetLineNumber(const Char* text, const int32 index)
    {
        int32 line = 1;
        for (int32 i = 0; i < index; i++)
        {
            if (text[i] == TEXT('\n'))
                line++;
        }
        return line;
    }

    // Parses the components of the value of a float4 resource directive (eg. '250, 100, 0.2, 1'). Returns true if failed.
    bool ParseResourceValue(const StringView& text, Float4& value)
    {
        const Char* chars = text.Get();
        const int32 length = text.Length();
        int32 index = 0;
        int32 component = 0;
        while (true)
        {
            // Skip the spaces and the commas between the components
            while (index < length && (IsSpaceChar(chars[index]) || chars[index] == TEXT(',')))
                index++;
            if (index >= length)
                break;
            if (component >= 4)
                return true;

            // Read the text of the next component
            const int32 start = index;
            while (index < length && !IsSpaceChar(chars[index]) && chars[index] != TEXT(','))
                index++;

            const String token(chars + start, index - start);
            float parsed;
            if (StringUtils::Parse(token.Get(), &parsed))
                return true;

            switch (component++)
            {
            case 0:
                value.X = parsed;
                break;
            case 1:
                value.Y = parsed;
                break;
            case 2:
                value.Z = parsed;
                break;
            default:
                value.W = parsed;
                break;
            }
        }

        return component == 0;
    }

    // Checks if the directive at the given index declares a material resource. The '@' of a directive has to follow the
    // marker of a '//' comment line, and the line has to have nothing in front of that marker but spaces (the indentation
    // of a declaration does not matter, its shape does). A material shader hooks template writes the examples of its
    // documentation with a second comment marker, so that a commented example documents a directive instead of declaring a
    // resource of the file that documents it (see CreateTemplate).
    bool IsResourceDirectiveLine(const Char* text, const int32 index)
    {
        // The spaces between the '@' of the directive and the marker of the comment
        int32 pos = index;
        while (pos > 0 && (text[pos - 1] == TEXT(' ') || text[pos - 1] == TEXT('\t')))
            pos--;

        // The marker of the comment
        if (pos < 2 || text[pos - 1] != TEXT('/') || text[pos - 2] != TEXT('/'))
            return false;
        pos -= 2;

        // Nothing but spaces in front of the marker, on this line
        while (pos > 0 && (text[pos - 1] == TEXT(' ') || text[pos - 1] == TEXT('\t')))
            pos--;

        return pos == 0 || text[pos - 1] == TEXT('\n') || text[pos - 1] == TEXT('\r');
    }
    // Scans the shader source code and searches for the material resources that it declares (see MaterialShaderHooks::ScanResources).
    void ScanShaderSourceResources(const String& source, Array<MaterialShaderResourceInfo>& resources, Array<String>& warnings)
    {
        const Char* text = source.Get();
        const int32 length = source.Length();

        // The directives that a shader source file uses to declare a material resource, with the type of the material parameter
        // that the engine creates for it (see MaterialShaderResourceInfo)
        struct DirectiveInfo
        {
            StringView Directive;
            MaterialParameterType Type;
        };
        const DirectiveInfo directives[] =
        {
            { MaterialShaderHooks::GetTextureResourceDirective(), MaterialParameterType::GPUTexture },
            { MaterialShaderHooks::GetAssetTextureResourceDirective(), MaterialParameterType::Texture },
            { MaterialShaderHooks::GetFloat4ResourceDirective(), MaterialParameterType::Vector4 },
            { MaterialShaderHooks::GetColorResourceDirective(), MaterialParameterType::Color },
        };

        for (auto& entry : directives)
        {
            const StringView directive = entry.Directive;
            int32 index = 0;
            while (true)
            {
                index = source.Find(directive.Get(), StringSearchCase::CaseSensitive, index);
                if (index == -1)
                    break;

                // The start of the directive (index goes to the next search once the directive has been read)
                const int32 start = index;
                const int32 after = index + directive.Length();
                index = after;

                // Skip it if it is a part of a longer directive text (the shader source file might use a directive that is not supported)
                if (after < length && IsIdentifierChar(text[after]))
                    continue;

                // Only a directive that starts a comment line declares a resource (see IsResourceDirectiveLine). The other
                // mentions of a directive are its documentation or the prose of a comment - unless the name of a resource
                // follows them, because then the file tries to declare a resource that the engine cannot use, so it gets
                // reported instead of being ignored silently.
                if (!IsResourceDirectiveLine(text, start))
                {
                    int32 mentionEnd = after;
                    while (mentionEnd < length && text[mentionEnd] != TEXT('\n') && text[mentionEnd] != TEXT('\r'))
                        mentionEnd++;

                    const int32 mentionName = SkipSpaces(text, length, after);
                    if (mentionName < mentionEnd && IsIdentifierStart(text[mentionName]))
                    {
                        warnings.Add(String::Format(TEXT("The {0} directive at line {1} has to start its own '//' comment line to declare a material resource."), directive, GetLineNumber(text, start)));
                    }

                    continue;
                }

                // Read the rest of the line (the name of the resource and the optional value of a constant)
                int32 end = after;
                while (end < length && text[end] != TEXT('\n') && text[end] != TEXT('\r'))
                    end++;
                const StringView arguments(text + after, end - after);
                const String location(String::Format(TEXT("line {0}"), GetLineNumber(text, index)));

                // Read the name of the resource
                const Char* argumentsText = arguments.Get();
                const int32 argumentsLength = arguments.Length();
                const int32 nameStart = SkipSpaces(argumentsText, argumentsLength, 0);
                int32 nameEnd = nameStart;
                while (nameEnd < argumentsLength && IsIdentifierChar(argumentsText[nameEnd]))
                    nameEnd++;
                if (nameStart == nameEnd)
                {
                    warnings.Add(String::Format(TEXT("The {0} directive of the material resource at {1} does not have a name."), directive, location));
                    continue;
                }
                if (!IsIdentifierStart(argumentsText[nameStart]))
                {
                    warnings.Add(String::Format(TEXT("The name '{0}' of the material resource at {1} is not a valid HLSL identifier."), StringView(argumentsText + nameStart, nameEnd - nameStart), location));
                    continue;
                }

                MaterialShaderResourceInfo resource;
                resource.Name = String(StringView(argumentsText + nameStart, nameEnd - nameStart));
                resource.Type = entry.Type;

                // Read the value of a constant resource (a texture resource does not have a value, the game or the editor binds it)
                const int32 valueStart = SkipSpaces(argumentsText, argumentsLength, nameEnd);
                const StringView value(argumentsText + valueStart, argumentsLength - valueStart);
                if (resource.IsConstant())
                {
                    if (!value.IsEmpty() && ParseResourceValue(value, resource.Value))
                    {
                        warnings.Add(String::Format(TEXT("The value '{0}' of the material resource '{1}' at {2} is not a list of up to 4 numbers (it uses the default value)."), value, resource.Name, location));
                        resource.Value = Float4::Zero;
                    }
                }
                else if (!value.IsEmpty())
                {
                    warnings.Add(String::Format(TEXT("The {0} directive of the material resource '{1}' at {2} does not take a value (it is ignored)."), directive, resource.Name, location));
                }

                // Skip the duplicates (the first declaration wins so a shader source file does not create the same parameter twice)
                bool duplicate = false;
                for (auto& other : resources)
                {
                    if (other.Name == resource.Name)
                    {
                        duplicate = true;
                        break;
                    }
                }
                if (duplicate)
                {
                    warnings.Add(String::Format(TEXT("The material resource '{0}' at {1} is declared more than once (only the first declaration is used)."), resource.Name, location));
                    continue;
                }

                resources.Add(resource);
            }
        }
    }

    // Scans the shader source code and searches for the methods that override the material shader hooks.
    void ScanShaderSource(const String& source, Array<int32>& overridden, Array<int32>& invalid, Array<String>& foundSignatures)
    {
        const Char* text = source.Get();
        const int32 length = source.Length();
        int32 i = 0;
        int32 conditionalDepth = 0;
        String conditionalText;

        while (i < length)
        {
            const Char c = text[i];

            // Skip comments
            if (c == TEXT('/') && i + 1 < length)
            {
                if (text[i + 1] == TEXT('/'))
                {
                    i += 2;
                    while (i < length && text[i] != TEXT('\n'))
                        i++;
                    continue;
                }
                if (text[i + 1] == TEXT('*'))
                {
                    const int32 end = source.Find(TEXT("*/"), StringSearchCase::CaseSensitive, i + 2);
                    i = end == -1 ? length : end + 2;
                    continue;
                }
            }

            // Skip preprocessor lines (macro definitions do not override the shader hooks) and track the depth of the
            // preprocessor conditionals (see the hooks scan below).
            if (c == TEXT('#'))
            {
                const int32 directiveStart = i;
                while (i < length && text[i] != TEXT('\n'))
                    i++;
                const StringView directive(text + directiveStart, i - directiveStart);
                if (directive.StartsWith(TEXT("#if"), StringSearchCase::CaseSensitive))
                {
                    if (conditionalDepth == 0)
                        conditionalText = ToSingleLine(directive);
                    conditionalDepth++;
                }
                else if (directive.StartsWith(TEXT("#endif"), StringSearchCase::CaseSensitive) && conditionalDepth > 0)
                {
                    conditionalDepth--;
                }
                continue;
            }

            // Skip strings (eg. the includes paths)
            if (c == TEXT('"'))
            {
                i++;
                while (i < length && text[i] != TEXT('"'))
                {
                    if (text[i] == TEXT('\\'))
                        i++;
                    i++;
                }
                i++;
                continue;
            }

            // Parse identifier
            if (IsIdentifierStart(c))
            {
                const int32 nameStart = i;
                while (i < length && IsIdentifierChar(text[i]))
                    i++;
                const StringView name(text + nameStart, i - nameStart);

                for (int32 h = 0; h < ARRAY_COUNT(Hooks); h++)
                {
                    if (Hooks[h].Name != name)
                        continue;

                    // Method name found in the shader source file. Check if it is a method definition (not a call or a declaration).
                    int32 index = SkipSpaces(text, length, i);
                    if (index >= length || text[index] != TEXT('('))
                        continue;

                    // Find the closing bracket of the parameters list
                    const int32 paramsStart = index + 1;
                    int32 paramsEnd = -1;
                    int32 depth = 0;
                    for (int32 p = index; p < length; p++)
                    {
                        if (text[p] == TEXT('('))
                        {
                            depth++;
                        }
                        else if (text[p] == TEXT(')'))
                        {
                            depth--;
                            if (depth == 0)
                            {
                                paramsEnd = p;
                                break;
                            }
                        }
                    }
                    if (paramsEnd == -1)
                        continue;

                    // Method definition has to be followed by the body (method declaration ends with ';')
                    index = SkipSpaces(text, length, paramsEnd + 1);
                    if (index < length && text[index] == TEXT(':'))
                    {
                        // Skip the output semantic (eg. ': SV_Position')
                        index = SkipSpaces(text, length, index + 1);
                        while (index < length && IsIdentifierChar(text[index]))
                            index++;
                        index = SkipSpaces(text, length, index);
                    }
                    if (index >= length || text[index] != TEXT('{'))
                        continue;
                    const int32 bodyStart = index;

                    // Find the start of the method signature (the return type in front of the method name)
                    int32 signatureStart = nameStart;
                    while (signatureStart > 0 && IsSpaceChar(text[signatureStart - 1]))
                        signatureStart--;
                    while (signatureStart > 0 && (text[signatureStart - 1] == TEXT('*') || text[signatureStart - 1] == TEXT('&')))
                    {
                        signatureStart--;
                        while (signatureStart > 0 && IsSpaceChar(text[signatureStart - 1]))
                            signatureStart--;
                    }
                    while (signatureStart > 0 && IsIdentifierChar(text[signatureStart - 1]))
                        signatureStart--;

                    // Compare the method parameters with the expected signature of the hook. A method of the file is an
                    // implementation of a hook when the engine can use it whenever the material shader template declares
                    // that method, so that the default implementation of the hook is removed exactly when the custom one
                    // is compiled: a method inside of a preprocessor conditional implements the hook only when that
                    // conditional is the one under which the material shader template declares the method (see the Guard
                    // of a hooks table entry - the engine defines the macro of such a hook under that conditional too).
                    const StringView& guard = Hooks[h].Guard;
                    const bool conditional = conditionalDepth > 0;
                    const bool atExpectedCondition = guard.IsEmpty() ? !conditional : StringView(conditionalText) == guard;
                    const bool valid = atExpectedCondition && (Hooks[h].Params.IsEmpty() || GetParamsTypes(StringView(text + paramsStart, paramsEnd - paramsStart)) == Hooks[h].Params);

                    if (valid)
                    {
                        if (!overridden.Contains(h))
                            overridden.Add(h);
                    }
                    else if (!invalid.Contains(h))
                    {
                        invalid.Add(h);
                        if (!guard.IsEmpty() && !conditional)
                            foundSignatures.Add(String::Format(TEXT("the method body has to be inside of the '{0}' preprocessor conditional (the material shader template declares this method only there)"), guard));
                        else if (conditional)
                            foundSignatures.Add(String::Format(TEXT("the method body is inside of the '{0}' preprocessor conditional"), conditionalText));
                        else
                            foundSignatures.Add(ToSingleLine(StringView(text + signatureStart, bodyStart - signatureStart)));
                    }
                }

                continue;
            }

            i++;
        }
    }

    // The cache of the scans of the material shader source code files (used by MaterialShaderHooks::ScanFile and
    // MaterialShaderHooks::ScanResources). A scan reads and parses the whole file, and the editor asks for the same file
    // many times - the material window rebuilds its panels, the material generator scans the file for every shader
    // compilation, and a layered material asks for every one of its material nodes. An entry stays valid while the
    // timestamp of the file does not change, so a file modified on disk is always scanned again.
    struct ShaderSourceScanEntry
    {
        String Path;
        DateTime WriteTime = DateTime::MinValue();
        bool HooksScanned = false;
        bool ResourcesScanned = false;
        Array<int32> HookOverrides;
        Array<int32> HookInvalid;
        Array<String> FoundSignatures;
        Array<MaterialShaderResourceInfo> Resources;
        Array<String> ResourcesWarnings;

        void Reset(const String& path, const DateTime& writeTime)
        {
            Path = path;
            WriteTime = writeTime;
            HooksScanned = false;
            ResourcesScanned = false;
            HookOverrides.Clear();
            HookInvalid.Clear();
            FoundSignatures.Clear();
            Resources.Clear();
            ResourcesWarnings.Clear();
        }
    };

    CriticalSection _shaderSourceScanLock;
    Array<ShaderSourceScanEntry> _shaderSourceScanCache;
    constexpr int32 MaxShaderSourceScanCacheEntries = 16;

    // Gets the cache entry of the scan of the given shader source file (the caller holds the cache lock).
    ShaderSourceScanEntry* GetShaderSourceScanEntry(const StringView& path)
    {
        const String pathString(path);
        const DateTime writeTime = FileSystem::GetFileLastEditTime(path);

        // The results of the scan of a file stay valid while the file does not change
        for (int32 i = 0; i < _shaderSourceScanCache.Count(); i++)
        {
            if (_shaderSourceScanCache[i].Path.Compare(pathString) == 0)
            {
                auto& entry = _shaderSourceScanCache[i];
                if (entry.WriteTime != writeTime)
                    entry.Reset(pathString, writeTime);
                return &entry;
            }
        }

        // Add a new entry, dropping the oldest one when the cache is full
        auto& entry = _shaderSourceScanCache.Count() >= MaxShaderSourceScanCacheEntries ? _shaderSourceScanCache[0] : _shaderSourceScanCache.AddOne();
        entry.Reset(pathString, writeTime);
        return &entry;
    }

    // Write the GLOBALS section of a material shader hooks template - the global values that the code of a hook can
    // use (see MaterialShaderHooksTemplates.h). Only the values of the given material domains are written, and a
    // section that has no such value is skipped.
    void AppendGlobals(StringBuilder& code, uint32 domainsMask)
    {
        using namespace MaterialShaderHooksTemplates;

        // The bits of the domains must match the MaterialDomain enum values (see HOOK_DOMAIN_FLAG above)
        static_assert(DomainBitSurface == HOOK_DOMAIN_FLAG(MaterialDomain::Surface), "The domain bits must match MaterialDomain");
        static_assert(DomainBitPostProcess == HOOK_DOMAIN_FLAG(MaterialDomain::PostProcess), "The domain bits must match MaterialDomain");
        static_assert(DomainBitDecal == HOOK_DOMAIN_FLAG(MaterialDomain::Decal), "The domain bits must match MaterialDomain");
        static_assert(DomainBitGUI == HOOK_DOMAIN_FLAG(MaterialDomain::GUI), "The domain bits must match MaterialDomain");
        static_assert(DomainBitTerrain == HOOK_DOMAIN_FLAG(MaterialDomain::Terrain), "The domain bits must match MaterialDomain");
        static_assert(DomainBitParticle == HOOK_DOMAIN_FLAG(MaterialDomain::Particle), "The domain bits must match MaterialDomain");
        static_assert(DomainBitDeformable == HOOK_DOMAIN_FLAG(MaterialDomain::Deformable), "The domain bits must match MaterialDomain");
        static_assert(DomainBitVolumeParticle == HOOK_DOMAIN_FLAG(MaterialDomain::VolumeParticle), "The domain bits must match MaterialDomain");

        code.AppendLine(DocSectionSeparator);
        code.AppendLine(TEXT("// GLOBALS"));
        code.AppendLine(TEXT("// The global values that the code of a hook can use (this file is included after them)."));
        code.AppendLine(TEXT("// A value that an '#if' guard declares exists only when the material enables the matching feature."));
        code.AppendLine(DocSectionSeparator);
        code.AppendLine();

        for (int32 i = 0; i < ARRAY_COUNT(ShaderGlobals); i++)
        {
            if (ShaderGlobals[i].Section.IsEmpty())
                continue;

            // Find the rows of this section
            int32 end = i + 1;
            while (end < ARRAY_COUNT(ShaderGlobals) && ShaderGlobals[end].Section.IsEmpty())
                end++;

            bool any = false;
            for (int32 j = i + 1; j < end; j++)
            {
                if ((ShaderGlobals[j].Domains & domainsMask) != 0)
                {
                    any = true;
                    break;
                }
            }

            if (any)
            {
                // The sub-header of the section
                AppendWrapped(code, ShaderGlobals[i].Section, TEXT("// --- "), TEXT("//      "));
                code.AppendLine();

                // The descriptions of the rows of this section start at the same column, after its longest declaration
                int32 declWidth = 0;
                for (int32 j = i + 1; j < end; j++)
                {
                    if ((ShaderGlobals[j].Domains & domainsMask) != 0)
                        declWidth = Math::Max(declWidth, ShaderGlobals[j].Declaration.Length());
                }

                for (int32 j = i + 1; j < end; j++)
                {
                    if ((ShaderGlobals[j].Domains & domainsMask) == 0)
                        continue;

                    const auto& global = ShaderGlobals[j];

                    // The comment prefix of the row (the declaration of the value, then the column of its description) and
                    // the prefix of the lines that the wrapping of the description adds (the same column, no declaration)
                    StringBuilder row(128);
                    row.Append(TEXT("//   "));
                    if (!global.Declaration.IsEmpty())
                    {
                        row.Append(global.Declaration);
                        for (int32 c = global.Declaration.Length(); c < declWidth; c++)
                            row.Append(TEXT(' '));
                        row.Append(TEXT("  "));
                    }
                    StringBuilder next(128);
                    next.Append(TEXT("//"));
                    for (int32 c = 2; c < row.Length(); c++)
                        next.Append(TEXT(' '));

                    AppendWrapped(code, global.Description, StringView(*row, row.Length()), StringView(*next, next.Length()));
                }

                code.AppendLine();
            }

            i = end - 1;
        }
    }

    // The paths of the shader source files outside of the project shaders folder that were already warned about (see
    // MaterialShaderHooks::GetIncludePath) - the material is regenerated every time it is out of date.
    CriticalSection _shaderSourcePathWarningsLock;
    Array<String> _shaderSourcePathWarnings;
}

int32 MaterialShaderHooks::GetHooksCount()
{
    return ARRAY_COUNT(Hooks);
}

const MaterialShaderHookInfo& MaterialShaderHooks::GetHookInfo(const int32 index)
{
    ASSERT(Math::IsInRange(index, 0, (int32)ARRAY_COUNT(Hooks) - 1));
    return Hooks[index];
}

bool MaterialShaderHooks::IsHookForDomain(const int32 index, const MaterialDomain domain)
{
    return index >= 0 && index < ARRAY_COUNT(Hooks) && (Hooks[index].Domains & GetDomainFlag(domain)) != 0;
}

bool MaterialShaderHooks::ScanFile(const StringView& path, Array<int32>& overridden, Array<int32>& invalid, Array<String>& foundSignatures, String& error)
{
    overridden.Clear();
    invalid.Clear();
    foundSignatures.Clear();

    if (path.IsEmpty())
        return false;

    // Use the cached scan of the file (see the scan cache above). A file that cannot be read is not cached.
    ScopeLock lock(_shaderSourceScanLock);
    auto entry = GetShaderSourceScanEntry(path);
    if (!entry->HooksScanned)
    {
        String source;
        if (File::ReadAllText(path, source))
        {
            error = String::Format(TEXT("Cannot open the shader source file '{0}'"), String(path));
            return true;
        }

        ScanShaderSource(source, entry->HookOverrides, entry->HookInvalid, entry->FoundSignatures);
        entry->HooksScanned = true;
    }

    overridden = entry->HookOverrides;
    invalid = entry->HookInvalid;
    foundSignatures = entry->FoundSignatures;
    return false;
}
bool MaterialShaderHooks::ScanResources(const StringView& path, Array<MaterialShaderResourceInfo>& resources, Array<String>& warnings, String& error)
{
    resources.Clear();
    warnings.Clear();

    if (path.IsEmpty())
        return false;

    // Use the cached scan of the file (see the scan cache above). A file that cannot be read is not cached.
    ScopeLock lock(_shaderSourceScanLock);
    auto entry = GetShaderSourceScanEntry(path);
    if (!entry->ResourcesScanned)
    {
        String source;
        if (File::ReadAllText(path, source))
        {
            error = String::Format(TEXT("Cannot open the shader source file '{0}'"), String(path));
            return true;
        }

        ScanShaderSourceResources(source, entry->Resources, entry->ResourcesWarnings);
        entry->ResourcesScanned = true;
    }

    resources = entry->Resources;
    warnings = entry->ResourcesWarnings;
    return false;
}

void MaterialShaderHooks::GetResourceDefines(const MaterialShaderResourceInfo& resource, Array<String>& defines)
{
    if (resource.IsTexture())
    {
        // A texture resource is sampled the same way whatever is the source of its value
        defines.Add(String::Format(TEXT("MATERIAL_TEXTURE_{0}"), resource.Name));
    }
    else
    {
        defines.Add(String::Format(TEXT("MATERIAL_FLOAT4_{0}"), resource.Name));

        // The value of a color resource is a float4 in the shader source code, so it can use the macro of a float4 resource too
        if (resource.Type == MaterialParameterType::Color)
            defines.Add(String::Format(TEXT("MATERIAL_COLOR_{0}"), resource.Name));
    }
}

uint32 MaterialShaderHooks::GetResourceTypeId(MaterialParameterType type)
{
    // The values identify the kind of a resource in the identifier of its material parameter - do not change them (it would
    // change the parameters of the materials that use a custom shader source code file)
    switch (type)
    {
    case MaterialParameterType::GPUTexture:
        return 1u;
    case MaterialParameterType::Vector4:
        return 2u;
    case MaterialParameterType::Color:
        return 3u;
    case MaterialParameterType::Texture:
        return 4u;
    default:
        return 0u;
    }
}

bool MaterialShaderHooks::IsShaderSourceTemplate(const StringView& path)
{
    if (path.IsEmpty())
        return false;

    // Read the shader source file and look for the marker text that marks it as a material shader hooks template
    String source;
    if (File::ReadAllText(path, source))
        return false;

    return source.Contains(GetTemplateMarker().GetText(), StringSearchCase::CaseSensitive);
}

String MaterialShaderHooks::GetIncludePath(const StringView& path)
{
    // Use the path relative to the project shaders folder (if possible) to keep the generated shader source code portable.
    // The shader compiler resolves the './<Project Name>/<file>' paths to the '<Project Folder>/Source/Shaders/<file>' files.
#if USE_EDITOR
    if (!path.IsEmpty() && Editor::Project != nullptr)
    {
        // Compare using the '/' separators (the path of the file might use the '\' spelling on some platforms)
        const String shadersFolder = Globals::ProjectFolder / TEXT("Source/Shaders/");
        String pathString(path);
        pathString.Replace(TEXT('\\'), TEXT('/'));
        if (pathString.Length() > shadersFolder.Length() && pathString.StartsWith(shadersFolder, StringSearchCase::CaseSensitive))
        {
            return String::Format(TEXT("./{0}/{1}"), Editor::Project->Name, StringView(pathString.Get() + shadersFolder.Length(), pathString.Length() - shadersFolder.Length()));
        }
    }
#endif

    // The shader source file is not inside of the project shaders folder - its path gets baked into the generated shader
    // source code, so it is not portable. Warn once per file (the material is regenerated every time it is out of date).
    if (!path.IsEmpty())
    {
        const String pathString(path);
        ScopeLock lock(_shaderSourcePathWarningsLock);
        if (!_shaderSourcePathWarnings.Contains(pathString))
        {
            _shaderSourcePathWarnings.Add(pathString);
            LOG(Warning, "Custom material shader source code file '{0}' is outside of the project shaders folder '{1}'. The generated material shader source code includes it using this path, so it is not portable.", pathString, String(Globals::ProjectFolder / TEXT("Source/Shaders")));
        }
    }

    return String(path);
}

String MaterialShaderHooks::GetHooksInfo(const String& sourcePath, const MaterialDomain domain)
{
    if (sourcePath.IsEmpty())
        return TEXT("Assign a shader source file (.hlsl) to override the default implementation of the material shader methods listed below.");

    // Search for the hooks implemented by the shader source file
    Array<int32> overridden, invalid;
    Array<String> foundSignatures;
    String error;
    if (ScanFile(sourcePath, overridden, invalid, foundSignatures, error))
        return error;

    // Collect the hooks data
    const uint32 domainFlag = GetDomainFlag(domain);
    StringBuilder body(2 * 1024);
    int32 overriddenCount = 0;
    int32 availableCount = 0;
    for (int32 h = 0; h < ARRAY_COUNT(Hooks); h++)
    {
        const auto& hook = Hooks[h];
        const bool isForDomain = (hook.Domains & domainFlag) != 0;
        const bool isOverridden = overridden.Contains(h);
        const bool isInvalid = invalid.Contains(h);
        if (!isForDomain && !isOverridden && !isInvalid)
            continue;

        if (isForDomain)
            availableCount++;

        body.Append(isInvalid ? TEXT("[!] ") : (isOverridden ? TEXT("[x] ") : (isForDomain ? TEXT("[ ] ") : TEXT("[-] "))));
        body.Append(isInvalid ? hook.Name : hook.Signature);
        if (isInvalid)
        {
            body.AppendLine();
            body.Append(TEXT("      Expected: "));
            body.Append(hook.Signature);
            body.AppendLine();
            body.Append(TEXT("      Found: "));
            body.Append(foundSignatures[invalid.Find(h)]);
        }
        else if (!isForDomain)
        {
            body.Append(TEXT(" - not supported by this material domain (ignored)"));
        }
        body.AppendLine();

        if (isOverridden && !isInvalid)
            overriddenCount++;
    }

    StringBuilder result(body.Length() + 256);
    result.AppendFormat(TEXT("Implemented {0} of {1} shader hooks available for this material ({2}):\n\n"), overriddenCount, availableCount, String(sourcePath));
    result.Append(body.ToString());
    result.AppendLine(TEXT("[x] implemented - overrides the default implementation"));
    result.AppendLine(TEXT("[ ] not implemented - uses the default implementation generated from the material graph"));
    result.AppendLine(TEXT("[!] implemented in a way that the engine cannot use (mismatching signature, or the method is inside of a preprocessor conditional) - the file takes over that method, expect shader compilation errors"));
    result.AppendLine(TEXT("[-] not available for this material domain"));
    result.AppendLine();
    return result.ToString();
}

bool MaterialShaderHooks::CreateShaderSourceTemplate(const String& path, const MaterialDomain domain)
{
    return CreateTemplate(path, GetDomainFlag(domain));
}

bool MaterialShaderHooks::CreateShaderHooksTemplate(const String& path)
{
    // Include the hooks of every material domain
    return CreateTemplate(path, 0xFFFFFFFFu);
}

bool MaterialShaderHooks::CreateTemplate(const String& path, uint32 domainsMask)
{
    if (path.IsEmpty())
        return true;

    // Keep only the known material domains (the caller might pass every bit set)
    domainsMask &= DomainsAll;
    if (domainsMask == 0)
        return true;

    StringBuilder code(8 * 1024);

    // Mark the file as a material shader hooks template (see MaterialShaderHooks::GetTemplateMarker)
    code.Append(TEXT("// "));
    code.Append(GetTemplateMarker());
    code.AppendLine();
    code.AppendLine(DocSectionSeparator);
    code.AppendLine(TEXT("// Custom material shader source code"));
    code.AppendLine(DocSectionSeparator);
    code.AppendLine();
    AppendWrapped(
        code,
        TEXT("Implement the methods below to replace the default implementation of the material shader methods (hooks). "
             "The name and the signature of an implemented method has to match the expected one (see the comment of every method). "
             "Methods that are not implemented here use the default implementation (generated from the material graph)."),
        TEXT("// "), TEXT("// "));
    code.AppendLine();
    AppendWrapped(
        code,
        TEXT("This file is included into the generated material shader source code (after the material shader structures "
             "and utilities). It is included before the shading models and the lighting code, so an implemented method can "
             "only use the structures, the transforms and the utilities of the material shader templates. Return the "
             "material properties unprocessed - the engine normalizes and clamps them after the material pixel shader hook "
             "returns (see FinalizeMaterialPS)."),
        TEXT("// "), TEXT("// "));
    code.AppendLine();
    AppendWrapped(
        code,
        TEXT("Every method below documents the input and the output data that it exchanges with the engine (its Inputs and "
             "Outputs), the fields of every structure that a method uses are listed under its Inputs and Outputs, and the "
             "commented implementation of every method is the default implementation that the engine uses when the method is "
             "not implemented. The GLOBALS section at the top lists the global values (the transforms, the time, the buffers "
             "and the textures) that the code of a hook can use."),
        TEXT("// "), TEXT("// "));
    code.AppendLine();

    // Name the material domain of the file (a template created for a single material domain lists only the hooks of that domain)
    const bool fileMultiDomain = (domainsMask & (domainsMask - 1)) != 0;
    code.Append(TEXT("// Material domain: "));
    bool fileFirstDomain = true;
    for (uint32 d = 0; d < (uint32)ARRAY_COUNT(DomainNames); d++)
    {
        if ((domainsMask & (1u << d)) == 0)
            continue;
        if (!fileFirstDomain)
            code.Append(TEXT(", "));
        code.Append(DomainNames[d]);
        fileFirstDomain = false;
    }
    code.AppendLine();
    if (fileMultiDomain)
        code.AppendLine(TEXT("// A field that only some of these material domains has is marked with them, as '[Surface, Terrain]'."));
    code.AppendLine();

    // The global values that the code of a hook can use (the file is included after them)
    AppendGlobals(code, domainsMask);
    code.AppendLine();
    // The material resources that the file can declare (the engine creates a material parameter for every one of them)
    code.AppendLine(DocSectionSeparator);
    code.AppendLine(TEXT("// MATERIAL RESOURCES"));
    code.AppendLine(DocSectionSeparator);
    code.AppendLine();
    AppendWrapped(
        code,
        TEXT("A material resource is a value that the code of this file reads and that the game code or a material instance "
             "sets. Declare a resource with a comment directive (one per line, before the methods) and read its value with "
             "the macro that the engine defines for it. The engine creates a material parameter with the name of the "
             "resource, so a material instance shows it and the game code can set it by its name."),
        TEXT("// "), TEXT("// "));
    code.AppendLine();
    AppendWrapped(
        code,
        TEXT("A directive is a comment line of its own, before the methods, that writes the '@' character, the name of one "
             "of the directives below, the name of the resource (a HLSL identifier) and, for a constant, its default "
             "value. The directives are documented below as commented lines - uncomment one of them and replace the "
             "placeholder of the name. A commented example documents a directive, it does not declare a resource."),
        TEXT("// "), TEXT("// "));
    code.AppendLine();

    // The directives that declare a material resource, documented as commented lines. Only a directive that starts a '//'
    // comment line declares a resource (see IsResourceDirectiveLine), so an example of a directive is written with a second
    // comment marker - it documents the directive instead of declaring a resource of the file that documents it. The text
    // of every directive comes from MaterialShaderHooks so that the documentation cannot drift away from the directives.
    struct ResourceDirectiveDocs
    {
        StringView Directive;
        const Char* Arguments;
        const Char* Description;
    };
    const ResourceDirectiveDocs directives[] = {
        { MaterialShaderHooks::GetTextureResourceDirective(), TEXT("<name>"), TEXT("A texture that the game renders itself. Read it as MATERIAL_TEXTURE_<name>.") },
        { MaterialShaderHooks::GetAssetTextureResourceDirective(), TEXT("<name>"), TEXT("A texture of the content (a material instance shows an asset picker for it). Read it as MATERIAL_TEXTURE_<name>.") },
        { MaterialShaderHooks::GetFloat4ResourceDirective(), TEXT("<name> <x>, <y>, <z>, <w>"), TEXT("A float4 value with this default value. Read it as MATERIAL_FLOAT4_<name>.") },
        { MaterialShaderHooks::GetColorResourceDirective(), TEXT("<name> <r>, <g>, <b>, <a>"), TEXT("A color with this default value. Read it as MATERIAL_COLOR_<name> or as MATERIAL_FLOAT4_<name>.") },
    };
    for (const auto& directive : directives)
    {
        code.Append(TEXT("//   // "));
        code.Append(directive.Directive);
        code.Append(TEXT(" "));
        code.Append(directive.Arguments);
        code.AppendLine();
        AppendWrapped(code, StringView(directive.Description), TEXT("//     "), TEXT("//     "));
    }
    code.AppendLine();

    for (int32 h = 0; h < ARRAY_COUNT(Hooks); h++)
    {
        const auto& hook = Hooks[h];
        if ((hook.Domains & domainsMask) == 0)
            continue;

        // The title of the hook (its name and its purpose) between two separator lines
        StringBuilder title(256);
        title.Append(hook.Name);
        title.Append(TEXT(" - "));
        title.Append(hook.Description);

        code.AppendLine(DocSectionSeparator);
        AppendWrapped(code, StringView(*title, title.Length()), TEXT("// "), TEXT("//   "));
        code.AppendLine(DocSectionSeparator);

        // The method headers of the material domains of the file (see the Headers table); a hook that the table does not
        // list has the header of its Signature
        const HookHeaderInfo* headers[8];
        const int32 headersCount = GetHookHeaders(hook.Name, domainsMask, headers, ARRAY_COUNT(headers));

        // The expected signature is the declaration of the material shader template of the material domains of the file when
        // a single line writes it (the vertex shader of a terrain material reads TerrainVertexInput, the one of a surface
        // material reads ModelInput); else the Signature of the hook summarises the method, with '...' in front of the
        // conditional parameters that the header of the default implementation writes behind an '#if' line
        code.Append(TEXT("// Expected signature: "));
        code.Append(headersCount == 1 && headers[0]->Header.Find(TEXT('\n')) == -1 ? headers[0]->Header : hook.Signature);
        code.AppendLine();

        // List the material domains that use this hook (the file might list the hooks of every material domain)
        code.Append(TEXT("// Material domains: "));
        AppendDomainNames(code, hook.Domains);
        code.AppendLine();
        code.AppendLine();
        // The input and the output data of the method (every value names its type, and the fields of the structures
        // that a value uses are listed under it)
        if (!hook.InputDocs.IsEmpty())
        {
            code.AppendLine(TEXT("// Inputs:"));
            AppendHookValueDocs(code, hook.InputDocs, 1, domainsMask);
        }
        if (!hook.OutputDocs.IsEmpty())
        {
            code.AppendLine(TEXT("// Outputs:"));
            AppendHookValueDocs(code, hook.OutputDocs, 1, domainsMask);
        }
        code.AppendLine();
        // The commented implementation of the method - the method header and the default implementation that the engine
        // uses when the file does not implement it (the code of MaterialShaderHooksTemplates.h). The header is the
        // declaration of the material shader template (see the Headers table), not the single line of the Signature, so
        // that a developer who uncomments the block writes a method that the engine accepts and that the HLSL compiler
        // compiles (an entry point needs the system value semantics of its parameters).
        // A method that the material shader template declares only under a preprocessor conditional (see the Guard of a
        // hooks table entry) has to be implemented inside that conditional, or the permutations of the material that do
        // not use the feature would compile a method that they cannot compile (the engine defines the macro of the hook
        // under that conditional too, so its default implementation is skipped exactly when this one is compiled)
        if (!hook.Guard.IsEmpty())
        {
            const String condition = String::Format(TEXT("Implementation condition: the material shader template declares this method only under '{0}', so the implementation of this file has to be inside that same conditional (the engine skips its own implementation under it too)."), hook.Guard);
            AppendWrapped(code, StringView(condition), TEXT("// "), TEXT("//   "));
            code.AppendLine();
        }

        code.AppendLine(TEXT("// Default implementation (the code that the engine uses when you don't implement this method):"));
        if (!hook.Guard.IsEmpty())
        {
            code.Append(TEXT("//"));
            code.AppendLine(hook.Guard);
        }
        if (headersCount == 0)
        {
            AppendDocLines(code, hook.Signature, TEXT("//"));
        }
        else
        {
            // A template that covers several material domains writes the header of every domain that declares the method
            // differently, each under the name of its domain (a template of a single material domain gets one header)
            if (headersCount > 1)
                code.AppendLine(TEXT("// The method header depends on the material domain:"));
            for (int32 i = 0; i < headersCount; i++)
            {
                if (headersCount > 1)
                {
                    code.Append(TEXT("// "));
                    AppendDomainNames(code, headers[i]->Domains);
                    code.AppendLine(TEXT(":"));
                }
                AppendDocLines(code, headers[i]->Header, TEXT("//"));
            }
        }
        code.AppendLine(TEXT("//{"));
        const StringView hookBody = GetHookBody(hook.Name, domainsMask);
        if (hookBody.IsEmpty())
            code.AppendLine(TEXT("//\t// TODO: insert the custom implementation here"));
        else
            AppendDocLines(code, hookBody, TEXT("//"));
        code.AppendLine(TEXT("//}"));
        if (!hook.Guard.IsEmpty())
            code.AppendLine(TEXT("//#endif"));
        code.AppendLine();
    }

    // Create the target folder (if missing)
    const StringView folder = StringUtils::GetDirectoryName(path);
    if (!folder.IsEmpty() && !FileSystem::DirectoryExists(folder))
    {
        String dir;
        for (int32 i = 0; i < folder.Length(); i++)
        {
            const Char c = folder[i];
            dir += c;
            if ((c == TEXT('/') || c == TEXT('\\')) && dir.Length() > 1 && !FileSystem::DirectoryExists(dir))
                FileSystem::CreateDirectory(dir);
        }
        if (!FileSystem::DirectoryExists(dir))
            FileSystem::CreateDirectory(dir);
    }

    if (File::WriteAllText(path, code, Encoding::UTF8))
    {
        LOG(Error, "Cannot create the shader source file {0}", path);
        return true;
    }

    return false;
}
