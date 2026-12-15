using UnityEngine;

namespace SkaterMod
{
    [RequireComponent(typeof(Animator))]
    public class SkaterIKBridge : MonoBehaviour
    {
        private Animator animator;
        private Player player;
        private PlayerBody playerBody;
        private Transform bodyRoot;
        private Stick stickComponent;

        private Transform headBone;
        private Transform spineBone;
        private Transform leftShoulder, rightShoulder;
        private float leftArmLength = 0.56f;
        private float rightArmLength = 0.56f;

        // Parent-local smoothed IK state (zero velocity lag at high skating speeds)
        private Vector3 smoothLocalTopPos;
        private Vector3 smoothLocalBottomPos;
        private Quaternion smoothLocalTopRot = Quaternion.identity;
        private Quaternion smoothLocalBottomRot = Quaternion.identity;
        private bool ikInitialized = false;

        // Stick swing tracking for shot/pass follow-through hold
        private Vector3 prevLocalBladePos;
        private bool bladePosInitialized = false;
        private float smoothedSwingSpeed = 0f;
        private float followThroughHoldTimer = 0f;

        // Smooth blend weights
        private float masterIKWeight = 0f;
        private float bottomHandBlend = 0f;
        private bool bottomHandEngaged = false;

        // Body anchor & athletic reach lean state
        private Vector3 currentBodyAnchorOffset = Vector3.zero;
        private Vector3 targetBodyAnchorOffset = Vector3.zero;
        private float currentReachPitch = 0f;
        private float currentReachRoll = 0f;
        private float targetReachPitch = 0f;
        private float targetReachRoll = 0f;

        // Smoothed additive look tracking
        private float currentSpineYaw = 0f;
        private float currentHeadYaw = 0f;

        // --- Grip & Reach Tuning (Tighter real-hockey hand spacing) ---
        private const float TopHandShaftOffset = -0.095f;     // Flush on purple butt knob
        private const float BottomTightFraction = 0.22f;      // Hands close together in tight / forward skating
        private const float BottomShotFraction = 0.38f;       // Slides wider when loaded across body for shots
        private const float MinHandSpacing = 0.15f;           // ~15cm min so gloves sit close without clipping
        private const float MaxHandSpacing = 0.38f;
        private const float TopPalmBackOffset = 0.042f;
        private const float TopPalmSurfaceOffset = 0.014f;
        private const float BottomPalmBackOffset = 0.056f;
        private const float BottomPalmSurfaceOffset = 0.022f;

        // --- One-Hand <-> Two-Hand & Follow-Through Tuning (Two-Handed Default) ---
        // RAISE values = stay two-handed longer | LOWER values = go one-handed sooner
        private const float TwoHandEngageHorizMult = 1.75f;   // ~0.88m horiz reach: covers center, backhand & tight dekes
        private const float TwoHandReleaseHorizMult = 1.95f;  // ~0.98m: only releases on wide side stride / poke check
        private const float TwoHandEngageForwardZ = -0.18f;   // Covers tight chest dekes
        private const float TwoHandReleaseForwardZ = -0.32f;  // Only releases when trailing far behind hips
        private const float OffSideEngageLateral = 0.42f;     // Re-engages quickly as stick comes off the far side
        private const float OffSideReleaseLateral = 0.54f;    // Only drops to 1-hand when carried far out to the off-side
        private const float BottomGrabSpeed = 14f;
        private const float BottomReleaseSpeed = 5.5f;

        // Shot / Pass follow-through hold
        private const float ShotSwingSpeedThreshold = 2.0f;
        private const float QuickShotGrabSpeed = 3.0f;
        private const float FollowThroughHoldDuration = 0.45f;
        private const float FollowThroughMaxHorizMult = 2.35f;

        // --- Body-to-Stick Anchor & Reach Lean ---
        private const float MaxBodyAnchorShift = 0.22f;       // Max XZ micro-shift (keeps hitbox aligned, Y always 0)
        private const float BodyAnchorSmooth = 18f;
        private const float MaxReachLeanPitch = 18f;
        private const float MaxReachLeanRoll = 12f;
        private const float ReachLeanSmooth = 10f;

