using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using static Common.FlowField.Tests.FlowFieldEditSessions;

namespace Common.FlowField.Tests
{
    /// <summary>
    /// More obstacle Colliders in a Surface2D grid than one overlap query can
    /// list (FlowFieldOverlapUtility.MaxOverlapHits). The grid's query splits
    /// its rect until each part lists them all, each part at its own ground
    /// heights, so the build does not fault and blocks exactly the cells that
    /// hold a cube, in the static mask a session builds and in the swept mask
    /// (every Collider) alike. Only a cell whose own query reaches the cap
    /// faults the session, and the fault names that cell.
    /// </summary>
    [TestFixture, Category("Obstacles"), Category(FlowFieldTestCategories.Fast)]
    internal sealed class ObstacleOverlapCapTests
    {
        private const int GroundLayer = 8;
        private const int ObstacleLayer = 9;
        private const int Size = 80;
        private const int Margin = 2;
        // The raised half's ground: its check box starts above the low half's.
        private const float RaisedHeight = 3f;
        // A cube over the low half, above its check box (0 to 2) and below
        // the raised half's (3 to 5).
        private const float FloatingHeight = 2.6f;
        private const int FaultSize = 8;
        private const int FaultX = 3;
        private const int FaultZ = 4;
        private const int MaxFaultPumps = 64;

        private readonly FlowFieldTestLog _log = new FlowFieldTestLog();

        [SetUp]
        public void StartLog() => _log.Start();

        [TearDown]
        public void CloseScene()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            _log.StopAndAssertClean();
        }

