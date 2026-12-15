using System.Collections.Generic;
using Jam.Exposure;
using Jam.Gameplay;
using Jam.Player;
using UnityEngine;
using Random = UnityEngine.Random;

namespace Jam.Audio
{
    /// <summary>
    /// Звук игры. Пул источников + SoundBank. Сам подписывается на события систем (шаги, заслонки, проявка,
    /// вспышка, свеча, двери, Маргарет). Нет клипа — тишина без ошибок.
    /// </summary>
    [DefaultExecutionOrder(-80)]
    public class JamAudio : MonoBehaviour
    {
        public static JamAudio Instance { get; private set; }

        public SoundBank bank;
        [Min(4)] public int poolSize = 16;
        [Range(0f, 1f)] public float masterVolume = 1f;

        [Header("Маргарет")]
        [Tooltip("Ближе этого шёпот на полной громкости.")]
        public float whisperNear = 2f;
        [Tooltip("Дальше этого шёпота не слышно.")]
        public float whisperFar = 10f;

        readonly List<AudioSource> _pool = new();
        readonly Dictionary<string, int> _lastClip = new();
        int _next;
        AudioSource _ambient, _whisper;
        MargaretAI _margaret;
        FirstPersonController _player;
        Door[] _houseDoors;
        Door _lastHouseDoor;
        float _nextHouseNoise;
        float _quietUntil;
        float _ambientGain = 1f;
        Darkroom _darkroom;
        float _nextBoard;
        Vector2Int? _lastBoard;

