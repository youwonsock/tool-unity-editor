using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Common.FlowField.Tests
{
    /// <summary>
    /// The components sample runs on components alone: its controller calls
    /// no Goal, obstacle or Modifier method. The FlowFieldGoalTarget sets and
    /// moves the Goal, the FlowFieldDynamicObstacle registers the gate, the
    /// FlowFieldSpeedModifier slows its patch, the field follows the moving
    /// Goal, and the agents read it and move.
    /// </summary>
    [TestFixture, Category("Goal")]
    internal sealed class ComponentsSampleTests : FlowFieldPlayTestBase
    {
        private const string Scene = "Assets/_FlowField/Samples/Scenes/FlowFieldComponentsSample.unity";
        private const int Agents = 100;
        private const float SlowPatch = 0.4f;

        [UnityTest, Timeout(300000)]
        public IEnumerator ComponentsAloneDriveTheField()
        {
            yield return FlowFieldPlayScene.Enter(Scene, FlowFieldBakeMode.RuntimeDynamic);
            FlowFieldManager manager = Manager;
            Assert.That(manager.IsReady, Is.True, FlowFieldPlayScene.Describe());

            // The Goal comes from the FlowFieldGoalTarget, at its Transform.
            Transform goal = GameObject.Find("Goal (FlowFieldGoalTarget)").transform;
            Assert.That(manager.TryGetFieldInfo(out FlowFieldFieldInfo info), Is.True);
            Assert.That(info.HasRequestedGoal, Is.True, "The FlowFieldGoalTarget set no Goal.");
            Assert.That(Vector3.Distance(info.RequestedGoalWorld, goal.position), Is.LessThan(3f),
                "The field's Goal is not where the Goal Target is.");

            // The gate is registered by its FlowFieldDynamicObstacle, the patch by its FlowFieldSpeedModifier.
            Collider gate = GameObject.Find("Gate (FlowFieldDynamicObstacle)").GetComponent<Collider>();
            Assert.That(manager.IsDynamicObstacleRegistered(gate), Is.True, "The gate is not registered.");
            Vector3 patch = GameObject.Find("Slow Patch (FlowFieldSpeedModifier)").transform.position;
            Assert.That(manager.TrySample(new Vector3(patch.x, 0.5f, patch.z), out FlowFieldSample slowed), Is.True);
            Assert.That(slowed.SpeedMultiplier, Is.EqualTo(SlowPatch).Within(0.0001f), "The patch does not slow its cells.");

            // The Goal patrols, so the field is published again and again, and the agents follow it.
            Transform root = GameObject.Find("Agents").transform;
            Assert.That(root.childCount, Is.EqualTo(Agents));
            var before = new Vector3[Agents];
            for (int i = 0; i < Agents; i++)
                before[i] = root.GetChild(i).position;
            int revision = manager.Revision;
            Vector3 goalBefore = goal.position;
            float deadline = Time.realtimeSinceStartup + 20f;
            while (manager.Revision < revision + 2 && Time.realtimeSinceStartup < deadline)
                yield return null;
            Assert.That(manager.Revision, Is.GreaterThanOrEqualTo(revision + 2), "The field did not follow the moving Goal.");
            Assert.That(Vector3.Distance(goal.position, goalBefore), Is.GreaterThan(0.5f), "The Goal did not move.");
            yield return FlowFieldPlayScene.WaitSeconds(2f);
            int moved = 0;
            for (int i = 0; i < Agents; i++)
            {
                if (Vector3.Distance(root.GetChild(i).position, before[i]) > 0.5f)
                    moved++;
            }
            Assert.That(moved, Is.GreaterThan(Agents / 2), "Most agents should have moved along the field.");
            Assert.That(manager.IsFaulted, Is.False, manager.LastError);
        }
    }
}
