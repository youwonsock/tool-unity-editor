using System.Collections.Generic;
using UnityEngine;

namespace Common.TransformPath
{
    /// <summary>Temporary collections owned by one geometry builder.</summary>
    internal sealed class PathGeometryBuildBuffer
    {
        public readonly List<Vector3> ControlPoints = new List<Vector3>();
        public readonly List<Vector3> BuildPoints = new List<Vector3>();
        public readonly List<float> SegmentDistances = new List<float>();
        public readonly List<Vector3> SplineControlPoints = new List<Vector3>();
    }

    /// <summary>
    /// Shared pure geometry algorithms for runtime paths and editor previews.
    /// Cache ownership and Unity lifecycle remain with the caller.
    /// </summary>
    internal static class PathGeometryUtility
    {
        /// <summary>
        /// Samples a curve through the control points. The caller passes at
        /// least two finite points: PathData.CopyControlPoints and
        /// SetControlPoints check them before anything reaches here.
        /// When the samples come out as <paramref name="published"/> holds them
        /// already, that polyline is the result and nothing is allocated.
        /// </summary>
        public static bool TryBuild(
            IReadOnlyList<Vector3> controlPoints,
            EPathCurveType curveType,
            int segmentCount,
            PathGeometryBuildBuffer buffer,
            PathPolyline published,
            out PathPolyline result,
            out string error)
        {
            result = null;
            if (segmentCount < PathConstants.MIN_PATH_POINTS)
            {
                error = "Segment count must be at least two.";
                return false;
            }

            buffer.ControlPoints.Clear();
            buffer.ControlPoints.AddRange(controlPoints);
            buffer.BuildPoints.Clear();
            buffer.SegmentDistances.Clear();
            buffer.SplineControlPoints.Clear();

            // Asked of the control points, not of the samples: on one spot the approximating
            // spline still puts its samples a rounding error apart, and a hundred of those
            // add up to a length that looks real.
            if (!SpansMoreThanASpot(buffer.ControlPoints))
            {
                error = NO_LENGTH_ERROR;
                return false;
            }

            switch (curveType)
            {
                case EPathCurveType.Linear:
                    GenerateLinearPath(buffer, segmentCount);
                    break;
                case EPathCurveType.SplineApproximating:
                    GenerateSplinePath(buffer, segmentCount);
                    break;
                case EPathCurveType.SplineInterpolating:
                    GenerateCatmullRomPath(buffer, segmentCount, false);
                    break;
                case EPathCurveType.SplineInterpolatingCentripetal:
                    GenerateCatmullRomPath(buffer, segmentCount, true);
                    break;
                default:
                    error = "Curve type is invalid.";
                    return false;
            }

            if (buffer.BuildPoints.Count < PathConstants.MIN_PATH_POINTS)
            {
                error = "Geometry generation produced too few points.";
                return false;
            }

            if (published != null && published.IsSameAs(buffer.BuildPoints))
            {
                result = published;
                error = null;
                return true;
            }

            Vector3[] points = buffer.BuildPoints.ToArray();
            float[] cumulativeDistances = CalculateCumulativeDistances(points);
            float length = cumulativeDistances[cumulativeDistances.Length - 1];
            if (!PathValueUtility.IsFinite(length) || length <= PathConstants.EPSILON)
            {
                error = NO_LENGTH_ERROR;
                return false;
            }

            result = new PathPolyline(points, cumulativeDistances);
            error = null;
            return true;
        }

        private const string NO_LENGTH_ERROR = "Path control points must produce a measurable path length.";

        // Fewer than two points is for the generators to refuse in their own words.
        private static bool SpansMoreThanASpot(List<Vector3> controlPoints)
        {
            if (controlPoints.Count < PathConstants.MIN_PATH_POINTS)
                return true;

            Vector3 first = controlPoints[0];
            for (int i = 1; i < controlPoints.Count; i++)
            {
                Vector3 offset = controlPoints[i] - first;
                // A point that is not finite is not on the spot; the length check reports it.
                if (!(offset.sqrMagnitude <= PathConstants.EPSILON * PathConstants.EPSILON))
                    return true;
            }
            return false;
        }

        public static float[] CalculateCumulativeDistances(Vector3[] pathPoints)
        {
            if (pathPoints == null || pathPoints.Length == 0)
                return new float[0];

            float[] distances = new float[pathPoints.Length];
            for (int i = 1; i < pathPoints.Length; i++)
                distances[i] = distances[i - 1] + Vector3.Distance(pathPoints[i - 1], pathPoints[i]);
            return distances;
        }

        /// <summary>
        /// Finds the last index whose value is at or before the distance, in an
        /// ascending array of segment starts or of cumulative point distances.
        /// </summary>
        public static int FindSegmentStartIndex(float[] starts, float targetDistance)
        {
            if (starts == null || starts.Length == 0)
                return 0;

            int low = 0;
            int high = starts.Length - 1;
            while (low < high)
            {
                int middle = low + (high - low + 1) / 2;
                if (starts[middle] <= targetDistance)
                    low = middle;
                else
                    high = middle - 1;
            }

            return low;
        }

