using System;
using System.IO;
using System.Text;
namespace ULTRAKILL.Bloodlink.Replays
{
    [Serializable] internal sealed class ReplayHudStats
    {
        public float hardDamage,stamina,rail,styleMeter;
        public int styleRank=-1;
        public string weaponIcon,weaponGlow;
        // Format 11 (a teammate's arrives in the ReplayCamera message's own block):
        // the remaining native HUD widgets, so playback emulates them instead
        // of leaving the viewer's frozen values on screen.
        public bool extended,comboActive;
        public float punchStamina,freshness;
        public string fistIcon,styleInfo,freshnessText;
        public float fistR=1,fistG=1,fistB=1,fistA=1;
        internal const int MaxStyleInfoChars=512;
    }
    // Native HUD semantics shared by playback and the checks: the values the
    // stock widgets would display for a recorded state.
    internal static class ReplayHudRules
    {
        // RailcannonMeter: raicharge/4 while charging, full (1) above 4.
        internal static float RailFill(float charge)=>charge>4f?1f:Math.Max(0f,Math.Min(1f,charge/4f));
        internal static bool RailFull(float charge)=>charge>4f;
        // StaminaMeter text: stamina/100 with two decimals, en-US.
        internal static string StaminaText(float stamina)=>(stamina/100f).ToString("0.00",System.Globalization.CultureInfo.InvariantCulture);
        // HealthBar anti-hp text: "/" + (100 - hard damage) rounded.
        internal static string HardDamageText(float hard)=>"/"+(100f-hard).ToString("F0",System.Globalization.CultureInfo.InvariantCulture);
        // HudController fist fill: punchStamina / 2.
        internal static float FistFill(float punchStamina)=>Math.Max(0f,Math.Min(1f,punchStamina/2f));
        // Speedometer: 1 = total, 2 = horizontal, 3 = vertical (u/s).
        internal static string Speed(int type,float x,float y,float z,bool classic)
        {
            double value=type==2?Math.Sqrt(x*x+z*z):type==3?Math.Abs(y):Math.Sqrt(x*x+y*y+z*z);
            string unit=type==2?"hu":type==3?"vu":"u";
            return classic?value.ToString("0",System.Globalization.CultureInfo.InvariantCulture):"SPEED: "+value.ToString("0.00",System.Globalization.CultureInfo.InvariantCulture)+" "+unit+"/s";
        }
        internal static string ClampStyleInfo(string text)=>text==null?"":text.Length<=ReplayHudStats.MaxStyleInfoChars?text:text.Substring(0,ReplayHudStats.MaxStyleInfoChars);
    }
    internal static class ReplayHudCodec
    {
        internal static void Write(BinaryWriter writer,ReplayHudStats hud)
        {
            writer.Write(hud!=null);if(hud==null)return;
            writer.Write(hud.hardDamage);writer.Write(hud.stamina);writer.Write(hud.rail);writer.Write(hud.styleMeter);writer.Write(hud.styleRank);
            Name(writer,hud.weaponIcon);Name(writer,hud.weaponGlow);
        }
        // The rest of a teammate's HUD (arm, combo feed, weapon freshness): sent
        // when it changes and a few times a second, the receiver keeps the last.
        internal const int MaxExtraBytes=1+4+4+4+97+97+2+MaxStyleBytes,MaxStyleBytes=400;
        internal static void WriteExtra(BinaryWriter writer,ReplayHudStats hud)
        {
            bool present=hud!=null&&hud.extended;writer.Write(present);if(!present)return;
            writer.Write(hud.comboActive);writer.Write(hud.punchStamina);writer.Write(hud.freshness);
            writer.Write(Level(hud.fistR));writer.Write(Level(hud.fistG));writer.Write(Level(hud.fistB));writer.Write(Level(hud.fistA));
            Name(writer,hud.fistIcon);Name(writer,hud.freshnessText);
            string style=hud.styleInfo??"";var bytes=Encoding.UTF8.GetBytes(style);
            // Whole lines only: a line cut in two would show its colour tag.
            while(bytes.Length>MaxStyleBytes){int cut=style.LastIndexOf('\n');style=cut<0?"":style.Substring(0,cut);bytes=Encoding.UTF8.GetBytes(style);}
            writer.Write((ushort)bytes.Length);writer.Write(bytes);
        }
        internal static bool ReadExtra(BinaryReader reader,ReplayHudStats hud)
        {
            if(!reader.ReadBoolean())return false;
            if(hud==null)throw new InvalidDataException("HUD extension without a HUD.");
            hud.comboActive=reader.ReadBoolean();hud.punchStamina=Finite(reader.ReadSingle(),10f);hud.freshness=Finite(reader.ReadSingle(),100f);
            hud.fistR=reader.ReadByte()/255f;hud.fistG=reader.ReadByte()/255f;hud.fistB=reader.ReadByte()/255f;hud.fistA=reader.ReadByte()/255f;
            hud.fistIcon=Name(reader);hud.freshnessText=Name(reader);
            int size=reader.ReadUInt16();if(size>MaxStyleBytes)throw new InvalidDataException("Style feed too long.");
            var bytes=reader.ReadBytes(size);if(bytes.Length!=size)throw new EndOfStreamException();
            hud.styleInfo=new UTF8Encoding(false,true).GetString(bytes);hud.extended=true;return true;
        }
        internal static void KeepExtra(ReplayHudStats from,ReplayHudStats to)
        {
            if(from==null||to==null||!from.extended||to.extended)return;
            to.extended=true;to.comboActive=from.comboActive;to.punchStamina=from.punchStamina;to.freshness=from.freshness;to.fistIcon=from.fistIcon;to.styleInfo=from.styleInfo;to.freshnessText=from.freshnessText;
            to.fistR=from.fistR;to.fistG=from.fistG;to.fistB=from.fistB;to.fistA=from.fistA;
        }
        internal static bool ExtraChanged(ReplayHudStats a,ReplayHudStats b)=>a==null||b==null||a.extended!=b.extended||a.comboActive!=b.comboActive||a.fistIcon!=b.fistIcon||a.styleInfo!=b.styleInfo||a.freshnessText!=b.freshnessText||b.punchStamina<a.punchStamina-.3f;
        private static byte Level(float value)=>(byte)Math.Round(Math.Max(0f,Math.Min(1f,value))*255f);
        private static float Finite(float value,float maximum)
        {if(float.IsNaN(value)||value<0f||value>maximum)throw new InvalidDataException("Invalid HUD state.");return value;}
        private static void Name(BinaryWriter writer,string name)
        {var bytes=Encoding.UTF8.GetBytes(name??"");if(bytes.Length>96)bytes=Array.Empty<byte>();writer.Write((byte)bytes.Length);writer.Write(bytes);}
        private static string Name(BinaryReader reader)
        {int size=reader.ReadByte();if(size>96)throw new InvalidDataException("HUD sprite name too long.");var bytes=reader.ReadBytes(size);if(bytes.Length!=size)throw new EndOfStreamException();return new UTF8Encoding(false,true).GetString(bytes);}
        internal static ReplayHudStats Read(BinaryReader reader)
        {
            if(!reader.ReadBoolean())return null;
            var hud=new ReplayHudStats{hardDamage=reader.ReadSingle(),stamina=reader.ReadSingle(),rail=reader.ReadSingle(),styleMeter=reader.ReadSingle(),styleRank=reader.ReadInt32(),weaponIcon=Name(reader),weaponGlow=Name(reader)};
            foreach(float value in new[]{hud.hardDamage,hud.stamina,hud.rail,hud.styleMeter})if(float.IsNaN(value)||float.IsInfinity(value)||value<0||value>10000)throw new InvalidDataException("Invalid HUD state.");
            if(hud.styleRank< -1||hud.styleRank>32)throw new InvalidDataException("Invalid style rank.");return hud;
        }
    }
}
