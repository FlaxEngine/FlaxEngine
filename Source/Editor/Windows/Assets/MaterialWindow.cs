// Copyright (c) Wojciech Figat. All rights reserved.

using System;
using System.Collections.Generic;
using System.IO;
using System.ComponentModel;
using FlaxEditor.Content;
using FlaxEditor.CustomEditors;
using FlaxEditor.CustomEditors.GUI;
using FlaxEditor.CustomEditors.Editors;
using FlaxEditor.Scripting;
using FlaxEditor.Surface;
using FlaxEditor.Viewport.Previews;
using FlaxEngine;
using FlaxEngine.Windows.Search;

// ReSharper disable UnusedMember.Local
// ReSharper disable UnusedMember.Global
// ReSharper disable MemberCanBePrivate.Local

namespace FlaxEditor.Windows.Assets
{
    /// <summary>
    /// Material window allows to view and edit <see cref="Material"/> asset.
    /// </summary>
    /// <seealso cref="Material" />
    /// <seealso cref="MaterialSurface" />
    /// <seealso cref="MaterialPreview" />
    public sealed class MaterialWindow : VisjectSurfaceWindow<Material, MaterialSurface, MaterialPreview>, ISearchWindow
    {
        private readonly ScriptType[] _newParameterTypes =
        {
            new ScriptType(typeof(float)),
            new ScriptType(typeof(Texture)),
            new ScriptType(typeof(NormalMap)),
            new ScriptType(typeof(CubeTexture)),
            new ScriptType(typeof(GPUTexture)),
            new ScriptType(typeof(GPUBuffer)),
            new ScriptType(typeof(ChannelMask)),
            new ScriptType(typeof(bool)),
            new ScriptType(typeof(int)),
            new ScriptType(typeof(Float2)),
            new ScriptType(typeof(Float3)),
            new ScriptType(typeof(Float4)),
            new ScriptType(typeof(Vector2)),
            new ScriptType(typeof(Vector3)),
            new ScriptType(typeof(Vector4)),
            new ScriptType(typeof(Color)),
            new ScriptType(typeof(Matrix)),
        };

        /// <summary>
        /// The material properties proxy object.
        /// </summary>
        private sealed class PropertiesProxy
        {
            // General

            [EditorOrder(10), EditorDisplay("General"), Tooltip("Material domain type.")]
            public MaterialDomain Domain;

            [EditorOrder(20), VisibleIf(nameof(IsStandard)), EditorDisplay("General"), Tooltip("Defines how material inputs and properties are combined to result the final surface color.")]
            public MaterialShadingModel ShadingModel;

            [EditorOrder(30), VisibleIf(nameof(IsStandard)), EditorDisplay("General"), Tooltip("Determinates how materials' color should be blended with the background colors.")]
            public MaterialBlendMode BlendMode;

            // Rendering

            [EditorOrder(100), DefaultValue(CullMode.Normal), VisibleIf(nameof(IsStandard)), EditorDisplay("Rendering"), Tooltip("Defines the primitives culling mode used during geometry rendering.")]
            public CullMode CullMode;

            [EditorOrder(110), DefaultValue(false), VisibleIf(nameof(IsStandardOrGUI)), EditorDisplay("Rendering"), Tooltip("If checked, geometry will be rendered in wireframe mode without solid triangles fill.")]
            public bool Wireframe;

            [EditorOrder(120), DefaultValue(true), VisibleIf(nameof(IsStandard)), EditorDisplay("Rendering"), Tooltip("Enables performing depth test during material rendering.")]
            public bool DepthTest;

            [EditorOrder(130), DefaultValue(true), VisibleIf(nameof(IsStandard)), EditorDisplay("Rendering"), Tooltip("Enable writing to the depth buffer during material rendering.")]
            public bool DepthWrite;

            // Transparency

            [EditorOrder(200), DefaultValue(MaterialTransparentLightingMode.Surface), VisibleIf(nameof(IsForward)), EditorDisplay("Transparency"), Tooltip("Transparent material lighting mode.")]
            public MaterialTransparentLightingMode TransparentLightingMode;

            [EditorOrder(205), DefaultValue(true), VisibleIf(nameof(IsForward)), EditorDisplay("Transparency"), Tooltip("Enables reflections when rendering material.")]
            public bool EnableReflections;

