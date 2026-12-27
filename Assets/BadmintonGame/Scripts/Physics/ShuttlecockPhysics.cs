using System;
using UnityEngine;
using UnityEngine.Rendering;
using BadmintonGame.Environment;

namespace BadmintonGame.Physics
{
    /// <summary>
    /// Aerodynamic badminton shuttlecock physics with quadratic air drag, gravity,
    /// swept net/floor collision detection, weather wind/air-density input hook,
    /// accurate trajectory solving/prediction, clear flight trail, and ground shadow cue.
    /// Visual model is decoupled under VisualRoot for easy 3D-scanned model replacement (Phase 3).
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    [RequireComponent(typeof(SphereCollider))]
    public class ShuttlecockPhysics : MonoBehaviour
    {
        private const float SimSubStepDt = 0.01f;

        [Header("Visual Separation (Phase 3 Ready)")]
        [Tooltip("Child transform holding the shuttlecock visual mesh. Rotated nose-first along velocity.")]
        [SerializeField] private Transform visualRoot;
        [Tooltip("Temporary primitive shuttlecock visual. Disable when replacing with 3D-scanned model.")]
        [SerializeField] private GameObject placeholderVisual;
        [SerializeField] private Vector3 visualLocalEulerOffset = Vector3.zero;
        [Tooltip("Subtle scale boost applied ONLY to the temporary placeholder visual for better visibility in 3D.")]
        [Range(1.0f, 1.8f)]
        [SerializeField] private float placeholderVisualScale = 1.45f;

        [Header("Gameplay Pacing & Feel (Inspector Tunable)")]
        [Tooltip("Overall shuttle flight speed multiplier. 1.0 = beginner-friendly pace; lower = slower with more reaction time.")]
        [Range(0.45f, 1.50f)]
        [SerializeField] private float shuttleSpeedMultiplier = 1.0f;
        [Tooltip("Global shot power multiplier affecting launch speed and pace for both Player and AI.")]
        [Range(0.55f, 1.50f)]
        [SerializeField] private float shotPowerMultiplier = 1.0f;
        [Tooltip("Effective gravity scale for natural hang time and beginner-readable arcs.")]
        [Range(0.35f, 1.25f)]
        [SerializeField] private float gravityScale = 0.60f;
        [Tooltip("Multiplier on minimum net clearance / trajectory height.")]
        [Range(0.75f, 1.45f)]
        [SerializeField] private float arcHeightScale = 1.0f;

        [Header("Shuttlecock Physical Properties")]
        [SerializeField] private float shuttleMassKg = 0.005f;
        [SerializeField] private float dragCoefficient = 0.36f;
        [SerializeField] private float crossSectionAreaM2 = 0.0034f;
        [SerializeField] private float corkRadius = 0.025f;
        [SerializeField] private float netBounceDamping = 0.22f;
        [SerializeField] private float netTapeTrickleThreshold = 0.045f;

        [Header("Flight Trail & Depth Visuals")]
        [SerializeField] private bool enhanceFlightTrail = true;
        [Range(0.15f, 0.85f)]
        [SerializeField] private float trailDuration = 0.44f;
        [Range(0.02f, 0.14f)]
        [SerializeField] private float trailStartWidth = 0.068f;
        [Range(0.001f, 0.03f)]
        [SerializeField] private float trailEndWidth = 0.004f;
        [SerializeField] private float trailMinVertexDistance = 0.035f;
        [SerializeField] private Color normalTrailHeadColor = new Color(1.0f, 0.97f, 0.82f, 0.85f);
        [SerializeField] private Color smashTrailHeadColor = new Color(1.0f, 0.56f, 0.20f, 0.92f);
        [SerializeField] private Color trailTailColor = new Color(0.65f, 0.92f, 1.0f, 0.0f);
        [SerializeField] private bool showGroundShadow = true;

        [Header("Environment Parameters (Phase 2 Weather Hook)")]
        [SerializeField] private ShuttlecockEnvironmentParams environmentParams = new ShuttlecockEnvironmentParams
        {
            airDensityKgPerM3 = 1.225f,
            windVelocityWorld = Vector3.zero,
            humidityDragMultiplier = 1.0f,
            rainGravityMultiplier = 1.0f
        };

        private Rigidbody rb;
        private SphereCollider corkCollider;
        private TrailRenderer flightTrail;
        private Material runtimeTrailMaterial;
        private Transform groundShadowTransform;
        private Material runtimeShadowMaterial;
        private Vector3 currentVelocity;
        private Vector3 previousFixedPos;
        private bool hasCrossedNetThisShot;

        public bool IsInFlight { get; private set; }
        public bool IsHeldForServe { get; private set; }
        public bool HitNetThisShot { get; private set; }
        public bool HasCrossedNetThisShot => hasCrossedNetThisShot;
        public Vector3 CurrentVelocity => IsInFlight ? currentVelocity : Vector3.zero;
        public ShuttlecockEnvironmentParams EnvironmentParams => environmentParams;
        public Transform VisualRoot => visualRoot;

