#if UNITY_EDITOR_WIN && USATURN_RESONITE_SUPPORT
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;

namespace Usaturn.EditorTools.Resonite
{
    internal static class PuppeteerCompatibility
    {
        internal const string MenuRoot = "Tools/Usaturn Avatar Tools/Resonite/";
        private const string CheckMenu = MenuRoot + "互換性をチェック";
        private const string ApplyMenu = MenuRoot + "Puppeteer 互換修正を適用";
        private const string RestoreMenu = MenuRoot + "Puppeteer を元に戻す";
        private const string Package = "nadena.dev.modular-avatar.resonite";
        private const string Title = "Puppeteer 互換修正（非公式）";
        private const string Backup = "UserSettings/Usaturn/Puppeteer/0.0.49";
        private static bool busy;

        [InitializeOnLoadMethod]
        private static void Register()
        {
            if (Application.isBatchMode) return;
            EditorApplication.delayCall += Diagnose;
            UnityEditor.PackageManager.Events.registeredPackages += changes =>
            {
                if (changes.added.Concat(changes.changedTo).Any(info => info.name == Package))
                    EditorApplication.delayCall += Diagnose;
            };
        }

        private static void Diagnose()
        {
            if (Available()) Execute("check", true);
        }

        private static string HelperPath()
        {
            var info = PackageInfo.FindForAssembly(typeof(PuppeteerCompatibility).Assembly);
            return info == null ? null :
                Path.Combine(info.resolvedPath, "Editor", "Resonite", "ResonitePuppeteerPatcher.bytes");
        }

        [MenuItem(CheckMenu)]
        private static void Check() => Execute("check");

        [MenuItem(ApplyMenu)]
        private static void Apply() => Execute("apply");

        [MenuItem(RestoreMenu)]
        private static void Restore() => Execute("restore");

        [MenuItem(CheckMenu, true)]
        [MenuItem(ApplyMenu, true)]
        [MenuItem(RestoreMenu, true)]
        private static bool Available() => !busy && !EditorApplication.isCompiling &&
            !EditorApplication.isPlayingOrWillChangePlaymode && File.Exists(HelperPath());

        private static bool Building()
        {
            var type = Type.GetType(ResoniteSleeveGravity.ControllerName);
            var controller = type?.GetProperty("Instance")?.GetValue(null);
            return controller != null && type.GetProperty("IsBuilding")?.GetValue(controller) is true;
        }

        private static async void Execute(string action, bool automatic = false)
        {
            if (busy) return;
            busy = true;
            try
            {
                var restore = action == "restore";
                var status = await RunHelper(restore ? "check-restore" : "check");
                if (automatic)
                {
                    if (status == "Ready" || status == "Interrupted" || status == "InvalidBackup" ||
                        status == "AppliedChanged")
                        Debug.LogWarning($"[{Title}] {Describe(status)}\n{CheckMenu}");
                    return;
                }

                if ((action == "apply" && status == "Ready") ||
                    (restore && (status == "Applied" || status == "Interrupted")))
                {
                    var prompt = restore
                        ? $"配布時の DLL と PDB に戻します。\n復元元  {Backup}\n旧版のビルドエラーが再発することがあります。"
                        : $"DLL と PDB を {Backup} に保存して互換修正を適用します。\n公式版の更新前や本ツールの削除前に元に戻してください。";
                    if (!EditorUtility.DisplayDialog(Title,
                        $"このプロジェクトの Packages/{Package}/ResoPuppet~ を変更します。\n\n{prompt}\n\nビルドとパッケージ更新を停止してください。",
                        restore ? "元に戻す" : "適用する", "キャンセル")) return;
                    if (Building() || BuildPipeline.isBuildingPlayer || EditorApplication.isCompiling ||
                        EditorApplication.isPlayingOrWillChangePlaymode)
                        throw new InvalidOperationException("ビルド、コンパイル、再生の終了後に実行してください。");
                    status = await RunHelper(action);
                }
                EditorUtility.DisplayDialog(Title, Describe(status), "閉じる");
            }
            catch (Exception error)
            {
                if (automatic) Debug.LogWarning($"[{Title}] 診断できませんでした。{error.Message}");
                else EditorUtility.DisplayDialog(Title, error.Message, "閉じる");
            }
            finally { busy = false; }
        }

