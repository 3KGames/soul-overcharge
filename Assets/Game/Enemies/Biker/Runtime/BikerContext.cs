using UnityEngine;
using Dreamteck.Splines;
using VContainer;
using Common.Runtime.StateMachine;
using Common.Runtime;
using Game.Road.Runtime.Components;

namespace Enemies.Biker.Runtime
{
    [RequireComponent(typeof(Rigidbody))]
    public class BikerContext : MonoBehaviour
    {
        [Header("Ссылки")]
        public Animator Animator;
        public Rigidbody Rb;

        [Header("Настройки: Погоня")]
        public float CatchUpBonusSpeed = 15f; 
        public float Acceleration = 20f;      

        [Header("Настройки: Параллельная езда")]
        public float ParallelDistanceOffset = 0f; 
        public float ParallelStickiness = 10f;    
        public float LateralChangeSpeed = 5f;     

        [Header("Настройки: Полосы и Обгон")]
        public float LaneWidth = 3f; 
        public float WaitBehindDistance = 15f;
        public float LaneChangeCooldown = 2f;

		[Header("Настройки: Атака")]
		public float MinTimeBetweenAttacks = 2f;
		public float MaxTimeBetweenAttacks = 5f;
		public float AttackDamage = 15f;
		public BikerAttackZone AttackZone;
		public Transform VisualModel;
		
        [Header("Здоровье и Урон")]
        public float MaxHealth = 100f;
        public float CurrentHealth { get; private set; }
        public float RamDamageMultiplier = 2f; 
        public float MinImpactForce = 5f;      

        public float CurrentSpeed { get; private set; }
        public float CurrentAcceleration { get; private set; } 
        public float PlayerSpeed { get; private set; }
        public float DistanceToPlayer { get; private set; } 

        public RoadPathNode CurrentRoad { get; private set; }
        public RoadPathNode PlayerRoad { get; private set; }
        
        public int TargetLane { get; private set; }
        public int PlayerLane { get; private set; }
        public float EffectiveDistanceOffset { get; private set; }

        private Transform _playerTransform;
        private Rigidbody _playerRb;

        private BikerStateMachine _stateMachine;
        private PlayerTracker _playerTracker;
        private float _speedDampVelocity; 
        private float _laneChangeTimer;

        [Inject]
        public void Construct(BikerStateMachine stateMachine, PlayerTracker playerTracker)
        {
            _stateMachine = stateMachine;
            _playerTracker = playerTracker;
        }
		
		public void OpenAttackZone() => AttackZone.SetActive(true);
		public void CloseAttackZone() => AttackZone.SetActive(false);

        private void Awake()
        {
            CurrentHealth = MaxHealth;
            if (Rb == null) Rb = GetComponent<Rigidbody>();
        }

        private void Start()
        {
            Rb.isKinematic = false;
            Rb.interpolation = RigidbodyInterpolation.Interpolate;
            Rb.useGravity = true;

            _playerTransform = _playerTracker.PlayerTransform;
            _playerRb = _playerTracker.PlayerRb;

            if (_playerTransform == null)
            {
                Debug.LogError("[Enemy] Игрок еще не зарегистрирован в PlayerTracker!");
                return;
            }

            CurrentRoad = FindClosestRoad(transform.position);
            PlayerRoad = FindClosestRoad(_playerTransform.position);

            int startLanes = 1;
            if (CurrentRoad != null)
            {
                startLanes = 0;
                for (int i = 0; i <= 16; i++)
                    if (CurrentRoad.IsLaneActiveAt(i, 0f)) startLanes++;
                if (startLanes <= 0) startLanes = 1;
            }
            TargetLane = Random.Range(0, startLanes);
            EffectiveDistanceOffset = ParallelDistanceOffset;

            _stateMachine.Switch(BikerStateType.Chase);
			
			if (AttackZone != null)
			{
				AttackZone.Setup(AttackDamage);
				AttackZone.SetActive(false);
			}
        }

		private void FixedUpdate()
		{
			if (CurrentRoad == null || _playerTransform == null) return;

			CurrentRoad = CheckRoadTransition(CurrentRoad, transform.position);
			PlayerRoad = CheckRoadTransition(PlayerRoad, _playerTransform.position);

			SplineSample currentSample = CurrentRoad.spline.Project(transform.position);
			CurrentSpeed = Vector3.Dot(Rb.linearVelocity, currentSample.forward);

			SplineSample playerSample = PlayerRoad.spline.Project(_playerTransform.position);
			PlayerSpeed = Vector3.Dot(_playerRb.linearVelocity, playerSample.forward);

			CalculateRelativeDistance();
            
			UpdateLaneLogic(playerSample);

			UpdateMirroring(playerSample);

			_stateMachine.Update();
		}
		
