// Copyright (c) Wojciech Figat. All rights reserved.

#include "DynamicDiffuseGlobalIllumination.h"
#include "GlobalSurfaceAtlasPass.h"
#include "Engine/Core/Random.h"
#include "Engine/Core/Types/Variant.h"
#include "Engine/Core/Math/Int3.h"
#include "Engine/Core/Math/Matrix3x3.h"
#include "Engine/Core/Math/Quaternion.h"
#include "Engine/Core/Config/GraphicsSettings.h"
#include "Engine/Engine/Engine.h"
#include "Engine/Engine/Units.h"
#include "Engine/Content/Content.h"
#include "Engine/Core/Utilities.h"
#include "Engine/Debug/DebugDraw.h"
#include "Engine/Graphics/GPUContext.h"
#include "Engine/Graphics/GPUDevice.h"
#include "Engine/Graphics/GPUPass.h"
#include "Engine/Graphics/Graphics.h"
#include "Engine/Graphics/RenderTask.h"
#include "Engine/Graphics/RenderBuffers.h"
#include "Engine/Graphics/RenderTargetPool.h"
#include "Engine/Graphics/RenderTools.h"
#include "Engine/Graphics/RenderContext.h"
#include "Engine/Graphics/Shaders/GPUShader.h"
#include "Engine/Level/Actors/BrushMode.h"
#include "Engine/Renderer/RenderList.h"
#include "Engine/Renderer/GBufferPass.h"
#include "Engine/Renderer/Utils/MultiScaler.h"
#include "Engine/Renderer/Utils/GlobalSignDistanceFieldPass.h"

// Implementation based on:
// "Dynamic Diffuse Global Illumination with Ray-Traced Irradiance Probes", Journal of Computer Graphics Tools, April 2019
// Zander Majercik, Jean-Philippe Guertin, Derek Nowrouzezahrai, and Morgan McGuire
// https://morgan3d.github.io/articles/2019-04-01-ddgi/index.html and https://gdcvault.com/play/1026182/
//
// Additional references:
// "Scaling Probe-Based Real-Time Dynamic Global Illumination for Production", https://jcgt.org/published/0010/02/01/
// "Dynamic Diffuse Global Illumination with Ray-Traced Irradiance Fields", https://jcgt.org/published/0008/02/01/

// This must match HLSL
#define DDGI_TRACE_RAYS_PROBES_COUNT_LIMIT 4096 // Maximum amount of probes to update at once during rays tracing and blending
#define DDGI_TRACE_RAYS_LIMIT 256 // Limit of rays per-probe (runtime value can be smaller)
#define DDGI_PROBE_RESOLUTION_IRRADIANCE 6 // Resolution (in texels) for probe irradiance data (excluding 1px padding on each side)
#define DDGI_PROBE_RESOLUTION_RADIANCE 14 // Resolution (in texels) for probe radiance data (excluding 1px padding on each side)
#define DDGI_PROBE_RESOLUTION_DISTANCE 14 // Resolution (in texels) for probe distance data (excluding 1px padding on each side)
#define DDGI_PROBE_CLASSIFY_GROUP_SIZE 32
#define DDGI_PROBE_EMPTY_AREA_DENSITY 8 // Spacing (in probe grid) between fallback probes placed into empty areas to provide valid GI for nearby dynamic objects or transparency
#define DDGI_DEBUG_STATS 0 // Enables additional GPU-driven stats for probe/rays count
#define DDGI_DEBUG_INSTABILITY 0 // Enables additional probe irradiance instability debugging
#define DDGI_DEBUG_FORCE_UPDATE 0 // Forces to update all cascades every frame

#if DDGI_DEBUG_STATS
#include "Engine/Core/Collections/SamplesBuffer.h"
#define DDGI_DEBUG_STATS_FRAMES 60

struct StatsData
{
    uint32 RaysCount;
    uint32 ProbesCount;
};
#endif

GPU_CB_STRUCT(Data0 {
    DynamicDiffuseGlobalIlluminationPass::ConstantsData DDGI;
    GlobalSignDistanceFieldPass::ConstantsData GlobalSDF;
    GlobalSurfaceAtlasPass::ConstantsData GlobalSurfaceAtlas;
    ShaderGBufferData GBuffer;
    Float4 RaysRotation;
    float SkyboxIntensity;
    uint32 ProbesCount;
    float ResetBlend;
    float TemporalTime;
    Int4 ProbeScrollClears[4];
    Float3 ViewDir;
    float TestValue;
    Float3 QuantizationError;
    int32 FrameIndexMod8;
    Float2 ResolveDitherScale;
    Float2 Padding0;
    });

GPU_CB_STRUCT(Data1 {
    // TODO: use push constants on Vulkan or root signature data on DX12 to reduce overhead of changing single DWORD
    float Padding2;
    int32 StepSize;
    uint32 CascadeIndex;
    uint32 ProbeIndexOffset;
    });

class DDGICustomBuffer : public RenderBuffers::CustomBuffer
{
public:
    struct
    {
        Float3 ProbesOrigin;
        float ProbesSpacing = 0.0f;
        Int3 ProbeScrollOffsets;
        bool PendingUpdate = true;
        mutable bool PendingDirtyRegion = false;
        Int3 ProbeScrollClears;

        void Clear()
        {
            ProbesOrigin = Float3::Zero;
            ProbeScrollOffsets = Int3::Zero;
            ProbeScrollClears = Int3::Zero;
            PendingUpdate = true;
            PendingDirtyRegion = false;
        }

        Float3 GetOrigin() const
        {
            return ProbesOrigin + Float3(ProbeScrollOffsets) * ProbesSpacing;
        }

        BoundingBox GetBounds(const DDGICustomBuffer& ddgiData) const
        {
            Float3 origin = GetOrigin();
            Float3 extent = Float3(ddgiData.ProbeCounts - 1) * ProbesSpacing;
            return BoundingBox(origin - extent, origin + extent);
        }
    } Cascades[4];

    int32 CascadesCount = 0;
    int32 ProbeRaysCount = 0;
    int32 ProbesCountTotal = 0;
    int32 FramesSinceClear = 0;
    uint32 MemoryUsage = 0;
    Int3 ProbeCounts = Int3::Zero;
    Vector3 ViewOrigin = Vector3::Zero;
    GPUTexture* ProbesTrace = nullptr; // Probes ray tracing: (RGB: hit radiance, A: hit distance)
    GPUTexture* ProbesData = nullptr; // Probes data: (RGB: probe-space offset, A: state/data)
    GPUTexture* ProbesDataScratch = nullptr; // Alternate target for inactive-probe jump flooding
    GPUTexture* ProbesIrradiance = nullptr; // Probes irradiance (RGB: sRGB color)
    GPUTexture* ProbesRadiance = nullptr; // Probes radiance (RGB: HDR color)
    GPUTexture* ProbesDistance = nullptr; // Probes distance (R: mean distance, G: mean distance^2)
    GPUBuffer* ActiveProbes = nullptr; // List with indices of the active probes (built during probes classification to use indirect dispatches for probes updating), counter at 0
    GPUBuffer* UpdateProbesInitArgs = nullptr; // Indirect dispatch buffer for active-only probes updating (trace+blend)
#if DDGI_DEBUG_STATS
    GPUBuffer* StatsWrite = nullptr;
    GPUBuffer* StatsRead = nullptr;
    SamplesBuffer<uint32, DDGI_DEBUG_STATS_FRAMES> StatsProbes;
    SamplesBuffer<uint32, DDGI_DEBUG_STATS_FRAMES> StatsRays;
    uint32 StatsFrames = 0;
#endif
#if DDGI_DEBUG_INSTABILITY
    GPUTexture* ProbesInstability = nullptr;
#endif
    DynamicDiffuseGlobalIlluminationPass::BindingData Result;

