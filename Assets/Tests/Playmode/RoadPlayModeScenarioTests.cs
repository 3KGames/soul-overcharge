#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using Game.Enemies.Vehicle;
using Game.Road.Runtime.Components;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Game.Road.Tests.PlayMode
{
    /// <summary>
    /// Автоматически находит все Test-префабы с компонентом RoadTestCase в папке Assets/Tests/Prefabs,
    /// загружает единственную сцену-песочницу и проверяет, что все враги доехали до конца finishNode.
    /// Использует [ValueSource], так как [TestCaseSource] не поддерживается в [UnityTest].
    /// </summary>
    public sealed class RoadPlayModeScenarioTests
    {
        // Единственная сцена-песочница
        private const string SandboxScenePath = "Assets/Tests/Scenes/RoadTestSandbox.unity";

        // Папки с Test-префабами (на корне каждого должен висеть RoadTestCase)
        private static readonly string[] TestPrefabFolders =
        {
            "Assets/Tests/Prefabs"
        };

        /// <summary>
        /// Возвращает пути ко всем префабам с компонентом RoadTestCase.
        /// </summary>
        private static IEnumerable<string> GetTestCasePrefabs()
        {
            var validFolders = new List<string>();
            foreach (string folder in TestPrefabFolders)
            {
                if (AssetDatabase.IsValidFolder(folder))
                    validFolders.Add(folder);
            }

            if (validFolders.Count == 0)
            {
                yield return string.Empty;
                yield break;
            }

            string[] guids = AssetDatabase.FindAssets("t:Prefab", validFolders.ToArray());
            int foundCount = 0;

            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab == null || prefab.GetComponent<RoadTestCase>() == null)
                    continue;

                foundCount++;
                yield return path;
            }

            if (foundCount == 0)
            {
                yield return string.Empty;
            }
        }

        [UnityTest]
        public IEnumerator RunTestCase([ValueSource(nameof(GetTestCasePrefabs))] string testPrefabPath)
        {
            if (string.IsNullOrEmpty(testPrefabPath))
                Assert.Ignore("Не найдены префабы с компонентом RoadTestCase в Assets/Tests/Prefabs.");

            Assert.IsTrue(
                System.IO.File.Exists(SandboxScenePath),
                $"Не найдена сцена-песочница: '{SandboxScenePath}'.");

            var prefabGo = AssetDatabase.LoadAssetAtPath<GameObject>(testPrefabPath);
            var testCasePrefab = prefabGo != null ? prefabGo.GetComponent<RoadTestCase>() : null;
            Assert.IsNotNull(testCasePrefab, $"На префабе '{testPrefabPath}' отсутствует RoadTestCase.");

            float prevTimeScale = Time.timeScale;
            RoadTestSandboxRunner.IsAutomatedTestRun = true;

            try
            {
                yield return EditorSceneManager.LoadSceneAsyncInPlayMode(
                    SandboxScenePath,
                    new LoadSceneParameters(LoadSceneMode.Single));

                // Ждём 1 кадр, чтобы отработал RoadTestLifetimeScope.Awake()
                yield return null;

                var runner = Object.FindFirstObjectByType<RoadTestSandboxRunner>();
                Assert.IsNotNull(runner, $"В сцене '{SandboxScenePath}' отсутствует RoadTestSandboxRunner.");

                RoadTestCase testCase = runner.SpawnTestCase(testCasePrefab);
                Assert.IsNotNull(testCase, $"Не удалось заспавнить '{testCasePrefab.name}'.");
                Assert.Greater(runner.ActiveVehicles.Count, 0, $"В префабе '{testCasePrefab.name}' нет ни одного EnemyVehicleController.");

                // Ждём Start() у заспавненных машин и авто-привязываем тех, у кого не задан _initialRoadPath
                yield return null;
                runner.EnsureVehiclesInitialized();

                RoadPathNode finishNode = testCase.ResolveFinishNode();
                Assert.IsNotNull(finishNode, $"В префабе '{testCasePrefab.name}' не найден finishNode (RoadPathNode).");

                float finishDistance = Mathf.Max(0f, finishNode.Length - testCase.endThresholdMeters);
                var vehicles = runner.ActiveVehicles;
                var reachedFlags = new bool[vehicles.Count];

                Time.timeScale = testCase.simulationTimeScale;
                float elapsed = 0f;

                while (elapsed < testCase.maxDurationSeconds)
                {
                    bool allReached = true;

                    for (int i = 0; i < vehicles.Count; i++)
                    {
                        EnemyVehicleController v = vehicles[i];
                        Assert.IsNotNull(v, $"Машина #{i} была уничтожена во время теста.");

                        EnemyVehicleModel model = v.Model;
                        Assert.IsNotNull(model, $"{v.name}: Model == null (проверь VehicleConfigSO на префабе).");

                        if (testCase.requireRoadAtAllTimes)
                        {
                            Assert.IsTrue(
                                model.HasRoad,
                                $"{v.name} потерял дорогу на t={elapsed:F2}s.");
                        }

                        if (model.HasRoad)
                        {
                            // 1. Проверка выезда за края дороги
                            var (leftW, rightW) = model.CurrentPath.GetRoadWidthAt(model.DistanceAlongPath);
                            float minLat = -leftW - testCase.maxRoadEdgeTolerance;
                            float maxLat = rightW + testCase.maxRoadEdgeTolerance;

                            Assert.GreaterOrEqual(
                                model.LateralOffset, minLat,
                                $"{v.name} вылетел влево на '{(model.CurrentPath as Object)?.name}' (s={model.DistanceAlongPath:F1}m, lat={model.LateralOffset:F2}m < {minLat:F2}m).");
                            Assert.LessOrEqual(
                                model.LateralOffset, maxLat,
                                $"{v.name} вылетел вправо на '{(model.CurrentPath as Object)?.name}' (s={model.DistanceAlongPath:F1}m, lat={model.LateralOffset:F2}m > {maxLat:F2}m).");

                            // 2. Проверка переворота
                            float tilt = Vector3.Angle(v.transform.up, model.RoadUp);
                            Assert.LessOrEqual(
                                tilt, testCase.maxTiltAngleDeg,
                                $"{v.name} перевернулся (tilt={tilt:F1}° > {testCase.maxTiltAngleDeg:F1}°) на t={elapsed:F2}s.");

                            // 3. Проверка достижения конца последнего сегмента
                            if (!reachedFlags[i]
                                && ReferenceEquals(model.CurrentPath, finishNode)
                                && model.DistanceAlongPath >= finishDistance)
                            {
                                reachedFlags[i] = true;
                            }
                        }

                        if (!reachedFlags[i])
                            allReached = false;
                    }

                    if (allReached)
                        break;

                    yield return new WaitForFixedUpdate();
                    elapsed += Time.fixedDeltaTime;
                }

                // Финальный ассерт: все машины доехали до конца finishNode
                for (int i = 0; i < vehicles.Count; i++)
                {
                    EnemyVehicleController v = vehicles[i];
                    EnemyVehicleModel model = v.Model;
                    string actualNode = (model.CurrentPath as Object)?.name ?? "NULL";

                    Assert.IsTrue(
                        reachedFlags[i],
                        $"{v.name} не доехал до конца '{finishNode.name}' за {testCase.maxDurationSeconds:F1}s. " +
                        $"Остановился на '{actualNode}' (s={model.DistanceAlongPath:F1}/{finishNode.Length:F1}m, lane={model.CurrentLane}).");
                }
            }
            finally
            {
                RoadTestSandboxRunner.IsAutomatedTestRun = false;
                Time.timeScale = prevTimeScale;
            }
        }
    }
}
#endif