            [VisibleIf(nameof(EnableReflections))]
            [EditorOrder(210), DefaultValue(false), VisibleIf(nameof(IsForward)), EditorDisplay("Transparency"), Tooltip("Enables Screen Space Reflections when rendering material.")]
            public bool EnableScreenSpaceReflections;

            [EditorOrder(210), DefaultValue(true), VisibleIf(nameof(IsForward)), EditorDisplay("Transparency"), Tooltip("Enables fog effects when rendering material.")]
            public bool EnableFog;

            [EditorOrder(220), DefaultValue(true), VisibleIf(nameof(IsForward)), EditorDisplay("Transparency"), Tooltip("Enables distortion effect when rendering.")]
            public bool EnableDistortion;

            [EditorOrder(221), DefaultValue(true), VisibleIf(nameof(IsForward)), EditorDisplay("Transparency"), Tooltip("Enables shadows sampling for lights when rendering material.")]
            public bool EnableShadows;

            [EditorOrder(224), DefaultValue(false), VisibleIf(nameof(IsForward)), EditorDisplay("Transparency"), Tooltip("Enables sampling Global Illumination in material (eg. light probes or volumetric lightmap).")]
            public bool EnableGlobalIllumination;

            [EditorOrder(225), DefaultValue(false), VisibleIf(nameof(IsForward)), EditorDisplay("Transparency"), Tooltip("Enables refraction offset based on the difference between the per-pixel normal and the per-vertex normal. Useful for large water-like surfaces.")]
            public bool PixelNormalOffsetRefraction;

            [EditorOrder(230), DefaultValue(0.12f), VisibleIf(nameof(IsForward)), EditorDisplay("Transparency"), Tooltip("Controls opacity values clipping point."), Limit(0.0f, 1.0f, 0.01f)]
            public float OpacityThreshold;

            // Tessellation

            [EditorOrder(300), DefaultValue(TessellationMethod.None), VisibleIf(nameof(IsStandard)), EditorDisplay("Tessellation"), Tooltip("Mesh tessellation method.")]
            public TessellationMethod TessellationMode;

            [EditorOrder(310), DefaultValue(15), VisibleIf(nameof(IsStandard)), EditorDisplay("Tessellation"), Tooltip("Maximum triangle tessellation factor."), Limit(1, 60, 0.01f)]
            public int MaxTessellationFactor;

            // Misc

            [EditorOrder(400), DefaultValue(false), VisibleIf(nameof(IsStandard)), EditorDisplay("Misc"), Tooltip("If checked, material input normal will be assumed as world-space rather than tangent-space.")]
            public bool InputWorldSpaceNormal;

            [EditorOrder(410), DefaultValue(false), VisibleIf(nameof(IsStandard)), EditorDisplay("Misc", "Dithered LOD Transition"), Tooltip("If checked, material uses dithered model LOD transition for smoother LODs switching.")]
            public bool DitheredLODTransition;

            [EditorOrder(420), DefaultValue(0.3f), VisibleIf(nameof(IsStandard)), EditorDisplay("Misc"), Tooltip("Controls mask values clipping point."), Limit(0.0f, 1.0f, 0.01f)]
            public float MaskThreshold;

            [EditorOrder(430), DefaultValue(MaterialDecalBlendingMode.Translucent), VisibleIf(nameof(IsDecal)), EditorDisplay("Misc"), Tooltip("The decal material blending mode.")]
            public MaterialDecalBlendingMode DecalBlendingMode;

            [EditorOrder(440), DefaultValue(MaterialPostFxLocation.AfterPostProcessingPass), VisibleIf(nameof(IsPostProcess)), EditorDisplay("Misc"), Tooltip("The post fx material rendering location.")]
            public MaterialPostFxLocation PostFxLocation;

            // Custom shader source code

