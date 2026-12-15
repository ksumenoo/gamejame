using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using Jam.Audio;
using Jam.Exposure;
using Jam.Interaction;
using Jam.Player;
using NaughtyAttributes;
using UnityEngine;

namespace Jam.Gameplay
{
    /// <summary>
    /// Проявочная. Верстак с кюветами: E — «Проявить пластины».
    /// Красный свет, несколько секунд в темноте, затем пластины висят на верёвке (их можно рассмотреть по E),
    /// StoryDirector засчитывает сцены, ставится чекпойнт у верстака. Проявленная сцена сразу показывается на весь экран.
    /// Зона комнаты — просто Bounds (без триггер-коллайдера, чтобы не мешать лучу взаимодействия).
    /// </summary>
    public class Darkroom : MonoBehaviour, IInteractable
    {
        [Header("Ссылки")]
        public PlateInventory inventory;
        public PlateViewer viewer;
        public FirstPersonController player;
        public Interactor interactor;
        public HandObscura hand;
        public DeathAndCheckpoint checkpoint;

        [Header("Комната")]
        [Tooltip("Где стоит игрок у верстака — сюда же ставится чекпойнт.")]
        public Transform standPoint;
        [Tooltip("Красная лампа.")]
        public Light redLight;
        public float redIdle = 0.5f;
        public float redDeveloping = 2.2f;
        [Tooltip("Пластина в сумке, игрок снаружи: красный свет разгорается и пульсирует, выливаясь в коридор, — зовёт проявлять.")]
        public float redCalling = 1.6f;
        public float redCallingRange = 8f;
        [Tooltip("Обычный свет комнаты — гаснет, пока игрок внутри.")]
        public Light roomLight;
        public Bounds roomBounds;

        [Header("Верёвка")]
        public Transform rope;
        public Vector3 ropeStart = new(-1.1f, 0f, 0f);
        public Vector3 ropeEnd = new(1.1f, 0f, 0f);
        [Min(1)] public int ropeSlots = 6;
        public Vector2 hungPlateSize = new(0.32f, 0.24f);
        [Tooltip("Материал URP/Unlit для висящих пластин — копируется на каждую.")]
        public Material hungPlateMaterial;
        [Tooltip("Шаблон прищепки (выключенный объект). Копия вешается на верх каждой пластины.")]
        public GameObject clothespin;

        [Header("Проявка")]
        [Min(0.1f)] public float developSeconds = 0.8f;
        public bool interactiveTray = true;
        Renderer _tray;

        [Header("Звук (необязательно)")]
        public AudioSource audioSource;
        public AudioClip developClip;

        [ShowNativeProperty] public bool Busy { get; private set; }
        [ShowNativeProperty] public bool PlayerInside { get; private set; }

        public event Action<Darkroom, IReadOnlyList<Plate>> PlatesDeveloped;
        public event Action<Darkroom> DevelopStarted;

        readonly List<HungPlate> _hung = new();
        float _roomLightBase;
        MagnesiumFlash _flash;

        bool HasPlates => inventory && inventory.Count > 0;
        bool CanUseMagnesiumSupply => _flash && _flash.isActiveAndEnabled && !Door.GhostMode;
        bool NeedsMagnesium => CanUseMagnesiumSupply && _flash.Charges < _flash.maxCharges;

        public string Prompt => Busy ? GameLanguage.Get("Проявка…")
            : HasPlates ? string.Format(GameLanguage.Get("Проявить пластины ({0})"), inventory.Count)
            : NeedsMagnesium ? GameLanguage.Get("Пополнить запас магния")
            : CanUseMagnesiumSupply ? GameLanguage.Get("Запас магния полон")
            : GameLanguage.Get("Нет пластин");

        public bool CanInteract(Interactor who) => !Busy && (HasPlates || NeedsMagnesium);

