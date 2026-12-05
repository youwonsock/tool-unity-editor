using System;
using UnityEngine;

namespace Common.FlowField.Samples
{
    /// <summary>
    /// The smallest sample: a scene driven by components alone. The Goal is a
    /// FlowFieldGoalTarget, the gate a FlowFieldDynamicObstacle and the slow
    /// patch a FlowFieldSpeedModifier, each reporting its own changes, so this
    /// controller never calls SetGoal or a notify method. It only spawns the
    /// agents and steps them with one batch read each FixedUpdate.
    /// </summary>
    [DefaultExecutionOrder(10)]
    public sealed class FlowFieldComponentsSampleController : FlowFieldSampleControllerBase
    {
        [Header("FlowField")]
        [SerializeField] private FlowFieldManager _manager;
        [SerializeField] private FlowFieldSampleAgent _agentPrefab;
        [SerializeField] private Transform _agentRoot;

        [Header("Agents")]
        [SerializeField, Min(1)] private int _agentCount = 100;
        [SerializeField, Min(1)] private int _agentsPerRow = 10;
        [SerializeField] private Vector3 _spawnCorner = new Vector3(-16f, 0.5f, -16f);
        [SerializeField, Min(0.1f)] private float _spawnSpacing = 0.8f;
        [SerializeField, Min(0.1f)] private float _agentSpeed = 3f;
        [SerializeField, Min(0.1f)] private float _agentAcceleration = 8f;

        /// <summary>The agents spawned so far.</summary>
        public int AgentCount => Agents.Count;

        private void Start()
        {
            if (_manager == null || _agentPrefab == null || _agentRoot == null)
                throw new InvalidOperationException("The components sample requires a Manager, an Agent Prefab and an Agent Root.");
            try
            {
                for (int index = 0; index < _agentCount; index++)
                {
                    Vector3 position = _spawnCorner
                        + new Vector3(index % _agentsPerRow, 0f, index / _agentsPerRow) * _spawnSpacing;
                    FlowFieldSampleAgent agent = Instantiate(_agentPrefab, position, Quaternion.identity, _agentRoot);
                    // Owned before it is configured, so a failed spawn is released with the rest.
                    OwnAgent(agent);
                    agent.name = $"Agent_{index + 1:000}";
                    ConfigureAndInitializeAgent(agent, _manager, _agentSpeed, _agentAcceleration);
                }
            }
            catch
            {
                ReleaseOwnedAgents();
                throw;
            }
        }

        // The agents brake while the field is not ready: a batch read then
        // gives no sample, as a single TrySample returns false.
        private void FixedUpdate()
        {
            if (_manager != null)
                SimulateOwnedAgents(_manager, Time.fixedDeltaTime);
        }

        private void OnDestroy() => ReleaseOwnedAgents();
    }
}
