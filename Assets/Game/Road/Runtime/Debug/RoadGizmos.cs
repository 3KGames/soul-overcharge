#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
using Dreamteck.Splines;

namespace Game.Road.Runtime.Debug
{
    /// <summary>
    /// Shared gizmo helpers for road graph visualization.
    /// Editor-only.
    /// </summary>
    public static class RoadGizmos
    {
        /// <summary>
        /// Draws a connection between two spline ends (from "from" end to "to" start).
        /// </summary>
        public static void DrawSplineConnection(
            SplineComputer from,
            SplineComputer to,
            Color color,
            float thickness = 5f)
        {
            if (from == null || to == null) return;
            using (new Handles.DrawingScope(color))
            {
                Handles.DrawAAPolyLine(thickness, from.Evaluate(1).position, to.Evaluate(0).position);
            }
        }
    }
}
#endif
