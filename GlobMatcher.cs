// CK Git Bridge - session backups from Creation Kit editors to Git repositories.
// Copyright (C) 2026 CK Git Bridge Contributors
// SPDX-License-Identifier: GPL-3.0-only
//
// This program is free software: you can redistribute it and/or modify it
// under the terms of version 3 of the GNU General Public License.
// This program is distributed without any warranty. See LICENSE.txt for details.

using System.Text;
using System.Text.RegularExpressions;

namespace CKGitBridge;

public static class GlobMatcher
{
    public static bool IsMatch(string relativePath, IEnumerable<string> patterns)
    {
        var path = Normalize(relativePath);
        foreach (var raw in patterns)
        {
            var pattern = Normalize(raw.Trim());
            if (string.IsNullOrWhiteSpace(pattern) || pattern.StartsWith('#')) continue;

            if (!ContainsWildcard(pattern))
            {
                if (path.Equals(pattern, StringComparison.OrdinalIgnoreCase) ||
                    path.StartsWith(pattern.TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase))
                    return true;
                continue;
            }

            if (Regex.IsMatch(path, ToRegex(pattern), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                return true;
        }
        return false;
    }

    private static bool ContainsWildcard(string value) => value.IndexOfAny(['*', '?']) >= 0;

    private static string Normalize(string value) => value.Replace('\\', '/').TrimStart('/');

    private static string ToRegex(string pattern)
    {
        var result = new StringBuilder("^");
        for (var i = 0; i < pattern.Length; i++)
        {
            var c = pattern[i];
            if (c == '*')
            {
                var doubleStar = i + 1 < pattern.Length && pattern[i + 1] == '*';
                if (doubleStar)
                {
                    i++;
                    if (i + 1 < pattern.Length && pattern[i + 1] == '/')
                    {
                        i++;
                        result.Append("(?:.*/)?");
                    }
                    else result.Append(".*");
                }
                else result.Append("[^/]*");
            }
            else if (c == '?') result.Append("[^/]");
            else result.Append(Regex.Escape(c.ToString()));
        }
        result.Append('$');
        return result.ToString();
    }
}
