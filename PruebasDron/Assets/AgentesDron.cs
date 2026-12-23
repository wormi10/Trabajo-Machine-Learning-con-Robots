using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Sensors;

/// <summary>
/// Dron que vuela hasta una meta 3D aleatoria y se queda quieto en ella.
/// Recompensas simplificadas: solo distancia + datos de IMU (inclinacion y giroscopio).
/// Guarda al cerrar cada prueba un CSV comparativo de pesos y rendimiento por zonas.
/// Observaciones (13): meta local (3) + velocidad local (3) + giroscopio (3) + gravedad local (3) + distancia (1).
/// </summary>
[RequireComponent(typeof(Rigidbody))]
public class DroneAgent : Agent
{
    private const int MOTOR_COUNT = 4;
    private const int TOF_RAY_COUNT = 14; // 6 cardinales + 8 diagonales 3D (sensor ToF multizona)
    private const int OBS_SIZE = 13 + TOF_RAY_COUNT; // 27 observaciones totales
    private const int RECENT_WINDOW = 128; // ventana final (~2 rondas de flota 8x8) para comparar como termina cada prueba

    // 14 direcciones fijas del array ToF 3D en el marco local del dron
    private static readonly Vector3[] TOF_DIRS =
    {
        Vector3.forward, Vector3.back, Vector3.right, Vector3.left, Vector3.up, Vector3.down,
        new Vector3( 1f,  1f,  1f).normalized,
        new Vector3(-1f,  1f,  1f).normalized,
        new Vector3( 1f, -1f,  1f).normalized,
        new Vector3(-1f, -1f,  1f).normalized,
        new Vector3( 1f,  1f, -1f).normalized,
        new Vector3(-1f,  1f, -1f).normalized,
        new Vector3( 1f, -1f, -1f).normalized,
        new Vector3(-1f, -1f, -1f).normalized
    };

    [Header("Referencias")]
    public Transform target;              // la meta (se le anade MetaAleatoria si no lo tiene)
    public Transform[] motors;            // solo se usan si useSyntheticMotors = false
    public ParedObstaculo wallObstacle;   // pared obstaculo asignada a este dron (opcional)

    [Header("Sensor ToF 3D y Margen de Seguridad")]
    [Tooltip("Capa de las paredes para que el sensor ToF solo detecte obstaculos")]
    public LayerMask wallLayerMask;
    [Tooltip("Alcance maximo del sensor ToF en metros (ej. VL53L1X/VL53L5CX = 4 m)")]
    public float tofMaxRange = 4.0f;
    [Tooltip("Radio del haz (m) para imitar el cono FoV de un ToF real")]
    public float tofBeamRadius = 0.04f;
    [Tooltip("Radio fisico aproximado del dron desde su centro hasta las helices (m)")]
    public float droneRadius = 0.38f;
    [Tooltip("Margen de seguridad minimo a respetar respecto a la pared (0.20 = 20 cm)")]
    public float safeMargin = 0.20f;
    [Tooltip("Zona de aviso suave (m) antes del margen de 20 cm para no pegarse a la pared")]
    public float warningMargin = 0.45f;
    [Tooltip("Penalizacion por paso al invadir el margen de 20 cm")]
    public float safetyPenaltyWeight = 0.08f;
    [Tooltip("Premio extra al llegar a la meta habiendo respetado siempre los 20 cm")]
    public float safetyBonusReward = 1.5f;

    [Header("Fisica")]
    public float thrustMultiplier = 2f;
    public bool useYawPhysics = true;
    public float yawTorqueCoefficient = 0.05f;

    [Header("Motores sinteticos")]
    [Tooltip("Genera 4 puntos de empuje en las esquinas, en metros reales, ignorando los hijos del FBX")]
    public bool useSyntheticMotors = true;
    [Tooltip("Metros desde el centro hasta cada motor en X y en Z")]
    public float armLength = 0.3f;

