// Copyright (C) 2026 TsukimiYM | GPL-3.0-only with Host Application Linking Exception (see LICENSE and LICENSE-EXCEPTION.md)
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

namespace WotsTrainer109A
{
    internal static class AirFormationServo
    {
        private const float CaptureDistance = 12f;
        private const float MaxCorrectionSpeed = 1.5f;

        private static float rollCommand;
        private static int rollFrame = -1;
        private static bool firing, pendingDrop;
        private static int inputFrame = -1;

        internal static void BeginFlight(Unit leader)
        {
            rollCommand = leader.unitAir.rollRate;
        }

        internal static void Release(Unit u)
        {
            if (u != null && u.weaponParticle != null) u.weaponParticle.FireAll(false);
        }

        internal static void EndFlight(IList<Unit> squadron)
        {
            foreach (Unit u in squadron) Release(u);
            rollCommand = 0f;
            rollFrame = -1;
            firing = false;
            pendingDrop = false;
            inputFrame = -1;
        }

        private static bool PointerBlocked()
        {
            if (TrainerInput.SuppressKeys) return true;
            if (Cursor.lockState == CursorLockMode.Locked) return TrainerInput.Visible && TrainerInput.PickerOpen;
            if ((Map.instance != null && Map.instance.IsMouseOverMap()) ||
                (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())) return true;
            Vector3 mouse = Input.mousePosition;
            var point = new Vector2(mouse.x, Screen.height - mouse.y);
            return (TrainerInput.Visible && (TrainerInput.PickerOpen || TrainerInput.MainWindow.Contains(point))) ||
                ConsumableHud.Capture(point);
        }

        internal static void SquadronWeapons(InputManager input)
        {
            if (inputFrame == Time.frameCount) return;
            inputFrame = Time.frameCount;
            bool payload = input.GetButtonHeld("PayLoad");
            bool down = Input.GetMouseButtonDown(0);
            bool release = Input.GetMouseButtonUp(0) || (firing && (!Input.GetMouseButton(0) || payload));
            if (!payload && !down && !release && !pendingDrop) return;
            bool engage = down && !PointerBlocked();
            if (engage || release) firing = engage && !payload;
            if (engage && payload) pendingDrop = true;
            bool ready = true;
            var members = AirControlState.Squadron;
            for (int i = 0; i < members.Count; i++)
            {
                Unit u = members[i];
                if (!AirControlState.IsPlayerAir(u) || u.unitAI.autoGunnery) continue;
                if (release || (engage && payload)) Release(u);
                if (!payload && engage && u.weaponParticle != null) u.weaponParticle.FireAll(true);
                if (!payload && !pendingDrop) continue;
                UnitAir air = u.unitAir;
                if (air.hasDroppedPayload || air.bombDoors == null) continue;
                foreach (var door in air.bombDoors)
                {
                    if (door == null || door.isReady) continue;
                    ready = false;
                    if (door.state == 1 && !door.isResting) continue;
                    air.SetBombDoors(1);
                    break;
                }
            }
            // A click during opening must not split a volley into zero- and five-second coroutines.
            if (!pendingDrop || !ready) return;
            pendingDrop = false;
            for (int i = 0; i < members.Count; i++)
            {
                Unit u = members[i];
                if (AirControlState.IsPlayerAir(u) && !u.unitAI.autoGunnery && !u.unitAir.hasDroppedPayload &&
                    u.unitAir.bombDoors != null) u.unitAIAir.ForceBombDrop(u, true);
            }
        }

