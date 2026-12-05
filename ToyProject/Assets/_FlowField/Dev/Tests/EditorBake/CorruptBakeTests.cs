using System;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Common.FlowField.Editor;

namespace Common.FlowField.Tests
{
    /// <summary>
    /// A bake asset whose serialized data was damaged (a bad merge, a hand
    /// edit, a truncated file) is refused with a reason before a session reads
    /// it. Each case copies a committed sample bake in memory, damages one
    /// thing through its serialized properties, as a changed file would
    /// arrive, and asks the check Init asks: Surface2D's whole-asset
    /// validation, and Volume3D's match against the Manager's grid, which
    /// validates the payload. No asset is written and no bake runs.
    /// </summary>
    [TestFixture, Category("EditorBake"), Category(FlowFieldTestCategories.Fast)]
    internal sealed class CorruptBakeTests
    {
        private const int NotANumberLowByte = 0x00;
        private const int NotANumberHighBytes = 0xC0;
        private const int NotANumberTopByte = 0x7F;

        private FlowFieldSurfaceBakeData _surface;
        private FlowFieldVolumeBakeData _volume;
        private FlowFieldGridSpace _volumeGrid;
        private Bounds _volumeBounds;
        private LayerMask _volumeObstacleLayer;
        private float _volumeClearance;
        private FlowFieldBakeAsset _copy;

        [OneTimeSetUp]
        public void LoadCommittedBakes()
        {
            EditorSceneManager.OpenScene(FlowFieldPlayScene.SampleScene, OpenSceneMode.Single);
            _surface = FlowFieldBakeTestSupport.SingleManager().CaptureConfig().BakeAssets.Surface;
            Assert.That(_surface != null, Is.True, "The Surface2D sample scene has no committed bake.");

            EditorSceneManager.OpenScene(FlowFieldPlayScene.VolumeScene, OpenSceneMode.Single);
            FlowFieldManager manager = FlowFieldBakeTestSupport.SingleManager();
            FlowFieldManagerConfig config = manager.CaptureConfig();
            _volume = config.BakeAssets.Volume;
            Assert.That(_volume != null, Is.True, "The Volume3D sample scene has no committed bake.");
            Assert.That(manager.TryGetLayout(out _volumeBounds, out _volumeGrid), Is.True);
            _volumeObstacleLayer = config.Obstacles.Layer;
            _volumeClearance = config.Obstacles.Clearance;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }

        [TearDown]
        public void DestroyCopy()
        {
            if (_copy != null)
                UnityEngine.Object.DestroyImmediate(_copy);
            _copy = null;
        }

        // ----- Surface2D ------------------------------------------------------

        [Test]
        public void SurfaceOlderFormatIsRefused()
            => AssertSurfaceRefused(
                (asset, count, directed) => asset.FindProperty("_formatVersion").intValue = 5,
                "Surface2D Bake format 5 is unsupported; ReBake is required.");

        [Test]
        public void SurfaceBrokenHeaderIsRefused()
            => AssertSurfaceRefused(
                (asset, count, directed) => asset.FindProperty("_cellSize").floatValue = 0f,
                "Surface2D Bake header is invalid.");

        [Test]
        public void SurfaceShortArrayIsRefused()
            => AssertSurfaceRefused(
                (asset, count, directed) => asset.FindProperty("_nextCells").arraySize = count - 1,
                "Surface2D Bake arrays do not match the grid.");

        // A blob cut inside an element unpacks to nothing, which no grid matches.
        [Test]
        public void SurfaceTruncatedBlobIsRefused()
            => AssertSurfaceRefused(
                (asset, count, directed) => asset.FindProperty("_surfaceHeightData").arraySize -= 1,
                "Surface2D Bake arrays do not match the grid.");

        [Test]
        public void SurfaceNotANumberHeightIsRefused()
            => AssertSurfaceRefused(
                (asset, count, directed) =>
                {
                    // The first height, as the little-endian bytes of a float NaN.
                    SerializedProperty heights = asset.FindProperty("_surfaceHeightData");
                    heights.GetArrayElementAtIndex(0).intValue = NotANumberLowByte;
                    heights.GetArrayElementAtIndex(1).intValue = NotANumberLowByte;
                    heights.GetArrayElementAtIndex(2).intValue = NotANumberHighBytes;
                    heights.GetArrayElementAtIndex(3).intValue = NotANumberTopByte;
                },
                "Surface2D Bake contains a non-finite value.");

        [Test]
        public void SurfaceNextCellOutsideTheGridIsRefused()
            => AssertSurfaceRefused(
                (asset, count, directed) => asset.FindProperty("_nextCells").GetArrayElementAtIndex(directed).intValue = count,
                "Surface2D Bake contains an invalid NextCell sentinel.");

        [Test]
        public void SurfaceUnknownGoalFlagIsRefused()
            => AssertSurfaceRefused(
                (asset, count, directed) => asset.FindProperty("_goalFlags").GetArrayElementAtIndex(directed).intValue = 64,
                "Surface2D Bake contains invalid Goal flags.");

        // A step to a cell that is no neighbor: the links do not carry it.
        [Test]
        public void SurfaceNextCellThatIsNoNeighborIsRefused()
            => AssertSurfaceRefused(
                (asset, count, directed) => asset.FindProperty("_nextCells").GetArrayElementAtIndex(directed).intValue
                    = FarFrom(directed, count),
                "Surface2D Bake topology and NextCell data are inconsistent.");

