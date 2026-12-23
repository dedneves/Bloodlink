using System;
using System.IO;
using System.Linq;
using ULTRAKILL.Bloodlink.Combat;
using ULTRAKILL.Bloodlink.Enemies;
using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Levels;
using ULTRAKILL.Bloodlink.Networking;
using ULTRAKILL.Bloodlink.Players;

internal static class SyncRegressionChecks
{
    private static int checks;
    private static void Check(bool value,string message){checks++;if(!value)throw new Exception(message);}
    private static void Reject(Action action,string message)
    {try{action();}catch(InvalidDataException){checks++;return;}catch(EndOfStreamException){checks++;return;}throw new Exception("Accepted invalid data: "+message);}
    private static TramStateData Tram()=>new TramStateData{Scene="Level 7-2",Path="Live Room/Tram[1]",Index=2,Revision=71,X=123,Y=-40,Z=600,
        Qy=.70710677f,Qw=.70710677f,Speed=-37.5f,Zap=2.25f,Powered=true,SpeedStep=-3,Point="Track/A",Start="Track/A",End="Track/B",Distance=213.75f};
    // 4-4: the last Malicious Face raises the exit from its onDeath event.
    private static void LevelEnding()
    {
        Check(!EnemyDeathPolicy.IsRepeat(true,false,false)&&!EnemyDeathPolicy.IsRepeat(true,false,true),"a first death always runs");
        Check(EnemyDeathPolicy.IsRepeat(true,true,false),"a second ProcessDeath of an ordinary enemy is refused");
        Check(!EnemyDeathPolicy.IsRepeat(true,true,true),"the Malicious Face marks itself dead before its only ProcessDeath");
        Check(!EnemyDeathPolicy.IsRepeat(false,true,false)&&!EnemyDeathPolicy.IsRepeat(false,true,true),"without a session the mod refuses no death");
        FaceRooms();
        Check(DoorClosePolicy.MayWait(true,false,false),"an ordinary door waits for the players standing in it");
        Check(!DoorClosePolicy.MayWait(true,true,false),"a forced close does not wait");
        Check(!DoorClosePolicy.MayWait(true,false,true),"a door the level leaves open is closed by an event and does not wait");
        Check(!DoorClosePolicy.MayWait(false,false,false)&&!DoorClosePolicy.MayWait(false,true,true),"opening never waits");
    }
    // GitHub issue 4: rooms whose doors wait for a Malicious Face, as the level
    // files link them. Each branch ends in one mark on the wave that unlocks.
    private static void FaceRooms()
    {
        // 1-3, second arena: one mark from wave 1A and two from waves of one face.
        Check(Unlocks(3,new[]{1,1},1),"1-3 opens after both faces");
        // 2-3, sewers: four branches, one of them a single face.
        Check(Unlocks(4,new[]{1},3),"2-3 opens after its face");
        Check(!Unlocks(4,new[]{1},2),"but not while another branch is still fighting");
    }
    private static bool Unlocks(int marksNeeded,int[] faceWaves,int otherMarks)
    {
        foreach(var session in new[]{false,true})
        {
            int marks=otherMarks;
            foreach(int needed in faceWaves)
            {
                int counted=0;
                for(int face=0;face<needed;face++)
                {
                    // EnemyIdentifier.DeliverDamage: MaliciousFace.ProcessDeath sets
                    // "dead", and only then the identity's own ProcessDeath counts.
                    bool dead=true;
                    if(!EnemyDeathPolicy.IsRepeat(session,dead,true))counted++;
                }
                if(counted>=needed)marks++;
            }
            if(marks<marksNeeded)return false;
        }
        return true;
    }
    // 8-1, arena 20: players in the middle of the fight were pulled to one spot.
    private static void LockedOut()
    {
        const EncounterFloor Same=EncounterFloor.Same,Other=EncounterFloor.Other,Unknown=EncounterFloor.Unknown;
        Check(!EncounterPresence.Behind(Same,true,false)&&!EncounterPresence.Behind(Same,true,true),"on the arena's own floor nobody is locked out");
        Check(!EncounterPresence.Behind(Unknown,true,true)&&EncounterPresence.Behind(Other,true,true),"with portals a crossed door proves nothing without the floor");
        Check(EncounterPresence.Behind(Unknown,true,false)&&!EncounterPresence.Behind(Other,false,false),"without portals the closed door decides");
        var who=new EncounterPresence();
        // One look at the arena's floor is enough for the rest of the fight.
        Check(!who.Observe(1,Same,false,0)&&who.IsInside(1),"seen inside");
        for(float t=.25f;t<60;t+=.25f)Check(!who.Observe(1,Other,true,t),"a player who was inside is never pulled back");
        // A teammate really locked out is brought in, but not on the first look.
        Check(!who.Observe(2,Other,true,0)&&!who.Observe(2,Other,true,.5f)&&who.Observe(2,Other,true,.75f),"a locked out teammate is brought in");
        who.Recovered(2);Check(!who.Observe(2,Same,false,1)&&who.IsInside(2),"and counts as inside from then on");
        // Wrong about the geometry: it stops by itself.
        int pulled=0;for(float t=0;t<120;t+=.25f)if(who.Observe(3,Unknown,true,t)){pulled++;who.Recovered(3);}
        Check(pulled==EncounterPresence.MostRecoveries,"never more than two teleports in one encounter");
        for(float t=0;t<3;t+=.25f)who.Observe(4,Unknown,false,t);
        Check(who.IsInside(4),"no closed door in the way for two seconds is inside");
        who.Observe(5,Other,true,0);Check(!who.Observe(5,Other,true,30)&&!who.IsInside(5),"looks far apart do not add up");
        who.Forget(1);Check(!who.Observe(1,Other,true,60)&&who.Observe(1,Other,true,61),"whoever dies and comes back outside is asked again");
        who.Clear();Check(!who.IsInside(2)&&!who.IsInside(4),"a new encounter starts over");
    }
    private static void SlowHost()
    {
        Check(FrameSpiralPolicy.Wanted(true,false,.1f)&&!FrameSpiralPolicy.Wanted(false,false,.1f)&&!FrameSpiralPolicy.Wanted(true,true,.1f)&&
            !FrameSpiralPolicy.Wanted(true,false,FrameSpiralPolicy.Limit),"only a session is limited, and never twice");
        // Measured on the host: 6.7 ms a step, 12 ms to draw.
        float before=FrameSpiralPolicy.Settled(.012f,.0067f,.008f,.1f),after=FrameSpiralPolicy.Settled(.012f,.0067f,.008f,FrameSpiralPolicy.Limit);
        Check(before>.07f&&after<.047f,"expensive steps no longer feed on themselves");
        float cheap=FrameSpiralPolicy.Settled(.008f,.002f,.008f,.1f);
        Check(Math.Abs(cheap-FrameSpiralPolicy.Settled(.008f,.002f,.008f,FrameSpiralPolicy.Limit))<1e-6f,"a normal frame is untouched");
        Check(OutOfWorldPolicy.Lost(-192000,-800,-1047),"the chair of room 20 is gone for good");
        Check(!OutOfWorldPolicy.Lost(-2500,-800,-1047)&&!OutOfWorldPolicy.Lost(-9000,-499,-1047)&&!OutOfWorldPolicy.Lost(-9000,0,-1047),"a long drop, or something resting far below, is left alone");
        Check(!OutOfWorldPolicy.Lost(-9000,-800,float.NaN)&&!OutOfWorldPolicy.Lost(float.NaN,-800,0)&&!OutOfWorldPolicy.Lost(-9000,-800,float.PositiveInfinity),"without a player to compare with nothing is lost");
    }
    private static void ShotPresentation()
    {
        Check(EnemyProjectileBeamPolicy.RunsAlone(false,false,false,false),"Providence's cross runs on a guest's copy");
        Check(!EnemyProjectileBeamPolicy.RunsAlone(true,false,false,false)&&!EnemyProjectileBeamPolicy.RunsAlone(false,true,false,false)&&
            !EnemyProjectileBeamPolicy.RunsAlone(false,false,true,false)&&!EnemyProjectileBeamPolicy.RunsAlone(false,false,false,true),"a beam between two shots never runs without its ends");
        Check(!EnemyProjectileBeamPolicy.IsPortalStep(65*.25f,65),"late packets of a fast shot are not a portal");
        Check(!EnemyProjectileBeamPolicy.IsPortalStep(3,0)&&EnemyProjectileBeamPolicy.IsPortalStep(80,65),"a jump across the level is a portal");
        // Nailgun flash: 37.5 per second, so the star is over in 27 ms.
        Check(!RemoteSpritePolicy.IsOver(.5f,.5f,37.5f,37.5f,false)&&RemoteSpritePolicy.IsOver(-.01f,-.01f,37.5f,37.5f,false),"a flash ends with its own fade");
        Check(RemoteSpritePolicy.IsOver(-.2f,1,5,0,false)&&RemoteSpritePolicy.IsOver(1,0,0,5,false),"either half of the fade ends it");
        Check(!RemoteSpritePolicy.IsOver(1,0,0,5,true)&&!RemoteSpritePolicy.IsOver(1,1,0,0,false),"blinking and static sprites stay");
    }
    private static void Main()
    {
        var ordered = new OrderedEffectQueue<string>(4);
        ordered.Enqueue(1,"birth",0); ordered.Enqueue(1,"stop",0); ordered.Enqueue(2,"other",0);
        var played = new System.Collections.Generic.List<string>();
        ordered.Process(.1f,1,16,value=>{if(value=="birth")return false;played.Add(value);return true;});
        Check(played.Count==1&&played[0]=="other"&&ordered.Count==2,"unresolved birth blocks its stop while other enemies progress");
        ordered.Process(.2f,1,16,value=>{played.Add(value);return true;});
        Check(played[1]=="birth"&&played[2]=="stop"&&ordered.Count==0,"birth and stop retain owner order once resolved");
        ordered.Enqueue(1,"a",0);ordered.Enqueue(1,"b",0);ordered.Enqueue(2,"c",0);
        Check(ordered.Process(.1f,1,1,value=>true)==1&&ordered.Count==2,"per-frame work is bounded");
        ordered.Process(2,1,16,value=>throw new Exception("expired effect executed"));Check(ordered.Count==0,"expired effects do not recreate attacks later");
        for(int i=0;i<4;i++)Check(ordered.Enqueue(1,"bounded",0),"queue admits capacity");
        Check(!ordered.Enqueue(1,"overflow",0),"effect memory is bounded");ordered.Clear();Check(ordered.Count==0,"world reset clears pending Prime effects");
        var budget=new ULTRAKILL.Bloodlink.Core.FrameWorkBudget(100,10,4);
        Check(budget.Allows(3,1000),"budget guarantees minimum forward progress");
        Check(budget.Allows(4,109),"work fits before deadline");
        Check(!budget.Allows(4,110),"work stops at deadline");
        Check(!budget.Allows(4,1000),"backlog cannot extend per-frame budget");
        for(byte kind=1;kind<=15;kind++)
        {
            var fx=new PrimeAttackEffectData{Sequence=4,Enemy=7,Kind=kind,Limb=1,X=123,Y=-45,Z=300,FromX=10,FromY=8,FromZ=-3,Duration=.75f};
            var encoded=PrimeAttackEffectCodec.Encode(fx);var read=PrimeAttackEffectCodec.Decode(encoded);
            Check(encoded.Length==41&&read.Enemy==7&&read.Kind==kind&&read.Limb==1&&read.Y==-45&&read.FromZ==-3&&read.Duration==.75f,"Prime FX wire round trip");
            for(int n=0;n<encoded.Length;n++)Reject(()=>PrimeAttackEffectCodec.Decode(encoded.Take(n).ToArray()),"truncated Prime FX");
            Reject(()=>PrimeAttackEffectCodec.Decode(encoded.Concat(new byte[]{0}).ToArray()),"trailing Prime FX");
            fx.Enemy=0;Reject(()=>PrimeAttackEffectCodec.Encode(fx),"zero enemy");fx.Enemy=7;
            fx.Duration=float.NaN;Reject(()=>PrimeAttackEffectCodec.Encode(fx),"nonfinite Prime duration");fx.Duration=1;
            fx.FromY=float.PositiveInfinity;Reject(()=>PrimeAttackEffectCodec.Encode(fx),"nonfinite Prime origin");fx.FromY=0;
            fx.Kind=0;Reject(()=>PrimeAttackEffectCodec.Encode(fx),"unknown Prime effect");fx.Kind=kind;
            fx.Limb=-1;Reject(()=>PrimeAttackEffectCodec.Encode(fx),"invalid Prime limb");
        }
        foreach(WorldMechanismKind kind in Enum.GetValues<WorldMechanismKind>())
        {
            var state=new WorldMechanismState{Scene="Level 7-3",Path="Checkpoint Live/Hook[2]",Kind=kind,Index=2,Revision=99,Active=true,Timer=kind==WorldMechanismKind.HookPoint||kind==WorldMechanismKind.Piston?6.25f:0,Phase=kind==WorldMechanismKind.Piston?(byte)2:(byte)0};
            var data=WorldMechanismCodec.Encode(state);var decodedState=WorldMechanismCodec.Decode(data);
            Check(decodedState.Kind==kind&&decodedState.Index==2&&decodedState.Revision==99&&decodedState.Active&&decodedState.Timer==state.Timer&&decodedState.Phase==state.Phase,"typed world state roundtrip");
            state.Phase=4;Reject(()=>WorldMechanismCodec.Encode(state),"unknown piston phase");state.Phase=0;
            for(int n=0;n<data.Length;n++)Reject(()=>WorldMechanismCodec.Decode(data.Take(n).ToArray()),"truncated typed world state");
            Reject(()=>WorldMechanismCodec.Decode(data.Concat(new byte[]{0}).ToArray()),"trailing typed world state");
            state.Revision=0;Reject(()=>WorldMechanismCodec.Encode(state),"zero state revision");state.Revision=1;
            state.Timer=float.NaN;Reject(()=>WorldMechanismCodec.Encode(state),"nonfinite timer");state.Timer=0;
            state.Kind=(WorldMechanismKind)99;Reject(()=>WorldMechanismCodec.Encode(state),"unknown state kind");state.Kind=kind;
            state.Path=new string('x',4000);Reject(()=>WorldMechanismCodec.Encode(state),"oversized identity");
        }
        foreach(NativeEventKind kind in Enum.GetValues<NativeEventKind>())
        {
            var relay=new NativeEventRelayState{Scene="Level 8-1",Path="Inside/10 - Stretch Room/Nonstuff/Walls/Wall Left",Kind=kind,Index=0,
                Slot=kind==NativeEventKind.PlatformReach?(byte)1:kind==NativeEventKind.HookEvent?(byte)NativeHookAction.Reached:(byte)0,Mask=kind==NativeEventKind.RandomSelection?0b0100u:0u,Revision=17,Initial=true};
            var data=NativeEventRelayCodec.Encode(relay);var read=NativeEventRelayCodec.Decode(data);
            Check(read.Kind==kind&&read.Slot==relay.Slot&&read.Mask==relay.Mask&&read.Revision==17&&read.Initial&&read.Path==relay.Path,"native event relay roundtrip "+kind);
            for(int n=0;n<data.Length;n++)Reject(()=>NativeEventRelayCodec.Decode(data.Take(n).ToArray()),"truncated native event "+kind);
            Reject(()=>NativeEventRelayCodec.Decode(data.Concat(new byte[]{0}).ToArray()),"trailing native event "+kind);
            relay.Revision=0;Reject(()=>NativeEventRelayCodec.Encode(relay),"zero native event revision");relay.Revision=17;
            relay.Kind=(NativeEventKind)99;Reject(()=>NativeEventRelayCodec.Encode(relay),"unknown native event kind");relay.Kind=kind;
            if(kind==NativeEventKind.HookEvent)
            {
                foreach(byte bad in new byte[]{0,6,255}){relay.Slot=bad;Reject(()=>NativeEventRelayCodec.Encode(relay),"unknown hook action "+bad);}
                for(byte action=1;action<=5;action++){relay.Slot=action;Check(NativeEventRelayCodec.Decode(NativeEventRelayCodec.Encode(relay)).Slot==action,"hook action slot "+action);}
                relay.Slot=(byte)NativeHookAction.Reached;
            }
            else if(kind!=NativeEventKind.PlatformReach){var keep=relay.Slot;relay.Slot=3;Reject(()=>NativeEventRelayCodec.Encode(relay),"slot only belongs to platform reach and hook events");relay.Slot=keep;}
            if(kind!=NativeEventKind.RandomSelection){relay.Mask=1;Reject(()=>NativeEventRelayCodec.Encode(relay),"mask only belongs to random selection");relay.Mask=0;}
            relay.Scene="";Reject(()=>NativeEventRelayCodec.Encode(relay),"empty native event scene");relay.Scene="Level 8-1";
            relay.Path=new string('x',4000);Reject(()=>NativeEventRelayCodec.Encode(relay),"oversized native event identity");
        }
        // MovingPlatform.FixedUpdate reach detection: arrival clears `moving`;
        // a reach callback that restarts the same platform retargets it.
        Check(NativeEventRelayPolicy.PlatformReached(true,false,false),"arrival invokes onReachPoint");
        Check(NativeEventRelayPolicy.PlatformReached(true,true,true),"reach callback that restarts the platform still counts");
        Check(!NativeEventRelayPolicy.PlatformReached(true,true,false),"a platform still travelling has not reached");
        Check(!NativeEventRelayPolicy.PlatformReached(false,false,false),"a resting platform never reports a reach");
        // Replay at most once per revision; checkpoint reset (applied cleared) replays again.
        Check(NativeEventRelayPolicy.ShouldReplay(false,0,5),"first revision replays");
        Check(!NativeEventRelayPolicy.ShouldReplay(true,5,5),"resync of an applied revision does not run the callback twice");
        Check(!NativeEventRelayPolicy.ShouldReplay(true,6,5),"older revision is ignored");
        Check(NativeEventRelayPolicy.ShouldReplay(true,5,6),"newer reach of the same platform replays");
        Check(NativeEventRelayPolicy.ShouldReplay(true,uint.MaxValue,1),"revision wraparound replays");
        Check(!NativeEventRelayPolicy.ShouldReplay(false,0,0),"zero revision never replays");
        // 8-3 False Starts: 0-2 / 0-4 / 1-1 / 5-3, one picked by the host.
        var pick=NativeEventRelayPolicy.SelectionMask(new[]{false,false,true,false});
        Check(pick==0b0100u&&NativeEventRelayPolicy.SelectionActive(pick,2)&&!NativeEventRelayPolicy.SelectionActive(pick,0)&&!NativeEventRelayPolicy.SelectionActive(pick,3),"host room pick mask");
        Check(NativeEventRelayPolicy.SelectionMask(null)==0&&!NativeEventRelayPolicy.SelectionActive(uint.MaxValue,32)&&!NativeEventRelayPolicy.SelectionActive(uint.MaxValue,-1),"mask bounds");
        Check(NativeEventRelayPolicy.CanRelaySelection(4)&&NativeEventRelayPolicy.CanRelaySelection(32)&&!NativeEventRelayPolicy.CanRelaySelection(33)&&!NativeEventRelayPolicy.CanRelaySelection(0),"oversized randomizers keep native behaviour");
        for(byte action=1;action<=4;action++)
        {
            var hookRequest=new HookEventRequest{Scene="Level 7-4",Path="Hook Switch",Index=1,Action=action,Sequence=9};
            var data=HookEventCodec.Encode(hookRequest);var decodedRequest=HookEventCodec.Decode(data);
            Check(decodedRequest.Action==action&&decodedRequest.Sequence==9&&decodedRequest.Index==1,"hook action identity roundtrip");
            for(int n=0;n<data.Length;n++)Reject(()=>HookEventCodec.Decode(data.Take(n).ToArray()),"truncated hook action");
            Reject(()=>HookEventCodec.Decode(data.Concat(new byte[]{0}).ToArray()),"trailing hook action");
            hookRequest.Action=0;Reject(()=>HookEventCodec.Encode(hookRequest),"unknown hook action");hookRequest.Action=action;
            hookRequest.Sequence=0;Reject(()=>HookEventCodec.Encode(hookRequest),"zero hook sequence");
        }
        Check(JoinScenePolicy.Resolve(true,true,false,false)==JoinSceneAction.Ignore,"joining menu from menu never reloads");
        Check(JoinScenePolicy.Resolve(true,false,false,false)==JoinSceneAction.Load,"joining menu from an active level returns to menu");
        Check(JoinScenePolicy.Resolve(true,false,false,true)==JoinSceneAction.DeferLoad,"host menu destination survives a pending native load");
        Check(JoinScenePolicy.Resolve(false,false,false,true)==JoinSceneAction.DeferLoad,"active map destination survives pending load");
        Check(JoinScenePolicy.Resolve(false,true,false,false)==JoinSceneAction.ResyncExisting,"periodic scene beacon resyncs without reloading live gameplay");
        foreach(bool menu in new[]{false,true})foreach(bool loaded in new[]{false,true})foreach(bool waiting in new[]{false,true})
            Check(JoinScenePolicy.Resolve(menu,loaded,true,waiting)==JoinSceneAction.CompleteBarrier,"matching START recovery preserves barrier ownership");
        var spawnQueue=new LatestSpawnQueue<string>(2);
        Check(spawnQueue.Enqueue(1,10,"initial",0)&&spawnQueue.Enqueue(1,11,"latest",1)&&spawnQueue.Count==1,"spawn coalescing retains one entry per projectile");
        Check(!spawnQueue.Enqueue(1,9,"old",2),"late snapshots do not replace pending projectile");
        Check(spawnQueue.Enqueue(2,1,"second",1)&&!spawnQueue.Enqueue(3,1,"overflow",1),"pending spawns bounded without evicting existing IDs");
        Check(spawnQueue.TryTake(1.1f,.5f,out var spawn)&&spawn=="latest","spawn uses newest state and arrival time");
        Check(spawnQueue.TryTake(1.1f,.5f,out spawn)&&spawn=="second","first-seen order prevents spawn starvation");
        spawnQueue.Enqueue(3,1,"expired",1);Check(!spawnQueue.TryTake(2,.5f,out spawn)&&spawnQueue.Count==0,"expired bullets do not reappear after readiness");
        spawnQueue.Enqueue(4,uint.MaxValue,"before wrap",3);Check(spawnQueue.Enqueue(4,1,"wrapped",3),"projectile sequence wrap");
        spawnQueue.Clear();Check(spawnQueue.Count==0&&!spawnQueue.TryTake(3,10,out spawn),"new world attempt clears pending projectiles");
        PerformanceTrace.Configure(true);
        PerformanceTrace.Frame(.06f);PerformanceTrace.Frame(.01f);PerformanceTrace.Frame(float.NaN);
        PerformanceTrace.Record(PerformanceStage.Enemies,System.Diagnostics.Stopwatch.Frequency/100);
        PerformanceTrace.Record(PerformanceStage.Enemies,System.Diagnostics.Stopwatch.Frequency/200);
        var perf=PerformanceTrace.TakeReport();
        Check(perf.Contains("frames=2")&&perf.Contains("over50ms=1")&&perf.Contains("maxFrameMs=60.0"),"performance log distinguishes actual frame intervals from stage time");
        Check(perf.Contains("Enemies[max/avg]=10.00/7.50"),"performance stage aggregation uses monotonic ticks");
        Check(!PerformanceTrace.TakeReport().Contains("Enemies[max/avg]"),"performance windows clear stage samples");
        PerformanceTrace.Configure(false);PerformanceTrace.Record(PerformanceStage.Enemies,1);
        Check(PerformanceTrace.TakeReport()=="","disabled diagnostics produce no report");
        var original=Tram();var bytes=TramStateCodec.Encode(original);var decoded=TramStateCodec.Decode(bytes);
        Check(decoded.Scene==original.Scene&&decoded.Path==original.Path&&decoded.Index==2&&decoded.Revision==71,"tram identity");
        Check(decoded.Speed==original.Speed&&decoded.SpeedStep==-3&&decoded.Distance==213.75f&&decoded.Powered,"backward traversal and distance");
        Check(decoded.X==123&&decoded.Y==-40&&decoded.Z==600&&decoded.Qy==original.Qy&&decoded.Start=="Track/A"&&decoded.End=="Track/B","tram pose and path");
        for(int n=0;n<bytes.Length;n++)Reject(()=>TramStateCodec.Decode(bytes.Take(n).ToArray()),"truncated tram "+n);
        Reject(()=>TramStateCodec.Decode(bytes.Concat(new byte[]{0}).ToArray()),"trailing tram");
        foreach(float bad in new[]{float.NaN,float.PositiveInfinity,float.NegativeInfinity})
        {var s=Tram();s.Distance=bad;Reject(()=>TramStateCodec.Encode(s),"nonfinite distance");s=Tram();s.Speed=bad;Reject(()=>TramStateCodec.Encode(s),"nonfinite speed");}
        var invalid=Tram();invalid.Qw=invalid.Qx=invalid.Qy=invalid.Qz=0;Reject(()=>TramStateCodec.Encode(invalid),"zero quaternion");
        invalid=Tram();invalid.Revision=0;Reject(()=>TramStateCodec.Encode(invalid),"zero revision");
        invalid=Tram();invalid.SpeedStep=int.MinValue;Reject(()=>TramStateCodec.Encode(invalid),"speed-step overflow");
        invalid=Tram();invalid.Path=invalid.Point=invalid.Start=invalid.End=new string('\u4e2d',3000);Reject(()=>TramStateCodec.Encode(invalid),"UTF-8 encoded size budget");
        var puzzle=new PuzzleStateData{Scene="Level 7-2",Path="Puzzle",Index=1,Revision=42,Flags=3,
            Panels=Enumerable.Range(0,36).Select(i=>"Puzzle/Cell["+i+"]").ToArray(),Colors=Enumerable.Range(0,36).Select(i=>(byte)(i%6)).ToArray()};
        bytes=PuzzleStateCodec.Encode(puzzle);var p=PuzzleStateCodec.Decode(bytes);
        Check(p.Flags==3&&p.Index==1&&p.Panels.SequenceEqual(puzzle.Panels)&&p.Colors.SequenceEqual(puzzle.Colors),"completed puzzle path/colours round trip");
        for(int n=0;n<bytes.Length;n++)Reject(()=>PuzzleStateCodec.Decode(bytes.Take(n).ToArray()),"truncated puzzle "+n);
        Reject(()=>PuzzleStateCodec.Decode(bytes.Concat(new byte[]{0}).ToArray()),"trailing puzzle");
        puzzle.Colors=new byte[2];Reject(()=>PuzzleStateCodec.Encode(puzzle),"mismatched panel/color count");
        for(byte action=1;action<=3;action++)
        {
            var q=new PuzzleStateData{Scene="Level 7-2",Path="Puzzle",Panel=action==3?"":"Puzzle/Cell[0]",Revision=5,Action=action};
            Check(PuzzleStateCodec.Decode(PuzzleStateCodec.Encode(q)).Action==action,"click/hover/release request "+action);
            q.Flags=1;Reject(()=>PuzzleStateCodec.Encode(q),"client command cannot claim solved");
        }
        var request=new PuzzleStateData{Scene="Level 7-2",Path="Puzzle",Action=1,Revision=1};Reject(()=>PuzzleStateCodec.Encode(request),"click needs a panel");
        uint flesh=EnemyArchetypeKey.ForName("Flesh Eye"),skull=EnemyArchetypeKey.ForName("Skull Eye");
        Check(flesh!=skull,"different summoned variants");
        Check(EnemyArchetypeKey.ForName(" Flesh Eye(Clone) ")==flesh,"native clone name maps to prefab");
        Check(EnemyArchetypeKey.ForName("Flesh Eye (Bloodlink replica)")==flesh,"replica suffix maps to prefab");
        Check(EnemyArchetypeKey.CanUse(flesh,flesh,2)&&!EnemyArchetypeKey.CanUse(flesh,skull,2),"same enemy type cannot select the wrong variant");
        Check(!EnemyArchetypeKey.CanUse(0,flesh,2)&&EnemyArchetypeKey.CanUse(0,flesh,1),"ambiguous unspecified variant is refused");
        Check(EnemyMatchPolicy.IsUnambiguousNearest(0,9)&&!EnemyMatchPolicy.IsUnambiguousNearest(1,2),"four Cerberus candidates must not collapse onto an ambiguous slot");
        Check(EnemyMatchPolicy.ShouldAllowNearestFallback(123,.6f)&&!EnemyMatchPolicy.ShouldAllowNearestFallback(123,.1f),"authored binding has a grace window");
        Check(EnemyAnimationSyncPolicy.SampleTime(1.4f,false)==1&&EnemyAnimationSyncPolicy.Difference(.99f,.01f,true)<.03f,"nonlooping attack endpoints and looping wrap");
        Check(Math.Abs(EnemyAnimationSyncPolicy.PlaybackSpeed(1.125f,.1f)-.1125f)<.00001f,"host slow motion preserves Sisyphus animation rate");
        Check(EnemyAnimationSyncPolicy.PlaybackSpeed(1,0)==0,"host hitstop does not let remote animator run ahead");
        Check(EnemyAnimationSyncPolicy.PlaybackSpeed(1.2f,1)==1.2f,"ordinary difficulty animation rate is preserved");
        var types=new[]{MessageType.TramState,MessageType.TramCommand,MessageType.PuzzleState,MessageType.PuzzleRequest,MessageType.BloodFillerState,MessageType.PhysicalShockwave,MessageType.PrimeAttackEffect,MessageType.CoinMechanismCommit,MessageType.CoinMechanismRequest,MessageType.RestartRequest,MessageType.WorldMechanismState,MessageType.HookEventRequest,MessageType.FraudAttackState,MessageType.NativeEventRelay};
        foreach(var type in types)
        {
            var frame=new NetworkMessage(type,999,new byte[]{1,2,3},47).Encode();var message=NetworkMessage.Decode(frame);
            Check(message.Type==type&&message.WorldEpoch==47&&message.Sequence==999,"wire framing "+type);
            Check(WorldEpochPolicy.Accept(type,47,47)&&!WorldEpochPolicy.Accept(type,46,47),"old attempt cannot mutate new world "+type);
            frame[4]=(byte)(NetworkMessage.CurrentProtocolVersion-1);Reject(()=>NetworkMessage.Decode(frame),"old peer version "+type);
        }
        StainTimeline(); RestoredRooms(); LevelEnding(); ShotPresentation(); LockedOut(); SlowHost();
        Console.WriteLine("PASS: "+checks+" sync regression checks against production codecs/policies. Unity and Steam were not launched.");
    }
    private static void RestoredRooms()
    {
        const string room="0:Rooms/0:Hall/@bloodlink-checkpoint-live[52CEB977:1]";
        var rooms=new System.Collections.Generic.List<string>{"",room};
        Check(ULTRAKILL.Bloodlink.Levels.NativeEventRelayPolicy.IsUnderAny("0|3|"+room,4,rooms),"the restored room itself");
        Check(ULTRAKILL.Bloodlink.Levels.NativeEventRelayPolicy.IsUnderAny("0|3|"+room+"/1:Door",4,rooms),"an object inside the restored room");
        Check(ULTRAKILL.Bloodlink.Levels.NativeEventRelayPolicy.IsUnderAny(room+"|lifecycle",0,rooms),"a lifecycle key of the restored room");
        Check(!ULTRAKILL.Bloodlink.Levels.NativeEventRelayPolicy.IsUnderAny("0|3|"+room+"2/1:Door",4,rooms),"a sibling sharing the prefix is not restored");
        Check(!ULTRAKILL.Bloodlink.Levels.NativeEventRelayPolicy.IsUnderAny("0|3|0:Rooms/0:Hall",4,rooms),"the parent is not restored");
        Check(!ULTRAKILL.Bloodlink.Levels.NativeEventRelayPolicy.IsUnderAny("x",0,null),"no restored rooms");
    }
    private static void StainTimeline()
    {
        var line=new ULTRAKILL.Bloodlink.Replays.ReplayStainTimeline();
        var added=new System.Collections.Generic.List<int>();var cleared=new System.Collections.Generic.List<string>();var live=new System.Collections.Generic.List<int>();
        string Live(int limit=100){line.CopyLive(live,limit);return string.Join(",",live);}
        const ULTRAKILL.Bloodlink.Replays.ReplayStainOp Add=ULTRAKILL.Bloodlink.Replays.ReplayStainOp.Add;
        line.Record(1,Add,"wall",10);line.Record(3,Add,"door",12);line.Record(2,Add,"wall",11);
        line.Record(4,ULTRAKILL.Bloodlink.Replays.ReplayStainOp.Save,"",0);line.Record(5,Add,"wall",13);
        line.Record(6,ULTRAKILL.Bloodlink.Replays.ReplayStainOp.Load,"",0);line.Record(7,ULTRAKILL.Bloodlink.Replays.ReplayStainOp.ClearParent,"door",0);
        line.Record(8,ULTRAKILL.Bloodlink.Replays.ReplayStainOp.Clear,"",0);line.Record(float.NaN,Add,"wall",99);
        Check(line.Count==8,"a stain without a valid time is refused");
        Check(line.Advance(2.5f,added,cleared)&&string.Join(",",added)=="10,11","out-of-order stains play in time order");
        Check(line.Advance(5.5f,added,cleared)&&string.Join(",",added)=="12,13"&&Live()=="10,11,12,13","new stains are only appended");
        Check(Live(2)=="12,13","the oldest stains give way at the limit");
        Check(!line.Advance(6.5f,added,cleared)&&Live()=="10,11,12","a respawn restores the checkpoint's blood");
        Check(line.Advance(7.5f,added,cleared)&&cleared.Count==1&&cleared[0]=="door"&&Live()=="10,11","a destroyed surface takes its blood along");
        Check(!line.Advance(8.5f,added,cleared)&&Live()=="","a clear removes everything");
        Check(!line.Advance(2.5f,added,cleared)&&Live()=="10,11","rewinding shows the earlier blood again");
        Check(!line.Advance(7.5f,added,cleared)&&Live()=="10,11","seeking across a respawn equals playing it");
        // Blood spilt before the recording: saved set, then what was on the walls.
        line=new ULTRAKILL.Bloodlink.Replays.ReplayStainTimeline();
        line.Record(1,Add,"wall",3);line.Record(2,ULTRAKILL.Bloodlink.Replays.ReplayStainOp.Load,"",0);
        line.Record(-1,Add,"wall",1);line.Record(-1,ULTRAKILL.Bloodlink.Replays.ReplayStainOp.Save,"",0);line.Record(-1,ULTRAKILL.Bloodlink.Replays.ReplayStainOp.Clear,"",0);line.Record(-1,Add,"wall",2);
        line.Advance(0,added,cleared);Check(Live()=="2","the first moment shows the blood that was already there");
        Check(line.Advance(1.5f,added,cleared)&&Live()=="2,3","new blood joins it");
        Check(!line.Advance(2.5f,added,cleared)&&Live()=="1","a respawn goes back to the checkpoint saved before the recording");
        // Gasoline belongs to nobody's checkpoint and leaves one spot at a time.
        line=new ULTRAKILL.Bloodlink.Replays.ReplayStainTimeline();
        line.Record(1,Add,"oil:0:",20);line.Record(1,Add,"oil:1:0:Lift",21);line.Record(1,Add,"wall",22);line.Record(2,ULTRAKILL.Bloodlink.Replays.ReplayStainOp.Save,"",0);
        line.Record(3,ULTRAKILL.Bloodlink.Replays.ReplayStainOp.ClearParent,"oil:0:",0);line.Record(4,ULTRAKILL.Bloodlink.Replays.ReplayStainOp.Load,"",0);line.Record(5,ULTRAKILL.Bloodlink.Replays.ReplayStainOp.Clear,"",0);
        line.Advance(1.5f,added,cleared);Check(Live()=="20,21,22","spilt gasoline is shown with the blood");
        Check(line.Advance(3.5f,added,cleared)&&cleared.Count==1&&Live()=="21,22","a burnt spot goes alone");
        Check(!line.Advance(4.5f,added,cleared)&&Live()=="22,21","a respawn does not bring burnt gasoline back");
        Check(!line.Advance(5.5f,added,cleared)&&Live()=="21","clearing blood leaves gasoline");
        Check(ULTRAKILL.Bloodlink.Replays.ReplayStainTimeline.TransientSurface("oil:1:0:Lift")=="0:Lift"&&ULTRAKILL.Bloodlink.Replays.ReplayStainTimeline.TransientSurface("oil:0:")=="","a spot names the surface that moves it");
    }
}
