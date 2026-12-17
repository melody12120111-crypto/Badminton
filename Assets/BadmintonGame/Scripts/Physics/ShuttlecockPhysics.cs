using System;
using UnityEngine;
using BadmintonGame.Environment;

namespace BadmintonGame.Physics
{
    /// <summary>
    /// Aerodynamic badminton shuttlecock physics with quadratic air drag, gravity,
    /// swept net/floor collision detection, and weather wind/air-density input hook.
    /// Visual model is decoupled under VisualRoot for easy 3D-scanned model replacement (Phase 3).
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    [RequireComponent(typeof(SphereCollider))]
    public class ShuttlecockPhysics : MonoBehaviour
    {
        [Header("Visual Separation (Phase 3 Ready)")]
        [Tooltip("Child transform holding the shuttlecock visual mesh. Rotated nose-first along velocity.")]
        [SerializeField] private Transform visualRoot;
        [Tooltip("Temporary primitive shuttlecock visual. Disable when replacing with 3D-scanned model.")]
        [SerializeField] private GameObject placeholderVisual;
        [SerializeField] private Vector3 visualLocalEulerOffset = Vector3.zero;

        [Header("Shuttlecock Physical Properties")]
        [SerializeField] private float shuttleMassKg = 0.005f;
        [SerializeField] private float dragCoefficient = 0.62f;
        [SerializeField] private float crossSectionAreaM2 = 0.0034f;
        [SerializeField] private float corkRadius = 0.025f;
        [SerializeField] private float netBounceDamping = 0.20f;
        [SerializeField] private float netTapeTrickleThreshold = 0.04f;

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
        private Vector3 previousFixedPos;
        private bool hasCrossedNetThisShot;

        public bool IsInFlight { get; private set; }
        public bool IsHeldForServe { get; private set; }
        public bool HitNetThisShot { get; private set; }
        public Vector3 CurrentVelocity => rb != null ? rb.linearVelocity : Vector3.zero;
        public ShuttlecockEnvironmentParams EnvironmentParams => environmentParams;
        public Transform VisualRoot => visualRoot;

        public event Action<Vector3> OnLanded;
        public event Action<Vector3> OnNetHit;

        private void Awake()
        {
            rb = GetComponent<Rigidbody>();
            corkCollider = GetComponent<SphereCollider>();
            flightTrail = GetComponentInChildren<TrailRenderer>();

            rb.mass = shuttleMassKg;
            rb.useGravity = false; // Handled manually with aerodynamic drag & weather params
            rb.linearDamping = 0f;
            rb.angularDamping = 0f;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            rb.interpolation = RigidbodyInterpolation.Interpolate;

            corkCollider.radius = corkRadius;
            corkCollider.isTrigger = true; // Floor & net handled by swept checks for exact high-speed accuracy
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

            if (!rb.isKinematic)
            {
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
            }
            rb.isKinematic = true;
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
            IsInFlight = true;
            IsHeldForServe = false;
            HitNetThisShot = false;
            hasCrossedNetThisShot = false;

            rb.isKinematic = false;
            transform.position = startPos;
            previousFixedPos = startPos;
            rb.linearVelocity = initialVelocity;

            if (flightTrail != null)
            {
                flightTrail.Clear();
                flightTrail.emitting = true;
            }

            UpdateVisualOrientation(initialVelocity);
        }

        public void LaunchFromCurrentPosition(Vector3 initialVelocity)
        {
            Launch(transform.position, initialVelocity);
        }

        public void StopShuttle()
        {
            IsInFlight = false;
            IsHeldForServe = false;
            if (!rb.isKinematic)
            {
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
            }
            rb.isKinematic = true;
            if (flightTrail != null)
            {
                flightTrail.emitting = false;
            }
        }

