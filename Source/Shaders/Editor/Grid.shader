// Adaptive editor grid.
// The cell size is picked per pixel from the screen-space density of the world position (powers of ten, from 1 unit = 1 cm),
// so the grid stays useful at any scale: fine around small objects up close, coarse from far away.
// Lines are a constant width in pixels and anti-aliased with screen-space derivatives
// Approach based on:
// "The Best Darn Grid Shader (Yet)", Medium, Oct 2023
// Ben Golus
// https://bgolus.medium.com/the-best-darn-grid-shader-yet-727f9278b9d8#3e73

#define MIN_DERIV 0.00001f
// The smallest cell size in world units (1 cm)
#define MIN_CELL_SIZE 1.0f
// The smallest spacing between lines on screen (in pixels) before a level fades out
#define MIN_CELL_PIXELS 10.0f
// Line opacity of the finest visible level and of the levels above it
#define MINOR_ALPHA 0.3f
#define MAJOR_ALPHA 0.75f

#include "./Flax/Common.hlsl"

META_CB_BEGIN(0, Data)
float4x4 ViewProjectionMatrix;
float4 GridColor;
float3 ViewPos;
float Far;
float3 ViewOrigin;
float GridSize;
META_CB_END

// Geometry data passed to the vertex shader
struct ModelInput
{
    float3 Position : POSITION;
};

// Interpolants passed from the vertex shader
struct VertexOutput
{
    float4 Position : SV_Position;
    float3 WorldPosition : TEXCOORD1;
};

// Interpolants passed to the pixel shader
struct PixelInput
{
    float4 Position : SV_Position;
    float3 WorldPosition : TEXCOORD1;
};

// Vertex shader function for grid rendering
META_VS(true, FEATURE_LEVEL_ES2)
META_VS_IN_ELEMENT(POSITION, 0, R32G32B32_FLOAT, 0, ALIGN, PER_VERTEX, 0, true)
VertexOutput VS_Grid(ModelInput input)
{
    VertexOutput output;
    input.Position.xyz += float3(ViewPos.x, 0, ViewPos.z);
    output.WorldPosition = input.Position.xyz + ViewOrigin;
    float3 geoPosition = input.Position.xyz - float3(0, ViewOrigin.y, 0);
    output.Position = mul(float4(geoPosition, 1), ViewProjectionMatrix);
    return output;
}

// Coverage of the lines of a grid level. coord: position in cells, deriv: cells per pixel, widthPx: line width in pixels.
float GridLines(float2 coord, float2 deriv, float widthPx)
{
    // Distance to the nearest line in pixels
    float2 dist = abs(frac(coord + 0.5f) - 0.5f) / deriv;
    float2 lines = saturate(widthPx * 0.5f + 0.5f - dist);
    return max(lines.x, lines.y);
}

// Coverage of a single line at coord = 0 (world axis). coord: position in world units, deriv: world units per pixel.
float AxisLine(float coord, float deriv, float widthPx)
{
    return saturate(widthPx * 0.5f + 0.5f - abs(coord) / deriv);
}

float4 GetColor(float3 pos)
{
    float2 p = pos.xz;

    // World units per pixel along each axis (anisotropic at grazing angles, the larger one picks the level)
    float2 deriv = max(float2(length(float2(ddx(p.x), ddy(p.x))), length(float2(ddx(p.y), ddy(p.y)))), MIN_DERIV);
    float worldPerPixel = max(deriv.x, deriv.y);

    // Level of detail: 0 when 1 cm cells are MIN_CELL_PIXELS apart, +1 for each power of ten
    float lod = max(log10(worldPerPixel * MIN_CELL_PIXELS / MIN_CELL_SIZE), 0.0f);
    float lodFade = frac(lod);
    float cell0 = MIN_CELL_SIZE * pow(10.0f, floor(lod));
    float cell1 = cell0 * 10.0f;
    float cell2 = cell1 * 10.0f;

    // The finest level fades out as the next one takes over, the middle level fades from major to minor
    float g0 = GridLines(p / cell0, deriv / cell0, 1.0f) * MINOR_ALPHA * (1.0f - lodFade);
    float g1 = GridLines(p / cell1, deriv / cell1, 1.0f) * lerp(MAJOR_ALPHA, MINOR_ALPHA, lodFade);
    float g2 = GridLines(p / cell2, deriv / cell2, 1.0f) * MAJOR_ALPHA;
    float grid = max(g0, max(g1, g2));
    float4 color = GridColor * grid;

    // World axes: X axis along z = 0, Z axis along x = 0 (2px)
    float axisX = AxisLine(p.y, deriv.y, 2.0f);
    float axisZ = AxisLine(p.x, deriv.x, 2.0f);
    color = lerp(color, float4(1, 0, 0, 1), axisX);
    color = lerp(color, float4(0, 0, 1, 1), axisZ);

    // Fade with distance from the camera; the fade distance grows with the camera height so the grid stays visible from above
    float height = abs(ViewPos.y - pos.y);
    float fadeDistance = max(GridSize, height * 20.0f);
    float dist = distance(float2(ViewPos.x, ViewPos.z), p);
    color *= 1.0f - smoothstep(fadeDistance * 0.5f, fadeDistance, dist);
    color *= 1.0f - saturate(length(pos) - 600000); // Fade out when far from origin (60km)
    return color;
}

// Pixel shader function for grid rendering
META_PS(true, FEATURE_LEVEL_ES2)
float4 PS_Grid(PixelInput input) : SV_Target
{ 
    float4 color = GetColor(input.WorldPosition);
    return color;
}
