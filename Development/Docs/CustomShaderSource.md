# Flax Engine Custom Material Shader Source (HLSL hooks)

This document describes the current implementation status for using a plain `.hlsl`
file as a custom material shader source.

## Goal

Allow users to override selected parts of a material shader with handwritten HLSL code while:

- keeping the existing `Material` asset workflow
- keeping the existing shader cache and cooking flow
- keeping engine-owned shader metadata (`META_*` macros) owned by the engine
- allowing the material graph to continue driving all non-overridden behavior

## Usage Workflow

1. Create the shader source file in `<Project>/Source/Shaders/`:
   - **New > HLSL Material Template > Surface / Deformable / Terrain / Particle / GUI / Decal / PostProcess / VolumeParticle** — a file listing every material shader hook of that material domain (as comments, with the expected signature, the input and output data that every method exchanges with the engine, and the fields of the structures that its values use). **All Material Domains** writes the hooks of every domain in one file
   - **New > Shader Header (.hlsl)** — an empty file

   Or use an existing file. A template of a single material domain is written by `Material.CreateShaderSourceTemplate(path, domain)` and a template of every domain by `Material.CreateShaderHooksTemplate(path)`.

   The shortcut for an existing material asset is to right-click it in the Content tree and click **Create HLSL Material Template** - it writes the template of the material domain into a `MaterialHooks_<material>` file (the same new item flow, with the renaming) and assigns it as the custom shader source code file of the material.
2. Right-click the `.hlsl` file in the Content tree and click **Create Material** (shown only for the files marked as a material shader hooks template, see below). The new material asset is created in `<Content>/Materials` (or in `<Content>` when there is no such folder), it is assigned with that shader source file, and the Content window starts renaming it (same flow as creating a folder).

   An existing material asset uses the same file through the **Custom Shader Source** group of the Material window Properties panel (the field displays a file picker and accepts content dragging) or the `Material.CustomShaderSource` scripting property. An empty value uses the material graph implementation only. Save the material asset to regenerate and recompile its shader source code.

3. Assign the material to a renderer or draw object as usual.
4. Implement only the hook methods you want to override in the `.hlsl` file.
5. The material follows the file: saving the `.hlsl` file on disk reloads the material asset, regenerates the material shader source code and recompiles the shader. Save the material (Ctrl+S) to store the generated shader data inside the asset file.
6. Cook / build the game as usual.

Recommended file location is `<Project>/Source/Shaders/`. The relative path is stored in the material asset metadata (key `CustomShaderSource`), and the shader generator emits an include that the shader compiler resolves through the project's `Source/Shaders` include redirection (`./<Project Name>/<relative path>`).

## Material Shader Hooks Template Marker

A shader source file is marked as a material shader hooks template with the following comment line:

```hlsl
// @material-shader-hooks
```

The marker:

- is the first line of every file written by **New > HLSL Material Template**
- is checked by `Material.IsShaderSourceTemplate(path)` (`MaterialShaderHooks::IsShaderSourceTemplate`), which looks for the `@material-shader-hooks` text in the file
- only controls the visibility of the **Create Material** action in the Content tree context menu, so the Content tree does not offer it for the engine and the project shader files that are not meant to be material sources

It is not required to mark a file in order to use it - `Material.CustomShaderSource` accepts any `.hlsl` file. Add the marker line manually to a hand-written file to make it discoverable from the Content tree.

### The Generated Hooks Template

`Material.CreateShaderHooksTemplate(path)` (**New > HLSL Material Template > All Material Domains**) and
`Material.CreateShaderSourceTemplate(path, domain)` (**New > HLSL Material Template > <domain>**, and **Create HLSL Material
Template** on a material asset) write:

1. the marker line, the header comment of the file and the material domain of the file (`// Material domain: Surface`)
2. the `GLOBALS` section - the global values that the code of a hook can use (the material parameters of the material, the
   per-view and the per-draw constant buffers, the samplers of the shadow maps, the values and the resources of the material
   shader template of the material domain of the file and of its features), each with its type and its meaning
3. the `MATERIAL RESOURCES` section - the comment directives that a file uses to declare a material resource
   (`@material-texture`, `@material-asset-texture`, `@material-float4` and `@material-color`), each with the macro that the
   engine defines for it. Every directive is written as a commented example line (`//   // @material-texture <name>`), so
   that a developer uncomments it and replaces the placeholder of the name instead of typing the directive (see the custom
   shader resources section)
4. the comment of every hook method, with:
   - its purpose and its expected signature
   - the material domains that use it
   - `Inputs:` - one line per parameter as `<type> <name> - <description>`, followed by the breakdown of the structure of
     that parameter: one line per field as `<type> <name> - <description>` - only the fields that the material domains of
     the file have, a field of some of them marked as `[Surface, Terrain]` - and the fields of the structures of its
     members under them (the `Object` member of `MaterialInput` lists the `ObjectData` fields)
   - `Outputs:` - one line per output value (the returned value, or an `out` parameter with its semantic), with the same
     breakdown of the fields of the structure that it returns, so that an implementation reads every property that it has
     to fill - `GetMaterialPS` lists all the properties of the returned `Material` (`Color`, `Emissive`, `Roughness`,
     `Metalness`, `Specular`, `AO`, `Opacity`, `Mask`, `TangentNormal`, `WorldNormal`, `SubsurfaceColor`, `Refraction`,
     `PositionOffset`, `TessellationMultiplier`, `WorldDisplacement`) and all the fields of its `MaterialInput` parameter,
     `PS_GBuffer` lists its GBuffer targets, `PS_Decal` the targets of its decal blend mode, `VS_Depth` the clip-space
     position and the shadowing rule, ...
   - `Default implementation (...)` - the commented code that the engine uses when the file does not implement the method
     (the `#if !defined(MATERIAL_HOOK_...)` block of the material shader template of the domain, without the `META_` lines;
     for `GetMaterialVS`, `GetMaterialDS` and `GetMaterialPS` it is a sample, because the material shader templates inject
     the generated material parameter reads at that place and those methods have no static default implementation)
     The commented lines are the code of a method: the first one is the header of the material shader template of the
     material domain, with the system value semantics of its targets and with the `#if` blocks of the parameters that the
     material settings add, so that a copy of the block is a method that the engine accepts (`Expected signature` is the only
     line that summarises a signature, where the parameters that an implementation has to write itself differ between materials)

