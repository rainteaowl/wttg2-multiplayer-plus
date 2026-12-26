using System;
using System.Collections.Generic;
using System.Reflection;
using DG.Tweening;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using WTTG2MP.Core.Interp;
using WTTG2MP.Core.State;

namespace WTTG2MP.Game.Mirror
{
    /// <summary>
    /// WTTG2+ building objects (plus-plan P1, R161): elevator, keypad, killed lights, sulphur, router, tarot deck, hallway
    /// camera, strong flashlight and remote VPNs. All WTTG2+ types and members are resolved lazily when
    /// <see cref="GameCompat.Plus"/> is true and registered in <see cref="HookTargets"/>; nothing here runs on the original game.
    /// </summary>
    internal static class BuildingObjects
    {
        static bool bound;

        // Elevator
        static Type elevType, callType, closeType, soundType;
        static FieldInfo elevIns, elevObj, elevDoor, elevFloor, elevElevating, elevRiding, elevClose;
        static FieldInfo[] elevImpostors;
        static FieldInfo callFloor, sndStart, sndDing, closeInteractLock, closeIsCloseUp;
        static MethodInfo elevOpenDoor, elevCloseDoor, elevStartSeq, elevCall, closeLeave, closeSetCam, closeHookGet;
        static MethodInfo playSound, playSoundDelay;

        // Keypad
        static Type keypadType, keypadLookupType;
        static FieldInfo kpIns, kpCode, kpDoorLocked, kpNumpad, kpCombo, kpLookup;
        static PropertyInfo kpOwnedProp;
        static MethodInfo kpBuy, kpDevTrigger, kpLookupUnlock;

        // Killed lights (lightSwitch01..05 -> ElectricLightManager.LIGHT_LOC: BED=0, CLOSET=1, KITCHEN=3, BATHROOM=4, COMPUTER=2)
        static readonly int[] AptSwitchLightLoc = { 0, 1, 3, 4, 2 };
        static MethodInfo lightKill;

        // Sulphur
        static Type sulphurInvType, sulphurPkgType;
        static FieldInfo sulphurAmount, sulphurPkgIns;
        static MethodInfo sulphurUpdate;

        // Router
        static Type routerType;
        static FieldInfo routerIns, routerOwned, routerActive, routerSwitch, routerJammed, routerLocked, routerMesh;
        static FieldInfo routerMatReset, routerMatOn, routerMatOn2, routerMatOn3, routerMatOn4, routerMatAll;
        static FieldInfo routerMatJ1, routerMatJ2, routerMatJ3, routerMatJ4, routerMatJAll;
        static MethodInfo routerMoveMe, routerLeft, routerRight;

        // Tarot
        static Type tarotBehType, tarotAnimType, tarotRefillType;
        static FieldInfo tarotIns, tarotOwned, tarotOnTable, tarotAnimIns, tarotCurCard, tarotCards;
        static MethodInfo tarotMoveMe, tarotRefill;

        // Hallway security camera
        static Type camHookType;
        static FieldInfo camHookBought;
        static MethodInfo camHookInstall;

        // Strong flashlight
        static PropertyInfo flashLightGet;

        // Remote VPNs (WTTG2+ fields/properties)
        static FieldInfo vpnOwnedList, vpnCurrent, vpnData, vpnMesh, vpnHook, vpnLevel, vpnPreviewMesh, vpnVolList;
        static FieldInfo vpnPlacedEvt, vpnReturnedEvt;
        static PropertyInfo vpnPlacedProp;
        static MethodInfo vpnTake, vpnReturn, vpnVolClear;

        // Runtime cached scene references (cleared per world)
        static readonly LightTrigger[] aptSwitches = new LightTrigger[5];
        static Light elevLight;
        static bool switchesScanned;

        // Host-side elevator motion tracking (for unmanned guest rides and external calls)
        internal static bool HostUnmannedMoving;
        internal static int HostUnmannedTarget = 8;
        internal static int HostCallTarget = -1;
        static float hostCallStartedAt = -100f;
        static float hostCallArrivedAt = -100f;
        static float hostRidePendingUntil = -100f;
        static int hostLastRideTarget = 8;
        static int hostLastGuestRidingTick;
        static bool pendingLeaveCloseUp;

        static readonly Vector3 RouterPos = new Vector3(-5.66f, 39.1f, -1.93f);
        static readonly Vector3 RouterRot = new Vector3(0f, -86f, 0f);
        static readonly Vector3 RouterScale = new Vector3(0.45f, 0.45f, 0.45f);
        static readonly Vector3 TarotPos = new Vector3(1.393f, 40.68f, 2.489f);
        static readonly Vector3 TarotRot = new Vector3(0f, -20f, 180f);
        static readonly Vector3 TarotScale = new Vector3(0.3f, 0.3f, 0.3f);

        static BuildingObjects() { EnsureBound(); }

