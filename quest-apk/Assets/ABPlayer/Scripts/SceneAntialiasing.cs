using UnityEngine;
using UnityEngine.XR;

namespace ABPlayer
{
    public static class SceneAntialiasing
    {
        const string PreferenceKey = "ABPlayer.Quest3.SceneMSAA";
        const int Samples = 2;

        public static bool Available => Application.isEditor ||
            (Application.platform == RuntimePlatform.Android &&
             OVRManager.systemHeadsetType == OVRManager.SystemHeadsetType.Meta_Quest_3);
        public static bool Enabled { get; private set; }
        public static bool EnabledAtStartup { get; private set; }
        public static bool RestartRequired => Enabled != EnabledAtStartup;

        // OpenXR starts before the splash screen. Only request a swapchain change at launch,
        // never on a settings click, a scene transition or a headset focus event.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Initialize()
        {
            EnabledAtStartup = Enabled = Available &&
                (Application.isEditor || PlayerPrefs.GetInt(PreferenceKey, 1) == 1);
            if (Application.isEditor || !Enabled || QualitySettings.antiAliasing == Samples) return;
            QualitySettings.antiAliasing = Samples;
            XRDevice.UpdateEyeTextureMSAASetting();
        }

        internal static void Toggle()
        {
            if (!Available) return;
            Enabled = !Enabled;
            if (Application.isEditor) return;
            PlayerPrefs.SetInt(PreferenceKey, Enabled ? 1 : 0);
            PlayerPrefs.Save();
        }
    }
}
