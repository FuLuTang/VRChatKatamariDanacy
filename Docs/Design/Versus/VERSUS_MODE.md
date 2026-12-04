# 对战模式（第一版）设计

## 0. 本文范围与依据

本文写的是多人对战（KatamariBall）第一版怎么做：一局的流程、谁说了算、同步什么、观战，以及分几批做。B1–B5 的代码已写完（`Runtime/Versus/`），在 Unity 的 ClientSim 里验证过一轮（2026-12-04）；多客户端（Build & Test）一项都没跑过；B6 观战进行中。各批状态见 §5。

已定的规则（不在本文重新讨论）：
- 玩法是 2025 作「スポーツ塊」式交分：最多 8 人（owner 2026-11-23，每张图另配推荐人数，见 §2.7）；场景里有交分区，球站在激活的区里每 0.5 s 结算一跳，每跳直径减少本图开局直径的 10%、加固定 10 分，减完会小于开局直径时停；交分区同时 1 处、每 60 s 换一处；被更大的球吞掉后保分保径、在别处重生；结算时另有 3 档奖励各第一名 +50 pt。见 [OPEN_DECISIONS](<../../OPEN_DECISIONS.md>)「交分与回合规则」(a)–(d)（2026-11-26 按原作实测改写）和「Owner decisions 2026-11-21」。
- 加入方式（owner 2026-12-04）：玩家在西墙木板（`VersusMaps` 大面板）上点「加入」，点「退出」离开名单；不做区域检测，地面也没有加入区标记。名单里任何人点「开始」才开 8 s 倒计时，剩 3 s 时锁定名单。一局结束后所有参赛者传回多人对战区，在北墙黑板前看实景结算演出。
- 观战可开关，有鸟瞰（正交俯视加玩家标记）和跟随某个玩家两种视角，第一版两种都做。
- 第一版地图是 WLK REROLL+ 的 vs_2：场地 `03_C_VS`，整局只用这一个场地。初始球径 1.5 m（原作 `ssCoreInit_vs_2` 的 8 个槽都是 1500 mm）。局时默认 180 s（原作スポーツ塊 3 分钟）。以后两作的 8 张对战图都要做进来，由玩家选图。
- 球上粘附物件的显示数量有上限，远端球必须限（规则见 [OPEN_DECISIONS](<../../OPEN_DECISIONS.md>)「Owner decisions 2026-11-23」「球上粘附物件限显示数量」条；本文不展开实现）。

数值口径：交分按 OPEN_DECISIONS (a)–(d) 的原作实测规则：开局直径按图配置（vs_2 是 1.5 m），每跳缩径自动取开局直径的 10%；没有最小兑换门槛，下限就是开局直径。

原作依据：[KatamariBallRules](<../../Research/KatamariBallRules/README.md>) C1–C22。两作原版的对战（本地 2 人分屏）与这里的规则不同，取证是本地分析（未入库），结论：初代 VS_00–04 每局 180 s 比直径，WLK 400 s 比目标物件，都是本地 2 人分屏（OPEN_DECISIONS 2026-11-21 对战条已摘录），只作对照。

## 1. 现状盘点：仓库里能复用什么

盘点时间 2026-11-21。范围：`VRChatKatamariDanacyUnity/Assets/VRC_Katamari/` 下的运行时、测试、实验场景，以及 `Docs/Design/` 下的模型。查法：用 grep 在 `Assets/VRC_Katamari` 里搜 `UdonSynced|RequestSerialization|SetOwner|OnPlayerTrigger|OnPlayerLeft|OnPlayerJoined|SendCustomNetworkEvent|BehaviourSyncMode`，共 48 处命中；再用 CodeGraph 查账本、交分和远端代理相关的符号。

**现状（2026-12-04）：** 联网代码在 `Runtime/Versus/`：裁决对象 `VersusMatch`、账本 `VersusLedger` / `VersusLedgerSnapshot` / `VersusLedgerClient`、球同步 `VersusBallSync`、吞噬与结算演出等，均为 Manual 同步（B2–B5，§5）。盘点表里写「还没有」的几项（大厅显示、联网层、多人账本）以此为准，表中各行的「能否直接用」是 2026-11-21 开工前的判断。

| 东西 | 位置 | 现在是什么 | 能否直接用 |
|---|---|---|---|
| 回合账本（纯算法） | `Runtime/Economy/GrowthLedgerMath.cs:159`；阶段枚举 `LedgerPhase` 在 :12（Lobby/Ready/Preparing/Playing/Settling/Results），生命周期 `PlayerLifecycle` 在 :31（Active/KnockedOut/RespawnPending/Disconnected）；`TryJoin` :376、`TrySubmitClaim` :613、`TryResolveClaims` :751、`TryApplyCommit` :843、`TryBank` :909、`TryKo` :963、`TryRespawn` :1025、`TryDisconnect` :1064、`TryInstallSnapshot` :1112 | 移植自 `Docs/Design/Ledger/ledger.py`（DRAFT）：未交存体积与已交存积分分开记账；吸收走「请求 → 裁决 → 提交」，同一 (物件, 世代) 只提交一次；交分按 requestId 去重；KO 时清空受害者未交存部分、已交存保留；支持快照安装。全部是无状态静态方法，数据放在调用方持有的并行数组里 | **算法层可直接用**：多人账本的规则已经写好并有测试（`Tests/EditMode/Economy/`）。缺的是「谁持有这些数组、怎么同步」，即权威行为与网络层。注释 :155–156 写明权威选举、重连 epoch、结算策略尚未决定，没有替它猜 |
| 球电机里的账本 | `Runtime/BallMotor/KatamariBallMotor.cs:307–312`：`PlayerCapacity = 1`、`CommitCapacity = 256`、`ClaimCapacity = 8`、`BankRequestCapacity = 8` | 每个球的电机自带一份只有 1 名玩家的账本，吸收在本地「自己提交、自己裁决」（`Pickup/PickupAbsorbStepMath.cs:125–141` 的 `TryCommitAbsorb`） | **不能直接当多人账本**：多人时裁决方必须是一个共享的权威端，不能每个球自己说了算。电机这一份可以保留为「本地预测 + 显示」，确认值改由权威端下发（§2.4） |
| 交分 + 缩球 | `KatamariBallMotor.TryBank` :5645 / `TryBankWithReason` :5666（返回 0–8 的拒绝原因）、`ApplyBankShrink` :5745；公式在 `Runtime/BallMotor/BankShrinkMath.cs:53`（`TryPostBankDiameter`）、:82、:99；旧参数 `bankResidualFraction`、`minConversionDiameterWorldM`（`KatamariBallMotor.cs:226–227`）随逐跳规则改写；Python 模型 `Docs/Design/Gameplay/round_model.py:474` | 现状是一次性事务（门槛检查 → 账本事务 → 缩球 → 重建径向代理）；对战要改成逐跳（见 §2.5） | **单机可直接用**。多人时交分判定要搬到权威端，缩球要用权威端下发的结果；电机里这一份逻辑可以原样作为「执行确认结果」的那一半。调用方目前只有 CPU 驾驶 `Runtime/Ai/CpuBallPilot.cs:88`，场景里还没有交分区触发器 |
| CPU 四球对练 | `Runtime/Ai/CpuSkirmishBootstrap.cs:21`、`CpuBallPilot.cs`，实验场景 `Labs/CpuSkirmish/` | 一个场景里 4 个球、4 个电机，CPU 会去交分区交分（T60 原型） | 能复用的是「一个场景放多个电机」的装配方式（8 人局要放 8 个）和交分区的位置参数；CPU 本身不进第一版对战 |
| 远端代理（纯算法） | `Runtime/BallLayers/RemoteProxy/RemoteProxyMath.cs:112`；文档 `Docs/Design/BallLayers/RemoteProxy/README.md` | 远端球上已确认吸附物的外观缓存：去重、按世代/修订号排序、按渲染预算挑选；明确不进入碰撞、计分和 PvP | **算法可用**。README 写明「拥有数组的 Behaviour 与 Renderer 池留待后续」，组件没有写（T56） |
| 切关 / 岛开关 | `Runtime/Hub/LevelSwitchHost.cs`；规则与岛开关机制见 [ALL_MAPS_HUB §3.1/§3.2](<../StoryMode/ALL_MAPS_HUB.md>) | 一个场景、多座岛，按玩家位置开关岛（观战由强制开岛请求处理）；切关时给**唯一一个**电机换障碍表、地形、起始球径 | **单机可用，多人要改**：它假设场景里只有一个电机，而且 `SetActive` 只影响本机（§4.3）。对战场地要作为单独一座岛，本局所有参赛者和观战者都打开它 |
| 单人开局 / 回大厅 | `Runtime/Hub/HubLevelLauncher.cs:114`（`TryStartLevel` :549、`TryReturnToRoom` :737、传送 :1287）；`Runtime/Story/StoryRoundController.cs:120` | 单人、只在本地运行（注释 :101–106：`TeleportTo` 只能移动本地玩家，两个客户端各跑各的循环） | 「传送入场 → 入座 → 比赛 → 回大厅」的本地流程和传送写法可以照抄。回合控制器是单人的，不能当对战回合用 |
| 大厅显示 | `Runtime/Story/Hub/HubRoomHost.cs:13`（只读的提示显示）、`HubPanelDisplay.cs`；大厅重做设计见本地分析（未入库），结论：对战区有选图报名板、观战屏 | 单人大厅的面板与提示 | 面板组件可复用。西墙木板（加入 / 退出 / 投票 / 开始）和北墙黑板已做（B2），没有方形加入区 |
| 骑球座位 | `Runtime/Riding/BallRideStation.cs:113`（本地座位状态，`OnPlayerJoined` :231） | 每个球一个座位，由本地玩家坐 | 每个参赛者坐自己的球，座位代码可复用；8 个球就要 8 个座位 |
| 观战相关 | `Runtime/Diagnostics/BallFollowCamera.cs:10–19`：第二台 Camera 渲染进 RenderTexture，再用 RawImage 显示（调试用）；文档 `Docs/Design/BallPresentation/DEBUG_CAMERA.md:16` 写「ClientSim 与真实客户端都成立」，:59 写「实际显示未实测」 | 调试用的画中画追球相机 | 是现成的「相机 + RenderTexture + RawImage」写法，观战屏可以照这个做；在真实客户端里的显示效果还没测过 |
| 对战地图 vs_2 | `Docs/Design/Levels/_ref_wlk_vs2/`（被 git 忽略），由仓库外的适配脚本生成；换算口径与地形来源见 [ORIGINAL_PLACEMENT_FORMATS §3](<../../Research/KatamariBallRules/ORIGINAL_PLACEMENT_FORMATS.md>)；离线校验 `levelbuild.py check` 0 错误；地形 3,087 面，props 798 件（795 件可吸），33 个障碍固体（见 [ORIGINAL_PLACEMENT_FORMATS §3](<../../Research/KatamariBallRules/ORIGINAL_PLACEMENT_FORMATS.md>)、[PARITY_AUDIT](<../Parity/PARITY_AUDIT.md>) Divergences 表末尾的对战参考图各行） | 已转成我们的 v2 格式。出生点是临时选的场地中心附近平整点，**不是原作出生点**；53 个随机槽没有处理；`Loc/03K*` 的 302 面局部地面没有并入 | 离线数据可用，进 Unity 的导入另由 Unity 操作员做；原作 8 个出生点已查到，组 0、组 2 要修碰撞（§2.3） |
| 离线规则模型 | `Docs/Design/Gameplay/round_model.py`（交分、吞噬、重生、CPU 策略的模拟） | 模拟用 | 做参数推算用，不进运行时 |

