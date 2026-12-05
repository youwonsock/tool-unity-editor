using System;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Profiling;

namespace Common.TransformPath.Tests
{
    /// <summary>
    /// How many managed allocations a Rebuild and a frame make. A Rebuild that
    /// changes nothing and a frame of moving followers must make none. Each test
    /// logs its counts; run them with the class name as the runner's filter to read them.
    /// Sizes are not reported: Unity's Mono does not count allocated bytes per
    /// thread, and the heap grows in blocks that say little about one call.
    /// </summary>
    public sealed class PathAllocationTests : PathDriverTestBase
    {
        private const int REPEATS = 16;
        private const int BATCHES = 3;

        // The profiler's own counter, as the test framework's AllocatingGCMemory constraint reads it.
        private static int CountAllocations(Action action)
        {
            Recorder recorder = Recorder.Get("GC.Alloc");
            // Disabling flushes what the recorder caught so far, itself included.
            recorder.enabled = false;
            recorder.FilterToCurrentThread();
            recorder.enabled = true;
            try
            {
                action();
            }
            finally
            {
                recorder.enabled = false;
                recorder.CollectFromAllThreads();
            }
            return recorder.sampleBlockCount;
        }

        // The allocations of REPEATS calls together, in the quietest of a few batches.
        // What the code allocates on every call shows in every batch. What happens once
        // does not: a buffer growing, a path run for the first time, or an allocation
        // that only fell into the counter's window. A queue's frame showed one of those
        // in some runs and none in others; the action also runs once before any batch.
        private static int Measure(string name, Action action)
        {
            action();
            Action batch = () =>
            {
                for (int i = 0; i < REPEATS; i++)
                    action();
            };
            int quietest = int.MaxValue;
            int noisiest = 0;
            for (int i = 0; i < BATCHES; i++)
            {
                int count = CountAllocations(batch);
                quietest = Mathf.Min(quietest, count);
                noisiest = Mathf.Max(noisiest, count);
            }
            Debug.Log($"ALLOC {name}: {quietest / (float)REPEATS:0.##} allocations per call"
                + (noisiest != quietest ? $" (one batch counted {noisiest} in {REPEATS} calls)" : string.Empty));
            return quietest;
        }

        private PathData Spline()
        {
            PathData path = _scene.CreatePath(PathMovementSettings.Speed(2f), EPathCurveType.SplineInterpolatingCentripetal,
                Vector3.zero, new Vector3(4f, 0f, 3f), new Vector3(9f, 0f, -2f), new Vector3(15f, 0f, 4f), new Vector3(20f, 0f, 0f));
            path.SegmentCount = 500;
            return path;
        }

        private PathEventSettingSO EventWithEverything(string name)
        {
            PathEventSettingSO delayed = _scene.CreateEvent(name + " later");
            delayed.Lifecycle = EPathEventLifecycle.Resume;
            PathEventSettingSO setting = _scene.CreateEvent(name);
            setting.Lifecycle = EPathEventLifecycle.Pause;
            setting.UseSpeedChange = true;
            setting.SpeedTarget = 3f;
            setting.SpeedBlendTime = 0.5f;
            setting.DelayedEvents.Add(new PathEventSettingSO.DelayedEventEntry { Delay = 1f, EventSetting = delayed });
            return setting;
        }

        private TestCircleShape Circle()
        {
            var host = new GameObject("Shape");
            _objects.Add(host);
            TestCircleShape shape = host.AddComponent<TestCircleShape>();
            shape.Rebuild();
            return shape;
        }

        [Test]
        public void TheProbe_SeesAnAllocation()
        {
            byte[] kept = null;
            int count = Measure("probe check (1 KiB array)", () => kept = new byte[1024]);

            GC.KeepAlive(kept);
            Assert.GreaterOrEqual(count, REPEATS);
        }

