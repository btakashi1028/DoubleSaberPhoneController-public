using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.PackageManager;
using UnityEditor.PackageManager.Requests;
using UnityEditor.Build.Reporting;
using UnityEngine;

[InitializeOnLoad]
public static class PhoneGameSetup
{
    static AddRequest request;
    static double deadline;
    static PhoneGameSetup()
    {
        if (SessionState.GetBool("PhoneGame.Install", false))
            EditorApplication.delayCall += ResumeInstall;
    }
    public static void Install()
    {
        SessionState.SetBool("PhoneGame.Install", true);
        request = Client.Add("https://github.com/endel/NativeWebSocket.git#upm-2");
        deadline = EditorApplication.timeSinceStartup + 300;
        EditorApplication.update += Poll;
    }
    static void ResumeInstall()
    {
        if (File.ReadAllText("Packages/manifest.json").Contains("com.endel.nativewebsocket"))
        {
            SessionState.SetBool("PhoneGame.Install", false);
            EditorApplication.Exit(0);
        }
    }
    static void Poll()
    {
        if (!request.IsCompleted)
        {
            if (EditorApplication.timeSinceStartup > deadline) EditorApplication.Exit(2);
            return;
        }
        Debug.Log(request.Status == StatusCode.Success ? "NativeWebSocket installed" : request.Error.message);
        SessionState.SetBool("PhoneGame.Install", false);
        EditorApplication.Exit(request.Status == StatusCode.Success ? 0 : 1);
    }

    [MenuItem("Double Saber/Create demo scene")]
    public static void CreateScene()
    {
        EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
        var camera = Camera.main;
        camera.transform.position = new Vector3(0, 1.4f, -4.5f);
        camera.transform.rotation = Quaternion.identity;
        camera.backgroundColor = new Color(.025f, .04f, .08f);
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.fieldOfView = 55;
        // Resolve the runtime component by name so package installation can run
        // even while the game scripts are not compilable. The hub builds everything
        // else (menu, games, effects) at runtime; shaders load from Resources.
        var type = Type.GetType("ArcadeHub, Assembly-CSharp");
        if (type == null) throw new InvalidOperationException("ArcadeHub not compiled");
        new GameObject("ArcadeHub").AddComponent(type);
        Directory.CreateDirectory("Assets/Scenes");
        EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene(), "Assets/Scenes/DoubleSaber.unity");
        EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene("Assets/Scenes/DoubleSaber.unity", true) };
        PlayerSettings.productName = "LINK";
        PlayerSettings.companyName = "Phone Games";
        PlayerSettings.defaultScreenWidth = 1280;
        PlayerSettings.defaultScreenHeight = 800;
        PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
        PlayerSettings.runInBackground = true;
        AssetDatabase.SaveAssets();
    }
    public static void Build()
    {
        CreateScene();
        var result = BuildPipeline.BuildPlayer(new BuildPlayerOptions {
            scenes = new[] { "Assets/Scenes/DoubleSaber.unity" },
            locationPathName = "../Build/DoubleSaber.exe",
            target = BuildTarget.StandaloneWindows64,
            options = BuildOptions.Development
        });
        if (result.summary.result != BuildResult.Succeeded)
            throw new Exception("Build failed: " + result.summary.result);
    }
}
