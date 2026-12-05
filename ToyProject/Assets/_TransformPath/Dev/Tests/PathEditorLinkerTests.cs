using System.Collections;
using System.Collections.Generic;
using Common.TransformPath.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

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

        // The same edit with an Undo record, as the Inspector makes it.
        private static void SetSegmentsWithUndo(MultiPathData sequence, params PathData[] paths)
        {
            var serialized = new SerializedObject(sequence);
            SerializedProperty segments = serialized.FindProperty("_segments");
            segments.arraySize = paths.Length;
            for (int i = 0; i < paths.Length; i++)
                segments.GetArrayElementAtIndex(i).FindPropertyRelative("_path").objectReferenceValue = paths[i];
            serialized.ApplyModifiedProperties();
        }

        private static void MoveWithUndo(Transform point, Vector3 position)
        {
            Undo.RecordObject(point, "Move Point");
            point.position = position;
        }

        [Test]
        public void UndoOfTheLinkersOwnMove_IsNotFollowedBack_AndRedoStays()
        {
            PathData first = PathBetween(Vector3.zero, new Vector3(10f, 0f, 0f));
            PathData second = PathBetween(new Vector3(10f, 0f, 0f), new Vector3(20f, 0f, 0f));
            SequenceOf(first, second);
            MultiPathAutoLinker.SyncNow();
            var dragged = new Vector3(10f, 0f, 3f);

            Undo.IncrementCurrentGroup();
            MoveWithUndo(End(first), dragged);
            Undo.IncrementCurrentGroup();
            MultiPathAutoLinker.SyncNow();
            Assert.AreEqual(dragged, Start(second).position);
            Undo.IncrementCurrentGroup();

            Undo.PerformUndo();
            Assert.AreEqual(new Vector3(10f, 0f, 0f), Start(second).position, "The undo restores the linker's move.");
            MultiPathAutoLinker.SyncNow();

            // Read as a drag, the restored start would pull the end back and clear the redo stack.
            Assert.AreEqual(dragged, End(first).position);
            Undo.PerformRedo();
            Assert.AreEqual(dragged, Start(second).position);
        }

        [Test]
        public void UndoOfASegmentListEdit_DoesNotAlignAgain_AndRedoStays()
        {
            PathData first = PathBetween(Vector3.zero, new Vector3(10f, 0f, 0f));
            PathData second = PathBetween(new Vector3(12f, 0f, 0f), new Vector3(20f, 0f, 0f));
            PathData third = PathBetween(new Vector3(25f, 0f, 0f), new Vector3(30f, 0f, 0f));
            MultiPathData sequence = SequenceOf(first, second);
            // Saved with a joint apart: seeing it does not move it.
            MultiPathAutoLinker.SyncNow();

            Undo.IncrementCurrentGroup();
            SetSegmentsWithUndo(sequence, first, second, third);
            MultiPathAutoLinker.SyncNow();
            Assert.AreEqual(new Vector3(10f, 0f, 0f), Start(second).position, "The edit aligns the joints.");
            Undo.IncrementCurrentGroup();

            Undo.PerformUndo();
            Assert.AreEqual(2, sequence.AuthoringSegmentCount, "The undo restores the segment list.");
            Assert.AreEqual(new Vector3(12f, 0f, 0f), Start(second).position, "The undo restores the joint.");
            MultiPathAutoLinker.SyncNow();

            // The undo replays history; aligning here would be a new edit that clears the redo stack.
            Assert.AreEqual(new Vector3(12f, 0f, 0f), Start(second).position);
            Undo.PerformRedo();
            Assert.AreEqual(3, sequence.AuthoringSegmentCount);
            Assert.AreEqual(new Vector3(10f, 0f, 0f), Start(second).position);
            Assert.AreEqual(new Vector3(20f, 0f, 0f), Start(third).position);
            MultiPathAutoLinker.SyncNow();
            Assert.AreEqual(new Vector3(20f, 0f, 0f), Start(third).position);
        }

        [Test]
        public void UndoThatAlsoChangesAnotherSequence_IsNotFollowedBackInThisOne()
        {
            PathData first = PathBetween(Vector3.zero, new Vector3(10f, 0f, 0f));
            PathData second = PathBetween(new Vector3(10f, 0f, 0f), new Vector3(20f, 0f, 0f));
            SequenceOf(first, second);
            PathData otherFirst = PathBetween(new Vector3(0f, 0f, 50f), new Vector3(10f, 0f, 50f));
            PathData otherSecond = PathBetween(new Vector3(10f, 0f, 50f), new Vector3(20f, 0f, 50f));
            PathData otherThird = PathBetween(new Vector3(20f, 0f, 50f), new Vector3(30f, 0f, 50f));
            MultiPathData other = SequenceOf(otherFirst, otherSecond);
            MultiPathAutoLinker.SyncNow();
            var dragged = new Vector3(10f, 0f, 3f);

            // A drag the linker has not polled yet, then an edit of the other sequence.
            Undo.IncrementCurrentGroup();
            MoveWithUndo(End(first), dragged);
            Undo.IncrementCurrentGroup();
            SetSegmentsWithUndo(other, otherFirst, otherSecond, otherThird);
            MultiPathAutoLinker.SyncNow();
            Assert.AreEqual(dragged, Start(second).position);
            Undo.IncrementCurrentGroup();

            // One undo restores the other sequence's list and the linker's move in this one.
            Undo.PerformUndo();
            Assert.AreEqual(2, other.AuthoringSegmentCount, "The undo restores the other segment list.");
            Assert.AreEqual(new Vector3(10f, 0f, 0f), Start(second).position, "The undo restores the linker's move.");
            MultiPathAutoLinker.SyncNow();

            Assert.AreEqual(dragged, End(first).position);
        }

        // Long enough for the change monitor to see what happened and poll the linkers a few times.
        private static IEnumerator EditorPolls()
        {
            double until = EditorApplication.timeSinceStartup + 0.3d;
            while (EditorApplication.timeSinceStartup < until)
                yield return null;
        }

        // The whole path a user takes, with nothing called on the linker: the Editor's
        // own update finds the sequence and polls it, and Undo and Redo come from the Edit menu.
        [UnityTest]
        public IEnumerator EditMenuUndo_AfterTheEditorsOwnPolls_LeavesTheJointAsItWas_AndRedoBringsTheEditBack()
        {
            PathData first = PathBetween(Vector3.zero, new Vector3(10f, 0f, 0f));
            PathData second = PathBetween(new Vector3(12f, 0f, 0f), new Vector3(20f, 0f, 0f));
            PathData third = PathBetween(new Vector3(25f, 0f, 0f), new Vector3(30f, 0f, 0f));
            MultiPathData sequence = SequenceOf(first, second);
            yield return EditorPolls();
            Assert.AreEqual(new Vector3(12f, 0f, 0f), Start(second).position, "A sequence seen for the first time stays as saved.");

            Undo.IncrementCurrentGroup();
            SetSegmentsWithUndo(sequence, first, second, third);
            yield return EditorPolls();
            Assert.AreEqual(new Vector3(10f, 0f, 0f), Start(second).position, "The Editor's poll aligns the joints after the edit.");
            Assert.AreEqual(new Vector3(20f, 0f, 0f), Start(third).position);
            Undo.IncrementCurrentGroup();

            // The alignment may be an undo step of its own, so undo until the list is back.
            for (int i = 0; i < 4 && sequence.AuthoringSegmentCount != 2; i++)
            {
                Assert.IsTrue(EditorApplication.ExecuteMenuItem("Edit/Undo"));
                yield return EditorPolls();
            }
            Assert.AreEqual(2, sequence.AuthoringSegmentCount, "Edit > Undo restores the segment list.");
            Assert.AreEqual(new Vector3(12f, 0f, 0f), Start(second).position);
            yield return EditorPolls();
            Assert.AreEqual(new Vector3(12f, 0f, 0f), Start(second).position, "Later polls leave the restored joint alone.");

            for (int i = 0; i < 4 && (sequence.AuthoringSegmentCount != 3 || Start(third).position.x != 20f); i++)
            {
                Assert.IsTrue(EditorApplication.ExecuteMenuItem("Edit/Redo"), "Nothing cleared the redo stack.");
                yield return EditorPolls();
            }
            Assert.AreEqual(3, sequence.AuthoringSegmentCount, "Edit > Redo brings the edit back.");
            Assert.AreEqual(new Vector3(10f, 0f, 0f), Start(second).position);
            Assert.AreEqual(new Vector3(20f, 0f, 0f), Start(third).position);
        }

        private sealed class FakeTracked : IPathTrackedTarget
        {
            public FakeTracked(int id) => Id = id;

            public int Id { get; }
            public bool IsAlive { get; set; } = true;
            public void RefreshReferences() { }
            public bool Sync() => false;
        }

        [Test]
        public void TrackedEntryThatDied_IsReplacedWhileItsTargetIsStillThere()
        {
            PathWaypointSyncRegistry registry = GroupOf(Point(Vector3.zero), Point(Vector3.one));
            int id = registry.GetInstanceID();
            var created = new List<FakeTracked>();
            var targets = new PathTrackedTargets<PathWaypointSyncRegistry, FakeTracked>(
                target =>
                {
                    var tracked = new FakeTracked(target.GetInstanceID());
                    created.Add(tracked);
                    return tracked;
                },
                changed => false);
            try
            {
                targets.Update();
                FakeTracked first = created.Find(tracked => tracked.Id == id);
                Assert.IsNotNull(first);

                // Its own reference is gone, as after the object was destroyed and restored under the same id.
                first.IsAlive = false;
                targets.MarkDirty();
                targets.Update();

                FakeTracked current = null;
                for (int i = 0; i < targets.Tracked.Count; i++)
                    if (targets.Tracked[i].Id == id)
                        current = targets.Tracked[i];
                Assert.IsNotNull(current, "The target is still in the scene, so it stays tracked.");
                Assert.AreNotSame(first, current);
                Assert.IsTrue(current.IsAlive);
            }
            finally
            {
                targets.Clear();
            }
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

        [Test]
        public void PointListReplacedBeforeTheLinkerSeesIt_IsNotReadAsADrag()
        {
            PathData first = PathBetween(Vector3.zero, new Vector3(10f, 0f, 0f));
            PathData second = PathBetween(new Vector3(10f, 0f, 0f), new Vector3(20f, 0f, 0f));
            SequenceOf(first, second);
            MultiPathAutoLinker.SyncNow();
            Transform newStart = Point(new Vector3(50f, 0f, 0f));

            // A poll that comes before the change monitor has told the linker to look again.
            second.SetPathPoints(new[] { newStart, End(second) });
            MultiPathAutoLinker.PollNow();

            // Compared with the old start's snapshot, the new start would look dragged 40 units
            // and pull the end of the first path after it.
            Assert.AreEqual(new Vector3(10f, 0f, 0f), End(first).position);
            MultiPathAutoLinker.SyncNow();
            // Seen as the edit it is, the new start goes to the end before it.
            Assert.AreEqual(new Vector3(10f, 0f, 0f), End(first).position);
            Assert.AreEqual(new Vector3(10f, 0f, 0f), newStart.position);
        }

        [Test]
        public void WaypointGroup_FollowsItsMovedMember_WhateverPathsItsPointsBelongTo()
        {
            // Members that are path points, on the registry's own object and outside it.
            PathData first = PathBetween(Vector3.zero, new Vector3(10f, 0f, 0f));
            PathData second = PathBetween(new Vector3(10f, 0f, 0f), new Vector3(20f, 0f, 0f));
            Transform free = Point(new Vector3(10f, 0f, 0f));
            GroupOf(End(first), Start(second), free);
            PathWaypointSyncLinker.SyncNow();

            free.position = new Vector3(10f, 4f, 0f);
            PathWaypointSyncLinker.SyncNow();

            Assert.AreEqual(new Vector3(10f, 4f, 0f), End(first).position);
            Assert.AreEqual(new Vector3(10f, 4f, 0f), Start(second).position);
        }

        [Test]
        public void SamePathTwiceInARow_IsSkippedWithOneWarning()
        {
            PathData first = PathBetween(Vector3.zero, new Vector3(10f, 0f, 0f));
            PathData second = PathBetween(new Vector3(10f, 0f, 0f), new Vector3(20f, 0f, 0f));
            SequenceOf(first, first, second);

            UnityEngine.TestTools.LogAssert.Expect(LogType.Warning,
                new System.Text.RegularExpressions.Regex("segments 0 and 1 use the same PathData"));
            MultiPathAutoLinker.SyncNow();
            MultiPathAutoLinker.SyncNow();
            End(first).position = new Vector3(10f, 0f, 2f);
            MultiPathAutoLinker.SyncNow();

            // The repeat has no joint; the joint after it still links.
            Assert.AreEqual(new Vector3(10f, 0f, 2f), Start(second).position);
            UnityEngine.TestTools.LogAssert.NoUnexpectedReceived();
        }
    }
}