        // Run after both input and UI updates. A neutral stick leaves altitude hold in charge.
        internal static void FlyLeader(Unit leader, InputManager input, float dt)
        {
            if (!AirControlState.SquadronDirectActive || leader != AirControlState.SquadronLeader ||
                input == null || dt <= 0f || !AirControlState.IsPlayerAir(leader) || leader.unitAI.autoGunnery ||
                leader.unitAI.currentAIAction != AIAction.Nothing || leader.unitAI.currentManeuvre != Maneuvre.None) return;
            UnitAir air = leader.unitAir;
            if (air.isLanded || air.isTakeOff || air.hitWater) return;
            bool steering = input.GetButtonHeld("DragCamera");
            if (steering || input.GetButtonHeld("MoveUp") || input.GetButtonHeld("MoveDown"))
                AirAltitudeSlider.ClearHold(leader);
            if (steering || input.GetButtonHeld("LeftRudder") || input.GetButtonHeld("RightRudder"))
                rollCommand = air.rollRate;
            else if (rollFrame != Time.frameCount)
            {
                // Both Update hooks enforce limits, but neutral roll advances only once per frame.
                rollFrame = Time.frameCount;
                float level = -Mathf.Clamp(air.currentRoll * 3.5f, -65f, 65f);
                rollCommand = Mathf.Lerp(rollCommand, level, 1f - Mathf.Exp(-10f * dt));
                if (Mathf.Abs(air.currentRoll) < 0.25f && Mathf.Abs(rollCommand) < 1f) rollCommand = 0f;
            }
            air.rollRate = LimitRate(rollCommand, air.currentRoll, 65f);
            float sign = Mathf.Cos(air.pitching * Mathf.Deg2Rad) > 0f ? -1f : 1f;
            float pitch = LimitRate(air.pitchRate * sign, air.currentPitch, 45f);
            if (air.transform.position.y < air.waterLevel + 0.45f && air.currentPitch < 0f)
                pitch = Mathf.Max(pitch, Mathf.Clamp(-air.currentPitch * 4f, 8f, 65f));
            air.pitchRate = pitch * sign;
        }

        private static float LimitRate(float rate, float angle, float limit)
        {
            float margin = limit - Mathf.Abs(angle);
            if (margin < 0f)
            {
                float recover = Mathf.Min(65f, -margin * 4f);
                return angle > 0f ? Mathf.Min(rate, -recover) : Mathf.Max(rate, recover);
            }
            return rate * angle > 0f ? rate * Mathf.Clamp01(margin / 8f) : rate;
        }

        private static bool Manual(UnitAIAir ai)
        {
            return AirControlState.Enabled && ai != null && !ai.autoGunnery && AirControlState.IsPlayerAir(ai.parentUnit);
        }

        internal static bool SameFormation(UnitAIAir ai, Unit other)
        {
            if (!Manual(ai) || !AirControlState.IsPlayerAir(other)) return false;
            Unit leader = AirControlState.ResolveSquadronLeader(ai.parentUnit);
            return leader != null && leader == AirControlState.ResolveSquadronLeader(other);
        }

        private static Vector3 Flat(Vector3 forward)
        {
            var flat = new Vector3(forward.x, 0f, forward.z);
            return flat.sqrMagnitude > 0.000001f ? flat.normalized : Vector3.forward;
        }

        private struct Slot
        {
            internal Vector3 forward, right, position, error, offset;
            internal float distance, radius, floor;

            internal Slot(UnitAIAir ai, Unit leader, bool direct)
            {
                offset = direct ? AirControlState.SquadronOffset(ai.parentUnit) : ai.followOffset;
                Vector3 origin = leader.unitAI.lastPosition;
                forward = Flat(leader.unitAI.lastForward);
                right = Vector3.Cross(Vector3.up, forward);
                position = origin + right * offset.x + forward * offset.z;
                float water = ai.parentUnit.unitAir.waterLevel + 0.35f;
                position.y = Mathf.Max(origin.y + offset.y, water);
                floor = Mathf.Max(water, ai.minAltitudeTerrain + 2f);
                error = position - ai.lastPosition;
                distance = error.magnitude;
                radius = Mathf.Max(offset.magnitude * 4f, CaptureDistance);
            }
        }