小结：
- **可以直接用的**：账本算法（交分、KO、重生、快照）、交分缩球公式和电机里的执行代码、远端代理算法、本地传送与入座写法、调试相机的 RenderTexture 写法、vs_2 的离线数据。
- **新写的**（B2–B5 已完成，ClientSim 验证过）：联网层（同步变量、ownership、网络事件）；对战裁决与共享账本；西墙木板的加入 / 退出 / 投票 / 开始和锁名单；多人同岛（`LevelSwitchHost.SetStartOverride` 加 `VersusLocalFlow` 本地传送）；交分区光柱、逐跳结算与 60 s 轮换；吞噬、重生、弃权；远端球显示（最小版，粘附物只是发送端自报的 5+5 个灰色替身）；结算实景演出。
- **未做**：观战相机与玩家标记（B6 进行中）；远端球粘附物的真实外观（T56 `RemoteProxyMath` 未接入）；「等全员入座再开赛」。

## 2. 一局的状态机

### 2.0 角色与对象

- **对战裁决** `VersusMatch`（Manual 同步）：阶段、名单（8 格）、选票、所选图、倒计时开始时刻、出生槽位、结束时刻、上一局结果、`epoch`。它的 owner 就是本局的权威端。
- **共享账本**（挂在同一个 `VersusRound` 物体上，随 `VersusMatch` 的 owner 走）：不直接用 `GrowthLedgerMath`，因为后者的列是字符串（玩家 / 物件 / 请求号），800 件字符串同步不现实，它的提交表也有 256 条上限。改用整数版 `VersusLedgerMath`：`VersusLedger`（Manual，8 格行：确认增长体积、分数、已裁决交分序号、卷入件数、最大直径、冲刺次数，加最近 32 条提交的增量环）、`VersusLedgerSnapshot`（Manual，物件归属全量快照，1024 行 × 4 位 = 512 B）、`VersusLedgerClient`（None，本机侧：发吸收批、对账、撤销、发交分跳）。规则与 `GrowthLedgerMath` 一一对应：(物件, 回合代次) 先到先得；重发幂等；快照加增量合并。B5 另加了 KO / 重生相关的 5 列（`koStamps`、`koCounts`、`koBy`、`respawnSlots`、`clumpCounts`）。
- **西墙木板**（`VersusMaps`，能点的纸面板）：游戏菜单与状态。左栏是地图列表（投票），右栏随阶段换：名单与「加入 / 退出」、倒计时与锁定、比赛中的观战遥控、结算演出时的提示。玩家点按钮发请求给对战裁决的 owner，名单只由 owner 写（§3.2）。
- **北墙黑板**（`VersusStatus`，只看的板岩屏）：观战画面与对局结果，不放倒计时。
- 准备阶段的状态（名单、倒计时、锁定）都显示在西墙木板上。
- **玩家球**（`VersusBallSync`，8 个场景对象，每个 Manual 同步；本局没用到的槽位不激活）：位置、速度、显示直径、朝向由坐在这个球上的玩家写，即该球对象的 owner。这些是**表现数据**，不参与判定。
- **本地电机**：每台机器上最多 8 个电机。自己的那个由本地输入驱动；远端的最多 7 个只用同步来的位置插值显示，不跑吸收和计分（规则见 [02](<../../02_TECHNICAL_CONTRACTS.md>) 开头的玩法不变量：「avatars and remote decorations never decide gameplay collision」）。

阶段沿用账本已有的 `LedgerPhase`（`GrowthLedgerMath.cs:12`）：Lobby → Ready → Preparing → Playing → Settling → Results，再回 Lobby。下面每一步写清对应哪个阶段。

```mermaid
stateDiagram-v2
    [*] --> Lobby
    Lobby --> Ready: 名单 ≥2 人且有人点「开始」
    Ready --> Lobby: 锁名单前人数 <2
    Ready --> Preparing: 倒计时剩 3 s，锁名单
    Preparing --> Playing: 全员入座或超时
    Preparing --> Lobby: 锁定的人全部离场
    Playing --> Settling: 时间到 / 只剩 1 人
    Settling --> Results: 截止前收到的请求处理完
    Results --> Lobby: 演出结束，名单保留
```

### 2.1 大厅等待（Lobby）

- **权威**：对战裁决的 owner。实例里第一个人默认是所有对象的 owner；之后谁持有，就沿用谁。
- **同步**：阶段、上一局结果（名单、积分、名次），供大厅屏显示。
- **玩家做什么**：在西墙木板上点「加入」进名单，点「退出」离开名单；离开房间（`OnPlayerLeft`）也视为退出。请求用 `SendCustomNetworkEvent(NetworkEventTarget.Owner, …)` 发给 owner，owner 用 `NetworkCalling.CallingPlayer` 核对发送者后改名单，再把名单以玩家 id 数组同步出去。请求都是设定状态、幂等：走一个 `[NetworkCallable] OwnerRequest(playerId, kind, arg)`，同名事件按序。不做区域检测，所以没有触发器事件，也不需要位置复查。
- **一局结束后**：演出 18 s、柱子保持 10 s 后回到准备，名单保留，等名单里的人点「开始」。名单里的人在下一轮保持加入，除非自己点「退出」。
- **什么时候能加入**：Lobby、Ready、Results 能加入，Results 里加入的进下一局（填空格）；Preparing 和 Playing 里加入被拒绝。
- **选图（投票）**：名单里每人一票，在西墙左栏的地图列表上点选，可以改票；投票只在 Lobby 和 Ready 里收。锁名单（t = 5 s）那一刻按票定图：只数「能玩且装得下整张名单」的图，票数最多的图获胜，平票由 owner 用服务器毫秒做种子抽，所有端结果一致；没有有效票沿用上一局的图（装不下则取第一张合格图）。锁定后加入 / 投票一律拒绝。
- **满员**：名单上限 = 所有能玩的图里最大的推荐人数（≤ 8）。推荐人数更小的图只是「装不下名单就不能赢」（板上显示「不可选」、按钮灰），不让第 5 人进不了（除非能玩的图都 ≤ 4）；已投给它的票在有人加入使名单装不下时清零（owner 2026-12-04 确认）。超过上限的人点「加入」被拒绝，木板上写「已满」。

### 2.2 倒计时（Ready → 锁名单）