        void Awake()
        {
            Instance = this;
            for (int i = 0; i < poolSize; i++)
            {
                var go = new GameObject("SFX_" + i);
                go.transform.SetParent(transform, false);
                var src = go.AddComponent<AudioSource>();
                src.playOnAwake = false;
                src.rolloffMode = AudioRolloffMode.Linear;
                _pool.Add(src);
            }
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        void Start()
        {
            Hook();
            _ambient = StartLoop("ambient", null);
            _houseDoors = FindObjectsByType<Door>();
            _nextHouseNoise = Time.time + 16f;
        }

        // ---------------- API ----------------

        /// <summary>Проиграть звук. position == null — 2D.</summary>
        public static void Play(string key, Vector3? position = null)
        {
            if (Instance) Instance.PlayInternal(key, position);
        }

        void PlayInternal(string key, Vector3? position, float volumeScale = 1f)
        {
            var e = bank ? bank.Get(key) : null;
            if (e == null || e.clips.Count == 0) return;
            int count = e.clips.Count;
            int index;
            if (count > 1 && _lastClip.TryGetValue(key, out int previous) && previous < count)
            {
                index = Random.Range(0, count - 1);
                if (index >= previous) index++;
            }
            else index = Random.Range(0, count);
            var clip = e.clips[index];
            if (!clip) return;
            _lastClip[key] = index;

            // Moving an active source would drag the previous sound into a different room.
            int slot = _next;
            for (int i = 0; i < _pool.Count; i++)
            {
                int candidate = (_next + i) % _pool.Count;
                if (_pool[candidate].isPlaying) continue;
                slot = candidate;
                break;
            }
            var src = _pool[slot];
            if (src.isPlaying) src.Stop();
            _next = (slot + 1) % _pool.Count;
            Setup(src, e, position);
            src.pitch = 1f + Random.Range(-e.pitchJitter, e.pitchJitter);
            src.PlayOneShot(clip, e.volume * masterVolume * volumeScale);
        }

        /// <summary>Зацикленный звук. parent == null — 2D. Возвращает источник (или null, если клипа нет).</summary>
        public AudioSource StartLoop(string key, Transform parent)
        {
            var e = bank ? bank.Get(key) : null;
            if (e == null || e.clips.Count == 0 || !e.clips[0]) return null;
            var go = new GameObject("Loop_" + key);
            go.transform.SetParent(parent ? parent : transform, false);
            var src = go.AddComponent<AudioSource>();
            Setup(src, e, parent ? parent.position : null);
            src.clip = e.clips[0];
            src.loop = true;
            src.volume = e.volume * masterVolume;
            src.Play();
            return src;
        }

        void Setup(AudioSource src, SoundBank.Entry e, Vector3? position)
        {
            bool spatial = e.spatial && position.HasValue;
            src.spatialBlend = spatial ? 1f : 0f;
            src.maxDistance = e.maxDistance;
            src.minDistance = 1f;
            src.rolloffMode = AudioRolloffMode.Linear;
            if (spatial && src.transform.parent == transform) src.transform.position = position.Value;
        }

        // ---------------- подписки ----------------

        void Hook()
        {
            _player = FindAnyObjectByType<FirstPersonController>();
            if (_player) _player.Footstep += Footstep;

            foreach (var cam in FindObjectsByType<ObscuraCamera>())
            {
                cam.ExposureStarted += c => Play("shutter_open", c.transform.position);
                cam.ExposureFinished += (c, _) => Play("shutter_close", c.transform.position);
            }

            _darkroom = FindAnyObjectByType<Darkroom>();
            foreach (var dr in FindObjectsByType<Darkroom>())
                dr.DevelopStarted += d =>
                {
                    _nextHouseNoise = Mathf.Max(_nextHouseNoise, Time.time + 10f);
                    if (!d.audioSource || !d.developClip) Play("develop", d.transform.position);
                };

            foreach (var v in FindObjectsByType<PlateViewer>())
            {
                v.Stung += () => Play("sting");
                v.FirstStoryRevealed += FirstStoryNoise;
            }

            foreach (var f in FindObjectsByType<MagnesiumFlash>())
            {
                f.Fired += x => Play("flash");
                f.Empty += x => Play("flash_empty");
            }

            foreach (var c in FindObjectsByType<HandCandle>())
            {
                c.Extinguished += x => Play("candle_out");
                c.Lit += x => Play("candle_light");
            }

            foreach (var h in FindObjectsByType<HandObscura>())
            {
                h.Raised += x => Play("obscura_raise");
                h.SceneAligned += (x, s) => Play("scene_align");
            }

            Door.AnyDoor += (d, kind) => Play(kind, d.transform.position);

            _margaret = FindAnyObjectByType<MargaretAI>();
            if (_margaret)
            {
                _margaret.CaughtPlayer += m => Play("caught");
                _margaret.StateChanged += (m, s) => { if (s == MargaretAI.State.Chase) Play("margaret_chase"); };
                _whisper = StartLoop("margaret_whisper", _margaret.transform);
                if (_whisper) _whisper.spatialBlend = 0.6f; // слышно «в голове», но с направлением
            }
        }

        void OnDisable() => Door.ClearAnyDoor();

        void Update()
        {
            _ambientGain = Mathf.MoveTowards(_ambientGain, Time.time < _quietUntil ? 0.24f : 1f,
                Time.deltaTime * (Time.time < _quietUntil ? 6f : 0.65f));
            if (_ambient && bank) _ambient.volume = (bank.Get("ambient")?.volume ?? 0f) * masterVolume * _ambientGain;
            if (_player && !_player.InputLocked && !Door.GhostMode && !GearPickup.Waiting &&
                Time.time >= _nextHouseNoise && (!_darkroom || !_darkroom.Busy) &&
                (!StoryDirector.Instance || StoryDirector.Instance.DevelopedCount > 0) &&
                (!_margaret || _margaret.Current != MargaretAI.State.Chase))
                PlayHouseNoise();

            if (_whisper && _margaret)
            {
                float d = _margaret.DistanceToPlayer;
                float k = 1f - Mathf.InverseLerp(whisperNear, whisperFar, d);
                var e = bank ? bank.Get("margaret_whisper") : null;
                _whisper.volume = k * k * (e != null ? e.volume : 1f) * masterVolume;
            }
        }

        // The same short sections of the wooden floor creak on each visit.
        void Footstep(FirstPersonController player)
        {
            Vector3 p = player.transform.position;
            PlayInternal("footstep", p, player.IsSneaking ? 0.22f : 1f);
            if (Door.GhostMode || (_darkroom && (_darkroom.PlayerInside || _darkroom.Busy)) ||
                (_margaret && _margaret.Current == MargaretAI.State.Chase)) return;
            var board = new Vector2Int(Mathf.FloorToInt(p.x / 1.6f), Mathf.FloorToInt(p.z / 0.55f));
            if (board == _lastBoard) return;
            _lastBoard = board;
            if (Time.time < _nextBoard || Time.time < _quietUntil ||
                ((board.x * 31 + board.y * 13) & 7) != 2) return;
            _nextBoard = Time.time + 3.5f;
            _nextHouseNoise = Mathf.Max(_nextHouseNoise, Time.time + 4f);
            PlayInternal("prop_creak", p, player.IsSneaking ? 0.055f : Random.Range(0.13f, 0.21f));
        }

        void FirstStoryNoise()
        {
            if (!_player || !bank || bank.Get("prop_creak") == null) return;
            _quietUntil = Time.time + 1.15f;
            _nextHouseNoise = Mathf.Max(_nextHouseNoise, Time.time + 14f);
            var body = _player.transform;
            PlayInternal("prop_creak", body.position - body.forward * 1.7f + body.right * 0.8f, 0.75f);
        }

        void PlayHouseNoise()
        {
            _nextHouseNoise = Time.time + Random.Range(18f, 32f);
            Door chosen = null;
            int candidates = 0;
            foreach (var door in _houseDoors)
            {
                if (!door || !door.isActiveAndEnabled || door == _lastHouseDoor) continue;
                float distance = (door.transform.position - _player.transform.position).sqrMagnitude;
                if (distance < 9f || distance > 100f) continue;
                if (Random.Range(0, ++candidates) == 0) chosen = door;
            }
            if (!chosen) return;
            _lastHouseDoor = chosen;
            PlayInternal("prop_creak", chosen.transform.position + Vector3.up, 0.26f);
        }
    }
}
