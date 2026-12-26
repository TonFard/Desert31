// SPDX-License-Identifier: MIT
using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Reflection;

[assembly: AssemblyTitle("Desert31 · 4399 微端助手")]
[assembly: AssemblyDescription("独立工具，安装并打开官方在线微端。资源由官方客户端管理。")]
[assembly: AssemblyCompany("Desert31 contributors")]
[assembly: AssemblyVersion("1.1.0.0")]

internal sealed class Assistant : Form
{
    readonly Color bg=Color.FromArgb(17,26,37), card=Color.FromArgb(28,43,58),
        light=Color.FromArgb(242,246,247), faint=Color.FromArgb(177,195,211),
        green=Color.FromArgb(114,225,193),gold=Color.FromArgb(255,193,102);
    readonly Label[] marks=new Label[7], lines=new Label[7];
    readonly System.Windows.Forms.Timer poll=new System.Windows.Forms.Timer{Interval=3000};
    Label status,info;
    Button action,select,rescan;
    Panel progress;
    enum Mode { Busy, Stop, Retry, Install, Launch, Observe, Waiting }
    Mode mode;
    string client,package;
    Process wizard;
    bool working;
    volatile bool closing;
    FileStamp fileStamp;
    DateTime missingSince;
    int networkCheck;
    Func<List<string>> discover=OfficialClient.Candidates;
    Installer cache=Installer.ForUser();
    Installer.Transfer download=Installer.Download;
    Func<bool> probe=Inspection.Website;
    CancellationTokenSource scanToken;
    DateTime waitUntil, launchedUntil;

    Label TextAt(string text,int x,int y,int w,int h,float size,Color color,bool strong)
    {
        var l=new Label { Text=text,ForeColor=color,BackColor=Color.Transparent,AutoSize=false,
             Font=new Font("Microsoft YaHei UI",size,strong?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel),
             Location=new Point(x,y),Size=new Size(w,h),TextAlign=ContentAlignment.MiddleLeft,UseMnemonic=false,
             AutoEllipsis=true };
        Controls.Add(l);
        return l;
    }
    Button Btn(string text,int x,int y,int w,int h,bool main,Action onClick)
    {
        var b=new Button{Text=text,Location=new Point(x,y),Size=new Size(w,h),FlatStyle=FlatStyle.Flat,
             BackColor=main?gold:card,ForeColor=main?bg:light,Font=new Font("Microsoft YaHei UI",main?16:14,FontStyle.Bold,GraphicsUnit.Pixel),
             UseVisualStyleBackColor=false,Cursor=Cursors.Hand};
        b.FlatAppearance.BorderSize=0;b.Click+=delegate{onClick();};Controls.Add(b);return b;
    }
    void Link(string text,int x,string url)
    {
        var l=new LinkLabel {Text=text,Size=new Size(106,29),Location=new Point(x,540),LinkColor=green,
            ActiveLinkColor=gold,VisitedLinkColor=green,LinkBehavior=LinkBehavior.HoverUnderline,
            Font=new Font("Microsoft YaHei UI",14,FontStyle.Regular,GraphicsUnit.Pixel),TextAlign=ContentAlignment.MiddleLeft};
        l.LinkClicked+=delegate{
            try{Process.Start(new ProcessStartInfo(url){UseShellExecute=true});}
            catch{SetState("请在浏览器中打开",url,false);}
        };
        Controls.Add(l);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g=e.Graphics;
        using(var brush=new SolidBrush(card))
        {
            g.FillRectangle(brush,28,100,648,228);
            g.FillRectangle(brush,28,530,648,1);
        }
        using(var brush=new SolidBrush(gold))g.FillRectangle(brush,29,24,5,54);
    }