        static void EnsureBound()
        {
            if (bound || !GameCompat.Plus) return;
            bound = true;

            elevType = GameCompat.TypeOf("CustomElevatorManager");
            callType = GameCompat.TypeOf("CallToElevator");
            closeType = GameCompat.TypeOf("CloseUpTrigger");
            soundType = GameCompat.TypeOf("CustomSoundLookUp");
            if (elevType != null)
            {
                elevIns = AccessTools.Field(elevType, "Ins");
                elevObj = AccessTools.Field(elevType, "myElevator");
                elevDoor = AccessTools.Field(elevType, "myDoor");
                elevFloor = AccessTools.Field(elevType, "WhereIAm");
                elevElevating = AccessTools.Field(elevType, "Elevating");
                elevRiding = AccessTools.Field(elevType, "iAmRiding");
                elevClose = AccessTools.Field(elevType, "myClose");
                elevImpostors = new[]
                {
                    AccessTools.Field(elevType, "floor1impostorDoor"),
                    AccessTools.Field(elevType, "floor3impostorDoor"),
                    AccessTools.Field(elevType, "floor5impostorDoor"),
                    AccessTools.Field(elevType, "floor6impostorDoor"),
                    AccessTools.Field(elevType, "floor8impostorDoor"),
                    AccessTools.Field(elevType, "floor10impostorDoor"),
                };
                elevOpenDoor = AccessTools.Method(elevType, "OpenMyDoor");
                elevCloseDoor = AccessTools.Method(elevType, "CloseMyDoor");
                elevStartSeq = AccessTools.Method(elevType, "StartElevatorSequence");
                elevCall = AccessTools.Method(elevType, "CallElevator");
            }
            if (callType != null) callFloor = AccessTools.Field(callType, "MyElevatorFloor");
            if (closeType != null)
            {
                closeInteractLock = AccessTools.Field(closeType, "interactLock");
                closeIsCloseUp = AccessTools.Field(closeType, "isCloseUp");
                closeLeave = AccessTools.Method(closeType, "MeLeaveClose");
                closeSetCam = AccessTools.Method(closeType, "setNewCameraPos");
                closeHookGet = AccessTools.PropertyGetter(closeType, "getInteractionHook");
            }
            if (soundType != null)
            {
                sndStart = AccessTools.Field(soundType, "elevatorStart");
                sndDing = AccessTools.Field(soundType, "elevatorDing");
            }
            playSound = AccessTools.Method(typeof(audioSlinger), "PlaySound", new[] { typeof(AudioFileDefinition) });
            playSoundDelay = AccessTools.Method(typeof(audioSlinger), "PlaySoundWithCustomDelay", new[] { typeof(AudioFileDefinition), typeof(float) });

            keypadType = GameCompat.TypeOf("KeypadManager");
            keypadLookupType = GameCompat.TypeOf("KeypadLookup");
            if (keypadType != null)
            {
                kpIns = AccessTools.Field(keypadType, "Ins");
                kpCode = AccessTools.Field(keypadType, "Code");
                kpDoorLocked = AccessTools.Field(keypadType, "doorLocked");
                kpNumpad = AccessTools.Field(keypadType, "numpad");
                kpCombo = AccessTools.Field(keypadType, "currentCodeCombo");
                kpLookup = AccessTools.Field(keypadType, "myKeypad");
                kpOwnedProp = AccessTools.Property(keypadType, "Owned");
                kpBuy = AccessTools.Method(keypadType, "BuyKeypad");
                kpDevTrigger = AccessTools.Method(keypadType, "DevTriggerAction");
            }
            if (keypadLookupType != null) kpLookupUnlock = AccessTools.Method(keypadLookupType, "Unlock");

            lightKill = AccessTools.Method(typeof(LightTrigger), "KILLLIGHT");

            sulphurInvType = GameCompat.TypeOf("SulphurInventory");
            sulphurPkgType = GameCompat.TypeOf("SulphurPackageObject");
            if (sulphurInvType != null) sulphurAmount = AccessTools.Field(sulphurInvType, "SulphurAmount");
            if (sulphurPkgType != null)
            {
                sulphurPkgIns = AccessTools.Field(sulphurPkgType, "Ins");
                sulphurUpdate = AccessTools.Method(sulphurPkgType, "UpdateSulphurPackages");
            }

            routerType = GameCompat.TypeOf("RouterBehaviour");
            if (routerType != null)
            {
                routerIns = AccessTools.Field(routerType, "Ins");
                routerOwned = AccessTools.Field(routerType, "Owned");
                routerActive = AccessTools.Field(routerType, "RouterIsActive");
                routerSwitch = AccessTools.Field(routerType, "routerHubSwitch");
                routerJammed = AccessTools.Field(routerType, "IsJammed");
                routerLocked = AccessTools.Field(routerType, "RouterLocked");
                routerMesh = AccessTools.Field(routerType, "myMeshRenderer");
                routerMatReset = AccessTools.Field(routerType, "matReset");
                routerMatOn = AccessTools.Field(routerType, "matOn1");
                routerMatOn2 = AccessTools.Field(routerType, "matOn2");
                routerMatOn3 = AccessTools.Field(routerType, "matOn3");
                routerMatOn4 = AccessTools.Field(routerType, "matOn4");
                routerMatAll = AccessTools.Field(routerType, "matOn1234");
                routerMatJ1 = AccessTools.Field(routerType, "matOnLY1JJ");
                routerMatJ2 = AccessTools.Field(routerType, "matOnLY2JJ");
                routerMatJ3 = AccessTools.Field(routerType, "matOnLY3JJ");
                routerMatJ4 = AccessTools.Field(routerType, "matOnLY4JJ");
                routerMatJAll = AccessTools.Field(routerType, "matOnAllJJ");
                routerMoveMe = AccessTools.Method(routerType, "MoveMe");
                routerLeft = AccessTools.Method(routerType, "leftClickAction");
                routerRight = AccessTools.Method(routerType, "rightClickAction");
            }

            tarotBehType = GameCompat.TypeOf("TarotCardsBehaviour");
            tarotAnimType = GameCompat.TypeOf("TarotCardPullAnim");
            tarotRefillType = GameCompat.TypeOf("TarotRefiller");
            if (tarotBehType != null)
            {
                tarotIns = AccessTools.Field(tarotBehType, "Ins");
                tarotOwned = AccessTools.Field(tarotBehType, "Owned");
                tarotOnTable = AccessTools.Field(tarotBehType, "CardsOnTable");
                tarotMoveMe = AccessTools.Method(tarotBehType, "MoveMe");
            }
            if (tarotAnimType != null)
            {
                tarotAnimIns = AccessTools.Field(tarotAnimType, "Ins");
                tarotCurCard = AccessTools.Field(tarotAnimType, "currentCard");
                tarotCards = AccessTools.Field(tarotAnimType, "cards");
            }
            if (tarotRefillType != null) tarotRefill = AccessTools.Method(tarotRefillType, "RefillCards");

            camHookType = GameCompat.TypeOf("CamHookBehaviour");
            if (camHookType != null)
            {
                camHookBought = AccessTools.Field(camHookType, "BoughtCameras");
                camHookInstall = AccessTools.Method(camHookType, "InstallCamera");
            }

            flashLightGet = AccessTools.Property(typeof(FlashLightBehaviour), "getFlashlight");

            vpnOwnedList = AccessTools.Field(typeof(RemoteVPNManager), "currentlyOwnedVPNS");
            vpnCurrent = AccessTools.Field(typeof(RemoteVPNManager), "currentRemoteVPN");
            vpnData = AccessTools.Field(typeof(RemoteVPNManager), "myData");
            vpnReturn = AccessTools.Method(typeof(RemoteVPNManager), "ReturnRemoteVPN");
            vpnPlacedEvt = AccessTools.Field(typeof(RemoteVPNManager), "RemoteVPNWasPlaced");
            vpnReturnedEvt = AccessTools.Field(typeof(RemoteVPNManager), "RemoteVPNWasReturned");
            vpnPlacedProp = AccessTools.Property(typeof(RemoteVPNObject), "Placed");
            vpnMesh = AccessTools.Field(typeof(RemoteVPNObject), "myMeshRenderer");
            vpnHook = AccessTools.Field(typeof(RemoteVPNObject), "myInteractionHook");
            vpnLevel = AccessTools.Field(typeof(RemoteVPNObject), "myLevel");
            vpnTake = AccessTools.Method(typeof(RemoteVPNObject), "enterPlacementMode");
            vpnPreviewMesh = AccessTools.Field(typeof(RemoteVPNPlacementBehaviour), "remoteVPNObjectMeshRenderer");
            vpnVolList = AccessTools.Field(typeof(VPNVolume), "currentPlacedRemoteVPNS");
            vpnVolClear = AccessTools.Method(typeof(VPNVolume), "clearRemoteVPNFromList");
        }

