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
                ValidateForks(nodes, errors);
                ValidateMerges(nodes, errors);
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
            ValidateForks(nodes, errors);
            ValidateMerges(nodes, errors);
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

                if (node.LaneCount <= 0)
                    errors.Add($"{node.name}: LaneCount must be > 0 (currently {node.LaneCount})");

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
        // 2. RoadForkEntryNode specific (internal consistency only)
        // ---------------------------------------------------------------------
        private static void ValidateForks(RoadPathNode[] allNodes, List<string> errors)
        {
            foreach (RoadPathNode node in allNodes)
            {
                if (!(node is RoadForkEntryNode fork)) continue;

                if (fork.Exits == null || fork.Exits.Length == 0)
                {
                    errors.Add($"{fork.name}: Exits is empty");
                    continue;
                }

                for (int i = 0; i < fork.Exits.Length; i++)
                {
                    RoadForkExitNode exit = fork.Exits[i];
                    if (exit == null)
                    {
                        errors.Add($"{fork.name}: Exits[{i}] == null");
                        continue;
                    }

                    if (!ReferenceEquals(exit.Entry, fork))
                        errors.Add($"{fork.name}: Exits[{i}] ('{exit.name}').Entry does not point to this fork");
                }

                // Lane coverage by exitFirstLane + exitLaneCount without gaps and overlaps.
                if (fork.exitFirstLane == null || fork.exitLaneCount == null ||
                    fork.exitFirstLane.Length != fork.Exits.Length ||
                    fork.exitLaneCount.Length != fork.Exits.Length)
                {
                    errors.Add($"{fork.name}: exitFirstLane/exitLaneCount must have length Exits.Length ({fork.Exits.Length})");
                }
                else
                {
                    int lanes = fork.LaneCount;
                    if (lanes <= 0)
                    {
                        errors.Add($"{fork.name}: LaneCount <= 0, cannot check lane coverage");
                    }
                    else
                    {
                        int[] coverage = new int[lanes];

                        for (int i = 0; i < fork.Exits.Length; i++)
                        {
                            int first = fork.exitFirstLane[i];
                            int count = fork.exitLaneCount[i];

                            if (count <= 0)
                            {
                                errors.Add($"{fork.name}: exit {i} has non-positive exitLaneCount ({count})");
                                continue;
                            }

                            if (first < 0 || first + count > lanes)
                                errors.Add($"{fork.name}: exit {i} lane range [{first}, {first + count}) outside [0, {lanes})");

                            int from = Mathf.Max(0, first);
                            int to = Mathf.Min(lanes, first + count);
                            for (int l = from; l < to; l++) coverage[l]++;
                        }

                        for (int l = 0; l < lanes; l++)
                        {
                            if (coverage[l] == 0)
                                errors.Add($"{fork.name}: lane {l} is not covered by any exit (gap)");
                            else if (coverage[l] > 1)
                                errors.Add($"{fork.name}: lane {l} is covered by {coverage[l]} exits (overlap)");
                        }
                    }
                }
            }
        }

        // ---------------------------------------------------------------------
        // 3. RoadMergeEntryNode specific
        // ---------------------------------------------------------------------
        private static void ValidateMerges(RoadPathNode[] allNodes, List<string> errors)
        {
            foreach (RoadPathNode node in allNodes)
            {
                if (!(node is RoadMergeEntryNode merge)) continue;

                if (merge.Entries == null || merge.Entries.Length == 0)
                {
                    errors.Add($"{merge.name}: Entries is empty");
                    continue;
                }

                for (int i = 0; i < merge.Entries.Length; i++)
                {
                    RoadMergeExitNode entry = merge.Entries[i];
                    if (entry == null)
                    {
                        errors.Add($"{merge.name}: Entries[{i}] == null");
                        continue;
                    }

                    if (!ReferenceEquals(entry.Merge, merge))
                        errors.Add($"{merge.name}: Entries[{i}] ('{entry.name}').Merge does not point to this merge");
                }
            }
        }

        // ---------------------------------------------------------------------
        // 4. Graph connectivity: cycle detection (Road-only, no MapRegion)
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
            if (node is RoadForkEntryNode fork)
            {
                if (fork.Exits != null)
                {
                    foreach (RoadForkExitNode exit in fork.Exits)
                        yield return exit;
                }
                yield break;
            }

            if (node is RoadMergeExitNode mergeExit)
            {
                yield return mergeExit.Merge;
                yield break;
            }

            yield return node.nextRoad;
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