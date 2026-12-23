using System;
using System.IO;
using System.Text;

namespace ULTRAKILL.Bloodlink.Networking
{
    public sealed class TramStateData
    {
        public string Scene, Path, Point, Start, End;
        public byte Index;
        public uint Revision;
        public float X,Y,Z,Qx,Qy,Qz,Qw=1,Speed,Zap,Distance;
        public bool Powered;
        public int SpeedStep;
    }

    public static class TramStateCodec
    {
        public static byte[] Encode(TramStateData s)
        {
            Validate(s);
            using(var m=new MemoryStream()) using(var w=new BinaryWriter(m,new UTF8Encoding(false,true)))
            {
                w.Write(s.Scene);w.Write(s.Path);w.Write(s.Index);w.Write(s.Revision);
                w.Write(s.X);w.Write(s.Y);w.Write(s.Z);w.Write(s.Qx);w.Write(s.Qy);w.Write(s.Qz);w.Write(s.Qw);
                w.Write(s.Powered);w.Write(s.Speed);w.Write(s.Zap);w.Write(s.SpeedStep);
                w.Write(s.Point??"");w.Write(s.Start??"");w.Write(s.End??"");w.Write(s.Distance);
                if(m.Length>16384)throw new InvalidDataException("Tram state too large.");
                return m.ToArray();
            }
        }
        public static TramStateData Decode(byte[] bytes)
        {
            if(bytes==null||bytes.Length<55||bytes.Length>16384)throw new InvalidDataException("Tram state size.");
            using(var m=new MemoryStream(bytes,false)) using(var r=new BinaryReader(m,new UTF8Encoding(false,true)))
            {
                var s=new TramStateData {Scene=r.ReadString(),Path=r.ReadString(),Index=r.ReadByte(),Revision=r.ReadUInt32(),
                    X=r.ReadSingle(),Y=r.ReadSingle(),Z=r.ReadSingle(),Qx=r.ReadSingle(),Qy=r.ReadSingle(),Qz=r.ReadSingle(),Qw=r.ReadSingle(),
                    Powered=r.ReadBoolean(),Speed=r.ReadSingle(),Zap=r.ReadSingle(),SpeedStep=r.ReadInt32(),
                    Point=r.ReadString(),Start=r.ReadString(),End=r.ReadString(),Distance=r.ReadSingle()};
                if(m.Position!=m.Length)throw new InvalidDataException("Trailing tram data.");
                Validate(s);return s;
            }
        }
        private static bool Finite(float n)=>!float.IsNaN(n)&&!float.IsInfinity(n);
        private static void Validate(TramStateData s)
        {
            if(s==null||s.Revision==0||string.IsNullOrWhiteSpace(s.Scene)||s.Scene.Length>128||string.IsNullOrWhiteSpace(s.Path)||s.Path.Length>3072||
                (s.Point??"").Length>3072||(s.Start??"").Length>3072||(s.End??"").Length>3072||
                !Finite(s.X)||!Finite(s.Y)||!Finite(s.Z)||Math.Abs(s.X)>100000||Math.Abs(s.Y)>100000||Math.Abs(s.Z)>100000||
                !Finite(s.Qx)||!Finite(s.Qy)||!Finite(s.Qz)||!Finite(s.Qw)||
                s.Qx*s.Qx+s.Qy*s.Qy+s.Qz*s.Qz+s.Qw*s.Qw<.25f||s.Qx*s.Qx+s.Qy*s.Qy+s.Qz*s.Qz+s.Qw*s.Qw>4f||
                !Finite(s.Speed)||Math.Abs(s.Speed)>10000||!Finite(s.Zap)||s.Zap<0||s.Zap>100||
                !Finite(s.Distance)||Math.Abs(s.Distance)>10000000||Math.Abs((long)s.SpeedStep)>65535)
                throw new InvalidDataException("Invalid tram state.");
        }
    }
}
