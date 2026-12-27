# COM3D2 BoneLock（骨骼锁定）

COM3D2 的 BepInEx 插件：**锁定女仆指定骨骼的旋转 / 位置，同时保留角色原有动作**。

锁定的骨骼保持你编辑好的姿势，其余骨骼照常跟随动画；父骨骼动时，子骨骼也按原有层级跟随。
适用于摄影模式、夜伽模式等任何女仆在场的场景。

## 功能

- **骨骼锁定**：勾选节点即锁定当前局部旋转；支持 74 个节点（身体 / 手指 / 脚趾），与游戏摄影模式编辑节点一致
- **3D 节点手柄**：彩色方块 + 深色描边；左键点节点选中
  - **旋转**：拖动 X/Y/Z 彩色圆环，`Ctrl` 15° 吸附
  - **移动（IK）**：拖动手 / 脚 / 手指节点，整条肢体用双骨 IK 跟随，够不到会伸直停住，不拉伸骨骼
  - **移动+旋转**：拖节点 = 移动，拖圆环 = 旋转
- **预设**：保存 / 载入 / 删除多套骨骼锁定姿势，保存在 `BepInEx\config\BoneLock\presets.txt`
- **暂停动作**：在预设页暂停/继续当前选中女仆的动作，方便改姿势
- **自动保存**：按女仆 GUID 自动保存锁定状态（`BepInEx\config\BoneLock\locks.txt`），切场景/重开游戏后恢复
- **窗口内改热键**：默认 `F6`，窗口里点「设置热键」后按任意键即可改绑

## 安装

1. 把 `COM3D2.BoneLock.dll` 放到 `BepInEx\plugins\`
2. 重启游戏
3. 日志应出现：`骨骼锁定 v0.5.1 已加载，快捷键: F6`
4. 按 `F6` 打开窗口

> 需要 BepInEx 5.4.x（COM3D2 常见环境）。

## 使用

### 骨骼锁定页

1. 选中女仆
2. 在「身体 / 右手手指 / 左手手指 / 右脚趾 / 左脚趾」分页里勾选要锁定的节点（勾选时采样当前局部旋转）
3. 也可以勾「显示 3D 骨骼节点」，直接点方块选节点，用圆环旋转或 IK 拖动
4. 播放动作，观察锁定骨骼是否保持、其余骨骼是否照常反应

### 预设页

1. 输入名字 → 「保存当前锁定」
2. 之后选中女仆 → 点「载入」（完整替换当前锁定）
3. 「暂停动作 / 继续动作」只作用于当前选中的女仆

### 热键

- 默认 `F6` 呼出/关闭窗口
- 窗口顶部「设置热键」→ 按任意键改绑，`Esc` 取消
- 改完写入 `BepInEx\config\com.jjs.bonelock.cfg`

## 编译

仓库内的 `PluginSrc\BoneLock\BoneLock.cs` 是源码，`PluginSrc\build-bonelock.ps1` 是编译脚本。

前置：

- .NET SDK（提供 Roslyn `csc.dll`）
- 安装好的 COM3D2 游戏（脚本要用游戏自带的 `mscorlib.dll`、`UnityEngine.dll`、`Assembly-CSharp.dll` 等）
- BepInEx 5.4.x

把仓库放在**游戏根目录下任意位置**，然后：

```powershell
cd PluginSrc
.\build-bonelock.ps1
```

脚本会自动向上查找 `COM3D2x64_Data\Managed`，编译输出到 `PluginSrc\build\COM3D2.BoneLock.dll`，并复制到 `BepInEx\plugins\`。

> 游戏使用的是 Unity 5.6 / CLR 2.0，必须引用游戏自带的 mscorlib 2.0，不能用系统 .NET 4.x 的引用。

## 目录结构

```text
BoneLock-GitHub/
├── README.md
├── LICENSE
├── .gitignore
└── PluginSrc/
    ├── build-bonelock.ps1
    └── BoneLock/
        ├── BoneLock.cs
        └── README.md      # 更详细的说明
```

## 已知限制

- 锁定的是**相对父骨骼**的局部旋转；父骨骼动时被锁骨骼也会跟着平移
- 锁定后每帧都会被写回，不要在游戏内姿势编辑里继续改被锁节点；请用插件的圆环或「重新采样」
- 物理（头发 / 裙子 / 胸部）基于骨骼位置计算，锁定后可能出现轻微穿模或一帧滞后
- 锁根节点（`Bip01`）会让女仆不随动作位移 / 转向
- 移动（IK）直接改骨骼朝向来让末端到达目标；无父链的节点退化为直接平移
- 热键目前只支持单键，不支持组合键
- 脚趾节点走 `ToeLockCtrl`，锁定可能被它覆盖（概率较低）

## 许可

MIT，见 [LICENSE](LICENSE)。
