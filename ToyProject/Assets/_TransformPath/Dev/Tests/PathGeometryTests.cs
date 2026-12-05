using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace Common.TransformPath.Tests
{
    public sealed class PathGeometryTests : PathBoundaryIsolatedTest
    {
        private static PathPolyline Build(EPathCurveType curve, int segments, params Vector3[] points)
        {
            Assert.IsTrue(PathGeometryUtility.TryBuild(points, curve, segments, new PathGeometryBuildBuffer(), null,
                out PathPolyline polyline, out string error), error);
            return polyline;
        }

        [Test]
        public void Polyline_SamplesEndpointsAndInterpolatesByDistance()
        {
            PathPolyline line = Build(EPathCurveType.Linear, 10, Vector3.zero, new Vector3(10f, 0f, 0f));

            Assert.AreEqual(10f, line.Length, 1e-4f);
            Assert.AreEqual(Vector3.zero, line.Sample(-1f));
            Assert.AreEqual(new Vector3(10f, 0f, 0f), line.Sample(2f));
            Assert.AreEqual(2.5f, line.Sample(0.25f).x, 1e-4f);
            Assert.AreEqual(7.25f, line.SampleDistance(7.25f).x, 1e-4f);
        }

        [Test]
        public void Polyline_SkipsZeroLengthSamples()
        {
            var polyline = new PathPolyline(
                new[] { Vector3.zero, Vector3.zero, new Vector3(4f, 0f, 0f) },
                new[] { 0f, 0f, 4f });

            Assert.AreEqual(1f, polyline.SampleDistance(1f).x, 1e-5f);
            Assert.AreEqual(Vector3.zero, polyline.Sample(0f));
        }

        [TestCase(EPathCurveType.Linear)]
        [TestCase(EPathCurveType.SplineApproximating)]
        [TestCase(EPathCurveType.SplineInterpolating)]
        [TestCase(EPathCurveType.SplineInterpolatingCentripetal)]
        public void EveryCurve_StartsAndEndsOnItsControlPoints(EPathCurveType curve)
        {
            Vector3[] points = { Vector3.zero, new Vector3(5f, 0f, 0f), new Vector3(5f, 0f, 5f), new Vector3(0f, 2f, 5f) };
            PathPolyline polyline = Build(curve, 100, points);

            Assert.AreEqual(points[0], polyline.Sample(0f));
            Assert.AreEqual(points[3], polyline.Sample(1f));
        }

        [Test]
        public void SegmentSearch_FindsLastStartAtOrBeforeDistance()
        {
            float[] starts = { 0f, 2f, 2f, 5f };

            Assert.AreEqual(0, PathGeometryUtility.FindSegmentStartIndex(starts, 1.9f));
            Assert.AreEqual(2, PathGeometryUtility.FindSegmentStartIndex(starts, 2f));
            Assert.AreEqual(3, PathGeometryUtility.FindSegmentStartIndex(starts, 9f));
        }

        // 7 samples spread by distance alone would put none on the corner and cut it.
        [Test]
        public void Linear_KeepsEveryControlPointAsACorner()
        {
            PathPolyline polyline = Build(EPathCurveType.Linear, 7,
                Vector3.zero, new Vector3(10f, 0f, 0f), new Vector3(10f, 0f, 10f));

            Assert.AreEqual(20f, polyline.Length, 1e-4f);
            Assert.AreEqual(new Vector3(10f, 0f, 0f), polyline.Sample(0.5f));
            Assert.AreEqual(new Vector3(5f, 0f, 0f), polyline.Sample(0.25f));
        }

        // Splines are sampled by parameter, then read by distance. More samples
        // make a constant progress rate closer to a constant speed.
        [TestCase(EPathCurveType.SplineApproximating)]
        [TestCase(EPathCurveType.SplineInterpolating)]
        [TestCase(EPathCurveType.SplineInterpolatingCentripetal)]
        public void SplineSpeed_GetsMoreEvenWithMoreSamples(EPathCurveType curve)
        {
            Vector3[] points = { Vector3.zero, new Vector3(2f, 0f, 0f), new Vector3(2f, 0f, 12f), new Vector3(14f, 0f, 12f) };
            var deviations = new List<float>();
            foreach (int segments in new[] { 20, 100, 500 })
            {
                PathPolyline polyline = Build(curve, segments, points);
                deviations.Add(MaxSpeedDeviation(polyline));
            }
            Assert.LessOrEqual(deviations[1], deviations[0] + 1e-4f);
            Assert.LessOrEqual(deviations[2], deviations[1] + 1e-4f);
            Assert.Less(deviations[2], 0.01f);
        }

        // A short segment between two long ones on a straight line: the uniform
        // curve overshoots its end and turns back, the centripetal one does not.
        [Test]
        public void CentripetalCatmullRom_UnevenPointsOnALine_NeverTurnBack()
        {
            Vector3[] points = { Vector3.zero, new Vector3(10f, 0f, 0f), new Vector3(10.5f, 0f, 0f), new Vector3(20f, 0f, 0f) };

            PathPolyline uniform = Build(EPathCurveType.SplineInterpolating, 300, points);
            Assert.Greater(CountBackwardSteps(uniform), 0, "The points no longer make the uniform curve turn back.");
            Assert.Greater(uniform.Length, 20.5f);

            PathPolyline centripetal = Build(EPathCurveType.SplineInterpolatingCentripetal, 300, points);
            Assert.AreEqual(0, CountBackwardSteps(centripetal));
            Assert.AreEqual(20f, centripetal.Length, 1e-3f);
        }

        // Between the coincident points the centripetal curve covers no distance and gets
        // no samples; the uniform one loops out and back and keeps its samples for that
        // loop. Either way no sample repeats the one before it.
        [TestCase(EPathCurveType.SplineInterpolating)]
        [TestCase(EPathCurveType.SplineInterpolatingCentripetal)]
        public void InterpolatingSplines_CoincidentPoints_PassEveryPointWithoutRepeatingASample(EPathCurveType curve)
        {
            Vector3[] points = { Vector3.zero, new Vector3(5f, 0f, 0f), new Vector3(5f, 0f, 0f), new Vector3(10f, 0f, 3f) };
            PathPolyline polyline = Build(curve, 300, points);

            for (int i = 0; i < polyline.PointCount; i++)
                Assert.IsTrue(PathValueUtility.IsFinite(polyline.GetPoint(i)), $"Sample {i} is not finite.");
            foreach (Vector3 point in points)
                Assert.Less(DistanceToNearestSample(polyline, point), 1e-3f, $"No sample at {point}.");
            for (int i = 1; i < polyline.PointCount; i++)
                Assert.Greater(Vector3.Distance(polyline.GetPoint(i - 1), polyline.GetPoint(i)), 0f, $"Sample {i} repeats.");
        }

        // As in Linear, each segment gets samples by its length, at least one, and every
        // control point is a sample. The length is the one the curve covers: here the
        // uniform curve's second 0.5 m segment overshoots and covers far more than its
        // chord. Shared equally, the two short segments would take as many samples as
        // the two 35 m ones.
        [TestCase(EPathCurveType.SplineInterpolating)]
        [TestCase(EPathCurveType.SplineInterpolatingCentripetal)]
        public void InterpolatingSplines_ShareSamplesBySegmentLength(EPathCurveType curve)
        {
            Vector3[] points =
            {
                Vector3.zero, new Vector3(0.5f, 0f, 0f), new Vector3(1f, 0f, 0f),
                new Vector3(26f, 0f, 25f), new Vector3(51f, 0f, 0f),
            };
            const int samples = 500;
            PathPolyline polyline = Build(curve, samples, points);

            int[] indices = ControlPointSampleIndices(polyline, points);
            var lengths = new float[points.Length - 1];
            float total = 0f;
            for (int i = 0; i < lengths.Length; i++)
            {
                for (int j = indices[i] + 1; j <= indices[i + 1]; j++)
                    lengths[i] += Vector3.Distance(polyline.GetPoint(j - 1), polyline.GetPoint(j));
                total += lengths[i];
            }
            for (int i = 0; i < lengths.Length; i++)
            {
                int steps = indices[i + 1] - indices[i];
                Assert.GreaterOrEqual(steps, 1, $"Segment {i}.");
                Assert.AreEqual(samples * lengths[i] / total, steps, 1f, $"Segment {i}.");
            }
        }

        // Points within EPSILON of each other are one point for the segment between them
        // and for its neighbours alike, so the curve keeps the shape it has when they
        // coincide exactly. A smaller limit for neighbours bent both sides by about 0.4.
        [TestCase(1e-6f)]
        [TestCase(5e-6f)]
        public void CentripetalCatmullRom_NearlyCoincidentPoints_KeepTheCoincidentShape(float gap)
        {
            Vector3 a = Vector3.zero;
            Vector3 b = new Vector3(5f, 0f, 0f);
            Vector3 c = new Vector3(10f, 0f, 3f);
            Vector3 d = new Vector3(15f, 0f, 3f);
            PathPolyline exact = Build(EPathCurveType.SplineInterpolatingCentripetal, 300, a, b, b, c, d);
            PathPolyline near = Build(EPathCurveType.SplineInterpolatingCentripetal, 300,
                a, b, b + new Vector3(0f, gap, 0f), c, d);

            Assert.AreEqual(exact.PointCount, near.PointCount);
            for (int i = 0; i < exact.PointCount; i++)
                Assert.Less(Vector3.Distance(exact.GetPoint(i), near.GetPoint(i)), 1e-4f, $"Sample {i}.");
        }

        // The closed forms the builder uses, against the Barry–Goldman recursion they come
        // from, on unevenly spaced points off a line. Samples are even in t within a
        // segment, so a sample's place between two control points gives its t.
        [TestCase(EPathCurveType.SplineInterpolating, 0f)]
        [TestCase(EPathCurveType.SplineInterpolatingCentripetal, 0.5f)]
        public void InterpolatingSplines_MatchTheBarryGoldmanRecursion(EPathCurveType curve, float alpha)
        {
            Vector3[] points =
            {
                Vector3.zero, new Vector3(4f, 0f, 1f), new Vector3(4.5f, 1f, 1.5f),
                new Vector3(9f, 2f, -3f), new Vector3(10f, 0f, 0f),
            };
            int segments = points.Length - 1;
            PathPolyline polyline = Build(curve, 100, points);
            int[] indices = ControlPointSampleIndices(polyline, points);

            // The builder pads each end with the reflection of its neighbour.
            var padded = new List<Vector3> { 2f * points[0] - points[1] };
            padded.AddRange(points);
            padded.Add(2f * points[segments] - points[segments - 1]);
            for (int segment = 0; segment < segments; segment++)
            {
                int steps = indices[segment + 1] - indices[segment];
                for (int step = 0; step <= steps; step++)
                {
                    Vector3 expected = BarryGoldman(
                        padded[segment], padded[segment + 1], padded[segment + 2], padded[segment + 3],
                        step / (float)steps, alpha);
                    Vector3 actual = polyline.GetPoint(indices[segment] + step);
                    Assert.Less(Vector3.Distance(expected, actual), 1e-4f,
                        $"Segment {segment}, t = {step}/{steps}.");
                }
            }
        }

        // Where each control point is among the samples, in order. Fails when one is not
        // a sample.
        private static int[] ControlPointSampleIndices(PathPolyline polyline, Vector3[] points)
        {
            var indices = new int[points.Length];
            int index = 0;
            for (int k = 0; k < points.Length; k++)
            {
                while (index < polyline.PointCount && !polyline.GetPoint(index).Equals(points[k]))
                    index++;
                Assert.Less(index, polyline.PointCount, $"Control point {k} is not a sample.");
                indices[k] = index;
            }
            return indices;
        }

        // Catmull–Rom from its definition: knots spaced by each chord to the power alpha
        // (0 uniform, 0.5 centripetal), then three rounds of linear interpolation.
        private static Vector3 BarryGoldman(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t, float alpha)
        {
            float k0 = 0f;
            float k1 = k0 + Mathf.Pow(Vector3.Distance(p0, p1), alpha);
            float k2 = k1 + Mathf.Pow(Vector3.Distance(p1, p2), alpha);
            float k3 = k2 + Mathf.Pow(Vector3.Distance(p2, p3), alpha);
            float u = Mathf.Lerp(k1, k2, t);
            Vector3 a1 = BlendByKnot(p0, p1, k0, k1, u);
            Vector3 a2 = BlendByKnot(p1, p2, k1, k2, u);
            Vector3 a3 = BlendByKnot(p2, p3, k2, k3, u);
            Vector3 b1 = BlendByKnot(a1, a2, k0, k2, u);
            Vector3 b2 = BlendByKnot(a2, a3, k1, k3, u);
            return BlendByKnot(b1, b2, k1, k2, u);
        }

        private static Vector3 BlendByKnot(Vector3 a, Vector3 b, float ka, float kb, float u)
            => (kb - u) / (kb - ka) * a + (u - ka) / (kb - ka) * b;

        private static int CountBackwardSteps(PathPolyline polyline)
        {
            int backward = 0;
            for (int i = 1; i < polyline.PointCount; i++)
            {
                if (polyline.GetPoint(i).x < polyline.GetPoint(i - 1).x - 1e-4f)
                    backward++;
            }
            return backward;
        }

        private static float DistanceToNearestSample(PathPolyline polyline, Vector3 point)
        {
            float nearest = float.MaxValue;
            for (int i = 0; i < polyline.PointCount; i++)
                nearest = Mathf.Min(nearest, Vector3.Distance(polyline.GetPoint(i), point));
            return nearest;
        }

        // Distance covered per equal progress step, against the average step.
        private static float MaxSpeedDeviation(PathPolyline polyline)
        {
            const int steps = 1000;
            float expected = polyline.Length / steps;
            float worst = 0f;
            Vector3 previous = polyline.Sample(0f);
            for (int i = 1; i <= steps; i++)
            {
                Vector3 current = polyline.Sample(i / (float)steps);
                worst = Mathf.Max(worst, Mathf.Abs(Vector3.Distance(previous, current) - expected) / expected);
                previous = current;
            }
            return worst;
        }

        [TestCase(EPathCurveType.Linear)]
        [TestCase(EPathCurveType.SplineApproximating)]
        [TestCase(EPathCurveType.SplineInterpolating)]
        [TestCase(EPathCurveType.SplineInterpolatingCentripetal)]
        public void PointsOnOneSpot_HaveNoLengthToBuild(EPathCurveType curve)
        {
            var spot = new Vector3(3f, 1f, -2f);

            bool built = PathGeometryUtility.TryBuild(new[] { spot, spot, spot }, curve, 100,
                new PathGeometryBuildBuffer(), null, out PathPolyline polyline, out string error);

            Assert.IsFalse(built);
            Assert.IsNull(polyline);
            StringAssert.Contains("measurable path length", error);
        }

        [Test]
        public void SegmentCountBelowTwo_AndAnUnknownCurve_AreRefused()
        {
            Vector3[] points = { Vector3.zero, Vector3.right };
            var buffer = new PathGeometryBuildBuffer();

            Assert.IsFalse(PathGeometryUtility.TryBuild(points, EPathCurveType.Linear, 1, buffer, null,
                out PathPolyline polyline, out string error));
            StringAssert.Contains("at least two", error);
            Assert.IsFalse(PathGeometryUtility.TryBuild(points, (EPathCurveType)99, 100, buffer, null, out polyline, out error));
            StringAssert.Contains("Curve type is invalid", error);
            Assert.IsNull(polyline);
            // The same buffer builds again after a refusal.
            Assert.IsTrue(PathGeometryUtility.TryBuild(points, EPathCurveType.Linear, 100, buffer, null, out polyline, out error));
            Assert.AreEqual(1f, polyline.Length, 1e-5f);
        }
    }
}