        // --- Elbow & Smoothing ---
        private const float TopElbowHintWeight = 0.65f;
        private const float BottomElbowHintWeight = 0.70f;
        private const float LocalPlayerSmooth = 40f;
        private const float RemotePlayerSmooth = 22f;
        private const float MasterWeightBlendSpeed = 10f;

        // --- Look Tracking ---
        private const float HeadTrackingSmoothing = 12f;
        private const float MaxYaw = 80f;
        private const float SpineYawRatio = 0.55f;

        public void Initialize(Player player, PlayerBody body = null)
        {
            this.animator = GetComponent<Animator>();
            this.player = player;
            this.playerBody = body;
            this.bodyRoot = body != null ? body.transform : transform.parent;

            if (animator != null)
            {
                animator.applyRootMotion = false;

                headBone = animator.GetBoneTransform(HumanBodyBones.Head);
                spineBone = animator.GetBoneTransform(HumanBodyBones.Spine);

                leftShoulder = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                rightShoulder = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);

                leftArmLength = MeasureArmLength(
                    HumanBodyBones.LeftUpperArm,
                    HumanBodyBones.LeftLowerArm,
                    HumanBodyBones.LeftHand);

                rightArmLength = MeasureArmLength(
                    HumanBodyBones.RightUpperArm,
                    HumanBodyBones.RightLowerArm,
                    HumanBodyBones.RightHand);
            }

            ModLogger.Log($"SkaterIKBridge Initialized for {player?.Username} (L:{leftArmLength:F2}m R:{rightArmLength:F2}m).");
        }

        private float MeasureArmLength(HumanBodyBones upper, HumanBodyBones lower, HumanBodyBones hand)
        {
            Transform u = animator.GetBoneTransform(upper);
            Transform l = animator.GetBoneTransform(lower);
            Transform h = animator.GetBoneTransform(hand);
            if (u != null && l != null && h != null)
            {
                float len = Vector3.Distance(u.position, l.position) + Vector3.Distance(l.position, h.position);
                if (len > 0.2f && len < 1.2f) return len;
            }
            return 0.56f;
        }

        void OnAnimatorIK(int layerIndex)
        {
            if (animator == null || player == null)
            {
                if (animator != null) SetHandIKWeights(0f, 0f);
                return;
            }

            try
            {
                bool shouldUseIK = player.Stick != null
                    && (playerBody == null || !playerBody.HasFallen);

                float targetMaster = shouldUseIK ? 1f : 0f;
                masterIKWeight = Mathf.MoveTowards(masterIKWeight, targetMaster, Time.deltaTime * MasterWeightBlendSpeed);

                if (masterIKWeight <= 0.001f || player.Stick == null)
                {
                    targetBodyAnchorOffset = Vector3.zero;
                    targetReachPitch = 0f;
                    targetReachRoll = 0f;
                    bottomHandEngaged = false;
                    followThroughHoldTimer = 0f;
                    bladePosInitialized = false;
                    bottomHandBlend = Mathf.MoveTowards(bottomHandBlend, 0f, Time.deltaTime * BottomReleaseSpeed);
                    SetHandIKWeights(0f, 0f);
                    return;
                }

                ApplyHandIK();
            }
            catch (System.Exception e)
            {
                ModLogger.Log($"CRITICAL ERROR in OnAnimatorIK, disabling IK. Error: {e.Message}");
                SetHandIKWeights(0f, 0f);
                enabled = false;
            }
        }

        void LateUpdate()
        {
            float anchorT = 1f - Mathf.Exp(-BodyAnchorSmooth * Time.deltaTime);
            currentBodyAnchorOffset = Vector3.Lerp(currentBodyAnchorOffset, targetBodyAnchorOffset, anchorT);
            transform.localPosition = currentBodyAnchorOffset;

            if (animator != null && headBone != null && spineBone != null)
            {
                ApplyAdditiveSpineAndHead();
            }
        }

