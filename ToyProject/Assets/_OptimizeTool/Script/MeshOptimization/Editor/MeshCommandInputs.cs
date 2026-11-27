using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Common.OptimizeTool.MeshOptimization.Editor
{
    /// <summary>
    /// The input rules both mesh components share: one way of choosing MeshFilters, and the view used when no Target
    /// Camera is assigned.
    /// </summary>
    internal static class MeshCommandInputs
    {
        /// <summary>A component takes its inputs from exactly one of the assigned list and child collection.</summary>
        internal static void RequireOneSelection(bool collectChildMeshes, MeshFilter[] direct)
        {
            bool hasDirect = direct != null && direct.Length > 0;
            if (collectChildMeshes && hasDirect)
                throw new ArgumentException("Choose direct MeshFilters or child collection, not both.");
            if (!collectChildMeshes && !hasDirect)
                throw new ArgumentException("Assign target MeshFilters or enable child collection.");
        }

        /// <summary>
        /// The view used when no Target Camera is assigned: the enabled camera tagged MainCamera in
        /// <paramref name="scene"/>, otherwise the first enabled camera of that scene in hierarchy order. Null when the
        /// scene has no enabled camera.
        /// </summary>
        internal static Camera FallbackCamera(Scene scene)
        {
            Camera first = null;
            var cameras = new List<Camera>();
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                // Depth-first, which is the hierarchy order.
                root.GetComponentsInChildren(false, cameras);
                foreach (Camera camera in cameras)
                {
                    if (!camera.enabled || !camera.gameObject.activeInHierarchy) continue;
                    if (camera.CompareTag("MainCamera")) return camera;
                    if (first == null) first = camera;
                }
            }
            return first;
        }

        internal static string FallbackCameraWarning(Camera camera) => $"No Target Camera; using '{camera.name}'.";
    }
}