    [Header("Meta")]
    public bool randomizeTarget = true;
    [Tooltip("Metas que hay que alcanzar antes de terminar el episodio")]
    public int metasPerEpisode = 1;
    [Tooltip("Distancia minima (m) entre el dron y la nueva meta cuando hay pared activa")]
    public float minTargetDistWithWall = 6.5f;
    [Tooltip("Radio (m) en el que se considera que el dron esta fisicamente en la meta")]
    public float reachRadius = 0.18f;
    [Tooltip("Velocidad maxima (m/s) para contar como quieto en la meta")]
    public float reachMaxSpeed = 0.30f;
    [Tooltip("Pasos seguidos quieto en la meta para darla por conseguida (40 = 0.8 s)")]
    public int holdSteps = 40;

    [Header("Episodio")]
    public int maxEpisodeSteps = 1500;
    [Tooltip("Pasos maximos para alcanzar cada meta (500 = 10 s a 50 Hz); si no llega, penaliza y reinicia")]
    public int maxStepsPerGoal = 500;
    public float maxTiltDegrees = 80f;
    [Tooltip("Si el dron se aleja mas que esto de la meta, el episodio termina como fallo")]
    public float maxTargetDistance = 18f;
    [Tooltip("Activalo al probar el modelo para volar continuo sin reiniciar episodio")]
    public bool continuousTestMode = false;

    [Header("Recompensas (distancia + IMU + velocidad + seguridad)")]
    [Tooltip("Distancia: + por cada metro que se acerca, - por cada metro que se aleja")]
    public float distanceWeight = 0.80f;
    [Tooltip("IMU orientacion: - inclinacion (rad) por paso")]
    public float tiltWeight = 0.008f;
    [Tooltip("IMU giroscopio: - velocidad angular (rad/s) por paso")]
    public float angularVelocityWeight = 0.010f;
    [Tooltip("Velocidad de crucero maxima recomendada (m/s); por encima penaliza para evitar acelerones y choques")]
    public float maxCruiseSpeed = 2.5f;
    [Tooltip("Penalizacion por m/s por encima de la velocidad segura (y rampa de frenado cerca de la meta)")]
    public float speedPenaltyWeight = 0.025f;
    [Tooltip("Premio al quedarse quieto en el centro fisico de la meta")]
    public float successReward = 4.0f;
    [Tooltip("Castigo al chocar, volcar o alejarse")]
    public float failReward = -3.0f;
    [Tooltip("Castigo al agotarse el tiempo sin llegar a la meta (evita que quedarse flotando adultere el estudio)")]
    public float timeoutPenalty = -2.0f;
    [Tooltip("Ancho libre (m) desde la linea recta dron->meta para esquivar la pared sin castigo")]
    public float maxFreeDetour = 2.2f;
    [Tooltip("Penalizacion por metro excedido fuera del pasillo de esquiva (evita rodeos enormes)")]
    public float detourPenaltyWeight = 0.015f;
    [Tooltip("Pequena penalizacion por paso para evitar que se quede flotando sin ir a la meta")]
    public float stepTimePenalty = 0.001f;
    [Tooltip("Premio no-farmeable por cada nuevo paso record frenando dentro del centro de la meta")]
    public float holdStepReward = 0.025f;

    // ==================== REGISTRO COMPARATIVO ENTRE PRUEBAS ====================
    private struct ZoneStats
    {
        public int tries;
        public int successes;
        public float sumBestDist;
    }

    private static int totalEpisodes;
    private static int recentIdx;
    private static readonly bool[] recentSuccess = new bool[RECENT_WINDOW];
    private static readonly float[] recentBestDist = new float[RECENT_WINDOW];
    private static readonly float[] recentReward = new float[RECENT_WINDOW];
    private static readonly float[] recentAvgTilt = new float[RECENT_WINDOW];
    private static readonly Dictionary<string, ZoneStats> zoneTable = new Dictionary<string, ZoneStats>();
    private static float lastDistW, lastTiltW, lastAngW, lastSuccR;
    private static bool summarySaved;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetRunStats()
    {
        totalEpisodes = 0;
        recentIdx = 0;
        Array.Clear(recentSuccess, 0, RECENT_WINDOW);
        Array.Clear(recentBestDist, 0, RECENT_WINDOW);
        Array.Clear(recentReward, 0, RECENT_WINDOW);
        Array.Clear(recentAvgTilt, 0, RECENT_WINDOW);
        zoneTable.Clear();
        summarySaved = false;
    }

