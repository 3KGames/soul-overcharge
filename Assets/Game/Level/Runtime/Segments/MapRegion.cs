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
		/// Нода является entry, если у неё нет previousRoads внутри сегмента
		/// (все предыдущие внешние или их нет).
		/// </summary>
		public RoadPathNode[] GetEntryViews()
		{
			var views = GetComponentsInChildren<RoadPathNode>(true); // Include inactive
			if (views == null || views.Length == 0) return Array.Empty<RoadPathNode>();

			var internalSet = new HashSet<RoadPathNode>(views);
			var result = new List<RoadPathNode>();

			foreach (var v in views)
			{
				var prevRoads = v.PreviousRoads;
				bool prevOutside = prevRoads.Length == 0 || prevRoads.All(p => p == null || !internalSet.Contains(p));
				if (prevOutside) result.Add(v);
			}

			return result.ToArray();
		}

		/// <summary>
		/// Граничные ноды, через которые трафик ВЫХОДИТ из сегмента.
		/// Нода является exit, если у неё нет nextRoads внутри сегмента.
		/// Для вилок порядок выходов берётся из nextRoads[] (слева направо)
		/// у той ноды в сегменте, у которой nextRoads.Length > 1.
		/// </summary>
		public RoadPathNode[] GetExitViews()
		{
			var views = GetComponentsInChildren<RoadPathNode>(true); // Include inactive
			if (views == null || views.Length == 0) return Array.Empty<RoadPathNode>();

			var internalSet = new HashSet<RoadPathNode>(views);
			var result = new List<RoadPathNode>();

			foreach (var v in views)
			{
				var nextRoads = v.NextRoads;
				bool nextOutside = nextRoads.Length == 0 || nextRoads.All(n => n == null || !internalSet.Contains(n));
				if (nextOutside) result.Add(v);
			}

			// Для вилок: упорядочиваем выходы по nextRoads[] ноды-вилки (nextRoads.Length > 1)
			var forkNode = views.FirstOrDefault(v => v.NextRoads.Length > 1);
			if (forkNode != null)
			{
				var orderedResult = new List<RoadPathNode>();
				foreach (var next in forkNode.NextRoads)
				{
					if (next != null && result.Contains(next))
						orderedResult.Add(next);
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