        public static void ClearSceneCache()
        {
            for (int i = 0; i < aptSwitches.Length; i++) aptSwitches[i] = null;
            elevLight = null;
            switchesScanned = false;
            HostUnmannedMoving = false;
            HostUnmannedTarget = 8;
            HostCallTarget = -1;
            hostCallStartedAt = -100f;
            hostCallArrivedAt = -100f;
            hostRidePendingUntil = -100f;
            hostLastRideTarget = 8;
            pendingLeaveCloseUp = false;
        }

        public static void ScanScene()
        {
            EnsureBound();
            if (!GameCompat.Plus) return;
            switchesScanned = true;
            for (int i = 0; i < aptSwitches.Length; i++)
            {
                GameObject go = GameObject.Find("lightSwitch0" + (i + 1));
                aptSwitches[i] = go != null ? go.GetComponent<LightTrigger>() : null;
            }
            elevLight = null;
            GameObject elev = ElevatorGo();
            if (elev != null) elevLight = elev.GetComponentInChildren<Light>(true);
        }

        // ---- helpers

        static object ElevatorIns() { EnsureBound(); return elevIns != null ? elevIns.GetValue(null) : null; }
        public static GameObject ElevatorGo() { object ins = ElevatorIns(); return ins != null && elevObj != null ? elevObj.GetValue(ins) as GameObject : null; }
        static GameObject ElevatorDoorGo(object ins) { return ins != null && elevDoor != null ? elevDoor.GetValue(ins) as GameObject : null; }
        static object ElevatorClose(object ins) { return ins != null && elevClose != null ? elevClose.GetValue(ins) : null; }
        public static int ElevatorFloor() { object ins = ElevatorIns(); return ins != null && elevFloor != null ? (int)elevFloor.GetValue(ins) : 8; }
        static bool RawElevating() { EnsureBound(); return elevElevating != null && (bool)elevElevating.GetValue(null); }

        static void PlaySnd(FieldInfo f, float delay = 0f)
        {
            if (f == null || GameManager.AudioSlinger == null) return;
            var clip = f.GetValue(null) as AudioFileDefinition;
            if (clip == null) return;
            if (delay > 0f && playSoundDelay != null) playSoundDelay.Invoke(GameManager.AudioSlinger, new object[] { clip, delay });
            else if (playSound != null) playSound.Invoke(GameManager.AudioSlinger, new object[] { clip });
        }

        public static int CallFloorOf(object callComponent)
        {
            EnsureBound();
            return callComponent != null && callFloor != null ? (int)callFloor.GetValue(callComponent) : 0;
        }

        public static void LeaveElevatorCloseUp()
        {
            object close = ElevatorClose(ElevatorIns());
            if (close == null || closeLeave == null) return;
            bool locked = closeInteractLock != null && (bool)closeInteractLock.GetValue(close);
            if (locked)
            {
                // CloseUpTrigger opens the button canvas 0.25 s before goClose's tween unlocks interactLock.
                pendingLeaveCloseUp = true;
                return;
            }
            pendingLeaveCloseUp = false;
            closeLeave.Invoke(close, null);
        }

        static void TickPendingLeaveCloseUp()
        {
            if (!pendingLeaveCloseUp) return;
            object close = ElevatorClose(ElevatorIns());
            if (close == null || closeLeave == null)
            {
                pendingLeaveCloseUp = false;
                return;
            }
            if (closeInteractLock != null && (bool)closeInteractLock.GetValue(close)) return;
            pendingLeaveCloseUp = false;
            if (closeIsCloseUp == null || (bool)closeIsCloseUp.GetValue(close))
                closeLeave.Invoke(close, null);
        }

        public static void NotifyHostCall(int floor)
        {
            HostCallTarget = floor;
            hostCallStartedAt = Time.realtimeSinceStartup;
            hostCallArrivedAt = -100f;
        }

        public static bool HostIsElevatorMoving()
        {
            if (RawElevating() || HostUnmannedMoving) return true;
            if (Time.realtimeSinceStartup < hostRidePendingUntil) return true;
            object ins = ElevatorIns();
            GameObject elev = ElevatorGo();
            if (elev != null && DOTween.IsTweening(elev.transform)) return true;
            if (HostCallTarget > 0)
            {
                float now = Time.realtimeSinceStartup;
                if (now - hostCallStartedAt > 40f)
                {
                    HostCallTarget = -1;
                    hostCallArrivedAt = -100f;
                }
                else if (elev != null && Mathf.Abs(elev.transform.position.y - BuildingState.ElevatorFloorY(HostCallTarget)) > 0.05f)
                {
                    hostCallArrivedAt = -100f;
                    return true;
                }
                else if (now - hostCallStartedAt < 1.2f) return true;
                else
                {
                    // CallElevator waits 0.8 s after DOMoveY finishes before re-enabling myDoor and calling OpenMyDoor.
                    if (hostCallArrivedAt < 0f) hostCallArrivedAt = now;
                    GameObject door = ElevatorDoorGo(ins);
                    if ((door != null && !door.activeSelf) || now - hostCallArrivedAt < 0.9f) return true;
                    HostCallTarget = -1;
                    hostCallArrivedAt = -100f;
                }
            }
            return false;
        }

        /// <summary>Host: runs a normal local elevator ride without WTTG2+'s 1-in-100 death roll (plus-plan Q3, R161).</summary>
        public static bool HostStartSafeLocalRide(int to)
        {
            object ins = ElevatorIns();
            if (ins == null) return false;
            object close = ElevatorClose(ins);
            if (close == null) return false; // non-Casual modes have no interactive panel or hallway references
            int from = ElevatorFloor();
            if (!BuildingState.IsElevatorFloor(to) || to == from || HostIsElevatorMoving())
            {
                LeaveElevatorCloseUp();
                return false;
            }
            hostLastRideTarget = to;
            hostRidePendingUntil = Time.realtimeSinceStartup + 1.5f;
            var hook = closeHookGet != null ? closeHookGet.Invoke(close, null) as InteractionHook : null;
            if (hook != null) hook.ForceLock = true;
            LeaveElevatorCloseUp();
            PlaySnd(sndStart, 1f);
            GameManager.TimeSlinger.FireTimer(1.25f, () =>
            {
                hostRidePendingUntil = -100f;
                object cur = ElevatorIns();
                if (cur != null && elevStartSeq != null) elevStartSeq.Invoke(cur, new object[] { from, to });
            });
            return true;
        }

