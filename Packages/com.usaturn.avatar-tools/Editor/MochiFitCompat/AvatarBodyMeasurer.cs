using System;
using System.Collections.Generic;
using UnityEngine;

namespace Usaturn.EditorTools.MochiFitCompat
{
    /// <summary>
    /// Humanoid アバターの骨格比率と、素体メッシュの周囲長（バスト・ウエスト・ヒップ・太もも）を計測する。
    /// 元のオブジェクトには触れず、非表示の複製を作って計測する。
    /// </summary>
    public static class AvatarBodyMeasurer
    {
        private const HumanBodyBones None = HumanBodyBones.LastBone;
        private static readonly string[] ShapeRegions =
        {
            "bust", "breast", "boob", "chest", "mune", "oppai", "胸", "バスト",
            "waist", "belly", "tummy", "ウエスト", "腰", "腹",
            "hips", "hip", "butt", "尻", "ヒップ", "thigh", "太もも", "太腿",
        };
        private static readonly string[] ExcludedShapeNames =
            { "hide", "mask", "cut", "delete", "nipple", "乳首", "消し", "非表示" };

        private class SkinnedData
        {
            public SkinnedMeshRenderer smr;
            public Vector3[] world;            // スキニング後のワールド座標
            public HumanBodyBones[] category;  // 各頂点が最も強く追従する Humanoid ボーン（子ボーンは親に含める）
            public bool[] exactHead;           // Head ボーンそのものに最も強く追従しているか
            public int[] triangles;
            public int torsoCount, leftThighCount, rightThighCount, headCount;
        }

        public static AvatarBodyProfile Measure(GameObject source, string bodyMeshHint, out string error)
        {
            error = null;
            if (source == null)
            {
                error = "オブジェクトが指定されていません。";
                return null;
            }

            GameObject inst = null;
            try
            {
                inst = UnityEngine.Object.Instantiate(source);
                inst.hideFlags = HideFlags.HideAndDontSave;
                inst.transform.position = Vector3.zero;
                inst.transform.rotation = Quaternion.identity;
                inst.SetActive(true);

                var animator = inst.GetComponent<Animator>();
                if (animator == null) animator = inst.GetComponentInChildren<Animator>(true);
                if (animator == null || animator.avatar == null || !animator.avatar.isHuman)
                {
                    error = "Humanoid の Animator が見つかりません（FBX の Rig が Humanoid になっているか確認してください）。";
                    return null;
                }

                var bones = CollectBones(animator);
                var required = new[]
                {
                    HumanBodyBones.Hips, HumanBodyBones.Head,
                    HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg,
                    HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightLowerLeg,
                    HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot,
                    HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm,
                    HumanBodyBones.LeftLowerArm, HumanBodyBones.RightLowerArm,
                    HumanBodyBones.LeftHand, HumanBodyBones.RightHand,
                };
                foreach (var b in required)
                {
                    if (!bones.ContainsKey(b))
                    {
                        error = "必須ボーン " + b + " を取得できませんでした。";
                        return null;
                    }
                }

                var profile = new AvatarBodyProfile
                {
                    id = Guid.NewGuid().ToString("N"),
                    displayName = source.name,
                    bodyMeshHint = bodyMeshHint ?? "",
                    measuredAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm"),
                };

                float floorY = animator.transform.position.y;
                MeasureSkeleton(profile, bones, floorY);
                MeasureMeshes(profile, inst, bones, bodyMeshHint, floorY);
                profile.shapeSamplesMeasured = true;
                return profile;
            }
            catch (Exception e)
            {
                error = "計測中にエラーが発生しました: " + e.Message;
                Debug.LogException(e);
                return null;
            }
            finally
            {
                if (inst != null) UnityEngine.Object.DestroyImmediate(inst);
            }
        }

        // ------------------------------------------------------------------ 骨格

