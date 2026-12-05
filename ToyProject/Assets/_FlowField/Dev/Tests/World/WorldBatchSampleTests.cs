using System;
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using static Common.FlowField.Tests.FlowFieldWorldTestScene;

namespace Common.FlowField.Tests
{
    /// <summary>
    /// The world's batch read over two touching areas gives each position
    /// what the world's single read gives it, in both space modes: positions
    /// in either area in any order (so the runs it reads together change
    /// area often), steps that cross the border, and positions in no area.
    /// </summary>
    [TestFixture, Category("World")]
    internal sealed class WorldBatchSampleTests : FlowFieldPlayTestBase
    {
        private const int PositionCount = 600;

        [UnityTest, Timeout(300000)]
        public IEnumerator SurfaceWorldBatchMatchesSingleReads() => BatchMatchesSingleReads(FlowFieldSpaceMode.Surface2D);

        [UnityTest, Timeout(300000)]
        public IEnumerator VolumeWorldBatchMatchesSingleReads() => BatchMatchesSingleReads(FlowFieldSpaceMode.Volume3D);

        private IEnumerator BatchMatchesSingleReads(FlowFieldSpaceMode mode)
        {
            yield return EnterEmptyPlayMode();
            bool volume = mode == FlowFieldSpaceMode.Volume3D;
            FlowFieldWorld world = CreateWorld(mode);
            if (!volume)
                CreateGround();
            Vector3 size = volume ? new Vector3(8f, 6f, 8f) : new Vector3(10f, 4f, 10f);
            CreateWall(volume, size.x);
            FlowFieldManager a = CreateManager("A", mode, Vector3.zero, size, world);
            FlowFieldManager b = CreateManager("B", mode, new Vector3(size.x, 0f, 0f), size, world);
            yield return WaitUntilSettled(a, b);
            Vector3 goalPosition = volume ? new Vector3(1.5f, 2.5f, 6.5f) : new Vector3(1.5f, 0f, 8.5f);
            FlowFieldGoalHandle goal = world.AddGoal(FlowFieldGoalKind.Shared, FlowFieldGoalRequest.Position(goalPosition));
            yield return WaitUntilSettled(a, b, world, goal);

            // Over both areas and a margin outside them, in no order.
            var random = new System.Random(9);
            var positions = new Vector3[PositionCount];
            for (int i = 0; i < positions.Length; i++)
                positions[i] = new Vector3(
                    -1f + (float)random.NextDouble() * (size.x * 2f + 2f),
                    volume ? (float)random.NextDouble() * size.y : 0f,
                    -1f + (float)random.NextDouble() * (size.z + 2f));
            positions[1] = new Vector3(float.NaN, 0f, 0f);
            // Two cells on either side of the border, one after the other.
            positions[2] = new Vector3(size.x - 0.5f, volume ? 2.5f : 0f, 1.5f);
            positions[3] = new Vector3(size.x + 0.5f, volume ? 2.5f : 0f, 1.5f);

            var samples = new FlowFieldSample[positions.Length];
            var sampled = new bool[positions.Length];
            int count = world.TrySampleMany(positions, goal, samples, sampled);
            int expected = 0;
            int moving = 0;
            for (int i = 0; i < positions.Length; i++)
            {
                bool single = world.TrySample(positions[i], goal, out FlowFieldSample sample);
                BatchSampleTests.AssertSame(single, sample, sampled[i], samples[i], $"position {i} {positions[i]:F2}");
                expected += single ? 1 : 0;
                moving += single && sample.SpeedMultiplier > 0f ? 1 : 0;
            }
            Assert.That(count, Is.EqualTo(expected));
            Assert.That(moving, Is.GreaterThan(PositionCount / 4), "Too few positions lead anywhere to compare.");

            var none = new FlowFieldSample[positions.Length];
            var noneSampled = new bool[positions.Length];
            Assert.That(world.TrySampleMany(positions, default, none, noneSampled), Is.Zero, "A handle that names no Goal.");
            Assert.That(noneSampled, Is.All.False);
            Assert.Throws<ArgumentException>(() => world.TrySampleMany(positions, goal, new FlowFieldSample[1], new bool[positions.Length]));
        }
    }
}
