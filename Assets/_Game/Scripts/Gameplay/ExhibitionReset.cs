using UnityEngine;
using UnityEngine.InputSystem;
using Jam.Gameplay;

namespace Jam
{
    // Reserved staff shortcut. Runs even while an album or the pause menu stops game time.
    public sealed class ExhibitionReset : MonoBehaviour
    {
        float held;
        float deadline;
        bool resetting;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Install()
        {
            if (!GamePrefs.Exhibition) return;
            var host = new GameObject("ExhibitionReset");
            DontDestroyOnLoad(host);
            host.AddComponent<ExhibitionReset>();
        }

        void OnApplicationFocus(bool focus)
        {
            if (!focus) Cancel();
        }

        void Cancel() => held = deadline = 0f;

        void Update()
        {
            var keys = Keyboard.current;
            if (resetting || !Application.isFocused || keys == null) { Cancel(); return; }
            if (deadline > 0f)
            {
                if (Time.unscaledTime >= deadline || keys.escapeKey.wasPressedThisFrame) Cancel();
                else if (keys.f11Key.wasPressedThisFrame) Confirm();
                return;
            }
            if (!keys.ctrlKey.isPressed || !keys.shiftKey.isPressed || !keys.f12Key.isPressed)
            {
                held = 0f;
                return;
            }
            held += Mathf.Min(Time.unscaledDeltaTime, 0.1f);
            if (held >= 1.5f) deadline = Time.unscaledTime + 5f;
        }

        void Confirm()
        {
            if (!GamePrefs.Exhibition || resetting || deadline <= 0f) return;
            Cancel();
            resetting = true;
            UnityEngine.SceneManagement.SceneManager.sceneLoaded += AfterReset;
            GamePrefs.ResetVisitor();
            GameSession.ReturnToMenu();
        }

        void AfterReset(UnityEngine.SceneManagement.Scene scene, UnityEngine.SceneManagement.LoadSceneMode mode)
        {
            UnityEngine.SceneManagement.SceneManager.sceneLoaded -= AfterReset;
            resetting = false;
        }

        void OnDestroy() => UnityEngine.SceneManagement.SceneManager.sceneLoaded -= AfterReset;

        void OnGUI()
        {
            if (deadline <= 0f) return;
            float width = Mathf.Min(580f, Screen.width - 16f);
            GUI.depth = -100;
            GUI.Box(new Rect((Screen.width - width) / 2, 12, width, 60),
                "Новый посетитель?  F11 — сбросить сеанс / Esc — отменить\n" +
                "Next visitor?  F11 — reset session / Esc — cancel");
        }
    }
}