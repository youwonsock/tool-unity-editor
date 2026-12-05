using System;
using UnityEngine;

namespace Common.FlowField
{
    /// <summary>Why a read of the published field produced no sample.</summary>
    internal enum FlowFieldSampleStatus
    {
        Sampled,
        NotReady,
        NonFinite,
        OutOfGrid,
    }

    /// <summary>
    /// Reads a published field in either space mode and applies
    /// <see cref="FlowFieldSampleSafetyRule"/> to the cell. It picks the mode's
    /// <see cref="IFlowFieldCellView"/> once per read and never throws; the
    /// session turns a failed status into the exception its contract names.
    /// </summary>
    internal static class FlowFieldSampler
    {
        internal static FlowFieldSampleStatus Sample(
            FlowFieldField field,
            Vector3 worldPosition,
            FlowFieldSafety regions,
            IFlowFieldLatestCells latest,
            out FlowFieldSample sample)
        {
            sample = FlowFieldSample.Stopped;
            if (field == null)
                return FlowFieldSampleStatus.NotReady;
            if (!FlowFieldGridSpace.IsFinite(worldPosition))
                return FlowFieldSampleStatus.NonFinite;
            if (!field.Grid.ContainsWorldPosition(worldPosition))
                return FlowFieldSampleStatus.OutOfGrid;

            // The latest cells serve only when they describe this field.
            FlowFieldStagedCells staged = default;
            bool hasStaged = latest != null && latest.TryCapture(field, out staged);
            if (field.Grid.SpaceMode == FlowFieldSpaceMode.Volume3D)
                return Sample(new FlowFieldVolumeCellView(field, in staged, hasStaged, regions), worldPosition, out sample);
            return Sample(new FlowFieldSurfaceCellView(field, in staged, hasStaged, regions), worldPosition, out sample);
        }

        // Reused by every stitched read; reads run on the main thread.
        private static readonly FlowFieldStitchedViews<FlowFieldSurfaceCellView> SurfaceStitch
            = new FlowFieldStitchedViews<FlowFieldSurfaceCellView>();
        private static readonly FlowFieldStitchedViews<FlowFieldVolumeCellView> VolumeStitch
            = new FlowFieldStitchedViews<FlowFieldVolumeCellView>();

        /// <summary>
        /// <see cref="Sample"/> of a world Goal's field, whose steps may lead
        /// into the touching areas <paramref name="stitch"/> names: the rule
        /// checks those steps against the cells they land in.
        /// </summary>
        internal static FlowFieldSampleStatus SampleStitched(
            FlowFieldField field,
            Vector3 worldPosition,
            FlowFieldSafety regions,
            IFlowFieldLatestCells latest,
            IFlowFieldStitchSource stitch,
            out FlowFieldSample sample)
        {
            sample = FlowFieldSample.Stopped;
            if (field == null)
                return FlowFieldSampleStatus.NotReady;
            if (!FlowFieldGridSpace.IsFinite(worldPosition))
                return FlowFieldSampleStatus.NonFinite;
            if (!field.Grid.ContainsWorldPosition(worldPosition))
                return FlowFieldSampleStatus.OutOfGrid;
            FlowFieldStagedCells staged = default;
            bool hasStaged = latest != null && latest.TryCapture(field, out staged);
            int first = field.Grid.CellCount;
            if (field.Grid.SpaceMode == FlowFieldSpaceMode.Volume3D)
            {
                VolumeStitch.Clear();
                for (int i = 0; i < stitch.Count; i++)
                {
                    if (!stitch.TryGet(i, out FlowFieldField other, out FlowFieldSafety otherRegions,
                            out IFlowFieldLatestCells otherLatest, out int ox, out int oy, out int oz))
                        continue;
                    FlowFieldStagedCells otherStaged = default;
                    bool otherHas = otherLatest != null && otherLatest.TryCapture(other, out otherStaged);
                    VolumeStitch.Add(new FlowFieldVolumeCellView(other, in otherStaged, otherHas, otherRegions), ox, oy, oz, first);
                    first += other.Grid.CellCount;
                }
                var volume = new FlowFieldVolumeCellView(field, in staged, hasStaged, regions);
                FlowFieldSampleStatus volumeStatus = Sample(
                    new FlowFieldStitchedCellView<FlowFieldVolumeCellView>(in volume, VolumeStitch), worldPosition, out sample);
                VolumeStitch.Clear();
                return volumeStatus;
            }
            SurfaceStitch.Clear();
            for (int i = 0; i < stitch.Count; i++)
            {
                if (!stitch.TryGet(i, out FlowFieldField other, out FlowFieldSafety otherRegions,
                        out IFlowFieldLatestCells otherLatest, out int ox, out int oy, out int oz))
                    continue;
                FlowFieldStagedCells otherStaged = default;
                bool otherHas = otherLatest != null && otherLatest.TryCapture(other, out otherStaged);
                SurfaceStitch.Add(new FlowFieldSurfaceCellView(other, in otherStaged, otherHas, otherRegions), ox, oy, oz, first);
                first += other.Grid.CellCount;
            }
            var surface = new FlowFieldSurfaceCellView(field, in staged, hasStaged, regions);
            FlowFieldSampleStatus status = Sample(
                new FlowFieldStitchedCellView<FlowFieldSurfaceCellView>(in surface, SurfaceStitch), worldPosition, out sample);
            SurfaceStitch.Clear();
            return status;
        }

