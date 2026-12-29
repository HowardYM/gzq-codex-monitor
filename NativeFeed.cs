using System;
using System.Diagnostics;
using System.Threading;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using D=System.Collections.Generic.Dictionary<string,object>;

// Only the native account snapshot is authoritative. Same-cycle usage increases can be shown while rechecking.
sealed class NativeFeed {
 readonly JavaScriptSerializer json=new JavaScriptSerializer();
 readonly AutoResetEvent wake=new AutoResetEvent(false);
 readonly string sessionHome=Environment.GetEnvironmentVariable("CODEX_HOME")??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".codex");
 readonly string exeCache=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"OPC-QUOTA-001","native-path.txt");
 Process child;
 int seq;
 volatile bool closed;
 readonly object gate=new object();
 public volatile Snapshot latest;
 public volatile Snapshot confirmed;
 public static bool CanAdvance(Snapshot a,Snapshot b){
  if(a==null||b==null||b.limit_id!="codex"||b.stamp<=a.stamp)return false;
  var x=a.primary;var y=a.secondary;var u=b.primary;var v=b.secondary;
  return x!=null&&y!=null&&u!=null&&v!=null&&x.resets_at==u.resets_at&&y.resets_at==v.resets_at
   &&u.used_percent>=x.used_percent&&v.used_percent>=y.used_percent
   &&(u.used_percent>x.used_percent||v.used_percent>y.used_percent);
 }
 public Snapshot Live(long now){return Fresh(confirmed,now)?Current(latest,now):null;}
 void Paint(){try{if(!closed&&Changed!=null)Changed();}catch(InvalidOperationException){}}

 public volatile string status="正在同步";
 public Action Changed;
 long lastHint;
 string host="";
 public void Refresh(){wake.Set();}
 public void Close(){closed=true;wake.Set();Stop();}
 public static bool Fresh(Snapshot s,long now){return s!=null && s.stamp/1000<=now && now-s.stamp/1000<=120;}
 public static Snapshot Current(Snapshot s,long now){
  if(!Fresh(s,now))return null;
  return s;
 }
 void Hint(Snapshot s){
  var a=latest;
  if(!Fresh(s,Clock.Now)||a==null||s.stamp<=a.stamp||s.stamp<=Interlocked.Read(ref lastHint))return;
  Interlocked.Exchange(ref lastHint,s.stamp);
  if(!Different(s.primary,a.primary)&&!Different(s.secondary,a.secondary))return;
  lock(gate){
   if(Fresh(confirmed,Clock.Now)&&CanAdvance(latest,s)){latest=s;Paint();}
  }
  Refresh();
 }
 static bool Different(WindowData x,WindowData y){return x!=null && (y==null||x.used_percent!=y.used_percent||x.resets_at!=y.resets_at);}
 static bool Trusted(string path){
  return !String.IsNullOrEmpty(path)&&Path.GetFullPath(path).StartsWith(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),@"WindowsApps\OpenAI.Codex_"),StringComparison.OrdinalIgnoreCase)
   &&path.EndsWith(@"\app\resources\codex.exe",StringComparison.OrdinalIgnoreCase)&&File.Exists(path);
 }
 string Locate(){
  foreach(var p in Process.GetProcessesByName("codex"))using(p){
   try{
    string path=p.MainModule.FileName;
    if(!Trusted(path))continue;
    try{Directory.CreateDirectory(Path.GetDirectoryName(exeCache));File.WriteAllText(exeCache,path);}catch(IOException){}
    return path;
   }catch(Exception){}
  }
  string cached=File.ReadAllText(exeCache);
  if(Trusted(cached))return cached;
  throw new FileNotFoundException();
 }
 void Stop(){
  var p=Interlocked.Exchange(ref child,null);
  if(p==null)return;
  try{p.StandardInput.Close();if(!p.WaitForExit(1200))p.Kill();}catch(Exception){}
  p.Dispose();
 }
 D Call(string method,object parameters){
  var p=child;
  int id=++seq;
  p.StandardInput.WriteLine(json.Serialize(new{id,method,@params=parameters}));
  var until=DateTime.UtcNow.AddSeconds(12);
  for(;;){
   var line=p.StandardOutput.ReadLineAsync();
   if(!line.Wait(Math.Max(1,(int)(until-DateTime.UtcNow).TotalMilliseconds)))throw new TimeoutException();
   if(line.Result==null)throw new EndOfStreamException();
   var msg=json.Deserialize<D>(line.Result);
   if(!msg.ContainsKey("id")||!Object.Equals(msg["id"],id))continue;
   if(msg.ContainsKey("error")){
    string raw=json.Serialize(msg["error"]);
    if(raw.Contains("429")||raw.IndexOf("too many",StringComparison.OrdinalIgnoreCase)>=0)throw new Busy();
    throw new InvalidDataException();
   }
   return (D)msg["result"];
  }
 }
 class Busy:Exception{}
 void Connect(){
  Stop();
  var info=new ProcessStartInfo(Locate(),"app-server --listen stdio://"){
   UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,
   RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,WorkingDirectory=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)};
  info.EnvironmentVariables["CODEX_HOME"]=sessionHome;
  var p=Process.Start(info);child=p;
  p.ErrorDataReceived+=delegate{};p.BeginErrorReadLine();
  if(closed){Stop();return;}
  var init=Call("initialize",new{clientInfo=new{name="gzq_codex_monitor",version="0.3.1"}});
  if(!String.Equals(Path.GetFullPath((string)init["codexHome"]).TrimEnd('\\'),Path.GetFullPath(sessionHome).TrimEnd('\\'),StringComparison.OrdinalIgnoreCase))throw new InvalidDataException();
  p.StandardInput.WriteLine("{\"method\":\"initialized\",\"params\":{}}");
 }
 static WindowData Parse(D w,int duration,long now){
  if(w==null||w["usedPercent"]==null||w["resetsAt"]==null)return null;
  var v=new WindowData{used_percent=Convert.ToDouble(w["usedPercent"]),resets_at=Convert.ToInt64(w["resetsAt"]),window_minutes=Convert.ToInt32(w["windowDurationMins"])};
  return v.Valid(duration,now)?v:null;
 }
 internal static Snapshot Decode(D result,long ms){
  object map,value;
  if(result.TryGetValue("rateLimitsByLimitId",out map)&&map is D && ((D)map).TryGetValue("codex",out value)){}
  else value=result["rateLimits"];
  D r=(D)value;
  if(!Object.Equals(r["limitId"],"codex"))throw new InvalidDataException();
  var s=new Snapshot{limit_id="codex",stamp=ms,primary=Parse((D)r["primary"],300,ms/1000),secondary=Parse((D)r["secondary"],10080,ms/1000)};
  if(s.primary==null&&s.secondary==null)throw new InvalidDataException();
  return s;
 }
 public void Run(){
  var hints=new Feed(Path.Combine(sessionHome,"sessions"),Hint);
  new Thread(hints.Run){IsBackground=true}.Start();
  long due=0,block=0,checkHost=0;
  bool requested=true;
  while(!closed){
   long now=Clock.Now;
   if(now>=checkHost){
    var ps=Process.GetProcessesByName("codex");
    var own=child;int exclude=0;
    try{if(own!=null)exclude=own.Id;}catch(InvalidOperationException){}
    string ids=String.Join(",",ps.Where(x=>x.Id!=exclude).Select(x=>x.Id).OrderBy(x=>x));
    foreach(var p in ps)p.Dispose();
    if(host!=ids){if(checkHost!=0){Stop();requested=true;}host=ids;}
    checkHost=now+2;
   }
   if((requested||now>=due)&&now>=block){
    requested=false;status="正在同步";
    try{
     if(child==null||child.HasExited)Connect();
     if(closed)return;
     long start=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
     var result=Call("account/rateLimits/read",new{});
     var s=Decode(result,DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
     lock(gate){
      confirmed=s;
      if(latest==null||latest.stamp<=start||!CanAdvance(new Snapshot{primary=s.primary,secondary=s.secondary,stamp=start},latest))latest=s;
      status="原生接口";
     }
     due=now+30;block=now+2;
     foreach(var w in new[]{s.primary,s.secondary})if(w!=null)due=Math.Min(due,w.resets_at.Value);
     Paint();
    }catch(Busy){status="接口限流";block=due=Clock.Now+120;}
    catch(Exception e){status=e is TimeoutException?"请求超时":"复核失败";Stop();due=Clock.Now+30;block=Clock.Now+3;}
   }
   if(wake.WaitOne(250))requested=true;
  }
 }
}
