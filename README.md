# WINMCL_CE

WINMC 启动器的 CE（Community Edition）外壳 —— 一个很薄的引导程序，做三件事：

1. 把内嵌的 `WINMC-Launcher.exe` 释放到 `%LOCALAPPDATA%\WINMCL_CE`；
2. 弹出进度小窗显示释放进度；
3. 启动主启动器，并把参数原样传过去。

节日期间（元旦、春节、中秋、圣诞等）小窗会自动换成对应主题色和祝福语；没有节日时保持原样。

## 仓库结构

```
WINMCL_CE/            引导器（.NET 10 WinForms）
  Program.cs
  WINMCL_CE.csproj
  payload/            打包时放 WINMC-Launcher.exe、VERSION.txt 进来（不入库）
WINMC-Launcher/       主启动器源码（WPF），CE 复用其中 Core/Festival.cs 的节日表
```

## 编译

需要 .NET SDK 10（`net10.0-windows`）。

```powershell
dotnet build WINMCL_CE\WINMCL_CE.csproj -c Release
```

打包发布前，先把主启动器和版本信息放进 `WINMCL_CE\payload\`：

```
WINMCL_CE\payload\WINMC-Launcher.exe
WINMCL_CE\payload\VERSION.txt
```

`WINMC-Launcher.exe` 是单文件发布产物，约 60 MB，仓库不收录。

## 节日表

`WINMC-Launcher/Core/Festival.cs` 里维护：

- 公历节日按「月-日」匹配（元旦、情人节、妇女节、植树节、劳动节、青年节、儿童节、教师节、国庆、平安夜、圣诞等）；
- 农历节日查表（春节、除夕、元宵、端午、七夕、中秋），覆盖 2024–2032；
- 没有节日时 `Festival.Current` 返回 `null`，界面完全保持原样。

## 说明

本项目为社区版，与 Mojang / Microsoft 无关；Minecraft 是 Mojang Studios 的商标。
