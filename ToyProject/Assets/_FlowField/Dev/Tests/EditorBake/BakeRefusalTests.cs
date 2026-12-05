using System.Collections;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Common.FlowField.Editor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Common.FlowField.Tests
{
    /// <summary>
    /// E2: a bake refuses settings Init rejects (here a rotated Manager)
    /// before it writes anything, so the asset a working bake saved stays
    /// assigned and unchanged. Runs on a Temp copy of each sample scene.
    /// A bake also refuses, before it computes anything, a target its save
    /// could not write: a Manager in a scene that was never saved.
    /// </summary>
    [TestFixture, Category("EditorBake")]
    internal sealed class BakeRefusalTests
    {
        private const string RotatedReason = "FlowField Manager must use an unrotated transform with unit scale.";

        private readonly FlowFieldTestLog _log = new FlowFieldTestLog();

        [SetUp]
        public void Prepare()
        {
            FlowFieldBakeTestSupport.DeleteTempFolder();
            _log.Start();
            _log.Expect(FlowFieldBakeTestSupport.BakeFinishedPattern);
        }

        [TearDown]
        public void CleanUp()
        {
            FlowFieldBakeTestSupport.Clean();
            _log.StopAndAssertClean();
        }

        [UnityTest, Timeout(600000)]
        public IEnumerator SampleRotatedManagerKeepsTheAsset() => RotatedManagerKeepsTheAsset(FlowFieldPlayScene.SampleScene);

        [UnityTest, Timeout(600000)]
        public IEnumerator VolumeRotatedManagerKeepsTheAsset() => RotatedManagerKeepsTheAsset(FlowFieldPlayScene.VolumeScene);

        [Test]
        public void UnsavedSceneHasNoBakeTarget()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            FlowFieldManager manager = new GameObject("Unsaved Manager").AddComponent<FlowFieldManager>();

            Assert.That(FlowFieldBakeEditor.TryValidateBakeTarget(manager, out string reason), Is.False,
                "A Manager in a scene that was never saved has nowhere to bake to.");
            Assert.That(reason, Is.EqualTo(FlowFieldBakeAssetUtility.UnsavedSceneMessage));
        }

        // The Manager keeps settings that bake, but its scene has no path: the
        // bake is refused when it is scheduled, not after it ran and reached the save.
        [UnityTest, Timeout(600000)]
        public IEnumerator UnsavedSceneBakeDoesNotStart()
        {
            FlowFieldManager manager = FlowFieldBakeTestSupport.OpenBakeCopy(FlowFieldPlayScene.SampleScene);
            Assert.That(FlowFieldBakeEditor.TryValidateBakeTarget(manager, out string savedReason), Is.True, savedReason);
            Assert.That(FlowFieldBakeAssetUtility.IsSavedInScene(manager), Is.True);
            Assert.That(FlowFieldManagerEditor.OffersBake(manager, exceedsCellLimit: false, savedInScene: true), Is.True,
                "The Inspector offers Bake for a Manager saved in its scene.");

            // A Manager added to the saved scene can bake before the scene is
            // saved again: Unity gives it its id in the scene at once, so the
            // Inspector and the bake agree that it has a place to bake to.
            FlowFieldManager added = Object.Instantiate(manager.gameObject).GetComponent<FlowFieldManager>();
            Assert.That(FlowFieldBakeAssetUtility.IsSavedInScene(added), Is.True);
            Assert.That(FlowFieldBakeEditor.TryValidateBakeTarget(added, out string addedReason), Is.True, addedReason);
            Assert.That(FlowFieldManagerEditor.OffersBake(added, exceedsCellLimit: false,
                FlowFieldBakeAssetUtility.IsSavedInScene(added)), Is.True);
            Object.DestroyImmediate(added.gameObject);
            Scene unsaved = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            SceneManager.MoveGameObjectToScene(manager.transform.root.gameObject, unsaved);
            Assert.That(manager.TryValidateBakeSettings(out string settingsReason), Is.True, settingsReason);
            Assert.That(FlowFieldBakeAssetUtility.IsSavedInScene(manager), Is.False);
            Assert.That(FlowFieldManagerEditor.OffersBake(manager, exceedsCellLimit: false,
                FlowFieldBakeAssetUtility.IsSavedInScene(manager)), Is.False,
                "The Inspector's Bake button stays off while the scene has no path.");

            LogAssert.Expect(LogType.Exception, new Regex(Regex.Escape(
                "FlowField Bake did not start: " + FlowFieldBakeAssetUtility.UnsavedSceneMessage)));
            yield return FlowFieldBakeTestSupport.Bake(manager);

            Assert.That(FlowFieldBakeTestSupport.Assigned(manager) == null, Is.True, "The refused bake must assign no asset.");
        }

        // Cancel Bake, which the progress window's Cancel also runs, stops the
        // bake in progress and drops the queued one: neither writes an asset.
        [UnityTest, Timeout(600000)]
        public IEnumerator CancelStopsTheQueuedBakesToo()
        {
            FlowFieldManager first = FlowFieldBakeTestSupport.OpenBakeCopy(FlowFieldPlayScene.SampleScene);
            FlowFieldManager second = Object.Instantiate(first.gameObject).GetComponent<FlowFieldManager>();
            second.name = first.name + " Copy";
            Assert.That(EditorSceneManager.SaveScene(first.gameObject.scene), Is.True, "Could not save the scene copy.");

            FlowFieldBakeEditor.ScheduleBake(first);
            FlowFieldBakeEditor.ScheduleBake(second);
            // The first Manager's bake is under way and the second waits in
            // the queue: the cancel has a running bake to stop.
            FlowFieldBakeTestSupport.StartScheduledBake();
            FlowFieldBakeEditor.CancelBake();
            Assert.That(FlowFieldBakeEditor.IsBaking, Is.False, "Cancel must stop the queue.");
            // Whatever a cancelled bake left pending runs out without starting the next one.
            yield return FlowFieldBakeTestSupport.WaitForBake();
            for (int frame = 0; frame < 5; frame++)
                yield return null;

            Assert.That(FlowFieldBakeEditor.IsBaking, Is.False, "A queued bake started after the cancel.");
            Assert.That(FlowFieldBakeTestSupport.Assigned(first) == null, Is.True, "The cancelled bake assigned an asset.");
            Assert.That(FlowFieldBakeTestSupport.Assigned(second) == null, Is.True, "The queued bake assigned an asset.");
        }

        // The progress window's Cancel, pressed while the first Manager bakes:
        // that bake stops and the queued one never starts. The window is
        // replaced by one that reports Cancel the first time it is shown.
        [UnityTest, Timeout(600000)]
        public IEnumerator ProgressWindowCancelStopsTheQueuedBakesToo()
        {
            FlowFieldManager first = FlowFieldBakeTestSupport.OpenBakeCopy(FlowFieldPlayScene.SampleScene);
            FlowFieldManager second = Object.Instantiate(first.gameObject).GetComponent<FlowFieldManager>();
            second.name = first.name + " Copy";
            Assert.That(EditorSceneManager.SaveScene(first.gameObject.scene), Is.True, "Could not save the scene copy.");

            int shown = 0;
            System.Func<string, string, float, bool> window = FlowFieldBakeEditor.ShowProgress;
            FlowFieldBakeEditor.ShowProgress = (title, label, progress) => shown++ == 0;
            try
            {
                FlowFieldBakeTestSupport.ExpectFlowFieldLog(_log, LogType.Log, @"^\[FlowField\] Surface2D Bake: cancelled\.$");
                FlowFieldBakeEditor.ScheduleBake(first);
                FlowFieldBakeEditor.ScheduleBake(second);
                yield return FlowFieldBakeTestSupport.WaitForBake();
                for (int frame = 0; frame < 5; frame++)
                    yield return null;
            }
            finally
            {
                FlowFieldBakeEditor.ShowProgress = window;
            }

            Assert.That(shown, Is.GreaterThanOrEqualTo(1), "The bake never showed its progress window.");
            Assert.That(FlowFieldBakeEditor.IsBaking, Is.False, "A queued bake started after the Cancel.");
            Assert.That(FlowFieldBakeTestSupport.Assigned(first) == null, Is.True, "The cancelled bake assigned an asset.");
            Assert.That(FlowFieldBakeTestSupport.Assigned(second) == null, Is.True, "The queued bake assigned an asset.");
        }

        private static IEnumerator RotatedManagerKeepsTheAsset(string scene)
        {
            FlowFieldManager manager = FlowFieldBakeTestSupport.OpenBakeCopy(scene);
            yield return FlowFieldBakeTestSupport.Bake(manager);
            FlowFieldBakeAsset asset = FlowFieldBakeTestSupport.Assigned(manager);
            FlowFieldBakeTestSupport.AssertInTemp(asset, "working bake");
            string path = FlowFieldBakeTestSupport.PathOf(asset);
            int revision = asset.Revision;
            byte[] bytes = FlowFieldBakeTestSupport.FileBytes(asset);

            manager.transform.rotation = Quaternion.Euler(0f, 10f, 0f);
            Assert.That(manager.TryValidateConfig(out string initReason), Is.False, "Init must reject a rotated Manager.");
            Assert.That(initReason, Is.EqualTo(RotatedReason));
            LogAssert.Expect(LogType.Exception, new Regex(Regex.Escape("FlowField Bake did not start: " + RotatedReason)));
            yield return FlowFieldBakeTestSupport.Bake(manager);

            Assert.That(FlowFieldBakeTestSupport.Assigned(manager), Is.SameAs(asset), "The refused bake must keep the asset assigned.");
            Assert.That(FlowFieldBakeTestSupport.PathOf(asset), Is.EqualTo(path));
            Assert.That(asset.Revision, Is.EqualTo(revision), "The refused bake must not write the asset.");
            Assert.That(FlowFieldBakeTestSupport.FileBytes(asset), Is.EqualTo(bytes), "The refused bake changed the asset file.");
        }
    }
}
