using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Common.OptimizeTool.Editor;
using UnityEngine;

namespace Common.OptimizeTool.MeshOptimization.Editor
{
    /// <summary>
    /// The editor operations of <see cref="MeshCombiner"/>. They are extension methods, so editor code calls
    /// <c>combiner.CombineAndSaveMeshes()</c> while the component holds only its settings and the scene output it owns.
    /// <see cref="MeshSceneOutput"/> changes the scene.
    /// </summary>
    public static class MeshCombinerCommands
    {
        /// <summary>Creates in-memory results only. Dispose the result after saving or inspecting it.</summary>
        public static MeshBuildResult BuildMeshes(this MeshCombiner combiner)
        {
            if (combiner == null) throw new ArgumentNullException(nameof(combiner));
            return Build(combiner, combiner.CreateSettings());
        }

        /// <summary>
        /// Saves the combined meshes as assets and applies the scene output. In Play Mode the scene output is temporary
        /// and not recorded with Undo; the saved assets stay.
        /// </summary>
        public static Mesh[] CombineAndSaveMeshes(this MeshCombiner combiner)
        {
            if (combiner == null) throw new ArgumentNullException(nameof(combiner));
            string folder = AssetFileTransaction.ValidateFolder(combiner.SavePath);
            AssetFileTransaction.ValidateFileName(combiner.MeshName);
            if (combiner.CreateSceneOutput) MeshSceneOutput.RequireReplaceable(combiner.GeneratedRoot);
            MeshBuildSettings settings = combiner.CreateSettings();
            using (MeshBuildResult result = Build(combiner, settings))
            {
                Mesh[] meshes = result.GetMeshes();
                List<string> paths = OutputPaths(folder, combiner.MeshName, meshes.Length, settings.CombineAllIntoSingleMesh);
                MeshSceneEdit edit = MeshSceneEdit.Begin();
                // Without a scene output there is no callback, so each new asset is serialized once.
                Action<Mesh[]> apply = combiner.CreateSceneOutput
                    ? written => MeshSceneOutput.Apply(combiner, written, result, edit)
                    : (Action<Mesh[]>)null;
                Mesh[] saved;
                try
                {
                    saved = MeshAssetTransaction.Save(meshes, paths, combiner.OverwriteExistingAssets, "Combine meshes",
                        apply, combiner.KeepReadable);
                }
                catch
                {
                    edit.Revert();
                    throw;
                }
                edit.Commit();
                List<string> stale = StaleOutputs(folder, combiner.MeshName, paths);
                if (stale.Count > 0)
                    combiner.LastBuildWarnings = new List<string>(combiner.LastBuildWarnings)
                    {
                        $"Earlier outputs that this bake did not write are still in '{folder}': {string.Join(", ", stale)}. Delete them if nothing references them.",
                    };
                return saved;
            }
        }

        /// <summary>
        /// Removes the scene output and re-enables the source Renderers this combiner disabled, as one Undo step in
        /// Edit Mode. Saved mesh assets are kept.
        /// </summary>
        public static void RestoreSources(this MeshCombiner combiner)
        {
            if (combiner == null) throw new ArgumentNullException(nameof(combiner));
            MeshSceneEdit edit = MeshSceneEdit.Begin("Restore combined sources");
            // A scene loaded during Play Mode is recorded before Restore removes its Edit Mode result.
            if (!edit.IsPersistent) PlayModeMeshGuard.RecordLoadedScenes();
            try { MeshSceneOutput.Restore(combiner, edit); }
            catch
            {
                edit.Revert();
                throw;
            }
            edit.Commit();
        }

        private static MeshBuildResult Build(MeshCombiner combiner, MeshBuildSettings settings)
        {
            combiner.LastBuildWarnings = Array.Empty<string>();
            MeshFilter[] sources = CollectSources(combiner, out bool skippedDisabledChild);
            string cameraWarning = null;
            if (settings.Camera == null && (settings.BackfaceCulling || settings.OcclusionCulling))
            {
                // Without a fallback, Validate reports the missing camera.
                settings.Camera = MeshCommandInputs.FallbackCamera(combiner.gameObject.scene);
                if (settings.Camera != null) cameraWarning = MeshCommandInputs.FallbackCameraWarning(settings.Camera);
            }
            var result = MeshBuildPipeline.Build(sources, combiner.transform.worldToLocalMatrix, settings);
            if (cameraWarning != null) result.AddWarning(cameraWarning);
            if (skippedDisabledChild)
                result.AddWarning("Child MeshFilters with a disabled Renderer were left out. Assign them directly to bake them.");
            combiner.LastBuildWarnings = result.Warnings;
            return result;
        }

        private static MeshFilter[] CollectSources(MeshCombiner combiner, out bool skippedDisabledChild)
        {
            skippedDisabledChild = false;
            AssetFileTransaction.RequireStablePlayMode();
            MeshFilter[] direct = combiner.TargetMeshFilters;
            MeshCommandInputs.RequireOneSelection(combiner.CollectChildMeshes, direct);
            MeshFilter[] filters = combiner.CollectChildMeshes
                ? combiner.GetComponentsInChildren<MeshFilter>(combiner.IncludeInactive) : direct;
            GameObject generatedRoot = combiner.GeneratedRoot;
            var inputs = new List<MeshFilter>();
            foreach (MeshFilter filter in filters)
            {
                if (filter != null && generatedRoot != null && filter.transform.IsChildOf(generatedRoot.transform)) continue;
                if (combiner.CollectChildMeshes && filter != null && MeshSceneOutput.IsDisabledByUser(combiner, filter.GetComponent<MeshRenderer>()))
                {
                    skippedDisabledChild = true;
                    continue;
                }
                inputs.Add(filter);
            }
            return inputs.ToArray();
        }

        /// <summary>
        /// With Combine All Into Single Mesh the output is <c>name.asset</c>; otherwise each material output is
        /// <c>name_0.asset</c>, <c>name_1.asset</c>, ..., even when there is only one.
        /// </summary>
        private static List<string> OutputPaths(string folder, string name, int count, bool singleMesh)
        {
            if (singleMesh && count != 1) throw new ArgumentException("Single-mesh output requires exactly one result.");
            var paths = new List<string>(count);
            for (int i = 0; i < count; i++) paths.Add(singleMesh ? $"{folder}/{name}.asset" : $"{folder}/{name}_{i}.asset");
            return paths;
        }

        /// <summary>
        /// Output files of this name that the last save did not write, such as <c>name_2.asset</c> after the build went
        /// from three meshes to two, or <c>name.asset</c> after switching from single to per-material output.
        /// </summary>
        private static List<string> StaleOutputs(string folder, string name, List<string> written)
        {
            var stale = new List<string>();
            if (!Directory.Exists(folder)) return stale;
            var pattern = new Regex("^" + Regex.Escape(name) + @"(_\d+)?\.asset$", RegexOptions.IgnoreCase);
            var writtenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string path in written) writtenNames.Add(Path.GetFileName(path));
            foreach (string file in Directory.GetFiles(folder, "*.asset"))
            {
                string fileName = Path.GetFileName(file);
                if (pattern.IsMatch(fileName) && !writtenNames.Contains(fileName)) stale.Add(fileName);
            }
            stale.Sort(StringComparer.OrdinalIgnoreCase);
            return stale;
        }
    }
}
