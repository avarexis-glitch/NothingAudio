// SPDX-License-Identifier: AGPL-3.0-only
// Windows implementation, 2026-12-27. Protocol reference and credits in README.md.
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Diagnostics;
using Microsoft.Win32;

namespace NothingAudio {
    sealed class Endpoint : EndPoint {
        public string Name, Address;
        public bool Phones { get {return Name=="Nothing Headphone (1)";} }
        public override string ToString(){return Name;}
        public static readonly Guid Service=new Guid("aeac4a03-dff5-498f-843a-34487cf133eb");
        public override AddressFamily AddressFamily {get{return (AddressFamily)32;}}
        // Packed Windows SOCKADDR_BTH. Service lookup chooses the RFCOMM channel.
        public override SocketAddress Serialize(){
            var sa=new SocketAddress(AddressFamily,30);
            byte[] addr=BitConverter.GetBytes(Convert.ToUInt64(Address,16)),svc=Service.ToByteArray();
            for(int i=0;i<8;i++)sa[2+i]=addr[i];
            for(int i=0;i<16;i++)sa[10+i]=svc[i];
            return sa;
        }
        public override EndPoint Create(SocketAddress sa){
            var address=new byte[8];
            for(int i=0;i<8;i++)address[i]=sa[2+i];
            return new Endpoint{Name=Name,Address=BitConverter.ToUInt64(address,0).ToString("X12")};
        }
        // Only paired devices that advertise the Nothing control service.
        public static List<Endpoint> Find(){
            var found=new List<Endpoint>();
            using(var paired=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\BTHPORT\Parameters\Devices"))
            using(var services=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\BTHENUM")){
                if(paired==null || services==null) return found;
                var ids=new List<string>();
                foreach(string key in services.GetSubKeyNames().Where(s=>s.StartsWith(Service.ToString("B"),StringComparison.OrdinalIgnoreCase))){
                    using(var svc=services.OpenSubKey(key)){if(svc!=null)ids.AddRange(svc.GetSubKeyNames());}
                }
                foreach(string id in paired.GetSubKeyNames()){
                    if(!Regex.IsMatch(id,"^[0-9A-Fa-f]{12}$")||!ids.Any(s=>s.IndexOf(id,StringComparison.OrdinalIgnoreCase)>=0))continue;
                    using(var device=paired.OpenSubKey(id)){
                        if(device==null)continue;
                        var raw=device.GetValue("Name") as byte[];
                        if(raw==null)continue;
                        string name=Encoding.UTF8.GetString(raw).TrimEnd('\0').Trim();
                        if(name=="Nothing Headphone (1)" || name=="Nothing Ear")found.Add(new Endpoint{Name=name,Address=id});
                    }
                }
            }
            return found.OrderByDescending(e=>e.Phones).ToList();
        }
    }
    sealed class Packet {
        public int Code, Id;
        public byte[] Data;
        public static int Check(byte[] arr,int count){
            int sum=65535;
            for(int j=0;j<count;j++){
                sum^=arr[j];
                for(int bit=0;bit<8;bit++)sum=(sum>>1)^((sum&1)==0?0:0xa001);
            }
            return sum;
        }
        public static byte[] Encode(int code,int id,params byte[] data){
            var b=new byte[data.Length+10];
            b[0]=85;b[1]=96;b[2]=1;b[3]=(byte)code;b[4]=(byte)(code>>8);
            b[5]=(byte)data.Length;b[6]=(byte)(data.Length>>8);b[7]=(byte)id;
            data.CopyTo(b,8);
            int crc=Check(b,b.Length-2);
            b[b.Length-2]=(byte)crc;b[b.Length-1]=(byte)(crc>>8);
            return b;
        }
        public static Packet Next(List<byte> buf){
            while(buf.Count>=8){
                int n=buf[5]+256*buf[6];
                if(buf[0]!=85 || n>4096){buf.RemoveAt(0);continue;}
                bool check=(buf[1]&32)!=0;
                int size=8+n+(check?2:0);
                if(buf.Count<size)break;
                if(check && Check(buf.ToArray(),size)!=0){buf.RemoveAt(0);continue;}
                var p=new Packet{Code=buf[3]+256*buf[4],Id=buf[7],Data=buf.GetRange(8,n).ToArray()};
                buf.RemoveRange(0,size);
                return p;
            }
            return null;
        }
        public static string Battery(byte[] b,bool phones){
            var parts=new List<string>();
            if(b.Length==0 || b.Length<1+2*b[0])return "";
            for(int i=1;i<1+2*b[0];i+=2){
                int key=b[i],v=b[i+1],pct=v&127;
                if(pct>100 || (phones?key!=6:key<2||key>4))continue;
                parts.Add((key==6?"":key==2?"L  ":key==3?"R  ":"Case  ")+pct+"%"+(v>=128?" +":""));
            }
            return string.Join("    ",parts);
        }
    }

