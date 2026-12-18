using UnityEngine;
using Unity.Netcode;

namespace SkaterMod
{
    public class SkaterAnimationBridge : MonoBehaviour
    {
        private Animator customAnimator;
        private Player player;
        private PlayerBody playerBody;
        private Movement playerMovement;

        private Vector3 lastPosition;
        private float lastYaw;

        private float smoothedSpeed = 0f;
        private float prevSmoothedSpeed = 0f;
        private float smoothedAccel = 0f;
        private float smoothedTurnNorm = 0f;
        private float lastTurnSign = 1f;

        // Alternating mirrored stride state
        private float preferredStrideSide = -1f;
        private float smoothedStrideSide = 0f;
        private float smoothedAnimSpeed = 1f;
        private int lastStrideCycle = int.MinValue;
        private float timeSinceStrideFlip = 0f;
        private float idleSwayTimer = 0f;
        private float cadenceVariation = 1f;
        private bool wasFallen = false;

        // Subtle procedural skating lean (edge carve, sprint pitch, hockey stop)
        private float currentRoll = 0f;
        private float currentPitch = 0f;
        private float currentStopYaw = 0f;

        // Cached Animator parameter hashes
        private static readonly int HashSpeed = Animator.StringToHash("fSpeed");
        private static readonly int HashTurn = Animator.StringToHash("fTurn");
        private static readonly int HashStrideSide = Animator.StringToHash("fStrideSide");
        private static readonly int HashAnimSpeed = Animator.StringToHash("fAnimSpeed");
        private static readonly int HashIsSprinting = Animator.StringToHash("bIsSprinting");
        private static readonly int HashIsSliding = Animator.StringToHash("bIsSliding");
        private static readonly int HashIsStopping = Animator.StringToHash("bIsStopping");
        private static readonly int HashIsButterfly = Animator.StringToHash("bIsButterfly");
        private static readonly int HashIsJumping = Animator.StringToHash("bIsJumping");
        private static readonly int HashIsSlipping = Animator.StringToHash("bIsSlipping");
        private static readonly int HashHasFallen = Animator.StringToHash("bHasFallen");
        private static readonly int HashIsGrounded = Animator.StringToHash("bIsGrounded");
        private static readonly int HashFallTrigger = Animator.StringToHash("tFall");
        private static readonly int HashLocomotionState = Animator.StringToHash("Locomotion");

        // --- Tuning Constants ---
        private const float StrideBlendSmooth = 7.5f;         // Crossfade speed between normal (-1) & mirrored (+1)
        private const float MinStrideFlipInterval = 0.35f;    // Prevents rapid flip-flopping on fast clips
        private const float CoastingAnimSpeed = 0.52f;        // Relaxed glide cadence when coasting
        private const float StoppingAnimSpeed = 0.20f;        // Holds planted edge stance during hockey stop
        private const float SprintAnimSpeed = 1.22f;          // Faster stride cadence while sprinting
        private const bool EnableReverseBackwardStride = true;
        private const float BackwardAnimSpeed = -0.78f;       // Reversed stride when skating backward

        private const float MaxCarveRollDeg = 10.5f;          // Subtle inside edge bank when turning at speed
        private const float SprintForwardPitchDeg = 4.0f;     // Subtle forward lean when sprinting
        private const float StopEdgeRollDeg = 7.5f;           // Edge lean when hockey-stopping
        private const float StopEdgeYawDeg = 11.0f;           // Slight hip twist when braking
        private const float LeanSmooth = 10f;

        public void Initialize(Player player, PlayerBody body, Movement playerMovement)
        {
            this.customAnimator = GetComponent<Animator>();
            this.player = player;
            this.playerBody = body;
            this.playerMovement = playerMovement;

            if (body != null)
            {
                this.lastPosition = body.transform.position;
                this.lastYaw = body.transform.eulerAngles.y;
            }

            // Deterministic per-player variation so skaters don't look like synchronized clones
            int seed = ((player != null && !string.IsNullOrEmpty(player.Username))
                ? player.Username.GetHashCode()
                : UnityEngine.Random.Range(0, 10000)) & 0x7FFFFFFF;
            this.preferredStrideSide = (seed % 2 == 0) ? -1f : 1f;
            this.cadenceVariation = 0.95f + ((seed % 11) * 0.01f); // 0.95x .. 1.05x
            this.idleSwayTimer = (seed % 100) * 0.05f;

            if (customAnimator == null) ModLogger.Log("ERROR: [AnimBridge] Missing its Animator component.");
            if (player == null || playerBody == null || playerMovement == null)
            {
                ModLogger.Log($"ERROR: [AnimBridge] Initialize received null components. P: {player != null}, PB: {playerBody != null}, PM: {playerMovement != null}");
            }
            else
            {
                ModLogger.Log($"SkaterAnimationBridge Initialized for {player.Username}.");
            }
        }

