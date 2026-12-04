# 性能优化总览（现行状态）

本页只写**现在做了什么、量到了什么、还没量什么**；过程与走过的弯路在 git 历史里。数字全部照抄测量报告，报告在 `.work/notes/reports/`（Git 忽略，不入库），这里只写报告名与日期。凡没有量过的写「推算」或「未验证」。

一句话回答「优化做了没」：做了，下面第 2 节 12 项，大厅与 vs_2 在 Unity 编辑器里已贴近 90 FPS 帧上限，蟹座（最重的关）从修复前 P50 25–31 ms 降到 11.8–15.9 ms；**VRChat 客户端、VR 头显的实测一条都没有**（见第 4 节）。

## 1. 测量方法与口径

**所有数字默认的条件**（除非表里另注）：Unity 2022.3 **编辑器 Play**，Game 视图 819×428，VSync 关，`targetFrameRate=90`，**Scene 视图一直开着**（没做过 Scene 关闭的 A/B），ClientSim，单个本地玩家，一个 Unity 实例。

| 项 | 做法 |
|---|---|
| 帧时间 | `FrameTimingManager`（本环境已启用）逐游戏帧 `CaptureFrameTimings()` + `GetLatestTimings`，按 `Time.frameCount` 去重；取 **`cpuFrameTime`**，同时记 `gpuFrameTime`。每段 ≥600 帧，报 **P50 / P95 / P99**（ms）。 |
| 不用的量 | `cpuMainThreadFrameTime` 在本环境读数与 `cpuFrameTime` 差两个数量级，不可靠，不用。`ProfilerRecorder` 在本环境读不到（编译失败、类型找不到），所以 batches / SetPass / 三角数没有读数，没有用别的办法推算。 |
| 帧时间的地板 | 目标帧率 90，所以 `cpuFrameTime` P50 **不会低于约 11.11 ms**；P50 = 11.1 表示已贴着帧率上限，余量要看 P95/P99 或 [BallPerf] 的毫秒数。GPU 读数各关 0.04–1.9 ms，瓶颈在 CPU。 |
| `[BallPerf]` | 球主控 / 拾取 / 物件运动的脚本耗时分项，默认关；用 Unity 操作员对 `BallPerformanceDiagnostics` 的 backing UdonBehaviour 发一次 `SendCustomEvent("ToggleSampling")` 开、再发一次关；每窗口约 5 s，每段至少 3 个完整窗口。格式 `均值/单次峰值(样本数)@每帧均值`（ms）。槽位：`三路合计 / 球主控 / 拾取帧 / 物件运动`，以及子段 `输入 / 球运动 / 接触 / 吸附 / 步末 / 球姿态写入 / 附着形状 / 场地近窗 / 地形格 / 地形支撑 / 求解器 / 针形收尾 / 附着事件 / 道具障碍 / 近邻扫描 / 择候选 / 提交候选`，计数 `球径米 / 每帧步数 / 静态OBB / 已附着 / 支撑遍历三角 / 支撑精测三角 / 求解输入候选 / 求解退回全扫 / 支撑复用 / 近窗OBB / 求解子步 / 针形数`。**子段已包含在父段里，不要相加**；只测 Udon 脚本，不含渲染、蒙皮、Animator。完整口径见 [BALL_PERFORMANCE_DIAGNOSTICS](../BallMotor/BALL_PERFORMANCE_DIAGNOSTICS.md)。 |
| `[story]` / `[switch]` / `[TerrainFieldHost]` 日志 | `grid / gridCellM / cands / candsContact / triTests / fullEvals / tqSup / steps`（`[story]`，末步快照，不是整帧）；`[switch]` 行含 `gridCellM / gridCells`；`[TerrainFieldHost] … registered: … gridCellM= gridCells= refusal=`。 |
| 怎么复测 | 固定机位（大厅出生点 `(1200,0,0.8)` 朝北；关内球停稳、三次读数球心不变）；每段 ≥600 帧；进关用真实按钮（`LevelCard_N` / `HubReturnButton__<关>` 的 `Press`），不手动开岛；改完代码先编译、重新装配 AllMapsHub、核 `problems=0`。步骤与回报模板见 `.work/notes/reports/perf_audit.md` 第 3 节。 |
| 做不到的 | 球在大厅里推不动（未开局时输入不到马达）；`HubReturnButton` 对象名带关卡后缀；球径无调试入口（`semanticDiameterWorldM` 每帧被重算盖回）。 |

