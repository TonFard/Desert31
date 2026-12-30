// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Reflection;
using System.Text.RegularExpressions;

internal sealed class Weapon
{
    internal static readonly string[] Kinds={"近战","步枪","狙击枪","冲锋枪","机枪","霰弹枪","手枪","手雷","烟雾弹","闪光弹"};
    internal const int Grenade=3, Flash=4, Smoke=5;
    internal static readonly string[] Slots={"主武器","副武器","近身武器","手雷","闪光弹","烟雾弹"};
    internal readonly string Name, Code, Kind, Year;
    internal readonly int Slot;
    readonly string nameKey, codeKey, initials, words;

    internal static string Resource(string name)
    {
        using(var r=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream(name),Encoding.UTF8))
            return r.ReadToEnd();
    }
    internal static readonly List<Weapon> All=Resource("Armory.txt").Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)
        .Select(line=>new Weapon(line)).OrderBy(x=>x.Slot).ThenBy(x=>x.Kind).ThenBy(x=>x.Name).ToList();
    internal static readonly Dictionary<string,Weapon> Index=All.ToDictionary(w=>w.Code,StringComparer.Ordinal);

    static string Norm(string s)
    {
        var b=new StringBuilder();
        foreach(char c in s.Normalize(NormalizationForm.FormKC).ToLowerInvariant())
            if(Char.IsLetterOrDigit(c))b.Append(c);
        return b.ToString();
    }

    // GB2312 initials make common short searches useful without any network dictionary.
    static string Initials(string name)
    {
        int[] edges={1601,1637,1833,2078,2274,2302,2433,2594,2787,3106,3212,3472,3635,3722,3730,3858,4027,4086,4390,4558,4684,4925,5249,5590};
        const string letters="abcdefghjklmnopqrstwxyz";
        var b=new StringBuilder();
        var enc=Encoding.GetEncoding(936);
        foreach(char ch in name){
            if(ch<128){b.Append(ch);continue;}
            if(ch=='尼'){b.Append('n');continue;}
            if(ch=='重'){b.Append('z');continue;}
            var bytes=enc.GetBytes(ch.ToString());
            if(bytes.Length!=2)continue;
            int n=(bytes[0]-160)*100+bytes[1]-160;
            for(int i=0;i<letters.Length;i++)
                if(n>=edges[i] && n<edges[i+1]){b.Append(letters[i]);break;}
        }
        return b.ToString();
    }
    internal Weapon(string line)
    {
        var f=line.Split('|');Code=f[0];Name=f[1];Year=f[3];
        int type=Int32.Parse(f[2]);
        if(!Regex.IsMatch(Code,"^[a-zA-Z0-9_]+$") || type<0 || type>=Kinds.Length ||
            (Year!="2014" && Year!="2015" && Year!="2016"
#if PROJECT_HALL
            && !(Code=="smoke" && type==8 && Year=="2019")
#endif
            ))throw new InvalidDataException("武器表错误");
        Kind=Kinds[type];
        Slot=type==0?2:type<=5?0:type==6?1:type==7?Grenade:type==9?Flash:Smoke;
        nameKey=Norm(Name);
        codeKey=Norm(Code);
        initials=Initials(nameKey);
        string extra="";
        if(Code.Contains("deagle"))extra+=" 沙鹰 沙漠之鹰";
        if(Code.Contains("nbr_knife"))extra+=" 尼泊尔 军刀";
        if(Code=="awp")extra+=" awm";
        if(type==0)extra+=" 刀 近身 近战";
        if(type==5)extra+=" 喷子 散弹";
        if(type==6)extra+=" 副枪";
        if(Slot>=Grenade)extra+=" 投掷物";
        words=Norm(Kind+Slots[Slot]+extra);
    }
    static bool Ordered(string word,string query)
    {
        int i=0;
        foreach(char c in word)if(c==query[i] && ++i==query.Length)return true;
        return false;
    }
    int Score(string q)
    {
        if(nameKey==q || codeKey==q)return 0;
        if(nameKey.StartsWith(q,StringComparison.Ordinal))return 1;
        if(nameKey.Contains(q))return 2;
        if(codeKey.Contains(q))return 3;
        if(initials.Contains(q))return 4;
        if(words.Contains(q))return 5;
        if(q.Length>1 && Ordered(nameKey,q))return 6;
        if(q.Length>1 && Ordered(initials,q))return 7;
        if(q.Length>=3 && Ordered(codeKey,q))return 8;
        return -1;
    }
    internal static List<Weapon> Search(string query,int filter)
    {
        var terms=Regex.Split(query.Trim(),@"\s+").Select(Norm).Where(s=>s.Length>0).ToArray();
        var result=new List<KeyValuePair<int,Weapon>>();
        foreach(var w in All){
            if(filter>=0 && filter!=w.Slot)continue;
            int score=0;
            foreach(var term in terms){
                int n=w.Score(term);
                if(n<0){score=-1;break;}
                score+=n;
            }
            if(score>=0)result.Add(new KeyValuePair<int,Weapon>(score,w));
        }
        return result.OrderBy(k=>k.Key).Select(k=>k.Value).ToList();
    }
}