- **触发**：名单 ≥ 2 人（最少 2 人，§6 Q7）时，名单里任何人点「开始」才开始倒计时，每局都一样，不自动开。点击请求发给 owner，owner 写入「倒计时开始时刻」并同步。用的是服务器时间（`GetServerTimeInSeconds`），各端自己算剩余秒数；官方示例的做法就是只同步开始时刻，不逐秒广播。
- **倒计时长度**：[01 §6](<../../01_GAME_DESIGN.md>) 的原型值是 8 s，按 owner 决定在剩 3 s 时锁名单。8 s 只是项目值，列为可配置。
- **剩 3 s 前**：有人点「退出」或离开房间 → 从名单移除；人数掉到 < 2 → 取消倒计时，回 Lobby，`lockNote = 4`（已取消）。ClientSim 里测到状态行直接回「再来 N 人开局」，西墙板上没有「已取消」字样。
- **剩 3 s 时**：owner 冻结名单（最多 8 个玩家 id），按票数定图，分配槽位 0–7，阶段进 Preparing，同步。**锁定后到比赛结束**点「退出」等于弃权：他的格子保留并标为已离开，已交的分保留但不参与排名；名单人数掉到 < 2 时整局结束。
- **锁定后才来的人**：进下一局。他可以点「加入」，但不进本局名单。

### 2.3 传送入场（Preparing）

- **权威**：裁决 owner 决定每个槽位的出生点和本局 `roundId`。**传送由每个玩家在本地执行**，因为 `TeleportTo` 只能移动本地玩家（`HubLevelLauncher.cs:101–106` 已写明）。
- **场地开关**：名单里的玩家和选择观战的人在本地打开对战场地岛，其他人不开（§4.3）。
- **出生点（vs_2，owner 2026-11-23：用满原作 8 个槽）**：
  - 原作数据：WLK `ssCoreInit_vs_2` 有 8 个槽，初始直径都是 1500 mm。位置来自同一张静态表；场景里没有出生 Transform，`MapData.warpData` 为空（[PARITY_AUDIT](<../Parity/PARITY_AUDIT.md>) Divergences 表「对战参考图的出生点」行）。8 个槽分成 4 组，每组 2 个点，同组两人面对面。读取链在 WLK `Game_Core.sInitStatus`：VS 模式按「有效槽数 ÷ 2」和开局点编号选组（本地分析（未入库），结论如此）。
  - 4 组的状态与要做的修正：组 1（槽 2/3）、组 3（槽 6/7）球底正好贴地，可以直接用；**组 0**（槽 0/1）的点在便利店 `CONVENI03_F` 屋顶上，要给它补碰撞，否则球会掉到地面；**组 2**（槽 4/5）与 `VSGREEN01_E` 的盒子相交，而原作里这件 `u8NoCrash=1`，要按原作改成不碰撞。
  - 分配：8 人局 8 个槽全用；人少时照原作做法**随机抽组**，按组整对使用，凑够人数为止。具体抽法（几组、怎么随机）照原作读取链实现，不另立规则。
  - 朝向：用原作 `s32Dir`；换算到我们坐标时要整体加 180°（`−p/100` 等于绕 y 轴转了 180°），这样同组两人才是面对面。
  - 这些点用关卡数据的 marker 表示。字段怎么写，等「多出生点」这一格式问题研究完再定（§6.2）。
  - 其他图：初代 V_00–V_04 每张只有 2 个原作出生点，3 人以上时要补点，补点方案另行决定（§6.2）。
- **重生点**：被吞后的重生沿用同一组出生点（§2.4）。
- **入座**：本地传送到自己槽位的球后，直接入座（沿用 [HUB_LOOP_PLAN](<../StoryMode/HUB_LOOP_PLAN.md>) 的「选关 → 开始 → 传送并直接入座」）。
- **进 Playing 的条件**（已实现）：倒计时开始时刻 + 8 s 就是传送时刻，也是整局计时的起点，Playing 在这一刻由 owner 写入；每个客户端按同步的开始时刻和服务器时间自己在这一刻传送，不等「全员入座」。等入座再加 3 s 开赛的做法留到 B3（那时才看得到别人的球，起跑公平才有意义）。
- **掉线**：名单锁定后有人离开实例，他的格子保留并标为已离开（槽位不重排）。Ready / Preparing 期间剩 < 2 人时回 Lobby 并标 `lockNote = 4`（已取消），其余人传回对战区；Playing 期间剩 < 2 人时提前进 Results（`EndedEarly`），其余人传回对战区。

### 2.4 比赛中（Playing）

**计时**：`比赛开始时刻 + 局时`，默认 180 s。各端自己算剩余时间。圆环中间显示剩余分钟数（向上取整），**最后 60 s 进入隐藏阶段**：计时变红、显示秒数；HUD 只显示自己的分和所有人的名次；结算前他人的分显示为「?????」（最后一分钟少发他人分，对网络也有利）。

**吸收（物件归属）**
1. 玩家本地照常跑吸收判定，**先在本地显示吸附**（预测）。确认之前，这次收益不能交分、不能用于吞噬判定（[02](<../../02_TECHNICAL_CONTRACTS.md>) §5）。
2. 本地把「物件行号 + 回合代次」攒成一批（声明 = 行号 | 代次 << 16，一件 4 B，每批 ≤ 8 件），每 0.25 s 发一次 `OwnerAbsorb(玩家号, 声明[], 批号, 冲刺累计)` 给 owner。
3. owner 用 `VersusLedgerMath.ResolveClaim` 裁决：同一 (物件, 回合代次) 先到先得；已是自己的算幂等（不双计），别人的拒绝，代次不符拒绝；只在 Playing 且未过截止、玩家在场时收。增量写进 32 条的增量环，`commitSeq` 单调增，owner 每攒 24 条或 5 s 发一份全量快照。**owner 不校验球的位置和尺寸门槛**：声明只带行号和代次，增长量取自 owner 自己的物件表（不信客户端），但不核对球是否够得着、够不够大；**冲刺次数由客户端自报**，owner 取最大值（只计被确认批带上来的），可被篡改。第一版按「不防作弊」取舍，要防需要用球位置样本。
4. 客户端靠归属表对账：`owners[row] == 我` 确认；是别人则被拒，本机 `UndoAttach` 撤销吸附（ClientSim 实测：球径回到账本确认值，计数不回退）；为 0 表示待确认，1 s 没结果或 owner 换人（`epoch` 变）就重发同一批。他人确认的物件在本机隐藏。增量环覆盖不到（缺口）时只告警并等下一份快照，不猜；**缺口不取消本局**。远端球的粘附物目前仍是发送端自报的 5+5 行灰色替身，没有改读确认归属，`RemoteProxyMath` 未接入。

**交分区**
- **位置**：vs_2 原作没有交分区（两作的对战没有这个机制），所以交分区是**项目放置**的。第一版取 4 个锚点：在场地缓坡平台上选 4 个离出生点足够远、地面平整的位置，并保证两两之间有通路，不做独木桥（[01 §2](<../../01_GAME_DESIGN.md>)）。锚点用关卡 marker 表示，字段名不在本文定。
- **轮换**：同时只有 1 处激活，开局即有；每 60 s 换一处，到 0 立刻在别处刷新，没有空档；一局（180 s）3 处，与整分钟对齐。区上的 UFO 图标显示该处剩余秒数（60→0）。激活的是哪个，由 owner 按「开始时刻 + 编号」算出来，只同步起始编号。
- **交分（逐跳）**：
  1. 玩家的球在激活的交分区里（半径 3 m、垂直 4 m，项目值），每 0.5 s 本地发一次 `OwnerHop(玩家号, 序号, 锚点号, 冲刺累计)` 给 owner。幂等键是「格内递增序号」：owner 记每格已裁决的最大序号，≤ 它的重发一律不再计；落选的跳（未亮区、太早、不足一跳）也算已裁决。
  2. owner 检查：Playing 且未过截止、玩家在场、序号大于已裁决、锚点是当前激活的（或 0.5 s 内刚过期的上一个）、距上一跳 ≥ 0.5 s（留容差）、确认直径 − 0.1·D0 ≥ D0（D0 为本图开局直径）。**不校验球的位置**。通过后积分 += 10，确认增长体积改成新直径对应的体积。
  3. 玩家收到后，本地电机把直径减 0.1·D0。缩球是确认后才做，不预测。
  4. ClientSim 实测：开局径 1.5 m，每跳直径 −0.15 m、+10 分，6 跳后 1.508 m（浮点毫米级误差，允许 0.5 mm 容差）、60 分，之后不再有跳；球在非激活锚点上 5 s 内一跳也没发。光柱是最小版（圆柱加地面圈、单色半透明），UFO 图标和 60→0 倒计时数字没做，`GetAnchorSecondsLeft()` 已给读数。

**缩球规则**：每跳直径 `D ← D − 0.1·D0`，`D0` 取本局开局直径（按图配置）；`D − 0.1·D0 < D0` 时不再跳。没有 0.55 m 之类的绝对门槛。