    FORCE_INLINE void Release()
    {
        RenderTargetPool::Release(ProbesTrace);
        RenderTargetPool::Release(ProbesData);
        RenderTargetPool::Release(ProbesDataScratch);
        RenderTargetPool::Release(ProbesIrradiance);
        RenderTargetPool::Release(ProbesRadiance);
        RenderTargetPool::Release(ProbesDistance);
        ProbesTrace = nullptr;
        ProbesData = nullptr;
        ProbesDataScratch = nullptr;
        ProbesIrradiance = nullptr;
        ProbesRadiance = nullptr;
        ProbesDistance = nullptr;
        SAFE_DELETE_GPU_RESOURCE(ActiveProbes);
        SAFE_DELETE_GPU_RESOURCE(UpdateProbesInitArgs);
#if DDGI_DEBUG_STATS
        SAFE_DELETE_GPU_RESOURCE(StatsWrite);
        SAFE_DELETE_GPU_RESOURCE(StatsRead);
        StatsProbes.Clear();
        StatsRays.Clear();
        StatsFrames = 0;
#endif
#if DDGI_DEBUG_INSTABILITY
        RenderTargetPool::Release(ProbesInstability);
#endif
    }

    ~DDGICustomBuffer()
    {
        Release();
    }

    bool IsFresh() const
    {
        // Allow to use data from the previous frame (eg. particles in Editor using the Editor viewport in Game viewport - Game render task runs first)
        return LastFrameUsed + 1 >= Engine::FrameCount;
    }
};

void InitData0(const RenderContext& renderContext, const DDGICustomBuffer& ddgiData, Data0& data)
{
    Platform::MemoryClear((byte*)&data + sizeof(data.DDGI), sizeof(Data0) - sizeof(data.DDGI));
    data.DDGI = ddgiData.Result.Constants;
    data.ProbesCount = data.DDGI.ProbesCounts[0] * data.DDGI.ProbesCounts[1] * data.DDGI.ProbesCounts[2];
    data.TestValue = Graphics::TestValue;
    data.TemporalTime = renderContext.List->Setup.UseTemporalAAJitter ? RenderTools::ComputeTemporalTime() : 0.0f;
    data.FrameIndexMod8 = (int32)(Engine::FrameCount % 8);
    auto& settings = renderContext.List->Settings.GlobalIllumination;
    constexpr float DitherScaleHalfRes = 0.1f; // Hardcoded to reduce noise at half-res due to TAA not being able to filter this out (in future BilateralUpscale could try smooth it)
    data.ResolveDitherScale.X = settings.IndirectResolution == ResolutionMode::Full ? 1.0f : DitherScaleHalfRes;
    data.ResolveDitherScale.Y = settings.ReflectionsResolution == ResolutionMode::Full ? 1.0f : DitherScaleHalfRes;
    GBufferPass::SetInputs(renderContext.View, data.GBuffer);
}

void CalculateVolumeRandomRotation(Matrix3x3& matrix)
{
    // Reference: James Arvo's algorithm Graphics Gems 3 (pages 117-120)
    // http://citeseerx.ist.psu.edu/viewdoc/download?doi=10.1.1.53.1357&rep=rep1&type=pdf

    float u1 = TWO_PI * Random::Rand();
    float cos1 = Math::Cos(u1);
    float sin1 = Math::Sin(u1);
    float u2 = TWO_PI * Random::Rand();
    float cos2 = Math::Cos(u2);
    float sin2 = Math::Sin(u2);

    float u3 = Random::Rand();
    float sq3 = 2.0f * sqrtf(u3 * (1.0f - u3));

    float s2 = 2.0f * u3 * sin2 * sin2 - 1.0f;
    float c2 = 2.0f * u3 * cos2 * cos2 - 1.0f;
    float sc = 2.0f * u3 * sin2 * cos2;

    matrix.M11 = cos1 * c2 - sin1 * sc;
    matrix.M12 = sin1 * c2 + cos1 * sc;
    matrix.M13 = sq3 * cos2;

    matrix.M21 = cos1 * sc - sin1 * s2;
    matrix.M22 = sin1 * sc + cos1 * s2;
    matrix.M23 = sq3 * sin2;

    matrix.M31 = cos1 * (sq3 * cos2) - sin1 * (sq3 * sin2);
    matrix.M32 = sin1 * (sq3 * cos2) + cos1 * (sq3 * sin2);
    matrix.M33 = 1.0f - 2.0f * u3;
}

float Graphics::GI::GetConvergence(const RenderBuffers* buffers)
{
    float result = 0;
    auto* ddgiData = buffers ? buffers->FindCustomBuffer<DDGICustomBuffer>(TEXT("DDGI")) : nullptr;
    if (ddgiData && ddgiData->IsFresh())
    {
        // This depends on scene complexity and lighting conditions so fake it
        // Potentially could use probes variance readback to estimate it but that's probably too much trouble
        constexpr int32 framesToCoverage = 30;
        result = Math::Saturate((float)ddgiData->FramesSinceClear / framesToCoverage + 0.01f);
    }
    return result;
}

#if COMPILE_WITH_PROFILER

uint64 DumpGIFrame = MAX_uint64;

void Graphics::GI::Dump()
{
    DumpGIFrame = Engine::FrameCount + 1;
}

void UpdateGIDump(const RenderBuffers* buffers, DDGICustomBuffer& ddgiData)
{
    if (DumpGIFrame != Engine::FrameCount)
        return;

    LOG(Info, "DDGI:");
    LOG(Info, "  > Cascades: {}, Probes: {}, Ray Limit: {}", ddgiData.CascadesCount, ddgiData.ProbesCountTotal, ddgiData.ProbeRaysCount);
    LOG(Info, "  > Memory Usage: {}", Utilities::BytesToText(ddgiData.MemoryUsage));
    GlobalSurfaceAtlasPass::Dump(buffers);
    GlobalSignDistanceFieldPass::Instance()->Dump(buffers);
}

#endif

String DynamicDiffuseGlobalIlluminationPass::ToString() const
{
    return TEXT("DynamicDiffuseGlobalIlluminationPass");
}

bool DynamicDiffuseGlobalIlluminationPass::Init()
{
    // Check platform support
    const auto device = GPUDevice::Instance;
    _supported = device->GetFeatureLevel() >= FeatureLevel::SM5 && device->Limits.HasCompute && device->Limits.HasTypedUAVLoad;
    _depthBounds = device->Limits.HasDepthBounds && device->Limits.HasReadOnlyDepth;

    // Preload shader only when supported and enabled in project settings
    auto& giSettings = GraphicsSettings::Get()->PostProcessSettings.GlobalIllumination;
    if (_supported && giSettings.Mode == GlobalIlluminationMode::DDGI)
        _shader = Content::LoadAsyncInternal<Shader>(TEXT("Shaders/GI/DDGI"));

    return false;
}

bool DynamicDiffuseGlobalIlluminationPass::setupResources()
{
    if (!_supported)
        return true;

    // Load shader
    if (!_shader)
    {
        _shader = Content::LoadAsyncInternal<Shader>(TEXT("Shaders/GI/DDGI"));
        if (_shader == nullptr)
            return true;
        BIND_SHADER_RELOADING(_shader, DynamicDiffuseGlobalIlluminationPass, OnShaderReloading);
    }
    if (!_shader->IsLoaded())
        return true;

    // Initialize resources
    const auto shader = _shader->GPU;
    CHECK_INVALID_SHADER_PASS_CB_SIZE(shader, 0, Data0);
    CHECK_INVALID_SHADER_PASS_CB_SIZE(shader, 1, Data1);
    _cb0 = shader->GetCB(0);
    _cb1 = shader->GetCB(1);
    if (!_cb0 || !_cb1)
        return true;
    _csClassify = shader->GetCS("CS_Classify");
    _csUpdateProbesInitArgs = shader->GetCS("CS_UpdateProbesInitArgs");
    _csUpdateInactiveProbes = shader->GetCS("CS_UpdateInactiveProbes");
    _csTraceRays[0] = shader->GetCS("CS_TraceRays", 0);
    _csTraceRays[1] = shader->GetCS("CS_TraceRays", 1);
    _csTraceRays[2] = shader->GetCS("CS_TraceRays", 2);
    _csTraceRays[3] = shader->GetCS("CS_TraceRays", 3);
    _csUpdateProbesIrradiance = shader->GetCS("CS_UpdateProbes", 0);
    _csUpdateProbesDistance = shader->GetCS("CS_UpdateProbes", 1);
    _csUpdateProbesRadiance = shader->GetCS("CS_UpdateProbes", 2);
    auto device = GPUDevice::Instance;
    auto psDesc = GPUPipelineState::Description::DefaultFullscreenTriangle;
    if (!_psIndirectLighting[0])
    {
        for (auto& pso : _psIndirectLighting)
            pso = device->CreatePipelineState();
        psDesc.PS = shader->GetPS("PS_IndirectLighting");
        if (_psIndirectLighting[2]->Init(psDesc))
            return true;
        psDesc.BlendMode = BlendingMode::Add;
        psDesc.DepthEnable = psDesc.DepthBoundsEnable = _depthBounds;
        if (_psIndirectLighting[0]->Init(psDesc))
            return true;
        psDesc.PS = shader->GetPS("PS_IndirectLighting", 1);
        if (_psIndirectLighting[1]->Init(psDesc))
            return true;
        psDesc.DepthEnable = psDesc.DepthBoundsEnable = false;
        psDesc.BlendMode = BlendingMode::Opaque;
        if (_psIndirectLighting[3]->Init(psDesc))
            return true;
    }
    if (!_psSpecularLighting)
    {
        _psSpecularLighting = device->CreatePipelineState();
        psDesc.DepthEnable = psDesc.DepthBoundsEnable = false;
        psDesc.BlendMode = BlendingMode::Opaque;
        psDesc.PS = shader->GetPS("PS_SpecularLighting");
        if (_psSpecularLighting->Init(psDesc))
            return true;
    }

    return false;
}

