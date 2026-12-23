using HarmonyLib;
using System.Collections.Generic;
using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Networking;
using ULTRAKILL.Portal;
using ULTRAKILL.Portal.Geometry;
using PortalObject = ULTRAKILL.Portal.Portal;
using UnityEngine;
namespace ULTRAKILL.Bloodlink.Levels
{
    internal static class NativeTraversalAuthority
    {
        private static uint nextTraversalClaim;
        private static float nextTraversalClaimAt;
        private static TeleportPlayer[] teleports = new TeleportPlayer[0];
        private static TeleportFinalPit[] pitTeleports = new TeleportFinalPit[0];
        private static FinalPit[] exits = new FinalPit[0];
        private static JumpPad[] pads = new JumpPad[0];
        private static PortalObject[] portals = new PortalObject[0];
        private static float refreshAt, exitRefreshAt, localGraceUntil;
        private static ImageFadeIn[] fades = new ImageFadeIn[0];
        private sealed class TriggerBinding { internal Collider[] Colliders; internal float Until; }
        private static readonly Dictionary<Component, TriggerBinding> triggerCache = new Dictionary<Component, TriggerBinding>();
        private static readonly Dictionary<TeleportPlayer, float> scriptedUntil = new Dictionary<TeleportPlayer, float>();
        internal static bool LocalTraversalActive
        {
            get
            {
                if (Time.unscaledTime < localGraceUntil) return true;
                return MonoSingleton<HookArm>.TryGetInstance(out var hook) && hook != null && hook.beingPulled;
            }
        }
        internal static void Reset() { FraudTvPassage.ResetSession(); triggerCache.Clear(); scriptedUntil.Clear(); fades = new ImageFadeIn[0]; pads = new JumpPad[0]; portals = new PortalObject[0]; refreshAt = exitRefreshAt = localGraceUntil = nextTraversalClaimAt = 0; teleports = new TeleportPlayer[0]; pitTeleports = new TeleportFinalPit[0]; exits = new FinalPit[0]; }
        internal static void RecordLocalLaunch(float seconds = 2.5f)
        {
            localGraceUntil = Mathf.Max(localGraceUntil, Time.unscaledTime + Mathf.Clamp(seconds, 0.5f, 5f));
            var p = BloodlinkPlugin.Instance;
            if (p != null && p.IsConnected) p.NotifyNativeTraversal();
        }
        private static void Refresh()
        {
            if (Time.unscaledTime < refreshAt) return;
            refreshAt = Time.unscaledTime + 1f;
            // Warp validation is exceptional. Local recovery only needs the hook
            // singleton and final pits; it must not rescan every teleport/pad/fade
            // once per second merely because a solo player is hosting.
            teleports = SceneQuery.Find<TeleportPlayer>(true);
            fades = SceneQuery.Find<ImageFadeIn>(true); pitTeleports = SceneQuery.Find<TeleportFinalPit>();
            pads = SceneQuery.Find<JumpPad>(true);
            portals = SceneQuery.Find<PortalObject>(true);
        }
        private static Collider[] Triggers(Component target)
        {
            if (!triggerCache.TryGetValue(target, out var result))
                triggerCache[target] = result = new TriggerBinding();
            if (result.Colliders == null || Time.unscaledTime >= result.Until)
            { result.Colliders = target.GetComponents<Collider>(); result.Until = Time.unscaledTime + 1f; }
            return result.Colliders;
        }
        private static bool Touching(Component target, Vector3 point)
        {
            foreach (var c in Triggers(target))
                if (c != null && c.enabled && c.isTrigger && (c.ClosestPoint(point) - point).sqrMagnitude <= 36) return true;
            return false;
        }
        internal static void RecordScripted(TeleportPlayer teleport)
        {
            var p = BloodlinkPlugin.Instance;
            if (teleport != null && p != null && p.IsConnected && p.IsHost) scriptedUntil[teleport] = Time.unscaledTime + 15;
        }
        private static bool ScriptedAuthorized(TeleportPlayer target)
        {
            float until;
            if (scriptedUntil.TryGetValue(target, out until) && Time.unscaledTime < until) return true;
            // 4-4 Outro Teleport has no collider: ImageFadeIn.onFull invokes it.
            // Verify that authored link and the host's active fade, rather than
            // treating the destination's distant position as an entrance trigger.
            foreach (var fade in fades)
            {
                if (fade == null || !fade.isActiveAndEnabled || fade.onFull == null) continue;
                for (int i = 0; i < fade.onFull.GetPersistentEventCount(); i++)
                    if (fade.onFull.GetPersistentTarget(i) == target && fade.onFull.GetPersistentMethodName(i) == "PerformTheTeleport") return true;
            }
            return false;
        }
        internal static bool IsAuthoredWarp(Vector3 before, Vector3 after, float movementBudget = 66f)
        {
            Refresh();
            if (IsPortalWarp(before, after, movementBudget)) return true;
            foreach (var pad in pads)
                if (pad != null && pad.isActiveAndEnabled && Touching(pad, before)) return true;
            foreach (var t in pitTeleports)
                if (t != null && t.isActiveAndEnabled && Touching(t, before) &&
                    (after - (before + t.transform.forward * 20 + Vector3.up * 20)).sqrMagnitude < 144) return true;
            foreach (var t in teleports)
            {
                if (t == null || !t.affectPosition) continue;
                bool scripted = ScriptedAuthorized(t);
                if ((!t.isActiveAndEnabled || !Touching(t, before)) && !scripted) continue;
                Vector3 target = t.notRelative ? (t.includeOffsetFromCollider ? t.objectivePosition - (t.transform.position - before) : t.objectivePosition) :
                    (t.relativeToCollider ? t.transform.position + t.relativePosition : before + t.relativePosition);
                if ((after - target).sqrMagnitude < 144) return true;
            }
            return false;
        }
        private static bool IsPortalWarp(Vector3 before, Vector3 after, float movementBudget)
        {
            foreach (var portal in portals)
            {
                if (portal == null || !portal.isActiveAndEnabled || portal.mirror || portal.entry == null || portal.exit == null ||
                    !portal.entry.gameObject.activeInHierarchy || !portal.exit.gameObject.activeInHierarchy ||
                    !SceneObjectIdentity.HasPrimedIdentity(portal.transform) || SceneObjectIdentity.IsCheckpointBackup(portal.transform) ||
                    !(portal.shape is PlaneShape shape) || !shape.IsValid) continue;
                // NativePortalScene is culled by the HOST's position/disableRange.
                // A distant client's legitimate door must instead be checked
                // against the active authored endpoints, using the same unit-scale
                // TRS + 180-degree Y mapping as NativePortalExtensions.CalculateData.
                if ((portal.entryTravelFlags & PortalTravellerFlags.Player) != 0 &&
                    PortalSideMatches(portal.entry, portal.exit, shape, before, after, movementBudget)) return true;
                if ((portal.exitTravelFlags & PortalTravellerFlags.Player) != 0 &&
                    PortalSideMatches(portal.exit, portal.entry, shape, before, after, movementBudget)) return true;
            }
            return false;
        }
        private static bool PortalSideMatches(Transform entrance, Transform exit, PlaneShape shape, Vector3 before, Vector3 after, float movementBudget)
        {
            float reach = Mathf.Min(66f, movementBudget) + Mathf.Max(Mathf.Abs(shape.width), Mathf.Abs(shape.height)) + 4f;
            if ((before - entrance.position).sqrMagnitude > reach * reach) return false;
            var toEntrance = Matrix4x4.TRS(entrance.position, entrance.rotation, Vector3.one).inverse;
            var fromExit = Matrix4x4.TRS(exit.position, exit.rotation, Vector3.one).inverse;
            var a = toEntrance.MultiplyPoint3x4(before);
            // In entrance coordinates the native travel inverse is the same
            // 180-degree rotation applied to the destination's local coordinates.
            var b = fromExit.MultiplyPoint3x4(after); b.x = -b.x; b.z = -b.z;
            // PortalFlipper faces each local camera. Host and client can see
            // opposite orientations of the same authored doorway.
            return PortalWarpPolicy.CrossesWithFlips(a.x,a.y,a.z,b.x,b.y,b.z,shape.width,shape.height,movementBudget,
                entrance.GetComponentInParent<PortalFlipper>()!=null,exit.GetComponentInParent<PortalFlipper>()!=null);
        }
        internal static bool ApproachingExit(Vector3 position)
        {
            if (Time.unscaledTime >= exitRefreshAt && SceneQuery.TryFindPeriodic<FinalPit>(false, out var found))
            { exitRefreshAt = Time.unscaledTime + 1f; exits = found; }
            foreach (var pit in exits)
            {
                if (pit == null || !pit.isActiveAndEnabled) continue;
                foreach (var c in Triggers(pit))
                {
                    if (c == null || !c.enabled || !c.isTrigger) continue;
                    var b = c.bounds;
                    if (position.y >= b.min.y - 4 && position.y <= b.max.y + 100 &&
                        position.x >= b.min.x - 2 && position.x <= b.max.x + 2 &&
                        position.z >= b.min.z - 2 && position.z <= b.max.z + 2) return true;
                }
            }
            return false;
        }
        internal static void Moved(Vector3 before, Transform target)
        {
            var p = BloodlinkPlugin.Instance;
            if (p == null || !p.IsConnected || target == null || target.GetComponent<NewMovement>() == null ||
                (target.position - before).sqrMagnitude < 1) return;
            localGraceUntil = Time.unscaledTime + 1f;
            p.NotifyNativeTraversal();
        }
        internal static void RecordPortalTraversal(NewMovement movement, PortalTravelDetails details,
            Vector3 before, Vector3 after, Vector3 cameraBefore, Vector3 cameraAfter)
        {
            var p = BloodlinkPlugin.Instance;
            if (p == null || !p.IsConnected || movement == null || details.blocked) return;
            PortalObject portal = null;
            try { portal = MonoSingleton<PortalManagerV2>.Instance?.Scene?.GetPortalObject(details.enterHandle); }
            catch { return; }
            if (portal == null) return;
            FraudTvPassage.Traversed(portal);
            foreach (var handle in details.portalSequence)
            {
                try { FraudTvPassage.Traversed(MonoSingleton<PortalManagerV2>.Instance?.Scene?.GetPortalObject(handle)); }
                catch { /* The native scene may retire a completed link. */ }
            }
            if (p.IsHost) return;
            var claim = NewClaim(TraversalClaimKind.Portal, portal, before, after, movement.transform.rotation, true, cameraBefore, cameraAfter,
                movement.rb != null ? movement.rb.velocity : Vector3.zero);
            if (claim == null) return;
            // Carry the authored native sequence so chained Fraud portals are
            // validated with every actual entry/exit link, not just the first.
            int count = Mathf.Min(details.portalSequence.Count, 8);
            var paths = new string[count]; var indexes = new byte[count]; var sides = new byte[count];
            for (int i = 0; i < count; i++)
            {
                var handle = details.portalSequence[i];
                PortalObject element = null;
                try { element = MonoSingleton<PortalManagerV2>.Instance?.Scene?.GetPortalObject(handle); }
                catch { element = null; }
                if (element == null || !SceneObjectIdentity.TryBuild(element, out _, out paths[i], out indexes[i]))
                { claim = null; break; }
                sides[i] = (byte)handle.side;
            }
            if (claim != null && count > 0)
            { claim.ChainCount = (byte)count; claim.ChainPaths = paths; claim.ChainIndexes = indexes; claim.ChainSides = sides; }
            SendClaim(claim);
        }
        internal static void RecordTeleport(TeleportPlayer teleport, Vector3 before, Transform target)
        {
            var p = BloodlinkPlugin.Instance;
            if (p == null || !p.IsConnected || p.IsHost || teleport == null || target == null) return;
            Vector3 after = target.position; Vector3 velocity = Vector3.zero;
            var movement = target.GetComponent<NewMovement>();
            if (movement != null && movement.rb != null) velocity = movement.rb.velocity;
            SendClaim(NewClaim(TraversalClaimKind.Teleport, teleport, before, after, target.rotation, false, before, after, velocity));
        }
        private static TraversalClaim NewClaim(TraversalClaimKind kind, Component source,
            Vector3 before, Vector3 after, Quaternion afterRotation, bool hasCamera, Vector3 cameraBefore, Vector3 cameraAfter, Vector3 velocity)
        {
            string scene, path; byte componentIndex;
            if (source == null || !SceneObjectIdentity.TryBuild(source, out scene, out path, out componentIndex)) return null;
            return new TraversalClaim
            {
                Scene = scene, Kind = kind, Path = path, Index = componentIndex,
                BeforeX = before.x, BeforeY = before.y, BeforeZ = before.z,
                AfterX = after.x, AfterY = after.y, AfterZ = after.z,
                AfterQx = afterRotation.x, AfterQy = afterRotation.y, AfterQz = afterRotation.z, AfterQw = afterRotation.w,
                HasCamera = hasCamera,
                CameraBeforeX = cameraBefore.x, CameraBeforeY = cameraBefore.y, CameraBeforeZ = cameraBefore.z,
                CameraAfterX = cameraAfter.x, CameraAfterY = cameraAfter.y, CameraAfterZ = cameraAfter.z,
                VelocityX = velocity.x, VelocityY = velocity.y, VelocityZ = velocity.z
            };
        }
        private static void SendClaim(TraversalClaim claim)
        {
            var p = BloodlinkPlugin.Instance;
            if (p == null || !p.IsConnected || p.IsHost || claim == null) return;
            if (Time.unscaledTime < nextTraversalClaimAt) return;
            nextTraversalClaimAt = Time.unscaledTime + .05f;
            unchecked { if (++nextTraversalClaim == 0) nextTraversalClaim = 1; }
            claim.Sequence = nextTraversalClaim;
            try { p.Network.SendToHost(MessageType.TraversalClaim, TraversalClaimCodec.Encode(claim)); }
            catch (System.IO.InvalidDataException) { }
        }
        internal static bool ValidateTraversalClaim(TraversalClaim claim, PlayerSnapshot sender)
        {
            if (claim == null || sender == null || !SceneObjectIdentity.IsCurrentScene(claim.Scene)) return false;
            var before = new Vector3(claim.BeforeX, claim.BeforeY, claim.BeforeZ);
            var after = new Vector3(claim.AfterX, claim.AfterY, claim.AfterZ);
            // The view confirms a crossing only while it is the claimed body's own.
            if (claim.HasCamera && ((new Vector3(claim.CameraBeforeX, claim.CameraBeforeY, claim.CameraBeforeZ) - before).sqrMagnitude > 6f * 6f ||
                (new Vector3(claim.CameraAfterX, claim.CameraAfterY, claim.CameraAfterZ) - after).sqrMagnitude > 6f * 6f)) claim.HasCamera = false;
            if (claim.Kind == TraversalClaimKind.Teleport)
            {
                var teleport = SceneObjectIdentity.Resolve<TeleportPlayer>(claim.Scene, claim.Path, claim.Index);
                if (teleport == null || !teleport.affectPosition) return false;
                // 4-4's outro is invoked by ImageFadeIn, not by a collider.
                // Use the same host-authored scripted permission as movement
                // validation instead of rejecting its legitimate client result.
                if (!Touching(teleport, before) && (teleport.transform.position - before).sqrMagnitude > 20f * 20f &&
                    !ScriptedAuthorized(teleport)) return false;
                Vector3 expected;
                if (!ExpectedTeleport(teleport, before, out expected)) return false;
                return (after - expected).sqrMagnitude <= 12f * 12f;
            }
            if (claim.Kind == TraversalClaimKind.Portal)
            {
                if (claim.ChainCount > 0)
                {
                    Matrix4x4 composite = Matrix4x4.identity;
                    bool valid = true;
                    for (int i = 0; i < claim.ChainCount; i++)
                    {
                        var element = SceneObjectIdentity.Resolve<PortalObject>(claim.Scene, claim.ChainPaths[i], claim.ChainIndexes[i]);
                        if (element == null || element.entry == null || element.exit == null) { valid = false; break; }
                        bool enter = claim.ChainSides[i] == (byte)PortalSide.Enter;
                        composite = PortalTravel(enter ? element.entry : element.exit, enter ? element.exit : element.entry) * composite;
                    }
                    if (valid)
                    {
                        var expected = composite.MultiplyPoint3x4(before);
                        if ((after - expected).sqrMagnitude <= 12f * 12f) return true;
                        if (claim.HasCamera)
                        {
                            var cameraBefore = new Vector3(claim.CameraBeforeX, claim.CameraBeforeY, claim.CameraBeforeZ);
                            var cameraAfter = new Vector3(claim.CameraAfterX, claim.CameraAfterY, claim.CameraAfterZ);
                            expected = composite.MultiplyPoint3x4(cameraBefore);
                            if ((cameraAfter - expected).sqrMagnitude <= 4f * 4f) return true;
                        }
                    }
                }
                var portal = SceneObjectIdentity.Resolve<PortalObject>(claim.Scene, claim.Path, claim.Index);
                if (portal != null && portal.entry != null && portal.exit != null)
                {
                    Vector3 expected;
                    var cameraBefore = new Vector3(claim.CameraBeforeX, claim.CameraBeforeY, claim.CameraBeforeZ);
                    var cameraAfter = new Vector3(claim.CameraAfterX, claim.CameraAfterY, claim.CameraAfterZ);
                    if (TryPortalDestination(portal.entry, portal.exit, before, out expected) && (after - expected).sqrMagnitude <= 12f * 12f) return true;
                    if (TryPortalDestination(portal.exit, portal.entry, before, out expected) && (after - expected).sqrMagnitude <= 12f * 12f) return true;
                    if (claim.HasCamera && TryPortalDestination(portal.entry, portal.exit, cameraBefore, out expected) && (cameraAfter - expected).sqrMagnitude <= 4f * 4f) return true;
                    if (claim.HasCamera && TryPortalDestination(portal.exit, portal.entry, cameraBefore, out expected) && (cameraAfter - expected).sqrMagnitude <= 4f * 4f) return true;
                }
                // Per-player door routes (LocalViewCulling): the client's portal exit
                // can legitimately differ from the host's. Accept when the client was
                // actually at that portal's entry or exit.
                if (portal != null && LocalViewCulling.IsPlayerRoutedPortal(portal) &&
                    ((portal.entry != null && (portal.entry.position - before).sqrMagnitude <= 12f * 12f) ||
                     (portal.exit != null && (portal.exit.position - before).sqrMagnitude <= 12f * 12f))) return true;
                // A portal can be authored or replaced at runtime; fall back to
                // the generic authored geometry test with a traversal-sized
                // budget rather than the per-snapshot movement clamp.
                return IsAuthoredWarp(before, after, 66f);
            }
            return IsAuthoredWarp(before, after, 66f);
        }
        private static bool ExpectedTeleport(TeleportPlayer teleport, Vector3 before, out Vector3 expected)
        {
            expected = teleport.notRelative
                ? (teleport.includeOffsetFromCollider ? teleport.objectivePosition - (teleport.transform.position - before) : teleport.objectivePosition)
                : (teleport.relativeToCollider ? teleport.transform.position + teleport.relativePosition : before + teleport.relativePosition);
            return true;
        }
        private static bool TryPortalDestination(Transform entrance, Transform exit, Vector3 position, out Vector3 expected)
        {
            expected = position;
            if (entrance == null || exit == null) return false;
            expected = PortalTravel(entrance, exit).MultiplyPoint3x4(position);
            return true;
        }
        private static Matrix4x4 PortalTravel(Transform entrance, Transform exit)
        {
            var e = Matrix4x4.TRS(entrance.position, entrance.rotation, Vector3.one);
            var x = Matrix4x4.TRS(exit.position, exit.rotation, Vector3.one);
            return x * Matrix4x4.Scale(new Vector3(-1f, 1f, -1f)) * Matrix4x4.Inverse(e);
        }
    }
    [HarmonyPatch(typeof(NewMovement), nameof(NewMovement.OnTravel))]
    internal static class NativePortalTraversalAuthorityPatch
    {
        internal struct PortalTraversalState { internal Vector3 Root; internal Vector3 Camera; }
        private static void Prefix(NewMovement __instance, out PortalTraversalState __state)
        {
            __state = new PortalTraversalState
            {
                Root = __instance != null ? __instance.transform.position : Vector3.zero,
                Camera = __instance != null && __instance.cc != null && __instance.cc.cam != null
                    ? __instance.cc.cam.transform.position : (__instance != null ? __instance.transform.position : Vector3.zero)
            };
        }
        private static void Postfix(NewMovement __instance, PortalTravelDetails details, bool? __result, PortalTraversalState __state)
        {
            if (__result == true && !details.blocked && __instance == MonoSingleton<NewMovement>.Instance)
            {
                NativeTraversalAuthority.RecordLocalLaunch(1f);
                NativeTraversalAuthority.RecordPortalTraversal(__instance, details, __state.Root, __instance.transform.position, __state.Camera,
                    __instance.cc != null && __instance.cc.cam != null ? __instance.cc.cam.transform.position : __instance.transform.position);
            }
        }
    }
    [HarmonyPatch(typeof(TeleportPlayer), "PerformTheTeleport", new[] { typeof(Transform) })]
    internal static class NativePlayerTeleportAuthorityPatch
    {
        private static void Prefix(Transform target, out Vector3 __state) { __state = target != null ? target.position : Vector3.zero; }
        private static void Postfix(TeleportPlayer __instance, Transform target, Vector3 __state)
        {
            NativeTraversalAuthority.RecordScripted(__instance);
            NativeTraversalAuthority.Moved(__state, target);
            NativeTraversalAuthority.RecordTeleport(__instance, __state, target);
        }
    }
    [HarmonyPatch(typeof(TeleportFinalPit), "OnTriggerEnter")]
    internal static class NativePitTeleportAuthorityPatch
    {
        private static void Prefix(Collider other, out Vector3 __state) { __state = other != null ? other.transform.position : Vector3.zero; }
        private static void Postfix(Collider other, Vector3 __state) { NativeTraversalAuthority.Moved(__state, other != null ? other.transform : null); }
    }
    [HarmonyPatch(typeof(JumpPad), "OnTriggerEnter")]
    internal static class NativeJumpPadAuthorityPatch
    {
        private static void Prefix(Collider other)
        {
            if (other != null && other.GetComponentInParent<NewMovement>() != null) NativeTraversalAuthority.RecordLocalLaunch();
        }
    }
    [HarmonyPatch(typeof(NewMovement), nameof(NewMovement.LaunchFromPoint))]
    internal static class NativeLaunchPointAuthorityPatch
    {
        private static void Prefix() { NativeTraversalAuthority.RecordLocalLaunch(); }
    }
    [HarmonyPatch(typeof(NewMovement), nameof(NewMovement.LaunchFromPointAtSpeed))]
    internal static class NativeLaunchSpeedAuthorityPatch
    {
        private static void Prefix() { NativeTraversalAuthority.RecordLocalLaunch(); }
    }
}
