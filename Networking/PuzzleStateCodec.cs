using System;
using System.IO;
using System.Text;

namespace ULTRAKILL.Bloodlink.Networking
{
    public sealed class PuzzleStateData
    {
        public string Scene,Path,Panel;
        public byte Index,Action,Flags;
        public uint Revision;
        public string[] Panels=Array.Empty<string>();
        public byte[] Colors=Array.Empty<byte>();
    }
    public static class PuzzleStateCodec
    {
        public static byte[] Encode(PuzzleStateData s)
        {
            Validate(s);
            using(var m=new MemoryStream())using(var w=new BinaryWriter(m,new UTF8Encoding(false,true)))
            {
                w.Write(s.Scene);w.Write(s.Path);w.Write(s.Index);w.Write(s.Revision);w.Write(s.Action);w.Write(s.Flags);w.Write(s.Panel??"");
                w.Write((ushort)s.Panels.Length);for(int i=0;i<s.Panels.Length;i++){w.Write(s.Panels[i]);w.Write(s.Colors[i]);}
                if(m.Length>65536)throw new InvalidDataException("Puzzle payload too large.");return m.ToArray();
            }
        }
        public static PuzzleStateData Decode(byte[] bytes)
        {
            if(bytes==null||bytes.Length<12||bytes.Length>65536)throw new InvalidDataException("Puzzle payload size.");
            using(var m=new MemoryStream(bytes,false))using(var r=new BinaryReader(m,new UTF8Encoding(false,true)))
            {
                var s=new PuzzleStateData{Scene=r.ReadString(),Path=r.ReadString(),Index=r.ReadByte(),Revision=r.ReadUInt32(),Action=r.ReadByte(),Flags=r.ReadByte(),Panel=r.ReadString()};
                int n=r.ReadUInt16();if(n>512)throw new InvalidDataException("Too many puzzle panels.");
                s.Panels=new string[n];s.Colors=new byte[n];for(int i=0;i<n;i++){s.Panels[i]=r.ReadString();s.Colors[i]=r.ReadByte();}
                if(m.Position!=m.Length)throw new InvalidDataException("Trailing puzzle data.");Validate(s);return s;
            }
        }
        private static void Validate(PuzzleStateData s)
        {
            if(s==null||s.Revision==0||string.IsNullOrWhiteSpace(s.Scene)||s.Scene.Length>128||string.IsNullOrWhiteSpace(s.Path)||s.Path.Length>3072||
                (s.Panel??"").Length>3072||s.Action>3||s.Flags>7||s.Panels==null||s.Colors==null||s.Panels.Length>512||s.Panels.Length!=s.Colors.Length||
                s.Action>0&&s.Panels.Length!=0||s.Action>0&&s.Flags!=0||s.Action>0&&s.Action<3&&string.IsNullOrEmpty(s.Panel))
                throw new InvalidDataException("Invalid puzzle state.");
            for(int i=0;i<s.Panels.Length;i++)if(string.IsNullOrWhiteSpace(s.Panels[i])||s.Panels[i].Length>3072||s.Colors[i]>16)throw new InvalidDataException("Invalid puzzle panel.");
        }
    }
}
