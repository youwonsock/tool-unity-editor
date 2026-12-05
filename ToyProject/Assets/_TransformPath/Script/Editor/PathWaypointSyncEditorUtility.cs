using System.Collections.Generic;
using UnityEngine;

namespace Common.TransformPath.Editor
{
    internal static class PathWaypointSyncEditorUtility
    {
        private const string SYNC_WAYPOINT_UNDO = "Sync Waypoint Group";

        /// <summary>After a drag, the group follows the member that moved the most.</summary>
        public static bool TrySyncGroupByMovement(PathWaypointSyncGroup group, Vector3[] memberSnapshots)
        {
            if (group == null || !group.Enabled || memberSnapshots == null)
                return false;
            Transform[] members = group.Members;
            if (members == null || CountValid(members) < 2)
                return false;

            int source = PathPointSync.FindMovedSource(members, memberSnapshots);
            return source >= 0 && AlignGroupToSource(group, members[source]);
        }

        public static bool AlignGroupToFirstMember(PathWaypointSyncGroup group)
        {
            if (group == null || !group.Enabled)
                return false;
            Transform[] members = group.Members;
            if (members == null || members.Length < 2)
                return false;

            for (int i = 0; i < members.Length; i++)
            {
                if (members[i] != null)
                    return AlignGroupToSource(group, members[i]);
            }
            return false;
        }

        /// <summary>
        /// Moves every member onto the source. Each moved point is recorded for Undo and
        /// marked dirty by itself; the paths that use it hold the same data as before.
        /// </summary>
        public static bool AlignGroupToSource(PathWaypointSyncGroup group, Transform source)
        {
            return group != null && source != null && group.Members != null
                && PathPointSync.AlignTo(group.Members, source, SYNC_WAYPOINT_UNDO) > 0;
        }

        public static int AlignAllGroups(PathWaypointSyncRegistry registry)
        {
            if (registry == null)
                return 0;

            IReadOnlyList<PathWaypointSyncGroup> groups = registry.Groups;
            int alignCount = 0;

            for (int i = 0; i < groups.Count; i++)
            {
                PathWaypointSyncGroup group = groups[i];
                if (group == null || !group.Enabled)
                    continue;

                if (AlignGroupToFirstMember(group))
                    alignCount++;
            }

            PathEditorUndoUtility.RepaintScene();
            return alignCount;
        }

        /// <summary>Logs empty and repeated members of the registry's groups.</summary>
        public static void LogValidation(PathWaypointSyncRegistry registry)
        {
            IReadOnlyList<PathWaypointSyncGroup> groups = registry.Groups;
            int nullMemberCount = 0;
            int duplicateWarningCount = 0;
            HashSet<Transform> seen = new HashSet<Transform>();

            for (int groupIndex = 0; groupIndex < groups.Count; groupIndex++)
            {
                PathWaypointSyncGroup group = groups[groupIndex];
                if (group == null)
                    continue;

                Transform[] members = group.Members;
                if (members == null)
                    continue;

                for (int memberIndex = 0; memberIndex < members.Length; memberIndex++)
                {
                    Transform member = members[memberIndex];
                    if (member == null)
                    {
                        nullMemberCount++;
                        continue;
                    }

                    if (!seen.Add(member))
                        duplicateWarningCount++;
                }
            }

            if (nullMemberCount == 0 && duplicateWarningCount == 0)
            {
                Debug.Log("PathWaypointSyncRegistry: validation passed.", registry);
                return;
            }

            Debug.LogWarning(
                $"PathWaypointSyncRegistry: null members={nullMemberCount}, "
                + $"duplicate references={duplicateWarningCount}.",
                registry);
        }

        private static int CountValid(Transform[] members)
        {
            int count = 0;
            for (int i = 0; i < members.Length; i++)
            {
                if (members[i] != null)
                    count++;
            }
            return count;
        }
    }
}