        /// <summary>
        /// <see cref="Sample"/> for many positions: the latest cells are
        /// captured and the cell view is made once for all of them, and each
        /// position then reads exactly as <see cref="Sample"/> reads it.
        /// <paramref name="sampled"/> says which positions gave a sample; the
        /// others get <see cref="FlowFieldSample.Stopped"/>. Returns how many
        /// were sampled. The spans hold at least as many entries as positions.
        /// </summary>
        internal static int SampleMany(
            FlowFieldField field,
            ReadOnlySpan<Vector3> positions,
            FlowFieldSafety regions,
            IFlowFieldLatestCells latest,
            Span<FlowFieldSample> samples,
            Span<bool> sampled)
        {
            if (field == null)
                return SampleNone(positions.Length, samples, sampled);
            FlowFieldStagedCells staged = default;
            bool hasStaged = latest != null && latest.TryCapture(field, out staged);
            if (field.Grid.SpaceMode == FlowFieldSpaceMode.Volume3D)
                return SampleMany(new FlowFieldVolumeCellView(field, in staged, hasStaged, regions), field.Grid, positions, samples, sampled);
            return SampleMany(new FlowFieldSurfaceCellView(field, in staged, hasStaged, regions), field.Grid, positions, samples, sampled);
        }

        /// <summary>
        /// <see cref="SampleStitched"/> for many positions: the touching areas'
        /// views are gathered once for all of them.
        /// </summary>
        internal static int SampleManyStitched(
            FlowFieldField field,
            ReadOnlySpan<Vector3> positions,
            FlowFieldSafety regions,
            IFlowFieldLatestCells latest,
            IFlowFieldStitchSource stitch,
            Span<FlowFieldSample> samples,
            Span<bool> sampled)
        {
            if (field == null)
                return SampleNone(positions.Length, samples, sampled);
            FlowFieldStagedCells staged = default;
            bool hasStaged = latest != null && latest.TryCapture(field, out staged);
            int first = field.Grid.CellCount;
            if (field.Grid.SpaceMode == FlowFieldSpaceMode.Volume3D)
            {
                VolumeStitch.Clear();
                for (int i = 0; i < stitch.Count; i++)
                {
                    if (!stitch.TryGet(i, out FlowFieldField other, out FlowFieldSafety otherRegions,
                            out IFlowFieldLatestCells otherLatest, out int ox, out int oy, out int oz))
                        continue;
                    FlowFieldStagedCells otherStaged = default;
                    bool otherHas = otherLatest != null && otherLatest.TryCapture(other, out otherStaged);
                    VolumeStitch.Add(new FlowFieldVolumeCellView(other, in otherStaged, otherHas, otherRegions), ox, oy, oz, first);
                    first += other.Grid.CellCount;
                }
                var volume = new FlowFieldVolumeCellView(field, in staged, hasStaged, regions);
                int volumeCount = SampleMany(
                    new FlowFieldStitchedCellView<FlowFieldVolumeCellView>(in volume, VolumeStitch), field.Grid, positions, samples, sampled);
                VolumeStitch.Clear();
                return volumeCount;
            }
            SurfaceStitch.Clear();
            for (int i = 0; i < stitch.Count; i++)
            {
                if (!stitch.TryGet(i, out FlowFieldField other, out FlowFieldSafety otherRegions,
                        out IFlowFieldLatestCells otherLatest, out int ox, out int oy, out int oz))
                    continue;
                FlowFieldStagedCells otherStaged = default;
                bool otherHas = otherLatest != null && otherLatest.TryCapture(other, out otherStaged);
                SurfaceStitch.Add(new FlowFieldSurfaceCellView(other, in otherStaged, otherHas, otherRegions), ox, oy, oz, first);
                first += other.Grid.CellCount;
            }
            var surface = new FlowFieldSurfaceCellView(field, in staged, hasStaged, regions);
            int count = SampleMany(
                new FlowFieldStitchedCellView<FlowFieldSurfaceCellView>(in surface, SurfaceStitch), field.Grid, positions, samples, sampled);
            SurfaceStitch.Clear();
            return count;
        }

