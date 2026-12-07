using System.Collections.Generic;
using Game.Common.Runtime;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Game.Road.Runtime.Components
{
    /// <summary>
    /// Merge exit node: one branch entering MergeEntry.
    /// Traffic: previousRoad → this → Merge
    /// </summary>
    public class RoadMergeExitNode : RoadPathNode
    {
        [Header("Merge Reference")]
        public RoadMergeEntryNode Merge;

        public override IRoadPath PreviousPath => previousRoad;
        public override IRoadPath NextPath => Merge;

        public override IEnumerable<IRoadPath> GetNextPaths(int laneIndex)
        {
            if (Merge != null) yield return Merge;
        }

        public override bool TryGetNextPath(int laneIndex, out IRoadPath nextPath)
        {
            if (Merge != null)
            {
                nextPath = Merge;
                return true;
            }
            nextPath = null;
            return false;
        }

#if UNITY_EDITOR
        protected override void OnDrawGizmosSelected()
        {
            base.OnDrawGizmosSelected();

            // Draw connection from previous segment
            if (previousRoad != null && previousRoad.Spline != null && Spline != null)
            {
                Game.Road.Runtime.Debug.RoadGizmos.DrawSplineConnection(previousRoad.Spline, Spline, new Color(0f, 0.8f, 1f, 0.9f), 5f);
            }

            // Draw connection to merge
            if (Merge != null && Merge.Spline != null && Spline != null)
            {
                Game.Road.Runtime.Debug.RoadGizmos.DrawSplineConnection(Spline, Merge.Spline, Color.cyan, 5f);
            }
        }
#endif
    }
}