    public Assistant(bool preview)
    {
        Text="Desert31  ·  4399 生死狙击微端助手";
        ClientSize=new Size(704,614);StartPosition=FormStartPosition.CenterScreen;
        FormBorderStyle=FormBorderStyle.FixedSingle;MaximizeBox=false;BackColor=bg;ForeColor=light;
        AutoScaleMode=AutoScaleMode.None;DoubleBuffered=true;
        TextAt("DESERT31    /    官方在线模式",48,17,430,25,14,gold,true);
        TextAt("死亡沙漠  ·  变异战",46,40,471,45,29,light,true);
        var version=TextAt("独立安装助手     1.1",455,45,220,32,14,faint,false);
        version.TextAlign=ContentAlignment.MiddleRight;
        string[] names={"运行环境","官方微端","官方安装包","本机组件","启动状态","4399 官网","账号和地图"};
        int[] rowOrder={0,2,3,4,5,1,6};
        for(int i=0;i<names.Length;i++)
        {
            int y=102+rowOrder[i]*32;
            TextAt(names[i],47,y,107,30,15,light,true);
            marks[i]=TextAt("",155,y,78,30,14,faint,true);
            lines[i]=TextAt("",233,y,432,30,14,faint,false);
        }
        progress=new Panel {Location=new Point(28,325),Size=new Size(0,3),BackColor=green};Controls.Add(progress);
        status=TextAt("",29,338,646,35,20,green,true);
        info=TextAt("",29,374,646,48,14,light,false);
        action=Btn("正在检查",28,434,303,51,true,Act);
        select=Btn("选择已装微端",343,434,174,51,false,Choose);
        rescan=Btn("重新自检",529,434,147,51,false,()=>Scan(null));
        TextAt("入场步骤     在微端登录并完成更新  →  加入或创建房间  →  选择变异战和死亡沙漠",29,491,645,32,14,light,false);
        Link("4399 官网",29,OfficialClient.Home);
        Link("微端直下",174,OfficialClient.Download);
        Link("安装指南",313,OfficialClient.Guide);
        Link("地图资料",457,OfficialClient.Map);
        Link("官方客服",600,OfficialClient.Help);
        TextAt("游戏资源由官方微端按需加载，开放内容以大厅为准。此助手不提供 V26 离线 AI 对局。",29,572,646,27,13,faint,false);
        ResetRows();
        SetMode(Mode.Busy);
        poll.Tick+=delegate{Watch();};
        FormClosing+=delegate(object sender,FormClosingEventArgs e) {
            closing=true;poll.Stop();
            if(scanToken!=null){
                scanToken.Cancel();
                if(e.CloseReason==CloseReason.UserClosing){e.Cancel=true;Hide();}
            }
            ReleaseWizard();
        };
        FormClosed+=delegate{poll.Dispose();};
        if(!preview)Shown+=delegate{Scan(null);};
    }