    Rigidbody rb;
    MetaAleatoria meta;
    Vector3 startPos;
    Vector3 startComPos;
    Vector3 goalStartPos;
    Quaternion startRot;
    Vector3 fixedTargetPos;
    float maxThrustPerMotor;
    float initialTargetDistance;
    float prevDistance;
    float bestDistanceInEpisode;
    float episodeTiltSum;
    float[] spinDir;
    Vector3[] motorOffsets;   // offsets locales en metros, sin escala (solo motores sinteticos)
    int holdCounter;
    int bestHoldInGoal;
    int episodeSteps;
    int stepsInCurrentGoal;
    int metasReached;
    bool collided;
    bool respectedMarginInGoal;
    readonly float[] lastTofDistances = new float[TOF_RAY_COUNT];

    protected override void Awake()
    {
        var bp = GetComponent<Unity.MLAgents.Policies.BehaviorParameters>();
        if (bp != null)
        {
            bp.BrainParameters.VectorObservationSize = OBS_SIZE;
            bp.BrainParameters.ActionSpec = ActionSpec.MakeContinuous(MOTOR_COUNT);
        }
        base.Awake();
    }

    public override void Initialize()
    {
        rb = GetComponent<Rigidbody>();
        startPos = transform.position;
        startRot = transform.rotation;
        fixedTargetPos = target.position;

        meta = target.GetComponent<MetaAleatoria>();
        if (meta == null) meta = target.gameObject.AddComponent<MetaAleatoria>();

        if (useSyntheticMotors)
        {
            // Rigidbody.centerOfMass en PhysX ya va en metros reales (no aplica localScale automaticamente),
            // mientras que BoxCollider.center esta en espacio local escalado (0.1 del FBX).
            var box = GetComponent<BoxCollider>();
            rb.centerOfMass = Vector3.Scale(box.center, transform.lossyScale);
            startComPos = transform.TransformPoint(box.center);

            // Orden alrededor del centro: (+x,+z) -> (-x,+z) -> (-x,-z) -> (+x,-z)
            motorOffsets = new[]
            {
                new Vector3( armLength, 0f,  armLength),
                new Vector3(-armLength, 0f,  armLength),
                new Vector3(-armLength, 0f, -armLength),
                new Vector3( armLength, 0f, -armLength)
            };
            spinDir = new float[] { 1f, -1f, 1f, -1f };   // diagonales con el mismo giro
        }
        else
        {
            if (motors == null || motors.Length != MOTOR_COUNT)
            {
                Debug.LogError($"[DroneAgent] Con useSyntheticMotors = false hacen falta exactamente {MOTOR_COUNT} motores asignados.");
                return;
            }

            Vector3 motorCenterLocal = Vector3.zero;
            for (int i = 0; i < MOTOR_COUNT; i++)
                motorCenterLocal += transform.InverseTransformPoint(motors[i].position);
            motorCenterLocal /= MOTOR_COUNT;
            rb.centerOfMass = Vector3.Scale(new Vector3(motorCenterLocal.x, 0f, motorCenterLocal.z), transform.lossyScale)
                              + new Vector3(0f, rb.centerOfMass.y, 0f);
            startComPos = startPos;

            ComputeSpinDirections();
        }

        float hoverThrustPerMotor = rb.mass * Physics.gravity.magnitude / MOTOR_COUNT;
        maxThrustPerMotor = hoverThrustPerMotor * thrustMultiplier;

        meta.InitFromOrigin(startComPos);
    }

    Vector3 DronePos() => useSyntheticMotors && rb != null ? rb.worldCenterOfMass : transform.position;

