namespace Common.FlowField.Tests
{
    /// <summary>
    /// Reads of runtime internals that only the tests need, kept here so the
    /// runtime carries no test-only members.
    /// </summary>
    internal static class FlowFieldInternalReads
    {
        /// <summary>The session of an additional agent type; 0 is the first type after Default.</summary>
        internal static FlowFieldSession AgentSession(this FlowFieldManager manager, int index)
            => manager.WorldSession(index + 1);

        /// <summary>The border an area shares with another area; null when they do not touch.</summary>
        internal static FlowFieldWorldBorder BorderWith(this FlowFieldWorldArea area, FlowFieldWorldArea other)
        {
            foreach (FlowFieldWorldBorder border in area.Borders)
            {
                if (ReferenceEquals(border.Other, other))
                    return border;
            }
            return null;
        }
    }
}
