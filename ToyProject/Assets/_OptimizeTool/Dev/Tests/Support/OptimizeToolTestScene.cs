using System.Collections;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Common.OptimizeTool.Tests
{
    /// <summary>
    /// Scene, output folder and Play Mode helpers shared by the OptimizeTool tests. Every test writes its assets under
    /// <see cref="OutputRoot"/>, which the fixtures delete afterwards.
    /// </summary>
    internal static class OptimizeToolTestScene
    {
        internal const string OutputRoot = "Assets/_OptimizeToolTestOutput";
        private const float PlayModeTimeoutSeconds = 30f;

        internal static void NewEmptyScene() => EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        /// <summary>An output folder under <see cref="OutputRoot"/>. It is not created; the tools create it.</summary>
        internal static string OutputFolder(string name) => OutputRoot + "/" + name;

        internal static void DeleteOutput()
        {
            if (AssetDatabase.IsValidFolder(OutputRoot)) AssetDatabase.DeleteAsset(OutputRoot);
        }

        /// <summary>A unit cube with a BoxCollider, as the samples use.</summary>
        internal static GameObject Cube(string name, Vector3 position, Transform parent = null)
        {
            GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = name;
            if (parent != null) cube.transform.SetParent(parent, false);
            cube.transform.localPosition = position;
            return cube;
        }

        internal static Camera Camera(Vector3 position, Quaternion rotation, bool orthographic)
        {
            var camera = new GameObject("Test Camera").AddComponent<Camera>();
            camera.transform.SetPositionAndRotation(position, rotation);
            camera.orthographic = orthographic;
            camera.fieldOfView = 60f;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 100f;
            return camera;
        }

        internal static Material Material(string name)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
            Assert.That(shader, Is.Not.Null, "The URP Unlit shader is missing.");
            return new Material(shader) { name = name };
        }

        /// <summary>Sets serialized fields of a component, as the Inspector does, without Undo.</summary>
        internal static void Set(Object target, System.Action<SerializedObject> assign)
        {
            var serialized = new SerializedObject(target);
            assign(serialized);
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        internal static int TriangleCount(Mesh mesh)
        {
            int count = 0;
            for (int submesh = 0; submesh < mesh.subMeshCount; submesh++) count += (int)mesh.GetIndexCount(submesh) / 3;
            return count;
        }

        /// <summary>
        /// Enters Play Mode from an Edit Mode test. The project has Enter Play Mode Options with domain and scene reload
        /// off, so the test and the scene it built keep running across the transition. The Test Framework accepts its own
        /// EnterPlayMode instruction only from the test method itself, so this sets Play Mode and yields null.
        /// </summary>
        internal static IEnumerator EnterPlayMode()
        {
            Assert.That(EditorApplication.isPlaying, Is.False, "A test entered Play Mode twice.");
            const EnterPlayModeOptions noReload = EnterPlayModeOptions.DisableDomainReload | EnterPlayModeOptions.DisableSceneReload;
            Assert.That(EditorSettings.enterPlayModeOptionsEnabled && (EditorSettings.enterPlayModeOptions & noReload) == noReload,
                Is.True, "These tests need Enter Play Mode Options with domain and scene reload off, as the project sets.");
            EditorApplication.isPlaying = true;
            float deadline = Time.realtimeSinceStartup + PlayModeTimeoutSeconds;
            while (!EditorApplication.isPlaying)
            {
                if (Time.realtimeSinceStartup > deadline) Assert.Fail("Timed out entering Play Mode.");
                yield return null;
            }
        }

        internal static IEnumerator ExitPlayMode()
        {
            if (!EditorApplication.isPlaying) yield break;
            EditorApplication.isPlaying = false;
            float deadline = Time.realtimeSinceStartup + PlayModeTimeoutSeconds;
            while (EditorApplication.isPlaying)
            {
                if (Time.realtimeSinceStartup > deadline) Assert.Fail("Timed out leaving Play Mode.");
                yield return null;
            }
        }
    }
}
