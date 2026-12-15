using Jam.Gameplay;
using UnityEngine;
using UnityEngine.UI;

namespace Jam
{
    // Controls only the glyph mesh. Timers, audio, photos and interactions keep running.
    public class GameTextVisibility : BaseMeshEffect
    {
        bool hint;

        public static void Track(Text label, bool isHint = false)
        {
            if (!label) return;
            if (!label.TryGetComponent<GameTextVisibility>(out var effect))
                effect = label.gameObject.AddComponent<GameTextVisibility>();
            effect.hint = isHint;
            label.SetVerticesDirty();
        }

        protected override void OnEnable()
        {
            base.OnEnable();
            GameSettings.TextVisibilityChanged += Refresh;
        }

        protected override void OnDisable()
        {
            GameSettings.TextVisibilityChanged -= Refresh;
            base.OnDisable();
        }

        void Refresh() => graphic.SetVerticesDirty();

        public override void ModifyMesh(VertexHelper vertices)
        {
            if (IsActive() && (!GameSettings.ShowText || (hint && !GameSettings.ShowHints))) vertices.Clear();
        }
    }
}
