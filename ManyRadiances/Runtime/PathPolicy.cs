using System;
using System.IO;

namespace ManyRadiances.Runtime
{
    internal static class PathPolicy
    {
        public static bool TryResolveChild(string root, string relativePath, out string fullPath)
        {
            fullPath = null;
            if (string.IsNullOrWhiteSpace(root) || string.IsNullOrWhiteSpace(relativePath) ||
                Path.IsPathRooted(relativePath))
            {
                return false;
            }

            try
            {
                string normalizedRoot = EnsureTrailingSeparator(Path.GetFullPath(root));
                string candidate = Path.GetFullPath(Path.Combine(normalizedRoot, relativePath));
                if (!candidate.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                fullPath = candidate;
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        public static bool IsDirectFileName(string fileName)
        {
            return !string.IsNullOrWhiteSpace(fileName) &&
                   !Path.IsPathRooted(fileName) &&
                   string.Equals(fileName, Path.GetFileName(fileName), StringComparison.Ordinal);
        }

        public static string EnsureTrailingSeparator(string path)
        {
            if (path.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal) ||
                path.EndsWith(Path.AltDirectorySeparatorChar.ToString(), StringComparison.Ordinal))
            {
                return path;
            }

            return path + Path.DirectorySeparatorChar;
        }
    }
}
