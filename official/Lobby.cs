// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Desert31;

// Recognize existing, user-supplied V26 installations. No game data or client
// is included. The only file this helper can add is a missing, pinned AI model
// in a V26 installation that already declares that model in its own manifest.
internal sealed class Lobby
{
    internal const string Entry="双击开始.exe";
    const string Inventory="文件校验.sha256";
    const string Kit="V26本地房间/2016组件/";
    const string Model=Kit+"server/"+RoomPolicy.ModelName;
    const string Host=Kit+"server/SSJJLocalServer.Lobby.exe";
    const string Base5="6d2a5e36178d22fc2a1c5e7ef26966dccff8c2b04635464bdabf0b7f66adbc28";
    const string BaseFull="08eeeffdcfd0d6df5efade169cd13174af4d21fe63df4fbd48d80e1d49b7f7b3";
    const string Ai5="43e74c4c2a28e64f9c4f733f418147f4f6b7d42ae3abfe2f2a67419e656b0978";
    const string AiFull="f4b470a78bacf7177bce2a28e2d94ddea7255cd236fbe12caf7a3ae1013bbdcc";
    internal string Root, BattleVersion, Error;
    internal bool Enhanced, MissingModel, NeedsBattle;
    internal bool Ready { get {return Root!=null && BattleVersion!=null && Error==null;} }
    internal string Label { get {return Enhanced?"U3800 推理":"内置人机";} }

    static string Home
    {
        get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Desert31");}
    }
    static string SavedPath { get{return Path.Combine(Home,"local-lobby.txt");} }
    internal static string ExecutableFolder { get{return AppDomain.CurrentDomain.BaseDirectory;} }

    static bool Candidate(string dir)
    {
        try{
            return OfficialClient.LocalPath(dir) && File.Exists(Path.Combine(dir,Inventory)) && File.Exists(Path.Combine(dir,Entry));
        }catch(Exception){return false;}
    }