internal sealed class Gear
{
    internal static readonly string[] People="比伯 劳伦 莱利 盖兹 哈珀 泰勒 爱丽丝 安琪儿 西娅 辛蒂 赤魔 鬼雾 贝拉 唐娜 杰森 飞虎 秦月 洛英 瑞秋 尤娜".Split(' ');
    internal static readonly string[] Variants="疾风体 魅影 咆哮体 缠绕体 铁甲体".Split(' ');
    internal int Bag,Person=1,Variant;
    internal const int BagCount=6;
    readonly Weapon[,] sets=new Weapon[BagCount,Weapon.Slots.Length];
    internal Gear() : this(true) {}
    Gear(bool initial)
    {
        if(initial)foreach(string code in new[]{"ar15","usp45","dagger","grenade","flashgrenade"})
            Equip(Weapon.Index[code]);
    }
    internal Weapon At(int slot){return sets[Bag,slot];}
    internal void Equip(Weapon w){ sets[Bag,w.Slot]=w; }
    internal void Remove(int slot){sets[Bag,slot]=null;}
    internal string Encode()
    {
        var lines=new List<string>{Bag.ToString(),(Person+1).ToString(),(Variant+2001).ToString()};
        foreach(Weapon w in sets)lines.Add(w==null?"-":w.Code);
        return String.Join(",",lines.ToArray());
    }
    internal static Gear Parse(string s)
    {
        var a=s.Split(',');
        // RC1 used one combined throwable column. Reclassify it even when only a flash was saved.
        int width=a.Length==3+BagCount*4?4:Weapon.Slots.Length;
        if(a.Length!=3+BagCount*width)throw new InvalidDataException("背包数据不完整。");
        int b=Int32.Parse(a[0]),h=Int32.Parse(a[1]),m=Int32.Parse(a[2]);
        if(b<0 || b>=BagCount || h<1 || h>20 || m<2001 || m>2005)throw new InvalidDataException("角色或背包编号错误。");
        var g=new Gear(false){Bag=b,Person=h-1,Variant=m-2001};
        for(int i=0;i<BagCount*width;i++){
            string code=a[i+3];
            if(code=="-")continue;
            int column=i%width;
            Weapon w;
            if(!Weapon.Index.TryGetValue(code,out w) ||
               (width==4?Math.Min(w.Slot,Weapon.Grenade):w.Slot)!=column)
                throw new InvalidDataException("武器位置与战斗分类不匹配，投掷物每类只能带一件。");
            g.sets[i/width,w.Slot]=w;
        }
        return g;
    }
#if PROJECT_HALL
    // Import old equipment once. A preview loadout must not break the stable launcher.
    internal static string FilePath { get {return Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Desert31-U4200-Test","bags-u5400.txt");} }
#else
    internal static string FilePath { get {return Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Desert31-U4200-Test","bags-2016-v2.txt");} }
#endif
    internal static Gear Read(string path)
    {
        if(path==FilePath && !File.Exists(path)){
#if PROJECT_HALL
            path=Path.Combine(Path.GetDirectoryName(path),"bags-2016-v2.txt");
            if(!File.Exists(path))
#endif
                path=Path.Combine(Path.GetDirectoryName(path),"bags-2016.txt");
        }
        var f=new FileInfo(path);
        if(!f.Exists)return new Gear();
        if((f.Attributes&FileAttributes.ReparsePoint)!=0 || f.Length>4096)throw new InvalidDataException();
        return Parse(File.ReadAllText(path).Trim());
    }
    internal void Save(string path)
    {
        var dir=Path.GetDirectoryName(path);
        Directory.CreateDirectory(dir);
        if((File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0 ||
           File.Exists(path)&&(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new IOException();
        string next=Path.Combine(dir,Guid.NewGuid().ToString("N")+".tmp");
        try{
            string data=Encode();
            using(var f=new FileStream(next,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                byte[] raw=Encoding.ASCII.GetBytes(data);
                f.Write(raw,0,raw.Length);
            }
            if(Read(next).Encode()!=data)throw new IOException("背包回读失败");
            if(File.Exists(path))File.Replace(next,path,null);else File.Move(next,path);
        }
        finally{if(File.Exists(next))File.Delete(next);}
    }
}
