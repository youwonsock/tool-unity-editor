using System.Collections.Generic;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Common.TransformPath.Tests
{
    /// <summary>
    /// The PathFollower component around its playback: Play On Start, enabling, the
    /// CharacterController, event receivers and rotation.
    /// </summary>
    public sealed class PathFollowerComponentTests : PathDriverTestBase
    {
        [Test]
        public void CancelEventEffects_DropsTheBlendAndDelayedEvents_AndKeepsTheState()
        {
            PathData path = Line(30f, 2f);
            PathEventSettingSO faster = _scene.CreateEvent("faster");
            faster.UseSpeedChange = true;
            faster.SpeedTarget = 4f;
            faster.SpeedBlendTime = 1f;
            faster.SpeedBlendCurve = AnimationCurve.Linear(0f, 0f, 1f, 1f);
            faster.DelayedEvents.Add(new PathEventSettingSO.DelayedEventEntry { Delay = 0.5f, EventSetting = _scene.CreateEvent("late") });
            PathFollower follower = CreateFollower();
            var heard = new List<string>();
            follower.EventReached += eventName => heard.Add(eventName);
            follower.Play(PathPlaybackRequest.Single(path));
            Frames(1);
            follower.TriggerEvent(faster);
            Frames(15);
            Assert.IsTrue(follower.HasPendingEventEffects);
            float speed = follower.Speed;
            var states = new List<EPathFollowerState>();
            follower.StateChanged += state => states.Add(state);

            Assert.IsTrue(follower.CancelEventEffects());
            Assert.IsFalse(follower.HasPendingEventEffects);
            Assert.IsFalse(follower.CancelEventEffects());
            Frames(60);

            Assert.Greater(speed, 2f);
            Assert.AreEqual(speed, follower.Speed);
            Assert.AreEqual(EPathFollowerState.Moving, follower.State);
            CollectionAssert.IsEmpty(states);
            CollectionAssert.AreEqual(new[] { "faster" }, heard);
        }

        [Test]
        public void PlayOnStart_SkipsAQueueMemberWhoseManagerIsOnAParent()
        {
            PathData path = Line(10f, 2f);
            QueuedPathManager manager = CreateManager(path);
            PathQueueMember member = CreateMember();
            member.transform.SetParent(manager.transform);
            SetPlayOnStart(member.Follower, path);

            LogAssert.Expect(LogType.Warning, new Regex("skips Play On Start"));
            Assert.IsFalse(member.Follower.TryPlayOnStart());
            Assert.AreEqual(EPathFollowerState.Ready, member.Follower.State);
        }

        [Test]
        public void EditingADisabledValueChange_KeepsThePlayback()
        {
            PathData path = Line(30f, 3f);
            PathEventSettingSO setting = _scene.CreateEvent("quiet");
            _scene.SetEvents(path, (0.8f, setting));
            path.Rebuild();
            QueuedPathManager manager = CreateManager(path);
            PathQueueMember member = CreateMember();
            member.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path));
            PathFollower follower = CreateFollower();
            follower.Play(PathPlaybackRequest.Single(path));
            Frames(10);
            int definition = path.DefinitionRevision;

            setting.SpeedTarget = 3f;
            setting.SpeedBlendTime = 0.4f;
            setting.SpeedBlendCurve = AnimationCurve.Linear(0f, 0f, 1f, 1f);
            setting.DurationTarget = 2f;
            setting.DurationBlendTime = 1f;
            path.Rebuild();
            Frames(2);

            Assert.AreEqual(definition, path.DefinitionRevision);
            Assert.AreEqual(EPathFollowerState.Moving, follower.State);
            Assert.IsTrue(member.IsInQueue);

            setting.UseSpeedChange = true;
            path.Rebuild();
            Assert.AreEqual(definition + 1, path.DefinitionRevision);
        }

        [Test]
        public void PlayOnStart_PlaysItsProvider_ButNotForAQueueMemberWithAManager()
        {
            PathData path = Line(10f, 2f);
            PathFollower solo = CreateFollower();
            SetPlayOnStart(solo, path);
            Assert.IsTrue(solo.TryPlayOnStart());
            Assert.AreEqual(EPathFollowerState.Moving, solo.State);
            Assert.AreSame(path, solo.CurrentProvider);

            QueuedPathManager manager = CreateManager(path);
            PathQueueMember member = CreateMember();
            member.Manager = manager;
            SetPlayOnStart(member.Follower, path);
            LogAssert.Expect(LogType.Warning, new Regex("skips Play On Start"));
            Assert.IsFalse(member.Follower.TryPlayOnStart());
            Assert.AreEqual(EPathFollowerState.Ready, member.Follower.State);

            var brokenHost = new GameObject("Broken Path");
            _objects.Add(brokenHost);
            PathData broken = brokenHost.AddComponent<PathData>();
            PathFollower waiting = CreateFollower();
            SetPlayOnStart(waiting, broken);
            LogAssert.Expect(LogType.Error, new Regex("could not build"));
            LogAssert.Expect(LogType.Error, new Regex("cannot play on start"));
            Assert.IsFalse(waiting.TryPlayOnStart());
            Assert.AreEqual(EPathFollowerState.Ready, waiting.State);
        }

        private static void SetPlayOnStart(PathFollower follower, PathProviderBehaviour provider)
        {
            var serialized = new UnityEditor.SerializedObject(follower);
            serialized.FindProperty("_playOnStart").boolValue = true;
            serialized.FindProperty("_playOnStartProvider").objectReferenceValue = provider;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        [Test]
        public void DisabledFollower_CannotPlay()
        {
            PathData path = Line(10f, 2f);
            PathFollower follower = CreateFollower();
            follower.enabled = false;

            Assert.Throws<System.InvalidOperationException>(() => follower.Play(PathPlaybackRequest.Single(path)));
            Assert.AreEqual(EPathFollowerState.Ready, follower.State);
        }

        [Test]
        public void CopyOfAMovingFollower_TurnsItsCharacterControllerBackOn()
        {
            PathData path = Line(2f, 4f);
            var host = new GameObject("Controlled");
            _objects.Add(host);
            CharacterController controller = host.AddComponent<CharacterController>();
            PathFollower follower = host.AddComponent<PathFollower>();
            follower.Initialize();
            _driver.Register(follower);
            follower.Play(PathPlaybackRequest.Single(path));
            Assert.IsFalse(controller.enabled);

            GameObject copy = Object.Instantiate(host);
            _objects.Add(copy);
            // Play Mode's Awake; Edit Mode does not wake a copy.
            copy.GetComponent<PathFollower>().Initialize();

            Assert.IsTrue(copy.GetComponent<CharacterController>().enabled);
            Assert.IsFalse(controller.enabled);
            Frames(60);
            Assert.AreEqual(EPathFollowerState.Completed, follower.State);
            Assert.IsTrue(controller.enabled);
        }

        [Test]
        public void CopyOfAMovingFollower_LeavesAControllerOutsideItAlone()
        {
            PathData path = Line(2f, 4f);
            var parent = new GameObject("Controlled Parent");
            _objects.Add(parent);
            CharacterController controller = parent.AddComponent<CharacterController>();
            var child = new GameObject("Follower");
            child.transform.SetParent(parent.transform, false);
            PathFollower follower = child.AddComponent<PathFollower>();
            typeof(PathFollower)
                .GetField("_characterController", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                .SetValue(follower, controller);
            follower.Initialize();
            _driver.Register(follower);
            follower.Play(PathPlaybackRequest.Single(path));
            Assert.IsFalse(controller.enabled);

            GameObject copy = Object.Instantiate(child);
            _objects.Add(copy);
            copy.GetComponent<PathFollower>().Initialize();

            // The original still moves and still holds its controller off.
            Assert.IsFalse(controller.enabled);
            Frames(60);
            Assert.IsTrue(controller.enabled);
        }

        [Test]
        public void EventReceiver_HearsAnEventBeforeEventReached()
        {
            PathData path = Line(10f, 5f);
            _scene.SetEvents(path, (0.5f, _scene.CreateEvent("Named")));
            path.Rebuild();
            var host = new GameObject("Receiving Follower");
            _objects.Add(host);
            TestEventReceiver receiver = host.AddComponent<TestEventReceiver>();
            PathFollower follower = host.AddComponent<PathFollower>();
            var serialized = new UnityEditor.SerializedObject(follower);
            serialized.FindProperty("_eventReceiver").objectReferenceValue = receiver;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            follower.Initialize();
            _driver.Register(follower);
            follower.EventReached += name => receiver.Log.Add("EventReached " + name);

            follower.Play(PathPlaybackRequest.Single(path));
            Frames(120);

            CollectionAssert.AreEqual(new[] { "receiver Named", "EventReached Named" }, receiver.Log);
        }

        [Test]
        public void Aggregate_RunsAPathsEvents_ButASequenceHasNone()
        {
            PathData path = Line(10f, 1f);
            _scene.SetEvents(path, (0.5f, _scene.CreateEvent("OnPath")));
            path.Rebuild();
            MultiPathData sequence = _scene.CreateSequence();
            sequence.SetSegments(new[] { new PathSegmentAuthoring(path) });
            sequence.Rebuild();
            PathFollower onPath = CreateFollower();
            PathFollower onSequence = CreateFollower();
            var heard = new List<string>();
            onPath.EventReached += name => heard.Add("path " + name);
            onSequence.EventReached += name => heard.Add("sequence " + name);

            onPath.Play(PathPlaybackRequest.Aggregate(path, PathMovementSettings.Speed(10f), false));
            onSequence.Play(PathPlaybackRequest.Aggregate(sequence, PathMovementSettings.Speed(10f), false));
            Frames(120);

            CollectionAssert.AreEqual(new[] { "path OnPath" }, heard);
            Assert.AreEqual(EPathFollowerState.Completed, onPath.State);
            Assert.AreEqual(EPathFollowerState.Completed, onSequence.State);
        }

        [Test]
        public void RotateToPathDirection_TurnsWhileMoving_AndOffKeepsTheRotation()
        {
            PathData path = _scene.CreatePath(PathMovementSettings.Speed(5f), EPathCurveType.Linear,
                Vector3.zero, new Vector3(0f, 0f, 10f));
            PathFollower turning = CreateFollower();
            PathFollower fixedRotation = CreateFollower();
            Quaternion start = Quaternion.Euler(0f, 90f, 0f);
            turning.transform.rotation = start;
            fixedRotation.transform.rotation = start;
            fixedRotation.RotateToPathDirection = false;

            turning.Play(PathPlaybackRequest.Single(path));
            fixedRotation.Play(PathPlaybackRequest.Single(path));
            Frames(5);

            Assert.AreEqual(0f, Vector3.Angle(Vector3.forward, turning.transform.forward), 0.01f);
            Assert.AreEqual(0f, Quaternion.Angle(start, fixedRotation.transform.rotation), 0.01f);
        }

        private PathFollower ControlledFollower(out CharacterController controller)
        {
            var host = new GameObject("Controlled");
            _objects.Add(host);
            controller = host.AddComponent<CharacterController>();
            PathFollower follower = host.AddComponent<PathFollower>();
            follower.Initialize();
            _driver.Register(follower);
            return follower;
        }

        [Test]
        public void CharacterController_StaysOffThroughAPause_AndComesBackOnStop()
        {
            PathData path = Line(100f, 4f);
            PathFollower follower = ControlledFollower(out CharacterController controller);
            follower.Play(PathPlaybackRequest.Single(path));
            Frames(10);
            Assert.IsFalse(controller.enabled, "Off while the follower moves.");

            follower.Pause();
            Frames(10);
            Assert.IsFalse(controller.enabled, "A paused playback still owns the controller.");

            follower.Resume();
            Frames(10);
            Assert.IsFalse(controller.enabled);

            follower.Stop();
            Assert.IsTrue(controller.enabled);
        }

        [Test]
        public void CharacterController_StaysOffWhenAnEventPauses_AndComesBackWhenThePathEnds()
        {
            PathData path = Line(6f, 6f);
            PathEventSettingSO pause = _scene.CreateEvent("pause");
            pause.Lifecycle = EPathEventLifecycle.Pause;
            _scene.SetEvents(path, (0.5f, pause));
            PathFollower follower = ControlledFollower(out CharacterController controller);
            follower.Play(PathPlaybackRequest.Single(path));

            Frames(60);
            Assert.AreEqual(EPathFollowerState.Paused, follower.State);
            Assert.IsFalse(controller.enabled, "The frame that paused it must not give the controller back.");

            follower.Resume();
            Frames(60);
            Assert.AreEqual(EPathFollowerState.Completed, follower.State);
            Assert.IsTrue(controller.enabled, "The frame that completed it gives the controller back.");
        }

        [Test]
        public void MovingFollower_GetsItsPositionAndRotationInTheSameFrame()
        {
            PathData path = _scene.CreatePath(PathMovementSettings.Speed(6f), EPathCurveType.Linear,
                Vector3.zero, new Vector3(0f, 0f, 10f), new Vector3(10f, 0f, 10f));
            PathFollower follower = CreateFollower();
            follower.Play(PathPlaybackRequest.Single(path));

            // Past the corner: on the second edge, facing along it.
            Frames(120);

            Assert.AreEqual(0.6f, follower.Progress, 1e-3f);
            Assert.AreEqual(0f, Vector3.Distance(path.Sample(follower.Progress), follower.transform.position), 1e-4f);
            Assert.AreEqual(0f, Vector3.Angle(Vector3.right, follower.transform.forward), 0.01f);
        }

        [Test]
        public void SetSpeedAndSetDuration_FollowTheMovementTypeOfThePlayback()
        {
            PathData bySpeed = Line(100f, 2f);
            PathData byTime = _scene.CreatePath(PathMovementSettings.Time(4f), EPathCurveType.Linear,
                Vector3.zero, new Vector3(100f, 0f, 0f));
            PathFollower follower = CreateFollower();
            Assert.Throws<System.InvalidOperationException>(() => follower.SetSpeed(3f), "Nothing plays yet.");

            follower.Play(PathPlaybackRequest.Single(bySpeed));
            Assert.AreEqual(EPathMoveType.SpeedBased, follower.MoveType);
            Assert.IsTrue(follower.SetSpeed(4f));
            Assert.IsFalse(follower.SetSpeed(4f), "The same value changes nothing.");
            Assert.AreEqual(4f, follower.Speed);
            Assert.Throws<System.ArgumentOutOfRangeException>(() => follower.SetSpeed(0f));
            Assert.Throws<System.ArgumentOutOfRangeException>(() => follower.SetSpeed(float.NaN));
            Assert.Throws<System.ArgumentOutOfRangeException>(() => follower.SetSpeed(10000f));
            Assert.Throws<System.InvalidOperationException>(() => follower.SetDuration(3f));
            Assert.AreEqual(4f, follower.Speed, "A refused value changes nothing.");
            Frames(60);
            Assert.AreEqual(0.04f, follower.Progress, 1e-4f);

            follower.Play(PathPlaybackRequest.Single(byTime));
            Assert.AreEqual(EPathMoveType.TimeBased, follower.MoveType);
            Assert.IsTrue(follower.SetDuration(2f));
            Assert.AreEqual(2f, follower.Duration);
            Assert.Throws<System.InvalidOperationException>(() => follower.SetSpeed(3f));
            Frames(60);
            Assert.AreEqual(0.5f, follower.Progress, 1e-3f);
        }

        [Test]
        public void PlaybackId_IsNewForEachPlay_KeptThroughSeekAndPause_AndZeroAfterTheEnd()
        {
            PathData path = Line(10f, 2f);
            PathFollower follower = CreateFollower();
            var states = new List<EPathFollowerState>();
            int completed = 0;
            follower.StateChanged += states.Add;
            follower.Completed += () => completed++;
            Assert.AreEqual(0UL, follower.PlaybackId);

            follower.Play(PathPlaybackRequest.Single(path));
            ulong first = follower.PlaybackId;
            Frames(10);
            follower.Play(PathPlaybackRequest.Single(path));
            ulong second = follower.PlaybackId;

            Assert.AreNotEqual(0UL, first);
            Assert.AreNotEqual(0UL, second);
            Assert.AreNotEqual(first, second);
            // Replacing a moving playback: still Moving, so no state change, and the replaced one never completes.
            CollectionAssert.AreEqual(new[] { EPathFollowerState.Moving }, states);
            Assert.AreEqual(0, completed);

            follower.Seek(0.5f);
            follower.Pause();
            Assert.AreEqual(second, follower.PlaybackId);
            follower.Resume();
            Frames(200);

            Assert.AreEqual(EPathFollowerState.Completed, follower.State);
            Assert.AreEqual(0UL, follower.PlaybackId);
            Assert.AreEqual(1, completed);
        }

        [Test]
        public void SeekAndSeekSegment_RefuseWhatTheyCannotReach()
        {
            PathData first = Line(10f, 2f);
            PathData second = _scene.CreatePath(PathMovementSettings.Speed(2f), EPathCurveType.Linear,
                new Vector3(10f, 0f, 0f), new Vector3(10f, 0f, 10f));
            MultiPathData sequence = _scene.CreateSequence();
            sequence.SetSegments(new[] { new PathSegmentAuthoring(first), new PathSegmentAuthoring(second) });
            PathFollower follower = CreateFollower();
            Assert.Throws<System.InvalidOperationException>(() => follower.Seek(0.5f), "Nothing plays yet.");

            follower.Play(PathPlaybackRequest.Single(first));
            Assert.Throws<System.ArgumentOutOfRangeException>(() => follower.Seek(float.NaN));
            Assert.Throws<System.InvalidOperationException>(() => follower.SeekSegment(0, 0.5f), "A single path has no segments to seek.");
            Assert.IsTrue(follower.Seek(2f), "Beyond the end is the end.");
            Assert.AreEqual(1f, follower.Progress);

            follower.Play(PathPlaybackRequest.Sequence(sequence));
            Assert.Throws<System.ArgumentOutOfRangeException>(() => follower.SeekSegment(2, 0f));
            Assert.Throws<System.ArgumentOutOfRangeException>(() => follower.SeekSegment(-1, 0f));
            Assert.Throws<System.ArgumentOutOfRangeException>(() => follower.SeekSegment(0, float.NaN));
            Assert.AreEqual(0f, follower.Progress, "A refused Seek changes nothing.");

            // The end of a segment is the start of the next one.
            Assert.IsTrue(follower.SeekSegment(0, 1f));
            Assert.AreEqual(1, follower.SegmentIndex);
            Assert.AreEqual(0f, follower.SegmentProgress);
            // The end of the last segment is the end of the route.
            Assert.IsTrue(follower.SeekSegment(1, 1f));
            Assert.AreEqual(1, follower.SegmentIndex);
            Assert.AreEqual(1f, follower.Progress);
        }
    }
}
