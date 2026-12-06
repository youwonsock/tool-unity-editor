using System;
using System.Collections.Generic;
using System.Linq;
using Common.OptimizeTool.PhysicsRecording;
using Common.OptimizeTool.PhysicsRecording.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Common.OptimizeTool.Tests
{
    /// <summary>
    /// Key reduction and clip building from a take, without Play Mode. The strongest check samples the saved clip with
    /// Unity's own playback and compares every recorded step with the observation.
    /// </summary>
    [Category("Physics")]
    internal sealed class PhysicsClipBuilderTests
    {
        private const float Step = 0.02f;
        private static readonly string[] Paths = { "", "Body", "Prop" };
        private GameObject _root;
        private Transform[] _tracks;
        private readonly List<Object> _owned = new List<Object>();

        [SetUp]
        public void SetUp()
        {
            OptimizeToolTestScene.NewEmptyScene();
            _root = new GameObject("Take");
            var body = new GameObject("Body").transform;
            var prop = new GameObject("Prop").transform;
            body.SetParent(_root.transform, false);
            prop.SetParent(_root.transform, false);
            prop.localPosition = new Vector3(0f, 0f, 3f);
            _tracks = new[] { _root.transform, body, prop };
        }

        [TearDown]
        public void TearDown()
        {
            foreach (Object owned in _owned) if (owned != null) Object.DestroyImmediate(owned);
            _owned.Clear();
        }

        [Test]
        public void ReducedClipPlaysEveryRecordedStepWithinTheTolerances()
        {
            const float position = 0.005f, rotation = 0.5f;
            PhysicsTake take = Record(250, NoisyFlight);

            PhysicsClip built = Build(take, position, rotation);

            Assert.That(built.Metrics.MaxPositionError, Is.LessThanOrEqualTo(position));
            Assert.That(built.Metrics.MaxRotationError, Is.LessThanOrEqualTo(rotation));
            Assert.That(built.Metrics.KeyCount, Is.LessThan(take.FrameCount), "Fewer keys than recorded steps.");
            GameObject playback = Own(Object.Instantiate(_root));
            // Every animated track: the moving Body and the unmoving Prop, which keeps curves without omission.
            for (int track = 1; track < Paths.Length; track++)
            {
                Transform played = playback.transform.Find(Paths[track]);
                for (int frame = 0; frame < take.FrameCount; frame++)
                {
                    built.Clip.SampleAnimation(playback, take.TimeAt(frame));
                    Pose observed = take.PoseAt(track, frame);
                    Assert.That(Vector3.Distance(played.localPosition, observed.position), Is.LessThanOrEqualTo(position + 1e-4f),
                        $"Position of {Paths[track]} at step {frame}");
                    Assert.That(PhysicsPoseMath.RotationDifference(played.localRotation, observed.rotation),
                        Is.LessThanOrEqualTo(rotation + 0.01f), $"Rotation of {Paths[track]} at step {frame}");
                }
            }
        }

        [Test]
        public void ZeroTolerancesKeepEveryRecordedStep()
        {
            PhysicsTake take = Record(60, NoisyFlight);

            PhysicsClip built = Build(take, 0f, 0f);

            // Body and Prop keep every step; the unmoving root has no curves.
            Assert.That(built.Metrics.KeyCount, Is.EqualTo(take.FrameCount * 2));
            Assert.That(built.Metrics.MaxPositionError, Is.Zero);
            Assert.That(built.Metrics.MaxRotationError, Is.Zero);
        }

        [Test]
        public void StillTracksLoseTheirCurvesOnlyWhenAsked()
        {
            PhysicsTake take = Record(60, NoisyFlight);

            string[] kept = AnimatedPaths(Build(take, 0.005f, 0.5f).Clip);
            PhysicsClip omitting = Build(take, 0.005f, 0.5f, omitStillTracks: true);

            Assert.That(kept, Is.EquivalentTo(new[] { "Body", "Prop" }), "An unmoving root never gets curves.");
            Assert.That(AnimatedPaths(omitting.Clip), Is.EquivalentTo(new[] { "Body" }));
            Assert.That(omitting.Omitted, Is.EqualTo(new[] { true, false, true }));
            Assert.That(omitting.Metrics.OmittedTrackCount, Is.EqualTo(2));
        }

        [Test]
        public void TurningAnObjectOffAndOnBecomesASteppedActiveCurve()
        {
            PhysicsTake take = Record(150, (frame, time) =>
            {
                NoisyFlight(frame, time);
                _tracks[1].gameObject.SetActive(frame < 50 || frame >= 100);
            });

            AnimationClip clip = Build(take, 0.005f, 0.5f).Clip;

            AnimationCurve active = AnimationUtility.GetEditorCurve(clip,
                EditorCurveBinding.FloatCurve("Body", typeof(GameObject), "m_IsActive"));
            Assert.That(active, Is.Not.Null);
            Assert.That(active.Evaluate(40 * Step), Is.EqualTo(1f));
            Assert.That(active.Evaluate(75 * Step), Is.EqualTo(0f));
            Assert.That(active.Evaluate(120 * Step), Is.EqualTo(1f));
            Assert.That(AnimationUtility.GetEditorCurve(clip, EditorCurveBinding.FloatCurve("Prop", typeof(GameObject), "m_IsActive")),
                Is.Null, "A track active for the whole take gets no active curve.");
        }

        [Test]
        public void LastStepPastTheDurationIsInterpolatedToIt()
        {
            PhysicsTake take = Record(6, (frame, time) => _tracks[1].localPosition = new Vector3(time * 10f, 0f, 0f));

            take.Finish(0.09f, Step * 0.01f);

            Assert.That(take.FrameCount, Is.EqualTo(6));
            Assert.That(take.Duration, Is.EqualTo(0.09f));
            Assert.That(take.PoseAt(1, 5).position.x, Is.EqualTo(0.9f).Within(1e-5f));
        }

        [Test]
        public void StepAHairBeforeTheDurationBecomesTheLastFrame()
        {
            PhysicsTake take = Record(6, (frame, time) => _tracks[1].localPosition = new Vector3(time * 10f, 0f, 0f));

            take.Finish(0.08f + Step * 0.005f, Step * 0.01f);

            Assert.That(take.FrameCount, Is.EqualTo(5), "The step past the end is dropped.");
            Assert.That(take.Duration, Is.EqualTo(0.08f + Step * 0.005f));
        }

        [Test]
        public void SampleIntervalRecordsOnlyDueSteps()
        {
            var take = new PhysicsTake(Paths);
            Assert.That(take.IsDue(0f, 0.05f, 0.0002f), Is.True, "The first step is always recorded.");
            take.Capture(0f, _tracks);

            Assert.That(take.IsDue(0.02f, 0.05f, 0.0002f), Is.False);
            Assert.That(take.IsDue(0.0499f, 0.05f, 0.0002f), Is.True, "Within the tolerance of the interval.");
        }

        [Test]
        public void HeldStepIsRecordedOnlyWhenTheTakeEndsOnIt()
        {
            var take = new PhysicsTake(Paths);
            take.Capture(0f, _tracks);
            _tracks[1].localPosition = Vector3.right;
            take.Hold(Step, _tracks);
            _tracks[1].localPosition = Vector3.right * 2f;
            take.Hold(2f * Step, _tracks);
            Assert.That(take.FrameCount, Is.EqualTo(1), "A held step is not a frame yet.");

            take.CommitHeld();
            take.CommitHeld();

            Assert.That(take.FrameCount, Is.EqualTo(2), "Only the last held step, and only once.");
            Assert.That(take.Duration, Is.EqualTo(2f * Step));
            Assert.That(take.PoseAt(1, 1).position, Is.EqualTo(Vector3.right * 2f));
        }

        [Test]
        public void GenericFormatBuildsAClipForAnAnimator()
        {
            PhysicsTake take = Record(30, NoisyFlight);
            var settings = new PhysicsTakeSettings("Assets/Unused", "Take", false, false, 0.005f, 0.5f, 0f, false,
                PhysicsClipFormat.Generic);

            PhysicsClip built = PhysicsClipBuilder.Build(take, settings);
            _owned.Add(built.Clip);

            Assert.That(built.Clip.legacy, Is.False);
            Assert.That(built.Clip.length, Is.EqualTo(take.Duration).Within(1e-5f));
        }

        private PhysicsTake Record(int frames, Action<int, float> pose)
        {
            var take = new PhysicsTake(Paths);
            for (int frame = 0; frame < frames; frame++)
            {
                float time = frame * Step;
                pose(frame, time);
                take.ObserveActive(time, _tracks);
                take.Capture(time, _tracks);
            }
            return take;
        }

        /// <summary>A thrown, tumbling body with a little deterministic jitter, as physics steps give.</summary>
        private void NoisyFlight(int frame, float time)
        {
            float jitter = Mathf.Repeat(Mathf.Sin(frame * 12.9898f) * 43758.547f, 1f) * 2f - 1f;
            _tracks[1].localPosition = new Vector3(Mathf.Sin(time * 3f), 2f + 4f * time - 4.9f * time * time, jitter * 0.002f);
            _tracks[1].localRotation = Quaternion.Euler(time * 200f, Mathf.Sin(time * 5f) * 30f, jitter * 0.2f);
        }

        private PhysicsClip Build(PhysicsTake take, float position, float rotation, bool omitStillTracks = false)
        {
            var settings = new PhysicsTakeSettings("Assets/Unused", "Take", false, false, position, rotation, 0f,
                omitStillTracks, PhysicsClipFormat.LegacyPrefab);
            PhysicsClip built = PhysicsClipBuilder.Build(take, settings);
            _owned.Add(built.Clip);
            return built;
        }

        private static string[] AnimatedPaths(AnimationClip clip) => AnimationUtility.GetCurveBindings(clip)
            .Where(binding => binding.type == typeof(Transform)).Select(binding => binding.path).Distinct().ToArray();

        private GameObject Own(GameObject gameObject)
        {
            _owned.Add(gameObject);
            return gameObject;
        }
    }
}
