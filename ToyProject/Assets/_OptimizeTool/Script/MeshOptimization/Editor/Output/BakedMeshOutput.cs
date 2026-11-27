using System;
using System.Collections.Generic;
using Common.OptimizeTool.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Common.OptimizeTool.MeshOptimization.Editor
{
    /// <summary>
    /// The scene side of a backface bake and the baker's record of it: the mesh it assigned to each MeshFilter, that
    /// MeshFilter's original, and the assets the baker owns. Every change goes through a <see cref="MeshSceneEdit"/>,
    /// like <see cref="MeshSceneOutput"/> for the combiner, so Edit Mode records it with Undo and as a Prefab instance
    /// override, and Play Mode can put it back without Undo.
    /// </summary>
    internal static class BakedMeshOutput
    {
        /// <summary>The recorded original while the MeshFilter still shows this baker's output; otherwise its current mesh.</summary>
        internal static Mesh BakeSource(BackfaceCullMeshBaker baker, MeshFilter filter)
        {
            Mesh current = filter.sharedMesh;
            if (current == null) throw new ArgumentException($"'{filter.name}' has no mesh.");
            foreach (BakedMeshOriginal record in baker.OriginalMeshes)
                if (record.Filter == filter && record.Baked == current && record.Original != null) return record.Original;
            return current;
        }

        /// <summary>
        /// Checks every output path before anything is written and returns, for each, whether the save will create it.
        /// An own output is replaced without the overwrite setting unless a MeshFilter outside <paramref name="targets"/>
        /// shows it; any other existing asset needs the overwrite setting.
        /// </summary>
        internal static bool[] RequireWritable(BackfaceCullMeshBaker baker, MeshFilter[] targets, string[] paths)
        {
            var ownOutputs = new HashSet<Mesh>();
            string[] normalized = AssetFileTransaction.ValidateAssetPaths(paths);
            var created = new bool[normalized.Length];
            for (int i = 0; i < normalized.Length; i++)
            {
                Object existing = AssetDatabase.LoadMainAssetAtPath(normalized[i]);
                created[i] = existing == null;
                if (existing is Mesh mesh && baker.BakedMeshes.Contains(mesh)) ownOutputs.Add(mesh);
                else AssetFileTransaction.ValidateOutputTarget(normalized[i], typeof(Mesh), baker.OverwriteExistingAssets);
            }
            if (ownOutputs.Count > 0 && !baker.OverwriteExistingAssets) RequireUnshared(baker, targets, ownOutputs);
            return created;
        }

        /// <summary>Assigns the saved meshes to their MeshFilters and records their originals and the owned assets.</summary>
        internal static void Apply(BackfaceCullMeshBaker baker, MeshFilter[] filters, Mesh[] originals, Mesh[] baked,
            bool[] created, MeshSceneEdit edit)
        {
            // A file this save created stays when the bake is undone, so it joins the own outputs before the Undo record
            // and stays own after an Undo. A file it overwrote gets its old content back with Undo, so it joins after the
            // record and leaves the list with Undo.
            baker.BakedMeshes = WithOutputs(baker.BakedMeshes, baked, created);
            RecordBaker(baker, edit, "Record original meshes");
            // Build the new record on the side, like the combiner's ledger, and assign it after the scene changes.
            var records = new List<BakedMeshOriginal>();
            var targets = new HashSet<MeshFilter>(filters);
            foreach (BakedMeshOriginal record in baker.OriginalMeshes)
                if (record.Filter != null && !targets.Contains(record.Filter)) records.Add(record);
            for (int i = 0; i < filters.Length; i++)
            {
                SetMesh(filters[i], baked[i], edit, "Assign baked mesh");
                records.Add(new BakedMeshOriginal { Filter = filters[i], Original = originals[i], Baked = baked[i] });
            }
            baker.OriginalMeshes = records;
            baker.BakedMeshes = WithOutputs(baker.BakedMeshes, baked, null);
            edit.Changed(baker);
            edit.RecordFinalState("Assign baked mesh");
        }

        /// <summary>
        /// Gives every MeshFilter that still shows its baked mesh the recorded original and clears the record. The owned
        /// assets stay listed.
        /// </summary>
        internal static void Restore(BackfaceCullMeshBaker baker, MeshSceneEdit edit)
        {
            RecordBaker(baker, edit, "Restore original meshes");
            foreach (BakedMeshOriginal record in baker.OriginalMeshes)
                if (record.Filter != null && record.Original != null && record.Baked != null && record.Filter.sharedMesh == record.Baked)
                    SetMesh(record.Filter, record.Original, edit, "Restore original mesh");
            baker.OriginalMeshes = new List<BakedMeshOriginal>();
            edit.Changed(baker);
            edit.RecordFinalState("Restore original meshes");
        }

        /// <summary>
        /// Refuses to replace an own output that a MeshFilter outside <paramref name="targets"/> shows, because that
        /// MeshFilter would change too. The saved-mesh list is serialized, so a duplicated baker or another instance of
        /// the same Prefab lists the original's outputs as its own. The check covers every loaded scene, inactive
        /// objects included; in a Prefab stage it covers only that Prefab, whose instances follow it anyway.
        /// </summary>
        private static void RequireUnshared(BackfaceCullMeshBaker baker, MeshFilter[] targets, HashSet<Mesh> outputs)
        {
            var excluded = new HashSet<MeshFilter>(targets);
            var found = new List<MeshFilter>();
            foreach (Scene scene in ScenesInView(baker.gameObject.scene))
                foreach (GameObject root in scene.GetRootGameObjects())
                {
                    root.GetComponentsInChildren(true, found);
                    foreach (MeshFilter filter in found)
                    {
                        Mesh shown = filter.sharedMesh;
                        if (shown == null || excluded.Contains(filter) || !outputs.Contains(shown)) continue;
                        throw new InvalidOperationException($"Output already exists: {AssetDatabase.GetAssetPath(shown)}. '{HierarchyPath(filter.transform)}' also shows it and is not a target of this bake. Turn on Overwrite Existing Assets to replace it, or change the Save Path.");
                    }
                }
        }

        /// <summary>The scenes whose objects a bake in <paramref name="own"/> can change through a shared asset.</summary>
        private static IEnumerable<Scene> ScenesInView(Scene own)
        {
            if (!own.IsValid() || !own.isLoaded) yield break;
            yield return own;
            if (EditorSceneManager.IsPreviewScene(own)) yield break;
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Scene scene = SceneManager.GetSceneAt(i);
                if (scene.isLoaded && scene != own) yield return scene;
            }
        }

        private static string HierarchyPath(Transform transform)
        {
            string path = transform.name;
            for (Transform parent = transform.parent; parent != null; parent = parent.parent) path = parent.name + "/" + path;
            return path;
        }

        /// <summary>
        /// The live entries of <paramref name="outputs"/> followed by the baked meshes that <paramref name="include"/> marks,
        /// or all of them without it, each once.
        /// </summary>
        private static List<Mesh> WithOutputs(List<Mesh> outputs, Mesh[] baked, bool[] include)
        {
            var list = new List<Mesh>();
            foreach (Mesh mesh in outputs)
                if (mesh != null && !list.Contains(mesh)) list.Add(mesh);
            for (int i = 0; i < baked.Length; i++)
                if ((include == null || include[i]) && !list.Contains(baked[i])) list.Add(baked[i]);
            return list;
        }

        /// <summary>Bakes and restores replace both lists as a whole, so keeping the current ones reverts to them.</summary>
        private static void RecordBaker(BackfaceCullMeshBaker baker, MeshSceneEdit edit, string undoName)
        {
            List<BakedMeshOriginal> records = baker.OriginalMeshes;
            List<Mesh> outputs = baker.BakedMeshes;
            edit.Record(baker, undoName, () =>
            {
                baker.OriginalMeshes = records;
                baker.BakedMeshes = outputs;
            });
        }

        private static void SetMesh(MeshFilter filter, Mesh mesh, MeshSceneEdit edit, string undoName)
        {
            Mesh previous = filter.sharedMesh;
            edit.Record(filter, undoName, () =>
            {
                if (filter != null) filter.sharedMesh = previous;
            });
            filter.sharedMesh = mesh;
            edit.Changed(filter);
        }
    }
}
