using System;
using System.Threading;
using Unity.Jobs;
using UnityEngine;

namespace Common.FlowField
{
    internal enum FlowFieldVolumeBakeValidationStatus
    {
        Pending = 0,
        Valid = 1,
        Invalid = 2,
        Cancelled = 3,
    }

    /// <summary>
    /// Cooperative structural validator shared by editor display checks and
    /// the synchronous callers that need the same payload rules.  A call to
    /// Step performs bounded cell work or bounded graph work and can resume
    /// without walking an already confirmed path again. It reads the payload
    /// in place and keeps only its own state arrays. The Topology every open
    /// cell must have comes from the solve's Burst job, which may run across
    /// editor frames with the payload pinned: Dispose or Cancel waits for it.
    /// </summary>
    internal sealed class FlowFieldVolumeBakeValidator : IDisposable
    {
        private enum Phase
        {
            Metadata,
            Topology,
            Cells,
            Graph,
            Complete,
        }

        private const float DirectionToleranceSqr = 0.00000001f;

        private readonly FlowFieldGridSpace _expectedGrid;
        private FlowFieldVolumeBakePayload _payload;
        private byte[] _graphState;
        private int[] _path;
        // The Topology each open cell must have, from the solve's topology job.
        private uint[] _expectedTopology;
        private FlowFieldPinnedArrays _topologyPins;
        private int[] _topologyCancel;
        private JobHandle _topologyHandle;
        private bool _topologyRunning;
        private int _cellCursor;
        private int _graphCursor;
        private int _pathCount;
        private int _currentNode = -1;
        private int _anchorCount;
        private Phase _phase;
        private FlowFieldVolumeBakeValidationStatus _status;
        private string _error;

        internal FlowFieldVolumeBakeValidationStatus Status => _status;
        internal bool IsComplete => _status == FlowFieldVolumeBakeValidationStatus.Valid
            || _status == FlowFieldVolumeBakeValidationStatus.Invalid
            || _status == FlowFieldVolumeBakeValidationStatus.Cancelled;
        internal bool IsValid => _status == FlowFieldVolumeBakeValidationStatus.Valid;
        internal string Error => _error;
        internal float Progress
        {
            get
            {
                if (_status == FlowFieldVolumeBakeValidationStatus.Valid)
                    return 1f;
                if (_status == FlowFieldVolumeBakeValidationStatus.Invalid
                    || _status == FlowFieldVolumeBakeValidationStatus.Cancelled)
                    return _phase == Phase.Metadata ? 0f : 1f;
                int count = Math.Max(1, _expectedGrid.CellCount);
                if (_phase == Phase.Metadata)
                    return 0f;
                if (_phase == Phase.Topology)
                    return 0.05f;
                if (_phase == Phase.Cells)
                    return 0.05f + 0.7f * _cellCursor / count;
                if (_phase == Phase.Graph)
                    return 0.75f + 0.25f * _graphCursor / count;
                return 0f;
            }
        }

        internal FlowFieldVolumeBakeValidator(
            FlowFieldVolumeBakeData asset,
            FlowFieldGridSpace expectedGrid)
        {
            _expectedGrid = expectedGrid;
            if (asset == null)
            {
                Initialize(default, invalidReason: "Volume3D Bake arrays are missing.");
                return;
            }
            Initialize(asset.Payload);
        }

        internal FlowFieldVolumeBakeValidator(
            in FlowFieldVolumeBakePayload payload,
            FlowFieldGridSpace expectedGrid)
        {
            _expectedGrid = expectedGrid;
            Initialize(payload);
        }

        internal static bool ValidatePayload(
            in FlowFieldVolumeBakePayload payload,
            FlowFieldGridSpace expectedGrid,
            out string reason)
        {
            using (FlowFieldVolumeBakeValidator validator =
                new FlowFieldVolumeBakeValidator(payload, expectedGrid))
            {
                while (!validator.IsComplete)
                    validator.Step(4096, 64, waitForTopology: true);
                reason = validator.Error;
                return validator.IsValid;
            }
        }

