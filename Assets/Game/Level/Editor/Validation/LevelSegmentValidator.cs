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

            // Найти ноду-вилку в сегменте (NextRoads.Length > 1)
            var views = region.GetComponentsInChildren<RoadPathNode>(true);
            var forkNode = views.FirstOrDefault(v => v.NextRoads.Length > 1);

            if (forkNode != null)
            {
                // Проверка количества выходов: exitViews должны соответствовать forkNode.NextRoads
                // (GetExitViews() уже возвращает их в порядке NextRoads)
                if (exitViews.Length != forkNode.NextRoads.Length)
                    errors.Add($"Order: GetExitViews().Length ({exitViews.Length}) != forkNode.NextRoads.Length ({forkNode.NextRoads.Length}) для '{forkNode.name}' в '{region.name}'");

                // Позиционная проверка (warning): конец сплайна следующей ноды рядом со своей exitPoint.
                if (region.exitPoints != null)
                {
                    int c = Mathf.Min(forkNode.NextRoads.Length, region.exitPoints.Length);
                    for (int i = 0; i < c; i++)
                    {
                        var nextNode = forkNode.NextRoads[i];
                        ConnectionPoint cp = region.exitPoints[i];
                        if (nextNode == null || cp == null) continue;

                        var spline = nextNode.Spline;
                        if (spline == null) continue;

                        try
                        {
                            float dist = Vector3.Distance(spline.Evaluate(1).position, cp.transform.position);
                            if (dist > cellSize)
                                warnings.Add($"Order: сплайн конца NextRoads[{i}] ('{nextNode.name}') в {dist:0.0}м от exitPoints[{i}] ('{cp.name}') в '{region.name}'");
                        }
                        catch { /* игнорируем */ }
                    }
                }
            }
        }

        // ---------------------------------------------------------------------
        // 4. Fork lane mapping vs ConnectionPoint
        // ---------------------------------------------------------------------
        private static void ValidateForkLaneMapping(MapRegion region, List<string> errors)
        {
            if (region.entryPoint == null) return;

            var views = region.GetComponentsInChildren<RoadPathNode>(true);
            var forkNode = views.FirstOrDefault(v => v.NextRoads.Length > 1);
            if (forkNode == null) return;

            // Active lane count at fork end (last edge profile tile) == entryPoint.NumLanes
            int forkLaneCount = 0;
            var forkLeft = forkNode.LeftEdgeProfile;
            var forkRight = forkNode.RightEdgeProfile;
            if (forkLeft != null && forkRight != null && forkLeft.Length > 0)
            {
                int last = forkLeft.Length - 1;
                int l = forkLeft[last];
                int r = forkRight[last];
                if (l >= 0 && r >= l) forkLaneCount = r - l + 1;
            }
            if (forkLaneCount != region.entryPoint.NumLanes)
                errors.Add($"{forkNode.name}: end-active lanes ({forkLaneCount}) != entryPoint.NumLanes ({region.entryPoint.NumLanes}) в '{region.name}'");

            // LaneCount каждого выхода == соответствующей exitPoint.NumLanes
            if (region.exitPoints != null && forkNode.NextRoads != null)
            {
                int c = Mathf.Min(forkNode.NextRoads.Length, region.exitPoints.Length);
                for (int i = 0; i < c; i++)
                {
                    var nextNode = forkNode.NextRoads[i];
                    ConnectionPoint cp = region.exitPoints[i];
                    if (nextNode == null || cp == null) continue;

                    // Start-active lanes of the next node (first edge profile tile) == cp.NumLanes
                    int nextLaneCount = 0;
                    var nextLeft = nextNode.LeftEdgeProfile;
                    var nextRight = nextNode.RightEdgeProfile;
                    if (nextLeft != null && nextRight != null && nextLeft.Length > 0)
                    {
                        int l = nextLeft[0];
                        int r = nextRight[0];
                        if (l >= 0 && r >= l) nextLaneCount = r - l + 1;
                    }
                    if (nextLaneCount != cp.NumLanes)
                        errors.Add($"{forkNode.name}: NextRoads[{i}] ('{nextNode.name}') start-active lanes ({nextLaneCount}) != exitPoints[{i}].NumLanes ({cp.NumLanes}) в '{region.name}'");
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