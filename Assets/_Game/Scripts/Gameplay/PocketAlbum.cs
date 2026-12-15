using Jam.UI;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Jam.Gameplay
{
    /// <summary>Карманный просмотр тех же снимков, что висят в прихожей.</summary>
    internal sealed class PocketAlbum : MonoBehaviour
    {
        FamilyAlbum _album;
        Darkroom _darkroom;
        CameraStation _station;
        GameObject _panel;
        Text _title, _location, _status, _referenceLabel, _caption;
        RawImage _reference, _photograph;
        int _page = 1;
        float _previousTimeScale;
        bool _previousAudioPause;
        bool _open;
        static readonly string[] Reactions =
        {
            "Один стул повёрнут к двери.",
            "На снимке они ещё спокойны.",
            "Все смотрят на пустой стул.",
            "Он бросает письма в огонь.",
            "Она замерла, как на посмертном портрете.",
            "Это мой штатив. На снимке — я."
        };

        internal void Initialize(FamilyAlbum album)
        {
            _album = album;
            _darkroom = FindAnyObjectByType<Darkroom>();
            _station = FindAnyObjectByType<CameraStation>();
        }

        void LateUpdate()
        {
            if (!_album || !_album.viewer) return;
            if (!_open)
            {
                if (GameControls.Pressed(Command.Album)) Open();
                return;
            }

            if (GameControls.Pressed(Command.Album) || GameControls.Pressed(Command.Back))
            {
                Close();
                return;
            }

            int previous = _page;
            if (GameControls.Pressed(Command.Previous)) _page--;
            if (GameControls.Pressed(Command.Next)) _page++;
            _page = Mathf.Clamp(_page, 0, _album.frames.Count);
            if (previous != _page) DrawPage();
        }

        void Open()
        {
            var viewer = _album.viewer;
            if (!_album.PocketAvailable || Door.GhostMode || Time.timeScale <= 0f || viewer.IsOpen ||
                !viewer.player || viewer.player.InputLocked || (viewer.interactor && viewer.interactor.Locked) ||
                (_darkroom && _darkroom.Busy) || (_station && _station.Current == CameraStation.State.Exposing))
                return;

            if (!_panel) Build();
            _page = Mathf.Clamp(_page, 0, _album.frames.Count);
            DrawPage();

            _previousTimeScale = Time.timeScale;
            _previousAudioPause = AudioListener.pause;
            viewer.player.InputLocked = true;
            if (viewer.interactor) viewer.interactor.Locked = true;
            Time.timeScale = 0f;
            AudioListener.pause = true;
            _open = true;
            _panel.SetActive(true);
        }

        void Close()
        {
            if (!_open) return;
            _open = false;
            if (_panel) _panel.SetActive(false);
            Time.timeScale = _previousTimeScale;
            AudioListener.pause = _previousAudioPause;
            if (!_album || !_album.viewer) return;
            if (_album.viewer.player) _album.viewer.player.InputLocked = false;
            if (_album.viewer.interactor) _album.viewer.interactor.Locked = false;
        }

        void OnDisable() => Close();

        void DrawPage()
        {
            bool tutorial = _page == 0;
            var frame = tutorial ? null : _album.frames[_page - 1];
            var photograph = tutorial ? _album.TutorialPhoto : frame ? frame.DevelopedPhoto : null;
            bool locked = frame && !frame.IsAvailable;
            var reference = frame && !locked ? frame.ReferencePhoto : null;
            _title.text = string.Format(GameLanguage.Get("Альбом  ·  Проявлено {0} из {1}"), _album.DevelopedStoryShots, _album.frames.Count);
            _location.text = tutorial ? GameLanguage.Get("Учебный снимок") : string.Format(GameLanguage.Get("Снимок {0}"), _page);
            _referenceLabel.enabled = reference;
            _status.text = photograph ? GameLanguage.Get("Ваш снимок") : locked ? GameLanguage.Get("Снимок закрыт") :
                tutorial || (frame && frame.IsDeveloped) ? GameLanguage.Get("Отпечаток недоступен") : GameLanguage.Get("Снимок ещё не проявлен");
            _caption.text = !frame ? "" : locked ? _album.UnlockHint(frame.sceneIndex) :
                photograph && frame.sceneIndex >= 1 && frame.sceneIndex <= Reactions.Length
                    ? GameLanguage.Get(Reactions[frame.sceneIndex - 1])
                    : _album.Caption(frame.sceneIndex);
            ShowPhoto(_reference, reference);
            ShowPhoto(_photograph, photograph);
            if (reference && !photograph) _album.ViewReference(frame.sceneIndex);
        }

        static void ShowPhoto(RawImage image, Texture photo)
        {
            image.texture = photo;
            image.enabled = photo;
            if (photo) image.GetComponent<AspectRatioFitter>().aspectRatio = (float)photo.width / photo.height;
        }

        void Build()
        {
            var canvas = MenuUI.CreateCanvas("PocketAlbum", 350, transform);
            _panel = canvas.gameObject;
            _panel.SetActive(false);
            MenuUI.Fill("Dim", canvas.transform, new Color(0.035f, 0.027f, 0.023f, 0.96f));
            var book = Area("Book", canvas.transform, 0.10f, 0.13f, 0.90f, 0.87f);
            MenuUI.Fill("Binding", book, new Color(0.14f, 0.09f, 0.065f, 1f));
            MenuUI.Fill("LeftPaper", Area("LeftPage", book, 0.012f, 0.025f, 0.496f, 0.975f), new Color(0.25f, 0.20f, 0.15f));
            MenuUI.Fill("RightPaper", Area("RightPage", book, 0.504f, 0.025f, 0.988f, 0.975f), new Color(0.27f, 0.22f, 0.165f));

            _title = Label("Title", canvas.transform, 0.12f, 0.87f, 0.88f, 0.96f, 49, MenuUI.Bold);
            _location = Label("Room", book, 0.06f, 0.86f, 0.47f, 0.95f, 35, MenuUI.Bold);
            _referenceLabel = Label("ReferenceLabel", book, 0.06f, 0.12f, 0.47f, 0.22f, 32, MenuUI.Font);
            _referenceLabel.text = GameLanguage.Get("Снимок для поиска ракурса");
            _status = Label("Status", book, 0.53f, 0.12f, 0.94f, 0.22f, 32, MenuUI.Font);
            _caption = Label("Caption", book, 0.05f, 0.035f, 0.95f, 0.12f, 30, MenuUI.Font);
            _reference = Photo("Reference", book, 0.05f, 0.22f, 0.46f, 0.84f);
            _reference.color = new Color(1f, 0.94f, 0.82f);
            _photograph = Photo("Developed", book, 0.54f, 0.22f, 0.95f, 0.84f);
            Label("Controls", canvas.transform, 0.10f, 0.035f, 0.90f, 0.115f, 30, MenuUI.Font).text =
                GameLanguage.Get("←  →   Листать                 J / Esc   Закрыть");
        }

        static RectTransform Area(string name, Transform parent, float left, float bottom, float right, float top)
        {
            var rect = MenuUI.Rect(name, parent);
            rect.anchorMin = new Vector2(left, bottom);
            rect.anchorMax = new Vector2(right, top);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            return rect;
        }

        static Text Label(string name, Transform parent, float left, float bottom, float right, float top, int size, Font font)
        {
            var text = Area(name, parent, left, bottom, right, top).gameObject.AddComponent<Text>();
            text.font = font;
            text.fontSize = size;
            text.resizeTextForBestFit = true;
            text.resizeTextMinSize = 14;
            text.resizeTextMaxSize = size;
            text.alignment = TextAnchor.MiddleCenter;
            text.color = MenuUI.Paper;
            GameTextVisibility.Track(text, name == "Controls");
            text.raycastTarget = false;
            return text;
        }

        static RawImage Photo(string name, Transform parent, float left, float bottom, float right, float top)
        {
            var frame = Area(name + "Frame", parent, left, bottom, right, top);
            var image = MenuUI.Stretch(MenuUI.Rect(name, frame)).gameObject.AddComponent<RawImage>();
            image.raycastTarget = false;
            image.gameObject.AddComponent<AspectRatioFitter>().aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            return image;
        }
    }
}