        private void Initialize(
            in FlowFieldVolumeBakePayload payload,
            string invalidReason = null)
        {
            _payload = payload;
            _graphState = null;
            _path = null;
            _expectedTopology = null;
            _cellCursor = 0;
            _graphCursor = 0;
            _pathCount = 0;
            _currentNode = -1;
            _anchorCount = 0;
            _phase = Phase.Metadata;
            _status = FlowFieldVolumeBakeValidationStatus.Pending;
            _error = string.Empty;

            if (!string.IsNullOrEmpty(invalidReason))
            {
                _phase = Phase.Complete;
                _status = FlowFieldVolumeBakeValidationStatus.Invalid;
                _error = invalidReason;
                return;
            }
            if (!_payload.HasArrays)
            {
                _phase = Phase.Complete;
                _status = FlowFieldVolumeBakeValidationStatus.Invalid;
                _error = "Volume3D Bake arrays are missing.";
                return;
            }

            if (_payload.Blocked.Length > FlowFieldLayoutUtility.MaxVolumeCellCount)
            {
                _phase = Phase.Complete;
                _status = FlowFieldVolumeBakeValidationStatus.Invalid;
                _error = $"Volume3D Bake contains more than {FlowFieldLayoutUtility.MaxVolumeCellCount.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} cells.";
                return;
            }

            _graphState = new byte[_payload.Blocked.Length];
            _path = new int[_payload.Blocked.Length];
        }

        internal void Cancel()
        {
            StopTopology();
            if (IsComplete)
                return;
            _phase = Phase.Complete;
            _status = FlowFieldVolumeBakeValidationStatus.Cancelled;
            _error = "Volume3D Bake validation was cancelled.";
        }

        /// <summary>
        /// One bounded piece of work. The topology job runs on worker threads;
        /// a step returns while it runs unless <paramref name="waitForTopology"/>.
        /// </summary>
        internal void Step(int cellBudget = 4096, int graphBudget = 64, bool waitForTopology = false)
        {
            if (IsComplete)
                return;
            cellBudget = Math.Max(1, cellBudget);
            graphBudget = Math.Max(1, graphBudget);

            if (_phase == Phase.Metadata && !StepMetadata())
                return;
            if (_phase == Phase.Topology && !StepTopology(waitForTopology))
                return;
            if (_phase == Phase.Cells && !StepCells(cellBudget))
                return;
            if (_phase == Phase.Graph)
                StepGraph(graphBudget);
        }

        private bool StepMetadata()
        {
            if (!ValidateMetadata(out string metadataError))
            {
                Fail(metadataError);
                return false;
            }
            _phase = Phase.Topology;
            return true;
        }

        private unsafe bool StepTopology(bool wait)
        {
            if (!_topologyRunning)
            {
                _expectedTopology = new uint[_payload.Blocked.Length];
                _topologyCancel = new int[1];
                _topologyPins = new FlowFieldPinnedArrays(3);
                try
                {
                    FlowFieldVolumeSolveData data = FlowFieldVolumeSolveData.ForTopology(
                        _topologyPins.Pin(_payload.Blocked),
                        _topologyPins.Pin(_expectedTopology),
                        _topologyPins.Pin(_topologyCancel),
                        _expectedGrid);
                    _topologyHandle = data.ScheduleTopology();
                }
                catch
                {
                    _topologyPins.Release();
                    throw;
                }
                _topologyRunning = true;
            }
            if (!wait && !_topologyHandle.IsCompleted)
                return false;
            FinishTopology();
            _phase = Phase.Cells;
            return true;
        }

        private void FinishTopology()
        {
            _topologyHandle.Complete();
            _topologyRunning = false;
            _topologyPins.Release();
        }

        // The job reads the payload in place: stop it before the validator lets go.
        private void StopTopology()
        {
            if (!_topologyRunning)
                return;
            Volatile.Write(ref _topologyCancel[0], 1);
            FinishTopology();
        }

        private bool StepCells(int cellBudget)
        {
            int processed = 0;
            while (_cellCursor < _payload.Blocked.Length && processed < cellBudget)
            {
                if (!ValidateCell(_cellCursor, out string cellError))
                {
                    Fail(cellError);
                    return false;
                }
                _cellCursor++;
                processed++;
            }

            if (_cellCursor < _payload.Blocked.Length)
                return false;
            _expectedTopology = null;
            if (_payload.Metadata.HasGoal && _anchorCount != 1)
            {
                Fail($"Volume3D Bake must contain exactly one Goal anchor; found {_anchorCount}.");
                return false;
            }
            if (!_payload.Metadata.HasGoal && _anchorCount != 0)
            {
                Fail("Volume3D Bake without a Goal contains an anchor.");
                return false;
            }
            _phase = Phase.Graph;
            return true;
        }

