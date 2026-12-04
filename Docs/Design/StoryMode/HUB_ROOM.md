# 大厅：墙面板、选关与结果返回

现行决定：owner 2026-11-18 要求「大厅别站到哪儿就加入哪儿，你做成墙上的面板」「游戏结束怎么没回到大厅」。单人、本地、同一场景；代码已修改，Unity/Udon/真机验证待操作员执行，不把本地编译视为真机通过。

## 行为

- 大厅有两块墙面板（见下文「面板内容」）：单人区东墙的选关板 `Levels`；出生点背后中庭南墙上一块大面板 `Panel`，分「怎么玩」「设置」两页（方向一「两页大书」，owner 2026-11-27）。另有对战区的两块板位（对战选图板、对战状态屏），目前只有模型框，面板等对战批次再做。两块都是 VRChat 标准的世界空间 UI 面板（Canvas + VRC_UiShape，施工图 [HUB_PANEL_PREFAB](<HUB_PANEL_PREFAB.md>)）。选关板每关一张卡片，整张卡片是一个 uGUI Button。走动、站住都不开始；只有明确点击才开始。桌面对准面板出现 UI 指针后鼠标左键；VR 用激光指向后扳机。没有全局 InputUse 监听，不增加驾驶输入闸门。
- 回合仍只有 `StoryRoundController` 的 Idle / Running / Presenting / Result。到点冻结 → Presenting → 完整 Result 卡显示 **8 秒** → 自动下车并回大厅。8 秒从 launcher 观察到 Result 起算，不把 Presenting 算进阅读时间；字段 `HubLevelLauncher.resultReturnSeconds` 可配，非有限值或负值回落 8 秒，0 表示 Result 后立即返回。
- Result 卡保留「回大厅」「再来一次」。回大厅不必等满 8 秒。重试取消自动返回；若自动返回已请求退座，取消后等待座位报空与传送冷却，再由同一个 launcher 开始，不与迟到的退座回调抢座。
- 返回先走 `BallRideStation.RequestExit()`（缺 seat 才用 VRCStation 后备），等 `IsLocalPlayerSeated()==false`，再空一帧传送。10帧仍在座则在结果卡显示「请先下车，正在重试回大厅…」，每1秒复查一次；骑乘组件的IsExitPending已接管每秒ExitStation重发，launcher不重复发。直到确认退座或点「再来一次」取消返回链，不假装到达、不关岛。
- 到达大厅后由 `HubLevelLauncher.LeaveLevel()` 统一完成关卡收尾（拾取场复位、电机 `ClearWorld()`、回合 `ReturnToIdle()`）；岛开关随后按玩家位置规则处理，大厅时全关。岛开关及收尾细节见 [ALL_MAPS_HUB §3.1/§3.2](<ALL_MAPS_HUB.md>)。面板下一次明确点击即可重新选择任意关。
- 自由练习没有计时结算与结果卡，仍通过关内返回按钮离开。允许放弃的计时关在 Running 时点回大厅先 `AbortRound()`；被放弃的局不自动排结果返回计时。

## 代码与职责

[HubRoomHost](<../../../VRChatKatamariDanacyUnity/Assets/VRC_Katamari/Runtime/Story/Hub/HubRoomHost.cs>) 仅显示房间导航相位和提示，绝不调开局入口。面板按钮列表字段为 `levelButtons`，装配器显式重写并回读新Udon变量；不依赖旧字段迁移。旧站区/停留/武装算法与测试已移除。

[HubStartButton](<../../../VRChatKatamariDanacyUnity/Assets/VRC_Katamari/Runtime/Hub/HubStartButton.cs>) 的 `Press`（卡片 Button.onClick → `UdonBehaviour.SendCustomEvent("Press")`）→ launcher.PressStart(index) 是选关入口。[HubLevelLauncher](<../../../VRChatKatamariDanacyUnity/Assets/VRC_Katamari/Runtime/Hub/HubLevelLauncher.cs>) 拥有开始、返回、取消与计时；结算卡（骑手面前的 `RideResultCard`，Prefab 见 [HUB_PANEL_PREFAB](<HUB_PANEL_PREFAB.md>)「结算卡」）上的两颗按钮与墙面板一样是 uGUI Button → `SendCustomEvent("Press")`：[StoryRetryButton](<../../../VRChatKatamariDanacyUnity/Assets/VRC_Katamari/Runtime/Story/StoryRetryButton.cs>)「再来一次」在有 launcher 时调 PressRetryCurrentLevel，无大厅的 lab 才直调控制器重试；[HubReturnButton](<../../../VRChatKatamariDanacyUnity/Assets/VRC_Katamari/Runtime/Hub/HubReturnButton.cs>)「回大厅」调 PressReturnToRoom。按钮只在 Result 显示，此时回合门已关、冲刺已被取消，所以不需要「冲刺扳机同时触发 Interact」的忽略规则（该规则只留给仍走 Interact 的上球触发器与下车面板）。每关的返回方块 `HubReturnButton_<id>` 仍是 Collider + Interact，与卡上按钮共用 `Press`。

