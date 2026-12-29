using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using System.Threading;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using System.Globalization;
using D=System.Collections.Generic.Dictionary<string,object>;

[assembly: System.Reflection.AssemblyTitle("GZQ Codex 额度监控")]
[assembly: System.Reflection.AssemblyProduct("GZQ Codex 额度监控")]
[assembly: System.Reflection.AssemblyVersion("0.3.1.0")]
[assembly: System.Reflection.AssemblyFileVersion("0.3.1.0")]
public class WindowData {
 public double? used_percent;
 public long? resets_at;
 public int window_minutes;
 public bool Valid(int minutes,long stamp) {
  return window_minutes==minutes && used_percent>=0 && used_percent<=100 && resets_at>stamp && resets_at<=stamp+minutes*60+60;
 }
 public int Left {get{return (int)Math.Round(100-used_percent.Value,MidpointRounding.AwayFromZero);}}
}
public class Snapshot {
 public string limit_id;
 public WindowData primary,secondary;
 public long stamp;
}
class Feed {
 readonly string root;
 readonly Action<Snapshot> notify;
 readonly AutoResetEvent change=new AutoResetEvent(false);
 public Feed(string root,Action<Snapshot> notify){this.root=root;this.notify=notify;}
 readonly JavaScriptSerializer json=new JavaScriptSerializer();
 readonly Dictionary<string,long> offsets=new Dictionary<string,long>();
 readonly HashSet<string> dirty=new HashSet<string>();
 FileSystemWatcher watcher;
 public volatile Snapshot latest;
 readonly HashSet<string> replaced=new HashSet<string>();
 DateTime next;
 string active;
 long length;
 void Mark(object o,FileSystemEventArgs e){lock(dirty){dirty.Add(e.FullPath);if(e.ChangeType!=WatcherChangeTypes.Changed)replaced.Add(e.FullPath);}change.Set();}
 public void Run(){
  for(;;){
   try{
    if(watcher==null && Directory.Exists(root)){
     watcher=new FileSystemWatcher(root,"rollout-*.jsonl"){IncludeSubdirectories=true};
     watcher.Created+=Mark;watcher.Changed+=Mark;watcher.Renamed+=Mark;
     watcher.Error+=delegate{lock(dirty)next=DateTime.MinValue;};
     watcher.EnableRaisingEvents=true;
    }
    string[] files;
    lock(dirty){
     if(DateTime.UtcNow>=next){
      int count=2;
      for(int i=0;i<count;i++){
       string dir=Path.Combine(root,DateTime.Today.AddDays(-i).ToString("yyyy/MM/dd",CultureInfo.InvariantCulture));
       if(Directory.Exists(dir))foreach(var f in new DirectoryInfo(dir).GetFiles("rollout-*.jsonl").OrderByDescending(x=>x.LastWriteTimeUtc).Take(8))dirty.Add(f.FullName);
      }
      next=DateTime.UtcNow.AddMinutes(5);
     }
     if(active!=null && File.Exists(active) && new FileInfo(active).Length!=length)dirty.Add(active);
     foreach(var path in replaced)offsets.Remove(path);replaced.Clear();files=dirty.ToArray();dirty.Clear();
    }
    foreach(string path in files){
     try{var before=latest;Read(path);if(latest!=before){active=path;notify(latest);}if(path==active)length=offsets[path];}catch(IOException){if(File.Exists(path))lock(dirty)dirty.Add(path);}catch(UnauthorizedAccessException){}catch(ArgumentException){}catch(InvalidOperationException){}
    }

   }catch(Exception){Thread.Sleep(5000);}
   change.WaitOne(450);
  }
 }
 // Commit only newline-terminated records. A partial write is retried on the next notification.
 void Read(string path){
  long pos;
  if(offsets.TryGetValue(path,out pos)&&pos<0)return;
  using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
   if(f.Length==0||pos==f.Length)return;
   if(pos==0||pos>f.Length){
    string line;
    using(var sr=new StreamReader(f,Encoding.UTF8,true,4096,true))line=sr.ReadLine();
    var meta=json.Deserialize<D>(line);
    if((string)meta["type"]!="session_meta" || !Object.Equals(((D)meta["payload"])["model_provider"],"openai")){offsets[path]=-1;return;}
    pos=Math.Max(0,f.Length-524288);
   }
   f.Position=pos;
   byte[] bytes=new byte[Math.Min(1048576,f.Length-pos)];
   int n=f.Read(bytes,0,bytes.Length),start=0;
   for(int i=0;i<n;i++)if(bytes[i]==10){
    int len=i-start;
    if(len>0 && len<65536 && bytes[start]==123){
     string line=Encoding.UTF8.GetString(bytes,start,len);
     if(line.Contains("\"token_count\"")&&line.Contains("\"rate_limits\"")){
      try{Parse(line);}catch(Exception){}
     }
    }
    start=i+1;
   }
   offsets[path]=pos+(start==0&&n==1048576?n:start);
   if(f.Position<f.Length){lock(dirty)dirty.Add(path);change.Set();}
  }
 }
 void Parse(string line){
  var entry=json.Deserialize<D>(line);
  if((string)entry["type"]!="event_msg")return;
  var p=(D)entry["payload"];
  if((string)p["type"]!="token_count"||p["rate_limits"]==null)return;
  var s=json.ConvertToType<Snapshot>(p["rate_limits"]);
  if(s.limit_id!="codex")return;
  s.stamp=DateTimeOffset.Parse((string)entry["timestamp"],CultureInfo.InvariantCulture).ToUnixTimeMilliseconds();
  long t=s.stamp/1000;
  if(t>Clock.Now+60 || (latest!=null&&latest.stamp>=s.stamp))return;
  if(s.primary!=null&&!s.primary.Valid(300,t))s.primary=null;
  if(s.secondary!=null&&!s.secondary.Valid(10080,t))s.secondary=null;
  if(s.primary!=null||s.secondary!=null)latest=s;
 }
}
static class Clock {
 public static long Now {get{return DateTimeOffset.UtcNow.ToUnixTimeSeconds();}}
 public static string Countdown(long end,long now){return TimeSpan.FromSeconds(end-now).ToString(@"hh\:mm\:ss");}
}
public class Settings {
 public int? X,Y;
 public int Alpha=96;
 public bool Pin=true,Locked;
 public Snapshot Manual;
 public bool WindowsAlerts=true,GmailAlerts;
}
class Widget:Form {
 [DllImport("user32.dll")]static extern bool SetProcessDpiAwarenessContext(IntPtr value);
 [DllImport("user32.dll")]static extern uint GetDpiForWindow(IntPtr h);
 [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,uint flags);
 [DllImport("user32.dll")]static extern IntPtr CreatePopupMenu();
 [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern bool AppendMenu(IntPtr menu,uint flags,IntPtr id,string text);
 [DllImport("user32.dll")]static extern int TrackPopupMenuEx(IntPtr menu,uint flags,int x,int y,IntPtr owner,IntPtr param);
 [DllImport("user32.dll")]static extern bool DestroyMenu(IntPtr menu);
 static readonly string file=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"OPC-QUOTA-001","settings.json");
 static readonly string startup=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup),"GZQ Codex 额度监控.lnk");
 readonly JavaScriptSerializer json=new JavaScriptSerializer();
 Settings cfg=new Settings();
 NativeFeed feed=new NativeFeed();
 readonly Alerts alerts=new Alerts();
 long lastPoll;
 float scale;
 Point? drag;
 readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer{Interval=1000};
 protected override bool ShowWithoutActivation{get{return true;}}
 protected override CreateParams CreateParams{get{var cp=base.CreateParams;cp.ExStyle=(cp.ExStyle|0x08000080)&~0x40000;return cp;}}
 protected override void WndProc(ref Message m){
  if(m.Msg==0x21){m.Result=(IntPtr)3;return;}
  base.WndProc(ref m);
  if(m.Msg==0x2e0)ResizeForDpi();
 }
 void Save(){
  try{
   Directory.CreateDirectory(Path.GetDirectoryName(file));
   string s=json.Serialize(cfg);
   json.Deserialize<Settings>(s);
   File.WriteAllText(file+".tmp",s);
   if(File.Exists(file))File.Replace(file+".tmp",file,file+".bak");else File.Move(file+".tmp",file);
  }catch(IOException){}catch(UnauthorizedAccessException){}
 }
 void ResizeForDpi(){
  scale=GetDpiForWindow(Handle)/96f;
  Size=new Size((int)(224*scale),(int)(128*scale));
  int d=(int)(26*scale);
  using(var p=new GraphicsPath()){
   p.AddArc(0,0,d,d,180,90);p.AddArc(Width-d,0,d,d,270,90);p.AddArc(Width-d,Height-d,d,d,0,90);p.AddArc(0,Height-d,d,d,90,90);p.CloseFigure();
   var old=Region;Region=new Region(p);if(old!=null)old.Dispose();
  }
 }
 void Place(int x,int y){
  var a=Screen.FromRectangle(new Rectangle(x,y,Width,Height)).WorkingArea;
  SetWindowPos(Handle,IntPtr.Zero,Math.Max(a.Left,Math.Min(a.Right-Width,x)),Math.Max(a.Top,Math.Min(a.Bottom-Height,y)),0,0,0x15);
 }
 public Widget(){
  try{cfg=json.Deserialize<Settings>(File.ReadAllText(file))??new Settings();}catch(Exception){}
  Text="GZQ Codex 额度监控";FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;DoubleBuffered=true;
  StartPosition=FormStartPosition.Manual;AutoScaleMode=AutoScaleMode.None;
  BackColor=Color.FromArgb(5,28,49);Opacity=Math.Max(60,Math.Min(cfg.Alpha,100))/100.0;
  var a=Screen.PrimaryScreen.WorkingArea;
  Location=new Point(cfg.X??a.Left,cfg.Y??a.Top);
  ResizeForDpi();Place(cfg.X??(a.Right-Width-(int)(20*scale)),cfg.Y??(a.Top+(int)(62*scale)));
  TopMost=cfg.Pin;
  feed.Changed=delegate{if(IsHandleCreated&&!IsDisposed)BeginInvoke((Action)(()=>Invalidate()));};
  Microsoft.Win32.SystemEvents.PowerModeChanged+=Power;
  System.Net.NetworkInformation.NetworkChange.NetworkAvailabilityChanged+=Network;
  FormClosed+=delegate{
   Microsoft.Win32.SystemEvents.PowerModeChanged-=Power;
   System.Net.NetworkInformation.NetworkChange.NetworkAvailabilityChanged-=Network;
   feed.Close();
  };
  new Thread(feed.Run){IsBackground=true}.Start();
  timer.Tick+=delegate{
   if(cfg.Manual!=null&&feed.latest!=null&&feed.latest.stamp>cfg.Manual.stamp){cfg.Manual=null;Save();}
   var live=feed.Live(Clock.Now);
   if(live!=null && Math.Abs(Clock.Now-lastPoll)>=2){
    lastPoll=Clock.Now;
    alerts.Poll(live,cfg.WindowsAlerts,cfg.GmailAlerts);
   }
   Invalidate();
  };
  timer.Start();
 }
 void Power(object sender,Microsoft.Win32.PowerModeChangedEventArgs e){if(e.Mode==Microsoft.Win32.PowerModes.Resume)feed.Refresh();}
 void Network(object sender,System.Net.NetworkInformation.NetworkAvailabilityEventArgs e){if(e.IsAvailable)feed.Refresh();}
 protected override void OnMouseDown(MouseEventArgs e){
  if(e.Button==MouseButtons.Left&&!cfg.Locked){drag=e.Location;Capture=true;}
 }
 protected override void OnMouseMove(MouseEventArgs e){
  if(drag.HasValue&&e.Button==MouseButtons.Left)Place(Cursor.Position.X-drag.Value.X,Cursor.Position.Y-drag.Value.Y);
 }
 protected override void OnMouseUp(MouseEventArgs e){
  if(drag.HasValue){drag=null;Capture=false;cfg.X=Left;cfg.Y=Top;Save();}
  if(e.Button==MouseButtons.Right)MenuAtCursor();
 }
 void MenuAtCursor(){
  var menu=CreatePopupMenu();
  Action<int,string,bool> add=(id,name,on)=>AppendMenu(menu,on?8u:0u,(IntPtr)id,name);
  AppendMenu(menu,1,IntPtr.Zero,"GZQ Codex 额度监控  v0.3.1");
  add(1,"窗口置顶",cfg.Pin);add(2,"锁定位置",cfg.Locked);add(3,"登录时启动",File.Exists(startup));
  var sub=CreatePopupMenu();
  foreach(int i in new[]{65,75,85,92,96,100})AppendMenu(sub,cfg.Alpha==i?8u:0u,(IntPtr)i,i+"%");
  AppendMenu(menu,16,sub,"不透明度");
  AppendMenu(menu,2048,IntPtr.Zero,null);
  add(4,"手动校准…",cfg.Manual!=null);add(5,"恢复自动同步",cfg.Manual==null);
  var s=feed.confirmed;
  add(10,"立即刷新",false);
  AppendMenu(menu,1,IntPtr.Zero,feed.status);
  if(s!=null)AppendMenu(menu,1,IntPtr.Zero,"最后成功同步  "+DateTimeOffset.FromUnixTimeMilliseconds(s.stamp).LocalDateTime.ToString("MM/dd HH:mm:ss"));
  AppendMenu(menu,2048,IntPtr.Zero,null);
  add(7,"Windows 通知",cfg.WindowsAlerts);
  add(8,"Gmail 邮件通知",cfg.GmailAlerts);
  add(9,"Gmail 授权与收件地址…",false);
  if(alerts.status!="")AppendMenu(menu,1,IntPtr.Zero,"最近提醒  "+alerts.status);
  add(6,"退出",false);
  int n=TrackPopupMenuEx(menu,258,Cursor.Position.X,Cursor.Position.Y,Handle,IntPtr.Zero);
  DestroyMenu(menu);
  if(n==0)return;
  if(n==6){Close();return;}
  if(n==10){feed.Refresh();return;}
  if(n==7)cfg.WindowsAlerts=!cfg.WindowsAlerts;
  if(n==8)cfg.GmailAlerts=!cfg.GmailAlerts&&(Gmail.Ready()||Gmail.Setup(this));
  if(n==9&&Gmail.Setup(this))cfg.GmailAlerts=true;
  if(n==1){cfg.Pin=!cfg.Pin;SetWindowPos(Handle,(IntPtr)(cfg.Pin?-1:-2),0,0,0,0,19);}
  if(n==2)cfg.Locked=!cfg.Locked;
  if(n==3){
   try{
    if(File.Exists(startup))File.Delete(startup);
    else{
     dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
     dynamic link=shell.CreateShortcut(startup);
     link.TargetPath=Application.ExecutablePath;link.Save();
    }
   }catch(Exception){MessageBox.Show("无法更改登录启动项。");}
  }
  if(n==4)Calibrate();
  if(n==5)cfg.Manual=null;
  if(n>=60){cfg.Alpha=n;Opacity=n/100.0;}
  Save();Invalidate();
 }
 void Calibrate(){
  using(var f=new Form{Text="GZQ Codex 额度监控 · 校准",FormBorderStyle=FormBorderStyle.FixedDialog,StartPosition=FormStartPosition.CenterScreen,ShowInTaskbar=false,MaximizeBox=false,MinimizeBox=false,ClientSize=new Size(344,164),TopMost=true}){
   var input=new TextBox[2];var reset=new TextBox[2];
   f.Controls.Add(new Label{Text="剩余 (%)                 本地重置时间  yyyy-MM-dd HH:mm",Left=10,Top=12,Width=330});
   for(int i=0;i<2;i++){
    int y=40+i*34;
    f.Controls.Add(new Label{Text=i==0?"5 小时":"每周",Left=10,Top=y+4,Width=55});
    f.Controls.Add(input[i]=new TextBox{Left=68,Top=y,Width=52});
    f.Controls.Add(reset[i]=new TextBox{Left=132,Top=y,Width=196});
   }
   var ok=new Button{Text="保存",Left=250,Top=122};
   f.Controls.Add(ok);f.Controls.Add(new Label{Text="未知项留空，新日志会覆盖校准。",Left=10,Top=127,Width=230});
   ok.Click+=delegate{
    var w=new WindowData[2];
    for(int i=0;i<2;i++){
     if(input[i].Text==""&&reset[i].Text=="")continue;
     int value;DateTime end;
     if(!int.TryParse(input[i].Text,out value)||value<0||value>100||!DateTime.TryParseExact(reset[i].Text.Trim(),new[]{"yyyy-MM-dd HH:mm","yyyy-MM-dd HH:mm:ss"},CultureInfo.InvariantCulture,DateTimeStyles.None,out end)||end<=DateTime.Now||end>DateTime.Now.AddMinutes(i==0?300:10080)){
      MessageBox.Show(f,"请同时填写 0–100 的剩余百分比和对应周期内的未来重置时间。");return;
     }
     w[i]=new WindowData{used_percent=100-value,resets_at=new DateTimeOffset(end).ToUnixTimeSeconds(),window_minutes=i==0?300:10080};
    }
    cfg.Manual=w[0]==null&&w[1]==null?null:new Snapshot{primary=w[0],secondary=w[1],stamp=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()};
    f.Close();
   };
   f.ShowDialog(this);
  }
 }
 static readonly Color gold=Color.FromArgb(244,211,151),soft=Color.FromArgb(203,222,237);
 static Color Tint(WindowData w){return w==null?soft:w.used_percent>90?Color.FromArgb(255,95,96):w.used_percent>80?Color.FromArgb(255,166,66):gold;}
 void LabelAt(Graphics g,string text,float x,float y,float size,Color color,bool right=false,bool bold=false,string family="Microsoft YaHei UI"){
  using(var font=new Font(family,size*scale,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel))
  using(var brush=new SolidBrush(color))
  using(var fmt=new StringFormat{Alignment=right?StringAlignment.Far:StringAlignment.Near,LineAlignment=StringAlignment.Center})
   g.DrawString(text,font,brush,x*scale,y*scale,fmt);
 }
 static WindowData Current(WindowData w,long now){return w!=null&&w.resets_at>now?w:null;}
 protected override void OnPaint(PaintEventArgs e){
  var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
  using(var bg=new LinearGradientBrush(ClientRectangle,Color.FromArgb(11,44,72),Color.FromArgb(4,23,43),65f))g.FillRectangle(bg,ClientRectangle);
  LabelAt(g,"GZQ Codex 额度监控",12,13,11,gold,false,true);
  g.TranslateTransform(0,20*scale);
  long now=Clock.Now;var raw=feed.confirmed;var s=feed.Live(now);var m=NativeFeed.Current(cfg.Manual,now);
  var a=Current(m!=null&&m.primary!=null?m.primary:s==null?null:s.primary,now);
  var b=Current(m!=null&&m.secondary!=null?m.secondary:s==null?null:s.secondary,now);
  bool empty=a!=null&&a.Left==0;
  LabelAt(g,empty?"额度已用完":"5 小时剩余",12,18,13,empty?Tint(a):Color.White,false,true);
  if(m!=null)LabelAt(g,"手动",94,18,10,gold);
  LabelAt(g,a==null?"数据待同步":a.Left+"%",212,17,a==null?13:20,Tint(a),true,true);
  using(var pen=new Pen(Color.FromArgb(58,83,104),5*scale){StartCap=LineCap.Round,EndCap=LineCap.Round}){
   g.DrawLine(pen,16*scale,37*scale,208*scale,37*scale);
   if(a!=null&&a.Left>0){pen.Color=Tint(a);g.DrawLine(pen,16*scale,37*scale,(16+1.92f*a.Left)*scale,37*scale);}
   pen.Width=1;pen.Color=Color.FromArgb(55,80,103);g.DrawLine(pen,14*scale,74*scale,210*scale,74*scale);
  }
  if(a!=null){
   var end=DateTimeOffset.FromUnixTimeSeconds(a.resets_at.Value).LocalDateTime;
   LabelAt(g,Clock.Countdown(a.resets_at.Value,now),12,57,16,Color.White,false,true,"Consolas");
   LabelAt(g,(end.Date>DateTime.Today?"明日 ":"")+end.ToString("HH:mm:ss")+" 重置",212,57,11,soft,true);
  }else LabelAt(g,"重置时间待同步",12,57,12,soft);
  LabelAt(g,"每周剩余",12,90,12,Color.White);
  if(raw!=null)LabelAt(g,(s==null?"上次 ":s!=raw?"复核中 ":"同步 ")+DateTimeOffset.FromUnixTimeMilliseconds(raw.stamp).LocalDateTime.ToString("HH:mm:ss"),79,90,9,soft,false,false,"Microsoft YaHei UI");
  LabelAt(g,b==null?"待同步":b.Left+"%",212,90,14,Tint(b),true,true);
 }
 [STAThread]static void Main(){
  bool first;
  using(var mutex=new Mutex(true,@"Local\OPC-Quota-001",out first)){
   if(!first)return;
   SetProcessDpiAwarenessContext((IntPtr)(-4));Application.EnableVisualStyles();Application.Run(new Widget());
  }
 }
}