        public float ShuttleSpeedMultiplier
        {
            get => shuttleSpeedMultiplier;
            set => shuttleSpeedMultiplier = Mathf.Clamp(value, 0.45f, 1.50f);
        }

        public float ShotPowerMultiplier
        {
            get => shotPowerMultiplier;
            set => shotPowerMultiplier = Mathf.Clamp(value, 0.55f, 1.50f);
        }

        public float GravityScale
        {
            get => gravityScale;
            set => gravityScale = Mathf.Clamp(value, 0.35f, 1.25f);
        }

        public float DragCoefficient
        {
            get => dragCoefficient;
            set => dragCoefficient = Mathf.Max(0.05f, value);
        }

        public float ArcHeightScale
        {
            get => arcHeightScale;
            set => arcHeightScale = Mathf.Clamp(value, 0.75f, 1.45f);
        }

        public event Action<Vector3> OnLanded;
        public event Action<Vector3> OnNetHit;

        private void Awake()
        {
            rb = GetComponent<Rigidbody>();
            corkCollider = GetComponent<SphereCollider>();
            flightTrail = GetComponentInChildren<TrailRenderer>();

            rb.mass = shuttleMassKg;
            rb.useGravity = false; // Handled manually with aerodynamic drag & weather params
            rb.isKinematic = true; // Prevent PhysX from integrating velocity a second time on top of FixedUpdate
            rb.linearDamping = 0f;
            rb.angularDamping = 0f;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            rb.interpolation = RigidbodyInterpolation.Interpolate;

            corkCollider.radius = corkRadius;
            corkCollider.isTrigger = true; // Floor & net handled by swept checks for exact high-speed accuracy

            ApplyPlaceholderVisualScale();
            ConfigureFlightTrailVisual(isSmash: false);
            if (showGroundShadow)
            {
                EnsureGroundShadow();
            }
        }

        private void OnDestroy()
        {
            if (runtimeTrailMaterial != null)
            {
                Destroy(runtimeTrailMaterial);
            }
            if (runtimeShadowMaterial != null)
            {
                Destroy(runtimeShadowMaterial);
            }
            if (groundShadowTransform != null)
            {
                Destroy(groundShadowTransform.gameObject);
            }
        }

        private void LateUpdate()
        {
            UpdateGroundShadow();
        }

        public void ConfigureVisualReferences(Transform root, GameObject placeholder)
        {
            visualRoot = root;
            placeholderVisual = placeholder;
        }

        /// <summary>
        /// Allows Phase 3 to hide the temporary model when a 3D-scanned shuttlecock mesh is placed inside VisualRoot.
        /// </summary>
        public void SetPlaceholderVisualVisible(bool visible)
        {
            if (placeholderVisual != null)
            {
                placeholderVisual.SetActive(visible);
            }
        }

        /// <summary>
        /// Called by Phase 2 WeatherManager to apply real/mock weather effects to shuttlecock flight.
        /// </summary>
        public void SetEnvironmentParams(ShuttlecockEnvironmentParams newParams)
        {
            if (newParams.airDensityKgPerM3 <= 0.01f)
            {
                newParams.airDensityKgPerM3 = 1.225f;
            }
            if (newParams.humidityDragMultiplier <= 0.01f)
            {
                newParams.humidityDragMultiplier = 1f;
            }
            if (newParams.rainGravityMultiplier <= 0.01f)
            {
                newParams.rainGravityMultiplier = 1f;
            }
            environmentParams = newParams;
        }

        public void HoldAtPosition(Vector3 worldPos, Vector3 faceDirection)
        {
            IsInFlight = false;
            IsHeldForServe = true;
            HitNetThisShot = false;
            hasCrossedNetThisShot = false;
            currentVelocity = Vector3.zero;

            if (rb != null)
            {
                if (!rb.isKinematic)
                {
                    rb.linearVelocity = Vector3.zero;
                    rb.angularVelocity = Vector3.zero;
                    rb.isKinematic = true;
                }
                rb.position = worldPos;
            }

            transform.position = worldPos;
            previousFixedPos = worldPos;

            if (flightTrail != null)
            {
                flightTrail.Clear();
                flightTrail.emitting = false;
            }

            UpdateVisualOrientation(faceDirection);
        }

        public void Launch(Vector3 startPos, Vector3 initialVelocity)
        {
            Launch(startPos, initialVelocity, isSmash: false);
        }

        public void Launch(Vector3 startPos, Vector3 initialVelocity, bool isSmash)
        {
            IsInFlight = true;
            IsHeldForServe = false;
            HitNetThisShot = false;
            hasCrossedNetThisShot = false;
            currentVelocity = initialVelocity;

            if (rb != null)
            {
                // Keep kinematic so Unity PhysX does not double-integrate velocity after FixedUpdate
                rb.isKinematic = true;
                rb.position = startPos;
            }
            transform.position = startPos;
            previousFixedPos = startPos;

            if (flightTrail != null)
            {
                if (enhanceFlightTrail)
                {
                    ConfigureFlightTrailVisual(isSmash);
                }
                flightTrail.Clear();
                flightTrail.emitting = true;
            }

            UpdateVisualOrientation(initialVelocity);
        }

