using System;
using System.Collections.Generic;
using System.Linq;
using Game.Level.Runtime.Config;
using Game.Level.Runtime.Math;
using SegmentGridLayout = Game.Level.Runtime.Math.GridMath.SegmentGridLayout;
using Game.Level.Runtime.Segments;
using Game.Road.Runtime.Components;
using UnityEngine;
using VContainer;
using VContainer.Unity;
using URandom = UnityEngine.Random;
using RoadBiomeTag = Game.Level.Runtime.Config.BiomeTag;

namespace Game.Level.Runtime
{
	public class RoadGenerator : MonoBehaviour
	{
		private enum SegmentType
		{
			Straight,
			TurnLeft,
			TurnRight,
			HillUp,
			HillDown,
			Fork,
		}

		[Header("Биомы")]
		public List<BiomeDefinition> biomes = new List<BiomeDefinition>();

		[Tooltip("Трансформ машины игрока")]
		public Transform player;

		[Header("Генерация")]
		[Tooltip("Сколько сегментов держать впереди игрока на каждой ветке")]
		[Min(1)] public int segmentsAhead = 3;
		[Tooltip("Сколько сегментов оставлять позади игрока")]
		[Min(0)] public int keepSegmentsBehind = 2;
		[Tooltip("Максимум новых сегментов за кадр")]
		[Min(1)] public int maxSpawnsPerFrame = 2;

		[Header("Сетка")] 
		public RoadGridSettings gridSettings;

		[Header("Развороты")]
		[Tooltip("Разрешить дороге поворачивать назад (змейка, петли). " +
		         "Без тупиков только при segmentsAhead + keepSegmentsBehind ≤ 5")]
		public bool allowBackward = true;

		[Header("Чередование")]
		[Tooltip("Максимум одинаковых поворотов подряд")]
		[Min(1)] public int maxSameTurnInRow = 1;
		[Tooltip("Максимум холмов подряд")]
		[Min(1)] public int maxHillsInRow = 2;

		[Header("Развилки")]
		[Tooltip("Минимум сегментов между развилками")]
		[Min(0)] public int minSegmentsBetweenForks = 8;
		[Tooltip("Через сколько сегментов после выбора ветки удалять остальные. Не больше keepSegmentsBehind")]
		[Min(1)] public int pruneAfterSegments = 2;

		private const int DirForward = 0, DirRight = 1, DirBack = 2, DirLeft = 3;
		private const int MaxWindowForBackward = 5;

		private struct GenState
		{
			public BiomeDefinition biome;
			public SegmentType lastType;
			public int sameTurnCount;
			public int hillCount;
			public int sinceFork;
		}

		private class RoadNode
		{
			public MapRegion segment;
			public RoadNode parent;
			public RoadNode[] children;
			public readonly List<Vector2Int> cells = new List<Vector2Int>();
			public int depth;
			public RoadBiomeTag biome;
			public object customData;
			public bool ownsSegment = true; // False for fork exits sharing MapRegion with fork entry
			public RoadPathNode ExitView;
		}



		private class BranchCursor
		{
			public RoadNode owner;
			public int exitIndex;
			public Transform exitTransform;
			public int lanes = -1;
			public Vector2Int cell;
			public int heading;
			public int corridorHeading = -1;
			public int latMin = int.MinValue;
			public int latMax = int.MaxValue;
			public int depth;
			public GenState state;
			public bool stuck;
		}

		private readonly Dictionary<Vector2Int, RoadNode> _occupied = new Dictionary<Vector2Int, RoadNode>();
		private readonly List<BranchCursor> _open = new List<BranchCursor>();
		private readonly HashSet<GameObject> _warnedPrefabs = new HashSet<GameObject>();
		private readonly Dictionary<MapRegion, SegmentGridLayout> _gridCache = new Dictionary<MapRegion, SegmentGridLayout>();

		private RoadNode _root;
		private RoadNode _playerNode;
		private RoadNode _pendingFork;
		private RoadNode _chosenBranch;
		private int _nodeCount;
		private bool _warnedNoResolver;

		private Vector3 _gridPos;
		private Quaternion _gridRot;
		private bool _gridReady;

		/// <summary>Сегмент поставлен и выровнен. Клетки — в мировой сетке генератора.</summary>
		public event System.Action<MapRegionInfo> SegmentPlaced;

		/// <summary>Сегмент сейчас будет уничтожен (позади игрока или отрезанная ветка развилки).</summary>
		public event System.Action<MapRegion> SegmentRemoved;

		/// <summary>Вызван ResetGenerator: старая дорога удалена, сейчас начнётся новая.</summary>
		public event System.Action GeneratorReset;

		public float CellSize => gridSettings != null ? gridSettings.cellSize : 0f;
		public bool IsGridReady => _gridReady;
		public Vector3 GridOrigin => _gridPos;
		public Quaternion GridRotation => _gridRot;

