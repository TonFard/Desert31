// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;

// Existence checks only. Never use this information as proof of a login,
// resource integrity, current map, or a successful connection to a game.
internal sealed class Observations
{
    internal bool Lobby, Battle, LocalRunning;
    internal string Active;
    internal bool Unknown;
    internal bool Running { get { return Active!=null; } }
    internal bool ShouldStart()
    {
        return !LocalRunning && !Running && !Unknown;
    }

    [DllImport("kernel32.dll",SetLastError=true)]
    static extern IntPtr OpenProcess(uint access,bool inherit,int id);
    [DllImport("kernel32.dll",SetLastError=true,CharSet=CharSet.Unicode)]
    static extern bool QueryFullProcessImageName(IntPtr h,uint flags,StringBuilder path,ref int size);
    [DllImport("kernel32.dll")]
    static extern bool CloseHandle(IntPtr h);

    // Query the image path only, with PROCESS_QUERY_LIMITED_INFORMATION.
    static string ImagePath(int id)
    {
        var handle=OpenProcess(0x1000,false,id);
        if(handle==IntPtr.Zero)return null;
        try{
            int size=2048;
            var text=new StringBuilder(size);
            return QueryFullProcessImageName(handle,0,text,ref size)?text.ToString():null;
        }finally{CloseHandle(handle);}
    }

    static bool Has(string dir,string name)
    {
        try{
            var file=new FileInfo(Path.Combine(dir,name));
            return file.Exists && (file.Attributes&FileAttributes.ReparsePoint)==0 && file.Length>0;
        }catch(IOException){return false;}
        catch(UnauthorizedAccessException){return false;}
    }
    static bool InVersion(string root,string sub,Func<string,bool> test)
    {
        try
        {
            string dir=Path.Combine(root,sub);
            if(!Directory.Exists(dir)||(File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)return false;
            foreach(string child in Directory.EnumerateDirectories(dir))
                if((File.GetAttributes(child)&FileAttributes.ReparsePoint)==0 && test(child))return true;
        }
        catch(IOException){}
        catch(UnauthorizedAccessException){}
        return false;
    }

    internal static string Classify(string launcher,string file)
    {
        if(String.IsNullOrEmpty(file))return null;
        string root=Path.GetDirectoryName(launcher)+Path.DirectorySeparatorChar;
        if(!file.StartsWith(root,StringComparison.OrdinalIgnoreCase))return null;
        string name=file.Substring(root.Length);
        if(name.Equals(OfficialClient.ClientName,StringComparison.OrdinalIgnoreCase))return "启动器";
        if(name.Equals(@"MicroClient64\MicroClient.exe",StringComparison.OrdinalIgnoreCase)||
           name.Equals(@"MicroClient\MicroClient.exe",StringComparison.OrdinalIgnoreCase))return "微端";
        if(name.Equals(@"Lobby\AirLobbyPreloader.exe",StringComparison.OrdinalIgnoreCase))return "大厅程序";
        string[] parts=name.Split('\\');
        if(parts.Length!=3 || parts[1]==".." || parts[1]=="." || parts[1]=="")return null;
        if(parts[0].Equals("UnityLobby",StringComparison.OrdinalIgnoreCase) &&
           parts[2].Equals("UnityLobby.exe",StringComparison.OrdinalIgnoreCase))return "大厅程序";
        if(parts[0].Equals("battle",StringComparison.OrdinalIgnoreCase) &&
           parts[2].Equals("SSJJ_BattleClient_Unity.exe",StringComparison.OrdinalIgnoreCase))return "战斗程序";
        return null;
    }

    internal static bool LocalLobbyActive()
    {
        using(var current=Process.GetCurrentProcess())
        {
        // A probe launched by this very process (the room host running --check) would
        // otherwise see itself in the process table and refuse to start a room that is
        // not actually running. Ignore our own pid and anything below us.
        var mine=Descendants(current.Id);
        mine.Add(current.Id);
        foreach(string name in new[]{"双击开始","DisplayTest","SSJJLocalServer.Lobby","RoomHost","SSJJLocalServer.Desert31"})
        {
            bool active=false;
            foreach(var p in Process.GetProcessesByName(name))
            using(p){
                try{
                    if(active || p.SessionId!=current.SessionId || mine.Contains(p.Id))continue;
                    string path=ImagePath(p.Id);
                    if(path==null)continue;
                    string dir=Path.GetDirectoryName(path);
                    if(name=="RoomHost")active=File.Exists(Path.Combine(dir,"bio.ini")) && File.Exists(Path.Combine(dir,"Desert31.exe"));
                    else if(name=="SSJJLocalServer.Desert31")active=true;
                    else if(name=="双击开始")active=File.Exists(Path.Combine(dir,"文件校验.sha256"));
                    else if(path.EndsWith(@"\display\DisplayTest.exe",StringComparison.OrdinalIgnoreCase) ||
                            path.EndsWith(@"\server\SSJJLocalServer.Lobby.exe",StringComparison.OrdinalIgnoreCase)){
                        string root=Path.GetDirectoryName(dir);
                        active=root!=null && File.Exists(Path.Combine(root,"清单.sha256"));
                    }
                }catch(InvalidOperationException){}
                catch(System.ComponentModel.Win32Exception){}
            }
            if(active)return true;
        }
        return false;
        }
    }
    // Take a snapshot of (pid, parent pid) once instead of re-reading for every process.
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern IntPtr CreateToolhelp32Snapshot(uint flags,uint pid);
    [DllImport("kernel32.dll",SetLastError=true,CharSet=CharSet.Unicode)]
    static extern bool Process32FirstW(IntPtr snapshot,ref PROCESSENTRY32W entry);
    [DllImport("kernel32.dll",SetLastError=true,CharSet=CharSet.Unicode)]
    static extern bool Process32NextW(IntPtr snapshot,ref PROCESSENTRY32W entry);
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct PROCESSENTRY32W {
        internal int dwSize; internal int cntUsage; internal int th32ProcessID;
        internal IntPtr th32DefaultHeapID; internal int th32ModuleID; internal int cntThreads;
        internal int th32ParentProcessID; internal int pcPriClassBase; internal int dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)] internal string szExeFile;
    }
    static HashSet<int> Descendants(int root)
    {
        var result=new HashSet<int>();
        IntPtr snap=CreateToolhelp32Snapshot(0x2,0);
        if(snap==new IntPtr(-1))return result;
        try{
            var entry=new PROCESSENTRY32W();
            entry.dwSize=Marshal.SizeOf(typeof(PROCESSENTRY32W));
            if(!Process32FirstW(snap,ref entry))return result;
            var children=new Dictionary<int,List<int>>();
            do{
                int pid=entry.th32ProcessID, parent=entry.th32ParentProcessID;
                if(!children.ContainsKey(parent))children[parent]=new List<int>();
                children[parent].Add(pid);
            }while(Process32NextW(snap,ref entry));
            var queue=new Queue<int>(new[]{root});
            while(queue.Count>0){
                int id=queue.Dequeue();
                List<int> list;
                if(!children.TryGetValue(id,out list))continue;
                foreach(int child in list)
                    if(result.Add(child))queue.Enqueue(child);
            }
        }finally{CloseHandle(snap);}
        return result;
    }

    internal static Observations Read(string launcher)
    {
        string dir=Path.GetDirectoryName(launcher);
        var result=new Observations {
            LocalRunning=LocalLobbyActive(),
            Lobby=Has(dir,@"Lobby\AirLobbyPreloader.exe") ||
                  InVersion(dir,"UnityLobby",d=>Has(d,"UnityLobby.exe")),
            Battle=InVersion(dir,"battle",d=>Has(d,"SSJJ_BattleClient_Unity.exe") &&
                Has(d,"UnityPlayer.dll") && Has(d,@"SSJJ_BattleClient_Unity_Data\globalgamemanagers"))
        };
        using(var current=Process.GetCurrentProcess())
        {
            foreach(string name in new[]{"SSJJ_BattleClient_Unity","UnityLobby","AirLobbyPreloader","MicroClient","WDlauncher"})
            {
                if(result.Running)break;
                Process[] list;
                try{list=Process.GetProcessesByName(name);}
                catch(Exception){result.Unknown=true;continue;}
                foreach(Process item in list)
                using(item)
                {
                    if(result.Running)continue;
                    try{
                        if(item.SessionId!=current.SessionId)continue;
                        string file=ImagePath(item.Id);
                        if(file==null)result.Unknown=true;
                        else result.Active=Classify(launcher,file);
                    }catch(InvalidOperationException){result.Unknown=true;}
                    catch(System.ComponentModel.Win32Exception){result.Unknown=true;}
                }
            }
        }
        return result;
    }
}

