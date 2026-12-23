# 麻绳近景着色调研 · HDRP

2026-12-23 · [Unity 6000.5.9f1](../ProjectSettings/ProjectVersion.txt) · [HDRP 17.5.0](../Packages/manifest.json) · 下文记录初始调研和备选方案。[实机对照](./RopeShadingLab.html)和[当前预览说明](./RopeLab.md)已更新。

**建议先让股沟在转灯时有明暗变化，再用侧逆光判断轮廓需要多少几何。** 中景在现有圆管上做股沟法线和沿纤维的高光。近景先试向内开槽的旋转截面，极近处看得见股间缝隙时再拆成独立螺旋股。毛羽放在最后。长期目标见[绳索设计 Q16～24](./RopeDesign.md)。

打开[直绳交互示意](./RopeShadingLab.html)，先扫过正负光照角度，再改槽深和捻距，最后拉动滑移。三行分别演示颜色、股级着色和起伏截面。示意使用独立的简化光照，无法验证 HDRP 画质或性能。

## 已有研究能复现什么

| 原始资料 | 已验证的方法 | 在样板里值得借用的部分 |
| --- | --- | --- |
| Wu 与 Yuksel · [实时纤维渲染](https://kuiwuchn.github.io/rtfr.html) · [论文 §3～4](https://www.cemyuksel.com/research/papers/real-time_cloth_rendering_with_fiber-level_detail_tvcg2017.pdf) | 由纱线控制点生成螺旋股，股芯合并表示，外围保留独立纤维。按纤维投影宽度减少数量和曲线细分。 | 用同一条求解中心线生成多股显示几何。先减股内细节，后减外沿毛羽。拉远时也测中距离，论文的最慢镜头出现在此处。 |
| Montazeri 等 · [股级外观模型](https://projects.shuangz.com/practical_cloth-sa20/) · [论文中的贴图生成](https://shuangz.com/projects/practical_cloth-sa20/practical_cloth-sa20-ld.pdf) | 保留股表面，烘焙可见纤维的法线、切线和遮蔽，验证反射与透射。 | 分开控制股沟明暗和纤维高光方向。HDRP Lit 可先近似反射，原论文的透射和散射效果要另做验证。 |
| Huang 等 · [SIGGRAPH 2025 项目](https://kuiwuchn.github.io/rtstitch) · [论文第 5～6 页](https://dcjmj.github.io/uploads/rtstitch.pdf#page=5) | 用朝向相机的条带承载周期性法线和切线，毛羽另烘焙，每个周期从三种毛羽纹理中选一种。 | 借用周期烘焙与变体，保留圆管处理绕拍和横绳与中圈交叠。项目页整衣示例的 RTX 3090 渲染时间 23.6 ms 只对应其演示条件。 |

### 可复用的数据与代码

- [Zhao 等的 CT 拟合论文，表 1、表 2 和算法 1](https://www.cs.cornell.edu/~kb/publications/SIG16ProceduralYarn.pdf)给出股数、捻距、截面、环状毛羽和外伸毛羽的参数与生成方法。可用三股 Cotton 1 检查生成器。麻绳的股数、捻向、捻距和每厘米毛羽数仍要从目标实物标尺照量取。
- [Yuksel 的 BCC / OBJ 曲线与使用条款](https://www.cemyuksel.com/research/yarnmodels/)和[读取示例](https://www.cemyuksel.com/cyCodeBase/soln/using_bcc_files.html)可用于独立曲线压力测试。作者注明供个人或研究使用，公开结果需注明出处。样板优先用自己的中心线。
- [宾大独立复现项目，MIT](https://github.com/anthonymansur/yarn-rendering)可对照 [GLSL 股与纤维生成](https://github.com/anthonymansur/yarn-rendering/blob/main/fiber_tess_eval.glsl)。其[片元着色器](https://github.com/anthonymansur/yarn-rendering/blob/main/fiber_fragment.glsl)仍把 alpha 覆写为 1，漫反射有待修项。用它核对几何即可。

## 对接样板的建议

[ADR 0001](../docs/adr/0001-continuous-rope-material.md)规定横绳七圈、中圈三圈各自连续计长。双腿样板将两根绳的贴图重复长度设为 36 mm，复制材质后着色。[LegRopeLoop](../Assets/RopeLab/Demo/LegRopeLoop.cs#L116-L125) · [Marigold 材质](../Assets/RopeLab/Stage/Marigold.mat) · [64 × 128 的 Twill 底色图](../Assets/RopeLab/Stage/Twill.asset#L15-L20)

1. **统一捻距。** [连续路径](../Assets/RopeLab/Demo/ContinuousWrapPath.cs#L140)把材料米数和转角交给[圆管网格](../Assets/RopeLab/Runtime/Presentation/RopeTubeRenderer.cs#L54-L85)。取 `u = UV0.x = j / sides − twist / (2π)`，`s = UV0.y × repeatLength`。设股数为 N，单股绕绳一周的静长为 P 米，捻向 h 取 ±1。建议用 `cos(2π × N × (u − h × s / P))` 找股峰。固定方位每隔 P/N 米遇到一条股峰。36 mm 仅是现有贴图重复长度，P 单独标定。沿绳连续取 s，换圈时不清零。
2. **先试圆管。** 现有网格写法线，尚未写入切线。按 [Unity 网格切线约定](https://docs.unity.com/en-us/engine/6000.5/script-reference/unityengine/mesh/tangents)沿圆周 +U 输出单位切线，用 w 保证副切线朝 +V。用股峰高度的斜率生成股沟法线，细纤维另烘焙方向和粗糙度。在 [HDRP 17.5 Lit Shader Graph](https://docs.unity3d.com/Packages/com.unity.render-pipelines.high-definition@17.5/manual/lit-master-stack-reference.html) 选 Anisotropy，把纤维方向投影到扰动后的切平面并归一化，送入片元 Tangent。用移动窄光源检查正负方向。[Unity 节点源码](https://github.com/Unity-Technologies/Graphics/blob/master/Packages/com.unity.render-pipelines.high-definition/Editor/Material/Lit/ShaderGraph/HDLitSubTarget.cs)
3. **再试轮廓。** 第一版可假设三股。沿已有截面基底，将第 k 股中心偏移到角度 `twist + 2π × (h × s / P + k / N)`。此处从几何基底起算，前一步的 u 已扣除 twist，两者各计一次。股心偏移量与股半径之和先限制在碰撞半径内。只细分显示曲线，检查急弯内侧自交，切到真股时淡出重复的股沟法线。
4. **最后补毛羽。** 用绳 ID、股号、材料区间和固定种子决定毛羽根部。只在近景为突出轮廓的长毛羽生成短曲线。拉远时按投影宽度逐步减量，给切换加滞回，最后退回简管。切档保持股峰、色调和平均高光亮度连续。

## 第一版怎样控制风险

**用同一个周期做三种显示。** 下面是项目试验用的相位函数，可放进 [Shader Graph Custom Function](https://docs.unity3d.com/Packages/com.unity.shadergraph@17.5/manual/Custom-Function-Node.html)。参数长度单位统一为米，股数取正整数。顶点和片元阶段都可计算相位，屏幕导数只在片元使用。

```hlsl
void RopePhase_float(float2 UV, float RepeatLength, float Pitch,
                     float Plies, float Hand, out float Cycles, out float Groove)
{
    float s = UV.y * RepeatLength;
    Cycles = Plies * (UV.x - Hand * s / max(1e-5, Pitch));
    float valley = 0.5 - 0.5 * cos(6.2831853 * Cycles);
    Groove = valley * valley * valley;
}
```

- **B · 先做光照。** 用高度对圆周和轴向实际距离的斜率生成法线。方向性高光沿局部螺旋变化。股内细丝用独立的可平铺方向纹理，避免把受光面画到底色里。拉远时，对连续的 `Cycles` 求 [fwidth](https://learn.microsoft.com/en-us/windows/win32/direct3dhlsl/dx-graphics-hlsl-fwidth)，在一个像素覆盖接近半个周期前开始衰减高频法线，并观察高光闪烁。不要先将相位截断到 0～1。
- **C · 只改显示截面。** 取 `r = R × (1 − depth × Groove)`，其中 R 是原碰撞半径。三股、34 mm 完整捻距、16% 槽深是示意起点。进一步限制槽深，检查交叠处有没有因内缩而悬空。真实网格要按起伏表面更新法线和切线，避免同一股沟在顶点和片元上重复加深。长直段按捻距补显示采样，急弯另查截面翻转。
- **代价先算量级。** 当前[两条路径共 1,800 段](./RopeDesign.md)，[默认每截面 12 边](../Assets/RopeLab/Runtime/Presentation/RopeTubeRenderer.cs)。在轴向采样不变、没有端盖时，圆管为 43,200 个三角形，单管改 18 边为 64,800 个，拆三股且每股 8 边为 86,400 个。额外轴向细分、毛羽和阴影开销另计。保留一套物理中心线。
- **材质选择。** 优先 [HDRP Lit / Anisotropy](https://docs.unity3d.com/Packages/com.unity.render-pipelines.high-definition@17.5/manual/lit-master-stack-reference.html)。可拿 [Fabric 的 Cotton Wool 与 Silk](https://docs.unity3d.com/Packages/com.unity.render-pipelines.high-definition@17.5/manual/fabric-master-stack-reference.html) 做漫反射柔和度和高光方向的对照。只把相位、槽形和方向计算留在共享 HLSL，便于日后在 URP 重新实现光照。保留当前按 T 切换应变热图的独立材质。

## 怎么判断值得保留

沿用[双腿样板操作](./RopeLab.md)和[原有基线](./RopeBaseline.md)。固定机位、曝光和输入，逐项对照原材质、圆管着色、真实螺旋股、补毛羽四版。下列是建议的验证项。

| 操作 | 观察与取舍 |
| --- | --- |
| 固定镜头转灯，再用逆光绕拍 | 股沟明暗应随光变化。侧影仍像光滑圆管时优先加股几何。只剩边缘太整齐时再补毛羽。 |
| Shift 拖动材料，按 G 拉伸，按 D 看截面 | 股峰和毛羽一起滑过支点，背侧换圈不断纹，交叠处不漂浮。区分外观穿插和物理中心线穿透。 |
| 连续推拉镜头并停在切档附近 | 检查闪烁、跳色和拖影。分档记录 CPU 建网、GPU 着色与阴影耗时、三角形数及毛羽过绘。若毛羽成本高且轮廓收益小，保留烘焙版本。 |
