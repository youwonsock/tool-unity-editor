using UnityEngine;

namespace Common.FlowField
{
    /// <summary>
    /// The float arithmetic of the Surface2D jobs, rounded to float after
    /// every operation. Burst computes each float operation in float. The
    /// Editor runs a job as managed code until Burst has compiled it, or
    /// while Burst is off, and Mono keeps a chain of float operations in
    /// double until it stores the result, so the two could end one ulp apart
    /// and a bake could depend on which one ran. The casts change nothing in
    /// Burst and make Mono round as Burst does: a build or a bake gives the
    /// same bits on either path. The Volume3D jobs compute in integers or in
    /// explicit doubles and need none of this.
    /// </summary>
    internal static class FlowFieldSurfaceJobMath
    {
        // Vector3.kEpsilon, the threshold of Vector3.normalized.
        internal const float NormalizeEpsilon = 0.00001f;

        internal static float Dot(Vector3 a, Vector3 b)
            => (float)((float)((float)(a.x * b.x) + (float)(a.y * b.y)) + (float)(a.z * b.z));

        internal static Vector3 Subtract(Vector3 a, Vector3 b)
            => new Vector3((float)(a.x - b.x), (float)(a.y - b.y), (float)(a.z - b.z));

        /// <summary>The arithmetic of Vector3.normalized: zero below its epsilon.</summary>
        internal static Vector3 Normalize(Vector3 value)
        {
            float length = (float)System.Math.Sqrt(Dot(value, value));
            return length > NormalizeEpsilon
                ? new Vector3((float)(value.x / length), (float)(value.y / length), (float)(value.z / length))
                : Vector3.zero;
        }

        /// <summary><paramref name="step"/> - normal * dot / normalSqr, in that order.</summary>
        internal static Vector3 RemoveAlong(Vector3 step, Vector3 normal, float dot, float normalSqr)
            => new Vector3(
                (float)(step.x - (float)((float)(normal.x * dot) / normalSqr)),
                (float)(step.y - (float)((float)(normal.y * dot) / normalSqr)),
                (float)(step.z - (float)((float)(normal.z * dot) / normalSqr)));

        /// <summary>The centre of cell <paramref name="index"/> on one axis: origin + (index * cellSize + cellSize * 0.5).</summary>
        internal static float CellCoordinate(float origin, int index, float cellSize)
            => (float)(origin + (float)((float)(index * cellSize) + (float)(cellSize * 0.5f)));

        internal static Vector3 CellCenter(Vector3 origin, int x, int z, float cellSize, float height)
            => new Vector3(CellCoordinate(origin.x, x, cellSize), height, CellCoordinate(origin.z, z, cellSize));

        /// <summary>Whether two ground heights are within <paramref name="maxStep"/> of each other.</summary>
        internal static bool WithinStep(float left, float right, float maxStep)
            => System.Math.Abs((float)(left - right)) <= maxStep;
    }
}
