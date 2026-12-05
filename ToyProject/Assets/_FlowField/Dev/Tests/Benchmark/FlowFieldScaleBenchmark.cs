using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using Unity.Burst;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;
using UnityEngine.TestTools;
using Common.FlowField.Editor;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace Common.FlowField.Tests
{
    /// <summary>
    /// Measures how long a field takes to become current, how much main-thread time each frame
    /// spends on it, what a sample costs and how much managed memory a field holds, on generated
    /// scenes of up to the cell limits of both space modes. The runtime driver is switched off and
    /// the test pumps the scheduler itself, once per simulated 60 fps frame: one pump with the
    /// project budget, then the rest of the 16.7 ms frame passes before the next pump, so the
    /// worker-thread solve gets the time a real frame would give it. The whole run happens inside
    /// one Editor frame, so Editor rendering and window focus do not change the numbers. Start it
    /// from Tools > FlowField > Benchmark > Measure Scale; a run of the whole test assembly reports
    /// it as ignored. The summary goes to <see cref="ResultPath"/> and to the Console.
    /// </summary>
    [Category("Benchmark")]
    [Explicit("Measures timings; start it from Tools > FlowField > Benchmark > Measure Scale.")]
    internal sealed class FlowFieldScaleBenchmark
    {
        public const string ResultPath = "Library/FlowFieldBenchmarks/scale.json";
        private const string RequestKey = "Common.FlowField.Tests.FlowFieldScaleBenchmark.Requested";
        private const string BatchRequestVariable = "FLOWFIELD_BENCHMARK";
        private const int SmallBatch = 1000;
        private const int GroundScanRepeats = 5;
        private const double FrameMilliseconds = 1000d / 60d;
        private const double TimeoutSeconds = 120d;
        private const int Repeats = 5;
        private const int FirstBuildRepeats = 3;
        private const int SampleCount = 200000;
        private static readonly int[] UncertainRegionCounts = { 0, 8, 64 };

        private static readonly Case[] Cases =
        {
            new Case("Surface2D 158 x 158", FlowFieldSpaceMode.Surface2D, 158),
            new Case("Surface2D 316 x 316", FlowFieldSpaceMode.Surface2D, 316),
            new Case("Volume3D 50 x 50 x 50", FlowFieldSpaceMode.Volume3D, 50),
            new Case("Volume3D 100 x 100 x 100", FlowFieldSpaceMode.Volume3D, 100),
        };

        private readonly struct Case
        {
            public readonly string Name;
            public readonly FlowFieldSpaceMode Mode;
            public readonly int Side;

            public Case(string name, FlowFieldSpaceMode mode, int side)
            {
                Name = name;
                Mode = mode;
                Side = side;
            }

            public int Cells => Mode == FlowFieldSpaceMode.Surface2D ? Side * Side : Side * Side * Side;
            // About one box per 330 Surface cells and per 5,000 Volume cells.
            public int Obstacles => Mode == FlowFieldSpaceMode.Surface2D ? Cells / 330 : Cells / 5000;
        }

        [Serializable]
        private sealed class Scenario
        {
            public string name;
            public int repeats;
            public double medianFrames, medianLatencyMs, medianMainThreadMs, medianWorstFrameMs, worstFrameMs;
            // Collections over all repeats, those inside the slowest frame,
            // and the managed heap the pumps of one repeat allocated.
            public int collections, worstFrameCollections;
            public double medianAllocatedMegabytes;
        }

        [Serializable]
        private sealed class SampleCost
        {
            // Regions asked for and regions the session holds (overlapping notices merge).
            public int requestedRegions, uncertainRegions;
            public double microsecondsPerCall;
            // Managed heap growth over the calls, with no collection in between, is what they allocated.
            public long heapGrowthBytes;
            public int gen0Collections;
            // The same positions read through the session: one call each, one
            // batch call for all of them, and batch calls of SmallBatch
            // positions, as a mover system would read its agents each step.
            public double sessionMicrosecondsPerCall, batchMicrosecondsPerPosition, smallBatchMicrosecondsPerPosition;
        }

        [Serializable]
        private sealed class CaseResult
        {
            public string name, spaceMode;
            public int cells, obstacles;
            public double managedMegabytes, bytesPerCell;
            // What one more Shared Goal (built, then moved once) and one more agent type add.
            public double goalMegabytes, goalBytesPerCell, agentTypeMegabytes, agentTypeBytesPerCell;
            // Surface2D: the whole ground scan on its own (rays, hits, the
            // checks and the neighbor masks), which every agent type's
            // session repeats in the frame its build begins.
            public double groundScanMs;
            public List<Scenario> scenarios = new List<Scenario>();
            public List<SampleCost> samples = new List<SampleCost>();
        }

        [Serializable]
        private sealed class Summary
        {
            public string utc, unityVersion, cpu, conditions;
            public bool burstSafetyChecks;
            public List<CaseResult> cases = new List<CaseResult>();
        }

        private struct Run
        {
            public int Frames, Collections, WorstFrameCollections;
            public double LatencyMs, MainThreadMs, WorstFrameMs;
            public long AllocatedBytes;
        }

        [MenuItem("Tools/FlowField/Benchmark/Measure Scale")]
        public static void RunFromMenu()
        {
            SessionState.SetFloat(RequestKey, (float)EditorApplication.timeSinceStartup);
            ScriptableObject.CreateInstance<TestRunnerApi>().Execute(new ExecutionSettings(new Filter
            {
                testMode = TestMode.EditMode,
                testNames = new[] { typeof(FlowFieldScaleBenchmark).FullName + "." + nameof(MeasureScale) },
            }));
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            yield return FlowFieldPlayScene.Exit();
        }

        [UnityTest]
        [Timeout(900000)]
        public IEnumerator MeasureScale()
        {
            // A filter by assembly name also selects Explicit tests, so the measurement runs only
            // when the menu asked for it within the last minute.
            float requested = SessionState.GetFloat(RequestKey, -1f);
            SessionState.EraseFloat(RequestKey);
            // A batch run has no menu: it asks with the environment variable
            // (FLOWFIELD_BENCHMARK=1 Tools/run-flowfield-tests.sh --category Benchmark).
            bool batchRequest = Environment.GetEnvironmentVariable(BatchRequestVariable) == "1";
            if (!batchRequest && (requested < 0f || EditorApplication.timeSinceStartup - requested > 60d))
                Assert.Ignore("Start the measurement from Tools > FlowField > Benchmark > Measure Scale.");

            Assert.That(EditorApplication.isPlaying, Is.False, "Play Mode is already running.");
            FlowFieldPlayScene.AssertEnterPlayModeOptions();
            // Jobs compile before their first run, so no case measures managed job code.
            bool synchronous = BurstCompiler.Options.EnableBurstCompileSynchronously;
            BurstCompiler.Options.EnableBurstCompileSynchronously = true;
            try
            {
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                EditorApplication.isPlaying = true;
                while (!EditorApplication.isPlaying)
                    yield return null;
                yield return null;
                foreach (FlowFieldBuildDriver driver in Resources.FindObjectsOfTypeAll<FlowFieldBuildDriver>())
                    driver.enabled = false;

                var summary = new Summary
                {
                    utc = DateTime.UtcNow.ToString("o"),
                    unityVersion = Application.unityVersion,
                    cpu = SystemInfo.processorType,
                    burstSafetyChecks = BurstCompiler.Options.EnableBurstSafetyChecks,
                    conditions = "Editor Play Mode, RuntimeDynamic, 1 m cells, seeded random boxes; the scheduler is pumped once "
                        + $"per simulated 60 fps frame with the {FlowFieldBuildSettings.BudgetMilliseconds} ms budget and the rest "
                        + "of the frame is left to the worker threads; latency = the frames until the field is current, each "
                        + "16.7 ms or the pump time when longer; memory = managed heap growth after the Goal and obstacle moves, "
                        + "spare arrays included; per Goal = growth after adding one Shared Goal and moving it once; per agent "
                        + "type = growth from a fresh Init to a fresh Init with one more type; "
                        + $"median of {Repeats} repeats ({FirstBuildRepeats} for first builds, Release then "
                        + $"Init), the worst frame also as the maximum over them; GC = collections during the pumps "
                        + "(GC.CollectionCount(0)); allocated = heap growth over the pumps that collected nothing; samples at "
                        + $"{SampleCount} random positions.",
                };
                foreach (Case scale in Cases)
                {
                    summary.cases.Add(MeasureCase(scale));
                    // Written after every case, so a stopped run keeps what it measured.
                    Directory.CreateDirectory(Path.GetDirectoryName(ResultPath));
                    File.WriteAllText(ResultPath, JsonUtility.ToJson(summary, true));
                    yield return null;
                }
                Debug.Log("FlowField scale benchmark:\n" + string.Join("\n", summary.cases.Select(Describe)));
            }
            finally
            {
                BurstCompiler.Options.EnableBurstCompileSynchronously = synchronous;
            }
        }

        private static CaseResult MeasureCase(Case scale)
        {
            var result = new CaseResult
            {
                name = scale.Name, spaceMode = scale.Mode.ToString(), cells = scale.Cells, obstacles = scale.Obstacles,
            };
            var root = new GameObject(scale.Name);
            try
            {
                CreateScene(scale, root.transform, out Transform mover, out GameObject groundPatch);
                Vector3 goalA = GoalPosition(scale, -1f);
                Vector3 goalB = GoalPosition(scale, 1f);
                GC.Collect();
                long before = GC.GetTotalMemory(true);

                FlowFieldManager manager = CreateManager(scale, root.transform);
                Collider moverCollider = mover.GetComponent<Collider>();
                // The first build also compiles and warms up the jobs, so it is not counted.
                Start(manager, moverCollider, goalA);
                Pump(manager);

                var goalMoves = new List<Run>();
                for (int i = 0; i < Repeats; i++)
                {
                    manager.SetGoal(FlowFieldGoalRequest.Position(i % 2 == 0 ? goalB : goalA));
                    goalMoves.Add(Pump(manager));
                }
                result.scenarios.Add(Summarize("Goal move", goalMoves));

                var obstacleMoves = new List<Run>();
                float step = 6f;
                for (int i = 0; i < Repeats; i++)
                {
                    mover.position += new Vector3(i % 2 == 0 ? step : -step, 0f, 0f);
                    Assert.That(manager.NotifyDynamicObstacleMoved(moverCollider), Is.True, "The moved box was not registered.");
                    obstacleMoves.Add(Pump(manager));
                }
                result.scenarios.Add(Summarize("Registered obstacle move", obstacleMoves));

                // A running field after Goal and obstacle rebuilds, so every spare array exists.
                long after = GC.GetTotalMemory(true);
                result.managedMegabytes = (after - before) / (1024d * 1024d);
                result.bytesPerCell = (after - before) / (double)scale.Cells;

                if (groundPatch != null)
                {
                    // A raised patch of ground appears or goes, so the scan finds a changed ground.
                    var groundChanges = new List<Run>();
                    for (int i = 0; i < Repeats; i++)
                    {
                        groundPatch.SetActive(!groundPatch.activeSelf);
                        Physics.SyncTransforms();
                        manager.NotifyCellsDirty();
                        groundChanges.Add(Pump(manager));
                    }
                    result.scenarios.Add(Summarize("Ground change (NotifyCellsDirty)", groundChanges));
                }

                if (scale.Mode == FlowFieldSpaceMode.Volume3D)
                {
                    // A Goal cleared while its build runs drops that build with
                    // the arrays it took; the build that follows takes new ones.
                    var discards = new List<Run>();
                    for (int i = 0; i < Repeats; i++)
                    {
                        // The moves above ended on goalB; an equal Goal builds nothing.
                        Vector3 goal = i % 2 == 0 ? goalA : goalB;
                        manager.SetGoal(FlowFieldGoalRequest.Position(goal));
                        FlowFieldBuildScheduler.PumpAll(FlowFieldBuildSettings.BudgetMilliseconds);
                        Assert.That(manager.IsRebuilding, Is.True, "No build was running when the Goal was cleared.");
                        manager.SetGoal(FlowFieldGoalRequest.None);
                        manager.SetGoal(FlowFieldGoalRequest.Position(goal));
                        discards.Add(Pump(manager));
                    }
                    result.scenarios.Add(Summarize("Goal cleared during its build, then set", discards));
                }

                MeasureGoalMemory(scale, manager, goalA, goalB, result);
                MeasureAgentTypeMemory(scale, manager, moverCollider, goalA, result);
                if (scale.Mode == FlowFieldSpaceMode.Surface2D)
                    MeasureAgentTypeBuilds(manager, moverCollider, goalA, result);

                var firstBuilds = new List<Run>();
                for (int i = 0; i < FirstBuildRepeats; i++)
                {
                    manager.Release();
                    Start(manager, moverCollider, goalA);
                    firstBuilds.Add(Pump(manager));
                }
                result.scenarios.Insert(0, Summarize("First build", firstBuilds));

                MeasureSamples(scale, manager, result.samples);
                Pump(manager);
                if (scale.Mode == FlowFieldSpaceMode.Surface2D)
                    MeasureSweepRescan(scale, manager, root.transform, result);
                manager.Release();
            }
            finally
            {
                Object.DestroyImmediate(root);
                GC.Collect();
            }
            return result;
        }

        private static void Start(FlowFieldManager manager, Collider mover, Vector3 goal)
        {
            manager.Init();
            Assert.That(manager.RegisterDynamicObstacle(mover), Is.True, "The moving box was not registered.");
            manager.SetGoal(FlowFieldGoalRequest.Position(goal));
        }

        private static void MeasureGoalMemory(Case scale, FlowFieldManager manager, Vector3 goalA, Vector3 goalB, CaseResult result)
        {
            long before = GC.GetTotalMemory(true);
            FlowFieldGoalHandle goal = manager.AddGoal(FlowFieldGoalKind.Shared, FlowFieldGoalRequest.Position(goalB));
            Pump(manager, () => manager.IsGoalReady(goal));
            Assert.That(manager.SetGoal(goal, FlowFieldGoalRequest.Position(goalA)), Is.True, "The added Goal did not move.");
            Pump(manager, () => manager.IsGoalReady(goal));
            long after = GC.GetTotalMemory(true);
            result.goalMegabytes = (after - before) / (1024d * 1024d);
            result.goalBytesPerCell = (after - before) / (double)scale.Cells;
            manager.RemoveGoal(goal);
            Pump(manager);
        }

        // A fresh Init with the Default type alone against a fresh Init with
        // one more type of the Manager's own settings but a wider clearance,
        // so neither holds the spare arrays of a running field; then back to
        // the Default type alone.
        private static void MeasureAgentTypeMemory(Case scale, FlowFieldManager manager, Collider mover, Vector3 goal, CaseResult result)
        {
            manager.Release();
            Start(manager, mover, goal);
            Pump(manager);
            long before = GC.GetTotalMemory(true);
            manager.Release();
            SetAgentType(manager, true);
            Start(manager, mover, goal);
            Assert.That(manager.TryGetAgentType("Wide", out FlowFieldAgentType type), Is.True, "The added agent type is missing.");
            Pump(manager, () => manager.IsAgentTypeReady(type));
            long after = GC.GetTotalMemory(true);
            result.agentTypeMegabytes = (after - before) / (1024d * 1024d);
            result.agentTypeBytesPerCell = (after - before) / (double)scale.Cells;
            manager.Release();
            SetAgentType(manager, false);
            Start(manager, mover, goal);
            Pump(manager);
        }

        private static void SetAgentType(FlowFieldManager manager, bool add) => SetAgentTypes(manager, add ? 1 : 0);

        private static readonly string[] AgentTypeNames = { "Wide", "Wider" };

        private static void SetAgentTypes(FlowFieldManager manager, int count)
        {
            var serialized = new SerializedObject(manager);
            SerializedProperty types = serialized.FindProperty(FlowFieldManager.PropertyNames.AgentTypes);
            types.arraySize = count;
            for (int i = 0; i < count; i++)
            {
                SerializedProperty type = types.GetArrayElementAtIndex(i);
                type.FindPropertyRelative("Name").stringValue = AgentTypeNames[i];
                type.FindPropertyRelative("Clearance").floatValue = 0.5f * (i + 1);
                type.FindPropertyRelative("MaxSlope").floatValue = serialized.FindProperty("_surface.MaxSlope").floatValue;
                type.FindPropertyRelative("MaxStepHeight").floatValue = serialized.FindProperty("_surface.MaxStepHeight").floatValue;
            }
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        // What sharing the ground scan between a Manager's agent types could
        // save: the scan on its own, and first builds with one and two more
        // types, whose sessions each scan the ground in the frame they begin.
        private static void MeasureAgentTypeBuilds(FlowFieldManager manager, Collider mover, Vector3 goal, CaseResult result)
        {
            FlowFieldSurfaceGroundScanSettings settings = manager.CreateSurfaceSignature().Surface;
            var scans = new List<double>();
            for (int i = 0; i < GroundScanRepeats; i++)
            {
                var watch = Stopwatch.StartNew();
                FlowFieldSurfaceGroundScan.ScanAll(in settings);
                scans.Add(watch.Elapsed.TotalMilliseconds);
            }
            result.groundScanMs = Median(scans);

            for (int types = 1; types <= AgentTypeNames.Length; types++)
            {
                var builds = new List<Run>();
                for (int i = 0; i < FirstBuildRepeats; i++)
                {
                    manager.Release();
                    SetAgentTypes(manager, types);
                    Start(manager, mover, goal);
                    builds.Add(Pump(manager, () => AllAgentTypesReady(manager, types)));
                }
                result.scenarios.Add(Summarize($"First build with {types} more agent type(s)", builds));
            }
            manager.Release();
            SetAgentTypes(manager, 0);
            Start(manager, mover, goal);
            Pump(manager);
        }

        // The swept obstacle scan where Collider bounds overlap: long thin
        // boxes turned about Y, each with bounds over most of the grid, as
        // large level meshes have. With the sweep on, every rebuild scans the
        // whole grid against every obstacle Collider.
        private static void MeasureSweepRescan(Case scale, FlowFieldManager manager, Transform root, CaseResult result)
        {
            const int Fences = 8;
            int obstacleLayer = Layer("FlowFieldObstacle");
            for (int i = 0; i < Fences; i++)
            {
                GameObject fence = Box("Fence " + i, root, new Vector3(0f, 1f, 0f), new Vector3(scale.Side * 1.2f, 2f, 0.5f));
                fence.transform.rotation = Quaternion.Euler(0f, 10f + i * 20f, 0f);
                fence.layer = obstacleLayer;
            }
            Physics.SyncTransforms();
            // The same rebuild with the sweep off first, so the difference is the swept scan's.
            MeasureRebuilds(manager, result, $"Rebuild with the sweep off under {Fences} grid-wide Collider bounds");
            var serialized = new SerializedObject(manager);
            serialized.FindProperty(FlowFieldManager.PropertyNames.Obstacles + ".SweepUnregistered").boolValue = true;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            MeasureRebuilds(manager, result, $"Rebuild with the sweep on under {Fences} grid-wide Collider bounds");
        }

        // One rebuild to take the new scene or settings in, then the measured ones.
        private static void MeasureRebuilds(FlowFieldManager manager, CaseResult result, string name)
        {
            manager.RequestRebuild();
            Pump(manager);
            var rebuilds = new List<Run>();
            for (int i = 0; i < Repeats; i++)
            {
                manager.RequestRebuild();
                rebuilds.Add(Pump(manager));
            }
            result.scenarios.Add(Summarize(name, rebuilds));
        }

        private static bool AllAgentTypesReady(FlowFieldManager manager, int types)
        {
            for (int i = 0; i < types; i++)
            {
                if (!manager.TryGetAgentType(AgentTypeNames[i], out FlowFieldAgentType type) || !manager.IsAgentTypeReady(type))
                    return false;
            }
            return true;
        }

        /// <summary>Pumps once per simulated frame until the published field answers every accepted input.</summary>
        private static Run Pump(FlowFieldManager manager, Func<bool> alsoDone = null)
        {
            var run = new Run();
            var wall = Stopwatch.StartNew();
            var frame = new Stopwatch();
            var pump = new Stopwatch();
            while (true)
            {
                Assert.That(wall.Elapsed.TotalSeconds, Is.LessThan(TimeoutSeconds), "The field did not become current: " + manager.State);
                frame.Restart();
                // Every collection counts in generation 0.
                int collections = GC.CollectionCount(0);
                long heap = GC.GetTotalMemory(false);
                pump.Restart();
                FlowFieldBuildScheduler.PumpAll(FlowFieldBuildSettings.BudgetMilliseconds);
                pump.Stop();
                collections = GC.CollectionCount(0) - collections;
                // Heap growth is what the pump allocated only when nothing was collected.
                if (collections == 0)
                    run.AllocatedBytes += Math.Max(0L, GC.GetTotalMemory(false) - heap);
                double milliseconds = pump.Elapsed.TotalMilliseconds;
                run.Frames++;
                run.Collections += collections;
                // A frame lasts 16.7 ms, or longer when the pump alone overruns it.
                run.LatencyMs += Math.Max(FrameMilliseconds, milliseconds);
                run.MainThreadMs += milliseconds;
                if (milliseconds > run.WorstFrameMs)
                {
                    run.WorstFrameMs = milliseconds;
                    run.WorstFrameCollections = collections;
                }
                Assert.That(manager.IsFaulted, Is.False, manager.LastError);
                if (manager.IsReady && !manager.IsRebuilding && (alsoDone == null || alsoDone()))
                    break;
                int rest = (int)(FrameMilliseconds - frame.Elapsed.TotalMilliseconds);
                if (rest > 0)
                    Thread.Sleep(rest);
            }
            return run;
        }

        private static void MeasureSamples(Case scale, FlowFieldManager manager, List<SampleCost> costs)
        {
            var random = new System.Random(3);
            var positions = new Vector3[SampleCount];
            for (int i = 0; i < SampleCount; i++)
                positions[i] = RandomPoint(scale, random);
            for (int i = 0; i < SampleCount / 10; i++)
                manager.TrySample(positions[i], out _);
            var samples = new FlowFieldSample[SampleCount];
            var sampled = new bool[SampleCount];

            int regions = 0;
            foreach (int target in UncertainRegionCounts)
            {
                // Small notices at random places; they stay uncertain until a build publishes.
                for (; regions < target; regions++)
                    manager.NotifyObstacleRegionDirty(new Bounds(RandomPoint(scale, random), Vector3.one));
                int collections = GC.CollectionCount(0);
                long heap = GC.GetTotalMemory(false);
                var watch = Stopwatch.StartNew();
                for (int i = 0; i < SampleCount; i++)
                    manager.TrySample(positions[i], out _);
                watch.Stop();
                var cost = new SampleCost
                {
                    requestedRegions = target,
                    uncertainRegions = manager.Session.Safety.UncertainRegionCount,
                    microsecondsPerCall = watch.Elapsed.TotalMilliseconds * 1000d / SampleCount,
                    heapGrowthBytes = GC.GetTotalMemory(false) - heap,
                    gen0Collections = GC.CollectionCount(0) - collections,
                };
                MeasureBatch(manager.Session, positions, samples, sampled, cost);
                costs.Add(cost);
            }
        }

        // The single read and the batch reads take turns over the same
        // positions, so drift in the machine's speed falls on all three.
        private static void MeasureBatch(
            FlowFieldSession session,
            Vector3[] positions,
            FlowFieldSample[] samples,
            bool[] sampled,
            SampleCost cost)
        {
            const int Rounds = 2;
            double single = 0d, batch = 0d, small = 0d;
            int singleCount = 0, batchCount = 0;
            var watch = new Stopwatch();
            for (int round = 0; round < Rounds; round++)
            {
                singleCount = 0;
                watch.Restart();
                for (int i = 0; i < positions.Length; i++)
                {
                    if (session.TrySample(positions[i], out _))
                        singleCount++;
                }
                single += watch.Elapsed.TotalMilliseconds;

                watch.Restart();
                batchCount = session.TrySampleMany(positions, samples, sampled);
                batch += watch.Elapsed.TotalMilliseconds;

                watch.Restart();
                for (int start = 0; start < positions.Length; start += SmallBatch)
                {
                    int length = Math.Min(SmallBatch, positions.Length - start);
                    session.TrySampleMany(
                        new ReadOnlySpan<Vector3>(positions, start, length),
                        new Span<FlowFieldSample>(samples, start, length),
                        new Span<bool>(sampled, start, length));
                }
                small += watch.Elapsed.TotalMilliseconds;
            }
            Assert.That(batchCount, Is.EqualTo(singleCount), "The batch read sampled other positions than the single reads.");
            double calls = (double)positions.Length * Rounds;
            cost.sessionMicrosecondsPerCall = single * 1000d / calls;
            cost.batchMicrosecondsPerPosition = batch * 1000d / calls;
            cost.smallBatchMicrosecondsPerPosition = small * 1000d / calls;
        }

        private static void CreateScene(Case scale, Transform root, out Transform mover, out GameObject groundPatch)
        {
            int obstacleLayer = Layer("FlowFieldObstacle");
            var random = new System.Random(7);
            float half = scale.Side * 0.5f;
            groundPatch = null;
            if (scale.Mode == FlowFieldSpaceMode.Surface2D)
            {
                int groundLayer = Layer("FlowFieldGround");
                Box("Ground", root, new Vector3(0f, -0.5f, 0f), new Vector3(scale.Side + 4f, 1f, scale.Side + 4f)).layer = groundLayer;
                // Starts off; the ground-change scenario switches it on and off.
                groundPatch = Box("Ground Patch", root, new Vector3(half * 0.5f, 0f, -half * 0.5f), new Vector3(12f, 0.6f, 12f));
                groundPatch.layer = groundLayer;
                groundPatch.SetActive(false);
            }
            for (int i = 0; i < scale.Obstacles; i++)
            {
                float y = scale.Mode == FlowFieldSpaceMode.Surface2D ? 1f : Range(random, 5f, scale.Side - 5f);
                Vector3 position = new Vector3(Range(random, -half + 5f, half - 5f), y, Range(random, -half + 5f, half - 5f));
                Vector3 size = scale.Mode == FlowFieldSpaceMode.Surface2D
                    ? new Vector3(Range(random, 2f, 6f), 2f, Range(random, 2f, 6f))
                    : new Vector3(Range(random, 2f, 8f), Range(random, 2f, 8f), Range(random, 2f, 8f));
                Box("Box " + i, root, position, size).layer = obstacleLayer;
            }
            float moverY = scale.Mode == FlowFieldSpaceMode.Surface2D ? 1f : half;
            GameObject moving = Box("Moving Box", root, new Vector3(0f, moverY, 0f), new Vector3(3f, 2f, 3f));
            moving.layer = obstacleLayer;
            mover = moving.transform;
            Physics.SyncTransforms();
        }

        private static FlowFieldManager CreateManager(Case scale, Transform root)
        {
            var managerObject = new GameObject("FlowFieldManager");
            managerObject.transform.SetParent(root, false);
            managerObject.SetActive(false);
            FlowFieldManager manager = managerObject.AddComponent<FlowFieldManager>();
            var serialized = new SerializedObject(manager);
            float side = scale.Side;
            Bounds bounds = scale.Mode == FlowFieldSpaceMode.Surface2D
                ? new Bounds(Vector3.zero, new Vector3(side, 10f, side))
                : new Bounds(new Vector3(0f, side * 0.5f, 0f), new Vector3(side, side, side));
            serialized.FindProperty(FlowFieldManager.PropertyNames.BakeBoundsLocal).boundsValue = bounds;
            serialized.FindProperty(FlowFieldManager.PropertyNames.CellSize).floatValue = 1f;
            serialized.FindProperty(FlowFieldManager.PropertyNames.GroundLayer).intValue = 1 << Layer("FlowFieldGround");
            serialized.FindProperty(FlowFieldManager.PropertyNames.ObstacleLayer).intValue = 1 << Layer("FlowFieldObstacle");
            serialized.FindProperty(FlowFieldManager.PropertyNames.SpaceMode).intValue = (int)scale.Mode;
            serialized.FindProperty(FlowFieldManager.PropertyNames.BakeMode).intValue = (int)FlowFieldBakeMode.RuntimeDynamic;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            // Awake initializes it; the benchmark starts every build itself.
            managerObject.SetActive(true);
            manager.Release();
            return manager;
        }

        private static Vector3 GoalPosition(Case scale, float corner)
        {
            float offset = corner * (scale.Side * 0.5f - 8f);
            return scale.Mode == FlowFieldSpaceMode.Surface2D
                ? new Vector3(offset, 0f, offset)
                : new Vector3(offset, scale.Side * 0.5f + offset, offset);
        }

        private static Vector3 RandomPoint(Case scale, System.Random random)
        {
            float half = scale.Side * 0.5f - 1f;
            float y = scale.Mode == FlowFieldSpaceMode.Surface2D ? 0.5f : Range(random, 1f, scale.Side - 1f);
            return new Vector3(Range(random, -half, half), y, Range(random, -half, half));
        }

        private static GameObject Box(string name, Transform parent, Vector3 position, Vector3 size)
        {
            var box = new GameObject(name);
            box.transform.SetParent(parent, false);
            box.transform.position = position;
            box.AddComponent<BoxCollider>().size = size;
            return box;
        }

        private static int Layer(string name)
        {
            int layer = LayerMask.NameToLayer(name);
            Assert.That(layer, Is.GreaterThanOrEqualTo(0), $"The project has no {name} layer.");
            return layer;
        }

        private static float Range(System.Random random, float min, float max) => (float)(min + random.NextDouble() * (max - min));

        private static Scenario Summarize(string name, List<Run> runs) => new Scenario
        {
            name = name,
            repeats = runs.Count,
            medianFrames = Median(runs.Select(r => (double)r.Frames)),
            medianLatencyMs = Median(runs.Select(r => r.LatencyMs)),
            medianMainThreadMs = Median(runs.Select(r => r.MainThreadMs)),
            medianWorstFrameMs = Median(runs.Select(r => r.WorstFrameMs)),
            worstFrameMs = runs.Max(r => r.WorstFrameMs),
            collections = runs.Sum(r => r.Collections),
            worstFrameCollections = runs.OrderByDescending(r => r.WorstFrameMs).First().WorstFrameCollections,
            medianAllocatedMegabytes = Median(runs.Select(r => r.AllocatedBytes / (1024d * 1024d))),
        };

        private static double Median(IEnumerable<double> values)
        {
            List<double> sorted = values.OrderBy(v => v).ToList();
            return sorted[sorted.Count / 2];
        }

        private static string Describe(CaseResult result)
        {
            var text = new System.Text.StringBuilder();
            text.Append($"{result.name} ({result.cells:N0} cells, {result.obstacles} boxes): {result.managedMegabytes:F1} MB "
                + $"({result.bytesPerCell:F0} B/cell), +{result.goalMegabytes:F1} MB per Goal, +{result.agentTypeMegabytes:F1} MB per agent type");
            foreach (Scenario scenario in result.scenarios)
                text.Append($"; {scenario.name} {scenario.medianFrames:F0} frames ({scenario.medianLatencyMs:F0} ms), main "
                    + $"{scenario.medianMainThreadMs:F1} ms, worst frame {scenario.worstFrameMs:F1} ms "
                    + $"({scenario.worstFrameCollections} GC; {scenario.collections} GC in all), "
                    + $"{scenario.medianAllocatedMegabytes:F2} MB allocated");
            foreach (SampleCost cost in result.samples)
                text.Append($"; TrySample with {cost.uncertainRegions} regions {cost.microsecondsPerCall:F2} us "
                    + $"({cost.heapGrowthBytes} B allocated), through the session {cost.sessionMicrosecondsPerCall:F2} us, "
                    + $"in one batch {cost.batchMicrosecondsPerPosition:F2} us, in batches of {SmallBatch} "
                    + $"{cost.smallBatchMicrosecondsPerPosition:F2} us");
            if (result.groundScanMs > 0d)
                text.Append($"; ground scan alone {result.groundScanMs:F1} ms");
            return text.ToString();
        }
    }
}
