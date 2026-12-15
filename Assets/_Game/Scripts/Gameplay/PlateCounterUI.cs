using DG.Tweening;
using UnityEngine;
using UnityEngine.UI;

namespace Jam.Gameplay
{
    /// <summary>
    /// Пластины в сумке, текущая задача и сообщения о съёмке.
    /// </summary>
    public class PlateCounterUI : MonoBehaviour
    {
        public PlateInventory inventory;
        public Text counter;
        public Text hint;
        public string counterFormat = "Пластины: {0}/{1}";
        public string firstPickupHint = "Пластина в сумке. Проявить её можно в проявочной — у верстака с кюветами.";
        public string fullHint = "Сумка полна — проявите пластины в проявочной.";
        public float hintSeconds = 6.5f;

        /// <summary>Строка подсказок вверху экрана — ей пользуются и другие системы.</summary>
        public static PlateCounterUI Instance { get; private set; }

        int _last;
        Text _objective;
        string _lastObjective;
        int _lastDeveloped, _lastTotal;

        void Awake()
        {
            Instance = this;
            GameTextVisibility.Track(counter);
            GameTextVisibility.Track(hint, true);
        }
        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (_objective) Destroy(_objective.gameObject);
        }

        void OnEnable()
        {
            if (inventory) inventory.Changed += OnChanged;
            if (hint) hint.canvasRenderer.SetAlpha(0f);
            Refresh();
        }

        void OnDisable()
        {
            if (inventory) inventory.Changed -= OnChanged;
            if (_objective) _objective.enabled = false;
        }

        void OnChanged(PlateInventory inv) => Refresh();

        public void ShowObjective(string objective, int developed, int total)
        {
            if (string.IsNullOrEmpty(objective))
            {
                if (_objective) _objective.enabled = false;
                return;
            }
            if (!counter || !isActiveAndEnabled) return;

            if (!_objective)
            {
                _objective = new GameObject("PhotoObjective", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
                var rt = _objective.rectTransform;
                var source = counter.rectTransform;
                rt.SetParent(source.parent, false);
                rt.SetSiblingIndex(source.GetSiblingIndex());
                rt.anchorMin = rt.anchorMax = source.anchorMin;
                rt.pivot = source.pivot;
                rt.anchoredPosition = source.anchoredPosition + Vector2.up * 54f;
                rt.sizeDelta = new Vector2(740f, 118f);
                _objective.font = counter.font;
                _objective.fontSize = counter.fontSize;
                GameTextVisibility.Track(_objective, true);
                _objective.alignment = TextAnchor.LowerLeft;
                _objective.color = counter.color;
                _objective.raycastTarget = false;
            }

            _objective.enabled = true;
            if (objective == _lastObjective && developed == _lastDeveloped && total == _lastTotal) return;
            _lastObjective = objective;
            _lastDeveloped = developed;
            _lastTotal = total;
            _objective.text = total > 0 ? string.Format(GameLanguage.Get("Сцены прошлого: {0} из {1}\n{2}"), developed, total, objective) : objective;
        }

        void Refresh()
        {
            if (!inventory || !counter) return;
            int n = inventory.Count;
            counter.text = string.Format(GameLanguage.Get(counterFormat), n, inventory.capacity);
            counter.enabled = n > 0;
            if (n != _last)
            {
                counter.rectTransform.DOKill();
                counter.rectTransform.localScale = Vector3.one;
                counter.rectTransform.DOPunchScale(Vector3.one * 0.2f, 0.3f).SetLink(gameObject);
            }
            _last = n;
        }

        public void ShowHint(string text)
        {
            if (!hint) return;
            hint.text = GameLanguage.Get(text);
            hint.canvasRenderer.SetAlpha(0f);
            hint.CrossFadeAlpha(1f, 0.4f, true);
            CancelInvoke(nameof(HideHint));
            Invoke(nameof(HideHint), hintSeconds);
        }

        void HideHint()
        {
            if (hint) hint.CrossFadeAlpha(0f, 1f, true);
        }
    }
}