        public void LaunchFromCurrentPosition(Vector3 initialVelocity)
        {
            Launch(transform.position, initialVelocity, isSmash: false);
        }

        public void StopShuttle()
        {
            IsInFlight = false;
            IsHeldForServe = false;
            currentVelocity = Vector3.zero;
            if (rb != null)
            {
                if (!rb.isKinematic)
                {
                    rb.linearVelocity = Vector3.zero;
                    rb.angularVelocity = Vector3.zero;
                    rb.isKinematic = true;
                }
            }
            if (flightTrail != null)
            {
                flightTrail.emitting = false;
            }
        }

        private void FixedUpdate()
        {
            if (!IsInFlight || IsHeldForServe || rb == null)
            {
                return;
            }

            float dt = Time.fixedDeltaTime;
            Vector3 pos = previousFixedPos;
            Vector3 vel = currentVelocity;

            int subSteps = Mathf.Max(2, Mathf.CeilToInt(dt / SimSubStepDt));
            float subDt = dt / subSteps;

            for (int i = 0; i < subSteps; i++)
            {
                Vector3 stepPrev = pos;
                StepAerodynamics(ref pos, ref vel, subDt, environmentParams.windVelocityWorld);

                // Swept Net Check (crossing Z = 0 plane)
                if (CheckSweptNetCollision(stepPrev, pos, ref pos, ref vel, out bool crossedNow))
                {
                    if (crossedNow)
                    {
                        hasCrossedNetThisShot = true;
                    }
                    HitNetThisShot = true;
                    OnNetHit?.Invoke(pos);
                }
                else if (crossedNow)
                {
                    hasCrossedNetThisShot = true;
                }

                // Swept / Floor Landing Check (only when genuinely descending to court floor height)
                float floorY = CourtDimensions.CourtFloorY;
                if (pos.y <= floorY + corkRadius && vel.y <= 0.1f)
                {
                    float frac = Mathf.Clamp01((stepPrev.y - (floorY + corkRadius)) / Mathf.Max(0.0001f, stepPrev.y - pos.y));
                    Vector3 landPos = Vector3.Lerp(stepPrev, pos, frac);
                    landPos.y = floorY + corkRadius;

                    rb.position = landPos;
                    transform.position = landPos;
                    previousFixedPos = landPos;
                    StopShuttle();
                    OnLanded?.Invoke(new Vector3(landPos.x, floorY, landPos.z));
                    return;
                }
            }

            currentVelocity = vel;
            previousFixedPos = pos;
            rb.MovePosition(pos);

            Vector3 airRelVel = vel - environmentParams.windVelocityWorld;
            if (airRelVel.sqrMagnitude > 0.04f)
            {
                UpdateVisualOrientation(airRelVel);
            }
        }

        public float GetDragFactor()
        {
            float airDensity = environmentParams.airDensityKgPerM3 > 0.01f ? environmentParams.airDensityKgPerM3 : 1.225f;
            float humidityMult = environmentParams.humidityDragMultiplier > 0.01f ? environmentParams.humidityDragMultiplier : 1f;
            return (0.5f * airDensity * dragCoefficient * crossSectionAreaM2 * humidityMult) / Mathf.Max(0.001f, shuttleMassKg);
        }

        public float GetEffectiveGravityMagnitude()
        {
            float rainMult = environmentParams.rainGravityMultiplier > 0.01f ? environmentParams.rainGravityMultiplier : 1f;
            return Mathf.Abs(UnityEngine.Physics.gravity.y) * gravityScale * rainMult;
        }

        public Vector3 ComputeAcceleration(Vector3 velocity, bool includeWind = true)
        {
            return ComputeAccelerationWithWind(velocity, includeWind ? environmentParams.windVelocityWorld : Vector3.zero);
        }

        private Vector3 ComputeAccelerationWithWind(Vector3 velocity, Vector3 windVelocity)
        {
            float rainMult = environmentParams.rainGravityMultiplier > 0.01f ? environmentParams.rainGravityMultiplier : 1f;
            Vector3 gravity = UnityEngine.Physics.gravity * (gravityScale * rainMult);

            Vector3 relativeVel = velocity - windVelocity;
            float speed = relativeVel.magnitude;
            if (speed < 0.0001f)
            {
                return gravity;
            }

            // F_drag = -0.5 * rho * Cd * A * |v_rel| * v_rel
            float k = GetDragFactor();
            Vector3 dragAccel = -k * speed * relativeVel;

            return gravity + dragAccel;
        }

