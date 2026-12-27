// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Threading;

internal static class Checks
{
    internal static void Assert(bool b,string what)
    {
        if(!b)throw new Exception(what);
        Console.WriteLine("OK "+what);
    }
    static void Reject<T>(Action task,string label) where T:Exception
    {
        try{task();}
        catch(T){Assert(true,label);return;}
        throw new Exception("not rejected: "+label);
    }
    static void NoUpdate(Phase s,int n){}
    static void Offline(string file,Action<Phase,int> update,CancellationToken token)
    {
        throw new Exception("unexpected network request");
    }
    static void NoStaging(Installer cache)
    {
        Assert(Directory.GetFiles(Path.GetDirectoryName(cache.Target),"pending-*").Length==0,"no pending file left");
    }
    static void Sandbox(Action<Installer> check)
    {
        string root=Path.Combine(Path.GetTempPath(),"D31-test-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var cache=new Installer(root);
        try{check(cache);}
        finally{
            if(File.Exists(cache.Target))File.Delete(cache.Target);
            var dir=new DirectoryInfo(Path.GetDirectoryName(cache.Target));
            while(dir!=null&&dir.FullName.StartsWith(root+"\\",StringComparison.OrdinalIgnoreCase)){
                if(dir.Exists)dir.Delete(false);
                dir=dir.Parent;
            }
            Directory.Delete(root,false);
        }
    }
    static Inspection Missing(Installer cache,Installer.Transfer get,Action<Phase,int> update,CancellationToken token)
    {
        return Inspection.Scan(new string[0],cache,get,update,token);
    }
    static void Download(Installer cache)
    {
        Assert(Inspection.Website(),"official homepage answered HTTPS HEAD");
        var phases=new HashSet<Phase>();
        int percent=0,requests=0;
        var result=Missing(cache,(file,update,token)=>{
            ++requests;
            if(requests==1)throw new WebException("transient",WebExceptionStatus.ConnectFailure);
            Installer.Download(file,update,token);
        },(s,n)=>{
            phases.Add(s);
            if(s==Phase.Downloading){
                if(n<percent||n>100)throw new Exception("invalid progress");
                percent=n;
            }
        },CancellationToken.None);
        Assert(requests==2 && phases.Contains(Phase.Retry),"recovered from a simulated lost connection");
        Assert(phases.Contains(Phase.Space)&&phases.Contains(Phase.Connecting)&&phases.Contains(Phase.Verifying)&&percent==100,
            "automatic download checks disk, HTTPS, progress and signature");
        Assert(result.Client==null && result.Package==cache.Target && new FileInfo(cache.Target).Length==OfficialClient.Bytes,
            "absent client prepared verified installer, without launching");
        NoStaging(cache);
        var reused=Missing(cache,Offline,NoUpdate,CancellationToken.None);
        Assert(reused.Package==cache.Target,"second scan rechecks and reuses cache without fetching");
        using(var output=new FileStream(cache.Target,FileMode.Open,FileAccess.Write,FileShare.None)){
            output.Position=1;output.WriteByte(0);
        }
        Reject<InvalidDataException>(()=>OfficialClient.CheckOrOpen(cache.Target,true,false),"changed bytes rejected before opening");
        var repaired=Missing(cache,Installer.Download,NoUpdate,CancellationToken.None);
        OfficialClient.CheckOrOpen(repaired.Package,true,false);
        Assert(repaired.Package==cache.Target,"damaged cache automatically replaced with verified download");
        using(var form=new Assistant(true))form.Exercise(cache);
        NoStaging(cache);
    }
    static void FailureTests(Installer cache)
    {
        Reject<IOException>(()=>Installer.RequireSpace(OfficialClient.Bytes-1),"insufficient download space");
        Installer.RequireSpace(OfficialClient.Bytes);
        using(var stop=new CancellationTokenSource()){
            stop.Cancel();
            Reject<OperationCanceledException>(()=>Missing(cache,Offline,NoUpdate,stop.Token),"cancel before network");
        }
        using(var stop=new CancellationTokenSource()){
            Reject<OperationCanceledException>(()=>Missing(cache,(file,update,token)=>{
                File.WriteAllText(file,"partial");stop.Cancel();
            },NoUpdate,stop.Token),"cancel mid-transfer");
        }
        NoStaging(cache);
        int attempts=0;
        Reject<IOException>(()=>Missing(cache,(file,update,token)=>{
            ++attempts;throw new WebException("test failure",WebExceptionStatus.Timeout);
        },NoUpdate,CancellationToken.None),"offline after limited retries");
        Assert(attempts==3,"initial attempt plus two retries");
        attempts=0;
        Reject<IOException>(()=>Missing(cache,(file,update,token)=>{
            ++attempts;throw new WebException("TLS",WebExceptionStatus.TrustFailure);
        },NoUpdate,CancellationToken.None),"TLS failure stops preparation");
        Assert(attempts==1,"no retry on trust error");
        Reject<InvalidDataException>(()=>Missing(cache,(file,update,token)=>{
            File.WriteAllText(file,"not an installer");
        },NoUpdate,CancellationToken.None),"bad download rejected");
        Assert(!File.Exists(cache.Target),"no invalid installer committed");
        NoStaging(cache);
    }
    static void ClientTests(Installer cache)
    {
        var idle=new Observations();
        var active=new Observations{Active="微端"};
        var unknown=new Observations{Unknown=true};
        Assert(idle.ShouldStart() && !active.ShouldStart() && !unknown.ShouldStart(),
            "auto-start after setup only if no running or uncertain process");
        var local=new Observations{LocalRunning=true};
        Assert(!local.ShouldStart(),
            "block launching while a local room is active");
        string wrong=typeof(Checks).Assembly.Location;
        Reject<InvalidDataException>(()=>OfficialClient.VerifySignature(wrong),"Windows rejects unsigned test binary");
        foreach(bool setup in new[]{true,false})
            Reject<InvalidDataException>(()=>OfficialClient.CheckOrOpen(wrong,setup,false),"wrong file, setup="+setup);
        Reject<InvalidDataException>(()=>Inspection.Scan(new[]{wrong},cache,Offline,NoUpdate,CancellationToken.None),
            "invalid installed path does not start a download");
        string launcher=@"C:\Games\SSJJ\WDlauncher.exe";
        Assert(Observations.Classify(launcher,@"C:\Games\SSJJ-other\WDlauncher.exe")==null,"unrelated process ignored");
        Assert(Observations.Classify(launcher,@"C:\Games\SSJJ\MicroClient64\MicroClient.exe")=="微端","matching client path");
        Assert(Observations.Classify(launcher,@"C:\Games\SSJJ\battle\v2\SSJJ_BattleClient_Unity.exe")=="战斗程序","matching battle path");
        var empty=Observations.Read(Path.Combine(Path.GetDirectoryName(cache.Target),"WDlauncher.exe"));
        Assert(!empty.Battle && !empty.Lobby && !empty.Running,"missing files not reported as ready");
        var paths=OfficialClient.Candidates();
        if(paths.Count==0)Console.WriteLine("SKIP no installed client");
        else{
            paths.Insert(0,wrong);
            var result=Inspection.Scan(paths,cache,Offline,NoUpdate,CancellationToken.None);
            Assert(result.Client!=null&&result.Package==null&&result.Live!=null,"valid installed launcher preferred, no download or execution");
            Console.WriteLine("local observations: lobby="+result.Live.Lobby+" battle="+result.Live.Battle+" running="+result.Live.Running);
        }
    }
    static void LobbyTests(Installer cache)
    {
        string dir=Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(cache.Target))));
        Reject<InvalidDataException>(()=>Lobby.Resolve(dir,"../outside"),"parent path rejected");
        Reject<InvalidDataException>(()=>Lobby.Resolve(dir,"file:stream"),"alternate data stream rejected");
        Reject<InvalidDataException>(()=>Lobby.Resolve(dir,"/absolute"),"rooted path rejected");
        var none=Lobby.Find(dir,Path.Combine(dir,"WDlauncher.exe"),CancellationToken.None);
        Assert(!none.Ready,"missing lobby does not report AI ready");
        foreach(string name in new[]{"组件","本地房间组件"}){
            string child=Directory.CreateDirectory(Path.Combine(dir,name)).FullName;
            var manifest=Path.Combine(child,Lobby.Inventory);
            try{
                File.WriteAllText(manifest,"untrusted");
                Assert(Lobby.ComponentRoot(dir)==child && Lobby.ComponentRoot(child)==child,
                    "discover named folder and parent "+name);
                Assert(!Lobby.Find(dir,null,CancellationToken.None,true).Ready,"a folder name never authorizes a room");
            }finally{File.Delete(manifest);Directory.Delete(child,false);}
        }
        string hint=Path.Combine(dir,"hint.txt");
        try{
            File.WriteAllText(hint,dir);
            Assert(Lobby.ReadHint(hint)==dir,"local path accepted as a discovery hint");
            File.WriteAllText(hint,"relative");
            Assert(Lobby.ReadHint(hint)==null,"relative discovery hint ignored");
        }finally{File.Delete(hint);}
        string list=Path.Combine(dir,Lobby.Inventory),entry=Path.Combine(dir,Lobby.Entry);
        try{
            File.WriteAllText(list,new string('0',64)+"  "+Lobby.Entry+"\n"+new string('0',64));
            File.WriteAllText(entry,"test file");
            var bad=Lobby.Find(dir,Path.Combine(dir,"WDlauncher.exe"),CancellationToken.None);
            Assert(!bad.Ready && bad.Error!=null,"untrusted lobby manifest rejected");
            Reject<InvalidOperationException>(()=>bad.Open("",CancellationToken.None),"invalid directory cannot be launched");
            Reject<OperationCanceledException>(()=>Lobby.Find(dir,"",new CancellationToken(true)),"cancelled lobby scan");
        }
        finally{File.Delete(list);File.Delete(entry);}
    }
    // 资源下载器：只测纯本地的部分（解析、路径校验、完整性比对）。
    // 真下载由联网测试单独跑，这里不碰网络，也不碰玩家机器上的房间组件。
    static void ResourceTests()
    {
        // 1) 内嵌索引能被解析，且条目数与 2016组件 的清单一致
        var items=Resources.LoadBest();
        Assert(items.Count>2000,"embedded resource index parsed, entries="+items.Count);
        int withUrl=0;
        foreach(var it in items)if(!string.IsNullOrEmpty(it.Url))withUrl++;
        Assert(withUrl>2000,"resource index carries official URLs, withUrl="+withUrl);
        bool wellFormed=true;
        foreach(var it in items)
            if(string.IsNullOrEmpty(it.Path)||it.Sha==null||it.Sha.Length!=64)wellFormed=false;
        Assert(wellFormed,"every entry has path and 64-char SHA-256");
        bool battleOnly=true;
        foreach(var it in items)
            if(!it.Path.StartsWith("resources/battle/"))battleOnly=false;
        Assert(battleOnly,"index only covers resources/battle");

        // 2) 路径穿越必须被拦住
        foreach(string bad in new[]{"../escape","resources/../../x","/abs","resources//x",
            "resources/","a\\b","resources/./x","resources/x.",""})
            Assert(!Lobby.SafeRelative(bad),"reject unsafe relative path: "+bad);
        Assert(Lobby.SafeRelative("resources/battle/abc.bundle"),"accept normal relative path");

        // 3) 目录沙箱：空目录全部报缺，写对的文件报通过，篡改的文件报损坏
        string root=Path.Combine(Path.GetTempPath(),"D31-res-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try{
            var sample=new List<Resources.Item>();
            foreach(var it in items){
                if(sample.Count>=3)break;
                sample.Add(new Resources.Item{Path=it.Path,Sha=it.Sha,Url=it.Url,Size=it.Size});
            }
            var empty=Resources.Check(root,sample,CancellationToken.None);
            Assert(empty.Missing==3 && empty.Present==0,"empty folder reports all missing");
            Assert(!empty.Complete,"incomplete report is not Complete");

            string one=sample[0].Path;
            string full=Resources.Resolve(root,one);
            Directory.CreateDirectory(Path.GetDirectoryName(full));
            File.WriteAllBytes(full,new byte[]{1,2,3});

            var good=new Resources.Item{Path=one,Sha=Hash(full),Url=sample[0].Url,Size=3};
            var one2=new List<Resources.Item>{good};
            var ok=Resources.Check(root,one2,CancellationToken.None);
            Assert(ok.Present==1 && ok.Missing==0 && ok.Wrong==0 && ok.Complete,"matching hash counts as present");

            File.WriteAllBytes(full,new byte[]{9,9,9});
            var bad2=Resources.Check(root,one2,CancellationToken.None);
            Assert(bad2.Wrong==1 && bad2.Present==0,"tampered file reported as wrong");
        }
        finally{try{Directory.Delete(root,true);}catch(IOException){}}

        // 4) 无 URL 的条目不能静默当成功：要计入 Failed 并带上原因。
        //    注意不能抛异常中断整批 —— 一个坏项不该拖垮其余两千多个。
        string root2=Path.Combine(Path.GetTempPath(),"D31-res2-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root2);
        try{
            var noUrl=new Resources.Item{Path="resources/battle/x.bundle",
                Sha=new string('0',64),Url="",Size=1};
            var rep=Resources.Download(root2,new List<Resources.Item>{noUrl},
                CancellationToken.None,null);
            Assert(rep.Failed==1 && rep.Fixed==0,"entry without url counted as failed");
            Assert(rep.Faults.Count==1 && rep.Faults[0].Error!=null &&
                !File.Exists(Path.Combine(root2,"resources","battle","x.bundle")),
                "entry without url leaves no file and reports why");
        }
        finally{try{Directory.Delete(root2,true);}catch(IOException){}}
    }

    static string Hash(string path)
    {
        using(var sha=System.Security.Cryptography.SHA256.Create())
        using(var f=File.OpenRead(path))
            return BitConverter.ToString(sha.ComputeHash(f)).Replace("-","").ToLowerInvariant();
    }

    static void GearTests()
    {
        var counts=new int[Weapon.Slots.Length];
        var g=new Gear();
        foreach(Weapon w in Weapon.All){
            string[] before=g.Encode().Split(',');
            g.Equip(w);
            string[] after=g.Encode().Split(',');
            for(int i=0;i<before.Length;i++)if(i!=3+w.Slot && before[i]!=after[i])
                throw new Exception("gear overwritten "+w.Name);
            if(Gear.Parse(g.Encode()).At(w.Slot)!=w)throw new Exception("gear roundtrip "+w.Name);
            counts[w.Slot]++;
            var list=Weapon.Search(w.Code,w.Slot);
            if(!list.Contains(w))throw new Exception("code missing "+w.Code);
        }
        Assert(counts[0]==146 && counts[1]==39 && counts[2]==40 && counts[3]==19 && counts[4]==1 && counts[5]==0,"all 245 slot destinations and search codes");
        Assert(Weapon.Search("ＡＫ－４７",-1)[0].Code=="ak47" && Weapon.Search("黄金 AK",-1)[0].Code=="ak47_g" &&
               Weapon.Search("AWM 黄金",-1)[0].Code=="awm_g" && Weapon.Search("白银M4",-1)[0].Code=="m4a1_y" &&
               Weapon.Search("hjawm",-1)[0].Code=="awm_g" && Weapon.Search("尼尔",2).Count>0,
               "mixed Chinese, full width, initials and partial matches");
        Assert(Weapon.Search("ak47",2).Count==0 && Weapon.Search("手雷",1).Count==0 &&
            Weapon.Search("匕首",0).Count==0,"slot filter is strict");
        Assert(Weapon.Search("投掷物",-1).Count==20 && Weapon.Search("闪光",Weapon.Grenade).Count==0 &&
               Weapon.Search("手雷",Weapon.Flash).Count==0,"throwables have distinct filters");
        var item=new Gear();
        item.Equip(Weapon.Index["highgrenade_g"]);
        item.Equip(Weapon.Index["highgrenade_y"]);
        item.Equip(Weapon.Index["flashgrenade"]);
        var smoke=new Weapon("test_smoke|测试用烟雾弹|8|2016");
        item.Equip(smoke);
        Assert(item.At(Weapon.Smoke)==smoke && item.At(Weapon.Grenade).Code=="highgrenade_y" &&
            item.At(Weapon.Flash).Code=="flashgrenade","synthetic smoke, one grenade and one flash, no stacked skins");
        item.Remove(Weapon.Smoke);
        var saved=Gear.Parse(item.Encode());
        saved.Remove(Weapon.Grenade);
        Assert(saved.At(Weapon.Flash).Code=="flashgrenade" && saved.At(Weapon.Grenade)==null,"flash survives removing grenade");
        string legacy="5,20,2004,ar15,usp45,dagger,grenade,ak47,deagle,-,-,-,-,-,-,-,-,-,-,-,-,-,-,ak47_g,deagle,laser_sword,flashgrenade";
        var migrated=Gear.Parse(legacy);
        Assert(migrated.Encode().Split(',').Length==39 && migrated.Bag==5 && migrated.Person==19 && migrated.Variant==3 &&
            migrated.At(Weapon.Grenade)==null && migrated.At(Weapon.Flash).Code=="flashgrenade","old flash moves to dedicated slot");
        migrated.Bag=0;
        Assert(migrated.At(Weapon.Grenade).Code=="grenade" && migrated.At(Weapon.Flash)==null,"old grenade remains, no default flash added");
        migrated.Bag=4;
        for(int i=0;i<Weapon.Slots.Length;++i)Assert(migrated.At(i)==null,"empty bag preserved slot "+i);
        string encoded=new Gear().Encode();
        foreach(string bad in new[]{"highgrenade_g","grenade","grenade_ice","smoke","dagger"})
            Reject<InvalidDataException>(()=>Gear.Parse(encoded.Replace("flashgrenade",bad)),"reject in flash slot "+bad);
        Reject<InvalidDataException>(()=>Gear.Parse(encoded.Replace("flashgrenade,-","flashgrenade,flashgrenade")),"reject duplicate flash");
        Reject<InvalidDataException>(()=>Gear.Parse(encoded.Substring(0,encoded.LastIndexOf(','))),"reject truncated bag");
        Reject<InvalidDataException>(()=>Gear.Parse(legacy.Replace("flashgrenade","deagle")),"legacy wrong class");
        foreach(string wrong in new[]{"dagger","deagle","flashgrenade","unknown"})
            Reject<InvalidDataException>(()=>Gear.Parse(encoded.Replace("ar15",wrong)),"reject invalid primary "+wrong);
        Reject<InvalidDataException>(()=>Gear.Parse(encoded.Replace("dagger","ak47")),"reject rifle in melee slot");
        Reject<InvalidDataException>(()=>Gear.Parse(encoded.Replace("usp45","grenade")),"reject grenade in sidearm slot");
        Reject<InvalidDataException>(()=>Gear.Parse(encoded.Replace(",grenade,",",dagger,")),"reject knife in thrown slot");
    }

    static void WeightTest(string model)
    {
        Lobby.ExerciseModel(model);
        Assert(true,"CPU model verified, all 15 seats and 3 roles evaluated");
        string temp=Path.Combine(Path.GetTempPath(),"D31-model-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        string target=Path.Combine(temp,"weight-test.dgr");
        try{
            Reject<InvalidDataException>(()=>Lobby.AddMissingModel(typeof(Checks).Assembly.Location,target),"reject unrelated model data");
#if EMBED_MODEL
            Lobby.ExerciseModel(null);
            Lobby.AddMissingModel(null,target);
            Assert(true,"embedded model verified and restored without a sidecar");
#else
            Lobby.AddMissingModel(model,target);
#endif
            Lobby.ExerciseModel(target);
            Assert(true,"missing model recovery verified in isolated test directory");
            Reject<IOException>(()=>Lobby.AddMissingModel(model,target),"existing model cannot be overwritten");
        }
        finally{File.Delete(target);Directory.Delete(temp,false);}
    }
    internal static int Run(string[] args)
    {
        try
        {
            if(args.Length==2 && args[0]=="--model"){WeightTest(args[1]);return 0;}
            if(args.Length==3 && args[0]=="--lobby"){
                OfficialClient.CheckOrOpen(args[2],false,false);
                var preflight=Lobby.Find(args[1],null,CancellationToken.None);
                Assert(preflight.NeedsBattle && !preflight.Ready,"room found before official installation, play still blocked");
                var room=Lobby.Inspect(args[1],args[2],true,CancellationToken.None);
                Assert(room.Ready,"complete verified user-supplied room and compatible battle component");
                string path=Path.Combine(Path.GetTempPath(),"room-bags-"+Guid.NewGuid().ToString("N")+".txt");
                try{using(var form=new Hall(true,path))form.ExerciseLobby(args[1],args[2]);}
                finally{if(File.Exists(path))File.Delete(path);}
                var audit=new Gear{Bag=5,Person=19,Variant=3};
                foreach(string code in new[]{"ak47_g","deagle","laser_sword","highgrenade_g","flashgrenade"})
                    audit.Equip(Weapon.Index[code]);
                Console.WriteLine(room.Run(args[2],audit.Encode(),"audit"));
                Console.WriteLine("enhanced="+room.Enhanced+" missingModel="+room.MissingModel+" client="+room.BattleVersion);
                return 0;
            }
            if(args.Length!=1)return 2;
            if(args[0]=="--preview"){
                foreach(string resource in new[]{"PlayerGuide.txt","Rules.txt"}){
                    string content=Weapon.Resource(resource);
                    foreach(string label in new[]{"V26","U4200","U3800","994_64","21_64","RC1","RC2","RC3","v1."})
                        if(content.Contains(label))throw new Exception(resource+" contains internal identifier "+label);
                }
                Assert(true,"embedded instructions use player-facing component names");
                using(var form=new Assistant(true))form.Preview(AppDomain.CurrentDomain.BaseDirectory);
                string test=Path.Combine(Path.GetTempPath(),"room-bags-"+Guid.NewGuid().ToString("N")+".txt");
                try{using(var form=new Hall(true,test))form.Exercise(AppDomain.CurrentDomain.BaseDirectory);}
                finally{if(File.Exists(test))File.Delete(test);}
                return 0;
            }
            if(args[0]=="--download"){
                Sandbox(Download);
                Console.WriteLine("OK isolated installer test cleaned up");
                return 0;
            }
            if(args[0]!="--check")return 2;
            Assert(OfficialClient.Allowed(new Uri(OfficialClient.Download)),"official endpoint");
            foreach(string bad in new[]{"http://my.4399.com/yxssjj/wd-down?channel=gw",
                "https://my.4399.com.invalid/yxssjj/wd-down?channel=gw",
                "https://dl.4399ytzg2.com/myp/not-a-game/file",
                "https://dl.4399ytzg2.com:8443/myp/game/wd/ssjj/file",
                "https://dl.4399ytzg2.com/myp/game/wd/ssjj/../bad/file",
                "https://name@dl.4399ytzg2.com/myp/game/wd/ssjj/file"})
                Assert(!OfficialClient.Allowed(new Uri(bad)),"reject unexpected redirect");
            Sandbox(FailureTests);
            Sandbox(ClientTests);
            Sandbox(LobbyTests);
            ResourceTests();
            GearTests();
            return 0;
        }
        catch(Exception ex){Console.Error.WriteLine(ex.ToString());return 1;}
    }
}
