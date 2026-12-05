using System.Collections;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;

namespace Common.TransformPath.Tests
{
    /// <summary>
    /// What only a real Play Mode shows: entered from an Edit Mode test, as the
    /// FlowField tests do. This needs Enter Play Mode Options with domain and scene
    /// reload off, as this project has, so the test keeps running across the
    /// transition. Play Mode is switched here and the test yields only null,
    /// because the Test Framework accepts its own EnterPlayMode instruction only
    /// from the test method's enumerator, not from a helper.
    /// </summary>
    public sealed class PathPlayModeTests : PathBoundaryIsolatedTest
    {
        private const string SAMPLE_SCENE = "Assets/_TransformPath/Samples/Scenes/TransformPathSample.unity";
        private const float TIMEOUT_SECONDS = 60f;

        private static IEnumerator EnterPlayMode()
        {
            Assert.IsFalse(EditorApplication.isPlaying, "A test entered Play Mode twice.");
            Assert.IsFalse(EditorUtility.scriptCompilationFailed, "Scripts do not compile.");
            EditorApplication.isPlaying = true;
            float deadline = Time.realtimeSinceStartup + TIMEOUT_SECONDS;
            while (!EditorApplication.isPlaying)
            {
                if (Time.realtimeSinceStartup > deadline)
                    Assert.Fail("Timed out entering Play Mode.");
                yield return null;
            }
            // Every Awake and Start has run after one more frame.
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator LeavePlayMode()
        {
            if (EditorApplication.isPlaying)
            {
                EditorApplication.isPlaying = false;
                while (EditorApplication.isPlaying)
                    yield return null;
            }
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }

        [UnityTest]
        public IEnumerator ShapeThatFailedToBuildInEditMode_ReportsItAgainWhenPlayModeBuildsIt()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var host = new GameObject("Broken Shape");
            TestCircleShape shape = host.AddComponent<TestCircleShape>();
            shape.Radius = 0f;
            // What the Scene View does for a shape on every repaint in Edit Mode.
            LogAssert.Expect(LogType.Error, new Regex("TestCircleShape 'Broken Shape' could not build"));
            shape.Rebuild();
            shape.Rebuild();
            LogAssert.NoUnexpectedReceived();

            // Play Mode's Awake builds it again. Unity keeps the component's fields here,
            // so without the reset at Play Mode's start this failure would stay silent.
            LogAssert.Expect(LogType.Error, new Regex("TestCircleShape 'Broken Shape' could not build"));
            yield return EnterPlayMode();

            TestCircleShape playing = Object.FindAnyObjectByType<TestCircleShape>();
            Assert.IsNotNull(playing);
            Assert.IsTrue(playing.WasBuildRequested, "Play Mode's Awake did not build the shape.");
            Assert.IsFalse(playing.IsReady);
        }

        [UnityTest]
        public IEnumerator PathBuiltInEditMode_IsBuiltAgainFromItsPointsWhenPlayModeStarts()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var host = new GameObject("Path");
            var start = new GameObject("Start").transform;
            var end = new GameObject("End").transform;
            start.SetParent(host.transform);
            end.SetParent(host.transform);
            end.position = new Vector3(10f, 0f, 0f);
            // Inactive, so its Awake does not run when Play Mode starts: only the reset can clear it.
            host.SetActive(false);
            PathData path = host.AddComponent<PathData>();
            path.SetPathPoints(new[] { start, end });
            Assert.AreEqual(10f, path.PathLength, 1e-4f);
            end.position = new Vector3(25f, 0f, 0f);

            yield return EnterPlayMode();

            PathData playing = Object.FindAnyObjectByType<PathData>(FindObjectsInactive.Include);
            Assert.IsNotNull(playing);
            // A sequence or a follower that uses it now builds it from where its points are.
            playing.EnsureBuilt();
            Assert.AreEqual(25f, playing.PathLength, 1e-4f);
        }

