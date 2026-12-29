using System;
using System.Text;
using System.Net;
using System.Net.Mail;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Drawing;
using System.Threading;

static class Gmail {
 const string Target="OPC-QUOTA-001/Gmail";
 [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
 struct Credential {
  public uint flags,type;
  public string target,comment;
  public long modified;
  public uint size;
  public IntPtr data;
  public uint persist,count;
  public IntPtr attributes;
  public string alias,user;
 }
 [DllImport("advapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern bool CredWrite(ref Credential c,int flags);
 [DllImport("advapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern bool CredRead(string name,int type,int flags,out IntPtr p);
 [DllImport("advapi32.dll")]static extern void CredFree(IntPtr p);
 static Credential Read(out string password){
  IntPtr p;password=null;
  if(!CredRead(Target,1,0,out p))return new Credential();
  try{
   var c=(Credential)Marshal.PtrToStructure(p,typeof(Credential));
   password=Marshal.PtrToStringUni(c.data,(int)c.size/2);
   return c;
  }finally{CredFree(p);}
 }
 static bool Write(string from,string to,string password){
  var c=new Credential{type=1,target=Target,user=from,comment=to,persist=2,size=(uint)password.Length*2,data=Marshal.StringToCoTaskMemUni(password)};
  try{return CredWrite(ref c,0);}finally{Marshal.ZeroFreeCoTaskMemUnicode(c.data);}
 }
 public static string Send(string title,string body){
  string password;
  var cred=Read(out password);
  if(password==null)return "未授权";
  using(var client=new SmtpClient("smtp.gmail.com",587){EnableSsl=true,UseDefaultCredentials=false,Credentials=new NetworkCredential(cred.user,password),Timeout=15000})
  using(var msg=new MailMessage(cred.user,cred.comment,"【GZQ Codex 额度监控】"+title,body){SubjectEncoding=Encoding.UTF8,BodyEncoding=Encoding.UTF8}){
   client.Send(msg);
  }
  return "OK";
 }
 static bool Valid(string address){
  try{return new MailAddress(address).Address==address;}catch(Exception){return false;}
 }
 static string DefaultAddress(){try{return System.IO.File.ReadAllText(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"OPC-QUOTA-001","recipient.txt")).Trim();}catch{return "";}}
 public static bool Setup(Form owner){
  using(var f=new Form{Text="GZQ Codex 额度监控 · Gmail",StartPosition=FormStartPosition.CenterScreen,FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,ShowInTaskbar=false,TopMost=true,ClientSize=new Size(415,230)}){
   var boxes=new TextBox[3];
   string ignored;var old=Read(out ignored);ignored=null;
   for(int i=0;i<3;i++){
    f.Controls.Add(new Label{Left=12,Top=20+i*36,Width=120,Text=new[]{"Gmail 发件地址","确认收件地址","应用专用密码"}[i]});
    f.Controls.Add(boxes[i]=new TextBox{Left=138,Width=257,Top=16+i*36,UseSystemPasswordChar=i==2});
   }
   boxes[0].Text=old.user??DefaultAddress();boxes[1].Text=old.comment??DefaultAddress();
   var link=new LinkLabel{Text="打开 Google 应用专用密码页面",Left=14,Top=126,Width=330};
   link.LinkClicked+=delegate{System.Diagnostics.Process.Start("https://myaccount.google.com/apppasswords");};
   f.Controls.Add(link);
   f.Controls.Add(new Label{Left=14,Top=153,Width=390,Text="仅输入 16 位应用专用密码，保存在 Windows 凭据管理器。"});
   var save=new Button{Text="保存并启用",Left=278,Width=118,Top=189,Height=29};
   f.Controls.Add(save);
   save.Click+=delegate{
    string from=boxes[0].Text.Trim(),to=boxes[1].Text.Trim(),pass=boxes[2].Text.Replace(" ","");
    if(!Valid(from)||!Valid(to)||!System.Text.RegularExpressions.Regex.IsMatch(pass,"^[A-Za-z0-9]{16}$")){
     MessageBox.Show(f,"请核对地址和 16 位应用专用密码。");return;
    }
    if(!Write(from,to,pass)){MessageBox.Show(f,"Windows 凭据保存失败。");return;}
    boxes[2].Clear();f.DialogResult=DialogResult.OK;
   };
   return f.ShowDialog(owner)==DialogResult.OK;
  }
 }
 public static bool Ready(){IntPtr p;if(!CredRead(Target,1,0,out p))return false;CredFree(p);return true;}
}

