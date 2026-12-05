using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Common.TransformPath.Editor
{
    /// <summary>
    /// Edit-mode endpoint synchronizer. The tracked target list is rebuilt only
    /// after structural editor changes; position polling reuses cached references.
    /// </summary>
    [InitializeOnLoad]
    internal static class MultiPathAutoLinker
    {
        private const float POSITION_SYNC_EPSILON_SQR =
            PathLinkEditorUtility.POSITION_SYNC_EPSILON_SQR;

        private sealed class TrackedMultiPath : IPathTrackedTarget
        {
            private readonly List<PathData> _pathDatas = new List<PathData>();
            private readonly List<List<Transform>> _pathPoints =
                new List<List<Transform>>();
            private readonly PathLinkSnapshot _snapshot = new PathLinkSnapshot();
            private string _structureSignature = string.Empty;
            private bool _autoLinkEnabled;
            private bool _wasAutoLinkEnabled;
            private bool _needsInitialSync;
            private readonly PathJointSync _followMovement;

            public MultiPathData Target { get; }
            public int Id { get; }
            public bool IsAlive => Target != null;

            public TrackedMultiPath(MultiPathData target)
            {
                Target = target;
                Id = target.GetInstanceID();
                _followMovement = FollowMovement;
            }

            // An undo or redo replays history: the positions and the segment list are
            // the ones the user had. Read as a drag or as an edit, they would move a
            // joint's other point and clear the redo stack, so compare from here. The
            // alignment an edit made is in the history with it and comes back with a redo.
            public void ResetAfterUndoRedo()
            {
                RefreshReferences();
                _snapshot.Capture(_pathPoints);
                _needsInitialSync = false;
            }

            public void RefreshReferences()
            {
                if (Target == null)
                {
                    _autoLinkEnabled = false;
                    _wasAutoLinkEnabled = false;
                    _needsInitialSync = false;
                    _structureSignature = string.Empty;
                    _pathDatas.Clear();
                    _pathPoints.Clear();
                    return;
                }

                _autoLinkEnabled = Target.AutoLinkPathPoints;
                List<PathData> pathDatas = PathEditorSerializationUtility.GetPathDatas(Target);
                _pathDatas.Clear();
                _pathDatas.AddRange(pathDatas);
                _pathPoints.Clear();
                for (int i = 0; i < _pathDatas.Count; i++)
                    _pathPoints.Add(PathEditorSerializationUtility.GetPathPoints(_pathDatas[i]));

                string currentSignature = PathEditorSerializationUtility.BuildPathConfigsSignature(
                    Target);
                bool firstLook = string.IsNullOrEmpty(_structureSignature);
                bool structureChanged = firstLook
                    || !string.Equals(
                        _structureSignature,
                        currentSignature,
                        StringComparison.Ordinal);
                bool autoLinkTurnedOn = _autoLinkEnabled && !_wasAutoLinkEnabled;

                if (structureChanged)
                {
                    _structureSignature = currentSignature;
                    _snapshot.Capture(_pathPoints);
                    // Opening a scene or prefab, or a script reload, is not an edit:
                    // the joints stay as saved. A segment list an edit changed aligns them.
                    _needsInitialSync = !firstLook;
                }
                else if (autoLinkTurnedOn)
                {
                    // Points moved while linking was off are not movements to
                    // follow: compare from now, and let the first sync align.
                    _snapshot.Capture(_pathPoints);
                    _needsInitialSync = true;
                }

                _wasAutoLinkEnabled = _autoLinkEnabled;
            }

            public bool Sync()
            {
                if (!_autoLinkEnabled || _pathDatas.Count < 2)
                    return false;

                bool syncedAny = PathLinkEditorUtility.SyncJoints(Target, _pathDatas, _followMovement) > 0;
                if (_needsInitialSync)
                {
                    syncedAny |= PathLinkEditorUtility.SyncJoints(Target, _pathDatas, PathLinkEditorUtility.AlignJoint) > 0;
                    _needsInitialSync = false;
                }

                _snapshot.Capture(_pathPoints);
                return syncedAny;
            }

            // After a drag, the joint's other point follows the one that moved since the last poll.
            private bool FollowMovement(int index, PathData previous, PathData current, Transform previousEnd, Transform currentStart)
            {
                // The snapshot is of the points as the last refresh found them. A point list
                // replaced since holds other Transforms: comparing them with it would read the
                // replacement as a drag, so the joint waits for the refresh.
                List<Transform> previousPoints = _pathPoints[index - 1];
                List<Transform> currentPoints = _pathPoints[index];
                if (previousPoints.Count == 0 || currentPoints.Count == 0
                    || previousPoints[previousPoints.Count - 1] != previousEnd || currentPoints[0] != currentStart)
                {
                    TARGETS.MarkDirty();
                    return false;
                }
                return PathLinkEditorUtility.TrySyncJointByMovement(
                    previous,
                    current,
                    previousEnd,
                    currentStart,
                    _snapshot.GetPosition(index - 1, _pathPoints[index - 1].Count - 1),
                    _snapshot.GetPosition(index, 0),
                    POSITION_SYNC_EPSILON_SQR);
            }
        }

        private sealed class PathLinkSnapshot
        {
            private Vector3[][] _positions = new Vector3[0][];

            public void Capture(List<List<Transform>> pathPoints)
            {
                if (_positions.Length != pathPoints.Count)
                    _positions = new Vector3[pathPoints.Count][];
                for (int i = 0; i < pathPoints.Count; i++)
                {
                    List<Transform> points = pathPoints[i];
                    if (_positions[i] == null || _positions[i].Length != points.Count)
                        _positions[i] = new Vector3[points.Count];
                    for (int j = 0; j < points.Count; j++)
                    {
                        if (points[j] != null)
                            _positions[i][j] = points[j].position;
                    }
                }
            }

            public Vector3 GetPosition(int pathIndex, int pointIndex)
            {
                if (pathIndex < 0 || pathIndex >= _positions.Length)
                    return Vector3.zero;
                Vector3[] pathPositions = _positions[pathIndex];
                if (pathPositions == null
                    || pointIndex < 0
                    || pointIndex >= pathPositions.Length)
                    return Vector3.zero;
                return pathPositions[pointIndex];
            }
        }

        private static readonly PathTrackedTargets<MultiPathData, TrackedMultiPath> TARGETS =
            new PathTrackedTargets<MultiPathData, TrackedMultiPath>(
                target => new TrackedMultiPath(target),
                changed => changed is MultiPathData || changed is PathData,
                HandleUndoRedo);

        static MultiPathAutoLinker()
        {
            TARGETS.Cleared += PathLinkEditorUtility.ClearDuplicateWarnings;
        }

        /// <summary>
        /// One poll now, with the targets found again, instead of waiting for the Editor
        /// update. The tests use it: hierarchy changes reach the monitor only between frames.
        /// </summary>
        internal static void SyncNow()
        {
            TARGETS.MarkDirty();
            TARGETS.Update();
        }

        /// <summary>One poll as the Editor update makes it, with the targets as they were last found. For the tests.</summary>
        internal static void PollNow() => TARGETS.Update();

        // Every sequence takes the restored state as it is, whether or not its own
        // segment list changed: one undo can restore a list in one and a point in another.
        private static void HandleUndoRedo(PathTrackedTargets<MultiPathData, TrackedMultiPath> targets)
        {
            IReadOnlyList<TrackedMultiPath> tracked = targets.Tracked;
            for (int i = 0; i < tracked.Count; i++)
            {
                if (tracked[i].Target != null)
                    tracked[i].ResetAfterUndoRedo();
            }
            // An undo may also add or remove a sequence.
            targets.MarkDirty();
        }
    }
}
