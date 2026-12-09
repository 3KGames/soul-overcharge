using Common.Runtime;
using Game.Enemies.Behavior;
using Game.Enemies.Vehicle;
using UnityEngine;
using VContainer;
using VContainer.Unity;

namespace Game.Road.Tests.PlayMode
{
    /// <summary>
    /// Лёгкий VContainer LifetimeScope для тестовой сцены-песочницы дорог и ИИ.
    /// </summary>
    public sealed class RoadTestLifetimeScope : LifetimeScope
    {
        [Tooltip("Опционально: пустышка-игрок на сцене. Если не назначена, враги едут с CruiseSpeed.")]
        [SerializeField] private Transform _optionalDummyPlayer;

        protected override void Configure(IContainerBuilder builder)
        {
            builder.Register<RoadTrackingService>(Lifetime.Singleton);
            builder.Register<PurePursuitService>(Lifetime.Singleton);
            builder.Register<EnemyVehiclePhysicsService>(Lifetime.Singleton);
            builder.Register<EnemyDrivetrainService>(Lifetime.Singleton);
            builder.Register<NarrowingDetectionService>(Lifetime.Singleton);
            builder.Register<AgentSpatialRegistry>(Lifetime.Singleton);

            // PlayerTracker — обычный C#-класс, безопасно принимает null вместо CarService
            var playerTracker = new PlayerTracker(null);
            if (_optionalDummyPlayer != null)
            {
                playerTracker.RegisterPlayer(
                    _optionalDummyPlayer,
                    _optionalDummyPlayer.GetComponent<Rigidbody>());
            }
            builder.RegisterInstance(playerTracker);

            builder.Register<EnemyBrainFactory>(
                resolver => new EnemyBrainFactory(
                    resolver.Resolve<PlayerTracker>(),
                    resolver.Resolve<NarrowingDetectionService>()),
                Lifetime.Singleton);

            // Инжектим уже стоящие на сцене машины (если тест запускается напрямую без SandboxRunner)
            builder.RegisterBuildCallback(resolver =>
            {
                var vehicles = FindObjectsByType<EnemyVehicleController>(FindObjectsSortMode.None);
                for (int i = 0; i < vehicles.Length; i++)
                {
                    resolver.InjectGameObject(vehicles[i].gameObject);
                }
            });
        }
    }
}
