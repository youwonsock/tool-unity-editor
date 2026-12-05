using UnityEngine;

namespace Common.FlowField.Samples
{
    /// <summary>
    /// Moves its Transform back and forth between two world points. The
    /// components sample puts it on the Goal and on the moving obstacle: it
    /// knows nothing of FlowField, and the FlowFieldGoalTarget or
    /// FlowFieldDynamicObstacle beside it reports each move.
    /// </summary>
    public sealed class FlowFieldSamplePatrol : MonoBehaviour
    {
        [SerializeField] private Vector3 _from;
        [SerializeField] private Vector3 _to;
        [SerializeField, Min(0f)] private float _speed = 2f;

        private float _travelled;

        // Update, so the FlowField components' LateUpdate sees the move in the same frame.
        private void Update()
        {
            float length = Vector3.Distance(_from, _to);
            if (length <= 0f)
                return;
            _travelled += _speed * Time.deltaTime;
            transform.position = Vector3.Lerp(_from, _to, Mathf.PingPong(_travelled, length) / length);
        }
    }
}
