#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class HeadlessTrainingTools
{
    private const string ScenePath = "Assets/Scenes/SampleScene.unity";
    private const string BuildOutputPath = "C:/Proyectos/dron/Build/asdad.exe";

    /// <summary>
    /// Arranca la escena SampleScene directamente en Play Mode sin interfaz grafica (-batchmode -nographics).
    /// Cuando el Early Stopping de DroneAgent pone EditorApplication.isPlaying = false,
    /// este hook cierra el proceso de Unity limpiamente con EditorApplication.Exit(0).
    /// </summary>
    [MenuItem("Tools/Drone ML/Start Play Mode")]
    public static void StartHeadlessPlayMode()
    {
        Debug.Log("[HeadlessTrainingTools] Preparando simulacion sin interfaz grafica...");

        if (File.Exists(ScenePath))
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Debug.Log($"[HeadlessTrainingTools] Escena cargada: {ScenePath}");
        }

        EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
        EditorApplication.isPlaying = true;
        Debug.Log("[HeadlessTrainingTools] Play Mode iniciado en modo headless. Conectando con mlagents-learn...");
    }

    private static void OnPlayModeStateChanged(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.EnteredEditMode && Application.isBatchMode)
        {
            Debug.Log("[HeadlessTrainingTools] Entrenamiento finalizado por Early Stopping. Cerrando proceso Unity headless...");
            EditorApplication.Exit(0);
        }
    }

    /// <summary>
    /// Agrega el componente MetaAleatoria a todas las esferas meta de la escena
    /// y activa randomizeTarget = true en todos los DroneAgent (estaba guardado en false en la escena).
    /// </summary>
    [MenuItem("Tools/Drone ML/Configurar MetaAleatoria en Escena")]
    public static void SetupMetaAleatoriaInScene()
    {
        var agents = Object.FindObjectsByType<DroneAgent>();
        int addedCount = 0;
        int agentCount = 0;

        foreach (var agent in agents)
        {
            Undo.RecordObject(agent, "Activar MetaAleatoria en DroneAgent");
            agent.randomizeTarget = true;
            agent.useSyntheticMotors = true;
            EditorUtility.SetDirty(agent);
            agentCount++;

            if (agent.target != null)
            {
                var metaComp = agent.target.GetComponent<MetaAleatoria>();
                if (metaComp == null)
                {
                    metaComp = Undo.AddComponent<MetaAleatoria>(agent.target.gameObject);
                    addedCount++;
                }
                EditorUtility.SetDirty(metaComp);
                EditorUtility.SetDirty(agent.target.gameObject);
            }
        }

        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        EditorSceneManager.SaveOpenScenes();
        Debug.Log($"[HeadlessTrainingTools] Listo: randomizeTarget activado en {agentCount} drones y MetaAleatoria agregada en {addedCount} metas nuevas. Escena guardada.");
    }

    /// <summary>
    /// Compila un ejecutable StandaloneWindows64 (C:/Proyectos/dron/Build/asdad.exe)
    /// </summary>
    [MenuItem("Tools/Drone ML/Build Headless Executable")]
    public static void BuildHeadlessPlayer()
    {
        string fullBuildDir = Path.GetDirectoryName(BuildOutputPath);
        if (!string.IsNullOrEmpty(fullBuildDir) && !Directory.Exists(fullBuildDir))
            Directory.CreateDirectory(fullBuildDir);

        var buildPlayerOptions = new BuildPlayerOptions
        {
            scenes = new[] { ScenePath },
            locationPathName = BuildOutputPath,
            target = BuildTarget.StandaloneWindows64,
            options = BuildOptions.None
        };

        Debug.Log($"[HeadlessTrainingTools] Compilando ejecutable para ML-Agents en {BuildOutputPath}...");
        BuildReport report = BuildPipeline.BuildPlayer(buildPlayerOptions);
        BuildSummary summary = report.summary;

        if (summary.result == BuildResult.Succeeded)
        {
            Debug.Log($"[HeadlessTrainingTools] Build completado con exito ({summary.totalSize} bytes).");
            if (Application.isBatchMode)
                EditorApplication.Exit(0);
        }
        else
        {
            Debug.LogError($"[HeadlessTrainingTools] Error en el Build: {summary.result}");
            if (Application.isBatchMode)
                EditorApplication.Exit(1);
        }
    }
}
#endif
