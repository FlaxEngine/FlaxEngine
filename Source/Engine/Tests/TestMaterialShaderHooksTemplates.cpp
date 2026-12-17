// Copyright (c) Wojciech Figat. All rights reserved.

#include "Engine/Core/Log.h"
#include "Engine/Core/ScopeExit.h"
#include "Engine/Core/Types/Guid.h"
#include "Engine/Core/Types/StringBuilder.h"
#include "Engine/Engine/Globals.h"
#include "Engine/Content/Asset.h"
#include "Engine/Content/Assets/Material.h"
#include "Engine/Content/Content.h"
#include "Engine/Graphics/Materials/MaterialShaderHooks.h"
#include "Engine/Graphics/Shaders/Cache/ShaderStorage.h"
#include "Engine/Platform/File.h"
#include "Engine/Platform/FileSystem.h"
#include "Engine/Platform/Platform.h"
#include "Engine/Utilities/Encryption.h"
#include <ThirdParty/catch2/catch.hpp>

#if USE_EDITOR

TEST_CASE("Material shader hooks templates")
{
    // Every material domain and one of the global values that only its material shader template declares (see
    // MaterialShaderHooksTemplates.h) - a template of a domain has to document them (the GLOBALS section).
    struct Entry
    {
        const Char* Name;
        MaterialDomain Domain;
        const Char* DomainGlobal;
    };

    const Entry entries[] = {
        { TEXT("Surface"), MaterialDomain::Surface, TEXT("ObjectsBuffer") },
        { TEXT("Deformable"), MaterialDomain::Deformable, TEXT("ObjectsBuffer") },
        { TEXT("Terrain"), MaterialDomain::Terrain, TEXT("Heightmap") },
        { TEXT("Particle"), MaterialDomain::Particle, TEXT("ParticlesData") },
        { TEXT("GUI"), MaterialDomain::GUI, TEXT("ViewSize") },
        { TEXT("Decal"), MaterialDomain::Decal, TEXT("StencilBuffer") },
        { TEXT("PostProcess"), MaterialDomain::PostProcess, TEXT("InverseViewProjectionMatrix") },
        { TEXT("VolumeParticle"), MaterialDomain::VolumeParticle, TEXT("GridSliceParameters") },
    };

    const String tempRoot = Globals::TemporaryFolder / (TEXT("MaterialShaderHooksTemplates-") + Guid::New().ToString(Guid::FormatType::N));
    REQUIRE(!FileSystem::CreateDirectory(tempRoot));
    SCOPE_EXIT
    {
        FileSystem::DeleteDirectory(tempRoot, true);
    };

    SECTION("Test templates of the material domains")
    {
        for (const auto& entry : entries)
        {
            const String path = tempRoot / (String(entry.Name) + TEXT(".hlsl"));
            REQUIRE(!MaterialShaderHooks::CreateShaderSourceTemplate(path, entry.Domain));
            REQUIRE(FileSystem::FileExists(path));

            String text;
            REQUIRE(!File::ReadAllText(path, text));
            const StringView code(text);

            // The global values that the code of a hook can use
            CHECK(code.Contains(TEXT("// GLOBALS")));
            CHECK(code.Contains(TEXT("TimeParam")));
            CHECK(code.Contains(entry.DomainGlobal));

            // A section of every hook of the domain: its documentation and its commented default implementation
            CHECK(code.Contains(TEXT("// Expected signature: ")));
            CHECK(code.Contains(TEXT("// Inputs:")));
            CHECK(code.Contains(TEXT("// Default implementation (")));
            CHECK(code.Contains(TEXT("//{")));
            CHECK(code.Contains(TEXT("// Material domain: ")));
            // The directives that a file uses to declare a material resource (see ScanShaderSourceResources)
            CHECK(code.Contains(TEXT("// MATERIAL RESOURCES")));
            // The documentation of the directives is written as commented lines, so that it documents a directive instead of
            // declaring a resource of the file (only a directive that starts a '//' comment line declares one)
            CHECK(code.Contains(TEXT("//   // @material-texture <name>")));
            CHECK(code.Contains(TEXT("//   // @material-asset-texture <name>")));
            CHECK(code.Contains(TEXT("//   // @material-float4 <name> <x>, <y>, <z>, <w>")));
            CHECK(code.Contains(TEXT("//   // @material-color <name> <r>, <g>, <b>, <a>")));

            // The documentation of the directives of the file documents them, it does not declare any material resource
            {
                Array<MaterialShaderResourceInfo> resources;
                Array<String> warnings;
                String error;
                REQUIRE(!MaterialShaderHooks::ScanResources(path, resources, warnings, error));
                CHECK(resources.IsEmpty());
                CHECK(warnings.IsEmpty());
            }

            // The documentation of the file wraps to the column of the generator (a line of a value or of a field of
            // the structures starts with the comment and three spaces; the code of a default implementation is written
            // as it is and can be longer)
            int32 index = 0;
            while (index < code.Length())
            {
                int32 end = index;
                while (end < code.Length() && code[end] != TEXT('\n'))
                    end++;
                int32 count = end - index;
                if (count > 0 && code[index + count - 1] == TEXT('\r'))
                    count--;
                const StringView line(code.Get() + index, count);
                index = end + 1;

                if (line.StartsWith(TEXT("//   ")))
                    CHECK(line.Length() <= 100);
            }
        }
    }

    SECTION("Test the template of every material domain")
    {
        const String path = tempRoot / TEXT("All.hlsl");
        REQUIRE(!MaterialShaderHooks::CreateShaderHooksTemplate(path));
        REQUIRE(FileSystem::FileExists(path));

        String text;
        REQUIRE(!File::ReadAllText(path, text));
        const StringView code(text);

        CHECK(code.Contains(TEXT("// GLOBALS")));
        CHECK(code.Contains(TEXT("TimeParam")));

        // The globals and the hooks of every material domain are all documented
        for (const auto& entry : entries)
        {
            CHECK(code.Contains(entry.DomainGlobal));
        }

        // The hooks of the domains that only the full template lists
        CHECK(code.Contains(TEXT("GetMaterialDS")));
        CHECK(code.Contains(TEXT("GetMaterialVS")));
        CHECK(code.Contains(TEXT("PS_GBuffer")));
        CHECK(code.Contains(TEXT("PS_Forward")));
        CHECK(code.Contains(TEXT("VS_Sprite")));

        // The documentation of the directives of the file documents them, it does not declare any material resource
        {
            Array<MaterialShaderResourceInfo> resources;
            Array<String> warnings;
            String error;
            REQUIRE(!MaterialShaderHooks::ScanResources(path, resources, warnings, error));
            CHECK(resources.IsEmpty());
            CHECK(warnings.IsEmpty());
        }
    }
}

namespace
{

