using System.Collections;
using System.Text.RegularExpressions;
using Common.OptimizeTool.PhysicsRecording;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Common.OptimizeTool.Tests
{
    /// <summary>Real takes in Play Mode: a falling body saved as clip, prefab and reference, and the failure paths.</summary>
    [Category("Physics")]
    internal sealed class PhysicsRecorderTests
    {
        private const float TimeoutSeconds = 30f;
        private static readonly string Folder = OptimizeToolTestScene.OutputFolder("Recorder");
        private PhysicsRecorder _recorder;
        private Transform _root;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            OptimizeToolTestScene.NewEmptyScene();
            GameObject ground = OptimizeToolTestScene.Cube("Ground", new Vector3(0f, -0.5f, 0f));
            ground.transform.localScale = new Vector3(10f, 1f, 10f);
            _root = new GameObject("Take").transform;
            GameObject body = OptimizeToolTestScene.Cube("Body", new Vector3(0f, 1.5f, 0f), _root);
            body.transform.rotation = Quaternion.Euler(20f, 30f, 10f);
            body.AddComponent<Rigidbody>();
            _recorder = new GameObject("Recorder").AddComponent<PhysicsRecorder>();
            OptimizeToolTestScene.Set(_recorder, s =>
            {
                s.FindProperty("_root").objectReferenceValue = _root;
                s.FindProperty("_savePath").stringValue = Folder;
                s.FindProperty("_clipName").stringValue = "Take";
                s.FindProperty("_saveReference").boolValue = true;
            });
            yield return OptimizeToolTestScene.EnterPlayMode();
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            yield return OptimizeToolTestScene.ExitPlayMode();
            OptimizeToolTestScene.DeleteOutput();
        }

        [UnityTest]
        public IEnumerator TakeIsSavedAsAPhysicsFreePrefabWithinTheTolerances()
        {
            _recorder.StartRecording(1f);
            yield return WaitWhileRecording();

            PhysicsRecordingResult result = _recorder.Result;
            Assert.That(result.Succeeded, Is.True, result.Error?.ToString());
            Assert.That(result.StopReason, Is.EqualTo(PhysicsRecordingStopReason.DurationReached));
            Assert.That(result.Duration, Is.EqualTo(1f).Within(1e-4f), "The take ends exactly at the requested duration.");
            Assert.That(result.Metrics.MaxPositionError, Is.LessThanOrEqualTo(0.005f));
            Assert.That(result.Metrics.MaxRotationError, Is.LessThanOrEqualTo(0.5f));
            Assert.That(result.Metrics.KeyCount, Is.LessThan(result.Metrics.FrameCount), "Keys were reduced.");
            Assert.That(result.Prefab.GetComponentsInChildren<Rigidbody>(true), Is.Empty);
            Assert.That(result.Prefab.GetComponentsInChildren<Collider>(true), Is.Empty);
            Assert.That(result.Prefab.GetComponent<Animation>().clip, Is.EqualTo(result.Clip));
            Assert.DoesNotThrow(() => result.Reference.Validate(result.Clip));
            Assert.That(result.Reference.ObservationCount, Is.EqualTo(result.Metrics.FrameCount));
            AssertSavedClipPlaysTheReference(result);

            yield return OptimizeToolTestScene.ExitPlayMode();
            Assert.That(AssetDatabase.LoadAssetAtPath<GameObject>(Folder + "/Take.prefab"), Is.Not.Null,
                "The saved assets outlive Play Mode.");
        }

        [UnityTest]
        public IEnumerator StopBeforeTheFirstPhysicsStepFailsWithoutWritingAssets()
        {
            LogAssert.Expect(LogType.Exception, new Regex("No physics step was recorded"));
            _recorder.StartRecording(1f);

            PhysicsRecordingResult result = _recorder.StopRecording();

            Assert.That(result.Succeeded, Is.False);
            Assert.That(result.Error.Message, Does.Contain("No physics step was recorded"));
            Assert.That(AssetDatabase.IsValidFolder(Folder), Is.False);
            yield return null;
        }

        [UnityTest]
        public IEnumerator BodySpawnedDuringTheTakeIsHiddenUntilItAppears()
        {
            const float duration = 1.5f;
            _recorder.StartRecording(duration);
            yield return WaitForTakeTime(0.3d);
            // A slow Editor frame can carry fixed time well past 0.3 s, so the checks use the time it really spawned.
            Assert.That(_recorder.TryGetTakeStartTime(out double start), Is.True);
            float spawned = (float)(Time.fixedTimeAsDouble - start);
            OptimizeToolTestScene.Cube("Spawned", new Vector3(1.5f, 2f, 0f), _root).AddComponent<Rigidbody>();
            float shown = spawned + 2f * Time.fixedDeltaTime;
            if (shown >= duration) Assert.Inconclusive($"The Editor was too slow: the body spawned at {spawned:F2} s.");
            yield return WaitWhileRecording();

            PhysicsRecordingResult result = _recorder.Result;
            Assert.That(result.Succeeded, Is.True, result.Error?.ToString());
            Assert.That(result.Metrics.TrackCount, Is.EqualTo(3), "Root, Body and the spawned body.");
            AnimationCurve active = AnimationUtility.GetEditorCurve(result.Clip,
                EditorCurveBinding.FloatCurve("Spawned", typeof(GameObject), "m_IsActive"));
            Assert.That(active.Evaluate(spawned * 0.5f), Is.EqualTo(0f), "Hidden before it appeared.");
            Assert.That(active.Evaluate(shown), Is.EqualTo(1f), "Shown from the step it appeared.");
            Assert.That(result.Prefab.transform.Find("Spawned").gameObject.activeSelf, Is.False,
                "The saved prefab starts as the take started.");
        }

        [UnityTest]
        public IEnumerator DisablingTheRecorderSavesTheTakeSoFar()
        {
            _recorder.StartRecording(10f);
            yield return WaitForTakeTime(0.2d);

            _recorder.enabled = false;

            PhysicsRecordingResult result = _recorder.Result;
            Assert.That(_recorder.IsRecording, Is.False);
            Assert.That(result.Succeeded, Is.True, result.Error?.ToString());
            Assert.That(result.StopReason, Is.EqualTo(PhysicsRecordingStopReason.Disabled));
            Assert.That(result.Duration, Is.GreaterThan(0f).And.LessThan(10f));
            Assert.That(result.Prefab, Is.Not.Null);
            Assert.DoesNotThrow(() => result.Reference.Validate(result.Clip));
        }

        [UnityTest]
        public IEnumerator CancelWritesNothingAndTheNextTakeStillSaves()
        {
            _recorder.StartRecording(10f);
            yield return WaitForTakeTime(0.1d);

            _recorder.CancelRecording();

            Assert.That(_recorder.IsRecording, Is.False);
            Assert.That(_recorder.Result, Is.Null);
            Assert.That(AssetDatabase.IsValidFolder(Folder), Is.False);

            _recorder.StartRecording(0.2f);
            yield return WaitWhileRecording();
            Assert.That(_recorder.Result.Succeeded, Is.True, _recorder.Result.Error?.ToString());
        }

        [UnityTest]
        public IEnumerator InvalidStartIsRefusedAndLeavesTheRecorderIdle()
        {
            Assert.Throws<System.ArgumentOutOfRangeException>(() => _recorder.StartRecording(0f));
            Assert.Throws<System.ArgumentOutOfRangeException>(() => _recorder.StartRecording(float.NaN));
            Assert.That(() => _recorder.StartRecording(1f, "Bad:Name"), Throws.ArgumentException);
            Assert.That(() => _recorder.StopRecording(), Throws.InvalidOperationException);
            Assert.That(() => _recorder.CancelRecording(), Throws.InvalidOperationException);

            _recorder.StartRecording(10f);
            Assert.That(() => _recorder.StartRecording(1f), Throws.InvalidOperationException.With.Message.Contains("already recording"));
            _recorder.CancelRecording();

            Object.DestroyImmediate(_root.GetComponentInChildren<Rigidbody>());
            Assert.That(() => _recorder.StartRecording(1f), Throws.InvalidOperationException.With.Message.Contains("Rigidbody"));
            Assert.That(_recorder.IsRecording, Is.False);
            yield return null;
        }

        [UnityTest]
        public IEnumerator OverwriteKeepsTheGuidsAndRemovesTheEarlierReference()
        {
            string clipPath = Folder + "/Take.anim", prefabPath = Folder + "/Take.prefab", referencePath = Folder + "/Take.reference.asset";
            _recorder.StartRecording(0.2f);
            yield return WaitWhileRecording();
            Assert.That(_recorder.Result.Succeeded, Is.True, _recorder.Result.Error?.ToString());
            string clipGuid = AssetDatabase.AssetPathToGUID(clipPath), prefabGuid = AssetDatabase.AssetPathToGUID(prefabPath);
            Assert.That(System.IO.File.Exists(referencePath), Is.True);

            Assert.That(() => _recorder.StartRecording(0.2f), Throws.InvalidOperationException.With.Message.Contains("already exists"));

            // Without Save Reference the earlier reference would audit the new clip against the old take.
            OptimizeToolTestScene.Set(_recorder, s =>
            {
                s.FindProperty("_overwriteExistingAssets").boolValue = true;
                s.FindProperty("_saveReference").boolValue = false;
            });
            _recorder.StartRecording(0.3f);
            yield return WaitWhileRecording();

            PhysicsRecordingResult result = _recorder.Result;
            Assert.That(result.Succeeded, Is.True, result.Error?.ToString());
            Assert.That(result.Duration, Is.EqualTo(0.3f).Within(1e-4f));
            Assert.That(result.Reference, Is.Null);
            Assert.That(AssetDatabase.AssetPathToGUID(clipPath), Is.EqualTo(clipGuid));
            Assert.That(AssetDatabase.AssetPathToGUID(prefabPath), Is.EqualTo(prefabGuid));
            Assert.That(System.IO.File.Exists(referencePath), Is.False);
            Assert.That(result.Prefab.GetComponent<Animation>().clip.length, Is.EqualTo(0.3f).Within(1e-4f),
                "The prefab plays the new take.");
        }

        [UnityTest]
        public IEnumerator GenericTakeSavesOnlyAClipAndKeepsALegacyPrefabOfThatName()
        {
            _recorder.StartRecording(0.2f);
            yield return WaitWhileRecording();
            Assert.That(_recorder.Result.Succeeded, Is.True, _recorder.Result.Error?.ToString());
            OptimizeToolTestScene.Set(_recorder, s =>
            {
                s.FindProperty("_clipFormat").enumValueIndex = (int)PhysicsClipFormat.Generic;
                s.FindProperty("_overwriteExistingAssets").boolValue = true;
            });

            // Overwriting Take.anim with a Generic clip would break Take.prefab, which plays it as Legacy.
            Assert.That(() => _recorder.StartRecording(0.2f), Throws.InvalidOperationException.With.Message.Contains("Legacy recording prefab"));
            Assert.That(_recorder.IsRecording, Is.False);

            _recorder.StartRecording(0.2f, "GenericTake");
            yield return WaitWhileRecording();

            PhysicsRecordingResult result = _recorder.Result;
            Assert.That(result.Succeeded, Is.True, result.Error?.ToString());
            Assert.That(result.Clip.legacy, Is.False);
            Assert.That(result.Prefab, Is.Null);
            Assert.That(System.IO.File.Exists(Folder + "/GenericTake.prefab"), Is.False);
            Assert.DoesNotThrow(() => result.Reference.Validate(result.Clip));
        }

        /// <summary>
        /// Plays the saved clip asset on a copy of the saved prefab and compares every track with the unreduced
        /// observations at every recorded step.
        /// </summary>
        private static void AssertSavedClipPlaysTheReference(PhysicsRecordingResult result)
        {
            PhysicsRecordingReference reference = result.Reference;
            GameObject playback = Object.Instantiate(result.Prefab);
            try
            {
                var tracks = new Transform[reference.TrackCount];
                for (int track = 0; track < tracks.Length; track++)
                {
                    string path = reference.Path(track);
                    tracks[track] = path.Length == 0 ? playback.transform : playback.transform.Find(path);
                    Assert.That(tracks[track], Is.Not.Null, $"The prefab has no '{path}'.");
                }
                for (int observation = 0; observation < reference.ObservationCount; observation++)
                {
                    result.Clip.SampleAnimation(playback, reference.TimeAt(observation));
                    for (int track = 0; track < tracks.Length; track++)
                    {
                        // The unmoving root has no curves and stays where the copy was placed.
                        if (reference.Path(track).Length == 0) continue;
                        Pose observed = reference.Observation(track, observation);
                        Assert.That(Vector3.Distance(tracks[track].localPosition, observed.position),
                            Is.LessThanOrEqualTo(0.005f + 1e-4f), $"Position of '{reference.Path(track)}' at step {observation}");
                        Assert.That(PhysicsPoseMath.RotationDifference(tracks[track].localRotation, observed.rotation),
                            Is.LessThanOrEqualTo(0.5f + 0.01f), $"Rotation of '{reference.Path(track)}' at step {observation}");
                    }
                }
            }
            finally { Object.DestroyImmediate(playback); }
        }

        /// <summary>Waits until the take's clock, which starts at its first physics step, has reached <paramref name="seconds"/>.</summary>
        private IEnumerator WaitForTakeTime(double seconds)
        {
            float deadline = Time.realtimeSinceStartup + TimeoutSeconds;
            while (!_recorder.TryGetTakeStartTime(out double start) || Time.fixedTimeAsDouble - start < seconds)
            {
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), "The take did not advance.");
                yield return null;
            }
        }

        private IEnumerator WaitWhileRecording()
        {
            float deadline = Time.realtimeSinceStartup + TimeoutSeconds;
            while (_recorder.IsRecording)
            {
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), "The take did not finish.");
                yield return null;
            }
        }
    }
}