        private static Dictionary<HumanBodyBones, Transform> CollectBones(Animator animator)
        {
            var result = new Dictionary<HumanBodyBones, Transform>();
            for (int i = 0; i < (int)HumanBodyBones.LastBone; i++)
            {
                Transform t = null;
                try { t = animator.GetBoneTransform((HumanBodyBones)i); }
                catch (Exception) { /* 未初期化の Animator では例外になることがある */ }
                if (t != null) result[(HumanBodyBones)i] = t;
            }

            if (!result.ContainsKey(HumanBodyBones.Hips))
            {
                // Animator から取れない場合は Avatar のボーン対応表から名前で引く
                var byName = new Dictionary<string, Transform>();
                foreach (var t in animator.GetComponentsInChildren<Transform>(true))
                    if (!byName.ContainsKey(t.name)) byName[t.name] = t;

                foreach (var hb in animator.avatar.humanDescription.human)
                {
                    HumanBodyBones bone;
                    Transform t;
                    if (Enum.TryParse(hb.humanName.Replace(" ", ""), out bone) &&
                        byName.TryGetValue(hb.boneName, out t))
                        result[bone] = t;
                }
            }
            return result;
        }

        private static void MeasureSkeleton(AvatarBodyProfile p, Dictionary<HumanBodyBones, Transform> bones, float floorY)
        {
            Vector3 P(HumanBodyBones b) => bones[b].position;

            Vector3 lUp = P(HumanBodyBones.LeftUpperLeg), rUp = P(HumanBodyBones.RightUpperLeg);
            Vector3 lLow = P(HumanBodyBones.LeftLowerLeg), rLow = P(HumanBodyBones.RightLowerLeg);
            Vector3 lFoot = P(HumanBodyBones.LeftFoot), rFoot = P(HumanBodyBones.RightFoot);

            p.upperLegLength = (Vector3.Distance(lUp, lLow) + Vector3.Distance(rUp, rLow)) * 0.5f;
            p.lowerLegLength = (Vector3.Distance(lLow, lFoot) + Vector3.Distance(rLow, rFoot)) * 0.5f;
            float ankle = Mathf.Max(0f, (lFoot.y + rFoot.y) * 0.5f - floorY);
            p.legLength = p.upperLegLength + p.lowerLegLength + ankle;
            p.crotchHeight = (lUp.y + rUp.y) * 0.5f - floorY;
            p.hipJointWidth = Vector3.Distance(lUp, rUp);

            Transform neck = bones.ContainsKey(HumanBodyBones.Neck) ? bones[HumanBodyBones.Neck] : bones[HumanBodyBones.Head];
            p.neckHeight = neck.position.y - floorY;
            p.torsoLength = p.neckHeight - p.crotchHeight;

            Vector3 lArm = P(HumanBodyBones.LeftUpperArm), rArm = P(HumanBodyBones.RightUpperArm);
            Vector3 lElbow = P(HumanBodyBones.LeftLowerArm), rElbow = P(HumanBodyBones.RightLowerArm);
            Vector3 lHand = P(HumanBodyBones.LeftHand), rHand = P(HumanBodyBones.RightHand);
            p.shoulderWidth = Vector3.Distance(lArm, rArm);
            p.upperArmLength = (Vector3.Distance(lArm, lElbow) + Vector3.Distance(rArm, rElbow)) * 0.5f;
            p.lowerArmLength = (Vector3.Distance(lElbow, lHand) + Vector3.Distance(rElbow, rHand)) * 0.5f;

            // 頭頂はメッシュから取れなければこの推定値のまま
            float headY = P(HumanBodyBones.Head).y - floorY;
            p.height = headY * 1.12f;
            p.heightEstimated = true;
        }

        // ------------------------------------------------------------------ メッシュ

        private static void MeasureMeshes(AvatarBodyProfile p, GameObject inst,
            Dictionary<HumanBodyBones, Transform> bones, string bodyMeshHint, float floorY)
        {
            var boneOf = new Dictionary<Transform, HumanBodyBones>();
            foreach (var kv in bones) boneOf[kv.Value] = kv.Key;
            var categoryCache = new Dictionary<Transform, HumanBodyBones>();
            Transform head = bones[HumanBodyBones.Head];

            var all = new List<SkinnedData>();
            foreach (var smr in inst.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var d = Skin(smr, boneOf, categoryCache, head);
                if (d != null) all.Add(d);
            }

            if (all.Count == 0)
            {
                p.notes.Add("スキンメッシュが見つからないため、骨格のみで比較します。");
                return;
            }

            MeasureHead(p, all, floorY);
            MeasureGirths(p, all, bones, bodyMeshHint, floorY,
                (renderer, shape, weight) => Skin(renderer, boneOf, categoryCache, head, shape, weight));
        }