The fields of a structure are listed under every method that uses it, so a method is self-contained (the fields of
`PixelInput` come with the `Geometry` member that carries them, the fields of `Material` come with the result of the three
material hooks). The structures with documented fields are `Material`, `MaterialInput`, `GeometryData`, `ObjectData`,
`PixelInput`, `VertexOutput`, `ModelInput`, `ModelInput_PosOnly`, `ModelInput_Skinned`, `Render2DVertex`, `SpriteInput`,
`RibbonInput` and `Quad_GS2PS`. A field that a `#if` guards exists only when the material enables the matching feature.

The layout of a structure is the layout of the material shader template of the domain that defines it, so the field table
of a structure records the material domains that have every field. A hooks template of a single material domain (the
domain items of the menu) therefore lists the exact fields of that domain - the `TexCoord` of the Particle and Deformable
templates instead of the `TexCoords` array of the Surface template, the flat `PixelInput` of the Particle and GUI domains
instead of the `Geometry` member - and skips the notes about the layout differences between the domains, which a
multi-domain template writes. A field that only some of the domains of the file has is marked with their names.

The size of a generated file is about (the `GLOBALS` section, the documentation of the hooks and the commented default
implementations of the hooks):

| Material domain | Lines | GLOBALS | Hooks docs | Implementations |
| --- | --- | --- | --- | --- |
| Surface | 972 | 88 | 518 | 340 |
| Deformable | 585 | 88 | 299 | 172 |
| Terrain | 646 | 109 | 339 | 172 |
| Particle | 914 | 90 | 381 | 417 |
| GUI | 330 | 68 | 164 | 72 |
| Decal | 264 | 61 | 90 | 87 |
| PostProcess | 184 | 66 | 66 | 26 |
| VolumeParticle | 364 | 65 | 194 | 79 |
| all domains | 2351 | 219 | 1310 | 795 |

The layout of the file is written so that it reads in a code editor without horizontal scrolling:

- the text of the documentation is kept as unwrapped prose in the tables of the generator, which wraps it at the
  `DocColumn` (100 columns, counting the comment prefix of the line) at the last space before the column - do not wrap the
  text of the data tables yourself (the notes of a structure and the docs of a hook value use `\n` only where a new value
  or a new note starts: one `Inputs:` or `Outputs:` line per value, one note per line)
- a line that the wrapping adds continues under the text that it documents (see `GetDocContinuation`), deeper than its
  value and shallower than the fields listed under it, so that it does not read as another value of the list
- every section of the file (the `GLOBALS` section and every hook) opens and closes with a `DocSectionSeparator` line, the
  sub-sections of the `GLOBALS` section use a `// --- <name>` header, and the parts of the documentation of a hook are
  labelled (`Inputs:`, `Outputs:` and `Default implementation (...)`)
- a value is documented as `<type> <name> - <description>` - the type first, as the user writes it in the code (the
  breakdown of the structure of a value looks up its type in the structures table, see `FindStructInfo`) - and the types
  of the fields of a structure are padded to the longest one of the structure, so that the names of the fields start at
  the same column and can be scanned vertically (the same for the `GLOBALS` rows, padded to the longest declaration)
- the code of a default implementation is written verbatim (only prefixed with `//`) and never wrapped, so that the user
  can copy it into the file as it is - a few of its lines are longer than the column (the test of the templates checks
  that the lines of the documentation are not)

The data behind it lives in `Source/Engine/Graphics/Materials/MaterialShaderHooks.cpp`: the hooks table
(`MaterialShaderHookInfo`) keeps the `InputDocs` and `OutputDocs` lines of every hook; the structures table
(`HookStructInfo`, with a `HookStructFieldInfo` table per structure) keeps the fields, each with the `Domains` bitmask of
the material domains that have it (the named sets of the file - `DomainsSurfaceGeometry`, `DomainsFlatStages`,
`DomainsParticles`, `DomainsMesh`, `DomainsVertexInterpolators`, ...) and the per-domain constants `DomainsSurface`,
`DomainsTerrain`, ...; the notes of a structure are split into `Notes` (written always) and `DomainNotes` (the layout
differences between the domains, written only for a multi-domain template). `AppendHookValueDocs` writes the values of a
hook and `AppendStructFields` the fields of a structure, filtered by the domains mask of the file. Update them together
with the material shader templates (`Content/Editor/MaterialTemplates`, the source of the layouts) and
`Source/Shaders/MaterialCommon.hlsl` when a hook, one of its parameters, a material property or a structure field changes.

