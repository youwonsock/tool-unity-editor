using System;
using System.Collections.Generic;
using System.IO;
using Common.OptimizeTool.MeshOptimization;
using Common.OptimizeTool.MeshOptimization.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Common.OptimizeTool.Tests
{
    /// <summary>The combine command end to end: build, save, scene output, restore, Undo and failure rollback.</summary>
    [Category("Mesh")]
    internal sealed class MeshCombinerTests
    {
        private static readonly string Folder = OptimizeToolTestScene.OutputFolder("Combiner");
        private MeshCombiner _combiner;
        private MeshRenderer[] _sources;
        private Material _other;

        [SetUp]
        public void SetUp()
        {
            OptimizeToolTestScene.NewEmptyScene();
            _combiner = new GameObject("Combiner").AddComponent<MeshCombiner>();
            Material other = _other = OptimizeToolTestScene.Material("Other");
            _sources = new MeshRenderer[4];
            for (int i = 0; i < _sources.Length; i++)
            {
                _sources[i] = OptimizeToolTestScene.Cube($"Source {i}", new Vector3(i * 1.5f, 0f, 0f), _combiner.transform)
                    .GetComponent<MeshRenderer>();
            }
            _sources[3].sharedMaterial = other;
            OptimizeToolTestScene.Set(_combiner, s =>
            {
                s.FindProperty("_savePath").stringValue = Folder;
                s.FindProperty("_meshName").stringValue = "Combined";
                s.FindProperty("_collectChildMeshes").boolValue = true;
                s.FindProperty("_allowReadableCopy").boolValue = true;
            });
        }

        [TearDown]
        public void TearDown()
        {
            OptimizeToolTestScene.DeleteOutput();
            Object.DestroyImmediate(_other);
        }

        [Test]
        public void CombineSavesOneMeshPerMaterialAndDisablesTheSources()
        {
            Mesh[] saved = _combiner.CombineAndSaveMeshes();

            Assert.That(saved.Length, Is.EqualTo(2), "One output per material.");
            Assert.That(AssetDatabase.GetAssetPath(saved[0]), Is.EqualTo(Folder + "/Combined_0.asset"));
            Assert.That(OptimizeToolTestScene.TriangleCount(saved[0]), Is.EqualTo(36));
            Assert.That(OptimizeToolTestScene.TriangleCount(saved[1]), Is.EqualTo(12));
            foreach (MeshRenderer source in _sources) Assert.That(source.enabled, Is.False);
            MeshFilter[] outputs = GeneratedRoot().GetComponentsInChildren<MeshFilter>();
            Assert.That(outputs.Length, Is.EqualTo(2));
            Assert.That(outputs[1].GetComponent<MeshRenderer>().sharedMaterial, Is.EqualTo(_sources[3].sharedMaterial));
        }

        [Test]
        public void RestoreSourcesRemovesTheOutputAndKeepsTheAssets()
        {
            _combiner.CombineAndSaveMeshes();
            GameObject root = GeneratedRoot();

            _combiner.RestoreSources();

            Assert.That(root == null, "The scene output is removed.");
            foreach (MeshRenderer source in _sources) Assert.That(source.enabled, Is.True);
            Assert.That(File.Exists(Folder + "/Combined_0.asset"), Is.True, "Saved meshes stay.");
        }

        [Test]
        public void OneUndoStepRestoresTheScene()
        {
            _combiner.CombineAndSaveMeshes();
            Assert.That(Undo.GetCurrentGroupName(), Is.EqualTo("Combine meshes"));

            // Only the command's own group is reverted, so a change recorded in another step would stay.
            Undo.RevertAllDownToGroup(Undo.GetCurrentGroup());

            foreach (MeshRenderer source in _sources) Assert.That(source.enabled, Is.True);
            Assert.That(_combiner.transform.Find("Combined Results"), Is.Null);
            Assert.That(new SerializedObject(_combiner).FindProperty("_generatedRoot").objectReferenceValue, Is.Null);
        }

        [Test]
        public void RebuildWithOverwriteKeepsTheAssetGuid()
        {
            _combiner.CombineAndSaveMeshes();
            string guid = AssetDatabase.AssetPathToGUID(Folder + "/Combined_0.asset");
            OptimizeToolTestScene.Set(_combiner, s => s.FindProperty("_overwriteExistingAssets").boolValue = true);

            _combiner.CombineAndSaveMeshes();

            Assert.That(AssetDatabase.AssetPathToGUID(Folder + "/Combined_0.asset"), Is.EqualTo(guid));
            Assert.That(_combiner.GetComponentsInChildren<MeshFilter>(true).Length, Is.EqualTo(_sources.Length + 2),
                "The previous output is replaced, not kept beside the new one.");
        }

        [Test]
        public void ExistingOutputWithoutOverwriteFailsBeforeAnyChange()
        {
            _combiner.CombineAndSaveMeshes();
            _combiner.RestoreSources();

            Assert.That(() => _combiner.CombineAndSaveMeshes(), Throws.InvalidOperationException.With.Message.Contains("already exists"));

            foreach (MeshRenderer source in _sources) Assert.That(source.enabled, Is.True);
            Assert.That(_combiner.transform.Find("Combined Results"), Is.Null);
        }

        [Test]
        public void SourcesWithDifferentRendererSettingsAreRefused()
        {
            _sources[1].shadowCastingMode = ShadowCastingMode.Off;
            Assert.That(() => _combiner.BuildMeshes().Dispose(), Throws.ArgumentException.With.Message.Contains("incompatible"));
        }

        [Test]
        public void FailedSaveRestoresTheExistingMeshAndRemovesNewFiles()
        {
            Mesh[] first = _combiner.CombineAndSaveMeshes();
            string existing = AssetDatabase.GetAssetPath(first[0]);
            string guid = AssetDatabase.AssetPathToGUID(existing);
            int vertices = first[0].vertexCount;
            string newFolder = Folder + "/New";
            var staged = new List<Mesh> { Strip(3), Strip(6) };

            Assert.Throws<InvalidOperationException>(() => MeshAssetTransaction.Save(staged,
                new[] { existing, newFolder + "/Created.asset" }, true, "Failing save",
                _ => throw new InvalidOperationException("scene output failed")));

            Mesh restored = AssetDatabase.LoadAssetAtPath<Mesh>(existing);
            Assert.That(restored.vertexCount, Is.EqualTo(vertices), "The overwritten mesh gets its content back.");
            Assert.That(AssetDatabase.AssetPathToGUID(existing), Is.EqualTo(guid));
            Assert.That(File.Exists(newFolder + "/Created.asset"), Is.False);
            Assert.That(AssetDatabase.IsValidFolder(newFolder), Is.False, "The folder the save created is removed.");
            foreach (Mesh mesh in staged) Object.DestroyImmediate(mesh);
        }

        /// <summary>
        /// The README's sample table: nine cubes, three in front hiding six, seen from the sample's bake view.
        /// </summary>
        [Test]
        public void SampleLayoutGivesTheDocumentedCounts()
        {
            OptimizeToolTestScene.NewEmptyScene();
            var root = new GameObject("OriginalMeshes").transform;
            var filters = new MeshFilter[9];
            for (int i = 0; i < filters.Length; i++)
            {
                int depth = i / 3, lane = i % 3 - 1;
                filters[i] = OptimizeToolTestScene.Cube($"Cube {i}",
                    new Vector3(lane * (1.5f + depth * 0.375f), 0.5f, -2f + depth * 2f), root).GetComponent<MeshFilter>();
            }
            Camera camera = OptimizeToolTestScene.Camera(new Vector3(0f, 0.5f, -10f), Quaternion.identity, false);

            (int vertices, int triangles, int removed) Build(bool backface, bool occlusion)
            {
                using (MeshBuildResult result = MeshBuildPipeline.Build(filters, root.worldToLocalMatrix, new MeshBuildSettings
                {
                    Camera = camera, AllowReadableCopy = true, CombineAllIntoSingleMesh = true,
                    BackfaceCulling = backface, OcclusionCulling = occlusion,
                }))
                {
                    Mesh mesh = result.Parts[0].Mesh;
                    return (mesh.vertexCount, OptimizeToolTestScene.TriangleCount(mesh), result.RemovedSources.Count);
                }
            }

            Assert.That(Build(false, false), Is.EqualTo((216, 108, 0)), "Combined");
            Assert.That(Build(true, false), Is.EqualTo((60, 30, 0)), "Backface");
            Assert.That(Build(false, true), Is.EqualTo((72, 36, 6)), "Occlusion");

            // The meshes the sample shows, saved by Build Showcase Assets, have the same counts.
            (string name, int vertices, int triangles)[] saved =
            {
                ("OptimizeToolSampleCombined", 216, 108), ("OptimizeToolSampleBackface", 60, 30), ("OptimizeToolSampleOcclusion", 72, 36),
            };
            foreach ((string name, int vertices, int triangles) in saved)
            {
                var mesh = AssetDatabase.LoadAssetAtPath<Mesh>($"Assets/_OptimizeTool/Samples/Settings/Generated/{name}.asset");
                Assert.That(mesh, Is.Not.Null, name);
                Assert.That((mesh.vertexCount, OptimizeToolTestScene.TriangleCount(mesh)), Is.EqualTo((vertices, triangles)), name);
            }
        }

        private GameObject GeneratedRoot()
        {
            var root = (GameObject)new SerializedObject(_combiner).FindProperty("_generatedRoot").objectReferenceValue;
            Assert.That(root, Is.Not.Null, "The combine made no scene output.");
            return root;
        }

        private static Mesh Strip(int vertices)
        {
            var positions = new Vector3[vertices];
            var indices = new int[vertices];
            for (int i = 0; i < vertices; i++)
            {
                positions[i] = new Vector3(i % 3 == 1 ? 1f : 0f, i / 3 + (i % 3 == 2 ? 0.5f : 0f), 0f);
                indices[i] = i;
            }
            var mesh = new Mesh { vertices = positions };
            mesh.SetTriangles(indices, 0);
            return mesh;
        }
    }
}