        private void FixedUpdate()
        {
            if (!IsInFlight || IsHeldForServe)
            {
                return;
            }

            float dt = Time.fixedDeltaTime;
            Vector3 pos = rb.position;
            Vector3 vel = rb.linearVelocity;

            // Sub-step integration (2 substeps) for cleaner quadratic drag at high smash speeds
            int subSteps = 2;
            float subDt = dt / subSteps;
            for (int i = 0; i < subSteps; i++)
            {
                Vector3 accel = ComputeAcceleration(vel);
                vel += accel * subDt;
                pos += vel * subDt;
            }

            // Swept Net Check (crossing Z = 0 plane)
            if (CheckSweptNetCollision(previousFixedPos, pos, ref pos, ref vel))
            {
                HitNetThisShot = true;
                OnNetHit?.Invoke(pos);
            }

            // Swept / Floor Landing Check
            if (pos.y <= corkRadius && vel.y <= 0.1f)
            {
                pos.y = corkRadius;
                rb.position = pos;
                transform.position = pos;
                StopShuttle();
                OnLanded?.Invoke(new Vector3(pos.x, 0f, pos.z));
                return;
            }

            rb.position = pos;
            rb.linearVelocity = vel;
            previousFixedPos = pos;

            Vector3 airRelVel = vel - environmentParams.windVelocityWorld;
            if (airRelVel.sqrMagnitude > 0.04f)
            {
                UpdateVisualOrientation(airRelVel);
            }
        }

        public Vector3 ComputeAcceleration(Vector3 velocity, bool includeWind = true)
        {
            Vector3 gravity = UnityEngine.Physics.gravity * environmentParams.rainGravityMultiplier;

            Vector3 relativeVel = includeWind ? (velocity - environmentParams.windVelocityWorld) : velocity;
            float speed = relativeVel.magnitude;
            if (speed < 0.0001f)
            {
                return gravity;
            }

            // F_drag = -0.5 * rho * Cd * A * |v_rel| * v_rel
            // a_drag = F_drag / m
            float k = (0.5f * environmentParams.airDensityKgPerM3 * dragCoefficient * crossSectionAreaM2 * environmentParams.humidityDragMultiplier) / Mathf.Max(0.001f, shuttleMassKg);
            Vector3 dragAccel = -k * speed * relativeVel;

            return gravity + dragAccel;
        }

        private bool CheckSweptNetCollision(Vector3 fromPos, Vector3 toPos, ref Vector3 correctedPos, ref Vector3 velocity)
        {
            bool crossedPlane = (fromPos.z < 0f && toPos.z >= 0f) || (fromPos.z > 0f && toPos.z <= 0f);
            if (!crossedPlane)
            {
                return false;
            }

            float dz = toPos.z - fromPos.z;
            if (Mathf.Abs(dz) < 0.00001f)
            {
                return false;
            }

            float t = Mathf.Clamp01(-fromPos.z / dz);
            Vector3 hitPoint = Vector3.Lerp(fromPos, toPos, t);

            if (Mathf.Abs(hitPoint.x) > CourtDimensions.HalfDoublesWidth + corkRadius)
            {
                return false;
            }

            float netTop = CourtDimensions.GetNetHeightAtX(hitPoint.x);
            if (hitPoint.y >= CourtDimensions.NetBottomHeight - corkRadius && hitPoint.y <= netTop + corkRadius)
            {
                // Slight net-tape clip forgiveness if shuttle is right at top edge with forward momentum
                if (hitPoint.y >= netTop - netTapeTrickleThreshold && velocity.y > -1.5f)
                {
                    velocity.x *= 0.65f;
                    velocity.z *= 0.42f;
                    velocity.y = Mathf.Max(velocity.y * 0.5f, 1.0f);
                    correctedPos = hitPoint + new Vector3(0f, 0.03f, Mathf.Sign(velocity.z) * (corkRadius + 0.02f));
                    hasCrossedNetThisShot = true;
                    return true;
                }

                // Bounce back from net mesh
                float pushSign = fromPos.z < 0f ? -1f : 1f;
                correctedPos = new Vector3(hitPoint.x, hitPoint.y, pushSign * (corkRadius + 0.02f));
                velocity = new Vector3(velocity.x * 0.35f, Mathf.Min(velocity.y * 0.2f, 0.5f), -velocity.z * netBounceDamping);
                return true;
            }

            hasCrossedNetThisShot = true;
            return false;
        }

        public bool HasCrossedNetThisShot => hasCrossedNetThisShot;

