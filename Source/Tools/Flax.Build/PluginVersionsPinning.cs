// Copyright (c) Wojciech Figat. All rights reserved.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Flax.Build
{
    /// <summary>
    /// Adds the missing version constraints to the references of the root project file using the versions of the currently resolved projects (see <see cref="Configuration.PinPluginVersions"/>).
    /// </summary>
    public static class PluginVersionsPinning
    {
        private static readonly JsonSerializerOptions _stringOptions = new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        /// <summary>
        /// Gets the default version constraint for the given project version.
        /// </summary>
        /// <param name="version">The project version.</param>
        /// <param name="range">If true, the constraint allows newer minor versions but not the next major version (eg. <c>&gt;=1.4 &lt;2.0</c>), otherwise it specifies only the minimum version (eg. <c>1.4</c>).</param>
        /// <returns>The version constraint.</returns>
        public static string GetDefaultConstraint(Version version, bool range = false)
        {
            if (range)
                return $">={version.Major}.{version.Minor} <{version.Major + 1}.0";
            return $"{version.Major}.{version.Minor}";
        }

        /// <summary>
        /// Parses the value of the <see cref="Configuration.PinPluginVersions"/> option.
        /// </summary>
        /// <param name="value">The option value: empty or <c>minimum</c> for minimum version constraints, <c>range</c> for versions range constraints.</param>
        /// <param name="range">The result: true for versions range constraints.</param>
        /// <returns>True if value is valid, otherwise false.</returns>
        public static bool TryParseMode(string value, out bool range)
        {
            range = string.Equals(value, "range", StringComparison.OrdinalIgnoreCase);
            return range || string.IsNullOrEmpty(value) || string.Equals(value, "minimum", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Adds the version constraints to the references of the project file contents. Only references without version constraint are modified, the rest of the file (formatting, comments, other data) is kept unchanged.
        /// </summary>
        /// <param name="json">The project file contents.</param>
        /// <param name="constraints">The version constraints to add, mapped by the reference name (as written in the project file).</param>
        /// <param name="pinned">The names of the modified references.</param>
        /// <returns>The modified project file contents.</returns>
        public static string AddConstraints(string json, IReadOnlyDictionary<string, string> constraints, out List<string> pinned)
        {
            pinned = new List<string>();
            var bytes = Encoding.UTF8.GetBytes(json);

            // Find references entries (Name value end position, Name property start position and whether Version is already specified)
            var entries = new List<(string Name, int PropertyStart, int ValueEnd, bool HasVersion)>();
            var reader = new Utf8JsonReader(bytes, new JsonReaderOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            bool inReferences = false;
            int entry = -1;
            while (reader.Read())
            {
                switch (reader.TokenType)
                {
                case JsonTokenType.PropertyName when reader.CurrentDepth == 1:
                    inReferences = reader.ValueTextEquals("References");
                    break;
                case JsonTokenType.EndArray when reader.CurrentDepth == 1:
                    inReferences = false;
                    break;
                case JsonTokenType.StartObject when inReferences && reader.CurrentDepth == 2:
                    entries.Add((null, -1, -1, false));
                    entry = entries.Count - 1;
                    break;
                case JsonTokenType.PropertyName when inReferences && reader.CurrentDepth == 3:
                {
                    var e = entries[entry];
                    if (reader.ValueTextEquals("Name"))
                    {
                        var propertyStart = (int)reader.TokenStartIndex;
                        if (reader.Read() && reader.TokenType == JsonTokenType.String)
                            entries[entry] = (reader.GetString(), propertyStart, (int)reader.BytesConsumed, e.HasVersion);
                    }
                    else if (reader.ValueTextEquals("Version"))
                    {
                        entries[entry] = (e.Name, e.PropertyStart, e.ValueEnd, true);
                    }
                    break;
                }
                }
            }

            // Insert Version after Name (from the end to keep positions valid)
            var newLine = json.Contains("\r\n") ? "\r\n" : "\n";
            var result = new List<byte>(bytes);
            foreach (var e in entries.Where(x => x.Name != null && !x.HasVersion).OrderByDescending(x => x.ValueEnd))
            {
                if (!constraints.TryGetValue(e.Name, out var constraint))
                    continue;

                // Put Version on a new line if Name is on its own line (with the same indentation), otherwise inline
                int lineStart = e.PropertyStart;
                while (lineStart > 0 && bytes[lineStart - 1] != '\n')
                    lineStart--;
                var indent = Encoding.UTF8.GetString(bytes, lineStart, e.PropertyStart - lineStart);
                var value = JsonSerializer.Serialize(constraint, _stringOptions);
                var text = indent.All(char.IsWhiteSpace) ? $",{newLine}{indent}\"Version\": {value}" : $", \"Version\": {value}";
                result.InsertRange(e.ValueEnd, Encoding.UTF8.GetBytes(text));
                pinned.Add(e.Name);
            }
            pinned.Reverse();
            return Encoding.UTF8.GetString(result.ToArray());
        }

        /// <summary>
        /// Adds the missing version constraints to the references of the root project file (in-place) using the versions of the resolved projects.
        /// </summary>
        /// <param name="root">The root project (with resolved references).</param>
        /// <param name="isExcluded">The optional filter for references to skip (eg. engine).</param>
        /// <param name="range">If true, adds versions range constraints (eg. <c>&gt;=1.4 &lt;2.0</c>), otherwise minimum version constraints (eg. <c>1.4</c>). See <see cref="GetDefaultConstraint"/>.</param>
        /// <returns>The number of modified references.</returns>
        public static int Pin(ProjectInfo root, Func<ProjectInfo, bool> isExcluded = null, bool range = false)
        {
            var constraints = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var reference in root.References)
            {
                var project = reference.Project;
                if (project == null || !string.IsNullOrWhiteSpace(reference.Version) || (isExcluded != null && isExcluded(project)))
                    continue;
                if (project.IsVersionMissing)
                {
                    Log.Warning($"Cannot add version constraint for project {project.Name} because it doesn't specify a version in {project.ProjectPath}.");
                    continue;
                }
                constraints[reference.Name] = GetDefaultConstraint(project.Version, range);
            }
            if (constraints.Count == 0)
            {
                Log.Info($"All references of project {root.Name} already have version constraints.");
                return 0;
            }

            var bytes = File.ReadAllBytes(root.ProjectPath);
            var hasBom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
            var json = Encoding.UTF8.GetString(bytes, hasBom ? 3 : 0, bytes.Length - (hasBom ? 3 : 0));
            json = AddConstraints(json, constraints, out var pinned);
            if (pinned.Count == 0)
                return 0;
            File.WriteAllText(root.ProjectPath, json, new UTF8Encoding(hasBom));

            // Update loaded project
            foreach (var reference in root.References)
            {
                if (pinned.Contains(reference.Name))
                {
                    reference.Version = constraints[reference.Name];
                    Log.Info($"Added version constraint '{reference.Version}' for project {reference.Project.Name} to {root.ProjectPath}.");
                }
            }
            return pinned.Count;
        }
    }
}
