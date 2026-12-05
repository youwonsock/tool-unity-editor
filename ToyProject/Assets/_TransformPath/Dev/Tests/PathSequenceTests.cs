using System.Collections.Generic;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Common.TransformPath.Tests
{
    /// <summary>
    /// PathData and MultiPathData: built late, changed, destroyed, played segment
    /// by segment, and the authoring helpers a path offers.
    /// </summary>
    public sealed class PathSequenceTests : PathDriverTestBase
    {
        [Test]
        public void DestroyedPath_StopsItsFollowers()
        {
            PathData path = Line(10f, 2f);
            PathFollower follower = CreateFollower();
            follower.Play(PathPlaybackRequest.Single(path));
            Frames(10);

            DestroyProvider(path);
            Frames(1);

            Assert.AreEqual(EPathFollowerState.Ready, follower.State);
        }

        [Test]
        public void Sequence_ComesBack_WhenItsPathRecoversUnchanged()
        {
            PathData first = Line(5f, 2f);
            PathData second = _scene.CreatePath(PathMovementSettings.Speed(2f), EPathCurveType.Linear,
                new Vector3(5f, 0f, 0f), new Vector3(9f, 0f, 0f));
            var host = new GameObject("Sequence");
            _objects.Add(host);
            MultiPathData sequence = host.AddComponent<MultiPathData>();
            sequence.SetSegments(new[] { new PathSegmentAuthoring(first), new PathSegmentAuthoring(second) });
            Assert.IsTrue(sequence.IsReady);

            var points = new List<Transform>((IEnumerable<Transform>)GetPoints(second));
            Transform removed = points[1];
            LogAssert.Expect(LogType.Error, new Regex("could not build"));
            second.SetPathPoints(new[] { points[0] });
            Assert.IsFalse(sequence.IsReady);

            second.SetPathPoints(new[] { points[0], removed });
            Assert.IsTrue(sequence.IsReady);
        }

        [Test]
        public void OverrideSegment_KeepsPlaying_WhenItsPathsOwnMovementChanges()
        {
            PathData first = Line(5f, 2f);
            PathData second = _scene.CreatePath(PathMovementSettings.Speed(2f), EPathCurveType.Linear,
                new Vector3(5f, 0f, 0f), new Vector3(9f, 0f, 0f));
            MultiPathData sequence = _scene.CreateSequence();
            sequence.SetSegments(new[]
            {
                new PathSegmentAuthoring(first, PathMovementSettings.Speed(3f)),
                new PathSegmentAuthoring(second),
            });
            PathFollower follower = CreateFollower();
            follower.Play(PathPlaybackRequest.Sequence(sequence));
            Frames(10);

            first.MovementSettings = PathMovementSettings.Speed(8f);
            Frames(1);
            Assert.AreEqual(EPathFollowerState.Moving, follower.State);

            // The second segment takes its path's movement, so a change there stops the playback.
            second.MovementSettings = PathMovementSettings.Speed(8f);
            Frames(1);
            Assert.AreEqual(EPathFollowerState.Ready, follower.State);
        }

        [Test]
        public void ValueBlend_EndsAtTheSegmentEnd_SoTheNextSegmentKeepsItsOwnDuration()
        {
            PathData first = _scene.CreatePath(PathMovementSettings.Time(10f), EPathCurveType.Linear,
                Vector3.zero, new Vector3(10f, 0f, 0f));
            PathData second = _scene.CreatePath(PathMovementSettings.Time(1f), EPathCurveType.Linear,
                new Vector3(10f, 0f, 0f), new Vector3(20f, 0f, 0f));
            PathEventSettingSO slow = _scene.CreateEvent("Slow");
            slow.UseDurationChange = true;
            slow.DurationTarget = 20f;
            slow.DurationBlendTime = 5f;
            _scene.SetEvents(first, (0.9f, slow));
            MultiPathData sequence = _scene.CreateSequence();
            sequence.SetSegments(new[] { new PathSegmentAuthoring(first), new PathSegmentAuthoring(second) });
            PathFollower follower = CreateFollower();
            follower.Play(PathPlaybackRequest.Sequence(sequence));

            for (int i = 0; i < 2000 && follower.SegmentIndex == 0; i++)
                Frames(1);
            Frames(1);

            Assert.AreEqual(1, follower.SegmentIndex);
            Assert.AreEqual(1f, follower.Duration, 1e-5f);
            Assert.IsFalse(follower.HasPendingEventEffects);
        }

        [Test]
        public void SeekIntoASegmentThatPreservesSpeed_TakesTheSpeedItHasNow()
        {
            PathData first = _scene.CreatePath(PathMovementSettings.Speed(2f), EPathCurveType.Linear,
                Vector3.zero, new Vector3(10f, 0f, 0f));
            PathData second = _scene.CreatePath(PathMovementSettings.Speed(5f), EPathCurveType.Linear,
                new Vector3(10f, 0f, 0f), new Vector3(20f, 0f, 0f));
            PathData third = _scene.CreatePath(PathMovementSettings.Speed(3f), EPathCurveType.Linear,
                new Vector3(20f, 0f, 0f), new Vector3(30f, 0f, 0f));
            MultiPathData sequence = _scene.CreateSequence();
            sequence.SetSegments(new[]
            {
                new PathSegmentAuthoring(first), new PathSegmentAuthoring(second, true), new PathSegmentAuthoring(third),
            });
            PathFollower follower = CreateFollower();
            follower.Play(PathPlaybackRequest.Sequence(sequence));

            follower.SeekSegment(1, 0.1f);
            Assert.AreEqual(2f, follower.Speed, 1e-5f);
            follower.SeekSegment(2, 0.1f);
            Assert.AreEqual(3f, follower.Speed, 1e-5f);
        }

        [Test]
        public void PausedFollower_DoesNotSampleASegmentWhosePathLeftAndFailed()
        {
            PathData first = Line(10f, 2f);
            PathData second = _scene.CreatePath(PathMovementSettings.Speed(2f), EPathCurveType.Linear,
                new Vector3(10f, 0f, 0f), new Vector3(20f, 0f, 0f));
            PathData replacement = _scene.CreatePath(PathMovementSettings.Speed(2f), EPathCurveType.Linear,
                new Vector3(10f, 0f, 0f), new Vector3(10f, 0f, 10f));
            MultiPathData sequence = _scene.CreateSequence();
            sequence.SetSegments(new[] { new PathSegmentAuthoring(first), new PathSegmentAuthoring(second) });
            PathFollower follower = CreateFollower();
            follower.Play(PathPlaybackRequest.Sequence(sequence));
            follower.SeekSegment(1, 0.5f);
            follower.Pause();
            sequence.SetSegments(new[] { new PathSegmentAuthoring(first), new PathSegmentAuthoring(replacement) });

            LogAssert.Expect(LogType.Error, new Regex("could not build"));
            second.SetPathPoints(new Transform[0]);

            Assert.IsFalse(follower.AlignRotationToPathDirection());
        }

        [Test]
        public void SeekToASegmentStart_LandsInThatSegment_AndSkipsItsEventAtZero()
        {
            // With these lengths start / total comes back a hair short of segment 1's start.
            PathData first = ExactLine(27.529211f);
            PathData second = ExactLine(47.01831f);
            PathData third = ExactLine(19.679008f);
            _scene.SetEvents(second, (0f, _scene.CreateEvent("AtStart")));
            second.Rebuild();
            MultiPathData sequence = _scene.CreateSequence();
            sequence.SetSegments(new[]
            {
                new PathSegmentAuthoring(first), new PathSegmentAuthoring(second), new PathSegmentAuthoring(third),
            });
            sequence.Rebuild();
            PathFollower follower = CreateFollower();
            var log = new List<string>();
            follower.SegmentChanged += segment => log.Add($"segment {segment}");
            follower.EventReached += name => log.Add($"event {name}");
            follower.Play(PathPlaybackRequest.Sequence(sequence));
            follower.Pause();
            float start = sequence.GetSegmentStartDistance(1);
            float progress = start / sequence.PathLength;
            Assert.That(progress * sequence.PathLength, Is.LessThan(start),
                "These lengths no longer give the float case this test is about.");

            Assert.IsTrue(follower.Seek(progress));
            Assert.AreEqual(1, follower.SegmentIndex);
            Assert.AreEqual(0f, follower.SegmentProgress);
            follower.Resume();
            Frames(2);

            // The event at the target counts as passed, and the follower never entered by moving.
            CollectionAssert.IsEmpty(log);
        }

        [Test]
        public void DestroyedPathThatNeverWoke_StopsItsFollower()
        {
            PathData path = Line(10f, 1f);
            PathFollower follower = CreateFollower();
            follower.Play(PathPlaybackRequest.Single(path));
            Frames(5);

            // Edit Mode calls no OnDestroy here, as Play Mode skips it for an object never active.
            Object.DestroyImmediate(path.gameObject);
            Frames(1);

            Assert.AreEqual(EPathFollowerState.Ready, follower.State);
            Assert.AreEqual(EPathPlaybackEnd.RouteUnavailable, follower.LastPlaybackEnd);
        }

        [Test]
        public void SequencePathThatNeverWokeDestroyed_StopsAFollowerOnIt()
        {
            PathData first = Line(10f, 1f);
            PathData second = Line(10f, 1f);
            MultiPathData sequence = _scene.CreateSequence();
            sequence.SetSegments(new[] { new PathSegmentAuthoring(first), new PathSegmentAuthoring(second) });
            sequence.Rebuild();
            PathFollower follower = CreateFollower();
            follower.Play(PathPlaybackRequest.Sequence(sequence));
            follower.SeekSegment(1, 0.5f);
            Frames(1);

            Object.DestroyImmediate(second.gameObject);
            Frames(1);

            Assert.AreEqual(EPathFollowerState.Ready, follower.State);
            Assert.AreEqual(EPathPlaybackEnd.RouteUnavailable, follower.LastPlaybackEnd);
        }

        [Test]
        public void AggregateOfASequenceWhosePathNeverWokeDestroyed_StopsWithoutAFault()
        {
            PathData first = Line(10f, 1f);
            PathData second = Line(10f, 1f);
            MultiPathData sequence = _scene.CreateSequence();
            sequence.SetSegments(new[] { new PathSegmentAuthoring(first), new PathSegmentAuthoring(second) });
            sequence.Rebuild();
            PathFollower follower = CreateFollower();
            follower.Play(PathPlaybackRequest.Aggregate(sequence, PathMovementSettings.Speed(1f), false));
            Frames(1);

            Object.DestroyImmediate(second.gameObject);
            // Frames fails the test on any tick fault, such as sampling the destroyed path.
            Frames(1);

            Assert.IsFalse(sequence.IsReady);
            Assert.AreEqual(EPathFollowerState.Ready, follower.State);
            Assert.AreEqual(EPathPlaybackEnd.RouteUnavailable, follower.LastPlaybackEnd);
        }

        // A two-point line split into two edges, so its length is exactly the one given.
        private PathData ExactLine(float length)
        {
            PathData path = Line(length, 1f);
            path.SegmentCount = 2;
            path.Rebuild();
            return path;
        }

        [Test]
        public void SequenceWhosePathWaitsForRuntimePoints_BuildsWhenThePathGetsThem()
        {
            var host = new GameObject("Runtime Points");
            _objects.Add(host);
            PathData waiting = host.AddComponent<PathData>();
            MultiPathData sequence = _scene.CreateSequence();
            var serialized = new UnityEditor.SerializedObject(sequence);
            SerializedPropertyArray(serialized, "_segments", 1).GetArrayElementAtIndex(0)
                .FindPropertyRelative("_path").objectReferenceValue = waiting;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            int published = 0;
            sequence.PathChanged += () => published++;

            // What Awake does in Play Mode: no build that would fail and log, only listening.
            sequence.Wake();
            Assert.IsFalse(sequence.IsReady);
            LogAssert.NoUnexpectedReceived();

            waiting.SetControlPoints(new[] { Vector3.zero, new Vector3(5f, 0f, 0f) });
            Assert.IsTrue(sequence.IsReady);
            Assert.AreEqual(5f, sequence.PathLength, 1e-4f);
            Assert.Greater(published, 0);
        }

        [Test]
        public void SequencePathThatWoke_StopsTheSequenceThroughItsOwnDestroy()
        {
            PathData first = Line(10f, 1f);
            PathData second = Line(10f, 1f);
            WakePath(first);
            WakePath(second);
            MultiPathData sequence = _scene.CreateSequence();
            sequence.SetSegments(new[] { new PathSegmentAuthoring(first), new PathSegmentAuthoring(second) });
            PathFollower follower = CreateFollower();
            follower.Play(PathPlaybackRequest.Sequence(sequence));
            follower.SeekSegment(1, 0.5f);
            Frames(1);

            // A path that woke is not checked on each read; its OnDestroy tells the sequence.
            DestroyProvider(second);
            Frames(1);

            Assert.IsFalse(sequence.IsReady);
            Assert.AreEqual(EPathFollowerState.Ready, follower.State);
            Assert.AreEqual(EPathPlaybackEnd.RouteUnavailable, follower.LastPlaybackEnd);
        }

        [Test]
        public void PathBrokenWhileTheSequenceBuilds_LeavesTheSequenceUnready()
        {
            PathData first = Line(10f, 1f);
            WakePath(first);
            // Not built yet: the sequence's build builds it, and it publishes then.
            PathData second = UnbuiltPath(new Vector3(10f, 0f, 0f), new Vector3(20f, 0f, 0f));
            second.PathChanged += () =>
            {
                if (first != null)
                    DestroyProvider(first);
            };
            MultiPathData sequence = _scene.CreateSequence();

            LogAssert.Expect(LogType.Error, new Regex("Segment 0 path is not ready"));
            sequence.SetSegments(new[] { new PathSegmentAuthoring(first), new PathSegmentAuthoring(second) });

            Assert.IsFalse(sequence.IsReady);
        }

        [Test]
        public void PathChangedByAListenerWhileTheSequenceBuilds_IsReadAgain()
        {
            PathData first = Line(10f, 1f);
            PathData second = UnbuiltPath(new Vector3(10f, 0f, 0f), new Vector3(20f, 0f, 0f));
            bool moved = false;
            // A joint script: when the second path builds, it stretches the first one.
            second.PathChanged += () =>
            {
                if (moved)
                    return;
                moved = true;
                GetPoints(first)[1].position = new Vector3(15f, 0f, 0f);
                first.Rebuild();
            };
            MultiPathData sequence = _scene.CreateSequence();

            sequence.SetSegments(new[] { new PathSegmentAuthoring(first), new PathSegmentAuthoring(second) });

            Assert.AreEqual(15f, sequence.GetSegmentLength(0), 1e-3f);
            Assert.AreEqual(25f, sequence.PathLength, 1e-3f);
        }

        [Test]
        public void WaitingSequence_AlsoBuildsAPathWithPointsThatNothingBuiltYet()
        {
            PathData unbuilt = UnbuiltPath(Vector3.zero, new Vector3(10f, 0f, 0f));
            var host = new GameObject("Runtime Points");
            _objects.Add(host);
            PathData waiting = host.AddComponent<PathData>();
            MultiPathData sequence = _scene.CreateSequence();
            var serialized = new UnityEditor.SerializedObject(sequence);
            UnityEditor.SerializedProperty segments = SerializedPropertyArray(serialized, "_segments", 2);
            segments.GetArrayElementAtIndex(0).FindPropertyRelative("_path").objectReferenceValue = unbuilt;
            segments.GetArrayElementAtIndex(1).FindPropertyRelative("_path").objectReferenceValue = waiting;
            serialized.ApplyModifiedPropertiesWithoutUndo();

            sequence.Wake();
            LogAssert.NoUnexpectedReceived();
            waiting.SetControlPoints(new[] { new Vector3(10f, 0f, 0f), new Vector3(15f, 0f, 0f) });

            Assert.IsTrue(sequence.IsReady);
            Assert.AreEqual(15f, sequence.PathLength, 1e-3f);
        }

        [Test]
        public void SortPathEvents_IsStable_AndClampsToTheLastPosition()
        {
            PathData path = Line(10f, 1f);
            PathEventSettingSO a = _scene.CreateEvent("a"), b = _scene.CreateEvent("b");
            PathEventSettingSO c = _scene.CreateEvent("c"), d = _scene.CreateEvent("d");
            // An event authored at 1 fails the build until the sort clamps it.
            LogAssert.Expect(LogType.Error, new Regex("outside the valid range"));
            _scene.SetEvents(path, (0.6f, a), (0.2f, b), (0.6f, c), (1f, d));

            Assert.IsTrue(path.SortPathEventsByNormalizedTime());
            var order = new List<string>();
            for (int i = 0; i < path.AuthoringEventCount; i++)
            {
                PathEventEntry entry = path.GetAuthoringEvent(i);
                order.Add($"{entry.EventSetting.EventName}@{entry.NormalizedTime:F3}");
            }
            CollectionAssert.AreEqual(new[] { "b@0.200", "a@0.600", "c@0.600", "d@0.995" }, order);
            Assert.IsFalse(path.SortPathEventsByNormalizedTime());
        }

        [Test]
        public void SequenceAskedToRebuildByAListenerOfAPathItBuilds_PublishesEachSegmentOnce()
        {
            PathData first = Line(10f, 2f);
            PathData second = UnbuiltPath(new Vector3(10f, 0f, 0f), new Vector3(10f, 0f, 5f));
            MultiPathData sequence = _scene.CreateSequence();
            // The sequence builds this path itself; the listener then asks for the sequence's build inside it.
            second.PathChanged += sequence.Rebuild;

            sequence.SetSegments(new[] { new PathSegmentAuthoring(first), new PathSegmentAuthoring(second) });

            Assert.IsTrue(sequence.IsReady);
            Assert.AreEqual(2, sequence.SegmentCount);
            Assert.AreEqual(15f, sequence.PathLength, 1e-4f);
            Assert.AreEqual(15f, sequence.GetRoute().TotalLength, 1e-4f);
        }

        [Test]
        public void SequenceWhoseSegmentsAreReplacedByAListenerOfAPathItBuilds_BuildsTheNewSegments()
        {
            PathData first = Line(10f, 2f);
            PathData second = UnbuiltPath(new Vector3(10f, 0f, 0f), new Vector3(10f, 0f, 5f));
            MultiPathData sequence = _scene.CreateSequence();
            bool replaced = false;
            second.PathChanged += () =>
            {
                if (replaced)
                    return;
                replaced = true;
                sequence.SetSegments(new[] { new PathSegmentAuthoring(second) });
            };

            sequence.SetSegments(new[] { new PathSegmentAuthoring(first), new PathSegmentAuthoring(second) });

            Assert.IsTrue(sequence.IsReady);
            Assert.AreEqual(1, sequence.SegmentCount);
            Assert.AreEqual(5f, sequence.PathLength, 1e-4f);
        }

        [Test]
        public void PathSettings_RefuseValuesTheyCannotBuildFrom()
        {
            PathData path = Line(10f, 2f);
            int revision = path.Revision;

            Assert.Throws<System.ArgumentOutOfRangeException>(() => path.SegmentCount = 1);
            Assert.Throws<System.ArgumentOutOfRangeException>(() => path.CurveType = (EPathCurveType)99);
            Assert.Throws<System.ArgumentOutOfRangeException>(() => path.MovementSettings = PathMovementSettings.Speed(0f));
            Assert.Throws<System.ArgumentException>(() => path.MovementSettings =
                PathMovementSettings.Time(2f, new AnimationCurve(new Keyframe(0f, 0f), new Keyframe(1f, 0.5f))));
            Assert.Throws<System.ArgumentNullException>(() => path.SetPathPoints(null));
            Assert.Throws<System.ArgumentException>(() => path.SetControlPoints(new[] { Vector3.zero }));
            Assert.Throws<System.ArgumentOutOfRangeException>(() =>
                path.SetControlPoints(new[] { Vector3.zero, new Vector3(float.NaN, 0f, 0f) }));

            Assert.AreEqual(revision, path.Revision, "A refused value builds nothing.");
            Assert.AreEqual(10f, path.PathLength, 1e-4f);
        }

        [Test]
        public void CurveTypeAndSegmentCountChangedWhileItPlays_AreGeometryChanges()
        {
            PathData path = _scene.CreatePath(PathMovementSettings.Speed(2f), EPathCurveType.Linear,
                Vector3.zero, new Vector3(10f, 0f, 0f), new Vector3(10f, 0f, 10f), new Vector3(20f, 0f, 10f));
            PathFollower follower = CreateFollower();
            follower.Play(PathPlaybackRequest.Single(path));
            Frames(10);
            int revision = path.Revision;
            int definition = path.DefinitionRevision;

            path.CurveType = EPathCurveType.SplineInterpolatingCentripetal;
            Frames(10);
            path.SegmentCount = 50;
            Frames(10);

            Assert.AreEqual(revision + 2, path.Revision);
            Assert.AreEqual(definition, path.DefinitionRevision);
            Assert.AreEqual(EPathFollowerState.Moving, follower.State);
            Assert.AreEqual(0f, Vector3.Distance(path.Sample(follower.Progress), follower.transform.position), 1e-4f);
        }

        [Test]
        public void SamplePointsAndLength_AreReadOnlyFromAReadyPath_AndWithinTheirRange()
        {
            PathData path = Line(10f, 2f);
            PathData unbuilt = UnbuiltPath(Vector3.zero, new Vector3(5f, 0f, 0f));

            Assert.AreEqual(Vector3.zero, path.GetSamplePoint(0));
            Assert.AreEqual(0f, Vector3.Distance(new Vector3(10f, 0f, 0f), path.GetSamplePoint(path.SamplePointCount - 1)), 1e-5f);
            Assert.Throws<System.ArgumentOutOfRangeException>(() => path.GetSamplePoint(-1));
            Assert.Throws<System.ArgumentOutOfRangeException>(() => path.GetSamplePoint(path.SamplePointCount));
            Assert.Throws<System.ArgumentOutOfRangeException>(() => path.Sample(float.NaN));
            Assert.AreEqual(new Vector3(10f, 0f, 0f), path.Sample(5f), "Beyond 1 is the end.");

            Assert.IsFalse(unbuilt.IsReady);
            Assert.Throws<System.InvalidOperationException>(() => unbuilt.GetSamplePoint(0));
            Assert.Throws<System.InvalidOperationException>(() => { float length = unbuilt.PathLength; });
            Assert.Throws<System.InvalidOperationException>(() => { int count = unbuilt.SamplePointCount; });
            Assert.Throws<System.InvalidOperationException>(() => unbuilt.Sample(0.5f));
        }

        [Test]
        public void Sequence_ReportsItsSegments_AndSamplesAcrossThem()
        {
            PathData first = Line(10f, 2f);
            PathData second = _scene.CreatePath(PathMovementSettings.Time(3f), EPathCurveType.Linear,
                new Vector3(10f, 0f, 0f), new Vector3(10f, 0f, 5f));
            MultiPathData sequence = _scene.CreateSequence();
            Assert.AreEqual(0, sequence.AuthoringSegmentCount);
            Assert.Throws<System.InvalidOperationException>(() => { int count = sequence.SegmentCount; });

            sequence.SetSegments(new[] { new PathSegmentAuthoring(first), new PathSegmentAuthoring(second, PathMovementSettings.Speed(7f)) });

            Assert.AreEqual(2, sequence.SegmentCount);
            Assert.AreEqual(2, sequence.AuthoringSegmentCount);
            Assert.AreSame(second, sequence.GetSegmentPath(1));
            Assert.AreSame(second, sequence.GetAuthoringSegment(1).Path);
            Assert.AreEqual(EPathSegmentMovementSource.Override, sequence.GetAuthoringSegment(1).MovementSource);
            Assert.AreEqual(10f, sequence.GetSegmentStartDistance(1), 1e-4f);
            Assert.AreEqual(5f, sequence.GetSegmentLength(1), 1e-4f);
            Assert.AreEqual(2f, sequence.GetSegmentMovement(0).Value, "The first segment takes its path's own movement.");
            Assert.AreEqual(7f, sequence.GetSegmentMovement(1).Value, "The second one overrides it.");
            Assert.Throws<System.ArgumentOutOfRangeException>(() => sequence.GetSegmentPath(2));
            Assert.Throws<System.ArgumentOutOfRangeException>(() => sequence.GetAuthoringSegment(-1));

            Assert.AreEqual(Vector3.zero, sequence.Sample(0f));
            Assert.AreEqual(0f, Vector3.Distance(new Vector3(5f, 0f, 0f), sequence.Sample(1f / 3f)), 1e-4f);
            Assert.AreEqual(0f, Vector3.Distance(new Vector3(10f, 0f, 2.5f), sequence.Sample(12.5f / 15f)), 1e-4f);
            Assert.AreEqual(0f, Vector3.Distance(new Vector3(10f, 0f, 5f), sequence.Sample(1f)), 1e-5f);
        }
    }
}