		/// <summary>Мировая точка → координаты в сетке (метры, без поворота генератора).</summary>
		public Vector3 WorldToGrid(Vector3 world) => Quaternion.Inverse(_gridRot) * (world - _gridPos);

		/// <summary>Координаты в сетке (метры) → мировая точка.</summary>
		public Vector3 GridToWorld(Vector3 grid) => _gridPos + _gridRot * grid;

		/// <summary>Клетка сетки, в которой лежит мировая точка.</summary>
		public Vector2Int WorldToCell(Vector3 world)
		{
			if (gridSettings == null) return Vector2Int.zero;
			Vector3 local = WorldToGrid(world);
			return new Vector2Int(Mathf.RoundToInt(local.x / gridSettings.cellSize), Mathf.FloorToInt(local.z / gridSettings.cellSize));
		}

		/// <summary>Все живые сегменты (для тех, кто подписался позже первой генерации).</summary>
		public void GetPlacedSegments(List<MapRegionInfo> result)
		{
			result.Clear();
			if (_root != null) CollectSegments(_root, result);
		}

		static void CollectSegments(RoadNode node, List<MapRegionInfo> result)
		{
			if (node.segment != null)
				result.Add(new MapRegionInfo(node.segment, node.biome, node.cells.ToArray(), node.depth));
			foreach (var ch in node.children)
				if (ch != null && ch != node) CollectSegments(ch, result); // Skip self-reference (linear segments)
		}

		public RoadBiomeTag CurrentRoadBiomeTag =>
			_playerNode != null ? _playerNode.biome : _root != null ? _root.biome : RoadBiomeTag.None;

		public RoadPathNode PlayerSegmentView =>
			_playerNode != null && _playerNode.segment != null ? _playerNode.segment.GetEntryViews().FirstOrDefault() : null;

		private IObjectResolver _resolver;

		[Inject]
		public void Construct(IObjectResolver resolver)
		{
			_resolver = resolver;
		}

		void Start()
		{
			ValidateSetup();
			StartGeneration();
		}

		void Update()
		{
			if (_root == null && _open.Count == 0) return;
			UpdatePlayerNode();
			GenerateAhead(maxSpawnsPerFrame);
		}

		void OnValidate()
		{
			if (allowBackward && segmentsAhead + keepSegmentsBehind > MaxWindowForBackward)
				Debug.LogWarning($"[RoadGenerator] Развороты включены, но segmentsAhead + keepSegmentsBehind = " +
				                 $"{segmentsAhead + keepSegmentsBehind} > {MaxWindowForBackward}. Дорога может запереть сама себя. " +
				                 "Уменьшите окно или выключите allowBackward.", this);

			if (allowBackward && pruneAfterSegments > keepSegmentsBehind)
				Debug.LogWarning("[RoadGenerator] pruneAfterSegments больше keepSegmentsBehind: развилка будет держать лишние клетки, " +
				                 "и гарантия разворотов ослабнет.", this);
		}

		void StartGeneration()
		{
			_gridPos = transform.position;
			_gridRot = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
			_gridReady = true;

			_open.Add(new BranchCursor
			{
				exitTransform = transform,
				heading = DirForward,
				state = new GenState { biome = WeightedRandomBiome(biomes), lastType = SegmentType.Straight },
			});

			GenerateAhead(10000);
		}

		void GenerateAhead(int budget)
		{
			for (int i = 0; i < budget; i++)
			{
				var cursor = NextCursorToExtend();
				if (cursor == null) return;
				Extend(cursor);
			}
		}

		BranchCursor NextCursorToExtend()
		{
			int playerDepth = _playerNode != null ? _playerNode.depth : _root != null ? _root.depth : 0;
			BranchCursor best = null;
			foreach (var c in _open)
			{
				if (c.stuck || c.depth - playerDepth >= segmentsAhead) continue;
				if (best == null || c.depth < best.depth) best = c;
			}
			return best;
		}

