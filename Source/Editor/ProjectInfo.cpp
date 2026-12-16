// Copyright (c) Wojciech Figat. All rights reserved.

#include "ProjectInfo.h"
#include "Engine/Platform/FileSystem.h"
#include "Engine/Platform/File.h"
#include "Engine/Core/Collections/Dictionary.h"
#include "Engine/Core/Types/Pair.h"
#include "Engine/Core/Log.h"
#include "Engine/Engine/Globals.h"
#include "Engine/Core/Math/Quaternion.h"
#include "Engine/Profiler/ProfilerMemory.h"
#include "Engine/Serialization/JsonWriters.h"
#include "Engine/Serialization/JsonTools.h"
#include <ThirdParty/pugixml/pugixml.hpp>
using namespace pugi;

Array<ProjectInfo*> ProjectInfo::ProjectsCache;

struct XmlCharAsChar
{
#if PLATFORM_TEXT_IS_CHAR16
    Char* Str = nullptr;
    
    XmlCharAsChar(const pugi::char_t* str)
    {
        if (!str)
            return;
        int32 length = 0;
        while (str[length])
            length++;
        Str = (Char*)Platform::Allocate(length * sizeof(Char), sizeof(Char));
        for (int32 i = 0; i <= length; i++)
            Str[i] = (Char)str[i];
    }

    ~XmlCharAsChar()
    {
        Platform::Free(Str);
    }
#else
    const Char* Str;

    XmlCharAsChar(const pugi::char_t* str)
        : Str(str)
    {
    }
#endif
};

void ShowProjectLoadError(const Char* errorMsg, const String& projectRootFolder)
{
    Platform::Error(String::Format(TEXT("Failed to load project. {0}\nPath: '{1}'"), errorMsg, projectRootFolder));
}

Vector3 GetVector3FromXml(const xml_node& parent, const PUGIXML_CHAR* name, const Vector3& defaultValue)
{
    const auto node = parent.child(name);
    if (!node.empty())
    {
        const auto x = node.child_value(PUGIXML_TEXT("X"));
        const auto y = node.child_value(PUGIXML_TEXT("Y"));
        const auto z = node.child_value(PUGIXML_TEXT("Z"));
        if (x && y && z)
        {
            XmlCharAsChar xs(x), ys(y), zs(z);
            Float3 v;
            if (!StringUtils::Parse(xs.Str, &v.X) && !StringUtils::Parse(ys.Str, &v.Y) && !StringUtils::Parse(zs.Str, &v.Z))
            {
                return (Vector3)v;
            }
        }
    }
    return defaultValue;
}

int32 GetIntFromXml(const xml_node& parent, const PUGIXML_CHAR* name, const int32 defaultValue)
{
    const auto node = parent.child_value(name);
    if (node)
    {
        XmlCharAsChar s(node);
        int32 v;
        if (!StringUtils::Parse(s.Str, &v))
        {
            return v;
        }
    }

    return defaultValue;
}

bool ProjectInfo::SaveProject()
{
    // Serialize object to Json
    rapidjson_flax::StringBuffer buffer;
    PrettyJsonWriter writerObj(buffer);
    auto& stream = *(JsonWriter*)&writerObj;
    stream.StartObject();
    {
        stream.JKEY("Name");
        stream.String(Name);

        stream.JKEY("Version");
        stream.String(Version.ToString());

        if (CompatibleSince.Major() != 0 || CompatibleSince.Minor() != 0 || CompatibleSince.Build() > 0 || CompatibleSince.Revision() > 0)
        {
            stream.JKEY("CompatibleSince");
            stream.String(CompatibleSince.ToString());
        }

        stream.JKEY("Company");
        stream.String(Company);

        stream.JKEY("Copyright");
        stream.String(Copyright);

        stream.JKEY("GameTarget");
        stream.String(GameTarget);

        stream.JKEY("EditorTarget");
        stream.String(EditorTarget);

        stream.JKEY("References");
        stream.StartArray();
        for (auto& reference : References)
        {
            stream.StartObject();
            stream.JKEY("Name");
            stream.String(reference.Name);
            if (reference.Version.HasChars())
            {
                stream.JKEY("Version");
                stream.String(reference.Version);
            }
            stream.EndObject();
        }
        stream.EndArray();

        if (DefaultScene.IsValid())
        {
            stream.JKEY("DefaultScene");
            stream.Guid(DefaultScene);
        }

        if (DefaultSceneSpawn != Ray(Vector3::Zero, Vector3::Forward))
        {
            stream.JKEY("DefaultSceneSpawn");
            stream.Ray(DefaultSceneSpawn);
        }

        stream.JKEY("MinEngineVersion");
        stream.String(MinEngineVersion.ToString());

        if (EngineNickname.HasChars())
        {
            stream.JKEY("EngineNickname");
            stream.String(EngineNickname);
        }
    }
    stream.EndObject();

    // Write to file
    return File::WriteAllBytes(ProjectPath, (const byte*)buffer.GetString(), (int32)buffer.GetSize());
}

