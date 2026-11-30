using UnityEngine;

namespace Common.OptimizeTool.Tests
{
    /// <summary>A gameplay script that requires a Rigidbody, so stripping must remove it before the body.</summary>
    [RequireComponent(typeof(Rigidbody))]
    public sealed class BodyDrivenScript : MonoBehaviour
    {
    }
}
