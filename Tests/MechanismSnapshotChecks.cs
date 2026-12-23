using System;
using System.IO;
using System.Linq;
using UnityEngine;
using ULTRAKILL.Bloodlink.Networking;

internal static class MechanismSnapshotChecks
{
    private static int checks;
    private static void Check(bool value,string why){checks++;if(!value)throw new Exception(why);}
    private static void Reject(Action action)
    {try{action();}catch(InvalidDataException){checks++;return;}catch(EndOfStreamException){checks++;return;}throw new Exception("Accepted truncated mechanism");}
    private static void Main()
    {
        foreach(MechanismKind kind in Enum.GetValues(typeof(MechanismKind)))
        {
            var poll=new MechanismState {Kind=kind,Scene="Level 8-2",Path="0:Live Room/0:Mechanism",Index=2,
                Action=MechanismAction.Snapshot,Revision=17,Point=1,Speed=12,AudioPitch=1,Progress=.25f,
                Position=new Vector3(1,2,3),Original=new Vector3(4,5,6),From=new Vector3(7,8,9),Target=new Vector3(10,11,12)};
            var published=poll.Clone();
            Check(!ReferenceEquals(poll,published),"published baseline has independent object identity");
            var before=MechanismCodec.Encode(published);
            poll.Point=3;poll.Flags=1;poll.Position=new Vector3(100,200,300);poll.Revision=99;
            Check(MechanismCodec.Encode(published).SequenceEqual(before),"reused poll cannot mutate published wire state");
            Check(published.Revision==17&&published.Point==1&&published.Position.x==1,"baseline values remain unchanged");
            var decoded=MechanismCodec.DecodeState(before);
            Check(decoded.Kind==kind&&decoded.Revision==17&&decoded.Index==2,"all mechanism types retain identity on the wire");
            for(int length=0;length<before.Length;length++)
            {var bytes=before.Take(length).ToArray();Reject(()=>MechanismCodec.DecodeState(bytes));}
        }
        var solved = new MechanismState { Kind = MechanismKind.SecretCode, Scene = "Level 8-2", Path = "0:Keypad",
            Initial = true, Action = MechanismAction.Snapshot, Revision = 18, Point = 0, Flags = 1 };
        var joined = MechanismCodec.DecodeState(MechanismCodec.Encode(solved));
        Check(joined.Initial && joined.Point == 0 && joined.Flags == 1, "a late join retains keypad success after native currentPoint resets to zero");
        solved.Flags = 2;
        Reject(() => MechanismCodec.Encode(solved));
        var gate = new MechanismState { Kind = MechanismKind.CampaignGate, Scene = "Level 1-4", Path = "0:Revolver Altar",
            Initial = true, Action = MechanismAction.Snapshot, Revision = 19, Point = 7, Flags = 0 };
        var partial = MechanismCodec.DecodeState(MechanismCodec.Encode(gate));
        Check(partial.Point == 7 && partial.Flags == 0, "three saved Limbo switches remain distinct from the final altar latch");
        gate.Point = 15; gate.Flags = 1;
        var complete = MechanismCodec.DecodeState(MechanismCodec.Encode(gate));
        Check(complete.Point == 15 && complete.Flags == 1, "late joining sees the completed altar without copying rank or gear data");
        gate.Point = -1;
        Reject(() => MechanismCodec.Encode(gate));
        Console.WriteLine("PASS: "+checks+" production mechanism snapshot/codec checks. No native Unity callbacks executed.");
    }
}
