using System.Collections.Generic;
using Common.TransformPath.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Common.TransformPath.Tests
{
    /// <summary>
    /// The Edit Mode linkers that keep joints and waypoint groups together. Each
    /// test polls a linker the way the Editor update does, one poll at a time.
    /// </summary>
    public sealed class PathEditorLinkerTests : PathBoundaryIsolatedTest
    {
        private PathTestScene _scene;
        private readonly List<Object> _objects = new List<Object>();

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

        private PathData PathBetween(Vector3 from, Vector3 to) =>
            _scene.CreatePath(PathMovementSettings.Speed(3f), EPathCurveType.Linear, from, to);

        private MultiPathData SequenceOf(params PathData[] paths)
        {
            MultiPathData sequence = _scene.CreateSequence();
            SetSegments(sequence, paths);
            return sequence;
        }

        // Written as the Inspector writes them, so the sequence is not built by the edit.
        private static void SetSegments(MultiPathData sequence, params PathData[] paths)
        {
            var serialized = new SerializedObject(sequence);
            SerializedProperty segments = serialized.FindProperty("_segments");
            segments.arraySize = paths.Length;
            for (int i = 0; i < paths.Length; i++)
                segments.GetArrayElementAtIndex(i).FindPropertyRelative("_path").objectReferenceValue = paths[i];
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        private static Transform Start(PathData path) => path.PathPoints[0];

        private static Transform End(PathData path) => path.PathPoints[path.PathPoints.Count - 1];

        private PathWaypointSyncRegistry GroupOf(params Transform[] members)
        {
            var host = new GameObject("Registry");
            _objects.Add(host);
            PathWaypointSyncRegistry registry = host.AddComponent<PathWaypointSyncRegistry>();
            var serialized = new SerializedObject(registry);
            SerializedProperty groups = serialized.FindProperty("_groups");
            groups.arraySize = 1;
            SerializedProperty group = groups.GetArrayElementAtIndex(0);
            group.FindPropertyRelative("_enabled").boolValue = true;
            SerializedProperty list = group.FindPropertyRelative("_members");
            list.arraySize = members.Length;
            for (int i = 0; i < members.Length; i++)
                list.GetArrayElementAtIndex(i).objectReferenceValue = members[i];
            serialized.ApplyModifiedPropertiesWithoutUndo();
            return registry;
        }

        private Transform Point(Vector3 position)
        {
            var point = new GameObject("Member");
            _objects.Add(point);
            point.transform.position = position;
            return point.transform;
        }

        [Test]
        public void JointSeenForTheFirstTime_StaysAsSaved()
        {
            PathData first = PathBetween(Vector3.zero, new Vector3(10f, 0f, 0f));
            PathData second = PathBetween(new Vector3(12f, 0f, 0f), new Vector3(20f, 0f, 0f));
            SequenceOf(first, second);

            MultiPathAutoLinker.SyncNow();
            MultiPathAutoLinker.SyncNow();

            Assert.AreEqual(new Vector3(10f, 0f, 0f), End(first).position);
            Assert.AreEqual(new Vector3(12f, 0f, 0f), Start(second).position);
        }

        [Test]
        public void MovedEnd_TakesTheNextStartAlong()
        {
            PathData first = PathBetween(Vector3.zero, new Vector3(10f, 0f, 0f));
            PathData second = PathBetween(new Vector3(10f, 0f, 0f), new Vector3(20f, 0f, 0f));
            SequenceOf(first, second);
            MultiPathAutoLinker.SyncNow();

            End(first).position = new Vector3(10f, 0f, 3f);
            MultiPathAutoLinker.SyncNow();

            Assert.AreEqual(new Vector3(10f, 0f, 3f), Start(second).position);
        }

        [Test]
        public void MovedStart_TakesThePreviousEndAlong()
        {
            PathData first = PathBetween(Vector3.zero, new Vector3(10f, 0f, 0f));
            PathData second = PathBetween(new Vector3(10f, 0f, 0f), new Vector3(20f, 0f, 0f));
            SequenceOf(first, second);
            MultiPathAutoLinker.SyncNow();

            Start(second).position = new Vector3(9f, 2f, 0f);
            MultiPathAutoLinker.SyncNow();

            Assert.AreEqual(new Vector3(9f, 2f, 0f), End(first).position);
        }

        [Test]
        public void AutoLinkOff_FollowsNothing()
        {
            PathData first = PathBetween(Vector3.zero, new Vector3(10f, 0f, 0f));
            PathData second = PathBetween(new Vector3(10f, 0f, 0f), new Vector3(20f, 0f, 0f));
            MultiPathData sequence = SequenceOf(first, second);
            var serialized = new SerializedObject(sequence);
            serialized.FindProperty("_autoLinkPathPoints").boolValue = false;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            MultiPathAutoLinker.SyncNow();

            End(first).position = new Vector3(10f, 0f, 3f);
            MultiPathAutoLinker.SyncNow();

            Assert.AreEqual(new Vector3(10f, 0f, 0f), Start(second).position);
        }

        [Test]
        public void SegmentListChangedByAnEdit_AlignsEveryJoint()
        {
            PathData first = PathBetween(Vector3.zero, new Vector3(10f, 0f, 0f));
            PathData second = PathBetween(new Vector3(12f, 0f, 0f), new Vector3(20f, 0f, 0f));
            PathData third = PathBetween(new Vector3(25f, 0f, 0f), new Vector3(30f, 0f, 0f));
            MultiPathData sequence = SequenceOf(first, second);
            MultiPathAutoLinker.SyncNow();

            SetSegments(sequence, first, second, third);
            MultiPathAutoLinker.SyncNow();

            // Each start moves onto the end before it; the ends stay.
            Assert.AreEqual(new Vector3(10f, 0f, 0f), Start(second).position);
            Assert.AreEqual(new Vector3(20f, 0f, 0f), Start(third).position);
            Assert.AreEqual(new Vector3(10f, 0f, 0f), End(first).position);
        }

        [Test]
        public void WaypointGroupSeenForTheFirstTime_StaysAsSaved()
        {
            Transform one = Point(new Vector3(1f, 0f, 0f));
            Transform two = Point(new Vector3(2f, 0f, 0f));
            GroupOf(one, two);

            PathWaypointSyncLinker.SyncNow();
            PathWaypointSyncLinker.SyncNow();

            Assert.AreEqual(new Vector3(1f, 0f, 0f), one.position);
            Assert.AreEqual(new Vector3(2f, 0f, 0f), two.position);
        }

        [Test]
        public void MovedWaypointGroupMember_TakesTheOthersAlong()
        {
            Transform one = Point(new Vector3(1f, 0f, 0f));
            Transform two = Point(new Vector3(1f, 0f, 0f));
            Transform three = Point(new Vector3(1f, 0f, 0f));
            GroupOf(one, two, three);
            PathWaypointSyncLinker.SyncNow();

            two.position = new Vector3(4f, 5f, 6f);
            PathWaypointSyncLinker.SyncNow();

            Assert.AreEqual(new Vector3(4f, 5f, 6f), one.position);
            Assert.AreEqual(new Vector3(4f, 5f, 6f), three.position);
        }
    }
}
