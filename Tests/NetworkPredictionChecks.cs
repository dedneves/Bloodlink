using System;
using System.Collections;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

internal static class NetworkPredictionChecks
{
    private static readonly string Game = Environment.GetEnvironmentVariable("BLOODLINK_GAME_DIR") ?? @"C:\Program Files (x86)\Steam\steamapps\common\ULTRAKILL";
    private static int checks;
    private static void Check(bool value,string why){checks++;if(!value)throw new Exception(why);}
    private static void Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (_,eventArgs) =>
        {
            string file=new AssemblyName(eventArgs.Name).Name+".dll";
            foreach(string folder in new[]{Path.Combine(Game,"ULTRAKILL_Data","Managed"),Path.Combine(Game,"BepInEx","core")})
            {var path=Path.Combine(folder,file);if(File.Exists(path))return Assembly.LoadFrom(path);}
            return null;
        };
        Run(args[0]);
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run(string dll)
    {
        var assembly=Assembly.LoadFrom(Path.GetFullPath(dll));
        var type=assembly.GetType("ULTRAKILL.Bloodlink.Networking.NetworkService",true);
        Check(assembly.GetType("ULTRAKILL.Bloodlink.Networking.LoopbackTransport") == null &&
            type.GetMethod("StartLocalTest") == null, "the public build excludes the local test transport and entry point");
        var service=Activator.CreateInstance(type);
        var record=type.GetMethod("RecordLocalPrediction",BindingFlags.NonPublic|BindingFlags.Instance);
        var correct=type.GetMethod("RecordAppliedPositionCorrection");
        var vector=record.GetParameters()[1].ParameterType;
        object V(float x,float y,float z)=>Activator.CreateInstance(vector,new object[]{x,y,z});
        var predictions=(IDictionary)type.GetField("predictedLocalPositionsByTick",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(service);
        var scratch=type.GetField("correctionPredictionTicks",BindingFlags.NonPublic|BindingFlags.Instance);
        var originalScratch=scratch.GetValue(service);
        for(uint tick=1;tick<=1000;tick++)record.Invoke(service,new object[]{tick,V(tick,0,0)});
        Check(predictions.Count<=180&&predictions.Contains(1000u),"actual production prediction history remains bounded and retains newest tick");
        correct.Invoke(service,new[]{V(1,2,3)});
        var position=predictions[1000u];
        Check((float)vector.GetField("x").GetValue(position)==1001,"correction updates latest prediction without modifying dictionary keys while enumerating");
        Check((float)vector.GetField("y").GetValue(position)==2,"complete correction vector preserved");
        correct.Invoke(service,new[]{V(1,2,3)});
        Check(ReferenceEquals(originalScratch,scratch.GetValue(service)),"production correction reuses its scratch storage");
        Check(((ICollection)scratch.GetValue(service)).Count==0,"scratch does not retain prediction keys after use");
        correct.Invoke(service,new[]{V(float.NaN,0,0)});
        position=predictions[1000u];
        Check((float)vector.GetField("x").GetValue(position)==1002,"nonfinite correction still rejected");
        Parallel.For(0,100,i=>correct.Invoke(service,new[]{V(1,0,0)}));
        position=predictions[1000u];
        Check((float)vector.GetField("x").GetValue(position)==1102,"production prediction lock protects reused buffers during concurrent corrections");
        Check(!(bool)type.GetProperty("IsRunning").GetValue(service),"transport never started");
        var peerType=assembly.GetType("ULTRAKILL.Bloodlink.Networking.SteamTransport+Peer",true);
        var peer=Activator.CreateInstance(peerType,true);int statusReads=0;
        peerType.GetField("readPing",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(peer,
            new Func<int>(()=>{statusReads++;return 77;}));
        var ping=peerType.GetMethod("Ping",BindingFlags.NonPublic|BindingFlags.Instance);
        for(int i=0;i<1000;i++)
            Check((int)ping.Invoke(peer,new object[]{i/1000d})==77,"built Steam peer returns the sampled RTT");
        Check(statusReads<=11,"built Steam peer reuses its provider across repeated combat queries");
        Console.WriteLine("PASS: "+checks+" checks against the built NetworkService prediction methods. Unity engine and Steam transport not started.");
    }

}
