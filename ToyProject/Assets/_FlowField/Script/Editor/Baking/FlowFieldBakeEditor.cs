using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Common.FlowField.Editor
{
    /// <summary>
    /// Editor adapter for the shared build session. It owns only queueing,
    /// Undo and AssetDatabase side effects; surface, obstacle and BFS logic is
    /// the same code used by runtime sessions.
    /// </summary>
    internal static class FlowFieldBakeEditor
    {
        private static bool _isBaking;
        private static bool _asyncPending;
        private static bool _processingQueue;
        private static int _callbackGeneration;
        private static readonly Queue<int> BakeQueue = new Queue<int>();
        private static Action _cancel;
        private static string _progressLabel = string.Empty;

        /// <summary>
        /// Shows the bake's progress window (title, label, progress) and
        /// returns true once the user has pressed its Cancel. The Editor-only
        /// tests replace it to press Cancel without a window.
        /// </summary>
        internal static Func<string, string, float, bool> ShowProgress = EditorUtility.DisplayCancelableProgressBar;

        // Bakes and Clear Bake change Assets and the scene, so they run in Edit Mode only.
        private static bool RefuseInPlayMode(UnityEngine.Object context)
        {
            if (!EditorApplication.isPlayingOrWillChangePlaymode)
                return false;
            Debug.LogWarning("[FlowField] Bake and Clear Bake run in Edit Mode only.", context);
            return true;
        }

        public static bool IsBaking => _isBaking;
        public static string ProgressLabel => _progressLabel;

        /// <summary>
        /// Cancels the active bake at the next safe callback/readback
        /// boundary. The generation is invalidated before cleanup so a late
        /// callback cannot write an Asset after the user cancels. Leaving Edit
        /// Mode, an assembly reload and quitting cancel it too
        /// (<see cref="FlowFieldEditorLifecycle"/>); the existing Asset stays.
        /// </summary>
        public static void CancelBake()
        {
            if (_isBaking || _asyncPending)
                StopBaking();
        }

        // Drops every queued and running bake. The generation moves and the
        // queue empties first, so the stopped run's callbacks log nothing and
        // find no next bake to start.
        private static void StopBaking()
        {
            unchecked { _callbackGeneration++; }
            BakeQueue.Clear();
            _cancel?.Invoke();
            _cancel = null;
            _asyncPending = false;
            _isBaking = false;
            _processingQueue = false;
            _progressLabel = string.Empty;
            EditorUtility.ClearProgressBar();
        }

        [MenuItem("Tools/FlowField/Bake All Managers In Open Scenes")]
        private static void BakeAllManagersInOpenScenes()
        {
            if (RefuseInPlayMode(null))
                return;
            if (_isBaking)
                throw new InvalidOperationException("A FlowField bake is already in progress.");
            FlowFieldManager[] managers = Resources.FindObjectsOfTypeAll<FlowFieldManager>();
            for (int i = 0; i < managers.Length; i++)
            {
                FlowFieldManager manager = managers[i];
                if (manager != null && !EditorUtility.IsPersistent(manager)
                    && manager.gameObject.scene.IsValid()
                    && !string.IsNullOrEmpty(manager.gameObject.scene.path)
                    && FlowFieldBakeModes.UsesBakeAsset(manager.BakeMode))
                    BakeQueue.Enqueue(manager.GetInstanceID());
            }
            _isBaking = true;
            EditorApplication.delayCall += ProcessQueue;
        }

        public static void ScheduleBake(FlowFieldManager manager)
        {
            if (manager == null)
                throw new ArgumentNullException(nameof(manager));
            if (RefuseInPlayMode(manager))
                return;
            if (!FlowFieldBakeModes.UsesBakeAsset(manager.BakeMode))
            {
                Debug.Log("[FlowField] RuntimeDynamic saves no Bake Asset; the runtime session builds the field.", manager);
                return;
            }
            if (_isBaking)
            {
                // A Manager already waiting in the queue is not queued twice.
                int instanceId = manager.GetInstanceID();
                if (!BakeQueue.Contains(instanceId))
                    BakeQueue.Enqueue(instanceId);
                return;
            }
            BakeQueue.Enqueue(manager.GetInstanceID());
            _isBaking = true;
            EditorApplication.delayCall += ProcessQueue;
        }

        private static void ProcessQueue()
        {
            if (_processingQueue || _asyncPending)
                return;
            _processingQueue = true;
            if (BakeQueue.Count == 0)
            {
                _isBaking = false;
                _processingQueue = false;
                return;
            }

            int id = BakeQueue.Dequeue();
            FlowFieldManager manager = EditorUtility.InstanceIDToObject(id) as FlowFieldManager;
            _progressLabel = manager == null
                ? "Resolving FlowField manager"
                : $"Baking {manager.name}";
            EditorUtility.DisplayProgressBar("FlowField Bake", _progressLabel, 0f);
            try
            {
                if (manager == null)
                    throw new InvalidOperationException("The scheduled FlowField manager no longer exists.");
                BakeAndAssign(manager);
            }
            catch (OperationCanceledException)
            {
                Debug.Log("[FlowField] The bake was cancelled.");
            }
            catch (Exception exception)
            {
                Debug.LogException(exception, manager);
            }
            _processingQueue = false;
            if (!_asyncPending)
            {
                ScheduleNextOrStop();
            }
        }

        private static void ScheduleNextOrStop()
        {
            if (BakeQueue.Count > 0)
            {
                _isBaking = true;
                EditorApplication.delayCall += ProcessQueue;
            }
            else
            {
                _isBaking = false;
                _progressLabel = string.Empty;
                EditorUtility.ClearProgressBar();
            }
        }

        public static void BakeAndAssign(FlowFieldManager manager)
        {
            if (manager == null)
                throw new ArgumentNullException(nameof(manager));
            if (Application.isPlaying)
                throw new InvalidOperationException("FlowField Bake is unavailable while the Editor is in Play Mode.");
            if (!FlowFieldBakeModes.UsesBakeAsset(manager.BakeMode))
                return;
            // Init loads what the bake writes, so settings Init rejects never
            // replace a working asset.
            if (!manager.TryValidateBakeSettings(out string reason))
                throw new InvalidOperationException($"FlowField Bake did not start: {reason}");
            // Where the save would refuse to write, the bake does not run first.
            if (!TryValidateBakeTarget(manager, out reason))
                throw new InvalidOperationException($"FlowField Bake did not start: {reason}");

            if (manager.SpaceMode == FlowFieldSpaceMode.Volume3D)
            {
                BakeVolumeAndAssign(manager);
                return;
            }

            FlowFieldSurfaceSignature signature = manager.CreateSurfaceSignature();
            int inputGeneration = FlowFieldBakeService.CaptureInputGeneration(manager);
            var groundScan = new FlowFieldSurfaceGroundScan(
                signature.Surface,
                ReportSurfaceProgress);
            FlowFieldSurfaceBuilder builder = null;
            var run = new BakeRun(
                manager,
                SurfaceTarget.Label,
                () => IsCurrentInput(manager, inputGeneration),
                session => session.Pump(),
                session => SaveSurfaceBake(manager, signature, builder),
                groundScan.Cancel);
            // The ground scan runs first; the session starts on its result.
            run.Prepare = () => StepSurfaceGroundScan(run, manager, signature, groundScan, started => builder = started);
            run.Start("Baking Surface");
        }

        // One editor frame of the ground scan. True once the session has started.
        private static bool StepSurfaceGroundScan(
            BakeRun run,
            FlowFieldManager manager,
            FlowFieldSurfaceSignature signature,
            FlowFieldSurfaceGroundScan groundScan,
            Action<FlowFieldSurfaceBuilder> started)
        {
            groundScan.Step(2.0);
            _progressLabel = $"Baking Surface {groundScan.Progress:P0}";
            if (ShowProgress(
                    "FlowField Bake",
                    _progressLabel,
                    groundScan.Progress))
            {
                groundScan.Cancel();
            }
            if (!groundScan.IsComplete)
                return false;
            if (groundScan.Status == FlowFieldSurfaceGroundScanStatus.Cancelled)
                throw new OperationCanceledException();
            if (!groundScan.IsValid)
                throw new InvalidOperationException(groundScan.Error, groundScan.Failure);

            // The inputs are those the bake started with: a change stops it first.
            FlowFieldSession session = FlowFieldBakeService.CreateSurfaceBakeSession(
                manager, in signature, groundScan.Result, out FlowFieldSurfaceBuilder builder);
            started(builder);
            run.Attach(session);
            session.Pump();
            return true;
        }

        private static void BakeVolumeAndAssign(FlowFieldManager manager)
        {
            FlowFieldSession session = FlowFieldBakeService.CreateVolumeBakeSession(manager, out FlowFieldVolumeBuilder builder);
            int inputGeneration = FlowFieldBakeService.CaptureInputGeneration(manager);
            var run = new BakeRun(
                manager,
                VolumeTarget.Label,
                () => IsCurrentInput(manager, inputGeneration),
                current =>
                {
                    if (!ReportVolumeProgress(builder.BuildProgress))
                        throw new OperationCanceledException();
                    current.Pump(2.0);
                },
                current => SaveVolumeBake(manager, builder),
                null);
            run.Attach(session);
            run.Start(null);
        }

        /// <summary>
        /// One asynchronous bake of one Manager, the same in both modes: it pumps
        /// from the editor update loop, drops the bake when a newer bake or the
        /// user cancels it or its input changes, and saves on the published field.
        /// </summary>
        private sealed class BakeRun
        {
            private readonly FlowFieldManager _manager;
            private readonly string _name;
            private readonly int _generation = _callbackGeneration;
            private readonly Func<bool> _inputIsCurrent;
            private readonly Action<FlowFieldSession> _pump;
            private readonly Action<FlowFieldSession> _save;
            private readonly Action _disposeExtra;
            private FlowFieldSession _session;
            private bool _cleaned;

            // Runs each frame before the session exists; true once it started it.
            internal Func<bool> Prepare;

            internal BakeRun(
                FlowFieldManager manager,
                string name,
                Func<bool> inputIsCurrent,
                Action<FlowFieldSession> pump,
                Action<FlowFieldSession> save,
                Action disposeExtra)
            {
                _manager = manager;
                _name = name;
                _inputIsCurrent = inputIsCurrent;
                _pump = pump;
                _save = save;
                _disposeExtra = disposeExtra;
            }

            /// <summary>Takes the session before it starts, so a build that completes at once is seen.</summary>
            internal void Attach(FlowFieldSession session)
            {
                _session = session;
                session.FieldCommitted += Complete;
                session.Failed += Failed;
            }

            internal void Start(string initialLabel)
            {
                _cancel = Stop;
                _asyncPending = true;
                EditorApplication.update += Pump;
                if (initialLabel != null)
                    EditorUtility.DisplayProgressBar("FlowField Bake", initialLabel, 0f);
            }

            internal void Stop()
            {
                if (_cleaned)
                    return;
                _cleaned = true;
                EditorApplication.update -= Pump;
                _cancel = null;
                _asyncPending = false;
                if (_session != null)
                {
                    _session.FieldCommitted -= Complete;
                    _session.Failed -= Failed;
                    _session.Dispose();
                }
                _disposeExtra?.Invoke();
                EditorUtility.ClearProgressBar();
                _progressLabel = string.Empty;
                if (!_processingQueue)
                    ScheduleNextOrStop();
            }

            private bool IsStale()
            {
                if (_generation != _callbackGeneration)
                    return true;
                if (_inputIsCurrent())
                    return false;
                Debug.LogWarning($"[FlowField] {_name}: the inputs changed, so the existing asset was kept.", _manager);
                return true;
            }

            private void Pump()
            {
                if (_cleaned)
                    return;
                try
                {
                    if (IsStale())
                    {
                        Stop();
                        return;
                    }
                    if (_session == null)
                    {
                        Prepare();
                        return;
                    }
                    _pump(_session);
                    if (!_cleaned && _session.IsFaulted)
                        Failed(_session.Fault ?? new InvalidOperationException($"{_name} failed."));
                }
                catch (OperationCanceledException)
                {
                    // Cancel in the progress window means what the Inspector's
                    // Cancel Bake means: this bake and every queued one stop.
                    Debug.Log($"[FlowField] {_name}: cancelled.");
                    CancelBake();
                }
                catch (Exception exception)
                {
                    Failed(exception);
                }
            }

            private void Complete()
            {
                try
                {
                    if (!IsStale())
                        _save(_session);
                }
                finally
                {
                    Stop();
                }
            }

            private void Failed(Exception exception)
            {
                try
                {
                    if (_generation == _callbackGeneration)
                        Debug.LogError($"[FlowField] {_name} failed: {exception?.Message}", _manager);
                }
                finally
                {
                    Stop();
                }
            }
        }

        // What differs between the two modes' bake assets when one is saved or cleared.
        private sealed class BakeTarget
        {
            internal readonly string Snapshot;
            internal readonly string ModeName;
            internal readonly string Label;
            // The stable file name ends with it: <...>_<FileSuffix>.asset.
            internal readonly string FileSuffix;
            internal readonly string PropertyPath;
            internal readonly Type AssetType;
            internal readonly Func<FlowFieldManagerConfig, UnityEngine.Object> Assigned;

            internal BakeTarget(
                string snapshot,
                string modeName,
                string label,
                string fileSuffix,
                string propertyPath,
                Type assetType,
                Func<FlowFieldManagerConfig, UnityEngine.Object> assigned)
            {
                Snapshot = snapshot;
                ModeName = modeName;
                Label = label;
                FileSuffix = fileSuffix;
                PropertyPath = propertyPath;
                AssetType = assetType;
                Assigned = assigned;
            }

            internal static BakeTarget For(FlowFieldSpaceMode mode)
                => mode == FlowFieldSpaceMode.Volume3D ? VolumeTarget : SurfaceTarget;
        }

        private static readonly BakeTarget SurfaceTarget = new BakeTarget(
            "Surface",
            "Surface2D",
            "Surface2D Bake",
            "SurfaceBake",
            FlowFieldManager.PropertyNames.SurfaceBakeData,
            typeof(FlowFieldSurfaceBakeData),
            config => config.BakeAssets.Surface);

        private static readonly BakeTarget VolumeTarget = new BakeTarget(
            "Volume",
            "Volume3D",
            "Volume3D Bake",
            "VolumeBake",
            FlowFieldManager.PropertyNames.VolumeBakeData,
            typeof(FlowFieldVolumeBakeData),
            config => config.BakeAssets.Volume);

        /// <summary>
        /// Whether the Manager's bake could save where it would write: see
        /// <see cref="FlowFieldBakeAssetUtility.TryValidateTarget"/>.
        /// </summary>
        internal static bool TryValidateBakeTarget(FlowFieldManager manager, out string reason)
        {
            BakeTarget target = BakeTarget.For(manager.SpaceMode);
            return FlowFieldBakeAssetUtility.TryValidateTarget(
                manager,
                target.Assigned(manager.CaptureConfig()) as FlowFieldBakeAsset,
                target.FileSuffix,
                target.ModeName,
                target.AssetType,
                out reason);
        }

        private static void SaveSurfaceBake(
            FlowFieldManager manager,
            FlowFieldSurfaceSignature signature,
            FlowFieldSurfaceBuilder builder)
            => SaveBakeAsset<FlowFieldSurfaceBakeData>(
                manager,
                SurfaceTarget,
                () =>
                {
                    if (!builder.TryExportBakeData(out FlowFieldSurfaceData committedSurface, out FlowFieldSurfaceWorkspace workspace))
                        throw new InvalidOperationException("Surface2D Bake produced no committed field.");
                    if (manager.CaptureConfig().HasGoal && (!workspace.HasActiveGoal || workspace.ResolvedGoalIndex < 0))
                        throw new InvalidOperationException(
                            "Cannot bake a Surface2D Goal without a walkable resolved Goal cell.");
                    return asset =>
                    {
                        bool hasGoal = workspace.HasActiveGoal && workspace.ResolvedGoalIndex >= 0;
                        FlowFieldSurfaceGoalResolution goal = manager.ResolveConfiguredGoal(signature.Surface.Grid);
                        asset.Apply(signature, committedSurface, hasGoal, goal.RequestedWorld,
                            goal.InfluenceRadius, hasGoal ? workspace.ResolvedGoalIndex : -1, workspace);
                    };
                });

        private static void SaveVolumeBake(FlowFieldManager manager, FlowFieldVolumeBuilder builder)
            => SaveBakeAsset<FlowFieldVolumeBakeData>(
                manager,
                VolumeTarget,
                () =>
                {
                    if (!builder.TryExportBakeData(out FlowFieldVolumeBakePayload payload))
                        throw new InvalidOperationException("Volume3D Bake produced no committed field.");
                    return asset => asset.Apply(in payload);
                });

        /// <summary>
        /// Writes a bake into this Manager's asset as one Undo step and assigns it.
        /// An assigned asset another Manager baked stays as it is: this Manager
        /// bakes into its own asset instead. A failure reverts that step and
        /// removes an asset it created.
        /// </summary>
        private static void SaveBakeAsset<TAsset>(
            FlowFieldManager manager,
            BakeTarget target,
            Func<Action<TAsset>> export)
            where TAsset : FlowFieldBakeAsset
        {
            int undoGroup = -1;
            string assetPath = null;
            string createdFolder = null;
            bool createdAsset = false;
            try
            {
                // Read the published field before any asset changes.
                Action<TAsset> apply = export();
                string ownerId = FlowFieldBakeAssetUtility.OwnerId(manager);
                var assigned = target.Assigned(manager.CaptureConfig()) as FlowFieldBakeAsset;
                assetPath = FlowFieldBakeAssetUtility.ResolveAssetPath(manager, assigned, ownerId, target.FileSuffix);
                string assignedPath = assigned != null ? AssetDatabase.GetAssetPath(assigned) : null;
                bool redirected = !string.IsNullOrEmpty(assignedPath) && assignedPath != assetPath;
                createdFolder = FlowFieldBakeAssetUtility.CreateBakeFolder(assetPath);
                // A failed bake reverts down to this group, so it must hold nothing older.
                Undo.IncrementCurrentGroup();
                undoGroup = Undo.GetCurrentGroup();
                Undo.SetCurrentGroupName($"Bake FlowField {target.Snapshot} Snapshot");
                TAsset asset = AssetDatabase.LoadAssetAtPath<TAsset>(assetPath);
                FlowFieldBakeAssetUtility.ValidateTargetOwnership(
                    asset,
                    AssetDatabase.LoadMainAssetAtPath(assetPath),
                    assetPath,
                    target.ModeName,
                    ownerId);
                if (asset == null)
                {
                    asset = ScriptableObject.CreateInstance<TAsset>();
                    createdAsset = true;
                    asset.name = Path.GetFileNameWithoutExtension(assetPath);
                    AssetDatabase.CreateAsset(asset, assetPath);
                    Undo.RegisterCreatedObjectUndo(asset, $"Create FlowField {target.Snapshot} Snapshot");
                }
                Undo.RecordObject(asset, $"Bake FlowField {target.Snapshot} Snapshot");
                apply(asset);
                asset.SetOwner(ownerId);
                // Apply writes the fields directly, and Undo marks the asset
                // dirty only when it flushes the record, after the save below.
                EditorUtility.SetDirty(asset);
                Undo.RecordObject(manager, $"Assign FlowField {target.Snapshot} Snapshot");
                // A changed reference is a SerializedObject write, which marks
                // the Manager dirty; the scene needs its own mark.
                manager.AssignBakeAsset(target.PropertyPath, asset);
                FlowFieldEditorPreview.Invalidate(manager);
                if (manager.gameObject.scene.IsValid())
                    EditorSceneManager.MarkSceneDirty(manager.gameObject.scene);
                FlowFieldBakeAssetUtility.Save(asset);
                Undo.CollapseUndoOperations(undoGroup);
                if (redirected)
                    Debug.Log(
                        $"[FlowField] {target.Label}: '{assignedPath}' was not baked by this Manager, "
                        + $"so this Manager now bakes into '{assetPath}'.",
                        manager);
                Debug.Log($"[FlowField] {target.Label} finished: {assetPath}", manager);
            }
            catch (Exception exception)
            {
                if (undoGroup >= 0)
                {
                    try { Undo.RevertAllDownToGroup(undoGroup); }
                    catch (Exception undoException) { Debug.LogException(undoException, manager); }
                }
                // Cleanup must not hide the bake's own error.
                try
                {
                    // The Undo revert above destroys the created object but
                    // leaves its asset, so ask the AssetDatabase, not the object.
                    if (createdAsset && FlowFieldBakeAssetUtility.AssetExists(assetPath))
                        AssetDatabase.DeleteAsset(assetPath);
                    FlowFieldBakeAssetUtility.DeleteFolderIfEmpty(createdFolder);
                }
                catch (Exception cleanupException) { Debug.LogException(cleanupException, manager); }
                Debug.LogException(exception, manager);
            }
        }

        private static bool ReportSurfaceProgress(int row, int rowCount)
        {
            _progressLabel = $"Baking Surface row {row + 1}/{rowCount}";
            float progress = rowCount <= 0 ? 0f : (float)row / rowCount;
            return !ShowProgress(
                "FlowField Bake",
                _progressLabel,
                progress);
        }

        private static bool ReportVolumeProgress(float progress)
        {
            progress = Mathf.Clamp01(progress);
            _progressLabel = $"Baking Volume3D {progress:P0}";
            return !ShowProgress(
                "FlowField Bake",
                _progressLabel,
                progress);
        }

        // The bake goes on only with the inputs it started with. The generation
        // advances whenever they differ from the previous call, and the bake
        // asks every frame.
        private static bool IsCurrentInput(FlowFieldManager manager, int inputGeneration)
            => manager != null && FlowFieldBakeService.CaptureInputGeneration(manager) == inputGeneration;

        internal static bool HasBakeAsset(FlowFieldManager manager)
            => manager != null && BakeTarget.For(manager.SpaceMode).Assigned(manager.CaptureConfig()) != null;

        public static void ClearReference(FlowFieldManager manager)
        {
            if (!HasBakeAsset(manager) || RefuseInPlayMode(manager))
                return;
            BakeTarget target = BakeTarget.For(manager.SpaceMode);
            Undo.RecordObject(manager, $"Clear FlowField {target.Snapshot} Bake Reference");
            manager.AssignBakeAsset(target.PropertyPath, null);
            FlowFieldEditorPreview.Invalidate(manager);
            if (manager.gameObject.scene.IsValid())
                EditorSceneManager.MarkSceneDirty(manager.gameObject.scene);
        }
    }
}