        public static bool AreSamePoints(
            IReadOnlyList<Vector3> left,
            IReadOnlyList<Vector3> right)
        {
            if (left == null || right == null || left.Count != right.Count)
                return false;
            for (int i = 0; i < left.Count; i++)
            {
                if (left[i] != right[i])
                    return false;
            }

            return true;
        }

        // Every control point is a vertex, so corners are kept exactly. Each
        // edge gets a share of the samples by its length, at least one.
        private static void GenerateLinearPath(
            PathGeometryBuildBuffer buffer,
            int segmentCount)
        {
            List<Vector3> points = buffer.ControlPoints;
            float totalDistance = 0f;
            for (int i = 0; i < points.Count - 1; i++)
            {
                float distance = Vector3.Distance(points[i], points[i + 1]);
                buffer.SegmentDistances.Add(distance);
                totalDistance += distance;
            }

            buffer.BuildPoints.Add(points[0]);
            if (totalDistance <= 0f)
            {
                // TryBuild reports the missing length.
                buffer.BuildPoints.Add(points[points.Count - 1]);
                return;
            }
            for (int i = 0; i < buffer.SegmentDistances.Count; i++)
            {
                float edge = buffer.SegmentDistances[i];
                if (edge <= Mathf.Epsilon)
                    continue;
                int steps = Mathf.Max(1, Mathf.RoundToInt(segmentCount * edge / totalDistance));
                for (int step = 1; step < steps; step++)
                    buffer.BuildPoints.Add(Vector3.Lerp(points[i], points[i + 1], step / (float)steps));
                buffer.BuildPoints.Add(points[i + 1]);
            }
        }

        private static void GenerateSplinePath(
            PathGeometryBuildBuffer buffer,
            int segmentCount)
        {
            PrepareControlPoints(buffer);
            for (int i = 0; i <= segmentCount; i++)
                buffer.BuildPoints.Add(GetBSplinePoint(buffer, (float)i / segmentCount));

            buffer.BuildPoints[0] = buffer.ControlPoints[0];
            buffer.BuildPoints[buffer.BuildPoints.Count - 1] =
                buffer.ControlPoints[buffer.ControlPoints.Count - 1];
        }

        // Chords per segment that measure its length before the samples are shared out.
        private const int LENGTH_ESTIMATE_STEPS = 16;

        // As in Linear, every control point is a sample and each segment gets a share of
        // the samples by its length, at least one, so a short segment next to long ones
        // does not take as many samples as they do. The length is measured along the
        // curve, so a segment that bends, or overshoots as the uniform curve does between
        // unevenly spaced points, gets samples for the distance it really covers. Within a
        // segment the samples are even in t. A segment that covers no distance gets none.
        private static void GenerateCatmullRomPath(
            PathGeometryBuildBuffer buffer,
            int segmentCount,
            bool centripetal)
        {
            PrepareControlPoints(buffer);
            List<Vector3> points = buffer.ControlPoints;
            List<Vector3> spline = buffer.SplineControlPoints;
            float totalLength = 0f;
            for (int i = 0; i < points.Count - 1; i++)
            {
                float length = EstimateCatmullRomLength(spline, i, centripetal);
                buffer.SegmentDistances.Add(length);
                totalLength += length;
            }

            buffer.BuildPoints.Add(points[0]);
            for (int i = 0; i < buffer.SegmentDistances.Count; i++)
            {
                float length = buffer.SegmentDistances[i];
                if (length <= PathConstants.EPSILON)
                    continue;
                int steps = Mathf.Max(1, Mathf.RoundToInt(segmentCount * length / totalLength));
                for (int step = 1; step < steps; step++)
                    buffer.BuildPoints.Add(EvaluateCatmullRom(spline, i, step / (float)steps, centripetal));
                buffer.BuildPoints.Add(points[i + 1]);
            }

            // Skipping a last segment that covers no distance would end the samples on the
            // point before it, so the last sample is always the last control point. With
            // every segment skipped, TryBuild then judges the length.
            int last = buffer.BuildPoints.Count - 1;
            if (last == 0)
                buffer.BuildPoints.Add(points[points.Count - 1]);
            else
                buffer.BuildPoints[last] = points[points.Count - 1];
        }

        private static float EstimateCatmullRomLength(
            List<Vector3> spline,
            int segment,
            bool centripetal)
        {
            float length = 0f;
            Vector3 previous = spline[segment + 1];
            for (int step = 1; step <= LENGTH_ESTIMATE_STEPS; step++)
            {
                Vector3 point = EvaluateCatmullRom(
                    spline, segment, step / (float)LENGTH_ESTIMATE_STEPS, centripetal);
                length += Vector3.Distance(previous, point);
                previous = point;
            }
            return length;
        }

