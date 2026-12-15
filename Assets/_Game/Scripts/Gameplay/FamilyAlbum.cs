using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using Jam.Exposure;
using Jam.Interaction;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Jam.Gameplay
{
    /// <summary>
    /// Шесть рамок семьи Эшдаун на стене. В каждой — выцветший снимок пустой комнаты ровно с точки обзора сцены:
    /// по нему игрок узнаёт, где и куда смотреть. Проявленная пластина встаёт в свою рамку.
    /// Снимки-подсказки рендерятся при старте камерой без слоёв Ghost/Past.
    /// </summary>
    public class FamilyAlbum : MonoBehaviour
    {
        public PlateViewer viewer;
        [Tooltip("Рамки по порядку сцен (1…6). Пусто — возьмёт дочерние AlbumFrame.")]
        public List<AlbumFrame> frames = new();
        public LayerMask hintMask = ~0;
        public Vector2Int hintResolution = new(256, 192);
        [Range(20f, 100f)] public float hintFov = 70f;
        public Material frameMaterial;
        [Tooltip("Подписи от руки под снимками, по порядку сцен 1…6: какая комната — точное место игрок ищет по снимку.")]
        public string[] captions =
        {
            "Столовая. Обед всей семьёй.",
            "Спальня. Мама причёсывает её перед сном.",
            "Гостиная. Сеанс.",
            "Кабинет. У камина.",
            "Коридор. Портрет у стойки.",
            "У дверей проявочной.",
        };

        readonly List<Texture> _ownedPhotos = new();
        /// <summary>Последняя проявленная пластина (копия) — запасная финальная пластина акта 2.</summary>
        public Texture LastDeveloped { get; private set; }
        internal PastScene ViewedReference { get; private set; }
        internal Texture TutorialPhoto { get; private set; }
        internal bool PocketAvailable { get; private set; }
        internal int DevelopedStoryShots => _story ? _story.DevelopedStoryShots : 0;
        internal PastScene Shot(int index) => _story ? _story.FindShot(index) : null;
        internal string UnlockHint(int index) => _story ? _story.ShotUnlockHint(index) : GameLanguage.Get("Снимок пока недоступен.");
        bool _shownPocketHint;
        StoryDirector _story;
        static readonly int Ps1UnlitId = Shader.PropertyToID("_PS1Unlit");

        System.Collections.IEnumerator Start()
        {
            if (frames.Count == 0) frames = GetComponentsInChildren<AlbumFrame>(true).OrderBy(f => f.sceneIndex).ToList();
            _story = StoryDirector.Instance;
            if (_story)
            {
                _story.SceneDeveloped += UnlockAfterTutorial;
                _story.PlateDeveloped += OnDeveloped;
            }
            // кадр подождать: двери открываются в своём Start — иначе на снимке с точки у двери будет закрытая створка
            yield return null;
            RenderHints();
            gameObject.AddComponent<PocketAlbum>().Initialize(this);
        }

        void OnDestroy()
        {
            if (_story)
            {
                _story.SceneDeveloped -= UnlockAfterTutorial;
                _story.PlateDeveloped -= OnDeveloped;
            }
            foreach (var photo in _ownedPhotos)
            {
                if (!photo) continue;
                if (photo is RenderTexture rt) rt.Release();
                Destroy(photo);
            }
        }

        void RenderHints()
        {
            var go = new GameObject("AlbumHintCamera");
            var cam = go.AddComponent<Camera>();
            cam.enabled = false;
            cam.fieldOfView = hintFov;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 25f;
            cam.cullingMask = hintMask;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;

            // снимки сделаны «днём»: ровный свет со стороны объектива + светлый рассеянный.
            // Точечная вспышка не годится — свет падает с расстоянием, дальняя стена чёрная.
            var flash = go.AddComponent<Light>();
            flash.type = LightType.Directional;
            flash.intensity = 1.1f;
            flash.color = new Color(1f, 0.95f, 0.85f);
            flash.shadows = LightShadows.None;
            var ambient = RenderSettings.ambientLight;
            var ambientMode = RenderSettings.ambientMode;
            var probe = RenderSettings.ambientProbe;
            bool fog = RenderSettings.fog;
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.55f, 0.52f, 0.47f);
            // шейдеры URP берут рассеянный свет из ambientProbe — сам ambientLight во время игры его не обновляет
            var sh = new UnityEngine.Rendering.SphericalHarmonicsL2();
            sh.AddAmbientLight(RenderSettings.ambientLight);
            RenderSettings.ambientProbe = sh;
            // главное: шейдер дома рисует «днём», без зависимости от света сцены (иначе тёмные полосы и чёрный пол)
            Shader.SetGlobalFloat(Ps1UnlitId, 1f);
            RenderSettings.fog = false;

            foreach (var f in frames)
            {
                var scene = PastScene.All.FirstOrDefault(s => s && s.index == f.sceneIndex);
                if (!scene || !scene.viewPoint) continue;
                var rt = new RenderTexture(hintResolution.x, hintResolution.y, 16, RenderTextureFormat.ARGB32)
                {
                    filterMode = FilterMode.Point,
                    name = $"AlbumHint_{f.sceneIndex}",
                };
                rt.Create();
                _ownedPhotos.Add(rt);
                go.transform.SetPositionAndRotation(scene.viewPoint.position, scene.viewPoint.rotation);
                var request = new UniversalRenderPipeline.SingleCameraRequest { destination = rt };
                if (UnityEngine.Rendering.RenderPipeline.SupportsRenderRequest(cam, request))
                    UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(cam, request);
                else
                {
                    cam.targetTexture = rt;
                    cam.Render();
                    cam.targetTexture = null;
                }
                f.Init(this, rt, frameMaterial);
            }
            RenderSettings.ambientMode = ambientMode;
            RenderSettings.ambientLight = ambient;
            RenderSettings.ambientProbe = probe;
            Shader.SetGlobalFloat(Ps1UnlitId, 0f);
            RenderSettings.fog = fog;
            Destroy(go);
        }

        void OnDeveloped(PastScene scene, Plate plate)
        {
            if (plate == null || !plate.Image) return;
            // своя копия: пластину на верёвке потом могут снять и освободить
            var rt = new RenderTexture(plate.Image.width, plate.Image.height, 0, RenderTextureFormat.ARGB32)
            {
                filterMode = FilterMode.Point,
                name = $"AlbumPlate_{scene.index}",
            };
            rt.Create();
            Graphics.Blit(plate.Image, rt);
            StorePhoto(scene.index, rt);
        }

        void UnlockAfterTutorial(PastScene scene)
        {
            if (scene && scene.index == 0) PocketAvailable = true;
        }

        public void RestoreDeveloped(int sceneIndex, Texture tex)
        {
            if (tex) StorePhoto(sceneIndex, tex);
        }

        internal void RestorePocketAccess() => PocketAvailable = true;

        void StorePhoto(int sceneIndex, Texture tex)
        {
            _ownedPhotos.Add(tex);
            if (sceneIndex == 0)
            {
                TutorialPhoto = tex;
                return;
            }

            var frame = frames.Find(f => f && f.sceneIndex == sceneIndex);
            if (!frame) return;
            frame.SetDeveloped(tex);
            LastDeveloped = tex;
        }

        internal void ViewReference(int sceneIndex)
        {
            var scene = PastScene.All.Find(s => s && s.index == sceneIndex && s.Current == PastScene.State.Visible);
            if (scene) ViewedReference = scene;
        }

        internal string Caption(int sceneIndex) =>
            sceneIndex >= 1 && sceneIndex <= captions.Length ? GameLanguage.Get(captions[sceneIndex - 1]) : null;

        internal async void ShowFrame(AlbumFrame frame)
        {
            if (!frame.IsAvailable)
            {
                string message = UnlockHint(frame.sceneIndex);
                if (TakePocketHint()) message += GameLanguage.Get("\nJ — открыть альбом");
                CenterHint.Show(message);
                return;
            }
            bool developed = frame.DevelopedPhoto;
            Texture tex = developed ? frame.DevelopedPhoto : frame.ReferencePhoto;
            if (!viewer || !tex || viewer.IsOpen) return;
            if (!developed) ViewReference(frame.sceneIndex);
            await viewer.ShowTextureAsync(tex, false, false, developed ? -1f : 1.15f,
                clean: !developed, caption: Caption(frame.sceneIndex));
            if (this && isActiveAndEnabled && TakePocketHint()) CenterHint.Show(GameLanguage.Get("J — открыть альбом"));
        }

        bool TakePocketHint()
        {
            if (!PocketAvailable || _shownPocketHint) return false;
            _shownPocketHint = true;
            return true;
        }
    }
}
