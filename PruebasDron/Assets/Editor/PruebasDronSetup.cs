using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Unity.MLAgents;
using Unity.MLAgents.Policies;

/// <summary>
/// Configura automáticamente la escena de pruebas individual en PruebasDron:
/// - Suelo (Plane en capa Default)
/// - Una única instancia de Area_1 (dron + pared + meta)
/// - Modelo ONNX final (Drone_Final_v7.onnx) asignado en modo Inference Only
/// - Cámara principal encuadrada sobre el área de vuelo
/// </summary>
public static class PruebasDronSetup
{
    private const string PrefabPath = "Assets/Area_1.prefab";
    private const string ModelPath = "Assets/Models/Drone_Final_v7.onnx";

    [MenuItem("PruebasDron/Montar Escena de Prueba")]
    public static void MontarEscenaDePrueba()
    {
        var scene = EditorSceneManager.GetActiveScene();
        if (!scene.IsValid())
        {
            scene = EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity");
        }

        // 1. Suelo (capa Default para que el ToF solo detecte la pared en capa Wall)
        GameObject suelo = GameObject.Find("Suelo");
        if (suelo == null)
        {
            suelo = GameObject.CreatePrimitive(PrimitiveType.Plane);
            suelo.name = "Suelo";
        }
        suelo.transform.position = Vector3.zero;
        suelo.transform.rotation = Quaternion.identity;
        suelo.transform.localScale = new Vector3(10f, 1f, 10f);
        suelo.layer = 0; // Default

        // 2. Eliminar instancias previas de Area_1 para evitar duplicados
        GameObject oldArea = GameObject.Find("Area_1");
        if (oldArea != null)
        {
            Object.DestroyImmediate(oldArea);
        }

        GameObject areaPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        if (areaPrefab == null)
        {
            Debug.LogError("[PruebasDronSetup] No se encontró " + PrefabPath);
            return;
        }

        GameObject areaInstance = (GameObject)PrefabUtility.InstantiatePrefab(areaPrefab);
        areaInstance.name = "Area_1";
        areaInstance.transform.position = Vector3.zero;
        areaInstance.transform.rotation = Quaternion.identity;

        // 3. Configurar BehaviorParameters, DecisionRequester y DroneAgent
        BehaviorParameters bp = areaInstance.GetComponentInChildren<BehaviorParameters>();
        if (bp != null)
        {
            Object modelAsset = AssetDatabase.LoadAssetAtPath<Object>(ModelPath);
            SerializedObject so = new SerializedObject(bp);
            SerializedProperty modelProp = so.FindProperty("m_Model");
            SerializedProperty behaviorTypeProp = so.FindProperty("m_BehaviorType");
            if (modelProp != null && modelAsset != null)
            {
                modelProp.objectReferenceValue = modelAsset;
            }
            if (behaviorTypeProp != null)
            {
                behaviorTypeProp.enumValueIndex = (int)BehaviorType.InferenceOnly;
            }
            so.ApplyModifiedProperties();
            EditorUtility.SetDirty(bp);

            if (modelAsset == null)
            {
                Debug.LogWarning("[PruebasDronSetup] Modelo no encontrado aún en " + ModelPath + ". Arrástralo manualmente a Behavior Parameters -> Model.");
            }
        }

        DecisionRequester dr = areaInstance.GetComponentInChildren<DecisionRequester>();
        if (dr != null)
        {
            dr.DecisionPeriod = 2;
            EditorUtility.SetDirty(dr);
        }

        DroneAgent agent = areaInstance.GetComponentInChildren<DroneAgent>();
        if (agent != null)
        {
            agent.continuousTestMode = false; // Necesario para que PlaceTarget() regenere meta y pared
            agent.metasPerEpisode = 999;      // Encadena metas y paredes sin reiniciar el dron al suelo
            agent.reachRadius = 0.25f;
            agent.holdSteps = 30;
            EditorUtility.SetDirty(agent);
        }

        // 4. Configurar tamaño de la pared (ParedObstaculo)
        ParedObstaculo pared = areaInstance.GetComponentInChildren<ParedObstaculo>();
        if (pared != null)
        {
            pared.orientationMode = ParedObstaculo.WallOrientationMode.Aleatoria;
            pared.verticalSize = new Vector3(2.2f, 2.2f, 0.15f);
            pared.horizontalSize = new Vector3(2.2f, 0.15f, 2.2f);
            pared.wallSizeScale = 1.0f;
            pared.wallSpawnProbability = 1.0f;
            EditorUtility.SetDirty(pared);
        }

        // 5. Centrar el suelo y la cámara exactamente sobre la posición real del dron dentro de Area_1
        Vector3 focusPos = agent != null ? agent.transform.position : Vector3.zero;
        suelo.transform.position = new Vector3(focusPos.x, 0f, focusPos.z);
        suelo.transform.localScale = new Vector3(15f, 1f, 15f);
        EditorUtility.SetDirty(suelo.transform);

        Camera mainCam = Camera.main;
        if (mainCam != null)
        {
            mainCam.transform.position = new Vector3(focusPos.x, focusPos.y + 4.5f, focusPos.z - 10f);
            mainCam.transform.LookAt(new Vector3(focusPos.x, focusPos.y + 1.5f, focusPos.z));

            CamaraLibreDron camCtrl = mainCam.GetComponent<CamaraLibreDron>();
            if (camCtrl == null)
            {
                camCtrl = mainCam.gameObject.AddComponent<CamaraLibreDron>();
            }
            if (agent != null)
            {
                camCtrl.targetDrone = agent.transform;
            }
            EditorUtility.SetDirty(camCtrl);
            EditorUtility.SetDirty(mainCam.transform);
        }

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Debug.Log("[PruebasDronSetup] Escena de pruebas montada correctamente con Drone_Final_v7.onnx en Inference Only y cámara centrada en " + focusPos);
    }
}