        /// <summary>
        /// Simulates shuttlecock trajectory with current aerodynamic drag and weather params
        /// to predict where it will land on the court.
        /// </summary>
        public Vector3 PredictLandingPosition(float maxTime = 4.0f, float timeStep = 0.02f)
        {
            Vector3 simPos = transform.position;
            Vector3 simVel = rb != null ? rb.linearVelocity : Vector3.zero;
            if (!IsInFlight)
            {
                return new Vector3(simPos.x, 0f, simPos.z);
            }

            int steps = Mathf.CeilToInt(maxTime / timeStep);
            for (int i = 0; i < steps; i++)
            {
                Vector3 nextVel = simVel + ComputeAcceleration(simVel) * timeStep;
                Vector3 nextPos = simPos + nextVel * timeStep;

                // Approximate net stop in prediction if clearly hitting below net top
                bool crossesNet = (simPos.z < 0f && nextPos.z >= 0f) || (simPos.z > 0f && nextPos.z <= 0f);
                if (crossesNet)
                {
                    float t = Mathf.Clamp01(-simPos.z / (nextPos.z - simPos.z));
                    Vector3 netHit = Vector3.Lerp(simPos, nextPos, t);
                    if (Mathf.Abs(netHit.x) <= CourtDimensions.HalfDoublesWidth &&
                        netHit.y >= CourtDimensions.NetBottomHeight &&
                        netHit.y <= CourtDimensions.GetNetHeightAtX(netHit.x))
                    {
                        nextVel.z = -nextVel.z * netBounceDamping;
                        nextVel.x *= 0.35f;
                        nextPos = new Vector3(netHit.x, netHit.y, Mathf.Sign(simPos.z) * 0.05f);
                    }
                }

                if (nextPos.y <= corkRadius)
                {
                    float frac = Mathf.Clamp01((simPos.y - corkRadius) / Mathf.Max(0.0001f, simPos.y - nextPos.y));
                    Vector3 land = Vector3.Lerp(simPos, nextPos, frac);
                    return new Vector3(land.x, 0f, land.z);
                }

                simPos = nextPos;
                simVel = nextVel;
            }

            return new Vector3(simPos.x, 0f, simPos.z);
        }

        /// <summary>
        /// Solves an initial launch velocity from startPos to reach targetGroundPos with a desired flight time.
        /// Ignores wind so real/mock outdoor wind genuinely deflects the shuttlecock trajectory.
        /// </summary>
        public Vector3 SolveLaunchVelocity(Vector3 startPos, Vector3 targetGroundPos, float desiredFlightTime, float minNetClearance = 1.65f)
        {
            Vector3 flatDelta = new Vector3(targetGroundPos.x - startPos.x, 0f, targetGroundPos.z - startPos.z);
            float t = Mathf.Clamp(desiredFlightTime, 0.35f, 2.5f);

            // Initial ballistic guess with drag compensation factor
            Vector3 g = UnityEngine.Physics.gravity * environmentParams.rainGravityMultiplier;
            float dragBoost = 1.55f;
            Vector3 vGuess = new Vector3(
                (flatDelta.x / t) * dragBoost,
                ((targetGroundPos.y + 0.05f - startPos.y) - 0.5f * g.y * t * t) / t + 1.2f,
                (flatDelta.z / t) * dragBoost
            );

            // Shooting refinement iterations against calm-air drag
            const float simDt = 0.03f;
            for (int iter = 0; iter < 8; iter++)
            {
                Vector3 simPos = startPos;
                Vector3 simVel = vGuess;
                Vector3 hitPoint = simPos;
                float minYAtNet = float.MaxValue;
                int maxSteps = Mathf.CeilToInt((t + 0.8f) / simDt);

                for (int s = 0; s < maxSteps; s++)
                {
                    Vector3 prev = simPos;
                    simVel += ComputeAcceleration(simVel, includeWind: false) * simDt;
                    simPos += simVel * simDt;

                    if ((prev.z < 0f && simPos.z >= 0f) || (prev.z > 0f && simPos.z <= 0f))
                    {
                        float fracNet = Mathf.Clamp01(-prev.z / (simPos.z - prev.z));
                        minYAtNet = Mathf.Lerp(prev.y, simPos.y, fracNet);
                    }

                    if (simPos.y <= corkRadius && s > 2)
                    {
                        hitPoint = simPos;
                        break;
                    }
                    hitPoint = simPos;
                }

                Vector3 error = targetGroundPos - hitPoint;
                vGuess.x += error.x * 1.15f / t;
                vGuess.z += error.z * 1.15f / t;
                vGuess.y += error.y * 0.55f / t;

                if (iter < 5 && minYAtNet < minNetClearance)
                {
                    vGuess.y += (minNetClearance - minYAtNet) * 1.25f;
                }
            }

            return vGuess;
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
