#if JAM_ROUTE_CHECK && UNITY_STANDALONE_WIN && !UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Profiling;
using Jam.Player;

namespace Jam.Gameplay
{
    // Compiled exclusively by the diagnostic Windows build. Never use the owner's preferences.
    public sealed class WindowsRouteCheck : MonoBehaviour
    {
        readonly List<float> samples = new(4096);
        string stage;
        float deadline;
        int errors;
        int pass;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            if (!Application.isBatchMode || !GamePrefs.Exhibition ||
                !Environment.GetCommandLineArgs().Contains("-routeCheck")) return;
            var host = new GameObject("WindowsRouteCheck");
            DontDestroyOnLoad(host);
            host.AddComponent<WindowsRouteCheck>();
        }

        void LogError(string message, string stack, LogType type)
        {
            if (type == LogType.Exception || type == LogType.Error || type == LogType.Assert) errors++;
        }

        void Update()
        {
            if (Time.realtimeSinceStartup > deadline)
            {
                Debug.LogError("[Route] Timeout " + stage);
                Application.Quit(2);
                enabled = false;
            }
        }

        void Step(string label)
        {
            stage = label;
            deadline = Time.realtimeSinceStartup + 60f;
            Debug.Log($"[Route] {pass} {stage}");
        }

        static void Check(bool ok, string reason)
        {
            if (!ok) throw new InvalidOperationException("[Route] " + reason);
        }

        static Vector3 Floor(Vector3 p)
        {
            foreach (var hit in Physics.RaycastAll(p + Vector3.up * 0.5f, Vector3.down, 6f, ~0,
                QueryTriggerInteraction.Ignore).OrderBy(h => h.distance))
                if (hit.normal.y > 0.7f && !hit.collider.GetComponentInParent<FirstPersonController>() &&
                    !hit.collider.GetComponentInParent<MargaretAI>() && !hit.collider.GetComponentInParent<PortableCamera>())
                    return hit.point;
            return new Vector3(p.x, 0, p.z);
        }

