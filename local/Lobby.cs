// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Desert31;

// Recognize existing, user-supplied room installations. No game data or client
// is included. Do not write back to the original room or replace its weights.
internal sealed class Lobby
{
    internal const string Entry="双击开始.exe";
    internal const string Inventory="清单.sha256";
    const string Kit=@"V26本地房间\2016组件";
    // The existing installation has its own pinned FP16 file. The local host embeds a separate FP32 model.
    const string Model="server/desert31.fp16.dgr";
    const int OriginalModelBytes=5252488;
    const string Host="server/SSJJLocalServer.Lobby.exe";
    const string Runtime="runtime/python.exe";
    const string BaseCore="e6d9d57850fe44b816b5205d69013972f3c7d7248419026c1882b8bb0d5ad9b7";
    const string PreviousAiCore="97ef551dc85f8ad6c887973535475354f4db827792b9502a052d4d86b517833d";
    const string AiCore="75a9db4d2d2a228d0479dea6180d513d4ff0640434c89206b449ec8ab6ed89b1";
    internal string Root, BattleVersion, Error;
    internal bool Enhanced, NeedsBattle;
    internal bool Ready { get {return Root!=null && BattleVersion!=null && Error==null;} }
    internal string Label { get {return "1–4 切武器  /  G 丢枪  /  B 换包或职业";} }

    static string Home
    {
        get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Desert31-U4200-Test");}
    }
    static string SavedPath { get{return Path.Combine(Home,"local-lobby.txt");} }
    // A remembered path is only a discovery hint. Recheck the actual file on every start.
    internal static string LauncherHint { get{return Path.Combine(Home,"launcher.txt");} }
    internal static string ExecutableFolder { get{return AppDomain.CurrentDomain.BaseDirectory;} }

    internal static string ComponentRoot(string dir)
    {
        if(File.Exists(Path.Combine(dir,Inventory)))return dir;
        foreach(string child in new[]{"组件","本地房间组件",@"本地房间\组件","2016组件"})
            if(File.Exists(Path.Combine(dir,child,Inventory)))return Path.Combine(dir,child);
        return Path.Combine(dir,Kit);
    }
    // Locate the room component this copy carries, without needing a launcher yet.
    // Returns null when the package ships no component (then bulk is the only fallback).
    internal static string FindComponent(string root)
    {
        try{
            foreach(string dir in new[]{root,Path.Combine(root,Kit)}){
                string candidate=ComponentRoot(dir);
                if(File.Exists(Path.Combine(candidate,Inventory)))return candidate;
            }
        }catch(Exception){}
        return null;
    }
    static bool Candidate(string dir)
    {
        try{return OfficialClient.LocalPath(dir) && File.Exists(Path.Combine(ComponentRoot(dir),Inventory));}
        catch(Exception){return false;}
    }