// A change prompts full verification. Unchanged size and times are never
// used to authorize execution; the file is re-verified at the point of launch.
internal sealed class FileStamp
{
    readonly string path;
    readonly long length;
    readonly DateTime written,created;
    internal FileStamp(string path)
    {
        this.path=path;
        var file=new FileInfo(path);
        length=file.Length;
        written=file.LastWriteTimeUtc;
        created=file.CreationTimeUtc;
    }
    internal bool Same()
    {
        var file=new FileInfo(path);
        try{
            return file.Exists && (file.Attributes&FileAttributes.ReparsePoint)==0 &&
                file.LastWriteTimeUtc==written && file.CreationTimeUtc==created && file.Length==length;
        }
        catch(IOException){return false;}
        catch(UnauthorizedAccessException){return false;}
    }
}

internal sealed class Inspection
{
    internal string Client, Package;
    internal Observations Live;

    internal static bool Website()
    {
        try{
            var req=(HttpWebRequest)WebRequest.Create(OfficialClient.Home);
            req.Method="HEAD";
            req.Timeout=5000;
            req.ReadWriteTimeout=5000;
            req.AllowAutoRedirect=false;
            req.UserAgent="Desert31-OfficialSetup";
            using(var resp=(HttpWebResponse)req.GetResponse())
                return (int)resp.StatusCode>=200&&(int)resp.StatusCode<300;
        }
        catch(WebException e){if(e.Response!=null)e.Response.Close();return false;}
        catch(Exception){return false;}
    }

    internal static bool RuntimeReady()
    {
        try{
            return Environment.Is64BitOperatingSystem && Convert.ToInt32(Registry.GetValue(
                @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full","Release",0))>=528040;
        }catch(Exception){return false;}
    }

    internal static Inspection Scan(IEnumerable<string> paths,Installer cache,Installer.Transfer transfer,
        Action<Phase,int> update,CancellationToken token,Action onMissing=null)
    {
        var result=new Inspection();
        token.ThrowIfCancellationRequested();
        result.Client=OfficialClient.Find(paths);
        token.ThrowIfCancellationRequested();
        if(result.Client!=null)result.Live=Observations.Read(result.Client);
        else{
            if(onMissing!=null)onMissing();
            token.ThrowIfCancellationRequested();
            result.Package=cache.Prepare(update,token,transfer);
        }
        token.ThrowIfCancellationRequested();
        return result;
    }
}
