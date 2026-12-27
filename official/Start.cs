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
                Lobby.ExerciseModel(null);
                return 0;
            }catch(Exception){return 9;}
        }
        if((args.Length==1 || args.Length==2) && (args[0]=="--check" || args[0]=="--room-check"))
            return Lobby.Diagnose(args.Length==2?args[1]:null,args[0]=="--room-check");
        // --resources-check 只核对内嵌资源索引和组件里的战斗资源，不联网、不改文件。
        if((args.Length==1 || args.Length==2) && args[0]=="--resources-check")
            return Resources.Diagnose(args.Length==2?args[1]:null);
        // --resources-fix 额外从官方 CDN 补齐缺失/损坏项，逐项校验 SHA-256。
        if((args.Length==1 || args.Length==2) && args[0]=="--resources-fix")
            return Resources.Repair(args.Length==2?args[1]:null);
        if(args.Length!=0)return 2;
        bool first;
        using(var single=new Mutex(true,@"Local\Desert31.OfficialSetup.1",out first)){
            if(!first)return 0;
            try{Application.Run(new Hall(false));}
            finally{single.ReleaseMutex();}
        }
        return 0;
#endif
    }
}