        private void AssertSurfaceRefused(Action<SerializedObject, int, int> damage, string expected)
        {
            FlowFieldSurfaceBakeData copy = UnityEngine.Object.Instantiate(_surface);
            _copy = copy;
            Assert.That(copy.Validate(out string intact), Is.True, "The committed bake must be valid: " + intact);

            var serialized = new SerializedObject(copy);
            int count = serialized.FindProperty("_width").intValue * serialized.FindProperty("_depth").intValue;
            damage(serialized, count, FirstDirected(serialized, count));
            serialized.ApplyModifiedPropertiesWithoutUndo();

            Assert.That(copy.Validate(out string reason), Is.False, "The damaged bake passed its validation.");
            Assert.That(reason, Is.EqualTo(expected));
            Assert.That(copy.HasValidData, Is.False);
        }

        // ----- Volume3D -------------------------------------------------------

        [Test]
        public void VolumeOlderFormatIsRefused()
            => AssertVolumeRefused(
                (asset, count, directed) => asset.FindProperty("_formatVersion").intValue = 5,
                "Volume3D Bake format 5 is unsupported; ReBake is required.");

        [Test]
        public void VolumeOtherGridIsRefused()
            => AssertVolumeRefused(
                (asset, count, directed) => asset.FindProperty("_width").intValue += 1,
                "Volume3D Bake settings differ from the Manager settings.");

        [Test]
        public void VolumeShortArrayIsRefused()
            => AssertVolumeRefused(
                (asset, count, directed) => asset.FindProperty("_nextCells").arraySize = count - 1,
                "Volume3D Bake arrays are missing.");

        [Test]
        public void VolumeShortTopologyIsRefused()
            => AssertVolumeRefused(
                (asset, count, directed) => asset.FindProperty("_topologyMasks").arraySize = count - 1,
                "Volume3D Bake arrays do not match the grid.");

        [Test]
        public void VolumeNextCellOutsideTheGridIsRefused()
            => AssertVolumeRefused(
                (asset, count, directed) => asset.FindProperty("_nextCells").GetArrayElementAtIndex(directed).intValue = count,
                "invalid numeric, sentinel, flags, or escape direction");

        [Test]
        public void VolumeNextCellThatIsNoNeighborIsRefused()
            => AssertVolumeRefused(
                (asset, count, directed) => asset.FindProperty("_nextCells").GetArrayElementAtIndex(directed).intValue
                    = FarFrom(directed, count),
                "NextCell is not a traversable neighbor or cuts through a blocked diagonal corner");

        // A second cell that steps to itself is a second Goal anchor.
        [Test]
        public void VolumeSecondAnchorIsRefused()
            => AssertVolumeRefused(
                (asset, count, directed) => asset.FindProperty("_nextCells").GetArrayElementAtIndex(directed).intValue = directed,
                "non-goal anchor");

        // The links are checked against the ones the solve itself builds from the blocked cells.
        [Test]
        public void VolumeChangedTopologyIsRefused()
            => AssertVolumeRefused(
                (asset, count, directed) =>
                {
                    SerializedProperty mask = asset.FindProperty("_topologyMasks").GetArrayElementAtIndex(directed);
                    mask.longValue = mask.longValue == 0 ? 1 : 0;
                },
                "differs from its open steps");

        [Test]
        public void VolumeUnknownEscapeFaceIsRefused()
            => AssertVolumeRefused(
                (asset, count, directed) => asset.FindProperty("_escapeFaces").GetArrayElementAtIndex(directed).intValue = 99,
                "invalid numeric, sentinel, flags, or escape direction");

        private void AssertVolumeRefused(Action<SerializedObject, int, int> damage, string expectedPart)
        {
            FlowFieldVolumeBakeData copy = UnityEngine.Object.Instantiate(_volume);
            _copy = copy;
            Assert.That(copy.Matches(_volumeGrid, _volumeBounds, _volumeObstacleLayer, _volumeClearance, out string intact),
                Is.True, "The committed bake must match its scene: " + intact);

            var serialized = new SerializedObject(copy);
            int count = serialized.FindProperty("_nextCells").arraySize;
            damage(serialized, count, FirstDirected(serialized, count));
            serialized.ApplyModifiedPropertiesWithoutUndo();

            Assert.That(copy.Matches(_volumeGrid, _volumeBounds, _volumeObstacleLayer, _volumeClearance, out string reason),
                Is.False, "The damaged bake still matched.");
            Assert.That(reason, Does.StartWith("Volume3D Bake").And.Contain(expectedPart));
        }

        // ----- Shared ---------------------------------------------------------

        // The first cell that steps toward the Goal.
        private static int FirstDirected(SerializedObject asset, int count)
        {
            SerializedProperty flags = asset.FindProperty("_goalFlags");
            SerializedProperty next = asset.FindProperty("_nextCells");
            for (int index = 0; index < count; index++)
            {
                if ((flags.GetArrayElementAtIndex(index).intValue & (int)FlowFieldGoalFlags.Directed) != 0
                    && next.GetArrayElementAtIndex(index).intValue >= 0
                    && next.GetArrayElementAtIndex(index).intValue != index)
                    return index;
            }
            Assert.Fail("The committed bake has no cell that steps toward a Goal.");
            return -1;
        }

        // A cell half the grid away, which no neighbor step reaches.
        private static int FarFrom(int index, int count) => (index + count / 2) % count;
    }
}
