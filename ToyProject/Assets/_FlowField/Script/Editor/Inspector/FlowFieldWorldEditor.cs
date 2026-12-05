using UnityEditor;
using UnityEngine;

namespace Common.FlowField.Editor
{
    /// <summary>
    /// The world asset's settings, then its bake: what the last bake holds
    /// and the buttons that bake the Bake Goals across the open scenes and
    /// clear the bake. Both run in Edit Mode only.
    /// </summary>
    [CustomEditor(typeof(FlowFieldWorld))]
    internal sealed class FlowFieldWorldEditor : UnityEditor.Editor
    {
        // The status looks at every Manager of the open scenes, and IMGUI
        // calls OnInspectorGUI for every event, a mouse move included. It is
        // read again at most this often, and at once after what changes it here.
        private const double StatusSeconds = 0.5d;

        private string _status;
        private MessageType _statusType;
        private double _statusTime;

        public override void OnInspectorGUI()
        {
            bool edited = DrawDefaultInspector();
            var world = (FlowFieldWorld)target;
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("World Bake", EditorStyles.boldLabel);
            // Only a Layout event takes a new text, so the box it lays out is the box it draws.
            if (_status == null
                || Event.current.type == EventType.Layout
                    && (edited || EditorApplication.timeSinceStartup - _statusTime >= StatusSeconds))
                ReadStatus(world);
            EditorGUILayout.HelpBox(_status, _statusType);
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode || targets.Length != 1))
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Bake"))
                {
                    if (FlowFieldWorldBaker.TryBake(world, out string message))
                        Debug.Log($"[FlowField] {world.name}: {message}", world);
                    else
                        Debug.LogWarning($"[FlowField] {world.name}: {message}", world);
                    // The next Layout reads what the bake left.
                    _statusTime = double.NegativeInfinity;
                    Repaint();
                }
                using (new EditorGUI.DisabledScope(world.Bake == null || world.Bake.GoalCount == 0))
                {
                    if (GUILayout.Button("Clear Bake"))
                    {
                        FlowFieldWorldBaker.Clear(world);
                        _statusTime = double.NegativeInfinity;
                        Repaint();
                    }
                }
            }
        }

        private void ReadStatus(FlowFieldWorld world)
        {
            _status = FlowFieldWorldBaker.Describe(world, out _statusType);
            _statusTime = EditorApplication.timeSinceStartup;
        }
    }
}
