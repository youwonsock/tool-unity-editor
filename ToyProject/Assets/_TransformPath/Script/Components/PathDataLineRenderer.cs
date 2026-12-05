using System;
using UnityEngine;
using UnityEngine.Serialization;

namespace Common.TransformPath
{
    /// <summary>
    /// Draws a path with a LineRenderer at runtime, and redraws whenever the path
    /// publishes a change: the samples a <see cref="PathData"/> published, the
    /// segments of a <see cref="MultiPathData"/> end to end, or a
    /// <see cref="PathShapeProvider"/> in even steps. It never builds the path:
    /// after moving control points, call <see cref="PathProviderBehaviour.Rebuild"/>.
    /// </summary>
    [DefaultExecutionOrder(100)]
    [RequireComponent(typeof(LineRenderer))]
    public sealed class PathDataLineRenderer : MonoBehaviour
    {
        #region Constants

        private const float DEFAULT_LINE_WIDTH = 0.05f;
        private const int DEFAULT_SHAPE_STEPS = 128;

        #endregion


        #region Member Variables

        [Header("References")]
        [Tooltip("A PathData, MultiPathData or PathShapeProvider.")]
        [FormerlySerializedAs("_pathData")]
        [SerializeField] private PathProviderBehaviour _provider = null;

        [Header("Line Settings")]
        [SerializeField] private float _lineWidth = DEFAULT_LINE_WIDTH;
        [Tooltip("An Unlit or Particle material for URP lines. Leave empty to apply only the color.")]
        [SerializeField] private Material _lineMaterial = null;
        [SerializeField] private Color _lineColor = Color.cyan;
        [Tooltip("Steps a PathShapeProvider is drawn in. A PathData or MultiPathData draws its own samples.")]
        [SerializeField, Min(1)] private int _shapeSteps = DEFAULT_SHAPE_STEPS;

        [Header("Visibility")]
        [Tooltip("Shows the line each time the component is enabled. SetVisible changes it until then.")]
        [SerializeField] private bool _showOnEnable = true;

        private LineRenderer _lineRenderer = null;
        private bool _visible = true;
        private bool _hasValidPath = false;
        private bool _isInitialized;
        // Awake, Refresh and SetVisible all try Init; a missing reference is reported once.
        private PathConfigurationErrorReporter _errors;
        // A shape that throws between its ends is reported once, until it draws again.
        private PathConfigurationErrorReporter _drawErrors;
        private Vector3[] _points;

        #endregion


        #region Properties

        /// <summary>Whether <see cref="Init"/> found its LineRenderer and its path.</summary>
        public bool IsInitialized => _isInitialized;

        #endregion


        #region Unity Events

        public void Init()
        {
            if (_isInitialized)
                return;
            if (_lineRenderer == null)
                TryGetComponent(out _lineRenderer);
            if (_lineRenderer == null || _provider == null)
            {
                _errors.Report(this, "PathDataLineRenderer requires a LineRenderer and a path to draw.");
                return;
            }
            _errors.Reset();
            ConfigureLineRenderer();
            _isInitialized = true;
            if (isActiveAndEnabled)
            {
                _provider.PathChanged -= HandlePathChanged;
                _provider.PathChanged += HandlePathChanged;
            }
        }

        public void Release()
        {
            if (_provider != null)
                _provider.PathChanged -= HandlePathChanged;
            _isInitialized = false;
            _hasValidPath = false;
            SetLineRendererEnabled(false);
        }

        private void Awake()
        {
            TryGetComponent(out _lineRenderer);
            if (!Application.isPlaying)
                return;
            Init();
            Refresh();
        }

        private void OnEnable()
        {
            if (!_isInitialized)
                return;
            _provider.PathChanged -= HandlePathChanged;
            _provider.PathChanged += HandlePathChanged;
            _visible = _showOnEnable;
            Refresh();
        }

        private void OnDisable()
        {
            if (_provider != null)
                _provider.PathChanged -= HandlePathChanged;
            SetLineRendererEnabled(false);
        }

        private void OnDestroy()
        {
            Release();
        }

        #endregion


        #region Public Methods

        /// <summary>
        /// Copies the path's current points into the LineRenderer. Hides the line while the path is not ready.
        /// </summary>
        public void Refresh()
        {
            if (!_isInitialized)
                Init();
            _hasValidPath = _isInitialized && _provider != null && _provider.IsReady && TryCopyPoints();
            ApplyVisibility();
        }

        /// <summary>
        /// Shows or hides the line. A shown line still stays hidden while the path
        /// is not ready or this component is disabled. Enabling the component
        /// again applies Show On Enable.
        /// </summary>
        public void SetVisible(bool visible)
        {
            if (!_isInitialized)
                Init();
            if (!_isInitialized)
                return;
            _visible = visible;

            if (_visible)
                Refresh();
            else
                ApplyVisibility();
        }

        #endregion


        #region Private Methods

        private void HandlePathChanged() => Refresh();

        // The buffer only grows; the LineRenderer reads the first positionCount points of it.
        private bool TryCopyPoints()
        {
            int count;
            try
            {
                count = _provider.CopyLinePoints(ref _points, _shapeSteps);
            }
            catch (Exception exception)
            {
                // A shape may throw between its ends, which its build does not check.
                _drawErrors.Report(this, $"PathDataLineRenderer '{name}' cannot draw its path: {exception.Message}");
                return false;
            }
            _drawErrors.Reset();
            if (count < PathConstants.MIN_PATH_POINTS)
                return false;
            _lineRenderer.positionCount = count;
            _lineRenderer.SetPositions(_points);
            return true;
        }

        private void ConfigureLineRenderer()
        {
            if (_lineRenderer == null)
                return;

            _lineRenderer.startWidth = _lineWidth;
            _lineRenderer.endWidth = _lineWidth;
            _lineRenderer.useWorldSpace = true;
            _lineRenderer.enabled = false;

            if (_lineMaterial != null)
                _lineRenderer.material = _lineMaterial;

            _lineRenderer.startColor = _lineColor;
            _lineRenderer.endColor = _lineColor;
        }

        // A disabled component draws nothing, whatever SetVisible asked.
        private void ApplyVisibility()
        {
            SetLineRendererEnabled(_visible && _hasValidPath && isActiveAndEnabled);
        }

        private void SetLineRendererEnabled(bool enabled)
        {
            if (_lineRenderer == null)
                return;

            if (_lineRenderer.enabled == enabled)
                return;

            _lineRenderer.enabled = enabled;
        }

        #endregion


#if UNITY_EDITOR
        private void Reset()
        {
            TryGetComponent(out _lineRenderer);
            ConfigureLineRenderer();
        }

#endif
    }
}
