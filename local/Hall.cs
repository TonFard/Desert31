// SPDX-License-Identifier: MIT
using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Collections.Generic;
using System.Windows.Forms;

internal sealed class Hall : Form
{
    readonly Color bg=Color.FromArgb(14,23,34),card=Color.FromArgb(25,39,55),
        well=Color.FromArgb(19,31,45),band=Color.FromArgb(34,53,72),mint=Color.FromArgb(106,222,195),
        gold=Color.FromArgb(255,193,101),white=Color.FromArgb(238,244,249),muted=Color.FromArgb(165,189,208);
    readonly Font normal=new Font("Microsoft YaHei UI",15,GraphicsUnit.Pixel);
    readonly Font bold=new Font("Microsoft YaHei UI",15,FontStyle.Bold,GraphicsUnit.Pixel);
    readonly Timer pulse=new Timer{Interval=240};
    readonly Button[] bags=new Button[Gear.BagCount],slots=new Button[Weapon.Slots.Length],filters=new Button[Weapon.Slots.Length+1];
    readonly bool hasSmoke=Weapon.All.Exists(w=>w.Slot==Weapon.Smoke);
    readonly Assistant setup=new Assistant(true);
    readonly string save;
    Gear gear;
    Panel overlay,desk;
    Label status,hint,amount,selection,empty;
    Button human,mutant;
    TextBox search;
    Button play,online,put,clear;
    ListBox list;
    int filter=-1;
    bool badSave;
    readonly bool editor;
    List<Weapon> current=new List<Weapon>();

