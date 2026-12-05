using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace Common.TransformPath.Tests
{
    /// <summary>
    /// A request that starts along its route: what Play followed by Seek gives,
    /// as one start.
    /// </summary>
    public sealed class PathStartProgressTests : PathDriverTestBase
    {
        private MultiPathData TwoSegments(PathMovementSettings firstMovement, PathMovementSettings secondMovement,
            bool secondPreservesSpeed = false)
        {
            PathData first = _scene.CreatePath(firstMovement, EPathCurveType.Linear,
                Vector3.zero, new Vector3(10f, 0f, 0f));
            PathData second = _scene.CreatePath(secondMovement, EPathCurveType.Linear,
                new Vector3(10f, 0f, 0f), new Vector3(10f, 0f, 10f));
            MultiPathData sequence = _scene.CreateSequence();
            sequence.SetSegments(new[]
            {
                new PathSegmentAuthoring(first),
                new PathSegmentAuthoring(second, secondPreservesSpeed),
            });
            return sequence;
        }

        [Test]
        public void StartingAt_ClampsTheProgress_AndKeepsTheRestOfTheRequest()
        {
            PathData path = Line(10f, 2f);
            PathPlaybackRequest request = PathPlaybackRequest.Single(path, true);

            Assert.AreEqual(0f, request.StartProgress);
            Assert.AreEqual(0.25f, request.StartingAt(0.25f).StartProgress);
            Assert.AreEqual(1f, request.StartingAt(2f).StartProgress);
            Assert.AreEqual(0f, request.StartingAt(-1f).StartProgress);
            Assert.AreSame(path, request.StartingAt(0.25f).Provider);
            Assert.IsTrue(request.StartingAt(0.25f).Loop);
            Assert.Throws<ArgumentOutOfRangeException>(() => request.StartingAt(float.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => request.StartingAt(float.PositiveInfinity));
        }

        [Test]
        public void Single_StartsThere_AsOneStart()
        {
            PathData path = Line(10f, 2f);
            PathFollower follower = CreateFollower();
            int epoch = follower.MotionEpoch;
            var states = new List<EPathFollowerState>();
            follower.StateChanged += states.Add;

            Assert.IsTrue(follower.Play(PathPlaybackRequest.Single(path).StartingAt(0.4f)));

            Assert.AreEqual(0.4f, follower.Progress, 1e-5f);
            Assert.AreEqual(4f, follower.transform.position.x, 1e-4f);
            Assert.AreEqual(epoch + 1, follower.MotionEpoch);
            Assert.AreEqual(new[] { EPathFollowerState.Moving }, states.ToArray());
            Frames(60);
            // One second at two units per second from 4.
            Assert.AreEqual(0.6f, follower.Progress, 1e-4f);
        }

        [Test]
        public void EventsAtAndBeforeTheStart_AreSkipped()
        {
            PathData path = Line(10f, 5f);
            _scene.SetEvents(path,
                (0.2f, _scene.CreateEvent("early")),
                (0.4f, _scene.CreateEvent("at start")),
                (0.6f, _scene.CreateEvent("late")));
            PathFollower follower = CreateFollower();
            var heard = new List<string>();
            follower.EventReached += heard.Add;

            follower.Play(PathPlaybackRequest.Single(path).StartingAt(0.4f));
            Frames(120);

            Assert.AreEqual(EPathFollowerState.Completed, follower.State);
            Assert.AreEqual(new[] { "late" }, heard.ToArray());
        }

        [Test]
        public void StartAtZero_StillRunsTheEventAtZero()
        {
            PathData path = Line(10f, 5f);
            _scene.SetEvents(path, (0f, _scene.CreateEvent("zero")));
            PathFollower follower = CreateFollower();
            var heard = new List<string>();
            follower.EventReached += heard.Add;

            follower.Play(PathPlaybackRequest.Single(path).StartingAt(0f));
            Frames(2);

            Assert.AreEqual(new[] { "zero" }, heard.ToArray());
        }

        [Test]
        public void Sequence_StartsInTheSegmentThatHoldsTheProgress_WithoutSegmentChanged()
        {
            MultiPathData sequence = TwoSegments(PathMovementSettings.Speed(2f), PathMovementSettings.Speed(8f));
            PathFollower follower = CreateFollower();
            var segments = new List<int>();
            follower.SegmentChanged += segments.Add;

            follower.Play(PathPlaybackRequest.Sequence(sequence).StartingAt(0.75f));

            Assert.AreEqual(1, follower.SegmentIndex);
            Assert.AreEqual(0.5f, follower.SegmentProgress, 1e-5f);
            Assert.AreEqual(8f, follower.Speed, 1e-5f);
            Assert.AreEqual(0f, Vector3.Distance(new Vector3(10f, 0f, 5f), follower.transform.position), 1e-4f);
            Assert.IsEmpty(segments);
        }

        [Test]
        public void Sequence_StartInASpeedPreservingSegment_MatchesPlayThenSeek()
        {
            MultiPathData sequence = TwoSegments(PathMovementSettings.Speed(2f), PathMovementSettings.Speed(8f),
                secondPreservesSpeed: true);
            PathFollower started = CreateFollower();
            PathFollower seeked = CreateFollower();

            started.Play(PathPlaybackRequest.Sequence(sequence).StartingAt(0.75f));
            seeked.Play(PathPlaybackRequest.Sequence(sequence));
            seeked.Seek(0.75f);

            // The segment takes the speed of the first one, as if the playback had moved into it.
            Assert.AreEqual(2f, started.Speed, 1e-5f);
            Assert.AreEqual(seeked.Speed, started.Speed);
            Assert.AreEqual(seeked.SegmentIndex, started.SegmentIndex);
            Assert.AreEqual(seeked.Progress, started.Progress);
            Frames(30);
            Assert.AreEqual(seeked.Progress, started.Progress);
        }

        [Test]
        public void Aggregate_StartsThereWithItsOwnSettings()
        {
            MultiPathData sequence = TwoSegments(PathMovementSettings.Speed(2f), PathMovementSettings.Speed(8f));
            PathFollower follower = CreateFollower();

            follower.Play(PathPlaybackRequest.Aggregate(sequence, PathMovementSettings.Time(4f)).StartingAt(0.5f));

            Assert.AreEqual(0.5f, follower.Progress, 1e-5f);
            Assert.AreEqual(4f, follower.Duration, 1e-5f);
            Frames(60);
            // A quarter of the four seconds later.
            Assert.AreEqual(0.75f, follower.Progress, 1e-3f);
        }

        [Test]
        public void StartAtTheEnd_CompletesOnTheNextFrame()
        {
            PathData path = Line(10f, 2f);
            PathFollower follower = CreateFollower();

            follower.Play(PathPlaybackRequest.Single(path).StartingAt(1f));
            Assert.AreEqual(EPathFollowerState.Moving, follower.State);
            Assert.AreEqual(1f, follower.Progress);
            Frames(1);

            Assert.AreEqual(EPathFollowerState.Completed, follower.State);
        }

        [Test]
        public void Loop_StartsItsLaterLapsAtZero()
        {
            PathData path = Line(10f, 10f);
            PathFollower follower = CreateFollower();
            follower.Play(PathPlaybackRequest.Single(path, true).StartingAt(0.9f));
            int epoch = follower.MotionEpoch;

            // A tenth of a second to the seam, then a tenth more.
            Frames(12);

            Assert.AreEqual(epoch + 1, follower.MotionEpoch);
            Assert.AreEqual(0.1f, follower.Progress, 0.02f);
        }

        [Test]
        public void QueuedStart_TakesItsPlaceInTheLineByItsStartProgress()
        {
            PathData path = Line(30f, 4f);
            QueuedPathManager manager = CreateManager(path);
            PathQueueMember behind = CreateMember();
            PathQueueMember ahead = CreateMember();

            behind.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path).StartingAt(0.1f));
            ahead.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path).StartingAt(0.5f));
            Frames(1);

            Assert.AreSame(ahead, manager.GetMember(0));
            Assert.AreSame(behind, manager.GetMember(1));
            Assert.IsTrue(manager.TryGetMemberStatus(behind, out PathQueueStatus status));
            Assert.AreSame(ahead, status.Ahead);
            Assert.AreEqual(12f, status.DistanceToAhead.Value, 1e-3f);
            Frames(60);
            Assert.Greater(ahead.Follower.Progress, 0.5f);
            Assert.Greater(behind.Follower.Progress, 0.1f);
        }

        [Test]
        public void Own_PlaysAnyProviderHeldAsItsBaseType_WithItsOwnMovement()
        {
            PathData path = Line(10f, 2f);
            MultiPathData sequence = TwoSegments(PathMovementSettings.Speed(2f), PathMovementSettings.Speed(8f));
            var host = new GameObject("Shape");
            _objects.Add(host);
            TestCircleShape shape = host.AddComponent<TestCircleShape>();
            PathFollower follower = CreateFollower();

            foreach (PathProviderBehaviour provider in new PathProviderBehaviour[] { path, sequence, shape })
            {
                follower.Play(PathPlaybackRequest.Own(provider, true).StartingAt(0.25f));

                Assert.AreSame(provider, follower.CurrentProvider);
                Assert.AreEqual(0.25f, follower.Progress, 1e-5f);
                // Playing it again from what the follower holds needs no knowledge of its type.
                Assert.IsTrue(follower.Play(PathPlaybackRequest.Own(follower.CurrentProvider)));
                Assert.AreEqual(0f, follower.Progress);
            }
            Assert.Throws<System.ArgumentNullException>(() => follower.Play(PathPlaybackRequest.Own(null)));
        }
    }
}
