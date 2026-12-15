using Jam.Audio;
using Jam.Player;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Jam.Gameplay
{
    /// <summary>
    /// Настройки игрока: общая громкость, музыка, звуки, чувствительность мыши, яркость.
    /// Меню вызывает Set…(), значения сохраняются в PlayerPrefs и сразу применяются,
    /// а при загрузке сцены игры применяются сами (Apply в AfterSceneLoad) — меню может быть отдельной сценой.
    /// </summary>
    public static class GameSettings
    {
        const string KeyMaster = "jam.volume.master";
        const string KeySfx = "jam.volume.sfx";
        const string KeyMouse = "jam.mouse";
        const string KeyMusic = "jam.volume.music";
        const string KeyBright = "jam.brightness";
        const string KeySmooth = "jam.smooth";
        const string KeyRetro = "jam.retroIntensity";
        static readonly int BrightnessId = Shader.PropertyToID("_JamBrightness");

        /// <summary>Вся игра, включая голос письма и музыку меню: 0…1.</summary>
        public static float Master => GamePrefs.GetFloat(KeyMaster, 1f);
        /// <summary>Звуковые эффекты игры (JamAudio): 0…1.</summary>
        public static float Sfx => GamePrefs.GetFloat(KeySfx, 1f);
        /// <summary>Множитель чувствительности мыши: 0,25…3, по умолчанию 1.</summary>
        public static float Mouse => GamePrefs.GetFloat(KeyMouse, 1f);
        /// <summary>Музыка меню и титров: 0…1.</summary>
        public static float Music => GamePrefs.GetFloat(KeyMusic, 1f);
        /// <summary>Яркость картинки: 0,6…1,8, по умолчанию 1 (множитель в шейдере вывода кадра).</summary>
        public static float Brightness => GamePrefs.GetFloat(KeyBright, 1f);

        public static event System.Action TextVisibilityChanged;
        static bool? showText, showHints;
        public static bool ShowText => (showText ??= GamePrefs.GetInt("jam.showText", 1) != 0);
        public static bool ShowHints => (showHints ??= GamePrefs.GetInt("jam.showHints", 1) != 0);

        public static void SetShowText(bool value)
        {
            showText = value;
            SaveTextOption("jam.showText", value);
        }

        public static void SetShowHints(bool value)
        {
            showHints = value;
            SaveTextOption("jam.showHints", value);
        }

        static void SaveTextOption(string key, bool value)
        {
            GamePrefs.SetInt(key, value ? 1 : 0);
            GamePrefs.Save();
            TextVisibilityChanged?.Invoke();
        }

        public static bool Smooth => GamePrefs.HasKey(KeySmooth)
            ? GamePrefs.GetInt(KeySmooth) != 0
            : GamePrefs.HasKey(KeyRetro) && GamePrefs.GetFloat(KeyRetro) <= 0f;

        public static void SetSmooth(bool on)
        {
            GamePrefs.SetInt(KeySmooth, on ? 1 : 0);
            GamePrefs.Save();
            Apply();
        }

        public static void SetMaster(float v) { GamePrefs.SetFloat(KeyMaster, Mathf.Clamp01(v)); Apply(); }
        public static void SetSfx(float v) { GamePrefs.SetFloat(KeySfx, Mathf.Clamp01(v)); Apply(); }
        public static void SetMouse(float v) { GamePrefs.SetFloat(KeyMouse, Mathf.Clamp(v, 0.25f, 3f)); Apply(); }
        public static void SetMusic(float v) { GamePrefs.SetFloat(KeyMusic, Mathf.Clamp01(v)); Apply(); }
        public static void SetBrightness(float v) { GamePrefs.SetFloat(KeyBright, Mathf.Clamp(v, 0.6f, 1.8f)); Apply(); }

        /// <summary>Громкость музыки с учётом настройки — для тех, кто сам ставит громкость своему источнику (титры).</summary>
        public static float MusicVolume(float baseVolume) => baseVolume * Music;

        const float MenuMusicBase = 0.6f;

        static float s_baseLook = -1f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        internal static void ResetStatics()
        {
            s_baseLook = -1f;
            showText = showHints = null;
        }

        /// <summary>AfterSceneLoad срабатывает только для первой сцены — дальше применяем на каждую загрузку (меню → игра).</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Init()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            Apply();
        }

        static void OnSceneLoaded(Scene s, LoadSceneMode m) => Apply();

        public static void Apply()
        {
            AudioListener.volume = Master;
            Shader.SetGlobalFloat(BrightnessId, Brightness);
            var level = Object.FindAnyObjectByType<LevelSettings>();
            if (level) level.ApplySnap();
            var menuMusic = GameObject.Find("MenuMusic");
            if (menuMusic && menuMusic.TryGetComponent<AudioSource>(out var ms)) ms.volume = MenuMusicBase * Music;
            if (JamAudio.Instance) JamAudio.Instance.masterVolume = Sfx;
            GameMusic.ApplyVolume();
            var fpc = Object.FindAnyObjectByType<FirstPersonController>();
            if (fpc)
            {
                if (s_baseLook < 0f) s_baseLook = fpc.lookSensitivity;
                fpc.lookSensitivity = s_baseLook * Mouse;
            }
        }

        /// <summary>Пауза: стоп времени, игрок не двигается, курсор свободен. Снять паузу — Pause(false).</summary>
        public static void Pause(bool on)
        {
            Time.timeScale = on ? 0f : 1f;
            AudioListener.pause = on;
            var fpc = Object.FindAnyObjectByType<FirstPersonController>();
            if (fpc) fpc.InputLocked = on;
#if UNITY_WEBGL && !UNITY_EDITOR
            if (on) FirstPersonController.LockCursor(false); // в браузере курсор захватит следующий клик игрока
#else
            FirstPersonController.LockCursor(!on);
#endif
        }
    }
}