		private void UpdateMirroring(SplineSample playerSample)
		{
			Vector3 directionToBiker = transform.position - _playerTransform.position;

			float lateralDot = Vector3.Dot(directionToBiker, playerSample.right);

			bool isLeft = lateralDot < 0f;

			if (VisualModel != null)
			{
				Vector3 scale = VisualModel.localScale;
			
				scale.x = Mathf.Abs(scale.x) * (isLeft ? 1f : -1f);
				VisualModel.localScale = scale;
			}
		}
		
        private void UpdateLaneLogic(SplineSample playerSample)
        {
            int laneCount = 1;
            if (CurrentRoad != null)
            {
                laneCount = 0;
                for (int i = 0; i <= 16; i++)
                    if (CurrentRoad.IsLaneActiveAt(i, 0f)) laneCount++;
                if (laneCount <= 0) laneCount = 1;
            }
            
            if (TargetLane >= laneCount) TargetLane = laneCount - 1;

            float playerLateralOffset = Vector3.Dot(_playerTransform.position - playerSample.position, playerSample.right);
            PlayerLane = CalculateLaneIndex(playerLateralOffset, laneCount);

            _laneChangeTimer -= Time.fixedDeltaTime;

            bool isBlocked = (TargetLane == PlayerLane && DistanceToPlayer > 0 && DistanceToPlayer < 40f);

            if (isBlocked)
            {
                if (_laneChangeTimer <= 0f && laneCount > 1)
                {
                    int newLane = TargetLane;
                    int attempts = 0;
                    
                    while ((newLane == TargetLane || newLane == PlayerLane) && attempts < 10)
                    {
                        newLane = Random.Range(0, laneCount);
                        attempts++;
                    }
                    
                    TargetLane = newLane;
                    _laneChangeTimer = LaneChangeCooldown;
                }
                else
                {
                    EffectiveDistanceOffset = -WaitBehindDistance;
                }
            }
            else
            {
                EffectiveDistanceOffset = ParallelDistanceOffset;
            }
        }

        private int CalculateLaneIndex(float offset, int laneCount)
        {
            float totalWidth = laneCount * LaneWidth;
            float startOffset = (-totalWidth / 2f) + (LaneWidth / 2f);
            
            int lane = Mathf.RoundToInt((offset - startOffset) / LaneWidth);
            return Mathf.Clamp(lane, 0, laneCount - 1);
        }

        public float GetLaneCenter(int laneIndex)
        {
            int laneCount = 1;
            if (CurrentRoad != null)
            {
                laneCount = 0;
                for (int i = 0; i <= 16; i++)
                    if (CurrentRoad.IsLaneActiveAt(i, 0f)) laneCount++;
                if (laneCount <= 0) laneCount = 1;
            }
            laneIndex = Mathf.Clamp(laneIndex, 0, laneCount - 1);
            
            float totalWidth = laneCount * LaneWidth;
            float startOffset = (-totalWidth / 2f) + (LaneWidth / 2f);
            return startOffset + (laneIndex * LaneWidth);
        }

        private RoadPathNode FindClosestRoad(Vector3 targetPosition)
        {
            RoadPathNode[] allRoads = Object.FindObjectsByType<RoadPathNode>(FindObjectsSortMode.None);
            RoadPathNode closestRoad = null;
            float minDistance = float.MaxValue;

            foreach (var road in allRoads)
            {
                if (road.spline == null) continue;
                SplineSample sample = road.spline.Project(targetPosition);
                float dist = Vector3.Distance(targetPosition, sample.position);
                if (dist < minDistance)
                {
                    minDistance = dist;
                    closestRoad = road;
                }
            }
            return closestRoad;
        }

        private RoadPathNode CheckRoadTransition(RoadPathNode road, Vector3 pos)
        {
            if (road == null) return null;
            SplineSample sample = road.spline.Project(pos);

            if (sample.percent >= 0.99f)
            {
                foreach (var next in road.NextPaths)
                {
                    if (next != null) return next as RoadPathNode;
                }
            }
            if (sample.percent <= 0.01f)
            {
                foreach (var prev in road.PreviousPaths)
                {
                    if (prev != null) return prev as RoadPathNode;
                }
            }

            return road; 
        }

