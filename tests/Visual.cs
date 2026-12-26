using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Linq;
namespace ZapretDesktop {
    internal sealed partial class Desktop {
        void Render(string name) {
            var visual=Find<FrameworkElement>("Frame");
            visual.Measure(new Size(960,640));visual.Arrange(new Rect(0,0,960,640));visual.UpdateLayout();
            var bmp=new RenderTargetBitmap(960,640,96,96,PixelFormats.Pbgra32);
            bmp.Render(visual);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bmp));
            using(var f=File.Create("tests\\"+name+".png"))encoder.Save(f);
        }
        public void Shot() {
            Render("Off");
            current=1030;Glow();Update();Render("On");
            for(int n=0;n<32;n++) {
                Pick(n);Update();
                if(Mask!=n || Dirty!=(n!=6)) throw new Exception("Selection "+n);
            }
            Pick(6);
            Btn("All").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            if(Mask!=31) throw new Exception("select all");
            Render("Changed");
            current=3591;Glow();Update();Render("All");
            Btn("All").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            if(Mask!=0 || !Btn("Power").IsEnabled) throw new Exception("deselect");
            Pick(7);Page("Settings");Render("Settings");
            Box("Light").IsChecked=true;Theme();Page("Home");Render("Light");
            Box("Light").IsChecked=false;Theme();Page("Home");
            current=0;Pick(0);Update();Glow();Render("Empty");
            if(Btn("Power").IsEnabled) throw new Exception("empty");
            Title("Проверка связи",true);
            ShowReport(new[]{new Probe {Service=0,Host="www.youtube.com",Detail="HTTP 204",Ok=true,Ms=222},new Probe{Service=0,Host="i.ytimg.com",Detail="HTTP 204",Ok=true,Ms=140},
                new Probe{Service=1,Host="discord.com",Detail="HTTP 200",Ok=true,Ms=182},new Probe{Service=1,Host="gateway.discord.gg",Detail="WebSocket OK",Ok=true,Ms=214},
                new Probe{Service=2,Host="lightswitch-public-service-prod06.ol.epicgames.com",Detail="HTTP 404",Ok=true,Ms=245},
                new Probe{Service=2,Host="account-public-service-prod.ol.epicgames.com",Detail="HTTP 404",Ok=true,Ms=442}},false,true);
            Render("Report");
            Console.WriteLine("Rendered 8 windows, checked all selection states.");
        }
    }
    class VisualTest {
        [STAThread] public static int Main() {
            try {
                new Application();
                using(var d=new Desktop(true)) d.Shot();
                return 0;
            } catch(Exception e) {Console.Error.WriteLine(e); return 1;}
        }
    }
}
