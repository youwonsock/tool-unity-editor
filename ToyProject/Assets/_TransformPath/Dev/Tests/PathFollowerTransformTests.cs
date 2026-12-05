using NUnit.Framework;
using UnityEngine;

namespace Common.TransformPath.Tests
{
    /// <summary>What a follower writes to its Transform: the position on the path and the rotation it is asked for.</summary>
    public sealed class PathFollowerTransformTests : PathDriverTestBase
    {
        private const float POSITION_TOLERANCE = 1e-4f;
        private const float ANGLE_TOLERANCE = 0.01f;

        private static void AssertPosition(Vector3 expected, Vector3 actual)
        {
            Assert.AreEqual(0f, Vector3.Distance(expected, actual), POSITION_TOLERANCE,
                $"Expected {expected:F5}, was {actual:F5}.");
        }

        [Test]
        public void Play_PutsTheTransformOnTheStartOfThePath()
        {
            PathData path = _scene.CreatePath(PathMovementSettings.Speed(2f), EPathCurveType.Linear,
                new Vector3(1f, 2f, 3f), new Vector3(11f, 2f, 3f));
            PathFollower follower = CreateFollower();
            follower.transform.position = new Vector3(-50f, 0f, 7f);

            follower.Play(PathPlaybackRequest.Single(path));

            AssertPosition(new Vector3(1f, 2f, 3f), follower.transform.position);
        }

        [Test]
        public void Frames_MoveTheTransformWithTheProgress()
        {
            PathData path = Line(10f, 2f);
            PathFollower follower = CreateFollower();
            follower.Play(PathPlaybackRequest.Single(path));

            Frames(60);

            // One second at two units per second.
            Assert.AreEqual(0.2f, follower.Progress, 1e-4f);
            AssertPosition(new Vector3(2f, 0f, 0f), follower.transform.position);
            AssertPosition(path.Sample(follower.Progress), follower.transform.position);
        }

        [Test]
        public void Seek_MovesTheTransformAtOnce()
        {
            PathData path = _scene.CreatePath(PathMovementSettings.Speed(1f), EPathCurveType.Linear,
                Vector3.zero, new Vector3(4f, 0f, 0f), new Vector3(4f, 0f, 4f));
            PathFollower follower = CreateFollower();
            follower.Play(PathPlaybackRequest.Single(path));

            follower.Seek(0.75f);

            AssertPosition(new Vector3(4f, 0f, 2f), follower.transform.position);
        }

        [Test]
        public void Completion_LeavesTheTransformOnTheEndOfThePath()
        {
            PathData path = Line(3f, 6f);
            PathFollower follower = CreateFollower();
            follower.Play(PathPlaybackRequest.Single(path));

            Frames(60);

            Assert.AreEqual(EPathFollowerState.Completed, follower.State);
            AssertPosition(new Vector3(3f, 0f, 0f), follower.transform.position);
        }

        [Test]
        public void Sequence_PutsTheTransformOnTheSegmentItPlays()
        {
            PathData first = _scene.CreatePath(PathMovementSettings.Speed(1f), EPathCurveType.Linear,
                Vector3.zero, new Vector3(10f, 0f, 0f));
            PathData second = _scene.CreatePath(PathMovementSettings.Speed(1f), EPathCurveType.Linear,
                new Vector3(10f, 0f, 0f), new Vector3(10f, 0f, 10f));
            MultiPathData sequence = _scene.CreateSequence();
            sequence.SetSegments(new[] { new PathSegmentAuthoring(first), new PathSegmentAuthoring(second) });
            PathFollower follower = CreateFollower();
            follower.Play(PathPlaybackRequest.Sequence(sequence));

            follower.Seek(0.75f);

            Assert.AreEqual(1, follower.SegmentIndex);
            AssertPosition(new Vector3(10f, 0f, 5f), follower.transform.position);
        }

        [Test]
        public void GeometryChange_MovesAPausedTransformOnlyWhenItIsTaken()
        {
            PathData path = Line(10f, 1f);
            PathFollower follower = CreateFollower();
            follower.Play(PathPlaybackRequest.Single(path));
            follower.Seek(0.5f);
            follower.Pause();

            path.transform.GetChild(1).position = new Vector3(20f, 0f, 0f);
            path.Rebuild();
            Frames(2);
            // A paused playback sees the new geometry at its next Seek or Resume.
            AssertPosition(new Vector3(5f, 0f, 0f), follower.transform.position);

            follower.Resume();
            Frames(1);

            // The local progress is kept on the new length; one frame at 1 unit/s moved on from 10.
            AssertPosition(path.Sample(follower.Progress), follower.transform.position);
            Assert.AreEqual(10f + 1f / 60f, follower.transform.position.x, 1e-3f);
        }

        // A path that climbs and turns: its direction has both a pitch and a yaw.
        private PathFollower FollowerOnDiagonal(out Quaternion pathRotation)
        {
            Vector3 end = new Vector3(10f, 10f, 10f);
            PathData path = _scene.CreatePath(PathMovementSettings.Speed(1f), EPathCurveType.Linear, Vector3.zero, end);
            PathFollower follower = CreateFollower();
            follower.RotateToPathDirection = false;
            follower.Play(PathPlaybackRequest.Single(path));
            pathRotation = Quaternion.LookRotation(end.normalized, Vector3.up);
            return follower;
        }

        [Test]
        public void AlignRotation_AllAxes_TurnsToThePathDirection()
        {
            PathFollower follower = FollowerOnDiagonal(out Quaternion pathRotation);

            Assert.IsTrue(follower.AlignRotationToPathDirection());

            Assert.AreEqual(0f, Quaternion.Angle(pathRotation, follower.transform.rotation), ANGLE_TOLERANCE);
        }

        [Test]
        public void AlignRotation_YOnly_TakesTheYawAndKeepsTheRest()
        {
            PathFollower follower = FollowerOnDiagonal(out Quaternion pathRotation);
            follower.transform.rotation = Quaternion.Euler(10f, 200f, 0f);

            Assert.IsTrue(follower.AlignRotationToPathDirection(EPathAlignRotationAxes.Y));

            Quaternion expected = Quaternion.Euler(10f, pathRotation.eulerAngles.y, 0f);
            Assert.AreEqual(45f, pathRotation.eulerAngles.y, ANGLE_TOLERANCE);
            Assert.AreEqual(0f, Quaternion.Angle(expected, follower.transform.rotation), ANGLE_TOLERANCE);
        }

        [Test]
        public void AlignRotation_XOnly_TakesThePitchAndKeepsTheRest()
        {
            PathFollower follower = FollowerOnDiagonal(out Quaternion pathRotation);
            follower.transform.rotation = Quaternion.Euler(0f, 200f, 0f);

            Assert.IsTrue(follower.AlignRotationToPathDirection(EPathAlignRotationAxes.X));

            Quaternion expected = Quaternion.Euler(pathRotation.eulerAngles.x, 200f, 0f);
            Assert.AreEqual(0f, Quaternion.Angle(expected, follower.transform.rotation), ANGLE_TOLERANCE);
        }

        [Test]
        public void AlignRotation_NoAxis_ChangesNothing()
        {
            PathFollower follower = FollowerOnDiagonal(out _);
            Quaternion before = Quaternion.Euler(10f, 200f, 30f);
            follower.transform.rotation = before;

            Assert.IsFalse(follower.AlignRotationToPathDirection(EPathAlignRotationAxes.None));

            Assert.AreEqual(0f, Quaternion.Angle(before, follower.transform.rotation), ANGLE_TOLERANCE);
        }
    }
}
