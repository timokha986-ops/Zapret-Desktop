using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ZapretDesktop;

class Check {
    static void Show(int mask) {
        foreach(var r in Probe.Run(mask)) Console.WriteLine((r.Ok?"+ ":"- ")+r);
    }
    static int Main(string[] args) {
        if(args.Length==2 && args[0]=="--worker") return Engine.Worker(args[1]);
        try {
            if(args.Length==1 && args[0]=="--prepare-test") {
                using(var s=new Session()){s.Request(33);}
                using(Profiles.Verify())Console.WriteLine("Runtime verified, 62 profiles OK");
                return 0;
            }
            for(int v=0;v<=1;v++) for(int m=1;m<32;m++) for(int s=0;s<2;s++) {
                string rules=Profiles.Build(m,v,s!=0);
                for(int n=0;n<5;n++)
                    if(rules.Contains(Profiles.Domains[n])!=((m&(1<<n))!=0)) throw new Exception("domains");
                bool discord=(m&2)!=0;
                if(discord!=rules.Contains("--filter-l7=discord") || (discord && s==1)!=rules.Contains(",stun")
                   || rules.Contains("5222") || (m==4 && rules.Contains("--wf-udp")) || (!discord && rules.Contains("50000"))
                   || rules.Contains("any-protocol") || rules.Length>=8000) throw new Exception("filters");
            }
            if(Probe.AssetEnd(206,15578,true) || !Probe.AssetEnd(206,131072,true) || Probe.AssetEnd(403,131072,true) || Probe.AssetEnd(200,131072,false)) throw new Exception("Asset validation");
            int count=0;
            for(int n=1;n<=16383;n++) {
                try {
                    string rules=Profiles.FromCode(n);
                    if(Profiles.Mask(n)==0 || (n&32)!=0 || rules.Length>7900)throw new Exception("bad code "+n);
                    count++;
                    if((n&4)!=0) {
                        var hosts=Profiles.Domains[2].Split(',');
                        if(hosts.Any(h=>new[]{"links-public-service-live.ol.epicgames.com","xmpp-service-prod.ol.epicgames.com","egdownload.fastly-edge.com","party-service-prod.ol.epicgames.com"}.Any(x=>x==h||x.EndsWith("."+h)))) throw new Exception("broad Fortnite rule");
                        if(!rules.Contains("--filter-tcp=443 --hostlist-domains=gc.svc.") || rules.Contains("9000-9199,15000-15199")!=((n&1024)!=0))throw new Exception("Fortnite selection");
                    }
                } catch(ArgumentOutOfRangeException){}
            }
            if(count!=674) throw new Exception("bad count: "+count);
            Probe[] a={new Probe{Host="www.youtube.com",Service=0,Ok=false},new Probe{Host="i.ytimg.com",Service=0,Ok=true},new Probe{Host="discord.com/app",Service=1,Ok=true,Ms=2550},new Probe{Host="Epic",Service=2,Ok=true}};
            Probe[] b={new Probe{Host="www.youtube.com",Service=0,Ok=true},new Probe{Host="i.ytimg.com",Service=0,Ok=true},new Probe{Host="discord.com/app",Service=1,Ok=false}};
            if(Probe.Weak(a)!=3 || Probe.Better(a,b,3)!=1 || Profiles.Alternate(1)!=8)throw new Exception("independent selection");
            Console.WriteLine("674 profile encodings and independent selection OK");
            if(args.Length==0) return 0;
            Console.WriteLine( "Quattro tunnel: "+Probe.Tunnel());
            Console.WriteLine("Baseline"); Show(7);
            if(args[0]!="--live") return 0;
            using(var session=new Session()) {
                session.Request(33);
                Console.WriteLine("winws --dry-run: 62 unique configurations OK");
                foreach(int mask in new[]{512,1028,1543,515,519,7}) {
                    session.Request(mask);
                    if(session.Active!=mask) throw new Exception("start");
                    Console.WriteLine("Running: "+Profiles.Label(mask&7)+" ["+mask+"]");
                    if(mask==1543) Show(15);
                    Thread.Sleep(750);
                    session.Request(32);
                    if(session.Active!=mask) throw new Exception("heartbeat");
                }
                session.Request(0);
                Console.WriteLine("Stopped: "+(session.Active==0));
            }
            return 0;
        } catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}

