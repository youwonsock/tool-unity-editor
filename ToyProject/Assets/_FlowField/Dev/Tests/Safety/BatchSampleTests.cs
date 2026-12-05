using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;

namespace Common.FlowField.Tests
{
    /// <summary>
    /// The batch read gives every position exactly what the single read gives
    /// it, bit for bit, in both space modes: with nothing pending, with
    /// uncertain regions, while a build is in progress, before any field is
    /// published, and for an additional Goal. The positions are seeded and
    /// include ones outside the grid and ones that are not finite.
    /// </summary>
    [TestFixture, Category("Safety"), Category(FlowFieldTestCategories.Fast)]
    internal sealed class BatchSampleTests
    {
        private const int PositionCount = 2000;

        private readonly List<FlowFieldSession> _sessions = new List<FlowFieldSession>();

        [TearDown]
        public void DisposeSessions()
        {
            foreach (FlowFieldSession session in _sessions)
                session.Dispose();
            _sessions.Clear();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }

        [TestCase(FlowFieldPlayScene.SampleScene)]
        [TestCase(FlowFieldPlayScene.VolumeScene)]
        public void BatchReadsWhatSingleReadsDo(string scene)
        {
            EditorSceneManager.OpenScene(scene, OpenSceneMode.Single);
            FlowFieldManager manager = FlowFieldBakeTestSupport.SingleManager();
            FlowFieldManagerConfig settings = manager.CaptureConfig(FlowFieldBakeMode.RuntimeDynamic);

            FlowFieldSession session = FlowFieldEditSessions.Create(settings.SpaceMode);
            _sessions.Add(session);
            FlowFieldEditSessions.Start(session, settings.BakeMode, FlowFieldEditSessions.WithGoal(manager, settings, null));
            Assert.That(session.TryClampPositionToGrid(manager.transform.position, out FlowFieldClampResult inside), Is.True);
            Vector3[] none = { inside.Position };
            AssertSame(session, none, "before any field is published");
            Assert.That(session.TrySample(inside.Position, out _), Is.False, "Nothing is published yet.");

            FlowFieldEditSessions.Settle(session, "the first build");
            FlowFieldGridSpace grid = FlowFieldEditSessions.Published(session).Grid;
            Vector3[] positions = Positions(grid, seed: 11);
            Vector3 centre = grid.CellCenter(grid.CellCount / 2);
            AssertSame(session, positions, "with no Goal");

            session.SubmitConfig(FlowFieldEditSessions.WithGoal(manager, settings, centre), FlowFieldConfigChange.Goal);
            FlowFieldEditSessions.Settle(session, "the Goal");
            int sampled = AssertSame(session, positions, "with a Goal");
            Assert.That(sampled, Is.GreaterThan(PositionCount / 4), "Too few positions lie inside the grid to compare.");

            // Notified regions stop the cells they reach until a build
            // publishes: some positions that moved now stop, in both reads.
            int movingBefore = CountMoving(session, positions);
            float size = grid.CellSize * 12f;
            session.NotifyObstacleRegionDirtyCommand(new Bounds(centre, Vector3.one * size));
            session.NotifyObstacleRegionDirtyCommand(new Bounds(grid.CellCenter(0), Vector3.one * size));
            Assert.That(session.Safety.UncertainRegionCount, Is.GreaterThan(0));
            Assert.That(CountMoving(session, positions), Is.LessThan(movingBefore), "The notified regions stopped no position.");
            AssertSame(session, positions, "with uncertain regions");
            FlowFieldEditSessions.Settle(session, "the obstacle regions");
            AssertSame(session, positions, "after the regions resolved");

            // A build stopped part way, after it found a cell newly blocked
            // that no notice named: a rebuild queries every obstacle and marks
            // no region. Surface2D then answers from the build's newer cells,
            // so the read at that cell differs from the published one, and the
            // batch read must take those cells too.
            int moving = FirstMoving(session, positions);
            Assert.That(session.TrySample(positions[moving], out FlowFieldSample published), Is.True);
            var box = new GameObject("Unreported Box");
            box.layer = FirstLayer(settings.Obstacles.Layer);
            box.transform.position = positions[moving];
            box.AddComponent<BoxCollider>().size = new Vector3(grid.CellSize * 3f, 200f, grid.CellSize * 3f);
            Physics.SyncTransforms();
            session.SubmitConfig(FlowFieldEditSessions.WithGoal(manager, settings, centre), FlowFieldConfigChange.Rebuild);
            session.Pump(FlowFieldTestBudget.AfterChecks(2), waitForWorker: false);
            Assert.That(session.HasActiveBuild, Is.True, "The build finished before it could be read part way.");
            Assert.That(session.Safety.UncertainRegionCount, Is.Zero, "A rebuild marks no region.");
            if (grid.SpaceMode == FlowFieldSpaceMode.Surface2D)
            {
                Assert.That(session.TrySample(positions[moving], out FlowFieldSample staged), Is.True);
                Assert.That(Bits(staged.Direction) != Bits(published.Direction)
                    || staged.SpeedMultiplier != published.SpeedMultiplier, Is.True,
                    "The build's newer cells did not change the read at the newly blocked cell.");
            }
            AssertSame(session, positions, "during a build");
            FlowFieldEditSessions.Settle(session, "the rebuild");
            AssertSame(session, positions, "after the rebuild");
            AssertAllocatesNothing(session, positions);

            int goal = session.AddGoalCommand(FlowFieldGoalKind.Shared, FlowFieldGoalRequest.Position(grid.CellCenter(grid.CellCount / 3)));
            AssertSameGoal(session, goal, none, "before the additional Goal is built");
            FlowFieldEditSessions.Settle(session, "the additional Goal");
            Assert.That(session.IsGoalReady(goal), Is.True);
            AssertSameGoal(session, goal, positions, "for an additional Goal");
            AssertSameGoal(session, goal + 1000, none, "for a Goal that does not exist");
        }