        private void ApplyHandIK()
        {
            if (stickComponent == null || stickComponent.gameObject != player.Stick)
            {
                stickComponent = player.Stick.GetComponent<Stick>();
                bladePosInitialized = false;
                if (stickComponent == null)
                {
                    SetHandIKWeights(0f, 0f);
                    return;
                }
            }

            Transform refRoot = bodyRoot != null ? bodyRoot : transform;

            Vector3 stickTop = stickComponent.ShaftHandlePosition;
            Vector3 stickBottom = stickComponent.BladeHandlePosition;
            Vector3 shaftVec = stickBottom - stickTop;
            float shaftLen = shaftVec.magnitude;

            if (shaftLen < 0.1f)
            {
                SetHandIKWeights(0f, 0f);
                return;
            }

            UpdateStickSwingSpeed(refRoot, stickBottom);

            Vector3 shaftDir = shaftVec / shaftLen;
            bool isRightHanded = player.Handedness == PlayerHandedness.Right;

            Transform topShoulder = isRightHanded ? leftShoulder : rightShoulder;
            Transform bottomShoulder = isRightHanded ? rightShoulder : leftShoulder;
            float topArmLen = isRightHanded ? leftArmLength : rightArmLength;
            float bottomArmLen = isRightHanded ? rightArmLength : leftArmLength;

            // 1. Top hand on purple butt knob; bottom hand slides ergonomically along the shaft
            Vector3 rawTopAnchor = stickTop + shaftDir * TopHandShaftOffset;
            Vector3 topLocalToBody = refRoot.InverseTransformPoint(rawTopAnchor);
            float forwardExtension = Mathf.InverseLerp(0.22f, 0.62f, topLocalToBody.z);
            float dynamicFraction = Mathf.Lerp(BottomTightFraction, BottomShotFraction, forwardExtension);
            float preferredDist = Mathf.Clamp(shaftLen * dynamicFraction, MinHandSpacing, Mathf.Min(MaxHandSpacing, shaftLen * 0.78f));

            // Blend toward the closest ergonomic point on the shaft to the bottom shoulder
            // so pointing the stick straight ahead keeps the bottom hand naturally in reach
            float bottomDist = preferredDist;
            if (bottomShoulder != null)
            {
                float projT = Vector3.Dot(bottomShoulder.position - rawTopAnchor, shaftDir);
                bottomDist = Mathf.Clamp(Mathf.Lerp(preferredDist, projT, 0.80f), MinHandSpacing, Mathf.Min(MaxHandSpacing, shaftLen * 0.78f));
            }

            if (followThroughHoldTimer > 0f && bottomShoulder != null)
            {
                float farDist = Vector3.Distance(bottomShoulder.position, rawTopAnchor + shaftDir * bottomDist);
                if (farDist > bottomArmLen * 1.15f)
                {
                    float pullBack = Mathf.Clamp01((farDist - bottomArmLen * 1.15f) / 0.35f);
                    bottomDist = Mathf.Lerp(bottomDist, MinHandSpacing * 0.85f, pullBack);
                }
            }

            Vector3 rawBottomAnchor = rawTopAnchor + shaftDir * bottomDist;

            // 2. Torso-stabilized orthonormal frame around the stick shaft
            Vector3 blendedUp = (refRoot.up * 0.78f + refRoot.forward * 0.50f).normalized;
            Vector3 upRef = Vector3.ProjectOnPlane(blendedUp, shaftDir);
            if (upRef.sqrMagnitude < 0.002f)
                upRef = Vector3.ProjectOnPlane(refRoot.forward, shaftDir);
            upRef.Normalize();

            float handedSign = isRightHanded ? 1f : -1f;
            Vector3 sideOut = Vector3.Cross(upRef, shaftDir).normalized * handedSign;

            // 3. Hand Rotations (+Z = Fingers, +Y = Thumb, +X/-X = Palm)
            // Top Hand: Rolled forward/down onto the purple knob so backhand faces up & fingers wrap forward/down
            Vector3 topPalm = (-upRef * 0.84f + shaftDir * 0.34f + sideOut * 0.42f).normalized;
            Vector3 topX = isRightHanded ? topPalm : -topPalm;
            Vector3 topFingers = Vector3.ProjectOnPlane(shaftDir * 0.85f + sideOut * 0.28f - upRef * 0.44f, topX).normalized;
            Vector3 topThumb = Vector3.Cross(topFingers, topX).normalized;
            Quaternion targetWorldTopRot = Quaternion.LookRotation(topFingers, topThumb);

            // Bottom Hand: Cradles lower shaft from underneath (matches Screenshot 1)
            Vector3 bottomPalm = (-sideOut * 0.68f + upRef * 0.73f).normalized;
            Vector3 bottomX = isRightHanded ? -bottomPalm : bottomPalm;
            Vector3 bottomFingers = Vector3.ProjectOnPlane(shaftDir * 0.68f - sideOut * 0.48f + upRef * 0.46f, bottomX).normalized;
            Vector3 bottomThumb = Vector3.Cross(bottomFingers, bottomX).normalized;
            Quaternion targetWorldBottomRot = Quaternion.LookRotation(bottomFingers, bottomThumb);

            // Center each glove palm pocket cleanly on the shaft
            Vector3 targetWorldTopPos = rawTopAnchor - topFingers * TopPalmBackOffset - topPalm * TopPalmSurfaceOffset;
            Vector3 targetWorldBottomPos = rawBottomAnchor - bottomFingers * BottomPalmBackOffset - bottomPalm * BottomPalmSurfaceOffset;

            // 4. Smooth in PARENT-LOCAL space (zero skating-speed lag)
            Vector3 localTopPos = refRoot.InverseTransformPoint(targetWorldTopPos);
            Vector3 localBottomPos = refRoot.InverseTransformPoint(targetWorldBottomPos);
            Quaternion invRootRot = Quaternion.Inverse(refRoot.rotation);
            Quaternion localTopRot = invRootRot * targetWorldTopRot;
            Quaternion localBottomRot = invRootRot * targetWorldBottomRot;

            if (!ikInitialized)
            {
                smoothLocalTopPos = localTopPos;
                smoothLocalBottomPos = localBottomPos;
                smoothLocalTopRot = localTopRot;
                smoothLocalBottomRot = localBottomRot;
                ikInitialized = true;
            }
            else
            {
                float speed = player.IsLocalPlayer ? LocalPlayerSmooth : RemotePlayerSmooth;
                float t = 1f - Mathf.Exp(-speed * Time.deltaTime);
                smoothLocalTopPos = Vector3.Lerp(smoothLocalTopPos, localTopPos, t);
                smoothLocalBottomPos = Vector3.Lerp(smoothLocalBottomPos, localBottomPos, t);
                smoothLocalTopRot = Quaternion.Slerp(smoothLocalTopRot, localTopRot, t);
                smoothLocalBottomRot = Quaternion.Slerp(smoothLocalBottomRot, localBottomRot, t);
            }

            Vector3 worldTopPos = refRoot.TransformPoint(smoothLocalTopPos);
            Vector3 worldBottomPos = refRoot.TransformPoint(smoothLocalBottomPos);
            Quaternion worldTopRot = refRoot.rotation * smoothLocalTopRot;
            Quaternion worldBottomRot = refRoot.rotation * smoothLocalBottomRot;

            // 5. Update Body Micro-Anchor & Athletic Spine Lean
            EvaluateBottomHandEngagement(refRoot, bottomShoulder, bottomArmLen, isRightHanded, worldBottomPos);

            // 6. Adaptive 1-Hand <-> 2-Hand logic with shot/pass follow-through hold
            UpdateBodyAnchorAndLean(refRoot, topShoulder, topArmLen, worldTopPos, bottomShoulder, bottomArmLen, worldBottomPos);

            float smoothBottomCurve = Mathf.SmoothStep(0f, 1f, bottomHandBlend);
            float topWeight = ComputeTopHandWeight(topShoulder, topArmLen, worldTopPos);
            float bottomWeight = masterIKWeight * smoothBottomCurve;

            // 7. Apply IK to Left & Right arms
            if (isRightHanded)
            {
                ApplyArmIK(AvatarIKGoal.LeftHand, AvatarIKHint.LeftElbow,
                    leftShoulder, leftArmLength, -1f, true, worldTopPos, worldTopRot, topWeight);
                ApplyArmIK(AvatarIKGoal.RightHand, AvatarIKHint.RightElbow,
                    rightShoulder, rightArmLength, 1f, false, worldBottomPos, worldBottomRot, bottomWeight);
                SetHandIKWeights(topWeight, bottomWeight);
            }
            else
            {
                ApplyArmIK(AvatarIKGoal.RightHand, AvatarIKHint.RightElbow,
                    rightShoulder, rightArmLength, 1f, true, worldTopPos, worldTopRot, topWeight);
                ApplyArmIK(AvatarIKGoal.LeftHand, AvatarIKHint.LeftElbow,
                    leftShoulder, leftArmLength, -1f, false, worldBottomPos, worldBottomRot, bottomWeight);
                SetHandIKWeights(bottomWeight, topWeight);
            }
        }

