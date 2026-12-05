using System;
using UnityEngine;

namespace Common.TransformPath
{
    /// <summary>
    /// Shared lifecycle of the path components. A provider builds into a
    /// temporary result, publishes it whole, and raises <see cref="PathChanged"/>
    /// once. Deciding what changed happens here and nowhere else: consumers only
    /// compare <see cref="Revision"/> and the definition revision.
    /// <see cref="PathData"/>, <see cref="MultiPathData"/> and
    /// <see cref="PathShapeProvider"/> derive from it; a custom path derives
    /// from <see cref="PathShapeProvider"/>.
    /// </summary>
    public abstract class PathProviderBehaviour : MonoBehaviour, IPathProvider
    {
        private protected PathProviderBehaviour() { }

        // Build results are never serialized. Unity keeps private fields across an
        // Edit Mode domain reload, which would leave half a build and lost event
        // subscriptions; after a reload a provider starts unbuilt instead.
        [NonSerialized] private int _revision;
        [NonSerialized] private int _definitionRevision;
        [NonSerialized] private bool _wasReady;
        [NonSerialized] private bool _buildRequested;
        [NonSerialized] private bool _destroyed;
        [NonSerialized] private PathRoute _route;
        [NonSerialized] private PathConfigurationErrorReporter _errors;
        [NonSerialized] private bool _inBuild;
        [NonSerialized] private bool _buildAgain;

        // A build asked for again from inside itself, then from inside that one, and so on, stops here.
        private const int MAX_BUILDS_PER_REBUILD = 3;

        /// <summary>
        /// Built and still alive. Unity skips OnDestroy for an object that was never
        /// active, so a destroyed provider is also found by Unity's null check.
        /// </summary>
        public bool IsReady => IsBuilt && this != null;
        public int Revision => _revision;
        /// <summary>Rises only when the movement, the events or the segment structure change.</summary>
        internal int DefinitionRevision => _definitionRevision;
        int IPathProvider.DefinitionRevision => _definitionRevision;
        public abstract float PathLength { get; }

        public event Action PathChanged;

        public abstract Vector3 Sample(float progress);

        /// <summary>Builds from the current authoring data and publishes the result if it changed.</summary>
        public void Rebuild()
        {
            if (_destroyed)
                return;
            // A build can publish other paths, as a sequence builds its own, and a listener
            // of one of those can ask for this build again. Run inside the build in progress
            // it would leave that build with half of another's work, so it runs after it.
            if (_inBuild)
            {
                _buildAgain = true;
                return;
            }
            for (int build = 1; ; build++)
            {
                _buildAgain = false;
                BuildOnce();
                if (!_buildAgain || build == MAX_BUILDS_PER_REBUILD)
                    return;
            }
        }

        private void BuildOnce()
        {
            _buildRequested = true;
            bool built;
            bool geometryChanged;
            bool definitionChanged;
            string error;
            _inBuild = true;
            try
            {
                built = TryBuild(out geometryChanged, out definitionChanged, out error);
            }
            finally
            {
                _inBuild = false;
            }
            if (built)
            {
                _errors.Reset();
                bool recovered = !_wasReady;
                _wasReady = true;
                if (geometryChanged || definitionChanged)
                    Publish(definitionChanged);
                else if (recovered)
                    // Same content as before a failed build: a sequence that
                    // failed with this path must hear it is back.
                    PathProviderUtility.RaisePathChanged(PathChanged);
                return;
            }

            MarkFailed();
            // Reported once until the next good build; a path that fails every frame makes no message after that.
            if (!_errors.WasReported)
                _errors.Report(this, $"{GetType().Name} '{name}' could not build: {error}");
            NotifyUnavailable();
        }

        /// <summary>The playback route of this provider's current revision, shared by every follower.</summary>
        internal PathRoute GetRoute()
        {
            ThrowIfNotReady();
            if (_route == null || _route.Revision != _revision)
                _route = CreateRoute();
            return _route;
        }

        PathRoute IPathProvider.GetRoute() => GetRoute();

