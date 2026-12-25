using UnityEngine;

namespace MultiRaftCore.Core
{
    /// <summary>
    /// Attached to each ship's lockedPivot and core rig GameObjects so any descendant
    /// transform can resolve its owning ship via GetComponentInParent&lt;ShipMarker&gt;().
    /// </summary>
    public sealed class ShipMarker : MonoBehaviour
    {
        public ushort ShipId;
    }
}
