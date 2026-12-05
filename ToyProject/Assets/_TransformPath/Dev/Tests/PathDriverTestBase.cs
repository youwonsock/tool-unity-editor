using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace Common.TransformPath.Tests
{
    /// <summary>
    /// Components wired together and ticked by a real runtime driver, one frame at
    /// a time. Edit Mode runs no Unity messages, so the helpers at the end call the
    /// ones a test needs.
    /// </summary>
    public abstract class PathDriverTestBase : PathBoundaryIsolatedTest
    {
        private protected PathTestScene _scene;
        private protected readonly List<GameObject> _objects = new List<GameObject>();
        private protected readonly List<Object> _assets = new List<Object>();
        private protected PathRuntimeDriver _driver;
        private protected int _frame;

        [SetUp]
        public void SetUpDriver()
        {
            _scene = new PathTestScene();
            _driver = new PathRuntimeDriver();
            _frame = 0;
        }

        [TearDown]
        public void TearDownDriver()
        {
            for (int i = _objects.Count - 1; i >= 0; i--)
                if (_objects[i] != null)
                    Object.DestroyImmediate(_objects[i]);
            _objects.Clear();
            for (int i = _assets.Count - 1; i >= 0; i--)
                if (_assets[i] != null)
                    Object.DestroyImmediate(_assets[i]);
            _assets.Clear();
            _scene.Dispose();
        }

        private protected PathFollower CreateFollower()
        {
            var host = new GameObject("Follower");
            _objects.Add(host);
            PathFollower follower = host.AddComponent<PathFollower>();
            follower.Initialize();
            _driver.Register(follower);
            return follower;
        }

        private protected PathQueueMember CreateMember()
        {
            PathFollower follower = CreateFollower();
            return follower.gameObject.AddComponent<PathQueueMember>();
        }

        private protected QueuedPathManager CreateManager(PathProviderBehaviour route)
        {
            var host = new GameObject("Queue");
            _objects.Add(host);
            QueuedPathManager manager = host.AddComponent<QueuedPathManager>();
            manager.Initialize();
            manager.ConfigureRoute(route);
            _driver.Register(manager);
            return manager;
        }

        // The driver's frame: effects, queue, movement, with its snapshot rules.
        private protected void Frames(int count, float deltaTime = 1f / 60f)
        {
            for (int n = 0; n < count; n++)
            {
                _driver.Tick(deltaTime, ++_frame);
                if (_driver.Faults.Count > 0)
                    Assert.Fail($"Frame {_frame} faulted: {_driver.Faults[0]}");
            }
        }

        private protected PathData Line(float length, float speed) =>
            _scene.CreatePath(PathMovementSettings.Speed(speed), EPathCurveType.Linear,
                Vector3.zero, new Vector3(length, 0f, 0f));

        // A path with Transform points that nothing has built yet.
        private protected PathData UnbuiltPath(Vector3 from, Vector3 to)
        {
            var host = new GameObject("Unbuilt");
            _objects.Add(host);
            var start = new GameObject("Start").transform;
            start.SetParent(host.transform);
            start.position = from;
            var end = new GameObject("End").transform;
            end.SetParent(host.transform);
            end.position = to;
            PathData path = host.AddComponent<PathData>();
            var points = new UnityEditor.SerializedObject(path);
            UnityEditor.SerializedProperty list = SerializedPropertyArray(points, "_pathPoints", 2);
            list.GetArrayElementAtIndex(0).objectReferenceValue = start;
            list.GetArrayElementAtIndex(1).objectReferenceValue = end;
            points.ApplyModifiedPropertiesWithoutUndo();
            return path;
        }

        // What Play Mode's Awake records; Edit Mode does not run it.
        private protected static void WakePath(PathData path) =>
            typeof(PathData)
                .GetMethod("Awake", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                .Invoke(path, null);

        private protected static UnityEditor.SerializedProperty SerializedPropertyArray(UnityEditor.SerializedObject serialized, string name, int size)
        {
            UnityEditor.SerializedProperty property = serialized.FindProperty(name);
            property.arraySize = size;
            return property;
        }

        // Edit Mode does not call OnDestroy for a component that never woke; Play
        // Mode does, and then the component is gone, so the test does both.
        private protected static void DestroyProvider(PathProviderBehaviour provider)
        {
            typeof(PathProviderBehaviour)
                .GetMethod("OnDestroy", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                .Invoke(provider, null);
            Object.DestroyImmediate(provider.gameObject);
        }

        // What Play Mode runs when a member wakes, for each of these it declares; Edit Mode
        // runs none. A member that cached its manager there would show it in the tests.
        private protected static void WakeMember(PathQueueMember member)
        {
            foreach (string message in new[] { "Awake", "OnEnable", "Start" })
                typeof(PathQueueMember)
                    .GetMethod(message, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                    ?.Invoke(member, null);
        }

        private protected static void DestroyMember(PathQueueMember member)
        {
            typeof(PathQueueMember)
                .GetMethod("OnDestroy", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                .Invoke(member, null);
            Object.DestroyImmediate(member);
        }

        // Edit Mode does not call OnDisable for a component that never woke; Play Mode does.
        private protected static void DisableMember(PathQueueMember member)
        {
            member.enabled = false;
            typeof(PathQueueMember)
                .GetMethod("OnDisable", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                .Invoke(member, null);
        }

        private protected static IReadOnlyList<Transform> GetPoints(PathData path) => path.PathPoints;
    }
}
