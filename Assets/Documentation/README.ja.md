# Stocking Tears · ストッキングの破れ

[简体中文](README.md) · [English](README.en.md) · 日本語

**Stocking Tears** は、Unity HDRP で制作したストッキングの引っ張りと破れのインタラクティブデモです。マウスで生地をつまんで引くと、伸びた部分の透け感が増し、手を離すと弾むように戻ります。引き続けると伝線が現れ、破れる直前には手とつまんだ箇所が一緒に震え、生地が戻る瞬間に穴が開きます。黒と白のプリセットや 2 つのカメラを切り替え、編み目や伝線、穴の縁を観察できます。

## プロジェクトを開く

Unity `6000.5.9f1` でリポジトリのルートフォルダーを開きます。アセットのインポートが完了したら、`Assets/Scene/Girl_P.unity` を開いて Play Mode に入ります。レンダリングには HDRP を使用しており、`Girl_P` はビルド対象のシーンに含まれています。

| 操作 | 動作 |
| --- | --- |
| ストッキングを左クリックしたままドラッグ | 生地を引っ張ります。ボタンを離すと生地が戻ります。 |
| `1` | つまんでいる箇所を固定、または固定を解除 |
| `2` | 穴や伝線を修復 |
| `VIEW 01` / `VIEW 02` | カメラを切り替え |
| `Black` / `white` | 黒と白の外観プリセットを切り替え |

## 破れが生じる仕組み

軽く引くと生地が伸びます。引っ張り距離がしきい値を超えると、破れまでの計測が始まります。`Girl_P` では、しきい値を超えてから約 0.45 秒で伝線のプレビューが始まり、約 0.62 秒以降にボタンを離すと小さな伝線が残ります。破れる直前には手首とつまんだ箇所が一緒に震え、周囲の生地はつまんだ箇所から離れるほど揺れが弱くなります。計測が 1 秒に達すると生地が解放され、戻る瞬間に穴が開きます。

既存の穴の縁を引くと、穴の拡大や次の段階への切り替えが試行されます。既存の穴から離れた伝線部分を引くと、つまんだ位置に別の大きな穴が開くことがあります。候補のマスクが既存の穴を覆えるか、反対側の脚に影響しないかを確認します。条件を満たせない場合は、現在のマスクを使って穴を広げることがあります。生地が肌から離れた箇所では、その近くの肌の盛り上がりと法線の効果が弱まります。

## テクスチャとシーンでの割り当て

破損用のテクスチャは `Assets/Resources/dong` にあります。用途は `Girl_P` の引っ張り操作コンポーネントでの割り当てによって決まります。旧名の `da_dong` と `da_dong2` は、現在の小穴候補の割り当てに合わせ、それぞれ `StockingHoleSmall_04` と `StockingHoleSmall_05` に変更しました。

| テクスチャ | 用途 |
| --- | --- |
| `StockingHoleSmall_01`–`05` | 小穴の標準マスクと候補 |
| `StockingHoleLarge_01` | 大穴のマスク。旧名は `da_dong3` |
| `StockingHoleLargest` | 最大サイズの穴のマスク。旧名は `large_dong` |
| `StockingRunSmall_01`–`04` | 小さな伝線用。シーンとコードで使用するテクスチャを指定 |
| `StockingRunLarge_01`–`02` | 大きな伝線用。シーンで使用するテクスチャを指定 |
| `StockingRunDetail` | 長く続く伝線の細部 |
| `StockingTearEdgeMask` | `wazi_Tension` の破れの縁用マスク。`Assets/Resources` に配置 |
| `StockingTearMaskRefined` | 予備の破れマスク。`Assets/Resources` に配置 |

穴の内部は Alpha を 1 に近づけ、中間値は縁のなじみや残す繊維に使います。スクリプトから読み取るテクスチャでは Read/Write を有効にします。移動や名称変更の際は、Unity の GUID を維持するために `.meta` ファイルも一緒に移動し、該当する `Resources.Load` のパスを更新します。

## 外観プリセットの保存と共有

1. Play Mode で調整する黒または白のプリセットを選択します。
2. Hierarchy で `Camera View UI` を選択します。`Stocking Camera View Switcher` で破れの外観を調整するか、「选中当前运行时材质」を押して実行中のマテリアルを選び、パラメーターを編集します。
3. `Camera View UI` に戻り、黒は「保存为黑丝」、白は「保存为白丝」を押します。設定は `Assets/Resources/StockingAppearancePresets.json` に書き込まれます。
4. JSON をコミットして Gitea にプッシュします。別の PC では同じコミットを取得し、Play Mode に入り直してプリセットを確認します。テクスチャやシーンの参照も変更した場合は、アセット、`.meta`、シーンの変更も同じコミットに含めます。

## Inspector パラメーターリファレンス

引っ張り操作コンポーネントの値は Edit Mode で調整し、シーンまたは Prefab を保存します。マテリアルと破れの外観は、上記のプリセット保存手順で保存します。

