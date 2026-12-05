using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using static Common.FlowField.Tests.FlowFieldEditSessions;

namespace Common.FlowField.Tests
{
    /// <summary>
    /// A seeded storm of Goal moves, region notices, rebuilds and a Modifier
    /// that registers, changes and unregisters, on a Volume3D session the test
    /// pumps itself in Edit Mode. With no Modifier the final field shares the
    /// base arrays, and a Modifier recompose builds over the published base,
    /// so the storm passes between both kinds of field again and again while
    /// builds are cut off midway. After it, with one fixed Goal and the
    /// Modifier registered or not by the seed, the field must equal a fresh
    /// session's.
    /// </summary>
    [TestFixture, Category("Modifiers"), Category(FlowFieldTestCategories.Fast)]
    internal sealed class ModifierStormTests
    {
        private const int Steps = 30;
        private const string ProbeName = "FlowFieldTestModifierStorm";

        private readonly FlowFieldTestLog _log = new FlowFieldTestLog();

        [SetUp]
        public void StartLog() => _log.Start();

        [TearDown]
        public void CloseScene()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            _log.StopAndAssertClean();
        }

        [TestCase(FlowFieldBakeMode.RuntimeDynamic, 1)]
        [TestCase(FlowFieldBakeMode.RuntimeDynamic, 2)]
        [TestCase(FlowFieldBakeMode.RuntimeDynamic, 3)]
        [TestCase(FlowFieldBakeMode.RuntimeDynamic, 4)]
        [TestCase(FlowFieldBakeMode.BakedBase, 1)]
        [TestCase(FlowFieldBakeMode.BakedBase, 2)]
        public void VolumeStorm(FlowFieldBakeMode bakeMode, int seed)
        {
            EditorSceneManager.OpenScene(FlowFieldPlayScene.VolumeScene, OpenSceneMode.Single);
            FlowFieldManager manager = Object.FindObjectsByType<FlowFieldManager>(FindObjectsSortMode.None)[0];
            FlowFieldManagerConfig settings = manager.CaptureConfig(bakeMode);
            FlowFieldSession session = Create(settings.SpaceMode);
            FlowFieldSession fresh = null;
            try
            {
                Start(session, bakeMode, WithGoal(manager, settings, null));
                Settle(session, Where(seed, -1));
                Assert.That(session.TryGetFieldInfo(out FlowFieldFieldInfo info), Is.True, Where(seed, -1));
                Bounds bounds = info.WorldBounds;
                FlowFieldProbeModifier probe = FlowFieldModifierScenarios.CreateProbe(
                    ProbeName, bounds.center, bounds.size * 0.4f);

                var random = new System.Random(seed);
                bool registered = false;
                int interrupted = 0;
                for (int step = 0; step < Steps; step++)
                {
                    registered = RunStep(session, manager, settings, probe, registered, bounds, random);
                    session.Pump(FlowFieldTestBudget.AfterChecks(random.Next(0, 8)), waitForWorker: true);
                    Assert.That(session.IsFaulted, Is.False, Where(seed, step) + " faulted: " + session.LastError);
                    if (session.HasActiveBuild)
                        interrupted++;
                }
                Assert.That(interrupted, Is.GreaterThan(0), Where(seed, Steps) + " no step left a build running.");

                bool endRegistered = seed % 2 == 1;
                if (endRegistered != registered)
                {
                    bool changed = endRegistered ? session.RegisterModifierCommand(probe) : session.UnregisterModifierCommand(probe);
                    Assert.That(changed, Is.True, Where(seed, Steps) + " the probe did not change.");
                }
                Vector3 goal = StormTests.FinalGoal(bounds);
                FlowFieldManagerConfig final = WithGoal(manager, settings, goal);
                session.SubmitConfig(in final, FlowFieldConfigChange.Goal);
                Settle(session, Where(seed, Steps));
                string afterStorm = Hash(Published(session));
                FlowFieldFieldChecks.AssertInvariants(Published(session));

                fresh = CreateSettled(manager, in settings, goal,
                    modifiers: endRegistered ? new IFlowFieldVectorModifier[] { probe } : null);
                Assert.That(afterStorm, Is.EqualTo(Hash(Published(fresh))), Where(seed, Steps) + " the storm left a trace.");
            }
            finally
            {
                session.Dispose();
                fresh?.Dispose();
            }
        }

        // Goals, a region notice, the probe registering, changing and
        // unregistering, a rebuild and no Goal. Returns whether the probe is
        // registered now.
        private static bool RunStep(
            FlowFieldSession session,
            FlowFieldManager manager,
            in FlowFieldManagerConfig settings,
            FlowFieldProbeModifier probe,
            bool registered,
            Bounds bounds,
            System.Random random)
        {
            switch (random.Next(7))
            {
                case 0:
                    SubmitGoal(session, manager, settings, StormTests.Pick(bounds, random));
                    return registered;
                case 1:
                    session.NotifyObstacleRegionDirtyCommand(new Bounds(StormTests.Pick(bounds, random), new Vector3(4f, 4f, 4f)));
                    return registered;
                case 2:
                case 3:
                    if (registered)
                        Assert.That(session.UnregisterModifierCommand(probe), Is.True);
                    else
                        Assert.That(session.RegisterModifierCommand(probe), Is.True);
                    return !registered;
                case 4:
                    if (registered)
                        session.NotifyModifierChangedCommand(probe, FlowFieldModifierChange.Value);
                    return registered;
                case 5:
                    session.SubmitConfig(WithGoal(manager, settings, StormTests.Pick(bounds, random)), FlowFieldConfigChange.Rebuild);
                    return registered;
                default:
                    SubmitGoal(session, manager, settings, null);
                    return registered;
            }
        }

        private static void SubmitGoal(FlowFieldSession session, FlowFieldManager manager, in FlowFieldManagerConfig settings, Vector3? goal)
        {
            FlowFieldManagerConfig config = WithGoal(manager, settings, goal);
            session.SubmitConfig(in config, FlowFieldConfigChange.Goal);
        }

        private static string Where(int seed, int step) => $"seed {seed}, step {step}:";
    }
}
