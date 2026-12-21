# 丝袜交互

## 使用

1. 在编辑模式选中丝袜对象，执行 **Tools → 丝袜交互 → 配置选中对象**。
2. 调整参数并保存场景或 Prefab。丝袜与身体网格需开启 Read/Write。
3. 进入 Play，在 Game 窗口按住丝袜拖动，松手回弹。运行时调参仅用于预览。

Girl_P 左下角的 VIEW 01 / VIEW 02 用于切换视角；切换时释放抓取。

角色动画：随机播放 01/02/03/05（呼吸权重较高，不连续重复）；抓取时播放 04 看脚，松手后延迟 0.8 秒回到待机。默认启用 Plant Feet，以 Humanoid IK 固定双脚，避免待机滑步。可在 GirlStockingAnimation 中调整过渡时间与权重。

## 常用交互参数

动画过渡：Idle Blend Duration 默认 0.65 秒，在待机动作结束前开始混合；Blend Duration 默认 0.3 秒，用于拉扯触发看脚。松手后先回到呼吸待机。

选中 Pantyhose，在 StockingMousePull 中调整：

| 参数 | 用途 |
| --- | --- |
| Maximum Pull | 腿部最大拉距，默认 0.16 m |
| Influence Radius | 拉拽影响范围，默认 0.16 m |
| Toe Pull Ratio | 脚趾拉距比例，默认 30%（约 4.8 cm） |
| Pinch Tip Radius / Pinch Sharpness | 捏点圆角与集中程度 |
| Foot Pinch Gather | 脚部尖端收拢，默认 0.85 |
| Leg Follow / Foot Follow Ratio | 腿部跟随与脚部响应比例；设为 0 关闭对应响应 |
| Return / Release Frequency、Damping Ratio | 拖动跟随和松手回弹的速度、阻尼 |

StockingMagicaCollisionBridge 的 Skirts 指定裙子 MagicaCloth；留空时尝试自动查找。

## 材质调整

wazi_Tension 参数分为六组：基础表面、透明度与阴影、织物法线、张力与褶皱、珠光与闪点、雾面与透肤。

- 透明度：Base Opacity；光滑度：Silk Smoothness。
- 珠光：Pearl Strength、Glint Strength / Density；拉开轮廓带宽：Pearl Pull Edge Width。
- 珠光保留原来的艺术闪点，并随方向光、点光和聚光灯的强度、距离及光锥衰减；全部关闭时闪点归零。此亮度控制不采样阴影，底层织物仍受 HDRP 环境光与雾影响。
- 雾面：Frost Body / Foot Coverage；Frost Clear At Stretch 控制拉伸后的透肤变化。

## 注意

- 脚趾限制和脚部遮罩针对 Girl_P；更换模型或 UV 后需重新适配。
- 裙子接触采用代理碰撞，极端姿势仍可能穿透。
- SSR 已配置 Before Refraction；透明拉开部分仍可能出现反射错位。拉拽珠光轮廓以交互相机为准。

详细记录：[实现与历史基准](../../PerformanceAudit/2026-11-05/StockingImplementationNotes.md) · [参数清理清单](../../PerformanceAudit/2026-11-05/ShaderParameterCleanup.md)