        private void StepGraph(int graphBudget)
        {
            int graphSteps = 0;
            while (_graphCursor < _payload.NextCells.Length && graphSteps < graphBudget)
            {
                if (_currentNode < 0)
                {
                    while (_graphCursor < _payload.NextCells.Length
                        && !IsDirectedCell(_graphCursor))
                        _graphCursor++;
                    if (_graphCursor >= _payload.NextCells.Length)
                        break;
                    if (_graphState[_graphCursor] == 2)
                    {
                        _graphCursor++;
                        continue;
                    }
                    _currentNode = _graphCursor;
                    _pathCount = 0;
                }

                if (_currentNode == _payload.Metadata.ResolvedGoalIndex)
                {
                    ConfirmPath();
                    _graphCursor++;
                    _currentNode = -1;
                    graphSteps++;
                    continue;
                }
                if (_currentNode < 0 || _currentNode >= _payload.NextCells.Length
                    || _payload.Blocked[_currentNode]
                    || _payload.NextCells[_currentNode] < 0)
                {
                    Fail(DescribeCell(_currentNode, "directed path does not reach the Goal anchor"));
                    return;
                }
                if (_graphState[_currentNode] == 1)
                {
                    Fail(DescribeCell(_currentNode, "directed path contains a cycle"));
                    return;
                }
                if (_graphState[_currentNode] == 2)
                {
                    ConfirmPath();
                    _graphCursor++;
                    _currentNode = -1;
                    graphSteps++;
                    continue;
                }

                _graphState[_currentNode] = 1;
                _path[_pathCount++] = _currentNode;
                _currentNode = _payload.NextCells[_currentNode];
                graphSteps++;
            }

            if (_graphCursor >= _payload.NextCells.Length && _currentNode < 0)
            {
                _phase = Phase.Complete;
                _status = FlowFieldVolumeBakeValidationStatus.Valid;
                _error = string.Empty;
            }
        }

        public void Dispose()
        {
            StopTopology();
            _graphState = null;
            _path = null;
            _expectedTopology = null;
        }

        private bool ValidateMetadata(out string reason)
        {
            FlowFieldVolumeBakeMetadata metadata = _payload.Metadata;
            if (!metadata.TryValidate(out reason))
                return false;
            if (!metadata.MatchesGrid(_expectedGrid))
            {
                reason = "Volume3D Bake metadata does not match the grid.";
                return false;
            }
            int count = _expectedGrid.CellCount;
            if (!_payload.HasCellCount(count))
            {
                reason = "Volume3D Bake arrays do not match the grid.";
                return false;
            }
            if (metadata.HasGoal && _payload.Blocked[metadata.ResolvedGoalIndex])
            {
                reason = DescribeCell(metadata.ResolvedGoalIndex, "Goal index points to a blocked cell");
                return false;
            }
            return true;
        }

