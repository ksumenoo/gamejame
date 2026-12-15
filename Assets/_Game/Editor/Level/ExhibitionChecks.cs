using System;
using System.Collections;
using System.Reflection;
using Jam.Gameplay;
using UnityEditor;
using UnityEngine;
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

        public static void StartChecks()
        {
            if (run != null || !Application.isPlaying || !EditorUtility.audioMasterMute ||
                SceneManager.GetActiveScene().name != GameSession.MenuScene) return;
            background = Application.runInBackground;
            Application.runInBackground = true;
            run = Check();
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
            run = null;
            Application.runInBackground = background;
            EditorApplication.isPlaying = false;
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
