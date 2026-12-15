using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Jam.Gameplay;
using Jam.Interaction;
using Jam.Player;
using UnityEngine.SceneManagement;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace Jam.EditorTools
{
    /// <summary>
    /// Автопрогон пунктов 4–8 из «Проверок перед билдом» без беготни мышью:
        /// обскура в проявочной → нулевая сцена → сцены 1–4 → смерть → сцены 5–6 → акт 2.
    /// Всё делается через те же методы, что вызывает игрок (Interact, PlaceAt, TryPickUp), Маргарет на время прогона успокоена.
    /// Отчёт и снимки Game view — в Temp/Playtest (в проект и git не попадают).
    /// </summary>
    public static class AutoPlaytest
    {
        const string ReportRoot = "Temp/Playtest";
        const string PendingKey = "Jam.AutoPlaytest.Pending";

        static IEnumerator _run;
        static object _wait;
        static readonly StringBuilder Log = new();
        static int _ok, _fail;
        static string _outDir;
        static bool _previousBackground;

        const string ModeKey = "Jam.AutoPlaytest.SaveMode";
        const string BatchKey = "Jam.AutoPlaytest.Batch";
        const string ExitCodeKey = "Jam.AutoPlaytest.ExitCode";

        public static void RunSaveFromCommandLine() => LaunchFromCommandLine(true);
        public static void RunGameFromCommandLine() => LaunchFromCommandLine(false);

        static void LaunchFromCommandLine(bool saveMode)
        {
            if (!Application.isBatchMode)
                throw new InvalidOperationException("Start this command with -batchmode and without -quit.");
            EditorSceneManager.OpenScene("Assets/Scenes/Game.unity");
            if (!CanLaunch())
                throw new InvalidOperationException("Cannot start the gameplay scene in Play Mode.");
            SessionState.SetBool(BatchKey, true);
            SessionState.SetInt(ExitCodeKey, 1);
            Launch(saveMode);
        }

        [MenuItem("Tools/Jam/Debug/Auto Playtest (checks 4-8)")]
        static void Launch() => Launch(false);

        [MenuItem("Tools/Jam/Debug/Auto Playtest (save + continue)")]
        static void LaunchSave() => Launch(true);

        [MenuItem("Tools/Jam/Debug/Auto Playtest (checks 4-8)", true)]
        [MenuItem("Tools/Jam/Debug/Auto Playtest (save + continue)", true)]
        static bool CanLaunch() => !EditorApplication.isPlayingOrWillChangePlaymode &&
            SceneManager.GetActiveScene().name == GameSession.GameScene;

        static void Launch(bool saveMode)
        {
            if (!CanLaunch()) return;
            SessionState.SetBool(ModeKey, saveMode);
            SaveGame.UsePlaytestSlot(true);
            SessionState.SetBool(PendingKey, true);
            EditorApplication.isPlaying = true;
        }

        [InitializeOnLoadMethod]
        static void Hook()
        {
            EditorApplication.playModeStateChanged -= OnPlayMode;
            EditorApplication.playModeStateChanged += OnPlayMode;
        }

        static void OnPlayMode(PlayModeStateChange s)
        {
            if (s == PlayModeStateChange.EnteredPlayMode && SessionState.GetBool(PendingKey, false))
            {
                SessionState.SetBool(PendingKey, false);
                Begin();
            }
            if (s == PlayModeStateChange.ExitingPlayMode && _run != null) Finish("прогон прерван выходом из Play");
            if (s == PlayModeStateChange.EnteredEditMode)
            {
                SessionState.EraseBool(PendingKey);
                if (SessionState.GetBool(BatchKey, false))
                {
                    int exitCode = SessionState.GetInt(ExitCodeKey, 1);
                    SessionState.EraseBool(BatchKey);
                    SessionState.EraseInt(ExitCodeKey);
                    EditorApplication.delayCall += () => EditorApplication.Exit(exitCode);
                }
                SaveGame.UsePlaytestSlot(false);
            }
        }

        static void Begin()
        {
            _outDir = Path.Combine(ReportRoot, DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
            Directory.CreateDirectory(_outDir);
            SaveGame.Clear(); // очищаем только тестовое сохранение
            Log.Clear();
            _ok = _fail = 0;
            _previousBackground = Application.runInBackground;
            Application.runInBackground = true;
            _run = SessionState.GetBool(ModeKey, false) ? RunSave() : Run();
            _wait = null;
            EditorApplication.update -= Tick;
            EditorApplication.update += Tick;
            Debug.Log("[Playtest] Старт.");
        }

        // ---------------- маленький планировщик ----------------

        sealed class Until
        {
            public Func<bool> cond; public double deadline; public string what; public double started;
        }

        sealed class Delay
        {
            public float target;
            public double deadline;
        }

        static object Sec(float s) => new Delay { target = Time.time + s, deadline = EditorApplication.timeSinceStartup + 45d + s };
        static object Wait(Func<bool> cond, float timeout, string what)
        {
            double now = EditorApplication.timeSinceStartup;
            return new Until { cond = cond, deadline = now + timeout, what = what, started = now };
        }

        static void Tick()
        {
            if (_run == null) return;
            if (!EditorApplication.isPlaying) { Finish("Play остановлен"); return; }
            EditorApplication.QueuePlayerLoopUpdate();
            try
            {
                double now = EditorApplication.timeSinceStartup;
                if (_wait is double captureTime && now < captureTime) return;
                if (_wait is Delay delay && Time.time < delay.target)
                {
                    if (now < delay.deadline) return;
                    throw new TimeoutException("Игровое время остановилось.");
                }
                if (_wait is Until u)
                {
                    bool done;
                    try { done = u.cond(); } catch (Exception e) { done = false; Note("ошибка в условии «" + u.what + "»: " + e.Message); }
                    if (!done && now < u.deadline) return;
                    Check(u.what, done, $"{now - u.started:F1} с");
                }
                _wait = null;
                if (!_run.MoveNext()) { Finish("готово"); return; }
                _wait = _run.Current;
            }
            catch (Exception e)
            {
                _fail++;
                Note("ИСКЛЮЧЕНИЕ: " + e);
                Finish("упал с исключением");
            }
        }

        static void Finish(string why)
        {
            EditorApplication.update -= Tick;
            (_run as IDisposable)?.Dispose();
            _run = null;
            Application.runInBackground = _previousBackground;
            Log.Insert(0, $"Автопрогон: {why}. OK {_ok}, FAIL {_fail}\n\n");
            File.WriteAllText(Path.Combine(_outDir, "report.txt"), Log.ToString(), Encoding.UTF8);
            Debug.Log($"[Playtest] {why}. OK {_ok}, FAIL {_fail}. Отчёт: {Path.GetFullPath(_outDir)}/report.txt");
            if (SessionState.GetBool(BatchKey, false))
            {
                SessionState.SetInt(ExitCodeKey, why == "готово" && _ok > 0 && _fail == 0 ? 0 : 1);
                EditorApplication.isPlaying = false;
            }
        }

        static void Section(string s) { Log.AppendLine(); Log.AppendLine("## " + s); }
        static void Note(string s) => Log.AppendLine("   · " + s);
        static void Check(string what, bool ok, string detail = "")
        {
            if (ok) _ok++; else _fail++;
            Log.AppendLine($"   {(ok ? "OK  " : "FAIL")} {what}{(string.IsNullOrEmpty(detail) ? "" : "  (" + detail + ")")}");
        }
        static void Shot(string name)
        {
            ScreenCapture.CaptureScreenshot(Path.GetFullPath(Path.Combine(_outDir, name + ".png")), 2);
            Note("снимок " + name);
        }

        // CaptureScreenshot runs at frame end. Keep the viewer open until the PNG is written.
        static object CapturePrint(string name)
        {
            Shot(name);
            string file = Path.Combine(_outDir, name + ".png");
            return Wait(() => File.Exists(file) && new FileInfo(file).Length > 0, 6f, $"сохранён отпечаток {name}");
        }

        // ---------------- помощники ----------------

        static T Find<T>() where T : UnityEngine.Object => UnityEngine.Object.FindAnyObjectByType<T>(FindObjectsInactive.Include);

        static void SetField(object o, string name, object value)
        {
            var f = o.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (f != null) f.SetValue(o, value); else Note($"нет поля {o.GetType().Name}.{name}");
        }

        static void Call(object o, string name)
        {
            var m = o.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, null, Type.EmptyTypes, null);
            if (m != null) m.Invoke(o, null); else Note($"нет метода {o.GetType().Name}.{name}");
        }

        internal static Vector3 Floor(Vector3 p)
        {
            foreach (var h in Physics.RaycastAll(p + Vector3.up * 0.5f, Vector3.down, 6f, ~0, QueryTriggerInteraction.Ignore).OrderBy(h => h.distance))
                if (h.normal.y > 0.7f && !h.collider.GetComponentInParent<FirstPersonController>() &&
                    !h.collider.GetComponentInParent<MargaretAI>() && !h.collider.GetComponentInParent<PortableCamera>())
                    return h.point;
            return new Vector3(p.x, 0f, p.z);
        }

        internal static void Teleport(FirstPersonController fpc, Vector3 pos, Vector3 look)
        {
            look.y = 0f;
            if (look.sqrMagnitude < 1e-4f) look = fpc.transform.forward;
            var cc = fpc.GetComponent<CharacterController>();
            if (cc) cc.enabled = false;
            fpc.transform.SetPositionAndRotation(Floor(pos) + Vector3.up * 0.05f, Quaternion.LookRotation(look.normalized, Vector3.up));
            if (cc) cc.enabled = true;
            SetField(fpc, "_pitch", 8f);
            if (fpc.cameraPivot) fpc.cameraPivot.localRotation = Quaternion.Euler(8f, 0f, 0f);
        }

        static string Variants(int n)
        {
            var all = Resources.FindObjectsOfTypeAll<Transform>().Where(t => t.gameObject.scene.IsValid() &&
                (t.name.StartsWith($"BEFORE_S{n}_") || t.name.StartsWith($"AFTER_S{n}_"))).ToList();
            if (all.Count == 0) return "нет объектов BEFORE/AFTER";
            return string.Join(", ", all.Select(t => $"{t.name}={(t.gameObject.activeInHierarchy ? "виден" : "скрыт")}"));
        }

        static bool VariantsSwitched(int n)
        {
            var all = Resources.FindObjectsOfTypeAll<Transform>().Where(t => t.gameObject.scene.IsValid()).ToList();
            var before = all.Where(t => t.name.StartsWith($"BEFORE_S{n}_")).ToList();
            var after = all.Where(t => t.name.StartsWith($"AFTER_S{n}_")).ToList();
            return before.All(t => !t.gameObject.activeSelf) && after.All(t => t.gameObject.activeSelf);
        }

        // ---------------- сохранение и «Продолжить» ----------------

        /// <summary>Снять сцену со штатива и проявить. place = false — штатив уже стоит (нулевая сцена).</summary>
        static IEnumerator ShootAndDevelop(PastScene s, bool place)
        {
            var fpc = Find<FirstPersonController>(); var inter = Find<Interactor>(); var room = Find<Darkroom>();
            var portable = Find<PortableCamera>(); var station = portable.GetComponent<CameraStation>();
            var margaret = Find<MargaretAI>();
            void Calm() { if (margaret && margaret.isActiveAndEnabled) margaret.Calm(600f, fpc.transform.position); }
            Vector3 fwd;
            if (place)
            {
                fwd = s.viewPoint.forward; fwd.y = 0f; fwd.Normalize();
                portable.PlaceAt(Floor(s.viewPoint.position), fwd);
            }
            else { fwd = station.transform.forward; fwd.y = 0f; fwd.Normalize(); }
            Teleport(fpc, station.transform.position - fwd * 0.9f, fwd);
            Calm();
            yield return Sec(0.5f);
            station.Interact(inter);
            yield return Wait(() => station.Current == CameraStation.State.PlateReady, 45f, $"сцена {s.index}: снята");
            if (s.index == 0)
                Check("F забирает учебную камеру вместе с пластиной", portable.TryPickUp() && portable.IsCarried && portable.inventory.Count == 1);
            else
            {
                station.Interact(inter);
                portable.TryPickUp();
            }
            Teleport(fpc, room.standPoint.position, room.standPoint.forward);
            Calm();
            yield return Sec(0.3f);
            room.Interact(inter);
            if (s.index == 0 && GameObject.Find("DevelopingPrint"))
            {
                yield return Sec(6f);
                if (room.Busy) yield return CapturePrint("09_tray");
            }
            yield return Wait(() => s.Current == PastScene.State.Developed, 27f, $"сцена {s.index}: проявлена");
            yield return Sec(1.5f);
            var viewer = Find<PlateViewer>();
            if (viewer && viewer.IsOpen)
            {
                if (s.index >= 5) yield return CapturePrint($"08_s{s.index}_viewer");
                else if (s.index == 1) yield return CapturePrint("09_story_print");
                viewer.ForceClose();
            }
        }

        static IEnumerator RunSave()
        {
            yield return Sec(1.5f);
            Section("Сохранение");
            var intro = Find<IntroLetter>();
            var fpc = Find<FirstPersonController>();
            yield return Wait(() => SkipIntro(intro, fpc), 30f, "письмо закрылось");
            if (!fpc || fpc.InputLocked) yield break;
            Check("до первой проявки сохранения нет", !SaveGame.HasSave);
            var gear = Find<GearPickup>();
            if (gear) gear.Interact(Find<Interactor>());
            yield return Sec(1f);
            var story = StoryDirector.Instance;
            var zero = story.scenes.First(x => x && x.index == 0);
            var e = ShootAndDevelop(zero, false); while (e.MoveNext()) yield return e.Current;
            var flash = Find<MagnesiumFlash>();
            if (flash) flash.AddCharges(-2);
            var s1 = story.scenes.First(x => x && x.index == 1);
            e = ShootAndDevelop(s1, true); while (e.MoveNext()) yield return e.Current;
            Check("после проявки игра сохранилась", SaveGame.HasSave);
            if (!SaveGame.HasSave || s1.Current != PastScene.State.Developed) yield break;
            int charges = Find<MagnesiumFlash>() ? Find<MagnesiumFlash>().Charges : -1;

            Section("Выход в меню → «Продолжить»");
            GameSession.ReturnToMenu();
            yield return Wait(() => SceneManager.GetActiveScene().name == GameSession.MenuScene, 15f, "открылось меню");
            yield return Sec(2.5f);
            var graphicsCheck = CheckGraphicsSettings();
            using ((IDisposable)graphicsCheck)
                while (graphicsCheck.MoveNext()) yield return graphicsCheck.Current;
            var contText = UnityEngine.Object.FindObjectsByType<UnityEngine.UI.Text>(FindObjectsSortMode.None).FirstOrDefault(t => t.text == GameLanguage.Get("Продолжить"));
            var cont = contText ? contText.GetComponent<UnityEngine.UI.Button>() : null;
            Check("в меню «Продолжить» активно", cont && cont.interactable);
            if (!cont || !cont.interactable) yield break;
            Shot("09a_menu");
            cont.onClick.Invoke();
            yield return Wait(() => SceneManager.GetActiveScene().name == GameSession.GameScene && Find<FirstPersonController>(), 20f, "загрузилась игра");
            yield return Sec(2.5f);

            fpc = Find<FirstPersonController>();
            story = StoryDirector.Instance;
            var room = Find<Darkroom>();
            var portable = Find<PortableCamera>();
            var album = Find<FamilyAlbum>();
            Check("письма нет, управление у игрока", fpc && !fpc.InputLocked);
            Check("обскура в руках (не на верстаке)", !GearPickup.Waiting);
            Check("бег открыт", fpc && !fpc.ForceSneak);
            Check("проявлено 2 сцены (0 и 1)", story && story.DevelopedCount == 2, story ? story.DevelopedCount.ToString() : "нет");
            Check("дом как после сцены 1", VariantsSwitched(1), Variants(1));
            Check("сцены 2–4 открыты для обскуры", story.scenes.Where(x => x && x.index >= 2 && x.index <= 4).All(x => x.Current == PastScene.State.Visible));
            Check("снимок в альбоме", album && album.LastDeveloped);
            Check("камера своя: в руках и не заперта", portable && portable.IsCarried && !portable.PickupLocked);
            if (room) Check("игрок у верстака", Vector3.Distance(fpc.transform.position, room.standPoint.position) < 1.5f);
            flash = Find<MagnesiumFlash>();
            if (flash && charges >= 0) Check("магний как был", flash.Charges == charges, $"{charges} → {flash.Charges}");
            Check("сюжетный счёт после загрузки — 1 из 6", story && story.DevelopedStoryShots == 1 && story.StoryShotTotal == 6);
            var mark = UnityEngine.Object.FindObjectsByType<Transform>(FindObjectsInactive.Include)
                .FirstOrDefault(t => t.name == "TripodMarks_01");
            Check("метка зачтённого кадра скрыта после загрузки", mark && !mark.gameObject.activeSelf);
            var albumCheck = CheckPocketAlbum(album, fpc);
            using ((IDisposable)albumCheck)
                while (albumCheck.MoveNext()) yield return albumCheck.Current;
            Shot("09b_continued");

            Section("Проявка после «Продолжить» сохраняется дальше");
            var s2 = story.scenes.First(x => x && x.index == 2);
            e = ShootAndDevelop(s2, true); while (e.MoveNext()) yield return e.Current;
            Check("после новой проявки — 3 сцены", story.DevelopedCount == 3);
        }

        static IEnumerator CheckGraphicsSettings()
        {
            Section("Предпросмотр настроек");
            UnityEngine.UI.Button FindButton(string caption) =>
                UnityEngine.Object.FindObjectsByType<UnityEngine.UI.Button>()
                    .FirstOrDefault(b => b.GetComponent<UnityEngine.UI.Text>() is { } t && t.text == GameLanguage.Get(caption));
            var settings = FindButton("Настройки");
            var art = GameObject.Find("Art")?.GetComponent<UnityEngine.UI.RawImage>();
            if (!settings || !art)
            {
                Check("главное меню содержит кнопку настроек и 2D-фон", false);
                yield break;
            }

            var image = art.texture;
            var usualMaterial = art.material;
            const string BrightnessKey = "jam.brightness", RetroKey = "jam.smooth";
            bool hadBrightness = PlayerPrefs.HasKey(BrightnessKey), hadRetro = PlayerPrefs.HasKey(RetroKey);
            float oldBrightness = GameSettings.Brightness;
            bool oldSmooth = GameSettings.Smooth;
            settings.onClick.Invoke();
            try
            {
                var sliders = UnityEngine.Object.FindObjectsByType<UnityEngine.UI.Slider>();
                var brightness = sliders.FirstOrDefault(s => s.transform.parent.name.StartsWith("Row_" + GameLanguage.Get("Яркость")));
                var smooth = UnityEngine.Object.FindObjectsByType<UnityEngine.UI.Button>().FirstOrDefault(b => b.name == "Smoothing");
                Check("предпросмотр обрабатывает исходное 2D-изображение", art.texture == image && art.material.shader.name == "Jam/LowResOutput");
                if (!brightness || !smooth)
                {
                    Check("доступны яркость и сглаживание", false);
                    yield break;
                }
                brightness.value = brightness.minValue;
                if (!GameSettings.Smooth) smooth.onClick.Invoke();
                Check("ползунки применяют низкую яркость и выключают рябь",
                    Mathf.Approximately(Shader.GetGlobalFloat("_JamBrightness"), 0.6f) &&
                    Mathf.Approximately(art.material.GetFloat("_Dither"), 0f));
                Shot("09_settings_min");
                yield return Sec(0.5f);
                brightness.value = brightness.maxValue;
                if (GameSettings.Smooth) smooth.onClick.Invoke();
                Check("ползунки применяют высокую яркость и включают рябь",
                    Mathf.Approximately(Shader.GetGlobalFloat("_JamBrightness"), 1.8f) &&
                    Mathf.Approximately(art.material.GetFloat("_Dither"), 0.35f));
                Shot("09_settings_max");
                yield return Sec(0.5f);
                CheckTextVisibility();
            }
            finally
            {
                GameSettings.SetBrightness(oldBrightness);
                GameSettings.SetSmooth(oldSmooth);
                if (!hadBrightness) PlayerPrefs.DeleteKey(BrightnessKey);
                if (!hadRetro) PlayerPrefs.DeleteKey(RetroKey);
                FindButton("Назад")?.onClick.Invoke();
                Check("из настроек вернулись к обычному 2D-фону", art && art.texture == image && art.material == usualMaterial);
            }
        }

        static void CheckTextVisibility()
        {
            bool oldText = GameSettings.ShowText, oldHints = GameSettings.ShowHints;
            bool hadText = PlayerPrefs.HasKey("jam.showText"), hadHints = PlayerPrefs.HasKey("jam.showHints");
            var sample = new GameObject("VisibilityCheck", typeof(RectTransform), typeof(UnityEngine.UI.Text));
            bool Visible(bool hint)
            {
                GameTextVisibility.Track(sample.GetComponent<UnityEngine.UI.Text>(), hint);
                using var mesh = new UnityEngine.UI.VertexHelper();
                mesh.AddVert(UIVertex.simpleVert);
                sample.GetComponent<GameTextVisibility>().ModifyMesh(mesh);
                return mesh.currentVertCount > 0;
            }
            try
            {
                GameSettings.SetShowText(true);
                GameSettings.SetShowHints(false);
                Check("без подсказок сюжетный текст виден", Visible(false) && !Visible(true));
                GameSettings.SetShowText(false);
                GameSettings.SetShowHints(true);
                Check("скрытие текста действует и на включённые подсказки", !Visible(false) && !Visible(true));
                GameSettings.SetShowText(true);
                Check("обе категории текста возвращаются", Visible(false) && Visible(true));
            }
            finally
            {
                UnityEngine.Object.Destroy(sample);
                GameSettings.SetShowText(oldText);
                GameSettings.SetShowHints(oldHints);
                if (!hadText) PlayerPrefs.DeleteKey("jam.showText");
                if (!hadHints) PlayerPrefs.DeleteKey("jam.showHints");
                PlayerPrefs.Save();
            }
        }

        static IEnumerator CheckPocketAlbum(FamilyAlbum album, FirstPersonController player)
        {
            var pocket = album ? album.GetComponent("PocketAlbum") : null;
            Check("карманный альбом загружен", pocket);
            if (!pocket) yield break;

            const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
            var type = pocket.GetType();
            var page = type.GetField("_page", fields);
            var opened = type.GetField("_open", fields);
            var reference = type.GetField("_reference", fields);
            var photo = type.GetField("_photograph", fields);
            var settings = InputSystem.settings;
            var previousBackground = settings.backgroundBehavior;
            var previousRouting = settings.editorInputBehaviorInPlayMode;
            Keyboard keyboard = null;
            var oldAlbum = GameControls.Path(Command.Album);
            var oldPrevious = GameControls.Path(Command.Previous);
            bool hadAlbum = PlayerPrefs.HasKey("jam.binding.Album");
            bool hadPrevious = PlayerPrefs.HasKey("jam.binding.Previous");
            try
            {
                settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
                keyboard = InputSystem.AddDevice<Keyboard>();
                if (!GameControls.Assign(Command.Album, "<Keyboard>/f10", out _) ||
                    !GameControls.Assign(Command.Previous, "<Keyboard>/f7", out _))
                {
                    Check("выбраны свободные тестовые клавиши альбома", false);
                    yield break;
                }
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.F10));
                yield return Wait(() => (bool)opened.GetValue(pocket), 5f, "назначенная F10 открывает карманный альбом");
                bool isOpen = (bool)opened.GetValue(pocket);
                Check("карманный альбом открывается и ставит игру на паузу", isOpen && Time.timeScale == 0f);
                if (!isOpen) yield break;
                var expected = album.LastDeveloped;
                var referenceImage = (UnityEngine.UI.RawImage)reference.GetValue(pocket);
                var photoImage = (UnityEngine.UI.RawImage)photo.GetValue(pocket);
                Check("разворот показывает образец и восстановленный кадр", referenceImage.texture && expected && photoImage.texture == expected);
                Shot("09b_album_restored");
                yield return EditorApplication.timeSinceStartup + 0.35d;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.F7));
                yield return Wait(() => (int)page.GetValue(pocket) == 0, 5f, "назначенная F7 листает к учебному снимку");
                Check("учебный снимок восстановился отдельно", !referenceImage.enabled && photoImage.texture && photoImage.texture != expected);
                page.SetValue(pocket, 5);
                Call(pocket, "DrawPage");
                Check("ракурс пятого кадра скрыт до первых четырёх", !referenceImage.enabled && !photoImage.enabled);
                Shot("09c_album_locked");
                yield return EditorApplication.timeSinceStartup + 0.35d;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.F10));
                yield return Wait(() => !(bool)opened.GetValue(pocket), 5f, "назначенная F10 закрывает карманный альбом");
            }
            finally
            {
                Call(pocket, "Close");
                GameControls.Assign(Command.Previous, oldPrevious, out _);
                GameControls.Assign(Command.Album, oldAlbum, out _);
                if (!hadAlbum) PlayerPrefs.DeleteKey("jam.binding.Album");
                if (!hadPrevious) PlayerPrefs.DeleteKey("jam.binding.Previous");
                PlayerPrefs.Save();
                if (keyboard != null) InputSystem.RemoveDevice(keyboard);
                settings.editorInputBehaviorInPlayMode = previousRouting;
                settings.backgroundBehavior = previousBackground;
                Check("закрытие альбома возвращает управление", player && !player.InputLocked && Time.timeScale > 0f);
            }
        }

        // ---------------- сам прогон ----------------

        static bool SkipIntro(IntroLetter intro, FirstPersonController player)
        {
            if (!player) return false;
            if (!player.InputLocked) return true;
            if (intro) SetField(intro, "_skipped", true);
            return false;
        }

        static IEnumerator Run()
        {
            yield return Sec(1.5f);
            var fpc = Find<FirstPersonController>();
            var inter = Find<Interactor>();
            var inv = Find<PlateInventory>();
            var room = Find<Darkroom>();
            var story = StoryDirector.Instance;
            var margaret = Find<MargaretAI>();
            var portable = Find<PortableCamera>();
            var station = portable ? portable.GetComponent<CameraStation>() : null;
            var hand = Find<HandObscura>();
            var flash = Find<MagnesiumFlash>();
            var viewer = Find<PlateViewer>();
            var cp = Find<DeathAndCheckpoint>();
            Section("Окружение");
            Check("игрок, проявочная, штатив, сюжет, Маргарет на месте", fpc && inter && inv && room && story && margaret && portable && station && hand);
            if (!(fpc && inter && inv && room && story && portable && station)) yield break;

            void Calm() { if (margaret && margaret.isActiveAndEnabled) margaret.Calm(600f, fpc.transform.position); }
            void CloseViewer() { if (viewer && viewer.IsOpen) viewer.ForceClose(); }
            int stings = 0, firstStorySounds = 0;
            if (viewer)
            {
                viewer.Stung += () => stings++;
                viewer.FirstStoryRevealed += () => firstStorySounds++;
            }
            Vector3 stand = room.standPoint.position, standFwd = room.standPoint.forward;

            // письмо
            var intro = Find<IntroLetter>();
            yield return Wait(() => SkipIntro(intro, fpc), 30f, "письмо закрывается, управление возвращается");
            if (fpc.InputLocked) yield break;
            yield return Sec(0.5f);
            Shot("00_start");

            // ---------- 4. Проявочная ----------
            Section("4. Проявочная: взять обскуру, появилось «Shift — бег»");
            var gear = Find<GearPickup>();
            Check("обскура ждёт на верстаке", gear && GearPickup.Waiting);
            Check("до обскуры бег закрыт (только шаг)", fpc.ForceSneak);
            Check("учебную камеру у штатива нельзя забрать до снимка", portable.PickupLocked);
            int darkLights = UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None).Count(l => l.enabled && !(room.roomBounds.Contains(l.transform.position)) && !l.GetComponentInParent<FirstPersonController>());
            Note($"вне проявочной горит источников: {darkLights} (ожидается 0–1: свет штатива)");
            Teleport(fpc, stand, standFwd);
            yield return Sec(1f);
            Shot("04a_darkroom");
            if (gear) gear.Interact(inter);
            yield return Sec(1.2f);
            Check("обскура взята", !GearPickup.Waiting);
            Check("бег открыт", !fpc.ForceSneak);
            Shot("04b_obscura_taken_hint");
            int litAfter = UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None).Count(l => l.enabled);
            yield return Sec(3f);
            int litLater = UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None).Count(l => l.enabled);
            Check("дом просыпается — огни зажигаются", litLater > litAfter || litLater > darkLights + 2, $"{litAfter} → {litLater}");

            // ---------- 5. Нулевая сцена ----------
            Section("5. Нулевая сцена: снять, проявить — в обскуре появились сцены и Маргарет");
            var zero = story.scenes.FirstOrDefault(s => s && s.index == 0);
            Check("нулевая сцена создана", zero);
            var sFwd = station.transform.forward; sFwd.y = 0f;
            Teleport(fpc, station.transform.position - sFwd.normalized * 0.9f, sFwd);
            Calm();
            yield return Sec(0.5f);
            Check("штатив: можно открыть заслонку", station.CanInteract(inter));
            station.Interact(inter);
            Check("выдержка пошла", station.Current == CameraStation.State.Exposing);
            yield return Wait(() => station.Current == CameraStation.State.PlateReady, 40f, "выдержка у штатива дошла до конца");
            Shot("05a_zero_plate_ready");
            Check("после снимка камеру можно забрать", !portable.PickupLocked);
            station.Interact(inter);
            Check("пластина в сумке", inv.Count == 1, $"в сумке {inv.Count}");
            Check("E забирает учебную камеру вместе с пластиной", portable.IsCarried && station.Current == CameraStation.State.Idle);
            Teleport(fpc, stand, standFwd);
            yield return Sec(0.5f);
            Check("верстак принимает пластину", room.CanInteract(inter));
            room.Interact(inter);
            if (room.interactiveTray)
            {
                yield return Sec(3f);
                Check("проявка сохраняет пластину до зачёта", room.Busy && inv.Count == 1 && fpc.InputLocked);
                yield return CapturePrint("05a_tray");
            }
            yield return Wait(() => zero && zero.Current == PastScene.State.Developed, 27f, "нулевая сцена проявлена");
            yield return Sec(1.8f);
            yield return CapturePrint("05b_zero_developed_viewer");
            Check("учебная проявка без пугающего акцента", viewer && viewer.IsOpen && stings == 0 && firstStorySounds == 0);
            CloseViewer();
            for (int i = 1; i <= 4; i++)
            {
                var s = story.scenes.FirstOrDefault(x => x && x.index == i);
                Check($"сцена {i} открыта для обскуры", s && s.Current == PastScene.State.Visible, s ? s.Current.ToString() : "нет");
            }
            Check("Маргарет проснулась", margaret && margaret.isActiveAndEnabled, margaret ? margaret.Current.ToString() : "нет");
            var s1 = story.scenes.FirstOrDefault(x => x && x.index == 1);
            if (s1 && s1.viewPoint)
            {
                Teleport(fpc, s1.viewPoint.position, s1.viewPoint.forward);
                Calm();
                SetField(hand, "_demoUntil", Time.time + 5f);
                yield return Sec(2f);
                Shot("05c_obscura_scene1");
            }

            // ---------- 6. Сцены 1–4 ----------
            Section("6. Сцены 1–4: снята и проявлена, снимок в альбоме, дом поменялся");
            for (int i = 1; i <= 4; i++)
            {
                var s = story.scenes.FirstOrDefault(x => x && x.index == i);
                if (!s || !s.viewPoint) { Check($"сцена {i} есть", false); continue; }
                foreach (var sw in s.switches) if (sw) sw.Set(true);
                Note($"сцена {i}: переключателей {s.switches.Count}, условия {(s.ConditionsMet ? "выполнены" : "НЕ выполнены")}");
                Vector3 fwd = s.viewPoint.forward; fwd.y = 0f; fwd.Normalize();
                Vector3 floor = Floor(s.viewPoint.position);
                Check($"кадр {i}: опора штатива на полу", Mathf.Abs(floor.y) < 0.35f);
                portable.PlaceAt(floor, fwd);
                Teleport(fpc, floor - fwd * 0.8f, fwd);
                Calm();
                yield return Sec(0.5f);
                if (i == 3)
                {
                    var door = s.requiredOpenDoor;
                    Check("кадр 3: привязана дверь комнаты", door && door.name == "DOOR_04");
                    if (!door) yield break;
                    door.SetOpen(false);
                    yield return Sec(door.openTime + 0.2f);
                    station.Interact(inter);
                    yield return Wait(() => station.Current == CameraStation.State.PlateReady, 45f, "кадр 3: закрытая дверь снята");
                    var blocked = station.TakePlate();
                    Check("кадр 3: закрытая дверь не засчитана", blocked != null && blocked.Scenes.Count == 0 && !blocked.AlreadyDeveloped);
                    door.Interact(inter);
                    yield return Sec(door.openTime + 0.2f);
                    Check("кадр 3: открытие после съёмки не исправляет пластину",
                        blocked != null && !s.Matches(blocked) && !story.TryDevelop(blocked) && s.Current == PastScene.State.Visible);
                    blocked?.Release();
                }
                station.Interact(inter);
                float t0 = Time.time;
                yield return Wait(() => station.Current == CameraStation.State.PlateReady, 45f, $"сцена {i}: выдержка дошла до конца");
                Note($"сцена {i}: выдержка {Time.time - t0:F1} с, темно: {station.InDark}");
                if (i == 3)
                {
                    s.requiredOpenDoor.SetOpen(false);
                    yield return Sec(s.requiredOpenDoor.openTime + 0.2f);
                }
                station.Interact(inter);
                portable.TryPickUp();
                Check($"сцена {i}: пластина в сумке", inv.Count >= 1);
                var album = Find<FamilyAlbum>();
                var albumBefore = album ? album.LastDeveloped : null;
                Teleport(fpc, stand, standFwd);
                Calm();
                yield return Sec(0.3f);
                room.Interact(inter);
                yield return Wait(() => s.Current == PastScene.State.Developed, 27f, $"сцена {i} проявлена");
                yield return Sec(1.8f);
                yield return CapturePrint($"06_s{i}_viewer");
                Check($"кадр {i}: один скрип только на первой сюжетной проявке", firstStorySounds == 1 && stings == i - 1);
                CloseViewer();
                yield return Sec(0.5f);
                Check($"сцена {i}: дом поменялся (BEFORE скрыт, AFTER виден)", VariantsSwitched(i), Variants(i));
                if (album) Check($"сцена {i}: снимок в альбоме", album.LastDeveloped && album.LastDeveloped != albumBefore);
                Teleport(fpc, s.viewPoint.position, s.viewPoint.forward);
                Calm();
                yield return Sec(0.8f);
                Shot($"06_s{i}_room_after");
            }
            Check("4 сцены проявлены — открыта сцена 5", story.scenes.Any(x => x && x.index == 5 && x.Current == PastScene.State.Visible));

            // ---------- 7. Смерть ----------
            Section("7. Смерть: чёрный экран, рестарт у верстака и пополнение магния");
            if (cp && margaret)
            {
                Teleport(fpc, stand, standFwd);
                yield return Sec(0.3f);
                cp.SetCheckpoint(fpc.transform.position, fpc.transform.rotation); // как после проявки
                if (s1) Teleport(fpc, s1.viewPoint.position, s1.viewPoint.forward);
                yield return Sec(0.3f);
                if (flash) flash.AddCharges(-flash.Charges);
                Call(margaret, "Catch");
                yield return Sec(0.4f);
                Shot("07a_caught_black");
                var blackout = cp.blackout;
                Check("экран чёрный", blackout && blackout.alpha > 0.9f);
                yield return Wait(() => !fpc.InputLocked, 8f, "после смерти управление вернулось");
                float d = Vector3.Distance(fpc.transform.position, stand);
                Check("рестарт у верстака", d < 1.5f, $"{d:F2} м от верстака");
                if (flash)
                {
                    Check("смерть не пополняет магний", flash.Charges == 0, flash.Charges.ToString());
                    Check("верстак предлагает пополнение", room.CanInteract(inter));
                    room.Interact(inter);
                    Check("верстак пополняет магний до максимума", flash.Charges == flash.maxCharges, flash.Charges.ToString());
                    Check("при полном запасе верстак не пополняет магний", !room.CanInteract(inter));
                }
                Check("камера снова в руках", portable.IsCarried);
                Shot("07b_respawn");
            }
            else Check("есть чекпойнт и Маргарет", false);

            Section("8. Последние два снимка и переход в акт 2");
            var a2 = Find<Act2Director>();
            if (a2)
            {
                for (int i = 5; i <= 6; i++)
                {
                    var scene = story.scenes.FirstOrDefault(s => s && s.index == i);
                    Check($"кадр {i} открылся по порядку", scene && scene.Current == PastScene.State.Visible);
                    if (!scene || scene.Current != PastScene.State.Visible) yield break;
                    foreach (var sw in scene.switches) if (sw) sw.Set(true);
                    var shot = ShootAndDevelop(scene, true);
                    while (shot.MoveNext()) yield return shot.Current;
                    if (scene.Current != PastScene.State.Developed) yield break;
                }
                Check("сюжетный счёт — 6 из 6", story.DevelopedStoryShots == 6 && story.StoryShotTotal == 6);
                yield return Wait(() => a2.Active, 35f, "акт 2 запускается после шестого кадра");
                Check("акт 2 начался", a2.Active);
                Check("Маргарет — спутница", margaret && margaret.Companion);
                Shot("08a_act2_start");
                float e0 = a2.Exposure01;
                yield return Sec(12f);
                Shot("08b_act2_12s");
                Note($"шкала испуга: {e0:F2} → {a2.Exposure01:F2} (растёт только когда фотограф снимает игрока — без игрока может стоять)");
                if (a2.photographer) Note($"фотограф: {(a2.photographer.isActiveAndEnabled ? "в доме" : "нет")} в {a2.photographer.transform.position:F1}");
            }
            else Check("есть Act2Director", false);

            Section("Не проверяется автоматически");
            Note("шкаф падает без провала в стол, финал и титры — нужно доиграть акт 2 руками");
        }
    }
}