        /// <summary>Host (Guard mode): calls the elevator from outside via WTTG2+'s own CallElevator.</summary>
        public static void HostCallElevator(int floor)
        {
            object ins = ElevatorIns();
            if (ins == null || elevCall == null || ElevatorClose(ins) == null) throw new InvalidOperationException("elevator is not interactive");
            if (HostIsElevatorMoving() || ElevatorFloor() == floor) return;
            NotifyHostCall(floor);
            elevCall.Invoke(ins, new object[] { floor });
        }

        /// <summary>
        /// Host (Guard mode): the guard pressed a floor button inside the cabin. If the host is also standing inside, run the
        /// normal sequence so both ride together; otherwise move the cabin smoothly without grabbing the host's player.
        /// </summary>
        public static void HostGuardRideElevator(int to)
        {
            object ins = ElevatorIns();
            GameObject elev = ElevatorGo();
            if (ins == null || elev == null || ElevatorClose(ins) == null) throw new InvalidOperationException("elevator is not interactive");
            int from = ElevatorFloor();
            if (HostIsElevatorMoving() || !BuildingState.IsElevatorFloor(to) || to == from) return;

            bool hostInside = roamController.Ins != null
                && BuildingState.IsInsideElevator(V(roamController.Ins.transform.position), elev.transform.position.y);
            if (hostInside)
            {
                HostStartSafeLocalRide(to);
                return;
            }

            HostUnmannedMoving = true;
            HostUnmannedTarget = to;
            hostLastRideTarget = to;
            object close = ElevatorClose(ins);
            InteractionHook hook = close != null && closeHookGet != null ? closeHookGet.Invoke(close, null) as InteractionHook : null;
            if (hook != null) hook.ForceLock = true;
            PlaySnd(sndStart, 1f);
            GameManager.TimeSlinger.FireTimer(1.25f, () =>
            {
                object cur = ElevatorIns();
                GameObject cab = ElevatorGo();
                if (cur == null || cab == null)
                {
                    HostUnmannedMoving = false;
                    return;
                }
                if (elevCloseDoor != null) elevCloseDoor.Invoke(cur, null);
                GameObject oldImp = ImpostorDoor(cur, from);
                GameObject newImp = ImpostorDoor(cur, to);
                if (newImp != null) newImp.SetActive(false);
                float targetY = BuildingState.ElevatorFloorY(to);
                MoveCloseToFloor(cur, to);
                if (elevFloor != null) elevFloor.SetValue(cur, to);
                float duration = Mathf.Max(0.2f, Mathf.Abs(targetY - cab.transform.position.y) / 1.7f);
                cab.transform.DOMoveY(targetY, duration).SetEase(Ease.InOutQuad).OnComplete(() =>
                {
                    if (oldImp != null) oldImp.SetActive(true);
                    GameManager.TimeSlinger.FireTimer(0.8f, () =>
                    {
                        object c2 = ElevatorIns();
                        if (c2 != null && elevOpenDoor != null) elevOpenDoor.Invoke(c2, null);
                        PlaySnd(sndDing);
                        object cl2 = ElevatorClose(c2);
                        InteractionHook h2 = cl2 != null && closeHookGet != null ? closeHookGet.Invoke(cl2, null) as InteractionHook : null;
                        if (h2 != null) h2.ForceLock = false;
                        HostUnmannedMoving = false;
                    });
                });
            });
        }

        static GameObject ImpostorDoor(object ins, int floor)
        {
            if (ins == null || elevImpostors == null) return null;
            int idx = BuildingState.ElevatorFloorIndex(floor);
            if (idx < 0 || idx >= elevImpostors.Length || elevImpostors[idx] == null) return null;
            return elevImpostors[idx].GetValue(ins) as GameObject;
        }

        static void MoveCloseToFloor(object ins, int floor)
        {
            object close = ElevatorClose(ins);
            if (close == null) return;
            float y = BuildingState.ElevatorFloorY(floor) + 0.022f;
            var hook = closeHookGet != null ? closeHookGet.Invoke(close, null) as InteractionHook : null;
            if (hook != null) hook.transform.position = new Vector3(-27.351f, y, -7f);
            if (closeSetCam != null) closeSetCam.Invoke(close, new object[] { new Vector3(-27.26f, y, -6.5f) });
        }

        // ---- Keypad helpers

        static object KeypadIns() { EnsureBound(); return kpIns != null ? kpIns.GetValue(null) : null; }
        public static bool KeypadOwned() { EnsureBound(); return kpOwnedProp != null && (bool)kpOwnedProp.GetValue(null, null); }
        public static int KeypadCode() { object ins = KeypadIns(); return ins != null && kpCode != null ? (int)kpCode.GetValue(ins) : -1; }
        public static bool KeypadDoorLocked() { object ins = KeypadIns(); return ins != null && kpDoorLocked != null && (bool)kpDoorLocked.GetValue(ins); }
        public static string KeypadCombo() { object ins = KeypadIns(); return ins != null && kpCombo != null ? kpCombo.GetValue(ins) as string ?? "" : ""; }
        public static void ClearKeypadCombo() { object ins = KeypadIns(); if (ins != null && kpCombo != null) kpCombo.SetValue(ins, ""); }

        /// <summary>Guest: restores the keypad's UNLOCKED display after a refused KeypadLock request.</summary>
        public static void ResetKeypadDisplay()
        {
            object ins = KeypadIns();
            if (ins == null || KeypadDoorLocked() || kpLookup == null || kpLookupUnlock == null) return;
            object lookup = kpLookup.GetValue(ins);
            if (lookup != null) kpLookupUnlock.Invoke(lookup, null);
        }

        public static void HostLockKeypad()
        {
            object ins = KeypadIns();
            if (ins == null || kpDevTrigger == null) throw new InvalidOperationException("no keypad");
            kpDevTrigger.Invoke(ins, new object[] { true });
        }

        // ---- Router helpers

        static object RouterIns() { EnsureBound(); return routerIns != null ? routerIns.GetValue(null) : null; }

        public static void HostRouterToggle()
        {
            object ins = RouterIns();
            if (ins == null || routerLeft == null) throw new InvalidOperationException("no router");
            routerLeft.Invoke(ins, null);
        }

        public static void HostRouterRestart()
        {
            object ins = RouterIns();
            if (ins == null || routerRight == null) throw new InvalidOperationException("no router");
            routerRight.Invoke(ins, null);
        }

        // ---- Remote VPN helpers

        public static RemoteVPNManager VpnManager { get { return GameManager.ManagerSlinger != null ? GameManager.ManagerSlinger.RemoteVPNManager : null; } }

        public static List<RemoteVPNObject> OwnedVpns()
        {
            EnsureBound();
            RemoteVPNManager m = VpnManager;
            return m != null && vpnOwnedList != null ? vpnOwnedList.GetValue(m) as List<RemoteVPNObject> : null;
        }

