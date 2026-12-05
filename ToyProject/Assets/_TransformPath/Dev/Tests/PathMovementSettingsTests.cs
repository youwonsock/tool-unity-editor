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
    }
}