		void Extend(BranchCursor c)
		{
			UpdateBiomeState(ref c.state);

			GameObject prefab = PickPrefab(c);
			if (prefab == null)
			{
				c.stuck = true;
				return;
			}
			
			if (!prefab.TryGetComponent(out MapRegion prefabSeg) || !TryGetGridLayout(prefabSeg, out var layout))
			{
				c.stuck = true; return;
			}

			GameObject go = InstantiateSegment(prefab);
			if (!go.TryGetComponent(out MapRegion seg))
			{
				Destroy(go); c.stuck = true; return;
			}

			bool isFork = layout.Exits.Length > 1;
			c.state.sinceFork = isFork ? 0 : c.state.sinceFork + 1;

			AlignSegment(seg, c.exitTransform);

			var node = new RoadNode
			{
				segment = seg,
				parent = c.owner,
				depth = c.depth,
				children = new RoadNode[layout.Exits.Length],
				biome = c.state.biome != null ? c.state.biome.biomeTag : RoadBiomeTag.None,
			};

			if (c.owner != null)
				c.owner.children[c.exitIndex] = node;

			foreach (var local in layout.Cells)
			{
				var cell = c.cell + Rot(local, c.heading);
				node.cells.Add(cell);
				_occupied[cell] = node;
			}

			var allViews = go.GetComponentsInChildren<RoadPathNode>();
			var entryView = ResolveEntryView(seg, allViews);

			// Values (laneCount, laneWidth, profiles) are already set on prefab by RoadGeneratorWindow.
			// Do NOT call Initialize/Configure here - it would overwrite authored values.
			// entryLanes calculation kept for reference if needed elsewhere:
			int entryLanes = isFork ? layout.Exits.Sum(e => seg.exitPoints[e.exitIndex].NumLanes) : seg.exitPoints[layout.Exits[0].exitIndex].NumLanes;

			if (isFork && entryView.NextRoads.Length > 1)
			{
				// Fork: iterate over nextRoads (left-to-right order per contract)
				var nextRoads = entryView.NextRoads;
				for (int i = 0; i < nextRoads.Length; i++)
				{
					var nextView = nextRoads[i];
					if (nextView == null) continue;

					var exitNode = new RoadNode
					{
						segment = seg,
						parent = node,
						depth = c.depth,
						children = new RoadNode[1],
						biome = node.biome,
						ownsSegment = false,
						ExitView = nextView,
					};

					node.children[i] = exitNode;
					int exitLanes = seg.exitPoints[layout.Exits[i].exitIndex].NumLanes;
					_open.Add(new BranchCursor
					{
						owner = exitNode,
						exitIndex = 0,
						exitTransform = seg.exitPoints[layout.Exits[i].exitIndex].transform,
						lanes = exitLanes,
						cell = c.cell + Rot(layout.Exits[i].nextCell, c.heading),
						heading = (c.heading + layout.Exits[i].turn) & 3,
						depth = c.depth + 1,
						state = c.state,
					});
				}
			}
			else
			{
				var cursor = new BranchCursor
				{
					owner = node,
					exitIndex = 0,
					exitTransform = seg.exitPoints[layout.Exits[0].exitIndex].transform,
					lanes = seg.exitPoints[layout.Exits[0].exitIndex].NumLanes,
					cell = c.cell + Rot(layout.Exits[0].nextCell, c.heading),
					heading = (c.heading + layout.Exits[0].turn) & 3,
					corridorHeading = c.corridorHeading,
					latMin = c.latMin,
					latMax = c.latMax,
					depth = c.depth + 1,
					state = c.state,
				};
				_open.Add(cursor);
			}

			LinkViews(c, node, seg);

			if (c.owner == null)
				_root = node;

			_open.Remove(c);
			_nodeCount++;

			if (isFork)
				SplitCorridors(_open.Where(x => x.owner != null && x.owner.parent == node).ToList(), node, c.heading);

			if (seg.TryGetComponent(out TrackEnemySpawner spawner))
				spawner.TrySpawnEnemies();

			NotifyPlaced(node);
		}

		void NotifyPlaced(RoadNode node)
		{
			if (SegmentPlaced == null) return;
			try
			{
				SegmentPlaced(new MapRegionInfo(node.segment, node.biome, node.cells.ToArray(), node.depth));
			}
			catch (System.Exception e)
			{
				Debug.LogException(e, this);
			}
		}

		void NotifyRemoved(MapRegion segment)
		{
			if (SegmentRemoved == null || segment == null) return;
			try
			{
				SegmentRemoved(segment);
			}
			catch (System.Exception e)
			{
				Debug.LogException(e, this);
			}
		}

		static RoadPathNode ResolveEntryView(MapRegion seg, RoadPathNode[] allViews)
		{
			var entryViews = seg.GetEntryViews();
			if (entryViews.Length > 0) return entryViews[0];
			var forkEntry = allViews.FirstOrDefault(v => v.NextRoads.Length > 1);
			if (forkEntry != null) return forkEntry;
			return allViews.FirstOrDefault(v => v.Spline != null) ?? allViews.FirstOrDefault();
		}

		GameObject InstantiateSegment(GameObject prefab)
		{
			if (_resolver != null)
				return _resolver.Instantiate(prefab);

			if (!_warnedNoResolver)
			{
				_warnedNoResolver = true;
				Debug.LogWarning("[RoadGenerator] IObjectResolver не заинжекчен (VContainer). Сегменты создаются без инъекции, " +
				                 "враги на них не заспавнятся. Добавьте генератор в Auto Inject Game Objects у LifetimeScope.", this);
			}
			return Instantiate(prefab);
		}

