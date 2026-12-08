#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using Dreamteck.Splines;
using Game.Road.Runtime.Components;
using UnityEditor;
using UnityEngine;

namespace Game.Road.Runtime.Debug
{
    /// <summary>
    /// Shared gizmo helpers and editor visualization for road graph nodes.
    /// Editor-only.
    /// </summary>
    public static class RoadGizmos
    {
        private const float ThickLine = 5f;
        private const float ThinLine = 2.5f;
        private const int DefaultSegments = 30;

		private static readonly Color CenterLineColor = new Color(0.4f, 0.4f, 1f, 1f);
		private static readonly Color EdgeColor = new Color(1f, 0.5f, 0f, 0.9f);
		private static readonly Color LaneColor = new Color(0f, 1f, 0f, 0.9f);
		private static readonly Color ConnectionColor = new Color(0f, 0.8f, 1f, 0.9f);

        /// <summary>
        /// Draws a connection between two spline ends (from "from" end to "to" start).
        /// </summary>
        public static void DrawSplineConnection(
            SplineComputer from,
            SplineComputer to,
            Color color,
            float thickness = ThickLine)
        {
            if (from == null || to == null) return;
            using (new Handles.DrawingScope(color))
            {
                Handles.DrawAAPolyLine(thickness, from.Evaluate(1).position, to.Evaluate(0).position);
            }
        }

        [DrawGizmo(GizmoType.Selected)]
        private static void DrawSelectedNodeGizmos(RoadPathNode node, GizmoType gizmoType)
        {
            if (node == null || node.Spline == null || node.Length <= 0f) return;

            bool hasProfiles = HasProfiles(node);

            DrawCenterLine(node, hasProfiles);
            DrawRoadEdges(node, hasProfiles);
            DrawActiveLanes(node, hasProfiles);
            DrawNodeConnections(node);
        }

        private static void DrawCenterLine(RoadPathNode node, bool hasProfiles)
        {
            using (new Handles.DrawingScope(CenterLineColor))
            {
                if (hasProfiles)
                {
                    int tiles = node.LeftEdgeProfile.Length;
                    float tileLen = node.Length / tiles;
                    var centerPoints = new List<Vector3>(tiles + 1);

                    for (int i = 0; i <= tiles; i++)
                    {
                        float d = Mathf.Min(i * tileLen, node.Length);
                        var s = node.SampleAtDistance(d);
                        float centerOffset = GetRoadCenterOffset(node, d);
                        centerPoints.Add(s.position + s.right * centerOffset);
                    }

                    Handles.DrawAAPolyLine(ThickLine, centerPoints.ToArray());
                }
                else
                {
                    DrawSplineWireHandles(node.Spline, DefaultSegments, ThickLine);
                }
            }
        }

        private static void DrawRoadEdges(RoadPathNode node, bool hasProfiles)
        {
            if (hasProfiles)
            {
                using (new Handles.DrawingScope(EdgeColor))
                {
                    int tiles = node.LeftEdgeProfile.Length;
                    float tileLen = node.Length / tiles;
                    var leftPoints = new List<Vector3>(tiles + 1);
                    var rightPoints = new List<Vector3>(tiles + 1);

                    for (int i = 0; i <= tiles; i++)
                    {
                        float d = Mathf.Min(i * tileLen, node.Length);
                        var s = node.SampleAtDistance(d);
                        var (left, right) = node.GetRoadWidthAt(d);

                        leftPoints.Add(s.position - s.right * left);
                        rightPoints.Add(s.position + s.right * right);
                    }

                    Handles.DrawAAPolyLine(ThickLine, leftPoints.ToArray());
                    Handles.DrawAAPolyLine(ThickLine, rightPoints.ToArray());
                }
            }
            else
            {
                using (new Handles.DrawingScope(EdgeColor))
                {
                    float halfWidth = node.LaneWidth * 0.5f;
                    DrawSplineOffsetHandles(node.Spline, -halfWidth, DefaultSegments, ThickLine);
                    DrawSplineOffsetHandles(node.Spline, halfWidth, DefaultSegments, ThickLine);
                }
            }
        }