        PathRuntimeEvent[] IPathProvider.WholeRouteEvents => WholeRouteEvents;

        /// <summary>
        /// Writes the points of a line along the whole path into the buffer, which
        /// grows when it is too small, and returns how many it wrote. A path
        /// without samples of its own is drawn in <paramref name="sampledSteps"/> steps.
        /// </summary>
        internal int CopyLinePoints(ref Vector3[] buffer, int sampledSteps)
        {
            ThrowIfNotReady();
            return WriteLinePoints(ref buffer, sampledSteps);
        }

        /// <summary>Builds once if nothing asked for a build yet, such as a sequence waking first.</summary>
        internal void EnsureBuilt()
        {
            if (!_buildRequested)
                Rebuild();
        }

        /// <summary>Whether anything asked this provider to build yet.</summary>
        internal bool WasBuildRequested => _buildRequested;

        /// <summary>
        /// Forgets every build, as a domain reload does. The Editor calls it when Play
        /// Mode starts: with scene reload off Unity keeps these fields, so a build made
        /// in Edit Mode (a gizmo, a Rebuild button) and the error it reported would pass
        /// for Play Mode's own. The revisions keep rising from where they were, and no
        /// listener is told: nothing plays in Edit Mode.
        /// </summary>
        internal void ResetBuildState()
        {
            _wasReady = false;
            _buildRequested = false;
            _route = null;
            _errors.Reset();
            ClearBuild();
        }

        /// <summary>
        /// Whether it still waits for points it gets at runtime, so a build now would
        /// only fail and log. It builds once they arrive.
        /// </summary>
        internal virtual bool WaitsForPoints => false;

        /// <summary>Whether the last build succeeded and nothing made it unavailable since.</summary>
        private protected abstract bool IsBuilt { get; }

        /// <summary>Builds into fields of the subclass only when every check passed.</summary>
        private protected abstract bool TryBuild(out bool geometryChanged, out bool definitionChanged, out string error);

        /// <summary>Makes the last publication unavailable for playback until the next good build.</summary>
        private protected abstract void MarkFailed();

        /// <summary>Drops what the subclass keeps of its builds, back to the state of a component that never built.</summary>
        private protected abstract void ClearBuild();

        private protected abstract PathRoute CreateRoute();

        /// <summary>The points of <see cref="CopyLinePoints"/>, for a provider that is ready.</summary>
        private protected abstract int WriteLinePoints(ref Vector3[] buffer, int sampledSteps);

        private protected static void EnsureLineCapacity(ref Vector3[] buffer, int count)
        {
            if (buffer == null || buffer.Length < count)
                buffer = new Vector3[count];
        }

        /// <summary>The events of the whole path played as one segment.</summary>
        private protected abstract PathRuntimeEvent[] WholeRouteEvents { get; }

        /// <summary>Rebuilds after a setting changed, unless the provider was never asked to build.</summary>
        private protected void RebuildIfRequested()
        {
            if (_buildRequested)
                Rebuild();
        }

        private protected void ThrowIfNotReady()
        {
            if (!IsReady)
                throw new InvalidOperationException($"{GetType().Name} '{name}' is not built and ready.");
        }

        /// <summary>
        /// A destroyed provider stops every playback and queue that uses it.
        /// An override calls this base method.
        /// </summary>
        protected virtual void OnDestroy()
        {
            _destroyed = true;
            MarkUnavailable();
        }

        /// <summary>
        /// Takes the publication out of use without logging, because a provider
        /// this one depends on already reported why.
        /// </summary>
        private protected void MarkUnavailable()
        {
            MarkFailed();
            NotifyUnavailable();
        }

        // A follower or a sequence that uses this path must hear it went away.
        private void NotifyUnavailable()
        {
            if (!_wasReady)
                return;
            _wasReady = false;
            PathProviderUtility.RaisePathChanged(PathChanged);
        }

        private void Publish(bool definitionChanged)
        {
            _revision++;
            if (definitionChanged)
                _definitionRevision++;
            _route = null;
            PathProviderUtility.RaisePathChanged(PathChanged);
        }
    }
}