        private void UpdateStickSwingSpeed(Transform refRoot, Vector3 stickBottomWorld)
        {
            Vector3 localBladePos = refRoot.InverseTransformPoint(stickBottomWorld);
            if (!bladePosInitialized)
            {
                prevLocalBladePos = localBladePos;
                smoothedSwingSpeed = 0f;
                bladePosInitialized = true;
                return;
            }

            float dt = Mathf.Max(Time.deltaTime, 0.0001f);
            float rawSpeed = Vector3.Distance(localBladePos, prevLocalBladePos) / dt;
            prevLocalBladePos = localBladePos;

            // Fast attack, smooth decay so sharp swings reliably trigger the follow-through hold
            float lerpRate = rawSpeed > smoothedSwingSpeed ? 25f : 10f;
            smoothedSwingSpeed = Mathf.Lerp(smoothedSwingSpeed, rawSpeed, 1f - Mathf.Exp(-lerpRate * dt));
        }

        private void UpdateBodyAnchorAndLean(
            Transform refRoot,
            Transform topShoulder, float topArmLen, Vector3 worldTopPos,
            Transform bottomShoulder, float bottomArmLen, Vector3 worldBottomPos)
        {
            if (topShoulder == null)
            {
                targetBodyAnchorOffset = Vector3.zero;
                targetReachPitch = 0f;
                targetReachRoll = 0f;
                return;
            }

            // Measure from un-shifted shoulders to prevent oscillation
            Vector3 anchorWorld = refRoot.TransformVector(currentBodyAnchorOffset);
            Vector3 baseTopShoulder = topShoulder.position - anchorWorld;
            Vector3 toTop = worldTopPos - baseTopShoulder;
            float topDist = toTop.magnitude;
            float topOverreach = Mathf.Max(0f, topDist - topArmLen * 0.86f);

            // Also factor in bottom-hand reach when two-handed so the upper body leans naturally into center/forward reaches
            Vector3 reachVector = toTop;
            float totalOverreach = topOverreach;

            if (bottomHandBlend > 0.1f && bottomShoulder != null)
            {
                Vector3 baseBottomShoulder = bottomShoulder.position - anchorWorld;
                Vector3 toBottom = worldBottomPos - baseBottomShoulder;
                float bottomOverreach = Mathf.Max(0f, toBottom.magnitude - bottomArmLen * 0.90f) * bottomHandBlend;

                if (bottomOverreach > totalOverreach)
                {
                    totalOverreach = bottomOverreach;
                    reachVector = Vector3.Lerp(toTop, toBottom, 0.6f);
                }
            }

            float vecMag = reachVector.magnitude;
            if (totalOverreach > 0.005f && vecMag > 0.01f && vecMag < 1.95f)
            {
                Vector3 localDir = refRoot.InverseTransformDirection(reachVector / vecMag);

                Vector3 horizontalShift = new Vector3(localDir.x, 0f, localDir.z) * totalOverreach;
                if (horizontalShift.magnitude > MaxBodyAnchorShift)
                    horizontalShift = horizontalShift.normalized * MaxBodyAnchorShift;
                targetBodyAnchorOffset = horizontalShift * masterIKWeight;

                float leanFactor = Mathf.Clamp01(totalOverreach / 0.32f) * masterIKWeight;
                targetReachPitch = Mathf.Clamp(localDir.z, -0.30f, 1f) * MaxReachLeanPitch * leanFactor;
                targetReachRoll = -Mathf.Clamp(localDir.x, -1f, 1f) * MaxReachLeanRoll * leanFactor;
            }
            else
            {
                targetBodyAnchorOffset = Vector3.zero;
                targetReachPitch = 0f;
                targetReachRoll = 0f;
            }
        }

