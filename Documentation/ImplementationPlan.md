# 动画角色程序化绳索框架 · 技术实施计划

**Phase 2 · HDRP 实时绳段接触与动力学样板**　|　2026-12-23　|　工作区 `PullingStockings_URP`　|　Unity 6000.5.9f1 / HDRP 17.5

> **当前入口**　在 Unity 中打开 [RopeLab.unity](../Assets/RopeLab/RopeLab.unity)，进入 Play 后用鼠标左键拖动橙色绳索。按 `D` 检查代理与接触，按 `P` 重放。见 [样板使用说明](./RopeLab.md)。

当前目标是 TA 研究和可重复的实时验证。保留 §1.1 的初版 18 项选择，第二次八轮评审的 60 项决策汇总在[连续绳技术设计](./RopeDesign.md)。阶段编号和验收顺序以本版 §12 为准。[术语](../GLOSSARY.md)与[架构决策 0001](../docs/adr/0001-continuous-rope-material.md)区分已实现的按圈分配、周期碰撞代理和后续逐段动力学。

## 1. 技术路线与评审结论

| 决策 | 选择与理由 | 何时调整 |
| --- | --- | --- |
| 宿主工程 | 沿用现有 HDRP 17.5 和 Input System，独立场景不修改 `Girl_P`、构建列表或全局渲染设置。 | 需要评估 URP 时在单独宿主验证材质与 Pass，复用独立的求解器。 |
| 求解器 | Meta 作为首要架构参考，生产路径只保留 XPBD。统一步长、柔度、接触乘子与绳长预算。 | 若压测不足，先比较子步、候选数和数据布局，保留相同约束定义。 |
| 身体 | Animator 与 SkinnedMeshRenderer 继续驱动角色。直绳与单圈采用运动学表面，双腿多圈在动画和 IK 后限制贴合点间距。 | 视觉压痕独立调节。完整的双向刚体动力学仍待验证。 |
| 缠绕与交叉 | 自由接触允许滑动，稳定转折生成可撤销的锚点，指定交叉由局部有向间距约束保护。 | 任意绳结的拓扑保持没有普遍保证，超范围动作采用连续检测、子步回退及显式解锁。 |
| 验证顺序 | 基线与连续传力优先，随后验证接触、角色反馈、形变、外观和工具。 | 每阶段复用前一版的场景与测试。高风险改动先对照原型和成本，再切换默认路径。 |

**首批验收**　在 `Girl_P` 双腿多圈中对照原来的十道闭环与两条连续绳。检查切向抓取、邻圈传力、两份独立储量、材料坐标和张力显示。独立人偶保留无引导代理接触、抓放与 B0/B1 计时，两个样板的性能数据分别记录。

### 1.1 已确认的 18 项设计选择

| 编号 | 确认的行为与默认值 | 设计位置 |
| --- | --- | --- |
| Q01 | 分段配置。默认恢复软引导，保留有效缠绕和指定交叉。 | §6.1、§7.2 |
| Q02 | 绳长不足时先用松弛量，再滑移、按许可放绳、有限伸长，最后触发保护。Animator 保持控制权。 | §7.3 |
| Q03 | 分区选择原始蒙皮、独立简化蒙皮、骨骼代理或忽略。 | §5.3 |
| Q04 | 多层碰撞，支持分段覆盖和接触锁层。动态布料先单向接入。 | §5.3 |
| Q05 | 压痕逐层传递，支持材质参数、权重遮罩、两侧隆起与恢复。 | §10.1 |
| Q06 | 共用 GPU 形变输入，绳体跟随接触面下沉。交叉顺序优先于视觉深度。 | §10.1 |
| Q07 | 预设交叉默认 Sliding，自然接触默认 Free，另有 Locked 和 Releasable。 | §8.1 |
| Q08 | 预设绳结结合局部物理与拓扑约束。 | §8.1 |
| Q09 | Unity 原生编辑优先，后续接入 DCC 中心线和实时状态转预设。 | §6.3 |
| Q10 | 骨骼与分区坐标定位，投影到目标表面后预松弛。 | §6.2、§6.3 |
| Q11 | 预设版本继承、角色局部覆盖、差异预览、冲突处理与回滚。 | §6.3 |
| Q12 | 独立 Rope Studio，支持编辑、动画预览、模拟、暂停和单步。 | §6.4 |
| Q13 | 时间轴拖动时近似预览，松手后从快照恢复并重放。 | §6.4 |
| Q14 | 游戏只走实时求解。时间轴缓存限编辑器使用。 | §6.4、§11.1 |
| Q15 | PC 与移动端分档，各档均需实机测量。 | §11.1 |
| Q16 | 根据距离、交互、运动和预算调整 LOD，先降低显示开销。 | §11.1 |
| Q17 | 按平台和预设在初始化时确定物理节点数，实例运行期间固定。 | §7.3、§11.1 |
| Q18 | 每条绳独立配置收放范围、速度与张力控制，默认有限收放。 | §7.3 |

## 2. 现有工程与接入位置

### 2.1 版本、包与渲染管线

