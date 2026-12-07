#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using Game.Level.Runtime;
using Game.Level.Runtime.Config;
using Game.Level.Runtime.Math;
using Game.Level.Runtime.Segments;
using Game.Road.Runtime.Components;
using UnityEditor;
using UnityEngine;

namespace Game.Level.Editor.Validation
{
    /// <summary>
    /// Валидатор Level-концернов префабов дорог: MapRegion, ConnectionPoint, сетка.
    /// Запускается AssetPostprocessor при сохранении префаба + ручной MenuItem.
    /// </summary>
    public static class LevelSegmentValidator
    {
        private const float DefaultCellSize = 40f;

        [MenuItem("Tools/Level/Validate All Segment Prefabs")]
        public static void ValidateAll()
        {
            string[] guids = AssetDatabase.FindAssets("t:Prefab");
            float cellSize = ResolveCellSize();

            int prefabCount = 0;
            int totalErrors = 0;
            int totalWarnings = 0;

            var paths = new List<string>(guids.Length);
            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!string.IsNullOrEmpty(path)) paths.Add(path);
            }
            paths.Sort(StringComparer.Ordinal);

            foreach (string path in paths)
            {
                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab == null) continue;

                MapRegion[] regions = prefab.GetComponentsInChildren<MapRegion>(true);
                if (regions == null || regions.Length == 0) continue;

                prefabCount++;

                var errors = new List<string>();
                var warnings = new List<string>();

                foreach (MapRegion region in regions)
                {
                    try
                    {
                        ValidateRegion(region, cellSize, errors, warnings);
                    }
                    catch (Exception ex)
                    {
                        errors.Add($"Exception while validating region '{region.name}': {ex.Message}");
                    }
                }

                totalErrors += errors.Count;
                totalWarnings += warnings.Count;