    // Reads the shader source code that a material compiles (the source chunk of the asset, that the engine keeps
    // encrypted, see the shader asset source code of the editor). A test that only looks at the files that it writes
    // cannot tell whether a material uses them.
    bool GetMaterialShaderSource(Asset* asset, String& result)
    {
        auto binary = static_cast<BinaryAsset*>(asset);

        // Reads the chunk from the file of the asset (a chunk that the asset has in memory might not be readable, for
        // example right after the asset was saved)
        binary->ReleaseChunk(SHADER_FILE_CHUNK_SOURCE);
        if (binary->LoadChunk(SHADER_FILE_CHUNK_SOURCE))
            return false;

        BytesContainer data;
        binary->GetChunkData(SHADER_FILE_CHUNK_SOURCE, data);
        if (data.Length() <= 0)
            return false;

        // Decrypts the chunk and encrypts it back, so that the asset keeps the data that it has in memory
        Encryption::DecryptBytes(data.Get(), data.Length());
        result = String(StringAnsiView(data.Get<char>(), data.Length()));
        Encryption::EncryptBytes(data.Get(), data.Length());
        return true;
    }

    // Checks if the text of a view of a part of a text contains a given text. StringView::Contains searches from the
    // start of the view to the end of the buffer behind it (StringUtils::Find on the pointer of the view), so the
    // search over a view that does not own its text has to stop at the end of the view (it would otherwise match the
    // text that comes after the view, which for a view of a line is the rest of the file).
    bool ViewContains(const StringView& view, const StringView& text)
    {
        const int32 viewLength = view.Length();
        const int32 textLength = text.Length();
        if (textLength == 0 || textLength > viewLength)
            return false;

        for (int32 i = 0; i + textLength <= viewLength; i++)
        {
            if (StringUtils::Compare(view.Get() + i, text.Get(), textLength) == 0)
                return true;
        }

        return false;
    }
    // Writes a shader source code file with the given code (returns false when the file cannot be written).
    bool WriteShaderSource(const StringView& folder, const StringView& name, const String& code, String& resultPath)
    {
        resultPath = String(folder) / String(name);
        return !File::WriteAllText(resultPath, code, Encoding::UTF8);
    }

    // Searches for the index of the material shader hook with the given name (-1 when there is no such hook).
    int32 FindShaderHook(const StringView& name)
    {
        const int32 count = MaterialShaderHooks::GetHooksCount();
        for (int32 i = 0; i < count; i++)
        {
            if (MaterialShaderHooks::GetHookInfo(i).Name == name)
                return i;
        }

        return -1;
    }

    // Scans a shader source code file for the hooks that it implements (returns false when the file cannot be opened).
    bool ScanShaderHooks(const StringView& path, Array<int32>& overridden, Array<int32>& invalid, Array<String>& foundSignatures)
    {
        String error;
        return !MaterialShaderHooks::ScanFile(path, overridden, invalid, foundSignatures, error);
    }

    // A material shader template of the engine, with the source text of its file (see Content/Editor/MaterialTemplates).
    struct MaterialShaderTemplateFile
    {
        String Name;
        String Text;
    };

    // The material shader templates that provide the default implementation of the material shader hooks (the files that
    // guard that code with the define of a shader hook).
    const Char* const MaterialShaderTemplateNames[] =
    {
        TEXT("Surface.shader"),
        TEXT("Deformable.shader"),
        TEXT("Terrain.shader"),
        TEXT("Particle.shader"),
        TEXT("GUI.shader"),
        TEXT("Decal.shader"),
        TEXT("PostProcess.shader"),
        TEXT("VolumeParticle.shader"),
        TEXT("GPUParticles.shader"),
        TEXT("Features/DeferredShading.hlsl"),
        TEXT("Features/ForwardShading.hlsl"),
        TEXT("Features/Distortion.hlsl"),
        TEXT("Features/MotionVectors.hlsl"),
        TEXT("Features/Lightmap.hlsl"),
        TEXT("Features/GlobalIllumination.hlsl"),
        TEXT("Features/SDFReflections.hlsl"),
        TEXT("Features/Tessellation.hlsl"),
    };

    // Loads the material shader templates of the engine (an empty result when one of them cannot be read).
    Array<MaterialShaderTemplateFile> LoadMaterialShaderTemplates()
    {
        Array<MaterialShaderTemplateFile> files;

        const String folder = Globals::EngineContentFolder / TEXT("Editor/MaterialTemplates/");
        for (const auto& name : MaterialShaderTemplateNames)
        {
            const String path = folder / String(name);
            INFO(StringAnsi(String::Format(TEXT("Missing material shader template '{0}'."), path)).Get());
            if (!FileSystem::FileExists(path))
            {
                files.Clear();
                return files;
            }

            MaterialShaderTemplateFile file;
            file.Name = String(name);
            if (File::ReadAllText(path, file.Text))
            {
                files.Clear();
                return files;
            }

            files.Add(file);
        }

        return files;
    }

}

