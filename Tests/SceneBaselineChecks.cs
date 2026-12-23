using System;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;
internal static class SceneBaselineChecks
{
    static int Main()
    {
        var valid=new SceneObjectState{Sequence=1,Revision=2,OwnerId=1,Scene="Level 4-4",Path="room/door",Operation=SceneObjectOperation.SetActive,Rotation=new Quaternion(0,0,0,1),Active=true};
        if(!SceneObjectStateCodec.TryEncode(valid,out var bytes)||SceneObjectStateCodec.Decode(bytes).Sequence!=1)throw new Exception("Valid baseline failed");
        valid.Sequence=0;
        if(SceneObjectStateCodec.TryEncode(valid,out _))throw new Exception("Zero sequence accepted");
        valid.Sequence=2;
        var invalid=new SceneObjectState{Sequence=3,Scene="Level 8-1",Path="invalid",Operation=SceneObjectOperation.SetActive};
        int delivered=0;
        foreach(var state in new[]{invalid,valid})if(SceneObjectStateCodec.TryEncode(state,out var payload)){SceneObjectStateCodec.Decode(payload);delivered++;}
        if(delivered!=1)throw new Exception("Invalid entry poisoned the remaining baseline");
        Console.WriteLine("PASS: 3 production scene baseline codec checks. Unity engine not started.");return 0;
    }
}