        private void EvaluateBottomHandEngagement(
            Transform refRoot,
            Transform bottomShoulder,
            float bottomArmLen,
            bool isRightHanded,
            Vector3 worldBottomPos)
        {
            Vector3 localGrip = refRoot.InverseTransformPoint(worldBottomPos);
            Vector3 localShoulder = bottomShoulder != null
                ? refRoot.InverseTransformPoint(bottomShoulder.position)
                : new Vector3(isRightHanded ? 0.24f : -0.24f, 1.34f, 0f);

            // Use HORIZONTAL (XZ) reach distance so lowering the stick toward the ice doesn't break 2-hand grip
            Vector2 horizDelta = new Vector2(localGrip.x - localShoulder.x, localGrip.z - localShoulder.z);
            float horizDist = horizDelta.magnitude;
            float horizReachRatio = bottomArmLen > 0.05f ? (horizDist / bottomArmLen) : 1f;

            // Positive = bottom hand's natural side, Negative = carried over on the off-side (like frame 00:00)
            float bottomSideSign = isRightHanded ? 1f : -1f;
            float lateralTowardBottom = localGrip.x * bottomSideSign;

            if (followThroughHoldTimer > 0f)
            {
                followThroughHoldTimer = Mathf.Max(0f, followThroughHoldTimer - Time.deltaTime);
            }

            if (bottomHandEngaged && smoothedSwingSpeed >= ShotSwingSpeedThreshold)
            {
                followThroughHoldTimer = FollowThroughHoldDuration;
            }

            if (!bottomHandEngaged)
            {
                bool normalInReach = horizReachRatio <= TwoHandEngageHorizMult
                    && localGrip.z >= TwoHandEngageForwardZ
                    && lateralTowardBottom >= -OffSideEngageLateral;

                bool quickShotSnap = smoothedSwingSpeed >= QuickShotGrabSpeed
                    && horizReachRatio <= TwoHandReleaseHorizMult
                    && localGrip.z >= TwoHandReleaseForwardZ;

                if (normalInReach || quickShotSnap)
                {
                    bottomHandEngaged = true;
                    if (smoothedSwingSpeed >= ShotSwingSpeedThreshold)
                        followThroughHoldTimer = FollowThroughHoldDuration;
                }
            }
            else
            {
                if (followThroughHoldTimer > 0f)
                {
                    if (horizReachRatio > FollowThroughMaxHorizMult)
                    {
                        bottomHandEngaged = false;
                        followThroughHoldTimer = 0f;
                    }
                }
                else
                {
                    bool outOfReach = horizReachRatio > TwoHandReleaseHorizMult;
                    bool pulledBehindSide = localGrip.z < TwoHandReleaseForwardZ;
                    bool carriedOnOffSide = lateralTowardBottom < -OffSideReleaseLateral;

                    if (outOfReach || pulledBehindSide || carriedOnOffSide)
                    {
                        bottomHandEngaged = false;
                    }
                }
            }

            float target = bottomHandEngaged ? 1f : 0f;
            float rate = bottomHandEngaged ? BottomGrabSpeed : BottomReleaseSpeed;
            bottomHandBlend = Mathf.MoveTowards(bottomHandBlend, target, Time.deltaTime * rate);
        }