        public void Interact(Interactor who)
        {
            if (!CanInteract(who)) return;
            if (HasPlates)
            {
                DevelopAsync(destroyCancellationToken).Forget();
                return;
            }
            _flash.AddCharges(_flash.maxCharges - _flash.Charges);
            if (PlateCounterUI.Instance) PlateCounterUI.Instance.ShowHint(string.Format(GameLanguage.Get("Запас магния пополнен: {0}."), _flash.Charges));
        }

        void Start()
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            if (Environment.GetCommandLineArgs().Contains("-classic-darkroom")) interactiveTray = false;
#endif
            if (interactiveTray)
            {
                var tray = GameObject.Find("DR_podnos2_Cube.003");
                if (tray) _tray = tray.GetComponent<Renderer>();
            }
            if (player) _flash = player.GetComponentInChildren<MagnesiumFlash>(true);
            if (roomLight) _roomLightBase = roomLight.intensity;
            if (redLight) redLight.intensity = redIdle;
        }

        float _redRangeBase = -1f;
        float _nextBeacon;

        /// <summary>Красный свет зовёт за обскурой, на проявку или за магнием, когда заряды закончились.</summary>
        void UpdateCalling()
        {
            if (!redLight || Busy) return;
            if (_redRangeBase < 0f) _redRangeBase = redLight.range;
            bool calling = (HasPlates || GearPickup.Waiting || (CanUseMagnesiumSupply && _flash.Charges == 0)) && !PlayerInside;
            float targetI = calling ? redCalling * (0.75f + 0.25f * Mathf.Sin(Time.time * 2.2f)) : redIdle;
            float targetR = calling ? redCallingRange : _redRangeBase;
            redLight.intensity = Mathf.MoveTowards(redLight.intensity, targetI, Time.deltaTime * 2f);
            // в сумке пластины — проявочная ещё и щёлкает затвором: тот же звук, что ведёт к обскуре и к штативу
            if (calling && !GearPickup.Waiting && Time.time >= _nextBeacon)
            {
                _nextBeacon = Time.time + 8f;
                if (player && (player.transform.position - transform.position).sqrMagnitude > 4f * 4f)
                    JamAudio.Play("shutter_close", transform.position + Vector3.up);
            }
            redLight.range = Mathf.MoveTowards(redLight.range, targetR, Time.deltaTime * 4f);
        }

        void Update()
        {
            UpdateCalling();
            if (!player) return;
            bool inside = roomBounds.size != Vector3.zero && roomBounds.Contains(player.transform.position + Vector3.up);
            if (inside == PlayerInside) return;
            PlayerInside = inside;
            if (roomLight)
            {
                roomLight.DOKill();
                roomLight.DOIntensity(inside ? 0f : _roomLightBase, 0.6f).SetLink(gameObject);
            }
        }

        [Button("Проявить (тест)")]
        void DebugDevelop()
        {
            if (Application.isPlaying) DevelopAsync(destroyCancellationToken).Forget();
        }