        /// <summary>No position gives a sample: every entry stops.</summary>
        internal static int SampleNone(int count, Span<FlowFieldSample> samples, Span<bool> sampled)
        {
            for (int i = 0; i < count; i++)
            {
                samples[i] = FlowFieldSample.Stopped;
                sampled[i] = false;
            }
            return 0;
        }

        // The checks Sample makes of each position, then the same read.
        private static int SampleMany<TView>(
            in TView cells,
            FlowFieldGridSpace grid,
            ReadOnlySpan<Vector3> positions,
            Span<FlowFieldSample> samples,
            Span<bool> sampled)
            where TView : struct, IFlowFieldCellView
        {
            int count = 0;
            for (int i = 0; i < positions.Length; i++)
            {
                Vector3 position = positions[i];
                bool read = FlowFieldGridSpace.IsFinite(position)
                    && grid.ContainsWorldPosition(position)
                    && Sample(in cells, position, out samples[i]) == FlowFieldSampleStatus.Sampled;
                if (!read)
                    samples[i] = FlowFieldSample.Stopped;
                sampled[i] = read;
                if (read)
                    count++;
            }
            return count;
        }

        /// <summary>The cell of the field a world position falls in; false outside its grid.</summary>
        internal static bool TryLocate(FlowFieldField field, Vector3 worldPosition, out int index)
        {
            index = -1;
            if (field == null
                || !FlowFieldGridSpace.IsFinite(worldPosition)
                || !field.Grid.ContainsWorldPosition(worldPosition))
                return false;
            return field.Grid.SpaceMode == FlowFieldSpaceMode.Volume3D
                ? new FlowFieldVolumeCellView(field, null).TryLocate(worldPosition, out index)
                : new FlowFieldSurfaceCellView(field, default, hasLatest: false, null).TryLocate(worldPosition, out index);
        }

        private static FlowFieldSampleStatus Sample<TView>(in TView cells, Vector3 worldPosition, out FlowFieldSample sample)
            where TView : struct, IFlowFieldCellView
        {
            if (!cells.TryLocate(worldPosition, out int index))
            {
                sample = FlowFieldSample.Stopped;
                return FlowFieldSampleStatus.OutOfGrid;
            }
            FlowFieldSample published = cells.ReadCell(index);
            sample = FlowFieldSampleSafetyRule.Apply(in cells, index, worldPosition, in published, out FlowFieldSample safe)
                ? safe
                : published;
            return FlowFieldSampleStatus.Sampled;
        }
    }
}
