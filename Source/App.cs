// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Threading;
using System.Text;
using System.Reflection;
using System.Diagnostics;
using System.Globalization;
using System.Windows.Automation;

[assembly: AssemblyTitle("Nothing Audio")]
[assembly: AssemblyDescription("Independent local Bluetooth controls for Nothing Headphone (1) and Nothing Ear")]
[assembly: AssemblyVersion("1.2.0.0")]
namespace NothingAudio {
 sealed class Controller {
    readonly Window w;
    T Get<T>(string name) where T:class{return (T)w.FindName(name);}
    void Label(string name,string value){Get<TextBlock>(name).Text=value;}
    static SolidColorBrush ColorOf(string hex){return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));}
    static void Paint(Button b,bool active){
        b.Background=ColorOf(active?"#F5F5EF":"#303236");
        b.Foreground=ColorOf(active?"#151619":"#F5F5EF");
    }
    void Group(string name,int current,Action<int> change){
        var box=Get<UniformGrid>(name);
        int i=0;
        foreach(Button b in box.Children){
            int index=i++;
            Paint(b,current==index);
            if(change!=null)b.Click+=delegate{change(index);};
        }
    }
    void ShowTab(int n){
        Group("Tabs",n,null);
        int i=0;foreach(UIElement child in Get<Grid>("Pages").Children)child.Visibility=i++==n?Visibility.Visible:Visibility.Collapsed;
        Get<ScrollViewer>("PageScroll").ScrollToTop();
    }
    readonly ComboBox devices;
    readonly ProductArt art;
    Endpoint endpoint;
    bool IsPhones{get{return endpoint==null||endpoint.Phones;}}
    readonly Dictionary<int,byte[]> values=new Dictionary<int,byte[]>();
    readonly Dictionary<int,Button> toggles=new Dictionary<int,Button>();
    readonly Dictionary<int,ComboBox> mappings=new Dictionary<int,ComboBox>();
    int Value(int c,int i=0){byte[] b;return values.TryGetValue(c,out b)&&b.Length>i?b[i]:-1;}
    byte[] Raw(int c){byte[] b;return values.TryGetValue(c,out b)?b:null;}
    int activeMode=-1,lastStrength=1;
    bool busy,connected,loading,editing;
    volatile bool stop;
    Thread thread;
    readonly ConcurrentQueue<Action<Link>> pending=new ConcurrentQueue<Action<Link>>();
    static readonly int[] profiles={0,3,2,1,5,6};
    static readonly int[] strengths={3,2,1,4};
    readonly List<Slider> sliders=new List<Slider>();
    int profile{get{return Value(0xc04c)==1?6:Value(0xc01f);}}
    void Status(string msg){Label("Status",msg);}
    void State(string msg,string hex){
        Label("State",msg);Get<System.Windows.Shapes.Ellipse>("Light").Fill=ColorOf(hex);
    }
    public Controller(){
        using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("Window.xaml"))w=(Window)XamlReader.Load(s);
        devices=Get<ComboBox>("Devices");
        art=new ProductArt(w);
        w.MaxHeight=Math.Max(480,SystemParameters.WorkArea.Height);
        w.MaxWidth=Math.Max(760,SystemParameters.WorkArea.Width);
        w.Closed+=delegate{stop=true;};
        Group("Tabs",0,ShowTab);
        Group("Mode",-1,i=>Noise(i==0?lastStrength:i==1?7:5));
        Group("Strength",-1,i=>Noise(strengths[i]));
        Group("Bass",-1,i=>{
            if(i!=0 && IsPhones && Value(0xc04f)>0){Status("Switch spatial audio off before enabling bass enhancement.");return;}
            int old=Value(0xc04e,1);
            Change(l=>{l.Set(0xf051,(byte)(i==0?0:1),(byte)(i==0?Math.Max(0,old):i*2));l.Ask(0xc04e);});
        });
        Group("Space",-1,i=>{
            if(i!=0 && (Value(0xc04c)==1||Value(0xc04e)==1)){
                Status("Turn off bass enhancement and choose a non-advanced EQ profile first.");return;
            }
            Change(l=>{l.Set(0xf052,(byte)(i==0?0:1),(byte)(i==2?1:0));l.Ask(0xc04f);});
        });
        Group("Presets",-1,i=>SelectProfile(profiles[i]));
        devices.SelectionChanged+=delegate{if(thread==null){endpoint=devices.SelectedItem as Endpoint;Reset();}};
        Get<Button>("Connect").Click+=delegate{
            if(thread!=null){stop=true;State("DISCONNECTING","#E5BD6A");Get<Button>("Connect").IsEnabled=false;Get<Grid>("Pages").IsEnabled=false;}
            else if(endpoint==null)Scan();else Start();
        };
        Get<Button>("Refresh").Click+=delegate{Change(l=>{l.Identify(endpoint.Phones);l.ReadAll(endpoint.Phones);});};
        Get<Button>("Undo").Click+=delegate{RenderBands();};
        Get<Button>("Apply").Click+=delegate{
            bool adv=profile==6;
            int code=adv?0xc04d:0xc044;
            byte[] updated=Equalizer.Edit(Raw(code),adv,sliders.Select(s=>(float)s.Value).ToArray());
            Change(l=>{l.Set(adv?0xf050:0xf041,updated);if(adv)l.Ask(code,255);else l.Ask(code);});
        };
