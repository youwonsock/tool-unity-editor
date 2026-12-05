using System;
using System.Collections.Generic;
using UnityEngine;

namespace Common.FlowField
{
    /// <summary>
    /// The reads both space modes share: samples, clamps and field info, and how
    /// a failed read becomes an exception.
    /// </summary>
    internal sealed partial class FlowFieldSession
    {
        // The read both modes share; it never throws.
        private FlowFieldSampleStatus TrySampleStatus(Vector3 worldPosition, out FlowFieldSample sample)
        {
            sample = FlowFieldSample.Stopped;
            if (!IsReady)
                return FlowFieldSampleStatus.NotReady;
            return FlowFieldSampler.Sample(_builder.PublishedField, worldPosition, Safety, _builder.LatestCells, out sample);
        }

        internal bool TrySample(Vector3 worldPosition, out FlowFieldSample sample)
            => TrySampleStatus(worldPosition, out sample) == FlowFieldSampleStatus.Sampled;

        /// <summary>
        /// <see cref="TrySample"/> for many positions in one call: what is the
        /// same for all of them (whether a field answers, the latest cells,
        /// the cell view) is found once. Each position gets the sample
        /// TrySample gives it, and <paramref name="sampled"/> what TrySample
        /// returns for it. Returns how many were sampled.
        /// </summary>
        internal int TrySampleMany(ReadOnlySpan<Vector3> positions, Span<FlowFieldSample> samples, Span<bool> sampled)
        {
            CheckBatch(positions.Length, samples.Length, sampled.Length);
            if (!IsReady)
                return FlowFieldSampler.SampleNone(positions.Length, samples, sampled);
            return FlowFieldSampler.SampleMany(_builder.PublishedField, positions, Safety, _builder.LatestCells, samples, sampled);
        }

        /// <summary><see cref="TrySampleGoal"/> for many positions; see <see cref="TrySampleMany"/>.</summary>
        internal int TrySampleGoalMany(int id, ReadOnlySpan<Vector3> positions, Span<FlowFieldSample> samples, Span<bool> sampled)
        {
            CheckBatch(positions.Length, samples.Length, sampled.Length);
            FlowFieldField field = GoalField(id);
            if (field == null)
                return FlowFieldSampler.SampleNone(positions.Length, samples, sampled);
            return Goals.Find(id)?.Seeds != null && Stitch != null
                ? FlowFieldSampler.SampleManyStitched(field, positions, Safety, GoalCells(), Stitch, samples, sampled)
                : FlowFieldSampler.SampleMany(field, positions, Safety, GoalCells(), samples, sampled);
        }

        /// <summary>
        /// A batch read's results need an entry for every position; a Manager
        /// with no session checks this too, so a short span fails the same way
        /// whatever the state.
        /// </summary>
        internal static void CheckBatch(int positions, int samples, int sampled)
        {
            if (samples < positions)
                throw new ArgumentException("The samples span is shorter than the positions.", nameof(samples));
            if (sampled < positions)
                throw new ArgumentException("The sampled span is shorter than the positions.", nameof(sampled));
        }

        internal FlowFieldSample Sample(Vector3 worldPosition)
        {
            FlowFieldSampleStatus status = TrySampleStatus(worldPosition, out FlowFieldSample sample);
            if (status != FlowFieldSampleStatus.Sampled)
                throw FlowFieldFailures.ForSample(status, nameof(worldPosition));
            return sample;
        }

        // The clamp both modes share; it never throws. It uses the latest
        // grid: Surface2D grids clamp X and Z, Volume3D grids all three axes.
        private FlowFieldClampStatus TryClampStatus(Vector3 worldPosition, out FlowFieldClampResult result)
        {
            result = default;
            if (!IsInitialized)
                return FlowFieldClampStatus.NotInitialized;
            if (!FlowFieldGridSpace.IsFinite(worldPosition))
                return FlowFieldClampStatus.NonFinite;
            FlowFieldGridSpace grid = _builder.LatestGrid;
            if (!grid.IsValid)
                return FlowFieldClampStatus.NoGrid;
            bool volume = grid.SpaceMode == FlowFieldSpaceMode.Volume3D;
            Vector3 clamped = volume ? grid.ClampWorldXYZ(worldPosition) : grid.ClampWorldXZ(worldPosition);
            result = new FlowFieldClampResult(
                clamped,
                !Mathf.Approximately(worldPosition.x, clamped.x),
                volume && !Mathf.Approximately(worldPosition.y, clamped.y),
                !Mathf.Approximately(worldPosition.z, clamped.z));
            return FlowFieldClampStatus.Clamped;
        }

        internal bool TryClampPositionToGrid(Vector3 worldPosition, out FlowFieldClampResult result)
            => TryClampStatus(worldPosition, out result) == FlowFieldClampStatus.Clamped;

        /// <summary>The nearest point inside the latest grid.</summary>
        internal FlowFieldClampResult ClampPositionToGrid(Vector3 worldPosition)
        {
            FlowFieldClampStatus status = TryClampStatus(worldPosition, out FlowFieldClampResult result);
            if (status != FlowFieldClampStatus.Clamped)
                throw FlowFieldFailures.ForClamp(status, nameof(worldPosition));
            return result;
        }

        // Only a session that can sample describes its field.
        internal bool TryGetFieldInfo(out FlowFieldFieldInfo info)
        {
            info = default;
            return IsReady && _builder.TryGetFieldInfo(Revision, out info);
        }

        /// <summary>
        /// The published field, for display and bakes. It is valid until the
        /// next pump, after which its arrays may be reused.
        /// </summary>
        internal bool TryGetPublishedField(out FlowFieldField field)
        {
            field = IsReady ? _builder.PublishedField : null;
            return field != null;
        }