        private static void DrawActiveLanes(RoadPathNode node, bool hasProfiles)
        {
            using (new Handles.DrawingScope(LaneColor))
            {
                float gizmoTileLen = hasProfiles
                    ? node.Length / Math.Max(1, node.LeftEdgeProfile.Length)
                    : node.Length / 10f;

                GetLaneRangeFromProfiles(node, out int minLane, out int maxLane);

                for (int lane = minLane; lane <= maxLane; lane++)
                {
                    var run = new List<Vector3>();
                    for (float d = 0f; d <= node.Length; d += gizmoTileLen)
                    {
                        float dist = Mathf.Min(d, node.Length);
                        if (!node.IsLaneActiveAt(lane, dist))
                        {
                            if (run.Count > 1) Handles.DrawAAPolyLine(ThinLine, run.ToArray());
                            run.Clear();
                            continue;
                        }

                        var s = node.SampleAtDistance(dist);
                        run.Add(s.position + s.right * node.GetLaneOffset(lane, dist));
                    }

                    if (run.Count > 1) Handles.DrawAAPolyLine(ThinLine, run.ToArray());
                }
            }
        }

        private static void DrawNodeConnections(RoadPathNode node)
        {
            if (node.NextRoads != null)
            {
                foreach (var next in node.NextRoads)
                {
                    if (next == null || next.Spline == null) continue;
                    DrawSplineConnection(node.Spline, next.Spline, ConnectionColor, ThickLine);
                }
            }

            if (node.PreviousRoads != null)
            {
                foreach (var prev in node.PreviousRoads)
                {
                    if (prev == null || prev.Spline == null) continue;
                    DrawSplineConnection(prev.Spline, node.Spline, ConnectionColor, ThickLine);
                }
            }
        }

        private static bool HasProfiles(RoadPathNode node)
        {
            return node.LeftEdgeProfile != null && node.RightEdgeProfile != null
                && node.LeftEdgeProfile.Length > 0 && node.RightEdgeProfile.Length > 0;
        }

        private static int TileIndexAt(RoadPathNode node, float distance)
        {
            int tiles = Math.Min(node.LeftEdgeProfile.Length, node.RightEdgeProfile.Length);
            float tileLen = node.Length / tiles;
            return Mathf.Clamp(Mathf.FloorToInt(distance / tileLen), 0, tiles - 1);
        }

        private static float GetRoadCenterOffset(RoadPathNode node, float distance)
        {
            var offsets = node.SplineOffsetHalfLanes;
            if (offsets == null || offsets.Length == 0) return 0f;

            int tile = TileIndexAt(node, distance);
            int idx = Mathf.Clamp(tile, 0, offsets.Length - 1);
            return offsets[idx] * (node.LaneWidth * 0.5f);
        }

        private static void GetLaneRangeFromProfiles(RoadPathNode node, out int minLane, out int maxLane)
        {
            minLane = 0;
            maxLane = 0;
            if (!HasProfiles(node)) return;

            minLane = int.MaxValue;
            maxLane = int.MinValue;
            int tiles = Math.Min(node.LeftEdgeProfile.Length, node.RightEdgeProfile.Length);
            for (int i = 0; i < tiles; i++)
            {
                if (node.LeftEdgeProfile[i] < minLane) minLane = node.LeftEdgeProfile[i];
                if (node.RightEdgeProfile[i] > maxLane) maxLane = node.RightEdgeProfile[i];
            }

            if (minLane > maxLane)
            {
                minLane = 0;
                maxLane = 0;
            }
        }

        private static void DrawSplineWireHandles(SplineComputer spline, int segments, float thickness)
        {
            var points = new Vector3[segments + 1];
            for (int i = 0; i <= segments; i++)
            {
                double p = (double)i / segments;
                points[i] = spline.Evaluate(p).position;
            }
            Handles.DrawAAPolyLine(thickness, points);
        }

        private static void DrawSplineOffsetHandles(SplineComputer spline, float offset, int segments, float thickness)
        {
            var points = new Vector3[segments + 1];
            for (int i = 0; i <= segments; i++)
            {
                double p = (double)i / segments;
                var s = spline.Evaluate(p);
                points[i] = s.position + s.right * offset;
            }
            Handles.DrawAAPolyLine(thickness, points);
        }
    }
}
#endif