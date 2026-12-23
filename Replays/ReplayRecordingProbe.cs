using System;
using System.IO;
using System.IO.Compression;
using Newtonsoft.Json;
namespace ULTRAKILL.Bloodlink.Replays
{
    internal static class ReplayRecordingProbe
    {
        private static bool HasCompleteSample(BinaryReader file,int format)
        {
            int header=format>=6?9:8;
            if(file.BaseStream.Length-file.BaseStream.Position<header)return false;
            file.ReadSingle();if(format>=6)file.ReadBoolean();int size=file.ReadInt32();
            return size>=1&&size<=64*1024*1024&&size<=file.BaseStream.Length-file.BaseStream.Position;
        }
        internal static bool HasPlayers(string path,int format)
        {
            try
            {
                using(var file=new BinaryReader(File.Open(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite)))
                {
                    file.ReadSingle();if(format>=6)file.ReadBoolean();int size=file.ReadInt32();
                    if(size<1||size>64*1024*1024||size>file.BaseStream.Length-file.BaseStream.Position)return false;
                    var first=file.ReadBytes(size);
                    // Playback interpolates between samples: a recording stopped
                    // right after its first one cannot be opened, so do not list it.
                    if(!HasCompleteSample(file,format))return false;
                    using(var bytes=new MemoryStream(first))using(var gzip=new GZipStream(bytes,CompressionMode.Decompress))
                    {
                        if(format>=ReplayFormat.Binary)
                        {
                            // Binary layout: tag, timescale, clock, then the player count.
                            using(var binary=new BinaryReader(gzip))
                            { if(!ReplayFormat.IsBinaryTag(binary.ReadByte()))return false; binary.ReadSingle(); binary.ReadSingle(); return ReplayBinary.ReadVarUInt(binary)>0; }
                        }
                        using(var text=new StreamReader(gzip))using(var json=new JsonTextReader(text){MaxDepth=64})
                        {
                            while(json.Read())if(json.TokenType==JsonToken.PropertyName && (string)json.Value=="players")
                                return json.Read()&&json.TokenType==JsonToken.StartArray&&json.Read()&&json.TokenType==JsonToken.StartObject;
                        }
                    }
                }
            }
            catch(IOException){}catch(JsonException){}catch(ArgumentException){}catch(InvalidDataException){}
            return false;
        }
    }
}
