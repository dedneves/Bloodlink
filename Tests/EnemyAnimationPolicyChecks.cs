using System;
using ULTRAKILL.Bloodlink.Enemies;

internal static class EnemyAnimationPolicyChecks
{
    private static int assertions;
    private static void Check(bool condition, string description)
    { if (!condition) throw new Exception(description); assertions++; }
    private static int Main()
    {
        Check(EnemyAnimationSyncPolicy.CandidateScore(true, true, false, true) > EnemyAnimationSyncPolicy.CandidateScore(false, false, true, true), "an active visible phase replaces the inactive native rig");
        Check(EnemyAnimationSyncPolicy.CandidateScore(true, true, false, true) > EnemyAnimationSyncPolicy.CandidateScore(true, false, true, true), "a visible phase replaces an active but hidden old rig");
        Check(EnemyAnimationSyncPolicy.CandidateScore(true, true, true, true) > EnemyAnimationSyncPolicy.CandidateScore(true, true, false, true), "native rig remains preferred when both are visibly active");
        Check(EnemyAnimationSyncPolicy.CandidateScore(true, false, false, false) > EnemyAnimationSyncPolicy.CandidateScore(false, true, true, true), "hierarchy activation outranks disabled-phase artifacts");
        Check(EnemyAnimationSyncPolicy.SampleTime(1.1f, false) == 1f, "a completed nonlooping boss transition stays at the final pose");
        Check(EnemyAnimationSyncPolicy.SampleTime(-1f, false) == 0f, "nonlooping intro time cannot become a wrapped ending");
        Check(Math.Abs(EnemyAnimationSyncPolicy.SampleTime(2.25f, true) - .25f) < .0001f, "looping animation keeps its fractional phase");
        Check(Math.Abs(EnemyAnimationSyncPolicy.Difference(.99f, .01f, true) - .02f) < .0001f, "loop boundary does not trigger a full animation correction");
        Check(Math.Abs(EnemyAnimationSyncPolicy.Difference(.99f, .01f, false) - .98f) < .0001f, "nonlooping transition does not mistake the end for the beginning");
        Check(EnemyAnimationSyncPolicy.SampleTime(float.NaN, true) == 0f, "invalid sample is sanitized");
        Check(EnemyAnimationSyncPolicy.SampleTime(float.PositiveInfinity, false) == 0f, "infinite sample is sanitized");
        Check(EnemyAnimationSyncPolicy.DeathPlaybackSpeed(0) == 1, "host hitstop cannot freeze the native death outro forever");
        Check(EnemyAnimationSyncPolicy.DeathPlaybackSpeed(float.NaN) == 1, "invalid native death speed falls back safely");
        Check(EnemyAnimationSyncPolicy.DeathPlaybackSpeed(2.5f) == 2.5f, "native positive death speed is preserved");
        Check(EnemyAnimationSyncPolicy.DeathPlaybackSpeed(-1) == 1, "reverse or stopped native playback cannot stall completion");
        Check(EnemyAnimationSyncPolicy.DeathPlaybackSpeed(float.PositiveInfinity) == 1, "infinite corpse playback is rejected");
        Check(EnemyAnimationSyncPolicy.ComponentKey("Rig/A",0) == EnemyAnimationSyncPolicy.ComponentKey("Rig/A",0), "same authored rig is stable across peers");
        Check(EnemyAnimationSyncPolicy.ComponentKey("Rig/A",0) != EnemyAnimationSyncPolicy.ComponentKey("Rig/B",0), "different phase rigs cannot share the primary slot");
        Check(EnemyAnimationSyncPolicy.ComponentKey("Rig/A",0) != EnemyAnimationSyncPolicy.ComponentKey("Rig/A",1), "components on one transform have separate identities");
        Check(EnemyAnimationSyncPolicy.ComponentKey("",0) > 1, "modern root animator does not collide with legacy fallback slot1");
        Check(EnemyAnimationSyncPolicy.ComponentKey("骨/翼",0) != EnemyAnimationSyncPolicy.ComponentKey("骨/翼",1), "unicode hierarchy identities retain component ordinals");
        Check(EnemyAnimationSyncPolicy.DeathAnimatorEnabled(false, true, true), "host-enabled outro remains enabled even when prefab started disabled");
        Check(!EnemyAnimationSyncPolicy.DeathAnimatorEnabled(true, true, false), "host-disabled corpse rig is not resurrected");
        Check(EnemyAnimationSyncPolicy.DeathAnimatorEnabled(true, false, false), "untracked animator retains native enabled state");
        Check(!EnemyAnimationSyncPolicy.SynchronizeDeathAnimator(false, true, true), "live packet overtaken by lethal hit cannot restart an attack on a corpse");
        Check(EnemyAnimationSyncPolicy.SynchronizeDeathAnimator(true, true, false), "scripted boss outro consumes host death animation layers");
        Check(EnemyAnimationSyncPolicy.SynchronizeDeathAnimator(true, false, true), "chest death animation remains synchronized");
        Check(!EnemyAnimationSyncPolicy.SynchronizeDeathAnimator(true, false, false), "ordinary ragdoll retains native physical death");
        Console.WriteLine("PASS: " + assertions + " enemy animation regression checks. No game launched.");
        return 0;
    }
}