[HubSettingsHost](<../../../VRChatKatamariDanacyUnity/Assets/VRC_Katamari/Runtime/Hub/HubSettingsHost.cs>) 存玩家设置（每项一个整数档位，存 VRChat PlayerData，`OnPlayerRestored` 之后才读写），[HubSettingsMath](<../../../VRChatKatamariDanacyUnity/Assets/VRC_Katamari/Runtime/Hub/HubSettingsMath.cs>) 定范围、默认、步进、存储键与档位→数值换算；[HubSettingButton](<../../../VRChatKatamariDanacyUnity/Assets/VRC_Katamari/Runtime/Hub/HubSettingButton.cs>) 是一行设置的一个箭头（同样由 Button.onClick → `SendCustomEvent("Press")` 调用）。[HubRecordBook](<../../../VRChatKatamariDanacyUnity/Assets/VRC_Katamari/Runtime/Hub/HubRecordBook.cs>) 只读观察回合，每次未放弃的计时关进入 Result 时记一次「最好/上次球径与件数、已玩次数」，存 PlayerData；比较规则在 [HubRecordMath](<../../../VRChatKatamariDanacyUnity/Assets/VRC_Katamari/Runtime/Hub/HubRecordMath.cs>)。[HubPanelDisplay](<../../../VRChatKatamariDanacyUnity/Assets/VRC_Katamari/Runtime/Story/Hub/HubPanelDisplay.cs>) 写两块板上的全部文字（TextMeshProUGUI）；所有字词（简中/英/日）在 [HubPanelTextMath](<../../../VRChatKatamariDanacyUnity/Assets/VRC_Katamari/Runtime/Story/Hub/HubPanelTextMath.cs>)。HubRoomHost 的提示行也跟随语言设置。

[HubAssembler](<../../../VRChatKatamariDanacyUnity/Assets/VRC_Katamari/Editor/Hub/HubAssembler.cs>) 负责启动/返回接线；结算卡实例的放置与接线由 [RideUxAssembler](<../../../VRChatKatamariDanacyUnity/Assets/VRC_Katamari/Editor/Story/RideUxAssembler.cs>) 负责；房间外观与面板（选关板 Prefab、南墙大面板）的放置/接线由 [HubAssembler.Room](<../../../VRChatKatamariDanacyUnity/Assets/VRC_Katamari/Editor/Hub/HubAssembler.Room.cs>) 负责，房间布局数据由 [HubRoomLayout](<../../../VRChatKatamariDanacyUnity/Assets/VRC_Katamari/Editor/Hub/HubRoomLayout.cs>) 读取。[ALL_MAPS_HUB](<ALL_MAPS_HUB.md>) 仍定义合集、各岛、数据来源与生成场景约束。

## 面板内容

