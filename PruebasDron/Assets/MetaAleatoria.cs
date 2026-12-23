using UnityEngine;

/// <summary>
/// Mueve la meta en pasos suaves de 0.5 m guardando la posicion/rendimiento anterior
/// y tomando decisiones hacia los rangos donde el dron rinde mejor (sin saltos bruscos).
/// </summary>
public class MetaAleatoria : MonoBehaviour
{
    [Header("Rejilla de Movimiento Suave")]
    [Tooltip("Paso fijo en metros en cada cambio (nunca salta mas de 1 paso por eje)")]
    public float step = 0.5f;

    [Header("Limites alrededor de la salida del dron (m)")]
    [Tooltip("Limite horizontal maximo en X y Z desde el dron")]
    public float rangeXZ = 3f;
    [Tooltip("Altura minima sobre el dron (dron a 0.5 m -> 1.0 = 1.5 m del suelo)")]
    public float minHeight = 1f;
    [Tooltip("Altura maxima sobre el dron (dron a 0.5 m -> 4.5 = 5.0 m del suelo)")]
    public float maxHeight = 4.5f;
    [Tooltip("Distancia minima al punto de salida del dron")]
    public float minDistance = 1f;

    [Header("Adaptacion a Rangos Favorables")]
    [Tooltip("Fallos seguidos antes de acercar el centro favorable 0.5 m hacia la zona facil inicial")]
    public int failsBeforePullBack = 3;
    [Range(0f, 1f)]
    [Tooltip("Probabilidad de explorar un paso de 0.5 m alrededor del mejor punto conocido")]
    public float exploreStepChance = 0.85f;

    [Header("Estado Guardado (Visible en Inspector)")]
    [SerializeField] private Vector3 initialFavorableOffset = new Vector3(0f, 2.5f, 0f);
    [SerializeField] private Vector3 favorableOffset;
    [SerializeField] private Vector3 previousOffset;
    [SerializeField] private Vector3 currentOffset;
    [SerializeField] private float previousScore;
    [SerializeField] private float bestScore;
    [SerializeField] private int consecutiveFails;

    private bool initialized;

    /// <summary>Inicializa tomando como zona facil inicial la posicion original de la meta en escena.</summary>
    public void InitFromOrigin(Vector3 droneOrigin)
    {
        if (initialized) return;
        Vector3 rawOffset = transform.position - droneOrigin;
        // Si la meta en escena tiene una posicion razonable sobre el dron, la usamos como punto base favorable
        if (rawOffset.y >= 0.5f && rawOffset.magnitude <= rangeXZ * 2f + maxHeight)
            initialFavorableOffset = SnapAndClamp(rawOffset);
        else
            initialFavorableOffset = SnapAndClamp(new Vector3(0f, 2.5f, 0f));

        favorableOffset = initialFavorableOffset;
        previousOffset = favorableOffset;
        currentOffset = favorableOffset;
        previousScore = 0f;
        bestScore = 0f;
        consecutiveFails = 0;
        initialized = true;
    }

    /// <summary>
    /// Registra que tal le fue al dron en la posicion actual para compararla con la anterior
    /// y decidir si consolidar este rango como favorable o regresar al anterior.
    /// </summary>
    public void ReportResult(bool reachedMeta, float startDistance, float closestDistance)
    {
        // Progreso normalizado [0..1]: cuanto porcentaje del camino logro recorrer hacia esta meta
        float progressRatio = startDistance > 1e-3f
            ? Mathf.Clamp01((startDistance - closestDistance) / startDistance)
            : 0f;

        // Puntuacion: llegar a la meta vale > 1.0; no llegar vale [0..1] segun cuanto se acerco
        float score = reachedMeta ? 1.5f : progressRatio;

        if (reachedMeta || score >= previousScore)
        {
            // Este rango le fue igual o mejor que el anterior: se guarda como nueva referencia favorable
            favorableOffset = currentOffset;
            if (score > bestScore) bestScore = score;
            if (reachedMeta) consecutiveFails = 0;
            else consecutiveFails = Mathf.Max(0, consecutiveFails - 1);
        }
        else
        {
            // Le fue peor que en la posicion anterior: descartamos este desvio y contamos fallo
            consecutiveFails++;
            if (consecutiveFails >= failsBeforePullBack)
            {
                // Acerca suavemente (1 paso de 0.5 m) el centro favorable de vuelta a la zona facil inicial
                favorableOffset = StepTowards(favorableOffset, initialFavorableOffset);
                consecutiveFails = 0;
            }
        }

        previousOffset = currentOffset;
        previousScore = score;
    }

