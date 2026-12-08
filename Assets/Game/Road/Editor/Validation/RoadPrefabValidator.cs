#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using Dreamteck.Splines;
using Game.Road.Runtime.Components;
using UnityEditor;
using UnityEngine;

namespace Game.Road.Editor.Validation
{
    /// <summary>
    /// Editor-only validator for Road concerns of road prefabs (read-only, does not modify anything).
    /// Validates splines/lanes/profiles on RoadPathNode, fork/merge consistency, and graph cycles.
    /// Level concerns (MapRegion, ConnectionPoint, grid) are validated by LevelSegmentValidator.
    /// </summary>
    public static class RoadPrefabValidator
    {
        [MenuItem("Tools/Road/Validate All Road Prefabs")]
        public static void ValidateAll()
        {
            string[] guids = AssetDatabase.FindAssets("t:Prefab");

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

                RoadPathNode[] nodes = prefab.GetComponentsInChildren<RoadPathNode>(true);
                if (nodes == null || nodes.Length == 0) continue;

                prefabCount++;

                var errors = new List<string>();
                var warnings = new List<string>();

                ValidateNodes(nodes, errors);
                ValidateForkContracts(nodes, errors);
                DetectCycles(nodes, errors);

                totalErrors += errors.Count;
                totalWarnings += warnings.Count;

                if (errors.Count > 0)
                {
                    Debug.LogError($"[RoadValidator] {path}\n  " + string.Join("\n  ", errors), prefab);
                }
                else if (warnings.Count > 0)
                {
                    Debug.LogWarning($"[RoadValidator] {path}\n  " + string.Join("\n  ", warnings), prefab);
                }
            }

            string summary = $"Validated {prefabCount} road prefabs, {totalErrors} errors, {totalWarnings} warnings";
            if (totalErrors > 0)
                Debug.LogError($"[RoadValidator] {summary}");
            else if (totalWarnings > 0)
                Debug.LogWarning($"[RoadValidator] {summary}");
            else
                Debug.Log($"[RoadValidator] {summary}");
        }

        /// <summary>
        /// Validation of a single prefab (called from AssetPostprocessor).
        /// </summary>
        public static void ValidatePrefab(GameObject prefab)
        {
            if (prefab == null) return;

            var nodes = prefab.GetComponentsInChildren<RoadPathNode>(true);
            if (nodes == null || nodes.Length == 0) return;

            var errors = new List<string>();
            var warnings = new List<string>();

            ValidateNodes(nodes, errors);
            ValidateForkContracts(nodes, errors);
            DetectCycles(nodes, errors);

            if (errors.Count > 0)
                Debug.LogError($"[RoadValidator] {prefab.name}\n  " + string.Join("\n  ", errors), prefab);
            else if (warnings.Count > 0)
                Debug.LogWarning($"[RoadValidator] {prefab.name}\n  " + string.Join("\n  ", warnings), prefab);
        }

        // ---------------------------------------------------------------------
        // 1. Per RoadPathNode checks
        // ---------------------------------------------------------------------
        private static void ValidateNodes(RoadPathNode[] allNodes, List<string> errors)
        {
            foreach (RoadPathNode node in allNodes)
            {
                if (node == null) continue;

                SplineComputer spline = ResolveSpline(node);
                if (spline == null)
                {
                    errors.Add($"{node.name}: spline not assigned");
                }
                else if (spline.CalculateLength() <= 0f)
                {
                    errors.Add($"{node.name}: spline length = 0");
                }

                bool hasAnyActiveLane = false;
                if (node.LeftEdgeProfile != null && node.RightEdgeProfile != null)
                {
                    for (int i = 0; i <= 16; i++)
                    {
                        if (node.IsLaneActiveAt(i, 0f)) { hasAnyActiveLane = true; break; }
                    }
                }
                if (!hasAnyActiveLane)
                    errors.Add($"{node.name}: no active lanes at segment start (edge profiles may be empty)");

                if (node.LaneWidth <= 0f)
                    errors.Add($"{node.name}: LaneWidth must be > 0 (currently {node.LaneWidth})");

                int[] left = node.LeftEdgeProfile;
                int[] right = node.RightEdgeProfile;
                bool leftEmpty = left == null || left.Length == 0;
                bool rightEmpty = right == null || right.Length == 0;

                if (leftEmpty || rightEmpty)
                {
                    errors.Add($"{node.name}: edge profiles are empty — regenerate road in RoadGeneratorWindow");
                }
                else if (left.Length != right.Length)
                {
                    errors.Add($"{node.name}: profile lengths do not match (left={left.Length}, right={right.Length})");
                }
            }
        }

