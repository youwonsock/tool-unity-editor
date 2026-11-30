using System;
using System.Collections.Generic;
using UnityEngine;

namespace Common.FlowField
{
    /// <summary>
    /// The regions where the published field may be wrong, the same in both
    /// space modes. An obstacle change marks its region the moment it is
    /// notified; the region stays uncertain until a build that queried it after
    /// the change is published, and movers in it stop until then.
    /// </summary>
    internal sealed class FlowFieldSafety : IFlowFieldUncertainRegions
    {
        private const int MaxUncertainBounds = 64;
        // Surface2D compares regions with cells in XZ only.
        private readonly bool _planar;
        // Changes no running build has observed yet.
        private readonly List<Bounds> _uncertainBounds = new List<Bounds>(8);
        // Changes a build has observed, still unsafe until a build publishes.
        private readonly List<Bounds> _observingBounds = new List<Bounds>(8);
        // A build observed the regions and no build has published since.
        private bool _awaitingPublish;

        // The cells of one grid that the regions reach, so a sample checks one
        // entry instead of every region: a cell is uncertain while its entry
        // equals _stamp. Filled the first time a cell is asked after the
        // regions shrink or the grid changes; a region that only grows the set
        // marks its own cells at once.
        private int[] _cellStamps;
        private int _stamp;
        private FlowFieldGridSpace _stampedGrid;
        private bool _stampsCurrent;

        internal FlowFieldSafety(bool planar) => _planar = planar;

        public int UncertainRegionCount => _uncertainBounds.Count + _observingBounds.Count;

        internal void ClearRegions()
        {
            _uncertainBounds.Clear();
            _observingBounds.Clear();
            _awaitingPublish = false;
            _stampsCurrent = false;
        }

        /// <summary>
        /// The session calls this when a build begins that queries the
        /// obstacles of every region recorded so far. A build that ends
        /// without publishing leaves them observed, because what follows it
        /// publishes those queries too: in Surface2D a rejected build keeps
        /// its query results in staging and its replacement always carries
        /// the Goal flag, and in Volume3D the observed regions keep the next
        /// build from reusing obstacle results, so it queries them again
        /// (the changed regions, or every cell).
        /// </summary>
        internal void BeginBuild()
        {
            // Each region moves into a region that holds it, so the set of
            // uncertain cells can only grow here.
            for (int index = 0; index < _uncertainBounds.Count; index++)
                AddBounds(_observingBounds, _uncertainBounds[index]);
            _uncertainBounds.Clear();
            _awaitingPublish = true;
        }

        /// <summary>
        /// A build was published. The regions observed since the last
        /// publication are resolved; changes notified after the build began
        /// stay uncertain.
        /// </summary>
        internal void BuildPublished()
        {
            if (!_awaitingPublish)
                return;
            _observingBounds.Clear();
            _awaitingPublish = false;
            _stampsCurrent = false;
        }

        /// <summary>
        /// The session dropped its work (Stop, Restart, a fault). The observed
        /// regions stay uncertain until the next complete build publishes.
        /// </summary>
        internal void BuildAbandoned() => _awaitingPublish = false;

        public Bounds[] ObservedRegions() => _observingBounds.ToArray();

        // New obstacle settings make the whole region uncertain as given,
        // without the cell and clearance margin MarkDirty adds.
        internal void InvalidateRegion(Bounds bounds) => AddBounds(_uncertainBounds, bounds);

        /// <summary>A changed obstacle region, grown by the cells and clearance it can reach.</summary>
        internal void MarkDirty(Bounds bounds, float margin)
        {
            if (!FlowFieldGridSpace.IsFinite(bounds.center) || !FlowFieldGridSpace.IsFinite(bounds.size))
                throw FlowFieldFailures.BoundsNotFinite(nameof(bounds));
            AddBounds(_uncertainBounds, FlowFieldObstacleReach.Expand(bounds, margin));
        }

        /// <summary>
        /// Whether a cell of <paramref name="grid"/> lies in an uncertain
        /// region: its cube, centred on the cell, overlaps a region (in XZ only
        /// in Surface2D, borders included).
        /// </summary>
        internal bool IsCellUncertain(in FlowFieldGridSpace grid, int index)
        {
            if (UncertainRegionCount == 0)
                return false;
            if (!_stampsCurrent || !SameGrid(in _stampedGrid, in grid))
                StampAll(in grid);
            return _cellStamps[index] == _stamp;
        }

        private void AddBounds(List<Bounds> list, Bounds bounds)
        {
            for (int index = 0; index < list.Count; index++)
            {
                if (!list[index].Intersects(bounds))
                    continue;
                Bounds previous = list[index];
                Bounds union = UnionBounds(previous, bounds);
                list[index] = union;
                // A union with exactly the same corners reaches the same cells.
                if (!SameCorners(union, previous))
                    StampMerged(union, previous, bounds);
                return;
            }

            if (list.Count < MaxUncertainBounds)
            {
                list.Add(bounds);
                StampGrown(bounds);
                return;
            }

            // Once the bounded dirty-list is full, retaining a conservative
            // union is safer than evicting an area and treating it as clear.
            Bounds first = list[0];
            list[0] = UnionBounds(first, bounds);
            StampMerged(list[0], first, bounds);
        }

        // A region joined or grew: its cells are added to the current answers.
        // Answers that are out of date are filled again when next asked.
        private void StampGrown(Bounds region)
        {
            if (_stampsCurrent)
                StampRegion(in _stampedGrid, region);
        }