        async UniTaskVoid DevelopAsync(CancellationToken ct)
        {
            if (Busy || !inventory || inventory.Count == 0) return;
            Busy = true;
            List<Plate> plates;
            var story = StoryDirector.Instance;
            int previousShots = story ? story.DevelopedStoryShots : 0;
            PastScene developedScene = null;
            Plate developedPlate = null;
            int accepted = 0, repeats = 0, blanks = 0;

            try
            {
                if (hand) hand.SetHeld(false);
                if (audioSource && developClip) audioSource.PlayOneShot(developClip);
                DevelopStarted?.Invoke(this);

                if (redLight)
                {
                    redLight.DOKill();
                    redLight.DOIntensity(redDeveloping, 0.8f).SetLink(gameObject);
                }
                // Keep the entire batch in the inventory until the interactive part succeeds.
                Plate preview = inventory.Plates.FirstOrDefault(p => story && story.scenes.Any(s =>
                    s && s.Current == PastScene.State.Visible && p.Scenes.Contains(s.index))) ?? inventory.Plates.Last();
                if (_tray && player && interactor && hand && hand.eyes && viewer && viewer.plateMaterial && preview.Image)
                    await TrayDevelopment.Play(this, _tray, preview.Image, story && story.DevelopedCount > 0, ct);
                else
                    await UniTask.Delay(TimeSpan.FromSeconds(developSeconds), cancellationToken: ct);
                ct.ThrowIfCancellationRequested();
                if (inventory.Count == 0) return;
                plates = inventory.TakeAll();

                // тёмные сцены (коридор, проявочная) иначе на пластине — только шум и белый призрак
                foreach (var plate in plates) AutoLevels(plate.Image);

                foreach (var plate in plates)
                {
                    var scene = story ? story.TryDevelop(plate) : null;
                    bool repeat = !scene && (plate.AlreadyDeveloped || plate.Scenes.Count > 0);
                    plate.Blank = !scene && !repeat;
                    if (scene)
                    {
                        accepted++;
                        if (!developedScene)
                        {
                            developedScene = scene;
                            developedPlate = plate;
                        }
                    }
                    else if (repeat) repeats++;
                    else blanks++;
                    Hang(plate);
                }

                if (checkpoint && standPoint) checkpoint.SetCheckpoint(standPoint.position, standPoint.rotation);
            }
            finally
            {
                Busy = false;
                if (redLight)
                {
                    redLight.DOKill();
                    redLight.DOIntensity(redIdle, 1.2f).SetLink(gameObject);
                }
            }

            PlatesDeveloped?.Invoke(this, plates);

            // сюжетная пластина — сразу на весь экран, со стингером
            if (viewer)
            {
                var toShow = developedPlate ?? plates.LastOrDefault();
                bool firstStory = story && previousShots == 0 && story.DevelopedStoryShots > 0;
                if (toShow != null)
                    await viewer.ShowAsync(toShow, sting: developedScene && developedScene.index > 0 && !firstStory,
                        firstStory: firstStory);
            }

            if (!ct.IsCancellationRequested && story && !story.AllDeveloped && PlateCounterUI.Instance)
            {
                string feedback;
                if (accepted > 1 && repeats == 0 && blanks == 0)
                    feedback = string.Format(GameLanguage.Get("Добавлено в альбом: {0}"), accepted);
                else if (accepted == 1 && repeats == 0 && blanks == 0)
                    feedback = developedScene.index == 0 ? GameLanguage.Get("Учебный снимок готов. Следующие ракурсы подскажет альбом.") : GameLanguage.Get("Снимок добавлен в альбом.");
                else if (accepted == 0 && blanks == 0)
                    feedback = GameLanguage.Get("Эта сцена уже засчитана. Найдите в альбоме другой ракурс.");
                else if (accepted == 0 && repeats == 0)
                    feedback = GameLanguage.Get("Пластина не засчитана. Проверьте ракурс и попробуйте снова.");
                else
                    feedback = string.Format(GameLanguage.Get("Зачтено: {0} · повторов: {1} · нужно переснять: {2}"), accepted, repeats, blanks);
                PlateCounterUI.Instance.ShowHint(feedback);
            }
        }

        /// <summary>
        /// Автояркость пластины при проявке: самое тёмное — в чёрное, светлое — в белое (яркий призрак может уйти в белое),
        /// средние тона чуть приподняты. Тёмная сцена становится читаемой, светлая почти не меняется.
        /// </summary>
        static void AutoLevels(RenderTexture rt)
        {
            if (!rt) return;
            var prev = RenderTexture.active;
            // Считаем гистограмму в экранных тонах и для HDR-накопителя, и для ARGB32.
            var display = RenderTexture.GetTemporary(rt.width, rt.height, 0,
                RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Graphics.Blit(rt, display);
            RenderTexture.active = display;
            var t = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);
            t.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(display);
            var px = t.GetPixels32();
            var hist = new int[256];
            foreach (var c in px) hist[(c.r * 77 + c.g * 150 + c.b * 29) >> 8]++;
            int Pct(float q)
            {
                int need = (int)(px.Length * q), acc = 0;
                for (int i = 0; i < 256; i++) { acc += hist[i]; if (acc >= need) return i; }
                return 255;
            }
            int lo = Pct(0.01f), hi = Pct(0.96f), mid = Pct(0.5f);
            if (hi - lo < 10) { Destroy(t); return; } // ровный кадр — не трогаем
            // Поднимаем середину тонов плавно до белой точки: на редких светлых
            // фигурах должны сохраниться черты лица и складки одежды.
            float gamma = Mathf.Lerp(0.70f, 1f, Mathf.Clamp01((mid - lo) / 105f));
            var lut = new byte[256];
            for (int i = 0; i < 256; i++)
            {
                float v = Mathf.Clamp01((float)(i - lo) / (255 - lo));
                lut[i] = (byte)Mathf.RoundToInt(Mathf.Pow(v, gamma) * 255f);
            }
            for (int i = 0; i < px.Length; i++) { var c = px[i]; px[i] = new Color32(lut[c.r], lut[c.g], lut[c.b], c.a); }
            t.SetPixels32(px);
            t.Apply();
            Graphics.Blit(t, rt);
            Destroy(t);
        }