The default implementation of every hook is a `Body_<Hook>` string of
`Source/Engine/Graphics/Materials/MaterialShaderHooksTemplates.h` (one `TEXT()` literal per line, in the namespace
`MaterialShaderHooksTemplates`), and the `Bodies` table of `MaterialShaderHooks.cpp` maps the name of a hook and the
material domains of its template to its body (the terrain vertex shader reads `TerrainVertexInput` and samples the
heightmap, the surface one reads `ModelInput`, so the two domains do not share a default implementation).
Every body is the `#if !defined(MATERIAL_HOOK_...)` block of the material shader template of the domain (without the
`META_` lines of the shader permutation), so keep them in sync with those templates - a change of the default implementation
of a hook, of a material shader template or of `MaterialCommon.hlsl` has to be applied there, because the hooks template
shows that code to the users as the reference implementation of the method. Two exceptions: `PS_Forward` shows only the part
of its default implementation that the hooks file can use (its lighting code is written by the engine after the file), and
the bodies of `GetMaterialVS`, `GetMaterialDS` and `GetMaterialPS` are samples written for the template (the material shader
templates inject the generated material parameter reads at that place).


The template writes the code of a method, and not the summary of a hook signature, also as the header of that default
implementation (the first of its commented lines): the `Headers` table of `MaterialShaderHooks.cpp` maps the name of a hook to
one `HookHeaderInfo` row per material domain of the hook (`HookDomains`), with the declaration of the material shader template
that provides the default implementation of the hook for that domain. A row is needed when the declaration does not follow from
the `Signature` of the hook, because it carries the system value semantics of the targets of an entry point (`PS_GBuffer`,
`PS_Decal`) or because it depends on the material domain (`VS`, whose input structure is `TerrainVertexInput` for a terrain
material). A row is kept in sync with its template the way a `Body_<Hook>` string is: the same code, with the parameters that
the material settings add behind an `#if` block, and without the `META_` lines of the shader permutation.


The global values that a hook can use are the `ShaderGlobals` table of the same header - a `HookGlobalsInfo` row per value:
its section, its declaration, its description and the `DomainBit*` bitmask of the material domains that have it (the bits
are the `MaterialDomain` enum values, which `AppendGlobals` checks against the enum with a `static_assert`). `AppendGlobals`
writes only the sections and the values of the material domains of the file, so the template of a domain names the
transforms, the time, the buffers and the textures of its own material shader template. The table covers the material
parameters of the material (the generated cbuffer `Data` at register b0), the cbuffer `ViewData` (b1) and `DrawData` (b2) of
`Source/Shaders/MaterialCommon.hlsl`, the samplers of the shadow maps of `Source/Shaders/Common.hlsl`, the values and the
resources of the material shader template of every domain, and the values of the lightmap and forward shading features (the
resources of the deferred shading pass, of the global illumination probes and of the SDF reflections belong to the lighting
code that the engine writes after the hooks file, so they are only named). Keep it in sync with the material shader
templates, `Source/Shaders/Common.hlsl` and `Source/Shaders/MaterialCommon.hlsl`.

## Implementation Model

The feature is implemented as hook overrides, not full source replacement.

The material shader generator does the following when a custom shader source is assigned:

1. Scans the `.hlsl` file for implemented hook methods.
2. Compares found methods against the engine hook table (name, then parameter types).
3. Emits `#define MATERIAL_HOOK_<HOOK>` for each accepted override.
4. Emits an include of the custom file in the generated shader utilities section.

Material templates wrap each overridable function — together with its `META_*` metadata block — in:

```hlsl
#if !defined(MATERIAL_HOOK_PS_GBUFFER)
META_PS(true, FEATURE_LEVEL_ES2)
...
void PS_GBuffer(...)
{
    ...
}
#endif
```

Consequences:

- If a hook is **not** overridden, the default material-graph implementation is compiled (unchanged behavior).
- If a hook **is** overridden, the default implementation is excluded from the compiled HLSL and the user's function is used instead.
- Shader metadata stays in the engine templates. The Flax shader parser reads the metadata from the template, so an overridden entry point must keep the exact same name and input parameter type as the generated implementation.

### Editor Integration

- `Source/Editor/Windows/ContentWindow.CustomShaderSource.cs` — the **Create Material** action of the Content tree context menu (only for the marked `.hlsl` files of the project, see `Material.IsShaderSourceTemplate`; a shader asset is a compiled, binary file). It creates the material asset with the standard new asset flow (including the initial renaming) and assigns `Material.CustomShaderSource`.
- `Source/Editor/Modules/CustomShaderSourceModule.cs` — reloads the material assets when their shader source file changes on disk, refreshes the cached preview image (icon) of the reloaded materials, and refreshes the properties panel of an open Material window.
- `Source/Editor/Windows/Assets/MaterialWindow.cs` — the **Custom Shader Source** property in the Properties panel of the Material window assigns the shader source code file used by the edited material (clear the value to remove it), the **HLSL Methods** group shows the material shader methods that the shader source code file implements (see `Material.GetImplementedShaderHooks`) and the **HLSL Parameters** group shows the material resources that it declares (see `Material.GetShaderResources`), with an **Override** button for every resource that the material graph does not have yet. The **HLSL Methods** group has a **Hooks Report** button that logs every material shader hook of the domain of the material and marks the ones that its shader source code file implements, including the ones that it implements in a way that the engine cannot use (see `Material.GetShaderHooksInfo`). Both groups are drawn only while the material uses a shader source code file, and the window rebuilds them when the property changes. Assigning or clearing the shader source code file marks the asset of the window as edited, so the change is not lost when the window closes.
- `Source/Editor/Surface/Archetypes/Material.cs` — marks as inactive the outputs of the **Material** node that an implemented material shader method provides (see the material graph outputs section).
- `Source/Editor/Content/Proxy/ShaderSourceProxy.cs` — `MaterialShaderTemplateProxy` (every material domain) and the eight `MaterialShaderHooksTemplate<Domain>Proxy` classes (one per material domain, the `MaterialShaderHooksTemplateProxy` base calls `Material.CreateShaderSourceTemplate(path, domain)`) add the **New > HLSL Material Template** submenu of the Content tree context menu, available in the project `Source/Shaders` folder. The proxies are registered in `Source/Editor/Modules/ContentDatabaseModule.cs`.
- `Source/Editor/Windows/ContentWindow.CustomShaderSource.cs` — **Create Material** for a hooks template file (creates the material and assigns the file), and **Create HLSL Material Template** for a material asset (writes the template of the material domain and assigns it to the material). Both actions run the standard new asset flow in the `Source/Shaders` folder of the project, which they create when the project has none (a shader source code file can be used only from that folder).
- `Source/Engine/Graphics/Materials/MaterialShaderHooks.*` — the hook table (with the input and output docs of every hook), the table of the documented structures (the fields of the structures that the hooks exchange with the engine), the table of the default implementations of the hooks (`Bodies`), the table of the method headers of the hooks whose declaration depends on the material settings or on the material domain (`Headers`), the writing of the `GLOBALS` section (`AppendGlobals`), the hook and resource scanners, and the hooks info / template generation.
- `Source/Engine/Graphics/Materials/MaterialShaderHooksTemplates.h` — the commented default implementation of every hook (the fallback code of the material shader templates of the domains, one `TEXT()` literal per line), written by the hooks template under every method, and the `ShaderGlobals` table of the global values that the code of a hook can use, written as the `GLOBALS` section at the top of a template.

