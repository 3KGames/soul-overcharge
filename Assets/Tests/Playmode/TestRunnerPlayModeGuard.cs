#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;

namespace Game.Road.Tests.PlayMode
{
    /// <summary>
    /// Временно сбрасывает EditorSceneManager.playModeStartScene на время запуска Unity Test Runner,
    /// чтобы Bootstrap.unity не перехватывал запуск PlayMode-тестов.
    /// Положите этот файл в Assets/Tests/PlayMode/.
    /// </summary>
    [InitializeOnLoad]
    internal static class TestRunnerPlayModeGuard
    {
        private const string DisableSessionKey = "Tests.DisablePlayModeStartScene";
        private const string PrevStartScenePathKey = "Tests.PrevPlayModeStartScenePath";

        private static readonly Callbacks CallbackInstance = new();

        static TestRunnerPlayModeGuard()
        {
            EditorApplication.delayCall += Register;
        }

        private static void Register()
        {
            var api = ScriptableObject.CreateInstance<TestRunnerApi>();
            api.hideFlags = HideFlags.HideAndDontSave;
            api.RegisterCallbacks(CallbackInstance);
        }

        private sealed class Callbacks : ICallbacks
        {
            public void RunStarted(ITestAdaptor testsToRun)
            {
                if (EditorSceneManager.playModeStartScene != null)
                {
                    string prevPath = AssetDatabase.GetAssetPath(EditorSceneManager.playModeStartScene);
                    SessionState.SetString(PrevStartScenePathKey, prevPath);
                }
                else
                {
                    SessionState.SetString(PrevStartScenePathKey, string.Empty);
                }

                SessionState.SetBool(DisableSessionKey, true);
                EditorSceneManager.playModeStartScene = null;
            }

            public void RunFinished(ITestResultAdaptor result)
            {
                SessionState.SetBool(DisableSessionKey, false);
                EditorApplication.delayCall += RestoreAfterRun;
            }

            private static void RestoreAfterRun()
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode)
                    return;

                string activePath = EditorSceneManager.GetActiveScene().path ?? string.Empty;
                if (activePath.StartsWith("Assets/Tests/", System.StringComparison.OrdinalIgnoreCase))
                {
                    EditorSceneManager.playModeStartScene = null;
                    return;
                }

                string prevPath = SessionState.GetString(PrevStartScenePathKey, string.Empty);
                if (!string.IsNullOrEmpty(prevPath))
                {
                    EditorSceneManager.playModeStartScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(prevPath);
                }
            }

            public void TestStarted(ITestAdaptor test) { }
            public void TestFinished(ITestResultAdaptor result) { }
        }
    }
}
#endif