TEST_CASE("Material shader hooks scan")
{
    const String tempRoot = Globals::TemporaryFolder / (TEXT("MaterialShaderHooksScan-") + Guid::New().ToString(Guid::FormatType::N));
    REQUIRE(!FileSystem::CreateDirectory(tempRoot));
    SCOPE_EXIT
    {
        FileSystem::DeleteDirectory(tempRoot, true);
    };

    const int32 getMaterialPS = FindShaderHook(TEXT("GetMaterialPS"));
    REQUIRE(getMaterialPS != -1);
    const int32 vsDecal = FindShaderHook(TEXT("VS_Decal"));
    REQUIRE(vsDecal != -1);

    Array<int32> overridden;
    Array<int32> invalid;
    Array<String> signatures;
    String path;

    SECTION("Detects an implemented hook")
    {
        REQUIRE(WriteShaderSource(tempRoot, TEXT("HookValid.hlsl"), String(TEXT("Material GetMaterialPS(MaterialInput input)\n{\n\treturn (Material)0;\n}\n")), path));
        REQUIRE(ScanShaderHooks(path, overridden, invalid, signatures));
        CHECK(overridden.Contains(getMaterialPS));
        CHECK(invalid.IsEmpty());
        CHECK(MaterialShaderHooks::IsHookForDomain(getMaterialPS, MaterialDomain::Surface));
    }

    SECTION("Detects a hook with a mismatching signature")
    {
        REQUIRE(WriteShaderSource(tempRoot, TEXT("HookBadParams.hlsl"), String(TEXT("Material GetMaterialPS(MaterialInput input, float2 extra)\n{\n\treturn (Material)0;\n}\n")), path));
        REQUIRE(ScanShaderHooks(path, overridden, invalid, signatures));
        CHECK(overridden.IsEmpty());
        CHECK(invalid.Contains(getMaterialPS));
        REQUIRE(signatures.Count() == 1);
        CHECK(signatures[0].Contains(TEXT("extra")));
    }

    SECTION("Reports a hook inside of a preprocessor conditional")
    {
        // A hook that the engine cannot use must be reported (its default implementation would be removed while the custom one can be compiled out)
        REQUIRE(WriteShaderSource(tempRoot, TEXT("HookConditional.hlsl"), String(TEXT("#if 0\nMaterial GetMaterialPS(MaterialInput input)\n{\n\treturn (Material)0;\n}\n#endif\n")), path));
        REQUIRE(ScanShaderHooks(path, overridden, invalid, signatures));
        CHECK(overridden.IsEmpty());
        CHECK(invalid.Contains(getMaterialPS));
        REQUIRE(signatures.Count() == 1);
        CHECK(signatures[0].Contains(TEXT("preprocessor conditional")));
    }

    SECTION("Accepts a hook of a material shader template conditional only inside of that conditional")
    {
        // A method that a material shader template declares only under a preprocessor conditional (the skinned vertex
        // shader, that reads the input and the bone matrices of the skinning) implements the hook only inside of that
        // conditional, where the engine defines the macro of the hook too (see the Guard of a hooks table entry)
        const int32 vsSkinned = FindShaderHook(TEXT("VS_Skinned"));
        REQUIRE(vsSkinned != -1);

        // Outside of the conditional the method does not compile for a material that does not use skinning
        REQUIRE(WriteShaderSource(tempRoot, TEXT("HookOfTemplateConditional.hlsl"), String(TEXT("VertexOutput VS_Skinned(ModelInput_Skinned input)\n{\n\treturn (VertexOutput)0;\n}\n")), path));
        REQUIRE(ScanShaderHooks(path, overridden, invalid, signatures));
        CHECK(overridden.IsEmpty());
        CHECK(invalid.Contains(vsSkinned));
        CHECK(signatures[0].Contains(TEXT("has to be inside")));

        // Inside of the conditional of the material shader template, the engine uses the method and skips its default
        // implementation for the very same permutations of the material
        REQUIRE(WriteShaderSource(tempRoot, TEXT("HookOfTemplateConditionalGuarded.hlsl"), String(TEXT("#if USE_SKINNING\nVertexOutput VS_Skinned(ModelInput_Skinned input)\n{\n\treturn (VertexOutput)0;\n}\n#endif\n")), path));
        REQUIRE(ScanShaderHooks(path, overridden, invalid, signatures));
        CHECK(overridden.Contains(vsSkinned));
        CHECK(invalid.IsEmpty());
    }

    SECTION("Ignores a hook declaration without the body")
    {
        REQUIRE(WriteShaderSource(tempRoot, TEXT("HookDeclared.hlsl"), String(TEXT("Material GetMaterialPS(MaterialInput input);\n")), path));
        REQUIRE(ScanShaderHooks(path, overridden, invalid, signatures));
        CHECK(overridden.IsEmpty());
        CHECK(invalid.IsEmpty());
    }

    SECTION("Detects a hook implemented more than once only once")
    {
        REQUIRE(WriteShaderSource(tempRoot, TEXT("HookTwice.hlsl"), String(TEXT("Material GetMaterialPS(MaterialInput input)\n{\n\treturn (Material)0;\n}\n\nMaterial GetMaterialPS(MaterialInput input)\n{\n\treturn (Material)0;\n}\n")), path));
        REQUIRE(ScanShaderHooks(path, overridden, invalid, signatures));
        CHECK(overridden.Count() == 1);
        CHECK(overridden[0] == getMaterialPS);
    }

    SECTION("A hook with no parameters to match is matched by its name")
    {
        // The parameters list of the decal vertex shader depends on the material shader template so the engine matches it by its name
        CHECK(MaterialShaderHooks::GetHookInfo(vsDecal).Params.IsEmpty());
        REQUIRE(WriteShaderSource(tempRoot, TEXT("HookDecalVS.hlsl"), String(TEXT("void VS_Decal(in float3 Position, out VS2PS output)\n{\n\toutput.VertexPosition = Position;\n}\n")), path));
        REQUIRE(ScanShaderHooks(path, overridden, invalid, signatures));
        CHECK(overridden.Contains(vsDecal));
        CHECK(invalid.IsEmpty());
    }

    SECTION("Scans the material resources directives")
    {
        const String code = String(TEXT(
            "// @material-texture OceanField\n"
            "// @material-asset-texture NormalMap\n"
            "// @material-float4 OceanParams 250, 100, 0.2, 1\n"
            "// @material-color SkyColor 1, 0, 0, 1\n"
            "// @material-float4 OceanBad 1, 2, z\n"
            "// @material-texture\n"
            "// @material-texture OceanField\n"

            // The documentation of the directives of a material shader hooks template is written as commented lines (see
            // CreateTemplate) so that it documents a directive instead of declaring a resource
            "//   // @material-texture <name>\n"
            "//   // @material-asset-texture <name>\n"
            "//   // @material-float4 <name> <x>, <y>, <z>, <w>\n"
            "//   // @material-color <name> <r>, <g>, <b>, <a>\n"));
        REQUIRE(WriteShaderSource(tempRoot, TEXT("Resources.hlsl"), code, path));

        Array<MaterialShaderResourceInfo> resources;
        Array<String> warnings;
        String error;
        REQUIRE(!MaterialShaderHooks::ScanResources(path, resources, warnings, error));

        // Only the valid directives declare a material resource
        CHECK(resources.Count() == 5);
        // Only the directives that name a resource are declarations, the documentation of the directives is not one of them
        CHECK(warnings.Count() == 3);

        const MaterialShaderResourceInfo* oceanField = nullptr;
        const MaterialShaderResourceInfo* normalMap = nullptr;
        const MaterialShaderResourceInfo* oceanParams = nullptr;
        const MaterialShaderResourceInfo* skyColor = nullptr;
        const MaterialShaderResourceInfo* oceanBad = nullptr;
        for (auto& resource : resources)
        {
            if (resource.Name == TEXT("OceanField"))
                oceanField = &resource;
            else if (resource.Name == TEXT("NormalMap"))
                normalMap = &resource;
            else if (resource.Name == TEXT("OceanParams"))
                oceanParams = &resource;
            else if (resource.Name == TEXT("SkyColor"))
                skyColor = &resource;
            else if (resource.Name == TEXT("OceanBad"))
                oceanBad = &resource;
        }

        REQUIRE(oceanField != nullptr);
        CHECK(oceanField->Type == MaterialParameterType::GPUTexture);
        CHECK(oceanField->IsTexture());
        REQUIRE(normalMap != nullptr);
        CHECK(normalMap->Type == MaterialParameterType::Texture);
        REQUIRE(oceanParams != nullptr);
        CHECK(oceanParams->Type == MaterialParameterType::Vector4);
        CHECK(oceanParams->IsConstant());
        CHECK(Math::Abs(oceanParams->Value.X - 250.0f) < 0.01f);
        CHECK(Math::Abs(oceanParams->Value.Z - 0.2f) < 0.01f);
        REQUIRE(skyColor != nullptr);
        CHECK(skyColor->Type == MaterialParameterType::Color);
        CHECK(Math::Abs(skyColor->Value.W - 1.0f) < 0.01f);
        REQUIRE(oceanBad != nullptr);
        CHECK(oceanBad->Value == Float4::Zero); // the invalid value of the directive is not used

        // The engine creates a macro for every resource (a color resource has two of them)
        Array<String> defines;
        MaterialShaderHooks::GetResourceDefines(*skyColor, defines);
        CHECK(defines.Count() == 2);
        defines.Clear();
        MaterialShaderHooks::GetResourceDefines(*oceanField, defines);
        CHECK(defines.Count() == 1);
    }

    SECTION("Only a directive at the start of a comment line declares a resource")
    {
        // The rules of the scan of the material resources (the indentation of a declaration does not matter, its shape does):
        //   // @material-texture Tex        declares Tex
        //   //   @material-texture Tex      declares Tex
        //   //    // @material-texture Tex  documents the directive (the way a template writes its documentation), declares nothing
        //   // @material-texture <name>     a placeholder is not the name of a resource, reports it
        //   // see the @material-texture    a mention of a directive in the prose of a comment declares nothing
        //   // see the @material-texture d  a mention followed by a word declares nothing but it gets reported, because it
        //                                  looks like a declaration that the engine cannot use (a silent one is worse)
        //   // see the @material-texture X  a declaration that is not at the start of its own comment line, reports it
        //   @material-texture Tex           outside of a comment, reports it (the HLSL compiler would only fail on it)
        //   /* @material-texture Tex */     a block comment is prose, reports it
        //   // @ material-texture Tex       the '@' has to be adjacent to the name of the directive, declares nothing
        const String code = String(TEXT(
            "// @material-texture Tex1\n"
            "//   @material-texture Tex2\n"
            "//    // @material-texture Tex3\n"
            "//    // @material-texture <name>\n"
            "// @material-texture <name>\n"
            "// see the @material-texture directive\n"
            "// see the @material-texture Tex7 below\n"
            "@material-texture Tex8\n"
            "/* @material-texture Tex9 */\n"
            "// @ material-texture Tex10\n"));
        REQUIRE(WriteShaderSource(tempRoot, TEXT("DeclarationShapes.hlsl"), code, path));

        Array<MaterialShaderResourceInfo> resources;
        Array<String> warnings;
        String error;
        REQUIRE(!MaterialShaderHooks::ScanResources(path, resources, warnings, error));

        // Only the two directives that start a comment line declare a resource
        CHECK(resources.Count() == 2);
        for (auto& resource : resources)
        {
            const bool declared = resource.Name == TEXT("Tex1") || resource.Name == TEXT("Tex2");
            CHECK(declared);
        }

        // The rows that try to declare a resource in the wrong shape, or without a name, are all reported
        CHECK(warnings.Count() == 6);
        int32 wrongShape = 0;
        int32 withoutName = 0;
        for (auto& warning : warnings)
        {
            INFO(StringAnsi(warning).Get());
            if (warning.Contains(TEXT("does not have a name")))
                withoutName++;
            else if (warning.Contains(TEXT("has to start its own")))
                wrongShape++;
        }

        // One row has a placeholder instead of a name, the other five are declarations that do not start a comment line
        CHECK(withoutName == 1);
        CHECK(wrongShape == 5);
    }

    SECTION("Marks only the hooks template files as a material shader hooks template")
    {
        const String templatePath = tempRoot / TEXT("Template.hlsl");
        REQUIRE(!MaterialShaderHooks::CreateShaderSourceTemplate(templatePath, MaterialDomain::Surface));
        CHECK(MaterialShaderHooks::IsShaderSourceTemplate(templatePath));

        String plainPath;
        REQUIRE(WriteShaderSource(tempRoot, TEXT("Plain.hlsl"), String(TEXT("void MyShaderMethod()\n{\n}\n")), plainPath));
        CHECK(!MaterialShaderHooks::IsShaderSourceTemplate(plainPath));
    }
}

