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

[assembly: AssemblyTitle("Desert31 · V26 本地大厅")]
[assembly: AssemblyDescription("本地人机、经典仓库和 V26 组件检查。")]
[assembly: AssemblyCompany("Desert31 contributors")]
[assembly: AssemblyVersion("1.4.0.2")]

internal sealed class Assistant : Form
{
    readonly Color bg=Color.FromArgb(17,26,37), card=Color.FromArgb(28,43,58),
        light=Color.FromArgb(242,246,247), faint=Color.FromArgb(177,195,211),
        green=Color.FromArgb(114,225,193),gold=Color.FromArgb(255,193,102);
    readonly Label[] marks=new Label[8], lines=new Label[8];
    readonly System.Windows.Forms.Timer poll=new System.Windows.Forms.Timer{Interval=3000};
    Label status,info;
    Button action,select,rescan;
    Panel progress;
    enum Mode { Busy, Stop, Retry, Install, Launch, Observe, Waiting, Play, Pick, StopCheck }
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
    Func<string,CancellationToken,Lobby> preflight=(root,token)=>Lobby.Find(root,null,token);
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
        Text="Desert31  ·  V26 本地大厅";
        ClientSize=new Size(704,614);StartPosition=FormStartPosition.CenterScreen;
        FormBorderStyle=FormBorderStyle.FixedSingle;MaximizeBox=false;BackColor=bg;ForeColor=light;
        AutoScaleMode=AutoScaleMode.None;DoubleBuffered=true;
        TextAt("DESERT31    /    组件检查",48,17,430,25,14,gold,true);
        TextAt("死亡沙漠  ·  变异战",46,40,471,45,29,light,true);
        var version=TextAt("1 名玩家  +  15 名人机     /     1.4 RC2",399,45,276,32,14,faint,false);
        version.TextAlign=ContentAlignment.MiddleRight;
        string[] names={"运行环境","官方微端","官方安装包","本机组件","启动状态","4399 官网","V26 组件","人机策略"};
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
        TextAt("已固定普通变异战  /  死亡沙漠  /  16 人。请在仓库选择出战背包。",29,491,645,32,14,light,false);
        Link("4399 官网",29,OfficialClient.Home);
        Link("微端直下",174,OfficialClient.Download);
        Link("安装指南",313,OfficialClient.Guide);
        Link("地图资料",457,OfficialClient.Map);
        Link("官方客服",600,OfficialClient.Help);
        TextAt("程序内置 U4200 权重。官方微端无法提供 V26 本地房间和配套游戏资源。",29,572,646,27,13,faint,false);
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
        Row(0,"可用",Inspection.EnvironmentInfo(),green);
        Row(1,"检查中","查找启动器并核对 Windows 签名与发布者",gold);
        Row(2,"待检查","先检查 V26，再按需从 4399 下载微端",faint);
        Row(3,"待检查","检查官方微端的安装内容和战斗文件",faint);
        Row(4,"待检查","检测同一安装目录下运行的程序",faint);
        Row(5,"检查中","测试官网连接，不影响其他项目",gold);
        Row(6,"待检查","需要已有的 V26 五地图版或全资源版",faint);
        Row(7,"待检查","从本地房间清单识别实际使用的策略",faint);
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
        select.Enabled=rescan.Enabled=next!=Mode.Busy && next!=Mode.Stop && next!=Mode.StopCheck;
        chooseLobby.Visible=next!=Mode.Pick;
        chooseLobby.Enabled=select.Enabled && client!=null && next!=Mode.Pick;
        select.Width=next==Mode.Pick?251:110;
        action.Enabled=next!=Mode.Busy && next!=Mode.Observe && next!=Mode.Waiting;
        switch(next){
            case Mode.Play: action.Text=lobby!=null&&lobby.MissingModel?"补权重并进入本地大厅":"进入本地大厅";break;
            case Mode.Pick: action.Text="选择已有的 V26 组件";break;
            case Mode.StopCheck: action.Text="取消校验";break;
            case Mode.Stop: action.Text="取消下载";break;
            case Mode.Retry: action.Text="重新检查并准备";break;
            case Mode.Install: action.Text="安装并打开官方微端";break;
            case Mode.Launch: action.Text="打开微端准备战斗组件";break;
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
        SetState("安装包已准备好","按官方向导安装和更新，退出微端后点「重新自检」。安装程序无法补充 V26 房间。",true);
        SetMode(Mode.Install);
    }
    void ModelStatus()
    {
        if(modelVerified)Row(7,"已核验","内置 U4200 推理自检通过，尚未接入房间",green);
        else Row(7,"未接入","微端不提供 V26 本地战斗模块",faint);
    }
    void ShowClient(Observations live)
    {
        Row(1,"已核验","WDlauncher.exe    ·    数字签名和发布者匹配",green);
        Row(2,"可跳过","已有官方微端，无需下载或重装",faint);
        bool seen=live.Lobby && live.Battle;
        Row(3,seen?"已发现":"待更新",
            "微端文件"+(live.Lobby?"已发现":"未识别")+"    /    战斗"+(live.Battle?"已发现":"未识别")+"    ·    完整性由微端检查",seen?green:gold);
        if(lobby==null || lobby.Root==null){
            Row(6,"未发现","选择 V26 里的 2016组件 文件夹或其上级目录",gold);
            ModelStatus();
        }else if(lobby.Ready){
            Row(6,"已识别","V26 本地房间    ·    "+lobby.BattleVersion+" 战斗组件已核验",green);
            Row(7,lobby.MissingModel?"待补齐":"可用",
                lobby.Enhanced?(lobby.MissingModel?"已核验内置权重，点击主按钮补齐":"U4200    ·    15 席推理自检通过"):"大厅内置人机    ·    此版本未接入 U4200",lobby.MissingModel?gold:green);
        }else{
            Row(6,"未就绪","V26 或战斗组件未通过检查",gold);
            Row(7,"待检测","暂时无法确认房间使用的策略",faint);
        }
        if(live.Running||live.Unknown){
            Row(4,live.Running?"运行中":"未确认",live.Running?"检测到"+live.Active+"，不要同时打开两个大厅":"无法确认进程是否已退出",gold);
            SetMode(Mode.Observe);action.Text="等待微端退出";
            SetState("请先完成更新并退出官方微端","准备好战斗组件后，关闭官方窗口并点「重新自检」。本地人机只在 V26 房间中运行。",false);
            launchedUntil=DateTime.MinValue;
            return;
        }
        if(DateTime.UtcNow<launchedUntil){
            Row(4,"启动中","已请求打开微端，等待进程",gold);
            SetState("正在等待官方窗口","请在微端内登录和更新，然后退出并重新自检。",true);
            SetMode(Mode.Observe);
            return;
        }
        Row(4,"未运行","当前未发现运行中的官方微端",green);
        if(lobby==null||lobby.Root==null){
            SetMode(Mode.Pick);
            SetState("还缺 V26 本地组件","仓库已可用。开局需已安装的 V26 五地图版或全资源版。官方微端无法提供这部分文件。",false);
        }else if(lobby.Ready){
            SetMode(Mode.Play);
            SetState("本地房间可用",lobby.MissingModel?"点击后仅补齐本地房间缺失的 U4200 权重，不覆盖已有文件。":
                "将打开以前的自制 V26 大厅。点「单机服」创建房间，再点「开始游戏」。",true);
        }else if(lobby.NeedsBattle){
            SetMode(Mode.Launch);
            SetState("需要兼容的战斗组件","在官方微端内登录并正常更新。完成后退出并重新自检。仅支持匹配的 994_64 或 21_64。",false);
        }else{
            SetMode(Mode.Pick);
            SetState("本地组件未通过检查",lobby.Error,false);
        }
    }
    void PickLobby()
    {
        if(working)return;
        poll.Stop();
        using(var dlg=new FolderBrowserDialog{Description="选择 V26 五地图或全资源目录，也可以直接选择 2016组件。",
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
        Row(6,"检查中","检查 V26、AI 和官方战斗组件",gold);
        SetState("正在检查 V26 组件","仅核对已有文件。不会下载第三方游戏资源或登录账号。",true);
        var result=await Task.Run(()=>Lobby.Find(chosenRoot,path,token));
        token.ThrowIfCancellationRequested();
        if(closing)return;
        lobby=result;
#if !TEST
        if(lobby.Ready && chosenRoot!=null)lobby.Remember();
#endif
    }

    internal Func<string> Selection=()=>new Gear().Encode();
    internal Func<bool,string,string> Exchange;
    internal bool CanPlay {get{return mode==Mode.Play;}}
    internal bool InRoom {get{return lobbyWork!=null;}}
    internal string Summary {
        get{
            if(CanPlay && status.Text=="已返回配装仓库")return info.Text;
            if(CanPlay)return "V26 已就绪    /    "+lobby.BattleVersion+"    /    "+(lobby.MissingModel?"待补齐 U4200 权重":lobby.Label);
            return status.Text;
        }
    }
    internal string ShortAction {get{return CanPlay?action.Text:"查看组件";}}
    internal void Prepare(){IntPtr h=Handle;Scan(null);}
    internal void StartRoom(){if(!working && CanPlay)Play();}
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
        SetState("正在核验本地文件","校验通过后会带上当前背包，打开自制的 V26 本地大厅。",true);
        try{
            var config=Selection();
            string result=await Task.Run(()=>room.Open(path,source.Token,config,()=>{
                Invoke((Action)(()=>{
                    SetMode(Mode.Busy);action.Text="本地大厅运行中";
                    SetState("V26 自制大厅运行中","在「个人仓库」点「搜索武器 / 配装」可调整装备。关闭本地大厅后回到这里。",true);
                }));
            },(edit,data)=>(string)Invoke(Exchange,edit,data)));
            if(closing)return;
            lobby.MissingModel=false;
            SetMode(Mode.Play);
            SetState("已返回配装仓库",result,true);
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

    async void Scan(string selected)
    {
        if(working)return;
        poll.Stop();ReleaseWizard();
        client=package=null;lobby=null;launchedUntil=DateTime.MinValue;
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
            Lobby local=null;
            var result=await Task.Run(()=>{
                IEnumerable<string> paths=selected==null?(IEnumerable<string>)discover():new[]{selected};
                return Inspection.Scan(paths,cache,download,
                    (s,n)=>updates.Report(Tuple.Create(s,n)),token,()=>{
                        // The official installer does not provide a local room.
                        // Do not download it on a machine missing both components.
                        local=preflight(chosenRoot,token);
                        return local.NeedsBattle;
                    });
            });
            token.ThrowIfCancellationRequested();
            if(closing)return;
            progress.Width=0;
            if(result.Client==null && result.Package==null){
                Missing();
                Row(2,"未下载","微端不能补齐 V26，先选择已有的本地房间",gold);
                Row(6,"未就绪","需要 V26 本地房间和配套资源",gold);
                ModelStatus();
                SetMode(Mode.Pick);
                SetState("未找到可用的 V26 本地房间",local.Error??
                    "目前只能配装。若已安装 V26，请选「2016组件」目录。仅安装官方微端仍无法开局。",false);
                return;
            }
            fileStamp=new FileStamp(result.Client??result.Package);
            if(local!=null){
                Row(6,"已识别","已找到 V26，待核对官方战斗组件",green);
                Row(7,"待接入",local.Label,faint);
            }
            if(result.Client!=null){
                client=result.Client;
                await CheckLobby(client,token);
                if(closing)return;
                ShowClient(result.Live);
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
        if(mode==Mode.StopCheck && lobbyWork!=null){lobbyWork.Cancel();SetMode(Mode.Busy);return;}
        if(mode==Mode.Stop && scanToken!=null){
            SetMode(Mode.Busy);action.Text="正在取消…";scanToken.Cancel();return;
        }
        if(working)return;
        if(mode==Mode.Retry){Scan(client);return;}
        if(mode==Mode.Pick){PickLobby();return;}
        if(mode==Mode.Play){Play();return;}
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
                }else{client=found;fileStamp=new FileStamp(found);await CheckLobby(found,CancellationToken.None);
                    if(!closing)ShowClient(await Task.Run(()=>Observations.Read(found)));}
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
                if(!closing && !live.Running && !live.Unknown && mode==Mode.Observe && DateTime.UtcNow>=launchedUntil)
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
    internal void ExerciseLobby(string root,string path)
    {
        IntPtr owner=Handle;
        probe=()=>true;
        chosenRoot=root;
        Scan(path);Pump();
        Checks.Assert(mode==Mode.Play && lobby!=null && lobby.Ready,"local AI launch button requires a compatible lobby and official client");
        Picture(AppDomain.CurrentDomain.BaseDirectory,"verified-local");
        Act();Pump();
        Checks.Assert(mode==Mode.Play && status.Text=="已返回配装仓库" && info.Text=="V26_ROOM_OK" && launchRequests==0 && !Visible,
            "local profile and room validated without starting any game or server");
        chosenRoot=AppDomain.CurrentDomain.BaseDirectory;
        Scan(path);Pump();
        Checks.Assert(mode==Mode.Pick && !lobby.Ready && !Visible,"missing local installation never redirects to official multiplayer");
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
        Scan(null);Pump();
        Checks.Assert(mode==Mode.Pick && downloads==0 && client==null && package==null && !CanPlay,
            "no client or room: no installer download, no false play state");
        preflight=(root,token)=>new Lobby{Root=root,NeedsBattle=true,Enhanced=true};
        chosenRoot=null;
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
        Checks.Assert(client!=null && (mode==Mode.Pick||mode==Mode.Play||mode==Mode.Launch||mode==Mode.Observe),
            "hidden UI detects an installed launcher without execution");
        // Force a stale stamp with a test-owned file, leaving the real install untouched.
        string marker=Path.Combine(Path.GetDirectoryName(cache.Target),"stamp.txt");
        File.WriteAllText(marker,"before");
        fileStamp=new FileStamp(marker);
        File.Delete(marker);
        Watch();Pump();
        Checks.Assert(fileStamp.Same() && marks[1].Text=="已核验",
            "changed launcher stamp causes fresh signature verification");
        if(mode==Mode.Pick||mode==Mode.Launch||mode==Mode.Play){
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
        client="preview";ShowClient(new Observations{Lobby=true,Battle=true});Picture(folder,"installed");
        lobby=new Lobby{Root="example",BattleVersion="994_64",Enhanced=true};
        ShowClient(new Observations{Lobby=true,Battle=true});Picture(folder,"local");
        lobby=new Lobby{Root="example",BattleVersion="994_64",Enhanced=false};
        ShowClient(new Observations{Lobby=true,Battle=true});Picture(folder,"builtin");
        lobby=new Lobby{Root="example",NeedsBattle=true,Error="未找到与 V26 匹配的官方战斗组件。"};
        ShowClient(new Observations{Lobby=true});Picture(folder,"updating");
        ShowClient(new Observations{Lobby=true,Battle=true,Active="战斗程序"});Picture(folder,"running");
    }
#endif
}
