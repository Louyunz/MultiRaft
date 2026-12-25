using System;
using System.Collections.Generic;

namespace MultiRaftCore.Core
{
    /// <summary>
    /// Pure C# re-entrant scope stack used by <see cref="ShipScope"/> and covered by unit tests.
    /// Guarantees:
    /// - Fast path when stack is empty and target ship is host ship (0)
    /// - Correct nested switching back to ship 0 when inside a guest ship scope
    /// - Re-entrant depth counting without redundant swaps when re-entering the active ship
    /// - Write-back of live global mutations into the popped ship's state before restoring parent frame
    /// </summary>
    public sealed class ShipScopeStack<TState> where TState : class, new()
    {
        public interface IBackend
        {
            TState CaptureGlobals();
            void ApplyGlobals(TState state);
            void WriteBack(TState liveSnapshot, TState targetShipState);
        }

        private struct Frame
        {
            public ushort ShipId;
            public TState TargetState;
            public TState SavedPreviousGlobals;
            public int Depth;
        }

        private readonly IBackend _backend;
        private readonly List<Frame> _frames = new List<Frame>(8);

        public int FrameCount => _frames.Count;
        public ushort CurrentShipId => _frames.Count > 0 ? _frames[_frames.Count - 1].ShipId : (ushort)0;

        public ShipScopeStack(IBackend backend)
        {
            _backend = backend ?? throw new ArgumentNullException(nameof(backend));
        }

        /// <summary>
        /// Enters a scope for <paramref name="shipId"/>. Returns a token that must be passed to <see cref="Exit"/>.
        /// Token &lt; 0 means no-op fast path (stack empty and host ship 0).
        /// </summary>
        public int Enter(ushort shipId, TState targetState)
        {
            if (_frames.Count == 0 && shipId == 0)
            {
                return -1;
            }

            if (targetState == null)
            {
                return -1;
            }

            if (_frames.Count > 0)
            {
                int topIndex = _frames.Count - 1;
                Frame top = _frames[topIndex];
                if (top.ShipId == shipId)
                {
                    top.Depth++;
                    _frames[topIndex] = top;
                    return topIndex;
                }

                // Save mutations made to the currently active ship before switching away.
                TState liveBeforeSwitch = _backend.CaptureGlobals();
                _backend.WriteBack(liveBeforeSwitch, top.TargetState);

                _frames.Add(new Frame
                {
                    ShipId = shipId,
                    TargetState = targetState,
                    SavedPreviousGlobals = liveBeforeSwitch,
                    Depth = 1
                });
                _backend.ApplyGlobals(targetState);
                return _frames.Count - 1;
            }

            TState savedHost = _backend.CaptureGlobals();
            _frames.Add(new Frame
            {
                ShipId = shipId,
                TargetState = targetState,
                SavedPreviousGlobals = savedHost,
                Depth = 1
            });
            _backend.ApplyGlobals(targetState);
            return _frames.Count - 1;
        }

        public void Exit(int token)
        {
            if (token < 0 || _frames.Count == 0)
            {
                return;
            }

            int topIndex = _frames.Count - 1;
            if (token != topIndex)
            {
                // Recover gracefully if an out-of-order dispose ever occurs.
                while (_frames.Count - 1 > token && _frames.Count > 0)
                {
                    Exit(_frames.Count - 1);
                }
                topIndex = _frames.Count - 1;
                if (topIndex < 0)
                {
                    return;
                }
            }

            Frame top = _frames[topIndex];
            if (top.Depth > 1)
            {
                top.Depth--;
                _frames[topIndex] = top;
                return;
            }

            TState liveAtExit = _backend.CaptureGlobals();
            _backend.WriteBack(liveAtExit, top.TargetState);
            _frames.RemoveAt(topIndex);
            _backend.ApplyGlobals(top.SavedPreviousGlobals);
        }

        public void Clear()
        {
            _frames.Clear();
        }
    }
}