        private void StepAerodynamics(ref Vector3 pos, ref Vector3 vel, float dt, Vector3 windVelocity)
        {
            Vector3 accel = ComputeAccelerationWithWind(vel, windVelocity);
            vel += accel * dt;
            pos += vel * dt;
        }

        private bool CheckSweptNetCollision(
            Vector3 fromPos,
            Vector3 toPos,
            ref Vector3 correctedPos,
            ref Vector3 velocity,
            out bool crossedNetPlane)
        {
            crossedNetPlane = false;
            Vector3 fromLocal = CourtDimensions.WorldToCourtPoint(fromPos);
            Vector3 toLocal = CourtDimensions.WorldToCourtPoint(toPos);

            bool crossedPlane = (fromLocal.z < 0f && toLocal.z >= 0f) || (fromLocal.z > 0f && toLocal.z <= 0f);
            if (!crossedPlane)
            {
                return false;
            }

            float dz = toLocal.z - fromLocal.z;
            if (Mathf.Abs(dz) < 0.00001f)
            {
                return false;
            }

            float t = Mathf.Clamp01(-fromLocal.z / dz);
            Vector3 hitLocal = Vector3.Lerp(fromLocal, toLocal, t);

            if (Mathf.Abs(hitLocal.x) > CourtDimensions.HalfDoublesWidth + corkRadius)
            {
                crossedNetPlane = true;
                return false;
            }

            float netTop = CourtDimensions.GetNetHeightAtX(hitLocal.x);
            if (hitLocal.y <= netTop + corkRadius)
            {
                Vector3 velLocal = CourtDimensions.WorldToCourtDirection(velocity);

                // Slight net-tape clip forgiveness if shuttle is right at top edge with forward momentum
                if (hitLocal.y >= netTop - netTapeTrickleThreshold && velLocal.y > -1.8f)
                {
                    velLocal.x *= 0.68f;
                    velLocal.z *= 0.45f;
                    velLocal.y = Mathf.Max(velLocal.y * 0.5f, 1.05f);
                    float forwardSign = fromLocal.z < 0f ? 1f : -1f;
                    Vector3 correctedLocal = hitLocal + new Vector3(0f, 0.035f, forwardSign * (corkRadius + 0.02f));
                    correctedPos = CourtDimensions.CourtToWorldPoint(correctedLocal);
                    velocity = CourtDimensions.CourtToWorldDirection(velLocal);
                    crossedNetPlane = true;
                    return true;
                }

                // Block both net mesh hits and illegal under-net passes on the hitter's side
                float pushSign = fromLocal.z < 0f ? -1f : 1f;
                Vector3 blockedLocal = new Vector3(hitLocal.x, Mathf.Max(corkRadius + 0.01f, hitLocal.y), pushSign * (corkRadius + 0.02f));
                Vector3 bouncedLocalVel = new Vector3(velLocal.x * 0.35f, Mathf.Min(velLocal.y * 0.2f, 0.4f), -velLocal.z * netBounceDamping);
                correctedPos = CourtDimensions.CourtToWorldPoint(blockedLocal);
                velocity = CourtDimensions.CourtToWorldDirection(bouncedLocalVel);
                crossedNetPlane = false;
                return true;
            }

            crossedNetPlane = true;
            return false;
        }

        private void SimulateTrajectory(
            Vector3 startPos,
            Vector3 initialVelocity,
            Vector3 windVelocity,
            float maxTime,
            float stepDt,
            out Vector3 landingPos,
            out float landingTime,
            out float yAtNet,
            out bool hitNet,
            out bool crossedNet,
            out Vector3 apexPos)
        {
            float floorY = CourtDimensions.CourtFloorY;
            Vector3 simPos = startPos;
            Vector3 simVel = initialVelocity;
            yAtNet = -1f;
            hitNet = false;
            crossedNet = false;
            apexPos = startPos;
            landingTime = 0f;

            int steps = Mathf.CeilToInt(maxTime / stepDt);
            for (int i = 0; i < steps; i++)
            {
                Vector3 prevPos = simPos;
                StepAerodynamics(ref simPos, ref simVel, stepDt, windVelocity);
                landingTime = (i + 1) * stepDt;

                if (simPos.y > apexPos.y)
                {
                    apexPos = simPos;
                }

                Vector3 prevLocal = CourtDimensions.WorldToCourtPoint(prevPos);
                Vector3 simLocal = CourtDimensions.WorldToCourtPoint(simPos);
                if ((prevLocal.z < 0f && simLocal.z >= 0f) || (prevLocal.z > 0f && simLocal.z <= 0f))
                {
                    float dz = simLocal.z - prevLocal.z;
                    if (Mathf.Abs(dz) > 0.00001f)
                    {
                        float fracNet = Mathf.Clamp01(-prevLocal.z / dz);
                        Vector3 netLocal = Vector3.Lerp(prevLocal, simLocal, fracNet);
                        if (yAtNet < 0f)
                        {
                            // Height above the court floor plane
                            yAtNet = netLocal.y;
                        }
                    }

                    if (CheckSweptNetCollision(prevPos, simPos, ref simPos, ref simVel, out bool crossedNow))
                    {
                        hitNet = true;
                        if (crossedNow)
                        {
                            crossedNet = true;
                        }
                    }
                    else if (crossedNow)
                    {
                        crossedNet = true;
                    }
                }

                if (simPos.y <= floorY + corkRadius && simVel.y <= 0.1f)
                {
                    float frac = Mathf.Clamp01((prevPos.y - (floorY + corkRadius)) / Mathf.Max(0.0001f, prevPos.y - simPos.y));
                    Vector3 land = Vector3.Lerp(prevPos, simPos, frac);
                    landingTime = (i + frac) * stepDt;
                    landingPos = new Vector3(land.x, floorY, land.z);
                    return;
                }
            }

            landingPos = new Vector3(simPos.x, floorY, simPos.z);
        }

