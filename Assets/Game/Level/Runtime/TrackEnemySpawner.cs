using System.Collections.Generic;
using System.Linq;
using Common.Runtime;
using Enemies;
using Game.Common.Runtime;
using Game.Enemies;
using Game.Enemies.Vehicle;
using Game.Enemies.Behavior;
using Game.Level.Runtime.Config;
using Game.Level.Runtime.Segments;
using Game.Road.Runtime.Components;
using UnityEngine;
using VContainer;
using VContainer.Unity;

namespace Game.Level.Runtime
{
	public class TrackEnemySpawner : MonoBehaviour
	{
		private struct SpawnedEnemyData
		{
			public GameObject Instance;
			public EnemyTag Tag;
		}

		public List<EnemySpawnEntry> enemyEntries = new();

		[Range(0f, 1f)]
		public float globalSpawnChance = 1f;

		private EnemySpawnPoint[] _spawnPoints;
		private readonly List<SpawnedEnemyData> _spawnedEnemies = new();
		private bool _hasSpawned;
    
		private LifetimeScope _parentScope;
		private RoadPathNode _entryView;
		private MapRegion _roadSegment;

		[Inject]
		public void Construct(LifetimeScope parentScope)
		{
			_parentScope = parentScope;
		}

		private void Awake()
		{
			_spawnPoints = GetComponentsInChildren<EnemySpawnPoint>();
			_roadSegment = GetComponent<MapRegion>();
			if (_roadSegment != null)
				_entryView = _roadSegment.GetEntryViews().FirstOrDefault();

			if (_spawnPoints.Length == 0)
				Debug.LogWarning($"[TrackEnemySpawner] На {gameObject.name} нет EnemySpawnPoint!", this);
			if (_entryView == null)
				Debug.LogWarning($"[TrackEnemySpawner] На {gameObject.name} нет entry view в MapRegion!", this);
		}

		public void TrySpawnEnemies()
		{
			if (_hasSpawned) return;
			_hasSpawned = true;

			if (_spawnPoints.Length == 0 || enemyEntries.Count == 0) return;
			if (Random.value > globalSpawnChance) return;

			foreach (var entry in enemyEntries)
			{
				if (entry.prefab == null) continue;
				if (Random.value > entry.spawnChance) continue;

				List<EnemySpawnPoint> validPoints = GetValidPoints(entry.enemyTag);
				if (validPoints.Count == 0) continue;

				List<EnemySpawnPoint> picked = PickRandom(validPoints, entry.spawnCount);

				foreach (var point in picked)
				{
					if (point.spawnOnTrigger)
						point.ArmForAmbush(entry.prefab, this);
					else
						PerformSpawn(point, entry.prefab);
				}
			}
		}

		public void InitializeEnemy(EnemyVehicleController vehicle, IRoadPath roadPath, int lane, float startDistance, EnemyBehaviorProfileSO profile = null)
		{
			if (vehicle == null || roadPath == null) return;

			vehicle.InitializeOnRoad(roadPath, lane, startDistance, profile);

			var segment = (roadPath as Component)?.GetComponentInParent<MapRegion>();
			if (segment == null)
			{
				Debug.LogWarning($"[TrackEnemySpawner] InitializeEnemy: roadPath has no MapRegion! roadPath={roadPath?.GetType().Name}");
			}
			else
			{
				segment.RegisterEnemy(vehicle);
				Debug.Log($"[TrackEnemySpawner] InitializeEnemy: {vehicle.name} registered to segment {segment.name}");
			}

			vehicle.OnSegmentChanged += HandleEnemySegmentChanged;
		}

		private void HandleEnemySegmentChanged(EnemyVehicleController vehicle, IRoadPath oldPath, IRoadPath newPath)
		{
			var oldSeg = (oldPath as Component)?.GetComponentInParent<MapRegion>();
			var newSeg = (newPath as Component)?.GetComponentInParent<MapRegion>();

			if (oldSeg != null && oldSeg != newSeg)
			{
				oldSeg.UnregisterEnemy(vehicle);
			}

			if (newSeg != null)
			{
				newSeg.RegisterEnemy(vehicle);
			}
		}

		public void SpawnFromTrigger(EnemySpawnPoint point, GameObject prefab)
		{
			PerformSpawn(point, prefab);
		}

