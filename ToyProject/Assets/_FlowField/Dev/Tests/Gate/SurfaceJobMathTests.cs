using System;
using NUnit.Framework;
using UnityEngine;

namespace Common.FlowField.Tests
{
    /// <summary>
    /// FlowFieldSurfaceJobMath rounds to float after every operation, as Burst
    /// computes a Surface2D job. Tests run as managed code, where Mono keeps a
    /// chain of float operations in double: the cell, dot and normalize cases
    /// are ones where the same arithmetic without the casts gives other bits
    /// (the expected bits are float rounding's). The normalize case is the
    /// escape direction of the sample scene's cell (10, 51), where an Editor
    /// bake that ran the job as managed code differed from the committed
    /// asset. The step case pins the rule only: Mono already rounds there.
    /// </summary>
    [TestFixture, Category("Gate"), Category(FlowFieldTestCategories.Fast)]
    internal sealed class SurfaceJobMathTests
    {
        [Test]
        public void CellCoordinateRoundsEachStep()
            => AssertBits(0xC0EE6665u, FlowFieldSurfaceJobMath.CellCoordinate(Float(0xC14B3333u), 17, Float(0x3E99999Au)),
                "cell 17 at origin -12.7, cell size 0.3");

        [Test]
        public void DotRoundsEachStep()
        {
            var value = new Vector3(Float(0xC02428F6u), Float(0x3E5C28F6u), Float(0xBF4E5604u));
            AssertBits(0x40E8CD81u, FlowFieldSurfaceJobMath.Dot(value, value), "the squared length");
        }

        [Test]
        public void NormalizeMatchesTheCommittedBake()
        {
            Vector3 escape = FlowFieldSurfaceJobMath.Normalize(new Vector3(1f, Float(0x3EB48902u), 0f));
            AssertBits(0x3F716E48u, escape.x, "x");
            AssertBits(0x3EAA42C1u, escape.y, "y");
            AssertBits(0x00000000u, escape.z, "z");
        }

        [Test]
        public void StepComparesTheRoundedDifference()
        {
            float left = Float(0x40202F35u);
            float right = Float(0x3E8633FFu);
            // Exactly the rounded difference: within it, though the exact one is a little more.
            Assert.That(FlowFieldSurfaceJobMath.WithinStep(left, right, Float(0x400F68B5u)), Is.True);
        }

        private static float Float(uint bits) => BitConverter.Int32BitsToSingle(unchecked((int)bits));

        private static void AssertBits(uint expected, float actual, string what)
        {
            uint bits = unchecked((uint)BitConverter.SingleToInt32Bits(actual));
            Assert.That(bits, Is.EqualTo(expected),
                what + ": " + actual.ToString("R") + " (0x" + bits.ToString("X8") + ") instead of "
                + Float(expected).ToString("R") + " (0x" + expected.ToString("X8") + ")");
        }
    }
}
