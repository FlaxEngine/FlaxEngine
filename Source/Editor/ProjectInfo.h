// Copyright (c) Wojciech Figat. All rights reserved.

#pragma once

#include "Engine/Core/Types/String.h"
#include "Engine/Core/Types/Guid.h"
#include "Engine/Core/Types/Version.h"
#include "Engine/Core/Math/Ray.h"
#include "Engine/Core/Collections/Array.h"
#include "Engine/Core/Collections/HashSet.h"

/// <summary>
/// Contains information about Flax project.
/// </summary>
class FLAXENGINE_API ProjectInfo
{
public:

    /// <summary>
    /// The loaded projects cache.
    /// </summary>
    static Array<ProjectInfo*> ProjectsCache;

public:

    /// <summary>
    /// The project reference.
    /// </summary>
    struct Reference
    {
        /// <summary>
        /// The referenced project name.
        /// </summary>
        String Name;

        /// <summary>
        /// The referenced project.
        /// </summary>
        ProjectInfo* Project;

        /// <summary>
        /// The optional version constraint of the referenced project (eg. ">=1.2 <2.0"). Validated by the build tool.
        /// </summary>
        String Version;
    };

public:

    /// <summary>
    /// The project name.
    /// </summary>
    String Name;

    /// <summary>
    /// The absolute path to the project file.
    /// </summary>
    String ProjectPath;

    /// <summary>
    /// The project root folder path.
    /// </summary>
    String ProjectFolderPath;

    /// <summary>
    /// The project version.
    /// </summary>
    ::Version Version;

    /// <summary>
    /// The optional oldest version that this version of the project is compatible with (eg. 1.5 if version 1.5.3 contains breaking changes compared to 1.4). Versions before it are treated as incompatible, the same as a different major version. Zero if not specified.
    /// </summary>
    ::Version CompatibleSince;

    /// <summary>
    /// The project publisher company.
    /// </summary>
    String Company;

    /// <summary>
    /// The project copyright note.
    /// </summary>
    String Copyright;

    /// <summary>
    /// The name of the build target to use for the game building (final, cooked game code).
    /// </summary>
    String GameTarget;

    /// <summary>
    /// The name of the build target to use for the game in editor building (editor game code).
    /// </summary>
    String EditorTarget;

    /// <summary>
    /// The project references.
    /// </summary>
    Array<Reference> References;

    /// <summary>
    /// The default scene asset identifier to open on project startup.
    /// </summary>
    Guid DefaultScene;

    /// <summary>
    /// The default scene spawn point (position and view direction).
    /// </summary>
    Ray DefaultSceneSpawn;

    /// <summary>
    /// The minimum version supported by this project.
    /// </summary>
    ::Version MinEngineVersion;

    /// <summary>
    /// The user-friendly nickname of the engine installation to use when opening the project. Can be used to open game project with a custom engine distributed for team members. This value must be the same in engine and game projects to be paired.
    /// </summary>
    String EngineNickname;

public:

    ProjectInfo()
    {
        Version = ::Version(1, 0);
        DefaultSceneSpawn = Ray(Vector3::Zero, Vector3::Forward);
        DefaultScene = Guid::Empty;
    }

    /// <summary>
    /// Saves the project file (*.flaxproj).
    /// </summary>
    /// <returns>True if cannot save it, otherwise false.</returns>
    bool SaveProject();

    /// <summary>
    /// Loads the project file (*.flaxproj).
    /// </summary>
    /// <param name="projectPath">The absolute path to the file with a project.</param>
    /// <returns>True if cannot load it, otherwise false.</returns>
    bool LoadProject(const String& projectPath);

    /// <summary>
    /// Loads the old project file (Project.xml).
    /// [Deprecated: 16.04.2020, expires 16.04.2021]
    /// </summary>
    /// <param name="projectPath">The absolute path to the file with a project.</param>
    /// <returns>True if cannot load it, otherwise false.</returns>
    bool LoadOldProject(const String& projectPath);

    /// <summary>
    /// Gets all projects including this project, it's references and their references (any deep level of references).
    /// </summary>
    /// <param name="result">The result list of projects (this and all references).</param>
    void GetAllProjects(HashSet<ProjectInfo*>& result)
    {
        result.Add(this);
        for (auto& reference : References)
            if (reference.Project)
                reference.Project->GetAllProjects(result);
    }

    /// <summary>
    /// Loads the project from the specified file.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <returns>The loaded project.</returns>
    static ProjectInfo* Load(const String& path);

    /// <summary>
    /// The information about a project found at more than one location while resolving the project references.
    /// </summary>
    struct DuplicateProject
    {
        /// <summary>
        /// The project instance that is used.
        /// </summary>
        ProjectInfo* Used;

        /// <summary>
        /// The project instance with the same name that is ignored (located at a different path).
        /// </summary>
        ProjectInfo* Ignored;

        /// <summary>
        /// The project that referenced the ignored instance.
        /// </summary>
        ProjectInfo* ReferencedBy;
    };

    /// <summary>
    /// Resolves the references graph of the root project so that each project name maps to a single project instance.
    /// When the same project (eg. plugin) is found at multiple locations, the one nearest to the root project wins (fewest reference hops) and all references are redirected to it.
    /// Among instances at the same distance, the highest version that satisfies the references version constraints is picked (then declaration order).
    /// Matches the build tool behavior so the editor uses the same projects as the compiled scripts.
    /// </summary>
    /// <param name="root">The root project.</param>
    /// <param name="duplicates">The output list of found duplicates (one entry per ignored project instance).</param>
    static void ResolveReferences(ProjectInfo* root, Array<DuplicateProject>& duplicates);

    /// <summary>
    /// Checks if two versions of the same project are compatible. The older version must not be lower than CompatibleSince of the newer version, or if it's not specified (or higher than its version), both versions must have the same major version. Matches the build tool behavior.
    /// </summary>
    /// <param name="a">The first project instance.</param>
    /// <param name="b">The second project instance.</param>
    /// <param name="compatibleSince">The output oldest compatible version of the newer version (zero if not specified).</param>
    /// <returns>True if versions are compatible, otherwise false.</returns>
    static bool AreVersionsCompatible(const ProjectInfo* a, const ProjectInfo* b, ::Version* compatibleSince = nullptr);
};
