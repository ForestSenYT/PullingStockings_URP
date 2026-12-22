# Stocking Tears · 丝袜破洞

简体中文 · [English](README.en.md) · [日本語](README.ja.md)

**Stocking Tears** 是一个用 Unity HDRP 制作的丝袜拉拽与破洞交互演示。用鼠标捏住并拖动织物，受力区域会拉薄、变得更透，松手后回弹。持续拉拽会先出现抽丝，临近撕裂时手和抓点会一起抖动，布料回弹的瞬间形成破洞。可以切换黑丝、白丝和两种镜头，观察编织纹理、抽丝和洞缘的变化。

## 打开工程

使用 Unity `6000.5.9f1` 打开仓库根目录，等待资源导入，再打开 `Assets/Scene/Girl_P.unity` 并进入 Play Mode。工程使用 HDRP，`Girl_P` 已加入构建场景列表。

| 操作 | 效果 |
| --- | --- |
| 左键按住丝袜并拖动 | 拉伸布料，松手后回弹 |
| `1` | 固定或松开当前抓点 |
| `2` | 还原破洞和抽丝 |
| `VIEW 01` / `VIEW 02` | 切换镜头 |
| `Black` / `white` | 切换黑丝和白丝预设 |

## 拉拽如何形成破洞

轻拉先表现布料变形。超过撕裂距离门槛后开始计时。`Girl_P` 的完整撕裂计时为 1 秒，约 0.45 秒时开始显示抽丝预览，约 0.62 秒后主动松手可以留下小抽丝。接近撕裂时，手腕抖动带动抓点，周围布料随抓点距离逐渐减弱。达到完整撕裂条件时，破洞在释放回弹时出现。

洞口附近再撕会尝试升级旧洞。在离旧洞较远的抽丝段拉拽时，会尝试在抓点开一个独立大洞。升级候选会检查旧洞覆盖和跨腿风险，失败时可能保留旧贴图并扩大洞口。皮肤隆起和法线在布料离肤的位置附近局部衰减。

## 贴图与场景绑定

破损贴图位于 `Assets/Resources/dong`。贴图用途以 `Girl_P` 的拉拽组件绑定为准。`StockingHoleSmall_04` 和 `StockingHoleSmall_05` 原名为 `da_dong` 和 `da_dong2`，当前配置把它们放在小洞候选里。

| 贴图 | 用途 |
| --- | --- |
| `StockingHoleSmall_01`–`05` | 小洞默认贴图及候选 |
| `StockingHoleLarge_01` | 大洞，原名 `da_dong3` |
| `StockingHoleLargest` | 最大洞，原名 `large_dong` |
| `StockingRunSmall_01`–`04` | 小抽丝贴图组，实际使用由场景绑定和代码决定 |
| `StockingRunLarge_01`–`02` | 大抽丝贴图组，实际使用由场景绑定决定 |
| `StockingRunDetail` | 连续抽丝细节 |
| `StockingTearEdgeMask` | `wazi_Tension` 的破洞边缘遮罩，位于 `Assets/Resources` |
| `StockingTearMaskRefined` | 备用破洞遮罩，位于 `Assets/Resources` |

修改洞口贴图时，Alpha 接近 1 的区域用于裁切洞芯，灰阶适合断丝和过渡。需要由脚本采样的贴图应启用 Read/Write。移动或重命名时，把 `.meta` 一起移动以保留 GUID，并同步检查脚本中的 `Resources.Load` 路径。

## 保存并同步材质外观

1. 在 Play Mode 切换到要调整的黑丝或白丝。
2. 选中 Hierarchy 的 `Camera View UI`。在 `Stocking Camera View Switcher` 中调整破洞外观，或点击「选中当前运行时材质」调整材质参数。
3. 返回 `Camera View UI`，点击对应的「保存为黑丝」或「保存为白丝」。预设写入 `Assets/Resources/StockingAppearancePresets.json`。
4. 将 JSON 提交并推送到 Gitea。其他电脑拉取相同提交后重新进入 Play Mode，再切换相应预设检查效果。如果同时替换了贴图或改了场景引用，一并提交资源、`.meta` 和场景变更。

## Inspector 参数参考

拉拽组件参数在编辑模式调整后保存到场景或 Prefab。材质与破洞外观参数使用前面的黑白丝预设保存流程。

### 破洞外观