        [Test]
        public void SurfaceBuildsPastTheOverlapCap()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            FlowFieldManager manager = CreateScene(raised: false, out int cubes);
            Assert.That(cubes, Is.GreaterThan(FlowFieldOverlapUtility.MaxOverlapHits),
                "The scene must hold more obstacles than one query lists.");
            AssertBlocksTheCubeCells(manager, raised: false);
        }

        // Each half of the grid holds more cubes than the cap, so the split
        // goes two levels deep. The cubes floating over the low half are in
        // the whole grid's height range but in no cell's check box.
        [Test]
        public void SurfaceSplitsSeveralTimesOverUnevenGround()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            FlowFieldManager manager = CreateScene(raised: true, out int cubes);
            Assert.That(cubes, Is.GreaterThan(2 * FlowFieldOverlapUtility.MaxOverlapHits),
                "Each half of the scene must hold more obstacles than one query lists.");
            AssertBlocksTheCubeCells(manager, raised: true);
        }

        [Test]
        public void OneCellAtTheCapFaults()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            CreateGroundBox(new Vector3(FaultSize * 0.5f, -0.5f, FaultSize * 0.5f), new Vector3(FaultSize + 4f, 1f, FaultSize + 4f));
            // 16^3 tiny cubes inside the check box of one cell.
            const int side = 16;
            Assert.That(side * side * side, Is.EqualTo(FlowFieldOverlapUtility.MaxOverlapHits));
            for (int y = 0; y < side; y++)
            for (int z = 0; z < side; z++)
            for (int x = 0; x < side; x++)
                CreateObstacle(
                    new Vector3(FaultX + (x + 0.5f) / side, (y + 0.5f) * 2f / side, FaultZ + (z + 0.5f) / side),
                    0.02f);
            Physics.SyncTransforms();
            FlowFieldManager manager = CreateManager(FaultSize, boundsCenterY: 1f, boundsHeight: 6f);

            FlowFieldManagerConfig settings = manager.CaptureConfig(FlowFieldBakeMode.RuntimeDynamic);
            FlowFieldSession session = Create(settings.SpaceMode);
            try
            {
                Start(session, settings.BakeMode, WithGoal(manager, settings, goal: null));
                for (int pump = 0; pump < MaxFaultPumps && !session.IsFaulted; pump++)
                    session.Pump();
                Assert.That(session.IsFaulted, Is.True, "A cell whose own query reaches the cap must fault the session.");
                Assert.That(session.LastError, Does.Contain(
                    $"reached the limit of {FlowFieldOverlapUtility.MaxOverlapHits} at cell ({FaultX}, {FaultZ})."));
            }
            finally
            {
                session.Dispose();
            }
        }

        private static void AssertBlocksTheCubeCells(FlowFieldManager manager, bool raised)
        {
            FlowFieldManagerConfig settings = manager.CaptureConfig(FlowFieldBakeMode.RuntimeDynamic);
            FlowFieldSession session = CreateSettled(manager, in settings, goal: null);
            try
            {
                FlowFieldField field = Published(session);
                AssertGround(field, raised);
                AssertCubeCells(field, field.Agent.Blocked, "the published field");

                var swept = new bool[field.Grid.CellCount];
                Collider[] buffer = null;
                FlowFieldSurfaceObstacleMaskBuilder.Build(
                    field.Grid,
                    field.Scene.Surface,
                    1 << ObstacleLayer,
                    settings.Surface.ObstacleCheckHeight,
                    settings.Surface.ObstacleCheckCenterOffset,
                    settings.Obstacles.Clearance,
                    swept,
                    FlowFieldCellRect.Full(field.Grid),
                    ref buffer);
                AssertCubeCells(field, swept, "the swept mask");
            }
            finally
            {
                session.Dispose();
            }
        }

        // Ground under an 80 x 80 cell grid, flat or raised on the half x >= 40,
        // and a small cube in three of every four cells away from the edge; on
        // raised ground two cubes stacked in each such cell, and one floating
        // over each low cell away from the edge.
        private static FlowFieldManager CreateScene(bool raised, out int cubes)
        {
            cubes = 0;
            if (raised)
            {
                CreateGroundBox(new Vector3(Size * 0.25f - 1f, -0.5f, Size * 0.5f), new Vector3(Size * 0.5f + 2f, 1f, Size + 4f));
                CreateGroundBox(
                    new Vector3(Size * 0.75f + 1f, (RaisedHeight - 1f) * 0.5f, Size * 0.5f),
                    new Vector3(Size * 0.5f + 2f, RaisedHeight + 1f, Size + 4f));
            }
            else
            {
                CreateGroundBox(new Vector3(Size * 0.5f, -0.5f, Size * 0.5f), new Vector3(Size + 4f, 1f, Size + 4f));
            }

            for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
            {
                float ground = GroundHeight(raised, x);
                if (HoldsCube(x, z))
                {
                    CreateObstacle(new Vector3(x + 0.5f, ground + 0.5f, z + 0.5f), 0.4f);
                    cubes++;
                    if (raised)
                    {
                        CreateObstacle(new Vector3(x + 0.5f, ground + 1.5f, z + 0.5f), 0.4f);
                        cubes++;
                    }
                }
                if (raised && IsInside(x, z) && ground == 0f)
                {
                    CreateObstacle(new Vector3(x + 0.5f, FloatingHeight, z + 0.5f), 0.4f);
                    cubes++;
                }
            }
            Physics.SyncTransforms();
            return raised
                ? CreateManager(Size, boundsCenterY: 2.5f, boundsHeight: 9f)
                : CreateManager(Size, boundsCenterY: 1f, boundsHeight: 6f);
        }

        private static void CreateGroundBox(Vector3 center, Vector3 size)
        {
            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
            ground.name = "Ground";
            ground.layer = GroundLayer;
            ground.transform.position = center;
            ground.transform.localScale = size;
        }

        private static void CreateObstacle(Vector3 center, float size)
        {
            GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = "Obstacle";
            cube.layer = ObstacleLayer;
            cube.transform.position = center;
            cube.transform.localScale = new Vector3(size, size, size);
        }

        // A Surface2D RuntimeDynamic Manager over size x size cells of 1 at the origin.
        private static FlowFieldManager CreateManager(int size, float boundsCenterY, float boundsHeight)
        {
            var gameObject = new GameObject("FlowFieldManager");
            gameObject.SetActive(false);
            FlowFieldManager manager = gameObject.AddComponent<FlowFieldManager>();
            var serialized = new SerializedObject(manager);
            serialized.FindProperty(FlowFieldManager.PropertyNames.SpaceMode).enumValueIndex = (int)FlowFieldSpaceMode.Surface2D;
            serialized.FindProperty(FlowFieldManager.PropertyNames.BakeMode).enumValueIndex = (int)FlowFieldBakeMode.RuntimeDynamic;
            serialized.FindProperty(FlowFieldManager.PropertyNames.BakeBoundsLocal).boundsValue
                = new Bounds(new Vector3(size * 0.5f, boundsCenterY, size * 0.5f), new Vector3(size, boundsHeight, size));
            serialized.FindProperty(FlowFieldManager.PropertyNames.CellSize).floatValue = 1f;
            serialized.FindProperty(FlowFieldManager.PropertyNames.GroundLayer).intValue = 1 << GroundLayer;
            serialized.FindProperty(FlowFieldManager.PropertyNames.ObstacleLayer).intValue = 1 << ObstacleLayer;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            gameObject.SetActive(true);
            return manager;
        }

        private static float GroundHeight(bool raised, int x) => raised && x >= Size / 2 ? RaisedHeight : 0f;

        private static bool IsInside(int x, int z)
            => x >= Margin && x < Size - Margin && z >= Margin && z < Size - Margin;

        private static bool HoldsCube(int x, int z) => IsInside(x, z) && (x + 2 * z) % 4 != 0;

        private static void AssertGround(FlowFieldField field, bool raised)
        {
            FlowFieldGridSpace grid = field.Grid;
            Assert.That(grid.Width * grid.Depth, Is.EqualTo(Size * Size), "The grid is not 80 x 80 cells.");
            for (int z = 0; z < grid.Depth; z++)
            for (int x = 0; x < grid.Width; x++)
            {
                int index = grid.ToFlatIndex(x, z);
                Assert.That(field.Scene.Surface.IsSurfaceValid(index), Is.True, "Cell (" + x + ", " + z + ") has no ground.");
                int worldX = Mathf.FloorToInt(grid.LocalToWorldCenter(x, z).x);
                Assert.That(field.Scene.Surface.GetCellCenter(grid, index).y,
                    Is.EqualTo(GroundHeight(raised, worldX)).Within(0.01f),
                    "Cell (" + x + ", " + z + ") is not on the ground the scene built.");
            }
        }

        private static void AssertCubeCells(FlowFieldField field, bool[] blocked, string what)
        {
            FlowFieldGridSpace grid = field.Grid;
            int wrong = 0;
            string first = null;
            for (int z = 0; z < grid.Depth; z++)
            for (int x = 0; x < grid.Width; x++)
            {
                Vector3 center = grid.LocalToWorldCenter(x, z);
                bool expected = HoldsCube(Mathf.FloorToInt(center.x), Mathf.FloorToInt(center.z));
                int index = grid.ToFlatIndex(x, z);
                if (blocked[index] == expected)
                    continue;
                wrong++;
                first ??= "(" + x + ", " + z + ") blocked " + blocked[index];
            }
            Assert.That(wrong, Is.EqualTo(0), what + ": " + wrong + " cells differ from the cubes, first " + first);
        }
    }
}