bool ProjectInfo::LoadProject(const String& projectPath)
{
    // Load Json file
    StringAnsi fileData;
    if (File::ReadAllText(projectPath, fileData))
    {
        ShowProjectLoadError(TEXT("Failed to read file contents."), projectPath);
        return true;
    }

    // Parse Json data
    rapidjson_flax::Document document;
    document.Parse(fileData.Get(), fileData.Length());
    if (document.HasParseError())
    {
        ShowProjectLoadError(TEXT("Failed to parse project contents. Ensure to have valid Json format."), projectPath);
        return true;
    }

    // Parse properties
    Name = JsonTools::GetString(document, "Name", String::Empty);
    ProjectPath = projectPath;
    ProjectFolderPath = StringUtils::GetDirectoryName(projectPath);
    const auto parseVersion = [&document](const char* name, ::Version& result)
    {
        const auto versionMember = document.FindMember(name);
        if (versionMember != document.MemberEnd())
        {
            auto& version = versionMember->value;
            if (version.IsString())
            {
                ::Version::Parse(version.GetText(), &result);
            }
            else if (version.IsObject())
            {
                result = ::Version(
                    JsonTools::GetInt(version, "Major", 0),
                    JsonTools::GetInt(version, "Minor", 0),
                    JsonTools::GetInt(version, "Build", -1),
                    JsonTools::GetInt(version, "Revision", -1));
            }
        }
    };
    parseVersion("Version", Version);
    parseVersion("CompatibleSince", CompatibleSince);
    if (Version.Revision() == 0)
        Version = ::Version(Version.Major(), Version.Minor(), Version.Build());
    if (Version.Build() == 0 && Version.Revision() == -1)
        Version = ::Version(Version.Major(), Version.Minor());
    Company = JsonTools::GetString(document, "Company", String::Empty);
    Copyright = JsonTools::GetString(document, "Copyright", String::Empty);
    GameTarget = JsonTools::GetString(document, "GameTarget", String::Empty);
    EditorTarget = JsonTools::GetString(document, "EditorTarget", String::Empty);
    EngineNickname = JsonTools::GetString(document, "EngineNickname", String::Empty);
    const auto referencesMember = document.FindMember("References");
    if (referencesMember != document.MemberEnd())
    {
        const auto& references = referencesMember->value.GetArray();
        References.Resize(references.Size());
        for (int32 i = 0; i < References.Count(); i++)
        {
            auto& reference = References[i];
            auto& value = references[i];
            reference.Name = JsonTools::GetString(value, "Name", String::Empty);
            reference.Version = JsonTools::GetString(value, "Version", String::Empty);

            String referencePath;
            if (reference.Name.StartsWith(TEXT("$(EnginePath)")))
            {
                // Relative to engine root
                referencePath = Globals::StartupFolder / reference.Name.Substring(14);
            }
            else if (reference.Name.StartsWith(TEXT("$(ProjectPath)")))
            {
                // Relative to project root
                referencePath = ProjectFolderPath / reference.Name.Substring(15);
            }
            else if (FileSystem::IsRelative(reference.Name))
            {
                // Relative to workspace
                referencePath = Globals::StartupFolder / reference.Name;
            }
            else
            {
                // Absolute
                referencePath = reference.Name;
            }
            StringUtils::PathRemoveRelativeParts(referencePath);

            // Load referenced project
            reference.Project = Load(referencePath);
            if (reference.Project == nullptr)
            {
                LOG(Error, "Failed to load referenced project ({0}, from {1})", reference.Name, referencePath);
                return true;
            }
        }
    }
    DefaultScene = JsonTools::GetGuid(document, "DefaultScene");
    DefaultSceneSpawn = JsonTools::GetRay(document, "DefaultSceneSpawn", Ray(Vector3::Zero, Vector3::Forward));
    const auto minEngineVersionMember = document.FindMember("MinEngineVersion");
    if (minEngineVersionMember != document.MemberEnd())
    {
        auto& minEngineVersion = minEngineVersionMember->value;
        if (minEngineVersion.IsString())
        {
            Version::Parse(minEngineVersion.GetText(), &MinEngineVersion);
        }
        else if (minEngineVersionMember->value.IsObject())
        {
            MinEngineVersion = ::Version(
                JsonTools::GetInt(minEngineVersion, "Major", 0),
                JsonTools::GetInt(minEngineVersion, "Minor", 0),
                JsonTools::GetInt(minEngineVersion, "Build", 0));
        }
    }

    // Validate properties
    if (Name.Length() == 0)
    {
        ShowProjectLoadError(TEXT("Missing project name."), projectPath);
        return true;
    }

    return false;
}