标准是「成品游戏的大厅该有什么」（owner 2026-11-18）。参照原作：初代主菜单在王子星上有存档、收藏（Collection）、星座、礼物、声音（Sound）、振动（Vibration）几项（[StrategyWiki 菜单页](https://strategywiki.org/wiki/Katamari_Damacy/Menu_system)）；REROLL 有两套操作方案可选，菜单里能查操作表（[ScreenRant](https://screenrant.com/change-control-settings-katamari-damacy-reroll/)、[iMore](https://www.imore.com/katamari-damacy-reroll-beginners-guide)）。本项目把这些落成大厅的两块墙面板。状态：**本轮** = 本次代码已实现；**待接** = 控件和存储已在，消费方另派；**后续** = 本轮不做。

| 板 / 区 | 内容 | 状态 |
|---|---|---|
| 选关板 | 关卡卡片（3 列 × 2 行；张数 = 合集 `levels` 数，现 6 张；清单顺序）：编号色块、关名、目标行（限时 + 目标球径/件数，自由练习写「不计时」）、记录行、「开始 →」 | 本轮 |
| 选关板 · 记录 | 蟹座和野餐：最好／上次（球径 · 总吸附件数，最好先比球径）、已玩局数；地图 0 和地形实验室不记。星级与大厅记录无关 | 本轮（HubRecordBook，PlayerData） |
| 选关板 · 预览 | 卡片左侧的预览位（现为编号色块） | 后续：各关缩略图需要截图资产；位置与节点已留 |
| 选关板 · 提示行 / 制作信息 | 怎么开始（桌面左键 / VR 扳机）；底部一行「粉丝制作、与官方无关」 | 本轮 |
| 南墙面板 · 怎么玩页 | 五条规则：滚动吸附、比球小才能吸、越滚越大、限时与自动结算、8 秒后回大厅、菜单 Respawn = 放弃回大厅 | 本轮 |
| 南墙面板 · 怎么玩页 · 操作 | VR 与桌面两栏：移动（随所选 VR 操作方式换文案）、冲刺（VR 长按左扳机、桌面长按 Shift，蓄满自动冲出）、下车 = 按住 Jump（A 键 / 空格）1.5 秒（面板不写「道具」）、选择方式 | 文案与运行时键位一致；动作规则见 [冲刺](../ControlIntent/README.md#冲刺wlk-规则与长按适配) |
| 南墙面板 · 设置页 | 15 项（分段、开关、步进三类控件），改了自动保存 | 装配器代码生成，见 [HUB_PANEL_PREFAB](HUB_PANEL_PREFAB.md#南墙大面板-hubboard_panel装配器代码生成)；设置项见下表 |
| 后续 | 收藏/图鉴、玩家外观、成就、排行榜、教程关、多人房间 | 后续 |

设置项（`HubSettingsMath` id 顺序；档位与默认值即代码常量）：

| id | 设置 | 档位 / 默认 | 消费方 | 状态 |
|---|---|---|---|---|
| 0 | VR 操作方式：原作双摇杆 / 简单 | 0/1，默认 0 | `VrStickMoveInput.SetControlMode`，由 HubSettingsHost 直接调用 | 本轮 |
| 1 | 左右手互换 | 关/开，默认关 | `VrStickMoveInput` 读 `IsSwapHands()`，映射前交换两根杆的 X/Y；不换扳机 | 本轮 |
| 2 | 摇杆死区 | 0.05–0.50，步 0.05，默认 0.20（= `TankStickMath.DefaultDeadzone`） | `VrStickMoveInput` 读 `GetDeadzone()`，替换世界内的摇杆死区 | 本轮 |
| 3 | 转向灵敏度 | ×0.5–×1.5，步 0.1，默认 ×1.0 | `VrStickMoveInput` 读 `GetTurnSensitivity()`，只缩放 `turn`，夹到 [-1,1] | 本轮 |
| 4 | 音乐音量 | 0–100%，步 10%，默认 80% | 音频系统读 `GetMusicVolume01()` | 待接（尚无音频系统） |
| 5 | 音效音量 | 同上 | `AbsorbFeedbackHost` 读 `GetEffectsVolume01()` | 已接本地吸附音；待试听 |
| 6 | 提示音音量 | 同上 | `GetVoiceVolume01()` | 待接 |
| 7 | 振动 | 关 / 弱 / 标准，默认标准 | `AbsorbFeedbackHost` 读 `GetHaptics01()`（0 / 0.5 / 1） | 已接 VR 吸附；待实机 |
| 8 | 低特效 | 关/开，默认关 | `CatchNameDisplay` 轮询设置修订号读 `IsLowEffects()`：开时不画吸物连线、HUD 小模型停转（`CatchNameMath.ShownSpinDegrees`）；只本地表现 | 代码已接；待 VR 看 |
| 9 | 减弱自动转向 | 关/开，默认关 | `KatamariBallMotor.settings` 轮询设置修订号读 `IsReduceAutoRotate()`：开时骑乘跟随架（骑手视角）追球朝向限速 45°/s、最多落后 60°（`FollowRigMath.ComfortTargetYaw`，PROVISIONAL）；瞬移/重置直接对齐；只改表现层，不改球的运动 | 代码已接，`RideUxAssembler` 接线；待 VR 调参 |
| 10 | 语言 简体中文 / English / 日本語 | 无存档时按客户端语言（`VRCPlayerApi.GetCurrentLanguage`：ja→日、zh→中、其他→英） | 两块板与提示行 | 本轮 |
| 11 | 推进方向箭头 | 关 / 开，默认开 | `PushDirectionCue` 读 `IsPushCueEnabled()`；`vrck.set.pushCue` | 已接，面板有行；箭头固定在球心前上方，随语义球径变大或缩小 |
| 12 | 显示吸到的东西 | 关 / 开，默认开 | `CatchNameDisplay` 读 `IsCatchNameEnabled()`；`vrck.set.catchName` | 已接，面板有行 |
| 13 | 显示物理（碰撞线框） | 关 / 开，默认关 | `CollisionWireframe` 轮询设置；只本地 | 已接，面板有行 |

碰撞线框图例（`Art/Debug/Mat_CollisionWire_*.mat`，球周围 5 m 或 3 倍球径内）：**橙色（0.93, 0.62, 0.30）= 不可卷入的静态障碍**（`structures.solids` 登记进电机静态 OBB 的盒子：栅栏、木柱、树、气球、隐形碰撞墙 DUMMYHIT 等；关里障碍平时画原作模型，隐形墙平时什么都看不见，开线框后才出现这些橙色盒线）；**品红 = 物件代理**（可吸物件的碰撞代理）；**青色 = 地形碰撞三角**。橙色偏低饱和的暖色，与品红、青色两个冷暖对撞色区分开，一眼能看出「这是挡路的、卷不进去的」。
| 14 | 球样式（原作球芯皮肤） | 原作编号 No.01–No.29（无 26/27），只在本构建装上的皮肤里循环；默认 No.01；`vrck.set.ballSkin` 存编号 | `HubSettingsHost.ballView` → `BallView.SetSkin`；只换本地球，见 [CORE_SKIN](../BallPresentation/CORE_SKIN.md#切换与存档) | 已接，南墙面板设置页有控件 |

板上每一行都能调、能保存，不对玩家显示「待接」；哪些还没有消费方只记在本表和 `HubSettingsMath.HasConsumer`（接上一个就把对应 id 改成 true，两处同步）。消费方接法二选一：在 Inspector 里加进 `HubSettingsHost.listeners`（收到 `OnHubSettingsChanged` 自定义事件后读 getter），或在需要用到设置时比较 `GetRevision()`。VR 摇杆用后者：`VrStickMoveInput.settings` 引用本大厅的设置宿主，第一帧有效 VR 输入与修订号变化时读三项，不注册 listener；因此在输入门关闭时调设置或恢复存档，也不会漏掉更新。PlayerData 键 `vrck.set.*`、`vrck.rec.<levelId>.{bestD,bestN,lastD,lastN,plays}` 一经发布不再改名（平台不能删键）。

## 外观与布局

房间在 Blender 里建模：[build_hub_hall.py](<../../../Tools/hubart/build_hub_hall.py>)（共用部件在 [hub_blender_parts.py](<../../../Tools/hubart/hub_blender_parts.py>)）读 [hub_layout.json](<../../../Tools/hubart/hub_layout.json>)（schema `/3`，`hall` 段），生成 `Art/Hub/HubRoomArt.fbx`，只含大厅本体：墙、拱门隔墙、矮栏、地面、白灰顶、方形准备区、星形镶嵌、板框；窗外远景不在里面（见下文「窗外远景」）。用 Windows 无头 Blender 3.6 生成；光照在 Blender 烘焙，先烘中庭北墙一段做试验，环境光遮蔽只走烘焙、不做开关（owner 2026-11-27，依据 `.work/notes/research/ao_options.md`）。导出后用 [verify_hub_fbx.py](<../../../Tools/hubart/verify_hub_fbx.py>) 核对外形尺寸和 4 个板锚点。风格是方向一「暖木纸屋」（owner 2026-11-21），目标效果图 `.work/hub_design_v2/dir1_panorama.png`。

布局 B v2（owner 2026-11-23）：16 × 8 m，墙高 4.2 m，墙面为石灰抹灰，下接 1.0 m 灰棕木护墙板（整圈连续），顶缘胡桃木压条，窗台抬到 1.05 m（owner 2026-11-27），白灰平顶加单根木梁（owner 2026-11-26）。两道带拱门的隔墙（x = ±3.2，拱下南段是矮木栏）把大厅分成三区：
- **左区 = 多人对战区**：水磨石地面；方形准备区 3.2 × 3.2 m，站得下 8 人，加入判定用 VRChat 官方玩家触发区，owner 2026-11-26；西墙木板 `VersusMaps` 放游戏菜单与状态（选图、名单、倒计时、加入状态、观战操作）；北墙黑板 `VersusStatus` 放观战画面与对局结果。不设观众长凳，也不设固定领奖台：领奖台只在一局结束、全员回到对战区面向黑板时，作为实景结算演出出现（逐项指标揭晓、各人分数台升起，最后揭晓最高者；owner 2026-11-30，设计见 `.work/notes/reports/vs_panel_design.md`）。
- **中庭**：北墙三扇拱窗；圆毯、长凳；右前方立着 A 字小黑板，只做宣传页；出生点背后的南墙上挂一块大面板 `Panel`（5.2 × 2.6 m，中心离地 1.7 m，一个外框），定为方向一「两页大书」（owner 2026-11-27）：怎么玩、设置两页，玩过任一关就默认翻到设置页，会话内记住；「还原设置」还原除语言和球样式外的 12 项，3 秒内点两次；三种短动效，低特效时跳过。详见 [OPEN_DECISIONS](<../../OPEN_DECISIONS.md>)「Owner decisions 2026-11-27」。
- **右区 = 单人区**：毛毡地面 B（深浅格绒面，owner 2026-11-27）；东墙是选关板 `Levels`；北墙有书架、沙发，以及两幅高低错开的挂画。北墙那扇窗已去掉，全场共 6 扇窗（owner 2026-11-27）。

**窗外远景**（owner 2026-11-28 VR 验收）是分层的，不在 `HubRoomArt.fbx` 里：`build_hub_hall.py --backdrop-fbx`（几何在 [hub_backdrop.py](<../../../Tools/hubart/hub_backdrop.py>)）按 `hub_layout.json` 的 `backdrop` 段生成 `Art/Hub/HubBackdrop.fbx`，每个窗口视角、每一层一个网格，名 `Backdrop_<视角>_<层>`；层 = 远景、村庄、果园三条圆柱弧，加一层按深度图投影的近景墙面（材质 `Hub_Backdrop_{Far,Village,Orchard,NearWall}`，贴图在 `Art/Hub/Textures/Backdrop/`）。装配器把它们放在场景根 `HubBackdrop` 下。它不参与光照，所以不在烘焙输入哈希里；与各岛的距离用 `verify_hub_fbx.py --backdrop` 核对。

**道具**（家具、窗模型、木梁）不在 `HubRoomArt.fbx` 里。它们是 `Art/Hub/Props/<slug>/<slug>.fbx`：来源和许可见该目录的 `SOURCES.md`（tevy.dev CC0 1.0 和 Fab 标准许可，owner 2026-11-26），由 [convert_props.py](<../../../Tools/hubart/convert_props.py>) 按 [hub_props.json](<../../../Tools/hubart/hub_props.json>) 从下载件转换而来，每件保留自己的材质。装配器（`HubAssembler.AssembleRoomProps`）按 `hall.props`、`hall.windows` 中带 `prop` 的项和 `hall.beams` 把它们实例化在场景根 `HubRoomProps` 下，位置和朝向与板位用同一套局部坐标和 `YawRotation`。重跑装配时会先清空旧实例；缺模型时记 PROBLEM 并写出 slug。

材质：每个网格材质对应 hub_layout.json `surfaces` 里的一项（名字相同，例如 `Hub_FloorWood`）：颜色（sRGB，乘在贴图上）、平滑度，以及可选的平铺贴图和「一张贴图铺多少米」。模型的 UV 以米为单位（`metre_uvs`：按面的主法线把世界坐标投影成 UV），所以材质的 Tiling = 1 / 每张米数，同一张贴图在任何面上都是同样大小、相邻物体的纹理能对上。四张平铺贴图是生图制作的（owner 2026-11-21 决定），在 `Art/Hub/Textures/`：`HubFloor_HoneyWood`（1024²，1.6 m）、`HubWall_Plaster`（512²，1 m）、`HubFloor_Terrazzo`（1024²，1.2 m）、`HubFloor_SageFelt`（512²，1 m）。导入设置（Repeat、mipmap、最大尺寸、压缩、Android ASTC 覆盖）由 `Editor/Hub/HubTexturePostprocessor` 按 json 的 `textures` 表自动设置，不用手点。

选关板是 Prefab `Assets/VRC_Katamari/Prefabs/Hub/HubBoard_Levels.prefab`，南墙大面板 `HubBoard_Panel` 由装配器代码生成（[HUB_PANEL_PREFAB](<HUB_PANEL_PREFAB.md>)）。两者的共同规则：World Space Canvas，同物体 VRC_UiShape + BoxCollider + GraphicRaycaster，Default 层，缩放 0.001（1 画布单位 = 1 mm），板面/色带/卡片是圆角 Image，全部文字是 TextMeshProUGUI（Raycast Target 关），卡片与 ◀ ▶ 是 uGUI Button（Navigation None），onClick 在编辑器里绑定到本物体 UdonBehaviour 的 `SendCustomEvent("Press")`。中日英文字用一个静态 TMP 字体资产 `HubPanelSans SDF`（Noto Sans CJK SC Bold 的子集，字符集 [hub_panel_charset.txt](<../../../Tools/hubart/hub_panel_charset.txt>) 由 [build_hub_font.py](<../../../Tools/hubart/build_hub_font.py>) 生成）。

坐标：hub_layout.json 用大厅局部 Unity 米（原点 HubCenter，+Y 上，+Z 北）。板的可读面朝本地 -Z，偏航按 `HubRoomLayout.YawRotation`（绕 +Y，90° 把 +Z 转向 +X），道具也用同一条规则。板位以 [hub_layout.json](<../../../Tools/hubart/hub_layout.json>) 的 `boards` 为准：选关板 `Levels` (7.8, 1.6, −0.5) 偏航 90、6.4×2.7 m；南墙大面板 `Panel` (0, 1.7, −3.82) 偏航 180、5.2×2.6 m。面板 Canvas 平面在板框平面前 `canvasDepthM` = 0.06 m。HubSpawn (1200, 0.1, 0.8)，朝 +Z；转身朝南约 4.6 m 处就是南墙大面板。

字号（em，米 = 画布 Font Size / 1000）：板标题 0.17–0.22，关名 0.15，目标行 0.09，记录行 0.082，提示行 0.085，规则 0.078，制作信息 0.075，操作表 0.066，设置行 0.066–0.07。3 m 处 0.066 m 约 1.26°，大于常用的 1° 头显可读下限；最终可读性仍由 owner 戴头显判断。

模型导出后用 [verify_hub_fbx.py](<../../../Tools/hubart/verify_hub_fbx.py>) 独立核对（直接解析 FBX，按 Unity 导入规则换算，与 hub_layout.json 比对），预期 `[hub-fbx] anchors 4 of 4 within 2 cm`、`RESULT PASS`。锚点 `Anchor_Board_<id>` 在每块板的 Canvas 中心，必须是模型根的直接子节点（4.0 导出器开 bake_space_transform 时只转换根的直接子节点）。网格名 `Art_<表面名>`，材质名 = 表面名。

Unity 侧（HubAssembler.Room）：

- 实例化模型为场景根 `HubRoomArt`，放在 HubCenter，删掉模型上的 Collider（墙和地面的碰撞来自 placement 导入），渲染器标 BatchingStatic + OccludeeStatic；按材质名换成 `Art/Hub/Materials/<表面名>.mat`：着色器取 json 的 `shader`（现为 Standard），写颜色、平滑度、金属度 0、贴图与 Tiling（`HubAssembler.ApplySurface`）。贴图还没导入时记 PROBLEM。模型用到的材质名都是表面以后，删掉 `Materials/` 里不再是表面的旧 `Hub_*.mat`（模型还带旧名时只报 PROBLEM、不删，房间照常显示）。每块板的 `Anchor_Board_*` 与布局比对（现 4 块），偏差超过 2 cm 记 PROBLEM。报告行 `hub art anchors: 4 of 4 within 2 cm`。
- 场景里确保正好一个 EventSystem（StoryMode 底板已有；没有就加 EventSystem + StandaloneInputModule）。
- 每块板放一个面板 Prefab 实例（场景根 `HubBoard_<id>`，位置 = HubCenter + 板 Canvas 中心，旋转 = 板偏航，缩放 0.001）。同名但不是该 Prefab 实例的旧物体（旧版生成的 Canvas）删掉换成实例。Prefab 缺失记 PROBLEM 并指向施工图，不在代码里重建面板。
- 写实例覆盖：`LevelCard_i` 的 HubStartButton.launcher / levelIndex = i、`Number` 文字 = i+1；卡片外观按关卡的 `mode`（hub_levels.json，`versus` = 对战图）开关 `StoryStrip` / `VersusStrip` / `VersusBadge` / `Number`（HUB_PANEL_PREFAB「方向一外观」），缺这几个子物体记 PROBLEM；多余卡片设为不激活；每个箭头的 HubSettingButton.settings；HubPanelDisplay 的全部文字引用（按施工图物体名）；HubRoomHost.levelButtons（卡片根）与 promptText（`Text_Prompt`）。
- 回读：每个面板根 World Space Canvas、VRCUiShape、GraphicRaycaster、BoxCollider、非 UI/UiMenu 层、缩放 0.001–0.01、TMP 不挡射线且有字体、无旧 Text、Selectable 的 Navigation 全为 None；每个按钮 Button + 射线 Image、自身无 Collider、onClick 恰好一条 `SendCustomEvent("Press")` 指向本物体的 backing UdonBehaviour。
- `HubRoomLights`：三盏暖色点光（范围 9 m、无阴影）挂在吊灯下。
- 合集里把回合的 `startPrompt` 写成空（开局靠墙上卡片）；StoryRoundController 在提示为空时不显示 `startPromptText` 这一行。独立 StoryMode 场景不经过这段装配，保留原提示。回读：代理和 Udon 表里都必须为空，否则 PROBLEM。
- 新增根：`HubSettings`（HubSettingsHost，`vrInput` 接场景唯一 VrStickMoveInput，`listeners` = 面板显示）、`HubRecords`（HubRecordBook）、`HubPanelDisplay`。

## Unity 操作员：装配与验证

1. 同步源码（含 `Art/Hub/HubRoomArt.fbx`、`Art/Hub/Fonts/HubPanelSans-Bold.otf` 与 `OFL.txt`、`Runtime/VRCKatamari.Runtime.asmdef` 新增的 `Unity.TextMeshPro` 引用）；退出 Play，确认没有未保存的源场景修改。不要重启 Editor，不碰 ProjectSettings.asset。让 Unity 导入、编译 C# 与 UdonSharp，检查 Console。.meta 由 Unity 生成。编译后 Linux 侧的 `csharp_check` 需要 `--refresh` 取新 csproj。
2. FBX 导入设置：Scale Factor 1、Convert Units 开、Bake Axis Conversion 关（默认值）。`Art/Hub/Textures/*.png` 与 `Art/Hub/Sprites/*.png` 的导入设置由 `HubTexturePostprocessor` 自动设；首次导入后回读 `HubFloor_HoneyWood`：Wrap Repeat、Generate Mip Maps 开、Max Size 1024，`HubCard_Normal`：Sprite、Border (40,40,40,40)、Wrap Clamp、无 mipmap。不对就对这两个文件 Reimport。
3. 按 [HUB_PANEL_PREFAB](<HUB_PANEL_PREFAB.md>)「字体」生成 `HubPanelSans SDF.asset`（记 Characters missing，应为 0），再按「搭建步骤」建选关板 Prefab，并按其第 4 步回读；按「结算卡」建 `Prefabs/Story/RideResultCard.prefab`。
4. 打开 AllMapsHub 场景，执行 `VRC Katamari/Hub/Assemble All-Maps Hub`（大厅装配后自动跑骑乘装配）。预期 `problems=0`；报告里应有 `hub art anchors: 4 of 4 within 2 cm`；缺 Udon variables 时按已有流程：编译 → 保存 → 重开 → 重建。装配会给缺 U# 程序资产的行为脚本补建 `<Name>.asset` 并编译（报告行 `created U# program assets: …`，什么都不缺时没有这行；也可单独跑 `VRC Katamari/Udon/Create Missing Program Assets`）。碰撞线框、性能诊断、物品名 HUD 的接线由装配完成，不再手工补；报告应有 `[allmaps] diagnostics wired 5/5 hosts, catch-name wired 3/3, wireframe settings wired`（宿主数随关卡变化：motor 1 + 每个 PickupFieldHost + 每个 MotionHost）；任何一处没接上都是 `PROBLEM`，场景不保存。连跑两次，第二次 `result: +27 ~135`（与第一次相同：输出每次从基础场景重建），汇总行不变。
5. 执行 `VRC Katamari/Hub/Check Room Wiring`。预期一行 `[hub-check] diagnostics wired 5/5 hosts, catch-name wired 3/3, wireframe settings wired`、一行 `[hub-check] result card ok: retry wired, return wired` 和 `0 problem(s), 6 level card(s), 6 level entry/entries, 28 setting arrow(s)`（卡片数 = `hubs[AllMapsHub].levels` 的长度，检查不再写死；上一版四关里两张 freeRoam 关同样无入口标记，入口条数仍等于关数）。层级：`HubRoomArt`、`HubBoard_Levels`（蓝色 Prefab 实例图标）、`HubBoard_Panel`、`EventSystem`（一个）、`HubRoomLights`、`HubSettings`、`HubRecords`、`HubPanelDisplay`；没有 `HubResultBoard`；`FollowRigRoot/RidePanels/RideResultCard` 是蓝色 Prefab 实例。
6. Inspector 回读：`LevelCard_0..5` 的 HubStartButton.levelIndex = 0..5（蟹座、野餐、地图0、地形实验室、对战图：海边小镇、对战图：初代圆台），Button On Click 一条：目标 = 同物体 UdonBehaviour、函数 SendCustomEvent、参数 `Press`；`SettingRow_NN/Less` delta=-1、`/More` delta=+1、settingId=NN；HubSettings.vrInput = 场景唯一 VrStickMoveInput，VrStickMoveInput.settings = HubSettings；HubRecords.levelIds 与 launcher 同序；HubRoom.settings = HubSettings。
7. EditMode：HubSettingsMathTests、HubRecordMathTests、HubPanelTextMathTests、HubPanelCharsetTests、HubRoomMathTests 及现有 Hub/Story 测试；报告发现/通过/失败数。
8. Play（ClientSim）：桌面视角对准面板应出现 UI 指针；鼠标左键点各按钮，日志：点蟹座卡片 `[hub-panel] level card 0 pressed`，随后是 launcher 的开始日志；点南墙面板设置页的语言段（英、日各一次），两块板与提示行依次变英文、日文，日志 `[hub-settings] vrck.set.language=1/2`；点 VR 操作方式 ▶，日志 `[input] stick mode=simple`，操作表 VR 栏的移动行变成简单模式文案。音乐/提示音等待接项值能改、能保存（行上不显示待接标记）。面板上中日文无方块字。
9. 跑一局蟹座到 Result：过关只看到时的螃蟹数；下列 `n` 仍是总吸附件数（沿用 `vrck.rec._ref_cancer.*` 存档键和量纲，不将螃蟹数写进旧键）。日志 `[hub-record] level=_ref_cancer d=… n=… best=True plays=1`，回大厅后蟹座卡片显示「最好 / 上次 / 已玩 1」；在 Running 中 Respawn 放弃的一局不记录。重进世界（Build & Test 或上传后）记录与设置仍在。
10. 原有返回/重试/Respawn 验收（下文与 HUB_LOOP_PLAN）照旧，结果卡两颗按钮用鼠标左键点（不再是 Interact 提示）：「再来一次」日志 `[hub]` 重试链、「回大厅」日志 return 链。

### 截图与读数

- 大厅俯视全景（整间房、两块面板、灯光），附 `HubRoomArt` Transform 与锚点报告行。
- 出生点玩家视角（HubSpawn，眼高约 1.6 m）看选关板：六张卡片完整、不镜像、不截字；另在离选关板 2 m、3 m 各一张；南墙面板怎么玩页与设置页正面各在 2 m、3 m 各一张。附字体资产名、几个 TMP 的 Font Size（关名 150、设置行 66）、面板根缩放 0.001。
- ClientSim 里鼠标悬停卡片（高亮）与点击后的 Console 日志截图。
- 切换语言后选关板与南墙面板各一张（英、日）。
- 结果卡：Scene 视图俯视结算卡（从卡上方往下看，能看到卡根 BoxCollider 线框与两颗按钮的相对位置，确认按钮上没有单独的碰撞体），另一张骑手视角正面（Result 状态，两颗按钮与文字完整）；回大厅后视角同前；回大厅后蟹座卡片的记录行。


## owner VR 复测

在真实客户端戴头显：走进单人区能读六关名称和目标行；在出生点转身朝南，走近南墙 2–3 m 能读怎么玩页的规则、操作表和设置页的设置行，翻页动效顺畅；激光指向后扳机能点中卡片和设置箭头，改语言/操作方式立即生效，退出重进仍保留；在大厅走动不会误入；扳机每次只启动所指一关。蟹座和野餐各跑一局：完整结果可读8秒、回大厅按钮可提前回、再来一次不会被旧计时拉走；回房后恢复正常身高/移动并可立即选另一关。地图0和地形实验室各按一次回大厅。记录是否看到两次瞬移、是否晕、不缩放/不锁座；有问题附设备、Avatar、日志与截图。

## 未决与验证边界

2026-11-28 owner VR 验收：窗外分层远景（舒服）与 Blender 烘焙光照（没问题）；大厅走路碰撞、面板翻页动效仍待 VR 验证。

当前改动未在 Unity/Udon/Play/Build & Test/VR 中验证。退座/返回未到时每1秒复查/恢复，不会逐帧狂发传送；无本地玩家/无大厅落点则报错，不假装成功。多人本地岛开关不互通，仍不在本轮范围。面板与结算卡是 VRChat 世界空间 UI（VRC_UiShape + uGUI Button + TMP）；结算卡正文的很多字不在面板字体资产里，靠 VRChat 内置后备字体，是否要把正文字并入字符集待 owner 看过 VR 效果再定，VRChat 客户端里的激光指针与点击未验证；FBX 轴向只在本机按导出设置推算，导入后的锚点比对是验证点。PlayerData 读写、客户端语言码、OnPlayerRestored 时序都未在真实客户端验证。没有新增 Riding 接口要求，调用现有 RequestExit/IsLocalPlayerSeated/TrySeatLocalPlayer。

## Respawn：放弃并回大厅

本地 OnPlayerRespawn先AbortRound（Running才需冻结，忽略allowAbort界面许可），取消待开始/自动入座/旧返回/重试，再按同一个BeginReturn退座并返回。结果呈现器DismissForReturn隐藏卡，不出放弃结果。AbortRound立刻使state离开Running，所以UpdateHoldInLevel不再把人拉回关卡。重复Respawn仍只保留最新一次返回。

证据：官方[OnPlayerRespawn](https://creators.vrchat.com/worlds/udon/graph/event-nodes/#onplayerrespawn)说明菜单Respawn会触发本地事件；[Station](https://creators.vrchat.com/worlds/components/vrc_station/)提供ExitStation并说明Station可阻止常规离座，但没有承诺菜单Respawn必然先退出站。所以不能把收到Respawn或自己清掉seated缓存当成退座证据。当前Riding的seated只由OnStationExited清，IsExitPending持续到回调；launcher等seated=false才移动。RequestExit取不到有效请求时用已有VRCStation.ExitStation后备；不修改Riding文件。

本地底板序列化回读：StoryMode场景spawns的fileID1425292521就是HubSpawn，旧位置(1200,.1,-2.8)、spawnRadius=0。本次装配器每次显式把场景描述符唯一spawns指向HubSpawn、半径0、朝向AlignPlayerWithSpawnPoint，再将HubSpawn设为(1200,.1,.8)。未读取Windows生成AllMapsHub的当前场景，因此操作员必须在重建后回读VRCWorld.spawns[0]的对象引用/坐标，不以底板证据冒充合集实测。

新增验收：在蟹座/野餐Running、自由练习Running、结果等待、回大厅退座中各从VRChat菜单Respawn。预期Running先round aborted，seated确认清除后回HubSpawn，active island0/4，卡不可见，后续没有hold-in-level传送。再点同关应重新唤醒并复位，道具与计时重新开始。模拟延迟OnStationExited：结果卡出现恢复提示且每秒检查、座位组件负责重发；卡上再来一次取消旧返回，确认退座后才重新开始。截图附Respawn前后视角、state、seated、IsExitPending、isParked与pending读数。

## 字段重建的依据

Linux工作区没有安装的Packages UdonSharp源码，不能确认目标1.x的FormerlySerializedAs对backing Udon变量也有效。读取上游固定commit的[UdonVariableStorageInterface](https://github.com/vrchat-community/UdonSharp/blob/aecbdbb7fc52c6f53fec2f4d314f0c11ffddb40c/Packages/com.vrchat.UdonSharp/Editor/Serialization/StorageInterfaces/UdonVariableStorageInterface.cs)：GetVariable/GetElementType按当前变量名查publicVariables/fieldDefinitions；该读写层没有旧名回退。这不是「所有版本绝不支持」的证明，所以本实现不冒充已验证迁移支持：直接删除旧字段，由Assemble All-Maps Hub写入levelButtons、CopyProxyToUdon并验证新变量存在。仅刷新脚本而不重新装配不能验收。
