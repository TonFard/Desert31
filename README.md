# Desert31 · 离线 AI 推理

[**下载 Windows 64 位体验包（含权重，约 5 MB）**](https://github.com/TonFard/Desert31/releases/download/v1.0.0/Desert31-win-x64.zip) · [仅下载权重](https://github.com/TonFard/Desert31/releases/download/v1.0.0/desert31.fp16.dgr) · [发布说明](https://github.com/TonFard/Desert31/releases/tag/v1.0.0)

Desert31 在本机 CPU 上运行人类、变异体、英雄三种 AI。体验包用模拟数据展示推理结果，**不能单独启动游戏或创建 V26 房间**。

## 运行 AI

1. 下载上面的 `Desert31-win-x64.zip`，右键选「全部解压」。不用再下载权重。
2. 双击解压目录里的 `Desert31.exe`，把 `desert31.fp16.dgr` 留在旁边。
3. 看到「离线推理成功」就完成了。15 个电脑席位共做出 60 次决策。

需要 64 位 Windows 和 .NET Framework 4.x。无需编译、登录或联网。若提示权重缺失或损坏，请重新下载并完整解压同一版 ZIP。

## 想玩游戏？

- **玩官方游戏**　前往 [4399 生死狙击官网](https://ssjj.4399.com/)，点击「下载微端」，按官方提示安装、登录和更新。客户端、地图、角色、武器和音效均由玩家从官方渠道获取。
- **使用这套 AI**　需要已接入 Desert31 的本地房间。适用设置为「普通变异战 → 死亡沙漠 → 16 人」，其中 1 名玩家、15 名电脑。官方微端加权重无法直接开启这个房间。请勿把文件放进官方客户端目录。

本项目为独立推理工具，不发布游戏素材、下载器或 V26 房间程序。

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
