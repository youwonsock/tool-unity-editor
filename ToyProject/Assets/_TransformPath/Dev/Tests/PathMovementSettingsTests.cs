using NUnit.Framework;
using UnityEngine;

namespace Common.TransformPath.Tests
{
    /// <summary>PathMovementSettings on its own: its time curve and what it keeps of it.</summary>
    public sealed class PathMovementSettingsTests : PathBoundaryIsolatedTest
    {
        [Test]
        public void TimeCurve_InverseMatchesEvaluation()
        {
            var movement = PathMovementSettings.Time(2f, AnimationCurve.EaseInOut(0f, 0f, 1f, 1f));

            foreach (float progress in new[] { 0.1f, 0.5f, 0.9f })
                Assert.AreEqual(progress, movement.EvaluateProgress(movement.InverseProgress(progress)), 1e-4f);
        }

        [Test]
        public void MovementSettings_KeepTheirOwnCurve()
        {
            var curve = AnimationCurve.Linear(0f, 0f, 1f, 1f);
            var movement = PathMovementSettings.Time(2f, curve);
            curve.MoveKey(1, new Keyframe(1f, 0.5f));

            Assert.AreEqual(1f, movement.EvaluateProgress(1f), 1e-5f);
            Assert.IsTrue(movement.TryValidate(out _));
        }

        private static PathMovementSettings Timed(params Keyframe[] keys) =>
            PathMovementSettings.Time(2f, new AnimationCurve(keys));

        [Test]
        public void TimeCurve_MustRunFromZeroToOneWithoutGoingBack()
        {
            Assert.IsFalse(Timed(new Keyframe(0f, 0.5f), new Keyframe(1f, 1f)).TryValidate(out string error));
            StringAssert.Contains("must start at 0", error);

            Assert.IsFalse(Timed(new Keyframe(0f, 0f), new Keyframe(0.3f, 0.9f), new Keyframe(0.6f, 0.2f), new Keyframe(1f, 1f))
                .TryValidate(out error));
            StringAssert.Contains("non-decreasing", error);

            Assert.IsFalse(Timed(new Keyframe(0f, 0f), new Keyframe(1f, 0.5f)).TryValidate(out error));
            StringAssert.Contains("must end at 1", error);

            Assert.IsFalse(Timed(new Keyframe(0f, 0f, float.NaN, 0f), new Keyframe(1f, 1f)).TryValidate(out error));
            StringAssert.Contains("keys must be finite", error);

            // No curve at all is the straight line.
            Assert.IsTrue(PathMovementSettings.Time(2f, new AnimationCurve()).TryValidate(out error));
            Assert.IsTrue(PathMovementSettings.Time(2f).TryValidate(out error));
            Assert.AreEqual(0.25f, PathMovementSettings.Time(2f).EvaluateProgress(0.25f));
        }

        [Test]
        public void Validate_NamesTheKindOfMistake()
        {
            Assert.Throws<System.ArgumentOutOfRangeException>(() => PathMovementSettings.Speed(0f).Validate("movement"));
            Assert.Throws<System.ArgumentOutOfRangeException>(() => PathMovementSettings.Speed(10000f).Validate("movement"));
            Assert.Throws<System.ArgumentOutOfRangeException>(() => PathMovementSettings.Time(float.NaN).Validate("movement"));
            Assert.Throws<System.ArgumentOutOfRangeException>(() =>
                new PathMovementSettings((EPathMoveType)7, 1f).Validate("movement"));
            // A curve that is wrong is not a value out of range.
            System.ArgumentException curve = Assert.Throws<System.ArgumentException>(() =>
                Timed(new Keyframe(0f, 0f), new Keyframe(1f, 0.5f)).Validate("movement"));
            Assert.IsNotInstanceOf<System.ArgumentOutOfRangeException>(curve);
            Assert.DoesNotThrow(() => PathMovementSettings.Speed(0.001f).Validate("movement"));
            Assert.DoesNotThrow(() => PathMovementSettings.Time(9999f).Validate("movement"));
        }

        [Test]
        public void CopyTimeCurve_GivesACopy_AndNothingForASpeed()
        {
            PathMovementSettings timed = PathMovementSettings.Time(2f, AnimationCurve.EaseInOut(0f, 0f, 1f, 1f));
            float before = timed.EvaluateProgress(0.25f);

            AnimationCurve copy = timed.CopyTimeCurve();
            copy.MoveKey(1, new Keyframe(1f, 0.1f));

            Assert.AreEqual(2, copy.length);
            Assert.AreEqual(before, timed.EvaluateProgress(0.25f));
            Assert.AreNotSame(copy, timed.CopyTimeCurve());
            Assert.IsNull(PathMovementSettings.Speed(3f).CopyTimeCurve());
            Assert.AreEqual(EPathMoveType.SpeedBased, PathMovementSettings.Speed(3f).MoveType);
            Assert.AreEqual(3f, PathMovementSettings.Speed(3f).Value);
        }
    }
}
