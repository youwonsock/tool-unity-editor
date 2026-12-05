using System.Collections.Generic;
using UnityEngine;

namespace Common.TransformPath.Editor
{
    /// <summary>
    /// The one rule both joint links and waypoint groups follow: points that
    /// should coincide follow the one the user moved. A joint is a group of two.
    /// </summary>
    internal static class PathPointSync
    {
        /// <summary>Squared distance below which two points count as on the same spot, and a point as not moved.</summary>
        public const float SAME_POSITION_SQR = 0.000001f;

        /// <summary>
        /// The index of the point to follow: the one that moved the most since
        /// the snapshot, the first on a tie. -1 when none moved.
        /// </summary>
        public static int FindMovedSource(IReadOnlyList<Transform> points, IReadOnlyList<Vector3> snapshots)
        {
            int source = -1;
            float maxDeltaSqr = 0f;
            for (int i = 0; i < points.Count; i++)
            {
                if (points[i] == null || i >= snapshots.Count)
                    continue;
                float deltaSqr = (points[i].position - snapshots[i]).sqrMagnitude;
                if (deltaSqr <= SAME_POSITION_SQR || deltaSqr <= maxDeltaSqr)
                    continue;
                maxDeltaSqr = deltaSqr;
                source = i;
            }
            return source;
        }

        /// <summary>Moves every other point onto the source and returns how many it moved.</summary>
        public static int AlignTo(IReadOnlyList<Transform> points, Transform source, string undoName)
        {
            Vector3 target = source.position;
            int count = 0;
            for (int i = 0; i < points.Count; i++)
            {
                Transform point = points[i];
                if (point == null || point == source || (point.position - target).sqrMagnitude <= SAME_POSITION_SQR)
                    continue;
                MovePoint(point, target, undoName);
                count++;
            }
            return count;
        }

        public static void MovePoint(Transform point, Vector3 position, string undoName)
        {
            PathEditorUndoUtility.Record(point, undoName);
            point.position = position;
            PathEditorUndoUtility.MarkDirty(point);
        }
    }
}
