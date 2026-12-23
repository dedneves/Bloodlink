using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using ULTRAKILL.Bloodlink.Networking;

internal static class PerformanceChecks
{
    private static int checks;
    private static void Check(bool value,string why){checks++;if(!value)throw new Exception(why);}
    private static int Reference95(Queue<int> samples)
    {
        if(samples.Count==0)return 0;
        var sorted=new List<int>(samples);sorted.Sort();
        return sorted[(int)Math.Ceiling(sorted.Count*.95d)-1];
    }
    // Reference: the original SceneObjectIdentity.HashStableIdentity.
    private static uint ReferenceIdentity(string scene,string path,byte index)
    {
        if(string.IsNullOrEmpty(scene)||string.IsNullOrEmpty(path))return 0;
        var bytes=System.Text.Encoding.UTF8.GetBytes(scene+"/"+path+"#"+index);
        unchecked{uint hash=2166136261;foreach(var value in bytes){hash^=value;hash*=16777619;}return hash==0?1u:hash;}
    }
    private static void SceneScanAndIdentityChecks()
    {
        var gate=new ULTRAKILL.Bloodlink.Core.SceneScanGate();
        Check(gate.TryAcquire(10),"first periodic scan of a frame runs");
        Check(!gate.TryAcquire(10)&&gate.Deferred==1,"second periodic scan in the same frame is deferred");
        Check(gate.TryAcquire(11),"deferred scan runs on the next frame");
        gate.Note(12);Check(gate.UsedIn(12)&&!gate.TryAcquire(12),"an on-demand scan uses the frame for periodic callers");
        gate.Note(12);Check(gate.ScansIn(12)==2&&gate.ScansIn(13)==0,"on-demand scans are counted, never refused");
        Check(gate.TakeDeferred()==2&&gate.Deferred==0,"deferred counter is reported and cleared");
        // Ten periodic discoveries due on the same frame are spread one per frame.
        var due=new List<int>{0,1,2,3,4,5,6,7,8,9};int frame=100,maxPerFrame=0;
        while(due.Count>0){int ran=0;for(int i=due.Count-1;i>=0;i--)if(gate.TryAcquire(frame)){due.RemoveAt(i);ran++;}maxPerFrame=Math.Max(maxPerFrame,ran);frame++;}
        Check(maxPerFrame==1&&frame==110,"aligned discovery timers no longer stack native scans in one frame");
        gate.Reset();Check(gate.TryAcquire(100)&&gate.Deferred==0,"reset clears frame ownership");

        var random=new Random(7);
        string[] samples={"Level 8-1","Level 0-1/Room","Nível ação","ÉÇ~ü","日本/パス","emoji 😀 path","lone \uD800 high","lone \uDC00 low","end high \uD83D"};
        foreach(var scene in samples)foreach(var path in samples)
            foreach(byte index in new byte[]{0,1,9,10,99,100,255})
                Check(ULTRAKILL.Bloodlink.Networking.StableIdentityHash.Compute(scene,path,index)==ReferenceIdentity(scene,path,index),"identity hash matches UTF-8 reference #"+index);
        for(int n=0;n<2000;n++)
        {
            var chars=new char[random.Next(1,64)];
            for(int c=0;c<chars.Length;c++)chars[c]=(char)(random.Next(4)==0?random.Next(0xD7F0,0xE010):random.Next(1,0x3000));
            var path=new string(chars);byte index=(byte)random.Next(256);
            Check(ULTRAKILL.Bloodlink.Networking.StableIdentityHash.Compute("Level 8-2",path,index)==ReferenceIdentity("Level 8-2",path,index),"randomized identity hash parity");
        }
        Check(ULTRAKILL.Bloodlink.Networking.StableIdentityHash.Compute("","x",0)==0&&ULTRAKILL.Bloodlink.Networking.StableIdentityHash.Compute("s",null,0)==0,"empty identity stays zero");
        long before=GC.GetAllocatedBytesForCurrentThread();uint sink=0;
        for(int n=0;n<1000;n++)sink^=ULTRAKILL.Bloodlink.Networking.StableIdentityHash.Compute("Level 8-1","Sector 3/Arena[2]/Enemies/Mindflayer (1)[0]",(byte)n);
        Check(GC.GetAllocatedBytesForCurrentThread()-before==0&&sink!=12345,"identity hash allocates nothing");
    }
    private static void Main(string[] args)
    {
        foreach(int capacity in new[]{1,5,32,128})
        {
            var window=new LatencyWindow(capacity);var reference=new Queue<int>();
            Check(window.Percentile95==0,"empty percentile");
            for(int i=0;i<1000;i++)
            {
                int value=(i*73)%701;
                if(reference.Count>=capacity)reference.Dequeue();reference.Enqueue(value);window.Add(value);
                Check(window.Percentile95==Reference95(reference),"nearest-rank results preserved during rollover");
                Check(window.Percentile95==Reference95(reference),"cached read preserves result");
            }
            window.Add(-1);Check(window.Count==capacity,"negative samples remain ignored");
            window.Clear();Check(window.Percentile95==0&&window.Count==0,"reset discards cached percentile");
        }
        var cache=new TimedLatencyCache();int nativeReads=0,current=40;
        Func<int> read=()=>{nativeReads++;return current;};
        Check(cache.Read(0,read)==40&&nativeReads==1,"first request reads source");current=90;
        Check(cache.Read(.05,read)==40&&nativeReads==1,"reuse within100ms");
        Check(cache.Read(.101,read)==90&&nativeReads==2,"refresh after interval");
        current=-1;Check(cache.Read(.202,read)==0,"negative ping normalization preserved");
        current=17;Check(cache.Read(0,read)==17,"clock reset does not strand an old sample");
        int beforeInvalid=nativeReads;Check(cache.Read(double.NaN,read)==17&&nativeReads==beforeInvalid,"invalid clock retains known value");

        cache=new TimedLatencyCache();nativeReads=0;current=40;
        const int requestsPerFrame=200,frames=240;
        for(int frame=0;frame<frames;frame++)
            for(int request=0;request<requestsPerFrame;request++)cache.Read(frame/240d,read);
        Check(nativeReads<=11,"native query count bounded independently of enemy/frame count");

        const int iterations=5000;
        var benchWindow=new LatencyWindow(128);var baseline=new Queue<int>(128);
        for(int i=127;i>=0;i--){benchWindow.Add(i);baseline.Enqueue(i);}
        Reference95(baseline);_ = benchWindow.Percentile95;
        long start=GC.GetAllocatedBytesForCurrentThread();long stamp=Stopwatch.GetTimestamp();long sum=0;
        for(int i=0;i<iterations;i++)sum+=Reference95(baseline);
        long baselineTicks=Stopwatch.GetTimestamp()-stamp;
        long baselineAllocated=GC.GetAllocatedBytesForCurrentThread()-start;
        long expected=sum;sum=0;start=GC.GetAllocatedBytesForCurrentThread();stamp=Stopwatch.GetTimestamp();
        for(int i=0;i<iterations;i++)sum+=benchWindow.Percentile95;
        long optimizedTicks=Stopwatch.GetTimestamp()-stamp;
        long optimizedAllocated=GC.GetAllocatedBytesForCurrentThread()-start;
        Check(sum==expected,"benchmark values match original algorithm");
        Check(optimizedAllocated==0,"warm cached percentile reads allocate no managed bytes");
        SceneScanAndIdentityChecks();
        var report=new {checks,scope="Isolated .NET8 production cache test, not a Unity/Steam/FPS benchmark",
            simulatedRequests=requestsPerFrame*frames,sourceReads=nativeReads,iterations,
            originalAllocatedBytes=baselineAllocated,optimizedAllocatedBytes=optimizedAllocated,
            originalMilliseconds=baselineTicks*1000d/Stopwatch.Frequency,
            optimizedMilliseconds=optimizedTicks*1000d/Stopwatch.Frequency};
        if(args.Length==1)File.WriteAllText(args[0],JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true}));
        Console.WriteLine(JsonSerializer.Serialize(report));
        Console.WriteLine("PASS: "+checks+" production latency/cache checks. Game and Steam were not launched.");
    }
}
