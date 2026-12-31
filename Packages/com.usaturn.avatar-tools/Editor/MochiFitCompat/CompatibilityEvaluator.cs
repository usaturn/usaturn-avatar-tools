using System;
using System.Collections.Generic;
using UnityEngine;

namespace Usaturn.EditorTools.MochiFitCompat
{
    public class CompatItem
    {
        public string group;
        public string label;
        public string sourceText;
        public string targetText;
        public bool available;
        public float diff;      // 変換先 / 変換元 - 1（正なら変換先の方が大きい）
        public float penalty;   // 0（問題なし）～ 1（大きく違う）
        public float weight;    // この項目だけでスコアを最大どれだけ下げるか
        public string caution;  // penalty > 0 のときの注意文
    }

    public class CompatResult
    {
        public int score;                 // 0～100（衣装の相性の目安）
        public string verdict;
        public bool girthCompared;        // 体の太さまで比較できたか
        public CompatibilityAdjustment adjustment;
        public CircumferenceAdjustment circumferenceAdjustment;
        public int? AdjustedScore => adjustment?.score ?? circumferenceAdjustment?.score;
        public List<CompatItem> items = new List<CompatItem>();
        public List<CompatItem> cautions = new List<CompatItem>();  // 影響の大きい順
    }

    public class CompatibilityAdjustment
    {
        public int score;
        public bool adjustSource;
        public BodyShapeSample sample;
    }

    public class CircumferenceAdjustment
    {
        public string girthName;
        public int score;
        public float sourceGirth, sourceGoal;
        public float targetGirth, targetGoal;
    }

    /// <summary>
    /// 首から下の体型比率から、衣装の変換が破綻しにくいかの目安を出す。
    /// 各項目は長さ同士の比率なので、アバター全体を一様に拡縮してもスコアは変わらない。
    /// 各項目は「差が tolerance 以下なら減点なし、fail 以上で最大減点」とし、
    /// スコア = 100 × Π(1 - weight × penalty)。
    /// しきい値と重みは経験則なので、実際の変換結果に合わせて下の表を調整してよい。
    /// </summary>
    public static class CompatibilityEvaluator
    {
        private class Metric
        {
            public string group, label;
            public Func<AvatarBodyProfile, float> value;   // 0 以下は「計測不可」
            public Func<AvatarBodyProfile, string> text;
            public Func<BodyShapeSample, float> sampleGirth;
            public string girthName;
            public float tolerance, fail, weight;
            public string moreWord, lessWord;              // 変換先の方が大きい/小さいときの言い方
            public string advice;
        }

        private static string Cm(float m) { return (m * 100f).ToString("0.0") + " cm"; }
        private static string Pct(float r) { return (r * 100f).ToString("0.0") + "%"; }
        private static float Ratio(float a, float b) { return a > 0f && b > 0f ? a / b : 0f; }

