using UnityEngine;
using NaughtyAttributes;

namespace Game.Road.Runtime.Config
{
	[CreateAssetMenu(fileName = "NewRoadSettings", menuName = "Road Generator/Road Settings")]
	public class RoadSettingsSO : ScriptableObject
	{
		[Header("Layer")]
		[Layer]
		public int roadLayer = 0;
		
		[Header("Geometry")]
		public float laneWidth = 3.5f;
		public float roadThickness = 1f;
		public float roadYCoordinate = 0.1f;
		public Mesh laneMesh;
		public float textureRatio = 1f;
		public int transitionLength = 8;

		[Header("Asphalt Materials")]
		public Material cleanEmptyRoadMaterial;
		public Material cleanCenterLaneMaterial;
		public Material cleanSideLaneMaterial;

		[Header("Pothole Prefabs (Decals)")]
		public GameObject smallPotholePrefab;
		public GameObject mediumPotholePrefab;
		public GameObject largePotholePrefab;

		[Header("Transition Prefabs")]
		public GameObject leftTransitionPrefab;
		public GameObject rightTransitionPrefab;

		private void OnValidate()
		{
			if (laneMesh == null)
				UnityEngine.Debug.LogWarning($"[RoadSettingsSO] {name}: laneMesh not assigned. Road will not be able to render lanes.", this);

			if (cleanEmptyRoadMaterial == null)
				UnityEngine.Debug.LogWarning($"[RoadSettingsSO] {name}: cleanEmptyRoadMaterial not assigned.", this);
			if (cleanCenterLaneMaterial == null)
				UnityEngine.Debug.LogWarning($"[RoadSettingsSO] {name}: cleanCenterLaneMaterial not assigned.", this);
			if (cleanSideLaneMaterial == null)
				UnityEngine.Debug.LogWarning($"[RoadSettingsSO] {name}: cleanSideLaneMaterial not assigned.", this);

			if (smallPotholePrefab == null)
				UnityEngine.Debug.LogWarning($"[RoadSettingsSO] {name}: smallPotholePrefab not assigned.", this);
			if (mediumPotholePrefab == null)
				UnityEngine.Debug.LogWarning($"[RoadSettingsSO] {name}: mediumPotholePrefab not assigned.", this);
			if (largePotholePrefab == null)
				UnityEngine.Debug.LogWarning($"[RoadSettingsSO] {name}: largePotholePrefab not assigned.", this);

			if (leftTransitionPrefab == null)
				UnityEngine.Debug.LogWarning($"[RoadSettingsSO] {name}: leftTransitionPrefab not assigned.", this);
			if (rightTransitionPrefab == null)
				UnityEngine.Debug.LogWarning($"[RoadSettingsSO] {name}: rightTransitionPrefab not assigned.", this);

			if (laneWidth <= 0f)
				UnityEngine.Debug.LogWarning($"[RoadSettingsSO] {name}: laneWidth must be > 0 (currently {laneWidth}).", this);
			if (roadThickness <= 0f)
				UnityEngine.Debug.LogWarning($"[RoadSettingsSO] {name}: roadThickness must be > 0 (currently {roadThickness}).", this);

			if (roadLayer < 0 || roadLayer > 31)
				UnityEngine.Debug.LogWarning($"[RoadSettingsSO] {name}: roadLayer must be in range [0, 31] (currently {roadLayer}).", this);
		}
	}
}