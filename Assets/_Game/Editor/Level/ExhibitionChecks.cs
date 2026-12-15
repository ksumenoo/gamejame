using System;
using System.Collections;
using System.Linq;
using System.Reflection;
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

        public static void StartChecks(bool finale = false, bool scare = false)
        {
            if (run != null || !Application.isPlaying || !EditorUtility.audioMasterMute ||
                SceneManager.GetActiveScene().name != GameSession.MenuScene) return;
            background = Application.runInBackground;
            Application.runInBackground = true;
            run = finale ? CheckFinale(scare) : Check();
            timeout = EditorApplication.timeSinceStartup + 150;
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
                var resets = Object.FindObjectsByType<ExhibitionReset>();
                Require(resets.Length == 1, "Expected exactly one staff reset controller");
                const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
                double start = EditorApplication.timeSinceStartup;
                typeof(ExhibitionReset).GetField("deadline", instance).SetValue(resets[0], Time.unscaledTime + 5f);
                typeof(ExhibitionReset).GetMethod("Confirm", instance).Invoke(resets[0], null);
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
