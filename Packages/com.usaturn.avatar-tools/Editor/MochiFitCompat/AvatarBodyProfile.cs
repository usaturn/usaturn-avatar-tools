using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Usaturn.EditorTools.MochiFitCompat
{
    public enum AvatarGender { Female = 0, Male = 1 }

    /// <summary>登録済みアバター1体分の体型データ。長さの単位はすべてメートル。</summary>
    [Serializable]
    public class AvatarBodyProfile
    {
        public string id;
        public string displayName;
        public AvatarGender gender = AvatarGender.Female;
        public string sourcePath;      // 計測元アセットのパス（シーン上のオブジェクトの場合は空）
        public string bodyMeshName;    // 周囲長の計測に使った素体メッシュ
        public string bodyMeshHint;    // 登録時にユーザーが指定したメッシュ名（自動判定なら空）
        public string faceMeshName;
        public string measuredAt;

        // 骨格
        public float height;           // 頭頂の高さ
        public bool heightEstimated;   // 頭頂をメッシュから取れず推定した場合 true
        public float headHeight;       // あご～頭頂（0 = 計測不可）
        public float neckHeight;       // 床～首ボーン
        public float crotchHeight;     // 床～股関節
        public float upperLegLength;
        public float lowerLegLength;
        public float legLength;        // 太もも + すね + 足首の高さ
        public float torsoLength;      // 股関節～首
        public float shoulderWidth;    // 左右の上腕付け根の距離
        public float hipJointWidth;    // 左右の股関節の距離
        public float upperArmLength;
        public float lowerArmLength;

        // 素体メッシュの周囲長（0 = 計測不可）
        public float bust;
        public float waist;
        public float hip;
        public float thigh;

        public bool shapeSamplesMeasured;
        public List<BodyShapeSample> shapeSamples = new List<BodyShapeSample>();
        public List<string> notes = new List<string>();

        public bool HasGirth => bust > 0f && waist > 0f && hip > 0f;
        public float ArmLength => upperArmLength + lowerArmLength;
    }

    [Serializable]
    public class BodyShapeSample
    {
        public string shapeName;
        public float originalWeight;
        public float weight;
        public float bust;
        public float waist;
        public float hip;
        public float thigh;
    }

    [Serializable]
    internal class ProfileFile
    {
        public int version = 1;
        public List<AvatarBodyProfile> avatars = new List<AvatarBodyProfile>();
    }

    /// <summary>
    /// 登録データの保存先。Unityプロジェクトをまたいで使えるよう、ユーザーフォルダに保存する。
    /// </summary>
    public static class ProfileStore
    {
        public static string FilePath
        {
            get
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MochiFitCompat");
                return Path.Combine(dir, "avatars.json");
            }
        }

        public static List<AvatarBodyProfile> Load()
        {
            return LoadFrom(FilePath);
        }

        public static List<AvatarBodyProfile> LoadFrom(string path)
        {
            try
            {
                if (!File.Exists(path)) return new List<AvatarBodyProfile>();
                var file = JsonUtility.FromJson<ProfileFile>(File.ReadAllText(path));
                if (file == null || file.avatars == null) return new List<AvatarBodyProfile>();
                foreach (var p in file.avatars)
                {
                    if (string.IsNullOrEmpty(p.id)) p.id = Guid.NewGuid().ToString("N");
                    if (p.notes == null) p.notes = new List<string>();
                    if (p.gender != AvatarGender.Male) p.gender = AvatarGender.Female;
                }
                return file.avatars;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[MochiFitCompat] 登録データを読み込めませんでした: " + path + "\n" + e.Message);
                return new List<AvatarBodyProfile>();
            }
        }

        public static void Save(List<AvatarBodyProfile> profiles)
        {
            SaveTo(FilePath, profiles);
        }

        public static void SaveTo(string path, List<AvatarBodyProfile> profiles)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var file = new ProfileFile { avatars = profiles };
            File.WriteAllText(path, JsonUtility.ToJson(file, true));
        }
    }
}
