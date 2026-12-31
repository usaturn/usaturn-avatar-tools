#if UNITY_EDITOR_WIN && USATURN_RESONITE_SUPPORT
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Usaturn.EditorTools.Resonite
{
    internal static class PuppeteerInstallation
    {
        // Match the Windows Launcher in Resonite support 0.0.49. The sleeve
        // tool's override and leftover copies do not affect what it launches.
        internal static string Find()
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            return Resolve(key?.GetValue("SteamPath")?.ToString()?.Replace('/', '\\'));
        }

        internal static string Resolve(string steamPath)
        {
            const string fallback = "C:/Program Files (x86)/Steam/steamapps/common/Resonite";
            if (steamPath == null) return fallback;
            var libraries = Path.Combine(steamPath, "steamapps", "libraryfolders.vdf");
            if (!File.Exists(libraries)) return fallback;

            foreach (Match path in Regex.Matches(File.ReadAllText(libraries), @"""path""\s+""([^""]+)"""))
            {
                var apps = Path.Combine(path.Groups[1].Value.Replace(@"\\", @"\"), "steamapps");
                var manifest = Path.Combine(apps, "appmanifest_2519830.acf");
                if (!File.Exists(manifest)) continue;
                var install = Regex.Match(File.ReadAllText(manifest), @"""installdir""\s+""([^""]+)""");
                if (install.Success)
                    return Path.Combine(apps, "common", install.Groups[1].Value.Trim());
            }
            return fallback;
        }
    }
}
#endif
