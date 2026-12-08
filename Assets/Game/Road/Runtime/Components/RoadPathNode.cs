using System;
using System.Collections.Generic;
using Game.Common.Runtime;
using Dreamteck.Splines;
using UnityEngine;
using NaughtyAttributes;

namespace Game.Road.Runtime.Components
{
    /// <summary>
    /// Single road graph node. Linear/fork/merge shapes are represented by the link
    /// arrays (previousRoads / nextRoads). There is no stored lane count:
    /// the number of active lanes at any position is determined by the edge profiles.
    /// EdgeProfile semantics (left/right arrays, local lane indices per node) are unchanged.
    /// </summary>
    public class RoadPathNode : MonoBehaviour, IRoadPath
    {
        [Header("Spline")]
        public SplineComputer spline;

        [Header("Topology (baked)")]
        [SerializeField, ReadOnly] private float _roadLength;
        [SerializeField, ReadOnly] private int[] _leftEdgeProfile;
        [SerializeField, ReadOnly] private int[] _rightEdgeProfile;
        [SerializeField, ReadOnly] private int[] _splineOffsetHalfLanes; // per tile, signed: road center offset from spline in half-lane units
        [SerializeField] private float _laneWidth = 3.5f;

        [Header("Links")]
        [SerializeField] private RoadPathNode[] previousRoads = Array.Empty<RoadPathNode>();
        [SerializeField] private RoadPathNode[] nextRoads = Array.Empty<RoadPathNode>();

        // ------------------------------------------------------------------
        // Properties
        // ------------------------------------------------------------------

        public SplineComputer Spline => spline;
        public float Length => _roadLength;
        public float LaneWidth => _laneWidth;

        public int[] LeftEdgeProfile => _leftEdgeProfile;
        public int[] RightEdgeProfile => _rightEdgeProfile;
        public int[] SplineOffsetHalfLanes => _splineOffsetHalfLanes;

        // Raw link arrays (may contain null entries).
        public RoadPathNode[] NextRoads
        {
            get => nextRoads;
            set => nextRoads = value;
        }

        public RoadPathNode[] PreviousRoads
        {
            get => previousRoads;
            set => previousRoads = value;
        }

        /// <summary>
        /// Next links, in link order (left-to-right).
        /// </summary>
        public IReadOnlyList<IRoadPath> NextPaths => nextRoads ?? Array.Empty<IRoadPath>();

        /// <summary>
        /// Previous links, in link order.
        /// </summary>
        public IReadOnlyList<IRoadPath> PreviousPaths => previousRoads ?? Array.Empty<IRoadPath>();

        // ------------------------------------------------------------------
        // Lifecycle
        // ------------------------------------------------------------------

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

#if UNITY_EDITOR
        private void OnValidate()
        {
            if (spline == null) return;
            _roadLength = spline.CalculateLength();
            EnsureOffsetArray();
        }
#endif

        /// <summary>
        /// Initializes the lane width.
        /// </summary>
        public void Initialize(float laneWidth)
        {
            if (laneWidth <= 0f)
            {
                UnityEngine.Debug.LogError($"[RoadPathNode] {name}: Initialize called with laneWidth <= 0 ({laneWidth}). Node will not function.", this);
                return;
            }

            _laneWidth = laneWidth;
            if (spline != null) _roadLength = spline.CalculateLength();
        }

        public void SetProfiles(int[] left, int[] right, int[] splineOffsetHalfLanes = null)
        {
            _leftEdgeProfile = left;
            _rightEdgeProfile = right;

            int tiles = 0;
            if (left != null) tiles = left.Length;
            else if (right != null) tiles = right.Length;

            if (splineOffsetHalfLanes != null && splineOffsetHalfLanes.Length == tiles)
            {
                _splineOffsetHalfLanes = splineOffsetHalfLanes;
            }
            else
            {
                // Enforce uniform per-tile data: always keep a same-length array (zeros = road center on spline).
                _splineOffsetHalfLanes = tiles > 0 ? new int[tiles] : Array.Empty<int>();
            }
        }

        // ------------------------------------------------------------------
        // Profiles / lanes
        // ------------------------------------------------------------------

        private bool HasProfiles =>
            _leftEdgeProfile != null && _rightEdgeProfile != null
            && _leftEdgeProfile.Length > 0 && _rightEdgeProfile.Length > 0;

        private int TileIndexAt(float distance)
        {
            if (!HasProfiles || Length <= 0f) return 0;
            int tiles = Math.Min(_leftEdgeProfile.Length, _rightEdgeProfile.Length);
            float tileLen = Length / tiles;
            return Mathf.Clamp(Mathf.FloorToInt(distance / tileLen), 0, tiles - 1);
        }

