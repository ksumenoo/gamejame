using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Jam
{
    public enum Command
    {
        Forward, Backward, Left, Right, ForwardAlt, BackwardAlt, LeftAlt, RightAlt,
        Run, Sneak, Use, Tripod, Obscura, Flash, Album, Previous, Next, Pause, Back, Skip, Confirm, FastCredits
    }

    public static class GameControls
    {
        const int Play = 1, Book = 2, Menu = 4, Letter = 8, Credits = 16;
        public readonly struct Binding
        {
            public readonly string ru, en, path;
            public readonly int contexts;
            public Binding(string ru, string en, string control, int contexts)
            {
                this.ru = ru;
                this.en = en;
                path = control.Contains("/") ? control : "<Keyboard>/" + control;
                this.contexts = contexts;
            }
        }
        public static readonly Binding[] Bindings =
        {
            new("Вперёд", "Move forward", "w", Play),
            new("Назад", "Move backward", "s", Play),
            new("Влево", "Move left", "a", Play),
            new("Вправо", "Move right", "d", Play),
            new("Вперёд (доп.)", "Move forward (alt.)", "upArrow", Play),
            new("Назад (доп.)", "Move backward (alt.)", "downArrow", Play),
            new("Влево (доп.)", "Move left (alt.)", "leftArrow", Play),
            new("Вправо (доп.)", "Move right (alt.)", "rightArrow", Play),
            new("Бег", "Run", "leftShift", Play),
            new("Красться", "Sneak", "c", Play),
            new("Действие / заслонка", "Interact / shutter", "e", Play | Letter),
            new("Поставить / забрать камеру", "Set up / pick up camera", "f", Play),
            new("Смотреть в обскуру", "Look through camera obscura", "<Mouse>/rightButton", Play),
            new("Вспышка магния", "Magnesium flash", "<Mouse>/leftButton", Play),
            new("Альбом", "Album", "j", Play | Book),
            new("Предыдущая страница", "Previous page", "leftArrow", Book),
            new("Следующая страница", "Next page", "rightArrow", Book),
            new("Пауза", "Pause", "tab", Play | Menu),
            new("Назад / закрыть", "Back / close", "escape", Play | Book | Menu | Letter),
            new("Пропустить письмо", "Skip letter", "space", Letter),
            new("Подтвердить письмо", "Continue letter", "enter", Letter),
            new("Ускорить титры", "Fast-forward credits", "space", Credits)
        };
        static readonly InputAction[] actions = new InputAction[Bindings.Length];
        static readonly string[] labels = new string[Bindings.Length];
        static string Pref(Command id) => "jam.binding." + id;
        public static string Path(Command id)
        {
            var fallback = Bindings[(int)id].path;
            if (id == Command.Sneak && PlayerPrefs.HasKey("jam.sneakKey"))
                fallback = "<Keyboard>/" + "cvxq"[Mathf.Clamp(PlayerPrefs.GetInt("jam.sneakKey"), 0, 3)];
            return PlayerPrefs.GetString(Pref(id), fallback);
        }

        static InputAction Action(Command id)
        {
            var action = actions[(int)id];
            if (action != null) return action;
            action = new InputAction(id.ToString(), InputActionType.Button, Path(id));
            actions[(int)id] = action;
            action.Enable();
            return action;
        }

        public static bool Pressed(Command id) => Action(id).WasPressedThisFrame();
        public static bool Held(Command id) => Action(id).IsPressed();
        public static string Label(Command id)
        {
            return labels[(int)id] ??= ReadLabel(id);
        }

        static string ReadLabel(Command id)
        {
            var path = Action(id).bindings[0].effectivePath;
            switch (path)
            {
                case "<Mouse>/leftButton": return GameLanguage.English ? "LMB" : "ЛКМ";
                case "<Mouse>/rightButton": return GameLanguage.English ? "RMB" : "ПКМ";
            }
            return InputControlPath.ToHumanReadableString(path, InputControlPath.HumanReadableStringOptions.OmitDevice);
        }

        public static bool Assign(Command id, string path, out Command conflict)
        {
            for (int i = 0; i < Bindings.Length; i++)
            {
                conflict = (Command)i;
                if (id != conflict && (Bindings[(int)id].contexts & Bindings[i].contexts) != 0 &&
                    string.Equals(path, Path(conflict), StringComparison.OrdinalIgnoreCase)) return false;
            }
            conflict = id;
            PlayerPrefs.SetString(Pref(id), path);
            UpdateBinding(id);
            PlayerPrefs.Save();
            return true;
        }

        static void UpdateBinding(Command id)
        {
            actions[(int)id]?.ApplyBindingOverride(0, Path(id));
            labels[(int)id] = null;
            GameLanguage.InvalidateControls();
        }

        public static void ClearLabels() => Array.Clear(labels, 0, labels.Length);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void EnableActions()
        {
            for (int i = 0; i < actions.Length; i++) Action((Command)i);
        }

        public static void RestoreDefaults()
        {
            PlayerPrefs.DeleteKey("jam.sneakKey");
            for (int i = 0; i < Bindings.Length; i++)
            {
                PlayerPrefs.DeleteKey(Pref((Command)i));
                UpdateBinding((Command)i);
            }
            PlayerPrefs.Save();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Reset()
        {
            foreach (var action in actions) action?.Dispose();
            Array.Clear(actions, 0, actions.Length);
            ClearLabels();
            GameLanguage.InvalidateControls();
        }
    }
}