#if COMPILE_WITH_PSO_PRECACHING

void DynamicDiffuseGlobalIlluminationPass::PrecachePSO()
{
    if (!_supported ||
        !_shader ||
        _shader->WaitForLoaded() ||
        checkIfSkipPass(true))
        return;
    GPUPipelineState::PrecacheContext context;
    context.RTCount = 1;
    context.RTFormats[0] = PixelFormat::R11G11B10_Float;
    context.RTAction = GPUDrawPassAction::Store;
    context.SetFullscreenTriangleLayout();
    _psSpecularLighting->PrecachePSO(context);
    context.SetReadOnlyDepthFormat();
    context.DepthAction = GPUDrawPassAction::Load;
    context.RTAction = GPUDrawPassAction::LoadStore;
    auto& settings = Graphics::PostProcessSettings.GlobalIllumination;
    _psIndirectLighting[(settings.IndirectResolution == ResolutionMode::Full ? 0 : 2) + (Graphics::GICascadesBlending ? 1 : 0)]->PrecachePSO(context);
}

#endif

#if COMPILE_WITH_DEV_ENV

void DynamicDiffuseGlobalIlluminationPass::OnShaderReloading(Asset* obj)
{
    invalidateResources();
    LastFrameShaderReload = Engine::FrameCount;
    _csClassify = nullptr;
    _csUpdateProbesInitArgs = nullptr;
    _csUpdateInactiveProbes = nullptr;
    _csTraceRays[0] = nullptr;
    _csTraceRays[1] = nullptr;
    _csTraceRays[2] = nullptr;
    _csTraceRays[3] = nullptr;
    _csUpdateProbesIrradiance = nullptr;
    _csUpdateProbesDistance = nullptr;
    _csUpdateProbesRadiance = nullptr;
    SAFE_DELETE_GPU_RESOURCES(_psIndirectLighting);
    SAFE_DELETE_GPU_RESOURCE(_psSpecularLighting);
}

#endif

void DynamicDiffuseGlobalIlluminationPass::Dispose()
{
    RendererPass::Dispose();

    // Cleanup
    _cb0 = nullptr;
    _cb1 = nullptr;
    _shader = nullptr;
    SAFE_DELETE_GPU_RESOURCES(_psIndirectLighting);
    SAFE_DELETE_GPU_RESOURCE(_psSpecularLighting);
#if GPU_ENABLE_DEVELOPMENT
    _debugModel = nullptr;
    _debugMaterial = nullptr;
#endif
}

bool DynamicDiffuseGlobalIlluminationPass::Get(const RenderBuffers* buffers, BindingData& result)
{
    auto* ddgiData = buffers ? buffers->FindCustomBuffer<DDGICustomBuffer>(TEXT("DDGI")) : nullptr;
    if (ddgiData && ddgiData->IsFresh())
    {
        result = ddgiData->Result;
        return false;
    }
    return true;
}