    Vector3 MotorPos(int i)
    {
        if (!useSyntheticMotors) return motors[i].position;
        // TransformDirection ignora la escala (0.1 del FBX): el offset queda en metros reales.
        return rb.worldCenterOfMass + transform.TransformDirection(motorOffsets[i]);
    }

    void ComputeSpinDirections()
    {
        int n = motors.Length;
        Vector3[] lp = new Vector3[n];
        Vector3 c = Vector3.zero;
        for (int i = 0; i < n; i++)
        {
            lp[i] = transform.InverseTransformPoint(motors[i].position);
            c += lp[i];
        }
        c /= n;

        float[] angles = new float[n];
        int[] idx = new int[n];
        for (int i = 0; i < n; i++)
        {
            angles[i] = Mathf.Atan2(lp[i].z - c.z, lp[i].x - c.x);
            idx[i] = i;
        }
        Array.Sort(angles, idx);

        spinDir = new float[n];
        for (int k = 0; k < n; k++)
            spinDir[idx[k]] = (k % 2 == 0) ? 1f : -1f;
    }

    void PlaceTarget()
    {
        if (randomizeTarget)
        {
            bool expectWall = wallObstacle != null && wallObstacle.wallSpawnProbability > 0f;
            if (expectWall)
                meta.RespawnFarFrom(startComPos, DronePos(), minTargetDistWithWall);
            else
                meta.Respawn(startComPos);
        }
        else target.position = fixedTargetPos;

        if (wallObstacle != null)
            wallObstacle.RespawnBetween(DronePos(), target.position, droneRadius);

        goalStartPos = DronePos();
        initialTargetDistance = Vector3.Distance(goalStartPos, target.position);
        prevDistance = initialTargetDistance;
        bestDistanceInEpisode = initialTargetDistance;
        holdCounter = 0;
        bestHoldInGoal = 0;
        stepsInCurrentGoal = 0;
        respectedMarginInGoal = true;
    }

    public override void OnEpisodeBegin()
    {
        var p = Academy.Instance.EnvironmentParameters;
        distanceWeight        = p.GetWithDefault("distance_weight", distanceWeight);
        tiltWeight            = p.GetWithDefault("tilt_weight", tiltWeight);
        angularVelocityWeight = p.GetWithDefault("angular_velocity_weight", angularVelocityWeight);
        successReward         = p.GetWithDefault("success_reward", successReward);
        safetyPenaltyWeight   = p.GetWithDefault("safety_penalty_weight", safetyPenaltyWeight);
        safetyBonusReward     = p.GetWithDefault("safety_bonus_reward", safetyBonusReward);
        detourPenaltyWeight   = p.GetWithDefault("detour_penalty_weight", detourPenaltyWeight);
        maxFreeDetour         = p.GetWithDefault("max_free_detour", maxFreeDetour);
        stepTimePenalty       = p.GetWithDefault("step_time_penalty", stepTimePenalty);
        minTargetDistWithWall = p.GetWithDefault("min_target_dist_wall", minTargetDistWithWall);
        maxCruiseSpeed        = p.GetWithDefault("max_cruise_speed", maxCruiseSpeed);
        speedPenaltyWeight    = p.GetWithDefault("speed_penalty_weight", speedPenaltyWeight);
        failReward            = p.GetWithDefault("fail_reward", failReward);
        timeoutPenalty        = p.GetWithDefault("timeout_penalty", timeoutPenalty);
        metasPerEpisode       = Mathf.Max(1, Mathf.RoundToInt(p.GetWithDefault("metas_per_episode", metasPerEpisode)));

        if (wallObstacle != null)
        {
            wallObstacle.wallSpawnProbability = Mathf.Clamp01(p.GetWithDefault("wall_spawn_prob", wallObstacle.wallSpawnProbability));
            wallObstacle.wallSizeScale        = Mathf.Clamp(p.GetWithDefault("wall_scale", wallObstacle.wallSizeScale), 0.2f, 1.5f);
            wallObstacle.spawnClearance       = Mathf.Max(0.25f, p.GetWithDefault("wall_spawn_clearance", wallObstacle.spawnClearance));
        }

        lastDistW = distanceWeight;
        lastTiltW = tiltWeight;
        lastAngW  = angularVelocityWeight;
        lastSuccR = successReward;

        rb.linearVelocity = Vector3.zero;
        rb.angularVelocity = Vector3.zero;
        transform.SetPositionAndRotation(startPos, startRot);
        rb.position = startPos;
        rb.rotation = startRot;

        episodeSteps = 0;
        stepsInCurrentGoal = 0;
        bestHoldInGoal = 0;
        episodeTiltSum = 0f;
        metasReached = 0;
        collided = false;

        if (!continuousTestMode) PlaceTarget();
        else
        {
            goalStartPos = DronePos();
            initialTargetDistance = Vector3.Distance(goalStartPos, target.position);
            prevDistance = initialTargetDistance;
            bestDistanceInEpisode = initialTargetDistance;
        }
    }