            [EditorOrder(450), DefaultValue(""), EditorDisplay("Custom Shader Source"), Tooltip("Path to the shader source code file (HLSL) that implements the material shader hooks to override the generated material shader code. Use empty value to use the material graph implementation only. The material asset has to be saved to apply the changes.")]
            [AssetReference(".hlsl"), CustomEditor(typeof(FilePathEditor))]
            public string CustomShaderSource
            {
                get => Window != null && Window.Asset != null ? Window.Asset.CustomShaderSource : string.Empty;
                set
                {
                    if (Window == null || Window.Asset == null || value == null)
                        return;

                    // Validate the file before using it as a material shader source code (empty value disables the custom shader source)
                    if (value.Length > 0 && !File.Exists(Utilities.Utils.ToPathAbsolute(value)))
                    {
                        Editor.LogError($"Cannot find the material shader source code file: {value}");
                        return;
                    }

                    var material = Window.Asset;
                    if (material.CustomShaderSource == value)
                        return;

                    material.CustomShaderSource = value;
                    // The asset is edited (the window shows the save prompt until the asset gets saved)
                    Window.MarkAsEdited();

                    // The material shader methods and the material resources shown by the window come from this file so the properties
                    // panel has to be rebuilt to show the data of the new file (or to hide them when there is no file)
                    Window.RefreshPropertiesOnUpdate();
                }
            }

            // Material shader methods overridden by the custom shader source code file (the group is added by the editor)

            [EditorOrder(980), Tooltip("The material shader methods that the custom shader source code file implements. An implemented method replaces the default implementation that the material graph generates."), CustomEditor(typeof(ShaderHooksEditor)), NoSerialize]
            // ReSharper disable once UnusedAutoPropertyAccessor.Local
            public MaterialWindow ShaderHooksWindow
            {
                get => Window;
                set { }
            }

            // Material resources declared by the custom shader source code file (the group is added by the editor)

            [EditorOrder(990), Tooltip("The material resources declared by the custom shader source code file. Their values are set on material instances or bound by the game code."), CustomEditor(typeof(ShaderResourcesEditor)), NoSerialize]
            // ReSharper disable once UnusedAutoPropertyAccessor.Local
            public MaterialWindow ShaderResourcesWindow
            {
                get => Window;
                set { }
            }

            // Parameters

            [EditorOrder(1000), EditorDisplay("Parameters"), CustomEditor(typeof(MaterialParametersEditor)), NoSerialize]
            // ReSharper disable once UnusedAutoPropertyAccessor.Local
            public MaterialWindow Window { get; set; }

            [HideInEditor, Serialize]
            // ReSharper disable once UnusedMember.Local
            public List<SurfaceParameter> Parameters
            {
                get => Window.Surface.Parameters;
                set => throw new Exception("No setter.");
            }

            // Visibility conditionals

            private bool IsPostProcess => Domain == MaterialDomain.PostProcess;
            private bool IsDecal => Domain == MaterialDomain.Decal;
            private bool IsGUI => Domain == MaterialDomain.GUI;
            private bool IsStandard => Domain == MaterialDomain.Surface || Domain == MaterialDomain.Terrain || Domain == MaterialDomain.Particle || Domain == MaterialDomain.Deformable;
            private bool IsForward => Domain == MaterialDomain.Particle || ((Domain == MaterialDomain.Deformable || Domain == MaterialDomain.Surface) && BlendMode != MaterialBlendMode.Opaque);
            private bool IsStandardOrGUI => IsStandard || IsGUI;

