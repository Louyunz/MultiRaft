# 多木筏联机与重工海战系统 — 技术开发设计文档 v2（ShipScope 状态切换版）

> **定位**：面向《Raft》（BepInEx + Harmony）的多木筏同屏、双船自由建拆、结伴探岛框架，以及与《木筏重工》（`IndustrialRaft v0.5.0`）的舰载海战适配。
> **v2 核心思路**：**不做去单例化改写**。每艘船都是一套**克隆出来的原版木筏组件**（`Raft` + 刚体 + `Buoyancy` + `RaftBounds` + `RaftCollisionManager`），原版代码一行不改；只在“进入某艘船的代码”时，用 `ShipScope` 把原版的全局静态状态**临时换成这艘船的**，退出时还原。
> **依据**：本文所有类名、字段名、调用点均已对照本地反编译源码 `raftserver/decompiled/Assembly-CSharp` 核实（文中附行号链接）。v1 原文备份于 [multi-raft-naval-warfare-design.v1.md](file:///c:/Users/77578/.gemini/antigravity/scratch/MultiRaft/multi-raft-naval-warfare-design.v1.md)。

---

## 0. v2 相对 v1 的主要变化

| 项目 | v1 | v2 |
| :--- | :--- | :--- |
| 原版单例处理 | 8 个类改写为按 `shipId` 路由 | **0 个类改写**；统一用 `ShipScope` 换入/换出全局状态 |
| 隐形锚点 | 原版 `Raft` 降级为隐形锚点，跟随双船中点 | **取消**。房主船就是原版 `Raft`，保持 100% 原样；客机船是克隆体 |
| 船体物理 | 为每船驱动独立物理循环 | **直接运行原版 `Raft.FixedUpdate`**，包在 `ShipScope` 里 |
| `placedBlocks` | 按船拆分 | **保持全局一份**（原因见 §4.1） |
| 方块归属 | 依赖上下文推断 | `ShipMarker` 父节点判定 + `ObjectIndex → shipId` 映射表 |
| 跨世界带船 | 蓝图 + 完整 `ObjectIndex` 重映射 | 用原版 `CreateBlock` 逐块重建，索引由房主自然重新分配；只有重工快照需要映射表 |
| 综合难度 | 4.6 / 5 | **约 3.2 / 5** |

---

## 1. 总体架构

```mermaid
flowchart TD
    subgraph Core["MultiRaftCore (底座 Mod)"]
        Reg["ShipRegistry\nshipId -> ShipInstance\nObjectIndex -> shipId 映射"]
        Scope["ShipScope\n全局静态状态换入/还原 (可嵌套)"]
        Factory["ShipFactory\n克隆原版木筏组件"]
        Entry["入口补丁\nCreateBlock / RestoreBlock / 部件注册 / 锚 / 玩家登船"]
        Net["MRNET 通道\n船位同步 / 船表 / 玩家所在船"]
        Save["Sidecar 存档\n<world>.multiraft"]
    end

    subgraph Ships["场景内的船"]
        Host["shipId 0: 原版 Raft (房主船)\n完全不改"]
        Guest["shipId 1..N: 克隆 Raft 组件\nRaft + Rigidbody + Buoyancy + RaftBounds + RaftCollisionManager"]
    end

    Factory --> Guest
    Entry --> Scope
    Scope --> Host
    Scope --> Guest
    Reg --> Scope
    Net --> Guest
    Save --> Reg

    subgraph IR["IndustrialRaft 适配层"]
        Compat["ShipContextCompat"]
    end
    Compat --> Reg
```

- **房主船（`shipId = 0`）**：场景里原有的那套木筏，`ComponentManager<T>.Value` 的“默认值”永远指向它。不在任何 `ShipScope` 内时，所有原版代码的行为与原版完全一致。
- **客机船（`shipId ≥ 1`）**：由 `ShipFactory` 克隆出的同构组件。平时它们的全局状态存放在各自的 `ShipState` 容器里；只有进入 `ShipScope(ship)` 时才被换进原版静态字段。

---

## 2. 核心机制：`ShipScope` 全局状态切换

### 2.1 已核实的需切换全局状态清单

| 全局状态 | 来源 | 被谁读取 |
| :--- | :--- | :--- |
| `BlockCreator.lockedBuildPivot`（`private static Transform`） | [BlockCreator.cs#L168](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/BlockCreator.cs#L168) | `CreateBlock` 实例化父节点 [#L918](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/BlockCreator.cs#L918)、`WorldToLocalLockedPivot` [#L734](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/BlockCreator.cs#L734)、虚影方块 [#L791](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/BlockCreator.cs#L791) |
| `ComponentManager<Raft>.Value` | [Raft.cs#L104](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/Raft.cs#L104) | 锚（`Anchor_Stationary`、`RGD_AnchorStationary/Throwable`）、帆、`RaftVelocityManager.Start` 等 18 个文件 |
| `ComponentManager<RaftBounds>.Value` | [RaftBounds.cs#L72](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/RaftBounds.cs#L72) | `RemoveBlockCoroutine` 更新边界 [BlockCreator.cs#L529](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/BlockCreator.cs#L529)、`CreateEndMessage` |
| `ComponentManager<RaftCollisionManager>.Value` | [RaftCollisionManager.cs#L40](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/RaftCollisionManager.cs#L40) | `BlockCreator.CreateBlock` 缓存 |
| `ComponentManager<BlockCollisionConsolidator>.Value` | [BlockCollisionConsolidator.cs#L133](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/BlockCollisionConsolidator.cs#L133) | `Block.OnFinishedPlacement` **有判空** [Block.cs#L214](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/Block.cs#L214) → 客机船 scope 内设为 `null` 即可让方块保留自身碰撞体 |
| `RaftVelocityManager` 的 `steeringWheels`、`motors`、`raft`、`motorDirection`、`motorStrength`、`extraMotorStrength`、`motorSpeed` | [RaftVelocityManager.cs#L7-L21](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/RaftVelocityManager.cs#L7-L21) | `Raft.FixedUpdate`、`MotorWheel.Update` |
| `Sail.AllSails` | [Sail.cs#L11](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/Sail.cs#L11) | `Raft.FixedUpdate` [Raft.cs#L217](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/Raft.cs#L217) |
| `RaftWeightManager.raftBounds`（`private static`） | [RaftWeightManager.cs#L5](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/RaftWeightManager.cs#L5) | `FoundationWeight` → `MotorWheelWeightStrength` |

**刻意不切换的全局状态**：
- `BlockCreator.placedBlocks`：保持全局，原因见 §4.1。
- `BlockCreator.FoundationCount / MaxHeight / FloorCount`：只用于音效大小与 `RaftCollisionManager` 楼层数上限（取全局最大值是保守安全的）。

### 2.2 实现要点

```csharp
public readonly struct ShipScope : IDisposable
{
    // 用 AccessTools.StaticFieldRefAccess 生成 ref 访问器，每次切换只是十几次字段赋值，无反射开销
    public static ShipScope Enter(ShipInstance ship);   // 压栈：保存当前值 → 写入 ship.State
    public void Dispose();                              // 出栈：把当前值写回 ship.State（保留期间的修改）→ 还原上一层
}
```

1. **可嵌套**：内部维护栈；同一艘船重复进入时直接计数，不重复交换。
2. **写回**：退出时把静态字段的当前值写回该船 `ShipState`，因为 `RecalculateMotors` 等会在 scope 内修改 `motorDirection/motorSpeed`。
3. **异常安全**：所有补丁一律用 `HarmonyPrefix` 进入 + `HarmonyFinalizer` 退出。
4. **禁止跨帧持有**：协程（如 [`RemoveBlockCoroutine`](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/BlockCreator.cs#L518)）中间会 `yield`，不能整体包 scope，只能在其内部的同步调用点各自进入。
5. **房主船**：`shipId = 0` 时 `Enter` 直接返回空 scope（零开销）。

### 2.3 船只归属判定

- 每艘船的 `lockedPivot` 上挂 `ShipMarker { ushort shipId }`；房主船在读档完成时补挂。
- `ShipRegistry.GetShip(Transform t)` = `t.GetComponentInParent<ShipMarker>()`，对方块、部件、玩家脚下碰撞体通用。
- 对**尚未实例化**的方块（读档、入房同步），用 `Dictionary<uint blockObjectIndex, ushort shipId>` 查表。

---

## 3. 船体：克隆原版木筏组件，直接运行原版物理

### 3.1 已核实的原版木筏结构

| 组件 | 职责 | 关键事实 |
| :--- | :--- | :--- |
| `Raft` | 推进、转向、抛锚、限速；非房主端做网络插值 | `body`（Rigidbody）与 `buoyancy` 为 `SerializeField` [Raft.cs#L40-L44](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/Raft.cs#L40-L44)；`FixedUpdate` 仅房主端运行 [#L206](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/Raft.cs#L206)；`Raft.transform` 每帧向 `body` 位置插值 [#L163-L165](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/Raft.cs#L163-L165) |
| `RaftCollisionManager` | 挂在刚体上；按地基网格生成合并 `BoxCollider`；把刚体 Y 固定到浮力中心 | 冻结 X/Z 旋转 [#L55-L56](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/RaftCollisionManager.cs#L55-L56)；订阅**自己**的 `raftBounds`（`SerializeField`）；`blockParent` 为 `SerializeField` |
| `Buoyancy` | 5 个采样点算倾角，驱动 `rotatePivot` 旋转；`lockedPivot` 挂在 `rotatePivot` 下 | 引用**自己**的 `raftBounds/lockedPivot/rotatePivot`（全是 `SerializeField`）[Buoyancy.cs#L13-L35](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/Buoyancy.cs#L13-L35)，**天然可多实例** |
| `RaftBounds` | 统计可行走方块、地基数、包围盒 | `Awake` 覆写单例并订阅全局 `PlaceBlockCallStack` [#L70-L74](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/RaftBounds.cs#L70-L74) |
| `BlockCollisionConsolidator` | 把玩家附近方块的碰撞体烘焙成一个 `MeshCollider` | `OnEnable` 覆写单例并吞入**全部** `placedBlocks` [#L131-L142](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/BlockCollisionConsolidator.cs#L131-L142) |

结论：除 `RaftBounds`/`Consolidator` 的单例注册外，这套组件之间全部是实例级 `SerializeField` 互相引用，**整体克隆后会自动指向克隆体自身**。两船之间的物理碰撞由各自刚体上的 `BoxCollider` 自动完成。

### 3.2 `ShipFactory` 克隆流程

```text
1. holder = new GameObject("MR_Spawn") 并 SetActive(false)        // 在非激活父节点下实例化，克隆体 Awake/OnEnable 暂不执行
2. hostLockedPivot.SetParent(null)                                // 临时摘下房主方块与玩家，避免被一起克隆（原版 Buoyancy.RefreshChildrenToHolderPosition 也这么做）
3. clone = Instantiate(raftRigRoot, holder.transform)
4. hostLockedPivot 还原父节点与本地位姿
5. 清理克隆体：
   - 销毁克隆出的 BlockCollisionConsolidator，并把 Raft.blockCollisionConsolidator 置空
   - 销毁 RaftCollisionManager 下克隆出来的池化 BoxCollider 子物体
   - 在 rotatePivot 下新建空 lockedPivot，挂 ShipMarker；用 AccessTools 重新指向 Buoyancy.lockedPivot 与 RaftCollisionManager.blockParent
6. 快照所有 ComponentManager<T>.Value → clone.transform.SetParent(null)（激活，触发 Awake/OnEnable）→ 还原快照
7. 设置出生位置；注册 ShipInstance 与独立的 ShipState（独立的 motors / steeringWheels / AllSails 列表）
```

> [!IMPORTANT]
> `raftRigRoot` 的确切层级（`Raft`、刚体、`Buoyancy`、`RaftBounds` 是否同根）反编译代码看不出来，需在 M0 用 UnityExplorer 导出场景层级确认。`GameManager` 上的 `raftTransform / buoyancyPivot / raftColliderParent / raftFollowParent / lockedPivot` 字段 [GameManager.cs#L38-L62](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/GameManager.cs#L38-L62) 是线索。若不同根，就分别克隆并用 AccessTools 重连 `Raft.body / Raft.buoyancy / RaftCollisionManager.body` 等字段。

### 3.3 物理循环

| 补丁点 | 处理 |
| :--- | :--- |
| `Raft.FixedUpdate`（克隆体） | Prefix `ShipScope.Enter(ship)` / Finalizer 退出。原版推进、帆、转向扭矩、锚拉扯、限速公式全部原样运行 |
| `Raft.Update`（克隆体） | 同上（`ControlSpeed`、非房主端网络插值都是实例逻辑，包 scope 只为保险） |
| `RaftVelocityManager.Update` | 原版只盯房主船旋转来触发 `RecalculateMotors` [#L69-L76](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/RaftVelocityManager.cs#L69-L76)；Postfix 对每艘客机船按同样规则（转角 > 10°）在其 scope 内调用一次 |
| `MotorWheel.Update` | 读 `MotorWheelWeightStrength` 决定耗油与动画 [MotorWheel.cs#L212-L224](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/MotorWheel.cs#L212-L224)；按引擎所属船进入 scope |
| `Raft.OnWorldShift`（克隆体） | **必须改**：原版会平移 `GameManager` 的 `buoyancy / raftFollowParent / water` [Raft.cs#L306-L318](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/Raft.cs#L306-L318)，多个实例会重复平移。克隆体改为只平移自己的 `body / transform / anchorPosition` |

### 3.4 船位网络同步

- 原版只同步房主船：`Network_Host.Serialize_Update` 发 `Message_Raft` [Network_Host.cs#L144](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/Network_Host.cs#L144)，客户端调用 `raft.SetNetworkProperties` [Raft.cs#L369](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/Raft.cs#L369)。
- 客机船：房主以同样节拍经 MRNET 发送 `(shipId, x, z, rotY, v)`，客户端构造一个 `Message_Raft` 对象（字段为 public int）后调用**克隆体的** `SetNetworkProperties`，直接复用原版插值逻辑。
- 驾驶输入不用额外处理：舵轮、引擎、帆都是 `NetworkIDManager` 网络行为，按 `ObjectIndex` 同步到房主，由房主统一模拟。

---

## 4. 建造：原版 `BlockCreator` + 入口处解析 `shipId`

### 4.1 为什么 `placedBlocks` 保持全局

以下原版逻辑都依赖“全图一份方块列表”，拆开反而要改更多地方：
- 按 `ObjectIndex` 找方块：`GetBlockByObjectIndex` [#L464](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/BlockCreator.cs#L464)、拆块消息 [#L1730](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/BlockCreator.cs#L1730)、上漆/斧拆 [Network_Player.cs#L1140](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/Network_Player.cs#L1140)。
- 入房同步把全部方块打包下发 [`GetCreateBlocksMessage`](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/BlockCreator.cs#L1611)。
- 存档遍历所有 `MonoBehaviour_ID.Serialize_Save` [SaveAndLoad.cs#L912-L943](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/SaveAndLoad.cs#L912-L943)。

而**结构坍塌检测**本身就是按世界距离 + 碰撞体判定的 [`DestroyBlock`](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/BlockCreator.cs#L604-L620)，两船分开时天然互不影响，无需拆分列表。

**真正和船有关的只有一件事：新方块挂在哪个 `lockedBuildPivot` 下、本地坐标相对谁。** 所以只需在所有 `CreateBlock` 入口解析出 `shipId` 并进入 scope。

### 4.2 `CreateBlock` 入口与 `shipId` 来源

| 入口 | 位置 | `shipId` 来源 |
| :--- | :--- | :--- |
| 本地放置（房主） | `BlockCreator.Update` [#L410-L414](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/BlockCreator.cs#L410-L414) | 本地瞄准的船（见 §4.3） |
| 本地放置（客机）→ 发给房主 | [#L416-L420](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/BlockCreator.cs#L416-L420) | 本地瞄准的船，**写进消息** |
| 收到 `BlockCreator_PlaceBlock` | [#L1659](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/BlockCreator.cs#L1659) | 消息扩展字段 |
| 收到 `PlaceBlockDetailPlank` | [#L1682](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/BlockCreator.cs#L1682) | 消息扩展字段 |
| 收到 `UpgradeBlock` | [#L1705](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/BlockCreator.cs#L1705) | **被替换方块**（`removeBlockObjectIndex`）所在的船，无需改消息 |
| 入房同步 `BlockCreator_Create` | [#L1633](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/BlockCreator.cs#L1633) | `ObjectIndex → shipId` 映射表 |
| 读档 `SaveAndLoad.RestoreBlock` | [SaveAndLoad.cs#L778-L796](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/SaveAndLoad.cs#L778-L796) | 映射表 |

**统一规则**：给 `CreateBlock` 打 Prefix，按“显式待用 shipId（来自消息或本地瞄准）→ 映射表（按 `blockObjectIndex`）→ 默认 0”的顺序解析并进入 scope；Postfix 登记 `block.ObjectIndex → shipId`。
`CreateBlock` 内部会同步调用 `OnFinishedPlacement` → `OnBlockPlaced` [Block.cs#L200-L217](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/Block.cs#L200-L217)，**引擎、舵、帆的注册都发生在 scope 内，自动进入该船自己的列表**。

> [!NOTE]
> 读档和入房同步时，`CreateBlock` 之后还会调用 `rgdBlock.RestoreBlock(block)`，其中锚等方块会调用 `ComponentManager<Raft>.Value.AddAnchor`（[RGD_AnchorStationary.cs#L140](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/RGD_AnchorStationary.cs#L140)）。因此对 `RGD_Block.RestoreBlock(Block)` 及其子类重写也要按方块所属船进入 scope。

### 4.3 本地瞄准与虚影方块

- 在本地玩家的 `BlockCreator.Update` 前，用准星射线命中的碰撞体判定瞄准的船，记为 `LocalAimShip`，整个 `Update` 包在该船 scope 内（同步执行，安全）。
- 虚影方块 `selectedBlock` 实例化在 `lockedBuildPivot` 下 [#L791](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/BlockCreator.cs#L791)；瞄准的船变化时执行 `selectedBlock.transform.SetParent(newPivot, false)`。
- 发出的放置消息里本地坐标即为相对该船 `lockedPivot` 的坐标，与 `shipId` 一起发送。

### 4.4 网络消息扩展

所有参与者都必须安装 `MultiRaftCore`，因此可以直接扩展原版消息：
- 对 `Message_BlockCreator_PlaceBlock` 与 `Message_BlockCreator_PlaceBlock_DetailPlank` 的 `SerializeFast / DeserializeFast` 打 Postfix，**在末尾追加 2 字节 `ushort shipId`**（[Message_BlockCreator_PlaceBlock.cs#L138-L159](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/Message_BlockCreator_PlaceBlock.cs#L138-L159)）。
- 给消息对象附加 `shipId` 用 `ConditionalWeakTable<Message, Box<ushort>>`，不改类定义。
- 房主收到后会原样转发（`Deserialize` 返回 `true`），扩展字段随之下发。
- `RemoveBlock` / `UpdateHealth` 按 `ObjectIndex` 定位，无需改动。

### 4.5 方块事件过滤

| 补丁点 | 处理 |
| :--- | :--- |
| `RaftBounds.OnCreateBlock`（每个实例都订阅了全局 `PlaceBlockCallStack`） | Prefix：方块所属船 ≠ 本 `RaftBounds` 所属船时跳过 |
| `RaftBounds.Initialize`（遍历全部 `placedBlocks`） | 包一层：只喂本船方块 |
| `RemoveBlockCoroutine` 只通知房主 `RaftBounds` [#L527-L530](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/BlockCreator.cs#L527-L530) | 订阅 `RemoveBlockCallStackAlways`，对每艘客机船调用其 `RemovedWalkableBlocks(list)`（原版内部已有 `Contains` 过滤） |
| 房主 `BlockCollisionConsolidator.AddBlock` 与 `OnEnable` | 过滤掉非房主船方块（客机船 scope 内 `Value = null`，正常放置已自动跳过；这里防 `OnEnable` 全量吞入） |
| `Block.IsStable`（可选） | 两船贴靠时，可过滤掉另一艘船的支撑碰撞体，防止“跨船支撑” |

客机船方块保留各自碰撞体（不进合并网格）。舰船规模较大时再考虑为客机船单独挂一个过滤版 `Consolidator`，作为性能优化项。

---

## 5. 部件注册与移除路由

| 部件 | 注册 | 移除 | 处理 |
| :--- | :--- | :--- | :--- |
| `MotorWheel` | `OnBlockPlaced → AddMotor` [#L226-L234](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/MotorWheel.cs#L226-L234) | `OnDestroy → RemoveMotor` [#L208](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/MotorWheel.cs#L208) | 注册已在 `CreateBlock` scope 内；**移除发生在协程里的 `DestroyImmediate`，不在 scope 内** → `RemoveMotor` Prefix 按引擎所属船进入 scope |
| `SteeringWheel` | `OnBlockPlaced → AddSteeringWheel` [#L131-L139](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/SteeringWheel.cs#L131-L139) | `OnDestroy → RemoveSteeringWheel` | 同上 |
| `Sail` | `OnBlockPlaced → AllSails.Add` [#L99-L106](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/Sail.cs#L99-L106) | `OnDestroy → AllSails.Remove` | `Sail.OnDestroy` 按所属船进入 scope；`Sail.Start` 缓存 `ComponentManager<Raft>.Value`，也包 scope |
| `Anchor_Stationary` / `Anchor_Throwable` | 多处直接取 `ComponentManager<Raft>.Value` 调用 `AddAnchor/RemoveAnchor` 并把锚体挂到 `raft.transform` 下 [Anchor_Stationary.cs#L252-L260](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/Anchor_Stationary.cs#L252-L260) | 同左 | 对这两个类的交互、网络反序列化、`Start/OnDestroy` 方法统一按所属船进入 scope |

> 规则可以概括为：**凡是“拿到一个方块/部件实例后会去读全局”的原版方法，就按该实例所属船进入 scope。** 同步执行的方法直接包；跨帧的协程只包其内部同步调用点。

---

## 6. 玩家登船与跳帮

- `PersonController.lockedPivot` 是**实例字段**（非静态）[PersonController.cs#L351](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/PersonController.cs#L351)，`HasRaftAsParent` 就是 `parent == lockedPivot` [#L227-L237](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/PersonController.cs#L227-L237)。
- **补丁**：`SetCorrectGroundParent(RaycastHit)` [#L842-L869](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/PersonController.cs#L842-L869) 与死亡分支 [#L533-L547](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/PersonController.cs#L533-L547) 的 Prefix：根据脚下命中物体所属船，把该玩家的 `lockedPivot` 改成那艘船的 pivot。原版随后会 `SetParent(lockedPivot)`，`HasRaftAsParent` 自然成立。切船时先 `SetParent(null)` 再挂新船，保证世界位置不跳变。
- **远端玩家**：`Message_Player_Update` 在 `RaftAsParent` 为真时发送**本地坐标** [Message_Player_Update.cs#L302-L311](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/Message_Player_Update.cs#L302-L311)，接收端挂到 `GameManager.lockedPivot` [Network_Player.cs#L767](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/Network_Player.cs#L767)。处理：玩家所在船变化时经 MRNET 广播 `(steamId, shipId)`（低频），接收端据此设置远端玩家的 `lockedPivot`，并替换上面那处 `SetParent` 的目标。
- 前提：克隆船的方块与碰撞体层级与原版相同（在 `MASK_GroundMask_Raft` 层），射线判定无需改动。

---

## 7. 存档与入房同步

- **原版存档不改**：所有方块仍经 `Serialize_Save` 写入原版存档（本地坐标相对各自船的 pivot），其他 mod 对方块存档的补丁照常生效。
- **Sidecar `<world>.multiraft`**：
  - 船表：`shipId`、`ownerSteamId`、`factionId`、刚体世界位置与朝向、锚状态。
  - 映射表：`blockObjectIndex → shipId`（只记客机船方块）。
- **读档顺序**：`SaveAndLoad.RestoreRGDGame` Prefix 先读 sidecar → `ShipFactory` 生成全部客机船 → 原版恢复方块时由 `CreateBlock` Prefix 查表落到对应船 → 最后对每艘客机船调用 `RaftBounds.Initialize`、`RaftCollisionManager.Initialize`。
- **入房同步**：房主在原版 `Serialize_Create` 之前经 MRNET 下发船表与映射表。若客户端收到方块时映射表尚未到达，先落在房主船，映射表到达后执行 `SetParent(shipPivot, false)` 纠正（本地坐标不变），并重新触发该方块的部件注册。

---

## 8. 探岛与世界原点

- **`WorldShiftManager`** 只看 `GameManager.raftTransform`（房主船）[WorldShiftManager.cs#L20-L31](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/WorldShiftManager.cs#L20-L31)。v2 **不需要隐形锚点**：原点平移跟随房主船；客机船通过各自修正后的 `OnWorldShift`（§3.3）一起平移。
- **`ChunkManager`** 的岛屿加载、卸载、生成全部以 `RaftTransform.position` 计算 [ChunkManager.cs#L147](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/ChunkManager.cs#L147)、[#L397](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/ChunkManager.cs#L397)。补丁：加载判定改为“所有船中距离最近者”；卸载距离 `RemoveDistanceFromRaft` 同样取最小值；新区块生成点（[#L434](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/ChunkManager.cs#L434)）保持跟随房主船。
- **距离软上限**：客机船与房主船距离建议 ≤ `ChunkSize`（1000m），超过时给出导航提示。

---

## 9. 其他读取 `GameManager.lockedPivot` 的原版系统

全工程约 30 个文件直接读主船 pivot。按影响分级：

| 级别 | 文件 | 处理 |
| :--- | :--- | :--- |
| 必须处理 | `Network_Player`（远端玩家挂载）、`PaintBrush`（上漆消息含 `LocalLockedPivotPosition`）、`Bed`（复活点）、`RGD_Player`（玩家存档位置） | 按所属船替换 pivot |
| 建议处理 | `PickupObjectManager`、`DropItem`、`Throwable`、`ThrowableComponent`、`ZiplinePlayer` | 掉落物、投掷物、滑索在客机船上会错位；按所属船修正 |
| 可接受 | `AI_State_Attack_Block_Shark` 等鲨鱼 AI、`Seagull`、家畜 AI、`WorldEvent_Birds` | 只攻击或停留在房主船。提供配置项，后续再扩展 |

> 其他 mod 的建筑如果直接读 `GameManager.Singleton.lockedPivot` 计算坐标，在客机船上同样会错位；需逐个兼容（《木筏重工》见 §11）。

---

## 10. 跨世界带船（简化版）

1. 客机从本地存档提取自己的 `RGD_Block` 列表（复用原版 `Serialize_Save` 产物）与 `.industrialraft` 快照（剥离 `TECH|`），压缩后按 8 KB 分片经 MRNET 上传。
2. 房主 `ShipFactory` 生成新船 → 在该船 scope 内对每个 `RGD_Block` 调用原版 `CreateBlock(..., blockObjectIndex: 0, ...)` + `RestoreBlock`。**`ObjectIndex` 由原版 `SaveAndLoad.GetUniqueObjectIndex()` 自动分配，不会冲突。**
3. 重建过程中记录 `oldObjectIndex → newObjectIndex`，只用于改写重工快照里的 `MACHINE|`、`LINK|`、`TRIP|` 引用。
4. 建好的方块经原版 `PlaceBlock` 广播给其他客户端（附 `shipId`），无需自定义建船协议。
5. 带船回家：离房时房主序列化该船现有方块与重工快照，发回客机保存（“竞技模式不覆盖”与“生存模式回写”两种策略可选）。

---

## 11. 《木筏重工》适配

改动集中在桥接层，机器核心逻辑不动（以下沿用 v1 方案，待对照 `IndustrialRaft` 源码复核）：

- **`Compat/ShipContextCompat.cs`**：无 `MultiRaftCore` 时回退为 `GameManager.Singleton.lockedPivot` 与 `shipId = 0`；检测到底座时委托给 `ShipRegistry`。
  - `ushort GetShipId(Transform node)`、`Transform GetShipPivot(Transform node)`
  - `Vector3 WorldToShipLocal(Transform node, Vector3 worldPos)`、`Vector3 ShipLocalToWorld(...)`
  - `IReadOnlyList<ShipTelemetryInfo> GetActiveShips()`
- **电网 / 流体 / 传送带**：`WorldToRaftLocal` 换成 `WorldToShipLocal`；邻接、BFS、飞线校验增加 `GetShipId(a) == GetShipId(b)`。
- **电动推进**：若通过 `RaftVelocityManager` 贡献推力，放置时已在 scope 内自动归船；若是自定义推力，改为对所属船的刚体施力（`Raft.AddForce` 是实例方法 [Raft.cs#L345](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/Raft.cs#L345)）。
- **快照**：`.industrialraft` 增加 `SHIP|` 段，或沿用按 `ObjectIndex` 记录（`ObjectIndex` 全局唯一，归属可由映射表推出）。

---

## 12. 海战设计

沿用 v1 第 5.3–5.4 节，仅调整与新架构相关的实现：

- **雷达**：`RadarShipContact` 从 `ShipRegistry` 获取船表；跳过本船 `shipId`。
- **阳离子炮反舰**：
  - 命中点 `OverlapSphere` 检索敌船方块 → 方块血量复用原版 `Block.Health / MaxHealth` 与 `UpdateHealthNetwork` [BlockCreator.cs#L491](file:///c:/Users/77578/.gemini/antigravity/scratch/raftserver/decompiled/Assembly-CSharp/BlockCreator.cs#L491)。
  - 击毁调用原版 `RemoveBlockNetwork`，自动触发原版坍塌与《木筏重工》断网跳闸。
  - 一次炮击击毁多块时，合并成一批移除，避免碰撞体反复重建。
- **平衡**：锁定告警、炮塔慢速伺服与充能前摇、目标机动散布，同 v1。

---

## 13. 风险与验证清单

| 风险 | 说明 | 应对 |
| :--- | :--- | :--- |
| 木筏组件层级未知 | §3.2 的克隆根节点需运行时确认 | M0 第一件事：用 UnityExplorer 导出层级 |
| 漏切的全局读取 | §2.1 之外如果还有静态读取，两船会串状态 | 双船同时操作对照测试；串扰时用 Harmony 调用栈日志定位 |
| 克隆时的副作用 | 克隆体 `Awake/OnEnable/Start` 中的单例注册与事件订阅 | 非激活父节点下实例化 + `ComponentManager` 快照还原；逐个检查订阅 |
| 协程内的移除路径 | `RemoveBlockCoroutine` 跨帧 | 只在同步调用点（`RemoveMotor` 等）进入 scope |
| 两船贴靠 | 坍塌检测与 `IsStable` 可能误把另一艘船当支撑 | 可选的 `IsStable` 过滤 |
| 硬编码主船 pivot 的 mod | 坐标错位 | 兼容白名单，逐个适配 |

---

## 14. 里程碑与难度

| 阶段 | 交付物 | 验收标准 |
| :--- | :--- | :--- |
| **M0：克隆一艘船** | 层级导出；`ShipFactory`；`ShipScope` 骨架；`OnWorldShift` 修正 | 场景中出现第二艘 4×4 船，随浪起伏，与房主船碰撞有反馈，世界平移后位置正确 |
| **M1：独立驾驶** | `Raft.FixedUpdate/Update`、`MotorWheel.Update`、部件注册与移除路由；船位同步 | 两船各自开船、转向、抛锚，互不影响；客户端看到两船平滑移动 |
| **M2：自由建拆与登船** | `CreateBlock` 入口；消息扩展；本地瞄准；`RaftBounds` 过滤；`PersonController` | 在航行中给客机船放原版储物柜和其他 mod 建筑、改地基、拆支撑触发坍塌；玩家跳帮登船稳定 |
| **M3：存档、入房、探岛** | Sidecar；读档顺序；入房同步；`ChunkManager` | 存档重进与中途入房后两船完全恢复；两船分头靠岛都能加载岛屿 |
| **M4：跨世界带船** | 上传重建；重工快照映射；带船回家 | 客机把单人档的船完整带入，箱子、建筑、机器无错乱 |
| **M5：重工与海战** | `ShipContextCompat`；电网隔离；雷达锁船；阳离子炮反舰 | 两艘重工舰各自独立运行；互相锁定、对轰、坍塌、抢修 |

### 难度评估：约 **3.2 / 5**

| 维度 | 评分 | 说明 |
| :--- | :---: | :--- |
| 克隆船体与物理 | 3.5 | 主要不确定性在层级与克隆副作用，M0 即可暴露 |
| `ShipScope` 与部件路由 | 3.0 | 字段清单已核实，机制统一，主要是覆盖面 |
| 建造入口与消息扩展 | 3.0 | 入口有限（7 处），原版 `BlockCreator` 逻辑不改 |
| 登船、存档、入房、探岛 | 3.0 | 补丁点明确 |
| 其他系统兼容（§9） | 3.0 | 工作量来自文件数量，单个都简单 |
| 跨世界带船 | 2.5 | 复用原版 `CreateBlock`，只剩重工快照映射 |
| 重工适配与海战 | 3.0 | 同 v1 |

**关键路径**：M0 → M1 → M2 先只用纯原版跑通（不接《木筏重工》）。M0 的两项验证——克隆船能浮起来并与房主船相撞、`ShipScope` 下引擎只推动自己的船——通过后，整套方案即可确认可行。
