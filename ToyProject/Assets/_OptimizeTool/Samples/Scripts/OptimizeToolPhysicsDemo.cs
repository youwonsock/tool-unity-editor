using System;
using System.Collections;
using Common.OptimizeTool.PhysicsRecording;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Common.OptimizeTool.Samples
{
    /// <summary>Records real physics, then compares its original observations with the saved prefab.</summary>
    public sealed class OptimizeToolPhysicsDemo : MonoBehaviour
    {
        public const string RecordingFolder = "Assets/_OptimizeTool/Samples/Settings/Generated/PhysicsRecordings";
        public const string RecordingName = "OptimizeToolPhysicsTake";
        public const string RecordingPrefabPath = RecordingFolder + "/" + RecordingName + ".prefab";

        [SerializeField] private GameObject _demoRoot;
        [SerializeField] private Transform _sourceRoot;
        [SerializeField] private Transform _replayAnchor;
        [SerializeField] private Transform _view;
        [SerializeField] private PhysicsRecorder _recorder;
        [SerializeField] private GameObject _savedPrefab;
        [SerializeField] private PhysicsRecordingReference _recordingReference;
        [SerializeField] private float _duration = 3.2f;
        [SerializeField] private float _releaseDelay = 0.4f;

        public enum DemoState { Ready, Recording, Comparing, Finished, Error }
        public DemoState State { get; private set; }
        public bool IsBusy => State == DemoState.Recording;
        public bool CanRecord => Application.isEditor && isActiveAndEnabled && !IsBusy;
        public bool CanCompare => _savedPrefab != null && isActiveAndEnabled && !IsBusy;
        public float Elapsed { get; private set; }
        public float Duration => _duration;
        public float ReleaseDelay => _releaseDelay;
        public float MaxPositionError { get; private set; }
        public float MaxRotationError { get; private set; }
        public bool HasRecordingReference => _recordingReference != null;
        public PhysicsRecordingReference RecordingReference => _recordingReference;
        public int ComparisonSampleCount { get; private set; }
        public Transform View => _view;
        public GameObject SavedPrefab => _savedPrefab;
        /// <summary>The saved prefab's clip, or null when there is no prefab or it has no Animation.</summary>
        public AnimationClip SavedClip
            => _savedPrefab != null && _savedPrefab.TryGetComponent(out Animation animation) ? animation.clip : null;
        internal int SourceBodyCount => _bodies.Length;
        public string LastError { get; private set; }
        internal bool FailedDuringRecording { get; private set; }

        private Rigidbody[] _bodies;
        private Vector3[] _initialPositions;
        private Quaternion[] _initialRotations;
        private PhysicsPrefabPlayback _playback;
        // Whether StartRecording succeeded for the current RECORD, so its result belongs to this attempt.
        private bool _takeStarted;
        private Transform[] _referenceSource, _referencePlayback;
        private Pose[] _referencePoses;
        private Coroutine _routine;
        private bool _running, _released;
        private readonly WaitForFixedUpdate _afterPhysicsStep = new WaitForFixedUpdate();

        private void OnEnable() => SetReloadCleanup(true);

        /// <summary>
        /// Editor only: destroys the playback preview before a script reload, because its managed ownership does not
        /// survive the reload. The recorder holds reloads until its take is saved, so only playback needs this.
        /// </summary>
        private void SetReloadCleanup(bool registered)
        {
#if UNITY_EDITOR
            AssemblyReloadEvents.beforeAssemblyReload -= DestroyPlayback;
            if (registered) AssemblyReloadEvents.beforeAssemblyReload += DestroyPlayback;
#endif
        }

        private void Awake()
        {
            if (_demoRoot == null || _sourceRoot == null || _replayAnchor == null || _view == null || _recorder == null)
                throw new InvalidOperationException("Rebuild the Physics Recorder demo to assign its scene references.");
            _bodies = _sourceRoot.GetComponentsInChildren<Rigidbody>(true);
            if (_bodies.Length == 0 || _duration <= _releaseDelay || _releaseDelay < 0f)
                throw new InvalidOperationException("The Physics Recorder demo requires bodies and a valid recording duration.");
            _initialPositions = new Vector3[_bodies.Length];
            _initialRotations = new Quaternion[_bodies.Length];
            for (int i = 0; i < _bodies.Length; i++)
            {
                _initialPositions[i] = _bodies[i].transform.localPosition;
                _initialRotations[i] = _bodies[i].transform.localRotation;
            }
            LoadSavedRecording();
            ResetSource();
            UpdateSourceLabel();
        }

        private void FixedUpdate()
        {
            // The recording clock starts at the recorder's first step, so the release lands at Release Delay on it.
            if (!_running || _released || !_recorder.TryGetTakeStartTime(out double start)
                || Time.fixedTimeAsDouble - start < _releaseDelay - 0.000001d)
                return;
            for (int i = 0; i < _bodies.Length; i++)
            {
                Rigidbody body = _bodies[i];
                body.isKinematic = false;
                body.velocity = new Vector3((i % 2 == 0 ? 1f : -1f) * 0.25f, 0f, 0.12f * (i % 3 - 1));
                body.angularVelocity = new Vector3(0.3f, 0.4f * (i % 2 == 0 ? 1f : -1f), 0.2f);
                body.WakeUp();
            }
            _released = true;
        }

        public void Record()
        {
            // CanRecord is false in Players, where the recorder cannot save.
            if (!CanRecord || !_demoRoot.activeInHierarchy)
                return;
            StopRoutine();
            ResetSource();
            DestroyPlayback();
            ResetProgress();
            _takeStarted = false;
            SetState(DemoState.Recording);
            try
            {
                if (_recorder.ClipFormat != PhysicsClipFormat.LegacyPrefab)
                    throw new InvalidOperationException("The demo compares a Legacy prefab; set the recorder's Clip Format to LegacyPrefab.");
                _recorder.StartRecording(_duration);
            }
            catch (Exception exception) { Fail(exception, true); return; }
            _takeStarted = true;
            _released = false;
            _running = true;
            _routine = StartCoroutine(RecordPhysics());
        }

        private IEnumerator RecordPhysics()
        {
            while (_recorder.IsRecording)
            {
                Elapsed = _recorder.TryGetTakeStartTime(out double start)
                    ? Mathf.Clamp((float)(Time.timeAsDouble - start), 0f, _duration) : 0f;
                yield return null;
            }
            _running = false;
            FreezeSource();
            if (_recorder.Result == null)
            {
                Fail(new InvalidOperationException("Recording assets were not saved."), true);
                yield break;
            }
            if (!AcceptRecordingResult(_recorder.Result)) yield break;
            _routine = null;
            Compare();
        }

        /// <summary>
        /// Adopts a saved take, or shows its failure; the recorder has already logged that error.
        /// A null result means nothing finished, so the previous take stays.
        /// </summary>
        private bool AcceptRecordingResult(PhysicsRecordingResult result)
        {
            if (result != null && !result.Succeeded)
            {
                Fail(result.Error, true, alreadyLogged: true);
                return false;
            }
            if (result != null)
            {
                _savedPrefab = result.Prefab;
                _recordingReference = result.Reference;
                Elapsed = result.Duration;
            }
            SetState(DemoState.Ready);
            return true;
        }

        public void Compare()
        {
            if (!CanCompare || !_demoRoot.activeInHierarchy)
                return;
            StopRoutine();
            ResetSource();
            try { CreatePlayback(); }
            catch (Exception exception) { Fail(exception); return; }
            ResetProgress();
            SetState(DemoState.Comparing);
            _routine = StartCoroutine(ComparePhysics());
        }

        private IEnumerator ComparePhysics()
        {
            try
            {
                yield return _afterPhysicsStep;
                double started = Time.fixedTimeAsDouble;
                float length;
                try
                {
                    _playback.Start();
                    length = _playback.Length;
                    SampleComparison(0f);
                }
                catch (Exception exception) { Fail(exception); yield break; }
                while (Elapsed < length)
                {
                    yield return _afterPhysicsStep;
                    try
                    {
                        Elapsed = Mathf.Min((float)(Time.fixedTimeAsDouble - started), length);
                        SampleComparison(Elapsed);
                    }
                    catch (Exception exception) { Fail(exception); yield break; }
                }
                SetState(DemoState.Finished);
            }
            finally { _routine = null; }
        }

        private void SampleComparison(float time)
        {
            // Audit every captured physics observation, even if a render frame skips several ticks.
            // This reads raw observations, never the exported curves used by the right-hand side.
            while (ComparisonSampleCount < _recordingReference.ObservationCount
                && _recordingReference.TimeAt(ComparisonSampleCount) <= time)
            {
                float observedTime = _recordingReference.TimeAt(ComparisonSampleCount);
                _playback.Sample(observedTime);
                for (int i = 0; i < _referencePlayback.Length; i++)
                {
                    Pose pose = _recordingReference.Observation(i, ComparisonSampleCount);
                    MaxPositionError = Mathf.Max(MaxPositionError,
                        Vector3.Distance(pose.position, _referencePlayback[i].localPosition));
                    MaxRotationError = Mathf.Max(MaxRotationError,
                        PhysicsPoseMath.RotationDifference(pose.rotation, _referencePlayback[i].localRotation));
                }
                ComparisonSampleCount++;
            }
            _recordingReference.SampleFrame(time, _referencePoses);
            for (int i = 0; i < _referenceSource.Length; i++)
            {
                Pose pose = _referencePoses[i];
                _referenceSource[i].SetLocalPositionAndRotation(pose.position, pose.rotation);
            }
            foreach (Rigidbody body in _bodies)
            {
                body.position = body.transform.position;
                body.rotation = body.transform.rotation;
            }
            Physics.SyncTransforms();
            _playback.Sample(time);
        }

        public void ResetDemo()
        {
            if (IsBusy) return;
            StopRoutine();
            ResetSource();
            ResetProgress();
            SetState(DemoState.Ready);
            if (_savedPrefab != null)
            {
                try { CreatePlayback(); }
                catch (Exception exception) { Fail(exception); }
            }
            UpdateSourceLabel();
        }

        private void ResetProgress()
        {
            Elapsed = 0f;
            MaxPositionError = 0f;
            MaxRotationError = 0f;
            ComparisonSampleCount = 0;
        }

        public void SetPresentationActive(bool active)
        {
            if (active) ResetDemo();
            else if (!IsBusy)
            {
                StopRoutine();
                FreezeSource();
                if (State == DemoState.Comparing) SetState(DemoState.Ready);
            }
        }

        public string GetStatusText() => OptimizeToolPhysicsStatusFormatter.Format(this);

        private void CreatePlayback()
        {
            // Reset can create a preview even when this component is disabled.
            SetReloadCleanup(true);
            DestroyPlayback();
            _playback = PhysicsPrefabPlayback.Create(_savedPrefab, _replayAnchor);
            try
            {
                LoadSavedRecording();
                if (!HasRecordingReference)
                    throw new InvalidOperationException("Recording reference is required; RECORD a new take before comparing.");
                _recordingReference.Validate(SavedClip);
                _referenceSource = new Transform[_recordingReference.TrackCount];
                _referencePlayback = new Transform[_referenceSource.Length];
                _referencePoses = new Pose[_referenceSource.Length];
                for (int i = 0; i < _referenceSource.Length; i++)
                {
                    string path = _recordingReference.Path(i);
                    _referenceSource[i] = path.Length == 0 ? _sourceRoot : _sourceRoot.Find(path);
                    _referencePlayback[i] = path.Length == 0 ? _playback.Instance.transform : _playback.Instance.transform.Find(path);
                    if (_referenceSource[i] == null || _referencePlayback[i] == null)
                        throw new InvalidOperationException("The recording reference hierarchy differs from this demo; record a new take.");
                }
            }
            catch { DestroyPlayback(); throw; }
        }

        /// <summary>
        /// Editor only: the take an earlier Play session saved, which the scene cannot reference yet. It loads the
        /// recording prefab when none is assigned and the reference saved next to its clip. Players keep the serialized
        /// references.
        /// </summary>
        private void LoadSavedRecording()
        {
#if UNITY_EDITOR
            if (_savedPrefab == null) _savedPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(RecordingPrefabPath);
            AnimationClip clip = SavedClip;
            string path = clip != null ? AssetDatabase.GetAssetPath(clip) : null;
            _recordingReference = string.IsNullOrEmpty(path) ? null
                : AssetDatabase.LoadAssetAtPath<PhysicsRecordingReference>(PhysicsRecordingReference.AssetPathForClip(path));
#endif
        }

        private void UpdateSourceLabel()
        {
            TextMesh label = _sourceRoot.parent.GetComponentInChildren<TextMesh>(true);
            if (label != null) label.text = State == DemoState.Recording ? "LIVE RECORDING"
                : State == DemoState.Error ? (FailedDuringRecording ? "RECORDING FAILED" : "PLAYBACK FAILED")
                : HasRecordingReference ? "RECORDED ORIGINAL" : "REFERENCE MISSING";
        }

        private void ResetSource()
        {
            _running = false;
            _released = false;
            FreezeSource();
            for (int i = 0; i < _bodies.Length; i++)
            {
                _bodies[i].transform.localPosition = _initialPositions[i];
                _bodies[i].transform.localRotation = _initialRotations[i];
                _bodies[i].position = _bodies[i].transform.position;
                _bodies[i].rotation = _bodies[i].transform.rotation;
            }
            Physics.SyncTransforms();
        }

        private void FreezeSource()
        {
            if (_bodies == null) return;
            foreach (Rigidbody body in _bodies)
            {
                if (body == null) continue;
                if (!body.isKinematic)
                {
                    body.velocity = Vector3.zero;
                    body.angularVelocity = Vector3.zero;
                    body.isKinematic = true;
                }
            }
        }

        private void StopRoutine()
        {
            _running = false;
            if (_routine != null) StopCoroutine(_routine);
            _routine = null;
            _playback?.Stop();
        }

        private void DestroyPlayback()
        {
            _playback?.Destroy();
            _playback = null;
            _referenceSource = null;
            _referencePlayback = null;
            _referencePoses = null;
        }

        private void SetState(DemoState state, string error = null, bool recordingFailure = false)
        {
            State = state;
            LastError = error;
            FailedDuringRecording = recordingFailure;
            UpdateSourceLabel();
        }

        private void Fail(Exception exception, bool recordingFailure = false, bool alreadyLogged = false)
        {
            _running = false;
            _routine = null;
            DestroyPlayback();
            FreezeSource();
            SetState(DemoState.Error, exception.Message, recordingFailure);
            if (!alreadyLogged) Debug.LogException(exception, this);
        }

        private void OnDisable()
        {
            StopRoutine();
            FreezeSource();
            if (State == DemoState.Comparing) SetState(DemoState.Ready);
            if (State != DemoState.Recording) return;
            // Also finish when only this component is disabled. The recorder's OnDisable may already
            // have saved if the whole hierarchy was disabled; before the take started there is no result.
            AcceptRecordingResult(_recorder.IsRecording ? _recorder.StopRecording()
                : _takeStarted ? _recorder.Result : null);
        }

        private void OnDestroy()
        {
            // A disabled demo can still own a stopped preview, so reload cleanup stays registered until here.
            SetReloadCleanup(false);
            DestroyPlayback();
        }
    }
}