        public static RemoteVPNObject CarriedVpn()
        {
            EnsureBound();
            RemoteVPNManager m = VpnManager;
            return m != null && vpnCurrent != null ? vpnCurrent.GetValue(m) as RemoteVPNObject : null;
        }

        public static int VpnSlotOf(RemoteVPNObject vpn)
        {
            List<RemoteVPNObject> l = OwnedVpns();
            return l != null && vpn != null ? l.IndexOf(vpn) : -1;
        }

        static bool VpnPlaced(RemoteVPNObject vpn) { return vpn != null && vpnPlacedProp != null && (bool)vpnPlacedProp.GetValue(vpn, null); }
        static byte VpnLevel(RemoteVPNObject vpn) { return vpn != null && vpnLevel != null ? (byte)Mathf.Clamp((int)vpnLevel.GetValue(vpn), 1, 3) : (byte)1; }
        static bool VpnMeshShown(RemoteVPNObject vpn)
        {
            MeshRenderer mr = vpn != null && vpnMesh != null ? vpnMesh.GetValue(vpn) as MeshRenderer : null;
            return mr != null && mr.enabled;
        }

        static void DetachFromVpnVolumes(RemoteVPNObject vpn)
        {
            if (vpn == null || vpnVolClear == null || GameManager.WorldManager == null || GameManager.WorldManager.CurrentVPNVolumes == null) return;
            List<VPNVolume> vols = GameManager.WorldManager.CurrentVPNVolumes;
            for (int i = 0; i < vols.Count; i++)
            {
                VPNVolume vol = vols[i];
                if (vol == null) continue;
                var list = vpnVolList != null ? vpnVolList.GetValue(vol) as List<RemoteVPNObject> : null;
                if (list == null || list.Contains(vpn)) vpnVolClear.Invoke(vol, new object[] { vpn });
            }
        }

        static void RemoveVpnHashFromData(Vector3 pos)
        {
            RemoteVPNManager m = VpnManager;
            var d = m != null && vpnData != null ? vpnData.GetValue(m) as RemoteVPNManagerData : null;
            if (d != null && d.CurrentlyPlacedRemoteVPNs != null)
                d.CurrentlyPlacedRemoteVPNs.Remove(pos.GetHashCode());
        }

        static void HideVpn(RemoteVPNObject vpn)
        {
            if (vpn == null) return;
            DetachFromVpnVolumes(vpn);
            RemoveVpnHashFromData(vpn.transform.position);
            if (vpnPlacedProp != null) vpnPlacedProp.SetValue(vpn, false, null);
            MeshRenderer mr = vpnMesh != null ? vpnMesh.GetValue(vpn) as MeshRenderer : null;
            if (mr != null) mr.enabled = false;
            InteractionHook hook = vpnHook != null ? vpnHook.GetValue(vpn) as InteractionHook : null;
            if (hook != null) hook.ForceLock = true;
        }

        public static void SendVpnHome(RemoteVPNObject vpn)
        {
            if (vpn == null) return;
            DetachFromVpnVolumes(vpn);
            RemoveVpnHashFromData(vpn.transform.position);
            vpn.SpawnMe(vpn.SpawnLocation, vpn.SpawnRotation);
        }

        public static RemoteVPNObject HostTakeVpn(int slot)
        {
            List<RemoteVPNObject> list = OwnedVpns();
            if (list == null || slot < 0 || slot >= list.Count || list[slot] == null) throw new InvalidOperationException("no remote VPN " + slot);
            RemoteVPNObject vpn = list[slot];
            RemoteVPNManager m = VpnManager;
            if (VpnPlaced(vpn) && m != null)
            {
                var d = vpnData != null ? vpnData.GetValue(m) as RemoteVPNManagerData : null;
                if (d != null && d.CurrentlyPlacedRemoteVPNs != null)
                {
                    d.CurrentlyPlacedRemoteVPNs.Remove(vpn.transform.position.GetHashCode());
                    DataManager.Save(d);
                }
                RaiseVpnEvent(vpnReturnedEvt, m, vpn);
            }
            HideVpn(vpn);
            return vpn;
        }

        public static void HostPlaceVpn(RemoteVPNObject vpn, Vec3 pos, Vec3 rot)
        {
            if (vpn == null) throw new InvalidOperationException("no carried VPN");
            vpn.SetPlaceMe(SerTrans.Convert(U(pos), U(rot)));
            RemoteVPNManager m = VpnManager;
            if (m != null)
            {
                var d = vpnData != null ? vpnData.GetValue(m) as RemoteVPNManagerData : null;
                if (d != null && d.CurrentlyPlacedRemoteVPNs != null)
                {
                    d.CurrentlyPlacedRemoteVPNs[vpn.transform.position.GetHashCode()] = SerTrans.Convert(vpn.transform.position, vpn.transform.rotation.eulerAngles);
                    DataManager.Save(d);
                }
                RaiseVpnEvent(vpnPlacedEvt, m, vpn);
            }
        }

        static void RaiseVpnEvent(FieldInfo f, RemoteVPNManager m, RemoteVPNObject vpn)
        {
            var d = f != null ? f.GetValue(m) as Delegate : null;
            if (d != null) d.DynamicInvoke(vpn);
        }

        public static void GuestDropCarriedVpn()
        {
            EnsureBound();
            RemoteVPNManager m = VpnManager;
            if (m == null) return;
            if (vpnCurrent != null) vpnCurrent.SetValue(m, null);
            if (StateManager.PlayerState == PLAYER_STATE.REMOTE_VPN_PLACEMENT) StateManager.PlayerState = PLAYER_STATE.ROAMING;
            UIInventoryManager.HideRemoteVPN();
            RemoteVPNPlacementBehaviour p = UnityEngine.Object.FindObjectOfType<RemoteVPNPlacementBehaviour>();
            MeshRenderer mr = p != null && vpnPreviewMesh != null ? vpnPreviewMesh.GetValue(p) as MeshRenderer : null;
            if (mr != null) mr.enabled = false;
        }

        public static void GuestStillCarriesVpn()
        {
            if (CarriedVpn() == null) return;
            UIInventoryManager.ShowRemoteVPN();
            RemoteVPNPlacementBehaviour p = UnityEngine.Object.FindObjectOfType<RemoteVPNPlacementBehaviour>();
            MeshRenderer mr = p != null && vpnPreviewMesh != null ? vpnPreviewMesh.GetValue(p) as MeshRenderer : null;
            if (mr != null) mr.enabled = true;
        }

        // ------------------------------------------------------------------ Host read

