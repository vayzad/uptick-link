using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Net;
using System.Net.Security;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;

namespace UptickDesk {
 public sealed class LiveFeed : IDisposable {
    public Action<string> Status;
    public Action<Signal> Received;
    public Action<string> Prompt;
    const string Print="9555C13E543EC986AF73497A54AF8145297A7A5040B7D6D286A8B01D72530429";
    const string Url="https://45.89.107.17:18443/v1/events";
    readonly string file=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"UptickLink","access.dat");
    volatile bool stopped;
    volatile string key="";
    volatile HttpWebRequest current;
    readonly AutoResetEvent changed=new AutoResetEvent(false);
    public void Start(){
        try{key=Encoding.ASCII.GetString(ProtectedData.Unprotect(File.ReadAllBytes(file),null,DataProtectionScope.CurrentUser));}catch{key="";}
        new Thread(Run){IsBackground=true,Name="Link"}.Start();
    }
    public bool Use(string value){
        value=value.Trim();
        if(!Regex.IsMatch(value,@"^UL1_[a-zA-Z0-9_-]{43}$"))return false;
        key=value;
        var active=current;if(active!=null)active.Abort();
        changed.Set();return true;
    }
    public static HttpWebRequest Connect(string token){
        ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
        var r=(HttpWebRequest)WebRequest.Create(Url);
        r.Proxy=null;r.AllowAutoRedirect=false;r.Timeout=7500;r.ReadWriteTimeout=20000;r.KeepAlive=false;
        r.ServerCertificateValidationCallback=(sender,cert,chain,errors)=>{
            if(cert==null || (errors & ~SslPolicyErrors.RemoteCertificateChainErrors)!=0)return false;
            using(var h=SHA256.Create())
            using(var leaf=new System.Security.Cryptography.X509Certificates.X509Certificate2(cert)){
                var now=DateTime.Now;
                return now>=leaf.NotBefore && now<leaf.NotAfter
                    && BitConverter.ToString(h.ComputeHash(cert.GetRawCertData())).Replace("-","")==Print;
            }
        };
        r.Headers[HttpRequestHeader.Authorization]="Bearer "+token;
        return r;
    }
    void Run(){
        string persisted=key;
        if(key==""){Status("Ключ");Prompt("");}
        while(!stopped){
            if(key==""){changed.WaitOne(1200);continue;}
            string token=key;
            Status("Связь…");
            try{
                var r=Connect(token);current=r;
                if(token!=key || stopped)continue;
                using(var reply=r.GetResponse())using(var input=new StreamReader(reply.GetResponseStream(),Encoding.UTF8)){
                    if(persisted!=token){
                        try{Directory.CreateDirectory(Path.GetDirectoryName(file));File.WriteAllBytes(file,ProtectedData.Protect(Encoding.ASCII.GetBytes(token),null,DataProtectionScope.CurrentUser));persisted=token;}
                        catch{Prompt("Не удалось сохранить ключ в профиле Windows");}
                    }
                    bool ready=false;
                    while(!stopped && token==key){
                        string line=input.ReadLine();if(line==null)break;
                        if(line==": ready"||line==": waiting"){ready=line==": ready";Status(ready?"VPS":"Пауза");}
                        if(ready && line.StartsWith("data: ") && line.Length<16384){
                            var e=Json.Read<Signal>(line.Substring(6));if(e!=null && token==key)Received(e);
                        }
                    }
                }
            }catch(WebException e){
                using(var res=e.Response as HttpWebResponse){
                    if(token!=key)continue;
                    if(res!=null && res.StatusCode==HttpStatusCode.Unauthorized){
                        key="";Status("Ключ");Prompt("Ключ отклонён. Проверь доступ в боте.");continue;
                    }
                    if(res!=null && res.StatusCode==HttpStatusCode.Conflict){Status("Уже онлайн");changed.WaitOne(6000);continue;}
                }
            }catch{}
            finally{current=null;}
            if(!stopped && token==key){Status("Повтор…");changed.WaitOne(2600);}
        }
    }
    public void Dispose(){stopped=true;changed.Set();var r=current;if(r!=null)r.Abort();}
 }
 partial class Widget{
    void ShowAccess(string msg){
        if(edit!=null)Toggle();if(draft!=null)Design();
        Get<Border>("access").Visibility=Visibility.Visible;
        LayoutWindow();Get<ScrollViewer>("body").ScrollToTop();
        Rows();
        T("keyMessage").Text=msg==""?"Напиши /key в @VayzUptickBot и вставь ответ. Повторный запрос заменит старый ключ.":msg;
    }
    void WireKey(){
        B("keyButton").Visibility=Visibility.Visible;
        When("keyButton",()=>{var pane=Get<Border>("access");if(pane.IsVisible){pane.Visibility=Visibility.Collapsed;LayoutWindow();Rows();}else ShowAccess("");});
        feed.Prompt=msg=>Post(()=>ShowAccess(msg));
        When("goBot",()=>{try{Process.Start(new ProcessStartInfo("https://t.me/VayzUptickBot"){UseShellExecute=true});}catch{Note("@VayzUptickBot  ·  /key");}});
        Action enter=()=>{
            var field=Get<PasswordBox>("keyBox");
            if(!feed.Use(field.Password)){T("keyMessage").Text="Вставь полный ключ из сообщения бота.";return;}
            field.Clear();Get<Border>("access").Visibility=Visibility.Collapsed;LayoutWindow();Rows();
        };
        When("enterKey",enter);
        Get<PasswordBox>("keyBox").KeyDown+=(s,e)=>{if(e.Key==System.Windows.Input.Key.Enter)enter();};
    }
 }
}