        private bool ValidateCell(int index, out string reason)
        {
            reason = string.Empty;
            bool blocked = _payload.Blocked[index];
            uint topology = _payload.TopologyMasks[index];
            Vector3 direction = _payload.Directions[index];
            Vector3 escape = _payload.EscapeDirections[index];
            float speed = _payload.Speeds[index];
            int next = _payload.NextCells[index];
            FlowFieldGoalFlags flags = _payload.GoalFlags[index];

            if (!FlowFieldGridSpace.IsFinite(direction)
                || !FlowFieldGridSpace.IsFinite(escape)
                || !FlowFieldGridSpace.IsFinite(speed)
                || speed < 0f
                || next < FlowFieldNextCell.Min
                || next >= _payload.Blocked.Length
                || (flags & ~(FlowFieldGoalFlags.Directed
                    | FlowFieldGoalFlags.Anchor
                    | FlowFieldGoalFlags.Unreachable)) != 0
                || !FlowFieldVectorUtility.IsUnitOrZero(escape))
            {
                reason = DescribeCell(index, "invalid numeric, sentinel, flags, or escape direction");
                return false;
            }

            if (blocked)
            {
                if (topology != 0u
                    || flags != FlowFieldGoalFlags.None
                    || next != FlowFieldNextCell.Blocked
                    || direction != Vector3.zero
                    || speed != 0f)
                    reason = DescribeCell(index, "blocked cell contains navigable output");
                return string.IsNullOrEmpty(reason);
            }

            FlowFieldGridSpace expectedGrid = _expectedGrid;
            expectedGrid.FromFlatIndex(index, out int x, out int y, out int z);
            uint openSteps = _expectedTopology[index];
            if (topology != openSteps)
            {
                reason = DescribeCell(
                    index,
                    $"Topology 0x{topology:X7} differs from its open steps 0x{openSteps:X7}");
                return false;
            }

            if (next == FlowFieldNextCell.Blocked)
            {
                reason = DescribeCell(index, "open cell uses the blocked sentinel");
                return false;
            }
            if (next == FlowFieldNextCell.Unreachable)
            {
                if (flags != FlowFieldGoalFlags.Unreachable
                    || direction != Vector3.zero
                    || speed != 0f)
                    reason = DescribeCell(index, "unreachable cell is not stopped");
                return string.IsNullOrEmpty(reason);
            }
            if (next == FlowFieldNextCell.DefaultDirection)
            {
                if (flags != FlowFieldGoalFlags.None
                    || direction.sqrMagnitude <= FlowFieldVectorUtility.DirectionEpsilonSqr
                    || Mathf.Abs(direction.magnitude - 1f) > 0.001f
                    || Mathf.Abs(speed - 1f) > 0.001f)
                    reason = DescribeCell(index, "default cell is inconsistent");
                return string.IsNullOrEmpty(reason);
            }
            if (next == index)
            {
                _anchorCount++;
                if (!_payload.Metadata.HasGoal
                    || index != _payload.Metadata.ResolvedGoalIndex
                    || direction != Vector3.zero
                    || speed != 0f
                    || flags != (FlowFieldGoalFlags.Directed | FlowFieldGoalFlags.Anchor))
                    reason = DescribeCell(index, "non-goal anchor");
                return string.IsNullOrEmpty(reason);
            }

            // Topology matches the open steps, so its bit says whether NextCell is one.
            expectedGrid.FromFlatIndex(next, out int nx, out int ny, out int nz);
            int directionIndex = FlowFieldNeighborUtility.FindDirectionIndex(nx - x, ny - y, nz - z);
            if (directionIndex < 0 || (topology & (1u << directionIndex)) == 0u)
            {
                reason = DescribeCell(index, "NextCell is not a traversable neighbor or cuts through a blocked diagonal corner");
                return false;
            }
            Vector3 expectedDirection = new Vector3(nx - x, ny - y, nz - z).normalized;
            if ((direction - expectedDirection).sqrMagnitude > DirectionToleranceSqr
                || flags != FlowFieldGoalFlags.Directed
                || direction.sqrMagnitude <= FlowFieldVectorUtility.DirectionEpsilonSqr
                || Mathf.Abs(direction.magnitude - 1f) > 0.001f
                || Mathf.Abs(speed - 1f) > 0.001f)
            {
                reason = DescribeCell(index, "directed cell is inconsistent with NextCell");
                return false;
            }
            return true;
        }

        private bool IsDirectedCell(int index)
            => !_payload.Blocked[index]
                && _payload.NextCells[index] >= 0
                && _payload.NextCells[index] != index;

        private void ConfirmPath()
        {
            for (int index = 0; index < _pathCount; index++)
                _graphState[_path[index]] = 2;
            _pathCount = 0;
        }

        private void Fail(string reason)
        {
            StopTopology();
            _phase = Phase.Complete;
            _status = FlowFieldVolumeBakeValidationStatus.Invalid;
            _error = string.IsNullOrEmpty(reason) ? "Volume3D Bake is invalid." : reason;
        }

        private string DescribeCell(int index, string reason)
        {
            if (index < 0 || index >= _payload.Blocked.Length)
                return $"Volume3D Bake cell index {index} is invalid: {reason}.";
            _expectedGrid.FromFlatIndex(index, out int x, out int y, out int z);
            return $"Volume3D Bake cell {index} ({x}, {y}, {z}) is invalid: {reason}.";
        }
    }
}
