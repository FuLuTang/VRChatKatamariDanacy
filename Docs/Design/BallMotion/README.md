# T46 球形运动离线参考模型

> **DRAFT 草案 / UNVERIFIED**：这是可运行、可重复的主机侧标准库参考模型，用于讨论和测试数学性质；不是 Unity、Udon 或 VRChat 实现。公共接口未冻结。没有声称 VR、舒适性、Udon runtime、Unity、网络或设备实测通过。

## 状态分列

### 【已定】
- 共享地图坐标中的碰撞半径与 Avatar 眼高、表现尺寸分离；球碰撞使用统一语义半径，见 [`Docs/02_TECHNICAL_CONTRACTS.md`](../../02_TECHNICAL_CONTRACTS.md) 第1–3节。
- 本地对象分为 `BallPhysicsRoot`、`BallVisualRollRoot`、`CoreMesh`、`AttachmentRoot`、独立 `FollowRig`；视觉滚动不得作为玩法判定，FollowRig 不挂在滚动树下。
- 骑乘用 Station + 独立 FollowRig（`Runtime/Riding/BallRideStation`），真人 VR 舒适性仍待 T05；姿态与球体自转分离，见 [`Docs/Evidence/StationPlatform/README.md`](../../Evidence/StationPlatform/README.md) 与 [`Docs/Evidence/StationPlatform/station_decision.md`](../../Evidence/StationPlatform/station_decision.md)。T04 记录真人 VR 与舒适性仍待 T05。

### 【DRAFT 草案】
- 固定步长积分：`advance(elapsed_s, ...)` 累积经过时间，仅按 `fixed_dt_s` 更新。相同初始状态、输入序列及步长序列产生相同结果；Python 浮点实现不承诺跨平台逐位一致。
- 位置 `p=(x,y,z)` 米，速度 `v=(vx,vy,vz)` 米/秒；球心由速度积分。`heading_deg` 是水平行进控制朝向，`turn_rate_degps` 单位度/秒。可视自转 `spin_x_deg` 根据路程/半径计算并独立维护；既不反向驱动位置，也不参与碰撞、拾取或 PvP 判定。侧移为受限横向速度意图。
- 速度模型按纵/横向分解（见 [`BallMotor/BALL_INERTIA.md`](../BallMotor/BALL_INERTIA.md)）：加速度 `acceleration_mps2`、反推刹车 `braking_mps2`（只给与前向速度反号的输入）、指数摩擦 `friction_per_s`、无前进输入时的线性滚动阻力 `rolling_resistance_mps2`、横向额外衰减 `lateral_grip_per_s`、倒车上限取 `SpeedB/SpeedF`。前进上限取 WLK 速度表 `SpeedF(D)÷36`（`forward_speed_mps`，与 `WlkRunParamMath` 同值，侧移上限 `SpeedS`），其余长度型量按速度倍数 `s = 前进上限(D)/max_speed_mps` 缩放，时间常数（摩擦、抓地、转向速率）不缩放。
- 半径用暂定线性映射 `r=base+(max-base)*clamp(growth,0,1)`（米）；只用于离线场景。速度不再随成长降额（`growth_*_factor` 已删除），而是按 `s` 放大。参数全属可替换实验假设，不是定案数值。
- 地面模型为解析平面/无限缓坡 `y=tan(slope)*x`。球心受支持高度约束 `y>=floor(x)+r`，不施加弹跳或坡面动力学。墙面作为自由侧约定的解析平面；每固定步对球心线段做连续球-平面扫掠，解首次距离等于半径的时刻，再去除指向固体的法向速度，避免单步跨过薄墙。墙面角点、双面碰撞、复杂地形尚非完整碰撞解。
- 跟随取景不在本模块：唯一模型是 [`BallLayers/FollowRig/follow_rig.py`](../BallLayers/FollowRig/follow_rig.py)，本模块不含眼高。旧的 `FollowRig` 类与 `eye_height_m = 1.6` 已删除（2026-11-15）；眼点公式为 `eye = 球心 − forward·(0.75 + 2.2r) + up·(0.55 + 2.4r)`，见 `Docs/OPEN_DECISIONS.md` (k)。
- 卡住超过 `stuck_timeout_s` 后清零速度并投影到解析地面；超出 `bounds_half_extent_m` 则置 `out_of_bounds` 并恢复原点。复位行为是离线占位策略，正式世界的恢复点/状态须另定。
- Python 标准库参考代码：[`ball_motion.py`](ball_motion.py)。目前接口仅用于本草案与测试，不冻结。

