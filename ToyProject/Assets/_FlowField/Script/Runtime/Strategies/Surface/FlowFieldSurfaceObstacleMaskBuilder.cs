using System;
using UnityEngine;

namespace Common.FlowField
{
    /// <summary>The Surface2D obstacle masks: the static and the registered Colliders a cell's check box overlaps.</summary>
    internal static class FlowFieldSurfaceObstacleMaskBuilder
    {
        private const int InitialOverlapCapacity = 32;
        private const int MaxOverlapHits = FlowFieldOverlapUtility.MaxOverlapHits;

        /// <summary>
        /// Writes every obstacle Collider of the layer into the cells of
        /// <paramref name="region"/>; the other cells keep their values.
        /// </summary>
        public static void Build(
            FlowFieldGridSpace grid,
            FlowFieldSurfaceData surface,
            LayerMask obstacleLayer,
            float checkHeight,
            float centerOffset,
            float clearance,
            bool[] destination,
            FlowFieldCellRect region,
            ref Collider[] overlapBuffer)
        {
            bool[] asked = null;
            Build(grid, surface, obstacleLayer, checkHeight, centerOffset, clearance, destination, region,
                ref overlapBuffer, ref asked);
        }

        /// <summary>
        /// <see cref="Build(FlowFieldGridSpace, FlowFieldSurfaceData, LayerMask, float, float, float, bool[], FlowFieldCellRect, ref Collider[])"/>
        /// with the caller's scratch, one entry per cell, so a caller that
        /// scans every build allocates it once. Whether a cell is blocked by
        /// any Collider does not depend on which Collider's footprint led to
        /// it, so each cell is queried once however many footprints hold it.
        /// </summary>
        public static void Build(
            FlowFieldGridSpace grid,
            FlowFieldSurfaceData surface,
            LayerMask obstacleLayer,
            float checkHeight,
            float centerOffset,
            float clearance,
            bool[] destination,
            FlowFieldCellRect region,
            ref Collider[] overlapBuffer,
            ref bool[] askedScratch)
        {
            FlowFieldSurfaceMaskArguments.ValidateTarget(grid, surface, destination);
            if (askedScratch == null || askedScratch.Length != destination.Length)
                askedScratch = new bool[destination.Length];
            // Cleared before the scan, not after it: a scan that throws (one
            // cell over the overlap limit) must not leave marks for the next.
            FlowFieldCellRect rows = FlowFieldCellRect.Intersect(region, FlowFieldCellRect.Full(grid));
            if (rows.IsValid)
            {
                for (int z = rows.MinZ; z <= rows.MaxZ; z++)
                    Array.Clear(askedScratch, grid.ToFlatIndex(rows.MinX, z), rows.MaxX - rows.MinX + 1);
            }
            var policy = new AnyObstaclePolicy { Asked = askedScratch };
            Scan(
                grid,
                surface,
                obstacleLayer,
                checkHeight,
                centerOffset,
                clearance,
                destination,
                region,
                ref overlapBuffer,
                ref policy);
        }

        /// <summary>
        /// Writes the static obstacles, Colliders without a Rigidbody that are
        /// not registered, into the cells of <paramref name="region"/>; the
        /// other cells keep their values.
        /// </summary>
        public static void BuildStatic(
            FlowFieldGridSpace grid,
            FlowFieldSurfaceData surface,
            LayerMask obstacleLayer,
            float checkHeight,
            float centerOffset,
            float clearance,
            bool[] destination,
            FlowFieldCellRect region,
            IFlowFieldObstacleView registeredObstacles,
            ref Collider[] overlapBuffer,
            ref Collider[] targetOverlapBuffer)
        {
            var policy = new StaticObstaclePolicy
            {
                TargetBuffer = targetOverlapBuffer,
                Registered = registeredObstacles,
            };
            Scan(
                grid,
                surface,
                obstacleLayer,
                checkHeight,
                centerOffset,
                clearance,
                destination,
                region,
                ref overlapBuffer,
                ref policy);
            targetOverlapBuffer = policy.TargetBuffer;
        }

