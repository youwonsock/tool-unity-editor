using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Common.OptimizeTool.PhysicsRecording;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.TestTools;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace Common.OptimizeTool.Tests
{
    /// <summary>
    /// Compares the main-thread cost of simulating a pile of falling Rigidbodies with the cost of playing back the
    /// recording of the same take. The take is recorded with <see cref="PhysicsRecorder"/>; then a fresh pile with the same
    /// layout is stepped with <see cref="Physics.Simulate"/> one fixed step at a time, and the saved Legacy prefab is sampled with
    /// <see cref="Animation.Sample"/> once per 60 fps frame over the same length, each timed with a Stopwatch. Rendering
    /// is not included. Start it from Tools > OptimizeTool > Benchmark > Measure Physics vs Playback; a run of the whole
    /// test assembly reports it as ignored. The summary goes to <see cref="ResultPath"/> and to the Console.
    /// </summary>
    [Category("Benchmark")]
    [Explicit("Measures timings; start it from Tools > OptimizeTool > Benchmark > Measure Physics vs Playback.")]
    internal sealed class PhysicsPlaybackBenchmark
    {
        public const string ResultPath = "Library/OptimizeToolBenchmarks/physics-playback.json";
        private const float TakeSeconds = 4f;
        private const int FrameRate = 60;
        private const int Repeats = 5;
        private const string RequestKey = "Common.OptimizeTool.Tests.PhysicsPlaybackBenchmark.Requested";
        private const float TimeoutSeconds = 60f;
        private static readonly int[] BodyCounts = { 100, 400, 1000 };
        private static readonly string Folder = OptimizeToolTestScene.OutputFolder("Benchmark");

        [Serializable]
        private sealed class Row
        {
            public int bodies, tracks, physicsSteps, keys, playbackFrames;
            public double physicsMsPerFrame, playbackMsPerFrame, physicsToPlaybackRatio;
            public double physicsMsPerStepMax, clipKilobytes;
            public float maxPositionError, maxRotationError;
        }

        [Serializable]
        private sealed class Summary
        {
            public string utc, unityVersion, cpu, conditions;
            public List<Row> rows = new List<Row>();
        }

        [MenuItem("Tools/OptimizeTool/Benchmark/Measure Physics vs Playback")]
        public static void RunFromMenu()
        {
            SessionState.SetFloat(RequestKey, (float)EditorApplication.timeSinceStartup);
            ScriptableObject.CreateInstance<TestRunnerApi>().Execute(new ExecutionSettings(new Filter
            {
                testMode = TestMode.EditMode,
                testNames = new[] { typeof(PhysicsPlaybackBenchmark).FullName + "." + nameof(SimulationVersusRecordedPlayback) },
            }));
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Physics.simulationMode = SimulationMode.FixedUpdate;
            yield return OptimizeToolTestScene.ExitPlayMode();
            OptimizeToolTestScene.DeleteOutput();
        }

        [UnityTest]
        public IEnumerator SimulationVersusRecordedPlayback()
        {
            // A filter by assembly name also selects Explicit tests, so the measurement runs only when the menu asked for
            // it within the last minute; a request whose run never started does not linger.
            float requested = SessionState.GetFloat(RequestKey, -1f);
            SessionState.EraseFloat(RequestKey);
            if (requested < 0f || EditorApplication.timeSinceStartup - requested > 60d)
                Assert.Ignore("Start the measurement from Tools > OptimizeTool > Benchmark > Measure Physics vs Playback.");
            var summary = new Summary
            {
                utc = DateTime.UtcNow.ToString("o"), unityVersion = Application.unityVersion, cpu = SystemInfo.processorType,
                conditions = $"Editor Play Mode; {TakeSeconds} s take of unit cubes dropped in layers of 100 onto a ground box; "
                    + $"fixedDeltaTime {Time.fixedDeltaTime}; physics = Physics.Simulate per fixed step, playback = Animation.Sample "
                    + $"per {FrameRate} fps frame; per-frame cost = total over the take / {FrameRate * TakeSeconds} frames; "
                    + $"median of {Repeats} repeats; default tolerances (5 mm, 0.5 deg), Legacy prefab; no rendering.",
            };
            foreach (int bodies in BodyCounts)
            {
                var row = new Row { bodies = bodies };
                yield return Measure(row);
                summary.rows.Add(row);
                OptimizeToolTestScene.DeleteOutput();
            }
            Directory.CreateDirectory(Path.GetDirectoryName(ResultPath));
            File.WriteAllText(ResultPath, JsonUtility.ToJson(summary, true));
            Debug.Log("Physics vs playback: " + string.Join("; ", summary.rows.Select(r =>
                $"{r.bodies} bodies physics {r.physicsMsPerFrame:F3} ms/frame, playback {r.playbackMsPerFrame:F3} ms/frame "
                + $"({r.physicsToPlaybackRatio:F1}x), {r.keys} keys, {r.clipKilobytes:F0} KB")));
        }

        private static IEnumerator Measure(Row row)
        {
            OptimizeToolTestScene.NewEmptyScene();
            CreateGround();
            Transform pile = CreatePile(row.bodies);
            PhysicsRecorder recorder = CreateRecorder(pile);
            yield return OptimizeToolTestScene.EnterPlayMode();

            recorder.StartRecording(TakeSeconds);
            float deadline = Time.realtimeSinceStartup + TimeoutSeconds;
            while (recorder.IsRecording)
            {
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), "The take did not finish.");
                yield return null;
            }
            PhysicsRecordingResult result = recorder.Result;
            Assert.That(result.Succeeded, Is.True, result.Error?.ToString());
            Object.Destroy(pile.gameObject);
            yield return null;

            int frames = Mathf.RoundToInt(TakeSeconds * FrameRate);
            int steps = result.Metrics.FrameCount - 1;
            var physicsTotals = new List<double>();
            var playbackTotals = new List<double>();
            double worstStep = 0d;
            for (int repeat = 0; repeat < Repeats; repeat++)
            {
                physicsTotals.Add(SimulateFreshPile(row.bodies, steps, out double worst));
                worstStep = Math.Max(worstStep, worst);
                yield return null;
                playbackTotals.Add(SamplePlayback(result.Prefab, result.Clip, frames));
                yield return null;
            }

            row.tracks = result.Metrics.TrackCount;
            row.physicsSteps = steps;
            row.keys = result.Metrics.KeyCount;
            row.playbackFrames = frames;
            row.physicsMsPerFrame = Median(physicsTotals) / frames;
            row.playbackMsPerFrame = Median(playbackTotals) / frames;
            row.physicsToPlaybackRatio = row.physicsMsPerFrame / Math.Max(row.playbackMsPerFrame, 1e-6);
            row.physicsMsPerStepMax = worstStep;
            row.clipKilobytes = Profiler.GetRuntimeMemorySizeLong(result.Clip) / 1024d;
            row.maxPositionError = result.Metrics.MaxPositionError;
            row.maxRotationError = result.Metrics.MaxRotationError;
            yield return OptimizeToolTestScene.ExitPlayMode();
        }

        /// <summary>Steps a new copy of the pile from the same start, one fixed step per call. Returns the total ms.</summary>
        private static double SimulateFreshPile(int bodies, int steps, out double worstStep)
        {
            Transform pile = CreatePile(bodies);
            SimulationMode previous = Physics.simulationMode;
            Physics.simulationMode = SimulationMode.Script;
            var watch = new Stopwatch();
            worstStep = 0d;
            try
            {
                for (int step = 0; step < steps; step++)
                {
                    long before = watch.ElapsedTicks;
                    watch.Start();
                    Physics.Simulate(Time.fixedDeltaTime);
                    watch.Stop();
                    worstStep = Math.Max(worstStep, (watch.ElapsedTicks - before) * 1000d / Stopwatch.Frequency);
                }
            }
            finally
            {
                Physics.simulationMode = previous;
                Object.DestroyImmediate(pile.gameObject);
            }
            return watch.Elapsed.TotalMilliseconds;
        }

        /// <summary>Samples the saved prefab once per frame over the take. Returns the total ms.</summary>
        private static double SamplePlayback(GameObject prefab, AnimationClip clip, int frames)
        {
            GameObject playback = Object.Instantiate(prefab);
            try
            {
                var animation = playback.GetComponent<Animation>();
                AnimationState state = animation[clip.name];
                Assert.That(state, Is.Not.Null, "The saved prefab does not hold its clip.");
                state.enabled = true;
                state.weight = 1f;
                var watch = new Stopwatch();
                for (int frame = 0; frame < frames; frame++)
                {
                    state.time = frame / (float)FrameRate;
                    watch.Start();
                    animation.Sample();
                    watch.Stop();
                }
                return watch.Elapsed.TotalMilliseconds;
            }
            finally { Object.DestroyImmediate(playback); }
        }

        private static void CreateGround()
        {
            GameObject ground = OptimizeToolTestScene.Cube("Ground", new Vector3(0f, -0.5f, 0f));
            ground.transform.localScale = new Vector3(40f, 1f, 40f);
        }

        /// <summary>Unit cubes in layers of 10 x 10, each layer higher and turned a little, so they fall and pile up.</summary>
        private static Transform CreatePile(int bodies)
        {
            var pile = new GameObject("Pile").transform;
            for (int i = 0; i < bodies; i++)
            {
                int layer = i / 100, x = i % 10, z = i / 10 % 10;
                GameObject cube = OptimizeToolTestScene.Cube($"Body {i}",
                    new Vector3((x - 4.5f) * 1.15f + layer * 0.3f, 1f + layer * 1.6f, (z - 4.5f) * 1.15f), pile);
                cube.transform.localRotation = Quaternion.Euler(layer * 17f, i * 7f % 90f, layer * 11f);
                cube.AddComponent<Rigidbody>();
            }
            return pile;
        }

        private static PhysicsRecorder CreateRecorder(Transform pile)
        {
            var recorder = new GameObject("Recorder").AddComponent<PhysicsRecorder>();
            OptimizeToolTestScene.Set(recorder, s =>
            {
                s.FindProperty("_root").objectReferenceValue = pile;
                s.FindProperty("_savePath").stringValue = Folder;
                s.FindProperty("_clipName").stringValue = "Pile";
            });
            return recorder;
        }

        private static double Median(List<double> values)
        {
            var sorted = values.OrderBy(v => v).ToList();
            return sorted[sorted.Count / 2];
        }
    }
}