bool DynamicDiffuseGlobalIlluminationPass::RenderInner(RenderContext& renderContext, GPUContext* context, DDGICustomBuffer& ddgiData)
{
    // Keep the persistent probe grid and its published previous-frame constants in the
    // current camera-relative coordinate system before rendering dependencies. The Global
    // Surface Atlas can sample the previous DDGI result for multi-bounce lighting, so letting
    // it observe old DDGI coordinates with the new view origin causes a one-frame light flash.
    if (ddgiData.CascadesCount != 0 && ddgiData.ViewOrigin != renderContext.View.Origin)
    {
        const Float3 originDelta = (Float3)(renderContext.View.Origin - ddgiData.ViewOrigin);
        for (int32 cascadeIndex = 0; cascadeIndex < ddgiData.CascadesCount; cascadeIndex++)
        {
            ddgiData.Cascades[cascadeIndex].ProbesOrigin -= originDelta;
            auto& probesOrigin = ddgiData.Result.Constants.ProbesOriginAndSpacing[cascadeIndex];
            probesOrigin.X -= originDelta.X;
            probesOrigin.Y -= originDelta.Y;
            probesOrigin.Z -= originDelta.Z;
            auto& blendOrigin = ddgiData.Result.Constants.BlendOrigin[cascadeIndex];
            blendOrigin.X -= originDelta.X;
            blendOrigin.Y -= originDelta.Y;
            blendOrigin.Z -= originDelta.Z;
        }
        ddgiData.Result.Constants.ViewPos -= originDelta;
    }
    ddgiData.ViewOrigin = renderContext.View.Origin;

    // Render Global SDF and Global Surface Atlas for software raytracing
    GlobalSignDistanceFieldPass::BindingData bindingDataSDF;
    if (GlobalSignDistanceFieldPass::Instance()->Render(renderContext, context, bindingDataSDF))
        return true;
    GlobalSurfaceAtlasPass::BindingData bindingDataSurfaceAtlas;
    if (GlobalSurfaceAtlasPass::Instance()->Render(renderContext, context, bindingDataSurfaceAtlas))
        return true;
    GPUTextureView* skybox = GBufferPass::Instance()->RenderSkybox(renderContext, context);
    PROFILE_GPU_CPU("Dynamic Diffuse Global Illumination");

    // Setup options
    auto& settings = renderContext.List->Settings.GlobalIllumination;
    const float probesSpacing = Math::Clamp(Graphics::GIProbesSpacing, 10.0f, 1000.0f); // GI probes placement spacing nearby camera (for closest cascade; gets automatically reduced for further cascades)
    int32 probeRaysCount; // Amount of rays to trace randomly around each probe
    switch (Graphics::GIQuality) // Ensure to match CS_TraceRays permutations
    {
    case Quality::Low:
        probeRaysCount = 96;
        break;
    case Quality::Medium:
        probeRaysCount = 128;
        break;
    case Quality::High:
        probeRaysCount = 192;
        break;
    case Quality::Ultra:
        probeRaysCount = 256;
        break;
    default:
        return true;
    }
    ASSERT_LOW_LAYER(probeRaysCount <= DDGI_TRACE_RAYS_LIMIT);
    const float indirectLightingIntensity = settings.Intensity;
    const float probeHistoryWeight = Math::Clamp(settings.TemporalResponse, 0.0f, 0.98f);
    const float distance = settings.Distance;

    // Automatically calculate amount of cascades to cover the GI distance at the current probes spacing
    const int32 idealProbesCount = 20; // Ideal amount of probes per-cascade to try to fit in order to cover whole distance
    int32 cascadesCount = 1;
    float idealDistance = idealProbesCount * probesSpacing;
    while (cascadesCount < 4 && idealDistance < distance)
    {
        idealDistance *= 2;
        cascadesCount++;
    }

    // Calculate the probes count based on the amount of cascades and the distance to cover
    const float cascadesDistanceScales[] = { 1.0f, 3.0f, 6.0f, 10.0f }; // Scales each cascade further away from the camera origin
    const float distanceExtent = distance / cascadesDistanceScales[cascadesCount - 1];
    const float verticalRangeScale = 0.8f; // Scales the probes volume size at Y axis (horizontal aspect ratio makes the DDGI use less probes vertically to cover whole screen)
    Int3 probesCounts(Float3::Ceil(Float3(distanceExtent, distanceExtent * verticalRangeScale, distanceExtent) / probesSpacing));
    const int32 maxProbeSize = Math::Max(DDGI_PROBE_RESOLUTION_IRRADIANCE, DDGI_PROBE_RESOLUTION_RADIANCE, DDGI_PROBE_RESOLUTION_DISTANCE) + 2;
    const int32 maxTextureSize = Math::Min(GPUDevice::Instance->Limits.MaximumTexture2DSize, GPU_MAX_TEXTURE_SIZE);
    while (probesCounts.X * probesCounts.Y * maxProbeSize > maxTextureSize
        || probesCounts.Z * cascadesCount * maxProbeSize > maxTextureSize)
    {
        // Decrease quality to ensure the probes texture won't overflow
        probesCounts -= 1;
    }

    // Initialize cascades
    float probesSpacings[4];
    Float3 viewOrigins[4];
    Float3 blendOrigins[4];
    for (int32 cascadeIndex = 0; cascadeIndex < cascadesCount; cascadeIndex++)
    {
        // Each cascade has higher spacing between probes
        float cascadeDistanceScale = cascadesDistanceScales[cascadeIndex];
        float cascadeProbesSpacing = probesSpacing * cascadeDistanceScale;
        probesSpacings[cascadeIndex] = cascadeProbesSpacing;

        // Calculate view origin for cascade by shifting it towards the view direction to account for better view frustum coverage
        Float3 viewOrigin = renderContext.View.Position;
        Float3 viewDirection = renderContext.View.Direction;
        const Float3 probesDistance = Float3(probesCounts - 1) * cascadeProbesSpacing;
        const float probesDistanceMax = probesDistance.MaxValue();
        const Float3 viewRayHit = CollisionsHelper::LineHitsBox(viewOrigin, viewOrigin + viewDirection * (probesDistanceMax * 2.0f), viewOrigin - probesDistance, viewOrigin + probesDistance);
        const float viewOriginOffset = viewRayHit.Y * probesDistanceMax * 0.6f; // Limit max movement
        viewOrigin += viewDirection * viewOriginOffset * Float3(1, 0.5f, 1); // Reduce vertical movement
        //viewOrigin = Float3::Zero;
        blendOrigins[cascadeIndex] = viewOrigin;
        const float viewOriginSnapping = cascadeProbesSpacing;
        viewOrigin = Float3::Floor(viewOrigin / viewOriginSnapping) * viewOriginSnapping;
        viewOrigins[cascadeIndex] = viewOrigin;
    }

    // Init buffers
    const int32 probesCountCascade = probesCounts.X * probesCounts.Y * probesCounts.Z;
    const int32 probesCountTotal = probesCountCascade * cascadesCount;
    if (probesCountTotal == 0 || indirectLightingIntensity <= ZeroTolerance)
        return true;
    int32 probesCountCascadeX = probesCounts.X * probesCounts.Y;
    int32 probesCountCascadeY = probesCounts.Z;
    int32 probesCountTotalX = probesCountCascadeX;
    int32 probesCountTotalY = probesCountCascadeY * cascadesCount;
    bool clear = false;
    bool withRadiance = EnumHasAnyFlags(renderContext.View.Flags, ViewFlags::Reflections) && renderContext.List->Settings.GlobalIllumination.Reflections == ReflectionsMode::DDGI;
    if (ddgiData.CascadesCount != cascadesCount || Math::NotNearEqual(ddgiData.Cascades[0].ProbesSpacing, probesSpacing) || ddgiData.ProbeCounts != probesCounts || ddgiData.ProbeRaysCount != probeRaysCount || withRadiance != (ddgiData.ProbesRadiance != nullptr))
    {
        PROFILE_CPU_NAMED("Init");
        ddgiData.Release();
        ddgiData.CascadesCount = cascadesCount;
        ddgiData.ProbeRaysCount = probeRaysCount;
        ddgiData.ProbesCountTotal = probesCountTotal;
        ddgiData.ProbeCounts = probesCounts;
        for (int32 cascadeIndex = 0; cascadeIndex < cascadesCount; cascadeIndex++)
        {
            auto& cascade = ddgiData.Cascades[cascadeIndex];
            cascade.Clear();
            cascade.ProbesSpacing = probesSpacings[cascadeIndex];
            cascade.ProbesOrigin = viewOrigins[cascadeIndex];
        }

        // Allocate probes textures
        uint64 memUsage = 0;
        auto desc = GPUTextureDescription::New2D(probesCountTotalX, probesCountTotalY, PixelFormat::Unknown);
#define INIT_TEXTURE(texture, format, width, height) desc.Format = format; desc.Width = width; desc.Height = height; ddgiData.texture = RenderTargetPool::Get(desc); if (!ddgiData.texture) return true; memUsage += ddgiData.texture->GetMemoryUsage(); RENDER_TARGET_POOL_SET_NAME(ddgiData.texture, "DDGI." #texture)
        desc.Flags = GPUTextureFlags::ShaderResource | GPUTextureFlags::UnorderedAccess;
        INIT_TEXTURE(ProbesTrace, PixelFormat::R16G16B16A16_Float, probeRaysCount, Math::Min(probesCountCascade, DDGI_TRACE_RAYS_PROBES_COUNT_LIMIT));
        INIT_TEXTURE(ProbesData, PixelFormat::R8G8B8A8_SNorm, probesCountTotalX, probesCountTotalY);
        INIT_TEXTURE(ProbesDataScratch, PixelFormat::R8G8B8A8_SNorm, probesCountTotalX, probesCountTotalY);
        // TODO: add BC6H compression to probes data (https://github.com/knarkowicz/GPURealTimeBC6H)
        INIT_TEXTURE(ProbesIrradiance, PixelFormat::R11G11B10_Float, probesCountTotalX * (DDGI_PROBE_RESOLUTION_IRRADIANCE + 2), probesCountTotalY * (DDGI_PROBE_RESOLUTION_IRRADIANCE + 2));
        if (withRadiance)
        {
            INIT_TEXTURE(ProbesRadiance, PixelFormat::R11G11B10_Float, probesCountTotalX * (DDGI_PROBE_RESOLUTION_RADIANCE + 2), probesCountTotalY * (DDGI_PROBE_RESOLUTION_RADIANCE + 2));
        }
        INIT_TEXTURE(ProbesDistance, PixelFormat::R16G16_Float, probesCountTotalX * (DDGI_PROBE_RESOLUTION_DISTANCE + 2), probesCountTotalY * (DDGI_PROBE_RESOLUTION_DISTANCE + 2));
#if DDGI_DEBUG_INSTABILITY
        INIT_TEXTURE(ProbesInstability, PixelFormat::R16_Float, probesCountTotalX * (DDGI_PROBE_RESOLUTION_IRRADIANCE + 2), probesCountTotalY * (DDGI_PROBE_RESOLUTION_IRRADIANCE + 2));
#endif
#undef INIT_TEXTURE
#define INIT_BUFFER(buffer, name) ddgiData.buffer = GPUDevice::Instance->CreateBuffer(TEXT(name)); if (!ddgiData.buffer || ddgiData.buffer->Init(desc2)) return true; memUsage += ddgiData.buffer->GetMemoryUsage();
        GPUBufferDescription desc2 = GPUBufferDescription::Raw((probesCountCascade + 1) * sizeof(uint32), GPUBufferFlags::ShaderResource | GPUBufferFlags::UnorderedAccess);
        INIT_BUFFER(ActiveProbes, "DDGI.ActiveProbes");
        desc2 = GPUBufferDescription::Buffer(sizeof(GPUDispatchIndirectArgs) * Math::DivideAndRoundUp(probesCountCascade, DDGI_TRACE_RAYS_PROBES_COUNT_LIMIT), GPUBufferFlags::Argument | GPUBufferFlags::UnorderedAccess, PixelFormat::R32_UInt, nullptr, sizeof(uint32));
        INIT_BUFFER(UpdateProbesInitArgs, "DDGI.UpdateProbesInitArgs");
#if DDGI_DEBUG_STATS
        desc2 = GPUBufferDescription::Raw(sizeof(StatsData), GPUBufferFlags::UnorderedAccess);
        INIT_BUFFER(StatsWrite, "DDGI.StatsWrite");
        desc2 = desc2.ToStagingReadback();
        INIT_BUFFER(StatsRead, "DDGI.StatsRead");
#endif
#undef INIT_BUFFER
        ddgiData.MemoryUsage = (uint32)memUsage;
        LOG(Info, "Dynamic Diffuse Global Illumination probes: {0}, memory usage: {1} MB", probesCountTotal, memUsage / (1024 * 1024));
        clear = true;
    }
#if COMPILE_WITH_DEV_ENV
    clear |= ddgiData.LastFrameUsed <= LastFrameShaderReload;
#endif
    if (clear)
    {
        // Clear probes
        PROFILE_GPU("Clear");
        context->ClearUA(ddgiData.ProbesData, Float4::Zero);
        context->ClearUA(ddgiData.ProbesIrradiance, Float4::Zero);
        if (ddgiData.ProbesRadiance)
            context->ClearUA(ddgiData.ProbesRadiance, Float4::Zero);
        context->ClearUA(ddgiData.ProbesDistance, Float4::Zero);
#if DDGI_DEBUG_INSTABILITY
        context->ClearUA(ddgiData.ProbesInstability, Float4::Zero);
#endif
        ddgiData.FramesSinceClear = 0;
    }
    ddgiData.LastFrameUsed = Engine::FrameCount;
    ddgiData.FramesSinceClear++;

    // Calculate which cascades should be updated this frame
    const uint64 cascadeFrequencies[] = { 2, 3, 5, 7 };
    //const uint64 cascadeFrequencies[] = { 1, 2, 3, 5 };
    //const uint64 cascadeFrequencies[] = { 1, 1, 1, 1 };
    //const uint64 cascadeFrequencies[] = { 10, 10, 10, 10 };
    bool cascadeSkipUpdate[4];
    int32 maxCascadesPerFrame = renderContext.View.IsSingleFrame ? cascadesCount : 2;
    for (int32 cascadeIndex = 0; cascadeIndex < cascadesCount; cascadeIndex++)
    {
        auto& cascade = ddgiData.Cascades[cascadeIndex];
#if DDGI_DEBUG_FORCE_UPDATE
        cascade.PendingUpdate = true;
        cascadeSkipUpdate[cascadeIndex] = false;
#else
        cascade.PendingUpdate |= !clear && (ddgiData.LastFrameUsed % cascadeFrequencies[cascadeIndex]) != 0;
        cascade.PendingUpdate |= !GPU_SPREAD_WORKLOAD;
        cascade.PendingUpdate |= cascade.PendingDirtyRegion;
        cascadeSkipUpdate[cascadeIndex] = !cascade.PendingUpdate || maxCascadesPerFrame-- <= 0;
        if (cascadeFrequencies[cascadeIndex] == 1)
        {
            cascade.PendingUpdate = true;
            cascadeSkipUpdate[cascadeIndex] = false;
        }
#endif
    }

    // Compute scrolling (probes are placed around camera but are scrolling to increase stability during movement)
    for (int32 cascadeIndex = 0; cascadeIndex < cascadesCount; cascadeIndex++)
    {
        if (cascadeSkipUpdate[cascadeIndex])
            continue;
        auto& cascade = ddgiData.Cascades[cascadeIndex];
        cascade.PendingUpdate = false;
        cascade.PendingDirtyRegion = false;

        // Calculate the count of grid cells between the view origin and the scroll anchor
        const Float3 volumeOrigin = cascade.GetOrigin();
        const Float3 translation = viewOrigins[cascadeIndex] - volumeOrigin;
        for (int32 axis = 0; axis < 3; axis++)
        {
            const float value = translation.Raw[axis] / cascade.ProbesSpacing;
            const int32 scroll = value >= 0.0f ? (int32)Math::Floor(value) : (int32)Math::Ceil(value);
            cascade.ProbeScrollOffsets.Raw[axis] += scroll;
            cascade.ProbeScrollClears.Raw[axis] = scroll;
        }

        // Shift the volume origin based on scroll offsets for each axis once it overflows
        for (int32 axis = 0; axis < 3; axis++)
        {
            const int32 probeCount = ddgiData.ProbeCounts.Raw[axis];
            int32& scrollOffset = cascade.ProbeScrollOffsets.Raw[axis];
            while (scrollOffset >= probeCount)
            {
                cascade.ProbesOrigin.Raw[axis] += cascade.ProbesSpacing * probeCount;
                scrollOffset -= probeCount;
            }
            while (scrollOffset <= -probeCount)
            {
                cascade.ProbesOrigin.Raw[axis] -= cascade.ProbesSpacing * probeCount;
                scrollOffset += probeCount;
            }
        }
    }

    // Upload constants
    {
        Platform::MemoryClear(&ddgiData.Result.Constants, sizeof(ConstantsData));
        ddgiData.Result.Constants.CascadesCount = cascadesCount;
        ddgiData.Result.Constants.ProbesCounts[0] = probesCounts.X;
        ddgiData.Result.Constants.ProbesCounts[1] = probesCounts.Y;
        ddgiData.Result.Constants.ProbesCounts[2] = probesCounts.Z;
        for (int32 cascadeIndex = 0; cascadeIndex < cascadesCount; cascadeIndex++)
        {
            auto& cascade = ddgiData.Cascades[cascadeIndex];
            ddgiData.Result.Constants.ProbesOriginAndSpacing[cascadeIndex] = Float4(cascade.ProbesOrigin, cascade.ProbesSpacing);
            ddgiData.Result.Constants.BlendOrigin[cascadeIndex] = Float4(blendOrigins[cascadeIndex], 0.0f);
            ddgiData.Result.Constants.ProbesScrollOffsets[cascadeIndex] = Int4(cascade.ProbeScrollOffsets, 0);
        }
        ddgiData.Result.Constants.BlendOrigin[0].W = ddgiData.ProbesRadiance ? 1.0f : 0.0f; // Use radiance flag
        ddgiData.Result.Constants.RayMaxDistance = distance;
        ddgiData.Result.Constants.ViewPos = renderContext.View.Position;
        ddgiData.Result.Constants.RaysCount = probeRaysCount;
        ddgiData.Result.Constants.ProbeHistoryWeight = probeHistoryWeight;
        ddgiData.Result.Constants.IndirectLightingIntensity = indirectLightingIntensity;
        ddgiData.Result.Constants.IndirectShadowsStrength = settings.IndirectShadowsStrength;
        ddgiData.Result.Constants.FallbackIrradiance = settings.FallbackIrradiance.ToFloat4();
        ddgiData.Result.ProbesData = ddgiData.ProbesData->View();
        ddgiData.Result.ProbesDistance = ddgiData.ProbesDistance->View();
        ddgiData.Result.ProbesIrradiance = ddgiData.ProbesIrradiance->View();
        ddgiData.Result.ProbesRadiance = ddgiData.ProbesRadiance ? ddgiData.ProbesRadiance->View() : nullptr;

        Data0 data;
        InitData0(renderContext, ddgiData, data);

        // Compute random rotation matrix for probe rays orientation (randomized every frame)
        Matrix3x3 raysRotationMatrix;
        CalculateVolumeRandomRotation(raysRotationMatrix);
        Quaternion& raysRotation = *(Quaternion*)&data.RaysRotation;
        Quaternion::RotationMatrix(raysRotationMatrix, raysRotation);
        raysRotation.Conjugate();

        data.GlobalSDF = bindingDataSDF.Constants;
        data.GlobalSurfaceAtlas = bindingDataSurfaceAtlas.Constants;
        data.ResetBlend = clear ? 1.0f : 0.0f;
        for (int32 cascadeIndex = 0; cascadeIndex < cascadesCount; cascadeIndex++)
        {
            auto& cascade = ddgiData.Cascades[cascadeIndex];
            data.ProbeScrollClears[cascadeIndex] = Int4(cascade.ProbeScrollClears, 0);
        }
        data.ViewDir = renderContext.View.Direction;
        data.SkyboxIntensity = renderContext.List->Sky ? renderContext.List->Sky->GetIndirectLightingIntensity() : 1.0f;
        data.QuantizationError = RenderTools::GetColorQuantizationError(ddgiData.ProbesIrradiance->Format());
        context->UpdateCB(_cb0, &data);
        context->BindCB(0, _cb0);
    }

    // Update probes
    {
        uint32 threadGroupsX;
#if DDGI_DEBUG_STATS
        uint32 zero[4] = {};
        context->ClearUA(ddgiData.StatsWrite, zero);
#endif
        for (int32 cascadeIndex = 0; cascadeIndex < cascadesCount; cascadeIndex++)
        {
            if (cascadeSkipUpdate[cascadeIndex])
                continue;

            // Classify probes (activation/deactivation and relocation)
            {
                PROFILE_GPU_CPU_NAMED("Classify Probes");
                uint32 activeProbesCount = 0;
                context->UpdateBuffer(ddgiData.ActiveProbes, &activeProbesCount, sizeof(uint32), 0);
                threadGroupsX = Math::DivideAndRoundUp(probesCountCascade, DDGI_PROBE_CLASSIFY_GROUP_SIZE);
                context->BindSR(0, bindingDataSDF.Texture ? bindingDataSDF.Texture->ViewVolume() : nullptr);
                context->BindSR(1, bindingDataSDF.TextureMip ? bindingDataSDF.TextureMip->ViewVolume() : nullptr);
                context->BindUA(0, ddgiData.Result.ProbesData);
                context->BindUA(1, ddgiData.ActiveProbes->View());
                Data1 data;
                data.CascadeIndex = cascadeIndex;
                context->UpdateCB(_cb1, &data);
                context->BindCB(1, _cb1);
                context->Dispatch(_csClassify, threadGroupsX, 1, 1);
                context->ResetUA();
                context->ResetSR();
            }

            // Build indirect args for probes updating (loop over active-only probes)
            {
                PROFILE_GPU_CPU_NAMED("Init Args");
                context->BindSR(0, ddgiData.ActiveProbes->View());
                context->BindUA(0, ddgiData.UpdateProbesInitArgs->View());
                context->Dispatch(_csUpdateProbesInitArgs, 1, 1, 1);
                context->ResetUA();
            }

            // For inactive probes, search nearby ones to find the closest valid for quick fallback when sampling irradiance
            {
                PROFILE_GPU_CPU_NAMED("Update Inactive Probes");
                // Each step reads a complete snapshot; workgroup barriers cannot order
                // reads and writes to neighboring probes in other workgroups.
                auto* source = ddgiData.Result.ProbesData;
                auto* target = ddgiData.ProbesDataScratch->View();
                Data1 data;
                data.CascadeIndex = cascadeIndex;
                const int32 iterations = Math::CeilToInt(Math::Log2((float)Math::Min(probesCounts.MaxValue(), DDGI_PROBE_EMPTY_AREA_DENSITY) + 1.0f));
                // Repeat the finest step if needed to leave the result in ProbesData.
                const int32 passes = iterations + (iterations & 1);
                for (int32 i = 0; i < passes; i++)
                {
                    data.StepSize = 1 << Math::Max(iterations - 1 - i, 0);
                    context->BindSR(0, source);
                    context->BindUA(0, target);
                    context->UpdateCB(_cb1, &data);
                    context->Dispatch(_csUpdateInactiveProbes, threadGroupsX, 1, 1);
                    context->ResetSR();
                    context->ResetUA();
                    Swap(source, target);
                }
            }

            // Update probes in batches so ProbesTrace texture can be smaller
            uint32 arg = 0;
            // TODO: use rays allocator to dispatch raytracing in packets (eg. 8 threads in a group instead of hardcoded limit)
            for (int32 probesOffset = 0; probesOffset < probesCountCascade; probesOffset += DDGI_TRACE_RAYS_PROBES_COUNT_LIMIT)
            {
                Data1 data;
                data.CascadeIndex = cascadeIndex;
                data.ProbeIndexOffset = probesOffset;
                context->UpdateCB(_cb1, &data);
                context->BindCB(1, _cb1);

                // Trace rays from probes
                {
                    PROFILE_GPU_CPU_NAMED("Trace Rays");

                    // Global SDF with Global Surface Atlas software raytracing (thread X - per probe ray, thread Y - per probe)
                    context->BindSR(0, bindingDataSDF.Texture ? bindingDataSDF.Texture->ViewVolume() : nullptr);
                    context->BindSR(1, bindingDataSDF.TextureMip ? bindingDataSDF.TextureMip->ViewVolume() : nullptr);
                    context->BindSR(2, bindingDataSurfaceAtlas.Chunks ? bindingDataSurfaceAtlas.Chunks->View() : nullptr);
                    context->BindSR(3, bindingDataSurfaceAtlas.CulledObjects ? bindingDataSurfaceAtlas.CulledObjects->View() : nullptr);
                    context->BindSR(4, bindingDataSurfaceAtlas.Objects ? bindingDataSurfaceAtlas.Objects->View() : nullptr);
                    context->BindSR(5, bindingDataSurfaceAtlas.AtlasDepth->View());
                    context->BindSR(6, bindingDataSurfaceAtlas.AtlasLighting->View());
                    context->BindSR(7, ddgiData.Result.ProbesData);
                    context->BindSR(8, skybox);
                    context->BindSR(9, ddgiData.ActiveProbes->View());
                    context->BindUA(0, ddgiData.ProbesTrace->View());
#if DDGI_DEBUG_STATS
                    context->BindUA(1, ddgiData.StatsWrite->View());
#endif
                    context->DispatchIndirect(_csTraceRays[(int32)Graphics::GIQuality], ddgiData.UpdateProbesInitArgs, arg);
                    context->ResetUA();
                    context->ResetSR();
                }

                // Update probes irradiance and distance textures (one thread-group per probe)
                {
                    PROFILE_GPU_CPU_NAMED("Update Probes");
                    GPUComputePass pass(context);

                    // Batch barriers to avoid them mid-pass
                    pass.Transition(ddgiData.ProbesData, GPUResourceAccess::UnorderedAccess);
                    pass.Transition(ddgiData.ProbesIrradiance, GPUResourceAccess::UnorderedAccess);
                    if (ddgiData.ProbesRadiance)
                        pass.Transition(ddgiData.ProbesRadiance, GPUResourceAccess::UnorderedAccess);

                    // Distance
                    context->BindSR(1, ddgiData.ProbesTrace->View());
                    context->BindSR(2, ddgiData.ActiveProbes->View());
                    context->BindUA(0, ddgiData.Result.ProbesDistance);
                    context->BindUA(1, ddgiData.Result.ProbesData);
                    context->DispatchIndirect(_csUpdateProbesDistance, ddgiData.UpdateProbesInitArgs, arg);

                    // Radiance
                    if (ddgiData.ProbesRadiance)
                    {
                        context->BindUA(0, ddgiData.Result.ProbesRadiance);
                        context->DispatchIndirect(_csUpdateProbesRadiance, ddgiData.UpdateProbesInitArgs, arg);
                    }

                    // Irradiance
                    context->BindUA(0, ddgiData.Result.ProbesIrradiance);
                    context->BindUA(1, ddgiData.Result.ProbesData);
#if DDGI_DEBUG_INSTABILITY
                    context->BindUA(2, ddgiData.ProbesInstability->View());
#endif
                    context->DispatchIndirect(_csUpdateProbesIrradiance, ddgiData.UpdateProbesInitArgs, arg);
                    context->ResetUA();
                    context->ResetSR();
                }

                arg += sizeof(GPUDispatchIndirectArgs);
            }
        }

#if DDGI_DEBUG_STATS
        // Update stats
        {
            StatsData stats;
            if (void* mapped = ddgiData.StatsRead->Map(GPUResourceMapMode::Read | GPUResourceMapMode::NoWait))
            {
                Platform::MemoryCopy(&stats, mapped, sizeof(stats));
                ddgiData.StatsRead->Unmap();
                ddgiData.StatsProbes.Add(stats.ProbesCount);
                ddgiData.StatsRays.Add(stats.RaysCount);
            }
            context->CopyBuffer(ddgiData.StatsRead, ddgiData.StatsWrite, sizeof(stats));
            if (++ddgiData.StatsFrames >= DDGI_DEBUG_STATS_FRAMES)
            {
                ddgiData.StatsFrames = 0;
                stats.ProbesCount = ddgiData.StatsProbes.Average();
                stats.RaysCount = ddgiData.StatsRays.Average();
                LOG(Info, "DDGI active probes: {}, traced rays: {} per frame, rays per probe: {}", stats.ProbesCount, stats.RaysCount, stats.ProbesCount > 0 ? stats.RaysCount / stats.ProbesCount : 0);
            }
        }
#endif
    }

#if COMPILE_WITH_PROFILER
    UpdateGIDump(renderContext.Buffers, ddgiData);
#endif

    return false;
}

