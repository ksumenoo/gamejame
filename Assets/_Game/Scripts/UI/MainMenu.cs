using DG.Tweening;
using Jam.Gameplay;
using Jam.Player;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Jam.UI
{
    /// <summary>
    /// Главное меню (сцена MainMenu): Новая игра / Продолжить / Настройки / Помощь / Об игре / Выход.
    /// «Продолжить» — с последней проявки (SaveGame), неактивно без сохранения. «Выход» — только в Windows-версии:
    /// в браузере выйти из игры нельзя. Интерфейс собирается кодом. Фон — арт художника Resources/Menu/menu_bg,
    /// если он есть, иначе то, что видит камера сцены (Tools → Jam → Build Menu Scene).
    /// Тексты «Помощи» и «Об игре» — здесь же, ниже (HelpText, ControlsText, AboutText).
    /// </summary>
    public class MainMenu : MonoBehaviour
    {
        [Tooltip("Слева сверху: координаты колонки меню (от левого края, от середины экрана вверх).")]
        public Vector2 columnPos = new(150f, 300f);

        public static string HelpText =>
            GameLanguage.Get("Чтобы упокоить Маргарет, повторите и проявите шесть кадров из семейного альбома. Откройте его на J после учебного снимка. Первые четыре кадра доступны в любом порядке.\n\n") +
            GameLanguage.Get("• Обскура ПКМ - камера в руках. Мир в ней перевернут и показывает больше, чем человеческий глаз: людей из прошлого и Маргарет.\n") +
            GameLanguage.Get("• Найдите место, откуда сцена из прошлого видна в обскуре целиком. Поставьте туда штатив F и откройте заслонку E.\n") +
            GameLanguage.Get("• Пока идёт выдержка, оставайтесь рядом. В темноте выдержка идёт вдвое дольше, канделябры можно зажечь E.\n") +
            GameLanguage.Get("• На долгой выдержке живые смазываются, а мёртвые выходят резкими.\n") +
            GameLanguage.Get("• Заберите пластину E и проявите её на верстаке в проявочной — проявленный снимок меняет дом.\n") +
            GameLanguage.Get("• Маргарет видна в обскуре. Когда она приближается, пламя свечи дрожит и холодеет. Крадитесь, чтобы она не услышала шагов. Магний ненадолго её ослепляет.\n") +
            GameLanguage.Get("• У верстака в проявочной можно пополнить запас магния. Если в сумке есть пластины, сначала проявите их.\n") +
            GameLanguage.Get("• Если она поймает вас — очнётесь у верстака, а непроявленные пластины пропадут. Игра сохраняется сама при каждой проявке.");

        public static string ControlsText =>
            GameLanguage.Get("WASD — ходить\n") +
            GameLanguage.Get("Мышь — осмотреться\n") +
            GameLanguage.Get("Shift — бежать\n") +
            string.Format(GameLanguage.Get("{0} — красться\n"), GameControls.Label(Command.Sneak)) +
            GameLanguage.Get("ПКМ — посмотреть в обскуру\n") +
            GameLanguage.Get("ЛКМ — вспышка магния\n") +
            GameLanguage.Get("E - действие\n") +
            GameLanguage.Get("F - поставить / забрать штатив\n") +
            GameLanguage.Get("J — открыть альбом после учебного снимка\n") +
            GameLanguage.Get("Space — пропустить письмо\n") +
            GameLanguage.Get("Tab — пауза");

        /// <summary>Помощь в паузе во втором акте — там играешь за другого, правила другие.</summary>
        public static string GhostHelpText =>
            GameLanguage.Get("Теперь вы — призрак. В дом пришёл живой фотограф, и его нужно выгнать.\n\n") +
            GameLanguage.Get("• Пугайте его: хлопайте дверьми, роняйте шкафы и стулья, ломайте посуду и тыквы.\n") +
            GameLanguage.Get("• Свечи гаснут, если постоять рядом или подержать E. В темноте ему страшнее.\n") +
            GameLanguage.Get("• Когда шкала испуга заполнится, фотограф оцепенеет — подойдите к нему и напугайте.");

        static string AboutText =>
            GameLanguage.Get("«Выдержка» — хоррор о викторианской посмертной фотографии.\n\n") +
            GameLanguage.Get("Англия, 1890-е. Фотографа зовут снять дом семьи Эшдаун. Маргарет Эшдаун снимала посмертные портреты, ") +
            GameLanguage.Get("потеряла дочь и умерла сама, а дом остался ждать последнего снимка.\n\n") +
            GameLanguage.Get("Из-за долгой выдержки первых камер живые должны были неподвижно стоять во время съемки, а покойный был идеальной «неподвижной» моделью. ") +
            GameLanguage.Get("Посмертное фото часто было единственным портретом человека за всю его жизнь.");

        Canvas _canvas;
        RectTransform _main, _settings, _help, _about, _confirm, _credits;
        RectTransform _creditsText;
        Text _controlsText, _helpBody;
        RawImage _art;
        Material _graphicsPreview;
        static readonly int DitherId = Shader.PropertyToID("_Dither");
        float _creditsH, _creditsEnd;
        Image _fader, _dim;
        Button[] _buttons;
        bool _leaving;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void AutoInstall()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            OnSceneLoaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);
        }

        static void OnSceneLoaded(Scene s, LoadSceneMode mode)
        {
            if (s.name == GameSession.MenuScene && !FindAnyObjectByType<MainMenu>())
                new GameObject("MainMenu").AddComponent<MainMenu>();
        }

        void Start()
        {
            Time.timeScale = 1f;
            AudioListener.pause = false;
            FirstPersonController.LockCursor(false);
            MenuUI.EnsureEventSystem();
            GameSettings.Apply(); // громкость музыки меню
            Build();

            // из чёрного — как проявляется пластина
            _fader.color = Color.black;
            _fader.DOFade(0f, 1.6f).SetEase(Ease.InQuad).SetUpdate(true).SetLink(gameObject);
        }

        void Update()
        {
            // Esc в подменю — назад
            if (BindingMenu.ConsumesInput) return;
            if (GameControls.Pressed(Command.Back) && _main && !_main.gameObject.activeSelf &&
                !_leaving && !BindingMenu.BackFrom(_settings)) Open(_main);

            // титры едут; пробел/ЛКМ — быстрее; доехали — постояли и назад в меню
            if (_credits && _credits.gameObject.activeSelf && _creditsText)
            {
                bool fast = GameControls.Held(Command.FastCredits) || GameControls.Held(Command.Flash);
                var p = _creditsText.anchoredPosition;
                if (p.y < _creditsEnd) p.y = Mathf.Min(_creditsEnd, p.y + 70f * (fast ? 6f : 1f) * Time.unscaledDeltaTime);
                else if ((_creditsHold += Time.unscaledDeltaTime) > 6f) Open(_main);
                _creditsText.anchoredPosition = p;
            }
        }

        float _creditsHold;

        void OpenCredits()
        {
            Open(_credits);
            Canvas.ForceUpdateCanvases();
            var text = _creditsText.GetComponent<Text>();
            _creditsH = text.preferredHeight;
            _creditsText.sizeDelta = new Vector2(1200f, _creditsH);
            float parentH = ((RectTransform)_credits).rect.height;
            _creditsText.anchoredPosition = new Vector2(0f, -parentH * 0.5f);
            _creditsEnd = _creditsH - 30f;
            _creditsHold = 0f;
        }

        void Build()
        {
            _canvas = MenuUI.CreateCanvas("MenuCanvas", 200, transform);
            var root = _canvas.transform;

            var art = Resources.Load<Texture2D>("Menu/menu_bg");
            if (art)
            {
                var bg = _art = MenuUI.Stretch(MenuUI.Rect("Art", root)).gameObject.AddComponent<RawImage>();
                bg.texture = art;
                bg.raycastTarget = false;
                // по ширине экрана, прижат к верху: название на арте не обрезается, лишнее уходит вниз
                bg.rectTransform.pivot = new Vector2(0.5f, 1f);
                var fit = bg.gameObject.AddComponent<AspectRatioFitter>();
                fit.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
                fit.aspectRatio = art.width / (float)Mathf.Max(1, art.height);
            }
            else if (!Camera.main)
            {
                MenuUI.Fill("Dark", root, new Color(0.03f, 0.025f, 0.025f, 1f));
            }
            MenuUI.LeftShade(root, 0.6f, 0.85f);
            // под длинными текстами — затемнение всего экрана, чтобы читалось на любом фоне
            _dim = MenuUI.Fill("TextDim", root, new Color(0f, 0f, 0f, 0.7f));

            // ---- главное ----
            _main = MenuUI.Column(root, "Main", columnPos.x, columnPos.y + 60f);
            // название уже нарисовано на арте меню — тогда на его месте просто отступ
            if (art && !GameLanguage.English) MenuUI.Spacer(_main, 150f);
            else MenuUI.Label(_main, GameLanguage.Get("Выдержка"), GameLanguage.English ? 76 : 112, MenuUI.Paper, MenuUI.Bold, 150f);
            MenuUI.Spacer(_main, 40f);
            var newGame = MenuUI.Button(_main, GameLanguage.Get("Новая игра"), 46, NewGame);
            var cont = MenuUI.Button(_main, GameLanguage.Get("Продолжить"), 46, Continue);
            cont.interactable = SaveGame.HasSave;
            var settings = MenuUI.Button(_main, GameLanguage.Get("Настройки"), 46, () => Open(_settings));
            var help = MenuUI.Button(_main, GameLanguage.Get("Помощь"), 46, () => Open(_help));
            var about = MenuUI.Button(_main, GameLanguage.Get("Об игре"), 46, () => Open(_about));
            var creditsBtn = MenuUI.Button(_main, GameLanguage.Get("Титры"), 46, OpenCredits);
            Button quit = null;
#if !UNITY_WEBGL || UNITY_EDITOR
            if (!GamePrefs.Exhibition) quit = MenuUI.Button(_main, GameLanguage.Get("Выход"), 46, Quit);
#endif
            var language = MenuUI.Button(_main, GameLanguage.English ? "Русский" : "English", 38, () =>
            {
                GameLanguage.Toggle();
                SceneManager.LoadScene(GameSession.MenuScene);
            });
            _buttons = new[] { language, newGame, cont, settings, help, about, creditsBtn, quit };

            // ---- настройки ----
            _settings = MenuUI.Settings(root, columnPos.x, columnPos.y, () => Open(_main), _art ? UpdateGraphicsPreview : null);

            // ---- помощь: слева «Как играть», справа «Управление» ----
            _help = MenuUI.Stretch(MenuUI.Rect("Help", root));
            var howTo = MenuUI.Column(_help, "HowTo", columnPos.x, 470f, 900f);
            MenuUI.Label(howTo, GameLanguage.Get("Помощь"), 64, MenuUI.Paper, MenuUI.Bold, 100f);
            MenuUI.Label(howTo, GameLanguage.Get("Как играть"), 38, MenuUI.Red, MenuUI.Bold, 56f);
            _helpBody = MenuUI.Paragraph(howTo, HelpText, 26, 900f);
            MenuUI.Spacer(howTo, 16f);
            MenuUI.Button(howTo, GameLanguage.Get("Назад"), 44, () => Open(_main));
            var keys = MenuUI.Column(_help, "Controls", columnPos.x + 1000f, 370f, 650f);
            MenuUI.Label(keys, GameLanguage.Get("Управление"), 38, MenuUI.Red, MenuUI.Bold, 56f);
            _controlsText = MenuUI.Paragraph(keys, ControlsText, 26, 650f);
            _controlsText.lineSpacing = 1.35f;

            // ---- об игре ----
            _about = MenuUI.Column(root, "About", columnPos.x, 470f, 1150f);
            MenuUI.Label(_about, GameLanguage.Get("Об игре"), 64, MenuUI.Paper, MenuUI.Bold, 100f);
            MenuUI.Paragraph(_about, AboutText, 28, 1150f);
            MenuUI.Spacer(_about, 10f);
            MenuUI.Label(_about, GameLanguage.Get("Команда"), 38, MenuUI.Red, MenuUI.Bold, 56f);
            MenuUI.Paragraph(_about, TeamText(), 28, 1150f);
            MenuUI.Spacer(_about, 16f);
            MenuUI.Button(_about, GameLanguage.Get("Назад"), 44, () => Open(_main));

            // ---- новая игра поверх сохранения ----
            _confirm = MenuUI.Column(root, "Confirm", columnPos.x, columnPos.y, 900f);
            MenuUI.Label(_confirm, GameLanguage.Get("Начать заново?"), 64, MenuUI.Paper, MenuUI.Bold, 100f);
            MenuUI.Paragraph(_confirm, GameLanguage.Get("Сохранённая игра будет стёрта."), 30, 900f, MenuUI.PaperDim);
            MenuUI.Spacer(_confirm, 30f);
            MenuUI.Button(_confirm, GameLanguage.Get("Начать заново"), 46, () => Leave(GameSession.StartGame));
            MenuUI.Button(_confirm, GameLanguage.Get("Отмена"), 46, () => Open(_main));

            // ---- титры: те же, что в конце игры (Resources/Text/credits.txt), едут снизу вверх ----
            _credits = MenuUI.Stretch(MenuUI.Rect("Credits", root));
            MenuUI.Fill("Black", _credits, Color.black).raycastTarget = true;
            var ct = MenuUI.Label(_credits, "", 34, MenuUI.Paper);
            ct.raycastTarget = false;
            ct.supportRichText = true;
            ct.alignment = TextAnchor.UpperCenter;
            ct.horizontalOverflow = HorizontalWrapMode.Wrap;
            ct.verticalOverflow = VerticalWrapMode.Overflow;
            ct.lineSpacing = 1.1f;
            var file = Resources.Load<TextAsset>("Text/credits");
            ct.text = EndCredits.Format(file ? file.text : GameLanguage.Get("ВЫДЕРЖКА"));
            var le = ct.GetComponent<LayoutElement>();
            if (le) le.ignoreLayout = true;
            _creditsText = ct.rectTransform;
            _creditsText.anchorMin = _creditsText.anchorMax = new Vector2(0.5f, 0.5f);
            _creditsText.pivot = new Vector2(0.5f, 1f);
            _creditsText.sizeDelta = new Vector2(1200f, 100f);
            var hint = MenuUI.Label(_credits, GameLanguage.Get("Esc — назад"), 24, MenuUI.PaperDim);
            hint.alignment = TextAnchor.LowerRight;
            var hr = hint.rectTransform;
            hr.anchorMin = hr.anchorMax = hr.pivot = new Vector2(1f, 0f);
            hr.anchoredPosition = new Vector2(-40f, 30f);
            hr.sizeDelta = new Vector2(400f, 40f);

            _fader = MenuUI.Fill("Fader", root, Color.black);
            Open(_main);
        }

        /// <summary>Команда с настоящими ролями — Assets/Resources/Text/team.txt (титры в конце — отдельный файл credits.txt).</summary>
        static string TeamText()
        {
            var team = Resources.Load<TextAsset>("Text/team");
            if (team) return string.Join("\n", System.Array.ConvertAll(team.text.Trim().Split('\n'), line => GameLanguage.Get(line.Trim())));
            var file = Resources.Load<TextAsset>("Text/credits");
            if (!file) return GameLanguage.Get("Геймджем 2026");
            var lines = file.text.Trim().Split('\n');
            // первая строка «ВЫДЕРЖКА» (вся заглавными) — заголовок титров, здесь он не нужен
            int start = lines.Length > 1 && lines[0].Trim() == lines[0].Trim().ToUpperInvariant() ? 1 : 0;
            return string.Join("\n", lines, start, lines.Length - start).Trim();
        }

        void Open(RectTransform panel)
        {
            if (panel == _help && _controlsText)
            {
                _controlsText.text = ControlsText;
                _helpBody.text = HelpText;
            }
            MenuUI.Show(_main, panel == _main);
            MenuUI.Show(_settings, panel == _settings);
            if (_art)
            {
                if (panel == _settings) UpdateGraphicsPreview();
                else _art.material = null;
            }
            MenuUI.Show(_help, panel == _help);
            MenuUI.Show(_about, panel == _about);
            MenuUI.Show(_confirm, panel == _confirm);
            MenuUI.Show(_credits, panel == _credits);
            if (_dim) _dim.enabled = panel == _help || panel == _about;
        }

        void UpdateGraphicsPreview()
        {
            if (!_art) return;
            if (!_graphicsPreview)
            {
                var shader = Shader.Find("Jam/LowResOutput");
                if (!shader) return;
                _graphicsPreview = new Material(shader);
                _graphicsPreview.SetFloat("_Levels", LevelSettings.DefaultColorLevels);
            }
            _graphicsPreview.SetFloat(DitherId, GameSettings.Smooth ? 0f : LevelSettings.DefaultDither);
            _art.material = _graphicsPreview;
        }

        void OnDestroy()
        {
            if (_graphicsPreview) Destroy(_graphicsPreview);
        }

        void NewGame()
        {
            if (SaveGame.HasSave) Open(_confirm);
            else Leave(GameSession.StartGame);
        }

        void Continue() => Leave(GameSession.ContinueGame);

        void Quit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        void Leave(System.Action go)
        {
            if (_leaving) return;
            _leaving = true;
            foreach (var b in _buttons) if (b) b.interactable = false;
            _fader.DOKill();
            _fader.DOFade(1f, 0.9f).SetEase(Ease.InQuad).SetUpdate(true).SetLink(gameObject)
                .OnComplete(() => go());
        }
    }
}
