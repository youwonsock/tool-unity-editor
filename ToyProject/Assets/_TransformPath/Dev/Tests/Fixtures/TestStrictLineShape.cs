using System;
using UnityEngine;

namespace Common.TransformPath.Tests
{
    /// <summary>
    /// A straight line along +X that throws for any distance outside 0..Length, as a
    /// shape that indexes an array by distance would.
    /// </summary>
    public sealed class TestStrictLineShape : PathShapeProvider
    {
        public float Length = 1f;

        private float _length;

        protected override bool TryPrepare(out float length, out bool shapeChanged, out string error)
        {
            shapeChanged = Length != _length;
            _length = Length;
            length = Length;
            error = null;
            return true;
        }

        protected override Vector3 Evaluate(float distance)
        {
            if (distance < 0f || distance > _length)
                throw new ArgumentOutOfRangeException(nameof(distance), $"{distance:R} is outside 0..{_length:R}.");
            return Vector3.right * distance;
        }
    }
}