        /// <summary>Продолжение из сохранения: снимок снова висит на верёвке.</summary>
        public void HangRestored(Texture tex)
        {
            if (!tex) return;
            var rt = new RenderTexture(tex.width, tex.height, 0, RenderTextureFormat.ARGB32) { filterMode = FilterMode.Point, name = "RestoredPlate" };
            rt.Create();
            Graphics.Blit(tex, rt);
            Hang(new Plate { Image = rt });
        }

        void Hang(Plate plate)
        {
            if (!rope || plate == null || !plate.Image) return;

            if (_hung.Count >= ropeSlots)
            {
                var oldest = _hung[0];
                _hung.RemoveAt(0);
                if (oldest) Destroy(oldest.gameObject); // пластину при этом освобождает HungPlate
            }

            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = "HungPlate";
            Destroy(go.GetComponent<Collider>());
            var box = go.AddComponent<BoxCollider>(); // у квада MeshCollider односторонний — луч сзади не попадёт
            box.size = new Vector3(1f, 1f, 0.05f);
            box.isTrigger = true; // взгляд (E) её находит, а тело проходит сквозь — не застрять под верёвкой

            go.transform.SetParent(rope, false);
            go.transform.localScale = new Vector3(hungPlateSize.x, hungPlateSize.y, 1f);
            go.transform.localRotation = Quaternion.identity;

            if (clothespin)
            {
                // держатель гасит неравномерный масштаб квада — прищепка не вытягивается
                var holder = new GameObject("Clothespin").transform;
                holder.SetParent(go.transform, false);
                holder.localScale = new Vector3(1f / hungPlateSize.x, 1f / hungPlateSize.y, 1f);
                holder.localPosition = new Vector3(0f, 0.5f - 0.045f / hungPlateSize.y, 0f);
                var pin = Instantiate(clothespin, holder);
                pin.transform.localPosition = Vector3.zero;
                pin.SetActive(true);
            }

            var hung = go.AddComponent<HungPlate>();
            hung.Init(plate, viewer, hungPlateMaterial);
            _hung.Add(hung);
            Relayout();

            // пластина «вешается» — коротко качнуть
            go.transform.DOPunchRotation(new Vector3(0f, 0f, 12f), 0.6f, 6, 0.4f).SetLink(go);
        }

        void Relayout()
        {
            int n = _hung.Count;
            for (int i = 0; i < n; i++)
            {
                float t = ropeSlots <= 1 ? 0.5f : (float)i / (ropeSlots - 1);
                _hung[i].transform.localPosition = Vector3.Lerp(ropeStart, ropeEnd, t) + Vector3.down * (hungPlateSize.y * 0.5f + 0.03f);
            }
        }

#if UNITY_EDITOR
        void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(1f, 0.2f, 0.1f, 0.4f);
            Gizmos.DrawWireCube(roomBounds.center, roomBounds.size);
            if (rope)
            {
                Gizmos.DrawLine(rope.TransformPoint(ropeStart), rope.TransformPoint(ropeEnd));
            }
        }
#endif
    }
}