    Panel Box(Control parent,Color color,int x,int y,int w,int h)
    {
        var b=new Panel{BackColor=color};b.SetBounds(x,y,w,h);parent.Controls.Add(b);return b;
    }
    Label TextAt(Control parent,string s,int x,int y,int w,int h,int size,Color color,bool heavy=false)
    {
        var l=new Label{Text=s,ForeColor=color,BackColor=Color.Transparent,UseMnemonic=false,AutoEllipsis=true,
            TextAlign=ContentAlignment.MiddleLeft,Font=new Font("Microsoft YaHei UI",size,
            heavy?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel)};
        l.SetBounds(x,y,w,h);parent.Controls.Add(l);return l;
    }
    Button Btn(Control parent,string s,int x,int y,int w,int h,Action click,bool accent=false)
    {
        var b=new Button{FlatStyle=FlatStyle.Flat,Text=s,UseMnemonic=false,ForeColor=accent?bg:white,
            BackColor=accent?gold:band,Font=bold,Cursor=Cursors.Hand,UseVisualStyleBackColor=false};
        b.SetBounds(x,y,w,h);b.FlatAppearance.BorderSize=0;
        b.Click+=delegate{click();};parent.Controls.Add(b);return b;
    }
    Button Roles(Control parent,string[] rows,int y,int n,Action<int> select)
    {
        var menu=new ContextMenuStrip{BackColor=well,ForeColor=white,ShowImageMargin=false,
            Font=normal,RenderMode=ToolStripRenderMode.System};
        Button box=null;
        box=Btn(parent,"",112,y-2,169,30,()=>menu.Show(box,new Point(0,box.Height)));
        box.Disposed+=delegate{menu.Dispose();};
        box.Font=normal;box.Tag=menu;box.Text=rows[n]+"     ▾";
        for(int i=0;i<rows.Length;i++){
            int id=i;
            var item=new ToolStripMenuItem(rows[id]){ForeColor=Color.Black,BackColor=Color.White};
            item.Click+=delegate{
                box.Text=rows[id]+"     ▾";
                select(id);Persist("已选择"+rows[id]);};
            menu.Items.Add(item);
        }
        return box;
    }
    internal Hall(bool preview,string customFile=null,string editing=null)
    {
        save=customFile??Gear.FilePath;
        editor=editing!=null;
        try{gear=editor?Gear.Parse(editing):Gear.Read(save);}
        catch(Exception){gear=new Gear();badSave=true;}
#if PROJECT_HALL
        Text="Desert31    ·    自制大厅预览    /    死亡沙漠 · "+RoomPins.Generation+" · 配装仓库";
#else
        Text="Desert31    ·    死亡沙漠    /    训练人机 · "+RoomPins.Generation+" · 对局修订 · 配装仓库";
#endif
        BackColor=bg;ForeColor=white;Font=normal;DoubleBuffered=true;
        AutoScaleMode=AutoScaleMode.None;ClientSize=new Size(1024,672);StartPosition=FormStartPosition.CenterScreen;
        FormBorderStyle=FormBorderStyle.FixedSingle;MaximizeBox=false;
        Box(this,gold,24,20,4,49);
        TextAt(this,"DESERT31   /   "+RoomPins.Generation+"  本地人机",41,14,241,25,14,gold,true);
        TextAt(this,"死亡沙漠",39,33,166,43,28,white,true);
        TextAt(this,"普通变异战   /   1 名玩家 + 15 个电脑席位   /   5 回合",199,34,465,37,15,muted);
        Btn(this,"玩家说明",657,24,105,40,Guide);
        Btn(this,"游戏规则",772,24,105,40,Rules);
        if(!editor)Btn(this,"组件检查",888,24,112,40,ShowSetup);
        desk=Box(this,bg,24,87,976,486);
        var left=Box(desk,card,0,0,299,486);
        TextAt(left,"出战背包",18,10,120,33,19,white,true);
        TextAt(left,hasSmoke?"三类投掷物":"经典装备",161,11,122,31,14,mint).TextAlign=ContentAlignment.MiddleRight;
        for(int i=0;i<bags.Length;i++){
            int n=i;
            bags[i]=Btn(left,(n+1).ToString(),18+45*i,51,38,34,()=>{
                gear.Bag=n;RefreshSlots();Persist("已切换到背包 "+(n+1));});
        }
        for(int i=0;i<slots.Length;i++){
            int n=i,y=94+38*i;
            TextAt(left,Weapon.Slots[i],18,y,73,33,14,muted);
            slots[i]=Btn(left,"",95,y,151,33,()=>{search.Clear();Filter(n);search.Focus();});
            slots[i].Font=normal;
            if(n==Weapon.Smoke && !hasSmoke)continue;
            Btn(left,"×",250,y,31,33,()=>{
                gear.Remove(n);RefreshSlots();Persist(n==2?"已卸下近战，出战时使用默认匕首":"已卸下"+Weapon.Slots[n]);});
        }
        Box(left,band,18,323,263,1);
        TextAt(left,"人类角色",18,339,88,29,14,muted);
        human=Roles(left,Gear.People,341,gear.Person,n=>gear.Person=n);
        TextAt(left,"变异形态",18,378,88,29,14,muted);
        mutant=Roles(left,Gear.Variants,380,gear.Variant,n=>gear.Variant=n);
        Btn(left,"查看 8 种已启用道具",18,426,263,41,Items);

        var right=Box(desk,card,313,0,663,486);
        TextAt(right,"武器仓库",18,13,129,33,19,white,true);
        amount=TextAt(right,"",503,13,141,33,15,mint,true);
        amount.TextAlign=ContentAlignment.MiddleRight;
        TextAt(right,"全部开放    /    仅本地房间生效",146,15,325,30,14,muted);
        var searchBox=Box(right,well,18,55,539,39);
        search=new TextBox{BackColor=well,ForeColor=white,Font=new Font("Microsoft YaHei UI",16,GraphicsUnit.Pixel),
            BorderStyle=BorderStyle.None,MaxLength=52};
        TextAt(searchBox,"搜索",10,4,49,30,14,mint,true);
        search.SetBounds(63,8,399,27);searchBox.Controls.Add(search);
        TextAt(searchBox,"Ctrl + F",474,4,65,31,13,muted);
        clear=Btn(right,"清空",564,55,81,39,()=>{search.Clear();Filter(-1);search.Focus();});
        for(int i=0;i<filters.Length;i++){
            int n=i-1;
            filters[i]=Btn(right,n<0?"全部":Weapon.Slots[n],18+90*i,104,86,34,()=>{
                if(n==Weapon.Smoke && hasSmoke)search.Clear();
                Filter(n);
            });
        }
        TextAt(right,"武器名称",31,143,182,27,13,muted);
        TextAt(right,"类别",278,143,77,27,13,muted);
        TextAt(right,"位置",381,143,100,27,13,muted);
        TextAt(right,"年份",506,143,68,27,13,muted);
        list=new ListBox{DrawMode=DrawMode.OwnerDrawFixed,BorderStyle=BorderStyle.None,ItemHeight=35,
            IntegralHeight=false,BackColor=well,ForeColor=white,Font=normal};
        list.SetBounds(18,173,627,245);right.Controls.Add(list);
        list.DrawItem+=DrawRow;
        list.SelectedIndexChanged+=delegate{Selected();};
        list.MouseDoubleClick+=delegate(object sender,MouseEventArgs e){
            if(e.Button==MouseButtons.Left && list.IndexFromPoint(e.Location)>=0)Equip();};
        list.KeyDown+=delegate(object sender,KeyEventArgs e){if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;Equip();}};
        empty=TextAt(right,"没找到武器。试试缩短关键词或切换到「全部」。",28,251,606,65,16,muted);
        empty.BackColor=well;empty.TextAlign=ContentAlignment.MiddleCenter;empty.BringToFront();
        selection=TextAt(right,"",18,428,414,42,15,white);
        put=Btn(right,"装备",451,430,194,39,Equip,true);
        search.TextChanged+=delegate{RefreshList();};
        search.KeyDown+=delegate(object s,KeyEventArgs e){
            if(e.KeyCode==Keys.Down){list.Focus();e.SuppressKeyPress=true;}
            if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;Equip();}
            if(e.KeyCode==Keys.Escape){search.Clear();e.SuppressKeyPress=true;}
        };
        status=TextAt(this,"正在检查组件",25,587,520,31,17,mint,true);
        hint=TextAt(this,hasSmoke?"可同时携带手雷、闪光弹和烟雾弹。对局中按 4 轮换。":
            "按名称、代号或拼音首字母搜索，如「黄金 AK」「白银M4」「hjawm」。",25,618,523,32,14,muted);
        if(!editor)online=Btn(this,"查看微端状态",552,592,205,56,()=>{
            string requested=online.Text;
            ShowSetup();
            setup.Official(requested);
            RefreshState();
        });
        play=Btn(this,"检查本地组件",771,592,229,56,()=>{
            if(editor){DialogResult=DialogResult.OK;return;}
            if(setup.CanPlay){setup.StartRoom();RefreshState();}else ShowSetup();
        },true);
        play.Font=new Font("Microsoft YaHei UI",19,FontStyle.Bold,GraphicsUnit.Pixel);
        overlay=Box(this,bg,0,0,1024,672);
        setup.TopLevel=false;setup.FormBorderStyle=FormBorderStyle.None;
        setup.Location=new Point(160,19);overlay.Controls.Add(setup);
        setup.Selection=()=>gear.Encode();
        setup.Exchange=ExchangeGear;
        Btn(overlay,"返回仓库",20,27,124,43,()=>{overlay.Visible=false;search.Focus();});
        overlay.Visible=false;overlay.BringToFront();
        Filter(-1);RefreshSlots();
        if(editor){
            status.Text="自制大厅    /    修改出战背包";
            play.Text="应用并返回大厅";
            Text="Desert31    ·    搜索武器 / 配装";
            Shown+=delegate{search.Focus();};
        }
        if(badSave)hint.Text="保存的配置无效，已暂用初始装备。下次更改时会保留旧文件。";
        KeyPreview=true;
        KeyDown+=delegate(object s,KeyEventArgs e){
            if(e.KeyCode==Keys.Escape && overlay.Visible){overlay.Visible=false;e.SuppressKeyPress=true;}
            if(e.Control&&e.KeyCode==Keys.F&&!overlay.Visible){search.Focus();search.SelectAll();e.SuppressKeyPress=true;}
        };
        pulse.Tick+=delegate{RefreshState();};
