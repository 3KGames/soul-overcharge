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
    /// Fork entry: 1→N. Contains an array of ForkExitNode outputs.
    /// Traffic: previousRoad → this → Exits[]
    /// </summary>
    public class RoadForkEntryNode : RoadPathNode
    {
        [Header("Fork Exits (one per branch)")]
        public RoadForkExitNode[] Exits = Array.Empty<RoadForkExitNode>();

        [Header("Lane Mapping: per exit -> entry lane range")]
        public int[] exitFirstLane = Array.Empty<int>();
        public int[] exitLaneCount = Array.Empty<int>();

        public override IRoadPath PreviousPath => previousRoad;
        public override IRoadPath NextPath => null; // Multiple exits

#if UNITY_EDITOR
        protected override void OnDrawGizmosSelected()
        {
            base.OnDrawGizmosSelected();

            if (Exits != null && Spline != null)
            {
                using (new Handles.DrawingScope(Color.magenta))
                {
                    Vector3 entryEnd = Spline.Evaluate(1).position;
                    foreach (var exit in Exits)
                        if (exit != null && exit.Spline != null)
                            Handles.DrawAAPolyLine(5f, entryEnd, exit.Spline.Evaluate(0).position);
                }
            }
        }
#endif

        /// <summary>
        /// Configures the fork node: assigns exits, lane mapping, and initializes laneCount/laneWidth.
        /// </summary>
        public void Configure(RoadForkExitNode[] exits, int[] firstLanes, int[] laneCounts, float laneWidth)
        {
            Exits = exits ?? Array.Empty<RoadForkExitNode>();
            exitFirstLane = firstLanes ?? Array.Empty<int>();
            exitLaneCount = laneCounts ?? Array.Empty<int>();

            int totalExitLanes = 0;
            foreach (var c in exitLaneCount) totalExitLanes += c;

            // Initialize this node with total exit lanes (entry lanes)
            Initialize(totalExitLanes, laneWidth);

            for (int i = 0; i < Exits.Length; i++)
            {
                var exit = Exits[i];
                if (exit == null) continue;

                int lanes = i < exitLaneCount.Length ? exitLaneCount[i] : 1;
                exit.Initialize(lanes, laneWidth);
                exit.Entry = this;
                exit.previousRoad = this;
            }
        }

        public override IEnumerable<IRoadPath> GetNextPaths(int laneIndex)
        {
            if (Exits == null || exitFirstLane == null) yield break;

            for (int i = 0; i < Exits.Length; i++)
            {
                if (Exits[i] == null) continue;
                if (i >= exitFirstLane.Length) continue;

                int first = exitFirstLane[i];
                int count = i < exitLaneCount.Length ? exitLaneCount[i] : 1;

                if (laneIndex >= first && laneIndex < first + count)
                    yield return Exits[i];
            }
        }

        public override bool TryGetNextPath(int laneIndex, out IRoadPath nextPath)
        {
            if (Exits != null && exitFirstLane != null && exitLaneCount != null)
            {
                int count = Mathf.Min(Exits.Length, Mathf.Min(exitFirstLane.Length, exitLaneCount.Length));

                for (int i = 0; i < count; i++)
                {
                    if (laneIndex >= exitFirstLane[i] && laneIndex < exitFirstLane[i] + exitLaneCount[i])
                    {
                        if (Exits[i] != null)
                        {
                            nextPath = Exits[i];
                            return true;
                        }
                    }
                }
            }

            nextPath = null;
            return false;
        }
    }
}