        private static readonly Metric[] Metrics =
        {
            new Metric
            {
                group = "縦の比率", label = "脚の長さ（首下比）",
                value = p => Ratio(p.legLength, p.neckHeight),
                text = p => Cm(p.legLength) + " / " + Pct(Ratio(p.legLength, p.neckHeight)),
                tolerance = 0.03f, fail = 0.12f, weight = 0.60f,
                moreWord = "長い", lessWord = "短い",
                advice = "脚と胴のバランスが違うため、スカート・パンツ・ソックスの丈や、トップスの丈・ウエスト位置が合わなくなりやすい組み合わせです。",
            },
            new Metric
            {
                group = "縦の比率", label = "太もも：すね",
                value = p => Ratio(p.upperLegLength, p.lowerLegLength),
                text = p => Ratio(p.upperLegLength, p.lowerLegLength).ToString("0.00"),
                tolerance = 0.06f, fail = 0.25f, weight = 0.25f,
                moreWord = "太ももが長い", lessWord = "太ももが短い",
                advice = "膝の位置が相対的に違うため、ニーソックス・ブーツ・膝丈の裾がズレやすくなります。",
            },
            new Metric
            {
                group = "横の比率", label = "肩幅（首下比）",
                value = p => Ratio(p.shoulderWidth, p.neckHeight),
                text = p => Cm(p.shoulderWidth) + " / " + Pct(Ratio(p.shoulderWidth, p.neckHeight)),
                tolerance = 0.06f, fail = 0.25f, weight = 0.30f,
                moreWord = "広い", lessWord = "狭い",
                advice = "肩・袖の付け根・脇まわりが破綻しやすくなります。",
            },
            new Metric
            {
                group = "横の比率", label = "股関節の幅（首下比）",
                value = p => Ratio(p.hipJointWidth, p.neckHeight),
                text = p => Cm(p.hipJointWidth) + " / " + Pct(Ratio(p.hipJointWidth, p.neckHeight)),
                tolerance = 0.08f, fail = 0.30f, weight = 0.20f,
                moreWord = "広い", lessWord = "狭い",
                advice = "股まわり（ショーツ・パンツの股下・スカートの腰回り）が破綻しやすくなります。",
            },
            new Metric
            {
                group = "腕", label = "腕の長さ（首下比）",
                value = p => Ratio(p.ArmLength, p.neckHeight),
                text = p => Cm(p.ArmLength) + " / " + Pct(Ratio(p.ArmLength, p.neckHeight)),
                tolerance = 0.05f, fail = 0.20f, weight = 0.30f,
                moreWord = "長い", lessWord = "短い",
                advice = "袖丈・手袋・アームカバーがズレやすくなります。",
            },
            new Metric
            {
                group = "腕", label = "上腕：前腕",
                value = p => Ratio(p.upperArmLength, p.lowerArmLength),
                text = p => Ratio(p.upperArmLength, p.lowerArmLength).ToString("0.00"),
                tolerance = 0.08f, fail = 0.30f, weight = 0.15f,
                moreWord = "上腕が長い", lessWord = "上腕が短い",
                advice = "肘の位置が相対的に違うため、袖やアームカバーの肘まわりがズレやすくなります。",
            },
            new Metric
            {
                group = "体の太さ", label = "バスト（首下比）",
                girthName = "バスト",
                value = p => Ratio(p.bust, p.neckHeight),
                sampleGirth = s => s.bust,
                text = p => p.bust > 0f ? Cm(p.bust) + " / " + Pct(Ratio(p.bust, p.neckHeight)) : "-",
                tolerance = 0.06f, fail = 0.25f, weight = 0.35f,
                moreWord = "大きい", lessWord = "小さい",
                advice = "胸元の貫通や浮き、模様の伸びが起きやすくなります。",
            },
            new Metric
            {
                group = "体の太さ", label = "ウエスト（首下比）",
                girthName = "ウエスト",
                value = p => Ratio(p.waist, p.neckHeight),
                sampleGirth = s => s.waist,
                text = p => p.waist > 0f ? Cm(p.waist) + " / " + Pct(Ratio(p.waist, p.neckHeight)) : "-",
                tolerance = 0.06f, fail = 0.25f, weight = 0.30f,
                moreWord = "太い", lessWord = "細い",
                advice = "腰回りの貫通や浮き、ベルト・コルセット類の変形が起きやすくなります。",
            },
            new Metric
            {
                group = "体の太さ", label = "ヒップ（首下比）",
                girthName = "ヒップ",
                value = p => Ratio(p.hip, p.neckHeight),
                sampleGirth = s => s.hip,
                text = p => p.hip > 0f ? Cm(p.hip) + " / " + Pct(Ratio(p.hip, p.neckHeight)) : "-",
                tolerance = 0.06f, fail = 0.25f, weight = 0.35f,
                moreWord = "大きい", lessWord = "小さい",
                advice = "お尻まわりの貫通、スカートの広がり方や裾の高さの変化が起きやすくなります。",
            },
            new Metric
            {
                group = "体の太さ", label = "太もも周り（首下比）",
                girthName = "太もも",
                value = p => Ratio(p.thigh, p.neckHeight),
                sampleGirth = s => s.thigh,
                text = p => p.thigh > 0f ? Cm(p.thigh) + " / " + Pct(Ratio(p.thigh, p.neckHeight)) : "-",
                tolerance = 0.08f, fail = 0.30f, weight = 0.25f,
                moreWord = "太い", lessWord = "細い",
                advice = "ソックス・ガーター・ショートパンツの裾などで貫通や食い込みが起きやすくなります。",
            },
        };