            /// <summary>
            /// Gathers parameters from the specified material.
            /// </summary>
            /// <param name="window">The window.</param>
            public void OnLoad(MaterialWindow window)
            {
                // Update cache
                var material = window.Asset;
                var info = material.Info;
                Wireframe = (info.FeaturesFlags & MaterialFeaturesFlags.Wireframe) != 0;
                CullMode = info.CullMode;
                DepthTest = (info.FeaturesFlags & MaterialFeaturesFlags.DisableDepthTest) == 0;
                DepthWrite = (info.FeaturesFlags & MaterialFeaturesFlags.DisableDepthWrite) == 0;
                EnableReflections = (info.FeaturesFlags & MaterialFeaturesFlags.DisableReflections) == 0;
                EnableScreenSpaceReflections = (info.FeaturesFlags & MaterialFeaturesFlags.ScreenSpaceReflections) != 0;
                EnableFog = (info.FeaturesFlags & MaterialFeaturesFlags.DisableFog) == 0;
                EnableDistortion = (info.FeaturesFlags & MaterialFeaturesFlags.DisableDistortion) == 0;
                EnableShadows = (info.FeaturesFlags & MaterialFeaturesFlags.DisableShadows) == 0;
                EnableGlobalIllumination = (info.FeaturesFlags & MaterialFeaturesFlags.GlobalIllumination) != 0;
                PixelNormalOffsetRefraction = (info.FeaturesFlags & MaterialFeaturesFlags.PixelNormalOffsetRefraction) != 0;
                InputWorldSpaceNormal = (info.FeaturesFlags & MaterialFeaturesFlags.InputWorldSpaceNormal) != 0;
                DitheredLODTransition = (info.FeaturesFlags & MaterialFeaturesFlags.DitheredLODTransition) != 0;
                OpacityThreshold = info.OpacityThreshold;
                TessellationMode = info.TessellationMode;
                MaxTessellationFactor = info.MaxTessellationFactor;
                MaskThreshold = info.MaskThreshold;
                DecalBlendingMode = info.DecalBlendingMode;
                TransparentLightingMode = info.TransparentLightingMode;
                PostFxLocation = info.PostFxLocation;
                BlendMode = info.BlendMode;
                ShadingModel = info.ShadingModel;
                Domain = info.Domain;

                // Link
                Window = window;
            }

            /// <summary>
            /// Saves the material properties to the material info structure.
            /// </summary>
            /// <param name="info">The material info.</param>
            public void OnSave(ref MaterialInfo info)
            {
                // Update flags
                info.CullMode = CullMode;
                if (Wireframe)
                    info.FeaturesFlags |= MaterialFeaturesFlags.Wireframe;
                if (!DepthTest)
                    info.FeaturesFlags |= MaterialFeaturesFlags.DisableDepthTest;
                if (!DepthWrite)
                    info.FeaturesFlags |= MaterialFeaturesFlags.DisableDepthWrite;
                if (!EnableReflections)
                    info.FeaturesFlags |= MaterialFeaturesFlags.DisableReflections;
                if (EnableScreenSpaceReflections)
                    info.FeaturesFlags |= MaterialFeaturesFlags.ScreenSpaceReflections;
                if (!EnableFog)
                    info.FeaturesFlags |= MaterialFeaturesFlags.DisableFog;
                if (!EnableDistortion)
                    info.FeaturesFlags |= MaterialFeaturesFlags.DisableDistortion;
                if (!EnableShadows)
                    info.FeaturesFlags |= MaterialFeaturesFlags.DisableShadows;
                if (EnableGlobalIllumination)
                    info.FeaturesFlags |= MaterialFeaturesFlags.GlobalIllumination;
                if (PixelNormalOffsetRefraction)
                    info.FeaturesFlags |= MaterialFeaturesFlags.PixelNormalOffsetRefraction;
                if (InputWorldSpaceNormal)
                    info.FeaturesFlags |= MaterialFeaturesFlags.InputWorldSpaceNormal;
                if (DitheredLODTransition)
                    info.FeaturesFlags |= MaterialFeaturesFlags.DitheredLODTransition;
                info.OpacityThreshold = OpacityThreshold;
                info.TessellationMode = TessellationMode;
                info.MaxTessellationFactor = MaxTessellationFactor;
                info.MaskThreshold = MaskThreshold;
                info.DecalBlendingMode = DecalBlendingMode;
                info.TransparentLightingMode = TransparentLightingMode;
                info.PostFxLocation = PostFxLocation;
                info.BlendMode = BlendMode;
                info.ShadingModel = ShadingModel;
                info.Domain = Domain;
            }

            /// <summary>
            /// Clears temporary data.
            /// </summary>
            public void OnClean()
            {
                // Unlink
                Window = null;
            }
        }

        /// <summary>
        /// Adds a properties group used to show the data of the custom shader source code file of a material.
        /// It returns null when the material does not use a shader source code file, so the group is not drawn at all.
        /// </summary>
        private static LayoutElementsContainer ShaderSourceGroup(LayoutElementsContainer layout, string title, Material material)
        {
            if (string.IsNullOrEmpty(material.CustomShaderSource))
                return null;

            return CustomEditors.Editors.GenericEditor.OnGroup(layout, title);
        }