    void Row(int i,string mark,string text,Color col)
    {
        marks[i].Text=mark;marks[i].ForeColor=col;lines[i].Text=text;
    }
    void ResetRows()
    {
        Row(0,"可用",Inspection.EnvironmentInfo(),green);
        Row(1,"检查中","查找启动器并核对 Windows 签名与发布者",gold);
        Row(2,"待检查","缺少微端时会自动从 4399 下载安装包",faint);
        Row(3,"待检查","大厅和战斗组件由官方微端管理",faint);
        Row(4,"待检查","检测同一安装目录下运行的程序",faint);
        Row(5,"检查中","测试官网连接，不影响其他项目",gold);
        Row(6,"微端内","请本人登录并选图，地图资源由微端按需加载",faint);
        SetState("正在检查这台电脑","已经安装的微端会直接使用，无需再次下载。",true);
        progress.Width=0;
    }
    async void CheckNetwork()
    {
        int id=++networkCheck;
        bool up=await Task.Run(probe);
        if(closing||id!=networkCheck)return;
        if(up)Row(5,"可连接","官网可访问，游戏服务器状态以微端为准",green);
        else Row(5,"未确认","未能连接官网，请检查网络。可继续检查本机文件。",gold);
    }
    void SetState(string title,string tip,bool ok)
    {
        status.Text=title;status.ForeColor=ok?green:gold;info.Text=tip;
    }
    void SetMode(Mode next)
    {
        mode=next;
        select.Enabled=rescan.Enabled=next!=Mode.Busy && next!=Mode.Stop;
        action.Enabled=next!=Mode.Busy && next!=Mode.Observe && next!=Mode.Waiting;
        switch(next){
            case Mode.Stop: action.Text="取消下载";break;
            case Mode.Retry: action.Text="重新检查并准备";break;
            case Mode.Install: action.Text="安装并在完成后启动微端";break;
            case Mode.Launch: action.Text="启动官方微端";break;
            case Mode.Waiting: action.Text="等待安装完成…";break;
            case Mode.Observe: action.Text="正在检测运行状态";break;
            default: action.Text="正在检查…";break;
        }
    }
    void Missing()
    {
        Row(1,"未发现","如已安装在其他位置，可选择 WDlauncher.exe",gold);
        Row(3,"待安装","首次启动后由官方微端检查并更新",faint);
        Row(4,"待安装","确认安装后自动检测启动器",faint);
    }
    void Report(Phase stage,int n)
    {
        Missing();
        progress.Width=0;
        SetMode(Mode.Stop);
        switch(stage)
        {
            case Phase.Cache:
                Row(2,"检查中","校验本机缓存，缺失或损坏时自动下载",gold);
                SetState("正在准备官方微端","只下载和核验安装程序，点击确认后才会运行。",true);break;
            case Phase.Space:
                Row(2,"检查中","检查缓存位置的可用空间和写入权限",gold);break;
            case Phase.Connecting:
                Row(2,"连接中","缓存盘检查通过，正在连接 4399 官网",gold);
                SetState("正在连接 4399","将自动下载约 13.2 MiB。通过校验后，仍需你确认安装。",true);break;
            case Phase.Retry:
                Row(2,"重试中","连接中断，准备第 "+n+" / 2 次重试",gold);
                SetState("网络暂时不可用","可以等待自动重试，也可取消后改用下方官方链接。",false);break;
            case Phase.Downloading:
                progress.Width=n*648/100;
                Row(2,"下载中",n+"%    ·    4399 官方下载    /    13.2 MiB",green);
                SetState("正在下载官方微端","下载后会核对大小、SHA-256、数字签名和发布者。",true);break;
            case Phase.Verifying:
                progress.Width=648;
                Row(2,"核验中","正在检查文件大小、哈希、Windows 签名和发布者",gold);
                SetState("正在核验安装包","校验通过前不会运行这个文件。",true);break;
        }
    }
    void Prepared(string path)
    {
        package=path;
        Missing();
        Row(2,"已核验","13.2 MiB    ·    SHA-256、签名和发布者均匹配",green);
        SetState("安装包已准备好","点击下方按钮，按官方向导确认安装。安装完成后将自动检查并启动微端。",true);
        SetMode(Mode.Install);
    }
    void ShowClient(Observations live)
    {
        Row(1,"已核验","WDlauncher.exe    ·    数字签名和发布者匹配",green);
        Row(2,"可跳过","已有官方微端，无需下载或重装",faint);
        bool seen=live.Lobby && live.Battle;
        Row(3,seen?"已发现":"待更新",
            "大厅"+(live.Lobby?"已发现":"未识别")+"    /    战斗"+(live.Battle?"已发现":"未识别")+"    ·    完整性由微端检查",seen?green:gold);
        if(live.Running){
            Row(4,"运行中","已检测到此目录的"+live.Active+"，无需重复启动",green);
            SetState(live.Active+"正在运行","请在官方窗口查看登录状态和地图加载进度。",true);
            SetMode(Mode.Observe);action.Text="微端已在运行";
            launchedUntil=DateTime.MinValue;
        }
        else if(DateTime.UtcNow<launchedUntil){
            Row(4,"启动中","已发出启动请求，正在等待微端进程",gold);
            SetState("正在等待官方窗口","如果官方窗口已打开，请在其中完成更新和登录。",true);
            SetMode(Mode.Observe);
        }
        else{
            Row(4,live.Unknown?"未确认":"未运行",live.Unknown?"无法读取进程路径，请先确认是否已有微端窗口":"点击下方按钮即可打开官方微端",live.Unknown?gold:faint);
            SetMode(Mode.Launch);
            if(live.Unknown)SetState("请先检查是否已有微端窗口","若未打开，点击下方按钮启动。助手不会在状态不明时自动重复启动。",false);
            else if(launchedUntil!=DateTime.MinValue)
                SetState("尚未检测到微端进程","请先检查官方窗口。如未启动，可重新尝试或查看安装指南。",false);
            else if(seen)SetState("已找到官方微端","启动后在官方窗口内完成更新和登录。助手不读取账号，也无法确认地图是否已下载。",true);
            else SetState("请启动微端检查更新","部分组件尚未识别。保持联网，启动后由官方微端检查并下载所需的游戏文件。",true);
        }
    }

