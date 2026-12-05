using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using static Common.FlowField.Tests.FlowFieldWorldTestScene;

namespace Common.FlowField.Tests
{
    /// <summary>
    /// The solve on grids small enough to check by hand, in a scene the test
    /// builds itself: no sample scene and no recorded hash. Each field is
    /// compared with what the test states outright (which cells are blocked,
    /// how many steps one named cell needs) and, for every cell, with a search
    /// written here from the rules the documentation gives: a step needs both
    /// cells open, a diagonal also the cells it passes beside, and in Surface2D
    /// no more than Max Step Height between any two of them.
    /// </summary>
    [TestFixture, Category("Gate"), Category(FlowFieldTestCategories.Fast)]
    internal sealed class HandBuiltGridTests
    {
        private const int VolumeSize = 5;
        private const int SurfaceSize = 6;
        private const float RaisedHeight = 1f;

        private readonly List<FlowFieldSession> _sessions = new List<FlowFieldSession>();

        [SetUp]
        public void EmptyScene() => EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        [TearDown]
        public void DisposeSessions()
        {
            foreach (FlowFieldSession session in _sessions)
                session.Dispose();
            _sessions.Clear();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }

        // ----- Volume3D -------------------------------------------------------
        // A 5×5×5 grid with a wall at x = 2 that leaves the column z = 4 open.

        [Test]
        public void VolumePathsGoAroundTheWall()
        {
            CreateBox("Wall", new Vector3(2.5f, 2.5f, 2f), new Vector3(0.8f, 4.8f, 3.8f));
            FlowFieldField field = Solve(FlowFieldSpaceMode.Volume3D, VolumeSize, new Vector3(4.5f, 2.5f, 2.5f));
            FlowFieldGridSpace grid = field.Grid;

            for (int index = 0; index < grid.CellCount; index++)
            {
                grid.Locate(index, out int x, out _, out int z);
                Assert.That(field.Agent.Blocked[index], Is.EqualTo(x == 2 && z <= 3), "blocked at " + Describe(grid, index));
            }
            int goal = Cell(grid, 4, 2, 2);
            Assert.That(field.Goal.NextCells[goal], Is.EqualTo(goal), "The Goal cell is the anchor.");
            // (0,2,2) → (1,2,3) → (1,2,4) → (2,2,4) → (3,2,4) → (4,2,3) → (4,2,2): the
            // diagonals past the wall's end are closed, as they pass beside a blocked cell.
            Assert.That(Steps(field, Cell(grid, 0, 2, 2)), Is.EqualTo(6));
            AssertStepsMatchReference(field, goal, 0f);
        }

        [Test]
        public void VolumeCellsBehindASealedWallAreUnreachable()
        {
            CreateBox("Wall", new Vector3(2.5f, 2.5f, 2f), new Vector3(0.8f, 4.8f, 3.8f));
            CreateBox("Plug", new Vector3(2.5f, 2.5f, 4.5f), new Vector3(0.8f, 4.8f, 0.8f));
            FlowFieldField field = Solve(FlowFieldSpaceMode.Volume3D, VolumeSize, new Vector3(4.5f, 2.5f, 2.5f));
            FlowFieldGridSpace grid = field.Grid;

            for (int index = 0; index < grid.CellCount; index++)
            {
                grid.Locate(index, out int x, out _, out _);
                string where = Describe(grid, index);
                if (x == 2)
                {
                    Assert.That(field.Goal.NextCells[index], Is.EqualTo(FlowFieldNextCell.Blocked), where);
                }
                else if (x < 2)
                {
                    Assert.That(field.Goal.NextCells[index], Is.EqualTo(FlowFieldNextCell.Unreachable), where);
                    Assert.That(field.Goal.FinalSpeeds[index], Is.Zero, where);
                    Assert.That(field.Goal.FinalDirections[index], Is.EqualTo(Vector3.zero), where);
                }
            }
            AssertStepsMatchReference(field, Cell(grid, 4, 2, 2), 0f);
        }

        // ----- Surface2D ------------------------------------------------------
        // A 6×6 grid: a wall at x = 3 that leaves z = 5 open, and four cells in
        // the corner raised by more than Max Step Height.