        static void Capture(Texture source, string name)
        {
            Check(source, "No image " + name);
            var prev = RenderTexture.active;
            var rt = RenderTexture.GetTemporary(source.width, source.height, 0);
            var image = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
            try
            {
                Graphics.Blit(source, rt);
                RenderTexture.active = rt;
                image.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                File.WriteAllBytes(name + ".png", image.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
                Destroy(image);
            }
        }

        IEnumerator Start()
        {
            Application.logMessageReceived += LogError;
            Application.runInBackground = true;
            Application.targetFrameRate = 120;
            Step("boot " + SystemInfo.graphicsDeviceName + " " + Screen.width + "x" + Screen.height);
            yield return null;
            int passes = Environment.GetCommandLineArgs().Contains("-singleRoute") ? 1 : 3;
            for (pass = 1; pass <= passes; pass++)
            {
                GamePrefs.ResetVisitor();
                GameSettings.SetShowHints(pass != 1);
                if (pass == 2) GameLanguage.Toggle();
                if (pass == 3) GameSettings.SetShowText(false);
                Step("new game");
                GameSession.StartGame();
                while (!StoryDirector.Instance || !GearPickup.Waiting) yield return null;
                yield return new WaitForSeconds(0.4f);
                var story = StoryDirector.Instance;
                var room = FindAnyObjectByType<Darkroom>();
                var player = room.player;
                var camera = FindAnyObjectByType<PortableCamera>();
                var station = camera.GetComponent<CameraStation>();
                var intro = FindAnyObjectByType<IntroLetter>();
                var ghost = FindAnyObjectByType<MargaretAI>(FindObjectsInactive.Include);
                Check(story.DevelopedCount == 0 && !SaveGame.HasSave, "Dirty start");
                if (player.InputLocked) typeof(IntroLetter).GetField("_skipped", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(intro, true);
                while (player.InputLocked) yield return null;
                Check(story.Aggression == 0 && story.scenes.All(s => !s || s.index == 0 || s.Current != PastScene.State.Visible),
                    "Threat or story unlocked before practice");
                var hints = FindAnyObjectByType<TutorialHints>();
                void CheckHelp(string word)
                {
                    if (pass != 1) return;
                    const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                    var method = typeof(TutorialHints).GetMethod("PracticeReminder", flags);
                    Check(method.Invoke(hints, new object[] { false }) == null, "Old reminder " + word);
                    typeof(TutorialHints).GetField("_stepSince", flags).SetValue(hints, Time.time - 31f);
                    var line = (string)method.Invoke(hints, new object[] { false });
                    Check(line != null && line.Contains(word) && !line.Contains("%"), "Missing step " + word);
                }
                CheckHelp("обскура");
                room.viewer.autoCloseSeconds = 0.7f;
                int reveals = 0, stings = 0;
                room.viewer.FirstStoryRevealed += () => reveals++;
                room.viewer.Stung += () => stings++;
                player.Teleport(room.standPoint.position, room.standPoint.rotation);
                FindAnyObjectByType<GearPickup>().Interact(room.interactor);
                CheckHelp("щелчка");
                yield return new WaitForSeconds(0.5f);
                for (int i = 0; i <= 6; i++)
                {
                    Step("shot " + i);
                    Time.timeScale = 4f;
                    var scene = story.scenes.First(s => s && s.index == i);
                    Check(scene.Current == PastScene.State.Visible, "Locked scene " + i);
                    foreach (var sw in scene.switches) if (sw) sw.Set(true);
                    var dir = i == 0 ? station.transform.forward : scene.viewPoint.forward;
                    dir.y = 0;
                    dir.Normalize();
                    if (i != 0) camera.PlaceAt(Floor(scene.viewPoint.position), dir);
                    var spot = station.transform.position - dir * 0.9f;
                    player.Teleport(Floor(spot) + Vector3.up * 0.05f, Quaternion.LookRotation(dir));
                    if (ghost && ghost.isActiveAndEnabled) ghost.Calm(300f, player.transform.position);
                    if (i == 3) scene.requiredOpenDoor.SetOpen(false);
                    yield return new WaitForSeconds(1f);
                    if (i == 3)
                    {
                        station.Interact(room.interactor);
                        while (station.Current == CameraStation.State.Exposing) yield return null;
                        var invalid = station.TakePlate();
                        Check(invalid != null && invalid.Scenes.Count == 0, "Closed door credited");
                        invalid.Release();
                        scene.requiredOpenDoor.Interact(room.interactor);
                        yield return new WaitForSeconds(scene.requiredOpenDoor.openTime + 0.3f);
                    }
                    if (i == 1)
                    {
                        Time.timeScale = 1f;
                        samples.Clear();
                        float end = Time.realtimeSinceStartup + 3f;
                        while (Time.realtimeSinceStartup < end) { samples.Add(Time.unscaledDeltaTime * 1000); yield return null; }
                        samples.Sort();
                        Debug.Log($"[Route] sample frames={samples.Count} median={samples[samples.Count/2]:F2}ms p95={samples[samples.Count*95/100]:F2}ms allocated={Profiler.GetTotalAllocatedMemoryLong()/1048576}MB");
                        Time.timeScale = 4f;
                    }
                    station.Interact(room.interactor);
                    while (station.Current == CameraStation.State.Exposing) yield return null;
                    Check(station.Current == CameraStation.State.PlateReady && station.ReadyPlate.Scenes.Contains(i), "Unmatched shot " + i);
                    if (i == 0) CheckHelp("забрать");
                    if (pass == 1) Capture(station.ReadyPlate.Image, "negative" + i);
                    if (pass == 2) station.Interact(room.interactor);
                    if (!camera.IsCarried) Check(camera.TryPickUp(), "Camera not picked up");
                    if (i == 0) CheckHelp("кювету");
                    player.Teleport(room.standPoint.position, room.standPoint.rotation);
                    if (ghost && ghost.isActiveAndEnabled) ghost.Calm(300f, player.transform.position);
                    room.Interact(room.interactor);
                    while (room.Busy) yield return null;
                    Check(story.DevelopedCount == i + 1 && story.DevelopedStoryShots == i && SaveGame.HasSave, "Failed development " + i);
                    if (i == 0) Check(story.Aggression > 0 && story.scenes.Where(s => s && s.index >= 1 && s.index <= 4)
                        .All(s => s.Current == PastScene.State.Visible), "Missing handover after practice");
                    if (pass == 1) Capture(room.viewer.image.texture, "print" + i);
                    while (room.viewer.IsOpen) yield return null;
                    Check(reveals == (i == 0 ? 0 : 1) && stings == Math.Max(0, i - 1), "Accent count " + i);
                }
                Step("act two");
                while (!Act2Director.Instance || !Act2Director.Instance.Active) yield return null;
                var act = Act2Director.Instance;
                Check(Door.GhostMode && Candelabra.GhostMode && !player.InputLocked, "Handover failed");
                foreach (var c in Candelabra.All.Where(c => c && c.HasFlame && c.IsLit).ToArray()) c.Extinguish();
                DroppedPlate plate;
                while (!(plate = FindAnyObjectByType<DroppedPlate>())) yield return null;
                Step("finale");
                act.credits.scrollSpeed *= 30;
                int finished = 0;
                act.Finished += () => finished++;
                plate.Interact(act.interactor);
                while (SceneManager.GetActiveScene().name != GameSession.MenuScene) yield return null;
                yield return null;
                Check(finished == 1 && !Door.GhostMode && !Candelabra.GhostMode && Time.timeScale == 1 &&
                    !AudioListener.pause && Cursor.lockState != CursorLockMode.Locked, "Finale state");
                Step("PASS");
            }
            Debug.Log("[Route] complete errors=" + errors);
            Application.Quit(errors == 0 ? 0 : 1);
        }
    }
}
#endif