        private static string Describe(string status) => status switch
        {
            "Ready" => "MeshX.AddBlendShape の互換修正が必要です。ビルド前に「Puppeteer 互換修正を適用」を実行してください。",
            "Applied" => $"適用済みです。バックアップは {Backup} にあります。",
            "AppliedChanged" => "適用後に実行環境が変わりました。元に戻して公式版の対応状況を確認してください。",
            "Legacy" => "以前の手動修正を検出しました。二重に適用しません。復元には手動修正時のバックアップを使ってください。",
            "Restored" => "配布時の Puppeteer.dll と Puppeteer.pdb に戻しました。",
            "Original" => "配布時のファイルです。",
            "NotNeeded" => "新しいブレンドシェイプ API を使用しているため、この修正は不要です。",
            "Interrupted" => "DLL と PDB が異なる状態です。「Puppeteer を元に戻す」を実行してください。",
            "InvalidBackup" => $"バックアップを確認できません。{Backup} を確認するか、Resonite support を再インストールしてください。",
            "UnsupportedUnity" => "Unity 2022.3.22f1 以外は未検証です。適用できません。",
            "UnsupportedPackage" => "Resonite support 0.0.49 以外は未検証です。適用できません。",
            "UnsupportedEngine" => "Steam の起動先に対応する Resonite 2026.12.24.1224 が見つかりません。Steam のインストール先とバージョンを確認してください。",
            "UnknownFiles" => "DLL または PDB が配布時のファイルと異なります。変更しません。",
            "Missing" => "プロジェクト直下の Packages に導入した Resonite support のみ対応します。",
            _ => throw new InvalidDataException("診断結果を読み取れません。")
        };

        private static Task<string> RunHelper(string action)
        {
            var root = Directory.GetParent(Application.dataPath).FullName;
            var info = PackageInfo.FindForAssetPath($"Packages/{Package}/package.json");
            if (info == null || !string.Equals(Path.GetFullPath(info.resolvedPath),
                    Path.Combine(root, "Packages", Package), StringComparison.OrdinalIgnoreCase))
                return Task.FromResult("Missing");

            var helper = HelperPath();
            var unity = Application.unityVersion;
            var dotnet = ResoniteSleeveGravity.FindDotnet();
            var engine = action == "check" || action == "apply" ? PuppeteerInstallation.Find() : null;
            return Task.Run(() => RunProcess(dotnet, helper, action, root, engine ?? "-", unity));
        }

        // Keep the helper isolated from project assemblies. Restoration uses only
        // the .NET runtime, even after Steam updates or removes Resonite.
        private static string RunProcess(string dotnet, string helper, params string[] arguments)
        {
            var directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "Usaturn-" + Guid.NewGuid().ToString("N")));
            var executable = Path.Combine(directory.FullName, "Patcher.dll");
            var config = Path.Combine(directory.FullName, "Patcher.runtimeconfig.json");
            try
            {
                File.Copy(helper, executable);
                File.WriteAllText(config, @"{""runtimeOptions"":{""tfm"":""net11.0"",""framework"":{""name"":""Microsoft.NETCore.App"",""version"":""11.0.0""}}}");
                var start = new ProcessStartInfo
                {
                    FileName = dotnet,
                    WorkingDirectory = directory.FullName,
                    CreateNoWindow = true, UseShellExecute = false,
                    RedirectStandardOutput = true, RedirectStandardError = true
                };
                start.ArgumentList.Add(executable);
                foreach (var value in arguments) start.ArgumentList.Add(value);
                using var process = Process.Start(start);
                var output = process.StandardOutput.ReadToEndAsync();
                var errors = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(60000))
                {
                    process.Kill();
                    throw new TimeoutException("処理がタイムアウトしました。互換性を再確認してください。");
                }
                if (process.ExitCode != 0) throw new IOException(errors.GetAwaiter().GetResult().Trim());
                return output.GetAwaiter().GetResult().Trim();
            }
            finally
            {
                File.Delete(executable);
                File.Delete(config);
                directory.Delete();
            }
        }
    }
}
#endif