    public override void CollectObservations(VectorSensor sensor)
    {
        Vector3 dronePos = DronePos();
        Vector3 toTarget = target.position - dronePos;

        sensor.AddObservation(transform.InverseTransformDirection(toTarget) / 5f);             // 3 meta en ejes del dron
        sensor.AddObservation(transform.InverseTransformDirection(rb.linearVelocity) / 5f);    // 3 velocidad
        sensor.AddObservation(transform.InverseTransformDirection(rb.angularVelocity));        // 3 IMU giroscopio
        sensor.AddObservation(transform.InverseTransformDirection(Vector3.up));                // 3 IMU gravedad
        sensor.AddObservation(toTarget.magnitude / 5f);                                        // 1 distancia

        // 14 lecturas del sensor ToF 3D (distancia libre normalizada [0..1] desde el borde del dron)
        for (int i = 0; i < TOF_RAY_COUNT; i++)
        {
            Vector3 worldDir = transform.TransformDirection(TOF_DIRS[i]);
            float dist = tofMaxRange;
            if (Physics.SphereCast(dronePos, tofBeamRadius, worldDir, out RaycastHit hit, tofMaxRange, wallLayerMask, QueryTriggerInteraction.Ignore))
                dist = Mathf.Max(0f, hit.distance - droneRadius);
            lastTofDistances[i] = dist;
            sensor.AddObservation(dist / tofMaxRange);
        }
    }

    public override void OnActionReceived(ActionBuffers actions)
    {
        var a = actions.ContinuousActions;
        float yawTorque = 0f;

        for (int i = 0; i < MOTOR_COUNT; i++)
        {
            float thrust = (Mathf.Clamp(a[i], -1f, 1f) + 1f) * 0.5f * maxThrustPerMotor;
            rb.AddForceAtPosition(transform.up * thrust, MotorPos(i));
            yawTorque += spinDir[i] * thrust * yawTorqueCoefficient;
        }

        if (useYawPhysics)
            rb.AddRelativeTorque(0f, yawTorque, 0f);

        ApplyRewards();
    }

