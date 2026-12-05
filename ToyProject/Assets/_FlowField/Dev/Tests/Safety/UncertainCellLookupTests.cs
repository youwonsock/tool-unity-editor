using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace Common.FlowField.Tests
{
    /// <summary>
    /// FlowFieldSafety answers "is this cell uncertain" from per-cell marks
    /// instead of testing every region. A seeded run of region changes (notices,
    /// whole-region invalidations, builds that begin and publish, more regions
    /// than the list holds, edges on cell borders) compares every cell's answer,
    /// on two grids in turn, with the rule the marks replace: the cell's cube
    /// overlaps a region of either list, borders included, in XZ only for
    /// Surface2D. The test keeps its own copy of the region lists with the same
    /// merge rule.
    /// </summary>
    [TestFixture, Category("Safety"), Category(FlowFieldTestCategories.Fast)]
    internal sealed class UncertainCellLookupTests
    {
        private const int Steps = 400;
        private const int MaxRegions = 64;

        [Test]
        public void SurfaceCellsMatchTheRegionRule([Values(1, 2, 3)] int seed)
        {
            FlowFieldGridSpace first = FlowFieldGridSpace.FromCellGrid(new Vector3(-3.7f, 1.2f, 5.3f), 40, 30, 0.7f);
            FlowFieldGridSpace second = FlowFieldGridSpace.FromCellGrid(new Vector3(-2.1f, 0f, 4.9f), 33, 37, 0.65f);
            Run(planar: true, first, second, seed);
        }

        [Test]
        public void VolumeCellsMatchTheRegionRule([Values(1, 2, 3)] int seed)
        {
            FlowFieldGridSpace first = FlowFieldGridSpace.FromVolumeCellGrid(new Vector3(-4.3f, -1.1f, 2.2f), 12, 9, 10, 0.9f);
            FlowFieldGridSpace second = FlowFieldGridSpace.FromVolumeCellGrid(new Vector3(-3.9f, -0.6f, 2.5f), 11, 10, 9, 0.85f);
            Run(planar: false, first, second, seed);
        }

        // Past 64 separate regions every new one widens the first; the marks
        // follow it as it grows, also once the regions move to the observed list.
        [Test]
        public void MoreRegionsThanTheListHolds([Values(true, false)] bool planar)
        {
            FlowFieldGridSpace grid = planar
                ? FlowFieldGridSpace.FromCellGrid(new Vector3(-3.7f, 1.2f, 5.3f), 40, 30, 0.7f)
                : FlowFieldGridSpace.FromVolumeCellGrid(new Vector3(-4.3f, -1.1f, 2.2f), 12, 9, 10, 0.9f);
            var safety = new FlowFieldSafety(planar);
            var model = new Model();
            float cell = grid.CellSize;
            for (int i = 0; i < 90; i++)
            {
                // Tiny regions at cell centers on a lattice inside the grid never overlap.
                int x = planar ? i % 10 * 3 : i % 6 * 2;
                int z = planar ? i / 10 * 3 : i / 6 % 5 * 2;
                float y = planar ? 0f : i / 30 * 2 * cell;
                var bounds = new Bounds(grid.Origin + new Vector3((x + 0.5f) * cell, y + 0.5f * cell, (z + 0.5f) * cell), Vector3.one * 0.1f * cell);
                safety.MarkDirty(bounds, 0f);
                model.Add(model.Uncertain, bounds);
                if (i == 70)
                {
                    safety.BeginBuild();
                    model.BeginBuild();
                }
                AssertCells(safety, model, grid, planar, $"region {i}");
            }
            safety.BuildPublished();
            model.BuildPublished();
            AssertCells(safety, model, grid, planar, "after publishing");
        }

        // A union is rebuilt from its center and size, so its corner can move in
        // by an ulp: here the merged region's min.x becomes 10.000001 while the
        // first region began at 10, the border of cell 19. The cell was marked
        // for the first region and the union no longer reaches it.
        [Test]
        public void UnionThatMovesInACornerByAnUlp()
        {
            FlowFieldGridSpace grid = FlowFieldGridSpace.FromCellGrid(Vector3.zero, 60, 20, 0.5f);
            var first = new Bounds();
            first.SetMinMax(new Vector3(10f, 0f, 2f), new Vector3(17.62192f, 1f, 4f));
            var second = new Bounds();
            second.SetMinMax(new Vector3(14.5798292f, 0.2f, 2.5f), new Vector3(22.0712566f, 0.8f, 3.5f));
            var safety = new FlowFieldSafety(planar: true);
            var model = new Model();

            safety.InvalidateRegion(first);
            model.Add(model.Uncertain, first);
            AssertCells(safety, model, grid, planar: true, "first region");
            safety.InvalidateRegion(second);
            model.Add(model.Uncertain, second);
            Assert.That(model.Uncertain[0].min.x, Is.GreaterThan(10f), "The union no longer moves its corner; pick other bounds.");
            AssertCells(safety, model, grid, planar: true, "merged region");
        }

        private static void AssertCells(FlowFieldSafety safety, Model model, FlowFieldGridSpace grid, bool planar, string what)
        {
            Assert.That(safety.UncertainRegionCount, Is.EqualTo(model.Count), what + ": region count");
            for (int cell = 0; cell < grid.CellCount; cell++)
            {
                bool expected = model.Reaches(grid, cell, planar);
                if (safety.IsCellUncertain(in grid, cell) != expected)
                    Assert.Fail($"{what}: cell {cell} should be {(expected ? "uncertain" : "clear")} with {model.Count} regions.");
            }
        }

        private static void Run(bool planar, FlowFieldGridSpace first, FlowFieldGridSpace second, int seed)
        {
            var random = new System.Random(seed);
            var safety = new FlowFieldSafety(planar);
            var model = new Model();
            for (int step = 0; step < Steps; step++)
            {
                int roll = random.Next(100);
                string action;
                if (roll < 55)
                {
                    Bounds bounds = RandomBounds(random, first, small: step % 3 != 0);
                    float margin = random.Next(4) == 0 ? 0f : (float)random.NextDouble() * first.CellSize;
                    safety.MarkDirty(bounds, margin);
                    model.Add(model.Uncertain, FlowFieldObstacleReach.Expand(bounds, margin));
                    action = "MarkDirty";
                }
                else if (roll < 62)
                {
                    Bounds bounds = RandomBounds(random, first, small: false);
                    safety.InvalidateRegion(bounds);
                    model.Add(model.Uncertain, bounds);
                    action = "InvalidateRegion";
                }
                else if (roll < 77)
                {
                    safety.BeginBuild();
                    model.BeginBuild();
                    action = "BeginBuild";
                }
                else if (roll < 92)
                {
                    safety.BuildPublished();
                    model.BuildPublished();
                    action = "BuildPublished";
                }
                else if (roll < 97)
                {
                    safety.BuildAbandoned();
                    model.AwaitingPublish = false;
                    action = "BuildAbandoned";
                }
                else
                {
                    safety.ClearRegions();
                    model.Clear();
                    action = "ClearRegions";
                }

                FlowFieldGridSpace grid = random.Next(5) == 0 ? second : first;
                Assert.That(safety.UncertainRegionCount, Is.EqualTo(model.Count), $"seed {seed} step {step} ({action}): region count");
                for (int cell = 0; cell < grid.CellCount; cell++)
                {
                    bool expected = model.Reaches(grid, cell, planar);
                    if (safety.IsCellUncertain(in grid, cell) != expected)
                        Assert.Fail($"seed {seed} step {step} ({action}): cell {cell} should be {(expected ? "uncertain" : "clear")} "
                            + $"with {model.Count} regions on the {(grid.Width == first.Width ? "first" : "second")} grid.");
                }
            }
        }

        // Region corners on cell borders or half cells now and then, so the
        // inclusive edges are exercised; otherwise anywhere around the grid.
        private static Bounds RandomBounds(System.Random random, FlowFieldGridSpace grid, bool small)
        {
            float cell = grid.CellSize;
            Vector3 extent = new Vector3(grid.Width, Mathf.Max(grid.Height, 1), grid.Depth) * cell;
            Vector3 min = grid.Origin + Vector3.Scale(extent, new Vector3(Range(random, -0.2f, 1.1f), Range(random, -0.2f, 1.1f), Range(random, -0.2f, 1.1f)));
            Vector3 size = small
                ? new Vector3(Range(random, 0f, 3f), Range(random, 0f, 3f), Range(random, 0f, 3f)) * cell
                : Vector3.Scale(extent, new Vector3(Range(random, 0f, 0.6f), Range(random, 0f, 0.6f), Range(random, 0f, 0.6f)));
            if (random.Next(3) == 0)
            {
                min = grid.Origin + Snap(min - grid.Origin, cell * 0.5f);
                size = Snap(size, cell * 0.5f);
            }
            var bounds = new Bounds();
            bounds.SetMinMax(min, min + size);
            return bounds;
        }

        private static Vector3 Snap(Vector3 value, float step)
            => new Vector3(Mathf.Round(value.x / step) * step, Mathf.Round(value.y / step) * step, Mathf.Round(value.z / step) * step);

        private static float Range(System.Random random, float min, float max) => (float)(min + random.NextDouble() * (max - min));

        /// <summary>The region lists, kept with FlowFieldSafety's merge rule.</summary>
        private sealed class Model
        {
            internal readonly List<Bounds> Uncertain = new List<Bounds>();
            internal readonly List<Bounds> Observing = new List<Bounds>();
            internal bool AwaitingPublish;

            internal int Count => Uncertain.Count + Observing.Count;

            internal void Add(List<Bounds> list, Bounds bounds)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    if (!list[i].Intersects(bounds))
                        continue;
                    list[i] = Union(list[i], bounds);
                    return;
                }
                if (list.Count < MaxRegions)
                    list.Add(bounds);
                else
                    list[0] = Union(list[0], bounds);
            }

            internal void BeginBuild()
            {
                foreach (Bounds bounds in Uncertain)
                    Add(Observing, bounds);
                Uncertain.Clear();
                AwaitingPublish = true;
            }

            internal void BuildPublished()
            {
                if (!AwaitingPublish)
                    return;
                Observing.Clear();
                AwaitingPublish = false;
            }

            internal void Clear()
            {
                Uncertain.Clear();
                Observing.Clear();
                AwaitingPublish = false;
            }

            internal bool Reaches(FlowFieldGridSpace grid, int index, bool planar)
            {
                var cell = new Bounds(grid.CellCenter(index), Vector3.one * grid.CellSize);
                return Overlaps(cell, Uncertain, planar) || Overlaps(cell, Observing, planar);
            }

            private static bool Overlaps(Bounds cell, List<Bounds> regions, bool planar)
            {
                foreach (Bounds region in regions)
                {
                    bool overlaps = planar
                        ? cell.min.x <= region.max.x && cell.max.x >= region.min.x
                            && cell.min.z <= region.max.z && cell.max.z >= region.min.z
                        : region.Intersects(cell);
                    if (overlaps)
                        return true;
                }
                return false;
            }

            private static Bounds Union(Bounds left, Bounds right)
            {
                left.Encapsulate(right.min);
                left.Encapsulate(right.max);
                return left;
            }
        }
    }
}