        /// <summary>
        /// Shows the material resources that the custom shader source code file of the material declares (see MaterialShaderHooks).
        /// The value of a resource is set on a material instance or is bound by the game code.
        /// </summary>
        private class ShaderResourcesEditor : CustomEditor
        {
            private const string OverrideButtonText = "Override";
            private const string OverrideButtonTooltip = "Creates a parameter of the material graph with the name and the type of this material resource. The shader source code file reads the value of that parameter (it matches its name), so the material graph and the shader source code file share one value. Undoable.";

            /// <inheritdoc />
            public override DisplayStyle Style => DisplayStyle.InlineIntoParent;

            /// <inheritdoc />
            public override void Initialize(LayoutElementsContainer layout)
            {
                var window = Values?[0] as MaterialWindow;
                var material = window?.Asset;
                if (material == null)
                    return;

                // The resources of the material shader source code file are shown only when the material uses it
                var group = ShaderSourceGroup(layout, "HLSL Parameters", material);
                if (group == null)
                    return;

                // Read the resources that the shader source code file of the material declares
                material.GetShaderResources(out var names, out var types, out var values);

                if (names.Length == 0)
                {
                    var empty = group.Label("The shader source code file does not declare any material resource").Label;
                    empty.TextColor = empty.TextColorHighlighted = FlaxEngine.GUI.Style.Current.ForegroundDisabled;
                    return;
                }

                // Show every declared resource (the material graph can use the value of a resource too - see OverrideParameter)
                for (int i = 0; i < names.Length; i++)
                {
                    var name = names[i];
                    var parameterType = (MaterialParameterType)types[i];
                    var scriptType = GetResourceType(parameterType);
                    var typeName = CustomEditorsUtil.GetTypeNameUI(scriptType.Type);
                    var defaultValue = GetDefaultValue(parameterType, values[i]);
                    var inGraph = HasParameter(window, name);

                    var tooltip = $"Declared by the material shader source code file ({typeName}).";
                    tooltip += parameterType == MaterialParameterType.Texture || parameterType == MaterialParameterType.GPUTexture ? " Its value is a texture that a material instance sets or that the game code binds." : $" The value coded in the shader source code file is {values[i]}.";
                    if (inGraph)
                        tooltip += " The material graph has a parameter with this name - it provides the value that the shader source code file reads.";

                    var property = group.AddPropertyItem(name, tooltip);
                    if (inGraph)
                    {
                        // The material graph already provides the value of this resource (see MaterialParametersEditor for its default value)
                        var typeLabel = property.Label(typeName).Label;
                        typeLabel.TextColor = typeLabel.TextColorHighlighted = FlaxEngine.GUI.Style.Current.ForegroundDisabled;
                    }
                    else
                    {
                        // Link this resource with the material graph
                        var button = property.Button(OverrideButtonText, OverrideButtonTooltip).Button;
                        button.ButtonClicked += _ => OverrideParameter(window, name, scriptType, defaultValue);
                    }
                }
            }

            private static bool HasParameter(MaterialWindow window, string name)
            {
                var parameters = window.Surface.Parameters;
                for (int i = 0; i < parameters.Count; i++)
                {
                    if (parameters[i].Name == name)
                        return true;
                }

                return false;
            }

            private static ScriptType GetResourceType(MaterialParameterType type)
            {
                switch (type)
                {
                case MaterialParameterType.Color:
                    return new ScriptType(typeof(Color));
                case MaterialParameterType.Texture:
                    return new ScriptType(typeof(Texture));
                case MaterialParameterType.GPUTexture:
                    return new ScriptType(typeof(GPUTexture));
                default:
                    return new ScriptType(typeof(Vector4)); // A constant with 4 float components
                }
            }

            private static object GetDefaultValue(MaterialParameterType type, Float4 value)
            {
                switch (type)
                {
                case MaterialParameterType.Color:
                    return new Color(value.X, value.Y, value.Z, value.W);
                case MaterialParameterType.Vector4:
                    return new Vector4(value.X, value.Y, value.Z, value.W);
                default:
                    return null; // A texture resource has no value stored by the material asset
                }
            }

