using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Net.NetworkInformation;

namespace ZapretDesktop {
    internal sealed class Probe {
        public int Service;
        public string Host;
        public string Detail;
        public bool Ok;
        public long Ms;
        public override string ToString() { return Host+"  ·  "+Detail+"  ·  "+Ms+" мс"; }
        static readonly string[] Urls={
            "https://www.youtube.com/","https://i.ytimg.com/generate_204",
            "https://discord.com/app","https://gateway.discord.gg/",
            "https://lightswitch-public-service-prod06.ol.epicgames.com/","https://account-public-service-prod.ol.epicgames.com/",
            "https://cdn.discordapp.com/embed/avatars/0.png","https://discord.com/api/v10/gateway",
            "https://gc.svc.live.fngw.ol.epicgames.com/",
            "https://mcp-gc.live.fngw.ol.epicgames.com/fortnite/api/storefront/v2/catalog",
            "https://links-public-service-live.ol.epicgames.com/links/api/fn/mnemonic",
            "https://fn-service-discovery-live-public.ogs.live.on.epicgames.com/",
            "https://cosmo.fdeb.live.use1a.on.epicgames.com/",
            "https://party-service-prod.ol.epicgames.com/",
            "https://egdownload.fastly-edge.com/perf/data50.bin",
            "https://cdn2.unrealengine.com/mkart-fnbr-44-10-winterfest-lobbybg-final-4k-v2-3840x1920-72520162e45b.jpg",
            "https://tr.rbxcdn.com/180DAY-59ed9bd6343f7940fe9ad9b955977504/512/512/Image/Png/noFilter","https://thumbnails.roblox.com/v1/games/icons?universeIds=994732206&size=512x512&format=Png&isCircular=false","https://www.roblox.com/","https://clientsettingscdn.roblox.com/v2/client-version/WindowsPlayer",
            "https://soundcloud.com/","https://w.soundcloud.com/player/api.js"};
        static int ServiceIndex(int n){return n>=20?4:n>=16?3:n>=8?2:n>=6?1:n/2;}
        public string DisplayHost {
            get {
                if(Service!=2) return Host;
                if(Host.StartsWith("lightswitch-")) return "Доступ к игре";
                if(Host.StartsWith("account-")) return "Учётная запись";
                if(Host.StartsWith("gc.svc.")) return "Шкафчик";
                if(Host.StartsWith("mcp-gc.")) return "Сервер профиля";
                if(Host.StartsWith("links-")) return "Выбор режима";
                if(Host.StartsWith("fn-service-")) return "Поиск";
                if(Host.StartsWith("cosmo.")) return "Контент лобби";
                if(Host.StartsWith("party-")) return "Группы";
                if(Host.StartsWith("egdownload.")) return "Загрузка Epic";
                if(Host.StartsWith("cdn2.")) return "Изображение лобби";
                return Host;
            }
        }
        const int SampleBytes=131072;
        public static bool AssetEnd(int status,int count,bool jpeg) {
            return (status==200 || status==206) && count==SampleBytes && jpeg;
        }
        static bool Content(HttpWebResponse response,int n) {
            int status=(int)response.StatusCode;
            if(n==16) {
                if(status!=200 || !response.ContentType.StartsWith("image/"))return false;
                var block=new byte[8192]; int total=0;
                using(var input=response.GetResponseStream()){
                    int read;
                    while(total<2097152 && (read=input.Read(block,0,block.Length))>0)total+=read;
                }
                return total>4096 && total<2097152 && (response.ContentLength<0 || total==response.ContentLength);
            }
            if(n>=17) return status>=200 && status<400;
            if(n==9) return status==401;
            if(n==10) return status==405 || status==401;
            if(n==4 || n==5 || (n>=8 && n<14)) return (status>=200 && status<300)||status==404||status==401||status==405;
            if(n==1) return status==204;
            if(status!=200 && !(n>=14 && status==206)) return false;
            int limit=n>=14?SampleBytes:n==0?49152:n==2?16384:2048;
            var bytes=new byte[limit]; int count=0;
            using(var s=response.GetResponseStream()) {
                while(count<limit) {
                    int read=s.Read(bytes,count,limit-count); if(read==0) break;
                    count+=read;
                }
            }
            if(n>=14) return AssetEnd(status,count,n!=15 || (bytes[0]==255 && bytes[1]==216));
            if(n==6) return count>=256 && response.ContentType.StartsWith("image/");
            string html=Encoding.UTF8.GetString(bytes,0,count);
            if(n==7) return html.Contains("gateway.discord.gg");
            return count>=8192 && html.IndexOf(n==0?"youtube":"discord",StringComparison.OrdinalIgnoreCase)>=0;
        }
        public bool Slow {get {return Ok && Ms>(Service==2?3000:2000);}}
        public static int Weak(Probe[] probes) {
            int mask=0;
            foreach(var p in probes) if(!p.Ok || p.Slow) mask|=1<<p.Service;
            return mask;
        }
        static int Quality(Probe[] probes,int service) {
            var group=probes.Where(p=>p.Service==service);
            return group.Sum(p=>!p.Ok?0:((p.Host=="www.youtube.com"||p.Host=="discord.com/app"||p.Host=="gateway.discord.gg")?200:100)-(p.Slow?10:0));
        }
        public static int Better(Probe[] primary,Probe[] candidate,int tried) {
            int mask=0;
            for(int i=0;i<Profiles.Names.Length;i++) if((tried&(1<<i))!=0 && Quality(candidate,i)>Quality(primary,i)) mask|=1<<i;
            return mask;
        }
        [System.Runtime.InteropServices.DllImport("dnsapi.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode,ExactSpelling=true)]
        static extern bool DnsFlushResolverCacheEntry_W(string name);
        public static bool RefreshImages() {
            const string host="tr.rbxcdn.com";
            for(int i=0;i<3;i++) {
                try {if(Dns.GetHostAddresses(host).Length>0)return true;}catch(System.Net.Sockets.SocketException){}
                try {DnsFlushResolverCacheEntry_W(host);}catch(EntryPointNotFoundException){}
                if(i<2) Thread.Sleep(500*(i+1));
            }
            return false;
        }
        static Probe Check(int n) {
            var uri = new Uri(Urls[n]);
            var result=new Probe { Service=ServiceIndex(n), Host=n==2?"discord.com/app":n==7?"discord.com/API":uri.Host };
            var watch=Stopwatch.StartNew();
            try {
                if(n==3) {
                    using(var ws=new ClientWebSocket())
                    using(var timeout=new CancellationTokenSource(4400)) {
                        ws.ConnectAsync(new Uri("wss://gateway.discord.gg/?v=10&encoding=json"),timeout.Token).GetAwaiter().GetResult();
                        var data=new byte[4096];
                        var frame=ws.ReceiveAsync(new ArraySegment<byte>(data),timeout.Token).GetAwaiter().GetResult();
                        result.Ok=frame.MessageType==WebSocketMessageType.Text && Encoding.UTF8.GetString(data,0,frame.Count).Contains("heartbeat_interval");
                        result.Detail=result.Ok?"WebSocket OK":"Нет Hello";
                        result.Ms=watch.ElapsedMilliseconds;
                        if(ws.State==WebSocketState.Open) {
                            try { ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure,"",timeout.Token).GetAwaiter().GetResult(); } catch {}
                        }
                        return result;
                    }
                }
                if(n==16 && !RefreshImages()){result.Detail="Ошибка DNS";result.Ms=watch.ElapsedMilliseconds;return result;}
                var req=(HttpWebRequest)WebRequest.Create(uri);
                req.AllowAutoRedirect=false;
                req.Timeout=4200; req.ReadWriteTimeout=3000; req.KeepAlive=false;
                if(n==14 || n==15) req.AddRange(0,SampleBytes-1);
                else req.AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate;
                req.ConnectionGroupName=Guid.NewGuid().ToString("N");
                req.UserAgent="Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/131.0.0.0 Safari/537.36";
                req.Proxy=null;
                HttpWebResponse response;
                try { response=(HttpWebResponse)req.GetResponse(); }
                catch(WebException e) { response=e.Response as HttpWebResponse; if(response==null) throw; }
                using(response) {
                    int code=(int)response.StatusCode;
                    result.Detail="HTTP "+code;
                    result.Ok=Content(response,n);
                    if((n==14 || n==15) && result.Ok) result.Detail="128 КБ";
                    if((code==200 || code==206) && !result.Ok) result.Detail+=" · неполный ответ";
                }
            } catch(WebException e) {
                result.Detail=e.Status==WebExceptionStatus.Timeout?"Тайм-аут":
                    (e.Status==WebExceptionStatus.NameResolutionFailure?"Ошибка DNS":"Нет ответа ("+e.Status+")");
            } catch(Exception e) { result.Detail=e.Message; }
            result.Ms=watch.ElapsedMilliseconds;
            return result;
        }
        public static Probe[] Run(int mask) {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            int threads,ports;
            ThreadPool.GetMinThreads(out threads,out ports);
            if(threads<20) ThreadPool.SetMinThreads(20,ports);
            var jobs=Enumerable.Range(0,Urls.Length).Where(n=>(mask & (1<<ServiceIndex(n)))!=0)
                .Select(n=>Task.Run(()=>Check(n))).ToArray();
            Task.WaitAll(jobs);
            return jobs.Select(t=>t.Result).ToArray();
        }
        public static bool Tunnel() {
            try { return NetworkInterface.GetAllNetworkInterfaces().Any(n=>n.OperationalStatus==OperationalStatus.Up && n.Name.Equals("quattro-tun",StringComparison.OrdinalIgnoreCase)); }
            catch { return false; }
        }
    }
}
