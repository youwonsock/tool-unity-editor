using System;
using UnityEngine;

namespace Common.FlowField
{
    /// <summary>
    /// Reads the FlowField at many positions in one call, for a movement system that steps all its
    /// movers together. Each position gets exactly the sample
    /// <see cref="IFlowFieldProvider.TrySample(Vector3, out FlowFieldSample)"/> gives it; what is
    /// the same for every position (whether a field answers, and the cells a build in progress
    /// knows) is found once for the call instead of once for each. The calls never throw for a
    /// position or a state, and allocate nothing.
    /// <see cref="FlowFieldManager"/> implements it. A caller that holds only an
    /// <see cref="IFlowFieldProvider"/> uses the TrySampleMany extension
    /// (<see cref="FlowFieldProviderExtensions"/>), which reads one position at a time from a
    /// provider that has no batch read.
    /// </summary>
    public interface IFlowFieldBatchProvider
    {
        /// <summary>
        /// Reads the published field at each position. <paramref name="samples"/>[i] and
        /// <paramref name="sampled"/>[i] receive what TrySample gives and returns for
        /// <paramref name="worldPositions"/>[i]: where it returns false, the sample is
        /// <see cref="FlowFieldSample.Stopped"/>.
        /// </summary>
        /// <returns>How many positions were sampled.</returns>
        /// <exception cref="ArgumentException">
        /// <paramref name="samples"/> or <paramref name="sampled"/> is shorter than
        /// <paramref name="worldPositions"/>.
        /// </exception>
        int TrySampleMany(ReadOnlySpan<Vector3> worldPositions, Span<FlowFieldSample> samples, Span<bool> sampled);

        /// <summary>
        /// <see cref="TrySampleMany(ReadOnlySpan{Vector3}, Span{FlowFieldSample}, Span{bool})"/> on the field
        /// of an additional Goal, as
        /// <see cref="IFlowFieldProvider.TrySample(Vector3, FlowFieldGoalHandle, out FlowFieldSample)"/>
        /// reads it. No position is sampled for a handle that names no Goal of this Manager.
        /// </summary>
        int TrySampleMany(
            ReadOnlySpan<Vector3> worldPositions,
            FlowFieldGoalHandle goal,
            Span<FlowFieldSample> samples,
            Span<bool> sampled);

        /// <summary>
        /// <see cref="TrySampleMany(ReadOnlySpan{Vector3}, Span{FlowFieldSample}, Span{bool})"/> on the agent
        /// type's field. No position is sampled for a type this Manager does not have.
        /// </summary>
        int TrySampleMany(
            ReadOnlySpan<Vector3> worldPositions,
            FlowFieldAgentType type,
            Span<FlowFieldSample> samples,
            Span<bool> sampled);

        /// <summary>
        /// <see cref="TrySampleMany(ReadOnlySpan{Vector3}, Span{FlowFieldSample}, Span{bool})"/> on the agent
        /// type's field of an additional Goal.
        /// </summary>
        int TrySampleMany(
            ReadOnlySpan<Vector3> worldPositions,
            FlowFieldGoalHandle goal,
            FlowFieldAgentType type,
            Span<FlowFieldSample> samples,
            Span<bool> sampled);
    }

