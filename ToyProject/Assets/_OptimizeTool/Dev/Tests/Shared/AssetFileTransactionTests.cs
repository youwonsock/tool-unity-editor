using System;
using System.IO;
using Common.OptimizeTool.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Common.OptimizeTool.Tests
{
    /// <summary>The shared output rules both systems save through.</summary>
    [Category("Shared")]
    internal sealed class AssetFileTransactionTests
    {
        private static readonly string Folder = OptimizeToolTestScene.OutputFolder("Files");

        [SetUp]
        public void SetUp() => OptimizeToolTestScene.DeleteOutput();

        [TearDown]
        public void TearDown() => OptimizeToolTestScene.DeleteOutput();

        [TestCase("")]
        [TestCase("Packages/Output")]
        [TestCase("Assets")]
        [TestCase("Assets/../Outside")]
        [TestCase("Assets/Name.")]
        [TestCase("Assets/ Padded")]
        [TestCase("Assets/a:b")]
        public void FolderOutsideAssetsOrWithAnUnsafeNameIsRejected(string folder)
        {
            Assert.Throws<ArgumentException>(() => AssetFileTransaction.ValidateFolder(folder));
        }

        [Test]
        public void FolderIsNormalized()
        {
            Assert.That(AssetFileTransaction.ValidateFolder("Assets\\Output/Meshes/"), Is.EqualTo("Assets/Output/Meshes"));
        }

        [Test]
        public void PathListThatNamesOneAssetTwiceIsRejected()
        {
            Assert.Throws<ArgumentException>(() =>
                AssetFileTransaction.ValidateAssetPaths(new[] { "Assets/Output/Mesh.asset", "Assets/output/MESH.asset" }));
        }

        [Test]
        public void ExistingOutputNeedsOverwriteAndTheSameType()
        {
            string path = CreateMesh("Existing", 3);
            Assert.That(() => AssetFileTransaction.ValidateOutputTarget(path, typeof(Mesh), false),
                Throws.InvalidOperationException.With.Message.Contains("already exists"));
            Assert.That(AssetFileTransaction.ValidateOutputTarget(path, typeof(Mesh), true), Is.InstanceOf<Mesh>());
            Assert.That(() => AssetFileTransaction.ValidateOutputTarget(path, typeof(AnimationClip), true),
                Throws.InvalidOperationException.With.Message.Contains("incompatible"));
            Assert.That(() => AssetFileTransaction.ValidateOutputTarget(Folder, typeof(Mesh), true),
                Throws.InvalidOperationException.With.Message.Contains("folder"));
        }

        [Test]
        public void ReplacingAnAssetKeepsItsGuid()
        {
            string path = CreateMesh("Replaced", 3);
            string guid = AssetDatabase.AssetPathToGUID(path);
            Mesh staged = Triangles(6);
            Mesh saved = AssetFileTransaction.CreateOrReplace(staged, path);
            Assert.That(AssetDatabase.AssetPathToGUID(path), Is.EqualTo(guid));
            Assert.That(saved.vertexCount, Is.EqualTo(6));
            Assert.That(staged == null, "The staged copy is destroyed after it replaced the asset.");
        }

        [Test]
        public void FailedExecuteRestoresFilesAndTheirMeta()
        {
            string existing = CreateMesh("Kept", 3);
            string created = Folder + "/Created.asset";
            byte[] contents = File.ReadAllBytes(existing);
            byte[] meta = File.ReadAllBytes(existing + ".meta");

            Assert.Throws<InvalidOperationException>(() => AssetFileTransaction.Execute(new[] { existing, created }, () =>
            {
                AssetFileTransaction.CreateOrReplace(Triangles(9), existing);
                AssetDatabase.CreateAsset(Triangles(3), created);
                throw new InvalidOperationException("save failed");
            }));

            Assert.That(File.ReadAllBytes(existing), Is.EqualTo(contents));
            Assert.That(File.ReadAllBytes(existing + ".meta"), Is.EqualTo(meta));
            Assert.That(AssetDatabase.LoadAssetAtPath<Mesh>(existing).vertexCount, Is.EqualTo(3));
            Assert.That(File.Exists(created), Is.False);
        }

        [Test]
        public void OnlyTheEmptyFoldersASaveCreatedAreRemoved()
        {
            string outer = Folder + "/Outer";
            string inner = outer + "/Inner";
            var created = AssetFileTransaction.EnsureFolder(inner);
            Assert.That(created, Is.EqualTo(new[] { OptimizeToolTestScene.OutputRoot, Folder, outer, inner }));
            AssetDatabase.CreateAsset(Triangles(3), outer + "/Keep.asset");

            AssetFileTransaction.RemoveEmptyFolders(created);

            Assert.That(AssetDatabase.IsValidFolder(inner), Is.False);
            Assert.That(AssetDatabase.IsValidFolder(outer), Is.True, "A folder that holds an asset stays.");
        }

        [Test]
        public void FolderCreationChecksThePathItself()
        {
            Assert.Throws<ArgumentException>(() => AssetFileTransaction.EnsureFolder("Outside/Folder"));
            Assert.That(AssetDatabase.IsValidFolder("Assets/Folder"), Is.False, "Nothing is created for a rejected path.");
        }

        [Test]
        public void ReplacingNeverOverwritesAnAssetOfAnotherType()
        {
            string path = CreateMesh("Occupied", 3);
            var clip = new AnimationClip();
            try
            {
                Assert.That(() => AssetFileTransaction.CreateOrReplace(clip, path),
                    Throws.InvalidOperationException.With.Message.Contains("occupies"));
                Assert.That(AssetDatabase.LoadAssetAtPath<Mesh>(path), Is.Not.Null, "The mesh is still there.");
            }
            finally { UnityEngine.Object.DestroyImmediate(clip); }
        }

        private static string CreateMesh(string name, int vertices)
        {
            AssetFileTransaction.EnsureFolder(Folder);
            string path = $"{Folder}/{name}.asset";
            AssetDatabase.CreateAsset(Triangles(vertices), path);
            return path;
        }

        /// <summary>A mesh of separate triangles with <paramref name="vertices"/> vertices.</summary>
        private static Mesh Triangles(int vertices)
        {
            var positions = new Vector3[vertices];
            var indices = new int[vertices];
            for (int i = 0; i < vertices; i++)
            {
                positions[i] = new Vector3(i % 3, i / 3, i % 2);
                indices[i] = i;
            }
            var mesh = new Mesh { vertices = positions };
            mesh.SetTriangles(indices, 0);
            return mesh;
        }
    }
}