        private void EnsureOffsetArray()
        {
            int tiles = 0;
            if (_leftEdgeProfile != null) tiles = _leftEdgeProfile.Length;
            else if (_rightEdgeProfile != null) tiles = _rightEdgeProfile.Length;

            if (tiles <= 0)
            {
                if (_splineOffsetHalfLanes == null || _splineOffsetHalfLanes.Length != 0)
                    _splineOffsetHalfLanes = Array.Empty<int>();
                return;
            }

            if (_splineOffsetHalfLanes == null || _splineOffsetHalfLanes.Length != tiles)
                _splineOffsetHalfLanes = new int[tiles];
        }

        private float RoadCenterOffsetAtTile(int tile)
        {
            if (_splineOffsetHalfLanes == null || _splineOffsetHalfLanes.Length == 0) return 0f;
            int idx = Mathf.Clamp(tile, 0, _splineOffsetHalfLanes.Length - 1);
            return _splineOffsetHalfLanes[idx] * (_laneWidth * 0.5f);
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
                // Fallback: assume full width based on a single lane.
                return (halfLane, halfLane);
            }

            int tile = TileIndexAt(distance);
            int leftmostActive = _leftEdgeProfile[tile];
            int rightmostActive = _rightEdgeProfile[tile];

            float centerLaneIndex = (leftmostActive + rightmostActive) * 0.5f;
            float roadCenterOffset = RoadCenterOffsetAtTile(tile);

            float leftEdge = roadCenterOffset + (leftmostActive - centerLaneIndex) * _laneWidth - halfLane;
            float rightEdge = roadCenterOffset + (rightmostActive - centerLaneIndex) * _laneWidth + halfLane;

            return (-leftEdge, rightEdge);
        }

        public float GetLaneOffset(int laneIndex, float distance)
        {
            if (!HasProfiles || Length <= 0f)
            {
                return laneIndex * _laneWidth;
            }

            int tile = TileIndexAt(distance);
            int leftmostActive = _leftEdgeProfile[tile];
            int rightmostActive = _rightEdgeProfile[tile];
            float centerLaneIndex = (leftmostActive + rightmostActive) * 0.5f;
            float roadCenterOffset = RoadCenterOffsetAtTile(tile);

            return roadCenterOffset + (laneIndex - centerLaneIndex) * _laneWidth;
        }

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

            if (!HasProfiles || Length <= 0f)
            {
                return 0;
            }

            int tile = TileIndexAt(distance);
            int left = _leftEdgeProfile[tile];
            int right = _rightEdgeProfile[tile];

            int bestLane = left;
            float bestDist = float.MaxValue;

            for (int i = left; i <= right; i++)
            {
                float laneCenter = GetLaneOffset(i, distance);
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
            if (laneIndex < 0) return false;

            if (!HasProfiles || Length <= 0f)
            {
                return true;
            }

            float tileLen = Length / _leftEdgeProfile.Length;
            int tile = Mathf.Clamp(Mathf.FloorToInt(distance / tileLen), 0, _leftEdgeProfile.Length - 1);
            return laneIndex >= _leftEdgeProfile[tile] && laneIndex <= _rightEdgeProfile[tile];
        }

        // ------------------------------------------------------------------
        // Links and routing
        // ------------------------------------------------------------------

        /// <summary>
        /// Routing contract (fork, nextRoads.Length &gt; 1):
        /// nextRoads are ordered left-to-right. The lane is resolved against the
        /// current node's end active lane range (last edge profile tile) and the
        /// start active lane counts of the next nodes (first edge profile tile of
        /// each next node), left-to-right. Sum of the next start-active lane counts
        /// must equal the current end active lane count.
        /// </summary>
        public IEnumerable<IRoadPath> GetNextPaths(int laneIndex)
        {
            if (nextRoads == null || nextRoads.Length == 0) yield break;

            // Count valid nexts and find first non-null
            int validCount = 0;
            IRoadPath firstValid = null;
            foreach (var n in nextRoads)
            {
                if (n != null)
                {
                    validCount++;
                    firstValid ??= n;
                }
            }
            if (validCount == 0) yield break;

            // Linear node: a single next link is returned regardless of the lane.
            if (validCount == 1)
            {
                yield return firstValid;
                yield break;
            }

            // Fork: select the branch for the given lane.
            if (TrySelectNextForFork(laneIndex, out var selected) && selected != null)
            {
                yield return selected;
            }
        }

