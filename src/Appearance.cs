using System;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Collections.Generic;
using D=System.Drawing;
using DI=System.Drawing.Imaging;
using F=System.Windows.Forms;
namespace UptickDesk {
 public class Look {
    public string Back="#182337",Text="#FFFFFF",Up="#59E6AE",Down="#FF7D98",Font="Segoe UI",Picture="";
    public int Fill=81,Brightness=100,ImageLevel=41,TextLevel=100,Light=100,Size=13,Rows=4,Seconds=60;
    public bool Each=false,Glow=true;
    public Look Clone(){return (Look)MemberwiseClone();}
    static string Hex(string s,string fallback){return Regex.IsMatch(s??"","^#[A-Fa-f0-9]{6}$")?s:fallback;}
    static int Limit(int i,int low,int high){return Math.Max(low,Math.Min(high,i));}
    public void Normalize(){
        Back=Hex(Back,"#182337");Text=Hex(Text,"#FFFFFF");Up=Hex(Up,"#59E6AE");Down=Hex(Down,"#FF7D98");
        Fill=Limit(Fill,0,100);Brightness=Limit(Brightness,0,180);Light=Limit(Light,0,150);
        ImageLevel=Limit(ImageLevel,0,100);TextLevel=Limit(TextLevel,10,100);
        Rows=Limit(Rows,1,8);Size=Limit(Size,10,21);Seconds=Limit(Seconds,10,300);
        if(string.IsNullOrWhiteSpace(Font)||Font.Length>80||Font.Contains("/")||Font.Contains(":")||Font.Contains("\\"))Font="Segoe UI";
        Picture=Picture??"";
    }
 }
 // GDI+ composites partial GIF frames. One scaled buffer is shared by all rows.
 sealed class Picture : IDisposable {
    MemoryStream stream;D.Image src;D.Bitmap buffer;D.Graphics canvas;
    WriteableBitmap frame;int[] delays;int index;
    readonly DispatcherTimer timer=new DispatcherTimer(DispatcherPriority.Background);
    public ImageBrush Brush;
    public Picture(){timer.Tick+=delegate{try{index=(index+1)%delays.Length;Draw();}catch{timer.Stop();}};}
    public void Load(string path){
        if(path.StartsWith(@"\\") || new FileInfo(path).Length>67108864)throw new IOException();
        stream=new MemoryStream(File.ReadAllBytes(path));
        src=D.Image.FromStream(stream,true,false);
        if((long)src.Width*src.Height>24000000)throw new IOException();
        double ratio=Math.Min(1,Math.Min(620.0/src.Width,620.0/src.Height));
        int w=Math.Max(1,(int)(src.Width*ratio)),h=Math.Max(1,(int)(src.Height*ratio));
        buffer=new D.Bitmap(w,h,DI.PixelFormat.Format32bppPArgb);
        canvas=D.Graphics.FromImage(buffer);canvas.CompositingMode=D.Drawing2D.CompositingMode.SourceCopy;
        frame=new WriteableBitmap(w,h,96,96,PixelFormats.Pbgra32,null);
        Brush=new ImageBrush(frame){Stretch=Stretch.UniformToFill};
        if(D.ImageAnimator.CanAnimate(src)){
            int n=src.GetFrameCount(DI.FrameDimension.Time);delays=new int[n];
            byte[] d=new byte[0];try{d=src.GetPropertyItem(0x5100).Value;}catch{}
            for(int i=0;i<n;i++)delays[i]=Math.Max(40,Math.Min(60000,i*4+4<=d.Length?BitConverter.ToInt32(d,i*4)*10:100));
        }
        Draw();
    }
    void Draw(){
        if(delays!=null){src.SelectActiveFrame(DI.FrameDimension.Time,index);timer.Interval=TimeSpan.FromMilliseconds(delays[index]);}
        var area=new D.Rectangle(0,0,buffer.Width,buffer.Height);
        canvas.DrawImage(src,area);
        var data=buffer.LockBits(area,DI.ImageLockMode.ReadOnly,DI.PixelFormat.Format32bppPArgb);
        try{frame.WritePixels(new Int32Rect(0,0,area.Width,area.Height),data.Scan0,data.Stride*area.Height,data.Stride);}
        finally{buffer.UnlockBits(data);}
    }
    public void Play(bool run){timer.IsEnabled=run&&delays!=null;}
    public void Dispose(){
        timer.Stop();if(canvas!=null)canvas.Dispose();if(buffer!=null)buffer.Dispose();
        if(src!=null)src.Dispose();if(stream!=null)stream.Dispose();
    }
 }
 partial class Widget{
    Look draft;
    Look Skin {get{return draft??config.Style;}}
    Picture pic;
    string loaded="";
    bool filling;
    readonly List<Action> syncLook=new List<Action>();
    static Brush Shade(string hex,int brightness,int level){
        var c=(Color)ColorConverter.ConvertFromString(hex);
        Func<byte,byte> scale=v=>(byte)Math.Min(255,(int)v*brightness/100);
        return new SolidColorBrush(Color.FromArgb((byte)(level*255/100),scale(c.R),scale(c.G),scale(c.B)));
    }
    void LoadPic(){
        string path=Skin.Picture;
        if(path==loaded)return;
        Picture next=null;
        if(path!=""){
            next=new Picture();
            try{next.Load(path);}
            catch{next.Dispose();Skin.Picture=loaded;Note("Не удалось открыть изображение. Выбери локальный файл до 64 МБ.",true);return;}
        }
        if(pic!=null)pic.Dispose();pic=next;loaded=path;
    }
    void StyleNow(){
        var s=Skin;
        LayoutWindow();
        Get<Border>("tint").Background=Shade(s.Back,s.Brightness,s.Fill);
        if(pic!=null)pic.Brush.Opacity=s.ImageLevel/100.0;
        Get<Border>("art").Background=pic!=null&&!s.Each?pic.Brush:null;
        if(draft!=null){
            B("fontPick").Content=s.Font+"   ·   Выбрать шрифт";
            T("imageName").Text=s.Picture==""?"GIF, PNG, JPG, BMP":Path.GetFileName(s.Picture);
            Highlight("each",s.Each);Highlight("shared",!s.Each);Highlight("glow",s.Glow);
            B("upColor").Foreground=ColorOf(s.Up);B("downColor").Foreground=ColorOf(s.Down);
        }
        Rows();
    }
    void Playback(){
        if(pic!=null)pic.Play(win.WindowState!=WindowState.Minimized && Skin.ImageLevel>0 && (!Skin.Each||draft!=null||recent.Count>0));
    }
    void Design(){
        if(edit!=null)Toggle();
        Get<Border>("access").Visibility=Visibility.Collapsed;
        bool open=draft==null;draft=open?config.Style.Clone():null;
        Get<Border>("design").Visibility=Get<StackPanel>("examples").Visibility=open?Visibility.Visible:Visibility.Collapsed;
        if(open){Tab(false);SyncLook();}else{LoadPic();StyleNow();}
    }
    void Tab(bool text){
        Highlight("backTab",!text);Highlight("fontTab",text);
        Get<StackPanel>("backPage").Visibility=text?Visibility.Collapsed:Visibility.Visible;
        Get<StackPanel>("fontPage").Visibility=text?Visibility.Visible:Visibility.Collapsed;
    }
    void SyncLook(){filling=true;foreach(var fn in syncLook)fn();filling=false;LoadPic();StyleNow();}
    void Range(string panel,string label,int min,int max,int step,Func<int> get,Action<int> put,string suffix){
        var line=new Grid{Height=30};Get<StackPanel>(panel).Children.Add(line);
        line.Children.Add(new TextBlock{Text=label,VerticalAlignment=VerticalAlignment.Center,Foreground=ColorOf("#CCD8E8")});
        var readout=new TextBlock{VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Right,Foreground=ColorOf("#74E3C9")};
        var slider=new Slider{Minimum=min,Maximum=max,TickFrequency=step,IsSnapToTickEnabled=true,IsMoveToPointEnabled=true,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(120,0,49,0),Foreground=ColorOf("#54DDBC")};
        line.Children.Add(readout);line.Children.Add(slider);
        slider.ValueChanged+=delegate{if(filling||draft==null)return;put((int)slider.Value);readout.Text=get()+suffix;StyleNow();};
        syncLook.Add(()=>{slider.Value=get();readout.Text=get()+suffix;});
    }
    void Pick(string current,Action<string> save){
        using(var dialog=new F.ColorDialog{FullOpen=true,Color=D.ColorTranslator.FromHtml(current)}){
            if(dialog.ShowDialog(new Owner(win))==F.DialogResult.OK){save(D.ColorTranslator.ToHtml(dialog.Color.IsNamedColor?D.Color.FromArgb(dialog.Color.ToArgb()):dialog.Color));draft.Normalize();StyleNow();}
        }
    }
    class Owner:F.IWin32Window{
        public IntPtr Handle{get;private set;}
        public Owner(Window w){Handle=new System.Windows.Interop.WindowInteropHelper(w).Handle;}
    }
    void Palette(string name,string[] colors,Func<string> get,Action<string> put){
        foreach(var c in colors){
            var b=new Button{Background=ColorOf(c),Margin=new Thickness(4,0,0,0),Width=23,Height=23,Padding=new Thickness(0),ToolTip=c};
            b.Click+=delegate{put(c);StyleNow();};Get<StackPanel>(name).Children.Add(b);
        }
        var choose=new Button{Content="…",Width=25,Height=23,Margin=new Thickness(4,0,0,0),Padding=new Thickness(0),ToolTip="Свой цвет"};
        choose.Click+=delegate{Pick(get(),put);};Get<StackPanel>(name).Children.Add(choose);
    }
    void WireLook(){
        When("paint",Design);When("cancelLook",Design);
        When("saveLook",()=>{config.Style=draft;Design();Save();});
        When("backTab",()=>Tab(false));When("fontTab",()=>Tab(true));
        When("reset",()=>{draft=new Look();SyncLook();});
        When("choose",()=>{
            var d=new Microsoft.Win32.OpenFileDialog{Title="Фон виджета",Filter="Изображения|*.gif;*.png;*.jpg;*.jpeg;*.bmp"};
            if(d.ShowDialog(win)==true){draft.Picture=d.FileName;LoadPic();StyleNow();}
        });
        When("clear",()=>{draft.Picture="";LoadPic();StyleNow();});
        When("shared",()=>{draft.Each=false;StyleNow();});When("each",()=>{draft.Each=true;StyleNow();});
        When("glow",()=>{draft.Glow=!draft.Glow;StyleNow();});
        When("upColor",()=>Pick(draft.Up,x=>draft.Up=x));When("downColor",()=>Pick(draft.Down,x=>draft.Down=x));
        When("fontPick",()=>{
            try{using(var dlg=new F.FontDialog{Font=new D.Font(draft.Font,draft.Size),FontMustExist=true,ShowEffects=false,MinSize=10,MaxSize=21}){
                if(dlg.ShowDialog(new Owner(win))==F.DialogResult.OK){draft.Font=dlg.Font.Name;draft.Size=(int)dlg.Font.Size;SyncLook();}}}
            catch{Note("Выбери другой шрифт",true);}
        });
        Palette("backColors",new[]{"#121923","#020304","#32334D","#144441","#462438","#51352A"},()=>draft.Back,x=>draft.Back=x);
        Palette("fontColors",new[]{"#FFFFFF","#B8D5F9","#7AEECC","#FAC277","#FFA4BB","#CCACFF"},()=>draft.Text,x=>draft.Text=x);
        Range("backSliders","Непрозрачность",0,100,1,()=>draft.Fill,x=>draft.Fill=x,"%");
        Range("backSliders","Яркость",0,180,1,()=>draft.Brightness,x=>draft.Brightness=x,"%");
        Range("picSliders","Изображение",0,100,1,()=>draft.ImageLevel,x=>draft.ImageLevel=x,"%");
        Range("textSliders","Размер",10,21,1,()=>draft.Size,x=>draft.Size=x," px");
        Range("textSliders","Непрозрачность",10,100,1,()=>draft.TextLevel,x=>draft.TextLevel=x,"%");
        Range("textSliders","Яркость",0,150,1,()=>draft.Light,x=>draft.Light=x,"%");
        Range("textSliders","Макс. алертов",1,8,1,()=>draft.Rows,x=>draft.Rows=x,"");
        Range("textSliders","Показывать",10,300,5,()=>draft.Seconds,x=>draft.Seconds=x," с");
        win.StateChanged+=delegate{Playback();};
        win.Closed+=delegate{if(pic!=null)pic.Dispose();};
        LoadPic();StyleNow();
    }
 }
}