            private static void OverrideParameter(MaterialWindow window, string name, ScriptType type, object value)
            {
                if (window?.Asset == null || HasParameter(window, name))
                    return;

                // Add the parameter to the material graph (the same action as the Add parameter... of the parameters panel)
                var surface = window.Surface;
                var action = new AddRemoveParamAction
                {
                    Window = window,
                    IsAdd = true,
                    Name = name,
                    Type = type,
                    InitValue = value,
                    Index = surface.Parameters.Count,
                };
                surface.Undo.AddAction(action);
                action.Do();

                // Refresh this panel when done with the click handling (it cannot rebuild the widgets that it shows)
                window.RefreshPropertiesOnUpdate();
            }
        }

        /// <summary>
        /// Shows the material shader methods that the custom shader source code file of the material implements (see MaterialShaderHooks).
        /// An implemented method replaces the default (material graph based) implementation of the material.
        /// </summary>
        private class ShaderHooksEditor : CustomEditor
        {
            /// <inheritdoc />
            public override DisplayStyle Style => DisplayStyle.InlineIntoParent;

            /// <inheritdoc />
            public override void Initialize(LayoutElementsContainer layout)
            {
                var window = Values?[0] as MaterialWindow;
                var material = window?.Asset;
                if (material == null)
                    return;

                // The methods of the material shader source code file are shown only when the material uses it
                var group = ShaderSourceGroup(layout, "HLSL Methods", material);
                if (group == null)
                    return;
                // Show the material shader hooks of the domain of the material with the ones implemented by its shader source
                // code file (see Material.GetShaderHooksInfo). It reports also the methods that the file implements in a way
                // that the engine cannot use (a mismatching signature).
                var hooksReport = group.Button("Hooks Report", "Logs every material shader hook of the domain of this material and marks the ones implemented by the shader source code file.");
                hooksReport.Button.Clicked += () => LogHooksReport(material);

                // Read the material shader methods that the shader source code file of the material implements
                material.GetImplementedShaderHooks(out var methods, out var descriptions);

                if (methods.Length == 0)
                {
                    // The shader source code file does not have to override any material shader method
                    var empty = group.Label(NoMethodsText).Label;
                    empty.TextColor = empty.TextColorHighlighted = FlaxEngine.GUI.Style.Current.ForegroundDisabled;
                    return;
                }

                // Show every overridden material shader method (see SurfaceNodeMaterial for the material graph outputs of a method)
                for (int i = 0; i < methods.Length; i++)
                {
                    var method = methods[i];
                    var property = group.AddPropertyItem(method, descriptions[i] + GetMethodTooltip(method));
                    var stageLabel = property.Label(GetShaderStageName(method)).Label;
                    stageLabel.TextColor = stageLabel.TextColorHighlighted = FlaxEngine.GUI.Style.Current.ForegroundDisabled;
                }
            }

            private const string NoMethodsText = "The shader source code file does not override any material shader method";
            private const string OutputsTooltip = "\n\nThe material graph outputs that this method provides are inactive (the material uses the shader source code file instead of the material graph for them).";
            private const string CodeTooltip = "\n\nThis method replaces the material shader code of the material (it does not come from the material graph).";

            private static string GetMethodTooltip(string method)
            {
                // A material shader method that provides the material data takes over the material graph outputs of that shader stage
                return FlaxEditor.Surface.Archetypes.Material.SurfaceNodeMaterial.ProvidesMaterialGraphOutputs(method) ? OutputsTooltip : CodeTooltip;
            }

            private static string GetShaderStageName(string method)
            {
                // The name of a material shader method ends with the shader stage that it implements (eg. GetMaterialPS)
                if (method.EndsWith("VS"))
                    return "vertex shader";
                if (method.EndsWith("DS"))
                    return "domain shader";
                if (method.EndsWith("PS"))
                    return "pixel shader";
                if (method.EndsWith("CS"))
                    return "compute shader";
                return "shader stage";
            }
            private static void LogHooksReport(Material material)
            {
                // The report of the material shader hooks comes from the engine (it scans the shader source code file of the material)
                var report = Material.GetShaderHooksInfo(material.CustomShaderSource, material.Info.Domain);
                Editor.Log(string.Format("Material shader hooks of '{0}' ({1}):\n{2}", material.Path, material.Info.Domain, report));
            }
        }

