using System;
using UnityEngine;

namespace Common.TransformPath
{
    /// <summary>
    /// Moves its Transform along a path. Playback, events and their effects run
    /// in <see cref="PathPlayback"/>; this component applies the result and
    /// turns the CharacterController off while it moves.
    /// Callbacks run after the command, or this follower's part of the frame,
    /// that raised them has finished.
    /// </summary>
    public sealed class PathFollower : PathRuntimeBehaviour
    {
        [Header("Play On Start")]
        [Tooltip("Plays the provider below with its own movement when this component starts. "
            + "Skipped when a PathQueueMember on this object has a manager.")]
        [SerializeField] private bool _playOnStart;
        [Tooltip("A PathData, MultiPathData or PathShapeProvider.")]
        [SerializeField] private PathProviderBehaviour _playOnStartProvider;
        [SerializeField] private bool _playOnStartLoop;

        [Header("Events")]
        [Tooltip("An IPathEventReceiver that hears the name of every event this follower reaches.")]
        [SerializeField] private MonoBehaviour _eventReceiver;

        [Header("Rotation")]
        [Tooltip("Turns to the direction of travel while moving. Turn it off to keep the rotation, as on an escalator.")]
        [SerializeField] private bool _rotateToPathDirection = true;

        [Header("Movement Collision")]
        [SerializeField] private CharacterController _characterController;
        [SerializeField] private bool _suppressCharacterControllerDuringPlayback = true;

        private readonly PathPlaybackListeners _listeners = new PathPlaybackListeners();
        private PathPlayback _playback;
        // Serialized so a copy (Instantiate of a moving follower) or a script
        // reload knows the controller is off because of a playback it no longer has.
        [SerializeField, HideInInspector] private bool _characterControllerDisabledByFollower;

        private PathPlayback Playback => _playback ??= CreatePlayback();

        public EPathFollowerState State => Playback.State;
        public bool IsMoving => Playback.IsMoving;
        /// <summary>Identifies the current playback. Each Play issues a new one; 0 when none runs.</summary>
        public ulong PlaybackId => Playback.PlaybackId;
        public PathProviderBehaviour CurrentProvider => Playback.Route?.Provider as PathProviderBehaviour;
        /// <summary>Progress along the whole route, 0..1.</summary>
        public float Progress => Playback.Progress;
        /// <summary>Progress within the current segment, 0..1. Equals Progress outside a sequence.</summary>
        public float SegmentProgress => Playback.SegmentProgress;
        public int SegmentIndex => Playback.SegmentIndex;
        /// <summary>How the current segment moves: by Speed or by Duration.</summary>
        public EPathMoveType MoveType => Playback.MoveType;
        /// <summary>The current Speed. It means something only while <see cref="MoveType"/> is SpeedBased; otherwise it is a leftover value.</summary>
        public float Speed => Playback.Speed;
        /// <summary>The current Duration. It means something only while <see cref="MoveType"/> is TimeBased; otherwise it is a leftover value.</summary>
        public float Duration => Playback.Duration;
        /// <summary>Whether a value blend or a delayed event that path events started is still waiting.</summary>
        public bool HasPendingEventEffects => Playback.HasPendingEffects;

        public bool RotateToPathDirection
        {
            get => _rotateToPathDirection;
            set => _rotateToPathDirection = value;
        }

        internal override ulong TickPlaybackId => Playback.PlaybackId;
        internal int MotionEpoch => Playback.MotionEpoch;

        // Enabled on an active GameObject: what the driver ticks. Unlike isActiveAndEnabled
        // it is already true while an earlier component's OnEnable runs on reactivation.
        internal bool IsEnabledInHierarchy => enabled && gameObject.activeInHierarchy;
        /// <summary>Why the last playback ended; None while one runs.</summary>
        internal EPathPlaybackEnd LastPlaybackEnd => Playback.LastEnd;
        /// <summary>The definition revision of the route this follower plays, or -1 without one.</summary>
        internal int RouteDefinitionRevision => Playback.Route?.DefinitionRevision ?? -1;

