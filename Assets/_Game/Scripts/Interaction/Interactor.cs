using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Jam.Interaction
{
    /// <summary>Всё, с чем можно взаимодействовать на E.</summary>
    public interface IInteractable
    {
        /// <summary>Текст подсказки. Может меняться каждый кадр ("Выдержка… 40%").</summary>
        string Prompt { get; }
        /// <summary>Можно ли нажать прямо сейчас. Если нет — подсказка показывается серой.</summary>
        bool CanInteract(Interactor who);
        void Interact(Interactor who);
    }

    /// <summary>
    /// Луч из центра камеры игрока. Находит IInteractable на объекте или его родителях, жмёт по E.
    /// </summary>
    public class Interactor : MonoBehaviour
    {
        public Camera viewCamera;
        [Min(0.5f)] public float range = 3f;
        [Tooltip("Если точный луч ничего не задел — пробуем «толстым» лучом этого радиуса, чтобы не целиться в пиксель.")]
        [Min(0f)] public float assistRadius = 0.15f;
        public LayerMask mask = ~0;

        public IInteractable Current { get; private set; }
        public bool Locked { get; set; }
        /// <summary>E зажата прямо сейчас (для действий «держать E»).</summary>
        public bool UseHeld => GameControls.Held(Command.Use);
        float _stopHintUntil;
        internal bool ShowStopHint => Time.time < _stopHintUntil;

        internal void ReportMovement(IInteractable target)
        {
            if (ReferenceEquals(Current, target) && UseHeld) _stopHintUntil = Time.time + 1.8f;
        }

        public event Action<IInteractable> FocusChanged;
        public event Action<IInteractable> Interacted;


        void Awake()
        {
            if (!viewCamera) viewCamera = GetComponentInChildren<Camera>();
        }


        void Update()
        {
            IInteractable found = null;
            if (!Locked && viewCamera)
            {
                var ray = viewCamera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
                if (Physics.Raycast(ray, out var hit, range, mask, QueryTriggerInteraction.Collide))
                    found = hit.collider.GetComponentInParent<IInteractable>();
                // тонкие предметы (подставка канделябра, ящик камеры) — прощаем промах на пару сантиметров
                if (found == null && assistRadius > 0f &&
                    Physics.SphereCast(ray, assistRadius, out var sh, range, mask, QueryTriggerInteraction.Collide))
                    found = sh.collider.GetComponentInParent<IInteractable>();
            }

            if (!ReferenceEquals(found, Current))
            {
                Current = found;
                _stopHintUntil = 0f;
                FocusChanged?.Invoke(Current);
            }

            if (Current != null && GameControls.Pressed(Command.Use) && Current.CanInteract(this))
            {
                _stopHintUntil = 0f;
                Current.Interact(this);
                Interacted?.Invoke(Current);
            }
        }
    }
}