		void LinkViews(BranchCursor c, RoadNode node, MapRegion seg)
		{
			var view = seg.GetEntryViews().FirstOrDefault(); // ForkEntry or Normal View
			if (view == null)
			{
				Debug.LogWarning($"[LinkViews] {seg.name}: No entry view found!");
				return;
			}

			// Link to previous segment's exit view (fork exit or linear node)
			if (c.owner != null)
			{
				RoadPathNode prevView = c.owner.ExitView;
				if (prevView == null && c.owner.segment != null)
				{
					prevView = c.owner.segment.GetExitViews().FirstOrDefault();
				}

				if (prevView != null)
				{
					// Add view to prevView's NextRoads
					var prevNexts = new List<RoadPathNode>(prevView.NextRoads);
					if (!prevNexts.Contains(view))
						prevNexts.Add(view);
					prevView.NextRoads = prevNexts.ToArray();

					// Add prevView to view's PreviousRoads
					var viewPrevs = new List<RoadPathNode>(view.PreviousRoads);
					if (!viewPrevs.Contains(prevView))
						viewPrevs.Add(prevView);
					view.PreviousRoads = viewPrevs.ToArray();
				}

				c.owner.children[c.exitIndex] = node;
			}
		}

		void SplitCorridors(List<BranchCursor> branches, RoadNode fork, int forkHeading)
		{
			branches.Sort((a, b) => Lateral(a.cell, forkHeading).CompareTo(Lateral(b.cell, forkHeading)));
			for (int i = 0; i < branches.Count; i++)
			{
				int lat = Lateral(branches[i].cell, forkHeading);
				branches[i].corridorHeading = forkHeading;
				if (i > 0) branches[i].latMin = lat;
				if (i < branches.Count - 1) branches[i].latMax = lat;
			}
			_pendingFork = fork;
		}

		static int Lateral(Vector2Int cell, int heading)
		{
			var right = Rot(new Vector2Int(1, 0), heading);
			return cell.x * right.x + cell.y * right.y;
		}

		bool CanPlace(MapRegion seg, BranchCursor c)
		{
			if (!TryGetGridLayout(seg, out var layout)) return false;

			if (layout.Exits.Length > 1 && (_pendingFork != null || c.state.sinceFork < minSegmentsBetweenForks))
				return false;

			foreach (var local in layout.Cells)
			{
				var cell = c.cell + Rot(local, c.heading);
				if (!InCorridor(cell, c))
				return false;
				if (IsBlocked(cell, c))
					return false;
			}

			foreach (var exit in layout.Exits)
			{
				int h = (c.heading + exit.turn) & 3;
				if (h == DirBack && !allowBackward)
					return false;

				if (c.corridorHeading >= 0)
				{
					if (h == ((c.corridorHeading + 1) & 3) && c.latMax != int.MaxValue)
						return false;
					if (h == ((c.corridorHeading + 3) & 3) && c.latMin != int.MinValue)
						return false;
				}

				var next = c.cell + Rot(exit.nextCell, c.heading);
				if (!InCorridor(next, c))
					return false;
				if (IsBlocked(next, c))
					return false;
			}

			return true;
		}

		static bool InCorridor(Vector2Int cell, BranchCursor c)
		{
			if (c.corridorHeading < 0) return true;
			int lat = Lateral(cell, c.corridorHeading);
			return lat >= c.latMin && lat <= c.latMax;
		}

		bool IsBlocked(Vector2Int cell, BranchCursor self)
		{
			if (_occupied.ContainsKey(cell)) return true;
			foreach (var other in _open)
				if (other != self && other.cell == cell) return true;
			return false;
		}

		/// <summary>
		/// Возвращает (и кеширует по префабу) запечённую сетку сегмента.
		/// Кеш ключуется по компоненту MapRegion префаба, поэтому не растёт при спавне инстансов.
		/// </summary>
		bool TryGetGridLayout(MapRegion prefabRegion, out SegmentGridLayout layout)
		{
			if (prefabRegion == null)
			{
				layout = default;
				return false;
			}

			if (_gridCache.TryGetValue(prefabRegion, out layout))
				return layout.Cells != null && layout.Cells.Length > 0 && layout.Exits != null && layout.Exits.Length > 0;

			float cellSize = gridSettings != null ? gridSettings.cellSize : 40f;
			layout = GridMath.Compute(prefabRegion.entryPoint, prefabRegion.exitPoints, cellSize, out var errors);

			string problem = null;
			if (errors != null && errors.Count > 0)
				problem = string.Join("; ", errors);
			else if (layout.Cells == null || layout.Cells.Length == 0 || layout.Exits == null || layout.Exits.Length == 0)
				problem = "не запечён (нет клеток или выходов)";
			else if (prefabRegion.entryPoint == null)
				problem = "не назначен entryPoint";
			else if (Array.IndexOf(layout.Cells, Vector2Int.zero) < 0)
				problem = "в cells нет клетки входа (0,0)";

			_gridCache[prefabRegion] = layout;

			if (problem == null) return true;
			if (_warnedPrefabs.Add(prefabRegion.gameObject))
				Debug.LogWarning($"[RoadGenerator] Префаб {prefabRegion.name} пропущен: {problem}", prefabRegion);
			return false;
		}

