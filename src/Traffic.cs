using System;
using System.Threading;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Linq;

namespace ZapretDesktop {
    // Observe only. No reinjection, logging or payload retention.
    internal sealed class Traffic : IDisposable {
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
        static extern IntPtr LoadLibraryEx(string name,IntPtr file,uint flags);
        [DllImport("kernel32.dll",ExactSpelling=true)]
        static extern IntPtr GetProcAddress(IntPtr module,string name);
        static readonly IntPtr Library=LoadLibraryEx(System.IO.Path.Combine(Profiles.Bin,"WinDivert.dll"),IntPtr.Zero,0x900);
        static Delegate Bind(string name,Type type) {
            if(Library==IntPtr.Zero)throw new DllNotFoundException();
            var proc=GetProcAddress(Library,name);
            if(proc==IntPtr.Zero)throw new EntryPointNotFoundException();
            return Marshal.GetDelegateForFunctionPointer(proc,type);
        }
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate IntPtr Open(string filter,int layer,short priority,ulong flags);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate bool Recv(IntPtr h,[Out]byte[] packet,uint size,out uint length,[Out]byte[] address);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate bool Close(IntPtr h);
        static readonly Open WinDivertOpen=(Open)Bind("WinDivertOpen",typeof(Open));
        static readonly Recv WinDivertRecv=(Recv)Bind("WinDivertRecv",typeof(Recv));
        static readonly Close WinDivertClose=(Close)Bind("WinDivertClose",typeof(Close));
        static Traffic() {}
        readonly string[] domains;
        readonly Dictionary<ulong,int> flows=new Dictionary<ulong,int>();
        IntPtr handle;
        volatile bool live;
        long down,up;
        public long Down { get{return live?Interlocked.Read(ref down):-1;} }
        public long Up { get{return live?Interlocked.Read(ref up):-1;} }
        public Traffic(int code,int index) {
            int mask=Profiles.Mask(code);
            domains=Profiles.Domains.Where((d,i)=>(mask&(1<<i))!=0).SelectMany(d=>d.Split(',')).ToArray();
            string ports="tcp.DstPort == 443";
            if((mask&2)!=0)foreach(int port in new[]{2053,2083,2087,2096,8443})ports+=" or tcp.DstPort == "+port;
            string filter="ifIdx == "+index+" and ip and tcp and !loopback and ((outbound and ("+ports+")) or (inbound and ("+ports.Replace("DstPort","SrcPort")+")))";
            handle=WinDivertOpen(filter,0,1000,5); // SNIFF | RECV_ONLY
            if(handle==IntPtr.Zero || handle==new IntPtr(-1)){handle=IntPtr.Zero;return;}
            live=true;
            try {new Thread(Read){IsBackground=true}.Start();}catch{Dispose();throw;}
        }
        static int U(byte[] b,int i){return (b[i]<<8)+b[i+1];}
        bool Matches(byte[] b,int p,int end) {
            if(p+44>end || b[p]!=22 || b[p+5]!=1)return false;
            p+=43; p+=1+b[p];
            if(p+2>end)return false;
            p+=2+U(b,p);
            if(p>=end)return false;
            p+=1+b[p];
            if(p+2>end)return false;
            end=Math.Min(end,p+2+U(b,p));p+=2;
            while(p+4<=end) {
                int type=U(b,p),len=U(b,p+2);p+=4;
                if(p+len>end)return false;
                if(type==0 && len>=6 && b[p+2]==0) {
                    int size=U(b,p+3);
                    if(size>253 || size+5>len)return false;
                    string name=System.Text.Encoding.ASCII.GetString(b,p+5,size);
                    return domains.Any(d=>name.Equals(d,StringComparison.OrdinalIgnoreCase)||name.EndsWith("."+d,StringComparison.OrdinalIgnoreCase));
                }
                p+=len;
            }
            return false;
        }
        void Read() {
            try {
                var b=new byte[65535];var addr=new byte[80];uint size;
                int last=Environment.TickCount;
                while(live && WinDivertRecv(handle,b,(uint)b.Length,out size,addr)) {
                    int tcp=(b[0]&15)*4;
                    if(tcp<20 || tcp+20>size)continue;
                    bool sent=(addr[10]&2)!=0;
                    int remote=sent?16:12;
                    ulong key=((ulong)BitConverter.ToUInt32(b,remote)<<32)|((ulong)U(b,tcp+(sent?0:2))<<16)|(uint)U(b,tcp+(sent?2:0));
                    int now=Environment.TickCount;
                    if(unchecked((uint)(now-last))>30000) {
                        foreach(var k in flows.Where(x=>unchecked((uint)(now-x.Value))>300000).Select(x=>x.Key).ToArray())flows.Remove(k);
                        last=now;
                    }
                    if(sent && (b[tcp+13]&2)!=0)flows.Remove(key);
                    if(!flows.ContainsKey(key) && (!sent || flows.Count>=8192 || !Matches(b,tcp+(b[tcp+12]>>4)*4,(int)size))) continue;
                    if(sent)Interlocked.Add(ref up,size);else Interlocked.Add(ref down,size);
                    if((b[tcp+13]&5)!=0)flows.Remove(key);else flows[key]=now;
                }
            } catch {} finally {live=false;}
        }
        public void Dispose(){live=false;var h=Interlocked.Exchange(ref handle,IntPtr.Zero);if(h!=IntPtr.Zero)WinDivertClose(h);}
    }
}


