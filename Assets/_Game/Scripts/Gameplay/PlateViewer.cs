using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using Jam.Exposure;
using Jam.Interaction;
using Jam.Player;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Jam.Gameplay
{
    /// <summary>
    /// Пластина на весь экран: проступает изображение, на резком — стингер, закрыть на E / Esc / ЛКМ.
    /// Пользуются проявочная и временный HUD. Пока открыт — игрок не двигается.
    /// </summary>
    public class PlateViewer : MonoBehaviour
    {
        public CanvasGroup group;
        public RawImage image;
        [Tooltip("Подпись под снимком (альбом). Пусто — не показывается.")]
        public Text caption;
        [Tooltip("Материал на шейдере Jam/PlateDisplay")]
        public Material plateMaterial;
        [Min(0.1f)] public float developSeconds = 1.2f;
        [Tooltip("Пластина закроется сама через столько секунд после проявления (0 — ждать игрока).")]
        public float autoCloseSeconds = 6f;

        [Header("Игрок (блокируется, пока смотрим)")]
        public FirstPersonController player;
        public Interactor interactor;

        [Header("Звук (необязательно)")]
        public AudioSource audioSource;
        public AudioClip developClip;
        public AudioClip stingClip;

        public bool IsOpen { get; private set; }
        public event Action<Plate> Closed;
        /// <summary>На пластине что-то резкое — момент «ой».</summary>
        public event Action Stung;
        public event Action FirstStoryRevealed;

        Material _mat;
        CancellationTokenSource _cts;

        static readonly int DevelopId = Shader.PropertyToID("_Develop");

        static bool ClosePressed() => GameControls.Pressed(Command.Use) || GameControls.Pressed(Command.Back) ||
            GameControls.Pressed(Command.Flash);

        void Awake()
        {
            GameTextVisibility.Track(caption);
            if (plateMaterial) _mat = new Material(plateMaterial);
            if (image) image.material = _mat;
            if (group)
            {
                group.alpha = 0f;
                group.blocksRaycasts = false;
                group.interactable = false;
            }
        }


        void OnDestroy()
        {
            _cts?.Cancel();
            _cts?.Dispose();
            if (_mat) Destroy(_mat);
        }

        /// <summary>Показать пластину и дождаться, пока игрок её закроет.</summary>
        public async UniTask ShowAsync(Plate plate, bool sting, bool firstStory = false)
        {
            if (plate == null || !plate.Image) return;
            // проявленный снимок показываем прямо, как отпечаток: вверх ногами комнату было не узнать
            await ShowTextureAsync(plate.Image, sting, false, plate.Blank ? 1.9f : -1f, firstStory: firstStory);
            Closed?.Invoke(plate);
        }

        static readonly int FlipId = Shader.PropertyToID("_Flip");
        static readonly int BrightnessId = Shader.PropertyToID("_Brightness");
        float _baseBrightness = -1f;
        static readonly int GrainId = Shader.PropertyToID("_Grain");
        static readonly int RedKeepId = Shader.PropertyToID("_RedKeep");
        static readonly int ContrastId = Shader.PropertyToID("_Contrast");
        static readonly int OverlayId = Shader.PropertyToID("_OverlayStrength");
        static readonly int VignetteId = Shader.PropertyToID("_Vignette");
        float[] _baseLook;

        /// <summary>Показать любую картинку как пластину (финальная пластина от художников). flip — перевернуть как обскура.</summary>
        /// <param name="clean">Снимок-подсказка: меньше зерна и царапин, без красного акцента — чтобы читалась комната.</param>
        public async UniTask ShowTextureAsync(Texture texture, bool sting, bool flip, float brightness = -1f, bool clean = false, string caption = null, bool firstStory = false)
        {
            if (!texture || IsOpen) return;
            _cts?.Cancel();
            _cts?.Dispose();
            _cts = CancellationTokenSource.CreateLinkedTokenSource(destroyCancellationToken);
            var ct = _cts.Token;

            IsOpen = true;
            SetPlayerLocked(true);
            try
            {
                image.texture = texture;
                if (this.caption) this.caption.text = caption ?? "";
                image.rectTransform.localScale = Vector3.one;
                // снимок из альбома — обычный отпечаток, без «пластинного» шейдера: тот съедает тёмные места, и комната не читается
                image.material = clean ? null : _mat;
                image.color = clean ? new Color(1f, 0.93f, 0.8f) : Color.white;
                if (_mat)
                {
                    _mat.SetFloat(DevelopId, 0f);
                    _mat.SetFloat(FlipId, flip ? 1f : 0f);
                    // пустая (засвеченная) пластина — белёсая
                    if (_baseBrightness < 0f) _baseBrightness = _mat.GetFloat(BrightnessId);
                    _mat.SetFloat(BrightnessId, brightness >= 0f ? brightness : _baseBrightness);
                    _baseLook ??= new[] { _mat.GetFloat(GrainId), _mat.GetFloat(RedKeepId), _mat.GetFloat(ContrastId), _mat.GetFloat(OverlayId) };
                    // пластина должна читаться: зерна и царапин поменьше, контраст мягче, красный — только акцентом
                    // пластина должна читаться: почти без зерна и царапин, мягкий контраст, светлее, красный — только акцентом
                    _mat.SetFloat(GrainId, clean ? 0.02f : 0.03f);
                    _mat.SetFloat(RedKeepId, clean ? 0f : 0.35f);
                    _mat.SetFloat(ContrastId, clean ? 1.15f : 0.89f);
                    _mat.SetFloat(OverlayId, clean ? 0.25f : 0.15f);
                    if (_mat.HasProperty(VignetteId)) _mat.SetFloat(VignetteId, 0.3f);
                    if (!clean && brightness < 0f) _mat.SetFloat(BrightnessId, 1.02f);
                }

                await WaitTween(group.DOFade(1f, 0.25f).SetLink(gameObject), ct);
                if (audioSource && developClip) audioSource.PlayOneShot(developClip);

                // проявление можно промотать: E / ЛКМ / Esc сразу показывают снимок целиком
                float t = 0f;
                var reveal = DOTween.To(() => t, v => { t = v; if (_mat) _mat.SetFloat(DevelopId, v); }, 1f, developSeconds)
                    .SetEase(Ease.InQuad).SetLink(gameObject);
                while (reveal.IsActive() && !reveal.IsComplete())
                {
                    if (ClosePressed()) { reveal.Complete(); break; }
                    await UniTask.Yield(PlayerLoopTiming.Update, ct);
                }
                await UniTask.Yield(PlayerLoopTiming.Update, ct); // не засчитать то же нажатие как «закрыть»

                if (firstStory) FirstStoryRevealed?.Invoke();
                else if (sting)
                {
                    if (audioSource && stingClip) audioSource.PlayOneShot(stingClip);
                    Stung?.Invoke();
                    image.rectTransform.DOPunchScale(Vector3.one * 0.06f, 0.35f, 8, 0.6f).SetLink(gameObject);
                }

                // серая «E» внизу — как закрыть; и сама закроется, если игрок не понял
                ShowCloseHint(true);
                float until = autoCloseSeconds > 0f ? Time.unscaledTime + autoCloseSeconds : float.MaxValue;
                await UniTask.WaitUntil(() => ClosePressed() || Time.unscaledTime >= until, cancellationToken: ct);
                ShowCloseHint(false);
                await WaitTween(group.DOFade(0f, 0.2f).SetLink(gameObject), ct);
            }
            catch (OperationCanceledException)
            {
                // объект уничтожен или показ прерван — просто выходим
            }
            finally
            {
                IsOpen = false;
                ShowCloseHint(false);
                SetPlayerLocked(false);
            }
        }

        Text _closeHint;

        void ShowCloseHint(bool on)
        {
            if (!_closeHint && on && group)
            {
                var go = new GameObject("CloseHint", typeof(RectTransform), typeof(Text));
                go.transform.SetParent(group.transform, false);
                _closeHint = go.GetComponent<Text>();
                GameTextVisibility.Track(_closeHint, true);
                _closeHint.font = caption && caption.font ? caption.font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                _closeHint.fontSize = 30;
                _closeHint.alignment = TextAnchor.MiddleCenter;
                _closeHint.color = new Color(0.6f, 0.58f, 0.53f, 0.9f);
                _closeHint.raycastTarget = false;
                var rt = _closeHint.rectTransform;
                rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0f);
                rt.pivot = new Vector2(0.5f, 0f);
                rt.anchoredPosition = new Vector2(0f, 18f);
                rt.sizeDelta = new Vector2(200f, 40f);
            }
            if (_closeHint) { _closeHint.text = GameControls.Label(Command.Use); _closeHint.gameObject.SetActive(on); }
        }

        /// <summary>Прервать показ (смерть, катсцена).</summary>
        public void ForceClose()
        {
            _cts?.Cancel();
            if (group) group.alpha = 0f;
        }

        void SetPlayerLocked(bool locked)
        {
            if (player) player.InputLocked = locked;
            if (interactor) interactor.Locked = locked;
        }

        static async UniTask WaitTween(Tween tween, CancellationToken ct)
        {
            while (tween != null && tween.IsActive() && !tween.IsComplete())
                await UniTask.Yield(PlayerLoopTiming.Update, ct);
        }
    }
}