        private static SkinnedData Skin(SkinnedMeshRenderer smr, Dictionary<Transform, HumanBodyBones> boneOf,
            Dictionary<Transform, HumanBodyBones> categoryCache, Transform head,
            int overrideShape = -1, float overrideWeight = 0f)
        {
            var mesh = smr.sharedMesh;
            if (mesh == null) return null;
            var boneTransforms = smr.bones;
            var bind = mesh.bindposes;
            var weights = mesh.boneWeights;
            var verts = mesh.vertices;
            if (boneTransforms.Length == 0 || bind.Length < boneTransforms.Length || weights.Length != verts.Length)
                return null;

            // ブレンドシェイプ（プレハブに設定されている値）を反映
            Vector3[] delta = null;
            for (int s = 0; s < mesh.blendShapeCount; s++)
            {
                float w = s == overrideShape ? overrideWeight : smr.GetBlendShapeWeight(s);
                if (Mathf.Abs(w) < 0.01f) continue;
                int frame = mesh.GetBlendShapeFrameCount(s) - 1;
                if (frame < 0) continue;
                float frameWeight = mesh.GetBlendShapeFrameWeight(s, frame);
                if (Mathf.Abs(frameWeight) < 1e-6f) continue;
                if (delta == null) delta = new Vector3[verts.Length];
                mesh.GetBlendShapeFrameVertices(s, frame, delta, null, null);
                float k = w / frameWeight;
                for (int i = 0; i < verts.Length; i++) verts[i] += delta[i] * k;
            }

            int boneCount = boneTransforms.Length;
            var mats = new Matrix4x4[boneCount];
            var boneCategory = new HumanBodyBones[boneCount];
            var boneIsHead = new bool[boneCount];
            Matrix4x4 fallback = smr.transform.localToWorldMatrix;
            for (int i = 0; i < boneCount; i++)
            {
                var t = boneTransforms[i];
                mats[i] = t != null ? t.localToWorldMatrix * bind[i] : fallback;
                boneCategory[i] = CategoryOf(t, boneOf, categoryCache);
                boneIsHead[i] = t == head;
            }

            var d = new SkinnedData
            {
                smr = smr,
                world = new Vector3[verts.Length],
                category = new HumanBodyBones[verts.Length],
                exactHead = new bool[verts.Length],
                triangles = mesh.triangles,
            };

            for (int i = 0; i < verts.Length; i++)
            {
                BoneWeight bw = weights[i];
                Vector3 v = verts[i];
                Vector3 sum = Vector3.zero;
                float total = 0f, best = -1f;
                int dominant = -1;
                Accumulate(mats, v, bw.boneIndex0, bw.weight0, ref sum, ref total, ref best, ref dominant);
                Accumulate(mats, v, bw.boneIndex1, bw.weight1, ref sum, ref total, ref best, ref dominant);
                Accumulate(mats, v, bw.boneIndex2, bw.weight2, ref sum, ref total, ref best, ref dominant);
                Accumulate(mats, v, bw.boneIndex3, bw.weight3, ref sum, ref total, ref best, ref dominant);

                if (total > 1e-6f && dominant >= 0)
                {
                    d.world[i] = sum / total;
                    d.category[i] = boneCategory[dominant];
                    d.exactHead[i] = boneIsHead[dominant];
                }
                else
                {
                    d.world[i] = fallback.MultiplyPoint3x4(v);
                    d.category[i] = None;
                }

                var c = d.category[i];
                if (IsTorso(c)) d.torsoCount++;
                else if (c == HumanBodyBones.LeftUpperLeg) d.leftThighCount++;
                else if (c == HumanBodyBones.RightUpperLeg) d.rightThighCount++;
                if (d.exactHead[i]) d.headCount++;
            }
            return d;
        }