        // A union is rebuilt from its center and size, so a corner can move in
        // by an ulp and leave out part of what it merged. Its cells are added
        // only when it holds both; otherwise cells marked for the replaced
        // region may no longer be reached, and the answers are filled again.
        private void StampMerged(Bounds union, Bounds replaced, Bounds added)
        {
            if (Holds(union, replaced) && Holds(union, added))
                StampGrown(union);
            else
                _stampsCurrent = false;
        }

        private void StampAll(in FlowFieldGridSpace grid)
        {
            int count = grid.CellCount;
            if (_cellStamps == null || _cellStamps.Length < count)
                _cellStamps = new int[count];
            if (_stamp == int.MaxValue)
            {
                Array.Clear(_cellStamps, 0, _cellStamps.Length);
                _stamp = 0;
            }
            // A new stamp leaves every older entry, of any grid, unmarked.
            _stamp++;
            _stampedGrid = grid;
            _stampsCurrent = true;
            for (int i = 0; i < _uncertainBounds.Count; i++)
                StampRegion(in grid, _uncertainBounds[i]);
            for (int i = 0; i < _observingBounds.Count; i++)
                StampRegion(in grid, _observingBounds[i]);
        }

        // Marks the cells the region reaches. Candidates come from the region
        // grown by a cell on every side; each is then tested exactly as a
        // sample tests it, so the candidates only need to hold every hit.
        private void StampRegion(in FlowFieldGridSpace grid, Bounds region)
        {
            Bounds candidates = region;
            candidates.Expand(grid.CellSize * 2f);
            if (grid.SpaceMode == FlowFieldSpaceMode.Volume3D)
            {
                if (!grid.TryGetOverlappingCells(candidates, out int minX, out int maxX, out int minY, out int maxY, out int minZ, out int maxZ))
                {
                    StampEveryCellIfReached(in grid, region);
                    return;
                }
                for (int y = minY; y <= maxY; y++)
                    for (int z = minZ; z <= maxZ; z++)
                        for (int x = minX; x <= maxX; x++)
                            StampCell(in grid, grid.ToFlatIndex(x, y, z), region);
                return;
            }
            if (!grid.TryGetOverlappingCells(candidates, out int surfaceMinX, out int surfaceMaxX, out int surfaceMinZ, out int surfaceMaxZ))
            {
                StampEveryCellIfReached(in grid, region);
                return;
            }
            for (int z = surfaceMinZ; z <= surfaceMaxZ; z++)
                for (int x = surfaceMinX; x <= surfaceMaxX; x++)
                    StampCell(in grid, grid.ToFlatIndex(x, z), region);
        }

        // Candidates are found only for a finite region that reaches the grid;
        // one that is not finite is tested against every cell.
        private void StampEveryCellIfReached(in FlowFieldGridSpace grid, Bounds region)
        {
            if (FlowFieldGridSpace.IsFinite(region.center) && FlowFieldGridSpace.IsFinite(region.size))
                return;
            for (int index = 0; index < grid.CellCount; index++)
                StampCell(in grid, index, region);
        }

        private void StampCell(in FlowFieldGridSpace grid, int index, Bounds region)
        {
            if (_cellStamps[index] == _stamp)
                return;
            Bounds cell = new Bounds(grid.CellCenter(index), Vector3.one * grid.CellSize);
            if (Overlaps(cell, region))
                _cellStamps[index] = _stamp;
        }

        private bool Overlaps(Bounds cell, Bounds region)
            => _planar
                ? cell.min.x <= region.max.x && cell.max.x >= region.min.x
                    && cell.min.z <= region.max.z && cell.max.z >= region.min.z
                : region.Intersects(cell);

        // Exact: a grid that differs at all places its cells elsewhere.
        private static bool SameGrid(in FlowFieldGridSpace left, in FlowFieldGridSpace right)
            => left.Width == right.Width
                && left.Height == right.Height
                && left.Depth == right.Depth
                && left.SpaceMode == right.SpaceMode
                && left.CellSize.Equals(right.CellSize)
                && left.Origin.x.Equals(right.Origin.x)
                && left.Origin.y.Equals(right.Origin.y)
                && left.Origin.z.Equals(right.Origin.z);

        private static bool Holds(Bounds outer, Bounds inner)
        {
            Vector3 outerMin = outer.min, outerMax = outer.max, innerMin = inner.min, innerMax = inner.max;
            return outerMin.x <= innerMin.x && outerMin.y <= innerMin.y && outerMin.z <= innerMin.z
                && outerMax.x >= innerMax.x && outerMax.y >= innerMax.y && outerMax.z >= innerMax.z;
        }

        private static bool SameCorners(Bounds left, Bounds right)
        {
            Vector3 leftMin = left.min, leftMax = left.max, rightMin = right.min, rightMax = right.max;
            return leftMin.x.Equals(rightMin.x) && leftMin.y.Equals(rightMin.y) && leftMin.z.Equals(rightMin.z)
                && leftMax.x.Equals(rightMax.x) && leftMax.y.Equals(rightMax.y) && leftMax.z.Equals(rightMax.z);
        }

        private static Bounds UnionBounds(Bounds left, Bounds right)
        {
            left.Encapsulate(right.min);
            left.Encapsulate(right.max);
            return left;
        }
    }
}
