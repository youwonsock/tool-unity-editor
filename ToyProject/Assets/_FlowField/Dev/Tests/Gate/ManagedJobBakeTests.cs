using System;
using NUnit.Framework;
using Unity.Burst;
using Unity.Jobs;
using Unity.Jobs.LowLevel.Unsafe;
using UnityEditor.SceneManagement;

namespace Common.FlowField.Tests
{
    /// <summary>
    /// The Editor bake of each sample scene with every job run as managed
    /// code, as the Editor runs a job before Burst has compiled it or while
    /// Burst is off, still gives exactly the committed Bake Asset, which
    /// Burst computed. A job whose float arithmetic Mono rounds otherwise
    /// than Burst (see FlowFieldSurfaceJobMath) fails here. A probe job shows
    /// that jobs ran as Burst code before the switch and as managed code after
    /// it. The switch is the job system's own, which Burst's saved Editor
    /// options do not record.
    /// </summary>
    [TestFixture, Category("Gate"), Category(FlowFieldTestCategories.Fast)]
    internal sealed class ManagedJobBakeTests
    {
        private static bool s_probeRanManaged;

        [TearDown]
        public void CloseScene() => EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        [Test]
        public void SampleSurfaceBake() => AsManagedCode(() => BakeExportTests.Check(FlowFieldPlayScene.SampleScene));

        [Test]
        public void VolumeBake() => AsManagedCode(() => BakeExportTests.Check(FlowFieldPlayScene.VolumeScene));

        // The switch goes back in finally: a TearDown does not run after a
        // failed SetUp, and a switch left off would run every later test's
        // jobs as managed code.
        private static void AsManagedCode(Action check)
        {
            bool jobCompilerEnabled = JobsUtility.JobCompilerEnabled;
            if (jobCompilerEnabled && BurstCompiler.IsEnabled)
                Assert.That(ProbeRanManaged(), Is.False, "The probe job did not run as Burst code before the switch.");
            try
            {
                JobsUtility.JobCompilerEnabled = false;
                Assert.That(ProbeRanManaged(), Is.True, "The probe job still ran as Burst code after the switch.");
                check();
            }
            finally
            {
                JobsUtility.JobCompilerEnabled = jobCompilerEnabled;
            }
        }

        private static bool ProbeRanManaged()
        {
            s_probeRanManaged = false;
            new ProbeJob().Run();
            return s_probeRanManaged;
        }

        // Compiled before its first run, so a Burst run is not left to chance.
        [BurstCompile(CompileSynchronously = true)]
        private struct ProbeJob : IJob
        {
            public void Execute() => MarkManaged();

            // Burst leaves this call out.
            [BurstDiscard]
            private static void MarkManaged() => s_probeRanManaged = true;
        }
    }
}