TEST_CASE("Material shader hooks match the material shader templates")
{
    // The material shader templates of the engine, every one of them provides the default implementation of some of the
    // hooks of the hooks table (see Content/Editor/MaterialTemplates and the '#if !defined(MATERIAL_HOOK_...)' guards).
    Array<MaterialShaderTemplateFile> files = LoadMaterialShaderTemplates();
    REQUIRE(!files.IsEmpty());

    // Every hook of the table has its default implementation guarded by the define of the hook, in one of the templates
    for (int32 h = 0; h < MaterialShaderHooks::GetHooksCount(); h++)
    {
        const auto& hook = MaterialShaderHooks::GetHookInfo(h);
        bool found = false;
        for (auto& file : files)
            found |= file.Text.Contains(String(hook.Define));
        INFO(StringAnsi(String::Format(TEXT("The material shader hook '{0}' is not used by any material shader template (no '{1}' guard)."), hook.Name, hook.Define)).Get()); CHECK(found);
    }

    // Every hook guard of a material shader template belongs to a hook of the table and guards its default implementation
    for (auto& file : files)
    {
        int32 index = 0;
        while (true)
        {
            index = file.Text.Find(TEXT("MATERIAL_HOOK_"), StringSearchCase::CaseSensitive, index);
            if (index == -1)
                break;

            int32 end = index;
            while (end < file.Text.Length() && ((file.Text[end] >= TEXT('A') && file.Text[end] <= TEXT('Z')) || (file.Text[end] >= TEXT('0') && file.Text[end] <= TEXT('9')) || file.Text[end] == TEXT('_')))
                end++;
            const StringView define(file.Text.Get() + index, end - index);
            index = end;

            int32 hookIndex = -1;
            for (int32 h = 0; h < MaterialShaderHooks::GetHooksCount(); h++)
            {
                if (MaterialShaderHooks::GetHookInfo(h).Define == define)
                {
                    hookIndex = h;
                    break;
                }
            }

            if (hookIndex == -1)
            {
                INFO(StringAnsi(String::Format(TEXT("The material shader template '{0}' guards a shader hook with the unknown define '{1}'."), file.Name, String(define))).Get());
                CHECK(hookIndex != -1);
            }
            else
            {
                // The material shader template that guards a shader hook has to provide its default implementation
                const auto& hook = MaterialShaderHooks::GetHookInfo(hookIndex);
                const bool providesImplementation = file.Text.Contains(String(hook.Name));
                INFO(StringAnsi(String::Format(TEXT("The material shader template '{0}' guards the shader hook '{1}' but does not provide its default implementation."), file.Name, hook.Name)).Get());
                CHECK(providesImplementation);
            }
        }
    }

    // The decal entry points of the hooks table exchange their data through the VS2PS structure that the decal material
    // shader template declares. The engine matches both of them by their method name only, so it cannot report a
    // mismatching signature and the hooks table has to name the structures of the material shader template.
    const int32 vsDecal = FindShaderHook(TEXT("VS_Decal"));
    REQUIRE(vsDecal != -1);
    const int32 psDecal = FindShaderHook(TEXT("PS_Decal"));
    REQUIRE(psDecal != -1);
    CHECK(String(MaterialShaderHooks::GetHookInfo(vsDecal).Signature).Contains(TEXT("out VS2PS output")));
    CHECK(String(MaterialShaderHooks::GetHookInfo(psDecal).Signature).Contains(TEXT("in VS2PS input")));
    for (auto& file : files)
    {
        if (file.Name != TEXT("Decal.shader"))
            continue;

        CHECK(file.Text.Contains(TEXT("struct VS2PS")));
        CHECK(file.Text.Contains(TEXT("out VS2PS output")));
        CHECK(file.Text.Contains(TEXT("in VS2PS input")));
    }
}

namespace
{
    // A field of a structure of a material shader template, with the macro of the preprocessor conditional that guards
    // it (an empty macro when the template declares the field for every material).
    struct TemplateStructField
    {
        String Name;
        String Macro;
    };

    bool IsTemplateIdentifierStart(const Char c)
    {
        return (c >= TEXT('a') && c <= TEXT('z')) || (c >= TEXT('A') && c <= TEXT('Z')) || c == TEXT('_');
    }

    bool IsTemplateIdentifier(const Char c)
    {
        return IsTemplateIdentifierStart(c) || (c >= TEXT('0') && c <= TEXT('9'));
    }

