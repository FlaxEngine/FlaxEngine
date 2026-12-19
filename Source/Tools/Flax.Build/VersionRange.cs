// Copyright (c) Wojciech Figat. All rights reserved.

using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Flax.Build
{
    /// <summary>
    /// The version range constraint. Contains a list of comparators that all must be satisfied, separated with spaces or commas (eg. <c>&gt;=1.2 &lt;2.0</c>).
    /// Supported operators: <c>&gt;=</c>, <c>&gt;</c>, <c>&lt;=</c>, <c>&lt;</c> and <c>=</c>. Version without operator is a minimum version (the same as <c>&gt;=</c>).
    /// Missing version components are treated as zero (eg. <c>1.2</c> equals <c>1.2.0</c>).
    /// </summary>
    public sealed class VersionRange
    {
        private enum Operator
        {
            Equal,
            Greater,
            GreaterOrEqual,
            Less,
            LessOrEqual,
        }

        private static readonly Regex ComparatorRegex = new Regex(@"\G[\s,]*(>=|<=|>|<|=)?\s*(\d+(?:\.\d+){0,3})[\s,]*", RegexOptions.Compiled);

        private readonly List<(Operator Operator, Version Version)> _comparators;

        /// <summary>
        /// The original text of the version range.
        /// </summary>
        public readonly string Text;

        private VersionRange(string text, List<(Operator, Version)> comparators)
        {
            Text = text;
            _comparators = comparators;
        }

        /// <summary>
        /// Tries to parse the version range from text.
        /// </summary>
        /// <param name="text">The text (eg. <c>&gt;=1.2 &lt;2.0</c>).</param>
        /// <param name="range">The parsed version range.</param>
        /// <returns>True if text is a valid version range, otherwise false.</returns>
        public static bool TryParse(string text, out VersionRange range)
        {
            range = null;
            if (string.IsNullOrWhiteSpace(text))
                return false;
            var comparators = new List<(Operator, Version)>();
            var position = 0;
            while (position < text.Length)
            {
                var match = ComparatorRegex.Match(text, position);
                if (!match.Success || match.Length == 0)
                    return false;
                position += match.Length;

                Operator op;
                switch (match.Groups[1].Value)
                {
                case ">": op = Operator.Greater; break;
                case "<=": op = Operator.LessOrEqual; break;
                case "<": op = Operator.Less; break;
                case "=": op = Operator.Equal; break;
                default: op = Operator.GreaterOrEqual; break;
                }
                var versionText = match.Groups[2].Value;
                if (!versionText.Contains('.'))
                    versionText += ".0";
                if (!Version.TryParse(versionText, out var version))
                    return false;
                comparators.Add((op, Normalize(version)));
            }
            if (comparators.Count == 0)
                return false;
            range = new VersionRange(text.Trim(), comparators);
            return true;
        }

        /// <summary>
        /// Checks if the given version satisfies this range.
        /// </summary>
        /// <param name="version">The version.</param>
        /// <returns>True if version is in range, otherwise false.</returns>
        public bool Contains(Version version)
        {
            if (version == null)
                return false;
            version = Normalize(version);
            foreach (var (op, value) in _comparators)
            {
                var compare = version.CompareTo(value);
                bool result;
                switch (op)
                {
                case Operator.Equal: result = compare == 0; break;
                case Operator.Greater: result = compare > 0; break;
                case Operator.GreaterOrEqual: result = compare >= 0; break;
                case Operator.Less: result = compare < 0; break;
                case Operator.LessOrEqual: result = compare <= 0; break;
                default: throw new ArgumentOutOfRangeException();
                }
                if (!result)
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Gets the minimum version allowed by this range (the highest lower bound of <c>&gt;=</c>, <c>&gt;</c>, <c>=</c> and plain version comparators). Null if range has no lower bound (eg. <c>&lt;2.0</c>).
        /// </summary>
        public Version Minimum
        {
            get
            {
                Version result = null;
                foreach (var (op, value) in _comparators)
                {
                    if ((op == Operator.GreaterOrEqual || op == Operator.Greater || op == Operator.Equal) && (result == null || value.CompareTo(result) > 0))
                        result = value;
                }
                return result;
            }
        }

        /// <summary>
        /// Compares two versions treating missing components as zero (eg. <c>1.2</c> equals <c>1.2.0</c>). Null version is lower than any other version.
        /// </summary>
        /// <param name="a">The first version.</param>
        /// <param name="b">The second version.</param>
        /// <returns>Less than zero if <paramref name="a"/> is lower, zero if equal, greater than zero if <paramref name="a"/> is higher.</returns>
        public static int Compare(Version a, Version b)
        {
            if (a == null || b == null)
                return (a == null ? 0 : 1) - (b == null ? 0 : 1);
            return Normalize(a).CompareTo(Normalize(b));
        }

        private static Version Normalize(Version version)
        {
            return new Version(version.Major, version.Minor, Math.Max(version.Build, 0), Math.Max(version.Revision, 0));
        }

        /// <inheritdoc />
        public override string ToString()
        {
            return Text;
        }
    }
}