        [Test]
        public void ShortResultSpansAreRefused()
        {
            FlowFieldSession session = FlowFieldEditSessions.Create(FlowFieldSpaceMode.Volume3D);
            _sessions.Add(session);
            var positions = new Vector3[4];
            Assert.Throws<ArgumentException>(() => session.TrySampleMany(positions, new FlowFieldSample[3], new bool[4]));
            Assert.Throws<ArgumentException>(() => session.TrySampleMany(positions, new FlowFieldSample[4], new bool[3]));
            Assert.Throws<ArgumentException>(() => session.TrySampleGoalMany(1, positions, new FlowFieldSample[3], new bool[4]));
            // A session that never started reads nothing and throws nothing.
            var samples = new FlowFieldSample[4];
            var sampled = new[] { true, true, true, true };
            Assert.That(session.TrySampleMany(positions, samples, sampled), Is.Zero);
            Assert.That(sampled, Is.All.False);
        }

        // How many positions a single read sends somewhere.
        private static int CountMoving(FlowFieldSession session, Vector3[] positions)
        {
            int moving = 0;
            for (int i = 0; i < positions.Length; i++)
            {
                if (session.TrySample(positions[i], out FlowFieldSample sample) && sample.HasCell && sample.SpeedMultiplier > 0f)
                    moving++;
            }
            return moving;
        }

        private static int FirstMoving(FlowFieldSession session, Vector3[] positions)
        {
            for (int i = 0; i < positions.Length; i++)
            {
                if (session.TrySample(positions[i], out FlowFieldSample sample) && sample.HasCell && sample.SpeedMultiplier > 0f)
                    return i;
            }
            Assert.Fail("No position moves.");
            return -1;
        }

        private static int FirstLayer(LayerMask mask)
        {
            for (int layer = 0; layer < 32; layer++)
            {
                if ((mask.value & (1 << layer)) != 0)
                    return layer;
            }
            Assert.Fail("The Manager has no Obstacle Layer.");
            return -1;
        }

        // The documented promise: a batch read allocates nothing. The first
        // call may still size what the session keeps, so it is not counted.
        private static void AssertAllocatesNothing(FlowFieldSession session, Vector3[] positions)
        {
            var samples = new FlowFieldSample[positions.Length];
            var sampled = new bool[positions.Length];
            session.TrySampleMany(positions, samples, sampled);
            Assert.That(
                () => { session.TrySampleMany(positions, samples, sampled); },
                Is.Not.AllocatingGCMemory());
        }

