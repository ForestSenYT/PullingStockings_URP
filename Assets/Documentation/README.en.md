# Stocking Tears

[简体中文](README.md) · English · [日本語](README.ja.md)

**Stocking Tears** is an interactive Unity HDRP demo of how hosiery stretches, runs, and tears. Grab and drag the fabric to see it become more sheer under tension and spring back when released. Keep pulling to see a run develop and the hand and fabric tremble together just before a hole opens as the fabric snaps back. Switch between black and white presets and two camera views to see the knit, runs, and torn edges up close.

## Open the project

Open the repository root in Unity `6000.5.9f1`. Once the assets finish importing, open `Assets/Scene/Girl_P.unity` and enter Play Mode. The project uses HDRP, and `Girl_P` is included in the build scene list.

| Control | Action |
| --- | --- |
| Hold the left mouse button and drag the stockings | Stretch the fabric. Release to let it snap back. |
| `1` | Pin or release the current grab point |
| `2` | Repair holes and runs |
| `VIEW 01` / `VIEW 02` | Switch camera views |
| `Black` / `white` | Switch appearance presets |

## How tears form

A light pull stretches the fabric. Tear timing begins once the pull passes the distance threshold. In `Girl_P`, a full tear takes 1 second after that threshold. The run preview begins at about 0.45 seconds. Releasing after about 0.62 seconds can leave a small run. Near the tear, the wrist and grab point shake together, with less movement farther from the grab point. A full tear appears as the fabric releases and snaps back.

Pulling near an existing opening can enlarge it or upgrade it to the next tier. Pulling along a run farther from existing openings can create a separate large hole at the grab point. The system checks whether the new mask preserves the old opening and stays on the same leg. If a candidate fails these checks, the system may enlarge the opening using its existing mask. Skin bulge and normal effects fade locally where the fabric lifts away.

## Textures and scene assignments

Damage textures are in `Assets/Resources/dong`. The pull component in `Girl_P` determines how they are used. The textures formerly named `da_dong` and `da_dong2` are now `StockingHoleSmall_04` and `StockingHoleSmall_05`, matching their current small-hole assignments.

| Texture | Purpose |
| --- | --- |
| `StockingHoleSmall_01`–`05` | Default small-hole mask and variants |
| `StockingHoleLarge_01` | Large-hole mask, formerly `da_dong3` |
| `StockingHoleLargest` | Largest-hole mask, formerly `large_dong` |
| `StockingRunSmall_01`–`04` | Small-run textures selected by scene assignments and code |
| `StockingRunLarge_01`–`02` | Large-run textures selected by scene assignments |
| `StockingRunDetail` | Continuous-run detail |
| `StockingTearEdgeMask` | Tear edge mask for `wazi_Tension`, in `Assets/Resources` |
| `StockingTearMaskRefined` | Fallback tear mask in `Assets/Resources` |

Use Alpha values close to 1 in the opening and reserve intermediate values for edge transitions and strands. Enable Read/Write on textures sampled by scripts. Move each `.meta` file with its texture to preserve the Unity GUID, and update any affected `Resources.Load` paths.

## Save and share appearance presets

1. In Play Mode, switch to the black or white preset you want to edit.
2. Select `Camera View UI` in the Hierarchy. Adjust tear appearance in `Stocking Camera View Switcher`, or click 「选中当前运行时材质」 to select the active runtime material and edit its properties.
3. Return to `Camera View UI` and click 「保存为黑丝」 for black or 「保存为白丝」 for white. This writes `Assets/Resources/StockingAppearancePresets.json`.
4. Commit and push the JSON to Gitea. On another machine, pull the same commit, re-enter Play Mode, and check the preset. Include assets, `.meta` files, and scene changes if you also changed textures or scene references.

## Inspector parameter reference

Edit pull component values in Edit Mode and save the scene or Prefab. Use the appearance preset workflow above to save material and tear appearance settings.

### Tear appearance