    void Fail(string title,string text)
    {
        poll.Stop();
        progress.Width=0;
        SetState(title,text,false);
        SetMode(Mode.Retry);
    }

    async void Scan(string selected)
    {
        if(working)return;
        poll.Stop();ReleaseWizard();
        client=package=null;launchedUntil=DateTime.MinValue;
        fileStamp=null;missingSince=DateTime.MinValue;
        working=true;ResetRows();SetMode(Mode.Busy);CheckNetwork();
        bool preparing=false;
        var source=new CancellationTokenSource();
        scanToken=source;
        var token=source.Token;
        IProgress<Tuple<Phase,int>> updates=new Progress<Tuple<Phase,int>>(p=>{
            if(!closing && scanToken==source && !token.IsCancellationRequested){
                preparing=true;Report(p.Item1,p.Item2);
            }
        });
        try{
            var result=await Task.Run(()=>{
                IEnumerable<string> paths=selected==null?(IEnumerable<string>)discover():new[]{selected};
                return Inspection.Scan(paths,cache,download,
                    (s,n)=>updates.Report(Tuple.Create(s,n)),token);
            });
            token.ThrowIfCancellationRequested();
            if(closing)return;
            progress.Width=0;
            fileStamp=new FileStamp(result.Client??result.Package);
            if(result.Client!=null){
                client=result.Client;ShowClient(result.Live);
            }else Prepared(result.Package);
            poll.Start();
        }
        catch(Exception ex){
            if(closing)return;
            if(token.IsCancellationRequested){
                Missing();Row(2,"已取消","临时下载不会用作安装包",gold);
                Fail("已取消自动下载","可以选择已安装的微端，或点击「重新自检」再试。");
            }else if(preparing){
                Row(2,"未完成","无法准备安装包，已停止自动安装流程",gold);
                Fail("安装包未就绪",ex.Message);
            }else{
                Row(1,"未通过","请选择正确的微端文件，或通过官网修复",gold);
                Row(2,"已暂停","未通过校验的文件不会启动",gold);
                Fail("微端检查未通过",ex.Message);
            }
        }
        finally{
            scanToken=null;source.Dispose();working=false;
            if(closing)Close();
        }
    }

    void Choose()
    {
        if(working)return;
        poll.Stop();
        using(var dlg=new OpenFileDialog{Title="选择 4399 生死狙击微端",Filter="官方启动器|WDlauncher.exe",CheckFileExists=true})
            if(dlg.ShowDialog(this)==DialogResult.OK){Scan(dlg.FileName);return;}
        if(client!=null||package!=null)poll.Start();
    }

    void ReleaseWizard()
    {
        if(wizard!=null){wizard.Dispose();wizard=null;}
    }

#if TEST
    int launchRequests;
#endif
    async Task OpenClient(bool afterSetup)
    {
        string path=client;
        SetMode(Mode.Busy);
        SetState("正在检查并启动官方微端","启动前再次核对签名和运行状态。",true);
        bool issued=false;
        var live=await Task.Run(()=>{
            var state=Observations.Read(path);
            if(!state.ShouldStart(afterSetup) || closing)return state;
#if TEST
            OfficialClient.CheckOrOpen(path,false,false);
            Interlocked.Increment(ref launchRequests);
#else
            using(OfficialClient.CheckOrOpen(path,false,true)){}
#endif
            issued=true;
            return state;
        });
        if(closing)return;
        if(issued)launchedUntil=DateTime.UtcNow.AddSeconds(20);
        ShowClient(live);
    }