        // ----- Additional Goals ---------------------------------------------
        // A Goal's field reads like the default one, with the same safety rule
        // and uncertain regions, from its own Goal layer.

        /// <summary>
        /// The newest cells an additional Goal's read knows: a build in
        /// progress first, else the default Goal's published agent layer when
        /// it is newer than the one the Goal was built on. A default build
        /// that publishes clears the uncertain regions it queried while the
        /// Goals are still on the older layer, so without these cells a Goal
        /// read would follow a path into a newly blocked cell.
        /// </summary>
        private sealed class GoalLatestCells : IFlowFieldLatestCells
        {
            internal IFlowFieldLatestCells Build;
            internal FlowFieldField Published;

            public bool TryCapture(FlowFieldField field, out FlowFieldStagedCells cells)
            {
                if (Build != null && Build.TryCapture(field, out cells))
                    return true;
                cells = default;
                FlowFieldField published = Published;
                if (published == null
                    || ReferenceEquals(published.Agent, field.Agent)
                    || !published.Grid.MatchesBounds(field.Grid)
                    || !ReferenceEquals(published.Scene?.Surface, field.Scene?.Surface))
                    return false;
                // Surface2D keeps no escape directions: a blocked cell's final
                // direction is its way out, as the default field's read uses.
                cells = new FlowFieldStagedCells(
                    published.Agent.Blocked,
                    published.Scene?.Surface,
                    published.Agent.EscapeDirections ?? published.Goal.FinalDirections);
                return true;
            }
        }

        private readonly GoalLatestCells _goalCells = new GoalLatestCells();

        // Reads happen on the main thread, one at a time.
        private IFlowFieldLatestCells GoalCells()
        {
            _goalCells.Build = _builder.LatestCells;
            _goalCells.Published = _builder.PublishedField;
            return _goalCells;
        }

        /// <summary>Whether the Goal's field answers samples.</summary>
        internal bool IsGoalReady(int id) => GoalField(id) != null;

        internal bool TrySampleGoal(int id, Vector3 worldPosition, out FlowFieldSample sample)
        {
            sample = FlowFieldSample.Stopped;
            FlowFieldField field = GoalField(id);
            return field != null && SampleGoalField(Goals.Find(id), field, worldPosition, out sample);
        }

        /// <summary>
        /// The touching areas a world Goal's read steps into, set by the world
        /// this session's Manager joined; null outside a world.
        /// </summary>
        internal IFlowFieldStitchSource Stitch { get; set; }

        // The builder's newer cells, for a touching area's reads.
        internal IFlowFieldLatestCells LatestCells => _builder.LatestCells;

        // A world Goal's steps may lead into a touching area: they are checked there.
        private bool SampleGoalField(FlowFieldGoalSet.Entry entry, FlowFieldField field, Vector3 worldPosition, out FlowFieldSample sample)
        {
            FlowFieldSampleStatus status = entry?.Seeds != null && Stitch != null
                ? FlowFieldSampler.SampleStitched(field, worldPosition, Safety, GoalCells(), Stitch, out sample)
                : FlowFieldSampler.Sample(field, worldPosition, Safety, GoalCells(), out sample);
            return status == FlowFieldSampleStatus.Sampled;
        }

        /// <summary>
        /// Samples the shared Goal the fewest steps away from the position's
        /// cell, the earliest added on a tie. Where no shared Goal reaches the
        /// cell (blocked, outside every reach), the earliest added shared Goal
        /// whose grid holds the position answers, as its own sample would.
        /// </summary>
        internal bool TrySampleNearestShared(Vector3 worldPosition, out FlowFieldSample sample, out int goalId)
        {
            sample = FlowFieldSample.Stopped;
            goalId = 0;
            if (!CanPump || !FlowFieldGridSpace.IsFinite(worldPosition))
                return false;
            FlowFieldField nearest = null;
            FlowFieldField fallback = null;
            int fallbackId = 0;
            int best = FlowFieldGoalLayer.Unreachable;
            FlowFieldGoalSet.Entry nearestEntry = null;
            FlowFieldGoalSet.Entry fallbackEntry = null;
            FlowFieldField published = _builder.PublishedField;
            IReadOnlyList<FlowFieldGoalSet.Entry> entries = Goals.Entries;
            for (int i = 0; i < entries.Count; i++)
            {
                FlowFieldGoalSet.Entry entry = entries[i];
                FlowFieldField field = Readable(entry.Field, published);
                if (entry.Kind != FlowFieldGoalKind.Shared
                    || field == null
                    || !FlowFieldSampler.TryLocate(field, worldPosition, out int index))
                    continue;
                if (fallback == null)
                {
                    fallback = field;
                    fallbackId = entry.Id;
                    fallbackEntry = entry;
                }
                int[] distances = field.Goal.Distances;
                if (distances == null || distances[index] >= best)
                    continue;
                best = distances[index];
                nearest = field;
                nearestEntry = entry;
                goalId = entry.Id;
            }
            if (nearest == null)
            {
                nearest = fallback;
                nearestEntry = fallbackEntry;
                goalId = fallbackId;
            }
            if (nearest == null)
                return false;
            return SampleGoalField(nearestEntry, nearest, worldPosition, out sample);
        }

        /// <summary>The Goal's field, valid until the next pump, or null.</summary>
        internal FlowFieldField GoalField(int id)
            => CanPump ? Readable(Goals.Find(id)?.Field, _builder.PublishedField) : null;

        // A Goal's field answers while the default Goal's field is published
        // on the same grid: a new grid hides both until each is built on it.
        private static FlowFieldField Readable(FlowFieldField field, FlowFieldField published)
            => field != null && published != null && field.Grid.MatchesBounds(published.Grid) ? field : null;
    }
}
