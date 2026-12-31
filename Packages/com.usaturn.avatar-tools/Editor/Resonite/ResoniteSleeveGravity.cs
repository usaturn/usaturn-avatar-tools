#if UNITY_EDITOR_WIN && USATURN_RESONITE_SUPPORT
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Usaturn.EditorTools.Resonite
{
    internal static class ResoniteSleeveGravity
    {
        private const string MenuPath = "Tools/Resonite/長い袖に重力を適用";
        private const string Preference = "Usaturn.Resonite.SleeveGravity";
        internal const string ControllerName = "nadena.dev.ndmf.platform.resonite.BuildController, nadena.dev.modular-avatar.resonite.editor";
        private static readonly string HelperPath = GetHelperPath();
        private static string lastPackage;
        private static DateTime lastWriteTime;

        private static string GetHelperPath()
        {
            var package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(ResoniteSleeveGravity).Assembly);
            return package == null ? null :
                Path.Combine(package.resolvedPath, "Editor", "Resonite", "ResoniteSleevePackageTool.bytes");
        }

        [InitializeOnLoadMethod]
        private static void Register()
        {
            // Git から取得したソースには配布用のヘルパーを含めない。
            if (!File.Exists(HelperPath)) return;
            var type = Type.GetType(ControllerName);
            var controller = type?.GetProperty("Instance")?.GetValue(null);
            var state = type?.GetField("State");
            var path = type?.GetField("LastTempPath");
            var update = type?.GetEvent("OnStateUpdate");
            if (controller == null || state == null || path == null || update?.EventHandlerType != typeof(Action)) return;

            update.AddEventHandler(controller, (Action)(() =>
            {
                if (!EditorPrefs.GetBool(Preference, true) || (string)state.GetValue(controller) != "Build finished!") return;
                ProcessPackage((string)path.GetValue(controller));
            }));
        }

        private const string SleeveMenu = PuppeteerCompatibility.MenuRoot + "長い袖に重力を適用";

        [MenuItem(SleeveMenu)]
        [MenuItem(MenuPath)]
        private static void Toggle() => EditorPrefs.SetBool(Preference, !EditorPrefs.GetBool(Preference, true));

        [MenuItem(SleeveMenu, true)]
        [MenuItem(MenuPath, true)]
        private static bool ValidateToggle()
        {
            var available = File.Exists(HelperPath);
            var enabled = available && EditorPrefs.GetBool(Preference, true);
            Menu.SetChecked(SleeveMenu, enabled);
            Menu.SetChecked(MenuPath, enabled);
            return available;
        }

        private static void ProcessPackage(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
            if (path == lastPackage && File.GetLastWriteTimeUtc(path) == lastWriteTime) return;
            try
            {
                var installation = FindResonite();
                if (installation == null) throw new InvalidOperationException("Resonite のインストール先が見つかりません。");

                var cache = Path.GetFullPath(Path.Combine("Library", "Usaturn"));
                Directory.CreateDirectory(cache);
                var helper = Path.Combine(cache, "ResoniteSleevePackageTool.dll");
                File.Copy(HelperPath, helper, true);

                var start = new ProcessStartInfo
                {
                    FileName = FindDotnet(),
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                start.ArgumentList.Add("exec");
                start.ArgumentList.Add("--runtimeconfig");
                start.ArgumentList.Add(Path.Combine(installation, "Renderite.Host.runtimeconfig.json"));
                start.ArgumentList.Add(helper);
                start.ArgumentList.Add(installation);
                start.ArgumentList.Add(path);
                using var process = Process.Start(start);
                var output = process.StandardOutput.ReadToEndAsync();
                var errors = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(60000))
                {
                    process.Kill();
                    throw new TimeoutException("袖重力の書き出しがタイムアウトしました。");
                }
                if (process.ExitCode != 0) throw new InvalidOperationException(errors.GetAwaiter().GetResult().Trim());
                var lines = output.GetAwaiter().GetResult().Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                if (lines.Length == 0 || !int.TryParse(lines[0], out var applied))
                    throw new InvalidDataException("袖重力の適用結果を読み取れません。");
                lastPackage = path;
                lastWriteTime = File.GetLastWriteTimeUtc(path);
                if (applied > 0) Debug.Log($"[Resonite 袖重力] {applied} 本の袖ボーンチェーンに下向きの重力を設定しました。");
            }
            catch (Exception error)
            {
                Debug.LogWarning("[Resonite 袖重力] 袖の補正を適用できませんでした。 " + error.Message);
            }
        }

        internal static string FindResonite()
        {
            var alternate = Environment.GetEnvironmentVariable("USATURN_RESONITE_PATH");
            if (IsResonite(alternate)) return alternate;
            using var steamKey = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam")
            };
            if (steamKey?.GetValue("SteamPath") is string steamPath && !string.IsNullOrWhiteSpace(steamPath)) roots.Add(steamPath);
            var libraries = new HashSet<string>(roots, StringComparer.OrdinalIgnoreCase);
            foreach (var root in roots)
            {
                var config = Path.Combine(root, "steamapps", "libraryfolders.vdf");
                if (!File.Exists(config)) continue;
                foreach (Match match in Regex.Matches(File.ReadAllText(config), @"(?m)^\s*""path""\s*""([^""]+)"""))
                    libraries.Add(match.Groups[1].Value.Replace(@"\\", @"\"));
            }
            foreach (var library in libraries)
            {
                var candidate = Path.Combine(library, "steamapps", "common", "Resonite");
                if (IsResonite(candidate)) return candidate;
            }
            return null;
        }

        private static bool IsResonite(string path)
            => !string.IsNullOrWhiteSpace(path) && File.Exists(Path.Combine(path, "Elements.Core.dll")) &&
                File.Exists(Path.Combine(path, "Renderite.Host.runtimeconfig.json"));

        internal static string FindDotnet()
        {
            var root = Environment.GetEnvironmentVariable("DOTNET_ROOT");
            if (!string.IsNullOrEmpty(root) && File.Exists(Path.Combine(root, "dotnet.exe"))) return Path.Combine(root, "dotnet.exe");
            var installed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "dotnet.exe");
            return File.Exists(installed) ? installed : "dotnet.exe";
        }
    }
}
#endif
