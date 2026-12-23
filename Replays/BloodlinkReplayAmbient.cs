using System;
using System.Collections.Generic;
using UnityEngine;
namespace ULTRAKILL.Bloodlink.Core
{
    public sealed partial class BloodlinkPlugin
    {
        [Serializable] private sealed class ReplayLoop
        { public string path,clip; public Vector3 position;public float time,volume,pitch,spatial; }
        // type: UnityEngine.LightType, used to rebuild lights of spawned objects
        // that do not exist in the playback scene (format 10+).
        [Serializable] private sealed class ReplayLight
        {public string path;public bool enabled;public Color color;public float intensity,range,spot;public int type;}
        [Serializable] private sealed class ReplayEnvironment
        {public bool fog;public Color fogColor,ambient;public float fogDensity;}
        private readonly Dictionary<string,AudioSource> replayLoopSources=new Dictionary<string,AudioSource>();
        private readonly HashSet<string> replayLoopPresent=new HashSet<string>(StringComparer.Ordinal);
        private readonly List<string> replayLoopStale=new List<string>();
        private bool replayLoopsPaused;
        private void ClearReplayLoops()
        {
            foreach(var source in replayLoopSources.Values)if(source!=null)Destroy(source.gameObject);replayLoopSources.Clear();
        }
        // Loops and environment only change at sample boundaries; per frame only
        // the pause state is reconciled.
        private void ApplyReplayAmbientSample()
        {
            var loops=replayA.loops??Array.Empty<ReplayLoop>();
            replayLoopPresent.Clear(); foreach(var loop in loops)replayLoopPresent.Add(loop.path);
            replayLoopStale.Clear(); foreach(var key in replayLoopSources.Keys)if(!replayLoopPresent.Contains(key))replayLoopStale.Add(key);
            foreach(var key in replayLoopStale){if(replayLoopSources[key]!=null)Destroy(replayLoopSources[key].gameObject);replayLoopSources.Remove(key);}
            foreach(var loop in loops)
            {
                if(!replayAudioClips.TryGetValue(loop.clip??"",out var clip)||clip==null||clip.loadState!=AudioDataLoadState.Loaded)continue;
                if(!replayLoopSources.TryGetValue(loop.path,out var source)||source==null)
                {
                    var go=new GameObject("Replay loop audio");source=go.AddComponent<AudioSource>();source.loop=true;source.clip=clip;replayLoopSources[loop.path]=source;
                    source.time=Mathf.Clamp(loop.time,0,Mathf.Max(0,clip.length-.01f));source.Play();
                    if(replayPaused)source.Pause();
                }
                else if(source.clip!=clip){source.clip=clip;source.time=Mathf.Clamp(loop.time,0,Mathf.Max(0,clip.length-.01f));source.Play();if(replayPaused)source.Pause();}
                source.transform.position=loop.position;source.volume=loop.volume;source.pitch=Mathf.Clamp(loop.pitch*replaySpeed,-3,3);source.spatialBlend=loop.spatial;
                // Distance around the loop: at its seam 0 and the end are neighbours.
                float drift=Mathf.Abs(source.time-loop.time);drift=Mathf.Min(drift,Mathf.Max(0f,clip.length-drift));
                if(drift>.3f)source.time=Mathf.Clamp(loop.time,0,Mathf.Max(0,clip.length-.01f));
            }
            replayLoopsPaused=!replayPaused; ApplyReplayLoopPause();
            var environment=replayA.environment;if(environment!=null){RenderSettings.fog=environment.fog;RenderSettings.fogColor=environment.fogColor;RenderSettings.fogDensity=environment.fogDensity;RenderSettings.ambientLight=environment.ambient;}
        }
        private void ApplyReplayLoopPause()
        {
            if(replayLoopsPaused==replayPaused)return;
            replayLoopsPaused=replayPaused;
            foreach(var source in replayLoopSources.Values){if(source==null)continue;if(replayPaused)source.Pause();else source.UnPause();}
        }
        private void EnsureReplayLightProxies(ReplayLight[] lights)
        {
            if(lights==null||replayInfo==null||replayInfo.format<ULTRAKILL.Bloodlink.Replays.ReplayFormat.Binary)return;
            foreach(var state in lights)
            {
                if(state==null)continue;
                var known=ResolveReplayBinding(state.path);
                if(known!=null&&known.Target!=null&&known.LightKnown&&known.Light!=null)continue;
                // Lights of spawned effects (explosions, muzzle flashes) have no
                // scene counterpart: rebuild them on a proxy of the recorded path.
                // Its mesh or sprite may have created that proxy already.
                var target=EnsureReplayTransform(state.path);if(target==null||target.GetComponent<Light>()!=null)continue;
                if(known!=null)known.LightKnown=false;
                var light=target.gameObject.AddComponent<Light>();
                light.type=Enum.IsDefined(typeof(LightType),state.type)?(LightType)state.type:LightType.Point;
                light.shadows=LightShadows.None;
            }
        }
        private void ApplyReplayLightState(ReplayLight state)
        {
            var binding=ResolveReplayBinding(state.path);
            if(binding==null||binding.Target==null)return;
            if(!binding.LightKnown){binding.Light=binding.Target.GetComponent<Light>();binding.LightKnown=true;}
            var light=binding.Light;if(light==null)return;
            light.enabled=state.enabled;light.color=state.color;light.intensity=state.intensity;light.range=state.range;light.spotAngle=state.spot;
        }
    }
}