    // ==================== RECOMPENSAS: DISTANCIA + IMU ====================
    void ApplyRewards()
    {
        episodeSteps++;
        stepsInCurrentGoal++;

        Vector3 dronePos = DronePos();
        float distance = Vector3.Distance(target.position, dronePos);
        if (distance < bestDistanceInEpisode) bestDistanceInEpisode = distance;

        float speed = rb.linearVelocity.magnitude;
        float tiltDeg = Vector3.Angle(transform.up, Vector3.up);       // IMU: orientacion
        float angVel = rb.angularVelocity.magnitude;                   // IMU: giroscopio
        episodeTiltSum += tiltDeg;

        // 1) Distancia (Potential-Based Shaping: castiga caer/alejarse y es neutro al rodear paredes)
        AddReward((prevDistance - distance) * distanceWeight);
        prevDistance = distance;

        // 2) IMU: mantenerse nivelado y sin oscilar
        AddReward(-(tiltDeg * Mathf.Deg2Rad) * tiltWeight);
        AddReward(-angVel * angularVelocityWeight);

        // 3) Control de velocidad: limite de crucero (2.5 m/s) + rampa suave de frenado al acercarse (<1.2 m)
        float allowedSpeed = distance < 1.2f
            ? Mathf.Lerp(reachMaxSpeed, maxCruiseSpeed, distance / 1.2f)
            : maxCruiseSpeed;
        if (speedPenaltyWeight > 0f && speed > allowedSpeed)
        {
            AddReward(-(speed - allowedSpeed) * speedPenaltyWeight);
        }

        var stats = Academy.Instance.StatsRecorder;

        // 4) Margen de seguridad de 20 cm respecto a la pared + zona de aviso suave (20-45 cm)
        if (wallObstacle != null && wallObstacle.IsActive)
        {
            float clearance = wallObstacle.GetClearance(dronePos, droneRadius);
            stats.Add("Drone/WallClearance", Mathf.Min(clearance, tofMaxRange));
            if (clearance < safeMargin)
            {
                respectedMarginInGoal = false;
                float invasion = Mathf.Clamp01((safeMargin - clearance) / safeMargin);
                AddReward(-invasion * safetyPenaltyWeight);
            }
            else if (warningMargin > safeMargin && clearance < warningMargin)
            {
                float softInvasion = Mathf.Clamp01((warningMargin - clearance) / (warningMargin - safeMargin));
                AddReward(-softInvasion * safetyPenaltyWeight * 0.20f);
            }
        }

        // 5) Penalizacion por desvio excesivo fuera del pasillo de esquiva + eficiencia temporal
        float lateralDetour = ComputeSegmentDistance(dronePos, goalStartPos, target.position);
        stats.Add("Drone/LateralDetour", lateralDetour);
        if (detourPenaltyWeight > 0f && lateralDetour > maxFreeDetour)
        {
            AddReward(-(lateralDetour - maxFreeDetour) * detourPenaltyWeight);
        }
        if (stepTimePenalty > 0f)
        {
            AddReward(-stepTimePenalty);
        }

        stats.Add("Drone/Distance", distance);
        stats.Add("Drone/BestDistance", bestDistanceInEpisode);
        stats.Add("Drone/Speed", speed);
        stats.Add("Drone/TiltDeg", tiltDeg);
        stats.Add("Drone/AngularVelocity", angVel);

        // Meta conseguida: fisicamente en el centro (<= 0.18 m) y quieto durante holdSteps seguidos
        bool inside = distance <= reachRadius && speed <= reachMaxSpeed;
        if (inside)
        {
            holdCounter++;
            // Solo premia nuevos records de holdCounter en esta meta (imposible de farmear entrando/saliendo)
            if (holdStepReward > 0f && holdCounter > bestHoldInGoal)
            {
                bestHoldInGoal = holdCounter;
                float centering = 1f - Mathf.Clamp01(distance / Mathf.Max(0.01f, reachRadius));
                AddReward(holdStepReward * (0.4f + 0.6f * centering));
            }
        }
        else
        {
            holdCounter = 0;
        }

        if (!continuousTestMode && holdCounter >= holdSteps)
        {
            AddReward(successReward + (respectedMarginInGoal ? safetyBonusReward : 0f));
            metasReached++;
            stats.Add("Drone/MetaReached", 1f);
            stats.Add("Drone/CrashRate", 0f);
            stats.Add("Drone/TimeoutRate", 0f);
            stats.Add("Drone/SafeMarginKept", respectedMarginInGoal ? 1f : 0f);

            if (metasReached >= Mathf.Max(1, metasPerEpisode))
            {
                RecordEpisodeForComparison(true);
                EndEpisode();
                return;
            }
            if (randomizeTarget && meta != null)
                meta.ReportResult(true, initialTargetDistance, bestDistanceInEpisode);
            PlaceTarget();   // siguiente meta sin reiniciar el dron
            return;
        }

        // Fallo grave: choque, vuelco o demasiado lejos
        if (collided || tiltDeg > maxTiltDegrees || distance > maxTargetDistance)
        {
            AddReward(failReward);
            stats.Add("Drone/MetaReached", 0f);
            stats.Add("Drone/CrashRate", 1f);
            stats.Add("Drone/TimeoutRate", 0f);
            RecordEpisodeForComparison(false);
            EndEpisode();
            return;
        }

        // Tiempo agotado sin llegar fisicamente a la meta: castigo real + fin de episodio
        // (evita que quedarse flotando cerca de la meta parezca "buen entrenamiento")
        bool goalTimedOut = maxStepsPerGoal > 0 && stepsInCurrentGoal >= maxStepsPerGoal;
        bool episodeTimedOut = maxEpisodeSteps > 0 && episodeSteps >= maxEpisodeSteps;
        if (!continuousTestMode && (goalTimedOut || episodeTimedOut))
        {
            AddReward(timeoutPenalty);
            stats.Add("Drone/MetaReached", 0f);
            stats.Add("Drone/CrashRate", 0f);
            stats.Add("Drone/TimeoutRate", 1f);
            RecordEpisodeForComparison(false);
            EndEpisode();
        }
    }