#if TEST
        devices.ItemsSource=new[]{new Endpoint{Name="Nothing Headphone (1)",Address="000000000000"},new Endpoint{Name="Nothing Ear",Address="000000000001"}};
        devices.SelectedIndex=0;
#else
        Scan();
#endif
    }
    void Scan(){
        try{
            var list=Endpoint.Find();
            devices.ItemsSource=list;devices.SelectedIndex=list.Count==0?-1:0;
            endpoint=devices.SelectedItem as Endpoint;Reset();
        }catch(Exception ex){Reset();Status("Device discovery failed. "+ex.Message);}
    }
    void Reset(){
        values.Clear();lastStrength=1;activeMode=-1;connected=false;busy=false;editing=false;
        Label("Model",endpoint==null?"Pair a device":IsPhones?"Headphone (1)":"Ear");
        Label("Battery","Battery  —");Label("Firmware","Firmware  —");Label("Codec","");
        Label("Hint",IsPhones?"Spatial audio requires bass enhancement and advanced EQ to be off.":"Use the Equalizer tab to adjust your listening profile.");
        art.Select(IsPhones);
        foreach(string n in new[]{"ButtonsPanel","SpaceCard"})Get<Border>(n).Visibility=IsPhones?Visibility.Visible:Visibility.Collapsed;
        Get<Grid>("Pages").IsEnabled=false;devices.IsEnabled=true;
        var b=Get<Button>("Connect");b.IsEnabled=true;b.Content=endpoint==null?"Scan again":"Connect";
        State("DISCONNECTED","#91949B");
        Status(endpoint==null?"Pair Headphone (1) or Nothing Ear in Windows Bluetooth settings, then scan again.":"Connect your device in Windows Bluetooth settings, then choose Connect.");
        foreach(string g in new[]{"Mode","Strength","Bass","Space","Presets"})Group(g,-1,null);
        toggles.Clear();mappings.Clear();
        Get<StackPanel>("Options").Children.Clear();Get<StackPanel>("Actions").Children.Clear();
        Option(IsPhones?"Over-ear detection":"In-ear detection",0xc00e);
        Option("Low latency",0xc041);Option("Dual connection",0xc027);Option("Personal sound profile",IsPhones?0xc05a:0xc022);
        if(IsPhones){
            Gesture("Button press",0x0a01);Gesture("Button hold",0x0a07);Gesture("Roller hold",0x0107);
        }
        RenderBands();
    }
    void Noise(int level){
        Change(l=>{l.Set(0xf00f,1,(byte)level,0);l.Ask(0xc01e);});
    }
    void SelectProfile(int p){
        if(p==6 && IsPhones && Value(0xc04f)>0){Status("Turn off spatial audio before enabling advanced EQ.");return;}
        Change(l=>{
            l.Set(0xf04f,(byte)(p==6?1:0),0);
            if(p!=6)l.Set(0xf010,(byte)p,0);
            l.Ask(0xc01f);l.Ask(0xc04c);
            if(p==6)l.Ask(0xc04d,255);if(p==5)l.Ask(0xc044);
        });
    }
    void Row(string parent,string title,FrameworkElement control){
        var panel=new DockPanel{LastChildFill=true,Margin=new Thickness(3,2,3,2)};
        DockPanel.SetDock(control,Dock.Right);
        AutomationProperties.SetName(control,title);
        panel.Children.Add(control);
        panel.Children.Add(new TextBlock{Text=title,VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap});
        Get<StackPanel>(parent).Children.Add(panel);
    }
    void Option(string title,int code){
        var b=new Button{Content="—",Width=80,Height=31,IsEnabled=false};
        toggles[code]=b;Row("Options",title,b);
        b.Click+=delegate{
            byte v=(byte)(Value(code,code==0xc00e?2:0)==1?0:1);
            Change(l=>{
                switch(code){
                    case 0xc00e:l.Set(0xf004,1,1,v);break;
                    case 0xc041:l.Set(0xf040,(byte)(v==1?1:2),0);break;
                    case 0xc027:l.Set(0xf01a,v);break;
                    case 0xc05a:l.Set(0xf05c,v);break;
                    case 0xc022:l.Set(0xf015,v);break;
                }
                l.Ask(code);
            });
        };
    }
    void Gesture(string title,int key){
        var list=new Dictionary<int,string>{{22,"ANC / Transparency"},{20,"Transparency / Off"},{21,"ANC / Off"},{10,"All noise modes"},{1,"No action"}};
        if(key!=0x107){
            list.Add(32,"Channel hop");list.Add(11,"Voice AI");list.Add(31,"News reporter");
            list.Add(27,"Spatial audio");list.Add(29,"Mute microphone");list.Add(34,"EQ preset");
            if(key==0xa07)list.Add(33,"Essential Space");
        }
        var c=new ComboBox{Width=222,DisplayMemberPath="Value",SelectedValuePath="Key",ItemsSource=list,IsEnabled=false};
        mappings[key]=c;Row("Actions",title,c);
        c.SelectionChanged+=delegate{
            if(loading||c.SelectedValue==null||!connected||busy)return;
            byte action=(byte)(int)c.SelectedValue;
            Change(l=>{l.Set(0xf003,1,6,(byte)(key>>8),(byte)key,action);l.Ask(0xc018);});
        };
    }
    void Receive(int code,byte[] b){
        if(b.Length==0)return;
        if(code==0xe001)code=0xc007;
        if(code==0xe003)code=0xc01e;
        if((code&0xff00)!=0xc000)return;
        values[code]=b;
        switch(code){
            case 0xc007:
                string power=Packet.Battery(b,IsPhones);
                if(power!="")Label("Battery",(IsPhones?"Battery   ":"")+power);
                break;
            case 0xc042:
                Label("Firmware","Firmware   "+Encoding.ASCII.GetString(b).Trim('\0',' '));break;
            case 0xc029:Label("Codec","CODEC   "+(b[0]<3?new[]{"AAC","LHDC","LDAC"}[b[0]]:"—"));break;
            case 0xc01e:
                for(int i=0;i+1<b.Length;i+=3){
                    int v=b[i+1];
                    if(b[i]==1)activeMode=v>=1&&v<=4?0:v==7||v==254?1:v==0||v==5?2:-1;
                    if((b[i]==1||b[i]==2)&&v>=1&&v<=4)lastStrength=v;
                }
                Group("Mode",activeMode,null);Group("Strength",activeMode==0?Array.IndexOf(strengths,lastStrength):-1,null);
                break;
            case 0xc04e:Group("Bass",b[0]==0?0:b.Length>1?b[1]/2:-1,null);break;
            case 0xc04f:Group("Space",b[0]==0?0:Value(code,1)==1?2:1,null);break;
            case 0xc04c:case 0xc01f:case 0xc044:case 0xc04d:
                Group("Presets",Array.IndexOf(profiles,profile),null);
                if(!editing||busy)RenderBands();break;
            case 0xc018:
                loading=true;
                for(int i=1;i+3<b.Length && i<=4*b[0];i+=4){
                    int slot=256*b[i+1]+b[i+2];
                    ComboBox c;if(b[i]!=6||!mappings.TryGetValue(slot,out c))continue;
                    c.SelectedValue=(int)b[i+3];c.IsEnabled=true;
                }
                loading=false;break;
        }
        Button toggle;
        if(toggles.TryGetValue(code,out toggle)){
            int v=Value(code,code==0xc00e?2:0);
            // The parent is disabled while reading, so the effective IsEnabled
            // property cannot determine whether a valid Off reply arrived.
            bool known=v==1||v==(code==0xc041?2:0);
            toggle.IsEnabled=known;
            toggle.Content=v==1?"On":known?"Off":"—";Paint(toggle,v==1);
        }
    }
    void RenderBands(){
        editing=false;
        var panel=Get<UniformGrid>("Bands");panel.Children.Clear();sliders.Clear();
        bool adv=profile==6,custom=profile==5;
        var b=Raw(adv?0xc04d:0xc044);
        int count=(adv||custom)?Equalizer.Count(b,adv):0;
        Label("EQTitle",adv?"Advanced EQ":custom?"Custom EQ":"Band levels");
        Label("EQHelp",count>0?"Adjust gain in dB. Apply levels saves these changes to your device.":adv||custom?"Waiting for band data. If unavailable, refresh on the Device tab.":"Choose Custom or Advanced to edit individual frequencies.");
        Get<UniformGrid>("Edit").Visibility=count==0?Visibility.Collapsed:Visibility.Visible;
        Get<Button>("Apply").IsEnabled=false;
        for(int i=0;i<count;i++){
            int pos=(adv?6:5)+13*i;
            double f=BitConverter.ToSingle(b,pos+5);
            string label=f<1000?f.ToString("0"):((f/1000).ToString("0.##")+"k");
            var display=new StackPanel{HorizontalAlignment=HorizontalAlignment.Center};
            var value=new TextBlock{HorizontalAlignment=HorizontalAlignment.Center,FontSize=12};
            var s=new Slider{Orientation=Orientation.Vertical,Minimum=-6,Maximum=6,TickFrequency=.5,IsSnapToTickEnabled=true,Height=98,Value=BitConverter.ToSingle(b,pos+1),Margin=new Thickness(0,6,0,6),SmallChange=.5,LargeChange=1,HorizontalAlignment=HorizontalAlignment.Center};
            AutomationProperties.SetName(s,label+" Hz gain");
            Action print=()=>value.Text=s.Value.ToString("+0.#;-0.#;0",CultureInfo.InvariantCulture);
            s.ValueChanged+=delegate{print();editing=true;Get<Button>("Apply").IsEnabled=true;};print();
            sliders.Add(s);
            display.Children.Add(value);display.Children.Add(s);
            display.Children.Add(new TextBlock{Text=label,FontSize=12,HorizontalAlignment=HorizontalAlignment.Center,Foreground=ColorOf("#B6B7BB")});
            panel.Children.Add(display);
        }
    }
    void Enable(){
        busy=false;connected=true;State("CONNECTED   /   BLUETOOTH","#8FE0B2");
        Get<Grid>("Pages").IsEnabled=true;Get<Button>("Connect").Content="Disconnect";
        Get<UniformGrid>("Mode").IsEnabled=Get<UniformGrid>("Strength").IsEnabled=activeMode>=0;
        Get<UniformGrid>("Bass").IsEnabled=Value(0xc04e,1)>=0;
        Get<UniformGrid>("Space").IsEnabled=Value(0xc04f)>=0;
        Get<UniformGrid>("Presets").IsEnabled=Value(0xc04c)>=0 && Value(0xc01f)>=0;
        Status("Connected locally over Bluetooth. Settings are read directly from the device.");
    }
    void Change(Action<Link> job){
        if(!connected||busy||stop)return;
        busy=true;Get<Grid>("Pages").IsEnabled=false;Status("Reading back settings…");pending.Enqueue(job);
    }
    void UI(Action a){if(!w.Dispatcher.HasShutdownStarted)w.Dispatcher.BeginInvoke(a);}
    void Start(){
        if(thread!=null||endpoint==null)return;
        stop=false;devices.IsEnabled=false;Get<Button>("Connect").Content="Cancel";
        State("CONNECTING","#F5BE75");Status("Connecting to the Nothing Bluetooth service…");
        thread=new Thread(Worker){IsBackground=true};thread.Start();
    }
    void Worker(){
        string error=null;
        try{
            if(!Endpoint.Find().Any(e=>e.Name==endpoint.Name&&e.Address==endpoint.Address))throw new IOException("Pairing changed. Reopen the app to scan again.");
            using(var link=new Link(endpoint,(code,b)=>UI(()=>{if(!stop)Receive(code,b);}))){
                link.Open();if(stop)return;
                link.Identify(endpoint.Phones);if(stop)return;
                UI(()=>Status("Reading sound settings…"));
                link.ReadAll(endpoint.Phones);
                UI(()=>{if(!stop)Enable();});
                var poll=Stopwatch.StartNew();
                while(!stop){
                    Action<Link> job;
                    if(pending.TryDequeue(out job)){
                        try{job(link);UI(()=>{if(!stop)Enable();});}
                        catch(TimeoutException){
                            link.ReadAll(endpoint.Phones);
                            UI(()=>{if(!stop){Enable();Status("Change not confirmed. Check the refreshed device settings.");}});
                        }
                    }else if(poll.Elapsed.TotalSeconds>=25){
                        link.Identify(endpoint.Phones);poll.Restart();
                    }else link.Listen();
                }
            }
        }catch(UnauthorizedAccessException){error="Bluetooth is busy or unavailable. Close Ear (web) and other audio controllers, then reconnect.";}
        catch(System.Net.Sockets.SocketException ex){error="Bluetooth "+ex.ErrorCode+" • Connect in Windows, close other controllers and try again.";}catch(Exception ex){error="Bluetooth: "+ex.Message;}
        finally{
            UI(()=>{Action<Link> leftover;while(pending.TryDequeue(out leftover)){} thread=null;Reset();if(!stop&&error!=null)Status(error);});
        }
    }
    public void Run(){
        w.ContentRendered+=delegate{if(endpoint!=null)Start();};
        new Application().Run(w);
    }
    [STAThread] static int Main(string[] args){
        try{
#if TEST
            if(args.Length>0 && args[0]=="--test"){Tests.Run();new Controller().Preview();return 0;}
#endif
            using(var unique=new Mutex(false,@"Local\NothingAudioPersonalV1")){
                bool acquired;
                try{acquired=unique.WaitOne(0);}catch(AbandonedMutexException){acquired=true;}
                if(!acquired){MessageBox.Show("Nothing Audio is already open. Select it on your taskbar.","Nothing Audio");return 0;}
                try{new Controller().Run();}finally{unique.ReleaseMutex();}
            }
            return 0;
        }catch(Exception ex){
#if TEST
            Console.WriteLine(ex.ToString());
#else
            MessageBox.Show(ex.GetBaseException().Message,"Nothing Audio");
#endif
            return 1;
        }
    }