    // The index of a text inside of a view, or -1 when the view does not contain it (StringView::Find only looks for a
    // single character and String::Find cannot search a view of a part of a text).
    int32 ViewIndexOf(const StringView& view, const StringView& text)
    {
        const int32 length = view.Length();
        const int32 textLength = text.Length();
        if (textLength == 0 || textLength > length)
            return -1;

        for (int32 i = 0; i + textLength <= length; i++)
        {
            if (StringUtils::Compare(view.Get() + i, text.Get(), textLength) == 0)
                return i;
        }

        return -1;
    }

    // The name of the value that a documentation line of a hooks template documents: the last identifier of the part in
    // front of its ' - ' separator (an array size between brackets is not a part of its name).
    bool GetDocLineName(const StringView& line, const int32 separator, StringView& result)
    {
        int32 end = separator;
        while (end > 0 && (line[end - 1] == TEXT(' ') || line[end - 1] == TEXT('\t')))
            end--;
        if (end > 0 && line[end - 1] == TEXT(']'))
        {
            int32 i = end - 1;
            while (i > 0 && line[i] != TEXT('['))
                i--;
            end = i;
        }
        while (end > 0 && (line[end - 1] == TEXT(' ') || line[end - 1] == TEXT('\t')))
            end--;
        const int32 start = end;
        while (end > 0 && IsTemplateIdentifier(line[end - 1]))
            end--;
        if (end == start)
            return false;

        result = StringView(line.Get() + end, start - end);
        return true;
    }

    // The type of the value that a documentation line of a hooks template documents: the identifier in front of its name
    // (the type of an argument can have a 'const' or an 'in' in front of it).
    bool GetDocLineType(const StringView& line, const StringView& name, StringView& result)
    {
        int32 end = (int32)(name.Get() - line.Get());
        while (end > 0 && (line[end - 1] == TEXT(' ') || line[end - 1] == TEXT('\t')))
            end--;
        const int32 start = end;
        while (end > 0 && IsTemplateIdentifier(line[end - 1]))
            end--;
        if (end == start)
            return false;

        result = StringView(line.Get() + end, start - end);
        return true;
    }
    // Checks if a view starts with a given text.
    bool ViewStartsWith(const StringView& view, const StringView& text)
    {
        return view.Length() >= text.Length() && StringUtils::Compare(view.Get(), text.Get(), text.Length()) == 0;
    }

    // The documentation lines of a hooks template, with the lines that wrap a description joined to the line that they
    // wrap (a template wraps a long description under the field that it documents, see the fields of a structure).
    void GetTemplateDocLines(const String& text, Array<String>& result)
    {
        int32 index = 0;
        while (index < text.Length())
        {
            int32 end = index;
            while (end < text.Length() && text[end] != TEXT('\n'))
                end++;
            const StringView line(text.Get() + index, end - index);
            index = end + 1;

            // A line that wraps a description is a comment indented under the name of the field (a comment of a section
            // of the template, as '// Outputs:', has a single space after its slashes)
            bool wraps = false;
            if (!result.IsEmpty())
            {
                int32 c = 0;
                while (c < line.Length() && (line[c] == TEXT(' ') || line[c] == TEXT('\t')))
                    c++;
                const StringView comment(line.Get() + c, line.Length() - c);
                if (ViewStartsWith(comment, TEXT("//")))
                {
                    const StringView after(comment.Get() + 2, comment.Length() - 2);
                    int32 spaces = 0;
                    while (spaces < after.Length() && after[spaces] == TEXT(' '))
                        spaces++;
                    wraps = spaces >= 6;
                }
            }

            if (wraps)
                result[result.Count() - 1] += String(TEXT(" ")) + String(line);
            else
                result.Add(String(line));
        }
    }

    // The identifiers of a line of a material shader template, in the order of their appearance (up to the given count).
    int32 TemplateIdentifiers(const StringView& line, StringView identifiers[], int32 maxCount)
    {
        int32 count = 0;
        int32 i = 0;
        while (i < line.Length() && count < maxCount)
        {
            while (i < line.Length() && !IsTemplateIdentifier(line[i]))
                i++;
            const int32 start = i;
            while (i < line.Length() && IsTemplateIdentifier(line[i]))
                i++;
            if (i > start)
                identifiers[count++] = StringView(line.Get() + start, i - start);
        }

        return count;
    }

    // Reads the fields of a structure of a material shader template with the macro of the preprocessor conditional that
    // guards them. It only understands the layout of the templates of the engine: a field per line, and an '#if' line
    // with a single macro that guards the fields below it (see '#if USE_VERTEX_COLOR' in Surface.shader).
    void GetTemplateStructFields(const String& text, const StringView& structName, Array<TemplateStructField>& result)
    {
        String guards[16];
        int32 guardsCount = 0;
        bool inStruct = false;
        int32 index = 0;
        while (index < text.Length())
        {
            int32 end = index;
            while (end < text.Length() && text[end] != TEXT('\n'))
                end++;
            StringView line(text.Get() + index, end - index);
            index = end + 1;

            // Skip the comments of the line
            const int32 comment = line.Find(TEXT('/'));
            if (comment != -1)
                line = StringView(line.Get(), comment);

            if (!inStruct)
            {
                StringView header[2];
                if (TemplateIdentifiers(line, header, ARRAY_COUNT(header)) == 2 && header[0] == TEXT("struct") && header[1] == structName)
                {
                    inStruct = true;
                    guardsCount = 0;
                }
                continue;
            }

            // The templates of the engine close a structure with a '};' line, and do not nest a structure inside of it
            if (ViewIndexOf(line, TEXT("}")) != -1)
                break;

            StringView words[4];
            const int32 wordsCount = TemplateIdentifiers(line, words, ARRAY_COUNT(words));
            if (wordsCount == 0)
                continue;

            if (words[0] == TEXT("if"))
            {
                // Only '#if <macro>' guards a field of the structures of the templates of the engine; anything else is a
                // condition that this test cannot check, so it does not guard anything
                if (wordsCount > 1 && guardsCount < ARRAY_COUNT(guards))
                    guards[guardsCount++] = String(words[1]);
                continue;
            }

            // An '#else' or an '#elif' leaves the fields below it with a condition that this test does not follow, and an
            // '#endif' closes the condition of the fields below it
            if (words[0] == TEXT("else") || words[0] == TEXT("elif") || words[0] == TEXT("endif"))
            {
                if (guardsCount > 0)
                    guardsCount--;
                continue;
            }

            // A field of the structure is a line with a type in front of its name and a ';' at its end (a line of a
            // method of the structure has a '(' and is not a field)
            if (ViewIndexOf(line, TEXT(";")) == -1 || ViewIndexOf(line, TEXT("(")) != -1 || wordsCount < 2)
                continue;
            int32 word = 0;
            while (word < wordsCount && (words[word] == TEXT("in") || words[word] == TEXT("out") || words[word] == TEXT("const") || words[word] == TEXT("nointerpolation") || words[word] == TEXT("static")))
                word++;
            if (word + 1 >= wordsCount)
                continue;
            const StringView name = words[word + 1];

            TemplateStructField field;
            field.Name = String(name);
            field.Macro = guardsCount > 0 ? guards[guardsCount - 1] : String::Empty;
            result.Add(field);
        }
    }
}