    // Only the worker thread touches the Bluetooth socket. Acknowledgements serialize writes.
    sealed class Link : IDisposable {
        readonly Socket port; readonly Endpoint target;
        readonly List<byte> buffer=new List<byte>();
        readonly byte[] chunk=new byte[2048];
        readonly Action<int,byte[]> post;
        int id;
        public Link(Endpoint device,Action<int,byte[]> receive){
            post=receive;
            target=device;port=new Socket(device.AddressFamily,SocketType.Stream,(ProtocolType)3);
        }
        public void Open(){port.Connect(target);}
        public void Dispose(){port.Dispose();}
        Packet Receive(){
            Packet packet=Packet.Next(buffer);
            if(packet==null){
                int count;
                if(!port.Poll(95000,SelectMode.SelectRead))return null; count=port.Receive(chunk);
                if(count<=0)throw new IOException("Bluetooth disconnected.");
                buffer.AddRange(chunk.Take(count));
                packet=Packet.Next(buffer);
            }
            if(packet!=null && packet.Data.Length>0)post(packet.Code|0x8000,packet.Data);
            return packet;
        }
        public void Listen(){Receive();}
        public byte[] Ask(int command,params byte[] payload){
            id=id%255+1;
            byte[] b=Packet.Encode(command,id,payload);
            for(int pos=0;pos<b.Length;){int sent=port.Send(b,pos,b.Length-pos,SocketFlags.None);if(sent<=0)throw new IOException("Bluetooth disconnected.");pos+=sent;}
            bool setting=(command&0xff00)==0xf000;
            var t=Stopwatch.StartNew();
            while(t.ElapsedMilliseconds<(setting?2000:command==0xc007?1850:700)){
                var p=Receive();
                if(p!=null && (p.Code|0x8000)==command && (!setting||p.Id==id))return p.Data;
            }
            return null;
        }
        public void Set(int cmd,params byte[] data){
            if(Ask(cmd,data)==null)throw new TimeoutException("No acknowledgement. Check the device and refresh.");
        }
        public void Identify(bool phones){
            var b=Ask(0xc007)??Ask(0xc007);
            if(b==null || Packet.Battery(b,phones)=="")throw new IOException("No battery reply. Connect in Windows, close other controllers and retry.");
        }
        public void ReadAll(bool phones){
            foreach(int code in new[]{0xc042,0xc01e,0xc01f,0xc04c,0xc04e,0xc00e,0xc041,0xc027,0xc029,phones?0xc05a:0xc022}){
                Ask(code);Thread.Sleep(65);
            }
            if(phones){Ask(0xc04f);Ask(0xc018);}
            Ask(0xc044);Ask(0xc04d,255);
        }
    }

    static class Equalizer {
        public static int Count(byte[] source,bool advanced){
            int start=advanced?6:5;
            if(source==null || source.Length<start)return 0;
            int n=source[start-5];
            if(n<1||n>8||(!advanced && n!=3)||source.Length<start+n*13)return 0;
            for(int i=0;i<n;i++){
                int k=start+13*i;
                float gain=BitConverter.ToSingle(source,k+1),freq=BitConverter.ToSingle(source,k+5),q=BitConverter.ToSingle(source,k+9);
                if(!(gain>=-6.01&&gain<=6.01&&freq>=20&&freq<=20000&&q>0&&q<100))return 0;
            }
            return n;
        }
        // Preserve the headset's filter type, frequency and Q. Change only requested gains.
        public static byte[] Edit(byte[] source,bool advanced,float[] gains){
            int n=Count(source,advanced);
            if(n==0||n!=gains.Length||gains.Any(g=>!(g>=-6&&g<=6)))throw new ArgumentException("Invalid EQ data.");
            int start=advanced?6:5;
            var result=new byte[start+n*(advanced?13:16)];
            Array.Copy(source,result,start+13*n);
            if(advanced)result[0]=0;
            BitConverter.GetBytes(-Math.Max(0f,gains.Max())).CopyTo(result,start-4);
            for(int i=0;i<n;i++)BitConverter.GetBytes(gains[i]).CopyTo(result,start+13*i+1);
            return result;
        }
    }
}

