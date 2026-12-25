# MultiRaftCore

BepInEx + Harmony mod for *Raft* implementing the **v2 ShipScope** multi-raft architecture described in [multi-raft-naval-warfare-design.md](multi-raft-naval-warfare-design.md).

## Implemented Milestones
- **M0 (Cloning & Diagnostics)**:
  - `SceneHierarchyDumper` exports the live Raft rig hierarchy and `GameManager` / `ComponentManager` references to `<BepInExRoot>/MultiRaft_HierarchyDump.txt`.
  - `ShipFactory` clones the vanilla Raft rig (supporting both unified-root and split-root hierarchies), resets cloned state safely, restores `ComponentManager<T>` snapshots, and optionally spawns a 4x4 starter foundation grid.
  - `WorldShiftPatches` isolates `Raft.OnWorldShift` for cloned ships so global water/follow-parent/buoyancy are not double-shifted.
- **M1 (Independent Piloting & Networking)**:
  - `ShipScope` swaps all verified vanilla global static states (`BlockCreator.lockedBuildPivot`, `ComponentManager<Raft/RaftBounds/RaftCollisionManager/BlockCollisionConsolidator>`, `RaftVelocityManager.*`, `Sail.AllSails`, `RaftWeightManager.raftBounds`, `Raft.direction`, `Anchor_Throwable_Stand.raft`, `EngineControls.*`) with re-entrant nesting, write-back, and exception safety.
  - `PhysicsPatches` and `ComponentRoutingPatches` scope `Raft.FixedUpdate/Update`, `RaftVelocityManager.Update` (>10° motor recalc for guest ships), `MotorWheel.Update`, component removal, sails, anchors, engine controls, and `RGD_Block` / `RGD_Anchor*` restore.
  - `MrNetTransport` uses silent `Message_IngameChat` packets (`\u0001MRNET|`) for ship table, ship transforms (reusing vanilla `Message_Raft` interpolation), chunked `ObjectIndex -> shipId` maps, and player boarding sync.
- **M2 (Free Building, Demolishing & Boarding)**:
  - `PlaceBlockMessageExt` appends a 2-byte `ushort shipId` trailer to `Message_BlockCreator_PlaceBlock.SerializeFast/DeserializeFast` (covering `DetailPlank` via base call).
  - `BuildPatches` handles local aim raycasting, ghost block reparenting, `CreateBlock` / `UpgradeBlock` / `Deserialize` scoping, and `ObjectIndex -> shipId` registration.
  - `BoundsAndColliderPatches` isolates `RaftBounds` events, forwards `RemovedWalkableBlocks` to guest ships, blocks guest blocks from the host `BlockCollisionConsolidator`, and optionally filters cross-ship `GizmoBox` stability checks.
  - `BoardingPatches` updates `PersonController.lockedPivot` for local (alive and dead) and remote players, plus §9 systems (`PaintBrush`, `Bed`, `RGD_Player`).
- **M3 (Persistence, Join-in-Progress & Exploration)**:
  - `SidecarStorage` persists `<world>.multiraft` alongside vanilla saves (both `*-Latest` backup and world root) and restores guest ships + index map before vanilla block restoration.
  - Join-in-progress sync sends `SHIP_TBL`, `IDX_MAP`, and `P_SHIP` ahead of world blocks, with client-side out-of-order reparenting fallback.
  - `ChunkManagerPatches` computes nearest-ship XZ distance for island loading/unloading while keeping chunk generation anchored to the host ship.
- **M4 / M5 Foundation**:
  - `MrNetCodec` includes an 8 KB chunker/reassembler (`BP_CHUNK`) for future cross-world ship transfers.
  - `ShipRegistry` exposes `GetShipId`, `GetShip`, `GetShipPivot`, `WorldToShipLocal`, `ShipLocalToWorld`, and `GetActiveShips` for `IndustrialRaft` (`ShipContextCompat`).

## Build & Test

Requires the .NET SDK (for Roslyn `csc.dll`) and a local *Raft* installation with BepInEx.

```powershell
# Compile without deploying to BepInEx/plugins
powershell -ExecutionPolicy Bypass -File scripts/build.ps1 -NoDeploy

# Compile and deploy to <RaftDir>\BepInEx\plugins\MultiRaftCore.dll
powershell -ExecutionPolicy Bypass -File scripts/build.ps1 -RaftDir "D:\Program Files (x86)\Steam\steamapps\common\Raft"

# Run pure-C# unit tests
powershell -ExecutionPolicy Bypass -File scripts/test.ps1
```

## In-Game Debug Overlay
Press **F7** (configurable in `BepInEx/config/com.multiraft.core.cfg`) to toggle the MultiRaft debug window:
- **Dump Raft Hierarchy**
- **Spawn Guest Ship (4x4)**
- **Spawn Empty Guest Ship**
- **Sync Ships Now**
- Live telemetry table of all active ships and local boarding/aim state.