        /// <summary>
        /// Simulates shuttlecock trajectory with current aerodynamic drag and weather params
        /// to predict where it will land on the court.
        /// </summary>
        public Vector3 PredictLandingPosition(float maxTime = 5.0f, float timeStep = 0.02f)
        {
            if (!IsInFlight)
            {
                Vector3 p = transform.position;
                return new Vector3(p.x, CourtDimensions.CourtFloorY, p.z);
            }

            float dt = Mathf.Clamp(timeStep, SimSubStepDt, 0.025f);
            SimulateTrajectory(
                previousFixedPos,
                currentVelocity,
                environmentParams.windVelocityWorld,
                maxTime,
                dt,
                out Vector3 landingPos,
                out _,
                out _,
                out _,
                out _,
                out _);
            return landingPos;
        }

        /// <summary>
        /// Predicts landing position, remaining time to land, net hit risk, and flight apex.
        /// Used by the enhanced LandingIndicator and AI.
        /// </summary>
        public bool PredictLandingDetails(
            out Vector3 landingPos,
            out float timeToLand,
            out bool willHitNet,
            out Vector3 apexPos,
            float maxTime = 5.0f)
        {
            if (!IsInFlight)
            {
                Vector3 p = transform.position;
                landingPos = new Vector3(p.x, CourtDimensions.CourtFloorY, p.z);
                timeToLand = 0f;
                willHitNet = false;
                apexPos = p;
                return false;
            }

            SimulateTrajectory(
                previousFixedPos,
                currentVelocity,
                environmentParams.windVelocityWorld,
                maxTime,
                SimSubStepDt,
                out landingPos,
                out timeToLand,
                out _,
                out willHitNet,
                out _,
                out apexPos);
            return true;
        }

        /// <summary>
        /// Predicts where a hypothetical shot from startPos with initialVelocity will land,
        /// also reporting whether it hit the net or failed to cross the net.
        /// </summary>
        public Vector3 PredictLandingPositionForVelocity(
            Vector3 startPos,
            Vector3 initialVelocity,
            bool includeWind = true,
            float maxTime = 5.0f)
        {
            SimulateTrajectory(
                startPos,
                initialVelocity,
                includeWind ? environmentParams.windVelocityWorld : Vector3.zero,
                maxTime,
                SimSubStepDt,
                out Vector3 landingPos,
                out _,
                out _,
                out _,
                out _,
                out _);
            return landingPos;
        }

        /// <summary>
        /// Detailed trajectory verification for AI shot planning (landing spot, flight time, net clearance, net fault).
        /// </summary>
        public void EvaluateShotTrajectory(
            Vector3 startPos,
            Vector3 initialVelocity,
            bool includeWind,
            out Vector3 landingPos,
            out float flightTime,
            out float yAtNet,
            out bool hitNet,
            out bool crossedNet,
            float maxTime = 5.0f)
        {
            SimulateTrajectory(
                startPos,
                initialVelocity,
                includeWind ? environmentParams.windVelocityWorld : Vector3.zero,
                maxTime,
                SimSubStepDt,
                out landingPos,
                out flightTime,
                out yAtNet,
                out hitNet,
                out crossedNet,
                out _);
        }