        private static IEnumerator WaitSeconds(float seconds)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (Time.realtimeSinceStartup < end)
                yield return null;
        }

        // The lane puts its last member at the start and each one before it a gap further on.
        private static void AssertQueueSpreadFromTheStart(QueuedPathManager manager, string when)
        {
            int count = manager.MemberCount;
            Assert.Greater(count, 1, $"The sample's queue has no members {when}.");
            float gap = Mathf.Clamp(manager.DefaultSpacing * 1.5f / manager.RouteProvider.PathLength, 0.01f, 0.3f);
            for (int i = 0; i < count; i++)
            {
                float expected = Mathf.Clamp01((count - 1 - i) * gap);
                Assert.AreEqual(expected, manager.GetMember(i).Follower.Progress, 0.02f,
                    $"Member {i} from the front is not at its place in the line {when}.");
            }
        }

        // The sample's controller, driven as its buttons drive it. The tests do not reference the sample assembly.
        private static void PressSampleButton(string method)
        {
            foreach (MonoBehaviour behaviour in Object.FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None))
            {
                if (behaviour.GetType().Name != "TransformPathOverviewController")
                    continue;
                behaviour.SendMessage(method, SendMessageOptions.RequireReceiver);
                return;
            }
            Assert.Fail("The sample scene has no TransformPathOverviewController.");
        }

        // The sample logs the events it hears; an error or an exception it logged would fail the test on its own.
        [UnityTest]
        public IEnumerator SampleScene_Plays_WithItsLinesDrawn_AndTheQueueSpreadOutFromTheStart()
        {
            EditorSceneManager.OpenScene(SAMPLE_SCENE, OpenSceneMode.Single);
            // References saved under the line renderer's old field name still load.
            PathDataLineRenderer[] drawers = Object.FindObjectsByType<PathDataLineRenderer>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);
            Assert.Greater(drawers.Length, 0, "The sample scene has no PathDataLineRenderer.");
            foreach (PathDataLineRenderer drawer in drawers)
                Assert.IsNotNull(new SerializedObject(drawer).FindProperty("_provider").objectReferenceValue,
                    $"'{drawer.name}' lost its path reference.");
            foreach (GameObject gameObject in Object.FindObjectsByType<GameObject>(
                         FindObjectsInactive.Include, FindObjectsSortMode.None))
                Assert.AreEqual(0, GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(gameObject),
                    $"'{gameObject.name}' has a missing script.");

            yield return EnterPlayMode();

            int drawn = 0;
            foreach (PathDataLineRenderer drawer in Object.FindObjectsByType<PathDataLineRenderer>(FindObjectsSortMode.None))
            {
                Assert.IsTrue(drawer.IsInitialized, $"'{drawer.name}' did not initialize.");
                Assert.GreaterOrEqual(drawer.GetComponent<LineRenderer>().positionCount, 2, $"'{drawer.name}' drew no line.");
                drawn++;
            }
            Assert.Greater(drawn, 0);

            QueuedPathManager manager = Object.FindAnyObjectByType<QueuedPathManager>();
            Assert.IsNotNull(manager, "The sample scene has no active QueuedPathManager.");
            AssertQueueSpreadFromTheStart(manager, "at the start");

            // The Queue lane on screen: its members move on from their places.
            PressSampleButton("ShowQueuedLane");
            float leaderAtStart = manager.GetMember(0).Follower.Progress;
            yield return WaitSeconds(1.5f);
            Assert.Greater(manager.GetMember(0).Follower.Progress, leaderAtStart, "The queue's leader did not move.");

            // RESET puts every member back on its place in the line.
            PressSampleButton("ResetAll");
            yield return null;
            AssertQueueSpreadFromTheStart(manager, "after RESET");
        }

        private static PathData ScenePath(string name, Vector3 from, Vector3 to)
        {
            var host = new GameObject(name);
            var start = new GameObject(name + " Start").transform;
            var end = new GameObject(name + " End").transform;
            start.SetParent(host.transform);
            end.SetParent(host.transform);
            start.position = from;
            end.position = to;
            PathData path = host.AddComponent<PathData>();
            var serialized = new SerializedObject(path);
            SerializedProperty points = serialized.FindProperty("_pathPoints");
            points.arraySize = 2;
            points.GetArrayElementAtIndex(0).objectReferenceValue = start;
            points.GetArrayElementAtIndex(1).objectReferenceValue = end;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            return path;
        }

        // Long enough for the change monitor to see what happened and poll the linkers a few times.
        private static IEnumerator EditorPolls()
        {
            double until = EditorApplication.timeSinceStartup + 0.3d;
            while (EditorApplication.timeSinceStartup < until)
                yield return null;
        }

        [UnityTest]
        public IEnumerator JointLink_StillFollowsADrag_AfterPlayModeEnded()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            PathData first = ScenePath("First", Vector3.zero, new Vector3(10f, 0f, 0f));
            PathData second = ScenePath("Second", new Vector3(10f, 0f, 0f), new Vector3(20f, 0f, 0f));
            MultiPathData sequence = new GameObject("Sequence").AddComponent<MultiPathData>();
            var serialized = new SerializedObject(sequence);
            SerializedProperty segments = serialized.FindProperty("_segments");
            segments.arraySize = 2;
            segments.GetArrayElementAtIndex(0).FindPropertyRelative("_path").objectReferenceValue = first;
            segments.GetArrayElementAtIndex(1).FindPropertyRelative("_path").objectReferenceValue = second;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            yield return EditorPolls();

            yield return EnterPlayMode();
            EditorApplication.isPlaying = false;
            while (EditorApplication.isPlaying)
                yield return null;
            yield return EditorPolls();

            // Whatever leaving Play Mode did to the objects, the ones in the scene now are the ones to link.
            Transform firstEnd = GameObject.Find("First End").transform;
            Transform secondStart = GameObject.Find("Second Start").transform;
            firstEnd.position = new Vector3(10f, 0f, 3f);
            yield return EditorPolls();

            Assert.AreEqual(new Vector3(10f, 0f, 3f), secondStart.position,
                "The linker lost the sequence when Play Mode ended.");
        }
    }
}