#if PROJECT_HALL
        if(!preview && !editor){
            bool enterOnce=true;
            pulse.Tick+=delegate{
                if(enterOnce && setup.CanPlay && !setup.InRoom){
                    enterOnce=false;
                    setup.StartRoom();
                }
                if(setup.InRoom)enterOnce=false;
            };
        }
#endif
        if(!preview)Shown+=delegate{setup.Prepare();pulse.Start();search.Focus();};
        FormClosing+=delegate(object s,FormClosingEventArgs e){
            if(setup.InRoom && e.CloseReason==CloseReason.UserClosing){
                e.Cancel=true;hint.Text="请先关闭本地大厅或在组件检查页取消校验。";return;}
            pulse.Stop();setup.Shutdown();
        };
        FormClosed+=delegate{pulse.Dispose();};
    }

    string ExchangeGear(bool edit,string data)
    {
        if(edit){
            using(var window=new Hall(true,save,data)){
#if TEST
                window.gear.Bag=5;
                window.gear.Person=19;
                window.gear.Variant=3;
                window.search.Text="黄金 AK";
                window.Equip();
                window.search.Text="沙漠之鹰";
                window.Equip();
                window.search.Text="激光剑";
                window.Equip();
                window.search.Text="黄金高爆";
                window.Equip();
                window.search.Text="闪光弹";
                window.Equip();
                if(hasSmoke){
                    window.search.Text="smoke";
                    window.Equip();
                    Checks.Assert(window.gear.At(Weapon.Smoke).Code=="smoke","search the smoke code");
                }
                Checks.Assert(!window.Visible && !Visible && window.gear.At(2).Code=="laser_sword","hidden search from the original lobby");
                return window.gear.Encode();
#else
                return window.ShowDialog()==DialogResult.OK?window.gear.Encode():data;
#endif
            }
        }
        gear=Gear.Parse(data);
        RefreshSlots();
        Persist("本地大厅配装已同步");
        return data;
    }
    void Persist(string msg)
    {
        if(editor){hint.Text=msg+"    ·    点「应用并返回大厅」保存";return;}
        try{
            if(badSave&&File.Exists(save)){
                if((File.GetAttributes(save)&FileAttributes.ReparsePoint)!=0)throw new IOException();
                File.Copy(save,save+"."+DateTime.Now.ToString("yyyyMMddHHmmssfff")+".bak");
                badSave=false;
            }
            gear.Save(save);hint.Text=msg+"    ·    已保存到本机";hint.ForeColor=muted;
        }catch(Exception){hint.Text=msg+"    ·    无法保存，当前选择仅本次有效。";hint.ForeColor=gold;}
    }
    void RefreshState()
    {
        status.Text=setup.Summary;
        status.ForeColor=setup.CanPlay?mint:gold;
        desk.Enabled=!setup.InRoom;
        play.Text=setup.InRoom?"本地大厅运行中":setup.ShortAction;
        play.Enabled=!setup.InRoom;
        bool local=setup.CanPlay || setup.InRoom;
        play.BackColor=local?gold:band;
        play.ForeColor=local?bg:white;
        online.Text=setup.OfficialAction;
        online.Enabled=!setup.InRoom;
        online.BackColor=local?band:gold;
        online.ForeColor=local?white:bg;
    }
    void ShowSetup(){overlay.Visible=true;overlay.BringToFront();setup.Show();}
    void ShowInfo(string title,string body)
    {
        using(var d=new Form{Text=title,BackColor=bg,ForeColor=white,StartPosition=FormStartPosition.CenterParent,
            MinimizeBox=false,MaximizeBox=false,FormBorderStyle=FormBorderStyle.FixedDialog,
            ClientSize=new Size(700,555),AutoScaleMode=AutoScaleMode.None}){
            TextAt(d,title,24,16,620,44,23,gold,true);
            var content=new RichTextBox{Text=body.Replace("\r\n","\n").Trim(),ReadOnly=true,Font=new Font(
                "Microsoft YaHei UI",16,GraphicsUnit.Pixel),BackColor=card,ForeColor=white,
                BorderStyle=BorderStyle.None,DetectUrls=false,TabStop=false,ScrollBars=RichTextBoxScrollBars.Vertical};
            var sheet=Box(d,card,24,70,652,400);content.SetBounds(17,12,620,376);sheet.Controls.Add(content);
            d.CancelButton=Btn(d,"回到大厅",512,488,164,44,()=>d.Close(),true);
            d.ShowDialog(this);
        }
    }
    void Guide(){ShowInfo("玩家说明    /    安装、配装与开局",Weapon.Resource("PlayerGuide.txt")+"\n\n"+Weapon.Resource("LICENSE"));}
    void Rules(){ShowInfo("普通变异战    /    死亡沙漠",Weapon.Resource("Rules.txt"));}
    void Items(){
        ShowInfo("出战道具    /    8 种全部启用",
            "变异血清\n每回合替普通人抵挡一次感染。变异后失效，不增加生命。\n\n"+
            "变异弹匣\n在普通变异战中提供备弹加成。\n\n"+
            "武器弹匣\n步枪、狙击枪、冲锋枪、机枪、霰弹枪和手枪各有一种弹匣，按武器类别生效。\n\n"+
            "8 种道具均随背包带入，不占用武器栏和投掷位，无需抽取或续期。");
    }
    void Filter(int value)
    {
        filter=value;
        for(int i=0;i<filters.Length;i++){
            filters[i].BackColor=i==value+1?mint:band;filters[i].ForeColor=i==value+1?bg:white;
        }
        RefreshList();
    }
    void RefreshSlots()
    {
        for(int i=0;i<bags.Length;i++){
            bags[i].BackColor=gear.Bag==i?gold:band;bags[i].ForeColor=gear.Bag==i?bg:white;
        }
        for(int i=0;i<slots.Length;i++){
            var w=gear.At(i);
            slots[i].Text=w!=null?w.Name:i==2?"默认匕首":i==Weapon.Smoke&&!hasSmoke?"未收录":"未装备";
            slots[i].ForeColor=w==null?muted:white;
        }
        list.Invalidate();Selected();
    }
    void RefreshList()
    {
        current=Weapon.Search(search.Text,filter);
        list.BeginUpdate();
        try{
            list.Items.Clear();
            foreach(var w in current)list.Items.Add(w.Name);
            empty.Text=!hasSmoke && (filter==Weapon.Smoke ||
                (filter<0 && (search.Text.Contains("烟雾")||search.Text.Trim().Equals("smoke",StringComparison.OrdinalIgnoreCase))))?
                "当前武器库没有可出战的烟雾弹。\n手雷和闪光弹可同时携带，每类限一件。":
                "没找到武器。试试缩短关键词或切换到「全部」。";
            list.Visible=current.Count>0;
            empty.Visible=current.Count==0;
            if(current.Count>0){list.SelectedIndex=0;list.TopIndex=0;}
        }finally{list.EndUpdate();}
        amount.Text=current.Count+" / "+Weapon.All.Count+" 件";
        Selected();
    }
    Weapon SelectedWeapon {get{return list.SelectedIndex<0||list.SelectedIndex>=current.Count?null:current[list.SelectedIndex];}}
    void Selected()
    {
        Weapon w=SelectedWeapon;
        put.Enabled=w!=null && w!=gear.At(w.Slot);
        selection.Text=w==null?(filter==Weapon.Smoke&&!hasSmoke?"可带一枚手雷和一枚闪光弹":"暂无匹配的武器"):w.Name+"    →    背包 "+(gear.Bag+1)+"   /   "+Weapon.Slots[w.Slot];
        put.Text=w==null?"选择武器":!put.Enabled?"已装备":
            gear.At(w.Slot)==null?"装备到"+Weapon.Slots[w.Slot]:"替换"+Weapon.Slots[w.Slot];
    }
    void Equip()
    {
        Weapon w=SelectedWeapon;
        if(w==null || w==gear.At(w.Slot) || setup.InRoom)return;
        var prior=gear.At(w.Slot);
        gear.Equip(w);RefreshSlots();
        string message=w.Name+"    →    背包 "+(gear.Bag+1)+"   /   "+Weapon.Slots[w.Slot];
        if(w.Slot>=Weapon.Grenade && prior!=null)message=w.Name+" 已替换 "+prior.Name+"，每类投掷物限一件";
        Persist(message);
    }
    void DrawRow(object sender,DrawItemEventArgs e)
    {
        if(e.Index<0||e.Index>=current.Count)return;
        var w=current[e.Index];
        bool chosen=(e.State&DrawItemState.Selected)!=0;
        using(var brush=new SolidBrush(chosen?Color.FromArgb(40,71,84):e.Index%2==0?well:Color.FromArgb(22,35,50)))
            e.Graphics.FillRectangle(brush,e.Bounds);
        if(chosen)using(var brush=new SolidBrush(mint))e.Graphics.FillRectangle(brush,0,e.Bounds.Y,3,e.Bounds.Height);
        Action<string,int,int,Color,Font> col=(s,x,width,c,f)=>TextRenderer.DrawText(e.Graphics,s,f,
            new Rectangle(x,e.Bounds.Y,width,e.Bounds.Height),c,TextFormatFlags.Left|TextFormatFlags.VerticalCenter|
            TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix);
        col(w.Name,11,230,chosen?white:w.Name.Contains("黄金")?gold:white,chosen?bold:normal);
        col(w.Kind,258,94,muted,normal);col(Weapon.Slots[w.Slot],361,115,chosen?mint:muted,normal);
        col(w.Year,486,60,muted,normal);
        if(gear.At(w.Slot)==w)col("出战",553,54,mint,bold);
    }