        /// <summary>
        /// Predicts the optimal 3D intercept coordinate on targetSide where the shuttle enters
        /// a comfortable hitting height window, allowing the AI to move smoothly into position.
        /// </summary>
        public bool PredictInterceptPoint(
            CourtSide targetSide,
            float preferredHitHeight,
            float minHitHeight,
            float maxHitHeight,
            out Vector3 interceptPos,
            out float timeToIntercept,
            out Vector3 predictedLandingPos,
            float maxTime = 5.0f)
        {
            float floorY = CourtDimensions.CourtFloorY;
            Vector3 simPos = previousFixedPos;
            Vector3 simVel = currentVelocity;
            predictedLandingPos = new Vector3(simPos.x, floorY, simPos.z);
            interceptPos = simPos;
            timeToIntercept = 0f;

            if (!IsInFlight)
            {
                return false;
            }

            bool foundIntercept = false;
            float bestScore = float.MaxValue;
            Vector3 bestPos = simPos;
            float bestTime = 0f;

            int steps = Mathf.CeilToInt(maxTime / SimSubStepDt);
            for (int i = 0; i < steps; i++)
            {
                Vector3 prevPos = simPos;
                StepAerodynamics(ref simPos, ref simVel, SimSubStepDt, environmentParams.windVelocityWorld);
                float t = (i + 1) * SimSubStepDt;

                Vector3 prevLocal = CourtDimensions.WorldToCourtPoint(prevPos);
                Vector3 simLocal = CourtDimensions.WorldToCourtPoint(simPos);
                if ((prevLocal.z < 0f && simLocal.z >= 0f) || (prevLocal.z > 0f && simLocal.z <= 0f))
                {
                    CheckSweptNetCollision(prevPos, simPos, ref simPos, ref simVel, out _);
                    simLocal = CourtDimensions.WorldToCourtPoint(simPos);
                }

                bool onTargetSide = targetSide == CourtSide.AI ? simLocal.z >= 0.45f : simLocal.z <= -0.45f;
                if (onTargetSide && simLocal.y >= minHitHeight && simLocal.y <= maxHitHeight)
                {
                    // Prefer descending shuttle near comfortable hitting height above court floor
                    float heightDiff = Mathf.Abs(simLocal.y - preferredHitHeight);
                    float ascendingPenalty = simVel.y > 0.35f ? 0.85f : 0f;
                    float score = heightDiff + ascendingPenalty;

                    if (score < bestScore)
                    {
                        bestScore = score;
                        bestPos = simPos;
                        bestTime = t;
                        foundIntercept = true;
                    }
                }

                if (simPos.y <= floorY + corkRadius && simVel.y <= 0.1f)
                {
                    float frac = Mathf.Clamp01((prevPos.y - (floorY + corkRadius)) / Mathf.Max(0.0001f, prevPos.y - simPos.y));
                    Vector3 land = Vector3.Lerp(prevPos, simPos, frac);
                    predictedLandingPos = new Vector3(land.x, floorY, land.z);
                    if (!foundIntercept)
                    {
                        bestPos = new Vector3(land.x, floorY + Mathf.Max(minHitHeight, 0.5f), land.z);
                        bestTime = (i + frac) * SimSubStepDt;
                    }
                    break;
                }
            }

            interceptPos = bestPos;
            timeToIntercept = bestTime;
            return foundIntercept;
        }

