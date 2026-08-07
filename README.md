# DalamudStandaloneCN

一个仅负责附加到已启动国服 `ffxiv_dx11.exe` 的独立 Dalamud 注入壳。

本仓库是个人实验项目，只公开源码：不处理游戏登录，不使用 OtterCorp 官方插件库或更新服务，不提供编译好的 EXE、Dalamud Payload、Runtime、Assets、插件包或使用支持。

## 当前阶段

当前实现提供：

- 无参数双击启动的国服游戏进程选择与注入界面。
- 完全独立的 `%APPDATA%\DalamudStandaloneCN` 数据目录。
- 本地 Payload、Runtime、Assets 和插件目录检查。
- 游戏进程、版本与重复注入状态检查。
- 按明确 PID 调用 `Dalamud.Injector.exe`。
- 普通模式精确版本门控。
- 强制无插件的手动研究模式。
- 普通模式自动监控游戏进程并注入一次。

插件仓库离线化、LocalPackage 导入和国服核心热修复分别在 `endfish/Dalamud` 与 `endfish/FFXIVClientStructs` 的 `standalone-cn` 分支维护。

## 构建

需要 Windows 与 .NET 10 SDK：

```powershell
dotnet build .\src\DalamudStandaloneCN\DalamudStandaloneCN.csproj -c Release
```

构建产物只保留在本机 `bin\Release`，本仓库不会创建 GitHub Release 或上传 Actions Artifact。

## 初始化

```powershell
DalamudStandaloneCN.exe init
DalamudStandaloneCN.exe status
```

首次运行会创建所需目录；`dalamudConfig.json` 会在 Dalamud 首次成功运行后生成：

```text
%APPDATA%\DalamudStandaloneCN
├─ assets\current
├─ config
├─ dalamudConfig.json
├─ imports
├─ installedPlugins
├─ logs
├─ payloads\current
├─ pluginConfigs
├─ runtime
└─ temp
```

配置文件位于 `%APPDATA%\DalamudStandaloneCN\config\standalone.json`。目录字段可以使用相对于数据根目录的路径，也可以使用绝对路径。可通过环境变量 `DALAMUD_STANDALONE_HOME` 覆盖数据根目录。
壳会通过注入 StartInfo 将 `runtimeDirectory` 传给 Standalone 版 `Dalamud.Boot`，因此自定义 Runtime 路径不依赖游戏进程继承环境变量。

至少需要在配置中准备：

- `payloads\current\Dalamud.Injector.exe`
- `payloads\current\Dalamud.Boot.dll`
- `payloads\current\Dalamud.dll`
- `assets\current\UIRes\bannedplugin.json`
- `runtime`
- 已验证的 `supportedGameVersions`

## 使用

直接双击 `DalamudStandaloneCN.exe` 会打开简洁的进程选择界面。找到唯一可用的国服游戏进程时会自动选中；存在多个进程时可从下拉框选择，然后点击“注入游戏”。界面不会绕过版本、重复注入或模块状态检查。

点击窗口的最小化按钮会将程序收进右下角系统托盘。双击托盘图标可恢复窗口，右键菜单可以显示主窗口或退出；关闭窗口仍会直接退出程序。

现有命令行入口继续保留。

查看状态：

```powershell
DalamudStandaloneCN.exe status
```

只有一个游戏进程时手动注入：

```powershell
DalamudStandaloneCN.exe inject
```

指定 PID：

```powershell
DalamudStandaloneCN.exe inject --pid 12345
```

在已验证版本上禁用全部插件：

```powershell
DalamudStandaloneCN.exe inject --no-plugins
```

新游戏版本的研究模式必须显式启用，并且始终强制禁用全部插件：

```powershell
DalamudStandaloneCN.exe inject --pid 12345 --research
```

自动等待游戏启动并在受支持版本上注入：

```powershell
DalamudStandaloneCN.exe watch
```

`watch` 不支持研究模式，也不会向多个游戏进程盲目注入。按 `Ctrl+C` 停止监控。

## 一次性导入

导入命令只复制文件，不会让 Standalone 与 XIVLauncherCN 共享目录。建议先预演：

```powershell
DalamudStandaloneCN.exe import-xivlaunchercn --all --dry-run
```

确认后执行：

```powershell
DalamudStandaloneCN.exe import-xivlaunchercn --plugins --plugin-configs --dalamud-config --assets --runtime
```

需要用现有官方核心验证注入壳时，可以额外添加 `--payload`。它只选择 `addon\Hooks` 下版本号最高的稳定目录，不选择 `dev`。

默认不会覆盖 Standalone 中已有文件；确需覆盖时显式添加 `--overwrite`。导入器不会复制账号数据库、凭据、日志、崩溃转储或其他 XIVLauncherCN 根目录文件，也会跳过目录联接和符号链接。

## 安全边界

- 一个游戏进程只能注入一个 Dalamud；检测到 `Dalamud.dll` 后会拒绝重复注入。
- 无法读取目标模块列表时默认拒绝注入，不做乐观假设。
- 普通模式不会绕过游戏版本门控。
- 研究模式不会自动运行，也不会加载插件。
- 不共享 XIVLauncherCN 的插件、配置、Assets 或 Runtime 目录。
- 当前不实现账号、密码、Token、游戏启动参数、在线更新或发布服务。

## License

MIT。Dalamud、FFXIVClientStructs 及其他依赖继续适用各自许可证。
