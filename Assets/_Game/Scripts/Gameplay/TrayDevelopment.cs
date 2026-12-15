using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Jam.Gameplay
{
    // Only animates the existing tray and a temporary display of the player's photograph.
    // Scoring, auto-levels, saves and ownership of the actual plate remain in Darkroom.
    internal static class TrayDevelopment
    {
        internal static async UniTask Play(Darkroom room, Renderer tray, RenderTexture photo,
            bool canSkip, CancellationToken ct)
        {
            var player = room.player;
            var interactor = room.interactor;
            var camera = room.hand.eyes.transform;
            var cameraPosition = camera.localPosition;
            var cameraRotation = camera.localRotation;
            var trayRotation = tray.transform.rotation;
            var bounds = tray.bounds;
            var center = bounds.center;
            var forward = room.standPoint ? room.standPoint.forward : Vector3.back;
            var target = center + Vector3.up * 0.37f - forward * 0.14f;
            var look = Quaternion.LookRotation(center - target, forward);
            var flat = Quaternion.LookRotation(Vector3.down, forward);
            var wasLocked = player.InputLocked;
            var wasBusy = interactor.Locked;
            var prop = room.hand.handModel;
            bool propVisible = prop && prop.gameObject.activeSelf;
            GameObject print = null;
            Material paper = null;
            try
            {
                player.InputLocked = interactor.Locked = true;
                if (propVisible) prop.gameObject.SetActive(false);
                print = GameObject.CreatePrimitive(PrimitiveType.Quad);
                print.name = "DevelopingPrint";
                print.GetComponent<Collider>().enabled = false;
                print.transform.localScale = new Vector3(bounds.size.x * 0.82f, bounds.size.z * 0.82f, 1f);
                var surface = print.GetComponent<Renderer>();
                surface.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                paper = new Material(room.hungPlateMaterial);
                paper.SetTexture("_BaseMap", photo);
                surface.sharedMaterial = paper;
                if (!canSkip && PlateCounterUI.Instance && GameSettings.ShowText && GameSettings.ShowHints)
                    PlateCounterUI.Instance.ShowHint(GameLanguage.English
                        ? "Move the mouse gently from side to side."
                        : "Плавно двигайте мышью влево и вправо");

                float progress = 0f, elapsed = 0f, tilt = 0f, drive = 0f, finish = 0f;
                while (finish < 0.55f)
                {
                    ct.ThrowIfCancellationRequested();
                    if (!tray || !camera || !photo || !room.inventory || room.inventory.Count == 0) break;
                    float dt = Mathf.Min(Time.deltaTime, 0.08f);
                    elapsed += dt;
                    var mouse = Mouse.current;
                    float dx = mouse != null ? mouse.delta.ReadValue().x : 0f;
                    if (dt > 0f && elapsed > 0.75f && progress < 1f)
                    {
                        drive = Mathf.Clamp(drive + Mathf.Clamp(dx * 0.016f, -0.45f, 0.45f), -1f, 1f);
                        float motion = Mathf.Clamp01(Mathf.Abs(dx) / (dt * 110f));
                        progress = Mathf.Min(1f, progress + dt * Mathf.Lerp(1f / 13f, 1f / 7.5f, motion));
                        if (canSkip && GameControls.Pressed(Command.Use)) progress = 1f;
                    }
                    if (progress >= 1f) finish += dt;
                    drive = Mathf.MoveTowards(drive, 0f, dt * 1.6f);
                    float demo = !canSkip && elapsed < 2.6f ? Mathf.Sin(elapsed * 4f) * 0.48f : 0f;
                    tilt = Mathf.Lerp(tilt, Mathf.Clamp(drive + demo, -1f, 1f), 1f - Mathf.Exp(-dt * 9f));
                    float blend = Mathf.SmoothStep(0f, 1f, elapsed / 0.75f) * (1f - Mathf.SmoothStep(0f, 1f, finish / 0.55f));
                    var origin = camera.parent.TransformPoint(cameraPosition);
                    camera.SetPositionAndRotation(Vector3.Lerp(origin, target, blend),
                        Quaternion.Slerp(camera.parent.rotation * cameraRotation, look, blend));
                    var rock = Quaternion.AngleAxis(tilt * 3.5f * blend, forward);
                    tray.transform.rotation = rock * trayRotation;
                    float drop = Mathf.SmoothStep(0.09f, 0f, elapsed / 0.9f);
                    print.transform.SetPositionAndRotation(tray.transform.position + rock *
                        (center - tray.transform.position + Vector3.up * (bounds.extents.y + 0.002f + drop)), rock * flat);
                    float light = Mathf.SmoothStep(0.015f, 1f, progress);
                    paper.SetColor("_BaseColor", new Color(1.3f, 0.95f, 0.78f) * light);
                    await UniTask.NextFrame(ct);
                }
            }
            finally
            {
                if (tray) tray.transform.rotation = trayRotation;
                if (camera) camera.SetLocalPositionAndRotation(cameraPosition, cameraRotation);
                if (player) player.InputLocked = wasLocked;
                if (interactor) interactor.Locked = wasBusy;
                if (prop && propVisible) prop.gameObject.SetActive(true);
                if (print) Object.Destroy(print);
                if (paper) Object.Destroy(paper);
            }
        }
    }
}
