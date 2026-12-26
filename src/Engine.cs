using System;
using System.IO;
using System.IO.Pipes;
using System.Diagnostics;
using System.Linq;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Security.AccessControl;
using System.ComponentModel;
using Microsoft.Win32.SafeHandles;

namespace ZapretDesktop
{
    internal class Engine : IDisposable
    {
        Process child;
        IntPtr job;
        int active;
        Traffic traffic;
        void Measure(int code) {
            try {traffic=new Traffic(code,Uplink());} catch {traffic=null;}
        }
        [DllImport("kernel32.dll",SetLastError=true,CharSet=CharSet.Unicode)]
        static extern IntPtr CreateJobObject(IntPtr attrs,string name);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool AssignProcessToJobObject(IntPtr handle,IntPtr process);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool SetInformationJobObject(IntPtr handle,int kind,IntPtr data,int size);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);

        // x64 JOBOBJECT_EXTENDED_LIMIT_INFORMATION. Kill only children of this session on a crash.
        public Engine() {
            job=CreateJobObject(IntPtr.Zero,null);
            if(job==IntPtr.Zero) throw new Win32Exception();
            var data=Marshal.AllocHGlobal(144);
            try {
                Marshal.Copy(new byte[144],0,data,144);
                Marshal.WriteInt32(data,16,0x2000);
                if(!SetInformationJobObject(job,9,data,144)) throw new Win32Exception();
            } finally { Marshal.FreeHGlobal(data); }
        }
        public int Active {
            get {
                if(child!=null && child.HasExited) { child.Dispose(); child=null; active=0; }
                return active;
            }
        }
        static int Uplink() {
            // Bind interception to the Internet-facing NIC. Never process the same connection inside the VPN tunnel.
            var interfaces=NetworkInterface.GetAllNetworkInterfaces()
                .Where(n=> n.OperationalStatus==OperationalStatus.Up &&
                       (n.NetworkInterfaceType==NetworkInterfaceType.Ethernet || n.NetworkInterfaceType==NetworkInterfaceType.Wireless80211) &&
                       n.Supports(NetworkInterfaceComponent.IPv4) && n.GetIPProperties().GatewayAddresses.Any(g=>g.Address.AddressFamily==AddressFamily.InterNetwork))
                .OrderByDescending(n=>n.Name.Equals("Ethernet",StringComparison.OrdinalIgnoreCase));
            foreach(var net in interfaces) {
                int index=net.GetIPProperties().GetIPv4Properties().Index;
                if(index>0) return index;
            }
            throw new IOException("Не найдено активное подключение Ethernet или Wi-Fi с IPv4. Проверьте сеть.");
        }
        static string Args(int code) {
            return "--wf-iface="+Uplink()+" "+Profiles.FromCode(code);
        }
        Process Launch(string args,bool dry) {
            var si=new ProcessStartInfo(System.IO.Path.Combine(Profiles.Bin,"winws.exe"),(dry?"--dry-run ":"")+args);
            si.WorkingDirectory=Profiles.Bin;
            si.UseShellExecute=false; si.CreateNoWindow=true;
            // Do not pass environment hooks from the unelevated shell on to Cygwin.
            si.EnvironmentVariables.Remove("CYGWIN");
            si.EnvironmentVariables.Remove("LD_PRELOAD");
            si.EnvironmentVariables["PATH"]=Environment.SystemDirectory+";"+Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            var p=Process.Start(si);
            try {
                if(!p.HasExited && !AssignProcessToJobObject(job,p.Handle) && !p.HasExited) throw new Win32Exception();
                if(dry) {
                    if(!p.WaitForExit(5000)) throw new IOException("Проверка winws заняла больше 5 секунд.");
                    if(p.ExitCode!=0) throw new IOException("winws не принял правила. Код "+p.ExitCode+".");
                } else if(p.WaitForExit(1150)) throw new IOException("winws завершился. Код "+p.ExitCode+". Проверьте WinDivert.");
                return p;
            } catch {
                try { if(!p.HasExited) p.Kill(); } finally { p.Dispose(); }
                throw;
            }
        }
        public void CheckAll() {
            using(Profiles.Verify()) {
                for(int mask=1;mask<=31;mask++)
                    foreach(int alt in new[]{0,Profiles.Alternate(mask)}) {
                        int flags=alt==0?0:(((mask&4)!=0?1024:0)|((mask&2)!=0?16:0));
                        using(Launch(Args(Profiles.Encode(mask)|alt|flags),true)) {}
                    }
            }
        }
        void NoOtherEngine() {
            foreach(string name in new[]{"winws","winws2"}) {
                foreach(var p in Process.GetProcessesByName(name)) using(p) {
                    if(child==null || child.Id!=p.Id)
                        throw new InvalidOperationException("Уже работает другой "+name+" (PID "+p.Id+"). Закройте его перед запуском.");
                }
            }
        }
        public void Set(int code) {
            int old=Active;
            if(code==old) return;
            if(code==0) { Stop(); return; }
            string args=Args(code);
            using(Profiles.Verify()) {
                NoOtherEngine();
                // winws reserves the port filter even in dry-run. Release our old instance first.
                Stop();
                try {
                    NoOtherEngine();
                    using(Launch(args,true)) {}
                    child=Launch(args,false); active=code; Measure(code);
                } catch(Exception error) {
                    if(old==0) throw;
                    NoOtherEngine();
                    child=Launch(Args(old),false); active=old; Measure(old);
                    throw new IOException(error.Message+" Возвращён прежний профиль.");
                }
            }
        }
        void Stop() {
            if(traffic!=null){traffic.Dispose();traffic=null;}
            if(child==null) return;
            if(!child.HasExited) {
                child.Kill();
                if(!child.WaitForExit(4000)) throw new IOException("winws ещё не остановлен.");
            }
            child.Dispose(); child=null; active=0;
        }
        public void Dispose() {
            try { Stop(); } finally { if(job!=IntPtr.Zero) CloseHandle(job); job=IntPtr.Zero; }
        }

        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool GetNamedPipeServerProcessId(SafePipeHandle h,out uint pid);
        public static int Worker(string token) {
            Guid id;
            if(!Guid.TryParseExact(token,"N",out id) ||
               !new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator)) return 5;
            try {
                using(var pipe = new NamedPipeClientStream(".","ZapretUI-"+token,PipeDirection.InOut,PipeOptions.None,TokenImpersonationLevel.Identification)) {
                    pipe.Connect(5000);
                    uint pid;
                    if(!GetNamedPipeServerProcessId(pipe.SafePipeHandle,out pid)) return 6;
                    using(var parent=Process.GetProcessById((int)pid))
                        if(!string.Equals(parent.MainModule.FileName,Session.Exe,StringComparison.OrdinalIgnoreCase)) return 7;
                    using(var engine=new Engine())
                    using(var writer=new BinaryWriter(pipe)) {
                        // Fixed two-byte requests. No commands, filenames or process IDs from the client.
                        while(true) {
                            int code=pipe.ReadByte();
                            if(code<0) break;
                            int high=pipe.ReadByte(); if(high<0)break;
                            code|=high<<8; if(code==34)break;
                            string error="";
                            try {
                                if(code!=0 && code!=32) Profiles.Prepare();
                                if(code==33) engine.CheckAll();
                                else if(code!=32) engine.Set(code);
                            } catch(Exception ex) { error=ex.Message; }
                            writer.Write(engine.Active);
                            writer.Write(engine.traffic==null?-1L:engine.traffic.Down);
                            writer.Write(engine.traffic==null?-1L:engine.traffic.Up);
                            writer.Write(error); writer.Flush();
                        }
                    }
                }
                return 0;
            } catch { return 8; }
        }
    }

    internal sealed class Session : IDisposable
    {
        public static readonly string Exe=System.Reflection.Assembly.GetExecutingAssembly().Location;
        NamedPipeServerStream pipe;
        BinaryReader reader;
        Process worker;
        public int Active { get; private set; }
        public long Down=-1,Up=-1;
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool GetNamedPipeClientProcessId(SafePipeHandle h,out uint pid);
        void Connect() {

            string id=Guid.NewGuid().ToString("N");
            var sec=new PipeSecurity();
            sec.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User,PipeAccessRights.FullControl,AccessControlType.Allow));
            sec.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid,null),PipeAccessRights.ReadWrite,AccessControlType.Allow));
            pipe=new NamedPipeServerStream("ZapretUI-"+id,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous,512,512,sec);
            var wait=pipe.BeginWaitForConnection(null,null);
            var info=new ProcessStartInfo(Exe,"--worker "+id) { UseShellExecute=true,Verb="runas",WindowStyle=ProcessWindowStyle.Hidden,WorkingDirectory=Environment.SystemDirectory };
            worker=Process.Start(info);
            if(!wait.AsyncWaitHandle.WaitOne(9000)) throw new IOException("Нет ответа от помощника Zapret.");
            pipe.EndWaitForConnection(wait);
            uint pid;
            if(!GetNamedPipeClientProcessId(pipe.SafePipeHandle,out pid) || pid!=worker.Id) throw new IOException("Не удалось проверить помощника.");
            reader=new BinaryReader(pipe);
        }
        public void Request(int code) {
            string error;
            try {
                if(pipe==null && (code==0 || code==32)) return;
                if(pipe==null) Connect();
                pipe.WriteByte((byte)code); pipe.WriteByte((byte)(code>>8)); pipe.Flush();
                Active=reader.ReadInt32(); Down=reader.ReadInt64(); Up=reader.ReadInt64(); error=reader.ReadString();
            } catch {
                Dispose(); throw;
            }
            if(code==0 || (Active==0 && code!=33)) Dispose();
            if(error.Length>0) throw new IOException(error);
        }
        public void Dispose() {
            if(pipe!=null) {
                try { if(pipe.IsConnected) { pipe.WriteByte(34); pipe.WriteByte(0); pipe.Flush(); } } catch {}
                pipe.Dispose(); pipe=null; reader=null;
            }
            if(worker!=null) {
                try {worker.WaitForExit(2500);} catch {}
                worker.Dispose(); worker=null;
            }
            Active=0;
        }
    }
}