## 2. 现有优化一览

「实测收益」栏只写实测值；推算单独标明。来源写报告名（日期均为 2026 年）。

| # | 机制 | 位置（代码） | 生效条件 | 实测收益 | 来源 |
|---|---|---|---|---|---|
| 1 | **按位置开岛**：岛开不开只看本地玩家（骑乘时看球）落在哪座岛的包围盒；大厅里六座岛全关，进关只开一座；0.5 s 读一次，进入边距 25 m / 停留边距 100 m 滞回；传送按跳变重新分类 | [LevelSwitchHost](<../../../VRChatKatamariDanacyUnity/Assets/VRC_Katamari/Runtime/Hub/LevelSwitchHost.cs>)、[IslandActivationMath](<../../../VRChatKatamariDanacyUnity/Assets/VRC_Katamari/Runtime/Hub/IslandActivationMath.cs>)、[IslandPresenceMath](<../../../VRChatKatamariDanacyUnity/Assets/VRC_Katamari/Runtime/Hub/IslandPresenceMath.cs>)；设计见 [ALL_MAPS_HUB §3.1](../StoryMode/ALL_MAPS_HUB.md) | 总图全部关卡；岛包围盒由装配器写入，缺失则退回「进关后一直开」 | 岛休眠提交 `86e5e7a` 记录：大厅主线程 **10.8 → 2.5 ms**、脚本 Update **5.7 → 0.6 ms**（当时的口径，早于本页条件）。当前日志 `islands active=0 of 6`（大厅）/ `1 of 6`（关内）已在 Unity 读到 | `perf_audit.md`（11-29）、`unity_round_1129c.md`（11-29） |
| 2 | **离开关卡统一收尾**：六条回大厅路径到达后都走同一个 `LeaveLevel()`：`ResetField`（吸附物放回、针壳清空）→ `KatamariBallMotor.ClearWorld()`（静态面/盒/斜坡、地形网格与格、道具代理、候选队列）→ `activeLevel=-1`；回合控制器 `ReturnToIdle()` | [HubLevelLauncher.LeaveLevel](<../../../VRChatKatamariDanacyUnity/Assets/VRC_Katamari/Runtime/Hub/HubLevelLauncher.cs>)、[LevelSwitchHost.LeaveLevel](<../../../VRChatKatamariDanacyUnity/Assets/VRC_Katamari/Runtime/Hub/LevelSwitchHost.cs>)、`StoryRoundController.ReturnToIdle`；设计见 [ALL_MAPS_HUB §3.2](../StoryMode/ALL_MAPS_HUB.md) | 每次回大厅；玩家没经过这些入口就离开（`roomSpawn` 未接线、无本地玩家）时不清 | 中途退出回厅（蟹座推球后点 `HubReturnButton__ref_cancer`，大厅出生点静止）：修复前 P50/P95/P99 **10.92 / 14.56 / 15.49**，修复后 **11.11 / 11.72 / 11.92**，回到与首次进厅一致（11.11 / 11.77 / 13.52）。Animator 启用数回厅后为 1（只剩本地玩家） | `unity_round_1129c.md`（11-29，修复前）、`unity_round_1204.md`（12-04，修复后）、`island_lifecycle.md`（根因） |
| 3 | **地形格距按图自动**：从目标格距 1 m 起，格数超 4096 就取放得下的最小 0.25 m 倍数；目标值与本次实际值分开存（不会把上一关的 1.75 m 带到下一关）；被拒后按拒绝类型逐档加大重试，最大 16 m | [TerrainGridMath.ChooseCellM](<../../../VRChatKatamariDanacyUnity/Assets/VRC_Katamari/Runtime/BallContact/TerrainGridMath.cs>)、[KatamariBallMotor.BuildTerrainGrid](<../../../VRChatKatamariDanacyUnity/Assets/VRC_Katamari/Runtime/BallMotor/KatamariBallMotor.cs>) | 每次切关重建（`ClearTerrainMesh → RegisterTerrain → SetTerrainMesh`）；小图保持 1 m | vs_2：修复前格 10,920 超上限，`grid=0 cands=-1`，退回全块扫描，`triTests=6120`、末步支撑 `tqSup` **20.5–24.2 ms**；修复后 `gridCellM=1.75 gridCells=3588 cands=6`，开局 `tqSup` 2028 → 1311 → **0 ms**，稳态 `triTests=0`。蟹座仍 1 m / 285 格。**修复前没有可用的同口径 `cpuFrameTime`**（当时读了不可靠的主线程量，不可与后续相减） | `unity_round_1129b.md`（11-29）、`terrain_grid.md` |
| 4 | **地形支撑「有无」提前退出 + 支撑复用**：`TryHasSupport` 先探球心，命中即返回（原先 17 个探针全走）；球位姿、半径、台阶带、地形修订号全不变时直接复用上次的支撑答案，跳过候选收集 | [TerrainMeshMath.TryHasSupport](<../../../VRChatKatamariDanacyUnity/Assets/VRC_Katamari/Runtime/BallContact/TerrainMeshMath.cs>)；复用开关 `contactReuseEnabled`（非序列化）在 `KatamariBallMotor` | 所有有地形网格的关；结果与全查询的布尔恒等 | 蟹座静止：`[BallPerf]` 三路合计 18.7–22.0 → **11.2–15.9 ms**，接触 10.0–10.7 → **6.7–8.1 ms**，地形支撑 ≈4.7–5.0 → ≈**0.30 ms**；`cpuFrameTime` 见第 3 节。关复用对照：P50 比开复用高约 11.7 ms。vs_2 满推不回退（位移 26.126 m 相同，P50 11.16 → 11.12–11.14） | `unity_perf_1129.md`「接触优化验证」（11-29）、`cancer_contact_perf.md` |
| 5 | **孪生静态盒：一个碰撞归属一个道具**：道具若有静态孪生盒（`LevelArenaHost.staticBoxes`）且全部在电机表里，道具自己的整件 OBB 不再提交；孪生不全 / 行会动 → 道具保留自己的代理并记缺口 | [PropCollisionOwnerMath](<../../../VRChatKatamariDanacyUnity/Assets/VRC_Katamari/Runtime/Pickup/PropCollisionOwnerMath.cs>)、`PickupFieldHost.PropSubmitsCollisionSolid`、`LevelArenaHost.CountTwinSolidsAuthored/Live` | 有孪生盒的大道具（蟹座晒衣架 `laundry_deck_002` 等） | **这是正确性修复，不是帧时间优化**：消除整件 OBB 盖住子盒之间空处造成的假墙。没有帧时间数据；Unity 里只做了功能验收：EditMode `TwinSolid` 10/10、`PropCollisionOwner` 9/9 通过；蟹座沿 +Z 走 6 s，球心最大 z=4.355，越过原停点 z=3.898，原整盒接触（id 106/107）未再出现，软管卷轴仍会拦一下再翻过。孪生计数（`GetTwinOwnedRowCount` 等）、卷走与重置恢复**未验证**（U# backing 读不到、无放大球入口） | `twin_box_fix.md`、`unity_round_1129.md` D 节（11-29）、`unity_perf_1129.md`（测试表） |
| 6 | **动画上限 16**：`animator.enabled` 只有一处写。12 m / 3 m 滞回决定「可不可以跑」，其中离球最近 16 个才开 Animator；名次差超过 4 才换位；被重新打开的补写 `Moving` / `Panic` | [MotionHost](<../../../VRChatKatamariDanacyUnity/Assets/VRC_Katamari/Runtime/Pickup/MotionHost.cs>)（`animatorBudget=16`、`animatorRankSlack=4`）、[MotionHostMath.ReselectAwake](<../../../VRChatKatamariDanacyUnity/Assets/VRC_Katamari/Runtime/Pickup/MotionHostMath.cs>)；设计见 [MOTION_HOST §4.1](../PickupAbsorb/MOTION_HOST.md) | 有 Animator 的关（目前蟹座 152 个；vs_2 无动画宿主）；`animatorBudget ≤ 0` = 不限 | 蟹座启用 Animator：**130/152 → 17**（本地玩家 1 + 蟹座岛 16），推球 22 s 后仍 17；回大厅后 1。`cpuFrameTime` 的变化见第 3 节（同时有其它改动，不能全算在这一项上） | `unity_perf_1129.md`（S5，11-29，改前 130）、`unity_round_1204.md`（12-04） |
| 7 | **骨骼动画便宜设置 + 物件运动降频**：骨骼蟹 `CullUpdateTransforms`、关 `skinnedMotionVectors`；MotionHost 路径表预计算、远处行只在步进帧写 Transform、位姿没变不写 | `Editor/LevelBuild/SkeletalAnimationAssembler.cs`；[MotionHost](<../../../VRChatKatamariDanacyUnity/Assets/VRC_Katamari/Runtime/Pickup/MotionHost.cs>) | 蟹座 | R51 消融（Editor 后台、31.6 fps）：关掉 MotionHost，`ScriptUpdate` 14.0 → 5.0 ms；提交 `dc13e7a` 记录蟹座静止脚本 **14.0 → 6.3 ms**；当前 `[BallPerf]` 物件运动 **2.7–3.4 ms/帧**。Animator `cullingMode` 152/152 = 1、`skinnedMotionVectors` 覆写 152/152 = 0 是**配置证据，不是耗时** | `perf_audit.md`、[MOTION_HOST §4](../PickupAbsorb/MOTION_HOST.md)（11-29） |
| 8 | **画面外过小物件删除**：球径 × 参数/10000（默认 1000，0 = 关）以下的行，在本机玩家头部视锥角锥（半角 80°）之外时置 `StateErased`；每帧最多 4 件、轮转看 48 行；计入任务的行、有栈关系的行、下落/排队中的行、球触及范围内的行豁免；不发账本、不加体积；`ResetField` 恢复 | [ScaleEraseMath](<../../../VRChatKatamariDanacyUnity/Assets/VRC_Katamari/Runtime/Pickup/ScaleEraseMath.cs>)、`PickupFieldHost.EraseProp` | 需要本机玩家（ClientSim / 客户端）；球要长到参数所定的门槛 | **未实测**：Unity 里没有找到可用的球径调试入口，`erased=` 一次也没读到（见第 4 节）。推算：蟹座球 80 cm 约 14 件、120 cm 约 20 件；vs_2 球 ≥2 m 才有约 32 件，所以对帧时间的作用很小，主要是还原原作手感 | `scale_culling_impl.md`、`scale_culling_design.md` §1.4（12-04）、`unity_round_1204.md` |
| 9 | **LODGroup 屏幕剔除**：关卡导入时给每个「带 Renderer 的最顶层道具」加单级 LODGroup，低于阈值整件被引擎剔除。最大边 ≤0.5 m → 屏高 1%；0.5–2 m 线性降到 0.5%；>2 m 不加；多于一级的手工组不碰；不影响吸附（吸附只读 `propOwnSizes` / Transform / `growthMm3`，不读渲染器） | `Editor/LevelBuild/PropScreenCullMath.cs`、`PropScreenCull.cs`、`PlacementImporter.ScreenCull.cs` | 关卡导入（v1/v2）；岛装配复制源场景的道具时带过去 | **未实测**。阈值是「从 1% 起调」的初值。Unity 里只看了单帧远景截图，没有看出突兀的剔除；没有读 LODGroup 数量或渲染器数。推算收益在 1 ms 以内（GPU 本就很轻） | `scale_culling_impl.md` 第 3 节（12-04）、`unity_round_1204.md` B4–B5 |
| 10 | **大厅光照烘焙**：Blender 烘焙光照贴图 + 光照探针，环境光遮蔽只走烘焙；大厅三种地面材质（`Hub_Terrazzo` / `Hub_FloorWood` / `Hub_RugFelt`）关闭 glossy 反射（`_GlossyReflections=0`） | `Editor/Hub/HubLightmapBakeMenu.cs`、`HubLightmapBakeData.cs`、`HubLightmapBakeModelImport.cs`、`HubProbeMath.cs`；决定见 [OPEN_DECISIONS](../../OPEN_DECISIONS.md)（2026-11-27） | 大厅；岛上另有 66 个光照探针 | **没有单独量过帧时间收益**。Unity 内 Check 读数（12-04）：大厅外 > 150 m 范围 2048 项，lightmap-static 渲染器 0，反射探针 0；`hub light probes: source Blender`；`island light probes: 66` | `unity_round_1204.md` C 节、`unity_perf_1129.md`（Apply Blender Lightmap，11-29） |
| 11 | **GPU instancing + 地形静态合批**：不透明道具材质的同模型共用实例化副本；固定地形（非背景壳）标 `BatchingStatic`，蟹座 6/7，vs_2 37/47 | `Editor/LevelBuild/MaterialInstancing.cs`、`Editor/Hub/OccluderRule.cs` | 合格的 Standard 不透明材质；蒙皮、Cutout/Fade、无 instancing 变体的 Legacy 地形材质不处理（蟹座 158 个地形材质 `unsupported`） | 蟹座出生点估算 draw call 约 1192 → 约 900，是**估算，未实测**（本环境读不到 batches）。配置已核：vs_2 地形 37/47 `flags=20`，90/90 `wlk_mono_*.mat` 开 instancing 变体 | `perf_audit.md` §1、§2.1；[ALL_MAPS_HUB §6.1.2](../StoryMode/ALL_MAPS_HUB.md) |
| 12 | **遮挡剔除（现状：不在用）**：历史上试过保守的 A 型烘焙（只给大块不透明固定几何当 occluder）；**11-29 审计时 AllMapsHub 没有绑定烘焙数据** | `Editor/Hub/OccluderRule.cs` 仍会标 Occluder/Occludee 位；烘焙步骤见 [ALL_MAPS_HUB §6.1.1](../StoryMode/ALL_MAPS_HUB.md) | — | 历史 30 occluder 配置：烘焙 30–36 s、59,440 B，8 视点开/关像素差 0、剔除 0；owner 另反馈约 26 个 occluder 时无渲染收益。**没有帧时间收益证据**；总图是否烘焙未决（第 4 节） | `perf_audit.md` §1 第 23 行（11-29） |