        public event Action<EPathFollowerState> StateChanged
        {
            add => _listeners.StateChanged.Add(value);
            remove => _listeners.StateChanged.Remove(value);
        }

        /// <summary>A sequence entered a segment by moving. Seek does not raise it.</summary>
        public event Action<int> SegmentChanged
        {
            add => _listeners.SegmentChanged.Add(value);
            remove => _listeners.SegmentChanged.Remove(value);
        }

        public event Action Completed
        {
            add => _listeners.Completed.Add(value);
            remove => _listeners.Completed.Remove(value);
        }

        /// <summary>The name of each event reached, after the receiver heard it.</summary>
        public event Action<string> EventReached
        {
            add => _listeners.EventReached.Add(value);
            remove => _listeners.EventReached.Remove(value);
        }

        /// <summary>
        /// Starts a playback from the start of the route, or from the request's
        /// <see cref="PathPlaybackRequest.StartingAt"/> position. Throws before anything
        /// changes when the request is invalid or the follower is disabled, since
        /// a disabled follower would never move.
        /// </summary>
        public bool Play(PathPlaybackRequest request)
        {
            if (!IsEnabledInHierarchy)
                throw new InvalidOperationException($"PathFollower '{name}' must be active and enabled to play.");
            InitializeBeforeAwake();
            using var operation = PathExecutionBoundary.Enter();
            bool changed = Playback.Play(request);
            TrySuppressCharacterController();
            ApplyPositionIfChanged();
            return changed;
        }

        public bool Stop()
        {
            using var operation = PathExecutionBoundary.Enter();
            bool changed = Playback.Stop();
            AfterPlaybackWork();
            return changed;
        }

        /// <summary>Pauses until Resume. An event's delayed Resume does not wake it.</summary>
        public bool Pause()
        {
            using var operation = PathExecutionBoundary.Enter();
            bool changed = Playback.Pause();
            AfterPlaybackWork();
            return changed;
        }

        /// <summary>Resumes a playback paused by Pause or by an event.</summary>
        public bool Resume()
        {
            using var operation = PathExecutionBoundary.Enter();
            bool changed = Playback.Resume();
            AfterPlaybackWork();
            return changed;
        }

        /// <summary>Moves to a progress of 0..1. Events at and before it are skipped.</summary>
        public bool Seek(float progress)
        {
            InitializeBeforeAwake();
            using var operation = PathExecutionBoundary.Enter();
            bool changed = Playback.Seek(progress);
            ApplyPositionIfChanged();
            return changed;
        }

        /// <summary>Moves to a progress within one segment of a sequence.</summary>
        public bool SeekSegment(int segmentIndex, float localProgress)
        {
            InitializeBeforeAwake();
            using var operation = PathExecutionBoundary.Enter();
            bool changed = Playback.SeekSegment(segmentIndex, localProgress);
            ApplyPositionIfChanged();
            return changed;
        }

        /// <summary>Sets the Speed and cancels an event's Speed blend.</summary>
        public bool SetSpeed(float speed)
        {
            InitializeBeforeAwake();
            using var operation = PathExecutionBoundary.Enter();
            return Playback.SetSpeed(speed);
        }

        /// <summary>Sets the Duration and cancels an event's Duration blend.</summary>
        public bool SetDuration(float duration)
        {
            InitializeBeforeAwake();
            using var operation = PathExecutionBoundary.Enter();
            return Playback.SetDuration(duration);
        }

        /// <summary>
        /// Runs an event asset now with its current values, as if the follower
        /// reached it. Its Resume wakes only a playback an event paused.
        /// </summary>
        public void TriggerEvent(PathEventSettingSO setting)
        {
            PathEventDefinition definition = PathEventDefinition.FromAuthoring(setting);
            InitializeBeforeAwake();
            using var operation = PathExecutionBoundary.Enter();
            Playback.TriggerEvent(definition);
            AfterPlaybackWork();
        }