TEST_CASE("Material shader hooks template names the condition of a field of a structure")
{
    // A field of a structure of a material shader template that only the material using a feature has (a material that
    // does not use the vertex color has no 'MaterialInput.VertexColor') is a trap for a developer who writes a shader
    // hook that reads it, because the shader compiler reports 'no such field in structure' for a line that the
    // documentation of the structure seems to allow. The documentation of such a field has to name its condition.
    const struct
    {
        const Char* Name;
        MaterialDomain Domain;
    } domains[] = {
        { TEXT("Surface"), MaterialDomain::Surface },
        { TEXT("Deformable"), MaterialDomain::Deformable },
        { TEXT("Terrain"), MaterialDomain::Terrain },
        { TEXT("Particle"), MaterialDomain::Particle },
        { TEXT("GUI"), MaterialDomain::GUI },
        { TEXT("Decal"), MaterialDomain::Decal },
        { TEXT("PostProcess"), MaterialDomain::PostProcess },
        { TEXT("VolumeParticle"), MaterialDomain::VolumeParticle },
    };

    // The structures that the material shader hooks document and that a material shader template declares (the Material
    // structure comes from the shaders of the engine, not from a material shader template, so it is not checked here).
    const StringView structs[] =
    {
        TEXT("MaterialInput"), TEXT("GeometryData"), TEXT("PixelInput"), TEXT("VertexOutput"),
    };

    const Array<MaterialShaderTemplateFile> templates = LoadMaterialShaderTemplates();
    REQUIRE(!templates.IsEmpty());

    const String tempRoot = Globals::TemporaryFolder / (TEXT("MaterialShaderHooksConditions-") + Guid::New().ToString(Guid::FormatType::N));
    REQUIRE(!FileSystem::CreateDirectory(tempRoot));
    SCOPE_EXIT
    {
        FileSystem::DeleteDirectory(tempRoot, true);
    };

    for (const auto& domain : domains)
    {
        const String templateName = String(domain.Name) + TEXT(".shader");
        const MaterialShaderTemplateFile* shaderTemplate = nullptr;
        for (const auto& file : templates)
        {
            if (file.Name == templateName)
                shaderTemplate = &file;
        }
        {
            INFO(StringAnsi(String::Format(TEXT("Missing the material shader template '{0}'."), templateName)).Get());
            REQUIRE(shaderTemplate != nullptr);
        }

        // The hooks template of the material domain is the documentation that a developer reads
        const String path = tempRoot / (String(domain.Name) + TEXT(".hlsl"));
        REQUIRE(!MaterialShaderHooks::CreateShaderSourceTemplate(path, domain.Domain));
        String doc;
        REQUIRE(!File::ReadAllText(path, doc));

        // The documentation of the hooks template, with the lines that wrap a description joined to the line that they
        // wrap (a field of a structure is documented on a single line this test looks for)
        Array<String> docLines;
        GetTemplateDocLines(doc, docLines);

        for (const auto& structName : structs)
        {
            Array<TemplateStructField> fields;
            GetTemplateStructFields(shaderTemplate->Text, structName, fields);

            for (const auto& field : fields)
            {
                if (field.Macro.IsEmpty())
                    continue;

                // Every documentation line of that field of that structure has to name the condition of the material
                // shader template. A documentation line of a field belongs to the structure documented by the line that
                // it is indented under, so that a field of another structure with the same name is not mistaken for it.
                bool documented = false;
                bool namesCondition = true;
                int32 parentsIndent[8];
                StringView parentsType[8];
                int32 parentsCount = 0;
                for (int32 i = 0; i < docLines.Count(); i++)
                {
                    const StringView line(docLines[i]);

                    const int32 separator = ViewIndexOf(line, TEXT(" - "));
                    if (separator == -1)
                        continue;

                    // The indentation of a documentation line is the level of the value that it documents
                    int32 c = 0;
                    while (c < line.Length() && (line[c] == TEXT(' ') || line[c] == TEXT('\t')))
                        c++;
                    if (c + 2 >= line.Length() || line[c] != TEXT('/') || line[c + 1] != TEXT('/'))
                        continue;
                    int32 indent = 0;
                    while (c + 2 + indent < line.Length() && line[c + 2 + indent] == TEXT(' '))
                        indent++;

                    StringView name;
                    StringView type;
                    if (!GetDocLineName(line, separator, name) || !GetDocLineType(line, name, type))
                        continue;

                    while (parentsCount > 0 && parentsIndent[parentsCount - 1] >= indent)
                        parentsCount--;

                    if (parentsCount > 0 && parentsType[parentsCount - 1] == structName && name == field.Name)
                    {
                        documented = true;
                        if (!ViewContains(line, field.Macro))
                            namesCondition = false;
                    }

                    if (parentsCount < ARRAY_COUNT(parentsIndent))
                    {
                        parentsIndent[parentsCount] = indent;
                        parentsType[parentsCount] = type;
                        parentsCount++;
                    }
                }

                if (documented)
                {
                    INFO(StringAnsi(String::Format(TEXT("{0}: {1}.{2}"), domain.Name, structName, field.Name)).Get());
                    INFO(StringAnsi(String::Format(TEXT("only inside of '{0}', its documentation does not name it"), field.Macro)).Get());
                    CHECK(namesCondition);
                }
            }
        }
    }
}
TEST_CASE("Material shader hooks templates write the code of the material shader templates")
{
    // The commented default implementation of a hook is the code that a material shader source file turns into the
    // implementation of the method, so it has to be a method that the engine accepts and that the HLSL compiler compiles:
    // the header of the material shader template that provides the default implementation (the system value semantics of an
    // entry point and the conditions of the parameters that the material settings add included), and no placeholder of the
    // parameters that an implementation has to write itself.

    struct DomainEntry
    {
        const Char* Name;
        MaterialDomain Domain;
    };

    const DomainEntry domains[] =
    {
        { TEXT("Surface"), MaterialDomain::Surface },
        { TEXT("Deformable"), MaterialDomain::Deformable },
        { TEXT("Terrain"), MaterialDomain::Terrain },
        { TEXT("Particle"), MaterialDomain::Particle },
        { TEXT("GUI"), MaterialDomain::GUI },
        { TEXT("Decal"), MaterialDomain::Decal },
        { TEXT("PostProcess"), MaterialDomain::PostProcess },
        { TEXT("VolumeParticle"), MaterialDomain::VolumeParticle },
    };

    const String tempRoot = Globals::TemporaryFolder / (TEXT("MaterialShaderHooksTemplatesCode-") + Guid::New().ToString(Guid::FormatType::N));
    REQUIRE(!FileSystem::CreateDirectory(tempRoot));
    SCOPE_EXIT
    {
        FileSystem::DeleteDirectory(tempRoot, true);
    };

    // The template of a material domain documents the implementation of the methods of its material shader templates
    for (const auto& domain : domains)
    {
        const String path = tempRoot / (String(domain.Name) + TEXT(".hlsl"));
        REQUIRE(!MaterialShaderHooks::CreateShaderSourceTemplate(path, domain.Domain));

        String text;
        REQUIRE(!File::ReadAllText(path, text));

        // Only the line that summarises the signature of a hook hides the parameters of a method behind '...' (the code of
        // an implementation has to be a method that the engine accepts and that the HLSL compiler compiles)
        int32 index = 0;
        while (index < text.Length())
        {
            int32 end = index;
            while (end < text.Length() && text[end] != TEXT('\n'))
                end++;
            const StringView line(text.Get() + index, end - index);
            index = end + 1;

            if (ViewContains(line, TEXT("...")))
            {
                INFO(StringAnsi(String::Format(TEXT("The template of the {0} material domain writes '{1}'."), domain.Name, String(line))).Get());
                CHECK(ViewContains(line, TEXT("Expected signature")));
            }
        }

        // The parameters that the material settings add to an entry point, and the system value semantics of its targets,
        // belong to the method header of the hook, because its default implementation writes them
        if (domain.Domain == MaterialDomain::Surface)
        {
            CHECK(text.Contains(TEXT("Light : SV_Target0")));
            CHECK(text.Contains(TEXT("RT0   : SV_Target1")));
            CHECK(text.Contains(TEXT("RT3   : SV_Target4")));
            CHECK(text.Contains(TEXT("#if MATERIAL_BLEND == MATERIAL_BLEND_OPAQUE")));
            CHECK(text.Contains(TEXT("#if USE_GBUFFER_CUSTOM_DATA")));
            CHECK(text.Contains(TEXT("out float4 output : SV_Target0")));
            CHECK(text.Contains(TEXT("ModelInput_PosOnly input) : SV_Position")));
            CHECK(text.Contains(TEXT("VertexOutput VS(ModelInput input)")));
            CHECK(text.Contains(TEXT("// Expected signature: VertexOutput VS(ModelInput input)")));
        }
        else if (domain.Domain == MaterialDomain::Terrain)
        {
            CHECK(text.Contains(TEXT("VertexOutput VS(TerrainVertexInput input)")));
            CHECK(!text.Contains(TEXT("VertexOutput VS(ModelInput input)")));
            CHECK(text.Contains(TEXT("// Expected signature: VertexOutput VS(TerrainVertexInput input)")));
        }
        else if (domain.Domain == MaterialDomain::Decal)
        {
            CHECK(text.Contains(TEXT("Out0 : SV_Target0")));
            CHECK(text.Contains(TEXT("Out1 : SV_Target1")));
            CHECK(text.Contains(TEXT("Out3 : SV_Target3")));
            CHECK(text.Contains(TEXT("#if DECAL_BLEND_MODE == DECAL_BLEND_MODE_TRANSLUCENT")));
            CHECK(text.Contains(TEXT("in float3 Position : POSITION0")));
        }
    }

    // The template of every material domain writes the method header of every material domain of a hook whose parameters
    // list depends on the domain (the vertex shader of a surface material reads ModelInput, the one of a terrain material
    // reads TerrainVertexInput), so that the file names the header of the domain of the material that uses it
    {
        const String path = tempRoot / TEXT("All.hlsl");
        REQUIRE(!MaterialShaderHooks::CreateShaderHooksTemplate(path));

        String text;
        REQUIRE(!File::ReadAllText(path, text));

        CHECK(text.Contains(TEXT("//VertexOutput VS(ModelInput input)")));
        CHECK(text.Contains(TEXT("//VertexOutput VS(TerrainVertexInput input)")));

        // Only the line that summarises the signature of a hook hides the parameters of a method behind '...' (the code
        // of an implementation has to be a method that the engine accepts and that the HLSL compiler compiles)
        int32 index = 0;
        while (index < text.Length())
        {
            int32 end = index;
            while (end < text.Length() && text[end] != TEXT('\n'))
                end++;
            const StringView line(text.Get() + index, end - index);
            index = end + 1;

            if (ViewContains(line, TEXT("...")))
            {
                INFO(StringAnsi(String::Format(TEXT("The template of every material domain writes '{0}'."), String(line))).Get());
                CHECK(ViewContains(line, TEXT("Expected signature")));
            }
        }
    }
}
namespace
{
    // Checks if the line of a hooks template is the separator of a documentation section (see DocSectionSeparator).
    bool IsHooksDocSeparator(const StringView& line)
    {
        if (!line.StartsWith(TEXT("//"), StringSearchCase::CaseSensitive))
            return false;

        bool hasSeparator = false;
        for (int32 i = 2; i < line.Length(); i++)
        {
            if (line[i] == TEXT('='))
                hasSeparator = true;
            else if (line[i] != TEXT(' ') && line[i] != TEXT('\t') && line[i] != TEXT('\r'))
                return false;
        }

        return hasSeparator;
    }