bool ProjectInfo::LoadOldProject(const String& projectPath)
{
    // Open Xml file
    xml_document doc;
    const xml_parse_result result = doc.load_file((const PUGIXML_CHAR*)*projectPath);
    if (result.status)
    {
        ShowProjectLoadError(TEXT("Xml file parsing error."), projectPath);
        return true;
    }

    // Get root node
    const xml_node root = doc.child(PUGIXML_TEXT("Project"));
    if (!root)
    {
        ShowProjectLoadError(TEXT("Missing Project root node in xml file."), projectPath);
        return true;
    }

    // Load data
    Name = (const Char*)root.child_value(PUGIXML_TEXT("Name"));
    ProjectPath = projectPath;
    ProjectFolderPath = StringUtils::GetDirectoryName(projectPath);
    DefaultScene = Guid::Empty;
    const auto defaultScene = root.child_value(PUGIXML_TEXT("DefaultSceneId"));
    if (defaultScene)
    {
        Guid::Parse((const Char*)defaultScene, DefaultScene);
    }
    DefaultSceneSpawn.Position = GetVector3FromXml(root, PUGIXML_TEXT("DefaultSceneSpawnPos"), Vector3::Zero);
    DefaultSceneSpawn.Direction = Quaternion::Euler(GetVector3FromXml(root, PUGIXML_TEXT("DefaultSceneSpawnDir"), Vector3::Zero)) * Vector3::Forward;
    MinEngineVersion = ::Version(0, 0, GetIntFromXml(root, PUGIXML_TEXT("MinVersionSupported"), 0));

    // Always reference engine project
    auto& flaxReference = References.AddOne();
    flaxReference.Name = TEXT("$(EnginePath)/Flax.flaxproj");
    flaxReference.Project = Load(Globals::StartupFolder / TEXT("Flax.flaxproj"));
    if (!flaxReference.Project)
    {
        ShowProjectLoadError(TEXT("Failed to load Flax Engine project."), projectPath);
        return true;
    }

    return false;
}

namespace
{
    struct VersionComparator
    {
        // 0 '=', 1 '>', 2 '>=', 3 '<', 4 '<='
        int32 Operator;
        ::Version Value;
    };

    ::Version NormalizeVersion(const ::Version& version)
    {
        return ::Version(version.Major(), version.Minor(), Math::Max(version.Build(), 0), Math::Max(version.Revision(), 0));
    }

    // Parses the version range constraint (the same format as used by the build tool, eg. ">=1.2 <2.0")
    bool ParseVersionRange(const String& text, Array<VersionComparator>& result)
    {
        result.Clear();
        const int32 length = text.Length();
        int32 i = 0;
        while (true)
        {
            while (i < length && (StringUtils::IsWhitespace(text[i]) || text[i] == ','))
                i++;
            if (i >= length)
                break;
            int32 op = 2;
            if (text[i] == '>')
            {
                op = 1;
                if (++i < length && text[i] == '=')
                {
                    op = 2;
                    i++;
                }
            }
            else if (text[i] == '<')
            {
                op = 3;
                if (++i < length && text[i] == '=')
                {
                    op = 4;
                    i++;
                }
            }
            else if (text[i] == '=')
            {
                op = 0;
                i++;
            }
            while (i < length && StringUtils::IsWhitespace(text[i]))
                i++;
            const int32 start = i;
            int32 dots = 0;
            while (i < length && (StringUtils::IsDigit(text[i]) || text[i] == '.'))
            {
                if (text[i] == '.')
                    dots++;
                i++;
            }
            if (i == start || dots > 3 || (i < length && !StringUtils::IsWhitespace(text[i]) && text[i] != ','))
                return false;
            String versionText = text.Substring(start, i - start);
            if (dots == 0)
                versionText += TEXT(".0");
            ::Version version;
            if (::Version::Parse(versionText, &version))
                return false;
            result.Add({ op, NormalizeVersion(version) });
        }
        return result.HasItems();
    }

    bool VersionRangeContains(const Array<VersionComparator>& range, const ::Version& version)
    {
        const ::Version value = NormalizeVersion(version);
        for (const auto& e : range)
        {
            const int32 compare = value.CompareTo(e.Value);
            bool result;
            switch (e.Operator)
            {
            case 0:
                result = compare == 0;
                break;
            case 1:
                result = compare > 0;
                break;
            case 2:
                result = compare >= 0;
                break;
            case 3:
                result = compare < 0;
                break;
            default:
                result = compare <= 0;
                break;
            }
            if (!result)
                return false;
        }
        return true;
    }

