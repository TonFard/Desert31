// SPDX-License-Identifier: MIT
using System;
using System.Windows.Forms;
using System.Net;
using System.Threading;

internal static class Start
{
    [STAThread]
    static int Main(string[] args)
    {
        ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
#if TEST
        return Checks.Run(args.Length==0?new[]{"--check"}:args);
#else
        if(args.Length==1 && args[0]=="--model-check"){
            try{
                Lobby.CheckWeights();
                return 0;
            }catch(Exception ex){Console.Error.WriteLine(ex.Message);return 9;}
        }
        if((args.Length==1 || args.Length==2) && (args[0]=="--check" || args[0]=="--room-check"))
            return Lobby.Diagnose(args.Length==2?args[1]:null,args[0]=="--room-check");
        if((args.Length==1 || args.Length==2) && (args[0]=="--host-check" || args[0]=="--gear-check"))
            return Lobby.Diagnose(args.Length==2?args[1]:null,true,args[0]=="--host-check",args[0]=="--gear-check");
        if(args.Length!=0)return 2;
        bool first;
        using(var single=new Mutex(true,@"Local\Desert31.OfficialSetup.1",out first)){
            if(!first){
                string other="";
                using(var me=System.Diagnostics.Process.GetCurrentProcess())
                foreach(var p in System.Diagnostics.Process.GetProcesses())
                using(p){
                    try{
                        if(p.Id!=me.Id && p.SessionId==me.SessionId &&
                           p.ProcessName.StartsWith("Desert31",StringComparison.OrdinalIgnoreCase) &&
                           p.MainWindowTitle.StartsWith("Desert31",StringComparison.OrdinalIgnoreCase))
                            other="\n\n已打开的窗口\n"+p.MainWindowTitle;
                    }catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
                }
                MessageBox.Show("本次没有启动 "+RoomPins.Generation+"。请先结束原对局，关闭旧大厅和配装仓库，再重新打开这个入口。"+other,
                    "Desert31 · 已有大厅运行",MessageBoxButtons.OK,MessageBoxIcon.Information);
                return 8;
            }
            try{Application.Run(new Hall(false));}
            finally{single.ReleaseMutex();}
        }
        return 0;
#endif
    }
}
