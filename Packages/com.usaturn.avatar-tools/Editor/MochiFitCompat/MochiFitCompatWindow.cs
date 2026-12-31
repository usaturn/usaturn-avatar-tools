using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace Usaturn.EditorTools.MochiFitCompat
{
    /// <summary>
    /// もちふぃった～で衣装を変換する前に、変換元／変換先アバターの体型差から成功しやすさの目安を表示する。
    /// </summary>
    public class MochiFitCompatWindow : EditorWindow
    {
        private enum Tab { Register, Matrix, Compare }
        private enum MatrixRowOrder { Added, Ascending, Descending }
        private enum MatrixGenderFilter { All, Female, Male }

        private static readonly string[] Tabs = { "アバター登録", "総当たり表", "比較" };
        private static readonly string[] MatrixRowOrders = { "追加順", "昇順", "逆順" };
        private static readonly string[] MatrixExportFormats = { "CSV", "TSV", "JSON" };
        private static readonly string[] GenderOptions = { "女性", "男性" };
        private static readonly string[] MatrixGenderFilters = { "すべて", "女性", "男性" };
        private const string AutoMesh = "（自動判定）";
        private const float MatrixNameWidth = 130f, MatrixCellWidth = 92f, MatrixRowHeight = 24f;

        private List<AvatarBodyProfile> profiles = new List<AvatarBodyProfile>();
        private Tab activeTab = Tab.Register;
        private MatrixRowOrder matrixRowOrder;
        private MatrixGenderFilter matrixGenderFilter;
        private MatrixExportFormat matrixExportFormat;
        private int sourceIndex, targetIndex = 1;
        private Vector2 scroll;
        private string status = "";
        private AvatarBodyProfile focusedMatrixTarget;
        private readonly Dictionary<(AvatarBodyProfile, AvatarBodyProfile), (int score, int? adjustedScore, bool measured)> matrixScores
            = new Dictionary<(AvatarBodyProfile, AvatarBodyProfile), (int, int?, bool)>();

        private GameObject regTarget;
        private string regName = "";
        private AvatarGender registrationGender = AvatarGender.Female;
        private string[] regMeshOptions = { AutoMesh };
        private int regMeshIndex;

        [NonSerialized]
        private GUIStyle scoreStyle, verdictStyle, cellStyle, headingStyle, wrapStyle;

        [MenuItem("Tools/usaturn/もちふぃった～相性チェッカー")]
        private static void Open()
        {
            var w = GetWindow<MochiFitCompatWindow>("もちふぃった～相性チェッカー");
            w.minSize = new Vector2(560, 480);
        }

        private void OnEnable()
        {
            profiles = ProfileStore.Load();
            matrixScores.Clear();
        }

        private void EnsureStyles()
        {
            // 古いバージョンからの再読み込みでは、一部のスタイルだけが復元される場合がある。
            if (scoreStyle != null && verdictStyle != null && cellStyle != null && headingStyle != null && wrapStyle != null)
                return;
            scoreStyle = new GUIStyle(EditorStyles.boldLabel) { fontSize = 40, alignment = TextAnchor.MiddleCenter };
            verdictStyle = new GUIStyle(EditorStyles.boldLabel) { fontSize = 15, alignment = TextAnchor.MiddleLeft, wordWrap = true };
            cellStyle = new GUIStyle(EditorStyles.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
            headingStyle = new GUIStyle(EditorStyles.miniButton) { alignment = TextAnchor.MiddleCenter, clipping = TextClipping.Clip };
            wrapStyle = new GUIStyle(EditorStyles.miniLabel) { wordWrap = true };
        }

        private void OnGUI()
        {
            EnsureStyles();
            activeTab = (Tab)GUILayout.Toolbar((int)activeTab, Tabs, GUILayout.Height(24));
            EditorGUILayout.Space(4);
            if (activeTab == Tab.Matrix && profiles.Count >= 2)
                DrawMatrixControls();

            scroll = EditorGUILayout.BeginScrollView(scroll);
            switch (activeTab)
            {
                case Tab.Register: DrawRegister(); break;
                case Tab.Matrix: DrawMatrix(); break;
                case Tab.Compare: DrawCompare(); break;
            }
            EditorGUILayout.EndScrollView();

            EditorToolsRelease.DrawFooter(status);
        }

        // ------------------------------------------------------------------ 比較

        private void DrawCompare()
        {
            if (profiles.Count < 2)
            {
                EditorGUILayout.HelpBox("比較するには「アバター登録」タブでアバターを2体以上登録してください。", MessageType.Info);
                return;
            }

            var names = profiles.Select(p => p.displayName.Replace("/", "／")).ToArray();
            sourceIndex = Mathf.Clamp(sourceIndex, 0, profiles.Count - 1);
            targetIndex = Mathf.Clamp(targetIndex, 0, profiles.Count - 1);

            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.BeginVertical();
            sourceIndex = EditorGUILayout.Popup("変換元（衣装が対応）", sourceIndex, names);
            targetIndex = EditorGUILayout.Popup("変換先（着せたい）", targetIndex, names);
            EditorGUILayout.EndVertical();
            if (GUILayout.Button("⇅", GUILayout.Width(28), GUILayout.Height(38)))
            {
                int t = sourceIndex;
                sourceIndex = targetIndex;
                targetIndex = t;
            }
            EditorGUILayout.EndHorizontal();

            if (sourceIndex == targetIndex)
            {
                EditorGUILayout.HelpBox("変換元と変換先に別のアバターを選んでください。", MessageType.Info);
                return;
            }

            var source = profiles[sourceIndex];
            var target = profiles[targetIndex];
            var result = CompatibilityEvaluator.Evaluate(source, target);

            EditorGUILayout.Space(6);
            EditorGUILayout.BeginHorizontal(EditorStyles.helpBox);
            var prev = GUI.contentColor;
            GUI.contentColor = CompatibilityEvaluator.ScoreColor(result.score);
            GUILayout.Label(MatrixExporter.FormatScore(result.score, result.AdjustedScore), scoreStyle,
                GUILayout.Width(result.AdjustedScore.HasValue ? 252 : 130), GUILayout.Height(56));
            GUI.contentColor = prev;
            EditorGUILayout.BeginVertical();
            GUILayout.Space(6);
            GUILayout.Label(result.verdict, verdictStyle);
            GUILayout.Label("衣装の相性（首から下の体型比率に基づく目安）", EditorStyles.miniLabel);
            EditorGUILayout.EndVertical();
            EditorGUILayout.EndHorizontal();

            if (result.adjustment != null)
                DrawAdjustment(source, target, result.adjustment);
            if (result.circumferenceAdjustment != null)
                DrawCircumferenceAdjustment(source, target, result.circumferenceAdjustment);
            if (result.adjustment == null && result.score < 100 && (!source.shapeSamplesMeasured || !target.shapeSamplesMeasured))
                EditorGUILayout.HelpBox("実際のシェイプ名とウェイトの候補を調べるには「アバター登録」で再計測してください。" +
                    "シーンから登録した場合は、同じオブジェクトを登録し直してください。", MessageType.Info);

            if (!result.girthCompared)
                EditorGUILayout.HelpBox("一部の周囲長を計測できていないため、取得できた項目で評価しています。", MessageType.Warning);

            EditorGUILayout.Space(6);
            if (result.cautions.Count == 0)
            {
                EditorGUILayout.HelpBox("体型の差は小さく、目立った注意点はありません。", MessageType.Info);
            }
            else
            {
                EditorGUILayout.LabelField("失敗しやすい箇所（影響の大きい順）", EditorStyles.boldLabel);
                foreach (var c in result.cautions)
                    EditorGUILayout.HelpBox(c.caution, c.penalty >= 0.5f ? MessageType.Warning : MessageType.Info);
            }

            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("項目別の比較", EditorStyles.boldLabel);
            DrawItemHeader();
            string group = null;
            foreach (var item in result.items)
            {
                if (item.group != group)
                {
                    group = item.group;
                    EditorGUILayout.LabelField(group, EditorStyles.miniBoldLabel);
                }
                DrawItem(item);
            }

            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("参考計測値（変換元 → 変換先）", EditorStyles.miniBoldLabel);
            EditorGUILayout.LabelField("身長",
                $"{FormatLength(source.height, source.heightEstimated)} → {FormatLength(target.height, target.heightEstimated)}");
            EditorGUILayout.LabelField("頭の高さ", $"{FormatLength(source.headHeight)} → {FormatLength(target.headHeight)}");

            EditorGUILayout.Space(8);
            DrawNotes(source);
            DrawNotes(target);
            EditorGUILayout.HelpBox(
                "スコアは首から下の骨格の比率と、首下の高さで補正した周囲長から算出します。" +
                "実際の変換結果は衣装やプロファイルによって変わります。", MessageType.None);
        }

        private static void DrawAdjustment(AvatarBodyProfile source, AvatarBodyProfile target, CompatibilityAdjustment adjustment)
        {
            var avatar = adjustment.adjustSource ? source : target;
            var sample = adjustment.sample;
            string direction = adjustment.adjustSource ? "変換元" : "変換先";
            string text = $"{direction}の {avatar.displayName} / {avatar.bodyMeshName}\n" +
                $"{sample.shapeName} を {sample.originalWeight:0.##} → {sample.weight:0.##} にすると、推定 {adjustment.score}% になります。";
            if (adjustment.adjustSource)
                text += "\n衣装側も変換元の調整体型にそろえてください。";
            EditorGUILayout.LabelField("ブレンドシェイプ調整案", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(text, MessageType.Info);
        }

        private static void DrawCircumferenceAdjustment(AvatarBodyProfile source, AvatarBodyProfile target,
            CircumferenceAdjustment adjustment)
        {
            EditorGUILayout.LabelField("周囲長の調整目安", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox($"ほかの計測値を維持したまま、以下のどちらかで{adjustment.girthName}の比率をそろえた場合は推定 {adjustment.score}% です。\n" +
                $"変換先 {target.displayName}  {FormatGirthChange(adjustment.targetGirth, adjustment.targetGoal)}\n" +
                $"変換元 {source.displayName}  {FormatGirthChange(adjustment.sourceGirth, adjustment.sourceGoal)}\n" +
                "各％は周囲長の変化率です。変換元を調整する場合は、衣装側もその体型にそろえてください。", MessageType.Info);
        }

        private static string FormatGirthChange(float current, float goal)
        {
            float change = (goal / current - 1f) * 100f;
            string direction = change > 0f ? "増やす" : "減らす";
            return $"{Mathf.Abs(change):0.0}% {direction}（{FormatLength(current)} → {FormatLength(goal)}）";
        }

        private static string FormatLength(float meters, bool estimated = false)
        {
            if (meters <= 0f) return "-";
            return (meters * 100f).ToString("0.0") + " cm" + (estimated ? "（推定）" : "");
        }

        private const float ColLabel = 150f, ColValue = 118f, ColDiff = 58f;

        private void DrawItemHeader()
        {
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label("項目", EditorStyles.miniLabel, GUILayout.Width(ColLabel));
            GUILayout.Label("変換元", EditorStyles.miniLabel, GUILayout.Width(ColValue));
            GUILayout.Label("変換先", EditorStyles.miniLabel, GUILayout.Width(ColValue));
            GUILayout.Label("差", EditorStyles.miniLabel, GUILayout.Width(ColDiff));
            GUILayout.Label("影響", EditorStyles.miniLabel);
            EditorGUILayout.EndHorizontal();
        }

        private void DrawItem(CompatItem item)
        {
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label("  " + item.label, GUILayout.Width(ColLabel));
            GUILayout.Label(item.sourceText, GUILayout.Width(ColValue));
            GUILayout.Label(item.targetText, GUILayout.Width(ColValue));
            GUILayout.Label(item.available ? item.diff.ToString("+0.0%;-0.0%") : "-", GUILayout.Width(ColDiff));

            Rect r = GUILayoutUtility.GetRect(60, 14, GUILayout.ExpandWidth(true));
            r.y += 3;
            r.height = 10;
            EditorGUI.DrawRect(r, new Color(0f, 0f, 0f, 0.2f));
            if (item.available)
            {
                float impact = item.penalty * item.weight / 0.6f;   // 最大の重み(0.6)でバーが満杯
                if (impact > 0f)
                {
                    var fill = new Rect(r.x, r.y, r.width * Mathf.Clamp01(impact), r.height);
                    EditorGUI.DrawRect(fill, item.penalty >= 0.5f ? new Color(0.9f, 0.35f, 0.25f) : new Color(0.9f, 0.7f, 0.2f));
                }
            }
            EditorGUILayout.EndHorizontal();
        }

        private void DrawNotes(AvatarBodyProfile p)
        {
            if (p.notes == null || p.notes.Count == 0) return;
            foreach (var n in p.notes)
                EditorGUILayout.LabelField("※ " + p.displayName + ": " + n, wrapStyle);
        }

        // ------------------------------------------------------------------ 登録

        private void DrawRegister()
        {
            EditorGUILayout.LabelField("アバターを登録", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "衣装を着せていない素体の状態（アバターの FBX か、配布時のプレハブ）を登録してください。" +
                "体型変更のブレンドシェイプはプレハブに設定されている値で計測します。", MessageType.None);

            EditorGUI.BeginChangeCheck();
            regTarget = (GameObject)EditorGUILayout.ObjectField("アバター", regTarget, typeof(GameObject), true);
            if (EditorGUI.EndChangeCheck()) OnRegTargetChanged();
            registrationGender = (AvatarGender)EditorGUILayout.Popup("性別", (int)registrationGender, GenderOptions);

            using (new EditorGUI.DisabledScope(regTarget == null))
            {
                regName = EditorGUILayout.TextField("登録名", regName);
                regMeshIndex = EditorGUILayout.Popup("素体メッシュ", Mathf.Clamp(regMeshIndex, 0, regMeshOptions.Length - 1), regMeshOptions);
                if (GUILayout.Button("計測して登録", GUILayout.Height(26)))
                {
                    string hint = regMeshIndex > 0 ? regMeshOptions[regMeshIndex] : "";
                    if (Register(regTarget, regName, hint, true)) Persist();
                }
            }

            EditorGUILayout.Space(4);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("選択中のオブジェクトをまとめて登録"))
                RegisterSelection();
            if (GUILayout.Button("もちふぃった～の対応アバターから一括登録"))
                RegisterFromMochiFitter();
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(10);
            EditorGUILayout.LabelField("登録済みアバター（" + profiles.Count + "）", EditorStyles.boldLabel);

            AvatarBodyProfile remove = null;
            foreach (var p in profiles)
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                EditorGUILayout.BeginHorizontal();
                EditorGUI.BeginChangeCheck();
                string newName = EditorGUILayout.DelayedTextField(p.displayName);
                if (EditorGUI.EndChangeCheck() && !string.IsNullOrWhiteSpace(newName))
                {
                    p.displayName = newName.Trim();
                    Persist();
                }
                var gender = (AvatarGender)EditorGUILayout.Popup((int)p.gender, GenderOptions, GUILayout.Width(72));
                if (gender != p.gender)
                {
                    p.gender = gender;
                    Persist();
                }
                using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(p.sourcePath)))
                {
                    if (GUILayout.Button("再計測", GUILayout.Width(60))) Remeasure(p);
                }
                if (GUILayout.Button("削除", GUILayout.Width(48)) &&
                    EditorUtility.DisplayDialog("登録の削除", "「" + p.displayName + "」の登録を削除しますか？", "削除", "キャンセル"))
                    remove = p;
                EditorGUILayout.EndHorizontal();

                string info = "身長 " + (p.height * 100f).ToString("0.0") + " cm" + (p.heightEstimated ? "（推定）" : "");
                if (p.headHeight > 0f) info += " / " + (p.height / p.headHeight).ToString("0.0") + " 頭身";
                info += p.HasGirth
                    ? " / B" + (p.bust * 100f).ToString("0") + " W" + (p.waist * 100f).ToString("0") + " H" + (p.hip * 100f).ToString("0") +
                      "（素体: " + p.bodyMeshName + "）"
                    : " / 体の太さ: 未計測";
                if (!p.shapeSamplesMeasured && p.HasGirth) info += " / 調整候補: 未計測";
                EditorGUILayout.LabelField(info, EditorStyles.miniLabel);
                EditorGUILayout.LabelField(
                    (string.IsNullOrEmpty(p.sourcePath) ? "シーン上のオブジェクトから計測" : p.sourcePath) + "  [" + p.measuredAt + "]",
                    EditorStyles.miniLabel);
                DrawNotes(p);
                EditorGUILayout.EndVertical();
            }
            if (remove != null)
            {
                profiles.Remove(remove);
                if (focusedMatrixTarget == remove) focusedMatrixTarget = null;
                Persist();
            }

            EditorGUILayout.Space(10);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("書き出し…")) Export();
            if (GUILayout.Button("読み込み（追加）…")) Import();
            if (GUILayout.Button("保存先を開く")) EditorUtility.RevealInFinder(ProfileStore.FilePath);
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.LabelField("登録データはこのPCの全Unityプロジェクトで共有されます: " + ProfileStore.FilePath, wrapStyle);
        }

        private void OnRegTargetChanged()
        {
            regMeshIndex = 0;
            if (regTarget == null)
            {
                regName = "";
                regMeshOptions = new[] { AutoMesh };
                return;
            }
            regName = regTarget.name;
            var meshes = regTarget.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .Where(s => s.sharedMesh != null).Select(s => s.name).Distinct();
            regMeshOptions = new[] { AutoMesh }.Concat(meshes).ToArray();
        }

        private bool Register(GameObject go, string displayName, string meshHint, bool confirmOverwrite)
        {
            string error;
            var profile = AvatarBodyMeasurer.Measure(go, meshHint, out error);
            if (profile == null)
            {
                status = go.name + ": " + error;
                Debug.LogWarning("[MochiFitCompat] " + status, go);
                return false;
            }

            profile.displayName = string.IsNullOrWhiteSpace(displayName) ? go.name : displayName.Trim();
            profile.sourcePath = EditorUtility.IsPersistent(go) ? AssetDatabase.GetAssetPath(go) : "";
            profile.gender = registrationGender;

            int existing = profiles.FindIndex(p => p.displayName == profile.displayName);
            if (existing >= 0)
            {
                if (confirmOverwrite && !EditorUtility.DisplayDialog("上書きの確認",
                        "「" + profile.displayName + "」は登録済みです。計測し直した値で上書きしますか？", "上書き", "キャンセル"))
                    return false;
                var previous = profiles[existing];
                profile.id = previous.id;
                if (!confirmOverwrite) profile.gender = previous.gender;
                if (focusedMatrixTarget == previous) focusedMatrixTarget = profile;
                profiles[existing] = profile;
            }
            else
            {
                profiles.Add(profile);
            }
            status = "「" + profile.displayName + "」を登録しました。";
            return true;
        }

        private void RegisterSelection()
        {
            var targets = Selection.gameObjects;
            if (targets.Length == 0)
            {
                status = "Hierarchy か Project でアバターを選択してください。";
                return;
            }
            int ok = 0;
            foreach (var go in targets)
                if (Register(go, go.name, "", false)) ok++;
            Persist();
            status = targets.Length + " 件中 " + ok + " 件を登録しました。" + (ok < targets.Length ? "（失敗分は Console を参照）" : "");
        }

        /// <summary>もちふぃった～の avatar_data_*.json から FBX と素体メッシュ名を読み、プロジェクト内にあるものを登録する。</summary>
        private void RegisterFromMochiFitter()
        {
            var found = new List<string[]>();   // name, fbxPath, meshName
            foreach (var guid in AssetDatabase.FindAssets("avatar_data_"))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                string file = Path.GetFileName(path);
                if (!file.StartsWith("avatar_data_", StringComparison.OrdinalIgnoreCase) ||
                    !file.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) continue;

                string text;
                try { text = File.ReadAllText(path); }
                catch (Exception) { continue; }

                string name = JsonString(text, "name");
                string fbx = JsonString(text, "defaultFBXPath");
                string mesh = JsonString(text, "meshName");
                if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(fbx)) continue;
                if (found.Any(f => f[1] == fbx)) continue;
                found.Add(new[] { name, fbx, mesh });
            }

            if (found.Count == 0)
            {
                status = "もちふぃった～のアバターデータ（avatar_data_*.json）がプロジェクト内に見つかりません。";
                return;
            }

            int ok = 0, missing = 0;
            try
            {
                for (int i = 0; i < found.Count; i++)
                {
                    EditorUtility.DisplayProgressBar("アバターを計測中", found[i][0], i / (float)found.Count);
                    var go = AssetDatabase.LoadAssetAtPath<GameObject>(found[i][1]);
                    if (go == null)
                    {
                        missing++;
                        continue;
                    }
                    if (Register(go, found[i][0], found[i][2], false)) ok++;
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
            Persist();
            status = "もちふぃった～対応アバター " + found.Count + " 体中 " + ok + " 体を登録しました（FBX がプロジェクトに無いもの: " + missing + " 体）。";
        }

        private static string JsonString(string json, string key)
        {
            var m = Regex.Match(json, "\"" + Regex.Escape(key) + "\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
            if (!m.Success) return "";
            try { return Regex.Unescape(m.Groups[1].Value); }
            catch (Exception) { return m.Groups[1].Value; }
        }

        private void Remeasure(AvatarBodyProfile p)
        {
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(p.sourcePath);
            if (go == null)
            {
                status = "計測元が見つかりません: " + p.sourcePath;
                return;
            }
            string error;
            var fresh = AvatarBodyMeasurer.Measure(go, p.bodyMeshHint, out error);
            if (fresh == null)
            {
                status = p.displayName + ": " + error;
                return;
            }
            fresh.id = p.id;
            fresh.displayName = p.displayName;
            fresh.sourcePath = p.sourcePath;
            fresh.gender = p.gender;
            if (focusedMatrixTarget == p) focusedMatrixTarget = fresh;
            profiles[profiles.IndexOf(p)] = fresh;
            Persist();
            status = "「" + p.displayName + "」を再計測しました。";
            GUIUtility.ExitGUI();
        }

        private void Persist()
        {
            matrixScores.Clear();
            try { ProfileStore.Save(profiles); }
            catch (Exception e)
            {
                status = "保存に失敗しました: " + e.Message;
                Debug.LogException(e);
            }
            Repaint();
        }

        private void Export()
        {
            string path = EditorUtility.SaveFilePanel("登録データの書き出し", "", "mochifit_avatars.json", "json");
            if (string.IsNullOrEmpty(path)) return;
            ProfileStore.SaveTo(path, profiles);
            status = "書き出しました: " + path;
        }

        private void Import()
        {
            string path = EditorUtility.OpenFilePanel("登録データの読み込み", "", "json");
            if (string.IsNullOrEmpty(path)) return;
            int added = 0;
            foreach (var p in ProfileStore.LoadFrom(path))
            {
                if (profiles.Any(x => x.displayName == p.displayName)) continue;
                profiles.Add(p);
                added++;
            }
            Persist();
            status = added + " 体を追加しました（同名の登録はスキップ）。";
        }

        // ------------------------------------------------------------------ 総当たり表

        private int SelectedMatrixColumn => profiles.IndexOf(focusedMatrixTarget);

        private void ToggleMatrixColumn(AvatarBodyProfile target)
        {
            focusedMatrixTarget = focusedMatrixTarget == target ? null : target;
            scroll.x = 0f;
            Repaint();
        }

        private void DrawMatrixColumnButton(Rect rect, AvatarBodyProfile profile, GUIStyle style)
        {
            string action = focusedMatrixTarget == profile ? "クリックで全列を表示" : "クリックでこのアバターの列だけを表示";
            EditorGUIUtility.AddCursorRect(rect, MouseCursor.Link);
            if (GUI.Button(rect, new GUIContent(profile.displayName, profile.displayName + "\n" + action), style))
                ToggleMatrixColumn(profile);
        }

        private static Rect MatrixCellRect(Rect grid, int row, int column)
        {
            return new Rect(grid.x + MatrixNameWidth + column * MatrixCellWidth + 1f,
                grid.y + row * MatrixRowHeight + 1f, MatrixCellWidth - 2f, MatrixRowHeight - 2f);
        }

        private (int score, int? adjustedScore, bool measured) MatrixScore(AvatarBodyProfile source, AvatarBodyProfile target)
        {
            var pair = (source, target);
            if (!matrixScores.TryGetValue(pair, out var score))
            {
                var result = CompatibilityEvaluator.Evaluate(source, target);
                score = (result.score, result.AdjustedScore, result.adjustment != null);
                matrixScores.Add(pair, score);
            }
            return score;
        }

        private int[] GetMatrixAvatarIndices()
        {
            var indices = Enumerable.Range(0, profiles.Count);
            switch (matrixGenderFilter)
            {
                case MatrixGenderFilter.Female:
                    return indices.Where(i => profiles[i].gender == AvatarGender.Female).ToArray();
                case MatrixGenderFilter.Male:
                    return indices.Where(i => profiles[i].gender == AvatarGender.Male).ToArray();
                default:
                    return indices.ToArray();
            }
        }

        private int[] GetMatrixRowIndices(IEnumerable<int> indices)
        {
            switch (matrixRowOrder)
            {
                case MatrixRowOrder.Ascending:
                    return indices.OrderBy(i => profiles[i].displayName, StringComparer.CurrentCultureIgnoreCase).ToArray();
                case MatrixRowOrder.Descending:
                    return indices.OrderByDescending(i => profiles[i].displayName, StringComparer.CurrentCultureIgnoreCase).ToArray();
                default:
                    return indices.ToArray();
            }
        }

        private void ExportMatrix()
        {
            string extension = matrixExportFormat.ToString().ToLowerInvariant();
            string path = EditorUtility.SaveFilePanel("総当たり表の書き出し", "", "mochifit_matrix", extension);
            if (string.IsNullOrEmpty(path)) return;

            try
            {
                var rows = GetMatrixRowIndices(Enumerable.Range(0, profiles.Count));
                MatrixExporter.Save(path, matrixExportFormat, profiles, rows, MatrixScore);
                status = "総当たり表を書き出しました: " + path;
            }
            catch (Exception ex)
            {
                status = "総当たり表の書き出しに失敗しました: " + ex.Message;
                Debug.LogException(ex);
            }
        }

        private void DrawMatrixControls()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("性別", GUILayout.Width(29));
                var filter = (MatrixGenderFilter)EditorGUILayout.Popup((int)matrixGenderFilter, MatrixGenderFilters, GUILayout.Width(80));
                if (filter != matrixGenderFilter)
                {
                    matrixGenderFilter = filter;
                    focusedMatrixTarget = null;
                    scroll = Vector2.zero;
                }
                GUILayout.Space(6);
                matrixRowOrder = (MatrixRowOrder)EditorGUILayout.Popup("変換元の並び順", (int)matrixRowOrder,
                    MatrixRowOrders, GUILayout.Width(216));
                GUILayout.FlexibleSpace();
                matrixExportFormat = (MatrixExportFormat)EditorGUILayout.Popup((int)matrixExportFormat,
                    MatrixExportFormats, GUILayout.Width(75));
                if (GUILayout.Button(new GUIContent("全件を書き出し…", "登録済みの全アバターを現在の行順で書き出します。"), GUILayout.Width(110)))
                    ExportMatrix();
            }
        }

        private void DrawMatrix()
        {
            if (profiles.Count < 2)
            {
                EditorGUILayout.HelpBox("アバターを2体以上登録すると、全組み合わせのスコアを一覧できます。", MessageType.Info);
                return;
            }

            int[] visible = GetMatrixAvatarIndices();
            int selectedColumn = SelectedMatrixColumn;
            if (selectedColumn >= 0 && Array.IndexOf(visible, selectedColumn) < 0)
            {
                focusedMatrixTarget = null;
                selectedColumn = -1;
            }
            if (visible.Length == 0)
            {
                EditorGUILayout.HelpBox("選択した性別のアバターは登録されていません。", MessageType.Info);
                return;
            }

            EditorGUILayout.LabelField("行 = 変換元 / 列 = 変換先。名前クリックで列切替。括弧内は調整後の推定値。", EditorStyles.miniLabel);
            int[] rows = GetMatrixRowIndices(visible);
            int[] columns = selectedColumn >= 0 ? new[] { selectedColumn } : visible;
            // 1つの矩形から見出しとデータを配置し、GUIStyle 固有の余白で列がずれるのを防ぐ。
            Rect grid = GUILayoutUtility.GetRect(MatrixNameWidth + columns.Length * MatrixCellWidth,
                (rows.Length + 1) * MatrixRowHeight, GUILayout.ExpandWidth(false), GUILayout.ExpandHeight(false));
            for (int column = 0; column < columns.Length; column++)
                DrawMatrixColumnButton(MatrixCellRect(grid, 0, column), profiles[columns[column]], headingStyle);

            for (int row = 0; row < rows.Length; row++)
            {
                int r = rows[row];
                var source = profiles[r];
                Rect rowLabel = new Rect(grid.x, grid.y + (row + 1) * MatrixRowHeight + 1f, MatrixNameWidth, MatrixRowHeight - 2f);
                DrawMatrixColumnButton(rowLabel, source, EditorStyles.label);
                for (int column = 0; column < columns.Length; column++)
                {
                    int c = columns[column];
                    Rect rect = MatrixCellRect(grid, row + 1, column);
                    if (r == c)
                    {
                        EditorGUI.DrawRect(rect, new Color(0f, 0f, 0f, 0.15f));
                        continue;
                    }
                    var target = profiles[c];
                    var (score, adjustedScore, measured) = MatrixScore(source, target);
                    var color = CompatibilityEvaluator.ScoreColor(score);
                    color.a = 0.55f;
                    EditorGUI.DrawRect(rect, color);
                    string tooltip = source.displayName + " → " + target.displayName + "\n" + CompatibilityEvaluator.Verdict(score);
                    if (adjustedScore.HasValue)
                    {
                        string method = measured ? "計測したシェイプで調整" : "周囲長を調整できた場合";
                        tooltip += $"\n{method}の推定 {adjustedScore.Value}%";
                    }
                    var label = new GUIContent(MatrixExporter.FormatScore(score, adjustedScore), tooltip);
                    if (GUI.Button(rect, label, cellStyle))
                    {
                        sourceIndex = r;
                        targetIndex = c;
                        activeTab = Tab.Compare;
                        scroll = Vector2.zero;
                        Repaint();
                    }
                }
            }
        }
    }
}