**每跳分**（owner 2026-11-27）：在光柱里每跳固定 10 分，不随地图、开局直径、第几个区、剩余时间、球径变化。第一版不做ブラザー（宝箱道具里的加分物），所以所有人都是 10。以后做ブラザー时，持有者每跳 15，被卷入就丢掉、回到 10。依据：[OPEN_DECISIONS](<../../OPEN_DECISIONS.md>)「交分与回合规则」(b)。

**球速**（owner 2026-11-27）：球速的绝对值和随球径的曲线都按原作 WLK 的速度表，单人和对战一起改；vs_2 接原作 18 号倍率表。原作的实际速度随球径上升，但比球径涨得慢；已写入代码，待 Unity 验收，本文不写公式和数值。依据：[PARITY_AUDIT](<../Parity/PARITY_AUDIT.md>) Divergences 表「球速随球径」行。

**玩家吞玩家**
- **判定只用确认值**：A 的确认直径 ≥ B 的确认直径 × 比例阈值（[01 §3](<../../01_GAME_DESIGN.md>) 的原型值 1.35，PROVISIONAL；原作实测只得到范围：直径比大于 1.0、不超过 1.65，3 个样本是 1.65、1.86、约 2.1，没有接近门槛的样本），两球接触，B 不在等待重生或保护期内，两人都在场，局在进行。
- **接触怎么判**：由 owner 用两球最近一次同步的位置和确认半径来判：中心距 ≤ rA + rB + 0.2 m + 0.15 × (rA + rB)（容差是 PROVISIONAL，看多客户端实测的 `swallows noContact / noPosition` 比例再调）。接触由攻击方提出请求，一对一：请求带被吞方的「命数」，被吞后进入等待，后续请求被拒（`stale`），反向请求比例不足也被拒；同一对玩家只出一份裁决（02 §7）。
- **比例不够**：互相弹开，只做本地表现，不进裁决。
- **被吞的事务**（`VersusLedger.OwnerSwallow`）：已交存积分保留，**球径不重置**（球径保留只有 1 个原作样本，ClientSim 里重生后直径与吞前相同）；吞人方不加分、不加径（份额 0，项目自选），只让「卷入塊次数」+1，结算判奖读它，所以攻击方拿多少仍是开放项（§6 Q4）。生命状态不同步，由服务器时间和 KO 时刻推出。
- **重生**：等待 6 s（PROVISIONAL，原作约 5–6.2 s），owner 从本图 8 个出生点里选「到最近敌球表面距离最大且不重叠」的点，球保持原直径传送过去，之后保护 3 s（PROVISIONAL）：不能被吞、不能吞人、不能交分，保护期内重发的吞噬请求被拒（ClientSim 测到 `shielded=1`）。「附近还有资源」（01 §3）没做。保护期内能不能吸道具：现按设计只在等待重生时拒吸收，是否保护期也拒待 owner 定。
- **本地表现**：被吞者用电机现有 `SetMenuOpen` 加 `CancelDash` 冻结，相机不挂敌球，显示「XX 吸走了你！」加倒计时；吞人方显示「吸走了 XX！」；保护期半透明壳（只读了对象状态，没拍截图）；远端球在等待期隐藏。等待期间冲刺蓄力能否被电机拦住没查（待定）。
- **场内弃权**：骑手面板「下车（点两次）」下方加「弃权（点两次）」按钮，点两次发 `RequestLeave`，本机见自己那格被标记离开即回对战区。不新增输入绑定，也不改共享输入代码（长按方案要改输入适配器，否决）。

**掉线**
- **普通玩家离开**：`OnPlayerLeft` → owner 把他的格子标为已离开。他的球变成不可交互；已交存积分保留，但不参与排名，第一版按「退出」显示。剩 1 人时提前结束，标注「对手离场」（01 §6）。
- **owner 离开**：VRChat 自动指派新 owner。新 owner 在 `OnOwnershipTransferred` 里：
  1. 以最近同步的状态为准，epoch 加 1。
  2. 继续计时，因为终点是服务器时间，不受影响。
  3. 玩家看到 epoch 变化后，重发没被确认的吸收批和交分跳；`hopDecided` 与归属表保证不丢、不双计。
  4. 如果新 owner 发现同步状态不完整（例如增量序号断档），现在只告警并等下一份快照，**没有做**「取消本局、不宣布赢家」（[01 §6](<../../01_GAME_DESIGN.md>)、[02 §8](<../../02_TECHNICAL_CONTRACTS.md>)）；owner 切换的多客户端行为未验证。

**迟到加入**：VRChat 会把同步变量发给迟到者（官方：同步变量会补发，事件不会）。迟到者在大厅里看到「比赛进行中」，可以选择观战（§4），不进本局名单（不补位，§6 Q8）。

### 2.5 结束结算（Settling → Results）

- **截止**：到时刻 owner 进入 Settling。只处理**截止前已经收到**的请求；截止之后才到的吸收和交分请求一律拒绝（[02](<../../02_TECHNICAL_CONTRACTS.md>) §7 的建议做法）。未交存的体积不自动兑换（01 §2）。
- **排名**：按已交存积分排序，再叠加奖励层：3 档，称号依次是扑通扑通奖 / 美滋滋奖 / 捏把汗奖（原作ドキドキ / ワクワク / ハラハラ，英文 Love-Love / Skip-Skip / Wow-Wow）。每局从奖项池随机抽 3 种、互不重复，对应三档；每档第一名 +50 pt，并列的人都得（OPEN_DECISIONS (d)）。项目在结算时才公布，局中和开局不预告。
  - 三档固定称号：扑通扑通奖 / 美滋滋奖 / 捏把汗奖（owner 2026-12-04），对应原作「ドキドキボーナス / ワクワクボーナス / ハラハラボーナス」。揭晓用国王念白式的句子，例如「卷进东西最多的是……XX！」；某一项全员为 0 时谁都不发 +50，念白「这一项……谁都没做到！」。念白的中文定稿文字由面板设计出，见 `.work/notes/reports/vs_panel_design.md`。考核项每局从池中随机抽 3 项，原作 18 局里见过 6 种（`.work/notes/research/kball_video.md`「第二轮」R2-4 奖励汇总）。
  - 第一版池 4 种：卷入物件数、卷入塊次数、最大直径、冲刺次数。最大直径指整局达到过的峰值，不是结束时的直径。
  - 道具使用次数、ブラザー数依赖宝箱道具系统，等那个系统做了再加入池子。
  - 冲刺次数这一项要等冲刺的触发问题修好才有意义：现状是马达侧正常，蓄力时间过长且无提示，owner 在 VR 里没触发过。
  - 同分并列，不按网络先到的毫秒定冠军。
- **同步**：结算时对战裁决一次性写入 `awardMetric`、`awardValue`（最大直径的单位是毫米整数）、`lastRosterIds`、`lastScores`（含 +50 奖金，北墙名次按总分排）、`lastEndTime`；Manual 同步一次，迟到的人也能收到。北墙黑板的结果和演出都读这一份。
- **Results = 实景结算演出**（owner 2026-12-04）：到时先把参赛者传回多人对战区、面朝北墙黑板，再在黑板前播演出。方向甲「替身柱阵」：每人一根槽位色柱、柱顶放项目自己的球皮肤；三项奖励逐项揭晓，数字一起滚动后最高者打下光柱 +50（并列者同时打）；最后按总分把柱子从低到高升起，第一名彩带。`ResultsSeconds = 18`，不可跳过；固定领奖台已删除。时间线：0 s「结果发表！」、2·6·10 s 报三项、4.6·8.6·12.6 s 光柱 +50、14 s 升柱、16.5 s 第一名、18 s 结束；柱子保持到约 28 s、1 s 沉回，这段在 Lobby 里各客户端本地从 `lastEndTime` 继续算，不同步、不挡开局。
  - 每台客户端本地播放（`VersusResultShow`，无同步字段），画面完全由「服务器时间 − `lastEndTime`」经纯函数 `VersusShowMath` 算出，迟到或卡顿的客户端直接看到正确的那一刻，不补放彩带。取消的局不播，只剩 1 人的 Results 照播。
  - 总分到升柱那一拍才公开；之前每人只看得到自己的分，旁观者看到「?????」。
  - 低特效开时不打光柱、不放彩带、第一名不弹，柱子在各自节拍上直接跳到目标高度（ClientSim 实测）。
  - **柱高 0.4–0.98 m**（设计原为 0.4–1.3 m）：保持期柱加球不能挡住北墙「上一局」版式的奖项行。眼高 1.6 m、距柱列 3.5–4.5 m、黑板在柱列后 0.92 m 时，奖项行最低线在世界 1.475 m，所以柱高上限 0.98 m、第一名升幅 0.58 m、再加弹高 0.15 m 和球 0.32 m，最高 1.45 m；光柱和彩带不超过 1.857 m（演出文字最低线 1.925 m）。数写在 `VersusShowMath`，`VersusLayout` 载入时校验。名牌宽 0.46 m（设计 0.6 m 与 8 人中距 0.5 m 冲突），名字自动缩字号、超出截断。
  - 对战板文字现为单语中文；演出音效（开场、滚动、叮、号角）没做（无素材）。
  - 依据：`.work/notes/reports/vs_panel_design.md`「1130」各节，分镜 `.work/vs_panel_design/showA_zh.png`。

