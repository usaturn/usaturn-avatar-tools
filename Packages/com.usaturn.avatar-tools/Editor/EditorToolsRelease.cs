using UnityEditor;
using UnityEngine;

namespace Usaturn.EditorTools
{
    internal static class EditorToolsRelease
    {
        private static readonly string DisplayName = GetDisplayName();

        private static string GetDisplayName()
        {
            var package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(EditorToolsRelease).Assembly);
            return package == null ? "Usaturn Avatar Tools" : $"{package.displayName} V{package.version}";
        }

        internal static void DrawFooter(string message = null, GUIStyle messageStyle = null)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                if (string.IsNullOrEmpty(message))
                    GUILayout.FlexibleSpace();
                else
                    GUILayout.Label(message, messageStyle ?? EditorStyles.miniLabel,
                        GUILayout.MinWidth(0f), GUILayout.ExpandWidth(true));

                GUILayout.Label(DisplayName, EditorStyles.miniBoldLabel, GUILayout.ExpandWidth(false));
            }
        }
    }
}