        [Test]
        public void Rebuild_WithNothingChanged()
        {
            PathData line = Line(10f, 2f);
            Assert.AreEqual(0, Measure("PathData Linear, 200 samples: Rebuild, nothing changed", line.Rebuild), "PathData Linear, 200 samples: Rebuild, nothing changed");

            PathData spline = Spline();
            Assert.AreEqual(0, Measure("PathData Catmull-Rom, 500 samples: Rebuild, nothing changed", spline.Rebuild), "PathData Catmull-Rom, 500 samples: Rebuild, nothing changed");

            PathData timed = _scene.CreatePath(PathMovementSettings.Time(4f, AnimationCurve.EaseInOut(0f, 0f, 1f, 1f)),
                EPathCurveType.Linear, Vector3.zero, new Vector3(10f, 0f, 0f));
            Assert.AreEqual(0, Measure("PathData TimeBased with a curve: Rebuild, nothing changed", timed.Rebuild), "PathData TimeBased with a curve: Rebuild, nothing changed");

            PathData withEvents = Line(10f, 2f);
            _scene.SetEvents(withEvents, (0.2f, EventWithEverything("first")), (0.6f, EventWithEverything("second")));
            Assert.AreEqual(0, Measure("PathData with 2 events: Rebuild, nothing changed", withEvents.Rebuild), "PathData with 2 events: Rebuild, nothing changed");

            PathData first = Line(10f, 2f);
            PathData second = _scene.CreatePath(PathMovementSettings.Speed(2f), EPathCurveType.Linear,
                new Vector3(10f, 0f, 0f), new Vector3(10f, 0f, 10f));
            MultiPathData sequence = _scene.CreateSequence();
            sequence.SetSegments(new[] { new PathSegmentAuthoring(first), new PathSegmentAuthoring(second) });
            Assert.AreEqual(0, Measure("MultiPathData, 2 segments: Rebuild, nothing changed", sequence.Rebuild), "MultiPathData, 2 segments: Rebuild, nothing changed");

            TestCircleShape shape = Circle();
            Assert.AreEqual(0, Measure("Shape: Rebuild, nothing changed", shape.Rebuild), "Shape: Rebuild, nothing changed");
        }

        [Test]
        public void Rebuild_WithOnlyTheGeometryChanged()
        {
            PathData line = Line(10f, 2f);
            Transform lineEnd = line.transform.GetChild(1);
            // What a changed geometry has to make: the samples, their distances and the polyline.
            Assert.LessOrEqual(Measure("PathData Linear, 200 samples: Rebuild, geometry changed", () =>
            {
                lineEnd.position += Vector3.forward;
                line.Rebuild();
            }), 3 * REPEATS);

            PathData spline = Spline();
            Transform splineEnd = spline.transform.GetChild(4);
            Assert.LessOrEqual(Measure("PathData Catmull-Rom, 500 samples: Rebuild, geometry changed", () =>
            {
                splineEnd.position += Vector3.forward;
                spline.Rebuild();
            }), 3 * REPEATS);

            PathData first = Line(10f, 2f);
            PathData second = _scene.CreatePath(PathMovementSettings.Speed(2f), EPathCurveType.Linear,
                new Vector3(10f, 0f, 0f), new Vector3(10f, 0f, 10f));
            MultiPathData sequence = _scene.CreateSequence();
            sequence.SetSegments(new[] { new PathSegmentAuthoring(first), new PathSegmentAuthoring(second) });
            Transform secondEnd = second.transform.GetChild(1);
            // The path's three, the listener list read when it tells the sequence, the sequence's
            // two arrays, and in Edit Mode the list of paths that never woke.
            Assert.LessOrEqual(Measure("MultiPathData, 2 segments: one path's geometry changed (both rebuild)", () =>
            {
                secondEnd.position += Vector3.forward;
                second.Rebuild();
            }), 9 * REPEATS);

            TestCircleShape shape = Circle();
            Assert.AreEqual(0, Measure("Shape: Rebuild, geometry changed", () =>
            {
                shape.transform.position += Vector3.forward;
                shape.Rebuild();
            }));
        }

        [Test]
        public void Frame_OfMovingFollowers()
        {
            PathData path = Line(100000f, 1f);
            PathFollower follower = CreateFollower();
            follower.Play(PathPlaybackRequest.Single(path));
            Assert.AreEqual(0, Measure("1 follower on a path: one frame", () => Frames(1)), "1 follower on a path: one frame");

            Transform end = path.transform.GetChild(1);
            // The path's three and the follower's new route: the route, its segment and its starts.
            Assert.LessOrEqual(Measure("1 follower on a path that changes every frame: Rebuild and one frame", () =>
            {
                end.position += Vector3.forward;
                path.Rebuild();
                Frames(1);
            }), 6 * REPEATS);
        }

        [Test]
        public void Frame_OfAQueue()
        {
            PathData path = Line(100000f, 1f);
            QueuedPathManager manager = CreateManager(path);
            for (int i = 0; i < 3; i++)
                CreateMember().StartQueuedPlayback(manager, PathPlaybackRequest.Single(path).StartingAt(0.3f - 0.1f * i));
            Frames(30);

            Assert.AreEqual(0, Measure("Queue of 3 members: one frame", () => Frames(1)), "Queue of 3 members: one frame");
        }
    }
}