        public static void Read(BuildingState s, bool hasGuardHead, Vec3 guardHead, RemoteVPNObject guardVpn)
        {
            EnsureBound();
            if (!GameCompat.Plus) return;
            if (!switchesScanned) ScanScene();
            TickPendingLeaveCloseUp();

            // Elevator
            object eIns = ElevatorIns();
            GameObject elev = ElevatorGo();
            s.ElevatorPresent = eIns != null && elev != null;
            s.ElevatorInteractive = s.ElevatorPresent && ElevatorClose(eIns) != null;
            if (s.ElevatorPresent)
            {
                float y = elev.transform.position.y;
                bool moving = HostIsElevatorMoving();
                int floor = moving ? ElevatorFloor() : BuildingState.NearestElevatorFloor(y);
                s.ElevatorFloor = (byte)(BuildingState.IsElevatorFloor(floor) ? floor : BuildingState.NearestElevatorFloor(y));
                s.ElevatorY = y;
                s.ElevatorMoving = moving;
                int targetFloor = moving
                    ? (HostUnmannedMoving ? HostUnmannedTarget : HostCallTarget > 0 ? HostCallTarget : hostLastRideTarget)
                    : s.ElevatorFloor;
                s.ElevatorTargetFloor = (byte)(BuildingState.IsElevatorFloor(targetFloor) ? targetFloor : s.ElevatorFloor);
                GameObject door = ElevatorDoorGo(eIns);
                if (door != null)
                {
                    s.ElevatorDoorActive = door.activeSelf;
                    s.ElevatorDoorAngle = WrapAngle(door.transform.localEulerAngles.y);
                }
                else
                {
                    s.ElevatorDoorActive = true;
                    s.ElevatorDoorAngle = 0f;
                }
                if (elevLight == null) elevLight = elev.GetComponentInChildren<Light>(true);
                s.ElevatorLightOn = elevLight != null && elevLight.enabled;

                byte mask = 0;
                for (int i = 0; i < BuildingState.ElevatorFloors.Length; i++)
                {
                    GameObject imp = ImpostorDoor(eIns, BuildingState.ElevatorFloors[i]);
                    if (imp != null && imp.activeSelf) mask |= (byte)(1 << i);
                }
                s.ElevatorImpostorMask = mask;

                ElevatorRider rider = ElevatorRider.None;
                bool hostRiding = (elevRiding != null && (bool)elevRiding.GetValue(eIns))
                    || (roamController.Ins != null && BuildingState.IsInsideElevator(V(roamController.Ins.transform.position), y));
                if (hostRiding) rider |= ElevatorRider.Host;
                if (hasGuardHead && BuildingState.IsInsideElevator(guardHead, y)) rider |= ElevatorRider.Guest;
                s.ElevatorRider = rider;
            }

            // Keypad
            s.KeypadOwned = KeypadOwned();
            s.KeypadLocked = s.KeypadOwned && KeypadDoorLocked();
            s.KeypadCode = s.KeypadOwned ? Mathf.Clamp(KeypadCode(), 0, BuildingState.MaxKeypadCode) : -1;

            // Killed apartment light switches
            byte killed = 0;
            for (int i = 0; i < aptSwitches.Length; i++)
                if (aptSwitches[i] != null && aptSwitches[i].transform.position.y < -100f) killed |= (byte)(1 << i);
            s.KilledLightsMask = killed;

            // Sulphur
            s.SulphurCount = sulphurAmount != null ? (byte)Mathf.Clamp((int)sulphurAmount.GetValue(null), 0, 255) : (byte)0;

            // Router
            object rIns = RouterIns();
            s.RouterOwned = rIns != null && routerOwned != null && (bool)routerOwned.GetValue(rIns);
            s.RouterActive = s.RouterOwned && routerActive != null && (bool)routerActive.GetValue(rIns);
            s.RouterSwitch = s.RouterOwned && routerSwitch != null ? (byte)Mathf.Clamp((int)routerSwitch.GetValue(rIns), 0, 4) : (byte)0;
            s.RouterJammed = s.RouterOwned && routerJammed != null && (bool)routerJammed.GetValue(rIns);
            s.RouterLocked = s.RouterOwned && routerLocked != null && (bool)routerLocked.GetValue(rIns);

            // Tarot
            s.TarotOwned = tarotOwned != null && (bool)tarotOwned.GetValue(null);
            s.TarotOnTable = s.TarotOwned && tarotOnTable != null && (bool)tarotOnTable.GetValue(null);
            int cur = tarotCurCard != null ? (int)tarotCurCard.GetValue(null) : 0;
            s.TarotCardsLeft = s.TarotOnTable ? (byte)Mathf.Clamp(BuildingState.MaxTarotCards - cur, 0, BuildingState.MaxTarotCards) : (byte)0;

            // Hallway camera & strong flashlight
            s.SecCamOwned = camHookBought != null && (bool)camHookBought.GetValue(null);
            s.StrongFlashlightOwned = GameCompat.ProductCount((HARDWARE_PRODUCTS)14) > 0;

            // Remote VPNs
            s.Vpns.Clear();
            List<RemoteVPNObject> vpns = OwnedVpns();
            RemoteVPNObject hostCarried = CarriedVpn();
            if (vpns != null)
            {
                for (int i = 0; i < vpns.Count && s.Vpns.Count < BuildingState.MaxVpns; i++)
                {
                    RemoteVPNObject v = vpns[i];
                    if (v == null) continue;
                    VpnWhere where;
                    if (!v.gameObject.activeSelf) where = VpnWhere.Absent;
                    else if (guardVpn != null && v == guardVpn) where = VpnWhere.Guard;
                    else if (hostCarried != null && v == hostCarried) where = VpnWhere.Hacker;
                    else if (VpnPlaced(v)) where = VpnWhere.Placed;
                    else if (VpnMeshShown(v)) where = VpnWhere.Home;
                    else where = VpnWhere.Hacker;
                    s.Vpns.Add(new VpnInfo
                    {
                        Slot = (byte)i,
                        Level = VpnLevel(v),
                        Where = where,
                        Pos = V(v.transform.position),
                        Rot = V(v.transform.eulerAngles),
                    });
                }
            }
        }

        // ------------------------------------------------------------------ Guest apply

        public static void Apply(BuildingState t, bool full, bool guardMode, ref bool guestRiding, ref int pendingVpnTake)
        {
            EnsureBound();
            if (!GameCompat.Plus || t == null) return;
            if (!switchesScanned) ScanScene();
            TickPendingLeaveCloseUp();

            ApplyElevator(t, full, guardMode, ref guestRiding);
            ApplyKeypad(t);
            ApplyKilledLights(t);
            ApplySulphur(t);
            ApplyRouter(t);
            ApplyTarot(t);
            ApplySecCam(t);
            ApplyStrongFlashlight(t, guardMode);
            ApplyVpns(t, guardMode, ref pendingVpnTake);
        }

