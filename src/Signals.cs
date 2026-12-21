using System;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Diagnostics;
using System.Globalization;

namespace UptickDesk {
 public class Settings {
    public string Binding="001", Mode="manual", Market="all";
    public Look Style=new Look();
    public bool Sound=true, Top=true;
    public double X=double.NaN, Y=double.NaN;
    public double WindowWidth,WindowHeight;
    public static string FileName=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"settings.json");
    public static Settings Load(){
        try{
            var s=Json.Read<Settings>(File.ReadAllText(FileName));
            if(!ValidBinding(s.Binding))throw new FormatException();
            if(s.Mode!="all" && s.Mode!="large")s.Mode="manual";
            if(s.Market!="spot" && s.Market!="perp")s.Market="all";
            if(s.Style==null)s.Style=new Look();
            s.Style.Normalize();
            return s;
        }catch(FileNotFoundException){return new Settings();}
        catch{return new Settings{Mode="manual"};}
    }
    public static bool ValidBinding(string s){
        int n;return s!=null && Regex.IsMatch(s,@"^[0-9]{3}$") && int.TryParse(s,out n) && n>=1 && n<=500;
    }
    public void Save(){
        string tmp=FileName+".tmp";
        File.WriteAllText(tmp,Json.Write(this),new UTF8Encoding(false));
        if(File.Exists(FileName))File.Replace(tmp,FileName,null);else File.Move(tmp,FileName);
    }
    public bool Auto(bool large){return Mode=="all" || (Mode=="large" && large);}
 }
 public static class Json {
    public static T Read<T>(string text){return new JavaScriptSerializer().Deserialize<T>(text);}
    public static string Write(object o){return new JavaScriptSerializer().Serialize(o);}
    public static long Now {get{return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();}}
 }
 public class Signal {
    public string Feed,Side,State,Symbol;
    public long Detected,StrongAt,Since,At;
    public bool Pinned;
    public double PeakWall,Wall,Move;
    public bool Large {get{return StrongAt>0 && StrongAt>=Detected && PeakWall>=30000;}}
    public bool Spot {get{return Feed.EndsWith(" spot",StringComparison.Ordinal);}}
    public long When {get{return Large?StrongAt:Detected;}}
    public string Venue {get{return Feed.Split(' ')[0].ToUpperInvariant();}}
    public string Pair {get{return Regex.Replace(Symbol,@"-SWAP$","").Replace("-","").ToUpperInvariant();}}
    public string Code {get{return Venue+":"+Pair;}}
    public string Ticker {get{return Code+(Spot?"":".p");}}
    public string Key {get{return Ticker+" "+Side;}}
    public bool Valid(long now,string market){
        if(!Pinned || Detected<=0 || Since<=0 || (State!="WAVE" && !(State=="UPGRADE" && Large)))return false;
        if(now-When>4500 || When-now>1000 || (Side!="BUY" && Side!="SELL"))return false;
        if(!Regex.IsMatch(Feed??"",@"^((Binance|Bybit) (spot|linear)|OKX (spot|swap))$"))return false;
        if(string.IsNullOrEmpty(Symbol) || !Regex.IsMatch(Symbol,@"^[\p{L}\d_$-]{2,52}$") || !Regex.IsMatch(Pair,@"^[\p{L}\d_$]+USDT$"))return false;
        return market=="all" || ((market=="spot")==Spot);
    }
    public string Time {get{return DateTimeOffset.FromUnixTimeMilliseconds(When).ToOffset(TimeSpan.FromHours(3)).ToString("HH:mm:ss");}}
 }
 public class Gate {
    readonly Dictionary<string,Signal> seen=new Dictionary<string,Signal>();
    public bool Take(Signal ev,long now,string market){
        if(ev==null || !ev.Valid(now,market))return false;
        Signal prev;
        if(seen.TryGetValue(ev.Key,out prev) && (ev.When-prev.When<600000 || prev.Since==ev.Since)
            && (prev.Large || !ev.Large)) return false;
        seen[ev.Key]=ev;return true;
    }
 }
 public class Meta {
    public volatile int Port;
    static Dictionary<string,string> Call(int port,string path,string data){
        var r=(HttpWebRequest)WebRequest.Create("http://127.0.0.1:"+port+"/"+path);
        r.Proxy=null;r.AllowAutoRedirect=false;r.Timeout=1300;r.ReadWriteTimeout=1300;
        r.ServicePoint.Expect100Continue=false;
        if(data!=null){
            r.Method="POST";r.ContentType="application/json";
            var bytes=Encoding.UTF8.GetBytes(data);r.ContentLength=bytes.Length;
            using(var output=r.GetRequestStream())output.Write(bytes,0,bytes.Length);
        }
        WebResponse response;
        try{response=r.GetResponse();}
        catch(WebException e){if(e.Response==null)throw;response=e.Response;}
        using(response)using(var input=new StreamReader(response.GetResponseStream(),Encoding.UTF8)){
            return Json.Read<Dictionary<string,string>>(input.ReadToEnd());
        }
    }
    public int Discover(){
        try{
            var ports=IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners()
                .Select(x=>x.Port).Where(x=>x>=17845 && x<=17855).Distinct().OrderBy(x=>x);
            foreach(var port in ports){
                try{if(Call(port,"ping",null)["app"]=="MetaScalp"){Port=port;return port;}}catch{}
            }
        }catch{}
        Port=0;return 0;
    }
    public static string Payload(string ticker,string group){
        if(!Settings.ValidBinding(group) || !Regex.IsMatch(ticker??"",@"^(OKX|BYBIT|BINANCE):[\p{L}\d_$]+USDT(\.p)?$"))throw new FormatException();
        return Json.Write(new {tickerPattern=ticker,binding=group});
    }
    public string Change(string ticker,string group){
        int port=Port;
        if(port==0)port=Discover();
        if(port==0)return "Запусти MetaScalp";
        try{
            var reply=Call(port,"api/change-ticker",Payload(ticker,group));
            string msg;
            if(reply.TryGetValue("status",out msg) && msg=="ok")return "";
            if(reply.TryGetValue("error",out msg)){
                if(msg.IndexOf("binding",StringComparison.OrdinalIgnoreCase)>=0)return "В MetaScalp нет привязки "+group;
                if(msg.StartsWith("Ticker"))return "На подключении нет "+ticker;
                if(msg.IndexOf("connection",StringComparison.OrdinalIgnoreCase)>=0)return "Проверь подключение "+ticker.Split(':')[0]+" и рынок";
            }
            return "MetaScalp не принял тикер";
        }catch{Port=0;return "Нет ответа от MetaScalp";}
    }
 }
}
