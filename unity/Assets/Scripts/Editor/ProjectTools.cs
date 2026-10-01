using System;
using System.IO;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Sim;
using Newtonsoft.Json;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;

namespace AnimeStudio.Unity.Editor
{
    /// <summary>
    /// 批处理入口（不用打开编辑器窗口）：
    ///   -executeMethod AnimeStudio.Unity.Editor.ProjectTools.Setup   生成 PanelSettings 与主场景
    ///   -executeMethod AnimeStudio.Unity.Editor.ProjectTools.Smoke   编辑器内跑黄金场景，写 smoke/editor.json
    ///   -executeMethod AnimeStudio.Unity.Editor.ProjectTools.Build   打包 Windows 版到 Builds/ACGNStudio.exe
    /// </summary>
    public static class ProjectTools
    {
        private const string ScenePath = "Assets/Scenes/Main.unity";
        private const string PanelPath = "Assets/UI/PanelSettings.asset";
        private const string ThemePath = "Assets/UI/UnityDefaultRuntimeTheme.tss";

        [MenuItem("ACGN/生成场景")]
        public static void Setup()
        {
            AssetDatabase.Refresh();
            var panel = AssetDatabase.LoadAssetAtPath<PanelSettings>(PanelPath);
            if (panel == null)
            {
                panel = ScriptableObject.CreateInstance<PanelSettings>();
                AssetDatabase.CreateAsset(panel, PanelPath);
            }

            panel.themeStyleSheet = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(ThemePath);
            panel.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            panel.referenceResolution = new Vector2Int(1600, 900);
            panel.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
            panel.match = 0.5f;
            panel.clearColor = true;
            panel.colorClearValue = new Color(0.106f, 0.114f, 0.137f);
            EditorUtility.SetDirty(panel);

            Directory.CreateDirectory("Assets/Scenes");
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var go = new GameObject("Game");
            var doc = go.AddComponent<UIDocument>();
            doc.panelSettings = panel;
            go.AddComponent<Boot>();
            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };

            PlayerSettings.productName = "ACGN Studio";
            PlayerSettings.companyName = "ACGNstudio";
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 1600;
            PlayerSettings.defaultScreenHeight = 900;
            PlayerSettings.resizableWindow = true;
            PlayerSettings.runInBackground = true;
            AssetDatabase.SaveAssets();
            Debug.Log("[ACGN] Setup 完成：" + ScenePath);
        }

        [MenuItem("ACGN/冒烟（黄金指纹）")]
        public static void Smoke()
        {
            int code = 0;
            Directory.CreateDirectory("smoke");
            try
            {
                DataLoadResult load = DataLoader.Load(Path.Combine(Application.streamingAssetsPath, "data"));
                if (!load.Ok)
                {
                    throw new Exception(string.Join("；", load.Errors));
                }

                Fingerprints fp = GoldenScenario.Compute(GoldenScenario.Run(load.Data!));
                File.WriteAllText("smoke/editor.json", JsonConvert.SerializeObject(fp, Formatting.Indented));
                Debug.Log("[ACGN] 冒烟指纹 " + JsonConvert.SerializeObject(fp));
            }
            catch (Exception e)
            {
                Debug.LogError("[ACGN] 冒烟失败：" + e);
                code = 1;
            }

            if (Application.isBatchMode)
            {
                EditorApplication.Exit(code);
            }
        }

        [MenuItem("ACGN/打包 Windows")]
        public static void Build()
        {
            var options = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = "Builds/ACGNStudio/ACGNStudio.exe",
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None,
            };
            BuildReport report = BuildPipeline.BuildPlayer(options);
            Debug.Log($"[ACGN] 打包结果 {report.summary.result}，{report.summary.totalSize / 1024 / 1024} MB，错误 {report.summary.totalErrors}");
            if (Application.isBatchMode)
            {
                EditorApplication.Exit(report.summary.result == BuildResult.Succeeded ? 0 : 1);
            }
        }
    }
}
