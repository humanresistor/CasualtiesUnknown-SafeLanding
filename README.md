# Safe Landing — Casualties: Unknown

> 未知伤亡（Casualties: Unknown）的 BepInEx 5 插件：**过层时不再直接把人丢在原版算出来的那个点**，而是在附近挑一个"空腔够大、脚下有地、不在陷阱/炮塔/辐射覆盖下"的位置。

- 中文 | [English](#english)
- 游戏版本：Casualties: Unknown **1.0.2**（正式版）
- 当前版本：**v0.2.1**（联机部分未实测，见下文 ⚠️）

> ### ⚠️ AI 生成声明 / AI Disclosure
> **本项目的全部代码与文档由 AI（DeepSeek Harness 智能体）编写**，人类只提需求、做测试与验收。
> **All code and documentation in this repository were written by an AI assistant.**
>
> ### 📜 随便用 / Use it freely
> 采用 [MIT](LICENSE) 协议：**任何人都可以自由修改、再发布、商用、闭源二次分发**，只需保留版权与许可声明。
> **自制自用，如有雷同纯属巧合。**

---

## 简介

> 过层落地立马踩到陷阱、被混凝土块围住、顶着废弃燃料的辐射挖洞离开……
> 眼熟吗？
> 像这样的死法，此刻正在灰星各处上演。
> 下一个可能就是你。
> 除非，你能做出人生中最重要的决定。
> 加入…绝…啊，不对，是加载，Safe Landing！

这个 mod 会自动在附近挑一个**真正能站人的落点**：脚下没有陷阱、附近没有能直接打到你的炮塔和音波炮、所在空腔足够大，不至于被高耐久方块困住。
它只保证落点不会立马致命：生物类敌人没有排除，也不保证同一层的必经之路上没有炮塔，只保证落点没被炮塔锁定。

## 安装

1. 游戏根目录装 **BepInEx 5.4.23.5 x64**（装完能看到 `winhttp.dll` 和 `BepInEx` 文件夹）
2. 把 `SafeLanding.dll` 放进 `BepInEx/plugins/`
3. 从 **Steam** 启动游戏

更新 DLL 前请先退出游戏，否则文件被占用会复制失败。

## ⚠️ 联机兼容：已实现，但未实测

插件已经写了联机适配（接管 Together 的落点函数 `Util.PlaceBody_FindSpawnLocation`，只在权威端生效），
但**作者没有在真实多人局里跑过**，以下行为均未验证：

- 多人同层时玩家之间的水平错开（`MinSeparation`，默认 3 格）
- 客机是否完全听从房主下发（客机侧逻辑已直接跳过）
- 与 Together 其他规则（`LayerFinishKeepXOffset`、`SpawnOnPlayer`、队伍模式）的交互

**如果你在联机中使用，请先备份存档，并把日志里 `[MP]` 开头的行反馈到 issue。**
单机部分已经过多轮自动化过层测试。

---

## 原版是什么情况

换层时原版用 `Body.PlaceBody()` 决定落点：

```csharp
if (biomeDepth == 11) { 放到 ENDLABSPAWN; return; }        // 结局层
if (biomeDepth != 10)
{
    for (i = 0; i < height; i++)
        if (!OverlapBox(up * (halfHeight - i), 碰撞盒, Ground)) flag = true;  // 先遇到空气
        else if (flag) { 放到该高度; break; }                                 // 再遇到实体
}
else { /* 第 10 层（上升层）从底部往上找 */ }
```

判定依据：**从天上往下扫，第一个"空腔的天花板正下方"就是落点**。它不检查：

- 这个空腔有多大、通不通向别处（可能是孤立死路）
- 落在陷阱上（`beartrap` / `spikestabber` / `mine` / 锯片 …）
- 落在炮塔/音波炮/激光无人机的火力覆盖里（炮塔射程 100 格、音波炮 50 格，都能"超视距"打击）
- 下方是否有辐射源（`RadioactiveObject` 无遮挡衰减，隔地板照样吃辐射）

唯一的保护是落点周围 **33×33 格液体被清空**。

联机版（Together）在此基础上多了一步：可以把上一层的横坐标带过来（`layer_transition_x_offset`），
但它自己的 `TopRowSpawn` 在极端情况下会走兜底分支，返回**世界顶部附近、没有地面**的坐标，
然后让玩家自由落体 —— 这也是社区里"新层出生没地面"的由来。

## 本插件怎么改

只在**落点这一个值**上做事，不挖地形、不给无敌、不删陷阱：

1. **空间判定**：对候选落点做 4 邻接 flood fill（范围 ±64 格，上限 4000 格）。
   **触到搜索框边界**（说明通向大空间）**或** 连通空气 ≥ 400 格 → 认为够大。
2. **换列搜索**：不合格就按 ±4 / ±8 … 最多 ±64 格换列重测，取最近的一个合格点。
3. **垂直限制**：候选点与原落点的高度差超过 `MaxVerticalShift`（默认 8 格）直接放弃 ——
   防止"横移"变成"被丢到上层/下层另一个洞穴"。
4. **落地校验**：脚下 `Raycast` 必须打到 Ground，头顶一格必须是空气。
5. **威胁排除**：炮塔(100)、音波炮(50)、激光无人机(64)、天花板炮塔(60)、喷泉(8)、辐射源(12)，
   一律用 **射线查遮挡**——墙后的炮塔不算威胁。
6. **近战陷阱**：落点 5 格内的捕兽夹/尖刺/地雷/风扇/锯片，挪开 4 格（按碰撞体尺寸自动加长），
   不销毁、不吞战利品。
7. **兜底**：所有候选都不合格时，取连通格数最大的那个，并写日志，不做额外处理。

## 配置

文件：`BepInEx/config/humanresistor.cu.safelanding.cfg`

| 键 | 默认 | 说明 |
|---|---|---|
| General / Enabled | true | 总开关 |
| General / VerboseLog | false | 每个候选点的连通格数、威胁、联机落点都打印到日志（排查用） |
| General / SkipWhenMultiplayer | true | 联机时让位给房主的落点逻辑 |
| General / FallbackToLargest | true | 全不合格时选连通最大的候选 |
| Space / MinOpenCells | 400 | 连通空气格数阈值 |
| Space / SearchBox | 64 | flood fill 与换列搜索半径（格） |
| Space / ColumnStep | 4 | 换列步长（格） |
| Space / MaxVerticalShift | 8 | 允许的最大垂直位移（格） |
| Threats / MeleeTrapRadius | 5 | 近战陷阱处理半径 |
| Threats / MeleeMinShift | 4 | 近战陷阱最少挪开格数 |
| Threats / GeyserRadius | 8 | 喷泉视为危险的距离（液体流动，直接排除候选） |
| Threats / RadiationRadius | 12 | 辐射源视为危险的距离 |
| Threats / TurretRange | 100 | 炮塔（原版 `SqrMagnitude < 10000`） |
| Threats / SoundCannonRange | 50 | 音波炮 |
| Threats / LaserDroneRange | 64 | 激光无人机 |
| Threats / CeilingTurretRange | 60 | 天花板炮塔（原版无距离限制，取经验值） |
| Threats / UseLineOfSight | true | 被地形挡住的远程陷阱不算威胁 |
| Multiplayer / MinSeparation | 3 | 联机时玩家之间的最小水平间距 |
| Testing / AutoTest | false | 自动开局并连续过 9 层、写报告后退出（**会禁用成就**） |

> **升级提示 / After upgrading**：BepInEx **不会覆盖已存在的配置值**（BepInEx does not overwrite existing config values）。
> 旧 `cfg` 里保留的是你原来的设置；新版本若改了某些默认值（例如把日志默认关掉），
> 需要手动改，或直接删掉 `cfg` 让插件按新默认值重新生成。
> The old cfg keeps your previous values; if a new version changes a default (e.g. logging now off),
> edit the cfg manually or delete it so the plugin regenerates it.

## 联机怎么工作

```
Together 算出落点（保留横向位 / 贴人 / 兜底，照它的来）
      ↓
本插件 postfix 接管返回值：
      联机 + 权威端（房主/专用服务器）→ 做体检/修正/错开
      客机 → 直接返回，什么都不做
      单机 → 走另一条补丁（Body.PlaceBody），互不影响
      ↓
把（可能修正过的）坐标交回 Together，由它自己下发
```

只改返回的 `Vector2`，不自己传送、不自己发包。

## 构建（改代码才需要）

需要 .NET SDK（本机用 8.0.400 验证）：

```
dotnet build SafeLanding.csproj -c Release
# 产物：bin/Release/netstandard2.1/SafeLanding.dll
```

目标框架必须 **netstandard2.1**。引用的都是游戏自带程序集：`CasualtiesUnknown_Data/Managed` 下的
`Assembly-CSharp.dll`、`UnityEngine.dll`、`UnityEngine.CoreModule.dll`、`UnityEngine.Physics2DModule.dll`，
以及 `BepInEx/core` 的 `BepInEx.dll`、`0Harmony.dll`。

## 开发者问题参考（Dev notes）

### 1. 玩家落点是在陷阱生成**之前**决定的

生成顺序是：地形 → 世界边界 → 地形芯片 → **`PlaceBody` 落点** → `WorldPlaceEntities`（陷阱/实体）。
所以在 `PlaceBody` 里查陷阱永远是"没有陷阱"，威胁检测必须延后（等生成结束再跑一遍协程）。

### 2. 同一列"从天上往下扫"会在不同高度找到不同空腔

候选列独立扫描时，别的列"最上面那个空腔"可能比原落点高/低几十格。
早期版本把玩家往**下挪了 46 格**（另一次往上 46 格），等于丢进另一个洞穴，
测试时表现为"某一层突然大出血"。修正：加 `MaxVerticalShift`，超过就不采用该候选。

### 3. `FindObjectOfType` 找不到未激活的对象

预开局界面被内容警告遮挡时，`PreRunScript` 是未激活状态，`FindObjectOfType` 返回 null；
要用 `Resources.FindObjectsOfTypeAll<T>()`。这个坑让自动测试卡在"等待预开局界面"很久。

### 4. 插件里新建的 GameObject 会在切场景时消失

`new GameObject(...) + DontDestroyOnLoad` 在插件 `Awake` 里创建时并不可靠 —— 协程/`Update` 完全不跑。
修正：把运行器组件挂到 **BepInEx 自己的常驻对象**（`this.gameObject`）上。

### 5. 联机的位置是权威端说了算

Together 的落点流程是：服务端 `LateSpawnLocation` 算位置 → `SetBodyPosition` 下发。
客户端自己改位置会被同步拉回，所以联机逻辑必须挂在服务端的落点函数上，
且客户端直接让位。


## English

> Casualties: Unknown BepInEx 5 plugin: **layer transitions pick a nearby spot that is actually standable** instead of the raw vanilla landing point.

### Overview

> Landing on the next layer straight into a trap, sealed inside a concrete block, digging your way out under spent-fuel radiation...
>
> Haha, look familiar?
>
> Scenes like these are happening all over the Grey Planet, right now.
>
> You could be next.
>
> Unless you make the most important decision of your life.
>
> Join... the... uh, no - **load**, Safe Landing!

The mod picks a nearby spot that is **actually standable**: no traps underfoot, no turret or sound cannon with line of sight to it, and in a cavity large enough that you do not get boxed in.
It only keeps the landing point from being instantly lethal: creatures are not treated as threats, and nearby corridors are not guaranteed to be clear.

A BepInEx 5 plugin for **Casualties: Unknown 1.0.2** that makes each layer transition land you in a
**safe, reasonably large space** instead of wherever the vanilla scan happens to point.

### Install

Install BepInEx 5.4.23.5 x64, drop `SafeLanding.dll` into `BepInEx/plugins/`, launch through Steam.

### Vanilla behaviour

`Body.PlaceBody()` scans downward from the top of the world and drops the player just under the ceiling
of the **first air pocket it hits**. It checks no size, no connectivity, no traps (bear traps, spike
stabbers, mines, saw blades), no turret/sound-cannon/laser-drone fire lines (turrets can engage from
100 blocks away), and no radiation sources below (radiation ignores walls). The only safety net is
clearing liquids in the 33×33 area around the spawn point.

The multiplayer mod (Together) additionally can keep the previous layer's X coordinate
(`layer_transition_x_offset`), but its own `TopRowSpawn` falls back to a position near the world
ceiling with **no ground underneath** in rare cases, which is the community-known "spawn in mid-air" bug.

### What this plugin does

Only touches the landing position — no terrain edits, no invulnerability, no trap deletion:

1. **Space check** — 4-neighbour flood fill (±64 blocks, 4000-cell cap). Qualifies when the region
   touches the search box boundary (open) **or** holds ≥ 400 air cells.
2. **Column search** — if it fails, try ±4, ±8 … up to ±64 blocks and take the nearest qualifying spot.
3. **Vertical clamp** — reject candidates more than `MaxVerticalShift` (default 8) blocks away
   vertically, so a horizontal search never becomes a teleport into another cave.
4. **Standing check** — a downward raycast must hit ground and the head cell must be air.
5. **Threat exclusion** — turret (100), sound cannon (50), laser drone (64), ceiling turret (60),
   geyser (8), radiation source (12), all requiring **line of sight**, so traps behind walls do not count.
6. **Melee traps** — bear trap / spike stabber / mine / fan / saw blade within 5 blocks get shifted
   4 blocks away (auto-extended by collider width), not destroyed, loot preserved.
7. **Fallback** — if nothing qualifies, pick the largest connected region and log it.

### Multiplayer status ⚠️

Implemented but **not tested in a real multiplayer session**. The plugin postfixes Together's
`Util.PlaceBody_FindSpawnLocation` and only acts on the authority side (host / dedicated server);
clients do nothing and follow the server. Horizontal separation between players (`MinSeparation`, 3 blocks)
is likewise untested.

### Configuration

See the table above (`General` / `Space` / `Threats` / `Multiplayer` / `Testing` sections).

### Build (only if you change the code)

`dotnet build SafeLanding.csproj -c Release` (target framework must be **netstandard2.1**).

### Dev notes

Five real pitfalls are documented in Chinese above; the four most important:

- The landing point is decided **before** traps/entities are spawned, so threat checks must be deferred.
- Per-column scanning can land dozens of blocks above/below the original spot (caused a "sudden heavy
  bleeding" layer during testing) → vertical clamp.
- `FindObjectOfType` skips inactive objects (`PreRunScript`) → use `Resources.FindObjectsOfTypeAll`.
- A GameObject created in the plugin's `Awake` does not survive scene loads → attach the runner to
  BepInEx's own persistent object.

## License

[MIT](LICENSE) © 2026 humanresistor — free to modify and redistribute, including closed-source.
