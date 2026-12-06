using System.Collections;
using Common.OptimizeTool.Samples;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace Common.OptimizeTool.Tests
{
    /// <summary>
    /// The sample scene as a user opens it: it starts in Play Mode without an error, every mode can be shown, and the
    /// panel buttons leave the keyboard to the sample's own shortcuts.
    /// </summary>
    [Category("Samples")]
    internal sealed class OptimizeToolSampleSceneTests
    {
        private const string ScenePath = "Assets/_OptimizeTool/Samples/Scenes/OptimizeToolSample.unity";

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            yield return OptimizeToolTestScene.ExitPlayMode();
            OptimizeToolTestScene.NewEmptyScene();
        }

        [UnityTest]
        public IEnumerator SceneStartsAndShowsEveryMode()
        {
            yield return Play();
            OptimizeToolOverviewController controller = Controller();

            for (int i = 0; i < OptimizeToolSampleModes.Count; i++)
            {
                controller.SelectFeature(i);
                Assert.That(controller.ActiveIndex, Is.EqualTo(i));
                Assert.That(controller.GetFeatureName(i), Is.EqualTo(OptimizeToolSampleModes.All[i].Name));
                Text active = FindText(controller, "Active Feature");
                Assert.That(active.text, Does.EndWith(OptimizeToolSampleModes.All[i].Name), "The panel names the shown mode.");
                yield return null;
            }

            Assert.That(controller.PhysicsDemo.State, Is.EqualTo(OptimizeToolPhysicsDemo.DemoState.Ready),
                "Showing PHYSICS prepares the saved take without an error: " + controller.PhysicsDemo.LastError);
            Assert.That(controller.PhysicsDemo.CanCompare, Is.True, "The repository ships a saved take to compare.");
        }

        [UnityTest]
        public IEnumerator ClickedButtonIsNotSelectedSoTheKeyboardDoesNotPressItAgain()
        {
            yield return Play();
            OptimizeToolOverviewController controller = Controller();
            Button[] buttons = controller.GetComponentsInChildren<Button>(true);
            // Five modes, BAKE VIEW, FOCUS CAMERA, RECORD, COMPARE and RESET.
            Assert.That(buttons.Length, Is.EqualTo(OptimizeToolSampleModes.Count + 5));
            Assert.That(EventSystem.current, Is.Not.Null);

            foreach (Button button in buttons)
            {
                bool shown = button.gameObject.activeInHierarchy;
                button.gameObject.SetActive(true);
                // A selected button receives Submit from Space and Enter, and the camera keys move the selection.
                var pointer = new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left };
                ExecuteEvents.Execute(button.gameObject, pointer, ExecuteEvents.pointerDownHandler);
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.Null, button.name + " was selected by a click.");
                ExecuteEvents.Execute(button.gameObject, pointer, ExecuteEvents.pointerUpHandler);
                button.gameObject.SetActive(shown);
            }
        }

        private static IEnumerator Play()
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            yield return OptimizeToolTestScene.EnterPlayMode();
            // Start builds the panel one frame after Awake.
            yield return null;
            yield return null;
        }

        private static OptimizeToolOverviewController Controller()
        {
            var controller = Object.FindFirstObjectByType<OptimizeToolOverviewController>();
            Assert.That(controller, Is.Not.Null, "The sample scene has no overview controller.");
            Assert.That(controller.IsInitialized && !controller.IsFaulted, Is.True);
            return controller;
        }

        private static Text FindText(Component root, string name)
        {
            foreach (Text text in root.GetComponentsInChildren<Text>(true))
                if (text.name == name) return text;
            Assert.Fail("The panel has no text named " + name);
            return null;
        }
    }
}