### 2.6 回对战区

- 每个参赛者在本地离座，`TeleportTo` 到多人对战区、面朝北墙黑板，关闭场地岛（观战者同理）。这里沿用 `HubLevelLauncher.TryReturnToRoom` 的写法，但目的地改为对战区。Results 到 18 s 后阶段回 Lobby，名单保留并并入 Results 里加入的新人、选票清零，不自动开始，等人点「开始」（§2.1；ClientSim 看到 `phase 5 -> 0` 与名单保留，18 s 本身没有计时核对）。一局被取消时也传回对战区。回程落点按名单格号，是 8 个看不见的 `VersusReturnSpot_n`；ClientSim 里一局结束只发生一次传送，落点符合。
- owner 重置场地：所有物件世代 +1、恢复原位。交分区下一局从头 3 处重新开始。
- 有人在 Results 阶段离开实例，不影响已经写好的结果。

### 2.7 每张图的推荐人数

owner 2026-11-23 决定：人数上限 8，每张图另配推荐人数；超过推荐人数的图，在选图时置灰或给出提示（见 [OPEN_DECISIONS](<../../OPEN_DECISIONS.md>)「Owner decisions 2026-11-23」）。

| 图 | 推荐人数上限 | 依据 |
|---|---|---|
| WLK vs_2（`03_C_VS`） | 8 | owner 2026-11-23；原作 8 个出生槽，场地约 107 × 66 m |
| WLK vs_3（`05_E`） | 8 | owner 2026-11-23；原作 8 个出生槽，开局球径 30 m |
| WLK vs_1（`16_ROOM`） | ≤ 4 | owner 2026-11-23；主碰撞外包约 8.0 × 3.8 m |
| 初代 V_00–V_04 | ≤ 4 | owner 2026-11-23；A 区墙脚半径约 3.3 m，原作只有 2 个出生点 |

- **选图时**：名单人数已经超过某张图的推荐人数时，这张图在西墙木板的地图列表上置灰并写原因。置灰还是只提示，以 owner 的「置灰或提示」为准，交给面板设计决定。
- **名单上限**：取所选地图的推荐人数与 8 中较小的一个（§2.1）。
- 推荐人数是地图数据的一部分，字段名等格式研究后再定（§6.2）。

## 3. VRChat / Udon 约束

本节只摘官方文档的原句（2026-11-21 抓取），引号里是原文。社区库 `VRChat-Agent-Creator-Library` 只用来找页面；它和官方或 SDK 有出入的地方，以官方/SDK 为准（见 §4.1）。

### 3.1 同步预算（官方原文）