        void Update()
        {
            if (customAnimator == null || player == null || playerBody == null) return;

            float dt = Time.deltaTime;
            if (dt <= 0.00001f) return;

            // 1. Velocity & direction (works for both local and remote players across Unity versions)
            Vector3 currentPos = playerBody.transform.position;
            Vector3 horizontalDelta = currentPos - lastPosition;
            horizontalDelta.y = 0f;
            Vector3 worldVel = horizontalDelta / dt;
            lastPosition = currentPos;

            Vector3 localVel = playerBody.transform.InverseTransformDirection(worldVel);
            float targetSpeed = player.IsLocalPlayer ? playerBody.Speed : worldVel.magnitude;

            prevSmoothedSpeed = smoothedSpeed;
            smoothedSpeed = Mathf.Lerp(smoothedSpeed, targetSpeed, 1f - Mathf.Exp(-10f * dt));

            float rawAccel = (smoothedSpeed - prevSmoothedSpeed) / dt;
            smoothedAccel = Mathf.Lerp(smoothedAccel, rawAccel, 1f - Mathf.Exp(-6f * dt));

            // 2. Yaw turn rate (works reliably for both local and remote players)
            float currentYaw = playerBody.transform.eulerAngles.y;
            float yawRateDeg = Mathf.DeltaAngle(lastYaw, currentYaw) / dt;
            lastYaw = currentYaw;

            float targetTurnNorm = Mathf.Clamp(yawRateDeg / 180f, -1f, 1f);
            smoothedTurnNorm = Mathf.Lerp(smoothedTurnNorm, targetTurnNorm, 1f - Mathf.Exp(-10f * dt));
            if (Mathf.Abs(smoothedTurnNorm) > 0.15f)
            {
                lastTurnSign = Mathf.Sign(smoothedTurnNorm);
            }

            float currentTurn = smoothedTurnNorm;
            if (player.IsLocalPlayer && playerMovement != null)
            {
                currentTurn = playerMovement.TurnSpeed * (playerMovement.IsTurningLeft ? -1f : 1f);
            }

            // 3. Body state flags
            bool isSprinting = playerBody.IsSprinting;
            bool isSliding = playerBody.IsSliding;
            bool isStopping = playerBody.IsStopping;
            bool isJumping = playerBody.IsJumping;
            bool isSlipping = playerBody.IsSlipping;
            bool hasFallen = playerBody.HasFallen;
            bool isGrounded = playerBody.IsGrounded;

            bool isGoalie = player.Role == PlayerRole.Goalie;
            bool useEffectiveButterfly = false;
            if (isGoalie && isSliding)
            {
                useEffectiveButterfly = true;
                isSliding = false;
            }

            // Rising-edge trigger for Falling so AnyState never re-triggers Falling in a loop
            if (hasFallen && !wasFallen)
            {
                customAnimator.SetTrigger(HashFallTrigger);
            }
            else if (!hasFallen && wasFallen)
            {
                customAnimator.ResetTrigger(HashFallTrigger);
            }
            wasFallen = hasFallen;

            // 4. Alternating mirrored stride & dynamic cadence
            bool isMovingBackward = EnableReverseBackwardStride && smoothedSpeed > 1.25f && localVel.z < -0.65f;
            UpdateStrideVariation(dt, isSprinting, isStopping, isMovingBackward, isGrounded);

            // 5. Subtle procedural carve bank, sprint lean, and hockey stop edge
            UpdateProceduralLean(dt, isSprinting, isStopping, isSliding, useEffectiveButterfly, isSlipping, hasFallen, isGrounded, isMovingBackward);

            // 6. Push parameters to Animator
            customAnimator.SetFloat(HashSpeed, smoothedSpeed);
            customAnimator.SetFloat(HashTurn, currentTurn);
            customAnimator.SetFloat(HashStrideSide, smoothedStrideSide);
            customAnimator.SetFloat(HashAnimSpeed, smoothedAnimSpeed);

            customAnimator.SetBool(HashIsSprinting, isSprinting);
            customAnimator.SetBool(HashIsSliding, isSliding);
            customAnimator.SetBool(HashIsStopping, isStopping);
            customAnimator.SetBool(HashIsButterfly, useEffectiveButterfly);
            customAnimator.SetBool(HashIsJumping, isJumping);
            customAnimator.SetBool(HashIsSlipping, isSlipping);
            customAnimator.SetBool(HashHasFallen, hasFallen);
            customAnimator.SetBool(HashIsGrounded, isGrounded);
        }