        static void ApplyElevator(BuildingState t, bool full, bool guardMode, ref bool guestRiding)
        {
            if (!t.ElevatorPresent)
            {
                EndGuestRide(ref guestRiding);
                return;
            }
            object eIns = ElevatorIns();
            GameObject elev = ElevatorGo();
            if (eIns == null || elev == null) return;

            // Start riding if the elevator begins moving while the local guard stands inside the cabin
            if (guardMode && t.ElevatorMoving && !guestRiding && roamController.Ins != null)
            {
                bool inside = BuildingState.IsInsideElevator(V(roamController.Ins.transform.position), elev.transform.position.y);
                if (inside)
                {
                    guestRiding = true;
                    roamController.Ins.transform.SetParent(elev.transform, true);
                    roamController.Ins.SetLock(true);
                    PlaySnd(sndStart);
                    hostLastGuestRidingTick = Time.frameCount;
                    MpLog.Info("elevator: guard riding with cabin to floor " + t.ElevatorTargetFloor);
                }
            }

            // Keep movement locked while riding (CloseUpTrigger.leaveClose calls SetMasterLock(false) 0.75 s later)
            if (guestRiding && t.ElevatorMoving && roamController.Ins != null)
                roamController.Ins.SetLock(true);

            // Cabin Y (smoothly track while moving; snap on full snapshot, large jump, or when stopped)
            Vector3 p = elev.transform.position;
            float diff = Mathf.Abs(t.ElevatorY - p.y);
            float nextY = (full || !t.ElevatorMoving || diff > 2.5f)
                ? t.ElevatorY
                : Mathf.MoveTowards(p.y, t.ElevatorY, Mathf.Max(2.2f, diff * 12f) * Time.deltaTime);
            elev.transform.position = new Vector3(p.x, nextY, p.z);
            if (elevFloor != null) elevFloor.SetValue(eIns, (int)t.ElevatorFloor);

            // End riding once the cabin has docked
            if (guestRiding && !t.ElevatorMoving && Time.frameCount > hostLastGuestRidingTick)
            {
                EndGuestRide(ref guestRiding);
                PlaySnd(sndDing);
            }

            // Cabin door
            GameObject door = ElevatorDoorGo(eIns);
            if (door != null)
            {
                if (door.activeSelf != t.ElevatorDoorActive) door.SetActive(t.ElevatorDoorActive);
                Vector3 ea = door.transform.localEulerAngles;
                float curAngle = WrapAngle(ea.y);
                float nextAngle = full ? t.ElevatorDoorAngle : Mathf.MoveTowardsAngle(curAngle, t.ElevatorDoorAngle, 360f * Time.deltaTime);
                door.transform.localEulerAngles = new Vector3(ea.x, nextAngle, ea.z);
            }

            // Impostor doors on all 6 floors
            for (int i = 0; i < BuildingState.ElevatorFloors.Length; i++)
            {
                GameObject imp = ImpostorDoor(eIns, BuildingState.ElevatorFloors[i]);
                bool want = (t.ElevatorImpostorMask & (1 << i)) != 0;
                if (imp != null && imp.activeSelf != want) imp.SetActive(want);
            }

            // Cabin light
            if (elevLight == null) elevLight = elev.GetComponentInChildren<Light>(true);
            if (elevLight != null && elevLight.enabled != t.ElevatorLightOn) elevLight.enabled = t.ElevatorLightOn;

            // Keep close-up interaction trigger on the docked floor so the guard can click the buttons there
            if (!t.ElevatorMoving) MoveCloseToFloor(eIns, t.ElevatorFloor);
        }

        public static void EndGuestRide(ref bool guestRiding)
        {
            if (!guestRiding) return;
            guestRiding = false;
            try
            {
                if (roamController.Ins != null)
                {
                    if (roamController.Ins.transform.parent != null) roamController.Ins.transform.SetParent(null, true);
                    roamController.Ins.SetLock(false);
                }
            }
            catch (Exception e)
            {
                MpLog.Warn("elevator: could not end guest ride cleanly: " + e.Message);
            }
        }

        static void ApplyKeypad(BuildingState t)
        {
            if (!t.KeypadOwned) return;
            if (!KeypadOwned() && kpBuy != null) kpBuy.Invoke(null, null);
            object ins = KeypadIns();
            if (ins == null || !KeypadOwned()) return;
            if (t.KeypadCode >= 0 && kpCode != null && (int)kpCode.GetValue(ins) != t.KeypadCode)
            {
                kpCode.SetValue(ins, t.KeypadCode);
                var num = kpNumpad != null ? kpNumpad.GetValue(ins) as Text : null;
                if (num != null) num.text = t.KeypadCode.ToString("D5");
            }
            if (kpDoorLocked != null && (bool)kpDoorLocked.GetValue(ins) != t.KeypadLocked && kpDevTrigger != null)
                kpDevTrigger.Invoke(ins, new object[] { t.KeypadLocked });
        }

        static void ApplyKilledLights(BuildingState t)
        {
            if (t.KilledLightsMask == 0 || lightKill == null) return;
            for (int i = 0; i < aptSwitches.Length; i++)
            {
                if ((t.KilledLightsMask & (1 << i)) == 0) continue;
                LightTrigger sw = aptSwitches[i];
                if (sw == null || sw.transform.position.y <= -100f) continue;
                lightKill.Invoke(sw, new object[] { AptSwitchLightLoc[i] });
                // KILLLIGHT calls InteractiveLight.TriggerLight() (a toggle); if GuestMirror already turned the lamp off, turn it back off.
                if (sw.Lights != null)
                {
                    for (int j = 0; j < sw.Lights.Length; j++)
                        if (sw.Lights[j] != null && !sw.Lights[j].SetToOff) sw.Lights[j].TriggerLight();
                }
            }
        }

        static void ApplySulphur(BuildingState t)
        {
            if (sulphurAmount == null) return;
            int cur = (int)sulphurAmount.GetValue(null);
            if (cur == t.SulphurCount) return;
            sulphurAmount.SetValue(null, (int)t.SulphurCount);
            object pkg = sulphurPkgIns != null ? sulphurPkgIns.GetValue(null) : null;
            if (pkg != null && sulphurUpdate != null) sulphurUpdate.Invoke(pkg, null);
        }