#if TEST
    // Measure the real popup content without opening a Bluetooth connection or
    // moving focus to a test window. Exercise short and scrolling menus.
    void CheckMenu(ComboBox combo,string tag){
        combo.ApplyTemplate();
        var popup=(Popup)combo.Template.FindName("PART_Popup",combo);
        var view=(Border)popup.Child;
        var size=new Size(combo.ActualWidth,combo.MaxDropDownHeight+8);
        view.Measure(size);
        view.Arrange(new Rect(view.DesiredSize));view.UpdateLayout();
        var scroll=(ScrollViewer)view.Child;
        if(scroll.ExtentHeight<=0||view.ActualWidth<210 || combo.Items.Count<2)
            throw new Exception("Invalid menu dimensions: "+tag);
        var selected=combo.ItemContainerGenerator.ContainerFromIndex(combo.SelectedIndex) as ComboBoxItem;
        if(selected==null||!selected.IsSelected||selected.Template.FindName("Tick",selected)==null)
            throw new Exception("Menu selection missing: "+tag);
        var image=new RenderTargetBitmap((int)Math.Ceiling(view.ActualWidth),(int)Math.Ceiling(view.ActualHeight),96,96,PixelFormats.Pbgra32);
        image.Render(view);
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));
        using(var file=File.Create("preview-"+tag+".png"))png.Save(file);
        scroll.ScrollToBottom();scroll.UpdateLayout();
        var bottom=combo.ItemContainerGenerator.ContainerFromIndex(combo.Items.Count-1) as ComboBoxItem;
        if(bottom==null||bottom.TranslatePoint(new Point(0,bottom.ActualHeight),view).Y>view.ActualHeight+1)
            throw new Exception("Last menu option not reachable: "+tag);
        Console.WriteLine("{0}: {1} entries, {2} px wide",tag,combo.Items.Count,view.ActualWidth);
    }
    void Preview(){
        var mark=new DrawingVisual();
        using(var dc=mark.RenderOpen()){
            dc.DrawEllipse(ColorOf("#F5453B"),null,new Point(64,64),63,63);
            var pen=new Pen(Brushes.White,8){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round};
            for(int i=-2;i<=2;i++){int half=32-14*Math.Abs(i);dc.DrawLine(pen,new Point(64+i*17,64-half),new Point(64+i*17,64+half));}
        }
        var icon=new RenderTargetBitmap(128,128,96,96,PixelFormats.Pbgra32);
        icon.Render(mark);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(icon));
        using(var memory=new MemoryStream()){
            png.Save(memory);
            using(var output=new BinaryWriter(File.Create("Source/Audio.ico"))){
                output.Write(new byte[]{0,0,1,0,1,0,128,128,0,0,1,0,32,0});output.Write((int)memory.Length);output.Write(22);output.Write(memory.ToArray());
            }
        }
        endpoint=new Endpoint{Name="Nothing Headphone (1)",Address="000000000000"};Reset();
        Receive(0xc007,new byte[]{1,6,64});Receive(0xc042,Encoding.ASCII.GetBytes("1.0.1.81"));
        Receive(0xc01e,new byte[]{1,4,0});Receive(0xc04c,new byte[]{1});Receive(0xc01f,new byte[]{0});
        Receive(0xc04e,new byte[]{0,6});Receive(0xc04f,new byte[]{0,0});Receive(0xc04d,Tests.Bands());
        Receive(0xc018,new byte[]{3,6,10,1,32,6,10,7,11,6,1,7,22});
        foreach(int k in toggles.Keys)Receive(k,new byte[]{1,1,1});
        Receive(0xc041,new byte[]{2,0}); Receive(0xc05a,new byte[]{0});
        if((string)toggles[0xc041].Content!="Off" || (string)toggles[0xc05a].Content!="Off")throw new Exception("Off state lost during connection");
        Enable(); if(!pending.IsEmpty||sliders.Count!=8)throw new Exception("View state mismatch");
        w.Width=920;w.Height=658;
        for(int i=0;i<5;i++){
            if(i==3){
                endpoint=new Endpoint{Name="Nothing Ear",Address="000000000001"};Reset();
                devices.ItemsSource=new[]{endpoint};devices.SelectedIndex=0;
            }
            bool white=i==0||i==2||i==4;
            Get<RadioButton>(white?"WhiteFinish":"BlackFinish").IsChecked=true;
            var picture=Get<Viewbox>(i<3?"HeadsetFallback":"Buds");
            string expected=(i<3?"Headphone":"Ear")+(white?"White":"Black");
            if(picture.Visibility!=Visibility.Visible || (string)picture.Tag!=expected || !pending.IsEmpty)
                throw new Exception("Incorrect artwork or unexpected Bluetooth command for "+expected);
            ShowTab(i%3);
            var view=(FrameworkElement)w.Content;
            view.Measure(new Size(904,616));view.Arrange(new Rect(0,0,904,616));view.UpdateLayout();
            var img=new RenderTargetBitmap(904,616,96,96,PixelFormats.Pbgra32);
            var layer=new DrawingVisual();
            using(var dc=layer.RenderOpen()){dc.DrawRectangle(w.Background,null,new Rect(0,0,904,616));}
            img.Render(layer);img.Render(view);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(img));
            using(var file=File.Create("preview"+i+".png"))encoder.Save(file);
            if(i==2){
                CheckMenu(mappings[0xa01],"press");
                CheckMenu(mappings[0xa07],"hold");
                CheckMenu(mappings[0x107],"roller");
            }
            if(i==4){
                devices.ItemsSource=new[]{endpoint,new Endpoint{Name="Nothing Headphone (1)",Address="000000000000"}};
                devices.SelectedIndex=0;
                view.UpdateLayout();CheckMenu(devices,"devices");
            }
        }
        if(!pending.IsEmpty)throw new Exception("Menu preview queued a Bluetooth command.");
        Console.WriteLine("All views rendered. No commands queued by state updates.");
    }
#endif
 }
}


