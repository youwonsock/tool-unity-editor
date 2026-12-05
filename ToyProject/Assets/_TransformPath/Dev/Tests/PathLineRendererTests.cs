using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Common.TransformPath.Tests
{
    /// <summary>PathDataLineRenderer draws a path, a sequence or a shape, and draws it again when it changes.</summary>
    public sealed class PathLineRendererTests : PathDriverTestBase
    {
        private const float TOLERANCE = 1e-4f;

        private LineRenderer Draw(PathProviderBehaviour provider, int shapeSteps = 0)
        {
            var host = new GameObject("Line");
            _objects.Add(host);
            LineRenderer line = host.AddComponent<LineRenderer>();
            PathDataLineRenderer drawer = host.AddComponent<PathDataLineRenderer>();
            var serialized = new UnityEditor.SerializedObject(drawer);
            serialized.FindProperty("_provider").objectReferenceValue = provider;
            if (shapeSteps > 0)
                serialized.FindProperty("_shapeSteps").intValue = shapeSteps;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            drawer.Init();
            drawer.SetVisible(true);
            return line;
        }

        private static void AssertPoint(Vector3 expected, Vector3 actual) =>
            Assert.AreEqual(0f, Vector3.Distance(expected, actual), TOLERANCE, $"Expected {expected:F4}, was {actual:F4}.");

        private PathData Between(Vector3 from, Vector3 to) =>
            _scene.CreatePath(PathMovementSettings.Speed(1f), EPathCurveType.Linear, from, to);

        private MultiPathData SequenceOf(params PathData[] paths)
        {
            MultiPathData sequence = _scene.CreateSequence();
            var segments = new PathSegmentAuthoring[paths.Length];
            for (int i = 0; i < paths.Length; i++)
                segments[i] = new PathSegmentAuthoring(paths[i]);
            sequence.SetSegments(segments);
            return sequence;
        }

        private TestCircleShape Circle(float radius)
        {
            var host = new GameObject("Shape");
            _objects.Add(host);
            TestCircleShape shape = host.AddComponent<TestCircleShape>();
            shape.Radius = radius;
            shape.Rebuild();
            return shape;
        }

        [Test]
        public void Path_DrawsItsPublishedSamples()
        {
            PathData path = Between(new Vector3(1f, 0f, 0f), new Vector3(6f, 0f, 0f));

            LineRenderer line = Draw(path);

            Assert.IsTrue(line.enabled);
            Assert.AreEqual(path.SamplePointCount, line.positionCount);
            AssertPoint(new Vector3(1f, 0f, 0f), line.GetPosition(0));
            AssertPoint(new Vector3(6f, 0f, 0f), line.GetPosition(line.positionCount - 1));
        }

        [Test]
        public void Sequence_DrawsItsSegmentsEndToEnd_WithEachJointOnce()
        {
            PathData first = Between(Vector3.zero, new Vector3(10f, 0f, 0f));
            PathData second = Between(new Vector3(10f, 0f, 0f), new Vector3(10f, 0f, 5f));
            MultiPathData sequence = SequenceOf(first, second);

            LineRenderer line = Draw(sequence);

            Assert.IsTrue(line.enabled);
            Assert.AreEqual(first.SamplePointCount + second.SamplePointCount - 1, line.positionCount);
            AssertPoint(Vector3.zero, line.GetPosition(0));
            AssertPoint(new Vector3(10f, 0f, 0f), line.GetPosition(first.SamplePointCount - 1));
            AssertPoint(second.GetSamplePoint(1), line.GetPosition(first.SamplePointCount));
            AssertPoint(new Vector3(10f, 0f, 5f), line.GetPosition(line.positionCount - 1));
        }

        [Test]
        public void Sequence_WithAGapBetweenSegments_KeepsBothEnds()
        {
            PathData first = Between(Vector3.zero, new Vector3(10f, 0f, 0f));
            PathData second = Between(new Vector3(12f, 0f, 0f), new Vector3(20f, 0f, 0f));
            MultiPathData sequence = SequenceOf(first, second);

            LineRenderer line = Draw(sequence);

            Assert.AreEqual(first.SamplePointCount + second.SamplePointCount, line.positionCount);
            AssertPoint(new Vector3(10f, 0f, 0f), line.GetPosition(first.SamplePointCount - 1));
            AssertPoint(new Vector3(12f, 0f, 0f), line.GetPosition(first.SamplePointCount));
        }

        [Test]
        public void Shape_IsDrawnInTheGivenSteps()
        {
            TestCircleShape shape = Circle(2f);

            LineRenderer line = Draw(shape, shapeSteps: 16);

            Assert.IsTrue(line.enabled);
            Assert.AreEqual(17, line.positionCount);
            AssertPoint(shape.Sample(0f), line.GetPosition(0));
            AssertPoint(shape.Sample(0.25f), line.GetPosition(4));
            AssertPoint(shape.Sample(1f), line.GetPosition(16));
        }

        [Test]
        public void Shape_DefaultsTo128Steps()
        {
            LineRenderer line = Draw(Circle(2f));

            Assert.AreEqual(129, line.positionCount);
        }

        [Test]
        public void ChangedPath_IsDrawnAgain()
        {
            PathData path = Between(Vector3.zero, new Vector3(5f, 0f, 0f));
            LineRenderer line = Draw(path);

            path.transform.GetChild(1).position = new Vector3(5f, 0f, 7f);
            path.Rebuild();

            AssertPoint(new Vector3(5f, 0f, 7f), line.GetPosition(line.positionCount - 1));
        }

        [Test]
        public void ChangedSegmentPath_DrawsTheSequenceAgain()
        {
            PathData first = Between(Vector3.zero, new Vector3(10f, 0f, 0f));
            PathData second = Between(new Vector3(10f, 0f, 0f), new Vector3(10f, 0f, 5f));
            LineRenderer line = Draw(SequenceOf(first, second));

            second.transform.GetChild(1).position = new Vector3(10f, 3f, 5f);
            second.Rebuild();

            AssertPoint(new Vector3(10f, 3f, 5f), line.GetPosition(line.positionCount - 1));
        }

        [Test]
        public void ShrunkPath_DrawsOnlyItsOwnPoints()
        {
            PathData path = Between(Vector3.zero, new Vector3(5f, 0f, 0f));
            LineRenderer line = Draw(path);
            int before = line.positionCount;

            // Fewer samples than the buffer the last draw left behind.
            path.SegmentCount = 20;

            Assert.Less(line.positionCount, before);
            Assert.AreEqual(path.SamplePointCount, line.positionCount);
            AssertPoint(new Vector3(5f, 0f, 0f), line.GetPosition(line.positionCount - 1));
        }

        [Test]
        public void ShapeThatThrowsBetweenItsEnds_HidesTheLineAndReportsOnce()
        {
            TestCircleShape shape = Circle(2f);
            LineRenderer line = Draw(shape, shapeSteps: 16);
            Assert.IsTrue(line.enabled);
            float length = shape.PathLength;

            shape.BreakBetween = new Vector2(0.4f * length, 0.6f * length);
            shape.transform.position += Vector3.right;
            LogAssert.Expect(LogType.Error, new Regex("cannot draw its path: The test broke this shape"));
            shape.Rebuild();
            Assert.IsFalse(line.enabled);
            shape.transform.position += Vector3.right;
            shape.Rebuild();
            LogAssert.NoUnexpectedReceived();

            shape.BreakBetween = new Vector2(-1f, -1f);
            shape.transform.position += Vector3.right;
            shape.Rebuild();

            Assert.IsTrue(line.enabled);
            AssertPoint(shape.Sample(0f), line.GetPosition(0));
        }

        [Test]
        public void DisabledLineRenderer_DrawsNothing()
        {
            PathData path = Line(10f, 2f);
            var host = new GameObject("Line");
            _objects.Add(host);
            LineRenderer line = host.AddComponent<LineRenderer>();
            PathDataLineRenderer drawer = host.AddComponent<PathDataLineRenderer>();
            var serialized = new UnityEditor.SerializedObject(drawer);
            serialized.FindProperty("_provider").objectReferenceValue = path;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            drawer.Init();
            drawer.SetVisible(true);
            Assert.IsTrue(line.enabled);
            Assert.AreEqual(path.SamplePointCount, line.positionCount);

            drawer.enabled = false;
            drawer.SetVisible(true);
            drawer.Refresh();

            Assert.IsFalse(line.enabled);
        }

        [Test]
        public void LineRendererWithoutAPath_ReportsItOnce()
        {
            var host = new GameObject("Line");
            _objects.Add(host);
            host.AddComponent<LineRenderer>();
            PathDataLineRenderer drawer = host.AddComponent<PathDataLineRenderer>();

            LogAssert.Expect(LogType.Error, new Regex("requires a LineRenderer and a path to draw"));
            // What its Awake does in Play Mode, then a caller showing it.
            drawer.Init();
            drawer.Refresh();
            drawer.SetVisible(true);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void Shape_LastPointIsItsLength_WhateverTheStepsDivideTo()
        {
            // In 32-bit float arithmetic 0.81 * 10 / 10 comes back one step past 0.81, and a
            // shape that takes only 0..length throws there. The Editor's Mono computes the
            // expression wider and does not show it, so here this only pins the last point;
            // a player built with IL2CPP is where the division used to overshoot.
            const float length = 0.81f;
            const int steps = 10;
            var host = new GameObject("Strict Line");
            _objects.Add(host);
            TestStrictLineShape shape = host.AddComponent<TestStrictLineShape>();
            shape.Length = length;
            shape.Rebuild();

            LineRenderer line = Draw(shape, shapeSteps: steps);

            Assert.IsTrue(line.enabled);
            Assert.AreEqual(steps + 1, line.positionCount);
            Assert.AreEqual(length, line.GetPosition(steps).x);
        }

        [Test]
        public void ProviderSetInCode_DrawsIt_AndFollowsOnlyTheNewPath()
        {
            PathData first = Between(Vector3.zero, new Vector3(5f, 0f, 0f));
            PathData second = Between(new Vector3(0f, 0f, 3f), new Vector3(9f, 0f, 3f));
            var host = new GameObject("Line");
            _objects.Add(host);
            LineRenderer line = host.AddComponent<LineRenderer>();
            PathDataLineRenderer drawer = host.AddComponent<PathDataLineRenderer>();
            Assert.IsNull(drawer.Provider);
            Assert.IsFalse(drawer.IsInitialized);

            drawer.Provider = first;

            Assert.IsTrue(drawer.IsInitialized);
            Assert.IsTrue(line.enabled);
            AssertPoint(new Vector3(5f, 0f, 0f), line.GetPosition(line.positionCount - 1));

            drawer.Provider = second;
            AssertPoint(new Vector3(9f, 0f, 3f), line.GetPosition(line.positionCount - 1));
            first.transform.GetChild(1).position = new Vector3(50f, 0f, 0f);
            first.Rebuild();
            AssertPoint(new Vector3(9f, 0f, 3f), line.GetPosition(line.positionCount - 1));
            second.transform.GetChild(1).position = new Vector3(9f, 0f, 8f);
            second.Rebuild();
            AssertPoint(new Vector3(9f, 0f, 8f), line.GetPosition(line.positionCount - 1));

            drawer.Provider = null;
            Assert.IsFalse(line.enabled);
            Assert.IsFalse(drawer.IsInitialized);
        }

        [Test]
        public void HiddenLine_StaysHiddenWhenThePathChanges_AndShowsTheChangeWhenAskedAgain()
        {
            PathData path = Between(Vector3.zero, new Vector3(5f, 0f, 0f));
            LineRenderer line = Draw(path);
            PathDataLineRenderer drawer = line.GetComponent<PathDataLineRenderer>();

            drawer.SetVisible(false);
            Assert.IsFalse(line.enabled);
            path.transform.GetChild(1).position = new Vector3(5f, 0f, 9f);
            path.Rebuild();
            Assert.IsFalse(line.enabled, "A path change must not bring a hidden line back.");

            drawer.SetVisible(true);
            Assert.IsTrue(line.enabled);
            AssertPoint(new Vector3(5f, 0f, 9f), line.GetPosition(line.positionCount - 1));
        }

        [Test]
        public void ReleasedLine_IsHidden_AndNoLongerFollowsThePath()
        {
            PathData path = Between(Vector3.zero, new Vector3(5f, 0f, 0f));
            LineRenderer line = Draw(path);
            PathDataLineRenderer drawer = line.GetComponent<PathDataLineRenderer>();

            drawer.Release();
            Assert.IsFalse(drawer.IsInitialized);
            Assert.IsFalse(line.enabled);
            path.transform.GetChild(1).position = new Vector3(5f, 0f, 9f);
            path.Rebuild();
            Assert.IsFalse(line.enabled);

            // Init takes it up again.
            drawer.Init();
            drawer.Refresh();
            Assert.IsTrue(line.enabled);
            AssertPoint(new Vector3(5f, 0f, 9f), line.GetPosition(line.positionCount - 1));
        }

        [Test]
        public void EnablingTheComponentAgain_AppliesShowOnEnable()
        {
            PathData path = Between(Vector3.zero, new Vector3(5f, 0f, 0f));
            LineRenderer line = Draw(path);
            PathDataLineRenderer drawer = line.GetComponent<PathDataLineRenderer>();
            System.Reflection.MethodInfo onEnable = typeof(PathDataLineRenderer).GetMethod("OnEnable",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            drawer.SetVisible(false);

            // What Unity calls when the component is enabled again in Play Mode; Edit Mode does not.
            onEnable.Invoke(drawer, null);
            Assert.IsTrue(line.enabled, "Show On Enable is set by default.");

            var serialized = new UnityEditor.SerializedObject(drawer);
            serialized.FindProperty("_showOnEnable").boolValue = false;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            onEnable.Invoke(drawer, null);
            Assert.IsFalse(line.enabled);
        }
    }
}
