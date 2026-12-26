using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Automation;
using System.Threading;
using System.Threading.Tasks;
using System.ComponentModel;
using System.Reflection;
using Microsoft.Win32;
using Forms=System.Windows.Forms;
using Drawing=System.Drawing;

[assembly: AssemblyTitle("Zapret")]
[assembly: AssemblyDescription("Профили YouTube, Discord и Fortnite")]
[assembly: AssemblyVersion("1.7.0.0")]
namespace ZapretDesktop {
    internal sealed partial class Desktop : IDisposable {
        const string RunPath=@"Software\Microsoft\Windows\CurrentVersion\Run";
        const string AutoName="ZapretDesktop";
        static readonly string Dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ZapretDesktop");
        static readonly string LogPath=Path.Combine(Dir,"events.log");
        static readonly string Config=Path.Combine(Dir,"settings.ini");
        readonly Session session=new Session();
        readonly bool preview;
        readonly Window win;
        readonly DispatcherTimer images=new DispatcherTimer();
        readonly DispatcherTimer clock=new DispatcherTimer();
        Forms.NotifyIcon tray;
        CheckBox[] picks;
        int strategy, appliedStrategy, current;
        bool busy, checking, closing, fromSettings, quitting, loading=true;
        string hint="";
        Task work=Task.FromResult(0);
        readonly string[] modes={"Auto","Base","Alt"};
        T Find<T>(string key) where T:FrameworkElement {return (T)win.FindName(key);}
        Button Btn(string key) {return Find<Button>(key);}
        CheckBox Box(string key) {return Find<CheckBox>(key);}
        TextBlock Txt(string key) {return Find<TextBlock>(key);}
        Grid Pane(string key) {return Find<Grid>(key);}
        bool Flag(string key) {return Box(key).IsChecked==true;}
        int Mask { get {return (Flag("YT")?1:0)+(Flag("DC")?2:0)+(Flag("FN")?4:0)+(Flag("RB")?8:0)+(Flag("SC")?16:0);} }
        void Pick(int mask) {for(int i=0;i<picks.Length;i++) picks[i].IsChecked=(mask&(1<<i))!=0;}
        int Code {get {return Profiles.Encode(Mask)+((Mask&4)!=0 && Flag("Match")?1024:0)+(strategy==2?Profiles.Alternate(Mask):0)+((Mask&2)!=0 && Flag("Stun")?16:0);}}
        bool Dirty { get {return current!=0 && ((Code&3863)!=(current&3863)||strategy!=appliedStrategy);} }
        static Stream Resource(string s){return Assembly.GetExecutingAssembly().GetManifestResourceStream(s);}
        void Log(string s) {
            if(preview) return;
            try {
                Directory.CreateDirectory(Dir);
                if(File.Exists(LogPath) && new FileInfo(LogPath).Length>160000)
                    File.WriteAllLines(LogPath,File.ReadAllLines(LogPath).Reverse().Take(300).Reverse());
                File.AppendAllText(LogPath,DateTime.Now.ToString("dd.MM HH:mm:ss")+"   "+s.Replace('\r',' ').Replace('\n',' ')+"\r\n");
            } catch {}
        }
        void LoadPrefs() {
            int prefs=6+32;
            if(!preview && File.Exists(Config)) {
                try {int data; if(int.TryParse(File.ReadAllText(Config),out data) && data>=0 && data<4096 && ((data>>3)&3)<3) prefs=data;}
                catch {hint="Не удалось прочитать настройки.";}
            }
            Pick(Profiles.Mask(prefs)); Box("Match").IsChecked=(prefs&1024)==0; strategy=(prefs>>3)&3;
            Box("Tray").IsChecked=(prefs&32)!=0;
            Box("Light").IsChecked=(prefs&64)!=0;
            Box("Stun").IsChecked=(prefs&128)!=0;
            try {
                using(var run=Registry.CurrentUser.OpenSubKey(RunPath))
                    Box("Startup").IsChecked=!preview && run!=null && (run.GetValue(AutoName) as string)==("\""+Session.Exe+"\" --tray");
            } catch {Box("Startup").IsEnabled=false;}
        }
        void Save() {
            if(preview || loading) return;
            try {
                Directory.CreateDirectory(Dir);
                int n=Profiles.Encode(Mask)+(Flag("Match")?0:1024)+(strategy<<3)+(Flag("Tray")?32:0)+(Flag("Light")?64:0)+(Flag("Stun")?128:0);
                File.WriteAllText(Config,n.ToString());
            } catch(Exception e) {hint="Настройки не сохранены. "+e.Message;Log(hint);}
        }
        void ChangeStartup() {
            if(preview) return;
            try {
                using(var run=Registry.CurrentUser.CreateSubKey(RunPath)) {
                    if(Flag("Startup")) run.SetValue(AutoName,"\""+Session.Exe+"\" --tray");
                    else run.DeleteValue(AutoName,false);
                }
            } catch(Exception e) {Box("Startup").IsChecked=!Flag("Startup"); Error(e);}
        }
        void Theme() {
            bool light=Flag("Light");
            string[] keys={"Text","Sub","Bg","Bar","Card","Line","Hover"};
            string[] colors=light?new[]{"#101010","#515151","#FAFAFA","#F2F2F2","#FFFFFF","#CECECE","#E7E7E7"}:
                new[]{"#FAFAFA","#BCBCBC","#050505","#0D0D0D","#141414","#343434","#202020"};
            for(int i=0;i<keys.Length;i++)win.Resources[keys[i]]=new SolidColorBrush((Color)ColorConverter.ConvertFromString(colors[i]));
            Strategy(strategy);
        }
        void Strategy(int n) {
            strategy=n;
            for(int i=0;i<3;i++) {
                var b=Btn(modes[i]); b.BorderThickness=new Thickness(1);
                b.SetResourceReference(Control.BorderBrushProperty,i==n?"Text":"Line");
                b.SetResourceReference(Control.BackgroundProperty,i==n?"Hover":"Bg");
                AutomationProperties.SetHelpText(b,i==n?"Выбрано":"");
            }
            Txt("StrategyInfo").Text = n==0?"При сбое или задержке пробует запасную стратегию только для проблемных сервисов.":
                n==1?"Использует основную стратегию без автоматических проверок и переключений.":
                     "Альтернативные правила для выбранных сервисов без автоматического переключения.";
            Save(); Update();
        }
        public Desktop(bool forPreview) {
            preview=forPreview;
            using(var xml=Resource("Window.xaml")) win=(Window)XamlReader.Load(xml);

            var area=SystemParameters.WorkArea;
            double factor=Math.Min(1,Math.Min((area.Width-14)/960,(area.Height-14)/640));
            if(factor>0 && !preview) {win.Width=Math.Floor(960*factor);win.Height=Math.Floor(640*factor);}
            picks=new[]{Box("YT"),Box("DC"),Box("FN"),Box("RB"),Box("SC")};
            LoadPrefs(); Theme(); loading=false;
            Txt("Version").Text="v"+Assembly.GetExecutingAssembly().GetName().Version.ToString(2);
            foreach(var pick in picks) {
                pick.Click+=(o,e)=>{hint=""; Save(); Update();};
            }
            Btn("All").Click+=(o,e)=>{Pick(Mask==31?0:31); hint=""; Save(); Update();};
            Btn("Gear").Click+=(o,e)=>Page(Pane("Settings").IsVisible?"Home":"Settings");
            Btn("Done").Click+=(o,e)=>Page("Home");
            Btn("Power").Click+=(o,e)=>Power(current==0?Code:0);
            Btn("Apply").Click+=(o,e)=>Power(Code);
            Btn("Check").Click+=(o,e)=>Report();
            Btn("Again").Click+=(o,e)=>Report();
            Btn("Logs").Click+=(o,e)=>History();
            Btn("Back").Click+=(o,e)=>Page(fromSettings?"Settings":"Home");
            Btn("Min").Click+=(o,e)=>win.WindowState=WindowState.Minimized;
            Btn("Exit").Click+=(o,e)=>win.Close();
            if(!preview && SystemParameters.ClientAreaAnimation) {
                foreach(var key in new[]{"YT","DC","FN","RB","SC","Match","Light","Stun","Startup","Tray"}) {
                    var toggle=Box(key);
                    toggle.Checked+=Slide; toggle.Unchecked+=Slide;
                }
            }
            Pane("Top").MouseLeftButtonDown+=(o,e)=>{if(e.LeftButton==MouseButtonState.Pressed)win.DragMove();};
            win.PreviewKeyDown+=(o,e)=>{if(e.Key==Key.Escape) Page("Home");};
            for(int i=0;i<3;i++) {int n=i;Btn(modes[n]).Click+=(o,e)=>Strategy(n);}
            Box("Light").Click+=(o,e)=>Theme();
            Box("Startup").Click+=(o,e)=>ChangeStartup();
            Box("Tray").Click+=(o,e)=>{Save();Update();};
            Box("Match").Click+=(o,e)=>{Save();Update();};
            Box("Stun").Click+=(o,e)=>{Save();Update();};
            win.Closing+=OnClosing;
            win.IsVisibleChanged+=(o,e)=>Glow();
            win.StateChanged+=(o,e)=>Glow();
            images.Interval=TimeSpan.FromSeconds(25);
            images.Tick+=async (o,e)=>{
                if(busy || closing || (current&512)==0)return;
                if(!await Task.Run(()=>Probe.RefreshImages()) && !closing && (current&512)!=0) {
                    hint="Roblox — DNS не находит tr.rbxcdn.com. Повторю проверку.";
                    Log(hint);Update();
                } else if(hint.StartsWith("Roblox — DNS")) {hint="";Update();}
            };
            clock.Interval=TimeSpan.FromSeconds(1);
            clock.Tick+=(o,e)=>Heartbeat();
            Update();
        }
        void Slide(object sender,RoutedEventArgs e) {
            var box=(CheckBox)sender;
            if(box.Template==null || !box.IsVisible) return;
            var dot=box.Template.FindName("dot",box) as FrameworkElement;
            if(dot==null) return;
            double to=box.IsChecked==true?27:0;
            var slide=new ThicknessAnimation(new Thickness(3+27-2*to,0,0,0),new Thickness(3,0,0,0),TimeSpan.FromMilliseconds(145)) {
                EasingFunction=new QuadraticEase {EasingMode=EasingMode.EaseOut},FillBehavior=FillBehavior.Stop
            };
            dot.BeginAnimation(FrameworkElement.MarginProperty,slide);
        }
        void Page(string target) {
            pageIndex++;
            foreach(var name in new[]{"Home","Settings","Report"}) {
                Grid g=Pane(name);
                g.Visibility=name==target?Visibility.Visible:Visibility.Collapsed;
                if(!preview && name==target && SystemParameters.ClientAreaAnimation)
                    g.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(.55,1,TimeSpan.FromMilliseconds(155)));
            }
            Update();
        }
        void Glow() {
            var halo=Find<FrameworkElement>("Halo");
            halo.BeginAnimation(UIElement.OpacityProperty,null);
            halo.Opacity=current!=0?1:.18;
            if(current!=0 && !preview && win.IsVisible && win.WindowState!=WindowState.Minimized && SystemParameters.ClientAreaAnimation) {
                var wave=new DoubleAnimation(.55,1,TimeSpan.FromSeconds(2.4)){AutoReverse=true,RepeatBehavior=RepeatBehavior.Forever};
                Timeline.SetDesiredFrameRate(wave,20);
                halo.BeginAnimation(UIElement.OpacityProperty,wave);
            }
        }
        void Update() {
            int mask=Mask;
            bool on=current!=0;
            Btn("All").Content=mask==31?"Снять выбор":"Выбрать все";
            Btn("Exit").ToolTip=Flag("Tray")?"Свернуть в трей":"Завершить работу";
            Btn("Power").IsEnabled=!busy && (on || mask>0);
            string tip=on?"Выключить Zapret":"Включить Zapret";
            Btn("Power").ToolTip=tip;
            AutomationProperties.SetName(Btn("Power"),tip);
            Btn("Power").Foreground=on?Brushes.White:Brushes.Gainsboro;
            Pane("Settings").IsEnabled=!busy;
            Btn("Gear").IsEnabled=!busy;
            Btn("All").IsEnabled=!busy;
            Find<StackPanel>("Rows").IsEnabled=!busy;
            Btn("Check").IsEnabled=!busy && !checking && (on || mask>0);
            Btn("Again").IsEnabled=!checking && !busy;
            Btn("Apply").Visibility=Dirty && mask>0 && !busy?Visibility.Visible:Visibility.Collapsed;
            if(!busy) Txt("Status").Text=on?"Включён":"Выключен";
            TrafficView();
            Txt("Selection").Text=(on?Profiles.Mask(current):mask)==31?"Все 5 сервисов":on?Profiles.Label(Profiles.Mask(current)):mask==0?"Выберите сервисы":Profiles.Label(mask);
            Txt("Hint").Text=busy?"Применяю правила…":hint.Length>0 && !Dirty?hint:
                mask==0?(on?"Нажмите кнопку питания, чтобы выключить Zapret.":"Выберите хотя бы один сервис."):
                Dirty?"Пока работает прежний профиль. Примените изменения.":"";
            if(tray!=null) tray.Text=on?"Zapret · "+Profiles.Label(Profiles.Mask(current)):"Zapret · выключен";
        }