### 【未决】
- 世界尺度仍为 **OPEN，等待 T06**；不得把这里的米制参数当作最终地图尺度。
- 公平阈值、回合时长、结算细则不得由本模型决定；速度/转向随成长的函数、坡度上限、球体与墙角的实际手感、追尾延迟/舒适阈值都需讨论或实测。参考 [`Docs/08_SOURCES_AND_OPEN_QUESTIONS.md`](../../08_SOURCES_AND_OPEN_QUESTIONS.md)，特别是 Q2/Q3/Q4/Q8；其中没有替本任务解决世界尺度。
- `growth_fraction`、`slope_deg`、`bounds_half_extent_m` 与全部速度/加速度参数均为显式占位参数，不构成已批准数值；跟随取景的滤波频率与眼点参数在 `BallLayers/FollowRig/`，不在本模块。
- Udon 可实现性、Station 的 VR 行为、真实坡道与物理碰撞、网络追尾/同步均未验证（UNVERIFIED）。

## 参数单位表（默认值仅供参考实现运行）

| 参数 | 默认值 | 单位 | 状态 |
|---|---:|---|---|
| `fixed_dt_s` | 1/120 | 秒 | DRAFT 占位 |
| `base_radius_m` / `max_radius_m` | 0.5 / 2.0 | 米 | DRAFT 占位，世界尺度 OPEN |
| `max_speed_mps`（参考球上限，只作 `s` 的分母；实际前进上限取 WLK 表） | 4.0 | 米/秒 | 缩放基准 |
| `acceleration_mps2` / `braking_mps2`（参考球值，× s） | 7.5 / 8.0 | 米/秒² | PROVISIONAL |
| `rolling_resistance_mps2`（参考球值，× s） | 1.9 | 米/秒² | PROVISIONAL |
| `friction_per_s` / `lateral_grip_per_s` | 0 / 2.9 | 每秒⁻¹ | PROVISIONAL，不缩放 |
| `turn_rate_degps` | 110 | 度/秒 | DRAFT 占位 |
| `slope_deg` | 调用方输入 | 度 | 坡度上限未决 |

## 运行与测试

从仓库根运行：`python3 -m unittest discover -s Docs/tests`。该命令只验证主机侧参考代码性质，不是 Unity/Udon/VR 或网络验收。

## Unity 实现

平面运动这一层已移植为 `VRChatKatamariDanacyUnity/Assets/VRC_Katamari/Runtime/Motion/BallMotionMath.cs`（`VRCKatamari.Motion`，纯静态类），EditMode 测试在同项目 `Tests/EditMode/Motion/BallMotionTests.cs`。只覆盖 `_step` 的速度/位移部分，仍是 DRAFT：参数全部由调用方传入，模型默认值没有写成项目常量。

接口只有一个入口、无重载：

```
bool BallMotionMath.TryStep(forward, turn, lateral, headingDegrees, velocity, deltaTime,
    sizeScale, maxSpeedMps, reverseSpeedFraction, accelerationMps2, brakingMps2, frictionPerSecond,
    rollingResistanceMps2, lateralGripPerSecond, turnRateDegreesPerSecond, maxLateralMps,
    out nextHeadingDegrees, out nextVelocity, out displacement)
```

- 坐标系与单位：世界坐标，+Y 向上，米与秒；运动只在 XZ 平面。`headingDegrees` 是绕 +Y 的偏航、输出恒在 [0,360)，0 面向 +Z，forward=(sin h, 0, cos h)、横向（右）=(cos h, 0, -sin h)，与 Unity yaw 同向。速度 m/s，`displacement` 是本步的米数。
- 每步顺序见 `BALL_INERTIA.md` §2：长度型量乘 `sizeScale` → 转向并取模 → 沿**转向后**的朝向分解纵/横速度 → 推力（反推用 braking）→ 纵向 `exp(-friction*dt)`、横向 `exp(-(friction+grip)*dt)` → 侧移输入 → 无前进输入时滚动阻力 → 纵向夹到 `[-(SpeedB/SpeedF)·cap, cap]`、总速度压到 cap → `p += v*dt`。
- 垂直运动不在本层：`velocity.y` 不参与计算，`nextVelocity.y` 与 `displacement.y` 恒为 0。重力、坡面 `y>=floor(x)+r`、墙法向去速、卡住计时与越界复位都不在这里；持有垂直速度的调用方自行合并。
- 不做子步进、不裁剪位移：快球穿薄墙由接触求解的子步与段扫掠负责（`ContactSolveMath`，`MaxSubSteps`），本层必须把整段 `v*dt` 交给它。
- `sizeScale` 参数是速度倍数 `s = WLK 前进上限(D) / maxSpeedMps`（`WlkRunParamMath`），由调用方算出；`maxSpeedMps` 传带冲刺倍数的前进上限，倒车比例 `reverseSpeedFraction` 与侧移上限也由调用方按 `SpeedB/SpeedF`、`SpeedS/SpeedF` 传入。本层不做体积↔半径映射（见 `SizeModelMath`）。
- 与 Python 的差异：非法输入返回 `false` 且不写任何 out（模型抛异常或让 NaN 穿过夹取）；`dt<=0` 拒绝（`dt=0` 会让速度上限在没有时间流逝时夹一次）；`%` 用正模实现；算术由 double 变 float；有限输入但中间量溢出（加速度、阻尼指数、位移长度）同样拒绝而不夹取。

