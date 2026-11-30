using System.Runtime.CompilerServices;

// The recorder's own editor assembly saves takes, so it sees the take and exporter internals.
[assembly: InternalsVisibleTo("Common.OptimizeTool.PhysicsRecording.Editor")]
// The tests build takes directly to check key reduction against the saved clip.
[assembly: InternalsVisibleTo("Common.OptimizeTool.Tests")]