- [Networking Specs & Tricks](https://creators.vrchat.com/worlds/udon/networking/network-details/)：
  - 「Udon scripts can send out about **11 kilobytes** per second.」
  - 「Udon scripts with manual sync are limited to roughly **280,496 bytes** per serialization.」
  - 「Udon scripts with continuous sync are limited to roughly **200 bytes** per serialization.」
  - 「Each manually-synced object is rate limited as a factor of the data size. The more it sends, the more its send rate is limited.」
  - 超限时：「Manual behaviours will cache the event and try again … the data will not be sent nor received」。
  - 「make sure to always initialize those arrays … If any of the synced arrays are left uninitialized - the behaviour will not sync!」
  - 「Udon's networking prioritizes synchronized game objects that are currently visible to the local user.」
- [Network Events](https://creators.vrchat.com/worlds/udon/networking/events/)：
  - 「Network events are not repeated for late joiners … Don't use network events for important logic or state changes that are relevant for late joiners.」
  - 最多「**eight** parameters」。
  - 默认「**5 events per second**」，可配置到「**100 events per second**」。
  - 「Total outgoing data is hard-capped at approximately 18 KB/s … in practice it is unlikely you will see more than 8-10 KB/s.」
  - 「the _receiving_ UdonBehaviour **must not** use sync mode `None`」。
  - 发送者可以取到：`NetworkCalling.CallingPlayer`。
- [Late Joiners](https://creators.vrchat.com/worlds/udon/networking/late-joiners/)：迟到者会收到同步变量的最新值（`OnDeserialization`）；「Events are **not** replayed.」
- [Network Components](https://creators.vrchat.com/worlds/udon/networking/network-components/)：
  - `GetServerTimeInSeconds()`：「Every client in the instance sees approximately the same value」。
  - 「Server time wraps around … Use `CalculateServerDeltaTime`」。
  - 官方示例：「you can sync a countdown by syncing only its start time rather than the remaining seconds」。
  - `IsClogged`、`OnPostSerialization` 的 `byteCount` 可以用来量实际发了多少字节。
- 每秒同步次数：官方没有给出 Manual 同步的固定频率，只说按数据量限速；Continuous 的发送频率官方页面里**未查到**。所以本文的频率是设计目标，要在真机上用 `OnPostSerialization.byteCount` 和 Debug Menu 6 实测。

### 3.2 ownership（官方原文）与本设计的规则

- [Object Ownership](https://creators.vrchat.com/worlds/udon/networking/ownership/)：
  - 「Only the **owner** of a networked object can modify its synchronized Udon variables.」
  - 「If the owner leaves the instance, VRChat **automatically assigns** a new owner.」
  - 「When the current master leaves, a new master is chosen from the other players in the instance before `OnPlayerLeft` is called.」
  - 「You must not rely on any particular player becoming master.」
  - 「Don't rely on master if you can avoid it!」
- [Network Components](https://creators.vrchat.com/worlds/udon/networking/network-components/) 关于 `OnOwnershipRequest`：「This logic runs locally on both the requester and the owner, so be aware that disagreements in logic between the two will cause a desync.」

本设计因此规定：
1. **一局只有一个裁决对象**（`VersusMatch`，下称「对战裁决」）。它的 owner 就是本局的权威端。开局时由名单里点「开始」的那一方（或倒计时结束时的 owner）持有，整局不主动转移。
2. **玩家不 SetOwner 裁决对象**：玩家的请求（吸收、交分、吞噬、离场）一律用 `[NetworkCallable]` 事件发给 owner（`OwnerRequest`、`OwnerAbsorb`、`OwnerHop`、`OwnerSwallow`；U# 在 SDK 10 下认 `[NetworkCallable]`，已编过），由 owner 用 `NetworkCalling.CallingPlayer` 核对发送者。这样就避开了「抢 owner」的竞态。
3. **每个玩家球有一个自己 owner 的对象**（球位置、朝向、显示尺寸），只由该玩家写。权威数值（确认体积、积分、生命状态）不放在这里，放在裁决对象上。
4. owner 掉线时 VRChat 会自动指派新 owner，但未同步出去的状态（还在请求队列里的吸收）会丢失。新 owner 在 `OnOwnershipTransferred` 里从最近一次同步的快照继续，并把 `authorityEpoch` 加 1。玩家在 epoch 变了之后，重发还没被确认的请求，靠幂等键去重。这与 [02 技术契约](<../../02_TECHNICAL_CONTRACTS.md>) §8 一致。
5. 不用 master 作为权威，只用 owner。

### 3.3 8 人带宽：哪些实测、哪些仍是估算

**出站字节没有实测。** ClientSim 里 `OnPostSerialization` 不触发，日志的 `bytes` 恒为 0；要回填必须用 Build & Test 的多个客户端看 `[versus-sync]` 和 `[versus-ledger] OWNER` 行（格式见各批报告）。每次序列化的协议开销官方没有给数（未查到），下表按每次约 30 B 估算。

| 数据 | 谁写 | 每次大小 | 频率 | 8 人时（估） | 状态 |
|---|---|---|---|---|---|
| 球的位置、速度、显示直径、朝向（每个球一个对象） | 该玩家 | **数据 29 B**（位置 12 + 速度 6 + 直径 2 + 旋转 4 + 时间戳 4 + 标志 1，装配汇总行 `payload 29 B`），加开销约 60 B | 位置误差 > 0.15 m 或速度变化 > 1 m/s 时在 0.1 s 后发，否则每 0.5 s 一条心跳；设计 2–10 次/s | 每人出站约 0.1–0.6 KB/s；每台机器收 7 个远端球，入站约 0.7–4 KB/s | 数据大小是实测（代码常量）；发送触发频率在 ClientSim 里测到推球时约 5 次 / s（5 s 窗内 25–28 次触发），静止只有心跳；**出站字节未实测** |
| 球上粘附物（行号 + 位姿） | 该玩家 | 整组 121 B 数据 | 行集合变化时发，≤ 1 条/s | 约 0.15 KB/s | 估算 |
| 裁决状态 `VersusMatch`（阶段、名单、选票、出生槽位、`starterId`、`lockNote`、上一局结果等标量） | 裁决 owner | 数据约 105 B，加开销约 135 B | 有变化才发，峰值 ≤ 5 次/s | owner 出站 ≤ 0.7 KB/s | 估算 |
| 账本行 + 增量环（8 格行 224 B、环 32×3 = 96 B、标量 16 B；B5 加 88 B） | 裁决 owner | 数据 336 B（含 B5 约 420 B），加开销约 370–450 B | ≤ 5 次/s，攒满 24 条立即发 | 峰值约 1.9–2.2 KB/s | 估算 |
| 物件归属全量快照（1024 行 × 4 位 = 512 B + 8 B） | 裁决 owner | ≈ 550 B | 每 24 条提交或 5 s | 峰值约 0.9 KB/s，平时 0.2–0.4 KB/s | 估算 |
| 吸收批事件 `OwnerAbsorb` | 各玩家 → owner | ≤ 8 声明 × 4 B + 12 B ≈ 44 B | ≤ 4 次/s（`NetworkCallable(10)` 上限 10） | 每人出站约 0.3 KB/s；owner 入站约 2 KB/s | 估算 |
| 交分跳 `OwnerHop`、吞噬接触请求 `OwnerSwallow` | 各玩家 → owner | 16 B / 3 个 int | 交分 2 次/s；接触每对每 0.25 s 一条 | 可忽略 | 估算 |

合计（估算，沿用 B3、B4 报告）：
- **权威端出站** ≈ 5 KB/s，约为官方「about **11 kilobytes** per second」的一半。
- **普通玩家出站**：球 + 请求，约 1 KB/s。
- **每台机器入站**：7 个远端球 + 裁决 + 账本 + 快照，约 6–7 KB/s（权威端另加请求入站约 2–3 KB/s）。官方页面只给出站上限，**入站上限未查到**。
- **网络事件**：每人每秒 ≤ 4 个吸收批，在默认「**5 events per second**」以内；总出站远低于「approximately 18 KB/s … in practice … 8-10 KB/s」。

风险：
- Manual 是「按数据量限速」（官方原文见 §3.1）。所以继续用**「小增量 + 低频全量快照」**：裁决对象**不能**每次都发 798 件的完整归属表；增量、快照、裁决状态分成三个对象，8 个球各是独立对象。
- 8 个远端球的粘附物显示要限数量，否则远端代理的渲染和数据量会随件数增长。规则见 [OPEN_DECISIONS](<../../OPEN_DECISIONS.md>)「Owner decisions 2026-11-23」「球上粘附物件限显示数量」条；本文不展开实现。
- 估算里每次序列化 30 B 的开销、各对象的实际发送频率，都要用 8 个客户端的 `[versus-sync]` / `[versus-ledger]` 行实测回填。

### 3.4 ownership 转移的坑（本设计要绕开的）

1. **双写**：两个人同时 `SetOwner` 同一个对象，后到的会把先到的写覆盖。所以玩家不对裁决对象 SetOwner（§3.2-2）。
2. **转移瞬间的空窗**：`SetOwner` 之后、`OnOwnershipTransferred` 之前，新 owner 写的变量不保证会发出去。规则：新 owner 先等到 `OnOwnershipTransferred`，再改状态、调 `RequestSerialization`。
3. **owner 离开时丢队列**：owner 本地还没同步的请求和提交会丢失。规则：提交以同步变量为准，网络事件只当作「请求」；玩家对没被确认的请求超时重发（§2.4）。
4. **`OnOwnershipRequest` 两端各算一遍**：两端判断不一致就会失同步。规则：裁决对象的 `OnOwnershipRequest` 只在「当前 owner 已不在名单里」或「本局已结束」时返回 true，判断只依赖已同步的变量。
5. **未初始化的同步数组让整个行为不同步**（官方原文见 §3.1）：所有同步数组在 `Start` 前就要定长分配。
6. **接收网络事件的行为不能是 `BehaviourSyncMode.None`**：仓库里现有的所有行为都是 None（§1），新写的裁决和球同步行为必须用 Manual。

## 4. 观战

owner 已定：观战可开关；等待时在多人面板上显示；有两种视角，鸟瞰和跟随，第一版都做。

### 4.1 能不能用：官方与 SDK 证据

- **Camera 是允许的组件**。[Allowlisted World Components](https://creators.vrchat.com/worlds/whitelisted-world-components/) 的「Unity Components」里列了 `Camera`，「Unity UI」里列了 `RawImage`（原文：「The following is the complete list of scripts usable within worlds. Components that are not in this list will not work.」）。
- **俯视相机 + RenderTexture + 叠加玩家点，就是官方示例的做法**。[Minimap 示例](https://creators.vrchat.com/worlds/examples/minimap)：「A camera, which is a part of a prefab, captures your scene from above」；「The position of the local player is taken and passed through to a special shader (`MiniMap Blit`)」；「You can also control the update rate by simply calling `Graphics.Blit` more or less often.」
- **Udon 里调用 `Camera.Render()` 和设置 `targetTexture`**：本项目装的 SDK 3.10.5 自带示例 `Packages/com.vrchat.worlds/Samples/GraphicsBlitExampleScene/Graphs/MiniMap.asset` 里有 4 处 `UnityEngineCamera.__Render__SystemVoid` 和 `__set_targetTexture__`（2026-11-21 在 Windows 上 findstr 查到）。所以这两个 API 在 Udon 里是开放的。社区库有一页写「`Camera.Render()` 禁止」，与 SDK 示例矛盾，**以 SDK 示例为准**；实际能否编译，最后以 U# 编译为准。
- **正交相机**：`orthographic` 的 setter 在 SDK Samples 里没有用到。做法是在 Inspector 里预先设好正交和 `orthographicSize`，运行时只开关这台相机，不用在 Udon 里改投影方式。
- **仓库已有写法**：`Runtime/Diagnostics/BallFollowCamera.cs:10–19` 是「第二台 Camera → RenderTexture → RawImage」的调试画中画，[DEBUG_CAMERA](<../BallPresentation/DEBUG_CAMERA.md>) 写明它在 ClientSim 和真实客户端都能工作，但实际显示效果「未实测」。
- **性能代价**：官方页面里没有查到具体数字（**未查到**）。能确定的只有：每多一台激活的相机，就多渲染一遍它看见的场景。所以设计上：观战相机只在有人打开观战时启用；RenderTexture 用小尺寸（暂定 512×512）；鸟瞰相机可以不逐帧 `Render()`，改为按固定频率手动渲染（暂定 10 次/s，做法同官方 Minimap 用调用频率控制刷新率）。真实开销等 T38 多人性能测试时实测。

### 4.2 两种视角怎么做

- **鸟瞰**：
  - 一台挂在场地上方的正交相机，只拍场地层，渲染进一张 RenderTexture，在观战屏（RawImage 或材质）上显示。
  - **玩家标记**不是 3D 物体，而是在 RawImage 上叠加 UI 图标：位置用同步来的球位置，换算到相机视口坐标；大小随确认直径变；颜色区分 8 个槽位。另外显示当前激活的交分区和下一个交分区。
  - 这样标记不用进 3D 场景，鸟瞰相机也不会拍到别的东西。
- **跟随**：
  - 第二台透视相机，跟在观战者选中的那个玩家的球后上方，取景规则复用跟随架（`BallFollowCamera` 的「按半径缩放」取景）。也渲染进 RenderTexture，在同一块屏上显示。
  - 在西墙木板右栏的观战遥控上切换跟随对象。
  - 被跟随者的球是远端球：位置来自同步插值，吸附物来自远端代理。所以跟随画面的精细度取决于远端代理（T56）做到哪一步。第一版至少显示球体和尺寸；粘附物按远端球的显示上限显示（[OPEN_DECISIONS](<../../OPEN_DECISIONS.md>)「Owner decisions 2026-11-23」「球上粘附物件限显示数量」条）。
- **在哪看**：观战按钮在西墙木板右栏（比赛中右栏变成观战遥控：开关、鸟瞰 / 跟随、跟随对象）；观战画面在北墙黑板上，黑板同时显示对局结果，不放倒计时。观战不传送玩家，玩家可以站在大厅里看。

### 4.3 与 ALL_MAPS_HUB §3.1「岛只在本地打开」的冲突

[ALL_MAPS_HUB §3.1](<../StoryMode/ALL_MAPS_HUB.md>) 的规则是：同一时刻最多开一座岛，就是当前关的岛；`SetActive` 只影响本机；关掉的岛不渲染，岛里所有宿主的 `Update` 都不跑；「别的玩家所在关的岛在本机是关着的，看不到对方的球和场景」。这和对战有两处冲突：
1. 最多 8 个参赛者必须看到同一个场地；
2. 站在大厅里的观战者也要拍到场地。

解法（owner 2026-11-22 已定，§6 Q6：观战者也加载对战岛）：
- **对战场地单独算一座「对战岛」**，不走单人选关的「当前关」规则。它的开关条件是：本局在 Preparing、Playing、Settling 或 Results 阶段，并且本机玩家是参赛者或者打开了观战。这个条件只依赖已同步的阶段和名单，所以每台机器自己判断，结果一致。
- **对战岛打开时，本机不开单人岛**。对战岛里的物件和地形宿主只登记到「本局最多 8 个电机」上，不经过 `LevelSwitchHost` 的单电机切换。参赛者在本局期间不能同时玩单人关；这件事在西墙木板的「加入」旁写明。
- **只看鸟瞰的观战者**：也要打开对战岛（否则相机拍不到）。但观战者本机不跑吸收和电机，只要求渲染和物件位置正确。物件被吃后在观战者机器上隐藏，依据是同步的物件归属位图。
- **单人玩家不受影响**：没有选观战的人，本机不开对战岛，所以不付这份渲染开销。
- **不能同时观战和玩单人关**：单人关运行时，观战按钮显示为不可用并给出原因，沿用「拒绝并给原因码」的做法（`HubLevelLauncher.cs` 注释）。

## 5. 分批实施计划

每批交付前按 AGENTS.md 跑一遍 C# 闸门（`remote_gate.py`），然后在 Unity 里验证一轮。多客户端测试用 Build & Test 开多个本地客户端（`Number of Clients` 设成 2–8）；ClientSim 只能测单机逻辑，远端玩家是木偶（用反射写同步变量模拟）。**状态口径**：下表 B1–B5 的「验收」列写的是目标；各批「状态」段写已完成什么、验证到哪一步。截至 2026-12-04：B1–B5 代码已完成，ClientSim 已验证，多客户端（2–8 个 Build & Test 客户端）一项都没跑；B6 进行中。工作量按「一个执行子代理 + 一轮 Unity 操作员」计。

| 批 | 内容 | 依赖 | 验收（能测什么） | 工作量 |
|---|---|---|---|---|
| **B1 vs_2 进 Unity，单人能滚（已完成，ClientSim 验证）** | 按 [ORIGINAL_PLACEMENT_FORMATS §3](<../../Research/KatamariBallRules/ORIGINAL_PLACEMENT_FORMATS.md>) 的换算口径与已知坑把 vs_2 导入成一座「对战岛」；放原作 8 个出生点（组 0 便利店 `CONVENI03_F` 补碰撞、组 2 `VSGREEN01_E` 改为不碰撞）、4 个交分锚点 marker（只做位置和标记，不做逻辑）；本地一个球能从出生点出发，在场地里吸物、在锚点上用现有 `TryBank` 交分并缩球（B4 起改为逐跳） | vs_2 离线数据（已有），Unity 操作员 | 单机：从 8 个出生点各出发一次，球都落在地面或屋顶上、不掉落、不嵌进盒子；球在 1.5 m 起始直径下能滚动、能吸物，地形不穿模；在锚点交分后，球径按 (a) 公式缩小（拿 `TryBankWithReason` 返回 0 和缩球前后直径来核）；局时 180 s 能到时结束 | 中（地图导入是主要工作量；随机槽 53 个仍跳过） |
| **B2 西墙木板加入 + 回合骨架（联网）（已完成，ClientSim 验证，多客户端未验证）** | 对战裁决对象（Manual），只做阶段、名单、时刻；西墙木板的加入 / 退出 / 投票；点「开始」后 8 s 倒计时、剩 3 s 锁名单；传送入场、入座；到时回对战区。此批不做计分 | B1 | 2–4 个 Build & Test 客户端：点「加入」「退出」后名单正确；点「开始」才开倒计时；剩 3 s 前退出会被移出，锁定后退出算弃权、人数 <2 整局结束；票数最多的图获胜，平局各端结果一致。**8 个客户端**：8 人全部进名单、各分到不同槽位和原作出生点；第 9 人进不了名单；推荐人数更小的图在名单装不下时显示「不可选」、不能赢票；人少时（例如 2、3、5 人）出生组按随机抽组分配、不重叠；各端倒计时显示的差 < 0.5 s；时间到后全员回对战区；中途关掉 owner 客户端后，新 owner 继续计时、不卡死 | 中 |
| **B3 球位置同步 + 远端球显示（已完成，ClientSim 验证，多客户端未验证）** | 每个玩家球对象（Manual，按距离/速度变化发）；远端球插值显示、显示直径；远端粘附物最小版（灰色立方体替身 + 5+5 上限；T56 的 `RemoteProxyMath` 与真实外观待后续）；本地互撞只做弹开表现 | B2 | 4 个客户端：看到其他 3 个球的位置和大小，插值不抖。**8 个客户端**：每台看到其他 7 个球；用 `OnPostSerialization.byteCount` 实测每球与裁决对象的出站字节和频率，回填 §3.3 的 8 人估算；整局 `IsClogged` 始终为 false；远端球粘附物显示数量不超过 [OPEN_DECISIONS](<../../OPEN_DECISIONS.md>)「Owner decisions 2026-11-23」 的上限 | 中–大（远端代理组件是新写的） |
| **B4 共享账本：吸收裁决 + 交分（已完成，ClientSim 验证，多客户端未验证）** | owner 持有 8 人账本（整数版 `VersusLedgerMath`，8 格行 + 物件归属表）；吸收批请求（网络事件）→ 裁决 → 增量提交同步；物件归属位图（给迟到者和观战者）；本地预测与撤销；交分区 60 s 轮换和逐跳交分事务；电机改为「执行确认结果」 | B3 | 多客户端：两人同时撞同一件，只有一人得到，另一人本地吸附被撤销；在非激活锚点交分被拒绝；每 0.5 s 一跳、每跳直径减开局直径的 10%、减到不足一跳就停、每跳 +10；同一交分序号重发不双计；分数只来自确认值（在本地故意不发请求，分数不应变化）；owner 掉线后重发未确认请求，不丢分、不双计。**8 个客户端**：8 人同时在一片物件密集区吸物，归属不冲突、各端最终一致；全量快照与增量合并结果与 owner 一致；迟到者打开观战时物件隐藏状态正确；`IsClogged` 始终为 false | 大（多人逻辑的核心） |
| **B5 吞噬、重生与结算（已完成，ClientSim 验证，多客户端未验证）** | 吞噬判定（确认直径比 + 接触 + 保护期）、`TryKo` / `TryRespawn`；重生点选择；KO 提示；最后 60 s 隐藏他人分数；结算排名 + 3 档随机奖励（每档第一名 +50 pt，并列都发）；结算演出（§2.5）读裁决数据 | B4 | 多客户端：大球吞小球后小球约 6 s 后在远离敌人的点重生，已交存积分保留、球径不变，重生后约 3 s 保护；比例不够只弹开；同一对玩家只出一次裁决；结算名次与积分在各端一致；平局并列。**8 个客户端**：多对玩家同时互吞时，每对只出一份裁决；重生点不与其他 7 个球重叠；8 人名次与 3 档 +50 pt 在各端一致 | 中 |
| **B6 观战（进行中）** | 鸟瞰正交相机 + RenderTexture + UI 玩家标记 + 交分区标记；跟随相机与切换目标；观战开关；对战岛按「参赛或观战」打开 | B3（显示要用球位置），B5（要显示分数时） | 多客户端：大厅里的非参赛者打开观战后能看到鸟瞰图，参赛者的每个标记位置都正确（8 人局 8 个）；能切换跟随对象；关掉观战后本机不再渲染对战岛（在 profiler 里核对相机数）；单人关运行中观战按钮给出原因并拒绝。**8 个客户端**（另加 1 个观战客户端）：鸟瞰 8 个标记跟随正确，可以在 8 人之间切换跟随对象 | 中 |

**B1 状态（代码 2026-11-28，ClientSim 验证 2026-12-04）**：
- 已做（数据驱动，导入器生成，不手工摆）：8 个原作出生槽 marker `Markers/VersusSpawn_G{组}_P{序}`（位置与朝向读本机参考表 `ssCoreInit_vs_2`，球心高度，朝向 = `s32Dir`+180°）；组 0 便利店 `CONVENI03_F` 补不可见碰撞盒、组 2 `VSGREEN01_E` 改为不碰撞；4 个交分锚点 marker `Markers/VersusAnchor_00..03`（平地、离出生点 ≥15 m、不在障碍盒内、同一连通片）。逻辑在 `Runtime/Versus/` 的 `VersusSpawnMath`、`VersusLevelRules`、`VersusAnchorMath`。
- ClientSim：单人路径进 vs_2，推球约 25 s 吸到 9 件、直径 1.5 m 长大；局时 180 s 由 `VersusMatch` 的回合时钟到点结束（`clockEnd=True`）。8 个出生点各出发一次、不掉落不嵌盒的核对没有逐个做。
- 交分锚点的数值（距离、平整半径）是项目值，待试玩评判。

**B2 状态（代码 2026-11-28，12-04 改为点击加入 / 手动开始，ClientSim 验证；多客户端未验证）**：
- 西墙木板（正式面板）和北墙黑板两种状态已做；加入 / 退出 / 投票 / 开始、锁名单、取消、Results 内加入、Results 后名单保留且不自动开始，都在 ClientSim 里按步骤走通（远端玩家用反射写同步变量模拟）。区域检测、位置复查、悬浮状态板已删除，没有兼容代码。
- 时间线（服务器秒）：点「开始」后 8 s 倒计时；5 s 锁名单并抽组（服务器毫秒种子）；8 s 全员传送、起局；180 s 后或剩 < 2 人进 Results；Results 18 s 后回 Lobby。所选图没有 8 个出生点 marker 时不开倒计时（状态写「地图未准备好」）。
- 传送入场与回对战区：`VersusLocalFlow` 每个客户端本地做；`LevelSwitchHost.SetStartOverride`（一次性起点覆盖）与 `HubLevelLauncher` 里一处条件（有覆盖时即使该图已是当前图也重新切换）。回程只发生一次传送。
- 西墙观战遥控按钮现在只记日志（B6）；地图缩略图是占位色块；北墙「N 分钟前」用服务器时钟。
- 未做：「等全员入座再开赛」。

**B3 状态（代码 2026-12-04，ClientSim 验证；多客户端未验证）**：
- 每球一个 `VersusBallSync`（Manual）加 `VersusBallPool`（8 个球）、`VersusBallProps`（粘附物行集合）；外推上限 0.3 s、超过保持、3 s 没收到就隐藏；互撞只在 Playing 里按显示位置弹开（速度增量、单帧 ≤ 12 m/s），ClientSim 里只弹开自己。
- 缺口：粘附物替身不是确认值，也没有真实外观；直径是显示直径（发送端 2 × 碰撞半径）；远端球皮肤按格号固定、不随玩家设置同步；弹开用插值位置（滞后 0.15 s），高速互撞两端会略有错位。
- 同步字节未实测（§3.3）。

**B4 状态（代码 2026-12-04，ClientSim 验证；多客户端未验证）**：
- `VersusLedger` / `VersusLedgerSnapshot` / `VersusLedgerClient` / `VersusAnchorBeams` 已做。ClientSim 实测：本地吸物预测被确认（`predicted=5 confirmed=5`）；竞态下预测被拒、本机撤销（`refused=1 undone=1`，球径回到确认值）；远端先声明的物件在本机隐藏；过期代次、越界行号、不在场玩家被拒；交分每跳 −0.15 m、+10；冲刺只计被确认的批。
- 与设计的出入：不用 `GrowthLedgerMath` 的列；幂等键用格内序号；owner 不校验球位置和尺寸门槛；冲刺次数客户端自报；缺口只告警；每跳直径有毫米级浮点误差。
- 单人本地账本 256 件上限已修（单人吸物越过 256，实测 433 件、直径 2.538 m）；对战路径绕开该账本。
- 交分区半径 3 m、垂直 4 m、`hopGraceSeconds` 0.5 s 是项目值，待试玩。

**B5 状态（代码 2026-12-04，ClientSim 验证；多客户端未验证）**：
- 吞噬、重生、保护期、弃权、结算演出与念白已做（§2.4、§2.5）。ClientSim：远端大球吞本地（比例 1.6）→ 冻结约 6 s → 重生，直径不变，积分不变；同大小只弹开（`swallows small`）；本地吞远端；保护期内重发被拒；弃权两次点击回对战区；演出六个时刻、并列、全 0、低特效、保持期与沉回都按预期。
- 未验证：多客户端互吞、8 人名次与 +50 的跨端一致、保护期半透明壳截图、保护期拒吸收 / 交分、局终真实结算（演出是写变量重放驱动的）、冲刺蓄力能否在等待期被拦住。
- 所有时长、比例、容差（1.35、6 s、3 s、接触容差、演出里 0.6 s 升起 / +50 滚入 / 0.3 s 弹高）均 PROVISIONAL。

**B6 状态**：进行中，本文只在观战相关段落（§4）写设计；西墙右栏观战遥控按钮目前只记日志。

真人 2 人、4 人与 8 人的手感与公平测试放在 T27、T38、T39，不属于上面任何一批。VR 实测按 owner 的口径后置。

## 6. 开放问题

### 6.1 需要 owner 定的

以下 8 条已由 owner 决定，「状态」列是现行口径（Q1/Q2/Q5 于 2026-11-26 按原作实测关闭，Q4 仍开放，Q3 调研中）。

| # | 问题 | 选项 | 起草者推荐 | 状态 |
|---|---|---|---|---|
| Q1 | 最小交分直径 | 原作实测：没有单独门槛，下限＝本图开局直径，每跳缩径＝开局 × 10% | 已按原作实测 | owner 2026-11-26：已关闭（见 (b)） |
| Q2 | 交分区轮换 | 原作实测：同时 1 处、每 60 s 换一处、一局 3 处 | 已按原作实测 | owner 2026-11-26：已关闭 |
| Q3 | 出生点：原作 8 槽的位置在 `Game$$.cctor` 的静态表里（已提取），读取链见调研 | A. 临时 4 个等距点，等找到原作位置再换；B. 继续逆向找原作位置后再做 B1；C. 直接用 8 个等距点，4 人局只用其中 4 个 | **A**，不阻塞 B1；原作位置另立调研项 | owner 2026-11-23：vs_2 用满原作 8 个槽，组 0、组 2 修碰撞，人少时随机抽组（§2.3） |
| Q4 | 吞掉对手时攻击方拿多少（01 §3「受限份额」，现为 0） | A. 0（只拿走对方，不给攻击方）；B. 对方未交存体积的 25%；C. 对方未交存体积的 50% 但封顶 | 等 B5 试玩再定；第一版先用 **A**，最安全，不会出现刷分 | owner 2026-11-22：按原作数值，调研进行中 |
| Q5 | 局时 | 原作实测：3 分钟 | 默认 180 s | owner 2026-11-26：已关闭 |
| Q6 | 观战者是否打开对战岛（§4.3 方案的代价：观战者本机多渲染一个场地） | A. 打开（鸟瞰和跟随都能做）；B. 不打开，鸟瞰只用一张静态顶视图 + 标记（跟随做不了）；C. 只有跟随时才打开 | **A**；owner 要求两种都做，B 做不了跟随 | owner 2026-11-22：观战者也加载对战岛（渲染有视锥剔除，开销主要在内存和脚本） |
| Q7 | 2 人局也开吗（01 写 2–4 人；名单 ≥2 人开始） | A. 2 人可开；B. 至少 3 人 | **A**，与 01 一致，测试也需要 | owner 2026-11-22：2 人即可开局 |
| Q8 | 迟到者能否在 Playing 中补位 | A. 不能，只能观战、排下局；B. 有空槽就补 | **A**（01 §6 已是这个口径） | owner 2026-11-22：中途加入者不补位，只能观战或排下一局 |

### 6.2 需要再调研的

1. **其他对战图的出生点**：vs_2 已查到原作 8 个槽（§2.3）。vs_1、vs_3 用同一张表，要按同样方法核对脚下地面；初代 V_00–V_04 每张只有 2 个原作出生点，3–4 人时的补点方案要另行决定。
2. **vs_2 地面缺项**：`Loc/03K*` 的 302 面局部地面是什么；53 个随机槽最终会变成什么物件（[PARITY_AUDIT](<../Parity/PARITY_AUDIT.md>) Divergences 表「对战参考图的随机槽」行）。不查清的话，场地里会有空洞或缺物件。
3. **多个电机（最多 8 个）怎么登记场地**：`KatamariBallMotor.cs` 里没有 C# `static` 的共享表。在该文件里 grep `static ` 并排除常量和静态方法，命中的只有注释，所以障碍表、地形表都是每个电机的实例字段。`LevelSwitchHost` 只给一个电机登记，CPU 四球场景有 4 个电机，但没走切关流程。待定的是：远端球的电机要不要也登记场地（只用来显示的话不需要），还是只给本地电机登记。B1 前要定。
4. **Manual 同步的实际频率与字节**：官方没有给出数字，要在 B3 用 `OnPostSerialization.byteCount` 和 Debug Menu 6 实测，回填 §3.3。
5. **观战相机的性能开销**：官方没有数字。在 B6 做实测，对比「每帧 `Render`」和「10 次/s 手动 `Render`」，看帧时间差多少。
6. **吞噬接触的延迟容差**：owner 端用的是同步来的位置，至少落后一个同步间隔。容差取多大既不误判也不漏判，要在 B5 用多客户端测。
7. **数据格式**（按 AGENTS.md，研究完之前不定字段名）：要表达的东西有多出生点、交分锚点组、轮换顺序、对战岛标识、本局参数（起始直径、局时、门槛）。要先看 [LEVEL_FORMAT_V2](<../Levels/LEVEL_FORMAT_V2.md>) 现有的 marker 和 meta 能不能容纳，再提方案。
7. **粘附物显示上限的实现**：规则已由 owner 定（[OPEN_DECISIONS](<../../OPEN_DECISIONS.md>)「Owner decisions 2026-11-23」「球上粘附物件限显示数量」条），怎么实现由另一项工作研究；本文只引用。
8. **推荐人数与出生点的格式**：每张图的推荐人数、出生组都要进地图数据；字段名等格式研究后再定。
