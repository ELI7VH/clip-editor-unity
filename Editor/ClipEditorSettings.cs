using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditorInternal;

namespace WaveLoop.ClipEditor
{
    // Preferences > Clip Editor, and Tools > Clip Editor.
    // Enabled / Thumbnails are per machine (EditorPrefs). "Replace AudioClip inspector" off adds the CLIP_EDITOR_OFF
    // define for the active build target: the custom editor is then not compiled at all, so another plugin's
    // AudioClip inspector (or Unity's own) takes the slot.
    public static class ClipEditorSettings
    {
        public const string OFF_DEFINE = "CLIP_EDITOR_OFF";
        private const string PREF = "WaveLoop.ClipEditor.";
        private const string MENU = "Tools/Clip Editor/";

        public static bool Enabled
        {
            get => EditorPrefs.GetBool(PREF + "Enabled", true);
            set { EditorPrefs.SetBool(PREF + "Enabled", value); Refresh(); }
        }

        public static bool Thumbnails
        {
            get => EditorPrefs.GetBool(PREF + "Thumbnails", true);
            set { EditorPrefs.SetBool(PREF + "Thumbnails", value); Refresh(); }
        }

        // The preview shows the FFT waterfall instead of the waveform.
        public static bool Fft
        {
            get => EditorPrefs.GetBool(PREF + "Fft", false);
            set { EditorPrefs.SetBool(PREF + "Fft", value); Refresh(); }
        }

        // Waveforms drawn single-pole (amplitude up from the bottom) instead of centred.
        public static bool SinglePole
        {
            get => EditorPrefs.GetBool(PREF + "SinglePole", false);
            set { EditorPrefs.SetBool(PREF + "SinglePole", value); Refresh(); }
        }

        private static NamedBuildTarget Target =>
            NamedBuildTarget.FromBuildTargetGroup(EditorUserBuildSettings.selectedBuildTargetGroup);

        public static bool ReplaceInspector
        {
            get => !Defines().Contains(OFF_DEFINE);
            set
            {
                List<string> defines = Defines();
                defines.Remove(OFF_DEFINE);
                if (!value)
                    defines.Add(OFF_DEFINE);
                PlayerSettings.SetScriptingDefineSymbols(Target, string.Join(";", defines)); // recompiles
            }
        }

        private static List<string> Defines() =>
            PlayerSettings.GetScriptingDefineSymbols(Target).Split(';').Where(d => d.Length > 0).ToList();

        private static void Refresh()
        {
            InternalEditorUtility.RepaintAllViews();
            EditorApplication.RepaintProjectWindow();
        }

        [MenuItem(MENU + "Enabled", priority = 1)]
        private static void ToggleEnabled() => Enabled = !Enabled;

        [MenuItem(MENU + "Enabled", true)]
        private static bool ToggleEnabledCheck()
        {
            Menu.SetChecked(MENU + "Enabled", Enabled);
            return true;
        }

        [MenuItem(MENU + "Thumbnails", priority = 2)]
        private static void ToggleThumbnails() => Thumbnails = !Thumbnails;

        [MenuItem(MENU + "Thumbnails", true)]
        private static bool ToggleThumbnailsCheck()
        {
            Menu.SetChecked(MENU + "Thumbnails", Thumbnails);
            return true;
        }

        [MenuItem(MENU + "Replace AudioClip Inspector", priority = 20)]
        private static void ToggleReplace() => ReplaceInspector = !ReplaceInspector;

        [MenuItem(MENU + "Replace AudioClip Inspector", true)]
        private static bool ToggleReplaceCheck()
        {
            Menu.SetChecked(MENU + "Replace AudioClip Inspector", ReplaceInspector);
            return true;
        }

        [SettingsProvider]
        private static SettingsProvider Provider() => new SettingsProvider("Preferences/Clip Editor", SettingsScope.User)
        {
            keywords = new[] { "audio", "clip", "trim", "waveform", "thumbnail" },
            guiHandler = _ =>
            {
                bool enabled = EditorGUILayout.Toggle("Enabled", Enabled);
                if (enabled != Enabled)
                    Enabled = enabled;
                bool thumbnails = EditorGUILayout.Toggle("Thumbnails", Thumbnails);
                if (thumbnails != Thumbnails)
                    Thumbnails = thumbnails;
                bool replace = EditorGUILayout.Toggle("Replace AudioClip Inspector", ReplaceInspector);
                if (replace != ReplaceInspector)
                    ReplaceInspector = replace;
            },
        };
    }
}
