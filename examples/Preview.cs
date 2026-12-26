// SPDX-License-Identifier: MIT
using System;
using System.IO;
using System.Windows.Forms;
using Desert31;

static class Preview
{
    [STAThread]
    static int Main(string[] args)
    {
        // Double-click for a result dialog. --check runs the same demo without a window.
        if (args.Length != 0 && (args.Length != 1 || args[0] != "--check")) return 2;
        string message;
        bool ok = false;
        try
        {
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, RoomPolicy.ModelName);
            var room = RoomPolicy.Open(path, 31, 6, RoomPolicy.Bots + 1);
            if (room == null) throw new InvalidOperationException("当前模型不支持此房间。");
            int count = LocalRoom.Run(room);
            message = "离线推理成功\r\n\r\n人类、变异体、英雄共 " + RoomPolicy.Bots +
                      " 个电脑席位，完成 " + count + " 次决策。\r\n本次使用模拟数据，未启动游戏。";
            ok = true;
        }
        catch (IOException)
        {
            message = "无法读取权重。请完整解压 ZIP，把 desert31.fp16.dgr 和 Desert31.exe 放在同一文件夹。";
        }
        catch (InvalidDataException)
        {
            message = "权重损坏或版本不匹配。请从同一发布版本重新下载并完整解压。";
        }
        catch (Exception error)
        {
            message = "推理未完成。\r\n" + error.Message;
        }
        if (args.Length == 0)
            MessageBox.Show(message, "Desert31 · 离线推理", MessageBoxButtons.OK,
                            ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        else Console.WriteLine(message);
        return ok ? 0 : 1;
    }
}
