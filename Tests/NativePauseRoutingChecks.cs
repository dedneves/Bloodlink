using System;
using ULTRAKILL.Bloodlink.UI;
internal static class NativePauseRoutingChecks
{
    internal static void Run()
    {
        // Normal gameplay Esc -> pause -> Esc -> resume stays in the native flow.
        if(!NativePauseRoutingPolicy.AllowNativeUpdate(false,false,-1,10)||!NativePauseRoutingPolicy.AllowNativeUpdate(false,false,-1,20))throw new Exception("Native double-Esc flow was intercepted");
        // Closing Bloodlink cannot reuse the same key to open native pause.
        if(NativePauseRoutingPolicy.AllowNativeUpdate(false,true,-1,30))throw new Exception("Panel did not own Escape");
        if(NativePauseRoutingPolicy.AllowNativeUpdate(false,false,30,30))throw new Exception("Closing Escape leaked to native pause");
        if(!NativePauseRoutingPolicy.AllowNativeUpdate(false,false,30,31))throw new Exception("Escape remained captured after closing");
        if(!NativePauseRoutingPolicy.AllowNativeUpdate(true,true,40,40))throw new Exception("Main menu native initialization blocked");
        if(NativePauseRoutingPolicy.CanResume(false,true,false,false,false))throw new Exception("Real pause would be released");
        if(NativePauseRoutingPolicy.CanResume(false,false,true,false,false))throw new Exception("Native freeze would be released");
        if(NativePauseRoutingPolicy.CanResume(false,false,false,false,true))throw new Exception("Loading would be released");
        if(NativePauseRoutingPolicy.CanResume(true,false,false,false,false))throw new Exception("Other Bloodlink UI would be released");
        if(!NativePauseRoutingPolicy.CanResume(false,false,false,false,false))throw new Exception("Normal native resume blocked");
        Console.WriteLine("PASS: native Esc/Esc routing, same-frame Escape consumption, next-frame release, native pause/freeze/loading protection.");
    }
}
