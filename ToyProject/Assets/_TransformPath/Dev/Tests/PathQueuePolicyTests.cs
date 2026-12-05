using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace Common.TransformPath.Tests
{
    /// <summary>A spacing policy: the gap it decides, and what it may do while the manager walks its line.</summary>
    public sealed class PathQueuePolicyTests : PathDriverTestBase
    {
        [Test]
        public void SpacingPolicy_DecidesTheGap_FromTheMembersOwnSpacing()
        {
            PathData path = Line(30f, 4f);
            QueuedPathManager manager = CreateManager(path);
            PathQueueMember leader = CreateMember();
            PathQueueMember follower = CreateMember();
            follower.UseManagerSpacing = false;
            follower.ActorSpacing = 1f;
            float resolvedForFollower = -1f;
            manager.SpacingPolicy = CreatePolicy("Double Gap", (member, ahead, resolved) =>
            {
                if (member == follower)
                    resolvedForFollower = resolved;
                return ahead == leader ? resolved * 2f : resolved;
            });
            leader.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path));
            follower.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path));
            leader.Follower.Seek(0.3f);
            follower.Follower.Seek(0.1f);
            Frames(30);

            leader.Follower.Pause();
            Frames(300);

            Assert.AreEqual(1f, resolvedForFollower);
            Assert.IsTrue(manager.TryGetMemberStatus(follower, out PathQueueStatus status));
            Assert.AreEqual(2f, status.Spacing);
            float gap = (leader.Follower.Progress - follower.Follower.Progress) * 30f;
            Assert.AreEqual(2f, gap, 0.05f);
        }

        [Test]
        public void SpacingPolicy_InvalidSpacing_StopsTheManagerFrameWithThePolicyName()
        {
            PathData path = Line(30f, 4f);
            QueuedPathManager manager = CreateManager(path);
            PathQueueMember member = CreateMember();
            manager.SpacingPolicy = CreatePolicy("Broken Gap", (_, __, ___) => float.NaN);
            member.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path));

            var error = Assert.Throws<System.InvalidOperationException>(
                () => manager.Tick(EPathTickPhase.Queue, 1f / 60f, ++_frame));

            StringAssert.Contains("Broken Gap", error.Message);
        }

        [Test]
        public void SpacingPolicy_CannotChangeTheLineItIsAskedAbout()
        {
            PathData path = Line(30f, 4f);
            QueuedPathManager manager = CreateManager(path);
            PathQueueMember member = CreateMember();
            manager.SpacingPolicy = CreatePolicy("Leaving Gap", (asked, _, resolved) =>
            {
                asked.Leave();
                return resolved;
            });
            member.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path));

            var error = Assert.Throws<System.InvalidOperationException>(
                () => manager.Tick(EPathTickPhase.Queue, 1f / 60f, ++_frame));

            StringAssert.Contains("spacing policy runs", error.Message);
            Assert.IsTrue(member.IsInQueue);
            Assert.AreEqual(1, manager.MemberCount);
            manager.SpacingPolicy = null;
            Frames(30);
            Assert.Greater(member.Follower.Progress, 0f);
        }

        [Test]
        public void PolicyThatDisablesAMember_RemovesItAfterTheLine()
        {
            PathData path = Line(30f, 4f);
            QueuedPathManager manager = CreateManager(path);
            PathQueueMember leader = CreateMember();
            PathQueueMember disabled = CreateMember();
            PathQueueMember behind = CreateMember();
            leader.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path));
            leader.Follower.Seek(0.6f);
            disabled.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path));
            disabled.Follower.Seek(0.4f);
            behind.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path));
            behind.Follower.Seek(0.2f);
            bool done = false;
            manager.SpacingPolicy = CreatePolicy("Disabler", (member, ahead, spacing) =>
            {
                if (!done && ReferenceEquals(member, disabled))
                {
                    done = true;
                    DisableMember(disabled);
                }
                return spacing;
            });

            Frames(2);

            Assert.IsTrue(done);
            Assert.IsFalse(disabled.IsInQueue);
            Assert.AreEqual(2, manager.MemberCount);
            Assert.AreSame(leader, manager.GetMember(0));
            Assert.AreSame(behind, manager.GetMember(1));
            Assert.IsTrue(manager.TryGetMemberStatus(behind, out PathQueueStatus status));
            Assert.AreSame(leader, status.Ahead);
        }

        [Test]
        public void PolicyThatReleasesTheManager_ReleasesTheMembersAfterTheLine()
        {
            PathData path = Line(30f, 4f);
            QueuedPathManager manager = CreateManager(path);
            PathQueueMember leader = CreateMember();
            PathQueueMember behind = CreateMember();
            var reasons = new List<EPathQueueLeaveReason>();
            leader.QueueInvalidated += (member, reason) => reasons.Add(reason);
            behind.QueueInvalidated += (member, reason) => reasons.Add(reason);
            leader.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path));
            leader.Follower.Seek(0.5f);
            behind.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path));
            bool released = false;
            // What a disable or destroy from inside the policy runs.
            manager.SpacingPolicy = CreatePolicy("Releaser", (member, ahead, spacing) =>
            {
                if (!released)
                {
                    released = true;
                    manager.Release();
                }
                return spacing;
            });

            Frames(2);

            Assert.IsTrue(released);
            Assert.IsFalse(manager.IsInitialized);
            Assert.AreEqual(0, manager.MemberCount);
            Assert.IsFalse(leader.IsInQueue || behind.IsInQueue);
            CollectionAssert.AreEqual(
                new[] { EPathQueueLeaveReason.ManagerReleased, EPathQueueLeaveReason.ManagerReleased }, reasons);
        }

        [Test]
        public void PolicyThatDisablesAndEnablesTheManager_ReleasesTheMembers_AndStaysUsable()
        {
            PathData path = Line(30f, 4f);
            QueuedPathManager manager = CreateManager(path);
            PathQueueMember first = CreateMember();
            var reasons = new List<EPathQueueLeaveReason>();
            first.QueueInvalidated += (member, reason) => reasons.Add(reason);
            first.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path));
            bool toggled = false;
            // What SetActive(false) then SetActive(true) from inside the policy runs.
            manager.SpacingPolicy = CreatePolicy("Toggler", (member, ahead, spacing) =>
            {
                if (!toggled)
                {
                    toggled = true;
                    manager.Release();
                    manager.Initialize();
                }
                return spacing;
            });

            Frames(2);

            Assert.IsTrue(toggled);
            Assert.IsTrue(manager.IsInitialized);
            Assert.AreEqual(0, manager.MemberCount);
            CollectionAssert.AreEqual(new[] { EPathQueueLeaveReason.ManagerReleased }, reasons);
            PathQueueMember next = CreateMember();
            Assert.IsTrue(next.StartQueuedPlayback(manager, PathPlaybackRequest.Single(path)));
            Frames(1);
            Assert.IsTrue(next.IsInQueue);
        }

        private TestSpacingPolicy CreatePolicy(string name,
            System.Func<PathQueueMember, PathQueueMember, float, float> rule)
        {
            var policy = ScriptableObject.CreateInstance<TestSpacingPolicy>();
            policy.name = name;
            policy.Rule = rule;
            _assets.Add(policy);
            return policy;
        }
    }
}