    internal static IEnumerable<string> Folders(string app,string saved)
    {
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var above=new DirectoryInfo(app).Parent;
        foreach(string root in new[]{saved,app,above==null?null:above.FullName,Home,
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)})
        {
            if(String.IsNullOrWhiteSpace(root))continue;
            foreach(string child in new[]{"","V26五地图","V26-Desert31","生死狙击","V26"})
            {
                string dir=Path.Combine(root,child);
                if(seen.Add(dir)&&Candidate(dir))yield return dir;
            }
        }
    }

    static string Previous()
    {
        try{
            var f=new FileInfo(SavedPath);
            if(f.Exists && f.Length<=2048 && (f.Attributes&FileAttributes.ReparsePoint)==0){
                string path=File.ReadAllText(f.FullName,Encoding.UTF8).Trim();
                if(Candidate(path))return path;
            }
        }catch(Exception){}
        return null;
    }

    internal void Remember()
    {
        if(!Ready)return;
        try{
            Directory.CreateDirectory(Home);
            if((File.GetAttributes(Home)&FileAttributes.ReparsePoint)!=0)return;
            if(File.Exists(SavedPath) && (File.GetAttributes(SavedPath)&FileAttributes.ReparsePoint)!=0)return;
            File.WriteAllText(SavedPath,Root,new UTF8Encoding(false));
        }catch(Exception){}
    }

    static string Digest(Stream stream)
    {
        using(var sha=SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","").ToLowerInvariant();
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
            string name=Kit+version+".sha256",digest;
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

    internal static void ExerciseModel(string file)
    {
        if(!Matches(file,RoomPolicy.ModelSHA256))throw new InvalidDataException("AI 权重缺失或损坏，请重新解压完整的玩家包。");
        var model=RoomPolicy.Open(file,31,6,16);
        for(int seat=1;seat<=RoomPolicy.Bots;seat++)
        {
            int a,b;
            if(!model.TryStep(seat,(seat-1)%3,0,new float[RoomPolicy.SelfSize],
              new float[RoomPolicy.EntitySize],new byte[RoomPolicy.VisibilitySize],1,1,out a,out b))
                throw new InvalidDataException("AI 推理自检未通过。");
        }
    }

    internal static void AddMissingModel(string source,string target)
    {
        if(File.Exists(target)||Directory.Exists(target))throw new IOException("已有权重文件，未覆盖。");
        ExerciseModel(source);
        string pending=Path.Combine(Path.GetDirectoryName(target),"Desert31-"+Guid.NewGuid().ToString("N")+".tmp");
        bool created=false;
        try{
            using(var input=File.OpenRead(source))
            using(var output=new FileStream(pending,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                created=true;input.CopyTo(output);
            }
            if(!Matches(pending,RoomPolicy.ModelSHA256))throw new InvalidDataException("权重写入校验失败。");
            File.Move(pending,target);
        }
        finally{if(created && File.Exists(pending))File.Delete(pending);}
    }
    internal static Lobby Inspect(string root,string launcher,bool deep,CancellationToken token)
    {
        var l=new Lobby{Root=Path.GetFullPath(root)};
        string pin;
        byte[] data=Manifest(l.Root,Inventory,out pin);
        l.Enhanced=pin==Ai5||pin==AiFull;
        if(!l.Enhanced && pin!=Base5 && pin!=BaseFull)
            throw new InvalidDataException("未识别此大厅版本。请选择完整的 V26 五地图版或全资源版。");
        var entries=Parse(data);
        int count=(pin==Ai5||pin==Base5?3615:19636)+(l.Enhanced?1:0);
        if(entries.Count!=count||!entries.ContainsKey(Entry)||!entries.ContainsKey(Host))
            throw new InvalidDataException("大厅清单不完整。");
        foreach(var item in entries)
        {
            token.ThrowIfCancellationRequested();
            string path=Resolve(l.Root,item.Key);
            if(item.Key==Model && l.Enhanced && !File.Exists(path)){
                l.MissingModel=true;
                continue;
            }
            if(!File.Exists(path))throw new InvalidDataException("本地大厅缺少文件 "+Path.GetFileName(path));
            if((deep||item.Key==Entry||item.Key==Host||item.Key==Model||item.Key==Kit+"清单.sha256") &&
               !Matches(path,item.Value))
                throw new InvalidDataException("文件校验未通过 "+Path.GetFileName(path));
        }
        if(l.Enhanced){
            if(entries[Model]!=RoomPolicy.ModelSHA256)throw new InvalidDataException("权重版本不匹配。");
            ExerciseModel(l.MissingModel?Resolve(ExecutableFolder,RoomPolicy.ModelName):Resolve(l.Root,Model));
        }
        l.BattleVersion=Compatible(launcher,l.Root,entries,token);
        if(l.BattleVersion==null){l.NeedsBattle=true;l.Error="未找到与 V26 匹配的官方战斗组件。";}
        return l;
    }

    internal static Lobby Find(string selected,string launcher,CancellationToken token,bool deep=false)
    {
        var dirs=selected==null?Folders(ExecutableFolder,Previous()):new[]{selected};
        Lobby first=null;
        foreach(string root in dirs)
        {
            token.ThrowIfCancellationRequested();
            Lobby test;
            try{
                if(!Candidate(root))throw new InvalidDataException("所选目录缺少 V26 启动器或清单。");
                test=Inspect(root,launcher,deep,token);
            }
            catch(OperationCanceledException){throw;}
            catch(Exception ex){test=new Lobby{Root=root,Error=ex.Message};}
            if(test.Ready)return test;
            if(first==null || test.NeedsBattle)first=test;
        }
        return first??new Lobby();
    }

    // Exit status for release smoke tests. Read-only, no installer, no process launch.
    internal static int Diagnose(string root)
    {
        try{
            string client=OfficialClient.Find(OfficialClient.Candidates());
            if(client==null)return 3;
            Lobby room=Find(root,client,CancellationToken.None,true);
            if(room.Root==null || !Candidate(room.Root))return 4;
            if(room.NeedsBattle)return 6;
            if(!room.Ready)return 5;
            if(!room.Enhanced)return 7;
            if(room.MissingModel)return 8;
            ExerciseModel(Resolve(ExecutableFolder,RoomPolicy.ModelName));
            return 0;
        }catch(Exception){return 9;}
    }

    static void EnsureIdle(string launcher)
    {
        var state=Observations.Read(launcher);
        if(state.Running||state.Unknown)throw new IOException("请先关闭已运行的官方微端和对局。");
        if(Observations.LocalLobbyActive())throw new IOException("V26 大厅或对局已在运行，请切回原窗口，避免重复读写存档。");
    }

    internal void Open(string launcher,CancellationToken token)
    {
        if(!Ready)throw new InvalidOperationException("缺少已通过验证的本地大厅。");
        OfficialClient.CheckOrOpen(launcher,false,false);
        EnsureIdle(launcher);
        var checkedLobby=Inspect(Root,launcher,true,token);
        if(!checkedLobby.Ready||checkedLobby.Enhanced!=Enhanced || checkedLobby.MissingModel!=MissingModel)
            throw new InvalidDataException("本地环境已变化，请重新自检。");
        string entry=Resolve(Root,Entry);
        using(var file=File.Open(entry,FileMode.Open,FileAccess.Read,FileShare.Read)){
            string digest;
            var bytes=Manifest(Root,Inventory,out digest);
            if((Enhanced?(digest!=Ai5&&digest!=AiFull):(digest!=Base5&&digest!=BaseFull)) ||
               Digest(file)!=Parse(bytes)[Entry])throw new InvalidDataException("大厅启动器发生变化。");
            token.ThrowIfCancellationRequested();
            EnsureIdle(launcher);
#if TEST
            // Every test is read-only with respect to both the game and local lobby.
            return;
#else
            if(checkedLobby.MissingModel)AddMissingModel(Resolve(ExecutableFolder,RoomPolicy.ModelName),Resolve(Root,Model));
            token.ThrowIfCancellationRequested();
            using(var p=Process.Start(new ProcessStartInfo{
                FileName=entry,WorkingDirectory=Root,UseShellExecute=false
            })){
                if(p==null)throw new IOException("未收到本地大厅进程。");
            }
#endif
        }
    }
}
