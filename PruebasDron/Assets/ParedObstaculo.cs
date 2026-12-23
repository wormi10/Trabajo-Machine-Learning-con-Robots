using UnityEngine;

/// <summary>
/// Genera una pared obstáculo (vertical u horizontal) entre el dron y la meta,
/// garantizando un margen libre para que nunca aparezca chocando con el dron ni con la meta.
/// </summary>
[RequireComponent(typeof(BoxCollider))]
public class ParedObstaculo : MonoBehaviour
{
    public enum WallOrientationMode
    {
        Aleatoria,
        SoloVertical,
        SoloHorizontal
    }

    [Header("Tipo y Tamaño de Pared (metros)")]
    public WallOrientationMode orientationMode = WallOrientationMode.Aleatoria;
    public Vector3 verticalSize = new Vector3(2.2f, 2.2f, 0.15f);   // ancho, alto, grosor
    public Vector3 horizontalSize = new Vector3(2.2f, 0.15f, 2.2f); // ancho, grosor, fondo
    [Range(0.2f, 1.5f)]
    [Tooltip("Escala de ancho/alto de la pared (controlada por Curriculum)")]
    public float wallSizeScale = 1.0f;

    [Header("Seguridad al Spawnear")]
    [Tooltip("Distancia mínima dron-meta para activar la pared")]
    public float minDroneTargetDist = 5.5f;
    [Tooltip("Espacio libre mínimo (m) entre el dron y la pared al aparecer")]
    public float spawnClearance = 3.0f;
    [Tooltip("Espacio libre mínimo (m) entre la pared y la meta al aparecer")]
    public float targetClearance = 1.5f;
    [Tooltip("Diferencia mínima de altura (m) para permitir pared horizontal")]
    public float minHeightDiffForHorizontal = 0.9f;
    [Tooltip("Altura mínima del borde inferior de la pared respecto al suelo (Y=0)")]
    public float minFloorY = 0.05f;
    [Range(0f, 1f)]
    [Tooltip("Probabilidad de activar la pared en cada meta (útil para Curriculum)")]
    public float wallSpawnProbability = 1.0f;

    private BoxCollider boxCol;
    private Renderer rend;

    public bool IsActive { get; private set; }

    void Awake()
    {
        boxCol = GetComponent<BoxCollider>();
        rend = GetComponent<Renderer>();
        boxCol.isTrigger = false;
    }

    /// <summary>
    /// Coloca la pared entre dronePos y targetPos sin tocar ninguno de los dos.
    /// </summary>
    public void RespawnBetween(Vector3 dronePos, Vector3 targetPos, float droneRadius)
    {
        if (boxCol == null) boxCol = GetComponent<BoxCollider>();
        if (rend == null) rend = GetComponent<Renderer>();

        Vector3 diff = targetPos - dronePos;
        float dist = diff.magnitude;

        if (wallSpawnProbability <= 0f || Random.value > wallSpawnProbability || dist < minDroneTargetDist)
        {
            SetWallActive(false);
            return;
        }

        // Elegir vertical u horizontal de forma geométricamente coherente:
        // - Si la meta está principalmente encima/debajo (|diff.y| >= 0.85 * distXZ), usar pared horizontal
        // - Si está principalmente a un lado, usar pared vertical
        float flatDist = new Vector2(diff.x, diff.z).magnitude;
        bool useHorizontal = false;
        if (orientationMode == WallOrientationMode.SoloHorizontal)
            useHorizontal = Mathf.Abs(diff.y) >= minHeightDiffForHorizontal;
        else if (orientationMode == WallOrientationMode.Aleatoria)
            useHorizontal = (Mathf.Abs(diff.y) >= minHeightDiffForHorizontal) && (Mathf.Abs(diff.y) >= flatDist * 0.85f);

        float s = Mathf.Clamp(wallSizeScale, 0.2f, 1.5f);
        Vector3 chosenSize = useHorizontal
            ? new Vector3(horizontalSize.x * s, horizontalSize.y, horizontalSize.z * s)
            : new Vector3(verticalSize.x * s, verticalSize.y * s, verticalSize.z);
        float halfThickness = (useHorizontal ? chosenSize.y : chosenSize.z) * 0.5f;
        float minFromDrone = droneRadius + halfThickness + spawnClearance;
        float minFromTarget = halfThickness + targetClearance;

        // Si no cabe respetando el espacio minimo al dron (>=3m) y a la meta (>=1.5m), desactivamos la pared
        if (dist < minFromDrone + minFromTarget)
        {
            SetWallActive(false);
            return;
        }

        float tMin = minFromDrone / dist;
        float tMax = 1f - (minFromTarget / dist);
        float t = Random.Range(tMin, tMax);
        Vector3 mid = Vector3.Lerp(dronePos, targetPos, t);

        if (useHorizontal)
        {
            transform.localScale = chosenSize;
            transform.rotation = Quaternion.identity;
            mid.y = Mathf.Max(mid.y, minFloorY + chosenSize.y * 0.5f);
            transform.position = mid;
        }
        else
        {
            transform.localScale = chosenSize;
            Vector3 flatDir = new Vector3(diff.x, 0f, diff.z);
            if (flatDir.sqrMagnitude < 1e-4f) flatDir = Vector3.forward;
            transform.rotation = Quaternion.LookRotation(flatDir.normalized, Vector3.up);
            mid.y = Mathf.Max(mid.y, minFloorY + chosenSize.y * 0.5f);
            transform.position = mid;
        }

        // Activar collider ANTES de SyncTransforms/ClosestPoint:
        // en Unity PhysX, ClosestPoint() sobre un collider desactivado devuelve el propio punto (dist = 0).
        boxCol.enabled = true;
        Physics.SyncTransforms();
        float distToDrone = Vector3.Distance(dronePos, boxCol.ClosestPoint(dronePos));
        float distToTarget = Vector3.Distance(targetPos, boxCol.ClosestPoint(targetPos));

        if (distToDrone < droneRadius + spawnClearance || distToTarget < targetClearance * 0.8f)
        {
            // Reintentar con tamaño más compacto (65%) antes de rendirse y ocultarla
            Vector3 compactSize = useHorizontal
                ? new Vector3(chosenSize.x * 0.65f, chosenSize.y, chosenSize.z * 0.65f)
                : new Vector3(chosenSize.x * 0.65f, chosenSize.y * 0.65f, chosenSize.z);
            transform.localScale = compactSize;
            Physics.SyncTransforms();
            distToDrone = Vector3.Distance(dronePos, boxCol.ClosestPoint(dronePos));
            distToTarget = Vector3.Distance(targetPos, boxCol.ClosestPoint(targetPos));

            if (distToDrone < droneRadius + spawnClearance || distToTarget < targetClearance * 0.7f)
            {
                SetWallActive(false);
                return;
            }
        }

        SetWallActive(true);
    }

    /// <summary>
    /// Devuelve el espacio libre real (en metros) entre el borde del dron y la pared.
    /// </summary>
    public float GetClearance(Vector3 dronePos, float droneRadius)
    {
        if (!IsActive || boxCol == null || !boxCol.enabled) return float.MaxValue;
        Vector3 closest = boxCol.ClosestPoint(dronePos);
        return Vector3.Distance(dronePos, closest) - droneRadius;
    }

    private void SetWallActive(bool active)
    {
        IsActive = active;
        if (boxCol != null) boxCol.enabled = active;
        if (rend != null) rend.enabled = active;
    }
}