        /// <summary>
        /// Solves an accurate initial launch velocity from startPos to reach targetGroundPos with
        /// beginner-friendly pacing, guaranteed net clearance, and optional wind compensation.
        /// Keeps windCompensationRatio = 0 by default so outdoor wind genuinely deflects shots.
        /// </summary>
        public Vector3 SolveLaunchVelocity(
            Vector3 startPos,
            Vector3 targetGroundPos,
            float desiredFlightTime,
            float minNetClearance = 1.65f,
            float shotPowerScale = 1.0f,
            float windCompensationRatio = 0.0f)
        {
            float combinedPace = Mathf.Clamp(shuttleSpeedMultiplier * shotPowerMultiplier * shotPowerScale, 0.40f, 1.85f);
            float targetTime = Mathf.Clamp(desiredFlightTime / combinedPace, 0.55f, 3.20f);
            float requiredNetY = Mathf.Max(CourtDimensions.NetHeightPost + 0.14f, minNetClearance * arcHeightScale);

            Vector3 simWind = environmentParams.windVelocityWorld * Mathf.Clamp01(windCompensationRatio);
            Vector3 startLocal = CourtDimensions.WorldToCourtPoint(startPos);
            Vector3 targetLocal = CourtDimensions.WorldToCourtPoint(targetGroundPos);
            bool crossesNet = (startLocal.z < 0f && targetLocal.z > 0f) || (startLocal.z > 0f && targetLocal.z < 0f);

            Vector3 flatDelta = new Vector3(targetGroundPos.x - startPos.x, 0f, targetGroundPos.z - startPos.z);
            float dist = flatDelta.magnitude;
            float k = GetDragFactor();
            float gMag = GetEffectiveGravityMagnitude();

            // Analytic quadratic-drag horizontal estimate
            float horizSpeed = (k > 0.0001f && dist > 0.01f)
                ? (Mathf.Exp(Mathf.Min(k * dist, 2.35f)) - 1f) / (k * targetTime)
                : (dist / targetTime);

            Vector3 vHoriz = dist > 0.001f ? (flatDelta / dist) * horizSpeed : Vector3.zero;
            vHoriz -= new Vector3(simWind.x, 0f, simWind.z) * 0.65f;

            // Analytic vertical estimate for target hang time relative to court floor height
            float vy = ((corkRadius - startLocal.y) + 0.5f * gMag * targetTime * targetTime) / targetTime;
            vy *= 1f + 0.18f * k * Mathf.Max(0f, vy) * targetTime * 0.5f;
            vy = Mathf.Clamp(vy, -3.5f, 20f);

            Vector3 vGuess = new Vector3(vHoriz.x, vy, vHoriz.z);

            const int totalIterations = 22;
            for (int iter = 0; iter < totalIterations; iter++)
            {
                float stepDt = iter < 16 ? 0.015f : SimSubStepDt;
                float simMaxTime = Mathf.Max(targetTime + 1.8f, 4.2f);

                SimulateTrajectory(
                    startPos,
                    vGuess,
                    simWind,
                    simMaxTime,
                    stepDt,
                    out Vector3 landPos,
                    out float landTime,
                    out float yAtNet,
                    out bool hitNet,
                    out bool didCrossNet,
                    out _);

                // Ensure the shot crosses the net cleanly before fitting horizontal landing
                if (crossesNet && (hitNet || !didCrossNet || yAtNet < requiredNetY))
                {
                    if (!didCrossNet && !hitNet)
                    {
                        // Fell short before reaching net plane: add horizontal drive + slight lift
                        Vector3 dirXZ = dist > 0.001f ? (flatDelta / dist) : Vector3.forward;
                        vGuess.x += dirXZ.x * 1.4f;
                        vGuess.z += dirXZ.z * 1.4f;
                        vGuess.y = Mathf.Clamp(vGuess.y + 0.75f, -2f, 20f);
                    }
                    else
                    {
                        float clearanceDeficit = hitNet
                            ? Mathf.Max(0.30f, requiredNetY - Mathf.Max(0f, yAtNet))
                            : (requiredNetY - yAtNet);
                        vGuess.y = Mathf.Clamp(vGuess.y + Mathf.Clamp(clearanceDeficit * 2.1f, 0.12f, 3.2f), -2f, 20f);
                    }
                    continue;
                }

                // Gently adjust vertical velocity in early iterations to match desired flight time
                if (iter < 12 && Mathf.Abs(landTime - targetTime) > 0.07f)
                {
                    float timeError = targetTime - landTime;
                    float vyAdjust = Mathf.Clamp(timeError * gMag * 0.40f, -1.4f, 1.4f);
                    if (vyAdjust < 0f && crossesNet && yAtNet < requiredNetY + 0.16f)
                    {
                        vyAdjust = 0f;
                    }
                    vGuess.y = Mathf.Clamp(vGuess.y + vyAdjust, -3.5f, 20f);
                }

                // Horizontal damped Newton/Jacobian correction under quadratic drag
                float errX = targetGroundPos.x - landPos.x;
                float errZ = targetGroundPos.z - landPos.z;
                float errMag = Mathf.Sqrt(errX * errX + errZ * errZ);

                if (errMag < 0.02f && (!crossesNet || (!hitNet && yAtNet >= requiredNetY - 0.02f)))
                {
                    if (iter >= 16)
                    {
                        break;
                    }
                }

                float vHorizMag = Mathf.Sqrt(vGuess.x * vGuess.x + vGuess.z * vGuess.z);
                float effectiveTime = Mathf.Max(0.25f, landTime);
                float dDistDv = Mathf.Max(0.18f, effectiveTime / (1f + k * vHorizMag * effectiveTime));
                float gain = iter < 14 ? 0.72f : 0.60f;

                vGuess.x += Mathf.Clamp((errX / dDistDv) * gain, -5.5f, 5.5f);
                vGuess.z += Mathf.Clamp((errZ / dDistDv) * gain, -5.5f, 5.5f);
            }

            return vGuess;
        }

        private void ApplyPlaceholderVisualScale()
        {
            if (placeholderVisual != null)
            {
                placeholderVisual.transform.localScale = Vector3.one * placeholderVisualScale;
            }
        }

        private void ConfigureFlightTrailVisual(bool isSmash)
        {
            if (flightTrail == null)
            {
                return;
            }

            flightTrail.time = trailDuration;
            flightTrail.minVertexDistance = trailMinVertexDistance;
            flightTrail.shadowCastingMode = ShadowCastingMode.Off;
            flightTrail.receiveShadows = false;
            flightTrail.numCornerVertices = 2;
            flightTrail.numCapVertices = 2;

            AnimationCurve widthCurve = new AnimationCurve(
                new Keyframe(0f, trailStartWidth),
                new Keyframe(0.35f, trailStartWidth * 0.58f),
                new Keyframe(1f, trailEndWidth)
            );
            flightTrail.widthCurve = widthCurve;
            flightTrail.widthMultiplier = 1f;

            Color headColor = isSmash ? smashTrailHeadColor : normalTrailHeadColor;
            Color midColor = Color.Lerp(headColor, trailTailColor, 0.45f);
            midColor.a = headColor.a * 0.55f;

            Gradient gradient = new Gradient();
            gradient.SetKeys(
                new[]
                {
                    new GradientColorKey(headColor, 0f),
                    new GradientColorKey(midColor, 0.55f),
                    new GradientColorKey(trailTailColor, 1f)
                },
                new[]
                {
                    new GradientAlphaKey(headColor.a, 0f),
                    new GradientAlphaKey(midColor.a, 0.55f),
                    new GradientAlphaKey(0f, 1f)
                }
            );
            flightTrail.colorGradient = gradient;

            if (runtimeTrailMaterial == null)
            {
                Shader unlitShader = Shader.Find("HDRP/Unlit");
                if (unlitShader == null)
                {
                    unlitShader = Shader.Find("Sprites/Default");
                }

                if (unlitShader != null)
                {
                    runtimeTrailMaterial = new Material(unlitShader)
                    {
                        name = "Mat_RuntimeShuttleTrail"
                    };
                    ConfigureHdrpUnlitTransparent(runtimeTrailMaterial, headColor);
                    flightTrail.sharedMaterial = runtimeTrailMaterial;
                }
            }
            else
            {
                ConfigureHdrpUnlitTransparent(runtimeTrailMaterial, headColor);
            }
        }