        internal static bool Follow(UnitAIAir ai, Unit leader)
        {
            if (!Manual(ai) || ai.followingUnit != leader || !AirControlState.IsPlayerAir(leader) ||
                ai.currentManeuvre != Maneuvre.None || ai.parentUnit.unitData == null) return false;

            Unit wing = ai.parentUnit;
            UnitData data = wing.unitData;
            bool direct = AirControlState.InSquadron(wing) && wing != AirControlState.SquadronLeader &&
                AirControlState.IsPlayerAir(AirControlState.SquadronLeader);
            if (direct) leader = AirControlState.SquadronLeader;
            var slot = new Slot(ai, leader, direct);
            float along = Vector3.Dot(slot.error, slot.forward);
            float speed = leader.currentActualSpeed;
            float ceiling = Mathf.Max(data.stallSpeed, Mathf.Min(data.maxSpeed * 1.15f, speed * 1.2f));
            float turnLimit = data.maxTurnRate;
            float targetHeight = leader.wantedHeight + slot.offset.y;
            float lateral = Vector3.Dot(slot.error, slot.right);
            float correction = Mathf.Clamp(lateral * 1.5f, -turnLimit * 0.35f, turnLimit * 0.35f);
            float targetTurn = Mathf.Clamp(leader.currentTurnRate + correction, -turnLimit, turnLimit);
            float targetSpeed = leader.wantedSpeed + along * 0.2f;
            float blend = 1f - Mathf.Exp(-4f * Time.deltaTime);
            float capture = 1f;
            if (slot.distance > CaptureDistance)
            {
                Vector3 aim = slot.error;
                // When already ahead and parallel, intercept the advancing slot without a U-turn.
                Vector3 facing = Flat(ai.lastForward);
                if (along < 0f && Vector3.Dot(facing, slot.forward) > 0.5f)
                    aim += slot.forward * (Mathf.Max(CaptureDistance, speed) - along);
                float angle = Mathf.Atan2(Vector3.Cross(facing, aim).y, Vector3.Dot(facing, aim)) * Mathf.Rad2Deg;
                // Wide patterns overlap the pursuit and capture ranges. Keep full steering authority.
                capture = slot.distance >= slot.radius ? 0f :
                    Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(slot.radius, CaptureDistance, slot.distance));
                targetTurn = Mathf.Lerp(Mathf.Clamp(angle, -turnLimit, turnLimit), targetTurn, capture);
                targetSpeed = Mathf.Lerp(speed, leader.wantedSpeed, capture) + along * 0.25f;
                blend = Mathf.Lerp(1f, blend, capture);
                if (along < 0f) ceiling = Mathf.Max(data.stallSpeed, Mathf.Min(speed, ceiling));
            }
            else ceiling = Mathf.Max(ceiling, leader.wantedSpeed);

            wing.wantedTurnRate = Mathf.Clamp(Mathf.Lerp(wing.wantedTurnRate, targetTurn, blend), -turnLimit, turnLimit);
            wing.wantedSpeed = direct ? SquadronSpeed(wing, leader, slot) :
                Mathf.Clamp(Mathf.Lerp(wing.wantedSpeed, targetSpeed, blend), data.stallSpeed, ceiling);
            wing.wantedHeight = Mathf.Max(slot.floor,
                Mathf.Lerp(wing.wantedHeight, targetHeight + slot.error.y * 0.1f * capture, blend));
            return true;
        }

        internal static void Align(UnitAir wing, float dt)
        {
            UnitAIAir ai = wing.unitAIAir;
            if (dt <= 0f || !Manual(ai) || ai.currentAIAction != AIAction.Follow_Unit ||
                ai.currentManeuvre != Maneuvre.None || wing.hitWater || wing.isLanded || wing.isTakeOff) return;
            bool direct = AirControlState.InSquadron(wing) && wing != AirControlState.SquadronLeader;
            Unit leader = direct ? AirControlState.SquadronLeader : ai.followingUnit;
            if (!AirControlState.IsPlayerAir(leader)) return;
            var slot = new Slot(ai, leader, direct);
            if (direct && wing.unitData != null)
            {
                AlignSquadron(wing, leader, slot, dt);
                return;
            }
            if (slot.distance > slot.radius) return;

            // Large formations start damping before the final 12 units of turn/speed capture.
            float strength = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(slot.radius * 0.6f, slot.radius, slot.distance));
            float step = strength * dt;
            Transform body = wing.transform;
            Vector3 pos = body.position;
            Vector3 target = slot.position;
            target.y = Mathf.Max(slot.floor, target.y);
            bool terrainLimited = pos.y <= slot.floor || slot.position.y < slot.floor;
            if (terrainLimited) target.y = Mathf.Max(pos.y, target.y);
            float rate = Mathf.Min(MaxCorrectionSpeed, (target - pos).magnitude * 0.8f);
            body.position = Vector3.MoveTowards(pos, target, rate * step);

