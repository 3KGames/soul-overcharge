// IRoadPath — contract of a road path segment (node).
// Verified for Task 8.1: every member used through IRoadPath in
// RoadDebugVisualizer.cs and other consumers is declared here, and every
// RoadPathNode subclass implements the contract.
// This interface is the contract for RoadDebugVisualizer (gizmos)
// and for traffic navigation (lookahead/backtracking across segment boundaries).
using Dreamteck.Splines;
using System.Collections.Generic;
using UnityEngine;

namespace Game.Common.Runtime
{
    /// <summary>
    /// Contract of a road path segment. Implemented by RoadPathNode and all its subclasses.
    /// Used by RoadDebugVisualizer (gizmos) and by traffic navigation code.
    /// </summary>
    public interface IRoadPath
    {
        /// <summary>
        /// Samples the spline at the given distance from the segment start.
        /// Contract for RoadDebugVisualizer (road width / lane sampling) and for traffic navigation (lookahead across segment boundaries).
        /// </summary>
        SplineSample SampleAtDistance(float distance, Spline.Direction dir = Spline.Direction.Forward);

        /// <summary>
        /// Length of the segment in meters.
        /// Contract for RoadDebugVisualizer (loop bounds) and for traffic navigation.
        /// </summary>
        float Length { get; }

        /// <summary>
        /// Road width at the given distance: (left edge, right edge) relative to the spline center, in meters.
        /// Contract for RoadDebugVisualizer (edge gizmos) and for traffic navigation (lateral clamping).
        /// </summary>
        (float left, float right) GetRoadWidthAt(float distance);

        /// <summary>
        /// Lateral offset of the lane center relative to the spline, in meters, at the given distance.
        /// Uses per-tile road-center offset (half-lane units) so spline may be at road center,
        /// between lanes, or off-center.
        /// </summary>
        float GetLaneOffset(int laneIndex, float distance);

        /// <summary>
        float LaneWidth { get; }

        /// <summary>
        /// All next links of this node, ordered left-to-right.
        /// For linear nodes there is at most one next link; for fork nodes several.
        /// Contract for graph traversal (walking next links) and for lane-based routing
        /// (selection between links via TryGetNextPath / GetNextPaths).
        /// </summary>
        IReadOnlyList<IRoadPath> NextPaths { get; }

        /// <summary>
        /// All previous links of this node, ordered.
        /// Contract for backward navigation (moving back across segment boundaries).
        /// </summary>
        IReadOnlyList<IRoadPath> PreviousPaths { get; }

        /// <summary>
        /// Attempts to get the next segment for the given lane, if one exists.
        /// Contract for traffic navigation (cross-segment lookahead via TrySampleAtDistanceWithLookahead).
        /// </summary>
        bool TryGetNextPath(int laneIndex, out IRoadPath nextPath);

        /// <summary>
        /// Returns all next segments for the given lane (0..N for fork/merge nodes).
        /// Contract for traffic navigation (SplineFollower follows GetNextPaths to cross the segment boundary).
        /// </summary>
        IEnumerable<IRoadPath> GetNextPaths(int laneIndex);

        /// <summary>
        /// Closest sample on the spline to the given world position.
        /// Contract for RoadDebugVisualizer (player projection gizmo) and for traffic navigation.
        /// </summary>
        SplineSample GetClosestSample(Vector3 worldPosition);

        /// <summary>
        /// Lane index under the given world position (projection onto the spline → nearest lane).
        /// Contract for RoadDebugVisualizer (player lane gizmo) and for traffic navigation (vehicle lane assignment).
        /// </summary>
        int GetLaneAtPosition(Vector3 worldPosition);

        /// <summary>
        /// Whether the lane is active at the given distance (accounts for narrowing/widening).
        /// Contract for RoadDebugVisualizer (lane gizmo skipping inactive stretches) and for traffic navigation (lane change validation).
        /// </summary>
        bool IsLaneActiveAt(int laneIndex, float distance);
    }
}
