using Common.OptimizeTool.PhysicsRecording;
using Common.OptimizeTool.PhysicsRecording.Editor;
using NUnit.Framework;
using UnityEditorInternal;
using UnityEngine;

namespace Common.OptimizeTool.Tests
{
    /// <summary>What a saved playback object may contain, and the stripping that gets a recorded copy there.</summary>
    [Category("Physics")]
    internal sealed class PhysicsPlaybackPolicyTests
    {
        private readonly System.Collections.Generic.List<AnimationClip> _clips = new System.Collections.Generic.List<AnimationClip>();

        [SetUp]
        public void SetUp() => OptimizeToolTestScene.NewEmptyScene();

        [TearDown]
        public void TearDown()
        {
            foreach (AnimationClip clip in _clips) Object.DestroyImmediate(clip);
            _clips.Clear();
        }

        [Test]
        public void StripRemovesSimulationAndScriptsInDependencyOrder()
        {
            var root = new GameObject("Copy");
            var body = root.AddComponent<Rigidbody>();
            root.AddComponent<BoxCollider>();
            MoveAbove(root.AddComponent<BodyDrivenScript>(), body);
            GameObject jointed = OptimizeToolTestScene.Cube("Jointed", Vector3.up, root.transform);
            var jointedBody = jointed.AddComponent<Rigidbody>();
            MoveAbove(jointed.AddComponent<FixedJoint>(), jointedBody);
            var particles = new GameObject("Particles").AddComponent<ParticleSystem>();
            particles.transform.SetParent(root.transform, false);
            ParticleSystem.CollisionModule collision = particles.collision;
            collision.enabled = true;

            PhysicsPlaybackStripper.Strip(root);

            Assert.That(root.GetComponentsInChildren<Rigidbody>(true), Is.Empty);
            Assert.That(root.GetComponentsInChildren<Collider>(true), Is.Empty);
            Assert.That(root.GetComponentsInChildren<Joint>(true), Is.Empty);
            Assert.That(root.GetComponentsInChildren<MonoBehaviour>(true), Is.Empty);
            Assert.That(jointed.GetComponent<MeshRenderer>(), Is.Not.Null, "Rendering stays.");
            Assert.That(particles.collision.enabled, Is.False);

            AttachLegacyAnimation(root);
            Assert.DoesNotThrow(() => PhysicsPlaybackPolicy.Validate(root));
        }

        [Test]
        public void PlaybackWithAColliderOrWithoutItsAnimationIsRejected()
        {
            var root = new GameObject("Playback");
            Assert.That(() => PhysicsPlaybackPolicy.Validate(root), Throws.InvalidOperationException, "No Animation.");

            AttachLegacyAnimation(root);
            OptimizeToolTestScene.Cube("Left Collider", Vector3.zero, root.transform);
            Assert.That(() => PhysicsPlaybackPolicy.Validate(root), Throws.InvalidOperationException.With.Message.Contains("physics"));
        }

        /// <summary>
        /// Puts <paramref name="dependent"/> above the component it requires. The stripper walks components from the
        /// bottom, so only its dependency check can then remove them in a valid order.
        /// </summary>
        private static void MoveAbove(Component dependent, Component required)
        {
            while (System.Array.IndexOf(dependent.GetComponents<Component>(), dependent)
                > System.Array.IndexOf(dependent.GetComponents<Component>(), required))
                Assert.That(ComponentUtility.MoveComponentUp(dependent), Is.True, "Cannot reorder the test components.");
        }

        private void AttachLegacyAnimation(GameObject root)
        {
            var clip = new AnimationClip { legacy = true };
            _clips.Add(clip);
            clip.SetCurve("", typeof(Transform), "localPosition.x", AnimationCurve.Linear(0f, 0f, 1f, 1f));
            var animation = root.AddComponent<Animation>();
            animation.AddClip(clip, "Take");
            animation.clip = clip;
        }
    }
}
