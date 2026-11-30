using System.IO;
using Common.OptimizeTool.MeshOptimization;
using Common.OptimizeTool.MeshOptimization.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Common.OptimizeTool.Tests
{
    /// <summary>The in-place backface bake: what it keeps, rebaking from the original, restore and Undo.</summary>
    [Category("Mesh")]
    internal sealed class BackfaceCullMeshBakerTests
    {
        private static readonly string Folder = OptimizeToolTestScene.OutputFolder("Baker");
        private BackfaceCullMeshBaker _baker;
        private MeshFilter _left, _right;
        private Mesh _original;
        private Camera _camera;

        [SetUp]
        public void SetUp()
        {
            OptimizeToolTestScene.NewEmptyScene();
            _baker = new GameObject("Baker").AddComponent<BackfaceCullMeshBaker>();
            _left = OptimizeToolTestScene.Cube("Left", new Vector3(-1f, 0f, 0f), _baker.transform).GetComponent<MeshFilter>();
            _right = OptimizeToolTestScene.Cube("Right", new Vector3(1f, 0f, 0f), _baker.transform).GetComponent<MeshFilter>();
            _original = _left.sharedMesh;
            _camera = OptimizeToolTestScene.Camera(new Vector3(0f, 0f, -10f), Quaternion.identity, true);
            OptimizeToolTestScene.Set(_baker, s =>
            {
                s.FindProperty("_savePath").stringValue = Folder;
                s.FindProperty("_collectChildMeshes").boolValue = true;
                s.FindProperty("_allowReadableCopy").boolValue = true;
                s.FindProperty("_targetCamera").objectReferenceValue = _camera;
                s.FindProperty("_backfaceCullingAngle").floatValue = 89f;
            });
        }

        [TearDown]
        public void TearDown() => OptimizeToolTestScene.DeleteOutput();

        [Test]
        public void BakeAssignsASavedCopyWithOnlyTheVisibleTriangles()
        {
            Mesh[] saved = _baker.BakeBackfaces();

            Assert.That(saved.Length, Is.EqualTo(2));
            Assert.That(AssetDatabase.GetAssetPath(_left.sharedMesh), Is.EqualTo(Folder + "/Left_BackfaceCulled.asset"));
            Assert.That(OptimizeToolTestScene.TriangleCount(_left.sharedMesh), Is.EqualTo(2));
            Assert.That(OptimizeToolTestScene.TriangleCount(_right.sharedMesh), Is.EqualTo(2));
        }

        [Test]
        public void BakingAgainStartsFromTheRecordedOriginal()
        {
            _baker.BakeBackfaces();
            // Seen from the left, the kept front face would face away; only the original still has the left face.
            _camera.transform.SetPositionAndRotation(new Vector3(-10f, 0f, 0f), Quaternion.LookRotation(Vector3.right));

            _baker.BakeBackfaces();

            Assert.That(OptimizeToolTestScene.TriangleCount(_left.sharedMesh), Is.EqualTo(2));
            foreach (Vector3 vertex in _left.sharedMesh.vertices) Assert.That(vertex.x, Is.EqualTo(-0.5f));
        }

        [Test]
        public void RestoreGivesTheOriginalsBackAndKeepsTheAssets()
        {
            _baker.BakeBackfaces();

            _baker.RestoreOriginalMeshes();

            Assert.That(_left.sharedMesh, Is.EqualTo(_original));
            Assert.That(_right.sharedMesh, Is.EqualTo(_original));
            Assert.That(File.Exists(Folder + "/Left_BackfaceCulled.asset"), Is.True);
        }

        [Test]
        public void UndoneBakeCanBeBakedAgainWithoutOverwrite()
        {
            _baker.BakeBackfaces();
            Assert.That(Undo.GetCurrentGroupName(), Is.EqualTo("Bake backfaces"));
            Undo.RevertAllDownToGroup(Undo.GetCurrentGroup());
            Assert.That(_left.sharedMesh, Is.EqualTo(_original), "One Undo step puts the original mesh back.");
            Assert.That(_right.sharedMesh, Is.EqualTo(_original));

            // The files the undone bake created stay, and they are still this baker's own outputs.
            Assert.DoesNotThrow(() => _baker.BakeBackfaces());
            Assert.That(OptimizeToolTestScene.TriangleCount(_left.sharedMesh), Is.EqualTo(2));
        }

        [Test]
        public void DuplicateOutputNamesAreRefusedBeforeAnyChange()
        {
            _right.name = "Left";

            Assert.That(() => _baker.BakeBackfaces(), Throws.ArgumentException.With.Message.Contains("more than once"));

            Assert.That(_left.sharedMesh, Is.EqualTo(_original));
            Assert.That(AssetDatabase.IsValidFolder(Folder), Is.False, "Nothing was written.");
        }
    }
}
