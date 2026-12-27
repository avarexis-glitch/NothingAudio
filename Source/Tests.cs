#if TEST
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
namespace NothingAudio {
 static class Tests {
    static void Check(bool ok){if(!ok)throw new Exception("Test failed.");}
    public static byte[] Bands(){
        var b=new byte[110];b[0]=255;b[1]=8;
        int i=0;
        foreach(float hz in new float[]{55,110,220,440,1320,3300,6600,13200}){
            int k=6+i++*13;b[k]=1;
            BitConverter.GetBytes((float)(i%5-2)).CopyTo(b,k+1);
            BitConverter.GetBytes(hz).CopyTo(b,k+5);
            BitConverter.GetBytes(1f).CopyTo(b,k+9);
        }
        return b;
    }
    public static void Run(){
        Check(Packet.Check(Encoding.ASCII.GetBytes("123456789"),9)==0x4b37);
        var b=Packet.Encode(0x4007,12,1,6,80);
        var stream=new List<byte>{0,0x55,0,0,0,0,0xff,0xff,0};
        var damaged=(byte[])b.Clone();damaged[9]^=1;stream.AddRange(damaged);
        stream.AddRange(b.Take(9));Check(Packet.Next(stream)==null);
        stream.AddRange(b.Skip(9));stream.AddRange(b);
        var p=Packet.Next(stream);
        Check(p.Code==0x4007&&p.Id==12&&Packet.Battery(p.Data,true)=="80%");
        Check(Packet.Next(stream)!=null&&stream.Count==0);
        Check(Packet.Battery(new byte[]{3,2,44,3,28,4,228},false)=="L  44%    R  28%    Case  100% +");
        Check(Packet.Battery(new byte[]{1,6,50},false)=="");
        var data=Bands();Check(Equalizer.Count(data,true)==8);
        var updated=Equalizer.Edit(data,true,new float[]{-3,-2,-1,0,1,2,3,4});
        Check(BitConverter.ToSingle(updated,2)==-4 && BitConverter.ToSingle(updated,7)==-3 && BitConverter.ToSingle(updated,11)==55);
        Check(Equalizer.Count(data.Take(85).ToArray(),true)==0);
        var small=data.Skip(1).Take(44).ToArray();small[0]=3;
        Check(Equalizer.Edit(small,false,new float[]{0,0,0}).Length==53);
        Console.WriteLine("Passed framing, checksum, corrupt data, battery and EQ tests.");
    }
 }
}
#endif