Python 测试 → NUnit 对照：

| Python | NUnit | 说明 |
|---|---|---|
| `test_fast_sweep_does_not_tunnel_thin_wall` | `StepTravelIsUnclampedAndReproducible`（部分） | 只验本层给出完整 `v*dt` 且不裁剪；穿墙防护归接触求解 |
| `test_slopes_5_to_15_degrees_stay_supported_and_stable` | 未移植 | 坡面支持是垂直方向的事（`y>=floor(x)+r`、`vy` 恒 0），本层没有 `vy` 通道，当前也未实现 |
| `test_delay_and_fixed_step_are_bounded_and_reproducible` | `StepTravelIsUnclampedAndReproducible` | 定步长累积器归调用方时钟；C# 侧只承诺同一 `dt` 序列可复现 |
| `test_growth_clamps_and_parameters_remain_legal_at_max` | `InputsAreClampedAndSizeScalesEveryLength` | 半径夹取归 `SizeModelMath`；本层验输入夹取与 `sizeScale` 倍率 |
| `test_start_up_time_is_the_same_at_every_size` 等 | `SizeScaleTests` | 起步时间、滑停时间、爬升门、静止后下坡在各球径一致，滑行米数 ∝ `s` |
| `test_out_of_bounds_recovers_to_origin` | 未移植 | 复位/边界属 `BallMotor` 与世界设置 |

另外的语义测试见 `BallMotionTests`（终端速度等于表速上限、松手单调滑行到停、反推用刹车、倒车上限、转弯速度方向滞后、先转后加速、`dt` 分块不可互换、夹取与 NaN/溢出拒绝）与 `SizeScaleTests`。

本次只写源码：**没有**在 Unity 里运行 `run_tests`，也没有做 UdonSharp 全量编译（写作者不是 Unity 操作者）。这两项仍需 Unity 侧确认。

### `BallMotor` 组合层

`KatamariBallMotor` 持有每帧状态（heading、速度、球心、半径、growth、卡住计时）与定步长累积器，各层保持无状态、只返回 `bool`。串联顺序与每个边界传什么见 [BallMotor README](../BallMotor/README.md)「每帧顺序」「边界数据」：

- **ControlIntentMath → BallMotionMath**：本步 `dt`、Move2D 轴对（设备量，不是世界方向）、舒适转向边沿（化成 ±1）、当前 heading 与平面速度；朝向基准（相机/rig yaw）由适配层给。
- **BallMotionMath → `StepContactV2`（接触求解）**：新平面速度、本步请求位移；接触求解给出最终球心、支撑法线、去掉法向分量后的速度。
- **接触求解 → PickupAbsorbMath**：最终球心与碰撞半径；吸收判定在位置定稿之后。
- **PickupAbsorbMath → SizeModelMath**：本步确认的体积增量与当前确认体积（只传账本已确认值，不传远程装饰）。
- **SizeModelMath → VisualRollMath**：滚动半径、支撑法线、本步确认位移、是否瞬移/不连续。
- **VisualRollMath → FollowRigMath**：球心世界位置、球半径、水平 yaw 与 7 个眼点系数（4 个几何 + 3 条护栏）；FollowRig 只回位置 + yaw，不回写玩法状态。
- **SizeModelMath → BallMotionMath（下一帧）**：速度倍数 `s = WLK 前进上限(当前语义直径) / maxSpeedMps` 是唯一回灌量，避免半径映射分叉。