    async void Act()
    {
        if(mode==Mode.Stop && scanToken!=null){
            SetMode(Mode.Busy);action.Text="正在取消…";scanToken.Cancel();return;
        }
        if(working)return;
        if(mode==Mode.Retry){Scan(null);return;}
        bool install=mode==Mode.Install;
        if(install && !fileStamp.Same()){Scan(null);return;}
        if(!install && mode!=Mode.Launch)return;
        working=true;poll.Stop();SetMode(Mode.Busy);
        try{
            if(install){
                SetState("正在复核安装包","请在 Windows 提示和官方向导中确认安装。",true);
                var found=await Task.Run(()=>OfficialClient.Find(discover()));
                if(closing)return;
                if(found==null){
                    string file=package;
                    Process opened=await Task.Run(()=>OfficialClient.CheckOrOpen(file,true,true));
                    if(closing){if(opened!=null)opened.Dispose();return;}
                    if(opened==null)throw new IOException("无法打开安装向导，请从 4399 官网安装。");
                    wizard=opened;
                    waitUntil=DateTime.UtcNow.AddMinutes(8);
                    Row(1,"安装中","等待官方向导完成，安装后会再次验签",gold);
                    SetState("请完成官方安装向导","保持助手开启。点「重新自检」可停止等待和自动启动，不会关闭官方向导。",true);
                    SetMode(Mode.Waiting);
                }else{client=found;fileStamp=new FileStamp(found);await OpenClient(true);}
            }else await OpenClient(false);
            if(!closing)poll.Start();
        }
        catch(Exception ex){
            if(!closing)Fail("未能打开，请重新自检",ex.Message);
        }
        finally{working=false;}
    }