## Shader Hooks

| Hook method | Purpose | Notes |
|-------------|---------|-------|
| `GetMaterialVS` | Vertex-stage material data | vertex animation / material output before tessellation |
| `GetMaterialDS` | Hull/domain-stage material data | used when tessellation is enabled |
| `GetMaterialPS` | Pixel-stage material data | main material output for the surface, the engine post-processes the returned value |
| `VS` | Surface vertex shader entry point | must accept `ModelInput input` |
| `VS_Depth` | Depth pass vertex shader entry point | Surface domain, must accept `ModelInput_PosOnly input` |
| `VS_Skinned` | Skinned surface vertex shader entry point | Surface domain, must accept `ModelInput_Skinned input`, written inside of `#if USE_SKINNING` (see **Signature Matching**) |
| `PS_Depth` | Depth pass pixel shader entry point | surface, deformable, terrain, particle domains |
| `PS_GBuffer` | Deferred GBuffer pixel shader entry point | Surface, Terrain and Deformable domains |
| `PS_Forward` | Forward pixel shader entry point | Surface, Particle and Deformable domains, forward shading feature |
| `PS_Distortion` | Distortion pixel shader entry point | Surface, Particle and Deformable domains, distortion feature |
| `PS_MotionVectors` | Motion vectors pixel shader entry point | Surface domain, motion vectors feature |
| `VS_GUI`, `PS_GUI` | GUI material entry points | GUI domain |
| `VS_Sprite`, `VS_Model`, `VS_Ribbon` | Particle vertex shader entry points | Particle domain |
| `VS_Decal`, `PS_Decal` | Decal entry points | Decal domain |
| `VS` | Terrain vertex shader entry point | Terrain domain |
| `PS_PostFx` | Post processing entry point | PostProcess domain |
| `PS_VolumetricFog` | Volumetric fog material entry point | VolumeParticle domain |

The expected signature of every hook, its input parameters and its output values (the structures that it exchanges with
the engine and their fields) are written into the hooks template - see *The Generated Hooks Template*.

## Custom Shader Resources

A custom material shader source file declares the resources that the game binds to it. A declaration is a `//` comment line
of its own, before the methods, that writes the '@' character, the name of a directive and the name of the resource (a HLSL
identifier):

```hlsl
// @material-texture OceanField
// @material-float4 OceanParams 250, 100, 0.2, 1

#define field MATERIAL_TEXTURE_OceanField
#define params MATERIAL_FLOAT4_OceanParams
```

Only that shape declares a resource. The engine reads the directives from the comments of the file, so it accepts nothing
that is not a comment line of its own:

| A line of the file | The engine |
| --- | --- |
| `// @material-texture OceanField` | Declares `OceanField` (the indentation of the line does not matter) |
| `//   // @material-texture <name>` | Nothing - the line documents a directive, which is how a hooks template writes the examples of its documentation (uncomment one of them to use it) |
| `// @material-texture <name>` | Reports it - a placeholder is not the name of a resource |
| `// see the @material-texture directive` | Nothing, but it reports it - the line looks like a declaration that the engine cannot use, so it is not ignored silently |
| `@material-texture OceanField` | Reports it - outside of a comment, the HLSL compiler would only fail on the line |
| `/* @material-texture OceanField */` | Reports it - a block comment is documentation, not a declaration |
| `// @ material-texture OceanField` | Nothing - the '@' has to be adjacent to the name of the directive |

A macro is the parameter itself - the engine declares it as a member of the constant buffer of the material - so a resource
is either used through the macro or given a shorter name by a `#define` of it, as above. Do not declare a variable for a
resource:

```hlsl
// Wrong. The macro lands in the place of a semantic of a global variable, which the shader compiler ignores, so
// `params` becomes a separate uniform that nothing ever writes to and that reads as zero.
float4 params : MATERIAL_FLOAT4_OceanParams;
```

