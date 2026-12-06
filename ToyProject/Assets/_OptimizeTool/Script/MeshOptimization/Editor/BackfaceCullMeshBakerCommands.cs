using System;
using System.Collections.Generic;
using Common.OptimizeTool.Editor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Common.OptimizeTool.MeshOptimization.Editor
{
    /// <summary>
    /// The editor operations of <see cref="BackfaceCullMeshBaker"/>. They are extension methods, so editor code calls
    /// <c>baker.BakeBackfaces()</c> while the component holds only its settings and its record of what it baked.
    /// <see cref="BakedMeshOutput"/> changes the scene and keeps that record.
    /// </summary>
    public static class BackfaceCullMeshBakerCommands
    {
        /// <summary>
        /// Saves, for each target MeshFilter, a copy of its mesh that keeps only the triangles facing the view, as
        /// <c>&lt;MeshFilter name&gt;_BackfaceCulled.asset</c>, and assigns it to that MeshFilter. A MeshFilter that
        /// still shows this baker's output is baked from its recorded original, so baking again does not cut twice; a
        /// mesh assigned by hand since then is the new original. An existing asset at an output path needs the overwrite
        /// setting unless this baker saved it and no MeshFilter outside this bake shows it. Every result is computed
        /// before any asset or MeshFilter changes, and a failed save restores both. In Play Mode the mesh swap is
        /// temporary and not recorded with Undo; the saved assets stay.
        /// </summary>
        public static Mesh[] BakeBackfaces(this BackfaceCullMeshBaker baker)
        {
            if (baker == null) throw new ArgumentNullException(nameof(baker));
            MeshSceneEdit edit = MeshSceneEdit.Begin();
            string folder = AssetFileTransaction.ValidateFolder(baker.SavePath);
            float angle = baker.BackfaceCullingAngle;
            MeshBuildSettings.ValidateBackfaceAngle(angle, "Backface Culling Angle");
            Camera camera = ViewCamera(baker);
            MeshFilter[] filters = BakeTargets(baker);
            var originals = new Mesh[filters.Length];
            var paths = new string[filters.Length];
            for (int i = 0; i < filters.Length; i++)
            {
                originals[i] = BakedMeshOutput.BakeSource(baker, filters[i]);
                paths[i] = $"{folder}/{filters[i].name}_BackfaceCulled.asset";
            }
            bool[] created = BakedMeshOutput.RequireWritable(baker, filters, paths);
            var staged = new List<Mesh>();
            try
            {
                for (int i = 0; i < filters.Length; i++)
                    staged.Add(Cull(baker, originals[i], filters[i], camera, angle));
                Mesh[] saved;
                List<Mesh> previousOutputs = baker.BakedMeshes;
                try
                {
                    saved = MeshAssetTransaction.Save(staged, paths, true, "Bake backfaces",
                        baked => BakedMeshOutput.Apply(baker, filters, originals, baked, created, edit));
                }
                catch
                {
                    edit.Revert();
                    // Apply lists the created outputs outside Undo, so a failed save takes them off here.
                    baker.BakedMeshes = previousOutputs;
                    edit.Changed(baker);
                    throw;
                }
                edit.Commit();
                return saved;
            }
            finally { foreach (Mesh mesh in staged) Object.DestroyImmediate(mesh); }
        }

        /// <summary>
        /// Gives every MeshFilter that still shows this baker's output its recorded original mesh and clears the record,
        /// as one Undo step in Edit Mode. A mesh assigned by hand since the bake is kept, and saved baked assets are
        /// kept; a later bake still replaces them without the overwrite setting while no other MeshFilter shows them.
        /// </summary>
        public static void RestoreOriginalMeshes(this BackfaceCullMeshBaker baker)
        {
            if (baker == null) throw new ArgumentNullException(nameof(baker));
            MeshSceneEdit edit = MeshSceneEdit.Begin("Restore original meshes");
            // A scene loaded during Play Mode is recorded before the restore takes its Edit Mode result off.
            if (!edit.IsPersistent) PlayModeMeshGuard.RecordLoadedScenes();
            try { BakedMeshOutput.Restore(baker, edit); }
            catch
            {
                edit.Revert();
                throw;
            }
            edit.Commit();
        }

        /// <summary>The camera the kept triangles face, or null with a custom view direction, which is checked instead.</summary>
        private static Camera ViewCamera(BackfaceCullMeshBaker baker)
        {
            if (baker.UseCustomVector)
            {
                MeshProcessing.ValidateViewDirection(baker.CustomCameraVector);
                return null;
            }
            if (baker.TargetCamera != null) return baker.TargetCamera;
            Camera camera = MeshCommandInputs.FallbackCamera(baker.gameObject.scene);
            if (camera == null) throw new ArgumentException("Assign a Target Camera or use a custom view direction.");
            Debug.LogWarning(MeshCommandInputs.FallbackCameraWarning(camera), baker);
            return camera;
        }

        private static MeshFilter[] BakeTargets(BackfaceCullMeshBaker baker)
        {
            MeshFilter[] direct = baker.TargetMeshFilters;
            MeshCommandInputs.RequireOneSelection(baker.CollectChildMeshes, direct);
            MeshFilter[] filters = baker.CollectChildMeshes ? baker.GetComponentsInChildren<MeshFilter>() : direct;
            if (filters.Length == 0) throw new ArgumentException("No MeshFilters were found under this object.");
            var seen = new HashSet<MeshFilter>();
            foreach (MeshFilter filter in filters)
            {
                if (filter == null || !seen.Add(filter)) throw new ArgumentException("Target MeshFilters must be present and unique.");
                MeshBuildPipeline.RequireUnbatched(filter);
            }
            return filters;
        }

        /// <summary>The triangles of <paramref name="original"/> that face the view, as a new transient mesh.</summary>
        private static Mesh Cull(BackfaceCullMeshBaker baker, Mesh original, MeshFilter filter, Camera camera, float angle)
        {
            Mesh readable = MeshGeometry.ReadableCopy(original, baker.AllowReadableCopy, baker.AllowNormalRecalculation);
            try
            {
                Mesh culled = camera != null
                    ? MeshGeometry.CullBackfaces(readable, filter.transform, camera, angle)
                    : MeshGeometry.CullBackfaces(readable, filter.transform, baker.CustomCameraVector, angle);
                if (culled == null) throw new InvalidOperationException($"Every triangle of '{filter.name}' faces away from the view.");
                return culled;
            }
            finally { Object.DestroyImmediate(readable); }
        }
    }
}