        /// <summary>
        /// Writes only the registered obstacles into the cells of
        /// <paramref name="region"/>, each Collider by its own layer whether or
        /// not the obstacle layer holds it; those cells start empty and the
        /// other cells keep their values. A destroyed Collider is skipped.
        /// </summary>
        public static void BuildRegistered(
            FlowFieldGridSpace grid,
            FlowFieldSurfaceData surface,
            float checkHeight,
            float centerOffset,
            float clearance,
            bool[] destination,
            FlowFieldCellRect region,
            IFlowFieldObstacleView registered,
            ref Collider[] overlapBuffer)
        {
            FlowFieldSurfaceMaskArguments.ValidateTarget(grid, surface, destination);
            if (registered == null)
                throw new ArgumentNullException(nameof(registered));
            FlowFieldSurfaceMaskArguments.ValidateObstacleBox(checkHeight, centerOffset, clearance);
            region = FlowFieldCellRect.Intersect(region, FlowFieldCellRect.Full(grid));
            if (!region.IsValid)
                return;
            for (int z = region.MinZ; z <= region.MaxZ; z++)
                Array.Clear(destination, grid.ToFlatIndex(region.MinX, z), region.MaxX - region.MinX + 1);
            Vector3 cellHalfExtents = CellHalfExtents(grid, checkHeight, clearance);
            var policy = new RegisteredObstaclePolicy { TargetBuffer = overlapBuffer };
            for (int i = 0; i < registered.Count; i++)
            {
                Collider obstacle = registered.GetCollider(i);
                if (!policy.Accepts(obstacle))
                    continue;
                Bounds bounds = obstacle.bounds;
                if (!FlowFieldCellRect.Intersect(Footprint(grid, bounds, cellHalfExtents), region).IsValid)
                    continue;
                MarkCells(grid, surface, region, centerOffset, cellHalfExtents,
                    1 << obstacle.gameObject.layer, destination, obstacle, bounds, ref policy);
            }
            overlapBuffer = policy.TargetBuffer;
        }

        /// <summary>
        /// The cells an obstacle with these bounds can block: those whose query
        /// box reaches the bounds. Invalid when none of the grid's cells can.
        /// </summary>
        internal static FlowFieldCellRect Footprint(
            FlowFieldGridSpace grid,
            Bounds obstacleBounds,
            float checkHeight,
            float clearance)
            => Footprint(grid, obstacleBounds, CellHalfExtents(grid, checkHeight, clearance));

        private static FlowFieldCellRect Footprint(FlowFieldGridSpace grid, Bounds obstacleBounds, Vector3 cellHalfExtents)
        {
            obstacleBounds.Expand(new Vector3(cellHalfExtents.x * 2f, 0f, cellHalfExtents.z * 2f));
            if (!grid.TryGetOverlappingCells(
                    obstacleBounds,
                    out int minX,
                    out int maxX,
                    out int minZ,
                    out int maxZ))
                return FlowFieldCellRect.Invalid;
            return new FlowFieldCellRect
            {
                MinX = minX,
                MaxX = maxX,
                MinY = 0,
                MaxY = grid.Height - 1,
                MinZ = minZ,
                MaxZ = maxZ,
            };
        }

        // A struct constraint keeps the per-cell query free of delegate calls.
        private static void Scan<TPolicy>(
            FlowFieldGridSpace grid,
            FlowFieldSurfaceData surface,
            LayerMask obstacleLayer,
            float checkHeight,
            float centerOffset,
            float clearance,
            bool[] destination,
            FlowFieldCellRect region,
            ref Collider[] overlapBuffer,
            ref TPolicy policy)
            where TPolicy : struct, IObstaclePolicy
        {
            FlowFieldSurfaceMaskArguments.ValidateTarget(grid, surface, destination);
            region = FlowFieldCellRect.Intersect(region, FlowFieldCellRect.Full(grid));
            if (!region.IsValid)
                return;

            for (int z = region.MinZ; z <= region.MaxZ; z++)
                Array.Clear(destination, grid.ToFlatIndex(region.MinX, z), region.MaxX - region.MinX + 1);
            if (obstacleLayer.value == 0)
                return;

            FlowFieldSurfaceMaskArguments.ValidateObstacleBox(checkHeight, centerOffset, clearance);
            ScanRect(
                grid,
                surface,
                obstacleLayer,
                checkHeight * 0.5f,
                clearance,
                centerOffset,
                CellHalfExtents(grid, checkHeight, clearance),
                destination,
                region,
                ref overlapBuffer,
                ref policy);
        }

