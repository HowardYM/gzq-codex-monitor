using System;
using System.Threading;
using System.Drawing;
using System.Windows.Forms;
static class DesktopAlert {
 static volatile string seen="";
 public static bool Seen(string tag){return seen==tag;}
 public static string Show(string title,string body,string tag,long expiry){
  string result="系统未确认";
  var ready=new ManualResetEventSlim();
  var worker=new Thread(delegate(){
   try{
    using(var icon=new NotifyIcon())
    using(var timer=new System.Windows.Forms.Timer{Interval=15000})
    using(var context=new ApplicationContext()){
     icon.Icon=SystemIcons.Information;
     icon.Text="GZQ Codex 额度监控";
     icon.BalloonTipShown+=delegate{seen=tag;result="OK";ready.Set();};
     icon.BalloonTipClosed+=delegate{context.ExitThread();};
     icon.BalloonTipClicked+=delegate{context.ExitThread();};
     timer.Tick+=delegate{context.ExitThread();};
     icon.Visible=true;
     timer.Start();
     icon.ShowBalloonTip(10000,icon.Text+" · "+title,body.Replace("\n","  "),ToolTipIcon.Info);
     Application.Run(context);
     icon.Visible=false;
    }
   }catch(Exception){result="通知失败";}finally{ready.Set();}
  });
  worker.SetApartmentState(ApartmentState.STA);worker.IsBackground=true;worker.Start();
  ready.Wait(5000);
  return result;
 }
}
