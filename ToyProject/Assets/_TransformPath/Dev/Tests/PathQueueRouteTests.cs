using System.Collections.Generic;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Common.TransformPath.Tests
{
    /// <summary>
    /// A queue and the route it runs on: the route changing, failing or going away,
    /// and members that play something else by then.
    /// </summary>
    public sealed class PathQueueRouteTests : PathDriverTestBase
    {
        [Test]
        public void SequenceQueue_KeepsMembersOnGeometryChange_ReleasesThemOnSegmentChange()
        {
            PathData first = Line(5f, 2f);
            PathData second = _scene.CreatePath(PathMovementSettings.Speed(2f), EPathCurveType.Linear,
                new Vector3(5f, 0f, 0f), new Vector3(9f, 0f, 0f));
            PathData third = _scene.CreatePath(PathMovementSettings.Speed(2f), EPathCurveType.Linear,
                new Vector3(5f, 0f, 0f), new Vector3(12f, 0f, 0f));
            var host = new GameObject("Sequence");
            _objects.Add(host);
            MultiPathData sequence = host.AddComponent<MultiPathData>();
            sequence.SetSegments(new[] { new PathSegmentAuthoring(first), new PathSegmentAuthoring(second) });
            QueuedPathManager manager = CreateManager(sequence);
            PathQueueMember member = CreateMember();
            var reasons = new List<EPathQueueLeaveReason>();
            member.QueueInvalidated += (_, reason) => reasons.Add(reason);
            member.StartQueuedPlayback(manager, PathPlaybackRequest.Sequence(sequence));
            Frames(10);

            // Only the geometry changes: the members keep their place.
            GetPoints(second)[1].position = new Vector3(10f, 0f, 0f);
            second.Rebuild();
            Frames(2);
            Assert.IsTrue(member.IsInQueue);
            Assert.IsEmpty(reasons);

            // Another path in a segment: the manager lets everyone go.
            sequence.SetSegments(new[] { new PathSegmentAuthoring(first), new PathSegmentAuthoring(third) });
            Frames(1);
            CollectionAssert.AreEqual(new[] { EPathQueueLeaveReason.ManagerReleased }, reasons);
            Assert.IsFalse(member.IsInQueue);
        }

        [Test]
        public void PausedMember_StopsWhenItsRouteGoesAway()
        {
            PathData path = Line(30f, 4f);
            QueuedPathManager manager = CreateManager(path);
            PathQueueMember member = CreateMember();
            var reasons = new List<EPathQueueLeaveReason>();
            member.QueueInvalidated += (_, reason) => reasons.Add(reason);
            member.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path));
            Frames(10);
            member.Follower.Pause();

            DestroyProvider(path);
            Frames(1);

            CollectionAssert.AreEqual(new[] { EPathQueueLeaveReason.ProviderInvalid }, reasons);
            Assert.AreEqual(EPathFollowerState.Ready, member.Follower.State);
        }

        [Test]
        public void FollowerOnAnotherRoute_KeepsPlaying_WhenTheQueueDropsIt()
        {
            PathData path = Line(30f, 4f);
            PathData other = Line(20f, 4f);
            QueuedPathManager manager = CreateManager(path);
            PathQueueMember member = CreateMember();
            var reasons = new List<EPathQueueLeaveReason>();
            member.QueueInvalidated += (_, reason) => reasons.Add(reason);
            member.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path));
            Frames(10);

            member.Follower.Play(PathPlaybackRequest.Single(other));
            Frames(1);

            CollectionAssert.AreEqual(new[] { EPathQueueLeaveReason.ProviderInvalid }, reasons);
            Assert.IsFalse(member.IsInQueue);
            Assert.AreEqual(EPathFollowerState.Moving, member.Follower.State);
            Assert.AreSame(other, member.Follower.CurrentProvider);
        }

        [Test]
        public void DefinitionChange_ReleasesOnlyMembersStillOnTheOldDefinition()
        {
            PathData path = Line(30f, 4f);
            QueuedPathManager manager = CreateManager(path);
            PathQueueMember restarted = CreateMember();
            PathQueueMember paused = CreateMember();
            var reasons = new List<string>();
            restarted.QueueInvalidated += (_, reason) => reasons.Add($"restarted {reason}");
            paused.QueueInvalidated += (_, reason) => reasons.Add($"paused {reason}");
            restarted.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path));
            paused.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path));
            restarted.Follower.Seek(0.4f);
            Frames(10);
            paused.Follower.Pause();

            path.MovementSettings = PathMovementSettings.Speed(6f);
            restarted.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path));
            Frames(1);

            CollectionAssert.AreEqual(new[] { "paused ManagerReleased" }, reasons);
            Assert.IsTrue(restarted.IsInQueue);
            Assert.AreEqual(EPathFollowerState.Moving, restarted.Follower.State);
            Assert.IsFalse(paused.IsInQueue);
            Assert.AreEqual(EPathFollowerState.Ready, paused.Follower.State);
        }

        [Test]
        public void GeometryChangingEveryFrame_StillLetsTheQueueMove()
        {
            PathData path = Line(30f, 4f);
            QueuedPathManager manager = CreateManager(path);
            PathQueueMember member = CreateMember();
            member.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path));
            Transform end = GetPoints(path)[1];

            for (int i = 1; i <= 60; i++)
            {
                end.position = new Vector3(30f + i * 0.01f, 0f, 0f);
                path.Rebuild();
                Frames(1);
            }

            Assert.IsTrue(member.IsInQueue);
            Assert.Greater(member.Follower.Progress, 0.05f);
        }

        [Test]
        public void StartRightAfterTheRouteIsDestroyed_StillReleasesTheOldMembersAsProviderInvalid()
        {
            PathData path = Line(30f, 4f);
            PathData next = Line(20f, 4f);
            QueuedPathManager manager = CreateManager(path);
            PathQueueMember old = CreateMember();
            var reasons = new List<EPathQueueLeaveReason>();
            old.QueueInvalidated += (_, reason) => reasons.Add(reason);
            old.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path));
            Frames(5);

            DestroyProvider(path);
            // Before the manager's next Queue phase.
            PathQueueMember newcomer = CreateMember();
            newcomer.StartQueuedPlayback(manager, PathPlaybackRequest.Single(next));

            CollectionAssert.AreEqual(new[] { EPathQueueLeaveReason.ProviderInvalid }, reasons);
            Assert.AreSame(next, manager.RouteProvider);
            Assert.IsTrue(newcomer.IsInQueue);
        }

        [Test]
        public void StartOnAnotherProviderThanTheInspectorRoute_ThrowsAndChangesNothing()
        {
            PathData template = Line(30f, 4f);
            Transform[] points = { template.transform.GetChild(0), template.transform.GetChild(1) };
            PathData other = Line(20f, 4f);
            var pathHost = new GameObject("Unbuilt Route");
            _objects.Add(pathHost);
            PathData inspectorRoute = pathHost.AddComponent<PathData>();
            var host = new GameObject("Queue");
            _objects.Add(host);
            QueuedPathManager manager = host.AddComponent<QueuedPathManager>();
            var serialized = new UnityEditor.SerializedObject(manager);
            serialized.FindProperty("_routeProviderObject").objectReferenceValue = inspectorRoute;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            manager.Initialize();
            _driver.Register(manager);
            // Points arrive later and nothing has asked the route to build yet.
            inspectorRoute.SetPathPoints(points);
            Assert.IsTrue(ReferenceEquals(manager.RouteProvider, null));
            PathQueueMember member = CreateMember();

            Assert.Throws<System.InvalidOperationException>(
                () => member.StartQueuedPlayback(manager, PathPlaybackRequest.Single(other)));

            Assert.IsTrue(ReferenceEquals(manager.RouteProvider, null));
            Assert.AreEqual(EPathFollowerState.Ready, member.Follower.State);
        }

        [Test]
        public void DestroyedRoute_StopsEveryMember_AndForgetsTheRoute()
        {
            PathData path = Line(30f, 4f);
            QueuedPathManager manager = CreateManager(path);
            PathQueueMember moving = CreateMember();
            PathQueueMember paused = CreateMember();
            var reasons = new List<EPathQueueLeaveReason>();
            moving.QueueInvalidated += (_, reason) => reasons.Add(reason);
            paused.QueueInvalidated += (_, reason) => reasons.Add(reason);
            moving.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path));
            moving.Follower.Seek(0.4f);
            paused.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path));
            Frames(10);
            paused.Follower.Pause();

            DestroyProvider(path);
            Frames(1);

            Assert.AreEqual(0, manager.MemberCount);
            Assert.IsFalse(moving.IsInQueue || paused.IsInQueue);
            Assert.AreEqual(EPathFollowerState.Ready, paused.Follower.State);
            Assert.IsTrue(ReferenceEquals(manager.RouteProvider, null));
            Assert.AreEqual(2, reasons.Count);
        }

        [Test]
        public void DefinitionChangeInACallback_ReleasesEveryMemberTheSameWay()
        {
            PathData path = Line(30f, 4f);
            PathEventSettingSO mark = _scene.CreateEvent("mark");
            _scene.SetEvents(path, (0.3f, mark));
            QueuedPathManager manager = CreateManager(path);
            PathQueueMember first = CreateMember();
            PathQueueMember second = CreateMember();
            var reasons = new List<EPathQueueLeaveReason>();
            first.QueueInvalidated += (_, reason) => reasons.Add(reason);
            second.QueueInvalidated += (_, reason) => reasons.Add(reason);
            first.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path));
            first.Follower.Seek(0.29f);
            second.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path));
            Frames(10);
            // Runs after the first follower's own move, before the second one moves.
            first.Follower.EventReached += _ => path.MovementSettings = PathMovementSettings.Speed(7f);

            Frames(30);

            CollectionAssert.AreEqual(
                new[] { EPathQueueLeaveReason.ManagerReleased, EPathQueueLeaveReason.ManagerReleased }, reasons);
        }

        [Test]
        public void ShapeThatThrowsForOneMember_StopsOnlyThatMember()
        {
            var host = new GameObject("Shape");
            _objects.Add(host);
            TestCircleShape shape = host.AddComponent<TestCircleShape>();
            shape.MovementSettings = PathMovementSettings.Speed(1f);
            QueuedPathManager manager = CreateManager(shape);
            PathQueueMember ahead = CreateMember();
            PathQueueMember behind = CreateMember();
            ahead.StartQueuedPlayback(manager, PathPlaybackRequest.Shape(shape));
            ahead.Follower.Seek(0.5f);
            behind.StartQueuedPlayback(manager, PathPlaybackRequest.Shape(shape));
            behind.Follower.Seek(0.1f);
            Frames(10);
            float length = shape.PathLength;

            // The new geometry throws only around the member ahead.
            shape.BreakBetween = new Vector2(0.45f * length, 0.6f * length);
            host.transform.position += Vector3.right;
            shape.Rebuild();
            LogAssert.Expect(LogType.Exception, new Regex("The test broke this shape"));
            _driver.Tick(1f / 60f, ++_frame);
            float progress = behind.Follower.Progress;
            Frames(10);

            Assert.AreEqual(EPathFollowerState.Ready, ahead.Follower.State);
            Assert.AreEqual(EPathFollowerState.Moving, behind.Follower.State);
            Assert.Greater(behind.Follower.Progress, progress);
            Assert.IsTrue(behind.IsInQueue);
        }

        [Test]
        public void InspectorRoute_BuildsOnTheFirstFrame_NotAtInitialize()
        {
            PathData path = _scene.CreatePath(PathMovementSettings.Speed(2f), EPathCurveType.Linear,
                Vector3.zero, new Vector3(10f, 0f, 0f));
            Transform[] points = { path.transform.GetChild(0), path.transform.GetChild(1) };
            var host = new GameObject("Queue");
            _objects.Add(host);
            var pathHost = new GameObject("Unbuilt Path");
            _objects.Add(pathHost);
            PathData unbuilt = pathHost.AddComponent<PathData>();
            QueuedPathManager manager = host.AddComponent<QueuedPathManager>();
            var serialized = new UnityEditor.SerializedObject(manager);
            serialized.FindProperty("_routeProviderObject").objectReferenceValue = unbuilt;
            serialized.ApplyModifiedPropertiesWithoutUndo();

            // No points yet: nothing is built or logged.
            manager.Initialize();
            _driver.Register(manager);
            Assert.IsNull(manager.RouteProvider);

            unbuilt.SetPathPoints(points);
            Frames(1);

            Assert.AreSame(unbuilt, manager.RouteProvider);
        }

        [Test]
        public void StartOnAnotherRoute_AfterTheRouteIsDestroyed_ThrowsBeforeReleasingMembers()
        {
            PathData inspectorRoute = Line(30f, 4f);
            PathData runtimeRoute = Line(30f, 4f);
            PathData other = Line(30f, 4f);
            QueuedPathManager manager = CreateManager(runtimeRoute);
            typeof(QueuedPathManager)
                .GetField("_routeProviderObject", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                .SetValue(manager, inspectorRoute);
            PathQueueMember queued = CreateMember();
            var reasons = new List<EPathQueueLeaveReason>();
            queued.QueueInvalidated += (member, reason) => reasons.Add(reason);
            queued.StartQueuedPlayback(manager, PathPlaybackRequest.Single(runtimeRoute));
            Frames(5);
            DestroyProvider(runtimeRoute);
            PathQueueMember starter = CreateMember();

            Assert.Throws<System.InvalidOperationException>(
                () => starter.StartQueuedPlayback(manager, PathPlaybackRequest.Single(other)));
            Assert.AreEqual(1, manager.MemberCount);
            Assert.IsEmpty(reasons);

            Frames(1);
            Assert.AreEqual(0, manager.MemberCount);
            CollectionAssert.AreEqual(new[] { EPathQueueLeaveReason.ProviderInvalid }, reasons);
        }

        [Test]
        public void ManagerReleasedOrRouteDestroyedInACompletedListener_LetsTheMemberLeaveAsCompleted()
        {
            PathData released = Line(3f, 4f);
            QueuedPathManager releasedManager = CreateManager(released);
            PathQueueMember first = CreateMember();
            PathData destroyed = Line(3f, 4f);
            QueuedPathManager destroyedManager = CreateManager(destroyed);
            PathQueueMember second = CreateMember();
            var reasons = new List<EPathQueueLeaveReason>();
            first.QueueInvalidated += (member, reason) => reasons.Add(reason);
            second.QueueInvalidated += (member, reason) => reasons.Add(reason);
            first.Follower.Completed += () => releasedManager.Release();
            second.Follower.Completed += () => DestroyProvider(destroyed);
            first.StartQueuedPlayback(releasedManager, PathPlaybackRequest.Single(released));
            second.StartQueuedPlayback(destroyedManager, PathPlaybackRequest.Single(destroyed));

            Frames(90);

            Assert.AreEqual(EPathPlaybackEnd.Completed, first.Follower.LastPlaybackEnd);
            Assert.AreEqual(EPathPlaybackEnd.Completed, second.Follower.LastPlaybackEnd);
            Assert.IsFalse(first.IsInQueue || second.IsInQueue);
            Assert.IsEmpty(reasons);
        }

        [Test]
        public void ReleasingTheManager_ReportsProviderInvalidForAMemberAlreadyOnAnotherRoute()
        {
            PathData route = Line(30f, 3f);
            PathData other = Line(30f, 3f);
            QueuedPathManager manager = CreateManager(route);
            PathQueueMember member = CreateMember();
            var reasons = new List<EPathQueueLeaveReason>();
            member.QueueInvalidated += (m, reason) => reasons.Add(reason);
            member.StartQueuedPlayback(manager, PathPlaybackRequest.Single(route));
            Frames(20);

            // No Queue phase between the two: the release reports what that phase would.
            member.Follower.Play(PathPlaybackRequest.Single(other));
            manager.Release();

            CollectionAssert.AreEqual(new[] { EPathQueueLeaveReason.ProviderInvalid }, reasons);
            Assert.AreSame(other, member.Follower.CurrentProvider);
            Assert.AreEqual(EPathFollowerState.Moving, member.Follower.State);
        }

        [Test]
        public void RouteAndManagerGoneTogether_MembersLeaveAsProviderInvalid()
        {
            PathData path = Line(30f, 4f);
            QueuedPathManager manager = CreateManager(path);
            PathQueueMember member = CreateMember();
            var reasons = new List<EPathQueueLeaveReason>();
            member.QueueInvalidated += (_, reason) => reasons.Add(reason);
            member.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path));
            Frames(10);

            // Destroyed in one frame, the route first: no Queue phase saw it go.
            DestroyProvider(path);
            manager.Release();

            CollectionAssert.AreEqual(new[] { EPathQueueLeaveReason.ProviderInvalid }, reasons);
        }

        [Test]
        public void ConfigureRoute_AfterTheOldRouteFailed_MembersLeaveAsProviderInvalid()
        {
            PathData old = Line(30f, 4f);
            PathData next = Line(30f, 4f);
            QueuedPathManager manager = CreateManager(old);
            PathQueueMember member = CreateMember();
            var reasons = new List<EPathQueueLeaveReason>();
            member.QueueInvalidated += (_, reason) => reasons.Add(reason);
            member.StartQueuedPlayback(manager, PathPlaybackRequest.Single(old));
            Frames(10);

            // The old route fails with no Queue phase before the new one is set.
            Object.DestroyImmediate(GetPoints(old)[1].gameObject);
            LogAssert.Expect(LogType.Error, new Regex("could not build"));
            old.Rebuild();
            manager.ConfigureRoute(next);

            CollectionAssert.AreEqual(new[] { EPathQueueLeaveReason.ProviderInvalid }, reasons);
        }

        [Test]
        public void InspectorRouteWaitingForRuntimePoints_LogsNothingUntilItHasThem()
        {
            var host = new GameObject("Queue");
            _objects.Add(host);
            var pathHost = new GameObject("Runtime Points");
            _objects.Add(pathHost);
            PathData waiting = pathHost.AddComponent<PathData>();
            QueuedPathManager manager = host.AddComponent<QueuedPathManager>();
            var serialized = new UnityEditor.SerializedObject(manager);
            serialized.FindProperty("_routeProviderObject").objectReferenceValue = waiting;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            manager.Initialize();
            _driver.Register(manager);

            // Frames before the points arrive build nothing, so nothing fails or logs.
            Frames(3);
            LogAssert.NoUnexpectedReceived();
            Assert.IsNull(manager.RouteProvider);

            waiting.SetControlPoints(new[] { Vector3.zero, new Vector3(10f, 0f, 0f) });
            Frames(1);
            Assert.AreSame(waiting, manager.RouteProvider);
        }
    }
}