        private float ComputeTopHandWeight(Transform topShoulder, float topArmLen, Vector3 worldTopPos)
        {
            if (topShoulder == null) return masterIKWeight;

            float dist = Vector3.Distance(topShoulder.position, worldTopPos);
            float fadeStart = topArmLen * 1.65f;
            float fadeEnd = topArmLen * 2.25f;
            if (dist <= fadeStart) return masterIKWeight;

            float factor = 1f - Mathf.Clamp01((dist - fadeStart) / (fadeEnd - fadeStart));
            return masterIKWeight * factor;
        }

        private void ApplyArmIK(
            AvatarIKGoal goal,
            AvatarIKHint elbowHint,
            Transform shoulder,
            float armLength,
            float sideSign,
            bool isTopHand,
            Vector3 targetPos,
            Quaternion targetRot,
            float weight)
        {
            if (weight <= 0.001f)
            {
                animator.SetIKHintPositionWeight(elbowHint, 0f);
                return;
            }

            if (shoulder != null)
            {
                Vector3 shoulderPos = shoulder.position;
                Vector3 toTarget = targetPos - shoulderPos;
                float dist = toTarget.magnitude;

                float maxReach = armLength * 1.04f;
                if (dist > maxReach && dist > 0.001f)
                {
                    targetPos = shoulderPos + (toTarget / dist) * maxReach;
                }

                Vector3 midPoint = (shoulderPos + targetPos) * 0.5f;
                Vector3 hintPos;
                if (isTopHand)
                {
                    hintPos = midPoint
                        + transform.right * (sideSign * 0.40f)
                        - transform.forward * 0.22f
                        - transform.up * 0.06f;
                }
                else
                {
                    hintPos = midPoint
                        + transform.right * (sideSign * 0.34f)
                        - transform.forward * 0.26f
                        - transform.up * 0.22f;
                }

                float hintWeight = weight * (isTopHand ? TopElbowHintWeight : BottomElbowHintWeight);
                animator.SetIKHintPositionWeight(elbowHint, hintWeight);
                animator.SetIKHintPosition(elbowHint, hintPos);
            }
            else
            {
                animator.SetIKHintPositionWeight(elbowHint, 0f);
            }

            animator.SetIKPosition(goal, targetPos);
            animator.SetIKRotation(goal, targetRot);
        }