        [Test]
        public void SurfacePathsGoAroundTheWallAndLeaveTheRaisedCellsOut()
        {
            CreateGround();
            GameObject raised = GameObject.CreatePrimitive(PrimitiveType.Cube);
            raised.name = "Raised";
            raised.layer = GroundLayer;
            raised.transform.position = new Vector3(1f, RaisedHeight * 0.5f, 1f);
            raised.transform.localScale = new Vector3(2f, RaisedHeight, 2f);
            CreateBox("Wall", new Vector3(3.5f, 1f, 2.5f), new Vector3(0.8f, 2f, 4.8f));
            FlowFieldField field = Solve(FlowFieldSpaceMode.Surface2D, SurfaceSize, new Vector3(5.5f, 0f, 0.5f));
            FlowFieldGridSpace grid = field.Grid;
            FlowFieldSurfaceData surface = field.Scene.Surface;

            for (int index = 0; index < grid.CellCount; index++)
            {
                grid.Locate(index, out int x, out _, out int z);
                string where = Describe(grid, index);
                Assert.That(surface.IsSurfaceValid(index), Is.True, "ground at " + where);
                Assert.That(field.Agent.Blocked[index], Is.EqualTo(x == 3 && z <= 4), "blocked at " + where);
                bool onBlock = x <= 1 && z <= 1;
                Assert.That(surface.Heights[index], Is.EqualTo(onBlock ? RaisedHeight : 0f).Within(0.001f), "height at " + where);
                // The step down from the block is deeper than Max Step Height.
                if (onBlock)
                    Assert.That(field.Goal.NextCells[index], Is.EqualTo(FlowFieldNextCell.Unreachable), where);
            }
            int goal = Cell(grid, 5, 0, 0);
            Assert.That(field.Goal.NextCells[goal], Is.EqualTo(goal), "The Goal cell is the anchor.");
            // (2,0) up to (2,5), across the gap to (4,5), then down to (5,0): the
            // diagonals at the wall's end are closed by the blocked cell beside them.
            Assert.That(Steps(field, Cell(grid, 2, 0, 0)), Is.EqualTo(12));
            AssertStepsMatchReference(field, goal, surface.MaxStepHeight);
        }

        // ----- Shared ---------------------------------------------------------

        private FlowFieldField Solve(FlowFieldSpaceMode mode, int size, Vector3 goal)
        {
            Physics.SyncTransforms();
            FlowFieldManager manager = CreateManager("Manager", mode, Vector3.zero,
                mode == FlowFieldSpaceMode.Volume3D ? new Vector3(size, size, size) : new Vector3(size, 4f, size), null);
            FlowFieldSession session = FlowFieldEditSessions.CreateSettled(
                manager, manager.CaptureConfig(FlowFieldBakeMode.RuntimeDynamic), goal);
            _sessions.Add(session);
            FlowFieldField field = FlowFieldEditSessions.Published(session);
            Assert.That(field.Grid.Width, Is.EqualTo(size));
            Assert.That(field.Grid.Depth, Is.EqualTo(size));
            FlowFieldFieldChecks.AssertInvariants(field);
            return field;
        }

        private static void CreateBox(string name, Vector3 position, Vector3 scale)
        {
            GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = name;
            box.layer = ObstacleLayer;
            box.transform.position = position;
            box.transform.localScale = scale;
        }

        private static int Cell(FlowFieldGridSpace grid, int x, int y, int z)
        {
            Assert.That(grid.TryLocal(x, y, z, out int index), Is.True);
            return index;
        }

        private static string Describe(FlowFieldGridSpace grid, int index)
        {
            grid.Locate(index, out int x, out int y, out int z);
            return $"cell ({x}, {y}, {z})";
        }

        // The steps along the published next cells to the anchor.
        private static int Steps(FlowFieldField field, int cell)
        {
            int[] next = field.Goal.NextCells;
            int steps = 0;
            while (next[cell] != cell)
            {
                Assert.That(next[cell], Is.GreaterThanOrEqualTo(0), "The path ends before the Goal at " + Describe(field.Grid, cell));
                cell = next[cell];
                Assert.That(++steps, Is.LessThanOrEqualTo(field.Grid.CellCount), "The next cells form a cycle.");
            }
            return steps;
        }