            UnitAir leadAir = leader.unitAir;
            wing.heading = AlignAngle(wing.heading, leadAir.heading, step, 18f);
            if (!terrainLimited) wing.pitching = AlignAngle(wing.pitching, leadAir.pitching, step, 12f);
            wing.rolling = AlignAngle(wing.rolling, leadAir.rolling, step, 30f);
            // The host rebuilds rotation from these three angles on every physics tick.
            body.rotation = Quaternion.Euler(wing.pitching, wing.heading, wing.rolling);
            ai.lastPosition = body.position;
            ai.lastForward = body.forward;
        }

        private static float SquadronSpeed(Unit wing, Unit leader, Slot slot)
        {
            // An outside wing must cover a longer arc than the leader.
            float along = Vector3.Dot(slot.error, slot.forward);
            float arc = -slot.offset.x * leader.currentTurnRate * Mathf.Deg2Rad;
            return Mathf.Clamp(leader.currentActualSpeed + arc + along * 0.55f,
                wing.unitData.stallSpeed, wing.unitData.maxSpeed * 1.18f);
        }

        private static void AlignSquadron(UnitAir wing, Unit leader, Slot slot, float dt)
        {
            wing.wantedSpeed = SquadronSpeed(wing, leader, slot);
            float radius = Mathf.Max(slot.offset.magnitude * 3.5f, 14f);
            Transform body = wing.transform;
            if (slot.distance < radius)
            {
                Vector3 target = slot.position;
                bool terrainLimited = body.position.y <= slot.floor || target.y < slot.floor;
                target.y = Mathf.Max(target.y, slot.floor);
                if (terrainLimited) target.y = Mathf.Max(body.position.y, target.y);
                float turn = Mathf.Abs(leader.currentTurnRate) * Mathf.Deg2Rad;
                float maxRate = Mathf.Clamp(2f + turn * slot.offset.magnitude, 2f, 12f);
                float step = (target - body.position).magnitude * (1f - Mathf.Exp(-4f * dt));
                body.position = Vector3.MoveTowards(body.position, target, Mathf.Min(step, maxRate * dt));

                float lateral = Vector3.Dot(slot.error, slot.right);
                float bank = Mathf.Clamp(lateral * 1.5f, -6f, 6f);
                float blend = 1f - Mathf.Exp(-dt / 0.30f);
                UnitAir lead = leader.unitAir;
                wing.heading = Mathf.LerpAngle(wing.heading, lead.heading, blend);
                if (!terrainLimited) wing.pitching = Mathf.LerpAngle(wing.pitching, lead.pitching, blend);
                wing.rolling = Mathf.LerpAngle(wing.rolling, lead.rolling - bank, blend);
                body.rotation = Quaternion.Euler(wing.pitching, wing.heading, wing.rolling);
            }
            wing.unitAI.lastPosition = body.position;
            wing.unitAI.lastForward = body.forward;
        }

        private static float AlignAngle(float angle, float target, float dt, float limit)
        {
            float delta = Mathf.DeltaAngle(angle, target) * (1f - Mathf.Exp(-3f * dt));
            return Mathf.Repeat(angle + Mathf.Clamp(delta, -limit * dt, limit * dt), 360f);
        }
    }
}
