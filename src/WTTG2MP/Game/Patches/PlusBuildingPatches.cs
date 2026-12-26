using UnityEngine;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Rules;
using WTTG2MP.Core.State;
using WTTG2MP.Game.Mirror;
using WTTG2MP.Game.Modes.Guard;

namespace WTTG2MP.Game.Patches
{
    /// <summary>
    /// WTTG2+ building interaction patches (plus-plan P1, R161):
    /// - Disables the elevator's 1-in-100 random death ride in multiplayer (plus-plan section 9 Q3 default).
    /// - Routes Guard mode clicks on the elevator, keypad, router, tarot deck and remote VPNs through the host.
    /// Registered only when <see cref="GameCompat.Plus"/> is true; completely absent on the original game.
    /// </summary>
    internal static class PlusBuildingPatches
    {
        static GuardGuest Guard { get { return Plugin.Instance.GuardGuest; } }

        static bool IsGuardGuest() { return !Replay.Active && GuestInteractions.Active(); }

        /// <summary>CustomElevatorManager.ButtonPressed(int id): no 1-in-100 death in MP; guard sends ElevatorRide.</summary>
        public static bool ElevatorButtonPrefix(int id)
        {
            if (Replay.Active) return true;
            if (IsGuardGuest())
            {
                BuildingObjects.LeaveElevatorCloseUp();
                if (BuildingState.IsElevatorFloor(id) && id != BuildingObjects.ElevatorFloor())
                    Guard.Request(RemoteAction.ElevatorRide, id);
                return false;
            }
            MpSession s = Plugin.Instance != null ? Plugin.Instance.Session : null;
            if (s == null || !s.Active) return true; // single player: untouched
            if (s.Role == Role.Guest && !s.OwnsWorld)
            {
                BuildingObjects.LeaveElevatorCloseUp();
                return false;
            }
            BuildingObjects.HostStartSafeLocalRide(id);
            return false;
        }

        /// <summary>CallToElevator.CallElevator(): guard sends ElevatorCall; host ignores calls while moving.</summary>
        public static bool ElevatorCallPrefix(object __instance)
        {
            if (Replay.Active) return true;
            int floor = BuildingObjects.CallFloorOf(__instance);
            if (IsGuardGuest())
            {
                if (BuildingState.IsElevatorFloor(floor) && floor != BuildingObjects.ElevatorFloor())
                    Guard.Request(RemoteAction.ElevatorCall, floor);
                return false;
            }
            MpSession s = Plugin.Instance != null ? Plugin.Instance.Session : null;
            if (s == null || !s.Active) return true;
            if (s.Role == Role.Guest && !s.OwnsWorld) return false;
            if (BuildingObjects.HostIsElevatorMoving()) return false;
            return true;
        }

        /// <summary>CustomElevatorManager.CallElevator(int flor): host remembers the call target while the cabin travels.</summary>
        public static void ElevatorCallPostfix(int flor)
        {
            if (Plugin.Instance != null && Plugin.Instance.Session != null && Plugin.Instance.Session.OwnsWorld)
                BuildingObjects.NotifyHostCall(flor);
        }

        /// <summary>
        /// KeypadManager.CheckCode(): on the guard, a matching 5-digit code with the main door closed sends KeypadLock
        /// to the host instead of locking locally; typos and "door open" still show local feedback.
        /// </summary>
        public static bool KeypadCheckPrefix()
        {
            if (!IsGuardGuest()) return true;
            string combo = BuildingObjects.KeypadCombo();
            if (string.IsNullOrEmpty(combo)) return false;
            if (LookUp.Doors != null && LookUp.Doors.MainDoor != null && WorldObjects.IsOpen(LookUp.Doors.MainDoor)) return true;
            int code = BuildingObjects.KeypadCode();
            if (code >= 0 && code.ToString("D5") == combo)
            {
                BuildingObjects.ClearKeypadCombo();
                Guard.Request(RemoteAction.KeypadLock, code);
                return false;
            }
            return true;
        }

        /// <summary>RouterBehaviour.leftClickAction(): guard sends RouterToggle.</summary>
        public static bool RouterLeftPrefix()
        {
            if (!IsGuardGuest()) return true;
            Guard.Request(RemoteAction.RouterToggle, 0);
            return false;
        }

        /// <summary>RouterBehaviour.rightClickAction(): guard sends RouterRestart.</summary>
        public static bool RouterRightPrefix()
        {
            if (!IsGuardGuest()) return true;
            Guard.Request(RemoteAction.RouterRestart, 0);
            return false;
        }

        /// <summary>TarotCardsBehaviour.leftClickAction(): only the hacker draws tarot cards (R147).</summary>
        public static bool TarotPullPrefix()
        {
            if (!IsGuardGuest()) return true;
            Guard.Notice("The tarot cards are the hacker's");
            return false;
        }

        /// <summary>RemoteVPNObject.enterPlacementMode(): guard sends VpnTake.</summary>
        public static bool VpnTakePrefix(RemoteVPNObject __instance)
        {
            if (!IsGuardGuest()) return true;
            Guard.RequestVpn(__instance, RemoteAction.VpnTake, Vector3.zero, Vector3.zero);
            return false;
        }

        /// <summary>RemoteVPNObject.PlaceMe(Vector3, Vector3): guard sends VpnPlace.</summary>
        public static bool VpnPlacePrefix(RemoteVPNObject __instance, Vector3 SetPosition, Vector3 SetRotation)
        {
            if (!IsGuardGuest()) return true;
            Guard.RequestVpn(__instance, RemoteAction.VpnPlace, SetPosition, SetRotation);
            return false;
        }

        /// <summary>RemoteVPNManager.ReturnRemoteVPN(): guard sends VpnReturn.</summary>
        public static bool VpnReturnPrefix()
        {
            if (!IsGuardGuest()) return true;
            Guard.RequestVpn(BuildingObjects.CarriedVpn(), RemoteAction.VpnReturn, Vector3.zero, Vector3.zero);
            return false;
        }
    }
}