| Directive | The code uses | The engine creates |
| --- | --- | --- |
| `@material-texture <name>` | `MATERIAL_TEXTURE_<name>` | A public material parameter of the `GPUTexture` type - a texture that the game makes itself (an instance of the material has no asset picker for it, use `@material-asset-texture` for a texture of the content) |
| `@material-asset-texture <name>` | `MATERIAL_TEXTURE_<name>` | A public material parameter of the `Texture` type - a texture of the content (an instance of the material shows an asset picker) |
| `@material-float4 <name> <x>, <y>, <z>, <w>` | `MATERIAL_FLOAT4_<name>` | A public material parameter of the `Vector4` type with the given default value (an instance of the material shows 4 numbers) |
| `@material-color <name> <r>, <g>, <b>, <a>` | `MATERIAL_COLOR_<name>` or `MATERIAL_FLOAT4_<name>` | A public material parameter of the `Color` type with the given default value (an instance of the material shows a color picker) |

The game code sets the value of a resource by its name:

```csharp
material.SetParameterValue("OceanField", oceanField);
material.SetParameterValue("OceanParams", new Float4(128.0f, 50.0f, 0.35f, 3.0f));
```

- The resources are regular material parameters (`Material.Parameters` lists them and a **material instance** of the material shows them in its window), so the
  game code binds them the same way as the parameters created by the material graph. The *Parameters* panel of the Material window and the
  **Get Parameter** node list the parameters of the material graph only, so a resource of the shader source file is not shown there (it has no node
  in the graph - the shader generator creates it while generating the material shader source code).
- The type of a resource decides how an instance of the material shows its value - a color picker for `@material-color`, an asset picker
  for `@material-asset-texture`, and 4 numbers for `@material-float4`.
- A resource has no box in the material graph, so the material itself does not store its value - set the value on an instance of the
  material (an instance stores the values of its parameters in its own asset).
- The **HLSL Parameters** group of the Properties panel of the Material window lists the declared resources. A resource that the material graph
  does not have yet has an **Override** button that creates a parameter of the material graph with the name and the type of the resource (an
  undoable action, the same as **Add parameter...** of the *Parameters* group) so the material graph uses the value of the resource too. A
  resource that the material graph does not have is still readable by the shader source code file.
- The value coded by `@material-float4` and `@material-color` is the default value of the parameter of an overridden resource, so *Reset to
  default* in the context menu of its parameter reverts it to the value from the shader source code file (the row of the parameter in the
  *Parameters* group has a yellow strip while its value differs from that default). A texture resource with no value bound reads as zero.
- The name of a resource is the name of its material parameter, so a resource that takes the name of a parameter of the material graph
  reads the value of that parameter (the graph parameter wins - the directive only binds the shader code to it, its type and default
  value are ignored). It is how a resource shares one value with the material graph, and how a material stores its own value.
- The engine owns the sampler states. `Source/Shaders/Common.hlsl` gives the file the samplers of the engine (`SamplerLinearClamp`,
  `SamplerPointClamp`, `SamplerLinearWrap`, `SamplerPointWrap`, `ShadowSampler` and `ShadowSamplerLinear`), so do not declare a
  `SamplerState` of your own in the file.
- The material window recompiles the material when the file changes, so adding, renaming or removing a declaration updates the
  parameters of the material.

A game makes a texture of its own and gives it to a resource of a material, which is how it sends the data that it computes at run
time (as the samples of an ocean surface) to the shaders of a material:

```csharp
var texture = new GPUTexture();
var description = new GPUTextureDescription();
GPUTextureDescription.New2D(ref description, width, height, 1, PixelFormat.R16G16B16A16_Float, GPUTextureUsage.Resource);
texture.Init(ref description);

// Every update of the sea of the water writes the new samples of the texture
GPUDevice.Instance.MainContext.UpdateTexture(texture, 0, 0, data, rowPitch, slicePitch);
material.SetParameterValue("OceanField", texture);
```

The context of the device takes the update of the texture, so the material reads the new data from the next draw of the surface that
uses it. A texture that the game makes is not a value of the material asset, so it is the game that gives it every time that the
material is loaded.

## Shadow Rendering

The engine renders the shadows, the screen space ambient occlusion, the depth of field and the motion vectors from the depth
map. A surface material writes that map with its own depth pass shaders, which are not the deferred shading shaders.

The depth pass vertex shaders do not call `GetMaterialVS`. A material that moves its vertices in that hook must also implement
the `VS_Depth` entry point and apply the same vertex offset there:

```hlsl
float4 VS_Depth(ModelInput_PosOnly input) : SV_Position
{
    // Apply the same vertex offset as GetMaterialVS does
    float3 positionWS = input.Position + GetVertexPositionOffset();
    return mul(float4(positionWS, 1.0f), World);
}
```

Use `#if` blocks inside of a hook method body (to share an implementation between the hooks and the entry points). Do not wrap a hook method itself in a preprocessor conditional - see **Signature Matching** - except for a method that a material shader template declares only under a conditional (`VS_Skinned` behind `#if USE_SKINNING`), which the file wraps with that same conditional.

The depth pass pixel shaders write `ViewDepth` and `ViewNormal`. A material that uses the `Mask` property of the depth pass to
discard pixels (a cutout material) must set it in `GetMaterialPS` because `PS_Depth` reads it to clip the pixels it does not
render.

## Material Data Post-Processing

The engine owns the post-processing of the value returned by `GetMaterialPS`. A generated `FinalizeMaterialPS` function applies it right after the material pixel shader function returns, for the graph-generated implementation and for a custom hook implementation alike:

- reads the normal of the surface: a `WorldNormal` that the hook sets is the normal of the surface (out of it the engine makes the
  tangent normal), otherwise it normalizes `TangentNormal` and makes the world normal out of it, and a tangent normal of zero reads
  as the flat normal of the surface (which keeps a normal that nothing wrote out of the shading)
