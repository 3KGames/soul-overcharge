using System.Collections.Generic;
using Dreamteck.Splines;
using Game.Road.Runtime.Components;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Game.Road.Tests.PlayMode
{
    /// <summary>
    /// Вешается на корень Test-префаба, внутри которого вручную собраны MapRegion и поставлены враги.
    /// </summary>
    public sealed class RoadTestCase : MonoBehaviour
    {
        [Header("Finish Condition")]
        [Tooltip("Последний узел дороги, до конца которого должен доехать враг. " +
                 "Если оставить пустым — автоматически берётся последний тупиковый RoadPathNode в префабе.")]
        public RoadPathNode finishNode;

        [Tooltip("За сколько метров до конца finishNode засчитывать финиш.")]
        [Min(0.5f)] public float endThresholdMeters = 4f;

        [Header("Simulation")]
        [Min(1f)] public float maxDurationSeconds = 15f;
        [Range(0.25f, 10f)] public float simulationTimeScale = 1f;

        [Header("Runtime Checks (проверки на каждом шаге физики)")]
        [Tooltip("На сколько метров машина может вылезти за край дороги до падения теста.")]
        [Min(0f)] public float maxRoadEdgeTolerance = 1.0f;

        [Tooltip("Максимальный допустимый угол крена/переворота корпуса (в градусах).")]
        [Range(15f, 120f)] public float maxTiltAngleDeg = 65f;

        [Tooltip("Падать ли тест, если машина потеряла привязку к дороге (HasRoad == false).")]
        public bool requireRoadAtAllTimes = true;

        /// <summary>
        /// Возвращает назначенный finishNode или автоматически находит последний узел без NextRoads.
        /// </summary>
        public RoadPathNode ResolveFinishNode()
        {
            if (finishNode != null) return finishNode;

            var allNodes = GetComponentsInChildren<RoadPathNode>(true);
            for (int i = allNodes.Length - 1; i >= 0; i--)
            {
                var n = allNodes[i];
                if (n != null && (n.NextRoads == null || n.NextRoads.Length == 0))
                    return n;
            }

            return allNodes.Length > 0 ? allNodes[allNodes.Length - 1] : null;
        }

#if UNITY_EDITOR
        [ContextMenu("Auto-Link RoadPathNodes By Proximity")]
        private void AutoLinkRoadPathNodes()
        {
            const float maxGap = 2.0f;
            var splines = GetComponentsInChildren<SplineComputer>(true);
            for (int i = 0; i < splines.Length; i++)
                splines[i].RebuildImmediate(true, true);

            var nodes = GetComponentsInChildren<RoadPathNode>(true);
            int addedLinks = 0;

            for (int i = 0; i < nodes.Length; i++)
            {
                var a = nodes[i];
                if (a == null || a.Spline == null) continue;
                Vector3 aEnd = a.Spline.Evaluate(1.0).position;

                for (int j = 0; j < nodes.Length; j++)
                {
                    if (i == j) continue;
                    var b = nodes[j];
                    if (b == null || b.Spline == null) continue;

                    Vector3 bStart = b.Spline.Evaluate(0.0).position;
                    if (Vector3.Distance(aEnd, bStart) > maxGap) continue;

                    var nexts = a.NextRoads != null ? new List<RoadPathNode>(a.NextRoads) : new List<RoadPathNode>();
                    if (!nexts.Contains(b))
                    {
                        nexts.Add(b);
                        a.NextRoads = nexts.ToArray();
                        EditorUtility.SetDirty(a);
                        addedLinks++;
                    }

                    var prevs = b.PreviousRoads != null ? new List<RoadPathNode>(b.PreviousRoads) : new List<RoadPathNode>();
                    if (!prevs.Contains(a))
                    {
                        prevs.Add(a);
                        b.PreviousRoads = prevs.ToArray();
                        EditorUtility.SetDirty(b);
                    }
                }
            }

            Debug.Log($"[RoadTestCase] '{name}': добавлено связей между RoadPathNode: {addedLinks}", this);
        }

        private void OnDrawGizmos()
        {
            RoadPathNode target = ResolveFinishNode();
            if (target == null || target.Spline == null || target.Length <= 0.01f) return;

            float finishDist = Mathf.Max(0f, target.Length - endThresholdMeters);
            SplineSample sample = target.SampleAtDistance(finishDist, Spline.Direction.Forward);
            var (leftW, rightW) = target.GetRoadWidthAt(finishDist);

            Vector3 leftEdge = sample.position - sample.right * leftW;
            Vector3 rightEdge = sample.position + sample.right * rightW;

            Gizmos.color = new Color(0.2f, 1f, 0.4f, 0.95f);
            Gizmos.DrawLine(leftEdge, rightEdge);
            Gizmos.DrawWireSphere(sample.position, 0.8f);
        }
#endif
    }
}