| Parameter | Effect |
| --- | --- |
| 透肉法线强度 | Strength of the bulge shading on exposed skin. |
| 透肉法线边缘宽度 | Sampling distance for the normal transition. |
| 皮肤隆起高度 (mm) | Geometric lift of skin inside a hole, in millimeters. |
| 洞口内缘加深 / 洞口外缘加深 / 洞口外缘宽度 | Darkening on each side of the rim and the span of the outer rim. |
| 抽丝边缘加深 / 洞缘柔化 | Run-edge darkening and how strongly rim shading blends back toward the fabric color. |
| 起裂抽丝透明度 | Sheerness multiplier for the initial run preview. 0 hides the sheerness effect and 1 uses the original amount. |

### Pull component

| Parameter | Effect |
| --- | --- |
| Interaction Camera / Enable Mouse Input | Camera for pointer picking and whether the component reads the mouse. |
| Influence Radius / Maximum Pull / Toe Pull Ratio | Fabric influence radius, pull distance limit, and the relative limit at the toes. |
| Pinch Tip Radius / Pinch Sharpness / Foot Pinch Gather | Pinch-tip roundness, pull-profile sharpness, and how much foot fabric gathers toward the pinch. |
| Return Frequency / Damping Ratio | Fabric response speed and damping while dragging. |
| Release Frequency / Release Damping Ratio / Enable Stretch Transparency | Rebound speed and damping after release, and whether stretching changes sheerness. |
| Leg Follow / Foot Follow Ratio / Leg Response Radius / Maximum Leg Offset | Leg follow strength, relative foot response, response radius, and maximum offset. |
| Leg Return Frequency / Leg Damping Ratio / Leg Release Impulse | Leg rebound speed, damping, and release impulse. |
| Leg Renderer | Leg renderer used for response, collision, and skin effects. |
| Save Hand Pose On Exit / Save Release Pose On Exit / Hand Open Duration | Save the pinch or release pose on Play Mode exit, and set the finger-opening duration in seconds. |

### Stocking shader

| Parameter | Effect |
| --- | --- |
| Weave Normal Map / Weave Normal Strength / Weave Contrast | Weave normal map, relief strength, and weave contrast. |
| Tension Mode / Base Wrinkle Map / Wrinkle Map | Select stretch or compression response and assign the base and tension wrinkle maps. |
| Wrinkle Strength / Tension Normal Boost | Wrinkle strength and the extra normal response under tension. |
| Pearl Strength / Pearl Grain Scale / Pearl Randomness | Pearlescence strength, grain scale, and randomness. |
| Pearl Specular Strength / Pearl Glint Strength / Pearl Glint Density | Pearl specular strength, glint brightness, and glint density. |
| Pearl Edge Strength / Pearl Edge Start / Pearl Edge Width Power / Pearl Pull Edge Width | Rim pearl strength, onset, falloff curve, and pearl width along the stretched edge. |
| Frost Body Coverage / Frost Foot Coverage / Frost Foot Mask | Body and foot frost coverage, with a mask identifying the foot region. |
| Frost Clear At Stretch / Frost Matte Smoothness | How much frost clears under stretch and the smoothness of the frosted finish. |
| Frost Boundary Strength / Frost Boundary Width (px) | Strength and width of the frost boundary transition. |
## Code and verification

| File | Responsibility |
| --- | --- |
| [StockingMousePull.cs](../Script/StockingMousePull.cs) | Grab, rebound, run preview, tear upgrades, and skin projection data |
| [StockingLegClearance.cs](../Script/StockingLegClearance.cs) | Collision along the fabric's pull path |
| [StockingTear.hlsl](../ShaderLibrary/StockingTear.hlsl) | Fabric cutout, tear edges, and runs |
| [StockingSkinPressure.hlsl](../ShaderLibrary/StockingSkinPressure.hlsl) | Skin bulge and normals |
| [StockingAppearancePanel.cs](../Script/StockingAppearancePanel.cs) | Runtime appearance controls and preset saving |

In `Girl_P`, check light pulls, a sustained pull through preview and tear, enlargement of an existing hole, a new opening along a run, pulling toward the opposite leg, and the appearance of upper tears when pulling below them. After changing appearance settings, re-enter Play Mode and check that both presets reload correctly.