        /// <summary>
        /// Cancels the value blend and the delayed events that path events left
        /// waiting. Speed or Duration keeps its current value, and neither the
        /// state nor any listener hears of it. Returns whether anything was pending.
        /// </summary>
        public bool CancelEventEffects()
        {
            using var operation = PathExecutionBoundary.Enter();
            return Playback.CancelEffects();
        }

        /// <summary>
        /// Turns once to the direction of travel at the current position. Only the
        /// chosen euler axes take the path direction; the others keep their value.
        /// </summary>
        public bool AlignRotationToPathDirection(EPathAlignRotationAxes axes = EPathAlignRotationAxes.All)
        {
            if (axes == EPathAlignRotationAxes.None || !Playback.TryEvaluateDirection(out Vector3 direction))
                return false;

            Quaternion pathRotation = Quaternion.LookRotation(direction, Vector3.up);
            if (axes == EPathAlignRotationAxes.All)
            {
                transform.rotation = pathRotation;
                return true;
            }

            Vector3 pathEuler = pathRotation.eulerAngles;
            Vector3 currentEuler = transform.rotation.eulerAngles;
            if ((axes & EPathAlignRotationAxes.X) == 0) pathEuler.x = currentEuler.x;
            if ((axes & EPathAlignRotationAxes.Y) == 0) pathEuler.y = currentEuler.y;
            if ((axes & EPathAlignRotationAxes.Z) == 0) pathEuler.z = currentEuler.z;
            transform.rotation = Quaternion.Euler(pathEuler);
            return true;
        }

        private void Start() => TryPlayOnStart();

        /// <summary>
        /// Plays the Inspector's provider when Play On Start is set. A queue
        /// member with a manager starts through its queue instead, and a
        /// provider that cannot build is logged. Returns whether it played.
        /// </summary>
        internal bool TryPlayOnStart()
        {
            if (!_playOnStart)
                return false;
            if (_playOnStartProvider == null)
            {
                Debug.LogError($"PathFollower '{name}' has Play On Start set but no provider.", this);
                return false;
            }
            if (TryGetComponent(out PathQueueMember member) && member.Manager != null)
            {
                Debug.LogWarning(
                    $"PathFollower '{name}' skips Play On Start because its PathQueueMember has a manager. "
                    + "Start it with PathQueueMember.StartQueuedPlayback.", this);
                return false;
            }
            _playOnStartProvider.EnsureBuilt();
            if (!_playOnStartProvider.IsReady)
            {
                Debug.LogError(
                    $"PathFollower '{name}' cannot play on start: {_playOnStartProvider.GetType().Name} "
                    + $"'{_playOnStartProvider.name}' is not ready.", this);
                return false;
            }
            return Play(PathPlaybackRequest.Own(_playOnStartProvider, _playOnStartLoop));
        }

        // Awake and OnEnable both call it; it prepares a follower only once until Release.
        internal override void Initialize()
        {
            if (Playback.State != EPathFollowerState.Uninitialized)
                return;
            if (_characterController == null)
                TryGetComponent(out _characterController);
            if (_eventReceiver is IPathEventReceiver receiver)
                _listeners.Receiver.Add(receiver.OnPathEvent);
            else if (_eventReceiver != null)
                Debug.LogError($"PathFollower '{name}' event receiver does not implement IPathEventReceiver.", this);
            using var operation = PathExecutionBoundary.Enter();
            Playback.Initialize();
            // A copy or a reload has no playback, so a controller it shows off from one is
            // turned back on. Only its own: a copy keeps references to controllers outside
            // it, which the original may still hold off.
            if (_characterControllerDisabledByFollower
                && (_characterController == null || !_characterController.transform.IsChildOf(transform)))
                _characterControllerDisabledByFollower = false;
            TryRestoreCharacterController();
        }

