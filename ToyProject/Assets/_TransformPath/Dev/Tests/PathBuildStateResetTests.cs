using System.Collections.Generic;
using System.Text.RegularExpressions;
using Common.TransformPath.Editor;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Common.TransformPath.Tests
{
    /// <summary>
    /// A provider built in Edit Mode starts unbuilt when Play Mode starts, as it
    /// would after a domain reload, even where Unity keeps its fields.
    /// </summary>
    public sealed class PathBuildStateResetTests : PathBoundaryIsolatedTest
    {
        private PathTestScene _scene;
        private readonly List<GameObject> _objects = new List<GameObject>();

        [SetUp]
        public void SetUp() => _scene = new PathTestScene();

        [TearDown]
        public void TearDown()
        {
            for (int i = _objects.Count - 1; i >= 0; i--)
                if (_objects[i] != null)
                    Object.DestroyImmediate(_objects[i]);
            _objects.Clear();
            _scene.Dispose();
        }

        private PathData Line(float length) =>
            _scene.CreatePath(PathMovementSettings.Speed(1f), EPathCurveType.Linear,
                Vector3.zero, new Vector3(length, 0f, 0f));

        private TestCircleShape Circle()
        {
            var host = new GameObject("Shape");
            _objects.Add(host);
            return host.AddComponent<TestCircleShape>();
        }

        [Test]
        public void ResetPath_IsUnbuilt_AndItsNextUseBuildsFromThePointsAsTheyAreNow()
        {
            PathData path = Line(10f);
            Assert.IsTrue(path.IsReady);
            path.transform.GetChild(1).position = new Vector3(20f, 0f, 0f);
            // Built already, so nothing would look at the moved point.
            path.EnsureBuilt();
            Assert.AreEqual(10f, path.PathLength, 1e-4f);

            path.ResetBuildState();

            Assert.IsFalse(path.IsReady);
            Assert.IsFalse(path.WasBuildRequested);
            path.EnsureBuilt();
            Assert.IsTrue(path.IsReady);
            Assert.AreEqual(20f, path.PathLength, 1e-4f);
        }

        [Test]
        public void ResetPath_PublishesItsNextBuildAsANewRevision()
        {
            PathData path = Line(10f);
            int revision = path.Revision;
            int changes = 0;
            path.PathChanged += () => changes++;

            path.ResetBuildState();
            Assert.AreEqual(0, changes, "The reset tells no listener.");
            path.Rebuild();

            Assert.Greater(path.Revision, revision);
            Assert.AreEqual(1, changes);
        }

        [Test]
        public void ResetPath_DropsThePositionsGivenInEditMode()
        {
            PathData path = Line(10f);
            path.SetControlPoints(new[] { Vector3.zero, new Vector3(0f, 0f, 30f) });
            Assert.AreEqual(30f, path.PathLength, 1e-4f);

            path.ResetBuildState();
            path.Rebuild();

            // The Transform points again, as after a reload.
            Assert.AreEqual(10f, path.PathLength, 1e-4f);
        }

        [Test]
        public void ResetShape_ReportsItsBuildErrorAgain()
        {
            TestCircleShape shape = Circle();
            shape.BreakLength = true;
            LogAssert.Expect(LogType.Error, new Regex("TestCircleShape 'Shape' could not build"));
            shape.Rebuild();
            // Reported once: a second failing build stays silent.
            shape.Rebuild();

            shape.ResetBuildState();

            LogAssert.Expect(LogType.Error, new Regex("TestCircleShape 'Shape' could not build"));
            shape.Rebuild();
        }

        [Test]
        public void ResetShape_IsUnbuilt_AndBuildsAgain()
        {
            TestCircleShape shape = Circle();
            shape.Rebuild();
            Assert.IsTrue(shape.IsReady);
            int revision = shape.Revision;

            shape.ResetBuildState();
            Assert.IsFalse(shape.IsReady);
            shape.Rebuild();

            Assert.IsTrue(shape.IsReady);
            Assert.Greater(shape.Revision, revision);
        }

        [Test]
        public void ResetSequence_IsUnbuilt_AndNoLongerFollowsItsPaths()
        {
            PathData first = Line(10f);
            PathData second = _scene.CreatePath(PathMovementSettings.Speed(1f), EPathCurveType.Linear,
                new Vector3(10f, 0f, 0f), new Vector3(10f, 0f, 5f));
            MultiPathData sequence = _scene.CreateSequence();
            sequence.SetSegments(new[] { new PathSegmentAuthoring(first), new PathSegmentAuthoring(second) });
            Assert.AreEqual(15f, sequence.PathLength, 1e-4f);

            sequence.ResetBuildState();
            second.transform.GetChild(1).position = new Vector3(10f, 0f, 10f);
            second.Rebuild();

            // A sequence that still listened would have built itself here.
            Assert.IsFalse(sequence.IsReady);
            Assert.IsFalse(sequence.WasBuildRequested);
            sequence.EnsureBuilt();
            Assert.AreEqual(20f, sequence.PathLength, 1e-4f);
        }

        [Test]
        public void PlayModeStart_ResetsEveryProvider_InactiveOnesIncluded()
        {
            PathData active = Line(10f);
            PathData inactive = Line(5f);
            inactive.gameObject.SetActive(false);
            TestCircleShape shape = Circle();
            shape.Rebuild();
            Assert.IsTrue(active.IsReady && inactive.IsReady && shape.IsReady);

            PathPlayModeBuildReset.ResetAll();

            Assert.IsFalse(active.IsReady);
            Assert.IsFalse(inactive.IsReady);
            Assert.IsFalse(shape.IsReady);
        }
    }
}