        static void ApplyRouter(BuildingState t)
        {
            if (!t.RouterOwned) return;
            object ins = RouterIns();
            if (ins == null) return;
            if (routerOwned != null && !(bool)routerOwned.GetValue(ins) && routerMoveMe != null)
                routerMoveMe.Invoke(ins, new object[] { RouterPos, RouterRot, RouterScale });
            if (routerActive != null) routerActive.SetValue(ins, t.RouterActive);
            if (routerSwitch != null) routerSwitch.SetValue(ins, (int)t.RouterSwitch);
            if (routerJammed != null) routerJammed.SetValue(ins, t.RouterJammed);
            var mr = routerMesh != null ? routerMesh.GetValue(ins) as MeshRenderer : null;
            if (mr != null)
            {
                Material mat = RouterMaterial(ins, t.RouterActive, t.RouterSwitch, t.RouterJammed);
                if (mat != null && mr.sharedMaterial != mat) mr.sharedMaterial = mat;
            }
        }

        static Material RouterMaterial(object ins, bool active, byte sw, bool jammed)
        {
            if (!active) return routerMatReset != null ? routerMatReset.GetValue(ins) as Material : null;
            FieldInfo f;
            if (jammed)
            {
                switch (sw)
                {
                    case 1: f = routerMatJ1; break;
                    case 2: f = routerMatJ2; break;
                    case 3: f = routerMatJ3; break;
                    case 4: f = routerMatJ4; break;
                    default: f = routerMatJAll; break;
                }
            }
            else
            {
                switch (sw)
                {
                    case 1: f = routerMatOn; break;
                    case 2: f = routerMatOn2; break;
                    case 3: f = routerMatOn3; break;
                    case 4: f = routerMatOn4; break;
                    default: f = routerMatAll; break;
                }
            }
            return f != null ? f.GetValue(ins) as Material : null;
        }

        static void ApplyTarot(BuildingState t)
        {
            if (!t.TarotOwned) return;
            object ins = tarotIns != null ? tarotIns.GetValue(null) : null;
            bool owned = tarotOwned != null && (bool)tarotOwned.GetValue(null);
            if (!owned && ins != null && tarotMoveMe != null)
                tarotMoveMe.Invoke(ins, new object[] { TarotPos, TarotRot, TarotScale });
            bool onTable = tarotOnTable != null && (bool)tarotOnTable.GetValue(null);
            if (owned && t.TarotOnTable && !onTable && tarotRefill != null)
                tarotRefill.Invoke(null, null);
            object anim = tarotAnimIns != null ? tarotAnimIns.GetValue(null) : null;
            var cards = anim != null && tarotCards != null ? tarotCards.GetValue(anim) as GameObject[] : null;
            if (cards != null)
            {
                int pulled = t.TarotOnTable ? Mathf.Clamp(cards.Length - t.TarotCardsLeft, 0, cards.Length) : cards.Length;
                for (int i = 0; i < cards.Length; i++)
                {
                    if (cards[i] == null) continue;
                    bool gone = i < pulled;
                    if (gone && cards[i].transform.localScale.sqrMagnitude > 1e-4f) cards[i].transform.localScale = Vector3.zero;
                    else if (!gone && cards[i].transform.localScale.sqrMagnitude < 1e-4f) cards[i].transform.localScale = Vector3.one;
                }
                if (tarotCurCard != null) tarotCurCard.SetValue(null, pulled);
            }
            if (tarotOnTable != null) tarotOnTable.SetValue(null, t.TarotOnTable);
        }

        static void ApplySecCam(BuildingState t)
        {
            if (!t.SecCamOwned || camHookBought == null || camHookInstall == null) return;
            if (!(bool)camHookBought.GetValue(null)) camHookInstall.Invoke(null, null);
        }

        static void ApplyStrongFlashlight(BuildingState t, bool guardMode)
        {
            if (Plugin.Instance != null && Plugin.Instance.Ghosts != null)
                Plugin.Instance.Ghosts.PeerStrongFlashlight = t.StrongFlashlightOwned;
            if (guardMode && t.StrongFlashlightOwned && FlashLightBehaviour.Ins != null && flashLightGet != null)
            {
                var l = flashLightGet.GetValue(FlashLightBehaviour.Ins, null) as Light;
                if (l != null && l.range < 45f)
                {
                    l.intensity = 0.6f;
                    l.range = 50f;
                }
            }
        }

        static void ApplyVpns(BuildingState t, bool guardMode, ref int pendingVpnTake)
        {
            List<RemoteVPNObject> list = OwnedVpns();
            if (list == null) return;
            RemoteVPNObject carried = CarriedVpn();
            int guestCarries = carried != null ? list.IndexOf(carried) : -1;
            if (guestCarries >= 0 && pendingVpnTake == guestCarries) pendingVpnTake = -1;

            foreach (VpnInfo v in t.Vpns)
            {
                int slot = v.Slot;
                if (slot < 0 || slot >= list.Count || list[slot] == null) continue;
                RemoteVPNObject obj = list[slot];
                if (v.Where == VpnWhere.Absent)
                {
                    if (guestCarries == slot) GuestDropCarriedVpn();
                    if (obj.gameObject.activeSelf) obj.gameObject.SetActive(false);
                    continue;
                }
                if (!obj.gameObject.activeSelf) obj.gameObject.SetActive(true);
                bool isCarried = guestCarries == slot;
                switch (v.Where)
                {
                    case VpnWhere.Home:
                        if (isCarried && vpnReturn != null) vpnReturn.Invoke(VpnManager, null);
                        else if (VpnPlaced(obj) || !VpnMeshShown(obj)) SendVpnHome(obj);
                        break;
                    case VpnWhere.Placed:
                        if (isCarried)
                        {
                            RemoveVpnHashFromData(U(v.Pos));
                            obj.PlaceMe(U(v.Pos), U(v.Rot));
                        }
                        else if (!VpnPlaced(obj) || Vec3.Distance(V(obj.transform.position), v.Pos) > BuildingState.SamePlace)
                        {
                            DetachFromVpnVolumes(obj);
                            obj.SetPlaceMe(SerTrans.Convert(U(v.Pos), U(v.Rot)));
                        }
                        break;
                    case VpnWhere.Hacker:
                        if (isCarried) GuestDropCarriedVpn();
                        if (VpnPlaced(obj) || VpnMeshShown(obj)) HideVpn(obj);
                        break;
                    case VpnWhere.Guard:
                        if (isCarried) break;
                        if (guardMode && pendingVpnTake == slot && guestCarries < 0 && vpnTake != null)
                        {
                            pendingVpnTake = -1;
                            vpnTake.Invoke(obj, null);
                        }
                        else if (VpnPlaced(obj) || VpnMeshShown(obj)) HideVpn(obj);
                        break;
                }
            }
        }

        static float WrapAngle(float a)
        {
            a %= 360f;
            if (a > 180f) a -= 360f;
            if (a < -180f) a += 360f;
            return a;
        }

        static Vec3 V(Vector3 v) { return new Vec3(v.x, v.y, v.z); }
        static Vector3 U(Vec3 v) { return new Vector3(v.X, v.Y, v.Z); }
    }
}