    // Uncomments the default implementation of every material shader hook of a hooks template, so that the file
    // implements every method of its material domain with the code that the engine uses when the file does not
    // implement it. The code of a default implementation is written by AppendDocLines with the '//' prefix (also the
    // empty lines and the lines that comment a part of the code themselves), so uncommenting it removes exactly those
    // two characters of every line of the block.
    String UncommentShaderHooksImplementations(const String& text)
    {
        StringBuilder result(text.Length() + 1024);
        bool inImplementation = false;
        int32 index = 0;
        while (index < text.Length())
        {
            int32 end = index;
            while (end < text.Length() && text[end] != TEXT('\n'))
                end++;
            const StringView line(text.Get() + index, end - index);
            index = end + 1;

            if (ViewContains(line, TEXT("// Default implementation")))
            {
                // The label stays a comment, the code below it is the implementation of the method
                inImplementation = true;
            }
            else if (inImplementation && IsHooksDocSeparator(line))
            {
                inImplementation = false;
            }
            else if (inImplementation && line.StartsWith(TEXT("//"), StringSearchCase::CaseSensitive))
            {
                result.Append(StringView(line.Get() + 2, line.Length() - 2));
                result.AppendLine();
                continue;
            }

            result.Append(line);
            result.AppendLine();
        }

        return result.ToString();
    }
}