        /// <summary>
        /// Unity runs Awake and OnEnable one component at a time, so a component
        /// above this one, or another object's Awake, can reach this follower first.
        /// An enabled follower in Play Mode prepares itself on any command that
        /// needs it; its own Awake and OnEnable find it prepared.
        /// </summary>
        internal void InitializeBeforeAwake()
        {
            if (Application.isPlaying && IsEnabledInHierarchy && Playback.State == EPathFollowerState.Uninitialized)
                Initialize();
        }

        internal override void Release()
        {
            using var operation = PathExecutionBoundary.Enter();
            Playback.Release();
            if (_eventReceiver is IPathEventReceiver receiver)
                _listeners.Receiver.Remove(receiver.OnPathEvent);
            TryRestoreCharacterController();
        }

        private protected override void OnDisabled()
        {
            Stop();
            TryRestoreCharacterController();
        }

        internal override EPathTickPhases TickPhases => EPathTickPhases.Effects | EPathTickPhases.Movement;

        internal override void Tick(EPathTickPhase phase, float deltaTime, int frameId)
        {
            // Most frames have no blend or delayed event: only the frame is recorded.
            if (phase == EPathTickPhase.Effects && !Playback.HasPendingEffects)
            {
                Playback.TickEffects(deltaTime, frameId);
                return;
            }
            if (phase == EPathTickPhase.Movement && !Playback.IsMoving)
                return;
            using var operation = PathExecutionBoundary.Enter();
            if (phase == EPathTickPhase.Effects)
                Playback.TickEffects(deltaTime, frameId);
            else
                Playback.TickMovement(deltaTime);
            ApplyPositionIfChanged();
            // A playback that still moves keeps the controller off. Only one that ended or
            // paused in this tick has anything to decide, and this runs every frame.
            if (!Playback.IsMoving)
                TryRestoreCharacterController();
        }

        internal override void OnTickFault()
        {
            using var operation = PathExecutionBoundary.Enter();
            Playback.Stop();
            TryRestoreCharacterController();
        }

        /// <summary>The queue writes the limit for the next movement here.</summary>
        internal void SetMotionLimit(PathMotionLimit limit) => Playback.Limit = limit;

        /// <summary>
        /// Takes the provider's new geometry now, paused or not, when only the
        /// geometry changed. The queue calls it before it reads the progress.
        /// </summary>
        internal void RefreshRouteGeometry()
        {
            PathRoute route = Playback.Route;
            if (Playback.PlaybackId == 0 || route == null || route.Revision == route.Provider.Revision)
                return;
            using var operation = PathExecutionBoundary.Enter();
            if (Playback.TryRefreshRoute())
                ApplyPositionIfChanged();
        }

        private PathPlayback CreatePlayback()
        {
            _listeners.Owner = this;
            return new PathPlayback(_listeners);
        }

        private void AfterPlaybackWork()
        {
            ApplyPositionIfChanged();
            TryRestoreCharacterController();
        }

        private void ApplyPositionIfChanged()
        {
            if (!Playback.ConsumePositionDirty() || !Playback.CanSample)
                return;
            // The direction looks ahead from the position just sampled, and both go to the Transform at once.
            Vector3 position = Playback.SamplePosition();
            if (_rotateToPathDirection && Playback.TryEvaluateDirection(position, out Vector3 direction))
                transform.SetPositionAndRotation(position, Quaternion.LookRotation(direction, Vector3.up));
            else
                transform.position = position;
        }

        private void TrySuppressCharacterController()
        {
            if (!Playback.IsMoving
                || !_suppressCharacterControllerDuringPlayback
                || _characterController == null
                || !_characterController.enabled)
                return;
            _characterController.enabled = false;
            _characterControllerDisabledByFollower = true;
        }

        private void TryRestoreCharacterController()
        {
            if (!_characterControllerDisabledByFollower || _characterController == null)
                return;
            // A paused playback still owns the suppression.
            if (IsEnabledInHierarchy && Playback.PlaybackId != 0
                && (Playback.IsMoving || Playback.State == EPathFollowerState.Paused))
                return;
            _characterController.enabled = true;
            _characterControllerDisabledByFollower = false;
        }
    }
}
