using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;

namespace ZapretDesktop
{
    // Only fixed inputs are passed to the elevated process. No user-editable scripts or .bat files.
    internal static class Profiles
    {
        public static readonly string Bin = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),@"ZapretDesktop\Flowseal-1.10.4");
        const string ArchiveUrl="https://github.com/Flowseal/zapret-discord-youtube/releases/download/1.10.4/zapret-discord-youtube-1.10.4.zip";
        const string ArchiveHash="291AF673BD0238506F9548E0E94CA0ABF244000F4C9A06960544FB01C5F97B34";
        static string Digest(byte[] bytes) {
            using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","");
        }
        public static bool Ready() {
            try {using(Verify())return true;} catch(IOException){return false;} catch(InvalidDataException){return false;}
        }
        // Only the elevated helper writes the fixed runtime directory.
        public static void Prepare() {
            if(Ready())return;
            byte[] data;
            try {
                System.Net.ServicePointManager.SecurityProtocol=System.Net.SecurityProtocolType.Tls12;
                var req=(System.Net.HttpWebRequest)System.Net.WebRequest.Create(ArchiveUrl);
                req.UserAgent="ZapretDesktop/1.7";req.Timeout=30000;req.ReadWriteTimeout=30000;
                using(var response=req.GetResponse())
                using(var input=response.GetResponseStream())
                using(var buffer=new MemoryStream()) {
                    var block=new byte[32768];int n;
                    while((n=input.Read(block,0,block.Length))>0) {
                        if(buffer.Length+n>16777216)throw new InvalidDataException("Слишком большой архив.");
                        buffer.Write(block,0,n);
                    }
                    data=buffer.ToArray();
                }
            } catch(Exception ex){throw new IOException("Не удалось скачать Flowseal 1.10.4. Проверьте доступ к GitHub. "+ex.Message);}
            if(Digest(data)!=ArchiveHash)throw new InvalidDataException("Контрольная сумма архива Flowseal не совпала.");
            Directory.CreateDirectory(Bin);
            using(var zip=new System.IO.Compression.ZipArchive(new MemoryStream(data))) {
                foreach(var entry in Pins) {
                    var file=zip.GetEntry("zapret-discord-youtube-1.10.4/bin/"+entry.Key);
                    if(file==null)throw new InvalidDataException(entry.Key);
                    byte[] bytes;
                    using(var input=file.Open())using(var buf=new MemoryStream()){input.CopyTo(buf);bytes=buf.ToArray();}
                    if(Digest(bytes)!=entry.Value)throw new InvalidDataException(entry.Key);
                    string path=Path.Combine(Bin,entry.Key),tmp=path+"."+Guid.NewGuid().ToString("N");
                    using(var output=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))output.Write(bytes,0,bytes.Length);
                    if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);
                }
            }
            using(Verify()){}
        }
        public static readonly string[] Names = { "YouTube", "Discord", "Fortnite", "Roblox", "SoundCloud" };
        public static readonly string[] Domains = {
            "youtube.com,youtu.be,youtube-nocookie.com,googlevideo.com,ytimg.com,ytimg.l.google.com,youtubei.googleapis.com,youtube.googleapis.com,youtubeembeddedplayer.googleapis.com,youtubekids.com,yt3.ggpht.com,yt4.ggpht.com,yt3.googleusercontent.com,wide-youtube.l.google.com,yt-video-upload.l.google.com,youtube-ui.l.google.com,jnn-pa.googleapis.com",
            "discord.com,discord.gg,discordapp.com,discordapp.net,discord.media,discordcdn.com,discord.app,dis.gd,discord.co,discord.dev,discord.gift,discord.gifts,discord.new,discord.store,discord-activities.com,discordactivities.com,discordsays.com,discordstatus.com,discord-attachments-uploads-prd.storage.googleapis.com",
            // Avoid blanket processing of working party, discovery, links, downloads and launcher endpoints.
            "gc.svc.live.fngw.ol.epicgames.com,mcp-gc.live.fngw.ol.epicgames.com,cosmo.fdeb.live.use1a.on.epicgames.com,api.epicgames.dev,lightswitch-public-service-prod06.ol.epicgames.com,cdn2.unrealengine.com",
            "roblox.com,rbxcdn.com,rbx.com,robloxcdn.com",
            "soundcloud.com,sndcdn.com"
        };
        static readonly Dictionary<string,string> Pins = new Dictionary<string,string> {
            {"winws.exe","AFFB4F69D2EA302A7ABCCD5325D81826E140DDAE014F1E070BC4A6C0DD555188"},
            {"cygwin1.dll","103104A52E5293CE418944725DF19E2BF81AD9269B9A120D71D39028E821499B"},
            {"WinDivert.dll","C1E060EE19444A259B2162F8AF0F3FE8C4428A1C6F694DCE20DE194AC8D7D9A2"},
            {"WinDivert64.sys","8DA085332782708D8767BCACE5327A6EC7283C17CFB85E40B03CD2323A90DDC2"},
            {"ACTIVE_GAME_UDP.bin","E065870CB0D13152E6132807BBF42218A9E7CD8D96F5602B61674CC540F3A56E"},
            {"ACTIVE_DISCORD_UDP.bin","2FE18B3BD20807D36704D0B072092EE49AE84EDCA907A4420AB9A0F0F28FDDCF"},
            {"quic_initial_www_google_com.bin","F4589C57749F956BB30538197A521D7005F8B0A8723B4707E72405E51DDAC50A"},
            {"tls_clienthello_4pda_to.bin","EEFEAF09DDE8D69B1F176212541F63C68B314A33A335ECED99A8A29F17254DA8"},
            {"tls_clienthello_www_google_com.bin","936C2BEE4CFB80AA3C426B2DCBCC834B3FBCD1ADB17172959DC569C73A14275C"}
        };
        // Keep handles open while starting winws so the checked files cannot be overwritten during launch.
        public static IDisposable Verify()
        {
            var files = new CheckedFiles();
            try {
                using (var sha = SHA256.Create()) {
                    foreach (var p in Pins) {
                        var f = File.Open(Path.Combine(Bin,p.Key),FileMode.Open,FileAccess.Read,FileShare.Read);
                        files.Add(f);
                        string hash = BitConverter.ToString(sha.ComputeHash(f)).Replace("-","");
                        if (hash != p.Value) throw new InvalidDataException("Файл изменился: " + p.Key + ". Проверьте версию Zapret.");
                    }
                }
                return files;
            } catch { files.Dispose(); throw; }
        }
        sealed class CheckedFiles : List<FileStream>, IDisposable {
            public void Dispose() { foreach(var f in this) f.Dispose(); }
        }
        public static int Encode(int mask) {return (mask&7)|((mask&8)<<6)|((mask&16)<<7);}
        public static int Mask(int code) {return (code&7)|((code>>6)&8)|((code>>7)&16);}
        public static string Label(int mask) {
            return string.Join(" + ",Names.Where((s,i) => (mask & (1<<i))!=0));
        }
        const string Private = " --ipset-exclude-ip=0.0.0.0/8,10.0.0.0/8,127.0.0.0/8,172.16.0.0/12,192.168.0.0/16,169.254.0.0/16,224.0.0.0/4,100.64.0.0/10,::1,fc00::/7,fe80::/10";
        const string Voice = "19294-19344,50000-50100";
        const string Media = "2053,2083,2087,2096,8443";

        const string Pattern = " --dpi-desync-split-seqovl-pattern=" + "tls_clienthello_";

        // The low three bits select services. The fallback flags can be combined independently.
        public static readonly int[] Fallback = {8,64,128,4096,8192};
        public static int Alternate(int mask) {
            int flags=0;
            for(int i=0;i<Names.Length;i++) if((mask&(1<<i))!=0) flags|=Fallback[i];
            return flags;
        }
        public static string StrategyName(int code) {
            int alt=code & Alternate(Mask(code));
            if(alt==0) return "основная";
            if(alt==Alternate(Mask(code))) return "запасная";
            return "запасная для "+string.Join(", ",Names.Where((s,i)=>(alt&Fallback[i])!=0));
        }
        static string Tls(int service,bool backup) {

            string prefix=service==0?" --ip-id=zero":"";
            if(!backup) return prefix+" --dpi-desync=fake,fakedsplit --dpi-desync-fooling=ts --dpi-desync-repeats=6 --dpi-desync-fakedsplit-pattern=0x00 --dpi-desync-fake-tls=tls_clienthello_www_google_com.bin";
            if(service!=0) return " --dpi-desync=hostfakesplit --dpi-desync-fooling=ts --dpi-desync-hostfakesplit-mod=host=www.google.com";
            return prefix+" --dpi-desync=fake,multisplit --dpi-desync-split-seqovl=681 --dpi-desync-split-pos=1 --dpi-desync-fooling=ts --dpi-desync-repeats=8"+Pattern+"www_google_com.bin --dpi-desync-fake-tls=tls_clienthello_www_google_com.bin";
        }
        public static string Build(int mask,int variant,bool stun) {
            if(mask<1 || mask>31 || variant<0 || variant>1) throw new ArgumentOutOfRangeException("profile");
            return FromCode(Encode(mask)|(variant==1?Alternate(mask):0)|(stun && (mask&2)!=0?16:0));
        }
        public static string FromCode(int code) {
            int mask=Mask(code);
            if(mask==0 || (code & ~(Encode(mask)|Alternate(mask)|((mask&2)!=0?16:0)|((mask&4)!=0?1024:0)))!=0) throw new ArgumentOutOfRangeException("code");
            bool stun=(code&16)!=0;
            bool discord=(mask&2)!=0;
            var rules=new List<string>();
            bool match=(code&1024)!=0;
            string udp=(mask&27)!=0?"443":"";
            if(discord)udp+=","+Voice;
            if(match)udp+=(udp.Length>0?",":"")+"9000-9199,15000-15199";
            string filter=(mask==4?"--wf-tcp=443":"--wf-tcp=80,443")+(discord?","+Media:"")+(udp.Length>0?" --wf-udp="+udp:"");
            if(discord) {
                // Never claim all game UDP. STUN is shared by other apps and is strictly opt-in.
                string sample="ACTIVE_DISCORD_UDP.bin";
                rules.Add("--filter-udp="+Voice+" --filter-l7=discord"+(stun?",stun":"")+Private+" --dpi-desync=fake --dpi-desync-fake-discord="+sample+(stun?" --dpi-desync-fake-stun="+sample:"")+" --dpi-desync-repeats=6");
                rules.Add("--filter-tcp="+Media+" --hostlist-domains=discord.media"+Private+Tls(1,(code&64)!=0));
            }
            string quic=string.Join(",",Domains.Where((s,i)=>i!=2 && (mask&(1<<i))!=0));
            if(quic.Length>0) rules.Add("--filter-udp=443 --hostlist-domains="+quic+Private+" --dpi-desync=fake --dpi-desync-repeats=6 --dpi-desync-fake-quic=quic_initial_www_google_com.bin");
            for(int i=0;i<Names.Length;i++) {
                if((mask&(1<<i))==0) continue;
                rules.Add((i==2?"--filter-tcp=443":"--filter-tcp=80,443")+" --hostlist-domains="+Domains[i]+Private+Tls(i,(code&Fallback[i])!=0));
            }
            if(match) rules.Add("--filter-udp=9000-9199,15000-15199 --filter-l7=unknown"+Private+" --dpi-desync=fake --dpi-desync-any-protocol=1 --dpi-desync-fake-unknown-udp=ACTIVE_GAME_UDP.bin --dpi-desync-repeats=3 --dpi-desync-cutoff=n2");
            return filter+" "+string.Join(" --new ",rules);
        }
    }
}