        void Error(Exception error) {
            if(closing) return;
            var native=error as Win32Exception;
            string why=native!=null && native.NativeErrorCode==1223?"Запуск отменён. Для winws нужны права администратора.":error.Message;
            Log("Ошибка: "+why);
            if(!win.IsVisible) Restore();
            hint="Ошибка подключения. Подробности в журнале.";
            Title("Не удалось выполнить",false);
            Add(why,true);
            Add(current==0?"Zapret выключен. Выбор сервисов сохранён.":"Сейчас работает профиль "+Profiles.Label(Profiles.Mask(current))+".");
            Add("Для запуска нужна папка "+Profiles.Bin+" с исходными файлами winws. Закройте другие копии winws, если они запущены.");
        }
        Probe[] autoResults;
        string autoLog;
        void Switch(int code,bool automatic) {
            autoResults=null; autoLog="";
            session.Request(code);
            if(!automatic && (code&512)!=0)Probe.RefreshImages();
            if(code==0 || !automatic) return;
            // A remote response via a VPN says nothing about which direct strategy works.
            bool viaTunnel=Probe.Tunnel();
            var first=Probe.Run(Profiles.Mask(code));
            autoResults=first;
            int weak=Probe.Weak(first);
            if(weak==0) return;
            if(viaTunnel) {autoLog="Активен Quattro. Смена стратегии по ответам из туннеля пропущена.";return;}
            int trial=code|Profiles.Alternate(weak);
            try {
                session.Request(trial);
                var second=Probe.Run(weak);
                int better=Probe.Better(first,second,weak);
                autoLog="Проверка запасной стратегии для "+Profiles.Label(weak)+". "+(better==0?"Улучшений нет.":"Улучшение для "+Profiles.Label(better)+".");
                int final=code|Profiles.Alternate(better);
                if(final!=trial) session.Request(final);
                // Re-check all selected services after the final restart.
                autoResults=final==trial && weak==(Profiles.Mask(code))?second:Probe.Run(Profiles.Mask(code));
            } catch(Exception e) {
                if(session.Active!=code) throw;
                autoLog="Не удалось включить запасную стратегию. "+e.Message;
            }
        }
        static string Warning(Probe[] probes) {
            int mask=Probe.Weak(probes);
            if(mask==0) return "";
            return Profiles.Label(mask)+(probes.Any(p=>!p.Ok)?" — сбой проверки. Подробнее в «Проверить связь».":" — медленный ответ. Подробнее в «Проверить связь».");
        }
        async void Power(int code) {
            if(busy || preview || closing) return;
            busy=true; hint="";
            bool automatic=strategy==0;
            Page("Home");
            Txt("Status").Text=code==0?"Выключение…":current==0?(!Directory.Exists(Profiles.Bin)?"Загрузка компонентов…":"Включение…"):"Переключение…";
            try {
                work=Task.Run(()=>{lock(session) Switch(code,automatic);});
                await work;
                current=session.Active; appliedStrategy=strategy;
                if(autoResults!=null) {
                    foreach(var probe in autoResults) Log(probe.ToString());
                    if(autoLog.Length>0) Log(autoLog);
                    hint=Warning(autoResults);
                }
                Log(current==0?"Остановлено":"Запуск: "+Profiles.Label(Profiles.Mask(current))+" · "+Profiles.StrategyName(current)+((current&16)!=0?" + STUN":""));
            } catch(Exception e) {current=session.Active;Error(e);}
            finally {busy=false;Glow(); Update();}
        }
        static string Size(long n) {
            if(n<0)return "—";
            double value=n;
            string[] units={"Б","КБ","МБ","ГБ","ТБ"};
            int i=0;
            while(value>=1024 && i<4){value/=1024;i++;}
            return value.ToString(i==0?"0":"0.#")+" "+units[i];
        }
        void TrafficView(){
            Txt("Rx").Text=Size(current==0?0:session.Down);
            Txt("Tx").Text=Size(current==0?0:session.Up);
        }
        bool polling;
        async void Heartbeat() {
            if(current==0 || busy || polling || closing) return;
            polling=true;
            try {
                await Task.Run(()=> {lock(session) session.Request(32);});
                TrafficView();
                if(!busy && session.Active==0 && !closing) {
                    current=0; hint="Процесс winws остановился. Включите Zapret ещё раз.";
                    Log(hint); Glow(); Update();
                }
            } catch(Exception ex) {current=0;Glow();Error(ex);Update();}
            finally {polling=false;}
        }
        void Title(string title,bool retry) {
            fromSettings=false;
            Txt("ReportTitle").Text=title;
            Find<StackPanel>("Results").Children.Clear();
            Find<ScrollViewer>("Scroll").ScrollToTop();
            Btn("Again").Visibility=retry?Visibility.Visible:Visibility.Collapsed;
            Page("Report");
        }
        void Add(string text,bool bold=false) {
            var line=new TextBlock {Text=text, TextWrapping=TextWrapping.Wrap,FontSize=bold?18:14,
                FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,Margin=new Thickness(0,bold?10:4,0,3)};
            line.SetResourceReference(TextBlock.ForegroundProperty,bold?"Text":"Sub");
            Find<StackPanel>("Results").Children.Add(line);
        }
        void History() {
            Title("Журнал",false); fromSettings=true;
            try {
                var rows=File.Exists(LogPath)?File.ReadAllLines(LogPath):new string[0];
                if(rows.Length==0) Add("Событий пока нет.");
                foreach(string entry in rows.Reverse().Take(100)) Add(entry);
            } catch(Exception e) {Add(e.Message);}
        }
        int pageIndex;
        async void Report() {
            if(checking || busy || preview) return;
            int mask=current!=0?Profiles.Mask(current):Mask;
            checking=true;
            Title("Проверка связи",true);
            int page=pageIndex;
            Add("Подключаюсь к серверам…",true);
            Add(Profiles.Label(mask));
            try {
                var checks=await Task.Run(()=>Probe.Run(mask));
                if(closing || page!=pageIndex) return;
                hint=current!=0?Warning(checks):"";
                ShowReport(checks,current!=0,Probe.Tunnel());
            } catch(Exception e) {if(page==pageIndex) Error(e);}
            finally {checking=false; Update();}
        }
        void ShowReport(Probe[] checks,bool active,bool tunnel) {
            Find<StackPanel>("Results").Children.Clear();
            Add(active?"Стратегия — "+Profiles.StrategyName(current):"Проверка без Zapret");
            foreach(var group in checks.GroupBy(r=>r.Service)) {
                Add(Profiles.Names[group.Key]+"   ·   "+(group.All(x=>x.Ok)?(group.Any(x=>x.Slow)?"медленный ответ":"есть ответ"):group.Any(x=>x.Ok)?"частичный ответ":"нет связи"),true);
                foreach(var item in group) {
                    string name=item.DisplayHost;
                    Add((item.Ok?"":"Сбой · ")+name+"  ·  "+item.Detail+"  ·  "+item.Ms+" мс");
                    Log(item.ToString());
                }
            }
            if(checks.Any(x=>x.Service==2)) Add("Коды 401, 404 и 405 на тестовых запросах означают, что сервер ответил. Профиль и группа в игре при этом не проверяются.");
            if(checks.Any(x=>x.Service==4)) Add("SoundCloud — проверены сайт и скрипт плеера. Воспроизведение проверяется отдельно.");
            if(checks.Any(x=>x.Service==3)) Add("Проверка Roblox включает миниатюры. Вход в игру проверяется отдельно.");
            if(checks.Any(x=>x.Service==1)) Add("Для проверки голоса нужен звонок в Discord.");
            if(tunnel) Add("Обнаружен Quattro. Тест может идти через VPN. Правила Zapret действуют только на физическом адаптере.");
        }
        void Restore() {
            if(closing) return;
            win.Show(); win.WindowState=WindowState.Normal; win.Activate();
        }
        void OnClosing(object sender,CancelEventArgs e) {
            if(preview) return;
            if(!quitting && Flag("Tray") && tray!=null) {
                e.Cancel=true;win.Hide();return;
            }
            if(busy && !quitting) {e.Cancel=true; Restore();return;}
            closing=true; clock.Stop();images.Stop();
        }
        void StartTray() {
            tray=new Forms.NotifyIcon();
            tray.Icon=Drawing.Icon.ExtractAssociatedIcon(Session.Exe);
            var menu=new Forms.ContextMenuStrip();
            menu.Items.Add("Открыть Zapret",null,(o,e)=>Restore());
            menu.Items.Add("Включить / выключить",null,(o,e)=> {
                if(!busy && (current!=0||Mask!=0)) Power(current==0?Code:0); else Restore();
            });
            menu.Items.Add("Выход и остановка",null,(o,e)=>{if(busy) {Restore();return;} quitting=true;win.Close();});
            tray.ContextMenuStrip=menu;
            tray.MouseClick+=(o,e)=>{if(e.Button==Forms.MouseButtons.Left)Restore();};
            tray.Visible=true; Update();
        }
        void Start(bool hidden,bool connect,EventWaitHandle wake) {
            var app=Application.Current;
            app.MainWindow=win;
            app.ShutdownMode=ShutdownMode.OnMainWindowClose;
            app.SessionEnding+=(o,e)=>{quitting=true;};
            StartTray();
            var signal=ThreadPool.RegisterWaitForSingleObject(wake,(state,timeout)=>win.Dispatcher.BeginInvoke((Action)Restore),null,Timeout.Infinite,false);
            try {
                if(!hidden) win.Show();
                if(connect && Mask>0) win.Dispatcher.BeginInvoke((Action)(()=>Power(Code)),DispatcherPriority.ApplicationIdle);
                clock.Start();images.Start();
                app.Run();
            } finally {signal.Unregister(null);}
        }
        public void Dispose() {
            closing=true; clock.Stop();images.Stop();
            if(tray!=null) {tray.Visible=false;tray.Dispose();}
            lock(session)session.Dispose();
        }
        [STAThread]
        public static int Main(string[] args) {
            if(args.Length==2 && args[0]=="--worker") return Engine.Worker(args[1]);
            try {
                bool created;
                using(var wake=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\ZapretDesktop-32580fd0",out created)) {
                    if(!created) {wake.Set();return 0;}
                    new Application();
                    using(var d=new Desktop(false)) d.Start(args.Length==1 && args[0]=="--tray",args.Length==1 && args[0]=="--connect",wake);
                }
                return 0;
            } catch(Exception e) {
                MessageBox.Show(e.GetBaseException().Message,"Zapret",MessageBoxButton.OK,MessageBoxImage.Error);
                return 1;
            }
        }
    }
}