    async void Watch()
    {
        if(closing||working)return;
        working=true;
        bool retry=false;
        try
        {
            if(client!=null){
                string path=client;
                if(!fileStamp.Same()){
                    if(!File.Exists(path)){
                        if(missingSince==DateTime.MinValue)missingSince=DateTime.UtcNow;
                        Row(1,"复查中","启动器暂时不可用，等待微端更新完成",gold);
                        SetState("正在等待启动器更新","如果启动器持续缺失，助手将重新查找微端并准备缺少的安装包。",false);
                        SetMode(Mode.Observe);
                        if((DateTime.UtcNow-missingSince).TotalSeconds>15)retry=true;
                        return;
                    }
                    Row(1,"复查中","检测到文件变化，正在重新验证签名",gold);
                    SetMode(Mode.Observe);
                    var next=new FileStamp(path);
                    await Task.Run(()=>OfficialClient.CheckOrOpen(path,false,false));
                    if(closing||!next.Same())return;
                    fileStamp=next;
                }
                missingSince=DateTime.MinValue;
                var live=await Task.Run(()=>Observations.Read(path));
                if(!closing)ShowClient(live);
                return;
            }
            bool installing=mode==Mode.Waiting;
            if(installing){
                if(DateTime.UtcNow>waitUntil){
                    ReleaseWizard();Fail("安装尚未确认","完成安装后请点「重新自检」，或选择已安装的 WDlauncher.exe。");
                    return;
                }
                if(wizard!=null && !wizard.HasExited)return;
                if(wizard!=null && wizard.ExitCode!=0){
                    ReleaseWizard();Row(1,"未确认","向导已退出，请重新检查安装结果",gold);
                    Fail("安装向导没有正常完成","未自动启动。请点「重新自检」确认安装结果。");
                    return;
                }
                ReleaseWizard();
            }
            var found=await Task.Run(()=>OfficialClient.Find(discover()));
            if(closing)return;
            if(found==null){
                if(installing)SetState("正在等待安装结果","如已取消安装，请点「重新自检」。安装在其他位置时，可选择已装微端。",false);
                else if(package!=null && !fileStamp.Same()){poll.Stop();retry=true;}
                return;
            }
            client=found;fileStamp=new FileStamp(found);
            if(installing)await OpenClient(true);
            else{
                var state=await Task.Run(()=>Observations.Read(found));
                if(!closing)ShowClient(state);
            }
        }
        catch(Exception ex){
            if(!closing){
                Row(1,"未确认","未通过本次复查，已暂停启动",gold);
                Fail("自动检测未完成",ex.Message);
            }
        }
        finally{
            working=false;
            if(retry && !closing)Scan(null);
        }
    }

#if TEST
    void Pump()
    {
        var until=DateTime.UtcNow.AddSeconds(75);
        do{
            Application.DoEvents();
            if(DateTime.UtcNow>until)throw new Exception("UI scan timeout");
            Thread.Sleep(10);
        }while(working || marks[5].Text=="检查中");
        poll.Stop();
    }
    internal void Exercise(Installer sandbox)
    {
        IntPtr owner=Handle;
        cache=sandbox;
        probe=()=>false;
        discover=()=>new List<string>();
        int downloads=0;
        download=(stage,report,token)=>{
            Interlocked.Increment(ref downloads);
            Installer.Download(stage,report,token);
        };
        Scan(null);Pump();
        Checks.Assert(mode==Mode.Install && downloads==0 && marks[5].Text=="未确认",
            "hidden UI uses verified cache despite failed optional website probe");
        File.Delete(cache.Target);
        Watch();Pump();
        Checks.Assert(mode==Mode.Install && downloads==1 && File.Exists(cache.Target),
            "hidden UI repairs a removed installer without a button click");
        File.Delete(cache.Target);
        download=(stage,report,token)=>{
            report(Phase.Downloading,5);
            if(!token.WaitHandle.WaitOne(5000))throw new Exception("cancel did not arrive");
            token.ThrowIfCancellationRequested();
        };
        Scan(null);
        var until=DateTime.UtcNow.AddSeconds(8);
        while(mode!=Mode.Stop && DateTime.UtcNow<until){Application.DoEvents();Thread.Sleep(10);}
        Checks.Assert(mode==Mode.Stop,"hidden UI offers cancellation");
        Act();Pump();
        Checks.Assert(mode==Mode.Retry && !File.Exists(cache.Target),"UI cancellation leaves no package");
        var installed=OfficialClient.Candidates();
        if(installed.Count==0)return;
        discover=()=>installed;
        probe=()=>true;
        Scan(null);Pump();
        Checks.Assert(client!=null && (mode==Mode.Launch||mode==Mode.Observe),
            "hidden UI detects an installed launcher without execution");
        // Force a stale stamp with a test-owned file, leaving the real install untouched.
        string marker=Path.Combine(Path.GetDirectoryName(cache.Target),"stamp.txt");
        File.WriteAllText(marker,"before");
        fileStamp=new FileStamp(marker);
        File.Delete(marker);
        Watch();Pump();
        Checks.Assert(fileStamp.Same() && marks[1].Text=="已核验",
            "changed launcher stamp causes fresh signature verification");
        if(mode==Mode.Launch){
            client=null;
            waitUntil=DateTime.UtcNow.AddMinutes(1);
            SetMode(Mode.Waiting);
            Watch();Pump();
            Checks.Assert(client!=null && mode==Mode.Observe && launchRequests==1,
                "simulated wizard completion requests one verified launch (test stub only)");
            Watch();Pump();
            Checks.Assert(launchRequests==1,"no repeated auto-start during subsequent checks");
        }
        Checks.Assert(!Visible,"UI stayed invisible");
    }
    void Picture(string folder,string name)
    {
        IntPtr owner=Handle;
        foreach(Control child in Controls){IntPtr handle=child.Handle;}
        using(var bmp=new Bitmap(Width,Height)){
            DrawToBitmap(bmp,new Rectangle(0,0,Width,Height));
            bmp.Save(Path.Combine(folder,name+".png"));
        }
    }
    internal void Preview(string folder)
    {
        Row(5,"可连接","官网可访问，游戏服务器状态以微端为准",green);
        Report(Phase.Downloading,45);Picture(folder,"downloading");
        progress.Width=0;Prepared("preview");Picture(folder,"preview");
        ShowClient(new Observations{Lobby=true,Battle=true});Picture(folder,"installed");
        ShowClient(new Observations{Lobby=true});Picture(folder,"updating");
        ShowClient(new Observations{Lobby=true,Battle=true,Active="战斗程序"});Picture(folder,"running");
    }
#endif
}
