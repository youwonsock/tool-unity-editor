using System.Collections;
using System.IO;
using Common.OptimizeTool.MeshOptimization;
using Common.OptimizeTool.MeshOptimization.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Common.OptimizeTool.Tests
{
    /// <summary>
    /// The mesh commands in Editor Play Mode: the scene change is temporary and made without Undo, the saved assets
    /// stay, and no Play Mode save replaces a mesh the scene showed when Play Mode began.
    /// </summary>
    [Category("Mesh")]
    internal sealed class MeshPlayModeTests
    {
        private static readonly string Folder = OptimizeToolTestScene.OutputFolder("PlayMode");
        private MeshCombiner _combiner;
        private MeshRenderer[] _sources;
        private BackfaceCullMeshBaker _baker;
        private MeshFilter _baked;
        private Mesh _original;

        [SetUp]
        public void SetUp()
        {
            OptimizeToolTestScene.NewEmptyScene();
            _combiner = new GameObject("Combiner").AddComponent<MeshCombiner>();
            _sources = new MeshRenderer[2];
            for (int i = 0; i < _sources.Length; i++)
                _sources[i] = OptimizeToolTestScene.Cube($"Source {i}", new Vector3(i * 1.5f, 0f, 0f), _combiner.transform)
                    .GetComponent<MeshRenderer>();
            OptimizeToolTestScene.Set(_combiner, s =>
            {
                s.FindProperty("_savePath").stringValue = Folder;
                s.FindProperty("_meshName").stringValue = "Combined";
                s.FindProperty("_collectChildMeshes").boolValue = true;
                s.FindProperty("_allowReadableCopy").boolValue = true;
            });

            _baker = new GameObject("Baker").AddComponent<BackfaceCullMeshBaker>();
            _baked = OptimizeToolTestScene.Cube("Baked", new Vector3(0f, 3f, 0f), _baker.transform).GetComponent<MeshFilter>();
            _original = _baked.sharedMesh;
            OptimizeToolTestScene.Set(_baker, s =>
            {
                s.FindProperty("_savePath").stringValue = Folder;
                s.FindProperty("_collectChildMeshes").boolValue = true;
                s.FindProperty("_allowReadableCopy").boolValue = true;
                s.FindProperty("_useCustomVector").boolValue = true;
                s.FindProperty("_customCameraVector").vector3Value = Vector3.forward;
                s.FindProperty("_backfaceCullingAngle").floatValue = 89f;
            });
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            yield return OptimizeToolTestScene.ExitPlayMode();
            OptimizeToolTestScene.DeleteOutput();
        }

        [UnityTest]
        public IEnumerator CombineAndRestoreWorkWithoutUndoAndTheSavedMeshStays()
        {
            yield return OptimizeToolTestScene.EnterPlayMode();
            int undoGroup = Undo.GetCurrentGroup();

            Mesh[] saved = _combiner.CombineAndSaveMeshes();

            Assert.That(OptimizeToolTestScene.TriangleCount(saved[0]), Is.EqualTo(24));
            Transform results = _combiner.transform.Find("Combined Results");
            Assert.That(results, Is.Not.Null);
            foreach (MeshRenderer source in _sources) Assert.That(source.enabled, Is.False);
            Assert.That(Undo.GetCurrentGroup(), Is.EqualTo(undoGroup), "A Play Mode command records no Undo step.");

            _combiner.RestoreSources();

            Assert.That(results == null, "The scene output is removed.");
            foreach (MeshRenderer source in _sources) Assert.That(source.enabled, Is.True);

            yield return OptimizeToolTestScene.ExitPlayMode();
            Assert.That(AssetDatabase.LoadAssetAtPath<Mesh>(Folder + "/Combined_0.asset"), Is.Not.Null,
                "The saved mesh outlives Play Mode.");
        }

        [UnityTest]
        public IEnumerator PlayModeCombineNeverReplacesAnEditModeResult()
        {
            Mesh editResult = _combiner.CombineAndSaveMeshes()[0];
            int vertices = editResult.vertexCount;
            GameObject editOutput = _combiner.transform.Find("Combined Results").gameObject;
            OptimizeToolTestScene.Set(_combiner, s => s.FindProperty("_overwriteExistingAssets").boolValue = true);
            yield return OptimizeToolTestScene.EnterPlayMode();

            Assert.That(() => _combiner.CombineAndSaveMeshes(), Throws.InvalidOperationException.With.Message.Contains("Edit Mode result"),
                "Overwrite does not reach a mesh the saved scene uses.");
            Assert.That(editOutput != null && editOutput.activeSelf, "The refused command left the scene output alone.");
            Assert.That(editResult.vertexCount, Is.EqualTo(vertices));

            // Another name is an ordinary output, and Play Mode's own output is replaced like any other.
            OptimizeToolTestScene.Set(_combiner, s => s.FindProperty("_meshName").stringValue = "PlayCombined");
            Assert.DoesNotThrow(() => _combiner.CombineAndSaveMeshes());
            Assert.That(editOutput == null, "The successful command replaced the earlier scene output.");
            Assert.DoesNotThrow(() => _combiner.CombineAndSaveMeshes());

            yield return OptimizeToolTestScene.ExitPlayMode();
            Assert.That(File.Exists(Folder + "/Combined_0.asset"), Is.True);
            Assert.That(File.Exists(Folder + "/PlayCombined_0.asset"), Is.True);
        }

        [UnityTest]
        public IEnumerator PlayModeBakeNeverReplacesAnEditModeBake()
        {
            _baker.BakeBackfaces();
            Mesh editBake = _baked.sharedMesh;
            yield return OptimizeToolTestScene.EnterPlayMode();

            // The baker replaces its own outputs without the overwrite setting, but not this one in Play Mode.
            Assert.That(() => _baker.BakeBackfaces(), Throws.InvalidOperationException.With.Message.Contains("Edit Mode result"));
            Assert.That(_baked.sharedMesh, Is.EqualTo(editBake));

            OptimizeToolTestScene.Set(_baker, s => s.FindProperty("_savePath").stringValue = Folder + "/Play");
            _baker.BakeBackfaces();
            Assert.That(AssetDatabase.GetAssetPath(_baked.sharedMesh), Is.EqualTo(Folder + "/Play/Baked_BackfaceCulled.asset"));
            Assert.That(OptimizeToolTestScene.TriangleCount(_baked.sharedMesh), Is.EqualTo(2), "Baked from the recorded original.");

            _baker.RestoreOriginalMeshes();
            Assert.That(_baked.sharedMesh, Is.EqualTo(_original));
        }
    }
}