| 已核实的现状 | 设计影响 |
| --- | --- |
| [ProjectVersion](../ProjectSettings/ProjectVersion.txt) 指向 `6000.5.9f1`。[manifest](../Packages/manifest.json) 直接安装 HDRP 17.5.0，未安装 URP。默认管线和 High Fidelity、Balanced、Performant 三档均指向 HDRP。见 [GraphicsSettings](../ProjectSettings/GraphicsSettings.asset#L40) 与 [QualitySettings](../ProjectSettings/QualitySettings.asset#L7)。 | 当前样板使用 HDRP/Lit。未来 URP 验证可参考 [Unity 6000.5 对应的 URP 17.5.0 清单](https://github.com/Unity-Technologies/Graphics/blob/c930feab9f105738328d183bb3c32758d8da0ac3/Packages/com.unity.render-pipelines.universal/package.json#L1-L14)。在该宿主单独验证编译、材质、Renderer Data 与质量档，不改当前全局管线。 |
| [锁文件](../Packages/packages-lock.json) 中 Collections 6.5.0、Input System 1.20.0、Cinemachine 3.1.7 为直接依赖。Burst 1.8.30、Mathematics 1.4.0、Splines 2.9.0、Test Framework 1.7.0、Performance Testing 3.5.0 为传递依赖。 | 样板通过独立程序集使用现有依赖。若封装为 UPM 包，再显式声明直接依赖。Splines 仅供编辑器导入或手柄，输入和性能测试按需启用。无 Oculus、专有 XR 或第三方绳索运行时依赖。 |
| [构建设置](../ProjectSettings/EditorBuildSettings.asset#L7-L10) 唯一启用场景为 `Assets/Scene/Girl_P.unity`。初检时自有代码集中于 `Assets/Script` 和 `Assets/Editor`，未发现项目自有绳索模块、独立 asmdef 或对应自动化用例。 | 新增独立运行时与测试程序集及样板场景，原构建列表不变。运行时不依赖默认程序集 `Assembly-CSharp`。必须接入旧行为时由宿主脚本引用运行时程序集。 |

### 2.2 角色、动画和既有渲染

- [Girl.fbx 导入设置](../Assets/Girl_Leg/Girl.fbx.meta#L33) 开启可读，包含 Hips、Spine、Chest、UpperChest、肩臂及腿部映射。角色使用 [GirlStocking.controller](../Assets/Girl_Leg/Animation/GirlStocking.controller)，已有四个待机状态、LookAtFeet、首层 IK。[动画脚本](../Assets/Script/GirlStockingAnimation.cs#L41) 会固定脚部并随机切换待机。测试时在样例中按固定时间表驱动动画，记录最终姿态，避免每次回放姿态不同。
- [Girl_P 拉拽与裙摆绑定](../Assets/Scene/Girl_P.unity#L125144) 有腿部渲染器及两套裙摆关联。[动画](../Assets/Scene/Girl_P.unity#L128484) 和 [镜头](../Assets/Scene/Girl_P.unity#L133888) 都引用现有拉拽对象。`StockingMousePull` 执行顺序为 −200，且可能在 [Magica 模拟前](../Assets/Script/StockingMagicaCollisionBridge.cs#L98) 或 [LateUpdate](../Assets/Script/StockingMousePull.cs#L2206) 推进。绳索使用独立时钟和姿态版本号，每个物理步只提交一次。
- [腿面查询](../Assets/Script/StockingLegClearance.cs#L19) 已有 BakeMesh、拓扑缓存、包围盒树更新和射线限制。[拉拽实现](../Assets/Script/StockingMousePull.cs#L694) 有骨权重、命中三角形与重心插值。可借鉴几何和测试方法。现有类绑定腿部、修改工作网格且不提供绳段扫掠，不能直接承担完整身体查询。
- [Body](../Assets/Girl_Leg/Body/Body.mat#L26) 和 [Leg](../Assets/Girl_Leg/Leg/Leg.mat#L26) 引用同一个 [HDRP StackLit 图](../Assets/ShaderLibrary/Skin.shadergraph#L3992)。[皮肤压力 HLSL](../Assets/ShaderLibrary/StockingSkinPressure.hlsl#L145) 有局部位移与法线实现，依赖旧破洞数据。[镜头](../Assets/Script/StockingCameraViewSwitcher.cs#L6) 和 Kino 使用 HDRP。URP 样例仅迁入获准使用的角色、骨架、动画和必要贴图，另配 URP 材质及简单相机。直接复制整个场景会引入管线和脚本依赖。
- [MuscleSimulation](../Assets/Script/MuscleSimulation.cs#L23) 写 BlendShape，[腿部响应](../Assets/Script/StockingLegResponse.cs#L38) 可替换 sharedMesh，[TensionData](../Assets/com.ap.tension-tools/Runtime/Scripts/TensionData.cs#L590) 会写材质槽属性块。样例先隔离这些变量。共存时在变形输入更新后采样，检查网格身份及拓扑，统一合并属性块，不能清空别的效果或向共享材质资产写帧数据。

## 3. 上游调研与许可清单

下列链接固定到检查时的提交。兼容性评价来自源码、清单和版本文件，无上游样例通过本机 6.5 编译或运行的实测结论。**本阶段直接引入的外部实现为零。**

### 3.1 主参考 Meta Utilities 与 NorthStar

[NorthStar RopeSystem 设计文档](https://github.com/oculus-samples/Unity-NorthStar/blob/8de5303a2bf322c8f5bad5b463aea5a80ee2c630/Documentation/RopeSystem.md) 解释了 Verlet 节点、绑定点、分步碰撞、松弛与放绳。对照 [Utilities 快照](https://github.com/meta-quest/Unity-UtilityPackages/tree/bb8a79a76d17c3036d50ca2e040cb26292433223) 后，建议借鉴三层拆分。

| 源码与证据 | 值得保留的设计 | 集成判断 |
| --- | --- | --- |
| [RopeSystem.cs](https://github.com/meta-quest/Unity-UtilityPackages/blob/bb8a79a76d17c3036d50ca2e040cb26292433223/com.meta.utilities.ropes/Runtime/Rope/RopeSystem.cs#L525-L585) 和 [转折检测](https://github.com/meta-quest/Unity-UtilityPackages/blob/bb8a79a76d17c3036d50ca2e040cb26292433223/com.meta.utilities.ropes/Runtime/Rope/RopeSystem.cs#L731-L942) | 有序锚点、障碍检测、弯折增删、余量分配、放绳和交互事件。动态限制使用 ConfigurableJoint。 | 角色表面会动，单个 Collider 不能描述跨骨骼接触。重写锚点存储、滑动和生命周期，抓取改成求解约束。弯折事件不能当作绳结证明。 |
| [BurstRope.cs](https://github.com/meta-quest/Unity-UtilityPackages/blob/bb8a79a76d17c3036d50ca2e040cb26292433223/com.meta.utilities.ropes/Runtime/Rope/VerletRope/BurstRope.cs#L246-L348) | 持久 NativeArray、预测与距离修正分开、批量 OverlapSphereCommand 后处理穿透。[子步调度](https://github.com/meta-quest/Unity-UtilityPackages/blob/bb8a79a76d17c3036d50ca2e040cb26292433223/com.meta.utilities.ropes/Runtime/Rope/VerletRope/BurstRope.cs#L387-L435) 可对照。 | 主要检测节点与场景碰撞体。每节点固定候选容量，[角度 Job 声明](https://github.com/meta-quest/Unity-UtilityPackages/blob/bb8a79a76d17c3036d50ca2e040cb26292433223/com.meta.utilities.ropes/Runtime/Rope/VerletRope/BurstRope.cs#L499-L526) 未见在该距离迭代中调度。缺少跨绳线段接触、稳定交叉和蒙皮表面绑定。重写内核。 |
| [TubeRenderer.cs](https://github.com/meta-quest/Unity-UtilityPackages/blob/bb8a79a76d17c3036d50ca2e040cb26292433223/com.meta.utilities.ropes/Runtime/Rope/VerletRope/TubeRenderer.cs#L143-L234) 与 [网格 Job](https://github.com/meta-quest/Unity-UtilityPackages/blob/bb8a79a76d17c3036d50ca2e040cb26292433223/com.meta.utilities.ropes/Runtime/Rope/VerletRope/TubeRenderer.cs#L262-L324) | 预分配环形截面、Catmull–Rom 细分、UV、法线、切线和扭转。 | 最适合单独改造的一段。可在保留 MIT 声明后测试隔离移植。首选独立实现平行移动标架，避免把节点数组、更新时机和输入一起带入。 |
| [包清单](https://github.com/meta-quest/Unity-UtilityPackages/blob/bb8a79a76d17c3036d50ca2e040cb26292433223/com.meta.utilities.ropes/package.json)、[程序集](https://github.com/meta-quest/Unity-UtilityPackages/blob/bb8a79a76d17c3036d50ca2e040cb26292433223/com.meta.utilities.ropes/Runtime/Ropes.asmdef)、[抓取器](https://github.com/meta-quest/Unity-UtilityPackages/blob/bb8a79a76d17c3036d50ca2e040cb26292433223/com.meta.utilities.ropes/Runtime/Rope/RopeGrabAnchor.cs#L1-L35) | `com.meta.utilities.ropes@1.0.2` 声明 `com.meta.utilities@1.1.1`、`com.meta.xr.sdk.interaction@66.0.0`、`com.vvrvvd.spline-editor@2.2.4`。还使用 Burst、Jobs、Collections。 | 整包接入会带入额外依赖，且未在清单声明 Unity 6.5 验证。只复用设计或隔离的许可代码。[Utilities 许可](https://github.com/meta-quest/Unity-UtilityPackages/blob/bb8a79a76d17c3036d50ca2e040cb26292433223/LICENSE) 和 [NorthStar 许可](https://github.com/oculus-samples/Unity-NorthStar/blob/8de5303a2bf322c8f5bad5b463aea5a80ee2c630/LICENSE) 均为 MIT，关联 SDK 与资源另查。 |

### 3.2 其余六个项目

| 仓库与兼容性证据 | 实际实现和依赖 | 直接复用 / 改造 / 重写 | 许可处理 |
| --- | --- | --- | --- |
| [strayTrain/SkinnedMeshCollision](https://github.com/strayTrain/SkinnedMeshCollision/tree/9a39d609ea971c8d6c36ce63ccc9d03a069d30b7) · [5.5.0f3](https://github.com/strayTrain/SkinnedMeshCollision/blob/9a39d609ea971c8d6c36ce63ccc9d03a069d30b7/ProjectSettings/ProjectVersion.txt) | [按骨骼组织三角形和更新顶点](https://github.com/strayTrain/SkinnedMeshCollision/blob/9a39d609ea971c8d6c36ce63ccc9d03a069d30b7/Assets/Scripts/Skinned%20Mesh%20Collision/SkinnedMeshCollider.cs#L122-L216)，旧式四权重 BoneWeight。[射线与球面最近点](https://github.com/strayTrain/SkinnedMeshCollision/blob/9a39d609ea971c8d6c36ce63ccc9d03a069d30b7/Assets/Scripts/Skinned%20Mesh%20Collision/SkinnedMeshCollisionUtilities.cs#L51-L135) 返回重心等信息。SphereCastAll 的该实现是定点球查询。 | 仅研究思路。从本工程几何代码及数学定义独立实现多权重、BlendShape 对照、线段与三角形连续检测。 | [README](https://github.com/strayTrain/SkinnedMeshCollision/blob/9a39d609ea971c8d6c36ce63ccc9d03a069d30b7/README.md) 和文件树未找到明确代码授权，禁止作为本方案的源码依赖。 |
| [Bipolar-Games/Cable-Physics](https://github.com/Bipolar-Games/Cable-Physics/tree/10a6a7ac111fc858f18e5bdad0942ce46b54ff45) · [README 标注 2020.3+](https://github.com/Bipolar-Games/Cable-Physics/blob/10a6a7ac111fc858f18e5bdad0942ce46b54ff45/README.md) | [Cable.cs](https://github.com/Bipolar-Games/Cable-Physics/blob/10a6a7ac111fc858f18e5bdad0942ce46b54ff45/Scripts/Cable.cs#L113-L242) 双向线测、插入和撤销折点，[Cable3D](https://github.com/Bipolar-Games/Cable-Physics/blob/10a6a7ac111fc858f18e5bdad0942ce46b54ff45/Scripts/3D/Cable3D.cs#L15-L22) 调用 PhysX Linecast，[长度模块](https://github.com/Bipolar-Games/Cable-Physics/blob/10a6a7ac111fc858f18e5bdad0942ce46b54ff45/Scripts/CableLengthConstraint.cs#L55-L66) 限制超长。 | 借鉴邻点直连检测。重写为有限半径、运动表面、整条绳检测及滞回，避免仅从端点处理。 | README 有 MIT 徽章，检查的树中未见独立许可证文本。记录此差异，复用源码前核对授权及署名，当前仅参考。 |
| [Hrober0/Cable-physics](https://github.com/Hrober0/Cable-physics/tree/4ec0cc7a94efc93b66616047ee7229833f302c7f) · [2021.3.15f1](https://github.com/Hrober0/Cable-physics/blob/4ec0cc7a94efc93b66616047ee7229833f302c7f/ProjectSettings/ProjectVersion.txt) | [PhysicCable.cs](https://github.com/Hrober0/Cable-physics/blob/4ec0cc7a94efc93b66616047ee7229833f302c7f/Assets/PhysicCalbes/Scripts/PhysicCable.cs#L36-L112) 实例化刚体并连接 SpringJoint。[预制体](https://github.com/Hrober0/Cable-physics/blob/4ec0cc7a94efc93b66616047ee7229833f302c7f/Assets/PhysicCalbes/Prefabs/PhysicCableMF.prefab#L767-L810) 使用 SphereCollider。依赖 PhysX、NaughtyAttributes 及示例交互代码。 | 多线场景可用于对照。碰撞依靠物理组件，未见显式交叉排序。运行时不采用逐节点 GameObject 和关节链。 | [MIT](https://github.com/Hrober0/Cable-physics/blob/4ec0cc7a94efc93b66616047ee7229833f302c7f/LICENSE)，第三方特性库与演示资产单独核对。 |
| [JohannHotzel/soft-mesh](https://github.com/JohannHotzel/soft-mesh/tree/1a2772ffad6fa2a42751a8f64a2b5d73624c49e6) · [6000.5.6f1](https://github.com/JohannHotzel/soft-mesh/blob/1a2772ffad6fa2a42751a8f64a2b5d73624c49e6/ProjectSettings/ProjectVersion.txt) / [URP 17.5.0](https://github.com/JohannHotzel/soft-mesh/blob/1a2772ffad6fa2a42751a8f64a2b5d73624c49e6/Packages/manifest.json) | [SoftMesh.compute](https://github.com/JohannHotzel/soft-mesh/blob/1a2772ffad6fa2a42751a8f64a2b5d73624c49e6/Assets/SoftMesh/Scripts/SoftMesh.compute#L1-L83) 有弹簧、速度衰减和冲击。[宿主](https://github.com/JohannHotzel/soft-mesh/blob/1a2772ffad6fa2a42751a8f64a2b5d73624c49e6/Assets/SoftMesh/Scripts/SoftMesh.cs#L115-L157) 使用 MeshFilter、MeshCollider、ComputeBuffer.GetData 和 CPU 网格回写。 | 可独立改造弹簧衰减数学。将静止坐标目标换成蒙皮后逐帧重建的压痕标量，去掉同步读回和碰撞器重烘。 | [MIT](https://github.com/JohannHotzel/soft-mesh/blob/1a2772ffad6fa2a42751a8f64a2b5d73624c49e6/LICENSE)。GPU 形变的版本参考最贴近，宿主不能直接替换角色。 |
| [JohannHotzel/UnitySimplePhysics](https://github.com/JohannHotzel/UnitySimplePhysics/tree/092d766c57201454e2f5a8302047797c313b1c99) · [6000.5.6f1](https://github.com/JohannHotzel/UnitySimplePhysics/blob/092d766c57201454e2f5a8302047797c313b1c99/ProjectSettings/ProjectVersion.txt) / [URP 17.5.0](https://github.com/JohannHotzel/UnitySimplePhysics/blob/092d766c57201454e2f5a8302047797c313b1c99/Packages/manifest.json) | [RopeGenerator](https://github.com/JohannHotzel/UnitySimplePhysics/blob/092d766c57201454e2f5a8302047797c313b1c99/Assets/SimplePhysics/Scripts/Rope/RopeGenerator.cs#L41-L103) 使用 Rigidbody 与 ConfigurableJoint，[Rope](https://github.com/JohannHotzel/UnitySimplePhysics/blob/092d766c57201454e2f5a8302047797c313b1c99/Assets/SimplePhysics/Scripts/Rope/Rope.cs) 负责 LineRenderer。[SoftBody](https://github.com/JohannHotzel/UnitySimplePhysics/blob/092d766c57201454e2f5a8302047797c313b1c99/Assets/SimplePhysics/Scripts/SoftBody/SoftBody.cs#L98-L181) 建立刚体与关节。 | 可参考小型测试夹具、阻尼对照。不接入整身软体或第二套绳长求解器。 | [MIT](https://github.com/JohannHotzel/UnitySimplePhysics/blob/092d766c57201454e2f5a8302047797c313b1c99/LICENSE)。模型、演示资源不随代码自动纳入。 |
| [uChase/RopeSimulation](https://github.com/uChase/RopeSimulation/tree/a03a8c22636bb54f630a8003a66f67983ce08a10) · [6000.3.9f1](https://github.com/uChase/RopeSimulation/blob/a03a8c22636bb54f630a8003a66f67983ce08a10/ProjectSettings/ProjectVersion.txt) / [URP 17.3.0](https://github.com/uChase/RopeSimulation/blob/a03a8c22636bb54f630a8003a66f67983ce08a10/Packages/manifest.json) | [Rope.cs](https://github.com/uChase/RopeSimulation/blob/a03a8c22636bb54f630a8003a66f67983ce08a10/Assets/Scripts/Rope.cs#L323-L429) 用三对角系统求链上乘子，支持 [Verlet](https://github.com/uChase/RopeSimulation/blob/a03a8c22636bb54f630a8003a66f67983ce08a10/Assets/Scripts/VerletSolver.cs)、[RK4](https://github.com/uChase/RopeSimulation/blob/a03a8c22636bb54f630a8003a66f67983ce08a10/Assets/Scripts/RK4Solver.cs) 和 [平行移动标架](https://github.com/uChase/RopeSimulation/blob/a03a8c22636bb54f630a8003a66f67983ce08a10/Assets/Scripts/Rope.cs#L245-L315)。 | 参考积分对比和标架验证。跨绳接触会打破单链结构。按论文独立实现，不复制其解算、网格或基准代码。 | [README](https://github.com/uChase/RopeSimulation/blob/a03a8c22636bb54f630a8003a66f67983ce08a10/README.md) 和文件树未见明确许可证，按无可确认复用授权处理。 |

**许可与交付。** 决定引入 MIT 代码时逐文件保存源地址、提交、改动和原版权及许可文本，见 [MIT 原文](https://opensource.org/license/mit)。无法确认授权时遵循 [GitHub 对未声明许可证的说明](https://docs.github.com/en/repositories/managing-your-repositorys-settings-and-features/customizing-your-repository/licensing-a-repository)，只记录概念、独立编写。当前 [仓库 LICENSE](../LICENSE) 为 `LicenseRef-MITNC-1.0`，含排除和下游保留条件，[README](../README.md) 仍写 MIT。发布前由权利人确认项目与独立包的许可范围，不能把整包标成标准 MIT。现有角色、服装、贴图、动画和 MagicaCloth2、Tension Tools、Kino 均不打入可分发核心。对外示例改用已获分发授权的角色或合成测试网格。

## 4. 六个模块与类职责

当前按 `Assets/RopeLab/{Runtime,Demo,Stage,Tests}` 分开代码、演示和测试。`Forest.Ropes` 只负责固定节点求解、代理、步进和管状网格，`Forest.RopeLab` 负责样板动作、相机、输入与调试。HDRP 材质存入 `Stage`，不向求解器传入材质或相机。

后续按需求扩充 Surface、Pattern、Interaction、Editor 与形变模块。类图表示目标架构。暂不引入 XR、Magica 或第三方绳索运行时。

### 4.1 类职责图

箭头表示调用或组合方向。两个消费者只读求解快照，编辑器不进入 Player。

```mermaid
classDiagram
    class RopeSimulationDriver {
        CapturePose()
        Advance()
        Publish()
    }
    class CharacterRopeRig {
        SampleBones()
        UpdateProxies()
    }
    class SkinnedSurfaceQuery {
        Refit()
        ClosestContact()
        EvaluateAnchor()
    }
    class RopePatternBuilder {
        BindToRig()
        Resample()
    }
    class RopeInteractionManager {
        Enqueue()
        ResolveHandles()
    }
    class RopeWorld {
        BuildPairs()
        SolveSubstep()
        Commit()
    }
    class RopeTubeRenderer {
        UpdateMesh()
    }
    class BodyIndentController {
        UploadContacts()
    }
    RopeSimulationDriver --> CharacterRopeRig
    RopeSimulationDriver --> SkinnedSurfaceQuery
    RopeSimulationDriver --> RopeInteractionManager
    RopeSimulationDriver --> RopePatternBuilder
    RopeSimulationDriver --> RopeWorld
    CharacterRopeRig *-- BodyCollisionProxy
    CharacterRopeRig --> CharacterBodyProfile
    SkinnedSurfaceQuery --> BodySurfaceAnchor
    RopeStudio --> RopePatternEditor
    RopeStudio --> RopeSimulationCache
    RopePatternEditor --> RopePatternAsset
    RopePatternVariant --> RopePatternAsset
    RopePatternBuilder --> RopePatternAsset
    RopePatternBuilder --> SkinnedSurfaceQuery
    RopeWorld *-- XpbdSolver
    RopeWorld *-- WrapAnchorManager
    RopeWorld *-- SegmentBroadphase
    RopeWorld *-- CrossingConstraint
    RopeWorld *-- RopeKnot
    RopeWorld --> RopeFrame
    RopeTubeRenderer --> RopeFrame
    BodyIndentController --> RopeFrame
    BodyIndentController --> RopeDeformationProfile
```

### 4.2 各模块的复用与新增清单

下表的“复用”包含宿主已有功能。提到参考算法的项不代表要把第三方文件放入工程。

| 模块 | 现成可用 | 需适配 | 新建及对外结果 | 依赖与首要风险 |
| --- | --- | --- | --- | --- |
| 01 角色 | Animator、Humanoid Avatar、已有 SMR 与动画 | 明确身体、腿、外衣哪些表面参与碰撞，校准体型与采样时序 | `CharacterRopeRig`、`BoneAnchorRegistry`、`BodyCollisionProxy` 输出姿态及代理快照 | Unity Animation、Physics。缺失胸骨、骨骼缩放、离屏停更 |
| 02 身体表面 | 可读网格和 Unity BakeMesh | 将腿面树的算法拓展到多 SMR、分区、扫掠、缓存 | `SkinnedSurfaceQuery`、`BodySurfaceAnchor` 输出接触、落点速度和稳定坐标 | 01、Mathematics、NativeArray。骨骼混合、退化面、换拓扑 |
| 03 图案 | ScriptableObject、Scene View、Undo | Splines 仅用作可选手柄，已有 Inspector 只借鉴交互习惯 | `RopePatternAsset`、`RopePatternBuilder`、`RopePatternEditor` 输出已绑定路径、初始粒子和交叉 | 01、02，Editor 仅编辑。跨体型投错侧、不可行的初始绳长 |
| 04 物理与多绳 | 现有 Jobs、Burst、Collections | 参考 Meta 的绑定、余量及作业布局，按 XPBD 统一改写 | `RopeWorld`、`XpbdSolver`、`WrapAnchorManager`、`SegmentBroadphase`、`CrossingConstraint` 输出单份 `RopeFrame` | 只消费数值快照、绑定与命令。穿越、过约束、并写冲突 |
| 05 实时交互 | Input System 与 UI 事件过滤 | 现有鼠标拾取改为绳段最近点，和旧拉拽互斥 | `RopeInteractionManager` 和输入适配器输出定位、长度、张力请求 | 相机只在适配器内。抢占、多指重复选择、失焦悬挂 |
| 06 表现 | SMR、Mesh、HDRP 材质基础能力 | 参考现有压力法线与 Meta 截面生成，改为沿绳段分布 | `RopeTubeRenderer`、`RopeMeshGenerator`、`BodyIndentController`、`RopeIndent.hlsl` | 只读 04 快照。细节穿插、时序、低模精度及多 Pass 不一致 |

### 4.3 帧数据流图

```mermaid
flowchart TD
    A["Animator / IK / BlendShape"] --> B["姿态 k 与上一姿态"]
    B --> C["骨骼代理与活动区"]
    C --> D["表面顶点快照与 BVH"]
    E["图案资产与角色映射"] --> F["材料坐标、引导与指定交叉"]
    D --> F
    G["鼠标 / 回放 / 其他输入"] --> H["按步编号的命令"]
    D --> I["粒子预测与扫掠候选"]
    F --> I
    H --> I
    I --> J["全绳 XPBD 迭代"]
    J --> K{"穿透、次序与数值检查"}
    K -->|失败且可重试| I
    K -->|通过| L["提交动态锚点、历史与 RopeFrame"]
    K -->|重试耗尽| M["保留安全状态并报告失败"]
    L --> N["管状网格与材质"]
    L --> O["身体接触列表与压痕"]
    L --> P["调试绘制、录制与计数"]
    O --> Q["颜色、阴影、深度、法线、运动矢量"]
```

**同步约定**

1. 世界坐标以米计。输入在 Update 入队。普通 Animator 在 IK 和已注册形变写入者完成后，由驱动器在确定的 LateUpdate 顺序捕获同一份姿态。若宿主使用固定更新动画，改由相应的动画求值后回调采样。固定步号去重。相机回调不得推进物理。
2. 固定步长累加器对两次已采样姿态按时间插值。步内插值骨骼代理、三角形三个世界顶点与抓点目标。渲染使用同一时刻的绳和接触快照，必要时在 0～1 个固定步之间插值。不得将上一姿态的碰撞结果与下一姿态的压痕混用。追帧超限时记录欠步并重同步，不一次跨越大时间步。
3. 主线程读取 Transform、SMR 和物理组件。Job 只接收不可变姿态和原生数组。所有绳在同一世界求解，命令和锚点增删在步界提交。渲染读取完成的上一缓冲，CPU 写入下一缓冲。若 GPU 尚在使用旧缓冲，按帧围栏延后回收。
4. `RopeFrame` 带步号、姿态号、拓扑版本、每绳粒子范围、前后位置、材料坐标、张力、接触与诊断计数。禁用、重载、销毁时先完成持有数据的 Job，再解订阅、清空渲染绑定并释放自有 Mesh 和缓冲。禁止销毁宿主资产。

## 5. 角色代理与蒙皮表面

### 5.1 两级查询

**第一级。** 按 Humanoid 骨骼及角色校准资产布置胸、腹、骨盆、肩、上臂、前臂、大腿和小腿的 CapsuleCollider、SphereCollider。骨骼局部端点、半径及左右侧可视化调节。独立查询层，默认不向角色施力。多骨骼区域用重叠代理。用世界空间端点和保守半径构造数值代理，扩展绳半径、接触余量、上一步至本步的运动范围。每帧从骨骼直接更新数组，无需逐点调用 Physics.SyncTransforms。若要查询外部 PhysX 障碍，同步由宿主集中处理。

**第二级。** 给每个参与的 SMR 建立静态三角索引、邻接、区域归属和 AABB 树。用代理挑出候选区，边界三角形可属于多个区，按三角 ID 去重。代理包覆不足会漏检，因此活动锚点强制保留邻域，另以保守网格包围盒兜底。调试模式定期与全量三角形对照，漏检时扩大代理或暂时改查整棵树。

- Phase 3 的正确性基准为每个活动 SMR 每个采样姿态最多 **一次** `BakeMesh`，所有绳、射线、编辑手柄共用同一份缓存。未命中且无已存锚点时跳过。预分配 Mesh 和顶点缓存，局部顶点只转换一次，分别验证统一、非统一及镜像缩放。Unity 的 [BakeMesh 文档](https://docs.unity3d.com/6000.5/Documentation/ScriptReference/SkinnedMeshRenderer.BakeMesh.html) 说明此路径会在 CPU 蒙皮。所谓选择性烘焙是挑选渲染器和采样时机，单次调用仍会处理整份网格。
- 逐姿态自底向上更新 BVH 包围盒，拓扑不变时不重新排序。热区内支持射线最近命中、球与三角最近点、绳段胶囊与三角形最短距离。后者必须覆盖段穿面、端点到面、段对三条边，不能只测两端。命中返回渲染器 ID、规范化三角 ID、重心坐标、世界点、朝外法线、相对速度、分离量及主要骨骼。法线用几何面确定接触方向，平滑法线用于显示。
- 快速移动时用前后端点和运动三角的扫掠包围盒找候选，再用保守推进或时间细分查首次接触。保留上一有效侧，避免越面后最近点将绳推出错误一侧。退化三角形回退到边或邻面，开放接缝不假设网格封闭。瞬移、离屏恢复或换装触发历史作废与重新投影。
- 若 CPU 烘焙是瓶颈，再比较独立低模碰撞皮肤与局部蒙皮 Job。局部路径缓存 bind pose、可变骨权重及必要 BlendShape，按活动叶采样，定期与全量基准核对。GPU 路径先限于显示。[GetVertexBuffer](https://docs.unity3d.com/6000.5/Documentation/ScriptReference/SkinnedMeshRenderer.GetVertexBuffer.html) 需要检查布局、缓冲目标与运动矢量双缓冲。避免当帧 GPU→CPU 同步回读驱动碰撞。

### 5.2 锚点数据与更新

| 数据 | 用途 |
| --- | --- |
| `BodySurfaceAnchor` | 模式 BoneLocal / Triangle / World、角色与表面稳定键、拓扑签名、子网格及三角序号、重心坐标、局部参考法线、法向偏移、骨骼 ID 与骨局部点、最近有效切线及有效版本 |
| `RopeAnchor` | 绳 ID、沿绳静长的材料坐标 `s`、表面锚点、固定或滑动模式、摩擦、进出计数、来源 Author / Wrap / Grab、当前激活状态 |
| `SurfaceHit` | 三角形顶点 ID、点和法线、查询段参数、距表面间隔、表面速度、可选骨骼信息。临时命中不自动等同于长期固定。 |

单骨骼主导的刚性肢段可选 BoneLocal，并周期性用最近面校正。躯干和关节处每步由当前蒙皮顶点恢复 `q = b₀v₀ + b₁v₁ + b₂v₂`，验证权重非负且和为 1。用面朝向和历史法线消除符号跳变，绳心目标为 `q + n(r + ε)`。骨骼只作候选定位。滑动时沿切平面跨邻面重求重心，限定身体区、侧别、最大距离与法线夹角。拓扑签名变化时禁止继续使用旧索引，按区域重投影，失败即停用该锚点并显示修复标记。

### 5.3 分区精度与多层碰撞

`CharacterBodyProfile` 保存骨骼映射、区域尺寸和局部坐标系、碰撞层、精度及默认形变参数。先用骨骼代理加原始蒙皮建立基准，再引入独立简化蒙皮。低精度区可只用代理，忽略区显式排除。Scene View 用颜色标明精度、当前命中层和穿透深度。精简网格与原网格必须各自保存拓扑签名，切换时重新投影并校验侧别。

`RopeCollisionLayer` 区分 Skin、Stockings、Clothing、DynamicCloth 与 Accessory。分段覆盖优先于整绳设置，未指定时读取角色分区默认值。对符合遮罩的表面先找扫掠中的首次有效阻挡，几乎重合时再按层优先级选主接触。保留其他有效碰撞，防止以锁层为由漏掉另一件障碍物。

贴合期间锚点沿同一表面滑动。只有经过允许的接缝、确认分离或原表面失效才切换主层。动态布料先提供运动表面快照，绳不反向施力。拿不到同步顶点时使用已标注的简化碰撞层并显示诊断。

## 6. 预设、跨角色绑定与 Scene View 编辑器

### 6.1 创作数据与运行时数据分离

| 对象 | 需要保存的内容 |
| --- | --- |
| `RopePatternAsset` | ScriptableObject，版本、名称、参考骨架与尺寸、角色区域映射版本、若干 Rope 定义与交叉表。每条绳有不可变 ID、开闭状态、半径、初始静长、分段范围、采样间距、材料参数、引导柔度曲线和材质槽。 |
| `RopeGuidePoint` | 样条控制点及切向手柄、参考区域、局部偏移、归一化路径参数、沿绳材料坐标、软引导权重及可选锚点键。 |
| `RopeSurfaceAnchorData` | 可序列化的绑定模式、骨骼语义键、骨骼局部坐标、分区坐标、同拓扑快速缓存和参考法线。资产不持有场景 Transform 或临时粒子号。 |
| 分段设置 | 以材料区间和稳定 ID 保存固定、软引导、滑动或自由模式，允许覆盖引导强度、摩擦与碰撞层。默认模式在释放后逐步恢复引导，绕行约束保持有效。交叉单独配置。 |
| `RopeCrossingData` | 交叉 ID、A/B 绳与创作段 ID、各自段内参数和材料坐标、参考交点及局部框架、上下次序、间距、柔度、模式、摩擦、允许滑动区间与解锁条件。同一条绳可以提供两条非邻接分支。 |
| `BoundPattern` | 初始化时按平台节点预算和弧长采样，保存目标表面锚点、段静长、材料坐标到粒子对的映射、约束批次。最终网格不写回图案。 |

材料坐标 `s` 表示相对于固定材料原点沿**未拉伸绳**量出的米数。资产另存归一化参数用于首次适配比例。收放绳只在指定端改变活动材料区间。用 `s` 反查当前粒子对和插值权重，避免将抓点、交叉或固定锚按总长同比缩放。重新生成整套图案属于显式重新绑定。

### 6.2 编辑流程与迁移

1. 在 Scene View 选择角色和可交互表面，显示骨骼、代理、表面分区和兼容性检查。点击身体用表面射线创建锚点，拖动手柄编辑路径与偏移，显示实际绳径和弧长。
2. 在两段接近处显示两个分支和法线箭头，由作者选择上下关系。将上层路径沿参考法线预留净间距。透视投影在屏幕上交汇本身不创建约束。
3. 构建器按弧长采样，投影到允许区域，再设置静长和松弛量。验证重复点、断段、错误侧别、初始穿插、引导穿体、相邻段伪交叉和互相矛盾的排序。静长小于固定点间的可行路径时预览所缺长度，拒绝静默拉长。
4. 在独立预览缓冲中播放固定动作并显示残差，支持 Undo/Redo、保存、重载及不同体型对照。首个预设为单路径，第二个包含两条绳和一个明确交叉。测试资产进入 Samples，不写回 `Girl_P`。
5. 同拓扑且签名匹配时复用三角形与重心。异拓扑用相邻 Humanoid 骨对定义纵向比例、绕轴角和相对局部半径。躯干使用骨盆至胸部的轴和肩线消除绕轴歧义。映射到目标后在同侧同区做有向投影，检查距离、法线、路径顺序及交叉余量。缺骨、内外层误选或比例过大时标记需手工校正。无法保证跨任意模型无人工重绑。

### 6.3 创作入口与角色变体

优先在 Unity 中实现表面绘制、样条手柄、吸附、镜像、复制、阵列及交叉编辑。后续将 Blender / Maya 的中心线与用户选定的运行时状态送入同一 `RopePatternBuilder`。导入时统一坐标轴、单位与路径方向。录制转预设只提取路径和候选锚点、交叉，待 TA 校正后保存。实例化预设后照常实时求解。

切换角色时，先依据 `CharacterBodyProfile` 恢复分区路径，再投影、估算初始静长与松弛量、重建交叉并预松弛。显示修改建议和不可行区间，保留原始预设。手动修正写入 `RopePatternVariant`，用基础预设 ID、版本和对象稳定 ID 保存差量。先支持局部覆盖、还原和显式应用到原始预设，再补充版本差异预览和回滚。基础版本删除了被覆盖的锚点或改变分段结构时，保留上次可用版本，标出冲突并允许重绑。

### 6.4 Rope Studio 与编辑器时间轴

独立 Edit Mode 窗口通过预览场景、角色副本和独立的 `RopeWorld` 复用游戏求解器。提供编辑、播放、暂停、单步、重置、AnimationClip 时间轴、参数面板、碰撞与张力热图、性能计数。离开预览时释放自有资源，只有显式保存才更新预设。

- 拖动时间轴时明确标记近似预览。松手后从目标时刻之前最近的有效快照按固定步重放动画和输入。没有可用快照时从初态重算。用从头连续模拟的结果检验恢复误差。
- `RopeSimulationCache` 保存时间与步号、粒子位置和速度、静长与储量、张力、锚点、摩擦、交叉、绳结、压痕历史及输入游标。按角色、拓扑、动画、输入、预设与求解设置版本校验，从受影响的首帧起作废。支持区间烘焙、清除、重算和缓存预览。
- 缓存工具仅编入 Editor。Player 使用实时求解和实时输入，测试回放只复现输入。运行时保留必要的前后帧与子步回滚状态。当前范围不含 Alembic、VAT 或网格动画导出。

## 7. 求解器、绳长与动态缠绕

### 7.1 选择 XPBD 的理由与计算约定

Verlet 描述位置积分，XPBD 描述约束投影，二者处于不同环节。Meta 的位置历史、批处理和绑定设计值得保留。大量混合接触、不同柔度和可观测张力更适合一套统一约束。选择**显式速度状态 → 半隐式预测 → XPBD 投影 → 速度回算**。不再同时运行 Meta 距离迭代、PhysX 弹簧链或另一套积分器。依据 [XPBD 原论文](https://mmacklin.com/xpbd.pdf) 和 [Small Steps](https://mmacklin.com/smallsteps.pdf)，比较固定总开销下子步与迭代的效果，不假设有限迭代完全收敛。

每个子步时长 `h`。预测前应用重力、外力和按秒定义的指数阻尼，保存起始位置。标量约束 `C` 的修正量取决于各粒子的逆质量 `wᵢ`、柔度 `α` 与当前乘子 `λ`。

```text
α̃ = α / h²
Δλ = (−C − α̃ λ) / (Σᵢ wᵢ |∇ᵢC|² + α̃)
Δxᵢ = wᵢ ∇ᵢC Δλ
vᵢ = (xᵢ,final − xᵢ,start) / h
```

每个子步重新初始化乘子，子步内部跨迭代累积。单边约束统一取 `C ≥ 0`，将新乘子限为非负后用实际差值修正。分母接近零时跳过并记录不可解约束。距离取 `C = |xⱼ − xᵢ| − L₀`，轴向拉力代理为 `max(0, −λ长度) / h²`，法向接触力代理为 `λ接触 / h²`。单位长度梯度和米、千克、秒制下使用，跨子步按时间平均，视觉输出另做滤波。该数值用于 TA 调参与比较，不代表实测人体压力。

| 约束 | 实现与冲突处理 |
| --- | --- |
| 距离 | 按静长分配质量和轴向柔度。构建时清除重复点。运行时若遇重合端点，使用上次有效方向或回退子步，保留粒子数量与邻接关系。 |
| 弯曲 | 三点离散弯曲，直段静止角或作者指定曲率。近共线采用稳定曲率形式或次邻距离近似，急折处限幅。视觉捻转不声称能模拟物理扭矩。 |
| 引导 | 求解材料点与移动样条目标间的软约束。抓取中心及邻域随弧长距离增加柔度，释放后按时间平滑恢复。被物体挡住时移除穿入法向分量，绕行段优先遵守已建锚点。 |
| 身体接触 | 绳段最近点与三角形或代理的间距至少为半径加余量。按段内权重分配给两个粒子，身体为运动学目标。每轮投影后复核整段。 |
| 表面摩擦 | 从相对位移中扣除同一重心表面点的运动。保存接触切向历史，静摩擦上限 `μs λn`，超限后按 `μd λn` 滑动，失联或法线突变时重置历史。 |
| 固定、滑动与抓取 | 世界固定、骨骼、三角面锚点均可绑定任意材料点。滑动锚仅约束法向及必要的绕行方向。抓取为有限柔度目标，冲突时允许目标落后指针。 |
| 自碰撞、绳间碰撞 | 同一套段对解算，四个端点共同分担修正，见第 8 节。 |
| 指定交叉 | 在真实段间接触基础上增加有向约束，限制顺序翻转，见第 8 节。 |

每子步预测后生成候选。每轮依次处理端点和抓取、长度和弯曲、软引导、身体及绳间接触、摩擦和交叉，末尾复核非穿透与长度。大修正越出宽相缓存余量必须重查候选。优先保证有效接触和指定次序，随后限制长度误差，再满足指针和引导。约束不可兼得时报告冲突的 ID 与残差，不通过无限增加刚度掩盖错误。

### 7.2 动态锚点状态机

`自由 → 接触候选 → 稳定转折 → 滑动或保持 → 可移除 → 自由`。短暂接触由碰撞处理，无需永久写入路径。

1. **进入。** 对每个受阻绳段查询胶囊与表面，取最近位置、外法线、段参数和绳上的 `s`。连续多个子步受阻、有足够转角且接触位于合理侧时，才升级为动态锚。与邻近且同表面的转折合并，设置每绳上限并暴露溢出指标。
2. **绑定。** 静物保存局部位置，动画表面保存三角重心或稳定骨局部点。按 `s` 插入有序锚表，段内插值约束将修正分配给现有两端粒子。若同段多个锚要求互相矛盾的弯折，记录不可行区间并保留最近有效状态。通过下次初始化时调整节点预算或修改预设解决。运行时不拆分或合并物理段。
3. **保持。** 摩擦小则在相邻表面滑移，摩擦大则保持接触。表面落点和穿过落点的绳材料可独立滑动。两侧可用静长按滑动量守恒转移，不能把临时折点锁成永久打结。绕行时降低该区软引导，避免直接拉回穿过障碍。
4. **退出。** 以相邻有效支点间的有限半径直连路径测试遮挡，同时检查包角已减小、法向负载降低、移除不会破坏指定交叉。连续满足后逐渐释放，使用不同进入和退出阈值与冷却时间。作者固定点与抓取点只由显式命令解除。
5. **失败回退。** 运动过快或投影失效时，先局部重投影，再尝试细分子步，仍失败则保留最近有效状态，标红需重绑的区域。故障期间不得提交已翻转的拓扑。大幅瞬移可按根骨刚体变换搬移整个状态并清空无效速度，再预松弛。

### 7.3 固定节点下的有限收放

**每条绳单独配置。** 默认在初始静长附近有限收放。定义 `MinLength ≤ RestLength ≤ MaxLength`、允许收放的端点、`ReelSpeed`（米/秒）、`Elasticity` 和可选 `AutoTension`。长度上下限相等即固定静长。闭环默认没有卷盘。收放范围由预设给定，弹性上限 3%～5% 仅作首轮实验，两者分别校验。

**初始化。** 依据平台、最大工作长度、碰撞精度和最紧弯曲处选定 `N`，预分配粒子与约束数组。对均匀采样的开放绳，最长状态的平均段长为 `MaxLength / (N − 1)`，闭环分母为 `N`。同时检查最短状态下的局部段长、相邻碰撞排除范围及预设可行性。若同一预算无法兼顾两端，显示不兼容区间，调整收放范围或初始化预算后再验证。

**每步收放。** 将操作者与自动控制请求汇总为一次命令。放出量取正，按速率、储量、长度上下限、可行路径和不可越过的材料点裁剪，返回实际量与截断原因。活动静长与卷盘储量之和守恒。转折增删、引导、LOD 和纯弹性伸长均不改变活动静长。自动张力依靠滤波拉力、死区和速率上限缓慢调节，同一端只有一个控制源。

先在收放端的可用区间内分配静长变化，限制各段最小和最大静长。按新静长更新质量、柔度与材料区间，重新查找抓点、锚点及交叉的段内权重，校验速度与滑移连续性。不得将已锁定材料点卷入端点。可用区间耗尽时停止收放，保留粒子身份与连接关系。

**动作导致绳长不足。** 先消耗松弛量，再经可滑动支点调配余量，然后只从获准端点按限速释放储量。仍有缺口时允许有限弹性伸长。超出范围则限制抓取目标、回退失败步并报告缺少长度及冲突对象。保留 Animator 控制权，禁止静默增加材料或自动解除锁定交叉。

## 8. 多绳、自碰撞与明确的上下顺序

**当前进度**　[双腿多圈预览](RopeLab.md#在-girl_p-上看双腿多圈)默认在两条引导路径上做逐段求解。已接入[空间哈希](../Assets/RopeLab/Runtime/Physics/RopeSegmentPairs.cs)、[逐段约束和扫掠](../Assets/RopeLab/Runtime/Physics/RopeContactStep.cs)、[交叉接口](../Assets/RopeLab/Runtime/Physics/RopeContactWorld.cs)和[测试夹具](../Assets/RopeLab/Tests/EditMode/RopeContactTests.cs)。下面同时列出后续设计目标。当前长段回退为全对照扫描，快速接触采用扫掠法向修正与缩小目标重试。预设交叉使用局部指定轴和单段滑动区间，三叶结只用于数值回放。尚未加入拥挤格二级树、精确剩余时间积分、多段滑动区间创作和绳结资产编辑。

**唯一碰撞世界。** 每个绳段用两个端点和半径表示。把新旧端点组成的扫掠 AABB 按半径与安全边距扩张，插入所有覆盖的空间哈希单元。单元尺寸从典型段长与直径量级开始测。使用规范化的绳 ID、段 ID 对排序去重，去掉同一段和直接相邻段，包括闭环首尾。极短段用静长邻域排除天然重叠，不能排除真正回折段。长段跨格必须全部登记。拥挤格采用二级分桶或局部树。记录最大占用和候选溢出，禁止无声丢对。

**窄相。** 对两段求截断到 [0,1] 的最近参数 `u,v`，得 `a(u), b(v)`。约束 `|a−b| − (rA+rB+δ) ≥ 0`。四端梯度系数为 `1−u, u, −(1−v), −v`，再乘分离法线。按有效逆质量分配，平行段检查端点与内部候选，重合时使用上次有效法线或确定性的局部参考轴。快速靠近时，先以相对位移和直径筛选危险对，执行线段扫掠保守推进。首碰后解算剩余时间。仅扩大 AABB 不能防穿越。

**交叉约束。** 创作时给交叉选择上层和下层。先在指定材料区间找投影最近点，再由身体参考法线或两条切线叉积建立连续有向轴 `n`，符号以前一有效轴校正。作者指定的轴存于角色局部框架，禁止以相机方向判断上下。令 A 在上，求解

```text
Corder = dot(a(u) − b(v), n) − (rA + rB + separationOffset) ≥ 0
```

- 方向在单轮内固定，允许两边沿切向滑动。近乎平行时沿用传输后的历史轴，无有效参考则拒绝该交叉的初始绑定。投影交点离开滑动区间时，锁定型交叉限制局部切向逃逸并报告冲突，可解锁型按作者规则退出。
- 普通段碰撞仍然有效。仅当同一接触对的普通法向与指定轴一致且覆盖相同间距时，将两项合成一个更严格的投影，保留摩擦与邻段检测。禁止整片关闭碰撞。局部多层排序若出现闭环，要求创作者改图案。
- 在预测、强制抓取、收放和迭代修正之后检查有向间距与扫掠轨迹。如果跨过有效侧，回滚该子步、缩小步长并限制目标速度，耗尽重试即报告，不接受翻面。无显式交叉的自由绳只遵守真实接触，不自动制造永久层序。
- **能力边界。** 离散 XPBD 不能证明任意高速动作或任意打结都无穿越。需要严格拓扑保证时，另评估连续碰撞配合可行线搜索或 [IPC](https://ipc-sim.github.io/) 类方法及其成本。当前框架只承诺通过定义好的回放与误差检查。

### 8.1 交叉与绳结模式

| 模式 | 生效范围 |
| --- | --- |
| Free | 自然接触的默认值。只处理碰撞与摩擦，分离后不保留绑定。 |
| Sliding | 预设交叉的默认值。在指定材料区间内允许相对滑动，保持上下顺序，到边界时约束进一步滑移。 |
| Locked | 固定双方的材料位置，整个交叉仍可随绳移动。 |
| Releasable | 满足作者定义的解除条件才移除排序约束，保留真实碰撞。 |

`RopeKnot` 在物理模块内组合局部预设路径、交叉表、摩擦、弯曲及锁定条件。先验证预设绳结在拉动、卸载和主动解锁时的形态变化。需要局部高密度时只在首次构建分配固定预算，运行时通过局部额外迭代提高精度。自由形成绳结的识别与保持留作独立研究。

## 9. 实时交互接口

`RopeInteractionManager` 只接收带时间或步号、指针 ID、绳 ID、材料坐标、目标和可选速率的命令。鼠标和回放是第一批真实适配器，键盘用于切换模式与微调，手柄、XR 和动画驱动只需把输入转换为同一类命令。求解器不引用 Camera、InputAction 或 VR SDK。

- **任意位置抓取。** UI 优先。将屏幕指针转为世界射线，选择未遮挡、最近的有效绳段，保留参数和 `s`。在段内插值点施加软约束，近端可选吸附绳头。锁定指针所有权直至释放。旧示例的服装选择器与绳索不能同时消费同次按压。
- **移动与拉端。** 拖拽保持初始深度或使用宿主给定的世界目标。突变时限制目标速度，反馈目标与实际抓点距离。沿弧长衰减邻域引导。其他锚点、接触和指定交叉继续求解。
- **释放与取消。** 释放后按可调时间渐进恢复引导。持久转折必须通过解缠判据。失焦、对象销毁和取消均清理临时抓取并避免重复脉冲。多输入同时争夺同一材料区间时，先到者持有，冲突返回拒绝原因。

## 10. 身体压痕与绳体渲染

### 10.1 从求解接触到 GPU 压痕

**数据接口。** 只导出通过接触判据的绳段，并裁剪为靠近表面的有效子段。`RopeContactData` 包含角色 / 渲染器 / 身体区 / 绳 / 段稳定 ID、世界空间起止点、物理半径、接触法线、表面落点与重心、轴向张力、法向负载、有效深度、衰减宽度、时间权重。用对齐的 float4 和 uint4 打包，C# 侧验证 stride。每帧按渲染器、区域分组并保留当前与上一帧快照。

**防止悬空绳也压出痕迹。** 张力控制深度上限，法向接触负载与法线朝向决定是否生效。松弛悬垂或隔着身体背面的高张力绳均不应留下压痕。先用接触点所在表面区域与法线筛选，再在蒙皮后的世界坐标求最近点。示意模型如下，所有距离为米。

```text
t  = saturate(dot(P − A, B − A) / max(dot(B − A, B − A), ε²))
d  = length(P − lerp(A, B, t))
w  = 1 − smoothstep(r, r + max(f, ε), d)
hᵢ = Hmax × tensionCurve(T) × loadCurve(Fn) × facing × w
H  = Hmax × (1 − Πᵢ(1 − saturate(hᵢ / Hmax)))
P' = P − normalize(N) × H
```

`Hmax ≤ 0` 时直接旁路。对同一连续绳段簇先取局部最大权重，再对独立接触用上式有界合并，避免细分越多压得越深。只有直接接触当前表面的绳段产生初始压痕，上层绳传递的负载由下层绳的接触反映。按稳定材料区间与表面锚点关联历史，以 `1−exp(−Δt/τ)` 平滑，压入和恢复可用不同时间常数。失联接触在原表面坐标跟随身体、深度逐渐回零，超过寿命才回池，避免历史痕迹停在世界空间。

**多层传递。** 每个材质区域的 `RopeDeformationProfile` 配置 Softness、MaxDepth、Falloff、Transmission、RecoverySpeed、DeformationMask 和 BulgeStrength。沿指定层序向内传递一次，禁止循环和重复计入。不同拓扑按区域、位置、距离和法线匹配，不能复用顶点索引。用层间余量限制外层压入量，必要时减浅压痕。两侧隆起使用独立限幅的衰减带，避开背面、边界和相邻层。

**共享视觉补偿。** 身体、服装和绳体读取同一版本的接触数据。用 `VisualSinkRatio`、`ContactOffset` 与 `MaxVisualSink` 控制绳心偏移，保持截面半径。对相互支撑的绳段按从下到上的次序计算补偿，保持交叉净距。无法兼顾各层时优先保留交叉顺序，回减该处的视觉形变。

**视觉与物理隔离。** Animator、SMR、碰撞基面均保留，位移在骨骼蒙皮之后、投影到裁剪空间之前计算。带非等比缩放时使用世界法线和以米计的向量变换。重新估计局部切面梯度并正交化法线、切线，保留原有细节法线。物理绳心仍基于未压入的身体。若出现可见悬缝，仅在显示层沿接触法线对贴肤段施加同源、限幅的偏移，并复检相邻绳与层序。遇冲突则减小视觉深度，绝不把渲染位移反写蒙皮缓存。

**GPU 路线。** 先在顶点阶段读取按区域裁剪的 StructuredBuffer，SMR 每个材质槽只访问自己的接触范围。顶点过稀时用像素法线补细节，轮廓需求必须换更密的局部网格。接触数增长后比较 GPU 分桶或 Compute 生成顶点位移缓存，按顶点索引与拓扑版本访问。重复 Pass 共享已计算位移。若依赖当前蒙皮缓冲，必须先证明其在首个阴影 Pass 前可用，否则维持顶点路径。低端设备用固定容量的分区向量数组与法线近似，记录截断，不在每帧回读 GPU。

### 10.2 未来 URP 适配的 Pass 对照（暂缓）

以 [URP 17.5 Lit.shader](https://github.com/Unity-Technologies/Graphics/blob/c930feab9f105738328d183bb3c32758d8da0ac3/Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader) 的实际 LightMode、[Pass 标签文档](https://docs.unity.com/en-us/engine/6000.5/manual/materials-and-shaders/shaders/writing-custom-shaders-urp/use-built-in-shader-methods/urp-shaderlab-pass-tags) 和 [自定义运动矢量文档](https://docs.unity3d.com/6000.5/Documentation/Manual/urp/features/motion-vectors-custom-shader.html) 为准。先给样例材质制作共享 HLSL 函数及明确的顶点入口。已有 URP 自定义材质通过公共 Include 或 Shader Graph Custom Function 接入，逐 Pass 核查生成代码。单靠材质属性块不能给未实现位移的 Shader 增加变形。

| Pass | 共享输入与特别处理 | 检查方法 |
| --- | --- | --- |
| UniversalForward | 当前蒙皮位置、压痕位移及修正后的 TBN，保留皮肤基础纹理和光照 | 近景转动灯光，检查轮廓与高光 |
| ShadowCaster | 同一位移，再应用阴影偏置 | 掠射光下比较绳接触与投影 |
| DepthOnly | 相同的位移与裁切策略 | 对照线性深度和颜色轮廓 |
| DepthNormals | 同一位置与修正法线，按宿主渲染路径检查是否还需 DepthNormalsOnly | 查看法线纹理与 SSAO，检查压痕边缘 |
| MotionVectors（启用时） | 当前和上一帧分别使用各自蒙皮位置、模型矩阵、接触历史及非抖动视投影。参考 [URP 的旧顶点处理](https://github.com/Unity-Technologies/Graphics/blob/c930feab9f105738328d183bb3c32758d8da0ac3/Packages/com.unity.render-pipelines.universal/ShaderLibrary/ObjectMotionVectors.hlsl#L35-L90)。首次启用、瞬移、切 LOD 时重置历史。 | 固定镜头只变张力，再固定张力移动骨骼，检查速度方向与重影 |

法线、阴影和深度调试时固定曝光、采样时间和分辨率。必要时对 SMR 的局部包围盒增加可恢复的变形余量。多相机渲染同一物理帧只更新一次历史。原有 HDRP StackLit 不直接用于 URP。保持两个宿主的材质资产独立。

### 10.3 绳体管状网格

`RopeTubeRenderer` 只读中心线、半径、材料坐标与材质区间，使用录制的折线也应能单独测试。对中心线自适应加密，曲率大、锚点及交叉附近优先保留原样本。平滑曲线可能切入角色，越界时限制切线或局部回退折线，禁止为修正外观改变物理节点。

- 参考 [Discrete Elastic Rods 的平行移动标架](https://www.cs.columbia.edu/cg/rods/)。首环用上一帧法向投影初始化，沿切向变化取最小旋转并正交化。几乎平行时沿用，反向时用历史轴或确定性垂轴，合并零长段。闭环累计残留角按弧长分摊，再施加艺术家配置的每米捻度。
- 每个截面按圆周生成顶点、法线、切线与接缝副本。U 沿圆周，V 用材料静长和每米重复数，纹理随材料移动。编织外观从法线贴图、粗糙度与螺旋相位起步，特写再评估多股几何。按材料段划分 submesh，限制槽数与 draw call。
- 显示 LOD 通过环边数、中心线细分、法线细节和阴影距离降级，带切换滞回。渲染拓扑不变时复用索引和顶点容量。渲染重采样不改变物理节点、锚点、半径、交叉和静长。动态网格启用运动矢量时也需提供上一帧对应顶点，渲染拓扑改变时清历史。

## 11. 性能预算、风险和调试方式

**先建立基线。** 以下是初始实验组合，不能据此宣称达到目标帧率。`R` 为绳数，`N` 为每绳节点数。固定相机路径、动画采样点、外力输入、初始几何和随机种子，先跑无绳角色，再逐一开启功能，记录增量。

| 组别 | 建议负载 | 需要回答的问题 |
| --- | --- | --- |
| B0 | 一名角色，0 绳，原动画与样例材质 | 角色、渲染和采样空载成本是多少？ |
| B1 | 1×64，代理 → 精确表面 → 缠绕 | 每帧有多少次烘焙、树更新和有效三角测试？ |
| B2 | 4×128，自碰撞、绳间接触、指定交叉及抓取 | 热格和迭代残差如何增长？同等求解次数时子步还是迭代更有效？ |
| B3 | 8×256，密集交叉、动作切换、压痕与阴影 | 候选峰值、缓存溢出、回退率和帧时间尾部是多少？这是压力测试。 |
| B4 | 16×256，密集交叉与复合动作 | 仅验证容量、失败输入和保护路径，不设常规实时保证。 |

首轮可从固定 1/60 秒、2 子步、每子步 6 轮开始，对照 1×12 和 4×3。`RopeSettings` 暴露初始化节点数、可视半径、碰撞半径、静长、子步、迭代、阻尼、静/动摩擦、弯曲刚度或柔度、引导强度、接触余量、碰撞层与诊断开关。刚度和柔度只保留一个内部值，按物理长度标定。

| 风险 | 监测信号 | 优先处理与备选 |
| --- | --- | --- |
| 蒙皮采样、BVH 更新抢占 CPU | 每 SMR 每姿态烘焙次数、活动叶、Job 等待 | 合并请求，缓存拓扑，局部蒙皮或低模代理加关键区精查 |
| 候选对过多或线程写冲突 | 哈希峰值、唯一对数、每批冲突 | 先用稳定顺序的单线程参考验证。链约束分色。动态接触用无冲突批或分块 Jacobi 累积后归并。Burst Job 不共享可写端点。 |
| 高速运动、紧弯、指针瞬移 | 负间距、翻转、失败步、最大伸长 | 扫掠、细分时间步、限速与回滚。遇不可行约束可退回安全状态并提示。 |
| 网格或接触列表频繁分配 | GC Alloc、原生分配、显存、每帧上传字节 | 预热后复用原生数组、Mesh、接触池和缓冲。容量不足在步界扩容并记录。 |
| 压痕开销随顶点数和 Pass 数相乘 | GPU 分 Pass 时间、每顶点候选数、带宽 | 分区、上限与溢出可视化、共享 Compute 缓存。低档先减细分与非关键阴影。 |
| 跨版本与资产集成 | 缺引用、材质变粉、属性覆盖、丢历史 | 独立样板场景、包版本锁定、材质槽单写入方以及重绑检查。 |

每组预热 10 秒以上，采样至少 60 秒，重复 3 次。记录 Unity / 包版本、硬件、图形后端、分辨率、实际渲染比例、垂直同步、温度状态与是否开发构建。记录主线程、工作线程、渲染线程、GPU 各自的 P50/P95/P99，不能将并行时间简单相加。为 Pose、Bake/Refit、Pairs、Solve、Wrap、Mesh、IndentUpload 设置独立 ProfilerMarker。GC 指标只统计本框架稳态运行路径，排除 Editor 可视化与首次扩容。

基准设备为 Ryzen 7 5800X、RTX 2080、1440p60 HDRP。B2 暂定 CPU 求解 2.0 ms、蒙皮与碰撞 1.5 ms、IK 与协调 0.5 ms，GPU 形变 1.0 ms、绘制 1.5 ms，稳态 0 B/帧。以 Player B0/B1 校准后再测 B2。移动端留到独立 URP 宿主验证。

**诊断视图。** Scene View 与样例 UI 分开切换粒子、段半径、材料坐标、骨骼代理、BVH 叶、表面三角与重心、接触点和法线、入退锚状态、哈希候选、交叉方向、张力与压痕热图。支持暂停、单步、选中某绳、按步号导出失败输入与截屏。默认关闭诊断，关闭时不生成调试网格或逐帧日志。

### 11.1 平台分档与实时 LOD

下表用于初始化不同负载的实验实例。各档均启用自碰撞和交叉保护。表中节点预算在实例创建时确定，镜头远近不会切换节点数。

| 实验档 | 绳数 × 每绳节点 | 子步 × 每步迭代 | 表面精查 / 压痕 | 截面边数 |
| --- | --- | --- | --- | --- |
| Cinematic | 按近景预算 | 实时测定 | 完整 | 按近景测试 |
| Ultra | 8 × 256 压测 | 4 × 8 | 完整活动区域 / 完整 | 24 |
| High | 4 × 128 基准 | 2 × 6 | 局部区域 / 完整 | 12 |
| Medium | 待校准 | 待校准 | 关键区域 | 待校准 |
| Low | 移动端后测 | 待校准 | 关键区域 / 简化 | 6～8 |
| Custom | 预设配置 | 预设配置 | 分区配置 | 自定义 |

先降低绳体细分、阴影和材质成本，再根据实测调整物理。驱动器每步综合距离、交互、运动、接触和预算，设置不同进入与退出阈值。相互作用的绳共享步进时钟，抓取或即将接触时，关联绳组在本步求解前恢复所需精度。

- `Interacting` 与 `Active` 分别用于抓取和正常运动。保留关键表面、扫掠及交叉检查。
- `Settling` 降低已稳定区域的求解开销。`Distant` 优先降低显示精度，再减少非关键区域查询和迭代。修改子步时按新步长计算柔度和负载。
- `Sleeping` 仅在绳、相关骨骼与接触持续稳定时暂停积分。保留碰撞候选、锚点和状态，监听姿态、抓取、收放、相邻绳与障碍物变化。唤醒时检查休眠期间的运动范围，避免穿越。任何档位均不以烘焙动画代替游戏求解。

## 12. 里程碑与验收

每个阶段交付能在 Unity 中直接观察的实时样板、可重复输入、测试和性能记录。未通过验收的能力保留实验开关和失败输入。

| 阶段 | 范围 | 验收重点 |
| --- | --- | --- |
| 0 | 保留旧样板、模块边界、A/B 开关、诊断和 Player 基线 | 重跑旧测试，记录 B0/B1、配置和缺测项。 |
| 1 | 连续路径、有限收放、材料坐标、张力传递 | 七圈与三圈各自守恒，局部拉动影响邻圈，松手后保留摩擦偏移，UV 跟随材料。 |
| 2 | 接触历史、段对摩擦、自碰撞、指定交叉和 CCD | 与全配对比较。检查背侧过渡、平行段、逆向拖拽、高速对穿和回滚。 |
| 3 | 精确表面、多层接触、动态锚点和 IK | 与独立烘焙参考比较，姿态回写后局部复查，离开预览恢复。 |
| 4 | GPU 压痕、截面与材料响应 | 无接触无压痕，分层恢复，颜色、法线、深度、阴影和运动矢量一致。 |
| 5 | 捻股几何、材质、纤维与显示 LOD | 拉伸与反向滑动时无跳相，近中远共享材料坐标。 |
| 6 | Rope Studio 创作、调试和回放 | 编辑可撤销，拖动时间轴可重放，只有显式保存才能写资产。 |
| 7 | 迁移、预设、变体与复杂路径 | 第二种体型重绑，冲突可定位、处理和回滚。 |
| 8 | 性能与整体验收 | 完成 B0～B4，检查休眠、唤醒、重载、资源残留和持续负载。 |
| 9 | 独立 URP 与移动端验证 | 在目标设备对照画质、热稳定与增量开销，保留 HDRP 参照。 |

### 12.1 专用测试场景

[当前场景](../Assets/RopeLab/RopeLab.unity) 使用一名带有 Animator 和 SkinnedMeshRenderer 的测试人偶、一条固定两端的绳、14 个骨骼代理、可切换的全景与近景、独立灯光和调试叠加。后续再增加不同体型、第二条绳、精确表面与专项性能开关。现有构建列表保持不变。

### 12.2 测试矩阵

| ID | 模式 | 输入与观察结果 |
| --- | --- | --- |
| T01 | PlayMode | 固定待机回放 60 秒。锚点无持续漂移，模拟每步仅提交一次，无 NaN。 |
| T02 | PlayMode | 双臂抬起和放下，肩与前臂代理随骨骼移动，不串到另一侧。 |
| T03 | PlayMode | 胸廓相对骨盆扭转。对照三角重心参考点，验证多骨骼落点。 |
| T04 | PlayMode | 弯曲、起身与快速切动作。检查扫掠、侧别和历史重置，没有异常能量峰值。 |
| T05 | EditMode + PlayMode | 固定坡度、相同起点比较低摩擦和高摩擦。低摩擦滑得更远，静止接触不跟世界原点锁死。 |
| T06 | PlayMode | 绕圆柱再绕活动表面，改变拉端和总长。绕行路径连续，材料总长符合收放命令。 |
| T07 | EditMode + PlayMode | 阻挡、临界抖动、移开障碍。动态锚点稳定增删，固定点保留，重复 20 次无数量累积。 |
| T08 | EditMode | 图案序列化往返、异体型重绑、错侧、无效三角与不可能的层序。有效图案重建一致，错误显式定位。 |
| T09 | PlayMode | 中段抓取、拖动端点、收放、目标张力、释放、失焦。只有局部减弱引导，无临时锚残留。 |
| T10 | EditMode + PlayMode | 两绳交叉、三层排序、几乎平行、反向拖拽和相机绕行。检查物理间距、层序、邻域碰撞与回滚报告。 |
| T11 | EditMode + PlayMode | 单绳回折、闭环首尾、跨格长段、零距离和高速对穿。小规模全配对作为宽相正确性对照。 |
| T12 | 图形 PlayMode | 有张力无接触、接触加压、两条绳同区、稀疏网格。深度有界，不穿透背面，比较各 Pass。 |
| T13 | 图形 PlayMode | 保持动作同时卸载、清除接触和切换 LOD。压痕跟随皮肤恢复，无屏幕拖尾或上一角色残影。 |
| T14 | 性能 / Player | 执行 B0～B4 及启用、禁用、重载循环，报告帧时间、GC、峰值内存、容量和错误计数。 |

**测试顺序**　Phase 0～1 运行 T01、T02 的代理版本、T05、T06、T09 的材料与抓放子集及 T14 的 B0/B1。Phase 2 扩展 T05、T10、T11。Phase 3 升级蒙皮与 T03～T07。Phase 4～5 加入 T12、T13。Phase 6～7 加入 T08 和完整 T09。Phase 8～9 在各自宿主完成全量回归。

**建议的初始判定线，需在首次设备基线后评审。** 以局部碰撞半径 `r` 为尺度，绳间用较小半径。预热后记录每个子步原始残差与失败次数，回滚不能从统计中消失。

- 无外力静止夹具中，固定后各段伸长率绝对值的 P95 ≤ 2%。仅增删转折时，静长总和相对误差 ≤ 10⁻⁴。变更长度时核算活动长度加储量。
- 在已规定的普通动作回放中，精确面和非邻接绳对的穿透深度 `max(0, 目标间距 − 实际间距)`，对有效接触样本取 P95 ≤ 0.1r、峰值 ≤ 0.3r。锁定的三角锚扣除目标偏移后，和独立烘焙重心参考点的偏差 P95 ≤ 0.1r。滑动锚按表面间隙验收，不按固定点漂移验收。
- 指定交叉在有效期内零翻转，常规回放零未恢复的穿越、无效数值或静默丢对。压力用例若触发保护，必须可复放并给出失败 ID，不算物理成功。
- 压痕受 `Hmax` 限制，卸载后经过 3 个恢复时间常数，剩余可见深度 ≤ 峰值的 5%。与独立参考帧对照并人工检查亮边、阴影、交叉和过渡。画面差异在固定相机、灯光、动画时间与分辨率下比较。
- 稳态求解及网格更新目标为 0 B/帧托管分配。单份姿态内同一活动 SMR 的完整 BakeMesh ≤ 1 次，审计宿主额外调用并单列。EditMode 补充时间步划分、质量比、端点插值、零长段、重心、空间哈希及约束顺序测试。跨设备以数值容差比较，不要求逐位相同。

### 12.3 本轮评审补充的验收场景

以下检查扩展原有 14 项用例，在对应功能交付时执行。先完成各阶段基础能力，再验证扩展功能。

| 阶段与用例 | 操作 | 通过条件 |
| --- | --- | --- |
| 1～2 · T06、T07、T09 | 记录初始节点 ID 和邻接。重复收放至上下限，在抓取、缠绕、储量耗尽和不可行动画下重试。 | 节点数、身份和连接不变。允许材料通过的支点才滑移，锁定材料点不漂移。每步返回实际收放量。活动静长加储量守恒，不能满足的请求有原因。 |
| 3 · T03～T05 | 对比原始与简化蒙皮，跨分区滑动，叠加不同拓扑衣物，再移除当前接触层。 | 贴合时不意外跳层，失效时重投影或明确报告。分离、换层、重新接触后无过期三角索引。 |
| 7 · T08、T09 | Unity 先验证软引导、两种体型与局部覆盖。随后加入中心线导入、状态转预设及基础版本删除锚点的冲突。 | 三种来源可生成可编辑预设。未覆盖项同步，冲突可定位、回滚与重绑。自由段不被强制拉回。 |
| 6 起 · T08、T09 | 在 Rope Studio 暂停、单步并从第 300 帧回拖至 120 帧，修改某一步的输入后再次回拖。新增交叉与压痕功能时追加对应历史。 | 重放与从头求解在约定误差内一致，旧缓存按影响区间失效。退出预览不改场景或原资产。 |
| 2 · T10、T11 | 分别拖动四种模式的交叉，再对预设绳结执行收放、卸载与解锁。 | 自然交叉能分离。指定交叉按模式滑移、锁定或解除。节点数不变，邻域碰撞仍有效。 |
| 4 · T12、T13 | 叠加服装、皮肤和交叉绳，切换传递、遮罩、隆起与绳体补偿。 | 各层没有明显悬缝、穿插或重复压入。交叉顺序与物理轨迹不受视觉参数影响。 |
| 8 · T14 | 在无编辑器缓存的 Player 上变换距离、进入休眠，再用骨骼运动、另一条绳和抓取分别唤醒。 | 记录各档开销与最差唤醒帧。唤醒后能立即响应，保留材料坐标、静长、交叉和绳结。运行时始终使用同一组物理节点。 |

## 13. 评审与交付范围

独立 HDRP 场景供人偶代理和单绳验证，`Girl_P` 供多圈视觉和交互验证。运行记录和限制见 [RopeLab 使用说明](./RopeLab.md)。精确蒙皮与角色反馈安排在 Phase 3。

独立场景使用测试人偶。原场景 `Girl_P` 可在 [Play 模式](../Assets/RopeLab/GirlLegRopePreview.cs) 分别验证直绳代理接触、单圈压痕和双腿多圈结构。两种预绑模式按实测截面贴合，用临时 BlendShape 观察双层形变和恢复。双腿多圈支持固定排列下的绳股推挤、[中央闭环 XPBD 求解](../Assets/RopeLab/Runtime/Physics/RopeGatherSolver.cs) 和动画间距限制。按 `D` 可观察中央侧剖面。第 10.1 节的通用接触驱动方案仍待实现。完全不穿越、任意骨架无损迁移、真实组织力学和自动识别任意绳结均不作为未经验证的承诺。
