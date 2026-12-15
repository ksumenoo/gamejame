using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.UI;

namespace Jam.UI
{
    public class BindingMenu : MonoBehaviour
    {
        const int PageSize = 6;
        static BindingMenu capturing;
        static int lastCaptureFrame = -1;
        public static bool ConsumesInput => capturing || lastCaptureFrame == Time.frameCount;
        RectTransform settings, panel;
        Button[] rows;
        Text status, heading;
        CanvasGroup group;
        int page, started;
        float until;
        Command? pending;
        ButtonControl release;

        static string T(string ru, string en) => GameLanguage.English ? en : ru;

        public static void Open(RectTransform settings)
        {
            var menu = settings.GetComponentInChildren<BindingMenu>(true);
            if (!menu)
            {
                var panel = MenuUI.Column(settings, "KeyBindings", 0, 0, 860f);
                panel.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
                panel.anchorMin = panel.anchorMax = new Vector2(0, 1);
                menu = panel.gameObject.AddComponent<BindingMenu>();
                menu.settings = settings;
                menu.panel = panel;
                menu.Build();
            }
            foreach (Transform child in settings) child.gameObject.SetActive(child == menu.panel);
            menu.Refresh();
        }

        void Build()
        {
            var layout = panel.GetComponent<VerticalLayoutGroup>();
            layout.spacing = 5f;
            group = gameObject.AddComponent<CanvasGroup>();
            heading = MenuUI.Label(panel, "", 48, MenuUI.Paper, MenuUI.Bold, 66f);
            status = MenuUI.Label(panel, "", 25, MenuUI.Paper, height: 40f);
            rows = new Button[PageSize];
            for (int i = 0; i < rows.Length; i++)
            {
                int row = i;
                rows[i] = MenuUI.Button(panel, "", 32, () => Begin((Command)(page * PageSize + row)));
            }
            MenuUI.Button(panel, T("Следующая страница", "Next page"), 30, () =>
            {
                page = (page + 1) % Pages;
                Refresh();
            });
            MenuUI.Button(panel, T("Сбросить клавиши", "Restore default bindings"), 30, () =>
            {
                GameControls.RestoreDefaults();
                Refresh();
            });
            MenuUI.Button(panel, T("Назад", "Back"), 36, ClosePage);
        }

        void ClosePage()
        {
            foreach (Transform child in settings) child.gameObject.SetActive(child != panel);
        }

        public static bool BackFrom(RectTransform settings)
        {
            var menu = settings ? settings.GetComponentInChildren<BindingMenu>() : null;
            if (!menu || !menu.isActiveAndEnabled) return false;
            menu.ClosePage();
            return true;
        }

        int Pages => (GameControls.Bindings.Length + PageSize - 1) / PageSize;
        string Name(Command id) => T(GameControls.Bindings[(int)id].ru, GameControls.Bindings[(int)id].en);

        void Refresh()
        {
            heading.text = T("Управление", "Controls") + $"   {page + 1}/{Pages}";
            status.text = T("Выберите действие, чтобы назначить кнопку.", "Select an action to change its binding.");
            for (int i = 0; i < rows.Length; i++)
            {
                int index = page * PageSize + i;
                rows[i].gameObject.SetActive(index < GameControls.Bindings.Length);
                if (index < GameControls.Bindings.Length)
                    rows[i].GetComponent<Text>().text = Name((Command)index) + "   —   " + GameControls.Label((Command)index);
            }
        }

        void Begin(Command id)
        {
            capturing = this;
            pending = id;
            group.interactable = false;
            started = Time.frameCount;
            until = Time.unscaledTime + 10f;
            status.text = T("Нажмите клавишу или кнопку мыши (10 с).", "Press a key or mouse button within 10 seconds.");
        }

        void Update()
        {
            if (release != null)
            {
                if (release.isPressed) return;
                Finish();
                return;
            }
            if (!pending.HasValue || Time.frameCount == started) return;
            if (Time.unscaledTime >= until) { Finish(); return; }
            if (Keyboard.current != null)
                foreach (var key in Keyboard.current.allKeys)
                    if (key.wasPressedThisFrame) { Capture(key, "<Keyboard>/"); return; }
            var mouse = Mouse.current;
            if (mouse == null) return;
            foreach (var control in mouse.allControls)
                if (control is ButtonControl button && button.parent == mouse && button != mouse.press &&
                    button.wasPressedThisFrame) { Capture(button, "<Mouse>/"); return; }
        }

        void Capture(ButtonControl button, string device)
        {
            if (!GameControls.Assign(pending.Value, device + button.name, out var conflict))
            {
                status.text = T("Кнопка занята: ", "Already assigned to: ") + Name(conflict);
                until = Time.unscaledTime + 10f;
                return;
            }
            pending = null;
            release = button;
            Refresh();
        }

        void Finish()
        {
            pending = null;
            release = null;
            capturing = null;
            lastCaptureFrame = Time.frameCount;
            group.interactable = true;
            Refresh();
        }

        void OnDisable()
        {
            if (capturing == this) Finish();
        }
    }
}
