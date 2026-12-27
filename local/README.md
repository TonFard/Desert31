# 本地大厅与推理接入

[玩家下载和开局说明](../README.md) · [规则](Rules.txt) · [校验文件](https://github.com/TonFard/Desert31/releases/download/v1.4.2/SHA256SUMS.txt)

此目录提供启动器源码、临时配装适配器、规则说明与校验值。推理代码在 [src](../src/)。[RoomPins.cs](RoomPins.cs) 固定本次发布的房间程序、规则文件和内置模型摘要。房间程序的完整宿主实现不在开源范围内。运行时仍依赖玩家本机已有的外部组件。

## 构建启动器

在 Windows x64 上准备 .NET Framework 4.8 和 PowerShell。先下载并核对更新包，再全部解压。在仓库根目录运行以下命令，把第一行换成解压后包含 `RoomHost.exe` 和 `bio.ini` 的实际目录。输出路径须为新目录。

```powershell
$package = 'D:\Games\Desert31-1.4.2-win-x64'
& .\local\build.ps1 -PackageDirectory $package -OutputDirectory .\out\room -ExportModel
& .\build.ps1 -OutputDirectory .\out\inference -Model .\out\room\desert31.fp16.dgr
& .\out\inference\LocalRoom.exe .\out\room\desert31.fp16.dgr
```

第一步核对发布版的房间程序和规则，重编译大厅并以无界面方式检查内置推理。可选参数 `-ExportModel` 仅为开发者提取推理用的 FP16 权重，用于第二步的单独自检。普通玩家无需提取权重。第三步使用合成数据跑 15 席决策示例。

旧版启动器保留在 [official](../official/)。它单独指定旧模型，方便重建旧版。新版复用其中的装备目录、配装逻辑和官方微端检查代码。请勿把新权重写回旧组件。

## 本地诊断

先结束对局。进入已解压的玩家目录后，按需执行以下检查。PowerShell 等待窗口程序退出后，可通过 `ExitCode` 查看结果。

```powershell
foreach ($option in '--model-check','--room-check','--gear-check','--host-check') {
    $result = Start-Process -FilePath .\Desert31.exe -ArgumentList $option -WindowStyle Hidden -PassThru -Wait
    if ($result.ExitCode -ne 0) { throw "$option failed ($($result.ExitCode))" }
}
```

- `--model-check` 校验当前目录的房间、规则和内置模型，无需启动战斗客户端。
- `--room-check` 从用户已有的组件生成临时配装并回读，`--gear-check` 另查背包和分类约束。
- `--host-check` 通过实际建房流程确认地图、房间规则和 AI，随后关闭临时房间，不启动战斗窗口。后台检测失败时可在大厅的「组件检查」页查看具体提示。

推理只面向地图 31、模式 6、16 个席位的本地房间。席位 0 由玩家操作，其余 15 个席位各自保留状态。人类、变异体、英雄三种策略每 500 毫秒按席位错开执行。切换身份或重开回合会重置相应状态。

## 测试边界

本机验收覆盖普通人的血清抵挡、无血清感染、母体、英雄、变异后枪杀复活、跨回合重置、投掷物顺序、移动判定和墙后遮挡。固定输入对照中，900 次动作选择与同精度参考一致，与原始单精度参考有 6 次不同。两套背包各 5 回合的自动测试只操作玩家背包，不能用于估计真人胜率。

本机配套组件加载地图时仍报告 17 条网格警告，未找到单独的英雄武器配置表。此次英雄和局部遮挡检查通过，尚未实机覆盖全部英雄动作、地形和客户端画面。
