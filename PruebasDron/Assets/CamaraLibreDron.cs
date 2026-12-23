using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Control de cámara para la escena de pruebas del dron (compatible con Unity 6 Input System):
/// - WASD / Flechas: desplazarse
/// - Q / E (o Espacio / Ctrl): bajar / subir
/// - Shift izquierdo: velocidad rápida
/// - Clic derecho + ratón: rotar vista
/// - Rueda del ratón: acercar / alejar
/// - Tecla F: centrar vista en el dron
/// - Tecla C: alternar entre cámara libre y seguimiento automático del dron
/// </summary>
public class CamaraLibreDron : MonoBehaviour
{
    [Header("Referencia al Dron")]
    public Transform targetDrone;

    [Header("Velocidades")]
    public float moveSpeed = 8f;
    public float fastMultiplier = 2.5f;
    public float lookSensitivity = 0.22f;
    public float zoomSpeed = 0.02f;

    [Header("Seguimiento (Tecla C)")]
    public bool followDrone = false;
    public Vector3 followOffset = new Vector3(0f, 3.5f, -8f);
    public float followSmooth = 5f;

    private float yaw;
    private float pitch;

    void Start()
    {
        if (targetDrone == null)
        {
            var agent = FindFirstObjectByType<DroneAgent>();
            if (agent != null) targetDrone = agent.transform;
        }

        Vector3 angles = transform.eulerAngles;
        yaw = angles.y;
        pitch = angles.x > 180f ? angles.x - 360f : angles.x;
    }

    void Update()
    {
        var kb = Keyboard.current;
        var mouse = Mouse.current;

        if (kb != null)
        {
            if (kb.cKey.wasPressedThisFrame)
            {
                followDrone = !followDrone;
            }

            if (kb.fKey.wasPressedThisFrame && targetDrone != null)
            {
                CentrarEnDron();
            }
        }

        if (followDrone && targetDrone != null)
        {
            Vector3 desiredPos = targetDrone.position + followOffset;
            transform.position = Vector3.Lerp(transform.position, desiredPos, Time.deltaTime * followSmooth);
            transform.LookAt(targetDrone.position);
            Vector3 angles = transform.eulerAngles;
            yaw = angles.y;
            pitch = angles.x > 180f ? angles.x - 360f : angles.x;
            return;
        }

        // Rotación con clic derecho mantenido
        if (mouse != null && mouse.rightButton.isPressed)
        {
            Vector2 delta = mouse.delta.ReadValue();
            yaw += delta.x * lookSensitivity;
            pitch -= delta.y * lookSensitivity;
            pitch = Mathf.Clamp(pitch, -85f, 85f);
            transform.rotation = Quaternion.Euler(pitch, yaw, 0f);
        }

        // Zoom con rueda del ratón
        if (mouse != null)
        {
            float scroll = mouse.scroll.ReadValue().y;
            if (Mathf.Abs(scroll) > 0.01f)
            {
                transform.position += transform.forward * (scroll * zoomSpeed);
            }
        }

        // Movimiento con teclado (WASD / Flechas + Q/E + Shift)
        if (kb != null)
        {
            Vector3 dir = Vector3.zero;
            if (kb.wKey.isPressed || kb.upArrowKey.isPressed) dir += transform.forward;
            if (kb.sKey.isPressed || kb.downArrowKey.isPressed) dir -= transform.forward;
            if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) dir += transform.right;
            if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) dir -= transform.right;
            if (kb.eKey.isPressed || kb.spaceKey.isPressed) dir += Vector3.up;
            if (kb.qKey.isPressed || kb.leftCtrlKey.isPressed) dir -= Vector3.up;

            if (dir.sqrMagnitude > 0.0001f)
            {
                float speed = moveSpeed * (kb.leftShiftKey.isPressed ? fastMultiplier : 1f);
                transform.position += dir.normalized * (speed * Time.deltaTime);
            }
        }
    }

    public void CentrarEnDron()
    {
        if (targetDrone == null) return;
        transform.position = targetDrone.position + followOffset;
        transform.LookAt(targetDrone.position);
        Vector3 angles = transform.eulerAngles;
        yaw = angles.y;
        pitch = angles.x > 180f ? angles.x - 360f : angles.x;
    }
}
