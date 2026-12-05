namespace Common.FlowField.Tests
{
    /// <summary>Categories a fixture carries besides the one named after its folder.</summary>
    internal static class FlowFieldTestCategories
    {
        /// <summary>
        /// A fixture that never enters Play Mode and waits for no Editor bake,
        /// so the whole category runs in a few minutes
        /// (Tools/run-flowfield-tests.sh --fast).
        /// </summary>
        internal const string Fast = "Fast";
    }
}
