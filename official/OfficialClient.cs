// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Runtime.InteropServices;
using Microsoft.Win32;

// This helper invokes the same executable as the official shortcut, without game parameters.
internal static class OfficialClient
{
    public const string Home = "https://ssjj.4399.com/";
    public const string Download = "https://my.4399.com/yxssjj/wd-down?channel=gw";
    public const string Guide = "https://news.4399.com/gonglue/ssjj/gonggao/846028.html";
    public const string Map = "https://news.4399.com/gonglue/ssjj/ditu/449043.html";
    public const string Help = "https://u.4399.com/chat/im/4399yy/ssjj";
    internal const string InstallerHash = "BD9461F7AFBB9CCB4520FE8E39846A794B1BE4E858C873418D9CDB0FB6CF9948";
    internal const long Bytes = 13823984;
    const string Publisher = "浙江无端科技股份有限公司";
    internal const string ClientName = "WDlauncher.exe";
    const string Store = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    struct TrustFile
    {
        public uint size;
        [MarshalAs(UnmanagedType.LPWStr)] public string path;
        public IntPtr handle, subject;
    }

    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    struct TrustData
    {
        public uint size;
        public IntPtr policy, client;
        public uint ui, revocation, choice;
        public IntPtr file;
        public uint stateAction;
        public IntPtr state, url;
        public uint flags, context;
        public IntPtr settings;
    }

    [DllImport("wintrust.dll", ExactSpelling=true, CharSet=CharSet.Unicode)]
    static extern int WinVerifyTrust(IntPtr window, ref Guid policy, ref TrustData data);

    internal static void VerifySignature(string path)
    {
        var file = new TrustFile { size=(uint)Marshal.SizeOf(typeof(TrustFile)), path=path };
        var info = new TrustData { size=(uint)Marshal.SizeOf(typeof(TrustData)), ui=2, choice=1, flags=0x80, revocation=1 };
        var policy = new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");
        info.file=Marshal.AllocHGlobal(Marshal.SizeOf(file));
        try
        {
            Marshal.StructureToPtr(file,info.file,false);
            if(WinVerifyTrust(new IntPtr(-1),ref policy,ref info)!=0)
                throw new InvalidDataException("Windows 无法验证数字签名。请检查联网和系统时间，或从官网重新安装。");
        }
        finally
        {
            Marshal.DestroyStructure(info.file,typeof(TrustFile));
            Marshal.FreeHGlobal(info.file);
        }
        using(var cert=new X509Certificate2(X509Certificate.CreateFromSignedFile(path)))
            if(cert.GetNameInfo(X509NameType.SimpleName,false)!=Publisher)
                throw new InvalidDataException("签名发布者不匹配，已停止。");
    }

    internal static bool LocalPath(string path)
    {
        if(String.IsNullOrEmpty(path) || path.Length<4 || path[1]!=':' || path[2]!='\\')return false;
        string root=Path.GetPathRoot(Path.GetFullPath(path));
        var type=new DriveInfo(root).DriveType;
        return type==DriveType.Fixed || type==DriveType.Removable;
    }

    static void Registered(List<string> dirs,RegistryHive hive,RegistryView view)
    {
        using(var root=RegistryKey.OpenBaseKey(hive,view))
        using(var keys=root.OpenSubKey(Store,false))
        {
            if(keys==null)return;
            foreach(var name in keys.GetSubKeyNames())
            {
                try
                {
                    using(var item=keys.OpenSubKey(name,false))
                    {
                        if(item==null || Convert.ToString(item.GetValue("DisplayName",""))!="生死狙击-4399")continue;
                        string dir=Convert.ToString(item.GetValue("InstallLocation","")).Trim().Trim('"');
                        if(dir.Length!=0)dirs.Add(dir);
                    }
                }
                catch(UnauthorizedAccessException){}
                catch(System.Security.SecurityException){}
                catch(IOException){}
            }
        }
    }

    internal static List<string> Candidates()
    {
        var dirs=new List<string>();
        string remembered=Lobby.ReadHint(Lobby.LauncherHint);
        if(remembered!=null && String.Equals(Path.GetFileName(remembered),ClientName,StringComparison.OrdinalIgnoreCase)
            && File.Exists(remembered))dirs.Add(Path.GetDirectoryName(remembered));
        foreach(var view in new[]{RegistryView.Registry32,RegistryView.Registry64})
        foreach(var hive in new[]{RegistryHive.CurrentUser,RegistryHive.LocalMachine})
        {
            try{Registered(dirs,hive,view);}
            catch(UnauthorizedAccessException){}
            catch(System.Security.SecurityException){}
            catch(IOException){}
        }
        string local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        foreach(string root in new[]{Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),Path.Combine(local,"Programs"),local})
            if(!String.IsNullOrEmpty(root))dirs.Add(Path.Combine(root,@"Wooduan\SSJJ-4399"));
        var paths=new List<string>();
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(string dir in dirs)
        {
            try
            {
                if(!LocalPath(dir))continue;
                string file=Path.GetFullPath(Path.Combine(dir,ClientName));
                if(seen.Add(file)&&File.Exists(file))paths.Add(file);
            }
            catch(ArgumentException){}
            catch(IOException){}
            catch(NotSupportedException){}
            catch(UnauthorizedAccessException){}
        }
        return paths;
    }

    // Only the full, signed Windows launcher is ever opened. Component paths below
    // are observations; nothing in an installation is used as an installer.
    internal static string Find(IEnumerable<string> candidates)
    {
        Exception failed=null;
        foreach(string path in candidates)
        {
            try{CheckOrOpen(path,false,false);return path;}
            catch(Exception e){failed=e;}
        }
        if(failed!=null)throw new InvalidDataException("发现微端但校验失败。"+failed.Message,failed);
        return null;
    }

    internal static bool KnownInstaller(FileStream stream)
    {
        using(var sha=SHA256.Create())
            return stream.Length==Bytes &&
                BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","")==InstallerHash;
    }

    static void CheckFile(string path,bool setup,FileStream stream)
    {
        if(setup)
        {
            if(!KnownInstaller(stream))
                throw new InvalidDataException("安装程序已更新或文件不完整。请从 4399 官网下载安装。");
        }
        else if(!String.Equals(Path.GetFileName(path),ClientName,StringComparison.OrdinalIgnoreCase) ||
                FileVersionInfo.GetVersionInfo(path).ProductName!="WDlauncher")
            throw new InvalidDataException("请选择 4399 生死狙击微端目录中的 WDlauncher.exe。");
        VerifySignature(path);
    }

    public static Process CheckOrOpen(string path,bool setup,bool launch)
    {
#if TEST
        if(launch)throw new InvalidOperationException("Tests cannot run vendor executables.");
#endif
        if(!LocalPath(path))throw new InvalidDataException("请选择本机安装目录。");
        path=Path.GetFullPath(path);
        if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
            throw new InvalidDataException("请选择实际的微端文件。");
        using(var input=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read))
        {
            CheckFile(path,setup,input);
            if(!launch)return null;
            return Process.Start(new ProcessStartInfo {
                FileName=path, WorkingDirectory=Path.GetDirectoryName(path), UseShellExecute=true
            });
        }
    }

    internal static bool Allowed(Uri u)
    {
        return u.IsAbsoluteUri && u.Scheme==Uri.UriSchemeHttps && u.IsDefaultPort &&
          u.UserInfo.Length==0 && u.Fragment.Length==0 && (u.AbsoluteUri==Download || (u.Host=="dl.4399ytzg2.com" &&
          u.AbsolutePath.StartsWith("/myp/game/wd/ssjj/",StringComparison.Ordinal)));
    }
}