		static Vector2Int Rot(Vector2Int v, int heading)
		{
			switch (heading & 3)
			{
				case DirRight: return new Vector2Int(v.y, -v.x);
				case DirBack:  return new Vector2Int(-v.x, -v.y);
				case DirLeft:  return new Vector2Int(-v.y, v.x);
				default:       return v;
			}
		}

		void UpdatePlayerNode()
		{
			if (player == null) return;

			Vector3 local = Quaternion.Inverse(_gridRot) * (player.position - _gridPos);
			var cell = new Vector2Int(Mathf.RoundToInt(local.x / gridSettings.cellSize), Mathf.FloorToInt(local.z / gridSettings.cellSize));

			if (!_occupied.TryGetValue(cell, out var node) || node == _playerNode) return;

			_playerNode = node;
			OnPlayerEnteredNode(node);
		}

		void OnPlayerEnteredNode(RoadNode node)
		{
			if (_pendingFork != null && node.depth > _pendingFork.depth)
			{
				RoadNode branch = node;
				while (branch != null && branch.parent != _pendingFork)
					branch = branch.parent;

				if (branch != null)
				{
					if (_chosenBranch == null)
						CommitBranch(branch);

					if (branch == _chosenBranch && node.depth - _pendingFork.depth >= pruneAfterSegments)
						ResolveFork();
				}
			}

			RemoveNodesBehind();
		}

		void CommitBranch(RoadNode branch)
		{
			_chosenBranch = branch;
			_open.RemoveAll(c => !IsInSubtree(c.owner, branch));
		}

		void ResolveFork()
		{
			var fork = _pendingFork;
			for (int i = 0; i < fork.children.Length; i++)
			{
				var child = fork.children[i];
				if (child == null || child == _chosenBranch) continue;
				
				// Destroy only GENERATED children (segments after this fork exit)
				// Do NOT destroy 'child' itself - it shares the fork MapRegion with the chosen branch
				foreach (var grandChild in child.children)
					if (grandChild != null) DestroySubtree(grandChild);
				
				// Clear the generated children
				for (int j = 0; j < child.children.Length; j++)
					child.children[j] = null;
				
				fork.children[i] = null;
				
				// Clear graph connections on ForkEntry
				if (fork.segment != null)
				{
					var forkNode = fork.segment.GetEntryViews().FirstOrDefault(v => v.NextRoads.Length > 1);
					if (forkNode != null && i < forkNode.NextRoads.Length && forkNode.NextRoads[i] != null)
					{
						// Clear previousRoads of the i-th next
						var next = forkNode.NextRoads[i];
						var newPrevs = new List<RoadPathNode>(next.PreviousRoads);
						newPrevs.RemoveAll(p => p == forkNode);
						next.PreviousRoads = newPrevs.ToArray();
					}
				}
			}
			
			// Transfer MapRegion ownership from fork entry to chosen fork exit
			// Fork entry is destroyed first by RemoveNodesBehind, so chosen branch must own the MapRegion
			if (fork != null && _chosenBranch != null)
			{
				fork.ownsSegment = false;
				_chosenBranch.ownsSegment = true;
			}
				
			// Reset corridor constraints on ALL open cursors
			foreach (var c in _open)
			{
				c.corridorHeading = -1;
				c.latMin = int.MinValue;
				c.latMax = int.MaxValue;
			}
				
			_pendingFork = null;
			_chosenBranch = null;
		}

		void RemoveNodesBehind()
		{
#if ROAD_GENERATOR_DEBUG
			Debug.Log($"[RemoveNodesBehind] Check: rootDepth={_root?.depth ?? -1}, playerDepth={_playerNode?.depth ?? -1}, diff={(_playerNode?.depth ?? 0) - (_root?.depth ?? 0)}, keepBehind={keepSegmentsBehind}, rootIsFork={_root == _pendingFork}");
#endif

			while (_root != null && _playerNode != null && _root != _pendingFork
			       && _playerNode.depth - _root.depth > keepSegmentsBehind)
			{
				RoadNode next = null;
				foreach (var ch in _root.children)
					if (ch != null && ch != _root) { next = ch; break; } // Skip self-reference (linear segments)
				if (next == null)
				{
					Debug.LogWarning($"[RemoveNodesBehind] No next node for root {_root.depth}, breaking");
					break;
				}

#if ROAD_GENERATOR_DEBUG
				Debug.Log($"[RemoveNodesBehind] Destroying root depth={_root.depth}, moving to depth={next.depth}");
#endif
				DestroyNode(_root);
				next.parent = null;
				_root = next;
			}
		}