### 破れの外観

| 項目 | 効果 |
| --- | --- |
| 透肉法线强度 | 露出した肌の盛り上がりの陰影の強さ。 |
| 透肉法线边缘宽度 | 法線の変化を計算するサンプリング距離。 |
| 皮肤隆起高度 (mm) | 穴の内側で肌の形状を持ち上げる高さ（mm）。 |
| 洞口内缘加深 / 洞口外缘加深 / 洞口外缘宽度 | 穴の内縁・外縁の暗さと、外縁の影響範囲。 |
| 抽丝边缘加深 / 洞缘柔化 | 伝線の縁の暗さと、穴の縁の陰影を生地色になじませる度合い。 |
| 起裂抽丝透明度 | 伝線プレビューの透け方の倍率。0 で透けの効果を消し、1 で元の強さになります。 |

### 引っ張り操作コンポーネント

| 項目 | 効果 |
| --- | --- |
| Interaction Camera / Enable Mouse Input | マウスの位置から対象を選ぶカメラと、マウス入力の有効化。 |
| Influence Radius / Maximum Pull / Toe Pull Ratio | 生地に影響する半径、引っ張り距離の上限、つま先での上限の比率。 |
| Pinch Tip Radius / Pinch Sharpness / Foot Pinch Gather | つまみ先の丸み、引っ張り形状の鋭さ、足の生地がつまみ位置に寄る度合い。 |
| Return Frequency / Damping Ratio | ドラッグ中に生地が目標に追従する速さと減衰。 |
| Release Frequency / Release Damping Ratio / Enable Stretch Transparency | 解放後に生地が戻る速さと減衰、伸びた箇所の透けを変化させるかどうか。 |
| Leg Follow / Foot Follow Ratio / Leg Response Radius / Maximum Leg Offset | 脚の追従の強さ、足部での追従比率、反応半径、変位の上限。 |
| Leg Return Frequency / Leg Damping Ratio / Leg Release Impulse | 脚が戻る速さと減衰、および解放時の反動。 |
| Leg Renderer | 脚の追従、衝突判定、肌の効果に使うレンダラー。 |
| Save Hand Pose On Exit / Save Release Pose On Exit / Hand Open Duration | Play Mode 終了時につまみ姿勢または解放姿勢を保存し、指を開く時間（秒）を設定。 |

### ストッキングのシェーダー

| 項目 | 効果 |
| --- | --- |
| Weave Normal Map / Weave Normal Strength / Weave Contrast | 織り目の法線マップ、凹凸の強さ、明暗のコントラスト。 |
| Tension Mode / Base Wrinkle Map / Wrinkle Map | 伸長または圧縮への反応を選び、基本のしわと張力によるしわのマップを指定。 |
| Wrinkle Strength / Tension Normal Boost | しわの強さと、張力による法線効果の増幅量。 |
| Pearl Strength / Pearl Grain Scale / Pearl Randomness | パール感の強さ、粒のスケール、ばらつき。 |
| Pearl Specular Strength / Pearl Glint Strength / Pearl Glint Density | パールの反射光の強さ、きらめきの明るさと密度。 |
| Pearl Edge Strength / Pearl Edge Start / Pearl Edge Width Power / Pearl Pull Edge Width | 輪郭のパールの強さ、出始める位置、減衰カーブ、引っ張った縁での幅。 |
| Frost Body Coverage / Frost Foot Coverage / Frost Foot Mask | 本体と足部のマットな被覆量。マスクで足部の範囲を指定。 |
| Frost Clear At Stretch / Frost Matte Smoothness | 伸びたときにマット感が薄れる度合いと、マット部分の滑らかさ。 |
| Frost Boundary Strength / Frost Boundary Width (px) | マットな領域の境界の強さと幅。 |
## 主な実装ファイルと動作確認

| ファイル | 役割 |
| --- | --- |
| [StockingMousePull.cs](../Script/StockingMousePull.cs) | つまみ操作、生地の戻り、伝線プレビュー、穴の拡大、肌への投影データ |
| [StockingLegClearance.cs](../Script/StockingLegClearance.cs) | 引っ張り経路に沿った生地と脚の衝突判定 |
| [StockingTear.hlsl](../ShaderLibrary/StockingTear.hlsl) | 穴の切り抜き、縁、伝線の描画 |
| [StockingSkinPressure.hlsl](../ShaderLibrary/StockingSkinPressure.hlsl) | 肌の盛り上がりと法線 |
| [StockingAppearancePanel.cs](../Script/StockingAppearancePanel.cs) | 実行中の外観調整とプリセットの保存 |

変更後は `Girl_P` で、軽く引いて離す、長く引いて伝線から破れに進む、既存の穴を広げる、伝線上に別の穴を作る、反対側の脚に向けて引く、下側を引いたときの上側の穴の法線を確認します。外観を変更した後は、Play Mode に入り直して黒と白のプリセットを確認します。
