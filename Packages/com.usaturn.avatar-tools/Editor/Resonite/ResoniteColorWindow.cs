using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Entry = Usaturn.EditorTools.Resonite.ResoniteColorSettings.Entry;
using Rule = Usaturn.EditorTools.Resonite.ResoniteColorSettings.Rule;

namespace Usaturn.EditorTools.Resonite
{
    internal sealed class ResoniteColorWindow : EditorWindow
    {
        private sealed class Row
        {
            internal Material Material;
            internal bool Selected = true;
            internal bool Expanded;
            internal Rule Rule;
            internal string Reason;
            internal readonly List<Entry> Slots = new List<Entry>();
        }

        private const string WindowTitle = "発色の自動設定";
        private readonly List<Row> rows = new List<Row>();
        private readonly HashSet<(Renderer, int)> registered = new HashSet<(Renderer, int)>();
        private readonly List<(Entry Entry, string Reason)> stale = new List<(Entry, string)>();
        private GameObject root;
        private Vector2 scroll;
        private bool scanPending;
        private string status;

        [MenuItem("Tools/Resonite/発色の自動設定")]
        private static void Open()
        {
            var window = GetWindow<ResoniteColorWindow>(WindowTitle);
            window.minSize = new Vector2(460, 340);
            window.SelectionChanged();
        }

        private void OnEnable()
        {
            Undo.undoRedoPerformed += QueueScan;
            EditorApplication.hierarchyChanged += QueueScan;
            EditorApplication.projectChanged += QueueScan;
            SelectionChanged();
        }

        private void OnDisable()
        {
            Undo.undoRedoPerformed -= QueueScan;
            EditorApplication.hierarchyChanged -= QueueScan;
            EditorApplication.projectChanged -= QueueScan;
        }

        private void OnSelectionChange() => SelectionChanged();

        private void SelectionChanged()
        {
            var selected = Selection.activeGameObject;
            if (selected != root)
            {
                rows.Clear();
                scroll = Vector2.zero;
                status = null;
            }
            root = selected;
            QueueScan();
        }

        private void QueueScan()
        {
            scanPending = true;
            Repaint();
        }

        private static bool IsSceneInstance(GameObject target)
            => target && target.scene.IsValid() && !EditorUtility.IsPersistent(target) &&
                PrefabStageUtility.GetPrefabStage(target) == null && !EditorApplication.isPlayingOrWillChangePlaymode;

        private static List<string> MissingPackages()
        {
            var missing = new List<string>();
#if !USATURN_LILTOON
            missing.Add("lilToon (jp.lilxyzw.liltoon)");
#endif
#if !USATURN_MODULAR_AVATAR
            missing.Add("Modular Avatar (nadena.dev.modular-avatar)");
#endif
#if !USATURN_RESONITE_SUPPORT
            missing.Add("Modular Avatar - Resonite support (nadena.dev.modular-avatar.resonite)");
#endif
#if !USATURN_RESONITE_NDMF
            missing.Add("NDM Framework 1.15.1 以上の 1.x (nadena.dev.ndmf)");
#endif
            return missing;
        }

        private void Rescan()
        {
            var previous = rows.Where(row => row.Material).ToDictionary(row => row.Material);
            rows.Clear();
            registered.Clear();
            stale.Clear();
            if (!IsSceneInstance(root)) return;

            var renderers = ResoniteColorScan.Renderers(ResoniteColorScan.Hierarchy(root.transform)).ToArray();
            var materials = renderers.ToDictionary(renderer => renderer, renderer => renderer.sharedMaterials);
            var animated = ResoniteColorScan.AnimatedSlots(ResoniteColorScan.AnimationRoot(root.transform), renderers);
            var byMaterial = new Dictionary<Material, Row>();
            Row missingMaterial = null;

            foreach (var renderer in renderers)
            {
                var slots = materials[renderer];
                for (var index = 0; index < slots.Length; index++)
                {
                    var material = slots[index];
                    Row row;
                    if (!material)
                    {
                        if (missingMaterial == null) missingMaterial = CreateRow(null);
                        row = missingMaterial;
                    }
                    else if (!byMaterial.TryGetValue(material, out row))
                    {
                        row = CreateRow(material);
                        byMaterial.Add(material, row);
                    }

                    row.Slots.Add(new Entry
                    {
                        Renderer = renderer,
                        Slot = index,
                        SlotCount = slots.Length,
                        Source = material,
                        Conversion = animated.Contains((renderer, index)) ? Rule.None : row.Rule
                    });
                }
            }

            if (root.TryGetComponent<ResoniteColorSettings>(out var settings))
            {
                foreach (var entry in settings.Entries)
                {
                    string reason;
                    if (!entry.Renderer || !materials.TryGetValue(entry.Renderer, out var slots))
                        reason = "Renderer が見つからないか、選択した階層の範囲外に移動しました。";
                    else
                        reason = ResoniteColorScan.Validate(entry, entry.Renderer, slots, animated);

                    if (reason == null) registered.Add((entry.Renderer, entry.Slot));
                    else stale.Add((entry, reason));
                }
            }

            Row CreateRow(Material material)
            {
                var rule = ResoniteColorRules.Detect(material, out var reason);
                var row = new Row { Material = material, Rule = rule, Reason = reason };
                if (material && previous.TryGetValue(material, out var old))
                {
                    row.Selected = old.Selected;
                    row.Expanded = old.Expanded;
                }
                rows.Add(row);
                return row;
            }
        }