        // Seeded positions over the grid and a margin around it, with the
        // values a caller can pass by mistake.
        private static Vector3[] Positions(FlowFieldGridSpace grid, int seed)
        {
            var random = new System.Random(seed);
            float margin = grid.CellSize * 3f;
            Vector3 min = grid.Origin - Vector3.one * margin;
            Vector3 size = new Vector3(grid.Width, Mathf.Max(grid.Height, 4), grid.Depth) * grid.CellSize + Vector3.one * (2f * margin);
            var positions = new Vector3[PositionCount];
            for (int i = 0; i < positions.Length; i++)
                positions[i] = min + new Vector3(
                    (float)random.NextDouble() * size.x,
                    (float)random.NextDouble() * size.y,
                    (float)random.NextDouble() * size.z);
            positions[1] = new Vector3(float.NaN, 0f, 0f);
            positions[2] = new Vector3(0f, float.PositiveInfinity, 0f);
            positions[3] = new Vector3(0f, 0f, float.NegativeInfinity);
            // Cell centres and a shared corner, where a read is most particular.
            positions[4] = grid.CellCenter(0);
            positions[5] = grid.CellCenter(grid.CellCount - 1);
            positions[6] = grid.Origin;
            return positions;
        }

        private static int AssertSame(FlowFieldSession session, Vector3[] positions, string when)
        {
            var samples = new FlowFieldSample[positions.Length];
            var sampled = new bool[positions.Length];
            int count = session.TrySampleMany(positions, samples, sampled);
            int expected = 0;
            for (int i = 0; i < positions.Length; i++)
            {
                bool single = session.TrySample(positions[i], out FlowFieldSample sample);
                AssertSame(single, sample, sampled[i], samples[i], $"{when}, position {i} {positions[i]:F3}");
                if (single)
                    expected++;
            }
            Assert.That(count, Is.EqualTo(expected), when + ": the count of sampled positions");
            return count;
        }

        private static void AssertSameGoal(FlowFieldSession session, int goal, Vector3[] positions, string when)
        {
            var samples = new FlowFieldSample[positions.Length];
            var sampled = new bool[positions.Length];
            int count = session.TrySampleGoalMany(goal, positions, samples, sampled);
            int expected = 0;
            for (int i = 0; i < positions.Length; i++)
            {
                bool single = session.TrySampleGoal(goal, positions[i], out FlowFieldSample sample);
                AssertSame(single, sample, sampled[i], samples[i], $"{when}, position {i} {positions[i]:F3}");
                if (single)
                    expected++;
            }
            Assert.That(count, Is.EqualTo(expected), when + ": the count of sampled positions");
        }

        /// <summary>One position's batch result against its single read, bit for bit.</summary>
        internal static void AssertSame(bool single, in FlowFieldSample expected, bool batch, in FlowFieldSample actual, string where)
        {
            Assert.That(batch, Is.EqualTo(single), where + ": whether it was sampled");
            Assert.That(Bits(actual.Direction), Is.EqualTo(Bits(expected.Direction)), where + ": Direction");
            Assert.That(BitConverter.SingleToInt32Bits(actual.SpeedMultiplier),
                Is.EqualTo(BitConverter.SingleToInt32Bits(expected.SpeedMultiplier)), where + ": SpeedMultiplier");
            Assert.That(Bits(actual.SurfaceNormal), Is.EqualTo(Bits(expected.SurfaceNormal)), where + ": SurfaceNormal");
            Assert.That(actual.HasSurface, Is.EqualTo(expected.HasSurface), where + ": HasSurface");
            Assert.That(actual.HasCell, Is.EqualTo(expected.HasCell), where + ": HasCell");
        }

        private static (int, int, int) Bits(Vector3 value)
            => (BitConverter.SingleToInt32Bits(value.x), BitConverter.SingleToInt32Bits(value.y), BitConverter.SingleToInt32Bits(value.z));
    }
}