bool DynamicDiffuseGlobalIlluminationPass::Render(RenderContext& renderContext, GPUContext* context, DDGICustomBuffer*& ddgiDataPtr, bool& render)
{
    if (checkIfSkipPass())
        return true;
    if (renderContext.List->Scenes.Count() == 0)
        return true;
    RenderBuffers* renderBuffers = renderContext.Buffers;
    render = true;
    if (renderContext.View.IsOfflinePass)
    {
        // During offline pass (eg. probes rendering) we can try reuse main game viewport or editor viewport DDGI probes
        // TODO: apply it for transparency too (in DynamicDiffuseGlobalIlluminationPass::Get)
        for (auto* task : RenderTask::Tasks)
        {
            if (auto* sceneTask = ScriptingObject::Cast<SceneRenderTask>(task))
            {
                auto* sceneTaskDDGI = sceneTask->Buffers ? sceneTask->Buffers->FindCustomBuffer<DDGICustomBuffer>(TEXT("DDGI")) : nullptr;
                if (sceneTaskDDGI && sceneTaskDDGI->IsFresh())
                {
                    // Reuse DDGI from this task
                    renderBuffers = sceneTask->Buffers;
                    render = false;
                    break;
                }
            }
        }
    }
    auto& ddgiData = *renderBuffers->GetCustomBuffer<DDGICustomBuffer>(TEXT("DDGI"));
    ddgiDataPtr = &ddgiData;
    if (render && ddgiData.LastFrameUsed == Engine::FrameCount)
        render = false;

    if (render)
    {
        if (RenderInner(renderContext, context, ddgiData))
        {
            context->ResetRenderTarget();
            context->ResetSR();
            context->ResetUA();
            context->SetViewportAndScissors(renderContext.View.ScreenSize.X, renderContext.View.ScreenSize.Y);
            return true;
        }
    }

    return false;
}

