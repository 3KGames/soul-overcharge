using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Level.Editor
{
    [InitializeOnLoad]
    public static class PlayModeStartScene
    {
        // Путь к вашей Bootstrap-сцене относительно Assets
        private const string BootstrapScenePath = "Assets/Game/Scenes/Bootstrap.unity";

        // Сцены из этой папки запускаются напрямую, без Bootstrap
        private const string TestsFolderPrefix = "Assets/Tests/";

        // Общий ключ SessionState, который выставляет TestRunnerPlayModeGuard на время прогона тестов
        public const string DisableForTestsSessionKey = "Tests.DisablePlayModeStartScene";

        static PlayModeStartScene()
        {
            EditorSceneManager.activeSceneChangedInEditMode -= OnActiveSceneChanged;
            EditorSceneManager.activeSceneChangedInEditMode += OnActiveSceneChanged;

            EditorSceneManager.sceneOpened -= OnSceneOpened;
            EditorSceneManager.sceneOpened += OnSceneOpened;

            EditorSceneManager.sceneSaving -= OnSceneSaving;
            EditorSceneManager.sceneSaving += OnSceneSaving;

            EditorSceneManager.sceneSaved -= OnSceneSaved;
            EditorSceneManager.sceneSaved += OnSceneSaved;

            EditorSceneManager.newSceneCreated -= OnNewSceneCreated;
            EditorSceneManager.newSceneCreated += OnNewSceneCreated;

            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;

            // Сбрасываем возможный залипший флаг после перекомпиляции в Edit Mode
            if (!EditorApplication.isPlayingOrWillChangePlaymode)
                SessionState.SetBool(DisableForTestsSessionKey, false);

            EditorApplication.delayCall += RefreshStartScene;
        }

        private static void OnActiveSceneChanged(Scene prev, Scene next) => RefreshStartScene();
        private static void OnSceneOpened(Scene scene, OpenSceneMode mode) => RefreshStartScene();
        private static void OnSceneSaved(Scene scene) => RefreshStartScene();
        private static void OnNewSceneCreated(Scene scene, NewSceneSetup setup, NewSceneMode mode) => RefreshStartScene();

        private static void OnSceneSaving(Scene scene, string path)
        {
            // Unity Test Runner сохраняет временную сцену Assets/InitTestScene*.unity прямо перед входом в Play Mode
            if (IsTestPathOrName(path, scene.name))
            {
                SessionState.SetBool(DisableForTestsSessionKey, true);
                EditorSceneManager.playModeStartScene = null;
            }
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingEditMode)
            {
                if (Application.isBatchMode || IsTestScene(EditorSceneManager.GetActiveScene()))
                {
                    EditorSceneManager.playModeStartScene = null;
                }
            }
            else if (state == PlayModeStateChange.EnteredEditMode)
            {
                // Гарантированно снимаем блокировку после любого выхода из Play Mode / Test Runner
                SessionState.SetBool(DisableForTestsSessionKey, false);
                RefreshStartScene();
                EditorApplication.delayCall += RefreshStartScene;
            }
        }

        public static void RefreshStartScene()
        {
            if (Application.isBatchMode)
            {
                EditorSceneManager.playModeStartScene = null;
                return;
            }

            // Не вмешиваемся во время активного Play Mode
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                return;

            if (SessionState.GetBool(DisableForTestsSessionKey, false))
            {
                EditorSceneManager.playModeStartScene = null;
                return;
            }

            Scene activeScene = EditorSceneManager.GetActiveScene();
            if (IsTestScene(activeScene))
            {
                EditorSceneManager.playModeStartScene = null;
                return;
            }

            var bootstrapScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(BootstrapScenePath);
            if (bootstrapScene == null)
            {
                Debug.LogWarning($"[PlayModeStartScene] Не найдена Bootstrap-сцена по пути '{BootstrapScenePath}'.");
            }

            EditorSceneManager.playModeStartScene = bootstrapScene;
        }

        private static bool IsTestScene(Scene scene)
        {
            if (!scene.IsValid())
                return false;

            if (IsTestPathOrName(scene.path, scene.name))
                return true;

            // Временная сцена Test Runner может быть ещё не сохранена, но уже содержит объект раннера
            var roots = scene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                if (roots[i] != null && roots[i].name == "Code-based tests runner")
                    return true;
            }

            return false;
        }

        private static bool IsTestPathOrName(string path, string name)
        {
            path ??= string.Empty;
            name ??= string.Empty;

            return path.StartsWith(TestsFolderPrefix, StringComparison.OrdinalIgnoreCase)
                   || path.IndexOf("InitTestScene", StringComparison.OrdinalIgnoreCase) >= 0
                   || name.StartsWith("InitTestScene", StringComparison.OrdinalIgnoreCase);
        }
    }
}