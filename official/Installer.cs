// SPDX-License-Identifier: MIT
using System;
using System.IO;
using System.Net;
using System.Threading;

internal enum Phase { Cache, Space, Connecting, Downloading, Retry, Verifying }

internal sealed class Installer
{
    readonly string parent;
    internal readonly string Target;
    internal Installer(string parent)
    {
        this.parent=parent;
        Target=Path.Combine(parent,"Desert31","OfficialSetup",OfficialClient.InstallerHash.Substring(0,16),"4399SSJJsetup.exe");
    }

    internal static Installer ForUser()
    {
        return new Installer(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
    }

    static void RealPath(string path)
    {
        if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
            throw new IOException("缓存位置是链接。请改用下方官网入口。");
    }

    internal static void RequireSpace(long available)
    {
        if(available<OfficialClient.Bytes)
            throw new IOException("缓存盘空间不足，下载安装包至少需要 13.2 MiB 可用空间。");
    }

    bool Usable()
    {
        if(!File.Exists(Target))return false;
        RealPath(Target);
        using(var input=File.Open(Target,FileMode.Open,FileAccess.Read,FileShare.Read))
            if(!OfficialClient.KnownInstaller(input))return false;
        // A trust error on the exact pinned binary cannot be fixed by a repeat download.
        OfficialClient.CheckOrOpen(Target,true,false);
        return true;
    }

    static bool Transient(WebException e)
    {
        var http=e.Response as HttpWebResponse;
        if(http!=null){
            int code=(int)http.StatusCode;
            http.Dispose();
            return code==408 || code==429 || (code>=500 && code<=504);
        }
        switch(e.Status)
        {
            case WebExceptionStatus.ConnectFailure:
            case WebExceptionStatus.NameResolutionFailure:
            case WebExceptionStatus.Timeout:
            case WebExceptionStatus.ReceiveFailure:
            case WebExceptionStatus.SendFailure:
            case WebExceptionStatus.ConnectionClosed:return true;
            default:return false;
        }
    }

    internal delegate void Transfer(string file,Action<Phase,int> update,CancellationToken token);

    internal string Prepare(Action<Phase,int> update,CancellationToken token,Transfer transfer)
    {
        token.ThrowIfCancellationRequested();
        if(!OfficialClient.LocalPath(parent))throw new IOException("无法使用本机缓存目录，请改用官网入口。");
        update(Phase.Cache,0);
        string dir=parent;
        foreach(string part in new[]{"Desert31","OfficialSetup",OfficialClient.InstallerHash.Substring(0,16)})
        {
            dir=Path.Combine(dir,part);
            Directory.CreateDirectory(dir);
            RealPath(dir);
        }
        if(Usable())return Target;
        update(Phase.Space,0);
        RequireSpace(new DriveInfo(Path.GetPathRoot(dir)).AvailableFreeSpace);
        for(int attempt=0;;attempt++)
        {
            token.ThrowIfCancellationRequested();
            string stage=Path.Combine(dir,"pending-"+Guid.NewGuid().ToString("N")+".exe");
            bool created=false;
            try
            {
                // Test real create/write access before starting any network request.
                using(var file=new FileStream(stage,FileMode.CreateNew,FileAccess.Write,FileShare.None)){created=true;}
                update(Phase.Connecting,0);
                transfer(stage,update,token);
                token.ThrowIfCancellationRequested();
                update(Phase.Verifying,100);
                OfficialClient.CheckOrOpen(stage,true,false);
                token.ThrowIfCancellationRequested();
                if(File.Exists(Target)){
                    if(Usable())return Target;
                    File.Replace(stage,Target,null);
                }
                else File.Move(stage,Target);
                OfficialClient.CheckOrOpen(Target,true,false);
                return Target;
            }
            catch(WebException e)
            {
                bool retry=Transient(e);
                token.ThrowIfCancellationRequested();
                if(!retry||attempt>=2)
                    throw new IOException("连接 4399 失败。请检查网络或代理后重新自检，也可用下方官网入口。",e);
            }
            finally
            {
                try{if(created)File.Delete(stage);}
                catch(IOException){}
                catch(UnauthorizedAccessException){}
            }
            update(Phase.Retry,attempt+1);
            token.WaitHandle.WaitOne(900*(attempt+1));
        }
    }

    internal static void Download(string stage,Action<Phase,int> update,CancellationToken token)
    {
        Uri uri=new Uri(OfficialClient.Download);
        for(int i=0;i<4;i++)
        {
            token.ThrowIfCancellationRequested();
            if(!OfficialClient.Allowed(uri))throw new InvalidDataException("下载入口变化，请从 4399 官网直接安装。");
            var req=(HttpWebRequest)WebRequest.Create(uri);
            req.AllowAutoRedirect=false;
            req.Timeout=15000;
            req.ReadWriteTimeout=15000;
            req.UserAgent="Desert31-OfficialSetup/1.4-rc.2";
            using(token.Register(req.Abort))
            using(var response=(HttpWebResponse)req.GetResponse())
            {
                int code=(int)response.StatusCode;
                if(code==301||code==302||code==303||code==307||code==308)
                {
                    string location=response.Headers["Location"];
                    if(String.IsNullOrWhiteSpace(location)||!Uri.TryCreate(uri,location,out uri))
                        throw new InvalidDataException("下载跳转异常，已停止。");
                    continue;
                }
                if(code!=200 || (response.ContentLength>=0 && response.ContentLength!=OfficialClient.Bytes))
                    throw new InvalidDataException("官方安装包大小已变化，请从 4399 官网直接安装。");
                using(var source=response.GetResponseStream())
                using(var output=new FileStream(stage,FileMode.Truncate,FileAccess.Write,FileShare.None))
                {
                    byte[] chunk=new byte[65536];
                    int last=-1;
                    long done=0;
                    while(true)
                    {
                        token.ThrowIfCancellationRequested();
                        int n;
                        try{n=source.Read(chunk,0,chunk.Length);}
                        catch(IOException e){
                            token.ThrowIfCancellationRequested();
                            throw new WebException("下载中断",e,WebExceptionStatus.ReceiveFailure,null);
                        }
                        if(n==0)break;
                        if((done+=n)>OfficialClient.Bytes)throw new InvalidDataException("安装包长度异常，已停止。");
                        output.Write(chunk,0,n);
                        int percent=(int)(done*100/OfficialClient.Bytes);
                        if(last!=percent)update(Phase.Downloading,last=percent);
                    }
                    if(done!=OfficialClient.Bytes)throw new WebException("下载不完整",WebExceptionStatus.ReceiveFailure);
                }
                return;
            }
        }
        throw new InvalidDataException("官网重定向过多，请改用 4399 官网入口。");
    }
}