		private void PerformSpawn(EnemySpawnPoint point, GameObject prefab)
		{
			if (_parentScope == null)
			{
				Debug.LogError("[TrackEnemySpawner] _parentScope is null — инжект не прошёл!");
				return;
			}

			GameObject enemy;
			var scopePrefab = prefab.GetComponent<LifetimeScope>();

			if (scopePrefab != null)
			{
				using (LifetimeScope.EnqueueParent(_parentScope))
				{
					enemy = Instantiate(prefab, point.transform.position, point.transform.rotation, null);
				}
			}
			else
			{
				enemy = _parentScope.Container.Instantiate(
					prefab, point.transform.position, point.transform.rotation, null);
			}

			RoadPathNode spawnView = _entryView;
			 
			Debug.Log($"[TrackEnemySpawner] Spawn: point={point.name} spawnView={spawnView != null} enemy={enemy != null}");
			 
			if (enemy != null && spawnView != null)
			{
				if (enemy.TryGetComponent<EnemyVehicleController>(out var vehicleCtrl))
				{
					EnemyBehaviorProfileSO profile = null;
					foreach (var entry in enemyEntries)
					{
						if (entry.prefab == prefab && entry.behaviorProfile != null)
						{
							profile = entry.behaviorProfile;
							break;
						}
					}

					int startLane = 0;
					InitializeEnemy(vehicleCtrl, spawnView, startLane, 0f, profile);
				}
				else if (enemy.TryGetComponent<EnemyController>(out var legacyCtrl))
				{
					legacyCtrl.InitializeWithSegment(spawnView);
					// Track ONLY static/legacy enemies in _spawnedEnemies
					EnemyTag tag = GetTagForPrefab(prefab);
					_spawnedEnemies.Add(new SpawnedEnemyData { Instance = enemy, Tag = tag });
				}
				else
				{
					Debug.LogWarning($"[TrackEnemySpawner] Спавненный префаб {prefab.name} не имеет ни EnemyVehicleController, ни EnemyController!", this);
				}
			}
			else
			{
				Debug.LogError($"[TrackEnemySpawner] SKIP init: enemy={enemy != null} spawnView={spawnView != null}");
			}
		}

		public void DespawnEnemies()
		{
			// 1. Despawn static/legacy enemies from _spawnedEnemies
			for (int i = _spawnedEnemies.Count - 1; i >= 0; i--)
			{
				var data = _spawnedEnemies[i];
			
				if (data.Instance == null)
				{
					_spawnedEnemies.RemoveAt(i);
					continue;
				}

				var ctrl = data.Instance.GetComponent<EnemyController>();
				var vehicleCtrl = data.Instance.GetComponent<EnemyVehicleController>();
				// ONLY despawn static enemies here; vehicles handled by ResidentEnemies
				if (ctrl != null) ctrl.Despawn();
				else if (vehicleCtrl == null) data.Instance.SetActive(false); // fallback
				
				_spawnedEnemies.RemoveAt(i);
			}

			// 2. Despawn vehicles from ResidentEnemies (source of truth for vehicles)
			if (_roadSegment != null)
			{
				var enemiesToDespawn = new List<EnemyVehicleController>(_roadSegment.ResidentEnemies);
				foreach (var vehicle in enemiesToDespawn)
				{
					vehicle.OnSegmentChanged -= HandleEnemySegmentChanged;
					vehicle.Despawn();
				}
				_roadSegment.ResidentEnemies.Clear();
			}

			foreach (var point in _spawnPoints)
				point.Disarm();

			_hasSpawned = false;
		}

		/// <summary>Register a static/legacy enemy (EnemyController) for tracking.</summary>
		public void RegisterEnemy(EnemyController enemy)
		{
			if (enemy == null) return;
			_spawnedEnemies.Add(new SpawnedEnemyData { Instance = enemy.gameObject, Tag = GetTagForPrefab(enemy.gameObject) });
		}

		/// <summary>Unregister a static/legacy enemy (EnemyController) from tracking.</summary>
		public void UnregisterEnemy(EnemyController enemy)
		{
			if (enemy == null) return;
			for (int i = _spawnedEnemies.Count - 1; i >= 0; i--)
			{
				if (_spawnedEnemies[i].Instance == enemy.gameObject)
				{
					_spawnedEnemies.RemoveAt(i);
					break;
				}
			}
		}

		private EnemyTag GetTagForPrefab(GameObject prefab)
		{
			foreach (var entry in enemyEntries)
			{
				if (entry.prefab == prefab) return entry.enemyTag;
			}
			return EnemyTag.None;
		}

		private List<EnemySpawnPoint> GetValidPoints(EnemyTag enemyTag)
		{
			var result = new List<EnemySpawnPoint>();
			foreach (var p in _spawnPoints)
				if (p.AllowsEnemy(enemyTag)) result.Add(p);
			return result;
		}

		private static List<T> PickRandom<T>(List<T> source, int k)
		{
			var pool = new List<T>(source);
			k = Mathf.Min(k, pool.Count);

			for (int i = 0; i < k; i++)
			{
				int j = Random.Range(i, pool.Count);
				(pool[i], pool[j]) = (pool[j], pool[i]);
			}

			return pool.GetRange(0, k);
		}
	}
}