bool DynamicDiffuseGlobalIlluminationPass::Render(RenderContext& renderContext, GPUContext* context, GPUTextureView* lightBuffer)
{
    // Get DDGI
    DDGICustomBuffer* ddgiData = nullptr;
    bool render = false;
    if (Render(renderContext, context, ddgiData, render))
        return true;

    // Render indirect lighting
    if (lightBuffer)
    {
        PROFILE_GPU_CPU_NAMED("Indirect Lighting");
#if 0
        // DDGI indirect lighting debug preview
        context->Clear(lightBuffer, Color::Transparent);
#endif
        if (!render)
        {
            // Bind constants if not set to draw DDGI
            Data0 data;
            InitData0(renderContext, *ddgiData, data);
            context->UpdateCB(_cb0, &data);
            context->BindCB(0, _cb0);
        }
        GPUTexture* depthBuffer = renderContext.Buffers->DepthBuffer;
        context->BindSR(0, renderContext.Buffers->GBuffer0->View());
        context->BindSR(1, renderContext.Buffers->GBuffer1->View());
        context->BindSR(2, renderContext.Buffers->GBuffer2->View());
        context->BindSR(3, depthBuffer->View());
        context->BindSR(4, ddgiData->Result.ProbesData);
        context->BindSR(5, ddgiData->Result.ProbesDistance);
        context->BindSR(6, ddgiData->Result.ProbesIrradiance);
        auto& settings = renderContext.List->Settings.GlobalIllumination;
        if (settings.IndirectResolution == ResolutionMode::Full || !MultiScaler::Instance()->IsReady())
        {
            // Full-res
            GPUTextureView* depthBufferRTV = EnumHasAnyFlags(depthBuffer->Flags(), GPUTextureFlags::ReadOnlyDepthView) ? depthBuffer->ViewReadOnlyDepth() : nullptr;
            GPUDrawPass pass(context, depthBufferRTV, GPUDrawPassAction::Load, lightBuffer);
            if (_depthBounds)
                context->SetDepthBounds(GPU_DEPTH_RANGE_BOUNDS(GPU_DEPTH_RANGE_MIN, RenderTools::DepthBoundMaxBackground));
            context->SetViewportAndScissors(renderContext.View.ScreenSize.X, renderContext.View.ScreenSize.Y);
            context->SetState(_psIndirectLighting[Graphics::GICascadesBlending ? 1 : 0]);
            context->DrawFullscreenTriangle();
            if (_depthBounds)
                context->SetDepthBounds();
        }
        else
        {
            // Upscale
            auto width = RenderTools::GetResolution((int32)renderContext.View.ScreenSize.X, settings.IndirectResolution);
            auto height = RenderTools::GetResolution((int32)renderContext.View.ScreenSize.Y, settings.IndirectResolution);
            auto temp = RenderTargetPool::Get(GPUTextureDescription::New2D(width, height, lightBuffer->GetFormat(), GPUTextureFlags::ShaderResource | GPUTextureFlags::RenderTarget));
            context->SetViewportAndScissors((float)width, (float)height);
            context->SetRenderTarget(temp->View());
            context->SetState(_psIndirectLighting[Graphics::GICascadesBlending ? 3 : 2]);
            context->DrawFullscreenTriangle();
            context->ResetRenderTarget();
            // TODO: consider mixing with temporal-filter to reduce flickering (GI is quite smooth so easy to get rid of ghosting)
            MultiScaler::Instance()->BilateralUpscale(context, Viewport(Float2(renderContext.View.ScreenSize)), temp, lightBuffer, depthBuffer, renderContext.Buffers->GBuffer1, BlendingMode::Add);
            RenderTargetPool::Release(temp);
            context->SetViewportAndScissors(renderContext.View.ScreenSize.X, renderContext.View.ScreenSize.Y);
        }
    }

#if GPU_ENABLE_DEVELOPMENT
    // Probes debug drawing
    if (renderContext.View.Mode == ViewMode::GlobalIllumination && lightBuffer)
    {
        PROFILE_GPU_CPU_NAMED("Debug Probes");
        if (!_debugModel)
            _debugModel = Content::LoadAsyncInternal<Model>(TEXT("Editor/Primitives/Sphere"));
        if (!_debugMaterial)
            _debugMaterial = Content::LoadAsyncInternal<MaterialBase>(TEXT("Editor/DebugMaterials/DDGIDebugProbes"));
        if (_debugModel && _debugModel->IsLoaded() && _debugModel->CanBeRendered() && _debugModel->IsInitialized() && _debugMaterial && _debugMaterial->IsLoaded())
        {
            RenderContext debugRenderContext(renderContext);
            Matrix world;
            Matrix::Scaling(Float3(0.2f), world);
            const Mesh& debugMesh = _debugModel->LODs[0].Meshes[0];
            DrawCall drawCall;
            {
                // Setup draw call
                debugMesh.GetDrawCallGeometry(drawCall);
                drawCall.InstanceCount = 1;
                drawCall.Material = _debugMaterial;
                drawCall.World = world;
                drawCall.ObjectPosition = drawCall.World.GetTranslation();
                drawCall.ObjectRadius = (float)debugMesh.GetSphere().Radius * drawCall.World.GetScaleVector().GetAbsolute().MaxValue();
                drawCall.Surface.GeometrySize = debugMesh.GetBox().GetSize();
                drawCall.Surface.PrevWorld = world;
            }
            constexpr int32 maxProbesPerDrawing = 32 * 1024;
            int32 probesDrawingStart = 0;
            while (probesDrawingStart < ddgiData->ProbesCountTotal)
            {
                debugRenderContext.List = RenderList::GetFromPool();
                debugRenderContext.View.Pass = DrawPass::GBuffer;
                debugRenderContext.View.Prepare(debugRenderContext);
                const int32 probesDrawingEnd = Math::Min(probesDrawingStart + maxProbesPerDrawing, ddgiData->ProbesCountTotal);
                BatchedDrawCall batchedDrawCall(debugRenderContext.List);
                batchedDrawCall.DrawCall = drawCall;
                batchedDrawCall.DrawCall.InstanceCount = probesDrawingEnd - probesDrawingStart;
                batchedDrawCall.Instances.AddUninitialized(batchedDrawCall.DrawCall.InstanceCount);
                ShaderObjectData* instances = batchedDrawCall.Instances.Get();
                for (int32 probeIndex = probesDrawingStart; probeIndex < probesDrawingEnd; probeIndex++)
                {
                    drawCall.PerInstanceRandom = (float)probeIndex; // Used by DDGIDebugProbes material to fetch probe data
                    instances[probeIndex].Store(drawCall);
                }
                const int32 batchIndex = debugRenderContext.List->BatchedDrawCalls.Add(MoveTemp(batchedDrawCall));
                debugRenderContext.List->DrawCallsLists[(int32)DrawCallsListType::GBuffer].PreBatchedDrawCalls.Add(batchIndex);
                debugRenderContext.List->SortDrawCalls(debugRenderContext, false, DrawCallsListType::GBuffer);
                context->SetViewportAndScissors(debugRenderContext.View.ScreenSize.X, debugRenderContext.View.ScreenSize.Y);
                GPUTextureView* targetBuffers[5] =
                {
                    lightBuffer,
                    renderContext.Buffers->GBuffer0->View(),
                    renderContext.Buffers->GBuffer1->View(),
                    renderContext.Buffers->GBuffer2->View(),
                    renderContext.Buffers->GBuffer3->View(),
                };
                context->SetRenderTarget(*renderContext.Buffers->DepthBuffer, ToSpan(targetBuffers, ARRAY_COUNT(targetBuffers)));
                {
                    // Pass DDGI data to the material
                    _debugMaterial->SetParameterValue(TEXT("ProbesData"), Variant(ddgiData->ProbesData));
    #if DDGI_DEBUG_INSTABILITY
                    _debugMaterial->SetParameterValue(TEXT("ProbesIrradiance"), Variant(ddgiData->ProbesInstability));
    #else
                    _debugMaterial->SetParameterValue(TEXT("ProbesIrradiance"), Variant(ddgiData->ProbesIrradiance));
    #endif
                    _debugMaterial->SetParameterValue(TEXT("ProbesDistance"), Variant(ddgiData->ProbesDistance));
                    _debugMaterial->SetParameterValue(TEXT("ProbesRadiance"), Variant(ddgiData->ProbesRadiance));
                    auto cb = _debugMaterial->GetShader()->GetCB(3);
                    if (cb)
                    {
                        context->UpdateCB(cb, &ddgiData->Result.Constants);
                        context->BindCB(3, cb);
                    }
                }
                debugRenderContext.List->ExecuteDrawCalls(debugRenderContext, DrawCallsListType::GBuffer);
                RenderList::ReturnToPool(debugRenderContext.List);
                probesDrawingStart = probesDrawingEnd;
            }
        }
    }
#endif

    context->ResetRenderTarget();
    context->ResetSR();
    context->ResetUA();
    context->SetViewportAndScissors(renderContext.View.ScreenSize.X, renderContext.View.ScreenSize.Y);
    return false;
}

