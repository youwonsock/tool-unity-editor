using System.Collections.Generic;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Common.TransformPath.Tests
{
    /// <summary>Joining, waiting in and leaving a queue.</summary>
    public sealed class PathQueueMemberTests : PathDriverTestBase
    {
        [Test]
        public void PausedMember_StaysAnObstacle()
        {
            PathData path = Line(30f, 4f);
            QueuedPathManager manager = CreateManager(path);
            PathQueueMember leader = CreateMember();
            PathQueueMember follower = CreateMember();
            leader.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path));
            follower.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path));
            leader.Follower.Seek(0.3f);
            follower.Follower.Seek(0.1f);
            Frames(30);

            leader.Follower.Pause();
            Frames(300);
            float settled = follower.Follower.Progress;
            Frames(60);

            float gap = (leader.Follower.Progress - follower.Follower.Progress) * 30f;
            Assert.AreEqual(EPathFollowerState.Paused, leader.Follower.State);
            Assert.GreaterOrEqual(gap, PathConstants.DEFAULT_QUEUE_SPACING - 0.01f);
            // Held behind the paused leader, not passing through it.
            Assert.AreEqual(settled, follower.Follower.Progress, 1e-5f);
        }

        [Test]
        public void LoopingMember_StopsAtTheSeam_ThenWaitsForTheQueue()
        {
            PathData path = Line(10f, 9f);
            QueuedPathManager manager = CreateManager(path);
            PathQueueMember member = CreateMember();
            member.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path, true));
            member.Follower.Seek(0.95f);
            int epoch = member.Follower.MotionEpoch;
            for (int i = 0; i < 120 && member.Follower.MotionEpoch == epoch; i++)
                Frames(1);

            // The frame that crossed the seam dropped its remaining time there.
            Assert.AreEqual(epoch + 1, member.Follower.MotionEpoch);
            Assert.AreEqual(0f, member.Follower.Progress, 1e-5f);
            Frames(3);
            Assert.AreEqual(0f, member.Follower.Progress, 1e-5f);
            Frames(60);
            Assert.Greater(member.Follower.Progress, 0.05f);
        }

        [Test]
        public void SeekingMember_WaitsTheRestartDelay_ThenMovesOn()
        {
            PathData path = Line(30f, 4f);
            QueuedPathManager manager = CreateManager(path);
            PathQueueMember member = CreateMember();
            member.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path));
            Frames(30);
            Assert.Greater(member.Follower.Progress, 0f);

            member.Follower.Seek(0.5f);
            // One frame short of the default restart delay.
            Frames(Mathf.RoundToInt(PathConstants.DEFAULT_RESUME_DELAY * 60f) - 1);
            Assert.AreEqual(0.5f, member.Follower.Progress, 1e-5f);
            Frames(30);

            Assert.Greater(member.Follower.Progress, 0.5f);
        }

        [Test]
        public void InvalidQueuedRequest_LeavesTheMemberWhereItWas()
        {
            PathData path = Line(30f, 4f);
            QueuedPathManager first = CreateManager(path);
            var otherHost = new GameObject("Other Queue");
            _objects.Add(otherHost);
            QueuedPathManager other = otherHost.AddComponent<QueuedPathManager>();
            other.Initialize();
            _driver.Register(other);
            PathQueueMember member = CreateMember();
            member.StartQueuedPlayback(first, PathPlaybackRequest.Single(path));
            Frames(30);
            float progress = member.Follower.Progress;

            // A default movement has no value in range.
            Assert.Throws<System.ArgumentOutOfRangeException>(() => member.StartQueuedPlayback(
                other, PathPlaybackRequest.Aggregate(path, default(PathMovementSettings))));

            Assert.IsNull(other.RouteProvider);
            Assert.IsTrue(member.IsInQueue);
            Assert.AreEqual(1, first.MemberCount);
            Frames(30);
            Assert.Greater(member.Follower.Progress, progress);
        }

        [Test]
        public void MemberMovedOrCopiedUnderAnotherManager_StartsInThatManager()
        {
            PathData first = Line(10f, 2f);
            PathData second = Line(12f, 2f);
            QueuedPathManager firstManager = CreateManager(first);
            QueuedPathManager secondManager = CreateManager(second);
            PathQueueMember member = CreateMember();
            member.transform.SetParent(firstManager.transform);
            WakeMember(member);
            // Read and used under the first manager, so a cache taken by either would show below.
            Assert.AreSame(firstManager, member.Manager);
            Assert.IsTrue(member.StartQueuedPlayback(PathPlaybackRequest.Single(first)));
            Assert.AreSame(firstManager, member.ActiveManager);

            member.transform.SetParent(secondManager.transform);
            Assert.AreSame(secondManager, member.Manager);
            Assert.IsTrue(member.StartQueuedPlayback(PathPlaybackRequest.Single(second)));
            Assert.AreSame(secondManager, member.ActiveManager);

            member.transform.SetParent(firstManager.transform);
            GameObject copyHost = Object.Instantiate(member.gameObject, secondManager.transform);
            _objects.Add(copyHost);
            var copy = copyHost.GetComponent<PathQueueMember>();
            copy.Follower.Initialize();
            _driver.Register(copy.Follower);
            Assert.AreSame(secondManager, copy.Manager);
            Assert.IsTrue(copy.StartQueuedPlayback(PathPlaybackRequest.Single(second)));
            Assert.AreSame(secondManager, copy.ActiveManager);
        }

        [Test]
        public void MemberTakenOutFromUnderItsManager_HasNoManagerToStartIn()
        {
            PathData path = Line(10f, 2f);
            QueuedPathManager manager = CreateManager(path);
            PathQueueMember member = CreateMember();
            member.transform.SetParent(manager.transform);
            WakeMember(member);
            member.transform.SetParent(null);

            Assert.IsNull(member.Manager);
            var error = Assert.Throws<System.InvalidOperationException>(
                () => member.StartQueuedPlayback(PathPlaybackRequest.Single(path)));
            StringAssert.Contains("has no manager", error.Message);
            Assert.AreEqual(EPathFollowerState.Ready, member.Follower.State);
        }

        [Test]
        public void StartWithANullManager_ThrowsForTheArgument()
        {
            PathData path = Line(10f, 2f);
            PathQueueMember member = CreateMember();

            var error = Assert.Throws<System.ArgumentNullException>(
                () => member.StartQueuedPlayback(null, PathPlaybackRequest.Single(path)));
            Assert.AreEqual("manager", error.ParamName);
            Assert.AreEqual(EPathFollowerState.Ready, member.Follower.State);
        }

        [Test]
        public void InactiveMemberUnderAManager_NamesItAndSaysThatItIsInactive()
        {
            PathData path = Line(10f, 2f);
            QueuedPathManager manager = CreateManager(path);
            PathQueueMember member = CreateMember();
            member.transform.SetParent(manager.transform);
            member.gameObject.SetActive(false);

            Assert.AreSame(manager, member.Manager);
            var error = Assert.Throws<System.InvalidOperationException>(
                () => member.StartQueuedPlayback(PathPlaybackRequest.Single(path)));
            StringAssert.Contains("must be active and enabled", error.Message);

            manager.gameObject.SetActive(false);
            member.gameObject.SetActive(true);
            error = Assert.Throws<System.InvalidOperationException>(
                () => member.StartQueuedPlayback(PathPlaybackRequest.Single(path)));
            StringAssert.Contains("must be active and enabled", error.Message);
        }

        [Test]
        public void DisabledMember_CannotJoin()
        {
            PathData path = Line(30f, 4f);
            QueuedPathManager manager = CreateManager(path);
            PathQueueMember member = CreateMember();
            member.enabled = false;

            Assert.Throws<System.InvalidOperationException>(
                () => member.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path)));
            Assert.AreEqual(0, manager.MemberCount);
            Assert.AreEqual(EPathFollowerState.Ready, member.Follower.State);
        }

        [Test]
        public void DestroyedMember_LeavesAndFreesItsFollower()
        {
            PathData path = Line(30f, 4f);
            QueuedPathManager manager = CreateManager(path);
            PathQueueMember gone = CreateMember();
            PathQueueMember behind = CreateMember();
            gone.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path));
            gone.Follower.Seek(0.5f);
            behind.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path));
            behind.Follower.Seek(0.4f);
            PathFollower freed = gone.Follower;
            gone.Hold();
            Frames(30);

            DestroyMember(gone);
            Frames(30);

            Assert.AreEqual(1, manager.MemberCount);
            Assert.Greater(freed.Progress, 0.5f);
        }

        [Test]
        public void PausedMember_ReportsBlocked()
        {
            PathData path = Line(30f, 4f);
            QueuedPathManager manager = CreateManager(path);
            PathQueueMember member = CreateMember();
            int blocked = 0;
            member.Blocked += _ => blocked++;
            member.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path));
            Frames(30);
            blocked = 0;

            member.Follower.Pause();
            Frames(2);

            Assert.IsTrue(member.IsBlocked);
            Assert.AreEqual(1, blocked);
        }

        [Test]
        public void DisabledFollower_CannotJoin()
        {
            PathData path = Line(30f, 4f);
            QueuedPathManager manager = CreateManager(path);
            PathQueueMember member = CreateMember();
            member.Follower.enabled = false;

            Assert.Throws<System.InvalidOperationException>(
                () => member.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path)));
            Assert.AreEqual(0, manager.MemberCount);
            Assert.AreEqual(EPathFollowerState.Ready, member.Follower.State);
        }

        [Test]
        public void MembersRestartedFromCompleted_TakeTurnsWithThoseWaitingAtTheStart()
        {
            // Six members with 1.5 m spacing do not fit on 6 m, so some wait at the start.
            PathData path = Line(6f, 4f);
            QueuedPathManager manager = CreateManager(path);
            var members = new PathQueueMember[6];
            var laps = new int[members.Length];
            for (int i = 0; i < members.Length; i++)
            {
                PathQueueMember member = CreateMember();
                int index = i;
                member.Follower.Completed += () =>
                {
                    laps[index]++;
                    member.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path));
                };
                members[i] = member;
            }
            foreach (PathQueueMember member in members)
                member.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path));

            Frames(1800);

            // A restart goes behind the members already waiting instead of passing them again.
            foreach (int lap in laps)
                Assert.GreaterOrEqual(lap, 3);
        }

        [Test]
        public void FreePlaybackWithADisabledFollower_ThrowsAndKeepsTheMemberInTheQueue()
        {
            PathData path = Line(30f, 4f);
            QueuedPathManager manager = CreateManager(path);
            PathQueueMember member = CreateMember();
            member.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path));
            Frames(5);
            member.Follower.enabled = false;

            Assert.Throws<System.InvalidOperationException>(
                () => member.StartFreePlayback(PathPlaybackRequest.Single(path)));
            Assert.IsTrue(member.IsInQueue);
        }

        [Test]
        public void HoldMadeInCompleted_WaitsAtTheNextQueuedStart()
        {
            PathData path = Line(3f, 4f);
            QueuedPathManager manager = CreateManager(path);
            PathQueueMember member = CreateMember();
            member.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path));
            bool held = false;
            member.Follower.Completed += () =>
            {
                if (held)
                    return;
                held = true;
                member.Hold();
            };
            for (int i = 0; i < 300 && !held; i++)
                Frames(1);
            Frames(2);

            Assert.IsFalse(member.IsInQueue);
            Assert.IsTrue(member.IsHeld);
            member.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path));
            Frames(30);
            Assert.AreEqual(0f, member.Follower.Progress);
            Assert.IsTrue(member.IsBlocked);

            member.ReleaseHold();
            Frames(60);
            Assert.Greater(member.Follower.Progress, 0f);
        }

        [Test]
        public void RestartInPlace_IsListedBehindTheOthersAtOnce()
        {
            PathData path = Line(3f, 4f);
            QueuedPathManager manager = CreateManager(path);
            PathQueueMember lapper = CreateMember();
            PathQueueMember other = CreateMember();
            lapper.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path));
            other.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path));
            Frames(5);
            lapper.Follower.Seek(0.6f);
            PathQueueMember leader = null;
            lapper.Follower.Completed += () => lapper.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path));
            lapper.Follower.Completed += () => leader ??= manager.GetMember(0);
            for (int i = 0; i < 300 && leader == null; i++)
                Frames(1);

            Assert.AreSame(other, leader);
            Assert.AreSame(lapper, manager.GetMember(1));
        }

        [Test]
        public void QueueSignals_PairBlockedAndResumed_AndLeaveEndsAWaitAtOnce()
        {
            PathData path = Line(30f, 3f);
            QueuedPathManager manager = CreateManager(path);
            PathQueueMember member = CreateMember();
            var log = new List<string>();
            float speed = -1f;
            member.Blocked += m => log.Add("blocked");
            member.Resumed += m => log.Add("resumed");
            member.SpeedChanged += (m, multiplier) => speed = multiplier;
            member.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path));
            Frames(240);

            // A start waits for the first result and the restart delay, then eases up to full speed.
            CollectionAssert.AreEqual(new[] { "blocked", "resumed" }, log);
            Assert.AreEqual(1f, speed);

            log.Clear();
            member.Hold();
            CollectionAssert.IsEmpty(log, "A Hold's notice comes with the next Tick.");
            Frames(1);
            CollectionAssert.AreEqual(new[] { "blocked" }, log);
            Assert.AreEqual(0f, speed);
            member.ReleaseHold();
            Frames(240);
            CollectionAssert.AreEqual(new[] { "blocked", "resumed" }, log);
            Assert.AreEqual(1f, speed);

            member.Hold();
            Frames(1);
            log.Clear();
            member.Leave();
            CollectionAssert.AreEqual(new[] { "resumed" }, log);
            Assert.AreEqual(1f, speed);
            Assert.IsFalse(member.IsHeld);
        }

        [Test]
        public void MemberWithMinimumSpeedZero_ReachesTheGapAndIsBlocked()
        {
            foreach (float length in new[] { 5f, 10f, 30f })
            {
                PathData path = Line(length, 3f);
                QueuedPathManager manager = CreateManager(path);
                manager.MinSpeedMultiplier = 0f;
                var serialized = new UnityEditor.SerializedObject(manager);
                serialized.FindProperty("_slowdownCurve").animationCurveValue = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);
                serialized.ApplyModifiedPropertiesWithoutUndo();
                PathQueueMember leader = CreateMember();
                PathQueueMember member = CreateMember();
                leader.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path));
                leader.Follower.Seek(0.6f);
                leader.Hold();
                member.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path));
                member.Follower.Seek(0.1f);
                Frames(900);
                float settled = member.Follower.Progress;
                Frames(10);

                Assert.AreEqual(settled, member.Follower.Progress, 1e-7f, $"Not stopped yet at length {length}");
                Assert.IsTrue(manager.TryGetMemberStatus(member, out PathQueueStatus status));
                Assert.IsTrue(status.IsBlocked, $"Status not blocked at length {length}");
                Assert.IsTrue(member.IsBlocked, $"Member not blocked at length {length}");
            }
        }

        [Test]
        public void MemberStoppedAtTheGap_IsBlocked_WhateverTheRouteLength()
        {
            var random = new System.Random(7);
            foreach (float length in new[] { 30f, 75f, 500f, 1000f })
            {
                foreach (bool sequence in new[] { false, true })
                {
                    for (int trial = 0; trial < 5; trial++)
                    {
                        PathProviderBehaviour route;
                        PathPlaybackRequest request;
                        if (sequence)
                        {
                            PathData first = Line(length * 0.5f, 10f);
                            PathData second = _scene.CreatePath(PathMovementSettings.Speed(10f), EPathCurveType.Linear,
                                new Vector3(length * 0.5f, 0f, 0f), new Vector3(length, 0f, 0f));
                            MultiPathData joined = _scene.CreateSequence();
                            joined.SetSegments(new[] { new PathSegmentAuthoring(first), new PathSegmentAuthoring(second) });
                            route = joined;
                            request = PathPlaybackRequest.Sequence(joined);
                        }
                        else
                        {
                            PathData path = Line(length, 10f);
                            route = path;
                            request = PathPlaybackRequest.Single(path);
                        }
                        QueuedPathManager manager = CreateManager(route);
                        PathQueueMember leader = CreateMember();
                        PathQueueMember member = CreateMember();
                        float at = 0.3f + (float)random.NextDouble() * 0.6f;
                        leader.StartQueuedPlayback(manager, request);
                        leader.Follower.Seek(at);
                        leader.Hold();
                        member.StartQueuedPlayback(manager, request);
                        member.Follower.Seek(at - 5f / length);
                        Frames(900);
                        float settled = member.Follower.Progress;
                        Frames(10);

                        string label = $"length {length}, sequence {sequence}, leader at {at}";
                        Assert.AreEqual(settled, member.Follower.Progress, 1e-7f, "Not stopped yet: " + label);
                        Assert.IsTrue(manager.TryGetMemberStatus(member, out PathQueueStatus status), label);
                        Assert.IsTrue(status.IsBlocked, "Status not blocked: " + label);
                        Assert.IsTrue(member.IsBlocked, "Member not blocked: " + label);
                    }
                }
            }
        }

        [Test]
        public void MemberThatLeftQuietly_DoesNotReportItsOldWaitLater()
        {
            PathData path = Line(60f, 3f);
            QueuedPathManager manager = CreateManager(path);
            var log = new List<string>();
            PathQueueMember Watched(string label, float at)
            {
                PathQueueMember created = CreateMember();
                created.Blocked += _ => log.Add(label + " blocked");
                created.Resumed += _ => log.Add(label + " resumed");
                created.SpeedChanged += (_, value) => log.Add($"{label} speed {value:F2}");
                created.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path));
                created.Follower.Seek(at);
                return created;
            }
            PathQueueMember free = Watched("free", 0.5f);
            PathQueueMember rejoined = Watched("rejoined", 0.3f);
            PathQueueMember stopped = Watched("stopped", 0.1f);
            Frames(240);
            free.Hold();
            rejoined.Hold();
            stopped.Hold();
            Frames(1);
            CollectionAssert.IsSubsetOf(new[] { "free blocked", "rejoined blocked", "stopped blocked" }, log);
            Assert.IsTrue(free.IsInQueue && rejoined.IsInQueue && stopped.IsInQueue);

            // Disabled while waiting: each leaves without a Resumed. Stopped: it leaves as Stopped.
            DisableMember(free);
            free.enabled = true;
            DisableMember(rejoined);
            rejoined.enabled = true;
            stopped.Follower.Stop();
            Frames(1);
            log.Clear();

            free.StartFreePlayback(PathPlaybackRequest.Single(path));
            stopped.Leave();
            CollectionAssert.IsEmpty(log, "A wait that ended quietly is not reported later.");

            // A new wait is reported as one.
            rejoined.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path));
            Frames(1);
            CollectionAssert.Contains(log, "rejoined blocked");
        }

        // In the second case the listener also writes the member's limit again
        // after its Seek, which must not undo the Seek's wait.
        [TestCase(false)]
        [TestCase(true)]
        public void SeekInAQueueListener_WaitsBeforeMoving(bool alsoReleasesHold)
        {
            PathData path = Line(100f, 3f);
            QueuedPathManager manager = CreateManager(path);
            PathQueueMember ahead = CreateMember();
            PathQueueMember member = CreateMember();
            ahead.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path));
            ahead.Follower.Seek(0.5f);
            ahead.Hold();
            member.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path));
            member.Follower.Seek(0.2f);
            Frames(120);
            member.Hold();
            Frames(30);
            float sought = -1f;
            member.Resumed += m =>
            {
                if (sought >= 0f)
                    return;
                sought = 0.1f;
                m.Follower.Seek(sought);
                if (alsoReleasesHold)
                    m.ReleaseHold();
            };

            member.ReleaseHold();
            for (int i = 0; i < 180 && sought < 0f; i++)
                Frames(1);

            // Resumed runs after the Queue phase and before the move: the Seek waits as a start would.
            Assert.AreEqual(0.1f, sought);
            Assert.AreEqual(sought, member.Follower.Progress, 1e-6f);
            Frames(1);
            Assert.AreEqual(sought, member.Follower.Progress, 1e-6f);
        }


        [Test]
        public void MaxProgress_StopsTheMemberThere_WithoutCompletingOrLeaving()
        {
            PathData path = Line(10f, 10f);
            QueuedPathManager manager = CreateManager(path);
            PathQueueMember member = CreateMember();
            int completed = 0;
            member.Follower.Completed += () => completed++;

            member.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path), 0.4f);
            Frames(180);

            Assert.AreEqual(0.4f, member.Follower.Progress, 1e-4f);
            Assert.AreEqual(EPathFollowerState.Moving, member.Follower.State);
            Assert.AreEqual(0, completed);
            Assert.IsTrue(member.IsInQueue);
            Assert.Throws<System.ArgumentOutOfRangeException>(() =>
                member.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path), float.NaN));
            Assert.AreEqual(0.4f, member.Follower.Progress, 1e-4f, "A request that throws changes nothing.");
        }

        // A leader held at half way and a member 2.25 behind it: inside the slowdown range, short of the gap.
        private PathQueueMember BehindAHeldLeader(out QueuedPathManager manager)
        {
            PathData path = Line(30f, 4f);
            manager = CreateManager(path);
            PathQueueMember leader = CreateMember();
            leader.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path).StartingAt(0.5f));
            leader.Hold();
            PathQueueMember member = CreateMember();
            member.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path).StartingAt(0.425f));
            return member;
        }

        [Test]
        public void GradualSlowdown_OnTheMember_DecidesWhetherItSlowsBeforeTheGap()
        {
            PathQueueMember slowing = BehindAHeldLeader(out QueuedPathManager manager);
            Frames(1);
            Assert.IsTrue(manager.TryGetMemberStatus(slowing, out PathQueueStatus status));
            // Half way through the slowdown range: half way between the minimum multiplier and 1.
            Assert.AreEqual(0.55f, status.SpeedMultiplier, 1e-3f);

            PathQueueMember steady = BehindAHeldLeader(out manager);
            steady.EnableGradualSlowdown = false;
            Frames(1);
            Assert.IsTrue(manager.TryGetMemberStatus(steady, out status));
            Assert.AreEqual(1f, status.SpeedMultiplier);
        }

        [Test]
        public void OvertakeProtection_OnTheMember_DecidesWhetherItsProgressIsCapped()
        {
            PathQueueMember capped = BehindAHeldLeader(out QueuedPathManager manager);
            Frames(1);
            Assert.IsTrue(manager.TryGetMemberStatus(capped, out PathQueueStatus status));
            // The leader's progress less the spacing of 1.5 on a path of 30.
            Assert.AreEqual(0.45f, status.MaxProgress, 1e-5f);

            PathQueueMember free = BehindAHeldLeader(out manager);
            free.EnableOvertakeProtection = false;
            Frames(1);
            Assert.IsTrue(manager.TryGetMemberStatus(free, out status));
            Assert.AreEqual(1f, status.MaxProgress);
        }

        [Test]
        public void CurrentSpeedMultiplier_IsWhatSpeedChangedLastReported()
        {
            PathQueueMember member = BehindAHeldLeader(out _);
            float reported = -1f;
            member.SpeedChanged += (_, multiplier) => reported = multiplier;

            Frames(60);

            Assert.GreaterOrEqual(reported, 0f, "SpeedChanged never came.");
            Assert.AreEqual(reported, member.CurrentSpeedMultiplier);
            Assert.Less(member.CurrentSpeedMultiplier, 1f);
        }

        [Test]
        public void SpacingSettings_RefuseValuesOutsideTheirRange()
        {
            PathData path = Line(30f, 4f);
            QueuedPathManager manager = CreateManager(path);
            PathQueueMember member = CreateMember();

            Assert.Throws<System.ArgumentOutOfRangeException>(() => manager.DefaultSpacing = -0.1f);
            Assert.Throws<System.ArgumentOutOfRangeException>(() => manager.DefaultSpacing = float.NaN);
            Assert.Throws<System.ArgumentOutOfRangeException>(() => manager.SlowdownRange = -1f);
            Assert.Throws<System.ArgumentOutOfRangeException>(() => manager.SlowdownRange = float.PositiveInfinity);
            Assert.Throws<System.ArgumentOutOfRangeException>(() => manager.MinSpeedMultiplier = 1.5f);
            Assert.Throws<System.ArgumentOutOfRangeException>(() => manager.MinSpeedMultiplier = -0.5f);
            Assert.Throws<System.ArgumentOutOfRangeException>(() => member.ActorSpacing = -1f);
            Assert.AreEqual(PathConstants.DEFAULT_QUEUE_SPACING, manager.DefaultSpacing);

            manager.DefaultSpacing = 0f;
            manager.SlowdownRange = 0f;
            manager.MinSpeedMultiplier = 1f;
            member.ActorSpacing = 2.5f;
            Assert.AreEqual(0f, manager.DefaultSpacing);
            Assert.AreEqual(0f, manager.SlowdownRange);
            Assert.AreEqual(1f, manager.MinSpeedMultiplier);
            Assert.AreEqual(2.5f, member.ActorSpacing);
        }

        [Test]
        public void ManagerWithInvalidSerializedSettings_ReportsThemOnce_AndTakesNoMember()
        {
            PathData path = Line(30f, 4f);
            var host = new GameObject("Broken Queue");
            _objects.Add(host);
            QueuedPathManager manager = host.AddComponent<QueuedPathManager>();
            var serialized = new UnityEditor.SerializedObject(manager);
            serialized.FindProperty("_defaultSpacing").floatValue = -1f;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            PathQueueMember member = CreateMember();

            LogAssert.Expect(LogType.Error, new Regex("QueuedPathManager 'Broken Queue': Default spacing must be finite and non-negative"));
            manager.Initialize();
            manager.Initialize();

            Assert.IsFalse(manager.IsInitialized);
            Assert.Throws<System.InvalidOperationException>(() =>
                member.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path)));
            Assert.AreEqual(0UL, member.Follower.PlaybackId);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void GetMember_OutsideTheLine_Throws_AndRouteRevisionFollowsTheRoute()
        {
            PathData path = Line(30f, 4f);
            QueuedPathManager manager = CreateManager(path);
            PathQueueMember member = CreateMember();
            member.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path));
            Frames(1);

            Assert.AreSame(member, manager.GetMember(0));
            Assert.Throws<System.ArgumentOutOfRangeException>(() => manager.GetMember(1));
            Assert.Throws<System.ArgumentOutOfRangeException>(() => manager.GetMember(-1));
            Assert.AreEqual(path.Revision, manager.RouteRevision);

            path.transform.GetChild(1).position = new Vector3(40f, 0f, 0f);
            path.Rebuild();
            Frames(1);
            Assert.AreEqual(path.Revision, manager.RouteRevision);
            Assert.IsTrue(member.IsInQueue, "A geometry change keeps the member.");
        }
    }
}
