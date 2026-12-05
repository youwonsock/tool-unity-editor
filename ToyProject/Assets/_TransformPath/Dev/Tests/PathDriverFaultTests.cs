using System;
using NUnit.Framework;
using UnityEngine;

namespace Common.TransformPath.Tests
{
    /// <summary>The driver keeps one object's exception from the rest of the frame.</summary>
    public sealed class PathDriverFaultTests : PathDriverTestBase
    {
        private sealed class ThrowingTickable : IPathRuntimeTickable
        {
            public bool Throw = true;
            public bool ThrowInCleanup;
            public int Ticks;
            public int Cleanups;

            public EPathTickPhases Phases => EPathTickPhases.Movement;
            public ulong PlaybackId => 0UL;

            public void Tick(EPathTickPhase phase, float deltaTime, int frameId)
            {
                Ticks++;
                if (Throw)
                    throw new InvalidOperationException("The test broke this tick.");
            }

            public void OnTickFault()
            {
                Cleanups++;
                if (ThrowInCleanup)
                    throw new InvalidOperationException("The test broke this cleanup.");
            }
        }

        private void Tick() => _driver.Tick(1f / 60f, ++_frame);

        [Test]
        public void ThrowingObject_IsReportedAndCleanedUp_WhileTheOthersTick()
        {
            var broken = new ThrowingTickable();
            _driver.Register(broken);
            PathFollower follower = CreateFollower();
            follower.Play(PathPlaybackRequest.Single(Line(10f, 2f)));

            Tick();

            Assert.AreEqual(1, _driver.Faults.Count);
            StringAssert.Contains("The test broke this tick", _driver.Faults[0].Message);
            Assert.AreEqual(1, broken.Cleanups);
            // Registered after the broken object, and still moved in the same frame.
            Assert.Greater(follower.Progress, 0f);
        }

        [Test]
        public void Faults_HoldOnlyTheLastTick()
        {
            var broken = new ThrowingTickable();
            _driver.Register(broken);
            Tick();
            Assert.AreEqual(1, _driver.Faults.Count);

            broken.Throw = false;
            Tick();

            Assert.AreEqual(0, _driver.Faults.Count);
            Assert.AreEqual(2, broken.Ticks);
            Assert.AreEqual(1, broken.Cleanups);
        }

        [Test]
        public void CleanupThatThrows_DoesNotHideTheFaultOrStopTheFrame()
        {
            var broken = new ThrowingTickable { ThrowInCleanup = true };
            var healthy = new ThrowingTickable { Throw = false };
            _driver.Register(broken);
            _driver.Register(healthy);

            Assert.DoesNotThrow(Tick);

            Assert.AreEqual(1, _driver.Faults.Count);
            StringAssert.Contains("The test broke this tick", _driver.Faults[0].Message);
            Assert.AreEqual(1, healthy.Ticks);
        }

        [Test]
        public void UnregisteredObject_IsNoLongerTicked()
        {
            var item = new ThrowingTickable { Throw = false };
            _driver.Register(item);
            Tick();

            _driver.Unregister(item);
            Tick();

            Assert.AreEqual(1, item.Ticks);
        }

        [Test]
        public void FollowerWhoseShapeThrows_StopsAlone_AndTheOtherFollowerMovesOn()
        {
            var host = new GameObject("Shape");
            _objects.Add(host);
            TestCircleShape shape = host.AddComponent<TestCircleShape>();
            shape.MovementSettings = PathMovementSettings.Speed(1f);
            shape.Rebuild();
            float length = shape.PathLength;
            PathFollower onShape = CreateFollower();
            PathFollower onLine = CreateFollower();
            onShape.Play(PathPlaybackRequest.Shape(shape));
            onLine.Play(PathPlaybackRequest.Single(Line(10f, 2f)));
            Frames(5);
            float lineProgress = onLine.Progress;

            // Both ends still build; the shape throws where the follower moves to next.
            shape.BreakBetween = new Vector2(0.001f * length, 0.9f * length);
            Tick();

            Assert.AreEqual(1, _driver.Faults.Count);
            StringAssert.Contains("The test broke this shape", _driver.Faults[0].Message);
            Assert.AreEqual(EPathFollowerState.Ready, onShape.State);
            Assert.AreEqual(0UL, onShape.PlaybackId);
            Assert.AreEqual(EPathFollowerState.Moving, onLine.State);
            Assert.Greater(onLine.Progress, lineProgress);

            // The stopped follower is idle now, so the next frame has nothing to report.
            Tick();
            Assert.AreEqual(0, _driver.Faults.Count);
        }
    }
}