| 参数 | 作用 |
| --- | --- |
| 透肉法线强度 | 洞内皮肤的隆起光影强度。 |
| 透肉法线边缘宽度 | 调节法线变化的取样距离。 |
| 皮肤隆起高度 (mm) | 洞内皮肤的几何位移高度。 |
| 洞口内缘加深 / 洞口外缘加深 / 洞口外缘宽度 | 分别控制内外缘的暗化程度和外缘影响范围。 |
| 抽丝边缘加深 / 洞缘柔化 | 调节抽丝边缘暗化，以及洞缘色调向原布色过渡的程度。 |
| 起裂抽丝透明度 | 起裂预览的透肤倍率。0 隐藏预览透肤，1 为原效果。 |

### 拉拽组件

| 参数 | 作用 |
| --- | --- |
| Interaction Camera / Enable Mouse Input | 指定鼠标拾取相机，控制组件是否读取鼠标。 |
| Influence Radius / Maximum Pull / Toe Pull Ratio | 布料受影响半径、拉伸距离上限、脚尖拉伸上限的比例。 |
| Pinch Tip Radius / Pinch Sharpness / Foot Pinch Gather | 抓点圆钝程度、拉伸轮廓的锐度、脚部布料向抓点聚拢的程度。 |
| Return Frequency / Damping Ratio | 拖动时布料跟随目标的速度和阻尼。 |
| Release Frequency / Release Damping Ratio / Enable Stretch Transparency | 松手后的回弹速度与阻尼，以及拉伸时是否启用透肤变化。 |
| Leg Follow / Foot Follow Ratio / Leg Response Radius / Maximum Leg Offset | 腿部跟随强度、脚部跟随比例、响应范围和位移上限。 |
| Leg Return Frequency / Leg Damping Ratio / Leg Release Impulse | 腿部回弹速度、阻尼和松手时施加的冲量。 |
| Leg Renderer | 用于腿部响应、碰撞和皮肤破损效果的腿部渲染器。 |
| Save Hand Pose On Exit / Save Release Pose On Exit / Hand Open Duration | 退出 Play Mode 时保存捏合或松手姿势，以及松手时张开手指的时长（秒）。 |

### 丝袜 Shader

| 参数 | 作用 |
| --- | --- |
| Weave Normal Map / Weave Normal Strength / Weave Contrast | 编织法线贴图、纹理起伏强度和织纹明暗对比。 |
| Tension Mode / Base Wrinkle Map / Wrinkle Map | 选择张力响应模式（拉伸或压缩），指定基础褶皱和张力褶皱使用的贴图。 |
| Wrinkle Strength / Tension Normal Boost | 分别调节褶皱强度和张力对法线的增强量。 |
| Pearl Strength / Pearl Grain Scale / Pearl Randomness | 珠光强度、颗粒尺度和随机变化量。 |
| Pearl Specular Strength / Pearl Glint Strength / Pearl Glint Density | 珠光高光强度、闪点亮度和分布密度。 |
| Pearl Edge Strength / Pearl Edge Start / Pearl Edge Width Power / Pearl Pull Edge Width | 轮廓珠光强度、开始出现的位置、边缘过渡曲线和拉伸轮廓的珠光宽度。 |
| Frost Body Coverage / Frost Foot Coverage / Frost Foot Mask | 分别调节主体和足部的雾面覆盖，遮罩用于识别足部区域。 |
| Frost Clear At Stretch / Frost Matte Smoothness | 调节拉伸时雾面消退的程度，以及雾面区高光的平滑度。 |
| Frost Boundary Strength / Frost Boundary Width (px) | 雾面过渡边界的强度和宽度。 |
## 维护入口

| 文件 | 职责 |
| --- | --- |
| [StockingMousePull.cs](../Script/StockingMousePull.cs) | 抓取、回弹、抽丝预览、破洞升级及皮肤投影数据 |
| [StockingLegClearance.cs](../Script/StockingLegClearance.cs) | 布料拉拽路径与腿面碰撞 |
| [StockingTear.hlsl](../ShaderLibrary/StockingTear.hlsl) | 袜面裁切、洞边和抽丝渲染 |
| [StockingSkinPressure.hlsl](../ShaderLibrary/StockingSkinPressure.hlsl) | 皮肤隆起与法线 |
| [StockingAppearancePanel.cs](../Script/StockingAppearancePanel.cs) | 黑白丝运行时外观调节和预设保存 |

改动后在 `Girl_P` 检查轻拉松手、长拉起裂和回弹开洞、旧洞边缘升级、沿抽丝另开洞、横拉到另一条腿，以及拉下方时上方旧洞的法线表现。材质改动还应重新进入 Play Mode 检查黑白丝预设读回效果。
