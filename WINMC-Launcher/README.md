# WINMC 启动器 1.0

一个仿 PCL2（CE）风格的 Windows Minecraft 启动器，WPF / .NET 10 原生编写，内置 **EasyTier 虚拟局域网联机**。

- 单文件免安装：`publish\WINMC-Launcher.exe`（约 59 MB，自带 .NET 运行时，双击即开）
- 数据目录：`%APPDATA%\WINMCLauncher`（配置、日志、EasyTier、下载的 JDK）
- 游戏目录：默认 `%APPDATA%\.minecraft`，版本隔离开启时每个版本独立目录，删版本不会误删存档

## 功能

| 模块 | 说明 |
| --- | --- |
| 版本管理 | 扫描本地已装版本，显示类型/Java 版本/隔离目录，支持导入与删除、按版本管理模组 |
| 下载游戏 | 拉取官方版本清单（含快照、远古版），一键安装原版；Fabric / Quilt / Forge / NeoForge 加载器安装 |
| 启动 | 依赖库与资源文件自动校验补齐、自动匹配（或自动下载）Java、内存与额外 JVM/游戏参数、日志实时回显 |
| 账户 | 离线登录（自动生成 UUID）、微软正版登录（设备码流程）、Yggdrasil 外置登录（自动注入 authlib-injector） |
| 联机大厅 | EasyTier 虚拟局域网，内置公共服务器，房主建房生成房间码，朋友粘码即进同一虚拟局域网 |
| 设置 | 内存、窗口尺寸、下载线程、镜像开关、Java 路径、隔离目录等 |

## 联机怎么用

1. 双方都打开「联机大厅」，点「一键连接」（首次会下载 EasyTier 并申请管理员权限创建虚拟网卡）。
2. 房主填房间名（网络名）和密码，点「创建房间」，把生成的房间码发给朋友。
3. 朋友把房间码粘进「加入房间」，双方虚拟 IP 会出现在节点列表里。
4. 房主进游戏 → 对局域网开放 → 把聊天栏里的端口号告诉朋友；朋友用「直连服务器」填 `房主虚拟IP:端口` 进入。

> 公共服务器只做中转发现，实际流量是 P2P 打洞；打洞失败会自动走中继，速度取决于中转节点。

## 实现要点

- 下载全部走 BMCLAPI 镜像，失败自动回退官方源；单次连接 30 秒超时、读取 60 秒无数据即换源重试，避免卡死。
- 支持新版版本 JSON（26.x）的 `:natives-windows` 独立条目与 `${natives_directory}/java|lwjgl|jna|netty` 派生目录，老版本 `natives` 分类器格式同样兼容。
- 启动前自动补齐缺失的依赖库与资源对象，并解压 natives —— 即使版本目录是别的启动器装的、文件不全也能救回来。
- 版本 JSON 合并支持 `inheritsFrom` 继承链、`rules`（系统/架构/features）判定、新旧两套参数格式。

## 已知限制

- EasyTier 需要管理员权限创建 TUN 网卡，会弹 UAC；公司电脑受限时可能失败。
- 公共服务器在高峰期可能连不上，可在设置里换成自建中转（`-p` 参数）。
- 微软登录使用默认 client_id，属于「未审核应用」范畴，个别账号可能被要求额外验证。
- 仅 Windows x64。

## 从源码构建

```powershell
cd WINMC-Launcher
dotnet build -v q            # 调试版：bin\Debug\net10.0-windows\WINMC-Launcher.exe
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish
```

自检命令：

```powershell
WINMC-Launcher.exe --shot home.png home        # 渲染截图（home/versions/download/multiplayer/settings）
WINMC-Launcher.exe --launch 26.3               # 不开窗口直接启动指定版本，日志写 launcher-yyyyMMdd.log
```