        private static RoadPathNode GetFirstNext(RoadPathNode node)
        {
            if (node == null || node.NextPaths == null || node.NextPaths.Count == 0) return null;
            return node.NextPaths[0] as RoadPathNode;
        }

        private static RoadPathNode GetFirstPrevious(RoadPathNode node)
        {
            if (node == null || node.PreviousPaths == null || node.PreviousPaths.Count == 0) return null;
            return node.PreviousPaths[0] as RoadPathNode;
        }

        private void CalculateRelativeDistance()
        {
            float enemyDistOnSpline = CurrentRoad.spline.CalculateLength(0.0, CurrentRoad.spline.Project(transform.position).percent);
            float playerDistOnSpline = PlayerRoad.spline.CalculateLength(0.0, PlayerRoad.spline.Project(_playerTransform.position).percent);

            if (CurrentRoad == PlayerRoad)
            {
                DistanceToPlayer = playerDistOnSpline - enemyDistOnSpline;
                return;
            }

            float dist = CurrentRoad.Length - enemyDistOnSpline;
            RoadPathNode curr = GetFirstNext(CurrentRoad);
            int maxDepth = 20; 
            
            while (curr != null && maxDepth > 0)
            {
                if (curr == PlayerRoad) 
                {
                    DistanceToPlayer = dist + playerDistOnSpline;
                    return;
                }
                dist += curr.Length;
                curr = GetFirstNext(curr);
                maxDepth--;
            }

            dist = -enemyDistOnSpline;
            curr = GetFirstPrevious(CurrentRoad);
            maxDepth = 20;

            while (curr != null && maxDepth > 0)
            {
                if (curr == PlayerRoad)
                {
                    DistanceToPlayer = dist - (curr.Length - playerDistOnSpline);
                    return;
                }
                dist -= curr.Length;
                curr = GetFirstPrevious(curr);
                maxDepth--;
            }

            DistanceToPlayer = 0f; 
        }

        private void ApplyMovement(float targetSpeed, float targetLateral, float accel)
        {
            float newSpeed = Mathf.MoveTowards(CurrentSpeed, targetSpeed, accel * Time.fixedDeltaTime);
            CurrentAcceleration = (newSpeed - CurrentSpeed) / Time.fixedDeltaTime;

            SplineSample currentSample = CurrentRoad.spline.Project(transform.position);
            float currentLateralOffset = Vector3.Dot(transform.position - currentSample.position, currentSample.right);
            
            float lateralVelocityAmount = (targetLateral - currentLateralOffset) * LateralChangeSpeed;

            Vector3 forwardVel = currentSample.forward * newSpeed;
            Vector3 lateralVel = currentSample.right * lateralVelocityAmount;
            
            Rb.linearVelocity = new Vector3(forwardVel.x + lateralVel.x, Rb.linearVelocity.y, forwardVel.z + lateralVel.z);

            Quaternion targetRot = Quaternion.LookRotation(currentSample.forward, currentSample.up);
            Rb.MoveRotation(Quaternion.Slerp(Rb.rotation, targetRot, 15f * Time.fixedDeltaTime));
        }

        public void ApplyChaseMovement(float targetSpeed, float targetLateral)
        {
            ApplyMovement(targetSpeed, targetLateral, Acceleration);
        }

        public void ApplyParallelMovement(float distanceError, float targetLateral)
        {
            float idealSpeed = PlayerSpeed + (distanceError * ParallelStickiness);
            float targetSpeed = Mathf.SmoothDamp(CurrentSpeed, idealSpeed, ref _speedDampVelocity, 0.15f);
            targetSpeed = Mathf.Max(0f, targetSpeed); 
            ApplyMovement(targetSpeed, targetLateral, Acceleration * 1.5f); 
        }

        private void OnCollisionEnter(Collision collision)
        {
            if (collision.gameObject.CompareTag("Player"))
            {
                float impactForce = collision.relativeVelocity.magnitude;
                if (impactForce >= MinImpactForce)
                {
                    TakeDamage(impactForce * RamDamageMultiplier, collision.relativeVelocity);
                }
            }
        }

        public void TakeDamage(float amount, Vector3 impactVelocity)
        {
            if (CurrentHealth <= 0) return; 

            CurrentHealth -= amount;
            if (CurrentHealth <= 0)
            {
                _stateMachine.Switch(BikerStateType.Dead);
                Rb.AddTorque(Random.insideUnitSphere * impactVelocity.magnitude * 2000f);
            }
        }
    }
}