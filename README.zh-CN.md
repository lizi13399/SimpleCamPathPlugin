# SimpleCamPathPlugin

[English](README.md)

SimpleCamPathPlugin 是一个用于 SimplePlanes 2 的 BepInEx 相机路径编辑插件。它可以通过带时间点的关键帧制作相机运动路线，在游戏内预览、跟随场景对象，并将路径保存或读取为 JSON 文件。

> 本仓库提供插件源码，未在此处记录已发布的安装包。项目当前目标框架为 .NET Framework 4.6，并从 `lib\` 引用本地游戏/Unity 程序集。

## 功能

- 在游戏内编辑多个相机路径及其关键帧。
- 使用 Hold、Linear、Bezier、Easing 或 Smooth 插值相机位置、旋转、倾斜角和视野角。
- 使用 World 关键帧记录绝对位置；使用 Follow 关键帧记录相对于目标的位置，并可单独设置是否跟随目标朝向。
- 将鼠标悬停在可见碰撞体上并点击来选择目标。Follow 关键帧还可以朝向目标、设置位置/旋转速度阻尼，并自动调整视野角。
- 在末尾使用 Floppy 关键帧，将相机速度带入世界坐标系下的减速过程。
- 将单条路径保存或读取为 JSON 文件。

## 环境要求

- 已正确安装 BepInEx 5 的 SimplePlanes 2。
- 与游戏运行时及程序集兼容的插件 DLL。
- 若从源码编译：支持 .NET Framework 4.6 目标框架的 .NET SDK、可访问 NuGet，以及 `lib\` 下项目所需的游戏/Unity 程序集。

项目当前从 `lib\` 引用 `Game.dll`、`Jundroo.Common.dll`、`UnityEngine.dll`、`UnityEngine.UI.dll` 和 `netstandard.dll`。编译时应使用与目标游戏版本相匹配的程序集。

## 安装

### 安装 BepInEx

1. 找到 SimplePlanes 2 的安装目录。在 Steam 中，可通过 **库 → SimplePlanes 2 → 管理 → 浏览本地文件** 打开；其他启动器可使用其提供的游戏目录入口。
2. 从 [BepInEx 5 发布页面](https://github.com/BepInEx/BepInEx/releases) 下载与游戏平台、架构及 Unity 运行时相匹配的版本。本插件基于 BepInEx 5 API 构建；如果游戏使用 Unity Mono，请选择相应的 Mono 包。
3. 将压缩包内容直接解压到游戏目录（与游戏可执行文件同级），不要再套一层额外目录。
4. 启动游戏一次后退出。确认游戏目录中已生成 `BepInEx\plugins\` 文件夹和 `BepInEx\LogOutput.log` 日志文件。

### 安装 SimpleCamPathPlugin

1. 从[这里](https://github.com/lizi13399/SimpleCamPathPlugin/releases/latest)获取或从源码编译 `SimpleCamPathPlugin.dll`。
2. 将 DLL 复制到 BepInEx 插件目录：

   ```text
   <SimplePlanes 2 游戏目录>\BepInEx\plugins\SimpleCamPathPlugin.dll
   ```

3. 启动游戏。如需确认插件是否加载，可在 `BepInEx\LogOutput.log` 中查找 `SimpleCamPathPlugin` 的加载信息。

本仓库没有插件安装程序；将插件 DLL 放入 BepInEx 插件目录即可完成安装。

## 快速开始

1. 按 **F7** 打开 Camera Path Editor。
2. 在 **Camera model** 中选择相机模式。**Gameplay** 和 **ForcedMatrix** 使用选中的游戏相机；**Cloned** 会复制游戏相机；**New** 会根据选中的相机设置创建独立相机；**Off** 会恢复游戏相机。
3. 如果需要，点击 **Scan cameras** 扫描并选择要使用的相机。
4. 创建或选择路径。每条路径包含名称、时长和一个或多个关键帧。启用插件相机时，初始游戏视角会用于初始化起始关键帧。
5. 移动播放头并点击 **Add at playhead** 添加当前相机姿态作为新关键帧；也可以选中关键帧后点 **Capture camera**，用当前相机姿态替换它。
6. 选择关键帧并编辑时间、插值、位置、方向、倾斜角、视野角和目标选项。使用时间轴上的 **Play**、**Pause** 和 **Stop** 预览路径。
7. 在 **Path file** 中输入文件名并点击 **Save** 或 **Load**。读取文件会将路径添加到当前编辑器会话；保存只写入当前选中的路径。
8. 再按 **F7** 或关闭编辑器。选择 **Off** 可恢复正常游戏相机和控制。

### 相机模式

| 模式 | 行为 |
| --- | --- |
| `Gameplay` | 将路径应用到选中的游戏相机。 |
| `ForcedMatrix` | 使用选中的游戏相机，并显式设置其视图矩阵。 |
| `Cloned` | 创建选中游戏相机的副本；启用时禁用源相机。 |
| `New` | 根据选中游戏相机的关键设置创建独立相机。 |
| `Off` | 关闭插件相机并恢复游戏相机状态。 |

### 键盘与鼠标操作

只有在编辑器打开且处于焦点、插件相机模式已启用、当前未播放路径时，才能操作相机；启用插件相机模式时，目标拾取期间也可以使用这些控制。

| 输入 | 操作 |
| --- | --- |
| **W / S** | 前进 / 后退 |
| **A / D** | 左移 / 右移 |
| **E / Q** | 上升 / 下降 |
| **左 Shift** | 使用更快的移动速度 |
| **按住鼠标右键并拖动** | 转动视角 |
| **X / Z** | 相机滚转 |
| **= / -** | 减小 / 增大视野角（FOV） |
| **F7** | 开关编辑器；播放时按下会停止播放并打开编辑器 |
| **Esc** | 停止播放并打开编辑器，或取消目标拾取 |

普通移动速度上限为每秒 8 个世界单位；按住左 Shift 时上限提高到每秒 200 个世界单位。移动速度会逐渐加速和减速，不会瞬间改变。

### 关键帧与目标选项

- **World** 使用绝对世界坐标记录相机位置。
- **Follow** 使用相对于场景对象的坐标记录位置。**Follow Orientation** 可控制相机方向是否也跟随目标坐标系。
- **Pick target with mouse** 会高亮鼠标指向的碰撞体。左键点击选择，按 **Esc** 取消。目标通过层级路径识别；使用 Follow 关键帧时，对应对象需要存在于当前场景。
- **Look at selected target** 让相机朝向目标。开启自动 FOV 后，可设置目标处的画面高度和视野角平滑时间。
- **Floppy** 仅可用于最后一个关键帧，会继承进入该帧时的世界坐标速度并减速；**Keep previous velocity** 控制是否保留该速度。
- **Interpolation** 控制关键帧之间的运动。Easing 支持 Sine、Quad、Cubic、Quart、Quint、Expo 和 Circ。

## 路径文件

路径以 JSON 格式保存，默认目录为：

```text
<BepInEx 配置目录>\SimpleCamPathPlugin\Paths\
```

典型安装位置：

```text
<SimplePlanes 2 游戏目录>\BepInEx\config\SimpleCamPathPlugin\Paths\
```

输入的文件名没有扩展名时，插件会自动补上 `.json`。相对路径文件名会保存到上述目录；插件也接受绝对路径。路径不会在游戏退出时自动保存，请及时手动保存。

## 从源码编译

1. 安装 .NET SDK，并确保可以还原 NuGet 包。
2. 确认 `lib\` 中有所需的游戏/Unity DLL，并且它们与目标游戏版本相符。
3. 在仓库根目录执行：

   ```powershell
   dotnet build .\SimpleCamPathPlugin.csproj --configuration Release
   ```

4. 程序集会生成到 `bin\Release\net46\SimpleCamPathPlugin.dll`。将该 DLL 复制到上文所述的 BepInEx 插件目录即可。

## 常见问题

- **插件没有加载：** 确认游戏已安装 BepInEx、DLL 位于 `BepInEx\plugins\` 下，并查看 `BepInEx\LogOutput.log`。
- **编译找不到游戏或 Unity 程序集：** 检查 `lib\` 中是否存在所需 DLL，以及它们是否对应当前要编译的游戏版本。
- **BepInEx 未启动：** 确认 BepInEx 安装包与游戏平台、架构和 Unity 运行时匹配，并且已解压到游戏可执行文件所在目录。
- **无法拾取或跟随目标：** 鼠标拾取需要可见碰撞体；Follow 关键帧所引用的对象需要存在于当前场景。
- **编辑时游戏控制似乎被拦截：** 关闭编辑器或按 F7 切换。编辑器获得焦点或正在拾取目标时，插件会拦截游戏输入。

## 项目结构

- `Plugin.cs` — BepInEx 插件入口。
- `CameraPathController.cs` — 相机生命周期、路径编辑、播放和目标处理。
- `CameraPathWindow.cs` — 游戏内编辑器界面。
- `CameraPathInterpolation.cs` — 关键帧插值和运动计算。
- `CameraPathStorage.cs` — JSON 保存与读取。
- `SimpleCamPathPlugin.csproj` — 目标框架、依赖和程序集引用。