        // Marks the cells of one rect from the Colliders its query lists. The
        // query spans only the ground heights of the rect's own cells, since a
        // cell without ground is never blocked. A rect with too many Colliders
        // to list is split in two along its longer side and each half queried
        // on its own, at its own heights, so the cap bounds one query, not the
        // grid. A cell's mark depends only on the Colliders its own box
        // overlaps, and a half's query reaches every Collider its cells can,
        // so the halves mark what one complete list would. Only a cell whose
        // own query overlaps MaxOverlapHits Colliders still faults.
        private static void ScanRect<TPolicy>(
            FlowFieldGridSpace grid,
            FlowFieldSurfaceData surface,
            LayerMask obstacleLayer,
            float halfHeight,
            float clearance,
            float centerOffset,
            Vector3 cellHalfExtents,
            bool[] destination,
            FlowFieldCellRect rect,
            ref Collider[] overlapBuffer,
            ref TPolicy policy)
            where TPolicy : struct, IObstaclePolicy
        {
            if (!TryGetHeightRange(grid, surface, rect, out float minSurfaceY, out float maxSurfaceY))
                return;

            int hitCount = QueryOverlappingObstacles(
                grid,
                rect,
                obstacleLayer,
                minSurfaceY + centerOffset,
                maxSurfaceY + centerOffset,
                halfHeight,
                clearance,
                ref overlapBuffer);
            if (hitCount < 0)
            {
                if (rect.MinX == rect.MaxX && rect.MinZ == rect.MaxZ)
                    throw new InvalidOperationException(
                        $"Obstacle overlap count reached the limit of {MaxOverlapHits} at cell ({rect.MinX}, {rect.MinZ}).");
                Split(rect, out FlowFieldCellRect first, out FlowFieldCellRect second);
                ScanRect(grid, surface, obstacleLayer, halfHeight, clearance, centerOffset,
                    cellHalfExtents, destination, first, ref overlapBuffer, ref policy);
                ScanRect(grid, surface, obstacleLayer, halfHeight, clearance, centerOffset,
                    cellHalfExtents, destination, second, ref overlapBuffer, ref policy);
                return;
            }

            for (int hitIndex = 0; hitIndex < hitCount; hitIndex++)
            {
                Collider obstacle = overlapBuffer[hitIndex];
                if (policy.Accepts(obstacle))
                    MarkCells(grid, surface, rect, centerOffset, cellHalfExtents,
                        obstacleLayer, destination, obstacle, obstacle.bounds, ref policy);
            }
        }

        // The lowest and highest ground of the rect's cells; false when none has ground.
        private static bool TryGetHeightRange(
            FlowFieldGridSpace grid,
            FlowFieldSurfaceData surface,
            FlowFieldCellRect rect,
            out float minHeight,
            out float maxHeight)
        {
            // The whole grid's range is the Surface's own, found over the same
            // cells when the Surface was checked.
            if (rect.Covers(grid))
                return surface.TryGetHeightRange(out minHeight, out maxHeight);
            minHeight = float.PositiveInfinity;
            maxHeight = float.NegativeInfinity;
            float[] heights = surface.Heights;
            for (int z = rect.MinZ; z <= rect.MaxZ; z++)
            {
                int rowStart = grid.ToFlatIndex(rect.MinX, z);
                int rowEnd = rowStart + (rect.MaxX - rect.MinX);
                for (int index = rowStart; index <= rowEnd; index++)
                {
                    if (!surface.IsSurfaceValid(index))
                        continue;
                    minHeight = Math.Min(minHeight, heights[index]);
                    maxHeight = Math.Max(maxHeight, heights[index]);
                }
            }
            return minHeight <= maxHeight;
        }

        // Two halves of a rect of more than one cell, split across its longer side.
        private static void Split(FlowFieldCellRect rect, out FlowFieldCellRect first, out FlowFieldCellRect second)
        {
            first = rect;
            second = rect;
            if (rect.MaxX - rect.MinX >= rect.MaxZ - rect.MinZ)
            {
                int middle = rect.MinX + (rect.MaxX - rect.MinX) / 2;
                first.MaxX = middle;
                second.MinX = middle + 1;
            }
            else
            {
                int middle = rect.MinZ + (rect.MaxZ - rect.MinZ) / 2;
                first.MaxZ = middle;
                second.MinZ = middle + 1;
            }
        }

        // A cell's query box: its own footprint grown by the clearance, Check Height tall.
        private static Vector3 CellHalfExtents(FlowFieldGridSpace grid, float checkHeight, float clearance)
        {
            float halfXZ = FlowFieldOverlapUtility.CellHalfExtent(grid.CellSize, clearance);
            return new Vector3(halfXZ, checkHeight * 0.5f, halfXZ);
        }

        // Blocks the open cells of the region whose query box overlaps the obstacle.
        private static void MarkCells<TPolicy>(
            FlowFieldGridSpace grid,
            FlowFieldSurfaceData surface,
            FlowFieldCellRect region,
            float centerOffset,
            Vector3 cellHalfExtents,
            LayerMask queryLayer,
            bool[] destination,
            Collider obstacle,
            Bounds obstacleBounds,
            ref TPolicy policy)
            where TPolicy : struct, IObstaclePolicy
        {
            FlowFieldCellRect footprint = Footprint(grid, obstacleBounds, cellHalfExtents);
            if (!footprint.IsValid)
                return;
            int minX = Math.Max(footprint.MinX, region.MinX);
            int maxX = Math.Min(footprint.MaxX, region.MaxX);
            int minZ = Math.Max(footprint.MinZ, region.MinZ);
            int maxZ = Math.Min(footprint.MaxZ, region.MaxZ);

            for (int z = minZ; z <= maxZ; z++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    int index = grid.ToFlatIndex(x, z);
                    if (!surface.IsSurfaceValid(index) || destination[index] || !policy.Asks(index))
                        continue;

                    Vector3 center = surface.GetCellCenter(grid, index);
                    center.y += centerOffset;
                    destination[index] = policy.Overlaps(center, cellHalfExtents, queryLayer, obstacle);
                }
            }
        }

