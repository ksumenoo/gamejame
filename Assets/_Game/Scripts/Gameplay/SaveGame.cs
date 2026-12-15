using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Jam.Exposure;
using Jam.Interaction;
using Jam.Player;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Jam.Gameplay
{
    /// <summary>
    /// Сохранение — автоматическое, в момент проявки (это и есть чекпойнт игры) и при начале акта 2.
    /// Хранится: какие сцены проявлены (значит, как изменился дом), снимки этих сцен (JPG — для альбома и верёвки),
    /// сколько магния, начат ли акт 2. Всё в PlayerPrefs: в браузере они живут в IndexedDB и переживают перезапуск.
    /// «Продолжить» в меню: GameSession.ContinueGame() → сцена игры без письма → игрок у верстака, дом как был.
    /// </summary>
    public static class SaveGame
    {
        static string KeyData => SavePrefix + "v1";
        static string KeyPlate => SavePrefix + "plate.";

#if UNITY_EDITOR
        const string PlaytestSlot = "Jam.AutoPlaytest.SaveSlot";
        static string SavePrefix => UnityEditor.SessionState.GetBool(PlaytestSlot, false) ? "jam.playtest.save." : "jam.save.";
        public static void UsePlaytestSlot(bool enabled)
        {
            if (enabled) UnityEditor.SessionState.SetBool(PlaytestSlot, true);
            else UnityEditor.SessionState.EraseBool(PlaytestSlot);
        }
#else
        const string SavePrefix = "jam.save.";
#endif

        [Serializable]
        class Data
        {
            public List<int> developed = new();
            public bool act2;
            public int flash = -1;
        }

        public static bool HasSave => ReadCheckpoint() != null;

        /// <summary>Следующая загрузка сцены игры — восстановить сохранение, а не начинать с письма.</summary>
        public static bool PendingRestore { get; set; }

        static Data ReadCheckpoint()
        {
            var raw = GamePrefs.GetString(KeyData, null);
            if (string.IsNullOrWhiteSpace(raw)) return null;
            Data data;
            try { data = JsonUtility.FromJson<Data>(raw); }
            catch (ArgumentException) { return null; }
            var shots = data?.developed;
            if (shots == null || !shots.Contains(0) || shots.Any(i => i < 0 || i > 6)) return null;
            // First four story photos may be taken in any order. Never restore past a locked page.
            if (shots.Contains(5) && !Enumerable.Range(1, 4).All(shots.Contains)) return null;
            if (shots.Contains(6) && !shots.Contains(5)) return null;
            if (data.act2 && !shots.Contains(6)) return null;
            return data;
        }

        static void Store(Data d)
        {
            GamePrefs.SetString(KeyData, JsonUtility.ToJson(d));
            GamePrefs.Save();
        }

        public static void Clear()
        {
            for (int i = 0; i <= 9; i++) GamePrefs.DeleteKey(KeyPlate + i);
            GamePrefs.DeleteKey(KeyData);
            GamePrefs.Save();
        }

        // ---------------- запись ----------------

        static void OnPlateDeveloped(PastScene scene, Plate plate)
        {
            if (!scene) return;
            var d = ReadCheckpoint() ?? new Data();
            if (!d.developed.Contains(scene.index)) d.developed.Add(scene.index);
            if (plate != null && plate.Image)
            {
                var jpg = ToJpg(plate.Image);
                if (jpg != null) GamePrefs.SetString(KeyPlate + scene.index, Convert.ToBase64String(jpg));
            }
            var flash = UnityEngine.Object.FindAnyObjectByType<MagnesiumFlash>();
            if (flash) d.flash = flash.Charges;
            Store(d);
            Debug.Log($"[Save] Сохранено: проявлены {string.Join(", ", d.developed)}.");
        }

        static void OnAct2Started()
        {
            var d = ReadCheckpoint() ?? new Data();
            d.act2 = true;
            Store(d);
            Debug.Log("[Save] Сохранено: акт 2.");
        }

        static byte[] ToJpg(RenderTexture rt)
        {
            var prev = RenderTexture.active;
            try
            {
                RenderTexture.active = rt;
                var t = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
                t.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                t.Apply();
                var bytes = t.EncodeToJPG(85);
                UnityEngine.Object.Destroy(t);
                return bytes;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Save] Не удалось сохранить снимок: " + e.Message);
                return null;
            }
            finally { RenderTexture.active = prev; }
        }

        static Texture2D LoadPlate(int index)
        {
            var s = GamePrefs.GetString(KeyPlate + index, null);
            if (string.IsNullOrEmpty(s)) return null;
            Texture2D t = null;
            try
            {
                var bytes = Convert.FromBase64String(s);
                t = new Texture2D(2, 2, TextureFormat.RGB24, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = "SavedPlate_" + index };
                if (t.LoadImage(bytes)) return t;
            }
            catch (Exception e) { Debug.LogWarning($"[Save] Не читается снимок {index}: {e.Message}"); }
            if (t) UnityEngine.Object.Destroy(t);
            return null;
        }

        // ---------------- подключение к сцене игры ----------------

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Init()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            OnSceneLoaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);
        }

        // sceneLoaded приходит после Awake объектов сцены, но до их Start — письмо ещё не началось, его можно отменить
        static void OnSceneLoaded(Scene s, LoadSceneMode mode)
        {
            if (!UnityEngine.Object.FindAnyObjectByType<StoryDirector>() || UnityEngine.Object.FindAnyObjectByType<Hook>()) return;
            var checkpoint = PendingRestore ? ReadCheckpoint() : null;
            PendingRestore = false;
            if (checkpoint != null)
            {
                var intro = UnityEngine.Object.FindAnyObjectByType<IntroLetter>(FindObjectsInactive.Include);
                if (intro)
                {
                    intro.showOnStart = false;
                    if (intro.group) { intro.group.alpha = 0f; intro.group.blocksRaycasts = false; }
                }
            }
            new GameObject("SaveGame").AddComponent<Hook>().checkpoint = checkpoint;
        }

        /// <summary>Живёт в сцене игры: подписывается на проявку и, если надо, восстанавливает сохранение.</summary>
        class Hook : MonoBehaviour
        {
            public Data checkpoint;
            StoryDirector _story;
            Act2Director _act2;

            IEnumerator Start()
            {
                _story = StoryDirector.Instance;
                _act2 = FindAnyObjectByType<Act2Director>();
                if (_story) _story.PlateDeveloped += OnPlateDeveloped;
                if (_act2) _act2.Started += OnAct2Started;
                if (checkpoint == null) yield break;
                // альбом рисует подсказки кадром позже, обскура на верстаке ставится при загрузке — даём всему встать
                for (int i = 0; i < 3; i++) yield return null;
                Restore();
            }

            void OnDestroy()
            {
                if (_story) _story.PlateDeveloped -= OnPlateDeveloped;
                if (_act2) _act2.Started -= OnAct2Started;
            }

            void Restore()
            {
                var d = checkpoint;
                // StoryDirector orders its own unlocks. Hang the prints in the order they were developed.
                var developed = new List<int>();
                foreach (int index in d.developed)
                    if (!developed.Contains(index)) developed.Add(index);
                var player = FindAnyObjectByType<FirstPersonController>();
                var room = FindAnyObjectByType<Darkroom>();

                // обучение пройдено: обскура в руках, дом проснулся; нулевая сцена снята — камера своя
                var gear = FindAnyObjectByType<GearPickup>();
                if (gear) gear.SkipTutorial(developed.Count > 0);

                if (_story) _story.Restore(developed);

                var album = FindAnyObjectByType<FamilyAlbum>();
                if (album && developed.Count > 0) album.RestorePocketAccess();
                foreach (var i in developed)
                {
                    var tex = LoadPlate(i);
                    if (!tex) continue;
                    if (album) album.RestoreDeveloped(i, tex);
                    if (room) room.HangRestored(tex);
                    if (!album) Destroy(tex);
                }

                var flash = FindAnyObjectByType<MagnesiumFlash>();
                if (flash && d.flash >= 0) flash.AddCharges(d.flash - flash.Charges);

                if (player && room && room.standPoint)
                {
                    player.Teleport(room.standPoint.position, room.standPoint.rotation);
                    if (room.checkpoint) room.checkpoint.SetCheckpoint(room.standPoint.position, room.standPoint.rotation);
                }
                var margaret = FindAnyObjectByType<MargaretAI>();
                if (margaret && player && margaret.isActiveAndEnabled) margaret.Calm(8f, player.transform.position);

                if (d.act2 && _act2) _act2.DebugJump(); // тот же вход в акт 2, что после перелома: потолок, Маргарет рядом
                else if (_story && _story.AllDeveloped) _story.ResumeTwist();
                Debug.Log($"[Save] Продолжение: проявлены {string.Join(", ", developed)}{(d.act2 ? ", акт 2" : "")}.");
            }
        }
    }
}
