// Copyright (C) 2026 TsukimiYM | GPL-3.0-only with Host Application Linking Exception (see LICENSE and LICENSE-EXCEPTION.md)
using UnityEngine;

namespace WotsTrainer109A
{
    internal static class AirSquadronCamera
    {
        private static Vector3 smoothedOffset, lastFocus;
        private static float span;
        private static float camYaw, camPitch, lastLeaderHeading, lastMouseTime;
        private static bool initialized;
        private static int controlFrame = -1;

        private static float LeaderHeading(Unit leader)
        {
            // Match the aircraft mesh's FixedUpdate orientation instead of Update-rate unitAir.heading.
            Vector3 forward = leader.transform.forward;
            if (forward.x * forward.x + forward.z * forward.z > 0.0004f)
                return Mathf.Repeat(Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg, 360f);
            return Mathf.Repeat(leader.unitAir.heading, 360f);
        }

        internal static void Begin(Unit leader)
        {
            lastLeaderHeading = LeaderHeading(leader);
            if (initialized)
            {
                // Keep camera focus continuous across leader promotion, then blend to the new slot.
                smoothedOffset = lastFocus - leader.transform.position;
                return;
            }
            camYaw = lastLeaderHeading;
            camPitch = 10f;
            lastMouseTime = Time.unscaledTime;
            smoothedOffset = Vector3.zero;
            lastFocus = leader.transform.position;
            span = 0f;
            initialized = true;
        }

        internal static void Reset()
        {
            initialized = false;
            controlFrame = -1;
            camYaw = camPitch = lastLeaderHeading = lastMouseTime = 0f;
            span = 0f;
            smoothedOffset = Vector3.zero;
            lastFocus = Vector3.zero;
        }

        internal static void LateUpdate(ThirdPersonCamera __instance, Vector3 ___fpOffset,
            float ___fpYaw, float ___fpPitch,
            GameObject ___crosshair, RectTransform ___crosshairRect, RectTransform ___crosshairCanvasRect,
            GameObject ___aimingPoint, RectTransform ___aimingPointRect, RectTransform ___aimingPointCanvasRect,
            GameObject ___targetPoint, RectTransform ___targetPointRect, RectTransform ___targetPointCanvasRect,
            Vector3 ___targetPointPosition)
        {
            AirDropOverlay.UpdateOverlay();
            if (!initialized || !AirControlState.SquadronDirectActive || !LoadScreen.loadComplete) return;
            var ui = CombatInterface.instance;
            var camera = __instance;
            Unit leader = AirControlState.SquadronLeader;
            if (!AirControlState.ChaseOn(ui) || !AirControlState.IsPlayerAir(leader) || ui.currentUnit != leader ||
                leader.unitAI.autoGunnery || camera.lookAt != leader.transform || camera.thisCamera == null) return;

            bool mouseSteer = InputManager.instance != null && InputManager.instance.GetButtonHeld("DragCamera");
            // SwitchCameraToUnit can invoke LateUpdate synchronously as well as once per frame.
            if (controlFrame != Time.frameCount)
            {
                controlFrame = Time.frameCount;
                float dt = Time.deltaTime;
                bool movedMouse = Mathf.Abs(___fpYaw) > 0.001f || Mathf.Abs(___fpPitch) > 0.001f;
                if (movedMouse) lastMouseTime = Time.unscaledTime;
                camYaw = Mathf.Repeat(camYaw + ___fpYaw, 360f);
                camPitch = Mathf.Clamp(camPitch + ___fpPitch, -45f, 75f);

                float leaderHeading = LeaderHeading(leader);
                float headingDelta = Mathf.DeltaAngle(lastLeaderHeading, leaderHeading);
                lastLeaderHeading = leaderHeading;
                if (!mouseSteer)
                {
                    camYaw = Mathf.Repeat(camYaw + headingDelta, 360f);
                    if (Time.unscaledTime - lastMouseTime > 0.6f)
                        camYaw = Mathf.Repeat(Mathf.LerpAngle(camYaw, leaderHeading, 1f - Mathf.Exp(-3f * dt)), 360f);
                }
                SmoothFormation(leader, dt);
            }
            // Replace the host's incremental rotation on every invocation, even within the same frame.
            Transform view = camera.transform;
            view.rotation = Quaternion.Euler(camPitch, camYaw, 0f);
            float back = 3f + Mathf.Min(45f, span * 0.85f);
            float totalDist = Mathf.Max(4f, camera.distance + back);
            float halfTan = Mathf.Tan(camera.thisCamera.fieldOfView * 0.5f * Mathf.Deg2Rad);
            float upShift = totalDist * halfTan * 0.16f;
            lastFocus = leader.transform.position + smoothedOffset;
            Vector3 pos = lastFocus - view.forward * totalDist + view.up * upShift;
            pos.y = Mathf.Max(pos.y, leader.unitAir.waterLevel + 0.5f);
            view.position = pos;
            if (camera.skyDomeTransform != null)
                camera.skyDomeTransform.position = new Vector3(pos.x, -0.3f * pos.y, pos.z);

            camera.thisCameraForward = view.forward;
            if (mouseSteer) camera.aimingPointPosition = camera.lookAt.position + view.forward * 60f;
            Project(camera.thisCamera, ___crosshair, ___crosshairRect, ___crosshairCanvasRect,
                camera.lookAt.position + camera.lookAt.forward * 60f);
            if (___aimingPoint != null && ___aimingPoint.activeSelf)
                Project(camera.thisCamera, ___aimingPoint, ___aimingPointRect, ___aimingPointCanvasRect, camera.aimingPointPosition);
            if (___targetPoint != null && ___targetPoint.activeSelf)
                Project(camera.thisCamera, ___targetPoint, ___targetPointRect, ___targetPointCanvasRect, ___targetPointPosition);
        }

        private static void SmoothFormation(Unit leader, float dt)
        {
            Vector3 origin = leader.transform.position;
            Vector3 right = Vector3.Cross(Vector3.up, leader.transform.forward).normalized;
            if (right.sqrMagnitude < 0.0001f) right = Vector3.right;
            Vector3 sum = Vector3.zero;
            int count = 0;
            float left = 0f, farRight = 0f;
            var members = AirControlState.Squadron;
            for (int i = 0; i < members.Count; i++)
            {
                Unit u = members[i];
                if (u == leader || !AirControlState.IsPlayerAir(u)) continue;
                Vector3 delta = u.transform.position - origin;
                float x = Vector3.Dot(delta, right);
                left = Mathf.Min(left, x);
                farRight = Mathf.Max(farRight, x);
                sum += delta;
                count++;
            }
            // Anchor to the leader's FixedUpdate position and smooth only the relative formation offset.
            Vector3 targetOffset = count == 0 ? Vector3.zero : sum * (0.45f / count);
            smoothedOffset = Vector3.Lerp(smoothedOffset, targetOffset, 1f - Mathf.Exp(-7f * dt));
            span = Mathf.Lerp(span, farRight - left, 1f - Mathf.Exp(-3f * dt));
        }

        private static void Project(Camera camera, GameObject marker, RectTransform rect, RectTransform canvas, Vector3 world)
        {
            if (marker == null || rect == null || canvas == null) return;
            Vector3 p = camera.WorldToScreenPoint(world);
            bool visible = p.z > 0f && p.x >= 0f && p.x <= Screen.width && p.y >= 0f && p.y <= Screen.height;
            if (marker.activeSelf != visible) marker.SetActive(visible);
            Vector2 local;
            if (visible && RectTransformUtility.ScreenPointToLocalPointInRectangle(canvas, p, null, out local))
                rect.anchoredPosition = local;
        }
    }
}