        private static void Accumulate(Matrix4x4[] mats, Vector3 v, int index, float weight,
            ref Vector3 sum, ref float total, ref float best, ref int dominant)
        {
            if (weight <= 0f || index < 0 || index >= mats.Length) return;
            sum += mats[index].MultiplyPoint3x4(v) * weight;
            total += weight;
            if (weight > best)
            {
                best = weight;
                dominant = index;
            }
        }

        /// <summary>自分自身か、最も近い祖先の Humanoid ボーンを返す（揺れボーン等は親の部位に含める）。</summary>
        private static HumanBodyBones CategoryOf(Transform t, Dictionary<Transform, HumanBodyBones> boneOf,
            Dictionary<Transform, HumanBodyBones> cache)
        {
            if (t == null) return None;
            HumanBodyBones result;
            if (cache.TryGetValue(t, out result)) return result;
            result = None;
            for (var cur = t; cur != null; cur = cur.parent)
            {
                if (boneOf.TryGetValue(cur, out result)) break;
                result = None;
            }
            cache[t] = result;
            return result;
        }

        private static bool IsTorso(HumanBodyBones b)
        {
            return b == HumanBodyBones.Hips || b == HumanBodyBones.Spine ||
                   b == HumanBodyBones.Chest || b == HumanBodyBones.UpperChest;
        }

        private static bool IsArm(HumanBodyBones b)
        {
            switch (b)
            {
                case HumanBodyBones.LeftShoulder:
                case HumanBodyBones.RightShoulder:
                case HumanBodyBones.LeftUpperArm:
                case HumanBodyBones.RightUpperArm:
                case HumanBodyBones.LeftLowerArm:
                case HumanBodyBones.RightLowerArm:
                case HumanBodyBones.LeftHand:
                case HumanBodyBones.RightHand:
                    return true;
            }
            return b >= HumanBodyBones.LeftThumbProximal && b <= HumanBodyBones.RightLittleDistal;
        }

        // ------------------------------------------------------------------ 頭

        private static void MeasureHead(AvatarBodyProfile p, List<SkinnedData> all, float floorY)
        {
            // 顔メッシュ = Head ボーンに直接追従する頂点を持ち、ブレンドシェイプが最も多いメッシュ
            SkinnedData face = null;
            foreach (var d in all)
            {
                if (d.headCount < 50) continue;
                if (face == null) { face = d; continue; }
                int a = d.smr.sharedMesh.blendShapeCount, b = face.smr.sharedMesh.blendShapeCount;
                if (a > b || (a == b && d.headCount > face.headCount)) face = d;
            }

            if (face == null)
            {
                p.notes.Add("顔メッシュを特定できなかったため、身長は頭ボーンの高さから推定しました。");
                return;
            }

            float top = float.MinValue, chin = float.MaxValue;
            for (int i = 0; i < face.world.Length; i++)
            {
                if (!face.exactHead[i]) continue;
                float y = face.world[i].y;
                if (y > top) top = y;
                if (y < chin) chin = y;
            }

            p.faceMeshName = face.smr.name;
            p.height = top - floorY;
            p.heightEstimated = false;
            p.headHeight = top - chin;
        }

        // ------------------------------------------------------------------ 周囲長