    /// <summary>The batch read for any <see cref="IFlowFieldProvider"/>.</summary>
    public static class FlowFieldProviderExtensions
    {
        /// <summary>
        /// <see cref="IFlowFieldBatchProvider.TrySampleMany(ReadOnlySpan{Vector3}, Span{FlowFieldSample}, Span{bool})"/>
        /// when the provider has it; otherwise one
        /// <see cref="IFlowFieldProvider.TrySample(Vector3, out FlowFieldSample)"/> for each position,
        /// with the same results.
        /// </summary>
        /// <returns>How many positions were sampled.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="provider"/> is null.</exception>
        /// <exception cref="ArgumentException">
        /// <paramref name="samples"/> or <paramref name="sampled"/> is shorter than
        /// <paramref name="worldPositions"/>.
        /// </exception>
        public static int TrySampleMany(
            this IFlowFieldProvider provider,
            ReadOnlySpan<Vector3> worldPositions,
            Span<FlowFieldSample> samples,
            Span<bool> sampled)
        {
            if (provider == null)
                throw new ArgumentNullException(nameof(provider));
            if (provider is IFlowFieldBatchProvider batch)
                return batch.TrySampleMany(worldPositions, samples, sampled);
            FlowFieldSession.CheckBatch(worldPositions.Length, samples.Length, sampled.Length);
            int count = 0;
            for (int i = 0; i < worldPositions.Length; i++)
            {
                sampled[i] = provider.TrySample(worldPositions[i], out samples[i]);
                if (sampled[i])
                    count++;
            }
            return count;
        }

        /// <summary>
        /// <see cref="TrySampleMany(IFlowFieldProvider, ReadOnlySpan{Vector3}, Span{FlowFieldSample}, Span{bool})"/>
        /// on the field of an additional Goal.
        /// </summary>
        public static int TrySampleMany(
            this IFlowFieldProvider provider,
            ReadOnlySpan<Vector3> worldPositions,
            FlowFieldGoalHandle goal,
            Span<FlowFieldSample> samples,
            Span<bool> sampled)
        {
            if (provider == null)
                throw new ArgumentNullException(nameof(provider));
            if (provider is IFlowFieldBatchProvider batch)
                return batch.TrySampleMany(worldPositions, goal, samples, sampled);
            FlowFieldSession.CheckBatch(worldPositions.Length, samples.Length, sampled.Length);
            int count = 0;
            for (int i = 0; i < worldPositions.Length; i++)
            {
                sampled[i] = provider.TrySample(worldPositions[i], goal, out samples[i]);
                if (sampled[i])
                    count++;
            }
            return count;
        }

        /// <summary>
        /// <see cref="TrySampleMany(IFlowFieldProvider, ReadOnlySpan{Vector3}, Span{FlowFieldSample}, Span{bool})"/>
        /// on the agent type's field.
        /// </summary>
        public static int TrySampleMany(
            this IFlowFieldProvider provider,
            ReadOnlySpan<Vector3> worldPositions,
            FlowFieldAgentType type,
            Span<FlowFieldSample> samples,
            Span<bool> sampled)
        {
            if (provider == null)
                throw new ArgumentNullException(nameof(provider));
            if (provider is IFlowFieldBatchProvider batch)
                return batch.TrySampleMany(worldPositions, type, samples, sampled);
            FlowFieldSession.CheckBatch(worldPositions.Length, samples.Length, sampled.Length);
            int count = 0;
            for (int i = 0; i < worldPositions.Length; i++)
            {
                sampled[i] = provider.TrySample(worldPositions[i], type, out samples[i]);
                if (sampled[i])
                    count++;
            }
            return count;
        }

        /// <summary>
        /// <see cref="TrySampleMany(IFlowFieldProvider, ReadOnlySpan{Vector3}, Span{FlowFieldSample}, Span{bool})"/>
        /// on the agent type's field of an additional Goal.
        /// </summary>
        public static int TrySampleMany(
            this IFlowFieldProvider provider,
            ReadOnlySpan<Vector3> worldPositions,
            FlowFieldGoalHandle goal,
            FlowFieldAgentType type,
            Span<FlowFieldSample> samples,
            Span<bool> sampled)
        {
            if (provider == null)
                throw new ArgumentNullException(nameof(provider));
            if (provider is IFlowFieldBatchProvider batch)
                return batch.TrySampleMany(worldPositions, goal, type, samples, sampled);
            FlowFieldSession.CheckBatch(worldPositions.Length, samples.Length, sampled.Length);
            int count = 0;
            for (int i = 0; i < worldPositions.Length; i++)
            {
                sampled[i] = provider.TrySample(worldPositions[i], goal, type, out samples[i]);
                if (sampled[i])
                    count++;
            }
            return count;
        }
    }
}
