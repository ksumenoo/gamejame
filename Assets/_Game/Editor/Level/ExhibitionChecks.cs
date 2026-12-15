using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using Cysharp.Threading.Tasks;
using Jam.Gameplay;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Jam.EditorTools
{
    // Run only in a muted exhibition preview. Never inject test data into PlayerPrefs.
    public static class ExhibitionChecks
    {
        static IEnumerator run;
        static double timeout;
        static bool background;
        const BindingFlags Hidden = BindingFlags.Static | BindingFlags.NonPublic;

        static void Require(bool ok, string step)
        {
            if (!ok) throw new InvalidOperationException(step);
        }

        public static void StartChecks(bool finale = false, bool scare = false, bool transitions = false)
            => StartMuted(transitions ? CheckTransitions() : finale ? CheckFinale(scare) : Check());

        public static void StartTutorialChecks() => StartMuted(CheckTutorial());

        static void StartMuted(IEnumerator checks)
        {
            if (run != null || !Application.isPlaying || !EditorUtility.audioMasterMute ||
                SceneManager.GetActiveScene().name != GameSession.MenuScene) return;
            background = Application.runInBackground;
            Application.runInBackground = true;
            run = checks;
            timeout = EditorApplication.timeSinceStartup + 210;
            EditorApplication.update += Tick;
        }

        static void Tick()
        {
            try
            {
                Require(Application.isPlaying && EditorUtility.audioMasterMute, "Muted Play Mode required");
                Require(EditorApplication.timeSinceStartup < timeout, "Exhibition test timeout");
                EditorApplication.QueuePlayerLoopUpdate();
                if (run.MoveNext()) return;
            }
            catch (Exception e) { Debug.LogException(e); }
            EditorApplication.update -= Tick;
            (run as IDisposable)?.Dispose();
            run = null;
            Application.runInBackground = background;
            EditorApplication.isPlaying = false;
        }

        static IEnumerator CheckFinale(bool scare)
        {
            var prefs = typeof(SaveGame).Assembly.GetType("Jam.GamePrefs");
            Require((bool)prefs.GetProperty("Exhibition", Hidden).GetValue(null), "Visitor profile required");
            var key = (string)typeof(SaveGame).GetProperty("KeyData", Hidden).GetValue(null);
            var original = PlayerPrefs.GetString(key, null);
            prefs.GetMethod("SetString", Hidden).Invoke(null, new object[] { key,
                "{\"developed\":[0,1,2,3,4,5,6],\"act2\":" + (scare ? "true" : "false") + ",\"flash\":1}" });
            GameSession.ContinueGame();
            while (!Act2Director.Instance || !Act2Director.Instance.Active) yield return null;
            var act = Act2Director.Instance;
            var p = act.photographer;
            Require(StoryDirector.Instance.DevelopedStoryShots == 6 && p && act.player &&
                !act.player.InputLocked && act.player.StrafeInvert == -1f && Door.GhostMode &&
                Candelabra.GhostMode && !Object.FindAnyObjectByType<Jam.Player.MagnesiumFlash>().enabled,
                "Act 2 controls or handover");
            Debug.Log("[Finale] Six shots restored, ceiling controls active");
            p.Freeze();
            Require(p.GetComponent<PhotographerFinalScare>(), "No scare interaction");
            act.FlashHit(1f);
            float until = Time.time + 3f;
            while (Time.time < until) yield return null;
            Require(!p.GetComponent<PhotographerFinalScare>() && !act.player.InputLocked &&
                !act.interactor.Locked && act.Exposure01 < 0.1f && p.Current != LivingPhotographer.State.Petrified &&
                Object.FindAnyObjectByType<FearMeterUI>().GetComponent<CanvasGroup>().alpha > 0.95f,
                "Stale scare, meter or lock after exposure");
            Debug.Log("[Finale] Restart after full exposure passed");
            if (scare)
            {
                var settings = InputSystem.settings;
                var routing = settings.editorInputBehaviorInPlayMode;
                var focus = settings.backgroundBehavior;
                Keyboard keyboard = null;
                try
                {
                    settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                    settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
                    keyboard = InputSystem.AddDevice<Keyboard>();
                    p.Freeze();
                    var target = p.transform.position + Vector3.forward * 0.8f;
                    target.y = act.player.transform.position.y;
                    act.player.Teleport(target, act.player.transform.rotation);
                    var final = p.GetComponent<PhotographerFinalScare>();
                    Require(final && final.whiteFlash, "Missing scare after restart");
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.E));
                    while (!act.interactor.UseHeld) yield return null;
                    CheckMovementHint(act);
                    final.Interact(act.interactor);
                    while (final.whiteFlash.alpha < 0.15f) yield return null;
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                    while (act.interactor.UseHeld || final.whiteFlash.alpha > 0f) yield return null;
                    Require(p.Current == LivingPhotographer.State.Petrified, "Early release triggered escape");
                    Debug.Log("[Finale] Short hold cancelled");
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.E));
                    while (!act.interactor.UseHeld) yield return null;
                    final.Interact(act.interactor);
                    while (p.Current == LivingPhotographer.State.Petrified) yield return null;
                    Require(p.Current == LivingPhotographer.State.Fleeing || p.Current == LivingPhotographer.State.Gone,
                        "Full hold failed");
                    Debug.Log("[Finale] Full hold triggered escape");
                }
                finally
                {
                    if (keyboard != null) InputSystem.RemoveDevice(keyboard);
                    settings.editorInputBehaviorInPlayMode = routing;
                    settings.backgroundBehavior = focus;
                }
            }
            else
            {
                var candles = Candelabra.All.Where(c => c && c.HasFlame && c.IsLit).ToArray();
                Require(candles.Length > 0, "Missing candles");
                foreach (var candle in candles) candle.Extinguish();
                Debug.Log("[Finale] Candles out: " + candles.Length + ", photographer: " + p.Current);
            }
            DroppedPlate plate;
            while (!(plate = Object.FindAnyObjectByType<DroppedPlate>())) yield return null;
            Require(p.Current == LivingPhotographer.State.Gone && plate.CanInteract(act.interactor), "Plate locked");
            int finished = 0;
            act.Finished += () => finished++;
            plate.Interact(act.interactor);
            plate.Interact(act.interactor);
            while (!act.viewer.IsOpen) yield return null;
            Require(act.viewer.image.texture && act.player.InputLocked, "Missing finale photograph");
            Debug.Log("[Finale] Dropped plate opens the final photograph");
            while (finished == 0) yield return null;
            while (act.credits.group.alpha < 0.99f) yield return null;
            Require(!string.IsNullOrWhiteSpace(act.credits.text.text), "Empty credits");
            Debug.Log("[Finale] Credits visible");
            act.credits.scrollSpeed *= 20f;
            while (SceneManager.GetActiveScene().name != GameSession.MenuScene) yield return null;
            int frame = Time.frameCount;
            while (Time.frameCount < frame + 5) yield return null;
            Require(finished == 1 && !Door.GhostMode && !Candelabra.GhostMode &&
                !Act2Director.Instance && !AudioListener.pause && Time.timeScale == 1f &&
                Cursor.lockState != CursorLockMode.Locked && PlayerPrefs.GetString(key, null) == original,
                "State leaked to menu");
            Debug.Log("[Finale] PASS: menu restored and personal slot untouched");
        }

        const BindingFlags InstanceHidden = BindingFlags.Instance | BindingFlags.NonPublic;

        static void CheckMovementHint(Act2Director act)
        {
            var prompt = Object.FindAnyObjectByType<Jam.Interaction.InteractionPromptUI>();
            var door = Object.FindObjectsByType<Door>().First(d => d.CanInteract(act.interactor));
            var focus = typeof(Jam.Interaction.Interactor).GetProperty("Current");
            var speed = typeof(Jam.Player.FirstPersonController).GetProperty("CurrentSpeed");
            var original = act.interactor.Current;
            float previous = act.player.CurrentSpeed;
            var update = prompt.GetType().GetMethod("Update", InstanceHidden);
            try
            {
                focus.SetValue(act.interactor, door);
                speed.SetValue(act.player, 1f);
                door.Interact(act.interactor);
                typeof(Door).GetMethod("Update", InstanceHidden).Invoke(door, null);
                update.Invoke(prompt, null);
                Require(door.CanInteract(act.interactor) && prompt.label.enabled &&
                    prompt.label.text == "Остановитесь и снова удерживайте " + GameControls.Label(Command.Use), "Movement hint RU");
                GameLanguage.Toggle();
                update.Invoke(prompt, null);
                Require(prompt.label.text == "Stand still and hold " + GameControls.Label(Command.Use) + " again", "Movement hint EN");
                GameSettings.SetShowHints(false);
                update.Invoke(prompt, null);
                Require(!prompt.label.enabled, "Movement hint still visible");
                Debug.Log("[Finale] Interrupted hold hint passed in Russian, English and hints off");
            }
            finally
            {
                if (GameLanguage.English) GameLanguage.Toggle();
                GameSettings.SetShowHints(true);
                focus.SetValue(act.interactor, original);
                speed.SetValue(act.player, previous);
            }
        }

        static void ConfirmReset()
        {
            var resets = Object.FindObjectsByType<ExhibitionReset>();
            Require(resets.Length == 1, "Expected exactly one staff reset controller");
            typeof(ExhibitionReset).GetField("deadline", InstanceHidden).SetValue(resets[0], Time.unscaledTime + 5f);
            typeof(ExhibitionReset).GetMethod("Confirm", InstanceHidden).Invoke(resets[0], null);
        }

        static IEnumerator CheckTutorial()
        {
            var prefs = typeof(SaveGame).Assembly.GetType("Jam.GamePrefs");
            Require((bool)prefs.GetProperty("Exhibition", Hidden).GetValue(null), "Visitor profile required");
            foreach (var key in new[] { "E", "F" })
            {
                GameSession.StartGame();
                while (!StoryDirector.Instance || !GearPickup.Waiting) yield return null;
                int frame = Time.frameCount;
                while (Time.frameCount < frame + 6) yield return null;
                var camera = Object.FindAnyObjectByType<PortableCamera>();
                var station = camera.GetComponent<CameraStation>();
                var room = Object.FindAnyObjectByType<Darkroom>();
                var intro = Object.FindAnyObjectByType<IntroLetter>();
                var player = room.player;
                while (player.InputLocked)
                {
                    typeof(IntroLetter).GetField("_skipped", InstanceHidden).SetValue(intro, true);
                    yield return null;
                }
                Require(!camera.TryPickUp(), "Camera available before practice");
                AutoPlaytest.Teleport(player, room.standPoint.position, room.standPoint.forward);
                Object.FindAnyObjectByType<GearPickup>().Interact(room.interactor);
                var forward = station.transform.forward;
                forward.y = 0f;
                var spot = station.transform.position - forward.normalized * 0.9f;
                AutoPlaytest.Teleport(player, spot, forward);
                float until = Time.time + 0.6f;
                while (Time.time < until) yield return null;
                station.Interact(room.interactor);
                Require(station.Current == CameraStation.State.Exposing && !camera.TryPickUp(), "Shutter lock failed");
                station.Interact(room.interactor);
                while (station.Current == CameraStation.State.Exposing) yield return null;
                Require(station.Current == CameraStation.State.PlateReady && !camera.PickupLocked, "No practice shot");
                AutoPlaytest.Teleport(player, room.standPoint.position, room.standPoint.forward);
                frame = Time.frameCount;
                while (Time.frameCount < frame + 6) yield return null;
                var hints = Object.FindAnyObjectByType<TutorialHints>();
                var objective = (string)typeof(TutorialHints).GetMethod("PhotoObjective", InstanceHidden)
                    .Invoke(hints, new object[] { false });
                Require(objective.Contains("Вернитесь в прихожую") && !camera.IsCarried &&
                    station.Current == CameraStation.State.PlateReady && camera.inventory.Count == 0 &&
                    StoryDirector.Instance.DevelopedCount == 0 && !SaveGame.HasSave, "Walk-away guard failed: " + objective);
                Debug.Log("[Practice] Walk-away and repeated shutter passed");
                AutoPlaytest.Teleport(player, spot, forward);
                if (key == "E") station.Interact(room.interactor);
                else Require(camera.TryPickUp(), "F pickup failed");
                station.Interact(room.interactor);
                Require(camera.IsCarried && !camera.TryPickUp() && !camera.TryPlace() &&
                    camera.inventory.Count == 1 && station.Current == CameraStation.State.Idle, "Duplicate or lost practice gear");
                Debug.Log("[Practice] " + key + " picked up exactly one plate and retained the camera");
                AutoPlaytest.Teleport(player, room.standPoint.position, room.standPoint.forward);
                room.Interact(room.interactor);
                while (room.Busy) yield return null;
                Require(camera.IsCarried && camera.inventory.Count == 0 && StoryDirector.Instance.DevelopedCount == 1 &&
                    StoryDirector.Instance.DevelopedStoryShots == 0 && SaveGame.HasSave &&
                    !(bool)typeof(PortableCamera).GetProperty("AwaitingPracticeDevelopment", InstanceHidden).GetValue(camera),
                    "Practice development did not unlock placement");
                if (key == "E")
                {
                    while (room.viewer.IsOpen || player.InputLocked) yield return null;
                    foreach (var step in CheckAlbum(0)) yield return step;
                    foreach (var step in DevelopStoryPrint(1, null)) yield return step;
                    foreach (var step in CheckAlbum(1)) yield return step;
                }
                ConfirmReset();
                while (SceneManager.GetActiveScene().name != GameSession.MenuScene) yield return null;
                Require(!SaveGame.HasSave, "Practice save leaked");
                Debug.Log("[Practice] PASS " + key);
            }
        }

        public static void StartPrintChecks() => StartMuted(CheckPrints());

        static IEnumerator CheckPrints()
        {
            var prefs = typeof(SaveGame).Assembly.GetType("Jam.GamePrefs");
            Require((bool)prefs.GetProperty("Exhibition", Hidden).GetValue(null), "Visitor profile required");
            var key = (string)typeof(SaveGame).GetProperty("KeyData", Hidden).GetValue(null);
            prefs.GetMethod("SetString", Hidden).Invoke(null, new object[] { key, "{\"developed\":[0]}" });
            GameSession.ContinueGame();
            while (!StoryDirector.Instance || StoryDirector.Instance.DevelopedCount != 1) yield return null;
            var directory = System.IO.Directory.CreateDirectory("Builds/KamaDev/Checks/" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
            for (int i = 1; i <= 2; i++)
                foreach (var step in DevelopStoryPrint(i, directory.FullName)) yield return step;
            ConfirmReset();
            while (SceneManager.GetActiveScene().name != GameSession.MenuScene) yield return null;
            Debug.Log("[Print] PASS " + directory.FullName);
        }

        public static void StartBatchChecks() => StartMuted(CheckBatch());

        public static void StartSupplyChecks() => StartMuted(CheckSupplies());

        public static void StartGraphicsChecks() => StartMuted(CheckGraphics());

        static IEnumerator CheckGraphics()
        {
            var prefs = typeof(SaveGame).Assembly.GetType("Jam.GamePrefs");
            Require((bool)prefs.GetProperty("Exhibition", Hidden).GetValue(null), "Visitor profile required");
            var art = GameObject.Find("Art").GetComponent<UnityEngine.UI.RawImage>();
            var original = art.texture;
            var settings = Object.FindObjectsByType<UnityEngine.UI.Button>().First(b =>
                b.GetComponent<UnityEngine.UI.Text>() is { } text && text.text == GameLanguage.Get("Настройки"));
            settings.onClick.Invoke();
            var slider = Object.FindObjectsByType<UnityEngine.UI.Slider>().First(s =>
                s.transform.parent.name.StartsWith("Row_" + GameLanguage.Get("Яркость")));
            var smoothing = Object.FindObjectsByType<UnityEngine.UI.Button>().First(b => b.name == "Smoothing");
            foreach (bool smooth in new[] { false, true })
            {
                slider.value = smooth ? slider.minValue : slider.maxValue;
                if (GameSettings.Smooth != smooth) smoothing.onClick.Invoke();
                Require(art.texture == original && original && art.material.shader.name == "Jam/LowResOutput" &&
                    Mathf.Approximately(Shader.GetGlobalFloat("_JamBrightness"), smooth ? 0.6f : 1.8f) &&
                    Mathf.Approximately(art.material.GetFloat("_Dither"), smooth ? 0f : 0.35f), "Preview mismatch");
            }
            Debug.Log("[Graphics] Original 2D art, brightness range and menu dithering passed");
            for (int pass = 0; pass < 2; pass++)
            {
                GameSession.StartGame();
                while (!StoryDirector.Instance) yield return null;
                int frame = Time.frameCount;
                while (Time.frameCount < frame + 5) yield return null;
                var level = Object.FindAnyObjectByType<LevelSettings>();
                var material = (Material)typeof(LevelSettings).GetField("_mat", InstanceHidden).GetValue(level);
                var target = level.mainCamera.targetTexture;
                Require(target && target.IsCreated() && level.vertexSnap && level.dither > 0f &&
                    GameSettings.Smooth == (pass == 0) &&
                    Mathf.Approximately(Shader.GetGlobalFloat("_JamBrightness"), pass == 0 ? 0.6f : 1.8f),
                    "Graphics settings lost on load");
                foreach (bool smooth in new[] { GameSettings.Smooth, true, false })
                {
                    GameSettings.SetSmooth(smooth);
                    var snap = Shader.GetGlobalVector("_PS1SnapRes");
                    Require((Vector2)snap == (smooth ? Vector2.zero : level.snapResolution) &&
                        Mathf.Approximately(material.GetFloat("_Dither"), smooth ? 0f : level.dither) &&
                        material.GetFloat("_Levels") == level.colorLevels && level.mainCamera.targetTexture == target,
                        "Smoothing changed the render target or lost scene parameters");
                }
                GameSettings.SetBrightness(1.8f);
                Debug.Log("[Graphics] Game pass " + pass + " restored " + level.snapResolution + " and " + level.dither);
                if (pass == 0) GameSession.ReturnToMenu();
                else ConfirmReset();
                while (SceneManager.GetActiveScene().name != GameSession.MenuScene) yield return null;
                Require(!target && Shader.GetGlobalVector("_PS1SnapRes") == Vector4.zero, "Stale camera or vertex snap");
            }
            Debug.Log("[Graphics] PASS after reload and reset");
        }

        static IEnumerator CheckSupplies()
        {
            var prefs = typeof(SaveGame).Assembly.GetType("Jam.GamePrefs");
            Require((bool)prefs.GetProperty("Exhibition", Hidden).GetValue(null), "Visitor profile required");
            var key = (string)typeof(SaveGame).GetProperty("KeyData", Hidden).GetValue(null);
            var original = PlayerPrefs.GetString(key, null);
            prefs.GetMethod("SetString", Hidden).Invoke(null, new object[] { key, "{\"developed\":[0],\"flash\":0}" });
            GameSession.ContinueGame();
            while (!StoryDirector.Instance || StoryDirector.Instance.DevelopedCount != 1) yield return null;
            var room = Object.FindAnyObjectByType<Darkroom>();
            var death = Object.FindAnyObjectByType<DeathAndCheckpoint>();
            var flash = Object.FindAnyObjectByType<Jam.Player.MagnesiumFlash>();
            int empty = 0, fired = 0, changes = 0;
            flash.Empty += _ => empty++;
            flash.Fired += _ => fired++;
            flash.ChargesChanged += _ => changes++;
            Require(flash.Charges == 0 && flash.maxCharges == 3, "Empty checkpoint refilled");
            flash.Fire();
            Require(empty == 1 && fired == 0 && changes == 0 && flash.Charges == 0, "Empty flash spent a charge");
            room.Interact(room.interactor);
            room.Interact(room.interactor);
            Require(flash.Charges == 3 && changes == 1 && !room.CanInteract(room.interactor), "Supply duplicated");
            flash.Fire();
            flash.Fire();
            Require(flash.Charges == 2 && fired == 1 && changes == 2, "Cooldown spent an extra charge");
            Debug.Log("[Supplies] Empty save, dry flash, refill and cooldown passed");
            foreach (var step in TakeStoryShot(1)) yield return step;
            room.Interact(room.interactor);
            Require(room.Busy && flash.Charges == 2, "Bench refilled instead of developing");
            while (room.Busy || room.viewer.IsOpen || room.player.InputLocked) yield return null;
            Require(flash.Charges == 2 && changes == 2 && StoryDirector.Instance.DevelopedStoryShots == 1,
                "Unexpected reward on development");
            room.Interact(room.interactor);
            Require(flash.Charges == 3 && changes == 3, "Missing explicit refill");
            flash.Fire();
            Require(flash.Charges == 2 && fired == 2, "Second flash failed");
            var album = Object.FindAnyObjectByType<FamilyAlbum>();
            var slot = album.frames.First(f => f && f.sceneIndex == 1);
            var developed = typeof(AlbumFrame).GetProperty("DevelopedPhoto", InstanceHidden);
            var saved = (Texture)developed.GetValue(slot);
            while (room.inventory.HasRoom)
            {
                var image = new RenderTexture(32, 32, 0);
                image.Create();
                Require(room.inventory.Add(new Jam.Exposure.Plate { Image = image }), "Missing plate");
            }
            var pending = room.inventory.Plates.ToArray();
            typeof(MargaretAI).GetMethod("Catch", InstanceHidden).Invoke(death.margaret, null);
            Require(room.player.InputLocked && pending.Length == 3, "Death not started");
            while (room.player.InputLocked) yield return null;
            Require(room.inventory.Count == 0 && pending.All(p => !p.Image) && saved &&
                saved == (Texture)developed.GetValue(slot) && StoryDirector.Instance.DevelopedStoryShots == 1 &&
                SaveGame.HasSave && flash.Charges == 2 && changes == 4 && !room.interactor.Locked,
                "Death changed magnesium or saved photograph, or left undeveloped plates");
            ConfirmReset();
            while (SceneManager.GetActiveScene().name != GameSession.MenuScene) yield return null;
            Require(PlayerPrefs.GetString(key, null) == original && !SaveGame.HasSave, "Profile leaked");
            Debug.Log("[Supplies] PASS bench priority, three plates lost, album and two charges retained");
        }

        static IEnumerator CheckBatch()
        {
            var prefs = typeof(SaveGame).Assembly.GetType("Jam.GamePrefs");
            Require((bool)prefs.GetProperty("Exhibition", Hidden).GetValue(null), "Visitor profile required");
            var key = (string)typeof(SaveGame).GetProperty("KeyData", Hidden).GetValue(null);
            var original = PlayerPrefs.GetString(key, null);
            prefs.GetMethod("SetString", Hidden).Invoke(null, new object[] { key, "{\"developed\":[0]}" });
            GameSession.ContinueGame();
            while (!StoryDirector.Instance || StoryDirector.Instance.DevelopedCount != 1) yield return null;
            var room = Object.FindAnyObjectByType<Darkroom>();
            var order = new[] { 2, 1, 4 };
            int starts = 0, reveals = 0, stings = 0, batches = 0;
            var credited = new System.Collections.Generic.List<int>();
            room.DevelopStarted += _ => starts++;
            room.PlatesDeveloped += (_, plates) => batches++;
            room.viewer.FirstStoryRevealed += () => reveals++;
            room.viewer.Stung += () => stings++;
            StoryDirector.Instance.PlateDeveloped += (scene, plate) => credited.Add(scene.index);
            foreach (int index in order)
            {
                foreach (var step in TakeStoryShot(index)) yield return step;
                Require(room.inventory.Plates.Last().Scenes.Contains(index), "Wrong shot " + index);
                Debug.Log("[Batch] Captured " + index);
            }
            var plates = room.inventory.Plates.ToArray();
            Require(!room.inventory.HasRoom && plates.Length == 3, "Unexpected bag capacity");
            AutoPlaytest.Teleport(room.player, room.standPoint.position, room.standPoint.forward);
            room.Interact(room.interactor);
            room.Interact(room.interactor);
            Require(room.Busy && room.inventory.Plates.SequenceEqual(plates) && GameObject.Find("DevelopingPrint"),
                "Plates lost before development");
            while (room.Busy || room.viewer.IsOpen || room.player.InputLocked) yield return null;
            Require(starts == 1 && batches == 1 && reveals == 1 && stings == 0 && credited.SequenceEqual(order) &&
                room.inventory.Count == 0 && SaveGame.HasSave, "Incorrect batch events: " + string.Join(",", credited));
            Require(PlateCounterUI.Instance.hint.text == "Добавлено в альбом: 3", "Missing batch feedback");
            var hung = (System.Collections.Generic.List<HungPlate>)typeof(Darkroom).GetField("_hung", InstanceHidden).GetValue(room);
            Require(hung.Select(h => h.Plate).SequenceEqual(plates), "Wrong rope order");
            Debug.Log("[Batch] One tray, one first reveal, three credited, original order");
            GameSession.ReturnToMenu();
            while (SceneManager.GetActiveScene().name != GameSession.MenuScene) yield return null;
            GameSession.ContinueGame();
            while (!StoryDirector.Instance || SaveGame.PendingRestore) yield return null;
            int frame = Time.frameCount;
            while (Time.frameCount < frame + 8) yield return null;
            room = Object.FindAnyObjectByType<Darkroom>();
            var album = Object.FindAnyObjectByType<FamilyAlbum>();
            hung = (System.Collections.Generic.List<HungPlate>)typeof(Darkroom).GetField("_hung", InstanceHidden).GetValue(room);
            Require(hung.Count == 3 && StoryDirector.Instance.DevelopedStoryShots == 3 &&
                Vector3.Distance(room.player.transform.position, room.standPoint.position) < 1.5f, "Batch checkpoint lost");
            var marks = Object.FindObjectsByType<Transform>(FindObjectsInactive.Include);
            for (int i = 0; i < order.Length; i++)
            {
                int index = order[i];
                var slot = album.frames.First(f => f && f.sceneIndex == index);
                var photo = (Texture)typeof(AlbumFrame).GetProperty("DevelopedPhoto", InstanceHidden).GetValue(slot);
                var mark = marks.FirstOrDefault(t => t.name == $"TripodMarks_{index:00}");
                Require(mark && !mark.gameObject.activeSelf && photo && slot.picture &&
                    PrintPixels(photo).SequenceEqual(PrintPixels(hung[i].Plate.Image)), "Wrong restored print or mark " + index);
            }
            ConfirmReset();
            while (SceneManager.GetActiveScene().name != GameSession.MenuScene) yield return null;
            Require(PlayerPrefs.GetString(key, null) == original && !SaveGame.HasSave, "Profile leaked");
            Debug.Log("[Batch] PASS restored rope pixels, album, marks, checkpoint and personal save");
        }

        static Color32[] PrintPixels(Texture source)
        {
            var prev = RenderTexture.active;
            var target = RenderTexture.GetTemporary(64, 48);
            var copy = new Texture2D(64, 48, TextureFormat.RGBA32, false);
            try
            {
                Graphics.Blit(source, target);
                RenderTexture.active = target;
                copy.ReadPixels(new Rect(0, 0, 64, 48), 0, 0);
                return copy.GetPixels32();
            }
            finally
            {
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(target);
                Object.Destroy(copy);
            }
        }

        static IEnumerable TakeStoryShot(int index)
        {
            var room = Object.FindAnyObjectByType<Darkroom>();
            var camera = Object.FindAnyObjectByType<PortableCamera>();
            var station = camera.GetComponent<CameraStation>();
            var player = room.player;
            var scene = StoryDirector.Instance.scenes.First(s => s && s.index == index);
            var ghost = Object.FindAnyObjectByType<MargaretAI>();
            if (ghost) ghost.Calm(120f, player.transform.position);
            var forward = scene.viewPoint.forward;
            forward.y = 0f;
            forward.Normalize();
            camera.PlaceAt(AutoPlaytest.Floor(scene.viewPoint.position), forward);
            AutoPlaytest.Teleport(player, station.transform.position - forward * 0.9f, forward);
            float until = Time.time + 0.6f;
            while (Time.time < until) yield return null;
            station.Interact(room.interactor);
            while (station.Current == CameraStation.State.Exposing) yield return null;
            Require(station.Current == CameraStation.State.PlateReady && camera.TryPickUp(), "Shot unavailable " + index);
        }

        static IEnumerable DevelopStoryPrint(int index, string directory)
        {
            foreach (var step in TakeStoryShot(index)) yield return step;
            var room = Object.FindAnyObjectByType<Darkroom>();
            var player = room.player;
            var scene = StoryDirector.Instance.scenes.First(s => s && s.index == index);
            AutoPlaytest.Teleport(player, room.standPoint.position, room.standPoint.forward);
            room.Interact(room.interactor);
            while (room.Busy) yield return null;
            Require(scene.Current == PastScene.State.Developed && StoryDirector.Instance.DevelopedStoryShots == index,
                "Scene not credited " + index);
            if (directory != null)
            {
                float until = Time.unscaledTime + room.viewer.developSeconds + 0.6f;
                while (Time.unscaledTime < until) yield return null;
                Require(room.viewer.IsOpen, "Print closed early");
                string path = System.IO.Path.Combine(directory, "scene" + index + ".png");
                ScreenCapture.CaptureScreenshot(path, 2);
                while (!System.IO.File.Exists(path)) yield return null;
                Debug.Log("[Print] " + path);
            }
            while (room.viewer.IsOpen || player.InputLocked) yield return null;
        }

        static IEnumerable CheckAlbum(int count)
        {
            var type = typeof(FamilyAlbum).Assembly.GetType("Jam.Gameplay.PocketAlbum");
            var pocket = Object.FindAnyObjectByType(type);
            T Field<T>(string name) => (T)type.GetField(name, InstanceHidden).GetValue(pocket);
            var settings = InputSystem.settings;
            var routing = settings.editorInputBehaviorInPlayMode;
            var focus = settings.backgroundBehavior;
            Keyboard board = null;
            try
            {
                settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
                board = InputSystem.AddDevice<Keyboard>();
                foreach (var key in new[] { Key.J, count == 0 ? Key.LeftArrow : Key.RightArrow, Key.J })
                {
                    InputSystem.QueueStateEvent(board, new KeyboardState(key));
                    int frame = Time.frameCount;
                    while (Time.frameCount < frame + 3) yield return null;
                    InputSystem.QueueStateEvent(board, new KeyboardState());
                    frame = Time.frameCount;
                    while (Time.frameCount < frame + 3) yield return null;
                    if (key == Key.J) continue;
                    var photo = Field<UnityEngine.UI.RawImage>("_photograph");
                    var reference = Field<UnityEngine.UI.RawImage>("_reference");
                    var title = Field<UnityEngine.UI.Text>("_title").text;
                    Require(Field<bool>("_open") && Time.timeScale == 0f && Field<int>("_page") == count &&
                        title.Contains(count + " из 6") && photo.enabled && photo.texture &&
                        reference.enabled == (count == 1), "Incorrect album page: " + title);
                    Debug.Log("[Practice] J + " + key + ": " + title);
                }
                Require(!Field<bool>("_open") && Time.timeScale == 1f && !AudioListener.pause, "Album stayed open");
            }
            finally
            {
                if (board != null) InputSystem.RemoveDevice(board);
                settings.editorInputBehaviorInPlayMode = routing;
                settings.backgroundBehavior = focus;
            }
        }

        static IEnumerator CheckTransitions()
        {
            var prefs = typeof(SaveGame).Assembly.GetType("Jam.GamePrefs");
            Require((bool)prefs.GetProperty("Exhibition", Hidden).GetValue(null), "Visitor profile required");
            var key = (string)typeof(SaveGame).GetProperty("KeyData", Hidden).GetValue(null);
            var original = PlayerPrefs.GetString(key, null);
            foreach (var state in new[] { "tray", "letter", "chase", "album", "death", "pause", "credits" })
            {
                Debug.Log("[Reset] Starting " + state);
                if (state == "letter") GameSession.StartGame();
                else
                {
                    prefs.GetMethod("SetString", Hidden).Invoke(null, new object[] { key, "{\"developed\":[0,1]}" });
                    GameSession.ContinueGame();
                }
                while (!StoryDirector.Instance || SaveGame.PendingRestore) yield return null;
                int frame = Time.frameCount;
                while (Time.frameCount < frame + 6) yield return null;
                var room = Object.FindAnyObjectByType<Darkroom>();
                var death = Object.FindAnyObjectByType<DeathAndCheckpoint>();
                var ghost = death.margaret;
                Require(StoryDirector.Instance.DevelopedCount == (state == "letter" ? 0 : 2), "Wrong checkpoint");
                RenderTexture photo = null;
                switch (state)
                {
                    case "tray":
                        photo = new RenderTexture(32, 32, 0);
                        photo.Create();
                        Require(room.inventory.Add(new Jam.Exposure.Plate { Image = photo }), "Inventory full");
                        room.Interact(room.interactor);
                        while (!GameObject.Find("DevelopingPrint")) yield return null;
                        Require(room.Busy && room.player.InputLocked, "Tray inactive");
                        break;
                    case "letter":
                        var intro = Object.FindAnyObjectByType<IntroLetter>();
                        while (!intro.paper.gameObject.activeInHierarchy ||
                            !intro.paper.TryGetComponent<CanvasGroup>(out var paper) || paper.alpha < 0.9f)
                            yield return null;
                        break;
                    case "chase":
                        typeof(MargaretAI).GetMethod("SetState", InstanceHidden).Invoke(ghost, new object[] { MargaretAI.State.Chase });
                        Require(ghost.Current == MargaretAI.State.Chase && ghost.isActiveAndEnabled, "Chase inactive");
                        break;
                    case "album":
                        var type = typeof(FamilyAlbum).Assembly.GetType("Jam.Gameplay.PocketAlbum");
                        var pocket = Object.FindAnyObjectByType(type);
                        type.GetMethod("Open", InstanceHidden).Invoke(pocket, null);
                        Require((bool)type.GetField("_open", InstanceHidden).GetValue(pocket) && Time.timeScale == 0f, "Album closed");
                        break;
                    case "death":
                        typeof(MargaretAI).GetMethod("Catch", InstanceHidden).Invoke(ghost, null);
                        while (death.blackout.alpha < 0.8f) yield return null;
                        Require(death.player.InputLocked, "Death inactive");
                        break;
                    case "pause":
                        Object.FindAnyObjectByType<Jam.UI.PauseMenu>().Open();
                        Require(Jam.UI.PauseMenu.IsOpen && Time.timeScale == 0f, "Pause inactive");
                        break;
                    case "credits":
                        var credits = Object.FindAnyObjectByType<EndCredits>(FindObjectsInactive.Include);
                        credits.ShowAsync().Forget();
                        while (credits.group.alpha < 0.9f) yield return null;
                        break;
                }
                var sources = Object.FindObjectsByType<AudioSource>().Where(s => s.gameObject.scene == room.gameObject.scene).ToArray();
                ConfirmReset();
                while (SceneManager.GetActiveScene().name != GameSession.MenuScene) yield return null;
                frame = Time.frameCount;
                while (Time.frameCount < frame + 8) yield return null;
                Require(!room && !StoryDirector.Instance && !Jam.UI.PauseMenu.IsOpen &&
                    !SaveGame.HasSave && !SaveGame.PendingRestore && PlayerPrefs.GetString(key, null) == original &&
                    Time.timeScale == 1 && !AudioListener.pause && Cursor.lockState != CursorLockMode.Locked &&
                    sources.All(s => !s) && !GameObject.Find("DevelopingPrint"), "State leaked after " + state);
                Require(!photo, "Undeveloped photograph survived reset");
                Debug.Log("[Reset] PASS " + state);
            }
        }

        static IEnumerator Check()
        {
            var prefs = typeof(SaveGame).Assembly.GetType("Jam.GamePrefs");
            Require((bool)prefs.GetProperty("Exhibition", Hidden).GetValue(null), "Visitor profile required");
            var key = (string)typeof(SaveGame).GetProperty("KeyData", Hidden).GetValue(null);
            var set = prefs.GetMethod("SetString", Hidden);
            var original = PlayerPrefs.GetString(key, null);
            void Inject(string raw) => set.Invoke(null, new object[] { key, raw });
            foreach (var raw in new[] { "{", "{}", "{\"developed\":null}", "{\"developed\":[]}",
                "{\"developed\":[1]}", "{\"developed\":[0,8]}", "{\"developed\":[0,5]}",
                "{\"developed\":[0,6]}", "{\"developed\":[0],\"act2\":true}" })
            {
                Inject(raw);
                Require(!SaveGame.HasSave, "Accepted invalid checkpoint " + raw);
            }
            foreach (var raw in new[] { "{\"developed\":[0]}", "{\"developed\":[0,4,2]}",
                "{\"developed\":[0,4,2,1,3,5,6],\"act2\":true}" })
            {
                Inject(raw);
                Require(SaveGame.HasSave, "Rejected checkpoint " + raw);
            }
            Debug.Log("[Stand] 9 invalid and 3 valid checkpoints passed");
            Inject("{");
            double worst = 0;
            for (int i = 1; i <= 10; i++)
            {
                if (i == 2) GameSettings.SetShowText(false);
                if (i == 3) GameSettings.SetShowHints(false);
                GameSession.StartGame();
                while (SceneManager.GetActiveScene().name != GameSession.GameScene || !StoryDirector.Instance)
                    yield return null;
                int frame = Time.frameCount;
                while (Time.frameCount < frame + 5) yield return null;
                Require(!SaveGame.HasSave && StoryDirector.Instance.DevelopedCount == 0, "Dirty new game");
                var intro = Object.FindAnyObjectByType<IntroLetter>();
                if (i == 2)
                {
                    Require(intro && intro.houseImage && intro.houseImage.gameObject.activeInHierarchy &&
                        (!intro.paper || !intro.paper.gameObject.activeInHierarchy), "Blank letter");
                    var credits = Object.FindAnyObjectByType<EndCredits>(FindObjectsInactive.Include);
                    Require(credits && credits.ShowAsync().GetAwaiter().IsCompleted, "Invisible credits");
                    Debug.Log("[Stand] House visible, paper hidden and credits skipped");
                }
                if (i == 3) Require(intro && intro.paper && intro.paper.gameObject.activeInHierarchy &&
                    GameSettings.ShowText && !GameSettings.ShowHints, "Hints hid the letter");
                Inject("{\"developed\":[0]}");
                GameSettings.SetShowHints(false);
                GameLanguage.Toggle();
                if (i % 2 == 0) { Time.timeScale = 0; AudioListener.pause = true; }
                double start = EditorApplication.timeSinceStartup;
                ConfirmReset();
                while (SceneManager.GetActiveScene().name != GameSession.MenuScene) yield return null;
                frame = Time.frameCount;
                while (Time.frameCount < frame + 5) yield return null;
                worst = Math.Max(worst, EditorApplication.timeSinceStartup - start);
                Require(!SaveGame.HasSave && !SaveGame.PendingRestore && !GameLanguage.English &&
                    GameSettings.ShowHints && Time.timeScale == 1 && !AudioListener.pause &&
                    Cursor.lockState != CursorLockMode.Locked && !StoryDirector.Instance &&
                    PlayerPrefs.GetString(key, null) == original, "Reset failed " + i);
                Debug.Log($"[Stand] {i}/10, slowest menu load {worst:F2}s");
            }
        }
    }
}