    // Picks the highest version that satisfies all the version constraints (or the highest version if none satisfies them), then the first declared
    ProjectInfo* SelectProject(const Array<ProjectInfo::Reference*>& references)
    {
        Array<Array<VersionComparator>> ranges;
        Array<VersionComparator> range;
        for (const ProjectInfo::Reference* reference : references)
        {
            if (reference->Version.HasChars() && ParseVersionRange(reference->Version, range))
                ranges.Add(range);
        }
        ProjectInfo* best = nullptr;
        bool bestSatisfies = false;
        for (const ProjectInfo::Reference* reference : references)
        {
            ProjectInfo* project = reference->Project;
            if (project == best)
                continue;
            bool satisfies = true;
            for (const auto& e : ranges)
            {
                if (!VersionRangeContains(e, project->Version))
                {
                    satisfies = false;
                    break;
                }
            }
            if (!best || (satisfies && !bestSatisfies) || (satisfies == bestSatisfies && NormalizeVersion(project->Version) > NormalizeVersion(best->Version)))
            {
                best = project;
                bestSatisfies = satisfies;
            }
        }
        return best;
    }
}

bool ProjectInfo::AreVersionsCompatible(const ProjectInfo* a, const ProjectInfo* b, ::Version* compatibleSince)
{
    const ProjectInfo* newer = NormalizeVersion(a->Version) >= NormalizeVersion(b->Version) ? a : b;
    const ProjectInfo* older = newer == a ? b : a;
    ::Version boundary = NormalizeVersion(newer->CompatibleSince);
    const bool hasCompatibleSince = boundary > ::Version(0, 0, 0, 0) && boundary <= NormalizeVersion(newer->Version);
    if (compatibleSince)
        *compatibleSince = hasCompatibleSince ? newer->CompatibleSince : ::Version();
    if (!hasCompatibleSince)
        boundary = ::Version(newer->Version.Major(), 0, 0, 0);
    return NormalizeVersion(older->Version) >= boundary;
}

void ProjectInfo::ResolveReferences(ProjectInfo* root, Array<DuplicateProject>& duplicates)
{
    if (!root)
        return;
    HashSet<ProjectInfo*> reported;
    auto addDuplicate = [&](ProjectInfo* used, ProjectInfo* ignored, ProjectInfo* referencedBy)
    {
        if (reported.Contains(ignored))
            return;
        reported.Add(ignored);
        duplicates.Add({ used, ignored, referencedBy });
    };

    // Level-by-level breadth-first traversal so the project closest to the root is picked first
    Dictionary<String, ProjectInfo*> resolved;
    resolved.Add(root->Name, root);
    Array<ProjectInfo*> level, nextLevel;
    level.Add(root);
    Dictionary<String, Array<Pair<ProjectInfo*, Reference*>>> candidates;
    Array<String> candidatesOrder;
    Array<Reference*> references;
    while (level.HasItems())
    {
        // Collect references to projects not resolved yet (grouped by name, in declaration order)
        candidates.Clear();
        candidatesOrder.Clear();
        for (ProjectInfo* project : level)
        {
            for (auto& reference : project->References)
            {
                ProjectInfo* referenced = reference.Project;
                if (!referenced)
                    continue;
                ProjectInfo* used;
                if (resolved.TryGet(referenced->Name, used))
                {
                    if (used != referenced)
                    {
                        // Redirect reference to the already resolved instance
                        reference.Project = used;
                        addDuplicate(used, referenced, project);
                    }
                    continue;
                }
                if (!candidates.ContainsKey(referenced->Name))
                    candidatesOrder.Add(referenced->Name);
                candidates[referenced->Name].Add(Pair<ProjectInfo*, Reference*>(project, &reference));
            }
        }

        // Pick a single instance of each project found at this level
        nextLevel.Clear();
        for (const String& name : candidatesOrder)
        {
            auto& list = candidates[name];
            references.Clear();
            for (const auto& e : list)
                references.Add(e.Second);
            ProjectInfo* used = SelectProject(references);
            resolved.Add(name, used);
            nextLevel.Add(used);
            for (const auto& e : list)
            {
                if (e.Second->Project == used)
                    continue;

                // Redirect reference to the selected instance
                addDuplicate(used, e.Second->Project, e.First);
                e.Second->Project = used;
            }
        }
        level = nextLevel;
    }
}

ProjectInfo* ProjectInfo::Load(const String& path)
{
    // Try to reuse loaded file
    for (int32 i = 0; i < ProjectsCache.Count(); i++)
    {
        if (ProjectsCache[i]->ProjectPath == path)
            return ProjectsCache[i];
    }

    // Load
    PROFILE_MEM(Editor);
    auto project = New<ProjectInfo>();
    if (project->LoadProject(path))
    {
        Delete(project);
        return nullptr;
    }

    // Cache project
    ProjectsCache.Add(project);
    return project;
}