        /// <summary>
        /// Material parameters panel that uses the values coded by the custom shader source code file of the material as the default
        /// values of the parameters that it binds, so *Reset to default* reverts a parameter to the value from the HLSL file.
        /// </summary>
        private class MaterialParametersEditor : ParametersEditor
        {
            private Dictionary<string, Float4> _shaderSourceValues;
            private bool _shaderSourceValuesRead;

            /// <inheritdoc />
            protected override void SetupParameterValue(CustomValueContainer value, SurfaceParameter parameter)
            {
                // A material resource of the shader source code file with the name of this parameter has its value coded in the HLSL file
                var values = ShaderSourceValues;
                if (values == null || !values.TryGetValue(parameter.Name, out var codedValue))
                    return;

                var defaultValue = ConvertValue(parameter.Type, codedValue);
                if (defaultValue != null)
                    value.SetDefaultValue(defaultValue);
            }

            private Dictionary<string, Float4> ShaderSourceValues
            {
                get
                {
                    if (_shaderSourceValuesRead)
                        return _shaderSourceValues;

                    // Read the resources of the shader source code file of the material once per layout build (only the constants have a coded value)
                    _shaderSourceValuesRead = true;
                    var window = Values?[0] as IVisjectSurfaceWindow;
                    var material = window?.VisjectAsset as Material;
                    if (material == null || string.IsNullOrEmpty(material.CustomShaderSource))
                        return null;

                    material.GetShaderResources(out var names, out var types, out var rawValues);
                    for (int i = 0; i < names.Length; i++)
                    {
                        var parameterType = (MaterialParameterType)types[i];
                        if (parameterType != MaterialParameterType.Color && parameterType != MaterialParameterType.Vector4)
                            continue;

                        _shaderSourceValues ??= new Dictionary<string, Float4>();
                        _shaderSourceValues[names[i]] = rawValues[i];
                    }

                    return _shaderSourceValues;
                }
            }

            private static object ConvertValue(ScriptType type, Float4 value)
            {
                // Get the value coded in the shader source code file in the format of the material graph parameter
                var target = type.Type;
                if (target == null)
                    return null;

                if (target == typeof(Color))
                    return new Color(value.X, value.Y, value.Z, value.W);
                if (target == typeof(Float4))
                    return new Float4(value.X, value.Y, value.Z, value.W);
                if (target == typeof(Vector4))
                    return new Vector4(value.X, value.Y, value.Z, value.W);
                if (target == typeof(Float3))
                    return new Float3(value.X, value.Y, value.Z);
                if (target == typeof(Vector3))
                    return new Vector3(value.X, value.Y, value.Z);
                if (target == typeof(Float2))
                    return new Float2(value.X, value.Y);
                if (target == typeof(Vector2))
                    return new Vector2(value.X, value.Y);
                if (target == typeof(float))
                    return value.X;
                if (target == typeof(double))
                    return (double)value.X;

                return null; // Not a value that a material resource can store
            }
        }

        private readonly PropertiesProxy _properties;

        /// <inheritdoc />
        public MaterialWindow(Editor editor, AssetItem item)
        : base(editor, item)
        {
            // Asset preview
            _preview = new MaterialPreview(true)
            {
                Parent = _split2.Panel1
            };

            // Asset properties proxy
            _properties = new PropertiesProxy();

            // Surface
            _surface = new MaterialSurface(this, Save, _undo)
            {
                Parent = _split1.Panel1,
                Enabled = false
            };

            // Toolstrip
            SurfaceUtils.PerformCommonSetup(this, _toolstrip, _surface, out _saveButton, out _undoButton, out _redoButton);
            _toolstrip.AddButton(editor.Icons.Generic_Code, ShowSourceCode).LinkTooltip("Show generated shader source code");
            _toolstrip.AddSeparator();
            _toolstrip.AddButton(editor.Icons.Generic_Docs, () => Platform.OpenUrl(Utilities.Constants.DocsUrl + "manual/graphics/materials/index.html")).LinkTooltip("See documentation to learn more");
        }

        private void ShowSourceCode()
        {
            var source = Editor.GetShaderSourceCode(_asset);
            Utilities.Utils.ShowSourceCodeWindow(source, "Material Source", RootWindow.Window);
        }

        /// <summary>
        /// Gets material info from UI.
        /// </summary>
        /// <param name="info">Output info.</param>
        public void FillMaterialInfo(out MaterialInfo info)
        {
            info = MaterialInfo.CreateDefault();
            _properties.OnSave(ref info);
        }