bool DynamicDiffuseGlobalIlluminationPass::RenderReflections(RenderContext& renderContext, GPUContext* context, GPUTextureView* reflectionsBuffer)
{
    // Get DDGI
    DDGICustomBuffer* ddgiData = nullptr;
    bool render = false;
    if (Render(renderContext, context, ddgiData, render))
        return true;

    // Render specular lighting
    if (reflectionsBuffer && ddgiData->Result.ProbesRadiance)
    {
        PROFILE_GPU_CPU_NAMED("Specular Lighting");
        if (!render)
        {
            // Bind constants if not set to draw DDGI
            Data0 data;
            InitData0(renderContext, *ddgiData, data);
            context->UpdateCB(_cb0, &data);
            context->BindCB(0, _cb0);
        }
        context->BindSR(0, renderContext.Buffers->GBuffer0->View());
        context->BindSR(1, renderContext.Buffers->GBuffer1->View());
        context->BindSR(2, renderContext.Buffers->GBuffer2->View());
        context->BindSR(3, renderContext.Buffers->DepthBuffer->View());
        context->BindSR(4, ddgiData->Result.ProbesData);
        context->BindSR(5, ddgiData->Result.ProbesDistance);
        context->BindSR(6, ddgiData->Result.ProbesRadiance);
        auto& settings = renderContext.List->Settings.GlobalIllumination;
        if (settings.ReflectionsResolution == ResolutionMode::Full || !MultiScaler::Instance()->IsReady())
        {
            // Full-res
            GPUDrawPass pass(context, reflectionsBuffer, GPUDrawPassAction::Store);
            context->SetViewportAndScissors(renderContext.View.ScreenSize.X, renderContext.View.ScreenSize.Y);
            context->SetState(_psSpecularLighting);
            context->DrawFullscreenTriangle();
        }
        else
        {
            // Upscale
            auto width = RenderTools::GetResolution((int32)renderContext.View.ScreenSize.X, settings.ReflectionsResolution);
            auto height = RenderTools::GetResolution((int32)renderContext.View.ScreenSize.Y, settings.ReflectionsResolution);
            auto temp = RenderTargetPool::Get(GPUTextureDescription::New2D(width, height, reflectionsBuffer->GetFormat(), GPUTextureFlags::ShaderResource | GPUTextureFlags::RenderTarget));
            context->SetViewportAndScissors((float)width, (float)height);
            context->SetRenderTarget(temp->View());
            context->SetState(_psSpecularLighting);
            context->DrawFullscreenTriangle();
            context->ResetRenderTarget();
            MultiScaler::Instance()->BilateralUpscale(context, Viewport(Float2(renderContext.View.ScreenSize)), temp, reflectionsBuffer, renderContext.Buffers->DepthBuffer, renderContext.Buffers->GBuffer1);
            RenderTargetPool::Release(temp);
            context->SetViewportAndScissors(renderContext.View.ScreenSize.X, renderContext.View.ScreenSize.Y);
        }
        context->ResetSR();
        context->ResetRenderTarget();
    }

    return false;
}

void DynamicDiffuseGlobalIlluminationPass::UpdateRegions(const RenderBuffers* buffers, Span<BoundingBox> regions)
{
#if !DDGI_DEBUG_FORCE_UPDATE
    auto* ddgiData = buffers->FindCustomBuffer<DDGICustomBuffer>(TEXT("DDGI"));
    if (ddgiData && ddgiData->CascadesCount != 0)
    {
        // TODO: this should build a list of probe indices to update and use it in the next frame to update only those probes (in CS_UpdateProbes) - only if next frame is in-between normal cascade updates
        // TODO: test on other cascades than the first one
        auto& cascade = ddgiData->Cascades[0];
        auto cascadeBounds = cascade.GetBounds(*ddgiData);
        for (const BoundingBox& region : regions)
        {
            cascade.PendingDirtyRegion |= region.Intersects(cascadeBounds);
            if (cascade.PendingDirtyRegion)
                return;
        }
    }
#endif
}