        private static void ConfigureHdrpUnlitTransparent(Material mat, Color color)
        {
            if (mat == null)
            {
                return;
            }

            if (mat.HasProperty("_SurfaceType"))
            {
                mat.SetFloat("_SurfaceType", 1f); // Transparent
            }
            if (mat.HasProperty("_BlendMode"))
            {
                mat.SetFloat("_BlendMode", 0f); // Alpha
            }
            if (mat.HasProperty("_AlphaCutoffEnable"))
            {
                mat.SetFloat("_AlphaCutoffEnable", 0f);
            }
            if (mat.HasProperty("_ZWrite"))
            {
                mat.SetFloat("_ZWrite", 0f);
            }
            if (mat.HasProperty("_UnlitColor"))
            {
                mat.SetColor("_UnlitColor", color);
            }
            if (mat.HasProperty("_BaseColor"))
            {
                mat.SetColor("_BaseColor", color);
            }
            if (mat.HasProperty("_Color"))
            {
                mat.SetColor("_Color", color);
            }
            if (mat.HasProperty("_EmissiveColor"))
            {
                mat.SetColor("_EmissiveColor", color * 0.45f);
            }
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)RenderQueue.Transparent;
        }

        private void EnsureGroundShadow()
        {
            if (groundShadowTransform != null)
            {
                return;
            }

            GameObject shadowGo = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            shadowGo.name = "ShuttleGroundShadow";
            Collider col = shadowGo.GetComponent<Collider>();
            if (col != null)
            {
                Destroy(col);
            }

            if (transform.parent != null)
            {
                shadowGo.transform.SetParent(transform.parent, true);
            }

            Renderer rend = shadowGo.GetComponent<Renderer>();
            if (rend != null)
            {
                rend.shadowCastingMode = ShadowCastingMode.Off;
                rend.receiveShadows = false;

                Shader shader = Shader.Find("HDRP/Unlit") ?? Shader.Find("Sprites/Default");
                if (shader != null)
                {
                    runtimeShadowMaterial = new Material(shader) { name = "Mat_RuntimeShuttleShadow" };
                    ConfigureHdrpUnlitTransparent(runtimeShadowMaterial, new Color(0.03f, 0.06f, 0.05f, 0.42f));
                    rend.sharedMaterial = runtimeShadowMaterial;
                }
            }

            groundShadowTransform = shadowGo.transform;
            groundShadowTransform.localScale = new Vector3(0.24f, 0.002f, 0.24f);
            shadowGo.SetActive(false);
        }

        private void UpdateGroundShadow()
        {
            if (!showGroundShadow)
            {
                if (groundShadowTransform != null && groundShadowTransform.gameObject.activeSelf)
                {
                    groundShadowTransform.gameObject.SetActive(false);
                }
                return;
            }

            if (groundShadowTransform == null)
            {
                EnsureGroundShadow();
            }

            bool visible = IsInFlight;
            if (groundShadowTransform.gameObject.activeSelf != visible)
            {
                groundShadowTransform.gameObject.SetActive(visible);
            }

            if (!visible)
            {
                return;
            }

            float floorY = CourtDimensions.CourtFloorY;
            Vector3 p = transform.position;
            groundShadowTransform.position = new Vector3(p.x, floorY + 0.009f, p.z);
            float heightFactor = Mathf.Clamp01((p.y - floorY) / 5.5f);
            float diameter = Mathf.Lerp(0.24f, 0.11f, heightFactor);
            groundShadowTransform.localScale = new Vector3(diameter, 0.002f, diameter);
        }

        private void UpdateVisualOrientation(Vector3 direction)
        {
            if (visualRoot == null || direction.sqrMagnitude < 0.0001f)
            {
                return;
            }

            Quaternion lookRot = Quaternion.LookRotation(direction.normalized, Vector3.up);
            visualRoot.rotation = lookRot * Quaternion.Euler(visualLocalEulerOffset);
        }
    }
}