    internal static IEnumerable<string> Folders(string app,string saved)
    {
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var above=new DirectoryInfo(app).Parent;
        foreach(string root in new[]{saved,app,above==null?null:above.FullName,Home,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Downloads"),
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)})
        {
            if(String.IsNullOrWhiteSpace(root))continue;
            foreach(string child in new[]{"","本地房间","V26五地图","V26-Desert31","生死狙击","V26"})
            {
                string dir=Path.Combine(root,child);
                if(seen.Add(dir)&&Candidate(dir))yield return dir;
            }
        }
    }

    static string Previous()
    {
        string path=ReadHint(SavedPath);
        return Candidate(path)?path:null;
    }

    internal static string ReadHint(string file)
    {
        try{
            var f=new FileInfo(file);
            if(f.Exists && f.Length<=2048 && (f.Attributes&FileAttributes.ReparsePoint)==0){
                string path=File.ReadAllText(f.FullName,Encoding.UTF8).Trim();
                if(OfficialClient.LocalPath(path))return path;
            }
        }catch(Exception){}
        return null;
    }

    internal void Remember()
    {
        if(!Ready && !NeedsBattle)return;
        RememberPath(SavedPath,Root);
    }

    internal static void RememberPath(string file,string path)
    {
        try{
            Directory.CreateDirectory(Home);
            if((File.GetAttributes(Home)&FileAttributes.ReparsePoint)!=0)return;
            if(File.Exists(file) && (File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0)return;
            string tmp=Path.Combine(Home,Guid.NewGuid().ToString("N")+".tmp");
            try{
                using(var f=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                    var bytes=Encoding.UTF8.GetBytes(path);
                    f.Write(bytes,0,bytes.Length);
                }
                if(File.Exists(file))File.Replace(tmp,file,null);else File.Move(tmp,file);
            }finally{if(File.Exists(tmp))File.Delete(tmp);}
        }catch(Exception){}
    }

    static string Digest(Stream stream)
    {
        using(var sha=SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","").ToLowerInvariant();
    }

    // 资源索引用的是相对路径，格式校验独立出来，下载器复用。
    internal static bool SafeRelative(string relative)
    {
        if(string.IsNullOrEmpty(relative))return false;
        if(relative.IndexOf('\\')>=0 || relative.StartsWith("/"))return false;
        foreach(string part in relative.Split('/'))
        {
            if(part.Length==0 || part=="." || part==".." || part.Trim()!=part ||
               part.EndsWith(".") || part.IndexOfAny(Path.GetInvalidFileNameChars())>=0)
                return false;
        }
        return true;
    }

    internal static string Resolve(string root,string relative)
    {
        if(!OfficialClient.LocalPath(root) || !Directory.Exists(root) ||
           (File.GetAttributes(root)&FileAttributes.ReparsePoint)!=0)
            throw new InvalidDataException("请选择本机上的实际目录。");
        string path=root;
        foreach(string part in relative.Split('/'))
        {
            if(part.Length==0 || part=="." || part==".." || part.Trim()!=part || part.EndsWith(".") ||
                part.IndexOfAny(Path.GetInvalidFileNameChars())>=0)
                throw new InvalidDataException("文件清单中的路径无效。");
            path=Path.Combine(path,part);
            if((File.Exists(path)||Directory.Exists(path)) && (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
                throw new InvalidDataException("文件指向外部链接，已中止。");
        }
        return path;
    }

    static byte[] Manifest(string root,string relative,out string digest)
    {
        string path=Resolve(root,relative);
        using(var file=File.OpenRead(path))
        {
            if(file.Length<80 || file.Length>8*1024*1024)throw new InvalidDataException("清单长度异常。");
            var bytes=new BinaryReader(file).ReadBytes((int)file.Length);
            using(var mem=new MemoryStream(bytes,false))digest=Digest(mem);
            return bytes;
        }
    }

    static Dictionary<string,string> Parse(byte[] bytes)
    {
        var entries=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        using(var r=new StringReader(Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF')))
        {
            string line;
            while((line=r.ReadLine())!=null)
            {
                if(line.Length<=66 || line.Substring(64,2)!="  ")throw new InvalidDataException("文件清单格式异常。");
                entries.Add(line.Substring(66).Replace('\\','/'),line.Substring(0,64).ToLowerInvariant());
            }
        }
        return entries;
    }

    static bool Matches(string path,string hash)
    {
        if(!File.Exists(path))return false;
        using(var input=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read))
            return Digest(input)==hash;
    }

    static string Compatible(string launcher,string root,Dictionary<string,string> index,CancellationToken token)
    {
        string client=Path.GetDirectoryName(launcher);
        foreach(string version in new[]{"994_64","21_64"})
        {
            var dir=Resolve(client,"battle/"+version);
            if(!Directory.Exists(dir))continue;
            string name=version+".sha256",digest;
            byte[] manifest=Manifest(root,name,out digest);
            if(index[name]!=digest)throw new InvalidDataException("本地大厅的战斗组件校验清单已变化。");
            var list=Parse(manifest);
            if(list.Count!=(version=="994_64"?221:222))continue;
            bool ok=true;
            foreach(var item in list)
            {
                token.ThrowIfCancellationRequested();
                if(!Matches(Resolve(dir,item.Key),item.Value)){ok=false;break;}
            }
            if(ok)return version;
        }
        return null;
    }

    // Reject additions to executable search directories before running the local lobby.
    static void CheckCodeFiles(string root,Dictionary<string,string> index,CancellationToken token)
    {
        var queue=new Queue<string>();
        queue.Enqueue("");
        while(queue.Count!=0){
            string prefix=queue.Dequeue();
            string dir=prefix==""?root:Resolve(root,prefix.TrimEnd('/'));
            foreach(string entry in Directory.EnumerateFileSystemEntries(dir)){
                token.ThrowIfCancellationRequested();
                string rel=prefix+Path.GetFileName(entry);
                var attrs=File.GetAttributes(entry);
                if((attrs&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("组件目录包含链接。");
                if((attrs&FileAttributes.Directory)!=0){
                    if(prefix=="" && (rel=="resources"||rel=="layout"))continue;
                    queue.Enqueue(rel+"/");continue;
                }
                if(index.ContainsKey(rel)||rel==Inventory)continue;
                string ext=Path.GetExtension(entry).ToLowerInvariant();
                if(ext==".exe"||ext==".pyd"||ext==".dll"||ext==".py"||ext==".pyw"||ext==".pyc"||
                   ext=="._pth"||ext==".pth"||ext==".zip"||ext==".config"||ext==".swf"||
                   prefix.StartsWith("runtime/",StringComparison.OrdinalIgnoreCase)||prefix.StartsWith("display/",StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("组件目录中有清单外的程序，请选择完整且未经改动的组件文件夹。");
            }
        }
    }

    static string Component(string key)
    {
        if(key==Model)return "房间权重";
        if(key.StartsWith("resources/"))return "游戏资源";
        if(key.StartsWith("runtime/"))return "运行环境";
        if(key.StartsWith("display/"))return "大厅显示组件";
        if(key.StartsWith("server/"))return "房间服务组件";
        return "本地房间组件";
    }

    internal static Lobby Inspect(string root,string launcher,bool deep,CancellationToken token)
    {
        var l=new Lobby{Root=Path.GetFullPath(ComponentRoot(root))};
        string pin;
        byte[] data=Manifest(l.Root,Inventory,out pin);
        if(pin==PreviousAiCore)
            throw new InvalidDataException("此房间组件与内置 AI 不匹配。请使用原来的启动程序，不要覆盖权重。");
        l.Enhanced=pin==AiCore;
        if(!l.Enhanced && pin!=BaseCore)
            throw new InvalidDataException("未识别房间组件。请选择原有组件中包含「清单.sha256」的文件夹。");
        var entries=Parse(data);
        if(entries.Count!=(l.Enhanced?3608:3607)||!entries.ContainsKey("armory_lab.py")||
           !entries.ContainsKey(Runtime)||!entries.ContainsKey(Host))throw new InvalidDataException("组件清单不完整。");
        if(!l.Enhanced)throw new InvalidDataException("本地修订需要配套的 AI 房间组件，请选择原来的完整文件夹。");
        CheckUpdate();
        if(deep)CheckCodeFiles(l.Root,entries,token);
        foreach(var item in entries)
        {
            token.ThrowIfCancellationRequested();
            string path=Resolve(l.Root,item.Key);
            if(item.Key==Model && l.Enhanced && !File.Exists(path)){
                throw new InvalidDataException("原组件缺少权重文件。请选择完整的本地房间组件。");
            }
            if(!File.Exists(path))throw new InvalidDataException(Component(item.Key)+"缺少文件，请检查房间组件是否完整。");
            if((deep||item.Key=="armory_lab.py"||item.Key==Host||item.Key==Model||item.Key==Runtime) &&
               !Matches(path,item.Value))
                throw new InvalidDataException(Component(item.Key)+"校验未通过。请保留原文件，选择完整的房间组件。");
        }
        if(l.Enhanced){
            if(entries[Model]!="451e2fd1711df012b44674b9998dc944ba09319124bfbc1a9669b06d8f250a2b")
                throw new InvalidDataException("权重与房间组件不匹配。");
            using(var original=File.OpenRead(Resolve(l.Root,Model)))
                if(original.Length!=OriginalModelBytes)throw new InvalidDataException("组件文件长度不匹配。");
        }
        if(launcher!=null)l.BattleVersion=Compatible(launcher,l.Root,entries,token);
        if(l.BattleVersion==null){l.NeedsBattle=true;l.Error="官方战斗组件缺失或与本地房间不匹配。";}
        return l;
    }

    internal static Lobby Find(string selected,string launcher,CancellationToken token,bool deep=false)
    {
        var dirs=selected==null?Folders(ExecutableFolder,Previous()):new[]{selected};
        Lobby first=null, builtin=null;
        foreach(string root in dirs)
        {
            token.ThrowIfCancellationRequested();
            Lobby test;
            try{
                if(!Candidate(root))throw new InvalidDataException("在所选目录中找不到房间组件清单。");
                test=Inspect(root,launcher,deep,token);
            }
            catch(OperationCanceledException){throw;}
            catch(InvalidDataException ex){test=new Lobby{Root=root,Error=ex.Message};}
            catch(Exception){test=new Lobby{Root=root,Error="无法完整读取房间组件，请确认文件可用且未被占用。"};}
            if(test.Ready || (launcher==null && test.NeedsBattle)){
                if(test.Enhanced || selected!=null)return test;
                if(builtin==null)builtin=test;
                continue;
            }
            if(first==null || test.NeedsBattle)first=test;
        }
        return builtin??first??new Lobby();
    }

    // A separate, verified local project supplies the host and its private data.
    static string ProjectRoot()
    {
        string hint=Resolve(ExecutableFolder,"房间目录.txt");
        if(File.Exists(hint)){
            string root=ReadHint(hint);
            if(root==null || !Directory.Exists(root))
                throw new InvalidDataException("房间目录.txt 应只写一行已有工程的本机绝对路径。");
            return Path.GetFullPath(root);
        }
        if(Directory.Exists(Path.Combine(ExecutableFolder,"server")))return ExecutableFolder;
        var parent=new DirectoryInfo(ExecutableFolder).Parent;
        return parent==null?ExecutableFolder:parent.FullName;
    }

    static FileStream OpenUpdate(string name,string expected)
    {
        string path=Resolve(ProjectRoot(),name=="RoomHost.exe"?
            "server/SSJJLocalServer.Desert31.exe":"work/bio.ini");
        if(!File.Exists(path))throw new InvalidDataException("缺少配套的 U5400 房间或规则。请按说明设置房间目录.txt。");
        var file=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        try{
            if(Digest(file)!=expected)throw new InvalidDataException("本地修订文件校验失败，请保留配套的房间程序和规则。");
            return file;
        }catch{file.Dispose();throw;}
    }
    internal static void CheckWeights()
    {
        string path=Resolve(ExecutableFolder,RoomPolicy.ModelName);
        var ai=RoomPolicy.Open(path,31,6,16);
        if(LocalRoom.Run(ai)!=60)throw new InvalidDataException("U5400 推理测试失败。");
    }

    internal static void CheckUpdate()
    {
        using(var host=OpenUpdate("RoomHost.exe",RoomPins.Host))
        using(var rules=OpenUpdate("bio.ini",RoomPins.Rules)){}
    }
    internal static void CheckUpdateModel()
    {
        // The graphical hall runs this probe before it ever builds a Lobby, so on a
        // fresh extraction the table still holds the placeholder paths shipped in the
        // ZIP and the host aborts with "invalid argument" style errors. Repair it first,
        // using the component this copy actually carries.
        EnsureAssets(FindComponent(ProjectRoot()));
        using(var host=OpenUpdate("RoomHost.exe",RoomPins.Host))
        using(var rules=OpenUpdate("bio.ini",RoomPins.Rules)){
#if PROJECT_HALL
            string bag=Path.GetTempFileName();
            try{
                File.WriteAllText(bag,"# lobby 6 31 1\n# limitNumber 16\n# ruleType 3\n# ruleValue 5\nak47\ndeagle\ndagger\n",Encoding.ASCII);
                var task=new ProcessStartInfo(host.Name,"0 0 --bio --map=31 --check --loadout=\""+bag+"\""){
                    CreateNoWindow=true,UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(host.Name),
                    RedirectStandardOutput=true,RedirectStandardError=true
                };
                using(var p=Process.Start(task)){
                    var output=p.StandardOutput.ReadToEndAsync();
                    var errors=p.StandardError.ReadToEndAsync();
                    if(!p.WaitForExit(20000)){
                        // Only the disposable --check subprocess started above belongs to this probe.
                        try{p.Kill();p.WaitForExit(3000);}catch(InvalidOperationException){}
                        throw new InvalidDataException("房间自检超时，请检查依赖后重试。");
                    }
                    if(p.ExitCode!=0 || !output.Result.Contains(RoomPins.Signature))
                        throw new InvalidDataException("自制大厅未能核对训练房间模型。");
                }
            }finally{File.Delete(bag);}
#else
            var task=new ProcessStartInfo(host.Name,"--model-check"){
                CreateNoWindow=true,UseShellExecute=false,WorkingDirectory=ExecutableFolder,
                RedirectStandardOutput=true,RedirectStandardError=true
            };
            using(var p=Process.Start(task)){
                if(p==null || !p.WaitForExit(15000) || p.ExitCode!=0 ||
                   p.StandardOutput.ReadToEnd().Trim()!="LOCAL_AI_OK "+RoomPins.Model)
                    throw new InvalidDataException("本地房间中的新权重未通过自检。");
            }
#endif
        }
    }


    // The host pins every weapon bundle by absolute path and a 100 ns timestamp
    // recorded on the build machine, so a copied installation fails the room
    // check. Re-point the table to the files this copy actually has. Rows for
    // weapons this room never equips are left alone; the host only checks used ones.
    static void EnsureAssets(string componentRoot)
    {
        string root=ProjectRoot();
        string table=Path.Combine(Path.Combine(root,"work"),"weapon_assets.csv");
        if(!File.Exists(table))throw new InvalidDataException("缺少 work\\weapon_assets.csv，无法核对武器资源。");
        string battle=componentRoot==null?null:Path.Combine(Path.Combine(componentRoot,"resources"),"battle");
        var lines=File.ReadAllLines(table,Encoding.UTF8);
        bool changed=false;
        for(int i=1;i<lines.Length;i++){
            string line=lines[i];
            if(line.Length==0)continue;
            int a=line.IndexOf(',');
            int b=a<0?-1:line.IndexOf(',',a+1);
            int c=b<0?-1:line.IndexOf(',',b+1);
            int d=c<0?-1:line.IndexOf(',',c+1);
            if(d<0)continue;
            string key=line.Substring(0,a);
            string md5=line.Substring(a+1,b-a-1);
            string size=line.Substring(b+1,c-b-1);
            string stamp=line.Substring(c+1,d-c-1);
            string oldPath=line.Substring(d+1);
            long bytes,tick;
            if(long.TryParse(size,out bytes) && bytes>0 && long.TryParse(stamp,out tick) &&
               File.Exists(oldPath)){
                var current=new FileInfo(oldPath);
                if(current.Length==bytes && current.LastWriteTimeUtc.Ticks-621355968000000000L==tick)continue;
            }
            string found=null;
            if(battle!=null){
                string candidate=Path.Combine(battle,md5+".bundle");
                if(File.Exists(candidate))found=candidate;
            }
            if(found==null){
                int slash=key.IndexOf('/');
                if(slash>0){
                    string candidate=Path.Combine(Path.Combine(Path.Combine(root,"bulk"),key.Substring(0,slash)),
                        key.Replace('/','_')+"_"+md5+".bundle");
                    if(File.Exists(candidate))found=candidate;
                }
            }
            if(found==null)continue;
            var info=new FileInfo(found);
            if(info.Length!=bytes)continue;
            lines[i]=key+","+md5+","+size+","+(info.LastWriteTimeUtc.Ticks-621355968000000000L)+","+found;
            changed=true;
        }
        if(!changed)return;
        string pending=table+".new";
        File.WriteAllLines(pending,lines,new UTF8Encoding(true));
        File.Copy(pending,table,true);
        File.Delete(pending);
    }

    // Verify a disposable room without opening the graphical client.
    internal static int Diagnose(string root,bool verifyProfile,bool hostCheck=false,bool audit=false)
    {
        try{
            CheckWeights();
            string client=OfficialClient.Find(OfficialClient.Candidates());
            if(client==null)return 3;
            Lobby room=Find(root,client,CancellationToken.None,true);
            if(room.Root==null || !Candidate(room.Root))return 4;
            if(room.NeedsBattle)return 6;
            if(!room.Ready)return 5;
            EnsureAssets(room.Root);
            CheckUpdateModel();
            if(verifyProfile){
                EnsureIdle(client);
                room.Run(client,Gear.Read(Gear.FilePath).Encode(),hostCheck?"hostCheck":audit?"audit":"check");
            }
            if(!room.Enhanced)return 7;
            return 0;
        }catch(Exception e){Console.Error.WriteLine(e.Message);return 9;}
    }

    static void EnsureIdle(string launcher)
    {
        var state=Observations.Read(launcher);
        if(state.Running||state.Unknown)throw new IOException("请先关闭已运行的官方微端和对局。");
        if(state.LocalRunning)throw new IOException("本地大厅或对局已在运行，请切回原窗口，避免重复读写存档。");
    }

    internal string Open(string launcher,CancellationToken token,string selection=null,Action onStart=null,Func<bool,string,string> exchange=null)
    {
        if(!Ready)throw new InvalidOperationException("本地房间组件尚未通过校验。");
        EnsureAssets(Root);
        CheckUpdateModel();
        OfficialClient.CheckOrOpen(launcher,false,false);
        EnsureIdle(launcher);
        var verified=Inspect(Root,launcher,true,token);
        if(!verified.Ready || verified.Enhanced!=Enhanced ||
           verified.BattleVersion!=BattleVersion)throw new InvalidDataException("本地环境已变化，请重新自检。");
        EnsureIdle(launcher);
        token.ThrowIfCancellationRequested();
        string data=selection==null?new Gear().Encode():Gear.Parse(selection).Encode();
        if(onStart!=null)onStart();
        token.ThrowIfCancellationRequested();
#if TEST
        return Run(launcher,data,exchange==null?"check":"bridge",exchange);
#else
        return Run(launcher,data,"play",exchange);
#endif
    }

    internal string Run(string launcher,string data,string operation,Func<bool,string,string> exchange=null)
    {
        if(!Ready)throw new InvalidOperationException("本地组件未通过检查。");
        EnsureAssets(Root);
#if TEST
        if(operation!="check" && operation!="audit" && operation!="bridge")throw new InvalidOperationException("Tests cannot start a match.");
#else
        if(operation!="play" && operation!="check" && operation!="hostCheck" && operation!="audit")throw new InvalidOperationException();
#endif
        string validated=Gear.Parse(data).Encode();
        string runtime=Resolve(Root,Runtime);
        string pin;
        var files=Parse(Manifest(Root,Inventory,out pin));
        if(!Enhanced || pin!=AiCore)throw new InvalidDataException("清单发生变化。");
        byte[] src=Encoding.UTF8.GetBytes(Weapon.Resource("RoomAdapter.py"));
        byte[] monitor=Encoding.UTF8.GetBytes(Weapon.Resource("room.py"));
        byte[] project=Encoding.UTF8.GetBytes(Weapon.Resource("project_hall.py"));
        const string loader="import sys; exec(compile(sys.stdin.buffer.read(int(sys.argv.pop(1))), 'RoomAdapter.py', 'exec'))";
        var start=new ProcessStartInfo{
            FileName=runtime,WorkingDirectory=Root,UseShellExecute=false,CreateNoWindow=true,
            Arguments="-I -B -S -X utf8 -c \""+loader+"\" "+src.Length+" "+monitor.Length+" "+project.Length+" "+operation+" "+validated,
            RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
            StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8
        };
        foreach(string k in new List<string>(System.Linq.Enumerable.Cast<string>(start.EnvironmentVariables.Keys)))
            if(k.StartsWith("SSJJ_",StringComparison.OrdinalIgnoreCase)||k.StartsWith("D31_",StringComparison.OrdinalIgnoreCase)||
               k.StartsWith("PYTHON",StringComparison.OrdinalIgnoreCase))
                start.EnvironmentVariables.Remove(k);
        start.EnvironmentVariables["V26_GAME_SOURCE"]=Path.Combine(Path.GetDirectoryName(launcher),"battle",BattleVersion);
        string os=Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        start.EnvironmentVariables["PATH"]=Path.GetDirectoryName(runtime)+";"+Path.Combine(os,"System32")+";"+os;
        using(var host=OpenUpdate("RoomHost.exe",RoomPins.Host))
        using(var rules=OpenUpdate("bio.ini",RoomPins.Rules))
        using(var input=File.Open(runtime,FileMode.Open,FileAccess.Read,FileShare.Read)){
            start.EnvironmentVariables["D31_COMPONENT_ROOT"]=Root;
            start.EnvironmentVariables["D31_LOCAL_HOST"]=host.Name;
            start.EnvironmentVariables["D31_LOCAL_MODEL"]=RoomPins.Model;
            start.EnvironmentVariables["D31_GENERATION"]=RoomPins.Generation;
            start.EnvironmentVariables["D31_HOST_HASH"]=RoomPins.Host;
#if PROJECT_HALL
            start.EnvironmentVariables["D31_PROJECT_RUNTIME"]="embedded";
            string diagnostics=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Desert31","U5400");
            if(operation=="play")Directory.CreateDirectory(diagnostics);
            start.EnvironmentVariables["D31_PROJECT_HALL"]=diagnostics;
#endif
            if(operation=="hostCheck")start.EnvironmentVariables["D31_BOT_PROBE"]="1";
            if(Digest(input)!=files[Runtime])throw new InvalidDataException("本地房间组件已变化，请重新检查。");
            using(var p=Process.Start(start)){
                if(p==null)throw new IOException("无法打开本地房间。");
                var errors=p.StandardError.ReadToEndAsync();
                var output=new StringBuilder();
                using(var pipe=p.StandardInput.BaseStream){
                    // Frame the bundled adapter by its byte length. Subsequent
                    // messages contain validated loadouts only, never commands.
                    pipe.Write(src,0,src.Length);
                    pipe.Write(monitor,0,monitor.Length);
                    pipe.Write(project,0,project.Length);
                    pipe.Flush();
                    string line;
                    while((line=p.StandardOutput.ReadLine())!=null){
                        if(line.StartsWith("MEDAL ",StringComparison.Ordinal)){
                            continue;
                        }
                        bool edit=line.StartsWith("EDIT ",StringComparison.Ordinal);
                        if(edit || line.StartsWith("SAVE ",StringComparison.Ordinal)){
                            if(exchange==null || line.Length>1024)throw new IOException("仓库通信无效。");
                            string config=Gear.Parse(line.Substring(5)).Encode();
                            string answer=exchange(edit,config);
                            if(edit){
                                var reply=Encoding.ASCII.GetBytes(Gear.Parse(answer).Encode()+"\n");
                                pipe.Write(reply,0,reply.Length);pipe.Flush();
                            }
                        }else if(output.Length<65536)output.AppendLine(line);
                    }
                }
                p.WaitForExit();
                string result=output.ToString().Trim();
                if(p.ExitCode!=0){
                    errors.Wait();
                    if(operation!="play")Console.Error.WriteLine(errors.Result);
                    foreach(string line in errors.Result.Split('\n'))
                        if(line.StartsWith("CHECK_ERROR ",StringComparison.Ordinal))
                            throw new IOException(line.Substring(12).Trim());
                    throw new IOException("房间初始化失败。请关闭已有大厅，检查房间组件与当前配装。");
                }
                if(operation!="play" && !result.EndsWith("ROOM_OK"))throw new IOException("房间回读失败。");
                if(operation!="play")Console.WriteLine(result);
                return result;
            }
        }
    }
}