		static bool IsInSubtree(RoadNode node, RoadNode root)
		{
			for (var n = node; n != null; n = n.parent)
				if (n == root) return true;
			return false;
		}

		void DestroySubtree(RoadNode node)
		{
			foreach (var ch in node.children)
				if (ch != null && ch != node) DestroySubtree(ch); // Skip self-reference (linear segments)
			DestroyNode(node);
		}

		void DestroyNode(RoadNode node)
		{
			// Safe segment name access for Unity destroyed objects (use '?' operator which uses Unity's ==)
			string segName = node.segment ? node.segment.name : "null";

			foreach (var cell in node.cells)
				if (_occupied.TryGetValue(cell, out var n) && n == node)
					_occupied.Remove(cell);

			_open.RemoveAll(c => c.owner == node);
			if (_playerNode == node) _playerNode = null;

			// Check if segment is valid (not destroyed) using Unity's == operator
			bool segmentValid = node.segment != null && node.segment.gameObject != null;
			if (segmentValid && node.ownsSegment)
			{
				// 1. Notify subscribers BEFORE deactivating segment (allows immediate despawn)
				NotifyRemoved(node.segment);

				// 2. Despawn enemies on the segment that is being removed
				if (node.segment.TryGetComponent(out TrackEnemySpawner spawner))
					spawner.DespawnEnemies();

				// 3. Deactivate segment immediately (stops FixedUpdate on RoadPathNode, removes from physics)
				node.segment.gameObject.SetActive(false);

				// 4. Destroy at end of frame for GC cleanup
				Destroy(node.segment.gameObject);
			}
			else if (segmentValid && !node.ownsSegment)
			{
				// Skipping segment destruction for non-owning node (shared fork segment)
			}
			else
			{
				Debug.LogWarning($"[DestroyNode] Segment is null or already destroyed for node depth={node.depth}");
			}

			_nodeCount--;
		}

		void UpdateBiomeState(ref GenState s)
		{
			if (biomes == null || biomes.Count == 0)
			{
				Debug.LogError("[RoadGenerator] Список biomes пуст — добавьте хотя бы один биом!", this);
				s.biome = null;
				return;
			}

			if (s.biome == null)
			{
				s.biome = WeightedRandomBiome(biomes);
				return;
			}

			if (URandom.value < s.biome.exitChance)
			{
				var previous = s.biome;
				var next = PickNextBiome(new HashSet<BiomeDefinition> { previous });
				if (next != null)
				{
					s.biome = next;
					Debug.Log($"[RoadGenerator] Вышел из биома {previous.biomeTag} → новый биом: {next.biomeTag}");
				}
			}
		}

		BiomeDefinition PickNextBiome(ICollection<BiomeDefinition> exclude)
		{
			var candidates = new List<BiomeDefinition>(biomes.Count);
			foreach (var b in biomes)
				if (!exclude.Contains(b)) candidates.Add(b);

			if (candidates.Count == 0) return null;
			return WeightedRandomBiome(candidates);
		}

		BiomeDefinition WeightedRandomBiome(List<BiomeDefinition> pool)
		{
			if (pool == null || pool.Count == 0) return null;

			float total = 0f;
			foreach (var b in pool) total += Mathf.Max(0f, b.weight);

			if (total <= 0f) return pool[URandom.Range(0, pool.Count)];

			float roll = URandom.Range(0f, total);
			float cumulative = 0f;
			foreach (var b in pool)
			{
				cumulative += Mathf.Max(0f, b.weight);
				if (roll < cumulative) return b;
			}
			return pool[pool.Count - 1];
		}

		GameObject PickPrefab(BranchCursor c)
		{
			if (c.state.biome == null) return null;

			var candidates = BuildTypeCandidates(c, true);
			if (candidates.Count == 0)
				candidates = BuildTypeCandidates(c, false);
			if (candidates.Count == 0)
				candidates = ForceBiomeSwitchAndRetry(c);

			if (candidates.Count == 0) return null;
			return PickFromTypeCandidates(ref c.state, candidates);
		}

		List<(SegmentType type, int weight, List<GameObject> prefabs)> ForceBiomeSwitchAndRetry(BranchCursor c)
		{
			var original = c.state.biome;
			var tried = new HashSet<BiomeDefinition> { original };

			for (int i = 0; i < biomes.Count; i++)
			{
				var next = PickNextBiome(tried);
				if (next == null) break;

				tried.Add(next);
				c.state.biome = next;

				var candidates = BuildTypeCandidates(c, true);
				if (candidates.Count == 0)
					candidates = BuildTypeCandidates(c, false);

				if (candidates.Count > 0) return candidates;
			}

			c.state.biome = original;
			return new List<(SegmentType, int, List<GameObject>)>();
		}

