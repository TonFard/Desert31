# Desert31 · 死亡沙漠本地 AI

**[下载 1.5.0 预览 1 · Windows x64 ZIP](https://github.com/TonFard/Desert31/releases/download/v1.5.0-preview.1/Desert31-1.5.0-preview.1-win-x64.zip)** · [发布说明](https://github.com/TonFard/Desert31/releases/tag/v1.5.0-preview.1) · [校验文件](https://github.com/TonFard/Desert31/releases/download/v1.5.0-preview.1/SHA256SUMS.txt)

这是自制大厅与 U5400 推理接入更新。**可独立配装、测试推理。开局还需要已有的 U5400 本地工程、配套房间组件和兼容的官方战斗客户端。** 仅有 1.4.4 或只安装官方微端，无法启动本次更新的对局。旧版保留，[查看 1.4.4 的说明](https://github.com/TonFard/Desert31/blob/37885b3/README.md)。

## 怎么用

1. 在 Windows 10 或 11 的 64 位系统上完整解压到新文件夹，保留 `Desert31.exe` 和同目录的 `desert31.fp32.dgr`。需要 .NET Framework 4.8。启动器未签名，请先核对 SHA-256。
2. 双击 `Desert31.exe`。首次运行会读取旧背包，修改后另存。按 **Ctrl + F** 搜索「烟雾弹」或 `smoke`，双击结果装备。
3. 已有配套工程时，将解压出的 `Desert31-U5400` 文件夹放到工程根目录，与 `server`、`work` 和 `bulk` 并列。也可按[使用说明](local/使用说明.txt)指定本机工程位置。不要覆盖旧版或官方客户端文件。
4. 在「组件检查」中选择含「清单.sha256」的组件目录。检查通过后进入自制大厅，创建「普通变异战 → 死亡沙漠 → 16 人」房间。正式开局后，查看 `%LOCALAPPDATA%\Desert31\U5400\本局人机.txt` 确认实际决策席位。

## 这版的变化

- 自制大厅使用 U5400 原精度权重，支持人类、变异体和英雄。启动器独立自检用模拟数据，正式对局另行核验本机房间的模型。
- 6 个背包可分别配装，共 246 件装备。每个背包可带手雷、闪光弹和烟雾弹各一件。按 **4** 轮换，左键远投，右键轻投。烟幕持续约 9 秒，配套房间内可遮挡电脑视线。
- 每场 5 回合，1 名玩家和 15 名电脑。人类守到时间结束或彻底消灭变异体即可获胜。近战或英雄完成最后一击时，变异体本回合出局，可切换观战视角。

[完整规则与按键](local/Rules.txt) · [源码构建与测试](local/README.md)

代码、示例和文档使用 [MIT 许可](LICENSE)。权重随预览 ZIP 单独提供，不适用 MIT 许可。此预览包不含游戏客户端、游戏资源、房间主程序、训练代码、训练数据或原始检查点。本项目独立开发，与游戏官方无隶属关系。