- flips the normal of the surface by `input.TwoSidedSign` (two-sided rendering)
- clamps `Metalness`, `Roughness` (at least `0.04`), `AO` and `Opacity`

Which means that a custom `GetMaterialPS` implementation has to:

- return the raw material properties - set `TangentNormal` for a normal in the tangent space of the surface, or `WorldNormal` for a
  normal in the world (which is what a surface made of measured slopes, as the water of an ocean, has to hand over), and do not
  clamp or normalize the values on its own
- initialize the struct with `Material material = (Material)0;` (the `Material` struct has no constructor, so an uninitialized local leaves every field undefined, which breaks the shading and the shadowing of the material)
- set `Mask` (for example `material.Mask = 1;`) when the material uses the opacity mask or is not opaque - the depth pass clips the pixels with `Mask` below the mask threshold, so a missing value makes the material not cast shadows
- skip nothing for `GetMaterialVS` and `GetMaterialDS`, those hooks have no engine post-processing

## Material Usage Features

A material only outputs the data of the features that its usage flags enable (the `MaterialUsageFlags` of the material info), and those flags are normally detected from the connections of the material graph. A custom shader source file writes the material data outside of the graph, so the generator enables the matching features on its own when the corresponding hook is implemented:

| Implemented hook | Enabled usage flags |
|------------------|---------------------|
| `GetMaterialPS` | `UseEmissive`, `UseNormal` |
| `GetMaterialVS` | `UsePositionOffset` |
| `GetMaterialDS` | `UseDisplacement` |

Without it the data written by a custom hook would be silently dropped (for example `material.Emissive` of a material that does not use the emissive box of the graph is not rendered because the shader is compiled without `USE_EMISSIVE`).

## Material Graph Outputs Of An Implemented Method

An implemented hook replaces the whole generated function of its shader stage, so the material graph values that the function returns are not used by the material anymore. The Material window marks those outputs of the **Material** node as inactive (drawn like a disabled box) when the shader source code file implements the matching method:

| Implemented hook | Inactive material graph outputs |
|------------------|---------------------------------|
| `GetMaterialPS` | Color, Mask, Emissive, Metalness, Specular, Roughness, Ambient Occlusion, Normal, Opacity, Refraction, Subsurface Color |
| `GetMaterialVS` | Position Offset, Tessellation Multiplier |
| `GetMaterialDS` | World Displacement |

- An implemented entry point hook (`PS_GBuffer`, `VS`, `PS_Decal`, ...) replaces a whole shader entry point instead of a single material property so it does not mark any output. The **HLSL Methods** group still lists it.
- The custom file is included into the utilities section of the generated shader source code, before the shading models and the lighting code, so an implemented entry point hook (`PS_GBuffer`, `PS_Forward`, `PS_Depth`, ...) can use the material structures, the transforms and the utilities of the material shader templates, but not the helper functions of `Features/*.hlsl` or `Lighting.hlsl`.
- The generator declares the material functions of the material (`GetMaterialVS`, `GetMaterialDS`, `GetMaterialPS`, for the material domains that have them), and writes the `FinalizeMaterialPS` helper that it emits for a file that implements `GetMaterialPS`, before the `#include` of the file, because a hook method of the file can call them (see the default implementation of the entry points of the hooks template). The material shader template writes the implementation of those functions after its utilities, so without the prototypes a call of them has no visible declaration (the shader compiler reports `no matching overloaded function found`).
- The material shader template declares the helper functions and the structures that the default implementation of a hook uses before its utilities (the `@8` slot, where the generator writes the `#include` of the custom file), so that a hook that copies a default implementation compiles: `CalcTangentToLocal`, `CalcTangentToWorld`, `GetBoneMatrix`, `SkinPosition`, `SkinTangents` and `ClipLODTransition` of `Surface.shader`, `CalcLOD`, `CalcTangentToWorld` and `TerrainVertexInput` of `Terrain.shader`, `CalcTangentToLocal`, `CalcTangentToWorld` and `GetParticlePosition` of `Particle.shader`, and `VS2PS` with the `DECAL_BLEND_MODE_*` values of `Decal.shader`. When a template moves one of them, it keeps the preprocessor guard of the moved code with it, and it leaves a guard of its own around the code that stays behind (the vertex shader of a skinned mesh). A template that declares such a helper after its utilities makes the shader compiler report `no matching overloaded function found` for the helper, or `')' : Expected` for a structure used by the method header, for every file that copies that default implementation.
- The file does not need `#pragma once` or an include guard - it is included once per generated shader, and the shader compiler warns about `#pragma once` inside an included file (the template generator does not emit it).
- An inactive output stays connectable and a value connected to it stays in the asset - the material graph is not modified. It is used again when the method stops being implemented (for example after removing the method from the shader source code file).
- The tooltip of an inactive output, the tooltip of the **Material** node and the **HLSL Methods** group say which methods the shader source code file implements.
- The Material window reads the methods from the shader source code file (not from the compiled material), so editing the file updates the node right away (see `CustomShaderSourceModule`).

## Signature Matching

The scanner looks for functions with a hook name and a body. When the hook has a fixed signature, parameter types are compared:

- matching name and parameters, at file scope → the hook is marked as implemented and its define is emitted
- matching name but different parameters → a warning with the expected and the found signature is logged and the hook is reported as `[!]` by `Material.GetShaderHooksInfo`. The custom file is included as-is, so it still owns that method name (its define is emitted as well to avoid two definitions of the same shader entry point) and the shader compilation reports the mismatch. Fix the signature to match.
- matching name inside of a preprocessor conditional (`#if`, `#ifdef`, `#ifndef`) → reported as `[!]` with the conditional named in the found signature. A hook is implemented for the whole material shader source code (the engine emits its define once, for every shader permutation of the material), so a method that a conditional can compile out is not a valid implementation - the default implementation of the hook would be removed while the custom one can be missing. Write the hook method at file scope and use the conditionals inside of its body only.
- matching name inside of the conditional that the method itself has to be in (`#if USE_SKINNING` for `VS_Skinned`) → the hook is marked as implemented and the engine emits its define inside of that conditional too. A material shader template declares some methods only for the permutations of a material that use a feature: the skinned vertex shader reads `ModelInput_Skinned` and the bone matrices that only `#if USE_SKINNING` declares, so the file has to wrap that method with the same conditional (outside of it the method does not compile for a material that does not use skinning, and inside another conditional it could be compiled out on its own). The hooks template writes the conditional around the default implementation of such a method and names it above the method, and the engine reports `[!]` for a method of the file that is outside of it.
- overridden hook not supported by the material domain → warning (the method is not called by this material)

Several vertex entry points share a hook name (`VS`) and are distinguished by the input struct type (`ModelInput`, `ModelInput_PosOnly`, `ModelInput_Skinned`).

The entry points whose parameters list depends on the material domain (`VS`, `PS_GBuffer`, `PS_Forward`, `VS_Sprite`, `VS_Model`, `VS_Ribbon`, `VS_Decal`, `PS_Decal`, `PS_VolumetricFog`) are matched by their name only - the scanner cannot know the input struct of the material that uses the file. An entry point written for the structures of another domain is accepted by the scan and reported by the shader compiler (the generated shader source code template prints the expected signature and the method header of every hook).

Use `Material.GetShaderHooksInfo(path, domain)` to print the implemented hooks and found signatures of a shader source file.

## Editor-Only Behavior

The custom shader source file is an editor-time dependency:

- path is stored in material asset metadata (editor-only field)
- assigning or clearing the custom shader source invalidates the generated material shader source code and the cached shader data (`Material::InvalidateGeneratedSource`), so the change is picked up on the next asset load without touching the `.hlsl` file
- after generating the material shader source code the timestamp of the `.hlsl` file is stored in the material asset metadata (`CustomShaderSourceTime`) and the material is regenerated when that timestamp is different than the file timestamp, so the check does not depend on the material asset file timestamp
- the editor watches the material shader source code files that the loaded materials use (`CustomShaderSourceModule`): a file system watcher on the `Source/Shaders` folder of every project (the game project and the plugins) plus the folder of a file that is used as a source outside of those folders, and a periodic check of the files in use as a safety net (out-of-tree files, missed events, remote file systems). When a file gets modified on disk, the material asset that uses it is reloaded, so the material follows the file while editing it (the updates are paused while the game is running)
- a material that a Material window shows is not reloaded, because the window edits a copy of the asset and an asset reload would drop the not saved edits - the window refreshes its properties panel instead. The **HLSL Methods** and **HLSL Parameters** groups of the panel show the shader data stored in the material asset, so a method or a resource that an external edit adds to the file shows up in them after the window saves the asset (the save regenerates the shader source code of the material) or after the window is reopened
- assigning the shader source code file releases the generated shader data of the material asset (`Material::InvalidateGeneratedSource`), so the asset has to be loaded again to regenerate it. The Material window does that as a part of its save. Code that sets `Material.CustomShaderSource` should call `Material.Reload()` before saving the asset, otherwise the saved file has no generated source and no shader cache chunks (they come back at the next load of the asset)
- the cached preview image (icon) of a reloaded material is dropped and re-rendered after the asset reload finishes, so the Content tree and the asset windows show the new look (`ContentItem.RefreshThumbnail`)
- when the material shader cannot be compiled because of the custom shader source code file then the material asset load fails and the editor logs `Fix the errors in the custom shader source code file ...`; the material keeps being tracked (also when its load fails) so saving the file again recompiles it without restarting the editor
- cooked and packaged games use the compiled shader from the shader cache, same as normal materials
- when the custom shader source code file of a material is missing, the material asset load logs `Cannot use the missing custom material shader source code file ...` and treats the material as outdated, so its shader source code gets generated again and reports that file as missing (the same error message as a shader compile of that file), instead of keeping the shader data generated earlier
- saving a material keeps the other values stored in its metadata file and replaces only `CustomShaderSource` and `CustomShaderSourceTime`, so a metadata file written by a different engine version is not dropped
- a layered material whose shader source code file implements `GetMaterialPS` logs a warning, because the whole material shader source code of the material comes from that method so the material graph of its layers is not used for the pixel shader (see the shadows rendering section for the same rule for the other shader stages)

## Validation

Verified with the Linux x64 editor (Vulkan / glslang, RTX 4090) and a Surface-domain material:

- assigning a file with a valid `GetMaterialPS` override emits `#define MATERIAL_HOOK_GET_MATERIAL_PS` and `#include "./<Project Name>/<file>.hlsl"` in the generated source, the default implementation guard excludes the generated function, and the shader compiles
- the material renders with the custom implementation (visually compared against the graph-driven look)
- an intentionally mismatching hook signature is reported with the expected and the found signature, the default implementation is not duplicated, and the shader still compiles
- clearing the custom shader source regenerates the source without the hook define and include, and the material renders with the graph-driven implementation again
- modifying the assigned `.hlsl` file while the editor runs logs `Custom material shader source code file has been modified`, reloads the material asset, regenerates the source and recompiles the shader (`Shader compilation '<material>' succeed`)
- saving and reloading the project keeps the metadata (`CustomShaderSource`) and the state after reload matches the assigned file
- **New > HLSL Material Template** lists the eight material domains and **All Material Domains** (the domain items call `Material.CreateShaderSourceTemplate(path, domain)`), and a material asset offers **Create HLSL Material Template** (the template of the material domain, assigned to the material). The menu, the proxies and that action are verified by compiling the editor assembly; clicking them in the running editor is the remaining check
- a written template lists the hooks of its domain, each with the expected signature, the breakdown of its input and output data (the `Inputs:` and `Outputs:` lines of the method), the commented method header of its default implementation, and the fields of every structure that its values use, and the header of the file names its material domain
- a written template contains, under every method, the commented default implementation of that method (the fallback code of the material shader template of the domain), so a method can be uncommented and edited. The bodies were extracted from the `#if !defined(MATERIAL_HOOK_...)` blocks of the material shader templates (a mechanical extraction, so they match the templates by construction); they are compiled as string literals by building the engine, and reading them in the file written by the editor is the remaining check
- the generated text is verified by building the engine and replaying the generation over the hooks and structures tables (see *The Generated Hooks Template*); reading the file written by the editor in a code editor is the remaining check
- a written template starts with the `GLOBALS` section, which lists the global values that the code of a hook can use (the material parameters of the material, the per-view and per-draw constant buffers, the samplers of the shadow maps, the values and the resources of the material shader template of the domain and of its features), each with its type and its meaning, filtered by the material domains of the file
- `Source/Engine/Tests/TestMaterialShaderHooksTemplates.cpp` (the Catch2 tests `Material shader hooks templates`, `Material shader hooks scan`, `Material shader hooks match the material shader templates` and `Material shader hooks uncommented implementations compile for every material domain`) writes the template of every material domain and the template of all of them and checks the `GLOBALS` section, a global value that only the template of that domain declares, the documentation lines of the methods, the material resources directives and their commented implementations. It scans the written files and the material shader hooks file of the game project with the scanner of the engine, checks that a valid implementation and a valid resource declaration are found, that a mismatching signature, a declaration, a hook inside of a preprocessor condition and a duplicated implementation are rejected, that a method that the engine matches by its name does not collide with an engine method, and that every `MATERIAL_HOOK_...` define of the material shader templates has an entry of the hooks table that provides it and declares the structures that its signature uses. The last test uncomments the default implementation of every hook of the template of a material domain, writes it as the shader source code file of a material asset of that domain and loads the asset, so that the shader compiler of the engine compiles every default implementation of every material domain (a template that writes a method that the shader compiler rejects, or that it cannot see yet, fails there); it also checks that the shader source code that the material compiles really includes that file, so that the test does not pass for a material that ignores it. It keeps its files on the disk when the shader compiler rejects one of them (they run with the native tests executable, `FlaxTests`)
- the usage flags of a material with an implemented `GetMaterialPS` hook include `UseEmissive`, so the emissive written by the custom code is rendered
- a material whose custom `.hlsl` file fails to compile is reloaded and recompiled after fixing the file and saving it (verified with the editor running)
- the material shader source code is not regenerated when the timestamp of the custom shader source code file matches the timestamp stored in the material asset metadata
- the icon of a material is refreshed after its shader recompiles (a failed compilation drops the pending thumbnail request and releases its reference to the content item, so the next refresh does not hit `ContentItem.AddReference` assertion)

## Current Limitations

- This is hook-based overriding, not free-form replacement of the whole material shader source.
- Overridden entry points are still compiled by the engine with the engine's permutations and shader metadata; custom code must compile for every permutation of that entry point.
- Custom resources must not collide with generated material resources. Prefer `t`/`s`/`b`/`u` slots `8` and above (material parameters start at slot `1`), or use unique resource names.
- Unique identifiers are recommended for custom sampler/comparison states; duplicate state names can break PSO matching.
- The `.hlsl` file is not cooked with the game; keep it under version control for editor rebuilds.
- The **Create Material** action is only shown for the marked `.hlsl` files inside the project folder (see the `@material-shader-hooks` marker; engine shader files and shader assets are not material hook sources).
- The live update watches the material shader source code files of the projects (the `Source/Shaders` folder of the game project and of every plugin, plus the folder of every source file that is outside of them) and updates the materials that use them when a file changes. Materials that are not loaded are updated when they get loaded.
- The material that is open in the editor window is not reloaded when its file changes (an asset reload would drop the not saved edits of the window), the window is refreshed instead. The **Resources** and **Methods** lists of the **Custom Shader Source** panel show the shader data stored in the material asset, so a resource or a method that an external edit adds to the file shows up in the panel after the window saves the asset, or after the window is reopened.

## Example

```hlsl
// Custom material hooks for the Surface domain.
#include "./Common.hlsl"

Material GetMaterialPS(MaterialInput input)
{
    // The engine normalizes the normal and clamps the values after this function returns
    Material material = (Material)0;
    material.Emissive = float3(1, 0, 0);
    material.Roughness = 0.3;
    material.Specular = 0.1;
    material.TangentNormal = float3(0, 0, 1);
    material.Opacity = 1;
    material.AO = 1;
    material.Mask = 1; // needed when the material uses the opacity mask or is not opaque (the depth pass clips the pixels with a lower value)
    return material;
}
```

## Follow-Up Ideas

- Show hook status inline in the Material window instead of a separate source window.
- Bind a `Texture` resource also to a texture asset, not only to a `GPUTexture` created by the game code.
- Better diagnostics for include path failures.