        public static CompatResult Evaluate(AvatarBodyProfile source, AvatarBodyProfile target)
        {
            var result = new CompatResult { girthCompared = source.HasGirth && target.HasGirth };
            double keep = 1.0;
            Metric bestGirth = null;
            float bestImpact = 0f;

            foreach (var m in Metrics)
            {
                float a = m.value(source), b = m.value(target);
                var item = new CompatItem
                {
                    group = m.group,
                    label = m.label,
                    sourceText = m.text(source),
                    targetText = m.text(target),
                    weight = m.weight,
                    available = a > 0f && b > 0f,
                };

                if (item.available)
                {
                    item.diff = b / a - 1f;
                    item.penalty = Penalty(m, a, b);
                    float impact = m.weight * item.penalty;
                    keep *= 1.0 - impact;

                    if (item.penalty > 0f)
                    {
                        item.caution = "変換先の方が「" + m.label + "」が" + (item.diff > 0f ? m.moreWord : m.lessWord) +
                                       "（" + item.diff.ToString("+0.0%;-0.0%") + "）。" + m.advice;
                        result.cautions.Add(item);
                        // 最大減点に達する体型差は、実測したシェイプで改善できた場合だけ提案する。
                        if (m.girthName != null && item.penalty < 1f && impact > bestImpact)
                        {
                            bestGirth = m;
                            bestImpact = impact;
                        }
                    }
                }
                result.items.Add(item);
            }

            result.cautions.Sort((x, y) => (y.weight * y.penalty).CompareTo(x.weight * x.penalty));
            result.score = ToScore(keep);
            result.verdict = Verdict(result.score);
            if (bestGirth != null)
            {
                // この周囲長の比率だけをそろえた場合のスコア。他の項目の減点はそのまま残す。
                int estimate = ToScore(keep / (1.0 - bestImpact));
                if (estimate > result.score)
                {
                    float sourceRatio = bestGirth.value(source), targetRatio = bestGirth.value(target);
                    result.circumferenceAdjustment = new CircumferenceAdjustment
                    {
                        girthName = bestGirth.girthName,
                        score = estimate,
                        sourceGirth = sourceRatio * source.neckHeight,
                        sourceGoal = targetRatio * source.neckHeight,
                        targetGirth = targetRatio * target.neckHeight,
                        targetGoal = sourceRatio * target.neckHeight,
                    };
                }
            }
            if (result.score < 100)
            {
                // 同点・同じ変更量では、衣装が対応する変換元を維持できる変換先側を優先する。
                FindAdjustment(source, target, false, result);
                FindAdjustment(source, target, true, result);
            }
            return result;
        }

        private static void FindAdjustment(AvatarBodyProfile source, AvatarBodyProfile target,
            bool adjustSource, CompatResult result)
        {
            var avatar = adjustSource ? source : target;
            if (!avatar.shapeSamplesMeasured || avatar.shapeSamples == null) return;

            foreach (var sample in avatar.shapeSamples)
            {
                if (sample == null) continue;
                int score = ScoreWithSample(source, target, adjustSource, sample);
                if (score <= result.score) continue;

                var best = result.adjustment;
                if (best != null && (score < best.score || (score == best.score &&
                    Mathf.Abs(sample.weight - sample.originalWeight) >= Mathf.Abs(best.sample.weight - best.sample.originalWeight))))
                    continue;

                result.adjustment = new CompatibilityAdjustment { score = score, adjustSource = adjustSource, sample = sample };
            }
        }

        private static int ScoreWithSample(AvatarBodyProfile source, AvatarBodyProfile target,
            bool adjustSource, BodyShapeSample sample)
        {
            double keep = 1.0;
            foreach (var m in Metrics)
            {
                float a = m.value(source), b = m.value(target);
                if (a <= 0f || b <= 0f) continue;
                if (m.sampleGirth != null)
                {
                    float girth = m.sampleGirth(sample);
                    // 計測に失敗した項目を外すことでスコアが上がる候補は採用しない。
                    if (!(girth > 0f)) return 0;
                    if (adjustSource) a = girth / source.neckHeight;
                    else b = girth / target.neckHeight;
                }
                keep *= 1.0 - m.weight * Penalty(m, a, b);
            }
            return ToScore(keep);
        }

        private static float Penalty(Metric metric, float source, float target)
        {
            float difference = Mathf.Abs(Mathf.Log(target / source));
            return Mathf.Clamp01((difference - metric.tolerance) / (metric.fail - metric.tolerance));
        }

        private static int ToScore(double keep) => Mathf.Clamp(Mathf.RoundToInt((float)(keep * 100.0)), 0, 100);

        public static string Verdict(int score)
        {
            if (score >= 80) return "成功しやすい";
            if (score >= 60) return "おおむね成功（一部手直しの可能性あり）";
            if (score >= 40) return "失敗しやすい箇所あり";
            return "失敗しやすい";
        }

        public static Color ScoreColor(int score)
        {
            if (score >= 80) return new Color(0.30f, 0.75f, 0.35f);
            if (score >= 60) return new Color(0.80f, 0.75f, 0.20f);
            if (score >= 40) return new Color(0.95f, 0.55f, 0.15f);
            return new Color(0.90f, 0.30f, 0.25f);
        }
    }
}