        private void ApplyAdditiveSpineAndHead()
        {
            if (player == null || player.PlayerInput == null) return;

            float targetYaw = 0f;
            if (playerBody == null || !playerBody.HasFallen)
            {
                Vector2 lookAngle = player.IsLocalPlayer
                    ? player.PlayerInput.LookAngleInput.ClientValue
                    : player.PlayerInput.LookAngleInput.ServerValue;
                targetYaw = Mathf.Clamp(lookAngle.y, -MaxYaw, MaxYaw);
            }

            float targetSpineYaw = targetYaw * SpineYawRatio;
            float targetHeadYaw = targetYaw * (1f - SpineYawRatio);

            float lookT = 1f - Mathf.Exp(-HeadTrackingSmoothing * Time.deltaTime);
            currentSpineYaw = Mathf.Lerp(currentSpineYaw, targetSpineYaw, lookT);
            currentHeadYaw = Mathf.Lerp(currentHeadYaw, targetHeadYaw, lookT);

            float leanT = 1f - Mathf.Exp(-ReachLeanSmooth * Time.deltaTime);
            currentReachPitch = Mathf.Lerp(currentReachPitch, targetReachPitch, leanT);
            currentReachRoll = Mathf.Lerp(currentReachRoll, targetReachRoll, leanT);

            spineBone.localRotation = spineBone.localRotation * Quaternion.Euler(currentReachPitch, currentSpineYaw, currentReachRoll);
            headBone.localRotation = headBone.localRotation * Quaternion.Euler(-currentReachPitch * 0.5f, currentHeadYaw, 0f);
        }

        private void SetHandIKWeights(float leftWeight, float rightWeight)
        {
            animator.SetIKPositionWeight(AvatarIKGoal.LeftHand, leftWeight);
            animator.SetIKRotationWeight(AvatarIKGoal.LeftHand, leftWeight);
            animator.SetIKPositionWeight(AvatarIKGoal.RightHand, rightWeight);
            animator.SetIKRotationWeight(AvatarIKGoal.RightHand, rightWeight);

            if (leftWeight <= 0.001f) animator.SetIKHintPositionWeight(AvatarIKHint.LeftElbow, 0f);
            if (rightWeight <= 0.001f) animator.SetIKHintPositionWeight(AvatarIKHint.RightElbow, 0f);
        }
    }
}