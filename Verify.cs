using System;
using System.Threading;
using System.Linq;
using System.Web.Script.Serialization;
class Verify {
 static void Assert(bool value,string label){if(!value)throw new Exception(label);Console.WriteLine("PASS "+label);}
 static Snapshot Sample(long now,long end,double used){
  return new Snapshot{stamp=now*1000,primary=new WindowData{resets_at=end,used_percent=used,window_minutes=300},secondary=new WindowData{resets_at=end,used_percent=used,window_minutes=10080}};
 }
 static void Main(string[] args){try{Run(args);}catch(Exception e){for(;e!=null;e=e.InnerException){Console.WriteLine(e.GetType().Name+" "+e.HResult);try{Console.WriteLine(e.Message);}catch{}}Environment.ExitCode=1;}} static void Run(string[] args){
  if(args.Length>0){
   var stamp=Clock.Now;
   Console.WriteLine(DesktopAlert.Show("OPC 工作台 · Windows 通知测试","这是一条测试通知，当前额度状态未变。","opcTest",stamp+300));
   Thread.Sleep(6000);
   Console.WriteLine("Windows BalloonTipShown="+DesktopAlert.Seen("opcTest"));return;
  }
  long t=1800000000;
  var h=new History();
  Assert(h.Check(Sample(t-2000,t,90),t-2000).Count==0,"10% and before threshold");
  var due=h.Check(Sample(t-1800,t,91),t-1800);
  Assert(due.Count==4,"both 30-minute and low alerts");
  foreach(var n in due)Assert(h.Claim(n,"W")&&!h.Claim(n,"W")&&h.Claim(n,"G"),n.key+" independent channels");
  var json=new JavaScriptSerializer();
  h=json.Deserialize<History>(json.Serialize(h));
  Assert(!h.Check(null,t-15).Any(n=>h.Claim(n,"G")||h.Claim(n,"W")),"restart suppresses duplicates");
  var drift=json.Deserialize<History>(json.Serialize(h));
  Assert(!drift.Check(Sample(t-10,t+5,94),t-10).Any(n=>drift.Claim(n,"W")),"minor time adjustment");
  Assert(h.Check(null,t).Count==0,"expired without data");
  Assert(h.Check(Sample(t-2,t+5000,0),t+1).All(n=>!n.key.Contains("reset")),"pre-reset log cannot confirm");
  h=new History();h.Check(Sample(t-4000,t,81),t-4000);
  Assert(h.Check(null,t-15).Count==2,"wake inside valid warning");
  Assert(h.Check(null,t+60).Count==0,"wake after deadline skips stale warnings");
  Assert(h.Check(Sample(t+70,t+17000,90),t+70).Count==0,"unconfirmed replenishment");
  h=new History();h.Check(Sample(t-4000,t,95),t-4000);
  var reset=h.Check(Sample(t+70,t+17000,8),t+70);
  Assert(reset.Count==2&&reset.All(n=>n.key.Contains("reset")&&h.Claim(n,"W")),"confirmed five-hour and week reset");
  h=json.Deserialize<History>(json.Serialize(h));
  Assert(!h.Check(null,t+80).Any(n=>h.Claim(n,"W")),"restart after reset");
  Assert(h.Check(Sample(t+90,t+17000,95),t+90).Count(n=>n.key.Contains("low")&&h.Claim(n,"W"))==2,"new cycle eligible");
 }
}