        // Every open cell needs as many steps as the reference search, each of
        // its steps is one the reference allows, and a cell the reference does
        // not reach is unreachable.
        private static void AssertStepsMatchReference(FlowFieldField field, int goal, float maxStepHeight)
        {
            FlowFieldGridSpace grid = field.Grid;
            int[] reference = ReferenceSteps(field, goal, maxStepHeight);
            for (int index = 0; index < grid.CellCount; index++)
            {
                string where = Describe(grid, index);
                if (!IsOpen(field, index))
                {
                    Assert.That(field.Goal.NextCells[index], Is.EqualTo(FlowFieldNextCell.Blocked), where);
                    continue;
                }
                if (reference[index] == int.MaxValue)
                {
                    Assert.That(field.Goal.NextCells[index], Is.EqualTo(FlowFieldNextCell.Unreachable), where);
                    continue;
                }
                Assert.That(Steps(field, index), Is.EqualTo(reference[index]), "steps from " + where);
                int next = field.Goal.NextCells[index];
                if (next != index)
                    Assert.That(CanStep(field, index, next, maxStepHeight), Is.True, where + " steps to " + Describe(grid, next));
            }
        }

        private static int[] ReferenceSteps(FlowFieldField field, int goal, float maxStepHeight)
        {
            FlowFieldGridSpace grid = field.Grid;
            var steps = new int[grid.CellCount];
            for (int i = 0; i < steps.Length; i++)
                steps[i] = int.MaxValue;
            var queue = new Queue<int>();
            steps[goal] = 0;
            queue.Enqueue(goal);
            bool volume = grid.SpaceMode == FlowFieldSpaceMode.Volume3D;
            while (queue.Count > 0)
            {
                int cell = queue.Dequeue();
                grid.Locate(cell, out int x, out int y, out int z);
                for (int dx = -1; dx <= 1; dx++)
                for (int dy = volume ? -1 : 0; dy <= (volume ? 1 : 0); dy++)
                for (int dz = -1; dz <= 1; dz++)
                {
                    if (dx == 0 && dy == 0 && dz == 0
                        || !grid.TryLocal(x + dx, y + dy, z + dz, out int neighbor)
                        || steps[neighbor] != int.MaxValue
                        || !CanStep(field, cell, neighbor, maxStepHeight))
                        continue;
                    steps[neighbor] = steps[cell] + 1;
                    queue.Enqueue(neighbor);
                }
            }
            return steps;
        }

        // A step between neighbors: both open, and so is every other cell of
        // the box the two span (the cells a diagonal passes beside). In
        // Surface2D every pair of them that a mover could cross between also
        // lies within Max Step Height.
        private static bool CanStep(FlowFieldField field, int from, int to, float maxStepHeight)
        {
            FlowFieldGridSpace grid = field.Grid;
            grid.Locate(from, out int x0, out int y0, out int z0);
            grid.Locate(to, out int x1, out int y1, out int z1);
            if (Mathf.Abs(x1 - x0) > 1 || Mathf.Abs(y1 - y0) > 1 || Mathf.Abs(z1 - z0) > 1)
                return false;
            bool surface = grid.SpaceMode == FlowFieldSpaceMode.Surface2D;
            for (int x = Mathf.Min(x0, x1); x <= Mathf.Max(x0, x1); x++)
            for (int y = Mathf.Min(y0, y1); y <= Mathf.Max(y0, y1); y++)
            for (int z = Mathf.Min(z0, z1); z <= Mathf.Max(z0, z1); z++)
            {
                if (!grid.TryLocal(x, y, z, out int cell) || !IsOpen(field, cell))
                    return false;
                if (surface && (!Connects(field, from, cell, maxStepHeight) || !Connects(field, cell, to, maxStepHeight)))
                    return false;
            }
            return true;
        }

        private static bool Connects(FlowFieldField field, int a, int b, float maxStepHeight)
        {
            float[] heights = field.Scene.Surface.Heights;
            return Mathf.Abs(heights[a] - heights[b]) <= maxStepHeight;
        }

        private static bool IsOpen(FlowFieldField field, int index)
            => !field.Agent.Blocked[index] && (field.Scene == null || field.Scene.Surface.IsSurfaceValid(index));
    }
}