        private static void MeasureGirths(AvatarBodyProfile p, List<SkinnedData> all,
            Dictionary<HumanBodyBones, Transform> bones, string bodyMeshHint, float floorY,
            Func<SkinnedMeshRenderer, int, float, SkinnedData> skinAtWeight)
        {
            SkinnedData body = null;
            if (!string.IsNullOrEmpty(bodyMeshHint))
            {
                body = all.Find(d => d.smr.name == bodyMeshHint);
                if (body == null) body = all.Find(d => d.smr.sharedMesh.name == bodyMeshHint);
                if (body == null)
                    p.notes.Add("指定された素体メッシュ「" + bodyMeshHint + "」が見つからないため、自動判定しました。");
            }

            if (body == null)
            {
                // 胴と両太ももを持つメッシュのうち、名前に body を含むものを優先
                int bestScore = -1;
                foreach (var d in all)
                {
                    if (d.torsoCount < 30 || d.leftThighCount < 10 || d.rightThighCount < 10) continue;
                    bool named = d.smr.name.IndexOf("body", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 d.smr.name.Contains("素体");
                    int score = d.torsoCount + (named ? 10000000 : 0);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        body = d;
                    }
                }
                if (body != null && bestScore < 10000000)
                    p.notes.Add("素体メッシュを名前から判定できず「" + body.smr.name +
                                "」を使用しました。衣装メッシュの場合は登録時に素体メッシュを指定してください。");
            }

            if (body == null)
            {
                p.notes.Add("素体メッシュを特定できないため、体の太さ（周囲長）は比較対象外です。");
                return;
            }

            p.bodyMeshName = body.smr.name;

            float crotch = p.crotchHeight + floorY;
            float torso = p.torsoLength;
            if (torso <= 0.01f) return;

            var buf = new List<Vector2>(512);
            Func<HumanBodyBones, bool> notArm = c => !IsArm(c);

            (float bust, float waist, float hip, float thigh) ReadGirths(SkinnedData mesh)
            {
                // ヒップ: 股関節付近で最大 / ウエスト: 胴の中ほどで最小 / バスト: 胸の高さで最大
                float hip = Extreme(mesh, crotch - 0.05f * torso, crotch + 0.20f * torso, 9, true, notArm, buf);
                float waist = Extreme(mesh, crotch + 0.25f * torso, crotch + 0.55f * torso, 9, false, notArm, buf);
                float bust = Extreme(mesh, crotch + 0.55f * torso, crotch + 0.80f * torso, 9, true, notArm, buf);
                float left = ThighGirth(mesh, bones, HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, buf);
                float right = ThighGirth(mesh, bones, HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, buf);
                float thigh = left > 0f && right > 0f ? (left + right) * 0.5f : Mathf.Max(left, right);
                return (bust, waist, hip, thigh);
            }

            (p.bust, p.waist, p.hip, p.thigh) = ReadGirths(body);

            if (!p.HasGirth)
                p.notes.Add("素体メッシュ「" + body.smr.name + "」で一部の周囲長を計測できませんでした。");

            if (p.neckHeight <= 0f) return;
            var renderer = body.smr;
            var sharedMesh = renderer.sharedMesh;
            float minimumChange = p.neckHeight * 0.001f;
            for (int index = 0; index < sharedMesh.blendShapeCount; index++)
            {
                string name = sharedMesh.GetBlendShapeName(index);
                if (!ContainsShapeName(name, ShapeRegions) || ContainsShapeName(name, ExcludedShapeNames) ||
                    name.EndsWith("off", StringComparison.OrdinalIgnoreCase)) continue;
                // 現在のスキニング計測と同じ変位で評価できる単一フレームの体型シェイプを試す。
                if (sharedMesh.GetBlendShapeFrameCount(index) != 1) continue;
                float maximum = Mathf.Min(100f, sharedMesh.GetBlendShapeFrameWeight(index, 0));
                if (maximum <= 0f) continue;
                float original = renderer.GetBlendShapeWeight(index);
                for (int step = 0; step <= 4; step++)
                {
                    float weight = maximum * step / 4f;
                    if (Mathf.Abs(weight - original) < 0.01f) continue;
                    var adjusted = skinAtWeight(renderer, index, weight);
                    if (adjusted == null) continue;
                    var (bust, waist, hip, thigh) = ReadGirths(adjusted);
                    if (Mathf.Abs(bust - p.bust) < minimumChange && Mathf.Abs(waist - p.waist) < minimumChange &&
                        Mathf.Abs(hip - p.hip) < minimumChange && Mathf.Abs(thigh - p.thigh) < minimumChange) continue;
                    p.shapeSamples.Add(new BodyShapeSample
                    {
                        shapeName = name, originalWeight = original, weight = weight,
                        bust = bust, waist = waist, hip = hip, thigh = thigh,
                    });
                }
            }
        }