        private void OnGUI()
        {
            if (scanPending && Event.current.type == EventType.Layout)
            {
                scanPending = false;
                Rescan();
            }

            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.ObjectField("対象の階層", root, typeof(GameObject), true);
            if (!IsSceneInstance(root))
            {
                EditorGUILayout.HelpBox("シーンのヒエラルキーでアバター、髪、衣装のルートを選択してください。",
                    MessageType.Info);
                return;
            }

            var missing = MissingPackages();
            if (missing.Count > 0)
                EditorGUILayout.HelpBox("登録に必要なパッケージ\n" + string.Join("\n", missing), MessageType.Warning);

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("再スキャン")) QueueScan();
                using (new EditorGUI.DisabledScope(missing.Count > 0 || !rows.Any(IsSelectedCandidate)))
                {
                    if (GUILayout.Button("設定を登録")) Register();
                }
                using (new EditorGUI.DisabledScope(!root.TryGetComponent<ResoniteColorSettings>(out var settings)))
                {
                    if (GUILayout.Button("登録を解除") && settings)
                    {
                        Undo.DestroyObjectImmediate(settings);
                        EditorSceneManager.MarkSceneDirty(root.scene);
                        status = "選択した階層の登録を解除しました。";
                        QueueScan();
                    }
                }
            }

            if (!rows.Any(row => row.Slots.Any(IsCandidate)))
                EditorGUILayout.HelpBox("この範囲に自動設定の候補はありません。", MessageType.Info);

            using (var area = new EditorGUILayout.ScrollViewScope(scroll))
            {
                scroll = area.scrollPosition;
                foreach (var item in stale)
                    EditorGUILayout.HelpBox("再スキャンが必要  " + SlotLabel(item.Entry) + "\n" + item.Reason,
                        MessageType.Warning);
                foreach (var row in rows.OrderByDescending(row => row.Slots.Any(IsCandidate))) DrawRow(row);
            }
            EditorToolsRelease.DrawFooter(status);
        }

        private void DrawRow(Row row)
        {
            var count = row.Slots.Count(IsCandidate);
            var saved = row.Slots.Count(slot => registered.Contains((slot.Renderer, slot.Slot)));
            var state = saved > 0 ? $"登録済み {saved} / {count}" : count > 0 ? "候補" : "対象外";
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    using (new EditorGUI.DisabledScope(count == 0))
                    {
                        var selected = EditorGUILayout.Toggle(count > 0 && row.Selected, GUILayout.Width(18));
                        if (count > 0) row.Selected = selected;
                    }
                    var label = $"{(row.Material ? row.Material.name : "参照なし")}  ({row.Slots.Count} 箇所)";
                    row.Expanded = EditorGUILayout.Foldout(row.Expanded, label, true);
                    GUILayout.Label(state, EditorStyles.miniLabel, GUILayout.ExpandWidth(false));
                }
                var reason = count == 0 && row.Rule != Rule.None
                    ? "マテリアルを切り替えるアニメーションがあります。"
                    : row.Reason;
                EditorGUILayout.LabelField(reason, EditorStyles.wordWrappedMiniLabel);
                if (count > 0 && row.Material)
                    EditorGUILayout.LabelField(ResoniteColorRules.PlannedValues(row.Material, row.Rule),
                        EditorStyles.wordWrappedMiniLabel);
                if (!row.Expanded) return;
                foreach (var slot in row.Slots)
                {
                    var detail = registered.Contains((slot.Renderer, slot.Slot)) ? " — 登録済み" :
                        !IsCandidate(slot) && row.Rule != Rule.None ? " — 対象外（マテリアル切り替え）" : "";
                    EditorGUILayout.LabelField(SlotLabel(slot) + detail, EditorStyles.wordWrappedMiniLabel);
                }
            }
        }

        private string SlotLabel(Entry slot)
        {
            if (!slot.Renderer) return $"Renderer 参照なし / スロット {slot.Slot}";
            var transform = slot.Renderer.transform;
            var path = transform.IsChildOf(root.transform)
                ? AnimationUtility.CalculateTransformPath(transform, root.transform)
                : slot.Renderer.name;
            if (string.IsNullOrEmpty(path)) path = root.name;
            return $"{path} ({slot.Renderer.GetType().Name}) / スロット {slot.Slot}";
        }

        private static bool IsCandidate(Entry slot) => slot.Conversion != Rule.None;

        private static bool IsSelectedCandidate(Row row) => row.Selected && row.Slots.Any(IsCandidate);

        private void Register()
        {
            var selected = rows.Where(IsSelectedCandidate).SelectMany(row => row.Slots.Where(IsCandidate)).ToArray();
            var scoped = ResoniteColorScan.Renderers(ResoniteColorScan.Hierarchy(root.transform)).ToArray();
            var renderers = scoped.ToDictionary(renderer => renderer, renderer => renderer.sharedMaterials);
            var animated = ResoniteColorScan.AnimatedSlots(ResoniteColorScan.AnimationRoot(root.transform), scoped);
            if (selected.Any(entry => !entry.Renderer || !renderers.TryGetValue(entry.Renderer, out var slots) ||
                ResoniteColorScan.Validate(entry, entry.Renderer, slots, animated) != null))
            {
                status = "選択した候補が変わりました。再スキャンで現在の候補を確認してください。";
                QueueScan();
                return;
            }
            if (selected.Length == 0) return;

            Undo.IncrementCurrentGroup();
            var group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Resonite 発色の設定を登録");
            if (!root.TryGetComponent<ResoniteColorSettings>(out var settings))
                settings = Undo.AddComponent<ResoniteColorSettings>(root);
            Undo.RecordObject(settings, "Resonite 発色の設定を登録");
            settings.Entries = selected;
            PrefabUtility.RecordPrefabInstancePropertyModifications(settings);
            EditorSceneManager.MarkSceneDirty(root.scene);
            Undo.CollapseUndoOperations(group);
            status = $"{selected.Length} 箇所の設定を登録しました。";
            QueueScan();
        }
    }
}
