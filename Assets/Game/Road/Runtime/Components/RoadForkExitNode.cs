using System.Collections.Generic;
using Game.Common.Runtime;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Game.Road.Runtime.Components
{
    /// <summary>
    /// One branch after fork (fork exit). Has a reference to ForkEntry and its own spline/laneCount.
    /// Traffic: ForkEntry → this → nextRoad
    /// </summary>
    public class RoadForkExitNode : RoadPathNode
    {
        [Header("Fork Reference")]
        public RoadForkEntryNode Entry;

        public override IRoadPath PreviousPath => Entry ?? previousRoad;
        public override IRoadPath NextPath => nextRoad;

        public override IEnumerable<IRoadPath> GetNextPaths(int laneIndex)
        {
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

            // Draw connection to next segment
            if (nextRoad != null && nextRoad.Spline != null && Spline != null)
            {
                Game.Road.Runtime.Debug.RoadGizmos.DrawSplineConnection(Spline, nextRoad.Spline, new Color(0f, 0.8f, 1f, 0.9f), 5f);
            }

            // Draw connection from fork entry
            var entryNode = Entry ?? previousRoad as RoadForkEntryNode;
            if (entryNode != null && entryNode.Spline != null && Spline != null)
            {
                Game.Road.Runtime.Debug.RoadGizmos.DrawSplineConnection(entryNode.Spline, Spline, Color.magenta, 5f);
            }
        }
#endif
    }
}