		List<(SegmentType type, int weight, List<GameObject> prefabs)> BuildTypeCandidates(BranchCursor c, bool respectBlocks)
		{
			var list = new List<(SegmentType, int, List<GameObject>)>();
			var b = c.state.biome;
			if (b == null) return list;

			bool blockLeft = false, blockRight = false, blockHillUp = false, blockHillDown = false;
			if (respectBlocks)
			{
				var s = c.state;
				blockLeft     = s.lastType == SegmentType.TurnLeft  && s.sameTurnCount >= maxSameTurnInRow;
				blockRight    = s.lastType == SegmentType.TurnRight && s.sameTurnCount >= maxSameTurnInRow;
				bool blockHills = s.hillCount >= maxHillsInRow;
				blockHillUp   = blockHills || s.lastType == SegmentType.HillDown;
				blockHillDown = blockHills || s.lastType == SegmentType.HillUp;
			}

			AddTypeCandidate(list, c, b.straightPrefabs, SegmentType.Straight, b.weightStraight);
			if (!blockLeft)     AddTypeCandidate(list, c, b.turnLeftPrefabs,  SegmentType.TurnLeft,  b.weightTurnLeft);
			if (!blockRight)    AddTypeCandidate(list, c, b.turnRightPrefabs, SegmentType.TurnRight, b.weightTurnRight);
			if (!blockHillUp)   AddTypeCandidate(list, c, b.hillUpPrefabs,    SegmentType.HillUp,    b.weightHillUp);
			if (!blockHillDown) AddTypeCandidate(list, c, b.hillDownPrefabs,  SegmentType.HillDown,  b.weightHillDown);
			AddTypeCandidate(list, c, b.forkPrefabs, SegmentType.Fork, b.weightFork);

			return list;
		}

		void AddTypeCandidate(List<(SegmentType, int, List<GameObject>)> list, BranchCursor c,
			GameObject[] prefabs, SegmentType type, int weight)
		{
			if (prefabs == null || prefabs.Length == 0 || weight <= 0) return;

			var valid = new List<GameObject>();
			foreach (var p in prefabs)
			{
				if (p == null || !p.TryGetComponent(out MapRegion seg)) continue;
				if (c.lanes != -1 && (seg.entryPoint == null || seg.entryPoint.NumLanes != c.lanes)) continue;
				if (!CanPlace(seg, c)) continue;
				valid.Add(p);
			}

			if (valid.Count > 0)
				list.Add((type, weight, valid));
		}

		GameObject PickFromTypeCandidates(ref GenState state, List<(SegmentType type, int weight, List<GameObject> prefabs)> candidates)
		{
			int total = 0;
			foreach (var cand in candidates) total += cand.weight;

			int roll = URandom.Range(0, total);
			int cumulative = 0;
			foreach (var cand in candidates)
			{
				cumulative += cand.weight;
				if (roll < cumulative)
				{
					UpdateCounters(ref state, cand.type);
					return cand.prefabs[URandom.Range(0, cand.prefabs.Count)];
				}
			}

			var last = candidates[candidates.Count - 1];
			UpdateCounters(ref state, last.type);
			return last.prefabs[URandom.Range(0, last.prefabs.Count)];
		}

		void UpdateCounters(ref GenState s, SegmentType chosen)
		{
			bool isTurn = chosen == SegmentType.TurnLeft || chosen == SegmentType.TurnRight;
			if (isTurn)
				s.sameTurnCount = chosen == s.lastType ? s.sameTurnCount + 1 : 1;
			else
				s.sameTurnCount = 0;

			bool isHill = chosen == SegmentType.HillUp || chosen == SegmentType.HillDown;
			s.hillCount = isHill ? s.hillCount + 1 : 0;

			s.lastType = chosen;
		}

		void AlignSegment(MapRegion seg, Transform targetExit)
		{
			Quaternion rotationDiff = targetExit.rotation * Quaternion.Inverse(seg.entryPoint.transform.rotation);
			seg.transform.rotation = rotationDiff * seg.transform.rotation;
			Vector3 posDiff = targetExit.position - seg.entryPoint.transform.position;
			seg.transform.position += posDiff;
		}

