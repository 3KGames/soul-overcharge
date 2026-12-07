using System;
using System.Collections.Generic;
using Game.Common.Runtime;
using Dreamteck.Splines;
using UnityEngine;
using NaughtyAttributes;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Game.Road.Runtime.Components
{
    /// <summary>
    /// Base road graph node. Stores spline, lanes, and edge profiles.
    /// Routing (GetNextPaths/TryGetNextPath) is implemented by subclasses.
    /// </summary>
    public abstract class RoadPathNode : MonoBehaviour, IRoadPath
    {
        [Header("Spline")]
        public SplineComputer spline;

        [Header("Topology (baked)")]
        [SerializeField, ReadOnly] private float _roadLength;
        [SerializeField, ReadOnly] private int _laneCount;
        [SerializeField, ReadOnly] private int[] _leftEdgeProfile;
        [SerializeField, ReadOnly] private int[] _rightEdgeProfile;
        [SerializeField, ReadOnly] private float _laneWidth = 3.5f;

        [Header("Connections")]
        public RoadPathNode previousRoad;
        public RoadPathNode nextRoad;

        private bool _warnedNoProfiles;

        public SplineComputer Spline => spline;
        public float Length => _roadLength;
        public float LaneWidth => _laneWidth;
        public int LaneCount => _laneCount;
        public int[] LeftEdgeProfile => _leftEdgeProfile;
        public int[] RightEdgeProfile => _rightEdgeProfile;

        public virtual IRoadPath PreviousPath => previousRoad;
        public virtual IRoadPath NextPath => nextRoad;

        protected bool HasProfiles =>
            _leftEdgeProfile != null && _rightEdgeProfile != null && _leftEdgeProfile.Length > 0;

        public void Awake()
        {
            if (spline == null) spline = GetComponent<SplineComputer>();
            if (spline == null)
            {
                UnityEngine.Debug.LogError($"[RoadPathNode] {name}: spline not assigned and not found on GameObject. Node will not function.", this);
                return;
            }
            _roadLength = spline.CalculateLength();
        }

        public virtual void Initialize(int laneCount, float laneWidth)
        {
            if (laneCount <= 0)
            {
                UnityEngine.Debug.LogError($"[RoadPathNode] {name}: Initialize called with laneCount <= 0 ({laneCount}). Node will not function.", this);
                return;
            }
            if (laneWidth <= 0f)
            {
                UnityEngine.Debug.LogError($"[RoadPathNode] {name}: Initialize called with laneWidth <= 0 ({laneWidth}). Node will not function.", this);
                return;
            }

            _laneCount = laneCount;
            _laneWidth = laneWidth;
            if (spline != null) _roadLength = spline.CalculateLength();
        }

        public virtual void SetProfiles(int[] left, int[] right)
        {
            _leftEdgeProfile = left;
            _rightEdgeProfile = right;
        }

        public SplineSample SampleAtDistance(float distance, Dreamteck.Splines.Spline.Direction dir = Dreamteck.Splines.Spline.Direction.Forward)
        {
            if (spline == null) return default;
            double percent = spline.Travel(0, distance, dir);
            return spline.Evaluate(percent);
        }

        public (float left, float right) GetRoadWidthAt(float distance)
        {
            float halfLane = _laneWidth * 0.5f;

            if (!HasProfiles || Length <= 0f)
            {
                WarnIfNoProfiles();
                float halfWidth = _laneWidth * (_laneCount - 1) * 0.5f + halfLane;
                return (halfWidth, halfWidth);
            }

            float tileLen = Length / _leftEdgeProfile.Length;
            int tile = Mathf.Clamp(Mathf.FloorToInt(distance / tileLen), 0, _leftEdgeProfile.Length - 1);

            int leftmostActive = Mathf.Clamp(_leftEdgeProfile[tile], 0, _laneCount - 1);
            int rightmostActive = Mathf.Clamp(_rightEdgeProfile[tile], 0, _laneCount - 1);

            float centerLane = (_laneCount - 1) * 0.5f;
            float leftEdge = (leftmostActive - centerLane) * _laneWidth - halfLane;
            float rightEdge = (rightmostActive - centerLane) * _laneWidth + halfLane;

            return (-leftEdge, rightEdge);
        }

        public float GetLaneOffset(int laneIndex)
        {
            if (laneIndex < 0 || laneIndex >= _laneCount)
                throw new System.ArgumentOutOfRangeException(nameof(laneIndex),
                    $"laneIndex {laneIndex} out of range [0, {_laneCount - 1}]");
            float centerLane = (_laneCount - 1) * 0.5f;
            return (laneIndex - centerLane) * _laneWidth;
        }

        public abstract System.Collections.Generic.IEnumerable<IRoadPath> GetNextPaths(int laneIndex);

        public abstract bool TryGetNextPath(int laneIndex, out IRoadPath nextPath);

        public SplineSample GetClosestSample(Vector3 worldPosition)
        {
            if (spline == null) return default;
            return spline.Project(worldPosition);
        }

        public int GetLaneAtPosition(Vector3 worldPosition)
        {
            var sample = GetClosestSample(worldPosition);
            if (sample.forward.sqrMagnitude < 0.001f) return 0;

            Vector3 toPos = worldPosition - sample.position;
            float lateral = Vector3.Dot(toPos, sample.right);

            float distance = (float)(sample.percent * Length);
            int bestLane = 0;
            float bestDist = float.MaxValue;

            for (int i = 0; i < _laneCount; i++)
            {
                if (!IsLaneActiveAt(i, distance)) continue;
                float laneCenter = GetLaneOffset(i);
                float dist = Mathf.Abs(lateral - laneCenter);
                if (dist < bestDist)
                {
                    bestDist = dist;
                    bestLane = i;
                }
            }
            return bestLane;
        }

        public bool IsLaneActiveAt(int laneIndex, float distance)
        {
            if (laneIndex < 0 || laneIndex >= _laneCount) return false;

            if (!HasProfiles || Length <= 0f)
            {
                WarnIfNoProfiles();
                return true;
            }

            float tileLen = Length / _leftEdgeProfile.Length;
            int tile = Mathf.Clamp(Mathf.FloorToInt(distance / tileLen), 0, _leftEdgeProfile.Length - 1);
            return laneIndex >= _leftEdgeProfile[tile] && laneIndex <= _rightEdgeProfile[tile];
        }

        private void WarnIfNoProfiles()
        {
            if (HasProfiles || _warnedNoProfiles) return;
            _warnedNoProfiles = true;
            UnityEngine.Debug.LogWarning($"[RoadPathNode] {name}: edge profiles are not baked, falling back to full width", this);
        }

#if UNITY_EDITOR
        protected virtual void OnDrawGizmosSelected()
        {
            if (spline == null || _laneCount <= 0) return;

            float thick = 5f;
            float thin = 2.5f;

            using (new Handles.DrawingScope(new Color(0.3f, 1f, 0.3f, 0.8f)))
            {
                DrawSplineWireHandles(spline, 30, thick);
            }

            if (HasProfiles)
            {
                using (new Handles.DrawingScope(new Color(1f, 0.5f, 0f, 0.9f)))
                {
                    float tileLen = Length / _leftEdgeProfile.Length;
                    var leftPoints = new List<Vector3>();
                    var rightPoints = new List<Vector3>();

                    for (int i = 0; i <= _leftEdgeProfile.Length; i++)
                    {
                        float d = Mathf.Min(i * tileLen, Length);
                        var s = SampleAtDistance(d);
                        var (left, right) = GetRoadWidthAt(d);

                        leftPoints.Add(s.position - s.right * left);
                        rightPoints.Add(s.position + s.right * right);
                    }

                    Handles.DrawAAPolyLine(thick, leftPoints.ToArray());
                    Handles.DrawAAPolyLine(thick, rightPoints.ToArray());
                }
            }
            else
            {
                using (new Handles.DrawingScope(new Color(1f, 0.5f, 0f, 0.7f)))
                {
                    float halfWidth = _laneWidth * (_laneCount - 1) / 2f + _laneWidth * 0.5f;
                    DrawSplineOffsetHandles(spline, -halfWidth, 30, thick);
                    DrawSplineOffsetHandles(spline, halfWidth, 30, thick);
                }
            }

            using (new Handles.DrawingScope(new Color(0f, 1f, 0f, 0.9f)))
            {
                float gizmoTileLen = HasProfiles ? Length / _leftEdgeProfile.Length : Length / 10f;

                for (int lane = 0; lane < _laneCount; lane++)
                {
                    var run = new List<Vector3>();
                    for (float d = 0; d <= Length; d += gizmoTileLen)
                    {
                        float dist = Mathf.Min(d, Length);
                        if (!IsLaneActiveAt(lane, dist))
                        {
                            if (run.Count > 1) Handles.DrawAAPolyLine(thin, run.ToArray());
                            run.Clear();
                            continue;
                        }
                        var s = SampleAtDistance(dist);
                        run.Add(s.position + s.right * GetLaneOffset(lane));
                    }
                    if (run.Count > 1) Handles.DrawAAPolyLine(thin, run.ToArray());
                }
            }
        }

        private void DrawSplineWireHandles(SplineComputer spline, int segments, float thickness)
        {
            var points = new Vector3[segments + 1];
            for (int i = 0; i <= segments; i++)
            {
                double p = (double)i / segments;
                points[i] = spline.Evaluate(p).position;
            }
            Handles.DrawAAPolyLine(thickness, points);
        }

        private void DrawSplineOffsetHandles(SplineComputer spline, float offset, int segments, float thickness)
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
#endif
    }
}
