# BoneLock（骨骼锁定）v0.5.1

锁定女仆的指定骨骼节点：被锁定的骨骼保持「采样时」的局部旋转（可选同时锁定位置），其余骨骼继续跟随动作，
子骨骼照常随父骨骼移动（相对父骨骼的关系不变）。

适用于摄影模式、夜伽模式等所有有女仆在场的场景。

## 安装

把 `COM3D2.BoneLock.dll` 放到 `BepInEx\plugins\`。重启游戏生效。

日志应出现：`骨骼锁定 v0.5.1 已加载，快捷键: F6`

## 使用

按 **F6** 呼出/关闭窗口（可在窗口内改键）。

### 骨骼锁定页

- 顶部「刷新」重新扫描在场女仆
- 女仆列表：选中要操作的女仆
- 「身体 / 右手手指 / 左手手指 / 右脚趾 / 左脚趾」分页，与游戏摄影模式的编辑节点分组一致
- 每个节点前复选框：**勾选即锁定**（采样当前局部旋转）
- 节点行右侧「◎」：在 3D 视图里选中该节点并显示旋转圆环
- 「全部解锁」「重新采样已锁定」

### 3D 骨骼节点手柄

勾选面板里的「显示 3D 骨骼节点」后：

- 当前分页的每个节点会在其骨骼位置显示一个**带深色描边的彩色方块**：
  青色=未锁，亮绿=已锁，亮黄=当前选中
- **左键点击方块**选中节点
- 顶部「旋转（圆环）/ 移动（IK）/ 移动+旋转」切换模式：

  **旋转（圆环）**：选中后出现三个彩色圆环 X 红 / Y 绿 / Z 蓝（世界轴），
  拖动圆环旋转该骨骼，`Ctrl` 15° 吸附。

  **移动（IK）**：左键直接拖动节点。手 / 脚 / 手指 / 脚趾会被解析为两节父链，
  用双骨 IK 让末端到达鼠标目标；整条肢体跟着转，骨骼长度不变，够不到会伸直停住。
  求解后上臂 / 前臂 / 手（或对应链）的旋转会一起锁定。

  **移动+旋转**：拖节点 = 移动（IK）；拖彩色圆环 = 旋转。

### 预设页

- 「暂停动作 / 继续动作」：暂停/继续当前选中女仆的动作（`AnimationState.speed = 0 / 1`）
- 输入名字 → 「保存当前锁定」：把当前女仆所有已锁定节点（旋转、位置、锁标志）保存成预设
- 预设列表：每项带「载入」「删除」；载入是完整替换（先清空当前锁定，再套用预设）
- 同名保存会覆盖旧预设

### 典型流程（摄影模式）

1. 用游戏自带的姿势编辑把手臂摆到想要的位置
2. F6 → 选女仆 → 「身体」页 → 勾选「右上臂」「右前臂（肘）」
3. 播放动作，观察手臂是否保持

### 典型流程（夜伽模式）

1. F6 打开面板，选女仆
2. 在「身体」页点「◎ 右上臂」，用圆环或 IK 把手臂调到想要的姿势
3. 拖动过的节点会自动锁定，继续播放动作即可保持
4. 有偏差时再次拖动微调，或「重新采样已锁定」
5. 预设页「暂停动作」后调整，调完「继续动作」

## 热键

- 默认 `F6`
- 窗口顶部显示当前呼出键，点「设置热键」后按任意键（Esc 取消）
- 排除鼠标键与 Ctrl/Shift/Alt 修饰键
- 改动会写入 `BepInEx\config\com.jjs.bonelock.cfg`

## 持久化

### 自动锁定 `BepInEx\config\BoneLock\locks.txt`

```
# COM3D2 BoneLock v0.3  guid|bone|rx|ry|rz|rw|px|py|pz|lockpos
<女仆guid>|Bip01 R Forearm|rx|ry|rz|rw|px|py|pz|1
```

按「女仆 GUID + 骨骼名」恢复，换场景/重开游戏后自动生效。旧版 6 字段记录仍可读取（只锁旋转）。

### 预设 `BepInEx\config\BoneLock\presets.txt`

```
# COM3D2 BoneLock presets v1
P|预设名
B|Bip01 R Forearm|rx|ry|rz|rw|px|py|pz|locked|lockpos
```

## 实现

```csharp
[HarmonyPatch(typeof(TBody), "SkinMeshUpdate")]
class TBodySkinMeshUpdatePatch
{
    [HarmonyPrefix]
    static void Prefix(TBody __instance)
    {
        BoneLockCore.Apply(__instance);   // 写回锁定骨骼的 localRotation / localPosition
    }
}
```

`TBody.SkinMeshUpdate()` 在 `TBody.LateUpdate()` 末尾、CPU 蒙皮之前调用，
此时 Legacy Animation 已经写完本帧骨骼，所以写回的值就是最终显示值。

节点表与 `IKManager.BoneType` 一一对应（74 个，骨骼名取自 `IKManager.CreationBoneDic`）。

## 已知限制

1. 锁定的是**相对父骨骼**的局部旋转；父骨骼动，被锁骨骼跟着动。
2. 锁定后每帧都会被写回，所以**不要指望游戏内的姿势编辑能继续改它**，要用插件的圆环或「重新采样」。
3. 物理（头发/裙子/胸部）基于骨骼位置计算，锁定后可能出现轻微穿模或一帧滞后，需要手动微调。
4. 锁根节点（Bip01）会让女仆不随动作位移/转向。
5. 脚趾节点走 `ToeLockCtrl`，锁定可能被它覆盖（概率低，需要时再补 hook）。
6. 摄影模式外也能用，但这时没有游戏的姿势编辑入口，只能靠插件圆环/IK 摆姿势。
7. 移动（IK）直接改骨骼旋转来让末端到达目标；无可用父链的节点退化为直接平移。
8. 热键目前只支持单键，不支持组合键。

## 重新编译

```powershell
cd PluginSrc
.\build-bonelock.ps1
```

脚本会自动向上查找游戏根目录，输出 `PluginSrc\build\COM3D2.BoneLock.dll` 并复制到 `BepInEx\plugins\`。
依赖游戏自带 `Assembly-CSharp.dll` / `UnityEngine.dll` / `BepInEx.dll` / `0Harmony.dll`，需要 .NET SDK 提供 Roslyn `csc.dll`。
