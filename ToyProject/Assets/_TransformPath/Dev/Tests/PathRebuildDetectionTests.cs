using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Common.TransformPath.Tests
{
    /// <summary>
    /// A Rebuild compares the authoring with what it published before it makes
    /// anything. These tests pin what that comparison must still see: every change
    /// that a full build would publish, and every value a full build would reject.
    /// </summary>
    public sealed class PathRebuildDetectionTests : PathDriverTestBase
    {
        private int _changes;

        private void Count(PathProviderBehaviour provider)
        {
            _changes = 0;
            provider.PathChanged += () => _changes++;
        }

        private PathEventSettingSO SpeedEvent(string name, float target, PathEventSettingSO delayed = null)
        {
            PathEventSettingSO setting = _scene.CreateEvent(name);
            setting.UseSpeedChange = true;
            setting.SpeedTarget = target;
            if (delayed != null)
                setting.DelayedEvents.Add(new PathEventSettingSO.DelayedEventEntry { Delay = 1f, EventSetting = delayed });
            return setting;
        }

        private static void SetSerialized(Object target, System.Action<SerializedObject> change)
        {
            var serialized = new SerializedObject(target);
            change(serialized);
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        [Test]
        public void NothingChanged_PublishesNothing_AndKeepsTheRoute()
        {
            PathData path = Line(10f, 2f);
            _scene.SetEvents(path, (0.5f, SpeedEvent("event", 3f)));
            PathRoute route = path.GetRoute();
            int revision = path.Revision;
            int definition = path.DefinitionRevision;
            Count(path);

            path.Rebuild();
            path.Rebuild();

            Assert.AreEqual(0, _changes);
            Assert.AreEqual(revision, path.Revision);
            Assert.AreEqual(definition, path.DefinitionRevision);
            Assert.AreSame(route, path.GetRoute());
        }

        [Test]
        public void EventAssetChangedInPlace_IsADefinitionChange()
        {
            PathData path = Line(10f, 2f);
            PathEventSettingSO setting = SpeedEvent("event", 3f);
            _scene.SetEvents(path, (0.5f, setting));
            int definition = path.DefinitionRevision;

            setting.SpeedTarget = 4f;
            path.Rebuild();

            Assert.AreEqual(definition + 1, path.DefinitionRevision);
        }

        [Test]
        public void DelayedEventAssetChangedInPlace_IsADefinitionChange()
        {
            PathData path = Line(10f, 2f);
            PathEventSettingSO delayed = SpeedEvent("later", 3f);
            _scene.SetEvents(path, (0.5f, SpeedEvent("event", 2f, delayed)));
            int definition = path.DefinitionRevision;

            delayed.EventName = "renamed";
            path.Rebuild();

            Assert.AreEqual(definition + 1, path.DefinitionRevision);
        }

        [Test]
        public void DelayOfADelayedEventChanged_IsADefinitionChange()
        {
            PathData path = Line(10f, 2f);
            PathEventSettingSO setting = SpeedEvent("event", 2f, SpeedEvent("later", 3f));
            _scene.SetEvents(path, (0.5f, setting));
            int definition = path.DefinitionRevision;

            setting.DelayedEvents[0].Delay = 2f;
            path.Rebuild();

            Assert.AreEqual(definition + 1, path.DefinitionRevision);
        }

        [Test]
        public void EventPositionChanged_IsADefinitionChange()
        {
            PathData path = Line(10f, 2f);
            _scene.SetEvents(path, (0.5f, SpeedEvent("event", 3f)));
            int definition = path.DefinitionRevision;

            SetSerialized(path, serialized => serialized.FindProperty("_pathEvents").GetArrayElementAtIndex(0)
                .FindPropertyRelative("NormalizedTime").floatValue = 0.6f);
            path.Rebuild();

            Assert.AreEqual(definition + 1, path.DefinitionRevision);
        }

        [Test]
        public void DisabledChangesValueEdited_IsNoChange()
        {
            PathData path = Line(10f, 2f);
            PathEventSettingSO setting = _scene.CreateEvent("name only");
            _scene.SetEvents(path, (0.5f, setting));
            int definition = path.DefinitionRevision;
            Count(path);

            setting.SpeedTarget = 7f;
            path.Rebuild();

            Assert.AreEqual(definition, path.DefinitionRevision);
            Assert.AreEqual(0, _changes);
        }

        [Test]
        public void EventAssetMadeInvalidInPlace_FailsTheBuild()
        {
            PathData path = Line(10f, 2f);
            PathEventSettingSO setting = SpeedEvent("event", 3f);
            _scene.SetEvents(path, (0.5f, setting));

            setting.SpeedTarget = 0f;
            LogAssert.Expect(LogType.Error, new Regex("could not build: Path event definitions are invalid"));
            path.Rebuild();

            Assert.IsFalse(path.IsReady);
        }

        [Test]
        public void EventAssetsMadeCyclicInPlace_FailTheBuild()
        {
            PathData path = Line(10f, 2f);
            PathEventSettingSO later = SpeedEvent("later", 3f);
            PathEventSettingSO setting = SpeedEvent("event", 2f, later);
            _scene.SetEvents(path, (0.5f, setting));

            later.DelayedEvents.Add(new PathEventSettingSO.DelayedEventEntry { Delay = 1f, EventSetting = setting });
            LogAssert.Expect(LogType.Error, new Regex("cannot contain a cycle"));
            path.Rebuild();

            Assert.IsFalse(path.IsReady);
        }

        [Test]
        public void MovementValueChangedInPlace_IsADefinitionChange()
        {
            PathData path = Line(10f, 2f);
            int definition = path.DefinitionRevision;

            SetSerialized(path, serialized => serialized.FindProperty("_moveValue").floatValue = 3f);
            path.Rebuild();

            Assert.AreEqual(definition + 1, path.DefinitionRevision);
            Assert.AreEqual(3f, path.MovementSettings.Value);
        }

        [Test]
        public void MovementValueMadeInvalidInPlace_FailsTheBuild()
        {
            PathData path = Line(10f, 2f);

            SetSerialized(path, serialized => serialized.FindProperty("_moveValue").floatValue = 0f);
            LogAssert.Expect(LogType.Error, new Regex("could not build: Movement value must be finite"));
            path.Rebuild();

            Assert.IsFalse(path.IsReady);
        }

        [Test]
        public void TimeCurveKeyChangedInPlace_IsADefinitionChange()
        {
            PathData path = _scene.CreatePath(PathMovementSettings.Time(4f, AnimationCurve.EaseInOut(0f, 0f, 1f, 1f)),
                EPathCurveType.Linear, Vector3.zero, new Vector3(10f, 0f, 0f));
            int definition = path.DefinitionRevision;
            Count(path);
            path.Rebuild();
            Assert.AreEqual(0, _changes, "The same curve is no change.");

            SetSerialized(path, serialized =>
            {
                var curve = new AnimationCurve(new Keyframe(0f, 0f, 0f, 2f), new Keyframe(1f, 1f, 0f, 0f));
                serialized.FindProperty("_timeCurve").animationCurveValue = curve;
            });
            path.Rebuild();

            Assert.AreEqual(definition + 1, path.DefinitionRevision);
        }

        [Test]
        public void TimeCurveRemoved_IsADefinitionChange_AndPutBackIsOneToo()
        {
            AnimationCurve curve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);
            PathData path = _scene.CreatePath(PathMovementSettings.Time(4f, curve),
                EPathCurveType.Linear, Vector3.zero, new Vector3(10f, 0f, 0f));
            int definition = path.DefinitionRevision;

            SetSerialized(path, serialized => serialized.FindProperty("_timeCurve").animationCurveValue = new AnimationCurve());
            path.Rebuild();
            Assert.AreEqual(definition + 1, path.DefinitionRevision);
            Count(path);
            path.Rebuild();
            Assert.AreEqual(0, _changes, "No curve again is no change.");

            SetSerialized(path, serialized => serialized.FindProperty("_timeCurve").animationCurveValue = curve);
            path.Rebuild();
            Assert.AreEqual(definition + 2, path.DefinitionRevision);
        }

        [Test]
        public void ControlPointMoved_IsAGeometryChangeOnly()
        {
            PathData path = Line(10f, 2f);
            int revision = path.Revision;
            int definition = path.DefinitionRevision;

            path.transform.GetChild(1).position = new Vector3(12f, 0f, 0f);
            path.Rebuild();

            Assert.AreEqual(revision + 1, path.Revision);
            Assert.AreEqual(definition, path.DefinitionRevision);
            Assert.AreEqual(12f, path.PathLength, 1e-4f);
        }

        [Test]
        public void Sequence_NothingChanged_PublishesNothing_AndKeepsTheRoute()
        {
            PathData first = Line(10f, 2f);
            PathData second = _scene.CreatePath(PathMovementSettings.Speed(2f), EPathCurveType.Linear,
                new Vector3(10f, 0f, 0f), new Vector3(10f, 0f, 10f));
            MultiPathData sequence = _scene.CreateSequence();
            sequence.SetSegments(new[]
            {
                new PathSegmentAuthoring(first),
                new PathSegmentAuthoring(second, PathMovementSettings.Time(3f, AnimationCurve.EaseInOut(0f, 0f, 1f, 1f))),
            });
            PathRoute route = sequence.GetRoute();
            Count(sequence);

            sequence.Rebuild();
            second.Rebuild();

            Assert.AreEqual(0, _changes);
            Assert.AreSame(route, sequence.GetRoute());
        }

        [Test]
        public void Sequence_OverrideValueChangedInPlace_IsADefinitionChange()
        {
            PathData first = Line(10f, 2f);
            MultiPathData sequence = _scene.CreateSequence();
            sequence.SetSegments(new[] { new PathSegmentAuthoring(first, PathMovementSettings.Speed(4f)) });
            int definition = sequence.DefinitionRevision;

            SetSerialized(sequence, serialized => serialized.FindProperty("_segments").GetArrayElementAtIndex(0)
                .FindPropertyRelative("_moveValue").floatValue = 5f);
            sequence.Rebuild();

            Assert.AreEqual(definition + 1, sequence.DefinitionRevision);
            Assert.AreEqual(5f, sequence.GetSegmentMovement(0).Value);
        }

        [Test]
        public void Sequence_OverrideValueMadeInvalidInPlace_FailsTheBuild()
        {
            PathData first = Line(10f, 2f);
            MultiPathData sequence = _scene.CreateSequence();
            sequence.SetSegments(new[] { new PathSegmentAuthoring(first, PathMovementSettings.Speed(4f)) });

            SetSerialized(sequence, serialized => serialized.FindProperty("_segments").GetArrayElementAtIndex(0)
                .FindPropertyRelative("_moveValue").floatValue = 0f);
            LogAssert.Expect(LogType.Error, new Regex("Segment 0 movement settings are invalid"));
            sequence.Rebuild();

            Assert.IsFalse(sequence.IsReady);
        }

        [Test]
        public void Sequence_SegmentPathReplaced_FollowsTheNewPathOnly()
        {
            PathData first = Line(10f, 2f);
            PathData replacement = Line(20f, 2f);
            MultiPathData sequence = _scene.CreateSequence();
            sequence.SetSegments(new[] { new PathSegmentAuthoring(first) });
            sequence.SetSegments(new[] { new PathSegmentAuthoring(replacement) });
            Count(sequence);

            first.transform.GetChild(1).position = new Vector3(11f, 0f, 0f);
            first.Rebuild();
            Assert.AreEqual(0, _changes, "The path that left the sequence no longer rebuilds it.");

            replacement.transform.GetChild(1).position = new Vector3(25f, 0f, 0f);
            replacement.Rebuild();
            Assert.AreEqual(1, _changes);
            Assert.AreEqual(25f, sequence.PathLength, 1e-4f);
        }

        [Test]
        public void Shape_MovementChangedInPlace_IsADefinitionChange_AndTheSameIsNot()
        {
            var host = new GameObject("Shape");
            _objects.Add(host);
            TestCircleShape shape = host.AddComponent<TestCircleShape>();
            shape.Rebuild();
            int definition = shape.DefinitionRevision;
            Count(shape);

            shape.Rebuild();
            Assert.AreEqual(0, _changes);

            SetSerialized(shape, serialized => serialized.FindProperty("_moveValue").floatValue = 9f);
            shape.Rebuild();

            Assert.AreEqual(definition + 1, shape.DefinitionRevision);
        }

        [Test]
        public void MovementChangesTooSmallToCount_AddUpAgainstThePublishedValue()
        {
            PathData path = Line(10f, 2f);
            int definition = path.DefinitionRevision;

            // Each step alone counts as the same value; together they do not.
            for (int step = 1; step <= 6; step++)
            {
                float value = 2f + step * 1e-6f;
                SetSerialized(path, serialized => serialized.FindProperty("_moveValue").floatValue = value);
                path.Rebuild();
            }

            Assert.Greater(path.DefinitionRevision, definition);
            Assert.AreNotEqual(2f, path.MovementSettings.Value);
        }
    }
}
