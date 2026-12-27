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

[assembly: AssemblyTitle("Desert31 · 死亡沙漠")]
[assembly: AssemblyDescription("配装仓库、本地人机与官方微端助手。")]
[assembly: AssemblyCompany("Desert31 contributors")]
[assembly: AssemblyVersion("1.4.1.0")]

internal sealed class Assistant : Form
{
    readonly Color bg=Color.FromArgb(17,26,37), card=Color.FromArgb(28,43,58),
        light=Color.FromArgb(242,246,247), faint=Color.FromArgb(177,195,211),
        green=Color.FromArgb(114,225,193),gold=Color.FromArgb(255,193,102);
    readonly Label[] marks=new Label[8], lines=new Label[8];
    // 资源完整性单独一行，和顶部 8 行分开排（见构造函数里 525 那一行）。
    Label resMark, resLine;
    Button resBtn;
    Resources.Report pending;
    bool resBusy;
    readonly System.Windows.Forms.Timer poll=new System.Windows.Forms.Timer{Interval=3000};
    Label status,info;
    Button action,select,rescan;
    Panel progress;
    enum Mode { Busy, Stop, Retry, Install, Launch, Observe, Waiting, Play, Online, StopCheck }
    Mode mode;
    string client,package,chosenRoot;
    Lobby lobby;
    Button chooseLobby;
    CancellationTokenSource lobbyWork;
    Process wizard;
    bool working,modelVerified=false;
    volatile bool closing;
    FileStamp fileStamp;
    DateTime missingSince;
    int networkCheck;
    Func<List<string>> discover=OfficialClient.Candidates;
    Installer cache=Installer.ForUser();
    Func<string,CancellationToken,Lobby> preflight=(root,token)=>Lobby.Find(root,null,token,true);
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
        Text="Desert31  ·  组件检查";
        ClientSize=new Size(704,614);StartPosition=FormStartPosition.CenterScreen;
        FormBorderStyle=FormBorderStyle.FixedSingle;MaximizeBox=false;BackColor=bg;ForeColor=light;
        AutoScaleMode=AutoScaleMode.None;DoubleBuffered=true;
        TextAt("DESERT31    /    组件检查",48,17,430,25,14,gold,true);
        TextAt("死亡沙漠  ·  变异战",46,40,471,45,29,light,true);
        var players=TextAt("本地房间    /    1 名玩家 + 15 名 AI",399,45,276,32,14,faint,false);
        players.TextAlign=ContentAlignment.MiddleRight;
        string[] names={"运行环境","官方微端","官方安装包","战斗组件","启动状态","4399 官网","房间组件","本地 AI"};
        int[] rowOrder={0,2,3,4,5,1,6,7};
        for(int i=0;i<names.Length;i++)
        {
            int y=103+rowOrder[i]*28;
            TextAt(names[i],47,y,107,30,15,light,true);
            marks[i]=TextAt("",155,y,78,30,14,faint,true);
            lines[i]=TextAt("",233,y,432,30,14,faint,false);
        }
        progress=new Panel {Location=new Point(28,325),Size=new Size(0,3),BackColor=green};Controls.Add(progress);
        status=TextAt("",29,338,646,35,20,green,true);
        info=TextAt("",29,374,646,48,14,light,false);
        action=Btn("正在检查",28,434,269,51,true,Act);
        select=Btn("选择微端",309,434,110,51,false,Choose);
        chooseLobby=Btn("选择组件",431,434,129,51,false,PickLobby);
        rescan=Btn("重新自检",572,434,104,51,false,()=>Scan(client));
        TextAt("本地 AI 需要房间组件和官方战斗组件。官方在线使用你自己的账号和装备。",29,491,645,32,14,light,false);
        // 资源完整性：替换掉原来那行「AI 权重已内置…」的静态提示，
        // 改为可点击的检查/补齐入口。1.4.0 起助手能按清单补齐缺失的战斗资源。
        TextAt("游戏资源",47,525,107,30,15,light,true);
        resMark=TextAt("待检查",155,525,78,30,14,faint,true);
        resLine=TextAt("按清单核对 2016组件 里的战斗资源",233,525,300,30,14,faint,false);
        resBtn=Btn("检查资源",539,521,135,32,false,CheckResources);
        Link("4399 官网",29,OfficialClient.Home);
        Link("微端直下",174,OfficialClient.Download);
        Link("安装指南",313,OfficialClient.Guide);
        Link("地图资料",457,OfficialClient.Map);
        Link("官方客服",600,OfficialClient.Help);
        ResetRows();
        SetMode(Mode.Busy);
        poll.Tick+=delegate{Watch();};
        FormClosing+=delegate(object sender,FormClosingEventArgs e) {
            closing=true;poll.Stop();
            if(lobbyWork!=null){
                lobbyWork.Cancel();
                if(e.CloseReason==CloseReason.UserClosing){e.Cancel=true;Hide();}
            }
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
        bool supported=Inspection.RuntimeReady();
        Row(0,supported?"可用":"待检查",supported?"Windows 64 位    ·    .NET Framework 已就绪":"请通过 Windows 更新检查运行环境",supported?green:gold);
        Row(1,"检查中","查找启动器并核对 Windows 签名与发布者",gold);
        Row(2,"待检查","缺少微端时从 4399 下载并核验安装程序",faint);
        Row(3,"待检查","检查官方微端的安装内容和战斗文件",faint);
        Row(4,"待检查","检测同一安装目录下运行的程序",faint);
        Row(5,"检查中","测试官网连接，不影响其他项目",gold);
        Row(6,"待检查","检查本地房间组件和配套资源",faint);
        Row(7,"待检查","检查内置模型和 15 个电脑席位",faint);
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
        // 资源检查/补齐期间，轮询和三秒自检会反复调用 SetMode，
        // 不能让它把资源页面的按钮和提示冲掉。
        if(resBusy && next!=Mode.StopCheck && next!=Mode.Busy)return;
        mode=next;
        select.Enabled=rescan.Enabled=next!=Mode.Busy && next!=Mode.Stop && next!=Mode.StopCheck;
        chooseLobby.Enabled=select.Enabled;
        if(resBtn!=null)resBtn.Enabled=!resBusy && lobby!=null && lobby.Root!=null;
        action.Enabled=next!=Mode.Busy && next!=Mode.Observe && next!=Mode.Waiting;
        switch(next){
            case Mode.Play: action.Text=lobby!=null&&lobby.MissingModel?"补权重并进入本地大厅":"进入本地大厅";break;
            case Mode.Online: action.Text="启动官方微端";break;
            case Mode.StopCheck: action.Text="取消校验";break;
            case Mode.Stop: action.Text="取消下载";break;
            case Mode.Retry: action.Text="重新检查并准备";action.Tag=null;break;
            case Mode.Install: action.Text="安装并启动官方微端";break;
            case Mode.Launch: action.Text="打开官方微端更新";break;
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
        Row(2,"已核验","13.2 MiB    ·    文件大小、摘要与数字签名均匹配",green);
        ShowRoom();
        SetState("微端安装包已就绪",HasRoom?
            "按向导完成安装，登录微端并更新。退出微端后会自动复查本地房间。":
            "按向导安装后可登录官方游戏。官方在线不使用本地 AI 和配装，安装微端不会补齐房间组件。",true);
        SetMode(Mode.Install);
    }

    bool HasRoom {get{return lobby!=null && (lobby.Ready || lobby.NeedsBattle);}}
    void ShowRoom()
    {
        if(HasRoom){
            Row(6,"已核验","本地房间组件与配套资源已通过检查",green);
            if(!lobby.Enhanced)Row(7,"房间自带","此房间使用自带人机，不加载内置模型",faint);
            else if(lobby.MissingModel)Row(7,"待补齐","内置权重有效，进入本地大厅时可补齐",gold);
            else Row(7,"已核验","15 席推理自检通过，仅在本地房间生效",green);
        }else{
            bool invalid=lobby!=null && lobby.Error!=null;
            Row(6,invalid?"未通过":"未发现",invalid?lobby.Error:"已有房间时，点「选择组件」指定原来的文件夹",gold);
            if(modelVerified)Row(7,"已核验","内置权重自检通过，尚未接入本地房间",green);
            else Row(7,"未接入","需要完整的本地房间组件",faint);
        }
    }

    void ShowClient(Observations live)
    {
        Row(1,"已核验","WDlauncher.exe    ·    数字签名和发布者匹配",green);
        Row(2,"可跳过","已找到官方微端，无需重装",faint);
        ShowRoom();
        if(lobby!=null && lobby.Ready)Row(3,"已核验","官方战斗组件与本地房间匹配",green);
        else if(HasRoom)Row(3,live.Battle?"不匹配":"缺少","请在官方微端完成更新，退出后会重新检查",gold);
        else Row(3,live.Battle?"已发现":"待更新",live.Battle?
            "检测到战斗文件，缺少房间组件，无法核对兼容性":"首次登录后由官方微端按需更新",live.Battle?faint:gold);
        if(live.LocalRunning){
            Row(4,"运行中","已检测到本地大厅或对局",gold);
            SetMode(Mode.Observe);action.Text="等待本地大厅退出";
            SetState("本地大厅已打开","请切回原来的窗口继续。关闭本地大厅后将自动复查。",false);
            return;
        }
        if(live.Running||live.Unknown){
            Row(4,live.Running?"运行中":"未确认",live.Running?"检测到"+live.Active+"，请使用已打开的窗口":"暂时无法确认微端是否已退出",gold);
            SetMode(Mode.Observe);action.Text=live.Running?"微端运行中":"等待确认";
            if(live.Running)SetState("官方微端正在运行",HasRoom?
                "在线游戏请在微端内操作。要进入本地 AI 房间，请完成更新并退出微端，助手会自动复查。":
                "请在官方窗口登录，进入大厅选择当前开放的地图和模式。官方在线不使用本地 AI 或配装。",true);
            else SetState("正在确认微端状态","确认官方窗口已关闭，程序会自动重新检查。",false);
            launchedUntil=DateTime.MinValue;
            return;
        }
        if(DateTime.UtcNow<launchedUntil){
            Row(4,"启动中","已请求打开微端，等待进程",gold);
            SetState("正在等待官方窗口","请在微端内登录和更新。官方在线不使用本地 AI 或配装。",true);
            SetMode(Mode.Observe);
            return;
        }
        Row(4,"未运行","当前未发现运行中的微端或本地大厅",green);
        if(!HasRoom){
            SetMode(Mode.Online);
            bool invalid=lobby!=null && lobby.Error!=null;
            SetState(invalid?"房间组件未通过检查":"未找到本地房间组件",invalid?
                lobby.Error+" 仍可启动官方微端玩在线游戏。":
                "可直接启动官方微端玩在线游戏。已有本地房间的玩家请点「选择组件」。官方在线不带本地 AI。",false);
        }else if(lobby.Ready){
            SetMode(Mode.Play);
            SetState("本地房间可用",lobby.MissingModel?"点击后仅补齐本地房间缺失的 AI 权重，不覆盖已有文件。":
                "打开本地大厅，点「单机服」→「创建房间」→「开始游戏」。",true);
        }else{
            SetMode(Mode.Launch);
            SetState("官方战斗组件缺失或不匹配","请在官方微端完成更新，退出后会自动复查。如仍不匹配，暂时只能玩官方在线游戏。",false);
        }
    }
    void PickLobby()
    {
        if(working)return;
        poll.Stop();
        using(var dlg=new FolderBrowserDialog{Description="选择已有的本地房间组件文件夹，里面应有「清单.sha256」。也可以选择其上级目录。",
            ShowNewFolderButton=false}){
            if(dlg.ShowDialog(this)==DialogResult.OK){
                chosenRoot=dlg.SelectedPath;
                Scan(client);return;
            }
        }
        if(client!=null || package!=null)poll.Start();
    }

    async Task CheckLobby(string path,CancellationToken token)
    {
        Row(6,"检查中","核对清单、配套资源和官方战斗组件",gold);
        SetState("正在校验本地房间组件","仅核对已有文件。不会下载第三方游戏资源或登录账号。",true);
        var result=await Task.Run(()=>Lobby.Find(chosenRoot,path,token,true));
        token.ThrowIfCancellationRequested();
        if(closing)return;
        lobby=result;
#if !TEST
        if(chosenRoot!=null)lobby.Remember();
#endif
        // 组件就绪后自动跑一次资源完整性检查，别让玩家点两次。
        if(lobby.Ready)Invoke((Action)AutoCheckResources);
    }

    void AutoCheckResources()
    {
        if(closing || resBusy || lobby==null || !lobby.Ready)return;
        SetRes("待检查","按清单核对 2016组件 里的战斗资源",faint);
        resBtn.Text="检查资源";
        CheckResources();
    }

    internal Func<string> Selection=()=>new Gear().Encode();
    internal Func<bool,string,string> Exchange;
    internal bool CanPlay {get{return mode==Mode.Play;}}
    internal bool InRoom {get{return lobbyWork!=null;}}
    internal string Summary {
        get{
            if(CanPlay && status.Text=="已返回配装仓库")return info.Text;
            if(mode==Mode.Online || mode==Mode.Install || mode==Mode.Launch)
                return status.Text+"    ·    官方在线不使用本地 AI";
            if(CanPlay)return "房间组件已就绪    /    "+(lobby.MissingModel?"可补齐 AI 权重":lobby.Label);
            return status.Text;
        }
    }
    internal string ShortAction {get{return CanPlay?action.Text:"检查本地组件";}}
    internal string OfficialAction {
        get{
            if(mode==Mode.Install)return "安装并启动微端";
            if(mode==Mode.Online || mode==Mode.Launch || mode==Mode.Play)return "启动官方微端";
            if(mode==Mode.Stop)return "查看下载进度";
            if(mode==Mode.Waiting)return "查看安装进度";
            if(mode==Mode.Observe)return "查看运行状态";
            return "查看微端状态";
        }
    }
    internal void Official(string displayedAction)
    {
        // A click intended to view progress must never start the installer or a game.
        if(closing || working || displayedAction!=OfficialAction)return;
        if(mode==Mode.Play)SetMode(Mode.Online);
        if(mode==Mode.Online || mode==Mode.Launch || mode==Mode.Install)Act();
    }
    internal void Prepare(){IntPtr h=Handle;Scan(null);}
    internal void StartRoom(){if(!closing && !working && CanPlay)Play();}
    internal void Shutdown(){
        closing=true;poll.Stop();
        if(scanToken!=null)scanToken.Cancel();
        if(lobbyWork!=null)lobbyWork.Cancel();
        ReleaseWizard();
    }
    async void Play()
    {
        working=true;poll.Stop();
        var source=new CancellationTokenSource();
        lobbyWork=source;
        var room=lobby;string path=client;
        SetMode(Mode.StopCheck);
        SetState("正在核验本地文件","校验通过后会带上当前背包，打开本地大厅。",true);
        try{
            var config=Selection();
            string result=await Task.Run(()=>room.Open(path,source.Token,config,()=>{
                Invoke((Action)(()=>{
                    SetMode(Mode.Busy);action.Text="本地大厅运行中";
                    SetState("本地大厅运行中","在「个人仓库」点「搜索武器 / 配装」可调整装备。关闭本地大厅后回到这里。",true);
                }));
            },(edit,data)=>(string)Invoke(Exchange,edit,data)));
            if(closing)return;
            lobby.MissingModel=false;
            SetMode(Mode.Play);
            SetState("已返回配装仓库",result,true);
            poll.Start();
        }
        catch(OperationCanceledException){if(!closing)Fail("已取消校验","未开始对局。");}
        catch(Exception ex){if(!closing)Fail("未能运行本地大厅",ex.Message);}
        finally{lobbyWork=null;source.Dispose();working=false;if(closing)Close();}
    }

    void Fail(string title,string text)
    {
        poll.Stop();
        progress.Width=0;
        SetState(title,text,false);
        SetMode(Mode.Retry);
    }

    // ---- 游戏资源检查与补齐 ----
    //
    // 依据是随包内嵌的 res_index.jsonl：2016组件\resources\battle 下 2650 个
    // bundle 的 SHA-256，其中 2644 个带官方 cdn.4399ssjj.com 的下载地址。
    // 只补缺失或校验不过的，已有文件一律不动。
    void SetRes(string mark,string text,Color col)
    {
        if(resMark==null)return;
        resMark.Text=mark;resMark.ForeColor=col;
        if(text!=null)resLine.Text=text;
    }

    async void CheckResources()
    {
        if(resBusy || working || lobby==null || lobby.Root==null){
            if(lobby==null || lobby.Root==null)
                SetState("先选定房间组件","资源检查需要已识别的 2016组件 目录。",false);
            return;
        }
        resBusy=true;poll.Stop();
        var source=new CancellationTokenSource();
        scanToken=source;                       // 复用取消通道，关闭窗口时能中断
        var token=source.Token;
        try{
            List<Resources.Item> items;
            try{items=Resources.LoadBest();}
            catch(Exception ex){SetRes("无法检查",ex.Message,gold);return;}
            SetRes("检查中","逐项核对 "+items.Count+" 个资源文件",gold);
            SetState("正在核对游戏资源","只读取本地文件并比对 SHA-256，不会改动任何已有文件。",true);
            progress.Width=0;

            var report=await Task.Run(()=>Resources.Check(lobby.Root,items,token));
            if(closing)return;
            if(report.Missing==0 && report.Wrong==0){
                pending=null;
                SetRes("完整",report.Present+" / "+report.Total+" 全部匹配",green);
                resBtn.Text="复查资源";
                SetState("游戏资源完整","所有战斗资源都已通过校验，可以直接进入对局。",true);
                SetMode(Mode.Play);
                return;
            }

            pending=report;
            long mb=(report.NeedBytes+1048575)/1048576;
            int bad=report.Missing+report.Wrong;
            SetRes("缺 "+bad,"缺 "+report.Missing+"    损坏 "+report.Wrong+"    约 "+mb+" MB",gold);
            resBtn.Text="补齐 "+bad+" 个";
            int noUrl=0;
            foreach(var f in report.Faults)if(string.IsNullOrEmpty(f.Url))noUrl++;
            SetState("有 "+bad+" 个资源需要补齐",
                noUrl>0?("其中 "+noUrl+" 个没有官方下载地址，需要用完整包补齐，助手不会伪造。"):
                        ("将从 4399 官方 CDN 下载约 "+mb+" MB，逐项校验 SHA-256。已有文件不会覆盖。"),false);
            SetMode(Mode.Retry);
            action.Text="补齐游戏资源";
            action.Tag="resources";
        }catch(OperationCanceledException){if(!closing)SetRes("已取消","资源检查被取消，未做任何改动",faint);}
        catch(Exception ex){if(!closing){SetRes("检查失败",ex.Message,gold);SetState("资源检查未完成",ex.Message,false);}}
        finally{resBusy=false;scanToken=null;source.Dispose();if(!closing)poll.Start();}
    }

    async void FixResources()
    {
        if(pending==null || resBusy)return;
        var fault=pending.Faults;
        int total=fault.Count;
        resBusy=true;poll.Stop();
        var source=new CancellationTokenSource();
        lobbyWork=source;                       // 复用房间取消通道
        var token=source.Token;
        working=true;
        try{
            SetMode(Mode.StopCheck);
            SetRes("下载中","准备从官方 CDN 补齐 "+total+" 个文件",gold);
            SetState("正在补齐游戏资源","可以随时取消。已下好的部分会保留，下次继续。",true);
            progress.Width=0;

            var last=new DateTime();
            var report=await Task.Run(()=>Resources.Download(lobby.Root,fault,token,
                (n,all,got,need)=>{
                    if((DateTime.UtcNow-last).TotalMilliseconds<120 && n<all)return;
                    last=DateTime.UtcNow;
                    int pct=need>0?(int)(got*100/need):(n*100/Math.Max(all,1));
                    Invoke((Action)(()=>{
                        if(closing)return;
                        progress.Width=Math.Max(0,Math.Min(648,pct*648/100));
                        SetRes("下载中",n+" / "+all+"     "+(got/1048576)+" / "+((need+1048575)/1048576)+" MB",green);
                    }));
                }));
            if(closing)return;
            progress.Width=648;
            int ok=report.Fixed, bad=report.Failed;
            pending=null;
            if(bad==0){
                SetRes("完整","已补齐 "+ok+" 个，全部通过 SHA-256 校验",green);
                resBtn.Text="复查资源";
                SetState("游戏资源已补齐","可以进入对局了。若之后官方更新了资源，重新检查即可。",true);
                SetMode(Mode.Play);
            }else{
                var first=report.Faults.Count>0?report.Faults[0]:null;
                SetRes("缺 "+bad,"已补 "+ok+"    仍失败 "+bad,gold);
                resBtn.Text="重试补齐";
                SetState("还有 "+bad+" 个没成功",
                    first!=null?("首个失败："+first.Path+"    "+first.Error):"可再次点击重试，或改用完整包。",false);
                SetMode(Mode.Retry);
                action.Text="重试补齐";
                action.Tag="resources";
            }
        }catch(OperationCanceledException){
            if(!closing){
                SetRes("已取消","下载已取消，已完成的文件保留",faint);
                SetState("已取消补齐","再次点击可以继续，已完成的部分不会重下。",false);
                SetMode(Mode.Retry);action.Text="继续补齐";action.Tag="resources";
            }
        }catch(Exception ex){
            if(!closing){SetRes("补齐失败",ex.Message,gold);SetState("补齐未完成",ex.Message,false);
                SetMode(Mode.Retry);action.Text="重试补齐";action.Tag="resources";}
        }finally{lobbyWork=null;source.Dispose();resBusy=false;working=false;
            if(!closing){poll.Start();progress.Width=0;}}
    }

    async void Scan(string selected)
    {
        if(working || closing)return;
        poll.Stop();ReleaseWizard();
        client=package=null;lobby=null;launchedUntil=DateTime.MinValue;
        fileStamp=null;missingSince=DateTime.MinValue;
        working=true;ResetRows();SetMode(Mode.Busy);CheckNetwork();
        Lobby local=null;
        var source=new CancellationTokenSource();
        scanToken=source;
        var token=source.Token;
        IProgress<Tuple<Phase,int>> updates=new Progress<Tuple<Phase,int>>(p=>{
            if(!closing && scanToken==source && !token.IsCancellationRequested){
                if(lobby==null && local!=null){lobby=local;ShowRoom();}
                Report(p.Item1,p.Item2);
            }
        });
        try{
#if EMBED_MODEL
            if(!modelVerified){
                try{
                    await Task.Run(()=>Lobby.ExerciseModel(null),token);
                    if(closing)return;
                    modelVerified=true;
                }
                catch(OperationCanceledException){throw;}
                catch(Exception){
                    if(closing)return;
                    Row(7,"未通过","内置模型读取失败",gold);
                    Fail("内置权重校验失败","请从本项目发布页重新下载完整的 EXE。");
                    return;
                }
            }
#endif
            var result=await Task.Run(()=>{
                IEnumerable<string> paths=selected==null?(IEnumerable<string>)discover():new[]{selected};
                return Inspection.Scan(paths,cache,download,
                    (s,n)=>updates.Report(Tuple.Create(s,n)),token,()=>local=preflight(chosenRoot,token));
            });
            token.ThrowIfCancellationRequested();
            if(closing)return;
            progress.Width=0;
            fileStamp=new FileStamp(result.Client??result.Package);
            if(local!=null){
                lobby=local;
#if !TEST
                if(chosenRoot!=null)lobby.Remember();
#endif
            }
#if !TEST
            if(selected!=null && result.Client!=null)Lobby.RememberPath(Lobby.LauncherHint,result.Client);
#endif
            if(result.Client!=null){
                client=result.Client;
                await CheckLobby(client,token);
                if(closing)return;
                var live=await Task.Run(()=>Observations.Read(client),token);
                if(closing)return;
                ShowClient(live);
            }else Prepared(result.Package);
            poll.Start();
        }
        catch(Exception ex){
            if(closing)return;
            if(local!=null){lobby=local;ShowRoom();Missing();}
            if(token.IsCancellationRequested){
                Missing();Row(2,"已取消","临时下载不会用作安装包",gold);
                Fail("已取消自动下载","可以选择已安装的微端，或点击「重新自检」再试。");
            }else if(local!=null){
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
    async Task OpenClient()
    {
        string path=client;
        SetMode(Mode.Busy);
        SetState("正在检查并启动官方微端","启动前再次核对签名和运行状态。",true);
        bool issued=false;
        var live=await Task.Run(()=>{
            var state=Observations.Read(path);
            if(closing || !state.ShouldStart())return state;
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
        if(mode==Mode.StopCheck && lobbyWork!=null){lobbyWork.Cancel();SetMode(Mode.Busy);return;}
        if(mode==Mode.Stop && scanToken!=null){
            SetMode(Mode.Busy);action.Text="正在取消…";scanToken.Cancel();return;
        }
        if(working)return;
        if(mode==Mode.Retry){
            // 主按钮在资源场景下切换成「补齐游戏资源」，别和普通重试混在一起。
            if(action.Tag as string == "resources"){FixResources();return;}
            Scan(client);return;
        }
        if(mode==Mode.Play){Play();return;}
        bool install=mode==Mode.Install;
        if(install && !fileStamp.Same()){Scan(null);return;}
        if(!install && mode!=Mode.Launch && mode!=Mode.Online)return;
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
                }else{client=found;fileStamp=new FileStamp(found);await CheckLobby(found,CancellationToken.None);
                    if(!closing)await OpenClient();}
            }else await OpenClient();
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
                if(!closing && !live.LocalRunning && !live.Running && !live.Unknown && mode==Mode.Observe && DateTime.UtcNow>=launchedUntil)
                    await CheckLobby(path,CancellationToken.None);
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
                if(installing)SetState("正在等待安装结果","如已取消安装，请点「重新自检」。安装在其他位置时，请点「选择微端」。",false);
                else if(package!=null && !fileStamp.Same()){poll.Stop();retry=true;}
                return;
            }
            client=found;fileStamp=new FileStamp(found);
            await CheckLobby(found,CancellationToken.None);
            if(closing)return;
            if(installing)await OpenClient();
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
    internal void ExerciseLobby(string root,string path)
    {
        IntPtr owner=Handle;
        probe=()=>true;
        chosenRoot=root;
        Scan(path);Pump();
        Checks.Assert(mode==Mode.Play && lobby!=null && lobby.Ready,"local AI launch button requires a compatible lobby and official client");
        Checks.Assert(!Summary.Contains(lobby.BattleVersion) && !Summary.Contains("U4200"),"compatibility checks remain internal");
        Picture(AppDomain.CurrentDomain.BaseDirectory,"verified-local");
        Act();Pump();
        Checks.Assert(mode==Mode.Play && status.Text=="已返回配装仓库" && info.Text=="ROOM_OK" && launchRequests==0 && !Visible,
            "local profile and room validated without starting any game or server");
        chosenRoot=AppDomain.CurrentDomain.BaseDirectory;
        Scan(path);Pump();
        Checks.Assert(mode==Mode.Online && !lobby.Ready && !Visible && launchRequests==0,"missing local installation never auto-launches official multiplayer");
        Official("查看下载进度");Pump();
        Checks.Assert(launchRequests==0,"stale progress click ignored");
        Official(OfficialAction);Pump();
        Checks.Assert(mode==Mode.Observe && launchRequests==1 && !CanPlay,"explicit online button requests signed launcher only (stub)");
        Watch();Pump();
        Checks.Assert(launchRequests==1,"no duplicate official request");
        launchedUntil=DateTime.MinValue;Watch();Pump();
        Checks.Assert(mode==Mode.Online && !CanPlay,"online quit triggers a fresh local check");
    }
    internal void Exercise(Installer sandbox)
    {
        IntPtr owner=Handle;
        cache=sandbox;
        probe=()=>false;
        discover=()=>new List<string>();
        chosenRoot=AppDomain.CurrentDomain.BaseDirectory;
        int downloads=0;
        download=(stage,report,token)=>{
            Interlocked.Increment(ref downloads);
            Installer.Download(stage,report,token);
        };
        File.Delete(cache.Target);
        Scan(null);Pump();
        Checks.Assert(mode==Mode.Install && downloads==1 && client==null && package==cache.Target && !CanPlay &&
            !HasRoom && launchRequests==0 && chooseLobby.Enabled && !Visible,
            "clean machine downloads official installer only, no auto-run or false AI-ready state");
        Picture(AppDomain.CurrentDomain.BaseDirectory,"clean-install");
        preflight=(root,token)=>new Lobby{Root=root,NeedsBattle=true,Enhanced=true};
        chosenRoot=null;
        Scan(null);Pump();
        Checks.Assert(mode==Mode.Install && downloads==1 && marks[5].Text=="未确认",
            "hidden UI uses verified cache despite failed optional website probe");
        File.Delete(cache.Target);
        Watch();Pump();
        Checks.Assert(mode==Mode.Install && downloads==2 && File.Exists(cache.Target),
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
        Checks.Assert(client!=null && (mode==Mode.Online||mode==Mode.Play||mode==Mode.Launch||mode==Mode.Observe),
            "hidden UI detects an installed launcher without execution");
        // Force a stale stamp with a test-owned file, leaving the real install untouched.
        string marker=Path.Combine(Path.GetDirectoryName(cache.Target),"stamp.txt");
        File.WriteAllText(marker,"before");
        fileStamp=new FileStamp(marker);
        File.Delete(marker);
        Watch();Pump();
        Checks.Assert(fileStamp.Same() && marks[1].Text=="已核验",
            "changed launcher stamp causes fresh signature verification");
        if(mode==Mode.Online||mode==Mode.Launch||mode==Mode.Play){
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
    internal void PreviewState(bool local)
    {
        modelVerified=true;
        client="preview";
        lobby=local?new Lobby{Root="example",BattleVersion="994_64",Enhanced=true}:new Lobby();
        ShowClient(new Observations{Lobby=true,Battle=true});
    }
    internal void Preview(string folder)
    {
        modelVerified=true;
        Row(5,"可连接","官网可访问，游戏服务器状态以微端为准",green);
        Report(Phase.Downloading,45);Picture(folder,"downloading");
        progress.Width=0;Prepared("preview");Picture(folder,"preview");
        PreviewState(false);Picture(folder,"installed");
        ShowClient(new Observations{LocalRunning=true});
        Checks.Assert(!CanPlay && mode==Mode.Observe && !action.Enabled,"local process blocks a second launch");
        ShowClient(new Observations{Unknown=true});
        Checks.Assert(!CanPlay && mode==Mode.Observe && !action.Enabled,"unknown process status blocks launch");
        lobby=new Lobby{Root="example",BattleVersion="994_64",Enhanced=true};
        ShowClient(new Observations{Lobby=true,Battle=true});Picture(folder,"local");
        lobby=new Lobby{Root="example",BattleVersion="994_64",Enhanced=false};
        ShowClient(new Observations{Lobby=true,Battle=true});Picture(folder,"builtin");
        lobby=new Lobby{Root="example",NeedsBattle=true,Error="官方战斗组件缺失或不匹配。"};
        ShowClient(new Observations{Lobby=true});Picture(folder,"updating");
        Checks.Assert(!CanPlay && mode==Mode.Launch,"missing battle files cannot trigger local play");
        ShowClient(new Observations{Lobby=true,Battle=true,Active="战斗程序"});Picture(folder,"running");
    }
#endif
}
