using System;
using System.Collections;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using static Common.FlowField.Tests.FlowFieldGoalTestSupport;

namespace Common.FlowField.Tests
{
    /// <summary>
    /// The public batch read of a running Manager, and of any provider
    /// through the extension: every overload gives each position what its
    /// single read gives, a handle or an agent type the Manager does not have
    /// samples nothing, a released Manager samples nothing, and result spans
    /// shorter than the positions are refused in every state.
    /// </summary>
    [TestFixture, Category("Safety")]
    internal sealed class BatchSampleManagerTests : FlowFieldPlayTestBase
    {
        private const int PositionCount = 512;

        [UnityTest, Timeout(300000)]
        public IEnumerator SurfaceBatchMatchesSingleReads() => BatchMatchesSingleReads(FlowFieldPlayScene.SampleScene);

        [UnityTest, Timeout(300000)]
        public IEnumerator VolumeBatchMatchesSingleReads() => BatchMatchesSingleReads(FlowFieldPlayScene.VolumeScene);

        private IEnumerator BatchMatchesSingleReads(string scene)
        {
            yield return FlowFieldPlayScene.Enter(scene, FlowFieldBakeMode.RuntimeDynamic);
            FlowFieldManager manager = Manager;
            Bounds bounds = WorldBounds(manager);
            Vector3[] positions = Positions(bounds);
            var samples = new FlowFieldSample[positions.Length];
            var sampled = new bool[positions.Length];

            int count = manager.TrySampleMany(positions, samples, sampled);
            int expected = 0;
            for (int i = 0; i < positions.Length; i++)
            {
                bool single = manager.TrySample(positions[i], out FlowFieldSample sample);
                BatchSampleTests.AssertSame(single, sample, sampled[i], samples[i], "the default field, position " + i);
                expected += single ? 1 : 0;
            }
            Assert.That(count, Is.EqualTo(expected));
            Assert.That(count, Is.GreaterThan(PositionCount / 4), "Too few positions lie inside the grid to compare.");

            FlowFieldGoalHandle goal = manager.AddGoal(FlowFieldGoalKind.Shared, FlowFieldGoalRequest.Position(Point(bounds, 0.3f, 0.7f)));
            yield return FlowFieldPlayScene.WaitUntilReady();
            Assert.That(manager.IsGoalReady(goal), Is.True);
            count = manager.TrySampleMany(positions, goal, samples, sampled);
            expected = 0;
            for (int i = 0; i < positions.Length; i++)
            {
                bool single = manager.TrySample(positions[i], goal, out FlowFieldSample sample);
                BatchSampleTests.AssertSame(single, sample, sampled[i], samples[i], "the additional Goal, position " + i);
                expected += single ? 1 : 0;
            }
            Assert.That(count, Is.EqualTo(expected));
            Assert.That(count, Is.GreaterThan(0));

            // The Default agent type is the Manager's own field; a type of other sessions is none of this Manager's.
            var typed = new FlowFieldSample[positions.Length];
            var typedSampled = new bool[positions.Length];
            Assert.That(manager.TrySampleMany(positions, FlowFieldAgentType.Default, typed, typedSampled),
                Is.EqualTo(manager.TrySampleMany(positions, samples, sampled)));
            AssertSameResults(samples, sampled, typed, typedSampled, "the Default agent type");
            Assert.That(manager.TrySampleMany(positions, goal, FlowFieldAgentType.Default, typed, typedSampled),
                Is.EqualTo(manager.TrySampleMany(positions, goal, samples, sampled)));
            AssertSameResults(samples, sampled, typed, typedSampled, "the additional Goal of the Default agent type");
            var foreign = new FlowFieldAgentType(1, int.MaxValue);
            Assert.That(manager.TrySample(bounds.center, foreign, out _), Is.False);
            AssertSamplesNothing(manager.TrySampleMany(positions, foreign, samples, sampled), samples, sampled, "a foreign agent type");
            AssertSamplesNothing(manager.TrySampleMany(positions, goal, foreign, samples, sampled), samples, sampled,
                "a foreign agent type's Goal");
            AssertSamplesNothing(manager.TrySampleMany(positions, default(FlowFieldGoalHandle), samples, sampled), samples, sampled,
                "a handle that names no Goal");

            // A caller that holds the provider interface reads through the
            // extension: the Manager's batch read, or single reads from a
            // provider that has none.
            IFlowFieldProvider provider = manager;
            int direct = manager.TrySampleMany(positions, samples, sampled);
            Assert.That(provider.TrySampleMany(positions, typed, typedSampled), Is.EqualTo(direct));
            AssertSameResults(samples, sampled, typed, typedSampled, "the extension on the Manager");
            IFlowFieldProvider plain = new SingleReadProvider(manager);
            Assert.That(plain is IFlowFieldBatchProvider, Is.False);
            Assert.That(plain.TrySampleMany(positions, typed, typedSampled), Is.EqualTo(direct));
            AssertSameResults(samples, sampled, typed, typedSampled, "the extension on a provider with no batch read");
            int directGoal = manager.TrySampleMany(positions, goal, samples, sampled);
            Assert.That(plain.TrySampleMany(positions, goal, typed, typedSampled), Is.EqualTo(directGoal));
            AssertSameResults(samples, sampled, typed, typedSampled, "the extension's Goal read");
            Assert.That(plain.TrySampleMany(positions, FlowFieldAgentType.Default, typed, typedSampled), Is.EqualTo(direct));
            Assert.That(plain.TrySampleMany(positions, goal, FlowFieldAgentType.Default, typed, typedSampled), Is.EqualTo(directGoal));

            Assert.Throws<ArgumentException>(() => manager.TrySampleMany(positions, new FlowFieldSample[1], new bool[positions.Length]));
            Assert.Throws<ArgumentException>(() => manager.TrySampleMany(positions, goal, new FlowFieldSample[positions.Length], new bool[1]));
            Assert.Throws<ArgumentException>(() => plain.TrySampleMany(positions, new FlowFieldSample[1], new bool[positions.Length]));

            // A disabled Manager is suspended: it answers nothing until it is enabled again.
            manager.enabled = false;
            Assert.That(manager.State, Is.EqualTo(FlowFieldRuntimeState.Suspended));
            Assert.That(manager.TrySample(bounds.center, out _), Is.False);
            AssertSamplesNothing(manager.TrySampleMany(positions, samples, sampled), samples, sampled, "a suspended Manager");
            AssertSamplesNothing(manager.TrySampleMany(positions, goal, samples, sampled), samples, sampled, "a suspended Manager's Goal");
            manager.enabled = true;

            manager.Release();
            AssertSamplesNothing(manager.TrySampleMany(positions, samples, sampled), samples, sampled, "a released Manager");
            AssertSamplesNothing(manager.TrySampleMany(positions, goal, samples, sampled), samples, sampled, "a released Manager's Goal");
            Assert.Throws<ArgumentException>(() => manager.TrySampleMany(positions, new FlowFieldSample[1], new bool[positions.Length]));

            // An Additional Agent Type has a session of its own: the typed
            // batch read is that session's, position for position.
            var serialized = new SerializedObject(manager);
            SerializedProperty types = serialized.FindProperty(FlowFieldManager.PropertyNames.AgentTypes);
            types.arraySize = 1;
            SerializedProperty added = types.GetArrayElementAtIndex(0);
            added.FindPropertyRelative("Name").stringValue = "Wide";
            added.FindPropertyRelative("Clearance").floatValue = 0.6f;
            added.FindPropertyRelative("MaxSlope").floatValue = serialized.FindProperty("_surface.MaxSlope").floatValue;
            added.FindPropertyRelative("MaxStepHeight").floatValue = serialized.FindProperty("_surface.MaxStepHeight").floatValue;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            manager.Init();
            Assert.That(manager.TryGetAgentType("Wide", out FlowFieldAgentType wide), Is.True);
            float deadline = Time.realtimeSinceStartup + 60f;
            while (!manager.IsReady || !manager.IsAgentTypeReady(wide))
            {
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), "The agent type never built: " + FlowFieldPlayScene.Describe());
                yield return null;
            }
            count = manager.TrySampleMany(positions, wide, samples, sampled);
            expected = 0;
            for (int i = 0; i < positions.Length; i++)
            {
                bool single = manager.TrySample(positions[i], wide, out FlowFieldSample sample);
                BatchSampleTests.AssertSame(single, sample, sampled[i], samples[i], "the Wide agent type, position " + i);
                expected += single ? 1 : 0;
            }
            Assert.That(count, Is.EqualTo(expected));
            Assert.That(count, Is.GreaterThan(PositionCount / 4), "The agent type's field answers too few positions to compare.");
        }

        // Seeded positions over the bounds and a margin around them, with values that are not finite.
        private static Vector3[] Positions(Bounds bounds)
        {
            var random = new System.Random(5);
            Vector3 size = bounds.size * 1.2f;
            Vector3 min = bounds.center - size * 0.5f;
            var positions = new Vector3[PositionCount];
            for (int i = 0; i < positions.Length; i++)
                positions[i] = min + new Vector3(
                    (float)random.NextDouble() * size.x,
                    (float)random.NextDouble() * size.y,
                    (float)random.NextDouble() * size.z);
            positions[1] = new Vector3(float.NaN, 0f, 0f);
            positions[2] = new Vector3(0f, 0f, float.PositiveInfinity);
            return positions;
        }

        private static void AssertSameResults(
            FlowFieldSample[] expected,
            bool[] expectedSampled,
            FlowFieldSample[] actual,
            bool[] actualSampled,
            string what)
        {
            for (int i = 0; i < expected.Length; i++)
                BatchSampleTests.AssertSame(expectedSampled[i], expected[i], actualSampled[i], actual[i], what + ", position " + i);
        }

        private static void AssertSamplesNothing(int count, FlowFieldSample[] samples, bool[] sampled, string what)
        {
            Assert.That(count, Is.Zero, what);
            for (int i = 0; i < samples.Length; i++)
                BatchSampleTests.AssertSame(false, FlowFieldSample.Stopped, sampled[i], samples[i], what + ", position " + i);
        }

        // A provider with single reads only, as another implementation of the interface would be.
        private sealed class SingleReadProvider : IFlowFieldProvider
        {
            private readonly FlowFieldManager _manager;

            internal SingleReadProvider(FlowFieldManager manager) => _manager = manager;

            public bool IsInitialized => _manager.IsInitialized;
            public FlowFieldRuntimeState State => _manager.State;
            public bool IsReady => _manager.IsReady;
            public bool IsRebuilding => _manager.IsRebuilding;
            public bool IsFaulted => _manager.IsFaulted;
            public string LastError => _manager.LastError;
            public int Revision => _manager.Revision;
            public FlowFieldSpaceMode SpaceMode => _manager.SpaceMode;
            public FlowFieldBakeMode BakeMode => _manager.BakeMode;
            public int AgentTypeCount => _manager.AgentTypeCount;

            public event Action FieldChanged
            {
                add => _manager.FieldChanged += value;
                remove => _manager.FieldChanged -= value;
            }

            public event Action<FlowFieldRuntimeState> StateChanged
            {
                add => _manager.StateChanged += value;
                remove => _manager.StateChanged -= value;
            }

            public bool TrySample(Vector3 worldPosition, out FlowFieldSample sample) => _manager.TrySample(worldPosition, out sample);
            public FlowFieldSample Sample(Vector3 worldPosition) => _manager.Sample(worldPosition);
            public FlowFieldClampResult ClampPositionToGrid(Vector3 worldPosition) => _manager.ClampPositionToGrid(worldPosition);
            public bool TryClampPositionToGrid(Vector3 worldPosition, out FlowFieldClampResult result)
                => _manager.TryClampPositionToGrid(worldPosition, out result);
            public bool TryGetFieldInfo(out FlowFieldFieldInfo info) => _manager.TryGetFieldInfo(out info);
            public bool IsGoalReady(FlowFieldGoalHandle goal) => _manager.IsGoalReady(goal);
            public bool TrySample(Vector3 worldPosition, FlowFieldGoalHandle goal, out FlowFieldSample sample)
                => _manager.TrySample(worldPosition, goal, out sample);
            public bool TrySampleNearestShared(Vector3 worldPosition, out FlowFieldSample sample, out FlowFieldGoalHandle goal)
                => _manager.TrySampleNearestShared(worldPosition, out sample, out goal);
            public bool TryGetAgentType(string name, out FlowFieldAgentType type) => _manager.TryGetAgentType(name, out type);
            public bool IsAgentTypeReady(FlowFieldAgentType type) => _manager.IsAgentTypeReady(type);
            public bool TrySample(Vector3 worldPosition, FlowFieldAgentType type, out FlowFieldSample sample)
                => _manager.TrySample(worldPosition, type, out sample);
            public bool IsGoalReady(FlowFieldGoalHandle goal, FlowFieldAgentType type) => _manager.IsGoalReady(goal, type);
            public bool TrySample(Vector3 worldPosition, FlowFieldGoalHandle goal, FlowFieldAgentType type, out FlowFieldSample sample)
                => _manager.TrySample(worldPosition, goal, type, out sample);
            public bool TrySampleNearestShared(
                Vector3 worldPosition,
                FlowFieldAgentType type,
                out FlowFieldSample sample,
                out FlowFieldGoalHandle goal)
                => _manager.TrySampleNearestShared(worldPosition, type, out sample, out goal);
        }
    }
}
