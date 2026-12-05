using System;
using UnityEngine;

namespace Common.TransformPath
{
    public enum EPathSegmentMovementSource
    {
        /// <summary>The segment moves with its PathData's own settings.</summary>
        Path = 0,
        /// <summary>The segment moves with the settings stored here.</summary>
        Override = 1,
    }

    /// <summary>One segment of a <see cref="MultiPathData"/>, as it is authored in the Inspector.</summary>
    [Serializable]
    public struct PathSegmentAuthoring
    {
        /// <summary>The Override Duration a segment starts with before it has a PathData to copy from.</summary>
        internal const float DEFAULT_OVERRIDE_VALUE = 5f;

        [SerializeField] private PathData _path;
        [SerializeField] private EPathSegmentMovementSource _movementSource;
        [SerializeField] private EPathMoveType _moveType;
        [SerializeField, Min(PathConstants.MIN_MOVE_VALUE)] private float _moveValue;
        [SerializeField] private AnimationCurve _timeCurve;
        [SerializeField] private bool _preservePreviousSpeed;

        public PathSegmentAuthoring(PathData path, bool preservePreviousSpeed = false)
        {
            _path = path;
            _movementSource = EPathSegmentMovementSource.Path;
            _moveType = EPathMoveType.TimeBased;
            // Used only when the segment switches to Override before it has a PathData;
            // with one, the Override starts from the path's own movement. The Inspector
            // gives its first new segment the same value.
            _moveValue = DEFAULT_OVERRIDE_VALUE;
            _timeCurve = null;
            _preservePreviousSpeed = preservePreviousSpeed;
        }

        public PathSegmentAuthoring(PathData path, PathMovementSettings movement, bool preservePreviousSpeed = false)
        {
            _path = path;
            _movementSource = EPathSegmentMovementSource.Override;
            _moveType = movement.MoveType;
            _moveValue = movement.Value;
            _timeCurve = movement.CopyTimeCurve();
            _preservePreviousSpeed = preservePreviousSpeed;
        }

        public PathData Path => _path;
        public EPathSegmentMovementSource MovementSource => _movementSource;
        public bool PreservePreviousSpeed => _preservePreviousSpeed;

        /// <summary>Whether an Override segment's stored movement is exactly what made these settings.</summary>
        internal bool MatchesOverride(PathMovementSettings published)
        {
            return _movementSource == EPathSegmentMovementSource.Override
                && published.MatchesAuthoring(_moveType, _moveValue, _timeCurve);
        }

        internal bool TryResolveMovement(out PathMovementSettings settings, out string error)
        {
            PathData path = Path;
            if (path == null)
            {
                settings = default(PathMovementSettings);
                error = "A PathData is required.";
                return false;
            }
            settings = _movementSource == EPathSegmentMovementSource.Path
                ? path.MovementSettings
                : new PathMovementSettings(_moveType, _moveValue, _timeCurve);
            return settings.TryValidate(out error);
        }
    }
}