		void ValidateSetup()
		{
			if (player == null)
				Debug.LogWarning("[RoadGenerator] Не назначен player — генератор не узнает, где машина, и дорога не будет расти.", this);

			if (Vector3.Angle(transform.up, Vector3.up) > 0.1f)
				Debug.LogWarning("[RoadGenerator] Трансформ генератора повёрнут не только по Y. Сетка плоская: оставьте X и Z поворота нулевыми.", this);

			if (biomes == null || biomes.Count == 0)
			{
				Debug.LogError("[RoadGenerator] Список biomes пуст — добавьте хотя бы один биом!", this);
				return;
			}

			if (gridSettings == null)
			{
				Debug.LogError("[RoadGenerator] RoadGridSettings не назначен!", this);
				return;
			}

			var laneCounts = new HashSet<int>();
			foreach (var b in biomes)
				foreach (var p in AllPrefabs(b))
					if (p != null && p.TryGetComponent(out MapRegion s) && TryGetGridLayout(s, out var layout))
						foreach (var e in layout.Exits)
							if (e.exitIndex >= 0 && e.exitIndex < s.exitPoints.Length)
								laneCounts.Add(s.exitPoints[e.exitIndex].NumLanes);

			foreach (int lanes in laneCounts)
			{
				var missing = new List<RoadBiomeTag>();
				foreach (var b in biomes)
					if (!HasOneCellStraight(b, lanes)) missing.Add(b.biomeTag);

				if (missing.Count == biomes.Count)
					Debug.LogError($"[RoadGenerator] Ни в одном биоме нет однаклеточной прямой на {lanes} полос. " +
					               "Дорога может остановиться.", this);
				else if (missing.Count > 0)
					Debug.LogWarning($"[RoadGenerator] Нет однаклеточной прямой на {lanes} полос в биомах: {string.Join(", ", missing)}. " +
					                 "В тесных местах генератор будет переключать биом.", this);
			}
		}

		bool HasOneCellStraight(BiomeDefinition b, int lanes)
		{
			if (b.straightPrefabs == null || b.weightStraight <= 0) return false;
			foreach (var p in b.straightPrefabs)
			{
				if (p == null || !p.TryGetComponent(out MapRegion s)) continue;
				if (s.entryPoint == null || s.entryPoint.NumLanes != lanes) continue;
				if (!TryGetGridLayout(s, out var layout)) continue;
				if (layout.Cells.Length == 1 && layout.Exits.Length == 1 && layout.Exits[0].turn == 0)
					return true;
			}
			return false;
		}

		static IEnumerable<GameObject> AllPrefabs(BiomeDefinition b)
		{
			var arrays = new[] { b.straightPrefabs, b.turnLeftPrefabs, b.turnRightPrefabs, b.hillUpPrefabs, b.hillDownPrefabs, b.forkPrefabs };
			foreach (var arr in arrays)
			{
				if (arr == null) continue;
				foreach (var p in arr) yield return p;
			}
		}

		public void ResetGenerator()
		{
			if (_root != null) DestroySubtree(_root);

			_occupied.Clear();
			_open.Clear();
			_root = _playerNode = _pendingFork = _chosenBranch = null;
			_nodeCount = 0;

			try { GeneratorReset?.Invoke(); }
			catch (System.Exception e) { Debug.LogException(e, this); }

			StartGeneration();
		}

		public RoadPathNode GetFirstSegmentView()
		{
			return _root != null && _root.segment != null ? _root.segment.GetEntryViews().FirstOrDefault() : null;
		}

		public RoadPathNode GetSegmentBehindPlayer(int segmentsBehind)
		{
			if (_nodeCount < 2) return null;
			return GetFirstSegmentView();
		}

#if UNITY_EDITOR
		void OnDrawGizmosSelected()
		{
			if (!Application.isPlaying) return;

			Matrix4x4 oldMatrix = Gizmos.matrix;
			Gizmos.matrix = Matrix4x4.TRS(_gridPos, _gridRot, Vector3.one);
			var size = new Vector3(gridSettings.cellSize * 0.9f, 0.1f, gridSettings.cellSize * 0.9f);

			Gizmos.color = new Color(0f, 0.7f, 1f, 0.6f);
			foreach (var cell in _occupied.Keys)
				Gizmos.DrawWireCube(CellCenterLocal(cell), size);

			Gizmos.color = Color.yellow;
			foreach (var c in _open)
				Gizmos.DrawWireCube(CellCenterLocal(c.cell), size);

			Gizmos.matrix = oldMatrix;
		}

		Vector3 CellCenterLocal(Vector2Int c) => new Vector3(c.x * gridSettings.cellSize, 0f, (c.y + 0.5f) * gridSettings.cellSize);

// DELETED: private static void GenerateConstantEdgeProfiles(RoadPathNode view, int laneCount, float laneWidth)

#endif
	}

	/// <summary>Что сообщает генератор о поставленном сегменте.</summary>
	public readonly struct MapRegionInfo
	{
		public readonly MapRegion segment;
		public readonly RoadBiomeTag biome;
		/// <summary>Клетки сегмента в мировой сетке генератора.</summary>
		public readonly Vector2Int[] cells;
		public readonly int depth;

		public MapRegionInfo(MapRegion segment, RoadBiomeTag biome, Vector2Int[] cells, int depth)
		{
			this.segment = segment;
			this.biome = biome;
			this.cells = cells;
			this.depth = depth;
		}
	}
}
