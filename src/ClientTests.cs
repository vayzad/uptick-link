using System;
using System.IO;
using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Reflection;
namespace UptickDesk {
 partial class Widget{
   public void ClientUI(){
      using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Widget.xaml"))win=(Window)XamlReader.Load(stream);
      config=new Settings();Wire();RefreshHeader();
      ShowAccess("");
      if(Get<Border>("access").Visibility!=Visibility.Visible || config.Auto(true))throw new Exception("client access state");
      Design();if(draft==null||Get<StackPanel>("examples").Children.Count!=2)throw new Exception("preview");
      draft.Size=21;draft.Rows=8;draft.Fill=10;draft.Up="#80FFEE";StyleNow();Design();
      if(config.Style.Size!=13||config.Style.Fill!=81)throw new Exception("cancel");
      config.WindowWidth=430;config.WindowHeight=185;LayoutWindow();
      if(win.SizeToContent!=SizeToContent.Manual||win.Width!=430||win.Height!=185)throw new Exception("manual layout");
      config.WindowWidth=0;config.WindowHeight=0;LayoutWindow();
      if(win.SizeToContent!=SizeToContent.Height||win.Width!=342)throw new Exception("automatic layout");
      string path=Environment.GetEnvironmentVariable("UPTICK_DEMO_BACKGROUND");
      if(!String.IsNullOrEmpty(path)){
         using(var p=new Picture()){
            p.Load(path);p.Play(true);
            var img=(System.Windows.Media.Imaging.BitmapSource)p.Brush.ImageSource;
            int stride=img.PixelWidth*4;
            byte[] start=new byte[stride*img.PixelHeight];img.CopyPixels(start,stride,0);
            var period=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(850)};
            var loop=new System.Windows.Threading.DispatcherFrame();
            period.Tick+=delegate{loop.Continue=false;};period.Start();
            System.Windows.Threading.Dispatcher.PushFrame(loop);period.Stop();
            byte[] next=new byte[start.Length];img.CopyPixels(next,stride,0);
            if(System.Linq.Enumerable.SequenceEqual(start,next))throw new Exception("animation frozen");
         }
      }
      Console.WriteLine("PASS client onboarding, preview, discard, resize, reset");
      if(!String.IsNullOrEmpty(path))Console.WriteLine("PASS animation");
   }
 }
 class ClientTests{
  [STAThread] public static int Main(string[] args){
   try{
    if(args.Length==0){new Widget().ClientUI();return 0;}
    string key=Console.ReadLine().Trim();
    try{
      var request=LiveFeed.Connect(key);
      using(var reply=request.GetResponse())using(var text=new StreamReader(reply.GetResponseStream())){
       if(args[0]!="ok"||text.ReadLine()!=": ready")throw new Exception("expected ready");
       Console.WriteLine("PASS TLS + authorized ready");
      }
    }catch(WebException e){
      using(var r=e.Response as HttpWebResponse){
       if(args[0]=="reject"&&r!=null&&(int)r.StatusCode==401){Console.WriteLine("PASS TLS + denied");return 0;}
       Console.WriteLine("HTTP test failed: "+e.Status+" "+(r!=null?r.StatusCode.ToString():"none"));return 1;
      }
    }
    return 0;
   }catch(Exception e){Console.WriteLine("Failure "+e.GetType().Name+" "+e.Message);return 1;}
  }
 }
}