        private void UpdateStrideVariation(
            float dt,
            bool isSprinting,
            bool isStopping,
            bool isMovingBackward,
            bool isGrounded)
        {
            timeSinceStrideFlip += dt;

            AnimatorStateInfo stateInfo = customAnimator.GetCurrentAnimatorStateInfo(0);
            bool inLocomotion = stateInfo.shortNameHash == HashLocomotionState;

            // Flip normal <-> mirrored right at the natural loop seam of the Locomotion clip
            if (inLocomotion && isGrounded && smoothedSpeed > 0.9f && !isStopping)
            {
                int currentCycle = Mathf.FloorToInt(stateInfo.normalizedTime);
                if (lastStrideCycle == int.MinValue)
                {
                    lastStrideCycle = currentCycle;
                }
                else if (currentCycle != lastStrideCycle && timeSinceStrideFlip >= MinStrideFlipInterval)
                {
                    lastStrideCycle = currentCycle;
                    preferredStrideSide = -preferredStrideSide;
                    timeSinceStrideFlip = 0f;
                }
            }
            else if (!inLocomotion)
            {
                lastStrideCycle = int.MinValue;
            }

            float targetStrideSide;
            float targetAnimSpeed;

            if (smoothedSpeed < 0.55f)
            {
                // Subtle weight shift when standing idle so players don't look frozen
                idleSwayTimer += dt * 0.55f;
                targetStrideSide = Mathf.Sin(idleSwayTimer) * 0.35f;
                targetAnimSpeed = cadenceVariation;
            }
            else if (isStopping)
            {
                // Hold a planted hockey-stop stance on the carving side
                targetStrideSide = lastTurnSign * 0.85f;
                targetAnimSpeed = StoppingAnimSpeed;
            }
            else
            {
                bool isCoasting = smoothedSpeed > 3.5f && !isSprinting && smoothedAccel < -0.35f;
                bool isCarving = Mathf.Abs(smoothedTurnNorm) > 0.25f && smoothedSpeed > 2.0f;

                if (isCarving)
                {
                    // Mirror the skating posture to match the carve direction
                    targetStrideSide = Mathf.Sign(smoothedTurnNorm);
                }
                else if (isCoasting)
                {
                    // Ease partially toward 0 (50/50 normal + mirrored = centered two-blade glide)
                    targetStrideSide = preferredStrideSide * 0.35f;
                }
                else
                {
                    targetStrideSide = preferredStrideSide;
                }

                if (isMovingBackward)
                {
                    targetAnimSpeed = BackwardAnimSpeed * cadenceVariation;
                }
                else if (isSprinting)
                {
                    targetAnimSpeed = SprintAnimSpeed * cadenceVariation;
                }
                else if (isCoasting)
                {
                    targetAnimSpeed = CoastingAnimSpeed * cadenceVariation;
                }
                else
                {
                    // Slightly scale cadence with speed so slow skating doesn't look rushed
                    float speedFactor = Mathf.Lerp(0.88f, 1.08f, Mathf.InverseLerp(1f, 12f, smoothedSpeed));
                    targetAnimSpeed = speedFactor * cadenceVariation;
                }
            }

            float strideT = 1f - Mathf.Exp(-StrideBlendSmooth * dt);
            smoothedStrideSide = Mathf.Lerp(smoothedStrideSide, targetStrideSide, strideT);

            float speedT = 1f - Mathf.Exp(-8f * dt);
            smoothedAnimSpeed = Mathf.Lerp(smoothedAnimSpeed, targetAnimSpeed, speedT);
        }

        private void UpdateProceduralLean(
            float dt,
            bool isSprinting,
            bool isStopping,
            bool isSliding,
            bool isButterfly,
            bool isSlipping,
            bool hasFallen,
            bool isGrounded,
            bool isMovingBackward)
        {
            float targetRoll = 0f;
            float targetPitch = 0f;
            float targetStopYaw = 0f;

            bool canLean = isGrounded && !hasFallen && !isSliding && !isButterfly && !isSlipping;
            if (canLean)
            {
                float speedFactor = Mathf.Clamp01(smoothedSpeed / 9.5f);

                if (isStopping && smoothedSpeed > 1.5f)
                {
                    // Hockey stop: lean onto inside edge with slight hip angle
                    targetRoll = -lastTurnSign * StopEdgeRollDeg * speedFactor;
                    targetStopYaw = lastTurnSign * StopEdgeYawDeg * speedFactor;
                    targetPitch = -3.0f * speedFactor;
                }
                else
                {
                    // Carve roll into the turn (positive Z tilts left, negative Z tilts right)
                    targetRoll = -smoothedTurnNorm * MaxCarveRollDeg * speedFactor;

                    if (isSprinting && !isMovingBackward)
                    {
                        targetPitch = SprintForwardPitchDeg * speedFactor;
                    }
                }
            }

            float t = 1f - Mathf.Exp(-LeanSmooth * dt);
            currentRoll = Mathf.Lerp(currentRoll, targetRoll, t);
            currentPitch = Mathf.Lerp(currentPitch, targetPitch, t);
            currentStopYaw = Mathf.Lerp(currentStopYaw, targetStopYaw, t);

            transform.localRotation = Quaternion.Euler(currentPitch, currentStopYaw, currentRoll);
        }
    }
}