    /// <summary>
    /// Coloca la siguiente meta dando como maximo 1 paso de +-0.5 m desde el rango favorable
    /// (evita saltos bruscos de una punta a otra como pasar de 12,10 a 4,4,2).
    /// </summary>
    public Vector3 Respawn(Vector3 origin)
    {
        if (!initialized) InitFromOrigin(origin);

        Vector3 candidate = favorableOffset;

        if (Random.value <= exploreStepChance)
        {
            for (int tries = 0; tries < 15; tries++)
            {
                // Solo cambia -1, 0 o +1 escalon de 0.5 m respecto al punto favorable guardado
                Vector3 delta = new Vector3(
                    Random.Range(-1, 2) * step,
                    Random.Range(-1, 2) * step,
                    Random.Range(-1, 2) * step);

                if (delta.sqrMagnitude < 1e-4f) continue;

                Vector3 test = SnapAndClamp(favorableOffset + delta);
                if (test.magnitude >= minDistance)
                {
                    candidate = test;
                    break;
                }
            }
        }

        currentOffset = candidate;
        transform.position = origin + currentOffset;
        return transform.position;
    }

    /// <summary>
    /// Coloca la siguiente meta alejada al menos minDistFromDrone metros de la posicion actual del dron,
    /// dejando holgura real para spawnear una pared obstaculo entre ambos.
    /// </summary>
    public Vector3 RespawnFarFrom(Vector3 origin, Vector3 dronePos, float minDistFromDrone)
    {
        if (!initialized) InitFromOrigin(origin);

        float xzLimit = Mathf.Max(rangeXZ, 6.5f);
        float yMax = Mathf.Max(maxHeight, 5.5f);
        Vector3 bestPos = origin + favorableOffset;
        Vector3 bestOff = favorableOffset;
        float bestDist = Vector3.Distance(dronePos, bestPos);

        for (int tries = 0; tries < 30; tries++)
        {
            float rx = Mathf.Round(Random.Range(-xzLimit, xzLimit) / step) * step;
            float ry = Mathf.Round(Random.Range(minHeight, yMax) / step) * step;
            float rz = Mathf.Round(Random.Range(-xzLimit, xzLimit) / step) * step;
            Vector3 off = new Vector3(rx, ry, rz);
            if (off.magnitude < minDistance) continue;

            Vector3 worldPos = origin + off;
            float d = Vector3.Distance(dronePos, worldPos);
            if (d >= minDistFromDrone)
            {
                currentOffset = off;
                favorableOffset = off;
                transform.position = worldPos;
                return worldPos;
            }
            if (d > bestDist)
            {
                bestDist = d;
                bestPos = worldPos;
                bestOff = off;
            }
        }

        currentOffset = bestOff;
        favorableOffset = bestOff;
        transform.position = bestPos;
        return bestPos;
    }

    private Vector3 StepTowards(Vector3 from, Vector3 to)
    {
        Vector3 diff = to - from;
        Vector3 stepVec = new Vector3(
            Mathf.Abs(diff.x) >= step * 0.5f ? Mathf.Sign(diff.x) * step : 0f,
            Mathf.Abs(diff.y) >= step * 0.5f ? Mathf.Sign(diff.y) * step : 0f,
            Mathf.Abs(diff.z) >= step * 0.5f ? Mathf.Sign(diff.z) * step : 0f);
        return SnapAndClamp(from + stepVec);
    }

    private Vector3 SnapAndClamp(Vector3 v)
    {
        float x = Mathf.Round(Mathf.Clamp(v.x, -rangeXZ, rangeXZ) / step) * step;
        float y = Mathf.Round(Mathf.Clamp(v.y, minHeight, maxHeight) / step) * step;
        float z = Mathf.Round(Mathf.Clamp(v.z, -rangeXZ, rangeXZ) / step) * step;
        Vector3 res = new Vector3(x, y, z);
        if (res.magnitude < minDistance)
            res.y = Mathf.Max(minHeight, Mathf.Ceil(minDistance / step) * step);
        return res;
    }
}