另有已提交但无前后帧数据的小项：道具拾取空间格（只查球附近、2 m 格 ≤4096，`PickupSpatialGrid`）、球上道具显示上限（整件深埋隐去 + 最大 10 / 最近 10，小球 0.233 m 时 4 件吸 / 4 件显，未验证饱和与大球）、`fd749b8`（去无效警告）、`8b7b618`（低特效停吸附名牌旋转）。

## 3. 各场景实测数字

条件见第 1 节。`cpuFrameTime`，ms，P50 / P95 / P99；括号内是帧数（有的话）。

### 3.1 大厅（球不动，出生点朝北）

| 日期 | 状态 | P50 / P95 / P99 | 来源 |
|---|---|---|---|
| 11-29 | 首次进厅（2247 帧） | 11.11 / 12.17 / 12.97 | `unity_perf_1129.md` P2 |
| 11-29 | 首次进厅，另一次 Play（2246 帧） | 11.11 / 11.91 / 12.44 | `unity_round_1129c.md` A① |
| 12-04 | 首次进厅（700 帧） | 11.11 / 11.77 / 13.52（P99 偏高来自 Play 刚起的抖动） | `unity_round_1204.md` B2 |

### 3.2 vs_2

| 日期 | 状态 | P50 / P95 / P99 | 备注 |
|---|---|---|---|
| 11-29 | 球静止（2241 帧） | 11.18 / 14.82 / 15.49 | 已是格距修复之后的版本（格 3588） |
| 11-29 | 满推 5 s，位移 26.126 m（2222 帧） | 11.16 / 14.76 / 15.96 | 同上 |
| 11-29 | 接触优化后满推（2246 / 2417 帧） | 11.12 / 13.08 / 14.95 与 11.14 / 14.37 / 15.61 | 位移与直径（1.5 m）与改前一致，无回退 |
| 11-29 | `[BallPerf]` 满推（两次采样） | 三路合计 1.2–2.3 ms | vs_2 的行不含蟹座的新槽（求解器、针形收尾等），与蟹座 11–25 ms 的负载不可直接对照 |