        // ---------------------------------------------------------------------
        // 2. Fork contracts: edgeProfile consistency (sum of next start-active == current end-active)
        // ---------------------------------------------------------------------
        private static void ValidateForkContracts(RoadPathNode[] allNodes, List<string> errors)
        {
            foreach (RoadPathNode node in allNodes)
            {
                if (node == null) continue;

                RoadPathNode[] nextRoads = node.NextRoads;
                if (nextRoads == null || nextRoads.Length <= 1) continue; // Not a fork (linear or end)

                // Current node end-active lanes from last edgeProfile tile
                int endActiveCount = GetEndActiveLaneCount(node);
                if (endActiveCount < 0)
                {
                    errors.Add($"{node.name}: invalid edge profiles, cannot compute end-active lanes");
                    continue;
                }

                int sumStartActive = 0;
                foreach (RoadPathNode next in nextRoads)
                {
                    if (next == null) continue;

                    // Check reverse reference consistency
                    bool hasBackRef = false;
                    RoadPathNode[] prevRoads = next.PreviousRoads;
                    if (prevRoads != null)
                    {
                        foreach (RoadPathNode prev in prevRoads)
                        {
                            if (ReferenceEquals(prev, node))
                            {
                                hasBackRef = true;
                                break;
                            }
                        }
                    }
                    if (!hasBackRef)
                    {
                        errors.Add($"{node.name} -> {next.name}: missing reverse reference in PreviousRoads");
                    }

                    // Next node start-active lanes from first edgeProfile tile
                    int startActiveCount = GetStartActiveLaneCount(next);
                    if (startActiveCount < 0)
                    {
                        errors.Add($"{next.name}: invalid edge profiles, cannot compute start-active lanes");
                        continue;
                    }
                    sumStartActive += startActiveCount;
                }

                if (sumStartActive != endActiveCount)
                {
                    errors.Add($"{node.name}: fork contract violated — sum of next start-active lanes ({sumStartActive}) != current end-active lanes ({endActiveCount})");
                }
            }
        }

        private static int GetStartActiveLaneCount(RoadPathNode node)
        {
            int[] left = node.LeftEdgeProfile;
            int[] right = node.RightEdgeProfile;
            if (left == null || right == null || left.Length == 0 || right.Length == 0 || left.Length != right.Length)
                return -1;

            int l = left[0];
            int r = right[0];
            if (l < 0 || r < l) return -1;
            return r - l + 1;
        }

        private static int GetEndActiveLaneCount(RoadPathNode node)
        {
            int[] left = node.LeftEdgeProfile;
            int[] right = node.RightEdgeProfile;
            if (left == null || right == null || left.Length == 0 || right.Length == 0 || left.Length != right.Length)
                return -1;

            int last = left.Length - 1;
            int l = left[last];
            int r = right[last];
            if (l < 0 || r < l) return -1;
            return r - l + 1;
        }

        // ---------------------------------------------------------------------
        // 3. Graph connectivity: cycle detection (Road-only, no MapRegion)
        // ---------------------------------------------------------------------
        private static void DetectCycles(RoadPathNode[] nodes, List<string> errors)
        {
            var adjacency = BuildAdjacency(nodes);

            // 0 = unvisited, 1 = in stack, 2 = completed.
            var state = new Dictionary<RoadPathNode, int>(nodes.Length);
            foreach (RoadPathNode node in nodes) state[node] = 0;

            var stack = new List<RoadPathNode>();
            var reported = new HashSet<RoadPathNode>();

            foreach (RoadPathNode start in nodes)
            {
                if (state[start] == 0)
                    Dfs(start);
            }

            void Dfs(RoadPathNode node)
            {
                state[node] = 1;
                stack.Add(node);

                if (adjacency.TryGetValue(node, out List<RoadPathNode> nexts))
                {
                    foreach (RoadPathNode next in nexts)
                    {
                        if (state[next] == 1)
                        {
                            int idx = stack.IndexOf(next);
                            if (idx >= 0 && reported.Add(stack[idx]))
                            {
                                var cycle = stack.GetRange(idx, stack.Count - idx);
                                errors.Add("Connectivity: cycle detected: " +
                                           string.Join(" -> ", cycle.ConvertAll(x => x.name)) + " -> " + next.name);
                            }
                        }
                        else if (state[next] == 0)
                        {
                            Dfs(next);
                        }
                    }
                }

                stack.RemoveAt(stack.Count - 1);
                state[node] = 2;
            }
        }

        private static Dictionary<RoadPathNode, List<RoadPathNode>> BuildAdjacency(RoadPathNode[] nodes)
        {
            var adjacency = new Dictionary<RoadPathNode, List<RoadPathNode>>(nodes.Length);
            foreach (RoadPathNode node in nodes)
                adjacency[node] = new List<RoadPathNode>();

            foreach (RoadPathNode node in nodes)
            {
                List<RoadPathNode> targets = adjacency[node];
                foreach (RoadPathNode next in GetSuccessors(node))
                {
                    if (next == null) continue;
                    if (!adjacency.ContainsKey(next)) continue;
                    if (!targets.Contains(next)) targets.Add(next);
                }
            }

            return adjacency;
        }

        private static IEnumerable<RoadPathNode> GetSuccessors(RoadPathNode node)
        {
            foreach (var next in node.NextRoads)
            {
                if (next != null) yield return next;
            }
        }

        // ---------------------------------------------------------------------
        // Helpers
        // ---------------------------------------------------------------------
        private static SplineComputer ResolveSpline(RoadPathNode node)
        {
            if (node == null) return null;
            return node.spline != null ? node.spline : node.GetComponent<SplineComputer>();
        }
    }
}
#endif