        private interface IObstaclePolicy
        {
            bool Accepts(Collider obstacle);
            // False when the policy has answered for this cell in this scan
            // and its answer is the same for every Collider.
            bool Asks(int index);
            bool Overlaps(Vector3 center, Vector3 halfExtents, LayerMask queryLayer, Collider obstacle);
        }

        private struct AnyObstaclePolicy : IObstaclePolicy
        {
            // The cells already queried in this scan. The query below names
            // no Collider, so a cell inside several footprints would
            // otherwise repeat the same query once for each.
            public bool[] Asked;

            public bool Accepts(Collider obstacle) => obstacle != null;

            public bool Asks(int index)
            {
                if (Asked[index])
                    return false;
                Asked[index] = true;
                return true;
            }

            public bool Overlaps(Vector3 center, Vector3 halfExtents, LayerMask queryLayer, Collider obstacle)
                => Physics.CheckBox(
                    center,
                    halfExtents,
                    Quaternion.identity,
                    queryLayer,
                    QueryTriggerInteraction.Ignore);
        }

        private struct StaticObstaclePolicy : IObstaclePolicy
        {
            public Collider[] TargetBuffer;
            public IFlowFieldObstacleView Registered;

            // GameObject.isStatic is always false in a Player, so it cannot
            // decide this. A Collider without a Rigidbody is what the physics
            // engine itself treats as static.
            public bool Accepts(Collider obstacle)
                => obstacle != null
                    && obstacle.attachedRigidbody == null
                    && !Registered.Contains(obstacle);

            public bool Asks(int index) => true;

            public bool Overlaps(Vector3 center, Vector3 halfExtents, LayerMask queryLayer, Collider obstacle)
                => FlowFieldOverlapUtility.OverlapsTarget(
                    center,
                    halfExtents,
                    queryLayer,
                    obstacle,
                    QueryTriggerInteraction.Ignore,
                    ref TargetBuffer);
        }

        // A registered obstacle. The cheap CheckBox skips the cells nothing
        // overlaps before the query that looks for this Collider.
        private struct RegisteredObstaclePolicy : IObstaclePolicy
        {
            public Collider[] TargetBuffer;

            public bool Accepts(Collider obstacle) => obstacle != null;

            public bool Asks(int index) => true;

            public bool Overlaps(Vector3 center, Vector3 halfExtents, LayerMask queryLayer, Collider obstacle)
                => FlowFieldOverlapUtility.OverlapsSolidTarget(center, halfExtents, queryLayer, obstacle, ref TargetBuffer);
        }

        public static bool AreEqual(bool[] left, bool[] right)
        {
            if (left == null)
                throw new ArgumentNullException(nameof(left));
            if (right == null)
                throw new ArgumentNullException(nameof(right));
            if (left.Length != right.Length)
                throw new ArgumentException("Compared obstacle masks must have equal lengths.", nameof(right));

            for (int i = 0; i < left.Length; i++)
            {
                if (left[i] != right[i])
                    return false;
            }

            return true;
        }

        // Every Collider whose query box can reach a cell of the region, or -1
        // when they are too many to list.
        private static int QueryOverlappingObstacles(
            FlowFieldGridSpace grid,
            FlowFieldCellRect region,
            LayerMask obstacleLayer,
            float minCenterY,
            float maxCenterY,
            float halfHeight,
            float clearance,
            ref Collider[] overlapBuffer)
        {
            // The same arithmetic as the grid's world size, so the whole grid
            // queries exactly its own box.
            float sizeX = (float)((double)(region.MaxX - region.MinX + 1) * grid.CellSize);
            float sizeZ = (float)((double)(region.MaxZ - region.MinZ + 1) * grid.CellSize);
            Vector3 center = grid.Origin + new Vector3(
                (float)((double)region.MinX * grid.CellSize) + sizeX * 0.5f,
                0f,
                (float)((double)region.MinZ * grid.CellSize) + sizeZ * 0.5f);
            center.y = (minCenterY + maxCenterY) * 0.5f;
            Vector3 halfExtents = new Vector3(
                sizeX * 0.5f + clearance,
                (maxCenterY - minCenterY) * 0.5f + halfHeight,
                sizeZ * 0.5f + clearance);

            return FlowFieldOverlapUtility.OverlapBox(
                center,
                halfExtents,
                obstacleLayer,
                ref overlapBuffer,
                InitialOverlapCapacity,
                MaxOverlapHits);
        }

    }
}
