using UnityEditor;
using UnityEngine;

namespace Common.TransformPath.Editor
{
    /// <summary>
    /// Starts every provider unbuilt when Play Mode starts. With scene reload off,
    /// Unity keeps the fields it does not serialize, so a build made in Edit Mode to
    /// draw a shape or by a Rebuild button would still stand in Play Mode: a provider
    /// would skip its first build, and an error already reported would stay silent.
    /// </summary>
    [InitializeOnLoad]
    internal static class PathPlayModeBuildReset
    {
        static PathPlayModeBuildReset()
        {
            EditorApplication.playModeStateChanged += HandlePlayModeStateChanged;
        }

        private static void HandlePlayModeStateChanged(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.ExitingEditMode)
                ResetAll();
        }

        /// <summary>Every provider of the open scenes, inactive ones included: they wake later with the same fields.</summary>
        internal static void ResetAll()
        {
            PathProviderBehaviour[] providers = Object.FindObjectsByType<PathProviderBehaviour>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (int i = 0; i < providers.Length; i++)
                providers[i].ResetBuildState();
        }
    }
}
