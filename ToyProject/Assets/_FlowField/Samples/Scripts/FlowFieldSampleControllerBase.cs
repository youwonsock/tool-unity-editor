using System;
using System.Collections.Generic;
using UnityEngine;

namespace Common.FlowField.Samples
{
    /// <summary>
    /// Shared ownership and failure-cleanup boundary for the sample
    /// controllers.  A concrete sample still owns its authoring settings and
    /// goal policy; this type owns only the agent lifecycle that is identical
    /// for every sample.
    /// </summary>
    public abstract class FlowFieldSampleControllerBase : MonoBehaviour
    {
        private readonly List<FlowFieldSampleAgent> _ownedAgents =
            new List<FlowFieldSampleAgent>(64);

        /// <summary>
        /// Concrete samples may inspect their owned collection for sample
        /// specific diagnostics, but creation and disposal must go through
        /// the helpers below.
        /// </summary>
        protected List<FlowFieldSampleAgent> Agents => _ownedAgents;

        /// <summary>
        /// Takes ownership before any user/component initialization runs.  This
        /// makes a partially configured spawn recoverable from one place.
        /// </summary>
        protected void OwnAgent(FlowFieldSampleAgent agent)
        {
            if (agent == null)
                throw new ArgumentNullException(nameof(agent));
            _ownedAgents.Add(agent);
        }

        protected void ConfigureAndInitializeAgent(
            FlowFieldSampleAgent agent,
            IFlowFieldProvider provider,
            float moveSpeed,
            float maxAcceleration)
        {
            if (agent == null)
                throw new ArgumentNullException(nameof(agent));
            OwnAgentIfMissing(agent);
            agent.Configure(provider, moveSpeed, maxAcceleration);
            if (!agent.IsInitialized)
                agent.Init();
        }

        // One entry per owned agent, kept between steps so a step allocates nothing.
        private Vector3[] _samplePositions = Array.Empty<Vector3>();
        private FlowFieldSample[] _samples = Array.Empty<FlowFieldSample>();
        private bool[] _sampled = Array.Empty<bool>();

        /// <summary>
        /// Steps every owned agent with one batch read of the provider they
        /// all follow: the positions are gathered, read together
        /// (<see cref="FlowFieldProviderExtensions"/>), and each agent steers
        /// by its own sample. Each agent gets the sample its own TrySample
        /// would give it; the batch only saves what is the same for all of
        /// them. A missing or uninitialized agent is skipped, or thrown for.
        /// </summary>
        protected void SimulateOwnedAgents(IFlowFieldProvider provider, float deltaTime, bool throwOnMissing = false)
        {
            if (provider == null)
                throw new ArgumentNullException(nameof(provider));
            int count = _ownedAgents.Count;
            if (_samplePositions.Length < count)
            {
                _samplePositions = new Vector3[count];
                _samples = new FlowFieldSample[count];
                _sampled = new bool[count];
            }

            for (int index = 0; index < count; index++)
            {
                FlowFieldSampleAgent agent = _ownedAgents[index];
                if (agent == null || !agent.IsInitialized)
                {
                    if (throwOnMissing)
                        throw new InvalidOperationException($"FlowField agent {index} is missing or not initialized.");
                    // No position: the read gives it no sample, and it is skipped below.
                    _samplePositions[index] = new Vector3(float.NaN, float.NaN, float.NaN);
                    continue;
                }
                _samplePositions[index] = agent.SamplePosition;
            }

            provider.TrySampleMany(
                new ReadOnlySpan<Vector3>(_samplePositions, 0, count),
                new Span<FlowFieldSample>(_samples, 0, count),
                new Span<bool>(_sampled, 0, count));

            for (int index = 0; index < count; index++)
            {
                FlowFieldSampleAgent agent = _ownedAgents[index];
                if (agent != null && agent.IsInitialized)
                    agent.Simulate(deltaTime, _sampled[index], in _samples[index]);
            }
        }

        /// <summary>
        /// Releases and destroys all owned agents.  It is intentionally
        /// idempotent so callers can use it from both failure paths and
        /// OnDestroy without having to track a second lifecycle flag.
        /// </summary>
        protected void ReleaseOwnedAgents()
        {
            for (int index = _ownedAgents.Count - 1; index >= 0; index--)
            {
                FlowFieldSampleAgent agent = _ownedAgents[index];
                if (agent == null)
                    continue;

                if (agent.IsInitialized || agent.IsFaulted)
                    agent.Release();
                if (agent.gameObject != null)
                    Destroy(agent.gameObject);
            }

            _ownedAgents.Clear();
        }

        private void OwnAgentIfMissing(FlowFieldSampleAgent agent)
        {
            if (!_ownedAgents.Contains(agent))
                _ownedAgents.Add(agent);
        }

        /// <summary>
        /// Index of the authored goal matching a published goal position, or -1.
        /// </summary>
        protected static int FindGoalIndex(Vector3[] goalPositions, Vector3 position)
        {
            for (int index = 0; index < goalPositions.Length; index++)
                if (FlowFieldSampleMath.Approximately(goalPositions[index], position))
                    return index;
            return -1;
        }
    }
}
