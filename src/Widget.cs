using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Shapes;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Globalization;
using System.Media;
using System.Reflection;
using System.Text.RegularExpressions;
using Screen=System.Windows.Forms.Screen;

namespace UptickDesk {
 partial class Widget {
    Window win;
    Settings config;
    Settings edit;
    readonly Gate gate=new Gate();
    readonly LiveFeed feed=new LiveFeed();
    readonly Meta meta=new Meta();
    readonly List<Signal> recent=new List<Signal>();
    readonly DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
    readonly SemaphoreSlim switching=new SemaphoreSlim(1);
    bool closing,probing,online;
    int tick,request;
    long noteUntil,lastOpen;
    string lastTicker="",lastGroup="";
    bool preview;
    bool resizing;
    Point resizeOrigin;
    double startW,startH;
    void LayoutWindow(){
        double natural=Math.Max(342,342+(Skin.Size-13)*17);
        bool fixedSize=config.WindowWidth>0 && config.WindowHeight>0;
        var area=Screen.FromPoint(new System.Drawing.Point((int)win.Left+40,(int)win.Top+18)).WorkingArea;
        double width=fixedSize?Math.Max(245,Math.Min(config.WindowWidth,area.Width)):natural;
        double scale=Math.Min(1,(width-2)/(natural-2));
        Get<Grid>("surface").LayoutTransform=new ScaleTransform(scale,scale);
        win.Width=width;
        win.MaxHeight=area.Height;
        if(fixedSize){
            double panel=draft!=null?565:edit!=null?402:Get<Border>("access").Visibility==Visibility.Visible?230:0;
            win.SizeToContent=SizeToContent.Manual;
            win.Height=Math.Min(area.Height,Math.Max(Math.Max(115+Skin.Size-13,panel)*scale,config.WindowHeight));
        }else{
            win.Height=double.NaN;win.SizeToContent=SizeToContent.Height;
        }
    }
    void WireResize(){
        var grip=Get<Grid>("grip");
        grip.MouseRightButtonDown+=(s,e)=>{
            e.Handled=true;
            if(e.ClickCount==2){
                config.WindowWidth=config.WindowHeight=0;LayoutWindow();Save();return;
            }
            resizeOrigin=e.GetPosition(win);startW=win.ActualWidth;startH=win.ActualHeight;
            resizing=grip.CaptureMouse();
        };
        grip.MouseMove+=(s,e)=>{
            if(!resizing || e.RightButton!=MouseButtonState.Pressed)return;
            var delta=e.GetPosition(win)-resizeOrigin;
            var a=Screen.FromPoint(new System.Drawing.Point((int)win.Left+40,(int)win.Top+18)).WorkingArea;
            config.WindowWidth=Math.Round(Math.Max(245,Math.Min(a.Right-win.Left,startW+delta.X)));
            config.WindowHeight=Math.Round(Math.Max(75,Math.Min(a.Bottom-win.Top,startH+delta.Y)));
            LayoutWindow();e.Handled=true;
        };
        grip.MouseRightButtonUp+=(s,e)=>{e.Handled=true;if(grip.IsMouseCaptured)grip.ReleaseMouseCapture();};
        grip.LostMouseCapture+=delegate{if(resizing){resizing=false;Fit();Save();}};
    }
    T Get<T>(string name) where T:class {return (T)win.FindName(name);}
    Button B(string name){return Get<Button>(name);}
    TextBlock T(string name){return Get<TextBlock>(name);}
    TextBox Input(string name){return Get<TextBox>(name);}
    static Brush ColorOf(string hex){var b=(Brush)new BrushConverter().ConvertFromString(hex);b.Freeze();return b;}
    void When(string name,Action fn){B(name).Click+=delegate{fn();};}
    void Note(string message,bool error=false){
        T("note").Text=message;T("note").Foreground=ColorOf(error?"#FFB679":"#69DEBF");
        Get<Border>("noteBar").Visibility=Visibility.Visible;noteUntil=Json.Now+(error?14000:6500);
    }
    void Post(Action f){if(!closing)win.Dispatcher.BeginInvoke(f);}
    void Save(){
        if(preview || win.WindowState==WindowState.Minimized)return;
        config.X=win.Left;config.Y=win.Top;
        try{config.Save();}catch{Note("Настройки не сохранились",true);}
    }
    void Position(){
        var monitor=Screen.AllScreens.FirstOrDefault(x=>!x.Primary)??Screen.PrimaryScreen;
        var a=monitor.WorkingArea;
        win.Left=a.Left+(monitor.Primary?15:275);win.Top=a.Top+(monitor.Primary?20:45);
        if(!double.IsNaN(config.X) && !double.IsNaN(config.Y) && Screen.AllScreens.Any(x=>x.WorkingArea.Contains((int)config.X+45,(int)config.Y+20))){
            win.Left=config.X;win.Top=config.Y;
        }
    }
    void Fit(){
        if(resizing || win.WindowState!=WindowState.Normal || !win.IsLoaded)return;
        var a=Screen.FromPoint(new System.Drawing.Point((int)win.Left+40,(int)win.Top+18)).WorkingArea;
        win.Left=Math.Min(Math.Max(win.Left,a.Left),a.Right-win.ActualWidth);
        win.Top=Math.Max(a.Top,Math.Min(win.Top,a.Bottom-win.ActualHeight));
    }
    void Highlight(string name,bool active){
        B(name).Background=ColorOf(active?"#164039":"#222D40");
        B(name).Foreground=ColorOf(active?"#65E4C0":"#C4D0E0");
    }
    void RefreshHeader(){
        win.Topmost=config.Top;
        B("audio").Content=config.Sound?"\uE767":"\uE74F";
        T("groupLabel").Text="Link "+config.Binding;
        B("mode").Content=config.Mode=="all"?"Авто · все":config.Mode=="large"?"Авто · крупные":"По клику";
        Highlight("mode",config.Mode!="manual");
        Idle();
    }
    void Idle(){
        T("idle").Text= !online?(T("vps").Text=="Ключ"?"Нажми на ключ, чтобы подключиться":T("vps").Text=="Уже онлайн"?"Этот ключ используется на другом ПК":"Подключаюсь к сканеру…"):meta.Port==0?"Жду запуска MetaScalp":
           "Жду сигналов  ·  "+(config.Market=="perp"?"фьючерсы":config.Market=="spot"?"спот":"спот и фьючерсы");
    }
    void RenderEdit(){
        Highlight("all",edit.Mode=="all");Highlight("large",edit.Mode=="large");Highlight("manual",edit.Mode=="manual");
        Highlight("both",edit.Market=="all");Highlight("perp",edit.Market=="perp");Highlight("spot",edit.Market=="spot");
        Highlight("top",edit.Top);B("top").Content=edit.Top?"✓ Поверх окон":"Поверх окон";
    }
    void Toggle(){
        if(draft!=null)Design();
        Get<Border>("access").Visibility=Visibility.Collapsed;
        var panel=Get<Border>("settings");
        if(panel.Visibility==Visibility.Visible){panel.Visibility=Visibility.Collapsed;edit=null;LayoutWindow();return;}
        edit=new Settings{Binding=config.Binding,Market=config.Market,Mode=config.Mode,Top=config.Top};
        Input("group").Text=edit.Binding;RenderEdit();panel.Visibility=Visibility.Visible;
        LayoutWindow();Get<ScrollViewer>("body").ScrollToTop();Input("group").Focus();Input("group").SelectAll();
    }
    void Inc(int d){
        int n;if(!int.TryParse(Input("group").Text,out n))n=int.Parse(config.Binding);
        Input("group").Text=Math.Max(1,Math.Min(500,n+d)).ToString("000");
    }
    string Group(){
        int n;
        if(!int.TryParse(Input("group").Text.Trim(),out n) || n<1 || n>500){Note("Укажи Link от 001 до 500",true);return null;}
        return n.ToString("000");
    }
    void Apply(){
        string g=Group();if(g==null)return;
        config.Binding=g;config.Market=edit.Market;config.Mode=edit.Mode;config.Top=edit.Top;
        request++;Toggle();RefreshHeader();Save();
    }
    void Test(){
        string g=Group();if(g==null)return;
        string ticker=Input("testTicker").Text.Trim().ToUpperInvariant().Replace(".P",".p");
        try{Meta.Payload(ticker,g);}catch{Note("Формат OKX:INITUSDT.p или BYBIT:BTCUSDT",true);return;}
        Open(ticker,g,0);
    }
    async void Probe(){
        if(probing || preview)return;
        probing=true;
        int port=await Task.Run(()=>meta.Discover());
        probing=false;if(closing)return;
        Get<Ellipse>("msDot").Fill=ColorOf(port!=0?"#57E4BF":"#EDAE6C");
        B("link").ToolTip=port!=0?"Выбрать Link · MetaScalp подключён · "+port:"Нет связи с MetaScalp";
        Idle();
    }
    async void Open(string ticker,string group,long when){
        if(preview){Note("Тест · "+ticker+" → Link "+group);return;}
        int seq=++request;
        await switching.WaitAsync();
        try{
            if(closing || seq!=request || (when>0 && Json.Now-when>4500))return;
            string result=await Task.Run(()=>meta.Change(ticker,group));
            if(closing || seq!=request)return;
            if(result==""){
                lastTicker=ticker;lastGroup=group;lastOpen=Json.Now;
                Note(ticker+"  →  Link "+group);
            }else Note(result,true);
        }finally{switching.Release();}
    }
    void Accept(Signal e){
        if(closing || !gate.Take(e,Json.Now,config.Market))return;
        if(config.Auto(e.Large) && !(e.Large && lastTicker==e.Ticker && lastGroup==config.Binding && Json.Now-lastOpen<5000))
            Open(e.Ticker,config.Binding,e.When);
        if(e.Large && config.Sound && !preview)SystemSounds.Asterisk.Play();
        recent.RemoveAll(x=>x.Key==e.Key);
        recent.Insert(0,e);if(recent.Count>8)recent.RemoveAt(8);
        if(draft==null && edit==null)Get<ScrollViewer>("body").ScrollToTop();
        Rows();
    }
    static string Volume(double v){
        return v>=1000000?(v/1000000).ToString("0.#")+"M":v>=1000?(v/1000).ToString("0.#")+"K":v.ToString("0");
    }
    TextBlock Cell(Grid grid,int col,string text,string color,int size,bool bold){
        var b=new TextBlock{Text=text,Foreground=Shade(color,Skin.Light,Skin.TextLevel),FontSize=size,FontFamily=new FontFamily(Skin.Font),FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,
            TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center};
        Grid.SetColumn(b,col);grid.Children.Add(b);return b;
    }
    void Rows(){
        Get<Grid>("empty").Visibility=recent.Count==0&&draft==null&&Get<Border>("access").Visibility!=Visibility.Visible?Visibility.Visible:Visibility.Collapsed;
        var samples=Get<StackPanel>("examples");samples.Children.Clear();
        if(draft!=null)Draw(samples,new[]{
            new Signal{Feed="Bybit linear",Symbol="GROVEUSDT",Side="BUY",Detected=1,StrongAt=Json.Now,PeakWall=92500},
            new Signal{Feed="OKX swap",Symbol="INIT-USDT-SWAP",Side="SELL",Detected=1,StrongAt=Json.Now,PeakWall=48468}
        },true);
        var stack=Get<StackPanel>("rows");stack.Children.Clear();
        Draw(stack,recent.Take(draft!=null?1:Skin.Rows),false);Playback();
    }
    void Draw(StackPanel stack,IEnumerable<Signal> values,bool sample){
        var s=Skin;
        foreach(var item in values){
            Signal e=item;bool up=e.Side=="BUY";
            string accent=e.Large?(up?s.Up:s.Down):s.Text;
            int f=s.Size,extra=Math.Max(0,f-13);
            var row=new Grid{Height=21+f,Margin=new Thickness(9,0,6,0)};
            foreach(int width in new[]{21,0,68+4*extra,58+4*extra,52+3*extra})row.ColumnDefinitions.Add(new ColumnDefinition{Width=width==0?new GridLength(1,GridUnitType.Star):new GridLength(width)});
            Cell(row,0,up?"↑":"↓",accent,f+4,true);
            Cell(row,1,e.Pair,s.Text,f,true);
            Cell(row,2,e.Venue+(e.Spot?" S":" F"),s.Text,Math.Max(9,f-3),false).Opacity=.78;
            Cell(row,3,Volume(e.Large?e.PeakWall:e.Wall)+" $",accent,Math.Max(10,f-1),true);
            Cell(row,4,e.Time,s.Text,Math.Max(9,f-2),false).Opacity=.78;
            var layers=new Grid();
            if(pic!=null && s.Each)layers.Children.Add(new Border{Background=pic.Brush,CornerRadius=new CornerRadius(6)});
            if(e.Large&&s.Glow){
                layers.Children.Add(new Border{Background=Shade(accent,100,14),CornerRadius=new CornerRadius(6),BorderThickness=new Thickness(2,0,0,0),BorderBrush=Shade(accent,100,85)});
            }
            layers.Children.Add(row);
            var border=new Border{Child=layers,Background=Shade(s.Back,s.Brightness,s.Fill/2),
                CornerRadius=new CornerRadius(6),Margin=new Thickness(0,0,0,5),Cursor=Cursors.Hand};
            if(sample){border.IsHitTestVisible=false;stack.Children.Add(border);continue;}
            border.ToolTip=(e.Large?"Крупный ":"")+(up?"аптик":"даунтик")+" · "+e.Ticker+"\n"+
                "Стена "+(e.Large?e.PeakWall:e.Wall).ToString("N0")+" USDT · "+e.Move.ToString("+0.00;-0.00;0.00")+"% · МСК\n"+
                "ЛКМ — открыть стакан · ПКМ — копировать\nCtrl + ПКМ — копировать для MetaScalp";
            border.MouseLeftButtonUp+=delegate{Open(e.Ticker,config.Binding,0);};
            border.MouseRightButtonUp+=delegate{
                string value=Keyboard.Modifiers.HasFlag(ModifierKeys.Control)?e.Ticker:e.Code;
                try{Clipboard.SetText(value);Note("Скопировано  ·  "+value);}catch{Note("Буфер обмена занят",true);}
            };
            stack.Children.Add(border);
        }
    }
    void OnTimer(){
        if(++tick%5==0)Probe();
        if(noteUntil>0 && Json.Now>noteUntil){Get<Border>("noteBar").Visibility=Visibility.Collapsed;noteUntil=0;}
        if(recent.RemoveAll(e=>Json.Now-e.When>config.Style.Seconds*1000)>0)Rows();
    }
    void Wire(){
        WireResize();
        WireLook();
        WireKey();
        When("gear",Toggle);When("link",Toggle);When("quit",()=>win.Close());
        When("mini",()=>win.WindowState=WindowState.Minimized);
        When("audio",()=>{config.Sound=!config.Sound;RefreshHeader();Save();});
        When("mode",()=>{
            config.Mode=config.Mode=="all"?"large":config.Mode=="large"?"manual":"all";request++;
            if(edit!=null){edit.Mode=config.Mode;RenderEdit();}RefreshHeader();Save();
        });
        foreach(string value in new[]{"all","large","manual"})When(value,()=>{edit.Mode=value;RenderEdit();});
        foreach(string value in new[]{"both","perp","spot"})When(value,()=>{edit.Market=value=="both"?"all":value;RenderEdit();});
        When("plus",()=>Inc(1));When("minus",()=>Inc(-1));When("done",Apply);
        When("top",()=>{edit.Top=!edit.Top;RenderEdit();});When("test",Test);
        win.PreviewKeyDown+=(s,e)=>{
            if(draft!=null&&e.Key==Key.Escape){Design();e.Handled=true;return;}
            if(edit==null)return;
            if(e.Key==Key.Escape){Toggle();e.Handled=true;}
            if(e.Key==Key.Enter){if(Input("testTicker").IsKeyboardFocused)Test();else Apply();e.Handled=true;}
        };
        Get<Grid>("header").MouseLeftButtonDown+=(s,e)=>{if(e.ButtonState==MouseButtonState.Pressed){win.DragMove();Fit();Save();}};
        win.SizeChanged+=delegate{Fit();};
        win.Closing+=delegate{closing=true;timer.Stop();feed.Dispose();Save();};
        timer.Tick+=delegate{OnTimer();};
        feed.Received=e=>Post(()=>Accept(e));
        feed.Status=s=>Post(()=>{
            online=s=="VPS";T("vps").Text=s;Get<Ellipse>("vpsDot").Fill=ColorOf(online?"#57E4BF":"#EDAE6C");Idle();
        });
    }
    public void Run(bool demo){
        preview=demo;
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Widget.xaml"))win=(Window)XamlReader.Load(stream);
        config=demo?new Settings():Settings.Load();Position();Wire();RefreshHeader();
        win.Loaded+=delegate{
            Fit();
            if(preview){
                win.Title="Uptick Preview";online=true;T("vps").Text="ДЕМО";
                Design();
                string path=Environment.GetEnvironmentVariable("UPTICK_DEMO_BACKGROUND");
                if(!string.IsNullOrEmpty(path)){draft.Picture=path;SyncLook();}
                return;
            }
            Save();Probe();feed.Start();timer.Start();
        };
        new Application().Run(win);
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool ShowWindowAsync(IntPtr handle,int command);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool SetForegroundWindow(IntPtr handle);
    [STAThread] static void Main(string[] args){
        bool created;
        bool demo=args.Contains("--preview");
        using(var guard=new Mutex(true,demo?@"Local\UptickLinkPreview":@"Local\UptickLink",out created)){
            if(!created){
                var self=System.Diagnostics.Process.GetCurrentProcess();
                foreach(var other in System.Diagnostics.Process.GetProcessesByName(self.ProcessName)){
                    if(other.Id!=self.Id && other.MainWindowTitle==(demo?"Uptick Preview":"Uptick · MetaScalp")){
                        ShowWindowAsync(other.MainWindowHandle,9);SetForegroundWindow(other.MainWindowHandle);break;
                    }
                }
                return;
            }
            try{new Widget().Run(demo);}
            catch(Exception e){File.WriteAllText(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"widget-error.log"),e.ToString());}
        }
    }
 }
}
