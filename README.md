# Desert31 · 微端助手与离线 AI 推理

## 玩 4399 生死狙击在线游戏

[**下载微端助手 1.1 试用版 · Windows 64 位 ZIP**](https://github.com/TonFard/Desert31/releases/download/v1.1.0/Desert31-Setup-1.1.0-win-x64.zip) · [玩家说明](official/玩家说明.txt) · [版本与校验文件](https://github.com/TonFard/Desert31/releases/tag/v1.1.0) · [助手源码](official/)

1. 在 Windows 10 或 11 上将 ZIP 全部解压，双击 `Desert31-Setup.exe`，保持联网。
2. 已安装微端时点「启动官方微端」。缺少微端时，助手自动从 4399 下载约 13.2 MiB 的安装程序。等待校验通过，点击「安装并在完成后启动微端」，按官方向导确认安装。
3. 在官方窗口登录并完成更新，加入或创建房间，选择「变异战」和「死亡沙漠」。游戏资源由微端按需加载，模式和地图以当前大厅开放情况为准。

无需另外下载 AI 权重。助手由第三方独立开发，EXE 未签名。也可以直接使用 [4399 官网](https://ssjj.4399.com/) 的「下载微端」入口。安装包校验失败时请使用官网，保留系统安全保护。

**助手不能启动 V26 离线 AI 房间。** 它能检测本机组件和进程，无法确认登录、选房或地图加载结果。

## 体验离线 AI 推理

[**下载 Windows 64 位体验包（含权重，约 5 MB）**](https://github.com/TonFard/Desert31/releases/download/v1.0.0/Desert31-win-x64.zip) · [仅下载权重](https://github.com/TonFard/Desert31/releases/download/v1.0.0/desert31.fp16.dgr) · [发布说明](https://github.com/TonFard/Desert31/releases/tag/v1.0.0)

Desert31 在本机 CPU 上运行人类、变异体、英雄三种 AI。体验包用模拟数据展示推理结果，**不能单独启动游戏或创建 V26 房间**。

### 运行 AI

1. 下载上面的 `Desert31-win-x64.zip`，右键选「全部解压」。不用再下载权重。
2. 双击解压目录里的 `Desert31.exe`，把 `desert31.fp16.dgr` 留在旁边。
3. 看到「离线推理成功」就完成了。15 个电脑席位共做出 60 次决策。

需要 64 位 Windows 和 .NET Framework 4.x。无需编译、登录或联网。若提示权重缺失或损坏，请重新下载并完整解压同一版 ZIP。

要在本地房间使用这套 AI，需要单独接入 Desert31。兼容设置为「普通变异战 → 死亡沙漠 → 16 人」，其中 1 名玩家、15 名电脑。请勿把推理文件放进官方客户端目录。

<details>
<summary>开发者 · 编译、测试与接入</summary>

在 Windows x64 上使用 PowerShell 和 .NET Framework 4.x 编译器。下载单独的权重，放到源码目录旁的 `models` 文件夹。

```powershell
$model = '..\models\desert31.fp16.dgr'
& .\build.ps1 -Model $model
& .\bin\LocalRoom.exe $model
```

构建输出 `bin\Desert31.dll` 和示例程序。带权重的自检执行 180 次决策。省略 `-Model` 只检查房间筛选和错误处理。打包桌面示例时，将 `bin\Desert31.exe` 和权重放在一起。用 `Desert31.exe --check` 可在无窗口模式运行同一测试，退出码 0 表示通过。

- 每个房间创建一个 [RoomPolicy](src/RoomPolicy.cs)，在同一模拟线程调用 `Open(path, 31, 6, 16)`。
- `TryStep` 接收 84 项自身特征、20 × 10 项实体特征、20 个有效位和两个动作掩码，返回移动和控制动作。调用失败时由宿主选用默认动作。
- 席位 0 留给玩家，1 至 15 分别保存记忆。同一身份每 500 毫秒最多决策一次。复活时调用 `Reset(seat)`，回合开始时调用 `ResetRound()`。参见 [本地示例](examples/LocalRoom.cs)。

U3800 权重使用 DGR1 FP16 格式，大小为 5,252,488 字节。程序会自动核对 SHA-256。

```text
5de3cc361a5b5078d4a2a1505b78108a8c82b7065d5d656e2ceffe4fc220252a
```

</details>

[MIT](LICENSE) 适用于代码、示例和文档。模型权重通过 Releases 单独提供，不在 MIT 许可范围内。训练代码、训练数据和原始检查点均未发布。