        // Segment i runs from control point i to i + 1; the padded list is one longer
        // at the front, so its four points start at index i.
        private static Vector3 EvaluateCatmullRom(
            List<Vector3> spline,
            int segment,
            float t,
            bool centripetal)
        {
            Vector3 p0 = spline[segment];
            Vector3 p1 = spline[segment + 1];
            Vector3 p2 = spline[segment + 2];
            Vector3 p3 = spline[segment + 3];
            return centripetal
                ? CalculateCentripetalCatmullRom(p0, p1, p2, p3, t)
                : CalculateCatmullRom(p0, p1, p2, p3, t);
        }

        private static void PrepareControlPoints(PathGeometryBuildBuffer buffer)
        {
            buffer.SplineControlPoints.Clear();
            buffer.SplineControlPoints.Add(
                buffer.ControlPoints[0] + buffer.ControlPoints[0] - buffer.ControlPoints[1]);
            for (int i = 0; i < buffer.ControlPoints.Count; i++)
                buffer.SplineControlPoints.Add(buffer.ControlPoints[i]);

            int last = buffer.ControlPoints.Count - 1;
            buffer.SplineControlPoints.Add(
                buffer.ControlPoints[last]
                + buffer.ControlPoints[last]
                - buffer.ControlPoints[last - 1]);
        }

        private static Vector3 GetBSplinePoint(
            PathGeometryBuildBuffer buffer,
            float t)
        {
            int segmentCount = buffer.SplineControlPoints.Count - 3;
            float scaled = t * segmentCount;
            int index = Mathf.Min(Mathf.FloorToInt(scaled), segmentCount - 1);
            return CalculateBSpline(
                buffer.SplineControlPoints[index],
                buffer.SplineControlPoints[index + 1],
                buffer.SplineControlPoints[index + 2],
                buffer.SplineControlPoints[index + 3],
                scaled - index);
        }

        private static Vector3 CalculateBSpline(
            Vector3 p0,
            Vector3 p1,
            Vector3 p2,
            Vector3 p3,
            float t)
        {
            const float ONE_SIXTH = 1f / 6f;
            float t2 = t * t;
            float t3 = t2 * t;
            float b0 = ONE_SIXTH * (1f - t) * (1f - t) * (1f - t);
            float b1 = ONE_SIXTH * (3f * t3 - 6f * t2 + 4f);
            float b2 = ONE_SIXTH * (-3f * t3 + 3f * t2 + 3f * t + 1f);
            float b3 = ONE_SIXTH * t3;
            return b0 * p0 + b1 * p1 + b2 * p2 + b3 * p3;
        }

        private static Vector3 CalculateCatmullRom(
            Vector3 p0,
            Vector3 p1,
            Vector3 p2,
            Vector3 p3,
            float t)
        {
            float t2 = t * t;
            float t3 = t2 * t;
            return 0.5f * (2f * p1
                + (-p0 + p2) * t
                + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2
                + (-p0 + 3f * p1 - 3f * p2 + p3) * t3);
        }

        // Centripetal Catmull–Rom (alpha 0.5): each knot interval is the square root of
        // its chord, so short segments next to long ones neither overshoot nor loop. This
        // is the Hermite form of the Barry–Goldman recursion, with both tangents scaled
        // from the knot interval of this segment to the unit interval of t.
        private static Vector3 CalculateCentripetalCatmullRom(
            Vector3 p0,
            Vector3 p1,
            Vector3 p2,
            Vector3 p3,
            float t)
        {
            float chord = Vector3.Distance(p1, p2);
            // A segment between coincident points covers no distance, so the builder
            // gives it no samples; this keeps the division below safe for any caller.
            if (chord <= PathConstants.EPSILON)
                return p1;
            float dt1 = Mathf.Sqrt(chord);
            float dt0 = NeighbourKnotInterval(p0, p1, dt1);
            float dt2 = NeighbourKnotInterval(p2, p3, dt1);

            Vector3 m1 = ((p1 - p0) / dt0 - (p2 - p0) / (dt0 + dt1) + (p2 - p1) / dt1) * dt1;
            Vector3 m2 = ((p2 - p1) / dt1 - (p3 - p1) / (dt1 + dt2) + (p3 - p2) / dt2) * dt1;
            float t2 = t * t;
            float t3 = t2 * t;
            return (2f * t3 - 3f * t2 + 1f) * p1
                + (t3 - 2f * t2 + t) * m1
                + (-2f * t3 + 3f * t2) * p2
                + (t3 - t2) * m2;
        }

        // A neighbour on the same point gives no direction; it takes this segment's
        // interval. The same EPSILON as the segment's own chord decides it, so points
        // that are coincident for one segment are coincident for its neighbours too.
        // Without that, a neighbour just outside a smaller limit would turn the tangent
        // from half the chord to almost zero and bend the segment.
        private static float NeighbourKnotInterval(Vector3 a, Vector3 b, float ownInterval)
        {
            float chord = Vector3.Distance(a, b);
            return chord <= PathConstants.EPSILON ? ownInterval : Mathf.Sqrt(chord);
        }
    }
}