                if (errors.Count > 0)
                {
                    Debug.LogError($"[LevelValidator] {path}\n  " + string.Join("\n  ", errors), prefab);
                }
                else if (warnings.Count > 0)
                {
                    Debug.LogWarning($"[LevelValidator] {path}\n  " + string.Join("\n  ", warnings), prefab);
                }
            }

            string summary = $"Validated {prefabCount} segment prefabs, {totalErrors} errors, {totalWarnings} warnings";
            if (totalErrors > 0)
                Debug.LogError($"[LevelValidator] {summary}");
            else if (totalWarnings > 0)
                Debug.LogWarning($"[LevelValidator] {summary}");
            else
                Debug.Log($"[LevelValidator] {summary}");
        }

        /// <summary>
        /// Валидация одного префаба (для вызова из AssetPostprocessor).
        /// </summary>
        public static void ValidatePrefab(GameObject prefab)
        {
            if (prefab == null) return;

            var regions = prefab.GetComponentsInChildren<MapRegion>(true);
            if (regions == null || regions.Length == 0) return;

            float cellSize = ResolveCellSize();
            var errors = new List<string>();
            var warnings = new List<string>();

            foreach (MapRegion region in regions)
            {
                try
                {
                    ValidateRegion(region, cellSize, errors, warnings);
                }
                catch (Exception ex)
                {
                    errors.Add($"Exception while validating region '{region.name}': {ex.Message}");
                }
            }

            if (errors.Count > 0)
                Debug.LogError($"[LevelValidator] {prefab.name}\n  " + string.Join("\n  ", errors), prefab);
            else if (warnings.Count > 0)
                Debug.LogWarning($"[LevelValidator] {prefab.name}\n  " + string.Join("\n  ", warnings), prefab);
        }

        private static void ValidateRegion(MapRegion region, float cellSize, List<string> errors, List<string> warnings)
        {
            ValidateEntryPoints(region, errors);
            ValidateGrid(region, cellSize, errors);
            ValidateBoundary(region, cellSize, errors, warnings);
            ValidateForkLaneMapping(region, errors);
        }

        // ---------------------------------------------------------------------
        // 1. Entry/Exit points presence
        // ---------------------------------------------------------------------
        private static void ValidateEntryPoints(MapRegion region, List<string> errors)
        {
            if (region.entryPoint == null)
                errors.Add($"MapRegion '{region.name}': entryPoint не назначен");
            if (region.exitPoints == null || region.exitPoints.Length == 0)
                errors.Add($"MapRegion '{region.name}': exitPoints пуст (ожидается >= 1)");
        }

        // ---------------------------------------------------------------------
        // 2. Grid math
        // ---------------------------------------------------------------------
        private static void ValidateGrid(MapRegion region, float cellSize, List<string> errors)
        {
            if (region.entryPoint == null || region.exitPoints == null || region.exitPoints.Length == 0)
                return;

            var layout = GridMath.Compute(region.entryPoint, region.exitPoints, cellSize, out List<string> gridErrors);

            if (gridErrors != null)
            {
                foreach (string ge in gridErrors)
                    errors.Add($"Grid: {ge}");
            }

            if (layout.Cells == null || layout.Cells.Length == 0)
                errors.Add($"Grid: нет клеток в сегменте '{region.name}'");
            if (layout.Exits == null || layout.Exits.Length == 0)
                errors.Add($"Grid: нет выходов в сегменте '{region.name}'");
        }

        // ---------------------------------------------------------------------
        // 3. Boundary nodes
        // ---------------------------------------------------------------------
        private static void ValidateBoundary(MapRegion region, float cellSize, List<string> errors, List<string> warnings)
        {
            var entryViews = region.GetEntryViews();
            var exitViews = region.GetExitViews();

            if (entryViews.Length < 1)
                errors.Add($"Boundary: GetEntryViews() пуст в '{region.name}' (ожидается >= 1 entry-нода)");

            int expectedExitCount = region.exitPoints != null ? region.exitPoints.Length : 0;
            if (exitViews.Length != expectedExitCount)
                errors.Add($"Boundary: GetExitViews().Length ({exitViews.Length}) != exitPoints.Length ({expectedExitCount}) в '{region.name}'");

            // Порядок выходов для вилки должен совпадать с exitPoints[]
            foreach (RoadPathNode node in region.GetComponentsInChildren<RoadPathNode>(true))
            {
                if (!(node is RoadForkEntryNode fork)) continue;
                if (fork.Exits == null || fork.Exits.Length == 0) continue;

                if (exitViews.Length != fork.Exits.Length)
                    errors.Add($"Order: GetExitViews().Length ({exitViews.Length}) != fork.Exits.Length ({fork.Exits.Length}) для '{fork.name}' в '{region.name}'");

                int orderedCount = Mathf.Min(exitViews.Length, fork.Exits.Length);
                for (int i = 0; i < orderedCount; i++)
                {
                    if (!ReferenceEquals(exitViews[i], fork.Exits[i]))
                        errors.Add($"Order: GetExitViews()[{i}] ('{exitViews[i]?.name}') != fork.Exits[{i}] ('{fork.Exits[i]?.name}') в '{region.name}'");
                }

                // Позиционная проверка (warning): конец сплайна выхода рядом со своей exitPoint.
                if (region.exitPoints != null)
                {
                    int c = Mathf.Min(fork.Exits.Length, region.exitPoints.Length);
                    for (int i = 0; i < c; i++)
                    {
                        RoadForkExitNode exit = fork.Exits[i];
                        ConnectionPoint cp = region.exitPoints[i];
                        if (exit == null || cp == null) continue;

                        var spline = exit.GetComponent<Dreamteck.Splines.SplineComputer>();
                        if (spline == null) continue;

                        try
                        {
                            float dist = Vector3.Distance(spline.Evaluate(1).position, cp.transform.position);
                            if (dist > cellSize)
                                warnings.Add($"Order: сплайн конца fork.Exits[{i}] ('{exit.name}') в {dist:0.0}м от exitPoints[{i}] ('{cp.name}') в '{region.name}'");
                        }
                        catch { /* игнорируем */ }
                    }
                }

                break;
            }
        }

        // ---------------------------------------------------------------------
        // 4. Fork lane mapping vs ConnectionPoint
        // ---------------------------------------------------------------------
        private static void ValidateForkLaneMapping(MapRegion region, List<string> errors)
        {
            if (region.entryPoint == null) return;

            foreach (RoadPathNode node in region.GetComponentsInChildren<RoadPathNode>(true))
            {
                if (!(node is RoadForkEntryNode fork)) continue;

                // LaneCount вилки == entryPoint.NumLanes
                if (fork.LaneCount != region.entryPoint.NumLanes)
                    errors.Add($"{fork.name}: LaneCount ({fork.LaneCount}) != entryPoint.NumLanes ({region.entryPoint.NumLanes}) в '{region.name}'");

                // LaneCount каждого выхода == соответствующей exitPoint.NumLanes
                if (region.exitPoints != null && fork.Exits != null)
                {
                    int c = Mathf.Min(fork.Exits.Length, region.exitPoints.Length);
                    for (int i = 0; i < c; i++)
                    {
                        RoadForkExitNode exit = fork.Exits[i];
                        ConnectionPoint cp = region.exitPoints[i];
                        if (exit == null || cp == null) continue;

                        if (exit.LaneCount != cp.NumLanes)
                            errors.Add($"{fork.name}: Exits[{i}] ('{exit.name}') LaneCount ({exit.LaneCount}) != exitPoints[{i}].NumLanes ({cp.NumLanes}) в '{region.name}'");
                    }
                }
            }
        }

        // ---------------------------------------------------------------------
        // Helpers
        // ---------------------------------------------------------------------
        private static float ResolveCellSize()
        {
            RoadGridSettings settings = Resources.Load<RoadGridSettings>("RoadGridSettings");
            float cellSize = settings != null ? settings.cellSize : DefaultCellSize;
            return cellSize > 0f ? cellSize : DefaultCellSize;
        }
    }
}
#endif