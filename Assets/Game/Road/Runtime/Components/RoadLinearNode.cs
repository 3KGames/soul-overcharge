using System.Collections.Generic;
using Game.Common.Runtime;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Game.Road.Runtime.Components
{
    /// <summary>
    /// Linear road graph node: PreviousRoad → NextRoad
    /// Uses base class previousRoad/nextRoad fields directly.
    /// </summary>
    public class RoadLinearNode : RoadPathNode
    {
        public override IRoadPath PreviousPath => previousRoad;
        public override IRoadPath NextPath => nextRoad;

        public override IEnumerable<IRoadPath> GetNextPaths(int laneIndex)
        {
            if (nextRoad != null) yield return nextRoad;
        }

        public override bool TryGetNextPath(int laneIndex, out IRoadPath nextPath)
        {
            // Accept any IRoadPath as next (linear, fork entry, merge entry, etc.)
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

            // Draw connection to next road
            if (nextRoad != null && nextRoad.Spline != null && Spline != null)
            {
                Game.Road.Runtime.Debug.RoadGizmos.DrawSplineConnection(Spline, nextRoad.Spline, new Color(0f, 0.8f, 1f, 0.9f), 5f);
            }

            // Draw connection from previous road
            if (previousRoad != null && previousRoad.Spline != null && Spline != null)
            {
                Game.Road.Runtime.Debug.RoadGizmos.DrawSplineConnection(previousRoad.Spline, Spline, new Color(0f, 0.8f, 1f, 0.9f), 5f);
            }
        }
#endif
    }
}