        private static bool ContainsShapeName(string name, string[] fragments)
        {
            foreach (string fragment in fragments)
                if (name.IndexOf(fragment, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        private static float ThighGirth(SkinnedData body, Dictionary<HumanBodyBones, Transform> bones,
            HumanBodyBones upper, HumanBodyBones lower, List<Vector2> buf)
        {
            float y = Mathf.Lerp(bones[upper].position.y, bones[lower].position.y, 0.3f);
            return HullPerimeterAtY(body, y, c => c == upper, buf);
        }

        private static float Extreme(SkinnedData d, float yMin, float yMax, int steps, bool max,
            Func<HumanBodyBones, bool> allow, List<Vector2> buf)
        {
            float result = 0f;
            for (int i = 0; i < steps; i++)
            {
                float y = Mathf.Lerp(yMin, yMax, steps == 1 ? 0.5f : i / (float)(steps - 1));
                float g = HullPerimeterAtY(d, y, allow, buf);
                if (g <= 0f) continue;
                if (result <= 0f || (max ? g > result : g < result)) result = g;
            }
            return result;
        }

        /// <summary>
        /// 高さ y の水平面でメッシュを切った断面の凸包の周長。
        /// 凸包にすることで「メジャーを巻いた長さ」に相当し、メッシュ内側の面にも影響されない。
        /// </summary>
        private static float HullPerimeterAtY(SkinnedData d, float y, Func<HumanBodyBones, bool> allow, List<Vector2> buf)
        {
            buf.Clear();
            var tris = d.triangles;
            var w = d.world;
            var cat = d.category;
            for (int i = 0; i + 2 < tris.Length; i += 3)
            {
                int a = tris[i], b = tris[i + 1], c = tris[i + 2];
                float ya = w[a].y, yb = w[b].y, yc = w[c].y;
                if ((ya < y && yb < y && yc < y) || (ya > y && yb > y && yc > y)) continue;
                if (!allow(cat[a]) || !allow(cat[b]) || !allow(cat[c])) continue;
                AddCrossing(w[a], w[b], y, buf);
                AddCrossing(w[b], w[c], y, buf);
                AddCrossing(w[c], w[a], y, buf);
            }
            return buf.Count < 3 ? 0f : ConvexHullPerimeter(buf);
        }

        private static void AddCrossing(Vector3 p, Vector3 q, float y, List<Vector2> buf)
        {
            float dp = p.y - y, dq = q.y - y;
            if (dp * dq > 0f) return;
            float dy = q.y - p.y;
            if (Mathf.Abs(dy) < 1e-9f)
            {
                buf.Add(new Vector2(p.x, p.z));
                buf.Add(new Vector2(q.x, q.z));
                return;
            }
            float t = (y - p.y) / dy;
            buf.Add(new Vector2(p.x + (q.x - p.x) * t, p.z + (q.z - p.z) * t));
        }

        private static float ConvexHullPerimeter(List<Vector2> pts)
        {
            pts.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y));
            int n = pts.Count;
            var hull = new Vector2[n * 2];
            int k = 0;
            for (int i = 0; i < n; i++)
            {
                while (k >= 2 && Cross(hull[k - 2], hull[k - 1], pts[i]) <= 0f) k--;
                hull[k++] = pts[i];
            }
            for (int i = n - 2, lower = k + 1; i >= 0; i--)
            {
                while (k >= lower && Cross(hull[k - 2], hull[k - 1], pts[i]) <= 0f) k--;
                hull[k++] = pts[i];
            }
            // 最後の点は最初の点と同じ
            float perimeter = 0f;
            for (int i = 0; i + 1 < k; i++) perimeter += Vector2.Distance(hull[i], hull[i + 1]);
            return perimeter;
        }

        private static float Cross(Vector2 o, Vector2 a, Vector2 b)
        {
            return (a.x - o.x) * (b.y - o.y) - (a.y - o.y) * (b.x - o.x);
        }
    }
}