#if TEST
    void Shot(string dir,string name)
    {
        IntPtr h=Handle;
        Action<Control> children=null;children=c=>{foreach(Control v in c.Controls)if(v!=overlay){
            var force=v.Handle;children(v);}};
        children(this);
        using(var bmp=new Bitmap(Width,Height)){
            DrawToBitmap(bmp,new Rectangle(0,0,Width,Height));bmp.Save(Path.Combine(dir,name+".png"));
        }
    }
    internal void ExerciseLobby(string root,string path)
    {
        IntPtr owner=Handle;
        ShowSetup();
        Checks.Assert(!Visible && !setup.Visible && !setup.TopLevel,"component panel stays inside hidden owner");
        setup.ExerciseLobby(root,path);
        var restored=Gear.Read(save);
        Checks.Assert(restored.Encode()==gear.Encode() && gear.Bag==5 && gear.Person==19 && gear.Variant==3 &&
            gear.At(0).Code=="ak47_g" && gear.At(1).Code=="deagle" && gear.At(2).Code=="laser_sword" &&
            gear.At(Weapon.Grenade).Code=="highgrenade_g" && gear.At(Weapon.Flash).Code=="flashgrenade","sixth bag and roles round-trip through the installed warehouse");
        overlay.Visible=false;RefreshState();
        Checks.Assert(!setup.CanPlay && !Visible && play.Text=="检查本地组件" && online.Text=="启动官方微端","missing components return to equipment UI");
        setup.Shutdown();pulse.Dispose();
    }
    internal void Exercise(string dir)
    {
        setup.PreviewState(false);RefreshState();Shot(dir,"hall-first");
        Checks.Assert(online.Text=="启动官方微端" && play.Text=="检查本地组件" && !setup.CanPlay,"official entry stays separate from a missing local room");
        setup.PreviewState(true);RefreshState();
        Checks.Assert(online.Text=="启动官方微端" && play.Text=="进入本地大厅" && setup.CanPlay,"verified local room has priority");
        Shot(dir,"hall");
        search.Text="黄金 AK";Equip();
        Checks.Assert(gear.At(0).Code=="ak47_g" && gear.At(1).Code=="usp45","fuzzy result equips primary only");
        search.Text="沙漠之鹰";Equip();
        search.Text="黄金尼泊尔";Equip();
        gear.Remove(Weapon.Flash);
        search.Text="闪光";Equip();
        search.Text="黄金高爆";Equip();
        Checks.Assert(gear.At(0).Code=="ak47_g" && gear.At(1).Code=="deagle" &&
           gear.At(2).Code=="nbr_knife_g" && gear.At(Weapon.Grenade).Code=="highgrenade_g" &&
           gear.At(Weapon.Flash).Code=="flashgrenade" && gear.At(Weapon.Smoke)==null,"separate throwables and weapons");
        search.Text="投掷物";Shot(dir,"throwables");
        Filter(Weapon.Smoke);Equip();Shot(dir,"smoke");
        Checks.Assert(!put.Enabled && gear.At(Weapon.Flash).Code=="flashgrenade" &&
            gear.At(Weapon.Grenade).Code=="highgrenade_g" &&
            (hasSmoke ? current.Count==1 && gear.At(Weapon.Smoke).Code=="smoke" :
                current.Count==0 && gear.At(Weapon.Smoke)==null),"separate smoke slot");
        search.Text="黄金";Filter(2);Shot(dir,"filtered");
        search.Text="不存在的名称";Equip();
        Checks.Assert(!put.Enabled && current.Count==0 && gear.At(2).Code=="nbr_knife_g","empty result cannot alter a slot");
        gear.Bag=5;RefreshSlots();Filter(-1);search.Text="hjawm";Equip();
        ((ContextMenuStrip)human.Tag).Items[19].PerformClick();
        ((ContextMenuStrip)mutant.Tag).Items[3].PerformClick();
        var restored=Gear.Read(save);
        Checks.Assert(restored.Encode()==gear.Encode()&&restored.Bag==5 && restored.Person==19 && restored.Variant==3 && restored.At(0).Code=="awm_g","save sixth bag and roles");
        restored.Bag=0;
        Checks.Assert(restored.At(0).Code=="ak47_g" && (!hasSmoke || restored.At(Weapon.Smoke).Code=="smoke") &&
            !Visible,"first bag preserved, hidden UI");
        setup.Shutdown();pulse.Dispose();
    }
#endif
}
