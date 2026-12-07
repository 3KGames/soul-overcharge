using System;
using System.Collections.Generic;
using Game.Common.Runtime;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Game.Road.Runtime.Components
{
    /// <summary>
    /// Merge entry: N→1. Contains an array of MergeExitNode inputs.
    /// Traffic: MergeExitNode[] → this → nextRoad
    /// </summary>
    public class RoadMergeEntryNode : RoadPathNode
    {
        [Header("Merge Entries (one per incoming branch)")]
        public RoadMergeExitNode[] Entries = Array.Empty<RoadMergeExitNode>();

        public override IRoadPath PreviousPath => null; // Multiple inputs
        public override IRoadPath NextPath => nextRoad;

        public override IEnumerable<IRoadPath> GetNextPaths(int laneIndex)
        {
            // All lanes merge to single exit
            if (nextRoad != null) yield return nextRoad;
        }

        public override bool TryGetNextPath(int laneIndex, out IRoadPath nextPath)
        {
            if (nextRoad != null)
            {
                nextPath = nextRoad;
                return true;
            }
            nextPath = null;
            return false;
        }

#if UNITY_EDITOR
        protected override void OnDrawGizmosSelected()
        {
            base.OnDrawGizmosSelected();

            // Draw connections from entries
            if (Entries != null && Spline != null)
            {
                foreach (var entry in Entries)
                    if (entry != null && entry.Spline != null)
                        Game.Road.Runtime.Debug.RoadGizmos.DrawSplineConnection(entry.Spline, Spline, Color.cyan, 5f);
            }

            // Draw connection to next segment
            if (nextRoad != null && nextRoad.Spline != null && Spline != null)
            {
                Game.Road.Runtime.Debug.RoadGizmos.DrawSplineConnection(Spline, nextRoad.Spline, new Color(0f, 0.8f, 0.9f), 5f);
            }
        }
#endif

        /// <summary>
        /// Configures the merge node: assigns inputs and initializes laneCount/laneWidth.
        /// LaneCount for N→1 merge equals the LaneCount of the next node (nextRoad), not the sum of inputs.
        /// </summary>
        /// <param name="entries">Array of input branches (MergeExitNode). Must not contain null.</param>
        /// <param name="laneWidth">Lane width in meters. Must be > 0.</param>
        public void Configure(RoadMergeExitNode[] entries, float laneWidth)
        {
            if (entries == null)
                throw new System.ArgumentNullException(nameof(entries), "Entries cannot be null");
            if (laneWidth <= 0f)
                throw new System.ArgumentOutOfRangeException(nameof(laneWidth), $"laneWidth must be > 0 (currently {laneWidth})");

            Entries = entries ?? Array.Empty<RoadMergeExitNode>();

            // For N→1 merge, LaneCount equals the output lane (nextRoad), not the sum of inputs.
            int outputLaneCount = nextRoad != null ? nextRoad.LaneCount : 1;
            if (nextRoad == null)
                UnityEngine.Debug.LogWarning($"[RoadMergeEntryNode] {name}: nextRoad not assigned, LaneCount will be 1 (default). Set nextRoad before calling Configure.", this);

            // Initialize this node with output lane count
            Initialize(outputLaneCount, laneWidth);

            for (int i = 0; i < Entries.Length; i++)
            {
                var entry = Entries[i];
                if (entry == null) continue;

                entry.Merge = this;
                // entry.previousRoad already set when the incoming segment was placed
            }
        }
    }
}
