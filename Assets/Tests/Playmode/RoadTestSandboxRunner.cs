using System.Collections;
using System.Collections.Generic;
using Dreamteck.Splines;
using Game.Enemies.Vehicle;
using Game.Road.Runtime.Components;
using UnityEngine;
using VContainer.Unity;

namespace Game.Road.Tests.PlayMode
{
    /// <summary>
    /// Компонент для единственной сцены-песочницы RoadTestSandbox.unity.
    /// Спавнит выбранный Test-префаб, инжектит врагов через VContainer и позволяет
    /// в один клик подменять префаб тестируемого врага.
    /// </summary>
    public sealed class RoadTestSandboxRunner : MonoBehaviour
    {
        [Header("Scene Wiring")]
        [SerializeField] private LifetimeScope lifetimeScope;
        [SerializeField] private Transform mapOrigin;

        [Header("Manual Play Debug (используется при ручном нажатии Play)")]
        [SerializeField] private RoadTestCase manualTestCase;

        [Tooltip("Опционально: перетащите другой префаб врага, чтобы подменить стоящего в Test-префабе.")]
        [SerializeField] private GameObject manualEnemyPrefabOverride;

        /// <summary>
        /// Выставляется Test Runner'ом, чтобы Start() не спавнил manualTestCase поверх автотеста.
        /// </summary>
        public static bool IsAutomatedTestRun { get; set; }

        public RoadTestCase ActiveTestCase { get; private set; }
        public List<EnemyVehicleController> ActiveVehicles { get; } = new();

        private Transform Origin => mapOrigin != null ? mapOrigin : transform;

        private void Start()
        {
            if (IsAutomatedTestRun) return;
            if (manualTestCase == null) return;

            SpawnTestCase(manualTestCase, manualEnemyPrefabOverride);
            StartCoroutine(AutoInitializeAfterStart());
        }

        private IEnumerator AutoInitializeAfterStart()
        {
            yield return null;
            EnsureVehiclesInitialized();
        }

        public RoadTestCase SpawnTestCase(RoadTestCase testCasePrefab, GameObject enemyPrefabOverride = null)
        {
            ClearActive();

            if (testCasePrefab == null)
            {
                Debug.LogError("[RoadTestSandboxRunner] testCasePrefab == null.", this);
                return null;
            }

            if (lifetimeScope == null)
                lifetimeScope = FindFirstObjectByType<LifetimeScope>();

            if (lifetimeScope == null || lifetimeScope.Container == null)
            {
                Debug.LogError("[RoadTestSandboxRunner] В сцене отсутствует активный RoadTestLifetimeScope!", this);
                return null;
            }

            // 1. Спавним Test-префаб целиком (дороги + расставленные в нём враги)
            ActiveTestCase = Instantiate(testCasePrefab, Origin.position, Origin.rotation);
            ActiveTestCase.name = $"[ActiveTest] {testCasePrefab.name}";

            // 2. Пересобираем сплайны и коллайдеры на случай смещения в Origin
            var splines = ActiveTestCase.GetComponentsInChildren<SplineComputer>(true);
            for (int i = 0; i < splines.Length; i++)
                splines[i].RebuildImmediate(true, true);

            var nodes = ActiveTestCase.GetComponentsInChildren<RoadPathNode>(true);
            for (int i = 0; i < nodes.Length; i++)
                nodes[i].Awake();

            Physics.SyncTransforms();

            // 3. Инжектим врагов через VContainer (или подменяем их на enemyPrefabOverride)
            var placedVehicles = ActiveTestCase.GetComponentsInChildren<EnemyVehicleController>(false);

            for (int i = 0; i < placedVehicles.Length; i++)
            {
                EnemyVehicleController placed = placedVehicles[i];
                if (placed == null) continue;

                if (enemyPrefabOverride != null)
                {
                    Vector3 pos = placed.transform.position;
                    Quaternion rot = placed.transform.rotation;
                    Transform parent = placed.transform.parent;
                    string originalName = placed.name;

                    placed.gameObject.SetActive(false);
                    Destroy(placed.gameObject);

                    GameObject swappedGo = lifetimeScope.Container.Instantiate(enemyPrefabOverride, pos, rot, parent);
                    swappedGo.name = $"{enemyPrefabOverride.name} (replaces {originalName})";

                    var swappedVehicle = swappedGo.GetComponentInChildren<EnemyVehicleController>();
                    if (swappedVehicle == null)
                    {
                        Debug.LogError($"[RoadTestSandboxRunner] В префабе '{enemyPrefabOverride.name}' не найден EnemyVehicleController.", this);
                        continue;
                    }

                    ActiveVehicles.Add(swappedVehicle);
                }
                else
                {
                    lifetimeScope.Container.InjectGameObject(placed.gameObject);
                    ActiveVehicles.Add(placed);
                }
            }

            Physics.SyncTransforms();
            return ActiveTestCase;
        }

        /// <summary>
        /// Вызывается через 1 кадр после SpawnTestCase (после Start() машин).
        /// Если у какой-то машины не был вручную назначен _initialRoadPath (или её подменили через Override),
        /// автоматически привязывает её к ближайшему RoadPathNode и полосе в её текущей точке.
        /// </summary>
        public void EnsureVehiclesInitialized()
        {
            if (ActiveTestCase == null) return;
            var allNodes = ActiveTestCase.GetComponentsInChildren<RoadPathNode>(false);
            if (allNodes.Length == 0) return;

            for (int i = 0; i < ActiveVehicles.Count; i++)
            {
                var v = ActiveVehicles[i];
                if (v == null) continue;

                if (v.Model != null && v.Model.HasRoad)
                    continue;

                if (TryFindClosestRoadPoint(allNodes, v.transform.position, out RoadPathNode node, out float dist, out int lane))
                {
                    v.InitializeOnRoad(node, lane, dist, null);
                }
            }
        }

        public void ClearActive()
        {
            ActiveVehicles.Clear();
            if (ActiveTestCase != null)
            {
                Destroy(ActiveTestCase.gameObject);
                ActiveTestCase = null;
            }
        }

        private static bool TryFindClosestRoadPoint(
            RoadPathNode[] nodes,
            Vector3 worldPos,
            out RoadPathNode bestNode,
            out float bestDist,
            out int bestLane)
        {
            bestNode = null;
            bestDist = 0f;
            bestLane = 0;
            float bestSqrDist = float.MaxValue;

            for (int i = 0; i < nodes.Length; i++)
            {
                var node = nodes[i];
                if (node == null || node.Spline == null || node.Length <= 0.01f) continue;

                SplineSample sample = node.GetClosestSample(worldPos);
                float sqr = (worldPos - sample.position).sqrMagnitude;
                if (sqr < bestSqrDist)
                {
                    bestSqrDist = sqr;
                    bestNode = node;
                    bestDist = Mathf.Clamp((float)(sample.percent * node.Length), 0f, node.Length);
                }
            }

            if (bestNode == null) return false;

            bestLane = bestNode.GetLaneAtPosition(worldPos);
            if (!bestNode.IsLaneActiveAt(bestLane, bestDist))
            {
                for (int l = 0; l <= 16; l++)
                {
                    if (bestNode.IsLaneActiveAt(l, bestDist))
                    {
                        bestLane = l;
                        break;
                    }
                }
            }

            return true;
        }

    }
}