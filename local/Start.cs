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
                Lobby.CheckUpdateModel();
                return 0;
            }catch(Exception){return 9;}
        }
        if((args.Length==1 || args.Length==2) && (args[0]=="--check" || args[0]=="--room-check"))
            return Lobby.Diagnose(args.Length==2?args[1]:null,args[0]=="--room-check");
        if((args.Length==1 || args.Length==2) && (args[0]=="--host-check" || args[0]=="--gear-check"))
            return Lobby.Diagnose(args.Length==2?args[1]:null,true,args[0]=="--host-check",args[0]=="--gear-check");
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