修复前 vs_2 末步支撑 20.5–24.2 ms（见 #3），没有可比的 `cpuFrameTime`。

### 3.3 蟹座

| 日期 | 状态 | P50 / P95 / P99 | 备注 |
|---|---|---|---|
| 11-29 | 静止，接触优化前（800 帧） | 30.79 / 46.53 / 71.28 | `unity_perf_1129.md` P3 |
| 11-29 | 满推，接触优化前（881 帧，球只动 0.459 m） | 23.95 / 47.00 / 66.67 | 同上 |
| 11-29 | 静止，开 `[BallPerf]`，优化前（971 帧） | 25.43 / 40.34 / 64.42 | 三路合计 18.7–22.0 ms；接触 10.0–10.7；物件运动 3.1–3.4；拾取 0.9–1.0 |
| 11-29 | 静止，接触优化后（1373 帧） | **18.80 / 30.41 / 42.47** | 三路合计 11.2–15.9；接触 6.7–8.1；物件运动 2.7–3.4；拾取 0.88–1.02；球位与优化前不是同一点，不是严格 A/B |
| 11-29 | 满推，接触优化后（1632 帧，球动 0.490 m） | 15.88 / 24.50 / 38.02 | 三路合计 8.2–15.2；接触 5.7–9.0 |
| 11-29 | 静止，**关**支撑复用（882 帧） | 30.51 / 45.08 / 59.51 | 接触 10.7–11.1，约回到优化前 |
| 12-04 | 推球期间，动画上限 16 之后（1200 帧） | **11.83 / 15.65 / 18.70** | Animator 启用 17；**球只走了约 3–4 m**（`debugForward` 驱动 22 s），不是大幅行进 |

