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
            Scene unsaved = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            SceneManager.MoveGameObjectToScene(manager.transform.root.gameObject, unsaved);
            Assert.That(manager.TryValidateBakeSettings(out string settingsReason), Is.True, settingsReason);

            LogAssert.Expect(LogType.Exception, new Regex(Regex.Escape(
                "FlowField Bake did not start: " + FlowFieldBakeAssetUtility.UnsavedSceneMessage)));
            yield return FlowFieldBakeTestSupport.Bake(manager);

            Assert.That(FlowFieldBakeTestSupport.Assigned(manager) == null, Is.True, "The refused bake must assign no asset.");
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
