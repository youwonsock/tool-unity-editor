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
    /// its rect until each part lists them all, so the first build does not
    /// fault and blocks exactly the cells that hold a cube, in the static mask
    /// a session builds and in the swept mask (every Collider) alike.
    /// </summary>
    [TestFixture, Category("Obstacles")]
    internal sealed class ObstacleOverlapCapTests
    {
        private const int GroundLayer = 8;
        private const int ObstacleLayer = 9;
        private const int Size = 80;
        private const int Margin = 2;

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
            FlowFieldManager manager = CreateScene(out int cubes);
            Assert.That(cubes, Is.GreaterThan(FlowFieldOverlapUtility.MaxOverlapHits),
                "The scene must hold more obstacles than one query lists.");

            FlowFieldManagerConfig settings = manager.CaptureConfig(FlowFieldBakeMode.RuntimeDynamic);
            FlowFieldSession session = CreateSettled(manager, in settings, goal: null);
            try
            {
                FlowFieldField field = Published(session);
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

        // Flat ground under an 80 x 80 cell grid, and a small cube in three of
        // every four cells away from the edge.
        private static FlowFieldManager CreateScene(out int cubes)
        {
            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
            ground.name = "Ground";
            ground.layer = GroundLayer;
            ground.transform.position = new Vector3(Size * 0.5f, -0.5f, Size * 0.5f);
            ground.transform.localScale = new Vector3(Size + 4f, 1f, Size + 4f);

            cubes = 0;
            for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
            {
                if (!HoldsCube(x, z))
                    continue;
                GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                cube.name = "Obstacle";
                cube.layer = ObstacleLayer;
                cube.transform.position = new Vector3(x + 0.5f, 0.5f, z + 0.5f);
                cube.transform.localScale = new Vector3(0.4f, 0.4f, 0.4f);
                cubes++;
            }
            Physics.SyncTransforms();

            var gameObject = new GameObject("FlowFieldManager");
            gameObject.SetActive(false);
            FlowFieldManager manager = gameObject.AddComponent<FlowFieldManager>();
            var serialized = new SerializedObject(manager);
            serialized.FindProperty(FlowFieldManager.PropertyNames.SpaceMode).enumValueIndex = (int)FlowFieldSpaceMode.Surface2D;
            serialized.FindProperty(FlowFieldManager.PropertyNames.BakeMode).enumValueIndex = (int)FlowFieldBakeMode.RuntimeDynamic;
            serialized.FindProperty(FlowFieldManager.PropertyNames.BakeBoundsLocal).boundsValue
                = new Bounds(new Vector3(Size * 0.5f, 1f, Size * 0.5f), new Vector3(Size, 6f, Size));
            serialized.FindProperty(FlowFieldManager.PropertyNames.CellSize).floatValue = 1f;
            serialized.FindProperty(FlowFieldManager.PropertyNames.GroundLayer).intValue = 1 << GroundLayer;
            serialized.FindProperty(FlowFieldManager.PropertyNames.ObstacleLayer).intValue = 1 << ObstacleLayer;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            gameObject.SetActive(true);
            return manager;
        }

        private static bool HoldsCube(int x, int z)
            => x >= Margin && x < Size - Margin && z >= Margin && z < Size - Margin && (x + 2 * z) % 4 != 0;

        private static void AssertCubeCells(FlowFieldField field, bool[] blocked, string what)
        {
            FlowFieldGridSpace grid = field.Grid;
            Assert.That(grid.Width * grid.Depth, Is.EqualTo(Size * Size), what + ": the grid is not 80 x 80 cells.");
            int wrong = 0;
            string first = null;
            for (int z = 0; z < grid.Depth; z++)
            for (int x = 0; x < grid.Width; x++)
            {
                Vector3 center = grid.LocalToWorldCenter(x, z);
                bool expected = HoldsCube(Mathf.FloorToInt(center.x), Mathf.FloorToInt(center.z));
                int index = grid.ToFlatIndex(x, z);
                Assert.That(field.Scene.Surface.IsSurfaceValid(index), Is.True, what + ": cell (" + x + ", " + z + ") has no ground.");
                if (blocked[index] == expected)
                    continue;
                wrong++;
                first ??= "(" + x + ", " + z + ") blocked " + blocked[index];
            }
            Assert.That(wrong, Is.EqualTo(0), what + ": " + wrong + " cells differ from the cubes, first " + first);
        }
    }
}