**别把 11-29 与 12-04 的蟹座读数当作 A/B**：球位置、推球幅度、是否开 `[BallPerf]`、改动批次都不同；两天之间同时改了接触（#4）、孪生盒（#5）、动画上限（#6）、按位置开岛（#1–2）。12-04 的 11.83 ms 说明在出生点附近推球时已贴近帧率上限，没证明大范围移动也是如此。

### 3.4 中途退出回大厅（蟹座 → 回厅，同机位）

| 日期 | 状态 | P50 / P95 / P99 |
|---|---|---|
| 11-29 | 修复前（`LeaveLevel` 之前，2230 帧） | 10.92 / 14.56 / 15.49 |
| 12-04 | 修复后（700 帧） | **11.11 / 11.72 / 11.92** |

对照首次进厅：11-29 11.11 / 11.91 / 12.44；12-04 11.11 / 11.77 / 13.52。owner 描述的「50 → 20 帧」在 P50 上**没有复现**（修复前 P50 也是 10.92），能复现的是 P95/P99 变宽；VRChat 客户端里的回厅掉帧没有量过。

## 4. 已知余量与未验证项

| 项 | 状态 |
|---|---|
| **VRChat 客户端 / VR 头显的帧时间** | **没有任何数据**。全部读数来自 Unity 编辑器 Play + Scene 视图开着；Scene 开/关 A/B 没做；Build & Test 的 FPS / SteamVR 帧时间没采；Udon VM 在客户端里同一份代码只会更贵（推算）。 |
| 蟹座出生点附近的接触成本 | 优化后接触仍 6.7–8.1 ms（静止）、`[BallPerf]` 三路合计 11–16 ms；求解器 1.4–1.5、针形收尾 3.2–3.5 ms、道具障碍 1.1 ms 是下一批大项，未再细拆；「针形只在半径变化时重算」≤0.13 ms，没做。 |
| 蟹座 MotionHost 约 3 ms | `物件运动` 2.7–3.4 ms/帧未再降：预算只减 Animator，不减运动行；唤醒半径还没随球径缩放（需要 D0 基准）；若要继续降，可收紧 `wakeRadiusM`（12 m → 9 m 会改冻结可见范围，需 owner 决定）。被删行仍在 MotionHost 里被步进（量级很小，未处理）。 |
| 球径变大后的删除 | **未实测**：球径没有调试入口，`semanticDiameterWorldM` 与 `confirmedVolumes[0]` 的写入都被每帧重算盖回，`[PickupFieldHost] erased …` 一条也没出现。纯数学部分有 EditMode 测试（`ScaleEraseMath` 28 例本地通过），Unity 测试未跑。 |
| LODGroup | 阈值（1% / 0.5%）是初值，需实机看；VRChat 客户端对 `QualitySettings.lodBias` 的处理**未验证**；运行时 `LODGroup.enabled` 在 Udon 里是否可用**未验证**（没做依赖它的功能）；VR 双眼可能一眼见一眼剔除；球上已吸附的极小物件也会被剔除；12-04 没读 LODGroup 数或 `[lod]` 导入日志，不能说重新导入已覆盖两关。 |
| 「画面外」判定 | 用头部视锥角锥数学而不是 `Renderer.isVisible`（本机无 Udon 白名单，只能交 U# 编译判定），所以依赖本机玩家存在；非 ClientSim 的纯 Play 不会删。 |
| 动画定格的观感 | 第 17 名之外的蟹停在半个姿势、走近后是否平滑恢复、`Moving` / `Panic` 是否丢失：Unity 里读了启用数（≤16），**没有逐只看画面**。 |
| 计数物件豁免的数据前提 | 豁免依赖 `objectiveKinds` 列，由 `HubAssembler.BakeObjectiveKinds` 给带 `countDefinitions` 的 B 型关写；只靠 `countGoalKind`、没有该列的关，计数物件不受保护（目前仓库里只有一个 B 关，走 `countDefinitions`）。 |
| `支撑复用` 计数读 0 | 蟹座优化后窗口 1–2 的 `支撑复用=0/0.00/0`，而关复用对照 P50 差 11.7 ms；球位读数有 ±0.03 抖动，两件事放一起**没解释清楚**，需要读更多窗口。 |
| 遮挡剔除 | 11-29 审计时总图没有烘焙绑定；之后是否重烘**未核**。「总图要不要做遮挡烘焙」**未决**，不能说 Umbra 在用 A 或 B；历史 30 体配置没有可见收益，开放网格曾有 9.6% 误剔记录（R53c，未验 Play / VR）。 |
| 区域分阶段换内容 | 按 owner 2026-12-04 决定延后，等做多区关卡；现有两张图都是单区。 |
| 渲染计数 | batches / SetPass / 三角数在本环境读不到（`ProfilerRecorder` 不可用）；需 Frame Debugger 或 Build & Test。draw call 的「约 900」是估算。 |
| 大厅光照烘焙的收益 | 没量；大厅玻璃反射加强（2026-12-04 决定）会不会抵消，未测。 |
| 地面反射修改的视觉 | 对战区北墙根残留一条窄的蓝灰暗边，未单独验证来源。 |