TEST_CASE("Material shader hooks uncommented implementations compile for every material domain")
{
    // A material shader source file can uncomment the default implementation that the hooks template writes under a
    // method and use it as its own implementation, so a file that uncomments every method of its material domain has
    // to compile. That code comes from the material shader templates, where the engine compiles it for the
    // permutations that the material settings pick, so the guards of those permutations belong to the code of the
    // method (a body that the engine compiles only for a skinned material, for example, has to be guarded with
    // USE_SKINNING).
    //
    // This test writes the hooks template of every material domain into the Source/Shaders folder of the project (the
    // only folder that a material can include a shader source code file from), uncomments the default implementation
    // of every method of the file, creates a material asset of that material domain that uses the file, and loads it.
    // The material shader source code generation and the shader compilation happen while loading the asset, so a
    // method that the HLSL compiler rejects fails the load of the material asset.

    struct DomainEntry
    {
        const Char* Name;
        MaterialDomain Domain;
    };

    const DomainEntry domains[] =
    {
        { TEXT("Surface"), MaterialDomain::Surface },
        { TEXT("Deformable"), MaterialDomain::Deformable },
        { TEXT("Terrain"), MaterialDomain::Terrain },
        { TEXT("Particle"), MaterialDomain::Particle },
        { TEXT("GUI"), MaterialDomain::GUI },
        { TEXT("Decal"), MaterialDomain::Decal },
        { TEXT("PostProcess"), MaterialDomain::PostProcess },
        { TEXT("VolumeParticle"), MaterialDomain::VolumeParticle },
    };

    const String shadersFolder = Globals::ProjectFolder / TEXT("Source/Shaders");
    if (!FileSystem::DirectoryExists(shadersFolder))
    {
        LOG(Warning, "Missing the '{0}' folder of the project.", shadersFolder);
        return;
    }

    const String assetsFolder = Globals::ProjectContentFolder / TEXT("_HooksCompileTest");
    if (!FileSystem::DirectoryExists(assetsFolder))
        REQUIRE(!FileSystem::CreateDirectory(assetsFolder));

    const String defaultMaterialPath = Globals::EngineContentFolder / TEXT("Engine/DefaultMaterial.flax");
    REQUIRE(FileSystem::FileExists(defaultMaterialPath));

    Array<String> createdShaderSources;

    // Keeps the files of the test on the disk when a material of the test cannot be compiled, so that a developer looks
    // at the shader source code file that the shader compiler of the engine has just rejected (the compiler message
    // names a line of that file).
    bool cannotCompile = false;
    SCOPE_EXIT
    {
        if (!cannotCompile)
        {
            for (auto& shaderSource : createdShaderSources)
                FileSystem::DeleteFile(shaderSource);
            FileSystem::DeleteDirectory(assetsFolder, true);
        }
    };

    for (const auto& domain : domains)
    {
        const String shaderSourcePath = shadersFolder / (String(TEXT("HooksCompileTest_")) + domain.Name + TEXT(".hlsl"));
        createdShaderSources.Add(shaderSourcePath);

        // The hooks template of the material domain, with the default implementation of every method uncommented
        if (MaterialShaderHooks::CreateShaderSourceTemplate(shaderSourcePath, domain.Domain))
        {
            FAIL_CHECK(StringAnsi(String::Format(TEXT("Cannot write the hooks template of the {0} material domain."), domain.Name)).Get());
            continue;
        }
        String templateText;
        if (File::ReadAllText(shaderSourcePath, templateText))
        {
            FAIL_CHECK(StringAnsi(String::Format(TEXT("Cannot read the hooks template of the {0} material domain."), domain.Name)).Get());
            continue;
        }
        const String code = UncommentShaderHooksImplementations(templateText);

        if (File::WriteAllText(shaderSourcePath, code, Encoding::UTF8))
        {
            FAIL_CHECK(StringAnsi(String::Format(TEXT("Cannot write the uncommented hooks template of the {0} material domain."), domain.Name)).Get());
            continue;
        }

        // Every material shader hook of the material domain is implemented by the file (an invalid implementation is
        // reported by the scan and the engine does not use it, which hides the method from this test)
        {
            Array<int32> overridden, invalid;
            Array<String> foundSignatures;
            String scanError;
            const bool scanFailed = MaterialShaderHooks::ScanFile(shaderSourcePath, overridden, invalid, foundSignatures, scanError);
            INFO(StringAnsi(String::Format(TEXT("The scan of the uncommented template of the {0} material domain: {1}"), domain.Name, scanError.IsEmpty() ? TEXT("no error") : scanError.Get())).Get());
            CHECK(!scanFailed);

            int32 hooksOfDomain = 0;
            for (int32 h = 0; h < MaterialShaderHooks::GetHooksCount(); h++)
            {
                if (MaterialShaderHooks::IsHookForDomain(h, domain.Domain))
                    hooksOfDomain++;
            }

            INFO(StringAnsi(String::Format(TEXT("The uncommented template of the {0} material domain implements {1} of {2} hooks (invalid: {3})."), domain.Name, overridden.Count(), hooksOfDomain, invalid.Count())).Get());
            CHECK(invalid.IsEmpty());
            CHECK(overridden.Count() == hooksOfDomain);
        }

        // A material asset of the material domain that uses that shader source code file. Reloading the material
        // generates its shader source code and compiles it (see Material::Load), so the uncommented methods of the
        // file are compiled by the shader compiler of the engine for the permutations of that material.
        const String assetPath = assetsFolder / (String(TEXT("HooksCompileTest_")) + domain.Name + TEXT(".flax"));
        if (Content::CloneAssetFile(assetPath, defaultMaterialPath, Guid::New()))
        {
            FAIL_CHECK(StringAnsi(String::Format(TEXT("Cannot create the material asset of the {0} material domain."), domain.Name)).Get());
            continue;
        }

        auto asset = Content::Load(assetPath);
        if (asset == nullptr)
        {
            FAIL_CHECK(StringAnsi(String::Format(TEXT("Cannot load the material asset of the {0} material domain."), domain.Name)).Get());
            continue;
        }
        auto material = static_cast<Material*>(asset);

        // The shader source code that the material compiles, before it uses a shader source code file, as the baseline
        // of the check below (the check of the code of a material that uses a shader source code file has to see a
        // difference, otherwise it would also pass for a material that does not use that file at all).
        String generated;
        CHECK(GetMaterialShaderSource(material, generated));
        CHECK(!generated.Contains(TEXT("Custom material shader source code")));

        // The material of the material domain that uses that shader source code file. Reloading the material generates
        // its shader source code and compiles it (see Material::Load), so the uncommented methods of the file are
        // compiled by the shader compiler of the engine for the permutations of that material. The asset gets a new
        // identifier, so the shader of an earlier run of the test cannot be reused for it.
        MaterialInfo info = material->GetInfo();
        info.Domain = domain.Domain;
        if (material->SaveSurface(material->LoadSurface(true), info))
        {
            FAIL_CHECK(StringAnsi(String::Format(TEXT("Cannot set the {0} material domain to the material asset of the test."), domain.Name)).Get());
            continue;
        }
        // The shader source code file of the material is stored in the metadata of the asset, so the asset has to be
        // saved before it is reloaded to use it (see the creation of a material with a shader source code file by the
        // content window). Reloading the material generates its shader source code with the code of that file and
        // compiles it (see Material::Load). The asset gets a new identifier, so the shader of an earlier run of the
        // test cannot be reused for it.
        material->SetCustomShaderSource(shaderSourcePath);
        CHECK(!material->Save());
        material->Reload();
        material->WaitForLoaded();

        // A material whose shader cannot be compiled does not load (see the log of the shader compiler for the
        // message of the HLSL compiler about the method that it rejects)
        const Char* const loadState = material->IsLoaded() ? TEXT("is loaded") : TEXT("failed to load");
        INFO(StringAnsi(String::Format(TEXT("The material asset '{0}' of the {1} material domain {2} (see the shader compiler messages above)."), assetPath, domain.Name, loadState)).Get());
        CHECK(material->IsLoaded());

        // The shader source code that the material compiles includes the shader source code file of the material, so
        // the uncommented methods that this test checks are the methods that the shader compiler has just compiled
        CHECK(GetMaterialShaderSource(material, generated));
        const String shaderFileName = String(TEXT("HooksCompileTest_")) + domain.Name + TEXT(".hlsl");
        INFO(StringAnsi(String::Format(TEXT("The shader source code of the material of the {0} material domain {1} the shader source code file '{2}'."), domain.Name, generated.Contains(shaderFileName) ? TEXT("includes") : TEXT("does not include"), shaderFileName)).Get());
        CHECK(generated.Contains(TEXT("// Custom material shader source code")));
        CHECK(generated.Contains(shaderFileName));

        // Keeps the files of a material domain that the shader compiler rejects (see the cleanup of this test)
        if (!material->IsLoaded())
            cannotCompile = true;
    }
}
#endif
