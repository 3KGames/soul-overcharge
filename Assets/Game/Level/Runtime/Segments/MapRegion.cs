using System;
using System.Collections.Generic;
using System.Linq;
using Game.Enemies.Vehicle;
using Game.Level.Runtime;
using Game.Level.Runtime.Config;
using Game.Level.Runtime.Math;
using Game.Road.Runtime.Components;
using UnityEngine;

namespace Game.Level.Runtime.Segments
{
	public class MapRegion : MonoBehaviour
	{
		private TrackEnemySpawner _spawner;
		public readonly List<EnemyVehicleController> ResidentEnemies = new();

		public TrackEnemySpawner Spawner
		{
			get
			{
				if (_spawner == null)
				{
					_spawner = GetComponent<TrackEnemySpawner>();
				}
				return _spawner;
			}
		}

		public void RegisterEnemy(EnemyVehicleController enemy)
		{
			if (enemy != null && !ResidentEnemies.Contains(enemy))
				ResidentEnemies.Add(enemy);
		}

		public void UnregisterEnemy(EnemyVehicleController enemy)
		{
			if (enemy != null)
				ResidentEnemies.Remove(enemy);
		}

		[Header("Точки стыковки")]
		public ConnectionPoint entryPoint;
		public ConnectionPoint[] exitPoints;

		void Awake()
		{
			// MapRegion больше не хранит запечённые данные: сетка считается по требованию
			// (см. GridMath) и кешируется генератором по префабу.
		}

		/// <summary>
		/// Граничные ноды, через которые трафик ВХОДИТ в this сегмент.
		/// Внутренние узлы вилок/слияний (ForkExit / MergeExit) исключаются.
		/// </summary>
		public RoadPathNode[] GetEntryViews()
		{
			var views = GetComponentsInChildren<RoadPathNode>(true); // Include inactive
			if (views == null || views.Length == 0) return Array.Empty<RoadPathNode>();

			var internalSet = new HashSet<RoadPathNode>(views);
			var result = new List<RoadPathNode>();

			foreach (var v in views)
			{
				// ForkExit/MergeExit — внутренние узлы, к ним трафик не «входит» снаружи
				if (v is RoadForkExitNode || v is RoadMergeExitNode) continue;

				bool prevOutside = v.previousRoad == null || !internalSet.Contains(v.previousRoad);
				if (prevOutside) result.Add(v);
			}

			return result.ToArray();
		}

		/// <summary>
		/// Граничные ноды, через которые трафик ВЫХОДИТ из сегмента.
		/// Для вилок порядок задаётся массивом Exits у ForkEntry (совпадает с exitPoints).
		/// </summary>
		public RoadPathNode[] GetExitViews()
		{
			var views = GetComponentsInChildren<RoadPathNode>(true); // Include inactive
			if (views == null || views.Length == 0) return Array.Empty<RoadPathNode>();

			var internalSet = new HashSet<RoadPathNode>(views);
			var result = new List<RoadPathNode>();

			foreach (var v in views)
			{
				// ForkExit/MergeExit — внутренние узлы
				if (v is RoadForkExitNode || v is RoadMergeExitNode) continue;

				bool nextOutside = v.nextRoad == null || !internalSet.Contains(v.nextRoad);
				if (nextOutside) result.Add(v);
			}

			// Для вилок порядок должен соответствовать exitPoints
			if (views.Any(v => v is RoadForkEntryNode fork && fork.Exits != null && fork.Exits.Length > 0))
			{
				var orderedResult = new List<RoadPathNode>();
				var forkEntry = views.FirstOrDefault(v => v is RoadForkEntryNode) as RoadForkEntryNode;
				if (forkEntry != null && forkEntry.Exits != null)
				{
					foreach (var exit in forkEntry.Exits)
					{
						if (exit != null && result.Contains(exit))
							orderedResult.Add(exit);
					}
				}
				if (orderedResult.Count > 0)
					return orderedResult.ToArray();
			}

			return result.ToArray();
		}

#if UNITY_EDITOR
		void OnDrawGizmos()
		{
			if (entryPoint == null || exitPoints == null || exitPoints.Length == 0) return;

			var gridSettings = Resources.Load<RoadGridSettings>("RoadGridSettings");
			float cellSize = gridSettings != null ? gridSettings.cellSize : 40f;

			var layout = GridMath.Compute(entryPoint, exitPoints, cellSize, out _);
			if (layout.Cells == null || layout.Cells.Length == 0) return;

			Vector3 fwd = GridMath.Flat(entryPoint.transform.forward);
			if (fwd.sqrMagnitude < 0.001f) return;
			Vector3 origin = entryPoint.transform.position + fwd * (cellSize * 0.5f);

			Matrix4x4 oldMatrix = Gizmos.matrix;
			Gizmos.matrix = Matrix4x4.TRS(origin, Quaternion.LookRotation(fwd, Vector3.up), Vector3.one);
			var size = new Vector3(cellSize * 0.96f, 0.05f, cellSize * 0.96f);

			foreach (var c in layout.Cells)
			{
				var center = new Vector3(c.x * cellSize, 0f, c.y * cellSize);
				Gizmos.color = new Color(0f, 0.7f, 1f, 0.25f);
				Gizmos.DrawCube(center, size);
				Gizmos.color = new Color(0f, 0.7f, 1f, 0.8f);
				Gizmos.DrawWireCube(center, size);
			}

			Gizmos.color = new Color(1f, 0.6f, 0f, 0.8f);
			foreach (var e in layout.Exits)
				Gizmos.DrawWireCube(new Vector3(e.nextCell.x * cellSize, 0f, e.nextCell.y * cellSize), size);

			Gizmos.matrix = oldMatrix;
		}
#endif
	}
}