using System;
using UnityEngine;

namespace Common.TransformPath
{
    /// <summary>
    /// What to play: one path with its own movement, a sequence with each
    /// segment's movement, a shape with its own movement, or any provider as a
    /// whole with given settings. <see cref="StartingAt"/> starts it part of the
    /// way along instead of at the start.
    /// </summary>
    public readonly struct PathPlaybackRequest
    {
        // A default request is a Provider request without a provider, which CreateRoute rejects.
        private enum EKind
        {
            Provider,
            Aggregate,
        }

        private readonly EKind _kind;
        private readonly PathMovementSettings _movement;

        public PathProviderBehaviour Provider { get; }
        public bool Loop { get; }
        /// <summary>Where along the whole route the playback starts, 0..1. 0 unless <see cref="StartingAt"/> set it.</summary>
        public float StartProgress { get; }

        private PathPlaybackRequest(EKind kind, PathProviderBehaviour provider, PathMovementSettings movement, bool loop,
            float startProgress = 0f)
        {
            _kind = kind;
            Provider = provider;
            _movement = movement;
            Loop = loop;
            StartProgress = startProgress;
        }

        /// <summary>
        /// The same request, starting at a progress of 0..1 along the whole route:
        /// what Play followed by Seek gives, as one start. Events at and before the
        /// position are skipped, and a segment entered this way takes its movement
        /// as a Seek into it would. A looping playback starts its later laps at 0.
        /// The progress is clamped to 0..1; one that is not finite throws
        /// <see cref="ArgumentOutOfRangeException"/>.
        /// </summary>
        public PathPlaybackRequest StartingAt(float progress)
        {
            PathValueUtility.ThrowIfNotFinite(progress, nameof(progress));
            return new PathPlaybackRequest(_kind, Provider, _movement, Loop, Mathf.Clamp01(progress));
        }

        public static PathPlaybackRequest Single(PathData path, bool loop = false) => Own(path, loop);

        public static PathPlaybackRequest Sequence(MultiPathData sequence, bool loop = false) => Own(sequence, loop);

        /// <summary>Plays a shape with its own movement.</summary>
        public static PathPlaybackRequest Shape(PathShapeProvider shape, bool loop = false) => Own(shape, loop);

        /// <summary>
        /// Plays a path, a sequence or a shape as one path with these settings
        /// instead of its own movement. A PathData keeps its events; the others play without events.
        /// </summary>
        public static PathPlaybackRequest Aggregate(PathProviderBehaviour provider, PathMovementSettings movement, bool loop = false)
        {
            return new PathPlaybackRequest(EKind.Aggregate, provider, movement, loop);
        }

        /// <summary>
        /// Plays any provider with its own movement, as <see cref="Single"/>,
        /// <see cref="Sequence"/> and <see cref="Shape"/> do for their type. For a
        /// provider held as its base type, such as <see cref="PathFollower.CurrentProvider"/>
        /// or <see cref="QueuedPathManager.RouteProvider"/>.
        /// </summary>
        public static PathPlaybackRequest Own(PathProviderBehaviour provider, bool loop = false)
        {
            return new PathPlaybackRequest(EKind.Provider, provider, default(PathMovementSettings), loop);
        }

        /// <summary>Validates the request and returns the route to play. Throws before anything changes.</summary>
        internal PathRoute CreateRoute()
        {
            if (Provider != null)
                Provider.EnsureBuilt();
            PathProviderUtility.ThrowIfNotReady(Provider, nameof(Provider));
            if (_kind == EKind.Provider)
                return Provider.GetRoute();
            _movement.Validate("movement");
            return PathRoute.Aggregate(Provider, _movement);
        }
    }
}
