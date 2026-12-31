#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace Usaturn.EditorTools.PackageImport
{
    /// <summary>
    /// Unity 2022.3+ Editor utility: paste or drop Windows .unitypackage paths and
    /// import them into the currently open project without per-package confirmation.
    /// </summary>
    public sealed class PasteUnityPackageImporter : EditorWindow
    {
        private const string LastStatusKey = "PasteUnityPackageImporter.LastStatus";
        private const string LastReportKey = "PasteUnityPackageImporter.LastFolderReport";
        private const string LastReportVersionKey = "PasteUnityPackageImporter.LastFolderReportVersion";
        private const int AccurateReportVersion = 2;

        private enum PackageOutcome { None, Completed, Failed, Cancelled }

        [SerializeField] private string inputPaths = "";
        [SerializeField] private Vector2 scrollPosition;

        private static readonly Queue<string> Pending = new Queue<string>();
        private static bool isRunning;
        private static bool reloadLocked;
        private static bool waitingForPackage;
        private static string currentPackagePath;
        private static PasteUnityPackageImporter importWindow;
        private static int totalCount;
        private static int processedCount;
        private static int completedCount;
        private static int failedCount;
        private static int cancelledCount;
        private static int skippedCount;
        private static int exceptionCount;
        private static string status = "待機中";
        private static PackageOutcome pendingOutcome = PackageOutcome.None;
        private static string pendingPackageName;
        private static string pendingErrorMessage;

        // Only paths present in the current package are eligible for the report.
        // We compare their actual file content BEFORE and AFTER importing. Merely
        // appearing in a unitypackage manifest (or an existing Assets folder) does
        // NOT mean that the file changed.
        private static readonly HashSet<string> CurrentRootFolders =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> CurrentRootFiles =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly List<PackageFileBaseline> CurrentBaselines =
            new List<PackageFileBaseline>();
        private static readonly HashSet<string> SelectedPackageItems =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static bool receivedItemsCallback;
        private static int baselineReadErrors;
        private static int postReadErrors;
        private static int changedAssetCount;
        private static string baselineWarning;

        private sealed class PackageFileBaseline
        {
            internal string AssetPath;
            internal FileFingerprint AssetBefore;
            internal FileFingerprint MetaBefore;
        }

        private struct FileFingerprint
        {
            // 0 = absent, 1 = file, 2 = directory, 3 = unreadable
            internal byte Kind;
            internal long Length;
            internal byte[] Hash;

            internal static FileFingerprint Capture(string fullPath)
            {
                var fingerprint = new FileFingerprint();
                try
                {
                    if (Directory.Exists(fullPath))
                    {
                        fingerprint.Kind = 2;
                    }
                    else if (File.Exists(fullPath))
                    {
                        // Compare content rather than only modification time:
                        // Unity may rewrite an identical dependency file during
                        // an import, which must not appear as a changed folder.
                        using (var file = new FileStream(fullPath, FileMode.Open,
                                   FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                        using (var sha = SHA256.Create())
                        {
                            fingerprint.Kind = 1;
                            fingerprint.Length = file.Length;
                            fingerprint.Hash = sha.ComputeHash(file);
                        }
                    }
                }
                catch (Exception ex)
                {
                    fingerprint.Kind = 3;
                    Debug.LogWarning("[PackagePasteImporter] Cannot read asset for change detection: " +
                                     fullPath + " (" + ex.Message + ")");
                }
                return fingerprint;
            }

            internal bool IsChangeTo(FileFingerprint newer)
            {
                // A missing or unreadable result is not positive evidence of import.
                if (Kind == 3 || newer.Kind == 3 || newer.Kind == 0)
                    return false;
                if (Kind != newer.Kind)
                    return true;
                if (newer.Kind == 2 || newer.Kind == 0)
                    return false; // Existing directory timestamps are irrelevant.
                if (Length != newer.Length)
                    return true;
                if (Hash == null || newer.Hash == null || Hash.Length != newer.Hash.Length)
                    return false;
                for (int i = 0; i < Hash.Length; i++)
                    if (Hash[i] != newer.Hash[i])
                        return true;
                return false;
            }
        }

        private static readonly List<string> packageReports = new List<string>();

        [MenuItem("Tools/usaturn/UnityPackage/パス貼り付け一括インポート %#u")]
        public static void OpenWindow()
        {
            var window = GetWindow<PasteUnityPackageImporter>();
            window.titleContent = new GUIContent("UnityPackage 一括インポート");
            window.minSize = new Vector2(560f, 350f);
            window.Show();
        }

        [MenuItem("Tools/usaturn/UnityPackage/前回のインポート結果を表示")]
        public static void ShowLastReport()
        {
            // A utility window floats in front of the Unity Editor. This makes the
            // result visible immediately rather than opening it as a hidden tab.
            var window = GetWindow<PasteUnityPackageImportReportWindow>(
                true, "UnityPackage インポート結果", true);
            window.titleContent = new GUIContent("UnityPackage インポート結果");
            window.minSize = new Vector2(550f, 280f);
            window.Focus();
        }

        internal static string GetLastReport()
        {
            return SessionState.GetString(
                LastReportKey, "まだ一括インポートの結果はありません。");
        }

        internal static bool IsLastReportAccurate()
        {
            return SessionState.GetInt(LastReportVersionKey, 0) == AccurateReportVersion;
        }

        private void OnEnable()
        {
            if (!isRunning)
                status = SessionState.GetString(LastStatusKey, "待機中");
        }

        private void OnInspectorUpdate()
        {
            if (isRunning)
                Repaint();
        }

        private void OnGUI()
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("インポートするファイル", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                ".unitypackage を枠内にドロップするか、フルパスを1行ずつ貼り付けてください。",
                MessageType.Info);

            scrollPosition = EditorGUILayout.BeginScrollView(
                scrollPosition, GUILayout.MinHeight(170f), GUILayout.ExpandHeight(true));

            // Use an explicit rect so drag events are handled before the text field.
            // The outer scroll view lets users inspect large pasted/dropped lists.
            float estimatedWidth = Mathf.Max(240f, position.width - 55f);
            float contentHeight = EditorStyles.textArea.CalcHeight(
                new GUIContent(inputPaths + "\n"), estimatedWidth);
            float textAreaHeight = Mathf.Max(170f, contentHeight + 8f);
            Rect textAreaRect = EditorGUILayout.GetControlRect(
                false, textAreaHeight, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));

            HandlePackageDrop(textAreaRect);
            GUI.SetNextControlName("UnityPackagePathTextArea");
            inputPaths = EditorGUI.TextArea(textAreaRect, inputPaths);
            EditorGUILayout.EndScrollView();

            EditorGUILayout.BeginHorizontal();
            using (new EditorGUI.DisabledScope(isRunning))
            {
                if (GUILayout.Button("クリップボードから追加", GUILayout.Height(28f)))
                    AppendClipboard();

                if (GUILayout.Button("入力をクリア", GUILayout.Width(110f), GUILayout.Height(28f)))
                    ClearInput();
            }
            EditorGUILayout.EndHorizontal();

            var paths = ParsePaths(inputPaths);
            EditorToolsRelease.DrawFooter("入力されたパス: " + paths.Count + " 件", EditorStyles.label);

            using (new EditorGUI.DisabledScope(isRunning || paths.Count == 0))
            {
                if (GUILayout.Button("確認なしで全件インポート", GUILayout.Height(38f)))
                    BeginImport(paths);
            }

            EditorGUILayout.HelpBox(status, MessageType.None);
            EditorGUILayout.LabelField(
                "ドロップ時はパスを追記するだけです。インポートはボタン操作で開始します。" +
                "既存ファイルは上書きされる場合があります。Unity/外部アセット側の独自ダイアログまでは抑止しません。",
                EditorStyles.wordWrappedMiniLabel);
        }

        private void ClearInput()
        {
            // IMGUI's active TextArea can keep its own editing buffer. End editing
            // before replacing the bound value, otherwise old text may reappear.
            GUI.FocusControl(null);
            GUIUtility.keyboardControl = 0;
            inputPaths = string.Empty;
            scrollPosition = Vector2.zero;
            GUI.changed = true;
            Repaint();
        }

        private void HandlePackageDrop(Rect dropArea)
        {
            Event currentEvent = Event.current;
            if (currentEvent.type != EventType.DragUpdated &&
                currentEvent.type != EventType.DragPerform)
                return;

            if (!dropArea.Contains(currentEvent.mousePosition))
                return;

            if (isRunning)
            {
                DragAndDrop.visualMode = DragAndDropVisualMode.Rejected;
                currentEvent.Use();
                return;
            }

            // DragAndDrop.paths contains Explorer file paths. Unity Project assets
            // may instead require objectReferences as a fallback.
            List<string> droppedPaths = GetDroppedPackagePaths();
            DragAndDrop.visualMode = droppedPaths.Count > 0
                ? DragAndDropVisualMode.Copy
                : DragAndDropVisualMode.Rejected;

            if (currentEvent.type == EventType.DragPerform)
            {
                if (droppedPaths.Count > 0)
                {
                    DragAndDrop.AcceptDrag();
                    AppendPaths(droppedPaths);
                    status = "ドラッグ＆ドロップ: " + droppedPaths.Count + " 件のパスを追加しました。";
                    Debug.Log("[PackagePasteImporter] Dropped " + droppedPaths.Count + " .unitypackage path(s).");
                    Repaint();
                }
                else
                {
                    status = "追加できませんでした。.unitypackage ファイルをドロップしてください。";
                }
            }

            currentEvent.Use();
        }

        private static List<string> GetDroppedPackagePaths()
        {
            var paths = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string projectRoot = Directory.GetParent(Application.dataPath).FullName;

            string[] droppedPaths = DragAndDrop.paths;
            foreach (string rawPath in droppedPaths)
                AddDroppedPath(rawPath, projectRoot, seen, paths);

            // Usually DragAndDrop.paths is populated even for Project-window files.
            // Fall back to objectReferences if Unity provides no file paths.
            if (droppedPaths.Length == 0)
            {
                foreach (UnityEngine.Object asset in DragAndDrop.objectReferences)
                {
                    if (asset == null)
                        continue;

                    AddDroppedPath(AssetDatabase.GetAssetPath(asset), projectRoot, seen, paths);
                }
            }

            return paths;
        }

        private static void AddDroppedPath(
            string rawPath, string projectRoot, HashSet<string> seen, List<string> result)
        {
            if (string.IsNullOrWhiteSpace(rawPath))
                return;

            try
            {
                // Ignore files other than .unitypackage. Existing-file validation
                // is deferred until importing to avoid I/O during drag updates.
                string candidate = rawPath.Trim().Trim('"');
                if (!string.Equals(Path.GetExtension(candidate), ".unitypackage",
                                   StringComparison.OrdinalIgnoreCase))
                    return;

                string absolutePath = Path.IsPathRooted(candidate)
                    ? Path.GetFullPath(candidate)
                    : Path.GetFullPath(Path.Combine(projectRoot, candidate));

                if (seen.Add(absolutePath))
                    result.Add(absolutePath);
            }
            catch (ArgumentException)
            {
                // An invalid path should not break the whole drop operation.
            }
            catch (NotSupportedException)
            {
                // An invalid path should not break the whole drop operation.
            }
        }

        private void AppendPaths(List<string> paths)
        {
            // Quote each path so spaces are preserved and the existing parser can
            // process it exactly like Explorer's "Copy as path" output.
            var lines = new List<string>(paths.Count);
            foreach (string path in paths)
                lines.Add("\"" + path + "\"");

            AppendText(string.Join("\n", lines.ToArray()));
        }

        private void AppendClipboard()
        {
            AppendText(EditorGUIUtility.systemCopyBuffer);
        }

        private void AppendText(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return;

            if (!string.IsNullOrWhiteSpace(inputPaths))
                inputPaths = inputPaths.TrimEnd('\r', '\n') + "\n" + text;
            else
                inputPaths = text;
        }

        private static List<string> ParsePaths(string text)
        {
            var paths = new List<string>();
            if (string.IsNullOrWhiteSpace(text))
                return paths;

            foreach (var line in text.Split(new[] { '\r', '\n' },
                                          StringSplitOptions.RemoveEmptyEntries))
            {
                var value = line.Trim();
                if (value.Length == 0)
                    continue;

                // Also accept several Explorer-style quoted paths on a single line:
                // "C:\\one file.unitypackage" "D:\\another file.unitypackage"
                var quoted = Regex.Matches(value, "\"([^\"]+)\"");
                if (quoted.Count > 0 &&
                    Regex.Replace(value, "\"[^\"]+\"", "").Trim().Length == 0)
                {
                    foreach (Match match in quoted)
                        paths.Add(match.Groups[1].Value);
                    continue;
                }

                if (value.Length >= 2 && value[0] == '"' && value[value.Length - 1] == '"')
                    value = value.Substring(1, value.Length - 2);

                if (value.Length > 0)
                    paths.Add(value);
            }

            // Keep input order and intentional duplicate entries as provided.
            return paths;
        }

        private void BeginImport(List<string> paths)
        {
            if (isRunning || paths.Count == 0)
                return;

            // Discard a stale pending auto-popup from any previous batch.
            PasteUnityPackageImportReportPopup.CancelPending();
            Pending.Clear();
            foreach (string path in paths)
                Pending.Enqueue(path);

            totalCount = paths.Count;
            processedCount = 0;
            completedCount = 0;
            failedCount = 0;
            cancelledCount = 0;
            skippedCount = 0;
            exceptionCount = 0;
            packageReports.Clear();
            CurrentRootFolders.Clear();
            CurrentRootFiles.Clear();
            CurrentBaselines.Clear();
            SelectedPackageItems.Clear();
            receivedItemsCallback = false;
            baselineReadErrors = 0;
            postReadErrors = 0;
            changedAssetCount = 0;
            baselineWarning = null;
            pendingOutcome = PackageOutcome.None;
            pendingPackageName = null;
            pendingErrorMessage = null;
            waitingForPackage = false;
            currentPackagePath = null;
            importWindow = this;

            try
            {
                // Keep imported scripts from reloading this editor tool mid-batch.
                // We unlock after the final import completion event, never merely
                // after the ImportPackage method returns (it can be asynchronous).
                EditorApplication.LockReloadAssemblies();
                reloadLocked = true;

                AssetDatabase.onImportPackageItemsCompleted += OnPackageItemsCompleted;
                AssetDatabase.importPackageCompleted += OnPackageCompleted;
                AssetDatabase.importPackageFailed += OnPackageFailed;
                AssetDatabase.importPackageCancelled += OnPackageCancelled;

                isRunning = true;
                status = "処理開始: " + totalCount + " 件";
                EditorApplication.update += ImportNext;
                Debug.Log("[PackagePasteImporter] Started: " + totalCount + " package path(s).");
            }
            catch (Exception ex)
            {
                Debug.LogError("[PackagePasteImporter] Could not start batch import: " + ex);
                exceptionCount++;
                FinishImport(false);
            }
        }

        private static void ImportNext()
        {
            if (!isRunning)
                return;

            // Wait one Editor update after Unity's completion/failure/cancellation
            // callback so the imported files have settled before comparison.
            if (pendingOutcome != PackageOutcome.None)
            {
                FinalizeCurrentPackage();
                return;
            }

            if (waitingForPackage)
                return;

            // Only advance after the previous package has raised a completion,
            // failure or cancellation callback.
            if (Pending.Count == 0)
            {
                FinishImport(true);
                return;
            }

            string path = Pending.Dequeue();
            processedCount++;
            status = "処理中: " + processedCount + "/" + totalCount + "  " + Path.GetFileName(path);

            try
            {
                if (!string.Equals(Path.GetExtension(path), ".unitypackage",
                                   StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
                {
                    skippedCount++;
                    Debug.LogWarning("[PackagePasteImporter] Skipped (not a .unitypackage or file not found): " + path);
                    AddPackageReport(path, "スキップ", null);
                    return;
                }

                CurrentRootFolders.Clear();
                CurrentRootFiles.Clear();
                CaptureBaselineForPackage(path);
                pendingOutcome = PackageOutcome.None;
                pendingPackageName = null;
                pendingErrorMessage = null;
                waitingForPackage = true;
                currentPackagePath = path;
                // False skips Unity's standard package asset-selection dialog.
                // Completion is reported by importPackageCompleted/Failed/Cancelled.
                AssetDatabase.ImportPackage(path, false);
                Debug.Log("[PackagePasteImporter] ImportPackage requested: " + path);
            }
            catch (Exception ex)
            {
                // On some failures ImportPackage throws before raising an event.
                // If a callback was already delivered, do not count twice.
                if (waitingForPackage && pendingOutcome == PackageOutcome.None)
                {
                    failedCount++;
                    AddPackageReport(path, "例外により失敗", ex.Message);
                    CompleteCurrentPackage();
                }
                exceptionCount++;
                Debug.LogError("[PackagePasteImporter] Error processing: " + path + "\n" + ex);
            }
        }

        private static void OnPackageItemsCompleted(string[] selectedPaths)
        {
            if (!isRunning || !waitingForPackage)
                return;
            receivedItemsCallback = true;
            if (selectedPaths == null)
                return;
            foreach (string raw in selectedPaths)
            {
                if (!string.IsNullOrEmpty(raw))
                    SelectedPackageItems.Add(raw.Replace('\\', '/'));
            }
        }

        private static void OnPackageCompleted(string packageName)
        {
            if (!isRunning || !waitingForPackage || pendingOutcome != PackageOutcome.None)
                return;

            pendingPackageName = packageName;
            pendingOutcome = PackageOutcome.Completed;
        }

        private static void OnPackageFailed(string packageName, string errorMessage)
        {
            if (!isRunning || !waitingForPackage || pendingOutcome != PackageOutcome.None)
                return;

            pendingPackageName = packageName;
            pendingErrorMessage = errorMessage;
            pendingOutcome = PackageOutcome.Failed;
        }

        private static void OnPackageCancelled(string packageName)
        {
            if (!isRunning || !waitingForPackage || pendingOutcome != PackageOutcome.None)
                return;

            pendingPackageName = packageName;
            pendingOutcome = PackageOutcome.Cancelled;
        }

        private static void FinalizeCurrentPackage()
        {
            string path = currentPackagePath;
            string label = string.IsNullOrEmpty(pendingPackageName)
                ? Path.GetFileName(path) : pendingPackageName;

            switch (pendingOutcome)
            {
                case PackageOutcome.Completed:
                    completedCount++;
                    // Report only files whose bytes or existence actually changed.
                    // Folder existence and archive pathname entries alone are not evidence.
                    DetectChangedPackageAssets();
                    status = "インポート完了: " + processedCount + "/" + totalCount + "  " + label;
                    AddPackageReport(path, "成功", null);
                    break;
                case PackageOutcome.Failed:
                    failedCount++;
                    status = "インポート失敗: " + label;
                    AddPackageReport(path, "失敗", pendingErrorMessage);
                    Debug.LogError("[PackagePasteImporter] Failed: " + path + " (" + label + "): " + pendingErrorMessage);
                    break;
                case PackageOutcome.Cancelled:
                    cancelledCount++;
                    status = "インポート中止: " + label;
                    AddPackageReport(path, "中止", null);
                    Debug.LogWarning("[PackagePasteImporter] Cancelled: " + path + " (" + label + ")");
                    break;
            }

            CompleteCurrentPackage();
        }

        private static void CaptureBaselineForPackage(string packagePath)
        {
            CurrentBaselines.Clear();
            SelectedPackageItems.Clear();
            receivedItemsCallback = false;
            baselineWarning = null;
            baselineReadErrors = 0;
            postReadErrors = 0;
            changedAssetCount = 0;

            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                PasteUnityPackageManifestReader.CollectAssetPaths(packagePath, paths);
                foreach (string assetPath in paths)
                {
                    string relative = assetPath.Substring("Assets/".Length);
                    string diskPath = Path.Combine(Application.dataPath,
                        relative.Replace('/', Path.DirectorySeparatorChar));
                    var assetState = FileFingerprint.Capture(diskPath);
                    var metaState = FileFingerprint.Capture(diskPath + ".meta");
                    if (assetState.Kind == 3 || metaState.Kind == 3)
                        baselineReadErrors++;

                    CurrentBaselines.Add(new PackageFileBaseline {
                        AssetPath = assetPath,
                        AssetBefore = assetState,
                        MetaBefore = metaState
                    });
                }
                if (CurrentBaselines.Count == 0)
                    baselineWarning = "パッケージ内のAssetsパスを読み取れず、更新先を判定できません";
                Debug.Log("[PackagePasteImporter] Package candidate paths: " +
                          CurrentBaselines.Count + " (change detection baseline)");
            }
            catch (Exception ex)
            {
                // Import itself must remain available, even if reporting fails.
                CurrentBaselines.Clear();
                baselineWarning = "パッケージ内パスの解析に失敗し、更新先を判定できません: " + ex.Message;
                Debug.LogWarning("[PackagePasteImporter] " + baselineWarning + " (" + packagePath + ")");
            }
        }

        private static void DetectChangedPackageAssets()
        {
            CurrentRootFolders.Clear();
            CurrentRootFiles.Clear();
            changedAssetCount = 0;
            postReadErrors = 0;
            var changedPathSamples = new List<string>();

            foreach (var item in CurrentBaselines)
            {
                string relative = item.AssetPath.Substring("Assets/".Length);
                string diskPath = Path.Combine(Application.dataPath,
                    relative.Replace('/', Path.DirectorySeparatorChar));
                FileFingerprint assetAfter = FileFingerprint.Capture(diskPath);
                FileFingerprint metaAfter = FileFingerprint.Capture(diskPath + ".meta");
                if (assetAfter.Kind == 3 || metaAfter.Kind == 3)
                    postReadErrors++;

                bool changed = item.AssetBefore.IsChangeTo(assetAfter) ||
                               item.MetaBefore.IsChangeTo(metaAfter);
                if (!changed)
                    continue;

                changedAssetCount++;
                if (changedPathSamples.Count < 30)
                    changedPathSamples.Add(item.AssetPath);
                int firstSlash = relative.IndexOf('/');
                if (firstSlash > 0)
                {
                    string root = relative.Substring(0, firstSlash);
                    if (AssetDatabase.IsValidFolder("Assets/" + root))
                        CurrentRootFolders.Add(root);
                }
                else if (firstSlash < 0)
                {
                    if (AssetDatabase.IsValidFolder(item.AssetPath))
                        CurrentRootFolders.Add(relative);
                    else if (File.Exists(diskPath))
                        CurrentRootFiles.Add(relative);
                }
            }

            Debug.Log("[PackagePasteImporter] Verified changed assets: " + changedAssetCount +
                      ", changed root folders: " + CurrentRootFolders.Count +
                      ", Unity selected-item callback: " +
                      (receivedItemsCallback ? SelectedPackageItems.Count.ToString() : "not received"));
            if (changedPathSamples.Count > 0)
                Debug.Log("[PackagePasteImporter] Changed path samples (max 30):\n" +
                          string.Join("\n", changedPathSamples.ToArray()));
        }

        private static void AddPackageReport(string path, string result, string details)
        {
            var lines = new List<string>();
            lines.Add("[" + processedCount + "/" + totalCount + "] " + Path.GetFileName(path) + " — " + result);
            lines.Add("  ファイル: " + path);
            lines.Add("  Assets直下の対象フォルダ:");

            var folders = new List<string>(CurrentRootFolders);
            folders.Sort(StringComparer.OrdinalIgnoreCase);
            if (folders.Count > 0)
            {
                foreach (string name in folders)
                    lines.Add("    - Assets/" + name);
            }
            if (CurrentRootFiles.Count > 0)
                lines.Add("    - Assets"); // Root-level file(s) were modified.
            if (folders.Count == 0 && CurrentRootFiles.Count == 0)
                lines.Add("    (追加・更新を確認できたファイルなし)");

            if (CurrentRootFiles.Count > 0)
                lines.Add("  Assets直下の更新ファイル: " + CurrentRootFiles.Count + " 件");
            if (changedAssetCount > 0)
                lines.Add("  変更を確認したアセット: " + changedAssetCount + " 件");
            if (!string.IsNullOrEmpty(baselineWarning))
                lines.Add("  判定上の注意: " + baselineWarning);
            if (baselineReadErrors + postReadErrors > 0)
                lines.Add("  判定上の注意: 読み取れないファイル " +
                          (baselineReadErrors + postReadErrors) + " 件（判定対象外）");
            if (!string.IsNullOrEmpty(details))
                lines.Add("  詳細: " + details);

            string report = string.Join("\n", lines.ToArray());
            packageReports.Add(report);
            Debug.Log("[PackagePasteImporter] パッケージ別インポート結果\n" + report);
        }

        private static void CompleteCurrentPackage()
        {
            currentPackagePath = null;
            pendingPackageName = null;
            pendingErrorMessage = null;
            pendingOutcome = PackageOutcome.None;
            waitingForPackage = false;
            CurrentRootFolders.Clear();
            CurrentRootFiles.Clear();
            CurrentBaselines.Clear();
            SelectedPackageItems.Clear();
            receivedItemsCallback = false;
            if (importWindow != null)
                importWindow.Repaint();
            // ImportNext runs on the next EditorApplication.update, not recursively
            // from inside Unity's package import callback.
        }

        private static void FinishImport(bool closeWindow)
        {
            EditorApplication.update -= ImportNext;
            AssetDatabase.onImportPackageItemsCompleted -= OnPackageItemsCompleted;
            AssetDatabase.importPackageCompleted -= OnPackageCompleted;
            AssetDatabase.importPackageFailed -= OnPackageFailed;
            AssetDatabase.importPackageCancelled -= OnPackageCancelled;
            isRunning = false;
            waitingForPackage = false;
            currentPackagePath = null;

            status = "処理終了: " + totalCount + " 件 / 成功 " + completedCount +
                     " 件 / 失敗 " + failedCount + " 件 / 中止 " + cancelledCount +
                     " 件 / スキップ " + skippedCount + " 件 / 例外 " + exceptionCount + " 件";
            SessionState.SetString(LastStatusKey, status);
            string report = status + "\n\n" + string.Join("\n\n", packageReports.ToArray());
            SessionState.SetString(LastReportKey, report);
            SessionState.SetInt(LastReportVersionKey, AccurateReportVersion);
            Debug.Log("[PackagePasteImporter] インポート結果まとめ (Tools > usaturn > UnityPackage > 前回のインポート結果を表示 でも確認できます)\n" + report);

            // Queue the report popup after saving the report. Unlocking may
            // immediately trigger a domain reload, so persist the pending request
            // in SessionState and open only when compilation/importing has settled.
            if (closeWindow)
                PasteUnityPackageImportReportPopup.Schedule();

            // Close BEFORE unlocking, because the unlock can trigger a domain
            // reload (for example, if the imported packages contain scripts).
            try
            {
                if (closeWindow && importWindow != null)
                {
                    importWindow.inputPaths = string.Empty;
                    importWindow.scrollPosition = Vector2.zero;
                    importWindow.Close();
                }
            }
            finally
            {
                importWindow = null;
                try
                {
                    if (reloadLocked)
                        EditorApplication.UnlockReloadAssemblies();
                }
                finally
                {
                    reloadLocked = false;
                    Pending.Clear();
                    CurrentRootFolders.Clear();
                    CurrentRootFiles.Clear();
                    CurrentBaselines.Clear();
                    SelectedPackageItems.Clear();
                    pendingOutcome = PackageOutcome.None;
                    packageReports.Clear();
                }
            }
        }
    }

    internal sealed class PasteUnityPackageImportReportWindow : EditorWindow
    {
        // These are the lines generated by AddPackageReport(). Keeping the report
        // as SessionState text preserves the existing popup/recompile behavior.
        private const string FolderLinePrefix = "    - Assets/";
        private Vector2 scroll;
        private string navigationMessage;

        private void OnGUI()
        {
            EditorGUILayout.LabelField("前回のUnityPackage一括インポート結果", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "各パッケージで実際に追加・内容変更されたファイルから、Assets直下のフォルダを表示します。" +
                " 『Projectで開く』でUnityのProjectウィンドウへ移動できます。",
                MessageType.Info);
            if (!PasteUnityPackageImporter.IsLastReportAccurate())
                EditorGUILayout.HelpBox(
                    "このレポートは旧バージョンの検出結果です。パッケージ内の未変更フォルダが" +
                    "含まれている可能性があります。正確な結果には修正版での再インポートが必要です。",
                    MessageType.Warning);

            string report = PasteUnityPackageImporter.GetLastReport();
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("結果をクリップボードにコピー", GUILayout.Height(28f)))
                EditorGUIUtility.systemCopyBuffer = report;
            EditorGUILayout.EndHorizontal();

            if (!string.IsNullOrEmpty(navigationMessage))
                EditorGUILayout.HelpBox(navigationMessage, MessageType.Warning);

            scroll = EditorGUILayout.BeginScrollView(scroll);
            foreach (string line in report.Replace("\r\n", "\n").Split('\n'))
            {
                string folderPath;
                if (TryGetReportFolderPath(line, out folderPath))
                {
                    DrawFolderRow(folderPath);
                }
                else if (string.IsNullOrWhiteSpace(line))
                {
                    EditorGUILayout.Space(7f);
                }
                else if (line.StartsWith("[", StringComparison.Ordinal) ||
                         line.StartsWith("処理終了:", StringComparison.Ordinal))
                {
                    EditorGUILayout.LabelField(line, EditorStyles.boldLabel);
                }
                else
                {
                    EditorGUILayout.LabelField(line, EditorStyles.wordWrappedLabel);
                }
            }
            EditorGUILayout.EndScrollView();

            EditorGUILayout.Space();
            bool closeRequested = GUILayout.Button("閉じる", GUILayout.Height(28f));
            EditorToolsRelease.DrawFooter();
            if (closeRequested)
                Close();
        }

        private static bool TryGetReportFolderPath(string line, out string assetPath)
        {
            assetPath = null;
            if (line == "    - Assets")
            {
                assetPath = "Assets";
                return true;
            }
            if (!line.StartsWith(FolderLinePrefix, StringComparison.Ordinal))
                return false;

            // The report lists ONLY folders directly under Assets. Do not treat
            // arbitrary text in a failed package's error message as an asset path.
            string path = line.Substring("    - ".Length).Trim();
            if (path.Length <= "Assets/".Length ||
                path.IndexOf('/', "Assets/".Length) >= 0 ||
                path.IndexOf('\\') >= 0)
                return false;

            assetPath = path;
            return true;
        }

        private void DrawFolderRow(string assetPath)
        {
            bool exists = AssetDatabase.IsValidFolder(assetPath);
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField(
                exists ? "  " + assetPath : "  " + assetPath + "（現在は存在しません）",
                EditorStyles.wordWrappedLabel, GUILayout.ExpandWidth(true));

            using (new EditorGUI.DisabledScope(!exists))
            {
                if (GUILayout.Button(
                        new GUIContent("Projectで開く", "UnityのProjectウィンドウで " + assetPath + " を開く"),
                        GUILayout.Width(116f), GUILayout.Height(23f)))
                {
                    // Defer window focus/navigation until after this IMGUI event.
                    // The report popup remains available for further navigation.
                    string selectedPath = assetPath;
                    EditorApplication.delayCall += () => OpenFolderInProject(selectedPath);
                }
            }
            EditorGUILayout.EndHorizontal();
        }

        private void OpenFolderInProject(string assetPath)
        {
            if (!AssetDatabase.IsValidFolder(assetPath))
            {
                navigationMessage = "フォルダが見つかりません: " + assetPath;
                Repaint();
                return;
            }

            UnityEngine.Object folder = AssetDatabase.LoadMainAssetAtPath(assetPath);
            if (folder == null)
            {
                navigationMessage = "フォルダアセットを読み込めません: " + assetPath;
                Repaint();
                return;
            }

            try
            {
                EditorUtility.FocusProjectWindow();
                Selection.activeObject = folder;

                // AssetDatabase.OpenAsset can launch an external application and
                // is not the right API for Project-folder navigation. Attempt to
                // display the folder contents in Unity's ProjectBrowser instead.
                bool opened = false;
                try
                {
                    opened = TryShowFolderContents(folder);
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("[PackagePasteImporter] ProjectBrowser navigation failed: " + ex);
                }

                if (!opened)
                {
                    EditorGUIUtility.PingObject(folder);
                    navigationMessage = "フォルダはProjectウィンドウで選択しました。" +
                                        " 開かない場合はダブルクリックしてください: " + assetPath;
                }
                else
                {
                    navigationMessage = null;
                }
            }
            catch (Exception ex)
            {
                navigationMessage = "Projectウィンドウへ移動できませんでした: " + assetPath;
                Debug.LogError("[PackagePasteImporter] Could not open Project folder: " + assetPath + "\n" + ex);
            }
            Repaint();
        }

        private static bool TryShowFolderContents(UnityEngine.Object folder)
        {
            Type browserType = typeof(Editor).Assembly.GetType("UnityEditor.ProjectBrowser");
            if (browserType == null)
                return false;

            MethodInfo showMethod = browserType.GetMethod(
                "ShowFolderContents", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public,
                null, new[] { typeof(int), typeof(bool) }, null);
            if (showMethod == null)
                return false;

            EditorWindow projectBrowser = EditorWindow.focusedWindow;
            if (projectBrowser == null || !browserType.IsInstanceOfType(projectBrowser))
                projectBrowser = EditorWindow.GetWindow(browserType);
            if (projectBrowser == null)
                return false;

            showMethod.Invoke(projectBrowser, new object[] { folder.GetInstanceID(), true });
            return true;
        }
    }

    /// <summary>
    /// Reads pathname entries from the original .unitypackage (gzip-compressed tar).
    /// All package assets are candidates for before/after file hashing, but ONLY
    /// those with verified content changes will appear in the import report.
    /// The archive is never extracted or written to the Unity project by this reader.
    /// </summary>
    internal static class PasteUnityPackageManifestReader
    {
        private const int TarBlockSize = 512;
        private const int MaxPathnameBytes = 16384;

        internal static void CollectAssetPaths(
            string packagePath, HashSet<string> assetPaths)
        {
            var header = new byte[TarBlockSize];
            var scratch = new byte[64 * 1024];
            using (var file = new FileStream(packagePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var gzip = new GZipStream(file, CompressionMode.Decompress))
            {
                while (ReadHeader(gzip, header))
                {
                    if (IsZeroHeader(header))
                        break;

                    string name = ReadAsciiField(header, 0, 100);
                    string prefix = ReadAsciiField(header, 345, 155);
                    if (prefix.Length != 0)
                        name = prefix + "/" + name;

                    long size = ReadOctalSize(header);
                    if (size < 0)
                        throw new InvalidDataException("Negative tar entry size.");

                    // The pathname file lives in each asset's GUID directory.
                    // There is no need to decompress the asset into memory.
                    string tarPath = name.Replace('\\', '/');
                    bool isPathname = tarPath.EndsWith("/pathname", StringComparison.Ordinal) &&
                        (header[156] == 0 || header[156] == (byte)'0');
                    if (isPathname)
                    {
                        int textLength = (int)Math.Min(size, MaxPathnameBytes);
                        var buffer = new byte[textLength];
                        ReadFully(gzip, buffer, textLength);
                        SkipFully(gzip, size - textLength, scratch);
                        if (size <= MaxPathnameBytes)
                        {
                            string content = Encoding.UTF8.GetString(buffer).TrimStart('\uFEFF');
                            int endOfLine = content.IndexOfAny(new[] { '\r', '\n', '\0' });
                            string path = (endOfLine >= 0 ? content.Substring(0, endOfLine) : content).Trim();
                            AddAssetPath(path, assetPaths);
                        }
                    }
                    else
                    {
                        SkipFully(gzip, size, scratch);
                    }

                    long padding = (TarBlockSize - (size % TarBlockSize)) % TarBlockSize;
                    SkipFully(gzip, padding, scratch);
                }
            }
        }

        private static void AddAssetPath(string raw, HashSet<string> result)
        {
            string path = raw.Replace('\\', '/').TrimEnd('/');
            if (!path.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase))
                return;

            string relative = path.Substring("Assets/".Length);
            if (relative.Length == 0)
                return;
            string[] parts = relative.Split('/');
            foreach (string part in parts)
            {
                if (string.IsNullOrEmpty(part) || part == "." || part == ".." ||
                    part.IndexOfAny(new[] { ':', '<', '>', '"', '|', '?', '*' }) >= 0)
                    return;
            }
            result.Add("Assets/" + relative);
        }

        private static bool ReadHeader(Stream stream, byte[] header)
        {
            int done = 0;
            while (done < TarBlockSize)
            {
                int read = stream.Read(header, done, TarBlockSize - done);
                if (read == 0)
                {
                    if (done == 0)
                        return false;
                    throw new EndOfStreamException("Truncated tar header.");
                }
                done += read;
            }
            return true;
        }

        private static bool IsZeroHeader(byte[] header)
        {
            foreach (byte value in header)
            {
                if (value != 0)
                    return false;
            }
            return true;
        }

        private static string ReadAsciiField(byte[] header, int offset, int length)
        {
            int count = 0;
            while (count < length && header[offset + count] != 0)
                count++;
            return Encoding.ASCII.GetString(header, offset, count).Trim();
        }

        private static long ReadOctalSize(byte[] header)
        {
            // POSIX tar size field: 12 ASCII bytes, padded with spaces / NUL.
            // Unity exports normal octal tar entries for .unitypackage files.
            long size = 0;
            bool seenDigit = false;
            for (int i = 124; i < 136; i++)
            {
                byte c = header[i];
                if (c == 0 || c == (byte)' ')
                {
                    if (seenDigit)
                        break;
                    continue;
                }
                if (c < (byte)'0' || c > (byte)'7')
                    throw new InvalidDataException("Unrecognized tar size encoding.");
                checked { size = size * 8 + (c - (byte)'0'); }
                seenDigit = true;
            }
            return size;
        }

        private static void ReadFully(Stream stream, byte[] buffer, int byteCount)
        {
            int count = 0;
            while (count < byteCount)
            {
                int got = stream.Read(buffer, count, byteCount - count);
                if (got <= 0)
                    throw new EndOfStreamException("Unexpected end of unitypackage archive.");
                count += got;
            }
        }

        private static void SkipFully(Stream stream, long bytes, byte[] buffer)
        {
            while (bytes > 0)
            {
                int amount = (int)Math.Min(bytes, buffer.Length);
                int got = stream.Read(buffer, 0, amount);
                if (got <= 0)
                    throw new EndOfStreamException("Unexpected end of unitypackage archive.");
                bytes -= got;
            }
        }
    }

    /// <summary>
    /// Opens the completed batch report automatically, including across script
    /// recompilation caused by imported packages. The pending flag survives domain
    /// reloads during the current Unity Editor session.
    /// </summary>
    [InitializeOnLoad]
    internal static class PasteUnityPackageImportReportPopup
    {
        private const string PendingKey = "PasteUnityPackageImporter.AutoPopupPending";

        static PasteUnityPackageImportReportPopup()
        {
            if (SessionState.GetBool(PendingKey, false))
                Subscribe();
        }

        internal static void Schedule()
        {
            SessionState.SetBool(PendingKey, true);
            Subscribe();
        }

        internal static void CancelPending()
        {
            SessionState.SetBool(PendingKey, false);
            EditorApplication.update -= CheckReady;
            EditorApplication.delayCall -= OpenPopup;
        }

        private static void Subscribe()
        {
            EditorApplication.update -= CheckReady;
            EditorApplication.update += CheckReady;
        }

        private static void CheckReady()
        {
            if (!SessionState.GetBool(PendingKey, false))
            {
                EditorApplication.update -= CheckReady;
                return;
            }

            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
                return;

            // GUI/window operations should run outside the import update callback.
            EditorApplication.update -= CheckReady;
            EditorApplication.delayCall -= OpenPopup;
            EditorApplication.delayCall += OpenPopup;
        }

        private static void OpenPopup()
        {
            if (!SessionState.GetBool(PendingKey, false))
                return;

            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                Subscribe();
                return;
            }

            try
            {
                PasteUnityPackageImporter.ShowLastReport();
                SessionState.SetBool(PendingKey, false);
            }
            catch (Exception ex)
            {
                SessionState.SetBool(PendingKey, false);
                Debug.LogError("[PackagePasteImporter] Could not show result window: " + ex);
            }
        }
    }
}
#endif