        public bool TryGetNextPath(int laneIndex, out IRoadPath nextPath)
        {
            nextPath = null;
            if (nextRoads == null || nextRoads.Length == 0) return false;

            // Count valid nexts and find first non-null
            int validCount = 0;
            IRoadPath firstValid = null;
            foreach (var n in nextRoads)
            {
                if (n != null)
                {
                    validCount++;
                    firstValid ??= n;
                }
            }
            if (validCount == 0) return false;

            // Linear node: a single next link is returned regardless of the lane.
            if (validCount == 1)
            {
                nextPath = firstValid;
                return true;
            }

            if (TrySelectNextForFork(laneIndex, out var selected) && selected != null)
            {
                nextPath = selected;
                return true;
            }

            // Safe fallback: first non-null next.
            nextPath = firstValid;
            return true;
        }

        /// <summary>
        /// Selects the next node for a fork (more than one next link) by
        /// laneIndex using the edgeProfile contract described above.
        /// Always returns a non-null fallback (first next) when links exist.
        /// </summary>
        private bool TrySelectNextForFork(int laneIndex, out RoadPathNode selected)
        {
            selected = null;

            if (nextRoads == null || nextRoads.Length == 0) return false;

            // Current node's end active range, from the last edge profile tile.
            if (!TryGetEndActiveRange(out int leftEnd, out int rightEnd))
            {
                UnityEngine.Debug.LogWarning($"[RoadPathNode] {name}: cannot read the end active lane range from edge profiles; falling back to the first next link.", this);
                selected = nextRoads[0];
                return true;
            }

            if (laneIndex < leftEnd || laneIndex > rightEnd)
            {
                UnityEngine.Debug.LogWarning($"[RoadPathNode] {name}: laneIndex {laneIndex} is outside the end active lane range [{leftEnd}, {rightEnd}]; clamping for fork routing.", this);
                laneIndex = Mathf.Clamp(laneIndex, leftEnd, rightEnd);
            }

            // Contract check: sum of the next start-active lane counts
            // must equal the current end active lane count.
            int currentCount = rightEnd - leftEnd + 1;
            int totalStart = 0;
            for (int i = 0; i < nextRoads.Length; i++)
            {
                RoadPathNode next = nextRoads[i];
                int startCount = next != null ? GetStartActiveLaneCount(next) : 0;
                if (startCount > 0) totalStart += startCount;
            }
            if (totalStart != currentCount)
            {
                UnityEngine.Debug.LogWarning($"[RoadPathNode] {name}: fork contract violation: sum of next start-active lanes ({totalStart}) != current end active lanes ({currentCount}).", this);
            }

            // Walk next links left-to-right. The lane's offset within the current
            // end active range picks the branch whose start-active lanes cover it.
            int offset = laneIndex - leftEnd;
            int remaining = offset;
            for (int i = 0; i < nextRoads.Length; i++)
            {
                RoadPathNode next = nextRoads[i];
                if (next == null)
                {
                    UnityEngine.Debug.LogWarning($"[RoadPathNode] {name}: next link {i} is null; skipping for fork routing.", this);
                    continue;
                }

                int startCount = GetStartActiveLaneCount(next);
                if (startCount <= 0)
                {
                    UnityEngine.Debug.LogWarning($"[RoadPathNode] {name}: next node '{next.name}' has no usable start edge profile; fork lane routing may be wrong.", this);
                    continue;
                }

                if (remaining < startCount)
                {
                    selected = next;
                    return true;
                }
                remaining -= startCount;
            }

            // offset not covered by any next start-active range -> safe fallback to the first next.
            selected = nextRoads[0];
            return true;
        }

        /// <summary>
        /// Start active lane count of the given next node: first edge profile tile
        /// active lanes (right[0] - left[0] + 1). Guards against null/empty or
        /// invalid (negative) profile values.
        /// </summary>
        private int GetStartActiveLaneCount(RoadPathNode next)
        {
            if (next == null) return 0;
            if (next._leftEdgeProfile == null || next._leftEdgeProfile.Length == 0 ||
                next._rightEdgeProfile == null || next._rightEdgeProfile.Length == 0)
            {
                return 0;
            }
            int left = next._leftEdgeProfile[0];
            int right = next._rightEdgeProfile[0];
            if (left < 0 || right < left) return 0;
            return right - left + 1;
        }

        /// <summary>
        /// End active lane range of this node, from the last edge profile tile.
        /// Returns false when profiles are missing or invalid (negative values).
        /// </summary>
        private bool TryGetEndActiveRange(out int leftEnd, out int rightEnd)
        {
            leftEnd = 0;
            rightEnd = -1;
            if (!HasProfiles) return false;

            int last = Math.Min(_leftEdgeProfile.Length, _rightEdgeProfile.Length) - 1;
            if (last < 0) return false;

            leftEnd = _leftEdgeProfile[last];
            rightEnd = _rightEdgeProfile[last];
            if (leftEnd < 0 || rightEnd < leftEnd) return false;
            return true;
        }
    }
}