    private static float ComputeSegmentDistance(Vector3 p, Vector3 a, Vector3 b)
    {
        Vector3 ab = b - a;
        float lenSq = ab.sqrMagnitude;
        if (lenSq < 1e-5f) return Vector3.Distance(p, b);
        float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / lenSq);
        return Vector3.Distance(p, a + ab * t);
    }

    private string ClassifyTargetZone()
    {
        Vector3 rel = target.position - startPos;
        string vertical = rel.y < 2.5f ? "Baja(1-2m)" : "Alta(2.5-4.5m)";
        string fb = rel.z >= 0f ? "Frente(+Z)" : "Atras(-Z)";
        string lr = rel.x >= 0f ? "Der(+X)" : "Izq(-X)";
        return $"{vertical}_{fb}_{lr}";
    }

    private void RecordEpisodeForComparison(bool success)
    {
        if (randomizeTarget && meta != null)
            meta.ReportResult(success, initialTargetDistance, bestDistanceInEpisode);

        recentSuccess[recentIdx] = success;
        recentBestDist[recentIdx] = bestDistanceInEpisode;
        recentReward[recentIdx] = GetCumulativeReward();
        recentAvgTilt[recentIdx] = episodeSteps > 0 ? episodeTiltSum / episodeSteps : 0f;
        recentIdx = (recentIdx + 1) % RECENT_WINDOW;
        totalEpisodes++;

        string zone = ClassifyTargetZone();
        zoneTable.TryGetValue(zone, out ZoneStats zs);
        zs.tries++;
        if (success) zs.successes++;
        zs.sumBestDist += bestDistanceInEpisode;
        zoneTable[zone] = zs;
    }

    void OnApplicationQuit()
    {
        if (summarySaved || continuousTestMode || totalEpisodes == 0) return;
        summarySaved = true;

        int n = Mathf.Min(totalEpisodes, RECENT_WINDOW);
        int succCount = 0;
        float sumBest = 0f, sumRew = 0f, sumTilt = 0f;
        for (int i = 0; i < n; i++)
        {
            if (recentSuccess[i]) succCount++;
            sumBest += recentBestDist[i];
            sumRew += recentReward[i];
            sumTilt += recentAvgTilt[i];
        }

        float finalSuccPct = 100f * succCount / n;
        float finalBestDist = sumBest / n;
        float finalReward = sumRew / n;
        float finalTilt = sumTilt / n;

        // Buscar mejor y peor zona 3D
        string bestZone = "-", worstZone = "-";
        float bestZoneScore = float.MinValue, worstZoneScore = float.MaxValue;
        foreach (var kv in zoneTable)
        {
            if (kv.Value.tries < 5) continue;
            float pct = 100f * kv.Value.successes / kv.Value.tries;
            // Si aun hay 0% exito en pruebas cortas, desempata por menor distancia minima media
            float score = pct - (kv.Value.sumBestDist / kv.Value.tries);
            if (score > bestZoneScore) { bestZoneScore = score; bestZone = $"{kv.Key}({pct:F0}%/{kv.Value.sumBestDist / kv.Value.tries:F2}m)"; }
            if (score < worstZoneScore) { worstZoneScore = score; worstZone = $"{kv.Key}({pct:F0}%/{kv.Value.sumBestDist / kv.Value.tries:F2}m)"; }
        }

        try
        {
            string dir = Environment.CurrentDirectory;
            string csvPath = Path.Combine(dir, "historial_pruebas.csv");
            if (!File.Exists(csvPath))
            {
                File.WriteAllText(csvPath,
                    "fecha,dist_w,tilt_w,ang_w,succ_r,episodios_totales,exito_final_pct,mejor_dist_media_m,tilt_medio_deg,reward_final_media,mejor_zona,peor_zona\n");
            }

            string row = string.Format(CultureInfo.InvariantCulture,
                "{0:yyyy-MM-dd HH:mm:ss},{1},{2},{3},{4},{5},{6:F2},{7:F3},{8:F2},{9:F3},{10},{11}\n",
                DateTime.Now, lastDistW, lastTiltW, lastAngW, lastSuccR,
                totalEpisodes, finalSuccPct, finalBestDist, finalTilt, finalReward, bestZone, worstZone);

            File.AppendAllText(csvPath, row);
            Debug.Log($"[DroneAgent] Resumen guardado en {csvPath} -> Exito final: {finalSuccPct:F1}%, MejorDist: {finalBestDist:F2}m, MejorZona: {bestZone}");
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[DroneAgent] No se pudo guardar historial_pruebas.csv: {e.Message}");
        }
    }

    void OnCollisionEnter(Collision collision)
    {
        // La meta es Trigger, asi que cualquier colision real (suelo, paredes) cuenta como choque.
        collided = true;
    }

    public override void Heuristic(in ActionBuffers actionsOut)
    {
        var a = actionsOut.ContinuousActions;
        float hover = (1f / thrustMultiplier) * 2f - 1f;
        float up = Input.GetKey(KeyCode.Space) ? 0.3f : (Input.GetKey(KeyCode.LeftShift) ? -0.3f : 0f);
        for (int i = 0; i < MOTOR_COUNT; i++) a[i] = Mathf.Clamp(hover + up, -1f, 1f);
    }

    void OnDrawGizmosSelected()
    {
        if (target != null)
        {
            Gizmos.color = Color.green;
            Gizmos.DrawWireSphere(target.position, reachRadius);
        }

        // Visualizar los 14 haces del sensor ToF 3D en Scene view
        Vector3 origin = Application.isPlaying && rb != null ? rb.worldCenterOfMass : transform.position;
        for (int i = 0; i < TOF_RAY_COUNT; i++)
        {
            Vector3 dir = transform.TransformDirection(TOF_DIRS[i]);
            float d = Application.isPlaying ? lastTofDistances[i] : 1.0f;
            Gizmos.color = d < safeMargin ? Color.red : (d < 1.0f ? Color.yellow : new Color(0f, 1f, 0.8f, 0.35f));
            Gizmos.DrawRay(origin, dir * Mathf.Min(d + droneRadius, tofMaxRange));
        }

        // Puntos de empuje (rojo) y centro de masas (amarillo).
        if (!useSyntheticMotors) return;
        var box = GetComponent<BoxCollider>();
        if (box == null) return;

        Vector3 com = Application.isPlaying && rb != null
            ? rb.worldCenterOfMass
            : transform.TransformPoint(box.center);

        Gizmos.color = Color.yellow;
        Gizmos.DrawSphere(com, 0.04f);

        Gizmos.color = Color.red;
        Vector3[] offsets =
        {
            new Vector3( armLength, 0f,  armLength),
            new Vector3(-armLength, 0f,  armLength),
            new Vector3(-armLength, 0f, -armLength),
            new Vector3( armLength, 0f, -armLength)
        };
        foreach (var o in offsets)
            Gizmos.DrawSphere(com + transform.TransformDirection(o), 0.03f);
    }
}