## 5. 原作对照

证据来自 WLK REROLL+ 的 `GameAssembly.dll`（Windows `D:\块魂原作分析\WLK_REROLL+\il2cpp\` 的 capstone 反汇编与 `dump.cs`，`scale_culling_design.md` §1，12-04）。**事实**＝指令或字段注释可直接读出；**推断**＝据此解释。

| 原作行为 | 事实（出处） | 我们对应 |
|---|---|---|
| 球变大后删画面外小件 | `Game_Core$$gYm_CoreMakeCurrentSize`（0x95c0e0）写 `u32EraseMonoDiameter = u32Diameter × gs16CoreEraseMonoParam[任务][区域] / 10000`；`Game_Mono$$sSize`（0xc580e0）在 `u32EraseMonoDiameter ≥ u32CatchSize` 且计数掩码为 0 时调 `gYm_MonoDelete`；`Game_Mono.ss16OneFrmDelCount < 4` 才删，即每帧最多 4 件 | #8：参数默认 1000、每帧 ≤4、计数物件豁免、不加体积 |
| 只在不可见分支删 | `Game_Mono$$sClassify`（0xc51940）按 `FrustumCulling.clip[]` 分支，值为 0 才走 `sSize` | #8：用 80° 角锥近似「画面外」（**推断**：clip=0 即 GPU 判不可见，编码未在 compute shader 侧核实） |
| 动画同时播放上限 16 | `MissionSetting.SettingParam.animPlayMap / animPlayMakikomi / animPlayMapVS / animPlayMakikomiVS`，Header「アニメーション再生数」；值 16 / 6；`sClassify` 内调 `gYm_MonoAnimRegisterMap`（0xc52245） | #6：16 取最近；**登记顺序（是否最近优先）原作未追**，我们用距离最近 |
| 其它（我们没做） | 逐实例门槛 `InVisibleHitSize`（4,292 行数据，我们没有该列）；区域切换成批删（`gYm_MonoAreaChangeDelete` 0x60fcf0）；GPU 视锥剔除与分区远平面（`FrustumCulling` ComputeShader，`BUFFER_MAX=3000`） | 未做；蟹座 `AREA_NUM=1`，用不上区域换内容 |
| 初代 REROLL（蟹座数据来源） | 原生 `PS2KatamariSimulation.dll` 里有没有同样的「按球径删小件」规则：**未找到**（无符号，未追） | 以 WLK 为准（owner 2026-11-19 的还原基准） |

差异表登记见 [PARITY_AUDIT](../Parity/PARITY_AUDIT.md)（「按球径删除小物件」行）；owner 决定见 [OPEN_DECISIONS](../../OPEN_DECISIONS.md) 2026-12-04。

## 6. 相关文档

[MOTION_HOST §4 / §4.1](../PickupAbsorb/MOTION_HOST.md)（运动降频与分级规则）、[ALL_MAPS_HUB §3.1 / §3.2 / §6.1.1–6.1.2](../StoryMode/ALL_MAPS_HUB.md)（岛开关、离开关卡、遮挡烘焙与渲染读数）、[BALL_PERFORMANCE_DIAGNOSTICS](../BallMotor/BALL_PERFORMANCE_DIAGNOSTICS.md)（`[BallPerf]` 口径）、[02_TECHNICAL_CONTRACTS §9](../../02_TECHNICAL_CONTRACTS.md)。
