using System;
using System.Collections.Generic;
using Common.OptimizeTool.MeshOptimization.Editor;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Common.OptimizeTool.Tests
{
    /// <summary>The geometry operations of the build pipeline, through their public facade.</summary>
    [Category("Mesh")]
    internal sealed class MeshProcessingTests
    {
        private readonly List<Object> _owned = new List<Object>();

        [SetUp]
        public void SetUp() => OptimizeToolTestScene.NewEmptyScene();

        [TearDown]
        public void TearDown()
        {
            foreach (Object owned in _owned) if (owned != null) Object.DestroyImmediate(owned);
            _owned.Clear();
        }

        [Test]
        public void OrthographicViewKeepsFacesWithinTheAngle()
        {
            GameObject cube = OptimizeToolTestScene.Cube("Cube", Vector3.zero);
            Camera camera = OptimizeToolTestScene.Camera(new Vector3(0f, 0f, -10f), Quaternion.identity, true);
            Mesh mesh = ReadableCube(cube);

            Mesh front = Own(MeshProcessing.CullBackfaces(mesh, cube.transform, camera, 89f));
            Mesh frontAndSides = Own(MeshProcessing.CullBackfaces(mesh, cube.transform, camera, 90f));

            Assert.That(OptimizeToolTestScene.TriangleCount(front), Is.EqualTo(2), "Only the face toward the view.");
            Assert.That(front.vertexCount, Is.EqualTo(4), "Unused vertices are dropped.");
            Assert.That(OptimizeToolTestScene.TriangleCount(frontAndSides), Is.EqualTo(10), "Faces at exactly 90 degrees are kept.");
        }

        [Test]
        public void PerspectiveViewUsesTheDirectionToEachTriangle()
        {
            GameObject cube = OptimizeToolTestScene.Cube("Cube", Vector3.zero);
            Camera orthographic = OptimizeToolTestScene.Camera(new Vector3(0f, 0f, -1f), Quaternion.identity, true);
            Camera perspective = OptimizeToolTestScene.Camera(new Vector3(0f, 0f, -1f), Quaternion.identity, false);
            Mesh mesh = ReadableCube(cube);

            // At 100 degrees the side faces pass against a parallel view but turn away from a close perspective eye.
            Assert.That(OptimizeToolTestScene.TriangleCount(Own(MeshProcessing.CullBackfaces(mesh, cube.transform, orthographic, 100f))), Is.EqualTo(10));
            Assert.That(OptimizeToolTestScene.TriangleCount(Own(MeshProcessing.CullBackfaces(mesh, cube.transform, perspective, 100f))), Is.EqualTo(2));
        }

        [Test]
        public void MirroredTransformKeepsTheFaceTowardTheView()
        {
            GameObject cube = OptimizeToolTestScene.Cube("Mirrored", Vector3.zero);
            cube.transform.localScale = new Vector3(-1f, 1f, 1f);
            Camera camera = OptimizeToolTestScene.Camera(new Vector3(0f, 0f, -10f), Quaternion.identity, true);

            Mesh kept = Own(MeshProcessing.CullBackfaces(ReadableCube(cube), cube.transform, camera, 89f));

            Assert.That(OptimizeToolTestScene.TriangleCount(kept), Is.EqualTo(2));
            foreach (Vector3 vertex in kept.vertices)
                Assert.That(vertex.z, Is.EqualTo(-0.5f), "A world-space winding test would keep the back face of a mirrored mesh.");
        }

        [Test]
        public void ViewDirectionMatchesAnOrthographicCamera()
        {
            GameObject cube = OptimizeToolTestScene.Cube("Cube", Vector3.zero);
            Camera camera = OptimizeToolTestScene.Camera(new Vector3(0f, 0f, -10f), Quaternion.identity, true);
            Mesh mesh = ReadableCube(cube);

            Mesh byDirection = Own(MeshProcessing.CullBackfaces(mesh, cube.transform, Vector3.forward, 89f));
            Mesh byCamera = Own(MeshProcessing.CullBackfaces(mesh, cube.transform, camera, 89f));

            Assert.That(byDirection.vertices, Is.EqualTo(byCamera.vertices), "Looking along +Z keeps the same face as a camera looking along +Z.");
            foreach (Vector3 vertex in byDirection.vertices) Assert.That(vertex.z, Is.EqualTo(-0.5f), "The kept face looks toward the viewer.");
        }

        [Test]
        public void InvalidViewAndAngleAreRejected()
        {
            GameObject cube = OptimizeToolTestScene.Cube("Cube", Vector3.zero);
            Mesh mesh = ReadableCube(cube);
            Assert.Throws<ArgumentException>(() => MeshProcessing.CullBackfaces(mesh, cube.transform, Vector3.zero, 90f));
            Assert.Throws<ArgumentOutOfRangeException>(() => MeshProcessing.CullBackfaces(mesh, cube.transform, Vector3.forward, 181f));
        }

        [Test]
        public void MirroringTransformFlipsTheWinding()
        {
            Mesh mesh = ReadableCube(OptimizeToolTestScene.Cube("Cube", Vector3.zero));
            MeshProcessing.TransformMesh(mesh, Matrix4x4.Scale(new Vector3(-1f, 1f, 1f)));

            Vector3[] vertices = mesh.vertices, normals = mesh.normals;
            int[] triangles = mesh.triangles;
            for (int i = 0; i < triangles.Length; i += 3)
            {
                Vector3 a = vertices[triangles[i]], b = vertices[triangles[i + 1]], c = vertices[triangles[i + 2]];
                Assert.That(Vector3.Dot(Vector3.Cross(b - a, c - a), normals[triangles[i]]), Is.GreaterThan(0f),
                    "The winding must still face along the normal after a mirror.");
            }
        }

        [Test]
        public void CombineFillsChannelsThatOnlySomeInputsHave()
        {
            Mesh colored = ReadableCube(OptimizeToolTestScene.Cube("Colored", Vector3.zero));
            var red = new Color[colored.vertexCount];
            for (int i = 0; i < red.Length; i++) red[i] = Color.red;
            colored.colors = red;
            Mesh plain = ReadableCube(OptimizeToolTestScene.Cube("Plain", Vector3.zero));

            Mesh combined = Own(MeshProcessing.Combine(new[]
            {
                new CombineInstance { mesh = colored, transform = Matrix4x4.identity },
                new CombineInstance { mesh = plain, transform = Matrix4x4.Translate(Vector3.right * 2f) },
            }, true, false));

            Assert.That(combined.HasVertexAttribute(VertexAttribute.Color), Is.True, "A channel one input has is kept.");
            Color[] colors = combined.colors;
            Assert.That(colors[0], Is.EqualTo(Color.red));
            Assert.That(colors[colored.vertexCount], Is.EqualTo(Color.white), "The input without colors gets white.");
        }

        [Test]
        public void CombineSwitchesTo32BitIndicesAbove65535Vertices()
        {
            Mesh large = Own(Strip(40002));
            Mesh combined = Own(MeshProcessing.Combine(new[]
            {
                new CombineInstance { mesh = large, transform = Matrix4x4.identity },
                new CombineInstance { mesh = large, transform = Matrix4x4.Translate(Vector3.up) },
            }, true, false));

            Assert.That(large.indexFormat, Is.EqualTo(IndexFormat.UInt16));
            Assert.That(combined.vertexCount, Is.EqualTo(80004));
            Assert.That(combined.indexFormat, Is.EqualTo(IndexFormat.UInt32));
        }

        [Test]
        public void SelectedTrianglesKeepEveryVertexAttribute()
        {
            Mesh mesh = ReadableCube(OptimizeToolTestScene.Cube("Cube", Vector3.zero));
            var extra = new List<Vector4>();
            for (int i = 0; i < mesh.vertexCount; i++) extra.Add(new Vector4(i, i * 2, i * 3, i * 4));
            mesh.SetUVs(3, extra);
            int[] all = mesh.triangles;

            Mesh selected = Own(MeshProcessing.SelectTriangles(mesh, new List<int[]> { new[] { all[3], all[4], all[5] } }, "Selected"));

            Assert.That(selected.vertexCount, Is.EqualTo(3));
            Assert.That(selected.HasVertexAttribute(VertexAttribute.Tangent), Is.True);
            Assert.That(selected.GetVertexAttributeDimension(VertexAttribute.TexCoord3), Is.EqualTo(4));
            var copied = new List<Vector4>();
            selected.GetUVs(3, copied);
            Assert.That(copied[0], Is.EqualTo(extra[all[3]]), "Raw vertex data moves with its vertex.");
        }

        [Test]
        public void OcclusionCountsOnlyCollidersBetweenTheViewAndTheSource()
        {
            GameObject target = OptimizeToolTestScene.Cube("Target", Vector3.zero);
            Camera camera = OptimizeToolTestScene.Camera(new Vector3(0f, 0f, -10f), Quaternion.identity, false);
            MeshFilter filter = target.GetComponent<MeshFilter>();
            Mesh readable = ReadableCube(target);

            Assert.That(MeshProcessing.IsOccluded(filter, readable, camera, 100, 0.01, ~0), Is.False,
                "The source's own Collider never hides it.");

            GameObject behind = OptimizeToolTestScene.Cube("Behind", new Vector3(0f, 0f, 3f));
            behind.transform.localScale = new Vector3(6f, 6f, 0.2f);
            Assert.That(MeshProcessing.IsOccluded(filter, readable, camera, 100, 0.01, ~0), Is.False,
                "A Collider behind the source does not hide it.");

            GameObject wall = OptimizeToolTestScene.Cube("Wall", new Vector3(0f, 0f, -3f));
            wall.transform.localScale = new Vector3(6f, 6f, 0.2f);
            Assert.That(MeshProcessing.IsOccluded(filter, readable, camera, 100, 0.01, ~0), Is.True);
            Assert.That(MeshProcessing.IsOccluded(filter, readable, camera, 100, 0.01, 1 << 5), Is.False,
                "Colliders outside the layer mask are not occluders.");
        }

        [Test]
        public void AncestorColliderHidesTheSourceOnlyFromOutsideIt()
        {
            Camera camera = OptimizeToolTestScene.Camera(new Vector3(0f, 0f, -10f), Quaternion.identity, false);
            // A body whose Collider wraps its visual child, as a Rigidbody with a mesh below it has.
            var body = new GameObject("Body");
            body.AddComponent<BoxCollider>().size = Vector3.one * 3f;
            GameObject visual = OptimizeToolTestScene.Cube("Visual", Vector3.zero, body.transform);
            Object.DestroyImmediate(visual.GetComponent<Collider>());
            MeshFilter filter = visual.GetComponent<MeshFilter>();
            Mesh readable = ReadableCube(visual);

            Assert.That(MeshProcessing.IsOccluded(filter, readable, camera, 100, 0.01, ~0), Is.False,
                "A parent Collider that contains the source is its own proxy.");

            // A parent whose Collider stands in front of the child, without containing it, is in the way like any wall.
            var shield = new GameObject("Shield");
            var wall = shield.AddComponent<BoxCollider>();
            wall.center = new Vector3(0f, 0f, -3f);
            wall.size = new Vector3(6f, 6f, 0.2f);
            body.transform.SetParent(shield.transform, true);
            Assert.That(MeshProcessing.IsOccluded(filter, readable, camera, 100, 0.01, ~0), Is.True);
        }

        private Mesh ReadableCube(GameObject cube) =>
            Own(MeshProcessing.ReadableCopy(cube.GetComponent<MeshFilter>().sharedMesh, allowReadableCopy: true));

        private Mesh Own(Mesh mesh)
        {
            Assert.That(mesh, Is.Not.Null);
            _owned.Add(mesh);
            return mesh;
        }

        /// <summary>A mesh of <paramref name="vertices"/> vertices in separate triangles, with normals.</summary>
        private static Mesh Strip(int vertices)
        {
            var positions = new Vector3[vertices];
            for (int i = 0; i < vertices; i++)
                positions[i] = new Vector3(i % 3 == 1 ? 1f : 0f, (i / 3) * 0.01f + (i % 3 == 2 ? 0.005f : 0f), 0f);
            var indices = new int[vertices / 3 * 3];
            for (int i = 0; i < indices.Length; i++) indices[i] = i;
            var mesh = new Mesh { indexFormat = IndexFormat.UInt16, vertices = positions };
            mesh.SetTriangles(indices, 0);
            mesh.RecalculateNormals();
            return mesh;
        }
    }
}