        /// <summary>
        /// Gets or sets the main material node.
        /// </summary>
        internal Surface.Archetypes.Material.SurfaceNodeMaterial MainNode
        {
            get
            {
                var mainNode = _surface.FindNode(1, 1) as Surface.Archetypes.Material.SurfaceNodeMaterial;
                if (mainNode == null)
                {
                    Editor.LogError("Failed to find main material node.");
                }
                return mainNode;
            }
        }

        /// <inheritdoc />
        public override IEnumerable<ScriptType> NewParameterTypes => _newParameterTypes;

        /// <inheritdoc />
        public override void SetParameter(int index, object value)
        {
            try
            {
                Asset.Parameters[index].Value = value;
            }
            catch
            {
                // Ignored
            }

            base.SetParameter(index, value);
        }

        /// <inheritdoc />
        protected override void OnPropertyEdited()
        {
            base.OnPropertyEdited();

            // Refresh main node
            var mainNode = MainNode;
            mainNode?.UpdateBoxes();
        }

        /// <inheritdoc />
        protected override void UnlinkItem()
        {
            _properties.OnClean();
            _preview.Material = null;

            base.UnlinkItem();
        }

        /// <inheritdoc />
        protected override void OnAssetLinked()
        {
            _preview.Material = _asset;

            base.OnAssetLinked();
        }

        /// <inheritdoc />
        public override string SurfaceName => "Material";

        /// <inheritdoc />
        public override byte[] SurfaceData
        {
            get => _asset.LoadSurface(true);
            set
            {
                FillMaterialInfo(out var info);
                if (_asset.SaveSurface(value, info))
                {
                    _surface.MarkAsEdited();
                    Editor.LogError("Failed to save surface data");
                }
                _asset.Reload();
                _asset.WaitForLoaded();
            }
        }

        /// <inheritdoc />
        protected override bool LoadSurface()
        {
            // Init material properties and parameters proxy
            _properties.OnLoad(this);

            // Load surface graph
            if (_surface.Load())
            {
                Editor.LogError("Failed to load material surface.");
                return true;
            }

            return false;
        }

        /// <inheritdoc />
        protected override bool SaveSurface()
        {
            _surface.Save();
            return false;
        }

        /// <inheritdoc />
        protected override void OnSurfaceEditingStart()
        {
            _propertiesEditor.Select(_properties);

            base.OnSurfaceEditingStart();
        }

        /// <summary>
        /// Refreshes the properties panel of the window (used when the material has been reloaded, see CustomShaderSourceModule).
        /// </summary>
        public void RefreshProperties()
        {
            if (Asset == null)
                return;

            _properties.OnLoad(this);

            // Selecting the already selected object does not refresh the panel so the layout has to be rebuilt to show the current material data
            _propertiesEditor.Select(_properties);
            _propertiesEditor.BuildLayoutOnUpdate();

            // Refresh the material graph outputs that the custom shader source code file of the material provides
            var nodes = Surface.Nodes;
            for (int i = 0; i < nodes.Count; i++)
            {
                if (nodes[i] is FlaxEditor.Surface.Archetypes.Material.SurfaceNodeMaterial materialNode)
                    materialNode.UpdateBoxes();
            }
        }

        /// <summary>
        /// Rebuilds the properties panel of the window on the next update. Safe to call from a property value editor or a button click handler.
        /// </summary>
        public void RefreshPropertiesOnUpdate()
        {
            if (Asset == null)
                return;

            _properties.OnLoad(this);
            _propertiesEditor.BuildLayoutOnUpdate();
        }

        /// <inheritdoc />
        protected override bool CanEditSurfaceOnAssetLoadError => true;

        /// <inheritdoc />
        protected override bool SaveToOriginal()
        {
            // Copy shader cache from the temporary Particle Emitter (will skip compilation on Reload - faster)
            Guid dstId = _item.ID;
            Guid srcId = _asset.ID;
            Editor.Internal_CopyCache(ref dstId, ref srcId);

            return base.SaveToOriginal();
        }

        /// <inheritdoc />
        public SearchAssetTypes AssetType => SearchAssetTypes.Material;
    }
}
