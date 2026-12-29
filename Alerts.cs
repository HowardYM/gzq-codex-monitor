using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

public class Cycle {
 public long end,stamp,confirmed,period;
 public double used;
 public bool restored;
 public void Observe(WindowData w,long time,long now,int minutes){
  if(w==null||time<=stamp||time>now||!w.Valid(minutes,time)||w.resets_at<=now)return;
  long next=w.resets_at.Value;
  if(next!=end){
   if(next<end)return;
   if(end==0||time>=end){
    restored=end!=0 && (w.used_percent.Value<used||w.used_percent.Value==0);
    confirmed=end;period=next;
   }
   end=next;
  }
  stamp=time;used=w.used_percent.Value;

 }
}
public class Notice {
 public string key,title,body,tag;
 public long expiry;
}
public class History {
 public Cycle five=new Cycle(),week=new Cycle();
 public Dictionary<string,long> sent=new Dictionary<string,long>();
 public string status="";
 public static string Date(long t){return DateTimeOffset.FromUnixTimeSeconds(t).LocalDateTime.ToString("MM-dd HH:mm:ss");}
 static string Left(Cycle c,long now){return c.end>now?(100-c.used).ToString("0.##")+"%":"待同步";}
 public List<Notice> Check(Snapshot s,long now){
  if(s!=null){
   five.Observe(s.primary,s.stamp/1000,now,300);
   week.Observe(s.secondary,s.stamp/1000,now,10080);
  }
  var items=new List<Notice>();
  foreach(var c in new[]{five,week}){
   if(c.end<=now)continue;
   string name=c==five?"5 小时":"每周",id=c==five?"5":"7";
   Action<string,string,long,long> add=(kind,what,period,expiry)=>{
    string title="Codex "+name+"额度"+what;
    string body=name+"额度："+what+"\n5 小时剩余："+Left(five,now)+"\n每周剩余："+Left(week,now)+"\n本周期重置时间："+Date(c.end);
    if(kind=="reset" && five.end>now && week.end>now && five.used<100 && week.used<100)body+="\n可以继续安排工作。";
    items.Add(new Notice{key=id+kind+period,tag=id+kind,title=title,body=body,expiry=expiry});
   };
   if(c.restored && c.used<100)add("reset","已重置",c.confirmed,c.end);
   if(c.end-now<=1800)add("soon","将在 "+Date(c.end)+" 重置",c.period,c.end);
   if(c.used>90)add("low","剩余低于 10%",c.period,c.end);
  }
  return items;
 }
 public bool Claim(Notice item,string channel){
  string key=channel+item.key;
  if(sent.ContainsKey(key))return false;
  sent[key]=item.expiry;
  return true;
 }
}
class Alerts {
 readonly string path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"OPC-QUOTA-001","alerts.json");
 readonly JavaScriptSerializer json=new JavaScriptSerializer();
 History state;
 string saved;
 int busy;
 public volatile string status="";
 public Alerts(){
  try{
   state=File.Exists(path)?json.Deserialize<History>(File.ReadAllText(path)):new History();
   status=state.status;
  }catch(Exception){state=null;status="记录异常，已暂停通知";}
 }
 void Save(){
  string data=json.Serialize(state);
  if(data==saved)return;
  Directory.CreateDirectory(Path.GetDirectoryName(path));
  using(var f=new FileStream(path+".tmp",FileMode.Create,FileAccess.Write,FileShare.None)){
   byte[] bytes=Encoding.UTF8.GetBytes(data);f.Write(bytes,0,bytes.Length);f.Flush(true);
  }
  if(File.Exists(path))File.Replace(path+".tmp",path,path+".bak");else File.Move(path+".tmp",path);
  saved=data;
 }
 public void Poll(Snapshot snapshot,bool win,bool mail){
  if(state==null||Interlocked.Exchange(ref busy,1)!=0)return;
  ThreadPool.QueueUserWorkItem(delegate{
   try{
    long now=Clock.Now;
    if(!NativeFeed.Fresh(snapshot,now))return;
    var items=state.Check(snapshot,now);
    foreach(var key in state.sent.Where(x=>x.Value<now-86400*8).Select(x=>x.Key).ToList())state.sent.Remove(key);
    Save();
    foreach(string channel in new[]{"W","G"}){
     if(channel=="W"?!win:!mail||!System.Net.NetworkInformation.NetworkInterface.GetIsNetworkAvailable())continue;
     foreach(var item in items){
      if(!NativeFeed.Fresh(snapshot,Clock.Now))break;
      if(item.key.StartsWith("5")?snapshot.primary==null:snapshot.secondary==null)continue;
      if(item.expiry<=Clock.Now||!state.Claim(item,channel))continue;
      // Reserve on disk before dispatch. Never retransmit after an ambiguous send.
      try{Save();}catch{state.sent.Remove(channel+item.key);throw;}
      try{
       string result=channel=="W"?DesktopAlert.Show(item.title,item.body,item.tag,item.expiry):Gmail.Send(item.title,item.body);
       state.status=(channel=="W"?"Windows ":"Gmail ")+result;
      }catch(Exception){state.status=(channel=="W"?"Windows":"Gmail")+" 发送失败，请检查设置";}
      status=state.status;Save();
     }
    }
   }catch(Exception){status="提醒记录读写失败";}
   finally{Interlocked.Exchange(ref busy,0);}
  });
 }
}
